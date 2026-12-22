using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Optimization;
using SimuLean.Serialization;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A scene team's turnaround after each task: exported only with Use Turnaround, its time and crew as the engine's
    /// <c>turnaround.*</c>, kept by the JSON and offered by the catalog; setting a turnaround value turns Use Turnaround on.
    /// </summary>
    public class TeamTurnaroundSceneTests
    {
        private readonly List<GameObject> made = new List<GameObject>();

        private UnityResourceTeam Team(string name)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
            made.Add(go);
            var team = go.AddComponent<UnityResourceTeam>();
            team.members = new List<ResourceMemberSpec> { new ResourceMemberSpec { name = name + "1" } };
            return team;
        }

        [TearDown]
        public void Clear()
        {
            foreach (var go in made) if (go != null) Object.DestroyImmediate(go);
            made.Clear();
        }

        [Test]
        public void ATeamWithoutTurnaroundExportsNone()
            => Assert.IsNull(UnityResourceTeamExtractor.Extract(Team("Bays"), "bays").Turnaround, "no turnaround by default (files as before)");

        [Test]
        public void TheTurnaroundAndItsCrewRoundTripToTheEngine()
        {
            var bays = Team("Bays");
            var hcas = Team("Hcas");
            bays.useTurnaround = true;
            bays.turnaround.time = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 0.5 };
            bays.turnaround.team = hcas;
            bays.turnaround.priority = "2";
            var t = UnityResourceTeamExtractor.Extract(bays, "bays").Turnaround;
            Assert.IsNotNull(t);
            Assert.AreEqual(0.5, t.Time.ConstantValue ?? double.NaN, 1e-9);
            Assert.AreEqual(SceneExtractor.TeamId(hcas), t.Team);
            Assert.AreEqual("2", t.Priority);

            var tc = UnityResourceTeamExtractor.Extract(bays, "bays");
            var back = ConfigJson.Deserialize(ConfigJson.Serialize(new SimulationConfig { ResourceTeams = { tc } })).ResourceTeams[0];
            Assert.AreEqual(t.Team, back.Turnaround.Team);
            var keys = ModelParameterCatalog.ForTeam(tc).Select(p => p.Key).ToList();
            Assert.IsTrue(keys.Any(k => k.StartsWith("turnaround.time")), "the time is a parameter: " + string.Join(", ", keys));
            Assert.IsEmpty(ParameterSchema.Undecided(typeof(ResourceTeamConfig)));
        }

        [Test]
        public void SettingATurnaroundValueTurnsUseTurnaroundOn()
        {
            var team = Team("Bays");
            var so = new SerializedObject(team);
            so.FindProperty("turnaround.priority").stringValue = "3";
            Assert.AreEqual("useTurnaround", SimuLeanCommands.SwitchOn(so, "turnaround.priority"), "the switch beside the group");
            so.ApplyModifiedPropertiesWithoutUndo();
            Assert.IsTrue(team.useTurnaround);
            Assert.IsNotNull(UnityResourceTeamExtractor.Extract(team, "bays").Turnaround);
        }
    }
}
