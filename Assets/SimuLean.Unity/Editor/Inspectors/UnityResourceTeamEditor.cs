using System.Linq;
using SimuLean.Planning;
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

        private string[] plannerNames;   // the classes and this computer's programs
        private string plannersProblem;
        private System.DateTime plannersRead;   // the file's time: it is edited outside Unity while the team is selected

        private void ReadPlanners()
        {
            System.DateTime written;
            try { written = System.IO.File.GetLastWriteTimeUtc(PlannerRegistry.DefaultFile); }
            catch (System.Exception) { written = default; }   // no profile: Load says it below
            if (plannerNames != null && written == plannersRead) return;
            plannersRead = written;
            plannersProblem = null;
            var names = FleetPlanners.Names().ToList();
            try { names.AddRange(PlannerRegistry.Load().Select(p => p.Name)); }
            catch (System.Exception e) { plannersProblem = e.Message; }   // the user's own file: said, and the inspector goes on
            plannerNames = names.ToArray();
        }

        // The planner's name as a text (another computer may have it) with the ones found here to pick from.
        private void DrawPlanner()
        {
            if (Event.current.type == EventType.Layout || plannerNames == null) ReadPlanners();
            var planner = serializedObject.FindProperty("planner");
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.PropertyField(planner);
                int picked = EditorGUILayout.Popup(-1, plannerNames, GUILayout.Width(20));
                if (picked >= 0) planner.stringValue = plannerNames[picked];
            }
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Planner");
            if (plannersProblem != null) EditorGUILayout.HelpBox(plannersProblem, MessageType.Warning);
            string name = planner.stringValue.Trim();
            // also without a planner: a study that compares it with none reads both
            if (name.Length > 0 && !plannerNames.Contains(name) && FleetPlanners.Find(name) == null)
                EditorGUILayout.HelpBox($"This computer has no planner '{name}': the model does not run here.", MessageType.Warning);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("plannerParameters"), true);
            var wait = serializedObject.FindProperty("longestWait");
            EditorGUILayout.PropertyField(wait);
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Longest Wait");
            if (name.Length > 0 && wait.floatValue <= 0)
                EditorGUILayout.HelpBox("A planner needs a Longest Wait above 0.", MessageType.Warning);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("planLatency"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("announcementError"));
        }

        // How many loads a member carries and which go together.
        private void DrawRounds()
        {
            var capacity = serializedObject.FindProperty("capacity");
            var rounds = serializedObject.FindProperty("rounds");
            EditorGUILayout.PropertyField(capacity);
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Capacity");
            if (capacity.floatValue <= 0 && rounds.enumValueIndex == 0) return;
            EditorGUILayout.PropertyField(rounds);
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Rounds");
            if (rounds.enumValueIndex == 0) return;
            EditorGUILayout.PropertyField(serializedObject.FindProperty("fillWait"));
            if (rounds.enumValueIndex == (int)SimuLean.Resources.RoundRule.AnyPickUp && serializedObject.FindProperty("fillWait").floatValue > 0)
                EditorGUILayout.PropertyField(serializedObject.FindProperty("waitAtEachPickUp"),
                    new GUIContent("Wait At Each Pick Up", serializedObject.FindProperty("waitAtEachPickUp").tooltip));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("dropOrder"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("maxDetour"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("oneDrop"), new GUIContent("One Drop", serializedObject.FindProperty("oneDrop").tooltip));
            if (capacity.floatValue <= 0) EditorGUILayout.HelpBox("Rounds need a Capacity above 0.", MessageType.Warning);
            else if (serializedObject.FindProperty("assignment").enumValueIndex == (int)SimuLean.Resources.AssignmentMode.Batch
                     && serializedObject.FindProperty("planner").stringValue.Trim().Length > 0)
                EditorGUILayout.HelpBox("With a planner this rule, the drop order and the detour are not used: the planner makes the rounds, if it reads them (one load per trip if it does not).", MessageType.Info);
        }

        private static void DrawPlan(FleetPlanning planning)
        {
            EditorGUILayout.LabelField($"Planner {planning.Name}: {planning.Plans} plans, {planning.NoPlans} without an answer, " +
                                       $"{planning.ServedOutside} tasks given outside the plan, {planning.SolvingSeconds:F1} s waiting for it");
            var plan = planning.LastPlan;
            if (plan == null) return;
            EditorGUILayout.LabelField($"Last plan at {planning.LastPlanTime:F1}: {plan.Status}" +
                                       (double.IsNaN(plan.Objective) ? "" : $", objective {plan.Objective:G5}") +
                                       (double.IsNaN(plan.Bound) ? "" : $", bound {plan.Bound:G5}"));
            EditorGUI.indentLevel++;
            foreach (var m in planning.Told().Members) EditorGUILayout.LabelField(m.Name, m.Next.Count > 0 ? m.Text() : "nothing left of it");
            EditorGUI.indentLevel--;
        }

        public override bool RequiresConstantRepaint() => Application.isPlaying;

        public override void OnInspectorGUI()
        {
            using var rows = SimuLeanGUI.RoomyRows.Begin();
            serializedObject.Update();
            var team = (UnityResourceTeam)target;
            DrawHeader(team);
            bool abroad = team.travel != TeamTravel.Abstract;
            if (team.members == null || team.members.Count == 0) EditorGUILayout.HelpBox("The team has no members: its requests will never be served.", MessageType.Warning);
            if (abroad && team.homeNode == null && !ExtractionRules.UsesAutoPoints(team.travel)) EditorGUILayout.HelpBox("Spatial travel needs a home node (Travel).", MessageType.Warning);
            if (SimuLeanGUI.Section("Team.Members", "Members", true, team.members.Count.ToString())) DrawMembers(team);
            if (SimuLeanGUI.Section("Team.Requests", "Requests", true, Chosen("assignment"))) DrawRequests();
            if (SimuLeanGUI.Section("Team.Travel", "Travel", true, Chosen("travel"))) DrawTravel();
            if (abroad && SimuLeanGUI.Section("Team.Look", "Visual", false)) DrawLook();
            var way = serializedObject.FindProperty("travel").enumValueIndex;
            if (SimuLeanGUI.Section("Team.Energy", "Energy", team.useEnergy, team.useEnergy ? "batteries" : "none"))
                EnergySection(way == (int)TeamTravel.Network || way == (int)TeamTravel.Straight);
            if (SimuLeanGUI.Section("Team.Turnaround", "Turnaround", team.useTurnaround, team.useTurnaround ? "after each task" : "none")) TurnaroundSection();
            serializedObject.ApplyModifiedProperties();

            if (!Application.isPlaying || team.Dispatcher == null) return;
            DrawLive(team);
        }

        private string Chosen(string field)
        {
            var p = serializedObject.FindProperty(field);
            return p.enumDisplayNames[p.enumValueIndex];
        }

        private void DrawMembers(UnityResourceTeam team)
        {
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
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Add members");
        }

        // which request first, for which member, and how many at a time
        private void DrawRequests()
        {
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
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Resource Order");
            EditorGUILayout.PropertyField(serializedObject.FindProperty("resourceOrderName"),
                new GUIContent("Resource Order Name", serializedObject.FindProperty("resourceOrderName").tooltip));
            var assignment = serializedObject.FindProperty("assignment");
            EditorGUILayout.PropertyField(assignment);
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Assignment");
            if (assignment.enumValueIndex == (int)SimuLean.Resources.AssignmentMode.Batch)
            {
                EditorGUILayout.PropertyField(serializedObject.FindProperty("batchPeriod"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("assignmentRule"));
                DrawPlanner();
            }
            else if (serializedObject.FindProperty("planner").stringValue.Trim().Length > 0)
            {
                // one left from a batch: the check says that it is never asked, and here it can be cleared
                EditorGUILayout.DelayedTextField(serializedObject.FindProperty("planner"));
                EditorGUILayout.HelpBox("This planner is not asked: only Assignment = Batch uses one. Clear it if it is not wanted.", MessageType.Info);
            }
            DrawRounds();
            EditorGUILayout.PropertyField(serializedObject.FindProperty("jobOnMemberStop"),
                new GUIContent("On Stop", "A member's breakdown during work with a preemption mode: hand the work over to any member, or wait for the same one."));
        }

        private void DrawTravel()
        {
            var unitsProp = serializedObject.FindProperty("units");
            EditorGUILayout.PropertyField(unitsProp);
            bool physical = unitsProp.enumValueIndex == (int)SimuLean.Serialization.ResourceUnits.Physical;
            EditorGUILayout.LabelField(" ", UnitsNote(physical), EditorStyles.miniLabel);
            var travel = serializedObject.FindProperty("travel");
            EditorGUILayout.PropertyField(travel);
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Travel");
            if (travel.enumValueIndex != (int)TeamTravel.Abstract)
            {
                EditorGUI.indentLevel++;
                if (travel.enumValueIndex == (int)TeamTravel.Network)
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("network"));
                    GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Network");
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("routeBy"));
                    GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Route By");
                    var traffic = serializedObject.FindProperty("traffic");
                    EditorGUILayout.PropertyField(traffic);
                    if (traffic.boolValue)
                    {
                        EditorGUI.indentLevel++;
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("trafficDeadlocks"), new GUIContent("Deadlocks"));
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("turnTime"), new GUIContent($"Turn Time per 90° ({(physical ? "s" : "time units")})"));
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("vehicleLength"), new GUIContent("Vehicle Length (m)"));
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("vehicleGap"), new GUIContent("Gap Between Vehicles (m)"));
                        EditorGUILayout.PropertyField(serializedObject.FindProperty("rerouteAtCrossings"), new GUIContent("Re-route At Crossings", "Around closed crossings.\n" + serializedObject.FindProperty("rerouteAtCrossings").tooltip));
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
                    EditorGUILayout.PropertyField(useRail, new GUIContent("Use Rail", "The members never pass each other.\n" + useRail.tooltip));
                    if (useRail.boolValue) EditorGUILayout.PropertyField(serializedObject.FindProperty("rail"), true);
                }
                EditorGUILayout.PropertyField(serializedObject.FindProperty("homeNode"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("returnHome"), new GUIContent("Return Home", "After each task.\n" + serializedObject.FindProperty("returnHome").tooltip));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("approachBeforeStart"), new GUIContent("Approach Before Start"));
                EditorGUILayout.PropertyField(serializedObject.FindProperty("followRiders"), new GUIContent("Follow Riding Elements"));
                if (travel.enumValueIndex == (int)TeamTravel.Network || travel.enumValueIndex == (int)TeamTravel.Straight)
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("parkingNodes"), true);
                    var park = serializedObject.FindProperty("parkWhenIdle");
                    EditorGUILayout.PropertyField(park, new GUIContent("Park When Idle", "It stays available.\n" + park.tooltip));
                    if (park.boolValue && serializedObject.FindProperty("parkingNodes").arraySize == 0)
                        EditorGUILayout.HelpBox("Park When Idle needs Parking Nodes.", MessageType.Warning);
                }
                if (travel.enumValueIndex != (int)TeamTravel.Axes)
                {
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("speed"), new GUIContent($"Speed ({(physical ? "m/s" : "dist/unit")})"));
                    EditorGUILayout.PropertyField(serializedObject.FindProperty("speedLoaded"), new GUIContent("Speed When Loaded", "0 = the same.\n" + serializedObject.FindProperty("speedLoaded").tooltip));
                }
                EditorGUI.indentLevel--;
            }
        }

        private void DrawLook()
        {
            EditorGUILayout.PropertyField(serializedObject.FindProperty("memberPrefab"));
            CraneFinish(serializedObject.FindProperty("memberPrefab").objectReferenceValue as GameObject,
                        serializedObject.FindProperty("craneView.loadGear"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("craneRigs"), true);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("craneView"), true);
            EditorGUILayout.PropertyField(serializedObject.FindProperty("carriedItemOffset"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("showMembers"));
            EditorGUILayout.PropertyField(serializedObject.FindProperty("loadKeepsHeading"));
            if (serializedObject.FindProperty("useEnergy").boolValue)
                EditorGUILayout.PropertyField(serializedObject.FindProperty("showBatteries"), new GUIContent("Show Batteries"));
        }

        private static void DrawLive(UnityResourceTeam team)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Live", EditorStyles.boldLabel);
            var d = team.Dispatcher;
            EditorGUILayout.LabelField($"Served {d.Served}  |  waiting requests {d.Requests.Count}");
            if (d.Planning is FleetPlanning planning) DrawPlan(planning);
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

        // The turnaround after each task (time, optional crew): shown when Use Turnaround is on.
        private void TurnaroundSection()
        {
            var use = serializedObject.FindProperty("useTurnaround");
            EditorGUILayout.PropertyField(use, new GUIContent("Use Turnaround", "After each task.\n" + use.tooltip));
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

        // A hall crane's finish: the bare hook or one of the library's load gears (another model: Crane View ▸ Load Gear)
        private static void CraneFinish(GameObject member, SerializedProperty gear)
        {
            if (member == null || member.GetComponentInChildren<UnityOverheadCrane>(true) == null) return;
            var names = new System.Collections.Generic.List<string> { "Bare Hook" };
            var models = new System.Collections.Generic.List<Object> { null };
            foreach (var (name, id) in CraneLoadGear.Library)
            {
                var model = LibraryModels.Load(id);
                if (model != null) { names.Add(name); models.Add(model); }
            }
            int now = models.IndexOf(gear.objectReferenceValue);
            if (now < 0) { now = names.Count; names.Add(gear.objectReferenceValue.name); models.Add(gear.objectReferenceValue); }
            if (names.Count == 1) return;
            int chosen = EditorGUILayout.Popup(new GUIContent("Crane Finish", gear.tooltip), now, names.ToArray());
            if (chosen != now) gear.objectReferenceValue = models[chosen];
        }

        // Batteries and charging (the team's energy group): shown when Use Energy is on.
        private void EnergySection(bool onNodes)
        {
            var use = serializedObject.FindProperty("useEnergy");
            EditorGUILayout.PropertyField(use, new GUIContent("Use Energy", "Batteries and charging.\n" + use.tooltip));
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
