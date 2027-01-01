using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Logic;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// <i>SimuLean ▸ Model Map</i>: the open model drawn from above — by its flow or as placed in the scene —, with the same
    /// selection as the scene, and beside it the decisions of what is chosen, in sentences. Choosing a decision marks what it
    /// names; with nothing chosen, the decisions are counted by kind and read together. In Play each has its counters. One search covers names, types, decisions and labels: what answers stays lit, Enter goes to the next.
    /// Read-only: a change is made in the scene or the inspector (architecture §3.24).
    /// </summary>
    public class ModelMapWindow : EditorWindow
    {
        private const string PrefFlow = "SimuLean.Map.ByFlow", PrefLight = "SimuLean.Map.Light", PrefFolder = "SimuLean.Map.Folder";
        private const string AnyDecision = "Any decision", OnlyProblems = "With problems", AnyObject = "Any object";
        private static readonly string[] Kinds = { "element", "list", "team", "reaction", "downtime" };
        private static readonly string[] Places = { "Anywhere", "In names", "What sets it", "What reads it" };   // SearchIn

        private LogicReport report;
        private LogicSearch logic;
        private ModelMap map;
        [NonSerialized] private string error;
        private string text = "", site = AnyDecision, type = AnyObject;
        private SearchIn where;
        private readonly List<Action> filters = new List<Action>();   // each filter shows its choice
        private ModelMap.Node chosen;
        private Decision decision;
        private bool showDefaults, onlyNear, stale, showBusy;
        private readonly List<ModelMap.Node> walk = new List<ModelMap.Node>();   // the way followed so far; empty = not following
        private ToolbarToggle walking, busyToggle;
        private List<ModelMap.Node> found = new List<ModelMap.Node>();
        private int at = -1;

        /// <summary>The seconds between two reads of the counters in Play.</summary>
        internal const double LiveInterval = 0.5;
        private SimuLean.Headless.HeadlessModelFactory running;   // the model whose counters are shown
        private UnitySimClock clock;
        private double nextLive;
        private readonly List<(Decision decision, Label label, string whose)> counters = new List<(Decision, Label, string)>();   // those in the panel
        private Dictionary<(string kind, string name, int index), string> lastRun;   // kept when Play ends
        private string lastRunScene;

        private ModelMapView view;
        private ScrollView details;
        private Label count;
        private ToolbarButton refresh;
        private ToolbarToggle near;
        private ToolbarSearchField search;

        [MenuItem(SimuLeanMenu.Root + "Model Map", priority = SimuLeanMenu.Windows + 2)]
        public static void Open() => Open(HasOpenInstances<ModelMapWindow>());

        // a new one reads the model as it is made
        private static void Open(bool again) { var w = GetWindow<ModelMapWindow>("Model Map"); if (again) w.Refresh(); }

        internal ModelMap Map => map;
        internal ModelMap.Node Chosen => chosen;
        internal IReadOnlyList<ModelMap.Node> Found => found;

        /// <summary>How the boxes are placed (a user preference).</summary>
        internal static bool ByFlow
        {
            get => EditorPrefs.GetBool(PrefFlow, true);
            set => EditorPrefs.SetBool(PrefFlow, value);
        }

        /// <summary>Drawn on white (a user preference; at first, as the editor's skin).</summary>
        internal static bool LightColours
        {
            get => EditorPrefs.GetBool(PrefLight, !EditorGUIUtility.isProSkin);
            set => EditorPrefs.SetBool(PrefLight, value);
        }

        private static ModelMapTheme Colours => LightColours ? ModelMapTheme.Light : ModelMapTheme.Dark;

        private void OnEnable()
        {
            titleContent = new GUIContent("Model Map");
            minSize = new Vector2(640, 260);
            Selection.selectionChanged += OnSelection;
            EditorApplication.playModeStateChanged += OnPlay;
            ObjectChangeEvents.changesPublished += OnChanges;
            UnityEditor.SceneManagement.EditorSceneManager.activeSceneChangedInEditMode += OnScene;
        }

        private void OnDisable()
        {
            Selection.selectionChanged -= OnSelection;
            EditorApplication.playModeStateChanged -= OnPlay;
            ObjectChangeEvents.changesPublished -= OnChanges;
            UnityEditor.SceneManagement.EditorSceneManager.activeSceneChangedInEditMode -= OnScene;
        }

        private void OnScene(UnityEngine.SceneManagement.Scene from, UnityEngine.SceneManagement.Scene to)
            => EditorApplication.delayCall += () => { if (this != null) Refresh(); };   // once the scene is all there

        // Play and Edit have objects of their own: the ones drawn no longer exist
        private void OnPlay(PlayModeStateChange to)
        {
            if (to == PlayModeStateChange.ExitingPlayMode) KeepCounters();
            if (to == PlayModeStateChange.EnteredPlayMode || to == PlayModeStateChange.EnteredEditMode) Refresh();
        }

        private void OnChanges(ref ObjectChangeEventStream stream)
        {
            if (EditorApplication.isPlaying || stale || refresh == null) return;
            stale = true;
            refresh.text = "Refresh *";
        }

        // ── counters ─────────────────────────────────────────────────────────

        private void Update()
        {
            if (!EditorApplication.isPlaying || details == null || EditorApplication.timeSinceStartup < nextLive) return;
            nextLive = EditorApplication.timeSinceStartup + LiveInterval;
            if (clock == null) clock = UnityCompat.FindAny<UnitySimClock>();
            if (clock != null && clock.Model?.Config != null) ShowLive(clock.Model);
        }

        /// <summary>The counters of <paramref name="model"/>, running or run, beside its decisions (read-only).</summary>
        internal void ShowLive(SimuLean.Headless.HeadlessModelFactory model)
        {
            if (!ReferenceEquals(model, running)) { running = model; Refresh(model.Config); }
            if (report == null) return;
            ModelLogic.Live(report, model);
            foreach (var (d, label, whose) in counters) Tell(d, label, whose);
        }

        private static void Tell(Decision d, Label label, string whose)
        {
            label.text = d.LiveText == null ? "" : "▶ " + whose + d.LiveText;
            label.style.display = d.LiveText == null ? DisplayStyle.None : DisplayStyle.Flex;
        }

        private void KeepCounters()
        {
            lastRun = null;
            if (running != null && report != null)
            {
                ModelLogic.Live(report, running);
                lastRun = new Dictionary<(string, string, int), string>();
                foreach (var o in report.Owners)
                    for (int i = 0; i < o.Decisions.Count; i++)
                        if (o.Decisions[i].LiveText != null) lastRun[(o.Kind, o.Name, i)] = o.Decisions[i].LiveText;
                lastRunScene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;
            }
            running = null;
            clock = null;
        }

        private void ShowLastRun()
        {
            if (lastRun == null || EditorApplication.isPlaying || lastRunScene != UnityEngine.SceneManagement.SceneManager.GetActiveScene().path) return;
            foreach (var o in report.Owners)
                for (int i = 0; i < o.Decisions.Count; i++)
                    if (lastRun.TryGetValue((o.Kind, o.Name, i), out string text)) o.Decisions[i].LiveText = "last run: " + text;
        }

        /// <summary>Reads the open model again, or shows <paramref name="of"/>, the one that runs.</summary>
        internal void Refresh(SimuLean.Serialization.SimulationConfig of = null)
        {
            try
            {
                var model = of ?? (EditorApplication.isPlaying ? UnityCompat.FindAny<UnitySimClock>()?.Model?.Config : null) ?? SceneStudy.ModelOf(null);
                report = ModelLogic.Of(model);
                logic = new LogicSearch(report, model);
                ShowLastRun();
                error = null;
            }
            catch (Exception e) { report = null; logic = null; error = e.Message; }   // the drawing needs only the scene
            map = ModelMap.Read(report);
            chosen = null;
            decision = null;
            walk.Clear();
            walking?.SetValueWithoutNotify(false);
            stale = false;
            Arrange();
            if (view == null) return;
            refresh.text = "Refresh";
            view.Show(map);
            Busy();
            Search(text);
            OnSelection();
        }

        private void Arrange() { if (ByFlow) map.ArrangeByFlow(); else map.ArrangeAsScene(); }

        private void CreateGUI()
        {
            var bar = new Toolbar();
            refresh = new ToolbarButton(() => { lastRun = null; Refresh(); }) { text = "Refresh", tooltip = "Read the open scene again (the model may have changed)" };
            bar.Add(refresh);
            var way = new ToolbarMenu { text = ByFlow ? "By flow" : "As in the scene", tooltip = "How the boxes are placed" };
            void Way(bool flow) { ByFlow = flow; way.text = flow ? "By flow" : "As in the scene"; if (map == null) return; if (map.Nodes.Any(n => n.Object == null)) { Refresh(); return; } Arrange(); view.Arranged(); }
            way.menu.AppendAction("By flow", _ => Way(true), _ => ByFlow ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
            way.menu.AppendAction("As in the scene", _ => Way(false), _ => ByFlow ? DropdownMenuAction.Status.Normal : DropdownMenuAction.Status.Checked);
            bar.Add(way);
            near = new ToolbarToggle { text = "Only neighbours", tooltip = "Draw only the chosen object and what is connected to it" };
            near.RegisterValueChangedCallback(e => { onlyNear = e.newValue; Near(); });
            bar.Add(near);
            walking = new ToolbarToggle { text = "Follow an item", tooltip = "From where items come in, step by step: what is decided at each place and where they can go" };
            walking.RegisterValueChangedCallback(e => FollowItem(e.newValue));
            bar.Add(walking);
            var busy = busyToggle = new ToolbarToggle { text = "Busy", value = showBusy, tooltip = "The share of time each one works, in the last results of this model" };
            busy.RegisterValueChangedCallback(e => { showBusy = e.newValue; Busy(tell: true); });
            bar.Add(busy);
            var problems = new ToolbarToggle { text = "To check", tooltip = "Only what has something to check" };
            problems.RegisterValueChangedCallback(e => { site = e.newValue ? OnlyProblems : AnyDecision; Search(text); });
            filters.Add(() => problems.SetValueWithoutNotify(site == OnlyProblems));
            bar.Add(problems);
            bar.Add(new ToolbarButton(() => view.Frame(null)) { text = "Fit", tooltip = "See everything" });
            var light = new ToolbarToggle { text = "Light", value = LightColours, tooltip = "Draw it on white, whatever the editor's colours are" };
            light.RegisterValueChangedCallback(e => { LightColours = e.newValue; view.Theme = Colours; });
            bar.Add(light);
            var export = new ToolbarMenu { text = "Export", tooltip = "Save what is drawn now, in these colours" };
            export.menu.AppendAction("Page to explore (HTML)…", _ => Export("html"));
            export.menu.AppendAction("Diagram to edit (SVG)…", _ => Export("svg"));
            export.menu.AppendAction("Picture (PNG)…", _ => Export("png"));
            export.menu.AppendSeparator();
            export.menu.AppendAction("Logic as text (Markdown)…", _ => Export("md"));
            export.menu.AppendAction("Copy logic as text", _ => CopyLogic());
            bar.Add(export);
            rootVisualElement.Add(bar);

            var finder = new Toolbar();
            search = new ToolbarSearchField { tooltip = "A name, a type, a word of a decision, a label… Enter: the next match" };
            search.style.flexGrow = search.style.flexShrink = 1f;
            search.style.width = StyleKeyword.Auto;
            search.RegisterValueChangedCallback(e => Search(e.newValue));
            search.RegisterCallback<KeyDownEvent>(e => { if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter) { Next(); e.StopPropagation(); } }, TrickleDown.TrickleDown);
            finder.Add(search);
            finder.Add(Filter("Where the text is looked for: in names, or what sets or reads a label, a property, a list or a message",
                              () => Places[(int)where], v => where = (SearchIn)Array.IndexOf(Places, v), () => Places));
            finder.Add(Filter("Only objects of this kind or type", () => type, v => type = v, Types));
            finder.Add(Filter("Only what has a decision of this kind", () => site, v => { site = v; if (OneKind) Choose(null); }, Sites));
            count = new Label();
            count.style.unityTextAlign = TextAnchor.MiddleLeft;
            count.style.minWidth = 60f;
            finder.Add(count);
            rootVisualElement.Add(finder);

            var split = new TwoPaneSplitView(1, 300, TwoPaneSplitViewOrientation.Horizontal);
            view = new ModelMapView { Theme = Colours };
            view.Chosen += n => { Selection.activeGameObject = n?.Object; Choose(n); };
            split.Add(view);
            details = new ScrollView();
            details.style.minWidth = 180f;
            details.style.paddingLeft = details.style.paddingRight = 6f;
            split.Add(details);
            rootVisualElement.Add(split);
            Refresh();
        }

        // a menu of the search row, its choices read each time it opens
        private ToolbarMenu Filter(string tooltip, Func<string> now, Action<string> choose, Func<IEnumerable<string>> choices)
        {
            var menu = new ToolbarMenu { text = now(), tooltip = tooltip };
            filters.Add(() => menu.text = now());
            void Fill()
            {
                menu.menu.ClearItems();
                foreach (string c in choices())
                    if (c == null) menu.menu.AppendSeparator();
                    else menu.menu.AppendAction(c, _ => { choose(c); Search(text); }, _ => now() == c ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
            }
            menu.RegisterCallback<PointerDownEvent>(_ => Fill(), TrickleDown.TrickleDown);
            Fill();
            return menu;
        }

        private IEnumerable<string> Sites()
            => new[] { AnyDecision, OnlyProblems }.Concat(report == null ? Enumerable.Empty<string>()
                : report.Owners.SelectMany(o => o.Decisions).Where(d => !d.IsDefault).Select(d => d.Site).Distinct().OrderBy(x => x, StringComparer.Ordinal));

        // the kinds there are, a line, then the types of the elements
        private IEnumerable<string> Types()
        {
            yield return AnyObject;
            if (map == null) yield break;
            foreach (string k in Kinds) if (map.Nodes.Any(n => n.Kind == k)) yield return Plural(k);
            yield return null;
            foreach (string t in map.Nodes.Where(n => n.Kind == "element").Select(n => n.Type).Distinct().OrderBy(t => t, StringComparer.Ordinal)) yield return t;
        }

        private static string Plural(string kind) => char.ToUpperInvariant(kind[0]) + kind.Substring(1) + "s";

        /// <summary>The logic of what is drawn, as text.</summary>
        internal string LogicText()
        {
            var drawn = view == null ? null : view.Shown;
            bool all = drawn == null || drawn.Count == map.Nodes.Count;
            string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            return ModelLogicText.Of(report, logic, string.IsNullOrEmpty(scene) ? "Model" : scene.Replace('_', ' '),
                                     all ? null : new HashSet<LogicOwner>(drawn.Where(n => n.Owner != null).Select(n => n.Owner)));
        }

        private void CopyLogic()
        {
            if (report == null || map.Nodes.Count == 0) { Notice.Show(this, "There is no logic to copy"); return; }
            EditorGUIUtility.systemCopyBuffer = LogicText();
            Notice.Show(this, "The logic is copied: paste it where you want");
        }

        private void Export(string extension)
        {
            if (extension == "md" && report == null) { Notice.Show(this, "The logic could not be read"); return; }
            if (map == null || map.Nodes.Count == 0) { Notice.Show(this, "There is no model to export"); return; }
            string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name, title = string.IsNullOrEmpty(scene) ? "Model" : scene.Replace('_', ' ');
            string path = EditorUtility.SaveFilePanel("Export the map", EditorPrefs.GetString(PrefFolder, ""), title + (extension == "md" ? " logic." : " map.") + extension, extension);
            if (string.IsNullOrEmpty(path)) return;
            EditorPrefs.SetString(PrefFolder, System.IO.Path.GetDirectoryName(path));
            EditorUtility.DisplayProgressBar("Export the map", "Drawing…", 0.4f);
            try
            {
                if (extension == "md") System.IO.File.WriteAllText(path, LogicText());
                else ModelMapExport.Save(map, view.Shown, Colours, title, path, logic);
            }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException)
            {
                Notice.Show(this, "The file could not be written: " + e.Message);
                return;
            }
            finally { EditorUtility.ClearProgressBar(); }
            EditorUtility.RevealInFinder(path);
        }

        // ── how busy ─────────────────────────────────────────────────────────

        /// <summary>The share of time each one works, as the boxes' bars.</summary>
        internal void ShowBusy() => busyToggle.value = true;

        private void Busy(bool tell = false)
        {
            if (view == null || map == null) return;
            var shares = new Dictionary<ModelMap.Node, double>();
            if (showBusy)
            {
                var of = SimuLeanWindow.LastBusy(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name);
                foreach (var n in map.Nodes) if (of.TryGetValue((n.Kind, n.Name), out double share)) shares[n] = share;
                if (tell && shares.Count == 0) Notice.Show(this, "Run this model first: there are no results of it in this session");
            }
            view.Busy(shares);
        }

        // ── following an item ────────────────────────────────────────────────

        /// <summary>Follows an item from the chosen place of the flow, or from the first where items come in.</summary>
        internal void FollowItem(bool on)
        {
            walking?.SetValueWithoutNotify(on);
            var from = !on || map == null ? null : chosen != null && chosen.InFlow ? chosen : map.Entrances().FirstOrDefault();
            walk.Clear();
            if (on && from == null)
            {
                walking?.SetValueWithoutNotify(false);
                Notice.Show(this, "Nothing sends items on in this model");
            }
            if (from != null) StepTo(from); else { Mark(); Details(); }
        }

        internal void StepTo(ModelMap.Node n)
        {
            walk.Add(n);
            Selection.activeGameObject = n.Object;
            Choose(n);
        }

        /// <summary>On to the first of the places it can go to.</summary>
        internal void StepOn() { if (map.After(chosen).FirstOrDefault() is ModelMap.Node n) StepTo(n); }

        private void StepBack()
        {
            walk.RemoveAt(walk.Count - 1);
            var n = walk[walk.Count - 1];
            Selection.activeGameObject = n.Object;
            Choose(n);
        }

        // where it is and where it can go; the way is the user's choice, since the map explains the model and runs nothing
        private void Walk()
        {
            var next = map.After(chosen);
            Say($"Following an item: step {walk.Count}", bold: true);
            Say(next.Count == 0 ? "It leaves the flow here." : next.Count == 1 ? "It goes on to:" : "It can go on to one of these; the routing below says how it is decided:", dim: true);
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.flexWrap = Wrap.Wrap;
            foreach (var n in next) row.Add(new Button(() => StepTo(n)) { text = n.Name + " →", tooltip = "Go on to it" });
            details.Add(row);
            var ends = new VisualElement();
            ends.style.flexDirection = FlexDirection.Row;
            ends.style.marginBottom = 8f;
            var back = new Button(StepBack) { text = "Back" };
            back.SetEnabled(walk.Count > 1);
            ends.Add(back);
            ends.Add(new Button(() => FollowItem(false)) { text = "Finish" });
            details.Add(ends);
        }

        // ── search ───────────────────────────────────────────────────────────

        internal void Search(string wanted)
        {
            text = wanted ?? "";
            search?.SetValueWithoutNotify(text);
            foreach (var show in filters) show();
            at = -1;
            found = map == null || !Searching ? new List<ModelMap.Node>() : Matches();
            if (count != null) count.text = !Searching ? "" : found.Count == 1 ? "1 found" : found.Count + " found";
            Mark();
            if (decision == null) Details();
        }

        private bool Searching => !string.IsNullOrWhiteSpace(text) || site != AnyDecision || type != AnyObject || where != SearchIn.Anywhere;

        private List<ModelMap.Node> Matches()
        {
            var owners = logic?.Find(text, where, site == AnyDecision || site == OnlyProblems ? null : site);
            bool Named(ModelMap.Node n) => (site == AnyDecision || site == OnlyProblems) && where <= SearchIn.Names
                                           && (n.Name + "\n" + n.Type).IndexOf(text.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;
            return map.Nodes.Where(n => (type == AnyObject || n.Type == type && n.Kind == "element" || Plural(n.Kind) == type)
                                        && (site != OnlyProblems || n.Checks > 0)
                                        && (n.Owner != null && owners != null && owners.Contains(n.Owner) || Named(n))).ToList();
        }

        /// <summary>The filters of the search, as their menus set them.</summary>
        internal void FilterBy(SearchIn place, string objects = AnyObject) { where = place; type = objects; Search(text); }

        internal void Next()
        {
            if (found.Count == 0) return;
            at = (at + 1) % found.Count;
            Selection.activeGameObject = found[at].Object;
            Choose(found[at]);
            if (count != null) count.text = $"{at + 1} of {found.Count}";
        }

        // ── what is chosen ───────────────────────────────────────────────────

        internal void OnSelection()
        {
            if (map == null || Selection.activeGameObject == null) return;
            // a part of an element chosen in the Scene view is the element
            for (var t = Selection.activeGameObject.transform; t != null; t = t.parent)
            {
                if (chosen != null && chosen.Object == t.gameObject) return;   // one of several on that object
                var n = map.Nodes.FirstOrDefault(x => x.Object == t.gameObject);
                if (n == null) continue;
                if (n != chosen) Choose(n);
                return;
            }
        }

        internal void Choose(ModelMap.Node n)
        {
            // another one chosen by hand: the way followed ends there
            if (walk.Count > 0 && walk[walk.Count - 1] != n) { walk.Clear(); walking?.SetValueWithoutNotify(false); }
            chosen = n;
            decision = null;
            Near();
            Details();
            if (n != null) view?.Reveal(n);
        }

        /// <summary>Only the chosen object and what is connected to it, as the toolbar's button.</summary>
        internal void OnlyNeighbours() => near.value = true;

        private void Near()
        {
            if (view == null || map == null) return;
            Mark();
            view.Only(onlyNear && chosen != null ? map.Neighbours(chosen) : null);
            if (onlyNear && chosen != null) view.Frame(map.Neighbours(chosen));
        }

        private void Mark()
        {
            if (view == null || map == null) return;
            var named = decision == null ? walk.Where(n => n != chosen) : map.Nodes.Where(n => decision.Links.Contains(n.Name));
            view.Mark(chosen, named, !Searching || onlyNear && chosen != null ? null : new HashSet<ModelMap.Node>(found));
        }

        private void Details()
        {
            if (details == null) return;
            details.Clear();
            counters.Clear();
            if (error != null) details.Add(Note("The logic could not be read: " + error, HelpBoxMessageType.Warning));
            if (map == null || map.Nodes.Count == 0) { Say("The open scene has no model yet. Start one in the SimuLean window (Models ▸ My models)."); return; }
            if (!string.IsNullOrWhiteSpace(text)) Uses();
            if (chosen == null) { Summary(); return; }

            if (walk.Count > 0) Walk();
            else if (OneKind) details.Add(Small("← All of " + site, () => Choose(null)));
            Say(chosen.Name, bold: true);
            Say(chosen.Type, dim: true);
            var edit = new Button(() => { Selection.activeGameObject = chosen.Object; EditorApplication.ExecuteMenuItem("Window/General/Inspector"); }) { text = "Edit in Inspector" };
            edit.style.alignSelf = Align.FlexStart;
            details.Add(edit);
            if (chosen.Owner == null) { Say(report == null ? "" : "It has no decisions."); return; }
            foreach (string note in chosen.Owner.Notes) details.Add(Note(note, HelpBoxMessageType.Warning));
            var own = chosen.Owner.Decisions.Where(d => showDefaults || !d.IsDefault).ToList();
            if (own.Count == 0) Say("Every decision of it is the default.");
            foreach (var d in own) details.Add(Row(d));
            if (chosen.Owner.WokenBy.Count > 0) Say("Its refused items are offered again by: " + string.Join(", ", chosen.Owner.WokenBy), dim: true);
            var acting = logic?.ActingOn(chosen.Owner);
            if (acting != null && acting.Count > 0)
            {
                Say("What acts on it or names it", bold: true);
                PlacesOf(acting);
            }
            int defaults = chosen.Owner.Decisions.Count(d => d.IsDefault);
            if (defaults > 0)
            {
                var more = new Toggle($"Show its {defaults} default decision{(defaults == 1 ? "" : "s")}") { value = showDefaults };
                more.RegisterValueChangedCallback(e => { showDefaults = e.newValue; Details(); });
                details.Add(more);
            }
        }

        private void Summary()
        {
            int Of(string kind) => map.Nodes.Count(n => n.Kind == kind);
            Say(string.Join(", ", Kinds.Where(k => Of(k) > 0).Select(k => $"{Of(k)} {k}{(Of(k) == 1 ? "" : "s")}")));
            if (report == null) return;
            Say("Choose a box to read its decisions. A number on a box is how many it has of its own.", dim: true);
            if (OneKind) { DecisionsOfOneKind(); return; }
            var kinds = report.Owners.SelectMany(o => o.Decisions).Where(d => !d.IsDefault).GroupBy(d => d.Site).OrderByDescending(g => g.Count()).ToList();
            if (kinds.Count > 0)
            {
                Say("Read all of one kind:", dim: true);
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.flexWrap = Wrap.Wrap;
                foreach (var k in kinds) row.Add(new Button(() => OfOneKind(k.Key)) { text = $"{k.Key} {k.Count()}", tooltip = "Its decisions one after another, and where they are on the map" });
                details.Add(row);
            }
            var notes = report.Notes;
            VisualElement check = details;
            if (notes.Count > 3) details.Add(check = new Foldout { text = $"To check ({notes.Count})", value = false });
            foreach (string note in notes) check.Add(Note(note, HelpBoxMessageType.Warning));
            // every label of the model, to start from when its name is not remembered
            var labels = logic.Labels();
            if (labels.Count == 0 || !string.IsNullOrWhiteSpace(text)) return;
            var index = new Foldout { text = $"Item labels ({labels.Count})", value = labels.Count <= 30 };
            foreach (var u in labels)
            {
                var row = new VisualElement();
                row.style.flexDirection = FlexDirection.Row;
                row.style.flexWrap = Wrap.Wrap;
                row.Add(new Button(() => Search(u.Name)) { text = u.Name.Substring("item.".Length), tooltip = "Who sets it and who reads it" });
                Say(u.Writers.Count == 0 ? "nothing seen sets it" : u.Readers.Count == 0 ? $"set in {u.Writers.Count}, no decision reads it"
                    : $"set in {u.Writers.Count}, read in {u.Readers.Count}", dim: true, to: row);
                index.Add(row);
            }
            details.Add(index);
        }

        private bool OneKind => site != AnyDecision && site != OnlyProblems;

        /// <summary>The decisions of the kind <paramref name="kind"/>, one after another.</summary>
        internal void OfOneKind(string kind)
        {
            site = kind;
            Choose(null);
            Search(text);
        }

        private static Button Small(string text, Action click)
        {
            var b = new Button(click) { text = text };
            b.style.alignSelf = Align.FlexStart;
            return b;
        }

        // a long list is not read: past these, it is narrowed by type or by a word
        private const int MostListed = 60, MostNames = 12;

        /// <summary>What is decided and by whom: the objects of the search that decide the same are together, the most shared first.</summary>
        internal List<(string says, List<ModelMap.Node> nodes)> SameDecisions()
            => found.Where(n => n.Owner != null).GroupBy(n => string.Join("\n", OfThisKind(n).Select(d => d.Sentence))).Where(g => g.Key.Length > 0)
                    .Select(g => (g.Key, g.ToList())).OrderByDescending(g => g.Item2.Count).ToList();

        private IEnumerable<Decision> OfThisKind(ModelMap.Node n) => n.Owner.Decisions.Where(d => d.Site == site && !d.IsDefault);

        private void DecisionsOfOneKind()
        {
            var groups = SameDecisions();
            details.Add(Small("← All kinds", () => { site = AnyDecision; Search(text); }));
            Say(found.Count == 1 ? $"{site}: 1 object" : $"{site}: {found.Count} objects, {groups.Count} different", bold: true);
            foreach (var (says, nodes) in groups.Take(MostListed))
            {
                var one = new VisualElement();
                one.style.marginTop = 10f;
                one.style.paddingLeft = 6f;
                one.style.borderLeftWidth = 3f;
                one.style.borderLeftColor = ModelMapTheme.Site(site, null);
                Say(says, to: one);
                var names = new VisualElement();
                names.style.flexDirection = FlexDirection.Row;
                names.style.flexWrap = Wrap.Wrap;
                void Names(int from, int to)
                {
                    foreach (var n in nodes.Skip(from).Take(to - from))
                        names.Add(new Button(() => { Selection.activeGameObject = n.Object; Choose(n); }) { text = n.Name, tooltip = "Go to it" });
                }
                Names(0, MostNames);
                if (nodes.Count > MostNames)
                {
                    Button more = null;
                    more = new Button(() => { more.RemoveFromHierarchy(); Names(MostNames, nodes.Count); }) { text = $"+ {nodes.Count - MostNames} more" };
                    names.Add(more);
                }
                one.Add(names);
                foreach (var n in nodes.Take(MostNames))
                    foreach (var d in OfThisKind(n)) one.Add(Counters(d, nodes.Count > 1 ? n.Name + ": " : ""));
                details.Add(one);
            }
            if (groups.Count > MostListed) Say($"… and {groups.Count - MostListed} more: choose a type of object or write a word to narrow it.", dim: true);
        }

        private Label Counters(Decision d, string whose = "")
        {
            var l = new Label { enableRichText = false, tooltip = "What this decision has done in the run" };
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.color = EditorGUIUtility.isProSkin ? new Color(0.42f, 0.78f, 0.91f) : new Color(0.12f, 0.44f, 0.55f);
            Tell(d, l, whose);
            counters.Add((d, l, whose));
            return l;
        }

        // each place that sets and each that reads the names the search found; a click goes to the decision
        private void Uses()
        {
            if (logic == null || where == SearchIn.Names) return;
            const int most = 12;
            var uses = logic.Uses(text);
            foreach (var u in uses.Take(most))
            {
                Say(u.Name, bold: true);
                if (where != SearchIn.Reads)
                {
                    Say(u.Writers.Count > 0 ? "set by" : u.Unset, dim: true);
                    PlacesOf(u.Writers);
                }
                if (where != SearchIn.Writes && u.Readers.Count > 0)
                {
                    Say("read by", dim: true);
                    PlacesOf(u.Readers);
                }
            }
            if (uses.Count > most) Say($"… and {uses.Count - most} more names: write more of it.", dim: true);
        }

        private void PlacesOf(List<LogicSearch.Place> places)
        {
            foreach (var p in places)
            {
                var row = new VisualElement();
                row.style.marginLeft = 8f;
                row.style.marginBottom = 3f;
                var node = p.Owner == null ? null : map.Nodes.FirstOrDefault(n => n.Owner == p.Owner);
                if (node != null)
                {
                    var go = new Button(() => GoTo(node, p.Decision)) { text = node.Name, tooltip = "Go to it" };
                    go.style.alignSelf = Align.FlexStart;
                    row.Add(go);
                }
                else if (p.Owner != null) Say(p.Owner.Name, to: row);
                Say(p.Text, dim: true, to: row);
                details.Add(row);
            }
        }

        private void GoTo(ModelMap.Node node, Decision d)
        {
            Selection.activeGameObject = node.Object;
            Choose(node);
            if (d == null) return;
            if (d.IsDefault) showDefaults = true;
            decision = d;
            Mark();
            Details();
            // once the panel has a layout: the decision may be far below what the search says
            details?.schedule.Execute(() => { if (shown != null && shown.panel != null) details.ScrollTo(shown); }).ExecuteLater(50);
        }

        private VisualElement shown;   // the row of the chosen decision

        private void Say(string line, bool bold = false, bool dim = false, VisualElement to = null)
        {
            var l = new Label(line) { enableRichText = false };   // a "<" of an expression opens no tag
            l.style.whiteSpace = WhiteSpace.Normal;
            l.style.marginTop = 3f;
            if (bold) l.style.unityFontStyleAndWeight = FontStyle.Bold;
            if (dim) l.style.opacity = 0.7f;
            (to ?? details).Add(l);
        }

        private static HelpBox Note(string line, HelpBoxMessageType kind)
        {
            var box = new HelpBox(line, kind);
            box.Query<Label>().ForEach(l => l.enableRichText = false);
            return box;
        }

        private void Links(string what, List<string> names, VisualElement to = null)
        {
            if (names.Count == 0) return;
            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.flexWrap = Wrap.Wrap;
            Say(what, dim: true, to: row);
            foreach (string name in names)
            {
                var node = map.Nodes.FirstOrDefault(n => n.Name == name);
                if (node == null) { Say(name, to: row); continue; }
                var b = new Button(() => { Selection.activeGameObject = node.Object; Choose(node); }) { text = name, tooltip = "Go to it" };
                row.Add(b);
            }
            (to ?? details).Add(row);
        }

        private VisualElement Row(Decision d)
        {
            var row = new VisualElement();
            row.style.marginTop = 6f;
            row.style.paddingLeft = 6f;
            row.style.borderLeftWidth = 3f;
            row.style.borderLeftColor = ModelMapTheme.Site(d.Site, d.Verb);
            if (d == decision) { shown = row; row.style.backgroundColor = new Color(1f, 0.80f, 0.25f, 0.12f); }
            Say(d.Verb == Decision.VerbRule ? "rule" : d.Site, dim: true, to: row);
            Say(d.Sentence + (d.IsDefault ? " (default)" : ""), to: row);
            row.Add(Counters(d));
            if (d.Problem != null) row.Add(Note("It does not parse: " + d.Problem, HelpBoxMessageType.Error));
            if (d.Reads.Count > 0) Say("reads " + string.Join(", ", d.Reads), dim: true, to: row);
            if (d.Writes.Count > 0) Say("writes " + string.Join(", ", d.Writes), dim: true, to: row);
            Links("names", d.Links, row);
            row.tooltip = "Click: mark on the map what it names\n" + string.Join("\n", d.Settings);
            row.RegisterCallback<ClickEvent>(e => { if (e.target is Button) return; decision = decision == d ? null : d; Mark(); Details(); });
            return row;
        }
    }
}
