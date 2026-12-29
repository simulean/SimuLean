using System;
using System.Collections.Generic;
using SimuLean.Serialization;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// A part of a transport network kept as an asset instead of scene objects: the thousands of nodes of the roads of a map. A
    /// <see cref="UnityTransportNetwork"/> adds it to its own nodes and tracks (<see cref="UnityTransportNetwork.roads"/>). The places
    /// the elements stand on are nodes of the scene; its tracks reach them by their id.
    /// </summary>
    public class NetworkAsset : ScriptableObject
    {
        [Serializable]
        public struct Node
        {
            public string id;
            public double x, y, z;
        }

        [Serializable]
        public struct Track
        {
            public string from, to, profile;
            [Tooltip("Metres, whatever the drawing's scale.")]
            public double length;
            [Tooltip("m/s (0 = its profile's).")]
            public double maxSpeed;
            public bool bidirectional;
        }

        [Serializable]
        public struct Profile
        {
            public string id;
            [Tooltip("m/s (0 = no limit). The network's own profile of the same id goes first.")]
            public double maxSpeed;
        }

        [Tooltip("Where it comes from, and what was read, kept and left out.")]
        [TextArea(4, 14)] public string about = "";
        [Tooltip("The longitude and latitude drawn at the network object's place. A new import keeps them, so nothing moves.")]
        public double longitude, latitude;
        [Tooltip("Metres of the ground in a unit of the drawing.")]
        public double scale = 1;
        public List<Profile> profiles = new List<Profile>();
        [Tooltip("What was answered when the roads were imported, as JSON: a corrected file is not asked again.")]
        [TextArea(1, 6)] public string answers = "";
        [Tooltip("That the map seems to lie somewhere else, as the import told. Every run on these roads says it, until a map without it is imported.")]
        [TextArea(1, 4)] public string warning = "";
        [Tooltip("The network has a map that was said to be of another region than its first one (elsewhere = yes): the next ones are compared with it.")]
        [HideInInspector] public bool elsewhere;
        [HideInInspector] public double elsewhereLongitude, elsewhereLatitude;
        [HideInInspector] public List<Node> nodes = new List<Node>();
        [HideInInspector] public List<Track> tracks = new List<Track>();

        /// <summary>Takes the roads of <paramref name="network"/>: every track, and the nodes that are not places of the scene.</summary>
        public void Store(NetworkConfig network, ICollection<string> places)
        {
            nodes.Clear(); tracks.Clear(); profiles.Clear();
            foreach (var n in network.Nodes)
                if (!places.Contains(n.Id)) nodes.Add(new Node { id = n.Id, x = n.X, y = n.Y, z = n.Z });
            foreach (var t in network.Tracks)
                tracks.Add(new Track { from = t.From, to = t.To, profile = t.Profile, length = t.Length, maxSpeed = t.MaxSpeed, bidirectional = t.Bidirectional });
            foreach (var p in network.Profiles) profiles.Add(new Profile { id = p.Id, maxSpeed = p.MaxSpeed });
        }

        /// <summary>Adds its nodes (placed with <paramref name="frame"/>), its tracks and the profiles <paramref name="network"/> does not have.
        /// Returns the ids its tracks name and nobody has: places taken out of the scene, whose tracks are left out.</summary>
        public List<string> AddTo(NetworkConfig network, Transform frame)
        {
            var known = new HashSet<string>(StringComparer.Ordinal);
            foreach (var n in network.Nodes) known.Add(n.Id);
            foreach (var n in nodes)
            {
                Vector3 at = frame.TransformPoint(new Vector3((float)n.x, (float)n.y, (float)n.z));
                network.Nodes.Add(NetworkNodeConfig.Of(n.id, at.x, at.y, at.z));
                known.Add(n.id);
            }
            var missing = new List<string>();
            foreach (var t in tracks)
            {
                bool from = known.Contains(t.from), to = known.Contains(t.to);
                if (from && to)
                    network.Tracks.Add(new NetworkTrackConfig
                    {
                        From = t.from, To = t.to, Length = t.length, Bidirectional = t.bidirectional, MaxSpeed = t.maxSpeed,
                        Profile = string.IsNullOrEmpty(t.profile) ? null : t.profile,
                    });
                else missing.Add(from ? t.to : t.from);
            }
            foreach (var p in profiles)
                if (!network.Profiles.Exists(o => o.Id == p.id)) network.Profiles.Add(NetworkProfileConfig.Of(p.id, p.maxSpeed));
            return missing;
        }
    }
}
