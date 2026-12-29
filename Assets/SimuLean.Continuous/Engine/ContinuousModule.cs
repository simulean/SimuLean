using System;
using System.Collections.Generic;
using SimuLean.Serialization;
using R = SimuLean.Serialization.SettingRole;
using L = SimuLean.Serialization.LogicSite;

namespace SimuLean.Continuous
{
    // ── settings: one class per element type; a flow element's outputs are its connections ──────────

    /// <summary>What every flow element has: the elements its outputs feed, in output order.</summary>
    [Serializable, SettingGroupsOf(SettingGroups.None)]
    public abstract class FlowSettings : ElementSettings
    {
        /// <summary>The ids of the elements its flow outputs feed, in output order (a split's outputs, a station's main
        /// then second output).</summary>
        [Setting(Role = R.Structural, Logic = L.None)] public List<string> Outputs;
        /// <summary>Where the solver may choose (a shared capacity, streams competing for room), the flow of a higher
        /// priority first, once the throughput is the most it can be (all 0: no priority).</summary>
        [Setting("Priority (higher first)", Logic = L.None)] public int Priority;
        /// <summary>The name of a shared capacity it belongs to (empty: none).</summary>
        [Setting(Role = R.Structural)] public string CapacityGroup = "";
        /// <summary>The max rate of its shared capacity (0: given on another element of the group), in the unit its elements'
        /// <see cref="GroupUse"/> counts per time (quantity per time when they use 1 per unit).</summary>
        [Setting("Shared capacity: max use of the group per time (0 = given by another element)", Min = 0)] public double GroupCapacity;
        /// <summary>What it uses of its shared capacity per unit of its rated flow (1: one for one).</summary>
        [Setting("Shared capacity: use per unit of its flow (1 = one for one)", Min = 0)] public double GroupUse = 1;
    }

    /// <summary>The settings of a <see cref="FlowSource"/>.</summary>
    [Serializable, SettingGroupsOf(SettingGroups.None)]
    public sealed class FlowSourceSettings : FlowSettings
    {
        /// <summary>The most it supplies per time unit.</summary>
        [Setting("Max rate", Units = "quantity / time", Min = 0)] public double MaxRate = 1;
        /// <summary>The quantity it can supply in all (0 = unlimited).</summary>
        [Setting("Quantity (0 = unlimited)", Min = 0)] public double Quantity;
        /// <summary>The grade of what it supplies (empty: no grade), unless it has a campaign.</summary>
        [Setting(Role = R.Structural)] public string Grade = "";
        /// <summary>Lots it supplies in turn, over and over (<c>campaign[i].grade / quantity</c>).</summary>
        public List<GradeLotSettings> Campaign;
    }

    /// <summary>A lot of a source's campaign: a grade and the quantity of it supplied.</summary>
    [Serializable]
    public sealed class GradeLotSettings : SettingsGroup
    {
        /// <summary>The grade of the lot.</summary>
        [Setting(Role = R.Structural)] public string Grade;
        /// <summary>The quantity of it supplied before the next lot.</summary>
        [Setting("Campaign: lot quantity", Min = 0)] public double Quantity;

        /// <summary>A lot of the given grade and quantity.</summary>
        public static GradeLotSettings Of(string grade, double quantity) => new GradeLotSettings { Grade = grade, Quantity = quantity };
    }

    /// <summary>A consumable of a unit: what it uses per unit it takes in (<c>consumption[i].name / perUnit</c>).</summary>
    [Serializable]
    public sealed class ConsumableSettings : SettingsGroup
    {
        /// <summary>Its name (the statistic <c>consumed:&lt;name&gt;</c>).</summary>
        [Setting(Role = R.Structural)] public string Name;
        /// <summary>What the unit uses of it per unit of quantity it takes in.</summary>
        [Setting("Consumption: per unit in", Min = 0)] public double PerUnit;

        /// <summary>A consumable of the given name and dose.</summary>
        public static ConsumableSettings Of(string name, double perUnit) => new ConsumableSettings { Name = name, PerUnit = perUnit };
    }

    /// <summary>The settings of a <see cref="FlowSink"/>.</summary>
    [Serializable, SettingGroupsOf(SettingGroups.None)]
    public sealed class FlowSinkSettings : FlowSettings
    {
        /// <summary>The most it takes per time unit.</summary>
        [Setting("Max rate", Units = "quantity / time", Min = 0)] public double MaxRate = 1;
    }

    /// <summary>The settings of a <see cref="Tank"/>.</summary>
    [Serializable, SettingGroupsOf(SettingGroups.None)]
    public sealed class TankSettings : FlowSettings
    {
        /// <summary>Capacity, in the tank's unit.</summary>
        [Setting("Capacity", Min = 0)] public double Capacity = 1;
        /// <summary>Network quantity per unit of capacity.</summary>
        [Setting("Quantity per unit of capacity", Min = 0)] public double UnitFactor = 1;
        /// <summary>Level at the start, in the tank's unit.</summary>
        [Setting("Initial level", Min = 0)] public double InitialLevel;
        /// <summary>Most inflow per time unit (0 = no limit).</summary>
        [Setting("Max inflow (0 = no limit)", Units = "quantity / time", Min = 0)] public double MaxIn;
        /// <summary>Most outflow per time unit (0 = no limit).</summary>
        [Setting("Max outflow (0 = no limit)", Units = "quantity / time", Min = 0)] public double MaxOut;
        /// <summary>Named level thresholds (the signal LevelReached), each a band: rising level above falling level.</summary>
        public List<LevelThresholdSettings> Thresholds;
        /// <summary>How it keeps grades: mixed (agitated) or first in, first out (plug flow).</summary>
        [Setting(Logic = L.None)] public Holding Holding = Holding.Mixed;
        /// <summary>The grade of its initial level (empty: the grade of the first material in).</summary>
        [Setting(Role = R.Structural)] public string InitialGrade = "";
        /// <summary>Mixed: the most share of other grades its outlet may carry and stay on spec.</summary>
        [Setting("Grade tolerance", Min = 0, Max = 0.5)] public double GradeTolerance = 0.01;
    }

    /// <summary>A named level threshold of a tank, in the tank's unit: LevelReached rising at <see cref="Rising"/>, then
    /// falling at <see cref="Falling"/> (below it).</summary>
    [Serializable]
    public sealed class LevelThresholdSettings : SettingsGroup
    {
        /// <summary>Its name (<c>signal.threshold</c>).</summary>
        [Setting(Role = R.Structural)] public string Name;
        /// <summary>The level of its rising signal.</summary>
        [Setting("Threshold: rising level", Min = 0)] public double Rising;
        /// <summary>The level of its falling signal (below the rising one: the hysteresis band).</summary>
        [Setting("Threshold: falling level", Min = 0)] public double Falling;

        /// <summary>A threshold of the given levels.</summary>
        public static LevelThresholdSettings Of(string name, double rising, double falling)
            => new LevelThresholdSettings { Name = name, Rising = rising, Falling = falling };
    }

    /// <summary>The settings of a <see cref="FlowStation"/>.</summary>
    [Serializable, SettingGroupsOf(SettingGroups.None)]
    public sealed class FlowStationSettings : FlowSettings
    {
        /// <summary>The most it takes in per time unit.</summary>
        [Setting("Max rate", Units = "quantity / time", Min = 0)] public double MaxRate = 1;
        /// <summary>Out / in.</summary>
        [Setting("Yield", Min = 0)] public double Yield = 1;
        /// <summary>What it holds when running.</summary>
        [Setting("Hold-up", Min = 0)] public double HoldUp;
        /// <summary>The share of its output that leaves by its second output.</summary>
        [Setting("Second output share", Min = 0, Max = 1)] public double SecondFraction;
        /// <summary>Passes its flow unchanged and unlimited (a reaction's Bypass switches it during the run).</summary>
        [Setting("Bypassed")] public bool Bypass;
        /// <summary>What it consumes per unit it takes in.</summary>
        public List<ConsumableSettings> Consumption;
    }

    /// <summary>The settings of a <see cref="FlowSplit"/>.</summary>
    [Serializable, SettingGroupsOf(SettingGroups.None)]
    public sealed class FlowSplitSettings : FlowSettings
    {
        /// <summary>Fixed fractions, or in priority order.</summary>
        [Setting(Logic = L.None)] public SplitMode Mode = SplitMode.Fractions;
        /// <summary>The share of each output (Fractions), in output order (absent = equal shares).</summary>
        [Setting("Fractions", Min = 0, Logic = L.None)] public double[] Fractions;
    }

    /// <summary>The settings of a <see cref="FlowMerge"/>.</summary>
    [Serializable, SettingGroupsOf(SettingGroups.None)]
    public sealed class FlowMergeSettings : FlowSettings
    {
        /// <summary>Free, by ratio or by priority.</summary>
        [Setting(Logic = L.None)] public MergeMode Mode = MergeMode.Free;
        /// <summary>The proportion of each input (Ratio), in the order its inputs appear in the model (absent = equal).</summary>
        [Setting("Ratios", Min = 0, Logic = L.None)] public double[] Ratios;
        /// <summary>The grade of what it makes (empty: the blend of its inputs).</summary>
        [Setting(Role = R.Structural)] public string Grade = "";
        /// <summary>Without a grade of its own: the most share of other grades its outlet may carry and stay on spec.</summary>
        [Setting("Grade tolerance", Min = 0, Max = 0.5)] public double GradeTolerance = 0.01;
    }

    /// <summary>The settings of a <see cref="Discharge"/> (items become flow).</summary>
    [Serializable, SettingGroupsOf(SettingGroups.None)]
    public sealed class DischargeSettings : FlowSettings
    {
        /// <summary>The item label that carries the quantity.</summary>
        [Setting(Role = R.Structural)] public string QuantityLabel = "quantity";
        /// <summary>The quantity of an item without the label (0 = the label is required).</summary>
        [Setting("Default quantity (0 = the label is required)", Min = 0)] public double Quantity;
        /// <summary>At its rate, or at once into the tank downstream.</summary>
        [Setting(Logic = L.None)] public DischargeMode Mode = DischargeMode.AtRate;
        /// <summary>At rate: the most it pours per time unit.</summary>
        [Setting("Discharge rate", Units = "quantity / time", Min = 0)] public double DischargeRate = 1;
        /// <summary>The item text label of the grade it pours (empty: no grade).</summary>
        [Setting(Role = R.Structural)] public string GradeLabel = "";
    }

    /// <summary>The settings of a <see cref="FlowBatcher"/> (flow becomes items).</summary>
    [Serializable, SettingGroupsOf(SettingGroups.None)]
    public sealed class FlowBatcherSettings : FlowSettings
    {
        /// <summary>The quantity of one item.</summary>
        [Setting("Batch size", Min = 0)] public double BatchSize = 1;
        /// <summary>The most it takes in per time unit.</summary>
        [Setting("Max rate", Units = "quantity / time", Min = 0)] public double MaxRate = 1;
        /// <summary>The label its items carry their quantity in.</summary>
        [Setting(Role = R.Structural)] public string QuantityLabel = "quantity";
        /// <summary>The name of its items.</summary>
        [Setting(Role = R.Structural)] public string ItemName = "Batch";
        /// <summary>The item text label its items carry their grade in (a graded network; empty: none).</summary>
        [Setting(Role = R.Structural)] public string GradeLabel = "grade";
    }

    /// <summary>The settings of a <see cref="FlowFiller"/> (flow fills items).</summary>
    [Serializable, SettingGroupsOf(SettingGroups.None)]
    public sealed class FlowFillerSettings : FlowSettings
    {
        /// <summary>The most it fills per time unit.</summary>
        [Setting("Fill rate", Units = "quantity / time", Min = 0)] public double FillRate = 1;
        /// <summary>The item label of its capacity.</summary>
        [Setting(Role = R.Structural)] public string CapacityLabel = "capacity";
        /// <summary>The capacity of an item without the label (0 = the label is required).</summary>
        [Setting("Default fill quantity (0 = the label is required)", Min = 0)] public double FillQuantity;
        /// <summary>The label of the quantity an item holds.</summary>
        [Setting(Role = R.Structural)] public string QuantityLabel = "quantity";
        /// <summary>The item text label of its grade (a graded network; empty: none).</summary>
        [Setting(Role = R.Structural)] public string GradeLabel = "grade";
    }

    // ── handlers ─────────────────────────────────────────────────────

    /// <summary>The build of a flow element type: its element from its settings, then its flow outputs wired to the
    /// elements they name.</summary>
    public abstract class FlowHandler<TSettings> : ElementHandlerBase where TSettings : FlowSettings
    {
        public override Element Build(ElementConfig config, SimClock clock, IVElement vElement)
        {
            var s = config.SettingsAs<TSettings>() ?? (TSettings)ElementSettings.For(TypeName);
            var e = Make(s, config.Name, clock, vElement);
            if (!(s.GroupCapacity >= 0)) throw new FormatException($"'{config.Name}': the max rate of its shared capacity must be ≥ 0.");
            if (!(s.GroupUse > 0) || double.IsInfinity(s.GroupUse)) throw new FormatException($"'{config.Name}': the use of its shared capacity per unit of its flow must be > 0.");
            e.Priority = s.Priority;
            e.CapacityGroup = Text(s.CapacityGroup);
            e.GroupCapacity = s.GroupCapacity;
            e.GroupUse = s.GroupUse;
            return e;
        }

        /// <summary>The element of these settings.</summary>
        protected abstract FlowElement Make(TSettings s, string name, SimClock clock, IVElement view);

        public override void Wire(Element element, ElementConfig config, IReadOnlyDictionary<string, Element> created)
        {
            var from = (FlowElement)element;
            var outputs = config.SettingsAs<TSettings>()?.Outputs;
            if (outputs == null) return;
            foreach (string id in outputs)
            {
                if (!created.TryGetValue(id, out var target))
                    throw new FormatException($"'{config.Name}': its flow output '{id}' is not an element of the model.");
                if (!(target is FlowElement to))
                    throw new FormatException($"'{config.Name}': its flow output '{id}' is not a flow element (items and flow meet only through a hybrid element).");
                from.Network.Connect(from, to);
            }
        }

        protected static double Positive(double value, string what, string name)
        {
            if (!(value > 0)) throw new FormatException($"'{name}': {what} must be > 0.");
            return value;
        }

        protected static double Tolerance(double value, string name)
        {
            if (!(value >= 0 && value <= 0.5)) throw new FormatException($"'{name}': the grade tolerance must be from 0 to 0.5 (a share of other grades).");
            return value;
        }

        protected static string Text(string value) => value?.Trim() ?? "";
    }

    public sealed class FlowSourceHandler : FlowHandler<FlowSourceSettings>
    {
        public override string TypeName => "FlowSource";
        protected override FlowElement Make(FlowSourceSettings s, string name, SimClock clock, IVElement view)
        {
            var source = new FlowSource(name, clock, view) { MaxRate = Positive(s.MaxRate, "the max rate", name), Quantity = Math.Max(0, s.Quantity), Grade = Text(s.Grade) };
            foreach (var lot in s.Campaign ?? new List<GradeLotSettings>())
            {
                if (lot == null) continue;
                if (string.IsNullOrWhiteSpace(lot.Grade)) throw new FormatException($"'{name}': a lot of its campaign needs a grade.");
                source.Campaign.Add(new GradeLot(lot.Grade.Trim(), Positive(lot.Quantity, $"the quantity of its campaign's lot '{lot.Grade.Trim()}'", name)));
            }
            return source;
        }
    }

    public sealed class FlowSinkHandler : FlowHandler<FlowSinkSettings>
    {
        public override string TypeName => "FlowSink";
        protected override FlowElement Make(FlowSinkSettings s, string name, SimClock clock, IVElement view)
            => new FlowSink(name, clock, view) { MaxRate = Positive(s.MaxRate, "the max rate", name) };
    }

    public sealed class TankHandler : FlowHandler<TankSettings>
    {
        public override string TypeName => "Tank";
        protected override FlowElement Make(TankSettings s, string name, SimClock clock, IVElement view)
        {
            if (s.InitialLevel > s.Capacity) throw new FormatException($"'{name}': the initial level {s.InitialLevel} is above the capacity {s.Capacity}.");
            var tank = new Tank(name, clock, view)
            {
                Capacity = Positive(s.Capacity, "the capacity", name), UnitFactor = Positive(s.UnitFactor, "the quantity per unit", name),
                InitialLevel = Math.Max(0, s.InitialLevel), MaxIn = s.MaxIn, MaxOut = s.MaxOut,
                Holding = s.Holding, InitialGrade = Text(s.InitialGrade), GradeTolerance = Tolerance(s.GradeTolerance, name),
            };
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var th in s.Thresholds ?? new List<LevelThresholdSettings>())
            {
                if (th == null) continue;
                string id = th.Name?.Trim();
                if (string.IsNullOrEmpty(id)) throw new FormatException($"'{name}': a level threshold needs a name.");
                if (!names.Add(id)) throw new FormatException($"'{name}': two level thresholds are named '{id}'.");
                if (!(th.Falling < th.Rising) || th.Falling < 0 || th.Rising > s.Capacity)
                    throw new FormatException($"'{name}': the threshold '{id}' needs its falling level ({th.Falling}) below its rising level ({th.Rising}), " +
                                              $"both from 0 to the capacity {s.Capacity} (the band keeps a level hovering at it from signalling for ever).");
                tank.Thresholds.Add(new LevelThreshold(id, th.Rising, th.Falling));
            }
            return tank;
        }
    }

    public sealed class FlowStationHandler : FlowHandler<FlowStationSettings>
    {
        public override string TypeName => "FlowStation";
        protected override FlowElement Make(FlowStationSettings s, string name, SimClock clock, IVElement view)
        {
            if (s.SecondFraction < 0 || s.SecondFraction > 1) throw new FormatException($"'{name}': the second output share must be between 0 and 1.");
            var station = new FlowStation(name, clock, view)
            {
                MaxRate = Positive(s.MaxRate, "the max rate", name), Yield = Positive(s.Yield, "the yield", name),
                HoldUp = Math.Max(0, s.HoldUp), SecondFraction = s.SecondFraction, Bypass = s.Bypass,
            };
            if (s.Yield > 1 + 1e-9)
                clock.Context.Warn($"[SimuLean] '{name}': its yield {s.Yield.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} gives out more than it takes in. " +
                                   "A yield is a share (0.95 for a loss of 5 %); feed what the station adds, such as water, to it as another input.");
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in s.Consumption ?? new List<ConsumableSettings>())
            {
                if (c == null) continue;
                string id = c.Name?.Trim();
                if (string.IsNullOrEmpty(id)) throw new FormatException($"'{name}': a consumable needs a name.");
                if (!names.Add(id)) throw new FormatException($"'{name}': two consumables are named '{id}'.");
                if (!(c.PerUnit >= 0)) throw new FormatException($"'{name}': the consumption of '{id}' per unit must be ≥ 0.");
                station.Consumption.Add(new Consumable(id, c.PerUnit));
            }
            return station;
        }
    }

    public sealed class FlowSplitHandler : FlowHandler<FlowSplitSettings>
    {
        public override string TypeName => "FlowSplit";
        protected override FlowElement Make(FlowSplitSettings s, string name, SimClock clock, IVElement view)
        {
            if (s.Fractions != null && (Array.Exists(s.Fractions, f => f < 0) || Array.TrueForAll(s.Fractions, f => f <= 0)))
                throw new FormatException($"'{name}': the fractions must be ≥ 0 and not all 0.");
            return new FlowSplit(name, clock, view) { Mode = s.Mode, Fractions = s.Fractions };
        }
    }

    public sealed class FlowMergeHandler : FlowHandler<FlowMergeSettings>
    {
        public override string TypeName => "FlowMerge";
        protected override FlowElement Make(FlowMergeSettings s, string name, SimClock clock, IVElement view)
        {
            if (s.Ratios != null && (Array.Exists(s.Ratios, r => r < 0) || Array.TrueForAll(s.Ratios, r => r <= 0)))
                throw new FormatException($"'{name}': the ratios must be ≥ 0 and not all 0.");
            return new FlowMerge(name, clock, view) { Mode = s.Mode, Ratios = s.Ratios, Grade = Text(s.Grade), GradeTolerance = Tolerance(s.GradeTolerance, name) };
        }
    }

    public sealed class DischargeHandler : FlowHandler<DischargeSettings>
    {
        public override string TypeName => "Discharge";
        protected override FlowElement Make(DischargeSettings s, string name, SimClock clock, IVElement view)
        {
            if (string.IsNullOrWhiteSpace(s.QuantityLabel)) throw new FormatException($"'{name}': give the quantity label.");
            return new Discharge(name, clock, view)
            {
                QuantityLabel = s.QuantityLabel.Trim(), Quantity = Math.Max(0, s.Quantity), Mode = s.Mode,
                DischargeRate = s.Mode == DischargeMode.AtRate ? Positive(s.DischargeRate, "the discharge rate", name) : s.DischargeRate,
                GradeLabel = Text(s.GradeLabel),
            };
        }
    }

    public sealed class FlowBatcherHandler : FlowHandler<FlowBatcherSettings>
    {
        public override string TypeName => "FlowBatcher";
        protected override FlowElement Make(FlowBatcherSettings s, string name, SimClock clock, IVElement view)
        {
            if (string.IsNullOrWhiteSpace(s.QuantityLabel)) throw new FormatException($"'{name}': give the quantity label.");
            return new FlowBatcher(name, clock, view)
            {
                BatchSize = Positive(s.BatchSize, "the batch size", name), MaxRate = Positive(s.MaxRate, "the max rate", name),
                QuantityLabel = s.QuantityLabel.Trim(), ItemName = string.IsNullOrWhiteSpace(s.ItemName) ? "Batch" : s.ItemName.Trim(),
                GradeLabel = Text(s.GradeLabel),
            };
        }
    }

    public sealed class FlowFillerHandler : FlowHandler<FlowFillerSettings>
    {
        public override string TypeName => "FlowFiller";
        protected override FlowElement Make(FlowFillerSettings s, string name, SimClock clock, IVElement view)
        {
            if (string.IsNullOrWhiteSpace(s.QuantityLabel) || string.IsNullOrWhiteSpace(s.CapacityLabel))
                throw new FormatException($"'{name}': give the quantity and capacity labels.");
            return new FlowFiller(name, clock, view)
            {
                FillRate = Positive(s.FillRate, "the fill rate", name), FillQuantity = Math.Max(0, s.FillQuantity),
                CapacityLabel = s.CapacityLabel.Trim(), QuantityLabel = s.QuantityLabel.Trim(), GradeLabel = Text(s.GradeLabel),
            };
        }
    }

    // ── the module ───────────────────────────────────────────────────

    /// <summary>
    /// The <i>Continuous</i> module: material that flows (liquids, suspensions, bulk solids) through tanks and continuous
    /// units, next to the items (<c>docs/continuous-library-design.md</c>). Registered by discovery
    /// (<see cref="EngineModule"/>); in Unity its own assembly, outside it compiled with the engine.
    /// </summary>
    public sealed class ContinuousModule : EngineModule
    {
        public override string Name => "Continuous";

        public override IEnumerable<IElementHandler> Handlers()
        {
            yield return new FlowSourceHandler();
            yield return new FlowSinkHandler();
            yield return new TankHandler();
            yield return new FlowStationHandler();
            yield return new FlowSplitHandler();
            yield return new FlowMergeHandler();
            yield return new DischargeHandler();
            yield return new FlowBatcherHandler();
            yield return new FlowFillerHandler();
        }

        public override IEnumerable<KeyValuePair<string, Type>> SettingsTypes()
        {
            yield return Pair("FlowSource", typeof(FlowSourceSettings));
            yield return Pair("FlowSink", typeof(FlowSinkSettings));
            yield return Pair("Tank", typeof(TankSettings));
            yield return Pair("FlowStation", typeof(FlowStationSettings));
            yield return Pair("FlowSplit", typeof(FlowSplitSettings));
            yield return Pair("FlowMerge", typeof(FlowMergeSettings));
            yield return Pair("Discharge", typeof(DischargeSettings));
            yield return Pair("FlowBatcher", typeof(FlowBatcherSettings));
            yield return Pair("FlowFiller", typeof(FlowFillerSettings));
        }

        public override IEnumerable<string> Statistics() => FlowMetrics.All;

        public override IEnumerable<KeyValuePair<string, SimulationConfig>> ReferenceModels()
        {
            yield return new KeyValuePair<string, SimulationConfig>("continuous_dairy", ContinuousReferenceModels.Dairy());
            yield return new KeyValuePair<string, SimulationConfig>("continuous_split_merge", ContinuousReferenceModels.SplitMerge());
            yield return new KeyValuePair<string, SimulationConfig>("continuous_batch_line", ContinuousReferenceModels.BatchLine());
            yield return new KeyValuePair<string, SimulationConfig>("continuous_grades", ContinuousReferenceModels.Grades());
            yield return new KeyValuePair<string, SimulationConfig>("continuous_recycle", ContinuousReferenceModels.Recycle());
        }

        private static KeyValuePair<string, Type> Pair(string type, Type settings) => new KeyValuePair<string, Type>(type, settings);
    }

    /// <summary>The reference models of the module (generic, invented figures).</summary>
    public static class ContinuousReferenceModels
    {
        /// <summary>
        /// A generic dairy over three days (hours, litres): a milk supply of 22 000 L/h into a raw-milk silo (120 000 L,
        /// half full), a pasteuriser of 20 000 L/h holding 2 000 L (yield 0.995) cleaned in place every 8 h for 1.5 h —
        /// drained first —, a 40 000 L buffer and two fillers of 9 000 L/h fed in priority order. The silo fills and holds
        /// the supply back; the fillers are the bottleneck.
        /// </summary>
        public static SimulationConfig Dairy()
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 3001, MaxSimulationTime = 72 };
            Add(c, "milk_supply", "FlowSource", ("maxRate", 22000.0)).Set("outputs", new List<string> { "raw_silo" });
            Add(c, "raw_silo", "Tank", ("capacity", 120000.0), ("initialLevel", 60000.0)).Set("outputs", new List<string> { "pasteuriser" });
            Add(c, "pasteuriser", "FlowStation", ("maxRate", 20000.0), ("holdUp", 2000.0), ("yield", 0.995)).Set("outputs", new List<string> { "buffer" });
            Add(c, "buffer", "Tank", ("capacity", 40000.0)).Set("outputs", new List<string> { "fillers" });
            var split = Add(c, "fillers", "FlowSplit");
            split.Set("mode", "Priority");
            split.Set("outputs", new List<string> { "filler_1", "filler_2" });
            Add(c, "filler_1", "FlowSink", ("maxRate", 9000.0));
            Add(c, "filler_2", "FlowSink", ("maxRate", 9000.0));
            var cip = new DowntimeConfig("cip", "Periodic", "pasteuriser");
            cip.Set("periodicFirst", 8.0);
            cip.Set("periodicPeriod", 8.0);
            cip.Set("periodicDuration", 1.5);
            cip.Set("mode", "AfterCurrent");
            c.Downtimes.Add(cip);
            return c;
        }

        /// <summary>
        /// A split and a merge over 60 time units: a source of 10 split 40 / 60 to two units (5 and 8; the second sends 10 %
        /// of its output to rejects), merged freely into a tank (30) that feeds a sink of 6 stopped every 10 for 3; beside it
        /// a finite source (50) feeds a full tank (20) drained by a sink of 4, which runs empty.
        /// </summary>
        public static SimulationConfig SplitMerge()
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 3002, MaxSimulationTime = 60 };
            Add(c, "src", "FlowSource", ("maxRate", 10.0)).Set("outputs", new List<string> { "split" });
            var split = Add(c, "split", "FlowSplit");
            split.Set("fractions", new[] { 0.4, 0.6 });
            split.Set("outputs", new List<string> { "unit_a", "unit_b" });
            Add(c, "unit_a", "FlowStation", ("maxRate", 5.0)).Set("outputs", new List<string> { "merge" });
            Add(c, "unit_b", "FlowStation", ("maxRate", 8.0), ("secondFraction", 0.1)).Set("outputs", new List<string> { "merge", "rejects" });
            Add(c, "rejects", "FlowSink", ("maxRate", 100.0));
            Add(c, "merge", "FlowMerge").Set("outputs", new List<string> { "store" });
            Add(c, "store", "Tank", ("capacity", 30.0)).Set("outputs", new List<string> { "out" });
            Add(c, "out", "FlowSink", ("maxRate", 6.0));
            var stop = new DowntimeConfig("stop_out", "Periodic", "out");
            stop.Set("periodicFirst", 10.0);
            stop.Set("periodicPeriod", 10.0);
            stop.Set("periodicDuration", 3.0);
            c.Downtimes.Add(stop);
            Add(c, "reservoir", "FlowSource", ("maxRate", 3.0), ("quantity", 50.0)).Set("outputs", new List<string> { "day_tank" });
            Add(c, "day_tank", "Tank", ("capacity", 20.0), ("initialLevel", 20.0)).Set("outputs", new List<string> { "draw" });
            Add(c, "draw", "FlowSink", ("maxRate", 4.0));
            return c;
        }

        /// <summary>
        /// Batches into a continuous line over ten days (hours, tonnes), with invented figures: chip loads of 40 t every 1.6 h
        /// wait in a pile (5) for two batch digesters (a 3 h cook); each cooked batch is blown (<c>Discharge</c>, 80 t/h) into
        /// a blow tank (200 t, 60 at the start) only when it has room for the whole batch, the empty digester charge leaving to
        /// a sink. A washer (24 t/h, 10 t hold-up, yield 0.97) runs faster (30 t/h) while the blow tank is high — a level band
        /// of two reactions on its <c>high</c> threshold (rising at 160, falling at 120) — and feeds a paper machine (20 t/h)
        /// first, the rest to a baler (<c>FlowBatcher</c>, bales of 2 t, 10 t/h) whose bales go to a store. The machine stops
        /// 4 h a day: the baler cannot take all, the blow tank fills and the digesters wait to blow.
        /// </summary>
        public static SimulationConfig BatchLine()
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 3003, MaxSimulationTime = 240 };
            var chips = Item(c, "chips", "Source");
            chips.Set("mode", "InterArrival");
            chips.Set("interArrivalDistribution.strategyType", "Constant");
            chips.Set("interArrivalDistribution.constantValue", 1.6);
            chips.Set("createLabels", new List<string> { "quantity = 40" });
            Item(c, "chip_pile", "Queue").Set("capacity", 5);
            var digesters = Item(c, "digesters", "MultiServer");
            digesters.Set("capacity", 2);
            digesters.Set("delayStrategy.strategyType", "Constant");
            digesters.Set("delayStrategy.constantValue", 3.0);
            Add(c, "blow", "Discharge", ("dischargeRate", 80.0)).Set("outputs", new List<string> { "blow_tank" });
            Item(c, "empties", "Sink");
            var blowTank = Add(c, "blow_tank", "Tank", ("capacity", 200.0), ("initialLevel", 60.0));
            blowTank.Set("outputs", new List<string> { "washer" });
            blowTank.Set("thresholds", new List<LevelThresholdSettings> { LevelThresholdSettings.Of("high", 160, 120) });
            Add(c, "washer", "FlowStation", ("maxRate", 24.0), ("holdUp", 10.0), ("yield", 0.97)).Set("outputs", new List<string> { "stock_split" });
            var split = Add(c, "stock_split", "FlowSplit");
            split.Set("mode", "Priority");
            split.Set("outputs", new List<string> { "paper_machine", "baler" });
            Add(c, "paper_machine", "FlowSink", ("maxRate", 20.0));
            Add(c, "baler", "FlowBatcher", ("batchSize", 2.0), ("maxRate", 10.0)).Set("itemName", "Bale");
            Item(c, "bale_store", "Sink");
            foreach (var (from, to) in new[] { ("chips", "chip_pile"), ("chip_pile", "digesters"), ("digesters", "blow"), ("blow", "empties"), ("baler", "bale_store") })
                c.Connections.Add(new ConnectionConfig(from, to, "General"));
            var stop = new DowntimeConfig("machine_stop", "Periodic", "paper_machine");
            stop.Set("periodicFirst", 20.0);
            stop.Set("periodicPeriod", 24.0);
            stop.Set("periodicDuration", 4.0);
            c.Downtimes.Add(stop);
            var fast = new ReactionConfig("washer_fast", "blow_tank");
            fast.Set("signal", "LevelReached");
            fast.Set("condition", "signal.threshold == 'high' && signal.rising == 1");
            fast.AddAction("SetRate", target: "washer", value: 30.0);
            c.Reactions.Add(fast);
            var normal = new ReactionConfig("washer_normal", "blow_tank");
            normal.Set("signal", "LevelReached");
            normal.Set("condition", "signal.threshold == 'high' && signal.rising == 0");
            normal.AddAction("SetRate", target: "washer", value: 24.0);
            c.Reactions.Add(normal);
            return c;
        }

        /// <summary>
        /// Grades and consumption over two days (hours, litres), with invented figures: a supply of 6 000 L/h runs a campaign
        /// of 30 000 L of whole milk then 20 000 L of skimmed, over and over, through a pasteuriser (6 000 L/h, 1 000 L hold-up
        /// in plug flow, 0.2 kg of steam and 0.01 kWh per litre) into an agitated mixing tank (4 000 L, half full of whole
        /// milk at the start, pumped out at up to 6 000 L/h, 1 % grade tolerance) — each change-over at a constant level makes
        /// off-spec milk at its outlet for (V / q)·ln((1 − tol) / tol) — and a plug-flow buffer (20 000 L) to a filler of
        /// 1 000 L containers at 5 000 L/h, which fills the buffer and then sets the pace; beside it,
        /// totes of cream (labelled <c>grade</c>) poured into a tank by a <c>Discharge</c> and recombined with skimmed milk by
        /// a ratio merge that makes a grade of its own (<c>standardised</c>), batched into drums.
        /// </summary>
        public static SimulationConfig Grades()
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 3004, MaxSimulationTime = 48 };
            var supply = Add(c, "milk_supply", "FlowSource", ("maxRate", 6000.0));
            supply.Set("campaign", new List<GradeLotSettings> { GradeLotSettings.Of("whole", 30000), GradeLotSettings.Of("skimmed", 20000) });
            supply.Set("outputs", new List<string> { "pasteuriser" });
            var past = Add(c, "pasteuriser", "FlowStation", ("maxRate", 6000.0), ("holdUp", 1000.0));
            past.Set("consumption", new List<ConsumableSettings> { ConsumableSettings.Of("steam", 0.2), ConsumableSettings.Of("energy", 0.01) });
            past.Set("outputs", new List<string> { "mix_tank" });
            var mix = Add(c, "mix_tank", "Tank", ("capacity", 4000.0), ("initialLevel", 2000.0), ("maxOut", 6000.0));
            mix.Set("initialGrade", "whole");
            mix.Set("outputs", new List<string> { "buffer" });
            var buffer = Add(c, "buffer", "Tank", ("capacity", 20000.0));
            buffer.Set("holding", "Fifo");
            buffer.Set("outputs", new List<string> { "filler" });
            Add(c, "filler", "FlowFiller", ("fillRate", 5000.0), ("fillQuantity", 1000.0));
            var containers = Item(c, "containers", "Source");
            containers.Set("mode", "InterArrival");
            containers.Set("interArrivalDistribution.strategyType", "Constant");
            containers.Set("interArrivalDistribution.constantValue", 0.1);
            Item(c, "container_queue", "Queue").Set("capacity", 4);
            Item(c, "filled", "Sink");
            var totes = Item(c, "cream_totes", "Source");
            totes.Set("mode", "InterArrival");
            totes.Set("interArrivalDistribution.strategyType", "Constant");
            totes.Set("interArrivalDistribution.constantValue", 2.0);
            totes.Set("createLabels", new List<string> { "quantity = 1000", "grade = 'cream'" });
            Item(c, "tote_queue", "Queue").Set("capacity", 3);
            var pour = Add(c, "tote_pour", "Discharge", ("dischargeRate", 2000.0));
            pour.Set("gradeLabel", "grade");
            pour.Set("outputs", new List<string> { "cream_tank" });
            Item(c, "empty_totes", "Sink");
            var cream = Add(c, "cream_tank", "Tank", ("capacity", 3000.0));
            cream.Set("initialGrade", "cream");   // names the grade the totes bring, so it can be read before the run
            cream.Set("outputs", new List<string> { "recombine" });
            Add(c, "skim_supply", "FlowSource", ("maxRate", 2000.0)).Set("grade", "skimmed");
            c.Elements[c.Elements.Count - 1].Set("outputs", new List<string> { "recombine" });
            var merge = Add(c, "recombine", "FlowMerge");
            merge.Set("mode", "Ratio");
            merge.Set("ratios", new[] { 1.0, 3.0 });
            merge.Set("grade", "standardised");
            merge.Set("outputs", new List<string> { "drummer" });
            Add(c, "drummer", "FlowBatcher", ("batchSize", 200.0), ("maxRate", 2000.0)).Set("itemName", "Drum");
            Item(c, "drums", "Sink");
            foreach (var (from, to) in new[] { ("containers", "container_queue"), ("container_queue", "filler"), ("filler", "filled"),
                                               ("cream_totes", "tote_queue"), ("tote_queue", "tote_pour"), ("tote_pour", "empty_totes"), ("drummer", "drums") })
                c.Connections.Add(new ConnectionConfig(from, to, "General"));
            return c;
        }

        /// <summary>
        /// Recycles, a shared capacity and priorities over two days (hours, tonnes), with invented figures — solved by the
        /// linear programme. A screening loop: a feed of 30 t/h running a campaign of 500 t of grade A then 500 t of B joins
        /// the accepts of a secondary screen in a free merge into an agitated feed tank (120 t, 40 at the start, pumped out at
        /// up to 45 t/h, on spec at 5 % of another grade); a primary screen (45 t/h) sends 25 % of it as rejects to the secondary screen (15 t/h), which
        /// returns 60 % of them to the feed and rejects the rest; the primary's accepts go to a plug-flow stock tank (60 t)
        /// before a machine of 22 t/h stopped 2 h every 12 h — once the stock is full the machine sets the pace, the loop
        /// carries more than leaves and the feed tank rises. While the feed tank is high (a band at 100 / 80 t) the feed is cut to
        /// 20 t/h by two reactions. Beside it, two whey streams of 18 t/h feed two evaporators of 20 t/h that share one steam
        /// supply of 30 t/h (<c>capacityGroup</c>); the first has priority, so the second takes what steam is left — all of
        /// it while the first is cleaned 4 h every 16 h.
        /// </summary>
        public static SimulationConfig Recycle()
        {
            var c = new SimulationConfig { UseFixedSeed = true, Seed = 3005, MaxSimulationTime = 48 };
            var feed = Add(c, "feed", "FlowSource", ("maxRate", 30.0));
            feed.Set("campaign", new List<GradeLotSettings> { GradeLotSettings.Of("A", 500), GradeLotSettings.Of("B", 500) });
            feed.Set("outputs", new List<string> { "feed_merge" });
            Add(c, "feed_merge", "FlowMerge").Set("outputs", new List<string> { "feed_tank" });
            var tank = Add(c, "feed_tank", "Tank", ("capacity", 120.0), ("initialLevel", 40.0), ("maxOut", 45.0), ("gradeTolerance", 0.05));
            tank.Set("initialGrade", "A");
            tank.Set("thresholds", new List<LevelThresholdSettings> { LevelThresholdSettings.Of("high", 100, 80) });
            tank.Set("outputs", new List<string> { "primary_screen" });
            Add(c, "primary_screen", "FlowStation", ("maxRate", 45.0), ("secondFraction", 0.25)).Set("outputs", new List<string> { "stock_tank", "secondary_screen" });
            Add(c, "secondary_screen", "FlowStation", ("maxRate", 15.0), ("secondFraction", 0.4)).Set("outputs", new List<string> { "feed_merge", "rejects" });
            Add(c, "rejects", "FlowSink", ("maxRate", 20.0));
            var stock = Add(c, "stock_tank", "Tank", ("capacity", 60.0));
            stock.Set("holding", "Fifo");
            stock.Set("outputs", new List<string> { "machine" });
            Add(c, "machine", "FlowSink", ("maxRate", 22.0));
            var stop = new DowntimeConfig("machine_stop", "Periodic", "machine");
            stop.Set("periodicFirst", 12.0);
            stop.Set("periodicPeriod", 12.0);
            stop.Set("periodicDuration", 2.0);
            c.Downtimes.Add(stop);
            var cut = new ReactionConfig("feed_cut", "feed_tank");
            cut.Set("signal", "LevelReached");
            cut.Set("condition", "signal.threshold == 'high' && signal.rising == 1");
            cut.AddAction("SetRate", target: "feed", value: 20.0);
            c.Reactions.Add(cut);
            var full = new ReactionConfig("feed_full", "feed_tank");
            full.Set("signal", "LevelReached");
            full.Set("condition", "signal.threshold == 'high' && signal.rising == 0");
            full.AddAction("SetRate", target: "feed", value: 30.0);
            c.Reactions.Add(full);

            Add(c, "whey_a", "FlowSource", ("maxRate", 18.0)).Set("outputs", new List<string> { "evaporator_a" });
            Add(c, "whey_b", "FlowSource", ("maxRate", 18.0)).Set("outputs", new List<string> { "evaporator_b" });
            var ea = Add(c, "evaporator_a", "FlowStation", ("maxRate", 20.0), ("priority", 1.0), ("groupCapacity", 30.0));
            ea.Set("capacityGroup", "steam");
            ea.Set("outputs", new List<string> { "concentrate_a" });
            var eb = Add(c, "evaporator_b", "FlowStation", ("maxRate", 20.0));
            eb.Set("capacityGroup", "steam");
            eb.Set("outputs", new List<string> { "concentrate_b" });
            Add(c, "concentrate_a", "FlowSink", ("maxRate", 100.0));
            Add(c, "concentrate_b", "FlowSink", ("maxRate", 100.0));
            var clean = new DowntimeConfig("evaporator_clean", "Periodic", "evaporator_a");
            clean.Set("periodicFirst", 16.0);
            clean.Set("periodicPeriod", 16.0);
            clean.Set("periodicDuration", 4.0);
            c.Downtimes.Add(clean);
            return c;
        }

        private static ElementConfig Item(SimulationConfig c, string id, string type)
        {
            var e = new ElementConfig(id, type, id);
            c.Elements.Add(e);
            return e;
        }

        private static ElementConfig Add(SimulationConfig c, string id, string type, params (string key, double value)[] values)
        {
            var e = new ElementConfig(id, type, id);
            foreach (var (key, value) in values) e.Set(key, value);
            c.Elements.Add(e);
            return e;
        }
    }
}
