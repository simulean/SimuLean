// An example engine module, in an assembly of its own (this suite's), that the core does not reference: one element type
// (Pulse, a clock that counts its ticks), its settings, its statistic and a reference model. It proves the seams an
// optional module relies on (EngineModule discovery) with no core edit.
using System;
using System.Collections.Generic;
using SimuLean;
using SimuLean.Serialization;
using SimuLean.Testing;

namespace PulseExample
{
    /// <summary>The settings of a <see cref="Pulse"/>: no shared group (no items flow through it).</summary>
    [Serializable, SettingGroupsOf(SettingGroups.None)]
    public sealed class PulseSettings : ElementSettings
    {
        /// <summary>The time between two ticks.</summary>
        [Setting("Period", Min = 0.001, Units = "time")] public double Period = 10;
        /// <summary>The ticks counted at once.</summary>
        [Setting("Ticks per pulse", Min = 1)] public int Weight = 1;
    }

    /// <summary>A clock that ticks every period and counts its ticks (statistic <c>pulses</c>); it holds no items.</summary>
    public sealed class Pulse : Element, IElementMetrics
    {
        public const string Pulses = "pulses";
        public double Period = 10;
        public int Weight = 1;
        public int Count { get; private set; }

        public Pulse(string name, SimClock clock, IVElement view) : base(name, clock, view) { }

        public override void Start()
        {
            base.Start();
            Count = 0;
            simClock.Schedule(Tick, Period);
        }

        private void Tick()
        {
            Count += Weight;
            simClock.Schedule(Tick, Period);
        }

        public override void ResetStatistics() { base.ResetStatistics(); Count = 0; }
        public void ReportMetrics(Action<string, double> set) => set(Pulses, Count);
        public override int GetQueueLength() => 0;
        public override int GetFreeCapacity() => 0;
        public override bool CheckAvailability(Item theItem) => false;
        public override bool Receive(Item theItem) => false;
        public override bool Unblock() => false;
    }

    public sealed class PulseHandler : ElementHandlerBase
    {
        public override string TypeName => "Pulse";
        public override Element Build(ElementConfig config, SimClock clock, IVElement vElement)
        {
            var s = config.SettingsAs<PulseSettings>();
            if (s.Period <= 0) throw new FormatException($"Pulse '{config.Name}': the period must be > 0.");
            return new Pulse(config.Name, clock, vElement) { Period = s.Period, Weight = s.Weight };
        }
    }

    public sealed class PulseModule : EngineModule
    {
        public override string Name => "Pulse";
        public override IEnumerable<IElementHandler> Handlers() { yield return new PulseHandler(); }
        public override IEnumerable<KeyValuePair<string, Type>> SettingsTypes()
        { yield return new KeyValuePair<string, Type>("Pulse", typeof(PulseSettings)); }
        public override IEnumerable<string> Statistics() { yield return Pulse.Pulses; }
        public override IEnumerable<KeyValuePair<string, SimulationConfig>> ReferenceModels()
        { yield return new KeyValuePair<string, SimulationConfig>(ModelName, Model()); }

        public const string ModelName = "module_pulse";

        /// <summary>The basic line with a pulse every 7 time units, two ticks each, over the line's 2000.</summary>
        public static SimulationConfig Model()
        {
            var c = SimuLean.Testing.ReferenceModels.BasicLine();
            var p = new ElementConfig("pulse", "Pulse", "pulse");
            p.Set("period", 7.0);
            p.Set("weight", 2);
            c.Elements.Add(p);
            return c;
        }
    }
}
