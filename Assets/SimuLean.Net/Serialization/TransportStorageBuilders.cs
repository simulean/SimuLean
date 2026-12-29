using System;
using System.Collections.Generic;
using System.Globalization;
using SimuLean.Storage;
using SimuLean.Transport;

namespace SimuLean.Serialization
{
    /// <summary>Builds the model's transport network from its config (<see cref="NetworkConfig"/>: typed nodes and tracks).</summary>
    public static class TransportStorageConfigCodec
    {
        /// <summary>
        /// Rebuilds a <see cref="TransportNetwork"/> from <paramref name="config"/>; null when it has no nodes. Its speed limits,
        /// in m/s, become distance per unit of model time (<paramref name="secondsPerUnit"/>).
        /// </summary>
        public static TransportNetwork BuildNetwork(NetworkConfig config, double secondsPerUnit = 1)
        {
            double Speed(double v, string of)
                => v >= 0 && !double.IsInfinity(v) ? v * secondsPerUnit : throw new FormatException($"Network: the max speed of {of} is {v.ToString(CultureInfo.InvariantCulture)}; it must be 0 (no limit) or more.");
            if (config?.Nodes == null || config.Nodes.Count == 0) return null;   // the model has no network
            var network = new TransportNetwork();
            foreach (var n in config.Nodes)
            {
                if (n == null || string.IsNullOrEmpty(n.Id)) throw new FormatException("Network: a node without an id.");
                network.AddNode(n.Id, n.X, n.Y, n.Z).Capacity = Math.Max(0, n.Capacity);
            }
            var profiles = new Dictionary<string, TrackProfile>(StringComparer.Ordinal);
            foreach (var p in config.Profiles ?? new List<NetworkProfileConfig>())
            {
                if (p == null) continue;
                string id = p.Id?.Trim();
                if (string.IsNullOrEmpty(id) || id.IndexOf('.') >= 0 || id.IndexOf(':') >= 0)
                    throw new FormatException($"Network: track profile '{p.Id}' needs an id without '.' or ':' (its factors are network:<id>.<key>).");
                if (profiles.ContainsKey(id)) throw new FormatException($"Network: two track profiles '{id}'.");
                if (!(p.SpeedFactor > 0) || double.IsInfinity(p.SpeedFactor)) throw new FormatException($"Network: the speed factor of the track profile '{id}' must be > 0.");
                if (id == "network" || network.GetNode(id) != null || (config.Tracks?.Exists(t => t != null && t.From + "-" + t.To == id) ?? false))
                    throw new FormatException($"Network: the track profile '{id}' has the name of a node, a track or the network itself; give it a name of its own.");
                profiles[id] = new TrackProfile(id, Speed(p.MaxSpeed, $"the track profile '{id}'")) { SpeedFactor = p.SpeedFactor };
            }
            foreach (var t in config.Tracks ?? new List<NetworkTrackConfig>())
            {
                if (t == null) continue;
                TrackProfile profile = null;
                if (!string.IsNullOrWhiteSpace(t.Profile) && !profiles.TryGetValue(t.Profile.Trim(), out profile))
                    throw new FormatException($"Network: the track {t.From}-{t.To} is of the profile '{t.Profile}', which the network does not have."
                                              + NameSuggestions.DidYouMean(t.Profile, new List<string>(profiles.Keys)));
                network.AddTrack(t.From, t.To, t.Length, t.Bidirectional, t.Type, profile, Speed(t.MaxSpeed, $"the track {t.From}-{t.To}")).Capacity = Math.Max(0, t.Capacity);
            }
            return network;
        }
    }

    /// <summary>
    /// Engine-pure build logic for the transport/storage element handlers
    /// (ElementConfig → live headless element). Kept free of Unity types so it
    /// is exercised verbatim by the standalone serialization test suite; the
    /// IElementHandler classes are thin wrappers that add scene extraction.
    ///
    /// The transport network is model-level (<see cref="SimulationConfig.Network"/>); the
    /// resources that move a storage's items are its Transport use (<c>transportBy</c>).
    /// </summary>
    public static class TransportStorageBuilders
    {
        // ── StorageSystem ────────────────────────────────────────────────────

        /// <summary>A storage from its typed settings (<see cref="StorageSystemSettings"/>): lanes, slotting,
        /// physical dimensions, put-away by transport and pass-through release.</summary>
        public static Element BuildStorageSystem(ElementConfig config, SimClock clock, IVElement vElement)
        {
            var s = config.SettingsAs<StorageSystemSettings>();
            var system = new StorageSystem(config.Name, clock, vElement);

            foreach (var l in s.Lanes ?? new List<StorageLaneSettings>())
            {
                if (l == null) continue;
                var lane = new StorageLane(l.Id, new Coordinate(l.X, l.Y, l.Z), l.Capacity, l.Access, l.Sku,
                                           string.IsNullOrEmpty(l.Node) ? null : l.Node)
                {
                    SlotWidth = l.SlotWidth, SlotHeight = l.SlotHeight, SlotLength = l.SlotLength, Level = l.Level,
                };
                foreach (var kv in StorageLane.ParseProperties(l.Properties, $"Storage '{config.Name}', lane '{l.Id}'")) lane.SetProperty(kv.Key, kv.Value);
                system.AddLane(lane);
            }

            foreach (var lane in LaneGrid.Expand(s.LaneGrids, config.Name)) system.AddLane(lane);
            system.LanePoints = s.LanePoints;

            system.SetLocationPolicy(BuildPolicy(s, s.LocationPolicy, "locationPolicy", config.Name));
            system.SetRelocationPolicy(BuildPolicy(s, s.RelocationPolicy, "relocationPolicy", config.Name));   // null = same as location
            if (!string.IsNullOrWhiteSpace(s.RetrievalScore))
                system.RetrievalScore = new LaneScore(s.RetrievalScore, config.Name, "retrievalScore");
            if (s.ScorePulls && system.RetrievalScore == null)
                throw new FormatException($"Storage '{config.Name}': scorePulls needs a retrievalScore (e.g. -lane.distance: the load nearest the puller).");
            system.ScorePulls = s.ScorePulls;
            if (!string.IsNullOrWhiteSpace(s.PlacementFilter))
                system.PlacementFilter = new LaneScore(s.PlacementFilter, config.Name, "placementFilter");
            system.SetLaneLabels(s.LaneLabels);
            foreach (string f in system.LaneLabels)
            {
                if (!StorageLane.HasField(system.Lanes, f))
                    throw new FormatException($"Storage '{config.Name}': laneLabels names '{f}', which is neither a lane field " +
                                              $"({string.Join(", ", StorageLane.Fields)}) nor a property of its lanes.");
                // a label of that name would hide the load's own value (its id, type…) or change its size or sequence step
                if (((IList<string>)SimuLean.Expressions.EntityScope.ItemBuiltIns).Contains(f)
                    || f == s.LengthLabel || f == s.WidthLabel || f == s.HeightLabel || f == (s.SequenceLabel ?? StorageSystem.DefaultSequenceLabel))
                    throw new FormatException($"Storage '{config.Name}': laneLabels cannot write '{f}': the load's own '{f}' would be " +
                                              "overwritten (an item built-in, a size label or the sequence label); give the lane a property " +
                                              "of another name and write that.");
            }

            foreach (var io in s.IoNodes ?? new List<StorageIoNodeSettings>())
                if (io != null && !string.IsNullOrWhiteSpace(io.Node)) system.AddIoNode(io.Node, io.Side);
            system.IoSideLabel = s.IoSideLabel ?? "";
            system.DeliverToLane = s.DeliverToLane;

            system.SetReferencePoint(s.RefX, s.RefY, s.RefZ);

            system.PhysicalDimensions = s.PhysicalDimensions;
            system.LengthLabel = s.LengthLabel;
            system.WidthLabel = s.WidthLabel;
            system.HeightLabel = s.HeightLabel;
            system.PutAwayByTransport = s.PutAwayByTransport;
            system.InboundCapacity = Math.Max(1, s.InboundCapacity);
            system.InboundPerIoNode = s.InboundPerIoNode;
            system.ReleaseAfterDwell = s.ReleaseAfterDwell;
            system.MinimumDwellTime = Math.Max(0, s.MinimumDwellTime);

            // its work sequence: a data table of the model, read once at build
            system.SequenceLabel = string.IsNullOrWhiteSpace(s.SequenceLabel) ? StorageSystem.DefaultSequenceLabel : s.SequenceLabel.Trim();
            system.DualCycle = s.DualCycle;
            system.ApproachBeforeStart = s.ApproachBeforeStart;
            system.LookAhead = Math.Max(0, s.LookAhead);
            if (!string.IsNullOrWhiteSpace(s.WorkSequence))
            {
                string name = s.WorkSequence.Trim();
                if (!clock.Context.Data.TryGet(name, out var table))
                    throw new FormatException($"Storage '{config.Name}': no data table '{name}' for its work sequence " +
                                              $"(tables: {(clock.Context.Data.Count == 0 ? "none" : string.Join(", ", clock.Context.Data.Names))}).");
                system.SetWorkSequence(SequenceSteps(table, $"Storage '{config.Name}'"));
            }
            else if (s.DualCycle || s.ApproachBeforeStart || s.LookAhead > 0 || (s.LookAheadFrom != null && s.LookAheadFrom.Count > 0))
                SimLog.Warning($"[SimuLean] Storage '{config.Name}': dualCycle / approachBeforeStart / lookAhead / lookAheadFrom work only with a workSequence; ignored.");

            // last: the contents are checked against the lanes and their room
            if (!string.IsNullOrWhiteSpace(s.ContentsFrom))
            {
                var loads = InitialContents(config.Name, s, clock);
                try { system.SetInitialContents(loads); }
                catch (ArgumentException e)
                {
                    throw new FormatException($"Storage '{config.Name}', data table '{s.ContentsFrom.Trim()}' (contentsFrom): {e.Message}", e);
                }
            }

            return system;
        }

        /// <summary>The steps of a work sequence's data table: columns <c>member</c>, <c>kind</c> (retrieve | store | relocate |
        /// pause), and <c>seq</c> (the order; absent = the row order), <c>id</c>, <c>lane</c>, <c>time</c> as each kind needs
        /// them. Errors name the table, the row and what is wrong.</summary>
        public static List<SequenceStep> SequenceSteps(SimuLean.Data.ModelTable table, string owner)
        {
            table.Require("member", "kind");
            var steps = new List<SequenceStep>(table.RowCount);
            for (int r = 0; r < table.RowCount; r++)
            {
                string where = $"{owner}: work sequence '{table.Name}', row {r + 1}";
                string kindText = table.Text(r, "kind");
                if (!SequenceStep.TryKind(kindText, out SequenceStepKind kind))
                    throw new FormatException($"{where}: kind '{kindText}' is not one of retrieve, store, relocate, pause.");
                double order = r;
                if (table.HasColumn("seq") && !string.IsNullOrWhiteSpace(table.Text(r, "seq"))) order = table.Number(r, "seq");
                if (kind == SequenceStepKind.Pause && !table.HasColumn("time"))
                    throw new FormatException($"{where}: a pause needs the column 'time'.");
                double time = kind == SequenceStepKind.Pause ? table.Number(r, "time") : 0;
                try
                {
                    steps.Add(new SequenceStep(order, table.Text(r, "member"), kind,
                                               table.HasColumn("id") ? table.Text(r, "id") : null,
                                               table.HasColumn("lane") ? table.Text(r, "lane") : null, time));
                }
                catch (ArgumentException x)
                {
                    string why = x.ParamName != null ? x.Message.Replace($" (Parameter '{x.ParamName}')", "") : x.Message;
                    throw new FormatException($"{where}: {why}");
                }
            }
            return steps;
        }

        // The stock at time 0 from the model's data table `contentsFrom` (its snapshot, taken at the run's start; a study
        // varies it as data:<table>, or as Owner.contentsFrom=A.csv|B.csv, StorageContentsParameter); a config naming a file
        // that is no data table (written by hand) reads it now — CSV / .data (Excel is read in Unity). Every error names the
        // storage and the table.
        private static List<InitialLoad> InitialContents(string owner, StorageSystemSettings s, SimClock clock)
        {
            string name = s.ContentsFrom.Trim();
            if (!clock.Context.Data.TryGet(name, out var table))
            {
                if (!System.IO.File.Exists(name))
                    throw new FormatException($"Storage '{owner}': no data table '{name}' for its contents (contentsFrom; tables: " +
                                              $"{(clock.Context.Data.Count == 0 ? "none" : string.Join(", ", clock.Context.Data.Names))}).");
                try { table = SimuLean.Data.ModelTable.From(name, SimuLean.Data.TableReader.Read(name)); }
                catch (Exception e) when (e is System.IO.IOException || e is NotSupportedException || e is UnauthorizedAccessException)
                {
                    throw new FormatException($"Storage '{owner}': its contents file '{name}' could not be read ({e.Message}).", e);
                }
            }
            try { return StorageContentsTable.FromTable(table, s.ContentsLaneColumn, s.ContentsPositionColumn, s.ContentsTypeColumn, s.ContentsLabelsColumn); }
            catch (FormatException e) { throw new FormatException($"Storage '{owner}' (contentsFrom): {e.Message}", e); }
        }

        /// <summary>
        /// A slotting policy by name (FirstAvailable | ClosestSpot | Random | DedicatedBySku, with the
        /// <see cref="StorageSystemSettings.DedicatedSkuMappings"/>). Absent / empty → null
        /// (caller-appropriate default).
        /// </summary>
        public static LocationPolicyBase BuildPolicy(StorageSystemSettings s, string type, string key, string owner = null)
        {
            if (string.IsNullOrEmpty(type))
                return null;

            switch (type)
            {
                case "Score":
                    if (string.IsNullOrWhiteSpace(s.PlacementScore))
                        throw new FormatException($"Storage '{owner}': {key} = Score needs placementScore (an expression over the load " +
                                                  "and the lane: e.g. -lane.distance places each load nearest its arrival point).");
                    return new ScorePolicy(new LaneScore(s.PlacementScore, owner, "placementScore"));
                case "FirstAvailable":
                    return new FirstAvailablePolicy();
                case "ClosestSpot":
                    return new ClosestSpotPolicy();
                case "Random":
                    return new RandomPolicy();
                case "DedicatedBySku":
                {
                    var map = new Dictionary<string, string>();
                    foreach (var m in s.DedicatedSkuMappings ?? new List<SkuLaneSettings>())
                    {
                        if (m == null || string.IsNullOrWhiteSpace(m.Sku) || string.IsNullOrWhiteSpace(m.Lane)) continue;
                        map[m.Sku.Trim()] = m.Lane.Trim();
                    }
                    return new DedicatedBySkuPolicy(map);
                }
                default:
                    throw new FormatException($"Unknown storage policy '{type}' (key '{key}').");
            }
        }
    }
}
