using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// "Connect in order": the selected SimuLean elements become a flow chain, ordered along the line's main axis (world X or Z, whichever
    /// the selection spreads over most; ties by the other) —
    /// each consecutive pair gets the flow connection <see cref="ConnectionModel.OptionsFor"/> offers, in one Undo
    /// group; a pair where no flow fits (a sink in the middle, an existing connection) is skipped and reported.
    /// </summary>
    public static class ConnectInOrder
    {
        private const string MenuPath = "Tools/SimuLean/Connect Selection in Order";

        /// <summary>What a chain did: the connections made and, per skipped pair, why.</summary>
        public sealed class Result
        {
            public int Connected;
            public readonly List<string> Skipped = new List<string>();

            public string Summary => Skipped.Count == 0
                ? $"Connected in order along the line's main axis: {Connected} connection(s)."
                : $"Connected in order along the line's main axis: {Connected} connection(s); skipped {Skipped.Count}: {string.Join("; ", Skipped)}";
        }

        /// <summary>The selected SimuLean elements (a selected child stands for its element), each once.</summary>
        public static List<SElement> SelectedElements()
        {
            var list = new List<SElement>();
            foreach (var go in Selection.gameObjects)
                if (go.scene.IsValid() && ConnectionModel.EndpointOf(go) is SElement e && !list.Contains(e)) list.Add(e);
            return list;
        }

        /// <summary>The order of the chain (<see cref="ConnectAiming.OrderAlongFlow{T}"/> on the elements' positions).</summary>
        public static List<SElement> Order(IList<SElement> elements)
            => ConnectAiming.OrderAlongFlow(elements, e => e.transform.position);

        /// <summary>Connects <paramref name="elements"/> as a chain in <see cref="Order"/>, one Undo group.</summary>
        public static Result Connect(IList<SElement> elements)
        {
            var result = new Result();
            if (elements == null || elements.Count < 2) return result;
            var chain = Order(elements);
            Undo.IncrementCurrentGroup();
            int group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName("Connect in Order");
            for (int i = 0; i + 1 < chain.Count; i++)
            {
                SElement a = chain[i], b = chain[i + 1];
                var options = ConnectionModel.OptionsFor(a, b, false, out string why);
                var flow = options.Find(o => o.Kind == ConnectionKind.Flow);
                if (flow == null)
                {
                    result.Skipped.Add($"'{a.name}' → '{b.name}' ({why ?? "no flow connection fits"})");
                    continue;
                }
                flow.Apply();
                result.Connected++;
            }
            Undo.CollapseUndoOperations(group);
            return result;
        }

        /// <summary>Connects the selection and says what happened (Scene view notification, the Connect overlay, and
        /// the console when pairs were skipped).</summary>
        public static Result ConnectSelection()
        {
            var result = Connect(SelectedElements());
            SimuLeanConnectTool.Status = result.Summary;
            SceneView.lastActiveSceneView?.ShowNotification(new GUIContent(
                result.Skipped.Count == 0 ? $"Connected {result.Connected} in order" : $"Connected {result.Connected}, skipped {result.Skipped.Count}"), 2.0);
            if (result.Skipped.Count > 0) Debug.LogWarning("[SimuLean] " + result.Summary);
            SceneView.RepaintAll();
            return result;
        }

        [MenuItem(MenuPath, priority = 106)]
        private static void ConnectSelectionMenu() => ConnectSelection();

        [MenuItem(MenuPath, true)]
        private static bool ConnectSelectionMenuValid() => SelectedElements().Count >= 2;
    }
}
