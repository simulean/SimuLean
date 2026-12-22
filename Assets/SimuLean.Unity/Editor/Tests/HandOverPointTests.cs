using System.Linq;
using NUnit.Framework;
using UnityEngine;
using SimuLean.Resources;
using SimuLean.Serialization;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>Where a hand-over aims: a conveyor's take point is where it draws an item that comes in (a reaction's
    /// <c>Next.Take</c> on the turntable before it rolls the body off to it, not to the conveyor's middle), and a storage
    /// reached by a person from the aisle has its automatic lane points in front of its lanes.</summary>
    public class HandOverPointTests
    {
        [Test]
        public void AConveyorsTakePointIsWhereItDrawsAnItemComingIn()
        {
            var go = new GameObject("Conveyor");
            try
            {
                go.transform.SetPositionAndRotation(new Vector3(10f, 0f, 5f), Quaternion.Euler(0f, 90f, 0f));   // flows along −Z
                var lane = go.AddComponent<UnityLengthLimitedQueue>();
                lane.laneLengths = new System.Collections.Generic.List<float> { 10f };
                lane.defaultItemLength = 4f;
                lane.itemHeight = 0.7f;
                lane.speed = 1f;   // a conveyor: an item comes in at the entry and travels
                IItemEnds ends = lane;
                // the exit is the transform; the entry 10 m upstream (+Z here). A conveyor draws an item's centre from its
                // entry to its exit over the model's travel, so it takes an item with its centre at the entry and lets it go
                // with its centre at the exit — where the element before and after hand it over, with no jump
                Vector3 take = ends.TakeWorld(), release = ends.ReleaseWorld();
                Assert.AreEqual(10f, take.x, 1e-4f);
                Assert.AreEqual(5f + 10f, take.z, 1e-4f, "an item's centre at the entry");
                Assert.AreEqual(0.7f, take.y, 1e-4f, "at the items' height");
                Assert.AreEqual(5f, release.z, 1e-4f, "the front item's centre at the exit");

                lane.speed = 0f;   // no transit: an item goes straight to the tail of the accumulation (the exit when empty)
                Assert.AreEqual(5f + 2f, ends.ReleaseWorld().z, 1e-4f, "an accumulation lane lets its head go with its front at the exit");
                lane.laneLengths[0] = 3f;   // a lane shorter than the item: it is drawn with its front at the exit
                Assert.AreEqual(5f + 2f, ends.TakeWorld().z, 1e-4f, "an oversize item: as far as the lane lets it");

                lane.laneLengths[0] = 10f;
                Assert.AreEqual(5f + 2f, ends.TakeWorld().z, 1e-4f, "an accumulation lane takes an item at its tail");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void AStoragesAutomaticLanePointsStandOnTheSideItIsReachedFrom()
        {
            using (var test = new TestScene("Model"))
            {
                var root = test.Root;
                var crew = new GameObject("Pickers");
                crew.transform.SetParent(root.transform);
                var team = crew.AddComponent<UnityResourceTeam>();
                team.AddMembers(1);
                var storeGo = new GameObject("Shelf");
                storeGo.transform.SetParent(root.transform);
                var store = storeGo.AddComponent<UnityStorageSystem>();
                var laneGo = new GameObject("L1");
                laneGo.transform.SetParent(storeGo.transform);
                laneGo.transform.localPosition = new Vector3(2f, 1f, 0f);
                store.transportBy = new TransportResourceUse { team = team };

                double Z() => SceneExtractor.Extract(root).Config.Network.Nodes.Single(r => r.Id.StartsWith("lane:")).Z;
                Assert.AreEqual(0.0, Z(), 1e-4, "no offset: the point at the lane (a crane reaching into its slot)");
                store.laneAccessOffset = 0.9f;
                Assert.AreEqual(0.9, Z(), 1e-4, "behind the shelf (+Z), where the pickers walk");
                storeGo.transform.rotation = Quaternion.Euler(0f, 180f, 0f);
                store.laneAccessOffset = -0.9f;
                Assert.AreEqual(0.9, Z(), 1e-4, "in front of a turned shelf: along its own Z");
            }
        }
    }
}
