using System;
using System.Collections.Generic;
using SimuLean.Transport;

namespace SimuLean.Resources
{
    /// <summary>
    /// A move being made by a <see cref="TaskExecutor"/> — <b>the animation contract</b>: the engine gives the
    /// route and the times, a view interpolates the position from the simulation time (the engine never computes
    /// intermediate positions). <see cref="EndTime"/> is NaN for an open-ended move (the arrival is reported to
    /// the executor with <see cref="TaskExecutor.Arrive"/>).
    /// </summary>
    public sealed class TravelLeg
    {
        public string From { get; internal set; }
        public string To { get; internal set; }

        /// <summary>Location ids along the way (network nodes), first = <see cref="From"/>; null when the model has
        /// no route (defined time).</summary>
        public IReadOnlyList<string> Route { get; internal set; }

        /// <summary>The path as points (free movement over a walk grid), null when the route (or a straight line)
        /// is the path. Views follow it when set.</summary>
        public IReadOnlyList<WayPoint> Path { get; internal set; }

        public double Distance { get; internal set; }

        /// <summary>When each node of <see cref="Route"/> is passed, from the start of the move (null: at an even pace all the
        /// way) — a timed move over tracks whose speed limits hold it back.</summary>
        public IReadOnlyList<double> NodeTimes { get; internal set; }

        public double StartTime { get; internal set; }
        public double EndTime { get; internal set; }

        /// <summary>Items on board during the move.</summary>
        public IReadOnlyList<Item> Carried { get; internal set; }

        /// <summary>Traffic (driven moves): the route segment being travelled (route[i] → route[i + 1]) and its times;
        /// -1 / NaN until the first segment starts. While waiting at a node the last segment's values stay (its end).</summary>
        public int SegmentIndex { get; internal set; } = -1;
        public double SegmentStartTime { get; internal set; } = double.NaN;
        public double SegmentEndTime { get; internal set; } = double.NaN;

        /// <summary>Traffic: the time the vehicle turns on the spot at the segment's first node before it starts
        /// (from <see cref="SegmentStartTime"/> − this to <see cref="SegmentStartTime"/>); 0 without a turn.</summary>
        public double SegmentTurnTime { get; internal set; }

        /// <summary>Simulation time the move was paused at (the resource stopped mid-way), NaN while moving. On
        /// resume the start / end times shift by the pause, so the position continues from where it stopped.</summary>
        public double PausedAt { get; internal set; } = double.NaN;

        public bool IsOpenEnded => double.IsNaN(EndTime);

        /// <summary>Fraction of the move done at <paramref name="now"/> (0 for open-ended moves; frozen while paused).</summary>
        public double Fraction(double now)
        {
            if (IsOpenEnded) return 0;   // (start shifts by stops even while open-ended)
            double d = EndTime - StartTime;
            if (d <= 0) return 1;
            double t = double.IsNaN(PausedAt) ? now : PausedAt;
            return Math.Max(0, Math.Min(1, (t - StartTime) / d));
        }

        /// <summary>With <see cref="NodeTimes"/>: the step of the route it is on at <paramref name="now"/> (from node
        /// <paramref name="index"/> to the next) and the fraction of that step done; false without them.</summary>
        public bool StepAt(double now, out int index, out double fraction)
        {
            index = 0; fraction = 0;
            var times = NodeTimes;
            if (times == null || times.Count < 2) return false;
            // (a travel model that times the whole move otherwise keeps the proportions of the way)
            double t = Fraction(now) * times[times.Count - 1];
            while (index < times.Count - 2 && t >= times[index + 1]) index++;
            double step = times[index + 1] - times[index];
            fraction = step > 0 ? Math.Max(0, Math.Min(1, (t - times[index]) / step)) : 1;
            return true;
        }
    }

    /// <summary>What a travel model plans for a move: route, distance and duration (NaN = open-ended).</summary>
    public struct TravelPlan
    {
        public IReadOnlyList<string> Route;
        public double Distance;
        public double Duration;
        /// <summary>When each node of the route is passed, from the start (null: at an even pace).</summary>
        public IReadOnlyList<double> NodeTimes;
        /// <summary>Points of a free path (walk grid), or null.</summary>
        public IReadOnlyList<WayPoint> Path;
    }

    /// <summary>
    /// How a spatial resource travels between locations. <b>Asynchronous by design</b>:
    /// the executor begins a move with <see cref="Plan"/> and is told when it arrives — after the planned
    /// duration, or, for an open-ended plan (duration NaN: congestion, Unity physics…), when someone calls
    /// <see cref="TaskExecutor.Arrive"/>.
    /// </summary>
    public interface ITravelModel
    {
        /// <summary>Distance (or travel cost) between two locations; +∞ = unreachable. Read by "nearest
        /// resource" rules (the resource field <c>distance</c>).</summary>
        double Distance(string from, string to);

        /// <summary>Plans the move of <paramref name="executor"/> from <paramref name="from"/> to
        /// <paramref name="to"/>. Throws if the destination cannot be reached.</summary>
        TravelPlan Plan(TaskExecutor executor, string from, string to);
    }

    /// <summary>A travel model that can tell how long a move is expected to take before it is made — read by a team's planner;
    /// the moves themselves are planned by <see cref="ITravelModel.Plan"/>.</summary>
    public interface ITravelTimes
    {
        /// <summary>The expected time of a move between two locations, without other traffic (NaN = unknown, +∞ = no way).</summary>
        double TimeOf(string from, string to, bool loaded);

        /// <summary>True when <paramref name="other"/> gives the same distances and times: members with either are of one
        /// class.</summary>
        bool SameTimesAs(ITravelModel other);
    }

    /// <summary>The speed of a move: the team's speed, or its loaded speed while the member carries something.</summary>
    public static class TravelSpeed
    {
        /// <summary><paramref name="loaded"/> when it is set (&gt; 0) and <paramref name="executor"/> carries something,
        /// else <paramref name="speed"/>.</summary>
        public static double Of(TaskExecutor executor, double speed, double loaded)
            => loaded > 0 && executor != null && executor.Carried.Count > 0 ? loaded : speed;
    }

    /// <summary>Which way a vehicle takes over the network.</summary>
    public enum RouteCriterion
    {
        /// <summary>The shortest.</summary>
        Distance,
        /// <summary>The one that takes it the least time: not the shortest where tracks have speed limits.</summary>
        Time,
    }

    /// <summary>Travel on a <see cref="TransportNetwork"/>: shortest or fastest route (cached by the network) at a speed, held
    /// back by the speed limits of its tracks.</summary>
    public sealed class NetworkTravel : ITravelModel, ITravelTimes
    {
        private readonly TrackType[] allowed;

        public NetworkTravel(TransportNetwork network, double speed, TrackType[] allowedTypes = null)
        {
            Network = network ?? throw new ArgumentNullException(nameof(network));
            if (!(speed > 0)) throw new ArgumentException("speed must be > 0.", nameof(speed));
            Speed = speed;
            allowed = allowedTypes ?? new[] { TrackType.TravelPath };
        }

        public TransportNetwork Network { get; }
        public double Speed { get; }

        /// <summary>The speed while it carries something (0 = <see cref="Speed"/>).</summary>
        public double SpeedLoaded { get; set; }

        /// <summary>The speed of <paramref name="executor"/> now: loaded or empty.</summary>
        public double SpeedOf(TaskExecutor executor) => TravelSpeed.Of(executor, Speed, SpeedLoaded);

        /// <summary>The way it takes: the shortest (the default) or the fastest at the speed it has.</summary>
        public RouteCriterion RouteBy { get; set; }

        /// <summary>The track types its routes use.</summary>
        internal TrackType[] AllowedTypes => allowed;

        internal double SpeedWhen(bool loaded) => loaded && SpeedLoaded > 0 ? SpeedLoaded : Speed;

        private TransportNetwork.RouteResult Route(string from, string to, double speed)
            => Network.GetRoute(from, to, allowed, RouteBy == RouteCriterion.Time ? speed : 0);

        /// <summary>The length of the way it takes empty.</summary>
        public double Distance(string from, string to)
        {
            if (from == to) return 0;
            if (Network.GetNode(from) == null || Network.GetNode(to) == null) return double.PositiveInfinity;
            return Route(from, to, Speed)?.Distance ?? double.PositiveInfinity;
        }

        /// <summary>The expected time of a move, without other traffic (NaN = unknown, +∞ = no way).</summary>
        public double TimeOf(string from, string to, bool loaded)
        {
            if (from == to) return 0;
            if (Network.GetNode(from) == null || Network.GetNode(to) == null) return double.PositiveInfinity;
            double speed = SpeedWhen(loaded);
            return Route(from, to, speed)?.TimeAt(speed) ?? double.PositiveInfinity;
        }

        /// <summary>The track of one step of a way, from a node to the next (null: none).</summary>
        internal Track StepTrack(string from, string to, bool loaded)
            => Network.GetTrack(from, to, allowed, RouteBy == RouteCriterion.Time ? SpeedWhen(loaded) : 0);

        /// <summary>The time over that track.</summary>
        internal double StepTime(string from, string to, bool loaded)
            => StepTrack(from, to, loaded)?.TimeAt(SpeedWhen(loaded)) ?? double.PositiveInfinity;

        /// <summary>The time to go along a way of <paramref name="length"/> without other traffic and without turns.</summary>
        internal double TimeAlong(IReadOnlyList<string> way, double length, bool loaded)
        {
            double speed = SpeedWhen(loaded);
            if (speed <= Network.LowestLimit) return length / speed;
            double time = 0;
            bool held = false;
            for (int i = 1; i < way.Count; i++)
            {
                var track = StepTrack(way[i - 1], way[i], loaded);
                if (track == null) return length / speed;
                held |= track.MaxSpeed > 0 && track.MaxSpeed < speed;
                time += track.TimeAt(speed);
            }
            return held ? time : length / speed;
        }

        public bool SameTimesAs(ITravelModel other)
            => ReferenceEquals(other, this)
               || (other is NetworkTravel n && n.Network == Network && n.Speed == Speed && n.SpeedLoaded == SpeedLoaded && n.RouteBy == RouteBy && SameTracks(n.allowed));

        private bool SameTracks(TrackType[] others)
        {
            if (others.Length != allowed.Length) return false;
            for (int i = 0; i < allowed.Length; i++) if (others[i] != allowed[i]) return false;
            return true;
        }

        /// <summary>The nodes of the way it takes empty, with how long after leaving it passes each (none: no way).</summary>
        internal IEnumerable<(string node, double after)> Passes(string from, string to)
        {
            var route = Route(from, to, Speed);
            if (route == null) yield break;
            double after = 0;
            for (int i = 0; i < route.Nodes.Count; i++)
            {
                if (i > 0) after += StepTime(route.Nodes[i - 1].Id, route.Nodes[i].Id, false);
                yield return (route.Nodes[i].Id, after);
            }
        }

        /// <summary>The length of one step of a route, from a node to the next: its track's, also when another way between them
        /// is shorter (a route round a closed crossing).</summary>
        internal double StepLength(string from, string to, bool loaded)
        {
            return StepTrack(from, to, loaded)?.Length ?? Distance(from, to);
        }

        /// <summary>The route it takes now, empty or loaded (the network's cached one); throws when there is none.</summary>
        internal TransportNetwork.RouteResult RouteOf(TaskExecutor executor, string from, string to)
        {
            var route = Route(from, to, SpeedOf(executor));
            if (route == null)
                throw new InvalidOperationException($"'{executor?.Name}' cannot reach node '{to}' from '{from}' on the network.");
            return route;
        }

        public TravelPlan Plan(TaskExecutor executor, string from, string to)
        {
            var route = RouteOf(executor, from, to);
            var ids = new List<string>(route.Nodes.Count);
            foreach (var n in route.Nodes) ids.Add(n.Id);
            double speed = SpeedOf(executor);
            return new TravelPlan { Route = ids, Distance = route.Distance, Duration = route.TimeAt(speed), NodeTimes = route.TimesAt(speed) };
        }
    }

    /// <summary>
    /// Distances between locations (model data, shared by the teams that use it). Missing pairs use the reverse
    /// pair when <see cref="Symmetric"/>; a pair still missing is unreachable (+∞).
    /// </summary>
    public sealed class DistanceMatrix
    {
        private readonly Dictionary<string, double> distances = new Dictionary<string, double>();

        public DistanceMatrix(bool symmetric = true) { Symmetric = symmetric; }

        public bool Symmetric { get; }

        /// <summary>Locations that appear in the matrix.</summary>
        public HashSet<string> Locations { get; } = new HashSet<string>();

        public DistanceMatrix Set(string from, string to, double distance)
        {
            if (!(distance >= 0)) throw new ArgumentException($"Distance {from} → {to} must be >= 0.");
            distances[from + "" + to] = distance;
            Locations.Add(from); Locations.Add(to);
            return this;
        }

        public double Distance(string from, string to)
        {
            if (from == to) return 0;
            if (distances.TryGetValue(from + "" + to, out double d)) return d;
            if (Symmetric && distances.TryGetValue(to + "" + from, out d)) return d;
            return double.PositiveInfinity;
        }
    }

    /// <summary>
    /// Travel by a <see cref="DistanceMatrix"/> ÷ speed (operators walking, forklifts on a known layout): O(1) per
    /// move, no route (views go straight from one location to the other). A missing pair fails loudly when planned.
    /// </summary>
    public sealed class MatrixTravel : ITravelModel, ITravelTimes
    {
        public MatrixTravel(DistanceMatrix matrix, double speed)
        {
            Matrix = matrix ?? throw new ArgumentNullException(nameof(matrix));
            if (!(speed > 0)) throw new ArgumentException("speed must be > 0.", nameof(speed));
            Speed = speed;
        }

        public DistanceMatrix Matrix { get; }
        public double Speed { get; }
        /// <summary>The speed while it carries something (0 = <see cref="Speed"/>).</summary>
        public double SpeedLoaded { get; set; }

        public double Distance(string from, string to) => Matrix.Distance(from, to);

        /// <summary>The expected time of a move, without other traffic (NaN = unknown, +∞ = no way).</summary>
        public double TimeOf(string from, string to, bool loaded) => Distance(from, to) / (loaded && SpeedLoaded > 0 ? SpeedLoaded : Speed);

        public bool SameTimesAs(ITravelModel other)
            => ReferenceEquals(other, this)
               || (other is MatrixTravel m && m.Matrix == Matrix && m.Speed == Speed && m.SpeedLoaded == SpeedLoaded);

        public TravelPlan Plan(TaskExecutor executor, string from, string to)
        {
            double d = Matrix.Distance(from, to);
            if (double.IsPositiveInfinity(d))
                throw new InvalidOperationException($"'{executor?.Name}': the travel matrix has no distance {from} → {to}.");
            return new TravelPlan { Route = new[] { from, to }, Distance = d, Duration = d / TravelSpeed.Of(executor, Speed, SpeedLoaded) };
        }
    }

    /// <summary>
    /// <b>Straight-line travel</b> (the default of a team in a scene): between the
    /// coordinates of two locations (points of a <see cref="TransportNetwork"/>; tracks are not used) in a straight line at
    /// a speed, no obstacles and no collisions — distance = the Euclidean distance (x, y, z), time = distance ÷ speed.
    /// Views go straight from one point to the other. A team that must go round obstacles uses a walk grid
    /// (<see cref="GridTravel"/>) or the network.
    /// </summary>
    public sealed class StraightTravel : ITravelModel, ITravelTimes
    {
        public StraightTravel(TransportNetwork points, double speed)
        {
            Points = points ?? throw new ArgumentNullException(nameof(points));
            if (!(speed > 0)) throw new ArgumentException("speed must be > 0.", nameof(speed));
            Speed = speed;
        }

        public TransportNetwork Points { get; }
        public double Speed { get; }
        /// <summary>The speed while it carries something (0 = <see cref="Speed"/>).</summary>
        public double SpeedLoaded { get; set; }

        public double Distance(string from, string to)
        {
            if (from == to) return 0;
            var a = Points.GetNode(from); var b = Points.GetNode(to);
            if (a == null || b == null) return double.PositiveInfinity;
            double dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>The expected time of a move, without other traffic (NaN = unknown, +∞ = no way).</summary>
        public double TimeOf(string from, string to, bool loaded) => Distance(from, to) / (loaded && SpeedLoaded > 0 ? SpeedLoaded : Speed);

        public bool SameTimesAs(ITravelModel other)
            => ReferenceEquals(other, this)
               || (other is StraightTravel s && s.Points == Points && s.Speed == Speed && s.SpeedLoaded == SpeedLoaded);

        public TravelPlan Plan(TaskExecutor executor, string from, string to)
        {
            double d = Distance(from, to);
            if (double.IsPositiveInfinity(d))
                throw new InvalidOperationException($"'{executor?.Name}' cannot travel to '{to}' from '{from}': both must be points of the model.");
            return new TravelPlan { Route = new[] { from, to }, Distance = d, Duration = d / TravelSpeed.Of(executor, Speed, SpeedLoaded) };
        }
    }

    /// <summary>
    /// <b>Kinematic travel by axes</b> (gantry cranes, AS/RS cranes, robots): between the coordinates of
    /// two locations (points of a <see cref="TransportNetwork"/>; tracks are not used), each axis x / y / z moves
    /// its distance with a trapezoidal profile — max speed, acceleration (0 = instant) — and the axes move
    /// together (time = the slowest axis) or one after the other (time = the sum). An axis with speed 0 does not
    /// move (a distance on it is unreachable). <see cref="Distance"/> is the travel time (the cost "nearest" rules
    /// compare).
    /// </summary>
    public sealed class AxisTravel : ITravelModel, ITravelTimes
    {
        private readonly double[] speed, accel;

        public AxisTravel(TransportNetwork points, double[] axisSpeed, double[] axisAccel = null, bool sequential = false)
        {
            Points = points ?? throw new ArgumentNullException(nameof(points));
            if (axisSpeed == null || axisSpeed.Length != 3) throw new ArgumentException("three axis speeds (x, y, z) expected.");
            speed = (double[])axisSpeed.Clone();
            accel = axisAccel != null && axisAccel.Length == 3 ? (double[])axisAccel.Clone() : new double[3];
            Sequential = sequential;
        }

        public TransportNetwork Points { get; }
        public bool Sequential { get; }

        /// <summary>Max speed / acceleration of axis <paramref name="i"/> (0 = x, 1 = y, 2 = z).</summary>
        public double Speed(int i) => speed[i];
        public double Accel(int i) => accel[i];

        /// <summary>Distance covered along one axis <paramref name="t"/> after starting a move of
        /// <paramref name="d"/> (same profile as <see cref="AxisTime"/>; views use it to place each axis).</summary>
        public static double AxisPosition(double d, double v, double a, double t)
        {
            d = Math.Abs(d);
            double total = AxisTime(d, v, a);
            if (d <= 0 || t <= 0) return 0;
            if (t >= total || double.IsInfinity(total)) return d;
            if (!(a > 0)) return v * t;
            double tRamp = v / a;
            if (d < v * v / a)                                  // triangular: accelerate half the way, brake the rest
            {
                double half = total / 2;
                return t <= half ? 0.5 * a * t * t : d - 0.5 * a * (total - t) * (total - t);
            }
            if (t <= tRamp) return 0.5 * a * t * t;
            if (t >= total - tRamp) return d - 0.5 * a * (total - t) * (total - t);
            return 0.5 * a * tRamp * tRamp + v * (t - tRamp);
        }

        /// <summary>Time to move <paramref name="d"/> along one axis (trapezoidal / triangular profile).</summary>
        public static double AxisTime(double d, double v, double a)
        {
            d = Math.Abs(d);
            if (d <= 0) return 0;
            if (!(v > 0)) return double.PositiveInfinity;
            if (!(a > 0)) return d / v;
            double dRamp = v * v / a;                 // accelerating to v and braking from v
            return d >= dRamp ? d / v + v / a : 2 * Math.Sqrt(d / a);
        }

        private double Time(string from, string to)
        {
            if (from == to) return 0;
            var a = Points.GetNode(from); var b = Points.GetNode(to);
            if (a == null || b == null) return double.PositiveInfinity;
            double tx = AxisTime(b.X - a.X, speed[0], accel[0]);
            double ty = AxisTime(b.Y - a.Y, speed[1], accel[1]);
            double tz = AxisTime(b.Z - a.Z, speed[2], accel[2]);
            return Sequential ? tx + ty + tz : Math.Max(tx, Math.Max(ty, tz));
        }

        public double Distance(string from, string to) => Time(from, to);

        /// <summary>The time of a move: the same loaded and empty.</summary>
        public double TimeOf(string from, string to, bool loaded) => Time(from, to);

        public bool SameTimesAs(ITravelModel other)
        {
            if (ReferenceEquals(other, this)) return true;
            if (!(other is AxisTravel a) || a.Points != Points || a.Sequential != Sequential) return false;
            for (int i = 0; i < 3; i++) if (a.speed[i] != speed[i] || a.accel[i] != accel[i]) return false;
            return true;
        }

        public TravelPlan Plan(TaskExecutor executor, string from, string to)
        {
            double t = Time(from, to);
            if (double.IsPositiveInfinity(t))
                throw new InvalidOperationException($"'{executor?.Name}' cannot reach '{to}' from '{from}' by its axes (unknown point or an axis without speed).");
            var a = Points.GetNode(from); var b = Points.GetNode(to);
            double dx = b.X - a.X, dy = b.Y - a.Y, dz = b.Z - a.Z;
            return new TravelPlan { Route = new[] { from, to }, Distance = Math.Sqrt(dx * dx + dy * dy + dz * dz), Duration = t };
        }
    }

    /// <summary>Travel time given by a function of (from, to) — no route; distance = the time.</summary>
    public sealed class FunctionTravel : ITravelModel, ITravelTimes
    {
        private readonly Func<string, string, double> time;

        public FunctionTravel(Func<string, string, double> time)
        {
            this.time = time ?? throw new ArgumentNullException(nameof(time));
        }

        public double Distance(string from, string to) => from == to ? 0 : time(from, to);

        public double TimeOf(string from, string to, bool loaded) => Distance(from, to);

        public bool SameTimesAs(ITravelModel other) => other is FunctionTravel f && f.time == time;

        public TravelPlan Plan(TaskExecutor executor, string from, string to)
        {
            double t = Distance(from, to);
            return new TravelPlan { Distance = t, Duration = t };
        }
    }
}
