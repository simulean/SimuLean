using System;
using System.Collections.Generic;
using System.Reflection;
using SimuLean.Results.Charts;
using Unity.Hierarchy;
using Unity.Hierarchy.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The Hierarchy shows what each SimuLean object is: its library name in grey at the right of its row
    /// (e.g. <i>Multi-Server</i> for a "CNC" GameObject) and, in Play, a mark with the element's state, in the colour and
    /// symbol every other view gives it (<see cref="ChartPalette"/>), refreshed twice a second. Read-only
    /// (nothing is changed); <i>SimuLean ▸ Hierarchy Badges</i> (per user, on) hides them.
    /// </summary>
    /// <remarks>
    /// The Hierarchy window is UI Toolkit: a row is a <see cref="HierarchyViewItem"/> the window binds to a node and
    /// reuses for another one as the list scrolls, so the badge is an element added to the row's right container when
    /// it is bound and taken away when it is unbound. (The IMGUI row callback of <see cref="EditorApplication"/> is not
    /// called by this window.)
    /// </remarks>
    [InitializeOnLoad]
    public static class HierarchyBadges
    {
        private const string PrefKey = "SimuLean.HierarchyBadges";
        private const string MenuPath = SimuLeanMenu.Root + "Hierarchy Badges";
        internal const string BadgeName = "simulean-badge";
        private static readonly Color Grey = new Color(0.55f, 0.55f, 0.55f);

        public static bool Enabled
        {
            get => EditorPrefs.GetBool(PrefKey, true);
            set
            {
                EditorPrefs.SetBool(PrefKey, value);
                Menu.SetChecked(MenuPath, value);
                foreach (Badge badge in bound.Values) badge.Root.style.display = value ? DisplayStyle.Flex : DisplayStyle.None;
                RefreshStates();
            }
        }

        // The badge of each row that shows a SimuLean object now.
        private sealed class Badge
        {
            public VisualElement Root;
            public Label Dot;
            public Label Type;
            public EventCallback<GeometryChangedEvent> Resized;
            public SElement Element;
        }

        private static readonly Dictionary<HierarchyViewItem, Badge> bound = new Dictionary<HierarchyViewItem, Badge>();
        private static readonly Dictionary<Type, string> names = new Dictionary<Type, string>();
        private static double nextRefresh;

        static HierarchyBadges()
        {
            HierarchyWindow.BindViewItem += OnBind;
            HierarchyWindow.UnbindViewItem += OnUnbind;
            EditorApplication.update += RefreshInPlay;
            EditorApplication.playModeStateChanged += _ => RefreshStates();
            EditorApplication.delayCall += () => Menu.SetChecked(MenuPath, Enabled);
        }

        [MenuItem(MenuPath, priority = SimuLeanMenu.Views)]
        private static void Toggle() => Enabled = !Enabled;

        private static void OnBind(HierarchyWindow window, HierarchyView view, HierarchyViewItem item)
        {
            Remove(item);
            if (!(item.Handler is HierarchyGameObjectHandler handler)) return;
            GameObject go = handler.GetGameObject(in item.Node);
            Badge badge = go != null ? BadgeFor(go) : null;
            if (badge == null) return;
            badge.Root.style.display = Enabled ? DisplayStyle.Flex : DisplayStyle.None;
            item.RightCustomContainer.Add(badge.Root);
            bound[item] = badge;
            badge.Resized = _ => Fit(item, badge);
            item.RowContainer.RegisterCallback(badge.Resized);
            badge.Root.RegisterCallback(badge.Resized);   // its first layout, and the state's mark shown or hidden
            Refresh(badge);
        }

        // In a narrow window the row's own name comes first: the library name shows only when both fit, never one over the other.
        private static void Fit(HierarchyViewItem item, Badge badge)
        {
            VisualElement cell = item.Name;
            TextElement name = cell as TextElement ?? cell?.Q<TextElement>();
            if (name == null || float.IsNaN(badge.Root.worldBound.width)) return;
            float end = name.worldBound.xMin + WidthOf(name);
            float mark = badge.Dot.style.display == DisplayStyle.None ? 0f : badge.Dot.worldBound.width + 4f;
            bool fits = badge.Root.worldBound.xMax - mark - WidthOf(badge.Type) >= end + 6f;
            badge.Type.style.visibility = fits ? Visibility.Visible : Visibility.Hidden;
        }

        private static float WidthOf(TextElement e)
            => e.MeasureTextSize(e.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;

        private static void OnUnbind(HierarchyWindow window, HierarchyView view, HierarchyViewItem item) => Remove(item);

        private static void Remove(HierarchyViewItem item)
        {
            if (!bound.TryGetValue(item, out Badge badge)) return;
            item.RowContainer.UnregisterCallback(badge.Resized);
            badge.Root.RemoveFromHierarchy();
            bound.Remove(item);
        }

        // The badge of a GameObject's row — its first SimuLean component's library name and a state dot, hidden until
        // the element runs —, or null for an object that is not SimuLean's.
        private static Badge BadgeFor(GameObject go)
        {
            string label = LibraryNameOf(go, out SElement element);
            if (label == null) return null;

            var root = new VisualElement { name = BadgeName, pickingMode = PickingMode.Ignore };
            root.style.flexDirection = FlexDirection.Row;
            root.style.alignItems = Align.Center;
            root.style.flexShrink = 1f;   // a narrow window: the name first
            root.style.overflow = Overflow.Hidden;
            root.style.marginRight = 4f;

            var text = new Label(label) { pickingMode = PickingMode.Ignore };
            text.style.color = Grey;
            text.style.fontSize = 10f;
            text.style.unityTextAlign = TextAnchor.MiddleRight;
            root.Add(text);

            var dot = new Label { pickingMode = PickingMode.Ignore };
            dot.style.width = 13f;
            dot.style.height = 13f;
            dot.style.paddingLeft = dot.style.paddingRight = dot.style.paddingTop = dot.style.paddingBottom = 0f;
            dot.style.fontSize = 9f;
            dot.style.unityTextAlign = TextAnchor.MiddleCenter;
            dot.style.marginLeft = 4f;
            dot.style.flexShrink = 0f;
            dot.style.display = DisplayStyle.None;
            root.Add(dot);

            return new Badge { Root = root, Dot = dot, Type = text, Element = element };
        }

        /// <summary>
        /// The library name shown on a GameObject's Hierarchy row: that of its first SimuLean component (element or
        /// tool), or null. <paramref name="element"/> is that component when it is a model element.
        /// </summary>
        internal static string LibraryNameOf(GameObject go, out SElement element)
        {
            element = null;
            foreach (MonoBehaviour c in go.GetComponents<MonoBehaviour>())
            {
                if (c == null) continue;
                string label = LibraryName(c.GetType());
                if (label == null) continue;
                element = c as SElement;
                return label;
            }
            return null;
        }

        private static void RefreshInPlay()
        {
            if (!EditorApplication.isPlaying || !Enabled || EditorApplication.timeSinceStartup < nextRefresh) return;
            nextRefresh = EditorApplication.timeSinceStartup + 0.5;
            RefreshStates();
        }

        private static void RefreshStates()
        {
            foreach (Badge badge in bound.Values) Refresh(badge);
        }

        // The dot follows the element's state while a run has built it; out of Play there is none.
        private static void Refresh(Badge badge)
        {
            Element running = EditorApplication.isPlaying && badge.Element != null ? badge.Element.GetElement() : null;
            if (running == null) { badge.Dot.style.display = DisplayStyle.None; return; }
            string state = running.CurrentState.Name;
            Color color = InspectorPalette.StateColor(state);
            badge.Dot.style.backgroundColor = color;
            badge.Dot.style.color = InspectorPalette.TextOn(color);
            badge.Dot.text = ChartPalette.StateSymbol(state);
            badge.Dot.style.display = DisplayStyle.Flex;
        }

        // The library name of a SimuLean component type (element or tool), or null.
        private static string LibraryName(Type type)
        {
            if (names.TryGetValue(type, out string cached)) return cached;
            string name = type.GetCustomAttribute<SimuLeanElementAttribute>()?.DisplayName
                       ?? type.GetCustomAttribute<SimuLeanToolAttribute>()?.DisplayName;
            names[type] = name;
            return name;
        }
    }
}
