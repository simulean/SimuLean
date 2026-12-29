using System;
using System.Collections.Generic;
using System.Globalization;
using SimuLean.Data;

namespace SimuLean.Serialization
{
    /// <summary>
    /// The tasks of an assembly station read from a data table of the model, one per row
    /// (<see cref="AssemblyStationSettings.TasksTable"/>): a plan of hundreds of activities, made by another program. Columns:
    /// <list type="bullet">
    /// <item><c>task</c> — its id — and <c>duration</c> — a number or a distribution's text (<c>Triangular~8~10~15</c>) —: required;</item>
    /// <item><c>after</c>: what it follows, separated by <c>;</c>. <c>A</c> = once A has ended; <c>A:SS:2</c> = 2 after A starts;
    /// also <c>FS</c>, <c>FF</c>, <c>SF</c>; <c>A:FS:-3</c> = 3 before the work of A is over;</item>
    /// <item><c>resources</c>: <c>team:count</c>, separated by <c>;</c> (a count of 1 may be left out), all at once;</item>
    /// <item><c>loads</c>: <c>team:n:time</c>, separated by <c>;</c>: a member of the team brings n loads one by one, each in that time (a
    /// number or a distribution's text), and is free between two; the work waits at the share k / n until load k is there;</item>
    /// <item><c>materials</c>: <c>sku:quantity</c>, separated by <c>;</c>;</item>
    /// <item><c>at</c>, <c>priority</c>, <c>not_before</c>, <c>end_not_before</c>. The priority is the task's turn for the station's
    /// workers and, a number above 0, for its resources.</item>
    /// </list>
    /// An empty cell is as no column. Other columns are the plan's own and are not read.
    /// </summary>
    public static class AssemblyTaskTable
    {
        public const string TaskColumn = "task", DurationColumn = "duration", AfterColumn = "after", ResourcesColumn = "resources", LoadsColumn = "loads",
                            MaterialsColumn = "materials", AtColumn = "at", PriorityColumn = "priority", NotBeforeColumn = "not_before",
                            EndNotBeforeColumn = "end_not_before";
        private static readonly string[] ReadColumns = { DurationColumn, AfterColumn, ResourcesColumn, LoadsColumn, MaterialsColumn, AtColumn, PriorityColumn, NotBeforeColumn, EndNotBeforeColumn };

        /// <summary>The tasks of an assembly station: its records, or the rows of its table.</summary>
        public static List<AssemblyTaskSettings> TasksOf(ElementConfig config, ModelData data)
        {
            var s = config.SettingsAs<AssemblyStationSettings>();
            string name = s?.TasksTable;
            if (string.IsNullOrWhiteSpace(name)) return s?.Tasks ?? new List<AssemblyTaskSettings>();
            string owner = $"Assembly station '{config.Name}'";
            if (s.Tasks != null && s.Tasks.Count > 0)
                throw new FormatException($"{owner}: it has tasks of its own and a table of tasks ('{name}'): keep one of the two.");
            if (data == null || !data.TryGet(name.Trim(), out var table))
                throw new FormatException($"{owner}: no data table '{name}' in the model for its tasks " +
                                          $"(tables: {(data == null || data.Count == 0 ? "none" : string.Join(", ", data.Names))}).");
            return Read(table, stationTeam: !string.IsNullOrWhiteSpace(s.ProcessBy?.Team));
        }

        /// <summary>The turns that <paramref name="tasks"/> would have in a station with this rule and this order (1 = the first; null = none),
        /// without building it.</summary>
        internal static int[] TurnsOf(IReadOnlyList<AssemblyTaskSettings> tasks, TaskRule rule, string order, SamplerSettings timeFactor)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in tasks) ids.Add(t.Id.Trim());
            var specs = new List<AssemblyTaskSpec>(tasks.Count);
            var factor = timeFactor == null ? null : ElementBuildHelpers.BuildRandomProcess(timeFactor, "tasks", "taskTimeFactor");
            foreach (var t in tasks)
            {
                var spec = new AssemblyTaskSpec { Id = t.Id.Trim(), TimeFactor = factor };
                if (t.Duration != null) spec.Duration = ElementBuildHelpers.BuildRandomProcess(t.Duration, spec.Id, "duration");
                foreach (string p in t.Predecessors ?? new List<string>()) if (p != null && ids.Contains(p.Trim())) spec.Predecessors.Add(p.Trim());
                foreach (var r in t.Relations ?? new List<TaskRelationSettings>())
                    if (r?.Task != null && ids.Contains(r.Task.Trim())) spec.Relations.Add(new TaskRelation { Task = r.Task.Trim(), Type = r.Type, Lag = r.Lag });
                specs.Add(spec);
            }
            return TaskTurns.Of(specs, rule, order);
        }

        /// <summary>The tasks in <paramref name="table"/>; fails naming the row and the column that cannot be read.
        /// <paramref name="stationTeam"/>: the station has a team for the tasks that name none, so their priority counts for it.</summary>
        public static List<AssemblyTaskSettings> Read(ModelTable table, bool stationTeam = false)
        {
            table.Require(TaskColumn, DurationColumn);
            var tasks = new List<AssemblyTaskSettings>(table.RowCount);
            var ids = new HashSet<string>(StringComparer.Ordinal);   // (an id may have ':' of its own)
            foreach (string cell in table.Column(TaskColumn)) ids.Add((cell ?? "").Trim());
            for (int r = 0; r < table.RowCount; r++)
            {
                string Cell(string column) => table.HasColumn(column) ? (table.Text(r, column) ?? "").Trim() : "";
                double Number(string column) => Cell(column).Length == 0 ? 0 : table.Number(r, column);
                FormatException Wrong(string column, string why)
                    => new FormatException($"Data table '{table.Name}': row {r + 1}, column '{column}': '{Cell(column)}' {why}.");

                string id = Cell(TaskColumn);
                if (id.Length == 0)
                {
                    string filled = Array.Find(ReadColumns, c => Cell(c).Length > 0);
                    if (filled == null) continue;   // an empty line
                    throw new FormatException($"Data table '{table.Name}': row {r + 1} has a value in '{filled}' and no '{TaskColumn}'.");
                }
                double Date(string column)
                {
                    double date = Number(column);
                    return double.IsNaN(date) || double.IsInfinity(date) ? throw Wrong(column, "is not a time") : date;
                }
                var t = new AssemblyTaskSettings { Id = id, NotBefore = Date(NotBeforeColumn), EndNotBefore = Date(EndNotBeforeColumn) };

                string duration = Cell(DurationColumn);
                if (duration.Length == 0) throw Wrong(DurationColumn, "is not a time (0 for a milestone)");
                t.Duration = Time(duration, out string noTime) ?? throw Wrong(DurationColumn, noTime);

                foreach (string part in Parts(Cell(AfterColumn)))
                {
                    if (!TryRelation(part, ids, out var relation)) throw Wrong(AfterColumn, $"has a relation that cannot be read, '{part}' (as A, A:SS:2 or A:FS:-3)");
                    if (relation.Type == TaskRelationType.FinishToStart && relation.Lag == 0) (t.Predecessors = t.Predecessors ?? new List<string>()).Add(relation.Task);
                    else (t.Relations = t.Relations ?? new List<TaskRelationSettings>()).Add(relation);
                }
                foreach (string part in Parts(Cell(MaterialsColumn)))
                {
                    if (!TryCount(part, out string sku, out int quantity)) throw Wrong(MaterialsColumn, $"has a material that cannot be read, '{part}' (as sku:2)");
                    t.Materials = t.Materials ?? new List<MaterialSettings>();
                    var same = t.Materials.Find(m => m.Sku == sku);   // named twice: both, as a team is
                    if (same != null) same.Qty += quantity;
                    else t.Materials.Add(new MaterialSettings { Sku = sku, Qty = quantity });
                }
                foreach (string part in Parts(Cell(ResourcesColumn)))
                {
                    if (!TryCount(part, out string team, out int count)) throw Wrong(ResourcesColumn, $"has a team that cannot be read, '{part}' (as team:2)");
                    t.ProcessBy = t.ProcessBy ?? new TaskUseSettings { Requirements = new List<RequirementSettings>() };
                    t.ProcessBy.Requirements.Add(RequirementSettings.Of(count, team: team));
                }
                foreach (string part in Parts(Cell(LoadsColumn)))
                {
                    if (!TryLoads(part, out var loads, out string why)) throw Wrong(LoadsColumn, $"has loads that cannot be read, '{part}' (as crane:40:0.1: the team, how many, the time of each){why}");
                    (t.Loads = t.Loads ?? new List<TaskLoadSettings>()).Add(loads);
                }
                if (Cell(AtColumn).Length > 0) t.At = Cell(AtColumn);
                double priority = Number(PriorityColumn);
                if (priority != Math.Floor(priority) || Math.Abs(priority) > int.MaxValue) throw Wrong(PriorityColumn, "is not a whole number");
                t.Priority = (int)priority;
                if (priority > 0 && (stationTeam || t.ProcessBy != null)) (t.ProcessBy = t.ProcessBy ?? new TaskUseSettings()).Priority = t.Priority.ToString(CultureInfo.InvariantCulture);
                if (priority > 0 && t.Loads != null) foreach (var l in t.Loads) l.Priority = t.Priority.ToString(CultureInfo.InvariantCulture);
                tasks.Add(t);
            }
            return tasks;
        }

        private static IEnumerable<string> Parts(string cell)
        {
            foreach (string part in cell.Split(';')) if (part.Trim().Length > 0) yield return part.Trim();
        }

        // name:count — the name may have ':' of its own, so the count is what follows the last one, when it is a number
        private static bool TryCount(string text, out string name, out int count)
        {
            int sep = text.LastIndexOf(':');
            name = text; count = 1;
            if (sep < 0) return true;
            name = text.Substring(0, sep).Trim();
            return name.Length > 0 && int.TryParse(text.Substring(sep + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out count) && count > 0;
        }

        // a number or a distribution's text; null and why when it is neither
        private static SamplerSettings Time(string text, out string why)
        {
            why = "is not a time";
            if (ModelTable.TryNumber(text, out double time)) return time >= 0 && !double.IsInfinity(time) ? SamplerSettings.Constant(time) : null;
            try { return SamplerSettings.Parse(text); }
            catch (FormatException e) { why = "is neither a number nor a distribution: " + e.Message; return null; }
        }

        // team:n:time — the team may have ':' of its own, so the count and the time are what follows the last two
        private static bool TryLoads(string text, out TaskLoadSettings loads, out string why)
        {
            loads = null; why = "";
            int last = text.LastIndexOf(':'), before = last > 0 ? text.LastIndexOf(':', last - 1) : -1;
            if (before < 0 || !TryCount(text.Substring(0, last), out string team, out int count)) return false;
            var time = Time(text.Substring(last + 1).Trim(), out string noTime);
            if (time == null) { why = "; its time " + noTime; return false; }
            loads = new TaskLoadSettings { Team = team, Count = count, Time = time };
            return true;
        }

        private static bool TryRelation(string text, HashSet<string> ids, out TaskRelationSettings relation)
        {
            relation = new TaskRelationSettings { Task = text };
            if (ids.Contains(text)) return true;
            var parts = text.Split(':');
            int type = parts.Length - 1;
            double lag = 0;
            if (type >= 2 && TypeOf(parts[type - 1]) != null)
            {
                if (!ModelTable.TryNumber(parts[type], out lag)) return false;
                type--;
            }
            var kind = type >= 1 ? TypeOf(parts[type]) : null;
            if (kind == null) return type == 0;   // A:B is no relation: a mistake to tell, not a name to look for
            relation.Task = string.Join(":", parts, 0, type).Trim();
            relation.Type = kind.Value;
            relation.Lag = lag;
            return relation.Task.Length > 0;
        }

        private static TaskRelationType? TypeOf(string code)
        {
            switch (code.Trim().ToUpperInvariant())
            {
                case "FS": return TaskRelationType.FinishToStart;
                case "SS": return TaskRelationType.StartToStart;
                case "FF": return TaskRelationType.FinishToFinish;
                case "SF": return TaskRelationType.StartToFinish;
                default: return null;
            }
        }
    }
}
