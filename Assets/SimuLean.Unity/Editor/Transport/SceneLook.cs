using System;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// An answer an inspector shows that needs the whole scene read: asked again only when something in the scene changed since,
    /// not on every repaint, and never in Play mode, where the items and people of the run are on the floor too.
    /// </summary>
    [InitializeOnLoad]
    internal sealed class SceneLook
    {
        private static int version = 1;
        private readonly Func<bool> ask;
        private int seen;
        private bool answer;

        static SceneLook()
        {
            ObjectChangeEvents.changesPublished += (ref ObjectChangeEventStream stream) => version++;
            Undo.undoRedoPerformed += () => version++;
        }

        public SceneLook(Func<bool> ask) => this.ask = ask;

        public bool Answer
        {
            get
            {
                if (Application.isPlaying) return false;
                // the layout pass only: the repaint that follows must draw the same controls
                if (seen != version && (Event.current == null || Event.current.type == EventType.Layout)) { answer = ask(); seen = version; }
                return answer;
            }
        }

        /// <summary>The next look asks again (what it reads changed without an event of the scene).</summary>
        public void Again() => seen = 0;
    }
}
