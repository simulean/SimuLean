using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using SimuLean.Serialization;
using SimuLean.Transport;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>A track of a transport network as the floor views draw it: its two node ids, their points, whether it is
    /// one-way (from <see cref="From"/> to <see cref="To"/>), its type and the vehicles it holds at once.</summary>
    public struct MarkingTrack
    {
        public string From, To;
        public Vector3 A, B;
        public bool OneWay;
        public TrackType Type;
        public int Capacity;
        /// <summary>Its class: the place of its profile in the network's list (-1 = none).</summary>
        public int Profile;

        /// <summary>The traffic statistics' key of the track: its two node ids in ordinal order (a track counts both
        /// directions, as <c>TrafficControl</c> does).</summary>
        public (string, string) Key => string.CompareOrdinal(From, To) <= 0 ? (From, To) : (To, From);
    }

    /// <summary>
    /// The geometry of the floor views of a transport network (<see cref="UnityNetworkMarkings"/>,
    /// <see cref="UnityCongestionHeatMap"/>): batched meshes — one for the node stickers, one for the chevrons, one for the
    /// lanes — built from the network's model data (<see cref="NetworkConfig"/>), so hundreds of nodes cost one renderer
    /// each, and a generated sticker texture (a 2D-code-like pattern; no art asset). Plain functions of their inputs:
    /// the EditMode tests count and orient what they make.
    /// </summary>
    public static class NetworkMarkingMesh
    {
        /// <summary>The tracks of <paramref name="network"/> with their nodes' points; a track whose node is missing is left
        /// out. A track's capacity is its own, else the network's segment capacity.</summary>
        public static List<MarkingTrack> Tracks(NetworkConfig network)
        {
            var list = new List<MarkingTrack>();
            if (network == null) return list;
            var at = new Dictionary<string, Vector3>();
            foreach (var n in network.Nodes)
                if (n != null && n.Id != null) at[n.Id] = new Vector3((float)n.X, (float)n.Y, (float)n.Z);
            var classes = new Dictionary<string, int>();
            for (int i = 0; i < network.Profiles.Count; i++)
                if (network.Profiles[i]?.Id != null) classes[network.Profiles[i].Id] = i;
            foreach (var t in network.Tracks)
            {
                if (t == null || t.From == null || t.To == null || t.From == t.To) continue;
                if (!at.TryGetValue(t.From, out var a) || !at.TryGetValue(t.To, out var b)) continue;
                list.Add(new MarkingTrack
                {
                    From = t.From, To = t.To, A = a, B = b, OneWay = !t.Bidirectional, Type = t.Type,
                    Capacity = t.Capacity > 0 ? t.Capacity : Math.Max(1, network.SegmentCapacity),
                    Profile = t.Profile != null && classes.TryGetValue(t.Profile, out int c) ? c : -1,
                });
            }
            return list;
        }

        /// <summary>Whether <paramref name="id"/> matches <paramref name="pattern"/>: empty = every id; <c>*</c> any text,
        /// <c>?</c> one character, <c>|</c> alternatives (as <c>simulean_set</c>'s item patterns).</summary>
        public static bool Matches(string pattern, string id)
        {
            if (string.IsNullOrWhiteSpace(pattern)) return true;
            if (id == null) return false;
            foreach (string part in pattern.Split('|'))
            {
                string p = part.Trim();
                if (p.Length == 0) continue;
                string rx = "^" + Regex.Escape(p).Replace("\\*", ".*").Replace("\\?", ".") + "$";
                if (Regex.IsMatch(id, rx)) return true;
            }
            return false;
        }

        // ── stickers ─────────────────────────────────────────────────────────

        /// <summary>One square sticker of <paramref name="size"/> m per point, lying <paramref name="height"/> m above it,
        /// UVs 0–1 (the sticker texture), coloured <paramref name="color"/>. Points are in the frame the mesh is drawn in.</summary>
        public static Mesh Stickers(IList<Vector3> points, float size, float height, Color color)
        {
            var v = new List<Vector3>(points.Count * 4);
            var uv = new List<Vector2>(points.Count * 4);
            var t = new List<int>(points.Count * 6);
            float h = Mathf.Max(0.01f, size) * 0.5f;
            foreach (var p in points)
            {
                Vector3 c = p + Vector3.up * height;
                Quad(v, t, c + new Vector3(-h, 0, -h), c + new Vector3(h, 0, -h), c + new Vector3(h, 0, h), c + new Vector3(-h, 0, h));
                uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(1, 0)); uv.Add(new Vector2(1, 1)); uv.Add(new Vector2(0, 1));
            }
            return Finish("NetworkStickers", v, t, uv, Fill(v.Count, color));
        }

        // ── chevrons ─────────────────────────────────────────────────────────

        /// <summary>Where the chevrons of a track go, each with the direction it points: along a one-way track from
        /// <see cref="MarkingTrack.From"/> to <see cref="MarkingTrack.To"/>; a two-way track gets a pair pointing each way
        /// (each off to its right by <paramref name="pairOffset"/>) only when <paramref name="twoWay"/>. One chevron in the
        /// middle of the track when <paramref name="spacing"/> is 0, else one every <paramref name="spacing"/> m centred on it.</summary>
        public static List<(Vector3 at, Vector3 dir)> ChevronPlaces(MarkingTrack track, float spacing, bool twoWay, float pairOffset)
        {
            var list = new List<(Vector3, Vector3)>();
            Vector3 d = track.B - track.A; d.y = 0f;
            float length = d.magnitude;
            if (length < 1e-4f) return list;
            Vector3 dir = d / length;
            if (!track.OneWay && !twoWay) return list;
            int n = spacing > 0f ? Mathf.Max(1, Mathf.FloorToInt(length / spacing)) : 1;
            float step = spacing > 0f ? spacing : 0f;
            float first = 0.5f * length - 0.5f * step * (n - 1);
            for (int i = 0; i < n; i++)
            {
                Vector3 p = Vector3.Lerp(track.A, track.B, (first + i * step) / length);
                if (track.OneWay) list.Add((p, dir));
                else
                {
                    Vector3 right = Vector3.Cross(Vector3.up, dir) * pairOffset;
                    list.Add((p + right, dir));
                    list.Add((p - right, -dir));
                }
            }
            return list;
        }

        /// <summary>A chevron per place (two flat arms in a V, the tip forward), <paramref name="size"/> m long and wide,
        /// <paramref name="height"/> m above its place, coloured <paramref name="color"/>.</summary>
        public static Mesh Chevrons(IList<(Vector3 at, Vector3 dir)> places, float size, float height, Color color)
        {
            var v = new List<Vector3>(places.Count * 8);
            var t = new List<int>(places.Count * 12);
            float half = size * 0.5f, bar = size * 0.22f;
            foreach (var (at, d) in places)
            {
                Vector3 f = d; f.y = 0f;
                if (f.sqrMagnitude < 1e-8f) continue;
                f.Normalize();
                Vector3 r = Vector3.Cross(Vector3.up, f);
                Vector3 c = at + Vector3.up * height;
                Vector3 tip = c + f * half, tipBack = tip - f * bar;
                Vector3 leftEnd = c - f * half - r * half, rightEnd = c - f * half + r * half;
                // each arm a quad from the tip back to its end, bar wide along the travel direction
                Quad(v, t, leftEnd, leftEnd + f * bar, tip, tipBack);
                Quad(v, t, rightEnd + f * bar, rightEnd, tipBack, tip);
            }
            return Finish("NetworkChevrons", v, t, null, Fill(v.Count, color));
        }

        // ── lanes ────────────────────────────────────────────────────────────

        /// <summary>A flat strip per track, <paramref name="width"/> m wide, <paramref name="height"/> m above it, each
        /// with its own colour (<paramref name="colorOf"/>; four vertices per track, in track order, so a view can recolour
        /// track i through vertices 4i … 4i + 3).</summary>
        public static Mesh Lanes(IList<MarkingTrack> tracks, float width, float height, Func<MarkingTrack, Color> colorOf)
        {
            var v = new List<Vector3>(tracks.Count * 4);
            var t = new List<int>(tracks.Count * 6);
            var colors = new List<Color>(tracks.Count * 4);
            float w = Mathf.Max(0.01f, width) * 0.5f;
            foreach (var track in tracks)
            {
                Vector3 d = track.B - track.A; d.y = 0f;
                Vector3 r = d.sqrMagnitude > 1e-8f ? Vector3.Cross(Vector3.up, d.normalized) * w : Vector3.zero;
                Vector3 a = track.A + Vector3.up * height, b = track.B + Vector3.up * height;
                Quad(v, t, a - r, a + r, b + r, b - r);
                Color c = colorOf != null ? colorOf(track) : Color.white;
                colors.Add(c); colors.Add(c); colors.Add(c); colors.Add(c);
            }
            return Finish("NetworkLanes", v, t, null, colors);
        }

        // ── texture and material ─────────────────────────────────────────────

        private static Texture2D sticker;
        private static Material material;

        /// <summary>The sticker's texture: a 2D-code-like pattern of 12 × 12 modules on a white margin — three finder
        /// squares and a fixed scatter of modules — made once, point-filtered.</summary>
        public static Texture2D StickerTexture
        {
            get
            {
                if (sticker != null) return sticker;
                const int modules = 12, margin = 1, px = 4, side = (modules + 2 * margin) * px;
                var tex = new Texture2D(side, side, TextureFormat.RGBA32, false)
                {
                    name = "NetworkSticker", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave,
                };
                var pixels = new Color32[side * side];
                for (int y = 0; y < side; y++)
                    for (int x = 0; x < side; x++)
                    {
                        int mx = x / px - margin, my = y / px - margin;
                        bool dark = mx >= 0 && my >= 0 && mx < modules && my < modules && StickerModule(mx, my, modules);
                        pixels[y * side + x] = dark ? new Color32(25, 25, 28, 255) : new Color32(255, 255, 255, 255);
                    }
                tex.SetPixels32(pixels);
                tex.Apply(false, false);
                return sticker = tex;
            }
        }

        // a module of the pattern: a solid 3 × 3 finder square in three corners (a light gap round each, so the reader —
        // the eye — finds the sticker's turn), the rest a fixed scatter
        public static bool StickerModule(int x, int y, int n)
        {
            bool InCorner(int size) => (x < size && y < size) || (x >= n - size && y < size) || (x < size && y >= n - size);
            if (InCorner(3)) return true;
            if (InCorner(4)) return false;
            uint h = (uint)(x * 73856093) ^ (uint)(y * 19349663);
            h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
            return (h & 3) == 0 || (h & 7) == 3;
        }

        /// <summary>The floor views' material: the sprite shader (vertex colours, alpha, no depth write, both faces) —
        /// one shared instance, never saved; null when the shader is missing.</summary>
        public static Material SharedMaterial
        {
            get
            {
                if (material != null) return material;
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) return null;
                return material = new Material(shader) { name = "NetworkMarkings", hideFlags = HideFlags.HideAndDontSave };
            }
        }

        /// <summary>A material for the stickers: the shared one with the sticker texture.</summary>
        public static Material StickerMaterial
        {
            get
            {
                if (stickerMaterial != null) return stickerMaterial;
                var shared = SharedMaterial;
                if (shared == null) return null;
                stickerMaterial = new Material(shared) { name = "NetworkStickers", hideFlags = HideFlags.HideAndDontSave, mainTexture = StickerTexture };
                return stickerMaterial;
            }
        }
        private static Material stickerMaterial;

        // ── helpers ──────────────────────────────────────────────────────────

        /// <summary>A child renderer <paramref name="name"/> of <paramref name="parent"/> drawing <paramref name="mesh"/>
        /// with <paramref name="material"/>: no shadows, no collider, hidden and never saved.</summary>
        public static MeshRenderer Show(Transform parent, string name, Mesh mesh, Material material)
        {
            var go = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        /// <summary>Destroys a mesh made here (edit mode or play).</summary>
        public static void Release(Mesh mesh)
        {
            if (mesh == null) return;
            UnityCompat.DestroyObject(mesh);
        }

        private static List<Color> Fill(int count, Color c)
        {
            var list = new List<Color>(count);
            for (int i = 0; i < count; i++) list.Add(c);
            return list;
        }

        private static Mesh Finish(string name, List<Vector3> v, List<int> t, List<Vector2> uv, List<Color> colors)
        {
            var mesh = new Mesh { name = name, hideFlags = HideFlags.HideAndDontSave };
            if (v.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(v);
            if (uv != null) mesh.SetUVs(0, uv);
            if (colors != null) mesh.SetColors(colors);
            mesh.SetTriangles(t, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        // a quad facing up (a, b, c, d counter-clockwise seen from above)
        private static void Quad(List<Vector3> v, List<int> t, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            int i = v.Count;
            v.Add(a); v.Add(b); v.Add(c); v.Add(d);
            t.Add(i); t.Add(i + 2); t.Add(i + 1);
            t.Add(i); t.Add(i + 3); t.Add(i + 2);
        }
    }
}
