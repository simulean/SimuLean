using System.Linq;
using NUnit.Framework;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The editor's Connect tool (<see cref="ConnectionModel"/>) offers a flow connection into a Combiner: its inputs are
    /// its incoming connections although it has no input strategy (<c>HasInput</c> false) — the tool refused it, as
    /// <c>simulean_connect</c> did. One rule for both: <see cref="SElement.TakesConnections"/>.
    /// </summary>
    public class ConnectToolTests
    {
        [Test]
        public void FlowIntoACombinerIsOffered()
        {
            var active = SceneManager.GetActiveScene();
            bool temporary = !string.IsNullOrEmpty(active.path);
            var scene = temporary ? EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive) : active;
            if (temporary) SceneManager.SetActiveScene(scene);
            var root = new GameObject("ConnectToolModel");
            SceneManager.MoveGameObjectToScene(root, scene);
            try
            {
                var src = Make<UnitySource>("CTSrc", root);
                var other = Make<UnitySource>("CTOther", root);
                var comb = Make<UnityCombiner>("CTComb", root);
                var sink = Make<UnitySink>("CTSink", root);

                var options = ConnectionModel.OptionsFor(src, comb, false, out string why);
                var flow = options.FirstOrDefault(o => o.Kind == ConnectionKind.Flow);
                Assert.IsNotNull(flow, "a Source → Combiner flow is offered (was refused: " + why + ")");
                flow.Apply();
                CollectionAssert.Contains(src.nextElements, comb, "the source sends to the combiner");
                Assert.IsTrue(ConnectionModel.OptionsFor(other, comb, false, out _).Any(o => o.Kind == ConnectionKind.Flow), "a second input");

                Assert.IsFalse(ConnectionModel.OptionsFor(comb, other, false, out why).Any(o => o.Kind == ConnectionKind.Flow), "a source takes no input");
                StringAssert.Contains("has no input", why);
                Assert.IsFalse(ConnectionModel.OptionsFor(sink, comb, false, out why).Any(o => o.Kind == ConnectionKind.Flow), "a sink has no output");
                Assert.IsTrue(ConnectionModel.OptionsFor(comb, sink, false, out _).Any(o => o.Kind == ConnectionKind.Flow), "out of a combiner, as before");
            }
            finally
            {
                if (temporary)
                {
                    if (active.IsValid()) SceneManager.SetActiveScene(active);
                    EditorSceneManager.CloseScene(scene, true);
                }
                else Object.DestroyImmediate(root);
            }
        }

        /// <summary>The first element connected is the main input, whatever the hierarchy order (a pallet
        /// supply placed after the cartons' conveyor became a carton carrying 12 pallets): the Connect tool and
        /// <c>simulean_connect</c> append to <see cref="UnityCombiner.inputOrder"/>.</summary>
        [Test]
        public void TheFirstConnectionIsTheMainInput()
        {
            var active = SceneManager.GetActiveScene();
            bool temporary = !string.IsNullOrEmpty(active.path);
            var scene = temporary ? EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive) : active;
            if (temporary) SceneManager.SetActiveScene(scene);
            var root = new GameObject("ConnectOrderModel");
            SceneManager.MoveGameObjectToScene(root, scene);
            try
            {
                var parts = Make<UnitySource>("CTOParts", root);       // first in the hierarchy
                var pallets = Make<UnitySource>("CTOPallets", root);
                var bins = Make<UnitySource>("CTOBins", root);
                var comb = Make<UnityCombiner>("CTOComb", root);
                comb.requirements = new[] { 4, 1 };

                ConnectionModel.OptionsFor(pallets, comb, false, out _).First(o => o.Kind == ConnectionKind.Flow).Apply();
                ConnectionModel.OptionsFor(parts, comb, false, out _).First(o => o.Kind == ConnectionKind.Flow).Apply();
                SimuLeanCommands.Connect("CTOBins", "CTOComb");
                CollectionAssert.AreEqual(new SElement[] { pallets, parts, bins }, comb.ResolveInputOrder(),
                    "connection order, not hierarchy order");

                pallets.nextElements.Remove(comb);   // a removed connection frees its place; a new one goes last
                ConnectionModel.OptionsFor(pallets, comb, false, out _).First(o => o.Kind == ConnectionKind.Flow).Apply();
                CollectionAssert.AreEqual(new SElement[] { parts, bins, pallets }, comb.ResolveInputOrder());
            }
            finally
            {
                if (temporary)
                {
                    if (active.IsValid()) SceneManager.SetActiveScene(active);
                    EditorSceneManager.CloseScene(scene, true);
                }
                else Object.DestroyImmediate(root);
            }
        }

        // ── aiming (pure functions of screen rects and a cursor) ─────────────

        private static AimRect Mesh(float x, float y, float w, float h) => new AimRect(new Rect(x, y, w, h), false);
        private static AimRect Marker(float x, float y) => new AimRect(ConnectAiming.MarkerRect(new Vector2(x, y)), true);

        [Test]
        public void AnObjectIsPickedWithinItsScreenBoundsPlusAMargin()
        {
            var rects = new[] { Mesh(100, 100, 50, 20) };
            Assert.AreEqual(0, ConnectAiming.Pick(new Vector2(120, 110), rects), "inside the bounds");
            Assert.AreEqual(0, ConnectAiming.Pick(new Vector2(160, 110), rects), "10 px right of the bounds");
            Assert.AreEqual(-1, ConnectAiming.Pick(new Vector2(165, 110), rects), "15 px away is outside the margin");
            Assert.AreEqual(-1, ConnectAiming.Pick(new Vector2(120, 110), new[] { new AimRect(new Rect(100, 100, 50, 20), false, false) }),
                "behind the camera");
        }

        [Test]
        public void AMarkerWinsOverAMeshThenTheNearestCentre()
        {
            var rects = new[] { Mesh(0, 0, 200, 200), Marker(150, 150), Mesh(120, 120, 100, 100) };
            Assert.AreEqual(1, ConnectAiming.Pick(new Vector2(145, 150), rects), "the marker over both meshes");
            Assert.AreEqual(1, ConnectAiming.Pick(new Vector2(185, 185), new[] { rects[0], rects[2] }),
                "of two meshes under the cursor, the one whose centre is nearest");
            Assert.AreEqual(0, ConnectAiming.Pick(new Vector2(40, 40), rects));
            Assert.AreEqual(-1, ConnectAiming.Pick(new Vector2(145, 150), new[] { Marker(150, 150) }, exclude: 0), "excluded");
        }

        [Test]
        public void TheMagnetSnapsToTheNearestValidTargetOnly()
        {
            var rects = new[] { Mesh(0, 0, 20, 20), Mesh(60, 0, 20, 20), Mesh(200, 0, 20, 20) };
            System.Predicate<int> allValid = i => true, notFirst = i => i != 0;
            var mouse = new Vector2(35, 10);
            Assert.AreEqual(0, ConnectAiming.Magnet(mouse, rects, allValid), "15 px beats 25 px");
            Assert.AreEqual(1, ConnectAiming.Magnet(mouse, rects, notFirst), "an invalid target never attracts");
            Assert.AreEqual(-1, ConnectAiming.Magnet(new Vector2(140, 10), rects, allValid), "nothing within 40 px");
            Assert.AreEqual(2, ConnectAiming.Magnet(new Vector2(170, 10), rects, allValid), "30 px still attracts");
        }

        [Test]
        public void TheDropTargetFollowsTheMagnetButNamesAnInvalidObjectUnderTheCursor()
        {
            var rects = new[] { Mesh(0, 0, 20, 20), Mesh(100, 0, 40, 40), Mesh(150, 0, 20, 20) };
            System.Predicate<int> valid = i => i == 2;
            Assert.AreEqual(1, ConnectAiming.DropTarget(new Vector2(120, 20), rects, valid, 0),
                "right on an invalid object: that one, so the hint says why");
            Assert.AreEqual(2, ConnectAiming.DropTarget(new Vector2(145, 10), rects, valid, 0),
                "in an invalid object's margin with a valid one in reach: the valid one");
            Assert.AreEqual(2, ConnectAiming.DropTarget(new Vector2(200, 10), rects, valid, 0), "empty space near a valid target");
            Assert.AreEqual(-1, ConnectAiming.DropTarget(new Vector2(10, 10), rects, i => true, 0), "never the source itself");
            Assert.AreEqual(-1, ConnectAiming.DropTarget(new Vector2(400, 300), rects, valid, 0), "nothing in reach");
        }

        [Test]
        public void ConnectInOrderFollowsXThenZOnALineAlongX()
        {
            var points = new[] { new Vector3(5, 0, 0), new Vector3(1, 0, 2), new Vector3(1, 3, -1), new Vector3(-2, 0, 0), new Vector3(1, 0, 2) };
            var order = ConnectAiming.OrderAlongFlow(Enumerable.Range(0, points.Length).ToList(), i => points[i]);
            CollectionAssert.AreEqual(new[] { 3, 2, 1, 4, 0 }, order, "x first, ties by z, then the given order (height ignored)");
        }

        [Test]
        public void ConnectInOrderFollowsZOnALineAlongZ()
        {
            // a line laid out along Z with some X jitter: ordered by Z, not by the jitter
            var points = new[] { new Vector3(0.3f, 0, 8), new Vector3(-0.2f, 0, 0), new Vector3(0.1f, 0, 4), new Vector3(-0.4f, 0, 12), new Vector3(0.4f, 0, 4) };
            var order = ConnectAiming.OrderAlongFlow(Enumerable.Range(0, points.Length).ToList(), i => points[i]);
            CollectionAssert.AreEqual(new[] { 1, 2, 4, 0, 3 }, order, "z first, ties by x");
        }

        [Test]
        public void ConnectInOrderChainsTheElementsAndSkipsPairsWithoutAFlow()
        {
            var active = SceneManager.GetActiveScene();
            bool temporary = !string.IsNullOrEmpty(active.path);
            var scene = temporary ? EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive) : active;
            if (temporary) SceneManager.SetActiveScene(scene);
            var root = new GameObject("ConnectInOrderModel");
            SceneManager.MoveGameObjectToScene(root, scene);
            try
            {
                var sink = Make<UnitySink>("CIOSink", root);
                var queue = Make<UnityQueue>("CIOQueue", root);
                var src = Make<UnitySource>("CIOSrc", root);
                var src2 = Make<UnitySource>("CIOSrc2", root);
                src.transform.position = new Vector3(0, 0, 0);
                queue.transform.position = new Vector3(2, 0, 0);
                src2.transform.position = new Vector3(4, 0, 0);
                sink.transform.position = new Vector3(6, 0, 0);

                var result = ConnectInOrder.Connect(new SElement[] { sink, queue, src, src2 });
                Assert.AreEqual(2, result.Connected, result.Summary);
                CollectionAssert.Contains(src.nextElements, queue);
                CollectionAssert.Contains(src2.nextElements, sink);
                Assert.IsTrue(queue.nextElements == null || !queue.nextElements.Contains(src2), "a source takes no input");
                Assert.AreEqual(1, result.Skipped.Count);
                StringAssert.Contains("CIOSrc2", result.Skipped[0]);

                var again = ConnectInOrder.Connect(new SElement[] { src, queue });
                Assert.AreEqual(0, again.Connected, "an existing connection is not doubled");
                Assert.AreEqual(1, again.Skipped.Count);
            }
            finally
            {
                if (temporary)
                {
                    if (active.IsValid()) SceneManager.SetActiveScene(active);
                    EditorSceneManager.CloseScene(scene, true);
                }
                else Object.DestroyImmediate(root);
            }
        }

        private static T Make<T>(string name, GameObject root) where T : Component
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            return go.AddComponent<T>();
        }
    }
}
