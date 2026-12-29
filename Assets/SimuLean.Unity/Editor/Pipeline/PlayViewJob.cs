using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// <c>simulean_capture at=</c>: a picture or a check of the views at a model time, or a check over a span of the run,
    /// without driving the clock through <c>eval</c>. It enters Play when needed (as <c>simulean_record_start</c> does,
    /// returning at once) — the scene's clock held so the job starts the run itself, its Recorders off, both given back
    /// after Play —, drives the run to the moment with the Recorder's approach (<see cref="ClockApproach"/>), pauses it there
    /// and lets the views settle, then renders the capture or answers the view check (<see cref="ViewStateCheck"/>); with
    /// <c>until=</c> it samples the views every <c>every</c> of model time and answers the anomalies with when and where.
    /// The job's request, its status and what it changed for its Play live in <see cref="SessionState"/> (they survive the
    /// domain reloads of entering and leaving Play); the status is kept in memory and written there on a change of state
    /// or every <see cref="PersistEvery"/> s, and read by <c>simulean_capture wait=</c>. The run's model is never changed:
    /// only the clock's speed and pause.
    /// </summary>
    [InitializeOnLoad]
    internal static class PlayViewJob
    {
        private const string RequestKey = "SimuLean.ViewJob.Request", StatusKey = "SimuLean.ViewJob.Status",
                             PlayKey = "SimuLean.ViewJob.Play";

        /// <summary>The most samples a span check takes.</summary>
        public const int MaxSamples = 200;
        /// <summary>The samples a span check takes when <c>every</c> is not given (plus the first).</summary>
        public const int DefaultSamples = 20;
        /// <summary>Real seconds between two samples of a span (the run's speed is the sample step over this).</summary>
        public const float SampleSeconds = 0.25f;
        /// <summary>Frames and real seconds the views get, the run paused at the moment, before they are read.</summary>
        private const int SettleFrames = 3;
        private const float SettleSeconds = 0.3f;
        /// <summary>Real seconds to wait for the scene's clock after Play started.</summary>
        private const float ClockTimeout = 10f;
        /// <summary>Real seconds between two writes of the status while it only progresses.</summary>
        private const double PersistEvery = 0.25;
        /// <summary>A cancel before Play was entered leaves Play as soon as it is entered, within this many real seconds.</summary>
        private const double ExitOnEnterWithin = 60;

        [Serializable]
        internal class Request
        {
            public string kind = "picture";     // picture | check | span
            public double at, until = -1, every;
            public bool exitPlay = true, enteredPlay;
            public string objects = "", shot = "", view = "", path = "", connections = "", size = "", detail = "", views = "";
            public float elevation = 40, azimuth = 30, distance, fov = 40;
            public int width = 960, height = 540, samples;
        }

        [Serializable]
        private class JobStatus
        {
            public string status = "none", kind = "", error = "", answer = "", scene = "", paused = "";
            /// <summary>The model's time unit (s, min, h…): what at, until and now count in.</summary>
            public string unit = "";
            public double at, until = -1, now = double.NaN;
            public int samples, totalSamples;
            /// <summary>The job entered Play (it leaves it); Play is still on after it (cancel leaves it); its Play is
            /// being left (a new job waits for that).</summary>
            public bool enteredPlay, holdsPlay, leaving;
        }

        /// <summary>What a job changed in the open scene for its Play, given back when Play ends: the clock's auto start
        /// (off: the job starts the run itself, held before its first frame) and the Recorders it switched off (no take
        /// starts with the job's Play); a cancel before Play was entered leaves it as soon as it is.</summary>
        [Serializable]
        private class PlayChanges
        {
            public string clock = "";
            public bool autoStart, clockChanged;
            public List<string> recorders = new List<string>();
            public long exitOnEnter;   // DateTime ticks of the cancel; 0 = none
        }

        // the job in this Play session (rebuilt from the request after the domain reload of entering Play)
        private static Request req;
        private static ClockApproach approach;
        private enum Phase { Approach, Settle, Span }
        private static Phase phase;
        private static int settleFrames, playFrames, sampledFrame = -2;
        private static double settleUntil, playSince, nextSample, spanStalledSince = double.NaN, spanLast = double.NaN,
                              pausedSince = double.NaN;
        private static Span span;
        // the clock listened to, and what it said of a run that failed
        private static UnitySimClock heard;
        private static string runFailure;
        // the status in memory (written to SessionState on a change of state, else every PersistEvery)
        private static JobStatus cached;
        private static double persistedAt = double.NegativeInfinity;

        static PlayViewJob()
        {
            EditorApplication.update += Tick;
            EditorApplication.playModeStateChanged += OnPlayMode;
        }

        // ── starting ─────────────────────────────────────────────────────────

        /// <summary>The model time of <paramref name="text"/>: a number, or a date of the scene clock's calendar.</summary>
        internal static double TimeOf(string text, UnitySimClock clock, string argument)
        {
            text = (text ?? "").Trim();
            if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double t)) return t;
            if (SimCalendar.TryParseDate(text, out DateTime d)) return clock.CreateCalendar().ToSimTime(d);
            throw new ArgumentException($"{argument}: '{text}' is neither a model time (a number) nor a date (2026-03-02 08:00).");
        }

        /// <summary>The Simulation Clock of the active scene (the one Play runs), or null when it has none.</summary>
        private static UnitySimClock ActiveSceneClock()
        {
            var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
            foreach (var c in UnityCompat.FindAll<UnitySimClock>())
                if (c != null && c.gameObject.scene == active) return c;
            return null;
        }

        /// <summary>Checks the arguments and starts the job: enters Play (returning at once) or, in Play, drives the run from
        /// where it is. <paramref name="until"/> empty = one moment (a picture, or with <paramref name="check"/> the view
        /// check); given = a check every <paramref name="every"/> from <paramref name="at"/> to it.</summary>
        internal static object Start(string at, string until, double every, bool check, bool exitPlay, string objects, float elevation,
                                     float azimuth, float distance, float fov, string shot, int width, int height, string path,
                                     string connections, string size, string detail, string view = "", string views = "")
        {
            if (SimuLeanCommands.CaptureViews(views).Count > 0 && (check || !string.IsNullOrWhiteSpace(until)))
                throw new ArgumentException("views: for a picture (a check renders nothing).");
            // the active scene's clock first: Instance is cached and, with several scenes open, can be another scene's clock —
            // its horizon then checked 'at' and Play was entered for the wrong model
            var clock = ActiveSceneClock() ?? UnitySimClock.Instance;
            if (clock == null) throw new InvalidOperationException("at: the scene has no Simulation Clock (SimuLean ▸ Set Up Scene adds one).");
            var r = new Request
            {
                at = TimeOf(at, clock, "at"), exitPlay = exitPlay, objects = objects ?? "", shot = shot ?? "", view = view ?? "", path = path ?? "",
                connections = connections ?? "", size = size ?? "", detail = detail ?? "", views = views ?? "", elevation = elevation, azimuth = azimuth,
                distance = distance, fov = fov, width = width, height = height,
            };
            string unit = SimuLean.Results.ResultMetrics.TimeUnitName(clock.TimeUnitSeconds);
            if (r.at < 0) throw new ArgumentException($"at: {r.at} is before the run's start (t = 0).");
            if (r.at > clock.MaxTime)
                throw new ArgumentException($"at: t = {r.at:0.###} {unit} is after the end of the run (t = {clock.MaxTime:0.###} {unit}; the model counts in {unit}).");
            bool span = !string.IsNullOrWhiteSpace(until);
            if (span)
            {
                r.until = TimeOf(until, clock, "until");
                if (r.until <= r.at) throw new ArgumentException($"until: t = {r.until:0.###} is not after at (t = {r.at:0.###}).");
                if (r.until > clock.MaxTime) throw new ArgumentException($"until: t = {r.until:0.###} is after the end of the run (t = {clock.MaxTime:0.###}).");
                if (every < 0 || double.IsNaN(every)) throw new ArgumentException($"every: {every} is not a model time step (0 = the span in {DefaultSamples} steps).");
                r.every = every > 0 ? every : (r.until - r.at) / DefaultSamples;
                r.samples = (int)Math.Floor((r.until - r.at) / r.every + 1e-9) + 1;
                if (r.samples > MaxSamples)
                    throw new ArgumentException($"every: {r.every:0.###} takes {r.samples} samples from at to until (at most {MaxSamples}): " +
                                                $"a step of {(r.until - r.at) / (MaxSamples - 1):0.###} or more.");
                if (!string.IsNullOrWhiteSpace(shot) || !string.IsNullOrWhiteSpace(view))
                    throw new ArgumentException("shot / view: a check over a span renders nothing (until= checks the views; no shot or view).");
                r.kind = "span";
            }
            else
            {
                if (every != 0) throw new ArgumentException("every: only with until= (the step of a check over a span).");
                r.kind = check ? "check" : "picture";
            }
            // the objects named, now — not once the run is there
            var names = SimuLeanCommands.IsAllObjects(objects) ? new List<string>() : SimuLeanCommands.NameList(objects);
            if (r.kind == "picture")
            {
                foreach (var n in names) SimuLeanCommands.FindObject(n);
                SimuLeanCommands.PictureSize(size, width, height);
                if (!SimuLeanCommands.HasGraphicsDevice)
                    throw new InvalidOperationException("No graphics device: this editor runs without one (-nographics), so nothing can be rendered (check=true needs none).");
            }
            else ViewStateCheck.CheckNames(names, ViewStateCheck.SceneNames(), "in the scene");

            var going = Load();
            if (Going(going.status)) throw new InvalidOperationException($"A view job is {going.status} (simulean_capture wait=50 for its answer, cancel=true to stop it).");
            if (going.leaving && (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode))
                throw new InvalidOperationException("The last view job is leaving Play: try again in a moment.");
            if (SimRecorder.Current != null && !SimRecorder.Current.Done && EditorApplication.isPlaying)
                throw new InvalidOperationException("A Recorder take is going on: wait for it (simulean_record_status) or stop it first.");
            if (EditorApplication.isPlaying)
            {
                var sim = UnitySimClock.Instance;
                double now = sim != null && sim.clock != null ? sim.clock.GetSimulationTime() : 0;
                if (sim != null && sim.SimStarted && now > r.at + ClockApproach.Tolerance)
                    throw new InvalidOperationException($"at: the run is already at t = {now:0.###}, past t = {r.at:0.###}: ask for a later time, " +
                                                        "or stop Play (simulean_capture cancel=true when a view job holds it) to start a new run.");
                if (sim != null && sim.SimStarted && !sim.SimOn)
                    throw new InvalidOperationException("The run in Play has ended: stop Play to start a new one.");
                r.enteredPlay = going.holdsPlay && going.enteredPlay;   // a run this job's Play kept paused: still ours to leave
            }
            else
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("The editor is entering or leaving Play: try again in a moment.");
                if (EditorApplication.isCompiling) throw new InvalidOperationException("Unity is compiling: try again once it is idle.");
                if (EditorUtility.scriptCompilationFailed) throw new InvalidOperationException("The scripts have compile errors: fix them first.");
                r.enteredPlay = true;
            }
            SessionState.SetString(RequestKey, JsonUtility.ToJson(r));
            var status = new JobStatus
            {
                status = EditorApplication.isPlaying ? "approaching" : "starting", kind = r.kind, at = r.at, until = r.until,
                totalSamples = r.kind == "span" ? r.samples : 0, enteredPlay = r.enteredPlay, scene = clock.gameObject.scene.name, unit = unit,
            };
            Save(status);
            ResetSession();
            if (!EditorApplication.isPlaying)
            {
                HoldForPlay(clock);
                EditorApplication.isPlaying = true;
            }
            return Compact(status);
        }

        // For the job's Play, in memory only (the scene is not marked modified; given back when Play ends): the clock does
        // not start the run by itself — the job starts it, its speed held, so the run's first frame does not run past a
        // small 'at' — and the enabled Recorders are off, so no take starts unasked.
        private static void HoldForPlay(UnitySimClock clock)
        {
            var changes = new PlayChanges { clock = clock.name, autoStart = clock.AutoStartOnPlay, clockChanged = clock.AutoStartOnPlay };
            clock.AutoStartOnPlay = false;
            foreach (var rec in UnityCompat.FindAll<SimRecorder>(true))
                if (rec != null && rec.enabled && rec.gameObject.scene.IsValid())
                {
                    rec.enabled = false;
                    changes.recorders.Add(rec.name);
                }
            SessionState.SetString(PlayKey, JsonUtility.ToJson(changes));
        }

        // What HoldForPlay changed, given back (when Play has ended, or never came).
        private static void GiveBack()
        {
            string json = SessionState.GetString(PlayKey, "");
            if (string.IsNullOrEmpty(json)) return;
            SessionState.EraseString(PlayKey);
            var changes = JsonUtility.FromJson<PlayChanges>(json);
            if (changes.clockChanged)
                foreach (var c in UnityCompat.FindAll<UnitySimClock>(true))
                    if (c != null && c.name == changes.clock) c.AutoStartOnPlay = changes.autoStart;
            foreach (var rec in UnityCompat.FindAll<SimRecorder>(true))
                if (rec != null && changes.recorders.Contains(rec.name) && rec.gameObject.scene.IsValid()) rec.enabled = true;
        }

        // ── the status ───────────────────────────────────────────────────────

        private static bool Going(string status) => status == "starting" || status == "approaching" || status == "running";

        /// <summary>The job now, compact: while going its state, the moment asked and the run's time (a span: samples done
        /// of all); finished, its answer (the picture or the check) or its error.</summary>
        internal static object Status() => Compact(Load());

        /// <summary>Stops the job (the clock's speed given back) and leaves Play when the job entered it — or, cancelled
        /// before Play was entered, as soon as it is; the status after.</summary>
        internal static object Cancel()
        {
            var s = Load();
            bool going = Going(s.status), entering = s.status == "starting" && !EditorApplication.isPlaying;
            if (going)
            {
                RestoreClock(pause: false);
                s.status = "stopped";
                s.error = "cancelled";
                SessionState.EraseString(RequestKey);
                req = null;
            }
            bool leave = EditorApplication.isPlaying && s.enteredPlay && (going || s.holdsPlay);
            s.holdsPlay = false;
            s.leaving = leave;
            Save(s);
            if (entering)
            {
                // Play was asked for but not entered yet: it is left as soon as it is entered (or, if it never comes, what
                // the job changed is given back)
                string json = SessionState.GetString(PlayKey, "");
                var changes = string.IsNullOrEmpty(json) ? new PlayChanges() : JsonUtility.FromJson<PlayChanges>(json);
                changes.exitOnEnter = DateTime.UtcNow.Ticks;
                SessionState.SetString(PlayKey, JsonUtility.ToJson(changes));
                EditorApplication.delayCall += () =>
                {
                    if (!EditorApplication.isPlaying && !EditorApplication.isPlayingOrWillChangePlaymode) GiveBack();
                };
            }
            if (leave) EditorApplication.isPlaying = false;
            var answer = Compact(s);
            if (leave || entering) answer["play"] = entering ? "left as soon as it is entered" : "left";
            else if (!going) answer["note"] = "no view job was going on" + (EditorApplication.isPlaying ? " (Play was not entered by one: left as it is)" : "");
            return answer;
        }

        private static Dictionary<string, object> Compact(JobStatus s)
        {
            var o = new Dictionary<string, object> { ["status"] = s.status };
            if (s.status == "none") return o;
            o["kind"] = s.kind;
            o["at"] = Math.Round(s.at, 6);
            if (s.until >= 0) o["until"] = Math.Round(s.until, 6);
            if (!string.IsNullOrEmpty(s.unit)) o["unit"] = s.unit + " (the model's time unit: at, until and now count in it)";
            if (s.status == "starting")
                o["note"] = "Play is starting: the editor answers no call until it has loaded, so one may fail with a connection error (HTTP 400, socket hang up). Repeat it: the job goes on.";
            if (Going(s.status))
            {
                if (!double.IsNaN(s.now)) o["now"] = Math.Round(s.now, 3);
                if (s.kind == "span") o["samples"] = $"{s.samples} of {s.totalSamples}";
                if (!string.IsNullOrEmpty(s.paused)) o["paused"] = s.paused;
                return o;
            }
            if (!string.IsNullOrEmpty(s.error)) o["error"] = s.error;
            if (!string.IsNullOrEmpty(s.answer))
                foreach (var kv in JObject.Parse(s.answer)) o[kv.Key] = kv.Value;
            if (s.holdsPlay && EditorApplication.isPlaying)
            {
                var sim = UnitySimClock.Instance;
                o["play"] = sim != null && sim.SimPaused
                    ? "the run is paused at this moment (simulean_model section=view reads it; simulean_capture cancel=true leaves Play)"
                    : "Play is still on (simulean_capture cancel=true leaves it)";
            }
            else if (s.leaving && EditorApplication.isPlaying) o["play"] = "leaving";
            return o;
        }

        private static JobStatus Load()
        {
            if (cached != null) return cached;
            string json = SessionState.GetString(StatusKey, "");
            cached = string.IsNullOrEmpty(json) ? new JobStatus() : JsonUtility.FromJson<JobStatus>(json);
            return cached;
        }

        // the status kept; written to SessionState at once (a change of state) or when it is due (progress only)
        private static void Save(JobStatus s, bool now = true)
        {
            cached = s;
            if (!now && EditorApplication.timeSinceStartup - persistedAt < PersistEvery) return;
            SessionState.SetString(StatusKey, JsonUtility.ToJson(s));
            persistedAt = EditorApplication.timeSinceStartup;
        }

        // ── the loop (in Play) ───────────────────────────────────────────────

        private static void ResetSession()
        {
            req = null;
            approach = null;
            span = null;
            phase = Phase.Approach;
            settleFrames = playFrames = 0;
            sampledFrame = -2;
            spanStalledSince = spanLast = pausedSince = double.NaN;
            if (heard != null) heard.SimEvents.OnSimFailed -= RunFailed;
            heard = null;
            runFailure = null;
        }

        private static void RunFailed(string problem) => runFailure = problem;

        private static void Tick()
        {
            if (!EditorApplication.isPlaying) return;
            if (req == null)
            {
                string json = SessionState.GetString(RequestKey, "");
                if (string.IsNullOrEmpty(json)) return;
                req = JsonUtility.FromJson<Request>(json);
                approach = new ClockApproach();
                phase = Phase.Approach;
                playSince = EditorApplication.timeSinceStartup;
                nextSample = req.at;
                span = req.kind == "span" ? new Span() : null;
            }
            // the editor's own Pause button stops the frames: said in the status, given up as a stalled run is
            if (EditorApplication.isPaused)
            {
                double t = EditorApplication.timeSinceStartup;
                if (double.IsNaN(pausedSince)) pausedSince = t;
                var s = Load();
                if (string.IsNullOrEmpty(s.paused)) { s.paused = "the editor is paused (its Pause button): the job waits"; Save(s); }
                if (t - pausedSince > ClockApproach.Timeout)
                    Finish("failed", null, $"the editor stayed paused (its Pause button) for {ClockApproach.Timeout:0} s.");
                return;
            }
            if (!double.IsNaN(pausedSince))
            {
                pausedSince = double.NaN;
                playSince = EditorApplication.timeSinceStartup;
                var s = Load();
                s.paused = "";
                Save(s);
            }
            try { Step(); }
            catch (Exception e) { Finish("failed", null, e.Message); }
        }

        private static void Step()
        {
            var sim = UnitySimClock.Instance;
            if (sim == null || sim.clock == null)
            {
                if (EditorApplication.timeSinceStartup - playSince > ClockTimeout) Finish("failed", null, "no Simulation Clock started in Play.");
                return;
            }
            if (heard != sim)
            {
                if (heard != null) heard.SimEvents.OnSimFailed -= RunFailed;
                heard = sim;
                sim.SimEvents.OnSimFailed += RunFailed;
            }
            // told at once, with the clock's reason: starting it again would fail the same way until the time is up
            if (runFailure != null && phase == Phase.Approach) { Finish("failed", null, runFailure); return; }
            if (!sim.SimStarted)
            {
                // the job starts the run itself (the clock's auto start is off for its Play, or the scene's clock does not
                // start on Play — an Experimenter's), its speed held so the first frame does not pass a small 'at'
                if (!sim.SimOn && ++playFrames > 1)
                {
                    approach.Save(sim);
                    sim.RunAsFastAsPossible = false;
                    if (sim.FrameBudgetMs <= 0) sim.FrameBudgetMs = 40f;
                    sim.TimeScale = 1e-6;
                    sim.RunSimulation();
                }
                if (EditorApplication.timeSinceStartup - playSince > ClockTimeout + ClockApproach.Timeout)
                    Finish("failed", null, "the run did not start in Play, and the clock gave no reason: simulean_validate checks the model.");
                return;
            }
            double now = sim.clock.GetSimulationTime();
            var s = Load();
            switch (phase)
            {
                case Phase.Approach:
                {
                    // the editor ticks before the clock's frame: a ramp, not a speed set every frame
                    var step = approach.Toward(sim, req.at, "the time asked", Time.unscaledDeltaTime, ramp: true);
                    if (step == ClockApproach.Step.Failed) { Finish("failed", null, approach.Error); return; }
                    if (step == ClockApproach.Step.Going)
                    {
                        if (sim.SimPaused) sim.ResumeSim();   // a run left paused (by a job before): on again, at the approach's speed
                        if (s.status != "approaching") { s.status = "approaching"; s.now = now; Save(s); }
                        else { s.now = now; Save(s, false); }
                        return;
                    }
                    sim.PauseSim();
                    approach.Restore(sim);
                    phase = Phase.Settle;
                    settleFrames = 0;
                    settleUntil = EditorApplication.timeSinceStartup + SettleSeconds;
                    return;
                }
                case Phase.Settle:
                {
                    if (++settleFrames < SettleFrames || EditorApplication.timeSinceStartup < settleUntil) return;
                    string late = Overshoot(now);
                    if (req.kind == "picture") { Finish("completed", WithNote(Picture(), late), null); return; }
                    if (req.kind == "check") { Finish("completed", WithNote(CheckNow(), late), null); return; }
                    if (late != null) span.Notes.Add(late);
                    sampledFrame = Time.frameCount;
                    Sample();
                    nextSample = req.at + req.every;
                    if (SpanDone(now)) { Finish("completed", span.Answer(req), null); return; }
                    sim.ResumeSim();
                    approach.Resume();
                    approach.Drive(sim, req.every / SampleSeconds);
                    phase = Phase.Span;
                    s.status = "running"; s.now = now; s.samples = span.Samples; Save(s);
                    return;
                }
                default:
                {
                    bool ended = !sim.SimOn;
                    // the frame rate over the span: this frame's time, unless the frame before it took a sample
                    if (Time.frameCount != sampledFrame + 1) span.Frames.Frame(Time.unscaledDeltaTime, Time.frameCount);
                    // the people's drawn moves, once a frame (jumps)
                    if (Time.frameCount != span.PeopleFrame) { span.PeopleFrame = Time.frameCount; span.People.Frame(now * sim.TimeUnitSeconds); }
                    span.Frames.Width = Screen.width;
                    span.Frames.Height = Screen.height;
                    // the sample due first, then the end: a span ending at the run's end keeps its last sample
                    if (now + ClockApproach.Tolerance >= nextSample)
                    {
                        sampledFrame = Time.frameCount;
                        Sample();
                        while (nextSample <= now + ClockApproach.Tolerance) nextSample += req.every;   // a long frame: no catching up
                    }
                    bool done = SpanDone(now);
                    if (done || ended)
                    {
                        if (!done) span.Notes.Add($"the run ended at t = {now:0.###}, before until");
                        RestoreClock(pause: !ended);
                        Finish("completed", span.Answer(req), null);
                        return;
                    }
                    // a run that stops advancing (paused by hand) ends the check with what it has
                    if (double.IsNaN(spanLast) || now > spanLast) { spanLast = now; spanStalledSince = EditorApplication.timeSinceStartup; }
                    else if (EditorApplication.timeSinceStartup - spanStalledSince > ClockApproach.Timeout)
                    {
                        span.Notes.Add($"the run stopped advancing at t = {now:0.###}");
                        RestoreClock(pause: true);
                        Finish("completed", span.Answer(req), null);
                        return;
                    }
                    s.now = now; s.samples = span.Samples; Save(s, false);
                    return;
                }
            }
        }

        private static bool SpanDone(double now)
            => span.Samples >= req.samples || nextSample > req.until + ClockApproach.Tolerance || now >= req.until - ClockApproach.Tolerance;

        // the run reached the moment later than asked: said, with why
        private static string Overshoot(double now)
        {
            if (now <= req.at + ClockApproach.Tolerance) return null;
            // a run the job started is held before its first frame: only a long frame passes the moment; a run already
            // going in Play moved at its own speed until the job took the clock
            string why = req.enteredPlay ? "a long frame went past it"
                                         : "the run in Play was already moving at its own speed and its frame went past it";
            return $"the run reached t = {now:0.###}, past at = {req.at:0.###} ({why}): what is answered is at the time reached.";
        }

        private static object WithNote(object answer, string note)
        {
            if (note == null || !(answer is Dictionary<string, object> d)) return answer;
            var withNote = new Dictionary<string, object>();
            foreach (var kv in d) withNote[kv.Key] = kv.Value;
            withNote["note"] = note;
            return withNote;
        }

        // the clock's speed back (the run paused at the moment when asked)
        private static void RestoreClock(bool pause)
        {
            var sim = UnitySimClock.Instance;
            if (sim == null) return;
            if (pause) sim.PauseSim();
            approach?.Restore(sim);
        }

        private static void Sample()
        {
            var sim = UnitySimClock.Instance;
            span.Take(ViewStateCheck.Of(), Only(req.objects), sim != null ? sim.gameObject.scene : (UnityEngine.SceneManagement.Scene?)null);
        }

        private static HashSet<string> Only(string objects)
        {
            var named = SimuLeanCommands.IsAllObjects(objects) ? new List<string>() : SimuLeanCommands.NameList(objects);
            return named.Count == 0 ? null : new HashSet<string>(named);
        }

        private static object CheckNow()
        {
            var snap = ViewStateCheck.Of();
            bool full = string.Equals(req.detail?.Trim(), "full", StringComparison.OrdinalIgnoreCase);
            var answer = ViewStateCheck.Answer(snap, Only(req.objects), "", full);
            // the people figures at this moment (no jumps: one moment has no motion)
            var people = new PeopleViewCheck.Tally();
            var sim = UnitySimClock.Instance;
            people.Take(snap, Only(req.objects), sim != null ? sim.gameObject.scene : (UnityEngine.SceneManagement.Scene?)null);
            if (people.MostPeople > 0 || people.MostHidden > 0) answer["people"] = people.Answer(full);
            return answer;
        }

        // the capture at the moment, with the view check's problems after the framing's
        private static object Picture()
        {
            var shot = SimuLeanCommands.CaptureOf(req.objects, req.elevation, req.azimuth, req.distance, req.fov, req.shot, req.width, req.height,
                                                 req.path, req.connections, req.size, false, req.detail, req.view, req.views);
            var answer = shot as Dictionary<string, object> ?? new Dictionary<string, object> { ["capture"] = shot };
            var snap = ViewStateCheck.Of();
            var problems = ViewStateCheck.Check(snap);
            var all = new List<object>();
            if (answer.TryGetValue("problems", out var framing) && framing is IEnumerable<string> texts) all.AddRange(texts);
            all.AddRange(problems.Take(ViewStateCheck.ProblemsShown).Select(p => (object)p.Text));
            if (problems.Count > ViewStateCheck.ProblemsShown) all.Add($"… {problems.Count - ViewStateCheck.ProblemsShown} more view problems: check=true lists them.");
            var ordered = new Dictionary<string, object> { ["view"] = ViewStateCheck.Summary(snap, problems) };
            if (all.Count > 0) ordered["problems"] = all;
            foreach (var kv in answer) if (kv.Key != "problems") ordered[kv.Key] = kv.Value;
            return ordered;
        }

        private static void Finish(string status, object answer, string error)
        {
            var r = req;
            var s = Load();
            s.status = status;
            s.error = error ?? "";
            s.paused = "";
            s.answer = answer != null ? JsonConvert.SerializeObject(answer) : "";
            if (span != null) s.samples = span.Samples;
            var sim = UnitySimClock.Instance;
            if (sim != null && sim.clock != null) s.now = sim.clock.GetSimulationTime();
            if (status != "completed") RestoreClock(pause: false);
            bool leave = r != null && r.exitPlay && r.enteredPlay;
            s.holdsPlay = !leave && EditorApplication.isPlaying;
            s.leaving = leave && EditorApplication.isPlaying;
            Save(s);
            SessionState.EraseString(RequestKey);
            ResetSession();
            if (answer != null && answer is Dictionary<string, object> d && d.TryGetValue("path", out var p) && p is string png) SimuLeanCommands.AgentWrote(png);
            if (leave) EditorApplication.delayCall += () => { if (EditorApplication.isPlaying) EditorApplication.isPlaying = false; };
        }

        private static void OnPlayMode(PlayModeStateChange change)
        {
            switch (change)
            {
                case PlayModeStateChange.EnteredPlayMode:
                {
                    // a job cancelled before its Play was entered: leave it now
                    string json = SessionState.GetString(PlayKey, "");
                    if (string.IsNullOrEmpty(json)) return;
                    var changes = JsonUtility.FromJson<PlayChanges>(json);
                    if (changes.exitOnEnter == 0) return;
                    bool recent = (DateTime.UtcNow.Ticks - changes.exitOnEnter) / TimeSpan.TicksPerSecond < ExitOnEnterWithin;
                    changes.exitOnEnter = 0;
                    SessionState.SetString(PlayKey, JsonUtility.ToJson(changes));
                    if (recent) EditorApplication.isPlaying = false;
                    return;
                }
                case PlayModeStateChange.ExitingPlayMode:
                    if (cached != null) Save(cached);   // the last progress, before the domain goes
                    return;
                case PlayModeStateChange.EnteredEditMode:
                {
                    GiveBack();
                    ResetSession();
                    var s = Load();
                    s.holdsPlay = false;
                    s.leaving = false;
                    if (!string.IsNullOrEmpty(SessionState.GetString(RequestKey, "")))
                    {
                        SessionState.EraseString(RequestKey);
                        if (Going(s.status))
                        {
                            s.status = "stopped";
                            s.error = "Play ended before the view job was done (the time not reached, or the run stopped).";
                        }
                    }
                    Save(s);
                    return;
                }
            }
        }

        // ── a check over a span ──────────────────────────────────────────────

        /// <summary>The anomalies seen over a span's samples — each sample's, and those between a sample and the one before
        /// (<see cref="ViewStateCheck.Motion"/>) —: per kind and object the first time (and date) it was seen, the samples it
        /// was seen in, its largest size and its first sentence.</summary>
        internal sealed class Span
        {
            internal sealed class Finding
            {
                public ViewStateCheck.Problem First;
                public double Time;
                public string Date;
                public int Samples;
                public float Max;
            }

            public int Samples { get; private set; }
            public double From = double.NaN, To = double.NaN;
            public int Elements, Teams;
            public readonly List<string> Notes = new List<string>();
            public readonly Dictionary<string, Finding> Findings = new Dictionary<string, Finding>();
            /// <summary>The frame rate while the run went over the span (the frames that took a sample left out).</summary>
            public readonly FrameStats Frames = new FrameStats();
            /// <summary>The people figures over the samples, and their jumps over the frames (<see cref="PeopleViewCheck"/>).</summary>
            public readonly PeopleViewCheck.Tally People = new PeopleViewCheck.Tally();
            /// <summary>The last frame whose people moves were read.</summary>
            public int PeopleFrame = -1;

            // what the samples before showed, for what one moment cannot tell (order, motion)
            private readonly ViewStateCheck.Motion motion = new ViewStateCheck.Motion();

            public void Take(ViewStateCheck.Snapshot snap, ICollection<string> only, UnityEngine.SceneManagement.Scene? scene = null)
            {
                Add(snap.Time, snap.Date, ViewStateCheck.Check(snap).Concat(motion.Step(snap)).Where(p => p.Names(only)));
                People.Take(snap, only, scene);
                // what was checked: the elements and teams named, else all
                Elements = snap.Elements.Count(e => only == null || only.Contains(e.Name));
                Teams = snap.Teams.Count(t => only == null || only.Contains(t.Name));
                Frames.Drawn(snap);
            }

            /// <summary>One sample's problems at <paramref name="time"/>.</summary>
            public void Add(double time, string date, IEnumerable<ViewStateCheck.Problem> problems)
            {
                Samples++;
                if (double.IsNaN(From)) From = time;
                To = time;
                foreach (var p in problems)
                {
                    if (!Findings.TryGetValue(p.Key, out var f)) Findings[p.Key] = f = new Finding { First = p, Time = time, Date = date };
                    f.Samples++;
                    f.Max = Mathf.Max(f.Max, p.Amount);
                }
            }

            /// <summary>The answer: one line of what was checked, then the problems (errors first, then by when first seen),
            /// each with its first moment and how many samples showed it.</summary>
            public Dictionary<string, object> Answer(Request r) => Answer(r.every, string.Equals(r.detail?.Trim(), "full", StringComparison.OrdinalIgnoreCase));

            public Dictionary<string, object> Answer(double every, bool full)
            {
                var found = Findings.Values.OrderByDescending(f => f.First.Severity).ThenBy(f => f.Time).ToList();
                int errors = found.Count(f => f.First.Severity == LayoutCheck.Severity.Error);
                string line = $"{Samples} samples from {ViewStateCheck.Moment(From, "")} to {ViewStateCheck.Moment(To, "")} every " +
                              every.ToString("0.###", CultureInfo.InvariantCulture) + $" ({Elements} elements, {Teams} teams): " +
                              (found.Count == 0 ? "no problems" : $"{found.Count} problem{(found.Count == 1 ? "" : "s")} ({errors} error{(errors == 1 ? "" : "s")})");
                var d = new Dictionary<string, object> { ["checked"] = line };
                if (found.Count > 0)
                {
                    var shown = full ? found : found.Take(ViewStateCheck.ProblemsShown).ToList();
                    var list = shown.Select(f =>
                    {
                        string when = ViewStateCheck.Moment(f.Time, f.Date);
                        string text = $"{when}: {f.First.Text} Seen in {f.Samples} of {Samples} samples" +
                                      (f.Max > f.First.Amount + 0.005f ? $", up to {ViewStateCheck.M(f.Max)} m." : ".");
                        if (!full) return (object)text;
                        return new Dictionary<string, object>
                        {
                            ["kind"] = f.First.Kind.ToString(), ["severity"] = f.First.Severity.ToString().ToLowerInvariant(), ["text"] = text,
                            ["objects"] = f.First.Objects.ToList(), ["first"] = Math.Round(f.Time, 6), ["samples"] = f.Samples,
                        };
                    }).ToList();
                    if (shown.Count < found.Count) list.Add($"… {found.Count - shown.Count} more: detail=full lists them all.");
                    d["problems"] = list;
                }
                if (Frames.Frames > 0) d["frames"] = Frames.Line();
                if (People.MostPeople > 0 || People.MostHidden > 0) d["people"] = People.Answer(full);
                if (Notes.Count > 0) d["notes"] = Notes.ToList();
                return d;
            }
        }

        /// <summary>
        /// The frame rate of Play over a span, as text: how many frames, their average and worst time, and the most members
        /// and items the views drew at a sample — what a showcase needs to know without a profiler. Frame times are the
        /// player's real (unscaled) frame times; a frame that took one of the check's samples is left out (the check's own
        /// cost), and a frame is counted once however often the editor ticks in it.
        /// </summary>
        internal sealed class FrameStats
        {
            public int Frames { get; private set; }
            public double Total { get; private set; }
            public double Worst { get; private set; }
            public int Members, Items;
            public int Width, Height;
            private int lastFrame = -1;

            /// <summary>One frame of <paramref name="seconds"/>; <paramref name="frame"/> (Time.frameCount) counts it once.</summary>
            public void Frame(double seconds, int frame = -1)
            {
                if (frame >= 0 && frame == lastFrame) return;
                lastFrame = frame;
                if (!(seconds > 0) || double.IsInfinity(seconds)) return;
                Frames++;
                Total += seconds;
                if (seconds > Worst) Worst = seconds;
            }

            /// <summary>The members and items the views draw now (the most of the span is kept).</summary>
            public void Drawn(ViewStateCheck.Snapshot snap)
            {
                Members = Math.Max(Members, snap.Teams.Sum(t => t.Members.Count(m => m.View != null && m.View.activeInHierarchy)));
                Items = Math.Max(Items, snap.AllItems.Count(i => i.Shown));
            }

            public string Line()
            {
                if (Frames == 0) return "no frame measured";
                double avg = Total / Frames;
                string Ms(double s) => (s * 1000).ToString("0.0", CultureInfo.InvariantCulture) + " ms";
                string Fps(double s) => (1 / s).ToString("0.0", CultureInfo.InvariantCulture) + " fps";
                string screen = Width > 0 && Height > 0 ? $" at {Width} × {Height}" : "";
                return $"{Frames} frames over {Total.ToString("0.0", CultureInfo.InvariantCulture)} s{screen}: average {Ms(avg)} ({Fps(avg)}), " +
                       $"worst {Ms(Worst)} ({Fps(Worst)}); drawn at most {Members} members and {Items} items.";
            }
        }
    }
}
