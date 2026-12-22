using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Headless;
using SimuLean.Serialization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// Room presets (<see cref="Healthcare.HealthcareRoomPresets"/>, <see cref="WorkplacePresets"/>): each is in the Library,
    /// places a plain group with one element whose models give it a place per patient or part (the service rule draws it),
    /// its floor zone, its shell, its sign and the team that serves it; placed and connected, each runs headless.
    /// </summary>
    public class RoomPresetsTests
    {
        private static readonly string[] HealthcareRooms =
        {
            "Small Waiting Room", "Large Waiting Room", "Consultation Box", "Triage Room", "Majors Bay Row", "Resus Bay",
            "Imaging Room", "Operating Theatre", "Pre-op Bay Row", "Recovery Bay Row", "Ward Bed Row",
        };
        private static readonly string[] Workplaces = { "Operator Workstation", "Inspection Bench" };

        // the rooms whose kit shell is four walls with a door in front (bay rows are open onto the corridor, the theatre
        // model is its own room)
        private static readonly string[] Walled = { "Small Waiting Room", "Large Waiting Room", "Consultation Box", "Triage Room", "Resus Bay", "Imaging Room" };

        private Scene scene;
        private bool temporary;
        private HashSet<GameObject> before;

        [SetUp]
        public void SetUp()
        {
            var active = SceneManager.GetActiveScene();
            temporary = !string.IsNullOrEmpty(active.path);
            scene = temporary ? EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive) : active;
            if (temporary) SceneManager.SetActiveScene(scene);
            before = new HashSet<GameObject>(scene.GetRootGameObjects());
        }

        [TearDown]
        public void TearDown()
        {
            if (temporary) EditorSceneManager.CloseScene(scene, true);
            // the Test Runner's own scene: only what the test added (its clock from the scene set-up stays for the next fixtures)
            else foreach (var go in scene.GetRootGameObjects()) if (!before.Contains(go)) Object.DestroyImmediate(go);
        }

        private static GameObject Place(string name, string pack)
        {
            var entry = SimuLeanWindow.CollectEntries().FirstOrDefault(e => e.Name == name && e.Pack == pack);
            Assert.IsNotNull(entry, $"'{name}' is not in the library's {pack} pack");
            Assert.AreEqual("Presets", entry.Group, name);
            Assert.IsNull(entry.VariantOf, $"{name}: a room, not a variant of one element");
            var go = SimuLeanWindow.Place(entry, Vector3.zero);
            Assert.IsNotNull(go, $"'{name}' created nothing");
            return go;
        }

        private static SElement TheElement(GameObject room)
        {
            Assert.IsNull(room.GetComponent<SElement>(), $"{room.name}: the room stays a plain group");
            var elements = room.GetComponentsInChildren<SElement>();
            Assert.AreEqual(1, elements.Length, $"{room.name}: one element to connect");
            Assert.AreEqual(1f, Vector3.Dot(elements[0].transform.forward, room.transform.forward), 1e-4f, $"{room.name}: unturned (the model frame)");
            return elements[0];
        }

        private static int Count(Component under, PlaceRole role, PlacePose? pose = null)
            => under.GetComponentsInChildren<Transform>(true).Count(t => ServicePlaces.Is(t, role, pose));

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void EveryRoomIsAWiredRoomWithPlaces()
        {
            foreach (var (name, pack) in HealthcareRooms.Select(n => (n, SimuLeanPacks.Healthcare))
                                                        .Concat(Workplaces.Select(n => (n, SimuLeanPacks.Core))))
            {
                var room = Place(name, pack);
                var element = TheElement(room);
                Assert.IsTrue(ServiceRule.Applies(element), $"{name}: the service rule draws its items (its models have places)");
                Assert.IsNotNull(room.GetComponentInChildren<UnityFloorZone>(), $"{name}: its floor zone");
                Assert.AreEqual("{name}", element.GetComponent<UnityElementLabel>()?.text, $"{name}: its sign");
                var team = element.GetComponent<UnityMultiServer>()?.processBy?.team;
                if (team != null)
                {
                    Assert.AreEqual(room.transform, team.transform.parent, $"{name}: its team comes with it");
                    Assert.Greater(team.members.Count, 0, name);
                }
                var walls = room.GetComponentsInChildren<UnityModularStrip>().Where(s => s.GetComponentInParent<SElement>() == null).ToList();
                if (Walled.Contains(name))
                {
                    Assert.AreEqual(4, walls.Count, $"{name}: four walls");
                    Assert.AreEqual(1, walls.Count(w => w.center != null && w.center.name == "HWall_Door"), $"{name}: one door");
                }
                Object.DestroyImmediate(room);
            }
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void StaffedRoomsComeWithTheirTeam()
        {
            foreach (var (name, pack, members) in new[]
                     {
                         ("Consultation Box", SimuLeanPacks.Healthcare, 1), ("Triage Room", SimuLeanPacks.Healthcare, 1),
                         ("Majors Bay Row", SimuLeanPacks.Healthcare, 2), ("Resus Bay", SimuLeanPacks.Healthcare, 2),
                         ("Imaging Room", SimuLeanPacks.Healthcare, 1), ("Operating Theatre", SimuLeanPacks.Healthcare, 3),
                         ("Operator Workstation", SimuLeanPacks.Core, 1), ("Inspection Bench", SimuLeanPacks.Core, 1),
                     })
            {
                var room = Place(name, pack);
                var team = TheElement(room).GetComponent<UnityMultiServer>().processBy.team;
                Assert.IsNotNull(team, $"{name}: served by a team");
                Assert.AreEqual(members, team.members.Count, name);
                Assert.Greater(Count(room.GetComponentInChildren<SElement>(), PlaceRole.Staff), 0, $"{name}: a staff place");
                Object.DestroyImmediate(room);
            }
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void AWaitingRoomHasASeatPerPatient()
        {
            foreach (var (name, seats) in new[] { ("Small Waiting Room", 12), ("Large Waiting Room", 24) })
            {
                var q = (UnityQueue)TheElement(Place(name, SimuLeanPacks.Healthcare));
                Assert.AreEqual(seats, q.capacity, name);
                Assert.AreEqual(seats, q.Seats().Count, $"{name}: a seat per place");
                Assert.IsNotNull(q.transform.Find(ServicePlaces.WayInName), $"{name}: patients come in by the door");
            }
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void ABayRowHasAPatientPlacePerBay()
        {
            var room = Healthcare.HealthcareRoomPresets.BayRow(null, "Bays", "Bays", "EdTreatmentBay/EdTreatmentBay.fbx", 3, "Nurses", 1, 2f);
            var element = (UnityMultiServer)TheElement(room);
            Assert.AreEqual(3, element.capacity);
            Assert.AreEqual(3, Count(element, PlaceRole.Carrier), "a trolley place per bay");
            var xs = element.GetComponentsInChildren<Transform>(true).Where(t => ServicePlaces.Is(t, PlaceRole.Carrier))
                            .Select(t => room.transform.InverseTransformPoint(t.position).x).OrderBy(x => x).ToList();
            Assert.Greater(xs[1] - xs[0], 3f, "the bays side by side along +X, not overlapping");
            Assert.AreEqual(xs[0], -xs[2], 1e-3f, "centred in the room");
            Object.DestroyImmediate(room);

            var ward = Healthcare.HealthcareRoomPresets.WardBedRow(null, "Ward", 4);
            var w = (UnityMultiServer)TheElement(ward);
            Assert.AreEqual(4, w.capacity);
            Assert.AreEqual(4, Count(w, PlaceRole.Occupant, PlacePose.Lie), "a lying place per bed");
            Assert.AreEqual(4, Count(w, PlaceRole.Staff), "a staff place by each bed");
            Object.DestroyImmediate(ward);
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void TheTheatreIsEnteredByItsDoors()
        {
            var room = Place("Operating Theatre", SimuLeanPacks.Healthcare);
            var element = TheElement(room);
            var places = ServicePlaces.Of(element);
            Assert.IsNotNull(places.WayIn, "a way in");
            Assert.IsNotNull(places.WayOut, "a way out");
            Assert.Greater(element.transform.InverseTransformPoint(places.WayIn.position).z, 3.8f, "outside the theatre's back wall, at its door");
            Assert.AreEqual(1, Count(element, PlaceRole.Occupant, PlacePose.Lie), "the operating table");
        }

        [Test]
        public void EveryRoomRunsWhenConnected()
        {
            foreach (var (name, pack) in HealthcareRooms.Select(n => (n, SimuLeanPacks.Healthcare))
                                                        .Concat(Workplaces.Select(n => (n, SimuLeanPacks.Core))))
            {
                var root = new GameObject("Model " + name);
                var source = new GameObject("In").AddComponent<UnitySource>();
                source.transform.SetParent(root.transform, false);
                source.mode = SourceMode.InterArrival;
                source.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 4 };
                var room = Place(name, pack);
                room.transform.SetParent(root.transform, false);
                var element = TheElement(room);
                var sink = new GameObject("Out").AddComponent<UnitySink>();
                sink.transform.SetParent(root.transform, false);
                source.nextElements = new List<SElement> { element };
                element.nextElements = new List<SElement> { sink };

                var config = SceneExtractor.Extract(root).Config;
                config.TimeUnitSeconds = 3600;
                config.MaxSimulationTime = 400;
                config.UseFixedSeed = true; config.Seed = 1;
                var clock = new SimClock(1);
                var model = new HeadlessModelFactory(clock);
                model.BuildModel(config);
                model.StartModel();
                clock.AdvanceClock(400);
                Assert.Greater(model.Find("Out").GetStatsInputCount(), 0, $"{name}: patients or parts go through it");
                Object.DestroyImmediate(root);
            }
        }
    }
}
