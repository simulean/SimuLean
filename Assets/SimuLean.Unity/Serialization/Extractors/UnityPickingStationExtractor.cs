using SimuLean.Data;
using SimuLean.Unity;
using SimuLean;
using System.Collections.Generic;
using System;
using UnityEngine;

namespace SimuLean.Serialization
{
    /// <summary>Extraction (Unity scene → <see cref="ElementConfig"/>) for <c>UnityPickingStation</c>; the headless build side is
    /// <c>PickingStationHandler</c> in the engine.</summary>
    internal sealed class UnityPickingStationExtractor : ElementExtractorBase
    {
        public override string TypeName => "PickingStation";

        public override void ExtractParameters(SElement element, ElementConfig config)
        {
            if (!(element is UnityPickingStation ps)) return;

            config.Set("stockCapacity", ps.stockCapacity);
            config.Set("returnLeftovers", ps.returnLeftovers);

            // goods-to-person: source containers, their stock and face labels, the turn and the line times
            config.Set("sourceContainers", ps.sourceContainers);
            if (ps.lineResources) config.Set("lineResources", true);   // the build checks source containers and its process resources
            if (ps.sourceContainers)
            {
                config.Set("stockLabelPrefix", ps.stockLabelPrefix ?? "");
                config.Set("faceLabel", ps.faceLabel ?? "");
                config.Set("faceLabelPrefix", ps.faceLabelPrefix ?? "");
                config.Set("faces", Mathf.Max(1, ps.faces));
                config.Set("faceTurnTime", Mathf.Max(0f, ps.faceTurnTime).AsTyped());
                config.Set("faceTurnBaseTime", Mathf.Max(0f, ps.faceTurnBaseTime).AsTyped());
                if (ps.lineTime != null) ExtractorHelpers.ExtractRandomProcessConfig(ps.lineTime, config, "lineTime");
                if (!ps.transportOrders) config.Set("transportOrders", false);
                if (ps.openOrders != 1)
                {
                    config.Set("openOrders", Mathf.Max(1, ps.openOrders));
                    config.Set("openOrderRule", ps.openOrderRule.ToString());
                    if (!string.IsNullOrWhiteSpace(ps.cellLabel)) config.Set("cellLabel", ps.cellLabel.Trim());
                }
                if (ps.holdCellUntil != null) config.Set("holdCellUntil", ps.holdCellUntil.name);   // the build checks it needs a put wall
                if (ps.subItemStock) config.Set("subItemStock", true);                if (ps.callAhead > 0)
                {
                    config.Set("callAhead", ps.callAhead);
                    if (ps.callOrdersAhead != 1) config.Set("callOrdersAhead", ps.callOrdersAhead);
                    if (ps.callFrom != null) config.Set("callFrom", ps.callFrom.ListName);
                    if (ps.callTo != null) config.Set("callTo", ps.callTo.name);
                    if (ps.waitingOrders != null) config.Set("waitingOrders", ps.waitingOrders.name);
                }
            }

            if (ps.delayStrategy != null)
                ExtractorHelpers.ExtractRandomProcessConfig(ps.delayStrategy, config, "delayStrategy");
            ps.setup?.Export(config);   // its setup (also the rule None); the crew's team in SceneExtractor
            config.Set("reserveExit", ps.reserveExit);
            // the routing among several returns destinations (one needs none)
            if (ps.returnsStrategy != null && ps.ReturnsDestinations().Count > 1)
                ExtractorHelpers.ExtractOutputStrategyConfig(ps.returnsStrategy, config, "returnsStrategy");

            // Pick-list source configuration (a data table first).
            if (ps.pickTable != null) config.Set("pickTable", ps.pickTable.TableName);
            config.Set("skuColumn", ps.skuColumn ?? "");
            config.Set("qtyColumn", ps.qtyColumn ?? "");
            config.Set("keyColumn", ps.keyColumn ?? "");
            config.Set("containerKeyLabel", ps.containerKeyLabel ?? "");
            config.Set("useContainerLabels", ps.useContainerLabels);
            config.Set("labelPrefix", ps.labelPrefix ?? "");

            // the static fallback list: typed records staticPickList[i] (sku, qty)
            var staticList = new List<PickListEntrySettings>();
            if (ps.staticPickList != null)
                foreach (var row in ps.staticPickList)
                    if (row != null && !string.IsNullOrEmpty(row.sku) && row.qty > 0)
                        staticList.Add(PickListEntrySettings.Of(row.sku, row.qty));
            config.SettingsAs<PickingStationSettings>().StaticPickList = staticList;
        }

        public override void ExtractConnections(SElement element, string elementId,
                                                List<ConnectionConfig> connections,
                                                Dictionary<SElement, string> ids)
        {
            if (!(element is UnityPickingStation ps)) return;

            if (ps.stockSources != null)
                foreach (var src in ps.stockSources)
                    if (src != null && ids.ContainsKey(src))
                        connections.Add(new ConnectionConfig(ids[src], elementId, "StockInput"));

            foreach (var dest in ps.ReturnsDestinations())
                if (ids.ContainsKey(dest))
                    connections.Add(new ConnectionConfig(elementId, ids[dest], "ReturnsOutput"));
        }
    }
}
