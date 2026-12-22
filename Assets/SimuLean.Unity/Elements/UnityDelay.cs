using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Unity component of a <see cref="Delay"/>: an activity where every item waits its own delay at once (no limit by
    /// default; <see cref="capacity"/> bounds it) — a patient at home, a therapy of three months, a curing time, a transit.
    /// Its items are laid out as a queue's (<see cref="ItemLayout"/>), and can be hidden behind a count with an
    /// <see cref="UnityElementLabel"/>. <see cref="itemView"/> hands the drawing to a derived view instead — a conveyor along
    /// its own model (<see cref="ConveyorDelayView"/>): drawing only, never extracted, results unchanged.
    /// </summary>
    [SimuLeanElement(SimuLeanModules.Processors, "Delay", Model = "BufferPosition/BufferPosition.fbx", Icon = "Assets/SimuLean.Unity/Editor/Icons/Delay.png",
        Description = "Every item waits its own delay, all at once (no limit unless a capacity is set): a stay at home, a therapy, a curing time", Order = 3)]
    public class UnityDelay : SElement, IVElement, IViewState
    {
        private Delay theDelay;

        [Tooltip("The delay of each item, drawn when it enters (an expression reads the item's labels).")]
        public RandomProcessConfig delayStrategy = new RandomProcessConfig();

        [Tooltip("Items held at once, in their delay or waiting to leave (a tank with so many hangers, an oven of so many " +
                 "places); a freed place asks upstream. 0 = no limit.")]
        [Min(0)] public int capacity = 0;

        [Tooltip("Reserve room downstream before an item's delay: the item waits at the start (its delay not begun) until a " +
                 "place at its next element can be promised, so a swap into a station place starts only once the place is " +
                 "free. A routing rule is evaluated then and kept. Behind a general, carrier or walk link (not a list).")]
        public bool reserveExit;
        [Tooltip("Optional: the item label that names the item's own place among this element's Work Nodes (e.g. bay): an " +
                 "item whose label holds a work node's id is set down, worked on and collected at that node by its carriers " +
                 "and operators. Empty = none (the element's location). Needs Work Nodes.")]
        public string slotLabel = "";

        [Tooltip("Optional: the look the items take when they enter (a prefab or a library model) — e.g. an order turned into " +
                 "the part it stands for at a supplier, or an item that had no visual. Empty = the items keep their own. View only.")]
        public GameObject itemLook;

        // ── Visual Configuration (as a queue's) ─────────────────────────────
        [Tooltip("How the items are drawn: a grid on the footprint, a stack or a single line (an element whose models have places draws its items there).")]
        public QueueLayoutMode layoutMode = QueueLayoutMode.Grid;
        [Tooltip("Distance between item centres. 0 = automatic, from the size of the items.")]
        public float separation = 0f;
        [Tooltip("Grid area (width X, depth Z). 0 = the element's footprint.")]
        public Vector2 gridArea = Vector2.zero;
        [Tooltip("Where the items go. Empty = the top of the element's footprint.")]
        public Transform itemPosition;
        [Tooltip("Line layout: length of one run before it folds back. 0 = one straight line.")]
        [Min(0f)] public float lineLength = 0f;

        // ── Derived views (drawing only) ────────────────────────────────────
        [Tooltip("How the items are drawn. Layout: the places above. Conveyor: one behind the other along a path through its own " +
                 "model (its kit pieces' Path_n points in piece order, then Conveyor ▸ Waypoints), as far as their stay, a gap " +
                 "(Separation, 0 = their length) apart, accumulating at a blocked exit, turning on its turntables (a piece with a " +
                 "Table part); Conveyor ▸ Reverse runs it from its end to its start, the items backing in. View only: results unchanged.")]
        public DelayItemView itemView = DelayItemView.Layout;
        [Tooltip("Conveyor view: the path's waypoints, corners and turntables. View only.")]
        public ConveyorViewSettings conveyor = new ConveyorViewSettings();

        [System.NonSerialized] private DelayView derivedView;

        /// <summary>The derived view drawing the items (<see cref="itemView"/>), or null for the Delay's own layout.</summary>
        public DelayView View
        {
            get
            {
                if (itemView == DelayItemView.Layout) { DropView(); return null; }
                if (derivedView == null || derivedView.Kind != itemView)
                {
                    DropView();
                    derivedView = DelayView.Create(this, itemView);   // null for a value no view draws: its own layout
                    if (theDelay != null) derivedView?.Bound(theDelay);
                }
                return derivedView;
            }
        }

        private void DropView()
        {
            derivedView?.Dispose();
            derivedView = null;
        }

        /// <summary>Items held now (in their delay or waiting to leave).</summary>
        public int Content => theDelay?.GetQueueLength() ?? 0;

        protected override void OnBound(Element built)
        {
            theDelay = (Delay)built;
            ServiceRule.Reset(this);
            View?.Bound(theDelay);
        }

        private void Reposition()
        {
            if (theDelay == null) return;
            var derived = View;
            if (derived != null)
            {
                // a derived view draws in the frame's step in Play (once per frame whatever the events), at once outside it
                if (!Application.isPlaying) derived.Step(theDelay.GetSimClock().GetSimulationTime());
                return;
            }
            ItemLayout.Arrange(this, theDelay.Items, layoutMode, separation, gridArea, itemPosition, lineLength);
        }

        // the derived view's frame step, at the clock's smooth time (frozen while paused, never past the model)
        private void LateUpdate()
        {
            if (itemView == DelayItemView.Layout || theDelay == null) return;
            var sim = UnitySimClock.Instance;
            if (sim != null) View?.Step(sim.ViewTime);
        }

        /// <summary>Draws the items at model time <paramref name="now"/> with the derived view (its frame step; tests and
        /// edit-mode captures). Nothing for the Delay's own layout.</summary>
        public void StepView(double now) => View?.Step(now);

        /// <summary>A view setting changed (a command, the editor): the derived view works its path out again and, outside
        /// Play, brings what it generates up to date; with <paramref name="force"/> also when nothing it reads has moved.</summary>
        public void RefreshItemView(bool force = false)
        {
            var v = View;
            if (v == null) return;
            if (force) v.Forget();
            if (!Application.isPlaying) v.Refresh();
        }

        private void OnValidate() => derivedView?.Forget();

        private void OnDestroy() => DropView();

        /// <summary>Where it lays its items out (its grid or line area, its item position), for the view checks.</summary>
        public void DescribeView(ViewState view)
        {
            var derived = View;
            if (derived != null) { derived.Describe(view); return; }
            view.Set("layout", layoutMode.ToString());
            view.Place(itemPosition != null && itemPosition != transform ? itemPosition : null);
            ItemLayout.DescribeArea(view, transform, layoutMode, gridArea, itemPosition, lineLength);
            ServiceRule.Describe(view, this);   // its places, when its models have them
        }

        void IVElement.ReportState(string msg) => Reposition();
        object IVElement.GenerateItem(int type) => null;
        void IVElement.LoadItem(Item vItem)
        {
            if (itemLook != null && vItem != null) ItemVisuals.ReplaceLook(vItem, itemLook, itemLook.name + vItem.GetId());
            if (theDelay != null) View?.Entered(vItem, theDelay.GetSimClock().GetSimulationTime());
            Reposition();
        }
        void IVElement.UnloadItem(Item vItem) => Reposition();

        public override void ClearViews()
        {
            derivedView?.ClearRun();
            if (theDelay == null) return;
            foreach (Item it in new List<Item>(theDelay.Items))
                if (it.vItem is GameObject g && g != null) UnityCompat.DestroyObject(g);
        }
    }
}
