using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using SimuLean.Resources;
using SimuLean.Results;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>What the runtime HUD's drawer shows of a run of a scene, and how the command answers it: a team stays open,
    /// the words are the Library's and the scene's, the times are in the clock's unit, and a sink shows only what it measures.</summary>
    public class InspectorDrawerTests : SceneTestFixture
    {
        private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

        private UnityResourceTeam team;
        private UnityQueue queue;
        private UnityMultiServer server;
        private UnitySink sink;

        private static RandomProcessConfig Constant(float x) => new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = x };

        // a source, a queue, a station fed by a crew of two and a sink; run to a time by the clock the inspector reads
        private (ElementInspector inspector, SimClock clock) Run(double until, float process = 1f)
        {
            team = Test.Make<UnityResourceTeam>("Crew");
            team.travel = TeamTravel.Abstract;
            team.AddMembers(2);
            var source = Test.Make<UnitySource>("Src");
            source.mode = SourceMode.InterArrival;
            source.interArrivalDistribution = Constant(2f);
            queue = Test.Make<UnityQueue>("Q");
            queue.capacity = 1000;
            server = Test.Make<UnityMultiServer>("Server");
            server.capacity = 1;
            server.delayStrategy = Constant(process);
            sink = Test.Make<UnitySink>("Out");
            source.nextElements = new List<SElement> { queue };
            queue.nextElements = new List<SElement> { server };
            server.nextElements = new List<SElement> { sink };
            queue.transportBy = new TransportResourceUse { team = team, travelTime = Constant(0.5f) };

            var sim = Test.Make<UnitySimClock>("Clock");
            var inspector = Test.Make<ElementInspector>("Inspector");
            inspector.simClock = sim;
            sim.clock = Build(until);
            return (inspector, sim.clock);
        }

        private SimClock Build(double until)
        {
            var clock = new SimClock(1);
            SceneModelBuilder.Build(clock, new List<SElement>(), Test.Root).StartModel();
            clock.AdvanceClock(until);
            return clock;
        }

        private static void Frame(ElementInspector inspector) => typeof(ElementInspector).GetMethod("LateUpdate", Flags).Invoke(inspector, null);

        private static InspectorRow Row(InspectorView view, string label) => view.Kpis.FirstOrDefault(r => !r.Header && r.Label == label);

        [Test]
        public void ATeamStaysOpenWhileItsRunLasts()
        {
            var (inspector, _) = Run(20);
            inspector.ShowTeam("Crew");
            Frame(inspector);
            Assert.AreEqual("Crew", inspector.CurrentTeam, "a frame later it is open still");
            Assert.AreEqual("Crew", inspector.View.Title);
            Assert.IsNotNull(Row(inspector.View, "Busy"), "with its figures");

            var hud = Test.Make<SimHud>("Hud");
            hud.simClock = inspector.simClock;
            var members = (IReadOnlyList<TaskExecutor>)typeof(SimHud).GetMethod("TeamMembers", Flags).Invoke(hud, new object[] { "Crew" });
            Assert.AreEqual(2, members.Count, "its row lists its members");

            inspector.simClock.clock = new SimClock(1);   // a run without that team
            inspector.Refresh();
            Assert.IsFalse(inspector.IsOpen, "a team the run does not have closes the drawer");
        }

        [Test]
        public void TheDrawersRowsAndTabsAreAnsweredAsText()
        {
            var (inspector, _) = Run(20);
            Assert.IsNull(SimuLeanHudInteractCommands.DrawerRows(inspector), "closed: nothing");
            Assert.Throws<InvalidOperationException>(() => SimuLeanHudInteractCommands.SelectTab(inspector, "detail"), "no tab to open");

            inspector.Show(server.GetElement(), server.gameObject);
            var kpis = SimuLeanHudInteractCommands.DrawerRows(inspector);   // no frame has passed since the selection
            Assert.AreEqual("Server", kpis["title"]);
            Assert.AreEqual("kpis", kpis["tab"]);
            Assert.IsTrue(Rows(kpis).Any(r => r.TryGetValue("label", out var l) && (string)l == "Input"));
            Assert.IsTrue(Rows(kpis).Any(r => r.TryGetValue("section", out var s) && (string)s == "Totals"));

            SimuLeanHudInteractCommands.SelectTab(inspector, "Detail");
            var detail = SimuLeanHudInteractCommands.DrawerRows(inspector);
            Assert.AreEqual("detail", detail["tab"]);
            Assert.IsTrue(Rows(detail).Any(r => r.TryGetValue("label", out var l) && (string)l == "Capacity"));
            SimuLeanHudInteractCommands.SelectTab(inspector, "charts");
            Assert.Greater(((List<object>)SimuLeanHudInteractCommands.DrawerRows(inspector)["charts"]).Count, 0, "a chart by its title");
            StringAssert.Contains("kpis, charts or detail", Assert.Throws<ArgumentException>(() => SimuLeanHudInteractCommands.SelectTab(inspector, "history")).Message);

            inspector.ShowTeam("Crew");
            Assert.AreEqual("Crew", SimuLeanHudInteractCommands.DrawerRows(inspector)["title"]);
            Assert.Throws<ArgumentException>(() => SimuLeanHudInteractCommands.SelectTab(inspector, "charts"), "a team has no charts");
        }

        private static IEnumerable<Dictionary<string, object>> Rows(Dictionary<string, object> answer)
            => ((List<object>)answer["rows"]).Cast<Dictionary<string, object>>();

        [Test]
        public void ASinkShowsWhatItReceivedAndItsTimeInSystemOnly()
        {
            var (_, clock) = Run(50);
            var c = new ElementInspectorContext { Clock = clock, Owner = sink.gameObject, Now = 50 };
            var view = ElementInspectorReport.Build(sink.GetElement(), c, true);
            Assert.IsNull(view.StateText, "no state: it would be processing for ever");
            foreach (string label in new[] { "State", "Content", "Content avg (time-weighted)", "Utilisation" })
                Assert.IsNull(Row(view, label), label);
            Assert.IsFalse(view.Kpis.Any(r => r.Header && r.Label == "Time per state"));
            Assert.AreEqual(0, view.Charts.Count);
            Assert.IsNotNull(Row(view, "Input"));
            Assert.IsTrue(ElementMetrics.TryRead(sink.GetElement(), ResultMetrics.TisAvg, out double tis));
            Assert.AreEqual(c.Duration(tis), Row(view, "Time in system avg").Value, "the figure of the results");

            var station = ElementInspectorReport.Build(server.GetElement(), new ElementInspectorContext { Clock = clock, Owner = server.gameObject, Now = 50 }, false);
            foreach (string label in new[] { "State", "Content", "Content avg (time-weighted)", "Utilisation" })
                Assert.IsNotNull(Row(station, label), "a station keeps its " + label);
            Assert.IsNotNull(station.StateText);
        }

        [Test]
        public void ASinkThatStoppedShowsForHowLongOfEachKind()
        {
            var (_, clock) = Run(10);
            var element = sink.GetElement();
            var stop = element.Stop(new StopRequest(ElementState.BREAKDOWN));
            clock.AdvanceClock(14);
            element.Resume(stop);
            clock.AdvanceClock(50);
            var c = new ElementInspectorContext { Clock = clock, Owner = sink.gameObject, Now = 50 };
            var view = ElementInspectorReport.Build(element, c, true);
            Assert.AreEqual("1", Row(view, "Stops").Value);
            Assert.IsTrue(view.Kpis.Any(r => r.Header && r.Label == "Time stopped"));
            Assert.AreEqual(c.Duration(4), Row(view, InspectorPalette.StateText(ElementState.BREAKDOWN.Name)).Note);
            Assert.IsNull(Row(view, InspectorPalette.StateText(ElementState.PROCESSING.Name)), "not the time it was not stopped");
        }

        [Test]
        public void TimesWithoutAStartDateAreInTheClocksUnit()
        {
            var clock = new SimClock(1);
            var c = new ElementInspectorContext { Clock = clock, Now = 10 };
            Assert.AreEqual("3.00 s", c.Duration(3));
            clock.Context.Calendar = SimCalendar.Undated(60);
            Assert.AreEqual("3.00 min", c.Duration(3));
            Assert.AreEqual("10 min", c.Instant(10));
            Assert.AreEqual("0.500 / min", c.Rate(5));
            clock.Context.Calendar = new SimCalendar(new DateTime(2026, 1, 5), 60);
            Assert.AreEqual("3.0 min", c.Duration(3), "with a start date: as before");
            Assert.AreEqual("30.0 / h", c.Rate(5));
        }

        [Test]
        public void AnElementIsCalledAsInTheLibraryAndAMemberByItsTeam()
        {
            var (_, clock) = Run(2);
            var station = ElementInspectorReport.Build(server.GetElement(), new ElementInspectorContext { Clock = clock, Owner = server.gameObject }, false);
            var library = (SimuLeanElementAttribute)Attribute.GetCustomAttribute(typeof(UnityMultiServer), typeof(SimuLeanElementAttribute));
            Assert.AreEqual(library.DisplayName, station.Subtitle);

            var members = clock.Context.FindTeam("Crew").Members;
            double t = 2;
            while (members.All(m => m.Carried.Count == 0) && t < 20) clock.AdvanceClock(t += 0.1);
            var carrier = members.First(m => m.Carried.Count > 0);
            var item = carrier.Carried[0];
            var c = new ElementInspectorContext { Clock = clock, Now = t };
            var view = ElementInspectorReport.Build(carrier, c, false);
            Assert.AreEqual("Member of Crew", view.Subtitle);
            Assert.AreEqual("1 load", Row(view, "Carrying").Value);
            Assert.AreEqual(ItemInspectorReport.Title(item), Row(view, "Carrying").Note, "which one");
            Assert.AreEqual("Member of Crew", Row(ItemInspectorReport.Build(item, c), "Carried by").Note);

            var bare = new ItemsQueue(10, "Bare", clock);
            Assert.AreEqual("ItemsQueue", ElementInspectorReport.Build(bare, new ElementInspectorContext { Clock = clock }, false).Subtitle, "no Library entry: the engine's type");
        }

        [Test]
        public void AnItemThatWaitsSaysWhereAndItsCopiedVisualIsNotNamedAClone()
        {
            var (_, clock) = Run(20, process: 9f);
            var item = queue.GetElement().StatsCollector.ItemsInside.Last();   // the last to arrive: nobody has come for it
            var visual = new GameObject("Box(Clone)");
            visual.transform.SetParent(Test.Root.transform);   // under no element
            var view = ItemInspectorReport.Build(item, new ElementInspectorContext { Clock = clock, Owner = visual, Now = 20 });
            Assert.AreEqual("In Q", view.StateText);
            Assert.AreEqual("Q", Row(view, "Where").Value);
            Assert.AreEqual("Item · Box", view.Subtitle);

            var gone = new Item(0);
            gone.SetId("Part", 99, 0);
            Assert.AreEqual("Moving", ItemInspectorReport.Build(gone, new ElementInspectorContext { Clock = clock, Now = 20 }).StateText, "in no element: on its way");
        }

        [Test]
        public void AnItemThatIsInSeveralRecordsIsWhereItWentLast()
        {
            var mains = Test.Make<UnityQueue>("Trays");
            var parts = Test.Make<UnityQueue>("Bags");
            var pack = Test.Make<UnityCombiner>("Pack");
            pack.requirements = new[] { 1 };
            pack.delayStrategy = Constant(1);
            pack.inputOrder = new List<SElement> { mains, parts };
            var belt = Test.Make<UnityQueue>("Belt");
            mains.nextElements = new List<SElement> { pack };
            parts.nextElements = new List<SElement> { pack };
            pack.nextElements = new List<SElement> { belt };
            var clock = Build(0);
            var elements = clock.Context.Elements.ToList();
            var input = elements.OfType<CombinerInput>().Single();
            var item = new Item(0);
            item.SetId("Bag", 7, 0);
            string Where(IEnumerable<Element> among) => ItemInspectorReport.HolderOf(item, among)?.Name;
            input.StatsCollector.OnEntry(item);   // it never leaves this record: it goes on inside the tray
            Assert.AreEqual("Pack", Where(elements), "the element, not the name of its input");
            Assert.AreEqual("Pack", Row(ItemInspectorReport.Build(item, new ElementInspectorContext { Clock = clock }), "Where").Value);
            belt.GetElement().StatsCollector.OnEntry(item);
            Assert.AreEqual("Belt", Where(elements), "in the same instant");
            belt.GetElement().StatsCollector.OnExit(item);
            clock.AdvanceClock(5);
            belt.GetElement().StatsCollector.OnEntry(item);
            Assert.AreEqual("Belt", Where(elements));
            Assert.AreEqual("Belt", Where(Enumerable.Reverse(elements)), "whatever the order of the elements");
        }

        [Test]
        public void ASortersPartIsShownUnderTheSortersName()
        {
            var sorter = Test.Make<UnityCrossBeltSorter>("Loop");
            var exit = Test.Make<UnitySink>("Exit");
            sorter.nextElements = new List<SElement> { exit };
            sorter.rejectTo = exit;
            var buffer = Test.Make<UnityQueue>("Buffer");
            var clock = new SimClock(1);
            SceneModelBuilder.Build(clock, new List<SElement>(), Test.Root).StartModel();
            var part = sorter.PartAt(sorter.gameObject);
            Assert.AreNotEqual("Loop", part.Name);
            var view = ElementInspectorReport.Build(part, new ElementInspectorContext { Clock = clock, Owner = sorter.gameObject }, false);
            Assert.AreEqual("Loop", view.Title);
            StringAssert.EndsWith("its part " + part.Name, view.Subtitle, "the figures are that part's: said");
            // an item on it is on the sorter; in an element of its own name, there
            var item = new Item(0);
            item.SetId("Bag", 7, 0);
            string Where(Element holder)
            {
                holder.StatsCollector.OnEntry(item);
                var row = Row(ItemInspectorReport.Build(item, new ElementInspectorContext { Clock = clock }), "Where");
                holder.StatsCollector.OnExit(item);
                return row.Value;
            }
            Assert.AreEqual("Loop", Where(part));
            Assert.AreEqual("Buffer", Where(buffer.GetElement()));
            // and is found from the sorter's name, on whichever part it is
            var visual = new GameObject("Bag 7");
            item.vItem = visual;
            sorter.Parts.Last().StatsCollector.OnEntry(item);
            Assert.AreSame(visual, SimuLeanHudInteractCommands.SelectionOf("item@Loop"));
        }
    }
}
