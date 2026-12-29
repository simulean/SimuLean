using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Logic;
using SimuLean.Serialization;
using SimuLean.Signals;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The Model Map: what it draws, where, and its search and what it exports.</summary>
    public class ModelMapTests
    {
        [SetUp]
        public void EmptyScene() => EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        private static UnityQueue Queue(string name, float x = 0f)
        {
            var q = new GameObject(name).AddComponent<UnityQueue>();
            q.transform.position = new Vector3(x, 0f, 0f);
            return q;
        }

        private static void Connect(SElement from, params SElement[] to) => from.nextElements = to.ToList();

        private static ModelMap.Node Of(ModelMap map, string name) => map.Nodes.Single(n => n.Name == name);

        private static void NoBoxCoversAnother(ModelMap map)
        {
            for (int i = 0; i < map.Nodes.Count; i++)
                for (int j = i + 1; j < map.Nodes.Count; j++)
                    Assert.IsFalse(map.Nodes[i].Box.Overlaps(map.Nodes[j].Box), $"{map.Nodes[i].Name} and {map.Nodes[j].Name}");
        }

        [Test]
        public void TheFlowGoesLeftToRightAlsoWithALoop()
        {
            UnityQueue a = Queue("A"), b = Queue("B"), c = Queue("C"), d = Queue("D");
            Connect(a, b);
            Connect(b, c);
            Connect(c, d, b);   // rework: back to B
            Queue("Alone");
            var map = ModelMap.Read(null);

            map.ArrangeByFlow();

            Assert.AreEqual(1, new[] { "A", "B", "C", "D" }.Select(n => Of(map, n).At.y).Distinct().Count(), "a short flow in one row");
            var x = new[] { "A", "B", "C", "D" }.Select(n => Of(map, n).At.x).ToList();
            CollectionAssert.AreEqual(x.OrderBy(v => v).Distinct().ToList(), x);
            Assert.AreEqual("C>B", string.Join(",", map.Edges.Where(e => e.Back).Select(e => e.From.Name + ">" + e.To.Name)));
            NoBoxCoversAnother(map);
        }

        [Test]
        public void AnItemIsFollowedFromWhereItComesIn()
        {
            UnityQueue a = Queue("A"), b = Queue("B"), c = Queue("C");
            Connect(a, b, c);
            Connect(b, a);   // a loop does not hide the entrance of another flow
            UnityQueue first = Queue("First");
            Connect(first, a);
            Queue("Alone");
            var map = ModelMap.Read(null);

            CollectionAssert.AreEqual(new[] { "First" }, map.Entrances().Select(n => n.Name));
            CollectionAssert.AreEquivalent(new[] { "B", "C" }, map.After(Of(map, "A")).Select(n => n.Name));
            Assert.IsEmpty(map.After(Of(map, "C")));
        }

        [Test]
        public void WhereAnItemGoesAfterWaitingTooLongIsAWayOn()
        {
            UnityQueue rush = Queue("Rush"), backup = Queue("Backup"), next = Queue("Next");
            Connect(rush, next);
            rush.timeoutTarget = backup;
            rush.onTimeout = SimuLean.TimeoutAction.Reroute;
            CollectionAssert.DoesNotContain(ElementChecks.FedElements(), backup, "without a longest wait it is not used");
            rush.maxWait = "10";
            CollectionAssert.Contains(ElementChecks.FedElements(), backup);
            var map = ModelMap.Read(null);
            CollectionAssert.AreEquivalent(new[] { "Next", "Backup" }, map.After(Of(map, "Rush")).Select(n => n.Name));

            ConnectionModel.Remove(SceneConnections.All().Single(c => c.Kind == ConnectionKind.Timeout));
            Assert.IsNull(rush.timeoutTarget);
        }

        [Test]
        public void WhatSharesAnObjectHasABoxEach()
        {
            var q = Queue("Q");
            q.gameObject.AddComponent<UnityReaction>().sources = new List<SElement> { q };
            q.gameObject.AddComponent<UnityReaction>();
            var map = ModelMap.Read(null);
            Assert.AreEqual(3, map.Nodes.Count);
            Assert.AreEqual("reaction", map.Edges.Single(e => e.Kind == ConnectionKind.ReactionSource).To.Kind);
        }

        [Test]
        public void ALongSettingIsShownRoundTheNameLookedFor()
        {
            string longOne = string.Join(" + ", Enumerable.Range(0, 400).Select(i => "stock_" + i + "x"));
            string cut = LogicSearch.Around(longOne, "item.stock_300x");
            StringAssert.Contains("stock_300x", cut);
            Assert.Less(cut.Length, LogicSearch.Longest + 3);
            Assert.AreEqual("short", LogicSearch.Around("short", "item.other"));
        }

        [Test]
        public void ALongFlowGoesOnInTheRowBelow()
        {
            var line = Enumerable.Range(0, 60).Select(i => Queue("Q" + i)).ToList();
            for (int i = 0; i + 1 < line.Count; i++) Connect(line[i], line[i + 1]);
            var map = ModelMap.Read(null);

            map.ArrangeByFlow();

            var all = ModelMap.Bounds(map.Nodes);
            Assert.Less(all.width, 3f * all.height);
            Assert.Greater(Of(map, "Q59").At.y, Of(map, "Q0").At.y);
            NoBoxCoversAnother(map);
        }

        [Test]
        public void AsInTheSceneKeepsTheSidesAndCoversNoBox()
        {
            Queue("Left", -10f);
            Queue("Right", 10f);
            for (int i = 0; i < 12; i++) Queue("Near " + i, i * 0.1f);
            Queue("Same place");
            var map = ModelMap.Read(null);

            map.ArrangeAsScene();

            Assert.Less(Of(map, "Left").At.x, Of(map, "Right").At.x);
            NoBoxCoversAnother(map);
        }

        [Test]
        public void WhatActsOnTheLastElementsFindsAPlaceUnderThem()
        {
            var far = Enumerable.Range(0, 7).Select(i => Queue("Far " + i, 33.3f)).ToList();
            Queue("First");
            foreach (string name in new[] { "Stop 1", "Stop 2" })
                new GameObject(name).AddComponent<UnityDowntime>().targets = far.Cast<SElement>().ToList();
            var map = ModelMap.Read(null);

            map.ArrangeAsScene();
            NoBoxCoversAnother(map);
            map.ArrangeByFlow();
            NoBoxCoversAnother(map);
        }

        [Test]
        public void ChoosingTheSameTwiceDoesNotMissTheNextSelection()
        {
            UnityQueue a = Queue("A"), b = Queue("B");
            var part = new GameObject("Part of B");
            part.transform.SetParent(b.transform);
            var window = ScriptableObject.CreateInstance<ModelMapWindow>();
            try
            {
                window.Refresh();
                window.Choose(Of(window.Map, "A"));
                Selection.activeGameObject = a.gameObject;
                window.OnSelection();
                Assert.AreEqual("A", window.Chosen.Name);
                Selection.activeGameObject = part;
                window.OnSelection();
                Assert.AreEqual("B", window.Chosen.Name);
            }
            finally { Selection.activeGameObject = null; Object.DestroyImmediate(window); }
        }

        [Test]
        public void TheMapIsExportedAsAPageADiagramAndAPicture()
        {
            UnityQueue a = Queue("Buffer </script> & \"A\""), b = Queue("B"), left = Queue("Left out");
            Connect(a, b);
            Connect(b, left);
            var map = ModelMap.Read(null);
            map.ArrangeByFlow();
            var shown = map.Nodes.Where(n => n.Name != "Left out").ToList();
            string folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "simulean-map-" + System.Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(folder);
            try
            {
                string File(string extension)
                {
                    string path = System.IO.Path.Combine(folder, "map." + extension);
                    ModelMapExport.Save(map, shown, ModelMapTheme.Light, "Test", path);
                    return path;
                }
                string html = System.IO.File.ReadAllText(File("html"));
                Assert.AreEqual(1, html.Split(new[] { "</script>" }, System.StringSplitOptions.None).Length - 1, "a name cannot end the script");
                Assert.IsFalse(html.Contains("Left out") || html.Contains("src=") || html.Contains("@DATA@"), "only what is shown, and in one file");
                var svg = System.Xml.Linq.XDocument.Load(File("svg"));   // well formed
                Assert.IsTrue(svg.Descendants().Any(e => e.Name.LocalName == "text" && e.Value == "B"));
                var picture = new Texture2D(2, 2);
                Assert.IsTrue(picture.LoadImage(System.IO.File.ReadAllBytes(File("png"))) && picture.width > 400);
                Object.DestroyImmediate(picture);
            }
            finally { System.IO.Directory.Delete(folder, true); }
        }

        [Test]
        public void ThoseThatDecideTheSameAreReadOnce()
        {
            foreach (string name in new[] { "A", "B", "C" })
            {
                var q = Queue(name);
                q.onTimeout = SimuLean.TimeoutAction.GiveUp;
                q.maxWait = name == "C" ? "7" : "5";
            }
            var window = ScriptableObject.CreateInstance<ModelMapWindow>();
            try
            {
                window.Refresh();
                window.OfOneKind("wait");
                var same = window.SameDecisions();
                CollectionAssert.AreEqual(new[] { 2, 1 }, same.Select(g => g.nodes.Count).ToList(), string.Join(" | ", same.Select(g => g.says)));
            }
            finally { Object.DestroyImmediate(window); }
        }

        [Test]
        public void AnEmptySceneGivesAnEmptyMap()
        {
            var map = ModelMap.Read(null);
            map.ArrangeByFlow();
            map.ArrangeAsScene();
            Assert.IsEmpty(map.Nodes);
        }

        // a model of an old project: a label set in one place, corrected in another and read in a third, and a gate a message opens
        private static (LogicReport, LogicSearch) OldModel()
        {
            var model = new SimulationConfig();
            model.Elements.Add(new ElementConfig { Id = "id-orders", Name = "Orders", Type = "Source",
                Settings = new SourceSettings { ArrivalsTable = new Dictionary<string, List<string>> { ["time"] = new List<string> { "0" }, ["size"] = new List<string> { "3" } } } });
            model.Elements.Add(new ElementConfig { Id = "id-buffer", Name = "Buffer", Type = "Queue",
                Settings = new QueueSettings { EntryLabels = new List<string> { "tag = pick(1, 'a, prio = 2')", "prio = item.size + 1" } } });
            model.Reactions.Add(new ReactionConfig { Id = "Correct", Sources = { "id-buffer" }, Settings = new ReactionSettings { Signal = SignalKind.ItemEntered,
                Actions = new List<ReactionActionSettings> { new ReactionActionSettings { Kind = ReactionActionKind.SetItemLabel, Name = "prio", Value = "9" },
                            new ReactionActionSettings { Kind = ReactionActionKind.SendMessage, Message = "go" } } } });
            model.Reactions.Add(new ReactionConfig { Id = "Listener", Settings = new ReactionSettings { Signal = SignalKind.Message, Message = "go",
                Condition = "1 == 1", Actions = new List<ReactionActionSettings> { new ReactionActionSettings { Kind = ReactionActionKind.Stop, Target = "id-buffer" } } } });
            var report = ModelLogic.Of(model);
            return (report, new LogicSearch(report, model));
        }

        private static string Names(IEnumerable<LogicSearch.Place> places) => string.Join(",", places.Select(p => p.Owner.Name).OrderBy(n => n));

        [Test]
        public void ALabelIsFoundInEachPlaceThatSetsItWithItsSetting()
        {
            var (_, search) = OldModel();

            var prio = search.Uses("item.prio").Single();
            Assert.AreEqual("Buffer,Correct", Names(prio.Writers));
            Assert.AreEqual("entryLabels: prio = item.size + 1", prio.Writers.Single(p => p.Owner.Name == "Buffer").Text);
            Assert.IsTrue(prio.Writers.All(p => p.Decision != null), "each leads to its decision");
            var size = search.Uses("item.size").Single();
            Assert.AreEqual("Orders", Names(size.Writers), "a table's column sets it: no decision says so");
            Assert.AreEqual("Buffer", Names(size.Readers));
            CollectionAssert.AreEquivalent(new[] { "item.prio", "item.size", "item.tag" }, search.Labels().Select(u => u.Name));
        }

        [Test]
        public void TheSearchLooksWhereItIsTold()
        {
            var (_, search) = OldModel();
            string Found(string text, SearchIn where, string site = null) => string.Join(",", search.Find(text, where, site).Select(o => o.Name).OrderBy(n => n));

            Assert.AreEqual("Buffer,Correct", Found("PRIO", SearchIn.Writes));
            Assert.AreEqual("", Found("prio", SearchIn.Reads));
            Assert.AreEqual("", Found("prio", SearchIn.Names));
            Assert.AreEqual("Buffer", Found("buff", SearchIn.Names));
            Assert.AreEqual("Buffer,Orders", Found("item.size", SearchIn.Anywhere));
            Assert.AreEqual("Correct", Found("prio", SearchIn.Writes, "reaction"));
        }

        [Test]
        public void AReactionSaysWhoSendsItsMessageAndAnElementWhatActsOnIt()
        {
            var (report, search) = OldModel();

            Assert.AreEqual("Correct", Names(search.ActingOn(report.Find("Listener"))));
            StringAssert.Contains("Listener", Names(search.ActingOn(report.Find("Buffer", "element"))));
        }
    }
}
