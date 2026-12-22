using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SimuLean.Optimization
{
    /// <summary>
    /// A technical lever of the runtime interface, parsed from a record of <see cref="SimuLean.Serialization.SimulationConfig.Levers"/>:
    /// <c>path: label="Doctors, day shift" unit=doctors min=2 max=6 step=1 options=a|b group=Staff load=true</c>. The path
    /// is a factor path of a <see cref="Study"/> (the name ends at the first ':' followed by a blank, so a scope such as
    /// <c>team:</c> and a selector <c>[roster=Day]</c> stay in it). The lever's base is the model's own value, never written
    /// here. Syntax only: what the path and the values mean in a model is <see cref="ExperimentCheck"/>'s.
    /// </summary>
    public sealed class LeverRecord
    {
        public string Path { get; private set; }
        public string Label { get; private set; }
        public string Unit { get; private set; } = "";
        public string Group { get; private set; } = "";
        /// <summary>A number's range (NaN = not given; a number lever needs both).</summary>
        public double Min { get; private set; } = double.NaN;
        public double Max { get; private set; } = double.NaN;
        /// <summary>A number's step (NaN = not given: an integer key steps by 1, a real one is continuous).</summary>
        public double Step { get; private set; } = double.NaN;
        /// <summary>The values a choice, a text or a data set offers (empty = not given: a choice key offers the catalog's).</summary>
        public IReadOnlyList<string> Options { get; private set; } = Array.Empty<string>();
        /// <summary>A data table the user may load or replace (<c>data:T</c> only).</summary>
        public bool Load { get; private set; }

        /// <summary>The record's keys, in the order the reference lists them.</summary>
        public static readonly IReadOnlyList<string> Keys = new[] { "label", "unit", "min", "max", "step", "options", "group", "load" };

        public bool HasRange => !double.IsNaN(Min) && !double.IsNaN(Max);

        /// <summary>Parses one record; a malformed one fails, naming it.</summary>
        public static LeverRecord Parse(string record)
        {
            if (string.IsNullOrWhiteSpace(record)) throw new FormatException("Lever record is empty.");
            string text = record.Trim();
            int colon = -1;
            for (int i = 0; i < text.Length; i++)
                if (text[i] == ':' && (i + 1 == text.Length || char.IsWhiteSpace(text[i + 1]))) { colon = i; break; }
            string path = (colon < 0 ? text : text.Substring(0, colon)).Trim();
            if (path.Length == 0)
                throw new FormatException($"Lever '{record}': start with the factor path, then ': ' (Box 1.capacity: label=\"Boxes\" min=1 max=4).");
            var lever = new LeverRecord { Path = path, Label = path };
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (key, value) in Pairs(colon < 0 ? "" : text.Substring(colon + 1), path))
            {
                if (!seen.Add(key)) throw new FormatException($"Lever '{path}': '{key}' is given twice.");
                switch (key)
                {
                    case "label": lever.Label = value.Trim().Length == 0 ? path : value.Trim(); break;
                    case "unit": lever.Unit = value.Trim(); break;
                    case "group": lever.Group = value.Trim(); break;
                    case "min": lever.Min = Number(path, key, value); break;
                    case "max": lever.Max = Number(path, key, value); break;
                    case "step": lever.Step = Number(path, key, value); break;
                    case "options":
                        var options = value.Split('|').Select(o => o.Trim()).ToList();
                        if (options.Count == 0 || options.Exists(o => o.Length == 0))
                            throw new FormatException($"Lever '{path}': options '{value}' has an empty option (a|b|c).");
                        if (options.Distinct(StringComparer.Ordinal).Count() != options.Count)
                            throw new FormatException($"Lever '{path}': options '{value}' names an option twice.");
                        lever.Options = options;
                        break;
                    case "load":
                        if (!bool.TryParse(value.Trim(), out bool load)) throw new FormatException($"Lever '{path}': load '{value}' is not true or false.");
                        lever.Load = load;
                        break;
                    default:
                        throw new FormatException($"Lever '{path}': unknown key '{key}' (one of {string.Join(", ", Keys)}).");
                }
            }
            if (double.IsNaN(lever.Min) != double.IsNaN(lever.Max))
                throw new FormatException($"Lever '{path}': give both min and max.");
            if (lever.HasRange && !(lever.Min < lever.Max))
                throw new FormatException($"Lever '{path}': min {Fmt(lever.Min)} is not below max {Fmt(lever.Max)}.");
            if (!double.IsNaN(lever.Step) && !(lever.Step > 0))
                throw new FormatException($"Lever '{path}': step {Fmt(lever.Step)} is not above 0.");
            if (!double.IsNaN(lever.Step) && !lever.HasRange)
                throw new FormatException($"Lever '{path}': a step needs min and max.");
            if (lever.HasRange && lever.Options.Count > 0)
                throw new FormatException($"Lever '{path}': a lever has a range (min, max) or options, not both.");
            return lever;
        }

        /// <summary>Parses every record (empty when there is none); a path given twice fails.</summary>
        public static List<LeverRecord> ParseAll(IEnumerable<string> records)
        {
            var list = new List<LeverRecord>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (string r in records ?? Enumerable.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(r)) continue;
                var lever = Parse(r);
                if (!seen.Add(lever.Path)) throw new FormatException($"Lever '{lever.Path}' is given twice.");
                list.Add(lever);
            }
            return list;
        }

        /// <summary>The record written back (keys in <see cref="Keys"/> order, only those given).</summary>
        public override string ToString()
        {
            var sb = new StringBuilder(Path);
            var parts = new List<string>();
            if (Label != Path) parts.Add("label=" + Quote(Label));
            if (Unit.Length > 0) parts.Add("unit=" + Quote(Unit));
            if (!double.IsNaN(Min)) parts.Add("min=" + Fmt(Min));
            if (!double.IsNaN(Max)) parts.Add("max=" + Fmt(Max));
            if (!double.IsNaN(Step)) parts.Add("step=" + Fmt(Step));
            if (Options.Count > 0) parts.Add("options=" + Quote(string.Join("|", Options)));
            if (Group.Length > 0) parts.Add("group=" + Quote(Group));
            if (Load) parts.Add("load=true");
            if (parts.Count > 0) sb.Append(": ").Append(string.Join(" ", parts));
            return sb.ToString();
        }

        private static string Quote(string v) => v.IndexOfAny(new[] { ' ', '\t' }) >= 0 ? "\"" + v + "\"" : v;

        /// <summary>A number as a level is written: invariant culture, the shortest form that reads back the same.</summary>
        public static string Fmt(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        private static double Number(string path, string key, string value)
        {
            if (!double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) || double.IsNaN(d) || double.IsInfinity(d))
                throw new FormatException($"Lever '{path}': {key} '{value}' is not a number (a point for decimals: 1.5).");
            return d;
        }

        // key=value pairs; a value in double quotes may hold blanks
        private static IEnumerable<(string, string)> Pairs(string text, string path)
        {
            int i = 0;
            while (true)
            {
                while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
                if (i >= text.Length) yield break;
                int eq = text.IndexOf('=', i);
                if (eq < 0) throw new FormatException($"Lever '{path}': '{text.Substring(i)}' is not key=value.");
                string key = text.Substring(i, eq - i).Trim().ToLowerInvariant();
                if (key.Length == 0 || key.IndexOf(' ') >= 0) throw new FormatException($"Lever '{path}': '{text.Substring(i, eq - i)}' is not a key.");
                i = eq + 1;
                var value = new StringBuilder();
                if (i < text.Length && text[i] == '"')
                {
                    int end = text.IndexOf('"', i + 1);
                    if (end < 0) throw new FormatException($"Lever '{path}': a quote of '{key}' is not closed.");
                    value.Append(text, i + 1, end - i - 1);
                    i = end + 1;
                }
                else
                {
                    while (i < text.Length && !char.IsWhiteSpace(text[i])) value.Append(text[i++]);
                }
                yield return (key, value.ToString());
            }
        }
    }
}
