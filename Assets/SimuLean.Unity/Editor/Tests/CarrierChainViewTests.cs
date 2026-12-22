using NUnit.Framework;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The Carrier Chain View: the carriers' shift from the ring's speed and phase, along a straight piece and about a
    /// curve's centre.</summary>
    public class CarrierChainViewTests
    {
        [Test]
        public void TheShiftIsTheRingPhaseModuloThePitch()
        {
            Assert.AreEqual(0.0, CarrierChainView.Displacement(0, 1.5, 0.7, 0, 0), 1e-12, "a carrier at the entry at the phase");
            Assert.AreEqual(0.15, CarrierChainView.Displacement(0.1, 1.5, 0.7, 0, 0), 1e-12);
            Assert.AreEqual(0.0, CarrierChainView.Displacement(0.7 / 1.5, 1.5, 0.7, 0, 0), 1e-12, "one pitch later: the next carrier");
            Assert.AreEqual(0.5, CarrierChainView.Displacement(0, 1.5, 0.7, 0, 0.2), 1e-12, "a piece starting 0.2 m after the entry");
            Assert.AreEqual(0.55, CarrierChainView.Displacement(0, 1.5, 0.7, 0.1, 0), 1e-12, "a carrier at the entry at 0.1: 0.15 m short");
        }

        [Test]
        public void OnAStraightTheCarriersMoveAlongTheLocalX()
        {
            var piece = new GameObject("Straight");
            try
            {
                var carriers = new GameObject("Carriers").transform;
                carriers.SetParent(piece.transform, false);
                carriers.localPosition = new Vector3(0f, 1.5f, 0f);
                var view = piece.AddComponent<CarrierChainView>();
                Assert.IsTrue(view.Pose(0.3));
                Assert.That(Vector3.Distance(carriers.localPosition, new Vector3(0.3f, 1.5f, 0f)), Is.LessThan(1e-5f));
                Assert.IsTrue(view.Pose(0.1), "from the rest pose, not cumulative");
                Assert.That(Vector3.Distance(carriers.localPosition, new Vector3(0.1f, 1.5f, 0f)), Is.LessThan(1e-5f));
            }
            finally { Object.DestroyImmediate(piece); }
        }

        [Test]
        public void OnACurveTheCarriersTurnAboutItsCentre()
        {
            var piece = new GameObject("Curve");
            try
            {
                var carriers = new GameObject("Carriers").transform;
                carriers.SetParent(piece.transform, false);
                carriers.localPosition = new Vector3(0f, 1.5f, 0f);
                var view = piece.AddComponent<CarrierChainView>();
                view.shape = CarrierChainView.Shape.Curve;
                view.radius = 4f;
                view.curveCentre = new Vector3(0f, 1.5f, 4f);
                // a quarter of the curve's arc: the node's origin moves from the curve's start to its end, turned −90°
                Assert.IsTrue(view.Pose(4f * Mathf.PI / 2f));
                Assert.That(Vector3.Distance(carriers.localPosition, new Vector3(4f, 1.5f, 4f)), Is.LessThan(1e-4f), carriers.localPosition.ToString());
                Assert.AreEqual(-90f, Mathf.DeltaAngle(0f, carriers.localEulerAngles.y), 1e-3f);
            }
            finally { Object.DestroyImmediate(piece); }
        }

        [Test]
        public void WithoutARingLaneTheFieldsMoveTheCarriers()
        {
            var piece = new GameObject("Straight");
            try
            {
                var view = piece.AddComponent<CarrierChainView>();
                view.speed = 2f; view.pitch = 0.5f; view.phase = 1f;
                Assert.AreEqual((2.0, 0.5, 1.0), view.Motion());
                Assert.IsFalse(view.Pose(0.2), "no carriers' node on the piece: nothing moved");
            }
            finally { Object.DestroyImmediate(piece); }
        }

        [Test]
        public void ItIsAIntralogisticsVisualizationTool()
        {
            var attr = (SimuLeanToolAttribute)System.Attribute.GetCustomAttribute(typeof(CarrierChainView), typeof(SimuLeanToolAttribute));
            Assert.IsNotNull(attr);
            Assert.AreEqual(SimuLeanToolCategories.Visualization, attr.Category);
            Assert.AreEqual(SimuLeanPacks.Intralogistics, attr.Pack);
        }
    }
}
