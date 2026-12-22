using System.Collections.Generic;
using NUnit.Framework;
using SimuLean.Resources;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// Buffers riding on a crane drawn on the crane model's own sockets (<see cref="RideSocketLayout"/>,
    /// <see cref="UnityQueue.rideSockets"/>): each buffer on its sockets, never in the other's, following the crane — also
    /// when only the crane's bridge moves —, a crane told where on its platform a load it sets down will rest, and the
    /// hand-over's lifter part (<see cref="LifterRig"/>) and path.
    /// </summary>
    public class RideSocketLayoutTests
    {
        private static Transform Node(Transform parent, string name, Vector3 local)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = local;
            return t;
        }

        // a 12 × 2.6 × 2.6 box with its pivot at its bottom centre, lying along Z (a container's frame)
        private static GameObject Box(string name)
        {
            var root = new GameObject(name);
            var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.transform.SetParent(root.transform, false);
            body.transform.localScale = new Vector3(2.6f, 2.6f, 12f);
            body.transform.localPosition = new Vector3(0f, 1.3f, 0f);
            return root;
        }

        // Reverted (the sockets not used, or both buffers on the same place): the boxes of the two platforms stand in each
        // other, or stay behind when the crane travels — the separation or the follow check fails.
        [Test]
        public void TwoBuffersRidingOneCraneDrawTheirItemsOnTheirOwnSocketsAndFollowTheCrane()
        {
            var root = new GameObject("Model");
            try
            {
                var crane = new GameObject("STS 1").transform;
                crane.SetParent(root.transform, false);
                var slots = new List<Transform>();
                float[] xs = { 12.4f, 8.8f, 5.2f, -5.2f, -8.8f, -12.4f };
                for (int i = 0; i < xs.Length; i++) slots.Add(Node(crane, "BackreachSlot_" + (i + 1), new Vector3(xs[i], 17f, 0f)));
                var outQ = new GameObject("STS 1 Platform Out").AddComponent<UnityQueue>();
                var inQ = new GameObject("STS 1 Platform In").AddComponent<UnityQueue>();
                outQ.transform.SetParent(root.transform, false);
                inQ.transform.SetParent(root.transform, false);
                outQ.rideSockets = new List<string> { "BackreachSlot_1", "BackreachSlot_2", "BackreachSlot_3" };
                inQ.rideSockets = new List<string> { "BackreachSlot_4", "BackreachSlot_5", "BackreachSlot_6" };

                var outItems = new List<Item>();
                var inItems = new List<Item>();
                for (int i = 0; i < 2; i++)
                {
                    var a = Box("Out" + i); a.transform.SetParent(root.transform, false);
                    var b = Box("In" + i); b.transform.SetParent(root.transform, false);
                    outItems.Add(new Item(i) { vItem = a });
                    inItems.Add(new Item(10 + i) { vItem = b });
                }
                // the same place for both, as their ride nodes give it: the buffers' own layout draws them in each other
                var outSockets = new List<Transform> { slots[0], slots[1], slots[2] };
                var inSockets = new List<Transform> { slots[3], slots[4], slots[5] };
                RideSocketLayout.PlaceOn(outQ, outSockets, outItems);
                RideSocketLayout.PlaceOn(inQ, inSockets, inItems);

                GameObject V(Item it) => (GameObject)it.vItem;
                for (int i = 0; i < 2; i++)
                {
                    Assert.Less(Vector3.Distance(V(outItems[i]).transform.position, slots[i].position), 1e-4f, $"out item {i} on slot {i + 1}");
                    Assert.Less(Vector3.Distance(V(inItems[i]).transform.position, slots[3 + i].position), 1e-4f, $"in item {i} on slot {i + 4}");
                }
                var boxes = new List<Bounds>();
                foreach (var it in outItems) boxes.Add(V(it).GetComponentInChildren<Renderer>().bounds);
                foreach (var it in inItems) boxes.Add(V(it).GetComponentInChildren<Renderer>().bounds);
                for (int i = 0; i < boxes.Count; i++)
                    for (int j = i + 1; j < boxes.Count; j++)
                    {
                        var a = boxes[i]; var b = boxes[j];
                        a.Expand(-0.05f); b.Expand(-0.05f);
                        Assert.IsFalse(a.Intersects(b), $"boxes {i} and {j} drawn in each other");
                    }

                // the crane travels 40 m along the quay and turns: the boxes go with it, on their sockets
                crane.SetPositionAndRotation(new Vector3(0f, 0f, 40f), Quaternion.Euler(0f, 90f, 0f));
                RideSocketLayout.PlaceOn(outQ, outSockets, outItems);
                RideSocketLayout.PlaceOn(inQ, inSockets, inItems);
                for (int i = 0; i < 2; i++)
                {
                    Assert.Less(Vector3.Distance(V(outItems[i]).transform.position, slots[i].position), 1e-4f, $"out item {i} still on slot {i + 1}");
                    Assert.Less(Quaternion.Angle(V(outItems[i]).transform.rotation, slots[i].rotation), 0.01f, "in the socket's frame");
                }

                // more items than sockets: stacked on the last one
                var third = Box("Out2"); third.transform.SetParent(root.transform, false);
                var fourth = Box("Out3"); fourth.transform.SetParent(root.transform, false);
                outItems.Add(new Item(2) { vItem = third });
                outItems.Add(new Item(3) { vItem = fourth });
                RideSocketLayout.PlaceOn(outQ, outSockets, outItems);
                Assert.Less(Vector3.Distance(third.transform.position, slots[2].position), 1e-4f, "the third on the last socket");
                Assert.Less(Vector3.Distance(fourth.transform.position, slots[2].position + slots[2].up * 2.6f), 1e-3f, "the fourth stacked on it");
            }
            finally { Object.DestroyImmediate(root); }
        }

        // Reverted (the load jumps between the deck and the socket, or flies diagonally through the crane's leg): the
        // checks on the way up fail.
        [Test]
        public void AHandedOverLoadRisesStraightUpFromTheDeckThenMovesAcrossToItsSocket()
        {
            Vector3 deck = new Vector3(14f, 1.6f, 100f), socket = new Vector3(22f, 17f, 103f);
            Quaternion deckRot = Quaternion.Euler(0f, 90f, 0f), socketRot = Quaternion.identity;
            RideSocketLayout.HandOverPose(deck, deckRot, socket, socketRot, 0f, out Vector3 p0, out Quaternion r0);
            Assert.Less(Vector3.Distance(p0, deck), 1e-4f, "on the deck at the start");
            Assert.Less(Quaternion.Angle(r0, deckRot), 0.01f);
            RideSocketLayout.HandOverPose(deck, deckRot, socket, socketRot, RideSocketLayout.RiseShare / 2f, out Vector3 half, out _);
            Assert.AreEqual(deck.x, half.x, 1e-4f, "straight up first");
            Assert.AreEqual(deck.z, half.z, 1e-4f);
            Assert.AreEqual((deck.y + socket.y) / 2f, half.y, 1e-3f);
            RideSocketLayout.HandOverPose(deck, deckRot, socket, socketRot, RideSocketLayout.RiseShare, out Vector3 up, out _);
            Assert.AreEqual(socket.y, up.y, 1e-4f, "at the socket's height before it moves across");
            RideSocketLayout.HandOverPose(deck, deckRot, socket, socketRot, 1f, out Vector3 p1, out Quaternion r1);
            Assert.Less(Vector3.Distance(p1, socket), 1e-4f, "on the socket at the end");
            Assert.Less(Quaternion.Angle(r1, socketRot), 0.01f, "in the socket's frame");
            var fresh = new GameObject("Default");
            try { Assert.AreEqual(RideHandOver.Off, fresh.AddComponent<UnityQueue>().rideHandOver, "off by default: every scene as it was"); }
            finally { Object.DestroyImmediate(fresh); }
        }

        // Reverted (a queue without a ride drawn on sockets): its items leave its own layout — the fallback check fails.
        [Test]
        public void AQueueWithRideSocketsButNoRideKeepsItsOwnLayout()
        {
            var go = new GameObject("Queue");
            GameObject other = null;
            try
            {
                var q = go.AddComponent<UnityQueue>();
                q.rideSockets.Add("BackreachSlot_1");
                Assert.IsFalse(q.StepRide(), "not bound: nothing drawn on sockets");
                Assert.IsFalse(new RideSocketLayout().Place(q, null, q.rideSockets, search: true), "no ride: the queue's layout draws");
                other = new GameObject("Default");
                Assert.AreEqual(0, other.AddComponent<UnityQueue>().rideSockets.Count, "no ride sockets by default: every scene as it was");
            }
            finally
            {
                Object.DestroyImmediate(go);
                if (other != null) Object.DestroyImmediate(other);
            }
        }

        // a quay crane's model as the run draws it: the root on the rail, the Bridge (travelling along it) carrying the
        // platform's six places
        private static (Transform crane, Transform bridge, List<Transform> slots) Crane(Transform parent)
        {
            var crane = new GameObject("STS 1").transform;
            crane.SetParent(parent, false);
            var bridge = Node(crane, "Bridge", Vector3.zero);
            var slots = new List<Transform>();
            float[] xs = { -12.4f, -8.8f, -5.2f, 5.2f, 8.8f, 12.4f };
            for (int i = 0; i < xs.Length; i++) slots.Add(Node(bridge, "BackreachSlot_" + (i + 1), new Vector3(xs[i], 17f, 0f)));
            return (crane, bridge, slots);
        }

        // an engine element's view that keeps its items' visuals (without one, NoView drops them on entry)
        private sealed class KeepVisual : IVElement
        {
            public void ReportState(string msg) { }
            public object GenerateItem(int type) => null;
            public void LoadItem(Item vItem) { }
            public void UnloadItem(Item vItem) { }
        }

        private static readonly string[] OutSockets = { "BackreachSlot_1", "BackreachSlot_2", "BackreachSlot_3" };

        // Reverted (the layout re-laid only when the crane's root moves): the boxes stay behind on the quay while the
        // crane's bridge travels along its rail — the follow check fails.
        [Test]
        public void ItemsOnRideSocketsFollowTheMemberWhenOnlyThePartCarryingTheSocketsMoves()
        {
            var root = new GameObject("Model");
            try
            {
                var clock = new SimClock(1);
                var member = new TaskExecutor("STS 1", clock);
                var platform = new ItemsQueue(3, "STS 1 Platform Out", clock, vElement: new KeepVisual()) { Gated = true };   // gated: its items stay
                platform.Ride = new ElementRide(member, new[] { "Hand-over 01" });
                var owner = new GameObject("STS 1 Platform Out").AddComponent<UnityQueue>();
                owner.transform.SetParent(root.transform, false);
                var (crane, bridge, slots) = Crane(root.transform);
                var boxes = new List<GameObject>();
                for (int i = 0; i < 2; i++)
                {
                    var b = Box("Box" + i); b.transform.SetParent(root.transform, false);
                    boxes.Add(b);
                    Assert.IsTrue(platform.Receive(new Item(i) { vItem = b }));
                }
                var layout = new RideSocketLayout();
                layout.UseView(member, crane);
                Assert.IsTrue(layout.Place(owner, platform, OutSockets, search: true), "drawn on the crane's sockets");
                Assert.Less(Vector3.Distance(boxes[1].transform.position, slots[1].position), 1e-4f, "the second box on the second place");

                // the bridge travels 40 m along the quay (the crane's root stands still), frames go by without an item event
                bridge.localPosition = new Vector3(0f, 0f, 40f);
                Assert.IsTrue(layout.Place(owner, platform, OutSockets, search: false));
                for (int i = 0; i < 2; i++)
                    Assert.Less(Vector3.Distance(boxes[i].transform.position, slots[i].position), 1e-4f, $"box {i} went with the bridge");
                Assert.AreEqual(40f, boxes[0].transform.position.z, 1e-4f);
            }
            finally { Object.DestroyImmediate(root); }
        }

        // Reverted (no rest place for a riding buffer): the crane lowers the box to the ground under the platform, then it
        // jumps up onto the platform — the rest-place checks fail.
        [Test]
        public void ACraneSettingALoadDownOnItsPlatformIsToldTheNextFreePlaceOnIt()
        {
            var root = new GameObject("Model");
            try
            {
                var clock = new SimClock(1);
                var sts = new TaskExecutor("STS 1", clock);
                var ship = new ItemsQueue(10, "Ship", clock);
                var outQ = new ItemsQueue(3, "STS 1 Platform Out", clock, vElement: new KeepVisual()) { Gated = true };
                var inQ = new ItemsQueue(5, "STS 1 Platform In", clock);
                outQ.Ride = new ElementRide(sts, new[] { "Hand-over 01", "Hand-over 02" });
                inQ.Ride = new ElementRide(sts, new[] { "Hand-over 01", "Hand-over 02" });
                GeneralLink.CreateLink(ship, new List<Element> { outQ });   // the ship discharges onto Out; In loads it
                var owner = new GameObject("Platform").AddComponent<UnityQueue>();
                owner.transform.SetParent(root.transform, false);
                var (crane, _, slots) = Crane(root.transform);
                var outLayout = new RideSocketLayout();
                outLayout.UseView(sts, crane);
                Assert.IsTrue(outLayout.Place(owner, outQ, OutSockets, search: true));
                var inLayout = new RideSocketLayout();
                inLayout.UseView(sts, crane);
                Assert.IsTrue(inLayout.Place(owner, inQ, new[] { "BackreachSlot_4", "BackreachSlot_5", "BackreachSlot_6" }, search: true));

                var first = Box("First"); first.transform.SetParent(root.transform, false);
                Assert.IsTrue(outQ.Receive(new Item(1) { vItem = first }));
                var box = Box("Discharged"); box.transform.SetParent(root.transform, false);
                var item = new Item(2) { vItem = box };

                // the crane's own move for the ship: set down at the place under it
                sts.Execute(new TaskSequence(TaskType.Transport, ship, "Move 2").Delay(100));
                Assert.IsTrue(outLayout.RestOf(outQ, item, "Hand-over 02", sts, out Vector3 pivot), "the ship's load for the Out platform");
                Assert.Less(Vector3.Distance(pivot, slots[1].position), 1e-3f, "on the next free place, at the deck's 17 m");
                Assert.IsFalse(inLayout.RestOf(inQ, item, "Hand-over 02", sts, out _), "not the In platform's: the ship does not send there");
                Assert.IsFalse(outLayout.RestOf(outQ, item, "Ship Berth", sts, out _), "not at another point");
                Assert.IsFalse(outLayout.RestOf(outQ, item, "Hand-over 02", null, out _), "no carrier known");
            }
            finally { Object.DestroyImmediate(root); }
        }

        // Reverted (the lifter not moved, or its head not lowered on stretched ropes): the box would hang in the air below a
        // trolley that stays at rest — the hook checks fail.
        [Test]
        public void ALifterPartTravelsOverTheLoadAndLowersItsHeadOnStretchedRopes()
        {
            var root = new GameObject("Crane");
            try
            {
                var bridge = Node(root.transform, "Bridge", Vector3.zero);
                var trolley = Node(bridge, "PortalTrolley", new Vector3(0f, 26.5f, 0f));
                var ropes = Node(trolley, "PortalRopes", new Vector3(0f, -0.1f, 0f));
                var head = Node(trolley, "PortalHead", new Vector3(0f, -2.1f, 0f));
                Node(head, "PortalHookSocket", new Vector3(0f, -1.4f, 0f));   // the spreader's underside, 23.0 m
                Node(root.transform, "Head", new Vector3(0f, 48.4f, 0f));      // the main trolley's: never taken for it

                Assert.IsNull(LifterRig.Find(root.transform, "NoSuchPart"), "no part, no lifter");
                var lifter = LifterRig.Find(root.transform, "PortalTrolley");
                Assert.AreSame(lifter, LifterRig.Find(root.transform, " PortalTrolley "), "one rig per part");
                Assert.AreEqual(head, lifter.Head);
                Assert.AreEqual(23f, lifter.HookWorld.y, 1e-4f);

                var target = new Vector3(-12.4f, 4.2f, 1.5f);   // a box's top on a vehicle's deck, beside the gauge centre
                lifter.SetHook(target);
                Assert.Less(Vector3.Distance(lifter.HookWorld, target), 1e-3f, "the hook on the box's top");
                Assert.AreEqual(26.5f, trolley.position.y, 1e-4f, "the trolley stays on its rails");
                Assert.AreEqual(-12.4f, trolley.position.x, 1e-4f, "over the box");
                Assert.AreEqual((2f + (23f - 4.2f)) / 2f, ropes.localScale.y, 1e-3f, "the ropes as long as the drop");
                Assert.Less(Vector3.Distance(lifter.HoistedOver(target), new Vector3(-12.4f, 23f, 1.5f)), 1e-3f, "hoisted over it");

                lifter.Rest();
                Assert.AreEqual(23f, lifter.HookWorld.y, 1e-4f, "back at its rest");
                Assert.AreEqual(0f, trolley.localPosition.x, 1e-4f);
                Assert.AreEqual(1f, ropes.localScale.y, 1e-4f);
            }
            finally { Object.DestroyImmediate(root); }
        }

        // Reverted (the path at the socket's height): a box handed over to the far place passes through the boxes on the
        // nearer places — the clearance checks fail.
        [Test]
        public void AHandedOverLoadPassesOverTheLoadsOnThePlatformBeforeItIsSetDown()
        {
            Vector3 deck = new Vector3(0f, 4.2f, 0f), socket = new Vector3(-12.4f, 17f, 0f);
            float clear = 17f + 2.6f + RideSocketLayout.ClearGap;
            RideSocketLayout.HandOverPose(deck, Quaternion.identity, socket, Quaternion.identity, RideSocketLayout.RiseShare,
                                          out Vector3 up, out _, clear);
            Assert.AreEqual(clear, up.y, 1e-4f, "up to the clear height first");
            Assert.AreEqual(deck.x, up.x, 1e-4f, "straight up");
            RideSocketLayout.HandOverPose(deck, Quaternion.identity, socket, Quaternion.identity, 1f - RideSocketLayout.SetDownShare,
                                          out Vector3 over, out _, clear);
            Assert.Less(Vector3.Distance(over, new Vector3(socket.x, clear, socket.z)), 1e-4f, "across at that height, over its place");
            RideSocketLayout.HandOverPose(deck, Quaternion.identity, socket, Quaternion.identity, 1f, out Vector3 end, out _, clear);
            Assert.Less(Vector3.Distance(end, socket), 1e-4f, "then set down on it");
            RideSocketLayout.HandOverPose(deck, Quaternion.identity, socket, Quaternion.identity, RideSocketLayout.RiseShare,
                                          out Vector3 plain, out _);
            Assert.AreEqual(socket.y, plain.y, 1e-4f, "nothing to pass over: as before");
        }
    }
}
