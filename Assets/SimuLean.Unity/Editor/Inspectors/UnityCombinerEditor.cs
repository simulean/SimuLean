using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>Combiner inspector (<see cref="SElementInspector"/>).</summary>
    [CustomEditor(typeof(UnityCombiner))]
    [CanEditMultipleObjects]
    public class UnityCombinerEditor : SElementInspector
    {
        protected override bool DrawsReceive => false;   // the inputs are shown below (Flow)

        private UnityCombiner Combiner => (UnityCombiner)target;

        protected override string[] DrawnFields => new[]
        {
            "requirements", "capacity", "delayStrategy", "batchMode", "updateRequirements", "updateLabels", "pullModeType",
            "singleLabelName", "singleLabelValue", "multiLabelPairs", "reserveExit", "slotLabel", "heightLabel", "partsPerLayer", "copyComponentLabels",
            "stockFromComponents", "stockSkuLabel", "stockUnitsLabel", "stockLabelPrefix",
            "inputOrder", "listInputs",
            "visualMode", "drawMainItem", "combinedItemPrefab", "itemPosition", "outItemPosition", "separation", "assemblySpacing",
            "componentLayout", "componentEntries", "animateAssembly", "serverAnimator",
        };

        protected override string[] MoreFields => new[] { "updateRequirements", "updateLabels", "reserveExit", "slotLabel", "heightLabel", "partsPerLayer", "copyComponentLabels", "stockFromComponents", "stockSkuLabel", "stockUnitsLabel", "stockLabelPrefix" };
        protected override string[] VisualFields => new[] { "visualMode", "drawMainItem", "separation", "assemblySpacing", "componentLayout", "componentEntries", "animateAssembly" };
        protected override string LabelOf(string field)
        {
            switch (field)
            {
                case "requirements": return "Components per input";
                case "capacity": return "Assemblies";
                case "delayStrategy": return "Process time";
                case "batchMode": return "Keep components";
                case "updateRequirements": return "Components from labels";
                case "pullModeType": return "Component admission";
                case "stockFromComponents": return "Components as stock";
                default: return null;
            }
        }


        protected override void DrawParameters()
        {
            EditorGUILayout.PropertyField(Prop("requirements"),
                new GUIContent("Components per input", "How many items each component input gives to one main item (one entry per component input)."), true);
            EditorGUILayout.PropertyField(Prop("capacity"), new GUIContent("Assemblies", Prop("capacity").tooltip));
            EditorGUILayout.PropertyField(Prop("delayStrategy"), new GUIContent("Process time", "Time to assemble one main item."));
            EditorGUILayout.PropertyField(Prop("batchMode"),
                new GUIContent("Keep components", "On: the components travel on inside the main item (batch). Off: they are consumed."));
            var pull = Prop("pullModeType");
            EditorGUILayout.PropertyField(pull, new GUIContent("Component admission", "Which component items it accepts."));
            EditorGUI.indentLevel++;
            switch ((UnityCombiner.PullModeType)pull.enumValueIndex)
            {
                case UnityCombiner.PullModeType.SingleLabel:
                    EditorGUILayout.PropertyField(Prop("singleLabelName"), new GUIContent("Label"));
                    EditorGUILayout.PropertyField(Prop("singleLabelValue"), new GUIContent("Value", "Empty = the main item's value of the label."));
                    break;
                case UnityCombiner.PullModeType.MultiLabel:
                    EditorGUILayout.PropertyField(Prop("multiLabelPairs"), new GUIContent("Label = value pairs"), true);
                    break;
            }
            EditorGUI.indentLevel--;
        }

        protected override void DrawMore()
        {
            var update = Prop("updateRequirements");
            EditorGUILayout.PropertyField(update, new GUIContent("Components from labels", "Read the requirements from labels of the main item."));
            if (update.boolValue)
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.PropertyField(Prop("updateLabels"), new GUIContent("Labels", "One label per component input."), true);
                EditorGUI.indentLevel--;
            }
            EditorGUILayout.PropertyField(Prop("reserveExit"), new GUIContent("Reserve Exit", Prop("reserveExit").tooltip));
            EditorGUILayout.PropertyField(Prop("slotLabel"), new GUIContent("Slot label", Prop("slotLabel").tooltip));
            EditorGUILayout.PropertyField(Prop("heightLabel"), new GUIContent("Height label", Prop("heightLabel").tooltip));
            EditorGUILayout.PropertyField(Prop("partsPerLayer"), new GUIContent("Parts per layer", Prop("partsPerLayer").tooltip));
            EditorGUILayout.PropertyField(Prop("copyComponentLabels"), new GUIContent("Copy component labels", Prop("copyComponentLabels").tooltip));
            var stock = Prop("stockFromComponents");
            EditorGUILayout.PropertyField(stock, new GUIContent("Components as stock", stock.tooltip));
            if (stock.boolValue)
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.PropertyField(Prop("stockSkuLabel"), new GUIContent("SKU label", Prop("stockSkuLabel").tooltip));
                EditorGUILayout.PropertyField(Prop("stockUnitsLabel"), new GUIContent("Units label", Prop("stockUnitsLabel").tooltip));
                EditorGUILayout.PropertyField(Prop("stockLabelPrefix"), new GUIContent("Stock label prefix", Prop("stockLabelPrefix").tooltip));
                EditorGUI.indentLevel--;
            }
        }

        protected override void DrawFlowExtra()
        {
            SimuLeanGUI.SubHeader("Inputs (0 = main, then one per component)");
            var slots = Combiner.ResolveInputSlots();
            for (int i = 0; i < slots.Count; i++)
            {
                var li = Combiner.ListInputAt(i);
                string feeder = li != null ? $"list '{li.list.ListName}'" : slots[i] != null ? slots[i].name : "— missing —";
                SimuLeanGUI.Row(i == 0 ? "Main" : $"Component {i}", feeder);
            }
            EditorGUILayout.PropertyField(Prop("inputOrder"),
                new GUIContent("Input order", "[0] = main input, then the component inputs. Unlisted connected elements follow in hierarchy order."), true);
            EditorGUILayout.PropertyField(Prop("listInputs"),
                new GUIContent("List inputs", "Inputs pulled from a list instead of a connection (0 = main, k = component k)."), true);
        }

        protected override void DrawVisual()
        {
            var mode = Prop("visualMode");
            EditorGUILayout.PropertyField(mode, new GUIContent("Assembled look",
                "Attach: the components ride on top of the main item.\nMainOnly: they disappear.\nNewItem: a new visual replaces them all."));
            if (mode.enumValueIndex == (int)UnityCombiner.VisualMode.Attach)
                EditorGUILayout.PropertyField(Prop("drawMainItem"), new GUIContent("Draw main item", Prop("drawMainItem").tooltip));
            if (mode.enumValueIndex == (int)UnityCombiner.VisualMode.NewItem)
                EditorGUILayout.PropertyField(Prop("combinedItemPrefab"), new GUIContent("Assembled item prefab", "Empty = Attach."));
            EditorGUILayout.PropertyField(Prop("itemPosition"), new GUIContent("Item position", "Where the assembly happens. Empty = the top of the footprint."));
            EditorGUILayout.PropertyField(Prop("outItemPosition"), new GUIContent("Out position", "Optional: the assembled item moves here while processed."));
            SimuLeanGUI.Field(Prop("separation"), new GUIContent("Component spacing", "0 = automatic, from the size of the items."));
            SimuLeanGUI.Field(Prop("assemblySpacing"), new GUIContent("Assembly spacing", Prop("assemblySpacing").tooltip));
            EditorGUILayout.PropertyField(Prop("componentLayout"), new GUIContent("Component layout", Prop("componentLayout").tooltip));
            EditorGUILayout.PropertyField(Prop("componentEntries"), new GUIContent("Component entries", Prop("componentEntries").tooltip), true);
            EditorGUILayout.PropertyField(Prop("animateAssembly"), new GUIContent("Animate assembly", Prop("animateAssembly").tooltip));
            EditorGUILayout.PropertyField(Prop("serverAnimator"), new GUIContent("Animator", "Optional: WorkInProgress while assembling."));
        }

        protected override void CollectIssues(SElement element, List<InspectorIssue> issues)
        {
            var c = (UnityCombiner)element;
            int needed = (c.requirements?.Length ?? 0) + 1, fed = c.FedInputCount();
            if (fed != needed)
                issues.Add(new InspectorIssue(MessageType.Warning,
                    $"{fed} input(s) fed, {needed} needed (1 main + one per component input). Connect elements to it or add list inputs.",
                    "Connect…", () => SimuLeanConnectTool.Activate()));
            var order = c.ResolveInputOrder();
            if (order.Count > 0 && (c.inputOrder == null || c.inputOrder.Count < order.Count))
                issues.Add(new InspectorIssue(MessageType.Info, "The input order follows the hierarchy: fix it so moving objects cannot change it.",
                    "Fix order", () =>
                    {
                        Undo.RecordObject(c, "Fix combiner input order");
                        c.inputOrder = new List<SElement>(c.ResolveInputOrder());
                        EditorUtility.SetDirty(c);
                    }));
        }
    }
}
