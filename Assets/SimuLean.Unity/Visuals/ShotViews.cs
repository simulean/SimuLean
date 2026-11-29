using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>An optional view that is shown and hidden while it stays enabled (its own key, its legend): a Recorder shot
    /// switches it through <see cref="Visible"/> instead of enabling / disabling the component.</summary>
    public interface IShotSwitchableView
    {
        /// <summary>Whether it is shown now.</summary>
        bool Visible { get; set; }
    }

    /// <summary>
    /// The optional views a Recorder shot switches for its duration (<see cref="SimRecorder.Shot.views"/>): a list
    /// <c>'Congestion Heat Map;-Element Label'</c> — a view by its Library name (<see cref="SimuLeanToolAttribute.DisplayName"/>)
    /// or its component type, on; <c>-Name</c> or <c>Name=off</c> off. Every component of the scene so named is switched —
    /// shown / hidden through <see cref="IShotSwitchableView"/>, else enabled / disabled — and <see cref="Restore"/> puts back
    /// what each was before. Views only: nothing of the model changes.
    /// </summary>
    public static class ShotViews
    {
        /// <summary>One switch of a shot: the view's name and whether it is shown.</summary>
        public readonly struct Switch
        {
            public readonly string Name;
            public readonly bool On;
            public Switch(string name, bool on) { Name = name; On = on; }
            public override string ToString() => On ? Name : "-" + Name;
        }

        /// <summary>The switches of a shot's <c>views</c> text; throws on an empty name or a value that is not on / off.</summary>
        public static List<Switch> Parse(string views)
        {
            var list = new List<Switch>();
            foreach (string part in SimRecorder.Names(views))
            {
                string name = part;
                bool on = true;
                if (name.StartsWith("-", StringComparison.Ordinal)) { on = false; name = name.Substring(1).Trim(); }
                else if (name.StartsWith("+", StringComparison.Ordinal)) name = name.Substring(1).Trim();
                int eq = name.IndexOf('=');
                if (eq >= 0)
                {
                    string v = name.Substring(eq + 1).Trim();
                    name = name.Substring(0, eq).Trim();
                    if (v.Equals("on", StringComparison.OrdinalIgnoreCase) || v.Equals("true", StringComparison.OrdinalIgnoreCase)) on = true;
                    else if (v.Equals("off", StringComparison.OrdinalIgnoreCase) || v.Equals("false", StringComparison.OrdinalIgnoreCase)) on = false;
                    else throw new ArgumentException($"views: '{part}' — a view is on or off, not '{v}'.");
                }
                if (name.Length == 0) throw new ArgumentException($"views: '{part}' names no view.");
                list.Add(new Switch(name, on));
            }
            return list;
        }

        /// <summary>The name a view answers to: its Library name, else its type's.</summary>
        public static string NameOf(Behaviour view)
        {
            if (view == null) return "";
            var tool = view.GetType().GetCustomAttribute<SimuLeanToolAttribute>();
            return tool != null ? tool.DisplayName : view.GetType().Name;
        }

        /// <summary>The scene's components named <paramref name="name"/> (Library name or type name, any case).</summary>
        public static List<Behaviour> Find(string name)
        {
            var found = new List<Behaviour>();
            foreach (var b in UnityCompat.FindAll<Behaviour>(true))
            {
                if (b == null) continue;
                if (string.Equals(NameOf(b), name, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(b.GetType().Name, name, StringComparison.OrdinalIgnoreCase)) found.Add(b);
            }
            return found;
        }

        /// <summary>Whether a view is shown now (switchable: <see cref="IShotSwitchableView.Visible"/>, else enabled).</summary>
        public static bool IsOn(Behaviour view) => view is IShotSwitchableView s ? s.Visible : view.enabled;

        private static void Set(Behaviour view, bool on)
        {
            if (view is IShotSwitchableView s) s.Visible = on;
            else view.enabled = on;
        }

        /// <summary>What a shot switched: each view and how it was before.</summary>
        public sealed class Applied
        {
            internal readonly List<(Behaviour view, bool was)> Before = new List<(Behaviour, bool)>();
            /// <summary>The views switched.</summary>
            public int Count => Before.Count;
        }

        /// <summary>Switches the views of <paramref name="switches"/>; the answer restores them. Names that match nothing
        /// are skipped here (the shot check reports them).</summary>
        public static Applied Apply(IEnumerable<Switch> switches)
        {
            var applied = new Applied();
            if (switches == null) return applied;
            foreach (var sw in switches)
                foreach (var view in Find(sw.Name))
                {
                    if (!applied.Before.Exists(b => b.view == view)) applied.Before.Add((view, IsOn(view)));
                    Set(view, sw.On);
                }
            return applied;
        }

        /// <summary>Puts every view <paramref name="applied"/> switched back as it was (latest first).</summary>
        public static void Restore(Applied applied)
        {
            if (applied == null) return;
            for (int i = applied.Before.Count - 1; i >= 0; i--)
            {
                var (view, was) = applied.Before[i];
                if (view != null) Set(view, was);
            }
            applied.Before.Clear();
        }
    }
}
