using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The library's model nodes are found by name (sockets such as <c>WorkSocket</c> or <c>Path_1</c>, animated parts
    /// such as a door's <c>Leaf</c>, hideable parts, <c>_LODn</c> meshes), so no shipped model carries a node with
    /// Blender's duplicate suffix (<c>Path_1.001</c>), and the library models that visual reactions drive expose their
    /// node contract: the booths and tunnels a camera looks into from above (paint booth and tunnel, dip tank, curing
    /// oven) their roof as a part of its own, the kits their <c>EntrySocket</c> / <c>ExitSocket</c> and <c>Path_n</c>
    /// points per piece, the turntables a turning <c>Table</c> part with the sockets that turn with it (and no entry /
    /// exit socket, which a transfer Delay it is placed under would take for its own ends), the body store its
    /// <c>Lift</c> and <c>Slot_n</c> places, the car body the sockets its fitted parts go on (console, steering wheel,
    /// seats, wheels) and the seat set its LODs.
    /// </summary>
    public class ModelNodeNameTests
    {
        private const string Models = "Assets/SimuLean.Unity/Art/Models";
        private static readonly Regex DuplicateSuffix = new Regex(@"\.\d{3,}$");

        [Test]
        public void NoShippedModelHasANodeWithADuplicateSuffix()
        {
            var bad = new List<string>();
            foreach (var path in AssetDatabase.FindAssets("t:Model", new[] { Models }).Select(AssetDatabase.GUIDToAssetPath))
            {
                var root = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (root == null) continue;
                foreach (var t in root.GetComponentsInChildren<Transform>(true))
                    if (DuplicateSuffix.IsMatch(t.name)) bad.Add($"{path}: {t.name}");
            }
            Assert.IsEmpty(bad, "nodes with a Blender duplicate suffix:\n" + string.Join("\n", bad));
        }

        [TestCase("PaintTunnel/PaintTunnel.fbx", "Roof", "Glazing", "WorkSocket", "EntrySocket", "ExitSocket")]
        [TestCase("PaintBooth/PaintBooth.fbx", "Roof", "Glazing", "WorkSocket", "EntrySocket", "ExitSocket")]
        [TestCase("DipTank/DipTank_Module.fbx", "Roof", "Path_1")]
        [TestCase("DipTank/DipTank_Entry.fbx", "Roof", "EntrySocket", "Path_1", "Path_2")]
        [TestCase("DipTank/DipTank_Exit.fbx", "Roof", "Path_1", "Path_2", "ExitSocket")]
        [TestCase("CuringOven/Oven_Module_6m.fbx", "Roof", "Roof_LOD0", "Roof_LOD2", "SkidSocket", "Path_1")]
        [TestCase("CuringOven/Oven_Module_6m_Door.fbx", "Roof", "Roof_LOD0", "Roof_LOD2", "SkidSocket", "Path_1")]
        [TestCase("CuringOven/Oven_Module_6m_Window.fbx", "Roof", "Roof_LOD0", "Roof_LOD2", "SkidSocket", "Path_1")]
        [TestCase("CuringOven/Oven_Entry.fbx", "Roof", "Roof_LOD0", "Roof_LOD2", "EntrySocket")]
        [TestCase("CuringOven/Oven_Exit.fbx", "Roof", "Roof_LOD0", "Roof_LOD2", "ExitSocket")]
        [TestCase("CuringOven/Oven_Turn.fbx", "Roof", "Table", "Path_1", "WorkSocket")]
        [TestCase("SkidConveyor/Turntable.fbx", "Table", "SkidSocket", "WorkSocket")]
        [TestCase("BodyStore/BodyStore_Crane.fbx", "Lift", "Shuttle", "SkidSocket")]
        [TestCase("BodyStore/BodyStore_Bay.fbx", "Slot_1", "Slot_2", "Slot_3", "Slot_4", "Slot_5", "Slot_6", "Slot_7", "Slot_8")]
        [TestCase("FramingStation/FramingStation.fbx", "WorkSocket", "EntrySocket", "ExitSocket", "SkidSocket", "BodySocket",
                  "Gate_Front", "Gate_Back", "RoofGate", "RobotMount_1", "RobotMount_6")]
        [TestCase("InspectionStation/InspectionStation.fbx", "WorkSocket", "EntrySocket", "ExitSocket", "RejectSocket", "Pusher", "Lights")]
        [TestCase("CarBody/CarBody.fbx", "ConsoleSocket", "SteeringSocket", "SeatSocket", "SeatSocket_FL", "SeatSocket_FR",
                  "SeatSocket_R", "DoorSocket_L", "DoorSocket_R", "Wheel_FL", "Wheel_FR", "Wheel_RL", "Wheel_RR")]
        [TestCase("JisSeats/SeatSet.fbx", "SeatSet_LOD0", "SeatSet_LOD1", "SeatSet_LOD2")]
        [TestCase("IndustrialBuilding/Door_Personnel.fbx", "Leaf", "Leaf_LOD0")]
        [TestCase("IndustrialBuilding/Door_Sectional.fbx", "Leaf", "Leaf_LOD0")]
        public void AModelExposesItsNamedPartsAndSockets(string model, params string[] nodes)
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>($"{Models}/{model}");
            Assert.IsNotNull(root, model);
            var names = new HashSet<string>(root.GetComponentsInChildren<Transform>(true).Select(t => t.name));
            foreach (var n in nodes) Assert.IsTrue(names.Contains(n), $"{model} has a node {n}");
        }

        /// <summary>A station model a transfer runs into and out of has its entry upstream of its exit along its flow (local
        /// +X), both on its centre line at the height its work socket carries items (an item's bottom); a car-body station's
        /// entry and exit are a 4.9 m skid body plus 0.3 m from its work socket, so a body handed over there never overlaps the
        /// one at work (the small booth and the belt inspection carry smaller items).</summary>
        [TestCase("PaintTunnel/PaintTunnel.fbx", 5.2f)]
        [TestCase("FramingStation/FramingStation.fbx", 5.2f)]
        [TestCase("PaintBooth/PaintBooth.fbx", 0f)]
        [TestCase("InspectionStation/InspectionStation.fbx", 0f)]
        public void AStationsEntryIsUpstreamOfItsExitAtItsWorkHeight(string model, float clearance)
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>($"{Models}/{model}");
            Assert.IsNotNull(root, model);
            Vector3 At(string n)
            {
                var t = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(c => c.name == n);
                Assert.IsNotNull(t, $"{model} has a node {n}");
                return root.transform.InverseTransformPoint(t.position);
            }
            Vector3 entry = At("EntrySocket"), exit = At("ExitSocket"), work = At("WorkSocket");
            Assert.Less(entry.x, work.x, $"{model}: in on -X");
            Assert.Greater(exit.x, work.x, $"{model}: out on +X");
            Assert.GreaterOrEqual(work.x - entry.x, clearance - 1e-3f, $"{model}: a body handed in clears the one at work");
            Assert.GreaterOrEqual(exit.x - work.x, clearance - 1e-3f, $"{model}: a body taken out clears the one at work");
            Assert.AreEqual(0f, entry.z, 1e-3f, model);
            Assert.AreEqual(0f, exit.z, 1e-3f, model);
            Assert.AreEqual(work.y, entry.y, 1e-3f, $"{model}: the entry at the work height");
            Assert.AreEqual(work.y, exit.y, 1e-3f, $"{model}: the exit at the work height");
        }

        /// <summary>A translating part whose sockets carry an item is pivoted at its carry point (where the item's bottom
        /// sits on it): a reaction that translates it to a place with no item on it brings that point there. The body store
        /// crane's lift carriage and forks share the forks' seat.</summary>
        [Test]
        public void TheBodyStoreCranesLiftAndForksArePivotedAtTheCarryPoint()
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>($"{Models}/BodyStore/BodyStore_Crane.fbx");
            Assert.IsNotNull(root);
            Transform Node(string n) => root.GetComponentsInChildren<Transform>(true).First(t => t.name == n);
            Vector3 seat = Node("SkidSocket").position;
            Assert.Less(Vector3.Distance(seat, Node("Shuttle").position), 1e-3f, "the forks pivoted at their seat");
            Assert.Less(Vector3.Distance(seat, Node("Lift").position), 1e-3f, "the lift pivoted at the forks' seat");
            Assert.AreEqual(0.5f, seat.y, 1e-3f, "at the store's level-1 seat, the conveyor's roller top");
        }

        /// <summary>A moving part carries the sockets that move with it: a turntable's deck turns its skid, a lift
        /// carriage lifts the forks; the part itself is a child of the model's root, pivoted on its axis.</summary>
        [TestCase("SkidConveyor/Turntable.fbx", "Table", "SkidSocket", "WorkSocket")]
        [TestCase("CuringOven/Oven_Turn.fbx", "Table", "WorkSocket")]
        [TestCase("BodyStore/BodyStore_Crane.fbx", "Lift", "Shuttle")]
        public void AMovingPartCarriesItsSockets(string model, string part, params string[] sockets)
        {
            var root = AssetDatabase.LoadAssetAtPath<GameObject>($"{Models}/{model}");
            Assert.IsNotNull(root, model);
            var p = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == part);
            Assert.IsNotNull(p, $"{model} has a part {part}");
            Assert.AreEqual(root.transform, p.parent, $"{model}: {part} is a child of the root");
            foreach (var s in sockets)
            {
                var t = p.GetComponentsInChildren<Transform>(true).FirstOrDefault(c => c.name == s);
                Assert.IsNotNull(t, $"{model}: {s} is under {part}");
            }
        }
    }
}
