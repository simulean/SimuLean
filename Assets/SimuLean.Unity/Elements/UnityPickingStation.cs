using System;
using System.Collections.Generic;
using SimuLean;
using SimuLean.Data;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>One SKU→qty row of a static pick list.</summary>
    [Serializable]
    public class PickRow
    {
        [Tooltip("SKU to pick.")]
        public string sku;
        [Tooltip("Quantity of the SKU per container.")]
        public int qty = 1;
    }

    /// <summary>
    /// Unity Component for the <see cref="PickingStation"/> element.
    ///
    /// Flow: container/order items arrive via upstream elements' nextElements;
    /// stock items flow from <see cref="stockSources"/> into the station's SKU
    /// stock port. The pick list per container is resolved in priority order:
    /// SQLite table → container labels (prefix) → static Inspector list.
    /// After each pick cycle, non-picked stock is flushed to
    /// <see cref="returnsDestinations"/>.
    ///
    /// View (read-only; the library model is the PickingStation pick-to-light workstation): the container being picked
    /// stands on <see cref="itemPosition"/> (the model's <c>Place_Occupant_Stand_0</c>, the tote's place on the worktop); the stock
    /// waits in the model's bins (<c>StockSocket_0</c>, <c>_1</c>…, one SKU per bin in the order the SKUs first arrive,
    /// packed in <see cref="binSize"/>); with several open orders (<c>openOrders</c>) the open order containers stand on the
    /// bins instead, one per put-wall cell (<see cref="PutWallPlace"/>), and the one closing on the worktop; during the pick time the picked items travel one after another from their bins
    /// into the container, which carries them on (children of its visual). A model with a <c>SourceSocket</c> (a goods-to-person
    /// station with a conveyor front row) keeps the source containers off the bins: the one picked from stands on
    /// <c>SourceSocket</c>, the next on <c>PreSource</c> (<see cref="SourcePlace"/>), and the bins are the open orders' cells
    /// only. On a model without a <c>Place_Occupant_Stand_0</c> the order in the job slot stays on its cell while it closes. Pieces an open order
    /// takes from a source's sub-items are laid in its container. A complete order whose cell is held downstream
    /// (<see cref="holdCellUntil"/>) stays drawn on its cell until a carrier collecting it takes it. With <see cref="cellLights"/>
    /// the model's per-cell lights (<c>PutLight_k</c>, <c>CompleteLight_k</c>) show the put target and the complete orders.
    /// </summary>
    [SimuLean.Unity.SimuLeanElement(SimuLean.Unity.SimuLeanModules.Assembly, "Picking Station", Model = "PickingStation/PickingStation.fbx", Description = "Picks SKUs from a stock port into containers; surplus returns", Order = 11, Icon = "PickingStation/PickingStation.fbx")]
    public class UnityPickingStation : SElement, IVElement, IProcessResourceUser, ISetupUser, IHeldLoadPlace, IFacePresentingPlace, IViewState, IStagePlaces
    {
        [Tooltip("Setup (changeover) before a container's process: when (by the container), how long, by whom (Setup section).")]
        public StationSetupConfig setup = new StationSetupConfig();
        public StationSetupConfig Setup => setup;
        [Tooltip("Reserve room downstream before a job starts: the job waits (BLOCKED, its item inside, no resource taken) until " +
                 "a place at its next element can be promised, so the item never waits blocked after its process. A routing rule " +
                 "is evaluated at the start and kept. Behind a general, carrier or walk link (not a list).")]
        public bool reserveExit;


        [Header("Pick cycle duration")]
        [Tooltip("Time to pick one container (expressions read the container and the station).")]
        public RandomProcessConfig delayStrategy = new RandomProcessConfig();

        [Header("Stock input")]
        [Tooltip("Upstream elements feeding stock/material items into the stock port. " +
                 "Leave their own nextElements empty — this station wires them.")]
        public List<SElement> stockSources = new List<SElement>();

        [Tooltip("Max items held in the stock buffer; -1 = unbounded.")]
        public int stockCapacity = -1;

        [Header("Source containers (goods-to-person)")]
        [Tooltip("The stock port receives source containers (shelf pods, totes) holding stock of several SKUs on their labels " +
                 "<stock prefix><SKU>: each order line takes its pieces from a source present, after turning it to the line's " +
                 "face; a source goes back by the returns port once no line of the current (or the waiting) order needs it.")]
        public bool sourceContainers = false;
        [Tooltip("Source containers: its Transport carries the order containers to the next elements too. Off: they leave by a " +
                 "plain link (a conveyor) and the team carries only the source containers back through the returns port.")]
        public bool transportOrders = true;
        [Tooltip("Source containers: containers called and not presented yet, at most (0 = it calls none) — on their way, " +
                 "waiting before Call To, in the approach cells. For the lines no container present or called holds a SKU of, it " +
                 "calls one from Call From for Call To: the one holding the SKU its storage scores best from Call To " +
                 "(retrievalScore, e.g. the nearest), ties by the other lines it serves. A call needs no free place at Call To: " +
                 "the containers beyond the approach cells' places wait on their carriers on the network before it.")]
        [Min(0)] public int callAhead = 0;
        [Tooltip("Waiting orders whose lines are called ahead after the current one's (1 = the next order). More calls " +
                 "containers that reach the bay before the ones the current order needs and go back unused.")]
        [Min(0)] public int callOrdersAhead = 1;
        [Tooltip("The list its containers are published to (a storage's stock list).")]
        public UnitySimList callFrom;
        [Tooltip("The element the called containers go to (its first approach cell; it pulls from Call From and then receives " +
                 "only what is called).")]
        public SElement callTo;
        [Tooltip("Where its orders wait (a queue in front of it): their lines are called ahead. Empty = the current order only.")]
        public SElement waitingOrders;
        [Tooltip("Source containers: orders held open at once (1 = one order at a time). More = a put wall: that many order " +
                 "containers stand on the model's bins (StockSocket_0, _1…), every line of any of them is picked from the " +
                 "container presented, and each order leaves when its last line is picked. A model with a SourceSocket draws " +
                 "the source picked from there and the next on PreSource.")]
        [Min(1)] public int openOrders = 1;
        [Tooltip("Several open orders: which one a line is picked for next — the oldest, or the one nearest completion " +
                 "(fewest lines left).")]
        public OpenOrderRule openOrderRule = OpenOrderRule.OldestOrder;
        [Tooltip("Several open orders: the order label that names its cell (0, 1…; e.g. side = 0 for PUT A, 1 for PUT B). An " +
                 "order naming a cell enters only while that cell is free. Empty = each order takes the lowest free cell.")]
        public string cellLabel = "";
        [Tooltip("Several open orders: the element downstream (the queue complete orders wait in for a packer) until whose exit " +
                 "a complete order keeps its cell: it counts as open and stays drawn on its cell, so no new order takes a cell " +
                 "that still shows a complete one. Empty = the cell frees as the order leaves.")]
        public SElement holdCellUntil;
        [Tooltip("Source containers: a source's stock of a SKU also counts the pieces it carries of that type (its sub-items: " +
                 "a batch tote); a line moves them into the order first, then takes the rest from the stock label.")]
        public bool subItemStock = false;
        [Tooltip("Source containers: each order line (its turn and pick) takes the Process resources (processBy: the " +
                 "operator's team) — asked when the line can start, held for it, released after it; the order's own process " +
                 "asks them as always. A member standing at the station starts at once: a dedicated picker changes no time and " +
                 "reads the station's processing share. Off = only the order's own process takes them.")]
        public bool lineResources = false;
        [Tooltip("A source's stock of SKU X is its numeric label <prefix>X.")]
        public string stockLabelPrefix = PickingStation.DefaultStockLabelPrefix;
        [Tooltip("The source's label of the face it presents (1..faces); set when it turns.")]
        public string faceLabel = PickingStation.DefaultFaceLabel;
        [Tooltip("A line's face: the order's label <prefix>X, else the source's (absent = no turn).")]
        public string faceLabelPrefix = PickingStation.DefaultFaceLabelPrefix;
        [Tooltip("Faces of a source container (4: a turn step is a quarter turn).")]
        [Min(1)] public int faces = 4;
        [Tooltip("Time per step between adjacent faces, in model time units.")]
        [Min(0f)] public float faceTurnTime = 0f;
        [Tooltip("Time added once to every turn, in model time units.")]
        [Min(0f)] public float faceTurnBaseTime = 0f;
        [Tooltip("Time of one order line's pick (expressions read the order container and the station).")]
        public RandomProcessConfig lineTime = new RandomProcessConfig { constantValue = 0 };

        [Header("Returns")]
        [Tooltip("On: the stock not picked leaves after each container (an order kitted from stock brought for it). " +
                 "Off: it stays in the bins for the next containers (a goods-to-person station).")]
        public bool returnLeftovers = true;

        [Tooltip("Where the items not picked go after each pick cycle, in order (e.g. a returns conveyor, then a second " +
                 "one); Returns Strategy chooses among them. None = returned items are discarded (counted on the returns port).")]
        public List<SElement> returnsDestinations = new List<SElement>();

        [Tooltip("Which returns destination gets each returned item, as an output strategy (first available, an expression…); " +
                 "only read with more than one destination.")]
        public OutputStrategyConfig returnsStrategy = new OutputStrategyConfig();

        /// <summary>Every destination of the returns port in order (<see cref="returnsDestinations"/>, each once).</summary>
        public List<SElement> ReturnsDestinations()
        {
            var all = new List<SElement>();
            if (returnsDestinations != null)
                foreach (var d in returnsDestinations) if (d != null && !all.Contains(d)) all.Add(d);
            return all;
        }

        [Header("Pick list — data table (1st priority)")]
        [Tooltip("A data table of the model with one row per (container key, SKU, quantity), its columns named below. " +
                 "Indexed once when each run starts; a study varies it as data:<table>.")]
        public UnityDataTable pickTable;

        [Tooltip("Column with the SKU.")]
        public string skuColumn = "sku";
        [Tooltip("Column with the quantity.")]
        public string qtyColumn = "qty";
        [Tooltip("Empty = the whole table is one shared list. Otherwise rows are " +
                 "matched per container on this column.")]
        public string keyColumn = "";
        [Tooltip("Container label holding the key value (falls back to the container's type name).")]
        public string containerKeyLabel = "order_id";

        [Header("Pick list — container labels (2nd priority)")]
        [Tooltip("Read the pick list from the container's labels pick_<SKU> = quantity.")]
        public bool useContainerLabels = true;
        [Tooltip("Labels named '<prefix><SKU>' = qty define the container's own pick list.")]
        public string labelPrefix = "pick_";

        [Header("Pick list — static fallback")]
        [Tooltip("The pick list used when an order container carries none on its labels and no pick table is given: one row per SKU and quantity, the same for every order.")]
        public List<PickRow> staticPickList = new List<PickRow>();


        [Header("View (local frame)")]
        [Tooltip("Where the container being picked stands (bound to the station model's Place_Occupant_Stand_0). Empty = on the " +
                 "station's top.")]
        public Transform itemPosition;
        [Tooltip("Inside size (x, z in m) of a stock bin (the model's StockSocket_0, _1…: one SKU each, in the order the " +
                 "SKUs first arrive): its items are packed in it, side by side, then rows, then layers.")]
        public Vector2 binSize = new Vector2(0.36f, 0.46f);
        [Tooltip("The picked items travel one after another from their bins into the container during the pick time (off = " +
                 "they jump in when the pick starts).")]
        public bool animatePicking = true;
        [Tooltip("Switch the model's per-cell lights (a put wall, a goods-to-person station): hidden when the run starts, the " +
                 "put light of the cell a line is being picked into shown while the line runs, and the complete light of a cell " +
                 "shown while its complete order waits there. Off = the model as authored.")]
        public bool cellLights = false;
        [Tooltip("Cell lights: the name of cell k's put light in the model, {k} the cell number.")]
        public string putLightNodes = DefaultPutLightNodes;
        [Tooltip("Cell lights: the name of cell k's complete light in the model, {k} the cell number (a model without them " +
                 "shows only the put lights).")]
        public string completeLightNodes = DefaultCompleteLightNodes;
        [Tooltip("Several open orders: how the open order containers not being picked into are drawn. Row (default): on their " +
                 "cell's StockSocket_k, the cells past the model's sockets in a row above the station. Sockets Only: on their " +
                 "cell's socket — the model's StockSocket_k or a child of this element so named — the others hidden. Hidden: none drawn (a single-line bench whose waiting orders are only " +
                 "records). The container in the job slot is always drawn. View only.")]
        public OpenOrderView openOrderView = OpenOrderView.Row;

        /// <summary>How the open order containers not in the job slot are drawn (<see cref="openOrderView"/>).</summary>
        public enum OpenOrderView { Row, SocketsOnly, Hidden }

        /// <summary>The library models' per-cell light nodes (PutWall, G2PStation).</summary>
        public const string DefaultPutLightNodes = "PutLight_{k}", DefaultCompleteLightNodes = "CompleteLight_{k}";

        /// <summary>The bins' sockets in the model, in order (StockSocket_0, _1…).</summary>
        public const string StockSocketPrefix = "StockSocket_";
        /// <summary>The model's places of the source container picked from and of the next one (source-container mode).</summary>
        public const string SourceSocketName = "SourceSocket", PreSourceSocketName = "PreSource";

        private PickingStation station;

        /// <summary>The engine element of the run (null outside a run).</summary>
        public PickingStation Station => station;

        protected override void OnBound(Element built)
        {
            station = (PickingStation)built;
            bins = Bins();
            sourceSocket = StationModel.Position(this, SourceSocketName);
            preSource = StationModel.Position(this, PreSourceSocketName);
            socketsRead = true;
            piecesLaid.Clear();
            binOf.Clear();
            shownInBin.Clear();
            stockShown = -1;
            station.ProcessEnded += (s, job) => FinishMoves();
            BindCellLights();
        }

        // The item views this station positioned (its stock and the container it picks into): destroyed when the run is
        // cleared, as every element's (they would stay in the scene after Restart / Stop).
        private readonly List<GameObject> itemViews = new List<GameObject>();

        public override void ClearViews()
        {
            moves.Clear();
            pickedFor = null;
            foreach (var go in itemViews) if (go != null) UnityCompat.DestroyObject(go);
            itemViews.Clear();
            var job = Job();
            if (job?.vItem is GameObject jgo && jgo != null) UnityCompat.DestroyObject(jgo);
            if (station != null)
                foreach (var order in station.OpenOrderItems)   // the put wall's order containers
                    if (order?.vItem is GameObject ogo && ogo != null) UnityCompat.DestroyObject(ogo);
            binOf.Clear();
            shownInBin.Clear();
            piecesLaid.Clear();
            sourcesShown.Clear();
            hiddenOrders.Clear();
            hiddenRenderers.Clear();
            RestoreCellLights();
        }

        // ── cell lights (view option) ───────────────────────────────────────

        private readonly List<Renderer[]> putLights = new List<Renderer[]>(), completeLights = new List<Renderer[]>();
        private readonly List<bool> putLit = new List<bool>(), completeLit = new List<bool>();
        private readonly Dictionary<Renderer, bool> authored = new Dictionary<Renderer, bool>();   // each light renderer as the model has it
        private readonly HashSet<int> completeNow = new HashSet<int>();

        /// <summary>The renderers of cell <paramref name="k"/>'s light named by <paramref name="pattern"/> ({k} = the cell),
        /// the node's own and its children's (its levels of detail); null when the model has no such node.</summary>
        public Renderer[] CellLight(string pattern, int k)
        {
            if (string.IsNullOrEmpty(pattern)) return null;
            string name = pattern.Contains("{k}") ? pattern.Replace("{k}", k.ToString(System.Globalization.CultureInfo.InvariantCulture))
                                                  : pattern + k.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var t = StationModel.Position(this, name);
            return t != null ? t.GetComponentsInChildren<Renderer>(true) : null;
        }

        /// <summary>True when cell <paramref name="k"/>'s put light (complete light with <paramref name="complete"/>) is shown
        /// now; false when hidden or absent. Read-only.</summary>
        public bool CellLightShown(int k, bool complete)
        {
            var list = complete ? completeLights : putLights;
            if (k < 0 || k >= list.Count || list[k] == null) return false;
            foreach (var r in list[k]) if (r != null && r.enabled) return true;
            return false;
        }

        // the option on: every cell's lights found once and hidden (the run starts with none lit)
        private void BindCellLights()
        {
            RestoreCellLights();
            if (!cellLights) return;
            int cells = Mathf.Max(station.OpenOrders, bins.Count);
            for (int k = 0; k < cells; k++)
            {
                putLights.Add(CellLight(putLightNodes, k));
                completeLights.Add(CellLight(completeLightNodes, k));
                foreach (var r in putLights[k] ?? new Renderer[0]) if (r != null) authored[r] = r.enabled;
                foreach (var r in completeLights[k] ?? new Renderer[0]) if (r != null) authored[r] = r.enabled;
                putLit.Add(true); completeLit.Add(true);
                SetLit(putLights, putLit, k, false);
                SetLit(completeLights, completeLit, k, false);
            }
        }

        // the run cleared: the model as authored
        private void RestoreCellLights()
        {
            foreach (var kv in authored) if (kv.Key != null) kv.Key.enabled = kv.Value;
            authored.Clear();
            putLights.Clear(); completeLights.Clear(); putLit.Clear(); completeLit.Clear();
        }

        private static void SetLit(List<Renderer[]> lights, List<bool> lit, int k, bool on)
        {
            if (lit[k] == on) return;
            lit[k] = on;
            if (lights[k] == null) return;
            foreach (var r in lights[k]) if (r != null) r.enabled = on;
        }

        // the put target's put light and the complete orders' complete lights (read from the station; nothing moved)
        private void UpdateCellLights()
        {
            if (putLights.Count == 0) return;
            int target = station.PutTargetCell;
            completeNow.Clear();
            foreach (int c in station.CompleteOrderCells) completeNow.Add(c);
            for (int k = 0; k < putLights.Count; k++)
            {
                SetLit(putLights, putLit, k, k == target);
                SetLit(completeLights, completeLit, k, completeNow.Contains(k));
            }
        }

        /// <summary>The bins of the shown model (its <c>StockSocket_k</c>, k = 0, 1… while they exist); empty without one.</summary>
        public List<Transform> Bins()
        {
            var list = new List<Transform>();
            for (int k = 0; ; k++)
            {
                var t = StationModel.Position(this, StockSocketPrefix + k);
                if (t == null) return list;
                list.Add(t);
            }
        }

        /// <summary>Where an open order container stands on the put wall (several open orders): on the bin of its cell
        /// (<see cref="PickingStation.PutWallCell"/>), else — more cells than bins, or no model — in a row above the station's
        /// top.</summary>
        public Vector3 PutWallPlace(int cell)
        {
            if (bins.Count == 0) bins = Bins();   // read when bound; also outside a run
            if (cell >= 0 && cell < bins.Count) return bins[cell].position;
            ItemVisuals.Footprint(this, out _, out Vector3 top);
            return top + transform.up * 0.6f + transform.right * (0.5f * (cell - bins.Count));
        }

        private Transform sourceSocket, preSource;
        private bool socketsRead;

        /// <summary>Where the <paramref name="k"/>-th source container present (in arrival order) stands on a model with a
        /// <c>SourceSocket</c>: 0 on it, 1 on <c>PreSource</c> (on <c>SourceSocket</c> without one), the others stacked above
        /// that. False: the model has no <c>SourceSocket</c> (the sources stand in the bins, as stock).</summary>
        public bool SourcePlace(int k, out Vector3 at)
        {
            if (!socketsRead)   // read when bound; also outside a run
            {
                sourceSocket = StationModel.Position(this, SourceSocketName);
                preSource = StationModel.Position(this, PreSourceSocketName);
                socketsRead = sourceSocket != null || station != null;
            }
            at = default;
            if (sourceSocket == null || k < 0) return false;
            Transform t = k == 0 || preSource == null ? sourceSocket : preSource;
            int above = k - (preSource == null ? 0 : Mathf.Min(k, 1));
            at = t.position + transform.up * (0.5f * above);
            return true;
        }

        /// <summary>Where the container in the job slot stands (several open orders): on its put-wall cell's
        /// <c>StockSocket_k</c> when the model has no work place (<see cref="itemPosition"/>, its <c>Place_Occupant_Stand_0</c>) — it stays
        /// on its cell while it closes — else <see cref="WorkPoint"/>.</summary>
        public Vector3 JobPlace(Item job)
        {
            if (itemPosition == null && station != null && station.OpenOrders > 1)
            {
                if (bins.Count == 0) bins = Bins();
                int cell = station.PutWallCell(job);
                if (cell >= 0 && cell < bins.Count) return bins[cell].position;
            }
            return WorkPoint();
        }

        /// <summary>Where the container being picked stands (the bottom of it): <see cref="itemPosition"/>, else the
        /// station's top.</summary>
        public Vector3 WorkPoint()
        {
            if (itemPosition != null) return itemPosition.position;
            ItemVisuals.Footprint(this, out _, out Vector3 top);
            return top;
        }

        /// <summary>A source container (source-container mode) whose carrier is kept under it at the stock port stays on that
        /// carrier, at the bay node, turning there for the face a line asks (the carrier's view draws it); the station lays out
        /// only the rest of its stock, and the order containers stand on its sockets as always.</summary>
        public static bool SourceOnCarrier(PickingStation station, Element at)
            => station != null && station.SourceContainers && at != null
               && (at == station.GetStockPort() || at == station.GetReturnsPort());   // in and out of the bay on its carrier

        bool IHeldLoadPlace.LeavesOnCarrier(Element at, Item item) => SourceOnCarrier(station, at);

        /// <summary>The direction (heading, degrees) a source container standing at <paramref name="loadPosition"/> presents
        /// its faces to: from there towards the staff position (the model's first staff place, else in front of the
        /// station); the station's front (−Z) when they coincide.</summary>
        public float PresentationYaw(Vector3 loadPosition)
        {
            Vector3 d = StationModel.StaffPosition(this, out _) - loadPosition;
            d.y = 0f;
            return LoadHeading.YawOf(d.sqrMagnitude > 1e-4f ? d : -transform.forward);
        }

        /// <summary>A source container's face turn in its present visit (the engine's face-turn step): it ends with the asked
        /// face (1-based, of the station's <c>faces</c>) towards the operator (<see cref="PresentationYaw"/>); a face that is
        /// not a number is not drawn turning.</summary>
        bool IFacePresentingPlace.FaceTurn(Element at, Item item, Vector3 loadPosition, out float targetYaw, out double start, out double duration)
        {
            targetYaw = 0f; start = duration = 0;
            if (station == null || item == null) return false;
            var turn = station.FaceTurnOf(item);
            if (turn != null)
            {
                // the engine's last face step in this visit (several lines of one presentation: the latest one's face)
                int face = LoadHeading.FaceNumber(turn.To, station.Faces);
                if (face == 0) return false;
                start = turn.Start;
                duration = turn.Duration;
                targetYaw = LoadHeading.HeadingPresenting(face, station.Faces, PresentationYaw(loadPosition));
                return true;
            }
            // no step yet in this visit: the container shows the face its label names — the model counts the face it presents,
            // not its heading, so one that arrives (from a station facing elsewhere, from its cell) showing another face is
            // turned to it as it is presented, over the station's turn time for those steps (a view: the model's time is
            // unchanged)
            double presented = station.PresentedAt(item);
            int labelled = LoadHeading.FaceNumber(item.GetLabelText(station.FaceLabel), station.Faces);
            if (double.IsNaN(presented) || labelled == 0) return false;
            int faces = Mathf.Max(1, station.Faces);
            targetYaw = LoadHeading.HeadingPresenting(labelled, faces, PresentationYaw(loadPosition));
            float own = item.vItem is GameObject go && go != null && ItemHeading.TryGet(go, out float h) ? h : targetYaw;
            int steps = Mathf.RoundToInt(Mathf.Abs(Mathf.DeltaAngle(own, targetYaw)) / (360f / faces));
            start = presented;
            duration = steps > 0 ? station.FaceTurnBaseTime + steps * station.FaceTurnTime : 0;
            return true;
        }

        /// <summary>Source-container mode: the direction its operator stands in (from its bay, the location node, towards the
        /// staff position) and the faces of its containers — the headings a container stands square to — and, per container
        /// presented, the face its drawn heading shows towards the operator against the face the model presents (its face
        /// label). Read-only.</summary>
        public void DescribeView(ViewState view)
        {
            if (station == null || !station.SourceContainers) return;
            Vector3 bay = location != null ? location.transform.position : transform.position;
            int faces = Mathf.Max(1, station.Faces);
            view.Squares.Add((PresentationYaw(bay), faces));
            if (putLights.Count > 0)
            {
                view.Set("putLight", station.PutTargetCell);
                view.Set("completeLights", string.Join(",", station.CompleteOrderCells));
            }
            var clock = UnitySimClock.Instance;
            double now = clock != null && clock.clock != null ? clock.clock.GetSimulationTime() : 0;
            foreach (var it in station.GetStockPort().Stored)
            {
                if (!(it.vItem is GameObject go) || go == null) continue;
                float op = PresentationYaw(go.transform.position);
                float heading = Mathf.Repeat(go.transform.eulerAngles.y, 360f);
                string asked = it.GetLabelText(station.FaceLabel);
                // turning: its turn under way, or a step the engine started that no frame has drawn yet (the label already
                // names the new face) — compared once the view has drawn it
                bool turning = ItemHeading.InTurn(go, now)
                    || (((IFacePresentingPlace)this).FaceTurn(station.GetStockPort(), it, go.transform.position, out _, out double ts, out double td)
                        && (now < ts + td || !ItemHeading.HasTurn(go, ts)));
                var p = new FacePresentation
                {
                    Item = $"{it.Name}#{it.GetId()}", View = go, Faces = faces, Heading = heading, OperatorYaw = op,
                    Towards = LoadHeading.FaceTowards(heading, faces, op), Asked = string.IsNullOrEmpty(asked) ? null : asked,
                    AskedNumber = LoadHeading.FaceNumber(asked, faces), Turning = turning,
                    OffSquare = ItemHeading.OffSquare(heading, faces, op),
                };
                view.Presented.Add(p);
                view.Set("presented " + p.Item, $"face {p.Towards} of {faces} towards the operator" +
                         (p.Asked != null ? $", the model presents face {p.Asked}" : ", the model names no face") +
                         (p.Turning ? " (turning)" : "") + (p.OffSquare > 1f ? ", " + p.OffSquare.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "° off square" : ""));
            }
        }

        // source containers the station draws itself (no carrier kept under them): turned for their faces as on a carrier
        private void TurnSourcesInPlace()
        {
            var stock = station.GetStockPort();
            var clock = UnitySimClock.Instance;
            if (clock == null) return;
            double now = clock.SmoothSimTime;
            foreach (var it in stock.Stored)
            {
                if (!(it.vItem is GameObject go) || go == null || HeldBy(it, stock) || UnityVehicleAnimator.DrawsOnCarrier(it)
                    || VisualStage.Drives(it, this)) continue;
                if (((IFacePresentingPlace)this).FaceTurn(stock, it, go.transform.position, out float target, out double start, out double duration))
                    go.transform.rotation = Quaternion.Euler(0f, ItemHeading.Turning(go, target, start, duration, now), 0f);
            }
        }

        // a stock item its carrier is kept under here (drawn by the carrier)
        private static bool HeldBy(Item item, Element at)
        {
            foreach (var a in UnityVehicleAnimator.Active)
            {
                if (a == null) continue;   // a view destroyed in edit mode (no OnDisable there) stays listed
                var h = a.Holds?.Of(item);
                if (h != null) return h.At == at;
            }
            return false;
        }

        private Item Job()
        {
            var p = station?.ActiveProcess;
            return p != null && p.GetState() != ElementState.IDLE ? p.GetItem() : null;
        }

        // ── VElement: stock items arrive (the containers are placed by LateUpdate) ──

        void IVElement.ReportState(string msg) { }

        object IVElement.GenerateItem(int type) => null;

        void IVElement.LoadItem(Item theItem)
        {
            var go = theItem.vItem as GameObject;
            if (go == null) return;
            if (itemViews.Count > 256) itemViews.RemoveAll(v => v == null);   // views destroyed downstream (sinks)
            if (shownInBin.Count > 256) shownInBin.RemoveWhere(v => v == null);
            itemViews.Add(go);
            stockShown = -1;   // laid out in the next LateUpdate
        }

        void IVElement.UnloadItem(Item theItem) { }

        // ── the layout (view only) ─────────────────────────────────────────

        private List<Transform> bins = new List<Transform>();
        private readonly Dictionary<string, int> binOf = new Dictionary<string, int>();
        private readonly HashSet<GameObject> shownInBin = new HashSet<GameObject>();   // stock items laid out in a bin
        private int stockShown = -1;

        // the visual stage lets an item go: the stock and the put wall laid out again in the next frame step
        void IStagePlaces.PlaceItems(Item item) => stockShown = -1;            // the stock count last laid out (-1 = lay it out again)
        private Item pickedFor;                 // the container whose picked items are on their way / in it

        private sealed class PickMove
        {
            public Transform Part;
            public Vector3 From, ToLocal;
            public Quaternion FromRot, ToLocalRot;
            public int Index, Count;
        }

        private readonly List<PickMove> moves = new List<PickMove>();
        private double moveStart, moveDuration;

        void LateUpdate()
        {
            if (station == null) return;
            var job = Job();
            GameObject jgo = job?.vItem as GameObject;
            if (jgo != null)
            {
                // a visual reaction draws it (the visual stage): the worktop waits
                if (!VisualStage.Drives(job, this))
                {
                    jgo.transform.rotation = transform.rotation * ItemVisuals.AlongFlow;   // lying along the worktop (its marks)
                    jgo.transform.position = JobPlace(job) + transform.up * ItemVisuals.PivotHeight(jgo);
                }
                if (pickedFor != job && job.subItems != null && job.subItems.Count > 0
                    && (station.ActiveProcess.GetState() == ElementState.PROCESSING || station.ActiveProcess.GetState() == ElementState.BLOCKED))
                    StartMoves(job, jgo);
            }
            else if (pickedFor != null) FinishMoves();
            AnimateMoves(jgo);
            if (station.OpenOrders > 1 || hiddenOrders.Count > 0) LayOutPutWall(job);
            var stock = station.GetStockPort();
            if (stock.TotalCount != stockShown || SourcesChanged()) LayOutStock(stock);
            if (station.SourceContainers) TurnSourcesInPlace();
            UpdateCellLights();
        }

        // the picked items, from where they are (their bins) to their places in the container: the places are those the
        // Combiner gives a load (UnityCombiner.LayOnLoad), kept in the container's axes
        private void StartMoves(Item job, GameObject jgo)
        {
            // the pieces picked into the job are the station's from now on: a visual reaction drawing one lets it go
            foreach (var sub in job.subItems) VisualStage.TakeOver(sub);
            FinishMoves();
            pickedFor = job;
            var parts = new List<GameObject>();
            var from = new List<(Vector3, Quaternion)>();
            var sizes = new List<Vector3>();
            foreach (var sub in job.subItems)
            {
                if (!(sub?.vItem is GameObject go) || go == null || go.transform.IsChildOf(jgo.transform)) continue;
                parts.Add(go);
                // an item picked in the instant it arrived was never shown in its bin: it starts from there, not from
                // where the element before left it
                if (!shownInBin.Contains(go) && bins.Count > 0)
                {
                    string sku = SkuStockPort.KeyOf(sub);
                    if (!binOf.TryGetValue(sku, out int b)) binOf[sku] = b = binOf.Count % bins.Count;
                    from.Add((bins[b].position + transform.up * ItemVisuals.PivotHeight(go), transform.rotation));
                }
                else from.Add((go.transform.position, go.transform.rotation));
                shownInBin.Remove(go);
                Vector3 s = Quaternion.Inverse(go.transform.rotation) * ItemVisuals.SizeOf(go);
                sizes.Add(new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z)));
                go.transform.rotation = jgo.transform.rotation;
            }
            if (parts.Count == 0) return;
            UnityCombiner.LayOnLoad(jgo, parts, sizes, false);
            var p = station.ActiveProcess;
            var clock = UnitySimClock.Instance;
            bool animate = animatePicking && clock != null && p.lastDelay > 0;
            moveStart = p.loadTime;
            moveDuration = p.lastDelay;
            for (int k = 0; k < parts.Count; k++)
            {
                Transform t = parts[k].transform;
                var mv = new PickMove
                {
                    Part = t, From = from[k].Item1, FromRot = from[k].Item2,
                    ToLocal = jgo.transform.InverseTransformPoint(t.position),
                    ToLocalRot = Quaternion.Inverse(jgo.transform.rotation) * t.rotation, Index = k, Count = parts.Count,
                };
                if (animate)
                {
                    t.SetPositionAndRotation(mv.From, mv.FromRot);
                    moves.Add(mv);
                }
                else t.SetParent(jgo.transform, true);
            }
        }

        private void AnimateMoves(GameObject jgo)
        {
            if (moves.Count == 0) return;
            if (jgo == null) { FinishMoves(); return; }
            var clock = UnitySimClock.Instance;
            double now = clock != null ? clock.SmoothSimTime : double.MaxValue;
            for (int i = moves.Count - 1; i >= 0; i--)
            {
                var mv = moves[i];
                if (mv.Part == null) { moves.RemoveAt(i); continue; }
                float p = UnityCombiner.MoveProgress(now, moveStart, moveDuration, mv.Index, mv.Count);
                Vector3 to = jgo.transform.TransformPoint(mv.ToLocal);
                Quaternion toRot = jgo.transform.rotation * mv.ToLocalRot;
                mv.Part.SetPositionAndRotation(UnityCombiner.MovePose(mv.From, to, p), Quaternion.Slerp(mv.FromRot, toRot, p));
                if (p >= 1f)
                {
                    mv.Part.SetParent(jgo.transform, true);
                    moves.RemoveAt(i);
                }
            }
        }

        // the pick ended (or the container left): every picked item in its place in the container, carried by it
        private void FinishMoves()
        {
            var job = pickedFor;
            pickedFor = null;
            if (moves.Count == 0) return;
            var jgo = job?.vItem as GameObject;
            foreach (var mv in moves)
            {
                if (mv.Part == null || jgo == null) continue;
                mv.Part.SetPositionAndRotation(jgo.transform.TransformPoint(mv.ToLocal), jgo.transform.rotation * mv.ToLocalRot);
                mv.Part.SetParent(jgo.transform, true);
            }
            moves.Clear();
            if (job != null && Job() == job) pickedFor = job;   // still here (blocked): not picked again
        }

        // several open orders: each open order container on its put-wall cell (the one in the job slot is on the worktop), the
        // complete ones whose cell is held downstream too
        private void LayOutPutWall(Item job)
        {
            hideNow.Clear();
            foreach (var order in station.OpenOrderItems)
            {
                if (order == job || !(order.vItem is GameObject go) || go == null || VisualStage.Drives(order, this)
                    || UnityVehicleAnimator.DrawsOnCarrier(order)) continue;   // a carrier collecting it (held downstream) draws it
                int cell = station.PutWallCell(order);
                if (openOrderView == OpenOrderView.Hidden || openOrderView == OpenOrderView.SocketsOnly && (cell < 0 || cell >= bins.Count))
                {
                    hideNow.Add(go);
                    LayPieces(order, go);   // its pieces in it, hidden with it
                    int pieces = order.subItems?.Count ?? 0;
                    if (!hiddenOrders.TryGetValue(go, out int had) || had != pieces) SetShown(go, false, pieces);
                    continue;
                }
                go.transform.rotation = transform.rotation * ItemVisuals.AlongFlow;
                go.transform.position = PutWallPlace(cell) + transform.up * ItemVisuals.PivotHeight(go);
                LayPieces(order, go);
            }
            ShowReleased();
        }

        // the open order containers it hides (openOrderView), and those hidden in this frame's lay-out
        // (each with the pieces it held when hidden: pieces laid in it since are hidden too)
        private readonly Dictionary<GameObject, int> hiddenOrders = new Dictionary<GameObject, int>();
        private readonly HashSet<GameObject> hideNow = new HashSet<GameObject>();
        private readonly List<GameObject> released = new List<GameObject>();

        /// <summary>True when this station hides <paramref name="order"/>'s view now (<see cref="openOrderView"/>).</summary>
        public bool Hides(GameObject order) => order != null && hiddenOrders.ContainsKey(order);

        // each renderer it turned off, with the state it had (restored as it was: a part the model keeps off stays off)
        private readonly Dictionary<Renderer, bool> hiddenRenderers = new Dictionary<Renderer, bool>();

        private void SetShown(GameObject go, bool shown, int pieces = 0)
        {
            if (shown) hiddenOrders.Remove(go); else hiddenOrders[go] = pieces;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (!shown)
                {
                    if (!hiddenRenderers.ContainsKey(r)) hiddenRenderers[r] = r.enabled;
                    r.enabled = false;
                }
                else if (hiddenRenderers.TryGetValue(r, out bool was))
                {
                    r.enabled = was;
                    hiddenRenderers.Remove(r);
                }
            }
        }

        // a container hidden before and not now (in the job slot, gone on, carried): drawn again
        private void ShowReleased()
        {
            released.Clear();
            foreach (var go in hiddenOrders.Keys) if (!hideNow.Contains(go)) released.Add(go);
            foreach (var go in released) { if (go != null) SetShown(go, true); else hiddenOrders.Remove(go); }
        }

        // pieces with a view an open order took (a source's sub-items): laid in its container, carried by it
        private readonly Dictionary<Item, int> piecesLaid = new Dictionary<Item, int>();

        private void LayPieces(Item order, GameObject ogo)
        {
            int n = order.subItems?.Count ?? 0;
            if (piecesLaid.TryGetValue(order, out int laid) && laid == n) return;
            if (piecesLaid.Count > 256) piecesLaid.Clear();   // orders gone (counted again on their next change)
            piecesLaid[order] = n;
            var parts = new List<GameObject>();
            var sizes = new List<Vector3>();
            bool loose = false;
            if (order.subItems != null)
                foreach (var sub in order.subItems)
                {
                    if (!(sub?.vItem is GameObject go) || go == null) continue;
                    if (!go.transform.IsChildOf(ogo.transform)) loose = true;
                    go.transform.rotation = ogo.transform.rotation;
                    Vector3 sz = Quaternion.Inverse(go.transform.rotation) * ItemVisuals.SizeOf(go);
                    sizes.Add(new Vector3(Mathf.Abs(sz.x), Mathf.Abs(sz.y), Mathf.Abs(sz.z)));
                    parts.Add(go);
                }
            if (loose) UnityCombiner.LayOnLoad(ogo, parts, sizes, true);
        }

        // the stock in the bins, one SKU per bin; without bins (no model) stacked above the station
        private void LayOutStock(SkuStockPort stock)
        {
            stockShown = stock.TotalCount;
            if (station.SourceContainers && SourcePlace(0, out _)) { LayOutSources(stock); return; }
            var perBin = new Dictionary<int, List<GameObject>>();
            int n = 0;
            bool sourcesOnCarriers = SourceOnCarrier(station, stock);
            foreach (var it in stock.Stored)
            {
                if (!(it.vItem is GameObject go) || go == null) continue;
                if ((sourcesOnCarriers && HeldBy(it, stock)) || UnityVehicleAnimator.DrawsOnCarrier(it)) continue;   // on its carrier
                if (VisualStage.Drives(it, this)) { stockShown = -1; continue; }   // a visual reaction draws it (the visual stage): laid out again once let go
                if (bins.Count == 0)
                {
                    go.transform.position = transform.position + Vector3.up * (0.5f + 0.25f * n++);
                    continue;
                }
                string sku = SkuStockPort.KeyOf(it);
                if (!binOf.TryGetValue(sku, out int b)) binOf[sku] = b = binOf.Count % bins.Count;
                if (!perBin.TryGetValue(b, out var list)) perBin[b] = list = new List<GameObject>();
                list.Add(go);
            }
            var area = new Vector3(binSize.x, 0f, binSize.y);
            foreach (var kv in perBin)
            {
                Transform bin = bins[kv.Key];
                var sizes = new List<Vector3>(kv.Value.Count);
                foreach (var go in kv.Value)
                {
                    go.transform.rotation = ItemHeading.InPlace(go, transform.rotation);   // a container keeps its own heading
                    Vector3 s = Quaternion.Inverse(transform.rotation) * ItemVisuals.SizeOf(go);
                    sizes.Add(new Vector3(Mathf.Abs(s.x), Mathf.Abs(s.y), Mathf.Abs(s.z)));
                }
                var at = UnityCombiner.PackOnTop(area, sizes);
                for (int k = 0; k < kv.Value.Count; k++)
                {
                    GameObject go = kv.Value[k];
                    go.transform.position = bin.position + transform.right * at[k].x + transform.forward * at[k].z
                                            + transform.up * (at[k].y + ItemVisuals.PivotHeight(go));
                    shownInBin.Add(go);
                }
            }
        }

        private readonly List<Item> sourcesShown = new List<Item>();   // the sources last laid out on SourceSocket / PreSource

        // a source left and the next arrived in one frame: the count is the same, the places are not
        private bool SourcesChanged()
        {
            if (sourceSocket == null || !station.SourceContainers) return false;
            var sources = station.PresentedSources;
            if (sources.Count != sourcesShown.Count) return true;
            for (int k = 0; k < sources.Count; k++) if (sources[k] != sourcesShown[k]) return true;
            return false;
        }

        // a model with a SourceSocket: the source picked from on it, the next ones on PreSource, in arrival order
        private void LayOutSources(SkuStockPort stock)
        {
            sourcesShown.Clear();
            sourcesShown.AddRange(station.PresentedSources);
            bool sourcesOnCarriers = SourceOnCarrier(station, stock);
            var sources = station.PresentedSources;
            for (int k = 0; k < sources.Count; k++)
            {
                Item it = sources[k];
                if (!(it.vItem is GameObject go) || go == null) continue;
                if ((sourcesOnCarriers && HeldBy(it, stock)) || UnityVehicleAnimator.DrawsOnCarrier(it)) continue;   // on its carrier
                if (VisualStage.Drives(it, this)) { stockShown = -1; continue; }   // a visual reaction draws it
                SourcePlace(k, out Vector3 at);
                go.transform.rotation = ItemHeading.InPlace(go, transform.rotation);   // a container keeps its own heading
                go.transform.position = at + transform.up * ItemVisuals.PivotHeight(go);
            }
        }
    }
}
