using SimuLean.Resources;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Core workplace presets (GameObject → SimuLean → Templates): a whole workplace already wired — the station with its
    /// library model and its places (the part on the bench, the operator at the staff place), its team of one, a floor
    /// zone and the station's sign — the Core counterpart of the healthcare room presets. A plain group: the station is
    /// the child to connect, unturned at the group's origin (the operator works in front, −Z). Times in seconds of the
    /// scene clock's unit, as the other Core presets.
    /// </summary>
    public static class WorkplacePresets
    {
        private const string Bench = "AssemblyBench/AssemblyBench.fbx", InspectionBench = "PackingBenchSingle/PackingBenchSingle.fbx";

        [SimuLeanPresetIcon(Bench)]
        [SimuLeanPresetDescription("An operator workstation: a Multi-Server at a bench, the part on it, an operator at the staff place.")]
        [MenuItem(SimuLeanRoles.MenuRoot + SimuLeanRoles.Templates + "/Operator Workstation", false, 60)]
        private static void WorkstationMenu(MenuCommand cmd) => OperatorWorkstation(cmd, "Operator Workstation");

        [SimuLeanPresetIcon(InspectionBench)]
        [SimuLeanPresetDescription("An inspection bench: a Multi-Server where an inspector checks each part on the bench.")]
        [MenuItem(SimuLeanRoles.MenuRoot + SimuLeanRoles.Templates + "/Inspection Bench", false, 61)]
        private static void InspectionMenu(MenuCommand cmd) => InspectionBenchPreset(cmd, "Inspection Bench");

        /// <summary>A bench (the library's assembly bench: its part place), an operator's staff place in front of it, one
        /// operator; 60 s a part.</summary>
        public static GameObject OperatorWorkstation(MenuCommand cmd, string name)
        {
            var root = Area(cmd, name, new Vector2(4f, 3f));
            var go = LibraryPresets.Station<UnityMultiServer>(new MenuCommand(root), "Workstation",
                                                              s => s.delayStrategy = Seconds(60), ("Assembly bench", Bench));
            // the bench model has its part place only: the operator's place in front, facing the bench
            var staff = new GameObject(ServicePlaces.NameOf(PlaceRole.Staff, PlacePose.Work, 0)).transform;
            staff.SetParent(go.transform, false);
            staff.localPosition = new Vector3(0f, 0f, -0.8f);
            Serve(go, root, "Operators", new Vector3(1.6f, 0f, -1.1f));
            return Done(go, root);
        }

        /// <summary>A single bench with its part and staff places (the library's single packing bench), one inspector; 30 s
        /// a part.</summary>
        public static GameObject InspectionBenchPreset(MenuCommand cmd, string name)
        {
            var root = Area(cmd, name, new Vector2(4f, 3f));
            var go = LibraryPresets.Station<UnityMultiServer>(new MenuCommand(root), "Inspection",
                                                              s => s.delayStrategy = Seconds(30), ("Inspection bench", InspectionBench));
            Serve(go, root, "Inspectors", new Vector3(1.6f, 0f, -1.1f));
            return Done(go, root);
        }

        private static GameObject Area(MenuCommand cmd, string name, Vector2 size)
        {
            var root = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(root, cmd?.context as GameObject);
            Undo.RegisterCreatedObjectUndo(root, "Create " + name);
            var zone = new GameObject("Floor");
            zone.transform.SetParent(root.transform, false);
            var fz = zone.AddComponent<UnityFloorZone>();
            fz.label = "";
            fz.size = size;
            fz.Rebuild();
            return root;
        }

        private static void Serve(GameObject station, GameObject root, string name, Vector3 at)
        {
            var go = LibraryPresets.Team(new MenuCommand(root), name, "operator");
            go.transform.localPosition = at;
            var team = go.GetComponent<UnityResourceTeam>();
            team.AddMembers(1);
            station.GetComponent<UnityMultiServer>().processBy = new ProcessResourceUse { team = team };
        }

        private static GameObject Done(GameObject station, GameObject root)
        {
            var label = station.AddComponent<UnityElementLabel>();
            label.text = "{name}";
            Selection.activeObject = root;
            return root;
        }

        private static RandomProcessConfig Seconds(double seconds)
        {
            var clock = UnityCompat.FindAny<UnitySimClock>();
            double unit = clock != null && clock.TimeUnitSeconds > 0 ? clock.TimeUnitSeconds : 1.0;
            return new RandomProcessConfig { strategyType = RandomProcessType.Constant, constantValue = seconds / unit };
        }
    }
}
