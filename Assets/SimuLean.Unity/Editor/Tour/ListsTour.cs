using System.Collections.Generic;
using System.Linq;
using SimuLean.Collections;
using SimuLean.Results;
using UnityEditor;
using UnityEngine;
using static SimuLean.Unity.Editor.TourParts;

namespace SimuLean.Unity.Editor
{
    /// <summary>A list that two buffers offer their parts to, in order of priority, two machines that take from it, one of them only what a query lets through, and a list that feeds an assembly.</summary>
    internal static class ListsTour
    {
        private const string Title = "Lists";
        // the list that comes with the model; the person makes the other one
        private const string Finished = "Finished List", Rule = "prio >= 5";

        internal static readonly Tour Tour = new Tour
        {
            Id = "Lists",
            Title = Title,
            Learn = "Let machines choose their work from a shared list, and feed an assembly from another.",
            Level = Tour.Difficulty.Intermediate,
            Minutes = 10,
            Model = "Lists",
            Lay = Lay,
            Steps = MakeSteps(),
            About = "Two buffers offer their parts to a list, and two machines choose from it: the urgent first, and Machine 2 only those. Another list feeds the Assembly. Press Play to watch who takes what.",
            EndTitle = "Who takes what, decided in one place",
            EndText = "The urgent parts hardly wait, although they share a machine with the others: the list chooses, not the connections. To add a machine, connect it to the list and nothing else changes.\n\n" +
                      "Lists also dispatch vehicles and people.",
            EndOffer = "See the other tutorials",
        };

        [MenuItem(GuidedTour.Menu + Title, true)] private static bool InMenu() => GuidedTour.InMenu(Tour);
        [MenuItem(GuidedTour.Menu + Title, priority = GuidedTour.MenuAt + 5)] private static void Start() => GuidedTour.Start(Tour);

        private static void Lay()
        {
            Chain(LaySource("Normal Parts", -13, 2, 6, "prio = 1"), Lay<UnityQueue>("Queue", "Normal Buffer", -8, 2));
            Chain(LaySource("Urgent Parts", -13, -2, 12, "prio = 5"), Lay<UnityQueue>("Queue", "Urgent Buffer", -8, -2));
            var finished = Lay<UnityQueue>("Queue", "Finished Parts", 5, 0);
            Chain(LayMachine("Machine 1", 0, 2, 5), finished);
            Chain(LayMachine("Machine 2", 0, -2, 5), finished);

            var assembly = Lay<UnityCombiner>("Combiner", "Assembly", 12, 0);
            assembly.delayStrategy.strategyType = RandomProcessType.Constant;
            assembly.delayStrategy.constantValue = 3;
            Chain(LaySource("Bases", 12, 4, 5), assembly, Lay<UnitySink>("Sink", "Exit", 16, 0));

            var list = Lay<UnitySimList>("List", Finished, 8, 0);
            Join(finished, list, ConnectionKind.PushList);
            RunFor(3600);
        }

        private static UnitySimList Work => UnityCompat.FindAll<UnitySimList>().Where(l => l.name != Finished).OrderBy(l => l.transform.GetSiblingIndex()).FirstOrDefault();
        private static SElement Element(string name) => The<SElement>(name);
        private static bool Pushes(string buffer) => Work != null && Element(buffer) is SElement e && e.PushList == Work;
        private static bool Pulls(string machine) => Work != null && Element(machine) is SElement e && e.PullList == Work;
        private static bool HasPrio => Work != null && Work.fields.Any(f => f != null && f.name == "prio" && f.kind == ListFieldKind.Label);
        private static bool OnlyUrgent => Element("Machine 2") is SElement m && m.pullQuery.conditions.Any(c => c.field == "prio" && c.op == ListOp.GreaterOrEqual && c.value?.Trim() == "5");
        private static bool Feeds => The<UnitySimList>(Finished) is UnitySimList list && The<UnityCombiner>("Assembly") is UnityCombiner a && a.listInputs.Any(i => i.input == 1 && i.list == list);

        private static Tour.Step[] MakeSteps() => new[]
        {
            new Tour.Step
            {
                Name = "A list for the work",
                Text = "The buffers and the machines are not connected: a list will bring them together. In the Library (Build), under Tools, drag List into the scene, between the buffers and the machines.",
                Enter = SimuLeanWindow.ShowLists,
                Parts = () => new[] { ("A second List: " + Finished + " was there", Work != null) },
                Marks = () => InPage("Library", "List"),
                Help = () => { if (Work == null) SimuLeanWindow.PlaceFromLibrary("List", new Vector3(-4, 0, 0)); },
            },
            new Tour.Step
            {
                Name = "The buffers offer their parts",
                Text = "Press Connect in the bar of the scene (Shift+C) and drag from each buffer to the new List. The parts stay where they are; the list knows them all.",
                Parts = () => { bool n = Pushes("Normal Buffer"), u = Pushes("Urgent Buffer"); return new[] { ("Normal Buffer → List", n), ("Urgent Buffer → List", u) }; },
                Marks = () => ConnectMark(false),
                Help = () => { foreach (string b in new[] { "Normal Buffer", "Urgent Buffer" }) Join(Element(b), Work, ConnectionKind.PushList); },
            },
            new Tour.Step
            {
                Name = "The machines take them",
                Text = "Now from the List to each machine: when one is free, it takes a part from the list, whichever buffer that is in.",
                Parts = () => { bool one = Pulls("Machine 1"), two = Pulls("Machine 2"); return new[] { ("List → Machine 1", one), ("List → Machine 2", two), ConnectLeft(one && two) }; },
                Marks = () => ConnectMark(Pulls("Machine 1") && Pulls("Machine 2")),
                Help = () => { foreach (string m in new[] { "Machine 1", "Machine 2" }) Join(Work, Element(m), ConnectionKind.PullList); LeaveConnect(); },
            },
            new Tour.Step
            {
                Name = "The urgent first",
                Text = "The parts bring a label, prio: 5 if urgent, 1 if not. Click the List, unfold Fields, press + and name it prio. Then choose it in Default Order By, with Highest First.",
                Enter = () => Unfold(Work),
                Parts = () => new[] { ("A field: prio", HasPrio), ("Default Order By: prio, Highest First", Work != null && Work.defaultOrderBy == "prio" && Work.defaultDescending) },
                Marks = () => Left(("Fields", HasPrio), ("Default Order By", HasPrio && Work.defaultOrderBy == "prio" && Work.defaultDescending)),
                Pick = () => new[] { Work },
                Help = () => Edit(Work, l =>
                {
                    l.fields.RemoveAll(f => f == null || string.IsNullOrWhiteSpace(f.name) || f.name == "prio");
                    l.fields.Add(new ListFieldSpec("prio", ListFieldKind.Label));
                    l.defaultOrderBy = "prio";
                    l.defaultDescending = true;
                }),
            },
            new Tour.Step
            {
                Name = "A machine that is choosy",
                Text = "Keep Machine 2 for the urgent. Click it, unfold Flow and, in Pull Query, press + condition and set the one below. Machine 1 goes on taking any.",
                Enter = () => Unfold(Element("Machine 2")),
                Parts = () => new[] { ("Machine 2 takes: " + Rule, OnlyUrgent) },
                Marks = () => new[] { "UnityMultiServer.Flow", "Pull Query" },
                Pick = () => new[] { Element("Machine 2") },
                Help = () => Edit(Element("Machine 2"), m => { m.pullQuery.conditions.Clear(); m.pullQuery.conditions.Add(new ListCondition("prio", ListOp.GreaterOrEqual, "5")); }),
            },
            new Tour.Step
            {
                Name = "A list that feeds an assembly",
                Text = "The Assembly puts 2 finished parts on each base. With Connect, drag from the Finished List to the Assembly and choose component input 1.",
                Parts = () => new[] { (Finished + " → Assembly, component input 1", Feeds), ConnectLeft(Feeds) },
                Marks = () => ConnectMark(Feeds),
                Help = () =>
                {
                    var assembly = The<UnityCombiner>("Assembly");
                    if (!Feeds) Edit(assembly, a => { a.listInputs.RemoveAll(i => i.input == 1); a.listInputs.Add(new UnityCombiner.ListInput { input = 1, list = The<UnitySimList>(Finished) }); });
                    LeaveConnect();
                },
            },
            Save("Ctrl+S saves the model with its lists."),
            Watch("Watch who takes what", "Press Play ▶, at the top of Unity. One of the two machines stands idle at times, although there are parts waiting. Which one, and why? The bar at the top sets the speed.", 60,
                  "Machine 2: it takes only the urgent parts, and waits for the next one."),
            Run("Who waits", "Click SimClock in the Hierarchy, press Run Headless and open the Results tab. Compare the average stay in the Urgent Buffer and in the Normal Buffer.",
                () => Say("{0} " + SimuLeanGUI.TimeUnit + " in the Urgent Buffer, {1} in the Normal Buffer.", ("Urgent Buffer", ResultMetrics.StayAvg), ("Normal Buffer", ResultMetrics.StayAvg))),
        };
    }
}
