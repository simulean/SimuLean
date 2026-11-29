using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The scene camera's views through the MCP, without moving the camera through <c>eval</c> or the generic transform tools:
    /// <c>simulean_view</c> sets the <see cref="SimCameraController"/>'s views (its <see cref="SimCameraController.presets"/>,
    /// keys 1–9) with the framing of <c>simulean_capture</c> (<see cref="Frame(ModelLayout.Content, float, float, float, float, float, out Vector3, out float)"/>),
    /// lists them, makes one the reset view (key R: the camera's pose in the scene, which the controller reads when Play
    /// starts) and puts the main camera there. Each view set is checked as text (<see cref="ViewCheck"/>); the answer is the
    /// problems first, then one row per view. Undoable; a scene without a controller gets one on its main camera (the scene set-up's
    /// <see cref="SimuLeanSceneSetup.EnsureCameraController"/>) and nothing else.
    /// </summary>
    public static partial class SimuLeanCommands
    {
        /// <summary>The picture the views are framed and checked for (16:9, the Recorder's 1280 × 720).</summary>
        internal const float ViewAspect = 16f / 9f;

        [CliCommand("simulean_view", "The scene camera's views — the Camera Controller's keys 1–9 and the reset view (key R). With a " +
                                     "view name: set it, framed as simulean_capture frames (the named objects, or the whole model, seen " +
                                     "from an elevation and azimuth at the distance that fits them; an existing view given only angles " +
                                     "is framed again on its own objects at them), or show it when nothing else is given; initial makes it the reset view, " +
                                     "apply=main puts the main camera there now, index reorders (0–8 = keys 1–9), remove removes it. " +
                                     "Without a name: the list (initial=true with framing sets only the reset view). Answers the problems " +
                                     "of the view set (a target out of the frame or hidden, the camera below the floor or inside an " +
                                     "object) or one clean line, then a row per view: key, camera position, angles, what it frames. " +
                                     "Undoable as one step; a scene without a Camera Controller gets one on its main camera (nothing else).",
                     Tags = new[] { Tag })]
        public static object View(
            [CliArg("view", "The view's name (set when new or when framing is given, shown otherwise; empty = list the views).")] string view = "",
            [CliArg("objects", "Objects the view frames 'A;B' (names or paths; kept by the view and framed again when its angles change; empty = the view's own, else the whole model; all = the whole model).")] string objects = "",
            [CliArg("elevation", "Degrees above the horizon, within the controller's pitch limits (5–89 by default; empty = 40, or the view's).")] string elevation = "",
            [CliArg("azimuth", "Compass direction the camera looks along (0 = +Z, 90 = +X; empty = 30, or the view's).")] string azimuth = "",
            [CliArg("distance", "Metres from the framed centre (empty or 0 = fit the objects at the view's angles).")] string distance = "",
            [CliArg("fov", "Vertical field of view of the scene camera in degrees — one for every view (empty = the camera's).")] string fov = "",
            [CliArg("index", "Position in the list, 0–8 = keys 1–9 (empty = keep / append).")] string index = "",
            [CliArg("initial", "Also make it the reset view (key R): the camera's pose in the scene.")] bool initial = false,
            [CliArg("apply", "main = put the main camera at the view now (outside Play this is also the reset view).")] string apply = "",
            [CliArg("remove", "Remove the view.")] bool remove = false,
            [CliArg("detail", "full = every view's pivot and distance, and every target of the check (frame, share of the picture, rays blocked).")] string detail = "")
            => AgentReply.Of(() => ViewOf(view, objects, elevation, azimuth, distance, fov, index, initial, apply, remove, detail));

        private static object ViewOf(string view, string objects, string elevation, string azimuth, string distance, string fov,
                                     string index, bool initial, string apply, bool remove, string detail)
        {
            string name = (view ?? "").Trim();
            bool full = string.Equals(detail?.Trim(), "full", StringComparison.OrdinalIgnoreCase);
            string applyTo = (apply ?? "").Trim();
            if (applyTo.Length > 0 && !applyTo.Equals("main", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"apply: '{apply}' is not main (the main camera).");
            bool applyMain = applyTo.Length > 0;
            bool whole = IsAllObjects(objects);
            var named = string.IsNullOrWhiteSpace(objects) || whole ? new List<GameObject>()
                      : NameList(objects).Select(FindObject).ToList();
            bool framing = whole || named.Count > 0 || IsGiven(elevation) || IsGiven(azimuth) || IsGiven(distance) || IsGiven(fov);
            bool moved = IsGiven(index);
            if (name.Length == 0 && (remove || applyMain || moved))
                throw new ArgumentException("Name the view (view=…).");
            if (name.Length == 0 && framing && !initial)
                throw new ArgumentException("Name the view (view=…), or set only the reset view with initial=true.");
            bool listing = name.Length == 0 && !initial;

            var ctl = FindCameraController();
            if (ctl == null && listing)
                return new { views = new List<object>(), note = "No Camera Controller in the scene: setting a view adds one (the scene set-up)." };
            var notes = new List<string>();
            int undoGroup = Undo.GetCurrentGroup();
            if (ctl == null) ctl = AddCameraController(notes);
            var cam = ctl.GetComponent<Camera>();
            int at = name.Length > 0 ? ctl.presets.FindIndex(p => p != null && p.name == name) : -1;
            bool isNew = name.Length > 0 && at < 0;
            bool changes = remove || moved || initial || framing || isNew;
            if (Application.isPlaying && changes)
                throw new InvalidOperationException("The views are scene data: set them outside Play (apply=main moves the camera in Play).");
            if (remove && at < 0)
                throw new ArgumentException($"No view '{name}'. Views: {ViewNames(ctl)}.");

            var d = new Dictionary<string, object>();
            ViewCheck.Report report = null;
            if (changes || applyMain) Undo.RecordObjects(new Object[] { ctl, cam, cam.transform }, name.Length > 0 ? "View " + name : "Reset view");
            if (remove)
            {
                ctl.presets.RemoveAt(at);
                d["removed"] = name;
            }
            else if (!listing)
            {
                var preset = at >= 0 ? ctl.presets[at] : null;
                // the reset view stands at this view (set with initial=true or apply=main): reframed, the view takes it along
                bool wasReset = preset != null && framing && !Application.isPlaying && IsAt(cam.transform, PoseOf(ctl, cam, preset, out _));
                if (framing || isNew || preset == null)
                    preset = FramedView(ctl, cam, preset, name, named, whole, elevation, azimuth, distance, fov, notes);
                if (isNew) ctl.presets.Add(preset);
                at = ctl.presets.IndexOf(preset);
                if (moved && at >= 0)
                {
                    int to = Mathf.Clamp(ViewInt(index, "index"), 0, ctl.presets.Count - 1);
                    ctl.presets.RemoveAt(at);
                    ctl.presets.Insert(to, preset);
                    at = to;
                }
                var pose = PoseOf(ctl, cam, preset, out float raisedFrom);
                if (raisedFrom > float.MinValue)
                    notes.Add($"the controller keeps the camera {ViewCheck.F(ctl.minHeight)} m above the ground: raised from y {ViewCheck.F(raisedFrom)} m");
                bool follows = wasReset && !initial && !applyMain;
                if (initial || follows || (applyMain && !Application.isPlaying)) cam.transform.SetPositionAndRotation(pose.position, pose.rotation);
                if (applyMain && Application.isPlaying && at >= 0) ctl.GoTo(preset);
                var targets = Targets(preset, notes);   // the view's own: what it frames is what it is checked for
                report = ViewCheck.Check(pose, ViewAspect, targets.Count > 0 ? targets : ModelLayout.Elements(), targets.Count > 0, cam.nearClipPlane);
                if (at >= 0) d["view"] = $"{preset.name} ({KeyOf(ctl, at)})";
                if (initial) d["initial"] = "the reset view (" + ctl.resetKey + ")";
                else if (follows) d["initial"] = $"the reset view ({ctl.resetKey}) moved with it: it stood at this view";
                if (applyMain) d["applied"] = Application.isPlaying ? "main camera (moving there)" : "main camera (also the reset view, " + ctl.resetKey + ")";
            }
            if ((changes || applyMain) && !Application.isPlaying)   // apply=main moves the camera: the reset view changes too
            {
                EditorUtility.SetDirty(ctl);
                EditorUtility.SetDirty(cam);
                EditorUtility.SetDirty(cam.transform);
                EditorSceneManager.MarkSceneDirty(ctl.gameObject.scene);
            }

            Undo.CollapseUndoOperations(undoGroup);   // the controller added and the view: one step

            var answer = new Dictionary<string, object>();
            if (report != null) foreach (var kv in report.Answer(full)) answer[kv.Key] = kv.Value;
            if (notes.Count > 0) answer["notes"] = notes;
            foreach (var kv in d) answer[kv.Key] = kv.Value;
            answer["views"] = ViewRows(ctl, cam, full);
            return answer;
        }

        internal static bool IsGiven(string text) => !string.IsNullOrWhiteSpace(text);

        // the camera's transform stands at the pose (to the cm and a tenth of a degree)
        private static bool IsAt(Transform t, SimRecorder.CameraPose pose)
            => (t.position - pose.position).sqrMagnitude < 1e-4f && Quaternion.Angle(t.rotation, pose.rotation) < 0.1f;

        /// <summary><c>objects=all</c>: the whole model (every element), rather than objects by name.</summary>
        internal static bool IsAllObjects(string objects) => string.Equals(objects?.Trim(), "all", StringComparison.OrdinalIgnoreCase);

        /// <summary>The objects a view frames (<see cref="CameraPreset.targets"/>; empty = the whole model), those deleted since
        /// left out and said in <paramref name="notes"/>.</summary>
        internal static List<GameObject> Targets(CameraPreset preset, List<string> notes = null)
        {
            var list = preset.targets ?? new List<GameObject>();
            int gone = list.Count(t => t == null);
            if (gone > 0 && notes != null && !notes.Any(n => n.StartsWith(preset.name + ": ")))
                notes.Add($"{preset.name}: {gone} of its objects no longer exist" + (gone == list.Count ? " — it frames the whole model" : ""));
            return list.Where(t => t != null).ToList();
        }

        /// <summary>The view framed as <c>simulean_capture</c> frames: the named objects (they become the view's targets;
        /// <paramref name="whole"/> or a new view without them = the whole model, <see cref="CameraPreset.wholeModel"/>), else
        /// the view's own targets or the whole model — an existing view given only angles or a distance is framed again on
        /// them; one whose objects are not known (no targets, not marked whole: set by hand) turns about its own pivot at its
        /// own distance (framing the whole model would change what it shows) — from the elevation (within the
        /// controller's pitch limits) and azimuth given or kept. A field of view given becomes the camera's (one for every view).</summary>
        private static CameraPreset FramedView(SimCameraController ctl, Camera cam, CameraPreset existing, string name, List<GameObject> named,
                                               bool whole, string elevation, string azimuth, string distance, string fov, List<string> notes)
        {
            float f = cam.fieldOfView;
            if (IsGiven(fov))
            {
                f = Mathf.Clamp(ViewNumber(fov, "fov"), 5f, 120f);
                if (Mathf.Abs(f - cam.fieldOfView) > 0.01f)
                {
                    notes.Add($"fov: the camera's {ViewCheck.F(cam.fieldOfView)}° → {ViewCheck.F(f)}°, for every view");
                    cam.fieldOfView = f;
                }
            }
            float elev = IsGiven(elevation) ? ViewNumber(elevation, "elevation") : existing?.pitch ?? 40f;
            float clamped = Mathf.Clamp(elev, ctl.minPitch, ctl.maxPitch);
            if (Mathf.Abs(clamped - elev) > 0.01f)
                notes.Add($"elevation {ViewCheck.F(elev)}° → {ViewCheck.F(clamped)}° (the controller's pitch limits {ViewCheck.F(ctl.minPitch)}–{ViewCheck.F(ctl.maxPitch)}°)");
            elev = clamped;
            float az = IsGiven(azimuth) ? ViewNumber(azimuth, "azimuth") : existing?.yaw ?? 30f;
            float dist = IsGiven(distance) ? ViewNumber(distance, "distance") : -1f;
            if (dist < 0f && IsGiven(distance)) throw new ArgumentException("distance: a view's distance is not negative.");

            var preset = existing ?? new CameraPreset { name = name };
            preset.pitch = elev;
            preset.yaw = az;
            // objects given become the view's targets; without them the view keeps its own (none = the whole model) and is
            // framed again on them: a pivot and distance fitted for another angle can leave them out of the picture
            if (named.Count > 0 || whole || existing == null)
            {
                preset.targets = new List<GameObject>(named);
                preset.wholeModel = named.Count == 0;
            }
            else
            {
                named = Targets(preset);
                if (named.Count == 0 && !preset.wholeModel && dist != 0f)
                {
                    // a view whose objects are not known (its presets set by hand): turned about its own
                    // pivot at its own distance — framing the whole model would change what it shows
                    if (dist > 0f) preset.distance = dist;
                    notes.Add($"{name}: its objects are not known, so it turned about its own pivot; give objects= (or objects=all) " +
                              "to frame them again at these angles");
                    return preset;
                }
            }
            var content = named.Count > 0 ? ModelLayout.OfObjects(named) : ModelLayout.OfModel();
            if (content.IsEmpty) throw new ArgumentException("objects: the scene has no model element to frame; name the objects.");
            Frame(content, elev, az, Mathf.Max(0f, dist), f, ViewAspect, out Vector3 centre, out float fitted);
            preset.pivot = centre;
            preset.distance = Mathf.Max(0.1f, fitted);
            return preset;
        }

        /// <summary>Where the controller puts the camera for <paramref name="preset"/>: its pitch within the limits, at its
        /// distance from the pivot, raised to the controller's minimum height above the ground (<paramref name="raisedFrom"/> =
        /// the height it had, <c>float.MinValue</c> when not raised).</summary>
        private static SimRecorder.CameraPose PoseOf(SimCameraController ctl, Camera cam, CameraPreset preset, out float raisedFrom)
        {
            float pitch = Mathf.Clamp(preset.pitch, ctl.minPitch, ctl.maxPitch);
            var rot = Quaternion.Euler(pitch, preset.yaw, 0f);
            Vector3 pos = preset.pivot - rot * Vector3.forward * Mathf.Max(preset.distance, 0.1f);
            raisedFrom = float.MinValue;
            float lowest = ctl.groundHeight + ctl.minHeight;
            if (pos.y < lowest) { raisedFrom = pos.y; pos.y = lowest; }
            return new SimRecorder.CameraPose(pos, rot, cam.fieldOfView);
        }

        // one row per view: the reset view (outside Play: the camera's pose in the scene), then the presets in key order
        private static List<object> ViewRows(SimCameraController ctl, Camera cam, bool full)
        {
            var rows = new List<object>();
            var occ = ViewCheck.Occluders.Collect();
            var elements = ModelLayout.Elements();
            if (!Application.isPlaying)
            {
                var t = cam.transform;
                var pose = new SimRecorder.CameraPose(t.position, t.rotation, cam.fieldOfView);
                var e = t.eulerAngles;
                rows.Add(ViewRow("reset", ctl.resetKey.ToString(), pose, Mathf.DeltaAngle(0f, e.x), e.y, null, elements, occ, full));
            }
            for (int i = 0; i < ctl.presets.Count; i++)
            {
                var p = ctl.presets[i];
                if (p == null) continue;
                var pose = PoseOf(ctl, cam, p, out _);
                rows.Add(ViewRow(p.name, KeyOf(ctl, i), pose, Mathf.Clamp(p.pitch, ctl.minPitch, ctl.maxPitch), p.yaw, p, elements, occ, full));
            }
            return rows;
        }

        private static object ViewRow(string name, string key, SimRecorder.CameraPose pose, float pitch, float yaw, CameraPreset preset,
                                  List<GameObject> elements, ViewCheck.Occluders occ, bool full)
        {
            var frames = ViewCheck.Check(pose, ViewAspect, elements, false, ViewCheck.DefaultNearPlane, occ, rays: false);
            var row = new Dictionary<string, object>
            {
                ["view"] = name, ["key"] = key, ["camera"] = Round3(pose.position),
                ["look"] = new[] { Round1(pitch), Round1(Mathf.Repeat(yaw, 360f)) }, ["frames"] = frames.Frames,
            };
            if (frames.CameraProblems.Count > 0) row["problems"] = frames.CameraProblems;
            if (full && preset != null)
            {
                row["pivot"] = Round3(preset.pivot);
                row["distance"] = (float)Math.Round(preset.distance, 2);
            }
            return row;
        }

        private static string KeyOf(SimCameraController ctl, int index)
            => index >= 9 ? "no key" : ctl.presetKeys ? (index + 1).ToString(CultureInfo.InvariantCulture) : $"key {index + 1} off";

        private static string ViewNames(SimCameraController ctl)
            => ctl.presets.Count == 0 ? "none" : string.Join(", ", ctl.presets.Where(p => p != null).Select(p => p.name));

        private static float Round1(float v) => (float)Math.Round(v, 1);

        private static float ViewNumber(string text, string what)
        {
            if (!float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) || float.IsNaN(v) || float.IsInfinity(v))
                throw new ArgumentException($"{what}: '{text}' is not a number.");
            return v;
        }

        private static int ViewInt(string text, string what)
        {
            if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
                throw new ArgumentException($"{what}: '{text}' is not a whole number.");
            return v;
        }

        /// <summary>The active scene's Camera Controller (null = none): the views belong to the model's scene, never to another
        /// scene open beside it.</summary>
        internal static SimCameraController FindCameraController()
            => UnityCompat.FindInScene<SimCameraController>(SceneManager.GetActiveScene());

        // the scene set-up's own path for the controller alone (SimuLeanSceneSetup.EnsureCameraController): on the main
        // camera, undoable in the view's step; with a clock, its views are wired to it too, as the set-up wires them
        private static SimCameraController AddCameraController(List<string> notes)
        {
            if (Application.isPlaying)
                throw new InvalidOperationException("No Camera Controller in the scene: add it outside Play (Tools ▸ SimuLean ▸ Set Up Scene).");
            var scene = SceneManager.GetActiveScene();
            if (UnityCompat.FindInScene<Camera>(scene) == null)
                throw new InvalidOperationException($"The scene '{scene.name}' has no camera for the Camera Controller: add a camera (tag MainCamera), " +
                                                    "then Tools ▸ SimuLean ▸ Set Up Scene.");
            var clock = UnityCompat.FindInScene<UnitySimClock>(scene);
            if (clock != null) SimuLeanSceneSetup.AddDefaultViews(clock);
            var ctl = clock != null ? UnityCompat.FindInScene<SimCameraController>(scene) : SimuLeanSceneSetup.EnsureCameraController(scene);
            if (ctl == null) throw new InvalidOperationException("No Camera Controller could be added: Tools ▸ SimuLean ▸ Set Up Scene.");
            notes.Add($"Camera Controller added to {ctl.name}" + (clock != null ? " (the clock's views wired to it)" : ""));
            return ctl;
        }
    }
}
