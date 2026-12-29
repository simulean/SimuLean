using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// What a run measures and the scene keeps: a walk grid and a travel matrix know when what they were made from has
    /// changed, a bake gives the same rows whatever the order of the scene, and an edit list that is only checked or is undone
    /// leaves the scene as it was — its hierarchy and its lanes' beds too.
    /// </summary>
    public class OldGeometryTests : SceneTestFixture
    {
        private const string Root = "OldGeometry";
        protected override string RootName => Root;

        private UnityWalkGrid Grid(float size = 14f)
        {
            var go = new GameObject("Floor Grid");
            go.transform.SetParent(GameObject.Find(Root).transform, false);
            var g = go.AddComponent<UnityWalkGrid>();
            g.size = new Vector2(size, size);
            g.cellSize = 0.5f;
            return g;
        }

        private GameObject Box(string name, float x, float z, bool collider = true)
        {
            var b = GameObject.CreatePrimitive(PrimitiveType.Cube);
            b.name = name;
            b.transform.SetParent(GameObject.Find(Root).transform, false);
            b.transform.localPosition = new Vector3(x, 0.5f, z);
            if (!collider) Object.DestroyImmediate(b.GetComponent<Collider>());
            return b;
        }

        [TestCase(true)]
        [TestCase(false)]
        public void AGridKnowsWhenAnObstacleMoved(bool collider)
        {
            var box = Box("Obstacle", 2f, 2f, collider);
            var g = Grid();
            Assert.IsFalse(g.OlderThanScene(), "never baked: nothing is old");
            g.Bake();
            Assert.IsFalse(g.OlderThanScene());
            var rows = new List<string>(g.rows);
            box.transform.localPosition += new Vector3(1.5f, 0f, 0f);
            Assert.IsTrue(g.OlderThanScene(), "an obstacle moved");
            Assert.IsFalse(g.NeedsBake, "a run does not bake again by itself");
            box.transform.localPosition -= new Vector3(1.5f, 0f, 0f);
            Assert.IsFalse(g.OlderThanScene(), "back where it stood");
            box.transform.localPosition = new Vector3(2f, 9f, 2f);
            Assert.IsTrue(g.OlderThanScene(), "lifted over the heads");
            g.Bake();
            Assert.IsFalse(g.OlderThanScene());
            CollectionAssert.AreNotEqual(rows, g.rows);
        }

        [Test]
        public void ABakeDoesNotDependOnTheOrderOfTheScene()
        {
            // work places inside one thick body: the lane of one passes by the others
            var body = Box("Body", 0f, 0f);
            body.transform.localScale = new Vector3(7f, 1f, 5f);
            var root = GameObject.Find(Root).transform;
            var nodes = new List<Transform>();
            for (int i = 0; i < 12; i++)
            {
                var n = new GameObject("N" + i);
                n.transform.SetParent(root, false);
                n.transform.localPosition = new Vector3(-2.7f + 0.47f * i, 0f, (i * 7 % 5 - 2) * 0.8f);
                n.AddComponent<UnityTransportNode>();
                nodes.Add(n.transform);
            }
            var g = Grid();
            g.Bake();
            var rows = new List<string>(g.rows);
            string from = g.bakedFrom;
            foreach (var n in nodes) n.SetAsFirstSibling();
            var again = new List<GameObject>();
            foreach (var n in nodes.AsEnumerable().Reverse().ToList())
            {
                var copy = Object.Instantiate(n.gameObject, root);
                copy.name = n.name;
                again.Add(copy);
                Object.DestroyImmediate(n.gameObject);
            }
            Assert.IsFalse(g.OlderThanScene(), "the same places, other objects");
            g.Bake();
            CollectionAssert.AreEqual(rows, g.rows);
            Assert.AreEqual(from, g.bakedFrom);
        }

        [Test]
        public void AFilledMatrixKnowsWhenItsNodesMoved_AndFillsAgain()
        {
            var root = GameObject.Find(Root).transform;
            UnityTransportNode Node(string n, float x)
            {
                var go = new GameObject(n);
                go.transform.SetParent(root, false);
                go.transform.localPosition = new Vector3(x, 0f, 0f);
                return go.AddComponent<UnityTransportNode>();
            }
            var a = Node("A", 0f); var b = Node("B", 4f);
            var m = new GameObject("Distances").AddComponent<UnityTravelMatrix>();
            m.transform.SetParent(root, false);
            m.nodes = new List<UnityTransportNode> { a, b };
            m.entries.Add(new UnityTravelMatrix.Entry { from = a, to = b, distance = 9f });
            b.transform.localPosition = new Vector3(5f, 0f, 0f);
            Assert.IsFalse(m.OlderThanScene(), "typed: nothing says it is old");
            Assert.IsFalse(m.Refill(), "typed distances are the user's");
            Assert.AreEqual(9f, m.entries[0].distance);
            m.FillStraightLine();
            Assert.IsFalse(m.OlderThanScene());
            b.transform.localPosition = new Vector3(7f, 0f, 0f);
            Assert.IsTrue(m.OlderThanScene());
            Assert.IsTrue(m.Refill());
            Assert.IsFalse(m.OlderThanScene());
            Assert.AreEqual(7f, m.entries[0].distance, 1e-4f);
            m.entries[0].distance = 11f;
            b.transform.localPosition = new Vector3(8f, 0f, 0f);
            Assert.IsFalse(m.Refill(), "a distance corrected by hand is the user's");
            Assert.AreEqual(11f, m.entries[0].distance);
        }

        [Test]
        public void AMatrixFromAGrid_AndAGridOnlyItemsWalkOn_AreToldWhenAnObstacleMoves()
        {
            var root = GameObject.Find(Root).transform;
            var box = Box("Obstacle", 0f, 0f);
            var g = Grid();
            g.Bake();
            var nodes = new List<UnityTransportNode>();
            foreach (float x in new[] { -3f, 3f })
            {
                var go = new GameObject("N" + x);
                go.transform.SetParent(root, false);
                go.transform.localPosition = new Vector3(x, 0f, 0f);
                nodes.Add(go.AddComponent<UnityTransportNode>());
            }
            g.Bake();
            var m = new GameObject("Distances").AddComponent<UnityTravelMatrix>();
            m.transform.SetParent(root, false);
            m.nodes = nodes;
            m.FillFromWalkGrid(g);
            var door = new GameObject("Door").AddComponent<UnityQueue>();
            door.transform.SetParent(root, false);
            door.transform.localPosition = new Vector3(3f, 0f, 3f);
            g.Bake();
            m.FillFromWalkGrid(g);
            Assert.IsFalse(m.OlderThanScene());
            box.transform.localPosition = new Vector3(0f, 0.5f, 1.5f);
            Assert.IsTrue(m.OlderThanScene(), "its grid is older than the scene");
            var scene = g.gameObject.scene;
            CollectionAssert.IsEmpty(OldGeometry.Of(scene), "nothing of the model uses the grid");
            door.walkBy = new ItemWalkUse { speed = 1f, route = WalkRoute.Grid, grid = g };
            StringAssert.StartsWith("Walk grid", OldGeometry.Of(scene).Single(), "items walk on it");
            door.walkBy = new ItemWalkUse { speed = 1f, route = WalkRoute.Matrix, matrix = m };
            StringAssert.Contains($"bake '{g.name}'", OldGeometry.Of(scene).Single(), "their matrix was filled from it: one line says both");
        }

        [Test]
        public void AnOldGridIsToldByTheCheckTheRunAndItsResults_OnceEach()
        {
            var root = GameObject.Find(Root).transform;
            var box = Box("Obstacle", 0f, 0f);
            var g = Grid();
            T Made<T>(string name, float x) where T : Component
            {
                var go = new GameObject(name);
                go.transform.SetParent(root, false);
                go.transform.localPosition = new Vector3(x, 0f, 4f);
                return go.AddComponent<T>();
            }
            var orders = Made<UnitySource>("Orders", -5f);
            orders.mode = SourceMode.InterArrival;
            orders.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 10f };
            var hall = Made<UnityQueue>("Hall", 0f);
            var gone = Made<UnitySink>("Gone", 5f);
            orders.nextElements = new List<SElement> { hall };
            hall.nextElements = new List<SElement> { gone };
            hall.location = Made<UnityTransportNode>("Hall Point", 0f);
            gone.location = Made<UnityTransportNode>("Gone Point", 5f);
            hall.walkBy = new ItemWalkUse { speed = 1f, route = WalkRoute.Grid, grid = g };
            g.Bake();
            int Said(object answer) => Newtonsoft.Json.Linq.JObject.FromObject(answer)["warnings"].Count(w => ((string)w).Contains("Walk grid 'Floor Grid' was baked before"));
            object Run() => SimuLeanCommands.RunHeadless(horizon: 100, replications: 2, metrics: "out=Gone.input", root: Root);
            Assert.AreEqual(0, Said(SimuLeanCommands.Validate(root: Root)), "as baked: in silence");
            Assert.AreEqual(0, Said(Run()), "as baked: in silence");
            box.transform.localPosition += new Vector3(1.5f, 0f, 0f);
            var rows = new List<string>(g.rows);
            Assert.AreEqual(1, Said(SimuLeanCommands.Validate(root: Root)));
            Assert.AreEqual(1, Said(Run()));
            Assert.IsTrue(ResultsOutput.Last.Runs.All(r => r.Results.Info.Warnings.Count(w => w.Text.Contains("Walk grid 'Floor Grid'")) == 1), "kept with the results of each run");
            CollectionAssert.AreEqual(rows, g.rows, "nothing is baked by a run");
            CollectionAssert.IsEmpty(SceneExtractor.Extract(GameObject.Find(Root)).Config.Warnings, "a model read for its data does not look at them: it takes long in a large plant");
        }

        [Test]
        public void AMatrixOverImportedRoadsKnowsWhenTheRoadsChange()
        {
            var root = GameObject.Find(Root).transform;
            var net = new GameObject("Net").AddComponent<UnityTransportNetwork>();
            net.transform.SetParent(root, false);
            foreach (string n in new[] { "A", "B" })
            {
                var go = new GameObject(n);
                go.transform.SetParent(net.transform, false);
                go.transform.localPosition = new Vector3(n == "A" ? 0f : 4f, 0f, 0f);
                go.AddComponent<UnityTransportNode>();
            }
            net.CollectChildNodes();
            var roads = ScriptableObject.CreateInstance<NetworkAsset>();
            try
            {
                roads.tracks.Add(new NetworkAsset.Track { from = net.nodes[0].NodeId, to = net.nodes[1].NodeId, length = 30, bidirectional = true });
                net.roads = roads;
                var m = new GameObject("Distances").AddComponent<UnityTravelMatrix>();
                m.transform.SetParent(root, false);
                m.nodes = new List<UnityTransportNode>(net.nodes);
                m.FillFromNetwork(net);
                Assert.AreEqual(30f, m.entries.Single().distance, 1e-3f);
                Assert.IsFalse(m.OlderThanScene());
                roads.tracks[0] = new NetworkAsset.Track { from = net.nodes[0].NodeId, to = net.nodes[1].NodeId, length = 45, bidirectional = true };
                Assert.IsTrue(m.OlderThanScene());
                Assert.IsTrue(m.Refill());
                Assert.AreEqual(45f, m.entries.Single().distance, 1e-3f);
            }
            finally { Object.DestroyImmediate(roads); }
        }

        [Test]
        public void ACheckedOrRefusedListLeavesTheLanesBedsAtTheirLength()
        {
            SimuLeanCommands.Apply(@"[{""op"": ""add"", ""type"": ""Conveyor"", ""name"": ""Belt"", ""parent"": """ + Root + @"""}]");
            var belt = GameObject.Find("Belt").GetComponent<UnityLengthLimitedQueue>();
            var bed = belt.GetComponentInChildren<UnityRollerConveyor>();
            Assert.IsNotNull(bed, "the preset draws a bed");
            float length = bed.length, field = belt.laneLengths[0];
            Vector3 at = bed.transform.localPosition;
            void AsItWas(string when)
            {
                Assert.AreEqual(field, belt.laneLengths[0], when);
                Assert.AreEqual(length, bed.length, 1e-5f, when);
                Assert.AreEqual(at, bed.transform.localPosition, when);
            }
            string set = @"{""op"": ""set"", ""object"": ""Belt"", ""key"": ""laneLengths[0]"", ""value"": 12.5}";
            SimuLeanCommands.Apply("[" + set + "]", validateOnly: true);
            AsItWas("only checked");
            Assert.Catch(() => SimuLeanCommands.Apply("[" + set + @", {""op"": ""remove"", ""object"": ""Nothing""}]"));
            AsItWas("refused");
            SimuLeanCommands.Apply("[" + set + "]");
            Assert.AreEqual(12.5f, bed.length, 1e-5f);
            Undo.PerformUndo();
            AsItWas("undone");
        }
    }

    /// <summary>The automatic hierarchy and an undo, in a scene whose elements lie at its root.</summary>
    public class HierarchyAfterUndoTests
    {
        private const string Folder = "Assets/zz_HierarchyAfterUndo";

        [OneTimeTearDown]
        public void Clean()
        {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AssetDatabase.DeleteAsset(Folder);
        }

        [UnityEngine.TestTools.UnityTest]
        public System.Collections.IEnumerator AnObjectAnUndoBringsBackStaysAtTheRoot()
        {
            for (int i = 0; i < SceneManager.sceneCount; i++)
                if (SceneManager.GetSceneAt(i).isDirty && !string.IsNullOrEmpty(SceneManager.GetSceneAt(i).path)) Assert.Ignore("a modified scene is open");
            bool auto = ModelHierarchy.AutoOrganize;
            try
            {
                ModelHierarchy.AutoOrganize = false;
                var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                foreach (string n in new[] { "Src", "Buf", "Out" })
                    new GameObject(n).AddComponent<UnityQueue>();
                yield return null;
                yield return null;
                ModelHierarchy.AutoOrganize = true;
                string Order() => string.Join(",", scene.GetRootGameObjects().Where(g => g.GetComponent<UnityQueue>() != null).Select(g => g.name));
                Assert.AreEqual("Src,Buf,Out", Order());

                SimuLeanCommands.Apply(@"[{""op"": ""remove"", ""object"": ""Buf""}]", validateOnly: true);
                for (int i = 0; i < 3; i++) yield return null;
                Assert.AreEqual("Src,Buf,Out", Order(), "a list only checked");
                Assert.IsNull(GameObject.Find(ModelHierarchy.RootName));

                SimuLeanCommands.Apply(@"[{""op"": ""remove"", ""object"": ""Buf""}]");
                for (int i = 0; i < 3; i++) yield return null;
                Undo.PerformUndo();
                for (int i = 0; i < 3; i++) yield return null;
                Assert.AreEqual("Src,Buf,Out", Order(), "a list undone");

                var created = new GameObject("New");
                created.AddComponent<UnityQueue>();
                Undo.RegisterCreatedObjectUndo(created, "New");
                for (int i = 0; i < 3; i++) yield return null;
                Assert.IsNotNull(created.transform.parent, "what is created goes to its group as before");
            }
            finally { ModelHierarchy.AutoOrganize = auto; }
        }
    }
}
