using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// Several elements of one type selected edit together in their SimuLean inspector instead of Unity's
    /// "Multi-object editing not supported": every element inspector allows it, the problems of the selection are told
    /// once with how many elements have them, and an edit that reached several objects is named in a short note.
    /// </summary>
    public class MultiEditInspectorTests
    {
        [Test]
        public void EveryElementInspectorAllowsSeveralObjects()
        {
            var problems = new List<string>();
            foreach (var type in TypeCache.GetTypesWithAttribute<CustomEditor>())
            {
                if (type.IsAbstract || !typeof(UnityEditor.Editor).IsAssignableFrom(type)) continue;
                bool forElement = typeof(SElementInspector).IsAssignableFrom(type);
                foreach (var attr in type.GetCustomAttributes<CustomEditor>(false))
                    forElement |= InspectedType(attr) is Type t && typeof(SElement).IsAssignableFrom(t);
                // Unity reads the attribute on the editor class itself, not on its base
                if (forElement && !Attribute.IsDefined(type, typeof(CanEditMultipleObjects), false))
                    problems.Add($"{type.Name}: an element inspector without [CanEditMultipleObjects]");
            }
            Assert.IsEmpty(problems, string.Join("\n", problems));
        }

        [Test]
        public void TwoElementsOfATypeGetTheirSimuLeanInspector()
        {
            var problems = new List<string>();
            foreach (var type in TypeCache.GetTypesDerivedFrom<SElement>())
            {
                if (type.IsAbstract || type.IsGenericTypeDefinition) continue;
                var a = new GameObject("MultiEditA") { hideFlags = HideFlags.HideAndDontSave };
                var b = new GameObject("MultiEditB") { hideFlags = HideFlags.HideAndDontSave };
                UnityEditor.Editor editor = null;
                try
                {
                    var ca = a.AddComponent(type);
                    var cb = b.AddComponent(type);
                    if (ca == null || cb == null) continue;
                    editor = UnityEditor.Editor.CreateEditor(new Object[] { ca, cb });
                    if (!(editor is SElementInspector))
                        problems.Add($"{type.Name}: two selected get {editor?.GetType().Name ?? "no editor"}, not its SimuLean inspector");
                    else if (editor.targets.Length != 2)
                        problems.Add($"{type.Name}: the inspector edits {editor.targets.Length} of the 2 selected");
                }
                finally
                {
                    if (editor != null) Object.DestroyImmediate(editor);
                    Object.DestroyImmediate(a);
                    Object.DestroyImmediate(b);
                }
            }
            Assert.IsEmpty(problems, string.Join("\n", problems));
        }

        [Test]
        public void ProblemsOfSeveralElementsAreToldOnceWithHowManyHaveThem()
        {
            int fixedCount = 0;
            Action shared = () => fixedCount++;
            var perElement = new List<List<InspectorIssue>>
            {
                new List<InspectorIssue> { new InspectorIssue(MessageType.Warning, "no output", "Connect…", shared), new InspectorIssue(MessageType.Error, "capacity", "Set to 1", () => fixedCount += 10) },
                new List<InspectorIssue> { new InspectorIssue(MessageType.Warning, "no output", "Connect…", shared) },
                new List<InspectorIssue> { new InspectorIssue(MessageType.Error, "capacity", "Set to 1", () => fixedCount += 100) },
                new List<InspectorIssue>(),
                new List<InspectorIssue>(),
            };
            var issues = SElementInspector.Aggregate(perElement);
            Assert.AreEqual(2, issues.Count);
            Assert.AreEqual("2 of 5: no output", issues[0].Text);
            Assert.AreEqual("2 of 5: capacity", issues[1].Text);
            Assert.AreEqual(MessageType.Error, issues[1].Severity);

            issues[0].Fix();   // the same fix of two elements (open a tool) runs once
            Assert.AreEqual(1, fixedCount);
            issues[1].Fix();   // each element's own fix runs
            Assert.AreEqual(111, fixedCount);

            var all = SElementInspector.Aggregate(new List<List<InspectorIssue>>
            {
                new List<InspectorIssue> { new InspectorIssue(MessageType.Info, "nothing feeds it") },
                new List<InspectorIssue> { new InspectorIssue(MessageType.Info, "nothing feeds it") },
            });
            Assert.AreEqual("All 2: nothing feeds it", all[0].Text);
            Assert.IsNull(all[0].Fix);
        }

        [Test]
        public void AnEditAppliedToSeveralObjectsIsNamedWithTheirCount()
        {
            Assert.AreEqual("Capacity → applied to 5 Queues", SimuLeanGUI.AppliedMessage("Capacity", 5, "Queue"));
            Assert.AreEqual("Multi-Servers", SimuLeanGUI.Plural("Multi-Server"));
            Assert.AreEqual("Boxes", SimuLeanGUI.Plural("Box"));
            Assert.AreEqual("Assemblies", SimuLeanGUI.Plural("Assembly"));
            Assert.AreEqual("Conveyors", SimuLeanGUI.Plural("Conveyor"));
        }

        // CustomEditor keeps the inspected type in a non-public field.
        private static Type InspectedType(CustomEditor attr)
            => typeof(CustomEditor).GetField("m_InspectedType", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(attr) as Type;
    }
}
