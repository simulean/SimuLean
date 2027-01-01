using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SimuLean.Data;
using SimuLean.Drawings;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Lays the lines of a drawing under the model: a picture of them in the folder of the model, with a note of what it covers, and a
    /// <see cref="FloorPlanUnderlay"/> that shows it, as one put by hand. Placing again changes the picture of that plan, where it stands. Only drawn: a run does not know it.
    /// </summary>
    public static class FloorPlanFromDrawing
    {
        public const string Name = "Floor Plan";
        private const int Longest = 8192;               // points of the picture's longest side, at most
        private const double Finest = 100;              // points for each metre, at most
        private const double Thick = 0.035;             // metres of a line
        private const double Most = 100_000;            // metres: more is a wrong unit
        private const double Elsewhere = 10_000;        // metres from the object to the plan: more is another place, and no model is seen so far from its centre

        /// <summary>What a person chooses of a drawing.</summary>
        public sealed class Choices
        {
            /// <summary>The name of the file, without its folder.</summary>
            public string Source = "";
            public PlanUnit Unit;
            public readonly HashSet<string> LeftOut = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            /// <summary>The part to take, in units of the drawing; null: all.</summary>
            public PlanBox? Window;

            public List<PlanLayer> Layers(PlanDrawing drawing) => drawing.Layers.Where(l => !LeftOut.Contains(l.Name)).ToList();

            /// <summary>The rectangle of what is chosen, in units of the drawing; null: nothing is.</summary>
            public PlanBox? Extent(PlanDrawing drawing) => PlanDrawing.Extent(Layers(drawing), Window);

            /// <summary>What a drawing starts with: the unit it says, or the likely one, and the layers that are not hidden in it. The one that <paramref name="plan"/>
            /// was made from starts with what was chosen then.</summary>
            public static Choices For(PlanDrawing drawing, string source, FloorPlanUnderlay plan = null)
            {
                var c = new Choices { Source = source };
                var all = PlanDrawing.Extent(drawing.Layers);
                c.Unit = drawing.Unit ?? PlanUnit.Likely(all?.Longest ?? 0);
                c.LeftOut.UnionWith(drawing.Layers.Where(l => l.Hidden).Select(l => l.Name));
                var note = NoteOf(plan);
                if (note == null || note.GetString("source") != source) return c;
                string unit = note.GetString("unit") ?? "";
                c.Unit = PlanUnit.Named(unit) ?? (unit == PlanUnit.MeasuredName && Number(note, "units_to_metres") is double m && m > 0 ? PlanUnit.Measured(m) : c.Unit);
                var drawn = Names(note, "layers");
                c.LeftOut.ExceptWith(drawn);
                c.LeftOut.UnionWith(Names(note, "left_out"));
                if (Numbers(note, "window") is double[] w) c.Window = new PlanBox(w[0], w[1], w[2], w[3]);
                if (c.Extent(drawing) == null) c.Window = null;
                return c;
            }
        }

        // ── the plan in the scene ────────────────────────────────────────────

        /// <summary>The plan made from a drawing in a scene; null: none.</summary>
        public static FloorPlanUnderlay Of(Scene scene) => In(scene).FirstOrDefault(p => NoteOf(p) != null);

        private static IEnumerable<FloorPlanUnderlay> In(Scene scene) => scene.IsValid() && scene.isLoaded ? scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<FloorPlanUnderlay>(true)) : Enumerable.Empty<FloorPlanUnderlay>();

        /// <summary>What the picture of a plan was made from; null: it was not made here.</summary>
        public static Dictionary<string, object> NoteOf(FloorPlanUnderlay plan) => plan == null || plan.placementJson == null ? null : Note(plan.placementJson.text);

        private static Dictionary<string, object> Note(string text)
        {
            try { return MiniJson.Parse(text) is Dictionary<string, object> n && Numbers(n, "anchor", 2) != null ? n : null; }
            catch (Exception e) when (e is FormatException || e is ArgumentException) { return null; }
        }

        private static double[] Numbers(Dictionary<string, object> note, string key, int count = 4)
        {
            var list = note.TryGetValue(key, out object v) ? v as List<object> : null;
            return list != null && list.Count == count && list.All(n => n is IConvertible && !(n is string)) ? list.Select(n => Convert.ToDouble(n, CultureInfo.InvariantCulture)).ToArray() : null;
        }

        private static double? Number(Dictionary<string, object> note, string key) => note.TryGetValue(key, out object v) && v is IConvertible && !(v is string) ? Convert.ToDouble(v, CultureInfo.InvariantCulture) : (double?)null;

        private static IEnumerable<string> Names(Dictionary<string, object> note, string key) => note.TryGetValue(key, out object v) && v is List<object> l ? l.OfType<string>() : Enumerable.Empty<string>();

        /// <summary>Where the picture goes: the folder of the model, so that it travels with it; for a scene that is not a model's, a folder beside the models.</summary>
        public static string FolderFor(string scenePath) => SimuLeanModels.ModelOfScene(scenePath)?.Folder ?? SimuLeanModels.ModelsFolder + "/Floor Plans";

        // ── placing it ───────────────────────────────────────────────────────

        /// <summary>Makes the picture of what was chosen and lays it in <paramref name="scene"/>, in one step of Undo. It takes the place of the plan there was; a new one has
        /// its middle at the centre of the scene.</summary>
        public static FloorPlanUnderlay Place(PlanDrawing drawing, Choices chosen, Scene scene) => Place(drawing, chosen, scene, out _);

        /// <param name="told">What the person should know of what was done, in sentences; empty: nothing.</param>
        public static FloorPlanUnderlay Place(PlanDrawing drawing, Choices chosen, Scene scene, out string told)
        {
            told = "";
            var layers = chosen.Layers(drawing);
            if (layers.Count == 0) throw new InvalidOperationException("No layer is ticked: there is nothing to draw.");
            var box = chosen.Extent(drawing) ?? throw new InvalidOperationException("There are no lines of the ticked layers inside the rectangle.");
            double metres = chosen.Unit.Metres, longest = box.Longest * metres;
            if (!(longest > 0.01 && longest < Most)) throw new InvalidOperationException($"The plan would be {Said(box, chosen.Unit)}. " + (longest > 1
                ? "Either the drawing is in another unit (Drawn In, or Set by a Distance…), or something lies far from the plant: drag a rectangle round the plant to leave it out." : "The drawing is probably in another unit (Drawn In, or Set by a Distance…)."));

            var plan = Of(scene);
            // What is the same place of the drawing stays at the same place of the scene, whatever is chosen of it, when it is a later version and when its unit was wrong.
            var anchor = NoteOf(plan) is Dictionary<string, object> had ? Numbers(had, "anchor", 2) : null;
            if (anchor != null && !SamePlace(drawing, box, anchor, metres))
            {
                anchor = null;
                told = "This drawing is in another place than the one before, so its middle is now where the object of the plan is: check that it matches your machines.";
            }
            if (anchor == null) anchor = new[] { box.MiddleX, box.MiddleY };

            var picture = PlanPicture.Of(layers, box, Longest, Finest * metres, Math.Max(Thick, longest / 3000) / metres);
            var at = picture.Covers;
            var rect = new[] { (at.X0 - anchor[0]) * metres, (at.Y0 - anchor[1]) * metres, (at.X1 - anchor[0]) * metres, (at.Y1 - anchor[1]) * metres };
            var note = new Dictionary<string, object>
            {
                ["source"] = chosen.Source,
                ["rect_m"] = rect.Cast<object>().ToList(),
                ["pixels_per_metre"] = picture.Scale / metres,
                ["size_px"] = new List<object> { picture.Width, picture.Height },
                ["unit"] = chosen.Unit.Name,
                ["units_to_metres"] = metres,
                ["anchor"] = anchor.Cast<object>().ToList(),
                ["layers"] = layers.Select(l => (object)l.Name).ToList(),
                ["left_out"] = drawing.Layers.Except(layers).Select(l => (object)l.Name).ToList(),
                ["note"] = "rect_m = the metres covered by the picture, from the point 'anchor' of the drawing (in its units); grey = how much a line covers",
            };
            if (chosen.Window is PlanBox w) note["window"] = new List<object> { w.X0, w.Y0, w.X1, w.Y1 };

            string file = Save(picture, MiniJson.Serialize(note), FolderFor(scene.path));
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(file + ".png");
            var json = AssetDatabase.LoadAssetAtPath<TextAsset>(file + ".json");

            const string step = "Place floor plan";
            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName(step);
            int group = Undo.GetCurrentGroup();
            // one added by hand that nothing was given to is waiting for this
            plan = plan != null ? plan : In(scene).FirstOrDefault(p => p.texture == null && p.placementJson == null && p.covers.Length == 0);
            if (plan == null)
            {
                var go = new GameObject(Name);
                SceneManager.MoveGameObjectToScene(go, scene);
                Undo.RegisterCreatedObjectUndo(go, step);
                plan = Undo.AddComponent<FloorPlanUnderlay>(go);
            }
            else Undo.RecordObject(plan, step);
            if (plan.shader == null) plan.shader = Shader.Find("SimuLean/FloorPlanUnderlay");
            plan.texture = texture;
            plan.placementJson = json;
            plan.drawingRect = Rect.MinMaxRect((float)rect[0], (float)rect[1], (float)rect[2], (float)rect[3]);
            plan.picture = false;
            plan.showInEditor = plan.enabled = true;
            if (Seen(plan, step) is string why) told += (told.Length > 0 ? " " : "") + why;
            plan.Rebuild();
            EditorUtility.SetDirty(plan);
            Undo.CollapseUndoOperations(group);
            return plan;
        }

        // The point of the drawing that is at the object belongs to this one too, and the plan is not out of sight from it.
        private static bool SamePlace(PlanDrawing drawing, PlanBox box, double[] anchor, double metres)
        {
            var all = PlanDrawing.Extent(drawing.Layers) ?? box;
            double dx = Math.Max(0, Math.Max(box.X0 - anchor[0], anchor[0] - box.X1)), dy = Math.Max(0, Math.Max(box.Y0 - anchor[1], anchor[1] - box.Y1));
            return all.Grown(all.Longest).Holds(anchor[0], anchor[1]) && Math.Max(dx, dy) * metres <= Elsewhere;
        }

        // The object shows the plan with the measures that were said, also when it had been scaled or switched off. Returns what is still in the way, or what was changed; null: nothing.
        private static string Seen(FloorPlanUnderlay plan, string step)
        {
            string told = null;
            var t = plan.transform;
            Vector3 whole = t.lossyScale;
            if ((whole - Vector3.one).magnitude > 1e-4f)
            {
                Undo.RecordObject(t, step);
                Vector3 outer = t.parent != null ? t.parent.lossyScale : Vector3.one;
                float Back(float s) => Math.Abs(s) > 1e-6f ? 1 / s : 1;
                t.localScale = new Vector3(Back(outer.x), Back(outer.y), Back(outer.z));
                told = "Its object was scaled: it is at its own size again, so that the plan has the measures of the drawing.";
            }
            if (!plan.gameObject.activeSelf)
            {
                Undo.RecordObject(plan.gameObject, step);
                plan.gameObject.SetActive(true);
            }
            if (plan.gameObject.activeInHierarchy) return told;
            var off = t.parent;
            while (off.gameObject.activeSelf) off = off.parent;
            return (told == null ? "" : told + " ") + $"It is not seen yet: it is inside '{off.name}', which is switched off.";
        }

        /// <summary>The size of a part of a drawing, for a person: <c>24.00 × 14.00 m</c>.</summary>
        public static string Said(PlanBox box, PlanUnit unit)
        {
            string One(double v) => v.ToString(v >= 1000 ? "#,##0" : v >= 100 ? "0.0" : "0.00", CultureInfo.InvariantCulture);
            return $"{One(box.Width * unit.Metres)} × {One(box.Height * unit.Metres)} m";
        }

        // The picture and its note under a name that is free: the one before stays, or Undo would bring back a plan without it. Returns their path, without extension.
        private static string Save(PlanPicture picture, string note, string folder)
        {
            SimuLeanModels.EnsureFolder(folder);
            string file = folder + "/" + Name;
            for (int n = 2; File.Exists(file + ".png") || File.Exists(file + ".json"); n++) file = $"{folder}/{Name} {n.ToString(CultureInfo.InvariantCulture)}";
            try
            {
                File.WriteAllBytes(file + ".png", ImageConversion.EncodeArrayToPNG(picture.Grey, GraphicsFormat.R8_UNorm, (uint)picture.Width, (uint)picture.Height));
                File.WriteAllText(file + ".json", note);
                AssetDatabase.ImportAsset(file + ".png");
                AssetDatabase.ImportAsset(file + ".json");
                var t = (TextureImporter)AssetImporter.GetAtPath(file + ".png");
                var s = new TextureImporterSettings();
                t.ReadTextureSettings(s);
                s.textureType = TextureImporterType.SingleChannel;
                s.singleChannelComponent = TextureImporterSingleChannelComponent.Red;
                s.sRGBTexture = false;
                s.alphaSource = TextureImporterAlphaSource.None;
                s.npotScale = TextureImporterNPOTScale.None;
                s.wrapMode = TextureWrapMode.Clamp;
                s.mipmapEnabled = true;
                s.aniso = 8;        // (the floor is seen at a slant)
                t.SetTextureSettings(s);
                // one byte a point, by name: left to choose, Unity does not compress a picture of these sides and takes three bytes a point
                var format = t.GetDefaultPlatformTextureSettings();
                format.maxTextureSize = Longest;
                format.format = TextureImporterFormat.R8;
                t.SetPlatformTextureSettings(format);
                t.SaveAndReimport();
                if (AssetDatabase.LoadAssetAtPath<Texture2D>(file + ".png") == null) throw new IOException($"Unity could not read the picture made, '{file}.png'.");
                SessionState.SetString(MadeKey, SessionState.GetString(MadeKey, "") + file + ".png\n");
                return file;
            }
            catch
            {
                AssetDatabase.DeleteAsset(file + ".png");
                AssetDatabase.DeleteAsset(file + ".json");
                throw;
            }
        }

        // ── the pictures of before ───────────────────────────────────────────

        private const string MadeKey = "SimuLean.FloorPlan.Made";      // the pictures made since the editor was opened, in their order

        /// <summary>The pictures made here that nothing uses any more, and would go with the model in its file.</summary>
        public static List<string> Unused(Scene scene) => Before(scene).Where(p => p.Why == null).Select(p => p.Picture).ToList();

        /// <summary>The pictures made here, in the folder of the scene's model, that no open scene shows; and why one is still needed, in a sentence (null: it is not).
        /// Those that the saved scene of the model shows are not among them.</summary>
        public static List<(string Picture, string Why)> Before(Scene scene)
        {
            string folder = SimuLeanModels.ModelOfScene(scene.path)?.Folder;
            var found = new List<(string Picture, string Why)>();
            if (folder == null) return found;
            var pictures = new List<string>();
            foreach (string png in Directory.GetFiles(folder, Name + "*.png"))
            {
                string json = Path.ChangeExtension(png, ".json");
                if (File.Exists(json) && Note(File.ReadAllText(json)) != null) pictures.Add(png.Replace('\\', '/'));
            }
            if (pictures.Count == 0) return found;
            var shown = new HashSet<string>(Enumerable.Range(0, SceneManager.sceneCount).SelectMany(i => In(SceneManager.GetSceneAt(i))).SelectMany(p => new UnityEngine.Object[] { p.texture, p.placementJson })
                .Where(o => o != null).Select(AssetDatabase.GetAssetPath).Select(p => Path.ChangeExtension(p, ".png")), StringComparer.OrdinalIgnoreCase);
            pictures.RemoveAll(shown.Contains);
            if (pictures.Count == 0) return found;

            // What is kept as text names an asset by its GUID: the scene of the model and all that is in its folder, and the scenes and prefabs of the whole project.
            var names = pictures.ToDictionary(p => p, p => new[] { p, Path.ChangeExtension(p, ".json") }.Select(AssetDatabase.AssetPathToGUID).Where(g => g.Length > 0).ToArray());
            var users = new Dictionary<string, string>();
            bool Kind(string file, params string[] kinds) => kinds.Contains(Path.GetExtension(file).ToLowerInvariant());
            foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(f => Kind(f, ".unity", ".prefab", ".asset", ".json"))
                .Concat(AssetDatabase.GetAllAssetPaths().Where(f => f.StartsWith("Assets/", StringComparison.Ordinal) && Kind(f, ".unity", ".prefab") && File.Exists(f))))
            {
                string text = File.ReadAllText(file);
                foreach (string png in pictures) if (!users.ContainsKey(png) && names[png].Any(g => text.IndexOf(g, StringComparison.Ordinal) >= 0)) users[png] = file.Replace('\\', '/');
                if (users.Count == pictures.Count) break;
            }
            // after an Undo, those made later than the one that is seen are those that Redo would show
            var made = SessionState.GetString(MadeKey, "").Split('\n').ToList();
            int now = made.FindLastIndex(shown.Contains);
            foreach (string png in pictures)
                if (!users.TryGetValue(png, out string user)) found.Add((png, made.LastIndexOf(png) > now ? $"Redo can bring back '{Path.GetFileName(png)}'." : null));
                else if (!string.Equals(user, scene.path, StringComparison.OrdinalIgnoreCase)) found.Add((png, $"'{user}' shows '{Path.GetFileName(png)}'."));
            return found;
        }

        /// <summary>Takes pictures of before, with their notes, to the system's bin.</summary>
        public static void Remove(IEnumerable<string> pictures)
        {
            foreach (string png in pictures)
                foreach (string file in new[] { png, Path.ChangeExtension(png, ".json") })
                    if (!SimuLeanModels.MoveToTrash(file)) throw new IOException($"'{file}' could not be removed.");
        }
    }
}
