using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using SimuLean.Headless;
using SimuLean.Serialization;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The Core Separator as a scene: the inverse of a Combiner in batch mode — the parts a Combiner puts on
    /// each main item come back out of the separator, the main items through its <c>empties</c> port; Split extracts no
    /// port. The view's piece spots (<see cref="UnitySeparator.PieceSpots"/>) stand side by side, centred, then in rows;
    /// the library model (UnpackingStation) gives the work point and the pieces' place.
    /// </summary>
    public class SeparatorSceneTests
    {
        [Test]
        public void ASceneSeparatorUndoesACombinerInBatchMode()
        {
            using (var test = new TestScene("Model"))
            {
                var root = test.Root;
                T Make<T>(string n) where T : Component => test.Make<T>(n);
                RandomProcessConfig Constant(float v) => new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = v };
                var mains = Make<UnitySource>("Mains");
                mains.mode = SourceMode.InterArrival;
                mains.interArrivalDistribution = Constant(5);
                var parts = Make<UnitySource>("Parts");
                parts.mode = SourceMode.InterArrival;
                parts.interArrivalDistribution = Constant(2);
                var comb = Make<UnityCombiner>("Combiner");
                comb.requirements = new[] { 2 };
                comb.batchMode = true;
                comb.delayStrategy = Constant(1);
                comb.inputOrder = new List<SElement> { mains, parts };
                var sep = Make<UnitySeparator>("Separator");
                sep.useProcessTime = true;
                sep.processTime = Constant(1);
                var partsOut = Make<UnitySink>("PartsOut");
                var mainsOut = Make<UnitySink>("MainsOut");
                mains.nextElements = new List<SElement> { comb };
                parts.nextElements = new List<SElement> { comb };
                comb.nextElements = new List<SElement> { sep };
                sep.nextElements = new List<SElement> { partsOut };
                sep.emptiesDestination = mainsOut;

                SimulationConfig cfg = SceneExtractor.Extract(root).Config;
                Assert.IsTrue(cfg.Connections.Any(c => c.ConnectionType == "PortOutput" && c.Port == Separator.PortEmpties));
                Assert.IsEmpty(SimuLean.Optimization.ModelParameterCatalog.Undecided(cfg).ToList(), "every key decided");
                cfg.MaxSimulationTime = 200;
                var clock = new SimClock(1);
                var factory = new HeadlessModelFactory(clock);
                var elements = factory.BuildModel(cfg);
                factory.StartModel();
                clock.AdvanceClock(200);
                double outMains = elements.Values.Single(e => e.Name == "MainsOut").GetStatsInputCount();
                double outParts = elements.Values.Single(e => e.Name == "PartsOut").GetStatsInputCount();
                Assert.Greater(outMains, 30, "the main items come back through the empties port");
                Assert.AreEqual(2 * outMains, outParts, "two parts per main item");

                sep.mode = SeparatorMode.Split;
                cfg = SceneExtractor.Extract(root).Config;
                Assert.IsFalse(cfg.Connections.Any(c => c.ConnectionType == "PortOutput"), "Split: no empties port");
            }
        }

        // ── the view, on a scene model bound and stepped in edit mode ─────────

        // a source of boxes (its prefab a cube kept off under the root)
        private static UnitySource BoxSource(TestScene test, string name, float every)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name + "Box";
            box.transform.SetParent(test.Root.transform);
            box.transform.localScale = Vector3.one * 0.4f;
            box.SetActive(false);
            var src = test.Make<UnitySource>(name);
            src.mode = SourceMode.InterArrival;
            src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = every };
            src.itemPrefab = box;
            return src;
        }

        // the run's item views land in the active scene: whatever the test added at its root goes with it
        private static void RunViews(TestScene test, System.Action body)
        {
            var before = new HashSet<GameObject>(test.Root.scene.GetRootGameObjects());
            try { body(); }
            finally
            {
                foreach (var go in test.Root.scene.GetRootGameObjects())
                    if (!before.Contains(go)) Object.DestroyImmediate(go);
            }
        }

        // mains every 5 and parts every 2 → a combiner (batch, two parts) → the separator (1), its empties by `empties` (null:
        // through its next elements, with the parts, into the queue `exit` 10 m along +X)
        private static (UnitySeparator sep, UnityQueue exit) Unpacking(TestScene test, SElement empties = null)
        {
            var mains = BoxSource(test, "Mains", 5);
            var parts = BoxSource(test, "Parts", 2);
            var comb = test.Make<UnityCombiner>("Combiner");
            comb.requirements = new[] { 2 };
            comb.batchMode = true;
            comb.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 1 };
            comb.inputOrder = new List<SElement> { mains, parts };
            comb.transform.position = new Vector3(-6f, 0f, 0f);
            var sep = test.Make<UnitySeparator>("Separator");
            sep.useProcessTime = true;
            sep.processTime = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 1 };
            var exit = test.Make<UnityQueue>("Exit");
            exit.capacity = 1000;
            exit.transform.position = new Vector3(10f, 0f, 0f);
            mains.nextElements = new List<SElement> { comb };
            parts.nextElements = new List<SElement> { comb };
            comb.nextElements = new List<SElement> { sep };
            sep.nextElements = new List<SElement> { exit };
            sep.emptiesDestination = empties;
            return (sep, exit);
        }

        private static float Flat(Vector3 a, Vector3 b) => Vector2.Distance(new Vector2(a.x, a.z), new Vector2(b.x, b.z));

        [Test]
        public void AnEmptyContainerSentToTheNextElementStaysWhereTheReceivingQueuePutIt()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                RunViews(test, () =>
                {
                    var (sep, exit) = Unpacking(test);
                    var clock = new SimClock(1);
                    var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                    int emptied = 0;
                    var misplaced = new List<string>();
                    // after the view's own handler (bound first): the container has entered the queue by now
                    sep.Separator.CarrierEmptied += (s, c) =>
                    {
                        emptied++;
                        if (!(c.vItem is GameObject go) || go == null) misplaced.Add($"#{c.GetId()} has no visual");
                        else if (Flat(go.transform.position, sep.SlotWorld(0)) < 3f) misplaced.Add($"#{c.GetId()} at {go.transform.position}");
                    };
                    model.StartModel();
                    clock.AdvanceClock(60);
                    Assert.Greater(emptied, 5, "containers emptied into the queue");
                    Assert.IsEmpty(misplaced, "an empty container that went into the queue is drawn by the queue, not on the separator's slot");
                    foreach (var it in exit.GetElement().StatsCollector.ItemsInside)
                    {
                        var g = it.vItem as GameObject;
                        Assert.IsTrue(g != null, $"#{it.GetId()} in the queue keeps its visual");
                        Assert.Greater(Flat(g.transform.position, sep.SlotWorld(0)), 3f, $"#{it.GetId()} is in the queue's layout");
                    }
                });
            }
        }

        [Test]
        public void EmptyContainersWaitingAtTheEmptiesPortStandPastTheSlotsVisible()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                RunViews(test, () =>
                {
                    var washer = test.Make<UnityMultiServer>("Washer");
                    washer.capacity = 1;
                    washer.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 1000 };
                    washer.transform.position = new Vector3(0f, 0f, 8f);
                    var (sep, _) = Unpacking(test, washer);
                    var clock = new SimClock(1);
                    var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                    model.StartModel();
                    clock.AdvanceClock(40);
                    var waiting = sep.Separator.EmptiesPort.Pending.ToList();
                    Assert.GreaterOrEqual(waiting.Count, 2, "the washer takes one: the next empties wait at the port");
                    for (int k = 0; k < waiting.Count; k++)
                    {
                        var go = waiting[k].vItem as GameObject;
                        Assert.IsNotNull(go, "a waiting container keeps its visual");
                        Assert.Less(Flat(go.transform.position, sep.EmptiesWorld(k)), 1e-3f, $"empty #{k} on its spot past the slots");
                        Assert.Greater(Flat(go.transform.position, sep.SlotWorld(0)), 1f, "not where the next container is unpacked");
                    }
                });
            }
        }

        [Test]
        public void SplitCopiesOfLaterItemsStandAtTheSameHeightsAsTheFirstItemsCopies()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                RunViews(test, () =>
                {
                    var src = BoxSource(test, "Boxes", 5);
                    var sep = test.Make<UnitySeparator>("Separator");
                    sep.mode = SeparatorMode.Split;
                    sep.splitQuantity = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 3 };
                    var sink = test.Make<UnitySink>("Out");
                    sink.transform.position = new Vector3(10f, 0f, 0f);
                    src.nextElements = new List<SElement> { sep };
                    sep.nextElements = new List<SElement> { sink };
                    var clock = new SimClock(1);
                    var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                    // per item split, the copies' heights above it, in the order made (after the view's own handler: drawn)
                    var splits = new List<List<float>>();
                    Item current = null;
                    sep.Separator.ItemSplit += (s, original, copy) =>
                    {
                        if (original != current) { current = original; splits.Add(new List<float>()); }
                        var g = original.vItem as GameObject;
                        var c = copy.vItem as GameObject;
                        Assert.IsTrue(g != null && c != null, "the original and its copy have visuals");
                        splits[splits.Count - 1].Add(c.transform.position.y - g.transform.position.y);
                    };
                    model.StartModel();
                    clock.AdvanceClock(60);
                    Assert.GreaterOrEqual(splits.Count, 5, "several items split one after another");
                    var first = splits[0];
                    Assert.AreEqual(2, first.Count, "two copies per item (three items out of each)");
                    Assert.Greater(first[0], 0f, "the first copy stands on the item");
                    Assert.Greater(first[1], first[0], "the second copy on the first");
                    for (int i = 1; i < splits.Count; i++)
                        for (int k = 0; k < first.Count; k++)
                            Assert.AreEqual(first[k], splits[i][k], 1e-4f,
                                $"copy {k + 1} of item {i + 1} stands as high as the first item's (heights never add up over the run)");
                });
            }
        }

        [Test]
        public void SplitCopiesWaitingAfterTheItemLeftStandStackedOnItsSlot()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                RunViews(test, () =>
                {
                    var src = BoxSource(test, "Boxes", 5);
                    var sep = test.Make<UnitySeparator>("Separator");
                    sep.mode = SeparatorMode.Split;
                    sep.splitQuantity = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 3 };
                    var busy = test.Make<UnityMultiServer>("Busy");
                    busy.capacity = 1;
                    busy.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 1000 };
                    busy.transform.position = new Vector3(10f, 0f, 0f);
                    src.nextElements = new List<SElement> { sep };
                    sep.nextElements = new List<SElement> { busy };
                    var clock = new SimClock(1);
                    var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                    model.StartModel();
                    clock.AdvanceClock(20);
                    var waiting = sep.Separator.HeldPieces.ToList();
                    Assert.AreEqual(2, waiting.Count, "the item went on, its two copies wait (downstream full)");
                    for (int k = 0; k < waiting.Count; k++)
                    {
                        var go = waiting[k].vItem as GameObject;
                        Assert.IsNotNull(go, "a waiting copy keeps its visual");
                        float bottom = go.transform.position.y - ItemVisuals.PivotHeight(go);
                        float expected = sep.SlotWorld(0).y + UnitySeparator.CopyHeight(ItemVisuals.SizeOf(go).y, k);
                        Assert.AreEqual(expected, bottom, 1e-3f, $"copy {k + 1} stands on the slot, stacked in order, not on the air");
                        Assert.Less(Flat(go.transform.position, sep.SlotWorld(0)), 1e-3f, "on the item's slot");
                    }
                });
            }
        }

        [Test]
        public void ASplitItemThatLeftAheadOfItsCopiesIsNotPulledBackWhenTheNextItemArrives()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                RunViews(test, () =>
                {
                    var src = BoxSource(test, "Boxes", 5);
                    var sep = test.Make<UnitySeparator>("Separator");
                    sep.mode = SeparatorMode.Split;
                    sep.capacity = 2;
                    sep.splitQuantity = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 3 };
                    // a queue that places what enters at once (a server's view would only in LateUpdate) and keeps it
                    var busy = test.Make<UnityQueue>("Busy");
                    busy.capacity = 1;
                    busy.transform.position = new Vector3(10f, 0f, 0f);
                    src.nextElements = new List<SElement> { sep };
                    sep.nextElements = new List<SElement> { busy };
                    var clock = new SimClock(1);
                    var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                    model.StartModel();
                    clock.AdvanceClock(12);   // the first item arrived and went on at 5 (its copies wait), the second arrived at 10
                    var items = sep.Separator.Items.ToList();
                    Assert.AreEqual(2, items.Count, "the first item (listed while its copies wait) and the second: " +
                                    $"items {string.Join(", ", items.Select(i => i.Name + "#" + i.GetId()))}, copies waiting {sep.Separator.HeldPieces.Count()}, " +
                                    $"places used {sep.Separator.PlacesUsed} of {sep.Separator.Capacity}, Busy holds {busy.GetElement().GetQueueLength()}, " +
                                    $"source out {src.GetElement().StatsCollector.TotalOutput}");
                    var first = items[0].vItem as GameObject;
                    var second = items[1].vItem as GameObject;
                    Assert.IsTrue(first != null && second != null, "both keep their visuals");
                    Assert.Greater(Flat(first.transform.position, sep.SlotWorld(0)), 3f,
                                   "the item that went on stays where its receiver put it, not back on the separator's slot");
                    Assert.Less(Flat(second.transform.position, sep.SlotWorld(1)), 1e-3f,
                                "the next item takes the next slot (the first keeps the waiting copies)");
                });
            }
        }

        // the world bounds of an item's visual (its renderers)
        private static Bounds BoundsOf(GameObject go)
        {
            var rends = go.GetComponentsInChildren<Renderer>();
            Bounds b = rends[0].bounds;
            for (int k = 1; k < rends.Length; k++) b.Encapsulate(rends[k].bounds);
            return b;
        }

        [Test]
        public void TheItemsAndSplitCopiesASeparatorDrawsNeverOverlap()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                RunViews(test, () =>
                {
                    // two places, items every 1, three out of each and a server taking one every 1: an item is split
                    // while the next waits, and items leave ahead of their copies
                    var src = BoxSource(test, "Boxes", 1);
                    var sep = test.Make<UnitySeparator>("Separator");
                    sep.mode = SeparatorMode.Split;
                    sep.capacity = 2;
                    sep.splitQuantity = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 3 };
                    var server = test.Make<UnityMultiServer>("Server");
                    server.capacity = 1;
                    server.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 1 };
                    server.transform.position = new Vector3(10f, 0f, 0f);
                    var sink = test.Make<UnitySink>("Out");
                    sink.transform.position = new Vector3(14f, 0f, 0f);
                    src.nextElements = new List<SElement> { sep };
                    sep.nextElements = new List<SElement> { server };
                    server.nextElements = new List<SElement> { sink };
                    var clock = new SimClock(1);
                    var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                    var gone = new HashSet<Item>();
                    sep.Separator.PieceReleased += (s, from, p) => { if (p == from) gone.Add(p); };
                    model.StartModel();
                    var overlaps = new List<string>();
                    int samplesWithCopies = 0;
                    for (double t = 0.25; t <= 30 && overlaps.Count < 5; t += 0.5)
                    {
                        clock.AdvanceClock(t);
                        // what the separator draws: the items it holds (not those gone on ahead of their copies), the copies
                        // waiting and a ready piece
                        var drawn = new List<(string name, GameObject go)>();
                        foreach (var it in sep.Separator.Items)
                            if (!gone.Contains(it) && it.vItem is GameObject g && g != null) drawn.Add(("item #" + it.GetId(), g));
                        int copies = 0;
                        foreach (var p in sep.Separator.HeldPieces)
                            if (p.vItem is GameObject g && g != null) { drawn.Add(("copy #" + p.GetId(), g)); copies++; }
                        if (sep.Separator.ReadyPiece?.vItem is GameObject r && r != null) drawn.Add(("ready piece", r));
                        if (copies > 0) samplesWithCopies++;
                        for (int a = 0; a < drawn.Count; a++)
                            for (int b = a + 1; b < drawn.Count; b++)
                            {
                                Bounds ba = BoundsOf(drawn[a].go), bb = BoundsOf(drawn[b].go);
                                Vector3 lo = Vector3.Max(ba.min, bb.min), hi = Vector3.Min(ba.max, bb.max);
                                if (hi.x - lo.x > 0.01f && hi.y - lo.y > 0.01f && hi.z - lo.z > 0.01f)
                                    overlaps.Add($"t={t}: {drawn[a].name} and {drawn[b].name} overlap {hi - lo}");
                            }
                    }
                    Assert.Greater(samplesWithCopies, 10, "copies waited at the separator");
                    Assert.IsEmpty(overlaps, "each item and copy the separator draws stands on its own place");
                });
            }
        }

        [Test]
        public void AProcessTeamSetOnASeparatorIsWarnedAsIgnored()
        {
            using (var test = new TestScene("Model"))
            {
                var src = BoxSource(test, "Boxes", 5);   // a valid source: only the separator's warning is logged
                var sep = test.Make<UnitySeparator>("Separator");
                var sink = test.Make<UnitySink>("Out");
                var crew = test.Make<UnityResourceTeam>("Crew");
                src.nextElements = new List<SElement> { sep };
                sep.nextElements = new List<SElement> { sink };
                sep.processBy = new ProcessResourceUse { team = crew };
                LogAssert.Expect(LogType.Warning, new Regex("'Separator': processBy is set, but .* it is ignored"));
                SimulationConfig cfg = SceneExtractor.Extract(test.Root).Config;
                var ec = cfg.Elements.Single(e => e.Name == "Separator");
                Assert.IsFalse(ec.Has("processBy.team"), "the Separator exports no process team");
            }
        }

        [Test]
        public void PieceSpotsStandSideBySideCentredThenInRows()
        {
            var sizes = new List<Vector3> { Vector3.one, Vector3.one, Vector3.one };
            var row = UnitySeparator.PieceSpots(new Vector2(4f, 1f), sizes);
            Assert.AreEqual(0f, row[1].x, 1e-4f, "centred");
            Assert.AreEqual(-row[0].x, row[2].x, 1e-4f);
            Assert.Greater(row[2].x - row[1].x, 1f - 1e-4f, "side by side, not overlapping");
            Assert.IsTrue(row.All(p => Mathf.Abs(p.z - row[0].z) < 1e-4f && Mathf.Abs(p.y) < 1e-4f), "one row on the area");
            var rows = UnitySeparator.PieceSpots(new Vector2(2.5f, 3f), sizes);
            Assert.Greater(Mathf.Abs(rows[2].z - rows[0].z), 1f - 1e-4f, "the third one in a second row: the area is 2.5 wide");
        }

        [Test]
        public void TheUnpackingStationModelGivesTheWorkPointAndThePiecesPlace()
        {
            var go = new GameObject("Sep");
            try
            {
                var sep = go.AddComponent<UnitySeparator>();
                LibraryPresets.AddModel(go, ("UnpackingStation", "UnpackingStation/UnpackingStation.fbx"));
                Assert.IsNotNull(sep.itemPosition, "the work point is bound to the model's Place_Occupant_Stand_0");
                Assert.AreEqual("Place_Occupant_Stand_0", sep.itemPosition.name);
                Assert.Less(sep.SlotWorld(0).x, 0f, "the container stands on the roller section, on the in side (-X)");
                Assert.Greater(sep.SlotWorld(0).y, 0.5f, "at working height");
                var pieces = sep.PiecesAt();
                Assert.IsNotNull(pieces, "the model's PiecesSocket");
                Assert.Greater(pieces.position.x, 0f, "the pieces wait on the worktop, on the out side (+X)");
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
