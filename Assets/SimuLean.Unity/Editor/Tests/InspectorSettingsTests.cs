using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>What the inspector folds away it tells, and what is given to several elements arrives and is undone at once.</summary>
    public class InspectorSettingsTests
    {
        private readonly List<Object> made = new List<Object>();

        [TearDown]
        public void Clean()
        {
            foreach (var o in made) if (o != null) Object.DestroyImmediate(o);
            made.Clear();
        }

        private T Element<T>(string name) where T : SElement
        {
            var go = new GameObject(name);
            made.Add(go);
            return go.AddComponent<T>();
        }

        private SElementInspector Inspector(params SElement[] elements)
        {
            var e = (SElementInspector)UnityEditor.Editor.CreateEditor(elements.Cast<Object>().ToArray());
            made.Add(e);
            return e;
        }

        [Test]
        public void MoreNamesOnlyWhatIsNotTheDefault()
        {
            var queue = Element<UnityQueue>("Buffer");
            Assert.IsEmpty(Inspector(queue).Changed(Inspector(queue).InMore()));

            queue.gated = true;
            queue.capacity = 77;   // in sight: not one of those folded
            var inspector = Inspector(queue);
            CollectionAssert.AreEqual(new[] { "gated" }, inspector.Changed(inspector.InMore()));
            Assert.AreEqual("Release on command", inspector.LabelText("gated"), "named as its field is labelled");
        }

        /// <summary>The middle of the drawn shape is the distribution's own mean: a wrong formula or range would move it.</summary>
        [Test]
        public void EveryDistributionIsDrawnAroundItsMean()
        {
            var p = new SerializedObject(Element<UnityMultiServer>("Painting")).FindProperty("delayStrategy");
            foreach (RandomProcessType type in Enum.GetValues(typeof(RandomProcessType)))
            {
                p.FindPropertyRelative("strategyType").enumValueIndex = (int)type;
                Assert.IsNull(DistributionCurve.Problem(p, type), type + ": the values it starts with are valid");
                var curve = DistributionCurve.Of(p, type);
                var h = curve?.Heights(4001);
                if (h == null) continue;
                double sum = 0, total = 0;
                for (int i = 0; i < h.Length; i++) { total += h[i]; sum += h[i] * (curve.Low + (curve.High - curve.Low) * i / (h.Length - 1)); }
                double mean = RandomProcessConfigDrawer.Mean(p, type);
                Assert.AreEqual(mean, sum / total, mean * 0.08, type.ToString());
                Assert.AreEqual(1, h.Max(), 1e-3, type + ": the highest point fills the drawing");
            }
        }

        [Test]
        public void TheRoomBetweenRowsIsGivenBack()
        {
            const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var current = typeof(EditorStyles).GetField("s_Current", any);
            var rows = typeof(EditorStyles).GetField("m_LayerMaskField", any);
            Assert.IsTrue(current != null && rows != null, "this version of Unity still has the style");
            // styles of its own: without a window drawn (a batch run) the editor has made none
            object before = current.GetValue(null), styles = new EditorStyles();
            var usual = new GUIStyle();
            rows.SetValue(styles, usual);
            current.SetValue(null, styles);
            try
            {
                using (SimuLeanGUI.RoomyRows.Begin())
                {
                    Assert.Greater(((GUIStyle)rows.GetValue(styles)).margin.top, usual.margin.top);
                    using (SimuLeanGUI.RoomyRows.Begin()) { }
                    Assert.AreNotSame(usual, rows.GetValue(styles), "an inspector inside another does not end it");
                }
                Assert.AreSame(usual, rows.GetValue(styles));
            }
            finally { current.SetValue(null, before); }
        }

        [Test]
        public void ADistributionSaysWhatIsWrongInsteadOfBeingDrawn()
        {
            var p = new SerializedObject(Element<UnityMultiServer>("Painting")).FindProperty("delayStrategy");
            p.FindPropertyRelative("strategyType").enumValueIndex = (int)RandomProcessType.Triangular;
            p.FindPropertyRelative("triangularMin").doubleValue = 9;
            StringAssert.Contains("min ≤ mode ≤ max", DistributionCurve.Problem(p, RandomProcessType.Triangular));
            Assert.IsNull(DistributionCurve.Of(p, RandomProcessType.Triangular));
        }

        [Test]
        public void EveryElementsNewSettingsAreItsDefaults()
        {
            var problems = new List<string>();
            foreach (var type in TypeCache.GetTypesDerivedFrom<SElement>())
            {
                if (type.IsAbstract || type.IsGenericTypeDefinition) continue;
                var go = new GameObject("Defaults") { hideFlags = HideFlags.HideAndDontSave };
                made.Add(go);
                if (!(go.AddComponent(type) is SElement element) || element == null) continue;
                var inspector = Inspector(element);
                var fields = inspector.ParameterFields();
                foreach (string f in inspector.Changed(fields)) problems.Add($"{type.Name}: {f} reads as changed");
                foreach (string f in inspector.InMore()) if (!fields.Contains(f)) problems.Add($"{type.Name}: {f} is in More and is not a parameter");
                if (fields.Count > 0 && fields.All(inspector.InMore().Contains)) problems.Add($"{type.Name}: every setting is folded away");
            }
            Assert.IsEmpty(problems, string.Join("\n", problems));
        }

        [Test]
        public void CopiedSettingsReachTheOthersAndOneUndoTakesThemBack()
        {
            var from = Element<UnityQueue>("A");
            var others = new[] { Element<UnityQueue>("B"), Element<UnityQueue>("C") };
            from.capacity = 12;
            from.slotLabel = "bay";
            from.nextElements = new List<SElement> { others[0] };
            foreach (var o in others) o.capacity = 3;
            Undo.IncrementCurrentGroup();

            SElementInspector.CopySettings(from, others, Inspector(from).CopiedFields());
            Assert.IsTrue(others.All(o => o.capacity == 12 && o.slotLabel == "bay"));
            Assert.IsTrue(others.All(o => o.nextElements == null || o.nextElements.Count == 0), "connections stay each one's own");

            Undo.PerformUndo();
            Assert.IsTrue(others.All(o => o.capacity == 3 && string.IsNullOrEmpty(o.slotLabel)));
            Assert.AreEqual(12, from.capacity);
        }

        [Test]
        public void WhatConnectsAnElementIsNotCopiedHoweverDeepItIs()
        {
            CollectionAssert.DoesNotContain(Inspector(Element<UnityQueue>("Q")).CopiedFields(), "timeoutTarget");
            foreach (var type in TypeCache.GetTypesDerivedFrom<SElement>())
            {
                if (type.IsAbstract || type.IsGenericTypeDefinition) continue;
                var go = new GameObject("Copied") { hideFlags = HideFlags.HideAndDontSave };
                made.Add(go);
                if (!(go.AddComponent(type) is SElement element) || element == null) continue;
                var inspector = Inspector(element);
                foreach (string f in inspector.CopiedFields())
                    if (inspector.ParameterFields().Contains(f))
                        StringAssert.DoesNotMatch("PPtr<\\$(SElement|UnitySimList|UnityTransportNode|Transform)>", inspector.serializedObject.FindProperty(f).type, $"{type.Name}.{f}");
            }
        }

        [Test]
        public void ADistributionThatCannotBeIsAProblemOfItsElement()
        {
            var server = Element<UnityMultiServer>("Mill");
            var issues = new List<InspectorIssue>();
            ElementChecks.Distributions(server, issues);
            Assert.IsEmpty(issues, "a new one is right");
            using (var so = new SerializedObject(server))
            {
                var p = so.GetIterator();
                while (p.NextVisible(true) && p.type != nameof(RandomProcessConfig)) { }
                p.FindPropertyRelative("strategyType").enumValueIndex = (int)RandomProcessType.Uniform;
                p.FindPropertyRelative("uniformMin").doubleValue = 9;
                p.FindPropertyRelative("uniformMax").doubleValue = 2;
                so.ApplyModifiedProperties();
            }
            ElementChecks.Distributions(server, issues);
            Assert.AreEqual(1, issues.Count);
            StringAssert.Contains("min must not be above max", issues[0].Text);
        }

        [Test]
        public void OnlyAWholeNumberIsTakenAsOne()
        {
            Assert.IsTrue(SimuLeanGUI.IsWhole(7) && SimuLeanGUI.IsWhole(-2));
            Assert.IsFalse(SimuLeanGUI.IsWhole(7.5) || SimuLeanGUI.IsWhole(1e12) || SimuLeanGUI.IsWhole(double.NaN));
        }

        [Test]
        public void ATableOfAWholeTypeHasTheOnesBroughtBack()
        {
            Element<UnityQueue>("A");
            var b = Element<UnityQueue>("B");
            var window = ScriptableObject.CreateInstance<ElementTableWindow>();
            made.Add(window);
            window.ShowType(b);
            int all = window.Rows;
            Undo.IncrementCurrentGroup();
            Undo.DestroyObjectImmediate(b.gameObject);
            window.Follow();
            Assert.AreEqual(all - 1, window.Rows);
            Undo.PerformUndo();
            window.Follow();
            Assert.AreEqual(all, window.Rows);
            made.AddRange(UnityCompat.FindAll<UnityQueue>().Where(q => q.name == "B").Select(q => q.gameObject));
        }

        [Test]
        public void TheTableShowsTheUsualSettingsAndThoseThatDiffer()
        {
            var a = Element<UnityQueue>("A");
            var b = Element<UnityQueue>("B");
            b.slotLabel = "bay";
            var window = ScriptableObject.CreateInstance<ElementTableWindow>();
            made.Add(window);

            window.Show(new SElement[] { a, b });
            CollectionAssert.Contains(window.Columns, "capacity");
            CollectionAssert.Contains(window.Columns, "slotLabel", "one of them has it set");
            CollectionAssert.DoesNotContain(window.Columns, "gated");
            window.Every = true;
            CollectionAssert.Contains(window.Columns, "gated");
        }

        [Test]
        public void ASelectionOfSeveralTypesIsTakenApartByType()
        {
            var objects = new[] { Element<UnityQueue>("A").gameObject, Element<UnitySink>("S").gameObject, Element<UnityQueue>("B").gameObject, new GameObject("Wall") };
            made.Add(objects[3]);

            var groups = ElementTypes.Groups(objects);
            Assert.AreEqual(2, groups.Count);
            CollectionAssert.AreEqual(new[] { "A", "B" }, groups[0].Select(e => e.name));
            Assert.AreEqual("Queue", ElementTypes.NameOf(groups[0][0]));
        }
    }
}
