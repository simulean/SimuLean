using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SimuLean.Data;
using SimuLean.Unity;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Gis.Editor
{
    /// <summary>
    /// The picture of a map under the roads of a network: a <see cref="FloorPlanUnderlay"/> on a <c>Map</c> object of the network, at the
    /// place and the scale the roads are drawn. The picture lies beside the roads with a note of its origin and of the rectangle it covers,
    /// which the object keeps too, so the map follows the roads when they are imported again at another scale. Only drawn: a run does not know it.
    /// </summary>
    public static class MapUnderRoads
    {
        public const string Name = "Map";

        /// <summary>The map of the whole under a network; null: none.</summary>
        public static FloorPlanUnderlay Of(UnityTransportNetwork network) => All(network).Find(m => m.layer == 0);

        /// <summary>The map of the whole and the finer ones round the places.</summary>
        public static List<FloorPlanUnderlay> All(UnityTransportNetwork network)
            => network == null ? new List<FloorPlanUnderlay>() : network.GetComponentsInChildren<FloorPlanUnderlay>(true).Where(m => m.covers.Length > 0).ToList();

        /// <summary>The places of a network on the Earth: its nodes in the scene that a road reaches.</summary>
        internal static List<GeoPoint> PlacesOf(UnityTransportNetwork network)
        {
            var roads = Placed(network).roads;
            var ends = new HashSet<string>(roads.tracks.SelectMany(t => new[] { t.from, t.to }), StringComparer.Ordinal);
            var ground = new GeoProjection(new GeoPoint(roads.longitude, roads.latitude));
            return network.SceneNodes().Where(n => n != null && ends.Contains(n.NodeId)).Select(n =>
            {
                Vector3 at = network.transform.InverseTransformPoint(n.transform.position);
                return ground.ToGeo(at.x * roads.scale, at.z * roads.scale);
            }).ToList();
        }

        /// <summary>The network that takes a map: with roads imported from one, which say where on the Earth it is.</summary>
        public static UnityTransportNetwork Placed(UnityTransportNetwork network)
        {
            if (network == null) throw new InvalidOperationException("There is no Transport Network in the scene: import the roads first, they say where the map goes.");
            if (network.roads == null || network.roads.nodes.Count == 0 || !(network.roads.scale > 0))
                throw new InvalidOperationException($"'{network.name}' has no roads imported from a map: import them first, they say where the map goes.");
            return network;
        }

        /// <summary>The rectangle of the roads and places of a network, with a little round it.</summary>
        public static GeoArea AreaOf(UnityTransportNetwork network)
        {
            var roads = Placed(network).roads;
            double west = double.MaxValue, south = double.MaxValue, east = double.MinValue, north = double.MinValue;
            void Take(double x, double z) { west = Math.Min(west, x); east = Math.Max(east, x); south = Math.Min(south, z); north = Math.Max(north, z); }
            foreach (var n in roads.nodes) Take(n.x, n.z);
            var ends = new HashSet<string>(roads.tracks.SelectMany(t => new[] { t.from, t.to }), StringComparer.Ordinal);
            foreach (var n in network.SceneNodes().Where(n => n != null && ends.Contains(n.NodeId)))
            {
                Vector3 at = network.transform.InverseTransformPoint(n.transform.position);
                Take(at.x, at.z);
            }
            double round = Math.Max(Math.Max(east - west, north - south) * 0.03, 100 / roads.scale);
            var ground = new GeoProjection(new GeoPoint(roads.longitude, roads.latitude));
            GeoPoint a = ground.ToGeo((west - round) * roads.scale, (south - round) * roads.scale), b = ground.ToGeo((east + round) * roads.scale, (north + round) * roads.scale);
            return new GeoArea(a.Lon, a.Lat, b.Lon, b.Lat);
        }

        /// <summary>A picture of the person: copied beside the roads unless it is in the project. <paramref name="area"/>: the rectangle it covers
        /// (<c>west,south,east,north</c>; empty: its world file says it).</summary>
        public static FloorPlanUnderlay PutFile(UnityTransportNetwork network, string file, string area)
        {
            Placed(network);
            if (!File.Exists(file)) throw new FormatException($"The picture '{file}' does not exist.");
            string full = Path.GetFullPath(file), root = Path.GetFullPath("Assets") + Path.DirectorySeparatorChar;
            bool ours = full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
            string path = ours ? "Assets/" + full.Substring(root.Length).Replace('\\', '/') : Copy(FolderOf(network), full);
            // (one laid before keeps its credit, and its rectangle when nothing else says one)
            var note = path != null ? RoadDownloads.NoteOf(path) : null;
            bool known = note?.GetString("area") != null && string.IsNullOrWhiteSpace(area) && MapPicture.WorldFile(full) == null;
            if (!known)
            {
                string covers = MapPicture.AreaOf(full, area).ToString();
                if (path == null)
                {
                    Directory.CreateDirectory(FolderOf(network));
                    path = RoadDownloads.Free(FolderOf(network) + "/" + Path.GetFileNameWithoutExtension(full), Path.GetExtension(full));
                    File.Copy(full, path);
                }
                note = note ?? new Dictionary<string, object> { ["source"] = "a file of the project's author: " + Path.GetFileName(full), ["credit"] = "", ["licence"] = "" };
                note["area"] = covers;
                RoadDownloads.WriteNote(path, note);
            }
            return Put(network, path);
        }

        // the copy of a picture made before; null: none
        private static string Copy(string folder, string full)
        {
            if (!Directory.Exists(folder)) return null;
            byte[] bytes = null;
            foreach (string f in Directory.GetFiles(folder, Path.GetFileNameWithoutExtension(full) + "*" + Path.GetExtension(full)))
                if (new FileInfo(f).Length == new FileInfo(full).Length && File.ReadAllBytes(f).AsSpan().SequenceEqual(bytes = bytes ?? File.ReadAllBytes(full))) return f.Replace('\\', '/');
            return null;
        }

        /// <summary>Lays a picture of the project, whose note says the rectangle it covers, under the roads of <paramref name="network"/>:
        /// in the place of the map there was.</summary>
        public static FloorPlanUnderlay Put(UnityTransportNetwork network, string path)
        {
            Placed(network);
            string covers = RoadDownloads.NoteOf(path)?.GetString("area") ?? throw new FormatException($"No note says which rectangle '{path}' covers.");
            GeoArea.Parse(covers, 0);
            var texture = Imported(path);
            Undo.IncrementCurrentGroup();       // (a download ends at any time: not with what the person was doing)
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Map under the roads");
            var map = Lay(network, Of(network), path, covers, texture, Name, 0);
            Undo.CollapseUndoOperations(group);
            return map;
        }

        /// <summary>Lays finer pictures of parts over the map of a network, in the place of those there were.</summary>
        public static List<FloorPlanUnderlay> PutFine(UnityTransportNetwork network, IReadOnlyList<string> paths)
        {
            Placed(network);
            var all = paths.Select(p => (path: p, covers: RoadDownloads.NoteOf(p)?.GetString("area") ?? throw new FormatException($"No note says which rectangle '{p}' covers."), texture: Imported(p))).ToList();
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Finer maps round the places");
            foreach (var old in All(network).Where(m => m.layer > 0)) Undo.DestroyObjectImmediate(old.gameObject);
            var laid = all.Select((p, i) => Lay(network, null, p.path, p.covers, p.texture, Name + " detail " + (i + 1).ToString(CultureInfo.InvariantCulture), i + 1)).ToList();
            Undo.CollapseUndoOperations(group);
            return laid;
        }

        private static FloorPlanUnderlay Lay(UnityTransportNetwork network, FloorPlanUnderlay map, string path, string covers, Texture2D texture, string name, int layer)
        {
            if (map == null)
            {
                var go = new GameObject(name);
                Undo.RegisterCreatedObjectUndo(go, "Map under the roads");
                Undo.SetTransformParent(go.transform, network.transform, "Map under the roads");
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = Vector3.one;
                map = Undo.AddComponent<FloorPlanUnderlay>(go);
                map.shader = Shader.Find("SimuLean/FloorPlanUnderlay");
                map.picture = map.showInEditor = true;
                map.opacity = 1;            // (the floor does not cover the whole map: it would show as a patch)
                map.height = 0.001f;        // under the painted roads
                map.toggleKey = KeyCode.M;
                map.layer = layer;
            }
            else Undo.RecordObject(map, "Map under the roads");
            map.texture = texture;
            map.covers = covers;
            map.credit = RoadDownloads.NoteOf(path)?.GetString("credit") ?? "";
            Place(map, network);
            return map;
        }

        /// <summary>Puts the maps of a network where its roads are now.</summary>
        internal static void Follow(UnityTransportNetwork network)
        {
            foreach (var map in All(network))
            {
                Undo.RecordObject(map, "Import roads");
                Place(map, network);
            }
        }

        private static void Place(FloorPlanUnderlay map, UnityTransportNetwork network)
        {
            var area = GeoArea.Parse(map.covers, 0);
            var roads = network.roads;
            var ground = new GeoProjection(new GeoPoint(roads.longitude, roads.latitude));
            ground.ToMetres(new GeoPoint(area.West, area.South), out double west, out double south);
            ground.ToMetres(new GeoPoint(area.East, area.North), out double east, out double north);
            map.placementJson = null;
            map.drawingOrigin = Vector2.zero;
            map.drawingRect = Rect.MinMaxRect((float)(west / roads.scale), (float)(south / roads.scale), (float)(east / roads.scale), (float)(north / roads.scale));
            map.Rebuild();
            EditorUtility.SetDirty(map);
        }

        // The texture of a picture, sharp from near and calm from far.
        private static Texture2D Imported(string path)
        {
            AssetDatabase.ImportAsset(path);
            if (AssetImporter.GetAtPath(path) is TextureImporter t && (t.wrapMode != TextureWrapMode.Clamp || t.npotScale != TextureImporterNPOTScale.None || t.maxTextureSize < 8192))
            {
                t.wrapMode = TextureWrapMode.Clamp;
                t.npotScale = TextureImporterNPOTScale.None;
                t.maxTextureSize = 8192;
                t.mipmapEnabled = true;
                t.anisoLevel = 8;
                t.textureCompression = TextureImporterCompression.CompressedHQ;
                t.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path) ?? throw new FormatException($"Unity does not read '{path}' as a picture.");
        }

        /// <summary>Lays the picture of <paramref name="area"/> that <paramref name="source"/> gives: at once when it was downloaded before (null is
        /// returned), else it starts the download, which lays it when it ends.</summary>
        public static RoadDownloads.Job Ask(UnityTransportNetwork network, RoadSource source, GeoArea area)
        {
            Placed(network);
            string folder = FolderOf(network);
            string had = Had(folder, source, area, MapPicture.MaxPixels);
            if (had != null) { Put(network, had); return null; }
            return RoadDownloads.StartPictures(source, new[] { area }, MapPicture.MaxPixels, folder, Request(network, source, area.ToString()),
                files => new List<FloorPlanUnderlay> { Put(Still(network), files[0]) });
        }

        /// <summary>Lays a finer picture of <paramref name="km"/> kilometres round each place of a network over its map (<see cref="MapPicture.Round"/>): at once
        /// when all were downloaded before (null is returned), else it starts to download those missing.</summary>
        public static RoadDownloads.Job AskFine(UnityTransportNetwork network, RoadSource source, double km)
        {
            var squares = Squares(network, km);
            string folder = FolderOf(network);
            var missing = squares.FindAll(s => Had(folder, source, s, MapPicture.FinePixels) == null);
            List<FloorPlanUnderlay> Lay() => PutFine(Still(network), squares.ConvertAll(s => Had(folder, source, s, MapPicture.FinePixels) ?? throw new IOException("a picture is no longer there.")));
            if (missing.Count == 0) { Lay(); return null; }
            return RoadDownloads.StartPictures(source, missing, MapPicture.FinePixels, folder, Request(network, source, Fine(squares)), files => Lay());
        }

        internal static List<GeoArea> Squares(UnityTransportNetwork network, double km)
        {
            var places = PlacesOf(network);
            if (places.Count == 0) throw new FormatException($"'{network.name}' has no places to lay finer pictures round: import some with the roads.");
            return MapPicture.Round(places, km);
        }

        internal static string Fine(List<GeoArea> squares) => "round " + string.Join(";", squares);

        private static UnityTransportNetwork Still(UnityTransportNetwork network)
            => network != null ? network : throw new InvalidOperationException("the network it was for is no longer in the scene.");

        // beside the roads
        internal static string FolderOf(UnityTransportNetwork network)
        {
            string roads = AssetDatabase.GetAssetPath(network.roads);
            return Path.GetDirectoryName(roads.Length > 0 ? roads : RoadImporter.AssetPathFor("map", RoadImporter.SceneOf(network))).Replace('\\', '/');
        }

        /// <summary>A request, to know it again.</summary>
        internal static string Request(UnityTransportNetwork network, RoadSource source, string what)
            => string.Join(" ", source.Name, source.Url, what, UnityCompat.ObjectId(network));

        /// <summary>Shows or hides the map: in the editor and in the runs from now on, or in the run under way.</summary>
        public static void Show(FloorPlanUnderlay map, bool shown)
        {
            if (Application.isPlaying) { map.Visible = shown; return; }
            Undo.RecordObject(map, "Show the map");
            if (shown && !map.gameObject.activeSelf) { Undo.RecordObject(map.gameObject, "Show the map"); map.gameObject.SetActive(true); }
            map.showInEditor = map.visibleAtStart = shown;
            map.Rebuild();
            EditorUtility.SetDirty(map);
        }

        internal static bool Shown(FloorPlanUnderlay map) => Application.isPlaying ? map.Visible : map.showInEditor && map.gameObject.activeSelf;

        private static string Had(string folder, RoadSource source, GeoArea area, int pixels)
        {
            if (!Directory.Exists(folder)) return null;
            foreach (string note in Directory.GetFiles(folder, "*.source.json"))
            {
                string file = note.Substring(0, note.Length - ".source.json".Length).Replace('\\', '/');
                var said = RoadDownloads.NoteOf(file);
                if (File.Exists(file) && said?.GetString("address") == source.Url && said.GetString("area") == area.ToString() && said.GetDouble("pixels", MapPicture.MaxPixels) == pixels) return file;
            }
            return null;
        }
    }
}
