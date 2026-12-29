using System;

namespace SimuLean.Transport
{
    /// <summary>
    /// Kind of a network edge. Determines which transport implementation may
    /// traverse it and how travel time is computed.
    /// </summary>
    public enum TrackType
    {
        /// <summary>Free-travel segment for vehicles (AGVs, forklifts, operators, tuggers).
        /// The vehicle is the resource; the track supplies distance.</summary>
        TravelPath = 0,

        /// <summary>The track itself is the transporter (distributed capacity along its
        /// length). Reserved for the conveyor implementation — drawable/definable now,
        /// not simulated yet.</summary>
        Conveyor = 1,

        /// <summary>Single-vehicle guided track (crane / ASRS aisle). Reserved: travelled like a path today (the
        /// simultaneous-axis motion of cranes is the team's <c>Axes</c> travel, not this track type).</summary>
        Crane = 2
    }

    /// <summary>
    /// Shared per-track parameters, referenced by many tracks (edit in one
    /// place): a class of tracks — a kind of road, a slow zone.
    /// </summary>
    public class TrackProfile
    {
        public string Name;

        /// <summary>The highest speed of a vehicle on its tracks, in distance per unit of model time (0 = no limit).</summary>
        public double MaxSpeed;

        /// <summary>Multiplies the limit of its tracks, their own or its own: 0.8 = a fifth slower.</summary>
        public double SpeedFactor = 1;

        // ── reserved for conveyors ──
        public double ItemSeparation;
        public bool Accumulating = true;
        public double Acceleration;   // reserved; not simulated

        public TrackProfile(string name = null, double maxSpeed = 0)
        {
            Name = name;
            MaxSpeed = maxSpeed;
        }
    }

    /// <summary>
    /// A directed (optionally bidirectional) edge of the transport network.
    /// Length defaults to the euclidean distance between its nodes; a manual
    /// length overrides it (e.g. a curved aisle longer than the straight line).
    /// </summary>
    public class Track
    {
        public string FromId { get; }
        public string ToId { get; }
        public bool Bidirectional { get; }
        public TrackType Type { get; }
        public TrackProfile Profile { get; }

        /// <summary>Length in meters (already resolved — euclidean or manual).</summary>
        public double Length { get; }

        /// <summary>Traffic: vehicles it holds at once (either direction); 0 = the network's segment capacity.</summary>
        public int Capacity { get; set; }

        /// <summary>The highest speed of a vehicle on it, in distance per unit of model time: its own, else its profile's,
        /// times the profile's factor (0 = no limit).</summary>
        public double MaxSpeed { get; }

        /// <summary>The time a vehicle of <paramref name="speed"/> takes over it.</summary>
        public double TimeAt(double speed) => Length / (MaxSpeed > 0 && MaxSpeed < speed ? MaxSpeed : speed);

        public Track(string fromId, string toId, double length,
                     bool bidirectional = true,
                     TrackType type = TrackType.TravelPath,
                     TrackProfile profile = null,
                     double maxSpeed = 0)
        {
            if (string.IsNullOrEmpty(fromId) || string.IsNullOrEmpty(toId))
                throw new ArgumentException("Track endpoints must be non-empty node ids.");
            if (fromId == toId)
                throw new ArgumentException($"Track cannot connect node '{fromId}' to itself.");
            if (length < 0)
                throw new ArgumentException("Track length must be >= 0.", nameof(length));

            FromId = fromId;
            ToId = toId;
            Length = length;
            Bidirectional = bidirectional;
            Type = type;
            Profile = profile;
            double limit = maxSpeed > 0 ? maxSpeed : profile?.MaxSpeed ?? 0;
            MaxSpeed = Math.Max(0, limit * (profile?.SpeedFactor ?? 1));
        }

        public override string ToString()
            => $"Track({FromId}{(Bidirectional ? "<->" : "->")}{ToId}, {Length:F2}m, {Type})";
    }
}
