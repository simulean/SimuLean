using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A conveyor's shape (<see cref="ConveyorShape"/>, <see cref="UnityRollerConveyor.segments"/>): the centre line's length
    /// and end, the swept bed for every surface, and a lane on a shaped bed taking its model length (what the extractor
    /// writes) and its drawn path from the bed's centre line; an unshaped bed is still fitted to its lane.
    /// </summary>
    public class ConveyorShapeTests
    {
        private readonly List<GameObject> made = new List<GameObject>();

        [TearDown]
        public void CleanUp()
        {
            foreach (var go in made) if (go != null) Object.DestroyImmediate(go);
            made.Clear();
        }

        private static List<ConveyorSegment> StraightArcIncline() => new List<ConveyorSegment>
        {
            ConveyorSegment.Straight(2f), ConveyorSegment.Arc(1f, 90f, true), ConveyorSegment.Incline(2f, 0.5f),
        };

        private static float StraightArcInclineLength => 2f + Mathf.PI / 2f + Mathf.Sqrt(4.25f);

        [Test]
        public void CentreLineLengthIsTheSumOfTheSegments()
        {
            Assert.AreEqual(StraightArcInclineLength, ConveyorShape.Length(StraightArcIncline()), 1e-4f);
            var poses = ConveyorShape.Sample(StraightArcIncline());
            Assert.AreEqual(StraightArcInclineLength, poses[poses.Count - 1].Distance, 1e-3f);
        }

        [Test]
        public void RightArcTurnsTowardsPlusXAndInclineRises()
        {
            var end = ConveyorShape.End(StraightArcIncline());
            // straight to (0,0,2); a right quarter of radius 1 to (1,0,3) heading +X; the incline to (3,0.5,3)
            Assert.AreEqual(3f, end.Position.x, 1e-3f);
            Assert.AreEqual(0.5f, end.Position.y, 1e-3f);
            Assert.AreEqual(3f, end.Position.z, 1e-3f);
            Assert.AreEqual(1f, Vector3.Dot(end.Heading, Vector3.right), 1e-3f);
            var left = ConveyorShape.End(new List<ConveyorSegment> { ConveyorSegment.Arc(2f, 90f, false) });
            Assert.AreEqual(-2f, left.Position.x, 1e-3f);
            Assert.AreEqual(2f, left.Position.z, 1e-3f);
        }

        [Test]
        public void OneStraightIsNotShaped()
        {
            Assert.IsFalse(ConveyorShape.IsShaped(null));
            Assert.IsFalse(ConveyorShape.IsShaped(new List<ConveyorSegment> { ConveyorSegment.Straight(3f) }));
            Assert.IsTrue(ConveyorShape.IsShaped(new List<ConveyorSegment> { ConveyorSegment.Arc(1f, 45f, true) }));
            Assert.IsTrue(ConveyorShape.IsShaped(new List<ConveyorSegment> { ConveyorSegment.Straight(1f), ConveyorSegment.Straight(1f) }));
        }

        [Test]
        public void SweptBedHasFrameAndSurfaceForEverySurface([Values] ConveyorSurface surface)
        {
            var spec = new RollerConveyorSpec { width = 0.6f, bedHeight = 0.8f };
            var mesh = ConveyorSweepMesh.Build(spec, StraightArcIncline(), surface);
            try
            {
                Assert.AreEqual(2, mesh.subMeshCount, "frame and conveying surface");
                Assert.Greater(mesh.GetIndexCount(0), 0u);
                Assert.Greater(mesh.GetIndexCount(1), 0u);
                // the conveying surface itself follows the shape: it reaches the incline's end, raised by its rise, and
                // starts at the bed top (pitched about it, not about the floor)
                var verts = mesh.vertices;
                var tris = mesh.GetTriangles(1);
                var surfaceBounds = new Bounds(verts[tris[0]], Vector3.zero);
                foreach (int i in tris) surfaceBounds.Encapsulate(verts[i]);
                Assert.Greater(surfaceBounds.max.x, 2.9f, "the surface reaches the incline's end");
                Assert.Greater(surfaceBounds.max.y, 0.8f + 0.45f, "raised by the rise at the end");
                Assert.Less(surfaceBounds.max.y, 0.8f + 0.5f + 0.1f, "no higher than the end's bed top");
            }
            finally { Object.DestroyImmediate(mesh); }
        }

        [Test]
        public void ARaisedBedStandsOnAPairOfLegsWithTheFloorFreeBetweenThem()
        {
            var spec = new RollerConveyorSpec { width = 0.6f, bedHeight = 0.8f };
            // the incline's legs and those of the level bed after it, all along +Z
            var mesh = ConveyorSweepMesh.Build(spec, new List<ConveyorSegment> { ConveyorSegment.Incline(2f, 0.5f), ConveyorSegment.Straight(3f) }, ConveyorSurface.Belt);
            try
            {
                int onFloor = 0;
                foreach (var v in mesh.vertices)
                {
                    if (v.y > 1e-3f) continue;
                    onFloor++;
                    Assert.That(Mathf.Abs(v.x), Is.EqualTo(0.3f).Within(1e-3f).Or.EqualTo(0.3f - spec.legSize).Within(1e-3f), "a leg's edge, at one side of the bed");
                }
                Assert.Greater(onFloor, 0, "it stands on the floor");
            }
            finally { Object.DestroyImmediate(mesh); }
        }

        private UnityLengthLimitedQueue LaneWithBed(List<ConveyorSegment> segments, out UnityRollerConveyor bed)
        {
            var go = new GameObject("Lane");
            made.Add(go);
            go.transform.SetPositionAndRotation(new Vector3(5f, 0f, -2f), Quaternion.Euler(0f, 40f, 0f));
            var lane = go.AddComponent<UnityLengthLimitedQueue>();
            lane.laneLengths = new List<float> { 10f };
            var child = new GameObject("Rollers");
            child.transform.SetParent(go.transform, false);
            child.transform.localPosition = new Vector3(-6f, 0f, 0f);
            child.transform.localRotation = ItemVisuals.AlongFlow;
            bed = child.AddComponent<UnityRollerConveyor>();
            bed.segments = segments;
            bed.Rebuild();
            return lane;
        }

        [Test]
        public void LaneOnShapedBedTakesItsLengthAndExtractorWritesIt()
        {
            var lane = LaneWithBed(StraightArcIncline(), out var bed);
            Assert.AreSame(bed, lane.ShapedBed(0));
            Assert.AreEqual(StraightArcInclineLength, lane.GetLaneLengths()[0], 1e-3);
            lane.FitLaneViews();
            Assert.AreEqual(StraightArcInclineLength, lane.laneLengths[0], 1e-3f, "the field follows the shape");
            var config = SceneExtractor.ExtractElement(lane);
            Assert.AreEqual(StraightArcInclineLength, config.Get<double[]>("laneLengths")[0], 1e-3);
        }

        [Test]
        public void LaneOnShapedBedDrawsAlongItsCentreLine()
        {
            var lane = LaneWithBed(StraightArcIncline(), out var bed);
            var path = lane.DrawnPath;
            Assert.IsNotNull(path, "a shaped bed gives the lane a drawn path");
            var line = bed.CentreLineWorld();
            Assert.Less(Vector3.Distance(line[0], path.Points[0]), 1e-3f, "starts at the bed's entry");
            Assert.Less(Vector3.Distance(line[line.Count - 1], path.Points[path.Points.Count - 1]), 1e-3f, "ends at its exit");
            Assert.AreEqual(StraightArcInclineLength, path.Length, 0.02f);
            // at the roller tops
            Assert.AreEqual(bed.transform.position.y + bed.bedHeight, path.Points[0].y, 1e-3f);
        }

        [Test]
        public void UnshapedBedIsStillFittedToItsLane()
        {
            var lane = LaneWithBed(new List<ConveyorSegment>(), out var bed);
            lane.laneLengths = new List<float> { 4f };
            Assert.IsNull(lane.ShapedBed(0));
            lane.FitLaneViews();
            Assert.AreEqual(4f, bed.length, 1e-4f);
            Assert.AreEqual(new Vector3(-4f, 0f, 0f), bed.transform.localPosition);
            Assert.IsNull(lane.DrawnPath, "no shape: drawn straight");
            Assert.AreEqual(4.0, lane.GetLaneLengths()[0], 1e-6);
        }
    }
}
