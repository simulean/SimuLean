using System;
using System.Collections.Generic;
using SimuLean.Data;

namespace SimuLean.Planning
{
    /// <summary>
    /// The messages of the planner contract as JSON: what a planner outside this process reads and writes, and what a saved
    /// snapshot holds. An unknown value is <c>null</c>, never zero; a value the member's class gives is not written. A place
    /// that cannot be reached is <c>null</c> in the matrices too, and no member that cannot reach a task is eligible for it.
    /// </summary>
    public static class PlanJson
    {
        /// <summary>The version of the messages.</summary>
        public const int Version = 0;

        /// <summary>The greeting: which version of the messages is spoken. Answered with a message of the same type
        /// (<see cref="ReadHello"/>).</summary>
        public static string Hello() => MiniJson.Serialize(new Dictionary<string, object> { ["type"] = "hello", ["version"] = Version });

        public static PlannerHello ReadHello(string json)
        {
            var o = Object(json, "hello");
            Only(o, "the greeting", "type", "version", "name", "plannerVersion", "reads", "parameters");
            var hello = new PlannerHello { Version = (int)Whole(o, "version", -1), Name = o.GetString("name"), PlannerVersion = o.GetString("plannerVersion") };
            foreach (string read in Texts(o, "reads"))
            {
                switch (read)
                {
                    case "announced": hello.Reads |= PlannerReads.Announced; break;
                    case "absences": hello.Reads |= PlannerReads.Absences; break;
                    case "charge": hello.Reads |= PlannerReads.Charge; break;
                    case "blocked": hello.Reads |= PlannerReads.Blocked; break;
                    case "traffic": hello.Reads |= PlannerReads.Traffic; break;
                    case "rounds": hello.Reads |= PlannerReads.Rounds; break;
                    default: throw new FormatException($"it says it reads '{read}', which this version does not tell (announced, absences, charge, blocked, traffic, rounds)");
                }
            }
            foreach (var p in Items(o, "parameters"))
            {
                string name = p.GetString("name");
                p.TryGetValue("value", out object value);
                if (string.IsNullOrWhiteSpace(name)) throw new FormatException("a parameter has no name");
                if (value is long || value is int) value = Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
                if (!(value is double || value is bool || value is string)) throw new FormatException($"the default of the parameter '{name}' must be a number, a yes / no or a text");
                if (hello.Parameters.Exists(x => x.Key == name)) throw new FormatException($"the parameter '{name}' is declared twice");
                hello.Parameters.Add(new KeyValuePair<string, object>(name, value));
            }
            return hello;
        }

        /// <summary>A run starts: <paramref name="number"/> names it in the questions that follow (the teams of one run are told
        /// apart by it; it depends on what ran before, so nothing may be drawn from it: that is what the seed is for). Answered
        /// with <c>ready</c>.</summary>
        public static string Write(PlannerRun run, int number, Dictionary<string, object> parameters) => MiniJson.Serialize(new Dictionary<string, object>
        {
            ["type"] = "startRun", ["run"] = number, ["team"] = run.Team, ["seed"] = run.Seed, ["secondsPerUnit"] = run.SecondsPerUnit, ["parameters"] = parameters,
        });

        public static void ReadReady(string json, int number)
        {
            long run = Whole(Object(json, "ready"), "run", -1);
            if (run != number) throw new FormatException($"it is ready for the run {run}, and {number} was started");
        }

        public static void ReadEnded(string json, int number)
        {
            if (Whole(Object(json, "ended"), "run", -1) != number) throw new FormatException("another run was ended");
        }

        /// <summary>A run is over. Answered with <c>ended</c>: nothing said about this run can then be taken for the next.</summary>
        public static string EndRun(int number) => MiniJson.Serialize(new Dictionary<string, object> { ["type"] = "endRun", ["run"] = number });

        /// <param name="run">The number of the run it belongs to (0 = none: a snapshot to be kept).</param>
        public static string Write(FleetSnapshot s, int run = 0)
        {
            var members = new List<object>();
            foreach (var m in s.Members)
            {
                var o = new Dictionary<string, object>
                {
                    ["id"] = m.Id, ["class"] = m.Class, ["state"] = m.State.ToString().ToLowerInvariant(),
                    ["freeAt"] = Number(m.FreeAt), ["freePlace"] = m.FreePlace, ["inHand"] = m.InHand,
                };
                if (!double.IsNaN(m.AbsentFrom)) { o["absentFrom"] = Number(m.AbsentFrom); o["absentUntil"] = Number(m.AbsentUntil); if (m.FinishesFirst) o["finishesFirst"] = true; }
                if (!double.IsNaN(m.Charge)) { o["charge"] = m.Charge; o["chargeBelow"] = Number(m.ChargeBelow); o["chargeTime"] = Number(m.ChargeTime); }
                if (!double.IsNaN(m.Capacity)) o["capacity"] = m.Capacity;
                if (m.IdlePlace != null) o["idlePlace"] = m.IdlePlace;
                members.Add(o);
            }
            Dictionary<string, object> TaskObject(PlanTask t)
            {
                var o = new Dictionary<string, object>
                {
                    ["id"] = t.Id, ["kind"] = t.Kind, ["pickup"] = t.Pickup, ["drop"] = t.Drop, ["from"] = t.From, ["to"] = t.To,
                    ["askedAt"] = Number(t.AskedAt), ["priority"] = Number(t.Priority), ["eligible"] = t.Eligible,
                };
                if (t.Load.HasValue) o["load"] = Number(t.Load.Value);
                if (t.Unload.HasValue) o["unload"] = Number(t.Unload.Value);
                if (t.Travel.HasValue) o["travel"] = Number(t.Travel.Value);
                if (t.Work.HasValue) o["work"] = Number(t.Work.Value);
                if (!double.IsNaN(t.ReadyAt)) o["readyAt"] = Number(t.ReadyAt);
                if (!double.IsNaN(t.Due)) o["due"] = Number(t.Due);
                if (!double.IsNaN(t.NotBefore)) o["notBefore"] = Number(t.NotBefore);
                if (!double.IsNaN(t.Size)) o["size"] = Number(t.Size);
                return o;
            }
            var tasks = new List<object>();
            foreach (var t in s.Tasks) tasks.Add(TaskObject(t));
            var closed = new List<object>();
            foreach (var c in s.Closed)
                closed.Add(new Dictionary<string, object> { ["id"] = c.Id, ["how"] = c.How, ["outsidePlan"] = c.OutsidePlan });
            var places = PlacesOf(s);
            var times = new Dictionary<string, object>();
            foreach (var c in s.Classes)
                times[c.Name] = new Dictionary<string, object>
                {
                    ["places"] = places, ["load"] = Number(c.Load), ["unload"] = Number(c.Unload),
                    ["distance"] = Matrix(places, c.Distance), ["empty"] = Matrix(places, c.EmptyTime), ["loaded"] = Matrix(places, c.LoadedTime),
                };
            var message = new Dictionary<string, object>
            {
                ["type"] = "plan", ["seq"] = s.Number, ["now"] = Number(s.Now), ["period"] = Number(s.Period),
                ["last"] = s.Last == null ? null : PlanObject(s.Last), ["closed"] = closed, ["members"] = members, ["tasks"] = tasks, ["times"] = times,
            };
            if (s.Announced.Count > 0)
            {
                var announced = new List<object>();
                foreach (var t in s.Announced) announced.Add(TaskObject(t));
                message["announced"] = announced;
            }
            if (s.Blocked.Count > 0)
            {
                var blocked = new List<object>();
                foreach (var t in s.Blocked) blocked.Add(TaskObject(t));
                message["blocked"] = blocked;
            }
            if (s.Traffic != null) message["traffic"] = TrafficObject(s.Traffic);
            if (s.AppliesAt > s.Now) message["appliesAt"] = Number(s.AppliesAt);
            if (run != 0) message["run"] = run;
            return MiniJson.Serialize(message);
        }

        /// <summary>The snapshot written in <paramref name="json"/> (its times are those of the matrices).</summary>
        public static FleetSnapshot ReadSnapshot(string json)
        {
            var o = Object(json, "plan");
            var s = new FleetSnapshot { Number = (int)Whole(o, "seq", 0), Now = Read(o, "now"), Period = Read(o, "period") };
            s.AppliesAt = o.ContainsKey("appliesAt") ? Read(o, "appliesAt") : s.Now;
            if (o.TryGetValue("last", out object last) && last is Dictionary<string, object> lo) s.Last = ReadPlan(lo);
            foreach (var c in Items(o, "closed"))
                s.Closed.Add(new ClosedTask { Id = c.GetString("id"), How = c.GetString("how"), OutsidePlan = c.GetBool("outsidePlan") });
            foreach (var m in Items(o, "members"))
                s.Members.Add(new PlanMember
                {
                    Id = m.GetString("id"), Class = m.GetString("class"), FreeAt = Read(m, "freeAt"), FreePlace = m.GetString("freePlace"),
                    State = (PlanMemberState)Enum.Parse(typeof(PlanMemberState), m.GetString("state", "busy"), true), InHand = Texts(m, "inHand"),
                    AbsentFrom = Read(m, "absentFrom"), AbsentUntil = Read(m, "absentUntil"), FinishesFirst = m.GetBool("finishesFirst"), Charge = Read(m, "charge"), ChargeBelow = Read(m, "chargeBelow"), ChargeTime = Read(m, "chargeTime"),
                    Capacity = Read(m, "capacity"), IdlePlace = m.GetString("idlePlace"),
                });
            foreach (var t in Items(o, "tasks")) s.Tasks.Add(TaskOf(t));
            foreach (var t in Items(o, "announced")) s.Announced.Add(TaskOf(t));
            foreach (var t in Items(o, "blocked")) s.Blocked.Add(TaskOf(t));
            PlanTask TaskOf(Dictionary<string, object> t) => new PlanTask
                {
                    Id = t.GetString("id"), Kind = t.GetString("kind"), Pickup = t.GetString("pickup"), Drop = t.GetString("drop"),
                    From = t.GetString("from"), To = t.GetString("to"), AskedAt = Read(t, "askedAt"), Priority = Read(t, "priority"), Due = Read(t, "due"),
                    Eligible = Texts(t, "eligible"), Load = Own(t, "load"), Unload = Own(t, "unload"), Travel = Own(t, "travel"), Work = Own(t, "work"),
                    ReadyAt = Read(t, "readyAt"), NotBefore = Read(t, "notBefore"), Size = Read(t, "size"),
                };
            if (o.GetObject("traffic") is Dictionary<string, object> traffic) s.Traffic = ReadTraffic(traffic);
            var times = o.GetObject("times");
            if (times != null)
                foreach (var kv in times)
                {
                    var c = (Dictionary<string, object>)kv.Value;
                    var index = new Dictionary<string, int>(StringComparer.Ordinal);
                    foreach (string p in Texts(c, "places")) index[p] = index.Count;
                    double[][] distance = ReadMatrix(c, "distance"), empty = ReadMatrix(c, "empty"), loaded = ReadMatrix(c, "loaded");
                    double At(double[][] m, string a, string b)
                        => index.TryGetValue(a, out int i) && index.TryGetValue(b, out int j) ? m[i][j] : double.NaN;
                    s.Classes.Add(new PlanClass(kv.Key, (a, b) => At(distance, a, b), (a, b, l) => At(l ? loaded : empty, a, b))
                    { Load = Read(c, "load"), Unload = Read(c, "unload") });
                }
            return s;
        }

        public static string Write(FleetPlan plan, int number, int run = 0)
        {
            var o = PlanObject(plan);
            o["type"] = "answer";
            if (run != 0) o["run"] = run;
            o["seq"] = number;
            return MiniJson.Serialize(o);
        }

        /// <summary>The plan written in an answer to the question <paramref name="number"/> of <paramref name="run"/>; a
        /// <see cref="FormatException"/> says what is wrong with it.</summary>
        public static FleetPlan ReadPlan(string json, int number, int run = 0)
        {
            var o = Object(json, "answer");
            long its = Whole(o, "run", 0), seq = Whole(o, "seq", -1);
            if (its != run) throw new FormatException($"the answer is for the run {its}, and the run {run} asked");
            if (seq != number) throw new FormatException($"the answer is for the snapshot {seq}, and {number} was asked");
            Only(o, "the answer", "type", "run", "seq", "status", "objective", "bound", "askAgainAt", "plan", "leftOut", "ways");
            return ReadPlan(o);
        }

        private static Dictionary<string, object> PlanObject(FleetPlan plan)
        {
            var sequences = new Dictionary<string, object>();
            foreach (string m in plan.Members)
            {
                var entries = new List<object>();
                foreach (string task in plan.TripsOf(m))
                {
                    if (plan.RoundOf(task) is PlanRound round)
                    {
                        var stops = new List<object>();
                        foreach (var s in round.Stops) stops.Add(new Dictionary<string, object> { [s.IsPickup ? "pickup" : "drop"] = s.Task });
                        entries.Add(new Dictionary<string, object> { ["stops"] = stops });
                        continue;
                    }
                    double until = plan.WaitUntil(task);
                    IReadOnlyList<string> empty = plan.EmptyWay(task), loaded = plan.LoadedWay(task);
                    if (double.IsNaN(until) && empty == null && loaded == null) { entries.Add(task); continue; }
                    var entry = new Dictionary<string, object> { ["task"] = task };
                    if (!double.IsNaN(until)) entry["waitUntil"] = Number(until);
                    if (empty != null) entry["emptyWay"] = empty;
                    if (loaded != null) entry["loadedWay"] = loaded;
                    entries.Add(entry);
                }
                sequences[m] = entries;
            }
            var o = new Dictionary<string, object>
            {
                ["status"] = plan.Status.ToString(), ["objective"] = Number(plan.Objective), ["bound"] = Number(plan.Bound),
                ["plan"] = sequences, ["leftOut"] = plan.LeftOut,
            };
            if (!double.IsNaN(plan.AskAgainAt)) o["askAgainAt"] = Number(plan.AskAgainAt);
            if (plan.Reroutes.Count > 0)
            {
                var ways = new Dictionary<string, object>();
                foreach (var c in plan.Reroutes) ways[c.Key] = c.Value;
                o["ways"] = ways;
            }
            return o;
        }

        private static FleetPlan ReadPlan(Dictionary<string, object> o)
        {
            string status = o.GetString("status", nameof(PlanStatus.Feasible));
            // (by its name: a number would be read as one of them too)
            if (!Enum.TryParse(status, true, out PlanStatus read) || !string.Equals(read.ToString(), status, StringComparison.OrdinalIgnoreCase))
                throw new FormatException($"the status '{status}' is not one of Optimal, Feasible, NoPlan");
            var plan = new FleetPlan { Status = read, Objective = Read(o, "objective"), Bound = Read(o, "bound"), AskAgainAt = Read(o, "askAgainAt") };
            if (o.TryGetValue("plan", out object given) && given != null)
            {
                if (!(given is Dictionary<string, object> sequences)) throw new FormatException("'plan' must be an object: a list of tasks per member");
                foreach (var kv in sequences)
                {
                    if (!(kv.Value is List<object> list)) throw new FormatException($"the tasks of '{kv.Key}' must be a list");
                    plan.Give(kv.Key);
                    foreach (object entry in list)
                    {
                        if (entry is string id) { plan.Give(kv.Key, id); continue; }
                        // more may be said of an entry in later versions: refused, never ignored
                        if (entry is Dictionary<string, object> trip && trip.ContainsKey("stops")) { plan.Round(kv.Key, StopsOf(trip, kv.Key)); continue; }
                        if (!(entry is Dictionary<string, object> stop) || !(stop.GetString("task") is string task)) throw new FormatException($"the tasks of '{kv.Key}' must be task ids, objects with 'task' ('waitUntil', 'emptyWay', 'loadedWay'), or rounds, with 'stops'");
                        foreach (string key in stop.Keys)
                            if (key != "task" && key != "waitUntil" && key != "emptyWay" && key != "loadedWay") throw new FormatException($"the task '{task}' of '{kv.Key}' says '{key}', which this version does not read");
                        stop.TryGetValue("waitUntil", out object until);
                        if (until == null) plan.Give(kv.Key, task);
                        else if (until is double || until is long || until is int) plan.Wait(kv.Key, task, ToDouble(until));
                        else throw new FormatException($"'waitUntil' of the task '{task}' must be a time");
                        plan.Through(task, WayIn(stop, "emptyWay"), WayIn(stop, "loadedWay"));
                    }
                }
            }
            plan.LeftOut.AddRange(Texts(o, "leftOut"));
            if (o.TryGetValue("ways", out object ways) && ways != null)
            {
                if (!(ways is Dictionary<string, object> changes)) throw new FormatException("'ways' must be an object: a list of nodes per member");
                foreach (string member in changes.Keys) plan.Reroute(member, WayIn(changes, member) ?? throw new FormatException($"the way of '{member}' must be a list of nodes"));
            }
            return plan;
        }

        private static List<PlanStop> StopsOf(Dictionary<string, object> trip, string member)
        {
            string wrong = $"the 'stops' of a round of '{member}' must be a list of {{\"pickup\": task}} and {{\"drop\": task}}";
            if (trip.Count > 1) throw new FormatException($"a round of '{member}' says more than its 'stops', which this version does not read");
            if (!(trip["stops"] is List<object> list) || list.Count == 0) throw new FormatException(wrong);
            var stops = new List<PlanStop>(list.Count);
            foreach (object s in list)
            {
                if (!(s is Dictionary<string, object> o) || o.Count != 1) throw new FormatException(wrong);
                if (o.GetString("pickup") is string pickup) stops.Add(PlanStop.Pickup(pickup));
                else if (o.GetString("drop") is string drop) stops.Add(PlanStop.Drop(drop));
                else throw new FormatException(wrong);
            }
            return stops;
        }

        // What holds nobody, is open, holds any number or was never asked for is not written.
        private static Dictionary<string, object> TrafficObject(PlanTraffic t)
        {
            void Holds(Dictionary<string, object> o, int capacity, List<string> held)
            {
                if (capacity > 0) o["capacity"] = capacity;
                if (held.Count > 0) o["held"] = held;
            }
            List<object> nodes = new List<object>(), tracks = new List<object>(), zones = new List<object>(), vehicles = new List<object>();
            foreach (var n in t.Nodes)
            {
                var o = new Dictionary<string, object> { ["id"] = n.Id, ["x"] = Number(n.X), ["y"] = Number(n.Y), ["z"] = Number(n.Z) };
                Holds(o, n.Capacity, n.Held);
                if (n.Closed) o["closed"] = true;
                nodes.Add(o);
            }
            foreach (var w in t.Tracks)
            {
                var o = new Dictionary<string, object> { ["from"] = w.From, ["to"] = w.To, ["length"] = Number(w.Length) };
                if (w.MaxSpeed > 0) o["maxSpeed"] = Number(w.MaxSpeed);
                Holds(o, w.Capacity, w.Held);
                if (!double.IsNaN(w.Wait)) { o["wait"] = Number(w.Wait); o["waitAt"] = Number(w.WaitAt); }
                tracks.Add(o);
            }
            foreach (var z in t.Zones)
            {
                var o = new Dictionary<string, object> { ["id"] = z.Id, ["nodes"] = z.Nodes };
                Holds(o, z.Capacity, z.Held);
                zones.Add(o);
            }
            foreach (var v in t.Vehicles)
                vehicles.Add(new Dictionary<string, object>
                {
                    ["id"] = v.Id, ["state"] = v.State.ToString().ToLowerInvariant(), ["at"] = v.At, ["next"] = v.Next, ["nextAt"] = Number(v.NextAt),
                    ["way"] = v.Way, ["loaded"] = v.Loaded, ["speed"] = Number(v.Speed), ["speedLoaded"] = Number(v.SpeedLoaded), ["reach"] = Number(v.Reach),
                });
            return new Dictionary<string, object> { ["nodes"] = nodes, ["tracks"] = tracks, ["zones"] = zones, ["vehicles"] = vehicles };
        }

        private static PlanTraffic ReadTraffic(Dictionary<string, object> o)
        {
            var t = new PlanTraffic();
            foreach (var n in Items(o, "nodes"))
                t.Nodes.Add(new PlanNode { Id = n.GetString("id"), X = Read(n, "x"), Y = Read(n, "y"), Z = Read(n, "z"), Capacity = (int)n.GetLong("capacity"), Closed = n.GetBool("closed"), Held = Texts(n, "held") });
            foreach (var w in Items(o, "tracks"))
                t.Tracks.Add(new PlanTrack { From = w.GetString("from"), To = w.GetString("to"), Length = Read(w, "length"), MaxSpeed = w.GetDouble("maxSpeed"), Capacity = (int)w.GetLong("capacity"), Held = Texts(w, "held"), Wait = Read(w, "wait"), WaitAt = Read(w, "waitAt") });
            foreach (var z in Items(o, "zones"))
                t.Zones.Add(new PlanZone { Id = z.GetString("id"), Nodes = Texts(z, "nodes"), Capacity = (int)z.GetLong("capacity"), Held = Texts(z, "held") });
            foreach (var v in Items(o, "vehicles"))
                t.Vehicles.Add(new PlanVehicle
                {
                    Id = v.GetString("id"), State = (PlanVehicleState)Enum.Parse(typeof(PlanVehicleState), v.GetString("state", "idle"), true),
                    At = v.GetString("at"), Next = v.GetString("next"), NextAt = Read(v, "nextAt"), Way = Texts(v, "way"), Loaded = v.GetBool("loaded"),
                    Speed = Read(v, "speed"), SpeedLoaded = Read(v, "speedLoaded"), Reach = Read(v, "reach"),
                });
            return t;
        }

        private static List<string> WayIn(Dictionary<string, object> stop, string key)
        {
            if (!stop.TryGetValue(key, out object way) || way == null) return null;
            if (!(way is List<object>)) throw new FormatException($"'{key}' must be a list of nodes");
            return Texts(stop, key);
        }

        // ── helpers ──────────────────────────────────────────────────────────

        // What is written wrong is said, never passed over: a plan would be another without a word.
        private static void Only(Dictionary<string, object> o, string what, params string[] known)
        {
            foreach (string key in o.Keys)
                if (Array.IndexOf(known, key) < 0) throw new FormatException($"{what} says '{key}', which this version does not read ({string.Join(", ", known)})");
        }

        private static long Whole(Dictionary<string, object> o, string key, long missing)
            => !o.TryGetValue(key, out object v) || v == null ? missing : v is long n ? n : throw new FormatException($"'{key}' must be a whole number");

        private static List<string> PlacesOf(FleetSnapshot s)
        {
            var places = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            void Add(string p) { if (p != null && seen.Add(p)) places.Add(p); }
            foreach (var m in s.Members) Add(m.FreePlace);
            foreach (var t in s.Tasks) { Add(t.Pickup); Add(t.Drop); }
            foreach (var t in s.Announced) { Add(t.Pickup); Add(t.Drop); }
            foreach (var t in s.Blocked) { Add(t.Pickup); Add(t.Drop); }
            foreach (var m in s.Members) Add(m.IdlePlace);   // it may count the drives from there
            return places;
        }

        private static List<object> Matrix(List<string> places, Func<string, string, double> of)
        {
            var rows = new List<object>(places.Count);
            foreach (string a in places)
            {
                var row = new List<object>(places.Count);
                foreach (string b in places) row.Add(Number(of(a, b)));
                rows.Add(row);
            }
            return rows;
        }

        private static double[][] ReadMatrix(Dictionary<string, object> o, string key)
        {
            var rows = o.GetList(key);
            var m = new double[rows?.Count ?? 0][];
            for (int i = 0; i < m.Length; i++)
            {
                var row = (List<object>)rows[i];
                m[i] = new double[row.Count];
                for (int j = 0; j < row.Count; j++) m[i][j] = ToDouble(row[j]);
            }
            return m;
        }

        private static object Number(double v) => double.IsNaN(v) || double.IsInfinity(v) ? null : (object)v;
        private static double ToDouble(object v) => v == null ? double.NaN : Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture);
        private static double Read(Dictionary<string, object> o, string key)
            => !o.TryGetValue(key, out object v) || v == null ? double.NaN : v is double || v is long ? ToDouble(v) : throw new FormatException($"'{key}' must be a number");
        private static double? Own(Dictionary<string, object> o, string key) => o.TryGetValue(key, out object v) ? ToDouble(v) : (double?)null;

        private static Dictionary<string, object> Object(string json, string type)
        {
            object parsed;
            try { parsed = MiniJson.Parse(json, keysOnce: true); }
            catch (Exception e) { throw new FormatException("not JSON (a message is one object, whole, in one line): " + e.Message, e); }
            if (!(parsed is Dictionary<string, object> o)) throw new FormatException("a JSON object was expected");
            string got = o.GetString("type");
            if (got == "error") throw new FormatException("it says: " + o.GetString("message", "(no message)"));
            if (got != type) throw new FormatException($"a message of type '{type}' was expected, not '{got}'");
            return o;
        }

        private static IEnumerable<Dictionary<string, object>> Items(Dictionary<string, object> o, string key)
        {
            if (!o.TryGetValue(key, out object v) || v == null) yield break;
            if (!(v is List<object> list)) throw new FormatException($"'{key}' must be a list");
            foreach (object e in list) yield return e as Dictionary<string, object> ?? throw new FormatException($"'{key}' must be a list of objects");
        }

        private static List<string> Texts(Dictionary<string, object> o, string key)
        {
            var texts = new List<string>();
            if (o.TryGetValue(key, out object v) && v != null)
                foreach (object e in v as List<object> ?? throw new FormatException($"'{key}' must be a list of texts"))
                    texts.Add(e as string ?? throw new FormatException($"'{key}' must be a list of texts"));
            return texts;
        }
    }
}
