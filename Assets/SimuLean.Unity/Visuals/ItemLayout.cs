using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Where the items an element holds are drawn (taken out of <see cref="UnityQueue"/> so every holding element
    /// — queues, delays — lays its items out the same way): <see cref="QueueLayoutMode.Grid"/>, <see cref="QueueLayoutMode.Stack"/>
    /// or <see cref="QueueLayoutMode.Line"/>, sized from the element's footprint and the item size (no fixed sizes) — unless
    /// its models have occupant places: then the <see cref="ServiceRule"/> draws them. Views only.
    /// </summary>
    public static class ItemLayout
    {
        /// <summary>Where an element lays its items out, as an area for the view checks: the item position (or the
        /// element) and a radius — a grid's half diagonal (<paramref name="gridArea"/>), a line's length — or nothing when the
        /// items stay on the element's own footprint.</summary>
        public static void DescribeArea(ViewState view, Transform element, QueueLayoutMode mode, Vector2 gridArea, Transform itemPosition, float lineLength)
        {
            var at = itemPosition != null ? itemPosition.position : element.position;
            if (mode == QueueLayoutMode.Grid && gridArea != Vector2.zero) view.Place(at, gridArea.magnitude * 0.5f);
            else if (mode == QueueLayoutMode.Line && lineLength > 0f) view.Place(at, lineLength);
        }

        /// <summary>Places <paramref name="items"/> (in order: the first is the head / the front row) under
        /// <paramref name="owner"/>.</summary>
        public static void Arrange(SElement owner, IEnumerable<Item> items, QueueLayoutMode mode, float separation,
                                   Vector2 gridArea, Transform itemPosition, float lineLength)
        {
            // an element whose models have occupant places draws its items by the service rule (places kept, overflow)
            if (ServiceRule.Arrange(owner, items)) return;
            if (Application.isPlaying && UnityElementLabel.HidesItemsOf(owner)) return;   // hidden by a label: nothing to place
            Vector3 itemSize = Vector3.zero;
            float pivotHeight = 0f;
            bool any = false;
            foreach (Item it in items)
            {
                any = true;
                if (it.vItem is GameObject g && g != null) { itemSize = ItemVisuals.SizeOf(g); pivotHeight = ItemVisuals.PivotHeight(g); break; }
            }
            if (!any) return;
            Transform t = owner.transform;
            var grid = new Grid(owner, mode, separation, gridArea, itemPosition, itemSize, pivotHeight);
            int i = 0;
            foreach (Item it in items)
            {
                // an item a member carries or holds is drawn on that member, one a visual reaction drives by the stage and
                // one sliding onto its parked carrier by that carrier's view, never by the place that lists it
                if (it.vItem is GameObject gItem && gItem != null && !UnityVehicleAnimator.DrawsOnCarrier(it) && !VisualStage.Drives(it, owner)
                    && !ItemCarrier.DrawsItem(it))
                {
                    // a person's origin is at its feet (whatever its pose's bounds): no lift, so it never jumps — unless it
                    // rides a bed (its origin on the bed's patient socket): the bed stands on the floor
                    bool person = gItem.GetComponent<PersonAnimator>() != null;
                    float lift = person ? ItemVisuals.PivotHeight(gItem) : pivotHeight;
                    PersonAnimator.SetPose(gItem, PersonAnimator.Pose.Stand);
                    if (mode == QueueLayoutMode.Line)
                    {
                        // in the model frame: the line runs along the flow, +X, its runs folding to the right of
                        // it (−Z, the front)
                        Vector2 o = LineOffset(i, grid.Step, lineLength, out bool reversed);
                        gItem.transform.position = grid.Origin - t.forward * o.x + t.right * o.y + t.up * lift;
                        gItem.transform.rotation = ItemHeading.InPlace(gItem,
                            t.rotation * ItemVisuals.AlongFlow * (reversed ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity));
                    }
                    else
                    {
                        Vector3 at = grid.Position(i);
                        gItem.transform.position = at + t.up * (lift - pivotHeight);
                        // facing the flow, +X — a container with a heading of its own (ItemHeading) keeps it
                        gItem.transform.rotation = ItemHeading.InPlace(gItem, t.rotation * ItemVisuals.AlongFlow);
                    }
                }
                i++;
            }
        }

        /// <summary>
        /// Line layout: where item <paramref name="index"/> (0 = the head) stands, in the line's axes (x = to the right of the
        /// flow, the element's −Z; y = along the flow towards the head, the element's +X), for items <paramref name="step"/>
        /// apart. Without a <paramref name="lineLength"/> the line runs straight back along −X; with one, a run holds the items
        /// that fit in that length and the next run folds back beside it (1.5 steps to the right), walking the other way
        /// (<paramref name="reversed"/>: those items face −X).
        /// </summary>
        public static Vector2 LineOffset(int index, float step, float lineLength, out bool reversed)
        {
            int perRun = lineLength > 0f && step > 0f ? Mathf.Max(1, Mathf.FloorToInt(lineLength / step + 1e-4f) + 1) : int.MaxValue;
            int run = index / perRun, k = index % perRun;
            reversed = run % 2 == 1;
            float back = reversed ? (perRun - 1 - k) * step : k * step;
            return new Vector2(run * step * 1.5f, -back);
        }

        /// <summary>Where <see cref="Arrange"/> draws <paramref name="item"/>'s pivot: its own place when it is among
        /// <paramref name="items"/>, else the place after them (where it goes when it is added). The item's own size gives the
        /// spacing when it is the first.</summary>
        public static bool PivotOf(SElement owner, IEnumerable<Item> items, Item item, QueueLayoutMode mode, float separation,
                                   Vector2 gridArea, Transform itemPosition, out Vector3 pivot, float lineLength = 0f)
        {
            pivot = default;
            if (owner == null || !(item?.vItem is GameObject view) || view == null) return false;
            // the first item's size and pivot height set the layout, as Arrange takes them
            GameObject first = null;
            int index = 0, count = 0;
            bool found = false;
            foreach (Item it in items)
            {
                if (first == null && it.vItem is GameObject g && g != null) first = g;
                if (ReferenceEquals(it, item)) { index = count; found = true; }
                count++;
            }
            if (!found) index = count;
            if (first == null) first = view;
            var grid = new Grid(owner, mode, separation, gridArea, itemPosition, ItemVisuals.SizeOf(first), ItemVisuals.PivotHeight(first));
            if (mode == QueueLayoutMode.Line)
            {
                Vector2 o = LineOffset(index, grid.Step, lineLength, out _);
                pivot = grid.Origin - owner.transform.forward * o.x + owner.transform.right * o.y + owner.transform.up * ItemVisuals.PivotHeight(view);
                return true;
            }
            pivot = grid.Position(index) + owner.transform.up * (ItemVisuals.PivotHeight(view) - ItemVisuals.PivotHeight(first));
            return true;
        }

        /// <summary>The cells of one grid layer (columns × rows) for an item of the given size (zero = unknown).</summary>
        public static Vector2Int GridCells(SElement owner, float separation, Vector2 gridArea, Vector3 itemSize)
        {
            var g = new Grid(owner, QueueLayoutMode.Grid, separation, gridArea, null, itemSize, itemSize.y * 0.5f);
            return new Vector2Int(g.cols, g.rows);
        }

        /// <summary>One placement of the items, derived from the element's footprint and the item size (no fixed sizes).</summary>
        private readonly struct Grid
        {
            public readonly int cols, rows;
            private readonly float step, layerStep, baseLift;
            private readonly Vector3 origin, right, forward, up;
            private readonly bool stack;

            /// <summary>Distance between item centres (the separation, or the item size plus a gap).</summary>
            public float Step => step;
            /// <summary>The item position, or the top of the element's footprint (its base when the pad is hidden).</summary>
            public Vector3 Origin => origin;

            public Grid(SElement owner, QueueLayoutMode mode, float separation, Vector2 gridArea, Transform itemPosition,
                        Vector3 itemSize, float pivotHeight)
            {
                ItemVisuals.Footprint(owner, out Vector3 size, out Vector3 top);
                // a hidden pad sizes the grid but holds nothing up: the items stand on its base (the floor), never on a
                // surface no one sees (a tall pad model would leave them in the air)
                if (owner is UnityQueue q && q.PadHidden) top -= owner.transform.up * size.y;
                float itemSpan = Mathf.Max(itemSize.x, itemSize.z);
                // automatic spacing: the item plus a 15 % gap; without an item size, a tenth of the element
                float fallback = Mathf.Max(0.05f, Mathf.Max(size.x, size.z) * 0.1f);
                step = separation > 0f ? separation : itemSpan > 0f ? itemSpan * 1.15f : fallback;
                layerStep = itemSize.y > 0f ? itemSize.y * 1.05f : step;
                baseLift = pivotHeight;   // the bottom on the element, whatever the pivot
                float width = gridArea.x > 0f ? gridArea.x : size.x;
                float depth = gridArea.y > 0f ? gridArea.y : size.z;
                // the model frame: rows across the flow, the first at the exit (+X); a row's cells from the
                // front (−Z)
                cols = Mathf.Max(1, Mathf.FloorToInt(depth / step));
                rows = Mathf.Max(1, Mathf.FloorToInt(width / step));
                stack = mode == QueueLayoutMode.Stack;
                bool explicitOrigin = itemPosition != null && itemPosition != owner.transform;
                origin = explicitOrigin ? itemPosition.position : top;
                right = owner.transform.right;
                forward = owner.transform.forward;
                up = owner.transform.up;
            }

            public Vector3 Position(int index)
            {
                if (stack) return origin + up * (baseLift + layerStep * index);
                int perLayer = cols * rows;
                int layer = index / perLayer, inLayer = index % perLayer;
                int row = inLayer / cols, col = inLayer % cols;
                float x = ((rows - 1) * 0.5f - row) * step;   // the row at the exit (+X) first
                float z = (col - (cols - 1) * 0.5f) * step;   // from the front (−Z)
                return origin + right * x + forward * z + up * (baseLift + layerStep * layer);
            }
        }
    }
}
