using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using SimuLean.Serialization;

namespace SimuLean.Planning
{
    /// <summary>What a planner in another program says of itself when it is greeted.</summary>
    public sealed class PlannerHello
    {
        public int Version { get; internal set; }
        public string Name { get; internal set; }
        public string PlannerVersion { get; internal set; }
        /// <summary>What it reads beyond the work that waits.</summary>
        public PlannerReads Reads { get; internal set; }
        /// <summary>Its parameters and their defaults: a number, a yes / no or a text.</summary>
        public List<KeyValuePair<string, object>> Parameters { get; } = new List<KeyValuePair<string, object>>();
    }

    /// <summary>
    /// A planner in another program (<see cref="PlannerProgram"/>), in Python or any language. For the team it is a planner
    /// like any other. The program is greeted once, told when each run starts and ends, and asked one question at a time; the
    /// simulated time stands still meanwhile. The teams of a run that use the same program share one process.
    /// <para>Anything it does wrong (it ends, takes too long, answers what is not a plan) stops the run with an error that
    /// carries the last of its error stream.</para>
    /// <para>A process serves many runs, so what a planner remembers must belong to a run: anything it kept from the one before
    /// would make the results depend on their order. Nobody can check that from here.</para>
    /// </summary>
    public sealed class ExternalPlanner : IFleetPlanner, IPlannerReads, IRunEnd
    {
        private static int runs;

        private readonly List<PropertySettings> parameters;
        private readonly string owner;
        private readonly bool ofAnother;
        private object holder;            // what holds the process: the run, shared by its teams
        private PlannerProcess process;
        private int run;                  // 0 = none under way

        /// <param name="parameters">Values for the parameters the program declares; the others keep their defaults.</param>
        /// <param name="owner">Whose planner it is, for messages.</param>
        /// <param name="ofAnother">The values were written for another planner: those the program does not declare are passed over.</param>
        public ExternalPlanner(PlannerProgram program, IEnumerable<PropertySettings> parameters = null, string owner = null, bool ofAnother = false)
        {
            Program = program ?? throw new ArgumentNullException(nameof(program));
            this.parameters = (parameters ?? Enumerable.Empty<PropertySettings>()).Where(p => p != null).ToList();
            this.owner = owner ?? "planner '" + program.Name + "'";
            this.ofAnother = ofAnother;
        }

        public PlannerProgram Program { get; }
        /// <summary>What the program said of itself (null until a run starts).</summary>
        public PlannerHello Hello { get; private set; }
        public PlannerReads Reads => Hello?.Reads ?? PlannerReads.None;
        /// <summary>The hash of the files it runs (null until a run starts, or when they are not known).</summary>
        public string SourceHash { get; private set; }

        /// <summary>Takes the process for the run of <paramref name="context"/> (null: one without a model) before it starts, waiting at most
        /// <paramref name="patience"/> s while other runs hold them all.</summary>
        internal void Reserve(SimContext context, double patience)
        {
            EndRun();   // the same model started again without having ended
            object of = context ?? (object)this;
            process = PlannerProcesses.Take(of, Program, patience);
            holder = of;
        }

        public void StartRun(PlannerRun r)
        {
            object of = r.Context ?? (object)this;
            if (process == null || run != 0 || !ReferenceEquals(holder, of))
            {
                EndRun();
                process = PlannerProcesses.Take(of, Program);
                holder = of;
            }
            Hello = process.Hello;
            SourceHash = process.SourceHash;
            run = Interlocked.Increment(ref runs);
            try
            {
                string answer = Ask(PlanJson.Write(r, run, Values()), Program.StartSeconds, "the start of the run");
                PlanJson.ReadReady(answer, run);
            }
            catch { Drop(); throw; }
        }

        public FleetPlan Plan(FleetSnapshot snapshot)
        {
            if (process == null || run == 0) throw new InvalidOperationException("it was asked for a plan outside a run");
            try { return PlanJson.ReadPlan(Ask(PlanJson.Write(snapshot, run), Program.AnswerSeconds, "the question"), snapshot.Number, run); }
            catch (FormatException e) { var failed = process.Failed(e.Message); Drop(); throw failed; }
            catch { Drop(); throw; }
        }

        public void EndRun()
        {
            if (process == null) return;
            bool failed = false;
            // what goes wrong now cannot change the run any more: the process just does not serve another
            if (run != 0)
                try { PlanJson.ReadEnded(Ask(PlanJson.EndRun(run), Math.Min(10, Program.AnswerSeconds), "the end of the run"), run); }
                catch (Exception e)
                {
                    failed = true;
                    SimLog.Warning($"[SimuLean] The planner '{Program.Name}' did not say that its run ended, and the next one starts it again: {e.Message}");
                }
            Give(failed);
        }

        private string Ask(string question, double seconds, string what) => PlannerProcesses.Ask(holder, process, question, seconds, what);

        private void Drop() => Give(true);

        private void Give(bool failed)
        {
            PlannerProcesses.Return(holder, process, failed);
            process = null;
            holder = null;
            run = 0;
        }

        // every parameter the program declares, at the value given or its default
        private Dictionary<string, object> Values()
        {
            var values = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var p in Hello.Parameters) values[p.Key] = p.Value;
            foreach (var rec in parameters)
            {
                string n = (rec.Name ?? "").Trim();
                if (!values.TryGetValue(n, out object standard))
                    if (ofAnother) continue;
                    else throw new FormatException($"{owner}: '{Program.Name}' has no parameter '{n}'" +
                                              (values.Count == 0 ? " (it has none)." : $" ({string.Join(", ", values.Keys)}).") + NameSuggestions.DidYouMean(n, values.Keys));
                values[n] = Value(rec, standard, $"{owner}: '{Program.Name}' parameter '{n}'");
            }
            return values;
        }

        private static object Value(PropertySettings rec, object standard, string where)
        {
            string text = (rec.Text ?? "").Trim();
            if (standard is string) return rec.Kind == PropertyValueKind.Number ? rec.Value.ToString("R", CultureInfo.InvariantCulture) : rec.Text ?? "";
            double v = rec.Value;
            if (rec.Kind != PropertyValueKind.Number && !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
            {
                if (!(standard is bool) || !bool.TryParse(text, out bool b)) throw new FormatException($"{where} is a {(standard is bool ? "yes / no" : "number")}, not '{rec.Text}'.");
                return b;
            }
            if (double.IsNaN(v) || double.IsInfinity(v)) throw new FormatException($"{where} is not a finite number.");
            if (!(standard is bool)) return v;
            if (v != 0 && v != 1) throw new FormatException($"{where} is a yes / no (0 or 1), not {v.ToString("R", CultureInfo.InvariantCulture)}.");
            return v == 1;
        }

        /// <summary>Closes the programs kept ready for the next run (they close by themselves after a while) and waits for their
        /// end, at most <paramref name="seconds"/>: what they hold, a licence, is free then for another process.</summary>
        public static void CloseUnused(double seconds = 5) => PlannerProcesses.CloseUnused(seconds);
    }
}
