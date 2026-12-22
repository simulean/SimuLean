using SimuLean;

namespace SimuLean.Serialization
{
    /// <summary>
    /// Extraction / headless build of <see cref="LengthLimitedQueue"/> →
    /// <see cref="LengthLimitedQueue"/>. The parameter codec and the build live in the
    /// engine-pure <see cref="LengthLimitedQueueBuilder"/>.
    /// </summary>
    internal sealed class LengthLimitedQueueHandler : ElementHandlerBase
    {
        public override string TypeName => "LengthLimitedQueue";

        // a platform riding on a crane: its places are model locations, its member one of a team; a slot lane's slots too
        internal override void Place(Element element, ElementConfig config, ModelSpace space)
        {
            var s = config.SettingsAs<LengthLimitedQueueSettings>();
            ResourceBuild.CheckRideNodes($"Length-Limited Queue '{config.Name}'", s.RidesOn, s.RideNodes, space);
            // a slot lane's slots are model locations
            if (s.SlotLane && space != null)
                foreach (var n in s.SlotNodes ?? new System.Collections.Generic.List<string>())
                    if (!string.IsNullOrWhiteSpace(n) && !space.IsLocation(n.Trim()))
                        throw new System.FormatException($"Length-Limited Queue '{config.Name}': slot node '{n.Trim()}' is neither a network node nor in a travel matrix.");
        }

        internal override bool ConfigureTransport(Element element, ElementConfig config,
            System.Collections.Generic.IReadOnlyDictionary<string, SimuLean.Resources.ResourceDispatcher> teams, SimClock clock)
        {
            var s = config.SettingsAs<LengthLimitedQueueSettings>();
            element.Ride = ResourceBuild.RideOf($"Length-Limited Queue '{config.Name}'", s.RidesOn, s.RideNodes, teams, null);
            return true;
        }


        public override Element Build(ElementConfig config, SimClock clock, IVElement vElement)
            => LengthLimitedQueueBuilder.Build(config, clock, vElement);
    }
}
