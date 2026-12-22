using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A Set Item Look fill on the item's visual (<see cref="ItemLooks"/>): a container whose content is counted in labels
    /// (a stock tote's <c>stock_*</c> units) shows a fill level of their sum against the capacity, follows the labels as they
    /// change, and draws nothing without a fill. And the unit-load layout fits pieces by their nominal size.
    /// </summary>
    public class ItemFillViewTests
    {
        private readonly List<Object> created = new List<Object>();
        private static readonly Vector3 ToteSize = new Vector3(0.6f, 0.28f, 0.4f);

        [SetUp]
        public void SetUp() => ItemViews.Install();

        [TearDown]
        public void TearDown()
        {
            foreach (var o in created) if (o != null) Object.DestroyImmediate(o);
            created.Clear();
        }

        private Item Tote(double stockA)
        {
            var item = new Item(0);
            item.SetId("Tote", 1, 0);
            item.SetLabelValue("stock_a", stockA);
            var go = UnitLoadVisuals.Box("Tote", ToteSize, Color.grey);
            created.Add(go);
            item.vItem = go;
            return item;
        }

        [Test]
        public void AToteWithHalfItsCapacityInStockLabelsDrawsHalfFull()
        {
            var tote = Tote(6);
            tote.SetLook(new ItemLook(null, fill: new ItemFill("stock_*", 12)));
            var fill = ItemLooks.FillOf((GameObject)tote.vItem);
            Assert.IsNotNull(fill, "a fill is drawn");
            Assert.IsTrue(fill.gameObject.activeSelf);
            Assert.AreEqual(ToteSize.y * 0.5f, fill.localScale.y, 1e-4f, "half the inside height");
            Assert.AreEqual(ToteSize.x - 2 * ItemLooks.FitMargin, fill.localScale.x, 1e-4f, "the footprint less the margin");
            Assert.AreEqual(ToteSize.y * 0.25f, fill.localPosition.y, 1e-4f, "resting on the floor");
            Assert.IsNull(tote.GetLabelText("fill"), "no label written");
        }

        [Test]
        public void ChangingTheStockLabelUpdatesTheFill()
        {
            var tote = Tote(6);
            tote.SetLook(new ItemLook(null, fill: new ItemFill("stock_*", 12)));
            var fill = ItemLooks.FillOf((GameObject)tote.vItem);
            tote.SetLabelValue("stock_b", 6);                 // decanting adds another SKU's units
            Assert.AreEqual(ToteSize.y, fill.localScale.y, 1e-4f, "full");
            tote.SetLabelValue("stock_a", 0);                 // picks draw them down
            tote.SetLabelValue("stock_b", 3);
            Assert.AreEqual(ToteSize.y * 0.25f, fill.localScale.y, 1e-4f, "a quarter");
            tote.SetLabelValue("stock_b", 0);
            Assert.IsFalse(fill.gameObject.activeSelf, "picked empty: nothing drawn");
        }

        [Test]
        public void WithoutAFillNothingIsDrawnInside()
        {
            var tote = Tote(6);
            var go = (GameObject)tote.vItem;
            Assert.IsNull(ItemLooks.FillOf(go), "off by default");
            tote.SetLook(new ItemLook(LookColor.Names["red"]));
            tote.SetLabelValue("stock_a", 12);
            Assert.IsNull(ItemLooks.FillOf(go), "a colour alone draws no fill");
            Assert.AreEqual(1, go.GetComponentsInChildren<Renderer>(true).Length, "only the tote's own body");
        }

        [Test]
        public void TheFillKeepsItsColourWhenTheToteIsTinted()
        {
            var tote = Tote(6);
            tote.SetLook(new ItemLook(null, fill: new ItemFill("stock_*", 12)));
            tote.SetLook(new ItemLook(LookColor.Names["blue"]));
            var fill = ItemLooks.FillOf((GameObject)tote.vItem);
            Assert.AreEqual(ItemLooks.FillColor, ItemLooks.TintOf(fill.GetComponent<Renderer>()));
        }

        [Test]
        public void CartonsAFewMillimetresOverNominalFitEightPerEuroPalletLayer()
        {
            // a 400 x 300 carton modelled 3 mm over, laid 400 along the pallet's 1200 side: turned, 4 x 2 per layer
            var pallet = new Vector3(1.2f, 0.144f, 0.8f);
            UnitLoadVisuals.LayerGrid(pallet, new Vector3(0.403f, 0.25f, 0.303f), out int cols, out int rows, out bool turned);
            Assert.AreEqual(8, cols * rows, $"{cols} x {rows}");
            Assert.IsTrue(turned);
            UnitLoadVisuals.LayerGrid(pallet, new Vector3(0.303f, 0.25f, 0.403f), out cols, out rows, out turned);
            Assert.AreEqual((4, 2, false), (cols, rows, turned), "already laid 300 along the long side");
            Assert.AreEqual(4, UnitLoadVisuals.FitAlong(1.2f, 0.3f), "nominal fits exactly");
            Assert.AreEqual(3, UnitLoadVisuals.FitAlong(1.2f, 0.35f), "a bigger piece does not");
        }

        [Test]
        public void TurnedPiecesAreLaidTurnedOnThePallet()
        {
            var load = new Item(0);
            load.SetId("Pallet", 1, 0);
            var lgo = UnitLoadVisuals.Box("Pallet", new Vector3(1.2f, 0.144f, 0.8f), Color.grey);
            created.Add(lgo);
            load.vItem = lgo;
            for (int i = 0; i < 16; i++)
            {
                var p = new Item(0);
                p.SetId("Case", i + 2, 0);
                load.AddItem(p);
            }
            UnitLoadVisuals.CreatePieces(load, null, new Vector3(0.403f, 0.25f, 0.303f), Color.white);
            UnitLoadVisuals.LayoutPieces(load, UnitLoadVisuals.LocalBounds(lgo, load), new Vector3(0.403f, 0.25f, 0.303f), true, Vector3.zero);
            float top = 0f;
            foreach (var p in load.subItems) top = Mathf.Max(top, ((GameObject)p.vItem).transform.localPosition.y);
            Assert.AreEqual(0.144f + 0.25f, top, 1e-4f, "16 cartons make two layers");
            Assert.AreEqual(90f, ((GameObject)load.subItems[0].vItem).transform.localEulerAngles.y, 1e-3f, "turned a quarter");
        }
    }
}
