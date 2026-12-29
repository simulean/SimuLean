using System;
using System.Collections.Generic;
using SimuLean.Expressions;
using SimuLean.Storage;

// The root namespace: a lane score joins the expressions and the storage, and neither of those namespaces may depend on
// the other this way (the storage reads it through ILaneScore).
namespace SimuLean
{
    /// <summary>
    /// A lane score written as an expression (<see cref="ExpressionContext.StorageScore"/>): the highest score wins, ties go
    /// to the first lane in declaration order (a retrieval's: the stock's order), a missing value scores 0. It reads the load
    /// (<c>item.x</c>, bare names: its labels and built-ins), the storage (<c>element.x</c>), the lane scored
    /// (<c>lane.x</c>, <see cref="LaneScope"/>) and the load at its face (<c>top.x</c>; missing for an empty lane), plus the
    /// model functions and data tables. No random functions: a score compares the lanes.
    /// <para>An ABC slotting is a score: <c>item.class == 'A' ? -lane.distance : lane.distance</c> puts the A loads nearest
    /// the arrival point and the others furthest; <c>-abs(lane.distance - item.velocity * 3)</c> places by a turnover band.</para>
    /// </summary>
    public sealed class LaneScore : ILaneScore
    {
        private readonly Expression expression;
        private readonly LaneScope scope = new LaneScope();

        /// <summary>A score written in <paramref name="owner"/>'s field <paramref name="field"/> (checked when the model is built).</summary>
        public LaneScore(string text, string owner = null, string field = null)
        {
            expression = Expression.Parse(text, ExpressionContext.StorageScore, owner, field);
        }

        /// <summary>The score's text.</summary>
        public string Text => expression.Text;

        /// <summary>The score of <paramref name="lane"/> for <paramref name="item"/>, distances measured from
        /// <paramref name="point"/> (a node; null = the storage's reference point).</summary>
        public double Score(StorageSystem storage, StorageLane lane, Item item, string point)
        {
            scope.Set(storage, lane, item, point);
            try { return expression.Number(scope); }
            finally { scope.Set(null, null, null, null); }
        }
    }

    /// <summary>
    /// What a lane score reads (reusable: set and evaluate, no allocation). <c>lane.x</c>: <c>id</c>, <c>node</c> (texts),
    /// <c>free</c> (free positions), <c>count</c> (loads in it), <c>capacity</c>, <c>reserved</c> (places promised to loads
    /// on their way), <c>x</c> / <c>y</c> / <c>z</c> (its position), <c>distance</c> (from the point of the move: the load's
    /// I/O node for a put-away, where a retrieval delivers — <see cref="StorageSystem.LaneDistance"/>) and
    /// <c>lane['to:NODE']</c> (to a named node). <c>top.x</c>: the load at the lane's face (its labels and built-ins).
    /// </summary>
    public sealed class LaneScope : IExpressionScope, IDataScope, IModelScope
    {
        private StorageSystem storage;
        private StorageLane lane;
        private Item item;
        private string point;

        /// <summary>The prefix of a distance to a named node: <c>lane['to:NODE']</c>.</summary>
        public const string ToPrefix = "to:";

        /// <summary>The lane built-ins (<c>lane.x</c>).</summary>
        public static readonly IReadOnlyList<string> LaneBuiltIns = new[] { "id", "node", "free", "count", "capacity", "reserved", "x", "y", "z", "distance", "level" };

        internal void Set(StorageSystem storage, StorageLane lane, Item item, string point)
        {
            this.storage = storage; this.lane = lane; this.item = item; this.point = point;
        }

        public double Now => storage?.GetSimClock()?.GetSimulationTime() ?? 0;
        public SimContext Model => storage?.GetSimClock()?.Context;
        Item IModelScope.ReadItem => item;
        public SimuLean.Data.ModelData Data => storage?.GetSimClock()?.Context.Data;

        public ExprValue Get(string root, string name)
        {
            switch (root)
            {
                case null:
                case "item": return EntityScope.OfItem(item, name, Now);
                case "element": return EntityScope.OfElement(storage, name);
                case "lane": return OfLane(name);
                case "top": return lane != null && lane.Count > 0 ? EntityScope.OfItem(lane.Contents[0].Item, name, Now) : ExprValue.None;
            }
            return ExprValue.None;
        }

        private ExprValue OfLane(string name)
        {
            if (lane == null) return ExprValue.None;
            switch (name)
            {
                case "id": return ExprValue.Of(lane.LaneId);
                case "node": return ExprValue.Of(storage?.NodeOf(lane) ?? "");
                case "free": return ExprValue.Of(lane.FreeCapacity);
                case "count": return ExprValue.Of(lane.Count);
                case "capacity": return ExprValue.Of(lane.Capacity);
                case "reserved": return ExprValue.Of(lane.Reserved);
                case "x": return ExprValue.Of(lane.Coordinate.X);
                case "y": return ExprValue.Of(lane.Coordinate.Y);
                case "z": return ExprValue.Of(lane.Coordinate.Z);
                case "distance": return ExprValue.Of(storage.LaneDistance(lane, point));
                case "level": return ExprValue.Of(lane.Level);
            }
            if (lane.Properties.TryGetValue(name, out string prop))   // its own values: a number when it reads as one
                return double.TryParse(prop, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double n)
                    ? ExprValue.Of(n) : ExprValue.Of(prop);
            if (name.StartsWith(ToPrefix, StringComparison.Ordinal))
            {
                string node = name.Substring(ToPrefix.Length).Trim();
                double d = storage.LaneDistance(lane, node, strict: true);
                if (double.IsInfinity(d) || double.IsNaN(d))
                    throw new InvalidOperationException($"Storage '{storage.Name}': lane '{lane.LaneId}' has no distance to node '{node}' " +
                                                        "(not a node of the model, or not reachable from the lane's node).");
                return ExprValue.Of(d);
            }
            return ExprValue.None;
        }
    }
}
