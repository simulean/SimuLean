using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>Source inspector (<see cref="SElementInspector"/>): inter-arrival or schedule table.</summary>
    [CustomEditor(typeof(UnitySource))]
    [CanEditMultipleObjects]
    public class UnitySourceEditor : SElementInspector
    {
        private bool showDataPreview;
        private Vector2 previewScroll;

        protected override bool DrawsReceive => false;

        private SourceMode Mode => (SourceMode)Prop("mode").enumValueIndex;

        protected override string[] DrawnFields => new[]
        {
            "mode", "interArrivalDistribution", "itemsPerArrival", "ratePeriods", "dataTable", "tableSource", "tableDatabase", "demandFactor", "arrivalsOnStop", "createLabels",
            "itemPrefab", "carrierColumn", "carrierPrefab", "carrierFloor", "sizeFromModel", "itemPosition", "separation",
        };

        // the loaded copy of the schedule table (set by its Load button)
        protected override string[] HiddenFields => new[] { "serializedData" };

        protected override string[] MoreFields => new[] { "demandFactor", "arrivalsOnStop" };
        protected override string[] VisualFields => new[] { "itemPrefab", "sizeFromModel", "separation" };
        protected override string LabelOf(string field)
        {
            switch (field)
            {
                case "interArrivalDistribution": return "Time between arrivals";
                case "itemsPerArrival": return "Items per arrival";
                case "arrivalsOnStop": return "On stop";
                case "createLabels": return "Item labels";
                default: return null;
            }
        }

        protected override string TimeField => Mode == SourceMode.InterArrival ? "interArrivalDistribution" : null;

        protected override void DrawParameters()
        {
            EditorGUILayout.PropertyField(Prop("mode"), new GUIContent("Mode",
                "InterArrival: items arrive with a time between arrivals.\nSchedule: items arrive as listed in a table.\n" +
                "RateTable: random arrivals (Poisson) at a rate that changes by period; rate 0 = none."));
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Mode");
            if (Mode == SourceMode.InterArrival)
            {
                EditorGUILayout.PropertyField(Prop("interArrivalDistribution"),
                    new GUIContent("Time between arrivals", "Constant 0 = items as fast as the next element takes them."));
                GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Time between arrivals");
                EditorGUILayout.PropertyField(Prop("itemsPerArrival"), new GUIContent("Items per arrival",
                    "The items that come together at each arrival (a batch); they leave one after another."));
            }
            else if (Multi)
            {
                // several sources: their table fields, without the buttons and previews that act on one table
                if (Mode == SourceMode.RateTable)
                    EditorGUILayout.PropertyField(Prop("ratePeriods"), new GUIContent("Rate periods", Prop("ratePeriods").tooltip), true);
                EditorGUILayout.PropertyField(Prop("tableSource"), new GUIContent("Table source", Prop("tableSource").tooltip));
                EditorGUILayout.PropertyField(Prop("tableDatabase"), new GUIContent("Database", "Empty = the project database (the Data tab)"));
                EditorGUILayout.PropertyField(Prop("dataTable"), new GUIContent("Data table", Prop("dataTable").tooltip));
            }
            else if (Mode == SourceMode.RateTable)
            {
                var source = (UnitySource)target;
                if (source.dataTable == null && !source.ReadsTableSource)
                    EditorGUILayout.PropertyField(Prop("ratePeriods"), new GUIContent("Rate periods", Prop("ratePeriods").tooltip), true);
                if (source.ratePeriods == null || source.ratePeriods.Count == 0) DrawSchedule();
            }
            else DrawSchedule();
            EditorGUILayout.PropertyField(Prop("createLabels"),
                new GUIContent("Item labels", "Labels every created item gets, 'name = expression' (e.g. prio = 5, sku = 'A-07'; text in quotes)."), true);
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Item labels");
        }

        protected override void DrawMore()
        {
            EditorGUILayout.PropertyField(Prop("demandFactor"), new GUIContent("Demand factor",
                "1 = as given; 1.2 = 20 % more arrivals. A study parameter (demand scenarios)."));
            EditorGUILayout.PropertyField(Prop("arrivalsOnStop"), new GUIContent("On stop", Prop("arrivalsOnStop").tooltip));
        }

        protected override void DrawVisual()
        {
            EditorGUILayout.PropertyField(Prop("itemPrefab"), new GUIContent("Item prefab", "The visual of each created item."));
            if (((UnitySource)target).mode == SourceMode.Schedule && !string.IsNullOrWhiteSpace(((UnitySource)target).carrierColumn))
            {
                EditorGUILayout.PropertyField(Prop("carrierPrefab"), new GUIContent("Carrier prefab", Prop("carrierPrefab").tooltip));
                EditorGUILayout.PropertyField(Prop("carrierFloor"), new GUIContent("Carrier floor", Prop("carrierFloor").tooltip));
            }
            EditorGUILayout.PropertyField(Prop("sizeFromModel"), new GUIContent("Size from model", Prop("sizeFromModel").tooltip));
            EditorGUILayout.PropertyField(Prop("itemPosition"), new GUIContent("Item position", "Where items appear."));
            SimuLeanGUI.Field(Prop("separation"), new GUIContent("Item spacing", "Spacing of the items waiting to leave."));
        }

        protected override void CollectIssues(SElement element, List<InspectorIssue> issues)
        {
            var source = (UnitySource)element;
            var mode = source.mode;
            if (source.ReadsTableSource)
            {
                if (!source.IsDataLoaded())
                    issues.Add(new InspectorIssue(MessageType.Info, "The table is read from its table source when a run starts; load a preview copy to see it.",
                        "Load data", source.LoadDataInEditor));
            }
            else if (mode == SourceMode.RateTable && !source.ReadsDataTable && (source.ratePeriods == null || source.ratePeriods.Count == 0))
                issues.Add(new InspectorIssue(MessageType.Warning, "RateTable mode: add the rate periods (start, rate), or choose a data table " +
                    "with the columns Start and Rate (Parameters)."));
            else if (mode == SourceMode.Schedule && !source.ReadsDataTable)
                issues.Add(new InspectorIssue(MessageType.Warning, "Schedule mode: choose the data table with the arrivals (Parameters).",
                    "New data table", () => NewDataTable(source)));
            if (LostReferences.NoItemPrefab(source) is string none) issues.Add(new InspectorIssue(MessageType.Info, none));
        }

        private void DrawSchedule()
        {
            var source = (UnitySource)target;
            EditorGUILayout.PropertyField(Prop("carrierColumn"), new GUIContent("Carrier column", Prop("carrierColumn").tooltip));
            EditorGUILayout.PropertyField(Prop("tableSource"), new GUIContent("Table source",
                "Read when a run starts: 'sql:SELECT …' (project database) or a block breakdown part 'naval:blocks:block_breakdown'. Empty = the data table."));
            if (!string.IsNullOrWhiteSpace(source.tableSource))
                EditorGUILayout.PropertyField(Prop("tableDatabase"), new GUIContent("Database", "Empty = the project database (the Data tab)"));
            if (!source.ReadsTableSource)
            {
                // the arrivals are a data table of the model
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.PropertyField(Prop("dataTable"), new GUIContent("Data table",
                    "The model's data table with the arrivals: one row per arrival (Time, Name, Q and label columns). Read when each run starts."));
                if (source.dataTable == null && GUILayout.Button("New", EditorStyles.miniButton, GUILayout.Width(40))) NewDataTable(source);
                EditorGUILayout.EndHorizontal();
                GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Data table");
                if (source.dataTable != null)
                {
                    var rows = source.dataTable.Rows;
                    EditorGUILayout.LabelField(" ", $"\"{source.dataTable.TableName}\" · {source.dataTable.source} · " +
                                                    $"{(rows.Count == 0 ? 0 : rows.Values.First().Count)} rows", EditorStyles.miniLabel);
                }
                return;
            }
            // the table source: a preview copy of what a run will read
            var r = EditorGUI.PrefixLabel(EditorGUILayout.GetControlRect(), new GUIContent("Data"));
            if (source.IsDataLoaded())
            {
                var cols = source.GetColumnNames();
                float w = (r.width - 4) / 3;
                GUI.Label(new Rect(r.x, r.y, w, r.height), $"{source.GetItemCount()} rows · {cols.Count} columns", EditorStyles.miniLabel);
                if (GUI.Button(new Rect(r.x + w + 2, r.y, w, r.height), "Reload")) source.LoadDataInEditor();
                if (GUI.Button(new Rect(r.x + 2 * w + 4, r.y, w, r.height), "Clear")) source.ClearData();
                showDataPreview = EditorGUILayout.Foldout(showDataPreview, "Preview", true);
                if (showDataPreview) DrawDataPreview(source);
            }
            else if (GUI.Button(r, "Load a preview of the table source")) source.LoadDataInEditor();
        }

        /// <summary>A new inline data table named after the source, placed in the Data group and linked.</summary>
        private static void NewDataTable(UnitySource source)
        {
            var go = new GameObject(source.name + " table");
            Undo.RegisterCreatedObjectUndo(go, "New data table");
            var t = Undo.AddComponent<UnityDataTable>(go);
            t.tableName = source.name;
            t.Rows = new Dictionary<string, List<string>>
            {
                ["Time"] = new List<string> { "0" }, ["Name"] = new List<string> { source.name }, ["Q"] = new List<string> { "1" },
            };
            if (ModelHierarchy.AutoOrganize) ModelHierarchy.Place(go);
            Undo.RecordObject(source, "New data table");
            source.dataTable = t;
            EditorUtility.SetDirty(source);
            Selection.activeObject = go;
        }

        private void DrawDataPreview(UnitySource source)
        {
            var data = source.GetArrivalsTable();
            if (data == null || data.Count == 0) return;
            var cols = data.Keys.ToList();
            int rows = data.Values.First().Count, shown = Mathf.Min(10, rows);
            previewScroll = EditorGUILayout.BeginScrollView(previewScroll, GUILayout.MaxHeight(220));
            EditorGUILayout.BeginHorizontal();
            EditorGUILayout.LabelField("#", EditorStyles.miniBoldLabel, GUILayout.Width(30));
            foreach (var c in cols) EditorGUILayout.LabelField(c, EditorStyles.miniBoldLabel, GUILayout.Width(90));
            EditorGUILayout.EndHorizontal();
            for (int i = 0; i < shown; i++)
            {
                EditorGUILayout.BeginHorizontal();
                EditorGUILayout.LabelField(i.ToString(), EditorStyles.miniLabel, GUILayout.Width(30));
                foreach (var c in cols)
                {
                    string v = data[c][i];
                    EditorGUILayout.LabelField(v.Length > 14 ? v.Substring(0, 12) + "…" : v, EditorStyles.miniLabel, GUILayout.Width(90));
                }
                EditorGUILayout.EndHorizontal();
            }
            if (rows > shown) EditorGUILayout.LabelField($"… {rows - shown} more rows", EditorStyles.miniLabel);
            EditorGUILayout.EndScrollView();
        }
    }
}
