using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Results.Charts;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The runtime element inspector's model (no drawing): clicking an element (picking of <see cref="SimCameraController"/>
    /// when present, otherwise <see cref="SimCameraController.PickObject"/> from the main camera) selects it, and the
    /// inspector keeps its <see cref="View"/> — KPIs (state, content, input / output, time-weighted WIP, stay times,
    /// utilisation, time per state, active stops), charts (state split per period, cumulative split, content mean / max
    /// over the run and recently) and detail (static parameters), with what the contributors add
    /// (<see cref="IElementInspectorContributor"/>). A click on an item's visual shows the item instead
    /// (<see cref="ItemInspectorReport"/>; a stored one its storage first, see <see cref="Resolve"/>). The runtime HUD's
    /// selection drawer (<see cref="SimHud"/>) draws it; × or <see cref="closeKey"/> closes it.
    ///
    /// <para><b>Read-only and cheap.</b> Everything is read from the engine statistics (Link-layer
    /// <see cref="Statistics.ElementStatsCollector"/>, state tracker / log, time-weighted content integrals); the history
    /// is sampled once per rendered frame and nothing is scheduled on the simulation clock, so runs are unchanged. The
    /// view is rebuilt at most <see cref="refreshHz"/> times per real second, its charts once a second while they are
    /// shown.</para>
    /// </summary>
    [DefaultExecutionOrder(-100)]   // before UnitySimClock, so a consumed Esc does not also quit
    [AddComponentMenu("SimuLean/Runtime/Element Inspector")]
    [SimuLean.Unity.SimuLeanTool(SimuLean.Unity.SimuLeanToolCategories.Visualization, "Element Inspector", Description = "Click an element in Play to see its KPIs, charts and detail in the runtime HUD's drawer (needs the Runtime HUD)", Singleton = true, Order = 1)]
    public class ElementInspector : MonoBehaviour
    {
        [Tooltip("The clock whose run the inspector reads (empty = found in the scene).")]
        public UnitySimClock simClock;
        [Tooltip("Optional: selection comes from its picking (SelectionChanged). Empty = found in the scene, else a raycast from the main camera.")]
        public SimCameraController cameraController;
        [Tooltip("Elements that open the inspector when clicked. Kept filled with every element of the scene (Auto Collect); " +
                 "elements you remove by hand or clear are not re-added.")]
        public List<SElement> elements = new List<SElement>();

        [Tooltip("Keep Elements filled with every element of the scene, except the ones removed by hand or cleared.")]
        public bool autoCollectElements = true;

        [Tooltip("Optional extra contributors (components implementing IElementInspectorContributor) applied to every element. " +
                 "Contributors on the selected element's own hierarchy are used anyway.")]
        public List<MonoBehaviour> contributors = new List<MonoBehaviour>();

        // Elements the user removed / cleared: never re-added automatically.
        [SerializeField, HideInInspector] private List<SElement> excludedElements = new List<SElement>();
        [NonSerialized] private List<SElement> lastElements;

        /// <summary>Adds every element of this scene that is neither listed nor excluded and drops deleted ones. Returns true if the list changed.</summary>
        public bool GatherSceneElements()
        {
            // Drop elements deleted from the scene (destroyed objects), keep empty slots the user is filling.
            bool added = elements.RemoveAll(se => !ReferenceEquals(se, null) && se == null) > 0;
            foreach (var se in UnityCompat.FindAll<SElement>(true))
                if (se != null && se.gameObject.scene == gameObject.scene && !elements.Contains(se) && !excludedElements.Contains(se))
                {
                    elements.Add(se);
                    added = true;
                }
            lastElements = new List<SElement>(elements);
            return added;
        }

        /// <summary>Empties the list; auto collection does not re-add those elements.</summary>
        [ContextMenu("Clear Elements")]
        public void ClearElements()
        {
            foreach (var se in elements) if (se != null && !excludedElements.Contains(se)) excludedElements.Add(se);
            elements.Clear();
            lastElements = new List<SElement>();
        }

        /// <summary>Forgets the exclusions and lists every element of the scene again.</summary>
        [ContextMenu("Add All Scene Elements")]
        public void AddAllSceneElements()
        {
            excludedElements.Clear();
            elements.RemoveAll(se => se == null);
            GatherSceneElements();
        }

        /// <summary>True if clicking <paramref name="el"/> opens the panel.</summary>
        public bool IsInspectable(Element el)
        {
            if (el == null) return false;
            if (el is SimuLean.Resources.TaskExecutor) return true;   // a team's member (an operator, a vehicle): always
            foreach (var se in elements)
                if (se != null && (se.GetElement() == el || se is ICompositeElement composite && composite.HasPart(el))) return true;
            return false;
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            // Elements removed by hand (or replaced) since the last validation become exclusions;
            // an excluded element added back by hand is no longer excluded.
            if (lastElements != null)
                foreach (var se in lastElements)
                    if (se != null && !elements.Contains(se) && !excludedElements.Contains(se))
                        excludedElements.Add(se);
            excludedElements.RemoveAll(se => se == null || elements.Contains(se));
            lastElements = new List<SElement>(elements);
        }

        private void Reset()
        {
            // this scene's clock and camera (another open scene's would be a cross-scene reference, dropped on save)
            simClock = UnityCompat.FindInScene<UnitySimClock>(gameObject.scene);
            cameraController = UnityCompat.FindInScene<SimCameraController>(gameObject.scene);
            GatherSceneElements();
        }
#endif

        [Header("Behaviour")]
        [Tooltip("KPI refreshes per real second (charts refresh once per second).")]
        public float refreshHz = 4f;
        [Tooltip("Key that closes the panel (and is then not passed to UnitySimClock's Esc-quits). None = only the × button.")]
        public KeyCode closeKey = KeyCode.Escape;
        [Tooltip("Record the content history of every element for the charts (sampled once per frame).")]
        public bool recordHistory = true;
        [Tooltip("History bucket length in simulation units. 0 = automatic (1 hour with a calendar, else MaxTime / 240).")]
        public double historyBucket = 0;
        [Tooltip("State-split chart column length in simulation units. 0 = automatic (1 day with a calendar, else MaxTime / 40).")]
        public double statePeriod = 0;

        private static readonly List<IElementInspectorContributor> registered = new List<IElementInspectorContributor>();

        /// <summary>Registers a code contributor for every panel (e.g. from a model builder).</summary>
        public static void RegisterContributor(IElementInspectorContributor c) { if (c != null && !registered.Contains(c)) registered.Add(c); }
        public static void UnregisterContributor(IElementInspectorContributor c) => registered.Remove(c);

        /// <summary>The view of the element shown (null when closed or not built yet).</summary>
        public InspectorView View => open ? view : null;
        /// <summary>The scene object of the element shown.</summary>
        public GameObject Owner => owner;
        /// <summary>Counts the views built (a drawer rebinds when it changes), and those with fresh charts.</summary>
        public int Version { get; private set; }
        public int ChartsVersion { get; private set; }

        /// <summary>The element currently shown (null when closed or showing an item).</summary>
        public Element Current => open ? element : null;
        /// <summary>The item currently shown (null when closed or showing an element).</summary>
        public Item CurrentItem => open ? item : null;
        /// <summary>The resource team currently shown, by name (null when closed or showing an element or an item).</summary>
        public string CurrentTeam => open ? team : null;
        /// <summary>What is shown: the element, the item or the team's name (null when closed).</summary>
        public object Shown => !open ? null : element != null ? (object)element : item != null ? (object)item : team;
        public bool IsOpen => open;
        /// <summary>True when what is shown has charts and a pin (an element; an item or a team has neither).</summary>
        public bool ShowsElement => open && element != null;

        private enum Tab { Kpis, Charts, Detail }
        private Tab tab = Tab.Kpis;
        private Element element;
        private Item item;
        private string team;
        private GameObject owner;
        private bool open;
        private InspectorView view;
        private float nextRefresh, nextCharts;
        private readonly ElementLiveHistory history = new ElementLiveHistory();
        private readonly Dictionary<Element, ElementLiveHistory.PeriodStates> stateCache = new Dictionary<Element, ElementLiveHistory.PeriodStates>();
        private readonly List<IElementInspectorContributor> active = new List<IElementInspectorContributor>();
        private SimClock boundClock;
        private SimCalendar boundCalendar;

        private void Awake()
        {
            if (simClock == null) simClock = UnityCompat.FindAny<UnitySimClock>();
            if (cameraController == null) cameraController = UnityCompat.FindAny<SimCameraController>();
            if (autoCollectElements) GatherSceneElements();   // also those created at run time
            // the HUD's drawer draws the view: without it a click would show nothing
            if (Application.isPlaying && UnityCompat.FindAny<SimHud>() == null)
                Debug.LogWarning("[SimuLean] The Element Inspector is drawn by the Runtime HUD's drawer: add the Runtime HUD (SimuLean ▸ Set Up Scene).");
        }

        private void OnEnable() { if (cameraController != null) cameraController.SelectionChanged += OnSelection; }
        private void OnDisable() { if (cameraController != null) cameraController.SelectionChanged -= OnSelection; }

        // ── selection ────────────────────────────────────────────────────────

        private void OnSelection(GameObject go)
        {
            if (go == null) return;   // clicking empty space keeps the panel (× / close key close it)
            bool itemFirst = SimInput.GetKey(KeyCode.LeftShift) || SimInput.GetKey(KeyCode.RightShift);
            var target = Resolve(go, simClock != null && simClock.clock != null ? simClock.clock.Context.Elements : null,
                                 itemFirst, open ? element : null, lastItemVisual);
            lastItemVisual = target.ItemVisual;
            if (target.Item != null) ShowItem(target.Item, target.ItemVisual);
            else if (IsInspectable(target.Element)) Show(target.Element, target.Owner);
        }

        private GameObject lastItemVisual;

        /// <summary>What a click on <paramref name="go"/> opens.</summary>
        public struct PickTarget
        {
            public Element Element;
            public GameObject Owner;
            /// <summary>The item to show (null: <see cref="Element"/>).</summary>
            public Item Item;
            /// <summary>The item's visual clicked (also when its storage is shown).</summary>
            public GameObject ItemVisual;
        }

        /// <summary>
        /// What a click on <paramref name="go"/> opens: an item's visual opens the item — or, while the item is stored in a
        /// lane, its storage (<see cref="ElementPicking.StorageHolding"/>), and the item on a second click on it while the
        /// storage is shown, or at once with <paramref name="itemFirst"/> (Shift); anything else its element
        /// (<see cref="ElementPicking.FindElement"/>: a storage's cell, a carrier, a station).
        /// <paramref name="shown"/> / <paramref name="lastVisual"/>: the element shown now and the item visual clicked last.
        /// </summary>
        public static PickTarget Resolve(GameObject go, IEnumerable<Element> elements, bool itemFirst = false,
                                         Element shown = null, GameObject lastVisual = null)
        {
            var t = new PickTarget();
            if (go == null) return t;
            var item = ElementPicking.FindItem(go, out t.ItemVisual);
            if (item != null)
            {
                var storage = ElementPicking.StorageHolding(item, elements);
                bool again = storage != null && shown == storage && lastVisual == t.ItemVisual;
                if (storage == null || itemFirst || again) { t.Item = item; return t; }
                t.Element = storage;
                t.Owner = storage.vElement is Component c && c != null ? c.gameObject : null;
                return t;
            }
            t.Element = ElementPicking.FindElement(go, out t.Owner);
            return t;
        }

        /// <summary>Opens the panel on an element (<paramref name="ownerObject"/> = its scene object, optional).</summary>
        public void Show(Element el, GameObject ownerObject = null)
        {
            if (el == null) return;
            if (open && el == element && item == null) { owner = ownerObject; return; }   // already shown: keep its view
            element = el; item = null; team = null; owner = ownerObject; open = true;
            nextRefresh = 0; nextCharts = 0; view = null;
        }

        /// <summary>Opens the panel on the resource team <paramref name="teamName"/> of the run (its members now, its totals,
        /// each member's state: <see cref="TeamInspectorReport"/>).</summary>
        public void ShowTeam(string teamName)
        {
            if (string.IsNullOrEmpty(teamName)) return;
            if (open && team == teamName) return;
            element = null; item = null; team = teamName; owner = null; open = true;
            if (tab == Tab.Charts) tab = Tab.Kpis;   // a team has no charts here
            nextRefresh = 0; nextCharts = 0; view = null;
        }

        /// <summary>Opens the panel on an item (a load, a pod): its labels, where it is, who carries it
        /// (<see cref="ItemInspectorReport"/>). <paramref name="visual"/> = its scene object, optional.</summary>
        public void ShowItem(Item it, GameObject visual = null)
        {
            if (it == null) return;
            element = null; item = it; team = null; owner = visual; open = true;
            if (tab == Tab.Charts) tab = Tab.Kpis;   // an item has no charts
            nextRefresh = 0; nextCharts = 0; view = null;
        }

        /// <summary>Shows a tab: 0 KPIs, 1 Charts, 2 Detail.</summary>
        public void SelectTab(int t) { tab = (Tab)Mathf.Clamp(t, 0, 2); nextRefresh = 0; nextCharts = 0; }

        /// <summary>The tab shown: 0 KPIs, 1 Charts, 2 Detail (charts are built only while it is 1).</summary>
        public int CurrentTab => (int)tab;

        public void Close()
        {
            open = false; element = null; item = null; team = null; view = null; owner = null; lastItemVisual = null;
            if (cameraController != null && cameraController.Selected != null) cameraController.Select(null);
        }

        // ── update ───────────────────────────────────────────────────────────

        private void Update()
        {
            // an open HUD menu takes the Esc first (one thing closes per key press)
            if (open && closeKey != KeyCode.None && SimInput.GetKeyDown(closeKey) && !(closeKey == KeyCode.Escape && HudScreen.PopoverOpen))
            {
                if (closeKey == KeyCode.Escape) UnitySimClock.ConsumeEscape();
                Close();
            }
            if (cameraController == null && SimInput.GetMouseButtonDown(0) && !HudScreen.IsPointerOverHud(SimInput.MousePosition))
            {
                var picked = SimCameraController.PickObject(Camera.main, SimInput.MousePosition);
                if (picked != null) OnSelection(picked);
            }
        }

        private void LateUpdate()
        {
            if (simClock == null || simClock.clock == null) return;
            var clock = simClock.clock;
            if (clock != boundClock || clock.Context.Calendar != boundCalendar) Bind(clock);
            if (recordHistory && simClock.SimStarted) history.Sample();
            UpdateView(clock);
        }

        /// <summary>Builds the view of what is shown now, without waiting for the next refresh (a selection just made, or a
        /// frozen editor), and returns it; null when closed.</summary>
        public InspectorView Refresh()
        {
            if (simClock == null || simClock.clock == null) return View;
            var clock = simClock.clock;
            if (clock != boundClock || clock.Context.Calendar != boundCalendar) Bind(clock);
            nextRefresh = 0; nextCharts = 0;
            UpdateView(clock);
            return View;
        }

        private void UpdateView(SimClock clock)
        {
            if (!open || (element == null && item == null && team == null)) return;
            // an item that left the model (its visual destroyed, e.g. at a sink) closes the panel
            if (item != null && owner == null && !ReferenceEquals(owner, null)) { Close(); return; }

            float t = Time.unscaledTime;
            if (t < nextRefresh) return;
            nextRefresh = t + 1f / Mathf.Max(0.5f, refreshHz);
            bool charts = element != null && tab == Tab.Charts && (t >= nextCharts || view == null || view.Charts.Count == 0);
            if (charts) nextCharts = t + 1f;
            try
            {
                var ctx = MakeContext(clock);
                InspectorView v;
                if (team != null)
                {
                    // the run's team of that name (a new run has a new one): gone, the panel closes
                    var d = clock.Context.FindTeam(team);
                    if (d == null) { Close(); return; }
                    v = TeamInspectorReport.Build(d, ctx);
                }
                else
                {
                    CollectContributors();
                    v = item != null ? ItemInspectorReport.Build(item, ctx, active)
                                     : ElementInspectorReport.Build(element, ctx, charts, active, stateCache);
                }
                if (!charts && view != null) v.Charts.AddRange(view.Charts);   // keep the last charts between chart refreshes
                view = v;
                Version++;
                if (charts) ChartsVersion++;
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                nextRefresh = t + 2f;
            }
        }

        private void Bind(SimClock clock)
        {
            boundClock = clock;
            boundCalendar = clock.Context.Calendar;
            stateCache.Clear();
            var cal = boundCalendar;
            double bucket = historyBucket > 0 ? historyBucket
                          : !cal.IsDefault ? cal.FromSeconds(3600)
                          : Math.Max(1e-6, simClock.MaxTime / 240.0);
            history.Attach(clock, bucket);
            if ((element != null && !clock.Context.Elements.Contains(element)) || item != null) Close();   // an item is a run's own
        }

        private ElementInspectorContext MakeContext(SimClock clock)
        {
            var cal = clock.Context.Calendar;
            double period = statePeriod > 0 ? statePeriod
                          : !cal.IsDefault ? cal.FromSeconds(86400)
                          : Math.Max(1e-6, simClock.MaxTime / 40.0);
            return new ElementInspectorContext
            {
                Clock = clock, History = history, Owner = owner, Now = clock.GetSimulationTime(),
                Period = period, PeriodLabel = !cal.IsDefault && statePeriod <= 0 ? "day" : "period",
            };
        }

        private void CollectContributors()
        {
            active.Clear();
            foreach (var mb in contributors) if (mb is IElementInspectorContributor c && !active.Contains(c)) active.Add(c);
            foreach (var c in registered) if (!active.Contains(c)) active.Add(c);
            active.Add(DecisionInspectorContributor.Shared);   // built in: the element's decisions and their run-time counters
            if (owner != null && item == null)   // an item's carrier is not the item's contributor
                foreach (var mb in owner.GetComponentsInParent<MonoBehaviour>())
                    if (mb is IElementInspectorContributor c && !active.Contains(c)) active.Add(c);
        }
    }
}
