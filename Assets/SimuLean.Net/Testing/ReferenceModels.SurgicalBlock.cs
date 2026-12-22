using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SimuLean.Serialization;
using SimuLean.Signals;

namespace SimuLean.Testing
{
    // The healthcare showcase's surgical block as a headless reference model: elective lists for 12 theatres in 3 clusters
    // and an emergency theatre, admission, pre-op holding, anaesthetic rooms, theatres with their turnover, sterile sets on
    // a decontamination loop, PACU, ICU and the day-case lounge. Synthetic data only: the lists are the tables of
    // Tools/Healthcare/listgen.py, every figure a published range or an engineering estimate inside one. Time unit: minutes;
    // t 0 is a Monday 00:00.
    public static partial class ReferenceModels
    {
        /// <summary>The horizon of <c>surgical_block</c> in the regression net (no warm-up): two weekdays keep every piece
        /// working — two days of lists through admission, pre-op, the anaesthetic rooms and the thirteen theatres with their
        /// turnovers and sessions, the sterile sets round the decontamination loop, the PACU nurses, ICU, the day-case lounge,
        /// the add-ons and the cancellation rules — while the suites that run every reference model stay fast. The design
        /// study (5 weeks, 1 warm-up) is <see cref="SurgicalBlock"/> with its defaults, run on demand.</summary>
        public const double SurgicalBlockGateHorizon = 2 * 1440;

        /// <summary>
        /// The surgical block of the healthcare showcase: 12 scheduled theatres in three clusters of four (C1 trauma and
        /// orthopaedics, C2 general surgery, urology and gynaecology, C3 ENT / plastics and paediatrics) and an emergency theatre
        /// E. <b>Lists</b>: the table <c>Lists</c> (one row per case: theatre, sequence, booked time, pathway, did-not-attend;
        /// the data sets <c>Lists_AsBooked</c>, <c>Lists_LongestFirst</c>, <c>Lists_ShortestFirst</c> order the same cases);
        /// the first two cases are called in at the property <c>firstAdmission</c> of <i>Elective List</i> (06:30), the
        /// others 90 min before their planned start; a case's surgery is its booked time × lognormal noise. <b>Patients</b>:
        /// admission desk, lounge, pre-op holding (14 adult + 2 paediatric bays) — an ICU case with no ICU bed free is
        /// cancelled there, and so is a case whose planned end passes 15:30 —, the anaesthetic room of its theatre
        /// (induction 10 / 15 / 25 by the cluster's anaesthetist, who stays to the end of the case; a list patient still there
        /// at 15:00 is cancelled), the theatre (surgery + 10 min emergence, 2 nurses and 2 surgeons of the cluster, one
        /// procedure set laid up by the cluster's assistants), the exit (the porter to the PACU, the set to the dirty hold),
        /// the PACU (18 bays, a nurse 1 : 1 for 20 min then 1 : 2; ward patients wait 25 min for the transfer; no nurse free
        /// keeps the patient on the table), ICU (4 beds), the ward or the day-case lounge. <b>Turnover</b>: after each case
        /// the theatre is cleaned and set up (5 + max(20 / 6, 15 / 5) min by two cleaners and an assistant), and the next
        /// induction may start once 15 min of it are left (setup after the item, ready ahead). <b>Sessions</b> Mon–Fri
        /// 07:45–15:00, a case in progress finishes (overtime). <b>Add-ons</b>: 7 a weekday, 4 a weekend day, to theatre E
        /// (property <c>eByDay</c> 1 of <i>Emergency Queue</i>) or by day to a free anaesthetic room of their cluster.
        /// <b>Sets</b>: the table <c>Set Inventory</c> (C1 15, C2 18, C3 15, E 9; the data set <c>Set Inventory_x1</c> has
        /// fewer), lay-up 15 min, decontamination 4 h. KPIs read the tallies; the Experiment records are the design's levers
        /// and scenarios.
        /// </summary>
        /// <param name="horizon">The run's end (minutes).</param>
        /// <param name="warmup">The warm-up (minutes).</param>
        public static SimulationConfig SurgicalBlock(double horizon = 35 * 1440, double warmup = 7 * 1440)
            => new SurgicalBlockBuilder(horizon, warmup).Build();

        private sealed class SurgicalBlockBuilder
        {
            private static readonly string[] Clusters = { "C1", "C2", "C3" };
            private static string ClusterOf(int t) => t == 0 ? "E" : Clusters[(t - 1) / 4];
            private static string T(int t) => t == 0 ? "E" : "T" + t.ToString(CultureInfo.InvariantCulture);

            private readonly double horizon, warmup;
            private readonly SimulationConfig c;
            private double span;

            public SurgicalBlockBuilder(double horizon, double warmup)
            {
                this.horizon = horizon;
                this.warmup = warmup;
                c = New(2602, horizon);
            }

            public SimulationConfig Build()
            {
                c.TimeUnitSeconds = 60;
                c.StartDateTime = "2026-01-05 00:00";
                c.WarmupTime = warmup;
                var lists = Hx.ShowcaseTable("Lists", "Surgical_Block/Lists_AsBooked.csv");
                c.Tables.Add(lists);
                // the add-on profile covers the lists' days as well as the horizon (a horizon override still has add-ons)
                span = Math.Max(horizon, Hx.LastTime(lists, "Time"));
                c.Tables.Add(Hx.ShowcaseTable("Lists_AsBooked", "Surgical_Block/Lists_AsBooked.csv"));
                c.Tables.Add(Hx.ShowcaseTable("Lists_LongestFirst", "Surgical_Block/Lists_LongestFirst.csv"));
                c.Tables.Add(Hx.ShowcaseTable("Lists_ShortestFirst", "Surgical_Block/Lists_ShortestFirst.csv"));
                c.Tables.Add(Hx.ShowcaseTable("Set Inventory", "Surgical_Block/Set_Inventory.csv"));
                c.Tables.Add(Hx.ShowcaseTable("Set Inventory_x1", "Surgical_Block/Set_Inventory_x1.csv"));
                Admission();
                AddOns();
                for (int t = 0; t <= 12; t++) Theatre(t);
                Sets();
                Recovery();
                BayLabels();
                Staff();
                Walking.Apply(c, Walking.SurgicalBlock);
                Kpis();
                Experiment();
                return c;
            }

            // ── elective lists: call-in, admission, lounge, pre-op holding with the cancellation rules ──
            private void Admission()
            {
                var list = El("Elective List", "Source");
                list.Set("mode", "Schedule");
                list.Set("dataTable", "Lists");
                list.Set("createLabels", new List<string> { "t_arr = now()", "urgency = 0", "add = 0" });
                Hx.Property(list, "firstAdmission", 390);
                Hx.Route(list, "item.dna == 1 ? 1 : 0");
                Add(c, list);
                // the first two cases of a list are listed for 06:00 and called in at the first-admission time
                // every list's first case passes here or goes to Did Not Attend: their count is the sessions the run observed
                // (its own window, whatever horizon and warm-up a study gives it)
                var called = Hx.Delay("Called In", "Expression~item.seq <= 2 ? max(0, get('Elective List', 'firstAdmission') - (now() % 1440)) : 0");
                called.Set("tallies", new List<string> { "list1 = item.seq == 1 ? 1 : 0" });
                Add(c, called);
                var dna = Sink("Did Not Attend");
                dna.Set("tallies", new List<string> { "list1 = item.seq == 1 ? 1 : 0" });
                Add(c, dna);
                var desk = Hx.Server("Admission Desk", 2, "Triangular~3~5~8");
                Hx.Process(desk, "Admin", beforeEntry: true);
                // the case's surgery: its booked time × noise of mean 1, sd 0.3
                desk.Set("entryLabels", new List<string> { $"surg = item.booked * lognormal({Mu(1, 0.3)}, {Sigma(1, 0.3)})", "t_adm = now()" });
                Add(c, desk);
                var lounge = Queue("Admission Lounge", 30);
                lounge.Set("offerSort", "seq, t_arr");
                Hx.Route(lounge, "item.paeds == 1 ? 1 : 0");
                Add(c, lounge);
                Hx.Chain(c, "Elective List", "Called In", "Admission Desk", "Admission Lounge", "Pre-op Holding");
                Connect(c, "Elective List", "Did Not Attend");
                Connect(c, "Admission Lounge", "Paeds Holding");

                // a later case is cancelled when its planned end (the previous case's start + its remaining time, the gap of 30
                // and its own booked time + emergence) passes 15:30; an ICU case when no ICU bed is free
                string prevEnd = string.Join(" : ", Enumerable.Range(1, 12).Select(t =>
                    $"item.theatre == {t} ? stat('Theatre T{t}', 'last_entry') + 25 + item.prev_b + 10")) + " : now()";
                string overrun = $"item.seq > 1 && (max(now(), ({prevEnd})) + 30 + item.booked + 10 - (now() - (now() % 1440))) > 930";
                foreach (var (name, cap) in new[] { ("Pre-op Holding", 14), ("Paeds Holding", 2) })
                {
                    var hold = Hx.Server(name, cap, "Triangular~15~25~40");
                    hold.Set("offerOrder", "AnyAccepted");
                    Hx.Process(hold, "Pre-op Nurses");
                    hold.Set("processBy.holdFor", "Constant~15");
                    Hx.Route(hold, $"item.pathway == 'icu' && free('ICU') == 0 ? 13 : {overrun} ? 12 : item.theatre - 1");
                    Add(c, hold);
                    for (int t = 1; t <= 12; t++) Connect(c, name, "Anteroom " + T(t));
                    Connect(c, name, "Cancelled - overrun");
                    Connect(c, name, "Cancelled - no bed");
                }
                Add(c, Sink("Cancelled - overrun"));
                Add(c, Sink("Cancelled - no bed"));
            }

            // ── add-on emergencies: to theatre E, or by day to a free anaesthetic room of their cluster ──
            private void AddOns()
            {
                var periods = new List<RatePeriodSettings>();
                int days = (int)Math.Ceiling(span / 1440) + 1;
                for (int d = 0; d < days; d++)
                {
                    double perDay = d % 7 < 5 ? 7 : 4;
                    for (int h = 0; h < 24; h++)
                        periods.Add(RatePeriodSettings.Of((d * 24 + h) * 60, perDay * (h >= 10 && h < 22 ? 0.7 : 0.3) / 12 / 60));
                }
                var src = El("Add-ons", "Source");
                src.Set("mode", "RateTable");
                src.Set("ratePeriods", periods);
                src.Set("createLabels", new List<string>
                {
                    "t_arr = now()", "urgency = pick(0.3, 1, 0.7, 2)", "cluster = pick(0.4, 'C1', 0.4, 'C2', 0.2, 'C3')",
                    $"surg = {Hx.LogNormalExpr(90, 70)}", "booked = 90", "seq = 0", "prev_b = 0", "add = 1", "last = 0",
                    "pathway = pick(0.12, 'icu', 0.83, 'ward', 0.05, 'daycase')", "theatre = 0", "pstart = 0", "paeds = 0", "dna = 0",
                });
                Add(c, src);
                var eq = Queue("Emergency Queue", 1000000);
                eq.Set("offerSort", "urgency, t_arr");
                Hx.Property(eq, "eByDay", 1);
                string inSession = "(now() % 10080) < 7200 && (now() % 1440) >= 480 && (now() % 1440) < 870";
                string expr = $"get('Emergency Queue', 'eByDay') == 1 || !({inSession}) ? 0 : ";
                for (int t = 1; t <= 12; t++)
                    expr += $"item.cluster == '{ClusterOf(t)}' && free('Anteroom T{t}') > 0 && free('Theatre T{t}') > 0 ? {t} : ";
                expr += "item.cluster == 'C1' ? 1 : item.cluster == 'C2' ? 5 : 9";
                Hx.Route(eq, expr);
                Add(c, eq);
                Connect(c, "Add-ons", "Emergency Queue");
                for (int t = 0; t <= 12; t++) Connect(c, "Emergency Queue", "Anteroom " + T(t));
            }

            // ── a theatre suite: anaesthetic room, theatre (with its turnover and session), exit ──
            private void Theatre(int t)
            {
                string k = T(t), cl = ClusterOf(t);
                string q = $"cluster == '{cl}'";
                var ante = Hx.Server("Anteroom " + k, 1, "Expression~item.ind");
                ante.Set("reserveExit", true);
                ante.Set("entryLabels", new List<string> { "ind = triangular(10, 15, 25)" });
                // the anaesthetist inducts and stays with the patient to the end of the case
                Hx.Process(ante, t == 0 ? "E Anaesthetists" : "Anaesthetic Teams", priority: "item.add == 1 ? 3 : 1", releaseAt: "Exit " + k,
                           requirements: t == 0 ? null : new[] { RequirementSettings.Of(1, q) });
                ante.Set("tallies", new List<string> { "aw = now() - item.t_arr" });
                ante.Set("tallySplit", "urgency");
                if (t > 0)
                {
                    ante.Set("inputStrategy.priority", new List<string> { "Emergency Queue" });
                    // a list patient still waiting when the session has ended is cancelled, not kept overnight
                    Hx.Route(ante, "item.add == 0 && (now() % 1440) >= 900 ? 1 : 0");
                }
                Add(c, ante);

                var th = El("Theatre " + k, "Combiner");
                th.Set("requirements", new[] { 1 });
                th.Set("batchMode", true);
                th.Set("capacity", 1);
                th.Set("reserveExit", true);
                th.Set("inputOrder", new List<string> { "Anteroom " + k, "Lay-up " + cl });
                th.Set("delayStrategy", "Expression~item.surg + 10");
                Hx.Process(th, t == 0 ? "E Theatre Nurses" : "Theatre Nurses", requirements: new[]
                {
                    t == 0 ? RequirementSettings.Of(2) : RequirementSettings.Of(2, q), RequirementSettings.Of(2, q, team: "Surgeons"),
                });
                // the turnover after each case: clear-up 5 + max(cleaning, set-up) by two cleaners and an assistant; the next
                // induction may start once 15 min of it are left
                th.Set("setup.when", "EachItem");
                th.Set("setup.after", true);
                th.Set("setup.readyAhead", 15.0);
                th.Set("setup.time", $"Expression~5 + max({Hx.LogNormalExpr(20, 6)}, {Hx.LogNormalExpr(15, 5)})");
                th.Set("setup.setupBy.team", "Cleaners");
                th.Set("setup.setupBy.requirements", new List<RequirementSettings>
                {
                    RequirementSettings.Of(2, $"for_{cl} == 1"), RequirementSettings.Of(1, q, team: "Theatre Assistants"),
                });
                th.Set("entryLabels", new List<string>
                {
                    $"prev_out = has(stat('Theatre {k}', 'last_exit')) ? stat('Theatre {k}', 'last_exit') : -1",
                });
                th.Set("tallies", new List<string>
                {
                    "late = (now() % 1440) - 480", "ontime = (now() % 1440) - 480 <= 5 ? 1 : 0",
                    "late30 = (now() % 1440) - 480 >= 30 ? 1 : 0", "slip = (now() % 1440) - item.pstart",
                });
                th.Set("tallySplit", "seq");
                Add(c, th);
                if (t > 0)
                {
                    var session = new DowntimeConfig("Session " + k, "Shift", "Theatre " + k);
                    session.Set("shiftPattern", "Mon-Fri 07:45-15:00");
                    session.Set("mode", "AfterCurrent");
                    c.Downtimes.Add(session);
                }

                // the exit: the set to the dirty hold, then the patient carried to the PACU by a porter (the theatre stays
                // blocked while no PACU nurse is free)
                var exit = El("Exit " + k, "Separator");
                exit.Set("mode", "Unpack");
                exit.Set("capacity", 1);
                exit.Set("processTime", "Constant~0");
                Hx.Carry(exit, "Theatre Porters", null);
                exit.Set("entryLabels", new List<string>
                {
                    "t_exit = now()", $"plos = {Hx.LogNormalExpr(75, 40)}",
                    "xk = item.add == 1 ? 'addon' : item.last == 1 ? (item.seq == 1 ? 'only' : 'last') : (item.seq == 1 ? 'first' : 'next')",
                });
                exit.Set("exitLabels", new List<string> { "t_pick = now()" });
                Hx.Route(exit, "has(item.kind) ? 0 : 1");
                // overtime of the list's last case; turnover = the case's start (the exit less surgery and emergence) after the
                // previous case left
                exit.Set("tallies", new List<string>
                {
                    "ot = max(0, (now() % 1440) - 900)", "ot30 = (now() % 1440) - 900 > 30 ? 1 : 0",
                    "to = item.prev_out >= 0 ? now() - item.surg - 10 - item.prev_out : 0",
                    // touch time: the induction and the case (surgery + emergence); a wait for the set or the crew before the
                    // case is not touch time, and the theatre is never blocked (the exit takes the patient at once)
                    "touch = item.ind + item.surg + 10",
                });
                exit.Set("tallySplit", "xk");
                Add(c, exit);

                Connect(c, "Anteroom " + k, "Theatre " + k);
                if (t > 0) Connect(c, "Anteroom " + k, "Cancelled - overrun");
                Connect(c, "Lay-up " + cl, "Theatre " + k);
                Connect(c, "Theatre " + k, "Exit " + k);
                Connect(c, "Exit " + k, "Dirty Hold " + cl);
                Connect(c, "Exit " + k, "PACU");
            }

            // ── procedure sets: store, lay-up per cluster, dirty hold, decontamination ──
            private void Sets()
            {
                var inv = El("Set Inventory", "Source");
                inv.Set("mode", "Schedule");
                inv.Set("dataTable", "Set Inventory");
                inv.Set("createLabels", new List<string> { "kind = 'set'" });
                Add(c, inv);
                var store = Queue("Central Sterile Store", 1000000);
                store.Set("offerOrder", "AnyAccepted");
                Hx.Carry(store, "Supply Porter", null);
                Hx.Route(store, "item.cluster == 'C1' ? 0 : item.cluster == 'C2' ? 1 : item.cluster == 'C3' ? 2 : 3");
                Add(c, store);
                Connect(c, "Set Inventory", "Central Sterile Store");
                foreach (string cl in new[] { "C1", "C2", "C3", "E" })
                {
                    var lay = Hx.Server("Lay-up " + cl, 2, "Constant~15");
                    Hx.Process(lay, "Theatre Assistants", requirements: new[] { RequirementSettings.Of(1, $"cluster == '{cl}'") });
                    Add(c, lay);
                    Connect(c, "Central Sterile Store", "Lay-up " + cl);
                    var dirty = Queue("Dirty Hold " + cl, 1000000);
                    Hx.Carry(dirty, "Supply Porter", null);
                    Add(c, dirty);
                    Connect(c, "Dirty Hold " + cl, "Decontamination");
                }
                Add(c, Hx.Delay("Decontamination", "Constant~240"));
                Connect(c, "Decontamination", "Central Sterile Store");
            }

            // ── bay labels: each patient carries the id of the bay it occupies in a holding element ──
            // A patient entering takes the lowest free bay of the element (a property per bay, set by a reaction) and
            // gives it back when it leaves; the capacity of the element guarantees one is free. The scenes draw the patient
            // in its bay from this label.
            private void BayLabels()
            {
                foreach (var (name, cap, prefix) in new[] { ("Pre-op Holding", 14, "PO"), ("Paeds Holding", 2, "PH"), ("PACU", 18, "PA"), ("ICU", 4, "IC") })
                {
                    var el = c.Elements.First(e => e.Id == name);
                    for (int b = 1; b <= cap; b++) Hx.Property(el, "bay" + b, 0);
                    string pick = string.Join(" : ", Enumerable.Range(1, cap).Select(b => $"get('{name}', 'bay{b}') == 0 ? '{prefix}{b}'")) + $" : '{prefix}{cap}'";
                    var take = new ReactionConfig("bay_take_" + prefix, name);
                    take.Settings.Signal = SignalKind.ItemEntered;
                    var takeActions = new List<ReactionActionSettings> { new ReactionActionSettings { Kind = ReactionActionKind.SetItemLabel, Name = "bay", Value = pick } };
                    var giveActions = new List<ReactionActionSettings>();
                    for (int b = 1; b <= cap; b++)
                    {
                        takeActions.Add(new ReactionActionSettings { Kind = ReactionActionKind.SetElementProperty, Target = name, Name = "bay" + b, Value = "1", OnlyIf = $"item.bay == '{prefix}{b}'" });
                        giveActions.Add(new ReactionActionSettings { Kind = ReactionActionKind.SetElementProperty, Target = name, Name = "bay" + b, Value = "0", OnlyIf = $"item.bay == '{prefix}{b}'" });
                    }
                    take.Settings.Actions = takeActions;
                    c.Reactions.Add(take);
                    var give = new ReactionConfig("bay_give_" + prefix, name);
                    give.Settings.Signal = SignalKind.ItemExited;
                    give.Settings.Actions = giveActions;
                    c.Reactions.Add(give);
                }
            }

            // ── recovery: PACU, ICU, ward, day-case lounge ──
            private void Recovery()
            {
                var pacu = Hx.Server("PACU", 18, "Expression~item.plos + (item.pathway == 'ward' ? get('PACU', 'wardDelay') : 0)");
                Hx.Property(pacu, "wardDelay", 25);
                pacu.Set("entryLabels", new List<string> { "t_pacu = now()" });
                // the wait on the table: from the case's end until the porter wheels the patient out of the exit bay
                pacu.Set("tallies", new List<string> { "pw = item.t_pick - item.t_exit" });
                // a nurse is secured before the patient leaves the theatre: 1 : 1 for 20 min, then 1 : 2
                Hx.Process(pacu, "PACU Nurses", beforeEntry: true);
                pacu.Set("processBy.holdFor", "Expression~20 + max(0, item.plos - 20) / 2");
                Hx.Carry(pacu, "Theatre Porters", null);
                Hx.Route(pacu, "item.pathway == 'icu' ? 1 : item.pathway == 'daycase' ? 2 : 0");
                Add(c, pacu);
                var ward = Sink("To Ward");
                ward.Set("tallies", new List<string> { "pl = now() - item.t_pacu" });
                Add(c, ward);
                var icu = Hx.Server("ICU", 4, Hx.LogNormal(36 * 60, 24 * 60));
                icu.Set("tallies", new List<string> { "pl = now() - item.t_pacu" });
                Add(c, icu);
                Add(c, Sink("ICU Step-down"));
                var lounge = Hx.Delay("Discharge Lounge", Hx.LogNormal(60, 20));
                lounge.Set("capacity", 16);
                lounge.Set("tallies", new List<string> { "pl = now() - item.t_pacu" });
                Add(c, lounge);
                Add(c, Sink("Home"));
                Connect(c, "PACU", "To Ward");
                Connect(c, "PACU", "ICU");
                Connect(c, "PACU", "Discharge Lounge");
                Connect(c, "ICU", "ICU Step-down");
                Connect(c, "Discharge Lounge", "Home");
            }

            // ── staff: per-cluster crews, the day staff's shift ──
            private void Staff()
            {
                string[][] ByCluster(params (string cl, int n)[] groups)
                    => groups.SelectMany(g => Enumerable.Repeat(new[] { $"cluster = '{g.cl}'" }, g.n)).ToArray();
                Hx.Team(c, "Admin", 2);
                Hx.Team(c, "Pre-op Nurses", 4);
                Hx.Team(c, "Anaesthetic Teams", ByCluster(("C1", 4), ("C2", 4), ("C3", 4)));
                Hx.Team(c, "E Anaesthetists", ByCluster(("E", 1)));
                Hx.Team(c, "Theatre Nurses", ByCluster(("C1", 8), ("C2", 8), ("C3", 8)));
                Hx.Team(c, "E Theatre Nurses", 2);
                // the turnover holds its crew for the whole turn (and after each day's last case), so a cluster of four theatres
                // needs two turns' crews at once: four cleaners (each also serves theatre E), three assistants and one floating
                // cleaner; the design's two cleaners and two assistants per cluster lengthen the turnover to 42 min
                Hx.Team(c, "Theatre Assistants", ByCluster(("C1", 3), ("C2", 3), ("C3", 3), ("E", 1)));
                var cleaners = new List<string[]>();
                foreach (string cl in Clusters)
                    for (int i = 0; i < 4; i++) cleaners.Add(new[] { $"for_{cl} = 1", "for_E = 1", $"cluster = '{cl}'" });
                cleaners.Add(new[] { "for_C1 = 1", "for_C2 = 1", "for_C3 = 1", "for_E = 1", "cluster = 'ANY'" });
                Hx.Team(c, "Cleaners", cleaners.ToArray());
                Hx.Team(c, "Theatre Porters", 4);
                Hx.Team(c, "Supply Porter", 1);
                Hx.Team(c, "PACU Nurses", 9);
                Hx.Team(c, "Surgeons", ByCluster(("C1", 8), ("C2", 8), ("C3", 8), ("E", 2)));
                var day = new DowntimeConfig("Day Staff", "Shift", "Admin", "Pre-op Nurses", "Anaesthetic Teams", "Theatre Nurses");
                day.Set("shiftPattern", "Mon-Fri 06:30-17:00");
                c.Downtimes.Add(day);
            }

            // ── the model KPIs and how they show ──
            private void Kpis()
            {
                var ts = Enumerable.Range(1, 12).Select(T).ToArray();
                string Mean(Func<string, string> term) => "(" + string.Join(" + ", ts.Select(term)) + ") / 12";
                // a weighted mean of a tally statistic over the theatres' exits and the given split values (none counted: 0)
                string Weighted(string tally, string stat, params string[] splits)
                {
                    var parts = ts.SelectMany(k => splits.Select(s => (k, s))).ToArray();
                    string n(string k, string s) => $"stat('Exit {k}', 'tally:{tally}[{s}]:count')";
                    string num = string.Join(" + ", parts.Select(p => $"({n(p.k, p.s)} > 0 ? stat('Exit {p.k}', 'tally:{tally}[{p.s}]:{stat}') * {n(p.k, p.s)} : 0)"));
                    string den = string.Join(" + ", parts.Select(p => n(p.k, p.s)));
                    return $"({num}) / max(1, {den})";
                }
                // the observed sessions and touch time come from tallies, so they cover the run's own window: a study that
                // overrides the horizon or the warm-up reads them right
                string Total(string element, string tally) => "(" + string.Join(" + ", ts.Select(k =>
                    $"(stat('{element} {k}', 'tally:{tally}:count') > 0 ? stat('{element} {k}', 'tally:{tally}:mean') * stat('{element} {k}', 'tally:{tally}:count') : 0)")) + ")";
                string Count(string element) => $"(stat('{element}', 'tally:list1:count') > 0 ? stat('{element}', 'tally:list1:mean') * stat('{element}', 'tally:list1:count') : 0)";
                c.Kpis.Add($"_sessions = {Count("Called In")} + {Count("Did Not Attend")}");
                c.Kpis.Add("_touch = " + Total("Exit", "touch"));
                c.Kpis.Add("first_case_on_time = " + Mean(k => $"stat('Theatre {k}', 'tally:ontime[1]:mean')"));
                c.Kpis.Add("lists_late_30 = " + Mean(k => $"stat('Theatre {k}', 'tally:late30[1]:mean')"));
                c.Kpis.Add("overtime_per_session = " + Weighted("ot", "mean", "last", "only"));
                c.Kpis.Add("sessions_over_30 = " + Weighted("ot30", "mean", "last", "only"));
                // touch time per session: anaesthetic start → out of theatre, less the overtime and the first induction before
                // 08:00 (15 min), over the 420-min session
                c.Kpis.Add("touch_utilization = (_touch / max(1, _sessions) - overtime_per_session - 15) / 420");
                c.Kpis.Add("turnover_median = " + Weighted("to", "p50", "next", "last"));
                c.Kpis.Add("cancelled_dna = stat('Did Not Attend', 'input') / max(1, stat('Elective List', 'output'))");
                c.Kpis.Add("cancelled_overrun = stat('Cancelled - overrun', 'input') / max(1, stat('Elective List', 'output'))");
                c.Kpis.Add("cancelled_no_bed = stat('Cancelled - no bed', 'input') / max(1, stat('Elective List', 'output'))");
                c.Kpis.Add("cancellations = cancelled_dna + cancelled_overrun + cancelled_no_bed");
                c.Kpis.Add("kept_on_table = stat('PACU', 'tally:pw:mean')");
                c.Kpis.Add("pacu_stay = stat('PACU', 'stay_avg')");
                c.KpiDisplay.AddRange(new[]
                {
                    "first_case_on_time: label=\"First case on time\" format=P0 target=0.8 warn=0.6 better=higher",
                    "touch_utilization: label=\"Touch-time utilisation\" format=P1 target=0.85 warn=0.75 better=higher",
                    "turnover_median: label=\"Turnover (median)\" unit=min format=N0 target=30 warn=40 better=lower",
                    "overtime_per_session: label=\"Overtime per session\" unit=min format=N1 target=10 warn=25 better=lower",
                    "cancellations: label=\"Day-of-surgery cancellations\" format=P1 target=0.08 warn=0.1 better=lower",
                    "kept_on_table: label=\"Wait on the table for PACU\" unit=min format=N1 better=lower",
                });
            }

            // ── the Experiment records: levers and named scenarios ──
            private void Experiment()
            {
                c.Levers.AddRange(new[]
                {
                    "ICU.capacity: label=\"ICU beds for surgery\" unit=beds min=2 max=6 group=Beds",
                    "Elective List.properties.firstAdmission: label=\"First admission\" unit=\"min after midnight\" min=390 max=420 step=15 group=Policy",
                    "team:PACU Nurses.members: label=\"PACU nurses\" unit=nurses min=6 max=9 group=Staff",
                    "data:Lists.from: label=\"List order\" options=\"Lists|Lists_LongestFirst|Lists_ShortestFirst\" group=Policy",
                    "data:Set Inventory.from: label=\"Sterile sets\" options=\"Set Inventory|Set Inventory_x1\" group=Sets",
                    "Emergency Queue.properties.eByDay: label=\"Emergency theatre by day\" min=0 max=1 group=Policy",
                });
                c.Scenarios.Add(Hx.Scenario("today", "Today", "The block as built.", true));
                c.Scenarios.Add(Hx.Scenario("longest_first", "Longest first", "Every list ordered longest case first.", false,
                                            "data:Lists.from=Lists_LongestFirst"));
                c.Scenarios.Add(Hx.Scenario("shortest_first", "Shortest first", "Every list ordered shortest case first.", false,
                                            "data:Lists.from=Lists_ShortestFirst"));
                c.Scenarios.Add(Hx.Scenario("fewer_sets", "Fewer sterile sets", "Two thirds of the procedure sets.", false,
                                            "data:Set Inventory.from=Set Inventory_x1"));
                c.Scenarios.Add(Hx.Scenario("no_emergency_theatre_by_day", "No emergency theatre by day",
                                            "Add-ons take a free anaesthetic room of their cluster in session.", false, "Emergency Queue.properties.eByDay=0"));
                c.ExperimentReplications = 10;
            }

            private static string Mu(double mean, double sd)
            {
                double s2 = Math.Log(1 + (sd / mean) * (sd / mean));
                return (Math.Log(mean) - s2 / 2).ToString("0.000000", CultureInfo.InvariantCulture);
            }

            private static string Sigma(double mean, double sd)
                => Math.Sqrt(Math.Log(1 + (sd / mean) * (sd / mean))).ToString("0.000000", CultureInfo.InvariantCulture);
        }
    }
}
