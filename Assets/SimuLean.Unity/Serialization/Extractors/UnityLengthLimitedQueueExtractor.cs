using SimuLean.Unity;
using SimuLean;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Serialization
{
    /// <summary>Extraction (Unity scene → <see cref="ElementConfig"/>) for <c>UnityLengthLimitedQueue</c>; the headless build side is
    /// <c>LengthLimitedQueueHandler</c> in the engine.</summary>
    internal sealed class UnityLengthLimitedQueueExtractor : ElementExtractorBase
    {
        public override string TypeName => "LengthLimitedQueue";

        public override void ExtractParameters(SElement element, ElementConfig config)
        {
            if (!(element is UnityLengthLimitedQueue lane)) return;

            var s = config.SettingsAs<LengthLimitedQueueSettings>();
            s.LaneLengths = lane.GetLaneLengths();
            s.Gap = lane.gap;
            s.DefaultItemLength = lane.defaultItemLength;
            s.LengthLabel = lane.lengthLabel ?? "";
            s.MaxItems = lane.maxItems;
            s.AcceptOversizeOnEmptyLane = lane.acceptOversizeOnEmptyLane;
            s.Speed = lane.speed;
            s.MoveUpAtSpeed = lane.moveUpAtSpeed;
            s.AdmitWhileLeaving = lane.admitWhileLeaving;
            s.SlotLane = lane.slotLane;
            s.SlotAccess = lane.slotAccess;
            s.SlotNodes = null;
            if (lane.slotLane && lane.slotNodes != null && lane.slotNodes.Count > 0)
            {
                s.SlotNodes = new List<string>(lane.slotNodes.Count);
                foreach (var n in lane.slotNodes) s.SlotNodes.Add(n != null ? n.NodeId : null);
            }
            s.EntryPitch = lane.entryPitch;
            s.EntryPhase = lane.entryPhase;
            var eyes = UnityLaneSensor.Of(lane);   // its photo-eyes (child markers), in hierarchy order
            s.Sensors = eyes.Count > 0 ? eyes : null;
            RideExtraction.Extract(config.SettingsAs<LengthLimitedQueueSettings>(), lane.ridesOn, lane.rideNodes);
        }
    }
}
