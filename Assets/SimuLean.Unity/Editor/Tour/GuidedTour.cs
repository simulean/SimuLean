using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// <i>SimuLean ▸ Tutorials</i>: models made by the person, one for each thing to learn (<see cref="All"/>). A card in the Scene view (in the Game
    /// view while it plays) says what to do and ticks each part when the scene shows that it is done; what is still to be done has a frame round it. A step that asks to
    /// look at something ends with <i>Next</i>, and those done can be read again with <i>Back</i>. It never does a step by
    /// itself (<i>Do it for me</i> does), never blocks, and works in a model of its own. It goes on through a reload of the scripts, and another day.
    /// The finished model of each can be seen without following it (<see cref="SeeFinished"/>): the same base and the same steps make it, in another model.
    /// </summary>
    [InitializeOnLoad]
    public static class GuidedTour
    {
        /// <summary>The tutorials, from less to more, those of a level together: the window lists them from here, and each has its entry in the menu beside its definition.</summary>
        internal static readonly IReadOnlyList<Tour> All = new[] { FirstModelTour.Tour, SingleServerTour.Tour, DecisionsTour.Tour, ExperimentsTour.Tour, ReactionsTour.Tour, ListsTour.Tour, SharedResourcesTour.Tour, SetupsTour.Tour, LayoutsTour.Tour, VehiclesTour.Tour, InputDataTour.Tour, FailuresTour.Tour, RoadsTour.Tour, PlannerTour.Tour, OptimiserTour.Tour };

        internal const string Menu = SimuLeanMenu.Root + "Tutorials/";
        internal const int MenuAt = SimuLeanMenu.Help - 15;   // just above the guide, with room for as many entries

        private const string ActiveKey = "SimuLean.Tour.Active", SeenKey = "SimuLean.Tour.Seeing";

        private static readonly HashSet<string> marked = new HashSet<string>();
        private static TourCard card;
        private static double next;
        private static int entered = -1;
        private static bool held;          // its first step was done before the tutorial began: it waits for Next
        private static double beganAt;
        private static int reading = -1;   // the past step on the card; none, -1

        /// <summary>The one being followed; null when none is.</summary>
        internal static Tour Current
        {
            get { string id = SessionState.GetString(ActiveKey, ""); return id.Length == 0 ? null : All.FirstOrDefault(t => t.Id == id); }
            set => SessionState.SetString(ActiveKey, value?.Id ?? "");
        }

        // the one whose finished model is being looked at: its card says what it is while that model is open
        internal static Tour Seen
        {
            get { string id = SessionState.GetString(SeenKey, ""); return id.Length == 0 ? null : All.FirstOrDefault(t => t.Id == id); }
            set => SessionState.SetString(SeenKey, value?.Id ?? "");
        }

        private static Tour SeenHere => Seen is Tour t && SceneManager.GetActiveScene().path is string open && open.Length > 0 && open == t.FinishedModel ? t : null;

        /// <summary>The tutorial whose model is open, being made or finished.</summary>
        private static Tour OfTheScene => SeenHere ?? (Current is Tour t && SceneManager.GetActiveScene().path == t.ScenePath ? t : null);

        /// <summary>Unity is in Play, or on its way in or out: what is changed in the scene is lost, and no other scene can be opened. The tests say when.</summary>
        internal static Func<bool> Playing = InPlay;
        internal static bool InPlay() => EditorApplication.isPlaying || !SimuLeanMenu.CanEdit;

        static GuidedTour()
        {
            EditorApplication.update += Follow;
            SceneView.duringSceneGui += _ =>
            {
                if (!(OfTheScene is Tour here)) return;
                if (here.Lay != null) DrawNames();
                if (here != SeenHere && here.At < here.Steps.Length && Event.current.type == EventType.Repaint) here.Steps[here.At].Draw?.Invoke();
            };
        }

        /// <summary>The names over the elements and the places of a network: the steps of a prepared model speak of them by name, and whoever begins has not laid them.</summary>
        internal static void DrawNames()
        {
            if (Event.current.type != EventType.Repaint) return;
            foreach (var element in UnityCompat.FindAll<SElement>()) Handles.Label(element.transform.position + Vector3.up * 1.8f, element.name, NameStyle);
            bool connecting = TourParts.Connecting;   // that tool draws the points and the tracks itself
            foreach (var place in UnityCompat.FindAll<UnityTransportNode>())
            {
                if (!connecting) ConnectionDrawing.Point(place, ConnectionModel.HandleColor(place), true);
                Handles.Label(place.transform.position + Vector3.up * 0.6f, place.NodeId, NameStyle);
            }
            if (connecting) return;
            foreach (var track in ConnectionModel.All())
                if (track.Kind == ConnectionKind.NetworkEdge && !(ConnectionModel.ShowWhenIdle && ConnectionModel.IsShown(track))) ConnectionDrawing.Draw(track, false, false);
        }

        private static GUIStyle nameStyle;
        internal static GUIStyle NameStyle => nameStyle ??= new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.LowerCenter, normal = { textColor = new Color(0.1f, 0.1f, 0.1f) } };

        /// <summary>Whether its entry of the menu can be chosen; ticks it when it is done.</summary>
        internal static bool InMenu(Tour tour)
        {
            UnityEditor.Menu.SetChecked(Menu + tour.Title, tour.Finished);
            return SimuLeanMenu.CanEdit;
        }

        /// <summary>From the menu, which has one entry for all: asks whether to go on or to repeat it when it is half-way.</summary>
        internal static void Start(Tour tour)
        {
            if (Playing() || !HasPack(tour)) return;
            if (tour.Unfinished)
            {
                int answer = EditorUtility.DisplayDialogComplex("Tutorial: " + tour.Title, $"You left it at '{tour.Steps[tour.At].Name}'.", "Go On", "Cancel", "Repeat");
                if (answer == 1) return;
                SimuLeanWindow.Open(SimuLeanWindow.TabIndex("Tutorials"));
                if (answer == 0) { GoOn(tour); return; }
            }
            else SimuLeanWindow.Open(SimuLeanWindow.TabIndex("Tutorials"));
            Repeat(tour);
        }

        /// <summary>Takes a tutorial up where it was left, in its model.</summary>
        internal static void GoOn(Tour tour)
        {
            if (Playing() || !HasPack(tour) || !tour.Unfinished) return;
            if (SceneManager.GetActiveScene().path != tour.ScenePath)
            {
                if (!SimuLeanWindow.MayLeaveScene()) return;
                EditorSceneManager.OpenScene(tour.ScenePath);
            }
            Begin(tour);
        }

        /// <summary>Follows a tutorial from its first step in a new model, the first time or once more. A model made before is left as it is.</summary>
        internal static void Repeat(Tour tour)
        {
            if (Playing() || !HasPack(tour) || !SimuLeanWindow.MayLeaveScene()) return;
            MakeAnew(tour);
            Begin(tour);
            if (tour.Lay != null) LookOnceOpen();
        }

        /// <summary>The new model of a tutorial, open, with nothing left of the time before.</summary>
        internal static void MakeAnew(Tour tour)
        {
            CleanUp(tour);
            tour.Restart(SimuLeanModels.Create(SimuLeanModels.FreeName(tour.Model), open: true, description: $"Made in the tutorial {tour.Title}.", configure: _ => LayBase(tour), tutorial: tour.Title).ScenePath);
        }

        // Only what the tutorials put or asked for in this session: the sections they pointed at, the search of the Library, the experiment that the window was on, a
        // text half written. What the person has chosen for themselves stays.
        private static void CleanUp(Tour tour)
        {
            TourParts.LeaveConnect();
            GUIUtility.keyboardControl = 0;
            EditorGUIUtility.editingTextField = false;
            foreach (string section in PointedAt()) SessionState.EraseBool("SimuLean.Section." + section);   // where SimuLeanGUI.Section keeps it
            SessionState.EraseString(PointedKey);
            SimuLeanWindow.ForgetEntry();
            SimuLean.Experimentation.Editor.ExperimenterWindow.Forget();
            tour.Clean?.Invoke();
        }

        private const string PointedKey = "SimuLean.Tour.Pointed";
        private static IEnumerable<string> PointedAt() => SessionState.GetString(PointedKey, "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);

        // once the new model has put its own view on its floor
        private static void LookOnceOpen() => EditorApplication.delayCall += () => EditorApplication.delayCall += () => LookAtBase(SceneView.lastActiveSceneView);

        // the packs may have to be installed first; asks
        private static bool HasPack(Tour tour) => !tour.LacksPack || PackInstaller.OfferForScene(tour.Title, new[] { tour.Pack }, canOpenWithout: false);

        /// <summary>Opens the finished model of a tutorial, made for the person the first time. Where they are with the tutorial itself does not change.</summary>
        internal static void SeeFinished(Tour tour)
        {
            if (Playing() || !HasPack(tour)) return;
            string mine = tour.FinishedModel;
            if (mine.Length > 0)
            {
                int answer = EditorUtility.DisplayDialogComplex("Tutorial: " + tour.Title, $"You already have its finished model, {System.IO.Path.GetFileNameWithoutExtension(mine)}. Open it as you left it, or make a new one?",
                                                                "Open Mine", "Cancel", "New One");
                if (answer == 1) return;
                if (answer == 2) mine = "";
            }
            if (!SimuLeanWindow.MayLeaveScene()) return;
            if (mine.Length > 0) EditorSceneManager.OpenScene(mine);
            else tour.FinishedModel = MakeFinished(tour).ScenePath;
            Seen = tour;
            SimuLeanWindow.Open();
            LookOnceOpen();
        }

        /// <summary>A new model, opened, that is as the tutorial leaves it, with a card that says what it is.</summary>
        internal static SimuLeanModels.Model MakeFinished(Tour tour)
        {
            var model = SimuLeanModels.Create(SimuLeanModels.FreeName(tour.Model + "_Finished"), open: true, description: tour.About, configure: _ => LayBase(tour), tutorial: tour.Title);
            // once it is a model: what its steps save goes beside its scene
            AddSteps(tour);
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            return model;
        }

        /// <summary>Lays in the open scene what the tutorial starts from and all that its steps add.</summary>
        internal static void LayFinished(Tour tour)
        {
            LayBase(tour);
            AddSteps(tour);
        }

        private static void AddSteps(Tour tour)
        {
            foreach (var step in tour.Steps.Where(s => s.Needs == Tour.Needs.Nothing)) step.Help();
            Selection.activeObject = null;
        }

        /// <summary>Lays in the open scene what the tutorial starts from, with nothing selected.</summary>
        internal static void LayBase(Tour tour)
        {
            if (tour.Lay == null) return;
            tour.Lay();
            Selection.activeObject = null;
        }

        /// <summary>Brings a prepared model into the view: the card speaks of what is in it.</summary>
        internal static void LookAtBase(SceneView view)
        {
            var places = UnityCompat.FindAll<SElement>().Select(e => e.transform.position).ToList();
            if (view == null || places.Count == 0) return;
            var bounds = new Bounds(places[0], Vector3.zero);
            foreach (var p in places) bounds.Encapsulate(p);
            // a little to the left of the middle: the card is on the right
            view.LookAt(bounds.center + Vector3.right * (bounds.extents.x * 0.4f), Quaternion.Euler(55, 0, 0), Mathf.Max(6, bounds.extents.x));
        }

        private static void Begin(Tour tour)
        {
            entered = reading = -1;
            held = false;
            TourParts.Forget();
            Seen = null;
            Current = tour;
            if (card != null) card.Just = null;
            SimuLeanWindow.Open();
        }

        /// <summary>Takes the card away: over a finished model, that one's, and the tutorial being followed goes on.</summary>
        internal static void Leave()
        {
            if (SeenHere != null) Seen = null;
            else Current = null;
            Clear();
        }

        private static void Clear()
        {
            card?.RemoveFromHierarchy();
            card = null;
            reading = -1;
            Mark(null);
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        // ── following the person ─────────────────────────────────────────────

        private static void Follow()
        {
            if (EditorApplication.timeSinceStartup < next || EditorApplication.isCompiling) return;
            next = EditorApplication.timeSinceStartup + 0.25;
            Look();
        }

        /// <summary>Looks at what the person has done, and says it on the card.</summary>
        internal static void Look()
        {
            var seen = SeenHere;
            if (seen == null && Current == null) { if (card != null) Clear(); return; }
            bool playing = Playing();
            var tour = Current;
            string home = seen == null ? tour.ScenePath : null;
            bool elsewhere = seen == null && SceneManager.GetActiveScene().path != home;
            if (home == "") { Leave(); return; }   // its model has been deleted
            if (elsewhere && playing) { if (card != null) Clear(); return; }
            if (card == null) card = new TourCard(Help, Skip, Leave) { Next = Next, Back = () => Read(-1), Forward = () => Read(1), Return = () => { reading = -1; next = 0; }, Just = seen == null && tour.At > 0 ? tour.Found(tour.At - 1) : null };
            Host();
            if (seen != null) { Mark(null); card.Finished(seen, playing ? (Action)null : () => { if (seen.Unfinished) GoOn(seen); else Start(seen); }, Leave); return; }
            if (elsewhere)
            {
                Mark(null);
                card.Elsewhere(System.IO.Path.GetFileNameWithoutExtension(home), GoBack);
                return;
            }
            var steps = tour.Steps;
            int at = tour.At;
            if (entered == at && at < steps.Length) Reveal(steps[at]);
            if (reading >= at) reading = -1;
            if (reading >= 0)
            {
                if (at < steps.Length) steps[at].Parts();   // what is played meanwhile counts for the present one, which waits
                Mark(null);
                card.Past(tour, reading);
                return;
            }
            if (at < steps.Length && Waits(steps[at])) { Mark(null); card.Show(tour, at, waits: true); return; }
            if (at < steps.Length && entered != at) Enter(tour, at);
            // what was done already goes by unread: the windows take a moment to be where they were
            if (at == 0 && !held && EditorApplication.timeSinceStartup < beganAt + 2 && steps[at].Done) held = true;
            if (at < steps.Length && !steps[at].Look && !Held(tour) && steps[at].Done)
            {
                Advance(tour);
                at = tour.At;
                if (at < steps.Length && Waits(steps[at])) { Mark(null); card.Show(tour, at, waits: true); return; }
                if (at < steps.Length) Enter(tour, at);
            }
            Mark(at < steps.Length ? MarksOf(steps[at]) : null);
            if (at < steps.Length) { card.Show(tour, at, already: Held(tour)); return; }
            if (!tour.Finished) { tour.Finished = true; UnityEditorInternal.InternalEditorUtility.RepaintAllViews(); }   // the lists tick it
            card.End(tour, Finish);
        }

        // what it asks for would be lost when Play stops, and its tick would stay
        private static bool Waits(Tour.Step step) => (step.Needs == Tour.Needs.Nothing || step.Needs == Tour.Needs.Saving) && Playing();

        private static bool Held(Tour tour) => held && tour.At == 0;

        private static void Enter(Tour tour, int at)
        {
            entered = at;
            beganAt = EditorApplication.timeSinceStartup;
            TourParts.Began(tour.Id + "." + at);
            tour.Steps[at].Enter?.Invoke();
            // opens the groups that hide its row in the Hierarchy
            revealed.Clear();
            Reveal(tour.Steps[at]);
        }

        // what the step has already shown in the Hierarchy: once each, so that whoever closes a group has it closed
        private static readonly HashSet<Component> revealed = new HashSet<Component>();

        /// <summary>Opens the group of the object that the step asks for now: the one to drag, once the one to click is selected.</summary>
        internal static void Reveal(Tour.Step step)
        {
            if (!step.Done && ToPick(step).FirstOrDefault() is Component now && revealed.Add(now)) Ping(now.gameObject);
        }

        internal static Action<GameObject> Ping = EditorGUIUtility.PingObject;

        internal static void Help()
        {
            if (!(Current is Tour tour) || tour.At >= tour.Steps.Length || Waits(tour.Steps[tour.At])) return;
            held = false;
            beganAt = double.NegativeInfinity;   // from here on it is this that does it
            try { tour.Steps[tour.At].Help?.Invoke(); }
            catch (Exception e) when (!(e is ExitGUIException)) { Debug.LogException(e); }
            next = 0;
        }

        private static void Skip()
        {
            if (!(Current is Tour tour) || tour.At >= tour.Steps.Length) return;
            tour.Keep(tour.At, null);
            tour.At++;
            if (card != null) card.Just = null;
            next = 0;
        }

        /// <summary>The person has seen what the step asks to look at.</summary>
        internal static void Next()
        {
            if (Current is Tour tour && SceneManager.GetActiveScene().path == tour.ScenePath && tour.At < tour.Steps.Length && tour.Steps[tour.At] is Tour.Step step && (step.Look || Held(tour)) && step.Done) Advance(tour);
            next = 0;
        }

        // to the step that follows: its card says first what was found in this one, or its name
        private static void Advance(Tour tour)
        {
            var step = tour.Steps[tour.At];
            string found = step.Answer?.Invoke();
            tour.Keep(tour.At, found);
            tour.At++;
            if (card != null) card.Just = found ?? step.Name;
        }

        /// <summary>Back and forward among the steps that are past, only to read them; past the last of them, the present one again.</summary>
        internal static void Read(int by)
        {
            if (!(Current is Tour tour)) return;
            int from = reading < 0 ? tour.At : reading;
            reading = Mathf.Max(0, from + by);
            if (reading >= tour.At) reading = -1;
            next = 0;
        }

        /// <summary>The past step that is being read; none, -1.</summary>
        internal static int Reading => reading;

        private static void Finish(bool more)
        {
            Leave();
            if (more) SimuLeanWindow.Open(SimuLeanWindow.TabIndex("Tutorials"));
        }

        private static void GoBack()
        {
            string scene = Current?.ScenePath;
            if (string.IsNullOrEmpty(scene)) { Leave(); return; }
            if (SimuLeanWindow.MayLeaveScene()) EditorSceneManager.OpenScene(scene);
        }

        // The card goes where the person looks: the Scene view, the Game view when that one is on top, else the SimuLean window.
        private static void Host()
        {
            EditorWindow host = null;
            bool playing = EditorApplication.isPlaying;
            var game = UnityEngine.Resources.FindObjectsOfTypeAll<EditorWindow>().FirstOrDefault(w => w.GetType().Name == "GameView" && TourParts.InSight(w));
            if (playing) host = game;
            if (host == null) host = SceneView.sceneViews.Cast<SceneView>().FirstOrDefault(TourParts.InSight);
            if (host == null) host = game;
            if (host == null) host = UnityEngine.Resources.FindObjectsOfTypeAll<SimuLeanWindow>().FirstOrDefault(TourParts.InSight);
            if (host == null || card.parent == host.rootVisualElement) return;
            card.RemoveFromHierarchy();
            host.rootVisualElement.Add(card);
        }

        // ── what the card speaks of ──────────────────────────────────────────

        /// <summary>What a step has a frame round now: nothing once its parts are done.</summary>
        internal static IEnumerable<string> MarksOf(Tour.Step step)
            => step.Done ? Enumerable.Empty<string>() : (step.Marks?.Invoke() ?? Enumerable.Empty<string>()).Concat(ToPick(step).Select(c => RowOf(c.gameObject))).ToList();

        private static IEnumerable<Component> ToPick(Tour.Step step) => (step.Pick?.Invoke() ?? Enumerable.Empty<Component>()).Where(c => c != null && Selection.activeGameObject != c.gameObject);

        /// <summary>The name of an object's row in the Hierarchy, among what has a frame.</summary>
        internal static string RowOf(GameObject go) => "Hierarchy/" + go.name;

        /// <summary>What has a frame has changed.</summary>
        internal static event Action Marked;

        internal static void Mark(IEnumerable<string> what)
        {
            var now = what?.ToList() ?? new List<string>();
            if (marked.SetEquals(now)) return;
            marked.Clear();
            marked.UnionWith(now);
            if (now.Count > 0) SessionState.SetString(PointedKey, string.Join("|", PointedAt().Union(now)));
            Marked?.Invoke();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        internal static bool IsMarked(string what) => marked.Contains(what);

        /// <summary>A frame round a control that the step speaks of; nothing otherwise. Called where the control is drawn.</summary>
        internal static void Frame(Rect r, string what)
        {
            if (marked.Count == 0 || Event.current.type != EventType.Repaint || !marked.Contains(what)) return;
            r = new Rect(r.x - 1, r.y - 1, r.width + 2, r.height + 2);
            GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, TourCard.Frame, 2, 4);
        }

        /// <summary>The same for the names of a strip that <see cref="SimuLeanGUI.Tabs"/> has just drawn.</summary>
        /// <param name="before">What goes before the names among what has a frame: two windows have a <i>Results</i>.</param>
        internal static void FrameTabs(Rect strip, IReadOnlyList<GUIContent> names, string before)
        {
            if (marked.Count == 0 || Event.current.type != EventType.Repaint) return;
            var cells = SimuLeanGUI.TabCells(strip, names);
            for (int i = 0; i < names.Count; i++) Frame(cells[i], before + names[i].text);
        }

        /// <summary>The same for a control of UI Toolkit, which looks by itself whether it is spoken of.</summary>
        internal static void Frame(VisualElement control, string what)
        {
            bool on = false;
            control.schedule.Execute(() =>
            {
                bool now = marked.Contains(what);
                if (now == on) return;
                on = now;
                control.style.borderTopWidth = control.style.borderBottomWidth = control.style.borderLeftWidth = control.style.borderRightWidth = on ? new StyleFloat(2f) : new StyleFloat(StyleKeyword.Null);
                control.style.borderTopColor = control.style.borderBottomColor = control.style.borderLeftColor = control.style.borderRightColor = on ? new StyleColor(TourCard.Frame) : new StyleColor(StyleKeyword.Null);
            }).Every(250);
        }
    }
}
