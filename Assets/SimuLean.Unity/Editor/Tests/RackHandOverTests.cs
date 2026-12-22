using NUnit.Framework;
using SimuLean.Resources;
using SimuLean.Unity.Editor.Ports;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A lifting AGV's hand-overs at a container rack: the rack's queue tells a carrier where a box set down at its point
    /// will rest (on the rack model's arms, <see cref="UnityQueue.RestOf"/>), and a box handed between a deck and a socket
    /// keeps the end it leads with (<see cref="ItemHeading.NearerEnd"/>) instead of turning round in the air.
    /// </summary>
    public class RackHandOverTests
    {
        private static GameObject Spawn(string path)
        {
            var asset = LibraryModels.Load(path);
            Assert.IsNotNull(asset, path);
            return Object.Instantiate(asset);
        }

        // Reverted (a queue answers only when it rides on sockets): the AGV's deck lowered the box to the ground of the rack
        // bay, and the box jumped up onto the arms when the rack's queue took it.
        [RequiresPack(SimuLeanPacks.Ports)]
        [Test]
        public void ARackQueueTellsTheCarrierItsBoxRestsOnTheRackArms()
        {
            var rack = Spawn(PortsPresets.RackModel);
            var box = Spawn("Container40/Container40.fbx");
            var go = new GameObject("Rack 01.1 In");
            var plain = new GameObject("Plain Queue");
            try
            {
                rack.transform.SetPositionAndRotation(new Vector3(82f, 0f, 52.5f), Quaternion.Euler(0f, 90f, 0f));
                Transform place = null;
                foreach (var t in rack.GetComponentsInChildren<Transform>(true)) if (t.name == PortsPresets.RackPlace) place = t;
                Assert.IsNotNull(place, "the rack's Place socket");
                go.transform.position = new Vector3(82f, 0f, 52.5f);
                var queue = go.AddComponent<UnityQueue>();
                queue.itemPosition = place;
                var clock = new SimClock(1);
                var engine = new ItemsQueue(1, "Rack 01.1 In", clock) { Location = "Rack 01.1" };
                engine.Start();
                queue.Bind(engine);
                var item = new Item(1) { vItem = box };

                Assert.IsTrue(ItemRestPlaces.Find(item, "Rack 01.1", null, out Vector3 pivot), "the carrier asks the rack");
                Assert.AreEqual(place.position.y + ItemVisuals.PivotHeight(box), pivot.y, 0.02f, "its bottom on the arms");
                Assert.AreEqual(1.93f, place.position.y, 0.01f, "the arms just under the AGV's raised deck");
                Assert.Less(Vector2.Distance(new Vector2(pivot.x, pivot.z), new Vector2(82f, 52.5f)), 0.05f, "over the rack bay");
                Assert.IsFalse(queue.RestOf(item, "Rack 01.2", null, out _), "not at another point");

                // a queue without an item position of its own keeps its old answer: none
                var other = plain.AddComponent<UnityQueue>();
                var otherEngine = new ItemsQueue(1, "Plain Queue", clock) { Location = "Rack 01.1" };
                otherEngine.Start();
                other.Bind(otherEngine);
                Assert.IsFalse(other.RestOf(item, "Rack 01.1", null, out _), "a plain queue does not answer");
            }
            finally
            {
                ItemRestPlaces.Unregister(go.GetComponent<UnityQueue>());
                ItemRestPlaces.Unregister(plain.GetComponent<UnityQueue>());
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(plain);
                Object.DestroyImmediate(rack);
                Object.DestroyImmediate(box);
            }
        }

        // Reverted (only a plain connection counted): a stacking crane taking a box from its storage to a rack, the storage's
        // output carried by the crane's team, lowered it to the ground of the rack bay, and the box jumped up onto the arms.
        [Test]
        public void ACarrierDeliversIntoTheElementsItsRequestersCarriedOutputReaches()
        {
            var clock = new SimClock(1);
            var store = new ItemsQueue(10, "Block 01 Sea", clock) { Location = "Sea" };
            var rackOut = new ItemsQueue(1, "Rack 01.1 Out", clock) { Location = "Rack 01.1 Out Bay" };
            var other = new ItemsQueue(1, "Elsewhere", clock) { Location = "Elsewhere" };
            var team = new ResourceDispatcher("ASC 01", clock);
            ResourceTransportLink.Create(store, new SimuLean.Element[] { rackOut }, new StationResources(team));
            var crane = new TaskExecutor("ASC 01 Sea", clock);
            crane.Execute(new TaskSequence(TaskType.Transport, store, "Move 1").Hold());

            Assert.IsTrue(ItemRestPlaces.DeliversInto(crane, rackOut), "the rack the storage's carried output reaches");
            Assert.IsFalse(ItemRestPlaces.DeliversInto(crane, other), "not an element the output does not reach");
            Assert.IsFalse(ItemRestPlaces.DeliversInto(crane, store), "not the requester itself");
        }

        // Reverted (the socket's own heading always): a box lifted off an AGV driving one way onto a platform socket facing
        // the other turned half round in the air.
        [Test]
        public void AHandedOverBoxKeepsTheEndItLeadsWith()
        {
            Quaternion socket = Quaternion.Euler(0f, 180f, 0f);
            Quaternion deck = Quaternion.Euler(0f, 3f, 0f);
            Quaternion kept = ItemHeading.NearerEnd(socket, deck);
            Assert.Less(Quaternion.Angle(kept, Quaternion.identity), 0.01f, "the socket's axis, the end the box leads with");
            Assert.Less(Quaternion.Angle(ItemHeading.NearerEnd(socket, Quaternion.Euler(0f, 170f, 0f)), socket), 0.01f,
                        "the socket's own heading when that is the nearer");
            RideSocketLayout.HandOverPose(Vector3.zero, deck, new Vector3(0f, 5f, 3f), kept, 0.5f, out _, out Quaternion mid);
            Assert.Less(Quaternion.Angle(mid, Quaternion.identity), 4f, "never turned round on the way across");
        }
    }
}
