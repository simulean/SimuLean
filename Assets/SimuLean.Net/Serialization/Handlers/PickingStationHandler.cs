using System;
using System.Collections.Generic;
using SimuLean;
using SimuLean.Data;

namespace SimuLean.Serialization
{
    /// <summary>
    /// Extraction + headless build for <see cref="PickingStation"/>
    /// (<see cref="PickingStation"/> wrapper).
    ///
    /// Wiring model (mirrors the wrapper's <c>ConnectSim</c>):
    ///  - Container/order input and picked-container output are the standard
    ///    <c>nextElements</c> "General" connections handled centrally.
    ///  - Stock feeds are emitted as <c>"StockInput"</c> connections
    ///    (source → this station's <see cref="SkuStockPort"/>).
    ///  - The returns destination is emitted as a <c>"ReturnsOutput"</c>
    ///    connection (this station's <see cref="ReturnsPort"/> → destination).
    ///
    /// The pick-list source chain (data table → container labels → static) is rebuilt
    /// from serialized flags; a container a source has no list for falls back to the next.
    /// </summary>
    internal sealed class PickingStationHandler : ElementHandlerBase
    {
        public override string TypeName => "PickingStation";

        // a material feed delivers to its SKU stock; its returns leave by their own port
        internal override SkuStockPort StockPort(Element element) => ((PickingStation)element).GetStockPort();
        internal override Element ReturnsPort(Element element) => ((PickingStation)element).GetReturnsPort();

        // the order containers leave by a plain link when its team carries only the source containers (transportOrders off)
        internal override bool OutputByTransport(ElementConfig config) => config.SettingsAs<PickingStationSettings>().TransportOrders;

        // its lines take the process resources (lineResources): the use must exist and give them back after each line
        internal override void ConfigureProcessUse(Element element, ElementConfig config,
            IReadOnlyDictionary<string, SimuLean.Resources.ResourceDispatcher> teams, SimuLean.Resources.StationResources use)
        {
            var s = config.SettingsAs<PickingStationSettings>();
            if (!s.LineResources) return;
            if (!s.SourceContainers)
                throw new FormatException($"Picking Station '{config.Name}': lineResources gives each order line the process resources, " +
                                          "but it picks lines from source containers only: set sourceContainers, or switch lineResources off.");
            if (use == null)
                throw new FormatException($"Picking Station '{config.Name}': lineResources gives each order line the process resources, " +
                                          "but it has none: set processBy.team (the operator's team), or switch lineResources off.");
            if (use.Release == SimuLean.Resources.ProcessRelease.AtElement)
                throw new FormatException($"Picking Station '{config.Name}': with lineResources each line releases its resources when it " +
                                          "ends; processBy.release = AtElement would send them on with the order: use EndOfProcess or ItemLeaves.");
            if (use.HoldFor != null)
                throw new FormatException($"Picking Station '{config.Name}': with lineResources each line holds its resources for its turn " +
                                          "and pick; processBy.holdFor gives them a time of their own: remove it, or switch lineResources off.");
        }

        // ── build ────────────────────────────────────────────────────────────

        public override Element Build(ElementConfig config, SimClock clock, IVElement vElement)
        {
            var s = config.SettingsAs<PickingStationSettings>();
            IRandomSampler delay = ElementBuildHelpers.BuildRandomProcess(s.DelayStrategy, config.Name, "delayStrategy", clock);
            int stockCapacity    = s.StockCapacity;
            IPickListSource pick = BuildPickListSource(config, s, clock);
            if (s.OpenOrders < 1)
                throw new FormatException($"Picking Station '{config.Name}': openOrders is {s.OpenOrders}; it is at least 1 (the orders held open at once).");
            // kitting from stock items draws the whole list at once and returns the rest after each container (the stock
            // brought for the other open orders would go back): several open orders pick from source containers only
            if (s.OpenOrders > 1 && !s.SourceContainers)
                throw new FormatException($"Picking Station '{config.Name}': openOrders {s.OpenOrders} holds several orders open " +
                                          "while it picks from source containers: set sourceContainers, or openOrders 1.");

            var station = new PickingStation(
                name:           config.Name,
                simClock:       clock,
                delayStrategy:  delay,
                pickListSource: pick,
                stockCapacity:  stockCapacity,
                stockStrategy:  null,
                vElement:       vElement)
            {
                ReturnLeftovers = s.ReturnLeftovers,
                SourceContainers = s.SourceContainers,
                StockLabelPrefix = s.StockLabelPrefix ?? PickingStation.DefaultStockLabelPrefix,
                FaceLabel = s.FaceLabel ?? PickingStation.DefaultFaceLabel,
                FaceLabelPrefix = s.FaceLabelPrefix ?? PickingStation.DefaultFaceLabelPrefix,
                Faces = Math.Max(1, s.Faces),
                FaceTurnTime = Math.Max(0, s.FaceTurnTime),
                FaceTurnBaseTime = Math.Max(0, s.FaceTurnBaseTime),
                // its own stream (owner, "lineTime"): the other samplers' streams are unchanged
                LineTime = ElementBuildHelpers.SamplerOf(s.LineTime, clock, config.Name, "lineTime", "lineTime"),
                OpenOrders = s.OpenOrders,
                OpenOrderRule = s.OpenOrderRule,
                CellLabel = string.IsNullOrWhiteSpace(s.CellLabel) ? null : s.CellLabel.Trim(),
                SubItemStock = s.SubItemStock,
                LineResources = s.LineResources,
            };
            // its returns port routes among the returns destinations (one link to them all)
            if (s.ReturnsStrategy?.StrategyType != null)
                station.GetReturnsPort().SetOutputStrategy(ElementBuildHelpers.BuildOutputStrategy(s.ReturnsStrategy, config.Name, s, "returnsStrategy"));
            return station;
        }

        private static IPickListSource BuildPickListSource(ElementConfig config, PickingStationSettings s, SimClock clock)
        {
            var chain = new List<IPickListSource>();

            // a data table of the model: indexed once from the run's snapshot, never queried during the run
            string pickTable = s.PickTable ?? "";
            if (!string.IsNullOrWhiteSpace(pickTable))
            {
                if (!clock.Context.Data.TryGet(pickTable, out var table))
                    throw new FormatException($"Picking Station '{config.Name}': no data table '{pickTable}' in the model " +
                                              $"(tables: {(clock.Context.Data.Count == 0 ? "none" : string.Join(", ", clock.Context.Data.Names))}).");
                string key = s.KeyColumn ?? "";
                chain.Add(new TablePickListSource(table, s.SkuColumn ?? "sku", s.QtyColumn ?? "qty",
                                                  string.IsNullOrEmpty(key) ? null : key, s.ContainerKeyLabel ?? "order_id"));
            }

            if (s.UseContainerLabels)
                chain.Add(new LabelPickListSource(s.LabelPrefix ?? "pick_"));

            var staticDict = new Dictionary<string, int>();
            foreach (var e in s.StaticPickList ?? new List<PickListEntrySettings>())
                if (e != null && !string.IsNullOrEmpty(e.Sku) && e.Qty > 0)
                    staticDict[e.Sku] = e.Qty;
            chain.Add(new StaticPickListSource(staticDict));

            return new CompositePickListSource(chain.ToArray());
        }
    }
}
