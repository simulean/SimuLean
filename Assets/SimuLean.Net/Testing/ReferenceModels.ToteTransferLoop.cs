using System.Collections.Generic;
using SimuLean.Serialization;
using SimuLean.Signals;

namespace SimuLean.Testing
{
    public static partial class ReferenceModels
    {
        /// <summary>
        /// A tote loop of conveyor lanes joined by Transfers. Totes (0.6 m, about one every 8 s) labelled <c>dest</c> A (60 %)
        /// or B come in by the infeed and join the loop at the merge <c>Merge</c>, whose loop input goes first (priority, limit
        /// 3); the infeed and the return spur are admitted only while fewer than 4 totes recirculate (<c>origin.name</c> and
        /// a counter two reactions keep on the merge). The loop lane leads to the divert <c>Divert</c>, which routes each tote
        /// as it enters: B totes to the exit lane (shipped), A totes to the station spur while it has room, otherwise through,
        /// round the loop (the recirculation lane, its tally split by <c>dest</c>) and its two corner Transfers, which lift, back
        /// to the merge. The station (a Delay of 3 places) works a tote and sends it back as B by the return spur. A photo-eye
        /// at the spur's head counts the totes held there 8 s or more (a reaction on <c>EyeJammed</c>); the divert fails now and then (MTBF / MTTR).
        /// One hour in seconds.
        /// </summary>
        public static SimulationConfig ToteTransferLoop()
        {
            var c = New(1240, 3600);
            ElementConfig Lane(string id, double length)
            {
                var e = El(id, "LengthLimitedQueue");
                var s = e.SettingsAs<LengthLimitedQueueSettings>();
                s.LaneLengths = new[] { length };
                s.Gap = 0.1; s.DefaultItemLength = 0.6; s.Speed = 0.5; s.MoveUpAtSpeed = true;
                Add(c, e);
                return e;
            }
            ElementConfig Module(string id, double[] inHeadings, double[] outHeadings, double liftTime = Transfer.DefaultLiftTime)
            {
                var e = El(id, "Transfer");
                var s = e.SettingsAs<TransferSettings>();
                s.Speed = 0.5; s.InputHeadings = inHeadings; s.OutputHeadings = outHeadings;
                s.LiftTime = new SamplerSettings { StrategyType = "Constant", ConstantValue = liftTime };
                Add(c, e);
                return e;
            }
            ReactionConfig React(string id, string signal, string source, string target, string name, string value)
            {
                var r = new ReactionConfig(id, source);
                r.Set("signal", signal);
                r.AddAction(name == "dest" ? "SetItemLabel" : "SetElementProperty", target: target, name: name, value: value);
                c.Reactions.Add(r);
                return r;
            }

            var totes = Source("Totes", 8);
            totes.Set("createLabels", new List<string> { "dest = pick(0.6, 'A', 0.4, 'B')" });
            Add(c, totes);
            Lane("Infeed", 3);

            // the merge: loop (through), return spur and infeed (sideways, lift); the loop first, the others under a loop cap
            var merge = Module("Merge", new[] { 0.0, 90.0, -90.0 }, new[] { 0.0 });
            merge.Set("inputStrategy.strategyType", "Condition");
            merge.Set("inputStrategy.condition", "origin.name == 'LoopBack' || (element.loop ?? 0) < 4");
            merge.Set("inputStrategy.priority", new List<string> { "LoopBack" });
            merge.Set("inputStrategy.priorityLimit", 3);
            Lane("Loop", 6);

            // the divert: spur (sideways), exit (sideways), through (recirculation); a tote's route is set as it enters
            var divert = Module("Divert", new[] { 0.0 }, new[] { 90.0, -90.0, 0.0 });
            divert.Set("outputStrategy.strategyType", "Expression");
            divert.Set("outputStrategy.routingExpression", "item.dest == 'B' ? 1 : free('Spur') > 0 ? 0 : 2");

            var spur = Lane("Spur", 2.1);
            spur.Set("sensors", new List<LaneSensorSettings> { LaneSensorSettings.Of("Head", 1.8, 0, 8) });
            var station = El("Station", "Delay");
            station.Set("delayStrategy.strategyType", "Triangular");
            station.Set("delayStrategy.triangularMin", 15.0);
            station.Set("delayStrategy.triangularMode", 20.0);
            station.Set("delayStrategy.triangularMax", 35.0);
            station.Set("capacity", 3);
            Add(c, station);
            Lane("Return", 2.1);

            Lane("Exit", 2);
            Add(c, Sink("Ship"));

            var recirc = Lane("Recirc", 4);
            recirc.Set("tallies", new List<string> { "recirculated = 1" });
            recirc.Set("tallySplit", "dest");
            Module("Corner1", new[] { 0.0 }, new[] { 90.0 }, 0.52);
            Lane("LoopSide", 3);
            Module("Corner2", new[] { 0.0 }, new[] { 90.0 }, 0.52);
            Lane("LoopBack", 4);

            // the merge's inputs in this order: the loop, the return spur, the infeed
            Connect(c, "LoopBack", "Merge");
            Connect(c, "Return", "Merge");
            Connect(c, "Totes", "Infeed"); Connect(c, "Infeed", "Merge");
            Connect(c, "Merge", "Loop"); Connect(c, "Loop", "Divert");
            // the divert's outputs in this order: spur, exit, recirculation
            Connect(c, "Divert", "Spur"); Connect(c, "Divert", "Exit"); Connect(c, "Divert", "Recirc");
            Connect(c, "Spur", "Station"); Connect(c, "Station", "Return");
            Connect(c, "Exit", "Ship");
            Connect(c, "Recirc", "Corner1"); Connect(c, "Corner1", "LoopSide"); Connect(c, "LoopSide", "Corner2"); Connect(c, "Corner2", "LoopBack");

            // the loop counter the merge's admission reads: up as a tote is sent round, down as it rejoins
            React("loop_in", "ItemEntered", "Recirc", "Merge", "loop", "(get('Merge', 'loop') ?? 0) + 1");
            React("loop_out", "ItemExited", "LoopBack", "Merge", "loop", "(get('Merge', 'loop') ?? 0) - 1");
            // a worked tote goes back as B: it leaves by the exit at the divert
            React("worked", "ItemExited", "Station", null, "dest", "'B'");
            // a tote held at the spur's head for 8 s: the station is full
            var jam = React("spur_jam", "EyeJammed", "Spur", "Spur", "jams", "(get('Spur', 'jams') ?? 0) + 1");
            jam.Set("sensor", "Head");

            var fail = new DowntimeConfig("divert_fail", "MtbfMttr", "Divert");
            fail.Set("timeToFailure", "ExponentialMean~600");
            fail.Set("timeToRepair", "ExponentialMean~30");
            c.Downtimes.Add(fail);
            return c;
        }
    }
}
