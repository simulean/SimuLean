using System.Collections.Generic;
using System.Globalization;
using SimuLean.Continuous;
using SimuLean.Results.Charts;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The scene component of a <i>Continuous</i> flow element (<see cref="FlowElement"/>): its description (extracted by its
    /// <c>FlowExtractor</c>) and its view. Its <b>ports</b>: <see cref="FlowInputs"/> / <see cref="FlowOutputs"/> material
    /// connections, and items in or out for the hybrid elements (<see cref="TakesItems"/> / <see cref="SendsItems"/>). Both
    /// kinds of connection are its Next Elements: one to an element that takes material is a <b>material connection</b> (a
    /// pipe: exported as the element's <c>outputs</c>, never as an item link), the others carry items. The Connect tool and
    /// <c>simulean_connect</c> refuse the ends that do not fit (<see cref="RefusesConnectionTo"/>). Builds nothing: the
    /// engine handler builds the element and <see cref="SElement.Bind"/> hands it over.
    /// </summary>
    public abstract class UnityFlowElement : SElement, IVElement, IElementInspectorContributor
    {
        /// <summary>No limit on a port's connections (a split's outputs, a merge's inputs).</summary>
        public const int Any = int.MaxValue;

        private FlowElement flow;

        /// <summary>The engine element of the current run (null before the first run).</summary>
        public FlowElement Flow => flow;

        /// <summary>The most material connections it takes in (0 = none).</summary>
        public abstract int FlowInputs { get; }
        /// <summary>The most material connections it sends to (0 = none).</summary>
        public abstract int FlowOutputs { get; }
        /// <summary>Items come in (a Discharge empties them, a Flow Filler fills them).</summary>
        public virtual bool TakesItems => false;
        /// <summary>Items leave (an emptied or filled one, a batch).</summary>
        public virtual bool SendsItems => false;

        public override bool HasInput => FlowInputs > 0 || TakesItems;
        public override bool HasOutput => FlowOutputs > 0 || SendsItems;

        /// <summary>True when its connection to <paramref name="next"/> carries material (a pipe), not items. Between an element
        /// that sends items and one that takes them (a Discharge's emptied container to a Flow Filler) it carries items.</summary>
        public bool IsMaterialConnection(SElement next)
            => FlowOutputs > 0 && next is UnityFlowElement f && f.FlowInputs > 0 && !(SendsItems && f.TakesItems);

        /// <summary>Its material connections, in output order (a split's outputs, a station's main then second output).</summary>
        public List<UnityFlowElement> MaterialOutputs()
        {
            var outs = new List<UnityFlowElement>();
            if (nextElements != null)
                foreach (var n in nextElements)
                    if (n != null && IsMaterialConnection(n) && !outs.Contains((UnityFlowElement)n)) outs.Add((UnityFlowElement)n);
            return outs;
        }

        /// <summary>The flow elements of its scene whose material connections end at it.</summary>
        public List<UnityFlowElement> MaterialInputs()
        {
            var ins = new List<UnityFlowElement>();
            foreach (var f in UnityCompat.FindAll<UnityFlowElement>())
                if (f != null && f != this && f.gameObject.scene == gameObject.scene && f.MaterialOutputs().Contains(this)) ins.Add(f);
            return ins;
        }

        public override string RefusesConnectionTo(SElement next)
        {
            if (next == null) return null;
            if (IsMaterialConnection(next))
            {
                if (MaterialOutputs().Count >= FlowOutputs)
                    return $"'{name}' has {Ports(FlowOutputs)} material output{(FlowOutputs == 1 ? "" : "s")}, already connected.";
                var to = (UnityFlowElement)next;
                if (to.MaterialInputs().Count >= to.FlowInputs)
                    return $"'{next.name}' takes {Ports(to.FlowInputs)} material input{(to.FlowInputs == 1 ? "" : "s")}, already connected " +
                           "(join streams with a Flow Merge).";
                return null;
            }
            if (!SendsItems)
                return next is UnityFlowElement
                    ? $"'{name}' sends material, which '{next.name}' does not take."
                    : $"'{name}' sends material, not items: a flow becomes items only through a Flow Batcher or a Flow Filler.";
            if (next is UnityFlowElement f && !f.TakesItems)
                return $"'{next.name}' takes material, not items: items become flow only through a Flow Discharge.";
            return null;
        }

        public override string RefusesConnectionFrom(SElement previous)
        {
            if (previous == null || previous is UnityFlowElement) return null;   // a flow element decides it (RefusesConnectionTo)
            return TakesItems ? null : $"'{name}' takes material, not items: items become flow only through a Flow Discharge.";
        }

        /// <summary>The process pipe kit's straight piece, the pipes' look (<see cref="FlowPipes"/>).</summary>
        public const string PipePiece = "ProcessPipe/PPipe_Straight.fbx";

        /// <summary>When the component is added (in the editor): its views — the level / carousel and the pipes of its material
        /// connections — as the element's own, so an element placed from the Library or by a command shows them too.</summary>
        protected override void Reset()
        {
            base.Reset();
            if (GetComponent<FlowView>() == null) gameObject.AddComponent<FlowView>();
            if (FlowOutputs > 0 && GetComponent<FlowPipes>() == null)
                gameObject.AddComponent<FlowPipes>().straightPiece = LibraryModels.Load(PipePiece);
        }

        private static string Ports(int n) => n == Any ? "any number of" : n.ToString(CultureInfo.InvariantCulture);

        protected sealed override void OnBound(Element built)
        {
            flow = built as FlowElement;
            OnFlowBound(flow);
        }

        /// <summary>Its engine element was built for a new run.</summary>
        protected virtual void OnFlowBound(FlowElement built) { }

        // ── competing for room (the flow solver's version 2) ─────────────

        [Tooltip("Where the solver may choose who gets room (a shared capacity, streams competing for one outlet), the flow " +
                 "of a higher priority is made as large as it can be first, once the line's throughput is the most it can " +
                 "be. The same for all (0) = no priority (room shared in proportion); different priorities make the network " +
                 "use the linear-programme solver.")]
        public int priority;
        [Tooltip("The name of a shared capacity it belongs to (a steam supply, a pump, a utility several units draw on); " +
                 "empty = none. The rated flows of its elements (a unit's, sink's, split's or merge's inflow; a source's, " +
                 "tank's or discharge's outflow) together stay within the group's max rate.")]
        public string capacityGroup = "";
        [Tooltip("The max rate of its shared capacity per time unit, in the unit its elements' Group Use counts (quantity " +
                 "when they use 1 per unit); give it on one element of the group (or the same on several). 0 = given by " +
                 "another element of the group.")]
        public double groupCapacity;
        [Tooltip("What it uses of its shared capacity per unit of its flow (steam per litre, energy per tonne), in the unit " +
                 "of the group's max rate; 1 = one for one. Must be > 0.")]
        public double groupUse = 1;

        // ── items (the hybrid elements) ──────────────────────────────────

        [Tooltip("Where an item it holds is drawn (empty: the model's first occupant place, else between its Way_In and " +
                 "Way_Out, else on top of it). View only.")]
        public Transform itemPosition;

        /// <summary>Where it draws an item it holds.</summary>
        public Vector3 ItemPoint()
        {
            if (itemPosition != null) return itemPosition.position;
            var places = ServicePlaces.Of(transform);
            var work = places.First(PlaceRole.Occupant);
            if (work != null) return work.position;
            Transform entry = places.WayIn, exit = places.WayOut;
            if (entry != null && exit != null) return (entry.position + exit.position) * 0.5f;
            var r = GetComponentInChildren<Renderer>();
            return r != null ? new Vector3(r.bounds.center.x, r.bounds.max.y, r.bounds.center.z) : transform.position;
        }

        void IVElement.ReportState(string msg) { }

        object IVElement.GenerateItem(int type) => NewItemView(type);

        /// <summary>The view of an item it makes (a batch); null = none.</summary>
        protected virtual object NewItemView(int id) => null;

        void IVElement.LoadItem(Item item)
        {
            if (item?.vItem is GameObject go && go != null && !VisualStage.Drives(item, this))
                go.transform.position = ItemPoint() + Vector3.up * ItemVisuals.PivotHeight(go);
        }

        void IVElement.UnloadItem(Item item) { }

        // ── the inspector (Play) ─────────────────────────────────────────

        bool IElementInspectorContributor.Supports(Element element) => element != null && element == flow;

        void IElementInspectorContributor.AddKpis(Element element, ElementInspectorContext context, List<InspectorRow> rows)
        {
            if (flow == null) return;
            rows.AddRange(KpiRows(flow, context != null ? context.Now : flow.GetSimClock().GetSimulationTime()));
        }

        void IElementInspectorContributor.AddDetail(Element element, ElementInspectorContext context, List<InspectorRow> rows)
        {
            if (flow == null) return;
            rows.Add(InspectorRow.H("Material connections"));
            foreach (var e in flow.Inputs) rows.Add(new InspectorRow("From " + e.From.Name, Rate(e.Rate)));
            foreach (var e in flow.Outputs) rows.Add(new InspectorRow("To " + e.To.Name, Rate(e.Rate)));
            if (flow.Inputs.Count == 0 && flow.Outputs.Count == 0) rows.Add(new InspectorRow("None", "—"));
        }

        void IElementInspectorContributor.AddCharts(Element element, ElementInspectorContext context, List<ChartData> charts) { }

        /// <summary>The live rows of a flow element at <paramref name="now"/>: its rates against its limit, what it holds (a tank's
        /// level in its own unit and how full it is) and the quantities so far.</summary>
        public static List<InspectorRow> KpiRows(FlowElement f, double now)
        {
            var rows = new List<InspectorRow> { InspectorRow.H("Flow") };
            rows.Add(new InspectorRow("Rate in", Rate(f.InRate)));
            rows.Add(new InspectorRow("Rate out", Rate(f.OutRate)));
            rows.Add(new InspectorRow("Rate limit", double.IsInfinity(f.RateLimitNow) ? "none" : Rate(f.RateLimitNow)));
            if (f is Tank tank)
            {
                double fill = tank.FillAt(now);
                rows.Add(new InspectorRow("Level", $"{Num(tank.ContentAt(now) / tank.UnitFactor)} of {Num(tank.Capacity)} ({fill:P0})"));
            }
            else if (f.HoldsMaterial || f is FlowStation) rows.Add(new InspectorRow("Holds", Num(f.ContentAt(now))));
            var metrics = new Dictionary<string, double>();
            f.ReportMetrics((k, v) => metrics[k] = v);
            if (metrics.TryGetValue(FlowMetrics.FlowIn, out double qIn)) rows.Add(new InspectorRow("Quantity in", Num(qIn)));
            if (metrics.TryGetValue(FlowMetrics.FlowOut, out double qOut)) rows.Add(new InspectorRow("Quantity out", Num(qOut)));
            if (metrics.TryGetValue(FlowMetrics.RateUtilisation, out double u) && !double.IsNaN(u)) rows.Add(new InspectorRow("Rate utilisation", u.ToString("P0", CultureInfo.InvariantCulture)));
            if (FlowNetwork.Of(f.GetSimClock()).Graded)
            {
                rows.Add(InspectorRow.H("Grades"));
                rows.Add(new InspectorRow("Outlet", (f.OutletGrade == null ? Blend.OffSpec : f.OutletGrade.Length == 0 ? "no grade" : f.OutletGrade) + " (" + f.OutletBlend + ")"));
                if (metrics.TryGetValue(FlowMetrics.OffSpecQuantity, out double off)) rows.Add(new InspectorRow("Off-spec quantity", Num(off)));
                if (metrics.TryGetValue(FlowMetrics.OffSpecTime, out double offT)) rows.Add(new InspectorRow("Off-spec time", Num(offT)));
                if (metrics.TryGetValue(FlowMetrics.GradeChanges, out double changes)) rows.Add(new InspectorRow("Grade changes", Num(changes)));
            }
            foreach (var kv in metrics)
                if (kv.Key.StartsWith(FlowMetrics.ConsumedPrefix, System.StringComparison.Ordinal))
                    rows.Add(new InspectorRow("Consumed " + kv.Key.Substring(FlowMetrics.ConsumedPrefix.Length), Num(kv.Value)));
            return rows;
        }

        private static string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        private static string Rate(double v) => Num(v) + " / time unit";
    }
}
