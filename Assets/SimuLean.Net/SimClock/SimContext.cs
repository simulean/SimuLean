using System.Collections.Generic;
using SimuLean.Stochastics.Streams;
using SimuLean.Collections;

namespace SimuLean
{
    /// <summary>
    /// The parameter values of a model's elements, as the model was built — the catalog keys a study varies and
    /// <c>simulean_params</c> lists (<c>takt.constantValue</c>, <c>capacity</c>, <c>properties.rate</c>). Read by the
    /// expression function <c>param('Element', 'key')</c>; constant during a run.
    /// </summary>
    public interface IElementParameters
    {
        /// <summary>The value of <paramref name="key"/> of the element named <paramref name="element"/>: a number, or a
        /// text in <paramref name="text"/> (a choice, a text setting). Returns why there is none (no such element, no such
        /// key — with the closest names —, several values), or null.</summary>
        string Get(string element, string key, out double number, out string text);
    }

    /// <summary>
    /// Per-model simulation context owned by a <see cref="SimClock"/>.
    /// Replaces the former process-wide static element registry so that many models
    /// (e.g. parallel headless GA evaluations) can coexist without sharing state,
    /// and provides the model's random streams: one per stochastic source, each derived from the
    /// model seed and the source's stable key (owner element name + purpose), see
    /// <see cref="CreateRandomStream(string, string)"/>.
    /// </summary>
    public class SimContext
    {
        private readonly List<Element> elements = new List<Element>();
        private readonly List<SimList> lists = new List<SimList>();
        private readonly object sync = new object();
        private readonly IRandomEngine rootEngine;
        // Stream keys handed out since the last (re)seed → occurrence count (duplicate keys get "#n").
        private readonly Dictionary<string, int> streamKeys = new Dictionary<string, int>();

        /// <summary>The clock this context belongs to.</summary>
        public SimClock Clock { get; }

        // the entries, exits and places promised so far, of the whole model: unchanged = nothing moved
        internal long Moves;

        /// <summary>
        /// Per-model parameters accessible to output-routing strategies (formerly the
        /// process-wide static <c>GeneralLink.GlobalModelParameters</c>). Kept per-context
        /// so parallel headless models never share routing state. Populate before a run;
        /// <see cref="GeneralLink"/> passes it into every <c>OutputStrategyContext</c>.
        /// Values are typed <see cref="ParameterValue"/>s (int / double / bool / string)
        /// rather than boxed <c>object</c>, so numeric/boolean parameters never allocate.
        /// </summary>
        public Dictionary<string, ParameterValue> ModelParameters { get; } = new Dictionary<string, ParameterValue>();

        /// <summary>
        /// Calendar that maps simulation time to dates (start date + seconds per unit).
        /// Defaults to <see cref="SimCalendar.Default"/>; set it before building
        /// date-driven data (order books, downtime traces, shifts).
        /// </summary>
        public SimCalendar Calendar { get; set; } = SimCalendar.Default;

        /// <summary>The model's holidays (dates): the working calendar shared by every shift — a shift
        /// pattern skips them as it skips its own. Set before building the shifts.</summary>
        public System.Collections.Generic.ISet<System.DateTime> Holidays { get; } = new System.Collections.Generic.HashSet<System.DateTime>();

        /// <summary>True when <paramref name="date"/>'s day is one of the model's <see cref="Holidays"/>.</summary>
        public bool IsHoliday(System.DateTime date) => Holidays.Contains(date.Date);

        /// <summary>The model's named data tables: the snapshot taken at the run's start, read-only.</summary>
        public SimuLean.Data.ModelData Data { get; internal set; } = new SimuLean.Data.ModelData();

        /// <summary>How the run is going / ended: end condition, end reason, deadlock (set by the run monitor).</summary>
        public RunStatus Run { get; } = new RunStatus();

        private SimuLean.Signals.SignalHub signals;
        /// <summary>The model's signal table: subscriptions made when the model is built; created on first use,
        /// so a model without reactions has none.</summary>
        public SimuLean.Signals.SignalHub Signals => signals ?? (signals = new SimuLean.Signals.SignalHub(Clock));
        /// <summary>The signal table if the model has one, else null (for views: reading it creates nothing).</summary>
        public SimuLean.Signals.SignalHub SignalsIfAny => signals;

        /// <summary>
        /// Model seed of this run. Every random stream derives from it (and from its owner's key).
        /// A clock built without a seed draws a fresh one (<see cref="NewRandomSeed"/>); read it here
        /// to reproduce the run (<c>new SimClock(seed)</c> or <see cref="Reseed"/>).
        /// </summary>
        public int Seed { get; private set; }

        internal SimContext(SimClock clock, int? seed)
        {
            Clock = clock;
            Seed  = seed ?? NewRandomSeed();
            rootEngine = new DefaultRandomEngine(Seed);
        }

        /// <summary>
        /// Sets a new model seed for the next run of a reused clock (the Unity scene clock reseeds
        /// before every Run / Restart). Resets the root engine and the stream-key bookkeeping, so
        /// samplers created afterwards get exactly the streams a fresh <c>new SimClock(seed)</c>
        /// would give them. Streams handed out before keep their state: reseed before building.
        /// </summary>
        public void Reseed(int seed)
        {
            lock (sync)
            {
                Seed = seed;
                rootEngine.SetSeed(seed);
                streamKeys.Clear();
            }
        }

        private readonly Dictionary<string, SimuLean.Resources.ResourceDispatcher> teams = new Dictionary<string, SimuLean.Resources.ResourceDispatcher>();

        /// <summary>Registers a resource team under <paramref name="name"/> (its name and its config id): expressions read it
        /// with <c>team('Welders', 'free')</c>.</summary>
        public void RegisterTeam(string name, SimuLean.Resources.ResourceDispatcher team)
        {
            if (string.IsNullOrEmpty(name) || team == null) return;
            lock (sync) if (!teams.ContainsKey(name)) teams[name] = team;
        }

        /// <summary>The resource team called <paramref name="name"/>, or null.</summary>
        public SimuLean.Resources.ResourceDispatcher FindTeam(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            lock (sync) return teams.TryGetValue(name, out var d) ? d : null;
        }

        /// <summary>The names of the registered teams.</summary>
        public IReadOnlyList<string> TeamNames { get { lock (sync) return new List<string>(teams.Keys); } }

        /// <summary>Forgets the teams (a model built again on this context).</summary>
        public void ClearTeams() { lock (sync) teams.Clear(); }

        private readonly Dictionary<Element, List<SimuLean.Downtime.ShiftDowntime>> shifts = new Dictionary<Element, List<SimuLean.Downtime.ShiftDowntime>>();

        /// <summary>Notes a shift that runs on its target (a shift calls it when it starts): <see cref="WorkTime"/> reads it.</summary>
        public void RegisterShift(SimuLean.Downtime.ShiftDowntime shift)
        {
            if (shift?.Target == null) return;
            lock (sync)
            {
                if (!shifts.TryGetValue(shift.Target, out var list)) shifts[shift.Target] = list = new List<SimuLean.Downtime.ShiftDowntime>(1);
                if (!list.Contains(shift)) list.Add(shift);
            }
        }

        /// <summary>The working time of <paramref name="element"/> from model time <paramref name="from"/> to
        /// <paramref name="to"/>: the time inside the working windows of every shift running on it (the element works when
        /// all of them do); <c>to - from</c> without a shift; negative when <paramref name="to"/> is before
        /// <paramref name="from"/>. A replay holds a job or anchors its end in calendar time with it while the shift
        /// pauses the work (<c>worktime(now(), t)</c>).</summary>
        public double WorkTime(Element element, double from, double to)
        {
            if (to < from) return -WorkTime(element, to, from);
            List<SimuLean.Downtime.ShiftDowntime> list;
            lock (sync) list = element != null && shifts.TryGetValue(element, out var l) ? new List<SimuLean.Downtime.ShiftDowntime>(l) : null;
            if (list == null || list.Count == 0 || to == from) return to - from;
            System.DateTime a = Calendar.ToDateTime(from), b = Calendar.ToDateTime(to);
            List<(System.DateTime start, System.DateTime end)> working = null;
            foreach (var shift in list)
            {
                var windows = shift.Pattern.MergedWindows(a, b);
                working = working == null ? windows : Intersect(working, windows);
            }
            double seconds = 0;
            foreach (var (s, e) in working)
            {
                System.DateTime s1 = s < a ? a : s, e1 = e > b ? b : e;
                if (e1 > s1) seconds += (e1 - s1).TotalSeconds;
            }
            return Calendar.FromSeconds(seconds);
        }

        private static List<(System.DateTime, System.DateTime)> Intersect(List<(System.DateTime start, System.DateTime end)> x, List<(System.DateTime start, System.DateTime end)> y)
        {
            var r = new List<(System.DateTime, System.DateTime)>();
            int i = 0, j = 0;
            while (i < x.Count && j < y.Count)
            {
                System.DateTime s = x[i].start > y[j].start ? x[i].start : y[j].start;
                System.DateTime e = x[i].end < y[j].end ? x[i].end : y[j].end;
                if (e > s) r.Add((s, e));
                if (x[i].end < y[j].end) i++; else j++;
            }
            return r;
        }

        private readonly List<ModelWarning> modelWarnings = new List<ModelWarning>();

        /// <summary>What the model warned about while it ran (a routing index that names no output, an
        /// expression that read an item label the item did not have...), in order, at most <see cref="MaxModelWarnings"/>; each
        /// is also logged through <see cref="SimLog.Warning"/>. The diagnosis reports them.</summary>
        public IReadOnlyList<string> ModelWarnings { get { lock (sync) return modelWarnings.ConvertAll(w => w.Text); } }

        /// <summary>The same warnings with how often each happened (<see cref="ModelWarning.Times"/>).</summary>
        public IReadOnlyList<ModelWarning> CountedWarnings { get { lock (sync) return modelWarnings.ToArray(); } }

        /// <summary>The warnings a model keeps (<see cref="ModelWarnings"/>); the next ones are still logged.</summary>
        public const int MaxModelWarnings = 200;

        /// <summary>Logs <paramref name="message"/> as a warning of this model (<see cref="ModelWarnings"/>). Callers warn once
        /// per cause, so it never repeats per item; a cause that can happen again keeps what this returns and counts on it.</summary>
        public ModelWarning Warn(string message)
        {
            var warning = new ModelWarning(message);
            lock (sync) { if (modelWarnings.Count < MaxModelWarnings) modelWarnings.Add(warning); }
            SimLog.Warning(message);
            return warning;
        }

        // the warnings told once per cause that several objects share (the formula of each slot of a station)
        private readonly Dictionary<(string, string, string), ModelWarning> toldOf = new Dictionary<(string, string, string), ModelWarning>();

        /// <summary>The warning told of <paramref name="cause"/> (<see cref="Tell"/>), or null.</summary>
        internal ModelWarning Told((string, string, string) cause) { lock (sync) return toldOf.TryGetValue(cause, out var w) ? w : null; }

        /// <summary><see cref="Warn"/>, kept under <paramref name="cause"/> so that whoever meets it again counts on it.</summary>
        internal ModelWarning Tell((string, string, string) cause, string message)
        {
            var warning = Warn(message);
            lock (sync) toldOf[cause] = warning;
            return warning;
        }

        /// <summary>True while a value is only looked at (<see cref="Look"/>).</summary>
        internal bool Looking { get; private set; }
        private bool notThere;
        internal void NotThere() => notThere = true;

        /// <summary>A value that is read only to tell something of the model, before the model reads it itself: a label that is not
        /// there yet tells and counts nothing, and what cannot be worked out stops no run. NaN when it is not known.</summary>
        internal double Look(System.Func<double> value)
        {
            bool before = Looking;
            Looking = true; notThere = false;
            try { double v = value(); return notThere ? double.NaN : v; }
            catch (System.InvalidOperationException) { return double.NaN; }
            finally { Looking = before; notThere = false; }
        }

        /// <summary>An item left the model: (where, item) — absorbed by a sink, or consumed by a Combiner without batch mode.
        /// What waits for an item to get somewhere listens to it: resources released at an element
        /// (<c>processBy.release = AtElement</c>) come back here when their item never reaches that element.</summary>
        public event System.Action<Element, Item> ItemLeftModel;

        internal void RaiseItemLeftModel(Element where, Item item) => ItemLeftModel?.Invoke(where, item);

        /// <summary>Forgets the warnings (a model built again on this context).</summary>
        public void ClearWarnings() { lock (sync) { modelWarnings.Clear(); toldOf.Clear(); } }

        /// <summary>Registers an element with this model (called by the Element constructor).</summary>
        internal void Register(Element element)
        {
            lock (sync) { elements.Add(element); byName = null; }
        }

        private Dictionary<string, Element> byName;

        /// <summary>The model's element called <paramref name="name"/> — the first one created of that name (a station
        /// before its own parts) — or null (expressions that read other elements). A named port is also found by its path
        /// name <c>Owner.Port</c> (<c>stat('line.seats', 'input')</c>).</summary>
        public Element FindElement(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            lock (sync)
            {
                if (byName == null)
                {
                    byName = new Dictionary<string, Element>();
                    foreach (var e in elements)
                    {
                        string n = e.Name;
                        if (n != null && !byName.ContainsKey(n)) byName[n] = e;
                    }
                    // a named port also by its path name Owner.Port (line.seats, face.empties), as the results and the
                    // metric paths name it, whatever the port element calls itself
                    foreach (var e in elements)
                        if (e is IPortedElement ported && e.Name != null)
                            foreach (var p in ported.Ports)
                                if (p.Value != null && !byName.ContainsKey(e.Name + "." + p.Key)) byName[e.Name + "." + p.Key] = p.Value;
                }
                return byName.TryGetValue(name, out var found) ? found : null;
            }
        }

        /// <summary>The parameter values of the model's elements as built (<c>param('X', 'key')</c> reads them); set by the
        /// model build (<see cref="Headless.HeadlessModelFactory.BuildModel"/>), null for a model built in code.</summary>
        public IElementParameters Parameters { get; set; }

        /// <summary>Snapshot of all elements created for this model.</summary>
        public IReadOnlyList<Element> Elements
        {
            get { lock (sync) return elements.ToArray(); }
        }

        internal void RegisterList(SimList list)
        {
            lock (sync) { lists.Add(list); listsByName = null; }
        }

        private Dictionary<string, SimList> listsByName;

        /// <summary>The model's lists in creation order.</summary>
        public IReadOnlyList<SimList> Lists
        {
            get { lock (sync) return lists.ToArray(); }
        }

        /// <summary>The list called <paramref name="name"/>, or null.</summary>
        public SimList GetList(string name)
        {
            if (name == null) return null;
            lock (sync)
            {
                // indexed on first use (no search, no allocation per call: an expression's computed list name)
                if (listsByName == null)
                {
                    listsByName = new Dictionary<string, SimList>();
                    foreach (var l in lists) if (l.Name != null && !listsByName.ContainsKey(l.Name)) listsByName[l.Name] = l;
                }
                return listsByName.TryGetValue(name, out var found) ? found : null;
            }
        }

        /// <summary>
        /// The context's root random engine (thread-safe, seeded with <see cref="Seed"/>). Shared by
        /// everything that uses it, so draws depend on call order — model elements should use their
        /// own stream (<see cref="CreateRandomStream(string, string)"/>) instead.
        /// </summary>
        public IRandomEngine RandomEngine => rootEngine;

        /// <summary>
        /// Creates the random stream of one stochastic source: seeded with
        /// <see cref="DeriveStreamSeed"/>(<see cref="Seed"/>, key), key = <c>owner/purpose</c>
        /// (e.g. <c>"Lathe/delay"</c>, <c>"Src/interArrival"</c>). The key, not the creation order,
        /// decides the numbers, so adding or removing other elements does not change what this source
        /// draws (common random numbers), and the Unity scene and a headless rebuild of the same model
        /// draw the same numbers per source. A key requested again since the last (re)seed — several
        /// slots of one element, elements with the same name — gets <c>key#1</c>, <c>key#2</c>… in
        /// request order.
        /// </summary>
        /// <param name="owner">Stable identity of the owner, normally the element name.</param>
        /// <param name="purpose">What the stream samples (<c>delay</c>, <c>interArrival</c>, <c>ttf</c>…).</param>
        public IRandomEngine CreateRandomStream(string owner, string purpose = null)
        {
            string key = StreamKey(owner, purpose);
            lock (sync)
            {
                if (streamKeys.TryGetValue(key, out int n)) { streamKeys[key] = n + 1; key = key + "#" + n; }
                else streamKeys[key] = 1;
                return new DefaultRandomEngine(DeriveStreamSeed(Seed, key));
            }
        }

        /// <summary>
        /// Gives <paramref name="sampler"/> its own stream (<see cref="CreateRandomStream(string, string)"/>)
        /// when it draws random numbers (<see cref="IRandomStreamUser"/>); deterministic samplers
        /// (constants, label expressions) are returned untouched and consume no key.
        /// </summary>
        public T AssignRandomStream<T>(T sampler, string owner, string purpose = null) where T : class
        {
            if (sampler is IRandomStreamUser user)
                user.SetRandomEngine(CreateRandomStream(owner, purpose));
            return sampler;
        }

        /// <summary>Stream key of <paramref name="owner"/> / <paramref name="purpose"/> (<c>owner/purpose</c>).</summary>
        public static string StreamKey(string owner, string purpose)
            => (owner ?? "") + "/" + (string.IsNullOrEmpty(purpose) ? "sampler" : purpose);

        /// <summary>
        /// Seed of the stream <paramref name="key"/> under <paramref name="modelSeed"/>: a stable
        /// 64-bit FNV-1a hash of the key's UTF-16 code units (NOT <c>string.GetHashCode</c>, which is
        /// randomised per process) mixed with the model seed by the SplitMix64 finaliser. All 64 bits are
        /// kept, so two streams of a study never start alike in practice. Same inputs → same seed on
        /// every runtime (Unity Mono / IL2CPP, .NET) and thread.
        /// </summary>
        public static ulong DeriveStreamSeed(int modelSeed, string key)
        {
            const ulong FnvOffset = 14695981039346656037UL, FnvPrime = 1099511628211UL;
            ulong h = FnvOffset;
            foreach (char c in key ?? "")
            {
                h ^= (byte)c;        h *= FnvPrime;
                h ^= (byte)(c >> 8); h *= FnvPrime;
            }
            ulong z = h ^ ((ulong)(uint)modelSeed * 0x9E3779B97F4A7C15UL);
            z += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        /// <summary><see cref="DeriveStreamSeed"/> folded to a non-negative int, for what takes only that: a planner
        /// outside this program, told its seed as a JSON number.</summary>
        public static int DeriveIntSeed(int modelSeed, string key)
        {
            ulong z = DeriveStreamSeed(modelSeed, key);
            return (int)((z ^ (z >> 32)) & 0x7FFFFFFFUL);
        }

        /// <summary>
        /// A fresh nondeterministic model seed in 1..int.MaxValue (thread-safe; Guid-based, so models
        /// created in the same millisecond or on parallel threads get different seeds).
        /// </summary>
        public static int NewRandomSeed()
        {
            byte[] b = System.Guid.NewGuid().ToByteArray();
            int v = (System.BitConverter.ToInt32(b, 0) ^ System.BitConverter.ToInt32(b, 8)) & 0x7FFFFFFF;
            return v == 0 ? 1 : v;
        }

        /// <summary>
        /// Total number of items currently held across all elements of this model.
        /// (Renamed from <c>GetInventory</c>: this is a raw item count, not necessarily
        /// "inventory" in a warehousing sense.)
        /// </summary>
        public int GetItemCount()
        {
            lock (sync)
            {
                int count = 0;
                foreach (Element e in elements)
                    count += e.GetQueueLength();
                return count;
            }
        }
    
        // ── admission wake-up ───────────────────────────

        private Dictionary<string, List<Element>> admissionWatch;
        private List<Element> admissionWatchAll;

        /// <summary>Watches the element properties the admission conditions of <paramref name="elements"/> read: a write of one
        /// of them (any element's: a reaction's Set Element Property, code) wakes the elements whose condition reads it
        /// (<see cref="Element.WakeInput"/>), so the items it refused are offered again at once. Known at build, so writes of
        /// other properties cost one dictionary miss; a condition that reads a computed property name wakes on every write.
        /// It also watches the item flow of the elements whose content they read (<see cref="WatchAdmissionFlow"/>) and the
        /// lists they read (<see cref="WatchAdmissionLists"/>).
        /// Called by the model build once every element exists.</summary>
        public void WatchAdmissions(IEnumerable<Element> elements)
        {
            admissionWatch = null; admissionWatchAll = null;
            var all = new List<Element>(elements);
            WatchAdmissionFlow(all);
            WatchAdmissionLists(all);
            foreach (var e in all)
            {
                if (!(e.GetInputStrategy() is ConditionStrategy cs)) continue;
                var names = cs.Condition.ElementPropertiesRead();
                if (names == null) { (admissionWatchAll ?? (admissionWatchAll = new List<Element>())).Add(e); continue; }
                foreach (string n in names)
                {
                    if (admissionWatch == null) admissionWatch = new Dictionary<string, List<Element>>(System.StringComparer.Ordinal);
                    if (!admissionWatch.TryGetValue(n, out var l)) admissionWatch[n] = l = new List<Element>();
                    if (!l.Contains(e)) l.Add(e);
                }
            }
            bool any = admissionWatch != null || admissionWatchAll != null;
            foreach (var e in all) e.Properties.Changed = any ? PropertyWritten : (System.Action<string>)null;
        }

        // the elements whose item flow wakes admissions, with the handler attached to each (detached on a new build)
        private List<(Element element, System.Action<Element, Item> handler)> flowWatch;

        /// <summary>The other half of the wake-up: an item entering or leaving an element whose content an admission
        /// condition reads (<see cref="SimuLean.Expressions.Expression.ElementFlowRead"/>: its own <c>element.content</c>, <c>content('X')</c>…)
        /// wakes that admission. Elements with a capacity notify upstream when a place frees, but an element without one
        /// (a Delay, a Sink) never does, and an exit of another element is no freed place of the one that reads it: the
        /// refused items waited for ever. Driven by the link layer's entry / exit (<see cref="Element.ItemEntered"/> /
        /// <see cref="Element.ItemExited"/>), so every element type and every link kind is covered.</summary>
        private void WatchAdmissionFlow(List<Element> all)
        {
            if (flowWatch != null)
                foreach (var (el, h) in flowWatch) { el.ItemEntered -= h; el.ItemExited -= h; }
            flowWatch = null;
            Dictionary<Element, List<Element>> readers = null;   // element whose flow is read → the admissions reading it
            List<Element> readAll = null;                       // admissions naming an element by a computed text
            void Add(Element watched, Element reader)
            {
                if (watched == null) return;
                if (readers == null) readers = new Dictionary<Element, List<Element>>();
                if (!readers.TryGetValue(watched, out var l)) readers[watched] = l = new List<Element>();
                if (!l.Contains(reader)) l.Add(reader);
            }
            Dictionary<string, Element> byName = null;
            foreach (var e in all)
            {
                if (!(e.GetInputStrategy() is ConditionStrategy cs)) continue;
                var names = cs.Condition.ElementFlowRead(out bool own, out bool any);
                if (any) { (readAll ?? (readAll = new List<Element>())).Add(e); continue; }
                if (own) Add(e, e);
                if (names.Count == 0) continue;
                if (byName == null)
                {
                    byName = new Dictionary<string, Element>(System.StringComparer.Ordinal);
                    foreach (var x in all) if (x.Name != null && !byName.ContainsKey(x.Name)) byName[x.Name] = x;
                }
                foreach (string n in names) if (byName.TryGetValue(n, out var w)) Add(w, e);
            }
            if (readers == null && readAll == null) return;
            flowWatch = new List<(Element, System.Action<Element, Item>)>();
            foreach (var w in all)
            {
                var wake = new List<Element>();
                if (readers != null && readers.TryGetValue(w, out var l)) wake.AddRange(l);
                if (readAll != null) foreach (var r in readAll) if (!wake.Contains(r)) wake.Add(r);
                if (wake.Count == 0) continue;
                var targets = wake.ToArray();
                System.Action<Element, Item> h = (el, item) => { foreach (var r in targets) r.WakeInput(); };
                w.ItemEntered += h; w.ItemExited += h;
                flowWatch.Add((w, h));
            }
        }

        // the lists whose changes wake admissions, with the handler attached to each (detached on a new build)
        private List<(SimList list, System.Action<SimList> handler)> listWatch;

        /// <summary>The lists half of the wake-up: a push, a pull, a withdrawal or a pull starting / stopping to wait on a
        /// list an admission condition reads (<see cref="SimuLean.Expressions.Expression.ListsRead"/>: <c>list('L', …)</c>,
        /// <c>count('L', …)</c>; a computed list name = every list) wakes that admission (<see cref="SimList.Changed"/>,
        /// raised where the list's statistics are updated).</summary>
        private void WatchAdmissionLists(List<Element> all)
        {
            if (listWatch != null)
                foreach (var (l, h) in listWatch) l.Changed -= h;
            listWatch = null;
            var lists = Lists;
            if (lists.Count == 0) return;
            Dictionary<SimList, List<Element>> readers = null;
            List<Element> readAll = null;
            foreach (var e in all)
            {
                if (!(e.GetInputStrategy() is ConditionStrategy cs)) continue;
                var names = cs.Condition.ListsRead(out bool any);
                if (any) { (readAll ?? (readAll = new List<Element>())).Add(e); continue; }
                foreach (string n in names)
                {
                    var l = GetList(n);
                    if (l == null) continue;   // count('X', …) of an element: its item flow
                    if (readers == null) readers = new Dictionary<SimList, List<Element>>();
                    if (!readers.TryGetValue(l, out var r)) readers[l] = r = new List<Element>();
                    if (!r.Contains(e)) r.Add(e);
                }
            }
            if (readers == null && readAll == null) return;
            listWatch = new List<(SimList, System.Action<SimList>)>();
            foreach (var l in lists)
            {
                var wake = new List<Element>();
                if (readers != null && readers.TryGetValue(l, out var r)) wake.AddRange(r);
                if (readAll != null) foreach (var e in readAll) if (!wake.Contains(e)) wake.Add(e);
                if (wake.Count == 0) continue;
                var targets = wake.ToArray();
                System.Action<SimList> h = _ => { foreach (var e in targets) e.WakeInput(); };
                l.Changed += h;
                listWatch.Add((l, h));
            }
        }

        private void PropertyWritten(string name)
        {
            if (admissionWatch != null && admissionWatch.TryGetValue(name, out var l))
                foreach (var e in l) e.WakeInput();
            if (admissionWatchAll != null)
                foreach (var e in admissionWatchAll) e.WakeInput();
        }
}
}
