using System;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The <i>Continuous</i> pack's ready-made objects (GameObject → SimuLean → Continuous, the Library's <i>Continuous</i>
    /// pack): a flow element with its process-equipment model (<c>Tools/Blender/README.md</c> § <i>Process equipment</i>).
    /// The pipe tees are general fittings; the dairy equipment, with defaults for a liquid-food line in litres and the scene
    /// clock's time unit, is under <i>Examples</i> in its role's section — kept in the module until a sector pack claims it,
    /// and never folded under an element's tile. Each gets the station model and the stack light (<see cref="LibraryPresets.Station{T}"/>) and, from
    /// its component, the level / carousel view (<see cref="FlowView"/>) and the pipes of its material connections drawn
    /// with the process pipe kit (<see cref="FlowPipes"/>).
    /// </summary>
    public static class ContinuousPresets
    {
        private const string Menu = SimuLeanRoles.MenuRoot + SimuLeanPacks.Continuous + "/";
        private const string Fittings = Menu + SimuLeanRoles.Queues + "/";
        private const string StorageExamples = Menu + SimuLeanRoles.Storage + "/Examples/";
        private const string StationExamples = Menu + SimuLeanRoles.Stations + "/Examples/";

        private static readonly (string, string) Tank = ("Process tank", "ProcessTank/ProcessTank.fbx");
        private static readonly (string, string) Silo = ("Storage silo", "ProcessSilo/ProcessSilo.fbx");
        private static readonly (string, string) Skid = ("Pasteuriser skid", "Pasteuriser/Pasteuriser.fbx");
        private static readonly (string, string) Filler = ("Rotary filler", "RotaryFiller/RotaryFiller.fbx");
        private static readonly (string, string) Tee = ("Pipe tee", "ProcessPipe/PPipe_Tee.fbx");

        // a vertical process tank of about 8 m³ (8 000 L), empty
        [SimuLeanPresetIcon("ProcessTank/ProcessTank.fbx")]
        [SimuLeanPresetDescription("A process tank of 8 000 L (a Tank, empty at the start); its level shows on the sight glass.")]
        [MenuItem(StorageExamples + "Process Tank", false, 60)]
        private static void ProcessTank(MenuCommand cmd) => ProcessTank(cmd, "Process Tank");

        public static GameObject ProcessTank(MenuCommand cmd, string name)
            => LibraryPresets.Station<UnityTank>(cmd, name, t => { t.capacity = 8000; t.initialLevel = 0; }, Tank, Silo);

        // an outdoor storage silo of about 100 m³ (100 000 L), half full
        [SimuLeanPresetIcon("ProcessSilo/ProcessSilo.fbx")]
        [SimuLeanPresetDescription("A storage silo of 100 000 L (a Tank, half full at the start); its level shows on the front indicator.")]
        [MenuItem(StorageExamples + "Process Silo", false, 61)]
        private static void ProcessSilo(MenuCommand cmd) => ProcessSilo(cmd, "Process Silo");

        public static GameObject ProcessSilo(MenuCommand cmd, string name)
            => LibraryPresets.Station<UnityTank>(cmd, name, t => { t.capacity = 100000; t.initialLevel = 50000; }, Silo, Tank);

        // an HTST pasteuriser skid: 10 000 L/h, 300 L held in the plates and the holding tube, 0.5 % lost
        [SimuLeanPresetIcon("Pasteuriser/Pasteuriser.fbx")]
        [SimuLeanPresetDescription("An HTST pasteuriser (a Flow Station): 10 000 L/h, a hold-up of 300 L, yield 0.995.")]
        [MenuItem(StationExamples + "Pasteuriser", false, 62)]
        private static void Pasteuriser(MenuCommand cmd) => Pasteuriser(cmd, "Pasteuriser");

        public static GameObject Pasteuriser(MenuCommand cmd, string name)
            => LibraryPresets.Station<UnityFlowStation>(cmd, name, s => { s.maxRate = PerHour(10000); s.holdUp = 300; s.yield = 0.995; }, Skid);

        // a rotary filler: 6 000 L/h into the containers it receives, 1 L each unless they carry a capacity
        [SimuLeanPresetIcon("RotaryFiller/RotaryFiller.fbx")]
        [SimuLeanPresetDescription("A rotary filler (a Flow Filler): 6 000 L/h into the containers it receives (1 L unless an item " +
                                   "carries its 'capacity'); the carousel turns with the fill rate.")]
        [MenuItem(StationExamples + "Rotary Filler", false, 63)]
        private static void RotaryFiller(MenuCommand cmd) => RotaryFiller(cmd, "Rotary Filler");

        public static GameObject RotaryFiller(MenuCommand cmd, string name)
            => LibraryPresets.Station<UnityFlowFiller>(cmd, name, f => { f.fillRate = PerHour(6000); f.fillQuantity = 1; }, Filler);

        // a pipe tee dividing a stream (priority: the first branch first, the rest to the next)
        [SimuLeanPresetIcon("ProcessPipe/PPipe_Tee.fbx")]
        [SimuLeanPresetDescription("A pipe tee that divides a stream (a Flow Split by priority: the first branch takes what it can).")]
        [MenuItem(Fittings + "Splitting Tee", false, 64)]
        private static void SplitTee(MenuCommand cmd) =>
            LibraryPresets.Station<UnityFlowSplit>(cmd, "Splitting Tee", s => s.mode = SimuLean.Continuous.SplitMode.Priority, Tee);

        // a pipe tee joining streams freely
        [SimuLeanPresetIcon("ProcessPipe/PPipe_Tee.fbx")]
        [SimuLeanPresetDescription("A pipe tee that joins streams (a Flow Merge, free).")]
        [MenuItem(Fittings + "Joining Tee", false, 65)]
        private static void MergeTee(MenuCommand cmd) =>
            LibraryPresets.Station<UnityFlowMerge>(cmd, "Joining Tee", m => m.mode = SimuLean.Continuous.MergeMode.Free, Tee);

        /// <summary>The bottle conveyor's belt width, its bed height (a filler's container conveyor) and a bottle's pitch on it (m).</summary>
        public const float BottleBeltWidth = 0.15f, BottleBedHeight = 1.0f, BottlePitch = 0.09f;

        // a bottle conveyor: a narrow belt with guide rails carrying bottles single file, accumulating at its exit
        [SimuLeanPresetIcon("Assets/SimuLean.Unity/Editor/Icons/RollerConveyor.png")]
        [SimuLeanPresetDescription("A bottle conveyor (a Length-Limited Lane at 0.3 m/s): a narrow belt with guide rails, 6 m, " +
                                   "bottles single file 0.09 m apart, top 1.0 m as a filler's container conveyor.")]
        [MenuItem(Fittings + "Bottle Conveyor", false, 66)]
        private static void BottleConveyor(MenuCommand cmd) => BottleConveyor(cmd, "Bottle Conveyor");

        public static GameObject BottleConveyor(MenuCommand cmd, string name)
        {
            var go = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(go, cmd?.context as GameObject);
            var lane = LibraryPresets.AddElement<UnityLengthLimitedQueue>(go);
            lane.laneLengths = new System.Collections.Generic.List<float> { 6f };
            lane.speed = (float)(UnityRollerConveyorEditor.DefaultSpeed * TimeUnit());
            lane.defaultItemLength = BottlePitch - 0.005f;
            lane.gap = 0.005f;
            lane.itemHeight = BottleBedHeight;
            lane.moveUpAtSpeed = true;

            var belt = new GameObject("Rollers");
            belt.transform.SetParent(go.transform, false);
            var bed = belt.AddComponent<UnityRollerConveyor>();
            bed.surface = ConveyorSurface.Belt;
            bed.width = BottleBeltWidth;
            bed.railWidth = 0.025f;
            bed.frameHeight = 0.10f;
            bed.bedHeight = BottleBedHeight;
            bed.guideRails = true;
            bed.guideRailHeight = 0.10f;
            bed.FitTo(lane.laneLengths[0], 0f);

            Undo.RegisterCreatedObjectUndo(go, "Create " + name);
            Selection.activeObject = go;
            return go;
        }

        private static double TimeUnit()
        {
            var clock = UnityCompat.FindAny<UnitySimClock>();
            return clock != null && clock.TimeUnitSeconds > 0 ? clock.TimeUnitSeconds : 1.0;
        }

        /// <summary>A rate per hour in the scene clock's time unit (per second without a clock).</summary>
        public static double PerHour(double perHour) => perHour * TimeUnit() / 3600.0;
    }
}
