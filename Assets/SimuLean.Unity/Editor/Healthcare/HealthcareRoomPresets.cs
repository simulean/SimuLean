using System.Collections.Generic;
using SimuLean.Resources;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Healthcare
{
    /// <summary>
    /// Room presets of the healthcare library (GameObject → SimuLean → Healthcare → Templates → Rooms): a whole room already wired —
    /// the element with its library models and their places, the hospital-kit shell with its door, a floor zone, the
    /// room's sign and, where the room needs one, the team that serves it — so modelling is placing rooms and connecting
    /// the flow. Each room is a plain group: its element is the one child to connect, it stands unturned at the group's
    /// origin (the model frame: the door, the curtains and the bays' open side face −Z) and its way in and out are at the
    /// door, so people come in and leave by it (the service rule, architecture §4.7). Bay rows are open at the front onto
    /// the corridor, as the bays' curtains are. Times are in model time units, read as hours, as the other healthcare
    /// presets. Only existing library models; a bed of the ward row gets its lying and staff places as scene nodes.
    /// </summary>
    public static class HealthcareRoomPresets
    {
        private const string Menu = SimuLeanRoles.MenuRoot + SimuLeanPacks.Healthcare + "/" + SimuLeanRoles.Templates + "/Rooms/";
        private const string Consultation = "ConsultationBox/ConsultationBox.fbx", MajorsBay = "EdTreatmentBay/EdTreatmentBay.fbx",
                             PreOpBay = "PreOpBay/PreOpBay.fbx", PacuBay = "PacuBay/PacuBay.fbx", XRay = "XRayRoom/XRayRoom.fbx",
                             Theatre = "Theatre/Theatre.fbx", Bed = "HospitalBed/HospitalBed.fbx", Chairs = "WaitingChairs/Seat_Row.fbx";

        /// <summary>Bays of a bay row placed from the menu (<see cref="BayRow"/> takes any number).</summary>
        public const int DefaultBays = 4;

        /// <summary>Beds of a ward row placed from the menu (<see cref="WardBedRow"/> takes any number).</summary>
        public const int DefaultBeds = 6;

        // ------------------------------------------------------------------ menu

        [SimuLeanPresetIcon(Chairs)]
        [SimuLeanPresetDescription("A waiting room with 12 seats: a Queue over a row of chairs inside hospital walls with a door.")]
        [MenuItem(Menu + "Small Waiting Room", false, 100)]
        private static void SmallWaitingRoomMenu(MenuCommand cmd) => WaitingRoom(cmd, "Small Waiting Room", 12);

        [SimuLeanPresetIcon(Chairs)]
        [SimuLeanPresetDescription("A waiting room with 24 seats: a Queue over two rows of chairs inside hospital walls with a door.")]
        [MenuItem(Menu + "Large Waiting Room", false, 101)]
        private static void LargeWaitingRoomMenu(MenuCommand cmd) => WaitingRoom(cmd, "Large Waiting Room", 24);

        [SimuLeanPresetIcon(Consultation)]
        [SimuLeanPresetDescription("A consultation box in its room: a Multi-Server, a doctor seated at the desk, the patient on the couch.")]
        [MenuItem(Menu + "Consultation Box", false, 102)]
        private static void ConsultationBoxMenu(MenuCommand cmd) => ConsultationBox(cmd, "Consultation Box");

        [SimuLeanPresetIcon(Consultation)]
        [SimuLeanPresetDescription("A triage room: a nurse assigns item.triage (1 = most urgent) on entry.")]
        [MenuItem(Menu + "Triage Room", false, 103)]
        private static void TriageRoomMenu(MenuCommand cmd) => TriageRoom(cmd, "Triage Room");

        [SimuLeanPresetIcon(MajorsBay)]
        [SimuLeanPresetDescription("A row of emergency treatment bays (one Multi-Server, a patient per bay on its trolley) and their nurses.")]
        [MenuItem(Menu + "Majors Bay Row", false, 104)]
        private static void MajorsMenu(MenuCommand cmd) => BayRow(cmd, "Majors Bay Row", "Majors", MajorsBay, DefaultBays, "Majors Nurses", 2, 2f);

        [SimuLeanPresetIcon(MajorsBay)]
        [SimuLeanPresetDescription("A resuscitation bay in its own room, with a team of two.")]
        [MenuItem(Menu + "Resus Bay", false, 105)]
        private static void ResusMenu(MenuCommand cmd) => ResusBay(cmd, "Resus Bay");

        [SimuLeanPresetIcon(XRay)]
        [SimuLeanPresetDescription("An X-ray room: the patient on the table, a radiographer at the console.")]
        [MenuItem(Menu + "Imaging Room", false, 106)]
        private static void ImagingMenu(MenuCommand cmd) => ImagingRoom(cmd, "Imaging Room");

        [SimuLeanPresetIcon(Theatre)]
        [SimuLeanPresetDescription("An operating theatre: the patient on the table, a surgical team of three; in and out by its doors.")]
        [MenuItem(Menu + "Operating Theatre", false, 107)]
        private static void TheatreMenu(MenuCommand cmd) => OperatingTheatre(cmd, "Operating Theatre");

        [SimuLeanPresetIcon(PreOpBay)]
        [SimuLeanPresetDescription("A row of pre-operative bays (one Multi-Server, a patient per bay on its trolley) and their nurses.")]
        [MenuItem(Menu + "Pre-op Bay Row", false, 108)]
        private static void PreOpMenu(MenuCommand cmd) => BayRow(cmd, "Pre-op Bay Row", "Pre-op", PreOpBay, DefaultBays, "Pre-op Nurses", 1, 1f);

        [SimuLeanPresetIcon(PacuBay)]
        [SimuLeanPresetDescription("A row of recovery (PACU) bays (one Multi-Server, a patient per bay on its trolley) and their nurses.")]
        [MenuItem(Menu + "Recovery Bay Row", false, 109)]
        private static void RecoveryMenu(MenuCommand cmd) => BayRow(cmd, "Recovery Bay Row", "Recovery", PacuBay, DefaultBays, "Recovery Nurses", 2, 1.5f);

        [SimuLeanPresetIcon(Bed)]
        [SimuLeanPresetDescription("A row of ward beds: a Multi-Server, a patient lying in each bed for the stay.")]
        [MenuItem(Menu + "Ward Bed Row", false, 110)]
        private static void WardMenu(MenuCommand cmd) => WardBedRow(cmd, "Ward Bed Row", DefaultBeds);

        // ------------------------------------------------------------------ builders (public: tests and scenes)

        /// <summary>The places of a waiting room where a wheelchair waits.</summary>
        public const int WheelchairSpots = 4;

        /// <summary>A waiting room: a Queue over rows of 12 chairs (the seats are its places) and room for
        /// <see cref="WheelchairSpots"/> wheelchairs, in walls with a door.</summary>
        public static GameObject WaitingRoom(MenuCommand cmd, string name, int seats)
        {
            int rows = Mathf.Max(1, Mathf.CeilToInt(seats / 12f));
            int perRow = Mathf.CeilToInt(seats / (float)rows);
            const float rowPitch = 1.3f;
            float width = Mathf.Ceil(perRow * 0.6f + 2f), depth = Mathf.Ceil(3.5f + (rows - 1) * rowPitch);
            var root = Room(cmd, name, width, depth, walls: true);
            var go = HealthcarePresets.WaitingRoom(new MenuCommand(root), "Waiting Room", perRow);
            go.GetComponent<UnityQueue>().capacity = seats;
            for (int r = 1; r < rows; r++)
            {
                var first = go.transform.Find("Chairs");
                var row = Object.Instantiate(first.gameObject, go.transform);
                row.name = "Chairs " + (r + 1);
                row.transform.localPosition = first.localPosition + new Vector3(0f, 0f, r * rowPitch);
                row.transform.localRotation = first.localRotation;
            }
            go.transform.localPosition = new Vector3(0f, 0f, 0.3f);   // a gap in front of the chairs for the overflow
            Ways(go, root, depth);
            // where wheelchairs wait (a person in one takes no seat): at both ends of the chairs, then in the front corners,
            // turned to the middle; after the seats, so nobody on foot stands there while there is one
            for (int i = 0; i < WheelchairSpots; i++)
            {
                float side = i % 2 == 0 ? -1f : 1f;
                bool corner = i >= 2;
                var spot = Node(go.transform, ServicePlaces.NameOf(PlaceRole.Carrier, PlacePose.Stand, 100 + i),
                                corner ? new Vector3(side * (width / 2f - 1.1f), 0f, -1.4f) : new Vector3(side * (width / 2f - 0.75f), 0f, 0f));
                if (corner) spot.localRotation = Quaternion.Euler(0f, side * 90f, 0f);
            }
            HealthcarePresets.Sign(go);
            return Done(root);
        }

        /// <summary>A consultation box in its room: a doctor seated at the desk (its staff place), the patient on the couch.</summary>
        public static GameObject ConsultationBox(MenuCommand cmd, string name)
        {
            var root = Room(cmd, name, 4f, 4f, walls: true);
            var go = HealthcarePresets.ConsultationRoom(new MenuCommand(root), "Consultation");
            Constant(go.GetComponent<UnityMultiServer>().delayStrategy, 0.25f);
            Ways(go, root, 4f);
            Serve(go, root, "Doctors", "doctor", 1, new Vector3(1.4f, 0f, -2.7f));
            return Done(root);
        }

        /// <summary>A triage room: the consultation box with a nurse; the triage level is set on entry.</summary>
        public static GameObject TriageRoom(MenuCommand cmd, string name)
        {
            var root = Room(cmd, name, 4f, 4f, walls: true);
            var go = HealthcarePresets.Triage(new MenuCommand(root), "Triage");
            Ways(go, root, 4f);
            Serve(go, root, "Triage Nurses", "nurse", 1, new Vector3(1.4f, 0f, -2.7f));
            return Done(root);
        }

        /// <summary>A row of <paramref name="bays"/> bays of one model along +X (the element's model the first, the others
        /// models under it: their places are the element's), open at the front, with a back wall, served by a team.</summary>
        public static GameObject BayRow(MenuCommand cmd, string name, string element, string model, int bays,
                                        string team, int members, float hours)
        {
            bays = Mathf.Max(1, bays);
            var asset = LibraryModels.LoadOrWarn(model, "healthcare room presets");
            float pitch = asset != null ? Mathf.Ceil(Size(asset).x * 10f) / 10f : 0f;
            if (pitch < 1f) pitch = 3f;   // no model, or bounds not read: a typical bay's width
            float width = Mathf.Ceil(bays * pitch + 1f), depth = 5f;
            var root = Room(cmd, name, width, depth, walls: false);
            BackWall(root, width, depth);
            var go = LibraryPresets.Station<UnityMultiServer>(new MenuCommand(root), element, s =>
            {
                s.capacity = bays;
                Constant(s.delayStrategy, hours);
            }, (element + " bay", model));
            float x0 = -(bays - 1) * pitch / 2f;
            go.transform.localPosition = new Vector3(x0, 0f, 0.3f);
            for (int i = 1; i < bays && asset != null; i++)
            {
                var bay = (GameObject)PrefabUtility.InstantiatePrefab(asset);
                bay.transform.SetParent(go.transform, false);
                bay.transform.localPosition = new Vector3(i * pitch, 0f, 0f);
                bay.transform.localRotation = asset.transform.localRotation;
                bay.transform.localScale = asset.transform.localScale;
                bay.name = "Bay " + (i + 1);
            }
            HealthcarePresets.Sign(go);
            Serve(go, root, team, "nurse", members, new Vector3(width / 2f - 0.8f, 0f, -depth / 2f + 0.6f));
            return Done(root);
        }

        /// <summary>A resuscitation bay in a room of its own, with a team of two nurses.</summary>
        public static GameObject ResusBay(MenuCommand cmd, string name)
        {
            var root = Room(cmd, name, 5f, 5f, walls: true);
            var go = LibraryPresets.Station<UnityMultiServer>(new MenuCommand(root), "Resus", s =>
            {
                s.capacity = 1;
                Constant(s.delayStrategy, 1.5f);
            }, ("Resus bay", MajorsBay));
            go.transform.localPosition = new Vector3(0f, 0f, 0.4f);
            HealthcarePresets.Sign(go);
            Ways(go, root, 5f);
            Serve(go, root, "Resus Nurses", "nurse", 2, new Vector3(1.8f, 0f, -1.9f));
            return Done(root);
        }

        /// <summary>An X-ray room: the patient lies on the table (or stands at the chest stand), a radiographer serves.</summary>
        public static GameObject ImagingRoom(MenuCommand cmd, string name)
        {
            var root = Room(cmd, name, 6f, 5f, walls: true);
            var go = LibraryPresets.Station<UnityMultiServer>(new MenuCommand(root), "X-ray", s =>
            {
                s.capacity = 1;
                Constant(s.delayStrategy, 0.25f);
            }, ("X-ray room", XRay));
            go.transform.localPosition = new Vector3(0f, 0f, 0.4f);
            HealthcarePresets.Sign(go);
            Ways(go, root, 5f);
            Serve(go, root, "Radiographers", "nurse", 1, new Vector3(2.4f, 0f, -1.95f));
            return Done(root);
        }

        /// <summary>An operating theatre (the model is the room: its walls and doors): the patient lies on the table, a
        /// surgical team of three at the staff places; patients come in by the theatre's door at its back (+Z) and leave by
        /// the other one.</summary>
        public static GameObject OperatingTheatre(MenuCommand cmd, string name)
        {
            var root = Room(cmd, name, 8f, 8f, walls: false);
            var go = LibraryPresets.Station<UnityMultiServer>(new MenuCommand(root), "Theatre", s =>
            {
                s.capacity = 1;
                Constant(s.delayStrategy, 2f);
            }, ("Operating theatre", Theatre));
            HealthcarePresets.Sign(go);
            go.GetComponent<UnityElementLabel>().height = 3.6f;
            Node(go.transform, ServicePlaces.WayInName, new Vector3(1.3f, 0f, 4.3f));    // outside the theatre's Door_In
            Node(go.transform, ServicePlaces.WayOutName, new Vector3(-2.2f, 0f, 4.6f));   // outside its Door_Out
            Serve(go, root, "Surgical Teams", "doctor", 3, new Vector3(3f, 0f, 5f));
            return Done(root);
        }

        /// <summary>A row of <paramref name="beds"/> ward beds along +X, heads to the back wall: a Multi-Server holding a
        /// patient per bed for the stay (48 h); each bed carries its lying place and a staff place beside it.</summary>
        public static GameObject WardBedRow(MenuCommand cmd, string name, int beds)
        {
            beds = Mathf.Max(1, beds);
            const float pitch = 2.4f;
            float width = Mathf.Ceil(beds * pitch + 1f), depth = 5f;
            var root = Room(cmd, name, width, depth, walls: false);
            BackWall(root, width, depth);
            var go = LibraryPresets.Station<UnityMultiServer>(new MenuCommand(root), "Ward", s =>
            {
                s.capacity = beds;
                Constant(s.delayStrategy, 48f);
            });
            go.transform.localPosition = new Vector3(0f, 0f, 0.8f);
            var asset = LibraryModels.LoadOrWarn(Bed, "healthcare room presets");
            float x0 = -(beds - 1) * pitch / 2f;
            for (int i = 0; i < beds && asset != null; i++)
            {
                var bed = (GameObject)PrefabUtility.InstantiatePrefab(asset);
                bed.transform.SetParent(go.transform, false);
                bed.transform.localPosition = new Vector3(x0 + i * pitch, 0f, 0f);
                // the library bed's head end is its −Z: turned half round so the heads are at the back wall
                bed.transform.localRotation = Quaternion.Euler(0f, 180f, 0f) * asset.transform.localRotation;
                bed.transform.localScale = asset.transform.localScale;
                bed.name = "Bed " + (i + 1);
                // the bed's own places (the library bed is a carrier and has none): lying on the mattress, head at the
                // bed's head end, and the nurse beside it, turned to face the bed
                Node(bed.transform, ServicePlaces.NameOf(PlaceRole.Occupant, PlacePose.Lie, 0), new Vector3(0f, 0.62f, 0f));
                Node(bed.transform, ServicePlaces.NameOf(PlaceRole.Staff, PlacePose.Work, 0), new Vector3(0.85f, 0f, 0f))
                    .localRotation = Quaternion.Euler(0f, -90f, 0f);
            }
            HealthcarePresets.Sign(go);
            return Done(root);
        }

        // ------------------------------------------------------------------ helpers

        // the room: a plain group with its floor zone and, when asked, its four kit walls (the door in the front, −Z)
        private static GameObject Room(MenuCommand cmd, string name, float width, float depth, bool walls)
        {
            var root = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(root, cmd?.context as GameObject);
            Undo.RegisterCreatedObjectUndo(root, "Create " + name);
            var sub = new MenuCommand(root);
            var zone = HealthcarePresets.FloorZone(sub, "Floor", new Vector2(width, depth));
            var fz = zone.GetComponent<UnityFloorZone>();
            fz.label = "";            // the element's sign names the room
            fz.Rebuild();
            if (walls) HealthcarePresets.RoomWalls(sub, "Walls", width, depth);
            return root;
        }

        private static void BackWall(GameObject root, float width, float depth)
        {
            var wall = HealthcarePresets.Wall(new MenuCommand(root), "Back Wall", width, "HospitalWall/HWall_Panel.fbx", null);
            wall.transform.localPosition = new Vector3(-width / 2f, 0f, depth / 2f);
            wall.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            wall.GetComponent<UnityModularStrip>().Rebuild();
        }

        // the element's way in and out at the room's door, just outside it (a model's own way wins: a box's curtain)
        private static void Ways(GameObject element, GameObject root, float depth)
        {
            Vector3 door = root.transform.TransformPoint(new Vector3(0f, 0f, -depth / 2f - 0.6f));
            Node(element.transform, ServicePlaces.WayInName, element.transform.InverseTransformPoint(door));
        }

        // the team that serves the element, at home in a free corner of the room or beside its door, set as its process team
        private static void Serve(GameObject element, GameObject root, string name, string kind, int members, Vector3 at)
        {
            var go = LibraryPresets.Team(new MenuCommand(root), name, kind);
            go.transform.localPosition = at;
            var team = go.GetComponent<UnityResourceTeam>();
            team.AddMembers(members);
            var ms = element.GetComponent<UnityMultiServer>();
            if (ms != null) ms.processBy = new ProcessResourceUse { team = team };
        }

        private static Transform Node(Transform parent, string name, Vector3 local)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = local;
            return t;
        }

        private static Vector3 Size(GameObject asset)
        {
            var b = new Bounds();
            bool first = true;
            foreach (var r in asset.GetComponentsInChildren<Renderer>(true))
            {
                if (first) { b = r.bounds; first = false; }
                else b.Encapsulate(r.bounds);
            }
            return b.size;
        }

        private static GameObject Done(GameObject root)
        {
            Selection.activeObject = root;
            return root;
        }

        private static void Constant(RandomProcessConfig r, float value)
        {
            r.strategyType = RandomProcessType.Constant;
            r.constantValue = value;
        }
    }
}
