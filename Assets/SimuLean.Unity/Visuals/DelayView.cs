using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>How a Delay draws its items (a view setting of <see cref="UnityDelay"/>; never extracted, results unchanged).</summary>
    public enum DelayItemView
    {
        /// <summary>The Delay's own view: each item keeps a place of the queue's layouts (<see cref="ItemLayout"/>).</summary>
        Layout,
        /// <summary><see cref="ConveyorDelayView"/>: the items travel one behind the other along a path through the element's
        /// own model (its kit pieces' <c>Path_n</c> in piece order, then the waypoints), turning on its turntables.</summary>
        Conveyor,
    }

    /// <summary>The settings of a Delay's conveyor view (<see cref="DelayItemView.Conveyor"/>). View only: never extracted,
    /// no study factor.</summary>
    [Serializable]
    public sealed class ConveyorViewSettings
    {
        [Tooltip("Points the path passes, as local coordinates of the element like its children's (flow +X, front −Z; its scale " +
                 "applies): after the kit pieces' Path_n points, on to the exit. View only.")]
        public List<Vector3> waypoints = new List<Vector3>();

        [Tooltip("Radius of the rounded corners at plain waypoints (not at turntables), in metres. 0 = sharp corners — the items " +
                 "still turn gradually through them. View only.")]
        [Min(0f)] public float cornerRadius = 0f;

        [Tooltip("How long a turn on a turntable takes, as metres of travel along the stay (the table turning back empty takes " +
                 "as long; the next item waits off the table for it). 0 = the length of an item. View only.")]
        [Min(0f)] public float turnLength = 0f;

        [Tooltip("The name of the turning part of a turntable piece (a curing oven's Oven_Turn, a Skid Turntable): a piece of the " +
                 "path that has a part of this name turns its items on it. Empty = no turntables. View only.")]
        public string tablePart = "Table";

        [Tooltip("The items travel the path backwards, from its last point to its first, facing the way the path goes: seen " +
                 "backing in (a truck reversing into its lane along the path it drives out on). Off = from the first point to " +
                 "the last, facing the way they go. View only.")]
        public bool reverse = false;

        [Tooltip("The reversing point: the path point, counted in the order the items travel (0 = the entry; with only " +
                 "waypoints, waypoint n is point n + 1), where the items stop driving forward and back along the rest of the " +
                 "path, facing the way they came — a truck driving past its lane and backing in. Its corner is not rounded. " +
                 "0 = none: the whole path one way. View only.")]
        [Min(0)] public int backFrom = 0;
    }

    /// <summary>
    /// A view a Delay hands its item drawing to (<see cref="UnityDelay.itemView"/>): the derived views of the Delay's own
    /// layout. Drawing only — same engine element, handler, extractor, parameters and statistics; it reads the model (item
    /// progress, held items) and writes item and part poses. It yields every item the visual stage drives
    /// (<see cref="VisualStage.Drives(Item, SElement)"/>) and starts each item from the pose it was drawn in.
    /// </summary>
    public abstract class DelayView
    {
        protected readonly UnityDelay Owner;
        protected Delay Model { get; private set; }

        protected DelayView(UnityDelay owner) { Owner = owner; }

        /// <summary>Which setting of <see cref="UnityDelay.itemView"/> this view draws.</summary>
        public abstract DelayItemView Kind { get; }

        /// <summary>A run bound the element: the run's state is dropped (items, tables back at rest).</summary>
        public virtual void Bound(Delay model) => Model = model;

        /// <summary>An item came in at model time <paramref name="now"/> (its view's <c>LoadItem</c>).</summary>
        public abstract void Entered(Item item, double now);

        /// <summary>Draws the held items at model time <paramref name="now"/> (the view's step: each frame in Play).</summary>
        public abstract void Step(double now);

        /// <summary>A setting changed: what was worked out from the settings is built again at the next step.</summary>
        public abstract void Forget();

        /// <summary>Outside Play: anything generated from the settings brought up to date (the editor's refresh).</summary>
        public virtual void Refresh() { }

        /// <summary>What it draws, for the view checks.</summary>
        public abstract void Describe(ViewState view);

        /// <summary>The run's drawing is cleared (parts back at rest); generated objects stay.</summary>
        public abstract void ClearRun();

        /// <summary>The view is dropped (another one chosen, the element disabled): everything it made is removed.</summary>
        public virtual void Dispose() => ClearRun();

        /// <summary>The view drawing <paramref name="kind"/> for <paramref name="owner"/> (null for the Delay's own layout).</summary>
        public static DelayView Create(UnityDelay owner, DelayItemView kind)
        {
            switch (kind)
            {
                case DelayItemView.Conveyor: return new ConveyorDelayView(owner);
                default: return null;
            }
        }
    }
}
