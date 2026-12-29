using System.Linq;
using NUnit.Framework;
using SimuLean.Resources;
using SimuLean.Storage;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>What a click in the runtime HUD's view selects (a storage from its cells and its stored loads, a load
    /// itself, an element from its name) and the HUD's layout rules (menu rows reserve their control's height, segmented
    /// controls fit the menu at both densities, the top bar collapses before it overlaps, the heat-map switch only with
    /// traffic) — without rendering.</summary>
    public class HudSelectionTests
    {
        private TestScene scene;
        private GameObject hudHost;

        [SetUp] public void SetUp() => scene = new TestScene("Hud selection");

        [TearDown]
        public void TearDown()
        {
            if (hudHost != null) Object.DestroyImmediate(hudHost);
            scene.Dispose();
        }

        // a storage whose four lanes are nodes elsewhere (a network's cells, 3 m apart), bound to its engine element
        private (UnityStorageSystem view, StorageSystem storage, SimClock clock) CellStorage()
        {
            var cells = new GameObject("Network");
            cells.transform.SetParent(scene.Root.transform);
            var view = scene.Make<UnityStorageSystem>("Pod Storage");
            view.lanes.Clear();
            var clock = new SimClock(1);
            var storage = new StorageSystem("Pod Storage", clock, view);
            for (int i = 0; i < 4; i++)
            {
                var node = new GameObject("C" + i);
                node.transform.SetParent(cells.transform);
                node.transform.position = new Vector3(3f * (i % 2), 0f, 3f * (i / 2));
                view.lanes.Add(new StorageLaneDefinition { laneId = node.name, anchor = node.transform, capacity = 1 });
                storage.AddLane(new StorageLane(node.name, new Coordinate(node.transform.position.x, 0, node.transform.position.z), 1,
                                                AccessDiscipline.Direct, SkuConstraint.Mixed));
            }
            view.Bind(storage);
            storage.Start();
            return (view, storage, clock);
        }

        private static Ray Down(float x, float z) => new Ray(new Vector3(x, 20f, z), Vector3.down);

        [Test]
        public void AClickOnAStorageCellSelectsTheStorage()
        {
            var (view, storage, _) = CellStorage();
            var picked = ElementPicking.PickVolume(Down(3f, 3f), out float d);
            Assert.AreEqual(view.gameObject, picked, "a cell on a node of the network picks its storage");
            Assert.AreEqual(20f - UnityStorageSystem.CellPickHeight, d, 1e-3f, "at the top of the cell's slab: loads and carriers on it are nearer");
            Assert.AreSame(storage, ElementPicking.FindElement(picked, out _), "and resolves to the storage element");
            Assert.IsNull(ElementPicking.PickVolume(Down(1.5f, 1.5f), out _), "between the cells (90 % of their spacing): nothing");
            Assert.IsNull(ElementPicking.PickVolume(Down(30f, 30f), out _), "far away: nothing");
        }

        [Test]
        public void AClickOnAStoredPodSelectsItsStorageThenThePodAndACarriedPodItself()
        {
            var (view, storage, clock) = CellStorage();
            var pod = new Item(0);
            pod.SetId("Pod", 7, 0);
            pod.SetLabelValue("stock_A", 12);
            var podView = new GameObject("Pod 7");
            podView.transform.SetParent(scene.Root.transform);
            var shelf = new GameObject("Shelf");
            shelf.transform.SetParent(podView.transform);
            pod.vItem = podView;
            ItemViews.Remember(pod, podView);
            Assert.IsTrue(storage.Receive(pod), "stored in a lane");
            var elements = clock.Context.Elements;

            var first = ElementInspector.Resolve(shelf, elements);
            Assert.AreSame(storage, first.Element, "a stored pod (a part of its model) selects its storage");
            Assert.AreEqual(view.gameObject, first.Owner);
            Assert.AreEqual(podView, first.ItemVisual, "the pod's visual found from its part");
            var again = ElementInspector.Resolve(shelf, elements, false, storage, first.ItemVisual);
            Assert.AreSame(pod, again.Item, "a second click on it while the storage is shown: the pod");
            Assert.AreSame(pod, ElementInspector.Resolve(shelf, elements, itemFirst: true).Item, "Shift: the pod at once");

            var carried = new Item(0);
            carried.SetId("Pod", 8, 0);
            var carriedView = new GameObject("Pod 8");
            carriedView.transform.SetParent(scene.Root.transform);
            carried.vItem = carriedView;
            ItemViews.Remember(carried, carriedView);
            Assert.AreSame(carried, ElementInspector.Resolve(carriedView, elements).Item, "a pod out of its lane (carried): the pod itself");

            var report = ItemInspectorReport.Build(pod, new ElementInspectorContext { Clock = clock, Owner = podView, Now = 10 });
            Assert.AreEqual("Pod #7", report.Title);
            Assert.AreEqual("Stored", report.StateText);
            Assert.IsTrue(report.Kpis.Any(r => r.Label == "Where" && r.Value == "Pod Storage" && r.Note.Contains("lane C0")), "where it is");
            Assert.IsTrue(report.Kpis.Any(r => r.Header && r.Label == "Stock"), "its stock, a section of its own");
            Assert.IsTrue(report.Kpis.Any(r => r.Label == "A" && r.Value == "12"), "a SKU by its name, without the label's prefix");

            var storageView = ElementInspectorReport.Build(storage, new ElementInspectorContext { Clock = clock, Now = 10 }, false);
            Assert.IsTrue(storageView.Kpis.Any(r => r.Label == "Occupancy" && r.Value == "1 of 4 positions"), "the storage's occupancy");
            Assert.IsTrue(storageView.Kpis.Any(r => r.Label == "Put-aways"), "its put-aways");
            Assert.IsTrue(storageView.Kpis.Any(r => r.Label == "Retrievals"), "its retrievals");
        }

        [Test]
        public void APodListsTheStockOfTheSkusItHoldsAndLeavesOutTheOthers()
        {
            var labels = new System.Collections.Generic.Dictionary<string, object>
            {
                ["stock_A"] = 12.0, ["stock_B"] = -1.0, ["stock_C"] = 0.0, ["face"] = 2.0, ["owner_rank"] = -1.0,
            };
            var rows = new System.Collections.Generic.List<InspectorRow>();
            ItemInspectorReport.LabelRows(labels, new[] { "stock_" }, rows);
            Assert.IsTrue(rows.Any(r => r.Label == "A" && r.Value == "12"), "a SKU it holds");
            Assert.IsTrue(rows.Any(r => r.Label == "C" && r.Value == "0"), "a SKU it holds, run out: 0");
            Assert.IsFalse(rows.Any(r => r.Label == "B" || r.Label == "stock_B"), "a SKU it does not hold (-1 in the data): not listed");
            Assert.IsFalse(rows.Any(r => r.Value == "-1" && r.Label.StartsWith("stock")), "never a -1 stock");
            Assert.IsTrue(rows.Any(r => r.Label == "owner_rank" && r.Value == "-1"), "another label's -1 is the label's own value");
            Assert.IsTrue(rows.Any(r => r.Label == "face" && r.Value == "2"), "the other labels as they are");
            Assert.AreEqual(new[] { "Stock", "Labels" }, rows.Where(r => r.Header).Select(r => r.Label).ToArray(), "stock first, then the labels");
            Assert.AreEqual(new[] { "stock_" }, ItemInspectorReport.StockPrefixes(null).ToArray(), "no picking station: the default prefix");
        }

        [Test]
        public void SharesAndRatesCountFromTheWarmUpAndAVehicleShowsWhatItCarries()
        {
            var clock = new SimClock(1);
            var van = new TaskExecutor("Van", clock);
            van.Start();
            clock.AdvanceClock(60);
            van.ResetStatistics();
            clock.AdvanceClock(100);
            var context = new ElementInspectorContext { Clock = clock, Now = 100 };
            var view = ElementInspectorReport.Build(van, context, false);
            Assert.AreEqual(40, context.Observed, 1e-9, "the time observed");
            Assert.IsTrue(view.Kpis.Any(r => r.Value == "100.0 %"), "idle all of it, not 40 %");
            Assert.AreEqual("0.500 / s", context.Rate(20));
            Assert.IsTrue(view.Kpis.Any(r => r.Label == "Carrying" && r.Value == "0 loads"));
            Assert.IsFalse(view.Kpis.Any(r => r.Label == "Input" || r.Label == "Content"), "a vehicle has no input or output");
        }

        [Test]
        public void ATeamRowOpensTheTeamsStatisticsAndAMemberItsOwn()
        {
            var clock = new SimClock(1);
            var team = new ResourceDispatcher("Robots", clock);
            var first = new TaskExecutor("AMR 1", clock);
            team.Add(first);
            team.Add(new TaskExecutor("AMR 2", clock));
            var view = TeamInspectorReport.Build(team, new ElementInspectorContext { Clock = clock, Now = 0 });
            Assert.AreEqual("Robots", view.Title);
            Assert.IsTrue(view.Subtitle.Contains("2 members"));
            Assert.IsTrue(view.Kpis.Any(r => r.Label == "Requests waiting" && r.Value == "0"), "requests waiting now");
            Assert.IsTrue(view.Kpis.Any(r => r.Label == "Busy") && view.Kpis.Any(r => r.Label == "Free"), "members busy and free");
            Assert.IsTrue(view.Kpis.Any(r => r.Label == "AMR 1") && view.Kpis.Any(r => r.Label == "AMR 2"), "each member's state");

            var inspector = scene.Make<ElementInspector>("Inspector");
            var hud = NewHud();
            hud.Inspector = inspector;
            hud.OpenTeam("Robots");
            Assert.AreEqual("Robots", inspector.CurrentTeam, "the team's row opens the team");
            Assert.AreEqual("Robots", inspector.Shown);
            Assert.IsFalse(inspector.ShowsElement, "a team: no pin, no charts tab");
            hud.OpenMember(first);
            Assert.AreSame(first, inspector.Current, "a member's row opens the member");
            Assert.IsNull(inspector.CurrentTeam, "instead of the team");
        }

        [Test]
        public void TheSidePanelsListMoreRowsThanTheyShowAndScrollToThem()
        {
            var hud = NewHud();
            var root = hud.BuildInto(new VisualElement());
            var r = new SimuLean.Results.RunResults();
            r.Info.EndTime = 100;
            for (int i = 0; i < 40; i++)
            {
                var o = r.Add(new SimuLean.Results.ResultObject(SimuLean.Results.ResultScope.Element, "s" + i, "Station " + i, "Server"));
                o.Set(SimuLean.Results.ResultMetrics.Utilization, 0.9 - i * 0.01);
            }
            hud.Show(SimuLean.Results.Live.LiveSummary.From(r, null, new SimuLean.Results.Live.HudQuery { TopStations = SimHud.ListedRows }));
            var list = root.Q("flow").Q<ScrollView>(className: "sl-list");
            Assert.IsNotNull(list, "the flow panel's rows are a list that scrolls");
            Assert.AreEqual(SimHud.ListedRows, list.Query(className: "sl-row").ToList().Count, "the stations listed: more than shown");
            Assert.Greater(SimHud.ListedRows, hud.profile.topStations);
            Assert.AreEqual(HudLayout.ListHeight(hud.profile.topStations, hud.profile.density), list.style.maxHeight.value.value, 1e-3f,
                            "as tall as the profile's rows: the others a wheel away");
            Assert.AreEqual(ScrollerVisibility.Auto, list.verticalScrollerVisibility, "a thin scrollbar when there is more");
            Assert.AreEqual(HudLayout.ListHeight(8, HudDensity.Comfortable) - 4f, 8 * 25f, "eight comfortable rows");

            hud.OpenCustomize();
            Assert.IsNotNull(root.Q("menu").Q<ScrollView>("menu-body"), "a menu's body scrolls");
            Assert.IsTrue(root.Q("menu").Query<Label>().ToList().Any(l => l.text == "Keep in the scene") || SimHud.KeepProfile == null,
                          "its last options are in its body");
            Assert.AreEqual(1080f - HudLayout.MenuTop - HudLayout.ScreenMargin, HudLayout.PopoverMaxHeight(1080f), "a menu ends above the screen's bottom");
        }

        [Test]
        public void TheDrawerStartsBelowTheKpiStripAtBothDensitiesAndWithoutIt()
        {
            Assert.AreEqual(HudLayout.BelowTopBar, HudLayout.DrawerTop(true, float.NaN), "no strip: under the top bar");
            Assert.AreEqual(HudLayout.ScreenTop, HudLayout.DrawerTop(false, float.NaN), "no strip, no top bar: the screen's top");
            Assert.AreEqual(68f + 110f + HudLayout.StripGap, HudLayout.DrawerTop(true, 68f + 110f), "comfortable tiles: under their bottom");
            Assert.AreEqual(68f + 90f + HudLayout.StripGap, HudLayout.DrawerTop(true, 68f + 90f), "compact tiles: under theirs");
            Assert.AreEqual(HudLayout.BelowTopBar, HudLayout.DrawerTop(true, 0f), "a strip not laid out yet: under the top bar");
        }

        [Test]
        public void ThePresetsSetEveryOptionTheyOwnSoSwitchingBackRestoresThem()
        {
            var p = new HudProfile { theme = HudTheme.Light, names = false, connections = true };
            var standard = HudProfile.Of(HudPreset.Standard);
            p.Apply(HudPreset.Analyst);
            Assert.Greater(p.topStations, standard.topStations, "Analyst: more rows");
            p.Apply(HudPreset.Minimal);
            Assert.IsFalse(p.flow || p.queues || p.teams || p.downtime || p.charts, "Minimal: no side panels, no charts");
            p.Apply(HudPreset.Analyst);
            p.Apply(HudPreset.Standard);
            Assert.AreEqual(standard.topStations, p.topStations, "Standard's station rows again");
            Assert.AreEqual(standard.topQueues, p.topQueues, "its queue rows");
            Assert.AreEqual(standard.maxTiles, p.maxTiles, "its tiles");
            Assert.AreEqual(new[] { standard.topBar, standard.kpiStrip, standard.flow, standard.queues, standard.teams, standard.downtime, standard.legend, standard.charts },
                            new[] { p.topBar, p.kpiStrip, p.flow, p.queues, p.teams, p.downtime, p.legend, p.charts }, "its panels");
            Assert.AreEqual(HudTheme.Light, p.theme, "the look is the user's: kept");
            Assert.IsFalse(p.names, "what is drawn over the model is the user's: kept");
            Assert.IsTrue(p.connections);
            foreach (var preset in new[] { HudPreset.Standard, HudPreset.Minimal, HudPreset.Analyst })
                Assert.IsNotEmpty(HudProfile.Describe(preset), preset + " says what it shows");
        }

        [Test]
        public void TheHudsLegendBarHostsTheHeatMapsLegendWhileItIsShown()
        {
            var hud = NewHud();
            hud.BuildInto(new VisualElement());
            Assert.IsTrue(hud.HostsHeatLegend, "the legend bar shown: a heat map switched by its key draws no screen legend, not even for a frame");
            hud.profile.legend = false;
            hud.ApplyProfile();
            Assert.IsFalse(hud.HostsHeatLegend, "no legend bar: the heat map draws its own");
        }

        [Test]
        public void TheKpiStripsMoreTileOpensEveryKpiWithItsTargetAndStatus()
        {
            var hud = NewHud();
            var root = hud.BuildInto(new VisualElement());
            var r = new SimuLean.Results.RunResults();
            r.Info.EndTime = 100;
            var model = r.Add(new SimuLean.Results.ResultObject(SimuLean.Results.ResultScope.Model, "model", "model", "Model"));
            var displays = new System.Collections.Generic.List<SimuLean.Results.Live.KpiDisplay>();
            for (int i = 0; i < 10; i++)
            {
                model.Set(SimuLean.Results.ResultMetrics.Kpi("k" + i), i);
                displays.Add(SimuLean.Results.Live.KpiDisplay.Parse($"k{i}: label=\"KPI {i}\" target=5"));
            }
            hud.Show(SimuLean.Results.Live.LiveSummary.From(r, displays, new SimuLean.Results.Live.HudQuery { MaxTiles = 4 }));
            var more = root.Q("kpis").Q(className: "sl-more");
            Assert.IsNotNull(more, "the extra KPIs' tile");
            Assert.IsTrue(more.ClassListContains("sl-clickable"), "it is a button");
            hud.OpenKpis();
            var menu = root.Q("menu");
            Assert.AreEqual(DisplayStyle.Flex, menu.style.display.value, "it opens the list");
            var labels = menu.Query<Label>().ToList().Select(l => l.text).ToList();
            for (int i = 0; i < 10; i++) Assert.Contains("KPI " + i, labels, "every KPI, those past the strip too");
            Assert.IsTrue(labels.Any(t => t.StartsWith("Target 5")), "with its target");
        }

        [Test]
        public void ChoosingTheStripsKpisPinsThemInOrderAndTheProfileKeepsIt()
        {
            var p = new HudProfile();
            Assert.AreEqual(p.TilesShown, p.StripTiles, "nothing chosen: the preset's number of tiles");
            var shown = new[] { "a", "b", "c" };
            p.PinKpi("e", shown);
            CollectionAssert.AreEqual(new[] { "a", "b", "c", "e" }, p.pinnedKpis, "a first choice starts from the strip as shown, the new one at its end");
            Assert.AreEqual(4, p.StripTiles, "the strip is the chosen KPIs");
            p.UnpinKpi("b", shown);
            CollectionAssert.AreEqual(new[] { "a", "c", "e" }, p.pinnedKpis, "off the strip");
            p.MoveKpi("e", 0);
            CollectionAssert.AreEqual(new[] { "e", "a", "c" }, p.pinnedKpis, "dragged to the front");
            p.MoveKpi("a", 99);
            CollectionAssert.AreEqual(new[] { "e", "c", "a" }, p.pinnedKpis, "to the end (clamped)");
            p.PinKpi("c");
            Assert.AreEqual(3, p.pinnedKpis.Count, "pinned once");
            Assert.IsTrue(p.IsPinned("e") && !p.IsPinned("b"));

            var kept = new HudProfile();
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(p), kept);   // what Keep in the scene writes back
            CollectionAssert.AreEqual(p.pinnedKpis, kept.pinnedKpis, "the choice and its order are kept with the profile");
            kept.Apply(HudPreset.Analyst);
            CollectionAssert.AreEqual(p.pinnedKpis, kept.pinnedKpis, "a preset keeps the choice");
            kept.ClearKpiChoice();
            Assert.AreEqual(kept.TilesShown, kept.StripTiles, "Automatic: the preset's number again");

            var fresh = new HudProfile();
            fresh.MoveKpi("c", 0, shown);
            CollectionAssert.AreEqual(new[] { "c", "a", "b" }, fresh.pinnedKpis, "a first drag also starts from the strip");
            Assert.AreEqual(1, HudLayout.DropIndex(new[] { 10f, 50f, 90f }, 60f), "a drop lands on the nearest place");
            Assert.AreEqual(2, HudLayout.DropIndex(new[] { 10f, 50f, 90f }, 500f));
            Assert.AreEqual(0, HudLayout.DropIndex(new float[0], 5f));
        }

        [Test]
        public void TheKpiChooserSwitchesAKpiOntoTheStrip()
        {
            var hud = NewHud();
            var root = hud.BuildInto(new VisualElement());
            var r = new SimuLean.Results.RunResults();
            r.Info.EndTime = 100;
            var model = r.Add(new SimuLean.Results.ResultObject(SimuLean.Results.ResultScope.Model, "model", "model", "Model"));
            for (int i = 0; i < 5; i++) model.Set(SimuLean.Results.ResultMetrics.Kpi("k" + i), i);
            hud.Show(SimuLean.Results.Live.LiveSummary.From(r, null, new SimuLean.Results.Live.HudQuery { MaxTiles = 3 }));
            Assert.IsNotNull(root.Q("kpis").Q(className: "sl-more"), "the strip's last tile opens the chooser");
            hud.OpenKpis();
            int OnSwitches() => root.Q("menu").Query<Label>(className: "sl-btn").ToList().Count(l => l.text == "On");
            Assert.AreEqual(3, OnSwitches(), "automatic: the strip's three are on");
            hud.SetKpiOnStrip("k4", !hud.KpiOnStrip("k4"));   // one click on k4's switch, from the automatic strip
            CollectionAssert.AreEqual(new[] { "k0", "k1", "k2", "k4" }, hud.profile.pinnedKpis, "the strip as shown, then the KPI put on it");
            Assert.IsTrue(hud.KpiOnStrip("k4"), "one click turns it on");
            Assert.AreEqual(4, OnSwitches(), "and the chooser shows it on at once (before the next refresh)");
            hud.SetKpiOnStrip("k4", !hud.KpiOnStrip("k4"));
            Assert.IsFalse(hud.KpiOnStrip("k4"), "one click turns it off again");
            Assert.AreEqual(3, OnSwitches());
            hud.SetKpiOnStrip("k4", !hud.KpiOnStrip("k4"));
            Assert.IsTrue(hud.KpiOnStrip("k4"), "and on again from a chosen strip, in one click");
            hud.ClosePopover();
            hud.Show(SimuLean.Results.Live.LiveSummary.From(r, null, new SimuLean.Results.Live.HudQuery
                     { MaxTiles = hud.profile.StripTiles, PinnedKpis = new System.Collections.Generic.List<string>(hud.profile.pinnedKpis) }));
            CollectionAssert.AreEqual(new[] { "k0", "k1", "k2", "k4" }, hud.Summary.Tiles.Select(t => t.Name).ToArray(), "the strip shows exactly the choice, in order");
            hud.MoveKpi("k4", 0);
            Assert.AreEqual("k4", hud.profile.pinnedKpis[0], "moved to the front");
            hud.OpenKpis();
            Assert.IsTrue(root.Q("menu").Query<Label>().ToList().Any(l => l.text == "⋮⋮"), "the strip's KPIs have a drag handle");
        }

        [Test]
        public void TheRunStatusChipIsOneClickTargetOverItsWholeArea()
        {
            var hud = NewHud();
            var root = hud.BuildInto(new VisualElement());
            var chip = root.Q("run-status");
            Assert.AreEqual(PickingMode.Position, chip.pickingMode, "the chip takes the press");
            var inside = chip.Query<VisualElement>().ToList().Where(e => e != chip).ToList();
            Assert.Greater(inside.Count, 4, "time, state badge, progress bar, progress text");
            foreach (var e in inside)
                Assert.AreEqual(PickingMode.Ignore, e.pickingMode, (e.name ?? e.GetType().Name) + " passes the press to the chip");
            Assert.IsFalse(hud.ReleaseStaleCaptures(false), "nothing captured, no panel: nothing to release");
            hud.simClock = hudHost.AddComponent<UnitySimClock>();   // the run settings read the clock (none in an empty scene)
            hud.OpenRunSettings();
            Assert.AreEqual(DisplayStyle.Flex, root.Q("menu").style.display.value, "the run settings open");
        }

        [Test]
        public void TheProgressBarAndItsTextShareOneCentredRow()
        {
            var hud = NewHud();
            var root = hud.BuildInto(new VisualElement());
            var chip = root.Q("run-status");
            var bar = chip.Q("run-progress");
            var text = chip.Q<Label>(className: "sl-simtime__sub");
            Assert.IsNotNull(bar); Assert.IsNotNull(text);
            Assert.AreSame(bar.parent, text.parent, "the bar and its text in one row");
            Assert.IsTrue(bar.parent.ClassListContains("sl-progress"));
            Assert.AreEqual(bar.parent.IndexOf(bar) + 1, bar.parent.IndexOf(text), "the text right after the bar");
            Assert.AreSame(chip, bar.parent.parent, "the row sits in the chip, with the time and the badge");

            string uss = System.IO.File.ReadAllText("Assets/SimuLean.Unity/Resources/SimuLean/Hud/SimHud.uss");
            string Rule(string selector)
            {
                int i = uss.IndexOf("\n" + selector + " {", System.StringComparison.Ordinal);
                Assert.GreaterOrEqual(i, 0, selector + " is styled");
                int end = uss.IndexOf('}', i);
                return uss.Substring(i, end - i);
            }
            StringAssert.Contains("align-items: center", Rule(".sl-topbar > .sl-simtime"), "the chip centres its children");
            StringAssert.Contains("align-items: center", Rule(".sl-progress"), "the row centres the bar and the text");
            string sub = Rule(".sl-simtime__sub");
            StringAssert.Contains("-unity-text-align: middle-left", sub, "the text centred on the row's line");
            StringAssert.Contains("margin-top: 0", sub);
            StringAssert.Contains("padding-top: 0", sub);
            StringAssert.Contains("height: 20px", sub, "as tall as the row");
            foreach (string r in new[] { sub, Rule(".sl-progress"), Rule(".sl-progress__bar") })
            {
                StringAssert.DoesNotContain("position: absolute", r, "no absolute offsets");
                StringAssert.DoesNotContain("top: ", r.Replace("margin-top: 0", "").Replace("padding-top: 0", ""), "no vertical offset");
            }
        }

        [Test]
        public void AClickOnANameOpensItsElementInTheInspector()
        {
            var (view, storage, _) = CellStorage();
            var inspector = scene.Make<ElementInspector>("Inspector");
            inspector.elements.Add(view);
            var hud = NewHud();
            hud.Inspector = inspector;
            hud.OpenElement(view);
            Assert.AreSame(storage, inspector.Current, "the name's element is shown");
        }

        private SimHud NewHud(HudDensity density = HudDensity.Comfortable)
        {
            if (hudHost != null) Object.DestroyImmediate(hudHost);
            hudHost = new GameObject("hud test");
            var hud = hudHost.AddComponent<SimHud>();
            hud.profile.density = density;
            return hud;
        }

        [TestCase(HudDensity.Comfortable)]
        [TestCase(HudDensity.Compact)]
        public void CustomizeRowsReserveTheirControlsHeightAndSegmentsFitTheMenu(HudDensity density)
        {
            var hud = NewHud(density);
            var root = hud.BuildInto(new VisualElement());
            hud.OpenCustomize();
            var menu = root.Q("menu");
            var segments = menu.Query(className: "sl-segment").ToList();
            Assert.Greater(segments.Count, 4, "preset, model kind, bottleneck, theme, density, state dots");
            foreach (var s in segments)
            {
                var layout = (SimHud.SegmentLayout)s.userData;
                Assert.LessOrEqual(layout.Width, layout.Available + 1e-3f, string.Join("/", layout.Labels) + ": within the width it has");
                Assert.LessOrEqual(layout.Available, HudLayout.MenuContent() + 1e-3f, "never more than the menu's");
                if (s.parent.ClassListContains("sl-menu__row"))
                    Assert.GreaterOrEqual(s.parent.style.minHeight.value.value, layout.Height, string.Join("/", layout.Labels) + ": its row reserves its height");
            }
            var kind = segments.Select(s => (SimHud.SegmentLayout)s.userData).First(l => l.Labels.Contains("Manufacturing"));
            Assert.Greater(kind.Lines.Max(), 0, "the model kinds wrap onto a second line");
            foreach (var row in menu.Query(className: "sl-menu__row").ToList())
            {
                Assert.AreEqual(StyleKeyword.Null, row.style.height.keyword, "no fixed row height");
                Assert.GreaterOrEqual(row.style.minHeight.value.value, HudLayout.RowMinHeight);
            }
        }

        [Test]
        public void TheTopBarCollapsesItsLabelsBeforeItsGroupsOverlap()
        {
            var texts = new HudLayout.TopBarTexts
            {
                ModelTitle = "AMR Warehouse", ModelSub = "144 stations · 12 queues · 2 teams · Logistics (auto)",
                Time = "t = 206 s", Progress = "1 % of 28 800 s", RunState = "Running · warm-up", Seed = "seed 1",
                Tabs = new[] { "Run", "Data" }, LaterTabs = new[] { "Experiment", "Results" }, RunButtons = new[] { "Restart", "Pause" },
                Speeds = new[] { "×1", "×60", "×600", "×3.6k", "×40k" }, Ghosts = new[] { "Views", "Customize", "?" },
            };
            foreach (var d in new[] { HudDensity.Comfortable, HudDensity.Compact })
            {
                int previous = int.MaxValue;
                foreach (float width in new[] { 1100f, 1280f, 1440f, 1600f, 1920f, 2560f })
                {
                    int level = HudLayout.TopBarLevel(width, texts, d);
                    Assert.IsTrue(HudLayout.TopBarWidth(texts, level, d) <= width || level == HudLayout.MaxTopBarLevel, $"{width}: fits at level {level}");
                    Assert.LessOrEqual(level, previous, "a wider bar never collapses more");
                    previous = level;
                }
                Assert.AreEqual(0, HudLayout.TopBarLevel(2560f, texts, d), "wide: everything shown");
                Assert.Greater(HudLayout.TopBarLevel(1280f, texts, d), 0, "narrow: labels collapsed");
            }

            var hud = NewHud();
            var root = hud.BuildInto(new VisualElement());
            hud.CollapseTopBar(2);
            Assert.AreEqual(DisplayStyle.None, root.Q("model").style.display.value, "level 2: no model block");
            Assert.AreNotEqual(DisplayStyle.None, root.Q("run-status").style.display.value, "the run status stays");
            hud.CollapseTopBar(0);
            Assert.AreEqual(DisplayStyle.Flex, root.Q("model").style.display.value, "back");
        }

        [Test]
        public void TheHeatMapSwitchShowsOnlyWithATrafficNetwork()
        {
            bool HasSwitch(SimHud h, VisualElement r)
            {
                h.ClosePopover();
                h.OpenCustomize();
                return r.Q("menu").Query<Label>().ToList().Any(l => l.text.StartsWith("Traffic heat map"));
            }

            var hud = NewHud();
            var root = hud.BuildInto(new VisualElement());
            bool before = SimHud.TrafficHeatMap() != null;   // the scene open in the editor has no run: no traffic
            Assert.IsFalse(before, "no network with traffic outside a run");
            Assert.IsFalse(HasSwitch(hud, root), "no heat map with traffic: no switch");

            var network = scene.Make<UnityTransportNetwork>("Network");
            var heat = scene.Make<UnityCongestionHeatMap>("Heat map");
            heat.network = network;
            Assert.IsFalse(HasSwitch(hud, root), "a heat map on a network without traffic: no switch");

            network.Traffic = new TrafficControl();
            Assert.AreSame(heat, SimHud.TrafficHeatMap());
            Assert.IsTrue(HasSwitch(hud, root), "with the run's traffic: the switch");
        }
    }
}
