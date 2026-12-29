using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Rules;
using SimuLean.Serialization;

namespace SimuLean.Planning
{
    /// <summary>
    /// The planners written in C#: every class implementing <see cref="IFleetPlanner"/> in the loaded assemblies that reference
    /// the engine, found and given its parameters as the choice rules are (<see cref="ChoiceRules"/>; a public field marked
    /// <see cref="RuleParameterAttribute"/> is a parameter).
    /// </summary>
    public static class FleetPlanners
    {
        private static List<Type> all;
        private static readonly object gate = new object();

        /// <summary>Every planner type, by name.</summary>
        public static IReadOnlyList<Type> All
        {
            get
            {
                lock (gate)
                {
                    if (all == null)
                    {
                        all = AssemblyScan.ConcreteTypes(typeof(IFleetPlanner));
                        all.Remove(typeof(ExternalPlanner));   // what runs a registered program: a program's name chooses it
                    }
                    return all;
                }
            }
        }

        /// <summary>Forgets the registry (an assembly loaded since).</summary>
        public static void Refresh() { lock (gate) all = null; }

        /// <summary>Their type names, sorted.</summary>
        public static string[] Names() => All.Select(t => t.Name).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();

        /// <summary>The planner type named <paramref name="name"/> (its type name, or its full name), or null.</summary>
        public static Type Find(string name)
        {
            name = (name ?? "").Trim();
            var full = All.FirstOrDefault(t => t.FullName == name);
            if (full != null) return full;
            var byName = All.Where(t => t.Name == name).ToList();
            return byName.Count == 1 ? byName[0] : null;
        }

        /// <summary>A new planner <paramref name="name"/> with its parameters set from <paramref name="records"/>: a class, or else
        /// a program registered on this machine (<see cref="PlannerRegistry"/>; <paramref name="registry"/> = its file). What is
        /// wrong with either fails the build naming <paramref name="owner"/>; a <see cref="PlannerException"/> is a fault of the
        /// machine, not of the model.</summary>
        /// <param name="ofAnother">The records were written for another planner: those this one does not have are passed over.</param>
        public static IFleetPlanner Create(string name, IEnumerable<PropertySettings> records, string owner, string registry = null, bool ofAnother = false)
        {
            var t = Find(name);
            if (t == null)
            {
                List<PlannerProgram> programs;
                try { programs = PlannerRegistry.Load(registry); }
                catch (Exception e) { throw new PlannerException($"{owner}, planner '{name}': {e.Message}", name); }
                var program = programs.FirstOrDefault(p => p.Name == (name ?? "").Trim());
                if (program != null)
                {
                    string problem = program.Problem();
                    if (problem != null) throw new PlannerException($"{owner}: the planner '{program.Name}' registered on this machine cannot be used: {program.WithoutPaths(problem)} (as registered in this user's planners.json).", program.Name);
                    return new ExternalPlanner(program, records, owner, ofAnother);
                }
                var same = All.Where(x => x.Name == (name ?? "").Trim()).ToList();
                if (same.Count > 1) throw new FormatException($"{owner}: {same.Count} planners are named '{name}' ({string.Join(", ", same.Select(x => x.FullName))}): name it by its full name.");
                throw new PlannerException($"{owner}: no planner '{name}' on this machine: neither a C# class ({nameof(IFleetPlanner)}) nor a program this user registered (SimuLean window > Settings > Planners, or planners.json: Tools/Planner/README.md)." +
                      NameSuggestions.DidYouMean(name ?? "", Names().Concat(programs.Select(p => p.Name))), name);
            }
            var problems = new List<string>();
            ChoiceRules.AddClassProblems(t, "planner", problems);
            if (problems.Count > 0) throw new FormatException($"{owner}: planner '{t.Name}' breaks the planner contract: {string.Join("; ", problems)}.");
            var planner = (IFleetPlanner)Activator.CreateInstance(t);
            var given = (records ?? Enumerable.Empty<PropertySettings>()).ToList();
            ChoiceRules.SetParameters(planner, "planner", given, ofAnother ? given.Where(r => r != null).Select(r => (r.Name ?? "").Trim()).ToList() : new List<string>(), owner);
            return planner;
        }

        /// <summary><paramref name="records"/> with one more for every parameter of the class <paramref name="name"/> that they do
        /// not have, at its own value (another list with the same records; a program's are not known here).</summary>
        internal static List<PropertySettings> Complete(List<PropertySettings> records, string name)
        {
            var all = new List<PropertySettings>(records ?? new List<PropertySettings>());
            foreach (var p in string.IsNullOrWhiteSpace(name) ? new List<RuleParameterInfo>() : ChoiceRules.Parameters(Find(name)))
                if (!all.Any(r => r != null && (r.Name ?? "").Trim() == p.Name)) all.Add(ChoiceRules.RecordOf(p, p.Default));
            return all;
        }
    }

    /// <summary>
    /// The team's own batch written as a planner: the free members and the first as many waiting tasks matched at the least
    /// total distance. With a batch period it gives the same run as the batch without a planner — the measure any other planner
    /// is compared with, and the shortest example of one. With none, the batch gives work at each request or freed member and
    /// a planner is asked after all that happens at that instant, so the two may differ.
    /// </summary>
    [ChoiceRule("Optimal assignment", Why = "The measure to compare another planner with: the team's own batch (free members and waiting " +
                                            "tasks matched at the least total distance) written as a planner. It plans nothing ahead.")]
    public sealed class OptimalAssignment : IFleetPlanner
    {
        public void StartRun(PlannerRun run) { }

        public FleetPlan Plan(FleetSnapshot s)
        {
            var plan = new FleetPlan { Status = PlanStatus.Optimal };
            var free = s.Members.Where(m => m.State == PlanMemberState.Free).ToList();
            var tasks = new List<PlanTask>(s.Tasks);
            // again with who is left, while somebody gets something: a task nobody left may do does not keep a member idle
            for (bool any = true; any && free.Count > 0;)
            {
                any = false;
                var rows = tasks.Where(t => free.Any(m => t.Eligible.Contains(m.Id))).Take(free.Count).ToList();
                var cost = new double[rows.Count, free.Count];
                for (int i = 0; i < rows.Count; i++)
                    for (int j = 0; j < free.Count; j++)
                        cost[i, j] = rows[i].Eligible.Contains(free[j].Id) ? s.ClassOf(free[j]).Distance(free[j].FreePlace, rows[i].Pickup) : double.PositiveInfinity;
                int[] match = SimuLean.Resources.HungarianAssignment.Solve(cost);
                var used = new List<PlanMember>();
                for (int i = 0; i < rows.Count; i++)
                {
                    if (match[i] < 0) continue;
                    plan.Give(free[match[i]].Id, rows[i].Id);
                    used.Add(free[match[i]]);
                    tasks.Remove(rows[i]);
                    any = true;
                }
                foreach (var m in used) free.Remove(m);
            }
            return plan;
        }
    }
}
