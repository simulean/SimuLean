using SimuLean.Unity;
using SimuLean;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Serialization
{
    /// <summary>Extraction (Unity scene → <see cref="ElementConfig"/>) for <c>UnityStorageSystem</c>; the headless build side is
    /// <c>StorageSystemHandler</c> in the engine.</summary>
    internal sealed class UnityStorageSystemExtractor : ElementExtractorBase
    {
        public override string TypeName => "StorageSystem";

        public override void ExtractParameters(SElement element, ElementConfig config)
        {
            if (!(element is UnityStorageSystem uss)) return;

            var s = config.SettingsAs<StorageSystemSettings>();
            // lanes left from an older layout (a field changed in the inspector without Rebuild)
            if (uss is UnityStorageRack rack && rack.LayoutMismatch() is string stale)
                Debug.LogWarning($"[SimuLean] Storage rack '{rack.name}': {stale} — press Rebuild Storage Locations " +
                                 $"(simulean_invoke object={rack.name} action=Rebuild), or set a layout field again with simulean_set.");
            s.Lanes = new List<StorageLaneSettings>();
            foreach (UnityStorageSystem.ResolvedLane lane in uss.ResolveLanes())
            {
                var l = StorageLaneSettings.Of(lane.LaneId, lane.Position.x, lane.Position.y, lane.Position.z,
                                               lane.Capacity, lane.Access, lane.Sku, lane.NodeId,
                                               lane.SlotSize.x.AsTyped(), lane.SlotSize.y.AsTyped(), lane.SlotSize.z.AsTyped());
                l.Level = lane.Level;
                l.Properties = string.IsNullOrWhiteSpace(lane.Properties) ? null : lane.Properties.Trim();
                s.Lanes.Add(l);
            }
            // the grids in the model's frame: the first lane where it stands in the scene, turned with the storage
            s.LaneGrids = null;
            if (uss.laneGrids != null)
                foreach (var g in uss.laneGrids)
                {
                    if (g == null) continue;
                    (s.LaneGrids ?? (s.LaneGrids = new List<StorageLaneGridSettings>())).Add(uss.GridSettings(g));
                }
            s.LanePoints = uss.lanePoints;
            s.PhysicalDimensions = uss.physicalDimensions;
            s.LengthLabel = uss.lengthLabel ?? "";
            s.WidthLabel = uss.widthLabel ?? "";
            s.HeightLabel = uss.heightLabel ?? "";
            s.PutAwayByTransport = uss.putAwayByTransport;
            s.InboundCapacity = Mathf.Max(1, uss.inboundCapacity);
            s.InboundPerIoNode = uss.inboundPerIoNode;
            config.Set("reserveExit", uss.reserveExit);
            s.PublishTo = uss.publishTo != null ? uss.publishTo.ListName : null;
            s.CallerLabel = uss.callerLabel?.Trim() ?? "";
            s.ReleaseAfterDwell = uss.releaseAfterDwell;
            s.MinimumDwellTime = Mathf.Max(0f, uss.minimumDwellTime).AsTyped();

            s.IoNodes = new List<StorageIoNodeSettings>();
            if (uss.ioNodes != null)
                foreach (var io in uss.ioNodes)
                    if (io != null && io.node != null)
                        s.IoNodes.Add(StorageIoNodeSettings.Of(io.node.NodeId, string.IsNullOrWhiteSpace(io.side) ? null : io.side.Trim()));
            s.IoSideLabel = uss.ioSideLabel ?? "";
            s.DeliverToLane = uss.deliverToLane;
            s.PlacementScore = string.IsNullOrWhiteSpace(uss.placementScore) ? null : uss.placementScore.Trim();
            s.RetrievalScore = string.IsNullOrWhiteSpace(uss.retrievalScore) ? null : uss.retrievalScore.Trim();
            s.ScorePulls = uss.scorePulls;
            s.PlacementFilter = string.IsNullOrWhiteSpace(uss.placementFilter) ? null : uss.placementFilter.Trim();
            s.LaneLabels = null;
            if (uss.laneLabels != null)
                foreach (string f in uss.laneLabels)
                    if (!string.IsNullOrWhiteSpace(f)) (s.LaneLabels ?? (s.LaneLabels = new List<string>())).Add(f.Trim());
            s.WorkSequence = string.IsNullOrWhiteSpace(uss.workSequence) ? null : uss.workSequence.Trim();
            s.SequenceLabel = string.IsNullOrWhiteSpace(uss.sequenceLabel) ? SimuLean.Storage.StorageSystem.DefaultSequenceLabel : uss.sequenceLabel.Trim();
            s.DualCycle = uss.dualCycle;
            s.ApproachBeforeStart = uss.approachBeforeStart;
            s.LookAhead = Mathf.Max(0, uss.lookAhead);
            s.LookAheadFrom = null;
            if (uss.lookAheadFrom != null)
                foreach (var source in uss.lookAheadFrom)
                    if (source != null) (s.LookAheadFrom ?? (s.LookAheadFrom = new List<string>())).Add(source.name);

            s.LocationPolicy = uss.locationPolicy.ToString();
            if (uss.locationPolicy == StoragePolicyKind.DedicatedBySku)
                s.DedicatedSkuMappings = uss.GetDedicatedSkuPairs();

            StoragePolicyKind relocationKind;
            if (UnityStorageSystem.TryMapRelocation(uss.relocationPolicy, out relocationKind))
            {
                s.RelocationPolicy = relocationKind.ToString();
                if (relocationKind == StoragePolicyKind.DedicatedBySku)
                    s.DedicatedSkuMappings = uss.GetDedicatedSkuPairs();
            }

            // the stock at time 0: a data table of the model, by name (its snapshot is taken with the scene's tables)
            s.ContentsFrom = uss.contentsFrom != null ? uss.contentsFrom.TableName : null;
            s.ContentsLaneColumn = Column(uss.contentsLaneColumn, SimuLean.Storage.StorageContents.DefaultLaneColumn);
            s.ContentsPositionColumn = Column(uss.contentsPositionColumn, SimuLean.Storage.StorageContents.DefaultPositionColumn);
            s.ContentsTypeColumn = Column(uss.contentsTypeColumn, SimuLean.Storage.StorageContents.DefaultTypeColumn);
            s.ContentsLabelsColumn = Column(uss.contentsLabelsColumn, SimuLean.Storage.StorageContents.DefaultLabelsColumn);

            Transform reference = uss.referencePoint != null ? uss.referencePoint : uss.transform;
            s.RefX = reference.position.x;
            s.RefY = reference.position.y;
            s.RefZ = reference.position.z;
        }

        private static string Column(string name, string fallback) => string.IsNullOrWhiteSpace(name) ? fallback : name.Trim();
    }
}
