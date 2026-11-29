using System.Collections.Generic;
using SimuLean.Resources;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// A view that can say what it shows now as plain data — the layout it draws its items in, the places it means them
    /// to stand at, its moving parts (a member, a carriage) and what rides on them — so the editor's checks of the views
    /// (<c>simulean_model section=view</c>, <c>simulean_capture at=</c>) need no picture and never read a view's private
    /// fields. Read-only: describing moves nothing and schedules nothing.
    /// </summary>
    public interface IViewState
    {
        /// <summary>Adds what the view shows now to <paramref name="view"/>.</summary>
        void DescribeView(ViewState view);
    }

    /// <summary>What a view shows now (<see cref="IViewState"/>): plain values by name, the places where it draws items and
    /// its moving parts.</summary>
    public sealed class ViewState
    {
        /// <summary>Named values in the order given: texts, numbers, booleans, lists of them, positions (Vector3).</summary>
        public readonly List<KeyValuePair<string, object>> Values = new List<KeyValuePair<string, object>>();

        /// <summary>Points where the view draws its items besides its own footprint (an input or output point, a parts
        /// shelf, the head of a line), with a radius: an item standing there is not "outside" the element.</summary>
        public readonly List<(Vector3 at, float radius)> Places = new List<(Vector3, float)>();

        /// <summary>The moving parts it draws: a team's members, a crane's carriage.</summary>
        public readonly List<ViewPart> Parts = new List<ViewPart>();

        /// <summary>The containers it presents to an operator (a goods-to-person station's source containers): which face
        /// each shows and which the model asks.</summary>
        public readonly List<FacePresentation> Presented = new List<FacePresentation>();

        /// <summary>The directions its operators stand in (degrees, a station's presentation direction) and the faces of its
        /// containers: the headings a container stands square to.</summary>
        public readonly List<(float yaw, int faces)> Squares = new List<(float, int)>();

        /// <summary>The order its items leave in, as its view draws them: a <see cref="ItemOrder.Sequence"/> (a line: the
        /// first in leaves first, so one leaving before an earlier one jumps the line) or slots side by side
        /// (<see cref="ItemOrder.Parallel"/>: a quicker item overtakes). <see cref="ItemOrder.Unknown"/> = not said.</summary>
        public ItemOrder Order;

        /// <summary>Loads it draws coupled behind a carrier (a tugger train's trailers), in train order.</summary>
        public readonly List<CoupledLoads> Coupled = new List<CoupledLoads>();

        /// <summary>Sets (or replaces) a value.</summary>
        public ViewState Set(string name, object value)
        {
            int i = Values.FindIndex(kv => kv.Key == name);
            if (i >= 0) Values[i] = new KeyValuePair<string, object>(name, value);
            else Values.Add(new KeyValuePair<string, object>(name, value));
            return this;
        }

        /// <summary>The value named <paramref name="name"/>, or null.</summary>
        public object Get(string name)
        {
            foreach (var kv in Values) if (kv.Key == name) return kv.Value;
            return null;
        }

        /// <summary>Adds an area where items are drawn: a centre and a radius (a grid's half diagonal, a line's length).</summary>
        public ViewState Place(Vector3 at, float radius)
        {
            Places.Add((at, radius));
            return this;
        }

        /// <summary>Adds a place where items are drawn (null transforms are skipped).</summary>
        public ViewState Place(Transform at, float radius = 0.5f)
        {
            if (at != null) Places.Add((at.position, radius));
            return this;
        }
    }

    /// <summary>The order a view's items leave in (<see cref="ViewState.Order"/>).</summary>
    public enum ItemOrder { Unknown, Sequence, Parallel }

    /// <summary>Loads coupled behind a carrier (<see cref="ViewState.Coupled"/>): the carrier's view, the loads' views in
    /// train order (the first coupled to the carrier, each next one to the one before) and the clear gap (m) the view leaves
    /// between two coupled units.</summary>
    public sealed class CoupledLoads
    {
        public GameObject Carrier;
        public readonly List<GameObject> Loads = new List<GameObject>();
        public float Gap;
    }

    /// <summary>A container presented to an operator: the face its drawn heading shows towards the operator, the face the
    /// model says it presents (the station's face label, set when the line's turn starts), the faces it has and whether it
    /// is turning now.</summary>
    public sealed class FacePresentation
    {
        public string Item;
        public GameObject View;
        public int Faces, Towards;
        /// <summary>The model's face, as labelled; null when it has none.</summary>
        public string Asked;
        /// <summary>That face as a number (0: none, or not a number).</summary>
        public int AskedNumber;
        public bool Turning;
        /// <summary>How far (degrees) the drawn heading is from showing <see cref="Towards"/> squarely.</summary>
        public float OffSquare;
        public float Heading, OperatorYaw;
    }

    /// <summary>A moving part a view draws: its name, its GameObject, where it stands, the engine member it shows (if
    /// any) and the items it carries.</summary>
    public sealed class ViewPart
    {
        public string Name;
        /// <summary>member (a team's), carriage, hook…</summary>
        public string Role;
        public GameObject View;
        public Vector3 At;
        /// <summary>The engine resource it shows (a team member), or null.</summary>
        public TaskExecutor Executor;
        /// <summary>Values of this part (its lift, its forks' reach…).</summary>
        public readonly List<KeyValuePair<string, object>> Values = new List<KeyValuePair<string, object>>();
    }
}
