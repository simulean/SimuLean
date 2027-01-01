using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The <i>3D model</i> field of the Visual section: it gives an element a model of its own and takes it away again, in one
    /// undo step for all those selected, and neither the scene nor the results notice that it exists.
    /// </summary>
    public class StationModelFieldTests : SceneTestFixture
    {
        private const string Folder = "Assets/__StationModelFieldTests__";
        protected override string RootName => "FieldModel";

        private static GameObject Cnc => LibraryModels.Load("CncMachine/CncMachine.fbx");
        private static GameObject Bench => LibraryModels.Load("PackingBench/PackingBench.fbx");

        private T Place<T>(string type, string name, float x = 0) where T : SElement
        {
            SimuLeanCommands.AddElement(type, name, x, 0, 0, RootName);
            Undo.IncrementCurrentGroup();
            return Test.Root.GetComponentsInChildren<T>(true).Single(e => e.name == name);
        }

        private static bool StandInShows(SElement e) => e.transform.Find(StationModel.StandInChild).gameObject.activeSelf;

        [OneTimeTearDown]
        public void RemoveFolder() => AssetDatabase.DeleteAsset(Folder);

        [Test]
        public void AModelIsGivenAndUndoneInOneStep()
        {
            var machine = Place<UnityMultiServer>("Multi-Server", "Machine");
            Assert.IsNull(machine.GetComponent<StationModel>(), "a plain Multi-Server");

            StationModelField.Apply(new[] { machine }, Cnc);
            var sm = machine.GetComponent<StationModel>();
            Assert.AreEqual(Cnc, sm.custom);
            Assert.IsNotNull(sm.Instance, "built at once");
            Assert.IsFalse(StandInShows(machine), "in the place of the stand-in");

            Undo.PerformUndo();
            Assert.IsNull(machine.GetComponent<StationModel>());
            Assert.IsNull(machine.transform.Find(StationModel.ModelChild));
            Assert.IsTrue(StandInShows(machine), "one step takes everything back");

            Undo.PerformRedo();
            Assert.IsNotNull(machine.GetComponent<StationModel>().Instance);
            Assert.IsFalse(StandInShows(machine));
        }

        [Test]
        public void AnotherModelIsUndoneToTheFormerOne()
        {
            var machine = Place<UnityMultiServer>("Multi-Server", "Machine");
            StationModelField.Apply(new[] { machine }, Cnc);
            StationModelField.Apply(new[] { machine }, Bench);
            Undo.PerformUndo();
            var sm = machine.GetComponent<StationModel>();
            Assert.AreEqual(Cnc, sm.custom);
            Assert.IsFalse(sm.Stale, "the model shown is the one it names");
            Assert.AreEqual(1, machine.transform.Cast<Transform>().Count(t => t.name == StationModel.ModelChild));
        }

        [Test]
        public void EmptiedItGoesBackToTheStandIn()
        {
            var machine = Place<UnityMultiServer>("Multi-Server", "Machine");
            StationModelField.Apply(new[] { machine }, Cnc);
            StationModelField.Apply(new[] { machine }, null);
            Assert.IsNull(machine.GetComponent<StationModel>().Instance);
            Assert.IsTrue(StandInShows(machine));
        }

        [Test]
        public void EmptiedItGoesBackToTheLookItCameWith()
        {
            var machine = Place<UnityMultiServer>("CNC Machine", "Machine");
            var sm = machine.GetComponent<StationModel>();
            StationModelField.Choose(new[] { machine }, 1);
            var second = sm.Chosen;
            StationModelField.Apply(new[] { machine }, Bench);
            Assert.AreEqual(Bench, sm.Chosen);
            StationModelField.Apply(new[] { machine }, null);
            Assert.AreEqual(second, sm.Chosen);
            Assert.IsNotNull(sm.Instance);
        }

        [Test]
        public void ChoosingALookTakesTheOwnModelAway()
        {
            var machine = Place<UnityMultiServer>("CNC Machine", "Machine");
            var sm = machine.GetComponent<StationModel>();
            StationModelField.Apply(new[] { machine }, Bench);
            StationModelField.Choose(new[] { machine }, 1);
            Assert.IsNull(sm.custom);
            Assert.AreEqual(sm.options[1].model, sm.Chosen);
            Assert.IsFalse(sm.Stale);
        }

        [Test]
        public void TheTurnIsSeenAtOnce()
        {
            var machine = Place<UnityMultiServer>("Multi-Server", "Machine");
            StationModelField.Apply(new[] { machine }, Cnc);
            var sm = machine.GetComponent<StationModel>();
            Quaternion before = sm.Instance.localRotation;
            StationModelField.Turn(new[] { machine }, 90);
            Assert.AreEqual(90f, Quaternion.Angle(before, sm.Instance.localRotation), 0.01f);
            Undo.PerformUndo();
            Assert.AreEqual(0f, Quaternion.Angle(before, sm.Instance.localRotation), 0.01f);
        }

        [Test]
        public void SeveralElementsChangeAndGoBackTogether()
        {
            var two = new[] { Place<UnityMultiServer>("Multi-Server", "One"), Place<UnityMultiServer>("Multi-Server", "Two", 5) };
            StationModelField.Apply(two, Cnc);
            Assert.IsTrue(two.All(m => m.GetComponent<StationModel>().Instance != null));
            Undo.PerformUndo();
            Assert.IsTrue(two.All(m => m.GetComponent<StationModel>() == null && StandInShows(m)));
        }

        // ── a Source, a Queue and a Sink: the element itself is a thin pad ───

        private static readonly string[] Pads = { "Source", "Queue", "Sink" };

        private static Bounds BoundsOf(Transform model)
        {
            var b = model.GetComponentInChildren<Renderer>().bounds;
            foreach (var r in model.GetComponentsInChildren<Renderer>()) b.Encapsulate(r.bounds);
            return b;
        }

        private static void Same(Bounds expected, Bounds seen, string what)
        {
            Assert.Less((expected.min - seen.min).magnitude, 0.01f, $"{what}: {expected} but {seen}");
            Assert.Less((expected.max - seen.max).magnitude, 0.01f, $"{what}: {expected} but {seen}");
        }

        [UnityTest]
        public IEnumerator AModelOnAPadHasItsSizeAndStandsOnTheFloorWhateverTheScale()
        {
            var machine = Place<UnityMultiServer>("Multi-Server", "Machine");
            foreach (string type in Pads)
            {
                var e = Place<SElement>(type, "The " + type);
                foreach (var scale in new[] { e.transform.localScale, new Vector3(5f, 0.3f, 2f), Vector3.one })
                    foreach (float turn in new[] { 0f, 30f })
                    {
                        foreach (var one in new SElement[] { machine, e })
                        {
                            StationModelField.Apply(new[] { one }, Cnc);
                            StationModelField.Turn(new[] { one }, turn);
                        }
                        var expected = BoundsOf(machine.GetComponent<StationModel>().Instance);
                        Same(expected, BoundsOf(e.GetComponent<StationModel>().Instance), $"{type}, turned {turn}");
                        e.transform.localScale = scale;   // scaled afterwards, with the model on
                        EditorApplication.QueuePlayerLoopUpdate();
                        yield return null;
                        yield return null;
                        Same(expected, BoundsOf(e.GetComponent<StationModel>().Instance), $"{type} scaled {scale}, turned {turn}");
                    }
            }
        }

        [Test]
        public void TheShapeOfASourceOrASinkStepsAsideAndThePadOfAQueueKeepsItsSwitch()
        {
            foreach (string type in Pads)
            {
                var e = Place<SElement>(type, "The " + type);
                var own = e.GetComponent<Renderer>();
                StationModelField.Apply(new[] { e }, Cnc);
                Assert.AreEqual(type == "Queue", own.enabled, type);
                Undo.PerformUndo();
                Assert.IsTrue(own.enabled && e.GetComponent<StationModel>() == null, type + ", undone");
                Undo.PerformRedo();
                Assert.AreEqual(type == "Queue", own.enabled, type + ", done again");
                StationModelField.Show(new[] { e }, StationModel.Look.None);
                Assert.IsEmpty(Seen(e), type + ", nothing");
                StationModelField.Show(new[] { e }, StationModel.Look.Model);
                Assert.AreEqual(type == "Queue", own.enabled, type + ", its model again");
                Assert.IsTrue(e.GetComponent<StationModel>().AtItsSize, type);
                StationModelField.Apply(new[] { e }, null);
                Assert.IsTrue(own.enabled, type + ", emptied");
            }
            var queue = Place<UnityQueue>("Queue", "Bare", 5);
            StationModelField.Apply(new[] { queue }, Cnc);
            queue.showFootprint = false;
            queue.ApplyFootprintVisibility();
            Assert.IsFalse(queue.GetComponent<Renderer>().enabled, "Show pad");
        }

        [Test]
        public void TheItemsOfAQueueStandWhereTheyStoodWithoutTheModel()
        {
            MakeFolder();
            var block = GameObject.CreatePrimitive(PrimitiveType.Cube);   // a model without places for items
            var plainModel = PrefabUtility.SaveAsPrefabAsset(block, Folder + "/Block.prefab");
            Object.DestroyImmediate(block);
            var queue = Place<UnityQueue>("Queue", "Queue");
            var items = Enumerable.Range(0, 12).Select(i =>
            {
                var view = GameObject.CreatePrimitive(PrimitiveType.Cube);
                view.transform.localScale = Vector3.one * 0.4f;
                return new Item(0) { vItem = view };
            }).ToList();
            Vector3[] Places()
            {
                ItemLayout.Arrange(queue, items, QueueLayoutMode.Grid, 0f, Vector2.zero, null, 0f);
                return items.Select(i => ((GameObject)i.vItem).transform.position).ToArray();
            }
            foreach (bool pad in new[] { true, false })
            {
                queue.showFootprint = pad;
                queue.ApplyFootprintVisibility();
                var before = Places();
                StationModelField.Apply(new[] { queue }, plainModel);
                var now = Places();
                for (int i = 0; i < now.Length; i++)
                    Assert.Less((before[i] - now[i]).magnitude, 1e-4f, (pad ? "on its pad" : "on the floor, the pad hidden") + $", item {i}");
                Object.DestroyImmediate(queue.GetComponent<StationModel>().Instance.gameObject);
                Object.DestroyImmediate(queue.GetComponent<StationModel>());
            }
            foreach (var item in items) Object.DestroyImmediate((GameObject)item.vItem);
        }

        [Test]
        public void TheLayoutTakesAModelOnAPadForTheShapeOfTheElement()
        {
            var machine = Place<UnityMultiServer>("Multi-Server", "Machine");
            StationModelField.Apply(new[] { machine }, Cnc);
            foreach (string type in Pads)
            {
                var e = Place<SElement>(type, "The " + type);
                StationModelField.Apply(new[] { e }, Cnc);
                var seen = ModelLayout.BoundsOf(e.gameObject);
                Assert.IsNotNull(seen, type);
                Assert.AreEqual(ModelLayout.BoundsOf(machine.gameObject).Value.max.y, seen.Value.max.y, 0.01f, type);
            }
        }

        /// <summary>A model put on a pad before it was drawn at its size is flat, beside the shape of the pad: it stays so until it is chosen again.</summary>
        [UnityTest]
        public IEnumerator ASinkSavedWithAModelLooksTheSame()
        {
            var sink = Place<UnitySink>("Sink", "Out");
            var sm = sink.gameObject.AddComponent<StationModel>();
            var flat = (GameObject)PrefabUtility.InstantiatePrefab(Cnc, sink.transform);
            flat.name = StationModel.ModelChild;
            using (var so = new SerializedObject(sm))
            {
                so.FindProperty("custom").objectReferenceValue = Cnc;
                so.FindProperty("shownSource").objectReferenceValue = Cnc;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
            var before = BoundsOf(flat.transform);
            MakeFolder();
            string path = Folder + "/OldSink.unity";
            Assert.IsTrue(EditorSceneManager.SaveScene(Test.Scene, path, saveAsCopy: true));
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            var again = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<UnitySink>(true)).Single();
            Inspect(again);
            EditorApplication.QueuePlayerLoopUpdate();
            yield return null;
            yield return null;
            var now = again.GetComponent<StationModel>();
            Same(before, BoundsOf(now.Instance), "the model");
            Assert.IsFalse(now.AtItsSize);
            Assert.IsTrue(again.GetComponent<Renderer>().enabled, "and its own shape");
            Assert.IsFalse(scene.isDirty);
            EditorSceneManager.CloseScene(scene, true);
        }

        [Test]
        public void AnEmptyBoxSaysThatThePlainShapeIsSeen()
        {
            foreach (string type in Pads.Append("Multi-Server"))
            {
                var e = Place<SElement>(type, "The " + type);
                Assert.IsNull(StationModelField.Shown(e), type);
                Assert.IsNotNull(StationModelField.PlainNotice(e), type);
                StationModelField.Apply(new[] { e }, Cnc);
                Assert.IsNull(StationModelField.PlainNotice(e), type);
                StationModelField.Show(new[] { e }, StationModel.Look.None);
                Assert.IsNull(StationModelField.PlainNotice(e), type + ": nothing is seen");
            }
        }

        // ── the rows of More of the look ─────────────────────────────────────

        [UnityTest]
        public IEnumerator TheMarkIsUndoneInOneStep()
        {
            var machine = Place<UnityMultiServer>("Multi-Server", "Machine");
            StationModelField.Show(new[] { machine }, StationModel.Look.Virtual);
            var sm = machine.GetComponent<StationModel>();
            var before = (sm.virtualSize, sm.virtualCaption, BoundsOf(sm.Marker).size);
            Undo.IncrementCurrentGroup();
            using (var so = new SerializedObject(new Object[] { sm }))
            {
                so.FindProperty("virtualSize").vector2Value = new Vector2(4f, 3f);
                so.FindProperty("virtualCaption").stringValue = "At home";
                StationModelField.SetMark(new List<StationModel> { sm }, so);
            }
            Assert.Greater(BoundsOf(sm.Marker).size.x, before.Item3.x + 1f, "seen at once");
            Undo.PerformUndo();
            yield return null;
            yield return null;
            Assert.AreEqual((before.virtualSize, before.virtualCaption), (sm.virtualSize, sm.virtualCaption));
            Assert.AreEqual(before.Item3.x, BoundsOf(sm.Marker).size.x, 0.01f, "drawn as before");
        }

        [Test]
        public void AChangeInTheLooksItBringsIsSeenAtOnceAndUndoneInOneStep()
        {
            var machine = Place<UnityMultiServer>("CNC Machine", "Machine");
            var sm = machine.GetComponent<StationModel>();
            var came = sm.Chosen;
            Undo.IncrementCurrentGroup();
            using (var so = new SerializedObject(new Object[] { sm }))
            {
                so.FindProperty("options").GetArrayElementAtIndex(0).FindPropertyRelative("model").objectReferenceValue = Bench;
                StationModelField.SetLooks(new[] { machine }, so);
            }
            Assert.AreEqual(Bench, sm.Chosen);
            Assert.IsFalse(sm.Stale, "built at once");
            Undo.PerformUndo();
            Assert.AreEqual(came, sm.Chosen);
            Assert.IsFalse(sm.Stale, "and back with one step");
            Assert.AreEqual(1, machine.transform.Cast<Transform>().Count(t => t.name == StationModel.ModelChild));
        }

        [Test]
        public void AnInstanceOfAPrefabKeepsItsModelWhenTheSceneIsOpenedAgain()
        {
            var machine = Place<UnityMultiServer>("Multi-Server", "Machine");
            StationModelField.Apply(new[] { machine }, Cnc);
            Saved("Instance", scene =>
            {
                var again = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<UnityMultiServer>(true)).Single();
                Assert.IsTrue(PrefabUtility.IsPartOfPrefabInstance(again));
                Assert.IsNotNull(again.GetComponent<StationModel>().Instance);
                Assert.IsFalse(StandInShows(again));
            });
        }

        [Test]
        public void AStationThatIsAPrefabWithItsModelTakesAnother()
        {
            var machine = Place<UnityMultiServer>("Multi-Server", "Machine");
            StationModelField.Apply(new[] { machine }, Cnc);
            MakeFolder();
            var prefab = PrefabUtility.SaveAsPrefabAsset(machine.gameObject, Folder + "/Station.prefab");
            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, Test.Root.transform);
            var placed = instance.GetComponent<UnityMultiServer>();
            Undo.IncrementCurrentGroup();
            StationModelField.Apply(new[] { placed }, Bench);
            var sm = placed.GetComponent<StationModel>();
            Assert.AreEqual(Bench, sm.Chosen);
            Assert.AreEqual(1, instance.transform.Cast<Transform>().Count(t => t.name == StationModel.ModelChild));
            Assert.IsFalse(sm.Stale);
        }

        [Test]
        public void ASceneOpenedAndLookedAtIsNotModified()
        {
            Place<UnityMultiServer>("Multi-Server", "Plain");
            var other = Place<UnityMultiServer>("Multi-Server", "Dressed", 5);
            StationModelField.Apply(new[] { other }, Cnc);
            Place<UnitySink>("Sink", "Out", 10);
            Saved("Untouched", scene =>
            {
                foreach (var e in scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<SElement>(true)))
                {
                    var editor = UnityEditor.Editor.CreateEditor(e);
                    try { StationModelField.SizeNotice(new[] { e.GetComponent<StationModel>() }); StationModelField.Offered(e); editor.serializedObject.Update(); }
                    finally { Object.DestroyImmediate(editor); }
                    if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) continue;   // nothing is drawn
                    string picture = System.IO.Path.GetTempFileName();
                    try { InspectorCapture.Capture(e.gameObject, picture, 460, 900); }
                    finally { System.IO.File.Delete(picture); }
                }
                Assert.IsFalse(scene.isDirty);
            });
        }

        [Test]
        public void ARunGivesTheSameResultsWithAndWithoutAModel()
        {
            var source = Place<UnitySource>("Source", "In", -10);
            var queue = Place<UnityQueue>("Queue", "Wait", -5);
            var machine = Place<UnityMultiServer>("Multi-Server", "Machine");
            var sink = Place<UnitySink>("Sink", "Out", 5);
            SimuLeanCommands.Connect("In", "Wait");
            SimuLeanCommands.Connect("Wait", "Machine");
            SimuLeanCommands.Connect("Machine", "Out");
            string Run() => JToken.FromObject(SimuLeanCommands.RunHeadless(500, 1, 7, "", "out=Out.input;wait=Wait.stay_avg;stay=Machine.stay_avg;busy=Machine.utilization", RootName, "metrics"))
                                  .SelectTokens("$..metrics").Aggregate("", (a, t) => a + t.ToString());
            string plain = Run();
            Assert.IsNotEmpty(plain);
            StationModelField.Apply(new SElement[] { source, queue, machine, sink }, Cnc);
            Assert.AreEqual(plain, Run());
        }

        /// <summary>Every element that has the field shows the new model alone (a Queue on its pad), whatever the Library draws it with, and goes back whole.</summary>
        [Test]
        public void TheNewModelIsTheOnlyOneSeenOnEveryElementWithTheField()
        {
            var wrong = new List<string>();
            float x = 0;
            foreach (var type in TypeCache.GetTypesDerivedFrom<SElement>().Where(t => !t.IsAbstract && StationModelField.IsDrawnAsStation(t)))
            {
                string name = type.GetCustomAttribute<SimuLeanElementAttribute>().DisplayName;
                var e = Place<SElement>(name, "The " + name, x += 5);
                if (!StationModelField.Offered(e)) continue;
                var before = Seen(e);
                StationModelField.Apply(new[] { e }, Cnc);
                var sm = e.GetComponent<StationModel>();
                var others = Seen(e).Where(r => !r.transform.IsChildOf(sm.Instance) && !(e is UnityQueue && r.gameObject == e.gameObject)).Select(r => r.name).ToList();
                if (others.Count > 0) wrong.Add($"{name} still shows {string.Join(", ", others)}");
                Undo.PerformUndo();
                if (Seen(e).Count != before.Count) wrong.Add($"{name}: {before.Count} pieces seen before and {Seen(e).Count} once undone");
            }
            Assert.IsEmpty(wrong, string.Join("\n", wrong));
        }

        private static List<Renderer> Seen(SElement e)
            => e.GetComponentsInChildren<Renderer>().Where(r => r.enabled && !(r is LineRenderer) && r.GetComponent<TextMesh>() == null).ToList();

        [Test]
        public void ThePlaceOfTheItemIsKeptWhenTheSceneIsOpenedAgain()
        {
            foreach (string type in new[] { "Combiner", "Separator", "Picking Station" })
            {
                var e = Place<SElement>(type, type, 0);
                var place = e.GetType().GetField("itemPosition");
                var before = place.GetValue(e) as Transform;
                StationModelField.Apply(new[] { e }, Cnc);
                Assert.IsNotNull(place.GetValue(e) as Transform, type + ": on the model");
                string at = AnimationUtility.CalculateTransformPath((Transform)place.GetValue(e), e.transform);
                Saved("Place " + type, scene =>
                {
                    var again = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<SElement>(true)).Single(o => o.name == type);
                    var kept = place.GetValue(again) as Transform;
                    Assert.IsNotNull(kept, type + ": lost with the scene");
                    Assert.AreEqual(at, AnimationUtility.CalculateTransformPath(kept, again.transform), type);
                });
                Undo.PerformUndo();
                Assert.AreEqual(before, place.GetValue(e) as Transform, type + ": undone");
            }
        }

        [Test]
        public void AnElementIsNotTakenForAModel()
        {
            var machine = Place<UnityMultiServer>("Multi-Server", "Machine");
            var element = PrefabUtility.GetCorrespondingObjectFromOriginalSource(machine.gameObject);
            Assert.IsNotNull(element.GetComponent<SElement>(), "the prefab that the Library places");
            StationModelField.Apply(new[] { machine }, element);
            Assert.AreEqual(1, Test.Root.GetComponentsInChildren<SElement>(true).Length, "a second machine inside the first would run");
            Assert.IsNull(machine.GetComponent<StationModel>(), "nothing is changed");
        }

        [Test]
        public void AModelInMillimetresIsSaidAndNotCorrected()
        {
            var machine = Place<UnityMultiServer>("Multi-Server", "Machine");
            StationModelField.Apply(new[] { machine }, Cnc);
            var sm = machine.GetComponent<StationModel>();
            Assert.IsNull(StationModelField.SizeNotice(new[] { sm }));
            sm.Instance.localScale *= 1000f;
            StringAssert.Contains("Scale Factor", StationModelField.SizeNotice(new[] { sm }));
            sm.Instance.localScale *= 1e-6f;
            StringAssert.Contains("Scale Factor", StationModelField.SizeNotice(new[] { sm }));
        }

        /// <summary>The elements with the field, by the Library's own data: one added there is decided here too.</summary>
        [Test]
        public void TheFieldIsOnlyOnElementsDrawnAsAStation()
        {
            var with = TypeCache.GetTypesDerivedFrom<SElement>().Where(t => !t.IsAbstract && StationModelField.IsDrawnAsStation(t))
                                .Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            CollectionAssert.AreEqual(new[]
            {
                "UnityAssemblyStation", "UnityCallOffPoint", "UnityCombiner", "UnityDelay", "UnityLineSideUnpacker", "UnityMultiServer", "UnityPickFace",
                "UnityPickingStation", "UnityQueue", "UnityResequencingBuffer", "UnitySeparator", "UnitySequencingStation", "UnitySink", "UnitySource", "UnityStacker",
            }, with, string.Join(", ", with));

            var delay = Place<UnityDelay>("Delay", "Transfer");
            Assert.IsTrue(StationModelField.Offered(delay));
            delay.itemView = DelayItemView.Conveyor;
            Assert.IsFalse(StationModelField.Offered(delay), "a conveyor's path is made of the pieces under it");
        }

        /// <summary>What an element is drawn with is seen in the field: the model it shows, or the objects under it that are its body.</summary>
        [Test]
        public void EveryElementOfTheLibraryWithAModelShowsItInTheField()
        {
            var wrong = new List<string>();
            var bodies = new List<string>();
            int shown = 0;
            foreach (var entry in SimuLeanWindow.CollectEntries())
            {
                GameObject go;
                try { go = SimuLeanWindow.Place(entry, Vector3.zero); }
                catch (Exception x) { wrong.Add($"{entry.Name}: {x.Message}"); continue; }
                if (go == null) continue;
                foreach (var e in go.GetComponentsInChildren<SElement>(true).Where(StationModelField.Offered))
                {
                    var sm = e.GetComponent<StationModel>();
                    var body = StationModelField.BodyOfItsOwn(e);
                    if (body.Count > 0) bodies.Add(entry.Name + ": " + e.name);
                    if (sm != null && sm.Instance != null)
                    {
                        shown++;
                        if (StationModelField.Shown(e) == null || StationModelField.Shown(e) != sm.Chosen) wrong.Add($"{entry.Name}: '{e.name}' shows a model and its field is empty");
                    }
                    else if (body.Count == 0 && StationModelField.Note(new[] { sm }).Length == 0 && StationModelField.PlainNotice(e) == null && Seen(e).Count > 0)
                        wrong.Add($"{entry.Name}: '{e.name}' is drawn with {string.Join(", ", Seen(e).Select(r => r.name).Take(4))}, which its field does not say");
                }
                Object.DestroyImmediate(go.transform.root.gameObject);
            }
            TestContext.Out.WriteLine($"{shown} models seen in the field; drawn by objects of their own: {string.Join("; ", bodies)}");
            Assert.IsEmpty(wrong, string.Join("\n", wrong));
            Assert.Greater(shown, 20);
        }

        [Test]
        public void AGantryPlacedUnderAStackerIsNotDrawnOver()
        {
            EditorApplication.ExecuteMenuItem(SimuLeanRoles.MenuRoot + SimuLeanRoles.Stations + "/Stacker with Gantry");
            var go = Selection.activeGameObject;
            go.transform.SetParent(Test.Root.transform);
            go.name = "With a gantry";
            var body = StationModelField.BodyOfItsOwn(go.GetComponent<SElement>());
            Assert.AreEqual(go.GetComponent<GantryStackerView>().gantryRoot, body.Single());
            StringAssert.Contains("drawn over it", Json(SimuLeanCommands.Set(go.name, "custom", "CncMachine")));
        }

        [Test]
        public void EmptiedALookItCameWithIsKeptAndTheWayToNothingIsSaid()
        {
            var machine = Place<UnityMultiServer>("CNC Machine", "Machine");
            var came = StationModelField.Shown(machine);
            StationModelField.Apply(new[] { machine }, null);
            Assert.AreEqual(came, StationModelField.Shown(machine));
            StringAssert.Contains("Nothing", StationModelField.Emptied(new[] { machine }));
            Assert.IsNull(StationModelField.Emptied(new[] { Place<UnityMultiServer>("Multi-Server", "Plain", 5) }));
        }

        [Test]
        public void AModelTheElementBringsIsChosenAsThatLook()
        {
            var machine = Place<UnityMultiServer>("CNC Machine", "Machine");
            var sm = machine.GetComponent<StationModel>();
            StationModelField.Apply(new[] { machine }, sm.options[1].model);
            Assert.IsNull(sm.custom);
            Assert.AreEqual(1, sm.selected);
        }

        [Test]
        public void NothingOrAMarkIsShownInsteadOfTheModelAndUndoneInOneStep()
        {
            var plain = Place<UnityMultiServer>("Multi-Server", "Plain");
            StationModelField.Show(new[] { plain }, StationModel.Look.None);
            Assert.IsEmpty(Seen(plain));
            Assert.AreEqual("nothing is drawn", StationModelField.Note(new[] { plain.GetComponent<StationModel>() }));
            Undo.PerformUndo();
            Assert.IsNull(plain.GetComponent<StationModel>());
            Assert.IsNotEmpty(Seen(plain));

            StationModelField.Apply(new[] { plain }, Cnc);
            StationModelField.Show(new[] { plain }, StationModel.Look.Virtual);
            var sm = plain.GetComponent<StationModel>();
            Assert.IsNotNull(sm.Marker);
            Assert.IsNull(sm.Instance);
            StationModelField.Show(new[] { plain }, StationModel.Look.Model);
            Assert.AreEqual(Cnc, StationModelField.Shown(plain), "the model comes back");
        }

        [Test]
        public void APartHiddenIsSeenAtOnceInAllAndUndoneInOneStep()
        {
            var two = new[] { Place<UnityMultiServer>("Multi-Server", "One"), Place<UnityMultiServer>("Multi-Server", "Two", 5) };
            StationModelField.Apply(two, Cnc);
            var parts = StationModelField.PartsToHide(two[0].GetComponent<StationModel>());
            CollectionAssert.Contains(parts, "Door_L");
            Assert.IsFalse(parts.Any(p => p.StartsWith("Place_")), "a place draws nothing");
            bool Hidden(SElement e) => ModelParts.Find(e.GetComponent<StationModel>().Instance, new[] { "Door_L" }).All(t => !t.gameObject.activeSelf);
            StationModelField.HidePart(two, "Door_L", true);
            Assert.IsTrue(two.All(Hidden));
            Undo.PerformUndo();
            Assert.IsFalse(two.Any(Hidden));
            Undo.PerformRedo();
            StationModelField.HidePart(two, "Door_L", false);
            Assert.IsFalse(two.Any(Hidden));
        }

        // ── the component, out of the inspector and never out of reach ───────

        private static bool OutOfInspector(Component c) => (c.hideFlags & HideFlags.HideInInspector) != 0;

        private static void Inspect(params SElement[] elements) => Object.DestroyImmediate(UnityEditor.Editor.CreateEditor(elements.ToArray<Object>()));

        [Test]
        public void EverySettingOfTheComponentHasARow()
        {
            var fields = new List<string>();
            var it = new SerializedObject(Test.Root.AddComponent<StationModel>()).GetIterator();
            for (bool enter = true; it.NextVisible(enter); enter = false) if (it.name != "m_Script") fields.Add(it.name);
            CollectionAssert.AreEquivalent(fields, StationModelField.Rows);
        }

        [Test]
        public void TheComponentIsOutOfTheInspectorOnlyWhereTheVisualSectionShowsIt()
        {
            var machine = Place<UnityMultiServer>("Multi-Server", "Machine");
            var sink = Place<UnitySink>("Sink", "Out", 5);
            var delay = Place<UnityDelay>("Delay", "Transfer", 10);
            foreach (var e in new SElement[] { machine, sink }) e.gameObject.AddComponent<StationModel>().custom = Cnc;
            foreach (var e in new SElement[] { machine, sink, delay })
            {
                Inspect(e);
                Assert.IsTrue(OutOfInspector(e.GetComponent<StationModel>()), e.name);
            }
            delay.itemView = DelayItemView.Conveyor;
            Inspect(delay);
            Assert.IsFalse(OutOfInspector(delay.GetComponent<StationModel>()), "its section has no field: the component is back");
        }

        [Test]
        public void EveryElementIsInspectedWithTheVisualSection()
        {
            foreach (var type in TypeCache.GetTypesDerivedFrom<SElement>().Where(t => !t.IsAbstract))
            {
                var go = new GameObject(type.Name);
                go.transform.SetParent(Test.Root.transform);
                var editor = UnityEditor.Editor.CreateEditor(go.AddComponent(type));
                Assert.IsInstanceOf<SElementInspector>(editor, type.Name);
                Object.DestroyImmediate(editor);
            }
        }

        [Test]
        public void TheComponentIsSeenAgainWhenItsElementIsRemoved()
        {
            var machine = Place<UnityMultiServer>("Multi-Server", "Machine");
            StationModelField.Apply(new[] { machine }, Cnc);
            var sm = machine.GetComponent<StationModel>();
            var editor = UnityEditor.Editor.CreateEditor(machine);
            Assert.IsTrue(OutOfInspector(sm));
            Object.DestroyImmediate(machine.GetComponent<SElementConnectionGizmo>());
            Object.DestroyImmediate(machine);
            Object.DestroyImmediate(editor);
            Assert.IsFalse(OutOfInspector(sm), "removed while it was inspected");
            sm.hideFlags |= HideFlags.HideInInspector;
            Assert.IsTrue(StationModelField.PutBack(sm), "or selected later");
            Assert.IsFalse(OutOfInspector(sm));
        }

        // ── the same rules for simulean_set ──────────────────────────────────

        private static string Json(object answer) => JToken.FromObject(answer).ToString();

        [Test]
        public void SetRefusesAnElementAsAModelWithTheSameWordsAndChangesNothing()
        {
            var machine = Place<UnityMultiServer>("Multi-Server", "Machine");
            var element = PrefabUtility.GetCorrespondingObjectFromOriginalSource(machine.gameObject);
            var refused = Assert.Catch(() => SimuLeanCommands.Set("Machine", "custom", AssetDatabase.GetAssetPath(element)));
            StringAssert.Contains(StationModelField.Refusal(element), refused.Message);
            Assert.IsNull(machine.GetComponent<StationModel>());
        }

        [Test]
        public void SetGivesAPadAModelAtItsSizeWithoutAWarning()
        {
            foreach (string type in Pads)
            {
                var e = Place<SElement>(type, "The " + type);
                var answer = JToken.FromObject(SimuLeanCommands.Set("The " + type, "custom", "CncMachine"));
                Assert.IsEmpty(answer["warnings"], type + ": " + answer);
                Assert.Greater(BoundsOf(e.GetComponent<StationModel>().Instance).size.y, 2f, type);
                Assert.AreEqual(type == "Queue", e.GetComponent<Renderer>().enabled, type);
            }
        }

        [Test]
        public void TheComponentSavedOutOfTheInspectorIsSeenWhenItsElementIsRemovedLater()
        {
            var machine = Place<UnityMultiServer>("Multi-Server", "Machine");
            StationModelField.Apply(new[] { machine }, Cnc);
            Inspect(machine);
            Saved("Hidden", scene =>
            {
                var sm = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<StationModel>(true)).Single();
                Assert.IsTrue(OutOfInspector(sm), "the mark is saved");
                Object.DestroyImmediate(sm.GetComponent<SElementConnectionGizmo>());
                Object.DestroyImmediate(sm.GetComponent<SElement>());
                Assert.IsTrue(StationModelField.PutBack(new[] { sm.gameObject }), "its object is selected");
                Assert.IsFalse(OutOfInspector(sm));
            });
        }

        private static void MakeFolder()
        {
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets", Folder.Substring("Assets/".Length));
        }

        // the model saved in a scene of its own, which is opened again beside this one
        private void Saved(string name, Action<UnityEngine.SceneManagement.Scene> then)
        {
            MakeFolder();
            string path = $"{Folder}/{name}.unity";
            Assert.IsTrue(EditorSceneManager.SaveScene(Test.Scene, path, saveAsCopy: true));
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
            try { then(scene); }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }
    }
}
