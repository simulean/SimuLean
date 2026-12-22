using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// What draws a milk run's train (<see cref="MilkRunTrainView"/>): a part of the milk run's own model moving only in
    /// height (a lift's carriage, its loads on its places), and nothing — no stand-in box — when an abstract team shows no
    /// member and no tractor prefab is set.
    /// </summary>
    public class MilkRunVehicleViewTests
    {
        [Test]
        public void ALiftsCarriageMovesOnlyInHeightBetweenItsStopsAndItsLoadsRideIt()
        {
            var root = new GameObject("Lift test");
            try
            {
                var lift = new GameObject("In Lift");
                lift.transform.SetParent(root.transform, false);
                lift.transform.SetPositionAndRotation(new Vector3(5f, 0f, 2f), Quaternion.Euler(0f, 90f, 0f));
                var milk = lift.AddComponent<UnityMilkRun>();
                milk.vehicleView = MilkRunVehicleView.ModelPart;   // vehiclePart = Carriage, vertical only (defaults)
                milk.carrierView = MilkRunCarrierView.OnBoard;
                milk.depotName = "IO";

                var model = Child(lift.transform, "ToteLift", Vector3.zero);
                var carriage = Child(model, "Carriage", new Vector3(0f, 0.85f, 0f));   // its rest pose: the I/O
                var place1 = Child(carriage, "Place_1", new Vector3(-0.225f, 0f, 0f));
                var place2 = Child(carriage, "Place_2", new Vector3(0.225f, 0f, 0f));

                // the in-spur's pivot is at its far end on the floor; the level buffer stands beside the lift, at rack height
                var spur = new GameObject("In Spur").AddComponent<UnityQueue>();
                spur.transform.SetParent(root.transform, false);
                spur.transform.position = new Vector3(5f, 0f, 6.5f);
                var buffer = new GameObject("In Buffer L03").AddComponent<UnityQueue>();
                buffer.transform.SetParent(root.transform, false);
                buffer.transform.position = new Vector3(3.5f, 1.70f, 1.2f);
                milk.depotPickups.Add(spur);
                milk.stops.Add(new UnityMilkRun.StopSpec { name = "L03" });
                milk.flows.Add(new UnityMilkRun.FlowSpec { name = "Up L03", origin = spur, stop = "L03", destination = buffer });

                var view = lift.AddComponent<MilkRunTrainView>();
                view.Bind(null, milk);
                Assert.AreSame(carriage, view.VehicleFor("In Lift Carriage_1"), "the model's Carriage draws the train");

                Vector3 rest = carriage.position;
                for (int i = 0; i <= 10; i++)
                {
                    float u = i / 10f;
                    Assert.IsTrue(view.TryPartPosition("IO", "L03", u, out Vector3 p), "both stops have a position");
                    Assert.AreEqual(rest.x, p.x, 1e-4f, $"no move across the floor at {u:0.0}");
                    Assert.AreEqual(rest.z, p.z, 1e-4f, $"no move across the floor at {u:0.0}");
                    Assert.AreEqual(Mathf.Lerp(0.85f, 1.70f, u), p.y, 1e-4f, $"rises with the leg's time at {u:0.0}");
                }
                Assert.IsTrue(view.TryPartPosition("L03", "IO", 1f, out Vector3 back));
                Assert.AreEqual(0.85f, back.y, 1e-4f, "the depot is the carriage's rest pose, not the spur's end on the floor");

                // the loads ride the carriage: its places are the slots, and they move with it
                CollectionAssert.AreEqual(new[] { place1, place2 }, MilkRunTrainView.SlotsOf(carriage), "Place_1, Place_2 are the slots");
                Vector3 offset = place2.position - carriage.position;
                Assert.IsTrue(view.TryPartPosition("IO", "L03", 1f, out Vector3 top));
                carriage.position = top;
                Assert.AreEqual(1.70f, place1.position.y, 1e-4f, "a load on Place_1 is at the level");
                Assert.Less((place2.position - carriage.position - offset).magnitude, 1e-4f, "the places keep their place on the carriage");

                view.Clear();
                Assert.Less((carriage.localPosition - new Vector3(0f, 0.85f, 0f)).magnitude, 1e-5f, "the carriage is back at rest after the run");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void AnAbstractHiddenTeamWithoutATractorPrefabDrawsNoStandInBox()
        {
            var root = new GameObject("Milk test");
            try
            {
                var team = new GameObject("Lift Team").AddComponent<UnityResourceTeam>();
                team.transform.SetParent(root.transform, false);
                team.travel = TeamTravel.Abstract;
                team.showMembers = false;
                team.AddMembers(1);
                var milkGo = new GameObject("Lift");
                milkGo.transform.SetParent(root.transform, false);
                var milk = milkGo.AddComponent<UnityMilkRun>();
                milk.transportBy = new TransportResourceUse { team = team };
                milk.carrierView = MilkRunCarrierView.OnBoard;
                var view = milkGo.AddComponent<MilkRunTrainView>();
                view.Bind(null, milk);

                int meshes = UnityCompat.FindAll<MeshFilter>().Length;
                int warnings = 0;
                void Count(string message, string stack, LogType type)
                {
                    if (type == LogType.Warning && Regex.IsMatch(message, "'Lift'.*tractorPrefab")) warnings++;
                }
                Application.logMessageReceived += Count;
                try
                {
                    Assert.IsNull(view.VehicleFor("Lift Team_1"), "no member view and no prefab: nothing draws the train");
                    Assert.IsNull(view.VehicleFor("Lift Team_1"), "asked again: still nothing");
                }
                finally { Application.logMessageReceived -= Count; }
                Assert.AreEqual(1, warnings, "one warning naming the milk run and the key, not one per frame");
                Assert.AreEqual(meshes, UnityCompat.FindAll<MeshFilter>().Length, "no primitive created");
                Assert.AreEqual(0, milkGo.transform.childCount, "no tractor object under the milk run");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static Transform Child(Transform parent, string name, Vector3 local)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = local;
            return t;
        }
    }
}
