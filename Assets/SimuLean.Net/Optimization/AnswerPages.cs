using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using SimuLean.Data;

namespace SimuLean.Optimization
{
    /// <summary>
    /// Answers an agent's tool can read whole: an MCP client keeps an answer up to ~50 KB (as it shows it, indented) and
    /// spills a larger one to a file the agent may not read. A study's answer above <see cref="MaxChars"/> becomes a table of
    /// its first scenarios with the arguments that page through all of them (<see cref="Study"/>); nothing is dropped —
    /// every scenario's entry is one page away, every digit and every run with <c>detail=full</c>, and the exports are
    /// unchanged. A tree answer (<c>simulean_model</c>) above it comes a page at a time (<see cref="Parts"/>; <see cref="Join"/>
    /// puts the pages back together). <see cref="SizeOf"/> measures an answer as the client shows it.
    /// </summary>
    public static class AnswerPages
    {
        /// <summary>The characters of an answer (indented, as the client shows it) above which it is paged or cut.</summary>
        public const int MaxChars = 40000;

        /// <summary>The scenarios a page or a table gives when <c>top</c> is not given.</summary>
        public const int DefaultTop = 25;

        /// <summary>The length of <paramref name="value"/> (dictionaries, lists, scalars) written as indented JSON — two
        /// spaces per level, <c>"key": value</c> —, as an MCP client shows a command's answer.</summary>
        public static int SizeOf(object value)
        {
            var sb = new StringBuilder(4096);
            Indented(sb, value, 0);
            return sb.Length;
        }

        // the length of a value written at this depth (its inner lines indented as they would be there)
        private static int SizeAt(object value, int depth)
        {
            var sb = new StringBuilder(1024);
            Indented(sb, value, depth);
            return sb.Length;
        }

        private static void Indented(StringBuilder sb, object v, int depth)
        {
            switch (v)
            {
                case IDictionary dict:
                    if (dict.Count == 0) { sb.Append("{}"); return; }
                    sb.Append('{');
                    bool first = true;
                    foreach (DictionaryEntry e in dict)
                    {
                        sb.Append(first ? "\n" : ",\n").Append(' ', 2 * (depth + 1));
                        first = false;
                        sb.Append(MiniJson.Serialize(Convert.ToString(e.Key, CultureInfo.InvariantCulture))).Append(": ");
                        Indented(sb, e.Value, depth + 1);
                    }
                    sb.Append('\n').Append(' ', 2 * depth).Append('}');
                    return;
                case IEnumerable list when !(v is string):
                    var items = list.Cast<object>().ToList();
                    if (items.Count == 0) { sb.Append("[]"); return; }
                    sb.Append('[');
                    for (int i = 0; i < items.Count; i++)
                    {
                        sb.Append(i == 0 ? "\n" : ",\n").Append(' ', 2 * (depth + 1));
                        Indented(sb, items[i], depth + 1);
                    }
                    sb.Append('\n').Append(' ', 2 * depth).Append(']');
                    return;
                default:
                    sb.Append(MiniJson.Serialize(v));
                    return;
            }
        }

        /// <summary>
        /// A study's answer (<see cref="StudySpec.Answer"/>) as an agent can read it. Without <paramref name="top"/>,
        /// <paramref name="offset"/> or <paramref name="sort"/> an answer within <paramref name="maxChars"/> is returned as
        /// it is; a larger one keeps <c>settings</c>, <c>errors</c> and <c>warnings</c> and replaces <c>scenarios</c> with
        /// <c>table</c> — the first <see cref="DefaultTop"/> scenarios by the first metric (ascending; plan order without
        /// metrics), each metric's mean and half-width — and <c>page</c>, which says it is cut and how to read the rest. With
        /// them, <c>scenarios</c> holds the page: the scenarios from <paramref name="offset"/> (0-based), at most
        /// <paramref name="top"/> (0 = <see cref="DefaultTop"/>; fewer when they would not fit), in plan order or by
        /// <paramref name="sort"/> (a metric; <c>-metric</c> or <c>metric desc</c> descending, a run without a value
        /// last), whole as the answer gives them; <c>page</c> gives the total, the offset, the count and the exact
        /// arguments of the next page (<paramref name="more"/>, the command that reads the pages, followed by
        /// <c>top= offset= sort=</c>). Walking the pages from offset 0 gives every scenario of the answer once.
        /// </summary>
        public static Dictionary<string, object> Study(Dictionary<string, object> answer, int top = 0, string sort = "", int offset = 0,
                                                       string more = null, int maxChars = MaxChars)
        {
            if (answer == null) throw new ArgumentNullException(nameof(answer));
            if (top < 0) throw new ArgumentException($"top: {top} — how many scenarios a page gives (> 0; 0 = {DefaultTop}).");
            if (offset < 0) throw new ArgumentException($"offset: {offset} — the first scenario of a page, from 0.");
            bool asked = top > 0 || offset > 0 || !string.IsNullOrWhiteSpace(sort);
            var scenarios = (answer.TryGetValue("scenarios", out object s) ? s as IEnumerable : null)?.Cast<object>().ToList() ?? new List<object>();
            var metrics = MetricNames(scenarios);
            var (metric, descending) = SortOf(sort, metrics);
            int whole = asked ? 0 : SizeOf(answer);
            if (!asked && whole <= maxChars) return answer;

            string reader = string.IsNullOrWhiteSpace(more) ? "the same command" : more.Trim();
            var ordered = Ordered(scenarios, metric, descending);
            string order = metric == null ? "plan order" : $"{metric} {(descending ? "descending" : "ascending")}";
            string sortArg = metric == null ? "" : metric.Contains(" ") ? $" sort='{(descending ? "-" : "")}{metric}'" : $" sort={(descending ? "-" : "")}{metric}";
            var result = answer.Where(kv => kv.Key != "scenarios").ToDictionary(kv => kv.Key, kv => kv.Value);

            if (!asked)
            {
                // too large and no page asked: a table of the first ones, sorted by the first metric
                if (metric == null && metrics.Count > 0) { metric = metrics[0]; descending = false; ordered = Ordered(scenarios, metric, false); order = $"{metric} ascending"; sortArg = $" sort={metric}"; }
                for (int rows = Math.Min(DefaultTop, ordered.Count); ; rows = Math.Max(1, rows * 3 / 4))
                {
                    result["table"] = Table(ordered.Take(rows).ToList(), metrics, ComparedWith(scenarios) != null);
                    result["page"] = new Dictionary<string, object>
                    {
                        ["scenarios"] = scenarios.Count, ["offset"] = 0, ["shown"] = rows, ["sort"] = order,
                        ["truncated"] = true,
                        ["next"] = $"{reader} top={rows} offset=0{sortArg}",
                        ["note"] = $"The answer has {scenarios.Count} scenarios (~{whole / 1000} KB, over the ~{maxChars / 1000} KB a tool answer holds): " +
                                   $"table gives the first {rows} by {order}" + (metrics.Count > 0 ? ", each metric's mean and half-width (±)" : "") +
                                   (metrics.Count > 0 && ComparedWith(scenarios) is string to ? $", and its paired difference with '{to}' (diff, ±)" : "") + ". " +
                                   $"Every scenario's whole entry, a page at a time: next (then offset={rows}, {2 * rows}, … up to {scenarios.Count}); " +
                                   "another order: sort=<metric> (-<metric> descending); every digit, each run's end reason and metric values: detail=full; " +
                                   "every run in files: simulean_results action=export formats=csv (or json; under SimuLeanResults/).",
                    };
                    if (rows <= 1 || SizeOf(result) <= maxChars) return result;
                }
            }

            int count = Math.Min(top > 0 ? top : DefaultTop, Math.Max(0, ordered.Count - offset));
            bool shrunk = false;
            while (true)
            {
                var slice = ordered.Skip(offset).Take(count).ToList();
                result["scenarios"] = slice;
                var page = new Dictionary<string, object>
                {
                    ["scenarios"] = scenarios.Count, ["offset"] = offset, ["shown"] = slice.Count, ["sort"] = order,
                    ["truncated"] = offset > 0 || offset + slice.Count < scenarios.Count,
                };
                if (offset + slice.Count < scenarios.Count)
                    page["next"] = $"{reader} top={Math.Max(1, slice.Count)} offset={offset + slice.Count}{sortArg}";
                var notes = new List<string>();
                if (offset >= scenarios.Count && scenarios.Count > 0) notes.Add($"offset {offset} is past the last scenario ({scenarios.Count} in all, from offset 0).");
                if (shrunk) notes.Add($"{slice.Count} scenario(s) at a time fit in ~{maxChars / 1000} KB (top={(top > 0 ? top : DefaultTop)} asked).");
                if (page.ContainsKey("next")) notes.Add("The rest: next, until a page has no next.");
                result["page"] = page;
                if (notes.Count > 0) page["note"] = string.Join(" ", notes);
                if (slice.Count <= 1 || SizeOf(result) <= maxChars)
                {
                    if (slice.Count == 1 && SizeOf(result) > maxChars)
                        page["note"] = (page.TryGetValue("note", out object n) ? n + " " : "") +
                                       $"This one scenario is ~{SizeOf(result) / 1000} KB: detail=metrics (without the elements' KPIs) is smaller; " +
                                       "every number is in simulean_results action=export.";
                    return result;
                }
                count = Math.Max(1, Math.Min(slice.Count - 1, (int)(slice.Count * (double)maxChars / SizeOf(result) * 0.95)));
                shrunk = true;
            }
        }

        // ── a tree answer (simulean_model) in parts ──────────────────────

        /// <summary>
        /// A tree answer — sections of lists and blocks, as <c>simulean_model</c> gives them (<c>clock</c>, <c>elements</c>,
        /// <c>teams</c>, <c>network</c>…) — as an agent can read it. With <paramref name="offset"/> 0 an answer within
        /// <paramref name="maxChars"/> is returned as it is. A larger one, or any <paramref name="offset"/> &gt; 0, is cut into
        /// parts in the answer's order — each item of a section that is a list (an element, a team), each entry of a section
        /// that is a block (<c>clock.horizon</c>) or each item of a list inside a block (<c>network.nodes</c>), a scalar section
        /// whole — and a page holds the parts from <paramref name="offset"/> that fit, in the answer's own shape (a section with
        /// only this page's items), with <c>page</c> first: the parts in all, the offset, how many it shows, what it holds
        /// (<c>elements 1–40 of 312</c>), every section's parts (<c>contents</c>) and the exact arguments of the next page
        /// (<paramref name="more"/> followed by <c>offset=</c>). Walking the pages from offset 0 until a page has no
        /// <c>next</c> and joining them (<see cref="Join"/>: lists concatenated, blocks merged) gives the whole answer. A part
        /// larger than a page is a page of its own. <paramref name="narrow"/> says, in the notes, how to ask for less (default:
        /// a model's <c>object=</c> / <c>parameters=false</c>); <paramref name="measure"/> sizes the answer and its pages
        /// (default <see cref="SizeOf"/>) for a caller that measures its answers its own way.
        /// </summary>
        public static Dictionary<string, object> Parts(IDictionary<string, object> answer, int offset = 0, string more = null, int maxChars = MaxChars,
                                                       string narrow = null, Func<object, int> measure = null)
        {
            if (answer == null) throw new ArgumentNullException(nameof(answer));
            if (offset < 0) throw new ArgumentException($"offset: {offset} — the first part of a page, from 0.");
            measure = measure ?? SizeOf;
            narrow = string.IsNullOrWhiteSpace(narrow) ? "One object whole: object=<its name>; the structure only: parameters=false." : narrow.Trim();
            int whole = measure(answer);
            if (offset == 0 && whole <= maxChars)
                return answer as Dictionary<string, object> ?? answer.ToDictionary(kv => kv.Key, kv => kv.Value);

            var parts = PartsOf(answer);
            string reader = string.IsNullOrWhiteSpace(more) ? "the same command" : more.Trim();
            var contents = new Dictionary<string, object>();
            foreach (var p in parts) contents[p.Section] = (contents.TryGetValue(p.Section, out object c) ? (int)c : 0) + 1;

            // the parts that fit by their sizes as written at their depth, then checked on the page itself
            int budget = maxChars - 1500 - 40 * contents.Count;
            int count = 0;
            for (int i = offset, used = 0; i < parts.Count; i++)
            {
                used += parts[i].Size;
                if (count > 0 && used > budget) break;
                count++;
            }
            while (true)
            {
                var page = Page(parts, offset, count, contents, reader, whole, maxChars, narrow);
                int size = measure(page);
                if (count <= 1 || size <= maxChars)
                {
                    if (count == 1 && size > maxChars)
                    {
                        var pg = (Dictionary<string, object>)page["page"];
                        pg["note"] = (pg.TryGetValue("note", out object n) ? n + " " : "") +
                                     $"This one part is ~{size / 1000} KB. {narrow}";
                    }
                    return page;
                }
                count = Math.Max(1, Math.Min(count - 1, (int)(count * (double)maxChars / size * 0.95)));
            }
        }

        /// <summary>The pages of <see cref="Parts"/> joined back, section by section (lists concatenated, blocks merged;
        /// <c>page</c> left out): walked from offset 0, the whole answer.</summary>
        public static Dictionary<string, object> Join(IEnumerable<IDictionary<string, object>> pages)
        {
            var whole = new Dictionary<string, object>();
            foreach (var page in pages)
                foreach (var kv in page)
                {
                    if (kv.Key == "page") continue;
                    if (!whole.TryGetValue(kv.Key, out object have)) whole[kv.Key] = Copy(kv.Value);
                    else if (have is List<object> list && IsList(kv.Value)) list.AddRange(((IEnumerable)kv.Value).Cast<object>());
                    else if (have is Dictionary<string, object> block && kv.Value is IDictionary entries)
                        foreach (DictionaryEntry e in entries)
                        {
                            string k = Convert.ToString(e.Key, CultureInfo.InvariantCulture);
                            if (block.TryGetValue(k, out object sub) && sub is List<object> subList && IsList(e.Value))
                                subList.AddRange(((IEnumerable)e.Value).Cast<object>());
                            else block[k] = Copy(e.Value);
                        }
                    else whole[kv.Key] = kv.Value;
                }
            return whole;

            // a list or block later pages extend: a copy of its own (the pages are not changed)
            object Copy(object v)
            {
                if (v is IDictionary d)
                {
                    var c = new Dictionary<string, object>();
                    foreach (DictionaryEntry e in d)
                        c[Convert.ToString(e.Key, CultureInfo.InvariantCulture)] = IsList(e.Value) ? ((IEnumerable)e.Value).Cast<object>().ToList() : e.Value;
                    return c;
                }
                return IsList(v) ? ((IEnumerable)v).Cast<object>().ToList() : v;
            }
        }

        private sealed class Part
        {
            public string Section, Entry;   // Entry: its key inside a block section (null: an item of a list section, or a scalar section)
            public bool Item;               // an item of a list (the section's, or its Entry's inside a block)
            public object Value;
            public int Size;
        }

        private static bool IsList(object v) => v is IEnumerable && !(v is string) && !(v is IDictionary);

        private static List<Part> PartsOf(IDictionary<string, object> answer)
        {
            var parts = new List<Part>();
            foreach (var kv in answer)
            {
                int key = kv.Key.Length + 8;
                if (kv.Value is IDictionary block && block.Count > 0)
                    foreach (DictionaryEntry e in block)
                    {
                        string entry = Convert.ToString(e.Key, CultureInfo.InvariantCulture);
                        var items = IsList(e.Value) ? ((IEnumerable)e.Value).Cast<object>().ToList() : null;
                        if (items != null && items.Count > 0)
                            parts.AddRange(items.Select(x => new Part { Section = kv.Key, Entry = entry, Item = true, Value = x, Size = SizeAt(x, 3) + 8 + key }));
                        else
                            parts.Add(new Part { Section = kv.Key, Entry = entry, Value = e.Value, Size = SizeAt(e.Value, 2) + entry.Length + 10 + key });
                    }
                else if (IsList(kv.Value) && ((IEnumerable)kv.Value).Cast<object>().Any())
                    parts.AddRange(((IEnumerable)kv.Value).Cast<object>().Select(x => new Part { Section = kv.Key, Item = true, Value = x, Size = SizeAt(x, 2) + 6 }));
                else
                    parts.Add(new Part { Section = kv.Key, Value = kv.Value, Size = SizeAt(kv.Value, 1) + key });
            }
            return parts;
        }

        private static Dictionary<string, object> Page(List<Part> parts, int offset, int count, Dictionary<string, object> contents,
                                                       string reader, int whole, int maxChars, string narrow)
        {
            var slice = parts.Skip(offset).Take(count).ToList();
            var info = new Dictionary<string, object>
            {
                ["parts"] = parts.Count, ["offset"] = offset, ["shown"] = slice.Count,
                ["truncated"] = offset > 0 || offset + slice.Count < parts.Count,
            };
            var result = new Dictionary<string, object> { ["page"] = info };
            foreach (var p in slice)
            {
                if (p.Entry == null)
                {
                    if (!p.Item) { result[p.Section] = p.Value; continue; }
                    if (!(result.TryGetValue(p.Section, out object l) && l is List<object> list)) result[p.Section] = list = new List<object>();
                    list.Add(p.Value);
                    continue;
                }
                if (!(result.TryGetValue(p.Section, out object b) && b is Dictionary<string, object> block)) result[p.Section] = block = new Dictionary<string, object>();
                if (!p.Item) { block[p.Entry] = p.Value; continue; }
                if (!(block.TryGetValue(p.Entry, out object sl) && sl is List<object> subList)) block[p.Entry] = subList = new List<object>();
                subList.Add(p.Value);
            }
            // what this page holds: each section's parts here, numbered from 1 within the section
            var holds = new List<string>();
            foreach (var group in slice.Select((p, i) => (p, i: offset + i)).GroupBy(x => x.p.Section))
            {
                int first = parts.FindIndex(p => p.Section == group.Key);
                int total = (int)contents[group.Key];
                int from = group.First().i - first + 1, to = group.Last().i - first + 1;
                holds.Add(total == 1 ? group.Key : from == 1 && to == total ? $"{group.Key} (all {total})" : $"{group.Key} {from}–{to} of {total}");
            }
            info["holds"] = string.Join(", ", holds);
            info["contents"] = contents;
            var notes = new List<string>();
            if (offset >= parts.Count) notes.Add($"offset {offset} is past the last part ({parts.Count} in all, from offset 0).");
            if (offset + slice.Count < parts.Count)
            {
                info["next"] = $"{reader} offset={offset + slice.Count}";
                notes.Add($"The answer (~{whole / 1000} KB) is over the ~{maxChars / 1000} KB a tool answer holds: it comes in {parts.Count} parts " +
                          "(each item of a list — an element, a team, a field… — one part; a block such as the clock one part per entry), a page at a time. " +
                          "The rest: next, until a page has no next; contents counts every section's parts. " + narrow);
            }
            if (notes.Count > 0) info["note"] = string.Join(" ", notes);
            return result;
        }

        // the named metrics of the answer's scenarios, in their order
        private static List<string> MetricNames(List<object> scenarios)
        {
            var names = new List<string>();
            foreach (var sc in scenarios)
                if (sc is IDictionary d && d["metrics"] is IDictionary m)
                    foreach (DictionaryEntry e in m)
                    {
                        string k = Convert.ToString(e.Key, CultureInfo.InvariantCulture);
                        if (!names.Contains(k)) names.Add(k);
                    }
            return names;
        }

        /// <summary>The metric and the direction of <paramref name="sort"/>: <c>out</c>, <c>-out</c> or <c>out desc</c>
        /// (<c>out asc</c> ascending); empty = none (plan order). An unknown metric fails, naming the metrics.</summary>
        private static (string metric, bool descending) SortOf(string sort, List<string> metrics)
        {
            string t = (sort ?? "").Trim();
            if (t.Length == 0) return (null, false);
            bool desc = false;
            if (metrics.Contains(t)) return (t, false);   // a name may end in " desc" or begin with a sign
            if (t.StartsWith("-", StringComparison.Ordinal)) { desc = true; t = t.Substring(1).Trim(); }
            else if (t.StartsWith("+", StringComparison.Ordinal)) t = t.Substring(1).Trim();
            if (metrics.Contains(t)) return (t, desc);
            if (t.EndsWith(" desc", StringComparison.OrdinalIgnoreCase)) { desc = true; t = t.Substring(0, t.Length - 5).Trim(); }
            else if (t.EndsWith(" asc", StringComparison.OrdinalIgnoreCase)) t = t.Substring(0, t.Length - 4).Trim();
            if (metrics.Count == 0)
                throw new ArgumentException($"sort: '{sort}' — the study has no named metrics to sort by (give metrics=, or page in plan order with top / offset).");
            string found = metrics.FirstOrDefault(m => m == t) ?? metrics.FirstOrDefault(m => string.Equals(m, t, StringComparison.OrdinalIgnoreCase));
            if (found == null)
                throw new ArgumentException($"sort: no metric '{t}' — one of {string.Join(", ", metrics)} (-metric or 'metric desc' descending)." +
                                            Serialization.NameSuggestions.DidYouMean(t, metrics));
            return (found, desc);
        }

        private static List<object> Ordered(List<object> scenarios, string metric, bool descending)
        {
            if (metric == null) return scenarios.ToList();
            double? Key(object sc) => sc is IDictionary d && d["metrics"] is IDictionary m && m[metric] is IDictionary iv && iv["mean"] != null
                ? Convert.ToDouble(iv["mean"], CultureInfo.InvariantCulture) : (double?)null;
            var withKey = scenarios.Select(sc => (sc, key: Key(sc))).ToList();
            var known = withKey.Where(x => x.key.HasValue);
            known = descending ? known.OrderByDescending(x => x.key.Value) : known.OrderBy(x => x.key.Value);   // stable
            return known.Concat(withKey.Where(x => !x.key.HasValue)).Select(x => x.sc).ToList();
        }

        // the table of a cut answer: a row per scenario — its name, then each metric's mean and half-width (or its completed
        // runs when there are no metrics), to the compact answer's digits; and, of a study with a reference, its paired
        // difference with it
        private static Dictionary<string, object> Table(List<object> scenarios, List<string> metrics, bool paired)
        {
            var columns = new List<object> { "scenario" };
            if (metrics.Count == 0) columns.Add("runs ok");
            foreach (string m in metrics) { columns.Add(m); columns.Add(m + " ±"); if (paired) { columns.Add(m + " diff"); columns.Add(m + " diff ±"); } }
            var rows = new List<object>();
            foreach (IDictionary sc in scenarios.OfType<IDictionary>())
            {
                var row = new List<object> { sc["scenario"] };
                if (metrics.Count == 0) row.Add(sc["runs"] is IDictionary r ? r["ok"] : null);
                foreach (string m in metrics)
                {
                    var iv = sc["metrics"] is IDictionary ms && ms.Contains(m) ? ms[m] as IDictionary : null;
                    row.Add(Short(iv?["mean"]));
                    row.Add(Short(iv?["halfWidth"]));
                    if (!paired) continue;
                    var diff = sc.Contains("paired") && sc["paired"] is IDictionary p && p["metrics"] is IDictionary ds && ds.Contains(m) ? ds[m] as IDictionary : null;
                    row.Add(Short(diff?["diff"]));
                    row.Add(Short(diff?["halfWidth"]));
                }
                rows.Add(row);
            }
            return new Dictionary<string, object> { ["columns"] = columns, ["rows"] = rows };
        }

        // the scenario the others are compared with (compareTo), null when none is
        private static string ComparedWith(List<object> scenarios)
            => scenarios.OfType<IDictionary>().Where(s => s.Contains("paired")).Select(s => (s["paired"] as IDictionary)?["to"] as string).FirstOrDefault();

        private static object Short(object v) => v is double d ? StudySpec.Significant(d, StudySpec.CompactDigits) : v;
    }
}
