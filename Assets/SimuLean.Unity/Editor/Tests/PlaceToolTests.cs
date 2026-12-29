using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The Place tool (<see cref="SimuLeanPlaceTool"/>, <see cref="PlaceToolGeometry"/>): the selection turns about the
    /// vertical through the pivot, positions and headings together, undoable; the turn ring is sized in pixels outside the
    /// projected footprint and hidden when the selection is tiny or edge-on; only its band and knobs turn; a press is a
    /// click until it moves the drag threshold; align and distribute lay the selection out, undoably; the SimuLean toolbar
    /// is a Scene view overlay.
    /// </summary>
    public class PlaceToolTests
    {
        private Scene scene;
        private GameObject a, b;

        [SetUp]
        public void SetUp()
        {
            scene = EditorSceneManager.NewPreviewScene();
            a = new GameObject("A"); b = new GameObject("B");
            SceneManager.MoveGameObjectToScene(a, scene);
            SceneManager.MoveGameObjectToScene(b, scene);
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(a); Object.DestroyImmediate(b);
            EditorSceneManager.ClosePreviewScene(scene);
        }

        [Test]
        public void TurningMovesAndTurnsTheSelectionAboutThePivot()
        {
            a.transform.position = new Vector3(2f, 0f, 0f);
            b.transform.position = new Vector3(-2f, 0f, 0f);
            Undo.IncrementCurrentGroup();
            SimuLeanPlaceTool.Turn(new[] { a.transform, b.transform }, Vector3.zero, 90f, "Turn");
            Assert.Less(Vector3.Distance(new Vector3(0f, 0f, -2f), a.transform.position), 1e-4f, "+x turned 90° clockwise seen from above: −z");
            Assert.Less(Vector3.Distance(new Vector3(0f, 0f, 2f), b.transform.position), 1e-4f);
            Assert.AreEqual(90f, a.transform.eulerAngles.y, 1e-3f);
            Undo.PerformUndo();
            Assert.Less(Vector3.Distance(new Vector3(2f, 0f, 0f), a.transform.position), 1e-4f, "undone");
            Assert.AreEqual(0f, a.transform.eulerAngles.y, 1e-3f);
        }

        // ── geometry ─────────────────────────────────────────────────────────

        // Looking straight down: scale px per metre, +Z up the screen, the origin at (400, 300).
        private static System.Func<Vector3, Vector3> TopDown(float scale)
            => p => new Vector3(400f + p.x * scale, 300f - p.z * scale, 10f);

        private static Vector3[] TwoMetreSquare()
            => PlaceToolGeometry.FootprintCorners(new Bounds(Vector3.zero, new Vector3(2f, 1f, 2f)), 0f);

        [Test]
        public void TheRingKeepsItsPixelGapOutsideTheFootprint()
        {
            // the square's corners are 20√2 px from the centre and bind: the ring needs 20√2 + 28 px, 2.814 m at 20 px/m
            float r = PlaceToolGeometry.RingRadius(Vector3.zero, TwoMetreSquare(), TopDown(20f));
            Assert.AreEqual((20f * Mathf.Sqrt(2f) + 28f) / 20f, r, 0.01f);
            Vector2[] ring = PlaceToolGeometry.ProjectRing(Vector3.zero, r, TopDown(20f));
            Vector2[] hull = PlaceToolGeometry.ConvexHull(PlaceToolGeometry.Project(TwoMetreSquare(), TopDown(20f)));
            foreach (Vector2 p in ring)
            {
                Assert.IsFalse(PlaceToolGeometry.InsidePolygon(p, hull), "never over the object");
                Assert.GreaterOrEqual(PlaceToolGeometry.DistanceToPolygon(p, hull), PlaceToolGeometry.RingMarginPx - 0.5f);
            }
        }

        [Test]
        public void ZoomingOutGrowsTheRingInMetresNotInPixels()
        {
            // at 5 px/m the corners are 5√2 px from the centre: (5√2 + 28) / 5 = 7.01 m, the same 28 px gap
            Assert.AreEqual((5f * Mathf.Sqrt(2f) + 28f) / 5f, PlaceToolGeometry.RingRadius(Vector3.zero, TwoMetreSquare(), TopDown(5f)), 0.01f);
        }

        [Test]
        public void ATinyOrEdgeOnSelectionHasNoRing()
        {
            Assert.Less(PlaceToolGeometry.RingRadius(Vector3.zero, TwoMetreSquare(), TopDown(2f)), 0f, "4 px across: under the minimum");
            System.Func<Vector3, Vector3> edgeOn = p => new Vector3(400f + p.x * 20f, 300f, 10f);
            Assert.Less(PlaceToolGeometry.RingRadius(Vector3.zero, TwoMetreSquare(), edgeOn), 0f, "seen edge-on no ring clears it");
        }

        [Test]
        public void OnlyTheBandAndTheKnobsTurn()
        {
            System.Func<Vector3, Vector3> project = TopDown(20f);
            const float r = 3f;   // 60 px on screen
            Vector2[] ring = PlaceToolGeometry.ProjectRing(Vector3.zero, r, project);
            Vector2[] knobs = PlaceToolGeometry.Project(PlaceToolGeometry.KnobPositions(Vector3.zero, r), project);
            var centre = new Vector2(400f, 300f);
            Assert.AreEqual(PlaceToolGeometry.RingHit.Inside, PlaceToolGeometry.HitRing(centre, ring, knobs));
            Assert.AreEqual(PlaceToolGeometry.RingHit.Inside, PlaceToolGeometry.HitRing(centre + new Vector2(0f, 45f), ring, knobs), "15 px inside the ring moves");
            Assert.AreEqual(PlaceToolGeometry.RingHit.Band, PlaceToolGeometry.HitRing(centre + new Vector2(42f, 42f), ring, knobs), "on the ring, away from the knobs");
            Assert.AreEqual(PlaceToolGeometry.RingHit.Outside, PlaceToolGeometry.HitRing(centre + new Vector2(0f, 75f), ring, knobs), "15 px outside");
            Assert.AreEqual(PlaceToolGeometry.RingHit.Knob, PlaceToolGeometry.HitRing(centre + new Vector2(69f, 0f), ring, knobs), "the east knob reaches past the band");
            Assert.AreEqual(PlaceToolGeometry.RingHit.Outside, PlaceToolGeometry.HitRing(centre, null, null), "no ring: nothing turns");
        }

        [Test]
        public void ASlowDragIsUndoneWholeAndMarksTheScene()
        {
            var scene = UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
            var part = new GameObject("Part").transform;
            var tool = ScriptableObject.CreateInstance<SimuLeanPlaceTool>();
            try
            {
                Undo.IncrementCurrentGroup();
                Assume.That(scene.isDirty, Is.False);
                // the first steps are still on the same point of the grid, then on one axis only
                tool.DragBy(new[] { part }, new[] { Vector3.zero, Vector3.zero, new Vector3(0.5f, 0, 0), new Vector3(1, 0, 0.5f) }, Undo.FlushUndoRecordObjects);
                Assert.AreEqual(new Vector3(1, 0, 0.5f), part.position);
                Assert.IsTrue(scene.isDirty);
                Undo.PerformUndo();
                Assert.AreEqual(Vector3.zero, part.position);
            }
            finally { Object.DestroyImmediate(tool); }
        }

        [Test]
        public void APressIsAClickUntilItMovesFourPixels()
        {
            Assert.IsFalse(PlaceToolGeometry.IsDrag(Vector2.zero, new Vector2(3f, 0f)));
            Assert.IsFalse(PlaceToolGeometry.IsDrag(Vector2.zero, new Vector2(2f, 2f)));
            Assert.IsTrue(PlaceToolGeometry.IsDrag(Vector2.zero, new Vector2(0f, 4f)));
            Assert.IsTrue(PlaceToolGeometry.IsDrag(Vector2.zero, new Vector2(3f, 3f)));
        }

        [Test]
        public void BearingTurnsTheSameWayAsAPositiveYaw()
        {
            Assert.AreEqual(0f, PlaceToolGeometry.Bearing(Vector3.zero, Vector3.forward), 1e-4f);
            Assert.AreEqual(90f, PlaceToolGeometry.Bearing(Vector3.zero, Vector3.right), 1e-4f);
            Vector3 turned = Quaternion.AngleAxis(90f, Vector3.up) * Vector3.forward;
            Assert.AreEqual(90f, PlaceToolGeometry.Bearing(Vector3.zero, turned), 1e-3f);
        }

        [Test]
        public void AlignInRowTakesTheFirstOnesCoordinate()
        {
            var p = new[] { new Vector3(0f, 1f, 2f), new Vector3(5f, 0f, -3f), new Vector3(9f, 2f, 7f) };
            Vector3[] x = PlaceToolGeometry.AlignInRow(p, 0, true);
            Assert.AreEqual(new Vector3(5f, 0f, 2f), x[1], "a row along X: the same Z, X and height kept");
            Assert.AreEqual(new Vector3(9f, 2f, 2f), x[2]);
            Vector3[] z = PlaceToolGeometry.AlignInRow(p, 0, false);
            Assert.AreEqual(new Vector3(0f, 0f, -3f), z[1], "a row along Z: the same X");
        }

        [Test]
        public void DistributeSpacesEvenlyBetweenTheExtremesAlongTheDominantAxis()
        {
            var p = new[] { new Vector3(0f, 0f, 0.2f), new Vector3(1f, 0f, 0f), new Vector3(10f, 0f, -0.1f), new Vector3(3f, 1f, 0.3f) };
            Vector3[] d = PlaceToolGeometry.DistributeEvenly(p);
            Assert.AreEqual(0f, d[0].x, 1e-4f, "the extremes stay");
            Assert.AreEqual(10f, d[2].x, 1e-4f);
            Assert.AreEqual(10f / 3f, d[1].x, 1e-4f, "kept in order along X");
            Assert.AreEqual(20f / 3f, d[3].x, 1e-4f);
            Assert.AreEqual(0.3f, d[3].z, 1e-4f, "the other coordinates kept");
            Assert.AreEqual(1f, d[3].y, 1e-4f);

            var q = new[] { new Vector3(0f, 0f, 0f), new Vector3(0.5f, 0f, 8f), new Vector3(0f, 0f, 1f) };
            Vector3[] e = PlaceToolGeometry.DistributeEvenly(q);
            Assert.AreEqual(4f, e[2].z, 1e-4f, "Z dominates here");
            Assert.AreEqual(0f, e[2].x, 1e-4f);
        }

        [Test]
        public void AlignAndDistributeAreUndoable()
        {
            var c = new GameObject("C");
            SceneManager.MoveGameObjectToScene(c, scene);
            try
            {
                a.transform.position = new Vector3(0f, 0f, 1f);
                b.transform.position = new Vector3(8f, 0f, 3f);
                c.transform.position = new Vector3(2f, 0f, -2f);
                var all = new[] { a.transform, b.transform, c.transform };
                Undo.IncrementCurrentGroup();
                SimuLeanPlaceTool.AlignInRow(all, true);
                Assert.AreEqual(1f, b.transform.position.z, 1e-4f);
                Assert.AreEqual(1f, c.transform.position.z, 1e-4f);
                Undo.IncrementCurrentGroup();
                SimuLeanPlaceTool.DistributeEvenly(all);
                Assert.AreEqual(4f, c.transform.position.x, 1e-4f);
                Undo.PerformUndo();
                Assert.AreEqual(2f, c.transform.position.x, 1e-4f, "distribute undone");
                Undo.PerformUndo();
                Assert.AreEqual(-2f, c.transform.position.z, 1e-4f, "align undone");
            }
            finally { Object.DestroyImmediate(c); }
        }

        [Test]
        public void TheElementComponentNamesTheTypeToSelect()
        {
            var plain = new GameObject("Plain");
            SceneManager.MoveGameObjectToScene(plain, scene);
            try
            {
                Assert.IsNull(SimuLeanPlaceTool.ElementComponent(plain));
                var source = a.AddComponent<UnitySource>();
                Assert.AreSame(source, SimuLeanPlaceTool.ElementComponent(a));
            }
            finally { Object.DestroyImmediate(plain); }
        }

        [Test]
        public void TheSimuLeanBarIsASceneViewOverlay()
        {
            var attr = (UnityEditor.Overlays.OverlayAttribute)System.Attribute.GetCustomAttribute(
                typeof(SimuLeanSceneOverlay), typeof(UnityEditor.Overlays.OverlayAttribute));
            Assert.IsNotNull(attr);
            Assert.AreEqual(typeof(SceneView), attr.editorWindowType);
            Assert.IsTrue(attr.defaultDisplay, "shown by default");
        }
    }
}
