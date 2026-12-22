using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace SimuLean.Headless
{
    /// <summary>
    /// Where a model's start-up goes, phase by phase (wall-clock milliseconds): the factory's build passes and its start
    /// (<see cref="HeadlessModelFactory.Timing"/>), and in a scene run the Unity layer's phases around them (extraction,
    /// binding, the views' run start, the first advance). Measuring only: nothing here changes what is built or run.
    /// The phases are named by the constants below and reported in <see cref="Order"/> (<see cref="Format"/>: one line).
    /// </summary>
    public sealed class StartupTiming
    {
        /// <summary>The scene → config extraction (scene runs).</summary>
        public const string Extract = "extract";
        /// <summary>The model's data tables (snapshots, files or SQL read now).</summary>
        public const string Tables = "tables";
        /// <summary>The calendar, the transport network, travel matrices and walk grids.</summary>
        public const string Locations = "locations";
        /// <summary>Every element built by its handler (a storage's initial contents read and checked here).</summary>
        public const string Elements = "elements";
        /// <summary>The elements' user properties.</summary>
        public const string Properties = "properties";
        /// <summary>The model's lists.</summary>
        public const string Lists = "lists";
        /// <summary>Resource teams and each element's use of them.</summary>
        public const string Resources = "resources";
        /// <summary>The connections, wait limits and each type's post-build wiring.</summary>
        public const string Wiring = "wiring";
        /// <summary>The downtime generators.</summary>
        public const string Downtimes = "downtimes";
        /// <summary>The reactions and the model's KPIs.</summary>
        public const string Reactions = "reactions";
        /// <summary>The checks of the built model: expression names, KPI displays, admission watches.</summary>
        public const string Checks = "checks";
        /// <summary>The scene components bound to their engine objects (scene runs).</summary>
        public const string Bind = "bind";
        /// <summary>Every element started (<see cref="Element.Start"/>): a storage stores its initial contents here, each
        /// load with its view's look in a scene run.</summary>
        public const string StartElements = "start.elements";
        /// <summary>The team members and dispatchers started.</summary>
        public const string StartResources = "start.resources";
        /// <summary>The run's links reset (lists, transport and walk links, traffic) and the lists started (their first pulls).</summary>
        public const string StartLists = "start.lists";
        /// <summary>The downtime generators and reactions started.</summary>
        public const string StartDowntimes = "start.downtimes";
        /// <summary>The run monitor and the warm-up scheduled.</summary>
        public const string StartMonitor = "start.monitor";
        /// <summary>The views' run start (elements, team members, carriers; scene runs).</summary>
        public const string Views = "views";
        /// <summary>The first frame's advance of the clock (scene runs): the events at time 0 and after.</summary>
        public const string FirstAdvance = "first.advance";
        /// <summary>What a scene run's first frame spent outside the phases above (the calendar, the seed, a recorder).</summary>
        public const string Other = "other";

        /// <summary>Every phase in the order a scene run goes through them (a headless build has the factory's only).</summary>
        public static readonly IReadOnlyList<string> Order = new[]
        {
            Extract, Tables, Locations, Elements, Properties, Lists, Resources, Wiring, Downtimes, Reactions, Checks, Bind,
            StartElements, StartResources, StartLists, StartDowntimes, StartMonitor, Views, FirstAdvance, Other,
        };

        /// <summary>The phases <see cref="HeadlessModelFactory"/> times itself (build and start).</summary>
        public static readonly IReadOnlyList<string> FactoryPhases = new[]
        {
            Tables, Locations, Elements, Properties, Lists, Resources, Wiring, Downtimes, Reactions, Checks,
            StartElements, StartResources, StartLists, StartDowntimes, StartMonitor,
        };

        private readonly Dictionary<string, double> ms = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly List<string> extra = new List<string>();
        private readonly Dictionary<string, (int count, double ms)> byType = new Dictionary<string, (int, double)>(StringComparer.Ordinal);
        private readonly Stopwatch lap = new Stopwatch();

        /// <summary>Forgets every phase measured (a model built again starts a new breakdown).</summary>
        public void Clear()
        {
            ms.Clear();
            extra.Clear();
            byType.Clear();
            lap.Restart();
        }

        /// <summary>Starts a measured stretch: the next <see cref="Lap"/> counts from now.</summary>
        public void Restart() => lap.Restart();

        /// <summary>Adds the time since the last lap (or <see cref="Restart"/>) to <paramref name="phase"/> and starts the next.</summary>
        public void Lap(string phase)
        {
            Add(phase, lap.Elapsed.TotalMilliseconds);
            lap.Restart();
        }

        /// <summary>Adds <paramref name="milliseconds"/> to <paramref name="phase"/>.</summary>
        public void Add(string phase, double milliseconds)
        {
            if (string.IsNullOrEmpty(phase)) return;
            if (ms.TryGetValue(phase, out double now)) ms[phase] = now + milliseconds;
            else
            {
                ms[phase] = milliseconds;
                if (!Contains(Order, phase)) extra.Add(phase);
            }
        }

        /// <summary>One element's start, by its type (the breakdown of <see cref="StartElements"/>).</summary>
        public void AddElementStart(string type, double milliseconds)
        {
            type = type ?? "?";
            byType[type] = byType.TryGetValue(type, out var t) ? (t.count + 1, t.ms + milliseconds) : (1, milliseconds);
        }

        /// <summary>The time of <paramref name="phase"/> (0 when it was not measured).</summary>
        public double Of(string phase) => phase != null && ms.TryGetValue(phase, out double v) ? v : 0;

        /// <summary>True when <paramref name="phase"/> was measured.</summary>
        public bool Has(string phase) => phase != null && ms.ContainsKey(phase);

        /// <summary>The measured phases in <see cref="Order"/>, then any other, with their time.</summary>
        public IReadOnlyList<(string Phase, double Ms)> Phases
        {
            get
            {
                var list = new List<(string, double)>();
                foreach (string p in Order) if (ms.TryGetValue(p, out double v)) list.Add((p, v));
                foreach (string p in extra) list.Add((p, ms[p]));
                return list;
            }
        }

        /// <summary>The sum of the measured phases.</summary>
        public double TotalMs
        {
            get { double s = 0; foreach (var kv in ms) s += kv.Value; return s; }
        }

        /// <summary>The element types whose starts took longest, slowest first (at most <paramref name="count"/>).</summary>
        public IReadOnlyList<(string Type, int Count, double Ms)> SlowestElementTypes(int count = 3)
        {
            var list = new List<(string Type, int Count, double Ms)>();
            foreach (var kv in byType) list.Add((kv.Key, kv.Value.count, kv.Value.ms));
            list.Sort((a, b) => b.Ms.CompareTo(a.Ms));
            if (list.Count > count) list.RemoveRange(count, list.Count - count);
            return list;
        }

        /// <summary>The breakdown in one line: the total, each phase, and the slowest element types' starts.</summary>
        public string Format(string what = "Start-up")
        {
            var sb = new StringBuilder();
            sb.Append("[SimuLean] ").Append(what).Append(' ').Append(Ms(TotalMs)).Append(" ms:");
            bool first = true;
            foreach (var (phase, v) in Phases)
            {
                sb.Append(first ? " " : ", ").Append(phase).Append(' ').Append(Ms(v));
                first = false;
            }
            var slow = SlowestElementTypes();
            if (slow.Count > 0)
            {
                sb.Append(" | start.elements by type:");
                for (int i = 0; i < slow.Count; i++)
                    sb.Append(i == 0 ? " " : ", ").Append(slow[i].Type).Append(" x").Append(slow[i].Count).Append(' ').Append(Ms(slow[i].Ms));
            }
            return sb.ToString();
        }

        private static string Ms(double v) => v.ToString(v >= 10 ? "0" : "0.0", CultureInfo.InvariantCulture);

        private static bool Contains(IReadOnlyList<string> list, string s)
        {
            for (int i = 0; i < list.Count; i++) if (list[i] == s) return true;
            return false;
        }
    }
}
