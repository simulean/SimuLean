using System.Linq;
using NUnit.Framework;
using UnityEngine;
using SimuLean.Serialization;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A Combiner's decanting option (<see cref="UnityCombiner.stockFromComponents"/>): off by default with the picking
    /// station's label names, and the scene's option and label names reach the engine's combiner.
    /// </summary>
    public class CombinerStockFromComponentsTests
    {
        [Test]
        public void DecantingIsOffByDefaultWithThePickingStationsLabels()
        {
            var go = new GameObject("Decant");
            try
            {
                var c = go.AddComponent<UnityCombiner>();
                Assert.IsFalse(c.stockFromComponents);
                Assert.AreEqual(PickFace.SkuLabel, c.stockSkuLabel);
                Assert.AreEqual(SimuLean.Combiner.DefaultStockUnitsLabel, c.stockUnitsLabel);
                Assert.AreEqual(PickingStation.DefaultStockLabelPrefix, c.stockLabelPrefix);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void TheDecantingOptionAndItsLabelsReachTheEngine()
        {
            var go = new GameObject("Decant");
            try
            {
                var c = go.AddComponent<UnityCombiner>();
                c.stockFromComponents = true;
                c.stockSkuLabel = "article";
                c.stockUnitsLabel = "qty";
                c.stockLabelPrefix = "inv_";

                var config = SceneExtractor.Extract(go).Config;
                var el = config.Elements.Single(e => e.Name == "Decant");
                var s = el.SettingsAs<CombinerSettings>();
                Assert.IsTrue(s.StockFromComponents);
                Assert.AreEqual("article", s.StockSkuLabel);

                var factory = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1), enableLogging: false);
                factory.BuildModel(config);
                var built = (SimuLean.Combiner)factory.GetElement(el.Id);
                Assert.IsTrue(built.StockFromComponents);
                Assert.AreEqual("article", built.StockSkuLabel);
                Assert.AreEqual("qty", built.StockUnitsLabel);
                Assert.AreEqual("inv_", built.StockLabelPrefix);
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
