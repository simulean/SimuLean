using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using SimuLean.Results.Charts;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using Debug = UnityEngine.Debug;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace SimuLean.Unity
{
    /// <summary>The Recorder's take: the clock driven to the start date, the frames captured, the video encoded.</summary>
    public sealed partial class SimRecorder
    {
        // ── the take ─────────────────────────────────────────────────────────

        /// <summary>ffmpeg's arguments for the frames of a take (H.264, yuv420p: plays everywhere; crf by the quality).</summary>
        public static string FfmpegArguments(int fps, string framesFolder, string output, VideoQuality quality = VideoQuality.High)
            => string.Format(CultureInfo.InvariantCulture,
                "-y -framerate {0} -i \"{1}\" -c:v libx264 -preset slow -pix_fmt yuv420p -crf {3} -movflags +faststart \"{2}\"",
                fps, Path.Combine(framesFolder, "f_%05d.jpg"), output, quality == VideoQuality.Standard ? 23 : quality == VideoQuality.High ? 18 : 14);

        /// <summary>The Mp4 bitrate in bits per second: <paramref name="mbps"/> when given, else by the quality's bits per
        /// pixel per frame (at least 1 Mbps).</summary>
        public static uint BitRate(int width, int height, int fps, VideoQuality quality, float mbps = 0f)
        {
            if (mbps > 0f) return (uint)Math.Min(uint.MaxValue, mbps * 1e6);
            double bpp = quality == VideoQuality.Standard ? 0.12 : quality == VideoQuality.High ? 0.3 : 0.6;
            return (uint)Math.Min(uint.MaxValue, Math.Max(1e6, (double)width * height * Math.Max(1, fps) * bpp));
        }

        /// <summary>The frame size: at least 16 and even (H.264 encodes 2×2 blocks).</summary>
        public static Vector2Int EvenSize(int w, int h) => new Vector2Int(Mathf.Max(16, w) & ~1, Mathf.Max(16, h) & ~1);

        /// <summary>The model time a take starts at: a number is a model time (in the clock's unit), else a model date (the
        /// clock needs a start date for it); false and why when it is neither.</summary>
        public static bool StartTimeOf(string startAt, SimCalendar calendar, out double time, out string error)
        {
            time = 0; error = null;
            string s = (startAt ?? "").Trim();
            if (double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out time))
            {
                if (time >= 0 && !double.IsInfinity(time)) return true;
                error = "a model time is 0 or more"; return false;
            }
            if (!SimCalendar.TryParseDate(s, out DateTime d)) { error = "neither a model time (a number) nor a date"; return false; }
            if (calendar == null || calendar.IsDefault) { error = "a date needs the clock's start date (or give a model time, a number)"; return false; }
            time = calendar.ToSimTime(d);
            return true;
        }

        private void Start()
        {
            if (!Application.isPlaying) return;
            Configure?.Invoke(this);
            if (!isActiveAndEnabled) return;
            Current = this;
            ResetTracking();
            if (!string.IsNullOrWhiteSpace(startAt) && UnitySimClock.Instance != null)
            {
                if (StartTimeOf(startAt, UnitySimClock.Instance.CreateCalendar(), out double t, out string why)) startTime = t;
                else Debug.LogWarning($"[SimuLean] Recorder: start '{startAt}': {why} — recording from the start.");
            }
        }

        private void LateUpdate()
        {
            if (!Application.isPlaying || Done) return;
            var sim = UnitySimClock.Instance;
            if (sim == null || sim.clock == null) return;
            double now = sim.clock.GetSimulationTime();
            if (!Recording)
            {
                double gap = double.IsNaN(startTime) ? 0 : startTime - now;
                if (gap > ClockApproach.Tolerance)
                {
                    Approach(sim);
                    return;
                }
                try { Begin(sim); }
                catch (Exception e) { Fail("the take could not start: " + e.Message); return; }
            }
            try { Capture(now); }
            catch (Exception e) { Fail("a frame failed: " + e.Message); }
        }

        // Drives the clock to the start date: the paced loop (double-precision anchors; the legacy float timer stalled at
        // tiny speeds) at a speed that covers the gap in about a second, never past it in a frame. The take fails when the
        // date cannot be reached (a date never reached kept the take "approaching" forever).
        private void Approach(UnitySimClock sim)
        {
            if (approach.Toward(sim, startTime, "the start date", Time.unscaledDeltaTime) == ClockApproach.Step.Failed)
            {
                Fail(approach.Error);
                return;
            }
            Approaching = true;
        }

        private void Begin(UnitySimClock sim)
        {
            Approaching = false;
            approach.Release();   // the approach is over: a Speed Profile sets the speed again during the take
            // the take is driven frame by frame (Time.captureFramerate): the legacy loop follows game time, the paced one
            // the wall clock — record with it off, the user's speed back for the take
            SaveClock(sim);
            sim.RunAsFastAsPossible = false;
            sim.FrameBudgetMs = 0f;
            sim.TimeScale = approach.SavedTimeScale;
            Recording = true;
            Current = this;
            var size = EvenSize(width, height);
            frameWidth = size.x;
            frameHeight = size.y;
            try { cultureInfo = string.IsNullOrWhiteSpace(culture) ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(culture.Trim()); }
            catch (CultureNotFoundException) { cultureInfo = CultureInfo.InvariantCulture; Debug.LogWarning($"[SimuLean] Recorder: unknown culture '{culture}'."); }
            string root = Path.IsPathRooted(outputFolder) ? outputFolder : Path.Combine(Directory.GetCurrentDirectory(), outputFolder);
            TakeFolder = Path.Combine(root, $"{gameObject.scene.name}_{DateTime.Now:yyyyMMdd_HHmmss}");
            Directory.CreateDirectory(TakeFolder);
            var go = new GameObject("RecorderCamera") { hideFlags = HideFlags.DontSave };
            cam = go.AddComponent<Camera>();
            cam.enabled = false;
            cam.fieldOfView = fieldOfView;
            cam.nearClipPlane = 0.2f;
            cam.farClipPlane = 2000f;
            int msaa = MsaaSamples(antiAliasing);
            rt = new RenderTexture(frameWidth, frameHeight, 24) { antiAliasing = msaa };
            cam.targetTexture = rt;
            ShowcaseLook.Prepare(cam);
            tex = new Texture2D(frameWidth, frameHeight, TextureFormat.RGBA32, false);
            // the GPU keeps rendering while earlier frames are copied back (a synchronous read stalled it every frame);
            // a multisampled frame is resolved first into a plain texture, which the read-back takes
            asyncReadback = SystemInfo.supportsAsyncGPUReadback;
            if (asyncReadback && msaa > 1) resolved = ResolveTarget(rt);
            readbackError = null;
            framesWritten = 0;
            Timing = new TakeTiming { asyncReadback = asyncReadback, antiAliasing = msaa };
            takeStarted = Stopwatch.GetTimestamp();
            if (captions) ChartTextures.UseResourceFonts();
            // the runtime HUD in the frames: its own panel at the take's size, composited after each render
            var mainHud = showHud ? UnityCompat.FindAny<SimHud>() : null;
            if (showHud && mainHud != null && !mainHud.ForVideo)
            {
                // a stencil buffer: the panels clip their content to rounded corners, which draws nothing without one
                hudTexture = new RenderTexture(frameWidth, frameHeight, 24, RenderTextureFormat.ARGB32) { name = "RecorderHud" };
                hudTexture.Create();
                takeHud = SimHud.CreateForVideo(mainHud, hudTexture, HudProfile.Of(hudPreset), cam);
                hudShot = -2; shotHudOff = false;
            }
            if (output == VideoOutput.Mp4)
            {
                if (UnityVideoWriter != null) writer = UnityVideoWriter(Path.Combine(TakeFolder, "video.mp4"), frameWidth, frameHeight, fps,
                                                                    BitRate(frameWidth, frameHeight, fps, quality, bitrateMbps));
                else Debug.Log("[SimuLean] Recorder: no Unity video encoder outside the editor — frames for ffmpeg instead.");
            }
            log = new System.Text.StringBuilder("frame,sim_time,shot\n");
            frame = 0;
            viewsShot = -2;
            speedShot = -2;
            shotSpeedSet = false;
            Time.captureFramerate = fps;
        }

        private void Capture(double now)
        {
            float t = frame / (float)fps;
            int i = ShotAt(t, out _);
            if (i != viewsShot) TakeShotViews(i);   // the views this shot switches (shown from the next frame on)
            if (i != speedShot) TakeShotSpeed(i);   // the clock speed this shot sets (from the next frame on)
            var pose = PoseAt(t);
            cam.transform.SetPositionAndRotation(pose.position, pose.rotation);
            cam.fieldOfView = pose.fieldOfView;
            long t0 = Stopwatch.GetTimestamp();
            cam.Render();
            UnityCongestionHeatMap.CompositeLegends(rt, frameWidth, frameHeight);   // a screen legend is in no camera's picture
            if (takeHud != null && i != hudShot) TakeShotHud(i);
            if (takeHud != null && !shotHudOff)
            {
                // the take's own clock: a refresh every half second of video, the same frames whatever the machine
                if (frame % Mathf.Max(1, fps / 2) == 0) takeHud.RefreshNow();
                if (captions)
                {
                    var cap = CaptionsAt(t, i);
                    takeHud.SetCaption(i >= 0 && shots.Count > 1 ? $"Shot {i + 1} of {shots.Count}" : "", cap.title, cap.subtitle, cap.clock, cap.title != null ? cap.titleAlpha : 0f);
                }
                float endFrom = TotalSeconds - endCardSeconds;
                if (endCardSeconds > 0f && t >= endFrom)
                    takeHud.SetEndCard(string.IsNullOrWhiteSpace(endCardTitle) ? gameObject.scene.name : endCardTitle.Trim(), (t - endFrom) / 0.6f);
                CompositeHud();
            }
            if (asyncReadback && resolved != null) rt.ResolveAntiAliasedSurface(resolved);
            long t1 = Stopwatch.GetTimestamp();
            Timing.renderMs += Ms(t0, t1);
            // the captions of this frame's moment (clock, live values), burnt once its pixels are back
            var frameCaptions = new FrameCaptions { burn = captions && (takeHud == null || shotHudOff), scale = captionScale };   // the HUD carries them
            if (captions) frameCaptions.text = CaptionsAt(t, i);
            long t2 = Stopwatch.GetTimestamp();
            Timing.captionsMs += Ms(t1, t2);
            if (asyncReadback)
            {
                var buffer = spareBuffers.Count > 0 ? spareBuffers.Pop()
                    : new NativeArray<byte>(frameWidth * frameHeight * 4, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                var request = RequestFrame(ref buffer, resolved != null ? resolved : rt, tex);
                pending.Enqueue(new PendingFrame { pixels = buffer, request = request, captions = frameCaptions });
                Timing.readbackMs += Ms(t2, Stopwatch.GetTimestamp());
                WriteReadFrames(false);
                if (readbackError != null) throw new InvalidOperationException(readbackError);
            }
            else
            {
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, frameWidth, frameHeight), 0, 0);
                RenderTexture.active = prev;
                Timing.readbackMs += Ms(t2, Stopwatch.GetTimestamp());
                WriteFrame(tex.GetRawTextureData<byte>(), frameCaptions, false);
            }
            log.Append(frame).Append(',').Append(now.ToString("R", CultureInfo.InvariantCulture)).Append(',')
               .Append(i >= 0 ? shots[i].name : "").Append('\n');
            if (++frame >= TotalFrames) End();
        }

        // One frame to the encoder (or a JPG), in the order rendered: its captions burnt straight into its pixels — the
        // texture's own data (synchronous read) or a read-back buffer copied into the texture.
        private void WriteFrame(NativeArray<byte> pixels, FrameCaptions c, bool fromBuffer)
        {
            long t0 = Stopwatch.GetTimestamp();
            if (c.burn)
            {
                if (captionBuffer == null) captionBuffer = new CaptionBuffer(frameWidth, frameHeight);
                BurnCaptions(pixels, frameWidth, frameHeight, c.text, c.scale, captionBuffer);
            }
            long t1 = Stopwatch.GetTimestamp();
            Timing.captionsMs += Ms(t0, t1);
            if (fromBuffer) tex.LoadRawTextureData(pixels);
            tex.Apply(false);
            if (writer != null) writer.AddFrame(tex);
            else File.WriteAllBytes(Path.Combine(TakeFolder, $"f_{framesWritten:D5}.jpg"), tex.EncodeToJPG(jpgQuality));
            framesWritten++;
            Timing.encodeMs += Ms(t1, Stopwatch.GetTimestamp());
        }

        // Writes the frames whose pixels are back, oldest first, stopping at the first still on its way (frames reach the
        // encoder in order); waits for the oldest when too many are in flight, and for all of them when the take ends.
        private void WriteReadFrames(bool all)
        {
            if (pending.Count == 0) return;
            long t0 = Stopwatch.GetTimestamp();
            if (all) AsyncGPUReadback.WaitAllRequests();
            double waited = Ms(t0, Stopwatch.GetTimestamp());
            while (pending.Count > 0)
            {
                var p = pending.Peek();
                if (!p.request.done)
                {
                    if (!all && pending.Count <= MaxPendingFrames) break;
                    long w0 = Stopwatch.GetTimestamp();
                    p.request.WaitForCompletion();
                    waited += Ms(w0, Stopwatch.GetTimestamp());
                }
                pending.Dequeue();
                try
                {
                    if (p.request.hasError)
                    {
                        readbackError = $"the pixels of frame {framesWritten} could not be read back from the GPU";
                        DropPendingFrames();
                        break;
                    }
                    WriteFrame(p.pixels, p.captions, true);
                }
                finally { spareBuffers.Push(p.pixels); }
            }
            Timing.readbackMs += waited;
        }

        // The frames still in flight, given up (a failed read-back or encoder): their buffers kept for disposal.
        private void DropPendingFrames()
        {
            if (pending.Count == 0) return;
            AsyncGPUReadback.WaitAllRequests();
            while (pending.Count > 0) spareBuffers.Push(pending.Dequeue().pixels);
        }

        private void ReleaseBuffers()
        {
            DropPendingFrames();
            while (spareBuffers.Count > 0)
            {
                var b = spareBuffers.Pop();
                if (b.IsCreated) b.Dispose();
            }
        }

        private void End()
        {
            Recording = false;
            Done = true;
            if (asyncReadback)
            {
                // the last frames rendered are still on their way back: every one reaches the video
                try { WriteReadFrames(true); }
                catch (Exception e) { if (Error == null) Error = "a frame failed: " + e.Message; }
                if (readbackError != null && Error == null) Error = readbackError;
                ReleaseBuffers();
            }
            captionBuffer = null;   // the take's own: not kept for the rest of the session
            Time.captureFramerate = 0;
            RestoreClock();
            RestoreShotViews();
            if (log != null && TakeFolder != null) File.WriteAllText(Path.Combine(TakeFolder, "frames.csv"), log.ToString());
            if (cam != null) UnityCompat.DestroyObject(cam.gameObject);
            if (rt != null) { rt.Release(); UnityCompat.DestroyObject(rt); }
            if (takeHud != null) UnityCompat.DestroyObject(takeHud.gameObject);
            takeHud = null;
            if (hudTexture != null) { hudTexture.Release(); UnityCompat.DestroyObject(hudTexture); hudTexture = null; }
            if (resolved != null) { resolved.Release(); UnityCompat.DestroyObject(resolved); resolved = null; }
            if (tex != null) UnityCompat.DestroyObject(tex);
            bool encoder = writer != null;
            if (writer != null)
            {
                try
                {
                    writer.Dispose();
                    VideoPath = Path.Combine(TakeFolder, "video.mp4");
                }
                catch (Exception e) { Error = "the encoder failed: " + e.Message; }
                writer = null;
            }
            if (Timing != null)
            {
                Timing.frames = framesWritten;
                Timing.wallSeconds = Ms(takeStarted, Stopwatch.GetTimestamp()) / 1000.0;
                if (TakeFolder != null)
                {
                    try { File.WriteAllText(Path.Combine(TakeFolder, "timing.csv"), TakeTiming.CsvHeader + "\n" + Timing.CsvRow + "\n"); }
                    catch (IOException e) { Debug.LogWarning("[SimuLean] Recorder: timing.csv not written: " + e.Message); }
                }
            }
            string cost = Timing != null ? " — " + Timing.Summary : "";
            if (encoder)
                Debug.Log($"[SimuLean] Recorder: {framesWritten} frames, video {VideoPath ?? "(failed)"}{cost}");
            else
            {
                Debug.Log($"[SimuLean] Recorder: {framesWritten} frames in {TakeFolder}{cost}");
                if (output != VideoOutput.Frames) Encode();
            }
            Finished?.Invoke(this);
        }

        // the HUD's texture drawn over the frame, alpha-blended, on the GPU (no CPU blend)
        // the shot's HUD: its preset (or none), its pinned KPIs, its charts and the elements it is about
        private void TakeShotHud(int i)
        {
            hudShot = i;
            var shot = i >= 0 && i < shots.Count ? shots[i] : null;
            if (!TryShotHud(shot?.hud, hudPreset, out var preset, out shotHudOff)) preset = hudPreset;   // the shot check refuses it first
            if (shotHudOff) return;
            takeHud.SetShot(preset, Names(shot?.kpis), Names(shot?.charts), Names(shot?.focus));
        }

        private void CompositeHud()
        {
            if (hudTexture == null) return;
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            GL.PushMatrix();
            GL.LoadPixelMatrix(0, frameWidth, frameHeight, 0);
            Graphics.DrawTexture(new Rect(0, 0, frameWidth, frameHeight), hudTexture);
            GL.PopMatrix();
            RenderTexture.active = prev;
        }

        /// <summary>A plain (single-sample, no depth) texture of <paramref name="multisampled"/>'s size and colour format, created,
        /// that <c>ResolveAntiAliasedSurface</c> resolves a frame into for the asynchronous read-back.</summary>
        public static RenderTexture ResolveTarget(RenderTexture multisampled)
        {
            var d = multisampled.descriptor;
            d.msaaSamples = 1;
            d.depthStencilFormat = UnityEngine.Experimental.Rendering.GraphicsFormat.None;
            var target = new RenderTexture(d) { name = "RecorderResolve" };
            target.Create();   // the resolve does not create its target, and a read-back of one not created fails
            return target;
        }

        /// <summary>Requests the read-back of a frame into <paramref name="pixels"/> as <paramref name="frame"/>'s format
        /// (as <c>ReadPixels</c> into it: an sRGB frame copied, not converted; rows bottom-up), from <paramref name="source"/>
        /// (the frame's render texture, or its <see cref="ResolveTarget"/> once resolved).</summary>
        public static AsyncGPUReadbackRequest RequestFrame(ref NativeArray<byte> pixels, Texture source, Texture2D frame)
            => AsyncGPUReadback.RequestIntoNativeArray(ref pixels, source, 0, frame.graphicsFormat);

        /// <summary>The multisample count of <see cref="antiAliasing"/>: 1, 2, 4 or 8 (other values round down).</summary>
        public static int MsaaSamples(int samples) => samples >= 8 ? 8 : samples >= 4 ? 4 : samples >= 2 ? 2 : 1;

        private static double Ms(long from, long to) => (to - from) * 1000.0 / Stopwatch.Frequency;

        // a frame rendered whose pixels are on their way back from the GPU, with the captions of its moment
        private struct PendingFrame
        {
            public NativeArray<byte> pixels;
            public AsyncGPUReadbackRequest request;
            public FrameCaptions captions;
        }

        private struct FrameCaptions
        {
            public bool burn;
            public float scale;
            public CaptionText text;
        }

        /// <summary>Frames in flight at most (one buffer each, ~3.7 MB at 1280×720); one more waits for the oldest.</summary>
        private const int MaxPendingFrames = 4;
        private readonly Queue<PendingFrame> pending = new Queue<PendingFrame>();
        private readonly Stack<NativeArray<byte>> spareBuffers = new Stack<NativeArray<byte>>();
        private RenderTexture resolved;
        private CaptionBuffer captionBuffer;
        private bool asyncReadback;
        private string readbackError;
        private long takeStarted;

        /// <summary>The cost of the last take (null before one started): see <see cref="TakeTiming"/>.</summary>
        public TakeTiming Timing { get; private set; }

        /// <summary>
        /// What a take cost to record: its wall time and, summed over the frames, the recorder's own work — the camera's
        /// render (with the MSAA resolve), the read-back (the synchronous read, or issuing the asynchronous requests and
        /// any wait for them), the captions (their text and burning) and the encoding (the frame handed to the video
        /// encoder, or the JPG written). The rest of the wall time is the frame's other work (the run, the editor's views).
        /// Written beside the frames (<c>timing.csv</c>) and given in the take's status.
        /// </summary>
        [Serializable]
        public sealed class TakeTiming
        {
            public int frames, antiAliasing;
            public bool asyncReadback;
            public double wallSeconds, renderMs, readbackMs, captionsMs, encodeMs;

            public double FramesPerSecond => wallSeconds > 0 ? frames / wallSeconds : 0;
            public double MsPerFrame => PerFrame(wallSeconds * 1000.0);
            public double PerFrame(double ms) => frames > 0 ? ms / frames : 0;

            public string Summary => string.Format(CultureInfo.InvariantCulture,
                "{0} frames in {1:0.0} s ({2:0.0} frames/s, {3:0.0} ms/frame): render {4:0.0}, read-back {5:0.0} ({6}), " +
                "captions {7:0.0}, encode {8:0.0} ms/frame; MSAA ×{9}",
                frames, wallSeconds, FramesPerSecond, MsPerFrame, PerFrame(renderMs), PerFrame(readbackMs),
                asyncReadback ? "async" : "sync", PerFrame(captionsMs), PerFrame(encodeMs), antiAliasing);

            public const string CsvHeader = "frames,wall_s,frames_per_s,ms_per_frame,render_ms,readback_ms,captions_ms,encode_ms,readback,msaa";

            public string CsvRow => string.Format(CultureInfo.InvariantCulture, "{0},{1:0.###},{2:0.##},{3:0.###},{4:0.###},{5:0.###},{6:0.###},{7:0.###},{8},{9}",
                frames, wallSeconds, FramesPerSecond, MsPerFrame, PerFrame(renderMs), PerFrame(readbackMs), PerFrame(captionsMs),
                PerFrame(encodeMs), asyncReadback ? "async" : "sync", antiAliasing);
        }

        private void Fail(string why)
        {
            Error = why;
            Debug.LogError("[SimuLean] Recorder: " + why);
            if (Recording) End();
            else
            {
                Done = true;
                Approaching = false;
                RestoreClock();
                RestoreShotViews();
                Finished?.Invoke(this);
            }
        }

        /// <summary>What <paramref name="path"/> starts, or null when it is not started. A scene may come from another person: it
        /// cannot start a file that came with it, nor one of another computer, nor anything that is not ffmpeg.</summary>
        public static string FfmpegProgram(string path)
        {
            path = string.IsNullOrWhiteSpace(path) ? "ffmpeg" : path.Trim();
            if (Regex.IsMatch(path, @"^ffmpeg[\w.\-]*$", RegexOptions.IgnoreCase)) return path;   // one on the PATH
            try
            {
                string full = Path.GetFullPath(path).Replace('\\', '/');
                string models = Path.GetFullPath(Path.Combine(ResultsOutput.ProjectRoot, SimuLeanProjectSettings.Load(ResultsOutput.ProjectRoot).modelsFolder)).Replace('\\', '/').TrimEnd('/') + "/";
                bool ours = Path.GetFileName(full).StartsWith("ffmpeg", StringComparison.OrdinalIgnoreCase) && !full.StartsWith("//")
                            && !full.StartsWith(models, StringComparison.OrdinalIgnoreCase);
                return ours ? full : null;
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is IOException) { return null; }
        }

        private void Encode()
        {
            string exe = FfmpegProgram(ffmpegPath);
            if (exe == null)
            {
                Debug.LogWarning($"[SimuLean] Recorder: '{ffmpegPath}' was not started: Ffmpeg Path takes an ffmpeg program of this computer, outside the models' folder (empty = the one installed). The frames are in {TakeFolder}.");
                return;
            }
            string video = Path.Combine(TakeFolder, "video.mp4");
            try
            {
                var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, FfmpegArguments(fps, TakeFolder, video, quality))
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
                });
                if (p == null) throw new InvalidOperationException("ffmpeg did not start");
                p.EnableRaisingEvents = true;
                p.Exited += (s, e) =>
                {
                    Debug.Log(p.ExitCode == 0 ? $"[SimuLean] Recorder: video {video}" : $"[SimuLean] Recorder: ffmpeg failed ({p.ExitCode}).");
                    p.Dispose();
                };
                p.BeginErrorReadLine();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SimuLean] Recorder: ffmpeg not found or failed ({e.Message}). Encode by hand: ffmpeg {FfmpegArguments(fps, TakeFolder, video, quality)}");
            }
        }

        private void OnDisable()
        {
            // stopped mid-take (Play ended): close the video so far
            if (Recording && !Done)
            {
                Error = "stopped before the end";
                End();
            }
            Approaching = false;
            RestoreClock();
            RestoreShotViews();
        }
    }
}
