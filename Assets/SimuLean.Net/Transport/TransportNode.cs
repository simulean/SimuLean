using System;

namespace SimuLean.Transport
{
    /// <summary>
    /// A node of the transport network. Carries an id and an abstract
    /// (x, y, z) coordinate in meters. The engine never reads Unity
    /// Transforms — the Unity layer (or a config file) populates the
    /// coordinates at build time.
    /// </summary>
    public class TransportNode
    {
        /// <summary>Unique id within the network.</summary>
        public string Id { get; }

        public double X { get; private set; }
        public double Y { get; private set; }
        public double Z { get; private set; }

        // A point without tracks moved during a run (a rail member's give-way point): routes never use it, the travel
        // models that read coordinates read them live.
        internal void MoveTo(double x, double y, double z) { X = x; Y = y; Z = z; }

        /// <summary>Traffic: vehicles that can stand on it at once; 0 = the network's node capacity (which may be none:
        /// the node is then not reserved).</summary>
        public int Capacity { get; set; }

        public TransportNode(string id, double x, double y, double z)
        {
            if (string.IsNullOrEmpty(id))
                throw new ArgumentException("TransportNode id must be non-empty.", nameof(id));
            Id = id;
            X = x;
            Y = y;
            Z = z;
        }

        /// <summary>Euclidean distance to another node (used as the default track length).</summary>
        public double DistanceTo(TransportNode other)
        {
            double dx = X - other.X;
            double dy = Y - other.Y;
            double dz = Z - other.Z;
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        public override string ToString() => $"Node({Id})";
    }
}
