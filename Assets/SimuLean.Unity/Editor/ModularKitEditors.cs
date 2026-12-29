using UnityEditor;
using UnityEngine;
using IndustrialHall = SimuLean.Unity.Editor.IndustrialHall;

namespace SimuLean.Unity
{
    /// <summary>
    /// Inspector for every <see cref="ModularAssetBehaviour"/> (wall, column, strip, crane):
    /// summary, a Rebuild button and a reminder never to scale; plus the
    /// GameObject → SimuLean → Visuals → Building menu (single pieces and a complete workshop).
    /// </summary>
    [CustomEditor(typeof(ModularAssetBehaviour), true)]
    public class ModularAssetEditor : UnityEditor.Editor
    {
        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            var asset = (ModularAssetBehaviour)target;

            EditorGUILayout.Space();
            EditorGUILayout.HelpBox(asset.GetSummary() +
                "\nSize parameters take effect after a rebuild. Do not scale the object — set the sizes " +
                "and rebuild (only the tiling pieces stretch; doors, trucks and trolley keep their shape).",
                MessageType.Info);

            if (GUILayout.Button("Rebuild"))
                foreach (var t in targets)
                    Rebuild((ModularAssetBehaviour)t);

            if (asset is UnityOverheadCrane crane && Application.isPlaying)
            {
                EditorGUILayout.Space();
                EditorGUILayout.LabelField("Test motion", EditorStyles.boldLabel);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Random target"))
                        crane.MoveTo(Random.Range(-crane.BridgeLimit, crane.BridgeLimit),
                                     Random.Range(-crane.TrolleyLimit, crane.TrolleyLimit),
                                     Random.Range(0.5f, crane.MaxDrop));
                    if (GUILayout.Button("Park"))
                        crane.MoveTo(-crane.BridgeLimit, 0f, 1f);
                }
            }
        }

        static void Rebuild(ModularAssetBehaviour asset)
        {
            Undo.RegisterFullObjectHierarchyUndo(asset.gameObject, "Rebuild " + asset.name);
            if (asset is SimuLean.Unity.Naval.UnityBerth berth) SimuLean.Unity.Editor.Naval.NavalPresets.FitBerth(berth);   // with what stands by it
            else if (asset is SimuLean.Unity.Naval.UnityBlockStation places) places.Fit();
            else if (asset is SimuLean.Unity.Naval.UnityBlockTurner turner) turner.Fit();
            else asset.Rebuild();
            EditorUtility.SetDirty(asset);
            if (!Application.isPlaying)
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(asset.gameObject.scene);
        }

        // ------------------------------------------------------------------ menu

        const string Menu = SimuLeanRoles.MenuRoot + SimuLeanRoles.Visuals + "/Building/";

        static T Create<T>(MenuCommand cmd, string name) where T : ModularAssetBehaviour
        {
            var go = new GameObject(name);
            GameObjectUtility.SetParentAndAlign(go, cmd.context as GameObject);
            var c = go.AddComponent<T>();        // Reset() resolves the kit and builds
            Undo.RegisterCreatedObjectUndo(go, "Create " + name);   // complete: one undo step, nothing dangling
            Selection.activeObject = go;
            return c;
        }

        [SimuLeanPresetIcon("IndustrialBuilding/Wall_Window.fbx")]
        [SimuLeanPresetDescription("A wall of the building kit, with windows and doors. Its place is its start, not its middle: it runs " +
                                   "along its own +X for its length, the outside facing its own −Z.")]
        [MenuItem(Menu + "Wall", false, 30)]
        static void CreateWall(MenuCommand cmd) => Create<UnityModularWall>(cmd, "Wall");

        [SimuLeanPresetIcon("IndustrialBuilding/Column_Shaft.fbx")]
        [MenuItem(Menu + "Steel Column", false, 31)]
        static void CreateColumn(MenuCommand cmd) => Create<UnitySteelColumn>(cmd, "SteelColumn");

        [SimuLeanPresetIcon("IndustrialBuilding/Beam_Segment.fbx")]
        [MenuItem(Menu + "Steel Beam", false, 32)]
        static void CreateBeam(MenuCommand cmd)
        {
            var s = Create<UnityModularStrip>(cmd, "SteelBeam");
            SetStrip(s, ModularKit.BuildingKit, "Beam_Segment", "Beam_End", null);
        }

        [SimuLeanPresetIcon("OverheadCrane/Runway_Segment.fbx")]
        [MenuItem(Menu + "Crane Runway", false, 33)]
        static void CreateRunway(MenuCommand cmd)
        {
            var s = Create<UnityModularStrip>(cmd, "CraneRunway");
            SetStrip(s, ModularKit.CraneKit, "Runway_Segment", "Runway_EndStop", null);
        }

        [SimuLeanPresetIcon("OverheadCrane/Trolley.fbx")]
        [MenuItem(Menu + "Overhead Crane", false, 34)]
        static void CreateCrane(MenuCommand cmd) => Create<UnityOverheadCrane>(cmd, "OverheadCrane");

        static void SetStrip(UnityModularStrip s, string kit, string segment, string cap, string center)
        {
            s.segment = ModularKit.Load(kit, segment);
            s.cap = cap != null ? ModularKit.Load(kit, cap) : null;
            s.center = center != null ? ModularKit.Load(kit, center) : null;
            s.Rebuild();
        }

        /// <summary>
        /// A complete 24 × 18 m workshop (8 m bays, 7.6 m columns) with a 16.36 m span crane on the column brackets — the
        /// same layout as Tools/Blender workshop_preview; the hall is <see cref="IndustrialHall"/>'s, as a
        /// dressed scene's.
        /// </summary>
        [SimuLeanPresetIcon("IndustrialBuilding/Door_Sectional.fbx")]
        [MenuItem(Menu + "Workshop with Crane", false, 50)]
        static void CreateWorkshop(MenuCommand cmd)
        {
            const float rail = 6f;
            var root = new GameObject("Workshop");
            GameObjectUtility.SetParentAndAlign(root, cmd.context as GameObject);
            float colOff = IndustrialHall.ColumnInset;
            var spec = new IndustrialHall.Spec
            {
                Width = 24f, Depth = 18f, Rows = 7, CraneRail = rail,
                Frames = new[] { -12f + colOff, -4f, 4f, 12f - colOff },   // 8 m bays inside, as workshop_preview
                Gables = new[] { -3f, 3f },
            };
            spec.Doors.Add(new IndustrialHall.Door { Wall = IndustrialHall.Wall.South, Cell = 1, Sectional = true, Sign = true });
            spec.Doors.Add(new IndustrialHall.Door { Wall = IndustrialHall.Wall.South, Cell = 6 });
            spec.Doors.Add(new IndustrialHall.Door { Wall = IndustrialHall.Wall.North, Cell = 4, Sectional = true });
            IndustrialHall.Build(root, spec);

            // crane: runways along the building length (world X) on the brackets of the hall's columns
            var go = new GameObject("OverheadCrane");
            go.transform.SetParent(root.transform, false);
            go.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            var crane = go.AddComponent<UnityOverheadCrane>();
            crane.buildColumns = false;               // the hall's columns carry the runways
            crane.span = spec.Depth - 2f * (colOff + UnitySteelColumn.BracketReach);
            crane.runwayLength = spec.Width - 2f * colOff + 0.30f;
            crane.railHeight = rail;
            crane.bridgePosition = -2.5f;
            crane.trolleyPosition = -3f;
            crane.hookDrop = 3.4f;
            crane.Rebuild();

            Undo.RegisterCreatedObjectUndo(root, "Create Workshop");   // complete: one undo step
            Selection.activeObject = root;
        }
    }
}
