using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The presentation commands that place the camera as data: <c>simulean_view</c> (the Camera Controller's views),
    /// <c>simulean_capture</c>'s sizes, contact sheet and check, and the visibility check behind them (<see cref="ViewCheck"/>).
    /// Each test builds what it needs in a scene of its own, closed at the end.
    /// </summary>
    public class AgentViewCommandsTests : SceneTestFixture
    {
        private const string Root = "ViewModel";
        protected override string RootName => Root;

        /// <summary>The check tests stand far from the origin, away from whatever the scene open in the editor holds.</summary>
        private static readonly Vector3 Away = new Vector3(5000f, 0f, 5000f);

        // a command's answer (simulean_capture answers a task: done at once unless it waits for a job)
        private static JObject J(object answer) => (JObject)(answer is System.Threading.Tasks.Task<object> t ? t.Result : answer);
        private static string[] Strings(JToken t) => t == null ? new string[0] : t.Select(x => (string)x).ToArray();
        private static Vector3 V(JToken p) => new Vector3((float)p[0], (float)p[1], (float)p[2]);

        /// <summary>A main camera for the test's scene when it has none. The Test Runner's own untitled scene is set up when
        /// it is created (a clock, a Camera Controller on its main camera), so a test may find one there already.</summary>
        private void EnsureCamera()
        {
            if (SceneHasCamera()) return;
            var go = new GameObject("Main Camera") { tag = "MainCamera" };
            go.transform.SetParent(Test.Root.transform, false);
            go.transform.position = new Vector3(0f, 20f, -20f);
            go.AddComponent<Camera>();
        }

        private static bool SceneHasCamera()
            => UnityCompat.FindInScene<Camera>(UnityEngine.SceneManagement.SceneManager.GetActiveScene()) != null;

        private GameObject Box(string name, Vector3 at, Vector3 size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(Test.Root.transform, false);
            go.transform.position = at;
            go.transform.localScale = size;
            return go;
        }

        private static string TempPng() => System.IO.Path.GetFullPath($"Temp/simulean_view_test_{Guid.NewGuid():N}.png");

        // ── simulean_view ────────────────────────────────────────────────────

        [Test]
        public void AViewIsSetListedAppliedAndRemoved()
        {
            SimuLeanCommands.Apply(AgentBulkCommandsTests.LineOps("V", Root));
            EnsureCamera();
            var ctl = SimuLeanCommands.FindCameraController();
            if (ctl == null)
            {
                var none = J(SimuLeanCommands.View());
                StringAssert.Contains("No Camera Controller", (string)none["note"] ?? "", "listing adds nothing: " + none);
                Assert.IsNull(SimuLeanCommands.FindCameraController());
            }

            bool added = ctl == null;
            var overview = J(SimuLeanCommands.View("Overview"));
            ctl = SimuLeanCommands.FindCameraController();
            Assert.IsNotNull(ctl, "the scene set-up adds the controller: " + overview);
            if (added) Assert.IsTrue(Strings(overview["notes"]).Any(n => n.Contains("Camera Controller added")), overview.ToString());
            var cam = ctl.GetComponent<Camera>();
            int first = ctl.presets.Count - 1;   // the views the scene had before this test come first
            Assert.AreEqual($"Overview ({first + 1})", (string)overview["view"], overview.ToString());
            Assert.AreEqual(40f, ctl.presets[first].pitch, 1e-3f, "the default elevation");
            Assert.AreEqual(30f, ctl.presets[first].yaw, 1e-3f, "the default azimuth");
            var rows = overview["views"].ToList();
            Assert.AreEqual("reset", (string)rows[0]["view"], "the reset view first");
            Assert.AreEqual(ctl.resetKey.ToString(), (string)rows[0]["key"]);
            Assert.AreEqual((first + 1).ToString(), (string)rows.First(r => (string)r["view"] == "Overview")["key"]);

            var press = J(SimuLeanCommands.View("Press", objects: "VSrv", elevation: "60", azimuth: "90"));
            Assert.AreEqual($"Press ({first + 2})", (string)press["view"], press.ToString());
            var pressRow = press["views"].First(r => (string)r["view"] == "Press");
            var overviewRow = press["views"].First(r => (string)r["view"] == "Overview");
            Vector3 srv = GameObject.Find("VSrv").transform.position;
            Assert.Less((V(pressRow["camera"]) - srv).magnitude, (V(overviewRow["camera"]) - srv).magnitude, "one element is framed closer");
            Assert.AreEqual(60f, (float)pressRow["look"][0], 0.05f);
            Assert.AreEqual(90f, (float)pressRow["look"][1], 0.05f);

            var shown = J(SimuLeanCommands.View("Press"));
            Assert.IsNull(shown["notes"], "showing a view changes nothing: " + shown);
            Assert.AreEqual(first + 2, ctl.presets.Count);

            J(SimuLeanCommands.View("Press", index: "0"));
            Assert.AreEqual("Press", ctl.presets[0].name, "index 0 = key 1");

            var turned = J(SimuLeanCommands.View("Overview", elevation: "95"));
            Assert.IsTrue(Strings(turned["notes"]).Any(n => n.Contains("89")), "clamped to the controller's limit: " + turned);
            Assert.AreEqual(ctl.maxPitch, ctl.presets.First(p => p.name == "Overview").pitch, 1e-3f);

            var applied = J(SimuLeanCommands.View("Overview", apply: "main"));
            StringAssert.Contains("main camera", (string)applied["applied"] ?? "", applied.ToString());
            var appliedRow = applied["views"].First(r => (string)r["view"] == "Overview");
            Assert.Less((cam.transform.position - V(appliedRow["camera"])).magnitude, 0.02f, "the main camera stands at the view");
            var reset = applied["views"].First(r => (string)r["view"] == "reset");
            Assert.Less((V(reset["camera"]) - V(appliedRow["camera"])).magnitude, 0.02f, "and that is the reset view");

            Undo.IncrementCurrentGroup();
            J(SimuLeanCommands.View("Press", remove: true));
            Assert.AreEqual(first + 1, ctl.presets.Count);
            Undo.PerformUndo();
            Assert.AreEqual(first + 2, ctl.presets.Count, "removing a view is undoable");

            Assert.Throws<ArgumentException>(() => SimuLeanCommands.View("Nobody", remove: true), "no such view");
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.View(apply: "main"), "a view to apply is named");
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.View("Overview", apply: "side"), "apply takes main only");
        }

        [Test]
        public void SettingAViewAddsOnlyTheCameraControllerInTheSameUndoStep()
        {
            SimuLeanCommands.Apply(AgentBulkCommandsTests.LineOps("O", Root));
            var scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            // a scene without the set-up's clock and controller (the test's scene may have been set up when created)
            var clock = UnityCompat.FindInScene<UnitySimClock>(scene);
            if (clock != null) Undo.DestroyObjectImmediate(clock.gameObject);
            var existing = UnityCompat.FindInScene<SimCameraController>(scene);
            if (existing != null) Undo.DestroyObjectImmediate(existing);
            EnsureCamera();
            int floors = UnityCompat.FindAll<SimuLeanFloor>(true).Length;

            Undo.IncrementCurrentGroup();
            var answer = J(SimuLeanCommands.View("Top", elevation: "89"));
            var ctl = SimuLeanCommands.FindCameraController();
            Assert.IsNotNull(ctl, answer.ToString());
            Assert.IsTrue(Strings(answer["notes"]).Any(n => n.StartsWith("Camera Controller added to " + ctl.name)), answer.ToString());
            Assert.IsNull(UnityCompat.FindInScene<UnitySimClock>(scene), "no clock is added for a camera view");
            Assert.IsNull(UnityCompat.FindInScene<SimHud>(scene), "nor the clock's views");
            Assert.AreEqual(floors, UnityCompat.FindAll<SimuLeanFloor>(true).Length, "nor a floor");

            Undo.PerformUndo();
            Assert.IsNull(SimuLeanCommands.FindCameraController(), "one undo removes the view and the controller added for it");
        }

        [Test]
        public void TheResetViewCanBeSetWithoutAddingAView()
        {
            SimuLeanCommands.Apply(AgentBulkCommandsTests.LineOps("R", Root));
            EnsureCamera();
            var before = SimuLeanCommands.FindCameraController();
            int views = before != null ? before.presets.Count : 0;
            var answer = J(SimuLeanCommands.View(initial: true, elevation: "70", azimuth: "0"));
            var ctl = SimuLeanCommands.FindCameraController();
            Assert.IsNotNull(ctl, answer.ToString());
            Assert.AreEqual(views, ctl.presets.Count, "no view is added: " + answer);
            var cam = ctl.transform;
            Assert.AreEqual(70f, Mathf.DeltaAngle(0f, cam.eulerAngles.x), 0.1f, "the camera looks down at the reset view's angle");
            Assert.AreEqual(0f, Mathf.DeltaAngle(0f, cam.eulerAngles.y), 0.1f);
            var reset = answer["views"].First(r => (string)r["view"] == "reset");
            Assert.Less((V(reset["camera"]) - cam.position).magnitude, 0.02f, "the reset row is the camera's pose");
        }

        [Test]
        public void ChangingOnlyAViewsAnglesFramesItsOwnObjectsAgain()
        {
            SimuLeanCommands.Apply(AgentBulkCommandsTests.LineOps("W", Root));
            EnsureCamera();
            J(SimuLeanCommands.View("Exit", objects: "WSink", elevation: "15", azimuth: "90"));
            var ctl = SimuLeanCommands.FindCameraController();
            var exit = ctl.presets.First(p => p.name == "Exit");
            CollectionAssert.AreEqual(new[] { "WSink" }, exit.targets.Select(t => t.name).ToArray(), "the view keeps what it frames");

            var turned = J(SimuLeanCommands.View("Exit", elevation: "85", azimuth: "200"));
            Assert.IsNull(turned["problems"], turned.ToString());
            Assert.AreEqual("WSink", (string)turned["frames"], "checked for its own object, framed whole at the new angles");
            Vector3 sink = GameObject.Find("WSink").transform.position;
            Assert.Less(new Vector2(exit.pivot.x - sink.x, exit.pivot.z - sink.z).magnitude, 1.5f, "framed again on it: " + turned);
            Assert.AreEqual(85f, exit.pitch, 1e-3f);

            // a view of the whole model turned stays on the whole model; objects=all makes a view frame the whole model again
            var whole = J(SimuLeanCommands.View("All", elevation: "20", azimuth: "0"));
            var allTurned = J(SimuLeanCommands.View("All", elevation: "70", azimuth: "270"));
            Assert.IsEmpty(ctl.presets.First(p => p.name == "All").targets, whole.ToString());
            Assert.IsTrue(ctl.presets.First(p => p.name == "All").wholeModel, "a new view without objects frames the whole model");
            Assert.IsNull(allTurned["problems"], allTurned.ToString());
            J(SimuLeanCommands.View("Exit", objects: "all"));
            Assert.IsEmpty(exit.targets, "objects=all: the whole model");
            Assert.IsTrue(exit.wholeModel);
        }

        [Test]
        public void TheResetViewMovesWithTheViewItStandsAt()
        {
            SimuLeanCommands.Apply(AgentBulkCommandsTests.LineOps("N", Root));
            EnsureCamera();
            J(SimuLeanCommands.View("Start", initial: true, elevation: "40", azimuth: "30"));
            J(SimuLeanCommands.View("Side", objects: "NSrv", elevation: "30", azimuth: "90"));
            var ctl = SimuLeanCommands.FindCameraController();
            var cam = ctl.transform;

            var turned = J(SimuLeanCommands.View("Start", azimuth: "0"));
            StringAssert.Contains("moved with it", (string)turned["initial"], turned.ToString());
            var start = turned["views"].First(r => (string)r["view"] == "Start");
            Assert.Less((cam.position - V(start["camera"])).magnitude, 0.02f, "the reset view stands at the reframed view");
            Assert.AreEqual(0f, Mathf.DeltaAngle(0f, cam.eulerAngles.y), 0.1f);

            Vector3 resetAt = cam.position;
            var side = J(SimuLeanCommands.View("Side", elevation: "50"));
            Assert.IsNull(side["initial"], "another view: the reset view stays: " + side);
            Assert.Less((cam.position - resetAt).magnitude, 1e-3f);
        }

        [Test]
        public void AViewWhoseObjectsAreNotKnownTurnsAboutItsOwnPivot()
        {
            SimuLeanCommands.Apply(AgentBulkCommandsTests.LineOps("L", Root));
            EnsureCamera();
            J(SimuLeanCommands.View("Probe"));   // the controller, added when the scene has none
            var ctl = SimuLeanCommands.FindCameraController();
            var pivot = new Vector3(2f, 0.5f, 1f);
            ctl.presets.Add(new CameraPreset("ByHand", pivot, 12f, 30f, 0f));   // set on the controller, not by simulean_view

            var turned = J(SimuLeanCommands.View("ByHand", elevation: "60", azimuth: "90"));
            var byHand = ctl.presets.First(p => p.name == "ByHand");
            Assert.AreEqual(pivot, byHand.pivot, "its own pivot kept: " + turned);
            Assert.AreEqual(12f, byHand.distance, 1e-4f, "and its own distance");
            Assert.AreEqual(60f, byHand.pitch, 1e-3f);
            Assert.IsTrue(Strings(turned["notes"]).Any(n => n.StartsWith("ByHand: its objects are not known")), turned.ToString());
            Assert.IsFalse(byHand.wholeModel, "nothing is assumed about what it frames");

            J(SimuLeanCommands.View("ByHand", objects: "LSrv"));
            CollectionAssert.AreEqual(new[] { "LSrv" }, byHand.targets.Select(t => t.name).ToArray(), "objects given once, it keeps them");
        }

        // ── simulean_capture ─────────────────────────────────────────────────

        [Test]
        public void CaptureIsSmallByDefaultAndTakesANamedSize()
        {
            Assert.AreEqual((320, 180), SimuLeanCommands.PictureSize("thumb", 1, 1));
            Assert.AreEqual((1920, 1080), SimuLeanCommands.PictureSize("FULL", 1, 1));
            Assert.AreEqual((640, 360), SimuLeanCommands.PictureSize("", 640, 360), "no size: width and height");
            Assert.Throws<ArgumentException>(() => SimuLeanCommands.PictureSize("huge", 1, 1));
            var width = typeof(SimuLeanCommands).GetMethod(nameof(SimuLeanCommands.Capture)).GetParameters().First(p => p.Name == "width");
            Assert.AreEqual(960, width.DefaultValue, "960 × 540 by default");

            SimuLeanCommands.Apply(AgentBulkCommandsTests.LineOps("S", Root));
            if (!SimuLeanCommands.HasGraphicsDevice) return;
            string file = TempPng();
            try
            {
                var thumb = J(SimuLeanCommands.Capture(path: file, size: "thumb"));
                var tex = new Texture2D(2, 2);
                Assert.IsTrue(tex.LoadImage(System.IO.File.ReadAllBytes(file)), "a PNG: " + thumb);
                Assert.AreEqual(320, tex.width);
                Assert.AreEqual(180, tex.height);
                Object.DestroyImmediate(tex);
            }
            finally { if (System.IO.File.Exists(file)) System.IO.File.Delete(file); }
        }

        [Test]
        public void AllShotsMakeOneContactSheetWithATilePerShot()
        {
            SimuLeanCommands.Apply(AgentBulkCommandsTests.LineOps("C", Root));
            SimuLeanRecordCommands.RecordShot(shot: "Overview", framing: "fixed", position: "3,25,-20", rotation: "50,0,0");
            SimuLeanRecordCommands.RecordShot(shot: "Server", @object: "CSrv", distance: "8", elevation: "30");
            SimuLeanRecordCommands.RecordShot(shot: "Sink", @object: "CSink", distance: "6", elevation: "25", azimuth: "-30");

            string file = TempPng();
            var checkOnly = J(SimuLeanCommands.Capture(shot: "all", path: file, check: true));
            Assert.IsTrue(checkOnly["check"] != null || checkOnly["problems"] != null, checkOnly.ToString());
            Assert.IsFalse(System.IO.File.Exists(file), "check renders nothing");
            if (!SimuLeanCommands.HasGraphicsDevice) return;
            try
            {
                var sheet = J(SimuLeanCommands.Capture(shot: "all", path: file));
                CollectionAssert.AreEqual(new[] { "Overview", "Server", "Sink" }, Strings(sheet["shots"]), sheet.ToString());
                StringAssert.StartsWith("2 × 2 of 320 × 180", (string)sheet["tiles"], "three thumbnails, about square");
                StringAssert.StartsWith("none", (string)sheet["overlay"], "shots are pictured as the take shows them: no overlay by default");
                var tex = new Texture2D(2, 2);
                Assert.IsTrue(tex.LoadImage(System.IO.File.ReadAllBytes(file)), "one PNG");
                Assert.AreEqual(2 * 320 + 3 * 4, tex.width);
                Assert.AreEqual(2 * 180 + 3 * 4, tex.height);
                Object.DestroyImmediate(tex);
            }
            finally { if (System.IO.File.Exists(file)) System.IO.File.Delete(file); }
        }

        [Test]
        public void CaptureCheckAnswersWithoutRendering()
        {
            SimuLeanCommands.Apply(AgentBulkCommandsTests.LineOps("K", Root));
            string file = TempPng();
            var answer = J(SimuLeanCommands.Capture(objects: "KSrv", path: file, check: true, detail: "full"));
            Assert.IsFalse(System.IO.File.Exists(file), "nothing is rendered");
            Assert.IsNull(answer["path"]);
            var target = answer["targets"].Single();
            Assert.AreEqual("KSrv", (string)target["name"]);
            Assert.AreEqual("whole", (string)target["frame"], answer.ToString());
            Assert.Greater((float)target["share"], 0.05f, "a framed element fills a good part of the picture");
        }

        [Test]
        public void CaptureFromACameraViewTakesItsFramingAndChecksItsObjects()
        {
            SimuLeanCommands.Apply(AgentBulkCommandsTests.LineOps("Q", Root));
            EnsureCamera();
            var set = J(SimuLeanCommands.View("Side", objects: "QSrv", elevation: "30", azimuth: "60"));
            var row = set["views"].First(r => (string)r["view"] == "Side");
            var check = J(SimuLeanCommands.Capture(view: "Side", check: true));
            StringAssert.StartsWith("view Side", (string)check["framed"], check.ToString());
            Assert.AreEqual("QSrv", (string)check["frames"], "checked for the view's own object");
            Assert.Less((V(check["camera"]["position"]) - V(row["camera"])).magnitude, 0.02f, "the view's own camera");

            var every = J(SimuLeanCommands.Capture(view: "Side", objects: "all", check: true, detail: "full"));
            Assert.GreaterOrEqual(every["targets"].Count(), 4, "objects=all: every element is a target: " + every);
            Assert.Throws<ArgumentException>(() => J(SimuLeanCommands.Capture(view: "Nowhere", check: true)), "an unknown view");
            Assert.Throws<ArgumentException>(() => J(SimuLeanCommands.Capture(view: "Side", shot: "Overview", check: true)), "one framing");
        }

        [Test]
        public void TheCheckOfAShotReportsOnTheObjectsGiven()
        {
            SimuLeanCommands.Apply(AgentBulkCommandsTests.LineOps("H", Root));
            SimuLeanRecordCommands.RecordShot(shot: "Overview", framing: "fixed", position: "3,25,-20", rotation: "50,0,0");
            var named = J(SimuLeanCommands.Capture(shot: "Overview", objects: "HSrv;HSink", check: true, detail: "full"));
            CollectionAssert.AreEqual(new[] { "HSrv", "HSink" }, named["targets"].Select(t => (string)t["name"]).ToArray(), named.ToString());
            StringAssert.Contains("checked for HSrv, HSink", (string)named["framed"]);
            var all = J(SimuLeanCommands.Capture(shot: "Overview", objects: "all", check: true, detail: "full"));
            var names = all["targets"].Select(t => (string)t["name"]).ToList();
            Assert.IsTrue(new[] { "HSrc", "HBuf", "HSrv", "HSink" }.All(names.Contains), all.ToString());
            StringAssert.Contains("every element", (string)all["framed"]);
        }

        [Test]
        public void TheFramedLineCountsTheTeamsMembersAndSaysWhichArePreviewed()
        {
            Assert.AreEqual("1 team (2 members)", ModelLayout.Content.TeamsText(1, 2, 2));
            string inPlay = ModelLayout.Content.TeamsText(2, 3, 0);
            StringAssert.StartsWith("2 teams (3 members", inPlay, "every member counted, previewed or not");
            StringAssert.Contains("none framed by an edit-mode preview", inPlay);
            StringAssert.Contains("1 of them framed", ModelLayout.Content.TeamsText(2, 3, 1));
        }

        // ── the visibility check ────────────────────────────────────────────

        // a camera 10 m in front of (−Z) a point 1 m above the floor, looking at it
        private static SimRecorder.CameraPose Facing(Vector3 at, float height = 1.5f)
        {
            var eye = at + new Vector3(0f, height - at.y, -10f);
            return new SimRecorder.CameraPose(eye, Quaternion.LookRotation(at - eye), 40f);
        }

        [Test]
        public void TheCheckSeesAVisibleTargetWhole()
        {
            var target = Box("Visible", Away + new Vector3(0f, 0.5f, 0f), Vector3.one);
            var report = ViewCheck.Check(Facing(target.transform.position), 16f / 9f, new[] { target }, true);
            var view = report.Targets.Single();
            Assert.AreEqual(ViewCheck.Framing.Whole, view.Frame);
            Assert.AreEqual(9, view.Rays, "the centre and eight corner samples");
            Assert.AreEqual(0, view.Blocked);
            Assert.IsTrue(report.Clean, string.Join(" | ", report.Problems));
            StringAssert.StartsWith("clean", report.Summary);
        }

        [Test]
        public void TheCheckNamesWhatHidesATarget()
        {
            var target = Box("Hidden", Away + new Vector3(0f, 0.5f, 0f), Vector3.one);
            Box("Wall", Away + new Vector3(0f, 2f, -4f), new Vector3(6f, 4f, 0.3f));
            var report = ViewCheck.Check(Facing(target.transform.position), 16f / 9f, new[] { target }, true);
            var view = report.Targets.Single();
            Assert.AreEqual(view.Rays, view.Blocked, "every ray meets the wall");
            CollectionAssert.AreEqual(new[] { "Wall" }, view.HiddenBy);
            Assert.IsTrue(report.Problems.Any(p => p.StartsWith("Hidden: hidden by Wall")), string.Join(" | ", report.Problems));

            var behind = Box("Behind", Away + new Vector3(0f, 0.5f, -30f), Vector3.one);
            var other = ViewCheck.Check(Facing(target.transform.position), 16f / 9f, new[] { behind }, true);
            Assert.AreEqual(ViewCheck.Framing.Out, other.Targets.Single().Frame);
            Assert.IsTrue(other.Problems.Any(p => p.Contains("out of the frame")), string.Join(" | ", other.Problems));
        }

        [Test]
        public void AnOpenFrameHidesOnlyWhereItsBarsAre()
        {
            var target = Box("Seen", Away + new Vector3(0f, 0.5f, 0f), Vector3.one);
            // one mesh of two posts 3 m apart, between the camera and the target: its box spans the view, its bars do not
            var cube = UnityEngine.Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            var mesh = new Mesh { name = "Frame" };
            mesh.CombineMeshes(new[]
            {
                new CombineInstance { mesh = cube, transform = Matrix4x4.TRS(new Vector3(-1.5f, 1.5f, 0f), Quaternion.identity, new Vector3(0.2f, 3f, 0.2f)) },
                new CombineInstance { mesh = cube, transform = Matrix4x4.TRS(new Vector3(1.5f, 1.5f, 0f), Quaternion.identity, new Vector3(0.2f, 3f, 0.2f)) },
            });
            var frame = new GameObject("Frame", typeof(MeshFilter), typeof(MeshRenderer));
            frame.transform.SetParent(Test.Root.transform, false);
            frame.transform.position = Away + new Vector3(0f, 0f, -4f);
            frame.GetComponent<MeshFilter>().sharedMesh = mesh;
            try
            {
                var view = ViewCheck.Check(Facing(target.transform.position), 16f / 9f, new[] { target }, true).Targets.Single();
                Assert.AreEqual(0, view.Blocked, "the rays pass between the posts: " + string.Join(", ", view.HiddenBy));
            }
            finally { Object.DestroyImmediate(mesh); }
        }

        [Test]
        public void ACaptureWhoseFittedViewIsBehindAWallIsTakenFromWhereTheTargetShows()
        {
            EnsureCamera();
            var target = Box("Walled", Away + new Vector3(0f, 0.5f, 0f), Vector3.one);
            // looking along +Z (azimuth 0) the camera stands to the −Z: a wall 5 m high, 2 m in front of the target
            Box("FrontWall", Away + new Vector3(0f, 2.5f, -2f), new Vector3(8f, 5f, 0.3f));
            var content = ModelLayout.OfObjects(new System.Collections.Generic.List<GameObject> { target });
            var asked = ViewCheck.Check(SimuLeanCommands.Frame(content, 40f, 0f, 0f, 40f, 16f / 9f), 16f / 9f, new[] { target }, true,
                                        SimuLeanCommands.CaptureNearPlane);
            Assert.IsFalse(asked.Clean, "the set-up: the wall obstructs the fitted view asked for");

            var answer = J(SimuLeanCommands.Capture(objects: "Walled", azimuth: 0f, check: true));
            Assert.IsNotNull(answer["reframed"], answer.ToString());
            StringAssert.Contains("FrontWall", (string)answer["reframed"], "it says what obstructed the view asked for");
            Assert.IsNull(answer["problems"], "the view taken instead shows the target: " + answer);

            var kept = Box("Open", Away + new Vector3(60f, 0.5f, 0f), Vector3.one);
            var open = J(SimuLeanCommands.Capture(objects: "Open", azimuth: 0f, check: true));
            Assert.IsNull(open["reframed"], "a fitted view that works is kept as it is: " + open);
            var expected = SimuLeanCommands.Frame(ModelLayout.OfObjects(new System.Collections.Generic.List<GameObject> { kept }), 40f, 0f, 0f, 40f, 16f / 9f);
            Assert.Less(Vector3.Distance(V(open["camera"]["position"]), expected.position), 0.01f, "at the framing it always had");

            var given = J(SimuLeanCommands.Capture(objects: "Walled", azimuth: 0f, distance: 6f, check: true));
            Assert.IsNull(given["reframed"], "a distance given keeps the pose as asked: " + given);
        }

        [Test]
        public void ASmallObjectFillsItsFittedCaptureAndStaysInFrontOfTheCamera()
        {
            const float aspect = 16f / 9f, fov = 40f;
            var small = Box("Small", Away + new Vector3(0f, 0.1f, 0f), Vector3.one * 0.2f);
            var pose = SimuLeanCommands.Frame(ModelLayout.OfObjects(new System.Collections.Generic.List<GameObject> { small }), 40f, 30f, 0f, fov, aspect);
            Vector3 right = pose.rotation * Vector3.right, up = pose.rotation * Vector3.up, fwd = pose.rotation * Vector3.forward;
            float tanV = Mathf.Tan(Mathf.Deg2Rad * fov * 0.5f), tanH = tanV * aspect;
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue, nearest = float.MaxValue;
            var b = small.GetComponent<Renderer>().bounds;
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                Vector3 rel = corner - pose.position;
                float z = Vector3.Dot(rel, fwd);
                nearest = Mathf.Min(nearest, z);
                float x = Vector3.Dot(rel, right) / (z * tanH), y = Vector3.Dot(rel, up) / (z * tanV);   // −1…1 across the picture
                minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x); minY = Mathf.Min(minY, y); maxY = Mathf.Max(maxY, y);
            }
            Assert.Greater(nearest, 2f * SimuLeanCommands.CaptureNearPlane, "the object is well in front of the near plane");
            Assert.IsTrue(minX > -1f && maxX < 1f && minY > -1f && maxY < 1f, $"all of it is in the picture (x {minX}…{maxX}, y {minY}…{maxY})");
            Assert.Greater((maxY - minY) * 0.5f, 0.4f, "a 0.2 m object takes a good share of the picture's height");
            Assert.Less(Mathf.Abs(minX + maxX) * 0.5f, 0.2f, "centred across");
            Assert.Less(Mathf.Abs(minY + maxY) * 0.5f, 0.25f, "and about centred in height (the picture is centred on the object with the floor about it)");

            var tiny = Box("Tiny", Away + new Vector3(3f, 0.01f, 0f), Vector3.one * 0.02f);
            SimuLeanCommands.Frame(ModelLayout.OfObjects(new System.Collections.Generic.List<GameObject> { tiny }), 40f, 30f, 0f, fov, aspect, out _, out float tinyDistance);
            Assert.GreaterOrEqual(tinyDistance, 4f * SimuLeanCommands.CaptureNearPlane - 1e-4f, "a tiny part is never framed from inside the near plane");
            Assert.Less(tinyDistance, 0.5f, "and from closer than a large object is");

            var metre = Box("Metre", Away + new Vector3(6f, 0.5f, 0f), Vector3.one);
            SimuLeanCommands.Frame(ModelLayout.OfObjects(new System.Collections.Generic.List<GameObject> { metre }), 40f, 30f, 0f, fov, aspect, out _, out float metreDistance);
            Assert.Greater(metreDistance, 2f, "an object of a metre keeps the floor about it");

            var bare = new GameObject("Bare");
            bare.transform.SetParent(Test.Root.transform, false);
            bare.transform.position = Away + new Vector3(9f, 0f, 0f);
            SimuLeanCommands.Frame(ModelLayout.OfObjects(new System.Collections.Generic.List<GameObject> { bare }), 40f, 30f, 0f, fov, aspect, out _, out float bareDistance);
            Assert.Greater(bareDistance, 2f, "an object without a mesh (drawn as a disc) keeps its 2 m of floor");
        }

        [Test]
        public void TheCheckFindsACameraBelowTheFloor()
        {
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.transform.SetParent(Test.Root.transform, false);
            floor.transform.position = Away;
            floor.transform.localScale = new Vector3(5f, 1f, 5f);   // 50 × 50 m
            floor.AddComponent<SimuLeanFloor>();
            var target = Box("OnTheFloor", Away + new Vector3(0f, 0.5f, 0f), Vector3.one);
            var report = ViewCheck.Check(Facing(target.transform.position, height: -2f), 16f / 9f, new[] { target }, true);
            Assert.IsTrue(report.CameraProblems.Any(p => p.Contains("below the floor")), string.Join(" | ", report.Problems));
            Assert.AreEqual(report.CameraProblems[0], report.Problems[0], "the camera's problems first");
            Assert.AreEqual(0, report.Targets.Single().Blocked, "the floor hides nothing (too large: it is not an occluder)");
        }
    }
}
