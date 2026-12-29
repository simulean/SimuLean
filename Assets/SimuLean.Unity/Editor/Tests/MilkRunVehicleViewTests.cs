using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// What draws a milk run's train (<see cref="MilkRunTrainView"/>): nothing — no stand-in box — when an abstract team shows
    /// no member and no tractor prefab is set.
    /// </summary>
    public class MilkRunVehicleViewTests
    {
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
    }
}
