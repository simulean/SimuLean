using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A Combiner in Attach mode whose main item only carries its components (<see cref="UnityCombiner.drawMainItem"/> off,
    /// a batch header with a tote on it): the main item's own look is hidden and the components ride on its base, where
    /// it stands on the conveyor, not on its top. A Separator later gives the components back drawn; the main item stays
    /// hidden. The default (on) draws the components on top of the drawn main item.
    /// </summary>
    public class CombinerCarrierViewTests
    {
        private const float ConveyorTop = 0.85f;

        private static GameObject Box(string name, Vector3 size, Vector3 bottomCentre)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.localScale = size;
            go.transform.position = bottomCentre + Vector3.up * (size.y * 0.5f);
            return go;
        }

        private static Renderer OwnRenderer(GameObject go) => go.GetComponent<Renderer>();

        // a carton header on the conveyor and a tote put on it by a combiner's process start (no travel: placed at once)
        private static (GameObject combiner, GameObject header, GameObject tote) Assemble(bool? drawMainItem)
        {
            var combinerGo = new GameObject("Combiner");
            var combiner = combinerGo.AddComponent<UnityCombiner>();
            combiner.animateAssembly = false;
            if (drawMainItem.HasValue) combiner.drawMainItem = drawMainItem.Value;
            var header = Box("Header", new Vector3(0.4f, 0.25f, 0.3f), new Vector3(2f, ConveyorTop, 1f));
            var tote = Box("Tote", new Vector3(0.6f, 0.3f, 0.4f), new Vector3(-3f, 0f, 4f));
            var main = new Item(0) { vItem = header };
            main.AddItem(new Item(0) { vItem = tote });
            ((IVElement)combiner).UnloadItem(main);
            return (combinerGo, header, tote);
        }

        [Test]
        public void WithDrawMainItemOffTheAttachedComponentSitsOnTheConveyorAndTheMainItemIsNotDrawn()
        {
            var (combiner, header, tote) = Assemble(false);
            try
            {
                Assert.AreEqual(header.transform, tote.transform.parent, "the tote rides with the header");
                Bounds t = OwnRenderer(tote).bounds;
                Assert.AreEqual(ConveyorTop, t.min.y, 1e-3f, "the tote stands on the conveyor, where the header stands, not on its top");
                Assert.AreEqual(2f, t.center.x, 1e-3f, "centred where the header is");
                Assert.AreEqual(1f, t.center.z, 1e-3f);
                Assert.IsTrue(OwnRenderer(header).forceRenderingOff, "the header's own look is hidden");
                Assert.IsTrue(OwnRenderer(header).enabled, "hidden from drawing only: its renderer (and its bounds) stay");
                Assert.IsFalse(OwnRenderer(tote).forceRenderingOff, "the tote is drawn");
                Assert.AreEqual(ConveyorTop, header.transform.position.y - ItemVisuals.PivotHeight(header), 1e-3f,
                                "the assembled item's bottom is still on the conveyor: the next elements place it by the same bottom");
            }
            finally
            {
                Object.DestroyImmediate(header);
                Object.DestroyImmediate(combiner);
            }
        }

        [Test]
        public void DrawMainItemIsOnByDefaultAndTheComponentRidesOnTheDrawnMainItemsTop()
        {
            var (combiner, header, tote) = Assemble(null);
            try
            {
                Assert.IsTrue(combiner.GetComponent<UnityCombiner>().drawMainItem, "on by default: the current behaviour");
                Assert.AreEqual(ConveyorTop + 0.25f, OwnRenderer(tote).bounds.min.y, 1e-3f, "the tote on the carton's top");
                Assert.IsFalse(OwnRenderer(header).forceRenderingOff, "the main item is drawn");
                Assert.IsFalse(OwnRenderer(tote).forceRenderingOff);
            }
            finally
            {
                Object.DestroyImmediate(header);
                Object.DestroyImmediate(combiner);
            }
        }

        [Test]
        public void WithDrawMainItemOffAMainItemWithoutComponentsKeepsItsLook()
        {
            var combinerGo = new GameObject("Combiner");
            var header = Box("Header", new Vector3(0.4f, 0.25f, 0.3f), new Vector3(0f, ConveyorTop, 0f));
            try
            {
                var combiner = combinerGo.AddComponent<UnityCombiner>();
                combiner.animateAssembly = false;   // unbound: no clock to animate with
                combiner.drawMainItem = false;
                ((IVElement)combiner).UnloadItem(new Item(0) { vItem = header });
                Assert.IsFalse(OwnRenderer(header).forceRenderingOff, "nothing carried: the main item is still what is seen");
            }
            finally
            {
                Object.DestroyImmediate(header);
                Object.DestroyImmediate(combinerGo);
            }
        }

        // ── through a Separator, on a scene model bound and stepped in edit mode ─────────

        private static UnitySource BoxSource(TestScene test, string name, float every, float size)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            box.name = name + "Box";
            box.transform.SetParent(test.Root.transform);
            box.transform.localScale = Vector3.one * size;
            box.SetActive(false);
            var src = test.Make<UnitySource>(name);
            src.mode = SourceMode.InterArrival;
            src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = every };
            src.itemPrefab = box;
            return src;
        }

        [Test]
        public void AfterSeparationTheComponentsAreFreeAndDrawnAndTheHeaderStaysHidden()
        {
            using (var test = new TestScene("Model", activate: true))
            {
                var before = new HashSet<GameObject>(test.Root.scene.GetRootGameObjects());
                try
                {
                    var headers = BoxSource(test, "Headers", 5, 0.3f);
                    var totes = BoxSource(test, "Totes", 5, 0.5f);
                    var comb = test.Make<UnityCombiner>("Combiner");
                    comb.requirements = new[] { 1 };
                    comb.batchMode = true;
                    comb.drawMainItem = false;
                    comb.delayStrategy = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 1 };
                    comb.inputOrder = new List<SElement> { headers, totes };
                    comb.transform.position = new Vector3(-6f, 0f, 0f);
                    var sep = test.Make<UnitySeparator>("Separator");
                    sep.useProcessTime = true;
                    sep.processTime = new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = 1 };
                    var parts = test.Make<UnityQueue>("Parts");
                    parts.capacity = 1000;
                    parts.transform.position = new Vector3(10f, 0f, 0f);
                    var empties = test.Make<UnityQueue>("Empties");
                    empties.capacity = 1000;
                    empties.transform.position = new Vector3(0f, 0f, 8f);
                    headers.nextElements = new List<SElement> { comb };
                    totes.nextElements = new List<SElement> { comb };
                    comb.nextElements = new List<SElement> { sep };
                    sep.nextElements = new List<SElement> { parts };
                    sep.emptiesDestination = empties;

                    var clock = new SimClock(1);
                    var model = SceneModelBuilder.Build(clock, new List<SElement>(), test.Root);
                    model.StartModel();
                    clock.AdvanceClock(60);

                    var freed = parts.GetElement().StatsCollector.ItemsInside.ToList();
                    var emptied = empties.GetElement().StatsCollector.ItemsInside.ToList();
                    Assert.Greater(freed.Count, 3, "totes came off their headers");
                    Assert.Greater(emptied.Count, 3, "the headers went on through the empties port");
                    var headerViews = emptied.Select(h => h.vItem as GameObject).Where(g => g != null).ToList();
                    foreach (var it in freed)
                    {
                        var g = it.vItem as GameObject;
                        Assert.IsTrue(g != null, $"#{it.GetId()} keeps its visual");
                        Assert.IsFalse(headerViews.Any(h => g.transform.IsChildOf(h.transform)), $"#{it.GetId()} no longer rides on a header");
                        Assert.IsTrue(g.GetComponentsInChildren<Renderer>().All(r => r.enabled && !r.forceRenderingOff), $"#{it.GetId()} is drawn");
                    }
                    foreach (var h in headerViews)
                        Assert.IsTrue(h.GetComponentsInChildren<Renderer>().All(r => r.forceRenderingOff),
                                      "a header stays hidden once its components are taken off: it only ever carried them");
                }
                finally
                {
                    foreach (var go in test.Root.scene.GetRootGameObjects())
                        if (!before.Contains(go)) Object.DestroyImmediate(go);
                }
            }
        }
    }
}
