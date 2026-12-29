using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using SimuLean.Naval;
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
    /// A berth drawn from its data: its size follows the hull's, the hull stands on its keel blocks whatever the kind and
    /// slope, a dock opens the scene's floor, and the template erects and launches the sample hull.
    /// </summary>
    public class BerthTests
    {
        private Scene scene;
        private bool temporary;

        [SetUp]
        public void SetUp()
        {
            var active = SceneManager.GetActiveScene();
            temporary = !string.IsNullOrEmpty(active.path);
            scene = temporary ? EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive) : active;
            if (temporary) SceneManager.SetActiveScene(scene);
        }

        [TearDown]
        public void TearDown()
        {
            if (temporary) EditorSceneManager.CloseScene(scene, true);
            else foreach (var go in scene.GetRootGameObjects()) Object.DestroyImmediate(go);
        }

        private static UnityBerth Berth(BerthKind kind)
        {
            var b = new GameObject("Berth").AddComponent<UnityBerth>();
            b.kind = kind;
            b.sea = 0f;
            b.craneRails = false;
            return b;
        }

        private static Bounds Drawn(Component c)
        {
            var all = c.GetComponentsInChildren<Renderer>().ToList();
            var box = all[0].bounds;
            foreach (var r in all) box.Encapsulate(r.bounds);
            return box;
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [TestCase(20f, 12f)]
        [TestCase(100f, 32f)]
        public void ADockIsAsLongAndWideAsItsHullNeeds(float length, float breadth)
        {
            var b = Berth(BerthKind.BuildingDock);
            b.hullLength = length;
            b.hullBreadth = breadth;
            b.hullStart = 0f;
            b.depth = 6f;
            b.Rebuild();
            var box = Drawn(b);
            Assert.AreEqual(-b.margin, box.min.x, 0.7f, "its landward wall");
            Assert.AreEqual(length + b.margin + UnityBerth.GateDepth, box.max.x, 0.7f, "its gate");
            Assert.AreEqual(breadth + 2f * b.margin, box.size.z, 1.4f, "between its walls");
            Assert.AreEqual(-6.4f, box.min.y, 0.05f, "its floor");
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [TestCase(BerthKind.Slipway)]
        [TestCase(BerthKind.BuildingDock)]
        public void TheHullStandsOnTheKeelBlocks(BerthKind kind)
        {
            var b = Berth(kind);
            b.stagingLevels = 0;
            b.combine = false;
            b.transform.SetPositionAndRotation(new Vector3(5f, 0f, -3f), Quaternion.Euler(0f, 90f, 0f));
            b.Rebuild();
            b.HullPose(out Vector3 at, out Quaternion turn);
            Vector3 up = b.transform.rotation * turn * Vector3.up, origin = b.transform.TransformPoint(at);
            var keel = b.GetComponentsInChildren<Transform>().Where(t => t.name.StartsWith("KeelBlock") && t.parent.name == "Floor").ToList();
            Assert.Greater(keel.Count, 10);
            foreach (var k in keel)
                Assert.AreEqual(UnityBerth.KeelHeight, Vector3.Dot(origin - k.position, up), 1e-3f, "every keel block's top is under the hull's base");
            if (kind == BerthKind.Slipway) Assert.Greater(keel.Max(k => k.position.y) - keel.Min(k => k.position.y), 2f, "the slipway falls to the sea");
        }

        [TestCase(BerthKind.Slipway)]
        [TestCase(BerthKind.BuildingDock)]
        public void ItsPeopleStandOnItsOwnFloor(BerthKind kind)
        {
            var b = Berth(kind);
            b.transform.SetPositionAndRotation(new Vector3(5f, 0f, -3f), Quaternion.Euler(0f, 90f, 0f));
            foreach (float along in new[] { 0f, 20f, 50f })
            {
                Vector3 at = b.transform.TransformPoint(b.WorkPoint(along));
                Assert.IsTrue(b.FloorAt(new Vector3(at.x, 0f, at.z), out float height));
                Assert.AreEqual(at.y, height, 0.02f, $"{along} m along the hull");
            }
            Assert.IsFalse(b.FloorAt(b.transform.TransformPoint(b.End + 5f, 0f, 0f), out _), "off the berth: the ground");
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void AChangeOfItsDataLeavesItStaleUntilItIsDrawnAgain()
        {
            var b = Berth(BerthKind.Slipway);
            b.Rebuild();
            Assert.IsFalse(b.Stale);
            b.stagingLevels++;
            Assert.IsTrue(b.Stale);
            b.Rebuild();
            Assert.IsFalse(b.Stale);
        }

        [Test]
        public void ADockOpensTheFloorAndClosesItWhenItGoes()
        {
            var floor = SceneFloor.Create(scene, new Vector2(200f, 200f), Vector3.zero);
            var own = floor.GetComponent<MeshRenderer>();
            var size = SceneFloor.Extent(floor).size;
            var b = Berth(BerthKind.BuildingDock);
            b.transform.rotation = Quaternion.Euler(0f, 30f, 0f);
            b.Rebuild();
            Assert.IsTrue(own.forceRenderingOff, "the floor is drawn with the opening");
            var cut = floor.GetComponentsInChildren<MeshFilter>().First(m => m.gameObject != floor.gameObject);
            float hole = b.Breadth * (b.Length + UnityBerth.GateDepth);
            Assert.AreEqual(200f * 200f - hole, AreaOf(cut), 1f, "all but the dock");
            Assert.AreEqual(size, SceneFloor.Extent(floor).size, "its own size is kept");
            Assert.AreNotEqual(0, (int)(cut.gameObject.hideFlags & HideFlags.DontSaveInEditor), "never saved");

            b.kind = BerthKind.Slipway;
            b.Rebuild();
            Assert.IsFalse(own.forceRenderingOff, "a slipway stands on it");
            b.kind = BerthKind.BuildingDock;
            b.Rebuild();
            Assert.IsTrue(own.forceRenderingOff);
            Object.DestroyImmediate(b.gameObject);
            Assert.IsFalse(own.forceRenderingOff, "whole again");
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void WhatStandsByTheBerthFollowsItsNewSize()
        {
            var dock = new GameObject("Slipway").AddComponent<UnityErectionDock>();
            var staff = new GameObject(ServicePlaces.NameOf(PlaceRole.Staff, PlacePose.Work, 0)).transform;
            staff.SetParent(dock.transform, false);
            dock.transform.SetPositionAndRotation(new Vector3(5f, 0f, -3f), Quaternion.Euler(0f, 90f, 0f));
            var b = dock.gameObject.AddComponent<UnityBerth>();
            NavalPresets.FitBerth(b);
            var launch = new GameObject("Launch").AddComponent<UnitySink>();
            var kept = new GameObject("Elsewhere").AddComponent<UnitySink>();
            dock.nextElements.Add(launch);
            dock.nextElements.Add(kept);
            launch.transform.position = b.transform.TransformPoint(b.AfloatPoint);
            var crane = new GameObject("Crane").AddComponent<UnityResourceTeam>();
            crane.travel = TeamTravel.Axes;
            crane.transform.position = b.transform.TransformPoint(0f, 0f, b.CraneLine);

            b.hullLength = 100f;
            b.hullBreadth = 40f;
            NavalPresets.FitBerth(b);
            Assert.Less(Vector3.Distance(b.transform.TransformPoint(b.AfloatPoint), launch.transform.position), 0.01f, "the ship floats off the new end");
            Assert.Less(Vector3.Distance(b.transform.TransformPoint(0f, 0f, b.CraneLine), crane.transform.position), 0.01f, "the crane is on its track");
            Assert.Greater(Mathf.Abs(staff.localPosition.z), b.hullBreadth / 2f, "the staff beside the hull");
            Assert.AreEqual(Vector3.zero, kept.transform.position, "what stood elsewhere stays");
        }

        [Test]
        public void ACopiedOrTurnedFloorIsOpenedOverTheDockItself()
        {
            var floor = SceneFloor.Create(scene, new Vector2(200f, 100f), Vector3.zero);
            var b = Berth(BerthKind.BuildingDock);
            b.transform.position = new Vector3(-20f, 0f, 30f);
            b.Rebuild();
            var copy = Object.Instantiate(floor.gameObject).GetComponent<SimuLeanFloor>();
            Assert.AreNotSame(CutOf(floor).sharedMesh, CutOf(copy).sharedMesh, "each floor has its own");
            Object.DestroyImmediate(copy.gameObject);
            Assert.Greater(CutOf(floor).sharedMesh.vertexCount, 4, "the first one is still cut");

            floor.transform.rotation = Quaternion.Euler(90f, 90f, 0f);
            floor.SendMessage("Update");
            Vector3 middle = b.transform.TransformPoint((b.Start + b.End) / 2f, 0f, 0f);
            Assert.IsFalse(Covers(CutOf(floor), middle), "open over the dock");
            Assert.IsTrue(Covers(CutOf(floor), new Vector3(30f, 0f, -30f)), "and nowhere else");
        }

        [Test]
        public void TheGroundOfTheShowcaseLookIsOpenOverADockToo()
        {
            SceneFloor.Create(scene, new Vector2(200f, 200f), Vector3.zero);
            var look = new GameObject("Look").AddComponent<ShowcaseLook>();
            var ground = look.GetComponentsInChildren<MeshFilter>().First(m => m.name == "Outside");
            var b = Berth(BerthKind.BuildingDock);
            b.Rebuild();
            Vector3 middle = b.transform.TransformPoint((b.Start + b.End) / 2f, 0f, 0f);
            Assert.IsFalse(Covers(ground, middle), "open over the dock");
            Object.DestroyImmediate(b.gameObject);
            Assert.IsTrue(Covers(ground, middle), "whole again");
        }

        private static MeshFilter CutOf(SimuLeanFloor f) => f.GetComponentsInChildren<MeshFilter>().First(m => m.gameObject != f.gameObject);

        private static bool Covers(MeshFilter m, Vector3 at)
        {
            var v = m.sharedMesh.vertices.Select(m.transform.TransformPoint).ToArray();
            var t = m.sharedMesh.triangles;
            for (int i = 0; i < t.Length; i += 3)
            {
                float a = Turn(v[t[i]], v[t[i + 1]], at), c = Turn(v[t[i + 1]], v[t[i + 2]], at), d = Turn(v[t[i + 2]], v[t[i]], at);
                if (a >= 0f && c >= 0f && d >= 0f || a <= 0f && c <= 0f && d <= 0f) return true;
            }
            return false;
        }

        private static float Turn(Vector3 a, Vector3 b, Vector3 p) => (b.x - a.x) * (p.z - a.z) - (b.z - a.z) * (p.x - a.x);

        private static float AreaOf(MeshFilter m)
        {
            var v = m.sharedMesh.vertices.Select(m.transform.TransformPoint).ToArray();
            var t = m.sharedMesh.triangles;
            float a = 0f;
            for (int i = 0; i < t.Length; i += 3)
            {
                var n = Vector3.Cross(v[t[i + 1]] - v[t[i]], v[t[i + 2]] - v[t[i]]);
                Assert.Greater(n.y, -1e-3f, "seen from above");
                a += n.magnitude / 2f;
            }
            return a;
        }

        [RequiresPack(SimuLeanPacks.Shipbuilding)]
        [Test]
        public void TheErectionBerthTemplateBuildsAndLaunchesTheSampleHull()
        {
            string db = Path.Combine(Path.GetTempPath(), "simulean_berth_" + System.Guid.NewGuid().ToString("N") + ".db");
            try
            {
                var root = NavalPresets.ErectionBerth(null, db);
                var crane = root.GetComponentsInChildren<UnityResourceTeam>().First(t => t.name == "Slipway Crane");
                var berth = root.GetComponentInChildren<UnityBerth>();
                Assert.AreEqual(berth.CraneLine, crane.transform.localPosition.z, 1e-3f, "the crane stands on its rails");

                var clock = new SimClock(7);
                var model = new SimuLean.Headless.HeadlessModelFactory(clock);
                var cfg = SceneExtractor.Extract(root).Config;
                cfg.MaxSimulationTime = 2000;
                model.BuildModel(cfg);
                model.StartModel();
                clock.AdvanceClock(2000);
                Assert.AreEqual(1, ((ErectionDock)model.Find("Slipway")).ShipsLaunched);
                Assert.AreEqual(4, ((Sink)model.Find("Launch")).Kept[0].GetSubItems().Count);
            }
            finally
            {
                SimuLean.Data.ProjectDatabaseRegistry.CloseAll();
                if (File.Exists(db)) File.Delete(db);
            }
        }
    }
}
