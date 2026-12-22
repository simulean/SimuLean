using SimuLean.Resources;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Inspector for <see cref="UnityResourceTeam"/>: members (with an "add N" button), the request and resource
    /// orders, and in Play mode each member's state, utilisation and tasks done (read-only).
    /// </summary>
    [CustomEditor(typeof(UnityResourceTeam))]
    public class UnityResourceTeamEditor : UnityEditor.Editor
    {
        private int addCount = 1;

        // The inspector standard's header: the team's name, kind and members, the member's look as its icon;
        // one name — the GameObject's — and, for a team that still has its own Team Name, the choice to keep one of them.
        private void DrawHeader(UnityResourceTeam team)
        {
            Texture icon = null;
            if (team.memberPrefab != null)
            {
                icon = AssetPreview.GetAssetPreview(team.memberPrefab);
                if (icon == null && AssetPreview.IsLoadingAssetPreview(UnityCompat.Entity(team.memberPrefab))) Repaint();
            }
            if (icon == null) icon = AssetPreview.GetMiniThumbnail(team);
            string kind = team.travel == TeamTravel.Abstract ? "no travel" : $"{team.travel} travel";
            SimuLeanGUI.Header(team.TeamName, $"Resource Team · {team.members.Count} member(s) · {kind}", null, Color.gray, icon);
            EditorGUILayout.LabelField("Operators, vehicles, cranes or robots that stations call for their process (Process) or to " +
                                       "carry their items (Transport).", EditorStyles.wordWrappedMiniLabel);
            var teamName = serializedObject.FindProperty("teamName");
            if (!string.IsNullOrEmpty(teamName.stringValue) && teamName.stringValue != team.gameObject.name)
            {
                EditorGUILayout.HelpBox($"The results call this team '{teamName.stringValue}' (its Team Name) while the GameObject is " +
                                        $"'{team.gameObject.name}'. Keep one name:", MessageType.Warning);
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button($"Rename the GameObject '{teamName.stringValue}'"))
                    {
                        Undo.RecordObject(team.gameObject, "Rename team");
                        team.gameObject.name = teamName.stringValue;
                        teamName.stringValue = "";
                    }
                    if (GUILayout.Button($"Use '{team.gameObject.name}'")) teamName.stringValue = "";
                }
            }
            if (team.members.Count == 0)
                EditorGUILayout.HelpBox("No members: add some below, or no request can be served.", MessageType.Warning);
            ReactionsSection.DrawFor(team);   // reactions that send members off / call them back
            EditorGUILayout.Space(4);
        }

        public override bool RequiresConstantRepaint() => Application.isPlaying;

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var team = (UnityResourceTeam)target;
            DrawHeader(team);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("members"), true);
            using (new EditorGUI.DisabledScope(Application.isPlaying))
            using (new EditorGUILayout.HorizontalScope())
            {
                addCount = Mathf.Max(1, EditorGUILayout.IntField("Add members", addCount));
                if (GUILayout.Button("Add", GUILayout.Width(60)))
                {
                    serializedObject.ApplyModifiedProperties();
                    Undo.RecordObject(team, "Add team members");
                    team.AddMembers(addCount);
                    EditorUtility.SetDirty(team);
                    serializedObject.Update();
                }
            }
            EditorGUILayout.Space();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("requestOrder"),
                new GUIContent("Request Order", "Which request is served first (empty = first come, first served)."));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("namedOrders"),
                new GUIContent("Named Orders", serializedObject.FindProperty("namedOrders").tooltip), true);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("requestOrderName"),
                new GUIContent("Request Order Name", serializedObject.FindProperty("requestOrderName").tooltip));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("ruleParameters"),
                new GUIContent("Rule Parameters", serializedObject.FindProperty("ruleParameters").tooltip), true);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("resourceOrder"),
                new GUIContent("Resource Order", "Which free member takes a request (empty = longest idle first; distance = the nearest)."));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("resourceOrderName"),
                new GUIContent("Resource Order Name", serializedObject.FindProperty("resourceOrderName").tooltip));
            var assignment = serializedObject.FindProperty("assignment");
            EditorGUILayout.PropertyField(assignment);
            if (assignment.enumValueIndex == (int)SimuLean.Resources.AssignmentMode.Batch)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("batchPeriod"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("assignmentRule"));
            }
            EditorGUILayout.PropertyField(serializedObject.FindProperty("jobOnMemberStop"),
                new GUIContent("On Stop", "A member's breakdown during work with a preemption mode: hand the work over to any member, or wait for the same one."));
            EditorGUILayout.Space();
            var unitsProp = serializedObject.FindProperty("units");
            EditorGUILayout.PropertyField(unitsProp);
            bool physical = unitsProp.enumValueIndex == (int)SimuLean.Serialization.ResourceUnits.Physical;
            EditorGUILayout.LabelField(" ", UnitsNote(physical), EditorStyles.miniLabel);
            var travel = serializedObject.FindProperty("travel");
            EditorGUILayout.PropertyField(travel);
            if (travel.enumValueIndex != (int)TeamTravel.Abstract)
            {
                EditorGUI.indentLevel++;
                if (travel.enumValueIndex == (int)TeamTravel.Network)
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("network"));
                    var traffic = serializedObject.FindProperty("traffic");
                    EditorGUILayout.PropertyField(traffic);
                    if (traffic.boolValue)
                    {
                        EditorGUI.indentLevel++;
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("trafficDeadlocks"), new GUIContent("Deadlocks"));
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("turnTime"), new GUIContent($"Turn Time per 90° ({(physical ? "s" : "time units")})"));
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("vehicleLength"), new GUIContent("Vehicle Length (m)"));
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("vehicleGap"), new GUIContent("Gap Between Vehicles (m)"));
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("rerouteAtCrossings"), new GUIContent("Re-route Around Closed Crossings"));
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("rerouteRetry"), new GUIContent($"Re-route Retry ({(physical ? "s" : "time units")})"));
                        EditorGUI.indentLevel--;
                    }
                }
                if (travel.enumValueIndex == (int)TeamTravel.Matrix) EditorGUILayout.PropertyField(serializedObject.FindProperty("matrix"));
                if (travel.enumValueIndex == (int)TeamTravel.Grid) EditorGUILayout.PropertyField(serializedObject.FindProperty("walkGrid"));
                if (travel.enumValueIndex == (int)TeamTravel.UnityPhysics)
                {
                    var est = serializedObject.FindProperty("physicsEstimate");
                    EditorGUILayout.PropertyField(est, new GUIContent("Estimate (distances)"));
                    string field = est.enumValueIndex == (int)PhysicsEstimate.Matrix ? "matrix" : est.enumValueIndex == (int)PhysicsEstimate.Network ? "network" : "walkGrid";
                    EditorGUILayout.PropertyField(serializedObject.FindProperty(field));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("calibration"));
                    var cal = serializedObject.FindProperty("calibration").objectReferenceValue as TravelCalibrationAsset;
                    EditorGUILayout.HelpBox(cal == null || cal.IsEmpty
                        ? "Unity decides the travel times (NavMeshAgent or the member prefab's IPhysicsMover). Scene only, paced clock; " +
                          "calibrate it (Travel Calibration tool) to run it headless."
                        : $"Calibrated: {cal.samples} moves, R² {cal.r2:F2} ({cal.source}).", MessageType.Info);
                }
                if (travel.enumValueIndex == (int)TeamTravel.Axes)
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("axisSpeed"), new GUIContent($"Axis Speed ({(physical ? "m/s" : "dist/unit")})"));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("axisAccel"), new GUIContent($"Axis Accel ({(physical ? "m/s²" : "dist/unit²")})"));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("axesSequential"));
                }
                if (travel.enumValueIndex == (int)TeamTravel.Axes || travel.enumValueIndex == (int)TeamTravel.Straight)
                {
                    var useRail = serializedObject.FindProperty("useRail");
                    EditorGUILayout.PropertyField(useRail, new GUIContent("Use Rail (members never pass)", useRail.tooltip));
                    if (useRail.boolValue) EditorGUILayout.PropertyField(serializedObject.FindProperty("rail"), true);
                }
                EditorGUILayout.PropertyField(serializedObject.FindProperty("homeNode"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("returnHome"), new GUIContent("Return Home After Each Task"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("approachBeforeStart"), new GUIContent("Approach Before Start"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("followRiders"), new GUIContent("Follow Riding Elements"));
                if (travel.enumValueIndex == (int)TeamTravel.Network || travel.enumValueIndex == (int)TeamTravel.Straight)
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("parkingNodes"), true);
                    var park = serializedObject.FindProperty("parkWhenIdle");
                    EditorGUILayout.PropertyField(park, new GUIContent("Park When Idle (stays available)"));
                    if (park.boolValue && serializedObject.FindProperty("parkingNodes").arraySize == 0)
                        EditorGUILayout.HelpBox("Park When Idle needs Parking Nodes.", MessageType.Warning);
                }
                if (travel.enumValueIndex != (int)TeamTravel.Axes)
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("speed"), new GUIContent($"Speed ({(physical ? "m/s" : "dist/unit")})"));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("speedLoaded"), new GUIContent("Speed When Loaded (0 = the same)"));
                }
                EditorGUILayout.PropertyField(serializedObject.FindProperty("memberPrefab"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("craneRigs"), true);
                EditorGUILayout.PropertyField(serializedObject.FindProperty("craneView"), true);
                EditorGUILayout.PropertyField(serializedObject.FindProperty("carriedItemOffset"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("showMembers"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("loadKeepsHeading"));
                if (serializedObject.FindProperty("useEnergy").boolValue)
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("showBatteries"), new GUIContent("Show Batteries"));
                if (serializedObject.FindProperty("homeNode").objectReferenceValue == null)
                    EditorGUILayout.HelpBox("Spatial travel needs a home node.", MessageType.Warning);
                EditorGUI.indentLevel--;
            }
            EnergySection(travel.enumValueIndex == (int)TeamTravel.Network || travel.enumValueIndex == (int)TeamTravel.Straight);
            TurnaroundSection();
            serializedObject.ApplyModifiedProperties();

            if (members(team) == 0)
                EditorGUILayout.HelpBox("The team has no members: its requests will never be served.", MessageType.Warning);
            if (!Application.isPlaying || team.Dispatcher == null) return;

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Live", EditorStyles.boldLabel);
            var d = team.Dispatcher;
            EditorGUILayout.LabelField($"Served {d.Served}  |  waiting requests {d.Requests.Count}");
            if (team.travel == TeamTravel.Network && team.traffic && team.Network != null)
            {
                var tc = team.Network.Traffic;
                EditorGUILayout.LabelField($"Traffic: {tc.Waits} waits ({tc.TotalWait:F1} waited), {tc.DeadlocksResolved} deadlocks resolved" +
                                           (tc.ReservesNodes ? $", {tc.IdlePasses} idle vehicles passed" : ""));
            }
            foreach (TaskExecutor ex in team.Executors)
                EditorGUILayout.LabelField(ex.Name,
                    $"{ex.CurrentState.Name,-18} util {ex.Utilization:P0}  tasks {ex.TasksDone}" +
                    (ex.Location != null ? $"  at {ex.Location}" : ""));
        }

        private static int members(UnityResourceTeam t) => t.members?.Count ?? 0;

        // The turnaround after each task (time, optional crew): shown when Use Turnaround is on.
        private void TurnaroundSection()
        {
            EditorGUILayout.Space();
            var use = serializedObject.FindProperty("useTurnaround");
            EditorGUILayout.PropertyField(use, new GUIContent("Use Turnaround (after each task)", use.tooltip));
            if (!use.boolValue) return;
            var t = serializedObject.FindProperty("turnaround");
            EditorGUI.indentLevel++;
            foreach (var (field, label) in new[] { ("time", "Time"), ("team", "Crew Team (empty = none)"), ("requirements", "Crew Requirements"),
                                                   ("priority", "Crew Priority") })
                EditorGUILayout.PropertyField(t.FindPropertyRelative(field), new GUIContent(label), true);
            if (t.FindPropertyRelative("team").objectReferenceValue == target)
                EditorGUILayout.HelpBox("The crew is this team: the run will refuse it (use another team).", MessageType.Warning);
            EditorGUI.indentLevel--;
        }

        // Batteries and charging (the team's energy group): shown when Use Energy is on.
        private void EnergySection(bool onNodes)
        {
            EditorGUILayout.Space();
            var use = serializedObject.FindProperty("useEnergy");
            EditorGUILayout.PropertyField(use, new GUIContent("Use Energy (batteries)"));
            if (!use.boolValue) return;
            var e = serializedObject.FindProperty("energy");
            EditorGUI.indentLevel++;
            foreach (var (field, label) in new[]
            {
                ("capacity", "Capacity"), ("initial", "Initial Charge (fraction)"),
                ("usePerDistanceEmpty", "Use per Distance, Empty"), ("usePerDistanceLoaded", "Use per Distance, Loaded"),
                ("usePerHourIdle", "Use per Hour, Idle"), ("usePerHourBusy", "Use per Hour, Busy"), ("chargeRate", "Charge per Hour"),
                ("chargeBelow", "Charge Below"), ("chargeTo", "Charge To"),
                ("opportunityBelow", "Opportunity Charge Below"), ("releaseAbove", "Opportunity Yields Above"),
            })
                EditorGUILayout.PropertyField(e.FindPropertyRelative(field), new GUIContent(label));
            if (onNodes) EditorGUILayout.PropertyField(e.FindPropertyRelative("chargers"), true);
            else EditorGUILayout.HelpBox("No chargers off a network or straight travel: a member charges where it stands.", MessageType.Info);
            if (e.FindPropertyRelative("chargeTo").floatValue < e.FindPropertyRelative("chargeBelow").floatValue)
                EditorGUILayout.HelpBox("Charge To is under Charge Below: the run will refuse it.", MessageType.Warning);
            EditorGUI.indentLevel--;
        }

        // What the numbers mean with the scene clock's time unit.
        private static string UnitsNote(bool physical)
        {
            var clock = UnityCompat.FindAny<UnitySimClock>();
            double unit = clock != null && clock.TimeUnitSeconds > 0 ? clock.TimeUnitSeconds : 1.0;
            string u = unit == 1 ? "1 s" : unit % 3600 == 0 ? $"{unit / 3600:0.##} h" : unit % 60 == 0 ? $"{unit / 60:0.##} min" : $"{unit:0.###} s";
            return physical
                ? $"speeds in m/s, load / unload in s — converted with the time unit ({u})"
                : $"speeds per time unit, load / unload in time units (1 unit = {u})";
        }
    }
}
