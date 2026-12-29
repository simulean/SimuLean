using System.Collections.Generic;
using SimuLean.Serialization;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Optional animator of a <see cref="UnityStacker"/> (e.g. <see cref="GantryStackerView"/>): an item the
    /// animator is still moving (<see cref="IsAnimating"/>) is not snapped by the stacker when the element places it;
    /// the animator puts it on its slot (<see cref="UnityStacker.SlotWorldPosition"/>) when its animation ends.
    /// </summary>
    public interface IStackerAnimator
    {
        /// <summary>True while <paramref name="item"/> has a pending or running animation.</summary>
        bool IsAnimating(Item item);

        /// <summary>Finish at once every pending animation that targets <paramref name="position"/>
        /// (called when that stack completes, before it is grouped and sent on).</summary>
        void Flush(int position);
    }

    /// <summary>
    /// Unity wrapper of <see cref="Stacker"/>: receives items of any type at a pick point and builds stacks at N
    /// positions; a finished stack leaves as one compound item whose GameObject is a new parent of the stacked
    /// items' GameObjects, so downstream elements move the whole stack. Standard <see cref="SElement"/> lifecycle
    /// (Start registers, the element is built in <see cref="InitializeSim"/>, wired by <see cref="SElement.ConnectSim"/>,
    /// started in <see cref="StartSim"/>); extracted for headless runs by <c>StackerHandler</c>.
    ///
    /// <para><b>Layout</b> (local frame of this transform): stack positions at the <see cref="positionAnchors"/> (if
    /// given) or at <see cref="firstPosition"/> + i × <see cref="positionStep"/>; the stack base is
    /// <see cref="stackBaseHeight"/> above each position (table / pallet top), or an anchor's load socket (a roll cage's
    /// deck); the pick point is <see cref="pickPoint"/> or <see cref="pickOffset"/>. Items are only positioned, never
    /// scaled; each is drawn as high as its view (else its height label, else <see cref="itemThickness"/>), its bottom on
    /// the one below.</para>
    ///
    /// <para><b>Visuals.</b> Without an animator the items snap to their slot when placed (the right thing in fast
    /// mode and at high speed). Add a <see cref="GantryStackerView"/> to animate a gantry (pick → travel → place)
    /// in detailed mode (<see cref="SimVisualDetail"/>). Visual only: neither changes the simulation.</para>
    /// </summary>
    [AddComponentMenu("SimuLean/Stacker")]
    [SimuLean.Unity.SimuLeanElement(SimuLean.Unity.SimuLeanModules.Assembly, "Stacker", Model = "BufferPosition/BufferPosition.fbx", Description = "Builds stacks at N positions, released as compound items", Order = 12, Icon = "BufferPosition/BufferPosition.fbx")]
    public class UnityStacker : SElement, IVElement, IProcessResourceUser, ISetupUser, IStagePlaces
    {
        [Tooltip("Setup (a gripper / pattern change) before an item's cycle: when, how long, by whom (Setup section).")]
        public StationSetupConfig setup = new StationSetupConfig();
        public StationSetupConfig Setup => setup;

        private Stacker theStacker;

        [Header("Stacks")]
        [Tooltip("Number of stacking positions.")]
        [Min(1)] public int positionCount = 2;

        [Tooltip("Items per stack (default of every position).")]
        [Min(1)] public int capacity = 10;

        [Tooltip("Optional per-position capacities (index = position; ≤ 0 or missing = the default capacity).")]
        public List<int> positionCapacities = new List<int>();

        [Tooltip("Height limit of a stack (0 = none). Uses the item height label below.")]
        [Min(0f)] public float maxHeight = 0f;

        [Tooltip("Numeric item label holding the item height (empty = always use the default height).")]
        public string heightLabel = "height";

        [Tooltip("Height of items without a height label (0 = they do not count towards the height limit).")]
        [Min(0f)] public float defaultItemHeight = 0f;

        [Tooltip("An empty position always takes one item, even a higher one (avoids deadlocks).")]
        public bool acceptOversizeOnEmpty = true;

        [Header("Position choice")]
        [Tooltip("Which position gets each item: first not full, round robin, a label's index or a key label.")]
        public StackSelectionRule selectionRule = StackSelectionRule.FirstNotFull;

        [Tooltip("ByLabelIndex: numeric label with the 0-based target position.")]
        public string positionLabel = Stacker.LabelPosition;

        [Tooltip("ByKey: label whose value is the stack key (empty = the item type).")]
        public string keyLabel = "";

        [Tooltip("Close the open stack in the way when the waiting item cannot be placed anywhere (no deadlock).")]
        public bool releasePartialWhenBlocked = true;

        [Header("Pick-and-place cycle")]
        [Tooltip("Model a pick-and-place time per item (off = instantaneous placement).")]
        public bool useCycleTime = false;
        [Tooltip("Time of one pick-and-place cycle (expressions read the item and the stacker).")]
        public RandomProcessConfig cycleTime = new RandomProcessConfig();

        [Header("Released stacks")]
        [Tooltip("Item type name of the released stacks.")]
        public string stackType = "Stack";
        [Tooltip("Copy the labels of each stack's first item to the stack item.")]
        public bool copyLabelsFromFirst = true;


        [Header("Layout (local frame)")]
        [Tooltip("Optional explicit stack positions (one Transform per position; empty = generated row).")]
        public List<Transform> positionAnchors = new List<Transform>();
        // the element frame: the items come in on −X (the pick point) and the row runs along X
        [Tooltip("Generated row: first position (local).")]
        public Vector3 firstPosition = new Vector3(3.5f, 0f, 0f);
        [Tooltip("Generated row: offset between positions (local).")]
        public Vector3 positionStep = new Vector3(-2.5f, 0f, 0f);
        [Tooltip("Height of the stack base above each position (table / pallet top). Not used for a position whose anchor " +
                 "has a LoadSocket (or is one): the stack stands on that socket.")]
        public float stackBaseHeight = 0.55f;
        [Tooltip("Pick point Transform (empty = pickOffset). Its position is where the item rests before being picked.")]
        public Transform pickPoint;
        [Tooltip("Pick point (local) when no Transform is given: where the incoming item rests (its base).")]
        public Vector3 pickOffset = new Vector3(-4.5f, 0.9f, 0f);

        [Header("Crane (optional)")]
        [Tooltip("Pick point as a location: with a team on axes in Resources ▸ Process, the crane does every cycle " +
                 "(travel to the pick point, load, travel to the position, unload). Empty = cycle by time.")]
        public UnityTransportNode pickNode;
        [Tooltip("One location per stack position (crane mode).")]
        public List<UnityTransportNode> positionNodes = new List<UnityTransportNode>();
        [Tooltip("Visual height of items with no height label.")]
        [Min(0.001f)] public float itemThickness = 0.05f;
        [Tooltip("Items with no mesh to measure: their pivot at the centre (true) or at the bottom (false). An item's view " +
                 "with meshes stands on its measured bottom.")]
        public bool itemPivotAtCentre = true;

        [Header("Stack view")]
        [Tooltip("How a stack's items are drawn: Column (default) one on another; Layers: layers of items side by side " +
                 "(parcels in a roll cage, cartons on a pallet), each layer on the one below. View only.")]
        public StackLayout stackLayout = StackLayout.Column;
        [Tooltip("Layers: the floor one layer fills (m), across (x) and along (z) the stacked items and the Stack Carrier as " +
                 "they stand (their own x and z: a roll cage's inner floor). 0 = the Stack Carrier's footprint less 0.04 m a " +
                 "side, else the Layer Columns x Layer Rows items side by side.")]
        public Vector2 layerSize = Vector2.zero;
        [Tooltip("Layers: items per layer across (x); 0 = as many as the first item's footprint fits in the Layer Size.")]
        [Min(0)] public int layerColumns = 0;
        [Tooltip("Layers: items per layer along (z); 0 = as many as the first item's footprint fits in the Layer Size.")]
        [Min(0)] public int layerRows = 0;
        [Tooltip("What a released stack stands on (a roll cage, a pallet): a prefab or library model put under the stack's " +
                 "view with its LoadSocket at the stack base (else its bottom on the position's floor); it travels with the " +
                 "stack. Empty (default) = none. View only.")]
        public GameObject stackCarrier;

        /// <summary>How a stack's items are drawn (<see cref="stackLayout"/>).</summary>
        public enum StackLayout { Column, Layers }

        /// <summary>The wrapped engine element (null before <see cref="InitializeSim"/>).</summary>
        public Stacker Stacker => theStacker;

        /// <summary>Optional animator (set by the view while it animates).</summary>
        public IStackerAnimator Animator { get; set; }

        public int Content => theStacker != null ? theStacker.GetQueueLength() : 0;

        private int stackGoCount;

        /// <summary>Writes its settings into the element's (the extractor's).</summary>
        public void Fill(StackerSettings s)
        {
            s.PositionCount = Mathf.Max(1, positionCount);
            s.Capacity = Mathf.Max(1, capacity);
            s.PositionCapacities = positionCapacities != null && positionCapacities.Count > 0 ? positionCapacities.ToArray() : null;
            s.MaxHeight = maxHeight.AsTyped();
            s.HeightLabel = heightLabel ?? "";
            s.DefaultItemHeight = defaultItemHeight.AsTyped();
            s.AcceptOversizeOnEmpty = acceptOversizeOnEmpty;
            s.SelectionRule = selectionRule;
            s.PositionLabel = positionLabel ?? "";
            s.KeyLabel = keyLabel ?? "";
            s.ReleasePartialWhenBlocked = releasePartialWhenBlocked;
            s.CycleTime = useCycleTime && cycleTime != null ? cycleTime.ToSettings() : null;
            s.StackType = stackType ?? "Stack";
            s.CopyLabelsFromFirst = copyLabelsFromFirst;
            string pick = pickNode != null ? pickNode.NodeId : null;
            s.PickNode = string.IsNullOrEmpty(pick) ? null : pick;
            s.PositionNodes = s.PickNode == null ? null
                : positionNodes != null ? positionNodes.ConvertAll(n => n != null ? n.NodeId : "") : new List<string>();
        }

        protected override void OnBound(Element built)
        {
            theStacker = (Stacker)built;
            footOf.Clear();
            drawnSize.Clear();
            carrierFloorOf = null;
            theStacker.ItemPlaced += OnItemPlaced;
            theStacker.StackCompleted += OnStackCompleted;
        }

        public override void ClearViews()
        {
            drawnSize.Clear();
            if (theStacker != null)
            {
                DestroyVisual(theStacker.PickItem);
                DestroyVisual(theStacker.CarriedItem);
                foreach (var p in theStacker.Positions)
                {
                    if (p.Compound != null) DestroyVisual(p.Compound);
                    foreach (Item it in p.Items) DestroyVisual(it);
                }
            }
        }

        private static void DestroyVisual(Item it)
        {
            if (it?.vItem is GameObject go && go != null) UnityCompat.DestroyObject(go);
        }

        // ── layout ───────────────────────────────────────────────────────────

        /// <summary>Local position of stack position <paramref name="index"/> (floor level).</summary>
        public Vector3 PositionLocal(int index)
        {
            if (positionAnchors != null && index < positionAnchors.Count && positionAnchors[index] != null)
                return transform.InverseTransformPoint(positionAnchors[index].position);
            return firstPosition + positionStep * index;
        }

        /// <summary>World rotation of the items on stack position <paramref name="index"/>.</summary>
        public Quaternion PositionRotation(int index)
        {
            if (positionAnchors != null && index < positionAnchors.Count && positionAnchors[index] != null)
                return positionAnchors[index].rotation;
            return transform.rotation * ItemVisuals.AlongFlow;
        }

        /// <summary>World position of the base (bottom centre) of the stack on position <paramref name="index"/>.</summary>
        /// <summary>Creates the crane locations (editor helper): a node at the pick point and one per stack position,
        /// as children of this stacker.</summary>
        public void CreateCraneNodes()
        {
            UnityTransportNode Node(string id, Vector3 at)
            {
                var go = new GameObject(id);
#if UNITY_EDITOR
                UnityEditor.Undo.RegisterCreatedObjectUndo(go, "Create crane nodes");
#endif
                go.transform.SetParent(transform, worldPositionStays: true);
                go.transform.position = at;
                var n = go.AddComponent<UnityTransportNode>();
                n.nodeId = id;
                return n;
            }
            pickNode = Node(name + "_Pick", PickBaseWorld);
            positionNodes = new List<UnityTransportNode>();
            for (int i = 0; i < Mathf.Max(1, positionCount); i++) positionNodes.Add(Node(name + "_Pos" + i, StackBaseWorld(i)));
        }

        /// <summary>World position of the base (bottom centre) of the stack on position <paramref name="index"/>: the load
        /// socket of its anchor when it has one (<see cref="AnchorSocket"/>: the deck a carrier's loads rest on), else
        /// <see cref="stackBaseHeight"/> above the position.</summary>
        public Vector3 StackBaseWorld(int index)
        {
            var socket = AnchorSocket(index);
            return socket != null ? socket.position : transform.TransformPoint(PositionLocal(index) + Vector3.up * stackBaseHeight);
        }

        /// <summary>The load socket of position <paramref name="index"/>'s anchor — the anchor itself when it is a
        /// <c>LoadSocket</c>, else the first under it (a roll cage or pallet model) — or null. Its deck is the stack's base:
        /// <see cref="stackBaseHeight"/> above it would stand the stack that much above the deck (an anchor on a roll
        /// cage's socket drew its parcels floating at mid-height).</summary>
        public Transform AnchorSocket(int index)
        {
            var anchor = positionAnchors != null && index >= 0 && index < positionAnchors.Count ? positionAnchors[index] : null;
            if (anchor == null) return null;
            return anchor.name == LoadSocketName ? anchor : ItemVisuals.LoadSocket(anchor.gameObject);
        }

        private const string LoadSocketName = "LoadSocket";

        /// <summary>World position of the resting base of the item at the pick point.</summary>
        public Vector3 PickBaseWorld => pickPoint != null ? pickPoint.position : transform.TransformPoint(pickOffset);

        public Quaternion PickRotation => pickPoint != null ? pickPoint.rotation : transform.rotation * ItemVisuals.AlongFlow;

        /// <summary>Visual height of an item: its view's height as drawn (its meshes in its own frame, its scale included — a
        /// look that scales it, a parcel drawn smaller than its size label), else its height label, else
        /// <see cref="itemThickness"/>. The model's height (capacity, the height limit) is the label's; only the drawing
        /// follows the view, so the stack's layers rest on each other.</summary>
        public float VisualHeight(Item item)
        {
            if (Measured(item, out float drawn, out _)) return drawn;
            double h = theStacker != null ? theStacker.HeightOf(item) : 0;
            return h > 0 ? (float)h : itemThickness;
        }

        // an item view's height and its pivot above its bottom, measured once per view (again when rescaled or when its
        // children change); false when it has no mesh to measure
        private bool Measured(Item item, out float height, out float pivot)
        {
            height = pivot = 0f;
            if (!(item?.vItem is GameObject go) || go == null) return false;
            Vector3 scale = go.transform.lossyScale;
            int children = go.transform.childCount;
            if (!drawnSize.TryGetValue(go, out var m) || m.scale != scale || m.children != children)
            {
                Bounds b = ModularKit.LocalBounds(go);
                float sy = Mathf.Abs(scale.y);
                m = (scale, children, b.size.y * sy, -b.min.y * sy);
                drawnSize[go] = m;
            }
            if (!(m.height > 1e-5f)) return false;
            height = m.height;
            pivot = m.pivot;
            return true;
        }

        private readonly Dictionary<GameObject, (Vector3 scale, int children, float height, float pivot)> drawnSize =
            new Dictionary<GameObject, (Vector3, int, float, float)>();

        /// <summary>Visual height of the items below <paramref name="level"/> on position <paramref name="index"/> (Layers:
        /// of the layers below its layer, each as high as its highest item).</summary>
        public float VisualHeightBelow(int index, int level)
        {
            if (theStacker == null) return 0f;
            var p = theStacker.Positions[index];
            float h = 0f;
            if (LayerGrid(index, out int cols, out int rows, out _))
            {
                int perLayer = cols * rows, below = level / perLayer * perLayer;
                for (int start = 0; start < below && start < p.Count; start += perLayer)
                {
                    float layer = 0f;
                    for (int i = start; i < start + perLayer && i < p.Count; i++) layer = Mathf.Max(layer, VisualHeight(p.Items[i]));
                    h += layer;
                }
                return h;
            }
            for (int i = 0; i < level && i < p.Count; i++) h += VisualHeight(p.Items[i]);
            return h;
        }

        /// <summary>Layers (<see cref="stackLayout"/>): the items per layer of position <paramref name="index"/>, across
        /// (<paramref name="cols"/>) and along (<paramref name="rows"/>), and their pitch in the items' frame (m). From
        /// <see cref="layerColumns"/> / <see cref="layerRows"/>, else as many as the first item's footprint fits in the
        /// <see cref="layerSize"/> (else the <see cref="stackCarrier"/>'s floor). False for a column.</summary>
        public bool LayerGrid(int index, out int cols, out int rows, out Vector2 pitch)
        {
            cols = rows = 1;
            pitch = Vector2.zero;
            if (stackLayout != StackLayout.Layers) return false;
            var items = theStacker != null && index >= 0 && index < theStacker.Positions.Count ? theStacker.Positions[index].Items : null;
            var first = items != null && items.Count > 0 ? items[0]?.vItem as GameObject : null;
            // measured once per first item of a position (the gantry view asks every frame)
            if (!footOf.TryGetValue(index, out var known) || known.first != first)
                footOf[index] = known = (first, Footprint(first));
            Vector2 foot = known.foot;
            if (carrierFloorOf != stackCarrier) { carrierFloorOf = stackCarrier; carrierFloor = CarrierFloor(); }
            Vector2 area = layerSize.x > 0f && layerSize.y > 0f ? layerSize : carrierFloor;
            cols = layerColumns > 0 ? layerColumns : area.x > 0f && foot.x > 0f ? Mathf.Max(1, Mathf.FloorToInt(area.x / foot.x + 1e-4f)) : 1;
            rows = layerRows > 0 ? layerRows : area.y > 0f && foot.y > 0f ? Mathf.Max(1, Mathf.FloorToInt(area.y / foot.y + 1e-4f)) : 1;
            pitch = new Vector2(area.x > 0f ? area.x / cols : foot.x, area.y > 0f ? area.y / rows : foot.y);
            return true;
        }

        /// <summary>Where the item at <paramref name="level"/> of a layered stack sits on its layer, from the stack's centre in
        /// the items' frame (x across, y along); zero for a column.</summary>
        public Vector2 LayerOffset(int index, int level)
        {
            if (!LayerGrid(index, out int cols, out int rows, out Vector2 pitch)) return Vector2.zero;
            int cell = level % (cols * rows);
            return new Vector2((cell % cols + 0.5f - cols * 0.5f) * pitch.x, (cell / cols + 0.5f - rows * 0.5f) * pitch.y);
        }

        private readonly Dictionary<int, (GameObject first, Vector2 foot)> footOf = new Dictionary<int, (GameObject, Vector2)>();
        private GameObject carrierFloorOf;
        private Vector2 carrierFloor;

        // the footprint of a view in its own frame (x, z; m)
        private static Vector2 Footprint(GameObject go)
        {
            if (go == null) return Vector2.zero;
            Vector3 s = Vector3.Scale(ModularKit.LocalBounds(go).size, go.transform.lossyScale);
            return new Vector2(Mathf.Abs(s.x), Mathf.Abs(s.z));
        }

        /// <summary>The Stack Carrier's floor a layer fills when no Layer Size is given: its footprint less
        /// <see cref="CarrierWall"/> a side; zero without a carrier.</summary>
        public Vector2 CarrierFloor()
        {
            if (stackCarrier == null) return Vector2.zero;
            Vector2 f = Footprint(stackCarrier);
            return new Vector2(Mathf.Max(0f, f.x - 2f * CarrierWall), Mathf.Max(0f, f.y - 2f * CarrierWall));
        }

        /// <summary>The wall of a Stack Carrier taken off its footprint for its floor (m).</summary>
        public const float CarrierWall = 0.04f;

        /// <summary>Pivot offset of an item above its base: measured on its view (where its pivot is above its bottom — a
        /// library item stands on its pivot), else by <see cref="itemPivotAtCentre"/>.</summary>
        public float PivotOffset(Item item)
        {
            if (Measured(item, out _, out float pivot)) return pivot;
            return itemPivotAtCentre ? VisualHeight(item) * 0.5f : 0f;
        }

        /// <summary>World position of the pivot of <paramref name="item"/> at <paramref name="level"/> on position <paramref name="index"/>.</summary>
        public Vector3 SlotWorldPosition(int index, int level, Item item)
        {
            Vector3 up = transform.up;
            Vector3 at = StackBaseWorld(index) + up * (VisualHeightBelow(index, level) + PivotOffset(item));
            Vector2 cell = LayerOffset(index, level);
            if (cell != Vector2.zero)
            {
                Quaternion frame = PositionRotation(index);
                at += frame * Vector3.right * cell.x + frame * Vector3.forward * cell.y;
            }
            return at;
        }

        /// <summary>Puts the item's GameObject on its stack slot (no-op if it is not on a stack).</summary>
        public void SnapToSlot(Item item)
        {
            if (theStacker == null || !(item?.vItem is GameObject go) || go == null) return;
            int pos = theStacker.PositionOf(item);
            if (pos < 0) return;
            if (VisualStage.Drives(item, this)) return;   // a visual reaction draws it (the visual stage): its slot waits
            int level = theStacker.Positions[pos].LevelOf(item);
            go.transform.SetPositionAndRotation(SlotWorldPosition(pos, level, item), PositionRotation(pos));
        }

        // ── engine events (visual only) ──────────────────────────────────────

        private void OnItemPlaced(Stacker s, Item item, StackPosition pos, int level)
        {
            if (Animator == null || !Animator.IsAnimating(item)) SnapToSlot(item);
        }

        private void OnStackCompleted(Stacker s, StackPosition pos)
        {
            Animator?.Flush(pos.Index);
            var go = new GameObject($"{stackType} {++stackGoCount}");
            go.transform.SetPositionAndRotation(StackBaseWorld(pos.Index), PositionRotation(pos.Index));
            foreach (Item it in pos.Items)
            {
                SnapToSlot(it);
                if (it.vItem is GameObject child && child != null)
                {
                    child.transform.SetParent(go.transform, true);
                    drawnSize.Remove(child);   // it leaves with the stack: not measured here again
                }
            }
            MountCarrier(go, pos.Index);
            pos.Compound.vItem = go;
        }

        /// <summary>The child a released stack's <see cref="stackCarrier"/> is (<see cref="ItemCarrier.CarrierChild"/>: an
        /// element downstream that mounts another carrier or takes it off treats it as the stack's carrier).</summary>
        public const string CarrierChild = ItemCarrier.CarrierChild;

        // the released stack's carrier under it: its LoadSocket at the stack base (the root), else its bottom on the
        // position's floor, centred under the root
        private void MountCarrier(GameObject stack, int index)
        {
            if (stackCarrier == null || stack == null) return;
            var c = Instantiate(stackCarrier, stack.transform.position, stack.transform.rotation);
            c.name = CarrierChild;
            c.SetActive(true);
            foreach (var col in c.GetComponentsInChildren<Collider>()) UnityCompat.DestroyObject(col);
            var socket = ItemVisuals.LoadSocket(c);
            if (socket != null) c.transform.position += stack.transform.position - socket.position;
            else
            {
                Bounds b = ModularKit.LocalBounds(c);
                Vector3 bottomCentre = c.transform.TransformPoint(new Vector3(b.center.x, b.min.y, b.center.z));
                Vector3 floor = transform.TransformPoint(PositionLocal(index));
                Vector3 up = transform.up;
                c.transform.position += stack.transform.position - bottomCentre - up * Vector3.Dot(stack.transform.position - floor, up);
            }
            c.transform.SetParent(stack.transform, true);
        }

        // ── VElement ─────────────────────────────────────────────────────────

        // the visual stage lets an item go: on its stack slot now (or at the pick point when not stacked yet)
        void IStagePlaces.PlaceItems(Item item)
        {
            if (theStacker == null || item == null || VisualStage.Drives(item)) return;
            if (theStacker.PositionOf(item) >= 0) SnapToSlot(item);
            else if (item.vItem is GameObject go && go != null)
                go.transform.SetPositionAndRotation(PickBaseWorld + transform.up * PivotOffset(item), PickRotation);
        }

        void IVElement.ReportState(string msg) { }
        object IVElement.GenerateItem(int type) => null;
        void IVElement.LoadItem(Item item)
        {
            if (item?.vItem is GameObject go && go != null && !VisualStage.Drives(item, this))
                go.transform.SetPositionAndRotation(PickBaseWorld + transform.up * PivotOffset(item), PickRotation);
        }
        void IVElement.UnloadItem(Item item) { }

        // ── authoring gizmos ─────────────────────────────────────────────────

        private void OnDrawGizmos()
        {
            var m = Gizmos.matrix;
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = new Color(1f, 0.75f, 0.1f, 0.9f);
            for (int i = 0; i < Mathf.Max(1, positionCount); i++)
            {
                Vector3 c = PositionLocal(i) + Vector3.up * stackBaseHeight;
                Gizmos.DrawWireCube(c + Vector3.up * 0.01f, new Vector3(1.2f, 0.02f, 1.2f));
            }
            Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.9f);
            Vector3 pk = pickPoint != null ? transform.InverseTransformPoint(pickPoint.position) : pickOffset;
            Gizmos.DrawWireCube(pk + Vector3.up * 0.01f, new Vector3(0.8f, 0.02f, 0.8f));
            Gizmos.matrix = m;
        }
    }
}
