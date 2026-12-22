using System;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// Decoration through the agent commands: a marker is an empty named point; placed library models and markers can be
    /// moved, renamed and removed; several objects of one name are told apart as Name#n; SimuLean elements are still
    /// protected from being taken for decoration.
    /// </summary>
    public class AgentDecorationTests : SceneTestFixture
    {
        private const string Root = "DecorModel";
        protected override string RootName => Root;

        [Test]
        public void AMarkerIsAnEmptyNamedPointThatCanBeMovedAndRemoved()
        {
            SimuLeanCommands.PlaceModel(asset: "Marker", name: "Path 1", x: 3, z: 4);
            var m = GameObject.Find("Path 1");
            Assert.IsNotNull(m);
            Assert.IsNotNull(m.GetComponent<SceneMarker>());
            Assert.AreEqual(0, m.GetComponentsInChildren<Renderer>().Length, "nothing drawn");
            SimuLeanEditCommands.MoveOf("Path 1", 10, 2);
            Assert.AreEqual(new Vector3(10, 0, 2), m.transform.position);
            SimuLeanEditCommands.RemoveOf("Path 1");
            Assert.IsNull(GameObject.Find("Path 1"));
        }

        [Test]
        public void PlacedModelsOfOneNameAreToldApartAndRenamed()
        {
            SimuLeanCommands.PlaceModel(asset: "SafetyFence/Fence_Panel", name: "Fence", x: 0, z: 0);
            SimuLeanCommands.PlaceModel(asset: "SafetyFence/Fence_Panel", name: "Fence", x: 5, z: 0);
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.FindObject("Fence"), "two of that name");
            var second = SimuLeanCommands.FindObject("Fence#2");
            SimuLeanEditCommands.RenameOf("Fence#2", "Fence East");
            Assert.AreEqual("Fence East", second.name);
            Assert.AreEqual("Fence", SimuLeanCommands.FindObject("Fence").name, "one left of the old name");
        }

        [Test]
        public void AnElementTurnsInPlaceOrAsItMoves()
        {
            SimuLeanCommands.AddElement("UnityQueue", "Buffer", 4, 0, 6, Root);
            var b = GameObject.Find("Buffer");
            SimuLeanEditCommands.Move(@object: "Buffer", rotY: "90");
            Assert.AreEqual(90f, b.transform.eulerAngles.y, 0.01f);
            Assert.AreEqual(new Vector3(4, 0, 6), b.transform.position, "turned in place");
            SimuLeanEditCommands.Move(@object: "Buffer", x: "10", z: "2", rotY: "180");
            Assert.AreEqual(180f, b.transform.eulerAngles.y, 0.01f);
            Assert.AreEqual(10f, b.transform.position.x, 1e-4f);
        }

        [Test]
        public void ApplyTurnsAsItMovesAndRefusesAnUnknownKey()
        {
            SimuLeanCommands.AddElement("UnityQueue", "Buffer", 0, 0, 0, Root);
            SimuLeanCommands.Apply(@"[{""op"": ""move"", ""object"": ""Buffer"", ""x"": 3, ""z"": 1, ""rotY"": 180}]");
            var b = GameObject.Find("Buffer");
            Assert.AreEqual(180f, b.transform.eulerAngles.y, 0.01f);
            Assert.AreEqual(3f, b.transform.position.x, 1e-4f);
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.Apply(@"[{""op"": ""move"", ""object"": ""Buffer"", ""x"": 3, ""z"": 1, ""yaw"": 90}]"),
                                             "an unknown key is refused, never ignored");
        }

        [RequiresPack(SimuLeanPacks.Automotive)]
        [Test]
        public void ACarrierIsSetByItsLibraryName()
        {
            SimuLeanCommands.AddElement("UnityQueue", "Buffer", 0, 0, 0, Root);
            SimuLeanCommands.Set(@object: "Buffer", key: "itemCarrier", value: "SkidConveyor/Skid");
            var c = GameObject.Find("Buffer").GetComponent<ItemCarrier>();
            Assert.IsNotNull(c, "the carrier component is added");
            Assert.IsNotNull(c.itemCarrier);
            Assert.AreEqual("Skid", c.itemCarrier.name);
        }

        [Test]
        public void ARowRunsAlongTheModelsOwnZ()
        {
            SimuLeanCommands.PlaceModel(asset: "SafetyFence/Fence_Panel", name: "Run", x: 0, z: 0, count: 3, step: "2", along: "z");
            Assert.AreEqual(4f, GameObject.Find("Run 3").transform.position.z, 1e-3f);
            Assert.AreEqual(0f, GameObject.Find("Run 3").transform.position.x, 1e-3f);
        }

        [Test]
        public void AHangingLampDoesNotFloat()
        {
            SimuLeanCommands.PlaceModel(asset: "LinesideSupply/HighBayLight", name: "Lamp", x: 0, y: 9f, z: 0);
            var floating = LayoutCheck.Floating(LayoutCheck.Of(GameObject.Find(Root))).Where(p => p.Names(new[] { "Lamp" })).ToList();
            Assert.IsEmpty(floating, "its pivot is its suspension point: it hangs");
        }

        [Test]
        public void ATakeStartsAtAModelTimeOrADate()
        {
            Assert.IsTrue(SimRecorder.StartTimeOf("14400", SimCalendar.Default, out double t, out _));
            Assert.AreEqual(14400, t);
            Assert.IsFalse(SimRecorder.StartTimeOf("2026-03-10 08:00", SimCalendar.Default, out _, out string why), "no start date");
            StringAssert.Contains("start date", why);
            Assert.IsTrue(SimRecorder.StartTimeOf("2026-03-10 08:00", new SimCalendar(new DateTime(2026, 3, 10, 6, 0, 0)), out t, out _));
            Assert.AreEqual(7200, t, 1e-6);
            Assert.IsFalse(SimRecorder.StartTimeOf("soon", null, out _, out _));
        }

        [Test]
        public void AnInstanceOfAProjectPrefabIsRemovedButNeverItsAssetNorAPartOfIt()
        {
            const string folder = "Assets/__SimuLeanPlacedPrefabTest__";
            const string path = folder + "/Placeholder.prefab";
            AssetDatabase.DeleteAsset(folder);
            AssetDatabase.CreateFolder("Assets", "__SimuLeanPlacedPrefabTest__");
            try
            {
                var source = GameObject.CreatePrimitive(PrimitiveType.Cube);
                new GameObject("Socket").transform.SetParent(source.transform, false);
                var asset = PrefabUtility.SaveAsPrefabAsset(source, path);
                UnityEngine.Object.DestroyImmediate(source);
                var placed = (GameObject)PrefabUtility.InstantiatePrefab(asset, SceneManager.GetActiveScene());
                placed.name = "Spare Pod";
                // created as the user would (undoable): the fixture reverts the test's undo, which would bring a removal back
                Undo.RegisterCreatedObjectUndo(placed, "Place Spare Pod");
                Assert.IsTrue(SimuLeanCommands.IsPlacedPrefab(placed));
                Assert.IsFalse(SimuLeanCommands.IsDecoration(placed), "not a library model: the layout keeps treating it as a shape");

                var part = Assert.Throws<ArgumentException>(() => SimuLeanEditCommands.RemoveOf("Spare Pod/Socket"));
                StringAssert.Contains("part of the prefab instance", part.Message);
                Assert.IsNotNull(placed.transform.Find("Socket"), "nothing removed");

                SimuLeanEditCommands.MoveOf("Spare Pod", 4, 2);
                Assert.AreEqual(4f, placed.transform.position.x, 1e-4f, "moved like decoration");
                SimuLeanEditCommands.RemoveOf("Spare Pod");
                Assert.IsNull(GameObject.Find("Spare Pod"));
                Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<GameObject>(path), "the prefab asset is left as it was");
            }
            finally { AssetDatabase.DeleteAsset(folder); }
        }

        [Test]
        public void AModelIsReadAsTextWithItsSizePivotLodsMaterialsAndSockets()
        {
            var lib = ModelCheck.Of("SafetyFence/Fence_Panel", "");
            StringAssert.Contains("(length along its X × width along its Z × height)", (string)lib["size"]);
            StringAssert.StartsWith("Assets/", (string)lib["source"]);
            Assert.IsNotEmpty((System.Collections.IList)lib["lods"]);

            var crate = GameObject.CreatePrimitive(PrimitiveType.Cube);
            crate.name = "Crate";
            crate.transform.SetParent(Test.Root.transform, false);
            crate.transform.position = new Vector3(5f, 0.25f, 3f);
            crate.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            crate.transform.localScale = new Vector3(2f, 0.5f, 1f);
            var socket = new GameObject("TopSocket");
            socket.transform.SetParent(crate.transform, false);
            socket.transform.localPosition = new Vector3(0f, 0.5f, 0f);

            var placed = ModelCheck.Of("", "Crate");
            StringAssert.StartsWith("2 × 1 × 0.5 m", (string)placed["size"], "measured in its own frame: its turn taken out");
            StringAssert.Contains("bottom at y -0.25", (string)placed["pivot"]);
            StringAssert.Contains("rotY 90", (string)placed["at"]);
            CollectionAssert.Contains((System.Collections.IList)placed["sockets"], "TopSocket: 0, 0.25, 0");
            StringAssert.StartsWith("no LODGroup: 1 renderer, 12 triangles", (string)((System.Collections.IList)placed["lods"])[0]);
            Assert.AreEqual(1, ((System.Collections.IList)placed["materials"]).Count);

            Assert.Throws<ArgumentException>(() => ModelCheck.Of("SafetyFence/Fence_Panel", "Crate"), "one model at a time");
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.PlaceModel(action: "check", @object: "Crate", x: 1), "a check places nothing");
            Assert.AreEqual(1, Test.Root.transform.childCount, "nothing placed");
        }

        [Test]
        public void APlaceholderBoxStandsInForAModelAndIsReplacedByName()
        {
            SimuLeanCommands.PlaceModel(asset: "Box", name: "Pod", box: "1.2,1.0,2.2", colour: "yellow", x: 3, z: 4, rotY: 90);
            SimuLeanCommands.PlaceModel(asset: "Box", name: "Pod", box: "1.2,1.0,2.2", x: 8, z: 4);
            var first = SimuLeanCommands.FindObject("Pod#1");
            var holder = first.GetComponent<PlaceholderBox>();
            Assert.IsNotNull(holder);
            Assert.AreEqual(new Vector3(1.2f, 2.2f, 1.0f), holder.size, "L along X, H along Y, W along Z");
            Assert.IsTrue(SimuLeanCommands.IsDecoration(first), "decoration: never part of the model");
            Assert.IsFalse(SimuLeanCommands.IsSimuLean(holder), "its name never blocks a model object's");
            StringAssert.StartsWith("1.2 × 1 × 2.2 m", (string)ModelCheck.Of("", "Pod#1")["size"], "its pivot at its bottom centre, measured unturned");
            StringAssert.Contains("bottom at y 0,", (string)ModelCheck.Of("", "Pod#1")["pivot"]);
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.PlaceModel(asset: "Box", name: "Bad", box: "1,2"), "three sizes");
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.PlaceModel(asset: "Box", box: "1,1,1"), "a name to replace it by");

            SimuLeanCommands.AddElement("UnityQueue", "Buffer", 0, 0, -6, Root);
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.PlaceModel(asset: "SafetyFence/Fence_Panel", instead: "Buffer"),
                                             "an element is never replaced");
            SimuLeanCommands.PlaceModel(asset: "SafetyFence/Fence_Panel", instead: "Pod");
            var pods = UnityCompat.FindAll<Transform>(true)
                .Where(t => t.name == "Pod" && t.gameObject.scene == SceneManager.GetActiveScene()).ToList();
            Assert.AreEqual(2, pods.Count, "each box replaced, under its name");
            Assert.IsTrue(pods.All(p => p.GetComponent<PlaceholderBox>() == null && PrefabUtility.IsAnyPrefabInstanceRoot(p.gameObject)));
            var at3 = pods.Single(p => Mathf.Abs(p.position.x - 3f) < 1e-3f);
            Assert.AreEqual(4f, at3.position.z, 1e-3f, "at the box's place");
            var fence = LibraryModels.Load("SafetyFence/Fence_Panel");
            Assert.Less(Quaternion.Angle(at3.rotation, Quaternion.Euler(0f, 90f, 0f) * fence.transform.localRotation), 0.1f, "turned as the box was");
            Assert.AreEqual("Decor", at3.parent.name, "under the box's parent");
        }

        [Test]
        public void AFencePanelsBoxIsLongerThanItsOneMetrePitch()
        {
            // the pitch documented in the kit (Tools/Blender/README.md): 1.00 m post to post; the box adds the post's foot
            // plate behind the origin and the clamps round the next post, so a row is stepped at 1 m, not at the box size
            var panel = LibraryModels.Load("SafetyFence/Fence_Panel");
            var box = ModelCheck.BoundsIn(panel.GetComponentsInChildren<Renderer>(true), Matrix4x4.identity).Value;
            float run = Mathf.Max(box.size.x, box.size.z);
            Assert.That(run, Is.InRange(1.0f, 1.06f), "the box along the run: " + box);
        }

        [Test]
        public void InstancesOfAMissingPrefabAreWarnedAndRemovedByTheirPlainName()
        {
            const string folder = "Assets/__SimuLeanMissingPrefabTest__";
            const string path = folder + "/Charger.prefab";
            AssetDatabase.DeleteAsset(folder);
            AssetDatabase.CreateFolder("Assets", "__SimuLeanMissingPrefabTest__");
            try
            {
                var source = GameObject.CreatePrimitive(PrimitiveType.Cube);
                var asset = PrefabUtility.SaveAsPrefabAsset(source, path);
                UnityEngine.Object.DestroyImmediate(source);
                string guid = AssetDatabase.AssetPathToGUID(path);
                GameObject Place(string name)
                {
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, SceneManager.GetActiveScene());
                    go.name = name;
                    Undo.RegisterCreatedObjectUndo(go, "Place " + name);
                    return go;
                }
                Place("Charger A1");
                Place("Charger A1");
                var a2 = Place("Charger A2");
                var keep = GameObject.CreatePrimitive(PrimitiveType.Cube);   // a live object of the same name
                keep.name = "Charger A1";
                keep.transform.SetParent(Test.Root.transform, false);
                AssetDatabase.DeleteAsset(path);
                a2.name = $"Charger A2 (Missing Prefab with guid: {guid})";   // as Unity names one when the scene is loaded

                var scene = SceneManager.GetActiveScene();
                Assert.AreEqual(3, SceneIntegrity.MissingPrefabs(scene).Count, "the three instances lost their prefab");
                var warning = SceneIntegrity.Warnings(scene).Single();
                StringAssert.Contains("'Charger A1'", warning);
                StringAssert.Contains($"'Charger A2' (guid {guid})", warning);
                SimuLeanCommands.AddElement("UnityQueue", "Buffer", 0, 0, 0, Root);
                var validated = (Newtonsoft.Json.Linq.JObject)SimuLeanCommands.Validate(root: Root);
                Assert.IsTrue(validated["warnings"].Any(w => ((string)w).Contains("no longer exists")), "simulean_validate sees it: " + validated);

                Assert.AreSame(a2, SimuLeanCommands.FindObject("Charger A2"), "found by its plain name");
                StringAssert.Contains("missing=true", Assert.Throws<ArgumentException>(() => SimuLeanEditCommands.RemoveOf("Charger A1")).Message);
                var some = (Newtonsoft.Json.Linq.JObject)SimuLeanEditCommands.Remove(@object: "Charger A1", missing: true);
                Assert.AreEqual(2, (int)some["count"], some.ToString());
                Assert.IsTrue(keep != null, "the live object of that name stays");
                var rest = (Newtonsoft.Json.Linq.JObject)SimuLeanEditCommands.Remove(missing: true);
                Assert.AreEqual(1, (int)rest["count"]);
                StringAssert.Contains(guid, rest["removed"][0].ToString());
                Assert.IsEmpty(SceneIntegrity.MissingPrefabs(scene));
                Assert.Throws<ArgumentException>(() => SimuLeanEditCommands.Remove(missing: true), "none left: said, nothing removed");
            }
            finally { AssetDatabase.DeleteAsset(folder); }
        }

        [Test]
        public void SeveralObjectsAreRemovedInOneCall()
        {
            SimuLeanCommands.PlaceModel(asset: "Marker", name: "Spare 1");
            SimuLeanCommands.PlaceModel(asset: "Marker", name: "Spare 2");
            var answer = (Newtonsoft.Json.Linq.JObject)SimuLeanEditCommands.Remove(objects: "Spare 1;Spare 2");
            Assert.AreEqual(2, (int)answer["count"], answer.ToString());
            Assert.IsNull(GameObject.Find("Spare 1"));
            Assert.IsNull(GameObject.Find("Spare 2"));
        }

        [Test]
        public void AnElementIsNotDecoration()
        {
            SimuLeanCommands.AddElement("UnityQueue", "Buffer", 0, 0, 0, Root);
            Assert.IsFalse(SimuLeanCommands.IsDecoration(GameObject.Find("Buffer")));
        }
    }
}
