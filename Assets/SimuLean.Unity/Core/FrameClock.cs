using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The frame time the clock's real-time loop reads: Unity's <c>Time.time</c>, <c>Time.deltaTime</c> and
    /// <c>Time.frameCount</c>, unless a test fixes a frame. The editor ticks no frames in Edit Mode while it is idle or in
    /// the background (a <c>deltaTime</c> and a frame count of 0), so a test of the loop's arithmetic sets its own frame
    /// instead of depending on the editor's.
    /// </summary>
    internal static class FrameClock
    {
        /// <summary>A fixed frame (time, deltaTime, frame number) a test sets and clears; null = Unity's own.</summary>
        internal static (float time, float delta, int frame)? Fixed;

        internal static float Now => Fixed?.time ?? Time.time;
        internal static float Delta => Fixed?.delta ?? Time.deltaTime;
        internal static int Frame => Fixed?.frame ?? Time.frameCount;
    }
}
