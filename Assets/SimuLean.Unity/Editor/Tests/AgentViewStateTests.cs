using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Serialization;
using UnityEngine;
using Footprint = SimuLean.Unity.Editor.ModelLayout.Footprint;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// What the views show, as data: the view-state accessors of the views (<see cref="IViewState"/>: a queue's layout, a
    /// multi-server's slots, a combiner's assemblies, a team's members) on a scene model bound and stepped in edit mode, the
    /// anomaly checks of <see cref="ViewStateCheck"/> on constructed states, the samples of a check over a span, and the
    /// arguments of <c>simulean_capture at=</c> / <c>simulean_model section=view</c> (refused before anything enters Play).
    /// </summary>
    public class AgentViewStateTests
    {
        // ── the accessors, on a bound model stepped in edit mode ─────────────

        // a source of boxes every second (its prefab a cube kept off under the root)
        private static UnitySource Source(TestScene test, string name)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name + "Box";
            box.transform.SetParent(test.Root.transform);
            box.transform.localScale = Vector3.one * 0.4f;
            box.SetActive(false);
            var src = test.Make<UnitySource>(name);
            src.mode = SourceMode.InterArrival;
            src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 1f };
            src.itemPrefab = box;
            return src;
        }

        // the run's item and member views land in the active scene (the Test Runner's untitled one when it runs in one):
        // whatever the test added at its root goes with it
        private static void Run(TestScene test, Action body)
        {
            var before = new HashSet<GameObject>(test.Root.scene.GetRootGameObjects());
            try { body(); }
            finally
            {
                foreach (var go in test.Root.scene.GetRootGameObjects())
                    if (!before.Contains(go)) Object.DestroyImmediate(go);
            }
        }

        private static ViewState Describe(IViewState view)
        {
            var state = new ViewState();
            view.DescribeView(state);
            return state;
        }

        [Test]
        public void AQueueAndAMultiServerSayHowTheyDrawTheirItems()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                Run(test, () =>
                {
                    var src = Source(test, "Src");
                    var queue = test.Make<UnityQueue>("Q");
                    queue.capacity = 100;
                    var server = test.Make<UnityMultiServer>("Server");
                    server.capacity = 2;
                    server.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 1000f };
                    server.transform.position = new Vector3(4f, 0f, 0f);
                    src.nextElements = new List<SElement> { queue };
                    queue.nextElements = new List<SElement> { server };

                    var clock = new SimClock(1);
                    var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                    model.StartModel();
                    clock.AdvanceClock(10.5);

                    // the link layer's items inside, each with its visual
                    var inQueue = queue.GetElement().StatsCollector.ItemsInside.ToList();
                    var inServer = server.GetElement().StatsCollector.ItemsInside.ToList();
                    Assert.AreEqual(2, inServer.Count, "the server holds two (its capacity)");
                    Assert.AreEqual(8, inQueue.Count, "the others wait in the queue");
                    foreach (var item in inQueue.Concat(inServer))
                    {
                        var v = ViewStateCheck.ItemOf(item, "Q");
                        Assert.IsNotNull(v.Visual, $"{v.Name} has a visual");
                        Assert.IsTrue(v.Shown, $"{v.Name} is shown");
                        StringAssert.Contains("#" + item.GetId(), v.Name, "named by type and id");
                    }

                    var q = Describe(queue);
                    Assert.AreEqual("Grid", q.Get("layout"));
                    int perLayer = (int)q.Get("cellsPerLayer");
                    Assert.Greater(perLayer, 0, "a grid layer's cells for the items' size");
                    Assert.AreEqual((8 + perLayer - 1) / perLayer, q.Get("layers"), "the layers the eight items take");

                    var s = Describe(server);
                    Assert.AreEqual("2 in a row", s.Get("slots"));
                    Assert.AreEqual(1, s.Places.Count, "the work point (no output point)");
                    Assert.Greater(s.Places[0].radius, 0.5f, "the slots' reach from the items' size");
                });
            }
        }

        [Test]
        public void ACombinerSaysWhatEachAssemblyHasGathered()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                Run(test, () =>
                {
                    var main = Source(test, "Pallets");
                    main.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 100f };
                    var cases = Source(test, "Cases");
                    cases.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 2f };
                    var palletizer = test.Make<UnityCombiner>("Palletizer");
                    palletizer.requirements = new[] { 12 };
                    palletizer.componentLayout = UnityCombiner.ComponentLayout.OnLoad;
                    palletizer.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 5f };
                    main.nextElements = new List<SElement> { palletizer };
                    cases.nextElements = new List<SElement> { palletizer };
                    palletizer.inputOrder = new List<SElement> { main, cases };

                    var clock = new SimClock(1);
                    var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                    model.StartModel();
                    clock.AdvanceClock(110.5);   // the first pallet at 100, a case every 2: five cases on the second pallet's way

                    var view = Describe(palletizer);
                    Assert.AreEqual("OnLoad", view.Get("layout"));
                    var rows = (List<string>)view.Get("assemblies");
                    Assert.AreEqual(1, rows.Count, rows.FirstOrDefault());
                    StringAssert.Contains("main Item#", rows[0], "the main item named by type and id");
                    StringAssert.IsMatch(@"parts \d+/12", rows[0], "the cases gathered against the twelve the load needs");
                    Assert.IsTrue(view.Places.Count >= 1, "the work point is a place where items stand");
                });
            }
        }

        [Test]
        public void ATeamSaysWhereEachMemberStandsAndWhatItDoes()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                Run(test, () =>
                {
                    var crew = test.Make<UnityResourceTeam>("Crew");
                    crew.travel = TeamTravel.Straight;
                    crew.AddMembers(2);
                    crew.transform.position = new Vector3(0f, 0f, -3f);
                    var src = Source(test, "Src");
                    var press = test.Make<UnityMultiServer>("Press");
                    press.transform.position = new Vector3(5f, 0f, 0f);
                    press.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 1000f };
                    press.processBy = new ProcessResourceUse { team = crew };
                    src.nextElements = new List<SElement> { press };

                    var clock = new SimClock(1);
                    var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                    model.StartModel();
                    crew.OnRunStarted();   // the member views, as the clock spawns them in Play
                    clock.AdvanceClock(20);

                    var views = crew.MemberViews;
                    Assert.AreEqual(2, views.Count, "one view per member");
                    Assert.IsTrue(views.All(v => v != null), "each member drawn");
                    var state = Describe(crew);
                    Assert.AreEqual("Straight", state.Get("travel"));
                    Assert.AreEqual(2, state.Parts.Count);
                    foreach (var part in state.Parts)
                    {
                        Assert.AreEqual("member", part.Role);
                        Assert.IsNotNull(part.Executor, "the engine member it shows");
                        Assert.AreSame(views[state.Parts.IndexOf(part)], part.View);
                        Assert.AreEqual(part.Executor.Name, part.View.name);
                    }
                    Assert.IsTrue(state.Parts.Any(p => p.Executor.CurrentTask != null), "one member works at the press");

                    // a picture of the team frames its members where they are now, not the team's place
                    foreach (var v in views) v.transform.position += new Vector3(40f, 0f, 0f);
                    var framed = ModelLayout.OfObjects(new[] { crew.gameObject });
                    Assert.AreEqual(2, framed.Members, "both members framed");
                    Assert.AreEqual(2, framed.Boxes.Count);
                    Assert.IsTrue(framed.Boxes.All(b => b.center.x > 30f), "where their views stand");
                    Assert.IsEmpty(framed.Points, "neither the team's place nor its home");
                });
            }
        }

        // ── the checks, on constructed states ───────────────────────────────

        private static Footprint Plan(float x, float z, float halfX, float halfZ, float top = 0.5f)
            => new Footprint(new Vector2(x, z), 0f, new Vector2(halfX, halfZ), 0f, top);

        private static ViewStateCheck.ItemView Box(string name, Vector3 centre, Vector3 size, string holder = "Q", GameObject visual = null)
            => new ViewStateCheck.ItemView { Name = name, Box = new Bounds(centre, size), Shown = true, Holder = holder, Visual = visual };

        [Test]
        public void ItemsOutsideTheirElementAreFoundUnlessItsViewDrawsThemThere()
        {
            var e = new ViewStateCheck.ElementView { Name = "Q", Type = "Queue", Plan = Plan(0f, 0f, 1f, 1f) };
            e.Items.Add(Box("Box#1", new Vector3(0.5f, 0.3f, 0f), Vector3.one * 0.4f));
            e.Items.Add(Box("Box#2", new Vector3(1.2f, 0.3f, 0f), Vector3.one * 0.4f));   // 0.2 m over the edge: within the margin
            e.Items.Add(Box("Box#3", new Vector3(3f, 0.3f, 0f), Vector3.one * 0.4f));     // 2 m beyond
            var found = ViewStateCheck.Outside(e).ToList();
            Assert.AreEqual(1, found.Count, string.Join("\n", found));
            Assert.AreEqual(ViewStateCheck.ProblemKind.Outside, found[0].Kind);
            Assert.AreEqual(2f, found[0].Amount, 1e-4);
            StringAssert.Contains("1 of its 3 items", found[0].Text);
            StringAssert.Contains("Box#3", found[0].Text);

            e.State.Places.Add((new Vector3(3f, 0f, 0f), 0.5f));   // the view's output point
            Assert.IsEmpty(ViewStateCheck.Outside(e).ToList(), "an item at a place the view draws items at is not outside");
        }

        [Test]
        public void ItemsFloatingWithNothingUnderThemAreFoundButNotThoseOnASupportOrHung()
        {
            var s = new ViewStateCheck.Snapshot();
            s.Floors.Add(new Bounds(new Vector3(0f, -0.05f, 0f), new Vector3(50f, 0.1f, 50f)));
            var e = new ViewStateCheck.ElementView { Name = "Q", Plan = Plan(0f, 0f, 2f, 2f) };
            e.Items.Add(Box("Box#1", new Vector3(0f, 0.2f, 0f), Vector3.one * 0.4f));     // on the floor
            e.Items.Add(Box("Box#2", new Vector3(1f, 1.2f, 0f), Vector3.one * 0.4f));     // a metre up
            s.Elements.Add(e);
            var found = ViewStateCheck.Floating(s).ToList();
            Assert.AreEqual(1, found.Count, string.Join("\n", found));
            Assert.AreEqual(LayoutCheck.Severity.Error, found[0].Severity);
            Assert.AreEqual(1f, found[0].Amount, 1e-3);
            StringAssert.Contains("Box#2", found[0].Text);

            e.LabelHides = true;
            Assert.IsEmpty(ViewStateCheck.Floating(s).ToList(), "the items a label hides are drawn nowhere on purpose");
            e.LabelHides = false;

            s.Solids.Add((new Bounds(new Vector3(1f, 0.5f, 0f), new Vector3(1f, 1f, 1f)), null));   // a table under it
            Assert.IsEmpty(ViewStateCheck.Floating(s).ToList(), "an item on a table");
            s.Solids.Clear();
            s.Solids.Add((new Bounds(new Vector3(1f, 1.75f, 0f), new Vector3(0.2f, 0.6f, 0.2f)), null));   // a hook just over it
            Assert.IsEmpty(ViewStateCheck.Floating(s).ToList(), "an item hung from a hook");

            s.Solids.Clear();
            var body = new GameObject("Body#2");
            var hanger = new GameObject("Hanger");
            try
            {
                new GameObject(ItemCarrier.HangSocket).transform.SetParent(hanger.transform);
                hanger.name = ItemCarrier.CarrierChild;
                hanger.transform.SetParent(body.transform);
                e.Items[1].Visual = body;
                Assert.IsEmpty(ViewStateCheck.Floating(s).ToList(), "an item on its own overhead hanger");
            }
            finally { Object.DestroyImmediate(body); }
        }

        [Test]
        public void ItemsInsideEachOtherAreFoundButNotTouchingOnesNorALoadOnItsPallet()
        {
            var pallet = new GameObject("Pallet");
            var load = new GameObject("Load");
            try
            {
                load.transform.SetParent(pallet.transform);
                var items = new List<ViewStateCheck.ItemView>
                {
                    Box("Box#1", new Vector3(0f, 0.2f, 0f), Vector3.one * 0.4f),
                    Box("Box#2", new Vector3(0.1f, 0.2f, 0f), Vector3.one * 0.4f),      // three quarters inside Box#1
                    Box("Box#3", new Vector3(0.5f, 0.2f, 0f), Vector3.one * 0.4f),      // touches Box#2 by 0.0 m
                };
                var found = ViewStateCheck.Intersecting(items).ToList();
                Assert.AreEqual(1, found.Count, string.Join("\n", found));
                StringAssert.Contains("Box#1 and Box#2", found[0].Text);
                Assert.AreEqual(ViewStateCheck.ProblemKind.Intersecting, found[0].Kind);

                var nested = new List<ViewStateCheck.ItemView>
                {
                    Box("Pallet#1", new Vector3(5f, 0.3f, 0f), new Vector3(1.2f, 0.6f, 1f), visual: pallet),
                    Box("Case#2", new Vector3(5f, 0.4f, 0f), new Vector3(0.6f, 0.4f, 0.5f), visual: load),
                };
                Assert.IsEmpty(ViewStateCheck.Intersecting(nested).ToList(), "a load carried on its pallet");
            }
            finally
            {
                Object.DestroyImmediate(pallet);
            }
        }

        [Test]
        public void APileFarAboveItsStationAndItemsNotDrawnAreFound()
        {
            var e = new ViewStateCheck.ElementView { Name = "Pad", Plan = Plan(0f, 0f, 1f, 1f, top: 0.1f) };
            for (int i = 0; i < 6; i++) e.Items.Add(Box($"Pallet#{i}", new Vector3(0f, 0.3f + 0.6f * i, 0f), new Vector3(1f, 0.6f, 1f)));
            var tall = ViewStateCheck.Stack(e).ToList();
            Assert.AreEqual(1, tall.Count);
            Assert.AreEqual(ViewStateCheck.ProblemKind.TallStack, tall[0].Kind);
            Assert.AreEqual(3.5f, tall[0].Amount, 1e-3, "the top at 3.6 m, the pad's at 0.1 m");
            e.State.Places.Add((new Vector3(0f, 3.0f, 0f), 1f));   // a store's upper compartment the view draws items in
            Assert.IsEmpty(ViewStateCheck.Stack(e).ToList(), "items at the places the view draws them are not a pile");
            e.State.Places.Clear();

            var s = new ViewStateCheck.Snapshot { AnyVisual = true };
            var q = new ViewStateCheck.ElementView { Name = "Q" };
            q.Items.Add(new ViewStateCheck.ItemView { Name = "Box#1" });                                  // no visual
            q.Items.Add(new ViewStateCheck.ItemView { Name = "Box#2", Visual = new GameObject("Box#2") }); // a visual not shown
            s.Elements.Add(q);
            try
            {
                var notDrawn = ViewStateCheck.NotDrawn(s).ToList();
                Assert.AreEqual(2, notDrawn.Count, string.Join("\n", notDrawn));
                Assert.AreEqual(ViewStateCheck.ProblemKind.NotDrawn, notDrawn[0].Kind);
                Assert.AreEqual(ViewStateCheck.ProblemKind.Hidden, notDrawn[1].Kind);
                q.LabelHides = true;
                Assert.IsEmpty(ViewStateCheck.NotDrawn(s).ToList(), "a label hides them on purpose");
                q.LabelHides = false;
                s.AnyVisual = false;
                var none = ViewStateCheck.NotDrawn(s).ToList();
                Assert.AreEqual(1, none.Count, "a model without item visuals says it once");
                Assert.AreEqual(LayoutCheck.Severity.Info, none[0].Severity);
            }
            finally
            {
                Object.DestroyImmediate(q.Items[1].Visual);
            }
        }

        [Test]
        public void MembersOffTheirWayInsideAMachineOrAwayFromTheirLoadAreFound()
        {
            var team = new ViewStateCheck.TeamView { Name = "Crew", Travel = "Network" };
            var lathe = new ViewStateCheck.ElementView { Name = "Lathe", Plan = Plan(10f, 0f, 1.5f, 1f, top: 1.5f) };
            var elements = new List<ViewStateCheck.ElementView> { lathe };

            var walking = new ViewStateCheck.MemberView
            {
                Name = "Crew_1", CheckWay = true, CheckInside = true, At = new Vector3(5f, 0f, 3f), Way = "N1 → N2",
                Route = new List<Vector3> { new Vector3(0f, 0f, 0f), new Vector3(20f, 0f, 0f) },
            };
            var off = ViewStateCheck.Way(team, walking, elements).ToList();
            Assert.AreEqual(1, off.Count);
            Assert.AreEqual(3f, off[0].Amount, 1e-4);
            walking.At = new Vector3(5f, 0f, 1f);
            Assert.IsEmpty(ViewStateCheck.Way(team, walking, elements).ToList(), "a metre beside its way");

            // standing at its place: the node, or in front of the station there
            var standing = new ViewStateCheck.MemberView { Name = "Crew_2", CheckWay = true, Node = "N2", Place = new Vector3(10f, 0f, 0f), At = new Vector3(10f, 0f, -1.8f) };
            standing.AtElements.Add("Lathe");
            Assert.IsEmpty(ViewStateCheck.Way(team, standing, elements).ToList(), "in front of the station at its node");
            standing.At = new Vector3(10f, 0f, -6f);
            Assert.AreEqual(1, ViewStateCheck.Way(team, standing, elements).Count(), "far from its place");

            walking.At = new Vector3(10f, 0f, 0f);   // through the lathe
            var inside = ViewStateCheck.Inside(team, walking, elements).ToList();
            Assert.AreEqual(1, inside.Count);
            CollectionAssert.AreEqual(new[] { "Crew", "Lathe" }, inside[0].Objects);
            foreach (var e in elements) e.IsLoop = true;
            Assert.IsEmpty(ViewStateCheck.Inside(team, walking, elements).ToList(), "in the middle of a sorter's loop");
            foreach (var e in elements) e.IsLoop = false;
            walking.AtElements.Add("Lathe");
            Assert.IsEmpty(ViewStateCheck.Inside(team, walking, elements).ToList(), "the lathe it works at");

            var carrier = new ViewStateCheck.MemberView { Name = "Forklift_1", Box = new Bounds(new Vector3(0f, 1f, 0f), new Vector3(1f, 2f, 2f)) };
            carrier.Carried.Add(Box("Pallet#7", new Vector3(0f, 0.8f, 1.4f), new Vector3(1f, 0.3f, 1f), "Forklift_1"));   // on its forks
            Assert.IsEmpty(ViewStateCheck.Load(team, carrier).ToList());
            carrier.Carried.Add(Box("Pallet#8", new Vector3(6f, 0.2f, 0f), new Vector3(1f, 0.3f, 1f), "Forklift_1"));
            var away = ViewStateCheck.Load(team, carrier).ToList();
            Assert.AreEqual(1, away.Count);
            Assert.AreEqual(ViewStateCheck.ProblemKind.LoadDetached, away[0].Kind);
            Assert.AreEqual(LayoutCheck.Severity.Error, away[0].Severity);
            carrier.SetDown = carrier.Carried[1];   // the second one, slid across onto a shelf before it is handed over
            carrier.SetDownAt = new Vector3(6f, 0.2f, 0f);
            Assert.IsEmpty(ViewStateCheck.Load(team, carrier).ToList(), "on the place it is set down at");
            carrier.SetDownAt = new Vector3(-6f, 0.2f, 0f);
            Assert.AreEqual(1, ViewStateCheck.Load(team, carrier).Count(), "not on the way to its place");
        }

        [Test]
        public void VehiclesDrawnThroughEachOtherAreFoundButNotThoseSideBySide()
        {
            var lorries = new ViewStateCheck.TeamView { Name = "Lorries", Travel = "Network" };
            ViewStateCheck.MemberView Lorry(string name, float x, float z = 0f)
                => new ViewStateCheck.MemberView { Name = name, At = new Vector3(x, 0f, z), Body = Plan(x, z, 6f, 1.25f, top: 3f) };
            lorries.Members.Add(Lorry("Lorry 1", 0f));
            lorries.Members.Add(Lorry("Lorry 2", 3f));
            lorries.Members.Add(Lorry("Lorry 3", 0f, 3f));                                                     // in the next lane
            lorries.Members.Add(new ViewStateCheck.MemberView { Name = "Driver", At = Vector3.zero });         // a person has no body here
            var snap = new ViewStateCheck.Snapshot();
            snap.Teams.Add(lorries);

            var found = ViewStateCheck.ThroughEachOther(snap).Single();
            Assert.AreEqual(LayoutCheck.Severity.Info, found.Severity, "without traffic control the model lets them pass");
            StringAssert.Contains("Lorry 1 and Lorry 2", found.Text);
            StringAssert.StartsWith("1 pair ", found.Text);
            CollectionAssert.AreEqual(new[] { "Lorries" }, found.Objects);
            StringAssert.DoesNotContain("no problems", (string)ViewStateCheck.Answer(snap, null, "", false)["view"]);

            var coming = lorries.Members[1];
            coming.Body = new Footprint(new Vector2(3f, 0f), 180f, new Vector2(6f, 1.25f), 0f, 3f);
            Assert.AreEqual(1, ViewStateCheck.ThroughEachOther(snap).Count(), "standing one in the other");
            foreach (var m in lorries.Members) m.Route = new List<Vector3> { Vector3.zero, Vector3.right };
            Assert.IsEmpty(ViewStateCheck.ThroughEachOther(snap).ToList(), "they meet and pass");
            lorries.Members[1] = Lorry("Lorry 2", 3f);

            lorries.Traffic = true;
            Assert.AreEqual(LayoutCheck.Severity.Warning, ViewStateCheck.ThroughEachOther(snap).Single().Severity, "traffic control should keep them apart");
            lorries.Members.RemoveAt(1);
            Assert.IsEmpty(ViewStateCheck.ThroughEachOther(snap).ToList(), "side by side");
        }

        [Test]
        public void ACheckOverASpanAnswersEachProblemOnceWithWhenItWasFirstSeen()
        {
            var span = new PlayViewJob.Span { Elements = 3, Teams = 1 };
            var outside = new ViewStateCheck.Problem(ViewStateCheck.ProblemKind.Outside, LayoutCheck.Severity.Warning, "Q: 1 of its 4 items stand outside.", 0.5f, "Q");
            var wider = new ViewStateCheck.Problem(ViewStateCheck.ProblemKind.Outside, LayoutCheck.Severity.Warning, "Q: 2 of its 6 items stand outside.", 1.5f, "Q");
            var floating = new ViewStateCheck.Problem(ViewStateCheck.ProblemKind.Floating, LayoutCheck.Severity.Error, "M1: 1 item(s) float.", 0.8f, "M1");
            span.Add(10, "", new ViewStateCheck.Problem[0]);
            span.Add(20, "", new[] { outside });
            span.Add(30, "", new[] { wider, floating });
            var answer = span.Answer(10, false);
            StringAssert.StartsWith("3 samples from t = 10 to t = 30 every 10", (string)answer["checked"]);
            var problems = ((List<object>)answer["problems"]).Cast<string>().ToList();
            Assert.AreEqual(2, problems.Count, "one per kind and object");
            StringAssert.StartsWith("t = 30: M1", problems[0], "errors first");
            StringAssert.StartsWith("t = 20: Q: 1 of its 4", problems[1], "the first sentence, at its first moment");
            StringAssert.Contains("Seen in 2 of 3 samples, up to 1.50 m.", problems[1]);
        }

        [Test]
        public void ASpanAnswersItsFrameRateWithWhatWasDrawn()
        {
            var span = new PlayViewJob.Span();
            span.Add(0, "", new ViewStateCheck.Problem[0]);
            Assert.IsFalse(span.Answer(1, false).ContainsKey("frames"), "no frame measured: no line");
            span.Frames.Frame(0.020, 10);
            span.Frames.Frame(0.020, 10);   // the editor ticked twice in one frame: counted once
            span.Frames.Frame(0.020, 11);
            span.Frames.Frame(0.050, 12);
            span.Frames.Width = 1280;
            span.Frames.Height = 720;
            var s = new ViewStateCheck.Snapshot();
            var e = new ViewStateCheck.ElementView { Name = "Q" };
            e.Items.Add(Box("Q#1", Vector3.zero, Vector3.one * 0.4f, "Q"));
            var hidden = Box("Q#2", new Vector3(2f, 0f, 0f), Vector3.one * 0.4f, "Q");
            hidden.Shown = false;
            e.Items.Add(hidden);
            s.Elements.Add(e);
            span.Take(s, null);
            string line = (string)span.Answer(1, false)["frames"];
            StringAssert.StartsWith("3 frames over 0.1 s at 1280 × 720: average 30.0 ms (33.3 fps), worst 50.0 ms (20.0 fps)", line);
            StringAssert.Contains("drawn at most 0 members and 1 items", line);
        }

        [Test]
        public void TheSummaryAndASpanCountOnlyTheObjectsNamed()
        {
            var s = new ViewStateCheck.Snapshot { AnyVisual = true };
            foreach (var name in new[] { "A", "B", "C" })
            {
                var e = new ViewStateCheck.ElementView { Name = name };
                e.Items.Add(Box(name + "#1", Vector3.zero, Vector3.one * 0.4f, name));
                s.Elements.Add(e);
            }
            s.Teams.Add(new ViewStateCheck.TeamView { Name = "Crew" });
            var only = new HashSet<string> { "A", "Crew" };
            string line = ViewStateCheck.Summary(s, new ViewStateCheck.Problem[0], only);
            StringAssert.Contains("1 of 1 elements hold 1 items", line);
            StringAssert.Contains("1 teams", line);
            var span = new PlayViewJob.Span();
            span.Take(s, only);
            StringAssert.Contains("(1 elements, 1 teams)", (string)span.Answer(1, false)["checked"]);
        }

        // ── trailers, fitted parts, order and motion over a span ────────────

        [Test]
        public void ALoadThatSticksOutOfItsCartIsFound()
        {
            var made = new List<GameObject>();
            GameObject Solid(string name, Transform parent, Vector3 at, Vector3 size)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = name;
                go.transform.SetParent(parent, false);
                go.transform.localPosition = at;
                go.transform.localScale = size;
                made.Add(go);
                return go;
            }
            Transform Node(string name, Transform parent, float z)
            {
                var t = new GameObject(name).transform;
                t.SetParent(parent, false);
                t.localPosition = new Vector3(0f, 0f, z);
                made.Add(t.gameObject);
                return t;
            }
            try
            {
                // a tractor and two carts, 1.4 m wide and 2.4 m long, the second one turned in a bend
                var train = Node("Train", null, 0f);
                Solid("Tractor", train, new Vector3(0f, 0.5f, 0f), new Vector3(1.4f, 1f, 2f));
                Node("Hitch_Rear", train, -1f);
                var own = new List<Renderer>();
                var carts = new List<Transform>();
                for (int k = 0; k < 2; k++)
                {
                    var cart = Node("Cart " + (k + 1), train, -2.7f - 3f * k);
                    own.Add(Solid("Floor", cart, new Vector3(0f, 0.4f, 0f), new Vector3(1.4f, 0.2f, 2.4f)).GetComponent<Renderer>());
                    Node("Hitch_Front", cart, 1.4f); Node("Hitch_Rear", cart, -1.4f);
                    carts.Add(cart);
                }
                carts[1].rotation = Quaternion.Euler(0f, 40f, 0f);

                var team = new ViewStateCheck.TeamView { Name = "Trains", Travel = "Network" };
                var member = new ViewStateCheck.MemberView { Name = "Train 1", View = train.gameObject };
                ViewStateCheck.ItemView Bags(string name, Transform cart, float x, float width)
                {
                    var load = Node(name, null, 0f);
                    load.SetPositionAndRotation(cart.position, cart.rotation);
                    Solid("Bag", load, new Vector3(x, 0.7f, 0f), new Vector3(width, 0.3f, 0.7f));
                    var i = new ViewStateCheck.ItemView { Name = name, Visual = load.gameObject, Shown = true };
                    member.Carried.Add(i);
                    return i;
                }
                List<ViewStateCheck.Problem> Found()
                {
                    foreach (var i in member.Carried) { i.PastCart = 0f; i.Cart = null; }
                    ViewStateCheck.PastTheirCarts(member, own);
                    return ViewStateCheck.PastCarts(team, member).ToList();
                }

                Bags("Load#1", carts[0], 0.4f, 0.5f);
                Bags("Load#2", carts[1], -0.45f, 0.5f);   // turned with its cart
                Bags("Load#3", carts[1], 0f, 1.5f);       // 5 cm over each side
                Assert.IsEmpty(Found(), "in their carts, the turned one too");

                var wide = Bags("Load#4", carts[1], 0.7f, 0.5f);
                var out25 = Found();
                Assert.AreEqual(1, out25.Count);
                Assert.AreEqual(ViewStateCheck.ProblemKind.LoadSticksOut, out25[0].Kind);
                Assert.AreEqual(LayoutCheck.Severity.Warning, out25[0].Severity);
                Assert.AreEqual(0.25f, out25[0].Amount, 1e-3f);
                StringAssert.Contains("Load#4", out25[0].Text);
                StringAssert.Contains("Cart 2", out25[0].Text);

                member.Handling = wide;
                Assert.IsEmpty(Found(), "on its way onto the cart");
                member.Handling = null;

                foreach (var h in train.GetComponentsInChildren<Transform>().Where(t => t.name == "Hitch_Front")) h.name = "Front";
                Assert.IsEmpty(Found(), "no train: a pallet may be wider than the forks under it");
            }
            finally
            {
                foreach (var go in made) if (go != null) Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void TrailersCoupledOneBehindTheOtherAreCarriedButOneLeftBehindIsNot()
        {
            var team = new ViewStateCheck.TeamView { Name = "Tuggers", Travel = "Network" };
            var tractor = new ViewStateCheck.MemberView { Name = "Tugger_1", Box = new Bounds(new Vector3(0f, 0.5f, 0f), new Vector3(1f, 1f, 1.4f)) };
            var visuals = new List<GameObject>();
            try
            {
                // three trailers 1.6 m long, 0.4 m apart, behind the tractor: the last one 5 m from it
                for (int k = 0; k < 3; k++)
                {
                    var go = new GameObject("Trailer" + k);
                    visuals.Add(go);
                    tractor.Carried.Add(Box("Cart#" + (k + 1), new Vector3(0f, 0.4f, -1.9f - 2f * k), new Vector3(1f, 0.8f, 1.6f), "Tugger_1", go));
                }
                var loose = ViewStateCheck.Load(team, tractor).ToList();
                Assert.AreEqual(2, loose.Count, "without the coupling the carts behind the first read as drawn away");

                tractor.Trailers = visuals;
                tractor.TrailerGap = 0.4f;
                Assert.IsEmpty(ViewStateCheck.Load(team, tractor).ToList(), "a train: each cart coupled to the one before it");

                tractor.Carried[2].Box = new Bounds(new Vector3(0f, 0.4f, -9f), new Vector3(1f, 0.8f, 1.6f));   // left 3.3 m behind
                var behind = ViewStateCheck.Load(team, tractor).ToList();
                Assert.AreEqual(1, behind.Count, string.Join("\n", behind));
                Assert.AreEqual(ViewStateCheck.ProblemKind.LoadDetached, behind[0].Kind);
                StringAssert.Contains("Cart#3 as trailer 3 of 3", behind[0].Text);
                StringAssert.Contains("behind Cart#2", behind[0].Text);
            }
            finally
            {
                foreach (var go in visuals) Object.DestroyImmediate(go);
            }
        }

        // a cube of size under parent at its local position
        private static GameObject Cube(string name, Transform parent, Vector3 at, Vector3 size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            if (parent != null) go.transform.SetParent(parent, false);
            go.transform.localPosition = at;
            go.transform.localScale = size;
            return go;
        }

        [Test]
        public void APartFittedToAnItemPokingOutOfItsBodyIsFoundButNotWheelsNorItsCarrier()
        {
            var body = new GameObject("Body12");
            try
            {
                body.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
                Cube("Shell", body.transform, new Vector3(0f, 0.9f, 0f), new Vector3(1.8f, 1.2f, 4.4f));
                var hanger = Cube(ItemCarrier.CarrierChild, body.transform, new Vector3(0f, 2.2f, 0f), new Vector3(1f, 1.2f, 4f));   // a hanger above
                hanger.AddComponent<ItemCarrier.CarrierSource>();
                var engine = Cube("Engine", body.transform, new Vector3(0f, 0.8f, 1.4f), new Vector3(0.8f, 0.6f, 0.8f));   // inside the bay
                ItemVisuals.MarkFitted(engine);
                var wheel = Cube("Wheel", body.transform, new Vector3(0.8f, 0.4f, 1.3f), new Vector3(0.25f, 0.6f, 0.6f));   // 0.2 m below the sills
                ItemVisuals.MarkFitted(wheel);

                var car = Box("Car#12", new Vector3(0f, 1.2f, 0f), new Vector3(4.4f, 2.4f, 1.8f), "Line", body);
                ViewStateCheck.Dress(car, new HashSet<Transform>());
                Assert.AreEqual(0.3f, car.Body.Value.min.y, 1e-3, "the body is the shell, not its hanger");
                Assert.AreEqual(1.5f, car.Body.Value.max.y, 1e-3);
                Assert.AreEqual(2, car.Fitted.Count, "the engine and the wheel");
                var s = new ViewStateCheck.Snapshot();
                var line = new ViewStateCheck.ElementView { Name = "Line" };
                line.Items.Add(car);
                s.Elements.Add(line);
                Assert.IsEmpty(ViewStateCheck.PokingParts(s).ToList(), "an engine in its bay and a wheel below the sills");

                var powertrain = Cube("Powertrain", body.transform, new Vector3(1.6f, 0.6f, -0.5f), new Vector3(0.8f, 0.6f, 1.2f));   // through the side
                ItemVisuals.MarkFitted(powertrain);
                car.Fitted.Clear();
                car.Body = null;
                ViewStateCheck.Dress(car, new HashSet<Transform>());
                var found = ViewStateCheck.PokingParts(s).ToList();
                Assert.AreEqual(1, found.Count, string.Join("\n", found));
                Assert.AreEqual(ViewStateCheck.ProblemKind.PartPokesOut, found[0].Kind);
                Assert.AreEqual(1.1f, found[0].Amount, 0.01, "0.8 m wide from 1.6 m: 1.1 m past the 0.9 m side");
                StringAssert.Contains("Powertrain out of Car#12", found[0].Text);
                CollectionAssert.AreEqual(new[] { "Line" }, found[0].Objects);
            }
            finally
            {
                Object.DestroyImmediate(body);
            }
        }

        [Test]
        public void EachItemRowSaysItsHeadingLookCarrierAndFittedParts()
        {
            var body = new GameObject("Body7");
            try
            {
                body.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
                Cube("Shell", body.transform, new Vector3(0f, 0.9f, 0f), new Vector3(1.8f, 1.2f, 4.4f));
                Cube(ItemCarrier.CarrierChild, body.transform, new Vector3(0f, 0.1f, 0f), new Vector3(1f, 0.2f, 4f));
                ItemVisuals.MarkFitted(Cube("Seats(Clone)", body.transform, new Vector3(0f, 1f, 0f), new Vector3(1f, 0.5f, 1.5f)));
                var car = Box("Car#7", new Vector3(0f, 0.9f, 0f), new Vector3(4.4f, 1.6f, 1.8f), "Line", body);
                ViewStateCheck.Dress(car, new HashSet<Transform>());
                string row = ViewStateCheck.ItemLine(car);
                StringAssert.StartsWith("Car#7 [0.00, 0.90, 0.00] heading 90°", row);
                StringAssert.Contains(" look ", row, "the body's material");
                StringAssert.Contains(" on Carrier", row, "what it rides on");
                StringAssert.Contains(" fitted Seats", row, "the parts fitted to it, without what instancing adds");

                var gone = Box("Car#8", Vector3.zero, Vector3.one, "Line");
                gone.Box = null;
                Assert.AreEqual("Car#8 (not drawn)", ViewStateCheck.ItemLine(gone));
            }
            finally
            {
                Object.DestroyImmediate(body);
            }
        }

        // one sample: element name's items by name at their centres, with the view's order
        private static ViewStateCheck.Snapshot Sample(string element, ItemOrder order, params (string name, float x)[] items)
        {
            var s = new ViewStateCheck.Snapshot();
            var e = new ViewStateCheck.ElementView { Name = element };
            e.State.Order = order;
            foreach (var (name, x) in items)
                e.Items.Add(Box(name, new Vector3(x, 0.5f, 0f), Vector3.one * 0.8f, element));
            s.Elements.Add(e);
            return s;
        }

        [Test]
        public void AnItemLeavingBeforeOneThatCameInEarlierIsFoundOverASpan()
        {
            var line = new ViewStateCheck.Motion();
            Assert.IsEmpty(line.Step(Sample("Oven", ItemOrder.Sequence, ("Car#1", 0f))));
            Assert.IsEmpty(line.Step(Sample("Oven", ItemOrder.Sequence, ("Car#1", 1f), ("Car#2", 0f))));
            var jumped = line.Step(Sample("Oven", ItemOrder.Sequence, ("Car#1", 2f)));
            Assert.AreEqual(1, jumped.Count, "Car#2 came after Car#1 and left first");
            Assert.AreEqual(ViewStateCheck.ProblemKind.OutOfOrder, jumped[0].Kind);
            Assert.AreEqual(LayoutCheck.Severity.Warning, jumped[0].Severity);
            StringAssert.Contains("Car#2 left before Car#1", jumped[0].Text);

            var fifo = new ViewStateCheck.Motion();
            fifo.Step(Sample("Oven", ItemOrder.Sequence, ("Car#1", 0f)));
            fifo.Step(Sample("Oven", ItemOrder.Sequence, ("Car#1", 1f), ("Car#2", 0f)));
            Assert.IsEmpty(fifo.Step(Sample("Oven", ItemOrder.Sequence, ("Car#2", 1f))), "the first in left first");

            var together = new ViewStateCheck.Motion();
            together.Step(Sample("Oven", ItemOrder.Sequence));
            together.Step(Sample("Oven", ItemOrder.Sequence, ("Car#1", 1f), ("Car#2", 0f)));
            Assert.IsEmpty(together.Step(Sample("Oven", ItemOrder.Sequence, ("Car#1", 2f))), "seen first in one sample: their order is not known");

            var slots = new ViewStateCheck.Motion();
            slots.Step(Sample("Cells", ItemOrder.Parallel, ("Car#1", 0f)));
            slots.Step(Sample("Cells", ItemOrder.Parallel, ("Car#1", 0f), ("Car#2", 1f)));
            var overtaken = slots.Step(Sample("Cells", ItemOrder.Parallel, ("Car#1", 0f)));
            Assert.AreEqual(1, overtaken.Count);
            Assert.AreEqual(LayoutCheck.Severity.Info, overtaken[0].Severity, "slots side by side may overtake: information");

            var unsaid = new ViewStateCheck.Motion();
            unsaid.Step(Sample("Buffer", ItemOrder.Unknown, ("Car#1", 0f)));
            unsaid.Step(Sample("Buffer", ItemOrder.Unknown, ("Car#1", 0f), ("Car#2", 1f)));
            Assert.IsEmpty(unsaid.Step(Sample("Buffer", ItemOrder.Unknown, ("Car#1", 0f))), "a view that says no order is not judged");

            // a span answers it once, with when it was first seen
            var span = new PlayViewJob.Span();
            var s1 = Sample("Oven", ItemOrder.Sequence, ("Car#1", 0f));
            s1.Time = 10;
            var s2 = Sample("Oven", ItemOrder.Sequence, ("Car#1", 1f), ("Car#2", 0f));
            s2.Time = 20;
            var s3 = Sample("Oven", ItemOrder.Sequence, ("Car#1", 2f));
            s3.Time = 30;
            span.Take(s1, null);
            span.Take(s2, null);
            span.Take(s3, null);
            var problems = ((List<object>)span.Answer(10, false)["problems"]).Cast<string>().ToList();
            // the samples' items have no visual (said as information): the order is the one warning, listed first
            Assert.AreEqual(1, problems.Count(p => p.Contains("left before")), string.Join("\n", problems));
            StringAssert.StartsWith("t = 30: Oven: Car#2 left before Car#1", problems[0]);
        }

        [Test]
        public void ALaidOutDelaySaysNoOrderAndSlotsSayTheyWorkSideBySide()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                Run(test, () =>
                {
                    var src = Source(test, "Src");
                    var oven = test.Make<UnityDelay>("Oven");
                    oven.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 10f };
                    var cells = test.Make<UnityMultiServer>("Cells");
                    cells.capacity = 2;
                    cells.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 1000f };
                    cells.transform.position = new Vector3(6f, 0f, 0f);
                    src.nextElements = new List<SElement> { oven };
                    oven.nextElements = new List<SElement> { cells };

                    var clock = new SimClock(1);
                    var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                    model.StartModel();
                    clock.AdvanceClock(5.5);

                    Assert.AreEqual(ItemOrder.Unknown, Describe(oven).Order, "a Delay lays its items out as a queue's: no order said");
                    Assert.AreEqual(ItemOrder.Parallel, Describe(cells).Order, "a multi-server's slots work side by side");
                });
            }
        }

        [Test]
        public void APacedLinesIndexMotionLastsAShareOfTheTaktNotOfAStop()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                Run(test, () =>
                {
                    // a slow single station after the line: the line's last vehicle waits for it, so the line indexes only
                    // about every 60 units, a stop far longer than its takt of 2
                    var src = Source(test, "Src");
                    var line = test.Make<UnityPacedLine>("Line");
                    line.positions = 2;
                    line.pitchLength = 1f;
                    line.takt = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 2f };
                    line.indexMotionFraction = 0.5f;
                    line.stations = new List<LineStationDef>();
                    var slow = test.Make<UnityMultiServer>("Slow");
                    slow.capacity = 1;
                    slow.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 60f };
                    slow.transform.position = new Vector3(4f, 0f, 0f);
                    var sink = test.Make<UnitySink>("Exit");
                    sink.transform.position = new Vector3(7f, 0f, 0f);
                    src.nextElements = new List<SElement> { line };
                    line.nextElements = new List<SElement> { slow };
                    slow.nextElements = new List<SElement> { sink };

                    var clock = new SimClock(1);
                    var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                    var indexes = new List<double>();
                    line.Line.Indexed += l => indexes.Add(clock.GetSimulationTime());
                    model.StartModel();
                    clock.AdvanceClock(400);
                    Assert.Greater(indexes.Count, 2);
                    Assert.Greater(indexes[indexes.Count - 1] - indexes[indexes.Count - 2], 10.0, "the last index came after a stop of the line");
                    Assert.AreEqual(1.0, line.IndexMotionDuration, 1e-9,
                                    "half the takt that ran (2), not half the gap since the last index (about 60)");
                });
            }
        }

        // ── the run's clock and the multi-server's waiting items ────────────

        [Test]
        public void AnApproachNoLongerDrivesTheClockOnceItsMomentIsReachedOrReleased()
        {
            using (var test = new TestScene("Model"))
            {
                var sim = test.Make<UnitySimClock>("Clock");
                sim.MaxTime = 100;
                var approach = new ClockApproach();
                Assert.AreEqual(ClockApproach.Step.Going, approach.Toward(sim, 10, "the moment", 0.02f));
                Assert.IsTrue(ClockApproach.Driving, "driving towards the moment (a Speed Profile waits)");
                Assert.AreEqual(10.0, sim.TimeScale, 1e-9, "the gap per real second");
                sim.clock.AdvanceClock(10);
                Assert.AreEqual(ClockApproach.Step.Reached, approach.Toward(sim, 10, "the moment", 0.02f));
                Assert.IsFalse(ClockApproach.Driving, "reached: the profile sets the speed again");
                approach.Restore(sim);
                Assert.AreEqual(1.0, sim.TimeScale, 1e-9, "the clock's own speed back");

                // a take begins once its start is reached: it releases the approach although it keeps the settings
                var take = new ClockApproach();
                take.Toward(sim, 50, "the start date", 0.02f);
                Assert.IsTrue(ClockApproach.Driving);
                take.Release();
                Assert.IsFalse(ClockApproach.Driving, "the recording take does not freeze a Speed Profile");
                Assert.AreEqual(1.0, take.SavedTimeScale, 1e-9, "the settings kept for the take's end");
                take.Restore(sim);
            }
        }

        [Test]
        public void TheUsersSpeedTakesEffectAtOnceWhileAnApproachDrivesTheClock()
        {
            using (var test = new TestScene("Model"))
            {
                var sim = test.Make<UnitySimClock>("Clock");
                sim.MaxTime = 20000;
                var approach = new ClockApproach();
                try
                {
                    // the start-up approach (a Recorder's start date): the clock runs at the gap per real second, paced
                    Assert.AreEqual(ClockApproach.Step.Going, approach.Toward(sim, 14400, "the start date", 0.02f));
                    Assert.AreEqual(14400.0, sim.TimeScale, 1e-9);
                    Assert.IsTrue(sim.Paced, "the approach drives the paced loop");

                    // the user lowers the speed (the HUD's buttons, slider and keys all set the clock's TimeScale)
                    sim.TimeScale = 60;
                    sim.clock.AdvanceClock(100);
                    Assert.AreEqual(ClockApproach.Step.Going, approach.Toward(sim, 14400, "the start date", 0.02f));
                    Assert.AreEqual(60.0, sim.TimeScale, 1e-9, "the next frame keeps the user's speed, without a pause or restart");
                    Assert.IsTrue(approach.UserSpeed);
                    Assert.IsTrue(ClockApproach.Driving, "still going to its moment (a Speed Profile keeps waiting)");

                    sim.TimeScale = 600;   // and changes it again
                    sim.clock.AdvanceClock(200);
                    approach.Toward(sim, 14400, "the start date", 0.02f);
                    Assert.AreEqual(600.0, sim.TimeScale, 1e-9);

                    // within a real second of the moment: the gap's speed, so a frame never passes it
                    sim.clock.AdvanceClock(14000);
                    approach.Toward(sim, 14400, "the start date", 0.02f);
                    Assert.AreEqual(400.0, sim.TimeScale, 1e-6);

                    sim.clock.AdvanceClock(14400);
                    Assert.AreEqual(ClockApproach.Step.Reached, approach.Toward(sim, 14400, "the start date", 0.02f));
                    Assert.AreEqual(600.0, approach.SavedTimeScale, 1e-9, "a take after the approach runs at the user's speed");
                }
                finally { approach.Restore(sim); }
                Assert.AreEqual(600.0, sim.TimeScale, 1e-9, "the user's speed is given back, not the speed before the approach");
                Assert.IsFalse(sim.Paced, "the clock's own driving settings back");
                Assert.IsFalse(ClockApproach.Driving);
            }
        }

        [Test]
        public void AnItemWaitingForItsOperatorIsDrawnInItsSlotAtTheStation()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                Run(test, () =>
                {
                    var crew = test.Make<UnityResourceTeam>("Crew");
                    crew.travel = TeamTravel.Abstract;
                    crew.AddMembers(1);
                    var src = Source(test, "Src");
                    src.transform.position = new Vector3(-8f, 0f, 0f);
                    var press = test.Make<UnityMultiServer>("Press");
                    press.capacity = 2;
                    press.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 1000f };
                    press.processBy = new ProcessResourceUse { team = crew };
                    src.nextElements = new List<SElement> { press };

                    var clock = new SimClock(1);
                    var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                    model.StartModel();
                    clock.AdvanceClock(2.5);   // two items: one processed by the only operator, one waiting for it

                    var server = (MultiServer)press.GetElement();
                    Assert.AreEqual(1, server.AwaitingResource.Count, "one loaded slot waits for its operator");
                    press.PlaceItems();
                    foreach (var item in server.GetItems())
                    {
                        var go = (GameObject)item.vItem;
                        Assert.Less(Vector3.Distance(go.transform.position, press.transform.position), 2f,
                                    $"{ViewStateCheck.NameOf(item)} drawn at the press, not at the source");
                    }
                });
            }
        }

        // ── the arguments ────────────────────────────────────────────────────

        [Test]
        public void TheViewSectionAndTheJobArgumentsAreCheckedBeforeAnythingEntersPlay()
        {
            Assume.That(!Application.isPlaying);
            var e = Assert.Throws<InvalidOperationException>(() => SimuLeanCommands.Model(section: "view"));
            StringAssert.Contains("simulean_capture at=", e.Message, "outside Play: how to check the views at a moment");
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.Model(section: "view", fields: "at"), "fields are the layout's");
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.Model(section: "views"));
            StringAssert.Contains("only with at=", Assert.Throws<ArgumentException>(() => SimuLeanCommands.Capture(until: "10")).Message);
            StringAssert.Contains("only with at=", Assert.Throws<ArgumentException>(() => SimuLeanCommands.Capture(every: 5)).Message);

            using (var test = new TestScene("Model", activate: true))
            {
                var clock = test.Make<UnitySimClock>("Clock");
                clock.MaxTime = 100;
                clock.AutoStartOnPlay = false;
                foreach (var (at, until, every, says) in new[]
                         {
                             ("soon", "", 0.0, "neither a model time"), ("-5", "", 0.0, "before the run's start"),
                             ("20", "10", 0.0, "not after at"), ("10", "", 2.0, "only with until="),
                             ("0", "50", 0.1, "at most 200"), ("500", "", 0.0, "the model counts in s"),
                         })
                {
                    var x = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Capture(at: at, until: until, every: every, check: true), $"at={at} until={until} every={every}");
                    StringAssert.Contains(says, x.Message);
                }
                // the objects named are checked before Play: the elements and teams of a check, any object of a picture
                StringAssert.Contains("no element or team 'Nobody'",
                    Assert.Throws<ArgumentException>(() => SimuLeanCommands.Capture(at: "10", check: true, objects: "Nobody")).Message);
                Assert.Throws<ArgumentException>(() => SimuLeanCommands.Capture(at: "10", until: "20", objects: "Clock;Nobody"));
                Assert.Throws<ArgumentException>(() => SimuLeanCommands.Capture(at: "10", objects: "Nobody"));
                // the view section reads the whole run with its parameters: a root or parameters=false are refused
                StringAssert.StartsWith("root: section=view", Assert.Throws<ArgumentException>(() => SimuLeanCommands.Model(section: "view", root: "Model")).Message);
                StringAssert.StartsWith("parameters: section=view", Assert.Throws<ArgumentException>(() => SimuLeanCommands.Model(section: "view", parameters: false)).Message);
                Assert.IsFalse(Application.isPlaying, "nothing entered Play");
                string status = (string)((Newtonsoft.Json.Linq.JObject)SimuLeanCommands.Capture(wait: 0).Result)["status"];
                CollectionAssert.DoesNotContain(new[] { "starting", "approaching", "running" }, status, "no view job started");
            }
        }

        [Test]
        public void AMomentIsCheckedAgainstTheActiveScenesClockWhenAnotherSceneHasOne()
        {
            Assume.That(!Application.isPlaying);
            using (var other = new TestScene("Other"))
            {
                var far = other.Make<UnitySimClock>("FarClock");
                far.MaxTime = 100000;
                using (var test = new TestScene("Model", activate: true))
                {
                    var clock = test.Make<UnitySimClock>("Clock");
                    clock.MaxTime = 100;
                    clock.AutoStartOnPlay = false;
                    var x = Assert.Throws<ArgumentException>(() => SimuLeanCommands.Capture(at: "500", check: true));
                    StringAssert.Contains("after the end of the run", x.Message, "the horizon of the scene Play would run");
                    Assert.IsFalse(Application.isPlaying, "nothing entered Play");
                }
            }
        }
    }
}
