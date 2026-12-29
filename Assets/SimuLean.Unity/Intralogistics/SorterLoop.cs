using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The centre line of a sorter's loop in its own frame: from the origin a straight along +X, a half-turn to the left, a
    /// straight back along −X and a half-turn to the left again. Its outside is on the right of the travel. Pure geometry.
    /// </summary>
    public readonly struct SorterLoop
    {
        public readonly float Straight, Radius;

        public SorterLoop(float straight, float radius)
        {
            Straight = Mathf.Max(0.01f, straight);
            Radius = Mathf.Max(0.01f, radius);
        }

        /// <summary>The length of a half-turn.</summary>
        public float HalfTurn => Mathf.PI * Radius;

        /// <summary>The length of the loop.</summary>
        public float Length => 2f * (Straight + HalfTurn);

        /// <summary>The point <paramref name="s"/> metres along the loop (any value: it goes round) at height 0, and the
        /// direction of travel there.</summary>
        public Vector3 At(float s, out Vector3 direction)
        {
            s = Mathf.Repeat(s, Length);
            if (s <= Straight) { direction = Vector3.right; return new Vector3(s, 0f, 0f); }
            s -= Straight;
            if (s <= HalfTurn) return Turn(new Vector3(Straight, 0f, Radius), s / Radius, out direction);
            s -= HalfTurn;
            if (s <= Straight) { direction = Vector3.left; return new Vector3(Straight - s, 0f, 2f * Radius); }
            return Turn(new Vector3(0f, 0f, Radius), Mathf.PI + (s - Straight) / Radius, out direction);
        }

        // on a half-turn about `centre`, turned by `angle` since the first straight
        private Vector3 Turn(Vector3 centre, float angle, out Vector3 direction)
        {
            float sin = Mathf.Sin(angle), cos = Mathf.Cos(angle);
            direction = new Vector3(cos, 0f, sin);
            return centre + new Vector3(sin, 0f, -cos) * Radius;
        }

        /// <summary>The unit vector to the right of <paramref name="direction"/> (out of the loop).</summary>
        public static Vector3 Outwards(Vector3 direction) => new Vector3(direction.z, 0f, -direction.x);
    }
}
