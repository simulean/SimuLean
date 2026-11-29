using System.Linq;
using NUnit.Framework;
using SimuLean.Results;
using SimuLean.Results.Live;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The runtime HUD's tree (UI Toolkit, no GPU needed): panels present, rows bounded by the profile, the
    /// likely bottleneck marked, presets and theme applied, for a small and a large model.</summary>
    public class SimHudTests
    {
        private GameObject host;

        [TearDown]
        public void TearDown()
        {
            if (host != null) Object.DestroyImmediate(host);
            if (window == null) return;
            if (NoGraphics) UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;   // closing logs it too
            window.Close();
        }

        private UnityEditor.EditorWindow window;

        // a batch run without a graphics device (-nographics) logs that it cannot show or close a window, which says
        // nothing about the HUD
        private static bool NoGraphics => SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null;

        private SimHud NewHud()
        {
            host = new GameObject("hud test");
            return host.AddComponent<SimHud>();
        }

        // a model of n stations with falling activity, n / 2 buffers and a KPI with a target
        private static RunResults Model(int n)
        {
            var r = new RunResults();
            r.Info.EndTime = 3600;
            var model = r.Add(new ResultObject(ResultScope.Model, "model", "model", "Model"));
            model.Set(ResultMetrics.Kpi("throughput"), 52);
            for (int i = 0; i < n; i++)
            {
                double busy = 0.95 - 0.8 * i / n;
                var o = r.Add(new ResultObject(ResultScope.Element, "s" + i, "Station " + i, "Server"));
                o.Set(ResultMetrics.Utilization, busy);
                o.Set(ResultMetrics.State("PROCESSING"), busy);
                o.Set(ResultMetrics.State("IDLE"), 1 - busy);
            }
            for (int i = 0; i < n / 2; i++)
            {
                var q = r.Add(new ResultObject(ResultScope.Element, "q" + i, "Buffer " + i, "ItemsQueue"));
                q.Set(ResultMetrics.Content, i % 7);
                q.Set(ResultMetrics.ContentMax, 8);
            }
            return r;
        }

        private static int Rows(VisualElement panel) => panel.Query(className: "sl-row").ToList().Count;

        [TestCase(5)]
        [TestCase(100)]
        public void TheStandardHudShowsItsPanelsWithBoundedRows(int stations)
        {
            var hud = NewHud();
            var root = hud.BuildInto(new VisualElement());
            var displays = new[] { KpiDisplay.Parse("throughput: label=\"Jobs per hour\" unit=/h format=N1 target=55 warn=50") };
            hud.Show(LiveSummary.From(Model(stations), displays, new HudQuery { TopStations = hud.profile.topStations, TopQueues = hud.profile.topQueues }));

            foreach (string panel in new[] { "topbar", "kpis", "flow", "queues", "legend" })
                Assert.IsNotNull(root.Q(panel), panel + " panel");
            Assert.AreEqual(System.Math.Min(stations, hud.profile.topStations), Rows(root.Q("flow")), "flow rows: the top N");
            Assert.AreEqual(System.Math.Min(stations / 2, hud.profile.topQueues), Rows(root.Q("queues")), "queue rows: the top N");
            var tile = root.Q("kpis").Q(className: "sl-tile");
            Assert.IsNotNull(tile, "a KPI tile");
            Assert.IsTrue(tile.Query<Label>().ToList().Any(l => l.text == "Jobs per hour"), "the tile's label");
            Assert.IsTrue(tile.Query<Label>().ToList().Any(l => l.text.Contains("Near target")), "its status against the target");
            Assert.IsNotNull(root.Q("flow").Q(className: "sl-bn"), "the likely bottleneck marked");
            Assert.IsTrue(root.Q("flow").Query<Label>().ToList().Any(l => l.text.StartsWith("Likely bottleneck: Station 0")), "and explained");
        }

        [Test]
        public void ARefreshUpdatesThePanelsInPlace()
        {
            var hud = NewHud();
            var root = hud.BuildInto(new VisualElement());
            var displays = new[] { KpiDisplay.Parse("throughput: label=\"Jobs per hour\" unit=/h format=N1 target=55 warn=50") };
            var query = new HudQuery { TopStations = hud.profile.topStations, TopQueues = hud.profile.topQueues };
            var first = Model(12);
            hud.Show(LiveSummary.From(first, displays, query));
            var rows = root.Q("flow").Query(className: "sl-row").ToList();
            var tile = root.Q("kpis").Q(className: "sl-tile");
            var queueRows = root.Q("queues").Query(className: "sl-row").ToList();

            var second = Model(12);
            second.Find(ResultScope.Model, "model").Set(ResultMetrics.Kpi("throughput"), 57);
            foreach (var o in second.Objects) if (o.Scope == ResultScope.Element && o.Type == "Server") o.Set(ResultMetrics.Utilization, 0.5);
            hud.Show(LiveSummary.From(second, displays, query));

            var after = root.Q("flow").Query(className: "sl-row").ToList();
            Assert.AreEqual(rows.Count, after.Count, "as many station rows");
            for (int i = 0; i < rows.Count; i++) Assert.AreSame(rows[i], after[i], $"station row {i}: the same element, updated");
            Assert.AreSame(tile, root.Q("kpis").Q(className: "sl-tile"), "the KPI tile kept");
            Assert.IsTrue(tile.Query<Label>().ToList().Any(l => l.text == "57.0"), "with its new value");
            Assert.IsTrue(tile.Query<Label>().ToList().Any(l => l.text.Contains("On target")), "and status");
            Assert.IsTrue(after.All(r => r.Query<Label>().ToList().Any(l => l.text == "50 %")), "every station row shows its new utilisation");
            CollectionAssert.AreEqual(queueRows, root.Q("queues").Query(className: "sl-row").ToList(), "the queue rows kept");

            hud.Show(LiveSummary.From(Model(4), displays, query));
            Assert.AreEqual(4, Rows(root.Q("flow")), "fewer stations: the rows past them removed");
            Assert.AreSame(rows[0], root.Q("flow").Q(className: "sl-row"), "the first row still the same element");
        }

        [Test]
        public void TeamsAndDowntimeShowWhenTheModelHasThemWithTheStopsInProgress()
        {
            var hud = NewHud();
            var root = hud.BuildInto(new VisualElement());
            var r = Model(5);
            var team = r.Add(new ResultObject(ResultScope.Team, "ops", "Ops", "Team"));
            team.Set(ResultMetrics.Members, 2);
            team.Set(ResultMetrics.Utilization, 0.6);
            r.Add(new ResultObject(ResultScope.Resource, "a", "a", "Resource", "Ops"));
            r.Add(new ResultObject(ResultScope.Resource, "b", "b", "Resource", "Ops"));
            var d = r.Add(new ResultObject(ResultScope.Downtime, "fail", "fail", "MtbfMttr", "Station 1"));
            d.Set(ResultMetrics.Stops, 3);
            d.Set(ResultMetrics.DowntimeTotal, 600);
            var now = new NowState(3600);
            now.SetResource("a", "PROCESSING", 3000);
            now.SetResource("b", "IDLE", 3500);
            now.SetTeam("Ops", 1, 1, 4);
            now.SetElement("Station 1", "BREAKDOWN", 3300);
            r.Now = now;
            hud.Show(LiveSummary.From(r));
            Assert.AreEqual(DisplayStyle.Flex, root.Q("teams").style.display.value, "the teams panel shows");
            Assert.AreEqual(1, Rows(root.Q("teams")), "one team row");
            Assert.IsTrue(root.Q("teams").Query<Label>().ToList().Any(l => l.text == "4 req"), "requests waiting now");
            Assert.AreEqual(DisplayStyle.Flex, root.Q("downtime").style.display.value, "the downtime panel shows");
            var stop = root.Q("downtime").Q(className: "sl-stop");
            Assert.IsNotNull(stop, "the stop in progress");
            Assert.IsTrue(stop.Query<Label>().ToList().Any(l => l.text == "Station 1"), "names the element");
            Assert.IsTrue(stop.Query<Label>().ToList().Any(l => l.text == "for 5 min"), "and how long it has been down");

            hud.Show(LiveSummary.From(Model(5)));
            Assert.AreEqual(DisplayStyle.None, root.Q("teams").style.display.value, "no teams: no panel");
            Assert.AreEqual(DisplayStyle.None, root.Q("downtime").style.display.value, "no downtimes: no panel");
        }

        [Test]
        public void TheMinimalPresetHidesTheRailAndTheLightThemeSwapsTheWordmark()
        {
            var hud = NewHud();
            var root = hud.BuildInto(new VisualElement());
            hud.profile.Apply(HudPreset.Minimal);
            Assert.IsFalse(hud.profile.teams || hud.profile.downtime, "Minimal has no teams or downtime");
            hud.profile.theme = HudTheme.Light;
            hud.ApplyProfile();
            Assert.AreEqual(DisplayStyle.None, root.Q("flow").style.display.value, "flow hidden");
            Assert.AreEqual(DisplayStyle.None, root.Q("queues").style.display.value, "queues hidden");
            Assert.AreEqual(DisplayStyle.Flex, root.Q("kpis").style.display.value, "the KPI strip stays");
            var wordmark = root.Q<Image>(className: "sl-wordmark");
            Assert.IsNotNull(wordmark.image, "the wordmark texture is in Resources");
            // the wordmark for a light background, or the icon on a narrow screen (never both)
            string expected = Screen.width < SimHud.CompactLogoWidth ? UiTokens.Icon.File : UiTokens.WordmarkLight.File;
            Assert.AreEqual(expected, wordmark.image.name, "the logo for this screen and theme");
        }

        [Test]
        public void TheRunSettingsSetTheRunLengthAndWarmUpInTheChosenUnit()
        {
            var hud = NewHud();
            var clock = host.AddComponent<UnitySimClock>();
            clock.TimeUnitSeconds = 1;
            clock.MaxTime = 9 * 3600;
            clock.WarmupTime = 3600;
            hud.simClock = clock;
            // in a panel (an editor window), so clicks are dispatched as in Play
            if (NoGraphics) UnityEngine.TestTools.LogAssert.ignoreFailingMessages = true;
            window = UnityEditor.EditorWindow.CreateInstance<UnityEditor.EditorWindow>();
            window.Show();
            var root = hud.BuildInto(window.rootVisualElement);
            hud.OpenRunSettings();
            var menu = root.Q("menu");
            Assert.AreEqual(DisplayStyle.Flex, menu.style.display.value, "the menu opens");
            var fields = menu.Query<TextField>().ToList();
            Assert.AreEqual(2, fields.Count, "run length and warm-up");
            Assert.AreEqual("9", fields[0].value, "9 h shown in hours");
            Assert.AreEqual("1", fields[1].value, "1 h warm-up");
            Assert.IsNotNull(menu.Query<Slider>().First(), "the speed slider");

            fields[0].value = "2";
            Click(menu.Query<Label>().ToList().First(l => l.text == "d"));   // the run length's unit
            Click(menu.Query<Label>().ToList().First(l => l.text == "Apply"));
            Assert.AreEqual(2 * 86400, clock.MaxTime, 1e-9, "2 d in model seconds");

            clock.TimeUnitSeconds = 60;   // a model in minutes: the same 2 d is 2880 units
            hud.OpenRunSettings(); hud.OpenRunSettings();   // closes and opens it again
            var f = root.Q("menu").Query<TextField>().ToList();
            f[1].value = "30";
            Click(root.Q("menu").Query<Label>().ToList().Where(l => l.text == "min").ElementAt(1));
            Click(root.Q("menu").Query<Label>().ToList().Where(l => l.text == "Apply").ElementAt(1));
            Assert.AreEqual(30, clock.WarmupTime, 1e-9, "30 min of warm-up = 30 model minutes");
        }

        [Test]
        public void TheRightSideHoldsOneMenuOrTheHelpAtATime()
        {
            var hud = NewHud();
            var clock = host.AddComponent<UnitySimClock>();
            hud.simClock = clock;
            var root = hud.BuildInto(new VisualElement());
            hud.ClosePopover();
            Assert.IsFalse(hud.PopoverIsOpen, "nothing open");
            hud.OpenRunSettings();
            Assert.IsTrue(hud.PopoverIsOpen, "the run settings open");
            Assert.AreEqual(DisplayStyle.None, root.Q("help").style.display.value, "the help is closed by a menu");
            hud.ClosePopover();
            Assert.AreEqual(DisplayStyle.None, root.Q("menu").style.display.value, "closed");
            Assert.IsFalse(hud.PopoverIsOpen);
        }

        [Test]
        public void TheDataWorkspaceHidesTheLivePanelsAndListsTheTables()
        {
            var hud = NewHud();
            var root = hud.BuildInto(new VisualElement());
            hud.Show(LiveSummary.From(Model(5)));
            hud.ShowWorkspace(HudWorkspace.Data);
            Assert.AreEqual(HudWorkspace.Data, hud.Workspace);
            Assert.AreEqual(DisplayStyle.Flex, root.Q("data").style.display.value, "the Data workspace shows");
            Assert.AreEqual(DisplayStyle.None, root.Q("kpis").style.display.value, "the KPI strip is hidden");
            Assert.AreEqual(DisplayStyle.None, root.Q("rail").style.display.value, "the rail is hidden");
            Assert.AreEqual(DisplayStyle.None, root.Q("legend").style.display.value, "the legend is hidden");
            Assert.IsNotNull(root.Q("data-sources"), "the sources");
            Assert.IsNotNull(root.Q("data-export"), "the exports");
            hud.ShowWorkspace(HudWorkspace.Run);
            Assert.AreEqual(DisplayStyle.None, root.Q("data").style.display.value, "back to Run");
            Assert.AreEqual(DisplayStyle.Flex, root.Q("kpis").style.display.value, "the KPI strip is back");
        }

        [Test]
        public void LiveValuesFillLabelsAndCaptionsFromTheLastCapture()
        {
            var r = Model(5);
            var now = new NowState(3600);
            now.SetElement("Station 0", "PROCESSING", 0);
            r.Now = now;
            try
            {
                LiveValues.Publish(r);
                Assert.AreEqual("95 %", LiveValues.Value("util", null, "Station 0"), "an element's utilisation (its own, no argument)");
                Assert.AreEqual("Processing", LiveValues.Value("state", "Station 0"), "a state now");
                Assert.AreEqual("52", LiveValues.Value("kpi", "throughput"), "a KPI");
                Assert.AreEqual("1", LiveValues.Value("content", "Buffer 1"), "a content");
                Assert.AreEqual("Busy 95 % · 52 jobs/h", LiveValues.Fill("Busy {util} · {kpi:throughput} jobs/h", "Station 0"), "a template");
                Assert.AreEqual("{n} left as written", LiveValues.Fill("{n} left as written"), "other placeholders are kept");
                LiveValues.Clear();
                Assert.AreEqual("–", LiveValues.Value("kpi", "throughput"), "nothing captured: a dash");
            }
            finally { LiveValues.Clear(); }
        }

        [Test]
        public void TheModelKindIsReadFromTheModelAndLaysThePanelsOut()
        {
            var factory = Model(5);
            Assert.AreEqual(HudKind.Manufacturing, SimHud.Detect(LiveSummary.From(factory), factory), "stations in a flow");
            var clinic = Model(1);
            clinic.Add(new ResultObject(ResultScope.Element, "agenda", "Agenda", "Agenda"));
            Assert.AreEqual(HudKind.Service, SimHud.Detect(LiveSummary.From(clinic), clinic), "an agenda: service");
            var empty = new RunResults();
            empty.Add(new ResultObject(ResultScope.Model, "model", "model", "Model"));
            Assert.AreEqual(HudKind.Basic, SimHud.Detect(LiveSummary.From(empty), empty), "nothing to rank: basic");

            var hud = NewHud();
            var root = hud.BuildInto(new VisualElement());
            hud.profile.kind = HudKind.Service;
            hud.Show(LiveSummary.From(factory));
            Assert.AreEqual(HudKind.Service, hud.EffectiveKind);
            Assert.IsFalse(hud.ShowsBottleneck, "no bottleneck mark in a service model (Auto)");
            Assert.IsNull(root.Q("flow").Q(className: "sl-bn"), "no bottleneck badge");
            var rail = root.Q<ScrollView>("rail");
            Assert.AreEqual("queues", rail.contentContainer[0].name, "queues first in a service model");
            hud.profile.bottleneck = HudBottleneck.On;
            hud.Show(LiveSummary.From(factory));
            Assert.IsNotNull(root.Q("flow").Q(className: "sl-bn"), "the mark switched on by hand");
            hud.profile.kind = HudKind.Basic;
            hud.Show(LiveSummary.From(factory));
            Assert.AreEqual(DisplayStyle.None, rail.style.display.value, "Basic: no rail");
        }

        // a click as the panel would send it
        private static void Click(VisualElement e)
        {
            using (var ev = ClickEvent.GetPooled())
            {
                ev.target = e;
                e.SendEvent(ev);
            }
        }

        [Test]
        public void BeforeARunThePanelsSayWhatTheyWillShow()
        {
            var hud = NewHud();
            var root = hud.BuildInto(new VisualElement());
            Assert.AreEqual(0, Rows(root.Q("flow")));
            Assert.IsTrue(root.Q("flow").Query<Label>().ToList().Any(l => l.text.StartsWith("Run the model")), "an empty flow panel explains itself");
            Assert.Greater(root.Q("legend").Query(className: "sl-legend__key").ToList().Count, 3, "the legend lists the core states");
        }
    }
}
