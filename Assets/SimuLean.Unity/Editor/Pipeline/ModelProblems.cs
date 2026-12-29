using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor
{
    /// <summary>One thing wrong, or worth knowing, in the open model: what, in which object (null when none is named) and
    /// its fix, when there is one.</summary>
    internal sealed class ModelProblem
    {
        public MessageType Severity;
        public string Text;
        public GameObject Object;
        public string FixLabel;
        public Action Fix;
    }

    /// <summary>
    /// What is wrong in the open model, gathered from the places that already know it — nothing is judged here: the checks of
    /// each element's inspector (with their fixes), <c>simulean_validate</c> (the model extracted and built without running
    /// it) and the notes of the logic report. Read-only.
    /// </summary>
    internal static class ModelProblems
    {
        /// <summary><see cref="Collect"/> with a progress bar: a large plant takes some seconds.</summary>
        public static List<ModelProblem> CollectShown()
        {
            EditorUtility.DisplayProgressBar("Model Check", "Reading the model…", 0.4f);
            try { return Collect(); }
            finally { EditorUtility.ClearProgressBar(); }
        }

        /// <summary>What the inspectors' checks say of the elements of one object, now.</summary>
        public static List<ModelProblem> Of(GameObject go)
        {
            var found = new List<ModelProblem>();
            Elements(found, go);
            return found;
        }

        public static List<ModelProblem> Collect()
        {
            var found = new List<ModelProblem>();
            Elements(found);
            var names = Names();
            JObject answer = JObject.FromObject(SimuLeanCommands.Validate());
            void Add(MessageType severity, IEnumerable<string> texts)
            {
                foreach (string t in texts)
                    if (!found.Any(p => p.Text == t)) found.Add(new ModelProblem { Severity = severity, Text = t, Object = ObjectOf(t, names) });
            }
            IEnumerable<string> Texts(string key) => (answer[key] as JArray ?? new JArray()).Select(x => x.ToString());
            Add(MessageType.Error, Texts("errors"));
            Add(MessageType.Warning, Texts("warnings"));
            Add(MessageType.Warning, LogicNotes());
            Add(MessageType.Info, Texts("info"));
            return found.OrderBy(p => p.Severity == MessageType.Error ? 0 : p.Severity == MessageType.Warning ? 1 : 2).ToList();
        }

        // the inspectors' checks: one inspector per type answers for every element of it, as it does for a multi-selection
        private static void Elements(List<ModelProblem> found, GameObject only = null)
        {
            var fed = ElementChecks.FedElements();
            foreach (var ofType in (only != null ? only.GetComponents<SElement>() : UnityCompat.FindAllInHierarchyOrder<SElement>()).GroupBy(e => e.GetType()))
            {
                var editor = UnityEditor.Editor.CreateEditor(ofType.First());
                try
                {
                    foreach (var el in ofType)
                    {
                        var issues = new List<InspectorIssue>();
                        if (editor is SElementInspector inspector) inspector.AllIssues(el, fed, issues);
                        else ElementChecks.Collect(el, issues, fed);
                        foreach (var i in issues)
                            found.Add(new ModelProblem { Severity = i.Severity, Text = i.Text, Object = el.gameObject, FixLabel = i.Fix != null ? i.FixLabel ?? "Fix" : null, Fix = i.Fix });
                    }
                }
                finally { Object.DestroyImmediate(editor); }
            }
        }

        // a model that cannot be read has its reason among validate's errors already
        private static IEnumerable<string> LogicNotes()
        {
            try { return SimuLean.Logic.ModelLogic.Of(SceneStudy.ModelOf(null)).Notes; }
            catch (Exception) { return Enumerable.Empty<string>(); }
        }

        // the objects a text can name; a name that several share points at none of them
        private static Dictionary<string, GameObject> Names()
        {
            var names = new Dictionary<string, GameObject>(StringComparer.Ordinal);
            foreach (var c in UnityCompat.FindAllInHierarchyOrder<MonoBehaviour>())
            {
                if (!(c is SElement) && !c.GetType().IsDefined(typeof(SimuLeanToolAttribute), true)) continue;
                if (!names.TryGetValue(c.name, out var other)) names[c.name] = c.gameObject;
                else if (other != c.gameObject) names[c.name] = null;
            }
            return names;
        }

        /// <summary>The object <paramref name="text"/> speaks of: the first one it names between quotes, or before the colon it
        /// starts with; null when it names none.</summary>
        internal static GameObject ObjectOf(string text, IReadOnlyDictionary<string, GameObject> names)
        {
            GameObject best = null;
            int at = int.MaxValue;
            foreach (var kv in names)
            {
                if (kv.Value == null || kv.Key.Length == 0) continue;
                int i = text.StartsWith(kv.Key + ":", StringComparison.Ordinal) ? 0 : text.IndexOf("'" + kv.Key + "'", StringComparison.Ordinal);
                if (i >= 0 && i < at) { at = i; best = kv.Value; }
            }
            return best;
        }
    }
}
