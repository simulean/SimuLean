using System;
using System.Collections.Generic;
using SimuLean;

namespace SimuLean.Serialization
{
    /// <summary>
    /// Headless build of an <see cref="AssemblyStation"/> (<c>UnityAssemblyStation</c> wrapper). Its settings
    /// (<see cref="AssemblyStationSettings"/>) hold the precedence network as typed records — <c>tasks[i]</c> with its id,
    /// predecessors, materials, priority, duration (a sampler spec <c>Type~p1~p2</c>, its own stream
    /// <c>&lt;station&gt;/task:&lt;id&gt;</c>) and own requirements (the <c>id|preds|sku:qty|…</c> and
    /// <c>taskId=count#query#label#team</c> record strings are gone). Material feeds are <c>"StockInput"</c> connections into
    /// its <see cref="SkuStockPort"/>; the job input and the assembled-job output are the standard connections.
    /// </summary>
    internal sealed class AssemblyStationHandler : ElementHandlerBase
    {
        public override string TypeName => "AssemblyStation";

        // a material feed delivers to its SKU stock
        internal override SkuStockPort StockPort(Element element) => ((AssemblyStation)element).GetStockPort();

        // its tasks with resources of their own
        internal override void ConfigureProcessUse(Element element, ElementConfig config,
            IReadOnlyDictionary<string, SimuLean.Resources.ResourceDispatcher> teams, SimuLean.Resources.StationResources use)
            => ResourceBuild.AssemblyTaskUses(config, AssemblyTaskTable.TasksOf(config, element.GetSimClock().Context.Data), teams, (AssemblyStation)element, use);

        internal override void Place(Element element, ElementConfig config, ModelSpace space)
        {
            foreach (var t in ((AssemblyStation)element).Tasks)
                if (t.At != null && !space.IsLocation(t.At))
                    throw new ArgumentException($"Assembly station '{config.Name}', task '{t.Id}': its place '{t.At}' is neither a network node nor in a travel matrix.");
        }

        public override Element Build(ElementConfig config, SimClock clock, IVElement vElement)
        {
            var s = config.SettingsAs<AssemblyStationSettings>();
            var specs = new List<AssemblyTaskSpec>();
            foreach (var t in AssemblyTaskTable.TasksOf(config, clock.Context.Data))
            {
                if (t == null || string.IsNullOrWhiteSpace(t.Id)) continue;
                var spec = new AssemblyTaskSpec
                {
                    Id = t.Id.Trim(), Priority = t.Priority, NotBefore = t.NotBefore, EndNotBefore = t.EndNotBefore,
                    At = string.IsNullOrWhiteSpace(t.At) ? null : t.At.Trim(),
                    DoneBefore = t.DoneBefore,
                };
                foreach (var r in t.Relations ?? new List<TaskRelationSettings>())
                    if (r != null && !string.IsNullOrWhiteSpace(r.Task)) spec.Relations.Add(new TaskRelation { Task = r.Task.Trim(), Type = r.Type, Lag = r.Lag });
                foreach (string p in t.Predecessors ?? new List<string>())
                    if (!string.IsNullOrWhiteSpace(p)) spec.Predecessors.Add(p.Trim());
                foreach (var m in t.Materials ?? new List<MaterialSettings>())
                    if (m != null && !string.IsNullOrEmpty(m.Sku) && m.Qty > 0) spec.Materials[m.Sku] = m.Qty;
                // one stream per task: "<station>/task:<id>"
                spec.Duration = ElementBuildHelpers.SamplerOf(t.Duration ?? SamplerSettings.Constant(0), clock, config.Name, "task:" + spec.Id,
                                                              "tasks[" + spec.Id + "].duration");
                spec.TimeFactor = ElementBuildHelpers.SamplerOf(s.TaskTimeFactor, clock, config.Name, "taskTimeFactor:" + spec.Id, "taskTimeFactor");
                for (int k = 0; k < (t.Loads?.Count ?? 0); k++)
                {
                    var l = t.Loads[k];
                    if (string.IsNullOrWhiteSpace(l?.Team)) throw new FormatException($"Assembly station '{config.Name}', task '{spec.Id}': loads without a team to bring them.");
                    // one stream per kind: "<station>/load:<id>/<team>" (a second kind of the same team has its number)
                    string team = l.Team.Trim();
                    int same = t.Loads.GetRange(0, k).FindAll(o => o.Team.Trim() == team).Count;
                    (spec.Loads = spec.Loads ?? new List<AssemblyLoadSpec>()).Add(new AssemblyLoadSpec
                    {
                        Count = l.Count,
                        Time = ElementBuildHelpers.SamplerOf(l.Time ?? SamplerSettings.Constant(0), clock, config.Name,
                                                             "load:" + spec.Id + "/" + team + (same > 0 ? "#" + (same + 1) : ""), "tasks[" + spec.Id + "].loads[" + k + "].time"),
                    });
                }
                specs.Add(spec);
            }
            try
            {
                var station = new AssemblyStation(config.Name, clock, specs, s.WorkerCount, s.StockCapacity, null, vElement)
                {
                    WorksTimeFactor = ElementBuildHelpers.SamplerOf(s.WorksTimeFactor, clock, config.Name, "worksTimeFactor", "worksTimeFactor"),
                };
                var unknown = station.SetTurns(s.TaskRule, s.TaskOrder);
                if (unknown.Count > 0)
                    clock.Context.Warn($"[SimuLean] Assembly station '{config.Name}': the rule {s.TaskRule} counts as 0 the time of tasks that is not known before the run: " +
                                       string.Join(", ", System.Linq.Enumerable.Take(unknown, 5)) + (unknown.Count > 5 ? $" and {unknown.Count - 5} more." : "."));
                return station;
            }
            catch (ArgumentException e)
            {
                var ids = specs.ConvertAll(t => t.Id);
                string unknown = TaskTurns.Names(s.TaskOrder).Find(n => !ids.Contains(n));
                throw new FormatException($"Assembly station '{config.Name}': invalid task configuration: {e.Message}" + (unknown != null ? NameSuggestions.DidYouMean(unknown, ids) : ""), e);
            }
        }
    }
}
