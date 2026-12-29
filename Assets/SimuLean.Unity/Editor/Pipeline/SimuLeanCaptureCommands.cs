using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// A picture of the model through the MCP, without placing cameras through <c>eval</c>.
    /// <c>simulean_capture</c> frames named
    /// objects, the whole model (<see cref="ModelLayout.OfModel"/>: elements, nodes, teams' members, lists, downtimes,
    /// reactions — not the floor) or a recorder shot (<see cref="SimRecorder.Around"/>, <see cref="SimRecorder.Framing"/>),
    /// renders a PNG with a temporary camera (the main camera's settings) and draws the connections and the markers of the
    /// objects without a mesh over it (<see cref="ConnectionOverlay"/>); the scene is not changed. Pictures are small by
    /// default (an agent reads them as tokens): <c>shot=all</c> renders one contact sheet of every shot instead of one
    /// picture each, and <c>check=true</c> renders nothing and answers what the framing shows as text (<see cref="ViewCheck"/>).
    /// </summary>
    public static partial class SimuLeanCommands
    {
        [CliCommand("simulean_capture", "Render a PNG of the scene: the named objects (empty = the whole model: its elements, " +
                                        "transport nodes, teams' members, lists, downtimes and reactions — not the floor or decoration) " +
                                        "seen from an elevation and azimuth at the distance that fits them, or a shot of the scene's " +
                                        "Recorder (shot=all: one contact sheet, a labelled thumbnail per shot at its start). The " +
                                        "connections are drawn as coloured bands with arrows (flow, lists and the network's tracks by " +
                                        "default) and an object without a mesh as a labelled disc. Returns the problems the visibility " +
                                        "check finds (if any), the file's path, what was framed and drawn, and the camera used. " +
                                        "A fitted framing (no distance) whose camera stands in a wall or a machine, or behind a wall " +
                                        "that hides the objects, is taken from higher up or wider instead (reframed says what and why; " +
                                        "distance= keeps a pose as asked). " +
                                        "check=true renders nothing: what the framing shows, as text. The scene is not changed. " +
                                        "at=<model time or date>: the picture (or with check=true the check of what the run's views show: " +
                                        "items not drawn, outside their element, floating, inside each other, piled above their station; " +
                                        "members off their way or inside an element; loads away from their carrier — a train's trailers " +
                                        "coupled one behind the other are carried —; a part fitted to an item poking out of it) at that " +
                                        "moment of the run — it enters Play if needed and returns at once; until= checks the views every " +
                                        "'every' up to that time, also between samples (an item leaving before one that came in earlier, " +
                                        "items standing still while their pace moves them on), and answers each problem with when it was " +
                                        "first seen, and the frame rate over the span " +
                                        "(frames: average and worst frame time, members and items drawn). When the run draws people, " +
                                        "'people' counts per element / team and overall: in an obstacle (walk grid, else walls), piles " +
                                        "(at rest closer than 0.4 m), items stacked without a carrier, off their element's places and " +
                                        "overflow, pose mismatches, jumps between frames, items at a stand-in model. Then simulean_capture wait=50 " +
                                        "for the answer; cancel=true stops it.",
                     Tags = new[] { Tag })]
        public static System.Threading.Tasks.Task<object> Capture(
            [CliArg("objects", "Objects to frame 'A;B' (names or paths; empty = the whole model; all = the whole model, each element checked " +
                               "as a target). With shot= or view=: the objects the check reports on, from that framing.")] string objects = "",
            [CliArg("elevation", "Degrees above the horizon (90 = from above).")] float elevation = 40,
            [CliArg("azimuth", "Compass direction the camera looks along (0 = +Z, 90 = +X).")] float azimuth = 30,
            [CliArg("distance", "Distance from the centre (0 = fit the targets).")] float distance = 0,
            [CliArg("fov", "Vertical field of view in degrees.")] float fov = 40,
            [CliArg("shot", "A shot of the scene's Recorder instead (its name): its framing at its start, its views switched as in a take (put back after); all = a contact sheet of every shot.")] string shot = "",
            [CliArg("width", "Image width in pixels.")] int width = 960,
            [CliArg("height", "Image height in pixels.")] int height = 540,
            [CliArg("path", "PNG file (absolute, or relative to the project; .png added; its folder made; empty = Recordings/Captures/capture_<time>.png).")] string path = "",
            [CliArg("connections", "Connections drawn: groups comma-separated (flow, lists, resources, locations, network, downtimes, " +
                                   "logic), all or none (empty = flow,lists,network, but none for a Recorder shot or shot=all — a shot as " +
                                   "the take shows it; none = a clean picture, without the markers' labelled discs too; the answer's " +
                                   "overlay says what was drawn). resources = every use of a team: process " +
                                   "(and its requirements' teams), setup crew, transport and a downtime's repair crew.")] string connections = "",
            [CliArg("size", "thumb | small | full = 320 × 180, 960 × 540 or 1920 × 1080, instead of width / height (shot=all: each " +
                            "tile, default thumb).")] string size = "",
            [CliArg("check", "Render nothing: the visibility check of the framing — each target in the frame or not, hidden or " +
                             "not (and by what), the camera below the floor or inside an object; only the problems.")] bool check = false,
            [CliArg("detail", "check: full = every target's frame (whole / part / out), share of the picture and rays blocked; with at=, " +
                              "every view problem with its kind and severity and the rows of the check.")] string detail = "",
            [CliArg("at", "A model time (a number in the model's time unit, which the answer names) or a calendar date (2026-03-02 08:00): the picture, or with " +
                          "check=true the view check, at that moment of the run. Enters Play when the editor is not in it and " +
                          "returns at once: read the answer with wait=. objects= frames those objects (a picture) or limits the check.")] string at = "",
            [CliArg("until", "With at=: check the views from at to this model time or date (no picture), every 'every'; each " +
                             "problem answered with when it was first seen and in how many samples; 'frames' gives the frame rate meanwhile " +
                             "(frames, average and worst frame time, the most members and items drawn, the Game view's size); 'people' the people " +
                             "figures summed over the samples (detail=full: every element and team).")] string until = "",
            [CliArg("every", "With until=: the model time between two samples (0 = the span in 20 steps; at most 200 samples).")] double every = 0,
            [CliArg("exitPlay", "With at=: leave Play when the job is done, if it entered Play (false = the run stays paused at the " +
                                "moment, for simulean_model section=view, until cancel=true).")] bool exitPlay = true,
            [CliArg("wait", "The at= job's answer: seconds to wait for it (0 = its status now; at most 55); with at= the call waits " +
                            "this long after starting it. -1 = no job status (a capture now).")] double wait = -1,
            [CliArg("cancel", "Stop the at= job (and leave Play if it entered it).")] bool cancel = false,
            [CliArg("view", "A camera view of simulean_view instead (its name): its framing, checked for the view's own objects " +
                            "(or objects=).")] string view = "",
            [CliArg("screen", "The Game view as the user sees it in Play — the runtime HUD, the badges and every screen overlay " +
                              "(a camera picture has none of them): the run under way, or paused at a moment by at=… exitPlay=false " +
                              "first. width / size scale it, the height follows the Game view's proportions; not with at= in the same call.")] bool screen = false,
            [CliArg("views", "Optional views switched for this picture only, put back after it: 'Footfall Map' shown, '-Element Label' " +
                             "(or 'Name=off') hidden, separated by ';' — a view by its Library name or component type. A view that " +
                             "draws only in a run (a heat map) needs at=.")] string views = "")
        {
            if (cancel) return System.Threading.Tasks.Task.FromResult<object>(AgentReply.Of(PlayViewJob.Cancel));
            if (screen)
            {
                if (IsGiven(views)) throw new ArgumentException("views: not with screen=true (the Game view as it is; a camera picture switches them).");
                if (!string.IsNullOrWhiteSpace(at) || check)
                    throw new ArgumentException("screen=true captures the Game view now: pause the run at its moment first (at=… exitPlay=false), then call again.");
                return System.Threading.Tasks.Task.FromResult(AgentReply.Of(() => ScreenOf(width, height, size, path)));
            }
            if (!string.IsNullOrWhiteSpace(at))
            {
                var started = AgentReply.Run(() => PlayViewJob.Start(at, until, every, check, exitPlay, objects, elevation, azimuth, distance,
                                                                     fov, shot, width, height, path, connections, size, detail, view, views));
                // entering Play reloads the scripts: a wait started now ends there with the status then
                if (wait <= 0) return System.Threading.Tasks.Task.FromResult<object>(started);
                return JobWait.Until(() => AgentReply.Run(PlayViewJob.Status), wait);
            }
            if (!string.IsNullOrWhiteSpace(until) || every != 0 || !exitPlay)
                throw new ArgumentException((!string.IsNullOrWhiteSpace(until) ? "until" : every != 0 ? "every" : "exitPlay") +
                                            ": only with at= (a picture or a check at a moment of the run).");
            if (wait >= 0) return JobWait.Until(() => AgentReply.Run(PlayViewJob.Status), wait);
            return System.Threading.Tasks.Task.FromResult(AgentReply.Of(() => CaptureOf(objects, elevation, azimuth, distance, fov, shot, width, height,
                                                                                         path, connections, size, check, detail, view, views)));
        }

        /// <summary>The switches of a capture's <c>views</c> (as a shot's: <see cref="ShotViews.Parse"/>), each naming a view
        /// of the scene; empty for none.</summary>
        internal static List<ShotViews.Switch> CaptureViews(string views)
        {
            var switches = IsGiven(views) ? ShotViews.Parse(views) : new List<ShotViews.Switch>();
            foreach (var sw in switches)
                if (ShotViews.Find(sw.Name).Count == 0)
                    throw new ArgumentException($"views: no view '{sw.Name}' in the scene (a view by its Library name, e.g. Footfall Map, " +
                                                "Congestion Heat Map, or its component type; simulean_add_element adds one).");
            return switches;
        }

        // connections=none: a clean picture — no connection bands and no markers (the labelled discs of the objects without
        // a mesh: reactions, downtimes, teams' homes)
        private static bool Clean(string connections) => string.Equals(connections?.Trim(), "none", StringComparison.OrdinalIgnoreCase);

        /// <summary>The connections a capture draws by default: the flow, the lists and the network's tracks.</summary>
        internal const string DefaultConnections = "flow,lists,network";

        /// <summary>The named picture sizes of <c>size</c>.</summary>
        internal static readonly IReadOnlyDictionary<string, (int width, int height)> PictureSizes = new Dictionary<string, (int, int)>(StringComparer.OrdinalIgnoreCase)
        {
            ["thumb"] = (320, 180), ["small"] = (960, 540), ["full"] = (1920, 1080),
        };

        /// <summary>The near plane of the capture camera (<see cref="RenderPng"/>).</summary>
        internal const float CaptureNearPlane = 0.05f;

        /// <summary><paramref name="size"/> by name, else <paramref name="width"/> × <paramref name="height"/>.</summary>
        internal static (int width, int height) PictureSize(string size, int width, int height)
        {
            if (string.IsNullOrWhiteSpace(size)) return (width, height);
            if (PictureSizes.TryGetValue(size.Trim(), out var named)) return named;
            throw new ArgumentException($"size: '{size}' is not one of {string.Join(", ", PictureSizes.Keys)}.");
        }

        internal static object CaptureOf(string targets, float elevation, float azimuth, float distance, float fov, string shot,
                                        int width, int height, string path, string connections, string size, bool check, string detail,
                                        string view = "", string views = "")
            => WithOpenLayout(PictureOf(targets, elevation, azimuth, distance, fov, shot, width, height, path, connections, size, check, detail, view, views));

        /// <summary>The answer with the name of the layout the scene shows (<c>openLayout</c>); as it is when the scene is its base.</summary>
        private static object WithOpenLayout(Func<object> answer) => WithOpenLayout(answer());

        private static object WithOpenLayout(object answer)
        {
            if (OpenLayout.NameIn(UnityEngine.SceneManagement.SceneManager.GetActiveScene()) is string layout && answer is IDictionary<string, object> told) told["openLayout"] = layout;
            return answer;
        }

        private static object PictureOf(string targets, float elevation, float azimuth, float distance, float fov, string shot,
                                        int width, int height, string path, string connections, string size, bool check, string detail, string view, string views)
        {
            bool sheet = string.Equals(shot?.Trim(), "all", StringComparison.OrdinalIgnoreCase);
            var askedViews = CaptureViews(views);
            if (askedViews.Count > 0 && (sheet || check))
                throw new ArgumentException("views: for one picture (not with check=true or shot=all; a shot has its own views).");
            if (IsGiven(view) && IsGiven(shot)) throw new ArgumentException("view and shot: give one framing (a camera view or a Recorder shot).");
            (width, height) = sheet && string.IsNullOrWhiteSpace(size) ? PictureSizes["thumb"] : PictureSize(size, width, height);
            if (width < 16 || height < 16 || width > 7680 || height > 4320)
                throw new ArgumentException($"width / height: {width} × {height} is not between 16 × 16 and 7680 × 4320.");
            bool full = string.Equals(detail?.Trim(), "full", StringComparison.OrdinalIgnoreCase);
            // a Recorder shot is pictured as the take shows it: no overlay unless connections= asks for one
            if (string.IsNullOrWhiteSpace(connections)) connections = IsGiven(shot) ? "none" : DefaultConnections;
            var groups = ModelLayout.Groups(connections);
            if (!Application.isPlaying) TeamMemberPreviews.EnsureAll();   // a scene opened in this tick has no previews yet
            if (sheet)
            {
                if (check) return SheetCheck(width, height, full);
                var answer = (Dictionary<string, object>)ContactSheet(width, height, path, groups, Clean(connections));
                answer["overlay"] = Overlay(groups, Clean(connections));
                return answer;
            }

            // objects=all: the whole model, every element a target of the check (each one must be in the frame)
            bool all = IsAllObjects(targets);
            var named = all ? new List<string>() : NameList(targets);
            var objectsNamed = all ? ModelLayout.Elements() : named.Select(FindObject).ToList();
            var model = ModelLayout.OfModel();
            float aspect = (float)width / height;
            SimRecorder.CameraPose pose;
            string framed, reframed = null;
            ViewCheck.Occluders occluders = null;
            ViewCheck.Report reframedReport = null;
            Func<ViewCheck.Occluders, ViewCheck.Report> checkOf;
            SimRecorder.Shot shotViews = null;   // the shot whose views (simulean_record_shot views=) the picture shows
            if (!string.IsNullOrWhiteSpace(shot))
            {
                var recorder = RecorderSession.FindRecorder("");
                int index = recorder.shots.FindIndex(s => s != null && s.name == shot.Trim());
                if (index < 0)
                    throw new ArgumentException($"shot: the Recorder has no shot '{shot}' (it has {string.Join(", ", recorder.shots.Where(s => s != null).Select(s => s.name))}; all = every one).");
                shotViews = recorder.shots[index];
                pose = recorder.Framing(index, 0f);
                framed = "shot " + shot.Trim() + ForObjects(all, named);
                var shotPose = pose;
                // objects given: the check reports on them from the shot's framing (does an overview frame every element?)
                checkOf = objectsNamed.Count > 0
                    ? occ => ViewCheck.Check(shotPose, aspect, objectsNamed, true, CaptureNearPlane, occ)
                    : (Func<ViewCheck.Occluders, ViewCheck.Report>)(occ => ViewCheck.OfShot(recorder, index, aspect, occ, CaptureNearPlane));
            }
            else if (IsGiven(view))
            {
                var ctl = FindCameraController()
                          ?? throw new ArgumentException("view: the scene has no Camera Controller, so no camera views (simulean_view sets them).");
                var preset = ctl.presets.FirstOrDefault(p => p != null && p.name == view.Trim())
                             ?? throw new ArgumentException($"view: no camera view '{view.Trim()}' (views: {ViewNames(ctl)}).");
                var cam = ctl.GetComponent<Camera>();
                pose = PoseOf(ctl, cam, preset, out _);
                fov = pose.fieldOfView;
                var own = Targets(preset);
                var checkFor = objectsNamed.Count > 0 ? objectsNamed : own;
                framed = "view " + preset.name + (objectsNamed.Count > 0 ? ForObjects(all, named)
                                                  : own.Count > 0 ? ", checked for its objects " + string.Join(", ", own.Select(o => o.name))
                                                  : " (the whole model)");
                var viewPose = pose;
                checkOf = occ => checkFor.Count > 0 ? ViewCheck.Check(viewPose, aspect, checkFor, true, CaptureNearPlane, occ)
                                                    : ViewCheck.Check(viewPose, aspect, ModelLayout.Elements(), false, CaptureNearPlane, occ);
            }
            else
            {
                var content = named.Count == 0 ? model : ModelLayout.OfObjects(objectsNamed);
                if (content.IsEmpty) throw new ArgumentException("objects: the scene has no model element to frame; name the objects.");
                pose = Frame(content, elevation, azimuth, distance, fov, aspect);
                framed = named.Count == 0 ? content.Describe() + (all ? ", each element checked" : "") : string.Join(", ", named);
                bool namedTargets = objectsNamed.Count > 0;
                var checkedTargets = namedTargets ? objectsNamed : ModelLayout.Elements();
                // a fitted framing (no distance given) whose camera stands in a wall or behind one: a higher or wider view
                // that shows the targets instead; a framing that works is kept as it is
                if (distance <= 0)
                {
                    occluders = ViewCheck.Occluders.Collect();
                    // objects=all is a view of the model: elements standing behind one another do not make it obstructed
                    var better = Reframe(content, checkedTargets, namedTargets, !all, elevation, azimuth, fov, aspect, occluders, out reframed,
                                         out reframedReport);
                    if (better != null) { pose = better.Value.pose; fov = better.Value.fov; }
                }
                var poseNow = pose;
                checkOf = occ => ViewCheck.Check(poseNow, aspect, checkedTargets, namedTargets, CaptureNearPlane, occ);
            }
            var report = reframedReport ?? checkOf(occluders);   // the reframing checked the pose it kept already
            var camera = new { position = Round3(pose.position), rotation = Round3(pose.rotation.eulerAngles), fov = pose.fieldOfView };
            if (check)
            {
                var answer = report.Answer(full);
                answer["framed"] = framed;
                if (reframed != null) answer["reframed"] = reframed;
                answer["camera"] = camera;
                return answer;
            }

            path = CapturePath(path, "capture");
            // every marker of the model: those outside the picture are simply not seen
            int drawn;
            var switched = ApplyViews(shotViews);
            var asked = askedViews.Count > 0 ? ShotViews.Apply(askedViews) : null;   // after the shot's: the call's own wins
            try { drawn = RenderPng(pose, fov, width, height, path, groups, Clean(connections) ? null : model.Markers); }
            finally { ShotViews.Restore(asked); ShotViews.Restore(switched); }
            AgentWrote(path);
            var d = new Dictionary<string, object>();
            var shown = new List<string>();
            if (shotViews != null && !string.IsNullOrWhiteSpace(shotViews.views)) shown.Add(shotViews.views);
            if (askedViews.Count > 0) shown.Add(string.Join(";", askedViews.Select(x => x.ToString())));
            if (shown.Count > 0) d["views"] = string.Join(";", shown);
            // a heat map has nothing to draw without a run: said, so a picture without it is no surprise
            if (askedViews.Count > 0 && !Application.isPlaying)
                d["viewsNote"] = "not in Play: a view that draws only in a run (a heat map) is not in this picture — use at=<model time>.";
            if (!report.Clean) d["problems"] = report.Problems;
            d["path"] = path.Replace('\\', '/');
            d["width"] = width;
            d["height"] = height;
            d["framed"] = framed;
            if (reframed != null) d["reframed"] = reframed;
            d["drawn"] = new { connections = drawn, markers = Clean(connections) ? 0 : model.Markers.Count,
                               groups = groups.Select(g => g.ToString().ToLowerInvariant()).OrderBy(g => g).ToList() };
            d["overlay"] = Overlay(groups, Clean(connections));
            d["camera"] = camera;
            return d;
        }

        // a shot's view switches (its views=) for the picture, put back by ShotViews.Restore; none for no shot, and none for
        // views that do not parse (the shot check reports them)
        private static ShotViews.Applied ApplyViews(SimRecorder.Shot shot)
        {
            if (shot == null || string.IsNullOrWhiteSpace(shot.views)) return null;
            try { return ShotViews.Apply(ShotViews.Parse(shot.views)); }
            catch (ArgumentException) { return null; }
        }

        // what a check from a shot's or a view's framing reports on, after its name
        private static string ForObjects(bool all, List<string> named)
            => all ? ", checked for every element" : named.Count > 0 ? ", checked for " + string.Join(", ", named) : "";

        // the Game view's own picture, HUD and overlays included: the pipeline's screen capture (the Game window's render
        // target, which a camera render never sees), written where the agent asks instead of under Assets
        internal static object ScreenOfForTests(int width, int height, string size, string path) => ScreenOf(width, height, size, path);

        /// <summary>The height of a picture <paramref name="width"/> pixels wide of a Game view of size <paramref name="view"/>:
        /// the pipeline stretches the view to the size it is given. <paramref name="height"/> as asked when it is the view's
        /// within a pixel, when the size is not known, or when the proportions would pass the pipeline's largest picture.</summary>
        internal static int ScreenHeight(int width, int height, Vector2 view)
        {
            if (view.x < 1f || view.y < 1f || width < 1) return height;
            int own = Mathf.Max(1, Mathf.RoundToInt(width * view.y / view.x));
            return Mathf.Abs(own - height) <= 1 || own > LargestCapture || width > LargestCapture ? height : own;
        }

        // the pipeline's cap on a side of a picture
        private const int LargestCapture = 4096;

        private static object ScreenOf(int width, int height, string size, string path)
        {
            if (!UnityEditor.EditorApplication.isPlaying)
                throw new InvalidOperationException("screen=true needs Play: pause the run at its moment with at=… exitPlay=false, then call again.");
            switch ((size ?? "").Trim().ToLowerInvariant())
            {
                case "": break;
                case "thumb": width = 320; height = 180; break;
                case "small": width = 960; height = 540; break;
                case "full": width = 1920; height = 1080; break;
                default: throw new ArgumentException($"size: '{size}' — thumb, small or full.");
            }
            var type = Type.GetType("Unity.Pipeline.Editor.Commands.Capture.CaptureCommands, Unity.Pipeline.Editor")
                       ?? throw new InvalidOperationException("the Unity pipeline's screen capture is not in this editor.");
            var method = type.GetMethod("CaptureGameView", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                         ?? throw new InvalidOperationException("the Unity pipeline's capture_game_view changed: screen=true needs updating.");
            var view = UnityEditor.Handles.GetMainGameViewSize();
            int asked = height;
            height = ScreenHeight(width, height, view);
            object result;
            try { result = method.Invoke(null, new object[] { width, height, null, null, false, 0, "screen" }); }
            catch (System.Reflection.TargetInvocationException e) { throw e.InnerException ?? e; }
            string base64 = result?.GetType().GetProperty("Base64")?.GetValue(result) as string;
            if (string.IsNullOrEmpty(base64)) throw new InvalidOperationException("the Game view gave no picture (is the Game window open?).");
            string file = CapturePath(path, "screen");
            File.WriteAllBytes(file, Convert.FromBase64String(base64));
            var answer = new Dictionary<string, object>
            {
                ["path"] = file.Replace(Path.DirectorySeparatorChar, '/'),
                ["width"] = result.GetType().GetProperty("Width")?.GetValue(result),
                ["height"] = result.GetType().GetProperty("Height")?.GetValue(result),
                ["source"] = "the Game view (HUD and overlays included)",
            };
            if (height != asked)
                answer["gameView"] = $"{view.x:0} × {view.y:0}: the picture keeps its proportions, {width} × {height} instead of {width} × {asked}";
            var sim = UnitySimClock.Instance;
            if (sim != null && sim.clock != null) answer["now"] = sim.clock.GetSimulationTime();
            return answer;
        }

        // the PNG's path: as given (relative = to the project), else Recordings/Captures/<prefix>_<time>.png; its folder made
        private static string CapturePath(string path, string prefix)
        {
            if (string.IsNullOrWhiteSpace(path))
                path = Path.Combine(ResultsOutput.ProjectRoot, "Recordings", "Captures", $"{prefix}_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
            else if (!Path.IsPathRooted(path)) path = Path.Combine(ResultsOutput.ProjectRoot, path);
            if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) path += ".png";
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            return path;
        }

        // ── the contact sheet ───────────────────────────────────────────────

        /// <summary>Pixels between the tiles of a contact sheet (and around them).</summary>
        private const int SheetGap = 4;

        // the Recorder's shots (in order, the empty slots skipped) and the sheet's grid: about square, row by row
        private static (SimRecorder recorder, List<int> shots, int columns, int rows) SheetShots()
        {
            var recorder = RecorderSession.FindRecorder("");
            var shots = Enumerable.Range(0, recorder.shots.Count).Where(i => recorder.shots[i] != null).ToList();
            if (shots.Count == 0) throw new ArgumentException("shot=all: the Recorder has no shots (simulean_record_shot adds them).");
            int columns = Mathf.CeilToInt(Mathf.Sqrt(shots.Count));
            return (recorder, shots, columns, Mathf.CeilToInt(shots.Count / (float)columns));
        }

        // the check of every shot, without rendering
        private static object SheetCheck(int width, int height, bool full)
        {
            var (recorder, shots, _, _) = SheetShots();
            var occ = ViewCheck.Occluders.Collect();
            var problems = new List<string>();
            var rows = new List<object>();
            foreach (int i in shots)
            {
                var report = ViewCheck.OfShot(recorder, i, (float)width / height, occ, CaptureNearPlane);
                string name = recorder.shots[i].name;
                problems.AddRange(report.Problems.Select(p => name + ": " + p));
                if (full) { var row = report.Answer(true); row["shot"] = name; rows.Add(row); }
            }
            var d = new Dictionary<string, object>();
            if (problems.Count > 0) d["problems"] = problems;
            else d["check"] = $"clean: {shots.Count} shots, every target in the frame and none hidden";
            if (full) d["shots"] = rows;
            return d;
        }

        /// <summary>One PNG with a thumbnail of every shot of the scene's Recorder at its start, row by row, each labelled
        /// with the shot's name (on red when its check finds a problem); the answer lists the problems.</summary>
        // what is drawn over the picture, said in the answer (a sheet covered with bands and discs is not what a take shows)
        private static string Overlay(ICollection<ConnectionGroup> groups, bool clean)
            => clean || groups == null ? "none (as the take shows it)"
             : (groups.Count == 0 ? "the markers' labelled discs" : "connection bands (" + string.Join(", ", groups.Select(g => g.ToString().ToLowerInvariant()).OrderBy(g => g)) +
                ") and the markers' labelled discs") + " — connections=none for a clean picture";

        private static object ContactSheet(int tileWidth, int tileHeight, string path, ICollection<ConnectionGroup> groups, bool clean)
        {
            var (recorder, shots, columns, rows) = SheetShots();
            int width = columns * tileWidth + (columns + 1) * SheetGap, height = rows * tileHeight + (rows + 1) * SheetGap;
            if (width > 7680 || height > 4320)
                throw new ArgumentException($"shot=all: {shots.Count} tiles of {tileWidth} × {tileHeight} make a sheet of {width} × {height} " +
                                            "(at most 7680 × 4320): use size=thumb.");
            if (!HasGraphicsDevice)
                throw new InvalidOperationException("No graphics device: this editor runs without one (-nographics), so nothing can be rendered.");
            path = CapturePath(path, "contact_sheet");
            var model = ModelLayout.OfModel();
            var occ = ViewCheck.Occluders.Collect();
            float aspect = (float)tileWidth / tileHeight;
            var pixels = new Color32[width * height];
            var background = new Color32(40, 40, 44, 255);
            for (int i = 0; i < pixels.Length; i++) pixels[i] = background;
            var problems = new List<string>();
            var names = new List<string>();
            for (int k = 0; k < shots.Count; k++)
            {
                int i = shots[k];
                string name = recorder.shots[i].name;
                names.Add(name);
                var report = ViewCheck.OfShot(recorder, i, aspect, occ, CaptureNearPlane);
                problems.AddRange(report.Problems.Select(p => name + ": " + p));
                var pose = recorder.Framing(i, 0f);
                Texture2D tile;
                var switched = ApplyViews(recorder.shots[i]);   // each tile with its shot's views, as its take shows it
                try { tile = RenderImage(pose, pose.fieldOfView, tileWidth, tileHeight, groups, clean ? null : model.Markers, out _); }
                finally { ShotViews.Restore(switched); }
                Color32[] tilePixels;
                try { tilePixels = tile.GetPixels32(); }
                finally { Object.DestroyImmediate(tile); }
                Caption(tilePixels, tileWidth, tileHeight, name, !report.Clean);
                int col = k % columns, row = k / columns;
                int x0 = SheetGap + col * (tileWidth + SheetGap);
                int y0 = height - (row + 1) * (tileHeight + SheetGap);   // the first row on top (textures count from the bottom)
                for (int y = 0; y < tileHeight; y++)
                    Array.Copy(tilePixels, y * tileWidth, pixels, (y0 + y) * width + x0, tileWidth);
            }
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                image.SetPixels32(pixels);
                image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally { Object.DestroyImmediate(image); }
            AgentWrote(path);
            var d = new Dictionary<string, object>();
            if (problems.Count > 0) d["problems"] = problems;
            d["path"] = path.Replace('\\', '/');
            d["width"] = width;
            d["height"] = height;
            d["tiles"] = $"{columns} × {rows} of {tileWidth} × {tileHeight}, row by row";
            d["shots"] = names;
            return d;
        }

        // the shot's name on a dark band (red when its check finds a problem) along the top of a tile
        private static void Caption(Color32[] tile, int width, int height, string text, bool flagged)
        {
            int band = Mathf.Clamp(height / 8, 12, 64);
            var shade = flagged ? new Color32(170, 30, 30, 255) : new Color32(16, 16, 20, 255);
            float[] mask = TextMask(text, width, band);
            for (int y = height - band; y < height; y++)
                for (int x = 0; x < width; x++)
                {
                    int i = y * width + x;
                    var c = Color32.Lerp(tile[i], shade, 0.8f);
                    if (mask != null) c = Color32.Lerp(c, new Color32(255, 255, 255, 255), mask[(y - (height - band)) * width + x]);
                    tile[i] = c;
                }
        }

        /// <summary>A line of text as coverage (0–1) of a <paramref name="width"/> × <paramref name="height"/> band, rows from
        /// the bottom: the built-in font drawn by a temporary orthographic camera far below the scene (nothing of it in
        /// view), cleared to black.</summary>
        private static float[] TextMask(string text, int width, int height)
        {
            var root = new GameObject("SimuLean caption") { hideFlags = HideFlags.HideAndDontSave };
            var rt = new RenderTexture(width, height, 16, RenderTextureFormat.ARGB32);
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;
            try
            {
                root.transform.position = new Vector3(0f, -10000f, 0f);
                var camGo = new GameObject("SimuLean caption camera") { hideFlags = HideFlags.HideAndDontSave };
                camGo.transform.SetParent(root.transform, false);
                var cam = camGo.AddComponent<Camera>();
                cam.enabled = false;
                cam.orthographic = true;
                cam.orthographicSize = 0.5f;   // the band is 1 unit high
                cam.aspect = (float)width / height;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                cam.nearClipPlane = 0.01f;
                cam.farClipPlane = 2f;
                cam.targetTexture = rt;

                var textGo = new GameObject("SimuLean caption text") { hideFlags = HideFlags.HideAndDontSave };
                textGo.transform.SetParent(root.transform, false);
                textGo.transform.localPosition = new Vector3(-cam.aspect * 0.5f + 0.3f, 0f, 1f);
                var tm = textGo.AddComponent<TextMesh>();
                var font = UnityEngine.Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                tm.font = font;
                textGo.GetComponent<MeshRenderer>().sharedMaterial = font.material;
                tm.text = text;
                tm.fontSize = 64;
                tm.characterSize = 0.65f / 6.4f;   // the line about two thirds of the band
                tm.anchor = TextAnchor.MiddleLeft;
                tm.color = Color.white;

                cam.Render();
                RenderTexture.active = rt;
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();
                var px = image.GetPixels32();
                var mask = new float[px.Length];
                for (int i = 0; i < px.Length; i++) mask[i] = Mathf.Max(px[i].r, Mathf.Max(px[i].g, px[i].b)) / 255f;
                return mask;
            }
            finally
            {
                RenderTexture.active = previous;
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(image);
            }
        }

        /// <summary>Margin kept free on each side of the picture (a share of its half-size).</summary>
        private const float FrameMargin = 0.08f;
        /// <summary>The whole model is framed at least this wide and deep (m): a few elements are not zoomed on.</summary>
        internal const float MinModelSpan = 8f;
        /// <summary>Named objects are framed at least this wide and deep (m) — or twice their largest side when that is
        /// less: a small object fills the picture instead of standing in the middle of 2 m of floor. Objects without a
        /// size (no mesh: drawn as a labelled disc) keep the whole span.</summary>
        private const float MinObjectSpan = 2f;
        /// <summary>The fitted camera keeps everything at least this far in front of it (m) — or, for named objects smaller
        /// than that, as far as their half-diagonal, never nearer than a few near planes.</summary>
        private const float MinFitDepth = 0.5f;

        /// <summary>The pose that frames <paramref name="content"/> from an elevation and azimuth: at <paramref name="distance"/>,
        /// or (0) at the closest distance at which every box corner and point fits the picture (<paramref name="aspect"/> =
        /// width / height) with a margin, the picture centred on them. Also the model thumbnails' (<see cref="SimuLeanModels"/>).</summary>
        internal static SimRecorder.CameraPose Frame(ModelLayout.Content content, float elevation, float azimuth, float distance, float fov, float aspect)
            => Frame(content, elevation, azimuth, distance, fov, aspect, out _, out _);

        /// <summary><see cref="Frame(ModelLayout.Content, float, float, float, float, float)"/> with the point the camera looks at
        /// (<paramref name="centre"/>) and its distance from it (<paramref name="fitted"/>): a camera view's pivot and distance.</summary>
        internal static SimRecorder.CameraPose Frame(ModelLayout.Content content, float elevation, float azimuth, float distance, float fov, float aspect,
                                                     out Vector3 centre, out float fitted)
        {
            var pts = new List<Vector3>(content.Points);
            Bounds all = content.Boxes.Count > 0 ? content.Boxes[0] : new Bounds(content.Points[0], Vector3.zero);
            foreach (var b in content.Boxes)
            {
                all.Encapsulate(b);
                for (int i = 0; i < 8; i++)
                    pts.Add(new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z));
            }
            foreach (var p in content.Points) all.Encapsulate(p);
            // a minimum span on the floor, about the centre, when the content is smaller in both directions (a line of
            // elements keeps its own depth: no empty floor in front of it)
            float largest = Mathf.Max(all.size.x, all.size.y, all.size.z);
            bool small = !content.WholeModel && largest > 0.01f;   // named objects with a size of their own
            float span = content.WholeModel ? MinModelSpan : small ? Mathf.Min(MinObjectSpan, 2f * largest) : MinObjectSpan;
            float half = span * 0.5f;
            float nearest = small ? Mathf.Clamp(all.extents.magnitude, 4f * CaptureNearPlane, MinFitDepth) : MinFitDepth;
            if (Mathf.Max(all.size.x, all.size.z) < span)
            {
                // the whole model's is its floor; named objects' is at their mid-height, so the picture stays centred on them
                Vector3 c0 = all.center;
                float y0 = content.WholeModel ? all.min.y : c0.y;
                foreach (var dx in new[] { -half, half })
                    foreach (var dz in new[] { -half, half })
                        pts.Add(new Vector3(c0.x + dx, y0, c0.z + dz));
            }

            var rot = Quaternion.Euler(elevation, azimuth, 0f);
            Vector3 right = rot * Vector3.right, up = rot * Vector3.up, fwd = rot * Vector3.forward;
            float tanV = Mathf.Tan(Mathf.Deg2Rad * Mathf.Clamp(fov, 5f, 120f) * 0.5f) * (1f - FrameMargin);
            float tanH = tanV * Mathf.Max(0.1f, aspect);
            centre = all.center;
            float d = distance;
            for (int pass = 0; pass < 4; pass++)
            {
                if (distance <= 0)
                {
                    d = nearest;
                    foreach (var p in pts)
                    {
                        Vector3 rel = p - centre;
                        float x = Vector3.Dot(rel, right), y = Vector3.Dot(rel, up), z = Vector3.Dot(rel, fwd);
                        d = Mathf.Max(d, Mathf.Max(Mathf.Abs(x) / tanH - z, Mathf.Abs(y) / tanV - z, nearest - z));
                    }
                }
                // centre the picture on what it shows (perspective puts the near side lower than the box centre)
                float minU = float.MaxValue, maxU = float.MinValue, minV = float.MaxValue, maxV = float.MinValue;
                foreach (var p in pts)
                {
                    Vector3 rel = p - centre;
                    float depth = Mathf.Max(0.05f, Vector3.Dot(rel, fwd) + d);
                    float u = Vector3.Dot(rel, right) / depth, v = Vector3.Dot(rel, up) / depth;
                    minU = Mathf.Min(minU, u); maxU = Mathf.Max(maxU, u); minV = Mathf.Min(minV, v); maxV = Mathf.Max(maxV, v);
                }
                centre += right * ((minU + maxU) * 0.5f * d) + up * ((minV + maxV) * 0.5f * d);
            }
            fitted = d;
            return SimRecorder.Around(centre, d, elevation, azimuth, fov);
        }

        /// <summary>The highest elevation a reframing tries (degrees).</summary>
        internal const float MaxReframeElevation = 85f;
        /// <summary>The widest field of view a reframing tries (degrees).</summary>
        internal const float MaxReframeFov = 70f;

        /// <summary>
        /// How badly a framing's view is obstructed; 0 = not at all. The camera below the floor or inside an object counts
        /// 1000, another problem that spoils the picture (a target cut by the near plane, out of the frame) 100, a target
        /// hidden (10) or half hidden (5) — by anything (<paramref name="anyHider"/>: named objects), for a view of the model only by something that is not
        /// one of its elements (a wall, a column, decoration: elements standing behind one another are normal there).
        /// </summary>
        internal static int Obstruction(ViewCheck.Report r, ICollection<string> elementNames, bool anyHider)
        {
            int score = 0;
            foreach (var p in r.Issues)
            {
                if (p.Kind == ViewCheck.ProblemKind.Camera) score += 1000;
                else if (p.Blocking && p.Kind != ViewCheck.ProblemKind.Hidden) score += 100;
            }
            foreach (var t in r.Targets)
                if (t.Rays > 0 && t.HiddenShare >= ViewCheck.HalfHidden && t.HiddenBy.Count > 0 && (anyHider || !elementNames.Contains(t.HiddenBy[0])))
                    score += t.HiddenShare >= ViewCheck.Hidden ? 10 : 5;
            return score;
        }

        /// <summary>
        /// A better fitted framing when the one asked for is obstructed (<see cref="Obstruction"/> above 0: the camera inside
        /// a wall or a machine, or outside the hall with its walls between it and the targets): the same azimuth seen from
        /// higher up (+15° steps up to <see cref="MaxReframeElevation"/>) and / or with a wider field of view (55°,
        /// <see cref="MaxReframeFov"/>; the camera closer), the nearest change first, each checked with the same occluders
        /// (box tests and the meshes' triangles — no physics). Null when the framing asked for is clean or nothing tried is
        /// better; <paramref name="why"/> then says nothing, else what was wrong and what was chosen.
        /// </summary>
        /// <param name="named">The targets are checked as named objects (each out of the frame a problem).</param>
        /// <param name="anyHider">Score a target hidden by anything (named objects), else only by what is not a model
        /// element (a view of the model, <c>objects=all</c> too).</param>
        /// <param name="report">The check of the pose it settles on (the one asked for when it returns null).</param>
        internal static (SimRecorder.CameraPose pose, float fov)? Reframe(ModelLayout.Content content, List<GameObject> targets, bool named, bool anyHider,
                                                                        float elevation, float azimuth, float fov, float aspect,
                                                                        ViewCheck.Occluders occluders, out string why, out ViewCheck.Report report)
        {
            why = null;
            var elementNames = new HashSet<string>(ModelLayout.Elements().Select(e => e.name), StringComparer.Ordinal);
            var asked = ViewCheck.Check(Frame(content, elevation, azimuth, 0f, fov, aspect), aspect, targets, named, CaptureNearPlane, occluders);
            report = asked;
            int bestScore = Obstruction(asked, elementNames, anyHider);
            if (bestScore == 0) return null;
            var elevations = new List<float> { elevation };
            for (float e = elevation + 15f; e < MaxReframeElevation; e += 15f) elevations.Add(e);
            if (elevation < MaxReframeElevation) elevations.Add(MaxReframeElevation);
            var fovs = new List<float> { fov };
            foreach (float f in new[] { 55f, MaxReframeFov }) if (f > fov + 1f) fovs.Add(f);
            // the nearest change first: one step up or one step wider before two, a step up before a step wider
            var tries = new List<(int rank, int i, float e, float f)>();
            for (int i = 0; i < elevations.Count; i++)
                for (int j = 0; j < fovs.Count; j++)
                    if (i + j > 0) tries.Add((i + j, i, elevations[i], fovs[j]));
            (SimRecorder.CameraPose pose, float fov, float elevation)? best = null;
            foreach (var t in tries.OrderBy(x => x.rank).ThenByDescending(x => x.i))
            {
                var pose = Frame(content, t.e, azimuth, 0f, t.f, aspect);
                var check = ViewCheck.Check(pose, aspect, targets, named, CaptureNearPlane, occluders);
                int score = Obstruction(check, elementNames, anyHider);
                if (score >= bestScore) continue;
                bestScore = score;
                best = (pose, t.f, t.e);
                report = check;
                if (score == 0) break;
            }
            if (best == null) return null;
            var problems = asked.Problems.Take(2).ToList();
            why = $"the fitted view (elevation {ViewCheck.F(elevation)}°, fov {ViewCheck.F(fov)}°) was obstructed ({string.Join("; ", problems)}" +
                  $"{(asked.Problems.Count > 2 ? "; …" : "")}): taken from elevation {ViewCheck.F(best.Value.elevation)}°, fov {ViewCheck.F(best.Value.fov)}° " +
                  $"instead{(bestScore == 0 ? "" : ", the least obstructed view tried")}. Give distance= to keep a pose as asked.";
            return (best.Value.pose, best.Value.fov);
        }

        /// <summary>Whether this editor can render (false in a batch run started with -nographics).</summary>
        internal static bool HasGraphicsDevice => SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;

        /// <summary><see cref="RenderImage"/> written as the PNG <paramref name="path"/> (its folder must exist). Returns the
        /// number of connections drawn.</summary>
        internal static int RenderPng(SimRecorder.CameraPose pose, float fov, int width, int height, string path,
                                      ICollection<ConnectionGroup> groups = null,
                                      IList<(Vector3 at, Color color, string name)> markers = null)
        {
            var image = RenderImage(pose, fov, width, height, groups, markers, out int drawn);
            try { File.WriteAllBytes(path, image.EncodeToPNG()); }
            finally { Object.DestroyImmediate(image); }
            return drawn;
        }

        /// <summary>Renders the open scenes from <paramref name="pose"/> with a temporary hidden camera (the main camera's
        /// settings, near plane <see cref="CaptureNearPlane"/>), then draws over it the connections of
        /// <paramref name="groups"/> and the <paramref name="markers"/> (<see cref="ConnectionOverlay"/>; their names as
        /// temporary labels, never saved). The scene is not changed. The picture is the caller's to destroy.</summary>
        internal static Texture2D RenderImage(SimRecorder.CameraPose pose, float fov, int width, int height,
                                              ICollection<ConnectionGroup> groups, IList<(Vector3 at, Color color, string name)> markers,
                                              out int drawn)
        {
            // without a device (a batch run with -nographics) the render texture cannot be created: say why, not a Unity error
            if (!HasGraphicsDevice)
                throw new InvalidOperationException("No graphics device: this editor runs without one (-nographics), so nothing can be rendered.");
            var go = new GameObject("SimuLean capture") { hideFlags = HideFlags.HideAndDontSave };
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            var image = new Texture2D(width, height, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;
            var labels = new List<GameObject>();
            drawn = 0;
            bool done = false;
            try
            {
                var cam = go.AddComponent<Camera>();
                var main = Camera.main;
                if (main != null) cam.CopyFrom(main);
                cam.enabled = false;
                cam.transform.SetPositionAndRotation(pose.position, pose.rotation);
                cam.orthographic = false;   // the poses are fitted for a perspective camera, whatever the main camera is
                cam.fieldOfView = pose.fieldOfView > 0 ? pose.fieldOfView : fov;
                cam.nearClipPlane = CaptureNearPlane;
                cam.farClipPlane = Mathf.Max(cam.farClipPlane, 5000f);
                cam.targetTexture = rt;
                cam.aspect = (float)width / height;
                if (markers != null) foreach (var m in markers) labels.Add(Label(m.name, m.at, pose));
                ShowcaseLook.Prepare(cam);
                cam.Render();
                UnityCongestionHeatMap.CompositeLegends(rt, width, height);   // a screen legend is in no camera's picture
                RenderTexture.active = rt;
                if ((groups != null && groups.Count > 0) || (markers != null && markers.Count > 0))
                    drawn = DrawOverlay(cam, groups, markers);
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();
                done = true;
                return image;
            }
            finally
            {
                RenderTexture.active = previous;
                foreach (var l in labels) if (l != null) Object.DestroyImmediate(l);
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(rt);
                if (!done) Object.DestroyImmediate(image);
            }
        }

        // the connections and markers over the rendered picture (in the active render texture)
        private static int DrawOverlay(Camera cam, ICollection<ConnectionGroup> groups, IList<(Vector3 at, Color color, string name)> markers)
        {
            int drawn = 0;
            Vector3 eye = cam.transform.position;
            GL.PushMatrix();
            GL.LoadProjectionMatrix(cam.projectionMatrix);   // GL converts it for the render texture itself
            GL.modelview = cam.worldToCameraMatrix;
            ConnectionOverlay.Material.SetPass(0);
            GL.Begin(GL.QUADS);
            if (groups != null && groups.Count > 0)
                foreach (var c in SceneConnections.All())
                {
                    if (!c.IsValid) continue;
                    var g = SceneConnections.GroupOf(c.Kind);
                    if (!groups.Contains(g) || !c.From.gameObject.activeInHierarchy || !c.To.gameObject.activeInHierarchy) continue;
                    Color col = SceneConnections.ColorOf(g);
                    col.a = 0.9f;
                    ConnectionOverlay.Ribbon(eye, SceneConnections.Anchor(c.From), SceneConnections.Anchor(c.To), col, SceneConnections.IsDirected(c));
                    drawn++;
                }
            if (markers != null)
                foreach (var m in markers) ConnectionOverlay.Disc(eye, m.at, new Color(m.color.r, m.color.g, m.color.b, 0.95f));
            GL.End();
            GL.PopMatrix();
            return drawn;
        }

        // a temporary label (never saved) above a marker, facing the camera, its letters about 2 % of the distance high
        private static GameObject Label(string text, Vector3 at, SimRecorder.CameraPose pose)
        {
            float dist = Vector3.Distance(pose.position, at);
            var go = new GameObject("SimuLean capture label") { hideFlags = HideFlags.HideAndDontSave };
            go.transform.SetPositionAndRotation(at + pose.rotation * Vector3.up * (dist * 0.022f), pose.rotation);
            var tm = go.AddComponent<TextMesh>();
            var font = UnityEngine.Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            tm.font = font;
            go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            tm.text = text;
            tm.fontSize = 64;
            tm.characterSize = dist * 0.018f / 6.4f;
            tm.anchor = TextAnchor.LowerCenter;
            tm.color = new Color(0.12f, 0.12f, 0.14f, 1f);
            return go;
        }

        private static float[] Round3(Vector3 v) => new[] { (float)Math.Round(v.x, 2), (float)Math.Round(v.y, 2), (float)Math.Round(v.z, 2) };
    }
}
