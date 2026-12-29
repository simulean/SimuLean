using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Results.Live;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The check of a Recorder's shot list as text, before a take: each shot's visibility at its start
    /// (<see cref="ViewCheck.OfShot"/>), how fast its camera moves and turns (the fly-path sampled every 0.1 s:
    /// <see cref="SimRecorder.PoseAt"/>), the caption placeholders that would not resolve (<see cref="SimRecorder.FillTemplate"/>
    /// against the scene's element names, without running the model), empty and zero-length shots. Problems are
    /// <b>blocking</b> — a take with them is refused by <c>simulean_record_start</c> unless forced: a target out of the frame
    /// or hidden, the camera below the floor, inside an object or closer to its target than the near plane, a placeholder
    /// that does not resolve, an empty shot — or <b>warnings</b> (partly out, half hidden, tiny, a fast glide or orbit, a
    /// fixed shot whose elements are hidden). Read-only.
    /// </summary>
    internal static class RecorderShotCheck
    {
        /// <summary>The camera turns at most this fast (°/s of video). Cinematographers keep a pan slow enough that what it
        /// sweeps over stays readable — about the picture's width in 2.5 s or more (16:9 at the Recorder's 45° vertical field
        /// is ≈ 73° wide): faster turns smear in a 30 fps video and are hard to follow.</summary>
        public const float MaxTurnDegreesPerSecond = 30f;

        /// <summary>The camera moves at most this many times its framed distance per second (the distance to what it looks
        /// at, so a far overview may move faster in metres than a close shot). Half a framed distance per second sweeps
        /// the centre of the picture at about 29°/s — the same apparent speed as <see cref="MaxTurnDegreesPerSecond"/>.</summary>
        public const float MaxMoveDistancesPerSecond = 0.5f;

        /// <summary>The fly-path is sampled at this step (s of video), finer in a short shot (at least 8 samples): the path is
        /// a smooth curve (eased Catmull–Rom, a steady orbit), so the speed over 0.1 s differs from the peak by about
        /// 1 % at most for glides of a second or more — and a frame-by-frame sampling would cost three times as many poses.</summary>
        private const float SampleStep = 0.1f;

        /// <summary>The framed distance is at least this (m): a camera skimming the floor would make every move look fast.</summary>
        private const float MinFramedDistance = 2f;

        /// <summary>The near plane of the take's camera (<see cref="SimRecorder"/>'s render camera).</summary>
        public const float TakeNearPlane = 0.2f;

        /// <summary>The placeholders a caption knows (<see cref="SimRecorder.Fill"/>).</summary>
        public const string KnownPlaceholders = "{time}, {shot}, {content:Element}, {input:Element}, {output:Element}";

        /// <summary>One shot's check.</summary>
        public sealed class ShotCheck
        {
            public int Index;
            public string Name;
            public ViewCheck.Report View;
            /// <summary>The fastest turn (°/s) and move (framed distances / s, and m/s) of the camera, and when (s into the shot).</summary>
            public float Turn, Move, MoveMetres, TurnAt, MoveAt;
            public readonly List<string> Blocking = new List<string>();
            public readonly List<string> Warnings = new List<string>();
        }

        /// <summary>The check of every shot.</summary>
        public sealed class Result
        {
            public readonly List<ShotCheck> Shots = new List<ShotCheck>();
            /// <summary>Problems of the recorder itself (its live values, an empty list).</summary>
            public readonly List<string> RecorderBlocking = new List<string>(), RecorderWarnings = new List<string>();
            public float Seconds;

            public List<string> Blocking => RecorderBlocking.Concat(Shots.SelectMany(s => s.Blocking)).ToList();
            public List<string> Warnings => RecorderWarnings.Concat(Shots.SelectMany(s => s.Warnings)).ToList();
            public bool Clean => Blocking.Count == 0 && Warnings.Count == 0;

            /// <summary>One line when clean.</summary>
            public string Summary => $"clean: {Shots.Count} shots, {ViewCheck.F(Seconds)} s — every target in the frame and none hidden, " +
                                     $"the camera within {ViewCheck.F(MaxMoveDistancesPerSecond)} framed distances/s and " +
                                     $"{ViewCheck.F(MaxTurnDegreesPerSecond)}°/s, the captions resolve";

            /// <summary><c>problems</c> (blocking) and <c>warnings</c>, or one <c>check</c> line; in <paramref name="into"/>.</summary>
            public void AddTo(IDictionary<string, object> into, bool cleanLine)
            {
                var blocking = Blocking;
                var warnings = Warnings;
                if (blocking.Count > 0) into["problems"] = blocking;
                if (warnings.Count > 0) into["warnings"] = warnings;
                if (blocking.Count == 0 && warnings.Count == 0 && cleanLine) into["check"] = Summary;
            }

            /// <summary>Per shot: what it frames, its peak turn and move, and with <paramref name="full"/> every target.</summary>
            public List<object> Rows(bool full)
                => Shots.Select(s =>
                {
                    var row = new Dictionary<string, object> { ["shot"] = s.Name };
                    if (s.View != null) row["frames"] = s.View.Frames;
                    if (s.Move > 0.005f) row["move"] = $"{ViewCheck.F(s.Move)} framed distances/s ({ViewCheck.F(s.MoveMetres)} m/s)";
                    if (s.Turn > 0.05f) row["turn"] = $"{Math.Round(s.Turn, 1).ToString(CultureInfo.InvariantCulture)}°/s";
                    if (full && s.View != null && s.View.Answer(true).TryGetValue("targets", out var targets)) row["targets"] = targets;
                    return (object)row;
                }).ToList();
        }

        /// <summary>The check of <paramref name="recorder"/>'s shots as a take of <paramref name="aspect"/> (width / height)
        /// would show them; <paramref name="timeScale"/> = the take's length over the shots' total (a take of a given length
        /// stretches them: its speeds divide by it).</summary>
        public static Result Of(SimRecorder recorder, float aspect, float timeScale = 1f, ViewCheck.Occluders occluders = null)
        {
            occluders ??= ViewCheck.Occluders.Collect();
            timeScale = timeScale > 0f ? timeScale : 1f;
            var result = new Result { Seconds = recorder.TotalSeconds * timeScale };
            var names = ElementNames();
            ModelForCheck model = null;
            // a take that writes no video costs a whole take to find out: said before it, never blocking (Ffmpeg makes
            // its MP4 after the take: the format line says so)
            if (recorder.output == SimRecorder.VideoOutput.Frames) result.RecorderWarnings.Add(SimuLeanRecordCommands.NotMp4(recorder));
            if (recorder.shots.Count == 0)
                result.RecorderWarnings.Add("no shots: the take films 10 s from the Recorder's own place (simulean_record_shot, or auto=tour)");
            if (recorder.captions)
                foreach (var line in recorder.liveValues)
                    foreach (var p in Unresolved(line, names))
                        result.RecorderBlocking.Add($"live value '{line}': {p}");

            for (int i = 0; i < recorder.shots.Count; i++)
            {
                var shot = recorder.shots[i];
                var c = new ShotCheck { Index = i, Name = shot != null ? shot.name : $"shot {i + 1}" };
                result.Shots.Add(c);
                if (shot == null) { c.Blocking.Add($"{c.Name}: empty — remove it"); continue; }
                bool aims = shot.framing == SimRecorder.ShotFraming.Element || shot.framing == SimRecorder.ShotFraming.Orbit;
                if (aims && shot.target == null)
                    c.Blocking.Add($"{c.Name}: frames an element but has none (object=)");
                if (shot.framing == SimRecorder.ShotFraming.Pose && shot.pose == null)
                    c.Warnings.Add($"{c.Name}: a pose shot without its pose object: the Recorder's own place");
                if (shot.framing == SimRecorder.ShotFraming.Track && string.IsNullOrWhiteSpace(shot.follow))
                    c.Blocking.Add($"{c.Name}: a tracking shot follows nothing (follow= a member's name or item@Element)");
                if (shot.seconds <= 0f)
                    c.Blocking.Add($"{c.Name}: lasts 0 s (rendered as a 0.1 s flash): give it seconds");
                if (recorder.captions)
                {
                    foreach (var p in Unresolved(shot.title, names)) c.Blocking.Add($"{c.Name}: title {p}");
                    foreach (var p in Unresolved(shot.subtitle, names)) c.Blocking.Add($"{c.Name}: subtitle {p}");
                }
                CheckShotHud(recorder, shot, c, names, ref model);

                c.View = ViewCheck.OfShot(recorder, i, aspect, occluders, TakeNearPlane);
                foreach (var p in c.View.Issues)
                    (p.Blocking ? c.Blocking : c.Warnings).Add($"{c.Name}: {p.Text}");

                Motion(recorder, i, timeScale, occluders, c);
                float glide = GlideSeconds(recorder, i) * timeScale;
                if (c.Move > MaxMoveDistancesPerSecond + 1e-3f)
                    c.Warnings.Add($"{c.Name}: the camera moves {ViewCheck.F(c.Move)} framed distances/s ({ViewCheck.F(c.MoveMetres)} m/s; limit " +
                                   $"{ViewCheck.F(MaxMoveDistancesPerSecond)}) at {ViewCheck.F(c.MoveAt)} s — " +
                                   Remedy(recorder, i, c.MoveAt < glide, c.Move / MaxMoveDistancesPerSecond));
                if (c.Turn > MaxTurnDegreesPerSecond + 0.05f)
                    c.Warnings.Add($"{c.Name}: the camera turns {Math.Round(c.Turn, 1).ToString(CultureInfo.InvariantCulture)}°/s (limit " +
                                   $"{ViewCheck.F(MaxTurnDegreesPerSecond)}) at {ViewCheck.F(c.TurnAt)} s — " +
                                   Remedy(recorder, i, c.TurnAt < glide, c.Turn / MaxTurnDegreesPerSecond));
            }
            return result;
        }

        /// <summary>What brings a shot within the limits, with the seconds it needs: a glide that is <paramref name="over"/> times
        /// too fast needs that many times its length (its peak speed scales with it); an orbit, its turn spread over more of
        /// the shot, or fewer degrees.</summary>
        internal static string Remedy(SimRecorder r, int index, bool inGlide, float over)
        {
            var shot = r.shots[index];
            float len = Mathf.Max(0.1f, shot.seconds), g = GlideSeconds(r, index);
            if (inGlide)
            {
                float need = Seconds(g * over);
                if (g < len - 1e-3f)
                    return need <= len ? $"glideSeconds={ViewCheck.F(need)} or more (now {ViewCheck.F(g)})"
                                       : $"seconds={ViewCheck.F(need)} and glideSeconds={ViewCheck.F(need)} or more (the glide now {ViewCheck.F(g)} s)";
                return $"seconds={ViewCheck.F(need)} or more (it glides all its {ViewCheck.F(len)} s)";
            }
            if (shot.framing == SimRecorder.ShotFraming.Orbit)
            {
                float turning = len - g, deg = Mathf.Abs(shot.orbitDegrees);
                return $"seconds={ViewCheck.F(Seconds(g + turning * over))} or more for its {ViewCheck.F(deg)}°" +
                       (g > 0f ? $" after a {ViewCheck.F(g)} s glide" : "") + $", or orbit={ViewCheck.F(Mathf.Floor(deg / over))} or less";
            }
            return $"seconds={ViewCheck.F(Seconds(len * over))} or more";
        }

        /// <summary>Lengthens every glide and orbit of <paramref name="r"/> that moves or turns faster than the limits to the
        /// time it needs (<c>simulean_record_shot fit=true</c>): a glide <c>over</c> times too fast gets that many times its
        /// length (its peak speed scales with it) plus a small margin — within its shot when it fits, else the shot grows —,
        /// an orbit too fast after its glide gets the turning time it needs. A change moves the glides beside it (the curve
        /// flows through the shots, a glide out is measured against where it goes), so the list is checked again until
        /// clean, at most <see cref="FitPasses"/> times. Answers one line per shot changed (before → after).</summary>
        internal static List<string> FitSpeeds(SimRecorder r, ViewCheck.Occluders occluders)
        {
            var was = r.shots.Select(x => x == null ? (0f, 0f) : (x.seconds, x.glideSeconds)).ToList();
            for (int pass = 0; pass < FitPasses; pass++)
            {
                bool any = false;
                for (int i = 0; i < r.shots.Count; i++)
                {
                    var shot = r.shots[i];
                    if (shot == null) continue;
                    var c = new ShotCheck();
                    Motion(r, i, 1f, occluders, c);
                    float overMove = c.Move / MaxMoveDistancesPerSecond, overTurn = c.Turn / MaxTurnDegreesPerSecond;
                    float len = Mathf.Max(0.1f, shot.seconds), g = GlideSeconds(r, i);
                    float inGlide = Mathf.Max(c.MoveAt < g ? overMove : 0f, c.TurnAt < g ? overTurn : 0f);
                    float after = Mathf.Max(c.MoveAt >= g ? overMove : 0f, c.TurnAt >= g ? overTurn : 0f);
                    bool orbit = shot.framing == SimRecorder.ShotFraming.Orbit;
                    if (inGlide > 1f + 1e-3f)
                    {
                        float need = Tenth(g * inGlide * FitMargin), rest = len - g;
                        if (shot.glideSeconds > 0f && need <= len - (orbit ? 0.5f : 0f)) shot.glideSeconds = need;
                        else if (orbit || (shot.glideSeconds > 0f && rest > 1e-3f)) { shot.seconds = need + rest; shot.glideSeconds = need; }
                        else { shot.seconds = need; shot.glideSeconds = 0f; }
                        any = true;
                    }
                    else if (orbit && after > 1f + 1e-3f)
                    {
                        shot.seconds = g + Tenth((len - g) * after * FitMargin);
                        any = true;
                    }
                }
                if (!any) break;
            }
            var changed = new List<string>();
            for (int i = 0; i < r.shots.Count && i < was.Count; i++)
            {
                var x = r.shots[i];
                if (x == null) continue;
                var parts = new List<string>();
                if (Mathf.Abs(x.seconds - was[i].Item1) > 1e-3f) parts.Add($"seconds {ViewCheck.F(was[i].Item1)} → {ViewCheck.F(x.seconds)}");
                if (Mathf.Abs(x.glideSeconds - was[i].Item2) > 1e-3f)
                    parts.Add($"glideSeconds {ViewCheck.F(was[i].Item2)} → {(x.glideSeconds > 0f ? ViewCheck.F(x.glideSeconds) : "0 (the whole shot)")}");
                if (parts.Count > 0) changed.Add($"{x.name}: {string.Join(", ", parts)}");
            }
            return changed;
        }

        /// <summary>The passes of <see cref="FitSpeeds"/> and the margin it leaves under the limits.</summary>
        private const int FitPasses = 8;
        private const float FitMargin = 1.03f;

        // seconds rounded up to the tenth
        private static float Tenth(float s) => Mathf.Ceil(s * 10f - 1e-3f) / 10f;

        // seconds rounded up to the half second
        private static float Seconds(float s) => Mathf.Ceil(s * 2f - 1e-3f) / 2f;

        /// <summary>The captions' placeholders of an edited shot list, one line: "placeholders ok (4)", "no placeholders", how
        /// many do not resolve (each one is a problem), or captions off.</summary>
        internal static string CaptionsLine(SimRecorder recorder)
        {
            if (!recorder.captions) return $"off: the Recorder draws no captions (simulean_set object={recorder.name} key=captions value=true)";
            var names = ElementNames();
            int all = 0, unresolved = 0;
            foreach (var s in recorder.shots)
                if (s != null)
                    foreach (var text in new[] { s.title, s.subtitle })
                    {
                        if (string.IsNullOrEmpty(text)) continue;
                        SimRecorder.FillTemplate(text, (kind, arg) => { all++; return ""; });
                        unresolved += Unresolved(text, names).Count;
                    }
            if (all == 0) return "no placeholders";
            return unresolved == 0 ? $"placeholders ok ({all})" : $"{unresolved} of {all} placeholders do not resolve (in problems)";
        }

        // ── the camera's speed ─────────────────────────────────────────────────

        /// <summary>The peak turn and move of shot <paramref name="index"/>'s camera along the fly-path (its glide in and its
        /// own motion; a cut into it is not a move), sampled every <see cref="SampleStep"/>. A still shot (no glide in, not an
        /// orbit) is not sampled.</summary>
        internal static void Motion(SimRecorder r, int index, float timeScale, ViewCheck.Occluders occluders, ShotCheck into)
        {
            var shot = r.shots[index];
            if (GlideSeconds(r, index) <= 0f && (shot.framing != SimRecorder.ShotFraming.Orbit || Mathf.Abs(shot.orbitDegrees) < 1e-3f)) return;
            float start = r.ShotStart(index), len = Mathf.Max(0.1f, shot.seconds);
            int n = Mathf.Max(8, Mathf.CeilToInt(len / SampleStep));
            float fallback = Fallback(shot);
            // a glide out to a larger framing is measured against the framing it goes to: the close one it leaves would
            // make the first metres look fast though they cross a small part of the overview. A glide in keeps its own
            // framing all the way: its end is seen in the close shot, where a fast arrival shows
            float glide = GlideSeconds(r, index);
            float joined = 0f;
            if (glide > 0f)
            {
                float from = FramedDistance(r.Framing(index - 1, 1f), occluders, Fallback(r.shots[index - 1]));
                float to = FramedDistance(r.Framing(index, 0f), occluders, fallback);
                if (to > from) joined = to;
            }
            var a = r.PoseAt(start);
            for (int k = 1; k <= n; k++)
            {
                // the last sample stays inside the shot (its end is the next shot's start)
                float t = k == n ? start + len - 1e-3f : start + len * k / n;
                float dt = (t - (start + len * (k - 1) / n)) * timeScale;
                var b = r.PoseAt(t);
                if (dt <= 1e-5f) { a = b; continue; }
                float turn = Quaternion.Angle(a.rotation, b.rotation) / dt;
                float metres = (b.position - a.position).magnitude / dt;
                var mid = new SimRecorder.CameraPose(Vector3.Lerp(a.position, b.position, 0.5f), Quaternion.Slerp(a.rotation, b.rotation, 0.5f), 0f);
                float framed = FramedDistance(mid, occluders, fallback);
                if (t - start <= glide + 1e-4f) framed = Mathf.Max(framed, joined);
                float move = metres / framed;
                float at = (t - start) * timeScale;
                if (turn > into.Turn) { into.Turn = turn; into.TurnAt = at; }
                if (move > into.Move) { into.Move = move; into.MoveMetres = metres; into.MoveAt = at; }
                a = b;
            }
        }

        // the framed distance of a camera looking level or up: an element shot's own distance, else 10 m
        private static float Fallback(SimRecorder.Shot shot)
            => shot != null && (shot.framing == SimRecorder.ShotFraming.Element || shot.framing == SimRecorder.ShotFraming.Orbit)
               ? Mathf.Max(MinFramedDistance, shot.distance) : 10f;

        /// <summary>The distance from the camera to what it looks at: along its view to the floor under it, else
        /// <paramref name="fallback"/> (a camera looking level or up).</summary>
        private static float FramedDistance(SimRecorder.CameraPose pose, ViewCheck.Occluders occluders, float fallback)
        {
            Vector3 forward = pose.rotation * Vector3.forward;
            if (forward.y > -0.05f) return fallback;
            float ground = occluders.GroundUnder(pose.position);
            return Mathf.Clamp((pose.position.y - ground) / -forward.y, MinFramedDistance, 5000f);
        }

        /// <summary>Seconds of shot <paramref name="i"/> spent gliding into it (0 = a cut), as the Recorder's fly-path does.</summary>
        internal static float GlideSeconds(SimRecorder r, int i)
        {
            if (i <= 0 || i >= r.shots.Count || r.shots[i] == null || !r.shots[i].glide) return 0f;
            float len = Mathf.Max(0.1f, r.shots[i].seconds);
            return r.shots[i].glideSeconds > 0f ? Mathf.Min(r.shots[i].glideSeconds, len) : len;
        }

        // ── the shot's HUD ─────────────────────────────────────────────────────

        // the shot's HUD: a preset or none; its KPIs and charts resolve in the model, its focus names elements
        private static void CheckShotHud(SimRecorder recorder, SimRecorder.Shot shot, ShotCheck c, HashSet<string> names, ref ModelForCheck model)
        {
            if (!SimRecorder.TryShotHud(shot.hud, recorder.hudPreset, out _, out bool none))
            {
                c.Blocking.Add($"{c.Name}: hud '{shot.hud}' is neither a preset (Standard, Minimal, Analyst, Presentation) nor none");
                return;
            }
            var kpis = SimRecorder.Names(shot.kpis);
            var charts = SimRecorder.Names(shot.charts);
            var focus = SimRecorder.Names(shot.focus);
            if (kpis.Count + charts.Count + focus.Count == 0) return;
            if (!recorder.showHud || none)
            {
                c.Warnings.Add($"{c.Name}: kpis / charts / focus are not shown — the {(none ? "shot's" : "Recorder's")} HUD is off");
                return;
            }
            foreach (string f in focus)
                if (!names.Contains(f)) c.Blocking.Add($"{c.Name}: focus '{f}': the scene has no such element");
            if (kpis.Count + charts.Count == 0) return;
            model ??= ModelForCheck.Build();
            if (model.Error != null) { c.Blocking.Add($"{c.Name}: its KPIs cannot be checked: the model does not build ({model.Error})"); return; }
            foreach (string k in kpis)
            {
                string why = KpiDisplayCheck.Problem(k, model.Factory);
                if (why != null) c.Blocking.Add($"{c.Name}: kpi {why}");
            }
            var clock = UnityCompat.FindAny<UnitySimClock>();
            var dashboard = UnityCompat.FindAny<UnityDashboard>();
            bool trends = false;
            foreach (string k in charts)
            {
                var chart = dashboard != null ? dashboard.ChartNamed(k) : null;
                if (chart != null && KpiDisplayCheck.Problem(k, model.Factory) != null)
                {
                    bool gantt = chart.spec.Kind == SimuLean.Results.Charts.ChartKind.Gantt || chart.spec.Kind == SimuLean.Results.Charts.ChartKind.JobGantt || chart.spec.Kind == SimuLean.Results.Charts.ChartKind.TaskGantt;
                    if (gantt && clock != null && !clock.RecordTimeline) c.Warnings.Add($"{c.Name}: its chart '{k}' stays empty — the clock does not record the timeline (Record Timeline)");
                    trends |= chart.spec.Kind == SimuLean.Results.Charts.ChartKind.Line;
                    continue;
                }
                trends = true;
                string why = KpiDisplayCheck.Problem(k, model.Factory);
                if (why != null) c.Blocking.Add($"{c.Name}: chart {why}");
            }
            if (charts.Count > 3) c.Warnings.Add($"{c.Name}: {charts.Count} charts stack up the right side of the picture (3 at most read well)");
            if (trends && clock != null && clock.SeriesInterval <= 0)
                c.Warnings.Add($"{c.Name}: its charts stay empty — the clock records no series (Series Interval 0)");
        }

        // the scene's model built as a run builds it, once per check
        private sealed class ModelForCheck
        {
            public SimuLean.Headless.HeadlessModelFactory Factory;
            public string Error;

            public static ModelForCheck Build()
            {
                var m = new ModelForCheck();
                try
                {
                    var config = SceneExtractor.Extract(null).Config;
                    m.Factory = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1));
                    m.Factory.BuildModel(config);
                }
                catch (Exception e) { m.Error = e.Message; m.Factory = null; }
                return m;
            }
        }

        // ── captions ───────────────────────────────────────────────────────────

        /// <summary>The names of the scene's elements a caption can name (as the Recorder looks them up in Play).</summary>
        internal static HashSet<string> ElementNames()
            => new HashSet<string>(UnityCompat.FindAll<SElement>().Where(e => e != null).Select(e => e.name), StringComparer.Ordinal);

        /// <summary>What does not resolve in <paramref name="text"/>: an unknown placeholder (shown as written), an element
        /// placeholder without an element or naming one the scene does not have (shown as ?).</summary>
        internal static List<string> Unresolved(string text, HashSet<string> elements)
        {
            var found = new List<string>();
            if (string.IsNullOrEmpty(text)) return found;
            SimRecorder.FillTemplate(text, (kind, arg) =>
            {
                switch (kind)
                {
                    case "time":
                    case "shot":
                        break;
                    case "content":
                    case "input":
                    case "output":
                        if (string.IsNullOrEmpty(arg)) found.Add($"{{{kind}}} names no element ({{{kind}:Element}}; shown as ?)");
                        else if (!elements.Contains(arg))
                        {
                            string near = elements.FirstOrDefault(n => string.Equals(n, arg, StringComparison.OrdinalIgnoreCase));
                            found.Add($"{{{kind}:{arg}}}: no element '{arg}'" + (near != null ? $" (did you mean '{near}'?)" : "") + " — shown as ?");
                        }
                        break;
                    default:
                        found.Add($"{{{kind}{(arg != null ? ":" + arg : "")}}} is not a placeholder ({KnownPlaceholders}) — shown as written");
                        break;
                }
                return "";
            });
            return found;
        }
    }
}
