// The planner in another program: the channel, its processes and the programs registered on a machine. This test program
// itself is the other program (--planner <behaviour>), so nothing has to be installed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SimuLean;
using SimuLean.Data;
using SimuLean.Planning;
using SimuLean.Resources;
using SimuLean.Serialization;

static partial class Program
{
    // ── the other program ────────────────────────────────────────────────

    static int BePlanner(string[] args)
    {
        string how = args[0];
        var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        var raw = Console.OpenStandardOutput();
        Console.SetError(new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true });
        void Bytes(byte[] b) { raw.Write(b, 0, b.Length); raw.Flush(); }
        void Say(string s) => Bytes(new UTF8Encoding(false).GetBytes(s + "\n"));
        var plans = new Dictionary<long, int>();       // per run: what it remembers of one never shows in another
        var weight = new Dictionary<long, double>();
        for (string line; (line = input.ReadLine()) != null;)
        {
            var m = (Dictionary<string, object>)MiniJson.Parse(line);
            long run = m.GetLong("run");
            switch (m.GetString("type"))
            {
                case "hello":
                    if (how == "silent") Thread.Sleep(Timeout.Infinite);
                    Say(MiniJson.Serialize(new Dictionary<string, object>
                    {
                        ["type"] = "hello", ["version"] = how == "version" ? 99 : PlanJson.Version, ["plannerVersion"] = Environment.ProcessId.ToString(),
                        ["name"] = how == "arguments" ? string.Join("|", args.Skip(1)) : "Żubr",
                        ["parameters"] = new List<object>
                        {
                            new Dictionary<string, object> { ["name"] = "weight", ["value"] = 2 },
                            new Dictionary<string, object> { ["name"] = "exact", ["value"] = false },
                            new Dictionary<string, object> { ["name"] = "method", ["value"] = "greedy" },
                        },
                    }));
                    break;
                case "startRun":
                    plans[run] = 0;
                    var p = m.GetObject("parameters");
                    weight[run] = p.GetDouble("weight") + (p.GetBool("exact") ? 100 : 0) + (p.GetString("method") == "swap" ? 1000 : 0);
                    Say(MiniJson.Serialize(new Dictionary<string, object> { ["type"] = "ready", ["run"] = how == "otherRun" ? run + 1 : run }));
                    break;
                case "endRun":
                    if (how == "endless") Thread.Sleep(Timeout.Infinite);
                    plans.Remove(run);
                    Say(MiniJson.Serialize(new Dictionary<string, object> { ["type"] = "ended", ["run"] = run }));
                    break;
                case "plan":
                    plans[run]++;
                    var s = PlanJson.ReadSnapshot(line);
                    if (how == "crash") { Console.Error.WriteLine("the licence of the sölver has expired"); return 3; }
                    if (how == "crashWithChild")
                    {
                        // it holds this program's output open, and would go on alone
                        var child = new ProcessStartInfo(Environment.ProcessPath) { UseShellExecute = false };
                        foreach (string a in Other("silent").Arguments) child.ArgumentList.Add(a);
                        Console.Error.WriteLine("child " + Process.Start(child).Id);
                        return 3;
                    }
                    if (how == "deep") { Say(new string('[', 200000)); break; }
                    if (how == "long") Thread.Sleep(3000);
                    if (how == "closes")
                    {
                        // (closing the console's stream leaves the handle open)
                        new Microsoft.Win32.SafeHandles.SafeFileHandle(GetStdHandle(-11), true).Dispose();
                        Thread.Sleep(Timeout.Infinite);
                    }
                    if (how == "hang") Thread.Sleep(Timeout.Infinite);
                    if (how == "nonsense") { Say("Solving model with 12 rows"); break; }
                    if (how == "bytes") { Bytes(new byte[] { 0x7b, 0xff, 0xfe, 0x0a }); break; }
                    if (how == "error") { Say("{\"type\":\"error\",\"message\":\"no plan: division by zero\"}"); break; }
                    if (how == "unknownTask") { Say(PlanJson.Write(new FleetPlan().Give(s.Members[0].Id, "T999"), s.Number, (int)run)); break; }
                    if (how == "chatter") while (true) Say("busy");
                    if (how == "errorsFirst") for (int i = 0; i < 40000; i++) Console.Error.WriteLine("iteration " + i + " gap 0.5 0.25 0.125 of the relaxation, nothing to see here");
                    if (how == "slow") Thread.Sleep(20);
                    var plan = new OptimalAssignment().Plan(s);
                    plan.Objective = plans[run];
                    plan.Bound = weight[run];
                    string answer = PlanJson.Write(plan, s.Number, (int)run + (how == "otherTeam" ? 1 : 0));
                    // as long, with its line end, as a buffer of whoever reads it
                    if (how == "fullBuffer") { int size = int.Parse(args[1]); answer += new string(' ', size - 1 - new UTF8Encoding(false).GetByteCount(answer) % size); }
                    // in one write: a line that came after the next question would be taken for its answer
                    Say(how == "extra" ? answer + "\nSolved in 0.1 s" : answer);
                    break;
            }
        }
        return 0;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    static extern IntPtr GetStdHandle(int which);

    static PlannerProgram Other(string how, params string[] more)
    {
        string exe = Environment.ProcessPath;
        var p = new PlannerProgram { Name = how, Executable = exe, StartSeconds = 30, AnswerSeconds = 30, MaxProcesses = 4 };
        if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)) p.Arguments.Add(typeof(Program).Assembly.Location);
        p.Arguments.Add("--planner");
        p.Arguments.Add(how);
        p.Arguments.AddRange(more);
        return p;
    }

    static PlannerRun NewRun(string team = "Fleet", SimContext context = null) => new PlannerRun { Team = team, Seed = 1, Context = context };

    static bool Within(double seconds, Func<bool> done)
    {
        for (var w = Stopwatch.StartNew(); w.Elapsed.TotalSeconds < seconds; Thread.Sleep(20)) if (done()) return true;
        return done();
    }

    // A folder that a planner runs in: once the programs have ended.
    static void Remove(string folder)
    {
        ExternalPlanner.CloseUnused();
        Within(10, () => { try { Directory.Delete(folder, true); return true; } catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; } });
    }

    static void EndAll() { ExternalPlanner.CloseUnused(); Check(Within(10, () => PlannerProcesses.Count == 0), $"no process is left ({PlannerProcesses.Count})"); }

    // ── the tests ────────────────────────────────────────────────────────

    // An answer that ends where a buffer does is read when it comes, not with the next one.
    static void TestAnswerOfAFullBuffer()
    {
        foreach (int size in new[] { 1024, 4096, 16384 })
        {
            var program = Other("fullBuffer", size.ToString());
            program.AnswerSeconds = 5;
            var planner = new ExternalPlanner(program);
            string problem = null;
            try { RunGrid(planner, 9); }
            catch (PlannerException e) { problem = e.Message; }
            planner.EndRun();
            Check(problem == null, $"answers of {size} bytes are read ({problem})");
        }
        EndAll();
    }

    static void TestOtherProgramSameRun()
    {
        var here = RunGrid(new OptimalAssignment(), 9);
        IBatchPlanning planning = null;
        var planner = new ExternalPlanner(Other("good"));
        var there = RunGrid(planner, 9, 250, (c, d) => planning = d.Planning);
        Check(here.PerMember == there.PerMember && here.Wait == there.Wait && there.Plans > 50, $"the same run ({there.Plans} plans)");
        Check(planner.Hello.Name == "Żubr", $"its texts arrive whole ({planner.Hello.Name})");
        planning.EndRun();
        planning.EndRun();   // twice: nothing more
        EndAll();
        // an error stream that nobody would read stops a program that fills it
        var noisy = new ExternalPlanner(Other("errorsFirst"));
        noisy.StartRun(NewRun());
        Check(noisy.Plan(PlannerRegistry.Example()).Status == PlanStatus.Optimal, "a full error stream does not block it");
        noisy.EndRun();
        EndAll();
    }

    static void TestOtherProgramFails()
    {
        foreach (var (how, says) in new[]
        {
            ("crash", "exit code 3"), ("crash", "the licence of the sölver has expired"), ("hang", "did not answer the question within 1 s"),
            ("nonsense", "not JSON"), ("bytes", "not UTF-8"), ("error", "it says: no plan: division by zero"), ("unknownTask", "T999"),
            ("extra", "'Solved in 0.1 s' when nothing was asked"), ("version", "version 99"), ("silent", "the greeting within 1 s"),
            ("otherRun", "it is ready for the run"), ("chatter", "not JSON"),
            ("closes", "it closed its standard output instead of answering"), ("deep", "Nested more than"), ("otherTeam", "the answer is for the run"), ("crashWithChild", "exit code 3"),
        })
        {
            // elsewhere the runtime of .NET keeps a copy of the output that no program closes: TestPython has one that can
            if (how == "closes" && !OperatingSystem.IsWindows()) continue;
            var program = Other(how);
            if (how == "hang") program.AnswerSeconds = 1;
            if (how == "silent") program.StartSeconds = 1;
            var watch = Stopwatch.StartNew();
            IBatchPlanning planning = null;
            PlannerException e = null;
            try { RunGrid(new ExternalPlanner(program), 9, 30, (c, d) => planning = d.Planning); }
            catch (PlannerException x) { e = x; }
            Check(e != null && e.Message.Contains(says) && e.Message.Contains($"team 'Fleet', planner '{how}'"), $"{how}: '{says}' in: {e?.Message}");
            Check(how is "version" or "silent" or "otherRun" || e?.Snapshot != null && PlanJson.ReadSnapshot(e.Snapshot).Tasks.Count > 0, $"{how}: with the snapshot");
            Check(watch.Elapsed.TotalSeconds < 20, $"{how}: it does not wait for ever ({watch.Elapsed.TotalSeconds:0.0} s)");
            if (how == "crashWithChild" && OperatingSystem.IsWindows())
            {
                int child = int.Parse(System.Text.RegularExpressions.Regex.Match(e.Message, "child (\\d+)").Groups[1].Value);
                Check(watch.Elapsed.TotalSeconds < 10, $"its end is seen though its child holds its output ({watch.Elapsed.TotalSeconds:0.0} s)");
                Check(Within(5, () => { try { return Process.GetProcessById(child).HasExited; } catch (ArgumentException) { return true; } }), "what it started ends with it");
            }
            planning?.EndRun();
            if (how == "unknownTask") EndAll();   // the program is well: it was given back
            Check(PlannerProcesses.Count == 0, $"{how}: no process is left ({PlannerProcesses.Count})");
        }
        // one that says nothing at the end of a run: the run is over and well, and it is told
        var told = new List<string>();
        var sink = SimLog.WarningSink;
        SimLog.WarningSink = told.Add;
        try
        {
            var endless = Other("endless");
            endless.AnswerSeconds = 1;
            var p = new ExternalPlanner(endless);
            p.StartRun(NewRun());
            p.EndRun();
        }
        finally { SimLog.WarningSink = sink; }
        Check(told.Count == 1 && told[0].Contains("'endless'") && told[0].Contains("the end of the run within 1 s") && PlannerProcesses.Count == 0, string.Join(" / ", told));
        var gone = Other("good");
        gone.Executable = Path.Combine(Path.GetTempPath(), "no-such-planner.exe");
        var missing = Fails<InvalidOperationException>(() => new ExternalPlanner(gone).StartRun(NewRun()), "a program that is not there");
        Check(missing != null && missing.Message.Contains("is not on this machine"), missing?.Message);
    }

    static void TestProcessesShared()
    {
        // one run after another: the same process, which remembers nothing of the run before
        var program = Other("good");
        string pid = null;
        for (int i = 0; i < 3; i++)
        {
            var p = new ExternalPlanner(program);
            p.StartRun(NewRun());
            pid = pid ?? p.Hello.PlannerVersion;
            Check(p.Hello.PlannerVersion == pid, "the same process serves the next run");
            Check(p.Plan(PlannerRegistry.Example()).Objective == 1 && p.Plan(PlannerRegistry.Example()).Objective == 2, "and counts from the start of its run");
            p.EndRun();
        }
        // two teams of one run share it; another run at the same time has its own
        SimContext one = new SimClock(1).Context, two = new SimClock(2).Context;
        ExternalPlanner a = new ExternalPlanner(program), b = new ExternalPlanner(program), other = new ExternalPlanner(program);
        a.StartRun(NewRun("A", one)); b.StartRun(NewRun("B", one)); other.StartRun(NewRun("A", two));
        Check(a.Hello.PlannerVersion == b.Hello.PlannerVersion && a.Hello.PlannerVersion != other.Hello.PlannerVersion, "one per run, whatever its teams");
        a.Plan(PlannerRegistry.Example());
        Check(b.Plan(PlannerRegistry.Example()).Objective == 1, "the teams are told apart");
        a.EndRun();
        Check(b.Plan(PlannerRegistry.Example()).Objective == 2, "one team ends, the other goes on");
        b.EndRun(); other.EndRun();
        EndAll();

        // what a run left unread is not taken for the next one's: the process does not serve it
        var untidy = new ExternalPlanner(Other("extra"));
        for (int i = 0; i < 3; i++)
        {
            untidy.StartRun(NewRun());
            Check(untidy.Plan(PlannerRegistry.Example()).Objective == 1, "a run does not pay for the one before");
            untidy.EndRun();
        }
        Check(PlannerProcesses.Count == 0, "a process that says more than it is asked is not used again");

        // two programs of one process each, in models that name them in opposite order: neither waits for the other for ever
        var solo = new[] { "good", "slow" }.Select(h => { var x = Other(h); x.MaxProcesses = 1; return x; }).ToArray();
        var both = Stopwatch.StartNew();
        Parallel.For(0, 4, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            for (int k = 0; k < 5; k++)
            {
                var clock = new SimClock(1);
                var teams = (i % 2 == 0 ? solo : solo.Reverse()).Select((x, n) => new ResourceDispatcher("Team" + n, clock)
                    { Assignment = AssignmentMode.Batch, BatchPeriod = 2, Planning = new FleetPlanning(new ExternalPlanner(x), null, 100) }).ToList();
                FleetPlanning.Reserve(teams, double.PositiveInfinity);
                foreach (var t in teams) t.Start();
                foreach (var t in teams) t.Planning.EndRun();
            }
        });
        Check(both.Elapsed.TotalSeconds < 30, $"twenty runs of two teams took {both.Elapsed.TotalSeconds:0.0} s");
        EndAll();

        // many runs at once, few processes: they take turns, and each gives what it gives alone
        var few = Other("slow");
        few.MaxProcesses = 2;
        var alone = RunGrid(new OptimalAssignment(), 21, 30);
        int most = 0;
        var got = new string[6];
        Parallel.For(0, got.Length, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
        {
            IBatchPlanning planning = null;
            got[i] = RunGrid(new ExternalPlanner(few), 21, 30, (c, d) =>
            {
                planning = d.Planning;
                lock (few) most = Math.Max(most, PlannerProcesses.Count);
            }).PerMember;
            planning.EndRun();
        });
        Check(got.All(g => g == alone.PerMember), "every run is the one it is alone");
        Check(most is 1 or 2, $"never more than two processes ({most})");
        EndAll();
    }

    static void TestProcessesEnd()
    {
        double idle = PlannerProcesses.IdleSeconds, stuck = PlannerProcesses.StuckSeconds;
        try
        {
            // unused for a while: closed, and the program ends by itself
            PlannerProcesses.IdleSeconds = 0.5;
            var p = new ExternalPlanner(Other("good"));
            p.StartRun(NewRun());
            var process = Process.GetProcessById(int.Parse(p.Hello.PlannerVersion));
            Thread.Sleep(1800);
            Check(!process.HasExited, "in use: kept, however long it is asked nothing");
            p.EndRun();
            Check(Within(10, () => PlannerProcesses.Count == 0 && process.HasExited), "unused: closed after a while");
            PlannerProcesses.IdleSeconds = idle;

            // all taken by runs that do nothing: said, not waited for ever
            PlannerProcesses.StuckSeconds = 1;
            var one = Other("good");
            one.MaxProcesses = 1;
            var holds = new ExternalPlanner(one);
            holds.StartRun(NewRun());
            var e = Fails<InvalidOperationException>(() => new ExternalPlanner(one).StartRun(NewRun()), "no process left");
            Check(e != null && e.Message.Contains("held by other runs"), e?.Message);
            PlannerProcesses.StuckSeconds = stuck;
            var waiting = Stopwatch.StartNew();
            Fails<InvalidOperationException>(() => new ExternalPlanner(one).Reserve(new SimClock(1).Context, 0.3), "a run that does not wait");
            Check(waiting.Elapsed.TotalSeconds < 5, "somebody watches it: it says so at once");
            holds.EndRun();
            EndAll();

            // one that is working on its answer is not one that does nothing, however long the others wait
            var thinks = Other("long");
            thinks.MaxProcesses = 1;
            thinks.AnswerSeconds = 20;
            var works = new ExternalPlanner(thinks);
            works.StartRun(NewRun());
            PlannerProcesses.StuckSeconds = 0.5;
            var next = Task.Run(() => { var x = new ExternalPlanner(thinks); x.StartRun(NewRun()); x.EndRun(); });
            Check(works.Plan(PlannerRegistry.Example()).Status == PlanStatus.Optimal, "a long answer");
            works.EndRun();
            Check(((IAsyncResult)next).AsyncWaitHandle.WaitOne(15000) && next.Exception == null, $"the next run waited for it: {next.Exception?.InnerException?.Message}");
            PlannerProcesses.StuckSeconds = stuck;
            EndAll();

            // a run nobody ended does not hold up the one that waits for its process
            Forgotten(one);
            waiting.Restart();
            var after = new ExternalPlanner(one);
            after.StartRun(NewRun());
            Check(waiting.Elapsed.TotalSeconds < 15, $"it is found while another waits ({waiting.Elapsed.TotalSeconds:0.0} s)");
            after.EndRun();
            EndAll();

            // a program that never stops writing leaves nothing of this one behind
            int threads = 0;
            for (int i = 0; i < 12; i++)
            {
                if (i == 2) { Process.GetCurrentProcess().Refresh(); threads = Process.GetCurrentProcess().Threads.Count; }
                var loud = new ExternalPlanner(Other("chatter"));
                loud.StartRun(NewRun());
                Fails<InvalidOperationException>(() => loud.Plan(PlannerRegistry.Example()), "chatter");
            }
            Check(Within(5, () => Process.GetCurrentProcess().Threads.Count < threads + 6), $"its threads end ({threads}, {Process.GetCurrentProcess().Threads.Count})");

            // a run nobody ended
            Forgotten(Other("good"));
            Check(Within(10, () => { GC.Collect(); GC.WaitForPendingFinalizers(); return PlannerProcesses.Count == 0; }), "a run nobody ended gives it up when it is forgotten");

            // a script edited between two runs starts anew
            string script = Path.Combine(Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "simulean-planner-" + Guid.NewGuid().ToString("N"))).FullName, "planner.py");
            string imported = Path.Combine(Path.GetDirectoryName(script), "helpers.py");
            File.WriteAllText(script, "1");
            try
            {
                string Pid() { var o = Other("good", script); o.MaxProcesses = 1; var x = new ExternalPlanner(o); x.StartRun(NewRun()); x.EndRun(); return x.Hello.PlannerVersion; }
                string first = Pid();
                Check(Pid() == first, "the script is the same: the same process");
                File.SetLastWriteTimeUtc(script, DateTime.UtcNow.AddMinutes(1));
                string second = Pid();
                Check(second != first && PlannerProcesses.Count == 1, $"an edited script is started again, in the place of the old one ({PlannerProcesses.Count})");
                File.WriteAllText(imported, "1");
                File.SetLastWriteTimeUtc(imported, DateTime.UtcNow.AddMinutes(2));
                Check(Pid() != second, "and so is one that imports an edited file beside it");
            }
            finally { Remove(Path.GetDirectoryName(script)); }
            EndAll();
        }
        finally { PlannerProcesses.IdleSeconds = idle; PlannerProcesses.StuckSeconds = stuck; }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Forgotten(PlannerProgram program)
    {
        new ExternalPlanner(program).StartRun(NewRun("Fleet", new SimClock(3).Context));
        Check(PlannerProcesses.Count == 1, "it runs");
    }

    static void TestProgramArguments()
    {
        // what is written is what arrives: no shell reads it, no space or quote cuts it
        var given = new[] { "with space", "", "a\"quote", "slash\\", "slash space\\", "two\\\\\"q", "& calc | echo %PATH% $(x) `y`", "ünï→", "--x=\"1 2\"" };
        var p = new ExternalPlanner(Other("arguments", given));
        p.StartRun(NewRun());
        Check(p.Hello.Name == string.Join("|", given), $"the arguments arrive as given: {p.Hello.Name}");
        p.EndRun();
        EndAll();

        string Problem(Action<PlannerProgram> change) { var x = Other("good"); change(x); return x.Problem(); }
        Check(Problem(_ => { }) == null, "a good one: " + Problem(_ => { }));
        Check(Problem(x => x.Executable = "python").Contains("full path"), "a name to look for is refused");
        Check(Problem(x => x.Executable = Path.Combine("..", "planner.exe")).Contains("full path"), "a relative path is refused");
        Check(Problem(x => x.Executable = null) != null && Problem(x => x.Name = " ") != null, "nothing to start, no name");
        Check(Problem(x => x.MaxProcesses = 0) != null && Problem(x => x.AnswerSeconds = 0) != null && Problem(x => x.AnswerSeconds = double.PositiveInfinity) != null, "limits");
        Check(Problem(x => x.Folder = "here").Contains("full path"), "a relative folder is refused");
        string batch = Path.Combine(Path.GetTempPath(), "simulean-" + Guid.NewGuid().ToString("N") + ".cmd");
        File.WriteAllText(batch, "");
        try { Check(Problem(x => x.Executable = batch).Contains("command shell"), "a script of the shell is refused"); }
        finally { File.Delete(batch); }
    }

    static void TestOtherProgramParameters()
    {
        double Weight(params PropertySettings[] given)
        {
            var p = new ExternalPlanner(Other("good"), given, "Team 'Fleet'");
            p.StartRun(NewRun());
            try { return p.Plan(PlannerRegistry.Example()).Bound; } finally { p.EndRun(); }
        }
        Near(Weight(), 2, "its defaults");
        Near(Weight(PropertySettings.Number("weight", 3.5), PropertySettings.Number("exact", 1), PropertySettings.OfText("method", "swap")), 1103.5, "the values given");
        Near(Weight(PropertySettings.OfText("exact", "true"), PropertySettings.OfText("weight", "4")), 104, "given as texts");
        foreach (var (given, says) in new[]
        {
            (PropertySettings.Number("wieght", 1), "weight"), (PropertySettings.OfText("weight", "much"), "is a number"), (PropertySettings.Number("exact", 2), "yes / no"),
        })
        {
            var e = Fails<FormatException>(() => Weight(given), says);
            Check(e != null && e.Message.Contains(says) && e.Message.StartsWith("Team 'Fleet'"), e?.Message);
        }
        EndAll();
    }

    // The full path of a Python 3 on this machine (null: none; the first one on the PATH may be only a link to a shop).
    static string Python()
    {
        foreach (string name in new[] { "python", "python3" })
            try
            {
                using var p = Process.Start(new ProcessStartInfo(name, "-c \"import sys; print(sys.executable if sys.version_info >= (3, 8) else '')\"")
                    { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false });
                string path = p.StandardOutput.ReadToEnd().Trim();
                if (p.WaitForExit(10000) && p.ExitCode == 0 && File.Exists(path)) return path;
            }
            catch (System.ComponentModel.Win32Exception) { }
        return null;
    }

    static void TestPython()
    {
        string python = Python();
        if (python == null) { Console.WriteLine("  skipped: no Python 3 on this machine"); return; }
        string root = AppContext.BaseDirectory;
        while (root != null && !File.Exists(Path.Combine(root, "Tools", "Planner", "simulean_planner.py"))) root = Path.GetDirectoryName(root);
        string package = Path.Combine(root, "Tools", "Planner");
        PlannerProgram Script(string file, params string[] more)
            => new PlannerProgram { Name = Path.GetFileNameWithoutExtension(file), Executable = python, Arguments = new[] { file }.Concat(more).ToList() };

        foreach (int seed in new[] { 5, 9 })
        {
            IBatchPlanning planning = null;
            var batch = RunGrid(null, seed);
            var planned = RunGrid(new ExternalPlanner(Script(Path.Combine(package, "examples", "optimal_assignment.py"))), seed, 250, (c, d) => planning = d.Planning);
            planning.EndRun();
            Check(batch.PerMember == planned.PerMember && batch.Wait == planned.Wait && planned.Plans > 50, $"seed {seed}: the batch's run");
        }
        var nearest = PlannerRegistry.Try(Script(Path.Combine(package, "examples", "nearest_first.py")));
        Check(nearest.Problem == null && nearest.Plan.TasksOf("V1").SequenceEqual(new[] { "T1" }), $"the shortest example: {nearest.Problem}");
        var start = PlannerRegistry.Try(Script(Path.Combine(package, "my_planner.py")));
        Check(start.Problem == null && start.Plan.TasksOf("V1").Count == 1 && start.Hello.Parameters.Single().Key == "weight", $"the one to start from: {start.Problem}");

        string folder = Path.Combine(Path.GetTempPath(), "simulean-python-" + Guid.NewGuid().ToString("N")), script = Path.Combine(folder, "loud ñ.py");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(script, $@"
import os, subprocess, sys
sys.path.insert(0, r'{package}')
from simulean_planner import NO_PLAN, serve
def loud(state):
    print('printed')
    os.write(1, b'written by a library\n')
    subprocess.run([sys.executable, '-c', 'import sys; print(sys.stdin.read(), 1)'])
    state.memory['asked'] = state.memory.get('asked', 0) + 1
    if state.memory['asked'] == state.params['fails']: raise ValueError('ñ is not a number')
    v, t = state.members[1], state.tasks[0]
    assert (state.empty_time(v, t), state.duration(v, t), state.empty_time(v, 'B', start=t)) == (0, 34, 10)
    return {{state.members[0]: [state.tasks[1], 'T3'], 'V2': ['T1']}}
serve(loud, parameters={{'fails': 2}}, version='7')
");
            string closes = Path.Combine(folder, "closes.py");
            File.WriteAllText(closes, $@"
import json, os, sys, time
for line in iter(sys.stdin.readline, ''):
    asked = json.loads(line)
    if asked['type'] == 'plan':
        os.close(1)
        time.sleep(600)
    os.write(1, (json.dumps({{'type': 'hello', 'version': {PlanJson.Version}, 'name': 'closes', 'plannerVersion': '1'}} if asked['type'] == 'hello'
                            else {{'type': 'ready', 'run': asked['run']}}) + '\n').encode())
");
            var closing = new ExternalPlanner(Script(closes));
            closing.StartRun(NewRun());
            var waited = Stopwatch.StartNew();
            var shut = Fails<InvalidOperationException>(() => closing.Plan(PlannerRegistry.Example()), "a program that closes its output");
            Check(shut != null && shut.Message.Contains("it closed its standard output instead of answering"), shut?.Message);
            Check(waited.Elapsed.TotalSeconds < 20, $"it does not wait for ever ({waited.Elapsed.TotalSeconds:0.0} s)");
            EndAll();
            Check(PlannerProcesses.Count == 0, $"no process is left ({PlannerProcesses.Count})");

            // the order of a set of texts is another at each start of Python, unless it is told
            string sets = Path.Combine(folder, "sets.py");
            File.WriteAllText(sets, $@"
import sys
sys.path.insert(0, r'{package}')
from simulean_planner import serve
serve(lambda state: {{'V1': list(set(t.id for t in state.tasks))}}, version='-'.join(set('abcdefghijkl')))
");
            string Order() { var o = new ExternalPlanner(Script(sets)); o.StartRun(NewRun()); o.EndRun(); EndAll(); return o.Hello.PlannerVersion; }
            string order = Order();
            Check(order.Length == 23 && Order() == order, $"two processes see the same order ({order})");
            string kept = Path.Combine(folder, "kept");
            var p = new ExternalPlanner(Script(script, "--save", kept));
            p.StartRun(NewRun("../A/B"));
            var plan = p.Plan(PlannerRegistry.Example());
            Check(p.Hello.Name == "loud" && p.Hello.PlannerVersion == "7" && string.Join(",", plan.TasksOf("V1")) == "T2,T3" && string.Join(",", plan.TasksOf("V2")) == "T1", "a script that prints");
            var e = Fails<InvalidOperationException>(() => p.Plan(PlannerRegistry.Example()), "a script that fails");
            Check(e != null && e.Message.Contains("it says: ValueError: ñ is not a number") && e.Message.Contains("line "), e?.Message);
            string[] files = Directory.GetFiles(kept);
            Check(files.Length == 2 || files.Length == 1, $"the questions were kept ({files.Length})");
            using var replay = Process.Start(new ProcessStartInfo(python) { ArgumentList = { script, "--replay", files[0] }, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false });
            var printed = replay.StandardOutput.ReadToEndAsync();   // its input stays open: nothing it starts may wait for it
            Check(printed.Wait(20000) && printed.Result.Contains("\"V2\": [\"T1\"]"), "a kept question is planned again without SimuLean");

            // with the parameters its run had, not the script's
            string weighs = Path.Combine(folder, "weighs.py"), told = Path.Combine(folder, "told");
            File.WriteAllText(weighs, $@"
import sys
sys.path.insert(0, r'{package}')
from simulean_planner import serve
serve(lambda state: {{'V1': ['T1' if state.params['weight'] == 1 else 'T2']}}, parameters={{'weight': 1}})
");
            var w = new ExternalPlanner(Script(weighs, "--save", told), new[] { new SimuLean.Serialization.PropertySettings { Name = "weight", Value = 5 } });
            w.StartRun(NewRun());
            Check(w.Plan(PlannerRegistry.Example()).TasksOf("V1").Single() == "T2", "the model's weight");
            w.EndRun();
            EndAll();
            using (var again = Process.Start(new ProcessStartInfo(python) { ArgumentList = { weighs, "--replay", Directory.GetFiles(told).Single() }, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false }))
                Check(again.StandardOutput.ReadToEnd().Contains("T2"), "planned again with the model's weight");
            // printed before it serves
            string early = Path.Combine(folder, "early.py");
            File.WriteAllText(early, $@"
print('loading', flush=True)
" + File.ReadAllText(weighs));
            var refused = Fails<InvalidOperationException>(() => new ExternalPlanner(Script(early)).StartRun(NewRun()), "it prints before it serves");
            Check(refused != null && refused.Message.Contains("standard output is for the answers only"), refused?.Message);

            // tried by itself, a plan SimuLean would refuse is told
            (int code, string said) Tried(string plan)
            {
                string wrong = Path.Combine(folder, "wrong.py");
                File.WriteAllText(wrong, $"import sys\nsys.path.insert(0, r'{package}')\nfrom simulean_planner import *\nserve(lambda state: {plan}, reads=['rounds'])\n");
                using var trial = Process.Start(new ProcessStartInfo(python) { ArgumentList = { wrong, "--replay", Path.Combine(package, "examples", "vans.json") }, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false });
                var output = trial.StandardOutput.ReadToEndAsync();
                string errors = trial.StandardError.ReadToEnd();
                trial.WaitForExit(20000);
                return (trial.ExitCode, errors + output.Result);
            }
            foreach (var (given, wrong) in new[] { ("{'V9': ['T1']}", "'V9'"), ("{'V1': ['T1', 'T1']}", "again"), ("Plan({}, ask_again_at=50)", "already"), ("{'V1': [Round([('pickup', 'T1')])]}", "never drops"),
                                                   ("Plan({'V1': ['T1']}, status='Infeasible')", "Infeasible"),
                                                   ("[[r.__setitem__(slice(None), [None] * len(r)) for r in state.matrix(state.members[0], 'distance')], {'V1': [Round([(k, t) for k in ('pickup', 'drop') for t in ('T1', 'T2')])]}][1]", "there is no way"),
                                                   ("{'V1': [Round([(k, t) for k in ('pickup', 'drop') for t in ('T1', 'T2', 'T3')])]}", "capacity is 6") })
            {
                var (code, said) = Tried(given);
                Check(code == 1 && said.Contains(wrong), $"{given}: {code}, {said}");
            }
            Check(Tried("{'V1': [Round([('pickup', 'T1'), ('pickup', 'T2'), ('drop', 'T2'), ('drop', 'T1')])]}").code == 0, "a good round");
        }
        finally { Remove(folder); }
        EndAll();
    }

    static void TestMachinePrograms()
    {
        string folder = Path.Combine(Path.GetTempPath(), "simulean-planners-" + Guid.NewGuid().ToString("N")), file = Path.Combine(folder, "planners.json");
        try
        {
            Check(PlannerRegistry.Load(file).Count == 0 && PlannerRegistry.Find("good", file) == null && !PlannerRegistry.Remove("good", file), "no file: none");
            var program = Other("good", "ñ \"x\"");
            program.MaxProcesses = 3; program.AnswerSeconds = 7.5; program.Folder = Path.GetTempPath();
            PlannerRegistry.Add(program, file);
            PlannerRegistry.Add(Other("crash"), file);
            var back = PlannerRegistry.Find("good", file);
            Check(back.Executable == program.Executable && back.Arguments.SequenceEqual(program.Arguments) && back.Folder == program.Folder
                  && back.MaxProcesses == 3 && back.AnswerSeconds == 7.5 && back.StartSeconds == 30, "read as it was written");
            program.MaxProcesses = 1;
            PlannerRegistry.Add(program, file);
            Check(PlannerRegistry.Load(file).Select(p => p.Name).SequenceEqual(new[] { "good", "crash" }) && PlannerRegistry.Find("good", file).MaxProcesses == 1, "again: in its place");
            Check(Directory.GetFiles(folder).Length == 1, "nothing else is left in the folder");

            var asClass = Other("good"); asClass.Name = nameof(OptimalAssignment);
            Check(Fails<ArgumentException>(() => PlannerRegistry.Add(asClass, file), "the name of a class")?.Message.Contains("C#") == true, "a name has one meaning");
            var relative = Other("good"); relative.Executable = "python";
            Fails<ArgumentException>(() => PlannerRegistry.Add(relative, file), "a program without its path");

            Check(FleetPlanners.Create("good", null, "Team 'Fleet'", file) is ExternalPlanner, "a model's name finds the program");
            Check(FleetPlanners.Create(nameof(OptimalAssignment), null, "Team 'Fleet'", file) is OptimalAssignment, "and a class first");
            var none = Fails<PlannerException>(() => FleetPlanners.Create("goood", null, "Team 'Fleet'", file), "not on this machine");
            Check(none != null && none.Message.Contains("on this machine") && none.Message.Contains("good"), none?.Message);

            var trial = PlannerRegistry.Try(PlannerRegistry.Find("good", file));
            Check(trial.Problem == null && trial.Hello.Name == "Żubr" && trial.StartSeconds > 0 && trial.AnswerSeconds > 0, $"tried: {trial.Problem}");
            Check(PlannerRegistry.Try(Other("crash")).Problem.Contains("licence"), "tried, and it fails: why");
            Check(PlannerRegistry.Try(Other("unknownTask")).Problem.Contains("T999"), "tried, and its plan is not valid: why");
            EndAll();

            Check(PlannerRegistry.Remove("good", file) && PlannerRegistry.Find("good", file) == null && PlannerRegistry.Find("crash", file) != null, "removed");
            File.WriteAllText(file, "{\"format\": 1, \"planners\": [");
            var broken = Fails<FormatException>(() => PlannerRegistry.Load(file), "a broken file");
            string nameless = Path.Combine(folder, "nameless.json");
            File.WriteAllText(nameless, "{\"format\": 1, \"planners\": [{\"nmae\": \"x\"}]}");
            Fails<FormatException>(() => PlannerRegistry.Load(nameless), "no name");
            Check(broken != null && broken.Message.Contains(Path.GetFileName(file)) && !broken.Message.Contains(folder), broken?.Message);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
