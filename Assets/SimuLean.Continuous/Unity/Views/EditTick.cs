using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// A steady tick for the flow views outside Play. An <c>[ExecuteAlways]</c> component's <c>LateUpdate</c> runs in the
    /// editor only when something repaints the scene, so a view left to it shows nothing new while the editor is not in front
    /// (an element placed or connected by a command, a capture): the pipes are not laid, the level not set. Outside Play the
    /// views registered here are stepped a few times a second from the editor's update instead; in Play and in a player it does
    /// nothing. Read-only, as the views it steps.
    /// </summary>
    public static class EditTick
    {
        private const double Period = 0.2;   // seconds between two steps of the views

        private static readonly Dictionary<MonoBehaviour, Action> views = new Dictionary<MonoBehaviour, Action>();
        private static double next;
#if UNITY_EDITOR
        private static bool hooked;
#endif

        /// <summary>Steps <paramref name="view"/> by <paramref name="step"/> outside Play until <see cref="Remove"/>.</summary>
        public static void Add(MonoBehaviour view, Action step)
        {
#if UNITY_EDITOR
            if (view == null || step == null || Application.isPlaying) return;
            views[view] = step;
            if (!hooked) { UnityEditor.EditorApplication.update += Tick; hooked = true; }
#endif
        }

        public static void Remove(MonoBehaviour view)
        {
#if UNITY_EDITOR
            if (view != null) views.Remove(view);
            if (views.Count == 0 && hooked) { UnityEditor.EditorApplication.update -= Tick; hooked = false; }
#endif
        }

#if UNITY_EDITOR
        private static void Tick()
        {
            if (Application.isPlaying) { views.Clear(); UnityEditor.EditorApplication.update -= Tick; hooked = false; return; }
            double now = UnityEditor.EditorApplication.timeSinceStartup;
            if (now < next) return;
            next = now + Period;
            StepAll();
        }

        /// <summary>Steps every view now, for whoever compares the scene as it stands: a level is a node's scale, saved with it.</summary>
        public static void StepAll()
        {
            foreach (var kv in new List<KeyValuePair<MonoBehaviour, Action>>(views))
            {
                if (kv.Key == null) { views.Remove(kv.Key); continue; }
                if (kv.Key.isActiveAndEnabled) kv.Value();
            }
        }
#endif
    }
}
