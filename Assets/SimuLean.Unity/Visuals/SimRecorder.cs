using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using SimuLean.Results.Charts;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Records a demo video of a scene run (shots as data, fly-paths, captions and the editor's
    /// own H.264 encoder): in Play mode it drives the clock to <see cref="startAt"/> (a model date) without
    /// recording, then renders <see cref="seconds"/> of video at <see cref="fps"/> along its <see cref="shots"/> — a fixed
    /// pose, a placed pose, an element framed from a distance and angle, or an orbit around it; cut, or glided along a
    /// smooth curve through the shots — with captions burnt into the frames (each shot's title, the model date, live
    /// values such as <c>{content:Waiting}</c>). Each frame is 1/fps of playback (<c>Time.captureFramerate</c>), whatever
    /// the machine; playback speed comes from the clock (or a <see cref="SimSpeedProfile"/>). The video is an MP4 written
    /// by Unity's encoder in the editor (nothing to install), or JPG frames encoded by ffmpeg. A view: the run is unchanged.
    /// <para>Files: this one (settings, shot data, state, the clock kept and restored), <c>SimRecorder.Path.cs</c> (shots
    /// and the fly-path), <c>SimRecorder.Captions.cs</c> (caption text and burning), <c>SimRecorder.Take.cs</c> (the take:
    /// approach, capture, read-back, encoding, its timing).</para>
    /// </summary>
    [SimuLeanTool(SimuLeanToolCategories.Visualization, "Recorder",
        Description = "Records a demo video in Play mode: start at a model date, shots framing elements (fly-paths, orbits), captions with model time and live values, MP4.", Order = 51)]
    [AddComponentMenu("SimuLean/Recorder")]
    [DefaultExecutionOrder(10000)]   // renders after the labels and walking people have moved this frame
    public sealed partial class SimRecorder : MonoBehaviour
    {
        public enum ShotFraming
        {
            /// <summary>A fixed camera position and rotation (taken from the Scene view in the inspector).</summary>
            Fixed,
            /// <summary>Where a placed GameObject stands and looks.</summary>
            Pose,
            /// <summary>An element seen from a distance and angle: follows the layout when the element moves.</summary>
            Element,
            /// <summary>Around an element: the angle turns by <see cref="Shot.orbitDegrees"/> during the shot.</summary>
            Orbit,
            /// <summary>A tracking shot: the camera follows a run-time object (<see cref="Shot.follow"/>: a team member's view, or
            /// an item of an element) from a distance and angle, at its speed. Out of Play, and until the object exists, the
            /// shot frames its <see cref="Shot.target"/> (a stand-in such as the member's home node), else the Recorder.</summary>
            Track,
        }

        public enum VideoOutput
        {
            /// <summary>An MP4 by Unity's own encoder in the editor (H.264); a player build falls back to ffmpeg.</summary>
            Mp4,
            /// <summary>JPG frames encoded into an MP4 by ffmpeg (on the PATH or <see cref="ffmpegPath"/>).</summary>
            Ffmpeg,
            /// <summary>Only the JPG frames.</summary>
            Frames,
        }

        /// <summary>The video's quality: its bitrate (bits per pixel per frame) or ffmpeg's constant rate factor.</summary>
        public enum VideoQuality
        {
            /// <summary>Small files (0.12 bit / pixel / frame ≈ 3.3 Mbps at 1280×720, 30 fps; ffmpeg crf 23).</summary>
            Standard,
            /// <summary>Sharp detail in motion (0.3 ≈ 8.3 Mbps at 1280×720, 30 fps; crf 18) — the default.</summary>
            High,
            /// <summary>Near lossless (0.6 ≈ 16.6 Mbps at 1280×720, 30 fps; crf 14).</summary>
            Maximum,
        }

        [Serializable]
        public class Shot
        {
            public string name = "Shot";
            public ShotFraming framing = ShotFraming.Fixed;
            [Tooltip("Fixed: where the camera stands.")]
            public Vector3 position;
            [Tooltip("Fixed: the camera's rotation (Euler angles).")]
            public Vector3 rotation;
            [Tooltip("Pose: where the camera stands and looks (a placed empty GameObject).")]
            public Transform pose;
            [Tooltip("Element / Orbit: the element framed. Track: the stand-in framed out of Play and until the followed object " +
                     "exists (e.g. the member's home node).")]
            public Transform target;
            [Tooltip("Track: what the camera follows in the run — a team member by its name (e.g. 'Robots 3'), or 'item@Element': " +
                     "the first item inside that element when the shot needs it, followed through the model until it leaves.")]
            public string follow = "";
            [Tooltip("Element / Orbit: more objects framed with the target; the camera looks at the middle of all of them " +
                     "(the mean of their positions, lookHeight above it), so the shot follows them when the layout changes.")]
            public List<Transform> moreTargets = new List<Transform>();

            /// <summary>The point an element or orbit shot looks at, before <see cref="lookHeight"/>: its target's position, or
            /// the mean of its target's and <see cref="moreTargets"/>' positions; null without a target.</summary>
            public Vector3? Anchor
            {
                get
                {
                    if (target == null) return null;
                    Vector3 sum = target.position;
                    int n = 1;
                    if (moreTargets != null)
                        foreach (var t in moreTargets)
                            if (t != null) { sum += t.position; n++; }
                    return sum / n;
                }
            }
            [Tooltip("Element / Orbit / Track: camera distance from the framed point (m).")]
            [Min(0.5f)] public float distance = 12f;
            [Tooltip("Element / Orbit: angle above the horizon (degrees).")]
            [Range(-10f, 89f)] public float elevation = 35f;
            [Tooltip("Element / Orbit: compass direction the camera looks along (degrees; 0 = looking along +Z).")]
            public float azimuth;
            [Tooltip("Orbit: degrees turned during the shot (negative = clockwise seen from above).")]
            public float orbitDegrees = 90f;
            [Tooltip("Element / Orbit: the framed point's height above the element's origin (m).")]
            public float lookHeight = 1f;
            [Tooltip("Length of the shot in seconds of video.")]
            [Min(0.1f)] public float seconds = 8f;
            [Tooltip("Glide from where the previous shot ended (a smooth curve through the shots) instead of cutting.")]
            public bool glide;
            [Tooltip("Seconds of the glide (0 = the whole shot); the shot holds — or orbits — for the rest.")]
            [Min(0f)] public float glideSeconds;
            [Tooltip("Field of view (0 = the recorder's).")]
            [Range(0f, 90f)] public float fieldOfView;
            [Tooltip("Clock speed while the shot lasts, in model time units per second of video (0 = the take's speed, or its " +
                     "Speed Profile's). The next shot without one goes back to the take's speed.")]
            [Min(0f)] public float speed;
            [Tooltip("Caption title while the shot lasts (placeholders as the live values).")]
            public string title = "";
            [Tooltip("Caption subtitle.")]
            public string subtitle = "";
            [Tooltip("The HUD of the shot: empty = the Recorder's preset, a preset (Standard, Minimal, Analyst, Presentation), " +
                     "or none (a clean picture: the captions are burnt instead).")]
            public string hud = "";
            [Tooltip("KPI names or metric paths shown first in the shot's tiles, separated by ';' (empty = the HUD's pins).")]
            public string kpis = "";
            [Tooltip("Charts of the shot, bottom right, separated by ';': KPI names or metric paths (their recorded series — the clock's " +
                     "Series Interval sets the step), or the names of the Dashboard's charts (a Gantt needs Record Timeline).")]
            public string charts = "";
            [Tooltip("Elements the shot is about, separated by ';': their badges ringed and named, the others dimmed.")]
            public string focus = "";
            [Tooltip("Optional views switched for the shot only, separated by ';': a view by its Library name or component type " +
                     "(e.g. 'Congestion Heat Map') shown, '-Name' (or 'Name=off') hidden; put back as they were when the shot ends.")]
            public string views = "";
        }

        /// <summary>A shot's list field ('A;B') as its names.</summary>
        public static List<string> Names(string list)
        {
            var names = new List<string>();
            if (string.IsNullOrWhiteSpace(list)) return names;
            foreach (string part in list.Split(';'))
            {
                string n = part.Trim();
                if (n.Length > 0 && !names.Contains(n)) names.Add(n);
            }
            return names;
        }

        /// <summary>A shot's <see cref="Shot.hud"/>: false when it names no preset (an error); <paramref name="none"/> for
        /// none; empty = <paramref name="fallback"/>.</summary>
        public static bool TryShotHud(string hud, HudPreset fallback, out HudPreset preset, out bool none)
        {
            preset = fallback; none = false;
            string h = (hud ?? "").Trim();
            if (h.Length == 0) return true;
            if (string.Equals(h, "none", StringComparison.OrdinalIgnoreCase) || string.Equals(h, "off", StringComparison.OrdinalIgnoreCase)) { none = true; return true; }
            return Enum.TryParse(h, true, out preset) && Enum.IsDefined(typeof(HudPreset), preset);
        }

        /// <summary>A camera position, rotation and field of view.</summary>
        public struct CameraPose
        {
            public Vector3 position;
            public Quaternion rotation;
            public float fieldOfView;
            public CameraPose(Vector3 position, Quaternion rotation, float fieldOfView)
            {
                this.position = position;
                this.rotation = rotation;
                this.fieldOfView = fieldOfView;
            }
        }

        /// <summary>Writes the frames of a take as a video (Unity's encoder in the editor: <see cref="UnityVideoWriter"/>).</summary>
        public interface IVideoWriter : IDisposable
        {
            void AddFrame(Texture2D frame);
        }

        [Tooltip("The first frame's model time (a number, in the clock's unit) or model date (e.g. 2026-03-10 08:45; the clock " +
                 "needs a start date). Empty = when Play starts.")]
        public string startAt = "";
        [Tooltip("The shots, in order; their lengths add up to the video. Empty = 10 s from this object's pose.")]
        public List<Shot> shots = new List<Shot>();
        [Min(1)] public int fps = 30;
        [Tooltip("Frame width in pixels (rounded down to even, as H.264 needs).")]
        [Min(16)] public int width = 1280;
        [Min(16)] public int height = 720;
        [Tooltip("Field of view of the recording camera (a shot can set its own).")]
        [Range(10f, 90f)] public float fieldOfView = 45f;
        [Tooltip("Multisample anti-aliasing of the frames: 1 (off), 2, 4 or 8 samples per pixel (other values round down). " +
                 "Smoother edges; each step renders and stores that many samples per pixel (GPU time and memory), so 8 costs " +
                 "about twice 4 and 1 the least.")]
        [Range(1, 8)] public int antiAliasing = 4;

        [Header("Runtime HUD")]
        [Tooltip("Show the runtime HUD in the frames (its Presentation preset: the KPI tiles, the legend, the shot's title " +
                 "band and the clock, the SimuLean icon), composited on the GPU. Off: the captions below are burnt instead.")]
        public bool showHud = true;
        [Tooltip("The HUD preset of the take.")]
        public HudPreset hudPreset = HudPreset.Presentation;
        [Tooltip("The end card over the take's last seconds (0 = none): the SimuLean wordmark, the title below and the " +
                 "headline KPIs as they stand at the end. Needs the HUD.")]
        [Min(0f)] public float endCardSeconds;
        [Tooltip("The end card's title (empty = the scene's name).")]
        public string endCardTitle = "";
        [Header("Captions")]
        [Tooltip("Burn the shots' titles, the clock and the live values into the frames.")]
        public bool captions = true;
        [Tooltip("Show the model date and time (top right).")]
        public bool showClock = true;
        [Tooltip("Format of {time} and the clock (.NET date format).")]
        public string clockFormat = "ddd d MMM yyyy  HH:mm";
        [Tooltip("Culture of the dates (e.g. es-ES; empty = English).")]
        public string culture = "";
        [Tooltip("Lines shown top left, with live values: {content:Element} (items in it now), {input:Element}, " +
                 "{output:Element}, {time}, {shot}.")]
        public List<string> liveValues = new List<string>();
        [Tooltip("Size of the captions (1 = the default for the frame height).")]
        [Range(0.5f, 2.5f)] public float captionScale = 1f;

        [Header("Output")]
        [Tooltip("Folder of the takes (relative = to the project folder); each take in <scene>_<timestamp>.")]
        public string outputFolder = "Recordings";
        [Tooltip("What a take produces. Mp4: a video by Unity's encoder (default; a player build falls back to ffmpeg). Ffmpeg: JPG frames encoded into an MP4 by ffmpeg. Frames: only the JPG frames.")]
        public VideoOutput output = VideoOutput.Mp4;
        [Tooltip("Video quality: the bitrate of the Mp4 output (by the frame size and rate), ffmpeg's crf. Higher = sharper, bigger files.")]
        public VideoQuality quality = VideoQuality.High;
        [Tooltip("Mp4 bitrate in Mbps (0 = by the quality).")]
        [Min(0f)] public float bitrateMbps;
        [Range(10, 100)] public int jpgQuality = 88;
        [Tooltip("ffmpeg executable of this computer for the Ffmpeg output (empty = 'ffmpeg' on the PATH). A model's file does not take it.")]
        public string ffmpegPath = "";

        /// <summary>True while a recorder drives the clock to its start (a <see cref="SimSpeedProfile"/> waits).</summary>
        public static bool Approaching { get; private set; }

        /// <summary>True while a shot of the running take sets the clock's speed (<see cref="Shot.speed"/>; a
        /// <see cref="SimSpeedProfile"/> waits).</summary>
        public static bool ShotSetsSpeed => Current != null && Current.Recording && Current.shotSpeedSet;

        /// <summary>Unity's video encoder (the editor sets it; null in a player build: the Mp4 output then uses ffmpeg).</summary>
        public static Func<string, int, int, int, uint, IVideoWriter> UnityVideoWriter { get; set; }

        /// <summary>Called at <c>Start</c> before the take (the editor applies a take's settings from the MCP: start date,
        /// length, size).</summary>
        public static Action<SimRecorder> Configure { get; set; }

        /// <summary>A take ended (its video written, or the frames when encoding is left to ffmpeg).</summary>
        public static event Action<SimRecorder> Finished;

        /// <summary>The recorder of the running take (null when none started).</summary>
        public static SimRecorder Current { get; private set; }

        /// <summary>The camera the views turned to the viewer face (element labels, item labels): the take's camera while a
        /// recorder records, else the main camera (they faced <c>Camera.main</c>, away from the take).</summary>
        public static Camera ViewCamera => Current != null && Current.Recording && Current.cam != null ? Current.cam : Camera.main;

        /// <summary>The take's folder once it started (frames.csv, the video or the frames).</summary>
        public string TakeFolder { get; private set; }
        /// <summary>The video once written (null: not yet, frames only, or ffmpeg still encoding).</summary>
        public string VideoPath { get; private set; }
        public bool Recording { get; private set; }
        public bool Done { get; private set; }
        /// <summary>Why the take failed (null when it did not).</summary>
        public string Error { get; private set; }
        /// <summary>Frames handed to the encoder (or written as JPG) so far; the last few rendered frames follow once their
        /// pixels are read back.</summary>
        public int FramesWritten => framesWritten;
        public int TotalFrames => Mathf.Max(1, Mathf.RoundToInt(TotalSeconds * fps));

        private Camera cam;
        private RenderTexture rt;
        private RenderTexture hudTexture;   // the take's HUD, drawn into by its own SimHud
        private SimHud takeHud;
        private int hudShot = -2;     // the shot the take's HUD is set for
        private bool shotHudOff;      // the shot shows no HUD (its captions are burnt)
        private int viewsShot = -2;   // the shot whose views are switched now
        private ShotViews.Applied shotViews;   // what that shot switched, put back when it ends

        // the views of shot i switched (the previous shot's put back first)
        private void TakeShotViews(int i)
        {
            ShotViews.Restore(shotViews);
            shotViews = null;
            viewsShot = i;
            var shot = i >= 0 && i < shots.Count ? shots[i] : null;
            if (shot == null || string.IsNullOrWhiteSpace(shot.views)) return;
            try { shotViews = ShotViews.Apply(ShotViews.Parse(shot.views)); }
            catch (ArgumentException e) { Debug.LogWarning($"[SimuLean] Recorder: shot '{shot.name}': {e.Message}"); }
        }

        private int speedShot = -2;   // the shot whose speed is applied now
        private bool shotSpeedSet;    // that shot set the clock's speed
        private double takeSpeed;     // the take's own speed, given back when a shot without one comes

        // the clock speed of shot i: its own, or the take's back after a shot that set one
        private void TakeShotSpeed(int i)
        {
            speedShot = i;
            var sim = UnitySimClock.Instance;
            if (sim == null) return;
            var shot = i >= 0 && i < shots.Count ? shots[i] : null;
            if (shot != null && shot.speed > 0f)
            {
                if (!shotSpeedSet) takeSpeed = sim.TimeScale;
                sim.TimeScale = shot.speed;
                shotSpeedSet = true;
            }
            else if (shotSpeedSet)
            {
                sim.TimeScale = takeSpeed;
                shotSpeedSet = false;
            }
        }

        private void RestoreShotViews()
        {
            ShotViews.Restore(shotViews);
            shotViews = null;
            viewsShot = -2;
        }
        private Texture2D tex;
        private IVideoWriter writer;
        private int frame, framesWritten;
        private double startTime = double.NaN;

        // the clock's driving settings, kept while the recorder drives it (the approach, the take) and given back after
        // (the approach left the clock at its last approach speed, a frozen video)
        private readonly ClockApproach approach = new ClockApproach();
        /// <summary>A take that cannot reach its start date gives up after this many real seconds without progress.</summary>
        public const float ApproachTimeout = ClockApproach.Timeout;

        private void SaveClock(UnitySimClock sim) => approach.Save(sim);

        private void RestoreClock()
        {
            shotSpeedSet = false;
            speedShot = -2;
            approach.Restore(UnitySimClock.Instance);
        }

        // A Recorder is placed switched off: an enabled one turns every Play by hand into a take (the clock driven to Start
        // At, slowing as it nears it, then frames written to disk). A take from simulean_record_start switches it on for
        // that Play only; tick the component to record by hand.
        private void Reset() => enabled = false;

        private System.Text.StringBuilder log;
        private Dictionary<string, SElement> elements;
        private CultureInfo cultureInfo = CultureInfo.InvariantCulture;
        private int frameWidth, frameHeight;
    }
}
