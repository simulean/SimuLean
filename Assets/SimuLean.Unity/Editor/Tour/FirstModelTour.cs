using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Optimization;
using SimuLean.Results;
using UnityEditor;
using UnityEngine;
using static SimuLean.Unity.Editor.TourParts;

namespace SimuLean.Unity.Editor
{
    /// <summary>The first tutorial: a line with a queue and a machine, from arranging the windows to an experiment that answers a question.</summary>
    internal static class FirstModelTour
    {
        private const string Title = "First Model";

        internal static readonly Tour Tour = new Tour
        {
            Id = "FirstModel",
            Title = Title,
            Learn = "Build a small line, watch it, and answer a question with an experiment.",
            Level = Tour.Difficulty.Basic,
            Minutes = 10,
            Model = "First_Model",
            Steps = MakeSteps(),
            About = "Parts arrive at random, wait in a queue and are worked one by one. Press Play to watch it. In the Experiments tab, Run All compares one server with two: see how long the parts wait.",
            EndTitle = "That is the whole way",
            EndText = "You have built a model, run it and answered a question with it. With random arrivals a little spare time makes the wait far shorter: hard to guess without simulating.\n\n" +
                      "Save the model to keep the experiment. Next: another tutorial, or an example to see larger models. Both are in Models, in the SimuLean window.",
            EndOffer = "Choose the next",
        };

        [MenuItem(GuidedTour.Menu + Title, true)] private static bool InMenu() => GuidedTour.InMenu(Tour);
        [MenuItem(GuidedTour.Menu + Title, priority = GuidedTour.MenuAt)] private static void Start() => GuidedTour.Start(Tour);

        private static bool FasterThanArrivals()
        {
            var t = The<UnityMultiServer>()?.delayStrategy;
            return t != null && (t.strategyType != SimuLean.Unity.RandomProcessType.Constant || t.constantValue < 5);
        }

        private static TourStudy study;   // made when the steps ask for it, which is before the fields below the tutorial have their value
        private static TourStudy Study => study ??= new TourStudy
        {
            Ready = () => There<UnityMultiServer>() && There<UnityQueue>(),
            Parameter = "the Multi-Server's Servers",
            IsParameter = p => p.element is UnityMultiServer && p.key == "capacity",
            NewParameter = () => new ParameterSpec { name = "servers", target = ParameterTarget.Element, element = The<UnityMultiServer>(), key = "capacity" },
            Scenarios = new[] { ("One server", "1", "1 server"), ("Two servers", "2", "2 servers") },
            Metrics = new (string, Func<MetricSpec, bool>, Func<MetricSpec>)[]
            {
                ("the Queue's average stay", m => m.element is UnityQueue && m.statistic == ResultMetrics.StayAvg,
                 () => new MetricSpec { name = "wait", scope = MetricScope.Element, element = The<UnityQueue>(), statistic = ResultMetrics.StayAvg }),
            },
        };

        private static Quaternion lookedFrom;
        private static float lookedSize;
        private static double lookedAt;
        private static bool turned, zoomed;

        private static Tour.Step[] MakeSteps()
        {
            IEnumerable<string> Missing(params (string name, bool there)[] all) => InPage("Library", all.Where(a => !a.there).Select(a => a.name).ToArray());
            void ShowLibrary() => SimuLeanWindow.ShowElements();
            return new[]
            {
                new Tour.Step
                {
                    Name = "Your windows",
                    Needs = Tour.Needs.Windows,
                    Text = "The SimuLean window holds the library, your models and the results. Keep it in sight beside the scene: drag it by its tab to where you like it, or let Modelling Layout arrange them all.",
                    Parts = () => new[] { ("The SimuLean window is docked, and the scene in sight", SimuLeanWindow.IsDocked && InSight(SceneView.lastActiveSceneView)) },
                    Help = SimuLeanLayout.Apply,
                },
                new Tour.Step
                {
                    Name = "Move through the scene",
                    Needs = Tour.Needs.Windows,
                    Text = "Everything happens on this floor. The middle button moves it, and F brings what is selected to the centre.",
                    Enter = () => { turned = zoomed = false; lookedAt = EditorApplication.timeSinceStartup + 1.5; },
                    Parts = () =>
                    {
                        var v = SceneView.lastActiveSceneView;
                        // a new model's view goes to its floor by itself: what counts is moved after that
                        if (v != null && EditorApplication.timeSinceStartup < lookedAt) { lookedFrom = v.rotation; lookedSize = v.size; }
                        else if (v != null) { turned |= Quaternion.Angle(v.rotation, lookedFrom) > 8; zoomed |= Mathf.Abs(v.size / Mathf.Max(0.01f, lookedSize) - 1) > 0.1f; }
                        return new[] { ("Turn round: drag with the right button", turned), ("Come closer: the wheel", zoomed) };
                    },
                    Help = () => { var v = SceneView.lastActiveSceneView; if (v != null) v.LookAt(Vector3.zero, Quaternion.Euler(40, -25, 0), 7); turned = zoomed = true; },
                },
                new Tour.Step
                {
                    Name = "Where the parts come in",
                    Text = "In the Library (Build), drag the Source into the scene. It makes the parts: one every 5 seconds on average, at random.",
                    Enter = ShowLibrary,
                    Parts = () => new[] { ("A Source", There<UnitySource>()) },
                    Marks = () => Missing(("Source", There<UnitySource>())),
                    Help = () => SimuLeanWindow.PlaceFromLibrary("Source", new Vector3(-4.5f, 0, 0)),
                },
                new Tour.Step
                {
                    Name = "Where they wait, are worked and leave",
                    Text = "Drag these three too, one after the other, to the right of the Source. The Queue and the Multi-Server are further down in the Library.",
                    Enter = ShowLibrary,
                    Parts = () => new[] { ("A Queue: they wait here", There<UnityQueue>()), ("A Multi-Server: the machine", There<UnityMultiServer>()), ("A Sink: they leave", There<UnitySink>()) },
                    Marks = () => Missing(("Queue", There<UnityQueue>()), ("Multi-Server", There<UnityMultiServer>()), ("Sink", There<UnitySink>())),
                    Help = () =>
                    {
                        float x = The<UnitySource>() is UnitySource s ? s.transform.position.x : -4.5f, z = The<UnitySource>() is UnitySource t ? t.transform.position.z : 0;
                        if (!There<UnityQueue>()) SimuLeanWindow.PlaceFromLibrary("Queue", new Vector3(x + 3, 0, z));
                        if (!There<UnityMultiServer>()) SimuLeanWindow.PlaceFromLibrary("Multi-Server", new Vector3(x + 6, 0, z));
                        if (!There<UnitySink>()) SimuLeanWindow.PlaceFromLibrary("Sink", new Vector3(x + 9, 0, z));
                    },
                },
                new Tour.Step
                {
                    Name = "The way they go",
                    Text = "Press Connect in the bar of the scene (Shift+C) and drag from each one to the next, in the order the parts go. Then leave Connect: while it is on, a click connects instead of selecting.",
                    Parts = () =>
                    {
                        bool first = Joined<UnitySource, UnityQueue>(), second = Joined<UnityQueue, UnityMultiServer>(), third = Joined<UnityMultiServer, UnitySink>();
                        return new[] { ("Source → Queue", first), ("Queue → Multi-Server", second), ("Multi-Server → Sink", third),
                                       ConnectLeft(first && second && third) };
                    },
                    Marks = () => ConnectMark(Joined<UnitySource, UnityQueue>() && Joined<UnityQueue, UnityMultiServer>() && Joined<UnityMultiServer, UnitySink>()),
                    Help = () =>
                    {
                        Join<UnitySource, UnityQueue>(); Join<UnityQueue, UnityMultiServer>(); Join<UnityMultiServer, UnitySink>();
                        LeaveConnect();
                    },
                },
                new Tour.Step
                {
                    Name = "How long the machine takes",
                    Text = "It takes 5 seconds and a part comes every 5: it would never catch up. Click the Multi-Server; in the Inspector, unfold Parameters, set Process time to 4 and press Enter.",
                    Enter = () => Unfold(The<UnityMultiServer>()),
                    Parts = () => new[] { ("Process time below 5", FasterThanArrivals()) },
                    Marks = () => new[] { "UnityMultiServer.Parameters", "Process time" },
                    Pick = () => new[] { The<UnityMultiServer>() },
                    Help = () => Edit(The<UnityMultiServer>(), m => { m.delayStrategy.strategyType = SimuLean.Unity.RandomProcessType.Constant; m.delayStrategy.constantValue = 4; }),
                },
                Save("Ctrl+S saves the model. You find it from now on in Models ▸ My models, under From tutorials."),
                Watch("Watch it work", "Press Play ▶, at the top of Unity. A part comes every 5 seconds on average, and the machine takes 4. Does a queue form, although the machine is fast enough? The bar at the top sets the speed.", 30,
                      "Yes, at times: the parts come at random, and when several come close together they wait."),
                Run("The results of a run", "A run needs no watching. In the Hierarchy, the window that lists all that the scene has, click SimClock, the simulation clock. In the Inspector press Run Headless. Then open the Results tab: how long did the parts stay in the Queue?",
                    () => Say("They stayed {0} " + SimuLeanGUI.TimeUnit + " in the Queue on average.", (The<UnityQueue>()?.name, ResultMetrics.StayAvg)), again: false),
                Study.Step("A question for an experiment", "Would a second server be worth it? In the Experiments tab press Create Experimenter, and fill these in from its tabs: Parameters, Scenarios and Metrics."),
                Experiment("The answer", "Press Run All in the Experiments window: ten runs of each scenario, each with other arrivals. Then open the Results tab and compare the two. Is the wait much shorter with two servers?", Study.Make, () => Study.Compare(0, SimuLeanGUI.TimeUnit)),
            };
        }
    }
}
