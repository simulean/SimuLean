using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using SimuLean.Data;

namespace SimuLean.Planning
{
    /// <summary>
    /// The planner programs of this machine, by name: what a model's planner name starts. They are kept in the user's
    /// profile, never in the project: a project travels, and one that brought its own programs would start whatever its
    /// author wrote on the machine of whoever opens it. For the same reason only a person registers one (the SimuLean
    /// window), never a model, a scene or a command. The editor and the runner read the same file.
    /// </summary>
    public static class PlannerRegistry
    {
        private const int Format = 1;

        /// <summary>For the tests, which must neither read nor write what this user has registered.</summary>
        internal static string FileInstead;

        /// <summary>The file of this user.</summary>
        public static string DefaultFile
        {
            get
            {
                if (FileInstead != null) return FileInstead;
                string folder = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify);
                if (string.IsNullOrEmpty(folder)) throw new InvalidOperationException("this user has no profile folder: planner programs cannot be registered");
                return Path.Combine(folder, "SimuLean", "planners.json");
            }
        }

        /// <summary>The registered programs, in the order they were added (none when there is no file).</summary>
        public static List<PlannerProgram> Load(string file = null)
        {
            file = file ?? DefaultFile;
            var programs = new List<PlannerProgram>();
            if (!File.Exists(file)) return programs;
            try
            {
                if (!(MiniJson.Parse(File.ReadAllText(file, Encoding.UTF8)) is Dictionary<string, object> o)) throw new FormatException("a JSON object was expected");
                if (o.GetLong("format") != Format) throw new FormatException($"its format is {o.GetLong("format")} and this SimuLean reads {Format}");
                foreach (object e in o.GetList("planners") ?? new List<object>())
                {
                    var p = e as Dictionary<string, object> ?? throw new FormatException("a planner must be an object");
                    if (string.IsNullOrWhiteSpace(p.GetString("name"))) throw new FormatException("a planner has no name");
                    var standard = new PlannerProgram();
                    programs.Add(new PlannerProgram
                    {
                        Name = p.GetString("name"), Executable = p.GetString("executable"), Folder = p.GetString("folder"),
                        Arguments = (p.GetList("arguments") ?? new List<object>()).Select(a => a as string ?? throw new FormatException("an argument must be a text")).ToList(),
                        MaxProcesses = (int)p.GetLong("maxProcesses", standard.MaxProcesses),
                        StartSeconds = p.GetDouble("startSeconds", standard.StartSeconds), AnswerSeconds = p.GetDouble("answerSeconds", standard.AnswerSeconds),
                    });
                }
            }
            catch (Exception e) { throw new FormatException($"the planners registered on this machine cannot be read (this user's {Path.GetFileName(file)}): {e.Message}", e); }
            return programs;
        }

        /// <summary>The program registered as <paramref name="name"/>, or null.</summary>
        public static PlannerProgram Find(string name, string file = null)
        {
            name = (name ?? "").Trim();
            return Load(file).FirstOrDefault(p => p.Name == name);
        }

        /// <summary>Registers <paramref name="program"/>, in place of the one with its name; an <see cref="ArgumentException"/>
        /// says what is wrong with it.</summary>
        public static void Add(PlannerProgram program, string file = null)
        {
            string problem = program.Problem();
            if (problem == null && FleetPlanners.All.Any(t => t.Name == program.Name || t.FullName == program.Name))
                problem = "a planner written in C# has this name";
            if (problem != null) throw new ArgumentException($"planner '{program.Name}': {problem}.");
            var programs = Load(file);
            int at = programs.FindIndex(p => p.Name == program.Name);
            if (at >= 0) programs[at] = program; else programs.Add(program);
            Save(programs, file ?? DefaultFile);
        }

        /// <summary>Forgets the program <paramref name="name"/> (false: there was none).</summary>
        public static bool Remove(string name, string file = null)
        {
            var programs = Load(file);
            if (programs.RemoveAll(p => p.Name == name) == 0) return false;
            Save(programs, file ?? DefaultFile);
            return true;
        }

        private static void Save(List<PlannerProgram> programs, string file)
        {
            string json = MiniJson.Serialize(new Dictionary<string, object>
            {
                ["format"] = Format,
                ["planners"] = programs.Select(p => (object)new Dictionary<string, object>
                {
                    ["name"] = p.Name, ["executable"] = p.Executable, ["arguments"] = p.Arguments, ["folder"] = p.Folder,
                    ["maxProcesses"] = p.MaxProcesses, ["startSeconds"] = p.StartSeconds, ["answerSeconds"] = p.AnswerSeconds,
                }).ToList(),
            });
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string written = file + "." + Guid.NewGuid().ToString("N") + ".new";   // whole or not at all: another program may read it now
            try
            {
                File.WriteAllText(written, json, new UTF8Encoding(false));
                if (File.Exists(file)) File.Replace(written, file, null); else File.Move(written, file);
            }
            finally { if (File.Exists(written)) File.Delete(written); }
        }

        /// <summary>What came of trying a planner.</summary>
        public sealed class Trial
        {
            /// <summary>What went wrong (null: its plan is valid).</summary>
            public string Problem { get; internal set; }
            public FleetPlan Plan { get; internal set; }
            public PlannerHello Hello { get; internal set; }
            /// <summary>Real time (s) to start, with its greeting, and to answer.</summary>
            public double StartSeconds { get; internal set; }
            public double AnswerSeconds { get; internal set; }
        }

        /// <summary>Starts <paramref name="program"/>, sends it a small example (<see cref="Example"/>) and checks its plan.</summary>
        public static Trial Try(PlannerProgram program)
        {
            var trial = new Trial();
            var planner = new ExternalPlanner(program);
            try
            {
                var watch = Stopwatch.StartNew();
                planner.Reserve(null, 10);   // a paused run may hold the only one it may have: said, not waited for
                planner.StartRun(new PlannerRun { Team = "Vehicles", Seed = 1, SecondsPerUnit = 1 });
                trial.StartSeconds = watch.Elapsed.TotalSeconds;
                trial.Hello = planner.Hello;
                watch.Restart();
                var example = Example((planner.Reads & PlannerReads.Rounds) != 0);
                trial.Plan = planner.Plan(example);
                trial.AnswerSeconds = watch.Elapsed.TotalSeconds;
                trial.Problem = PlanCheck.Problem(example, trial.Plan);
            }
            catch (Exception e) { trial.Problem = e.Message; }
            finally { planner.EndRun(); }
            return trial;
        }

        /// <summary>A small question: a free vehicle at A, another free at D from 12, three transports on the line A–B–C–D (10
        /// apart, at speed 1). With <paramref name="rounds"/>, each vehicle carries two of them at once.</summary>
        public static FleetSnapshot Example(bool rounds = false)
        {
            double Along(string a, string b) => 10 * Math.Abs(a[0] - b[0]);
            var s = new FleetSnapshot { Number = 1, Now = 10, Period = 2 };
            s.Members.Add(new PlanMember { Id = "V1", Class = "vehicle", State = PlanMemberState.Free, FreeAt = 10, FreePlace = "A" });
            s.Members.Add(new PlanMember { Id = "V2", Class = "vehicle", State = PlanMemberState.Busy, FreeAt = 12, FreePlace = "D" });
            foreach (var (id, from, to, asked) in new[] { ("T1", "D", "A", 7.0), ("T2", "B", "C", 8.0), ("T3", "C", "D", 9.0) })
                s.Tasks.Add(new PlanTask { Id = id, Kind = "Transport", Pickup = from, Drop = to, AskedAt = asked, Eligible = new List<string> { "V1", "V2" } });
            s.Classes.Add(new PlanClass("vehicle", Along, (a, b, loaded) => Along(a, b)) { Load = 2, Unload = 2 });
            if (rounds)
            {
                foreach (var m in s.Members) m.Capacity = 2;
                foreach (var t in s.Tasks) t.Size = 1;
            }
            return s;
        }
    }
}
