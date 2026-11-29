using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Where the run-time interface covers the screen, so the camera ignores the mouse over it: the runtime HUD's
    /// UI Toolkit panel registers a picker (<see cref="AddPicker"/>), the IMGUI panels still drawn (element inspector,
    /// dashboard) register their rects each frame (<see cref="RegisterScreenRect"/>).
    /// </summary>
    public static class HudScreen
    {
        private static readonly List<Rect> rects = new List<Rect>();
        private static int rectsFrame = -1;
        private static readonly List<Func<Vector2, bool>> pickers = new List<Func<Vector2, bool>>();

        /// <summary>
        /// The scale of the IMGUI run-time panels: laid out on a 1600 × 900 reference screen and scaled to fit the Game view,
        /// so their arrangement is the same at every size.
        /// </summary>
        public static float ReferenceScale => Mathf.Max(0.05f, Mathf.Min(Screen.width / 1600f, Screen.height / 900f));

        /// <summary>Registers a GUI rect (top-left origin, screen pixels) an IMGUI panel draws this frame. Call during Layout.</summary>
        public static void RegisterScreenRect(Rect r)
        {
            if (Event.current == null || Event.current.type != EventType.Layout) return;
            if (rectsFrame != Time.frameCount) { rects.Clear(); rectsFrame = Time.frameCount; }
            rects.Add(r);
        }

        /// <summary>True while a menu or the help of the HUD is open: Esc closes it first (the inspector and the clock leave
        /// that Esc alone).</summary>
        public static bool PopoverOpen { get; set; }

        /// <summary>True while the interface has a text field in focus: keys are text then, not camera or run shortcuts.</summary>
        public static bool IsTyping { get; set; }

        /// <summary>Adds a test "is this screen point (bottom-left origin) over the interface?".</summary>
        public static void AddPicker(Func<Vector2, bool> picker) { if (picker != null && !pickers.Contains(picker)) pickers.Add(picker); }

        public static void RemovePicker(Func<Vector2, bool> picker) => pickers.Remove(picker);

        /// <summary>True when the screen point (SimInput.MousePosition, bottom-left origin) is over a panel of the interface.</summary>
        public static bool IsPointerOverHud(Vector3 mousePos)
        {
            var p = new Vector2(mousePos.x, mousePos.y);
            foreach (var pick in pickers) if (pick(p)) return true;
            if (rects.Count == 0 || Time.frameCount - rectsFrame > 2) return false;
            var gui = new Vector2(mousePos.x, Screen.height - mousePos.y);
            foreach (var r in rects) if (r.Contains(gui)) return true;
            return false;
        }
    }
}
