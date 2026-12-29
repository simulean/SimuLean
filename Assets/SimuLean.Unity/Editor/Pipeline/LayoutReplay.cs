using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;
using SimuLean.Serialization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// A layout made from its base: its edits replayed on the scene, then what is worked out from where things stand — the
    /// walk grids whose floor changed baked, the matrices that were filled filled again. The scene on disk is never written;
    /// <see cref="OnBase{T}"/> leaves the scene as it was saved, whatever happens inside. A layout can also be opened, changed
    /// by hand and saved (<see cref="SaveOpen"/>); meanwhile the scene's file is not saved over (<see cref="LayoutGuard"/>).
    /// </summary>
    internal static class LayoutReplay
    {
        private const string OpenKey = OpenLayout.Key;

        // ── the open layout ──────────────────────────────────────────────────

        /// <summary>The layout the active scene shows, and its <see cref="State"/> when it was opened; null = the scene
        /// is its own base. Kept across domain reloads; any scene opened, made or saved ends it.</summary>
        internal static (string name, string state)? Open
        {
            get
            {
                var parts = (SessionState.GetString(OpenKey, "") ?? "").Split('|');
                return parts.Length == 3 && parts[0] == SceneManager.GetActiveScene().path ? (parts[1], parts[2]) : ((string, string)?)null;
            }
        }

        /// <summary>The scene that shows a layout, whichever scene is active, or empty: its file must stay the base.</summary>
        internal static string ProtectedScene => (SessionState.GetString(OpenKey, "") ?? "").Split('|')[0];

        /// <summary>The scene's file, or a folder it is in, goes from one path to another: the open layout goes with it.</summary>
        internal static void SceneMoves(string from, string to)
        {
            string path = ProtectedScene;
            if (path.Length > 0 && (path == from || path.StartsWith(from + "/", StringComparison.Ordinal)))
                SessionState.SetString(OpenKey, to + SessionState.GetString(OpenKey, "").Substring(from.Length));
        }

        /// <summary>The open layout has changes that are not saved, whatever they are of.</summary>
        internal static bool Unsaved(string state) => ClearModified != null && SceneManager.GetActiveScene().isDirty || State() != state;

        /// <summary>A working copy of the scene is being written: the scene itself is not saved.</summary>
        internal static bool Copying { get; private set; }

        // what stands now is what the layout keeps: from here on, a modified scene is one with work the layout has not
        private static void SetOpen(string name)
        {
            var scene = SceneManager.GetActiveScene();
            SessionState.SetString(OpenKey, $"{scene.path}|{name}|{State()}");
            ClearModified?.Invoke(null, new object[] { scene });
        }

        // Unity has it, but not in its public interface: without it the scene only looks modified from the start
        private static readonly System.Reflection.MethodInfo ClearModified = typeof(EditorSceneManager).GetMethod("ClearSceneDirtiness",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic, null, new[] { typeof(Scene) }, null);

        /// <summary>The scene's model and where everything stands, as a short text: a change of either is work to lose. What
        /// is drawn and never saved, and the screen's own objects, do not count.</summary>
        internal static string State()
        {
            var said = new System.Text.StringBuilder();
            void Add(Transform t)
            {
                if (t.gameObject.hideFlags != HideFlags.None || t is RectTransform) return;
                Vector3 p = t.localPosition, r = t.localEulerAngles, s = t.localScale;
                said.Append(t.name).Append(t.gameObject.activeSelf ? '+' : '-');
                foreach (float v in new[] { p.x, p.y, p.z, r.x, r.y, r.z, s.x, s.y, s.z }) said.Append(v.ToString("F3", CultureInfo.InvariantCulture)).Append(' ');
                foreach (Transform child in t) Add(child);
                said.Append(')');
            }
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects()) Add(root.transform);
            return ModelComparison.Fingerprint(SceneStudy.ModelOf()) + "-" + Hash128.Compute(said.ToString());
        }

        [InitializeOnLoadMethod]
        private static void Watch()
        {
            // the scene read from its file again shows its base
            EditorSceneManager.sceneOpened += (scene, mode) => { if (mode == OpenSceneMode.Single || scene.path == ProtectedScene) SessionState.EraseString(OpenKey); };
            EditorSceneManager.newSceneCreated += (_, _, mode) => { if (mode == NewSceneMode.Single) SessionState.EraseString(OpenKey); };
        }

        // ── replay ───────────────────────────────────────────────────────────

        /// <summary>Why the scene cannot be used as a base now (unsaved, not alone, playing), or null.</summary>
        internal static string NotReady()
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode) return "the scene is playing: stop it first.";
            if (string.IsNullOrEmpty(scene.path)) return "the open scene is untitled: save it first (its layouts are kept beside it).";
            if (SceneManager.sceneCount > 1) return "other scenes are open beside it: close them first.";
            if (Open is var (name, _)) return $"the layout '{name}' is open: go back to the base first (simulean_layout action=base).";
            if (scene.isDirty) return "the scene has unsaved changes: save it first (layouts are made from the scene as saved), or discard them.";
            return AtWork();
        }

        /// <summary>The experiment or optimisation of the scene that is running, which opening the scene again would cancel, or null.</summary>
        internal static string AtWork()
        {
            string name = UnityCompat.FindAll<Experimentation.Controller.Experimenter>().FirstOrDefault(e => e.IsRunning)?.name
                          ?? UnityCompat.FindAll<SimuLean.Optimization.Evaluator.Optimizer>().FirstOrDefault(o => o.IsRunning)?.name;
            return name == null ? null : $"'{name}' is running, and opening the scene again would cancel it: wait for its end or stop it.";
        }

        /// <summary>Runs <paramref name="work"/>, which changes the scene, and opens the scene from disk again: always, since an
        /// edit can change a component without marking the scene.</summary>
        internal static T OnBase<T>(Func<T> work)
        {
            if (NotReady() is string why) throw new InvalidOperationException("layouts: " + why);
            string path = SceneManager.GetActiveScene().path;
            var selected = Selection.gameObjects.Select(g => SimuLeanCommands.PathOf(g.transform)).ToList();
            try { return work(); }
            finally
            {
                EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                Selection.objects = selected.Select(GameObject.Find).Where(g => g != null).Cast<UnityEngine.Object>().ToArray();
            }
        }

        /// <summary>What <see cref="Replay"/> did beside the edits.</summary>
        internal sealed class Replayed
        {
            /// <summary>Where each edit left the object it moved or added.</summary>
            public readonly List<Vector3?> Stood = new List<Vector3?>();
            /// <summary>The sentences of a layout start with its name (<see cref="Named"/>); those of the base, also in
            /// <see cref="OfBase"/>, do not.</summary>
            public readonly List<string> Baked = new List<string>(), Refilled = new List<string>(), Warnings = new List<string>(), OfBase = new List<string>();
        }

        /// <summary>What is said of a layout: a study and a comparison speak of several.</summary>
        internal static string Named(string layout, string said) => $"Layout '{layout}': {said}";

        /// <summary>Why <paramref name="layout"/> does not fit the scene as it stands (its base), an edit each whose object is gone
        /// or of another type; empty when it fits. Nothing is changed.</summary>
        /// <param name="certain">False when only making the layout tells: an edit made by hand is on something that the base has
        /// not and the layout's own operations, done before it, may make or rename.</param>
        internal static List<string> Conflicts(SceneLayout layout, out bool certain)
        {
            certain = true;
            var conflicts = new List<string>();
            Plain(layout, conflicts);
            if (layout.ByHand == null) return conflicts;
            var byHand = SceneEdits.Conflicts(layout.ByHand, SceneManager.GetActiveScene());
            certain = conflicts.Count > 0 || byHand.Count == 0 || layout.Operations.All(o => LeavesTheObjects.Contains(((string)(o as JObject)?["op"] ?? "").ToLowerInvariant()));
            conflicts.AddRange(byHand);
            return conflicts;
        }

        // the operations that neither make, rename nor remove an object (a set may: a rack's lanes, a line's stations)
        private static readonly string[] LeavesTheObjects = { "move", "disconnect", "reorder" };

        // the edits as they are applied, each checked against the object it was written for
        private static JArray Plain(SceneLayout layout, List<string> conflicts)
        {
            var plain = new JArray();
            int k = 0;
            foreach (var token in layout.Operations)
            {
                k++;
                if (!(token is JObject written)) { conflicts.Add($"operation {k}: not an object."); continue; }
                var op = (JObject)written.DeepClone();
                string expected = (string)op["expects"];
                op.Remove("expects");
                plain.Add(op);
                string now = Expected(op);
                if (now != expected) conflicts.Add($"operation {k} ({Said(op)}): written for {expected ?? "an object the layout itself makes"}, the base has {now ?? "no such object"}.");
            }
            return plain;
        }

        /// <summary>Replays <paramref name="layout"/> on the scene as it stands (its base). An edit whose object is gone or is
        /// of another type than the one it was written for refuses the whole layout, each such edit named: nothing is changed.</summary>
        /// <param name="byHand">What is done in place of the edits made by hand that the layout keeps.</param>
        /// <param name="added">Of the last edits, being added to the layout now, where each was written ('operation 2').</param>
        internal static Replayed Replay(SceneLayout layout, Action byHand = null, List<string> added = null)
        {
            var conflicts = new List<string>();
            var plain = Plain(layout, conflicts);
            if (conflicts.Count > 0)
                throw new ArgumentException($"The layout '{layout.Name}' does not fit its base any more — nothing was changed: {string.Join(" ", conflicts.Take(20))}" +
                                            (conflicts.Count > 20 ? $" … and {conflicts.Count - 20} more." : "") +
                                            " Read its edits (simulean_layout action=list name=…) and save it again with them corrected.");
            var done = new Replayed();
            var grids = UnityCompat.FindAll<UnityWalkGrid>().ToDictionary(g => g, WalkGridModels.Fingerprint);
            foreach (var g in grids.Keys.Where(g => g.OlderThanScene()).OrderBy(g => g.name, StringComparer.Ordinal))
                done.OfBase.Add($"the base's walk grid '{g.name}' was baked before the scene changed: the layout's is baked now, so part of the " +
                                  "difference between them is the old bake. Bake it in the base and save the scene first.");
            var leftBehind = TravelEffects.LeftBehind(SceneManager.GetActiveScene());
            var joined = new List<Func<string>>();
            if (plain.Count > 0)
            {
                var applied = JObject.FromObject(SimuLeanCommands.ApplyOf(plain.ToString(), false, "full", done.Stood, joined, added));
                done.Warnings.AddRange((applied["warnings"] as JArray ?? new JArray()).Select(w => (string)w));
            }
            if (byHand != null) byHand();
            else if (layout.ByHand != null)
                try { SceneEdits.Apply(layout.ByHand, LayoutFiles.PartsOf(SceneManager.GetActiveScene().path, layout.Name), SceneManager.GetActiveScene()); }
                catch (ArgumentException e) { throw new ArgumentException($"The layout '{layout.Name}' does not fit its base any more: {e.Message}"); }
            if (plain.Count > 0 || layout.ByHand != null)
                foreach (var g in UnityCompat.FindAll<UnityWalkGrid>().Where(g => g.source == UnityWalkGrid.BakeSource.NavMesh).OrderBy(g => g.name, StringComparer.Ordinal))
                    done.Warnings.Add($"the walk grid '{g.name}' is baked from the NavMesh and does not follow the layout: it keeps the base's cells.");
            foreach (var g in UnityCompat.FindAll<UnityWalkGrid>().OrderBy(g => g.name, StringComparer.Ordinal))
                if (g.NeedsBake || !grids.TryGetValue(g, out string before) || before != WalkGridModels.Fingerprint(g))
                {
                    g.Bake();
                    done.Baked.Add(g.name);
                }
            foreach (var m in UnityCompat.FindAll<UnityTravelMatrix>().OrderBy(m => m.name, StringComparer.Ordinal))
                if (m.OlderThanScene() && m.Refill()) done.Refilled.Add(m.name);
            // the edits said theirs: once the whole layout stands, with what was done by hand and the matrices filled again
            done.Warnings.RemoveAll(TravelEffects.SaysLeftBehind);
            done.Warnings.AddRange(leftBehind());
            done.Warnings.AddRange(SimuLeanCommands.Told(joined));
            var own = done.Warnings.Select(w => Named(layout.Name, w)).ToList();
            done.Warnings.Clear();
            done.Warnings.AddRange(done.OfBase.Concat(own));
            if (done.Baked.Count + done.Refilled.Count > 0) EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
            return done;
        }

        /// <summary>Opens <paramref name="layout"/> on the scene, which stays with it (unsaved) until the base is opened again.</summary>
        internal static Replayed OpenOn(SceneLayout layout)
        {
            if (NotReady() is string why) throw new InvalidOperationException("layouts: " + why);
            string path = SceneManager.GetActiveScene().path;
            try
            {
                var done = Replay(layout);
                SetOpen(layout.Name);
                return done;
            }
            catch
            {
                EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                throw;
            }
        }

        // ── saving what the scene shows ──────────────────────────────────────

        // working copies, beside no scene of the user's and never kept
        private const string Copy = "Assets/__SimuLeanLayout__.unity", CopyParts = "Assets/__SimuLeanLayout__.prefab";

        /// <summary>Saves the scene as it stands as the layout <paramref name="name"/>: the open one, or a new one (from the open
        /// layout, or from the base with what was changed on it). What was changed by hand is worked out against the base, done
        /// again on it and compared: when something cannot be kept nothing is saved, and the scene stays as it was.</summary>
        /// <param name="atBase">Done while the scene is its base, before the layout is made on it again.</param>
        internal static (SceneLayout layout, Replayed done) SaveOpen(string name, string note = null, Action atBase = null)
        {
            var scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("save: the scene is playing: stop it first.");
            if (SceneManager.sceneCount > 1) throw new InvalidOperationException("save: other scenes are open beside it: close them first.");
            string path = scene.path, was = SessionState.GetString(OpenKey, "");
            string folder = LayoutFiles.FolderOf(path);   // refuses an untitled scene
            string open = Open?.name;
            name = LayoutFiles.CheckName(name);
            if (open != null && string.Equals(open, name, StringComparison.OrdinalIgnoreCase)) name = open;
            else if (LayoutFiles.Find(path, name) is string taken) throw new ArgumentException($"There is already a layout '{taken}': give another name, or open it to change it.");
            var from = open != null ? LayoutFiles.Read(path, open) : new SceneLayout();
            var layout = new SceneLayout { Name = name, Note = string.IsNullOrWhiteSpace(note) ? from.Note : note.Trim(), Operations = from.Operations };
            if (open == null && !scene.isDirty)
            {   // a new layout of the base as it is: nothing to compare yet
                layout.Base = ModelComparison.Fingerprint(SceneStudy.ModelOf());
                atBase?.Invoke();
                LayoutFiles.Write(path, layout);
                SetOpen(name);
                return (layout, new Replayed());
            }
            var selected = Selection.gameObjects.Select(g => SimuLeanCommands.PathOf(g.transform)).ToList();
            // a field set by code on a prefab's instance is written with a scene only once it is recorded
            foreach (var c in UnityCompat.FindAll<MonoBehaviour>(true))
                if (c != null && SimuLeanCommands.IsSimuLean(c) && PrefabUtility.IsPartOfPrefabInstance(c)) PrefabUtility.RecordPrefabInstancePropertyModifications(c);
            AssetDatabase.DeleteAsset(CopyParts);
            bool copied;
            Copying = true;
            try { copied = EditorSceneManager.SaveScene(scene, Copy, true); }
            finally { Copying = false; }
            if (!copied) throw new InvalidOperationException("save: the working copy of the scene could not be written: nothing was changed.");
            var kept = new[] { LayoutFiles.PathOf(path, name), LayoutFiles.PartsOf(path, name) }.Select(p => (path: p, bytes: LayoutFiles.Bytes(p))).ToList();
            try
            {
                Replayed done;
                try
                {
                    var clean = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
                    layout.Base = ModelComparison.Fingerprint(SceneStudy.ModelOf());
                    atBase?.Invoke();
                    var ids = SceneEdits.Ids(clean);
                    var notKept = new List<string>();
                    bool light = false;
                    done = Replay(layout, () =>
                    {
                        var edited = EditorSceneManager.OpenScene(Copy, OpenSceneMode.Additive);
                        light = Light(edited) != Light(clean);
                        layout.ByHand = SceneEdits.Between(clean, edited, ids, CopyParts, notKept);
                        if (notKept.Count > 0)
                            throw new InvalidOperationException($"The layout was not saved: it cannot keep {notKept.Count} of the changes made by hand ({string.Join("; ", notKept.Take(12))}" +
                                                                $"{(notKept.Count > 12 ? "; …" : "")}). Undo them, or make them in the base. The scene shows your work as it was.");
                        EditorSceneManager.CloseScene(edited, true);
                    });
                    if (light) done.Warnings.Add(Named(name, "the scene's lighting (sky, fog, ambient light) was changed: it belongs to the scene, and a layout does not keep it."));
                    if (layout.ByHand?["added"] != null)
                    {
                        string parts = LayoutFiles.PartsOf(path, name);
                        SimuLeanModels.EnsureFolder(folder);
                        LayoutFiles.PutBack(parts, LayoutFiles.Bytes(CopyParts));   // over the one there was, which stays the same asset
                    }
                    LayoutFiles.Write(path, layout);
                }
                catch
                {
                    try { foreach (var file in kept) LayoutFiles.PutBack(file.path, file.bytes); }
                    finally { BackTo(path, was); }
                    throw;
                }
                SetOpen(name);
                Selection.objects = selected.Select(GameObject.Find).Where(g => g != null).Cast<UnityEngine.Object>().ToArray();
                return (layout, done);
            }
            finally
            {
                AssetDatabase.DeleteAsset(Copy);
                AssetDatabase.DeleteAsset(CopyParts);
            }
        }

        // the scene as it was before saving began: the objects of the working copy, in the scene of the base's path
        private static void BackTo(string path, string open)
        {
            var copy = SceneManager.GetSceneByPath(Copy);
            if (copy.IsValid() && copy.isLoaded) EditorSceneManager.CloseScene(copy, true);
            var scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
            copy = EditorSceneManager.OpenScene(Copy, OpenSceneMode.Additive);
            foreach (var root in scene.GetRootGameObjects()) UnityEngine.Object.DestroyImmediate(root);
            foreach (var root in copy.GetRootGameObjects()) SceneManager.MoveGameObjectToScene(root, scene);
            EditorSceneManager.CloseScene(copy, true);
            SessionState.SetString(OpenKey, open);
            EditorSceneManager.MarkSceneDirty(scene);
        }

        private static string Light(Scene scene)
        {
            var active = SceneManager.GetActiveScene();
            SceneManager.SetActiveScene(scene);
            try
            {
                return string.Join("|", RenderSettings.skybox != null ? RenderSettings.skybox.name : "", RenderSettings.ambientMode, RenderSettings.ambientLight, RenderSettings.ambientEquatorColor,
                                   RenderSettings.ambientGroundColor, RenderSettings.ambientIntensity, RenderSettings.fog, RenderSettings.fogMode, RenderSettings.fogColor, RenderSettings.fogDensity,
                                   RenderSettings.fogStartDistance, RenderSettings.fogEndDistance, RenderSettings.reflectionIntensity);
            }
            finally { SceneManager.SetActiveScene(active); }
        }

        // ── the edits of a layout ────────────────────────────────────────────

        /// <summary>The types of the objects of the base that <paramref name="op"/> names, or null when it names none of them.</summary>
        internal static string Expected(JObject op)
        {
            var types = new[] { "object", "from", "to" }.Where(k => op[k]?.Type == JTokenType.String).Select(k => TypeOf((string)op[k])).ToList();
            return types.Count == 0 || types.All(t => t == null) ? null : string.Join(" -> ", types.Select(t => t ?? "?"));
        }

        private static string TypeOf(string name)
        {
            GameObject go;
            try { go = SimuLeanCommands.FindObject(name); }
            catch (ArgumentException) { return null; }   // not in the base: an object the layout itself makes, or a mistake its edit tells
            var own = go.GetComponents<MonoBehaviour>().Where(c => c != null && SimuLeanCommands.IsSimuLean(c)).ToList();
            var main = own.FirstOrDefault(c => c is SElement) ?? own.FirstOrDefault(c => c is UnityResourceTeam) ?? own.FirstOrDefault();
            return main != null ? main.GetType().Name : "GameObject";
        }

        /// <summary>The edits as a layout keeps them: templates written out, each with the type of the object it is for, to be
        /// called on the base before they are applied.</summary>
        internal static JArray Written(IEnumerable<JObject> operations)
        {
            var kept = new JArray();
            foreach (var op in operations)
            {
                var o = (JObject)op.DeepClone();
                o.Remove("expects");
                if (Expected(o) is string type) o["expects"] = type;
                kept.Add(o);
            }
            return kept;
        }

        /// <summary>The places the edits found by themselves (beside another object, or none given), as the coordinates they
        /// came to (<paramref name="stood"/>: after each edit, since a later one may move its parent): a layout keeps
        /// absolute places, so a change of the base does not move them.</summary>
        internal static void FixPlaces(JArray operations, List<Vector3?> stood)
        {
            for (int i = 0; i < operations.Count; i++)
            {
                var op = (JObject)operations[i];
                string kind = ((string)op["op"] ?? "").ToLowerInvariant();
                bool beside = kind == "move" && op["near"] != null;
                bool placed = (kind == "add" || kind == "add_team") && op["x"] == null && op["z"] == null && op["parent"] == null;
                if (!beside && !placed || !(stood[i] is Vector3 at)) continue;
                foreach (string k in new[] { "near", "side", "gap", "align" }) op.Remove(k);
                op["x"] = at.x;
                op["z"] = at.z;
            }
        }

        private static string Said(JObject op)
            => ((string)op["op"] ?? "?") + string.Concat(new[] { "object", "from", "to", "key" }.Where(k => op[k] != null).Select(k => " " + op[k]));

        // ── what a layout changes on the floor ───────────────────────────────

        /// <summary>Placed: the placed model it is, or is drawn in (a placeholder's box), which the commands can move; null of
        /// anything else.</summary>
        internal sealed class Place
        {
            public string Path, Name, Placed;
            public Vector3 At;
            public float Yaw;
            public float[] Size;
            public bool Drawn;
            public ModelLayout.Footprint? Plan;
        }

        /// <summary>Where everything of the scene stands: every element, team and node, then what is only seen or walked round — the
        /// walls and columns of the building and the decoration (<see cref="Place.Drawn"/>).</summary>
        internal static List<Place> Places(LayoutCheck.Layout layout)
        {
            var places = new List<Place>();
            // what a crane carries stands beside nothing
            var plans = layout.Items.Where(i => !i.Carried && (i.Kind == LayoutCheck.ItemKind.Element || i.Kind == LayoutCheck.ItemKind.Decor))
                              .GroupBy(i => i.Object).ToDictionary(g => g.Key, g => g.First().Plan);
            ModelLayout.Footprint? PlanOf(GameObject go) => plans.TryGetValue(go, out var plan) ? plan : null;
            // in the order of the hierarchy, so that the sentences come in the same order every time: Unity finds them in no order
            var all = UnityCompat.FindAllInHierarchyOrder<SElement>().Cast<MonoBehaviour>().Concat(UnityCompat.FindAllInHierarchyOrder<UnityResourceTeam>())
                                 .Concat(UnityCompat.FindAllInHierarchyOrder<UnityTransportNode>());
            foreach (var c in all)
                places.Add(new Place
                {
                    Path = SimuLeanCommands.PathOf(c.transform), Name = c.name, At = c.transform.position, Yaw = c.transform.eulerAngles.y,
                    Size = c is SElement ? ModelLayout.SizeOf(c.gameObject) : null, Plan = PlanOf(c.gameObject),
                });
            var drawn = layout.BuildingPieces.Keys.Concat(layout.Of(LayoutCheck.ItemKind.Decor).Select(i => i.Object)).Distinct();
            foreach (var go in UnityCompat.InHierarchyOrder(drawn.Select(o => o.transform)).Select(t => t.gameObject))
                places.Add(new Place { Path = SimuLeanCommands.PathOf(go.transform), Name = go.name, At = go.transform.position, Yaw = go.transform.eulerAngles.y, Drawn = true, Plan = PlanOf(go), Placed = PlacedAs(go) });
            return places;
        }

        private static string PlacedAs(GameObject go)
        {
            var box = go.GetComponentInParent<PlaceholderBox>(true);
            return box != null ? box.name : SimuLeanCommands.IsPlacedObject(go) ? go.name : null;
        }

        // m: nearer than this, something drawn stands beside an element
        private const float Beside = 1f;

        /// <summary>The decoration that stood beside an element which moved, and stayed: its bench, its tool rack. A sentence for each
        /// element, with the element that each thing stands beside now (two stations that changed places). Not what is nearer to another element, stands beside it still, is above it or is larger (scenery).</summary>
        internal static List<string> LeftBeside(List<Place> from, List<Place> to)
        {
            float Gap(ModelLayout.Footprint a, ModelLayout.Footprint b)
                => new[] { a.AxisX, a.AxisZ, b.AxisX, b.AxisZ }.Max(n => Mathf.Max(a.Along(n).min - b.Along(n).max, b.Along(n).min - a.Along(n).max, 0f));
            var after = to.ToLookup(p => p.Path, StringComparer.Ordinal);
            var elements = from.Where(p => !p.Drawn && p.Plan != null).ToList();
            var moved = to.Where(p => !p.Drawn && p.Plan != null).ToList();
            var left = new List<(Place element, Place stayed, string beside)>();
            foreach (var d in from.Where(p => p.Drawn && p.Plan != null))
            {
                if (elements.Count == 0 || !after[d.Path].Any(p => Vector3.Distance(p.At, d.At) <= 0.005f)) continue;
                var plan = d.Plan.Value;
                var e = elements.OrderBy(x => Gap(x.Plan.Value, plan)).ThenBy(x => Vector2.Distance(x.Plan.Value.Center, plan.Center)).First();
                var own = e.Plan.Value;
                if (Gap(own, plan) > Beside || plan.MinY > own.MaxY || Mathf.Max(plan.Half.x, plan.Half.y) > Mathf.Max(1.5f, own.Half.x, own.Half.y)) continue;
                var now = after[e.Path].ToList();
                if (now.Count != 1 || now[0].Plan == null || Vector3.Distance(now[0].At, e.At) < 0.5f || Gap(now[0].Plan.Value, plan) <= Beside) continue;
                var next = moved.OrderBy(x => Gap(x.Plan.Value, plan)).FirstOrDefault(x => Gap(x.Plan.Value, plan) <= Beside);
                left.Add((e, d, next?.Name));
            }
            return left.GroupBy(l => l.element).Select(g =>
            {
                bool one = g.Count() == 1;
                // the commands move a placed model; anything else drawn, only a person
                var byHand = g.Where(l => l.stayed.Placed == null).Select(l => l.stayed.Name).ToList();
                string how = byHand.Count == 0 ? "operation move" : byHand.Count == g.Count() ? "by hand, with the layout open"
                                               : $"operation move; {TravelEffects.Names(byHand)} by hand, with the layout open";
                string stay = string.Join("; ", g.GroupBy(l => l.beside).Select(b => TravelEffects.Names(b.Select(l => l.stayed.Placed ?? l.stayed.Name))
                                                                                     + (b.Key == null ? "" : $" (now beside '{b.Key}')")));
                return $"'{g.Key.Name}' moved, and what stood beside it stays where it was: {stay}. " +
                       $"If {(one ? "it belongs" : "they belong")} to '{g.Key.Name}', move {(one ? "it" : "them")} too ({how}) and save the layout again.";
            }).ToList();
        }

        /// <summary>From <paramref name="a"/> to <paramref name="b"/>, a line each: moved, turned, longer, new, gone; the model first.
        /// Several drawn objects moved alike (a room's furniture) share a line.</summary>
        internal static List<string> Moves(List<Place> a, List<Place> b)
        {
            string M(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
            string At(Vector3 p) => $"({M(p.x)}, {M(p.z)})";
            // two objects may have one path (three chairs side by side): those that stand where one stood are the ones that stayed
            var pairs = new List<(Place was, Place now)>();
            var before = a.ToLookup(p => p.Path, StringComparer.Ordinal);
            var after = b.ToLookup(p => p.Path, StringComparer.Ordinal);
            foreach (string path in before.Select(g => g.Key).Union(after.Select(g => g.Key)).OrderBy(k => k, StringComparer.Ordinal))
            {
                var was = before[path].ToList();
                var now = after[path].ToList();
                if (was.Count > 1 || now.Count > 1)
                    foreach (var p in was.ToList())
                    {
                        int same = now.FindIndex(q => Vector3.Distance(p.At, q.At) <= 0.005f && Mathf.Abs(Mathf.DeltaAngle(p.Yaw, q.Yaw)) <= 0.1f);
                        if (same < 0) continue;
                        now.RemoveAt(same);
                        was.Remove(p);
                    }
                pairs.AddRange(MovedAlike(was, now));
            }
            var lines = new List<string>();
            var alike = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var kinds = new List<(string line, string said)>();
            foreach (var (was, now) in pairs.Where(p => p.now != null).OrderBy(p => p.now.Drawn))
            {
                if (was == null) { lines.Add($"+ {now.Name} at {At(now.At)}"); continue; }
                var said = new List<string>();
                float far = Vector3.Distance(was.At, now.At), turn = Mathf.DeltaAngle(was.Yaw, now.Yaw);
                if (far > 0.005f) said.Add($"moved {M(far)} m, {At(was.At)} -> {At(now.At)}");
                if (Mathf.Abs(turn) > 0.1f) said.Add($"turned {M(turn)} degrees");
                else if (was.Size != null && now.Size != null && (Mathf.Abs(was.Size[0] - now.Size[0]) > 0.05f || Mathf.Abs(was.Size[1] - now.Size[1]) > 0.05f))
                    said.Add($"size {M(was.Size[0])} x {M(was.Size[1])} -> {M(now.Size[0])} x {M(now.Size[1])} m");
                if (said.Count == 0) continue;
                string line = $"{now.Name}: {string.Join("; ", said)}";
                if (!now.Drawn || Mathf.Abs(turn) > 0.1f) { lines.Add(line); continue; }
                var d = now.At - was.At;
                string by = $"{M(d.x)}, {M(d.y)}, {M(d.z)}";
                if (!alike.TryGetValue(by, out var names)) { alike[by] = names = new List<string>(); kinds.Add((line, by)); }
                names.Add(now.Name);
            }
            foreach (var (line, by) in kinds)
                lines.Add(alike[by].Count == 1 ? line : $"{alike[by].Count} objects that are only drawn or walked round ({TravelEffects.Names(alike[by].Distinct())}): moved by ({by})");
            lines.AddRange(pairs.Where(p => p.now == null).OrderBy(p => p.was.Drawn).Select(p => $"- {p.was.Name}"));
            return lines;
        }

        // Objects of one path that did not stay, each with the place it went to: first the move and turn that the most of them share, then
        // the shortest. Unity gives them in any order, so theirs counts for nothing. Those left over are new or gone.
        private static IEnumerable<(Place was, Place now)> MovedAlike(List<Place> was, List<Place> now)
        {
            if (was.Count == 0 || now.Count == 0 || was.Count == 1 && now.Count == 1)
                return Enumerable.Range(0, Math.Max(was.Count, now.Count)).Select(i => (i < was.Count ? was[i] : null, i < now.Count ? now[i] : null));
            List<Place> Sorted(List<Place> places) => places.OrderBy(p => p.At.x).ThenBy(p => p.At.z).ThenBy(p => p.At.y).ThenBy(p => p.Yaw).ToList();
            was = Sorted(was);
            now = Sorted(now);
            int Cm(float v) => Mathf.RoundToInt(v * 100f);
            var moves = was.SelectMany(p => now, (p, q) => (p, q, by: q.At - p.At, turn: Mathf.DeltaAngle(p.Yaw, q.Yaw)))
                           .GroupBy(m => (Cm(m.by.x), Cm(m.by.y), Cm(m.by.z), Mathf.RoundToInt(m.turn)))
                           .OrderByDescending(g => g.Count()).ThenBy(g => g.First().by.sqrMagnitude).ThenBy(g => Mathf.Abs(g.First().turn));
            var pairs = new List<(Place was, Place now)>();
            var from = new HashSet<Place>();
            var to = new HashSet<Place>();
            foreach (var m in moves.SelectMany(g => g))
            {
                if (from.Contains(m.p) || to.Contains(m.q)) continue;
                from.Add(m.p);
                to.Add(m.q);
                pairs.Add((m.p, m.q));
            }
            pairs.AddRange(was.Where(p => !from.Contains(p)).Select(p => (p, (Place)null)));
            pairs.AddRange(now.Where(q => !to.Contains(q)).Select(q => ((Place)null, q)));
            return pairs;
        }
    }

    /// <summary>While a scene shows a layout its file is not written: saved, the layout would be the base of all the others.</summary>
    internal sealed class LayoutGuard : AssetModificationProcessor
    {
        private static AssetMoveResult OnWillMoveAsset(string from, string to)
        {
            LayoutReplay.SceneMoves(from, to);
            return AssetMoveResult.DidNotMove;   // Unity moves it
        }

        private static string[] OnWillSaveAssets(string[] paths)
        {
            string scene = LayoutReplay.ProtectedScene;
            if (scene.Length == 0 || !paths.Contains(scene)) return paths;
            const string said = "The scene shows a layout: its file, the base, was not saved. Save the layout (SimuLean window, Model tab, or the Layout bar of the scene view), " +
                                "or go back to the base.";
            Debug.LogWarning("[SimuLean] " + said);
            Notice.InScene(said);
            return paths.Where(p => p != scene).ToArray();
        }
    }
}
