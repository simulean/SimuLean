using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Unity.Editor.Naval;
using SimuLean.Unity.Naval;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A panel line made from its list of stations: what a change of the list makes, takes away and leaves as the user had it,
    /// the equipment drawn, and that the line runs with times that follow from its heads and the panel.
    /// </summary>
    public class PanelLineTests
    {
        private Scene scene;
        private bool temporary;
        private UnityPanelLine line;

        [SetUp]
        public void SetUp()
        {
            var active = SceneManager.GetActiveScene();
            temporary = !string.IsNullOrEmpty(active.path);
            scene = temporary ? EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive) : active;
            if (temporary) SceneManager.SetActiveScene(scene);
            line = new GameObject("Line").AddComponent<UnityPanelLine>();
        }

        [TearDown]
        public void TearDown()
        {
            if (temporary) EditorSceneManager.CloseScene(scene, true);
            else foreach (var go in scene.GetRootGameObjects()) Object.DestroyImmediate(go);
        }

        private void Make(params PanelStation[] stations)
        {
            line.stations = stations.ToList();
            PanelLineBuilder.Build(line);
        }

        private static PanelStation S(PanelStationKind kind, int portals = 1, int heads = 1) => new PanelStation(kind, portals, heads);
        private UnityMultiServer At(int i) => (UnityMultiServer)line.stations[i].element;
        private static double Property(SElement e, string key) => e.GetComponent<SElementProperties>().GetValue(key) ?? double.NaN;

        [Test]
        public void EachRowIsAStationInLineOneAfterAnother()
        {
            Make(S(PanelStationKind.PlateJoining), S(PanelStationKind.StiffenerMounting, 1, 2), S(PanelStationKind.StiffenerWelding, 2, 3));
            Assert.AreEqual(3, PanelLineBuilder.Stations(line).Count());
            CollectionAssert.AreEqual(new[] { "Plate Joining", "Stiffener Mounting", "Stiffener Welding" }, line.stations.Select(s => s.element.name));
            for (int i = 0; i < 2; i++)
            {
                CollectionAssert.AreEqual(new[] { At(i + 1) }, At(i).nextElements);
                Assert.AreEqual(line.LengthOf(line.stations[i]), At(i + 1).transform.localPosition.x - At(i).transform.localPosition.x, 1e-3f, "beds end to end");
            }
            Assert.AreEqual(6, Property(At(2), PanelLineBuilder.Heads), "two portals of three heads");
        }

        [Test]
        public void AStationThatStaysKeepsWhatTheUserChanged()
        {
            Make(S(PanelStationKind.PlateJoining), S(PanelStationKind.StiffenerWelding));
            var welding = At(1);
            welding.name = "My Welding";
            welding.delayStrategy.strategyType = RandomProcessType.Constant;
            welding.delayStrategy.constantValue = 7;
            welding.GetComponent<SElementProperties>().SetValue(PanelLineBuilder.Speed, 11);
            At(0).entryLabels[At(0).entryLabels.FindIndex(l => l.StartsWith("length ="))] = "length = 10";
            welding.entryLabels.Add("breadth = 5");
            line.stations.Insert(1, S(PanelStationKind.MarkingCutting));
            line.stations[2].heads = 4;
            line.panelWidth = 9f;
            PanelLineBuilder.Build(line);
            Assert.AreSame(welding, At(2));
            Assert.AreEqual("My Welding", welding.name);
            CollectionAssert.Contains(At(0).entryLabels, "length = 10");
            CollectionAssert.Contains(At(0).entryLabels, "breadth = has(breadth) ? breadth : 12");
            CollectionAssert.Contains(welding.entryLabels, "breadth = 5");
            Assert.AreEqual(RandomProcessType.Constant, welding.delayStrategy.strategyType);
            Assert.AreEqual(11, Property(welding, PanelLineBuilder.Speed));
            Assert.AreEqual(4, Property(welding, PanelLineBuilder.Heads), "the line's own data follow its list");
            CollectionAssert.AreEqual(new[] { At(1) }, At(0).nextElements, "the new station is in between");
            CollectionAssert.AreEqual(new[] { welding }, At(1).nextElements);
        }

        [Test]
        public void TheConnectionsOfTheLinesEndsFollowThem()
        {
            Make(S(PanelStationKind.PlateJoining), S(PanelStationKind.StiffenerMounting), S(PanelStationKind.StiffenerWelding));
            var source = new GameObject("Plates").AddComponent<UnitySource>();
            var sink = new GameObject("Out").AddComponent<UnitySink>();
            source.nextElements.Add(At(0));
            At(2).nextElements.Add(sink);
            var gone = new Object[] { At(0).gameObject, At(2).gameObject };
            line.stations.RemoveAt(2);
            line.stations.RemoveAt(0);
            PanelLineBuilder.Build(line);
            Assert.IsTrue(gone.All(g => g == null), "the rows taken out leave no station");
            CollectionAssert.AreEqual(new[] { At(0) }, source.nextElements);
            CollectionAssert.AreEqual(new[] { sink }, At(0).nextElements);
            Assert.IsTrue(At(0).entryLabels.Any(l => l.StartsWith("length =")), "the first station gives the panel its size");
        }

        [Test]
        public void ABufferPutBetweenTwoStationsStays()
        {
            Make(S(PanelStationKind.PlateJoining), S(PanelStationKind.StiffenerMounting));
            var buffer = new GameObject("Buffer").AddComponent<UnityQueue>();
            At(0).nextElements.Clear();
            At(0).nextElements.Add(buffer);
            buffer.nextElements.Add(At(1));
            line.stations.Add(S(PanelStationKind.WebMounting));
            PanelLineBuilder.Build(line);
            CollectionAssert.AreEqual(new[] { buffer }, At(0).nextElements);
            CollectionAssert.AreEqual(new[] { At(2) }, At(1).nextElements);
        }

        [Test]
        public void TheBufferBeforeAStationTakenOutFeedsTheNextOne()
        {
            Make(S(PanelStationKind.PlateJoining), S(PanelStationKind.StiffenerMounting), S(PanelStationKind.WebMounting));
            var buffer = new GameObject("Buffer").AddComponent<UnityQueue>();
            At(0).nextElements = new List<SElement> { buffer };
            buffer.nextElements.Add(At(1));
            line.stations.RemoveAt(1);
            PanelLineBuilder.Build(line);
            CollectionAssert.AreEqual(new[] { buffer }, At(0).nextElements, "no second way round the buffer");
            CollectionAssert.AreEqual(new[] { At(1) }, buffer.nextElements);
        }

        [Test]
        public void ADeletedEquipmentIsMadeAgainAndARowTakesOnlyItsOwnKindOfElement()
        {
            Make(S(PanelStationKind.PlateJoining), S(PanelStationKind.OpenBed));
            var first = At(0);
            Object.DestroyImmediate(first.transform.Find(PanelLineBuilder.EquipmentChild).gameObject);
            var queue = new GameObject("Queue").AddComponent<UnityQueue>();
            queue.transform.SetParent(line.transform, false);
            line.stations[1].element = queue;
            PanelLineBuilder.Build(line);
            Assert.AreSame(first, At(0));
            Assert.IsNotNull(first.GetComponentInChildren<PanelLineEquipment>());
            Assert.IsInstanceOf<UnityMultiServer>(line.stations[1].element);
            Assert.IsTrue(queue != null, "the user's own element stays");
        }

        [Test]
        public void ARowCopiedInTheListGetsAStationOfItsOwn()
        {
            Make(S(PanelStationKind.StiffenerWelding));
            line.stations.Add(new PanelStation(PanelStationKind.StiffenerWelding) { element = At(0) });
            PanelLineBuilder.Build(line);
            Assert.AreNotSame(At(0), At(1));
            Assert.AreEqual("Stiffener Welding 2", At(1).name, "elements are told apart by their names");
        }

        [Test]
        public void AnotherKindBringsItsOwnTimesAndName()
        {
            Make(S(PanelStationKind.PlateJoining));
            line.stations[0].kind = PanelStationKind.WebMounting;
            PanelLineBuilder.Build(line);
            Assert.AreEqual("Web Mounting", At(0).name);
            StringAssert.Contains("web_m", At(0).delayStrategy.expression);
            Assert.IsNull(At(0).outputItemPrefab);
            CollectionAssert.DoesNotContain(At(0).entryLabels, "stage = 'plain'");
            CollectionAssert.Contains(At(0).exitLabels, "stage = 'webbed'");
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void ThePortalsSpanThePanelWithTheirHeads()
        {
            line.panelWidth = 8f;
            Make(S(PanelStationKind.StiffenerWelding, 2, 3), S(PanelStationKind.OpenBed));
            var eq = At(0).GetComponentInChildren<PanelLineEquipment>();
            var portals = eq.GetComponentsInChildren<Transform>().Where(t => t.name.StartsWith("Portal_")).ToList();
            Assert.AreEqual(2, portals.Count);
            foreach (var p in portals)
            {
                Assert.AreEqual(3, p.Cast<Transform>().Count(t => t.name == "FilletHead"));
                var b = new Bounds(p.position, Vector3.zero);
                foreach (var r in p.GetComponentsInChildren<Renderer>()) b.Encapsulate(r.bounds);
                Assert.That(b.size.z, Is.InRange(eq.Span, eq.Span + 1.5f), "leg to leg over the panel");
            }
            Assert.IsFalse(At(1).GetComponentsInChildren<Transform>().Any(t => t.name.StartsWith("Portal_")), "an open bed has rollers only");
            Assert.IsNotNull(At(1).GetComponentInChildren<UnityRollerConveyor>());
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void EachKindIsDrawnWithItsOwnHeadsAtTheDefaultSizes()
        {
            var heads = new Dictionary<PanelStationKind, string>
            {
                [PanelStationKind.PlateJoining] = "SeamHead", [PanelStationKind.MarkingCutting] = "MarkHead", [PanelStationKind.StiffenerMounting] = "PressHead",
                [PanelStationKind.StiffenerWelding] = "FilletHead", [PanelStationKind.WebMounting] = "Robot", [PanelStationKind.OpenBed] = null
            };
            Make(heads.Keys.Select(k => S(k)).ToArray());
            foreach (var s in line.stations)
            {
                var names = s.element.GetComponentsInChildren<Transform>().Select(t => t.name).ToList();
                foreach (string head in heads.Values.Where(h => h != null))
                    Assert.AreEqual(head == heads[s.kind], names.Contains(head), $"{head} on {s.kind}");
            }
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void AnUndoneChangeIsDrawnAsItWas()
        {
            Make(S(PanelStationKind.StiffenerWelding, 1, 2));
            int Heads() => At(0).GetComponentsInChildren<Transform>().Count(t => t.name == "FilletHead");
            Undo.IncrementCurrentGroup();
            Undo.RecordObject(line, "Heads");
            line.stations[0].heads = 5;
            PanelLineBuilder.Build(line);
            Assert.AreEqual(5, Heads());
            Undo.PerformUndo();
            Assert.AreEqual(2, line.stations[0].heads);
            Assert.AreEqual(2, Heads());
            Assert.AreEqual(2, Property(At(0), PanelLineBuilder.Heads));
        }

        [Test]
        public void TheTimesFollowFromTheHeadsAndThePanel()
        {
            Make(S(PanelStationKind.StiffenerWelding, 1, 2));
            var source = new GameObject("PL Plates").AddComponent<UnitySource>();
            var sink = new GameObject("PL Out").AddComponent<UnitySink>();
            source.mode = SourceMode.InterArrival;
            source.interArrivalDistribution.strategyType = RandomProcessType.Constant;
            source.interArrivalDistribution.constantValue = 100;
            source.nextElements.Add(At(0));
            At(0).nextElements.Add(sink);
            var p = At(0).GetComponent<SElementProperties>();
            p.SetValue(PanelLineBuilder.Speed, 20);
            p.SetValue(PanelLineBuilder.Handling, 1);
            double expected = Property(At(0), PanelLineBuilder.Metres) / (20 * 2) + 1;
            Assert.AreEqual(16 * 14.4, Property(At(0), PanelLineBuilder.Metres), 0.1, "sixteen stiffeners across the panel");
            Assert.AreEqual(expected, ServiceTime(), 1e-3);
            source.createLabels.Add("stiffener_m = 80");
            Assert.AreEqual(80 / 40.0 + 1, ServiceTime(), 1e-3, "a panel's own metres go first");
        }

        private double ServiceTime()
        {
            object answer = SimuLeanCommands.RunHeadless(1000, 1, 1, "", $"t={At(0).name}.stay_avg", "", "metrics");
            var run = (Newtonsoft.Json.Linq.JObject)(answer is System.Threading.Tasks.Task<object> t ? t.Result : answer);
            return (double)run["scenarios"][0]["metrics"]["t"]["mean"];
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void ALargePanelIsDrawnWithSeveralOfTheModelNotOneStretched()
        {
            var go = new GameObject("Item");
            try
            {
                var look = go.AddComponent<ParametricBlockLook>();
                look.variants.Add(new ParametricBlockLook.Variant
                {
                    kinds = "flat", model = LibraryModels.Load("ShipStages/Panel_Stiffened.fbx"), nominalSize = new Vector3(7.2f, 0.32f, 6f), tile = true
                });
                look.defaultSize = new Vector3(14.4f, 0.32f, 12f);
                look.Bind(null);
                Assert.AreEqual(4, look.Look.transform.childCount);
                Assert.AreEqual(1f, look.Look.transform.localScale.x, 1e-3f, "at its own size");
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
