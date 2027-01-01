using System.Collections.Generic;
using UnityEditor;
using UnityEditor.EditorTools;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The checks every element gets: shown with their fix in the element's inspector header and counted in
    /// the SimuLean window's Model tab. Element-specific checks live in each inspector (<c>CollectIssues</c>).
    /// </summary>
    public static class ElementChecks
    {
        public static void Collect(SElement el, List<InspectorIssue> issues, bool checkFed = true)
            => Collect(el, issues, checkFed, null);

        /// <summary>The checks with the "fed" check answered from <paramref name="fed"/> (from <see cref="FedElements"/>),
        /// so several elements checked together scan the scene's connections once.</summary>
        public static void Collect(SElement el, List<InspectorIssue> issues, ISet<SElement> fed)
            => Collect(el, issues, fed != null, fed);

        private static void Collect(SElement el, List<InspectorIssue> issues, bool checkFed, ISet<SElement> fed)
        {
            System.Action connect = () => SimuLeanConnectTool.Activate();
            if (el.HasOutput && el.sendTo == SElement.SendMode.Elements && !HasAny(el.nextElements))
                issues.Add(new InspectorIssue(MessageType.Warning, "It sends its items nowhere: connect a next element.", "Connect…", connect));
            if (el.sendTo == SElement.SendMode.List && el.pushToList == null)
                issues.Add(new InspectorIssue(MessageType.Error, "Send To is a list, but no list is chosen (Flow)."));
            if (el.receiveFrom == SElement.ReceiveMode.List && el.pullFromList == null)
                issues.Add(new InspectorIssue(MessageType.Error, "Receive From is a list, but no list is chosen (Flow)."));
            if (checkFed && el.HasInput && el.receiveFrom == SElement.ReceiveMode.Connections && !(fed != null ? fed.Contains(el) : Fed(el)))
                issues.Add(new InspectorIssue(MessageType.Info, "Nothing sends items to it yet.", "Connect…", connect));
            // (a milk run names its own places: the depot and the stops)
            if (el.transportBy != null && el.transportBy.IsUsed && el.location == null && !(el is UnityMilkRun))
                issues.Add(new InspectorIssue(MessageType.Error, "Its items are carried by a team, so it needs a Location node (Resources)."));
            if (el is UnityMilkRun { WasOnDemand: true } train)
                issues.Add(new InspectorIssue(MessageType.Error, UnityMilkRun.WasOnDemandText(new[] { el.name }), "Use fixed tours",
                    () => { UnityEditor.Undo.RecordObject(el, "Use fixed tours"); train.UseFixedTours(); EditorUtility.SetDirty(el); }));
            // Reroute only for a Multi-Server's process; Before The Part only on the Multi-Server (the build refuses them elsewhere):
            // flagged with a fix rather than hidden, so a value set through the MCP is seen
            bool multiServer = el is UnityMultiServer;
            if (el is IProcessResourceUser && el.processBy != null && el.processBy.IsUsed)
            {
                var use = el.processBy;
                if (!multiServer && use.onTimeout == SimuLean.TimeoutAction.Reroute)
                    issues.Add(new InspectorIssue(MessageType.Error, "On Timeout = Reroute is for a Multi-Server's process only.", "Give Up",
                        () => { UnityEditor.Undo.RecordObject(el, "On Timeout"); use.onTimeout = SimuLean.TimeoutAction.GiveUp; EditorUtility.SetDirty(el); }));
                if (!multiServer && use.acquireBeforeEntry)
                    issues.Add(new InspectorIssue(MessageType.Error, "Before The Part is for the Multi-Server only.", "Switch off",
                        () => { UnityEditor.Undo.RecordObject(el, "Before The Part"); use.acquireBeforeEntry = false; EditorUtility.SetDirty(el); }));
            }
            if (el is ISetupUser su && su.Setup?.setupBy != null && su.Setup.setupBy.onTimeout == SimuLean.TimeoutAction.Reroute)
                issues.Add(new InspectorIssue(MessageType.Error, "A setup crew's On Timeout cannot be Reroute (Keep Waiting or Give Up).", "Give Up",
                    () => { UnityEditor.Undo.RecordObject(el, "On Timeout"); su.Setup.setupBy.onTimeout = SimuLean.TimeoutAction.GiveUp; EditorUtility.SetDirty(el); }));
        }

        /// <summary>The distributions with parameters that cannot be (a minimum above the maximum). Reads every setting: for the inspector
        /// and the Model Check window, not for a list drawn often.</summary>
        internal static void Distributions(SElement el, List<InspectorIssue> issues)
        {
            using var so = new SerializedObject(el);
            var p = so.GetIterator();
            for (bool enter = true; p.NextVisible(enter);)
            {
                enter = p.propertyType == SerializedPropertyType.Generic && p.type != nameof(RandomProcessConfig);
                if (p.type != nameof(RandomProcessConfig)) continue;
                var type = (RandomProcessType)p.FindPropertyRelative("strategyType").enumValueIndex;
                if (DistributionCurve.Problem(p, type) is string problem)
                    issues.Add(new InspectorIssue(MessageType.Error, $"{p.displayName}: {type}, {problem}."));
            }
        }

        /// <summary>The number of warnings and errors of an element (infos not counted).</summary>
        public static int ProblemCount(SElement el)
        {
            var list = new List<InspectorIssue>();
            Collect(el, list, checkFed: false);   // the fed check only yields an Info
            int n = 0;
            foreach (var i in list) if (i.Severity != MessageType.Info) n++;
            return n;
        }

        private static bool HasAny(List<SElement> list)
        {
            if (list == null) return false;
            foreach (var x in list) if (x != null) return true;
            return false;
        }

        private static bool Fed(SElement el)
        {
            foreach (var c in SceneConnections.All())
                if (c.To == el && Feeds(c)) return true;
            return false;
        }

        /// <summary>Every element something sends items to, from one scan of the scene's connections.</summary>
        public static HashSet<SElement> FedElements()
        {
            var fed = new HashSet<SElement>();
            foreach (var c in SceneConnections.All())
                if (c.To is SElement to && Feeds(c)) fed.Add(to);
            return fed;
        }

        private static bool Feeds(Connection c) =>
            c.Kind == ConnectionKind.Flow || c.Kind == ConnectionKind.PullList || c.Kind == ConnectionKind.CombinerListInput
            || c.Kind == ConnectionKind.Timeout;
    }
}
