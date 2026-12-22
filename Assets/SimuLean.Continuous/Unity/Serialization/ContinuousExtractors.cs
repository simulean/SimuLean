using System.Collections.Generic;
using System.Linq;
using SimuLean.Unity;

namespace SimuLean.Serialization
{
    /// <summary>
    /// The Unity side of the <i>Continuous</i> module: the extractors of its wrappers, found by discovery
    /// (<see cref="ExtractorModule"/>), so the core names none of them.
    /// </summary>
    public sealed class ContinuousExtractorModule : ExtractorModule
    {
        public override IEnumerable<IElementExtractor> Extractors()
        {
            yield return new UnityFlowSourceExtractor();
            yield return new UnityFlowSinkExtractor();
            yield return new UnityTankExtractor();
            yield return new UnityFlowStationExtractor();
            yield return new UnityFlowSplitExtractor();
            yield return new UnityFlowMergeExtractor();
            yield return new UnityDischargeExtractor();
            yield return new UnityFlowBatcherExtractor();
            yield return new UnityFlowFillerExtractor();
        }
    }

    /// <summary>
    /// Extraction of a flow element's component (Unity scene → <see cref="ElementConfig"/>); the build side is the module's
    /// <c>FlowHandler</c>. Its material connections (Next Elements that take material) are its <c>outputs</c> setting, written
    /// once every element has its id (<see cref="IElementReferenceExtractor"/>); the item links the scene extractor made for
    /// them are taken back, so only its item connections (a hybrid's items in and out) stay links.
    /// </summary>
    public abstract class FlowExtractor<T> : ElementExtractorBase, IElementReferenceExtractor where T : UnityFlowElement
    {
        public override string ComponentName => typeof(T).Name;

        public sealed override void ExtractParameters(SElement element, ElementConfig config)
        {
            if (!(element is T e)) return;
            Extract(e, config);
            config.Set("priority", e.priority);
            config.Set("capacityGroup", e.capacityGroup ?? "");
            config.Set("groupCapacity", e.groupCapacity);
            config.Set("groupUse", e.groupUse);
        }

        /// <summary>Writes its own keys, every one always (the catalog offers what is extracted).</summary>
        protected abstract void Extract(T e, ElementConfig config);

        public override void ExtractConnections(SElement element, string elementId, List<ConnectionConfig> connections,
                                                Dictionary<SElement, string> ids)
        {
            if (!(element is UnityFlowElement f)) return;
            foreach (var next in f.MaterialOutputs())
                if (ids.TryGetValue(next, out string nextId))
                    connections.RemoveAll(c => c.SourceId == elementId && c.TargetId == nextId && c.ConnectionType == "General");
        }

        public void ExtractReferences(SElement element, ElementConfig config, IReadOnlyDictionary<SElement, string> ids)
        {
            if (!(element is UnityFlowElement f) || config == null) return;
            var outputs = new List<string>();
            foreach (var next in f.MaterialOutputs())
                if (ids.TryGetValue(next, out string id)) outputs.Add(id);
            if (outputs.Count > 0) config.Set("outputs", outputs);
        }

        protected static double[] Numbers(double[] values) => values != null && values.Length > 0 ? (double[])values.Clone() : null;
    }

    internal sealed class UnityFlowSourceExtractor : FlowExtractor<UnityFlowSource>
    {
        public override string TypeName => "FlowSource";
        protected override void Extract(UnityFlowSource e, ElementConfig c)
        {
            c.Set("maxRate", e.maxRate);
            c.Set("quantity", e.quantity);
            c.Set("grade", e.grade ?? "");
            var lots = (e.campaign ?? new List<FlowCampaignLot>()).Where(l => l != null)
                .Select(l => SimuLean.Continuous.GradeLotSettings.Of(l.grade, l.quantity)).ToList();
            if (lots.Count > 0) c.Set("campaign", lots);
        }
    }

    internal sealed class UnityFlowSinkExtractor : FlowExtractor<UnityFlowSink>
    {
        public override string TypeName => "FlowSink";
        protected override void Extract(UnityFlowSink e, ElementConfig c) => c.Set("maxRate", e.maxRate);
    }

    internal sealed class UnityTankExtractor : FlowExtractor<UnityTank>
    {
        public override string TypeName => "Tank";
        protected override void Extract(UnityTank e, ElementConfig c)
        {
            c.Set("capacity", e.capacity);
            c.Set("unitFactor", e.unitFactor);
            c.Set("initialLevel", e.initialLevel);
            c.Set("maxIn", e.maxIn);
            c.Set("maxOut", e.maxOut);
            var thresholds = (e.thresholds ?? new List<TankThreshold>()).Where(t => t != null)
                .Select(t => SimuLean.Continuous.LevelThresholdSettings.Of(t.name, t.rising, t.falling)).ToList();
            if (thresholds.Count > 0) c.Set("thresholds", thresholds);
            c.Set("holding", e.holding.ToString());
            c.Set("initialGrade", e.initialGrade ?? "");
            c.Set("gradeTolerance", e.gradeTolerance);
        }
    }

    internal sealed class UnityFlowStationExtractor : FlowExtractor<UnityFlowStation>
    {
        public override string TypeName => "FlowStation";
        protected override void Extract(UnityFlowStation e, ElementConfig c)
        {
            c.Set("maxRate", e.maxRate);
            c.Set("yield", e.yield);
            c.Set("holdUp", e.holdUp);
            c.Set("secondFraction", e.secondFraction);
            c.Set("bypass", e.bypass);
            var consumption = (e.consumption ?? new List<FlowConsumable>()).Where(x => x != null)
                .Select(x => SimuLean.Continuous.ConsumableSettings.Of(x.name, x.perUnit)).ToList();
            if (consumption.Count > 0) c.Set("consumption", consumption);
        }
    }

    internal sealed class UnityFlowSplitExtractor : FlowExtractor<UnityFlowSplit>
    {
        public override string TypeName => "FlowSplit";
        protected override void Extract(UnityFlowSplit e, ElementConfig c)
        {
            c.Set("mode", e.mode.ToString());
            var f = Numbers(e.fractions);
            if (f != null) c.Set("fractions", f);
        }
    }

    internal sealed class UnityFlowMergeExtractor : FlowExtractor<UnityFlowMerge>
    {
        public override string TypeName => "FlowMerge";
        protected override void Extract(UnityFlowMerge e, ElementConfig c)
        {
            c.Set("mode", e.mode.ToString());
            var r = Numbers(e.ratios);
            if (r != null) c.Set("ratios", r);
            c.Set("grade", e.grade ?? "");
            c.Set("gradeTolerance", e.gradeTolerance);
        }
    }

    internal sealed class UnityDischargeExtractor : FlowExtractor<UnityDischarge>
    {
        public override string TypeName => "Discharge";
        protected override void Extract(UnityDischarge e, ElementConfig c)
        {
            c.Set("quantityLabel", e.quantityLabel ?? "");
            c.Set("quantity", e.quantity);
            c.Set("mode", e.mode.ToString());
            c.Set("dischargeRate", e.dischargeRate);
            c.Set("gradeLabel", e.gradeLabel ?? "");
        }
    }

    internal sealed class UnityFlowBatcherExtractor : FlowExtractor<UnityFlowBatcher>
    {
        public override string TypeName => "FlowBatcher";
        protected override void Extract(UnityFlowBatcher e, ElementConfig c)
        {
            c.Set("batchSize", e.batchSize);
            c.Set("maxRate", e.maxRate);
            c.Set("quantityLabel", e.quantityLabel ?? "");
            c.Set("itemName", e.itemName ?? "");
            c.Set("gradeLabel", e.gradeLabel ?? "");
        }
    }

    internal sealed class UnityFlowFillerExtractor : FlowExtractor<UnityFlowFiller>
    {
        public override string TypeName => "FlowFiller";
        protected override void Extract(UnityFlowFiller e, ElementConfig c)
        {
            c.Set("fillRate", e.fillRate);
            c.Set("capacityLabel", e.capacityLabel ?? "");
            c.Set("fillQuantity", e.fillQuantity);
            c.Set("quantityLabel", e.quantityLabel ?? "");
            c.Set("gradeLabel", e.gradeLabel ?? "");
        }
    }
}
