using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using SimuLean.Results.Live;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The SimuLean window (<i>SimuLean ▸ Open SimuLean</i>, Ctrl+Shift+L): the one entry point of the
    /// modelling interface. Tabs:
    /// <list type="bullet">
    /// <item><b>Models</b> — the project's models (<see cref="SimuLeanModels"/>: new, open, duplicate, rename, delete, the
    /// card) and the examples, which open as the user's own copy.</item>
    /// <item><b>Library</b> — what is placed to build a model (elements, resources, lists, transport, downtimes and the
    /// GameObject ▸ SimuLean presets), as colour-coded tiles: click to place at the view's centre, drag into the Scene
    /// view to place there.</item>
    /// <item><b>Model</b> — the layouts of the scene, and what the open scenes hold, by the hierarchy's groups (counts, problems, select / remove) and
    /// their connections.</item>
    /// <item><b>Data</b> — the project database: its tables, CSV / Excel import, an SQL console, the scene's
    /// data tables.</item>
    /// <item><b>Fit</b> — distribution fitting: data → ranked candidates → inserted into a distribution field.</item>
    /// <item><b>Experiments</b> — Experimenter, Optimizer and the analysis components (run / stop, status, result).</item>
    /// <item><b>Results</b> — charts of the last result set or an opened <c>.json</c> export.</item>
    /// <item><b>Settings</b> — scene set-up and hierarchy, the clock, the run-time views as on / off switches, maintenance.</item>
    /// </list>
    /// Built from the registry attributes (<see cref="SimuLeanElementAttribute"/>, <see cref="SimuLeanToolAttribute"/>)
    /// and the <c>GameObject/SimuLean/…</c> menu items, so whatever is registered appears with nothing to list here.
    /// </summary>
    public partial class SimuLeanWindow : EditorWindow
    {
        private static readonly string[] Tabs = { "My models", "Tutorials", "Examples", "Library", "Model", "Data", "Fit", "Experiments", "Results", "Settings" };
        private const string PrefTab = "SimuLean.Window.Page";   // its name: a tab more moves the numbers

        // the tabs by what one is doing; those that go together share a section and are chosen under it
        private static readonly (GUIContent name, string[] tabs)[] Sections =
        {
            (new GUIContent("Models", "Your models, the tutorials and the examples"), new[] { "My models", "Tutorials", "Examples" }),
            (new GUIContent("Build", "The library to build with, and what the open model has"), new[] { "Library", "Model" }),
            (new GUIContent("Data", "Tables and files, and distributions fitted to them"), new[] { "Data", "Fit" }),
            (new GUIContent("Experiments", "Experiments and optimisation"), new[] { "Experiments" }),
            (new GUIContent("Results", "What came out of the runs"), new[] { "Results" }),
            (new GUIContent("Settings", "The scene, the run-time views and the project"), new[] { "Settings" }),
        };
        private static readonly GUIContent[] SectionNames = Sections.Select(s => s.name).ToArray();
        private static string PageName(string tab) => tab == "Data" ? "Tables" : tab;

        /// <summary>The names of the tabs that have a section.</summary>
        internal static IEnumerable<string> TabsInSections => Sections.SelectMany(s => s.tabs);
        internal static IReadOnlyList<string> AllTabs => Tabs;
        internal static IEnumerable<string> SectionTexts => SectionNames.Select(s => s.text);

        /// <summary>The width there is for what a tab shows.</summary>
        private float BodyWidth => position.width - 2 * SimuLeanGUI.Margin;

        /// <summary>The index of the tab named <paramref name="name"/> (callers name tabs, never number them).</summary>
        internal static int TabIndex(string name) => System.Array.IndexOf(Tabs, name);
        private const string PrefabFolder = "Assets/SimuLean.Unity/Prefabs/Elements";

        private int tab;
        private string search = "";
        private Vector2 scroll;
        private bool needsRepaint;
        private readonly ToldStrip told = new ToldStrip();   // what the last button of the tab answered

        [MenuItem(SimuLeanMenu.Root + "Open SimuLean %#l", priority = SimuLeanMenu.Windows)]
        public static void Open()
        {
            var w = GetWindow<SimuLeanWindow>("SimuLean");
            w.minSize = new Vector2(320, 420);
            w.Show();
        }

        [MenuItem(SimuLeanMenu.Root + "Results", priority = SimuLeanMenu.Windows + 6)]
        private static void OpenResultsTab() => OpenResults(null);

        [MenuItem(SimuLeanMenu.Root + "User Guide", priority = SimuLeanMenu.Help)]
        private static void OpenGuide()
        {
            string guide = System.IO.Path.GetFullPath("docs/guide/README.md");
            if (System.IO.File.Exists(guide)) EditorUtility.OpenWithDefaultApp(guide);
            else Application.OpenURL(RunnerRelease.Repository);
        }

        /// <summary>Opens the window on a tab (its index: <see cref="TabIndex"/>).</summary>
        public static void Open(int tabIndex)
        {
            Open();
            var w = GetWindow<SimuLeanWindow>();
            w.Take(tabIndex);
        }

        // the tab shown, which its section comes back to
        internal void Take(int tabIndex)
        {
            if (tab != tabIndex) { told.Clear(); copyOpened = null; modelsScroll = Vector2.zero; }
            tab = Mathf.Clamp(tabIndex, 0, Tabs.Length - 1);
            LastTab = Tabs[tab];
            SessionState.SetString("SimuLean.Page." + SectionNow, Tabs[tab]);
        }

        /// <summary>The tab the window opens on: the last one shown. None yet, empty.</summary>
        internal static string LastTab { get => EditorPrefs.GetString(PrefTab, ""); set => EditorPrefs.SetString(PrefTab, value); }

        // the page of a section that has none to come back to
        private string FirstPage(int section)
        {
            if (Sections[section].tabs[0] != "My models") return Sections[section].tabs[0];
            if (modelList == null || exampleList == null) RefreshModels();
            return FirstModelsPage(modelList);
        }

        // less for the names of the fields where there is little for both
        private const float Narrow = 460;

        // ── lifecycle ────────────────────────────────────────────────────────

        private void OnEnable()
        {
            titleContent = new GUIContent("SimuLean", UnityEngine.Resources.Load<Texture2D>(BrandFolder + UiTokens.Icon.File));
            tab = TabIndex(LastTab);   // none yet: chosen when it is drawn, once the models can be read
            wantsMouseMove = true;   // the charts say the values under the pointer
            BuildRegistry();
            SceneView.duringSceneGui -= OnSceneGUI;
            SceneView.duringSceneGui += OnSceneGUI;
            EditorApplication.hierarchyChanged -= OnHierarchyChanged;
            EditorApplication.hierarchyChanged += OnHierarchyChanged;
            Selection.selectionChanged -= Repaint;
            Selection.selectionChanged += Repaint;
            EditorApplication.projectChanged -= OnProjectChanged;
            EditorApplication.projectChanged += OnProjectChanged;
            ResultsOutput.Produced -= OnResultsProduced;
            ResultsOutput.Produced += OnResultsProduced;
            ResultsOutput.Stored -= OnResultsStored;
            ResultsOutput.Stored += OnResultsStored;
            LayoutActions.Changed -= Repaint;
            LayoutActions.Changed += Repaint;
            LayoutComparison.Changed -= Repaint;
            LayoutComparison.Changed += Repaint;
            TellAgain();
        }

        private void OnResultsProduced(SimuLean.Results.ResultSet set) => needsRepaint = true;   // any thread: repainted in Update

        private void OnDisable()
        {
            ResultsOutput.Produced -= OnResultsProduced;
            ResultsOutput.Stored -= OnResultsStored;
            LayoutActions.Changed -= Repaint;
            LayoutComparison.Changed -= Repaint;
            SceneView.duringSceneGui -= OnSceneGUI;
            EditorApplication.hierarchyChanged -= OnHierarchyChanged;
            Selection.selectionChanged -= Repaint;
            EditorApplication.projectChanged -= OnProjectChanged;
        }

        // In Play a run creates and destroys item objects every frame, and each change of the hierarchy repainted the whole
        // window (4–20 ms a frame): there it is marked for a repaint at most every PlayRepaintSeconds.
        private void OnHierarchyChanged()
        {
            if (EditorApplication.isPlaying) needsRepaint = true;
            else Repaint();
        }

        /// <summary>The shortest real time (s) between two repaints the hierarchy changes of a run in Play ask for.</summary>
        public const double PlayRepaintSeconds = 1.0;
        private double lastRepaint;
        private bool following;           // a run was under way at the last look
        private int comparedRuns;   // of the running comparison of layouts, as last drawn

        private void Update()
        {
            bool was = following;
            following = FollowRuns();
            bool followed = (following || was) && EditorApplication.timeSinceStartup - lastRepaint >= 0.1;   // once more when it ends
            if (was && !following && !followed) following = true;
            bool due = !EditorApplication.isPlaying || EditorApplication.timeSinceStartup - lastRepaint >= PlayRepaintSeconds;
            if ((needsRepaint && due) || followed || (LayoutComparison.Running && LayoutComparison.Done != comparedRuns))
            {
                needsRepaint = false;
                comparedRuns = LayoutComparison.Done;
                lastRepaint = EditorApplication.timeSinceStartup;
                Repaint();
            }
        }

        private void OnGUI()
        {
            if (entries == null) BuildRegistry();
            if (Event.current.type == EventType.Layout) { foldsThere = foldsDrawn; foldsDrawn = new List<(string, bool)>(); }
            if (tab < 0) tab = TabIndex(FirstPage(0));
            DrawBrandHeader();
            DrawSections();
            using var rows = SimuLeanGUI.RoomyRows.Begin();
            using var body = new EditorGUILayout.VerticalScope(SimuLeanGUI.Body);
            EditorGUIUtility.labelWidth = BodyWidth < Narrow ? 120 : 0;
            DrawPages();
            DrawRunStrip();
            told.Draw();
            DrawCopyOpened();
            switch (Tabs[Mathf.Clamp(tab, 0, Tabs.Length - 1)])
            {
                case "My models": case "Tutorials": case "Examples": DrawModels(Tabs[tab]); break;
                case "Library": DrawLibrary(); break;
                case "Model": DrawModel(); break;
                case "Data": DrawData(); break;
                case "Fit": DrawFit(); break;
                case "Experiments": DrawExperiments(); break;
                case "Results": DrawResults(); break;
                default: DrawSettings(); break;
            }
        }

        private int SectionNow => Mathf.Max(0, Array.FindIndex(Sections, s => Array.IndexOf(s.tabs, Tabs[Mathf.Clamp(tab, 0, Tabs.Length - 1)]) >= 0));

        private void DrawSections()
        {
            int now = SectionNow, chosen = SimuLeanGUI.Tabs(now, SectionNames, true);
            // back to the page it was left in
            if (chosen != now) GoTo(SessionState.GetString("SimuLean.Page." + chosen, "") is string page && page.Length > 0 ? page : FirstPage(chosen));
        }

        private void DrawPages()
        {
            var pages = Sections[SectionNow].tabs;
            if (pages.Length < 2) return;
            int now = Array.IndexOf(pages, Tabs[tab]);
            int chosen = GUILayout.Toolbar(now, pages.Select(PageName).ToArray(), GUILayout.Height(24), GUILayout.MaxWidth(pages.Length * 110));
            var strip = GUILayoutUtility.GetLastRect();
            for (int i = 0; i < pages.Length; i++) GuidedTour.Frame(new Rect(strip.x + strip.width * i / pages.Length, strip.y, strip.width / pages.Length, strip.height), PageMark(pages[i]));
            if (chosen != now) GoTo(pages[chosen]);
            EditorGUILayout.Space(4);
        }

        private void GoTo(string name)
        {
            Take(TabIndex(name));
            scroll = Vector2.zero;
            GUIUtility.ExitGUI();   // what was laid out is another tab
        }

        // ── brand ────────────────────────────────────────────────────────────

        /// <summary>The Resources folder of the wordmarks and icon the HUD also uses (rendered from <c>docs/brand/</c>).</summary>
        internal const string BrandFolder = "SimuLean/Hud/Brand/";

        /// <summary>The wordmark's height in the header: the logo rules' smallest at which the u's bars still read.</summary>
        internal const float WordmarkHeight = 24f;

        private Texture2D wordmark;
        private bool wordmarkDark;

        /// <summary>The wordmark for the editor skin: the dark one on the dark skin, loaded once per skin.</summary>
        internal Texture2D Wordmark()
        {
            bool dark = EditorGUIUtility.isProSkin;
            if (wordmark == null || wordmarkDark != dark)
            {
                wordmark = UnityEngine.Resources.Load<Texture2D>(BrandFolder + (dark ? UiTokens.WordmarkDark : UiTokens.WordmarkLight).File);
                wordmarkDark = dark;
            }
            return wordmark;
        }

        private void DrawBrandHeader()
        {
            var mark = Wordmark();
            if (mark == null) return;
            float width = WordmarkHeight * mark.width / mark.height;
            var row = GUILayoutUtility.GetRect(width, WordmarkHeight + 8f, GUILayout.ExpandWidth(true));
            GUI.DrawTexture(new Rect(row.x + 6f, row.y + 4f, width, WordmarkHeight), mark, ScaleMode.ScaleToFit);
        }

        // ── registry ─────────────────────────────────────────────────────────

        /// <summary>One thing the Library can place: an element, a model tool or a GameObject ▸ SimuLean preset.</summary>
        internal sealed class Entry
        {
            public string Name, Description, Group, Subgroup;
            public Type Type;
            public string PrefabPath;     // elements with a prefab
            public string MenuPath;       // presets
            public System.Reflection.MethodInfo MenuMethod;   // the preset's menu method, called directly by Place
            public string IconPath;       // presets: [SimuLeanPresetIcon]; elements / tools without a prefab: their Icon
            public SimuLeanToolAttribute Tool;
            public int Order;
            /// <summary>The library pack (<see cref="SimuLeanPacks"/>): hidden packs are left out of the Library tab.</summary>
            public string Pack = SimuLeanPacks.Core;
            /// <summary>What it is for in a model (<see cref="SimuLeanRoles"/>): its Library section and, for a preset, its
            /// menu folder. Empty: a preset whose menu path declares no known role (the gate test fails on it).</summary>
            public string Role = "";
            /// <summary>A caption inside its section (a preset's menu folder after the role: <i>Examples</i>, <i>Rooms</i>).</summary>
            public string Subheading = "";
            /// <summary>Shown under Tools (lists, downtimes, logic, data, analysis) rather than Elements.</summary>
            public bool IsTool => SimuLeanRoles.IsTool(Role);
            /// <summary>Decoration only (a building, furniture, fences): listed under Visuals when they are switched on.</summary>
            public bool Visual => Role == SimuLeanRoles.Visuals;
            /// <summary>Left out of the Library (<see cref="SimuLeanElementAttribute.InLibrary"/> false), still a type of the
            /// pipeline commands.</summary>
            public bool Hidden;
            /// <summary>An element without a prefab: its library model when placed (SimuLeanElement.Model).</summary>
            public string Model;
            /// <summary>A preset that is a variant of this element ([SimuLeanVariantOf]): drawn folded under its tile.</summary>
            public Type VariantOf;
            /// <summary>The variant's family ([SimuLeanVariantOf] family): folded under the family's first preset.</summary>
            public string Family;
            /// <summary>The packs a preset needs besides its own ([SimuLeanRequires]): listed only while they are installed.</summary>
            public string[] Requires = Array.Empty<string>();
            /// <summary>True while every pack it needs is installed (an entry that needs none: always).</summary>
            public bool Available => Requires.All(LibraryModels.IsInstalled);
            /// <summary>A preset of a pack whose content is not in the project: it would place without its models, so the
            /// Library offers the pack's install instead and the commands refuse it. A pack's bare element types still
            /// place (they are code).</summary>
            public bool NotInstalled => MenuPath != null && !LibraryModels.IsInstalled(Pack);
            /// <summary>Its place in its Library section (the attribute's Order, a preset's menu priority).</summary>
            public int SectionOrder;
            /// <summary>The heading of the Library section it is drawn in, inside its pack (its role's).</summary>
            public string Section => SimuLeanRoles.Heading(Role);
            public bool HasPrefab => !string.IsNullOrEmpty(PrefabPath) && AssetDatabase.AssetPathToGUID(PrefabPath) != "";
        }

        /// <summary>The Library's groups in their order, with the colours the connection drawing uses.</summary>
        private static readonly string[] LibraryGroups = { "Flow", "Resources", "Lists", "Transport", "Downtimes", "Logic", "Data", "Analysis", "Presets" };   // the elements first

        private static Color GroupColor(string group)
        {
            switch (group)
            {
                case "Flow": return SceneConnections.ColorOf(ConnectionGroup.Flow);
                case "Resources": return SceneConnections.ColorOf(ConnectionGroup.Resources);
                case "Lists": return SceneConnections.ColorOf(ConnectionGroup.Lists);
                case "Transport": return SceneConnections.ColorOf(ConnectionGroup.Network);
                case "Downtimes": return SceneConnections.ColorOf(ConnectionGroup.Downtimes);
                case "Data": return new Color(0.35f, 0.75f, 0.70f);
                case "Logic": return new Color(0.80f, 0.55f, 0.95f);
                case "Analysis":
                case "Experiments": return new Color(0.95f, 0.85f, 0.3f);
                case "Runtime": return new Color(0.6f, 0.65f, 0.75f);
                default: return new Color(0.65f, 0.65f, 0.65f);
            }
        }

        private List<Entry> entries;            // the Library's
        private List<(Type type, SimuLeanToolAttribute info)> tools;

        private void BuildRegistry()
        {
            tools = CollectTools();
            entries = CollectEntries(tools);
        }

        /// <summary>The non-model tools (<see cref="SimuLeanToolAttribute"/>) in their category order.</summary>
        internal static List<(Type type, SimuLeanToolAttribute info)> CollectTools()
            => TypeCache.GetTypesWithAttribute<SimuLeanToolAttribute>().Where(t => !t.IsAbstract)
                .Select(t => (t, t.GetCustomAttribute<SimuLeanToolAttribute>()))
                .OrderBy(x => Rank(SimuLeanToolCategories.Order, x.Item2.Category)).ThenBy(x => x.Item2.Order).ThenBy(x => x.Item2.DisplayName)
                .ToList();

        /// <summary>The Library's entries (elements, tools of the model groups, presets), in the Library's order — also the
        /// catalog of the pipeline commands (<c>simulean_types</c>, <c>simulean_add_element</c>).</summary>
        internal static List<Entry> CollectEntries(List<(Type type, SimuLeanToolAttribute info)> tools = null)
        {
            tools = tools ?? CollectTools();
            var entries = new List<Entry>();
            foreach (var t in TypeCache.GetTypesWithAttribute<SimuLeanElementAttribute>().Where(t => !t.IsAbstract))
            {
                var a = t.GetCustomAttribute<SimuLeanElementAttribute>();
                entries.Add(new Entry
                {
                    Name = a.DisplayName, Description = a.Description, Group = "Flow", Subgroup = a.Module, Type = t,
                    PrefabPath = string.IsNullOrEmpty(a.Prefab) ? "" : $"{PrefabFolder}/{a.Prefab}", IconPath = a.Icon,
                    Order = Rank(SimuLeanModules.Order, a.Module) * 1000 + a.Order, Hidden = !a.InLibrary, Model = a.Model, SectionOrder = a.Order,
                    Pack = string.IsNullOrEmpty(a.Pack) ? SimuLeanPacks.OfModule(a.Module) : a.Pack,
                    Role = string.IsNullOrEmpty(a.Role) ? SimuLeanRoles.OfModule(a.Module) : a.Role,
                });
            }
            foreach (var (t, a) in tools)
            {
                string role = SimuLeanRoles.OfToolCategory(a.Category);
                if (role == null) continue;   // the clock, experiments and views: the window's other tabs
                // the group is the hierarchy's (where the object lands), or the role for a tool the hierarchy keeps with the views
                string g = ModelHierarchy.GroupOf(t);
                entries.Add(new Entry { Name = a.DisplayName, Description = a.Description, Group = Array.IndexOf(LibraryGroups, g) >= 0 ? g : role, Type = t, Tool = a,
                                        Order = a.Order, SectionOrder = a.Order, IconPath = a.Icon, Role = role,
                                        Pack = string.IsNullOrEmpty(a.Pack) ? SimuLeanPacks.Core : a.Pack });
            }
            // the GameObject ▸ SimuLean ▸ … menu items: presets (racks, conveyor, stackers, building kit); the path says the
            // pack, the role and the name
            foreach (var m in TypeCache.GetMethodsWithAttribute<MenuItem>())
                foreach (MenuItem mi in m.GetCustomAttributes(typeof(MenuItem), false))
                {
                    if (mi.validate || !mi.menuItem.StartsWith(SimuLeanRoles.MenuRoot)) continue;
                    string rest = mi.menuItem.Substring(SimuLeanRoles.MenuRoot.Length);
                    int slash = rest.LastIndexOf('/');
                    SimuLeanRoles.TryParseMenu(mi.menuItem, out string pack, out string presetRole, out string subheading, out string presetName);
                    var described = (SimuLeanPresetDescriptionAttribute)Attribute.GetCustomAttribute(m, typeof(SimuLeanPresetDescriptionAttribute));
                    entries.Add(new Entry
                    {
                        Name = presetName, Group = "Presets",
                        Subgroup = slash >= 0 ? rest.Substring(0, slash) : "", MenuPath = mi.menuItem, MenuMethod = m,
                        IconPath = ((SimuLeanPresetIconAttribute)Attribute.GetCustomAttribute(m, typeof(SimuLeanPresetIconAttribute)))?.AssetPath,
                        Description = !string.IsNullOrEmpty(described?.Text) ? described.Text
                                      : "Creates a ready " + presetName.ToLowerInvariant() + ".", Order = mi.priority,
                        Pack = pack, Role = presetRole, Subheading = subheading,
                        VariantOf = ((SimuLeanVariantOfAttribute)Attribute.GetCustomAttribute(m, typeof(SimuLeanVariantOfAttribute)))?.Element,
                        Family = ((SimuLeanVariantOfAttribute)Attribute.GetCustomAttribute(m, typeof(SimuLeanVariantOfAttribute)))?.Family,
                        SectionOrder = mi.priority,
                        Requires = m.GetCustomAttributes(typeof(SimuLeanRequiresAttribute), false).Cast<SimuLeanRequiresAttribute>()
                                    .Select(r => r.Pack).Distinct().ToArray(),
                    });
                }
            return entries.OrderBy(e => Array.IndexOf(LibraryGroups, e.Group))
                          .ThenBy(e => e.Group == "Flow" ? Rank(SimuLeanModules.Order, e.Subgroup) : 0)   // modules in their order
                          .ThenBy(e => e.Subgroup ?? "").ThenBy(e => e.Order).ThenBy(e => e.Name).ToList();
        }

        /// <summary>The caption of a section's examples: ready objects of one setting (a dairy's tank) rather than a
        /// general element, drawn after the section's tiles.</summary>
        internal const string ExamplesFolder = "Examples";

        /// <summary>A preset under an <see cref="ExamplesFolder"/> menu folder
        /// (<c>GameObject/SimuLean/Continuous/Storage/Examples/…</c>).</summary>
        internal static bool IsExample(Entry e) => e.MenuPath != null && e.Subheading == ExamplesFolder;

        private static int Rank(string[] order, string key)
        {
            int i = Array.IndexOf(order, key);
            return i < 0 ? order.Length : i;
        }

        private bool Matches(string name, string description)
            => string.IsNullOrEmpty(search)
               || name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0
               || (description ?? "").IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;

        // ── shared helpers ───────────────────────────────────────────────────

        private static void Select(Object o)
        {
            var c = o as Component;
            Selection.activeObject = c != null ? (Object)c.gameObject : o;
            EditorGUIUtility.PingObject(Selection.activeObject);
        }

        /// <summary>A group heading with its colour strip.</summary>
        private static void GroupHeader(string title, string group, string note = null)
        {
            EditorGUILayout.Space(12);
            var r = EditorGUILayout.GetControlRect(false, 22);
            EditorGUI.DrawRect(new Rect(r.x, r.y + 3, 4, r.height - 6), GroupColor(group));
            GUI.Label(new Rect(r.x + 10, r.y, r.width - 10, r.height), title, EditorStyles.boldLabel);
            if (note != null) GUI.Label(new Rect(r.x + 10, r.y, r.width - 14, r.height), note, new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight });
        }

        // ── sections that fold ───────────────────────────────────────────────

        private const string PrefFold = "SimuLean.Fold.";
        private static GUIStyle foldTitle, foldNote;
        private List<(string key, bool open)> foldsDrawn = new List<(string, bool)>();   // of the tab, while it is drawn
        private List<(string key, bool open)> foldsThere = new List<(string, bool)>();   // as last drawn

        internal static Color PackColor(string pack)
        {
            int c = SimuLeanPacks.ColorOf(pack);
            return new Color32((byte)(c >> 16), (byte)(c >> 8), (byte)c, 255);
        }

        /// <summary>A section's heading that folds it, remembered on this computer: whether what it has is drawn.</summary>
        /// <param name="open">How it is until it is clicked.</param>
        /// <param name="found">It holds what a search found: shown whatever its state.</param>
        /// <param name="level">1 = a section inside another.</param>
        private bool Fold(string key, string title, Color color, string note = null, bool open = true, bool found = false, int level = 0)
        {
            foldTitle ??= new GUIStyle(EditorStyles.foldout) { fontStyle = FontStyle.Bold };
            foldNote ??= new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight };
            bool kept = EditorPrefs.GetBool(PrefFold + key, open);
            if (!found) foldsDrawn.Add((key, kept));
            if (level == 0) EditorGUILayout.Space(6);
            var r = EditorGUILayout.GetControlRect(false, level == 0 ? 22 : 18);
            r.xMin += level * 14;
            if (r.Contains(Event.current.mousePosition)) EditorGUI.DrawRect(r, new Color(0.5f, 0.5f, 0.5f, 0.08f));
            EditorGUI.DrawRect(new Rect(r.x, r.y + 3, 4, r.height - 6), color);
            float noted = note != null ? Mathf.Min(foldNote.CalcSize(new GUIContent(note)).x, r.width * 0.5f) : 0;
            var name = new GUIContent(title);
            if (foldTitle.CalcSize(name).x > r.width - noted - 16) name.tooltip = title;
            if (note != null) GUI.Label(new Rect(r.xMax - noted - 4, r.y, noted, r.height), note, foldNote);
            bool now = EditorGUI.Foldout(new Rect(r.x + 8, r.y + (r.height - 18) / 2, r.width - noted - 16, 18), kept || found, name, true, foldTitle);
            if (found) return true;
            if (now != kept) EditorPrefs.SetBool(PrefFold + key, now);
            return now;
        }

        /// <summary>The button that folds every section of the tab, or opens them when none is open.</summary>
        private void DrawFoldAll()
        {
            bool any = foldsThere.Any(f => f.open);
            if (!GUILayout.Button(new GUIContent(any ? "Fold all" : "Open all", any ? "Folds every section of this tab." : "Opens every section of this tab."), EditorStyles.miniButton, GUILayout.Width(58))) return;
            foreach (var (key, _) in foldsThere) EditorPrefs.SetBool(PrefFold + key, !any);
            scroll = Vector2.zero;
            GUIUtility.ExitGUI();   // what was laid out is no longer what there is
        }

        private static IEnumerable<T> InScenes<T>() where T : Component
            => UnityCompat.FindAll<T>(true).Where(c => c != null && c.gameObject.scene.IsValid() && !EditorUtility.IsPersistent(c));
    }
}
