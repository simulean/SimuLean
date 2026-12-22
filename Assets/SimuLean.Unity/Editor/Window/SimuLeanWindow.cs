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
    /// The SimuLean window (<i>Tools ▸ SimuLean ▸ Open SimuLean</i>, Ctrl+Shift+L): the one entry point of the
    /// modelling interface. Tabs:
    /// <list type="bullet">
    /// <item><b>Models</b> — the project's models (<see cref="SimuLeanModels"/>: new, open, duplicate, rename, delete, the
    /// card) and the examples, which open as the user's own copy.</item>
    /// <item><b>Library</b> — what is placed to build a model (elements, resources, lists, transport, downtimes and the
    /// GameObject ▸ SimuLean presets), as colour-coded tiles: click to place at the view's centre, drag into the Scene
    /// view to place there.</item>
    /// <item><b>Model</b> — what the open scenes hold, by the hierarchy's groups (counts, problems, select / remove) and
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
        private static readonly string[] Tabs = { "Models", "Library", "Model", "Data", "Fit", "Experiments", "Results", "Settings" };
        private const string PrefTab = "SimuLean.Window.Tab";

        /// <summary>The index of the tab named <paramref name="name"/> (callers name tabs, never number them).</summary>
        internal static int TabIndex(string name) => System.Array.IndexOf(Tabs, name);
        private const string PrefabFolder = "Assets/SimuLean.Unity/Prefabs/Elements";

        private int tab;
        private string search = "";
        private Vector2 scroll;
        private bool needsRepaint;

        [MenuItem("Tools/SimuLean/Open SimuLean %#l", priority = 1)]
        public static void Open()
        {
            var w = GetWindow<SimuLeanWindow>("SimuLean");
            w.minSize = new Vector2(320, 420);
            w.Show();
        }

        /// <summary>Opens the window on a tab (its index: <see cref="TabIndex"/>).</summary>
        public static void Open(int tabIndex)
        {
            Open();
            var w = GetWindow<SimuLeanWindow>();
            w.tab = tabIndex;
            EditorPrefs.SetInt(PrefTab, tabIndex);
        }

        // ── lifecycle ────────────────────────────────────────────────────────

        private void OnEnable()
        {
            titleContent = new GUIContent("SimuLean", UnityEngine.Resources.Load<Texture2D>(BrandFolder + UiTokens.Icon.File));
            tab = EditorPrefs.GetInt(PrefTab, 0);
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
        }

        private void OnResultsProduced(SimuLean.Results.ResultSet set) => needsRepaint = true;   // any thread: repainted in Update

        private void OnDisable()
        {
            ResultsOutput.Produced -= OnResultsProduced;
            ResultsOutput.Stored -= OnResultsStored;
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

        private void Update()
        {
            bool due = !EditorApplication.isPlaying || EditorApplication.timeSinceStartup - lastRepaint >= PlayRepaintSeconds;
            if ((needsRepaint && due) || (tab == TabIndex("Experiments") && AnyExperimentRunning()))
            {
                needsRepaint = false;
                lastRepaint = EditorApplication.timeSinceStartup;
                Repaint();
            }
        }

        private void OnGUI()
        {
            if (entries == null) BuildRegistry();
            DrawBrandHeader();
            int t =GUILayout.Toolbar(tab, Tabs, GUILayout.Height(24));
            if (t != tab) { tab = t; EditorPrefs.SetInt(PrefTab, t); scroll = Vector2.zero; }
            EditorGUILayout.Space(2);
            switch (Tabs[Mathf.Clamp(tab, 0, Tabs.Length - 1)])
            {
                case "Models": DrawModels(); break;
                case "Library": DrawLibrary(); break;
                case "Model": DrawModel(); break;
                case "Data": DrawData(); break;
                case "Fit": DrawFit(); break;
                case "Experiments": DrawExperiments(); break;
                case "Results": DrawResults(); break;
                default: DrawSettings(); break;
            }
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
            EditorGUILayout.Space(6);
            var r = EditorGUILayout.GetControlRect(false, 20);
            EditorGUI.DrawRect(new Rect(r.x, r.y + 2, 4, r.height - 4), GroupColor(group));
            GUI.Label(new Rect(r.x + 10, r.y, r.width - 10, r.height), title, EditorStyles.boldLabel);
            if (note != null) GUI.Label(new Rect(r.x + 10, r.y, r.width - 14, r.height), note, new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleRight });
        }

        private static IEnumerable<T> InScenes<T>() where T : Component
            => UnityCompat.FindAll<T>(true).Where(c => c != null && c.gameObject.scene.IsValid() && !EditorUtility.IsPersistent(c));
    }
}
