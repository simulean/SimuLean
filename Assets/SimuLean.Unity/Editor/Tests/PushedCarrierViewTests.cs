using System.Collections.Generic;
using NUnit.Framework;
using SimuLean.Resources;
using SimuLean.Serialization;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// A person pushes a carrier (a stretcher, a bed: a model with a <c>DriverSocket</c>) standing at its driver socket, the
    /// foot end ahead — or, on a move into an element whose carrier view says <c>carrierLead = Head</c>, the head end ahead
    /// and the person at the foot end. The person held with an item by its process job (release AtElement: a paramedic crew)
    /// is the one drawn pushing it, and walks the empty carrier back when the item is put on another.
    /// </summary>
    public class PushedCarrierViewTests
    {
        private const string Stretcher = "Stretcher/Stretcher.fbx";
        private const string Bed = "HospitalBed/HospitalBed.fbx";
        private const string PersonPrefab = "Assets/SimuLean.Unity/Prefabs/ResourceMembers/Operator.prefab";

        private readonly List<GameObject> made = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var g in made) if (g != null) Object.DestroyImmediate(g);
            made.Clear();
        }

        private T Keep<T>(T go) where T : Object { if (go is GameObject g) made.Add(g); return go; }

        private UnityVehicleAnimator Person(TaskExecutor member, Vector3 at, float yaw)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PersonPrefab);
            Assert.IsNotNull(prefab, PersonPrefab);
            var person = Keep(Object.Instantiate(prefab));
            var view = person.GetComponent<UnityVehicleAnimator>() ?? person.AddComponent<UnityVehicleAnimator>();
            view.Bind(member, null, Vector3.zero);
            person.transform.SetPositionAndRotation(at, Quaternion.Euler(0f, yaw, 0f));
            return view;
        }

        // a patient (a box lying along Z) on a carrier of the library
        private GameObject Patient(string carrier, Vector3 at, float yaw)
        {
            var p = Keep(GameObject.CreatePrimitive(PrimitiveType.Cube));
            p.name = "Patient";
            p.transform.localScale = new Vector3(0.5f, 0.25f, 1.7f);
            p.transform.SetPositionAndRotation(at + Vector3.up * 0.9f, Quaternion.Euler(0f, yaw, 0f));
            var model = LibraryModels.Load(carrier);
            Assert.IsNotNull(model, carrier);
            ItemCarrier.Mount(p, model);
            Assert.IsNotNull(ItemCarrier.Of(p), "mounted");
            return p;
        }

        private static Transform Find(Transform root, string name)
        {
            if (root.name == name) return root;
            foreach (Transform c in root) { var f = Find(c, name); if (f != null) return f; }
            return null;
        }

        private static float Flat(Vector3 a, Vector3 b) { Vector3 d = a - b; d.y = 0f; return d.magnitude; }

        private static Vector3 FlatForward(Transform t) { Vector3 f = t.forward; f.y = 0f; return f.normalized; }

        // one patient carried by a porter from a cell to a queue: the clock while the porter travels loaded
        private static (SimClock clock, TaskExecutor member, double moving) CarryingMember()
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 7, MaxSimulationTime = 40 };
            var src = new ElementConfig("src", "Source", "src");
            src.Set("mode", "Schedule");
            src.Set("arrivalsTable", new Dictionary<string, List<string>>
                { ["Time"] = new List<string> { "0" }, ["Name"] = new List<string> { "Patient" }, ["Q"] = new List<string> { "1" } });
            c.Elements.Add(src);
            var cell = new ElementConfig("cell", "Queue", "cell");
            cell.Set("capacity", 10);
            c.Elements.Add(cell);
            var q = new ElementConfig("q", "Queue", "q");
            q.Set("capacity", 1);
            q.Set("transportBy.team", "porters");
            q.Set("transportBy.travelTime", "Constant~4");
            q.Set("transportBy.loadTime", "Constant~1");
            q.Set("transportBy.unloadTime", "Constant~1");
            c.Elements.Add(q);
            c.Elements.Add(new ElementConfig("sink", "Sink", "sink"));
            foreach (var (a, b) in new[] { ("src", "cell"), ("cell", "q"), ("q", "sink") })
                c.Connections.Add(new ConnectionConfig(a, b, "General"));
            var team = new ResourceTeamConfig { Id = "porters", Name = "porters" };
            team.Members.Add(new ResourceMemberConfig { Name = "p1" });
            c.ResourceTeams.Add(team);
            var clock = new SimClock(7);
            var f = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
            f.BuildModel(c);
            f.StartModel();
            var member = f.Executors[0];
            for (double t = 0; t <= 20; t += 0.1)
            {
                clock.AdvanceClock(t);
                if (member.Carried.Count > 0 && member.CurrentLeg != null) return (clock, member, t);
            }
            Assert.Fail("the porter never travels loaded");
            return default;
        }

        // a crew taken with the patient at 'crew' (release AtElement 'done'): the clock while the patient waits in 'wait'
        private static (SimuLean.Headless.HeadlessModelFactory model, TaskExecutor member, Item item) HeldCrew()
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 50 };
            var src = new ElementConfig("src", "Source", "src");
            src.Set("mode", "Schedule");
            src.Set("arrivalsTable", new Dictionary<string, List<string>>
                { ["Time"] = new List<string> { "0" }, ["Name"] = new List<string> { "Patient" }, ["Q"] = new List<string> { "1" } });
            var crew = new ElementConfig("crew", "MultiServer", "crew");
            crew.Set("capacity", 1); crew.Set("delayStrategy.strategyType", "Constant"); crew.Set("delayStrategy.constantValue", 1.0);
            crew.Set("processBy.team", "paramedics");
            crew.Set("processBy.release", "AtElement");
            crew.Set("processBy.releaseAt", "done");
            var wait = new ElementConfig("wait", "Delay", "wait");
            wait.Set("delayStrategy.strategyType", "Constant"); wait.Set("delayStrategy.constantValue", 10.0);
            var done = new ElementConfig("done", "Queue", "done");
            done.Set("capacity", 10);
            c.Elements.Add(src); c.Elements.Add(crew); c.Elements.Add(wait); c.Elements.Add(done);
            foreach (var (a, b) in new[] { ("src", "crew"), ("crew", "wait"), ("wait", "done") })
                c.Connections.Add(new ConnectionConfig(a, b, "General"));
            var team = new ResourceTeamConfig { Id = "paramedics", Name = "paramedics" };
            team.Members.Add(new ResourceMemberConfig { Name = "p1" });
            c.ResourceTeams.Add(team);
            var clock = new SimClock(1);
            var f = new SimuLean.Headless.HeadlessModelFactory(clock, enableLogging: false);
            f.BuildModel(c);
            f.StartModel();
            clock.AdvanceClock(5);
            var uses = ((IResourceUser)f.Find("crew")).Resources;
            var member = f.Executors[0];
            var item = uses.TravelingWith(member);
            Assert.IsNotNull(item, "the crew travels with the patient while it waits");
            return (f, member, item);
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void APersonCarryingAPatientOnAStretcherPushesItFromItsDriverSocketFootFirst()
        {
            var (_, member, moving) = CarryingMember();
            var view = Person(member, new Vector3(2f, 0f, 3f), 90f);
            var patient = Patient(Stretcher, new Vector3(-5f, 0f, 0f), 0f);
            member.Carried[0].vItem = patient;

            view.Animate(moving, 1);
            var carrier = ItemCarrier.Of(patient);
            var driver = Find(carrier, ItemCarrier.DriverSocket);
            Assert.AreEqual(0f, Flat(driver.position, view.transform.position), 0.02f, "the porter stands at the stretcher's driver socket");
            Assert.Greater(Vector3.Dot(FlatForward(carrier), FlatForward(view.transform)), 0.999f, "its foot end (+Z) goes first");
            Assert.AreEqual(view.transform.position.y, carrier.position.y, 0.01f, "the stretcher on the floor he walks on");
            Assert.IsTrue(view.PushesCarrier && view.PushesLoad, "he pushes it");
            Assert.IsTrue(PersonAnimator.Pushing(false, true, view), "with the push walk");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void TheHeadLeadPutsThePersonBeyondTheFootEndAtTheDriversGap()
        {
            var stretcher = Keep(Object.Instantiate(LibraryModels.Load(Stretcher)));
            stretcher.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            Assert.IsTrue(ItemCarrier.DriverPoint(stretcher.transform, ItemCarrier.CarrierLead.Foot, out Vector3 driver));
            Assert.IsTrue(ItemCarrier.DriverPoint(stretcher.transform, ItemCarrier.CarrierLead.Head, out Vector3 foot));
            Bounds b = default; bool any = false;
            foreach (var r in stretcher.GetComponentsInChildren<Renderer>()) { if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds); }
            Assert.Less(driver.z, b.min.z, "the driver socket is behind the head end");
            Assert.Greater(foot.z, b.max.z, "the head lead's place is beyond the foot end");
            Assert.AreEqual(b.min.z - driver.z, foot.z - b.max.z, 0.01f, "at the same gap");
            Assert.AreEqual(driver.x, foot.x, 1e-4f);
        }

        [Test]
        public void TheLeadOfAMoveIsTheOneOfTheElementItGoesInto()
        {
            var (model, _, item) = HeldCrew();
            var wait = model.Find("wait");
            wait.Location = "Bay 3";
            var view = Keep(new GameObject("Bay")).AddComponent<ItemCarrier>();
            view.carrierLead = ItemCarrier.CarrierLead.Head;
            view.OnRunStarted(wait);
            Assert.AreEqual(ItemCarrier.CarrierLead.Head, ItemCarrier.LeadInto("Bay 3"), "into the bay: head first");
            Assert.AreEqual(ItemCarrier.CarrierLead.Foot, ItemCarrier.LeadInto("Corridor"), "elsewhere: foot first");
            Assert.AreEqual(ItemCarrier.CarrierLead.Head, ItemCarrier.LeadAt(item), "the patient in the bay");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void ACrewHeldWithItsPatientIsDrawnPushingItsStretcherWhereverItsPlaceDrawsIt()
        {
            var (_, member, item) = HeldCrew();
            var view = Person(member, new Vector3(20f, 0f, 20f), 0f);
            var patient = Patient(Stretcher, new Vector3(5f, 0f, -2f), 30f);
            item.vItem = patient;

            view.Animate(5, 1);
            var carrier = ItemCarrier.Of(patient);
            var driver = Find(carrier, ItemCarrier.DriverSocket);
            Assert.AreEqual(0f, Flat(driver.position, view.transform.position), 0.02f, "the crew at the stretcher's driver socket");
            Assert.Greater(Vector3.Dot(FlatForward(carrier), FlatForward(view.transform)), 0.999f, "facing its foot end");
            Assert.IsTrue(view.PushesCarrier, "pushing it");

            patient.transform.position += new Vector3(3f, 0f, 4f);   // its next place draws it there
            view.Animate(5, 1);
            Assert.AreEqual(0f, Flat(Find(carrier, ItemCarrier.DriverSocket).position, view.transform.position), 0.02f, "and follows it");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void ACrewHeldInAnElementWithAHeadLeadStandsAtTheFootEndFacingTheHead()
        {
            var (model, member, item) = HeldCrew();
            var bay = Keep(new GameObject("Bay")).AddComponent<ItemCarrier>();
            bay.carrierLead = ItemCarrier.CarrierLead.Head;
            bay.OnRunStarted(model.Find("wait"));
            var view = Person(member, new Vector3(20f, 0f, 20f), 0f);
            var patient = Patient(Stretcher, new Vector3(5f, 0f, -2f), 0f);
            item.vItem = patient;

            view.Animate(5, 1);
            var carrier = ItemCarrier.Of(patient);
            Assert.IsTrue(ItemCarrier.DriverPoint(carrier, ItemCarrier.CarrierLead.Head, out Vector3 foot));
            Assert.AreEqual(0f, Flat(carrier.TransformPoint(foot), view.transform.position), 0.02f, "at the foot end");
            Assert.Greater(Vector3.Dot(-FlatForward(carrier), FlatForward(view.transform)), 0.999f, "facing the head end, which leads");
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void AStretcherSwappedForAnotherCarrierIsWalkedBackEmptyByItsCrew()
        {
            var (_, member, item) = HeldCrew();
            var view = Person(member, new Vector3(20f, 0f, 20f), 0f);
            var patient = Patient(Stretcher, new Vector3(5f, 0f, -2f), 0f);
            item.vItem = patient;
            view.Animate(5, 1);
            var stretcher = ItemCarrier.Of(patient);
            made.Add(stretcher.gameObject);   // walked back empty: no longer under the patient

            ItemCarrier.Mount(patient, LibraryModels.Load(Bed));   // the slide transfer onto the bay's bed
            Assert.AreEqual("HospitalBed", ItemCarrier.Of(patient).GetComponent<ItemCarrier.CarrierSource>().source.name, "the patient on the bed");
            Assert.AreSame(stretcher, view.EmptyCarrier, "the crew keeps its stretcher, empty");
            Assert.IsNull(stretcher.parent, "no longer under the patient");

            view.transform.position = new Vector3(-3f, 0f, 7f);
            view.Animate(5, 1);
            Assert.AreEqual(0f, Flat(Find(stretcher, ItemCarrier.DriverSocket).position, view.transform.position), 0.02f,
                            "pushed by the crew, not left at the bed");
            Assert.IsTrue(view.PushesCarrier);
        }

        [RequiresPack(SimuLeanPacks.Healthcare)]
        [Test]
        public void ACarrierNoOnePushesIsRemovedWhenTakenOff()
        {
            var patient = Patient(Stretcher, Vector3.zero, 0f);
            var stretcher = ItemCarrier.Of(patient);
            ItemCarrier.TakeOff(patient);
            Assert.IsTrue(stretcher == null, "destroyed");
        }
    }
}
