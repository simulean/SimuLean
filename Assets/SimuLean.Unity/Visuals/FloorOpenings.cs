using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The pits in the scene's floors: an object that goes under the ground (a building dock) says which part of the floor
    /// it opens, and every <see cref="SimuLeanFloor"/> of its scene at that height is drawn without it. View only.
    /// </summary>
    public static class FloorOpenings
    {
        /// <summary>How far (m) a floor can lie from an opening's height and still be opened by it.</summary>
        public const float SameLevel = 0.5f;

        private static readonly Dictionary<Component, List<Vector3[]>> openings = new Dictionary<Component, List<Vector3[]>>();

        /// <summary>Raised when an opening appears, changes or goes.</summary>
        public static event Action Changed;

        /// <summary>The openings of <paramref name="owner"/>: convex outlines in world coordinates (replaces its previous ones).</summary>
        public static void Set(Component owner, List<Vector3[]> outlines)
        {
            openings[owner] = outlines;
            Changed?.Invoke();
        }

        public static void Clear(Component owner)
        {
            if (openings.Remove(owner)) Changed?.Invoke();
        }

        /// <summary>The outlines that open <paramref name="floor"/> (a quad laid flat), in its own plane (its local x, y).</summary>
        internal static List<Vector2[]> In(Component floor)
        {
            var list = new List<Vector2[]>();
            foreach (var kv in openings)
            {
                if (kv.Key == null || kv.Key.gameObject.scene != floor.gameObject.scene) continue;
                foreach (var outline in kv.Value)
                {
                    if (Mathf.Abs(outline[0].y - floor.transform.position.y) > SameLevel) continue;
                    var local = Array.ConvertAll(outline, p => (Vector2)floor.transform.InverseTransformPoint(p));
                    if (Area(local) < 0f) Array.Reverse(local);
                    list.Add(local);
                }
            }
            return list;
        }

        /// <summary>The unit square (-0.5 … 0.5) without <paramref name="holes"/> (convex, counter-clockwise), in convex parts;
        /// null when no hole touches it.</summary>
        internal static List<List<Vector2>> Cut(List<Vector2[]> holes)
        {
            var parts = new List<List<Vector2>>
                { new List<Vector2> { new Vector2(-0.5f, -0.5f), new Vector2(0.5f, -0.5f), new Vector2(0.5f, 0.5f), new Vector2(-0.5f, 0.5f) } };
            bool cut = false;
            foreach (var hole in holes)
            {
                var next = new List<List<Vector2>>();
                foreach (var part in parts)
                {
                    var outside = new List<List<Vector2>>();
                    var rest = part;
                    for (int i = 0; i < hole.Length && rest.Count > 2; i++)
                    {
                        Vector2 a = hole[i], b = hole[(i + 1) % hole.Length];
                        var o = Side(rest, a, b, -1f);
                        if (o.Count > 2) outside.Add(o);
                        rest = Side(rest, a, b, 1f);
                    }
                    if (rest.Count > 2 && Area(rest) > 1e-9f) { cut = true; next.AddRange(outside); }
                    else next.Add(part);                                                  // the hole does not reach it: left whole
                }
                parts = next;
            }
            return cut ? parts : null;
        }

        /// <summary>Writes the convex <paramref name="parts"/> of a unit quad into <paramref name="mesh"/>.</summary>
        internal static void Fill(Mesh mesh, List<List<Vector2>> parts)
        {
            var points = new List<Vector3>();
            var uv = new List<Vector2>();
            var triangles = new List<int>();
            foreach (var part in parts)
            {
                int first = points.Count;
                foreach (var p in part) { points.Add(p); uv.Add(p + new Vector2(0.5f, 0.5f)); }
                for (int i = 2; i < part.Count; i++) { triangles.Add(first); triangles.Add(first + i); triangles.Add(first + i - 1); }
            }
            mesh.Clear();
            mesh.SetVertices(points);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
        }

        // the part of a convex outline on the left (side 1) or the right (-1) of the line a → b
        private static List<Vector2> Side(List<Vector2> poly, Vector2 a, Vector2 b, float side)
        {
            var kept = new List<Vector2>();
            Vector2 d = (b - a).normalized;
            float Of(Vector2 p) => side * (d.x * (p.y - a.y) - d.y * (p.x - a.x));
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 p = poly[i], q = poly[(i + 1) % poly.Count];
                float fp = Of(p), fq = Of(q);
                if (fp >= 0f) kept.Add(p);
                if (fp > 0f && fq < 0f || fp < 0f && fq > 0f) kept.Add(Vector2.Lerp(p, q, fp / (fp - fq)));
            }
            return kept;
        }

        internal static float Area(IList<Vector2> p)
        {
            float a = 0f;
            for (int i = 0; i < p.Count; i++)
            {
                Vector2 u = p[i], v = p[(i + 1) % p.Count];
                a += u.x * v.y - v.x * u.y;
            }
            return a / 2f;
        }
    }
}
