using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Optimization;
using SimuLean.Resources;
using SimuLean.Serialization;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A scene team's batteries and parking while free: the extractor exports the energy group only with Use Energy and
    /// Park When Idle only when set, the chargers as node ids; setting an energy value turns Use Energy on; the engine builds
    /// the team from what is exported; every key is decided by the catalog.
    /// </summary>
    public class TeamEnergySceneTests
    {
        private readonly List<GameObject> made = new List<GameObject>();

        private T Make<T>(string name) where T : Component
        {
            var go = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
            made.Add(go);
            return go.AddComponent<T>();
        }

        [TearDown]
        public void Clear()
        {
            foreach (var go in made) if (go != null) Object.DestroyImmediate(go);
            made.Clear();
        }

        private UnityResourceTeam Fleet()
        {
            var team = Make<UnityResourceTeam>("Fleet");
            team.travel = TeamTravel.Network;
            team.members = new List<ResourceMemberSpec> { new ResourceMemberSpec { name = "R1" }, new ResourceMemberSpec { name = "R2" } };
            return team;
        }

        [Test]
        public void ATeamWithoutEnergyExportsNoEnergyGroup()
        {
            var tc = UnityResourceTeamExtractor.Extract(Fleet(), "fleet");
            Assert.IsNull(tc.Energy, "no energy group by default (files as before)");
            Assert.IsFalse(tc.ParkWhenIdle);
        }

        [Test]
        public void TheEnergyGroupAndParkWhenIdleRoundTripToTheEngine()
        {
            var team = Fleet();
            var ch1 = Make<UnityTransportNode>("CH1");
            var ch2 = Make<UnityTransportNode>("CH2");
            var park = Make<UnityTransportNode>("P1");
            team.parkingNodes = new List<UnityTransportNode> { park };
            team.parkWhenIdle = true;
            team.useEnergy = true;
            team.energy = new TeamEnergySpec
            {
                capacity = 1.4f, initial = 0.8f, usePerDistanceEmpty = 0.001f, usePerDistanceLoaded = 0.002f,
                usePerHourIdle = 0.1f, usePerHourBusy = 0.4f, chargeRate = 4.2f,
                chargeBelow = 0.25f, chargeTo = 0.85f, opportunityBelow = 0.6f, releaseAbove = 0.35f,
                chargers = new List<UnityTransportNode> { ch1, null, ch2 },
            };
            var tc = UnityResourceTeamExtractor.Extract(team, "fleet");
            Assert.IsTrue(tc.ParkWhenIdle);
            var e = tc.Energy;
            Assert.IsNotNull(e);
            Assert.AreEqual(1.4, e.Capacity, 1e-6);
            Assert.AreEqual(0.8, e.Initial, 1e-6);
            Assert.AreEqual(0.002, e.UsePerDistanceLoaded, 1e-6);
            Assert.AreEqual(0.4, e.UsePerHourBusy, 1e-6);
            Assert.AreEqual(4.2, e.ChargeRate, 1e-6);
            Assert.AreEqual(0.25, e.ChargeBelow, 1e-6);
            Assert.AreEqual(0.35, e.ReleaseAbove, 1e-6);
            CollectionAssert.AreEqual(new[] { "CH1", "CH2" }, e.Chargers, "chargers as node ids, empty slots left out");

            // the JSON keeps them, and the catalog offers them (every key decided)
            var back = ConfigJson.Deserialize(ConfigJson.Serialize(new SimulationConfig { ResourceTeams = { tc } })).ResourceTeams[0];
            Assert.AreEqual(0.85, back.Energy.ChargeTo, 1e-6);
            var keys = ModelParameterCatalog.ForTeam(tc).Select(p => p.Key).ToList();
            CollectionAssert.Contains(keys, "energy.chargeBelow");
            CollectionAssert.Contains(keys, "parkWhenIdle");
            Assert.IsEmpty(ParameterSchema.Undecided(typeof(ResourceTeamConfig)));

            // the engine builds the batteries from it
            var space = new ModelSpace { Network = new SimuLean.Transport.TransportNetwork() };
            foreach (var n in new[] { "CH1", "CH2", "P1", "H" }) space.Network.AddNode(n, 0, 0, 0);
            tc.HomeNode = "H";
            var executors = new List<TaskExecutor>();
            ResourceBuild.BuildTeam(tc, new SimClock(1), executors, space);
            Assert.IsTrue(executors.All(x => x.Battery != null && x.ParkWhenIdle));
            Assert.AreEqual(0.8, executors[0].Battery.Initial, 1e-6);
        }

        [Test]
        public void SettingAnEnergyValueTurnsUseEnergyOn()
        {
            var team = Fleet();
            var so = new SerializedObject(team);
            so.FindProperty("energy.chargeBelow").floatValue = 0.3f;
            Assert.AreEqual("useEnergy", SimuLeanCommands.SwitchOn(so, "energy.chargeBelow"), "the switch beside the group");
            so.ApplyModifiedPropertiesWithoutUndo();
            Assert.IsTrue(team.useEnergy);
            Assert.IsNotNull(UnityResourceTeamExtractor.Extract(team, "fleet").Energy);
        }

        [Test]
        public void ParkWhenIdleOffTheNodesIsNotExported()
        {
            var team = Fleet();
            team.travel = TeamTravel.Abstract;
            team.parkWhenIdle = true;
            Assert.IsFalse(UnityResourceTeamExtractor.Extract(team, "fleet").ParkWhenIdle, "an abstract team does not park");
        }
    }
}
