using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>Multi-Server inspector (<see cref="SElementInspector"/>).</summary>
    [CustomEditor(typeof(UnityMultiServer))]
    [CanEditMultipleObjects]
    public class UnityMultiServerEditor : SElementInspector
    {
        protected override string[] DrawnFields => new[]
        {
            "capacity", "delayStrategy", "offerOrder", "offerScan", "reserveExit", "slotLabel",
            "inItemPosition", "outItemPosition", "separation", "serverAnimator", "outputItemPrefab",
        };

        protected override string[] MoreFields => new[] { "offerOrder", "offerScan", "reserveExit", "slotLabel" };
        protected override string[] VisualFields => new[] { "separation", "outputItemPrefab" };
        protected override string LabelOf(string field)
        {
            switch (field)
            {
                case "capacity": return "Servers";
                case "delayStrategy": return "Process time";
                case "offerOrder": return "Release order";
                case "offerScan": return "Items looked at";
                default: return null;
            }
        }


        protected override void DrawParameters()
        {
            EditorGUILayout.PropertyField(Prop("capacity"), new GUIContent("Servers", "Items processed at the same time (parallel slots)."));
            EditorGUILayout.PropertyField(Prop("delayStrategy"), new GUIContent("Process time", "Time each item is processed (per slot)."));
            GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Process time");
        }

        protected override bool IsUsed(string field) => field != "offerScan" || Prop("offerOrder").enumValueIndex == (int)OfferOrder.AnyAccepted;

        protected override void DrawMore()
        {
            var release = Prop("offerOrder");
            EditorGUILayout.PropertyField(release, new GUIContent("Release order", release.tooltip));
            if (release.enumValueIndex == (int)OfferOrder.AnyAccepted)
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.PropertyField(Prop("offerScan"), new GUIContent("Items looked at", Prop("offerScan").tooltip));
                EditorGUI.indentLevel--;
            }
            var reserve = Prop("reserveExit");
            EditorGUILayout.PropertyField(reserve, new GUIContent("Reserve Exit", reserve.tooltip));
            EditorGUILayout.PropertyField(Prop("slotLabel"), new GUIContent("Slot label", Prop("slotLabel").tooltip));
        }

        protected override void DrawVisual()
        {
            EditorGUILayout.PropertyField(Prop("inItemPosition"),
                new GUIContent("Item position", "Centre of the slots (one per server). Empty = the top of the element's footprint."));
            EditorGUILayout.PropertyField(Prop("outItemPosition"),
                new GUIContent("Out position", "Optional: items move towards here while processed."));
            SimuLeanGUI.Field(Prop("separation"),
                new GUIContent("Slot spacing", "Distance between the servers' slots. 0 = automatic, from the size of the items."));
            EditorGUILayout.PropertyField(Prop("serverAnimator"),
                new GUIContent("Animator", "Optional: its WorkInProgress flag is on while a slot processes."));
            EditorGUILayout.PropertyField(Prop("outputItemPrefab"), new GUIContent("Output look", Prop("outputItemPrefab").tooltip));
        }

        protected override void CollectIssues(SElement element, List<InspectorIssue> issues)
        {
            var server = (UnityMultiServer)element;
            if (server.capacity < 1)
                issues.Add(new InspectorIssue(MessageType.Error, "Servers must be at least 1.", "Set to 1", () =>
                {
                    using (var so = new SerializedObject(server))
                    {
                        so.FindProperty("capacity").intValue = 1;
                        so.ApplyModifiedProperties();
                    }
                }));
        }
    }
}
