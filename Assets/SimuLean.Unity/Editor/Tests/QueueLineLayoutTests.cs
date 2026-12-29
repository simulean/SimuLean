using NUnit.Framework;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>The queue's <see cref="QueueLayoutMode.Line"/> layout (waiting lines) and its pad switch.</summary>
    public class QueueLineLayoutTests
    {
        [Test]
        public void AStraightLineRunsBackFromTheHead()
        {
            Assert.AreEqual(Vector2.zero, ItemLayout.LineOffset(0, 0.7f, 0f, out bool r0), "the head stands at the item position");
            Assert.IsFalse(r0);
            Vector2 fourth = ItemLayout.LineOffset(3, 0.7f, 0f, out bool r3);
            Assert.AreEqual(0f, fourth.x, 1e-5f);
            Assert.AreEqual(-2.1f, fourth.y, 1e-5f, "three steps behind the head");
            Assert.IsFalse(r3, "everyone faces the head");
        }

        [Test]
        public void ALongLineFoldsBackBesideItself()
        {
            // runs of 1.4 m with items 0.7 m apart: 3 items per run
            Vector2 lastOfFirst = ItemLayout.LineOffset(2, 0.7f, 1.4f, out bool r2);
            Assert.AreEqual(-1.4f, lastOfFirst.y, 1e-5f);
            Assert.IsFalse(r2);
            Vector2 firstOfSecond = ItemLayout.LineOffset(3, 0.7f, 1.4f, out bool r3);
            Assert.AreEqual(1.05f, firstOfSecond.x, 1e-5f, "the second run beside the first, 1.5 steps to the right");
            Assert.AreEqual(-1.4f, firstOfSecond.y, 1e-5f, "it starts at the back, where the first run ended");
            Assert.IsTrue(r3, "and walks the other way");
            Vector2 lastOfSecond = ItemLayout.LineOffset(5, 0.7f, 1.4f, out _);
            Assert.AreEqual(0f, lastOfSecond.y, 1e-5f, "back level with the head");
            Vector2 firstOfThird = ItemLayout.LineOffset(6, 0.7f, 1.4f, out bool r6);
            Assert.AreEqual(2.1f, firstOfThird.x, 1e-5f);
            Assert.AreEqual(0f, firstOfThird.y, 1e-5f);
            Assert.IsFalse(r6);
        }

        [Test]
        public void ThePadCanBeHidden()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            try
            {
                var q = go.AddComponent<UnityQueue>();
                var r = go.GetComponent<Renderer>();
                Assert.IsTrue(r.enabled);
                q.showFootprint = false;
                q.ApplyFootprintVisibility();
                Assert.IsFalse(r.enabled, "the pad is hidden");
                q.showFootprint = true;
                q.ApplyFootprintVisibility();
                Assert.IsTrue(r.enabled, "and shown again");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void AHiddenPadLeavesItsItemsOnTheFloor()
        {
            // a tall pad (1.4 m) under the queue: shown, the item stands on it; hidden, on the floor under it
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.transform.localScale = new Vector3(1f, 1.4f, 1f);
            go.transform.position = new Vector3(0f, 0.7f, 0f);   // its base on the floor
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);   // 1 m, pivot at its centre
            try
            {
                var q = go.AddComponent<UnityQueue>();
                var item = new Item(0) { vItem = box };
                ItemLayout.Arrange(q, new[] { item }, QueueLayoutMode.Grid, 0f, Vector2.zero, null, 0f);
                Assert.AreEqual(1.9f, box.transform.position.y, 1e-3f, "on top of the pad it shows");

                q.showFootprint = false;
                Assert.IsTrue(q.PadHidden);
                ItemLayout.Arrange(q, new[] { item }, QueueLayoutMode.Grid, 0f, Vector2.zero, null, 0f);
                Assert.AreEqual(0.5f, box.transform.position.y, 1e-3f, "its bottom on the floor, not on the hidden pad");
                Assert.IsTrue(ItemLayout.PivotOf(q, new[] { item }, item, QueueLayoutMode.Grid, 0f, Vector2.zero, null, out Vector3 pivot));
                Assert.AreEqual(0.5f, pivot.y, 1e-3f, "where it will rest says the same");
            }
            finally { Object.DestroyImmediate(go); Object.DestroyImmediate(box); }
        }

        [Test]
        public void ACarrierIsToldThePlaceOfALineWhereItsLoadWillStand()
        {
            var go = new GameObject("Line");
            go.transform.SetPositionAndRotation(new Vector3(3f, 0f, 2f), Quaternion.Euler(0f, 90f, 0f));
            var boxes = new[] { GameObject.CreatePrimitive(PrimitiveType.Cube), GameObject.CreatePrimitive(PrimitiveType.Cube), GameObject.CreatePrimitive(PrimitiveType.Cube) };
            try
            {
                var q = go.AddComponent<UnityQueue>();
                var items = System.Array.ConvertAll(boxes, b => new Item(0) { vItem = b });
                var held = new[] { items[0], items[1] };
                Assert.IsTrue(ItemLayout.PivotOf(q, held, items[2], QueueLayoutMode.Line, 1.5f, Vector2.zero, null, out Vector3 pivot, 2f));
                ItemLayout.Arrange(q, items, QueueLayoutMode.Line, 1.5f, Vector2.zero, null, 2f);   // the third folds back
                Assert.Less((boxes[2].transform.position - pivot).magnitude, 1e-3f);
            }
            finally { Object.DestroyImmediate(go); foreach (var b in boxes) Object.DestroyImmediate(b); }
        }
    }
}
