using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The places of a model (<see cref="ServicePlaces"/>): the naming convention, the order and levels the views read
    /// them in, the library models named by it, and no old place-socket name left in the code or the asset scripts.
    /// </summary>
    public class ServicePlacesTests
    {
        private readonly List<Object> made = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in made) if (o != null) Object.DestroyImmediate(o);
            made.Clear();
        }

        private Transform Node(Transform parent, string name)
        {
            var t = new GameObject(name).transform;
            if (parent != null) t.SetParent(parent, false);
            else made.Add(t.gameObject);
            return t;
        }

        [TestCase("Place_Occupant_Sit_0", PlaceRole.Occupant, PlacePose.Sit, 0)]
        [TestCase("Place_Staff_Work_2", PlaceRole.Staff, PlacePose.Work, 2)]
        [TestCase("Place_Companion_Sit_0", PlaceRole.Companion, PlacePose.Sit, 0)]
        [TestCase("Place_Occupant_Lie_12", PlaceRole.Occupant, PlacePose.Lie, 12)]
        [TestCase("Place_Carrier_3", PlaceRole.Carrier, PlacePose.Stand, 3)]
        public void APlaceNameGivesItsRolePoseAndOrder(string name, PlaceRole role, PlacePose pose, int order)
        {
            Assert.IsTrue(ServicePlaces.TryParse(name, out var r, out var p, out int n), name);
            Assert.AreEqual(role, r); Assert.AreEqual(pose, p); Assert.AreEqual(order, n);
            Assert.AreEqual(name, ServicePlaces.NameOf(role, pose, order));
        }

        [TestCase("Place_Occupant_0")]
        [TestCase("Place_Carrier_Sit_0")]
        [TestCase("Place_Patient_Lie_0")]
        [TestCase("Place_Staff_Run_0")]
        [TestCase("Place_Staff_Work_-1")]
        [TestCase("Way_In")]
        [TestCase("Se" + "at")]
        public void ANameOutsideTheConventionIsNoPlace(string name)
            => Assert.IsFalse(ServicePlaces.TryParse(name, out _, out _, out _), name);

        [Test]
        public void AModelsPlacesAreReadByRoleLowestOrderFirst()
        {
            var model = Node(null, "Model");
            var bench = Node(model, "Bench");
            var staff1 = Node(bench, "Place_Staff_Work_1");
            var staff0 = Node(bench, "Place_Staff_Work_0");
            var sit = Node(model, "Place_Occupant_Sit_0");
            var lie = Node(model, "Place_Occupant_Lie_1");
            var carrier = Node(model, "Place_Carrier_0");
            var wayIn = Node(model, "Way_In");
            Node(model, "StockSocket_0");

            var places = ServicePlaces.Of(model);
            Assert.AreSame(staff0, places.First(PlaceRole.Staff), "lowest order, not hierarchy order");
            Assert.AreSame(sit, places.First(PlaceRole.Occupant));
            Assert.AreSame(lie, places.First(PlaceRole.Occupant, PlacePose.Lie));
            Assert.AreSame(carrier, places.First(PlaceRole.Carrier));
            Assert.IsNull(places.First(PlaceRole.Companion));
            CollectionAssert.AreEqual(new[] { staff1, staff0 }, places.Of(PlaceRole.Staff), "hierarchy order");
            Assert.AreSame(wayIn, places.WayIn);
            Assert.IsNull(places.WayOut);
            Assert.AreEqual(5, places.All.Count(), "a socket that is no place is not one");
        }

        [Test]
        public void AnElementsOwnPlaceComesBeforeItsShownModels()
        {
            var go = Node(null, "Station");
            var sm = go.gameObject.AddComponent<StationModel>();
            var inst = Node(go, StationModel.ModelChild);
            var modelWork = Node(inst, "Place_Occupant_Stand_0");
            var modelStaff = Node(inst, "Place_Staff_Work_0");
            Assert.AreSame(inst, sm.Instance);
            Assert.AreSame(modelWork, ServicePlaces.Of(sm).First(PlaceRole.Occupant));
            Assert.AreSame(modelStaff, ServicePlaces.Of(sm).First(PlaceRole.Staff));

            var own = Node(go, "Place_Staff_Work_5");
            Assert.AreSame(own, ServicePlaces.Of(sm).First(PlaceRole.Staff), "the user's own place wins over the model's");
            Assert.AreEqual(own.position, StationModel.StaffPosition(sm, out _));
        }

        [Test]
        public void AQueuesSeatsAreItsActiveSitPlacesInHierarchyOrder()
        {
            var queue = Node(null, "Queue");
            var q = queue.gameObject.AddComponent<UnityQueue>();
            var rowA = Node(queue, "Seat_Row");
            var rowB = Node(queue, "Seat_Row");
            var a = Node(rowA, "Place_Occupant_Sit_0");
            var b = Node(rowB, "Place_Occupant_Sit_0");
            var hidden = Node(queue, "Place_Occupant_Sit_0");
            hidden.gameObject.SetActive(false);
            Node(queue, "Place_Occupant_Stand_0");
            CollectionAssert.AreEqual(new[] { a, b }, q.Seats());
        }

        // the library models that carry places: each shipped place parses, and the old names are gone from the FBX
        [TestCase("ConsultationBox/ConsultationBox.fbx", "Place_Occupant_Lie_0", "Place_Staff_Sit_0", "Place_Companion_Sit_0", "Way_In")]
        [TestCase("ReceptionDesk/ReceptionDesk.fbx", "Place_Occupant_Stand_0", "Place_Occupant_Stand_1", "Place_Staff_Sit_0", "Place_Staff_Sit_1")]
        [TestCase("Theatre/Theatre.fbx", "Place_Occupant_Lie_0", "Place_Staff_Work_0", "Place_Carrier_0", "Place_Carrier_1", "Place_Carrier_3")]
        [TestCase("CncMachine/CncMachine.fbx", "Place_Occupant_Stand_0")]
        [TestCase("WaitingChairs/Seat_Row.fbx", "Place_Occupant_Sit_0")]
        [TestCase("EdTreatmentBay/EdTreatmentBay.fbx", "Place_Carrier_0", "Place_Staff_Work_0", "Way_In")]
        public void ALibraryModelNamesItsPlacesByTheConvention(string model, params string[] expected)
        {
            RequiresPackAttribute.NeedPackOf(model);
            var go = LibraryModels.Load(model);
            Assert.IsNotNull(go, model);
            var names = go.GetComponentsInChildren<Transform>(true).Select(t => t.name).ToList();
            foreach (var e in expected) CollectionAssert.Contains(names, e, $"{model}: {e}");
            foreach (var n in names.Where(n => n.StartsWith(ServicePlaces.Prefix)))
                Assert.IsTrue(ServicePlaces.TryParse(n, out _, out _, out _), $"{model}: '{n}' is no valid place name");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void TheBedsAndStretchersCarryARiderSocketNotAPlace()
        {
            foreach (var model in new[] { "HospitalBed/HospitalBed.fbx", "Stretcher/Stretcher.fbx", "Wheelchair/Wheelchair.fbx" })
            {
                var go = LibraryModels.Load(model);
                Assert.IsNotNull(go, model);
                var all = go.GetComponentsInChildren<Transform>(true);
                Assert.IsTrue(all.Any(t => t.name == ItemCarrier.RiderSocket), model);
                Assert.IsFalse(all.Any(t => ServicePlaces.TryGet(t, out _)), $"{model}: a carrier's nodes move with it, no place");
            }
        }

        // the old place-socket names, built so this file does not hold them itself
        private static readonly string[] OldNames =
        {
            "Work", "Pallet", "Patient", "Service", "Item", "Staff", "Operator", "Trolley", "Bed", "Entry", "Exit",
            "Visitor", "Porter", "Radiographer", "Surgeon", "Scrub", "Circulator", "Anaesthetist", "Bucky",
        };

        [Test]
        public void NoOldPlaceSocketNameIsLeftInTheCodeOrTheAssetScripts()
        {
            string root = Path.GetDirectoryName(Application.dataPath);
            var socket = new Regex(@"\b(" + string.Join("|", OldNames) + @")Socket(_\w+|s)?\b");
            var seatNode = new Regex("\"" + "Se" + "at" + "\"");
            var found = new List<string>();
            IEnumerable<string> Files(string dir, string pattern)
                => Directory.Exists(Path.Combine(root, dir)) ? Directory.GetFiles(Path.Combine(root, dir), pattern, SearchOption.AllDirectories)
                                                             : Enumerable.Empty<string>();
            foreach (var f in Files("Assets", "*.cs").Concat(Files("StandaloneTests", "*.cs"))
                         .Concat(Files("Tools/Blender/assets", "*.py")).Concat(Files("Tools/Blender/specs", "*.json")))
            {
                if (f.Replace('\\', '/').Contains("/bin/") || f.Replace('\\', '/').Contains("/obj/")) continue;
                int line = 0;
                foreach (var l in File.ReadLines(f))
                {
                    line++;
                    if (socket.IsMatch(l) || (f.EndsWith(".cs") && seatNode.IsMatch(l)))
                        found.Add($"{f.Substring(root.Length + 1)}:{line}: {l.Trim()}");
                }
            }
            Assert.IsEmpty(found, "old place-socket names (use ServicePlaces and Place_<Role>_<Pose>_<n> / Way_In / Way_Out):\n" +
                                  string.Join("\n", found.Take(30)));
        }
    }
}
