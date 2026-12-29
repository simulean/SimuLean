using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Headless;
using SimuLean.Intralogistics;
using SimuLean.Serialization;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The scene side of the parametric sorter (<see cref="UnityCrossBeltSorter"/>): one element extracted with a port per
    /// chute, its look generated from its size, and in a scene run its parts drawn by it — the items on the loop with the
    /// carriers and down their chute, a click on a chute answering that chute's element.
    /// </summary>
    public class CrossBeltSorterSceneTests : SceneTestFixture
    {
        private UnityCrossBeltSorter Sorter()
        {
            var s = Test.Make<UnityCrossBeltSorter>("Sorter");
            s.transform.SetPositionAndRotation(new Vector3(3f, 0f, -2f), Quaternion.Euler(0f, 30f, 0f));
            s.straightLength = 6f;
            s.curveRadius = 2f;
            s.chutesPerStraight = 3;
            s.firstChute = 2f;
            s.chuteSpacing = 1.4f;
            return s;
        }

        private static Transform Body(UnityCrossBeltSorter s, string part) => s.transform.Find("Body/" + part);

        [Test]
        public void TheCarriersShiftIsTheRingPhaseModuloThePitch()
        {
            Assert.AreEqual(0.0, UnityCrossBeltSorter.CarrierShift(0, 1.5, 0.7, 0), 1e-12, "a carrier at the induction at the phase");
            Assert.AreEqual(0.15, UnityCrossBeltSorter.CarrierShift(0.1, 1.5, 0.7, 0), 1e-12);
            Assert.AreEqual(0.0, UnityCrossBeltSorter.CarrierShift(0.7 / 1.5, 1.5, 0.7, 0), 1e-12, "one pitch later: the next carrier");
            Assert.AreEqual(0.55, UnityCrossBeltSorter.CarrierShift(0, 1.5, 0.7, 0.1), 1e-12, "a carrier at the induction at 0.1: 0.15 m short");
        }

        [Test]
        public void ItsNextElementsAreItsChutesInOrder()
        {
            var s = Sorter();
            var a = Test.Make<UnitySink>("A");
            var r = Test.Make<UnitySink>("R");
            s.nextElements = new List<SElement> { null, a, a };
            s.rejectTo = r;
            var x = SceneExtractor.Extract(Test.Root);
            var ports = x.Config.Connections.Where(c => c.SourceId == x.ElementIds[s]).Select(c => (c.ConnectionType, c.Port, x.ElementOf(c.TargetId).name));
            CollectionAssert.AreEqual(new[] { ("PortOutput", "2", "A"), ("PortOutput", "3", "A"), ("PortOutput", "reject", "R") }, ports.ToArray());
            var settings = x.Config.Elements.Single(e => e.Id == x.ElementIds[s]).SettingsAs<CrossBeltSorterSettings>();
            Assert.AreEqual(1.4, settings.ChuteSpacing, "a typed number is the model's, with no single-precision tail");
        }

        [Test]
        public void ADeletedDestinationLeavesTheOtherChutesWhereTheyWere()
        {
            var s = Sorter();
            var a = Test.Make<UnitySink>("A");
            var b = Test.Make<UnitySink>("B");
            s.nextElements = new List<SElement> { a, b };
            Object.DestroyImmediate(a.gameObject);
            ConnectionCleaner.Clean(s.gameObject.scene);
            Assert.AreEqual(2, s.nextElements.Count, "chute 2 is still chute 2");
            Assert.AreSame(b, s.nextElements[1]);

            var c = Test.Make<UnitySink>("C");
            s.nextElements.Add(c);
            s.rejectTo = c;
            SimuLeanEditCommands.DisconnectOf("Sorter", "B");
            Assert.AreEqual(3, s.nextElements.Count);
            Assert.IsTrue(s.nextElements[1] == null, "disconnected");
            Assert.AreSame(c, s.nextElements[2], "disconnecting chute 2 leaves chute 3");
            var reject = SceneConnections.All().Single(x => x.From == s && x.Index < 0);
            Assert.AreSame(c, reject.To, "the reject chute's connection is drawn too");
            ConnectionModel.Remove(reject);
            Assert.IsNull(s.rejectTo);
            ConnectionModel.Remove(SceneConnections.All().Single(x => x.From == s));
            Assert.AreEqual(0, s.nextElements.Count, "nothing connected: no empty places left");
        }

        [Test]
        public void ItsLookIsGeneratedFromItsSize()
        {
            var s = Sorter();
            s.Rebuild();
            var spec = s.Spec();
            Assert.AreEqual((int)System.Math.Round(spec.RingLength / spec.CarrierPitch), Body(s, "Carriers").childCount, "a carrier per pitch");
            Assert.AreEqual(3 * 2 + 1, Body(s, "Chutes").childCount, "the chutes and the reject chute");
            var deck = Body(s, "Deck").GetComponent<MeshFilter>().sharedMesh.bounds;
            Assert.AreEqual(6f + 2f * (2f + 0.39f), deck.size.x, 0.02f, "the straight and the two half-turns, to the outside of the rails");
            Assert.AreEqual(4f + 2f * 0.39f, deck.size.z, 0.02f);
            // the first chute leaves the first straight outwards (−Z), its foot below its top
            var chute = Body(s, "Chutes").GetChild(0);
            Assert.That(Vector3.Distance(chute.localPosition, new Vector3(2f, 0f, -0.39f)), Is.LessThan(1e-3f), chute.localPosition.ToString());
            Assert.That(Vector3.Dot(chute.localRotation * Vector3.forward, Vector3.back), Is.GreaterThan(0.999f));
            var slide = chute.GetComponent<MeshFilter>().sharedMesh.bounds;
            float drop = s.deckHeight - s.chuteFootHeight;
            Assert.AreEqual(Mathf.Sqrt(s.chuteLength * s.chuteLength - drop * drop), slide.max.z, 0.05f, "it reaches as far as its length down the slope");
            Assert.AreEqual(0f, slide.min.y, 1e-3f, "on legs from the floor");

            var before = Body(s, "Deck");
            s.RebuildIfChanged();
            Assert.AreSame(before, Body(s, "Deck"), "nothing changed: not built again");
            s.straightLength = 8f;
            s.RebuildIfChanged();
            Assert.AreEqual(8f + 2f * (2f + 0.39f), Body(s, "Deck").GetComponent<MeshFilter>().sharedMesh.bounds.size.x, 0.02f);
        }

        [Test]
        public void TwoChutesAtOnePositionAreOneOnEachSide()
        {
            var s = Sorter();
            s.chutePositions = new List<float> { 3f, 3f };
            s.Rebuild();
            var chutes = Body(s, "Chutes");
            Assert.Less(chutes.GetChild(0).localPosition.z, 0f, "the first one outside");
            Assert.Greater(chutes.GetChild(1).localPosition.z, 0f, "the second one inside");
        }

        [Test]
        public void AnOutletWithoutAChuteIsNotDrawnAndKeepsItsPlace()
        {
            var s = Sorter();
            s.chuteLengths = new List<float> { 0f, 2f };
            s.rejectLength = 0f;
            s.Rebuild();
            var chutes = Body(s, "Chutes");
            Assert.AreEqual(3 * 2 + 1, chutes.childCount);
            Mesh Of(int k) => chutes.GetChild(k).GetComponent<MeshFilter>().sharedMesh;
            Assert.IsTrue(Of(0) == null && Of(6) == null, "no chute");
            Assert.Greater(Of(2).bounds.max.z, Of(1).bounds.max.z + 0.5f, "a chute as long as it is: 2 m, then the common 3 m");
            CollectionAssert.AreEqual(new[] { 0.0, 2.0 }, SceneExtractor.Extract(Test.Root).Config.Elements.Single().SettingsAs<CrossBeltSorterSettings>().ChuteLengths);
        }

        [Test]
        [RequiresPack(SimuLeanPacks.Showcases)]
        public void AShowcaseSavedWithItIsNotBuiltAgainWhenItOpens()
        {
            const string path = "Assets/SimuLean.Packs/Showcases/Scenes/Fulfilment_Centre.unity";
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path, UnityEditor.SceneManagement.OpenSceneMode.Additive);
            try
            {
                var s = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<UnityCrossBeltSorter>(true)).Single();
                var deck = Body(s, "Deck").GetComponent<MeshFilter>().sharedMesh;
                s.RebuildIfChanged();
                Assert.AreSame(deck, Body(s, "Deck").GetComponent<MeshFilter>().sharedMesh);
            }
            finally { UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, true); }
        }

        [Test]
        public void ItsCarriersAreBeltsTraysOrPlates()
        {
            var s = Sorter();
            s.Rebuild();
            Transform First() => Body(s, "Carriers").GetChild(0);
            float RailTop() => Body(s, "Deck").GetComponent<MeshFilter>().sharedMesh.bounds.max.y;
            float belts = RailTop();
            s.carrier = SorterCarrier.TiltTray;
            s.RebuildIfChanged();
            Assert.IsNotNull(First().Find("Tray"), "a tray on its trolley");
            Assert.AreEqual(belts - CrossBeltSorterMesh.TrayRise, RailTop(), 1e-3f, "the trays stand above the rails");
            s.carrier = SorterCarrier.Plate;
            s.RebuildIfChanged();
            Assert.AreEqual(0, First().childCount, "no tray left");
            Assert.AreEqual(s.Spec().CarrierPitch, First().GetComponent<MeshFilter>().sharedMesh.bounds.size.z, 0.05f, "plate next to plate");
        }

        [Test]
        public void ATrayTipsAtTheOutletOfItsItemAndNoOther()
        {
            var s = Sorter();
            s.carrier = SorterCarrier.TiltTray;
            s.chuteLengths = new List<float> { 0f };   // outlet 1 straight into the sink, on the outside of the first straight
            s.Rebuild();
            Feed(s, "route = 1");
            var sink = Test.Make<UnitySink>("Sink");
            s.nextElements = new List<SElement> { sink };
            var clock = new SimClock(1);
            var model = SceneModelBuilder.Build(clock, new List<SElement>(), Test.Root);
            int out1 = 0;
            model.Find("Sink").ItemEntered += (e, item) => out1++;
            model.StartModel();
            var carriers = Body(s, "Carriers").Cast<Transform>().ToList();
            float Angle(Transform c) => Mathf.DeltaAngle(0f, c.GetChild(0).localEulerAngles.z);
            bool tipped = false;
            for (double t = 0.05; t < 40; t += 0.05)
            {
                clock.AdvanceClock(t);
                s.Step();
                var now = carriers.Where(c => Mathf.Abs(Angle(c)) > 0.5f).ToList();
                if (out1 == 0) Assert.AreEqual(0, now.Count, $"level before its outlet, at {t}");
                foreach (var c in now)
                {
                    tipped = true;
                    Assert.Less(Angle(c), 0f, "to the outside");
                    Assert.That(c.localPosition.x, Is.InRange(2f - 0.1f, 2f + 1.9f), "just past outlet 1");
                    Assert.AreEqual(0f, c.localPosition.z, 1e-3f);
                }
            }
            Assert.IsTrue(tipped && out1 > 3, $"{out1} out");
        }

        [Test]
        public void APrefabInstanceIsDrawnAndResized()
        {
            const string path = "Assets/CrossBeltSorterSceneTests_Temp.prefab";
            var s = Sorter();
            s.Rebuild();
            try
            {
                var prefab = PrefabUtility.SaveAsPrefabAsset(s.gameObject, path);
                var copy = ((GameObject)PrefabUtility.InstantiatePrefab(prefab, Test.Root.transform)).GetComponent<UnityCrossBeltSorter>();
                copy.RebuildIfChanged();
                Assert.IsNotNull(Body(copy, "Deck").GetComponent<MeshFilter>().sharedMesh, "its deck is drawn");
                copy.chutesPerStraight = 2;
                copy.straightLength = 5f;
                copy.RebuildIfChanged();
                Assert.AreEqual(1, copy.transform.Cast<Transform>().Count(t => t.name == "Body"));
                var shown = Body(copy, "Chutes").Cast<Transform>().Where(t => t.gameObject.activeSelf).Select(t => t.name);
                CollectionAssert.AreEqual(new[] { "Chute 01", "Chute 02", "Chute 03", "Chute 04", "Reject" }, shown.ToArray());
                var spec = copy.Spec();
                Assert.AreEqual((int)System.Math.Round(spec.RingLength / spec.CarrierPitch), Body(copy, "Carriers").Cast<Transform>().Count(t => t.gameObject.activeSelf));
            }
            finally { AssetDatabase.DeleteAsset(path); }
        }

        [Test]
        public void ARunsItemsDoNotOutliveTheTestScene()
        {
            var open = Test.Scene;
            var before = open.GetRootGameObjects();
            using (var run = new TestScene("Run"))
            {
                // an item of a run stands beside the model, not under it
                UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(new GameObject("Item"), run.Scene);
            }
            CollectionAssert.AreEquivalent(before, open.GetRootGameObjects());
        }

        [Test]
        public void ItsItemsStandWithTheCarriersWhileItIsStopped()
        {
            var s = Sorter();
            s.Rebuild();
            Feed(s, "route = 6");
            var clock = new SimClock(1);
            var model = SceneModelBuilder.Build(clock, new List<SElement>(), Test.Root);
            model.StartModel();
            var ring = Enumerable.Range(0, 8).Select(i => (LengthLimitedQueue)model.Find($"Sorter_Ring{i:00}")).ToList();
            // on its way along the first straight, far from both ends of its lane
            var lane = ring[0];
            double t = 0;
            while (t < 30 && !(lane.GetQueueLength() > 0 && lane.CentreTravelLeft(lane.ItemsOnLane(0)[0]) is double left && left > 0.3 && left < 0.7)) { t += 0.01; clock.AdvanceClock(t); s.Step(); }
            var item = lane.ItemsOnLane(0)[0];
            Vector3 At() => ((GameObject)item.vItem).transform.position;
            Vector3 stoodAt = At();
            var tokens = ring.ConvertAll(l => l.Stop(new StopRequest { State = ElementState.STOPPED, Mode = StopMode.Immediate }));
            for (int i = 1; i <= 50; i++) { clock.AdvanceClock(t + i * 0.1); s.Step(); }
            Assert.Less(Vector3.Distance(stoodAt, At()), 1e-3f, "it stands while the ring does");
            for (int i = 0; i < ring.Count; i++) ring[i].Resume(tokens[i]);
            clock.AdvanceClock(t + 5.1);
            s.Step();
            Assert.AreEqual(0.1f * s.speed, Vector3.Distance(stoodAt, At()), 0.01f, "it goes on from where it stood");
        }

        [Test]
        public void ItsChutesFeedACombinerInItsInputOrder()
        {
            var s = Sorter();
            Feed(s, "route = 2");
            var other = Test.Make<UnitySource>("Cartons");
            other.mode = SourceMode.InterArrival;
            var pack = Test.Make<UnityCombiner>("Pack");
            other.nextElements.Add(pack);
            s.nextElements = new List<SElement> { null, pack };
            pack.inputOrder = new List<SElement> { s, other };
            var x = SceneExtractor.Extract(Test.Root);
            var built = CompositeExpansion.Expand(x.Config).Elements.Single(e => e.Name == "Pack").SettingsAs<CombinerSettings>();
            CollectionAssert.AreEqual(new[] { "Sorter_Chute02", x.ElementIds[other] }, built.InputOrder);
        }

        // parcels into the sorter, one a time unit
        private void Feed(UnityCrossBeltSorter s, string label)
        {
            var parcel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            parcel.transform.SetParent(Test.Root.transform);
            var source = Test.Make<UnitySource>("Parcels");
            source.itemPrefab = parcel;
            source.mode = SourceMode.InterArrival;
            source.createLabels = new List<string> { label };
            source.nextElements.Add(s);
        }

        [Test]
        public void InASceneRunItDrawsItsItemsOnTheCarriersAndDownTheirChute()
        {
            var s = Sorter();
            s.Rebuild();
            Feed(s, "route = 2");
            var clock = new SimClock(1);
            var bound = new List<SElement>();
            var model = SceneModelBuilder.Build(clock, bound, Test.Root);
            CollectionAssert.Contains(bound, s, "bound with the run, so its views are cleared with it");
            model.StartModel();
            var chute = (LengthLimitedQueue)model.Find("Sorter_Chute02");
            Assert.IsTrue(s.HasPart(chute));

            bool onRing = false;
            for (double t = 0.05; t < 60 && chute.GetQueueLength() < 2; t += 0.05)
            {
                clock.AdvanceClock(t);
                s.Step();
                var lane = (LengthLimitedQueue)model.Find("Sorter_Ring01");
                foreach (Item item in lane.ItemsOnLane(0))
                {
                    onRing = true;
                    Vector3 p = s.transform.InverseTransformPoint(((GameObject)item.vItem).transform.position);
                    Assert.AreEqual(s.deckHeight, p.y, 1e-3f, "on the belts");
                    Assert.AreEqual(0f, p.z, 1e-3f, "on the first straight's centre line");
                    float nearest = Body(s, "Carriers").Cast<Transform>().Min(c => Vector3.Distance(c.localPosition, p));
                    Assert.Less(nearest, 0.01f, $"on a carrier at {t}");
                }
            }
            Assert.IsTrue(onRing, "items rode past the first chute");
            Assert.AreEqual(2, chute.GetQueueLength(), "nothing takes them: they stand on chute 2");
            for (int i = 1; i <= 100; i++) { clock.AdvanceClock(60 + i * 0.05); s.Step(); }
            var first = s.transform.InverseTransformPoint(((GameObject)chute.ItemsOnLane(0)[0].vItem).transform.position);
            Assert.AreEqual(2f + 1.4f, first.x, 1e-2f, "in line with chute 2");
            Assert.Less(first.z, -2f, "near its foot, outside the loop");
            Assert.Less(first.y, s.deckHeight - 0.4f, "down the slope");

            Assert.AreSame(chute, s.PartAt(Body(s, "Chutes").GetChild(1).gameObject), "a click on the chute is a click on its element");
            Assert.IsNull(s.PartAt(Body(s, "Deck").gameObject));
            Assert.AreSame(model.Find("Sorter_Ring00"), s.PartAt(s.gameObject), "the sorter chosen by its name: the lane where its items get on");
            Assert.AreEqual(s.PartNames().Count(), s.Parts.Count(), "every part, for what looks at its items");
            CollectionAssert.AreEquivalent(s.Parts.ToList(), ViewStateCheck.EngineElementsOf(s).ToList(), "the view check looks at them all");
            Assert.GreaterOrEqual(ViewStateCheck.EngineElementsOf(s).Sum(e => e.StatsCollector.ItemsInside.Count()), 2, "with the items on them");
            s.ClearViews();
            Assert.IsFalse(s.HasPart(chute));
        }
    }
}
