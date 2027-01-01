using System.Collections.Generic;
using Unity.Hierarchy;
using Unity.Hierarchy.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity.Editor
{
    /// <summary>The frame of a tutorial round the row of an object in the Hierarchy: it is laid over the row, takes no click and goes with the mark.</summary>
    [InitializeOnLoad]
    internal static class TourRows
    {
        internal const string FrameName = "simulean-tour-frame";

        // each row that is bound now, with its object: the window uses a row again for another one
        private static readonly Dictionary<HierarchyViewItem, GameObject> rows = new Dictionary<HierarchyViewItem, GameObject>();

        static TourRows()
        {
            HierarchyWindow.BindViewItem += (window, view, item) =>
            {
                Clear(item);
                if (!(item.Handler is HierarchyGameObjectHandler handler) || !(handler.GetGameObject(in item.Node) is GameObject go) || go == null) return;
                rows[item] = go;
                Show(item, go);
            };
            HierarchyWindow.UnbindViewItem += (window, view, item) => Clear(item);
            GuidedTour.Marked += () => { foreach (var row in rows) Show(row.Key, row.Value); };
        }

        private static void Clear(HierarchyViewItem item)
        {
            rows.Remove(item);
            item.RowContainer?.Q(FrameName)?.RemoveFromHierarchy();
        }

        private static void Show(HierarchyViewItem item, GameObject go)
        {
            var row = item.RowContainer;
            if (row == null) return;
            var frame = row.Q(FrameName);
            bool on = go != null && GuidedTour.IsMarked(GuidedTour.RowOf(go));
            if (!on) { frame?.RemoveFromHierarchy(); return; }
            if (frame == null) row.Add(Frame());
        }

        internal static VisualElement Frame()
        {
            var frame = new VisualElement { name = FrameName, pickingMode = PickingMode.Ignore };
            var s = frame.style;
            s.position = Position.Absolute;
            s.left = s.right = s.top = s.bottom = 0;
            s.borderTopWidth = s.borderBottomWidth = s.borderLeftWidth = s.borderRightWidth = 2;
            s.borderTopColor = s.borderBottomColor = s.borderLeftColor = s.borderRightColor = TourCard.Frame;
            s.borderTopLeftRadius = s.borderTopRightRadius = s.borderBottomLeftRadius = s.borderBottomRightRadius = 4;
            return frame;
        }
    }
}
