using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Experimentation.Controller;
using SimuLean.Experimentation.Core;
using SimuLean.Optimization;
using SimuLean.Results;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static SimuLean.Unity.Editor.TourParts;

namespace SimuLean.Unity.Editor
{
    /// <summary>One person at four machines in a row, the same machines in a U as a layout of the same model, and an experiment with both. Nobody works faster in
    /// the U: from each machine to the next they walk as far, and the long way from one end of the line to the other has gone.</summary>
    internal static class LayoutsTour
    {
        private const string Title = "Layouts", Suggested = "U-line";
        private const string Mill = "Mill", Polisher = "Polisher", Exit = "Exit";
        internal const string Parts = "parts", Walking = "walking";
        internal const string Walks = ResultMetrics.StatePrefix + "TRAVELING_EMPTY", Works = ResultMetrics.StatePrefix + "PROCESSING";
        private const int Runs = 10;

        // m and degrees: how near its mark a thing has to be, and how well turned
        internal const float Near = 1.5f, Turn = 20;

        private static readonly (string name, Vector3 inRow, Vector3 inU)[] Moved =
        {
            (Mill, new Vector3(12, 0, 0), new Vector3(6, 0, -8)), (Polisher, new Vector3(18, 0, 0), new Vector3(0, 0, -8)), (Exit, new Vector3(23, 0, 0), new Vector3(-5, 0, -8)),
        };
        private static readonly string[] Turned = { Mill, Polisher };

        internal static readonly Tour Tour = new Tour
        {
            Id = "Layouts",
            Title = Title,
            Learn = "Put the machines of a line in another place, and find out what the walking costs.",
            Level = Tour.Difficulty.Intermediate,
            Minutes = 10,
            Model = "Layouts_of_a_Line",
            Lay = Lay,
            Steps = MakeSteps(),
            About = "One person works at four machines in a row. In Build ▸ Model, Layouts has the same machines in a U: Open shows it, and Open in the row Base goes back. In the Experiments tab, Run All compares both.",
            EndTitle = "The same work, less walking",
            EndText = "Nobody works faster in the U: the machines, their times and the person are the same. From each machine to the next there are some 6 m to walk, as in the row. What has gone is the way from one end of the line to the other: " +
                      "a lap takes about 24 m, not 36, and some 80 parts are made in an hour, not 65.\n\n" +
                      "Here the parts themselves go from machine to machine in no time. Where someone carries them, that counts too. A model can have as many layouts as you like, and + Layouts brings them all into the experiment.",
            EndOffer = "See the other tutorials",
        };

        [MenuItem(GuidedTour.Menu + Title, true)] private static bool InMenu() => GuidedTour.InMenu(Tour);
        [MenuItem(GuidedTour.Menu + Title, priority = GuidedTour.MenuAt + 8)] private static void Start() => GuidedTour.Start(Tour);

        private static void Lay()
        {
            // there is always a bar waiting: what comes out is what the person has time for
            var bars = LaySource("Bars", -9, 0, 10);
            bars.interArrivalDistribution.strategyType = RandomProcessType.Constant;
            bars.interArrivalDistribution.constantValue = 10;
            var waiting = Lay<UnityQueue>("Queue", "Waiting", -5, 0);
            waiting.capacity = 5;
            var team = Lay<UnityResourceTeam>("Operators", "Operators", 3, -4.5f);
            var line = new List<SElement> { bars, waiting };
            foreach (var (name, x) in new[] { ("Saw", 0f), ("Drill", 6f), (Mill, 12f), (Polisher, 18f) })
            {
                var machine = LayMachine(name, x, 0, 6);
                machine.delayStrategy.strategyType = RandomProcessType.Normal;
                machine.delayStrategy.normalMean = 6;
                machine.delayStrategy.normalStdDev = 1;
                Join(machine, team, ConnectionKind.ProcessTeam);
                line.Add(machine);
            }
            line.Add(Lay<UnitySink>("Sink", Exit, 23, 0));
            Chain(line.ToArray());
            RunFor(3600);
            MakeExperimenter();
        }

        // creating one and measuring with it is in First Model: this one comes with its metrics and the base
        private static void MakeExperimenter()
        {
            var e = SimuLeanWindow.CreateTool<Experimenter>("Experimenter");
            e.Metrics.Add(new MetricSpec { name = Parts, scope = MetricScope.Element, element = The<UnitySink>(Exit), statistic = ResultMetrics.Input });
            e.Metrics.Add(new MetricSpec { name = Walking, scope = MetricScope.Team, team = The<UnityResourceTeam>(), statistic = Walks });
            e.Scenarios.Add(new ExperimentScenario { scenarioName = "In a row", replications = 1 });
        }

        // ── the layout ───────────────────────────────────────────────────────

        private static bool IsOpen => LayoutActions.OpenName != null;
        private static List<LayoutActions.Row> Kept => LayoutActions.Rows.Where(l => l.Problem == null).ToList();
        // the one of the lesson, whatever the person has called it: the open one, else the one with most in it
        private static string Mine => LayoutActions.OpenName ?? Kept.OrderByDescending(l => l.Edits).FirstOrDefault()?.Name;

        private static Transform Of(string name) => The<SElement>(name) is SElement e ? e.transform : null;
        private static bool At(string name, Vector3 place) => Of(name) is Transform t && Mathf.Abs(t.position.x - place.x) <= Near && Mathf.Abs(t.position.z - place.z) <= Near && Mathf.Abs(t.position.y) < 0.5f;
        private static bool Faces(string name, float yaw) => Of(name) is Transform t && Mathf.Abs(Mathf.DeltaAngle(t.eulerAngles.y, yaw)) <= Turn;
        private static bool InU => Moved.All(m => At(m.name, m.inU)) && Turned.All(m => Faces(m, 180));
        private static bool InRow => Moved.All(m => At(m.name, m.inRow)) && Turned.All(m => Faces(m, 0));

        // The layout may have been closed on the way (the person has left, or has looked at the base), or never made: then it is the first thing to do.
        private static IEnumerable<(string, bool)> Opened() => IsOpen ? Enumerable.Empty<(string, bool)>() : new[] { (Mine != null ? "Open your layout: Build ▸ Model, Layouts" : "Make a layout: Build ▸ Model, Layouts, + New", false) };
        private static IEnumerable<string> ToOpen() => InModelTab(Mine != null ? SimuLeanWindow.LayoutMark("Open", Mine) : SimuLeanWindow.LayoutMark("+ New"));
        private static IEnumerable<string> InModelTab(string control) => InPage("Model", control);

        /// <summary>Opens the layout of the lesson, a new one when there is none. False when the person has chosen to stay as they are.</summary>
        private static bool OpenMine()
        {
            if (IsOpen) return true;
            if (Mine is string kept) { LayoutActions.Open(kept); return IsOpen; }
            // a layout is what differs from the scene as saved, and a base laid just now is not saved yet
            if (SceneManager.GetActiveScene().isDirty) EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
            LayoutActions.New(Suggested);
            return IsOpen;
        }

        private static void Put(string name, Vector3 place, float yaw) => Edit(Of(name), t => t.SetPositionAndRotation(place, Quaternion.Euler(0, yaw, 0)));

        private static void Move()
        {
            if (!OpenMine()) return;
            foreach (var (name, _, inU) in Moved) if (!At(name, inU) && Of(name) is Transform t) Put(name, inU, t.eulerAngles.y);
        }

        private static void TurnThem()
        {
            if (!OpenMine()) return;
            foreach (string name in Turned) if (!Faces(name, 180) && Of(name) is Transform t) Put(name, t.position, 180);
        }

        private static void SaveMine() { if (IsOpen && LayoutActions.Unsaved) LayoutActions.Save(); }

        // the base, in a row: also when it was the base that the machines were moved in
        private static void ToBase()
        {
            if (!LayoutActions.Leave() || InRow) return;
            foreach (var (name, inRow, _) in Moved) if (Of(name) != null) Put(name, inRow, 0);
            EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
        }

        /// <summary>The marks on the floor where the machines go, while they are being moved.</summary>
        private static void DrawPlaces()
        {
            if (!IsOpen) return;
            foreach (var (name, _, inU) in Moved)
            {
                bool there = At(name, inU);
                var c = there ? new Color(0.25f, 0.75f, 0.35f) : TourCard.Frame;
                Vector3 a = new Vector3(Near, 0, 0), b = new Vector3(0, 0, Near), at = inU + Vector3.up * 0.03f;
                Handles.DrawSolidRectangleWithOutline(new[] { at - a - b, at - a + b, at + a + b, at + a - b }, new Color(c.r, c.g, c.b, 0.25f), c);
                if (!there) Handles.Label(at, name + " here", GuidedTour.NameStyle);
            }
        }

        /// <summary>The line and the marks seen from above, with room for the card.</summary>
        internal static void LookDown(SceneView view)
        {
            if (view != null) view.LookAt(new Vector3(12, 0, -4.5f), Quaternion.Euler(90, 0, 0), 14, true);
        }

        private static bool FromAbove => SceneView.lastActiveSceneView is SceneView view && Vector3.Dot(view.rotation * Vector3.forward, Vector3.down) > 0.97f;

        // ── the experiment ───────────────────────────────────────────────────

        private static bool HasLayout(Experimenter e) => e != null && e.Scenarios.Any(s => s.LayoutName != Study.BaseLayout && Kept.Any(l => l.Name == s.LayoutName));
        private static bool HasBoth => The<Experimenter>() is Experimenter e && HasLayout(e) && e.Scenarios.Any(s => s.LayoutName == Study.BaseLayout);

        // what is done to it with a layout open would go into the layout
        private static void SetScenarios()
        {
            if (Mine == null) { Move(); TurnThem(); SaveMine(); }
            ToBase();
            if (IsOpen) return;
            if (The<Experimenter>() == null) MakeExperimenter();
            Edit(The<Experimenter>(), e =>
            {
                if (e.Scenarios.All(s => s.LayoutName != Study.BaseLayout)) e.Scenarios.Insert(0, new ExperimentScenario { scenarioName = "In a row", replications = Runs });
                if (!HasLayout(e) && Mine is string layout) e.Scenarios.Add(new ExperimentScenario { scenarioName = layout, layout = layout, parameterValues = e.Scenarios[0].parameterValues.ToList() });
                foreach (var s in e.Scenarios) s.replications = Mathf.Max(s.replications, Runs);
            });
        }

        // ── the steps ────────────────────────────────────────────────────────

        private static string InTheRow()
        {
            double made = InRun(Exit, ResultMetrics.Input), walks = InRun("Operators", Walks, ResultScope.Team), works = InRun("Operators", Works, ResultScope.Team);
            return double.IsNaN(made + walks + works) ? null
                : string.Format(CultureInfo.InvariantCulture, "{0:0} parts. The person walks {1:0} % of the time and works {2:0} %.", made, walks * 100, works * 100);
        }

        private static string Compare() => With("Parts in an hour: {0}. Time spent walking: {1}.", Compared(m => m.name == Parts, ""), Compared(m => m.name == Walking, ""));

        private static Tour.Step[] MakeSteps() => new[]
        {
            Watch("One person, four machines", "One person works at the four machines, some 6 s at each. Press Play ▶, at the top of Unity, and give it two or three minutes. Where does the person go each time they leave the Saw? The bar at the top sets the speed.", 150,
                  "To the Polisher, the whole length of the line, and nothing is made meanwhile."),
            Run("How much of it is walking?", "In the Hierarchy click SimClock, press Run Headless and open the Results tab. How many parts reach the Exit in an hour? And the Operators: how much of their time do they travel, and how much do they work?", InTheRow, again: false),
            new Tour.Step
            {
                Name = "A layout of its own",
                Text = "Would the same machines do better in a U? Try it without touching this line: in Build ▸ Model, under Layouts, press + New, write U-line and press OK. From now on the scene shows that layout, equal to the line until you change it.",
                Enter = SimuLeanWindow.ShowLayouts,
                Parts = () => new[] { ("A new layout", Mine != null) },
                Marks = () => InModelTab(SimuLeanWindow.LayoutMark("+ New")),
                Help = () => OpenMine(),
            },
            new Tour.Step
            {
                Name = "Look at it from above",
                Text = "Machines are easier to place from above. At the top right of the Scene view are three axes: click the green one, y. The mouse wheel goes nearer or farther, and holding the wheel down moves the view.",
                Needs = Tour.Needs.Windows,
                Parts = () => new[] { ("The view looks straight down", FromAbove) },
                Help = () => LookDown(SceneView.lastActiveSceneView),
            },
            new Tour.Step
            {
                Name = "Move them into a U",
                Text = "Each mark on the floor says what goes there. Click the machine, press W, and drag the small square between its arrows until it is on its mark. Near is enough, and Ctrl+Z takes a move back. The connections follow.",
                InLayout = true,
                Parts = () => Opened().Concat(Moved.Select(m => ($"{m.name} on its mark", IsOpen && At(m.name, m.inU)))).ToArray(),
                Marks = () => IsOpen ? new string[0] : ToOpen(),
                Pick = () => IsOpen ? Moved.Where(m => !At(m.name, m.inU)).Select(m => (Component)Of(m.name)) : null,
                Draw = DrawPlaces,
                Help = Move,
            },
            new Tour.Step
            {
                Name = "Turn the two of the way back",
                Text = "People stand in front of a machine, and these two still face away from the U. In the Hierarchy click Mill and, with Ctrl, Polisher. In the Inspector, at the top, set Rotation Y to 180 and press Enter: it turns both.",
                InLayout = true,
                Parts = () => Opened().Concat(Turned.Select(m => ($"{m}: Rotation Y 180", IsOpen && Faces(m, 180)))).ToArray(),
                Marks = () => IsOpen ? new string[0] : ToOpen(),
                Pick = () => IsOpen ? Turned.Where(m => !Faces(m, 180) && !Selection.gameObjects.Any(g => g.name == m)).Select(m => (Component)Of(m)) : null,
                Help = TurnThem,
            },
            new Tour.Step
            {
                Name = "Save the layout",
                Text = "In Build ▸ Model, press Save in the row of your layout. Ctrl+S is not for this: it saves the line you began with, the base, and does nothing while a layout is open.",
                Enter = SimuLeanWindow.ShowLayouts,
                InLayout = true,
                Parts = () => Opened().Append(("The layout is saved, in a U", IsOpen && InU && !LayoutActions.Unsaved)).ToArray(),
                Marks = () => IsOpen ? InModelTab(SimuLeanWindow.LayoutMark("Save", Mine)) : ToOpen(),
                Help = () => { Move(); TurnThem(); SaveMine(); },
            },
            new Tour.Step
            {
                Name = "Back to the base",
                Text = "In the row Base, press Open; the button Layout in the bar of the scene does the same. What has become of the line you began with? Open one and the other as often as you like.",
                Enter = SimuLeanWindow.ShowLayouts,
                Look = true,
                Answer = () => "It is as it was. The layout is kept beside the model, not in place of it.",
                Parts = () => new[] { ("The scene shows the base", !IsOpen), ("The four machines in a row", !IsOpen && InRow) },
                Marks = () => IsOpen ? InModelTab(SimuLeanWindow.LayoutMark("Open", LayoutFiles.BaseName)) : new string[0],
                Help = ToBase,
            },
            new Tour.Step
            {
                Name = "Both in one experiment",
                Text = "The experiment is begun: it counts the parts and the time spent walking. In the Experiments tab press Set up… and, in Scenarios, + Layouts: your layout gets a row. Below the table set Runs of each scenario to 10 and press Enter.",
                Parts = () => (IsOpen ? new[] { ("Go back to the base: the experiment is there", false) } : new (string, bool)[0])
                    .Concat(new[] { ("A scenario with the base and one with your layout", !IsOpen && HasBoth), ($"{RunsOfEach}: {Runs}", !IsOpen && RunsEach(The<Experimenter>(), Runs)) }).ToArray(),
                Marks = () => IsOpen ? InModelTab(SimuLeanWindow.LayoutMark("Open", LayoutFiles.BaseName))
                    : WayToTheRest<Experimenter>((HasBoth, "Scenarios", "+ Layouts"), (RunsEach(The<Experimenter>(), Runs), "Scenarios", RunsOfEach)),
                Help = SetScenarios,
            },
            Save("Ctrl+S saves the model with its experiment, and now it does: the scene shows the base. The layouts are made from the model as saved."),
            Experiment("Is it worth moving them?", "Press Run All in the Experiments window, then open the Results tab. How many parts more does the U make? Compare also the time spent walking: nobody works faster, so where does the difference come from?", SetScenarios, Compare),
        };
    }
}
