using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SimuLean.Data;
using SimuLean.Serialization;
using SimuLean.Signals;

namespace SimuLean.Testing
{
    // The healthcare showcase's emergency department as a headless reference model: walk-ins and a closed ambulance fleet,
    // triage, resus and majors bays held to the exit, imaging trips by porters, fast track, boarding against an offer of
    // ward beds that expire, staff on rosters. Synthetic data only: published ranges and engineering estimates inside them,
    // no hospital's data. Time unit: minutes; t 0 is a Monday 00:00.
    public static partial class ReferenceModels
    {
        /// <summary>The horizon of <c>emergency_department</c> in the regression net (no warm-up): two days keep every piece
        /// working — both arrival streams through the whole day profile, the ambulance loop through both bays, every roster's
        /// shift changes, the bays' turnaround, the imaging trips, fast track opening and closing, boarding against expiring
        /// ward beds — while the suites that run every reference model stay fast. The design study (16 days, 2 warm-up) is
        /// <see cref="EmergencyDepartment"/> with its defaults, run on demand.</summary>
        public const double EmergencyDepartmentGateHorizon = 2 * 1440;

        /// <summary>
        /// The emergency department of the healthcare showcase (100 attendances a day). <b>Arrivals</b>: walk-ins (80 a day)
        /// and ambulance calls (20 a day) on one hourly profile (peak / trough 3.9), each with its acuity L1–L5, stream (resus,
        /// majors, fast track), tests (CT, X-ray, bloods), admission and patience (lognormal, median 120 min). <b>Ambulances</b>:
        /// a closed fleet of 6 — a call takes a free vehicle (scene and drive 25 / 10 min), it drives in, backs into the less
        /// busy of two bays, is unloaded (2 min), the paramedic crew takes the stretcher to the hand-over (held until
        /// <i>Handover Done</i>), the vehicle turns round (20 / 10) and drives back. <b>Walk-ins</b>: registration line,
        /// reception, triage waiting (reneging on patience), triage (2 rooms). <b>Resus</b> 2 bays, <b>majors</b> 14 bays
        /// (acuity first): assessment by a doctor, results (bloods, imaging reports), treatment by a
        /// nurse, review; imaging trips (CT, X-ray) carried by porters with the bay kept. <b>Fast track</b> 3 rooms 08:00–23:00
        /// (property <c>fastTrack</c> on <i>Triage</i>; minors go to majors otherwise). <b>Boarding</b>: an admitted patient
        /// is matched with an offered ward bed (32.5 a day from the table <c>WardBeds</c>, gone to another ward after 4 h), the
        /// bed is prepared (75 / 50) and a porter takes the patient up. <b>Bays</b>: each is a token (label <c>bay</c>, the
        /// bay a scene draws the patient in) the patient carries from its allocation to the exit, where an HCA turns the bay
        /// round (10 min) before it is free again; a waiting queue lets a patient go for each bay that comes free.
        /// <b>Staff</b> on rosters (shift downtimes on member groups): doctors 4 day / 3 evening / 2 night, triage nurses
        /// 2 / 1, majors nurses 6 / 4, receptionists 2 / 1, fast-track clinicians 08:00–24:00. KPIs read the tallies
        /// and the team statistics; the Experiment records are the design's levers and scenarios.
        /// </summary>
        /// <param name="horizon">The run's end (minutes).</param>
        /// <param name="warmup">The warm-up (minutes).</param>
        public static SimulationConfig EmergencyDepartment(double horizon = 16 * 1440, double warmup = 2 * 1440)
            => new EmergencyDepartmentBuilder(horizon, warmup).Build();

        private sealed class EmergencyDepartmentBuilder
        {
            // the hourly arrival profile (relative), peak / trough 3.9
            private static readonly double[] Profile =
                { 3.0, 2.5, 2.1, 1.8, 1.6, 1.6, 1.9, 2.8, 4.3, 5.6, 6.2, 6.3, 6.2, 5.9, 5.7, 5.6, 5.5, 5.4, 5.3, 4.9, 4.6, 4.2, 3.7, 3.3 };
            private const int Bays = 14;
            private const string ResusRoute = "item.stream == 'resus' && (content('Free Resus Bays') + content('Resus Allocation') > 0 || content('Resus Waiting') < 4)";

            private readonly double horizon, warmup;
            private readonly SimulationConfig c;
            private double span;

            public EmergencyDepartmentBuilder(double horizon, double warmup)
            {
                this.horizon = horizon;
                this.warmup = warmup;
                c = New(2601, horizon);
            }

            public SimulationConfig Build()
            {
                c.TimeUnitSeconds = 60;
                c.StartDateTime = "2026-01-05 00:00";
                c.WarmupTime = warmup;
                var wardBeds = Hx.ShowcaseTable("WardBeds", "Emergency_Department/WardBeds.csv");
                c.Tables.Add(wardBeds);
                // the arrival profile covers the ward-bed table's days as well as the horizon: a study that runs longer than
                // the model was built for (a horizon override) still has its arrivals, up to where the bed offer ends
                span = Math.Max(horizon, Hx.LastTime(wardBeds, "Start"));
                WalkIns();
                Ambulances();
                BayTokens();
                Resus();
                Majors();
                Imaging();
                FastTrack();
                Boarding();
                Exit();
                Staff();
                Walking.Apply(c, Walking.EmergencyDepartment);
                Kpis();
                Experiment();
                return c;
            }

            private ElementConfig Arrivals(string name, double perDay, string mode)
            {
                double sum = Profile.Sum();
                var periods = new List<RatePeriodSettings>();
                int days = (int)Math.Ceiling(span / 1440) + 1;
                for (int d = 0; d < days; d++)
                    for (int h = 0; h < 24; h++)
                        periods.Add(RatePeriodSettings.Of((d * 24 + h) * 60, perDay * Profile[h] / sum / 60));
                var e = El(name, "Source");
                e.Set("mode", "RateTable");
                e.Set("ratePeriods", periods);
                e.Set("createLabels", new List<string>
                {
                    "acuity = pick(0.015, 1, 0.155, 2, 0.50, 3, 0.30, 4, 0.03, 5)",
                    "stream = acuity == 1 ? 'resus' : acuity == 2 ? pick(0.3, 'resus', 0.7, 'majors') : acuity == 3 ? 'majors' : 'ft'",
                    $"mode = '{mode}'", "t_arr = now()",
                    "ct = rand() < (stream == 'resus' ? 0.6 : stream == 'majors' ? 0.3 : 0) ? 1 : 0",
                    "xr = rand() < (stream == 'majors' ? 0.35 : stream == 'ft' ? 0.4 : 0) ? 1 : 0",
                    "bloods = rand() < (stream == 'resus' ? 1 : stream == 'majors' ? 0.7 : 0) ? 1 : 0",
                    "admit = rand() < (stream == 'resus' ? 0.85 : acuity == 2 ? 0.5 : acuity == 3 ? 0.28 : 0.01) ? 1 : 0",
                    "patience = lognormal(4.787492, 0.6)",
                    "t_img = 0", "rep = 0", "t_ass = 0", "bl_t = 0", "t_doc = 0", "t_dec = 0", "ct_done = 0", "xr_done = 0", "area = 'none'",
                });
                Add(c, e);
                return e;
            }

            // ── walk-ins: registration, reception, triage ──
            private void WalkIns()
            {
                Arrivals("Walk-ins", 80, "walk");
                Add(c, Queue("Registration Line", 6));
                var rec = Hx.Server("Reception", 2, "Triangular~2~3~6");
                Hx.Process(rec, "Receptionists", beforeEntry: true);
                Add(c, rec);
                var tw = Queue("Triage Waiting", 8);
                Hx.Renege(tw, "item.patience");
                Add(c, tw);
                var tri = Hx.Server("Triage", 2, "Triangular~3~5~10");
                Hx.Process(tri, "Triage Nurses", beforeEntry: true, priority: "2");
                Hx.Property(tri, "fastTrack", 1);
                tri.Set("tallies", new List<string> { "t15 = (now() - item.t_arr) <= 15 ? 1 : 0", "wait_tri = now() - item.t_arr" });
                // resus → Resus Waiting; majors → Waiting for Majors; minors → fast track while it is open (08:00–23:00), else majors
                Hx.Route(tri, $"({ResusRoute}) ? 0 : item.stream != 'ft' ? 1 : (get('Triage', 'fastTrack') == 1 && (now() % 1440) >= 480 && (now() % 1440) < 1380 ? 2 : 1)");
                Add(c, tri);
                Hx.Chain(c, "Walk-ins", "Registration Line", "Reception", "Triage Waiting", "Triage");
                Connect(c, "Triage", "Resus Waiting");
                Connect(c, "Triage", "Waiting for Majors");
                Connect(c, "Triage", "FT Waiting");
            }

            // ── ambulances: the calls take a vehicle of a closed fleet, which backs into a bay, is unloaded and drives back ──
            private void Ambulances()
            {
                Arrivals("Ambulances", 20, "amb");
                Add(c, Queue("Calls", 1000000));
                var fleet = El("Ambulance Fleet", "Source");
                fleet.Set("mode", "Schedule");
                fleet.Set("arrivalsTable", new Dictionary<string, List<string>>
                {
                    ["Time"] = new List<string> { "0" }, ["Name"] = new List<string> { "Ambulance" }, ["Q"] = new List<string> { "6" },
                });
                fleet.Set("createLabels", new List<string> { "kind = 'vehicle'" });
                Add(c, fleet);
                Add(c, Queue("Ambulance Station", 1000000));
                // the vehicle (main) takes one call: to the scene, on scene and back with the patient
                var dispatch = El("Ambulance Dispatch", "Combiner");
                dispatch.Set("requirements", new[] { 1 });
                dispatch.Set("batchMode", true);
                dispatch.Set("capacity", 1000);
                dispatch.Set("inputOrder", new List<string> { "Ambulance Station", "Calls" });
                dispatch.Set("delayStrategy", Hx.LogNormal(25, 10));
                Add(c, dispatch);
                var road = Hx.Delay("Ambulance Road In", "Constant~" + Hx.N(40.0 / 60));
                // to the bay with the fewer vehicles in its back-in, unloading and turnaround
                Hx.Route(road, "(content('Back In A1') + content('Ambulance Bay A1') + content('Turnaround A1')) <= "
                               + "(content('Back In A2') + content('Ambulance Bay A2') + content('Turnaround A2')) ? 0 : 1");
                Add(c, road);
                Hx.Chain(c, "Ambulances", "Calls", "Ambulance Dispatch");
                Hx.Chain(c, "Ambulance Fleet", "Ambulance Station", "Ambulance Dispatch", "Ambulance Road In");
                foreach (string k in new[] { "A1", "A2" })
                {
                    var back = Hx.Delay("Back In " + k, "Constant~0.75");
                    back.Set("capacity", 1);
                    Add(c, back);
                    var bay = El("Ambulance Bay " + k, "Separator");
                    bay.Set("mode", "Unpack");
                    bay.Set("capacity", 1);
                    bay.Set("processTime", "Constant~2");
                    Add(c, bay);
                    var turn = Hx.Delay("Turnaround " + k, Hx.LogNormal(20, 10));
                    turn.Set("capacity", 1);
                    Add(c, turn);
                    var pull = Hx.Delay("Pull Out " + k, "Constant~0.5");
                    pull.Set("capacity", 1);
                    Add(c, pull);
                    Hx.Chain(c, "Ambulance Road In", "Back In " + k, "Ambulance Bay " + k);
                    Connect(c, "Ambulance Bay " + k, "Crew Takes Patient");
                    c.Connections.Add(new ConnectionConfig("Ambulance Bay " + k, "Turnaround " + k, "PortOutput") { Port = "empties" });
                    Hx.Chain(c, "Turnaround " + k, "Pull Out " + k, "Ambulance Road Out");
                }
                Add(c, Hx.Delay("Ambulance Road Out", "Constant~" + Hx.N(40.0 / 60)));
                Add(c, Hx.Delay("Ambulance Return", Hx.LogNormal(20, 8)));
                Hx.Chain(c, "Ambulance Road Out", "Ambulance Return", "Ambulance Station");

                // the crew takes the stretcher off at the ramp and stays with the patient until the hand-over is done; the
                // unloading counts in the hand-over time
                var crew = Hx.Server("Crew Takes Patient", 2, "Constant~0");
                crew.Set("entryLabels", new List<string> { "t_arr = now() - 2.67" });
                Hx.Process(crew, "Paramedics", beforeEntry: true, releaseAt: "Handover Done");
                Add(c, crew);
                Add(c, Queue("Handover Waiting", 2));
                var ho = Hx.Server("Ambulance Handover", 2, "Triangular~4~6~10");
                Hx.Process(ho, "Triage Nurses", beforeEntry: true, priority: "3");
                Add(c, ho);
                var done = Hx.Delay("Handover Done", "Constant~0");
                done.Set("tallies", new List<string> { "ho = now() - item.t_arr", "ho30 = (now() - item.t_arr) > 30 ? 1 : 0" });
                Hx.Route(done, $"({ResusRoute}) ? 0 : 1");
                Add(c, done);
                Hx.Chain(c, "Crew Takes Patient", "Handover Waiting", "Ambulance Handover", "Handover Done");
                Connect(c, "Handover Done", "Resus Waiting");
                Connect(c, "Handover Done", "Waiting for Majors");
            }

            // ── the bays: one token per bay (label bay = its place), free in its area's queue until a patient takes it; a
            //    patient's bay is the token it carries, given back at the exit and turned round by an HCA before it is free ──
            private void BayTokens()
            {
                var rows = new List<(string type, string bay)>();
                for (int b = 1; b <= Bays; b++) rows.Add(("Majors Bay", "B" + b));
                for (int r = 1; r <= 2; r++) rows.Add(("Resus Bay", "R" + r));
                var tokens = El("Bay Tokens", "Source");
                tokens.Set("mode", "Schedule");
                tokens.Set("arrivalsTable", new Dictionary<string, List<string>>
                {
                    ["Time"] = rows.Select(_ => "0").ToList(), ["Name"] = rows.Select(r => r.type).ToList(),
                    ["Q"] = rows.Select(_ => "1").ToList(), ["bay"] = rows.Select(r => r.bay).ToList(),
                });
                Hx.Route(tokens, "item.type == 'Resus Bay' ? 1 : 0");
                Add(c, tokens);
                Add(c, Queue("Free Majors Bays", Bays));
                Add(c, Queue("Free Resus Bays", 2));
                var turn = Hx.Server("Bay Turnaround", Bays + 2, "Constant~10");
                Hx.Process(turn, "HCAs", priority: "1");
                Hx.Route(turn, "item.type == 'Resus Bay' ? 1 : 0");
                Add(c, turn);
                Connect(c, "Bay Tokens", "Free Majors Bays");
                Connect(c, "Bay Tokens", "Free Resus Bays");
                Connect(c, "Bay Turnaround", "Free Majors Bays");
                Connect(c, "Bay Turnaround", "Free Resus Bays");
            }

            // ── resus: 2 bays held from allocation to the exit ──
            private void Resus()
            {
                var rw = Queue("Resus Waiting", 4);
                rw.Set("offerSort", "acuity, t_arr");
                Add(c, rw);
                Hx.BayMatch(c, "Resus Allocation", rw, "Free Resus Bays", "resus");
                var care = Hx.Server("Resus Care", 2, Hx.LogNormal(90, 30));
                Hx.Process(care, "ED Doctors", beforeEntry: true, priority: "10",
                           requirements: new[] { RequirementSettings.Of(1, team: "ED Doctors"), RequirementSettings.Of(2, team: "Resus Nurses") });
                care.Set("processBy.holdFor", "Constant~60");
                care.Set("entryLabels", new List<string> { "t_doc = now()" });
                care.Set("exitLabels", new List<string> { "t_dec = now()" });
                Hx.Route(care, "item.ct == 1 ? 0 : item.admit == 1 ? 1 : 2");
                Add(c, care);
                Hx.Chain(c, "Resus Waiting", "Resus Allocation", "Resus Care");
                Connect(c, "Free Resus Bays", "Resus Allocation");
                Connect(c, "Resus Care", "To Imaging");
                Connect(c, "Resus Care", "Boarding");
                Connect(c, "Resus Care", "Departure");
            }

            // ── majors: 14 bays held from allocation to the exit, acuity first ──
            private void Majors()
            {
                var wfm = Queue("Waiting for Majors", 20);
                wfm.Set("offerSort", "acuity, t_arr");
                // ambulance patients never leave; a walk-in leaves when its patience is used up
                Hx.Renege(wfm, "item.mode == 'amb' ? 1000000 : max(1, item.patience - (now() - item.t_arr))");
                Add(c, wfm);
                Hx.BayMatch(c, "Bay Allocation", wfm, "Free Majors Bays", "majors");
                var ad = Queue("Awaiting Doctor", Bays);
                ad.Set("offerSort", "acuity, t_arr");
                Add(c, ad);
                var ass = Hx.Server("Majors Assessment", Bays, Hx.LogNormal(20, 8));
                Hx.Process(ass, "ED Doctors", beforeEntry: true, priority: "6 - item.acuity");
                ass.Set("entryLabels", new List<string> { "t_doc = now()" });
                ass.Set("exitLabels", new List<string> { "t_ass = now()", $"bl_t = item.bloods == 1 ? {Hx.LogNormalExpr(60, 20)} : 0" });
                Hx.Route(ass, "item.ct == 1 || item.xr == 1 ? 0 : 1");
                Add(c, ass);
                Add(c, Hx.Delay("Awaiting Results", "Expression~max(0, item.bl_t - (now() - item.t_ass), item.rep - (now() - item.t_img))"));
                var treat = Hx.Server("Treatment", Bays, Hx.LogNormal(75, 40));
                Hx.Process(treat, "Majors Nurses", priority: "6 - item.acuity");
                treat.Set("processBy.holdFor", "Triangular~10~15~25");
                Add(c, treat);
                var review = Hx.Server("Review", Bays, "Constant~15");
                Hx.Process(review, "ED Doctors", priority: "6 - item.acuity");
                review.Set("exitLabels", new List<string> { "t_dec = now()" });
                Hx.Route(review, "item.admit == 1 ? 0 : 1");
                Add(c, review);
                Hx.Chain(c, "Waiting for Majors", "Bay Allocation", "Awaiting Doctor", "Majors Assessment", "To Imaging");
                Connect(c, "Free Majors Bays", "Bay Allocation");
                Connect(c, "Majors Assessment", "Awaiting Results");
                Hx.Chain(c, "Awaiting Results", "Treatment", "Review", "Boarding");
                Connect(c, "Review", "Departure");
            }

            // ── imaging: CT and X-ray, the trips carried by porters (the bay is kept) ──
            private void Imaging()
            {
                var to = Hx.Delay("To Imaging", "Constant~0");
                Hx.Carry(to, "Porters", null, "6 - item.acuity");
                Hx.Route(to, "item.ct == 1 ? 0 : 1");
                Add(c, to);
                var cw = Queue("CT Waiting", 2);
                cw.Set("offerSort", "acuity, t_arr");
                Add(c, cw);
                var ct = Hx.Server("CT", 1, "Constant~15");
                Hx.Process(ct, "Radiographers", requirements: new[] { RequirementSettings.Of(1, "skill == 'ct'") });
                ct.Set("exitLabels", new List<string> { "ct_done = 1", "t_img = now()", "rep = 45" });
                Hx.Carry(ct, "Porters", null, "6 - item.acuity");
                Hx.Route(ct, "item.stream == 'resus' ? (item.admit == 1 ? 2 : 3) : item.xr == 1 ? 0 : 1");
                Add(c, ct);
                var xw = Queue("X-ray Waiting", 2);
                xw.Set("offerSort", "acuity, t_arr");
                Add(c, xw);
                var xr = Hx.Server("X-ray", 1, "Constant~10");
                Hx.Process(xr, "Radiographers", requirements: new[] { RequirementSettings.Of(1, "skill == 'xr'") });
                xr.Set("exitLabels", new List<string> { "rep = item.ct_done == 1 ? max(30, 45 - (now() - item.t_img)) : 30", "t_img = now()", "xr_done = 1" });
                Hx.Route(xr, "item.area == 'ft' ? 1 : 0");
                Add(c, xr);
                var back = Hx.Delay("X-ray Return", "Constant~0");
                Hx.Carry(back, "Porters", null, "6 - item.acuity");
                Add(c, back);
                Connect(c, "To Imaging", "CT Waiting");
                Connect(c, "To Imaging", "X-ray Waiting");
                Connect(c, "CT Waiting", "CT");
                Connect(c, "CT", "X-ray Waiting");
                Connect(c, "CT", "Awaiting Results");
                Connect(c, "CT", "Boarding");
                Connect(c, "CT", "Departure");
                Connect(c, "X-ray Waiting", "X-ray");
                Connect(c, "X-ray", "X-ray Return");
                Connect(c, "X-ray", "FT Waiting");
                Connect(c, "X-ray Return", "Awaiting Results");
            }

            // ── fast track: see and treat, X-ray once and back to the fast-track waiting first ──
            private void FastTrack()
            {
                var fw = Queue("FT Waiting", 8);
                fw.Set("offerSort", "xr_done desc, t_arr");
                fw.Set("entryLabels", new List<string> { "area = 'ft'" });
                Hx.Renege(fw, "item.xr_done == 1 ? 1000000 : max(1, item.patience - (now() - item.t_arr))");
                Add(c, fw);
                var ft = Hx.Server("Fast Track", 3,
                    $"Expression~item.xr == 1 && item.xr_done == 0 ? {Hx.LogNormalExpr(12, 5)} : item.xr_done == 1 ? {Hx.LogNormalExpr(20, 10)} : {Hx.LogNormalExpr(32, 12)}");
                Hx.Process(ft, "FT Clinicians", beforeEntry: true);
                ft.Set("entryLabels", new List<string> { "t_doc = item.t_doc > 0 ? item.t_doc : now()" });
                Hx.Route(ft, "item.xr == 1 && item.xr_done == 0 ? 0 : 1");
                Add(c, ft);
                Connect(c, "FT Waiting", "Fast Track");
                Connect(c, "Fast Track", "X-ray Waiting");
                Connect(c, "Fast Track", "Departure");
            }

            // ── boarding: an admitted patient waits in its bay for an offered ward bed, which is prepared ──
            private void Boarding()
            {
                var board = Queue("Boarding", 1000000);
                board.Set("offerSort", "acuity, t_dec");
                Add(c, board);
                var beds = El("Ward Bed Release", "Source");
                beds.Set("mode", "RateTable");
                beds.Set("dataTable", "WardBeds");
                beds.Set("createLabels", new List<string> { "bed = 1" });
                Add(c, beds);
                // a bed not taken within 4 h is given to another ward
                var free = Queue("Free Ward Beds", 1000000);
                free.Set("maxWait", "240");
                free.Set("onTimeout", "Reroute");
                free.Set("timeoutTarget", "Beds Taken Elsewhere");
                Add(c, free);
                Add(c, Sink("Beds Taken Elsewhere"));
                var match = El("Ward Bed Match", "Combiner");
                match.Set("requirements", new[] { 1 });
                match.Set("capacity", 30);
                match.Set("inputOrder", new List<string> { "Boarding", "Free Ward Beds" });
                match.Set("delayStrategy", "Constant~0");
                Add(c, match);
                Add(c, Hx.Server("Bed Preparation", 30, Hx.LogNormal(75, 50)));
                var transfer = Hx.Delay("Ward Transfer", "Constant~0");
                Hx.Carry(transfer, "Porters", null, "1");
                Add(c, transfer);
                Hx.Chain(c, "Ward Bed Release", "Free Ward Beds", "Ward Bed Match");
                Hx.Chain(c, "Boarding", "Ward Bed Match", "Bed Preparation", "Ward Transfer", "Departure");
            }

            // ── departure: the patient-flow KPIs; a bay patient gives its bay back (turned round by an HCA) on the way out ──
            private void Exit()
            {
                var dep = Hx.Delay("Departure", "Constant~0");
                dep.Set("tallies", new List<string>
                {
                    "los = now() - item.t_arr", "in4 = (now() - item.t_arr) <= 240 ? 1 : 0", "board = now() - item.t_dec", "d2d = item.t_doc - item.t_arr",
                });
                dep.Set("tallySplit", "admit");
                // a patient with a bay gives it back on the way out; a fast-track patient never had one
                Hx.Route(dep, "has(item.bay) ? 0 : 1");
                Add(c, dep);
                // the patient leaves its bay: the bay's token goes to be turned round, the patient on to the exit
                var release = El("Bay Release", "Separator");
                release.Set("mode", "Unpack");
                release.Set("capacity", 1000);
                release.Set("processTime", "Constant~0");
                Hx.Route(release, $"{Hx.IsBayToken} ? 0 : 1");
                Add(c, release);
                var exit = Hx.Delay("ED Exit", "Constant~0");
                exit.Set("tallies", new List<string> { "d2d = item.t_doc - item.t_arr", "los = now() - item.t_arr" });
                exit.Set("tallySplit", "stream");
                Hx.Route(exit, "item.admit == 1 ? 1 : 0");
                Add(c, exit);
                Add(c, Sink("Discharged"));
                Add(c, Sink("To Ward"));
                var lwbs = Sink("Left Without Being Seen");
                lwbs.Set("tallies", new List<string> { "w = now() - item.t_arr", "lw = 1" });
                lwbs.Set("tallySplit", "acuity");
                Add(c, lwbs);
                Connect(c, "Departure", "Bay Release");
                Connect(c, "Departure", "ED Exit");
                Connect(c, "Bay Release", "Bay Turnaround");
                Connect(c, "Bay Release", "ED Exit");
                Connect(c, "ED Exit", "Discharged");
                Connect(c, "ED Exit", "To Ward");
            }

            // ── staff: rostered groups of one team (shift downtimes on member groups) ──
            private void Staff()
            {
                Hx.Team(c, "ED Doctors", ("Day", 4), ("Evening", 3), ("Night", 2));
                Hx.Roster(c, "ED Doctors", "Day", "Mon-Sun 08:00-18:00");
                Hx.Roster(c, "ED Doctors", "Evening", "Mon-Sun 18:00-24:00");
                Hx.Roster(c, "ED Doctors", "Night", "Mon-Sun 00:00-08:00");
                Hx.Team(c, "Triage Nurses", ("Day", 2), ("Night", 1));
                Hx.Roster(c, "Triage Nurses", "Day", "Mon-Sun 08:00-20:00");
                Hx.Roster(c, "Triage Nurses", "Night", "Mon-Sun 20:00-08:00");
                Hx.Team(c, "Majors Nurses", ("Day", 6), ("Night", 4));
                Hx.Roster(c, "Majors Nurses", "Day", "Mon-Sun 08:00-20:00");
                Hx.Roster(c, "Majors Nurses", "Night", "Mon-Sun 20:00-08:00");
                Hx.Team(c, "Receptionists", ("Day", 2), ("Night", 1));
                Hx.Roster(c, "Receptionists", "Day", "Mon-Sun 08:00-20:00");
                Hx.Roster(c, "Receptionists", "Night", "Mon-Sun 20:00-08:00");
                Hx.Team(c, "FT Clinicians", ("Day", 2));
                Hx.Roster(c, "FT Clinicians", "Day", "Mon-Sun 08:00-24:00");
                Hx.Team(c, "Resus Nurses", 2);
                Hx.Team(c, "Porters", 2);
                Hx.Team(c, "HCAs", 2);
                Hx.Team(c, "Paramedics", 6);
                Hx.Team(c, "Radiographers", new[] { "skill = 'xr'" }, new[] { "skill = 'ct'" });
            }

            // ── the model KPIs and how they show ──
            private void Kpis()
            {
                c.Kpis.Add("triage_within_15 = stat('Triage', 'tally:t15:mean')");
                c.Kpis.Add("door_to_doctor = stat('ED Exit', 'tally:d2d[majors]:p50')");
                c.Kpis.Add("los_median = stat('Departure', 'tally:los:p50')");
                c.Kpis.Add("los_discharged = stat('Departure', 'tally:los[0]:p50')");
                c.Kpis.Add("los_admitted = stat('Departure', 'tally:los[1]:p50')");
                c.Kpis.Add("within_4h = stat('Departure', 'tally:in4:mean')");
                c.Kpis.Add("lwbs = stat('Left Without Being Seen', 'input') / max(1, stat('Walk-ins', 'output') + stat('Ambulances', 'output'))");
                c.Kpis.Add("boarding_median = stat('Departure', 'tally:board[1]:p50')");
                // a bay is occupied from the patient's allocation until its turnaround ends: its token is neither free nor in
                // the allocation (where it waits for its patient)
                c.Kpis.Add($"bay_occupancy = 1 - (stat('Free Majors Bays', 'content_avg') + stat('Bay Allocation', 'content_avg')) / {Bays}");
                // on-shift utilisation of the doctors: their busy hours over the hours rostered on — the day group (10 h) is the
                // lever and the evening (3 × 6 h) and night (2 × 8 h) groups are fixed, so the rostered hours follow the team's
                // size and the KPI holds for any day count (naming members would break when the lever changes them)
                c.Kpis.Add("doctor_utilization_onshift = team('ED Doctors', 'utilization') * team('ED Doctors', 'members') * 24"
                           + " / max(1, 10 * (team('ED Doctors', 'members') - 5) + 3 * 6 + 2 * 8)");
                c.Kpis.Add("handover_over_30 = stat('Handover Done', 'tally:ho30:mean')");
                c.Kpis.Add("admitted_share = stat('To Ward', 'input') / max(1, stat('To Ward', 'input') + stat('Discharged', 'input'))");
                c.KpiDisplay.AddRange(new[]
                {
                    "triage_within_15: label=\"Triage within 15 min\" format=P1 target=0.95 warn=0.9 better=higher",
                    "door_to_doctor: label=\"Door to doctor, majors (median)\" unit=min format=N0 target=20 warn=30 better=lower",
                    "within_4h: label=\"Within 4 hours\" format=P1 target=0.75 warn=0.65 better=higher",
                    "lwbs: label=\"Left without being seen\" format=P1 target=0.02 warn=0.03 better=lower",
                    "boarding_median: label=\"Boarding (median)\" unit=min format=N0 target=100 warn=120 better=lower",
                    "bay_occupancy: label=\"Majors bay occupancy\" format=P0",
                    "doctor_utilization_onshift: label=\"Doctors busy on shift\" format=P0",
                });
            }

            // ── the Experiment records: levers and named scenarios ──
            private void Experiment()
            {
                c.Levers.AddRange(new[]
                {
                    "team:ED Doctors.members[roster=Day]: label=\"Doctors, day shift\" unit=doctors min=2 max=6 group=Staff",
                    "team:Triage Nurses.members[roster=Day]: label=\"Triage nurses, day shift\" unit=nurses min=1 max=2 group=Staff",
                    "Ward Bed Release.demandFactor: label=\"Ward beds offered\" unit=× min=1 max=1.2 step=0.05 group=Wards",
                    "Triage.properties.fastTrack: label=\"Fast track open\" min=0 max=1 group=Policy",
                });
                c.Scenarios.Add(Hx.Scenario("today", "Today", "The department as built.", true));
                c.Scenarios.Add(Hx.Scenario("fast_track_closed", "Fast track closed", "Minors wait for a majors bay all day.", false,
                                            "Triage.properties.fastTrack=0"));
                c.Scenarios.Add(Hx.Scenario("winter_surge", "Winter surge", "20 % more walk-ins and ambulances.", false,
                                            "Walk-ins.demandFactor=1.2", "Ambulances.demandFactor=1.2"));
                c.Scenarios.Add(Hx.Scenario("winter_surge_ft_closed", "Winter surge, fast track closed", "The surge with no fast track.", false,
                                            "Walk-ins.demandFactor=1.2", "Ambulances.demandFactor=1.2", "Triage.properties.fastTrack=0"));
                c.ExperimentReplications = 10;
            }
        }

        // Helpers of the healthcare showcase models.
        private static class Hx
        {
            private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

            public static string N(double v) => v.ToString("0.######", Inv);

            // a lognormal of the given mean and standard deviation, as the sampler's parameters (mu, sigma of the log)
            private static (double mu, double s) Log(double mean, double sd)
            {
                double s2 = Math.Log(1 + (sd / mean) * (sd / mean));
                return (Math.Round(Math.Log(mean) - s2 / 2, 6), Math.Round(Math.Sqrt(s2), 6));
            }

            public static string LogNormal(double mean, double sd)
            {
                var (mu, s) = Log(mean, sd);
                return "LogNormal~" + N(mu) + "~" + N(s);
            }

            public static string LogNormalExpr(double mean, double sd)
            {
                var (mu, s) = Log(mean, sd);
                return "lognormal(" + mu.ToString("0.000000", Inv) + ", " + s.ToString("0.000000", Inv) + ")";
            }

            public static ElementConfig Server(string id, int capacity, string time)
            {
                var e = El(id, "MultiServer");
                e.Set("capacity", capacity);
                e.Set("delayStrategy", time);
                return e;
            }

            /// <summary>An item that is a bay's token (not a patient).</summary>
            public const string IsBayToken = "(item.type == 'Majors Bay' || item.type == 'Resus Bay')";

            // a patient takes a free bay: its waiting queue lets one patient go for each bay token that comes free (a credit is
            // kept while no patient waits, so the credits are the free bays), and the patient is matched with its area's
            // token, which rides with it and gives it its bay label. The patients wait, in their order and with their
            // patience, in the queue, never in the match.
            public static void BayMatch(SimulationConfig c, string id, ElementConfig patients, string tokens, string area)
            {
                patients.Set("gated", true);
                var free = new ReactionConfig("bay_free_" + area, tokens);
                free.Settings.Signal = SignalKind.ItemEntered;
                free.Settings.Actions = new List<ReactionActionSettings>
                {
                    new ReactionActionSettings { Kind = ReactionActionKind.Release, Target = patients.Id },
                };
                c.Reactions.Add(free);
                var e = El(id, "Combiner");
                e.Set("requirements", new[] { 1 });
                e.Set("batchMode", true);
                e.Set("copyComponentLabels", true);
                e.Set("capacity", 1);
                e.Set("inputOrder", new List<string> { patients.Id, tokens });
                e.Set("delayStrategy", "Constant~0");
                e.Set("exitLabels", new List<string> { $"area = '{area}'" });
                Add(c, e);
            }

            public static ElementConfig Delay(string id, string time)
            {
                var e = El(id, "Delay");
                e.Set("delayStrategy", time);
                return e;
            }

            public static void Process(ElementConfig e, string team, bool beforeEntry = false, string priority = null, string releaseAt = null,
                                       RequirementSettings[] requirements = null)
            {
                e.Set("processBy.team", team);
                if (beforeEntry) e.Set("processBy.acquireBeforeEntry", true);
                if (priority != null) e.Set("processBy.priority", priority);
                if (releaseAt != null)
                {
                    e.Set("processBy.release", "AtElement");
                    e.Set("processBy.releaseAt", releaseAt);
                }
                if (requirements != null) e.Set("processBy.requirements", new List<RequirementSettings>(requirements));
            }

            // a carry by a team; travel null = the team walks it (its speed over the distance)
            public static void Carry(ElementConfig e, string team, string travel, string priority = null)
            {
                e.Set("transportBy.team", team);
                if (travel != null) e.Set("transportBy.travelTime", travel);
                if (priority != null) e.Set("transportBy.priority", priority);
            }

            public static void Route(ElementConfig e, string expression)
            {
                e.Set("outputStrategy.strategyType", "Expression");
                e.Set("outputStrategy.routingExpression", expression);
            }

            // a queue whose items leave for Left Without Being Seen when their wait passes the expression
            public static void Renege(ElementConfig e, string maxWait)
            {
                e.Set("maxWait", maxWait);
                e.Set("onTimeout", "Reroute");
                e.Set("timeoutTarget", "Left Without Being Seen");
            }

            public static void Property(ElementConfig e, string name, double value)
            {
                var list = e.Get<List<PropertySettings>>("properties") ?? new List<PropertySettings>();
                list.Add(new PropertySettings { Name = name, Kind = PropertyValueKind.Number, Value = value });
                e.Set("properties", list);
            }

            public static void Chain(SimulationConfig c, params string[] ids)
            {
                for (int i = 0; i + 1 < ids.Length; i++) Connect(c, ids[i], ids[i + 1]);
            }

            public static ResourceTeamConfig Team(SimulationConfig c, string id, int members)
            {
                var t = new ResourceTeamConfig { Id = id, Name = id, RequestOrder = "|priority desc" };
                for (int i = 1; i <= members; i++) t.Members.Add(new ResourceMemberConfig { Name = id + " " + i });
                c.ResourceTeams.Add(t);
                return t;
            }

            // a team of members with the given properties, one member per array
            public static ResourceTeamConfig Team(SimulationConfig c, string id, params string[][] members)
            {
                var t = new ResourceTeamConfig { Id = id, Name = id, RequestOrder = "|priority desc" };
                for (int i = 0; i < members.Length; i++)
                    t.Members.Add(new ResourceMemberConfig { Name = id + " " + (i + 1), Properties = new List<string>(members[i]) });
                c.ResourceTeams.Add(t);
                return t;
            }

            // a team of rostered groups: each group's members carry roster = '<group>'
            public static ResourceTeamConfig Team(SimulationConfig c, string id, params (string roster, int count)[] groups)
                => Team(c, id, groups.SelectMany(g => Enumerable.Repeat(new[] { $"roster = '{g.roster}'" }, g.count)).ToArray());

            // the group's shift: its members are off outside the pattern (a member at work finishes the patient first)
            public static void Roster(SimulationConfig c, string team, string roster, string pattern)
            {
                var d = new DowntimeConfig($"Roster {team} {roster}", "Shift", $"{team}[roster == '{roster}']");
                d.Set("shiftPattern", pattern);
                d.Set("mode", "AfterCurrent");
                c.Downtimes.Add(d);
            }

            public static ScenarioConfig Scenario(string name, string title, string description, bool isBase, params string[] values)
            {
                var s = new ScenarioConfig { Name = name, Title = title, Description = description, Base = isBase };
                s.Values.AddRange(values);
                return s;
            }

            /// <summary>The largest value of a time column of <paramref name="table"/> (0 = none).</summary>
            public static double LastTime(DataTableConfig table, string column)
                => table.Columns.TryGetValue(column, out var cells)
                    ? cells.Select(v => double.TryParse(v, NumberStyles.Float, Inv, out double t) ? t : 0).DefaultIfEmpty(0).Max() : 0;

            /// <summary>A data table of a healthcare showcase (the synthetic tables of <c>Tools/Healthcare/listgen.py</c>; the
            /// reference models' copy under <c>Assets/SimuLean.Net/Testing/Tables/</c>, so they run without the scenes' pack),
            /// read now as the table's snapshot: the model needs no file when it runs. The file is found from the working
            /// directory or the assembly's folder upwards (the project, a test suite).</summary>
            public static DataTableConfig ShowcaseTable(string name, string file, string tableName = null)
            {
                string rel = Path.Combine("Assets", "SimuLean.Net", "Testing", "Tables", file.Replace('/', Path.DirectorySeparatorChar));
                string path = Find(rel) ?? throw new FileNotFoundException($"Reference model table '{name}': '{rel}' not found above the working directory.", rel);
                return new DataTableConfig
                {
                    Name = tableName ?? name, Source = DataSourceKind.File, File = rel.Replace(Path.DirectorySeparatorChar, '/'),
                    Columns = TableReader.Read(path),
                };
            }

            private static string Find(string rel)
            {
                foreach (string start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
                    for (string dir = start; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
                    {
                        string p = Path.Combine(dir, rel);
                        if (File.Exists(p)) return p;
                    }
                return null;
            }
        }
    }
}
