using SimuLean.Unity;

namespace SimuLean.Serialization
{
    /// <summary>Extraction (Unity scene → <see cref="ElementConfig"/>) for <c>UnityResequencingBuffer</c>; the headless build
    /// side is <c>ResequencingBufferHandler</c> in the engine.</summary>
    internal sealed class UnityResequencingBufferExtractor : ElementExtractorBase
    {
        public override string TypeName => "ResequencingBuffer";

        public override void ExtractParameters(SElement element, ElementConfig config)
        {
            if (!(element is UnityResequencingBuffer bank)) return;
            config.Set("lanes", bank.lanes);
            config.Set("laneCapacity", bank.laneCapacity);
            config.Set("laneRule", bank.laneRule);
            config.Set("releaseRule", bank.releaseRule);
            config.Set("maxRun", bank.maxRun);
            config.Set("sequenceLabel", bank.sequenceLabel ?? "seq");
            config.Set("groupLabel", bank.groupLabel ?? "");
            config.Set("firstSequence", bank.firstSequence.AsTyped());
            config.Set("maxWait", bank.maxWait.AsTyped());
            config.Set("laneTravelTime", bank.laneTravelTime.AsTyped());
            config.Set("minStock", bank.minStock);
            config.Set("spreadEmptyLanes", bank.spreadEmptyLanes);
            // carried in and out by a stacker crane travelling between points: each slot is a point (SceneExtractor adds them)
            if (bank.SlotsAreNodes)
            {
                int n = System.Math.Min(bank.Slots().Count, bank.lanes * bank.laneCapacity);
                var nodes = new System.Collections.Generic.List<string>(n);
                for (int i = 0; i < n; i++) nodes.Add(bank.SlotNodeId(i));
                config.Set("slotNodes", nodes);
            }
        }
    }
}
