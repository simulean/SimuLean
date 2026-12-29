using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The Recorder through the MCP: <c>simulean_record_shot</c> adds or changes the shots of a scene's
    /// Recorder (placing one when there is none) — one shot, a list of shots in one call (<c>shots</c>), or an automatic
    /// tour of the model (<c>auto=tour</c>, <see cref="RecorderTour"/>) — and answers the shot check
    /// (<see cref="RecorderShotCheck"/>); <c>simulean_record_start</c> checks the shots, then records a take in Play and
    /// <c>simulean_record_status</c> follows it until the MP4 is written — the background pattern of the headless runs.
    /// Recorder settings (captions, live values, size, output) are fields: <c>simulean_set</c>.
    /// </summary>
    public static class SimuLeanRecordCommands
    {
        private const string Tag = "simulean";

        [CliCommand("simulean_record_shot", "Add or change shots of the scene's Recorder (one is placed when there is none): " +
                                            "framing fixed (position/rotation, or fromView = the Scene view's camera), element " +
                                            "(target seen from distance/elevation/azimuth: follows the layout), orbit (the same, " +
                                            "turning orbit degrees), pose (a placed GameObject) or track (follow = a team member or " +
                                            "item@Element followed in the run from distance/elevation/azimuth; object = its stand-in " +
                                            "before it exists); seconds; glide (a smooth curve " +
                                            "from the previous shot); caption title / subtitle; the shot's HUD (hud = a preset or none, kpis shown " +
                                            "first, charts = trend charts, focus = the elements it is about; views = optional " +
                                            "views switched for the shot only). Empty arguments keep the shot's " +
                                            "values (a single space clears a text). shots = many in one call (records with the " +
                                            "same fields; replace=true replaces the whole list), auto=tour = a tour built from the " +
                                            "model (overview, its areas in flow order, an orbit of focus, back to the overview; it " +
                                            "replaces the shots). All or nothing, one undo step. Every answer leads with the shot " +
                                            "check — problems (a take refuses them: a target out of the frame or hidden, the camera " +
                                            "below the floor or inside an object, a caption placeholder that does not resolve) and " +
                                            "warnings (partly out, half hidden, a glide or orbit too fast) — then one row per shot; " +
                                            "without 'shot': the list; check=true: only the check.", Tags = new[] { Tag })]
        public static object RecordShot(
            [CliArg("shot", "Shot name: changed when it exists, added otherwise; empty = list the shots.")] string shot = "",
            [CliArg("framing", "fixed | pose | element | orbit | track (empty = element when an object is given, track when follow is, else " +
                               "unchanged / fixed).")] string framing = "",
            [CliArg("object", "Element / orbit: the framed GameObject (name or path).")] string @object = "",
            [CliArg("distance", "Element / orbit: metres from the framed point.")] string distance = "",
            [CliArg("elevation", "Element / orbit: degrees above the horizon.")] string elevation = "",
            [CliArg("azimuth", "Element / orbit: compass direction the camera looks along (degrees, 0 = +Z, 90 = +X).")] string azimuth = "",
            [CliArg("orbit", "Orbit: degrees turned during the shot (given with an object, the shot is an orbit).")] string orbit = "",
            [CliArg("lookHeight", "Element / orbit: framed point's height above the element (m).")] string lookHeight = "",
            [CliArg("position", "Fixed: camera position 'x,y,z'.")] string position = "",
            [CliArg("rotation", "Fixed: camera rotation 'x,y,z' (Euler degrees).")] string rotation = "",
            [CliArg("pose", "Pose: the GameObject whose position and rotation the camera takes.")] string pose = "",
            [CliArg("fromView", "Take the Scene view's camera: a fixed shot, or with a target its angle and distance.")] bool fromView = false,
            [CliArg("seconds", "Length in seconds of video (auto=tour: of the whole tour, default 30).")] string seconds = "",
            [CliArg("glide", "true = glide from the previous shot, false = cut.")] string glide = "",
            [CliArg("glideSeconds", "Seconds of the glide (0 = the whole shot).")] string glideSeconds = "",
            [CliArg("fov", "Field of view (0 = the recorder's).")] string fov = "",
            [CliArg("clockSpeed", "The clock's speed while the shot lasts, in model time units per second of video (0 = the take's speed or its Speed Profile's).")] string clockSpeed = "",
            [CliArg("title", "Caption title (placeholders {content:Element}, {input:Element}, {output:Element}, {time}, {shot}).")] string title = "",
            [CliArg("subtitle", "Caption subtitle.")] string subtitle = "",
            [CliArg("hud", "The shot's HUD: a preset (Standard, Minimal, Analyst, Presentation; empty = the Recorder's) or none (a clean picture).")] string hud = "",
            [CliArg("kpis", "KPI names or metric paths shown first in the shot's tiles 'oee;Exit.output' (empty = the HUD's pins).")] string kpis = "",
            [CliArg("charts", "Charts of the shot, bottom right: KPI names or metric paths 'oee;Oven.content' (the clock's Series Interval sets the step), or the Dashboard's charts by name (a Gantt needs recordTimeline).")] string charts = "",
            [CliArg("index", "Position in the list (0 = first) to insert or move the shot to; empty = keep / append.")] string index = "",
            [CliArg("remove", "Remove the shot.")] bool remove = false,
            [CliArg("recorder", "The Recorder (name or path; empty = the scene's).")] string recorder = "",
            [CliArg("shots", "Many shots in one call: a JSON array of records with the fields of one shot, e.g. [{\"shot\": \"Overview\", " +
                             "\"framing\": \"fixed\", \"position\": \"0,30,-20\", \"rotation\": \"45,0,0\", \"seconds\": 5}, {\"shot\": \"Press\", " +
                             "\"object\": \"Press\", \"distance\": 8, \"glide\": true, \"title\": \"Press: {content:Press} parts\"}]. Each record " +
                             "adds or changes its shot by name (remove / index as for one shot); all are checked before anything changes.")] string shots = "",
            [CliArg("replace", "With shots: the records become the whole list (the other shots are removed); a record naming a shot " +
                               "of the list before starts from that shot's fields and changes only those it gives.")] bool replace = false,
            [CliArg("auto", "tour = replace the shots with a tour of the model: an overview, its areas in flow order, an orbit of the " +
                            "focus element, back to the overview (seconds = its length, default 30; objects = a part of the model).")] string auto = "",
            [CliArg("focus", "With shot: the elements the shot is about 'A;B' (their badges ringed and named, the others dimmed). auto=tour: " +
                             "the element the tour orbits (empty = the one with the most connections, the furthest along the flow on a tie).")] string focus = "",
            [CliArg("objects", "With shot: the objects the shot frames together 'A;B', or all (every element: the whole model) — an element " +
                               "shot of all of them, looking at their middle; distance fitted unless given. auto=tour: only these objects (empty = every element of the scene).")] string objects = "",
            [CliArg("check", "Only the shot check: per shot the target in the frame or not, hidden or not (by what), the camera below the " +
                             "floor or inside an object, its speed against the limits, the captions' placeholders; changes nothing.")] bool check = false,
            [CliArg("detail", "full = every shot's camera, angles and speeds, and the check's targets.")] string detail = "",
            [CliArg("follow", "Track: what the camera follows in the run — a team member by name ('Robots 3') or item@Element (the first " +
                              "item inside that element, followed through the model until it leaves); object = the stand-in framed " +
                              "before it exists (e.g. the member's home node).")] string follow = "",
            [CliArg("views", "Optional views switched for this shot only, put back after it: 'Congestion Heat Map' shown, '-Element Label' " +
                             "(or 'Name=off') hidden, separated by ';' — a view by its Library name or component type.")] string views = "",
            [CliArg("fit", "Lengthen every glide (and orbit) that moves or turns too fast to the time it needs — within its shot when " +
                           "it fits, else the shot — after the edit, or alone on the list as it is; the answer says what changed.")] bool fit = false)
        {
            var one = new ShotFields
            {
                objects = string.IsNullOrWhiteSpace(auto) ? objects : "",
                shot = shot, framing = framing, target = @object, distance = distance, elevation = elevation, azimuth = azimuth, orbit = orbit,
                lookHeight = lookHeight, position = position, rotation = rotation, pose = pose, fromView = fromView, seconds = seconds,
                glide = glide, glideSeconds = glideSeconds, fov = fov, clockSpeed = clockSpeed, title = title, subtitle = subtitle, index = index, remove = remove,
                hud = hud, kpis = kpis, charts = charts, focus = string.IsNullOrWhiteSpace(auto) ? focus : "", follow = follow, views = views,
            };
            return AgentReply.Of(() => RecordShotOf(one, recorder, shots, replace, auto, focus, objects, check, detail, fit));
        }

        private static object RecordShotOf(ShotFields one, string recorder, string shots, bool replace, string auto, string focus,
                                           string objects, bool check, string detail, bool fit = false)
        {
            string level = (detail ?? "").Trim();
            if (level.Length > 0 && !level.Equals("full", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"detail: '{detail}' is not full (empty = the short answer).");
            bool full = level.Length > 0;
            bool named = !string.IsNullOrWhiteSpace(one.shot), bulk = !string.IsNullOrWhiteSpace(shots), tour = !string.IsNullOrWhiteSpace(auto);
            if (!tour && !named && !string.IsNullOrWhiteSpace(focus))
                throw new ArgumentException("focus: with shot= (the elements it is about) or auto=tour (the element it orbits).");
            if (!tour && !named && !string.IsNullOrWhiteSpace(objects))
                throw new ArgumentException("objects: with shot= (the objects it frames) or auto=tour (a part of the model to tour).");
            if (check && (named || bulk || tour || replace || fit))
                throw new ArgumentException("check=true changes nothing: give it alone (with recorder / detail).");
            if (fit && tour) throw new ArgumentException("fit: auto=tour lengthens its own glides already (smoothed).");

            if (tour)
            {
                if (!auto.Trim().Equals("tour", StringComparison.OrdinalIgnoreCase))
                    throw new ArgumentException($"auto: '{auto}' is not tour.");
                if (named || bulk || one.AnyBesides("seconds"))
                    throw new ArgumentException("auto=tour builds every shot: give only seconds, focus, objects (and recorder).");
                return Tour(recorder, one.seconds, focus, objects, full);
            }
            if (bulk)
            {
                if (named || one.AnyBesides(null))
                    throw new ArgumentException("shots: give the fields inside the records, not beside them (shot, framing… go in each record).");
                return Bulk(recorder, shots, replace, full, fit);
            }
            if (replace) throw new ArgumentException("replace goes with shots (the records that become the whole list).");
            if (named)
            {
                var existing = Existing(recorder);
                var working = new List<SimRecorder.Shot>(existing != null ? existing.shots : new List<SimRecorder.Shot>());
                Edit(working, one, null, Framed(existing));
                var head = new Dictionary<string, object>();
                var r = Commit(existing, working, (one.remove ? "Remove shot " : "Record shot ") + one.shot.Trim(), Fitting(fit, head));
                return Answer(r, full, head, edited: true);
            }
            if (one.AnyBesides(null))
                throw new ArgumentException("shot: name the shot these values are for (or give shots / auto=tour).");
            if (fit)
            {
                var existing = Existing(recorder) ?? throw new ArgumentException("fit: the scene has no Recorder (no shots to fit).");
                var head = new Dictionary<string, object>();
                var r = Commit(existing, new List<SimRecorder.Shot>(existing.shots), "Fit shot speeds", Fitting(true, head));
                return Answer(r, full, head, edited: true);
            }
            // a scene without a Recorder has no shots yet: an empty list, and how to make the first ones
            if (string.IsNullOrWhiteSpace(recorder) && Existing("") == null)
                return new Dictionary<string, object>
                {
                    ["shots"] = new List<object>(),
                    ["note"] = "No Recorder in the scene yet: simulean_record_shot auto=tour (a whole tour) or shot=… / shots=[…] " +
                               "places one with its first shots.",
                };
            var listed = RecorderSession.FindRecorder(recorder);
            return check ? CheckAnswer(listed, full) : Answer(listed, full, null);
        }

        // ── one shot's fields ────────────────────────────────────────────────

        /// <summary>The fields of one shot as given (empty = keep the shot's value).</summary>
        private sealed class ShotFields
        {
            public string shot, framing, target, objects, distance, elevation, azimuth, orbit, lookHeight, position, rotation, pose, seconds,
                          glide, glideSeconds, fov, clockSpeed, title, subtitle, index, hud, kpis, charts, focus, follow, views;
            public bool fromView, remove;

            /// <summary>Whether a field other than the name and <paramref name="except"/> is given.</summary>
            public bool AnyBesides(string except)
            {
                var given = new Dictionary<string, string>
                {
                    ["framing"] = framing, ["object"] = target, ["objects"] = objects, ["distance"] = distance, ["elevation"] = elevation, ["azimuth"] = azimuth,
                    ["orbit"] = orbit, ["lookHeight"] = lookHeight, ["position"] = position, ["rotation"] = rotation, ["pose"] = pose,
                    ["seconds"] = seconds, ["glide"] = glide, ["glideSeconds"] = glideSeconds, ["fov"] = fov, ["clockSpeed"] = clockSpeed, ["title"] = title,
                    ["subtitle"] = subtitle, ["index"] = index, ["hud"] = hud, ["kpis"] = kpis, ["charts"] = charts, ["focus"] = focus,
                    ["follow"] = follow, ["views"] = views,
                };
                return fromView || remove || given.Any(kv => kv.Key != except && !string.IsNullOrEmpty(kv.Value));
            }
        }

        /// <summary>The fields a record of <c>shots</c> takes: the arguments of one shot.</summary>
        private static readonly string[] RecordFields =
        {
            "shot", "framing", "object", "objects", "distance", "elevation", "azimuth", "orbit", "lookHeight", "position", "rotation", "pose",
            "fromView", "seconds", "glide", "glideSeconds", "fov", "clockSpeed", "title", "subtitle", "index", "remove",
            "hud", "kpis", "charts", "focus", "follow", "views",
        };

        /// <summary>Applies <paramref name="f"/> to <paramref name="list"/>: its shot added, changed (a copy put in its place),
        /// moved or removed. A shot new to the list but named in <paramref name="before"/> (the list a replace starts over
        /// from) starts from a copy of that shot: a record giving only some fields keeps the others. Throws on a bad value,
        /// leaving the list's shots themselves untouched.</summary>
        private static void Edit(List<SimRecorder.Shot> list, ShotFields f, List<SimRecorder.Shot> before, (float aspect, float fov) frame)
        {
            string name = (f.shot ?? "").Trim();
            if (name.Length == 0) throw new ArgumentException("shot: give the shot's name.");
            if (!string.IsNullOrWhiteSpace(f.objects) && !string.IsNullOrWhiteSpace(f.target))
                throw new ArgumentException($"Shot '{name}': give object (one) or objects (several), not both.");
            var several = string.IsNullOrWhiteSpace(f.objects) ? null
                        : SimuLeanCommands.IsAllObjects(f.objects) ? ModelLayout.Elements()
                        : f.objects.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0)
                                   .Select(SimuLeanCommands.FindObject).Distinct().ToList();
            if (several != null && several.Count == 0)
                throw new ArgumentException(SimuLeanCommands.IsAllObjects(f.objects) ? $"Shot '{name}': objects=all, but the scene has no elements."
                                                                                      : $"Shot '{name}': objects names none.");
            bool aimed = !string.IsNullOrWhiteSpace(f.target) || several != null;
            int at = list.FindIndex(s => s != null && s.name == name);
            if (f.remove)
            {
                if (at < 0) throw new ArgumentException($"No shot '{name}'. Shots: {string.Join(", ", list.Where(s => s != null).Select(s => s.name))}.");
                list.RemoveAt(at);
                return;
            }
            // a copy, put in place only when every field is valid: a failing call leaves the shot as it was
            var earlier = at < 0 ? before?.FirstOrDefault(s => s != null && s.name == name) : null;
            var sh = at >= 0 ? CopyOf(list[at]) : earlier != null ? CopyOf(earlier) : new SimRecorder.Shot { name = name, glide = list.Count > 0 };

            if (!string.IsNullOrWhiteSpace(f.framing))
            {
                if (!Enum.TryParse(f.framing.Trim(), true, out SimRecorder.ShotFraming kind) || !Enum.IsDefined(typeof(SimRecorder.ShotFraming), kind)
                    || int.TryParse(f.framing.Trim(), out _))
                    throw new ArgumentException($"framing: '{f.framing}' is not fixed, pose, element, orbit or track.");
                sh.framing = kind;
            }
            // follow= names what a tracking shot follows: the shot is one
            else if (!string.IsNullOrWhiteSpace(f.follow)) sh.framing = SimRecorder.ShotFraming.Track;
            // an orbit given with an object turns: an element shot would leave the camera still and its turn unchecked
            else if (Turns(f.orbit) && (aimed || sh.framing == SimRecorder.ShotFraming.Element))
                sh.framing = SimRecorder.ShotFraming.Orbit;
            else if (aimed && sh.framing != SimRecorder.ShotFraming.Orbit && sh.framing != SimRecorder.ShotFraming.Track)
                sh.framing = SimRecorder.ShotFraming.Element;
            else if (!aimed && !string.IsNullOrWhiteSpace(f.pose)) sh.framing = SimRecorder.ShotFraming.Pose;
            if (several != null)
            {
                sh.target = several[0].transform;
                sh.moreTargets = several.Skip(1).Select(o => o.transform).ToList();
            }
            else if (!string.IsNullOrWhiteSpace(f.target)) sh.moreTargets = new List<Transform>();   // one object: only it
            if (!string.IsNullOrWhiteSpace(f.target)) sh.target = SimuLeanCommands.FindObject(f.target).transform;
            if (!string.IsNullOrWhiteSpace(f.pose)) sh.pose = SimuLeanCommands.FindObject(f.pose).transform;
            Number(f.lookHeight, v => sh.lookHeight = v, "lookHeight");
            if (f.fromView)
            {
                var cam = SceneView.lastActiveSceneView != null ? SceneView.lastActiveSceneView.camera : null;
                if (cam == null) throw new InvalidOperationException("No Scene view to take the camera from.");
                if (sh.target != null && sh.framing != SimRecorder.ShotFraming.Fixed && sh.framing != SimRecorder.ShotFraming.Pose)
                    RecorderAuthoring.FrameFromView(sh, cam, sh.target);
                else
                {
                    var v = RecorderAuthoring.FromView(cam, sh.name);
                    sh.framing = SimRecorder.ShotFraming.Fixed;
                    sh.position = v.position;
                    sh.rotation = v.rotation;
                }
            }
            Number(f.distance, v => sh.distance = Mathf.Max(0.5f, v), "distance");
            Number(f.elevation, v => sh.elevation = Mathf.Clamp(v, -10f, 89f), "elevation");
            Number(f.azimuth, v => sh.azimuth = v, "azimuth");
            Number(f.orbit, v => sh.orbitDegrees = v, "orbit");
            Number(f.seconds, v =>
            {
                if (v <= 0f) throw new ArgumentException($"seconds: a shot lasts more than 0 s, not {v.ToString(CultureInfo.InvariantCulture)}.");
                sh.seconds = Mathf.Max(0.1f, v);
            }, "seconds");
            Number(f.glideSeconds, v => sh.glideSeconds = Mathf.Max(0f, v), "glideSeconds");
            Number(f.fov, v => sh.fieldOfView = Mathf.Clamp(v, 0f, 90f), "fov");
            Number(f.clockSpeed, v =>
            {
                if (v < 0f) throw new ArgumentException($"clockSpeed: a speed is 0 (the take's) or more, not {v.ToString(CultureInfo.InvariantCulture)}.");
                sh.speed = v;
            }, "clockSpeed");
            if (!string.IsNullOrWhiteSpace(f.position)) sh.position = Vector(f.position, "position");
            if (!string.IsNullOrWhiteSpace(f.rotation)) sh.rotation = Vector(f.rotation, "rotation");
            if (!string.IsNullOrWhiteSpace(f.glide))
            {
                if (!bool.TryParse(f.glide.Trim(), out bool g)) throw new ArgumentException($"glide: '{f.glide}' is not true or false.");
                sh.glide = g;
            }
            if (!string.IsNullOrEmpty(f.title)) sh.title = f.title.Trim();
            if (!string.IsNullOrEmpty(f.subtitle)) sh.subtitle = f.subtitle.Trim();
            if (!string.IsNullOrEmpty(f.hud))
            {
                if (!SimRecorder.TryShotHud(f.hud, HudPreset.Presentation, out _, out _))
                    throw new ArgumentException($"hud: '{f.hud}' is neither a preset (Standard, Minimal, Analyst, Presentation) nor none.");
                sh.hud = f.hud.Trim();
            }
            if (!string.IsNullOrEmpty(f.kpis)) sh.kpis = string.Join(";", SimRecorder.Names(f.kpis));
            if (!string.IsNullOrEmpty(f.charts)) sh.charts = string.Join(";", SimRecorder.Names(f.charts));
            if (!string.IsNullOrEmpty(f.focus)) sh.focus = string.Join(";", SimRecorder.Names(f.focus));
            if (!string.IsNullOrEmpty(f.follow)) sh.follow = f.follow.Trim();
            if (!string.IsNullOrEmpty(f.views))
            {
                // a single space clears them; every view named must be in the scene
                var switches = ShotViews.Parse(f.views);
                foreach (var sw in switches)
                    if (ShotViews.Find(sw.Name).Count == 0)
                        throw new ArgumentException($"views: no view '{sw.Name}' in the scene (a view by its Library name, e.g. " +
                                                    "Congestion Heat Map, or its component type).");
                sh.views = string.Join(";", switches.Select(x => x.ToString()));
            }
            if (sh.framing == SimRecorder.ShotFraming.Track)
            {
                if (string.IsNullOrWhiteSpace(sh.follow))
                    throw new ArgumentException($"Shot '{sh.name}' is a tracking shot: give follow= (a team member's name, or item@Element).");
                string holder = sh.follow.StartsWith("item@", StringComparison.OrdinalIgnoreCase) ? sh.follow.Substring(5).Trim() : null;
                if (holder != null && SimuLeanCommands.FindObject(holder).GetComponent<SElement>() == null)
                    throw new ArgumentException($"follow: '{holder}' is not an element (item@Element follows the first item inside it).");
            }
            if ((sh.framing == SimRecorder.ShotFraming.Element || sh.framing == SimRecorder.ShotFraming.Orbit) && sh.target == null)
                throw new ArgumentException($"Shot '{sh.name}' frames an element: give its object.");
            if (several != null && (sh.framing == SimRecorder.ShotFraming.Element || sh.framing == SimRecorder.ShotFraming.Orbit))
                FitObjects(sh, several, frame, distanceGiven: !string.IsNullOrWhiteSpace(f.distance), heightGiven: !string.IsNullOrWhiteSpace(f.lookHeight));
            if (sh.framing == SimRecorder.ShotFraming.Pose && sh.pose == null)
                throw new ArgumentException($"Shot '{sh.name}' is a pose shot: give a pose GameObject.");
            int to = -1;
            if (!string.IsNullOrWhiteSpace(f.index) && !int.TryParse(f.index.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out to))
                throw new ArgumentException($"index: '{f.index}' is not a whole number.");

            if (at >= 0) list[at] = sh;
            if (at >= 0 && !string.IsNullOrWhiteSpace(f.index)) list.RemoveAt(at);
            if (at < 0 || !string.IsNullOrWhiteSpace(f.index))
                list.Insert(Mathf.Clamp(string.IsNullOrWhiteSpace(f.index) ? list.Count : to, 0, list.Count), sh);
        }

        // an orbit= that turns the camera (not 0, and a number: a bad one is refused with the other fields)
        private static bool Turns(string orbit)
            => !string.IsNullOrWhiteSpace(orbit) && float.TryParse(orbit.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float v)
               && Mathf.Abs(v) > 1e-3f;

        /// <summary>A shot of several objects framed as <c>simulean_capture</c> frames them: it looks at their middle
        /// (<see cref="SimRecorder.Shot.Anchor"/>) raised to their joint box's centre, at the distance at which every corner of
        /// their boxes fits the picture from the shot's angles (an orbit: at each angle it turns through), unless given.</summary>
        private static void FitObjects(SimRecorder.Shot sh, List<GameObject> objects, (float aspect, float fov) frame, bool distanceGiven, bool heightGiven)
        {
            var boxes = objects.Select(o => ModelLayout.BoundsOf(o) ?? new Bounds(o.transform.position, Vector3.zero)).ToList();
            var all = boxes[0];
            foreach (var b in boxes) all.Encapsulate(b);
            Vector3 anchor = sh.Anchor ?? all.center;
            if (!heightGiven) sh.lookHeight = all.center.y - anchor.y;
            if (distanceGiven) return;
            Vector3 look = anchor + Vector3.up * sh.lookHeight;
            var corners = boxes.SelectMany(b => Enumerable.Range(0, 8).Select(i =>
                new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z))).ToList();
            float fov = sh.fieldOfView > 0f ? sh.fieldOfView : frame.fov;
            float turn = sh.framing == SimRecorder.ShotFraming.Orbit ? sh.orbitDegrees : 0f;
            float d = 0f;
            for (int k = 0; k <= (turn != 0f ? 4 : 0); k++)
                d = Mathf.Max(d, RecorderTour.Fit(look, sh.elevation, sh.azimuth + turn * k / 4f, fov, frame.aspect, corners));
            sh.distance = Mathf.Max(0.5f, d);
        }

        // the picture a shot is framed for: the Recorder's aspect and field of view (a new Recorder's defaults)
        private static (float aspect, float fov) Framed(SimRecorder r) => r != null ? (Aspect(r), r.fieldOfView) : (16f / 9f, 45f);

        // fit=true: the glides and orbits too fast lengthened inside the edit's undo step, said in the answer's head
        private static Action<SimRecorder> Fitting(bool fit, Dictionary<string, object> head)
        {
            if (!fit) return null;
            return rec =>
            {
                var changed = RecorderShotCheck.FitSpeeds(rec, ViewCheck.Occluders.Collect());
                head["fitted"] = changed.Count == 0 ? "every glide and orbit already within the limits"
                    : $"{changed.Count} shot{(changed.Count == 1 ? "" : "s")} lengthened to the speed limits: " + string.Join("; ", changed);
            };
        }

        private static SimRecorder.Shot CopyOf(SimRecorder.Shot shot)
        {
            var copy = (SimRecorder.Shot)typeof(object).GetMethod("MemberwiseClone", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                                                       .Invoke(shot, null);
            copy.moreTargets = shot.moreTargets != null ? new List<Transform>(shot.moreTargets) : new List<Transform>();   // not shared
            return copy;
        }

        // ── many shots, the tour ─────────────────────────────────────────────

        private static object Bulk(string recorder, string shots, bool replace, bool full, bool fit = false)
        {
            JArray records;
            try { records = JArray.Parse(shots); }
            catch (Newtonsoft.Json.JsonException e)
            {
                throw new ArgumentException($"shots: not a JSON array ({e.Message}). Expected e.g. [{{\"shot\": \"Overview\", \"framing\": \"fixed\", " +
                                            "\"position\": \"0,30,-20\", \"rotation\": \"45,0,0\"}, {\"shot\": \"Press\", \"object\": \"Press\"}].");
            }
            var existing = Existing(recorder);
            var working = replace || existing == null ? new List<SimRecorder.Shot>() : new List<SimRecorder.Shot>(existing.shots);
            var before = replace && existing != null ? existing.shots : null;
            var errors = new List<string>();
            for (int i = 0; i < records.Count; i++)
            {
                string label = $"shots[{i}]";
                try
                {
                    if (!(records[i] is JObject o)) throw new ArgumentException("not a record {\"shot\": …}.");
                    var f = FieldsOf(o);
                    label += $" '{f.shot?.Trim()}'";
                    Edit(working, f, before, Framed(existing));
                }
                catch (Exception e) { errors.Add($"{label}: {e.Message}"); }
            }
            if (errors.Count > 0)
                throw new ArgumentException($"shots: {errors.Count} of {records.Count} records are wrong; nothing was changed. " + string.Join(" | ", errors));
            int count = existing?.shots.Count ?? 0;
            int kept = before == null ? 0 : working.Count(s => s != null && before.Any(b => b != null && b.name == s.name));
            var head = new Dictionary<string, object>();
            var r = Commit(existing, working, $"Record {records.Count} shots", Fitting(fit, head));
            if (replace && count > 0)
                head["replaced"] = $"the Recorder's {count} shot{(count == 1 ? "" : "s")}" +
                                   (kept > 0 ? $" ({kept} named again, each from its own fields)" : "");
            return Answer(r, full, head, edited: true);
        }

        // a record's fields: the arguments of one shot, numbers and booleans as JSON values or text
        private static ShotFields FieldsOf(JObject o)
        {
            foreach (var p in o.Properties())
                if (!RecordFields.Contains(p.Name))
                    throw new ArgumentException($"'{p.Name}' is not a field of a shot ({string.Join(", ", RecordFields)})" +
                                                (p.Name == "name" ? ": the shot's name is 'shot'." : "."));
            string T(string key) => Text(o[key]);
            bool B(string key)
            {
                var t = o[key];
                if (t == null || t.Type == JTokenType.Null) return false;
                if (t.Type == JTokenType.Boolean) return (bool)t;
                if (bool.TryParse(Text(t).Trim(), out bool b)) return b;
                throw new ArgumentException($"{key}: '{t}' is not true or false.");
            }
            if (string.IsNullOrWhiteSpace(T("shot"))) throw new ArgumentException("give the shot's name: \"shot\": \"…\".");
            return new ShotFields
            {
                shot = T("shot"), framing = T("framing"), target = T("object"), objects = T("objects"), distance = T("distance"), elevation = T("elevation"),
                azimuth = T("azimuth"), orbit = T("orbit"), lookHeight = T("lookHeight"), position = T("position"), rotation = T("rotation"),
                pose = T("pose"), fromView = B("fromView"), seconds = T("seconds"), glide = T("glide"), glideSeconds = T("glideSeconds"),
                fov = T("fov"), clockSpeed = T("clockSpeed"), title = T("title"), subtitle = T("subtitle"), index = T("index"), remove = B("remove"),
                hud = T("hud"), kpis = T("kpis"), charts = T("charts"), focus = T("focus"), follow = T("follow"), views = T("views"),
            };
        }

        // a JSON value as the text an argument would give ([x, y, z] → "x,y,z")
        private static string Text(JToken t)
        {
            if (t == null || t.Type == JTokenType.Null) return "";
            if (t is JArray a) return string.Join(",", a.Select(Text));
            if (t is JValue v) return Convert.ToString(v.Value, CultureInfo.InvariantCulture) ?? "";
            return t.ToString(Newtonsoft.Json.Formatting.None);
        }

        private static object Tour(string recorder, string seconds, string focus, string objects, bool full)
        {
            float total = RecorderTour.DefaultSeconds;
            Number(seconds, v => total = v, "seconds");
            var subset = string.IsNullOrWhiteSpace(objects) ? null
                       : SimuLeanCommands.NameList(objects).Select(SimuLeanCommands.FindObject).ToList();
            var focusObject = string.IsNullOrWhiteSpace(focus) ? null : SimuLeanCommands.FindObject(focus.Trim());
            var existing = Existing(recorder);
            float fov = existing != null ? existing.fieldOfView : 45f;
            var plan = RecorderTour.Build(total, subset, focusObject, existing != null ? Aspect(existing) : 16f / 9f, fov);
            int before = existing?.shots.Count ?? 0, smoothed = 0;
            ViewCheck.Occluders occluders = null;   // once, after the Recorder is placed: for the smoothing and the answer
            var r = Commit(existing, plan.Shots, "Record tour", rec =>
            {
                occluders = ViewCheck.Occluders.Collect();
                smoothed = RecorderTour.Smooth(rec, occluders);
            });
            var head = new Dictionary<string, object> { ["tour"] = plan.Describe(), ["focus"] = $"{plan.Focus.name}: {plan.FocusWhy}" };
            if (before > 0) head["replaced"] = $"the Recorder's {before} shot{(before == 1 ? "" : "s")}";
            if (smoothed > 0) head["smoothed"] = $"{smoothed} glides lengthened (too fast for their shot otherwise)";
            if (plan.UnknownNote != null) head["note"] = plan.UnknownNote;
            return Answer(r, full, head, occluders, edited: true);
        }

        // ── the take ─────────────────────────────────────────────────────────

        [CliCommand("simulean_record_start", "Record a video of the scene in Play with its Recorder: the shots are checked first and " +
                                             "the take refused when one would spoil it (a target out of the frame or hidden, the " +
                                             "camera below the floor or inside an object, a caption placeholder that does not " +
                                             "resolve; force=true records anyway; warnings are answered). Then the clock is driven to " +
                                             "the start date and the shots are rendered at a fixed frame rate with their captions into " +
                                             "an MP4 (Unity's encoder: nothing to install); Play ends with the take. Returns at once: " +
                                             "poll simulean_record_status. The settings given apply to this take only. A refused take " +
                                             "leaves the editor on the scene that was open. Answer: status 'starting', scene, recorder, " +
                                             "the take as it will be recorded — seconds, fps, width × height (even), frames, startAt —, " +
                                             "output (the folder the take's own folder <scene>_<time> is made in; that folder and the " +
                                             "MP4's path come with simulean_record_status), then forced (the problems recorded anyway) " +
                                             "and warnings.", Tags = new[] { Tag })]
        public static object RecordStart(
            [CliArg("scene", "Scene to open (asset path or name; empty = the open one). Modified scenes must be saved first.")] string scene = "",
            [CliArg("startAt", "The first frame's model time (a number, in the clock's unit: 14400) or model date ('2025-03-11 08:50', the " +
                               "clock needs a start date); empty = the recorder's.")] string startAt = "",
            [CliArg("seconds", "Video length (0 = the shots' total; given, the shots are stretched to it).")] float seconds = 0,
            [CliArg("fps", "Frames per second (0 = the recorder's).")] int fps = 0,
            [CliArg("width", "Frame width (0 = the recorder's).")] int width = 0,
            [CliArg("height", "Frame height (0 = the recorder's).")] int height = 0,
            [CliArg("exitPlay", "Leave Play when the take ends.")] bool exitPlay = true,
            [CliArg("recorder", "The Recorder (name or path; empty = the scene's).")] string recorder = "",
            [CliArg("quality", "Standard | High | Maximum (empty = the recorder's): the MP4's bitrate by the frame size and rate.")] string quality = "",
            [CliArg("bitrateMbps", "MP4 bitrate in Mbps (0 = by the quality).")] float bitrateMbps = 0,
            [CliArg("force", "Record even when the shot check finds problems (they are answered as 'forced').")] bool force = false)
            => AgentReply.Of(() => RecordStartOf(scene, startAt, seconds, fps, width, height, exitPlay, recorder, quality, bitrateMbps, force));

        private static object RecordStartOf(string scene, string startAt, float seconds, int fps, int width, int height, bool exitPlay,
                                            string recorder, string quality, float bitrateMbps, bool force)
        {
            if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("The editor is in Play: stop it first (or poll simulean_record_status).");
            // the shots are checked in the take's scene; a refused take puts the editor back on the scenes open before
            var setup = EditorSceneManager.GetSceneManagerSetup();
            bool opened = !string.IsNullOrWhiteSpace(scene) && OpenForTake(scene.Trim());
            SimRecorder r;
            RecorderShotCheck.Result check;
            List<string> blocking;
            int w, h;
            try
            {
                r = RecorderSession.FindRecorder(recorder);
                // a start the take could not use is refused, not left to a warning in Play
                string first = string.IsNullOrWhiteSpace(startAt) ? r.startAt : startAt;
                var clockNow = UnityCompat.FindAny<UnitySimClock>();
                if (!string.IsNullOrWhiteSpace(first)
                    && !SimRecorder.StartTimeOf(first, clockNow != null ? clockNow.CreateCalendar() : null, out _, out string why))
                    throw new ArgumentException($"startAt: '{first.Trim()}' — {why}.");
                w = width > 0 ? width : r.width;
                h = height > 0 ? height : r.height;
                float scale = seconds > 0 && r.shots.Count > 0 ? seconds / r.TotalSeconds : 1f;
                check = RecorderShotCheck.Of(r, (float)w / Mathf.Max(1, h), scale);
                blocking = check.Blocking;
                if (blocking.Count > 0 && !force)
                    throw new InvalidOperationException($"The take was not started: {blocking.Count} shot problem{(blocking.Count == 1 ? "" : "s")} would spoil it — " +
                                                        string.Join("; ", blocking) + ". Fix the shots (simulean_record_shot; check=true checks them) " +
                                                        "or record anyway with force=true.");
            }
            catch (Exception e) when (opened)
            {
                string back = Restore(setup);
                if (e is ArgumentException) throw new ArgumentException(e.Message + back, e);
                throw new InvalidOperationException(e.Message + back, e);
            }
            var status = RecorderSession.Start(scene, recorder, startAt, seconds, fps, width, height, exitPlay, quality, bitrateMbps);
            var size = SimRecorder.EvenSize(w, h);
            var d = new Dictionary<string, object> { ["status"] = status.status, ["scene"] = status.scene, ["recorder"] = status.recorder };
            d["format"] = FormatOf(r);
            d["seconds"] = (float)Math.Round(status.seconds, 2);
            d["fps"] = fps > 0 ? fps : r.fps;
            d["width"] = size.x;
            d["height"] = size.y;
            d["frames"] = status.totalFrames;
            string start = string.IsNullOrWhiteSpace(startAt) ? r.startAt : startAt.Trim();
            if (!string.IsNullOrWhiteSpace(start)) d["startAt"] = start;
            if (!string.IsNullOrEmpty(status.folder)) d["folder"] = status.folder.Replace('\\', '/');
            // where SimRecorder makes the take's folder (<scene>_<time>): relative to the project, as the take resolves it
            string root = Path.IsPathRooted(r.outputFolder) ? r.outputFolder : Path.Combine(Directory.GetCurrentDirectory(), r.outputFolder);
            d["output"] = root.Replace('\\', '/');
            if (blocking.Count > 0) d["forced"] = blocking;
            var warnings = check.Warnings;
            if (warnings.Count > 0) d["warnings"] = warnings;
            return d;
        }

        /// <summary>What the take writes, by the Recorder's <see cref="SimRecorder.output"/>.</summary>
        internal static string FormatOf(SimRecorder r)
        {
            switch (r.output)
            {
                case SimRecorder.VideoOutput.Mp4: return "Mp4 (an MP4 video, Unity's encoder)";
                case SimRecorder.VideoOutput.Ffmpeg: return "Ffmpeg (JPG frames, encoded into an MP4 by ffmpeg after the take)";
                default: return "Frames (JPG frames only, no video)";
            }
        }

        /// <summary>The warning of a Recorder whose take writes no video (its output Frames), with the change that makes it an MP4.</summary>
        internal static string NotMp4(SimRecorder r)
            => $"the Recorder's output is {FormatOf(r)}: for a video set it first — simulean_set object={r.name} key=output value=Mp4";

        // the scenes open before the take's scene was opened, open again; what the error adds about it
        private static string Restore(SceneSetup[] setup)
        {
            if (setup.Length == 0 || setup.Any(x => string.IsNullOrEmpty(x.path)))
                return " The editor stays on the take's scene: the scene open before was untitled and cannot be reopened.";
            EditorSceneManager.RestoreSceneManagerSetup(setup);
            return $" The editor is back on {string.Join(", ", setup.Select(x => Path.GetFileNameWithoutExtension(x.path)))}.";
        }

        // the take's scene opened before its shots are checked (RecorderSession.Start opens it the same way, then finds it open);
        // true when it switched scene
        private static bool OpenForTake(string scene)
        {
            string path = scene.EndsWith(".unity", StringComparison.OrdinalIgnoreCase) ? scene
                : AssetDatabase.FindAssets("t:Scene " + Path.GetFileNameWithoutExtension(scene)).Select(AssetDatabase.GUIDToAssetPath)
                    .FirstOrDefault(p => Path.GetFileNameWithoutExtension(p) == Path.GetFileNameWithoutExtension(scene));
            if (string.IsNullOrEmpty(path) || AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null)
                throw new ArgumentException($"No scene '{scene}'.");
            if (EditorSceneManager.GetActiveScene().path == path) return false;
            var modified = SimuLeanTestRunner.ModifiedScenes();
            if (modified.Count > 0)
                throw new InvalidOperationException($"Modified scenes are open ({string.Join(", ", modified)}): save them first.");
            EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            return true;
        }

        [CliCommand("simulean_record_status", "The take of simulean_record_start: 'starting', 'approaching' (the clock driven to the " +
                                              "start date), 'recording' (frames / in all), then 'completed' with the MP4's path, " +
                                              "'failed' or 'stopped'. cancel=true ends Play (the video so far is kept); wait=s answers as soon " +
                                              "as the take ends (at most 55 s).", Tags = new[] { Tag })]
        public static System.Threading.Tasks.Task<object> RecordStatus([CliArg("cancel", "Stop the take.")] bool cancel = false,
            [CliArg("wait", "Seconds to wait for the job to end (0 = answer at once; at most 55): the answer comes as soon as it ends, so poll with wait instead of sleeping.")] double wait = 0)
        {
            if (cancel) return System.Threading.Tasks.Task.FromResult<object>(AgentReply.Of(() => RecorderSession.Status(true)));
            return JobWait.Until(() => AgentReply.Run(() => RecorderSession.Status(false)), wait);
        }

        // ── helpers ──────────────────────────────────────────────────────────

        /// <summary>The Recorder named, else the scene's; null when the scene has none (an edit places one once it is valid).</summary>
        private static SimRecorder Existing(string name)
        {
            if (!string.IsNullOrWhiteSpace(name)) return RecorderSession.FindRecorder(name);
            var all = UnityCompat.FindAll<SimRecorder>(true).Where(x => x != null && x.gameObject.scene.IsValid()).ToList();
            return all.Count == 0 ? null : RecorderSession.FindRecorder("");
        }

        /// <summary>Puts <paramref name="shots"/> in the Recorder (placed when there is none) as one undo step; <paramref name="then"/>
        /// adjusts them inside the same step.</summary>
        private static SimRecorder Commit(SimRecorder existing, List<SimRecorder.Shot> shots, string label, Action<SimRecorder> then = null)
        {
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            var r = existing;
            if (r == null)
            {
                SimuLeanCommands.AddElement("Recorder");
                r = RecorderSession.FindRecorder("");
            }
            Undo.RecordObject(r, label);
            r.shots.Clear();
            r.shots.AddRange(shots);
            then?.Invoke(r);
            Undo.CollapseUndoOperations(group);
            Undo.SetCurrentGroupName(label);
            EditorUtility.SetDirty(r);
            EditorSceneManager.MarkSceneDirty(r.gameObject.scene);
            return r;
        }

        private static float Aspect(SimRecorder r) => (float)Mathf.Max(1, r.width) / Mathf.Max(1, r.height);

        /// <summary>The answer of an edit or a listing: the check's problems and warnings first, then the Recorder (its output
        /// format; after an edit, whether the captions' placeholders resolve) and one row per shot (defaults left out).</summary>
        private static object Answer(SimRecorder r, bool full, Dictionary<string, object> head, ViewCheck.Occluders occluders = null,
                                     bool edited = false)
        {
            var result = RecorderShotCheck.Of(r, Aspect(r), 1f, occluders);
            var d = new Dictionary<string, object>();
            result.AddTo(d, cleanLine: false);
            if (head != null) foreach (var kv in head) d[kv.Key] = kv.Value;
            d["recorder"] = r.name;
            d["format"] = FormatOf(r);
            d["seconds"] = R1(r.TotalSeconds);
            if (!string.IsNullOrWhiteSpace(r.startAt)) d["startAt"] = r.startAt;
            if (edited) d["captions"] = RecorderShotCheck.CaptionsLine(r);
            d["shots"] = Rows(r, full, result);
            return d;
        }

        private static object CheckAnswer(SimRecorder r, bool full)
        {
            var result = RecorderShotCheck.Of(r, Aspect(r));
            var d = new Dictionary<string, object>();
            result.AddTo(d, cleanLine: true);
            d["format"] = FormatOf(r);
            if (full) d["shots"] = result.Rows(true);
            return d;
        }

        // one compact row per shot: name, framing, what it frames, start, length; the glide, orbit and title when set
        private static List<object> Rows(SimRecorder r, bool full, RecorderShotCheck.Result check)
        {
            var rows = new List<object>();
            for (int i = 0; i < r.shots.Count; i++)
            {
                var s = r.shots[i];
                if (s == null) { rows.Add(new Dictionary<string, object> { ["shot"] = $"shot {i + 1}", ["framing"] = "empty" }); continue; }
                bool aims = s.framing == SimRecorder.ShotFraming.Element || s.framing == SimRecorder.ShotFraming.Orbit;
                var row = new Dictionary<string, object> { ["shot"] = s.name, ["framing"] = s.framing.ToString().ToLowerInvariant() };
                string what = aims ? string.Join(";", ViewCheck.ShotTargets(s).Select(o => o.name)) : s.framing == SimRecorder.ShotFraming.Pose ? s.pose?.name : null;
                if (what == "") what = null;
                if (what != null) row["object"] = what;
                row["start"] = R1(r.ShotStart(i));
                row["seconds"] = R1(Mathf.Max(0.1f, s.seconds));
                float glide = RecorderShotCheck.GlideSeconds(r, i);
                if (glide > 0f) row["glide"] = R1(glide);
                if (s.speed > 0f) row["clockSpeed"] = s.speed;
                if (s.framing == SimRecorder.ShotFraming.Orbit) row["orbit"] = R1(s.orbitDegrees);
                if (s.framing == SimRecorder.ShotFraming.Track)
                {
                    row["follow"] = s.follow;
                    if (s.target != null) row["object"] = s.target.name;
                }
                if (!string.IsNullOrEmpty(s.title)) row["title"] = s.title;
                if (!string.IsNullOrEmpty(s.hud)) row["hud"] = s.hud;
                if (!string.IsNullOrEmpty(s.kpis)) row["kpis"] = s.kpis;
                if (!string.IsNullOrEmpty(s.charts)) row["charts"] = s.charts;
                if (!string.IsNullOrEmpty(s.focus)) row["focus"] = s.focus;
                if (!string.IsNullOrEmpty(s.views)) row["views"] = s.views;
                if (full)
                {
                    if (!string.IsNullOrEmpty(s.subtitle)) row["subtitle"] = s.subtitle;
                    row["camera"] = Round(r.Framing(i, 0f).position);
                    if (aims)
                    {
                        row["distance"] = (float)Math.Round(s.distance, 2);
                        row["look"] = new[] { R1(s.elevation), R1(s.azimuth) };
                        row["lookHeight"] = (float)Math.Round(s.lookHeight, 2);
                    }
                    if (s.fieldOfView > 0f) row["fov"] = R1(s.fieldOfView);
                    var c = check?.Shots.FirstOrDefault(x => x.Index == i);
                    if (c?.View != null) row["frames"] = c.View.Frames;
                    if (c != null && c.Move > 0.005f) row["move"] = (float)Math.Round(c.Move, 2);
                    if (c != null && c.Turn > 0.05f) row["turn"] = R1(c.Turn);
                }
                rows.Add(row);
            }
            return rows;
        }

        private static float R1(float v) => (float)Math.Round(v, 1);

        private static float[] Round(Vector3 v) => new[] { (float)Math.Round(v.x, 2), (float)Math.Round(v.y, 2), (float)Math.Round(v.z, 2) };

        private static void Number(string text, Action<float> set, string what)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            if (!float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) || float.IsNaN(v) || float.IsInfinity(v))
                throw new ArgumentException($"{what}: '{text}' is not a number.");
            set(v);
        }

        private static Vector3 Vector(string text, string what)
        {
            var parts = text.Split(',').Select(s => s.Trim()).ToArray();
            if (parts.Length != 3 || !parts.All(p => float.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
                throw new ArgumentException($"{what}: '{text}' is not 'x,y,z'.");
            var v = parts.Select(p => float.Parse(p, CultureInfo.InvariantCulture)).ToArray();
            return new Vector3(v[0], v[1], v[2]);
        }
    }
}
