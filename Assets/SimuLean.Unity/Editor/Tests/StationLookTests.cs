using System.Collections.Generic;
using NUnit.Framework;
using SimuLean.Serialization;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The station look: a virtual step shows a floor marker instead of a model; none shows nothing.</summary>
    public class StationLookTests
    {
        [Test]
        public void TheOwnModelFollowsTheLookAfterAReloadAndAQueueKeepsItsPadSetting()
        {
            // the "hidden by the look" flag was not saved (after a reload, back to Model left the element
            // invisible), and a queue's showFootprint and the look both set the same renderers
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var own = go.GetComponent<Renderer>();
                var sm = go.AddComponent<StationModel>();
                sm.look = StationModel.Look.Virtual;
                sm.ApplyLook();
                Assert.IsFalse(own.enabled);
                Assert.IsTrue(new UnityEditor.SerializedObject(sm).FindProperty("hidOwn").boolValue,
                              "'hidden by the look' is saved with the scene (a reload keeps it)");
                sm.look = StationModel.Look.Model;
                sm.ApplyLook();
                Assert.IsTrue(own.enabled, "Model look: shown again");

                var q = go.AddComponent<UnityQueue>();
                q.showFootprint = false;
                q.ApplyFootprintVisibility();
                Assert.IsFalse(own.enabled, "a queue without its pad hides it");
                sm.ApplyLook();
                Assert.IsFalse(own.enabled, "the look keeps the queue's choice");
                sm.look = StationModel.Look.Virtual;
                sm.ApplyLook();
                q.showFootprint = true;
                q.ApplyFootprintVisibility();
                Assert.IsFalse(own.enabled, "editing the queue does not show the pad of a virtual station");
                sm.look = StationModel.Look.Model;
                sm.ApplyLook();
                Assert.IsTrue(own.enabled, "Model look and pad on: shown");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void AVirtualStationHidesItsModelAndShowsAMarkerThatIsNeverSaved()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = "Home test";
            try
            {
                var own = go.GetComponent<Renderer>();
                var sm = go.AddComponent<StationModel>();
                Assert.IsTrue(own.enabled);
                Assert.IsNull(sm.Marker, "Model look: no marker");

                sm.look = StationModel.Look.Virtual;
                sm.virtualCaption = "At home";
                sm.ApplyLook();
                Assert.IsFalse(own.enabled, "the element's own model is hidden");
                Assert.IsNotNull(sm.Marker, "a marker on the floor");
                Assert.AreEqual(HideFlags.DontSave, sm.Marker.gameObject.hideFlags & HideFlags.DontSave, "the marker is never saved");
                Assert.IsNotNull(sm.Marker.Find("Caption"), "with its caption");
                Assert.IsNull(sm.Chosen, "no model while virtual");

                sm.look = StationModel.Look.None;
                sm.ApplyLook();
                Assert.IsFalse(own.enabled);
                Assert.IsNull(sm.Marker, "none: nothing drawn");

                sm.look = StationModel.Look.Model;
                sm.ApplyLook();
                Assert.IsTrue(own.enabled, "back to the model: shown again");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void TheModelLookLeavesAHiddenPadHidden()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var own = go.GetComponent<Renderer>();
                own.enabled = false;   // e.g. a queue's pad switched off
                var sm = go.AddComponent<StationModel>();
                sm.ApplyLook();
                Assert.IsFalse(own.enabled);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void ThePickingStationModelGivesTheToteSPlaceAndTheBins()
        {
            // the Picking Station's own model (a pick-to-light workstation) instead of a work table
            var go = new GameObject("Pick");
            try
            {
                var ps = go.AddComponent<UnityPickingStation>();
                LibraryPresets.AddModel(go, ("PickingStation", "PickingStation/PickingStation.fbx"));
                Assert.IsNotNull(ps.itemPosition, "the container's place is bound to the model's Place_Occupant_Stand_0");
                Assert.AreEqual("Place_Occupant_Stand_0", ps.itemPosition.name);
                Assert.Less(ps.WorkPoint().z, 0f, "the tote's place is on the worktop, in front (-Z) of the bins");
                var bins = ps.Bins();
                Assert.AreEqual(12, bins.Count, "3 levels x 4 bins");
                foreach (var b in bins)
                {
                    Assert.Greater(b.position.z, 0f, "the bins are behind the worktop (+Z)");
                    Assert.Greater(b.position.y, ps.WorkPoint().y, "and above it");
                }
                Assert.Less(bins[0].position.x, bins[3].position.x, "left to right as seen from the front");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void SeveralOpenOrdersStandOnThePutWallCellsTheEngineGivesThem()
        {
            // a put wall: the engine keeps each open order on its cell; the view puts cell k on the model's StockSocket_k
            var go = new GameObject("PutWall");
            try
            {
                var view = go.AddComponent<UnityPickingStation>();
                LibraryPresets.AddModel(go, ("PickingStation", "PickingStation/PickingStation.fbx"));
                var bins = view.Bins();
                var f = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1), enableLogging: false);
                var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 100 };
                var ps = new ElementConfig("ps", "PickingStation", "ps");
                ps.Set("sourceContainers", true);
                ps.Set("openOrders", 12);
                c.Elements.Add(ps);
                f.BuildModel(c);
                var station = (PickingStation)f.GetElement("ps");
                f.StartModel();
                var orders = new List<Item>();
                for (int i = 0; i < 3; i++)
                {
                    var order = new Item(0);
                    order.SetLabelValue("pick_A", 1);   // no source container holds A: the orders stay open
                    Assert.IsTrue(station.Receive(order), "a free put-wall cell takes the order");
                    orders.Add(order);
                }
                for (int i = 0; i < 3; i++) Assert.AreEqual(i, station.PutWallCell(orders[i]), "the lowest free cell, in arrival order");
                for (int i = 0; i < 3; i++)
                    Assert.AreEqual(bins[i].position, view.PutWallPlace(station.PutWallCell(orders[i])), "cell k on StockSocket_k");
                Assert.Greater(view.PutWallPlace(bins.Count).y, view.WorkPoint().y, "a cell beyond the bins: above the station");
                Assert.IsFalse(view.SourcePlace(0, out _), "no SourceSocket in the library model: the sources stand in the bins");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void AGoodsToPersonModelDrawsTheSourceAtSourceSocketTheNextAtPreSourceAndTheOrdersOnTheirCells()
        {
            // a conveyor front row (flow +X): PUT A = StockSocket_0, the PICK place SourceSocket, PreSource, PUT B = StockSocket_1;
            // the sources stand on SourceSocket / PreSource and the bins are the open orders' cells only
            var go = new GameObject("G2P");
            var made = new List<GameObject>();
            try
            {
                foreach (var (name, x) in new[] { ("StockSocket_0", 1.2f), ("SourceSocket", 0.4f), ("PreSource", -0.4f), ("StockSocket_1", -1.2f) })
                {
                    var s = new GameObject(name).transform;
                    s.SetParent(go.transform, false);
                    s.localPosition = new Vector3(x, 0.8f, 0f);
                }
                var view = go.AddComponent<UnityPickingStation>();
                view.sourceContainers = true;
                view.stockCapacity = 3;   // room for a third source: the two presented are not sent back for the line they lack
                view.openOrders = 2;
                view.cellLabel = "side";
                var model = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1), false, ElementHandlerRegistry.CreateDefault(), _ => view);
                model.BuildModel(new SimulationConfig { Elements = { SceneExtractor.ExtractElement(view) } });
                var station = (PickingStation)model.Find("G2P");
                Assert.AreEqual("side", station.CellLabel, "the cell label is extracted and built");
                view.Bind(station);
                station.Start();

                GameObject Box(string name)
                {
                    var b = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    b.name = name;
                    b.transform.localScale = new Vector3(0.6f, 0.3f, 0.4f);
                    made.Add(b);
                    return b;
                }
                var sources = new List<Item>();
                foreach (var sku in new[] { "A", "B" })
                {
                    var src = new Item(0) { vItem = Box("Source" + sku) };
                    src.SetLabelValue("stock_" + sku, 5);
                    Assert.IsTrue(station.GetStockPort().Receive(src), "a source presented");
                    sources.Add(src);
                }
                var orders = new List<Item>();
                foreach (int side in new[] { 1, 0 })
                {
                    var order = new Item(0) { vItem = Box("Order" + side) };
                    order.SetLabelValue("pick_C", 1);   // no source holds C: the orders stay open
                    order.SetLabelValue("side", side);
                    Assert.IsTrue(station.Receive(order), "the cell it names is free");
                    orders.Add(order);
                }
                Assert.AreEqual(1, station.PutWallCell(orders[0]), "side 1 on cell 1");
                Assert.AreEqual(0, station.PutWallCell(orders[1]), "side 0 on cell 0");

                typeof(UnityPickingStation).GetMethod("LateUpdate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(view, null);

                float X(Item it) => ((GameObject)it.vItem).transform.position.x;
                Assert.AreEqual(0.4f, X(sources[0]), 1e-3f, "the first source on SourceSocket");
                Assert.AreEqual(-0.4f, X(sources[1]), 1e-3f, "the next on PreSource");
                Assert.AreEqual(-1.2f, X(orders[0]), 1e-3f, "the side-1 order on StockSocket_1");
                Assert.AreEqual(1.2f, X(orders[1]), 1e-3f, "the side-0 order on StockSocket_0");
                Assert.Greater(((GameObject)sources[0].vItem).transform.position.y, 0.8f, "standing on its place");
                Assert.IsNull(view.itemPosition, "no Place_Occupant_Stand_0 in this model");
                Assert.AreEqual(1.2f, view.JobPlace(orders[1]).x, 1e-3f, "an order closing stays on its own cell, not on the station's top");
                Assert.AreEqual(-1.2f, view.JobPlace(orders[0]).x, 1e-3f, "each on its own");
            }
            finally
            {
                foreach (var m in made) if (m != null) Object.DestroyImmediate(m);
                Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void CellLightsShowThePutTargetWhileItsLineRunsAndTheCompleteOrderAfterwards()
        {
            // a goods-to-person model with two cells and their lights (PutLight_k, CompleteLight_k): hidden at bind, the put
            // light of the cell a line is picked into while it runs, the complete light while its complete order waits
            var go = new GameObject("G2P");
            try
            {
                foreach (var (name, x) in new[] { ("StockSocket_0", 1.2f), ("SourceSocket", 0.4f), ("PreSource", -0.4f), ("StockSocket_1", -1.2f) })
                {
                    var s = new GameObject(name).transform;
                    s.SetParent(go.transform, false);
                    s.localPosition = new Vector3(x, 0.8f, 0f);
                }
                var lights = new Dictionary<string, Renderer>();
                foreach (var name in new[] { "PutLight_0", "PutLight_1", "CompleteLight_0", "CompleteLight_1" })
                {
                    var l = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    l.name = name;
                    l.transform.SetParent(go.transform, false);
                    lights[name] = l.GetComponent<Renderer>();
                }
                var view = go.AddComponent<UnityPickingStation>();
                view.sourceContainers = true;
                view.stockCapacity = 2;
                view.openOrders = 2;
                view.cellLabel = "side";
                view.lineTime = new RandomProcessConfig { constantValue = 5 };
                view.delayStrategy = new RandomProcessConfig { constantValue = 10 };
                view.cellLights = true;
                var clock = new SimClock(1);
                var model = new SimuLean.Headless.HeadlessModelFactory(clock, false, ElementHandlerRegistry.CreateDefault(), _ => view);
                model.BuildModel(new SimulationConfig { Elements = { SceneExtractor.ExtractElement(view) } });
                var station = (PickingStation)model.Find("G2P");
                view.Bind(station);
                station.Start();
                bool Shown(string name) => lights[name].enabled;
                Assert.IsFalse(Shown("PutLight_0") || Shown("PutLight_1") || Shown("CompleteLight_0") || Shown("CompleteLight_1"),
                               "every cell light hidden at bind");

                var src = new Item(0);
                src.SetLabelValue("stock_A", 5);
                Assert.IsTrue(station.GetStockPort().Receive(src), "a source presented");
                var order = new Item(0);
                order.SetLabelValue("pick_A", 1);
                order.SetLabelValue("side", 1);
                Assert.IsTrue(station.Receive(order), "the order enters cell 1");
                var lateUpdate = typeof(UnityPickingStation).GetMethod("LateUpdate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                lateUpdate.Invoke(view, null);
                Assert.AreEqual(1, station.PutTargetCell, "its line runs: cell 1 is the put target");
                Assert.IsTrue(Shown("PutLight_1") && view.CellLightShown(1, false), "the put light of cell 1 while its line runs");
                Assert.IsFalse(Shown("PutLight_0") || Shown("CompleteLight_1"), "no other light");

                clock.AdvanceClock(7);   // the line ended at 5; the order closes 5-15 on its cell
                lateUpdate.Invoke(view, null);
                Assert.IsFalse(Shown("PutLight_1"), "the put light off once the line ends");
                Assert.IsTrue(Shown("CompleteLight_1") && view.CellLightShown(1, true), "the complete light while the complete order is there");
                Assert.IsFalse(Shown("CompleteLight_0"), "cell 0 holds no order");

                view.ClearViews();
                Assert.IsTrue(Shown("PutLight_0") && Shown("PutLight_1") && Shown("CompleteLight_0") && Shown("CompleteLight_1"),
                              "the model as authored once the run is cleared");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void CellLightsOffLeaveTheModelAsAuthored()
        {
            var go = new GameObject("PS");
            try
            {
                var l = GameObject.CreatePrimitive(PrimitiveType.Cube);
                l.name = "PutLight_0";
                l.transform.SetParent(go.transform, false);
                var view = go.AddComponent<UnityPickingStation>();
                view.sourceContainers = true;
                var model = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1), false, ElementHandlerRegistry.CreateDefault(), _ => view);
                model.BuildModel(new SimulationConfig { Elements = { SceneExtractor.ExtractElement(view) } });
                var station = (PickingStation)model.Find("PS");
                view.Bind(station);
                station.Start();
                Assert.IsFalse(view.cellLights, "off by default");
                Assert.IsTrue(l.GetComponent<Renderer>().enabled, "the light stays as the model has it");
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
