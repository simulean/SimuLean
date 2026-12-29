using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// What the cranes that turn a jib have in common (<see cref="LevelLuffingCraneView"/>): the
    /// jib, along local +X at rest, turned towards a point, and a hook block on falls that hang from the jib.
    /// </summary>
    internal static class JibCrane
    {
        /// <summary>The turn about the vertical that points local +X at (<paramref name="x"/>, <paramref name="z"/>).</summary>
        public static Quaternion Facing(float x, float z) => Quaternion.Euler(0f, Mathf.Atan2(-z, x) * Mathf.Rad2Deg, 0f);

        /// <summary>Hangs the hook block <paramref name="drop"/> m below <paramref name="top"/> (both in the frame of their
        /// parent), the falls, modelled <paramref name="modelled"/> m long, stretched down to it.</summary>
        public static void LowerHook(Transform ropes, Transform hookBlock, Vector3 top, float drop, float modelled = 1f)
        {
            ropes.localPosition = top;
            ropes.localScale = new Vector3(1f, drop / modelled, 1f);
            if (hookBlock != null) hookBlock.localPosition = top + Vector3.down * drop;
        }
    }
}
