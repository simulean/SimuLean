using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// Draws the items on one part of a sorter (a lane of its ring or a chute) along that part's place in the drawn sorter. A
    /// view: it reads the lane, schedules nothing and moves no item of the model.
    /// </summary>
    internal sealed class SorterPartView : IVElement
    {
        /// <summary>The travel over which an item goes from where it was handed over to its place on the part (m).</summary>
        private const float SettleOver = 0.7f;
        /// <summary>An item further than this from the part's entry was not handed over there: it is drawn at the entry (m).</summary>
        private const float HandOverReach = 2.5f;

        /// <summary>An item this near the ring's centre line is on its carrier (m).</summary>
        private const float OnLine = 0.05f;

        private struct Drawn
        {
            public Vector3 Offset;
            public Quaternion Turn;
            public bool Settling;
            public double FromExit;
            public double Entered;   // when it came in
            public double Held;      // how long it has stood since, in stops that are over
        }

        private LengthLimitedQueue lane;
        private Func<float, (Vector3 position, Quaternion rotation)> pose;   // by the share of the part covered, in world space
        private bool ring;
        private readonly Dictionary<Item, Drawn> drawn = new Dictionary<Item, Drawn>();
        private double lastTime = double.NaN;

        /// <summary>The engine element it draws (null outside a run).</summary>
        public LengthLimitedQueue Lane => lane;

        /// <summary>Binds the part of the run and where it is drawn: <paramref name="poseAt"/> gives the pose at a share (0 its
        /// entry, 1 its exit) of it.</summary>
        public void Bind(LengthLimitedQueue built, bool onRing, Func<float, (Vector3, Quaternion)> poseAt)
        {
            Listen(false);
            lane = built;
            pausedAt = double.NaN;
            Listen(true);
            ring = onRing;
            pose = poseAt;
            drawn.Clear();
            lastTime = double.NaN;
        }

        private double pausedAt = double.NaN;   // since when its work is paused

        private void Listen(bool on)
        {
            if (lane == null) return;
            lane.Stopped -= OnStopped;
            lane.Resumed -= OnResumed;
            if (!on) return;
            lane.Stopped += OnStopped;
            lane.Resumed += OnResumed;
        }

        private void OnStopped(Element e, StopToken token)
        {
            if (lane.IsWorkPaused && double.IsNaN(pausedAt)) pausedAt = lane.GetSimClock().GetSimulationTime();
        }

        private void OnResumed(Element e, StopToken token)
        {
            if (lane.IsWorkPaused || double.IsNaN(pausedAt)) return;
            double stood = lane.GetSimClock().GetSimulationTime() - pausedAt;
            pausedAt = double.NaN;
            foreach (Item item in lane.Items)
                if (drawn.TryGetValue(item, out Drawn d)) { d.Held += stood; drawn[item] = d; }
        }

        void IVElement.ReportState(string msg) { }
        object IVElement.GenerateItem(int type) => null;
        void IVElement.UnloadItem(Item item) => drawn.Remove(item);

        // taken over where the element before it left it, and drawn there until the next frame
        void IVElement.LoadItem(Item item)
        {
            if (lane == null || pose == null) return;
            var d = new Drawn { Turn = Quaternion.identity, FromExit = lane.LaneLengths[0], Entered = lane.GetSimClock().GetSimulationTime() };
            if (item.vItem is GameObject go && go != null)
            {
                var (at, turned) = pose(0f);
                Vector3 offset = go.transform.position - at, aside = Vector3.ProjectOnPlane(offset, turned * Vector3.forward);
                // riding on from the ring's lane before: it is on its carrier already, only a frame behind
                if (ring && aside.magnitude <= OnLine) { }
                else if (offset.magnitude <= HandOverReach)
                {
                    d.Offset = offset;
                    d.Turn = Quaternion.Inverse(turned) * go.transform.rotation;
                    d.Settling = true;
                }
                else if (!VisualStage.Drives(item)) go.transform.SetPositionAndRotation(at, turned);
            }
            drawn[item] = d;
        }

        /// <summary>Places every item it holds for the clock's time.</summary>
        public void Place()
        {
            if (lane == null || pose == null) return;
            double now = lane.GetSimClock().GetSimulationTime();
            double step = now >= lastTime ? 2.0 * lane.Speed * (now - lastTime) : double.PositiveInfinity;
            lastTime = now;
            double length = Math.Max(1e-6, lane.LaneLengths[0]), ahead = 0, aheadLength = 0;
            bool first = true;
            foreach (Item item in lane.ItemsOnLane(0))
            {
                bool known = drawn.TryGetValue(item, out Drawn d);
                if (!known) d = new Drawn { Turn = Quaternion.identity, FromExit = length, Entered = now };
                double own = lane.LengthOf(item), left = lane.CentreTravelLeft(item);
                // the lane's own figure runs on through a stop: an item stands as long as the lane does
                double held = d.Held + (double.IsNaN(pausedAt) ? 0 : now - pausedAt);
                if (held > 0 && lane.InTransit(item)) left = Math.Max(left, Math.Min(length, length - (now - d.Entered - held) * lane.Speed));
                if (!ring)
                {
                    // on a chute they stand one behind another from its foot; one ahead gone, they roll up
                    double stands = first ? Math.Min(own / 2.0, length) : ahead + (aheadLength + own) / 2.0 + lane.Gap;
                    left = Math.Max(left, stands);
                    if (known) left = Math.Min(d.FromExit, Math.Max(left, d.FromExit - step));
                    ahead = left;
                    aheadLength = own;
                }
                first = false;
                d.FromExit = left;
                drawn[item] = d;
                if (!(item.vItem is GameObject go) || go == null || VisualStage.Drives(item)) continue;
                double travelled = length - left;
                var (at, turned) = pose(Mathf.Clamp01((float)(travelled / length)));
                if (d.Settling && travelled < SettleOver)
                {
                    float rest = 1f - (float)Math.Max(0, travelled) / SettleOver;
                    at += d.Offset * rest;
                    turned *= Quaternion.Slerp(Quaternion.identity, d.Turn, rest);
                }
                go.transform.SetPositionAndRotation(at, turned);
            }
        }

        /// <summary>Destroys the items it draws and lets the run go.</summary>
        public void Clear()
        {
            if (lane != null)
                foreach (Item item in lane.Items)
                    if (item.vItem is GameObject go && go != null) UnityCompat.DestroyObject(go);
            Listen(false);
            lane = null;
            pausedAt = double.NaN;
            drawn.Clear();
        }
    }
}
