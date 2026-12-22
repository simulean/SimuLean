using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Resources;
using SimuLean.Serialization;
using UnityEditor;
using UnityEngine.TestTools;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// Crane members on a team's rail (<see cref="CraneViewOptions.followRail"/>): with the team turned so the cranes' runways
    /// lie along the rail, each crane's bridge travels over the whole rail and is drawn where its member is along it — at its
    /// own home, then following its legs — from the engine's state only; the default keeps today's drawing.
    /// </summary>
    public class CraneRailViewTests
    {
        private const string Goliath = LibraryPresets.Members + "GoliathCrane.prefab";
        private const float Gap = 15f;

        private sealed class Rail
        {
            public UnityResourceTeam Team;
            public UnityTransportNode HomeA, HomeB;
            public UnityTransportNode[] Points;
        }

        // two Goliath cranes on one rail along X (0 … 100 m, homes at 20 and 80, zones 0 … 50 and 50 … 100), each carrying
        // boxes across its own zone: from (10, 4) to (40, −4) and from (60, 4) to (95, −4)
        private static Rail Build(TestScene test, bool followRail)
        {
            var r = new Rail();
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = "Box";
            Object.DestroyImmediate(box.GetComponent<Collider>());
            box.transform.SetParent(test.Root.transform);
            box.SetActive(false);

            UnityTransportNode Node(string id, float x, float z)
            {
                var n = test.Make<UnityTransportNode>(id);
                n.transform.position = new Vector3(x, 0f, z);
                return n;
            }

            r.Team = test.Make<UnityResourceTeam>("Cranes");
            r.Team.transform.rotation = Quaternion.Euler(0f, 90f, 0f);   // placed: the cranes' runways (local Z) along the rail (X)
            r.Team.travel = TeamTravel.Axes;
            r.Team.axisSpeed = new Vector3(2f, 1f, 1f);
            r.Team.memberPrefab = LibraryModels.Load(Goliath);
            Assert.IsNotNull(r.Team.memberPrefab, Goliath);
            r.Team.craneView = new CraneViewOptions { fixedGeometry = true, followRail = followRail };
            r.Team.useRail = true;
            r.Team.rail = new TeamRailSpec { axis = RailAxis.X, gap = Gap, from = 0f, to = 100f };
            r.HomeA = Node("Home A", 20f, 0f);
            r.HomeB = Node("Home B", 80f, 0f);
            r.Team.members.Add(new ResourceMemberSpec { name = "Crane A", homeNode = r.HomeA, loadTime = 5f, unloadTime = 5f, zoneFrom = 0f, zoneTo = 50f });
            r.Team.members.Add(new ResourceMemberSpec { name = "Crane B", homeNode = r.HomeB, loadTime = 5f, unloadTime = 5f, zoneFrom = 50f, zoneTo = 100f });

            r.Points = new[] { Node("A In", 10f, 4f), Node("A Out", 40f, -4f), Node("B In", 60f, 4f), Node("B Out", 95f, -4f) };
            for (int k = 0; k < 2; k++)
            {
                var src = test.Make<UnitySource>("Boxes " + k);
                src.mode = SourceMode.InterArrival;
                src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 90f };
                src.itemPrefab = box;
                var pick = test.Make<UnityQueue>("Pick " + k);
                pick.location = r.Points[2 * k];
                pick.transform.position = pick.location.transform.position;
                pick.transportBy.team = r.Team;
                var drop = test.Make<UnityQueue>("Drop " + k);
                drop.location = r.Points[2 * k + 1];
                drop.transform.position = drop.location.transform.position;
                var sink = test.Make<UnitySink>("Sink " + k);
                src.nextElements = new List<SElement> { pick };
                pick.nextElements = new List<SElement> { drop };
                drop.nextElements = new List<SElement> { sink };
            }
            return r;
        }

        // the run's member views land in the active scene: whatever the test added at its root goes with it
        private static void Run(TestScene test, System.Action body)
        {
            var before = new HashSet<GameObject>(test.Root.scene.GetRootGameObjects());
            try { body(); }
            finally
            {
                foreach (var go in test.Root.scene.GetRootGameObjects())
                    if (!before.Contains(go)) Object.DestroyImmediate(go);
            }
        }

        private static float AlongX(Transform t) => Mathf.Abs(Vector3.Dot(t.forward, Vector3.right));

        [Test]
        public void TwoCranesOnOneRailStandAtTheirOwnHomesAndFollowTheirMembersAlongIt()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                Run(test, () =>
                {
                    var r = Build(test, followRail: true);
                    var clock = new SimClock(1);
                    var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                    model.StartModel();
                    r.Team.OnRunStarted();   // the member views, as the clock spawns them in Play
                    var views = r.Team.MemberViews.Select(v => v.GetComponent<CraneResourceView>()).ToList();
                    Assert.AreEqual(2, views.Count(v => v != null), "both members drawn as cranes");
                    var homes = new[] { r.HomeA.transform.position, r.HomeB.transform.position };
                    for (int i = 0; i < 2; i++)
                    {
                        var rig = (TravelingGantryRig)views[i].Rig;
                        Assert.IsTrue(rig.FollowsRail, $"member {i + 1} on the rail");
                        Assert.Greater(AlongX(rig.transform), 0.999f, $"member {i + 1}: its runway along the rail's axis (X)");
                        Vector3 cup = rig.CupWorld;
                        Assert.AreEqual(homes[i].x, cup.x, 0.05f, $"member {i + 1} starts at its own home along the rail");
                        Assert.AreEqual(homes[i].z, cup.z, 0.05f, $"member {i + 1}: across the rail at its home");
                    }

                    var ex = views.Select(v => v.Executor).ToList();
                    var lo = new[] { float.MaxValue, float.MaxValue };
                    var hi = new[] { float.MinValue, float.MinValue };
                    float worstAt = 0f, closest = float.MaxValue;
                    for (double t = 0.5; t <= 900; t += 0.5)
                    {
                        clock.AdvanceClock(t);
                        for (int i = 0; i < 2; i++)
                        {
                            views[i].DrawAt(t);
                            Vector3 cup = views[i].Rig.CupWorld;
                            lo[i] = Mathf.Min(lo[i], cup.x);
                            hi[i] = Mathf.Max(hi[i], cup.x);
                            // standing at a point of the model: drawn on it (the engine's location, no leg)
                            if (ex[i].CurrentLeg == null && ex[i].Location != null)
                            {
                                var n = model.Network.GetNode(ex[i].Location);
                                worstAt = Mathf.Max(worstAt, Vector2.Distance(new Vector2(cup.x, cup.z), new Vector2((float)n.X, (float)n.Z)));
                            }
                        }
                        closest = Mathf.Min(closest, views[1].Rig.CupWorld.x - views[0].Rig.CupWorld.x);
                    }
                    Assert.Less(worstAt, 0.05f, "a crane standing at a point is drawn on it");
                    Assert.LessOrEqual(lo[0], 10.05f, "crane A reaches its pick-up at 10");
                    Assert.GreaterOrEqual(hi[0], 39.95f, "and its drop at 40");
                    Assert.LessOrEqual(lo[1], 60.05f, "crane B reaches its pick-up at 60");
                    Assert.GreaterOrEqual(hi[1], 94.95f, "and its drop at 95");
                    Assert.GreaterOrEqual(closest, Gap - 0.05f, "drawn in rail order, never closer than the gap");
                });
            }
        }

        [Test]
        public void WithoutTheOptionTheCranesAreFittedToTheirPointsAsBefore()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                Run(test, () =>
                {
                    var r = Build(test, followRail: false);
                    Assert.IsFalse(new CraneViewOptions().followRail, "off by default");
                    Assert.IsFalse(r.Team.CranesFollowRail);
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(r.Team.memberPrefab, test.Root.transform);   // under the root: gone with it
                    go.transform.rotation = r.Team.transform.rotation;   // spawned as the run does, at the team
                    var rig = (TravelingGantryRig)r.Team.FitCrane(go);
                    Assert.IsFalse(rig.FollowsRail, "not put on the rail");
                    ICraneRig crane = rig;
                    crane.SetHead(crane.PlanOf(new Vector3(100f, 0f, 0f)), crane.RestCup);
                    Assert.AreEqual(96f, crane.CupWorld.x, 0.05f, "its bridge kept to the team's points (10 … 95) and the margin, as before");
                });
            }
        }

        [Test]
        public void ARigOnARailStopsAtTheRailsEndsAndKeepsItsHeading()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(LibraryModels.Load(Goliath), test.Root.transform);
                go.transform.rotation = Quaternion.Euler(0f, 180f, 0f);   // its runway along Z, the other way round
                var rig = go.GetComponent<TravelingGantryRig>();
                rig.fixedGeometry = true;
                rig.FollowRail(Vector3.forward, -30f, 50f);
                Assert.AreEqual(180f, go.transform.eulerAngles.y, 0.01f, "where the scene turned it (a quay crane keeps its sea side)");
                ICraneRig crane = rig;
                crane.SetHead(crane.PlanOf(new Vector3(0f, 0f, 80f)), crane.RestCup);
                Assert.AreEqual(50f, crane.CupWorld.z, 0.01f, "stops at the rail's far end");
                crane.SetHead(crane.PlanOf(new Vector3(0f, 0f, -70f)), crane.RestCup);
                Assert.AreEqual(-30f, crane.CupWorld.z, 0.01f, "and at its near end");

                rig.FollowRail(Vector3.forward, float.NaN, float.NaN);
                crane.SetHead(crane.PlanOf(new Vector3(0f, 0f, 500f)), crane.RestCup);
                Assert.AreEqual(500f, crane.CupWorld.z, 0.01f, "an open rail does not stop it");

                LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("does not lie along its team's rail"));
                rig.FollowRail(Vector3.right, 0f, 100f);
                Assert.AreEqual(180f, go.transform.eulerAngles.y, 0.01f, "a crane across the rail is not turned: the scene places it");
            }
        }
    }
}
