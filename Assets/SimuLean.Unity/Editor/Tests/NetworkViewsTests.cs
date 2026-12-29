using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Resources;
using SimuLean.Serialization;
using SimuLean.Transport;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The general views of a transport network and its loads: the floor markings (a sticker per node, a chevron per
    /// one-way track pointing the way it is driven, lanes tinted by type or capacity, all in a few batched meshes), the
    /// congestion heat map's colour rule, and a carried load's heading and carry socket on its carrier.
    /// </summary>
    public class NetworkViewsTests
    {
        private readonly List<GameObject> made = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var g in made) if (g != null) Object.DestroyImmediate(g);
            made.Clear();
        }

        private GameObject Make(string name)
        {
            var go = new GameObject(name);
            made.Add(go);
            return go;
        }

        // a square of four nodes 1.5 m apart: three one-way tracks round it and a two-way one closing it, capacity 2 on
        // the first
        private static NetworkConfig Square()
        {
            var cfg = new NetworkConfig { SegmentCapacity = 1 };
            cfg.Nodes.Add(NetworkNodeConfig.Of("N00", 0, 0, 0));
            cfg.Nodes.Add(NetworkNodeConfig.Of("N10", 1.5, 0, 0));
            cfg.Nodes.Add(NetworkNodeConfig.Of("N11", 1.5, 0, 1.5));
            cfg.Nodes.Add(NetworkNodeConfig.Of("N01", 0, 0, 1.5));
            var first = NetworkTrackConfig.Of("N00", "N10", -1, false, TrackType.TravelPath);
            first.Capacity = 2;
            cfg.Tracks.Add(first);
            cfg.Tracks.Add(NetworkTrackConfig.Of("N10", "N11", -1, false, TrackType.TravelPath));
            cfg.Tracks.Add(NetworkTrackConfig.Of("N11", "N01", -1, false, TrackType.TravelPath));
            cfg.Tracks.Add(NetworkTrackConfig.Of("N01", "N00", -1, true, TrackType.TravelPath));
            return cfg;
        }

        private static int Renderers(UnityNetworkMarkings m)
        {
            var visual = m.transform.Find(UnityNetworkMarkings.VisualChild);
            return visual == null ? 0 : visual.GetComponentsInChildren<MeshRenderer>(true).Length;
        }

        private static Mesh MeshOf(UnityNetworkMarkings m, string part)
            => m.transform.Find(UnityNetworkMarkings.VisualChild).Find(part).GetComponent<MeshFilter>().sharedMesh;

        [Test]
        public void TheMarkingsDrawAStickerPerNodeAndAChevronPerOneWayTrackInOneMeshEach()
        {
            var m = Make("Markings").AddComponent<UnityNetworkMarkings>();
            m.Build(Square());
            Assert.AreEqual(4, m.StickerCount);
            Assert.AreEqual(3, m.ChevronCount, "the two-way track gets none by default");
            Assert.AreEqual(0, m.LaneCount);
            Assert.AreEqual(2, Renderers(m), "stickers and chevrons: one renderer each");
            Assert.AreEqual(16, MeshOf(m, "Stickers").vertexCount, "four corners per sticker");
            Assert.AreEqual(24, MeshOf(m, "Chevrons").vertexCount, "two arms of four corners per chevron");

            m.twoWayChevrons = true;
            m.laneTint = UnityNetworkMarkings.LaneTint.ByCapacity;
            m.Build(Square());
            Assert.AreEqual(5, m.ChevronCount, "a pair on the two-way track");
            Assert.AreEqual(4, m.LaneCount);
            Assert.AreEqual(3, Renderers(m), "a lane renderer for all the lanes");
            var visual = m.transform.Find(UnityNetworkMarkings.VisualChild);
            Assert.IsTrue((visual.gameObject.hideFlags & HideFlags.DontSave) != 0, "never saved in the scene");
        }

        [Test]
        public void HundredsOfNodesStayInThreeRenderers()
        {
            var cfg = new NetworkConfig();
            for (int c = 0; c < 26; c++)
                for (int r = 0; r < 16; r++)
                    cfg.Nodes.Add(NetworkNodeConfig.Of($"N{c}_{r}", 1.5 * c, 0, 1.5 * r));
            for (int c = 0; c + 1 < 26; c++)
                for (int r = 0; r < 16; r++)
                    cfg.Tracks.Add(NetworkTrackConfig.Of($"N{c}_{r}", $"N{c + 1}_{r}", -1, false, TrackType.TravelPath));
            var m = Make("Markings").AddComponent<UnityNetworkMarkings>();
            m.laneTint = UnityNetworkMarkings.LaneTint.ByTrackType;
            m.Build(cfg);
            Assert.AreEqual(416, m.StickerCount);
            Assert.AreEqual(400, m.ChevronCount);
            Assert.AreEqual(3, Renderers(m));
        }

        [Test]
        public void AChevronPointsTheWayItsTrackIsDriven()
        {
            var tracks = NetworkMarkingMesh.Tracks(Square());
            var places = NetworkMarkingMesh.ChevronPlaces(tracks[0], 0f, false, 0.2f);
            Assert.AreEqual(1, places.Count);
            Assert.AreEqual(0.75f, places[0].at.x, 1e-4f, "in the middle of the track");
            Assert.AreEqual(1f, places[0].dir.x, 1e-4f, "N00 → N10 points along +X");
            var back = NetworkMarkingMesh.ChevronPlaces(tracks[2], 0f, false, 0.2f);
            Assert.AreEqual(-1f, back[0].dir.x, 1e-4f, "N11 → N01 points along −X");

            // the tip of the drawn chevron is its forward-most point
            var mesh = NetworkMarkingMesh.Chevrons(places, 0.4f, 0f, Color.white);
            float maxX = float.MinValue;
            foreach (var v in mesh.vertices) maxX = Mathf.Max(maxX, v.x);
            Assert.AreEqual(0.75f + 0.2f, maxX, 1e-4f);
            Object.DestroyImmediate(mesh);

            var spaced = NetworkMarkingMesh.ChevronPlaces(tracks[0], 0.5f, false, 0.2f);
            Assert.AreEqual(3, spaced.Count, "one every 0.5 m along 1.5 m");
            Assert.AreEqual(0.75f, spaced[1].at.x, 1e-4f, "centred on the track");
        }

        [Test]
        public void TheFiltersChooseTheNodesAndTracksDrawn()
        {
            var m = Make("Markings").AddComponent<UnityNetworkMarkings>();
            m.nodeFilter = "N0*";
            m.trackFilter = "N1?|N00";
            m.Build(Square());
            Assert.AreEqual(2, m.StickerCount, "N00 and N01");
            Assert.AreEqual(2, m.ChevronCount, "N00 → N10 and N10 → N11: both ends match");
            m.trackFilter = "";
            m.trackTypes = new List<TrackType> { TrackType.Conveyor };
            m.Build(Square());
            Assert.AreEqual(0, m.ChevronCount, "no conveyor track");
            Assert.IsTrue(NetworkMarkingMesh.Matches("", "anything"));
            Assert.IsFalse(NetworkMarkingMesh.Matches("A*", "BA"));
        }

        [Test]
        public void ALaneIsTintedByItsCapacityOrType()
        {
            var m = Make("Markings").AddComponent<UnityNetworkMarkings>();
            m.laneTint = UnityNetworkMarkings.LaneTint.ByCapacity;
            var tracks = NetworkMarkingMesh.Tracks(Square());
            Assert.AreEqual(2, tracks[0].Capacity, "its own");
            Assert.AreEqual(1, tracks[1].Capacity, "the network's");
            Assert.AreEqual(m.laneColors[1], m.LaneColor(tracks[0]));
            Assert.AreEqual(m.laneColors[0], m.LaneColor(tracks[1]));
            m.laneTint = UnityNetworkMarkings.LaneTint.ByTrackType;
            var crane = tracks[0]; crane.Type = TrackType.Crane;
            Assert.AreEqual(m.laneColors[(int)TrackType.Crane], m.LaneColor(crane));
        }

        [Test]
        public void TheStickerIsACodeLikePatternOnALightMargin()
        {
            var tex = NetworkMarkingMesh.StickerTexture;
            Assert.AreEqual(tex.width, tex.height);
            Assert.Less(tex.GetPixel(tex.width / 14 + 2, tex.height / 14 + 2).r, 0.5f, "a finder square in a corner");
            Assert.Greater(tex.GetPixel(0, 0).r, 0.9f, "a light margin");
            Assert.IsTrue(NetworkMarkingMesh.StickerModule(0, 11, 12) && !NetworkMarkingMesh.StickerModule(3, 3, 12));
        }

        [Test]
        public void TheHeatMapColoursATrackFromGreenToRedByItsStatistic()
        {
            Color low = UnityCongestionHeatMap.HeatColor(0f), high = UnityCongestionHeatMap.HeatColor(1f);
            Assert.Greater(low.g, low.r, "free: green");
            Assert.Greater(high.r, high.g, "congested: red");
            Assert.AreEqual(high, UnityCongestionHeatMap.HeatColor(3f), "beyond the scale stays red");

            var s = new TrafficSegmentStatistics { From = "A", To = "B", Capacity = 2, Traversals = 10, Waits = 4, WaitTotal = 30, OccupancyAvg = 1 };
            Assert.AreEqual(0.5f, UnityCongestionHeatMap.ValueOf(s, UnityCongestionHeatMap.TrafficStatistic.Occupancy), 1e-6f,
                            "mean vehicles over capacity");
            Assert.AreEqual(4f, UnityCongestionHeatMap.ValueOf(s, UnityCongestionHeatMap.TrafficStatistic.Waits));
            Assert.AreEqual(30f, UnityCongestionHeatMap.ValueOf(s, UnityCongestionHeatMap.TrafficStatistic.WaitTime));
            Assert.AreEqual(30f, UnityCongestionHeatMap.ScaleFor(UnityCongestionHeatMap.TrafficStatistic.WaitTime, 0f, new[] { 0f, 12f, 30f }), "the largest");
            Assert.AreEqual(5f, UnityCongestionHeatMap.ScaleFor(UnityCongestionHeatMap.TrafficStatistic.Waits, 5f, new[] { 30f }), "the one given");

            var reversed = new MarkingTrack { From = "B", To = "A" };
            Assert.AreEqual(("A", "B"), reversed.Key, "the statistics' key: the ids in ordinal order");
        }

        [Test]
        public void TheHeatMapPaintsTheBusiestTracksRedForTheOccupancies()
        {
            var occupancy = UnityCongestionHeatMap.TrafficStatistic.Occupancy;
            // a robot grid: 40 tracks each busy 1–20 % of the time, many idle
            var grid = new List<float>();
            for (int i = 1; i <= 20; i++) { grid.Add(i / 100f); grid.Add(i / 100f); grid.Add(0f); }
            float red = UnityCongestionHeatMap.ScaleFor(occupancy, 0f, grid);
            Assert.AreEqual(0.19f, red, 1e-6f, "the 95th percentile of the occupied tracks, the idle ones left out");
            Assert.Greater(UnityCongestionHeatMap.HeatColor(0.2f / red).r, 0.85f, "the busiest track is red, not green");
            Assert.AreEqual("19 %", UnityCongestionHeatMap.LegendTop(occupancy, red), "the legend's red end: the real value");
            Assert.AreEqual(0.4f, UnityCongestionHeatMap.ScaleFor(UnityCongestionHeatMap.TrafficStatistic.CurrentOccupancy, 0f, new[] { 0.4f }),
                            1e-6f, "occupancy now: the same rule");

            Assert.AreEqual(UnityCongestionHeatMap.OccupancyFloor, UnityCongestionHeatMap.ScaleFor(occupancy, 0f, new[] { 0.002f, 0.01f, 0f }),
                            "a near-empty network keeps the floor: it stays green");
            Assert.AreEqual(UnityCongestionHeatMap.OccupancyFloor, UnityCongestionHeatMap.ScaleFor(occupancy, 0f, new float[0]), "no traffic yet");
            Assert.AreEqual(1f, UnityCongestionHeatMap.ScaleFor(occupancy, 0f, new[] { 1.5f }), "never above a full track");
            Assert.AreEqual(0.5f, UnityCongestionHeatMap.ScaleFor(occupancy, 0.5f, grid), "the value given wins");
        }

        private static float Yaw(GameObject go) => go.transform.eulerAngles.y;

        private static void SameHeading(float expected, float actual, string what)
            => Assert.AreEqual(0f, Mathf.DeltaAngle(expected, actual), 1e-2f, what);

        [Test]
        public void FacesAreOneBasedAndTheirNumberComesFromTheStation()
        {
            Assert.AreEqual(1, LoadHeading.FaceNumber("1", 4));
            Assert.AreEqual(4, LoadHeading.FaceNumber("4", 4), "face 4 of 4 is a face, not a full turn");
            Assert.AreEqual(1, LoadHeading.FaceNumber("5", 4), "wrapped into 1..faces");
            Assert.AreEqual(5, LoadHeading.FaceNumber("5", 6), "six faces");
            Assert.AreEqual(0, LoadHeading.FaceNumber("E", 4), "not a number");
            Assert.AreEqual(0, LoadHeading.FaceNumber(null, 4));

            // face 1 (the container's front, local −Z) towards an operator due +X (90°): the container's heading is −90°
            SameHeading(270f, LoadHeading.HeadingPresenting(1, 4, 90f), "face 1 towards the operator");
            SameHeading(180f, LoadHeading.HeadingPresenting(2, 4, 90f), "the next face a quarter turn on");
            SameHeading(90f, LoadHeading.HeadingPresenting(3, 4, 90f), "the opposite face");
            SameHeading(210f, LoadHeading.HeadingPresenting(2, 6, 90f), "six faces: 60° apart");
            // the face's direction really points at the operator: −Z of the container turned to the heading
            Vector3 front = Quaternion.Euler(0f, LoadHeading.HeadingPresenting(1, 4, 90f), 0f) * Vector3.back;
            Assert.AreEqual(1f, front.x, 1e-4f, "face 1 looks along +X");

            // the station gives the number of faces
            var clock = new SimClock(7);
            var f = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
            f.BuildModel(PodAtPickingStation("1", "2"));
            var ps = (PickingStation)f.GetElement("ps");
            ps.Faces = 6;
            f.StartModel();
            var stationView = Make("PickingStation").AddComponent<UnityPickingStation>();
            stationView.Bind(ps);
            clock.AdvanceClock(20);
            Item pod = null;
            foreach (var it in ps.GetStockPort().Stored) pod = it;
            Assert.IsNotNull(pod, "the pod is at the station");
            var turn = ps.FaceTurnOf(pod);
            Assert.IsNotNull(turn, "face 1 → 2 is a turn");
            Assert.IsTrue(((IFacePresentingPlace)stationView).FaceTurn(ps.GetStockPort(), pod, Vector3.zero, out float target, out _, out _));
            SameHeading(LoadHeading.HeadingPresenting(2, 6, stationView.PresentationYaw(Vector3.zero)), target,
                        "face 2 of the station's 6 towards its operator");
        }

        // A forklift on a walk grid going to a pallet rack's third level (its point 3 m up) drives on the floor and stands on
        // it there: the level is reached by its forks, never by the truck rising off the floor
        [Test]
        public void AGridVehicleStaysOnTheFloorAtARaisedPoint()
        {
            var grid = WalkGrid.FromRows(0, 0, 1, new[] { "..........", ".........." }, 0.0);
            var points = new TransportNetwork();
            points.AddNode("Dock", 0.5, 0, 0.5);
            points.AddNode("Level3", 8.5, 3, 0.5);
            var clock = new SimClock(1);
            var member = new TaskExecutor("Forklift", clock, ResourceMode.Spatial) { HomeNode = "Dock", TravelModel = new GridTravel(grid, points, 2) };
            member.Start();
            var truck = Make("Forklift");
            var view = truck.AddComponent<UnityVehicleAnimator>();
            view.Bind(member, points, Vector3.zero);
            member.Execute(new TaskSequence(TaskType.Transport).Travel("Level3"));
            for (double t = 0.5; t <= 3.5; t += 0.5)
            {
                clock.AdvanceClock(t);
                view.Animate(t, 1);
                Assert.AreEqual(0f, truck.transform.position.y, 1e-4f, $"on the floor while it drives (t = {t})");
            }
            clock.AdvanceClock(10);
            view.Animate(10, 1);
            Assert.AreEqual("Level3", member.Location, "arrived");
            Assert.AreEqual(8.5f, truck.transform.position.x, 1e-3f, "at the rack level's point");
            Assert.AreEqual(0f, truck.transform.position.y, 1e-4f, "standing on the floor under it");
        }

        // A clock faster than the frames ends a move, or several, between two of them: the vehicle still stands along the last
        // track it drove (the train in its lane), not along the last one that was drawn
        [TestCase(true)]
        [TestCase(false)]
        public void AVehicleStandsAlongItsLastTrackEvenWhenNoFrameDrewIt(bool traffic)
        {
            var net = new TransportNetwork();
            net.AddNode("Park", 0, 0, 0);
            net.AddNode("Corner", 20, 0, 0);
            net.AddNode("Lane", 20, 0, 20);
            net.AddNode("Out", 0, 0, 20);
            foreach (var (from, to) in new[] { ("Park", "Corner"), ("Corner", "Lane"), ("Lane", "Out"), ("Out", "Park") }) net.AddTrack(from, to, 20, false, TrackType.TravelPath);
            var clock = new SimClock(1);
            ITravelModel travel = traffic ? new TrafficNetworkTravel(new NetworkTravel(net, 2), new TrafficControl(net)) : new NetworkTravel(net, 2);
            var member = new TaskExecutor("Train", clock, ResourceMode.Spatial) { HomeNode = "Park", TravelModel = travel };
            member.Start();
            var train = Make("Train");
            var view = train.AddComponent<UnityVehicleAnimator>();
            view.yawOffset = 0f;
            view.Bind(member, net, Vector3.zero);
            member.Execute(new TaskSequence(TaskType.Transport).Travel("Lane"));
            clock.AdvanceClock(2);
            view.Animate(2, 1);
            SameHeading(90f, Yaw(train), "on the road, along +X");
            clock.AdvanceClock(100);
            view.Animate(100, 1);
            Assert.AreEqual("Lane", member.Location, "arrived");
            SameHeading(0f, Yaw(train), "along its lane (+Z), a track no frame drew");

            member.Execute(new TaskSequence(TaskType.Transport).Travel("Out"));
            clock.AdvanceClock(200);
            view.Animate(200, 1);
            Assert.AreEqual("Out", member.Location, "arrived");
            SameHeading(270f, Yaw(train), "along the whole move no frame drew (-X)");

            view.keepHeading = true;   // on rails: it drives both ways with the heading it has
            member.Execute(new TaskSequence(TaskType.Transport).Travel("Park"));
            clock.AdvanceClock(205);
            view.Animate(205, 1);
            clock.AdvanceClock(300);
            view.Animate(300, 1);
            Assert.AreEqual("Park", member.Location, "arrived");
            SameHeading(270f, Yaw(train), "a rail vehicle keeps its heading");
        }

        // A train in one prefab (a tractor and two carts, each with its hitches) bends in a turn: every cart, and the part of
        // the load that stands on it, goes round the corner by the way the tractor drove — also when no frame drew the corner —
        // and stands straight behind it further on
        [TestCase(0.25)]
        [TestCase(6.0)]
        public void TheCartsOfATrainAndTheirLoadFollowTheTractorRoundACorner(double frame)
        {
            var net = new TransportNetwork();
            net.AddNode("Park", 0, 0, 0);
            net.AddNode("Corner", 20, 0, 0);
            net.AddNode("Lane", 20, 0, 30);
            net.AddTrack("Park", "Corner", 20, false, TrackType.TravelPath);
            net.AddTrack("Corner", "Lane", 30, false, TrackType.TravelPath);
            var clock = new SimClock(1);
            var member = new TaskExecutor("Train", clock, ResourceMode.Spatial) { HomeNode = "Park", TravelModel = new TrafficNetworkTravel(new NetworkTravel(net, 1), new TrafficControl(net)) };
            member.Start();
            var train = Make("Train");
            train.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            Transform Node(Transform parent, string name, float z)
            {
                var t = new GameObject(name).transform;
                t.SetParent(parent, false);
                t.localPosition = new Vector3(0f, 0f, z);
                return t;
            }
            Node(train.transform, "Hitch_Rear", -1f);
            var carts = new List<Transform>();
            for (int i = 0; i < 2; i++)
            {
                var cart = Node(train.transform, "Cart", -3f - 4f * i);
                Node(cart, "Hitch_Front", 2f); Node(cart, "Hitch_Rear", -2f);
                carts.Add(cart);
            }
            Node(train.transform, "LoadSocket", -3f);
            var load = Make("Load");
            Node(load.transform, "CarrySocket", 0f);
            var bags = new List<Transform>();
            for (int i = 0; i < 2; i++)
            {
                var block = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
                block.SetParent(load.transform, false);
                block.localPosition = new Vector3(0f, 0.5f, -4f * i);
                bags.Add(block);
            }
            var view = train.AddComponent<UnityVehicleAnimator>();
            view.carryLift = view.emptyLift = 0f;
            view.Bind(member, net, Vector3.zero);
            var item = new Item(0) { vItem = load };
            member.Execute(new TaskSequence(TaskType.Transport).Load(item).Travel("Lane"));

            void OnItsCart(string when)
            {
                for (int i = 0; i < 2; i++)
                {
                    Vector3 d = bags[i].position - carts[i].position; d.y = 0f;
                    Assert.Less(d.magnitude, 1e-3f, $"{when}: the bags on cart {i + 1}");
                    SameHeading(carts[i].eulerAngles.y, bags[i].eulerAngles.y, $"{when}: turned with cart {i + 1}");
                }
            }
            for (double t = frame; t <= 24.0; t += frame) { clock.AdvanceClock(t); view.Animate(t, 1); }
            // 4 m into the lane: the first cart is in the corner, the second still on the road
            Assert.AreEqual(new Vector3(20f, 0f, 4f), train.transform.position, "the tractor");
            Assert.Greater(Mathf.Abs(Mathf.DeltaAngle(train.transform.eulerAngles.y, carts[1].eulerAngles.y)), 60f, "the last cart is still along the road");
            Assert.Less(carts[1].position.x, 19f, "on the road");
            Assert.AreEqual(0f, carts[1].position.z, 0.6f, "and not swung out behind the tractor");
            OnItsCart("in the corner");

            clock.AdvanceClock(60);
            view.Animate(60, 1);
            Assert.AreEqual("Lane", member.Location, "arrived");
            for (int i = 0; i < 2; i++)
                Assert.Less(Vector3.Distance(new Vector3(20f, 0f, 27f - 4f * i), carts[i].position), 0.05f, $"cart {i + 1} straight behind in the lane");
            OnItsCart("in the lane");
        }

        // A vehicle that drives either end first, waiting for a taken track with its back to it, stands as it is: it does not
        // turn round to face a track it will back onto
        [Test]
        public void AVehicleWaitingForItsFirstTrackKeepsItsHeading()
        {
            var net = new TransportNetwork();
            net.AddNode("A", 0, 0, 0);
            net.AddNode("B", 20, 0, 0);
            net.AddTrack("A", "B", 20, false, TrackType.TravelPath);
            var clock = new SimClock(1);
            var traffic = new TrafficControl(net);
            var first = new TaskExecutor("AGV 1", clock, ResourceMode.Spatial) { HomeNode = "A", TravelModel = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Bidirectional = true } };
            var second = new TaskExecutor("AGV 2", clock, ResourceMode.Spatial) { HomeNode = "A", TravelModel = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Bidirectional = true } };
            first.Start(); second.Start();
            var agv = Make("AGV 2");
            agv.transform.rotation = Quaternion.Euler(0f, -90f, 0f);
            var view = agv.AddComponent<UnityVehicleAnimator>();
            view.Bind(second, net, Vector3.zero);
            first.Execute(new TaskSequence(TaskType.Transport).Travel("B"));
            second.Execute(new TaskSequence(TaskType.Transport).Travel("B"));
            clock.AdvanceClock(5);
            view.Animate(5, 1);
            Assert.AreEqual(-1, second.CurrentLeg.SegmentIndex, "it waits: the first one has the track");
            SameHeading(-90f, Yaw(agv), "waiting");
            clock.AdvanceClock(30);
            view.Animate(30, 1);
            Assert.AreEqual(0, second.CurrentLeg.SegmentIndex, "on the track");
            SameHeading(-90f, Yaw(agv), "backing along it");
        }

        // A picker walking straight to a shelf's top level (a storage lane's automatic point 1.8 m up) walks on the floor and
        // stands on it there, reaching up — never floating up to the shelf; a raised point that is no shelf (a platform)
        // keeps its height
        [Test]
        public void AWalkingPersonStaysOnTheFloorAtAShelfLevel()
        {
            string shelf = UnityStorageSystem.AutoLanePrefix + "Shelf_1:TopShelf";
            var points = new TransportNetwork();
            points.AddNode("Home", 0, 0, 0);
            points.AddNode(shelf, 4, 1.8, 0);
            points.AddNode("Platform", 4, 1.8, 6);
            var clock = new SimClock(1);
            var member = new TaskExecutor("Picker", clock, ResourceMode.Spatial) { HomeNode = "Home", TravelModel = new StraightTravel(points, 1) };
            member.Start();
            var picker = Make("Picker");
            picker.AddComponent<PersonAnimator>();
            var view = picker.AddComponent<UnityVehicleAnimator>();
            view.Bind(member, points, Vector3.zero);
            member.Execute(new TaskSequence(TaskType.Transport).Travel(shelf));
            foreach (double t in new[] { 1.0, 2.0, 3.0, 10.0 })
            {
                clock.AdvanceClock(t);
                view.Animate(t, 1);
                Assert.AreEqual(0f, picker.transform.position.y, 1e-4f, $"on the floor (t = {t})");
            }
            Assert.AreEqual(shelf, member.Location, "arrived");
            member.Execute(new TaskSequence(TaskType.Transport).Travel("Platform"));
            clock.AdvanceClock(30);
            view.Animate(30, 1);
            Assert.AreEqual(1.8f, picker.transform.position.y, 1e-3f, "on the platform: its height kept");
        }

        [Test]
        public void ALiftedLoadKeepsTheHeadingItStoodWith()
        {
            var pod = Make("ShelfPod");
            pod.transform.rotation = Quaternion.Euler(0f, 90f, 0f);   // as its cell drew it
            Assert.IsFalse(ItemHeading.TryGet(pod, out _), "no heading of its own before it is lifted");
            SameHeading(90f, ItemHeading.Keep(pod), "lifted: the heading it stood with");
            pod.transform.rotation = Quaternion.identity;   // anything that draws it afterwards
            SameHeading(90f, ItemHeading.Keep(pod), "kept, not read again");
            ItemHeading.Forget(pod);
        }

        [Test]
        public void TheCarrierTurningUnderALoadDoesNotTurnIt()
        {
            var clock = new SimClock(7);
            var f = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
            f.BuildModel(HeldChain());
            f.StartModel();
            var team = f.Teams["fleet"];
            var member = f.Executors[0];
            var robot = Make("AGV");
            var table = new GameObject("LoadSocket").transform;
            table.SetParent(robot.transform, false);
            table.localPosition = new Vector3(0f, 0.36f, 0f);
            var view = robot.AddComponent<UnityVehicleAnimator>();
            view.Bind(member, null, Vector3.zero);
            view.Holds = team.Holds;
            view.loadKeepsHeading = true;
            var pod = Make("ShelfPod");
            pod.transform.rotation = Quaternion.Euler(0f, 30f, 0f);

            clock.AdvanceClock(18);   // carrying it from the station to the sink
            Assert.IsTrue(member.Carried.Count > 0, "carrying the pod");
            member.Carried[0].vItem = pod;
            view.Animate(18, 1);
            SameHeading(30f, Yaw(pod), "lifted with the heading it stood with");
            robot.transform.rotation = Quaternion.Euler(0f, 120f, 0f);   // the carrier turns under it
            view.Animate(18.5, 1);
            SameHeading(30f, Yaw(pod), "the carrier's turn does not turn the load");

            view.loadKeepsHeading = false;
            view.Animate(18.6, 1);
            SameHeading(120f, Yaw(pod), "off: the load turns with the carrier");
            ItemHeading.Forget(pod);
        }

        [Test]
        public void ASetDownLoadKeepsItsHeadingInItsPlace()
        {
            var cell = Make("Cell").AddComponent<UnityQueue>();   // a place that draws its items along its flow (+X: 90°)
            var kept = Make("ShelfPod");
            var plain = Make("Box");
            ItemHeading.Set(kept, 30f);   // set down by a carrier that kept its heading
            var a = new Item(0) { vItem = kept };
            var b = new Item(0) { vItem = plain };
            ItemLayout.Arrange(cell, new[] { a }, QueueLayoutMode.Grid, 1.5f, Vector2.zero, null, 0f);
            ItemLayout.Arrange(cell, new[] { b }, QueueLayoutMode.Grid, 1.5f, Vector2.zero, null, 0f);
            SameHeading(30f, Yaw(kept), "it stands with the heading it arrived with, not the place's");
            SameHeading(90f, Yaw(plain), "an item without a heading of its own: the place's");

            // any place (a storage cell turned 180°, a tilted shelf): its own yaw, the place's tilt
            SameHeading(30f, ItemHeading.InPlace(kept, Quaternion.Euler(0f, 180f, 0f)).eulerAngles.y, "a turned cell");
            Quaternion tilted = ItemHeading.InPlace(kept, Quaternion.Euler(0f, 180f, 0f) * Quaternion.Euler(10f, 0f, 0f));
            SameHeading(30f, tilted.eulerAngles.y, "a tilted shelf: its yaw");
            Assert.AreEqual(10f, tilted.eulerAngles.x, 1e-2f, "and the shelf's tilt");
            ItemHeading.Forget(kept);
        }

        // The pod at the bay on its carrier, its heading face 1 towards the operator; the line asks face 3 (two quarter turns:
        // 1 + 2 × 1 = 3 time units).
        [Test]
        public void AtAFaceStepTheLoadTurnsByItsQuarterTurnsOverTheStepTimeAndEndsFacingTheOperator()
        {
            var (ps, stationView, view, pod, robot) = PodAtTheBay("1", "3");
            var turn = ps.FaceTurnOf(pod.Item);
            Assert.IsNotNull(turn, "the line asks another face: a turn");
            Assert.AreEqual(2, turn.Steps);
            Assert.AreEqual(3.0, turn.Duration, 1e-9, "base 1 + 1 per quarter turn");
            float op = stationView.PresentationYaw(robot.transform.position);
            float showing1 = LoadHeading.HeadingPresenting(1, 4, op);
            ItemHeading.Set(pod.Go, showing1);

            view.Animate(turn.Start, 1);
            SameHeading(showing1, Yaw(pod.Go), "not turned before the step");
            view.Animate(turn.Start + turn.Duration / 2, 1);
            Assert.AreEqual(90f, Mathf.Abs(Mathf.DeltaAngle(showing1, Yaw(pod.Go))), 0.05f, "half of the two quarter turns half-way");
            view.Animate(turn.End, 1);
            SameHeading(LoadHeading.HeadingPresenting(3, 4, op), Yaw(pod.Go), "face 3 towards the operator at the end");
            Assert.AreEqual(180f, Mathf.Abs(Mathf.DeltaAngle(showing1, Yaw(pod.Go))), 0.05f, "two quarter turns in all");
            robot.transform.rotation = Quaternion.Euler(0f, 45f, 0f);
            view.Animate(turn.End + 5, 1);
            SameHeading(LoadHeading.HeadingPresenting(3, 4, op), Yaw(pod.Go), "kept after the step");
            ItemHeading.Forget(pod.Go);
        }

        [Test]
        public void AContainerThatLeavesTheBayMidTurnStandsSquareAfterwards()
        {
            var pod = Make("ShelfPod");
            ItemHeading.Set(pod, 270f);                        // face 1 towards an operator due +X
            ItemHeading.BeginTurn(pod, 90f, 10.0, 3.0);         // to face 3: two quarter turns over 10 … 13
            Assert.IsTrue(ItemHeading.TryGet(pod, out float heading));
            SameHeading(90f, heading, "its heading is the turn's target from the moment the turn starts");
            Assert.AreEqual(90f, Mathf.Abs(Mathf.DeltaAngle(270f, ItemHeading.Displayed(pod, 11.5))), 0.05f, "drawn half-way at mid-turn");

            // it leaves the bay at 11.5 (the hold ends, the view misses the turn's end): a place draws it square
            var cell = Make("Cell").AddComponent<UnityQueue>();
            ItemLayout.Arrange(cell, new[] { new Item(0) { vItem = pod } }, QueueLayoutMode.Grid, 1.5f, Vector2.zero, null, 0f);
            SameHeading(90f, Yaw(pod), "set down: square, at the target");
            // on a carrier it ends the turn over the turn's own time, then stands square
            SameHeading(90f, ItemHeading.Displayed(pod, 13.0), "at the turn's end");
            SameHeading(90f, ItemHeading.Displayed(pod, 500.0), "and after it");
            Assert.AreEqual(0f, ItemHeading.OffSquare(heading, 4, 90f), 1e-3f, "square to the operator");
            ItemHeading.Forget(pod);
        }

        [Test]
        public void ARunSampledAtArbitraryTimesNeverPersistsANonSquareHeading()
        {
            var (ps, stationView, view, pod, robot) = PodAtTheBay("1", "3");
            var turn = ps.FaceTurnOf(pod.Item);
            Assert.IsNotNull(turn);
            float op = stationView.PresentationYaw(robot.transform.position);
            ItemHeading.Set(pod.Go, LoadHeading.HeadingPresenting(1, 4, op));
            // a paused run captured at any time, forwards and backwards, at max speed (big jumps) or frame by frame
            double[] times = { turn.Start + 0.7, turn.Start + 2.1, turn.Start + 0.3, turn.End + 40, turn.Start + 1.5, turn.Start + 2.9, turn.Start + 1.0, turn.Start + 0.7 };
            var drawn = new Dictionary<double, float>();
            foreach (double t in times)
            {
                view.Animate(t, 1);
                Assert.IsTrue(ItemHeading.TryGet(pod.Go, out float heading));
                Assert.AreEqual(0f, ItemHeading.OffSquare(heading, 4, op), 1e-3f, $"the heading kept at t = {t} is square");
                SameHeading(LoadHeading.HeadingPresenting(3, 4, op), heading, "it is the step's target");
                if (drawn.TryGetValue(t, out float before)) SameHeading(before, Yaw(pod.Go), "the same time draws the same");
                drawn[t] = Yaw(pod.Go);
            }
            view.Animate(turn.Start + 1.5, 1);
            Assert.AreEqual(90f, Mathf.Abs(Mathf.DeltaAngle(LoadHeading.HeadingPresenting(1, 4, op), Yaw(pod.Go))), 0.05f,
                            "the drawn turn is a function of simulation time: half-way at mid-turn, whatever was drawn before");
            ItemHeading.Forget(pod.Go);
        }

        [Test]
        public void TheViewCheckFlagsAnAskewContainerAndAWrongFaceAtTheStation()
        {
            Assert.AreEqual(3, LoadHeading.FaceTowards(LoadHeading.HeadingPresenting(3, 4, 90f), 4, 90f));
            Assert.AreEqual(5, LoadHeading.FaceTowards(LoadHeading.HeadingPresenting(5, 6, 30f) + 10f, 6, 30f), "the nearest face");
            Assert.AreEqual(17f, ItemHeading.OffSquare(107f, 4, 90f), 1e-3f);
            Assert.AreEqual(0f, ItemHeading.OffSquare(180f, 4, 90f), 1e-3f);

            var snap = new SimuLean.Unity.Editor.ViewStateCheck.Snapshot { Time = 600 };
            var station = new SimuLean.Unity.Editor.ViewStateCheck.ElementView { Name = "Pick 1" };
            station.State.Squares.Add((90f, 4));
            station.State.Presented.Add(new FacePresentation { Item = "Pod#4", Faces = 4, Towards = 2, Asked = "3", AskedNumber = 3 });
            var field = new SimuLean.Unity.Editor.ViewStateCheck.ElementView { Name = "Pod Storage" };
            var askew = Make("ShelfPod");
            askew.transform.rotation = Quaternion.Euler(0f, 107f, 0f);
            ItemHeading.Set(askew, 107f);
            var square = Make("ShelfPod");
            square.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
            ItemHeading.Set(square, 180f);
            field.Items.Add(new SimuLean.Unity.Editor.ViewStateCheck.ItemView { Name = "Pod#7", Visual = askew, Holder = "Pod Storage" });
            field.Items.Add(new SimuLean.Unity.Editor.ViewStateCheck.ItemView { Name = "Pod#8", Visual = square, Holder = "Pod Storage" });
            snap.Elements.Add(station);
            snap.Elements.Add(field);
            var problems = SimuLean.Unity.Editor.ViewStateCheck.Headings(snap).ToList();
            Assert.AreEqual(1, problems.Count(p => p.Kind == SimuLean.Unity.Editor.ViewStateCheck.ProblemKind.WrongFace), string.Join("\n", problems));
            StringAssert.Contains("shows face 2 of 4 to the operator, the model presents face 3", problems.First(p => p.Kind == SimuLean.Unity.Editor.ViewStateCheck.ProblemKind.WrongFace).Text);
            var askewOnes = problems.Where(p => p.Kind == SimuLean.Unity.Editor.ViewStateCheck.ProblemKind.Askew).ToList();
            Assert.AreEqual(1, askewOnes.Count, string.Join("\n", problems));
            StringAssert.Contains("Pod#7 in Pod Storage stands askew", askewOnes[0].Text);
            StringAssert.Contains("17.0° off square", askewOnes[0].Text);

            // turning: neither the drawn angle nor the face is a problem until the turn ends
            station.State.Presented[0].Turning = true;
            Assert.IsFalse(SimuLean.Unity.Editor.ViewStateCheck.Headings(snap).Any(p => p.Kind == SimuLean.Unity.Editor.ViewStateCheck.ProblemKind.WrongFace));
            ItemHeading.Forget(askew);
            ItemHeading.Forget(square);
        }

        [Test]
        public void SwitchingAHeatMapOnInARunDrawsItInTheSameCall()
        {
            // a network whose run has a traffic control: switching the view on (a shot's views=) alone draws it, with its
            // legend — no frame, no timer tick in between
            var net = Make("Network").AddComponent<UnityTransportNetwork>();
            net.Traffic = new TrafficControl();
            var heat = Make("HeatMap").AddComponent<UnityCongestionHeatMap>();
            heat.network = net;
            Assert.IsFalse(heat.Drawn);
            heat.Visible = true;
            Assert.IsTrue(heat.Drawn, "drawn by the switch itself");
            Assert.IsNotNull(heat.Legend, "its legend too");
            heat.Visible = false;
            Assert.IsFalse(heat.Drawn, "hidden by the switch itself");
            net.Traffic = null;
        }

        [Test]
        public void AHeatMapSwitchedOnIsDrawnAtOnceWithItsLegend()
        {
            var heat = Make("HeatMap").AddComponent<UnityCongestionHeatMap>();
            Assert.IsFalse(heat.Drawn, "nothing before it is shown");
            heat.Visible = true;   // what a shot's views= does
            heat.ShowNow(new TrafficControl(), Square());
            Assert.IsTrue(heat.Drawn, "built, coloured and shown in the same call: a capture in this frame sees it");
            Assert.AreEqual(heat.Tracks.Count, heat.Values.Count, "a value per track");
            Assert.Greater(heat.Tracks.Count, 0);
            Assert.AreEqual(heat.TrackMesh.vertexCount, heat.TrackMesh.colors.Length, "every strip coloured");
            Assert.IsNotNull(heat.Legend, "the legend is a picture (a capture and a take composite it; IMGUI is in neither)");
            Assert.IsTrue(heat.LegendShown);
            Assert.AreEqual("Traffic: mean occupancy", UnityCongestionHeatMap.LegendTitle(heat.statistic));
            Assert.AreEqual("100%", UnityCongestionHeatMap.LegendTop(UnityCongestionHeatMap.TrafficStatistic.Occupancy, 1f).Replace(" ", ""));
            heat.Visible = false;
            Assert.IsFalse(heat.Drawn, "hidden at once (a capture restores its views before the next frame)");
            Assert.IsFalse(heat.LegendShown);
        }

        [Test]
        public void TheWaysAheadAreDrawnFromEachVehicleToWhereItGoes()
        {
            // two vehicles that go round the square the same way: side by side on the tracks they share
            var net = new TransportNetwork();
            foreach (var n in Square().Nodes) net.AddNode(n.Id, n.X, n.Y, n.Z);
            foreach (var t in Square().Tracks) net.AddTrack(t.From, t.To, 1.5, t.Bidirectional, TrackType.TravelPath);
            var clock = new SimClock(1);
            var traffic = new TrafficControl(net);
            TaskExecutor Driver(string name, string home)
            {
                var v = new TaskExecutor(name, clock, ResourceMode.Spatial) { HomeNode = home, TravelModel = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) };
                traffic.AddMember(v);
                v.Start();
                return v;
            }
            var first = Driver("AGV 1", "N00");
            var second = Driver("AGV 2", "N10");
            var ways = Make("Ways").AddComponent<UnityVehicleWays>();
            ways.ShowNow(traffic, Square());
            Assert.IsFalse(ways.Drawn, "nobody goes anywhere");
            first.Execute(new TaskSequence(TaskType.Transport).Travel("N11"));
            second.Execute(new TaskSequence(TaskType.Transport).Travel("N11"));
            clock.AdvanceClock(0.5);
            ways.ShowNow(traffic, null);
            Assert.IsTrue(ways.Drawn);
            string Of(string vehicle) => string.Join(" ", ways.Strips.Where(s => s.vehicle == vehicle).Select(s => s.track.From + ">" + s.track.To));
            Assert.AreEqual("N00>N10 N10>N11", Of("AGV 1"), "the track it is on, and those ahead");
            Assert.AreEqual("N10>N11", Of("AGV 2"));
            var shared = ways.Strips.Where(s => s.track.From == "N10").Select(s => s.track.A).ToList();
            Assert.AreEqual(1.2f * ways.width, Vector3.Distance(shared[0], shared[1]), 1e-4f, "side by side");
            Assert.AreNotEqual(UnityVehicleWays.ColorOf(0, 1f), UnityVehicleWays.ColorOf(1, 1f), "a colour each");

            ways.vehicleFilter = "*2";
            ways.ShowNow(traffic, null);
            Assert.AreEqual("", Of("AGV 1"), "only those asked for");
            clock.AdvanceClock(20);
            ways.vehicleFilter = "";
            ways.ShowNow(traffic, null);
            Assert.IsFalse(ways.Drawn, "arrived: no way ahead");
        }

        [Test]
        public void ASecondVisitAskingTheFaceItShowsDoesNotTurnIt()
        {
            // back at a bay showing face 3 already, the line asks face 3: no step, no turn
            var (ps, stationView, view, pod, robot) = PodAtTheBay("3", "3");
            Assert.IsNull(ps.FaceTurnOf(pod.Item), "no face-turn step in this visit");
            float showing3 = LoadHeading.HeadingPresenting(3, 4, stationView.PresentationYaw(robot.transform.position));
            ItemHeading.Set(pod.Go, showing3);
            view.Animate(20, 1);
            view.Animate(30, 1);
            SameHeading(showing3, Yaw(pod.Go), "the heading it arrived with");
            ItemHeading.Forget(pod.Go);
        }

        [Test]
        public void AContainerArrivingShowingAnotherFaceThanItsLabelIsTurnedToItAtTheBay()
        {
            // its label says face 3 (the face the model counts as presented); it arrives showing face 1 (from a station facing
            // elsewhere, from its cell): no engine step, the view turns it as it is presented
            var (ps, stationView, view, pod, robot) = PodAtTheBay("3", "3");
            float op = stationView.PresentationYaw(robot.transform.position);
            ItemHeading.Set(pod.Go, LoadHeading.HeadingPresenting(1, 4, op));
            double at = ps.PresentedAt(pod.Item);
            Assert.IsFalse(double.IsNaN(at), "presented");
            view.Animate(at + 100, 1);
            Assert.AreEqual(3, LoadHeading.FaceTowards(Yaw(pod.Go), 4, op), "face 3 towards the operator");
            Assert.IsTrue(ItemHeading.TryGet(pod.Go, out float heading));
            Assert.AreEqual(0f, ItemHeading.OffSquare(heading, 4, op), 1e-3f, "square");
            ItemHeading.Forget(pod.Go);
        }

        [Test]
        public void TwoFaceStepsInOnePresentationEndWithTheSecondFaceTowardsTheOperator()
        {
            var (ps, stationView, view, pod, robot) = PodAtTheBay("1", "3", "2");
            float op = stationView.PresentationYaw(robot.transform.position);
            ItemHeading.Set(pod.Go, LoadHeading.HeadingPresenting(1, 4, op));
            var first = ps.FaceTurnOf(pod.Item);
            Assert.IsNotNull(first, "the first line's step");
            view.Animate(first.End, 1);
            Assert.AreEqual(LoadHeading.FaceNumber(first.To, 4), LoadHeading.FaceTowards(Yaw(pod.Go), 4, op), "the first face after the first step");

            bayClock.AdvanceClock(100);   // the second line's step, same presentation
            var second = ps.FaceTurnOf(pod.Item);
            Assert.IsNotNull(second);
            Assert.AreNotSame(first, second, "a second step in the same visit");
            Assert.AreNotEqual(first.To, second.To);
            Assert.IsTrue(view.HeldOnCarrier(), "still at the bay, on its carrier");
            view.Animate(second.Start, 1);
            Assert.AreEqual(LoadHeading.FaceNumber(first.To, 4), LoadHeading.FaceTowards(Yaw(pod.Go), 4, op), "from the first face");
            view.Animate(second.End, 1);
            Assert.AreEqual(LoadHeading.FaceNumber(second.To, 4), LoadHeading.FaceTowards(Yaw(pod.Go), 4, op),
                            "the second face towards the operator at the end of the second step");
            Assert.IsTrue(ItemHeading.TryGet(pod.Go, out float heading));
            SameHeading(LoadHeading.HeadingPresenting(LoadHeading.FaceNumber(second.To, 4), 4, op), heading, "kept as the heading");
            ItemHeading.Forget(pod.Go);
        }

        [Test]
        public void AContainerAMemberCarriesIsAlwaysDrawnOnThatMemberWhateverPlaceListsIt()
        {
            var (ps, _, view, pod, robot) = PodAtTheBay("1", "1");
            var frame = new GameObject("CarrySocket").transform;
            frame.SetParent(pod.Go.transform, false);
            frame.localPosition = new Vector3(0f, 0.4f, 0f);
            view.Animate(20, 1);
            Assert.IsTrue(UnityVehicleAnimator.DrawsOnCarrier(pod.Item), "held at the bay on its carrier: the member draws it");
            Vector3 onRobot = pod.Go.transform.position;
            // a place that also lists it (a queue, a cell, the station's bins) must not move it
            var cell = Make("Cell").AddComponent<UnityQueue>();
            cell.transform.position = new Vector3(-3.4f, 0f, 0f);
            ItemLayout.Arrange(cell, new[] { pod.Item }, QueueLayoutMode.Grid, 1.5f, Vector2.zero, null, 0f);
            Assert.AreEqual(0f, Vector3.Distance(onRobot, pod.Go.transform.position), 1e-4f, "the place leaves it on its carrier");
            Assert.IsTrue(UnityPickingStation.SourceOnCarrier(ps, ps.GetReturnsPort()), "leaving by the returns port: still on its carrier");
            Assert.IsFalse(UnityVehicleAnimator.DrawsOnCarrier(new Item(0)), "an item nobody carries: its place draws it");
        }

        private SimClock bayClock;   // the clock of the last PodAtTheBay

        // the pod presented at the bay (t = 20), held on its carrier's view, with its carrier kept under it
        private (PickingStation ps, UnityPickingStation stationView, UnityVehicleAnimator view, (Item Item, GameObject Go) pod, GameObject robot)
            PodAtTheBay(string podFace, string orderFace, string secondFace = null)
        {
            var clock = new SimClock(7);
            bayClock = clock;
            var f = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
            f.BuildModel(PodAtPickingStation(podFace, orderFace, secondFace));
            f.StartModel();
            var team = f.Teams["fleet"];
            var ps = (PickingStation)f.GetElement("ps");
            var stationView = Make("PickingStation").AddComponent<UnityPickingStation>();
            stationView.transform.position = new Vector3(6f, 0f, 1f);
            stationView.Bind(ps);
            ps.GetStockPort().vElement = stationView;
            var robot = Make("AGV");
            robot.transform.position = new Vector3(3f, 0f, 1f);
            var table = new GameObject("LoadSocket").transform;
            table.SetParent(robot.transform, false);
            table.localPosition = new Vector3(0f, 0.36f, 0f);
            var view = robot.AddComponent<UnityVehicleAnimator>();
            view.Bind(f.Executors[0], null, Vector3.zero);
            view.Holds = team.Holds;
            view.loadKeepsHeading = true;
            clock.AdvanceClock(20);
            var hold = team.Holds.HeldBy(f.Executors[0]);
            Assert.IsNotNull(hold, "the carrier is kept under the pod at the bay");
            var pod = Make("ShelfPod");
            hold.Item.vItem = pod;
            return (ps, stationView, view, (hold.Item, pod), robot);
        }

        [Test]
        public void AMemberTurnsOverTheTurnTimeInsteadOfSnapping()
        {
            Quaternion from = Quaternion.identity, to = Quaternion.Euler(0f, 90f, 0f);
            // the turn runs from 10 to 11.5, the segment starts at 11.5
            Assert.AreEqual(0f, Quaternion.Angle(from, LoadHeading.TurnPose(from, to, 11.5, 1.5, 10.0)), 1e-3f, "starts at the old heading");
            Assert.AreEqual(45f, Quaternion.Angle(from, LoadHeading.TurnPose(from, to, 11.5, 1.5, 10.75)), 1e-2f, "half-way at mid-turn");
            Assert.AreEqual(0f, Quaternion.Angle(to, LoadHeading.TurnPose(from, to, 11.5, 1.5, 11.5)), 1e-3f, "facing the track as it drives off");
            Assert.AreEqual(0f, Quaternion.Angle(to, LoadHeading.TurnPose(from, to, 11.5, 0, 10.0)), 1e-3f, "no turn time: snaps");
        }

        [Test]
        public void ALoadWithACarrySocketRestsThatSocketOnTheCarrier()
        {
            // a shelf pod: pivot on the floor, its frame (carry socket) 0.42 m up
            var pod = Make("ShelfPod");
            var socket = new GameObject("CarrySocket").transform;
            socket.SetParent(pod.transform, false);
            socket.localPosition = new Vector3(0f, 0.42f, 0f);
            Assert.AreSame(socket, LoadHeading.FindSocket(pod.transform, "CarrySocket"));
            Assert.IsNull(LoadHeading.FindSocket(pod.transform, "Other"));
            // a rigged person (a patient on a bed) holds things at its CarrySocket bone: not where it rests
            var person = Make("Patient");
            new GameObject("Body").AddComponent<SkinnedMeshRenderer>().transform.SetParent(person.transform, false);
            new GameObject("CarrySocket").transform.SetParent(person.transform, false);
            Assert.IsNull(LoadHeading.FindSocket(person.transform, "CarrySocket"));

            var lift = new Vector3(4f, 0.43f, 2f);   // the robot's LoadSocket, raised
            LoadHeading.PlaceBySocket(pod.transform, socket, lift, Quaternion.Euler(0f, 30f, 0f));
            Assert.AreEqual(0f, Vector3.Distance(lift, socket.position), 1e-4f, "the socket on the lift table");
            Assert.AreEqual(0.01f, pod.transform.position.y, 1e-4f, "the pod 0.42 m below it, not its pivot on the table");
            Assert.AreEqual(30f, pod.transform.eulerAngles.y, 1e-3f);

            // an off-centre socket: the turn is taken first, then the socket placed
            socket.localPosition = new Vector3(0.2f, 0.42f, 0f);
            LoadHeading.PlaceBySocket(pod.transform, socket, lift, Quaternion.Euler(0f, 90f, 0f));
            Assert.AreEqual(0f, Vector3.Distance(lift, socket.position), 1e-4f);

            // a carrier held under a load standing on the floor: its LoadSocket under the load's carry socket
            var robot = Make("AGV");
            var load = new GameObject("LoadSocket").transform;
            load.SetParent(robot.transform, false);
            load.localPosition = new Vector3(0f, 0.36f, 0.1f);
            Vector3 at = LoadHeading.CarrierUnder(robot.transform, load, socket);
            Assert.AreEqual(socket.position.x, at.x, 1e-4f);
            Assert.AreEqual(socket.position.z - 0.1f, at.z, 1e-4f);
            Assert.AreEqual(0f, at.y, 1e-4f, "it stays on the floor");
        }

        [Test]
        public void ALoadAMemberCarriesOrHoldsFollowsThatMemberInEveryStateAndNoOtherViewDrawsIt()
        {
            // carry → held in a cell → carried on → held → carried on → unloaded at the station → carried to the sink, with a
            // second member (another view) in the team; both views drawn every sample, in both orders
            var cfg = HeldChain();
            cfg.ResourceTeams[0].Members.Add(new ResourceMemberConfig { Name = "m2" });
            var clock = new SimClock(7);
            var f = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
            f.BuildModel(cfg);
            f.StartModel();
            var team = f.Teams["fleet"];
            var views = new List<(UnityVehicleAnimator view, Transform table)>();
            for (int k = 0; k < f.Executors.Count; k++)
            {
                var robot = Make("AGV" + k);
                robot.transform.position = new Vector3(10f * k, 0f, 0f);   // far apart: a load drawn by the wrong one shows
                var table = new GameObject("LoadSocket").transform;
                table.SetParent(robot.transform, false);
                table.localPosition = new Vector3(0f, 0.36f, 0f);
                var view = robot.AddComponent<UnityVehicleAnimator>();
                view.Bind(f.Executors[k], null, Vector3.zero);
                view.Holds = team.Holds;
                view.heldLift = UnityVehicleAnimator.HeldLift.Raised;
                views.Add((view, table));
            }
            var pod = Make("ShelfPod");
            var frame = new GameObject("CarrySocket").transform;
            frame.SetParent(pod.transform, false);
            frame.localPosition = new Vector3(0f, 0.4f, 0f);
            Item load = null;
            int owned = 0;
            for (double t = 0; t <= 30; t += 0.25)
            {
                clock.AdvanceClock(t);
                foreach (var ex in f.Executors)
                    foreach (var it in ex.Carried) if (load == null) { load = it; load.vItem = pod; }
                for (int order = 0; order < 2; order++)
                {
                    for (int k = 0; k < views.Count; k++) views[order == 0 ? k : views.Count - 1 - k].view.Animate(t, 1);
                    if (load == null) continue;
                    foreach (var (view, table) in views)
                        if (view.Draws(load))
                        {
                            owned++;
                            Assert.AreEqual(0f, Vector3.Distance(frame.position, table.position), 1e-3f,
                                            $"t = {t}: the load on its member's lift table (drawn in order {order})");
                        }
                }
            }
            Assert.Greater(owned, 20, "the load was carried or held over the run");
        }

        [Test]
        public void ALoadSetDownLateInTheUnloadStaysOnItsMemberUntilThePlaceHasIt()
        {
            // a frame while travelling loaded, the next one already past the set-down point of the unload (a slow frame
            // rate): the member, which still carries the load, draws it where it now stands
            double travel = double.NaN, unloading = double.NaN;
            {
                var probe = new SimClock(7);
                var pf = new SimuLean.Headless.HeadlessModelFactory(probe, enableLogging: false);
                pf.BuildModel(HeldChain());
                pf.StartModel();
                var m = pf.Executors[0];
                for (double t = 0; t <= 30 && double.IsNaN(unloading); t += 0.05)
                {
                    probe.AdvanceClock(t);
                    if (m.Carried.Count == 0) continue;
                    if (m.CurrentLeg != null) travel = t;
                    else if (!double.IsNaN(travel) && m.CurrentStep?.Kind == StepKind.Unload
                             && (t - m.StepStartTime) / (m.StepEndTime - m.StepStartTime) >= 0.7) unloading = t;
                }
            }
            Assert.IsFalse(double.IsNaN(unloading), "the carrier unloads after a loaded move");

            var clock = new SimClock(7);
            var f = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
            f.BuildModel(HeldChain());
            f.StartModel();
            var member = f.Executors[0];
            var robot = Make("AGV");
            var table = new GameObject("LoadSocket").transform;
            table.SetParent(robot.transform, false);
            table.localPosition = new Vector3(0f, 0.36f, 0f);
            var view = robot.AddComponent<UnityVehicleAnimator>();
            view.Bind(member, null, Vector3.zero);
            view.Holds = f.Teams["fleet"].Holds;
            var pod = Make("ShelfPod");
            var frame = new GameObject("CarrySocket").transform;
            frame.SetParent(pod.transform, false);
            frame.localPosition = new Vector3(0f, 0.4f, 0f);

            clock.AdvanceClock(travel);
            member.Carried[0].vItem = pod;
            view.Animate(travel, 1);
            robot.transform.position += new Vector3(5f, 0f, 0f);   // where the move ended (no network: the view keeps it)
            clock.AdvanceClock(unloading);
            Assert.AreEqual(StepKind.Unload, member.CurrentStep?.Kind, "unloading, past the set-down point");
            Assert.IsTrue(member.Carried.Count > 0 && member.Carried[0].vItem == (object)pod, "the member still carries it");
            view.Animate(unloading, 1);
            Assert.IsTrue(UnityVehicleAnimator.DrawsOnCarrier(member.Carried[0]), "no place draws it");
            Assert.AreEqual(0f, Vector3.Distance(frame.position, table.position), 1e-3f, "drawn on its member, not where it was");
        }

        // HeldChain with a second member m2 and a view per member (10 m apart, lift tables), the pod's visual with its carry
        // socket; the model started, not advanced
        private (SimClock clock, SimuLean.Headless.HeadlessModelFactory f, List<(UnityVehicleAnimator view, Transform table)> views, GameObject pod)
            TwoMembersOnTheHeldChain()
        {
            var cfg = HeldChain();
            cfg.ResourceTeams[0].Members.Add(new ResourceMemberConfig { Name = "m2" });
            var clock = new SimClock(7);
            var f = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
            f.BuildModel(cfg);
            f.StartModel();
            var views = new List<(UnityVehicleAnimator, Transform)>();
            for (int k = 0; k < f.Executors.Count; k++)
            {
                var robot = Make("AGV" + k);
                robot.transform.position = new Vector3(10f * k, 0f, 0f);
                var table = new GameObject("LoadSocket").transform;
                table.SetParent(robot.transform, false);
                table.localPosition = new Vector3(0f, 0.36f, 0f);
                var view = robot.AddComponent<UnityVehicleAnimator>();
                view.Bind(f.Executors[k], null, Vector3.zero);
                view.Holds = f.Teams["fleet"].Holds;
                views.Add((view, table));
            }
            var pod = Make("ShelfPod");
            var frame = new GameObject("CarrySocket").transform;
            frame.SetParent(pod.transform, false);
            frame.localPosition = new Vector3(0f, 0.4f, 0f);
            return (clock, f, views, pod);
        }

        private static (TaskExecutor carrier, Item load) CarrierOfTheOnlyLoad(SimuLean.Headless.HeadlessModelFactory f)
        {
            foreach (var ex in f.Executors) if (ex.Carried.Count > 0) return (ex, ex.Carried[0]);
            return (null, null);
        }

        [Test]
        public void AMemberStoppedAsANewStepBeginsDrawsNothingItDoesNotCarry()
        {
            var (clock, f, views, pod) = TwoMembersOnTheHeldChain();
            // m2 (busy with its own task from t = 0, so m1 carries the pod): load X (2), hold, then load Z (4)
            TaskExecutor m2 = f.Executors[1];
            var x = new Item(0);
            var z = new Item(0);
            bool go = false;
            var task = new TaskSequence(TaskType.Transport, null, "own")
                .Load(x, () => 2).HoldUntil(() => go).Load(z, () => 4);
            m2.Execute(task);
            var m2View = views[1].view;
            clock.AdvanceClock(1.5);
            m2View.Animate(1.5, 1);                  // three quarters through loading X: a fraction of 0.75 for that step
            clock.AdvanceClock(3);                    // X loaded, holding
            var stop = m2.Stop(new StopRequest(ElementState.STOPPED, StopMode.Immediate));
            Assert.IsTrue(m2.IsWorkPaused, "stopped: its work stands still");
            go = true;
            Assert.IsTrue(m2.Continue(), "its next step, loading Z, begins while it is stopped");
            Assert.AreEqual(StepKind.Load, m2.CurrentStep.Kind);
            Assert.AreSame(z, m2.CurrentStep.Item);

            var zView = Make("Z");
            zView.transform.position = new Vector3(50f, 0f, 0f);   // where its place left it
            z.vItem = zView;
            clock.AdvanceClock(18);                   // m1 carries the pod to the sink; m2 still stopped
            var (carrier, load) = CarrierOfTheOnlyLoad(f);
            Assert.AreSame(f.Executors[0], carrier, "m1 carries the pod");
            load.vItem = pod;
            Transform m1Table = views[0].table;
            Transform frame = pod.transform.GetChild(0);
            for (int order = 0; order < 2; order++)
                for (double t = 18; t <= 19; t += 0.25)
                {
                    if (order == 0) { views[0].view.Animate(t, 1); m2View.Animate(t, 1); }
                    else { m2View.Animate(t, 1); views[0].view.Animate(t, 1); }
                    Assert.AreEqual(new Vector3(50f, 0f, 0f), zView.transform.position,
                                    $"t = {t}: the stopped member has not picked Z up — it does not draw it (no fraction kept from loading X)");
                    Assert.IsFalse(m2View.Draws(z));
                    Assert.AreEqual(0f, Vector3.Distance(frame.position, m1Table.position), 1e-3f, $"t = {t}: the pod stays on its carrier");
                }
            m2.Resume(stop);
        }

        [Test]
        public void AMemberAboutToPickUpALoadAnotherMemberCarriesDoesNotDrawIt()
        {
            var (clock, f, views, pod) = TwoMembersOnTheHeldChain();
            clock.AdvanceClock(18);                   // m1 carries the pod to the sink
            var (carrier, load) = CarrierOfTheOnlyLoad(f);
            Assert.IsNotNull(carrier);
            load.vItem = pod;
            int other = carrier == f.Executors[0] ? 1 : 0;
            var taker = f.Executors[other];
            Assert.IsTrue(taker.IsAvailable, "the other member is free");
            taker.Execute(new TaskSequence(TaskType.Transport, null, "take").Load(load, () => 10));   // 18 … 28
            Transform carrierTable = views[1 - other].table, frame = pod.transform.GetChild(0);
            for (int order = 0; order < 2; order++)
                foreach (double t in new[] { 23.0, 25.0, 27.5 })   // past half-way through its load step
                {
                    var first = order == 0 ? views[other].view : views[1 - other].view;
                    var second = order == 0 ? views[1 - other].view : views[other].view;
                    first.Animate(t, 1);
                    second.Animate(t, 1);
                    Assert.AreEqual(0f, Vector3.Distance(frame.position, carrierTable.position), 1e-3f,
                                    $"t = {t}, order {order}: the pod stays on the member that has it until the hand-over");
                }
        }

        // One pod, one carrier kept with it (abstract team): cell → q1 (3) → q2 (5) → station (7, process 10) → sink (20).
        private static SimulationConfig HeldChain()
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 40 };
            var src = new ElementConfig("src", "Source", "src");
            src.Set("mode", "Schedule");
            src.Set("arrivalsTable", new Dictionary<string, List<string>>
                { ["Time"] = new List<string> { "0" }, ["Name"] = new List<string> { "Pod" }, ["Q"] = new List<string> { "1" } });
            c.Elements.Add(src);
            ElementConfig Carried(ElementConfig e, bool keep)
            {
                e.Set("transportBy.team", "fleet");
                if (keep) e.Set("transportBy.release", "WhenItemLeaves");
                e.Set("transportBy.travelTime", "Constant~2");
                e.Set("transportBy.loadTime", "Constant~1");
                e.Set("transportBy.unloadTime", "Constant~1");
                c.Elements.Add(e);
                return e;
            }
            ElementConfig Q(string id) { var e = new ElementConfig(id, "Queue", id); e.Set("capacity", id == "cell" ? 10 : 1); return e; }
            Carried(Q("cell"), true); Carried(Q("q1"), true); Carried(Q("q2"), true);
            var st = new ElementConfig("st", "MultiServer", "st");
            st.Set("capacity", 1);
            st.Set("delayStrategy.strategyType", "Constant");
            st.Set("delayStrategy.constantValue", 10.0);
            Carried(st, false);
            c.Elements.Add(new ElementConfig("sink", "Sink", "sink"));
            foreach (var (a, b) in new[] { ("src", "cell"), ("cell", "q1"), ("q1", "q2"), ("q2", "st"), ("st", "sink") })
                c.Connections.Add(new ConnectionConfig(a, b, "General"));
            var team = new ResourceTeamConfig { Id = "fleet", Name = "fleet" };
            team.Members.Add(new ResourceMemberConfig { Name = "m1" });
            c.ResourceTeams.Add(team);
            return c;
        }

        [Test]
        public void AMemberKeptUnderItsLoadIsDrawnUnderItAndCarriesItOnFromPlaceToPlace()
        {
            var clock = new SimClock(7);
            var f = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
            f.BuildModel(HeldChain());
            f.StartModel();
            var team = f.Teams["fleet"];
            var member = f.Executors[0];

            // the member's view: a robot with a lift table (LoadSocket) 0.36 m up, 0.1 m ahead of its pivot
            var robot = Make("AGV");
            var table = new GameObject("LoadSocket").transform;
            table.SetParent(robot.transform, false);
            table.localPosition = new Vector3(0f, 0.36f, 0.1f);
            var view = robot.AddComponent<UnityVehicleAnimator>();
            view.Bind(member, null, Vector3.zero);
            view.Holds = team.Holds;
            // the pod: pivot on the floor, its frame (carry socket) 0.4 m up
            var pod = Make("ShelfPod");
            var frame = new GameObject("CarrySocket").transform;
            frame.SetParent(pod.transform, false);
            frame.localPosition = new Vector3(0f, 0.4f, 0f);

            clock.AdvanceClock(10);   // HELD under the pod at the station
            var hold = team.Holds.HeldBy(member);
            Assert.IsNotNull(hold, "kept with its load");
            Assert.AreEqual("st", hold.At?.Name);
            hold.Item.vItem = pod;
            pod.transform.position = new Vector3(6f, 0f, 2f);   // where the station draws it
            view.Animate(10, 1);
            Assert.AreSame(pod, view.HeldLoad());
            Assert.AreEqual(frame.position.x, table.position.x, 1e-4f, "its lift table under the pod's frame (x)");
            Assert.AreEqual(frame.position.z, table.position.z, 1e-4f, "and (z)");
            Assert.AreEqual(0f, robot.transform.position.y, 1e-4f, "on the floor");
            Assert.AreEqual(new Vector3(6f, 0f, 2f), pod.transform.position, "Lowered: the pod stands where the station drew it");

            view.heldLift = UnityVehicleAnimator.HeldLift.Raised;
            view.Animate(10, 1);
            Assert.AreEqual(0f, Vector3.Distance(frame.position, table.position), 1e-4f, "Raised: the pod kept on the lift table");
            Assert.AreEqual(6f, pod.transform.position.x, 1e-4f, "right above where it stood");

            clock.AdvanceClock(18);   // carrying it from the station to the sink
            Assert.IsNull(view.HeldLoad(), "on the move: no longer standing under a load in a place");
            view.heldLift = UnityVehicleAnimator.HeldLift.Lowered;
            view.Animate(18, 1);
            Assert.AreEqual(0f, Vector3.Distance(frame.position, table.position), 1e-4f, "the pod rides on the lift table again");
        }

        // One pod (stock_A 100) carried, kept, from a queue cell into a goods-to-person picking station's stock port; one
        // order (a line of A, 50 to pick) waiting; the pod goes back by the returns port on the same carrier.
        // With faces: the pod shows podFace, the order's line asks orderFace (labels face / face_A); a turn takes 1 + 1 per
        // quarter turn.
        private static SimulationConfig PodAtPickingStation(string podFace = null, string orderFace = null, string secondFace = null)
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 120 };
            ElementConfig Schedule(string id, string name, string label, string faceLabel, string face, params (string column, string value)[] extra)
            {
                var e = new ElementConfig(id, "Source", id);
                e.Set("mode", "Schedule");
                var table = new Dictionary<string, List<string>>
                    { ["Time"] = new List<string> { "0" }, ["Name"] = new List<string> { name }, ["Q"] = new List<string> { "1" },
                      [label] = new List<string> { label == "stock_A" ? "100" : "1" } };
                if (face != null) table[faceLabel] = new List<string> { face };
                foreach (var (column, value) in extra) table[column] = new List<string> { value };
                e.Set("arrivalsTable", table);
                c.Elements.Add(e);
                return e;
            }
            void Carried(ElementConfig e, string release)
            {
                e.Set("transportBy.team", "fleet");
                if (release != null) e.Set("transportBy.release", release);
                e.Set("transportBy.travelTime", "Constant~2");
                e.Set("transportBy.loadTime", "Constant~1");
                e.Set("transportBy.unloadTime", "Constant~1");
            }
            // with secondFace: a second line (SKU B, that face) in the same presentation
            var none = new (string, string)[0];
            Schedule("pods", "Pod", "stock_A", "face", podFace, secondFace != null ? new[] { ("stock_B", "100") } : none);
            Schedule("orders", "Order", "pick_A", "face_A", orderFace,
                     secondFace != null ? new[] { ("pick_B", "1"), ("face_B", secondFace) } : none);
            var cell = new ElementConfig("cell", "Queue", "cell");
            cell.Set("capacity", 1);
            Carried(cell, "WhenItemLeaves");
            c.Elements.Add(cell);
            var ps = new ElementConfig("ps", "PickingStation", "ps");
            ps.Set("sourceContainers", true);
            ps.Set("useContainerLabels", true);
            ps.Set("labelPrefix", "pick_");
            ps.Set("stockCapacity", 1);
            ps.Set("lineTime.strategyType", "Constant");
            ps.Set("lineTime.constantValue", 50.0);
            ps.Set("delayStrategy.strategyType", "Constant");
            ps.Set("delayStrategy.constantValue", 1.0);
            ps.Set("transportOrders", false);
            ps.Set("faceTurnTime", 1.0);
            ps.Set("faceTurnBaseTime", 1.0);
            Carried(ps, null);
            c.Elements.Add(ps);
            c.Elements.Add(new ElementConfig("done", "Sink", "done"));
            c.Elements.Add(new ElementConfig("back", "Sink", "back"));
            c.Connections.Add(new ConnectionConfig("pods", "cell", "General"));
            c.Connections.Add(new ConnectionConfig("cell", "ps", "StockInput"));
            c.Connections.Add(new ConnectionConfig("orders", "ps", "General"));
            c.Connections.Add(new ConnectionConfig("ps", "done", "General"));
            c.Connections.Add(new ConnectionConfig("ps", "back", "ReturnsOutput"));
            var team = new ResourceTeamConfig { Id = "fleet", Name = "fleet" };
            team.Members.Add(new ResourceMemberConfig { Name = "m1" });
            c.ResourceTeams.Add(team);
            return c;
        }

        [Test]
        public void ASourceContainerHeldAtAPickingStationStaysOnItsCarrierAtTheBay()
        {
            var clock = new SimClock(7);
            var f = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
            f.BuildModel(PodAtPickingStation());
            f.StartModel();
            var team = f.Teams["fleet"];
            var member = f.Executors[0];
            var ps = (PickingStation)f.GetElement("ps");

            var stationView = Make("PickingStation").AddComponent<UnityPickingStation>();
            stationView.Bind(ps);
            ps.GetStockPort().vElement = stationView;   // the stock port's view is its station's, as in a scene run

            var robot = Make("AGV");
            robot.transform.position = new Vector3(3f, 0f, 1f);   // its node (no network: it stays where it stands)
            var table = new GameObject("LoadSocket").transform;
            table.SetParent(robot.transform, false);
            table.localPosition = new Vector3(0f, 0.36f, 0.1f);
            var view = robot.AddComponent<UnityVehicleAnimator>();
            view.Bind(member, null, Vector3.zero);
            view.Holds = team.Holds;
            var pod = Make("ShelfPod");
            var frame = new GameObject("CarrySocket").transform;
            frame.SetParent(pod.transform, false);
            frame.localPosition = new Vector3(0f, 0.4f, 0f);
            pod.transform.position = new Vector3(5.6f, 0f, 1f);   // where the station's work socket would be (2.6 m away)

            clock.AdvanceClock(20);   // presented at the bay, being picked
            var hold = team.Holds.HeldBy(member);
            Assert.IsNotNull(hold, "the carrier is kept under the pod at the bay");
            Assert.AreSame(ps.GetStockPort(), hold.At);
            hold.Item.vItem = pod;

            Assert.IsTrue(UnityPickingStation.SourceOnCarrier(ps, ps.GetStockPort()), "a source container at the stock port stays on its carrier");
            Assert.IsFalse(UnityPickingStation.SourceOnCarrier(ps, ps), "the order container stands on the station's sockets");
            view.Animate(20, 1);
            Assert.IsTrue(view.HeldOnCarrier());
            Assert.AreEqual(3f, robot.transform.position.x, 1e-4f, "the member stays at its node (x)");
            Assert.AreEqual(1f, robot.transform.position.z, 1e-4f, "and (z), not under the work socket");
            Assert.AreEqual(0f, Vector3.Distance(frame.position, table.position), 1e-4f, "the pod rides on its lift table at the bay");

            ps.SourceContainers = false;   // a station picking from stock items: the place draws what it holds
            Assert.IsFalse(UnityPickingStation.SourceOnCarrier(ps, ps.GetStockPort()));
            ps.SourceContainers = true;
        }

        // A pallet truck (a 1 m body along its +Z, the tiller end) walked by a person 0.75 m off its centre at the tiller,
        // facing +Z, on a two-way track A (x 0) → B (x 10) driven either end first; the truck stands facing +X (tiller
        // first) or -X (forks first) and drives to B. Returns the driver, or null with withDriver off.
        private (TaskExecutor member, SimClock clock, GameObject truck, Transform driver, UnityVehicleAnimator view) WalkedTruck(
            float facing, UnityVehicleAnimator.WalkerSide side, bool withDriver = true)
        {
            var net = new TransportNetwork();
            net.AddNode("A", 0, 0, 0);
            net.AddNode("B", 10, 0, 0);
            net.AddTrack("A", "B", 10, true, TrackType.TravelPath);
            var traffic = new TrafficControl(net);
            var clock = new SimClock(1);
            var member = new TaskExecutor("Truck", clock, ResourceMode.Spatial)
            {
                HomeNode = "A",
                TravelModel = new TrafficNetworkTravel(new NetworkTravel(net, 1), traffic) { Bidirectional = true },
            };
            traffic.AddMember(member);
            traffic.Reset();
            member.Start();
            var truck = Make("PalletTruckOperator");
            truck.transform.rotation = Quaternion.Euler(0f, facing, 0f);
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.transform.SetParent(truck.transform, false);
            body.transform.localScale = new Vector3(0.6f, 0.3f, 1f);
            Transform driver = null;
            if (withDriver)
            {
                driver = new GameObject("Driver").transform;
                driver.SetParent(truck.transform, false);
                driver.localPosition = new Vector3(0f, 0f, 0.75f);
                driver.gameObject.AddComponent<OperatorAppearance>();
            }
            var view = truck.AddComponent<UnityVehicleAnimator>();
            view.walker = side;
            view.Bind(member, net, Vector3.zero);
            member.Execute(new TaskSequence(TaskType.Transport).Travel("B"));
            return (member, clock, truck, driver, view);
        }

        private static void Drive(SimClock clock, UnityVehicleAnimator view, double t)
        {
            clock.AdvanceClock(t);
            view.Animate(t, 1);
        }

        [Test]
        public void APulledTruckDrivenForksFirstHasItsDriverAheadFacingTheMotion()
        {
            var (member, clock, truck, driver, view) = WalkedTruck(-90f, UnityVehicleAnimator.WalkerSide.Pulls);
            Drive(clock, view, 5);
            Assert.IsNotNull(member.CurrentLeg, "driving");
            Assert.Greater(Vector3.Dot(truck.transform.forward, Vector3.left), 0.99f, "forks first: the truck keeps facing -X");
            Assert.Greater(Vector3.Dot(driver.forward, Vector3.right), 0.99f, "the driver faces the motion (+X)");
            Assert.AreEqual(0.75f, driver.position.x - truck.transform.position.x, 1e-3f,
                            "ahead of the forks, as far off the truck as at the tiller");

            Drive(clock, view, 30);
            Assert.AreEqual("B", member.Location, "arrived");
            Assert.AreEqual(new Vector3(0f, 0f, 0.75f), driver.localPosition, "parked: back at the tiller");
            Assert.AreEqual(0f, Quaternion.Angle(Quaternion.identity, driver.localRotation), 1e-3f, "in the prefab's pose");
        }

        [Test]
        public void APushedTruckDrivenForksFirstHasItsWalkerBehindFacingTheMotion()
        {
            var (_, clock, truck, driver, view) = WalkedTruck(-90f, UnityVehicleAnimator.WalkerSide.Pushes);
            Drive(clock, view, 5);
            Assert.Greater(Vector3.Dot(driver.forward, Vector3.right), 0.99f, "facing the motion");
            Assert.AreEqual(-0.75f, driver.position.x - truck.transform.position.x, 1e-3f, "behind the truck");
        }

        [Test]
        public void ATruckDrivenTillerFirstKeepsItsDriverAtTheTiller()
        {
            var (_, clock, truck, driver, view) = WalkedTruck(90f, UnityVehicleAnimator.WalkerSide.Pulls);
            Drive(clock, view, 5);
            Assert.Greater(Vector3.Dot(truck.transform.forward, Vector3.right), 0.99f, "tiller first");
            Assert.AreEqual(new Vector3(0f, 0f, 0.75f), driver.localPosition, "the prefab's place");
            Assert.AreEqual(0f, Quaternion.Angle(Quaternion.identity, driver.localRotation), 1e-3f, "and pose");
        }

        [Test]
        public void AVehicleWithoutAWalkerDrivesForksFirstUnchanged()
        {
            // the default: a person on board keeps the prefab's pose whichever end leads
            var (_, clock, truck, driver, view) = WalkedTruck(-90f, UnityVehicleAnimator.WalkerSide.None);
            Drive(clock, view, 5);
            Assert.Greater(Vector3.Dot(truck.transform.forward, Vector3.left), 0.99f, "forks first");
            Assert.AreEqual(new Vector3(0f, 0f, 0.75f), driver.localPosition);
            Assert.AreEqual(0f, Quaternion.Angle(Quaternion.identity, driver.localRotation), 1e-3f);

            // set, but no person in the vehicle: it drives as a vehicle without the setting
            var (_, clock2, truck2, _, view2) = WalkedTruck(-90f, UnityVehicleAnimator.WalkerSide.Pulls, withDriver: false);
            Drive(clock2, view2, 5);
            Assert.Greater(Vector3.Dot(truck2.transform.forward, Vector3.left), 0.99f, "forks first, as without the setting");
            Assert.AreEqual(5f, truck2.transform.position.x, 1e-3f, "half-way");
        }
    }
}
