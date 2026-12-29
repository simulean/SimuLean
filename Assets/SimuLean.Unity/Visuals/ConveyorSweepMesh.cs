using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SimuLean.Unity
{
    /// <summary>
    /// The bed of a shaped conveyor (<see cref="UnityRollerConveyor"/> with segments, or a surface other than rollers), swept
    /// along its centre line (<see cref="ConveyorShape"/>): each straight is one section of <see cref="RollerConveyorMesh"/>
    /// (its rollers evenly pitched so the last lands at its end), an arc a chain of short sections turned about the
    /// vertical (the rollers fan out round it), an incline one section pitched about its bed top along its slope, standing on vertical floor legs (as does
    /// every level section after a rise).
    /// The surface chooses the section: rollers, close-pitched idle rollers, a belt (the frame and a flat bed) or a slide (a
    /// trough sheet with side walls). Two sub-meshes as the straight bed's — 0 frame / legs / walls, 1 the conveying
    /// surface. Never scaled; the frame is the conveyor's (+Z the run, +Y up).
    /// </summary>
    public static class ConveyorSweepMesh
    {
        /// <summary>Builds the bed of <paramref name="segments"/> with <paramref name="spec"/>'s sizes into
        /// <paramref name="target"/> (cleared) or a new mesh.</summary>
        public static Mesh Build(RollerConveyorSpec spec, IReadOnlyList<ConveyorSegment> segments, ConveyorSurface surface,
                                 Mesh target = null, string name = null)
        {
            var frame = new List<CombineInstance>();
            var bed = new List<CombineInstance>();
            var temporary = new List<Mesh>();
            Vector3 p = Vector3.zero, h = Vector3.forward;
            int piece = 0;

            void AddSection(float length, Vector3 at, Vector3 heading, float slope, bool legs, bool railPosts = true)
            {
                if (!(length > 1e-4f)) return;
                // a section's own legs reach its own base: off the floor (after a rise) or pitched, it stands on floor legs
                bool raised = at.y > 1e-4f || Mathf.Abs(slope) > 1e-6f;
                var s = spec.Clone();
                s.length = length;
                s.centred = false;
                s.legs = legs && spec.legs && !raised;
                s.driveSide = piece == 0 ? spec.driveSide : RollerDriveSide.None;
                // guide-rail posts as the legs: one at each joint (the section before has it), sparse along an arc
                s.guideRailPostAtStart = piece == 0;
                s.guideRailPosts = railPosts;
                if (surface == ConveyorSurface.GravityRoller)
                {
                    s.rollerPitch = Mathf.Max(0.02f, spec.rollerPitch * 0.6f);
                    s.rollerRadius = Mathf.Max(0.004f, spec.rollerRadius * 0.8f);
                    s.driveSide = RollerDriveSide.None;
                }
                Mesh m = surface == ConveyorSurface.Slide ? Slide(s) : RollerConveyorMesh.Build(s, surface == ConveyorSurface.Belt ? 1 : 0);
                temporary.Add(m);
                // pitched about the bed top at its start, so the conveying surface follows the centre line from there
                var rot = Quaternion.LookRotation(heading, Vector3.up) * Quaternion.Euler(-slope * Mathf.Rad2Deg, 0f, 0f);
                Vector3 top = Vector3.up * spec.bedHeight;
                var tr = Matrix4x4.Translate(at + top) * Matrix4x4.Rotate(rot) * Matrix4x4.Translate(-top);
                frame.Add(new CombineInstance { mesh = m, subMeshIndex = 0, transform = tr });
                bed.Add(new CombineInstance { mesh = m, subMeshIndex = 1, transform = tr });
                piece++;
                if (legs && raised && Mathf.Abs(slope) <= 1e-6f)
                {
                    // a level section above its base: floor legs at both ends and every leg spacing between
                    int n = Mathf.Max(1, Mathf.CeilToInt(length / Mathf.Max(0.3f, spec.legSpacing)));
                    float inset = Mathf.Min(0.05f, length / 4f);
                    for (int i = 0; i <= n; i++)
                        AddLeg(at + heading * Mathf.Lerp(inset, length - inset, (float)i / n), heading, spec.bedHeight - spec.frameHeight + at.y);
                }
            }

            // a pair of square legs from the floor (y = 0) up to `top` under the point `at`, flush with the frame as the straight
            // bed's
            void AddLeg(Vector3 at, Vector3 heading, float top)
            {
                if (!(top > 0.05f) || !spec.legs) return;
                float size = Mathf.Clamp(spec.legSize, 0.015f, 0.3f);
                var leg = Box(new Vector3(size, top, size));
                temporary.Add(leg);
                var middle = new Vector3(at.x, top / 2f, at.z);
                var turn = Quaternion.LookRotation(heading, Vector3.up);
                Vector3 aside = turn * Vector3.right * Mathf.Max(0f, (spec.width - size) / 2f);
                foreach (var foot in new[] { middle - aside, middle + aside })
                    frame.Add(new CombineInstance { mesh = leg, subMeshIndex = 0, transform = Matrix4x4.TRS(foot, turn, Vector3.one) });
            }

            if (segments != null)
                foreach (var seg in segments)
                {
                    switch (seg.kind)
                    {
                        case ConveyorSegmentKind.Arc:
                        {
                            float angle = Mathf.Clamp(seg.angle, 0f, 180f), r = Mathf.Max(0f, seg.radius);
                            if (!(angle > 0f) || !(r > 0f)) break;
                            int n = Mathf.Max(1, Mathf.CeilToInt(angle / ConveyorShape.MaxTurnStep));
                            float step = angle / n * (seg.right ? 1f : -1f);
                            Vector3 c = p + Quaternion.Euler(0f, seg.right ? 90f : -90f, 0f) * h * r;
                            float chord = 2f * r * Mathf.Sin(Mathf.Abs(step) * 0.5f * Mathf.Deg2Rad);
                            for (int i = 1; i <= n; i++)
                            {
                                Vector3 np = c + Quaternion.Euler(0f, step * i, 0f) * (p - c);
                                Vector3 a = c + Quaternion.Euler(0f, step * (i - 1), 0f) * (p - c);
                                // legs and rail posts on every third piece of the arc (an arc of short sections would stand on a
                                // forest of them)
                                AddSection(chord, a, (np - a).normalized, 0f, i % 3 == 1, i % 3 == 1 || i == n);
                            }
                            p = c + Quaternion.Euler(0f, step * n, 0f) * (p - c);
                            h = (Quaternion.Euler(0f, step * n, 0f) * h).normalized;
                            break;
                        }
                        case ConveyorSegmentKind.Incline:
                        {
                            float run = Mathf.Max(0f, seg.length);
                            float slope = Mathf.Atan2(seg.rise, Mathf.Max(1e-6f, run));
                            AddSection(seg.CentreLength, p, h, slope, false);
                            // a pitched section stands on vertical legs at its ends
                            AddLeg(p + h * 0.05f, h, spec.bedHeight - spec.frameHeight + p.y);
                            p += h * run + Vector3.up * seg.rise;
                            AddLeg(p - h * 0.05f, h, spec.bedHeight - spec.frameHeight + p.y);
                            break;
                        }
                        default:
                        {
                            float len = Mathf.Max(0f, seg.length);
                            AddSection(len, p, h, 0f, true);
                            p += h * len;
                            break;
                        }
                    }
                }
            if (piece == 0) AddSection(Mathf.Max(0.1f, spec.length), Vector3.zero, Vector3.forward, 0f, true);

            Mesh m0 = new Mesh { indexFormat = IndexFormat.UInt32 }, m1 = new Mesh { indexFormat = IndexFormat.UInt32 };
            m0.CombineMeshes(frame.ToArray(), true, true);
            m1.CombineMeshes(bed.ToArray(), true, true);
            Mesh result = target != null ? target : new Mesh();
            result.Clear();
            if (name != null) result.name = name;
            result.indexFormat = IndexFormat.UInt32;
            result.CombineMeshes(new[] { new CombineInstance { mesh = m0 }, new CombineInstance { mesh = m1 } }, false, false);
            result.RecalculateBounds();
            foreach (var t in temporary) UnityCompat.DestroyObject(t);
            UnityCompat.DestroyObject(m0);
            UnityCompat.DestroyObject(m1);
            return result;
        }

        // a chute section: a trough sheet (sub-mesh 1) between two side walls, on the bed's legs (sub-mesh 0)
        private static Mesh Slide(RollerConveyorSpec s)
        {
            var legs = s.Clone();
            legs.rollerPitch = s.length * 2f;   // one roller nobody sees: the frame and legs of a roller section
            var basis = RollerConveyorMesh.Build(legs, 1);
            float hw = s.width / 2f, wall = Mathf.Max(0.004f, s.frameThickness), wallH = Mathf.Max(0.06f, s.frameHeight);
            var sheet = Box(new Vector3(s.width - 2f * wall, wall, s.length));
            var left = Box(new Vector3(wall, wallH, s.length));
            var right = Box(new Vector3(wall, wallH, s.length));
            var walls = new Mesh { indexFormat = IndexFormat.UInt32 };
            walls.CombineMeshes(new[]
            {
                new CombineInstance { mesh = basis, subMeshIndex = 0 },
                new CombineInstance { mesh = left, transform = Matrix4x4.Translate(new Vector3(-hw + wall / 2f, s.bedHeight + wallH / 2f - wall, s.length / 2f)) },
                new CombineInstance { mesh = right, transform = Matrix4x4.Translate(new Vector3(hw - wall / 2f, s.bedHeight + wallH / 2f - wall, s.length / 2f)) },
            }, true, true);
            var floor = new Mesh { indexFormat = IndexFormat.UInt32 };
            floor.CombineMeshes(new[] { new CombineInstance { mesh = sheet, transform = Matrix4x4.Translate(new Vector3(0f, s.bedHeight - wall / 2f, s.length / 2f)) } }, true, true);
            var result = new Mesh { indexFormat = IndexFormat.UInt32 };
            result.CombineMeshes(new[] { new CombineInstance { mesh = walls }, new CombineInstance { mesh = floor } }, false, false);
            foreach (var x in new[] { basis, sheet, left, right, walls, floor }) UnityCompat.DestroyObject(x);
            return result;
        }

        /// <summary>A box centred on the origin, flat-shaded, one sub-mesh.</summary>
        public static Mesh Box(Vector3 size)
        {
            Vector3 e = size / 2f;
            var v = new List<Vector3>();
            var n = new List<Vector3>();
            var uv = new List<Vector2>();
            var t = new List<int>();
            void Face(Vector3 normal, Vector3 u, Vector3 w)
            {
                int i = v.Count;
                Vector3 c = Vector3.Scale(normal, e);
                Vector3 su = Vector3.Scale(u, e), sw = Vector3.Scale(w, e);
                v.Add(c - su - sw); v.Add(c + su - sw); v.Add(c + su + sw); v.Add(c - su + sw);
                for (int k = 0; k < 4; k++) n.Add(normal);
                uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(1, 0)); uv.Add(new Vector2(1, 1)); uv.Add(new Vector2(0, 1));
                t.Add(i); t.Add(i + 2); t.Add(i + 1); t.Add(i); t.Add(i + 3); t.Add(i + 2);
            }
            Face(Vector3.up, Vector3.right, Vector3.forward);
            Face(Vector3.down, Vector3.forward, Vector3.right);
            Face(Vector3.right, Vector3.forward, Vector3.up);
            Face(Vector3.left, Vector3.up, Vector3.forward);
            Face(Vector3.forward, Vector3.up, Vector3.right);
            Face(Vector3.back, Vector3.right, Vector3.up);
            var m = new Mesh();
            m.SetVertices(v); m.SetNormals(n); m.SetUVs(0, uv); m.SetTriangles(t, 0);
            m.RecalculateBounds();
            return m;
        }
    }
}
