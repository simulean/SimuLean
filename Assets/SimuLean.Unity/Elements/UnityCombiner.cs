using SimuLean;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Unity Component for Combiner element.
    /// Exposes Combiner strategies and configuration in Inspector.
    /// </summary>
    [SimuLean.Unity.SimuLeanElement(SimuLean.Unity.SimuLeanModules.Assembly, "Combiner", Description = "Joins a main item with components from its other input connections; Capacity = assemblies in parallel, each matching its own main item (kitting by key: Assets/Docs/Kitting_By_Key.md)", Prefab = "Combiner.prefab", Order = 1)]
    public class UnityCombiner : SElement, IVElement, IProcessResourceUser, ISetupUser, IViewState, IStagePlaces, IItemRestPlace, IServesByItem
    {
        [Tooltip("Setup (changeover) before an assembly's process: when (by the main item), how long, by whom (Setup section).")]
        public StationSetupConfig setup = new StationSetupConfig();
        public StationSetupConfig Setup => setup;
        [Tooltip("Reserve room downstream before a job starts: the job waits (BLOCKED, its item inside, no resource taken) until " +
                 "a place at its next element can be promised, so the item never waits blocked after its process. A routing rule " +
                 "is evaluated at the start and kept. Behind a general, carrier or walk link (not a list).")]
        public bool reserveExit;
        [Tooltip("Optional: the item label that names the main item's own place among this element's Work Nodes (e.g. bay): a " +
                 "main item whose label holds a work node's id waits, is worked on and is collected at that node (a patient " +
                 "matched with a ward bed while it lies in its bay). Empty = none (side by side at the element). Needs Work Nodes.")]
        public string slotLabel = "";

        /// <summary>Each input is filtered by the pull mode; the main input admits every item.</summary>
        public override bool HasInput => false;

        /// <summary>Its main and component inputs are the incoming connections (upstream Next Elements).</summary>
        public override bool TakesConnections => true;

        // Configuration
        [Tooltip("Optional order of the incoming connections. Connect every upstream element to the " +
                 "combiner through its Next Elements; element 0 of this list feeds the MAIN input and " +
                 "elements 1..N feed component inputs 0..N-1. Upstream elements missing from the list " +
                 "follow in hierarchy order. Connecting with the Connect tool appends to this list (unless it already names the " +
                 "element), so the first element connected is the main input.")]
        [SimuLeanHelp("The upstream elements by name, input 0 (the MAIN item) first, then the component inputs 1..K in the order of " +
                      "requirements. Connecting appends the new element unless this list, set before the connection, already places it (the first one connected is the main input); set it with simulean_set " +
                      "key=inputOrder value=Bodies,Wheels,Seats. An empty slot shows as (none); elements missing from it follow in " +
                      "hierarchy order.")]
        public List<SElement> inputOrder = new List<SElement>();

        /// <summary>An input of the combiner fed from a list instead of a connection.</summary>
        [System.Serializable]
        public class ListInput
        {
            [Tooltip("0 = main input, k = component input k − 1")]
            public int input;
            public UnitySimList list;
            public SimuLean.Collections.ListQuerySpec query = new SimuLean.Collections.ListQuerySpec();
        }

        [Tooltip("Inputs that pull from a list instead of receiving from a connected element. The connected " +
                 "elements fill the remaining inputs in order.")]
        public List<ListInput> listInputs = new List<ListInput>();

        [Tooltip("Components per assembly, one number per component input: K numbers need K + 1 inputs (input 0 = the main " +
                 "item, input k needs requirements[k-1] items).")]
        [SimuLeanHelp("One number per COMPONENT input: K numbers need K + 1 connected inputs — input 0 is the main item (one per " +
                      "assembly), input k gives requirements[k-1] items. E.g. requirements = 4,1 with inputOrder = Bodies,Wheels,Seats: " +
                      "a body + 4 wheels + 1 seat. The main input has no entry here.")]
        public int[] requirements = { 2 };

        [Tooltip("Assemblies in parallel: each with its own main item, its components and its own matching (the pull mode), " +
                 "e.g. 3 assembly bays served by one yard. 1 = one assembly at a time.")]
        [Min(1)] public int capacity = 1;
        [Tooltip("Distance between the assemblies' work points along the combiner's right axis (0 = from the items' size).")]
        [Min(0)] public float assemblySpacing = 0f;

        [Tooltip("Enable batch mode: adds component items to main item")]
        public bool batchMode = false;

        [Tooltip("Enable dynamic requirements: update requirements based on main item labels")]
        public bool updateRequirements = false;

        [Tooltip("Labels to read from main item for updating requirements (one per input)")]
        public string[] updateLabels;


        //Pull Mode Strategy
        [Tooltip("Pull mode strategy type")]
        public PullModeType pullModeType = PullModeType.Default;

        [Tooltip("For SingleLabel: Label name to validate")]
        public string singleLabelName = "type";

        [Tooltip("For SingleLabel: Required label value (leave empty to update from main item)")]
        public string singleLabelValue = "";

        [Tooltip("For MultiLabel: label / value records; a component is accepted when ANY matches")]
        public List<LabelValuePair> multiLabelPairs = new List<LabelValuePair>();

        [Header("Load height")]
        [Tooltip("Label the assembled item gets as its height: its own plus the layers of components on it (empty = off). " +
                 "Set only when every component has a height (and, by footprint, a length and a width).")]
        public string heightLabel = "height";

        [Tooltip("Components per layer of the load, in arrival order. 0 = by footprint: the length / width labels of the main " +
                 "item and the components, laid out as the view does.")]
        [Min(0)] public int partsPerLayer = 0;

        [Tooltip("When an assembly's set is complete, each label of a component that the main item does not hold is copied onto " +
                 "it; the first component carrying a label wins. Off by default.")]
        public bool copyComponentLabels = false;

        [Header("Stock (decanting)")]
        [Tooltip("Decanting: when an assembly's process ends, each component's units are added to the main item's stock label " +
                 "<prefix><SKU> (a case decanted into a tote fills the tote's stock_<SKU>, which a Picking Station with source " +
                 "containers picks from). Off by default.")]
        public bool stockFromComponents = false;
        [Tooltip("The component's label naming its SKU (absent = the component's type; empty = sku).")]
        public string stockSkuLabel = "sku";
        [Tooltip("The component's label holding its units (absent = 1 unit; 0 or less adds nothing; empty = units).")]
        public string stockUnitsLabel = "units";
        [Tooltip("The prefix of the main item's stock labels: SKU X adds to <prefix>X (the Picking Station's Stock Label Prefix; empty = stock_).")]
        public string stockLabelPrefix = "stock_";

        // ── Delay Strategy ────────────────────────────────────────────
        [Tooltip("Delay strategy configuration - supports multiple distributions and label-based expressions")]
        public RandomProcessConfig delayStrategy = new RandomProcessConfig();

        // Prefab and positions
        [Tooltip("NewItem mode: the visual that replaces the assembled item (empty = Attach).")]
        public GameObject combinedItemPrefab;
        [Tooltip("Where the assembly happens. Empty = the top of the combiner's footprint.")]
        public Transform itemPosition;
        [Tooltip("Optional: the assembled item moves here during processing.")]
        public Transform outItemPosition;
        [Tooltip("Spacing of the waiting components. 0 = automatic, from the size of the items.")]
        public float separation = 0f;
        [Tooltip("Where the components wait for their assembly. Behind: one column per input behind the main item. " +
                 "On Work Point: stacked on the work point, on the main item — parts laid on the assembly bed. " +
                 "On Load: each one goes straight to its place in the main item's load (rows, then layers), so the load " +
                 "grows while it is completed, as on a palletizer (before the main item arrives they wait Behind).")]
        public ComponentLayout componentLayout = ComponentLayout.Behind;
        [Tooltip("Where each component input's parts wait, one per component input in input order (e.g. a pallet place " +
                 "beside the table for the boxes, a bin for the screws); they pile up on it. Empty / missing = the Component Layout. " +
                 "On Load, the parts of an input with an entry wait there only when the process uses them up (Main Only / New Item: a kit " +
                 "beside the bay); parts that ride on go to the load.")]
        public List<Transform> componentEntries = new List<Transform>();
        [Tooltip("Attach: the components travel one after another from where they waited onto the main item during the " +
                 "process time (off = they jump onto it when the process starts).")]
        public bool animateAssembly = true;

        // Parameters

        // Animation
        [Tooltip("Optional Animator of the station model: its WorkInProgress bool is on while the combiner processes or is blocked, and it pauses with the run.")]
        public Animator serverAnimator;
        [Tooltip("Attach: the components ride on top of the main item. MainOnly: they disappear. NewItem: a new visual (Combined Item Prefab) replaces them all.")]
        public VisualMode visualMode = VisualMode.Attach;
        [Tooltip("Attach: draw the main item itself under its components (default). Off: the main item only carries them " +
                 "(a batch header, an order): its own look is hidden once it carries components, and they ride where it is, " +
                 "on its base (on the conveyor), not on its top. View only: its labels, size and the results are unchanged; " +
                 "it stays hidden after a Separator takes the components off.")]
        public bool drawMainItem = true;

        private Combiner theCombiner;

        public enum VisualMode
        {
            MainOnly,  // only the main item is shown; the components' visuals are destroyed
            NewItem,   // a combinedItemPrefab instance replaces the main item and the components (none set → Attach)
            Attach     // the components become children of the main item, laid out on its top (default)
        }

        public enum ComponentLayout
        {
            Behind,       // one column per input behind the main item (default)
            OnWorkPoint,  // stacked on the work point, on the main item
            OnLoad        // in its final place in the main item's load (Attach's packing); Behind until the main item is there
        }

        public enum PullModeType
        {
            [Tooltip("Accept all items")]
            Default,

            [Tooltip("Validate single label value")]
            SingleLabel,

            [Tooltip("Validate multiple label-value pairs")]
            MultiLabel,

            [Tooltip("Custom strategy (requires code)")]
            Custom
        }

        // the visual stage lets an item go (or asks where it would draw it): the assemblies laid out now — places only, no
        // animator, no process lerp, no travelling parts
        void IStagePlaces.PlaceItems(Item item) => FrameStep(layoutOnly: true);

        // every frame after the clock's Update
        void LateUpdate() => FrameStep(layoutOnly: false);

        private void FrameStep(bool layoutOnly)
        {
            if (theCombiner == null || theCombiner.Assemblies == null)
                return;

            var assemblies = theCombiner.Assemblies;
            if (serverAnimator != null && !layoutOnly)
            {
                bool simPaused = UnitySimClock.Instance != null && UnitySimClock.Instance.SimPaused;
                serverAnimator.speed = simPaused ? 0f : 1f;
                ElementState es = theCombiner.CurrentState;
                serverAnimator.SetBool("WorkInProgress", es == ElementState.PROCESSING || es == ElementState.BLOCKED);
            }
            float spacing = AssemblySpacing();
            int inputCount = theCombiner.GetInputsCount();
            bool inSlots = ArrangeInSlots(assemblies);
            for (int k = 0; k < assemblies.Count; k++)
            {
                var a = assemblies[k];
                Vector3 work = AssemblyPoint(k, assemblies.Count, spacing);
                ElementState state = a.State;
                // != null: the items of a restarted run are destroyed (ClearViews) before the new model is bound
                GameObject mainGo = a.Process.theItem?.vItem as GameObject;
                Vector3 mainSize = mainGo != null ? ItemVisuals.SizeOf(mainGo) : Vector3.zero;
                // a main item a visual reaction draws (the visual stage) is left to it
                bool mainDriven = mainGo != null && VisualStage.Drives(a.Process.theItem, this);
                // the main item on the work point while it is here (gathering, waiting for its resources, set up for); while
                // processing too when no output point moves it, since a main item whose parts were all waiting starts at
                // once and is never drawn receiving
                if (MainOnWorkPoint(a.Gathering, state, outItemPosition != null) && mainGo != null && !mainDriven && !inSlots)
                    PlaceMain(mainGo, work);
                // the set is complete and waits for its resources or a setup: its parts stay where they waited (the last one
                // in was drawn only where its carrier set it down)
                if (arm == null && state != ElementState.RECEIVING && a.Gathering && mainGo != null)
                    LayComplete(a, mainGo, work, mainSize, inputCount);
                // the components gathered so far wait at their entry (else behind the main item / on the work point), or
                // On Load: in their place in the main item's load
                if (arm != null && state == ElementState.RECEIVING)
                {
                    // a column arm's model (the palletizer): the components wait on its infeed, the arm carries them later
                    float behind = 0f;
                    for (int i = 0; i < inputCount; i++)
                        foreach (Item item in a.PartsOf(i))
                            if (item.vItem is GameObject go && go != null)
                            {
                                // one a visual reaction draws keeps its place on the infeed: the cases behind it wait
                                if (VisualStage.Drives(item, this)) arm.ReserveWaiting(go, transform, ref behind);
                                else arm.PlaceWaiting(go, transform, ref behind);
                            }
                }
                else if (componentLayout == ComponentLayout.OnLoad && state == ElementState.RECEIVING && mainGo != null)
                {
                    LayGathered(a, mainGo, inputCount);
                    float none = 0f;
                    for (int i = 0; i < inputCount; i++)
                    {
                        if (!WaitsAtEntry(i)) continue;
                        float pile = 0f;
                        foreach (Item item in a.PartsOf(i))
                            if (item.vItem is GameObject go && go != null)
                            {
                                if (VisualStage.Drives(item, this)) ReserveWaiting(go, i, ref none, ref pile);
                                else PlaceWaiting(go, i, inputCount, 0, work, mainSize, ref none, ref pile);
                            }
                    }
                }
                else
                {
                    float stack = mainSize.y;
                    for (int i = 0; i < inputCount; i++)
                    {
                        float pile = 0f;
                        int j = 0;
                        foreach (Item item in a.PartsOf(i))
                            if (item.vItem is GameObject go && go != null)
                            {
                                // one a visual reaction draws keeps its place: the parts after it do not move up
                                if (VisualStage.Drives(item, this)) ReserveWaiting(go, i, ref stack, ref pile);
                                else PlaceWaiting(go, i, inputCount, j, work, mainSize, ref stack, ref pile);
                                j++;
                            }
                    }
                }
                if (state == ElementState.PROCESSING && serverAnimator == null && !layoutOnly && UnitySimClock.Instance != null)
                {
                    // default animation (smooth sim-time lerp, pause-aware)
                    var proc = a.Process;
                    if (proc.theItem != null && outItemPosition != null && mainGo != null && !mainDriven)
                    {
                        float currentSimTime = UnitySimClock.Instance.SmoothSimTime;
                        float p = proc.lastDelay > 0
                            ? Mathf.Clamp01((currentSimTime - (float)proc.loadTime) / (float)proc.lastDelay)
                            : 1f;
                        mainGo.transform.position = Vector3.Lerp(work, outItemPosition.position, p);
                    }
                }
            }
            if (!layoutOnly) AdvanceMoves();
        }

        // the main items in the places their slot label names (the service rule); false = no slot label, or no place there
        private bool ArrangeInSlots(IReadOnlyList<Combiner.Assembly> assemblies)
        {
            if (string.IsNullOrWhiteSpace(slotLabel)) return false;
            slotted.Clear();
            foreach (var a in assemblies) if (a.Process.theItem != null) slotted.Add(a.Process.theItem);
            return ServiceRule.Arrange(this, slotted);
        }
        private readonly List<Item> slotted = new List<Item>();

        /// <summary>How the combiner draws its assemblies now: the component layout and the visual mode, a column arm, and
        /// per assembly its state, main item, the parts gathered against those required per input and the parts still
        /// travelling onto the main item; the work points, the component entries and the output point as places.
        /// Read-only.</summary>
        public void DescribeView(ViewState view)
        {
            view.Set("layout", componentLayout.ToString());
            view.Set("visualMode", visualMode.ToString());
            if (!drawMainItem) view.Set("drawMainItem", false);
            if (arm != null) view.Set("arm", true);
            if (theCombiner == null || theCombiner.Assemblies == null) return;
            var assemblies = theCombiner.Assemblies;
            int inputCount = theCombiner.GetInputsCount();
            float spacing = AssemblySpacing();
            var rows = new List<string>();
            for (int k = 0; k < assemblies.Count; k++)
            {
                var a = assemblies[k];
                Item main = a.Main;
                GameObject mainGo = main?.vItem as GameObject;
                var parts = new List<string>();
                for (int i = 0; i < inputCount; i++)
                {
                    int need = main != null ? Required(main, i) : requirements != null && i < requirements.Length ? requirements[i] : 0;
                    parts.Add($"{a.PartsOf(i).Count}/{need}");
                }
                int moving = 0;
                foreach (var mv in moves) if (mainGo != null && mv.Main == mainGo.transform) moving++;
                rows.Add($"{k}: {a.State.Name}" + (main != null ? $", main {main.Name}#{main.GetId()}" : "") +
                         $", parts {string.Join(" ", parts)}" + (moving > 0 ? $", {moving} moving" : ""));
                Vector3 mainSize = mainGo != null ? ItemVisuals.SizeOf(mainGo) : Vector3.zero;
                view.Places.Add((AssemblyPoint(k, assemblies.Count, spacing), 1f + mainSize.magnitude));
            }
            view.Set("assemblies", rows);
            if (!string.IsNullOrWhiteSpace(slotLabel)) ServiceRule.Describe(view, this);
            for (int i = 0; i < inputCount; i++) view.Place(EntryOf(i), 1f);
            view.Place(outItemPosition, 1f);
            view.Place(itemPosition, 1f);
        }

        /// <summary>True when an assembly's main item is drawn on its work point: while it is here before its process
        /// (<paramref name="gathering"/>: receiving, waiting for its resources, set up for — never left where the element
        /// before drew it), and while processing when no output point moves it.</summary>
        public static bool MainOnWorkPoint(bool gathering, ElementState state, bool hasOutPoint)
            => gathering || (state == ElementState.PROCESSING && !hasOutPoint);

        // assemblies side by side along the combiner's right axis (one assembly: on the work point)
        private Vector3 AssemblyPoint(int k, int count, float spacing) =>
            WorkPoint() + transform.right * ((k - (count - 1) * 0.5f) * spacing);

        private void PlaceMain(GameObject main, Vector3 work)
        {
            // a person on a lying work point (an operating table) lies on it, head as the place sets, as the service rule
            // lays one; off its carrier only (riding a bed it lies on the bed)
            var lie = main.GetComponent<PersonAnimator>() != null && ItemCarrier.Of(main) == null ? LyingPlaceAt(work) : null;
            if (lie != null)
            {
                PersonAnimator.SetPose(main, PersonAnimator.Pose.Lie, this);
                main.transform.SetPositionAndRotation(work + Vector3.up * ItemVisuals.PivotHeight(main), ServiceRule.LyingRotation(lie));
                // the table stands on the combiner's floor: the walk to it comes along the floor, not through the air
                main.GetComponent<PersonAnimator>().NoteFloor(Mathf.Min(transform.position.y, lie.position.y) + ItemVisuals.PivotHeight(main));
                return;
            }
            main.transform.SetPositionAndRotation(work + transform.up * ItemVisuals.PivotHeight(main), transform.rotation);
        }

        // the lying place at the work point: the work point itself, else an occupant lying place within LieReach of it
        private const float LieReach = 0.5f;
        private Transform LyingPlaceAt(Vector3 work)
        {
            if (ServicePlaces.Is(itemPosition, PlaceRole.Occupant, PlacePose.Lie)) return itemPosition;
            Transform best = null;
            float bestD = LieReach;
            foreach (var p in ServicePlaces.Of(this).Of(PlaceRole.Occupant))
            {
                if (p == null || !ServicePlaces.Is(p, PlaceRole.Occupant, PlacePose.Lie)) continue;
                Vector3 d = p.position - work; d.y = 0f;
                if (d.magnitude <= bestD) { bestD = d.magnitude; best = p; }
            }
            return best;
        }

        // the room a waiting component takes (its place kept while a visual reaction draws it)
        private void ReserveWaiting(GameObject go, int input, ref float stack, ref float pile)
        {
            Vector3 size = ItemVisuals.SizeOf(go);
            if (EntryOf(input) != null) pile += size.y * 1.02f;
            else stack += size.y;
        }

        // a component waiting for its assembly: piled on its input's entry, else by the Component Layout (part j of the input)
        private void PlaceWaiting(GameObject go, int input, int inputCount, int j, Vector3 work, Vector3 mainSize,
                                  ref float stack, ref float pile)
        {
            Vector3 size = ItemVisuals.SizeOf(go);
            Transform entry = EntryOf(input);
            if (entry != null)
            {
                go.transform.SetPositionAndRotation(entry.position + entry.up * (pile + ItemVisuals.PivotHeight(go)), entry.rotation);
                pile += size.y * 1.02f;
                return;
            }
            Vector3 o = PartOffset(componentLayout, input, inputCount, j, mainSize, size, separation, stack);
            stack += size.y;
            go.transform.SetPositionAndRotation(
                work + transform.right * o.x + transform.up * (o.y + ItemVisuals.PivotHeight(go)) + transform.forward * o.z,
                transform.rotation);
        }

        // On Load: the components gathered so far in the places the assembled load gives them (AttachOnTop's packing of the
        // whole set: what the main item carried in, then each input's parts in arrival order; the parts still to come
        // count with the size of their input's last one, so a place does not move when the set is completed)
        private void LayGathered(Combiner.Assembly a, GameObject main, int inputCount)
        {
            var parts = new List<GameObject>();
            var sizes = new List<Vector3>();
            Gathered(a, main, inputCount, parts, sizes, lay: true);
            bool carrier = !drawMainItem && visualMode == VisualMode.Attach;
            if (carrier && parts.Exists(p => p != null)) HideOwnLook(a.Process.theItem, main);
            LayOnLoad(main, parts, sizes, false, onBase: carrier);
        }

        // the parts of an assembly's load in their order (see LayGathered); `lay`: turned as they will lie (else only
        // measured as they will lie: a query, nothing moved)
        private void Gathered(Combiner.Assembly a, GameObject main, int inputCount, List<GameObject> parts, List<Vector3> sizes, bool lay)
        {
            Transform m = main.transform;
            void Add(GameObject go)
            {
                if (lay) go.transform.rotation = ItemHeading.InPlace(go, m.rotation);   // a load with a heading of its own keeps it
                parts.Add(go);
                sizes.Add(lay ? SizeIn(go, m) : SizeOnLoad(go, m));
            }
            Item mainItem = a.Process.theItem;
            var carried = mainItem.GetSubItems();
            if (carried != null)
                foreach (Item sub in carried)
                    if (sub.vItem is GameObject go && go != null)
                    {
                        bool part = inputOf.TryGetValue(sub, out int from);   // of a complete set (else what the main item carried in)
                        if (part && WaitsAtEntry(from)) continue;
                        if (part && VisualStage.Drives(sub, this)) { parts.Add(null); sizes.Add(SizeIn(go, m)); }
                        else Add(go);
                    }
            for (int i = 0; i < inputCount; i++)
            {
                if (WaitsAtEntry(i)) continue;   // never part of the load
                var gathered = a.PartsOf(i);
                foreach (Item item in gathered)
                    if (item.vItem is GameObject go && go != null)
                    {
                        // a part a visual reaction draws keeps its place in the load, empty for now
                        if (VisualStage.Drives(item, this)) { parts.Add(null); sizes.Add(SizeIn(go, m)); }
                        else Add(go);
                    }
                if (gathered.Count == 0 || !(gathered[gathered.Count - 1].vItem is GameObject last) || last == null) continue;
                Vector3 size = lay ? SizeIn(last, m) : SizeOnLoad(last, m);
                for (int r = gathered.Count; r < Required(mainItem, i); r++) { parts.Add(null); sizes.Add(size); }
            }
        }

        // the size of a part in the main item's axes once it lies on its load (turned as the main item, or keeping a heading
        // of its own), measured without turning it
        private static Vector3 SizeOnLoad(GameObject go, Transform m)
        {
            Vector3 world = ItemVisuals.SizeOf(go);
            Vector3 own = Quaternion.Inverse(go.transform.rotation) * world;
            own = new Vector3(Mathf.Abs(own.x), Mathf.Abs(own.y), Mathf.Abs(own.z));
            Vector3 s = Quaternion.Inverse(m.rotation) * (ItemHeading.InPlace(go, m.rotation) * own);
            return new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
        }

        /// <summary>
        /// Where a load set down at this combiner's point will rest (<see cref="IItemRestPlace"/>). A main item: on the
        /// work point, where it is drawn once it is in (<see cref="MainRestOf"/>). A part: with the
        /// <see cref="ComponentLayout.OnLoad"/> layout, its place on the load of the assembly that takes it (<see cref="Combiner.AssemblyFor"/>), gathering with its main
        /// item there (a truck's chassis at a pickup lane: its <c>LoadSocket</c>) — its own place when it is gathered already,
        /// else the first place still to come, else the next — so a crane lowers it onto the load, not onto the ground. False
        /// for another point and, for a part, with another layout, a column arm, or no main item there yet.
        /// </summary>
        public bool RestOf(Item item, string node, SimuLean.Resources.TaskExecutor carrier, out Vector3 pivot)
        {
            if (MainRestOf(item, node, carrier, out pivot)) return true;
            if (componentLayout != ComponentLayout.OnLoad || arm != null || theCombiner?.Assemblies == null || node == null) return false;
            if (node != theCombiner.Location && node != theCombiner.ArrivalNodeFor(item)) return false;
            if (!(item?.vItem is GameObject go) || go == null) return false;
            int inputCount = theCombiner.GetInputsCount();
            var its = theCombiner.Assemblies.Count > 1 ? theCombiner.AssemblyFor(item) : null;   // of several, the one that takes it
            foreach (var a in theCombiner.Assemblies)
            {
                if (its != null && a != its) continue;
                if (a.State != ElementState.RECEIVING || !(a.Process.theItem?.vItem is GameObject main) || main == null) continue;
                var parts = new List<GameObject>();
                var sizes = new List<Vector3>();
                Gathered(a, main, inputCount, parts, sizes, lay: false);
                int k = parts.IndexOf(go);
                if (k < 0)
                {
                    k = parts.IndexOf(null);
                    if (k < 0) { k = parts.Count; parts.Add(go); sizes.Add(SizeOnLoad(go, main.transform)); }
                    else { parts[k] = go; sizes[k] = SizeOnLoad(go, main.transform); }
                }
                pivot = PlacesOnLoad(main, parts, sizes, onBase: !drawMainItem && visualMode == VisualMode.Attach)[k].pivot;
                return true;
            }
            return false;
        }

        // Where the main item a carrier brings into the combiner itself (its parts go into its component inputs) will be drawn:
        // on the work point of the assembly that will take it. Not with a slot label: the item's own place is then its node.
        private bool MainRestOf(Item item, string node, SimuLean.Resources.TaskExecutor carrier, out Vector3 pivot)
        {
            pivot = default;
            if (carrier == null || node == null || theCombiner?.Assemblies == null || !string.IsNullOrWhiteSpace(slotLabel)) return false;
            if (!(item?.vItem is GameObject go) || go == null) return false;
            if (carrier.CurrentStep?.Kind == SimuLean.Resources.StepKind.Load) return false;   // taking it where it still waits, at a shared point
            if (node != theCombiner.ExpectedArrivalNodeFor(item) || !ItemRestPlaces.DeliversInto(carrier, theCombiner)) return false;
            Combiner.Assembly free = null;   // the first idle one, else one still turning over with no main item yet
            foreach (var a in theCombiner.Assemblies)
            {
                if (a.State == ElementState.IDLE) { free = a; break; }
                if (free == null && a.Process.GetItem() == null) free = a;
            }
            if (free == null) return false;
            pivot = AssemblyPoint(free.Index, theCombiner.Assemblies.Count, AssemblySpacing(go)) + transform.up * ItemVisuals.PivotHeight(go);
            return true;
        }

        /// <summary>The main item of the assembly <paramref name="member"/> of its team works on (or comes to), or null.</summary>
        public Item ItemServedBy(SimuLean.Resources.TaskExecutor member)
        {
            if (theCombiner?.Assemblies == null || member == null) return null;
            foreach (var a in theCombiner.Assemblies) if (UnityMultiServer.Serves(a.Process, member)) return a.Main;
            return null;
        }
        public int ServiceSlots => capacity;

        // the components input i needs for main item: its requirement, or the main item's label (Update Requirements)
        private int Required(Item mainItem, int input)
        {
            if (updateRequirements && updateLabels != null && input < updateLabels.Length
                && mainItem.GetLabelValue(updateLabels[input]) is object v)
                try { return System.Convert.ToInt32(v); } catch (System.Exception) { }
            return requirements != null && input < requirements.Length ? requirements[input] : 0;
        }

        // the input each component came through (recorded on arrival: the engine moves them into the cycle before the view
        // sees the process start)
        private readonly Dictionary<Item, int> inputOf = new Dictionary<Item, int>();

        /// <summary>The entry where component input <paramref name="input"/>'s parts wait: its Component Entry, else the
        /// station model's parts place (<c>PartsSocket</c>: an assembly bench's parts shelf; behind the main
        /// item they stood inside the bench's back panel), else null (the layout).</summary>
        private Transform EntryOf(int input)
        {
            if (componentEntries != null && input < componentEntries.Count && componentEntries[input] != null) return componentEntries[input];
            if (!partsLooked) { partsLooked = true; partsSocket = StationModel.Position(this, PartsSocket); }
            return partsSocket;
        }
        private Transform partsSocket;
        private bool partsLooked;

        // On Load: an input with a Component Entry of its own whose parts are used up in the process (a kit of brackets:
        // Main Only / New Item) waits at that entry, beside the parts laid out; parts that ride on (Attach) join the load
        private bool WaitsAtEntry(int input) =>
            componentLayout == ComponentLayout.OnLoad
            && (visualMode == VisualMode.MainOnly || (visualMode == VisualMode.NewItem && combinedItemPrefab != null))
            && componentEntries != null && input < componentEntries.Count && componentEntries[input] != null;

        /// <summary>The station model's node where the parts wait (the library's assembly bench).</summary>
        public const string PartsSocket = "PartsSocket";

        // ── the components travelling onto the main item (view only) ────────

        private sealed class PartMove
        {
            public Transform Part, Main;
            public Vector3 FromLocal, ToLocal;
            public Quaternion FromRotLocal, ToRotLocal;
            public Quaternion FromRotWorld;   // how it waited (a column arm's infeed stays put while the main item moves)
            // a part a visual reaction was drawing when the process started: a column arm picks it where it was drawn
            public bool Drawn;
            public Vector3 FromStation;   // its drawn pose in the combiner's frame (the infeed moves with the combiner)
            public double Start, Duration;
            public int Index, Count;
        }

        private readonly List<PartMove> moves = new List<PartMove>();

        /// <summary>Progress (0..1) of part <paramref name="k"/> of <paramref name="n"/> travelling onto the main item at sim
        /// time <paramref name="now"/>: the parts go one after another in the first 85 % of the process time.</summary>
        public static float MoveProgress(double now, double start, double duration, int k, int n)
        {
            if (duration <= 0 || n <= 0) return 1f;
            double span = duration * 0.85 / n;
            return Mathf.Clamp01((float)((now - (start + span * k)) / span));
        }

        /// <summary>Where a travelling part stands at progress <paramref name="p"/>: on the straight line from
        /// <paramref name="from"/> to <paramref name="to"/>, eased at both ends.</summary>
        public static Vector3 MovePose(Vector3 from, Vector3 to, float p)
        {
            float e = p * p * (3f - 2f * p);
            return Vector3.Lerp(from, to, e);
        }

        private void StartMoves(Item assembled, GameObject main, List<(Transform part, Vector3 pos, Quaternion rot)> from,
                                HashSet<Transform> drawn = null)
        {
            var clock = UnitySimClock.Instance;
            if (clock == null || from.Count == 0) return;
            double start = 0, duration = 0;
            foreach (var a in theCombiner.Assemblies)
                if (a.Process.GetItem() == assembled) { start = a.Process.loadTime; duration = a.Process.lastDelay; }
            if (duration <= 0) return;
            Transform m = main.transform;
            for (int k = 0; k < from.Count; k++)
            {
                var (part, pos, rot) = from[k];
                var mv = new PartMove
                {
                    Part = part, Main = m, ToLocal = part.localPosition, ToRotLocal = part.localRotation,
                    FromLocal = m.InverseTransformPoint(pos), FromRotLocal = Quaternion.Inverse(m.rotation) * rot, FromRotWorld = rot,
                    Start = start, Duration = duration, Index = k, Count = from.Count,
                    // a column arm picks a drawn part where it was drawn when it can reach it there, else from its infeed slot
                    Drawn = drawn != null && drawn.Contains(part) && (arm == null || arm.Reaches(part.gameObject, pos)),
                    FromStation = transform.InverseTransformPoint(pos),
                };
                moves.Add(mv);
                Place(mv, 0f);
            }
        }

        private void AdvanceMoves()
        {
            if (moves.Count == 0) return;
            var clock = UnitySimClock.Instance;
            double now = clock != null ? clock.SmoothSimTime : double.MaxValue;
            for (int i = moves.Count - 1; i >= 0; i--)
            {
                var mv = moves[i];
                if (mv.Part == null || mv.Main == null) { moves.RemoveAt(i); continue; }
                float p = MoveProgress(now, mv.Start, mv.Duration, mv.Index, mv.Count);
                if (p >= 1f)
                {
                    mv.Part.localPosition = mv.ToLocal;
                    mv.Part.localRotation = mv.ToRotLocal;
                    moves.RemoveAt(i);
                }
                else Place(mv, p);
            }
        }

        // the station model's column arm (the library palletizer), found when the run binds; null = none
        private ColumnArm arm;
        // where a case of a column arm waits: its slot on the infeed (its index among those not yet carried off), moved up
        // as the cases ahead of it leave
        private Vector3 InfeedOf(PartMove mv)
        {
            var clock = UnitySimClock.Instance;
            double now = clock != null ? clock.SmoothSimTime : 0;
            var ahead = new List<float>();
            foreach (var other in moves)
                if (other.Main == mv.Main && other.Index < mv.Index)
                    ahead.Add(MoveProgress(now, other.Start, other.Duration, other.Index, other.Count));
            int gone = mv.Index - ahead.Count;   // the ones ahead already laid (their moves are over)
            float slot = ColumnArm.Advance(mv.Index - gone, ahead);
            float length = Mathf.Abs((Quaternion.Inverse(transform.rotation) * ItemVisuals.SizeOf(mv.Part.gameObject)).x);
            return arm.InfeedPoint(mv.Part.gameObject, transform, slot * (length + ColumnArm.InfeedGap));
        }

        // the parts travelling onto main reach their places now
        private void FinishMoves(GameObject main)
        {
            if (main == null) return;
            for (int i = moves.Count - 1; i >= 0; i--)
            {
                var mv = moves[i];
                if (mv.Main != main.transform) continue;
                if (mv.Part != null)
                {
                    mv.Part.localPosition = mv.ToLocal;
                    mv.Part.localRotation = mv.ToRotLocal;
                }
                moves.RemoveAt(i);
            }
        }

        private void Place(PartMove mv, float p)
        {
            Transform m = mv.Main;
            Quaternion fromRot = m.rotation * mv.FromRotLocal, toRot = m.rotation * mv.ToRotLocal;
            if (arm != null)
            {
                // the case being carried now drives the arm, picked at the pick point; the others wait on the infeed
                // a drawn part waits and is picked at one point, where it was drawn
                Vector3 drawnAt = mv.Drawn ? transform.TransformPoint(mv.FromStation) : default;
                Vector3 pickAt = mv.Drawn ? drawnAt : arm.InfeedPoint(mv.Part.gameObject, transform, 0f);
                if (p <= 0f) { mv.Part.position = mv.Drawn ? drawnAt : InfeedOf(mv); mv.Part.rotation = mv.FromRotWorld; return; }
                mv.Part.position = arm.Carry(mv.Part.gameObject, pickAt, m.TransformPoint(mv.ToLocal), p, p < 1f, out float turn);
                mv.Part.rotation = Quaternion.Slerp(mv.FromRotWorld, toRot, turn);
                return;
            }
            mv.Part.position = MovePose(m.TransformPoint(mv.FromLocal), m.TransformPoint(mv.ToLocal), p);
            mv.Part.rotation = Quaternion.Slerp(fromRot, toRot, p);
        }

        /// <summary>Where a waiting component's bottom stands relative to its assembly's work point, in the combiner's
        /// axes (x right, y up, z forward). Behind (and On Load while its main item is not there): column
        /// <paramref name="input"/> of <paramref name="inputCount"/> behind the main item, <paramref name="layer"/> items high. On Work Point: centred on the work point, at
        /// <paramref name="stackHeight"/> (the main item and the parts already there).</summary>
        public static Vector3 PartOffset(ComponentLayout layout, int input, int inputCount, int layer, Vector3 mainSize,
                                           Vector3 size, float separation, float stackHeight)
        {
            if (layout == ComponentLayout.OnWorkPoint) return new Vector3(0f, stackHeight, 0f);
            float step = separation > 0f ? separation : Mathf.Max(size.x, size.z) * 1.15f;
            float x = (input - (inputCount - 1) * 0.5f) * step;
            float back = (mainSize.z + size.z) * 0.5f + step * 0.15f;   // behind the main item (+Z: the front is −Z)
            return new Vector3(x, size.y * 1.05f * layer, back);
        }

        // Distance between assemblies: the field, else the widest main item seen (1.4 ×), else 2 units; with `coming`, as it
        // will be once that main item is in.
        private float lastMainWidth;
        private float AssemblySpacing(GameObject coming = null)
        {
            if (assemblySpacing > 0f) return assemblySpacing;
            if (theCombiner.Assemblies.Count < 2) return 0f;
            foreach (var a in theCombiner.Assemblies)
                if (a.Process.theItem?.vItem is GameObject go && go != null)
                    lastMainWidth = Mathf.Max(lastMainWidth, ItemVisuals.SizeOf(go).x);
            float width = coming != null ? Mathf.Max(lastMainWidth, ItemVisuals.SizeOf(coming).x) : lastMainWidth;
            return width > 0f ? width * 1.4f : 2f;
        }

        /// <summary>Where the assembly happens: <see cref="itemPosition"/> when set, else the top of the combiner's footprint.</summary>
        private Vector3 WorkPoint()
        {
            if (itemPosition != null && itemPosition != transform) return itemPosition.position;
            // the footprint measured once per run, in the element's axes
            if (workLocal == null)
            {
                ItemVisuals.Footprint(this, out _, out Vector3 top);
                workLocal = transform.InverseTransformPoint(top);
            }
            return transform.TransformPoint(workLocal.Value);
        }
        private Vector3? workLocal;

        /// <summary>
        /// Upstream elements whose Next Elements include this combiner, in connection order:
        /// [0] = main input, [k] = component input k − 1. Listed <see cref="inputOrder"/> entries
        /// first (those that really connect here), then the rest in hierarchy order
        /// (<see cref="ExtractionRules.InputOrder{T}"/>).
        /// </summary>
        public List<SElement> ResolveInputOrder()
        {
            var upstream = new List<SElement>();
            foreach (SElement se in UnityCompat.FindAll<SElement>(true))
                if (se != null && se != this && se.SendsTo(this))
                    upstream.Add(se);
            // destroyed entries dropped here (Unity's null), the rule compares references
            var listed = inputOrder?.FindAll(se => se != null);
            return ExtractionRules.InputOrder(upstream, listed, se => HierarchyKey(se.transform));
        }

        /// <summary>
        /// A connection from <paramref name="upstream"/> was just made (the editor's Connect tool, <c>simulean_connect</c>):
        /// it takes the next input, as in the engine (connection order: the first one connected is the main input). The
        /// inputs already connected keep their place (<see cref="inputOrder"/> is fixed with them).
        /// </summary>
        public void NoteConnected(SElement upstream)
        {
            // an element the list placed before it was connected (inputOrder set, then the connections, in one
            // simulean_apply) keeps its place, and so do the others still waiting for theirs: the connection order replaced
            // the list the user had given
            var listed = inputOrder?.FindAll(se => se != null) ?? new List<SElement>();
            if (placedBeforeConnected.Remove(upstream)) { inputOrder = listed; return; }
            var order = ResolveInputOrder();
            if (!order.Remove(upstream)) return;
            if (placedBeforeConnected.Count > 0)
            {
                // the list's connected and still-awaited entries in its order, then the other connections
                var connected = new HashSet<SElement>(order);
                var merged = listed.FindAll(se => connected.Contains(se) || placedBeforeConnected.Contains(se));
                foreach (var se in order) if (!merged.Contains(se)) merged.Add(se);
                order = merged;
            }
            order.Add(upstream);
            inputOrder = order;
        }

        // the listed elements not connected yet when inputOrder was set (by simulean_set / simulean_apply); not serialized:
        // what matters is the connections that follow in the same edit
        [System.NonSerialized] private readonly HashSet<SElement> placedBeforeConnected = new HashSet<SElement>();

        /// <summary>inputOrder was just set: the elements it names that are not connected yet keep their place when they are
        /// (<see cref="NoteConnected"/>).</summary>
        public void NoteInputOrderSet()
        {
            placedBeforeConnected.Clear();
            var connected = new HashSet<SElement>();
            foreach (SElement se in UnityCompat.FindAll<SElement>(true))
                if (se != null && se != this && se.SendsTo(this)) connected.Add(se);
            if (inputOrder != null) foreach (var se in inputOrder) if (se != null && !connected.Contains(se)) placedBeforeConnected.Add(se);
        }

        /// <summary>The list feeding input <paramref name="index"/> (0 = main), or null when a connection does.</summary>
        public ListInput ListInputAt(int index) =>
            listInputs?.Find(li => li != null && li.list != null && li.input == index);

        /// <summary>
        /// Every input in order ([0] = main, [k] = component k − 1): the connected element feeding it, or
        /// null when a list feeds it. Connections (<see cref="ResolveInputOrder"/>) fill the inputs that no
        /// list takes; extra connections are appended so the count check can report them.
        /// </summary>
        public List<SElement> ResolveInputSlots()
            => ExtractionRules.InputSlots(ResolveInputOrder(), (requirements?.Length ?? 0) + 1, i => ListInputAt(i) != null);

        /// <summary>Number of inputs that have a feeder (connection or list).</summary>
        public int FedInputCount()
        {
            int lists = 0;
            var seen = new HashSet<int>();
            if (listInputs != null)
                foreach (var li in listInputs)
                    if (li != null && li.list != null && seen.Add(li.input)) lists++;
            return ResolveInputOrder().Count + lists;
        }

        private static string HierarchyKey(Transform t)
        {
            string key = "";
            for (; t != null; t = t.parent) key = t.GetSiblingIndex().ToString("D6") + "/" + key;
            return key;
        }

        protected override void OnBound(Element built)
        {
            theCombiner = (Combiner)built;
            ServiceRule.Reset(this);
            arm = ColumnArm.Find(this);
            ItemRestPlaces.Register(this);   // a crane setting a main item (On Load: a part too) down here is told where it will rest
            // the assembled item may leave in the same frame its process ends (a fast run): its parts are in place first,
            // or the next station measures it with a part still on the way (a palletizer then packed it as wider)
            theCombiner.ProcessEnded += (_, item) => FinishMoves(item.vItem as GameObject);
            if (FedInputCount() != requirements.Length + 1)
                Debug.LogError($"{name}: {FedInputCount()} input(s) are fed (connections + lists) but it needs " +
                               $"{requirements.Length + 1} (1 main + {requirements.Length} component inputs, one per requirement).");
        }

        void IVElement.ReportState(string msg)
        {
            //No Implementation   
        }

        object IVElement.GenerateItem(int myId)
        {
            throw new System.NotImplementedException("GenerateItem is not used in UnityCombiner.");

        }

        void IVElement.LoadItem(Item vItem)
        {
            // components arriving: placed by LateUpdate while the combiner gathers; their input is remembered
            if (theCombiner?.Assemblies == null) return;
            foreach (var a in theCombiner.Assemblies)
                for (int i = 0; i < theCombiner.GetInputsCount(); i++)
                    foreach (Item p in a.PartsOf(i))
                        if (p == vItem) { inputOf[vItem] = i; return; }
        }

        // The process starts: the main item on its work point and the components where they wait (an assembly can start
        // in the instant its main item arrives, before any frame drew it gathering).
        private void LayOutForStart(Item assembled, GameObject main, List<Item> subs)
        {
            var assemblies = theCombiner.Assemblies;
            int k = 0;
            for (int n = 0; n < assemblies.Count; n++) if (assemblies[n].Process.GetItem() == assembled) k = n;
            Vector3 work = AssemblyPoint(k, assemblies.Count, AssemblySpacing());
            if (!VisualStage.Drives(assembled, this)) PlaceMain(main, work);
            if (subs == null) return;
            PlaceParts(subs, work, ItemVisuals.SizeOf(main), entriesOnly: false);
            foreach (Item sub in subs) inputOf.Remove(sub);
        }

        // a complete set not started yet: On Load its parts in the load, those of an input with its own entry there; else
        // every part where it waits
        private void LayComplete(Combiner.Assembly a, GameObject main, Vector3 work, Vector3 mainSize, int inputCount)
        {
            var subs = a.Process.theItem.GetSubItems();
            if (subs == null || subs.Count == 0) return;
            bool onLoad = componentLayout == ComponentLayout.OnLoad;
            if (onLoad) LayGathered(a, main, inputCount);
            PlaceParts(subs, work, mainSize, entriesOnly: onLoad);
        }

        // the parts of a complete set where their inputs' parts wait (entriesOnly: those of On Load inputs with an entry)
        private void PlaceParts(List<Item> subs, Vector3 work, Vector3 mainSize, bool entriesOnly)
        {
            int inputCount = theCombiner.GetInputsCount();
            var piles = new float[inputCount];
            var counts = new int[inputCount];
            float stack = mainSize.y, behind = 0f;
            foreach (Item sub in subs)
            {
                if (!inputOf.TryGetValue(sub, out int i) || i >= inputCount || (entriesOnly && !WaitsAtEntry(i))) continue;
                if (!(sub.vItem is GameObject go) || go == null) continue;
                if (VisualStage.Drives(sub, this))
                {
                    // its place stays taken: the parts after it do not close up
                    if (arm != null) arm.ReserveWaiting(go, transform, ref behind);
                    else { ReserveWaiting(go, i, ref stack, ref piles[i]); counts[i]++; }
                    continue;
                }
                if (arm != null) arm.PlaceWaiting(go, transform, ref behind);
                else PlaceWaiting(go, i, inputCount, counts[i]++, work, mainSize, ref stack, ref piles[i]);
            }
        }

        // a visual reaction drawing a part lets it go: the process takes the parts
        private static void TakeOverAll(List<Item> subs)
        {
            if (subs != null) foreach (Item sub in subs) VisualStage.TakeOver(sub);
        }

        /// <summary>Processing starts: the components join the main item (how they look depends on <see cref="visualMode"/>).</summary>
        void IVElement.UnloadItem(Item vItem)
        {
            var main = vItem.vItem as GameObject;
            var subs = vItem.GetSubItems();
            VisualMode mode = visualMode == VisualMode.NewItem && combinedItemPrefab == null ? VisualMode.Attach : visualMode;

            if (mode == VisualMode.Attach && main != null)
            {
                // where the components waited: they travel from there during the process (animateAssembly; On Load they
                // are already in their places)
                bool travel = animateAssembly && (componentLayout != ComponentLayout.OnLoad || arm != null);   // a column arm carries them
                // the parts a visual reaction was drawing travel from where it drew them (not from their waiting place)
                HashSet<Transform> drawn = null;
                if (travel && subs != null && VisualStage.Current != null)
                    foreach (Item sub in subs)
                        if (sub.vItem is GameObject dg && dg != null && VisualStage.Drives(sub))   // a chain draws it (not a claim)
                            (drawn ??= new HashSet<Transform>()).Add(dg.transform);
                if (travel) LayOutForStart(vItem, main, subs);
                TakeOverAll(subs);   // the parts are the combiner's from now on
                var from = new List<(Transform, Vector3, Quaternion)>();
                if (travel && subs != null)
                    foreach (Item sub in subs)
                        if (sub.vItem is GameObject sg && sg != null) from.Add((sg.transform, sg.transform.position, sg.transform.rotation));
                // a main item that only carries (drawMainItem off): its own look goes, the parts ride on its base
                bool carrier = !drawMainItem && subs != null && subs.Exists(s => s.vItem is GameObject g && g != null);
                if (carrier) HideOwnLook(vItem, main);
                AttachOnTop(main, subs, carrier);
                StartMoves(vItem, main, from, drawn);
                if (subs != null) foreach (Item sub in subs) inputOf.Remove(sub);
                return;
            }

            TakeOverAll(subs);
            // MainOnly / NewItem: the components' visuals are consumed
            if (subs != null)
                foreach (Item sub in subs)
                {
                    inputOf.Remove(sub);
                    if (sub.vItem is GameObject subGItem && subGItem != null)
                    {
                        UnityCompat.DestroyObject(subGItem);
                        sub.vItem = null;
                    }
                }

            if (mode == VisualMode.NewItem && main != null)
            {
                GameObject newItem = Instantiate(combinedItemPrefab, main.transform.position, main.transform.rotation);
                newItem.SetActive(true);
                newItem.name = "CombinedItem" + vItem.GetId();
                UnityCompat.DestroyObject(main);
                vItem.vItem = newItem;   // the new visual travels on with the item
            }
        }

        // the components as children of the main item, packed on its top (rows, then layers; each part its own size); a
        // share of a walled container's outer footprint that its inside floor offers (the library tote: 0.356 / 0.404)
        private const float ContainerInside = (float)Combiner.ContainerInside;

        // container model (pallet, tote, roll cage) marks where its load rests with a LoadSocket node; the parts are turned
        // a quarter when that packs them lower (cartons lengthwise in a tote)
        internal static void AttachOnTop(GameObject main, List<Item> subs, bool onBase = false, Vector2 floor = default)
        {
            if (subs == null || subs.Count == 0) return;
            Transform m = main.transform;
            var parts = new List<GameObject>();
            var sizes = new List<Vector3>();
            foreach (Item sub in subs)
            {
                if (!(sub.vItem is GameObject go) || go == null) continue;
                go.transform.rotation = ItemHeading.InPlace(go, m.rotation);   // a load with a heading of its own keeps it
                parts.Add(go);
                sizes.Add(SizeIn(go, m));
            }
            LayOnLoad(main, parts, sizes, true, onBase, floor);
        }

        /// <summary>
        /// Hides the main item's own look (<see cref="drawMainItem"/> off): its renderers stop drawing
        /// (<see cref="Renderer.forceRenderingOff"/>), those of the items it carries excepted. Their bounds still count, so
        /// the next elements size and place the assembled item by the hidden look too. Nothing turns it back on: the main item was only a
        /// carrier (a header), so it stays unseen after a Separator takes its components off.
        /// </summary>
        public static void HideOwnLook(Item mainItem, GameObject main)
        {
            if (main == null) return;
            var carried = new List<Transform>();
            var subs = mainItem?.GetSubItems();
            if (subs != null)
                foreach (Item sub in subs)
                    if (sub?.vItem is GameObject g && g != null) carried.Add(g.transform);
            foreach (var r in main.GetComponentsInChildren<Renderer>(true))
            {
                bool ofCarried = false;
                foreach (var c in carried) if (r.transform.IsChildOf(c)) { ofCarried = true; break; }
                if (!ofCarried) r.forceRenderingOff = true;
            }
        }

        /// <summary>Lays <paramref name="parts"/> (turned as the main item, of <paramref name="sizes"/> in its axes) in
        /// their places in <paramref name="main"/>'s load: packed on its top (<see cref="PackOnTop"/>), inside a walled
        /// container, turned a quarter when that packs them lower (or as low and further inside). A null part is a place kept for a part still to come.
        /// A part with a heading of its own (<see cref="ItemHeading"/>: a box a stacking crane set down) keeps it.
        /// <paramref name="attach"/>: the parts become children of the main item. <paramref name="onBase"/>: packed from
        /// the main item's base instead of its top (a main item not drawn, <see cref="drawMainItem"/> off). <paramref name="floor"/>: x and z of
        /// the ground they are packed on, round the load socket (a lorry's deck; none = the main item's own size).</summary>
        public static void LayOnLoad(GameObject main, IList<GameObject> parts, List<Vector3> sizes, bool attach, bool onBase = false, Vector2 floor = default)
        {
            var places = PlacesOnLoad(main, parts, sizes, onBase, floor);
            Transform m = main.transform;
            for (int k = 0; k < parts.Count; k++)
            {
                GameObject go = parts[k];
                if (go == null) continue;
                go.transform.SetPositionAndRotation(places[k].pivot, places[k].rotation);
                if (attach) go.transform.SetParent(m, true);
            }
        }

        /// <summary>Where <see cref="LayOnLoad"/> puts each of <paramref name="parts"/> (its pivot and rotation), without
        /// moving them. <paramref name="onBase"/>: from the main item's base, where its bottom is (its own top and load
        /// socket ignored: a main item that is not drawn), so the parts stand where it stands.</summary>
        public static List<(Vector3 pivot, Quaternion rotation)> PlacesOnLoad(GameObject main, IList<GameObject> parts, List<Vector3> sizes,
                                                                             bool onBase = false, Vector2 floor = default)
        {
            Transform m = main.transform;
            Vector3 mainSize = SizeIn(main, m);
            Transform socket = onBase ? null : ItemVisuals.LoadSocket(main);
            Vector3 top = onBase ? m.position - m.up * ItemVisuals.PivotHeight(main)
                        : socket != null ? socket.position : m.position + m.up * ItemVisuals.TopAbovePivot(main);
            // a socket well below the model's top is the floor of a container with walls (tote, roll cage): pack inside
            // them, not on the outer footprint (a pallet's socket is its deck, the top)
            if (floor.x > 0f && floor.y > 0f) mainSize = new Vector3(floor.x, mainSize.y, floor.y);
            else if (socket != null && ItemVisuals.TopAbovePivot(main) - Vector3.Dot(socket.position - m.position, m.up) > 0.05f)
                mainSize = new Vector3(mainSize.x * ContainerInside, mainSize.y, mainSize.z * ContainerInside);
            var at = PackOnTop(mainSize, sizes);
            var turnedSizes = sizes.ConvertAll(s => new Vector3(s.z, s.y, s.x));
            var turnedAt = PackOnTop(mainSize, turnedSizes);
            // turned when that packs them lower, or as low and further inside the footprint (a carton lengthwise in a tote)
            float loadTop = LoadTop(at, sizes), turnedTop = LoadTop(turnedAt, turnedSizes);
            // never a quarter turn for a load with a heading of its own: it lies as it came (its sizes are already its own)
            bool keeps = false;
            foreach (var go in parts) if (go != null && ItemHeading.TryGet(go, out _)) { keeps = true; break; }
            bool turn = !keeps && (turnedTop < loadTop - 1e-4f
                        || (turnedTop < loadTop + 1e-4f && Overhang(turnedAt, turnedSizes, mainSize) < Overhang(at, sizes, mainSize) - 1e-4f));
            if (turn) at = turnedAt;
            var places = new List<(Vector3, Quaternion)>(parts.Count);
            for (int k = 0; k < parts.Count; k++)
            {
                GameObject go = parts[k];
                if (go == null) { places.Add((default, default)); continue; }
                Quaternion rotation = ItemHeading.InPlace(go, turn ? m.rotation * Quaternion.Euler(0f, 90f, 0f) : m.rotation);
                places.Add((top + m.right * at[k].x + m.forward * at[k].z + m.up * (at[k].y + ItemVisuals.PivotHeight(go)), rotation));
            }
            return places;
        }

        // the height of a packed load above the main item's top
        private static float LoadTop(List<Vector3> at, List<Vector3> sizes)
        {
            float top = 0f;
            for (int k = 0; k < at.Count; k++) top = Mathf.Max(top, at[k].y + sizes[k].y);
            return top;
        }

        // how far a packed load reaches beyond the main item's top (or a container's inside), the most of any part
        private static float Overhang(List<Vector3> at, List<Vector3> sizes, Vector3 mainSize)
        {
            float over = 0f;
            for (int k = 0; k < at.Count; k++)
                over = Mathf.Max(over, Mathf.Max(Mathf.Abs(at[k].x) + sizes[k].x * 0.5f - mainSize.x * 0.5f,
                                                 Mathf.Abs(at[k].z) + sizes[k].z * 0.5f - mainSize.z * 0.5f));
            return over;
        }

        // an item's size along the axes of frame (its renderers' world bounds turned into the frame)
        private static Vector3 SizeIn(GameObject go, Transform frame)
        {
            Vector3 s = Quaternion.Inverse(frame.rotation) * ItemVisuals.SizeOf(go);
            return new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z));
        }

        /// <summary>Where parts of <paramref name="sizes"/> rest on a main item of <paramref name="mainSize"/>: the bottom
        /// centre of each, from the centre of its top (x right, y up, z forward) — the engine's <see cref="TopPacking"/>, the
        /// packing the model's load height (<see cref="Combiner.LoadHeight"/>) counts with.</summary>
        public static List<Vector3> PackOnTop(Vector3 mainSize, IList<Vector3> sizes)
        {
            var parts = new List<(double x, double y, double z)>(sizes.Count);
            foreach (Vector3 s in sizes) parts.Add((s.x, s.y, s.z));
            var places = TopPacking.Places(mainSize.x, mainSize.z, parts);
            var at = new List<Vector3>(places.Length);
            foreach (var p in places) at.Add(new Vector3((float)p.x, (float)p.y, (float)p.z));
            return at;
        }

        private void OnDisable() => ItemRestPlaces.Unregister(this);

        public override void ClearViews()
        {
            ItemRestPlaces.Unregister(this);   // the run is over (bound again by the next run)
            workLocal = null;
            moves.Clear();
            inputOf.Clear();
            var items = new List<Item>(theCombiner.GetItems());
            foreach (Item it in items)
            {
                if (it.vItem is GameObject go)
                    UnityCompat.DestroyObject(go);
                if (batchMode && it.GetSubItems() != null)
                {
                    foreach (Item sub in it.GetSubItems())
                    {
                        if (sub.vItem is GameObject subGo)
                            UnityCompat.DestroyObject(subGo);
                    }
                }
            }

            if (serverAnimator != null)
            {
                serverAnimator.speed = 1f;
                serverAnimator.SetBool("WorkInProgress", false);
            }

        }
    }
}
