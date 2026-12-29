using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SimuLean.Data;
using SimuLean.Unity;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace SimuLean.Gis.Editor
{
    /// <summary>
    /// The buildings of a map raised round the places of a network: a <c>Buildings</c> object of the network, with their shapes saved beside the
    /// roads. They are grouped by squares of ground, which are not drawn when they are seen from so far that nothing would be told apart, so a
    /// large map costs only what is near. Only drawn: a run does not know them.
    /// </summary>
    public static class BuildingsOnMap
    {
        public const string Name = "Buildings";

        /// <summary>Over these the person is asked first: they are drawn, but the file and the scene grow.</summary>
        public const int Many = 5000;

        // the side of a square of ground (m), and the height on the screen under which it is not drawn
        private const double Square = 500;
        private const float Smallest = 0.012f;

        // a file is read whole, on the editor's thread, and takes some fifteen times its size while it is
        private const long MaxBytes = 100L << 20;

        /// <summary>The buildings of a network; null: none.</summary>
        public static MapBuildingsView Of(UnityTransportNetwork network) => network != null ? network.GetComponentInChildren<MapBuildingsView>(true) : null;

        /// <summary>What was said of the buildings of a network, when they are of the same file and the same ground: what holds for some data does not for others.</summary>
        public static BuildingAnswers Known(UnityTransportNetwork network, string file, BuildingRequest where)
            => BuildingAnswers.Parse(Of(network) is MapBuildingsView b && b.of == Which(file, where) ? b.answers : null);

        // (without the folder: a scene does not say where on somebody's computer it was made)
        private static string Which(string file, BuildingRequest where)
            => Path.GetFileName(file) + " " + new FileInfo(file).Length.ToString(CultureInfo.InvariantCulture) + " " + where?.Query();

        // the shapes of the last file looked at, until it is raised
        private static (string file, DateTime written, List<GeoShape> shapes) read;

        /// <summary>The buildings to look for: those of <paramref name="area"/> (as <see cref="GeoArea.Parse"/> reads it), or empty: round each place of
        /// the network. <paramref name="km"/>: the kilometres round it.</summary>
        public static BuildingRequest Request(UnityTransportNetwork network, string area, double km)
        {
            var request = new BuildingRequest { Metres = km * 1000 };
            if (!string.IsNullOrWhiteSpace(area)) request.Area = GeoArea.Parse(area, km);
            else request.Points = MapUnderRoads.PlacesOf(network);
            if (!request.Area.HasValue && request.Points.Count == 0)
                throw new FormatException($"'{network.name}' has no places to look for buildings round: say an area, a point 'latitude,longitude' and the kilometres round it.");
            request.Check();
            return request;
        }

        /// <summary>The file downloaded before with the same request; null: none.</summary>
        public static string Had(UnityTransportNetwork network, BuildingRequest request)
        {
            string folder = MapUnderRoads.FolderOf(network), asked = request.Query();
            if (!Directory.Exists(folder)) return null;
            return Directory.GetFiles(folder, "*.osm").Select(f => f.Replace('\\', '/')).FirstOrDefault(f => RoadDownloads.NoteOf(f)?.GetString("asked") == asked);
        }

        public static RoadDownloads.Job Ask(UnityTransportNetwork network, RoadSource source, BuildingRequest request)
        {
            MapUnderRoads.Placed(network);
            GeoPoint at = request.Area is GeoArea a ? new GeoPoint((a.West + a.East) / 2, (a.South + a.North) / 2) : request.Points[0];
            return RoadDownloads.StartBuildings(source, request, MapUnderRoads.FolderOf(network), string.Format(CultureInfo.InvariantCulture, "buildings_{0:0.###}_{1:0.###}", at.Lat, at.Lon));
        }

        /// <summary>The buildings of a file, with their heights and what the data do not say. <paramref name="where"/>: null = all.</summary>
        public static MapBuildings.Look Look(string file, BuildingAnswers answers, BuildingRequest where)
        {
            if (!File.Exists(file)) throw new FormatException($"The file '{file}' does not exist.");
            var info = new FileInfo(file);
            if (info.Length > MaxBytes)
                throw new FormatException($"'{info.Name}' takes {info.Length >> 20} MB; the most is {MaxBytes >> 20}: cut out the ground you need in your GIS program, or look for the buildings round the places.");
            if (read.file != info.FullName || read.written != info.LastWriteTimeUtc) read = (info.FullName, info.LastWriteTimeUtc, GeoFiles.Read(file, shapes: true).Shapes);
            var look = MapBuildings.Of(read.shapes, answers, where);
            if (look.Buildings.Count == 0) throw new FormatException($"'{Path.GetFileName(file)}' has no building{(where != null ? " there" : "")}: outlines (polygons) are read, not points nor lines.");
            return look;
        }

        /// <summary>Raises what was looked at, in the place of the buildings there were. Returns what could not be drawn as it is (empty: nothing).</summary>
        public static string Raise(UnityTransportNetwork network, MapBuildings.Look look, BuildingAnswers answers, string file, BuildingRequest where)
        {
            MapUnderRoads.Placed(network);
            if (look.Open) throw new FormatException($"{look.Unsaid.Values.Sum()} buildings do not say their height.");
            var roads = network.roads;
            var origin = new GeoPoint(roads.longitude, roads.latitude);
            var ground = new GeoProjection(origin);
            // by squares of ground
            var groups = look.Buildings.GroupBy(b => { ground.ToMetres(b.Rings[0][0], out double e, out double n); return (Math.Floor(e / Square), Math.Floor(n / Square)); })
                             .OrderBy(g => g.Key).Select(g => BuildingShape.Of(g, ground)).ToList();
            int wrong = groups.Sum(g => g.Wrong), filled = groups.Sum(g => g.Filled);
            groups.RemoveAll(g => g.Drawn == 0);
            if (groups.Count == 0) throw new FormatException("None of the outlines can be drawn: they cross themselves or have no ground inside.");

            var old = network.GetComponentsInChildren<MapBuildingsView>(true);
            var painted = old.SelectMany(o => o.GetComponentsInChildren<MeshRenderer>(true)).FirstOrDefault();
            Color? Had(int i) => painted != null && i < painted.sharedMaterials.Length && painted.sharedMaterials[i] is Material m && m != null ? m.color : (Color?)null;
            string folder = MapUnderRoads.FolderOf(network);
            Directory.CreateDirectory(folder);
            string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + Path.GetFileNameWithoutExtension(file) + "_raised.asset");
            var root = new GameObject(Name);
            try
            {
                var walls = Paint("Walls", Had(0) ?? new Color(0.86f, 0.83f, 0.78f));
                var roofs = Paint("Roofs", Had(1) ?? new Color(0.62f, 0.45f, 0.38f));
                AssetDatabase.CreateAsset(walls, path);
                if (!AssetDatabase.Contains(walls)) throw new IOException($"The shapes cannot be saved in '{path}'.");
                AssetDatabase.AddObjectToAsset(roofs, path);
                for (int i = 0; i < groups.Count; i++)
                {
                    var mesh = MeshOf(groups[i], "Square " + (i + 1).ToString(CultureInfo.InvariantCulture));
                    AssetDatabase.AddObjectToAsset(mesh, path);
                    var go = new GameObject(mesh.name);
                    go.transform.SetParent(root.transform, false);
                    go.AddComponent<MeshFilter>().sharedMesh = mesh;
                    var r = go.AddComponent<MeshRenderer>();
                    r.sharedMaterials = new[] { walls, roofs };
                    go.AddComponent<LODGroup>().SetLODs(new[] { new LOD(Smallest, new Renderer[] { r }) });
                }
                AssetDatabase.SaveAssetIfDirty(walls);
                var from = RoadDownloads.NoteOf(file);
                RoadDownloads.WriteNote(path, new Dictionary<string, object>
                {
                    ["source"] = from?.GetString("source") ?? "a file of the project's author: " + Path.GetFileName(file), ["from"] = Path.GetFileName(file),
                    ["credit"] = from?.GetString("credit") ?? "", ["licence"] = from?.GetString("licence") ?? "",
                });
                var view = root.AddComponent<MapBuildingsView>();
                view.credit = from?.GetString("credit") ?? "";
                view.answers = answers.ToJson();
                view.longitude = origin.Lon;
                view.latitude = origin.Lat;
                view.of = Which(file, where);
                view.replaced = old.SelectMany(o => o.replaced.Append(AssetOf(o))).Where(p => p.Length > 0 && File.Exists(p)).Distinct().ToList();
                root.transform.SetParent(network.transform, false);
                Place(view, network);
                foreach (var g in root.GetComponentsInChildren<LODGroup>()) g.RecalculateBounds();
            }
            catch
            {
                UnityEngine.Object.DestroyImmediate(root);
                AssetDatabase.DeleteAsset(path);
                if (File.Exists(path + ".source.json")) File.Delete(path + ".source.json");
                throw;
            }

            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Raise the buildings");
            Undo.RegisterCreatedObjectUndo(root, "Raise the buildings");
            foreach (var o in old) Undo.DestroyObjectImmediate(o.gameObject);
            Undo.CollapseUndoOperations(group);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(root.scene);
            read = default;
            return string.Join(" ", new[]
            {
                wrong > 0 ? $"{wrong} left out: their outline crosses itself or has no ground inside." : null,
                filled > 0 ? $"{filled} courtyards touch the outline or another one and are drawn filled." : null,
            }.Where(t => t != null));
        }

        internal static string AssetOf(MapBuildingsView buildings)
            => buildings.GetComponentsInChildren<MeshFilter>(true).Select(f => f.sharedMesh != null ? AssetDatabase.GetAssetPath(f.sharedMesh) : "").FirstOrDefault(p => p.Length > 0) ?? "";

        // The shapes that others took the place of are kept until the scene is saved without them: closing it without saving finds them there.
        [InitializeOnLoadMethod]
        private static void WhenSaved()
            => UnityEditor.SceneManagement.EditorSceneManager.sceneSaved += scene => EditorApplication.delayCall += () => ThrowAway(scene);

        /// <summary>Moves to the recycle bin the shapes replaced in a saved scene that no scene of their folder uses.</summary>
        internal static void ThrowAway(UnityEngine.SceneManagement.Scene scene)
        {
            if (!scene.IsValid() || !scene.isLoaded || Application.isPlaying) return;
            var views = scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<MapBuildingsView>(true)).ToList();
            var gone = views.SelectMany(v => v.replaced).Distinct().Where(File.Exists).Except(views.Select(AssetOf)).ToList();
            if (gone.Count == 0) return;
            var used = new HashSet<string>(gone.Select(Path.GetDirectoryName).Distinct().SelectMany(d => Directory.GetFiles(d, "*.unity").Concat(Directory.GetFiles(d, "*.prefab")))
                                               .SelectMany(f => AssetDatabase.GetDependencies(f.Replace('\\', '/'), true)));
            foreach (string p in gone.Where(p => !used.Contains(p)))
            {
                AssetDatabase.MoveAssetToTrash(p);
                if (File.Exists(p + ".source.json")) AssetDatabase.MoveAssetToTrash(p + ".source.json");
            }
        }

        /// <summary>Puts the buildings of a network where its roads are now.</summary>
        internal static void Follow(UnityTransportNetwork network)
        {
            var b = Of(network);
            if (b == null) return;
            Undo.RecordObject(b.transform, "Import roads");
            Place(b, network);
        }

        // Shapes are in metres from the origin they were made with: a metre of theirs in the drawing the network has now.
        private static void Place(MapBuildingsView view, UnityTransportNetwork network)
        {
            var t = view.transform;
            var origin = new GeoPoint(view.longitude, view.latitude);
            var roads = network.roads;
            var now = new GeoProjection(new GeoPoint(roads.longitude, roads.latitude));
            now.ToMetres(origin, out double x, out double z);
            now.ToMetres(new GeoProjection(origin).ToGeo(1000, 1000), out double x1, out double z1);
            t.localPosition = new Vector3((float)(x / roads.scale), 0, (float)(z / roads.scale));
            t.localRotation = Quaternion.identity;
            t.localScale = new Vector3((float)((x1 - x) / 1000 / roads.scale), (float)(1 / roads.scale), (float)((z1 - z) / 1000 / roads.scale));
        }

        private static Mesh MeshOf(BuildingShape s, string name)
        {
            var mesh = new Mesh { name = name, indexFormat = s.Points.Count / 3 > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(Vectors(s.Points));
            mesh.SetNormals(Vectors(s.Normals));
            mesh.subMeshCount = 2;
            mesh.SetTriangles(s.Walls, 0);
            mesh.SetTriangles(s.Roofs, 1);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(false);
            return mesh;
        }

        private static List<Vector3> Vectors(List<float> v)
        {
            var list = new List<Vector3>(v.Count / 3);
            for (int i = 0; i < v.Count; i += 3) list.Add(new Vector3(v[i], v[i + 1], v[i + 2]));
            return list;
        }

        private static Material Paint(string name, Color colour)
        {
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard")) { name = name, color = colour };
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.1f);
            return m;
        }
    }
}
