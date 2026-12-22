using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The mobility label: Wheelchair, Bed and Stretcher put the pack's carrier under a person (seated in the wheelchair,
    /// lying on the bed and the stretcher), Walk takes it off, a change of the label changes the carrier, an item without
    /// the label is not touched and an element's own mount does not override the label.
    /// </summary>
    public class MobilityViewTests
    {
        private static readonly Vector3 Far = new Vector3(-300f, 0f, 300f);   // away from anything else in the scene
        private readonly List<GameObject> made = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var g in made) if (g != null) Object.DestroyImmediate(g);
            made.Clear();
        }

        private Item Person(string mobility)
        {
            var p = new GameObject("Patient");
            made.Add(p);
            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.transform.SetParent(p.transform, false);
            body.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            body.transform.localScale = new Vector3(0.45f, 0.9f, 0.3f);
            p.transform.position = Far;
            p.AddComponent<PersonAnimator>();
            var item = new Item(0) { vItem = p };
            if (mobility != null) item.SetLabelText(Mobility.Label, mobility);
            return item;
        }

        [Test]
        public void TheLabelValuesAreReadWhateverTheirCase()
        {
            Assert.IsTrue(Mobility.TryParse(" bed ", out var k)); Assert.AreEqual(MobilityKind.Bed, k);
            Assert.IsTrue(Mobility.TryParse("WHEELCHAIR", out k)); Assert.AreEqual(MobilityKind.Wheelchair, k);
            Assert.IsFalse(Mobility.TryParse("crutches", out _));
            Assert.IsFalse(Mobility.TryParse("2", out _), "a number is no mobility");
            Assert.IsNull(Mobility.Of(Person(null)));
            CollectionAssert.AreEqual(new[] { "Walk", "Wheelchair", "Bed", "Stretcher" }, Mobility.Values);
        }

        [Test]
        public void EachMobilityGivesItsCarrierAndPose()
        {
            RequiresPackAttribute.NeedPackOf(Mobility.ModelId(MobilityKind.Bed));
            var chair = Person("Wheelchair");
            var go = (GameObject)chair.vItem;
            Mobility.Apply(chair, go);
            var carrier = ItemCarrier.Of(go);
            Assert.IsNotNull(carrier, "a wheelchair under the person");
            var a = go.GetComponent<PersonAnimator>();
            Assert.IsTrue(a.RidesSeated); Assert.IsFalse(a.Rides);
            Assert.AreEqual(PersonAnimator.Pose.Sit, a.DrawnPose, "seated in the wheelchair");
            var seat = ItemCarrier.SeatedSocket(carrier);
            Vector3 d = seat.position - go.transform.position; d.y = 0f;
            Assert.Less(d.magnitude, 0.3f, "the feet just in front of the seat");

            foreach (var lying in new[] { "Bed", "Stretcher" })
            {
                var p = Person(lying);
                var g = (GameObject)p.vItem;
                Mobility.Apply(p, g);
                Assert.IsNotNull(ItemCarrier.Of(g), lying);
                Assert.IsTrue(g.GetComponent<PersonAnimator>().Rides, lying + ": lying on it");
                Assert.AreEqual(PersonAnimator.Pose.Lie, g.GetComponent<PersonAnimator>().DrawnPose);
            }

            var walker = Person("Walk");
            Mobility.Apply(walker, (GameObject)walker.vItem);
            Assert.IsNull(ItemCarrier.Of((GameObject)walker.vItem), "on foot: no carrier");
        }

        [Test]
        public void AChangedLabelChangesTheCarrierAndNoLabelTouchesNothing()
        {
            RequiresPackAttribute.NeedPackOf(Mobility.ModelId(MobilityKind.Bed));
            var p = Person("Wheelchair");
            var go = (GameObject)p.vItem;
            Mobility.Apply(p, go);
            p.SetLabelText(Mobility.Label, "Bed");
            Mobility.Apply(p, go);
            Assert.IsTrue(go.GetComponent<PersonAnimator>().Rides, "moved onto a bed");
            p.SetLabelText(Mobility.Label, "Walk");
            Mobility.Apply(p, go);
            Assert.IsNull(ItemCarrier.Of(go), "back on foot");

            var plain = Person(null);
            var skid = new GameObject("Skid");
            made.Add(skid);
            GameObject.CreatePrimitive(PrimitiveType.Cube).transform.SetParent(skid.transform, false);
            ItemCarrier.Mount((GameObject)plain.vItem, skid);
            Mobility.Apply(plain, (GameObject)plain.vItem);
            Assert.IsNotNull(ItemCarrier.Of((GameObject)plain.vItem), "without the label the carrier an element gave stays");
            Assert.IsFalse(Mobility.Decides(plain, (GameObject)plain.vItem));
            Assert.IsTrue(Mobility.Decides(p, go), "with the label, the label decides (an element's mount is skipped)");
        }
    }
}
