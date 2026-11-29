using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// What a camera pose shows of its targets, as text, without rendering: for each target whether it is in the frame
    /// (whole, part or out), the share of the picture its projected box covers and what hides it — rays from the camera to
    /// sample points of its box (the centre and the corners pulled towards it) tested against the bounds of the other
    /// renderers (elements, members, decoration), a ray through a box confirmed on that renderer's mesh (an open rack or
    /// frame hides only where its bars are); plus the camera's own problems (below the floor, inside an object's box, a
    /// target closer than the near plane). No colliders: cheap enough to check every shot of a take before Play (a box that
    /// holds the target or the camera — a hall, a rack — is still not counted as hiding it). Used by <c>simulean_view</c>, <c>simulean_capture check=true</c> and the
    /// contact sheet; the Recorder commands reuse <see cref="OfShot"/>. Read-only.
    /// </summary>
    internal static class ViewCheck
    {
        public enum Framing { Whole, Part, Out }

        /// <summary>Renderers wider or deeper than this (m) hide nothing: floors, a site plan (as the camera controller's
        /// picking ignores them, <see cref="SimCameraController.maxPickSize"/>).</summary>
        public const float DefaultMaxOccluderSize = 90f;
        /// <summary>A target is hidden when at least this share of its rays is blocked, half hidden from <see cref="HalfHidden"/>.</summary>
        public const float Hidden = 2f / 3f, HalfHidden = 1f / 3f;
        /// <summary>The corner samples sit this far from the box centre towards each corner (1 = on the corner): a ray to a
        /// corner itself grazes whatever stands next to the target.</summary>
        public const float CornerPull = 0.6f;
        /// <summary>A target in the frame that covers less of the picture than this is too small to be seen.</summary>
        public const float Tiny = 0.001f;
        /// <summary>The near plane when the camera's is not known (Unity's default).</summary>
        public const float DefaultNearPlane = 0.3f;

        // ── the scene's occluders, collected once for many poses ───────────────

        /// <summary>The renderers that can hide a target and the floors, collected once and reused for every pose of a
        /// command (a contact sheet, a shot list).</summary>
        public sealed class Occluders
        {
            internal readonly List<Occluder> Items = new List<Occluder>();
            internal readonly List<Bounds> Floors = new List<Bounds>();
            internal float DefaultGround;

            /// <summary>Every visible renderer of the open scenes but lines, trails, particles, text, temporary objects,
            /// the floor and the renderers larger than <paramref name="maxSize"/> across; the floors are those of
            /// <see cref="SceneFloor.IsFloor(Renderer)"/>.</summary>
            public static Occluders Collect(float maxSize = DefaultMaxOccluderSize)
            {
                var o = new Occluders();
                var controller = UnityCompat.FindAny<SimCameraController>();
                o.DefaultGround = controller != null ? controller.groundHeight : 0f;
                foreach (var r in UnityCompat.FindAll<Renderer>())
                {
                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy || !r.gameObject.scene.IsValid()) continue;
                    if (r is LineRenderer || r is TrailRenderer || r is ParticleSystemRenderer) continue;
                    if ((r.gameObject.hideFlags & HideFlags.HideInHierarchy) != 0) continue;   // a capture's own labels
                    if (r.GetComponent<TextMesh>() != null) continue;
                    var b = r.bounds;
                    var owner = ModelLayout.OwnerOf(r.transform);
                    if (SceneFloor.IsFloor(r, owner)) { o.Floors.Add(b); continue; }
                    if (b.size.x > maxSize || b.size.z > maxSize) continue;
                    o.Items.Add(new Occluder { Box = b, Renderer = r, Owner = OwnerName(r, owner) });
                }
                return o;
            }

            /// <summary>The floor under <paramref name="at"/>: the lowest floor whose footprint holds it, else the lowest
            /// floor, else the camera controller's ground height (0 without one).</summary>
            internal float GroundUnder(Vector3 at) => LayoutCheck.GroundUnder(Floors, DefaultGround, at);

            // the meshes' triangles, read once per command
            private readonly Dictionary<Mesh, (Vector3[] v, int[] t)> meshes = new Dictionary<Mesh, (Vector3[], int[])>();

            /// <summary>Where <paramref name="ray"/> first meets <paramref name="o"/> within <paramref name="max"/>: on its
            /// mesh's triangles when it has a mesh that can be read (an open frame lets a ray through between its bars),
            /// else on its box.</summary>
            internal bool Hit(Occluder o, Ray ray, float max, out float distance)
            {
                distance = float.MaxValue;
                if (!o.Box.IntersectRay(ray, out float boxAt) || boxAt >= max) return false;
                var tris = TrianglesOf(o.Renderer);
                if (tris.v == null) { distance = boxAt; return true; }
                var m = o.Renderer.transform.worldToLocalMatrix;
                Vector3 origin = m.MultiplyPoint3x4(ray.origin), dir = m.MultiplyVector(ray.direction);
                Vector3 far = m.MultiplyPoint3x4(ray.GetPoint(max));
                float span = (far - origin).magnitude;   // the segment's length in the mesh's own units
                if (span < 1e-6f) return false;
                dir /= dir.magnitude;
                float best = float.MaxValue;
                var v = tris.v; var t = tris.t;
                for (int i = 0; i + 2 < t.Length; i += 3)
                    if (RayTriangle(origin, dir, v[t[i]], v[t[i + 1]], v[t[i + 2]], out float d) && d < best && d < span) best = d;
                if (best == float.MaxValue) return false;
                distance = best / span * max;
                return true;
            }

            private (Vector3[] v, int[] t) TrianglesOf(Renderer r)
            {
                if (!(r is MeshRenderer)) return default;
                var mesh = r.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
                if (mesh == null || (!mesh.isReadable && Application.isPlaying) || mesh.vertexCount > MaxMeshVertices) return default;
                if (meshes.TryGetValue(mesh, out var known)) return known;
                (Vector3[], int[]) data = default;
                try { data = (mesh.vertices, mesh.triangles); } catch (Exception) { }
                meshes[mesh] = data;
                return data;
            }
        }

        /// <summary>Meshes with more vertices than this are tested on their box only.</summary>
        private const int MaxMeshVertices = 200000;

        // Möller–Trumbore, both faces
        private static bool RayTriangle(Vector3 o, Vector3 d, Vector3 a, Vector3 b, Vector3 c, out float t)
        {
            t = 0f;
            Vector3 e1 = b - a, e2 = c - a, p = Vector3.Cross(d, e2);
            float det = Vector3.Dot(e1, p);
            if (Mathf.Abs(det) < 1e-9f) return false;
            float inv = 1f / det;
            Vector3 s = o - a;
            float u = Vector3.Dot(s, p) * inv;
            if (u < 0f || u > 1f) return false;
            Vector3 q = Vector3.Cross(s, e1);
            float w = Vector3.Dot(d, q) * inv;
            if (w < 0f || u + w > 1f) return false;
            t = Vector3.Dot(e2, q) * inv;
            return t > 0f;
        }

        internal struct Occluder
        {
            public Bounds Box;
            public Renderer Renderer;
            public string Owner;
        }

        /// <summary>The name an occluder is reported by: its element, its team, the placed model it belongs to (the outermost
        /// prefab instance), else its own object.</summary>
        internal static string OwnerName(Renderer r) => OwnerName(r, ModelLayout.OwnerOf(r.transform));

        private static string OwnerName(Renderer r, MonoBehaviour owner)
        {
            if (owner is SElement || owner is UnityResourceTeam) return owner.name;
            var root = PrefabUtility.GetOutermostPrefabInstanceRoot(r.gameObject);
            return root != null ? root.name : r.gameObject.name;
        }

        // ── the report ─────────────────────────────────────────────────────────

        /// <summary>One target as the pose shows it.</summary>
        public sealed class TargetView
        {
            public GameObject Object;
            public string Name;
            /// <summary>Its box (null: an object without a mesh, checked at its position).</summary>
            public Bounds? Box;
            public Framing Frame;
            /// <summary>Share of the picture its projected box covers (0–1).</summary>
            public float Share;
            /// <summary>Sample rays inside the frame, and how many of them something else blocks.</summary>
            public int Rays, Blocked;
            /// <summary>What blocks them, the most first.</summary>
            public readonly List<string> HiddenBy = new List<string>();
            /// <summary>Metres from the camera to its box (0 = the camera is inside it).</summary>
            public float Distance;

            public float HiddenShare => Rays == 0 ? 0f : (float)Blocked / Rays;
        }

        /// <summary>What a problem of a <see cref="Report"/> is about.</summary>
        public enum ProblemKind { Camera, EmptyFrame, NearPlane, OutOfFrame, PartlyOut, Tiny, Hidden, HalfHidden }

        /// <summary>One problem of a <see cref="Report"/>: its kind, its sentence, the target it is about (null = the camera
        /// or the frame) and whether it spoils the picture.</summary>
        public readonly struct Problem
        {
            public readonly ProblemKind Kind;
            public readonly string Text, Target;
            /// <summary>The picture is spoiled: the camera below the floor or inside an object, a target cut by the near plane,
            /// a view of the model with no element in it; for named targets, one out of the frame or hidden. Partly out, half
            /// hidden, tiny, and the hidden elements of a view of the model (some always stand behind others) are not.</summary>
            public readonly bool Blocking;

            public Problem(ProblemKind kind, string text, string target, bool named)
            {
                Kind = kind; Text = text; Target = target;
                Blocking = kind == ProblemKind.Camera || kind == ProblemKind.EmptyFrame || kind == ProblemKind.NearPlane
                           || (named && (kind == ProblemKind.OutOfFrame || kind == ProblemKind.Hidden));
            }

            public override string ToString() => Text;
        }

        /// <summary>The check of one pose: the camera's problems and each target's view. <see cref="Problems"/> is what an
        /// answer shows by default; <see cref="Answer"/> the whole with <c>full</c>.</summary>
        public sealed class Report
        {
            public SimRecorder.CameraPose Pose;
            public float Aspect;
            /// <summary>The targets were named (out of frame, partly out, half hidden and tiny are problems) rather than
            /// the model's elements seen by a view (only hidden ones and an empty frame are).</summary>
            public bool Named;
            public readonly List<string> CameraProblems = new List<string>();
            public readonly List<TargetView> Targets = new List<TargetView>();

            public int InFrame => Targets.Count(t => t.Frame != Framing.Out);
            public int WholeInFrame => Targets.Count(t => t.Frame == Framing.Whole);

            /// <summary>The problems, the camera's first, then each target's.</summary>
            public List<string> Problems => Issues.Select(p => p.Text).ToList();

            /// <summary>The problems that spoil the picture (<see cref="Problem.Blocking"/>): a take refuses them.</summary>
            public List<string> Blocking => Issues.Where(p => p.Blocking).Select(p => p.Text).ToList();

            /// <summary>The problems with their kind and severity, in the order of <see cref="Problems"/>.</summary>
            public List<Problem> Issues
            {
                get
                {
                    var list = CameraProblems.Select(c => new Problem(ProblemKind.Camera, c, null, Named)).ToList();
                    if (!Named && Targets.Count > 0 && InFrame == 0)
                        list.Add(new Problem(ProblemKind.EmptyFrame, "no model element in the frame", null, Named));
                    foreach (var t in Targets)
                    {
                        if (t.Distance > 0f && t.Frame != Framing.Out && t.Distance < NearPlane)
                            list.Add(new Problem(ProblemKind.NearPlane, $"{t.Name}: closer than the near plane ({F(NearPlane)} m): cut", t.Name, Named));
                        if (Named && t.Frame == Framing.Out) { list.Add(new Problem(ProblemKind.OutOfFrame, $"{t.Name}: out of the frame", t.Name, Named)); continue; }
                        if (Named && t.Frame == Framing.Part) list.Add(new Problem(ProblemKind.PartlyOut, $"{t.Name}: partly out of the frame", t.Name, Named));
                        if (Named && t.Frame != Framing.Out && t.Box != null && t.Share < Tiny)
                            list.Add(new Problem(ProblemKind.Tiny, $"{t.Name}: tiny ({Pct(t.Share)} of the picture)", t.Name, Named));
                        float h = t.HiddenShare;
                        if (t.Rays > 0 && (h >= Hidden || (Named && h >= HalfHidden)))
                            list.Add(new Problem(h >= Hidden ? ProblemKind.Hidden : ProblemKind.HalfHidden,
                                                 $"{t.Name}: {(h >= Hidden ? "hidden" : "half hidden")} by {string.Join(", ", t.HiddenBy.Take(3))} " +
                                                 $"({t.Blocked} of {t.Rays} rays)", t.Name, Named));
                    }
                    return list;
                }
            }

            internal float NearPlane = DefaultNearPlane;

            public bool Clean => Problems.Count == 0;

            /// <summary>What the frame holds of the targets: "all 10 elements", "8 of 10 elements", "Press, Buffer (2 of 10)",
            /// "no element".</summary>
            public string Frames
            {
                get
                {
                    int n = Targets.Count, whole = WholeInFrame, part = InFrame - whole;
                    string what = Named ? "objects" : "elements";
                    if (n == 0) return "no " + what.TrimEnd('s');
                    if (n == 1) return Targets[0].Frame == Framing.Whole ? Targets[0].Name
                                     : Targets[0].Frame == Framing.Part ? Targets[0].Name + " (partly)" : "no " + what.TrimEnd('s');
                    if (whole == n) return $"all {n} {what}";
                    if (whole == 0 && part == 0) return "no " + what.TrimEnd('s');
                    string partly = part > 0 ? $", {part} partly" : "";
                    if (whole > 0 && whole <= 3)
                        return string.Join(", ", Targets.Where(t => t.Frame == Framing.Whole).Select(t => t.Name)) + $" ({whole} of {n}{partly})";
                    return $"{whole} of {n} {what}{partly}";
                }
            }

            /// <summary>One line when clean, else the problems.</summary>
            public string Summary => Clean ? $"clean: {Frames} in the frame, none hidden" : string.Join("; ", Problems);

            /// <summary>The answer: <c>check</c> (one line) when clean, else <c>problems</c>; with <paramref name="full"/> also
            /// every target (frame, share of the picture, rays blocked, by what).</summary>
            public Dictionary<string, object> Answer(bool full = false)
            {
                var d = new Dictionary<string, object>();
                var problems = Problems;
                if (problems.Count > 0) d["problems"] = problems;
                else d["check"] = Summary;
                d["frames"] = Frames;
                if (full)
                    d["targets"] = Targets.Select(t =>
                    {
                        var e = new Dictionary<string, object> { ["name"] = t.Name, ["frame"] = t.Frame.ToString().ToLowerInvariant(),
                                                                 ["share"] = (float)Math.Round(t.Share, 3) };
                        if (t.Rays > 0) e["hidden"] = $"{t.Blocked}/{t.Rays}";
                        if (t.HiddenBy.Count > 0) e["by"] = t.HiddenBy;
                        e["distance"] = R2(t.Distance);
                        return (object)e;
                    }).ToList();
                return d;
            }
        }

        // ── checking ───────────────────────────────────────────────────────────

        /// <summary>The check of <paramref name="pose"/> (its <c>fieldOfView</c>, vertical, degrees) seen in a picture of
        /// <paramref name="aspect"/> (width / height) for <paramref name="targets"/>: named objects
        /// (<paramref name="named"/>) or the model's elements a view frames. <paramref name="occluders"/> = null collects
        /// the scene's now; pass one collection for many poses. <paramref name="rays"/> = false only frames the targets
        /// (what a list of views says each one shows): no occlusion.</summary>
        public static Report Check(SimRecorder.CameraPose pose, float aspect, IEnumerable<GameObject> targets, bool named,
                                   float nearPlane = DefaultNearPlane, Occluders occluders = null, bool rays = true)
        {
            occluders ??= Occluders.Collect();
            var report = new Report { Pose = pose, Aspect = aspect, Named = named, NearPlane = Mathf.Max(0.001f, nearPlane) };
            var proj = new Projection(pose, aspect, report.NearPlane);
            var list = (targets ?? Enumerable.Empty<GameObject>()).Where(t => t != null).Distinct().ToList();
            var boxes = list.Select(go => (go, box: ModelLayout.BoundsOf(go))).ToList();

            // the camera: under the floor, inside something that does not hold the targets as well
            Vector3 eye = pose.position;
            float ground = occluders.GroundUnder(eye);
            if (eye.y < ground - 0.01f)
                report.CameraProblems.Add($"camera below the floor (y {F(eye.y)} m, the floor at {F(ground)} m)");
            var centres = boxes.Select(b => b.box?.center ?? b.go.transform.position).ToList();
            // a box that holds the camera and a target too is a hall or a rack around the view, unless it is the target's
            var inside = occluders.Items.Where(o => o.Box.Contains(eye) && (Own(o, list) || !centres.Any(c => o.Box.Contains(c))))
                                  .Select(o => o.Owner).Distinct().Take(3).ToList();
            if (inside.Count > 0) report.CameraProblems.Add($"camera inside {string.Join(", ", inside)} (its box)");

            foreach (var (go, box) in boxes)
            {
                var view = new TargetView { Object = go, Name = go.name, Box = box };
                report.Targets.Add(view);
                Bounds b = box ?? new Bounds(go.transform.position, Vector3.zero);
                view.Distance = Mathf.Sqrt(b.SqrDistance(eye));
                view.Frame = proj.FrameOf(b, out view.Share);
                if (view.Frame == Framing.Out || !rays) continue;
                Occlusion(view, b, eye, proj, occluders, go);
            }
            return report;
        }

        /// <summary>The check of shot <paramref name="index"/> of <paramref name="recorder"/> at its start: an element or
        /// orbit shot for its target (named), a fixed or pose shot for the model's elements.</summary>
        public static Report OfShot(SimRecorder recorder, int index, float aspect, Occluders occluders = null, float nearPlane = 0.05f)
        {
            var shot = recorder.shots[index];
            var pose = recorder.Framing(index, 0f);
            bool targeted = shot.target != null && (shot.framing == SimRecorder.ShotFraming.Element || shot.framing == SimRecorder.ShotFraming.Orbit);
            return targeted ? Check(pose, aspect, ShotTargets(shot), true, nearPlane, occluders)
                            : Check(pose, aspect, ModelLayout.Elements(), false, nearPlane, occluders);
        }

        /// <summary>What an element or orbit shot frames: its target and its <see cref="SimRecorder.Shot.moreTargets"/>.</summary>
        internal static List<GameObject> ShotTargets(SimRecorder.Shot shot)
        {
            var list = new List<GameObject>();
            if (shot.target != null) list.Add(shot.target.gameObject);
            if (shot.moreTargets != null)
                foreach (var t in shot.moreTargets) if (t != null && !list.Contains(t.gameObject)) list.Add(t.gameObject);
            return list;
        }

        /// <summary>Whether <paramref name="o"/> belongs to one of <paramref name="targets"/> (a target's own renderer).</summary>
        private static bool Own(Occluder o, List<GameObject> targets)
            => targets.Any(t => o.Renderer.transform.IsChildOf(t.transform));

        // the rays to the target's sample points inside the frame, blocked by the boxes of the other renderers between
        private static void Occlusion(TargetView view, Bounds b, Vector3 eye, Projection proj, Occluders occluders, GameObject target)
        {
            var samples = new List<Vector3> { b.center };
            if (b.size.sqrMagnitude > 1e-6f)
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                    samples.Add(b.center + (corner - b.center) * CornerPull);
                }
            // only the boxes near the segments from the camera to the target, not the target's own and not one that holds
            // the camera (an unknown inside: reported as the camera's problem)
            var span = b;
            span.Encapsulate(eye);
            var own = new HashSet<Renderer>(target.GetComponentsInChildren<Renderer>(true));
            var near = occluders.Items.Where(o => !own.Contains(o.Renderer) && o.Box.Intersects(span) && !o.Box.Contains(eye)).ToList();
            var by = new Dictionary<string, int>();
            foreach (var p in samples)
            {
                if (!proj.Inside(p)) continue;
                view.Rays++;
                Vector3 to = p - eye;
                float length = to.magnitude;
                if (length < 1e-4f) continue;
                var ray = new Ray(eye, to / length);
                string first = null;
                float firstAt = float.MaxValue;
                foreach (var o in near)
                {
                    if (o.Box.Contains(p)) continue;   // a box that holds the point (a hall, a rack) cannot say it hides it
                    if (occluders.Hit(o, ray, length - 0.01f, out float d) && d < firstAt) { firstAt = d; first = o.Owner; }
                }
                if (first == null) continue;
                view.Blocked++;
                by[first] = by.TryGetValue(first, out int n) ? n + 1 : 1;
            }
            view.HiddenBy.AddRange(by.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key));
        }

        // ── projection ─────────────────────────────────────────────────────────

        /// <summary>A perspective camera's frustum: camera-space coordinates of a point and the picture's half-tangents.</summary>
        internal readonly struct Projection
        {
            private readonly Vector3 eye;
            private readonly Quaternion inverse;
            private readonly float tanV, tanH, near;

            public Projection(SimRecorder.CameraPose pose, float aspect, float nearPlane)
            {
                eye = pose.position;
                inverse = Quaternion.Inverse(pose.rotation);
                tanV = Mathf.Tan(Mathf.Deg2Rad * Mathf.Clamp(pose.fieldOfView > 0 ? pose.fieldOfView : 40f, 1f, 179f) * 0.5f);
                tanH = tanV * Mathf.Max(0.01f, aspect);
                near = nearPlane;
            }

            public Vector3 Local(Vector3 p) => inverse * (p - eye);

            public bool Inside(Vector3 p)
            {
                var v = Local(p);
                return v.z > near && Mathf.Abs(v.x) <= v.z * tanH && Mathf.Abs(v.y) <= v.z * tanV;
            }

            /// <summary>Whole when every corner is inside the frustum, out when every corner is beyond one of its planes,
            /// else part; <paramref name="share"/> = the picture area its projected box covers.</summary>
            public Framing FrameOf(Bounds b, out float share)
            {
                share = 0f;
                int inside = 0;
                bool allNear = true, allRight = true, allLeft = true, allTop = true, allBottom = true;
                float minU = float.MaxValue, maxU = float.MinValue, minV = float.MaxValue, maxV = float.MinValue;
                for (int i = 0; i < 8; i++)
                {
                    var c = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                    var v = Local(c);
                    bool isIn = v.z > near && Mathf.Abs(v.x) <= v.z * tanH && Mathf.Abs(v.y) <= v.z * tanV;
                    if (isIn) inside++;
                    allNear &= v.z <= near;
                    allRight &= v.x > v.z * tanH;
                    allLeft &= v.x < -v.z * tanH;
                    allTop &= v.y > v.z * tanV;
                    allBottom &= v.y < -v.z * tanV;
                    // a corner behind the near plane projects as if on it: its box reaches the frame's edge
                    float z = Mathf.Max(v.z, near);
                    float u = v.x / (z * tanH), w = v.y / (z * tanV);
                    minU = Mathf.Min(minU, u); maxU = Mathf.Max(maxU, u); minV = Mathf.Min(minV, w); maxV = Mathf.Max(maxV, w);
                }
                if (allNear || allRight || allLeft || allTop || allBottom) return Framing.Out;
                float du = Mathf.Max(0f, Mathf.Min(maxU, 1f) - Mathf.Max(minU, -1f));
                float dv = Mathf.Max(0f, Mathf.Min(maxV, 1f) - Mathf.Max(minV, -1f));
                share = Mathf.Clamp01(du * dv / 4f);
                return inside == 8 ? Framing.Whole : Framing.Part;
            }
        }

        // ── text ───────────────────────────────────────────────────────────────

        internal static string F(float v) => Math.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture);
        private static float R2(float v) => (float)Math.Round(v, 2);
        private static string Pct(float share) => (share * 100f).ToString(share < 0.01f ? "0.##" : "0.#", CultureInfo.InvariantCulture) + " %";
    }
}
