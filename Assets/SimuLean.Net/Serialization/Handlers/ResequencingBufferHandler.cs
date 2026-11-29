namespace SimuLean.Serialization
{
    /// <summary>Headless build of a <see cref="ResequencingBuffer"/>: its lanes and capacity, the lane rule, the sequence
    /// and group labels, the first sequence number, the max wait, the lane travel time, the minimum stock of a colour bank, the empty-lane spread, the places' locations and the input strategy (its
    /// output carried by a team is wired by the factory, as any element's <c>transportBy</c>).</summary>
    internal sealed class ResequencingBufferHandler : ElementHandlerBase
    {
        public override string TypeName => "ResequencingBuffer";

        public override Element Build(ElementConfig config, SimClock clock, IVElement vElement)
        {
            var s = config.SettingsAs<ResequencingBufferSettings>();
            return new ResequencingBuffer(config.Name, clock, s.Lanes, s.LaneCapacity, ElementBuildHelpers.BuildInputStrategy(config), vElement)
            {
                LaneRule = s.LaneRule,
                ReleaseRule = s.ReleaseRule,
                MaxRun = System.Math.Max(0, s.MaxRun),
                SequenceLabel = string.IsNullOrWhiteSpace(s.SequenceLabel) ? "seq" : s.SequenceLabel.Trim(),
                GroupLabel = (s.GroupLabel ?? "").Trim(),
                FirstSequence = s.FirstSequence,
                MaxWait = s.MaxWait,
                LaneTravelTime = System.Math.Max(0, s.LaneTravelTime),
                MinStock = System.Math.Max(0, s.MinStock),
                SpreadEmptyLanes = s.SpreadEmptyLanes,
                SlotNodes = s.SlotNodes != null && s.SlotNodes.Count > 0 ? s.SlotNodes.ToArray() : null,
            };
        }
    }
}
