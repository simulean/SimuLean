using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SimuLean.Serialization;
using SimuLean.Signals;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// An element whose carrier view parks (<c>itemCarrierAction = Park</c>) leaves an entering item's carrier standing at its
    /// park socket, head end towards the socket's +Z, rolls it to the exit park while the item is there, and brings it back
    /// when the item is done: to the transfer place, where the item slides across, then to the remount socket, where the item
    /// waits on it to leave. A bay's own trolley is shown only while no item stands on its slot. Misused settings are named.
    /// </summary>
    public class ParkedCarrierViewTests
    {
        private const string Bed = "HospitalBed/HospitalBed.fbx";
        private const string Theatre = "Theatre/Theatre.fbx";
        private const string Bay = "EdTreatmentBay/EdTreatmentBay.fbx";
        private static readonly Vector3 Far = new Vector3(400f, 0f, 400f);   // away from anything else in the scene

        private readonly List<GameObject> made = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var g in made) if (g != null) Object.DestroyImmediate(g);
            made.Clear();
            foreach (var c in carriers) if (c != null) Object.DestroyImmediate(c.gameObject);
            carriers.Clear();
        }

        // the beds the tests mount: parked ones stand at the scene root while their item is elsewhere
        private readonly List<Transform> carriers = new List<Transform>();

        private GameObject Keep(GameObject go) { made.Add(go); return go; }

        private static Transform Find(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform c in root) { var f = Find(c, name); if (f != null) return f; }
            return null;
        }

        private static float Flat(Vector3 a, Vector3 b) { Vector3 d = a - b; d.y = 0f; return d.magnitude; }

        // the theatre's element: the room model under it, its carrier view parking with the given settings
        private (ItemCarrier view, Transform room) TheatreElement(string parkAt, GameObject exitPark, string transferAt, string remountAt)
        {
            var element = Keep(new GameObject("Theatre 1"));
            element.transform.SetPositionAndRotation(Far, Quaternion.Euler(0f, 90f, 0f));
            var room = Object.Instantiate(LibraryModels.Load(Theatre), element.transform, false);
            element.AddComponent<UnityMultiServer>();   // the theatre: a Multi-Server, which lets its carrier view draw a patient
            var view = element.AddComponent<ItemCarrier>();
            view.itemCarrierAction = ItemCarrier.CarrierAction.Park;
            view.parkAt = parkAt; view.exitPark = exitPark; view.transferAt = transferAt; view.remountAt = remountAt;
            return (view, room.transform);
        }

        // a patient on a bed, arrived beside the given socket
        private (Item item, GameObject visual) PatientNear(Transform socket)
        {
            var p = Keep(GameObject.CreatePrimitive(PrimitiveType.Cube));
            p.name = "Patient";
            p.transform.localScale = new Vector3(0.5f, 0.25f, 1.7f);
            p.transform.position = socket.position + new Vector3(0.3f, 0.9f, 0.2f);
            ItemCarrier.Mount(p, LibraryModels.Load(Bed));
            carriers.Add(ItemCarrier.Of(p));
            return (new Item(0) { vItem = p }, p);
        }

        private static void Signal(ItemCarrier view, SignalKind kind, Item item)
            => ((ISignalSink)view).OnSignal(new SignalArgs(kind, null, item, default, default, 0));

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void ACarrierTakenOffAsItsItemEntersStandsAtTheCarrierPlaceHeadTowardsItsZ()
        {
            var (view, room) = TheatreElement("Place_Carrier_1", null, "", "");
            var socket = Find(room, "Place_Carrier_1");
            var (item, patient) = PatientNear(socket);
            var bed = ItemCarrier.Of(patient);

            Signal(view, SignalKind.ItemEntered, item);
            view.FinishLegs();
            Assert.IsNull(ItemCarrier.Of(patient), "the patient is off its bed (slid onto the table)");
            Assert.AreSame(bed, view.ParkedCarriers.Single(), "the bed is parked");
            Assert.AreEqual(0f, Flat(bed.position, socket.position), 0.01f, "at the park socket");
            Vector3 head = -bed.forward; head.y = 0f;
            Vector3 z = socket.forward; z.y = 0f;
            Assert.Greater(Vector3.Dot(head.normalized, z.normalized), 0.999f, "its head end towards the socket's +Z");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void ParkedCarrierRollsToTheExitParkWhileTheCaseRuns()
        {
            var exit = Keep(new GameObject("Exit Bay Park"));
            exit.transform.SetPositionAndRotation(Far + new Vector3(-6f, 0f, 2f), Quaternion.Euler(0f, 180f, 0f));
            var (view, room) = TheatreElement("Place_Carrier_1", exit, "", "");
            view.animateTransfers = true;
            var (item, patient) = PatientNear(Find(room, "Place_Carrier_1"));
            var bed = ItemCarrier.Of(patient);

            Signal(view, SignalKind.ItemEntered, item);
            view.UpdateView(0f);
            view.UpdateView(1.01f * ItemCarrier.GlideSeconds);
            Assert.AreEqual(0f, Flat(bed.position, Find(room, "Place_Carrier_1").position), 0.01f, "first at the park socket");
            view.UpdateView(2.02f * ItemCarrier.GlideSeconds);
            Assert.AreEqual(0f, Flat(bed.position, exit.transform.position), 0.01f, "then in the exit park");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void ByDefaultAParkedCarrierIsDrawnWhereItEndsAtOnce()
        {
            var exit = Keep(new GameObject("Exit Bay Park"));
            exit.transform.SetPositionAndRotation(Far + new Vector3(-6f, 0f, 2f), Quaternion.Euler(0f, 180f, 0f));
            var (view, room) = TheatreElement("Place_Carrier_1", exit, "", "");
            var (item, patient) = PatientNear(Find(room, "Place_Carrier_1"));
            var bed = ItemCarrier.Of(patient);

            Signal(view, SignalKind.ItemEntered, item);
            Assert.AreEqual(0f, Flat(bed.position, exit.transform.position), 0.01f, "the move takes no model time: no roll drawn");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void ADoneItemSlidesOntoItsCarrierAtTheTransferPlaceThenMovesToTheRemountSocket()
        {
            var exit = Keep(new GameObject("Exit Bay Park"));
            exit.transform.position = Far + new Vector3(-6f, 0f, 2f);
            var (view, room) = TheatreElement("Place_Carrier_1", exit, "Place_Carrier_2", "Place_Carrier_3");
            view.animateTransfers = true;
            var (item, patient) = PatientNear(Find(room, "Place_Carrier_1"));
            var bed = ItemCarrier.Of(patient);
            Signal(view, SignalKind.ItemEntered, item);
            view.FinishLegs();
            var table = Find(room, "Place_Occupant_Lie_0");
            patient.transform.position = table.position;   // its place draws it on the table

            Signal(view, SignalKind.ProcessEnded, item);
            float t = 10f, g = ItemCarrier.GlideSeconds;   // each step a little past a glide's end (float time)
            view.UpdateView(t);
            view.UpdateView(t + 1.01f * g);
            var transfer = Find(room, "Place_Carrier_2");
            Assert.AreEqual(0f, Flat(bed.position, transfer.position), 0.01f, "the bed comes to the transfer place first");
            Assert.AreEqual(0f, Flat(patient.transform.position, table.position), 0.01f, "the patient still on the table");
            Assert.IsTrue(ItemCarrier.DrawsItem(item), "the carrier view draws the patient now (its place does not)");
            view.UpdateView(t + 2.02f * g);
            Assert.AreSame(bed, ItemCarrier.Of(patient), "slid across: on its bed again");
            Assert.AreEqual(0f, Flat(bed.position, transfer.position), 0.01f, "the bed stood still for the slide");
            view.UpdateView(t + 3.03f * g);
            Assert.AreEqual(0f, Flat(bed.position, Find(room, "Place_Carrier_3").position), 0.01f, "then steps across to the exit door's axis");

            Signal(view, SignalKind.ItemExited, item);
            Assert.IsFalse(ItemCarrier.DrawsItem(item), "gone: its next place or carrier draws it");
            Assert.AreEqual(ItemCarrier.CarrierChild, bed.name);
            Assert.IsEmpty(view.ParkedCarriers);
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void AnItemWithoutARemountSocketGetsItsCarrierBackAsItLeaves()
        {
            var (view, room) = TheatreElement("", null, "", "");
            var (item, patient) = PatientNear(Find(room, "Place_Carrier_0"));
            var bed = ItemCarrier.Of(patient);
            Vector3 local = bed.localPosition;
            Signal(view, SignalKind.ItemEntered, item);
            view.FinishLegs();
            Assert.AreEqual(0f, Flat(bed.position, Find(room, "Place_Carrier_0").position), 0.01f, "parked at the first carrier place by default");

            Signal(view, SignalKind.ProcessEnded, item);
            Assert.AreSame(bed, view.ParkedCarriers.Single(), "stays parked while the item waits");
            Signal(view, SignalKind.ItemExited, item);
            Assert.AreSame(bed, ItemCarrier.Of(patient), "mounted again as it leaves");
            Assert.AreEqual(0f, Vector3.Distance(local, bed.localPosition), 1e-4f, "as it came");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void ABaysOwnTrolleyIsHiddenWhileAnItemOfTheElementStandsOnItsSlot()
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 50 };
            var src = new ElementConfig("src", "Source", "src");
            src.Set("mode", "Schedule");
            src.Set("arrivalsTable", new Dictionary<string, List<string>>
                { ["Time"] = new List<string> { "0" }, ["Name"] = new List<string> { "Patient" }, ["Q"] = new List<string> { "1" } });
            var bay = new ElementConfig("bay", "Queue", "bay");
            bay.Set("capacity", 1);
            c.Elements.Add(src); c.Elements.Add(bay);
            c.Connections.Add(new ConnectionConfig("src", "bay", "General"));
            var clock = new SimClock(1);
            var f = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
            f.BuildModel(c);
            f.StartModel();
            clock.AdvanceClock(1);
            var item = f.Find("bay").StatsCollector.ItemsInside.Single();

            var element = Keep(new GameObject("Majors"));
            element.transform.position = Far;
            var model = Object.Instantiate(LibraryModels.Load(Bay), element.transform, false);
            var trolley = Find(model.transform, ItemCarrier.OwnCarrierPart);
            var socket = Find(model.transform, "Place_Carrier_0");
            Assert.IsNotNull(trolley); Assert.IsNotNull(socket);
            var view = element.AddComponent<ItemCarrier>();
            view.OnRunStarted(f.Find("bay"));

            var patient = Keep(GameObject.CreatePrimitive(PrimitiveType.Cube));
            new GameObject(ItemCarrier.CarrierChild).transform.SetParent(patient.transform, false);   // it brings its own carrier
            item.vItem = patient;
            patient.transform.position = socket.position + Vector3.up;
            view.UpdateView(0f);
            Assert.IsFalse(trolley.gameObject.activeSelf, "the patient's own carrier stands on the slot: the bay's trolley hidden");
            patient.transform.position = socket.position + new Vector3(4f, 0f, 0f);
            view.UpdateView(0f);
            Assert.IsTrue(trolley.gameObject.activeSelf, "the slot empty: the bay's trolley shown");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void MisusedCarrierSettingsAreNamed()
        {
            var plain = Keep(new GameObject("Lounge"));
            plain.transform.position = Far + new Vector3(50f, 0f, 0f);
            var parkHere = plain.AddComponent<ItemCarrier>();
            parkHere.itemCarrierAction = ItemCarrier.CarrierAction.Park;
            StringAssert.Contains("no carrier place", string.Join(" ", parkHere.Problems()));

            var mount = Keep(new GameObject("Corridor"));
            mount.transform.position = Far + new Vector3(80f, 0f, 0f);
            var view = mount.AddComponent<ItemCarrier>();
            view.remountAt = "Place_Carrier_3";
            var problems = string.Join(" ", view.Problems());
            StringAssert.Contains("remountAt applies only with itemCarrierAction = Park", problems);

            var (ok, _) = TheatreElement("Place_Carrier_1", null, "Place_Carrier_2", "Place_Carrier_3");
            Assert.IsEmpty(ok.Problems(), "a theatre with its sockets is fine");
            var (typo, _) = TheatreElement("Place_Carrier_1", null, "", "Place_Carrier_9");
            StringAssert.Contains("remountAt = 'Place_Carrier_9' is no node", string.Join(" ", typo.Problems()));

            var queue = Keep(new GameObject("Waiting"));
            queue.transform.position = Far + new Vector3(0f, 0f, 30f);
            Object.Instantiate(LibraryModels.Load(Theatre), queue.transform, false);
            queue.AddComponent<UnityQueue>();
            var onQueue = queue.AddComponent<ItemCarrier>();
            onQueue.itemCarrierAction = ItemCarrier.CarrierAction.Park;
            onQueue.remountAt = "Place_Carrier_3";
            StringAssert.Contains("need a Multi-Server", string.Join(" ", onQueue.Problems()));
        }
    }
}
