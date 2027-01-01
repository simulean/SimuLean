using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor
{
    public partial class SimuLeanWindow
    {
        private const float TileW = 92f, TileH = 96f, Thumb = 52f;
        private readonly Dictionary<string, Texture2D> previews = new Dictionary<string, Texture2D>();
        private static GUIStyle tileName, tileGlyph;
        private Entry pressed;
        private Vector2 pressPos;

        private const string PrefLibraryTools = "SimuLean_LibraryTools";
        private SimuLeanProjectSettings packSettings;
        private HashSet<string> scenePacks = new HashSet<string>();
        private double scenePacksAt = -10;

        private Vector2 elementsScroll, toolsScroll;

        private void DrawLibrary()
        {
            bool tools = EditorPrefs.GetBool(PrefLibraryTools, false);
            EditorGUILayout.BeginHorizontal();
            int pick = GUILayout.Toolbar(tools ? 1 : 0, new[] { "Elements", "Tools" }, EditorStyles.miniButton, GUILayout.Width(150));
            if ((pick == 1) != tools) { tools = pick == 1; EditorPrefs.SetBool(PrefLibraryTools, tools); }
            search = EditorGUILayout.TextField(search, EditorStyles.toolbarSearchField);
            if (GUILayout.Button("✕", EditorStyles.miniButton, GUILayout.Width(22))) { search = ""; GUI.FocusControl(null); }
            EditorGUILayout.EndHorizontal();
            var shown = ShownPacks();
            DrawPacks(shown);
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(tools ? "Model tools: lists, downtimes, logic, data and analysis."
                                             : "Click a tile to place it at the view's centre, or drag it into the Scene view.", EditorStyles.wordWrappedMiniLabel, GUILayout.MinWidth(40));
            DrawFoldAll();
            DrawBringIn();
            EditorGUILayout.EndHorizontal();

            bool visuals = PackSettings().showVisuals;
            var visible = entries.Where(e => e.IsTool == tools && !e.Hidden && shown.Contains(e.Pack) && (visuals || !e.Visual)
                                             && e.Available && Matches(e.Name, e.Description)).ToList();
            if (string.IsNullOrEmpty(search)) FoldVariants(visible);   // a search shows every match on its own
            else variantsOf.Clear();
            // each tab keeps its own scroll position (switching packs or tabs does not jump to the top)
            var scrollPos = tools ? toolsScroll : elementsScroll;
            scrollPos = EditorGUILayout.BeginScrollView(scrollPos);
            DrawPackContent();
            float width = BodyWidth - 16;
            int cols = Mathf.Max(1, Mathf.FloorToInt(width / (TileW + 4)));
            if (tools)
                foreach (string role in SimuLeanRoles.Tools)
                    Section(SimuLeanRoles.Heading(role), role, visible.Where(e => e.Role == role).ToList(), width, cols);
            else
            {
                // the core: a section per role; then each pack under its name, its roles as captions
                foreach (string role in SimuLeanRoles.Elements)
                {
                    var own = InSection(visible, SimuLeanPacks.Core, role);
                    if (own.Count == 0) continue;
                    // the header counts the captioned entries too (a section's examples): a search may show only them
                    if (!Fold("Library." + role, SimuLeanRoles.Heading(role), GroupColor(RoleColour(role)), $"{own.Count}", found: !string.IsNullOrEmpty(search))) continue;
                    Captioned(own, null, width, cols);
                }
                foreach (string pack in SimuLeanPacks.Optional)
                {
                    int count = visible.Count(e => e.Pack == pack);
                    if (count == 0) continue;
                    bool installed = LibraryModels.IsInstalled(pack);
                    if (!Fold("Library.Pack." + pack, pack, PackColor(pack), installed ? $"{count}" : $"{count} · not installed", found: !string.IsNullOrEmpty(search))) continue;
                    if (!installed) NotInstalledNote(pack);
                    foreach (string role in SimuLeanRoles.Elements)
                        Captioned(InSection(visible, pack, role), SimuLeanRoles.Heading(role), width, cols);
                }
            }
            // a search also finds what is hidden (a pack, the visuals): say so, with a switch
            if (!string.IsNullOrEmpty(search))
            {
                foreach (var g in entries.Where(e => e.IsTool == tools && !shown.Contains(e.Pack) && Matches(e.Name, e.Description)).GroupBy(e => e.Pack))
                    HiddenNote($"{g.Count()} more in the {g.Key} pack (hidden)", g.ToList(), () => SetPackShown(g.Key, true));
                bool Found(Entry e) => !e.Hidden && e.Available && Matches(e.Name, e.Description);
                var others = entries.Where(e => e.IsTool != tools && Found(e)).ToList();
                if (others.Count > 0) HiddenNote($"{others.Count} more in {(tools ? "Elements" : "Tools")}", others, () => EditorPrefs.SetBool(PrefLibraryTools, !tools));
                else if (!entries.Any(e => e.IsTool == tools && Found(e))) EditorGUILayout.LabelField($"Nothing matches '{search}'.", EditorStyles.miniLabel);
                if (!visuals)
                {
                    var hiddenVisuals = entries.Where(e => e.IsTool == tools && e.Visual && shown.Contains(e.Pack) && Matches(e.Name, e.Description)).ToList();
                    if (hiddenVisuals.Count > 0) HiddenNote($"{hiddenVisuals.Count} more among the visuals (hidden)", hiddenVisuals, () => SetVisualsShown(true));
                }
            }
            EditorGUILayout.EndScrollView();
            if (tools) toolsScroll = scrollPos; else elementsScroll = scrollPos;
        }

        // what comes from a file, beside what is placed by hand
        private void DrawBringIn()
        {
            var label = new GUIContent("From a file", "Brings into the model what another program made: the drawing of the plant, the roads of a map, a table of data.");
            var r = GUILayoutUtility.GetRect(label, EditorStyles.miniPullDown, GUILayout.Width(84));
            GuidedTour.Frame(r, "From a file");
            if (!EditorGUI.DropdownButton(r, label, FocusType.Keyboard, EditorStyles.miniPullDown)) return;
            var menu = new GenericMenu();
            void Add(string text, GenericMenu.MenuFunction act) { if (SimuLeanMenu.CanEdit) menu.AddItem(new GUIContent(text), false, act); else menu.AddDisabledItem(new GUIContent(text)); }
            Add(FloorPlanWindow.Title + " (DXF)…", FloorPlanWindow.Open);
            Add("Roads from a Map…", SimuLean.Gis.Editor.RoadImportWindow.Open);
            Add("Table of Data (CSV, Excel)…", () => { EditorPrefs.SetBool(PrefFold + "Data.Import", true); Take(TabIndex("Data")); scroll = Vector2.zero; Repaint(); });
            menu.DropDown(r);
        }

        private void Section(string title, string colourGroup, List<Entry> list, float width, int cols)
        {
            if (list.Count == 0) return;
            if (!Fold("Library.Tools." + title, title, GroupColor(colourGroup), $"{list.Count}", found: !string.IsNullOrEmpty(search))) return;
            Tiles(list, width, cols);
        }

        /// <summary>A pack's entries of one role, in the section's order: resources before their paths, then by their
        /// order and name.</summary>
        internal static List<Entry> InSection(IEnumerable<Entry> entries, string pack, string role)
            => entries.Where(e => e.Pack == pack && e.Role == role)
                      .OrderBy(e => e.Group == "Transport" ? 1 : 0).ThenBy(e => e.SectionOrder).ThenBy(e => e.Name).ToList();

        // the colour strip of a core section's header
        private static string RoleColour(string role)
            => role == SimuLeanRoles.Resources ? "Resources" : role == SimuLeanRoles.Templates || role == SimuLeanRoles.Visuals ? "Presets" : "Flow";

        /// <summary>A section's tiles: those without a sub-heading under <paramref name="caption"/> (null = none, the
        /// section has its header), then each sub-heading's under its own caption.</summary>
        private void Captioned(List<Entry> own, string caption, float width, int cols)
        {
            if (own.Count == 0) return;
            foreach (var group in own.GroupBy(e => e.Subheading ?? "").OrderBy(g => g.Key.Length == 0 ? 0 : 1))
            {
                string title = group.Key.Length == 0 ? caption : caption == null ? group.Key : $"{caption} · {group.Key}";
                if (title != null) EditorGUILayout.LabelField(title, EditorStyles.miniBoldLabel);
                Tiles(group.ToList(), width, cols);
            }
        }

        // ── variants folded under their element ─────────────────

        // tile → its folded variants (this draw); the tiles opened (per user session)
        private readonly Dictionary<Entry, List<Entry>> variantsOf = new Dictionary<Entry, List<Entry>>();
        private readonly HashSet<string> unfolded = new HashSet<string>();

        private void FoldVariants(List<Entry> visible)
        {
            variantsOf.Clear();
            foreach (var fold in Fold(visible, entries)) variantsOf[fold.Key] = fold.Value;
        }

        /// <summary>Takes the variants out of the visible list and answers them by the tile they hang under. A variant
        /// folds only under a tile of its own pack and role that shares its script: its element's tile, or the first
        /// preset of its family; an element left out of the Library is drawn by its first variant (the Conveyor for the
        /// lanes). A sector's variant of another pack's element stays a tile of its sector, and a variant with another
        /// role a tile of its own section, so a section shows what it holds and nothing of it turns up under a tile
        /// elsewhere.</summary>
        internal static Dictionary<Entry, List<Entry>> Fold(List<Entry> visible, IReadOnlyCollection<Entry> all)
        {
            var folds = new Dictionary<Entry, List<Entry>>();
            foreach (var group in visible.Where(e => e.VariantOf != null).GroupBy(e => (e.VariantOf, e.Family, e.Pack, e.Role)).ToList())
            {
                var variants = group.OrderBy(e => e.SectionOrder).ThenBy(e => e.Name).ToList();
                bool family = !string.IsNullOrEmpty(group.Key.Family);   // a family: its first preset is the tile
                bool OwnElement(Entry e) => e.MenuPath == null && e.Type == group.Key.VariantOf && e.Pack == group.Key.Pack && e.Role == group.Key.Role;
                Entry tile = family ? null : visible.FirstOrDefault(OwnElement);
                bool baseHidden = family || all.Any(e => OwnElement(e) && e.Hidden);
                if (tile == null && !baseHidden) continue;   // no tile of its pack, role and script: the variants stay as tiles
                if (tile == null) { tile = variants[0]; variants.RemoveAt(0); }
                if (variants.Count == 0) continue;
                foreach (var v in variants) visible.Remove(v);
                folds[tile] = variants;
            }
            return folds;
        }

        // the list as drawn: an unfolded tile followed by its variants
        private List<Entry> WithVariants(List<Entry> list)
        {
            var drawn = new List<Entry>(list.Count);
            foreach (var e in list)
            {
                drawn.Add(e);
                if (variantsOf.TryGetValue(e, out var vs) && unfolded.Contains(e.Name)) drawn.AddRange(vs);
            }
            return drawn;
        }

        private bool IsVariantShown(Entry e) => variantsOf.Any(kv => kv.Value.Contains(e) && unfolded.Contains(kv.Key.Name));

        private void Tiles(List<Entry> list, float width, int cols)
        {
            list = WithVariants(list);
            for (int i = 0; i < list.Count; i += cols)
            {
                var row = GUILayoutUtility.GetRect(width, TileH + 4);
                for (int k = 0; k < cols && i + k < list.Count; k++)
                    DrawTile(new Rect(row.x + k * (TileW + 4), row.y, TileW, TileH), list[i + k]);
            }
        }

        private static void HiddenNote(string text, List<Entry> found, Action show)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField($"{text}: {string.Join(", ", found.Take(4).Select(e => e.Name))}" + (found.Count > 4 ? "…" : ""), EditorStyles.miniLabel);
            if (GUILayout.Button("Show", EditorStyles.miniButton, GUILayout.Width(48))) show();
            EditorGUILayout.EndHorizontal();
        }

        // the pack switches: the optional packs that have entries; a pack an open scene uses is shown while it does
        private void DrawPacks(HashSet<string> shown)
        {
            var packs = SimuLeanPacks.Optional.Where(p => SimuLeanPacks.CanHide(p) && entries.Any(e => e.Pack == p)).ToList();
            var settings = PackSettings();
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField(new GUIContent("Packs", "Sector libraries shown in the Library. Core (elements, resources, transport, " +
                                                      "storage, building kit, tools) and the modules (Continuous) are always shown. A pack the open scene uses is shown " +
                                                      "while it does. The choice is the project's (ProjectSettings/SimuLeanSettings.json)."),
                                       EditorStyles.miniBoldLabel, GUILayout.Width(40));
            float x = 48;
            // the packs go on in another row where they do not fit
            void Room(GUIContent label)
            {
                float w = EditorStyles.miniButton.CalcSize(label).x + 6;
                if (x + w > BodyWidth) { EditorGUILayout.EndHorizontal(); EditorGUILayout.BeginHorizontal(); GUILayout.Space(46); x = 48; }
                x += w;
            }
            foreach (string p in packs)
            {
                bool on = settings.shownPacks.Contains(p);
                bool inScene = !on && scenePacks.Contains(p);
                bool missing = !LibraryModels.IsInstalled(p);
                var label = new GUIContent((inScene ? p + " (in scene)" : p) + (missing ? " ⤓" : ""),
                                           (inScene ? "Hidden, but the open scene uses it: shown while it does. " : "") +
                                           (missing ? "Its content is not installed (Pack content, below)." : ""));
                Room(label);
                bool now = GUILayout.Toggle(on || inScene, label, EditorStyles.miniButton, GUILayout.ExpandWidth(false));
                var button = GUILayoutUtility.GetLastRect();
                if (now) EditorGUI.DrawRect(new Rect(button.x + 2, button.yMax - 2, button.width - 4, 2), PackColor(p));   // as its section and its examples
                if (now != (on || inScene)) SetPackShown(p, now);
            }
            Room(new GUIContent("Visuals"));
            bool vis = PackSettings().showVisuals;
            bool nowVis = GUILayout.Toggle(vis, new GUIContent("Visuals", "Decoration only — buildings, furniture, fences, decor of every shown " +
                                                               "pack: it adds models, no element, and a run is the same without it."),
                                           EditorStyles.miniButton, GUILayout.ExpandWidth(false));
            if (nowVis != vis) SetVisualsShown(nowVis);
            GUILayout.FlexibleSpace();
            EditorGUILayout.EndHorizontal();
        }

        // ── pack content: installed, not installed, update available ─────────

        private const string PrefPackContent = "SimuLean_PackContent";
        private List<PackStatus> packStatus;
        private double packStatusAt = -10;

        private List<PackStatus> PackStatuses()
        {
            if (packStatus == null || EditorApplication.timeSinceStartup - packStatusAt > 2)
            {
                packStatusAt = EditorApplication.timeSinceStartup;
                packStatus = PackInstaller.Packs().Select(PackInstaller.Status).ToList();
            }
            return packStatus;
        }

        // a pack's content changed: its state, the tiles' previews and the examples are read again
        private void PackContentChanged()
        {
            packStatus = null;
            previews.Clear();
            exampleList = null;
            Repaint();
            GUIUtility.ExitGUI();
        }

        /// <summary>The content of each pack — its models, prefabs and example scenes, installed apart from the code —
        /// with what can be done about it: Install, Update, Remove, and an archive downloaded by hand.</summary>
        private void DrawPackContent()
        {
            var all = PackStatuses();
            if (all.Count == 0) return;
            int pending = all.Count(s => s.State != PackState.Installed);
            bool open = EditorPrefs.GetBool(PrefPackContent, pending > 0);
            bool now = EditorGUILayout.Foldout(open, new GUIContent(pending == 0 ? "Pack content: all installed" : $"Pack content: {pending} to install or update",
                "A pack's models, prefabs and example scenes are installed apart from SimuLean itself, from the files of its release " +
                "(Assets/SimuLean.Packs/<Pack>). Nothing is downloaded until you click Install."), true);
            if (now != open) EditorPrefs.SetBool(PrefPackContent, now);
            if (!now) return;
            EditorGUILayout.LabelField("Each pack's elements come with SimuLean; its 3D models, prefabs and example scenes are installed here.", EditorStyles.wordWrappedMiniLabel);
            foreach (var s in all)
            {
                EditorGUILayout.BeginHorizontal();
                GUILayout.Space(14);
                EditorGUILayout.LabelField(s.Pack, EditorStyles.miniBoldLabel, GUILayout.Width(96));
                EditorGUILayout.LabelField(s.Label(), EditorStyles.miniLabel, GUILayout.MinWidth(60));
                // the showcases take their models from other packs: they are chosen one by one, with what each needs
                bool choose = s.Pack == SimuLeanPacks.Showcases && s.State != PackState.UpdateAvailable;
                if (choose && s.Archive != null && !s.Development
                    && GUILayout.Button(new GUIContent("Choose…", "Tick the showcases you want to see: the packs they need are installed together."),
                                        EditorStyles.miniButton, GUILayout.Width(64))) ShowcasePicker.Open();
                if (s.State != PackState.Installed && !(choose && s.Archive != null))
                {
                    using (new EditorGUI.DisabledScope(s.Archive == null))
                        if (GUILayout.Button(new GUIContent(s.State == PackState.UpdateAvailable ? "Update" : "Install", s.Archive == null
                                ? $"This SimuLean ({PackRelease.Version}) lists no archive for the pack: packs are installed from a release."
                                : $"Downloads {s.Archive.file} from the SimuLean {PackRelease.Version} release, checks it and installs it."),
                                EditorStyles.miniButton, GUILayout.Width(54))
                            && PackInstaller.InstallWithProgress(s.Pack)) PackContentChanged();
                }
                if (s.State != PackState.NotInstalled && !s.Development
                    && GUILayout.Button(new GUIContent("Remove", "Moves the pack's folder to the system's bin."), EditorStyles.miniButton, GUILayout.Width(58))
                    && EditorUtility.DisplayDialog("SimuLean — " + s.Pack + " pack",
                           $"Remove the {s.Pack} pack? Its folder (Assets/SimuLean.Packs/{s.Pack}) goes to the system's bin; scenes that use its " +
                           "models show them as missing until it is installed again.", "Remove", "Cancel"))
                {
                    string error = PackInstaller.Remove(s.Pack);
                    if (error != null) told.Say($"The {s.Pack} pack was not removed: {error}.", MessageType.Error);
                    PackContentChanged();
                    GUIUtility.ExitGUI();   // the dialog has ended this event's layout
                }
                EditorGUILayout.EndHorizontal();
            }
            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(14);
            if (GUILayout.Button(new GUIContent("Install from file…", "Installs a pack from its archive downloaded by hand (a machine without a " +
                                                "connection): the file of this version's release, checked like a download."),
                                 EditorStyles.miniButton, GUILayout.Width(120)))
            {
                string file = EditorUtility.OpenFilePanel("A pack's archive of SimuLean " + PackRelease.Version, "", "unitypackage");
                string pack = PackOfArchive(file);
                if (!string.IsNullOrEmpty(file) && pack == null)
                    told.Say($"'{System.IO.Path.GetFileName(file)}' is not a pack's archive " +
                                                $"(SimuLean-<Pack>-{PackRelease.Version}.unitypackage).", MessageType.Warning);
                else if (pack != null && PackInstaller.InstallWithProgress(pack, file)) PackContentChanged();
                GUIUtility.ExitGUI();
            }
            EditorGUILayout.LabelField($"{RunnerRelease.Repository}/releases", EditorStyles.miniLabel);
            EditorGUILayout.EndHorizontal();
        }

        /// <summary>The pack an archive's file name says (<c>SimuLean-&lt;Pack&gt;-&lt;version&gt;.unitypackage</c>); null when it is not one.</summary>
        internal static string PackOfArchive(string file)
        {
            if (string.IsNullOrEmpty(file)) return null;
            var m = System.Text.RegularExpressions.Regex.Match(System.IO.Path.GetFileName(file), @"^SimuLean-([A-Za-z0-9]+)-\d+\.\d+\.\d+\.unitypackage$");
            return m.Success ? m.Groups[1].Value : null;
        }

        // under a pack's header when its content is not in the project
        private void NotInstalledNote(string pack)
        {
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("Its presets need the pack's models: install it to place them (its element types place without).",
                                       EditorStyles.wordWrappedMiniLabel);
            var status = PackStatuses().FirstOrDefault(s => s.Pack == pack);
            using (new EditorGUI.DisabledScope(status?.Archive == null))
                if (GUILayout.Button(new GUIContent("Install", status?.Archive == null
                        ? $"This SimuLean ({PackRelease.Version}) lists no archive for the pack: packs are installed from a release."
                        : $"Downloads {status.Archive.file} ({PackInstaller.Megabytes(status.Archive.size)}) from the release, checks it and installs it."),
                        EditorStyles.miniButton, GUILayout.Width(54))
                    && PackInstaller.InstallWithProgress(pack)) PackContentChanged();
            EditorGUILayout.EndHorizontal();
        }

        private void SetVisualsShown(bool shown)
        {
            var settings = packSettings = SimuLeanProjectSettings.Load();   // as it is now: another tab may have changed it since
            settings.showVisuals = shown;
            settings.Save();
        }

        private SimuLeanProjectSettings PackSettings() => packSettings ?? (packSettings = SimuLeanProjectSettings.Load());

        /// <summary>Shows or hides a pack in the Library (the project's settings file).</summary>
        private void SetPackShown(string pack, bool shown)
        {
            var settings = packSettings = SimuLeanProjectSettings.Load();
            if (shown && !settings.shownPacks.Contains(pack)) settings.shownPacks.Add(pack);
            if (!shown) settings.shownPacks.Remove(pack);
            settings.Save();
        }

        /// <summary>The packs whose entries the Library shows: core, the module packs, the project's choice, and the packs of the components
        /// in the open scenes (looked up every 2 s).</summary>
        private HashSet<string> ShownPacks()
        {
            if (EditorApplication.timeSinceStartup - scenePacksAt > 2)
            {
                scenePacksAt = EditorApplication.timeSinceStartup;
                scenePacks = ScenePacks(entries);
            }
            var shown = new HashSet<string>(PackSettings().shownPacks) { SimuLeanPacks.Core };
            shown.UnionWith(SimuLeanPacks.Modules);
            shown.UnionWith(scenePacks);
            return shown;
        }

        /// <summary>The packs of the Library types present in the open scenes.</summary>
        internal static HashSet<string> ScenePacks(List<Entry> entries)
        {
            var byType = new Dictionary<Type, string>();
            foreach (var e in entries) if (e.Type != null && e.Pack != SimuLeanPacks.Core) byType[e.Type] = e.Pack;
            var used = new HashSet<string>();
            if (byType.Count == 0) return used;
            foreach (var c in UnityCompat.FindAll<MonoBehaviour>(true))
                if (c != null && c.gameObject.scene.IsValid() && byType.TryGetValue(c.GetType(), out string p)) used.Add(p);
            return used;
        }

        private void DrawTile(Rect r, Entry e)
        {
            if (tileName == null)
            {
                tileName = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.UpperCenter, wordWrap = true, clipping = TextClipping.Clip };
                tileGlyph = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, fontSize = 22 };
            }
            Color col = GroupColor(e.Group);
            bool notInstalled = e.NotInstalled;
            bool hover = r.Contains(Event.current.mousePosition);
            bool variant = IsVariantShown(e);
            EditorGUI.DrawRect(r, EditorGUIUtility.isProSkin ? new Color(0.22f, 0.22f, 0.24f) : new Color(0.86f, 0.86f, 0.88f));
            if (variant) EditorGUI.DrawRect(r, EditorGUIUtility.isProSkin ? new Color(1, 1, 1, 0.04f) : new Color(0, 0, 0, 0.05f));
            if (hover) EditorGUI.DrawRect(r, new Color(1, 1, 1, 0.06f));
            EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 3), col);
            if (variant) EditorGUI.DrawRect(new Rect(r.x, r.y + 3, 3, r.height - 3), new Color(col.r, col.g, col.b, 0.6f));   // a variant
            // an element with variants: ▾ n opens them in place (▴ folds them)
            if (variantsOf.TryGetValue(e, out var vs))
            {
                bool open = unfolded.Contains(e.Name);
                var fold = new Rect(r.xMax - 26, r.y + 5, 24, 16);
                if (GUI.Button(fold, new GUIContent((open ? "▴" : "▾") + vs.Count, open ? "Fold the variants" :
                                   "Variants: " + string.Join(", ", vs.Select(v => v.Name))), EditorStyles.miniButton))
                {
                    if (open) unfolded.Remove(e.Name); else unfolded.Add(e.Name);
                    GUIUtility.ExitGUI();
                }
            }

            var thumbRect = new Rect(r.x + (r.width - Thumb) / 2, r.y + 8, Thumb, Thumb);
            var tex = Preview(e);
            if (tex != null) GUI.DrawTexture(thumbRect, tex, ScaleMode.ScaleToFit);
            else
            {
                EditorGUI.DrawRect(thumbRect, new Color(col.r, col.g, col.b, 0.18f));
                GUI.Label(thumbRect, Initials(e.Name), tileGlyph);
            }
            GUI.Label(new Rect(r.x + 2, r.y + 8 + Thumb + 2, r.width - 4, r.height - Thumb - 10), new GUIContent(e.Name, e.Description), tileName);
            // a preset of a pack that is not installed: greyed, and a click offers the install instead of placing it bare
            if (notInstalled) EditorGUI.DrawRect(r, EditorGUIUtility.isProSkin ? new Color(0.16f, 0.16f, 0.17f, 0.62f) : new Color(0.80f, 0.80f, 0.82f, 0.62f));
            GUI.Label(r, new GUIContent("", notInstalled ? $"{e.Name}\nThe {e.Pack} pack is not installed: click to install it.\n{e.Description}"
                                                         : $"{e.Name}\n{e.Description}"));   // tooltip over the whole tile

            GuidedTour.Frame(r, e.Pack == SimuLeanPacks.Core ? e.Name : e.Pack + "/" + e.Name);

            // click = place at the view's centre; drag = place where dropped
            var ev = Event.current;
            if (notInstalled)
            {
                if (ev.type == EventType.MouseDown && ev.button == 0 && r.Contains(ev.mousePosition))
                {
                    ev.Use();
                    if (PackInstaller.OfferInstall(e.Pack)) PackContentChanged();
                    GUIUtility.ExitGUI();
                }
                return;
            }
            if (ev.type == EventType.MouseDown && ev.button == 0 && r.Contains(ev.mousePosition)) { pressed = e; pressPos = ev.mousePosition; ev.Use(); }
            else if (ev.type == EventType.MouseDrag && pressed == e && Vector2.Distance(ev.mousePosition, pressPos) > 6)
            {
                DragAndDrop.PrepareStartDrag();
                DragAndDrop.objectReferences = new Object[0];
                DragAndDrop.SetGenericData("SimuLeanEntry", e);
                DragAndDrop.StartDrag("Place " + e.Name);
                pressed = null;
                ev.Use();
            }
            else if (ev.type == EventType.MouseUp && pressed == e)
            {
                pressed = null;
                if (r.Contains(ev.mousePosition)) Place(e, OnGrid(ScenePivot()));
                ev.Use();
            }
        }

        private static string Initials(string name)
        {
            var words = name.Split(' ', '-', '(').Where(w => w.Length > 0).ToArray();
            return words.Length >= 2 ? $"{char.ToUpper(words[0][0])}{char.ToUpper(words[1][0])}" : name.Substring(0, Mathf.Min(2, name.Length));
        }

        // the element's prefab, else a preset's icon asset ([SimuLeanPresetIcon]: a library model id, a model / prefab
        // preview or a texture)
        private Texture2D Preview(Entry e)
        {
            string path = e.HasPrefab ? e.PrefabPath : e.IconPath;
            if (string.IsNullOrEmpty(path)) return null;
            if (previews.TryGetValue(path, out var cached) && cached != null) return cached;
            var asset = AssetDatabase.LoadMainAssetAtPath(LibraryModels.Path(path) ?? path);
            if (asset == null) return null;
            if (asset is Texture2D texture) { previews[path] = texture; return texture; }
            var p = AssetPreview.GetAssetPreview(asset);
            if (p != null) { previews[path] = p; return p; }
            if (AssetPreview.IsLoadingAssetPreview(UnityCompat.Entity(asset))) needsRepaint = true;
            return null;
        }

        // ── placing ──────────────────────────────────────────────────────────

        private void OnSceneGUI(SceneView view)
        {
            var ev = Event.current;
            if (ev.type != EventType.DragUpdated && ev.type != EventType.DragPerform) return;
            if (!(DragAndDrop.GetGenericData("SimuLeanEntry") is Entry e)) return;
            DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
            if (ev.type == EventType.DragPerform)
            {
                DragAndDrop.AcceptDrag();
                DragAndDrop.SetGenericData("SimuLeanEntry", null);
                Place(e, OnGrid(GroundPoint(HandleUtility.GUIPointToWorldRay(ev.mousePosition))));
            }
            ev.Use();
        }

        private static Vector3 GroundPoint(Ray ray)
        {
            if (Physics.Raycast(ray, out RaycastHit hit)) return hit.point;
            float d = ray.direction.y != 0f ? -ray.origin.y / ray.direction.y : 0f;
            return d > 0f ? ray.origin + ray.direction * d : ray.origin + ray.direction * 10f;
        }

        // A dropped element lands on the floor grid (the Place tool's step) while snapping is on.
        private static Vector3 OnGrid(Vector3 p)
        {
            if (!SimuLeanPlaceTool.Snap) return p;
            float step = SimuLeanPlaceTool.MoveStep;
            return new Vector3(Mathf.Round(p.x / step) * step, p.y, Mathf.Round(p.z / step) * step);
        }

        private static Vector3 ScenePivot()
        {
            var sv = SceneView.lastActiveSceneView;
            Vector3 p = sv == null ? Vector3.zero : new Vector3(sv.pivot.x, 0f, sv.pivot.z);
            // a view looking away from the floor would put the element in the void: keep it on the floor (its nearest
            // point), and bring the view to it so the new element is seen
            var floor = UnityCompat.FindAny<SimuLeanFloor>();
            if (floor != null && floor.GetComponentInChildren<Renderer>() is Renderer r)
            {
                Bounds b = r.bounds;
                if (p.x < b.min.x || p.x > b.max.x || p.z < b.min.z || p.z > b.max.z)
                {
                    p = new Vector3(Mathf.Clamp(p.x, b.min.x + 1f, b.max.x - 1f), 0f, Mathf.Clamp(p.z, b.min.z + 1f, b.max.z - 1f));
                    if (sv != null) sv.LookAt(p, sv.rotation, Mathf.Max(5f, Mathf.Min(sv.size, 30f)));
                }
            }
            return p;
        }

        /// <summary>Creates the entry at <paramref name="position"/> (it lands in its hierarchy group by itself, or under
        /// <paramref name="parent"/>) and returns it (null = nothing created).</summary>
        internal static GameObject Place(Entry e, Vector3 position, Transform parent = null)
        {
            GameObject go = null;
            if (e.MenuPath != null)
            {
                Selection.activeObject = null;                    // presets parent to the selection otherwise
                // the menu method is called directly: through ExecuteMenuItem a GameObject ▸ … item opens the
                // Hierarchy's rename of the new object, and that rename, committed later, renamed whatever row was
                // under it (e.g. the scene's light got the preset's name)
                var p = e.MenuMethod?.GetParameters();
                if (e.MenuMethod != null && e.MenuMethod.IsStatic && p.Length <= 1)
                    e.MenuMethod.Invoke(null, p.Length == 1 ? new object[] { new MenuCommand(null) } : null);
                else
                    EditorApplication.ExecuteMenuItem(e.MenuPath);
                go = Selection.activeGameObject;
            }
            else if (e.HasPrefab)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(e.PrefabPath);
                if (prefab != null) go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
                if (go != null) Undo.RegisterCreatedObjectUndo(go, "Place " + e.Name);
            }
            else if (e.Tool != null && e.Tool.OnMainCamera)
            {
                var cam = Camera.main != null ? Camera.main : UnityCompat.FindAny<Camera>();
                if (cam == null) return null;
                var added = Undo.AddComponent(cam.gameObject, e.Type);
                Select(added);
                return cam.gameObject;
            }
            if (go == null && e.Type != null)
            {
                go = new GameObject(e.Name);
                go.AddComponent(e.Type);
                if (!string.IsNullOrEmpty(e.Model))   // its library model, as a preset's
                    LibraryPresets.AddModel(go, (System.IO.Path.GetFileNameWithoutExtension(e.Model), e.Model));
                Undo.RegisterCreatedObjectUndo(go, "Place " + e.Name);   // complete: one undo step
            }
            if (go == null) return null;
            if (parent != null) Undo.SetTransformParent(go.transform, parent, "Place " + e.Name);
            if (go.transform.parent == null || parent != null)
            {
                // into its group first, then a name unique among its new siblings (not among another scene's roots)
                if (parent == null && ModelHierarchy.AutoOrganize) ModelHierarchy.Place(go);
                go.name = "";
                go.name = GameObjectUtility.GetUniqueNameForSibling(go.transform.parent, e.Name);
            }
            // a resource team placed from the library starts with one member (otherwise its requests never get served)
            if (go.GetComponent<UnityResourceTeam>() is UnityResourceTeam team && team.members.Count == 0)
            {
                Undo.RecordObject(team, "Place " + e.Name);
                team.AddMembers(1);
                // the plain Resource Team (not a preset, which sets its own look or none): the default member look of its
                // travel, never a box (LibraryPresets.DefaultKind)
                if (e.MenuPath == null && team.memberPrefab == null) LibraryPresets.ApplyLook(team, LibraryPresets.DefaultKind(team.travel));
            }
            Undo.RecordObject(go.transform, "Place " + e.Name);
            go.transform.position = position;
            Selection.activeGameObject = go;
            EditorGUIUtility.PingObject(go);
            return go;
        }
    }
}
