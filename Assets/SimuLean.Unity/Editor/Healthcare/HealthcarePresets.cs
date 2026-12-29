using System.Collections.Generic;
using SimuLean.Resources;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Healthcare
{
    /// <summary>
    /// The healthcare library's ready-made objects (GameObject → SimuLean → Healthcare, the window's
    /// Presets), built on the existing elements: each preset is an element with its
    /// default behaviour and its look — a waiting list at home is a Queue drawn as a count, a home test a Delay with the
    /// virtual look, a consultation room a Multi-Server in the consultation box — plus the <see cref="UnityAgenda"/>. The
    /// <i>Outpatient Clinic</i> and the <i>Home Test Pathway</i> are composite presets: several elements placed already
    /// connected under one parent. Times are in model time units (set the clock's unit, e.g. hours). The pack's decoration
    /// rules (what dressing a scene puts beside an element by its role) are written on it.
    /// </summary>
    // a waiting area for a queue of patients that has no seats of its own: a row of seats behind it, facing it (the seats
    // face their +X: turned 90° they face the queue, −Z, and the row runs along its X)
    [SimuLeanDecor(SimuLeanPacks.Healthcare, "people-queue", "WaitingChairs/Seat_Row", Name = "seat", Side = "back", Gap = 0.4f,
                   Count = 4, RotY = 90f)]
    public static class HealthcarePresets
    {
        private const string Menu = SimuLeanRoles.MenuRoot + SimuLeanPacks.Healthcare + "/";
        private const string Consultation = "ConsultationBox/ConsultationBox.fbx";
        private const string Desk = "ReceptionDesk/ReceptionDesk.fbx";
        private const string Door = "HospitalDoor/HospitalDoor.fbx";   // entrances and exits: the hospital door

        // ------------------------------------------------------------------ arrivals and booking
        // (the Library folds them in families: the waiting areas under the Waiting Room, the rooms under the
        // Consultation Room, the steps away from the hospital under the Home Test, the pathways under the Outpatient Clinic,
        // the decoration under its first piece — [SimuLeanVariantOf(type, family)]: a family's first preset is its tile)

        [SimuLeanPresetIcon(Door)]
        [MenuItem(Menu + SimuLeanRoles.Arrivals + "/Patient Arrivals", false, 1)]
        private static void ArrivalsMenu(MenuCommand cmd) => Arrivals(cmd, "Arrivals");

        [SimuLeanPresetIcon(Desk)]
        [MenuItem(Menu + SimuLeanRoles.Arrivals + "/Clinic Agenda", false, 4)]
        private static void AgendaMenu(MenuCommand cmd) => Agenda(cmd, "Agenda");

        [SimuLeanPresetIcon("HospitalPeople/Patient.fbx")]
        [SimuLeanVariantOf(typeof(UnityQueue), "Waiting")]
        [MenuItem(Menu + SimuLeanRoles.Queues + "/Home Waiting List", false, 12)]
        private static void WaitingListMenu(MenuCommand cmd) => WaitingList(cmd, "Waiting List");

        // ------------------------------------------------------------------ waiting areas

        [SimuLeanPresetIcon("WaitingChairs/Seat_Row.fbx")]
        [SimuLeanVariantOf(typeof(UnityQueue), "Waiting")]
        [MenuItem(Menu + SimuLeanRoles.Queues + "/Waiting Room", false, 10)]
        private static void WaitingRoomMenu(MenuCommand cmd) => WaitingRoom(cmd, "Waiting Room", 6);

        [SimuLeanPresetIcon("HospitalPeople/Patient.fbx")]
        [SimuLeanVariantOf(typeof(UnityQueue), "Waiting")]
        [MenuItem(Menu + SimuLeanRoles.Queues + "/Waiting Line", false, 11)]
        private static void WaitingLineMenu(MenuCommand cmd) => WaitingLine(cmd, "Waiting Line");

        // ------------------------------------------------------------------ stations

        [SimuLeanPresetIcon(Desk)]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Reception Desk", false, 20)]
        private static void Reception(MenuCommand cmd) =>
            Sign(LibraryPresets.Station<UnityMultiServer>(cmd, "Reception Desk", s => s.capacity = 2, ("Reception desk", Desk)));

        [SimuLeanPresetIcon(Consultation)]
        [SimuLeanVariantOf(typeof(UnityMultiServer), "Rooms")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Consultation Room", false, 21)]
        private static void ConsultationMenu(MenuCommand cmd) => ConsultationRoom(cmd, "Consultation Room");

        [SimuLeanPresetIcon(Consultation)]
        [SimuLeanVariantOf(typeof(UnityDelay), "Away")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Home Test", false, 22)]
        private static void HomeTestMenu(MenuCommand cmd) => Virtual<UnityDelay>(cmd, "Home Test", "Home test (at home)",
            d => Constant(d.delayStrategy, 24));

        [SimuLeanPresetIcon(Consultation)]
        [SimuLeanVariantOf(typeof(UnityMultiServer), "Away")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Remote Report", false, 23)]
        private static void ReportMenu(MenuCommand cmd) => Virtual<UnityMultiServer>(cmd, "Report", "Report — not face to face",
            s => { s.capacity = 1; Constant(s.delayStrategy, 0.5f); });

        [SimuLeanPresetIcon(Consultation)]
        [SimuLeanVariantOf(typeof(UnityDelay), "Away")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Treatment at Home", false, 24)]
        private static void TreatmentMenu(MenuCommand cmd) => Virtual<UnityDelay>(cmd, "Treatment at Home", "Treatment at home",
            d => Constant(d.delayStrategy, 2160));

        [SimuLeanPresetIcon(Consultation)]
        [SimuLeanVariantOf(typeof(UnityMultiServer), "Rooms")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Triage", false, 25)]
        private static void TriageMenu(MenuCommand cmd) => Triage(cmd, "Triage");

        [SimuLeanPresetIcon(Consultation)]
        [SimuLeanVariantOf(typeof(UnityMultiServer), "Rooms")]
        [MenuItem(Menu + SimuLeanRoles.Stations + "/Diagnostic Test Room", false, 26)]
        private static void DiagnosticTestMenu(MenuCommand cmd) => DiagnosticTest(cmd, "Diagnostic Test");

        [SimuLeanPresetIcon(Door)]
        [MenuItem(Menu + SimuLeanRoles.Arrivals + "/Discharge", false, 2)]
        private static void DischargeMenu(MenuCommand cmd) => Discharge(cmd, "Discharge");

        // ------------------------------------------------------------------ equipment
        // (staff: the Operators team with the Doctor / Nurse look — a role is a look of the operator, not a preset)

        [SimuLeanPresetIcon(Consultation)]
        [MenuItem(Menu + SimuLeanRoles.Resources + "/Equipment Pool", false, 42)]
        private static void EquipmentMenu(MenuCommand cmd) => EquipmentPool(cmd, "Equipment Pool", 3);

        // ------------------------------------------------------------------ dashboard

        [SimuLeanPresetIcon(Desk)]
        [MenuItem(Menu + SimuLeanRoles.Analysis + "/Patient Dashboard", false, 50)]
        private static void DashboardMenu(MenuCommand cmd) => Dashboard(cmd);

        /// <summary>The library's healthcare charts (created once in <see cref="ChartFolder"/>): patients waiting per list,
        /// time in system (90th percentile) at the discharges, agenda slots booked, lead time to the appointment. They find the
        /// elements by name (the presets' names: *Waiting*, *Agenda*, *Line*, *List*, *Discharge*).</summary>
        public const string ChartFolder = "Assets/SimuLean.Unity/Charts/Healthcare";

        public static List<ChartDefinition> HealthcareCharts()
        {
            var specs = new (string file, string title, string stat, string objects)[]
            {
                ("PatientsWaiting", "Patients waiting", "content", "*Waiting*;*Agenda*;*Line*;*List*"),
                ("TimeInSystemP90", "Time in system — P90", "tally:time_in_system:p90", "*Discharge*"),
                ("AgendaSlotsBooked", "Agenda slots booked", "slots_booked", "*Agenda*"),
                ("LeadTime", "Lead time to the appointment", "lead_time_avg", "*Agenda*"),
            };
            if (!AssetDatabase.IsValidFolder(ChartFolder)) AssetDatabase.CreateFolder("Assets/SimuLean.Unity/Charts", "Healthcare");
            var list = new List<ChartDefinition>();
            foreach (var (file, title, stat, objects) in specs)
            {
                string path = $"{ChartFolder}/{file}.asset";
                var chart = AssetDatabase.LoadAssetAtPath<ChartDefinition>(path);
                if (chart == null)
                {
                    chart = ScriptableObject.CreateInstance<ChartDefinition>();
                    chart.spec = new SimuLean.Results.Charts.ChartQuery
                    {
                        Title = title, Kind = SimuLean.Results.Charts.ChartKind.Bar,
                        Y = new SimuLean.Results.Charts.ChartValue(SimuLean.Results.Charts.ChartSource.Statistic, stat, "element", objects),
                        GroupBy = SimuLean.Results.Charts.ChartGroup.Object, ValueLabels = true,
                    };
                    AssetDatabase.CreateAsset(chart, path);
                }
                list.Add(chart);
            }
            AssetDatabase.SaveAssets();
            return list;
        }

        /// <summary>A live dashboard with the healthcare charts (shown in the HUD's charts strip).</summary>
        public static GameObject Dashboard(MenuCommand cmd)
        {
            var go = Group(cmd, "Patient Dashboard");
            var d = go.AddComponent<UnityDashboard>();
            d.charts = HealthcareCharts();
            d.refreshSeconds = 2f;
            Selection.activeObject = go;
            return go;
        }

        // ------------------------------------------------------------------ decoration (no element: the hospital around the model)

        [SimuLeanPresetIcon("WaitingChairs/Seat_Table.fbx")]
        [MenuItem(Menu + SimuLeanRoles.Visuals + "/Floor Zone", false, 80)]
        private static void FloorZoneMenu(MenuCommand cmd) => FloorZone(cmd, "Waiting area", new Vector2(6f, 4f));

        [SimuLeanPresetIcon("HospitalBed/HospitalBed.fbx")]
        [MenuItem(Menu + SimuLeanRoles.Visuals + "/Hospital Bed", false, 81)]
        private static void BedMenu(MenuCommand cmd) => Decor(cmd, "Hospital Bed", "HospitalBed/HospitalBed.fbx");

        [SimuLeanPresetIcon("Stretcher/Stretcher.fbx")]
        [MenuItem(Menu + SimuLeanRoles.Visuals + "/Stretcher", false, 82)]
        private static void StretcherMenu(MenuCommand cmd) => Decor(cmd, "Stretcher", "Stretcher/Stretcher.fbx");

        [SimuLeanPresetIcon("Wheelchair/Wheelchair.fbx")]
        [MenuItem(Menu + SimuLeanRoles.Visuals + "/Wheelchair", false, 83)]
        private static void WheelchairMenu(MenuCommand cmd) => Decor(cmd, "Wheelchair", "Wheelchair/Wheelchair.fbx");

        [SimuLeanPresetIcon("WaitingChairs/Seat_Table.fbx")]
        [MenuItem(Menu + SimuLeanRoles.Visuals + "/Side Table", false, 84)]
        private static void TableMenu(MenuCommand cmd) => Decor(cmd, "Side Table", "WaitingChairs/Seat_Table.fbx");

        [SimuLeanPresetIcon("HospitalWall/HWall_Panel.fbx")]
        [MenuItem(Menu + SimuLeanRoles.Visuals + "/Partition Wall", false, 85)]
        private static void PartitionMenu(MenuCommand cmd) => Wall(cmd, "Partition Wall", 6f, Panel, null);

        [SimuLeanPresetIcon("HospitalWall/HWall_Glass.fbx")]
        [MenuItem(Menu + SimuLeanRoles.Visuals + "/Glass Partition", false, 86)]
        private static void GlassMenu(MenuCommand cmd) => Wall(cmd, "Glass Partition", 6f, GlassPanel, null);

        [SimuLeanPresetIcon("HospitalWall/HWall_Door.fbx")]
        [MenuItem(Menu + SimuLeanRoles.Visuals + "/Wall with Door", false, 87)]
        private static void DoorWallMenu(MenuCommand cmd) => Wall(cmd, "Wall with Door", 5f, Panel, DoorPanel);

        [SimuLeanPresetIcon("HospitalWall/HWall_Door.fbx")]
        [MenuItem(Menu + SimuLeanRoles.Visuals + "/Room Walls", false, 88)]
        private static void RoomMenu(MenuCommand cmd) => RoomWalls(cmd, "Room", 6f, 4f);

        private const string Panel = "HospitalWall/HWall_Panel.fbx", GlassPanel = "HospitalWall/HWall_Glass.fbx",
                             DoorPanel = "HospitalWall/HWall_Door.fbx", WallEnd = "HospitalWall/HWall_End.fbx";

        /// <summary>A run of the hospital wing kit (cut-away partitions, 1 m pieces) along its local +Z, with an optional
        /// centre piece (a door).</summary>
        public static GameObject Wall(MenuCommand cmd, string name, float length, string segment, string center)
        {
            var go = Group(cmd, name);
            var strip = go.AddComponent<UnityModularStrip>();
            strip.segmentLength = 1f;
            strip.length = length;
            strip.segment = Load(segment);
            strip.cap = Load(WallEnd);
            if (center != null) strip.center = Load(center);
            strip.Rebuild();
            Selection.activeObject = go;
            return go;
        }

        /// <summary>The walls of a room, <paramref name="width"/> × <paramref name="depth"/> m centred on the object, the door
        /// in the middle of the front wall (−Z); a station or a waiting area goes inside.</summary>
        public static GameObject RoomWalls(MenuCommand cmd, string name, float width, float depth)
        {
            var root = Group(cmd, name);
            var sub = new MenuCommand(root);
            void Side(string n, Vector3 at, float yaw, float len, string center)
            {
                var w = Wall(sub, n, len, Panel, center);
                w.transform.localPosition = at;
                w.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
                w.GetComponent<UnityModularStrip>().Rebuild();
            }
            Side("Front", new Vector3(-width / 2, 0f, -depth / 2), 90f, width, DoorPanel);
            Side("Back", new Vector3(-width / 2, 0f, depth / 2), 90f, width, null);
            Side("Left", new Vector3(-width / 2, 0f, -depth / 2), 0f, depth, null);
            Side("Right", new Vector3(width / 2, 0f, -depth / 2), 0f, depth, null);
            Selection.activeObject = root;
            return root;
        }

        /// <summary>A coloured, labelled area on the floor (<see cref="UnityFloorZone"/>).</summary>
        public static GameObject FloorZone(MenuCommand cmd, string label, Vector2 size)
        {
            var go = Group(cmd, label);
            var zone = go.AddComponent<UnityFloorZone>();
            zone.label = label;
            zone.size = size;
            zone.Rebuild();
            Selection.activeObject = go;
            return go;
        }

        /// <summary>A library model placed as decoration (nothing in the model), keeping its own import rotation / scale.</summary>
        public static GameObject Decor(MenuCommand cmd, string name, string model)
        {
            var asset = LibraryModels.LoadOrWarn(model, "healthcare presets");
            if (asset == null) return null;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            GameObjectUtility.SetParentAndAlign(go, cmd?.context as GameObject);
            go.transform.localRotation = asset.transform.localRotation;
            go.transform.localScale = asset.transform.localScale;
            go.name = name;
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            Selection.activeObject = go;
            return go;
        }

        // ------------------------------------------------------------------ composites

        [SimuLeanPresetIcon(Consultation)]
        [MenuItem(Menu + SimuLeanRoles.Templates + "/Pathways/Outpatient Clinic", false, 60)]
        private static void OutpatientClinicMenu(MenuCommand cmd) => OutpatientClinic(cmd);

        /// <summary>Arrivals → agenda (patients wait at home) → waiting room → consultation room (a doctor) → discharge.</summary>
        public static GameObject OutpatientClinic(MenuCommand cmd)
        {
            var root = Group(cmd, "Outpatient Clinic");
            PresetGroup.Mark(root);
            var sub = new MenuCommand(root);
            var arrivals = At(Arrivals(sub, "Arrivals"), 0f);
            var agenda = At(Agenda(sub, "Agenda"), 5f);
            var room = At(WaitingRoom(sub, "Waiting Room", 6), 10f);
            var visit = At(ConsultationRoom(sub, "Consultation Room"), 16f);
            var doctors = LibraryPresets.Team(sub, "Doctors", "doctor").GetComponent<UnityResourceTeam>();
            doctors.AddMembers(1);
            visit.GetComponent<UnityMultiServer>().processBy = new ProcessResourceUse { team = doctors };
            var done = At(Discharge(sub, "Discharge"), 22f);
            Connect(arrivals, agenda); Connect(agenda, room); Connect(room, visit); Connect(visit, done);
            Pathway(root);
            Selection.activeObject = root;
            return root;
        }

        [SimuLeanPresetIcon(Consultation)]
        [MenuItem(Menu + SimuLeanRoles.Templates + "/Pathways/Home Test Pathway", false, 61)]
        private static void HomeDiagnosticTestMenu(MenuCommand cmd) => HomeDiagnosticTest(cmd);

        /// <summary>
        /// Device desk (a device of the equipment pool goes home with the patient: released at the device return) → a stay
        /// at home → device return; an invalid test (10 %, drawn on entry to the desk) goes back to the desk's line, a valid
        /// one to the report (not face to face).
        /// </summary>
        public static GameObject HomeDiagnosticTest(MenuCommand cmd)
        {
            var root = Group(cmd, "Home Test Pathway");
            PresetGroup.Mark(root);
            var sub = new MenuCommand(root);
            var arrivals = At(Arrivals(sub, "Arrivals"), -5f);
            var line = At(WaitingLine(sub, "Device Desk Line"), 0f);
            var desk = At(LibraryPresets.Station<UnityMultiServer>(sub, "Device Desk", s => { s.capacity = 1; Constant(s.delayStrategy, 0.25f); },
                                                               ("Reception desk", Desk)), 5f);
            var home = At(Virtual<UnityDelay>(sub, "Home Test", "Home test (at home)", d => Constant(d.delayStrategy, 24)), 10f);
            var back = At(LibraryPresets.Station<UnityMultiServer>(sub, "Device Return", s => { s.capacity = 1; Constant(s.delayStrategy, 0.1f); },
                                                               ("Reception desk", Desk)), 15f);
            var report = At(Virtual<UnityMultiServer>(sub, "Report", "Report — not face to face", s => Constant(s.delayStrategy, 0.5f)), 20f);
            var pool = EquipmentPool(sub, "Home Monitors", 3).GetComponent<UnityResourceTeam>();

            var deskEl = desk.GetComponent<UnityMultiServer>();
            deskEl.entryLabels = new List<string> { "tests = (tests ?? 0) + 1", "valid = rand() < 0.9" };
            deskEl.processBy = new ProcessResourceUse { team = pool, release = ProcessRelease.AtElement, releaseAt = back.GetComponent<SElement>() };
            var backEl = back.GetComponent<UnityMultiServer>();
            backEl.outputStrategy.strategyType = OutputStrategyType.Expression;
            backEl.outputStrategy.routingExpression = "item.valid ? 0 : 1";
            Connect(arrivals, line); Connect(line, desk); Connect(desk, home); Connect(home, back);
            Connect(back, report); Connect(back, line);   // 0 = valid → report, 1 = repeat
            Pathway(root);                                 // last: the arrows follow every connection
            Selection.activeObject = root;
            return root;
        }

        [SimuLeanPresetIcon(Consultation)]
        [MenuItem(Menu + SimuLeanRoles.Templates + "/Pathways/Follow-up Loop", false, 62)]
        private static void FollowUpLoopMenu(MenuCommand cmd) => FollowUpLoop(cmd);

        /// <summary>
        /// Treatment at home → review visit (a doctor); at each review visit 60 % continue the treatment (back home), the others
        /// are discharged — `reviews` counts the visits, `continue` is drawn on entry to the review (route on it).
        /// </summary>
        public static GameObject FollowUpLoop(MenuCommand cmd)
        {
            var root = Group(cmd, "Follow-up Loop");
            PresetGroup.Mark(root);
            var sub = new MenuCommand(root);
            var arrivals = At(Arrivals(sub, "Arrivals"), 0f);
            var treatment = At(Virtual<UnityDelay>(sub, "Treatment at Home", "Treatment at home", d => Constant(d.delayStrategy, 2160)), 5f);
            var line = At(WaitingLine(sub, "Review Line"), 10f);
            var review = At(ConsultationRoom(sub, "Review"), 15f);
            var done = At(Discharge(sub, "Discharge"), 21f);
            var r = review.GetComponent<UnityMultiServer>();
            Constant(r.delayStrategy, 0.33f);
            r.entryLabels = new List<string> { "reviews = (reviews ?? 0) + 1", "continue = rand() < 0.6" };
            r.outputStrategy.strategyType = OutputStrategyType.Expression;
            r.outputStrategy.routingExpression = "item.continue ? 1 : 0";
            Connect(arrivals, treatment); Connect(treatment, line); Connect(line, review);
            Connect(review, done); Connect(review, treatment);   // 0 = discharge, 1 = another round of treatment
            Pathway(root);
            Selection.activeObject = root;
            return root;
        }

        // ------------------------------------------------------------------ builders (public: composites and tests)

        /// <summary>A triage station: a nurse assigns the triage level on entry (1 = most urgent; 10 / 30 / 60 %) — route
        /// on <c>item.triage</c> or order a list by it.</summary>
        public static GameObject Triage(MenuCommand cmd, string name) =>
            Sign(LibraryPresets.Station<UnityMultiServer>(cmd, name, s =>
            {
                s.capacity = 1;
                Constant(s.delayStrategy, 0.1f);
                s.entryLabels = new List<string> { "triage = pick(0.1, 1, 0.3, 2, 0.6, 3)" };
            }, ("Consultation box", Consultation)));

        /// <summary>A diagnostic test in the hospital: the room and its devices (an equipment pool of 2, the station's process
        /// team, free at the end of the test).</summary>
        public static GameObject DiagnosticTest(MenuCommand cmd, string name)
        {
            var go = LibraryPresets.Station<UnityMultiServer>(cmd, name, s => { s.capacity = 2; Constant(s.delayStrategy, 0.5f); },
                                                               ("Consultation box", Consultation));
            var devices = EquipmentPool(new MenuCommand(go), name + " Devices", 2).GetComponent<UnityResourceTeam>();
            go.GetComponent<UnityMultiServer>().processBy = new ProcessResourceUse { team = devices };
            Sign(go);
            Selection.activeObject = go;
            return go;
        }


        /// <summary>Patients arriving (referrals, walk-ins…): a source of patients through the hospital door, crossed along
        /// the flow — the building's inside towards +X, where they walk on.</summary>
        public static GameObject Arrivals(MenuCommand cmd, string name)
        {
            var go = Element<UnitySource>(cmd, name, out var src);
            var patient = LibraryModels.Load(LibraryPresets.Items + "Patient.prefab");
            if (patient != null) src.itemPrefab = patient;
            src.separation = 0.7f;
            src.mode = SourceMode.InterArrival;          // referrals keep arriving (a schedule table is one click away)
            src.interArrivalDistribution = new RandomProcessConfig { strategyType = RandomProcessType.Exponential, exponentialRate = 1 };
            AddModel(go, -90f, ("Hospital door", Door));   // its inside (−Z) turned to +X
            go.AddComponent<SlidingDoorView>();
            Selection.activeObject = go;
            return go;
        }

        public static GameObject Agenda(MenuCommand cmd, string name)
        {
            var go = Element<UnityAgenda>(cmd, name, out _);
            Look(go, StationModel.Look.Virtual, "Agenda — patients at home until their appointment");
            Label(go, "{n} booked (at home)", hide: true);
            Selection.activeObject = go;
            return go;
        }

        public static GameObject WaitingList(MenuCommand cmd, string name)
        {
            var go = Element<UnityQueue>(cmd, name, out var q);
            q.capacity = 100000;
            Look(go, StationModel.Look.Virtual, "At home");
            Label(go, "{n} waiting at home", hide: true);
            Selection.activeObject = go;
            return go;
        }

        public static GameObject WaitingRoom(MenuCommand cmd, string name, int seats)
        {
            const float seatPitch = 0.6f, endCap = 0.06f;
            var go = Element<UnityQueue>(cmd, name, out var q);
            q.capacity = seats;
            var row = new GameObject("Chairs");
            row.transform.SetParent(go.transform, false);
            // the kit runs along its +Z (a strip) with the seats facing its +X: turned +90 so the row runs along the queue's
            // +X (its flow) and the seats face its front, −Z (the model frame), centred
            float length = seats * seatPitch + 2 * endCap;
            row.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            row.transform.localPosition = new Vector3(-length * 0.5f, 0f, 0f);
            var strip = row.AddComponent<UnityModularStrip>();
            strip.combine = false;                       // keeps each seat's seat place
            strip.segmentLength = seatPitch;
            strip.length = length;
            strip.segment = Load("WaitingChairs/Seat_Row.fbx");
            strip.cap = Load("WaitingChairs/Seat_End.fbx");
            strip.Rebuild();
            Selection.activeObject = go;
            return go;
        }

        public static GameObject WaitingLine(MenuCommand cmd, string name)
        {
            var go = Element<UnityQueue>(cmd, name, out var q);
            q.capacity = 100000;
            q.layoutMode = QueueLayoutMode.Line;
            q.lineLength = 4f;
            q.showFootprint = false;
            q.ApplyFootprintVisibility();
            // its outline on the floor, as an accumulation lane's: where the line stands, the exit chevron at the head
            var marking = new GameObject("Marking");
            marking.transform.SetParent(go.transform, false);
            var paint = marking.AddComponent<UnityLaneMarking>();
            paint.width = 1.0f;
            var material = AssetDatabase.LoadAssetAtPath<Material>("Assets/SimuLean.Unity/Art/Floor/LaneMarking.mat");
            if (material != null) marking.GetComponent<MeshRenderer>().sharedMaterial = material;
            q.FitLineMarking();
            Selection.activeObject = go;
            return go;
        }

        public static GameObject ConsultationRoom(MenuCommand cmd, string name) =>
            Sign(LibraryPresets.Station<UnityMultiServer>(cmd, name, s => s.capacity = 1, ("Consultation box", Consultation)));

        public static GameObject Discharge(MenuCommand cmd, string name)
        {
            var go = Element<UnitySink>(cmd, name, out var sink);
            sink.tallies = new List<string> { "time_in_system = age" };
            AddModel(go, 90f, ("Hospital door", Door));    // its inside (−Z) turned to −X, where the patients come from
            go.AddComponent<SlidingDoorView>();
            Selection.activeObject = go;
            return go;
        }

        /// <summary>Devices lent to patients (a team without travel; members named after it). Use it as a station's process
        /// team with the release <i>At Element</i> (the device return).</summary>
        public static GameObject EquipmentPool(MenuCommand cmd, string name, int devices)
        {
            var go = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(go, cmd?.context as GameObject);
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            var team = go.AddComponent<UnityResourceTeam>();
            team.teamName = name;
            team.travel = TeamTravel.Abstract;   // devices do not move
            team.showMembers = false;
            team.AddMembers(devices);
            Selection.activeObject = go;
            return go;
        }

        /// <summary>An element with the virtual look (a step done elsewhere or not face to face) and a caption.</summary>
        public static GameObject Virtual<T>(MenuCommand cmd, string name, string caption, System.Action<T> setup) where T : SElement
        {
            var go = Element<T>(cmd, name, out var element);
            setup?.Invoke(element);
            Look(go, StationModel.Look.Virtual, caption);
            Selection.activeObject = go;
            return go;
        }

        // ------------------------------------------------------------------ helpers

        private static GameObject Element<T>(MenuCommand cmd, string name, out T element) where T : SElement
        {
            var go = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(go, cmd?.context as GameObject);
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            element = go.AddComponent<T>();
            if (go.GetComponent<SElementConnectionGizmo>() == null) go.AddComponent<SElementConnectionGizmo>();
            return go;
        }

        private static void Look(GameObject go, StationModel.Look look, string caption)
        {
            var sm = go.GetComponent<StationModel>();
            if (sm == null) sm = go.AddComponent<StationModel>();
            sm.look = look;
            sm.virtualCaption = caption;
            sm.ApplyLook();
        }

        /// <summary>The room's sign: its name over it, facing the camera (a door sign; rename the GameObject to change it).</summary>
        public static GameObject Sign(GameObject go)
        {
            var label = go.AddComponent<UnityElementLabel>();
            label.text = "{name}";
            label.height = 2.75f;
            label.characterSize = 0.045f;
            Selection.activeObject = go;
            return go;
        }

        private static void Label(GameObject go, string text, bool hide)
        {
            var label = go.AddComponent<UnityElementLabel>();
            label.text = text;
            label.hideItems = hide;
        }

        private static void AddModel(GameObject go, params (string label, string path)[] models) => AddModel(go, 0f, models);

        private static void AddModel(GameObject go, float yaw, params (string label, string path)[] models)
        {
            var sm = go.AddComponent<StationModel>();
            sm.modelYaw = yaw;
            foreach (var (label, path) in models)
            {
                var model = LibraryModels.LoadOrWarn(path, "healthcare presets");
                if (model != null) sm.options.Add(new StationModel.Option { name = label, model = model });
            }
            sm.selected = 0;
            sm.Rebuild();
        }

        private static GameObject Group(MenuCommand cmd, string name)
        {
            var go = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(go, cmd?.context as GameObject);
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            return go;
        }

        // a composite runs along +X, its elements unturned (the model frame: the doors' inside, the desks' public side and
        // the boxes' curtains face −Z, the side the view sees)
        private static GameObject At(GameObject go, float x)
        {
            go.transform.localPosition = new Vector3(x, 0f, 0f);
            return go;
        }

        /// <summary>Floor arrows along the composite's connections (a child, so the composite stays a plain group).</summary>
        private static void Pathway(GameObject root)
        {
            var go = new GameObject("Pathway Arrows");
            go.transform.SetParent(root.transform, false);
            // they are drawn when the component is enabled: with no root yet, along the connections of the whole scene
            go.SetActive(false);
            go.AddComponent<UnityPathwayArrows>().root = root.transform;
            go.SetActive(true);
        }

        private static void Connect(GameObject from, GameObject to)
        {
            var a = from.GetComponent<SElement>();
            var b = to.GetComponent<SElement>();
            if (a == null || b == null) return;
            if (a.nextElements == null) a.nextElements = new List<SElement>();
            a.nextElements.Add(b);
        }

        private static void Constant(RandomProcessConfig r, float value)
        {
            r.strategyType = RandomProcessType.Constant;
            r.constantValue = value;
        }

        private static GameObject Load(string path) => LibraryModels.Load(path);
    }
}
