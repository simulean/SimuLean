using System.Collections.Generic;
using System.Linq;
using SimuLean.Experimentation.Controller;
using SimuLean.Experimentation.Core;
using SimuLean.Optimization;
using SimuLean.Results;
using UnityEditor;
using static SimuLean.Unity.Editor.TourParts;

namespace SimuLean.Unity.Editor
{
    /// <summary>The queue whose answer is known by theory (M/M/1): what a run, many short runs and many long ones say of it.</summary>
    internal static class SingleServerTour
    {
        private const string Title = "Simulation against Theory";
        private const double Lambda = 0.8, Mu = 1, Day = 480, Long = 20000, WarmUp = 2000;

        internal static readonly Tour Tour = new Tour
        {
            Id = "SingleServer",
            Title = Title,
            Learn = "Check a queue against its formula, and see why one run is not an answer.",
            Level = Tour.Difficulty.Basic,
            Minutes = 10,
            Model = "Single_Server",
            Lay = Lay,
            Steps = MakeSteps(),
            About = "The queue of the textbooks, M/M/1: random arrivals, one server and a known answer, a wait of 4 minutes. In the Experiments tab, Run makes ten long runs: the interval in the Results tab has the 4 inside.",
            EndTitle = "An answer has an interval",
            EndText = "Ten short runs said little: a wide interval, and each began with the queue empty. Ten long runs, counted after a warm-up, give 4 minutes with a small ±, as the formula does.\n\n" +
                      "Most real systems have no formula. This is how to trust a simulation of one: several runs, long enough, and always the interval.",
            EndOffer = "See the other tutorials",
        };

        [MenuItem(GuidedTour.Menu + Title, true)] private static bool InMenu() => GuidedTour.InMenu(Tour);
        [MenuItem(GuidedTour.Menu + Title, priority = GuidedTour.MenuAt + 1)] private static void Start() => GuidedTour.Start(Tour);

        private static void Lay()
        {
            if (The<UnitySimClock>() is UnitySimClock clock) { clock.TimeUnitSeconds = 60; clock.MaxTime = Day; }
            var exit = Lay<UnitySink>("Sink", "Exit", 6, 0);
            exit.tallies = new List<string> { "time_in_system = age" };
            Chain(Lay<UnitySource>("Source", "Arrivals", -6, 0), Lay<UnityQueue>("Queue", "Queue", -2, 0), Lay<UnityMultiServer>("Multi-Server", "Server", 2, 0), exit);
            Set(Arrivals.interArrivalDistribution, RandomProcessType.Constant, 1.25);
            Set(Server.delayStrategy, RandomProcessType.Constant, 1);
            SetUpExperiment();
        }

        private static UnitySource Arrivals => The<UnitySource>("Arrivals");
        private static UnityMultiServer Server => The<UnityMultiServer>("Server");
        private static Experimenter Study => The<Experimenter>();

        private static void Set(RandomProcessConfig time, RandomProcessType type, double value)
        {
            time.strategyType = type;
            if (type == RandomProcessType.Exponential) time.exponentialRate = value; else time.constantValue = value;
        }

        private static bool Random(RandomProcessConfig time) => time != null && time.strategyType == RandomProcessType.Exponential;
        private static bool Random(RandomProcessConfig time, double rate) => Random(time) && System.Math.Abs(time.exponentialRate - rate) < 1e-6;

        private static void SetUpExperiment()
        {
            var e = Study;
            if (e == null) e = SimuLeanWindow.CreateTool<Experimenter>("Experimenter");
            if (e.Metrics.Count == 0) e.Metrics.Add(new MetricSpec { name = "wait", scope = MetricScope.Element, element = The<UnityQueue>("Queue"), statistic = ResultMetrics.StayAvg });
            if (e.Scenarios.Count == 0) e.Scenarios.Add(new ExperimentScenario { scenarioName = "One server", replications = 10 });
        }

        private static string Waited() => With("The wait of the ten runs: {0}. The formula says 4.", Measured(m => m.element is UnityQueue && m.statistic == ResultMetrics.StayAvg, "min"));

        private static Tour.Step[] MakeSteps() => new[]
        {
            new Tour.Step
            {
                Name = "λ: how often they come",
                Text = "Customers come one by one, at random, 0.8 a minute: that is λ. Click Arrivals and, in Time between arrivals, choose Exponential, write a rate of 0.8 and press Enter.",
                Enter = () => Unfold(Arrivals),
                Parts = () => new[] { ("Exponential", Random(Arrivals?.interArrivalDistribution)), ("Rate: 0.8", Random(Arrivals?.interArrivalDistribution, Lambda)) },
                Marks = () => new[] { "UnitySource.Parameters", "Time between arrivals" },
                Pick = () => new[] { Arrivals },
                Help = () => Edit(Arrivals, s => Set(s.interArrivalDistribution, RandomProcessType.Exponential, Lambda)),
            },
            new Tour.Step
            {
                Name = "μ: how fast they are served",
                Text = "The server attends 1 a minute on average: that is μ. Click the Server and set its Process time to Exponential, with a rate of 1.",
                Enter = () => Unfold(Server),
                Parts = () => new[] { ("Exponential", Random(Server?.delayStrategy)), ("Rate: 1", Random(Server?.delayStrategy, Mu)) },
                Marks = () => new[] { "UnityMultiServer.Parameters", "Process time" },
                Pick = () => new[] { Server },
                Help = () => Edit(Server, m => Set(m.delayStrategy, RandomProcessType.Exponential, Mu)),
            },
            Run("One day against the formula", "The server is busy ρ = λ/μ = 0.8 of the time, and the wait is ρ/(μ−λ) = 4 minutes. In the Hierarchy click SimClock, press Run Headless and, in the Results tab, look at the Queue's average stay. Is it 4?",
                () => Say("It was {0} min that day, and the formula says 4. Another day would say something else.", ("Queue", ResultMetrics.StayAvg))),
            Experiment("Ten days", "In the Experiments tab press Set up… and then Run: ten days, each with its own seed, the number that its random draws start from. The same seed brings the same customers; another seed, others. In Results, how wide is the ± of the wait?", SetUpExperiment, Waited),
            new Tour.Step
            {
                Name = "Longer, and without the start",
                Text = "Each day begins with nobody in the queue, and that is not how it usually is. In the Runs tab of the Experiments window, make the runs long and leave out their start: the warm-up.",
                Parts = () => new[] { ("Run Time: 20000", RunTimeOf(Study) == Long), ("Warm-up Time: 2000", WarmUpOf(Study) == WarmUp) },
                Marks = () => WayToTheRest<Experimenter>((RunTimeOf(Study) == Long, "Runs", "Run Time"), (WarmUpOf(Study) == WarmUp, "Runs", "Warm-up Time")),
                Help = () => { SetUpExperiment(); SetRuns(Study, Long, WarmUp); },
            },
            Save("Ctrl+S saves the model with its experiment."),
            Experiment("Ten long runs", "Press Run again and open the Results tab. Now compare with theory: is the 4 inside the interval, and how much narrower is it?", SetUpExperiment, Waited),
        };
    }
}
