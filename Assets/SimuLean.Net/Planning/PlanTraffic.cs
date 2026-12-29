using System;
using System.Collections.Generic;
using SimuLean.Resources;
using SimuLean.Transport;

namespace SimuLean.Planning
{
    /// <summary>What a vehicle is doing on the network.</summary>
    public enum PlanVehicleState
    {
        /// <summary>It stands with nothing to do.</summary>
        Idle,
        /// <summary>It stands at work: it loads, unloads, charges, waits for a load.</summary>
        Working,
        /// <summary>It drives (or turns to drive) to <see cref="PlanVehicle.Next"/>.</summary>
        Driving,
        /// <summary>It stands at <see cref="PlanVehicle.At"/> with a way ahead: something keeps it from its next track.</summary>
        Waiting,
        /// <summary>A stop holds it where it is, on a node or between two.</summary>
        Stopped,
    }

    /// <summary>A vehicle on the network: a member of the team, or another team's (it is then none of
    /// <see cref="FleetSnapshot.Members"/>).</summary>
    public sealed class PlanVehicle
    {
        public string Id { get; set; }
        public PlanVehicleState State { get; set; }
        /// <summary>The node it stands on, or the last one it left (null: not on the network yet).</summary>
        public string At { get; set; }
        /// <summary>The node it drives to (null: it stands on a node), and when it gets there (NaN: not known, as when it is
        /// stopped on the way).</summary>
        public string Next { get; set; }
        public double NextAt { get; set; } = double.NaN;
        /// <summary>The nodes still ahead of it, in order, up to where its move ends (empty: it goes nowhere).</summary>
        public List<string> Way { get; set; } = new List<string>();
        /// <summary>It carries something.</summary>
        public bool Loaded { get; set; }
        /// <summary>Its speeds, empty and loaded: a track takes its length over the speed, or over the track's
        /// <see cref="PlanTrack.MaxSpeed"/> when that is lower, without turns and waits.</summary>
        public double Speed { get; set; }
        public double SpeedLoaded { get; set; }
        /// <summary>How far past a node it drives before it gives it up: its length and the gap it keeps (0: at once).</summary>
        public double Reach { get; set; }
    }

    /// <summary>A node of the network.</summary>
    public sealed class PlanNode
    {
        public string Id { get; set; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
        /// <summary>The vehicles it holds at once (0: any number).</summary>
        public int Capacity { get; set; }
        /// <summary>A level crossing that no vehicle may enter now.</summary>
        public bool Closed { get; set; }
        /// <summary>The ids of the vehicles that hold it now: on it, about to be, or with their body over it. One that stands
        /// idle lets the others by.</summary>
        public List<string> Held { get; set; } = new List<string>();
    }

    /// <summary>A track in one direction. The two directions of a track are two of these with one capacity: what holds one
    /// holds the other.</summary>
    public sealed class PlanTrack
    {
        public string From { get; set; }
        public string To { get; set; }
        public double Length { get; set; }
        /// <summary>The highest speed on it (0: no limit).</summary>
        public double MaxSpeed { get; set; }
        /// <summary>The vehicles it holds at once, in both directions together.</summary>
        public int Capacity { get; set; }
        /// <summary>The ids of the vehicles on it now, whichever way they go.</summary>
        public List<string> Held { get; set; } = new List<string>();
        /// <summary>How long vehicles wait lately before they may enter it this way, for whatever keeps them from it: the mean
        /// over the last 10 that asked for it, with those waiting now for longer than that (NaN: nobody has asked for it).</summary>
        public double Wait { get; set; } = double.NaN;
        /// <summary>When that was last known: now if somebody waits, else when the last one entered it or gave it up. Old news
        /// of a track nobody takes any more says little: a planner that always believes it never goes back to it.</summary>
        public double WaitAt { get; set; } = double.NaN;
    }

    /// <summary>A group of nodes that holds a number of vehicles at once.</summary>
    public sealed class PlanZone
    {
        public string Id { get; set; }
        public List<string> Nodes { get; set; } = new List<string>();
        public int Capacity { get; set; }
        /// <summary>The ids of the vehicles in it now.</summary>
        public List<string> Held { get; set; } = new List<string>();
    }

    /// <summary>The network a team drives on and who is on it now, the other teams' vehicles included
    /// (<see cref="PlannerReads.Traffic"/>).</summary>
    public sealed class PlanTraffic
    {
        /// <summary>The nodes some track of the team's reaches, in the network's order.</summary>
        public List<PlanNode> Nodes { get; } = new List<PlanNode>();
        /// <summary>The tracks the team may drive, one per direction; of several between two nodes, the one it takes.</summary>
        public List<PlanTrack> Tracks { get; } = new List<PlanTrack>();
        public List<PlanZone> Zones { get; } = new List<PlanZone>();
        public List<PlanVehicle> Vehicles { get; } = new List<PlanVehicle>();

        private Dictionary<string, PlanVehicle> vehicleById;

        /// <summary>The vehicle <paramref name="id"/> (null: none).</summary>
        public PlanVehicle Vehicle(string id)
        {
            if (vehicleById == null || vehicleById.Count != Vehicles.Count)
            {
                vehicleById = new Dictionary<string, PlanVehicle>(StringComparer.Ordinal);
                foreach (var v in Vehicles) vehicleById[v.Id] = v;
            }
            return id != null && vehicleById.TryGetValue(id, out var found) ? found : null;
        }

        private Dictionary<(string, string), PlanTrack> trackByEnds;

        /// <summary>The track from a node to another (null: none the team may drive).</summary>
        public PlanTrack Track(string from, string to)
        {
            if (trackByEnds == null || trackByEnds.Count != Tracks.Count)
            {
                trackByEnds = new Dictionary<(string, string), PlanTrack>();
                foreach (var t in Tracks) trackByEnds[(t.From, t.To)] = t;
            }
            return trackByEnds.TryGetValue((from, to), out var found) ? found : null;
        }

        /// <summary>The length of a way, given as its nodes (NaN: some step of it has no track).</summary>
        public double LengthOf(IReadOnlyList<string> way)
        {
            double length = 0;
            for (int i = 1; i < way.Count; i++) length += Track(way[i - 1], way[i])?.Length ?? double.NaN;
            return length;
        }

        /// <summary>The time a vehicle of <paramref name="speed"/> takes along a way, without turns and waits (NaN: some step
        /// of it has no track).</summary>
        public double TimeOf(IReadOnlyList<string> way, double speed)
        {
            double time = 0;
            bool held = false;
            for (int i = 1; i < way.Count; i++)
            {
                var track = Track(way[i - 1], way[i]);
                if (track == null) return double.NaN;
                bool slows = track.MaxSpeed > 0 && track.MaxSpeed < speed;
                held |= slows;
                time += track.Length / (slows ? track.MaxSpeed : speed);
            }
            return held ? time : LengthOf(way) / speed;
        }

        /// <summary>From now on the traffic of <paramref name="members"/> keeps how long vehicles wait for each track.</summary>
        internal static void Keep(IReadOnlyList<TaskExecutor> members)
        {
            var travel = TravelOf(members);
            if (travel != null) travel.Traffic.KeepsWaits = true;
        }

        private static TrafficNetworkTravel TravelOf(IReadOnlyList<TaskExecutor> members)
        {
            foreach (var m in members)
                if (m.Mode == ResourceMode.Spatial && m.TravelModel is TrafficNetworkTravel t) return t;
            return null;
        }

        /// <summary>The traffic of the first of <paramref name="members"/> that drives under traffic control (null: none does).
        /// It only looks: nothing is reserved, moved or scheduled.</summary>
        internal static PlanTraffic Of(IReadOnlyList<TaskExecutor> members, Func<TaskExecutor, string> idOf)
        {
            var travel = TravelOf(members);
            if (travel == null) return null;
            var traffic = travel.Traffic;
            var network = travel.Network.Network;
            var told = new PlanTraffic();

            List<string> Ids(TrafficControl.Spot spot)
            {
                var ids = new List<string>();
                if (spot != null) foreach (var a in spot.Holders) ids.Add(idOf(a.Executor));
                return ids;
            }

            var trackOf = new Dictionary<(string, string), PlanTrack>();
            var reached = new HashSet<string>(StringComparer.Ordinal);
            void Way(string from, string to)
            {
                if (trackOf.TryGetValue((from, to), out var known)) return;
                var spot = traffic.TrackSpot(from, to, out int capacity);
                var track = travel.Network.StepTrack(from, to, false);   // (of two between the same nodes, the one it takes empty)
                trackOf[(from, to)] = known = new PlanTrack { From = from, To = to, Length = track.Length, MaxSpeed = track.MaxSpeed, Capacity = capacity, Held = Ids(spot) };
                known.Wait = traffic.RecentWait(from, to, out double at);
                known.WaitAt = at;
                told.Tracks.Add(known);
                reached.Add(from);
                reached.Add(to);
            }
            foreach (var t in network.Tracks)
            {
                if (Array.IndexOf(travel.Network.AllowedTypes, t.Type) < 0) continue;
                Way(t.FromId, t.ToId);
                if (t.Bidirectional) Way(t.ToId, t.FromId);
            }
            foreach (var n in network.Nodes)
            {
                if (!reached.Contains(n.Id)) continue;
                var spot = traffic.NodeOf(n.Id);
                told.Nodes.Add(new PlanNode
                {
                    Id = n.Id, X = n.X, Y = n.Y, Z = n.Z, Capacity = spot?.Capacity ?? 0,
                    Closed = traffic.CrossingAt(n.Id)?.IsClosed ?? false, Held = Ids(spot),
                });
            }
            foreach (var z in traffic.Zones)
            {
                var zone = new PlanZone { Id = z.Id, Capacity = z.Capacity, Held = Ids(z) };
                foreach (var n in network.Nodes) if (z.NodeIds.Contains(n.Id)) zone.Nodes.Add(n.Id);
                told.Zones.Add(zone);
            }
            foreach (var v in traffic.Vehicles) told.Vehicles.Add(VehicleOf(v, traffic, idOf(v)));
            return told;
        }

        /// <summary>The vehicles of <paramref name="traffic"/> now, by their names: where each is and the way it has ahead. Reading
        /// it changes nothing.</summary>
        public static List<PlanVehicle> VehiclesOf(TrafficControl traffic)
        {
            var list = new List<PlanVehicle>();
            foreach (var v in traffic.Vehicles) list.Add(VehicleOf(v, traffic, v.Name));
            return list;
        }

        private static PlanVehicle VehicleOf(TaskExecutor v, TrafficControl traffic, string id)
        {
            var speeds = (v.TravelModel as TrafficNetworkTravel)?.Network;
            var p = new PlanVehicle { Id = id, At = v.Location, Loaded = v.Carried.Count > 0, Reach = traffic.ReachOf(v) };
            if (speeds != null) { p.Speed = speeds.Speed; p.SpeedLoaded = speeds.SpeedLoaded > 0 ? speeds.SpeedLoaded : speeds.Speed; }
            var move = traffic.MoverOf(v);
            if (move?.Path != null)
            {
                var ids = move.Path.Ids;
                p.At = ids[move.Index];
                for (int i = move.Index + 1; i <= move.EndIndex; i++) p.Way.Add(ids[i]);
                if (!move.AtNode)
                {
                    p.Next = ids[move.Index + 1];
                    var leg = v.CurrentLeg;
                    if (leg != null && double.IsNaN(leg.PausedAt)) p.NextAt = leg.SegmentEndTime;
                }
            }
            p.State = v.IsWorkPaused ? PlanVehicleState.Stopped
                    : p.Next != null ? PlanVehicleState.Driving
                    : p.Way.Count > 0 ? PlanVehicleState.Waiting
                    : v.CurrentTask != null ? PlanVehicleState.Working : PlanVehicleState.Idle;
            return p;
        }
    }
}
