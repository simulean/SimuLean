using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The showcase pieces of the view: an item's carrier rides under it (or holds it from above), floor zones painted
    /// with a hanging sign, the concrete floor, the showcase look's volume, probe and outside ground — all built, never saved.
    /// </summary>
    public class ShowcaseVisualsTests
    {
        private readonly List<GameObject> made = new List<GameObject>();

        private GameObject Make(PrimitiveType type, string name, Vector3 scale)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.localScale = scale;
            made.Add(go);
            return go;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var g in made) if (g != null) Object.DestroyImmediate(g);
            made.Clear();
        }

        private static Bounds BoundsOf(GameObject go, Transform except = null)
        {
            Bounds b = default;
            bool any = false;
            foreach (var r in go.GetComponentsInChildren<Renderer>())
            {
                if (except != null && r.transform.IsChildOf(except)) continue;
                if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
            }
            return b;
        }

        [Test]
        public void ACarrierRidesUnderTheItemAndTravelsWithIt()
        {
            var item = Make(PrimitiveType.Cube, "Body", new Vector3(4f, 1.4f, 1.8f));
            item.transform.position = new Vector3(10f, 2f, 3f);
            var skid = Make(PrimitiveType.Cube, "Skid", new Vector3(4.2f, 0.3f, 1.2f));
            ItemCarrier.Mount(item, skid);
            var carrier = ItemCarrier.Of(item);
            Assert.IsNotNull(carrier, "mounted");
            Bounds body = BoundsOf(item, carrier), c = BoundsOf(carrier.gameObject);
            Assert.AreEqual(body.min.y, c.max.y, 1e-3f, "its top at the item's bottom");
            Assert.AreEqual(body.center.x, c.center.x, 1e-3f);
            Assert.AreEqual(body.center.z, c.center.z, 1e-3f);
            item.transform.position += new Vector3(5f, 0f, 0f);
            Assert.AreEqual(body.center.x + 5f, BoundsOf(carrier.gameObject).center.x, 1e-3f, "it travels with the item");
            ItemCarrier.Mount(item, skid);
            Assert.AreSame(carrier, ItemCarrier.Of(item), "the same carrier again changes nothing");
            ItemCarrier.TakeOff(item);
            Assert.IsNull(ItemCarrier.Of(item));
        }

        [Test]
        public void ACarrierWithASeatHoldsTheItemsPivotThere()
        {
            var item = Make(PrimitiveType.Cube, "Body", new Vector3(4f, 1.4f, 1.8f));
            item.transform.position = new Vector3(3f, 1f, 0f);
            var skillet = Make(PrimitiveType.Cube, "Skillet", new Vector3(6f, 0.4f, 3f));
            var seat = new GameObject("BodySocket");
            seat.transform.SetParent(skillet.transform, false);
            seat.transform.localPosition = new Vector3(0f, 1.2f, 0f);   // 0.48 m over the skillet's root
            ItemCarrier.Mount(item, skillet);
            Assert.AreEqual(item.transform.position.y, ItemCarrier.Of(item).Find("BodySocket").position.y, 1e-3f,
                            "the seat at the item's pivot, whatever reaches below it");
        }

        [Test]
        public void AHangerHoldsTheItemFromAbove()
        {
            var item = Make(PrimitiveType.Cube, "Body", new Vector3(4f, 1.4f, 1.8f));
            var hanger = Make(PrimitiveType.Cube, "Hanger", new Vector3(0.3f, 2.5f, 0.3f));
            var socket = new GameObject(ItemCarrier.HangSocket);
            socket.transform.SetParent(hanger.transform, false);
            socket.transform.localPosition = new Vector3(0f, -0.5f, 0f);   // the hanger's bottom
            ItemCarrier.Mount(item, hanger);
            var carrier = ItemCarrier.Of(item);
            Bounds body = BoundsOf(item, carrier);
            Assert.AreEqual(body.max.y, carrier.Find(ItemCarrier.HangSocket).position.y, 1e-3f, "the socket at the item's top");
            Assert.Greater(BoundsOf(carrier.gameObject).min.y, body.min.y, "above the item, not under it");
        }

        [Test]
        public void ALinesSectionsGiveTheirCarrierAndHeightRisingIntoThem()
        {
            var go = new GameObject("Line");
            made.Add(go);
            var line = go.AddComponent<UnityPacedLine>();
            line.positions = 20;
            line.pitchLength = 6f;
            line.vehicleHeight = 0.3f;
            var skillet = Make(PrimitiveType.Cube, "Skillet", Vector3.one);
            var hanger = Make(PrimitiveType.Cube, "Hanger", Vector3.one);
            line.sections.Add(new LineViewSection { fromPosition = 0, itemCarrier = skillet });
            line.sections.Add(new LineViewSection { fromPosition = 12, itemCarrier = skillet, setHeight = true, vehicleHeight = 0.3f });
            line.sections.Add(new LineViewSection { fromPosition = 7, itemCarrier = hanger, setHeight = true, vehicleHeight = 1.7f });
            Assert.AreSame(skillet, line.CarrierAt(3));
            Assert.AreSame(hanger, line.CarrierAt(7), "sections in any order: by position");
            Assert.AreSame(hanger, line.CarrierAt(11));
            Assert.AreSame(skillet, line.CarrierAt(12));
            Assert.AreEqual(0.3f, line.HeightAt(5 * 6f), 1e-4f);
            Assert.AreEqual(1.7f, line.HeightAt(7 * 6f), 1e-4f);
            float rising = line.HeightAt(6.5f * 6f);
            Assert.Greater(rising, 0.3f); Assert.Less(rising, 1.7f, "it rises over the pitch before the section");
            Assert.AreEqual(0.3f, line.HeightAt(13 * 6f), 1e-4f, "back down in the final section");
        }

        [Test]
        public void ABanksPositionsStandOnTheSlotsOfAStore()
        {
            var go = new GameObject("Bank");
            made.Add(go);
            var bank = go.AddComponent<UnityResequencingBuffer>();
            bank.lanes = 2; bank.laneCapacity = 3; bank.itemHeight = 0.19f;
            var store = new GameObject("Store");
            made.Add(store);
            for (int i = 0; i < 4; i++)
            {
                var slot = new GameObject("Slot_" + i);
                slot.transform.SetParent(store.transform, false);
                slot.transform.localPosition = new Vector3(i * 2f, 2f + i, 0f);
            }
            bank.slotsRoot = store.transform;
            var slots = bank.Slots();
            Assert.AreEqual(4, slots.Count);
            var at = bank.PlaceOf(1, 0, slots, out _);   // lane 1, position 0 = the 4th slot (lane 0 has 3 positions)
            Assert.AreEqual(new Vector3(6f, 5.19f, 0f).ToString(), at.ToString(), "on its slot, Item Height above it");
            var beyond = bank.PlaceOf(1, 1, slots, out _);
            Assert.AreEqual(go.transform.TransformPoint(new Vector3(-bank.pitch, 0.19f, -bank.laneSpacing)).ToString(), beyond.ToString(),
                            "beyond the slots: the straight lanes");
            var view = new ViewState();
            bank.DescribeView(view);
            Assert.AreEqual(bank.lanes * bank.laneCapacity, view.Places.Count, "every position is a place its items stand at");
            Assert.IsTrue(view.Places.Exists(p => p.at == at), "a slot of the store among them: its items there are not outside the bank");
        }

        [Test]
        public void AFloorZone_IsPaintedOverTheWideFloorUnderIt_FromAnyAngle()
        {
            var floor = new GameObject("Floor");
            var zone = new GameObject("Zone");
            try
            {
                zone.transform.position = new Vector3(0f, 0.03f, 0f);
                int OrderOf(GameObject go)
                {
                    go.AddComponent<UnityFloorZone>().Rebuild();
                    return go.transform.Find(UnityFloorZone.VisualChild + "/Fill").GetComponent<MeshRenderer>().sortingOrder;
                }
                int under = OrderOf(floor), over = OrderOf(zone);
                Assert.Less(under, over, "the lower slab first, whatever the distance to the camera");
                Assert.Less(over, 0, "and both before the captions");
            }
            finally { Object.DestroyImmediate(floor); Object.DestroyImmediate(zone); }
        }

        [Test]
        public void APaintedZoneHasOnlyItsLineAndASignOverIt()
        {
            var go = new GameObject("Zone");
            made.Add(go);
            var zone = go.AddComponent<UnityFloorZone>();
            zone.size = new Vector2(20f, 10f);
            zone.label = "Paint Shop";
            zone.style = UnityFloorZone.ZoneStyle.Painted;
            zone.caption = UnityFloorZone.CaptionPlace.Sign;
            zone.signHeight = 7f;
            zone.Rebuild();
            var visual = zone.Visual;
            Assert.IsNotNull(visual);
            Assert.IsNull(visual.Find("Fill"), "no fill");
            var sign = visual.Find("Sign");
            Assert.IsNotNull(sign, "a hanging sign");
            Assert.Greater(sign.position.y, 7f);
            Assert.IsNull(visual.Find("Caption"), "the name is on the sign, not on the floor");
            foreach (var t in visual.GetComponentsInChildren<Transform>(true))
                Assert.IsTrue((t.gameObject.hideFlags & HideFlags.DontSave) != 0, $"{t.name} is never saved");
        }

        [Test]
        public void AConcreteFloorShowsItsOwnTexture()
        {
            var floor = Make(PrimitiveType.Quad, "Floor", new Vector3(40f, 30f, 1f));
            var f = floor.AddComponent<SimuLeanFloor>();
            f.surface = SimuLeanFloor.Surface.Concrete;
            f.enabled = false; f.enabled = true;   // applies
            var block = new MaterialPropertyBlock();
            floor.GetComponent<Renderer>().GetPropertyBlock(block);
            Assert.AreSame(SimuLeanFloor.ConcreteTexture(), block.GetTexture("_BaseMap"));
        }

        [Test]
        public void TheShowcaseLookBuildsAVolumeAProbeAndTheOutsideGround()
        {
            var floor = Make(PrimitiveType.Quad, "Floor", new Vector3(60f, 40f, 1f));
            floor.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            floor.AddComponent<SimuLeanFloor>();
            var go = new GameObject("Showcase");
            made.Add(go);
            var look = go.AddComponent<ShowcaseLook>();
            var built = go.transform.Find(ShowcaseLook.BuiltChild);
            Assert.IsNotNull(built);
            var vol = built.GetComponentInChildren<Volume>();
            Assert.IsNotNull(vol, "a global volume");
            Assert.IsTrue(vol.isGlobal);
            Assert.IsNotNull(built.GetComponentInChildren<ReflectionProbe>(), "a reflection probe");
            var outside = built.Find("Outside");
            Assert.IsNotNull(outside, "the outside ground");
            Assert.Less(outside.position.y, floor.transform.position.y, "under the floor");
            Assert.AreSame(look, ShowcaseLook.Active);
            Assert.GreaterOrEqual(ShowcaseLook.ShowcaseRendererIndex(), 1, "SimuLean's pipeline has the showcase renderer (ambient occlusion) beside the default");
            Object.DestroyImmediate(look);
            Assert.IsNull(go.transform.Find(ShowcaseLook.BuiltChild), "nothing left when it is removed");
        }
    }
}
