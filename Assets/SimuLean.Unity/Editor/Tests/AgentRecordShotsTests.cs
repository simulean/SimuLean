using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The Recorder's shots as data: many shots in one call (<c>simulean_record_shot shots=…</c>), the automatic tour
    /// (<c>auto=tour</c>, <see cref="RecorderTour"/>), the shot check (<see cref="RecorderShotCheck"/>) and the take refused
    /// before Play when a shot would spoil it. Each test builds its model far from the origin in a scene of its own, with a
    /// Recorder named in every call (never the one of the scene open in the editor).
    /// </summary>
    public class AgentRecordShotsTests : SceneTestFixture
    {
        private const string Root = "RecordShotsModel";
        protected override string RootName => Root;

        /// <summary>Away from whatever the scene open in the editor holds.</summary>
        private static readonly Vector3 Away = new Vector3(5000f, 0f, 5000f);

        private static JObject J(object answer) => (JObject)answer;
        private static string[] Strings(JToken t) => t == null ? new string[0] : t.Select(x => (string)x).ToArray();
        private static string Json(string text) => text.Replace('\'', '"');

        // a line of elements along +X at Away, 6 m apart, connected in order
        private static string Line(string p, params string[] kinds)
        {
            var ops = new System.Collections.Generic.List<string>();
            for (int i = 0; i < kinds.Length; i++)
                ops.Add($"{{'op': 'add', 'type': '{kinds[i]}', 'name': '{p}{i}', 'x': {Away.x + 6 * i}, 'z': {Away.z}, 'parent': '{Root}'}}");
            for (int i = 0; i + 1 < kinds.Length; i++)
                ops.Add($"{{'op': 'connect', 'from': '{p}{i}', 'to': '{p}{i + 1}'}}");
            return Json("[" + string.Join(", ", ops) + "]");
        }

        private SimRecorder Recorder(string name) => Test.Make<SimRecorder>(name);

        private GameObject Box(string name, Vector3 at, Vector3 size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(Test.Root.transform, false);
            go.transform.position = at;
            go.transform.localScale = size;
            return go;
        }

        // ── a shot's clock speed ────────────────────────────────────────────

        [Test]
        public void AShotSetsTheClockSpeedWhileItLastsAndTheAnswerListsIt()
        {
            var r = Recorder("SpeedRecorder");
            SimuLeanRecordCommands.RecordShot(recorder: "SpeedRecorder", shot: "Wide", framing: "fixed", position: "5000,30,4980", rotation: "45,0,0", seconds: "4");
            var answer = J(SimuLeanRecordCommands.RecordShot(recorder: "SpeedRecorder", shot: "Slow", framing: "fixed", position: "5000,10,4990",
                                                             rotation: "30,0,0", seconds: "4", clockSpeed: "0.5"));
            Assert.AreEqual(0f, r.shots[0].speed, "a shot without one keeps the take's speed");
            Assert.AreEqual(0.5f, r.shots[1].speed, answer.ToString());
            Assert.IsNull(answer["shots"][0]["clockSpeed"], "listed only when set");
            Assert.AreEqual(0.5, (double)answer["shots"][1]["clockSpeed"], 1e-9);
            SimuLeanRecordCommands.RecordShot(recorder: "SpeedRecorder", shots: Json("[{'shot': 'Wide', 'clockSpeed': 20}]"));
            Assert.AreEqual(20f, r.shots[0].speed, "a record of shots= sets it too");
            Assert.AreEqual(0.5f, r.shots[1].speed, "the other shot unchanged");
            Assert.Throws<ArgumentException>(() => SimuLeanRecordCommands.RecordShot(recorder: "SpeedRecorder", shot: "Slow", clockSpeed: "-1"),
                                             "a negative speed is refused");
            Assert.IsFalse(SimRecorder.ShotSetsSpeed, "no take running: no shot sets the speed");
        }

        // ── the HUD as the user sees and drives it ───────────────────────────

        [Test]
        public void TheGameViewCaptureAndTheHudCommandsNeedPlayAndSayHow()
        {
            var shot = Assert.Catch<Exception>(() => SimuLeanCommands.ScreenOfForTests(960, 540, "", ""));
            StringAssert.Contains("at=", shot.Message, "out of Play the screen capture says how to get there");
            var hud = Assert.Catch<Exception>(() => SimuLeanHudInteractCommands.HudInteract());
            StringAssert.Contains("needs Play", hud.Message, "the HUD commands too");
            CollectionAssert.AreEqual(new[] { "views", "customize", "kpis", "run", "seed", "help" }, SimHud.MenuNames.ToArray(), "the menus by name");
        }

        [Test]
        public void APictureOfTheGameViewKeepsItsProportions()
        {
            Assert.AreEqual(600, SimuLeanCommands.ScreenHeight(960, 540, new Vector2(1600, 1000)), "16:10: the width asked, the view's height");
            Assert.AreEqual(1920, SimuLeanCommands.ScreenHeight(1080, 540, new Vector2(1080, 1920)), "a tall view");
            Assert.AreEqual(540, SimuLeanCommands.ScreenHeight(960, 540, new Vector2(1920, 1080)), "the same proportions: as asked");
            Assert.AreEqual(540, SimuLeanCommands.ScreenHeight(960, 540, new Vector2(1919, 1080)), "within a pixel: as asked");
            Assert.AreEqual(540, SimuLeanCommands.ScreenHeight(960, 540, Vector2.zero), "a size not known: as asked");
        }

        // ── a tracking shot ──────────────────────────────────────────────────

        [Test]
        public void ATrackingShotFollowsAMemberByNameAndFramesItsStandInBeforehand()
        {
            SimuLeanCommands.Apply(Line("T", "UnitySource", "UnityMultiServer", "UnitySink"));
            var r = Recorder("TrackRecorder");
            var answer = J(SimuLeanRecordCommands.RecordShot(recorder: "TrackRecorder", shot: "Chase", follow: "Robots 3", @object: "T1",
                                                             distance: "6", elevation: "30", azimuth: "90", lookHeight: "0.5", seconds: "6"));
            var sh = r.shots.Single();
            Assert.AreEqual(SimRecorder.ShotFraming.Track, sh.framing, "follow= makes a tracking shot: " + answer);
            Assert.AreEqual("Robots 3", sh.follow);
            Assert.AreEqual("Robots 3", (string)answer["shots"][0]["follow"]);
            Assert.AreEqual("T1", (string)answer["shots"][0]["object"], "its stand-in");
            // out of Play the shot frames its stand-in from the shot's angles
            var expected = SimRecorder.Around(GameObject.Find("T1").transform.position + Vector3.up * 0.5f, 6f, 30f, 90f, r.fieldOfView);
            Assert.Less(Vector3.Distance(expected.position, r.Framing(0, 0f).position), 1e-3f);
            // the run's object is found by its name
            var robot = Box("Robots 3", Away + new Vector3(20f, 0f, 3f), Vector3.one);
            Assert.AreSame(robot.transform, r.TrackedObject(0, sh));
            r.ResetTracking();

            Assert.Throws<ArgumentException>(() => SimuLeanRecordCommands.RecordShot(recorder: "TrackRecorder", shot: "Lost", framing: "track"),
                                             "a tracking shot follows something");
            Assert.Throws<ArgumentException>(() => SimuLeanRecordCommands.RecordShot(recorder: "TrackRecorder", shot: "Pod", follow: "item@Nowhere"),
                                             "item@ names an element");
            var item = J(SimuLeanRecordCommands.RecordShot(recorder: "TrackRecorder", shot: "Pod", follow: "item@T1", distance: "5"));
            Assert.AreEqual(SimRecorder.ShotFraming.Track, r.shots[1].framing, item.ToString());
            Assert.IsNull(r.TrackedObject(1, r.shots[1]), "no item inside out of a run: the stand-in (here the Recorder) is framed");
        }

        // ── many shots in one call ───────────────────────────────────────────

        [Test]
        public void BulkShotsAreAddedChangedAndReplacedAllOrNothing()
        {
            SimuLeanCommands.Apply(Line("B", "UnitySource", "UnityMultiServer", "UnitySink"));
            var r = Recorder("BulkRecorder");
            var added = J(SimuLeanRecordCommands.RecordShot(recorder: "BulkRecorder", shots: Json(
                "[{'shot': 'Overview', 'framing': 'fixed', 'position': [5006, 25, 4975], 'rotation': '45,0,0', 'seconds': 4}," +
                " {'shot': 'Server', 'object': 'B1', 'distance': 8, 'elevation': 30, 'seconds': 5, 'title': 'Server'}]")));
            Assert.AreEqual(2, r.shots.Count, added.ToString());
            Assert.AreEqual(new Vector3(5006, 25, 4975), r.shots[0].position, "an array is a vector too");
            Assert.AreEqual(SimRecorder.ShotFraming.Element, r.shots[1].framing, "an object makes an element shot");
            Assert.IsTrue(r.shots[1].glide, "a shot after the first glides");
            var rows = added["shots"].ToList();
            Assert.AreEqual("Server", (string)rows[1]["shot"]);
            Assert.AreEqual("B1", (string)rows[1]["object"]);
            Assert.AreEqual(4f, (float)rows[1]["start"], 1e-3f);
            Assert.IsNull(rows[0]["title"], "no title, no key");

            SimuLeanRecordCommands.RecordShot(recorder: "BulkRecorder", shots: Json("[{'shot': 'Server', 'distance': 10}, {'shot': 'Sink', 'object': 'B2'}]"));
            Assert.AreEqual(3, r.shots.Count);
            Assert.AreEqual(10f, r.shots[1].distance, "changed by name");
            Assert.AreEqual(30f, r.shots[1].elevation, "its other values kept");
            Assert.AreEqual("Sink", r.shots[2].name, "a new name is added at the end");

            var bad = Assert.Catch<Exception>(() => SimuLeanRecordCommands.RecordShot(recorder: "BulkRecorder", shots: Json(
                "[{'shot': 'Server', 'distance': 20}, {'shot': 'Ghost', 'object': 'Nowhere'}, {'name': 'X'}]")));
            StringAssert.Contains("nothing was changed", bad.Message);
            StringAssert.Contains("shots[1] 'Ghost'", bad.Message, "every bad record is named");
            StringAssert.Contains("the shot's name is 'shot'", bad.Message);
            Assert.AreEqual(10f, r.shots[1].distance, "the valid record before the bad one changed nothing");
            Assert.AreEqual(3, r.shots.Count);

            var replaced = J(SimuLeanRecordCommands.RecordShot(recorder: "BulkRecorder", replace: true,
                                                               shots: Json("[{'shot': 'Only', 'object': 'B1', 'seconds': 6}]")));
            Assert.AreEqual(1, r.shots.Count);
            Assert.AreEqual("Only", r.shots[0].name);
            Assert.IsFalse(r.shots[0].glide, "the first shot of a new list cuts in");
            StringAssert.Contains("3 shots", (string)replaced["replaced"], replaced.ToString());
            Undo.PerformUndo();
            Assert.AreEqual(3, r.shots.Count, "one undo step restores the list");
        }

        [Test]
        public void ReplacingTheListKeepsTheFieldsOfAShotNamedAgain()
        {
            SimuLeanCommands.Apply(Line("K", "UnitySource", "UnityMultiServer", "UnitySink"));
            var r = Recorder("KeepRecorder");
            SimuLeanRecordCommands.RecordShot(recorder: "KeepRecorder", shots: Json(
                "[{'shot': 'Overview', 'framing': 'fixed', 'position': [5006, 25, 4975], 'rotation': '45,0,0', 'seconds': 4}," +
                " {'shot': 'Server', 'object': 'K1', 'distance': 8, 'elevation': 30, 'azimuth': 20, 'seconds': 5, 'title': 'Server'}," +
                " {'shot': 'Sink', 'object': 'K2', 'distance': 6}]"));

            var replaced = J(SimuLeanRecordCommands.RecordShot(recorder: "KeepRecorder", replace: true,
                                                               shots: Json("[{'shot': 'Server', 'seconds': 3}, {'shot': 'Overview'}]")));
            CollectionAssert.AreEqual(new[] { "Server", "Overview" }, r.shots.Select(x => x.name).ToArray(), "the records are the list, in their order");
            var server = r.shots[0];
            Assert.AreEqual(SimRecorder.ShotFraming.Element, server.framing, "the name alone keeps the shot's framing: " + replaced);
            Assert.AreEqual("K1", server.target.name);
            Assert.AreEqual(8f, server.distance, 1e-3f);
            Assert.AreEqual(20f, server.azimuth, 1e-3f);
            Assert.AreEqual("Server", server.title);
            Assert.AreEqual(3f, server.seconds, 1e-3f, "and the field given changes");
            Assert.AreEqual(new Vector3(5006, 25, 4975), r.shots[1].position, "a fixed shot keeps its camera, not one inside the floor");
            StringAssert.Contains("2 named again", (string)replaced["replaced"], replaced.ToString());
        }

        [Test]
        public void ListingTheShotsOfASceneWithoutARecorderAnswersAnEmptyList()
        {
            if (UnityCompat.FindAll<SimRecorder>(true).Any(x => x != null && x.gameObject.scene.IsValid()))
                Assert.Ignore("a scene open in the editor has a Recorder");
            var listed = J(SimuLeanRecordCommands.RecordShot());
            Assert.AreEqual(0, listed["shots"].Count(), listed.ToString());
            StringAssert.Contains("No Recorder in the scene yet", (string)listed["note"]);
            StringAssert.Contains("auto=tour", (string)listed["note"], "how to make the first shots");
            Assert.AreEqual(0, J(SimuLeanRecordCommands.RecordShot(check: true))["shots"].Count(), "the check too");
        }

        [Test]
        public void TheShotListAndTheTakeSayTheOutputFormatAndWarnWhenItIsNotAnMp4()
        {
            SimuLeanCommands.Apply(Line("F", "UnitySource", "UnitySink"));
            var r = Recorder("FormatRecorder");
            var mp4 = J(SimuLeanRecordCommands.RecordShot(recorder: "FormatRecorder", shot: "Source", @object: "F0", distance: "6"));
            StringAssert.StartsWith("Mp4", (string)mp4["format"], mp4.ToString());
            Assert.IsFalse(Strings(mp4["warnings"]).Any(w => w.Contains("output is")), mp4.ToString());

            r.output = SimRecorder.VideoOutput.Frames;
            var frames = J(SimuLeanRecordCommands.RecordShot(recorder: "FormatRecorder"));
            StringAssert.StartsWith("Frames", (string)frames["format"]);
            Assert.IsTrue(Strings(frames["warnings"]).Any(w => w.Contains("output is Frames") && w.Contains("value=Mp4")), frames.ToString());
            var take = RecorderShotCheck.Of(r, 16f / 9f);
            Assert.IsTrue(take.Warnings.Any(w => w.Contains("output is Frames")), "simulean_record_start answers the check's warnings before Play");
            Assert.IsEmpty(take.Blocking, "a warning, never blocking");

            r.output = SimRecorder.VideoOutput.Ffmpeg;
            var ffmpeg = J(SimuLeanRecordCommands.RecordShot(recorder: "FormatRecorder"));
            StringAssert.StartsWith("Ffmpeg", (string)ffmpeg["format"]);
            Assert.IsFalse(Strings(ffmpeg["warnings"]).Any(w => w.Contains("output is")), "ffmpeg makes an MP4 after the take: " + ffmpeg);
        }

        [Test]
        public void AShotEditSaysWhetherTheCaptionPlaceholdersResolve()
        {
            SimuLeanCommands.Apply(Line("P", "UnitySource", "UnitySink"));
            Recorder("CaptionRecorder");
            var ok = J(SimuLeanRecordCommands.RecordShot(recorder: "CaptionRecorder", shot: "Exit", @object: "P1", distance: "6",
                                                         title: "{output:P1} done", subtitle: "at {time}"));
            Assert.AreEqual("placeholders ok (2)", (string)ok["captions"], ok.ToString());
            Assert.IsFalse(ok["shots"].Any(x => x["subtitle"] != null), "no subtitles dumped");
            var bad = J(SimuLeanRecordCommands.RecordShot(recorder: "CaptionRecorder", shot: "Exit", title: "{output:Nobody} done"));
            StringAssert.StartsWith("1 of 2 placeholders do not resolve", (string)bad["captions"], bad.ToString());
            Assert.IsTrue(Strings(bad["problems"]).Any(p => p.Contains("{output:Nobody}")), "each one a problem");
        }

        [Test]
        public void AShotCarriesItsHudAndTheCheckRefusesWhatTheModelDoesNotHave()
        {
            SimuLeanCommands.Apply(Line("H", "UnitySource", "UnityMultiServer", "UnitySink"));
            var r = Recorder("HudRecorder");
            var ok = J(SimuLeanRecordCommands.RecordShot(recorder: "HudRecorder", shot: "Server", @object: "H1", distance: "8",
                                                         hud: "minimal", kpis: "H2.output", charts: "H1.content; H2.output", focus: "H1"));
            var shot = r.shots[0];
            Assert.AreEqual("minimal", shot.hud);
            Assert.AreEqual("H1.content;H2.output", shot.charts, "the list kept tidy");
            Assert.AreEqual("H1", shot.focus);
            Assert.IsFalse(Strings(ok["problems"]).Any(), ok.ToString());
            var row = ok["shots"].First();
            Assert.AreEqual("H2.output", (string)row["kpis"], "the row says the shot's HUD");

            var bad = J(SimuLeanRecordCommands.RecordShot(recorder: "HudRecorder", shot: "Server", kpis: "Nobody.output", focus: "Ghost"));
            var problems = Strings(bad["problems"]);
            Assert.IsTrue(problems.Any(p => p.Contains("kpi") && p.Contains("Nobody")), bad.ToString());
            Assert.IsTrue(problems.Any(p => p.Contains("focus 'Ghost'")), bad.ToString());

            var dashboard = new GameObject("Dashboard").AddComponent<UnityDashboard>();
            var gantt = ScriptableObject.CreateInstance<ChartDefinition>();
            gantt.name = "Pieces";
            gantt.spec.Kind = SimuLean.Results.Charts.ChartKind.JobGantt;
            dashboard.charts.Add(gantt);
            J(SimuLeanRecordCommands.RecordShot(recorder: "HudRecorder", shot: "Server", kpis: "H2.output", charts: "Pieces;Nothing", focus: "H1"));
            var charts = RecorderShotCheck.Of(r, 16f / 9f);
            Assert.IsFalse(charts.Blocking.Any(p => p.Contains("Pieces")), "a chart of the dashboard, by its name: " + string.Join(" | ", charts.Blocking));
            Assert.IsTrue(charts.Blocking.Any(p => p.Contains("Nothing")), string.Join(" | ", charts.Blocking));

            Assert.Throws<ArgumentException>(() => SimuLeanRecordCommands.RecordShot(recorder: "HudRecorder", shot: "Server", hud: "fancy"),
                                             "a hud that names no preset is refused");

            J(SimuLeanRecordCommands.RecordShot(recorder: "HudRecorder", shot: "Server", hud: "none", kpis: "H2.output", focus: "H1"));
            var off = RecorderShotCheck.Of(r, 16f / 9f);
            Assert.IsFalse(off.Blocking.Any(p => p.Contains("Nobody")), "a shot without a HUD does not check its KPIs: " + string.Join(" | ", off.Blocking));
            Assert.IsTrue(off.Warnings.Any(w => w.Contains("HUD is off")), string.Join(" | ", off.Warnings));
        }

        [Test]
        public void AShotSwitchesOptionalViewsForItsDurationAndPutsThemBack()
        {
            SimuLeanCommands.Apply(Line("V", "UnitySource", "UnityMultiServer", "UnitySink"));
            var r = Recorder("ViewsRecorder");
            var heat = Test.Make<UnityCongestionHeatMap>("ShotHeatMap");
            var ok = J(SimuLeanRecordCommands.RecordShot(recorder: "ViewsRecorder", shot: "Traffic", @object: "V1", distance: "8",
                                                         views: "congestion heat map"));
            Assert.AreEqual("congestion heat map", r.shots[0].views, "kept as given, one switch on");
            Assert.AreEqual("congestion heat map", (string)ok["shots"].First()["views"], "the row says the shot's views");
            Assert.Throws<ArgumentException>(() => SimuLeanRecordCommands.RecordShot(recorder: "ViewsRecorder", shot: "Traffic", views: "Nowhere View"),
                                             "a view the scene does not have is refused");
            Assert.Throws<ArgumentException>(() => SimuLeanRecordCommands.RecordShot(recorder: "ViewsRecorder", shot: "Traffic", views: "Congestion Heat Map=maybe"),
                                             "a view is on or off");

            heat.Visible = false;
            var applied = ShotViews.Apply(ShotViews.Parse(r.shots[0].views));
            Assert.IsTrue(heat.Visible, "shown for the shot");
            Assert.AreEqual(1, applied.Count);
            ShotViews.Restore(applied);
            Assert.IsFalse(heat.Visible, "put back after it");

            J(SimuLeanRecordCommands.RecordShot(recorder: "ViewsRecorder", shot: "Traffic", views: "-UnityCongestionHeatMap"));
            Assert.AreEqual("-UnityCongestionHeatMap", r.shots[0].views, "by its type, hidden");
            heat.Visible = true;
            applied = ShotViews.Apply(ShotViews.Parse(r.shots[0].views));
            Assert.IsFalse(heat.Visible);
            ShotViews.Restore(applied);
            Assert.IsTrue(heat.Visible);

            J(SimuLeanRecordCommands.RecordShot(recorder: "ViewsRecorder", shot: "Traffic", views: " "));
            Assert.AreEqual("", r.shots[0].views, "a single space clears them");
        }

        [Test]
        public void AnOrbitGivenWithAnObjectTurnsAndItsSpeedIsCheckedWithTheSecondsItNeeds()
        {
            SimuLeanCommands.Apply(Line("O", "UnitySource", "UnityMultiServer", "UnitySink"));
            var r = Recorder("OrbitRecorder");
            var spin = J(SimuLeanRecordCommands.RecordShot(recorder: "OrbitRecorder", shot: "Spin", @object: "O1", orbit: "360", seconds: "6.5", distance: "10"));
            Assert.AreEqual(SimRecorder.ShotFraming.Orbit, r.shots[0].framing, "orbit= with an object makes an orbit shot: " + spin);
            var turn = Strings(spin["warnings"]).FirstOrDefault(w => w.StartsWith("Spin: the camera turns"));
            Assert.IsNotNull(turn, "360° in 6.5 s is over 30°/s: " + spin);
            StringAssert.IsMatch(@"seconds=12(\.5)? or more for its 360°, or orbit=", turn, "the seconds that bring it within the limit, or the degrees");

            J(SimuLeanRecordCommands.RecordShot(recorder: "OrbitRecorder", shot: "Spin", seconds: "12.5"));
            var calm = RecorderShotCheck.Of(r, 16f / 9f);
            Assert.IsFalse(calm.Warnings.Any(w => w.Contains("turns")), string.Join(" | ", calm.Warnings));

            J(SimuLeanRecordCommands.RecordShot(recorder: "OrbitRecorder", shot: "Still", @object: "O2", distance: "8"));
            J(SimuLeanRecordCommands.RecordShot(recorder: "OrbitRecorder", shot: "Still", orbit: "0"));
            Assert.AreEqual(SimRecorder.ShotFraming.Element, r.shots[1].framing, "orbit=0 does not turn: the element shot stays one");
        }

        [Test]
        public void AGlideOutToAnOverviewIsMeasuredAgainstTheOverviewsFraming()
        {
            SimuLeanCommands.Apply(Line("G", "UnitySource", "UnityMultiServer", "UnitySink"));
            var r = Recorder("GlideRecorder");
            SimuLeanRecordCommands.RecordShot(recorder: "GlideRecorder", shots: Json(
                "[{'shot': 'Close', 'object': 'G1', 'distance': 4, 'elevation': 30, 'azimuth': 0, 'seconds': 3}," +
                " {'shot': 'Overview', 'framing': 'fixed', 'position': [5006, 60, 4950], 'rotation': '50,0,0', 'seconds': 4, 'glide': true}]"));
            var check = RecorderShotCheck.Of(r, 16f / 9f);
            var overview = check.Shots[1];
            Assert.Greater(overview.MoveMetres, 15f, "a long way out");
            Assert.LessOrEqual(overview.Move, RecorderShotCheck.MaxMoveDistancesPerSecond,
                               "measured against the overview's framing, not the close one it leaves: " + string.Join(" | ", check.Warnings));

            J(SimuLeanRecordCommands.RecordShot(recorder: "GlideRecorder", shot: "Overview", seconds: "1"));
            var fast = RecorderShotCheck.Of(r, 16f / 9f);
            var w = fast.Warnings.FirstOrDefault(x => x.StartsWith("Overview: the camera moves"));
            Assert.IsNotNull(w, "a 1 s glide out is still too fast: " + string.Join(" | ", fast.Warnings));
            StringAssert.Contains("seconds=", w, "with the seconds it needs");

            // the other way: from the overview into a 3 m close-up in 4 s (within the limit against the overview's framing), measured against the close framing as it arrives
            SimuLeanRecordCommands.RecordShot(recorder: "GlideRecorder", replace: true, shots: Json(
                "[{'shot': 'Overview'}, {'shot': 'Close', 'distance': 3, 'seconds': 4, 'glide': true, 'glideSeconds': 0}]"));
            Assert.AreEqual("Overview", r.shots[0].name);
            var zoomIn = RecorderShotCheck.Of(r, 16f / 9f);
            Assert.IsTrue(zoomIn.Warnings.Any(x => x.StartsWith("Close: the camera moves")),
                          "a fast glide into a close shot is not diluted by the overview: " + string.Join(" | ", zoomIn.Warnings));
        }

        /// <summary>An extractor that fails on every element it reads, as one would on an element half set up.</summary>
        private sealed class FailingExtractor : SimuLean.Serialization.ElementExtractorBase
        {
            public override string TypeName => "Queue";
            public override void ExtractParameters(SElement element, SimuLean.Serialization.ElementConfig config) { }
            public override void ExtractConnections(SElement element, string elementId,
                                                    System.Collections.Generic.List<SimuLean.Serialization.ConnectionConfig> connections,
                                                    System.Collections.Generic.Dictionary<SElement, string> ids)
                => throw new InvalidOperationException("half set up");
        }

        [Test]
        public void TheTourNamesTheElementsWhoseMaterialInputsCouldNotBeRead()
        {
            SimuLeanCommands.Apply(Line("U", "UnitySource", "UnityQueue", "UnitySink"));
            var registry = SimuLean.Serialization.ElementExtractorRegistry.CreateDefault();
            registry.Register(new FailingExtractor());
            var elements = Enumerable.Range(0, 3).Select(i => GameObject.Find("U" + i)).ToList();
            RecorderTour.TourStages(elements, out _, out var unknown, registry);
            CollectionAssert.Contains(unknown, "U1", "the element whose wiring failed is named, not hidden");
            var plan = new RecorderTour.Plan();
            plan.UnknownInputs.AddRange(unknown);
            StringAssert.StartsWith("material inputs of ", plan.UnknownNote);
            StringAssert.Contains("U1", plan.UnknownNote);
            Assert.IsNull(new RecorderTour.Plan().UnknownNote, "no note when every wiring is read");
        }

        [Test]
        public void AShotFramesSeveralObjectsTogether()
        {
            SimuLeanCommands.Apply(Line("M", "UnitySource", "UnityMultiServer", "UnitySink"));
            var r = Recorder("ManyRecorder");
            var both = J(SimuLeanRecordCommands.RecordShot(recorder: "ManyRecorder", shot: "Both", objects: "M0;M2", elevation: "30", azimuth: "0"));
            var sh = r.shots[0];
            Assert.AreEqual(SimRecorder.ShotFraming.Element, sh.framing, both.ToString());
            Assert.AreEqual("M0", sh.target.name);
            CollectionAssert.AreEqual(new[] { "M2" }, sh.moreTargets.Select(t => t.name).ToArray());
            Assert.AreEqual("M0;M2", (string)both["shots"][0]["object"], "the row names every object");
            var view = ViewCheck.OfShot(r, 0, 16f / 9f);
            Assert.AreEqual(2, view.Targets.Count, "the check reports on all of them");
            Assert.IsTrue(view.Targets.All(t => t.Frame == ViewCheck.Framing.Whole), view.Frames);
            Vector3 middle = (GameObject.Find("M0").transform.position + GameObject.Find("M2").transform.position) / 2f;
            Assert.Less(Mathf.Abs(sh.Anchor.Value.x - middle.x), 1e-3f, "it looks at their middle");

            J(SimuLeanRecordCommands.RecordShot(recorder: "ManyRecorder", shots: Json("[{'shot': 'Pair', 'objects': ['M1', 'M2'], 'distance': 20}]")));
            Assert.AreEqual(20f, r.shots[1].distance, 1e-3f, "a distance given is kept");
            CollectionAssert.AreEqual(new[] { "M2" }, r.shots[1].moreTargets.Select(t => t.name).ToArray(), "a record takes a list");
            J(SimuLeanRecordCommands.RecordShot(recorder: "ManyRecorder", shot: "Both", @object: "M1"));
            Assert.IsEmpty(r.shots[0].moreTargets, "object= frames one object again");
            Assert.Throws<ArgumentException>(() => SimuLeanRecordCommands.RecordShot(recorder: "ManyRecorder", shot: "Both", @object: "M1", objects: "M2"));

            // objects=all: the whole model, every element framed
            J(SimuLeanRecordCommands.RecordShot(recorder: "ManyRecorder", shot: "Whole", objects: "all", elevation: "50", azimuth: "20"));
            var whole = r.shots[2];
            Assert.AreEqual(SimRecorder.ShotFraming.Element, whole.framing);
            CollectionAssert.AreEquivalent(ModelLayout.Elements().Select(e => e.name).ToArray(),
                                           ViewCheck.ShotTargets(whole).Select(o => o.name).ToArray(), "every element of the scene");
            var all = ViewCheck.OfShot(r, 2, 16f / 9f);
            Assert.IsTrue(all.Targets.All(t => t.Frame == ViewCheck.Framing.Whole), all.Frames);
        }

        [Test]
        public void FitLengthensEveryTooFastGlideInOneCall()
        {
            SimuLeanCommands.Apply(Line("Z", "UnitySource", "UnityMultiServer", "UnitySink"));
            var r = Recorder("FitRecorder");
            SimuLeanRecordCommands.RecordShot(recorder: "FitRecorder", shots: Json(
                "[{'shot': 'A', 'object': 'Z0', 'distance': 4, 'elevation': 30, 'azimuth': 0, 'seconds': 3}," +
                " {'shot': 'B', 'object': 'Z2', 'distance': 4, 'elevation': 30, 'azimuth': 0, 'seconds': 3, 'glide': true, 'glideSeconds': 0.4}," +
                " {'shot': 'Spin', 'framing': 'orbit', 'object': 'Z1', 'distance': 6, 'orbit': 180, 'seconds': 3, 'glide': true, 'glideSeconds': 0.5}," +
                " {'shot': 'Top', 'framing': 'fixed', 'position': [5006, 60, 4950], 'rotation': '50,0,0', 'seconds': 0.5, 'glide': true}]"));
            int before = RecorderShotCheck.Of(r, 16f / 9f).Warnings.Count(w => w.Contains("the camera moves") || w.Contains("the camera turns"));
            Assert.GreaterOrEqual(before, 2, "several shots too fast to begin with");

            var fitted = J(SimuLeanRecordCommands.RecordShot(recorder: "FitRecorder", fit: true));
            StringAssert.Contains("lengthened to the speed limits", (string)fitted["fitted"], fitted.ToString());
            StringAssert.Contains("B: seconds 3 →", (string)fitted["fitted"], "what changed, before → after");
            StringAssert.Contains("glideSeconds 0.4 →", (string)fitted["fitted"]);
            var after = RecorderShotCheck.Of(r, 16f / 9f).Warnings;
            Assert.IsFalse(after.Any(w => w.Contains("the camera moves") || w.Contains("the camera turns")), "one call clears them: " + string.Join(" | ", after));

            var again = J(SimuLeanRecordCommands.RecordShot(recorder: "FitRecorder", shot: "B", title: "B", fit: true));
            StringAssert.StartsWith("every glide and orbit already within", (string)again["fitted"], "fit with an edit, nothing left to change");
        }

        // ── the tour ─────────────────────────────────────────────────────────

        [Test]
        public void AutoTourGoesOverviewAreasOrbitOverviewAndFramesEveryElement()
        {
            SimuLeanCommands.Apply(Line("T", "UnitySource", "UnityQueue", "UnityMultiServer", "UnityQueue", "UnityMultiServer", "UnitySink"));
            var r = Recorder("TourRecorder");
            r.shots.Add(new SimRecorder.Shot { name = "Old", framing = SimRecorder.ShotFraming.Fixed, position = Away + Vector3.up * 10f });
            var tour = J(SimuLeanRecordCommands.RecordShot(recorder: "TourRecorder", auto: "tour"));

            var shots = r.shots;
            Assert.GreaterOrEqual(shots.Count, 5, tour.ToString());
            Assert.AreEqual("Overview", shots[0].name);
            Assert.AreEqual(SimRecorder.ShotFraming.Fixed, shots[0].framing);
            Assert.AreEqual("Overview end", shots[shots.Count - 1].name);
            Assert.IsTrue(shots[shots.Count - 1].glide, "back to the overview by a glide");
            var orbit = shots[shots.Count - 2];
            Assert.AreEqual(SimRecorder.ShotFraming.Orbit, orbit.framing);
            Assert.AreEqual("T4", orbit.target.name, "the focus: the most connections, the furthest along the flow before the exit");
            StringAssert.StartsWith("T4", (string)tour["focus"]);
            var areas = shots.Skip(1).Take(shots.Count - 3).ToList();
            Assert.GreaterOrEqual(areas.Count, 2, "a 30 m line is toured in more than one area");
            Assert.IsTrue(areas.All(s => s.framing == SimRecorder.ShotFraming.Element && s.glide && s.name.StartsWith("Area")), tour.ToString());
            Assert.AreEqual("T2", areas[0].title, "areas in flow order, each captioned by its main element (the station before the buffers)");
            Assert.AreEqual("T4", areas[areas.Count - 1].title);
            Assert.AreEqual(30f, r.TotalSeconds, 0.01f, "the default length");
            StringAssert.Contains("1 shot", (string)tour["replaced"], "the shots it replaced are said");
            StringAssert.StartsWith("Overview → Area 1 (", (string)tour["tour"]);

            // every element whole in the overview and in one of the area shots at least
            float aspect = (float)r.width / r.height;
            var elements = Enumerable.Range(0, 6).Select(i => GameObject.Find("T" + i)).ToList();
            var overview = ViewCheck.Check(r.Framing(0, 0f), aspect, elements, true, rays: false);
            Assert.AreEqual(6, overview.WholeInFrame, overview.Frames);
            foreach (var e in elements)
                Assert.IsTrue(Enumerable.Range(1, areas.Count).Any(i =>
                        ViewCheck.Check(r.Framing(i, 0f), aspect, new[] { e }, true, rays: false).Targets[0].Frame == ViewCheck.Framing.Whole),
                    e.name + " is framed whole by an area shot");

            var shorter = J(SimuLeanRecordCommands.RecordShot(recorder: "TourRecorder", auto: "tour", seconds: "12", focus: "T2"));
            Assert.AreEqual(12f, r.TotalSeconds, 0.01f);
            Assert.AreEqual("T2", r.shots[r.shots.Count - 2].target.name, "a named focus: " + shorter);
        }

        // ── the shot check ───────────────────────────────────────────────────

        // a target 1 m high with a wall 4 m in front of it (−Z), a box 200 m away, and a recorder whose shots look at them
        private SimRecorder CheckScene(string recorder)
        {
            Box("CheckTarget", Away + new Vector3(0f, 0.5f, 0f), Vector3.one);
            Box("CheckWall", Away + new Vector3(0f, 2f, -4f), new Vector3(6f, 4f, 0.3f));
            Box("FarBox", Away + new Vector3(200f, 0.5f, 0f), Vector3.one);
            var r = Recorder(recorder);
            SimuLeanRecordCommands.RecordShot(recorder: recorder, shots: Json(
                "[{'shot': 'Behind wall', 'object': 'CheckTarget', 'distance': 10, 'elevation': 5, 'azimuth': 0, 'lookHeight': 0, 'seconds': 3}," +
                " {'shot': 'Dash', 'object': 'FarBox', 'distance': 10, 'elevation': 30, 'seconds': 2, 'glide': true, 'glideSeconds': 1," +
                "  'title': '{content:Nowhere} parts {bogus}'}]"));
            return r;
        }

        [Test]
        public void TheShotCheckFlagsAHiddenTargetAFastGlideAndAnUnresolvedPlaceholder()
        {
            CheckScene("CheckRecorder");
            var check = J(SimuLeanRecordCommands.RecordShot(recorder: "CheckRecorder", check: true));
            var problems = Strings(check["problems"]);
            var warnings = Strings(check["warnings"]);
            Assert.IsTrue(problems.Any(p => p.StartsWith("Behind wall: CheckTarget: hidden by CheckWall")), check.ToString());
            Assert.IsTrue(problems.Any(p => p.StartsWith("Dash: title {content:Nowhere}: no element 'Nowhere'")), check.ToString());
            Assert.IsTrue(problems.Any(p => p.Contains("{bogus} is not a placeholder")), check.ToString());
            Assert.IsTrue(warnings.Any(p => p.StartsWith("Dash: the camera moves") && p.Contains("framed distances/s")), check.ToString());
            Assert.IsNull(check["shots"], "only the check, without detail=full");

            var listed = J(SimuLeanRecordCommands.RecordShot(recorder: "CheckRecorder"));
            Assert.AreEqual(problems.Length, Strings(listed["problems"]).Length, "the list leads with the same problems");
            Assert.AreEqual(2, listed["shots"].Count());
        }

        [Test]
        public void AHiddenNamedTargetBlocksAHiddenElementOfAModelViewOnlyWarns()
        {
            var target = Box("Severity", Away + new Vector3(0f, 0.5f, 0f), Vector3.one);
            Box("SeverityWall", Away + new Vector3(0f, 2f, -4f), new Vector3(6f, 4f, 0.3f));
            var eye = Away + new Vector3(0f, 1.5f, -10f);
            var pose = new SimRecorder.CameraPose(eye, Quaternion.LookRotation(target.transform.position - eye), 40f);
            var named = ViewCheck.Check(pose, 16f / 9f, new[] { target }, true);
            var hidden = named.Issues.Single(p => p.Kind == ViewCheck.ProblemKind.Hidden);
            Assert.IsTrue(hidden.Blocking, hidden.Text);
            CollectionAssert.AreEqual(named.Problems, named.Issues.Select(p => p.Text).ToList(), "the sentences are the same");
            CollectionAssert.Contains(named.Blocking, hidden.Text);
            var view = ViewCheck.Check(pose, 16f / 9f, new[] { target }, false);
            Assert.IsFalse(view.Issues.Single(p => p.Kind == ViewCheck.ProblemKind.Hidden).Blocking, "in a view of the model it only warns");
            Assert.IsEmpty(view.Blocking);
        }

        [Test]
        public void RecordStartRefusesABlockingShotProblemWithoutForce()
        {
            CheckScene("StartRecorder");
            try
            {
                var refused = Assert.Catch<Exception>(() => SimuLeanRecordCommands.RecordStart(recorder: "StartRecorder"));
                StringAssert.Contains("not started", refused.Message);
                StringAssert.Contains("hidden by CheckWall", refused.Message);
                StringAssert.Contains("force=true", refused.Message);
                Assert.IsFalse(EditorApplication.isPlayingOrWillChangePlaymode, "Play was not entered");
            }
            finally
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) EditorApplication.isPlaying = false;
            }
        }
    }
}
