using System;
using System.Collections.Generic;
using System.Reflection;
using Unity.Hierarchy;
using Unity.Hierarchy.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The Hierarchy shows what each SimuLean object is: its library name in grey at the right of its row
    /// (e.g. <i>Multi-Server</i> for a "CNC" GameObject) and, in Play, a dot with the element's state — green working,
    /// red blocked, orange stopped / down, blue waiting for a resource, grey idle — refreshed twice a second. Read-only
    /// (nothing is changed); <i>Tools ▸ SimuLean ▸ Hierarchy Badges</i> (per user, on) hides them.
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
        private const string MenuPath = "Tools/SimuLean/Hierarchy Badges";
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
            public VisualElement Dot;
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

        [MenuItem(MenuPath, priority = 111)]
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
            Refresh(badge);
        }

        private static void OnUnbind(HierarchyWindow window, HierarchyView view, HierarchyViewItem item) => Remove(item);

        private static void Remove(HierarchyViewItem item)
        {
            if (!bound.TryGetValue(item, out Badge badge)) return;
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

            var dot = new VisualElement { pickingMode = PickingMode.Ignore };
            dot.style.width = 8f;
            dot.style.height = 8f;
            dot.style.marginLeft = 4f;
            dot.style.flexShrink = 0f;
            dot.style.display = DisplayStyle.None;
            root.Add(dot);

            return new Badge { Root = root, Dot = dot, Element = element };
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
            badge.Dot.style.backgroundColor = StateColor(running.CurrentState.Name);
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

        internal static Color StateColor(string state)
        {
            switch (state)
            {
                case "PROCESSING": case "RECEIVING": case "SETUP": case "TRAVELING": return new Color(0.30f, 0.80f, 0.35f);
                case "BLOCKED": return new Color(0.90f, 0.25f, 0.20f);
                case "STOPPED": case "BREAKDOWN": case "WAITING_FOR_REPAIR": case "SCHEDULED_DOWN": case "OFF_SHIFT": return new Color(1.00f, 0.60f, 0.10f);
                case "WAITING_FOR_RESOURCE": case "STARVED": return new Color(0.30f, 0.55f, 0.95f);
                default: return Grey;
            }
        }
    }
}
