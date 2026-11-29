using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>How a Resequencing Bank draws its items (<see cref="UnityResequencingBuffer.laneView"/>). View only: results
    /// unchanged.</summary>
    public enum ResequencingLaneDrawing
    {
        /// <summary>Each item at its lane position (its compartment in a store); a lane moving up jumps a pitch.</summary>
        Positions,
        /// <summary>The lanes are conveyors (<see cref="ResequencingLaneView"/>).</summary>
        Conveyor,
    }

    /// <summary>
    /// A Resequencing Bank whose lanes are conveyors (a colour bank before a paint booth): drawing only — the same element,
    /// parameters and statistics; nothing extracted.
    /// <list type="bullet">
    /// <item>On its lane an item moves towards its position (front first, a pitch apart) at the lane speed
    /// (<see cref="UnityResequencingBuffer.laneSpeed"/>), never closer than a pitch to the one ahead: a lane moving up rolls
    /// its items on, it does not jump them.</item>
    /// <item>An item coming in rides from where it is drawn (the element before it left it there) square to the lanes: along
    /// them to the transfer half a pitch behind the tail, across it to its lane (moved sideways, its heading kept along the
    /// lanes), then into the lane at its tail — no diagonal — and on along the lane. A transfer waits for the item before it
    /// on the same lane to have cleared the tail.</item>
    /// <item>Leaving is the receiver's to draw (from the lane's front; a ride-in square to the receiver's flow, Move Item
    /// with motion Square, keeps that orthogonal too). Until the receiver has moved it a pitch past the front (or off the
    /// lane), the body that left still stands there: the lane's next body stays a pitch behind it.</item>
    /// </list>
    /// An item the visual stage drives is not drawn here. A frame allocates nothing (lanes and items read by index).
    /// </summary>
    public sealed class ResequencingLaneView
    {
        private readonly UnityResequencingBuffer owner;
        private ResequencingBuffer bank;
        private double last = double.NaN;

        private sealed class Ride
        {
            public int Lane = -1;
            public bool OnLane;
            public float S;                                   // on its lane: the distance from the lane's front (m)
            public float Along, Length;                       // on its transfer: how far along its path, of how long
            public readonly List<Vector3> Path = new List<Vector3>(4);   // in the bank's local frame
            public readonly List<float> Cum = new List<float>(4);
            public bool Seen;
        }

        private readonly Dictionary<Item, Ride> rides = new Dictionary<Item, Ride>();
        private readonly List<Item> gone = new List<Item>();

        // items that left a lane, still drawn near its front by their receiver (a station that waits before it rides them in)
        private struct Departed { public Item Item; public int Lane; }
        private readonly List<Departed> departed = new List<Departed>();
        private float[] departedAhead = Array.Empty<float>();   // per lane: where the rearmost departed body stands (m from the front)
        private readonly Stack<Ride> spare = new Stack<Ride>();

        public ResequencingLaneView(UnityResequencingBuffer owner) { this.owner = owner; }

        /// <summary>Items drawn on a transfer into a lane now (not on their lane yet).</summary>
        public int Riding { get { int n = 0; foreach (var r in rides.Values) if (!r.OnLane) n++; return n; } }

        /// <summary>Where <paramref name="item"/> stands along its lane (m from the front), or NaN when it is not on its lane.</summary>
        public float DistanceFromFront(Item item) => item != null && rides.TryGetValue(item, out var r) && r.OnLane ? r.S : float.NaN;

        public void Bound(ResequencingBuffer model)
        {
            bank = model;
            Clear();
        }

        public void Clear()
        {
            foreach (var r in rides.Values) spare.Push(r);
            rides.Clear();
            departed.Clear();
            last = double.NaN;
        }

        private float Pitch => Mathf.Max(0.1f, owner.pitch);

        private Vector3 LaneLocal(int lane, float s) => new Vector3(-s, owner.itemHeight, -lane * owner.laneSpacing);

        /// <summary>Draws the items at model time <paramref name="now"/> (the frame's step: the clock's smooth time).</summary>
        public void Step(double now)
        {
            if (bank == null) return;
            float dt = double.IsNaN(last) ? 0f : (float)Math.Max(0.0, now - last);
            last = now;
            float move = Mathf.Max(0.01f, owner.laneSpeed) * dt;
            Transform t = owner.transform;
            Quaternion along = t.rotation * ItemVisuals.AlongFlow;
            float pitch = Pitch, tailS = (bank.LaneCapacity - 1) * pitch;

            foreach (var r in rides.Values) r.Seen = false;
            StandingAhead(t, pitch);
            for (int lane = 0; lane < bank.Lanes; lane++)
            {
                float aheadS = departedAhead[lane];         // the last on-lane item's place: the next stays a pitch behind
                float aheadAlong = float.PositiveInfinity;  // the transfer before this one into the same lane
                int n = bank.CountOnLane(lane);
                for (int k = 0; k < n; k++)
                {
                    Item item = bank.ItemOnLane(lane, k);
                    if (!(item?.vItem is GameObject go) || go == null) continue;
                    if (VisualStage.Drives(item, owner)) { Forget(item); continue; }   // a visual reaction draws it
                    if (!rides.TryGetValue(item, out var r)) r = Begin(item, go, lane, tailS, k * pitch);
                    r.Seen = true;
                    float target = k * pitch;
                    if (!r.OnLane)
                    {
                        // on its transfer: never onto the one before it (on its transfer, or on the lane near its tail), never
                        // into the lane before the tail is clear; never backwards
                        float cap = r.Length;
                        if (!float.IsNegativeInfinity(aheadS)) cap = Mathf.Min(cap, r.Length + (tailS - aheadS) - pitch);
                        if (!float.IsPositiveInfinity(aheadAlong)) cap = Mathf.Min(cap, aheadAlong - pitch);
                        r.Along = Mathf.Max(r.Along, Mathf.Min(r.Along + move, cap));
                        aheadAlong = r.Along;
                        if (r.Along >= r.Length - 1e-4f)
                        {
                            // at the tail: on its lane from the next frame (this frame's move is the transfer's)
                            r.OnLane = true;
                            r.S = tailS;
                            aheadS = r.S;
                            aheadAlong = float.PositiveInfinity;
                        }
                        go.transform.SetPositionAndRotation(t.TransformPoint(Sample(r, r.Along)), along);
                        continue;
                    }
                    r.S = Mathf.Max(target, r.S - move);
                    if (r.S < aheadS + pitch) r.S = aheadS + pitch;
                    aheadS = r.S;
                    go.transform.SetPositionAndRotation(t.TransformPoint(LaneLocal(lane, r.S)), along);
                }
            }
            // items that left (the receiver draws them now)
            gone.Clear();
            foreach (var kv in rides) if (!kv.Value.Seen) gone.Add(kv.Key);
            foreach (var it in gone)
            {
                if (rides.TryGetValue(it, out var r) && r.OnLane && departed.Count < 64)
                    departed.Add(new Departed { Item = it, Lane = r.Lane });
                Forget(it);
            }
        }

        // per lane, the place of the rearmost body that left it and still stands within a pitch of its front (−∞: none); a
        // body moved a pitch past the front, off its lane sideways, gone, or back in the bank is let go
        private void StandingAhead(Transform t, float pitch)
        {
            if (departedAhead.Length != bank.Lanes) departedAhead = new float[bank.Lanes];
            for (int i = 0; i < departedAhead.Length; i++) departedAhead[i] = float.NegativeInfinity;
            float half = Mathf.Max(0.1f, owner.laneSpacing) * 0.5f;
            for (int i = departed.Count - 1; i >= 0; i--)
            {
                var d = departed[i];
                bool keep = d.Lane < bank.Lanes && !rides.ContainsKey(d.Item) && d.Item.vItem is GameObject go && go != null
                            && go.activeInHierarchy;
                float s = 0f;
                if (keep)
                {
                    Vector3 p = t.InverseTransformPoint(((GameObject)d.Item.vItem).transform.position);
                    s = -p.x;
                    keep = s > -pitch + 1e-3f && s < pitch && Mathf.Abs(p.z + d.Lane * owner.laneSpacing) < half;
                }
                if (!keep) { departed.RemoveAt(i); continue; }
                if (s > departedAhead[d.Lane]) departedAhead[d.Lane] = s;
            }
        }

        private void Forget(Item item)
        {
            if (rides.TryGetValue(item, out var r)) { spare.Push(r); rides.Remove(item); }
        }

        // an item coming in: from where it is drawn, square to the lanes — back behind the tail if it is not, across to its
        // lane, into it at the tail
        private Ride Begin(Item item, GameObject go, int lane, float tailS, float target)
        {
            var r = spare.Count > 0 ? spare.Pop() : new Ride();
            r.Lane = lane;
            r.OnLane = false;
            r.Along = 0f;
            r.Path.Clear();
            r.Cum.Clear();
            Vector3 from = owner.transform.InverseTransformPoint(go.transform.position);
            Vector3 tail = LaneLocal(lane, tailS);
            // already on its lane (the view switched on in a run, a reaction letting it go there): on from where it is
            Vector3 place = LaneLocal(lane, target);
            if (Mathf.Abs(from.z - place.z) < Pitch * 0.25f && -from.x >= target - Pitch * 0.5f && -from.x <= tailS + Pitch * 0.5f)
            {
                r.OnLane = true;
                r.S = Mathf.Max(target, -from.x);
                rides[item] = r;
                return r;
            }
            float behind = -tailS - Pitch * 0.5f;          // the transfer runs across the lanes half a pitch behind the tail
            Add(r, from);
            Add(r, new Vector3(behind, tail.y, from.z));
            Add(r, new Vector3(behind, tail.y, tail.z));
            Add(r, tail);
            r.Length = r.Cum[r.Cum.Count - 1];
            rides[item] = r;
            return r;
        }

        private static void Add(Ride r, Vector3 p)
        {
            float d = r.Path.Count == 0 ? 0f : Vector3.Distance(r.Path[r.Path.Count - 1], p);
            r.Path.Add(p);
            r.Cum.Add(r.Cum.Count == 0 ? 0f : r.Cum[r.Cum.Count - 1] + d);
        }

        private static Vector3 Sample(Ride r, float s)
        {
            int n = r.Path.Count;
            if (s <= 0f) return r.Path[0];
            for (int i = 1; i < n; i++)
                if (r.Cum[i] >= s)
                {
                    float seg = r.Cum[i] - r.Cum[i - 1];
                    return Vector3.Lerp(r.Path[i - 1], r.Path[i], seg > 1e-6f ? (s - r.Cum[i - 1]) / seg : 1f);
                }
            return r.Path[n - 1];
        }

        /// <summary>Where it draws items besides the lane positions: the transfers under way (their paths, every half pitch).
        /// Read-only.</summary>
        public void Describe(ViewState view)
        {
            view.Set("laneView", ResequencingLaneDrawing.Conveyor.ToString());
            int riding = 0;
            float reach = Mathf.Max(Pitch * 0.5f, 1f);
            foreach (var r in rides.Values)
            {
                if (r.OnLane) continue;
                riding++;
                for (float s = 0f; s < r.Length + 1e-3f; s += reach)
                    view.Place(owner.transform.TransformPoint(Sample(r, s)), reach);
            }
            // an item that came in since the last frame rides from where it is drawn now: there too
            if (bank != null)
                for (int lane = 0; lane < bank.Lanes; lane++)
                    for (int k = 0; k < bank.CountOnLane(lane); k++)
                    {
                        Item item = bank.ItemOnLane(lane, k);
                        if (!rides.ContainsKey(item) && item?.vItem is GameObject go && go != null) { view.Place(go.transform.position, reach); riding++; }
                    }
            view.Set("riding", riding);
        }
    }
}
