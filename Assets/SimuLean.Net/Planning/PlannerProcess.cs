using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;

namespace SimuLean.Planning
{
    /// <summary>
    /// One live process of a planner. A question is a line, its answer the next line. Whoever asks never waits longer than the
    /// time given, whatever the program does: its three streams have a thread each, so a program that does not read, does not
    /// write or fills its error stream blocks only its own.
    /// </summary>
    internal sealed class PlannerProcess
    {
        private const int MaxLine = 64 * 1024 * 1024;       // bytes of one answer: more is not a plan
        private const int ErrorLines = 12, ErrorLineLength = 400;

        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        private readonly Process process;
        private readonly ProcessTree tree;
        private readonly BlockingCollection<string> questions = new BlockingCollection<string>();
        private readonly BlockingCollection<string> answers = new BlockingCollection<string>(2);   // a program that never stops writing waits here
        private readonly Queue<string> errors = new Queue<string>();
        private readonly Thread errorThread;
        private volatile string unreadable;
        private int closed;
        /// <summary>Asked to end, or ended.</summary>
        public bool Closed => Volatile.Read(ref closed) != 0;

        /// <summary>The newest change of its files when it was started (<see cref="PlannerProgram.Changed"/>).</summary>
        public long Changed { get; }
        /// <summary>The hash of its files when it was started (<see cref="PlannerProgram.SourceHash"/>), null when not known.</summary>
        public string SourceHash { get; }
        public PlannerHello Hello { get; }

        /// <summary>Starts <paramref name="program"/> and greets it; an <see cref="InvalidOperationException"/> says why it cannot.</summary>
        public PlannerProcess(PlannerProgram program)
        {
            Changed = program.Changed();
            try { SourceHash = program.SourceHash(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { /* only told: the program may read what this one may not */ }
            var start = new ProcessStartInfo
            {
                FileName = program.Executable, Arguments = program.CommandArguments(), WorkingDirectory = program.WorkingFolder(),
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            };
            // Python orders its sets by a number drawn at each start: a plan that depended on it would change with the process
            start.EnvironmentVariables["PYTHONHASHSEED"] = "0";
            try { process = Process.Start(start); }
            catch (Exception e) { throw new InvalidOperationException(program.WithoutPaths($"'{program.Executable}' cannot be started: {e.Message}"), e); }
            tree = new ProcessTree(process);
            Run(WriteQuestions, "questions");
            Run(ReadAnswers, "answers");
            errorThread = Run(ReadErrors, "errors");
            try
            {
                Hello = PlanJson.ReadHello(Ask(PlanJson.Hello(), program.StartSeconds, "the greeting"));
                if (Hello.Version != PlanJson.Version)
                    throw new InvalidOperationException($"it speaks version {Hello.Version} of the planner messages and SimuLean version {PlanJson.Version}: use the planner package of this SimuLean");
            }
            catch (Exception e)
            {
                Kill();
                throw e is InvalidOperationException ? e : new InvalidOperationException("its greeting is not valid: " + e.Message +
                        (e is FormatException ? ". Its standard output is for the answers only: a script may print there once it has called serve, not before" : "") + ErrorTail(), e);
            }
        }

        private static Thread Run(ThreadStart work, string what)
        {
            var t = new Thread(work) { IsBackground = true, Name = "SimuLean planner " + what };
            t.Start();
            return t;
        }

        public bool Alive
        {
            get
            {
                if (closed != 0 || answers.IsAddingCompleted) return false;
                return !HasEnded();
            }
        }

        /// <summary>It wrote something nobody has read.</summary>
        public bool HasStray => answers.Count > 0;

        /// <summary>The answer to <paramref name="question"/>; when there is none the process is ended, and an
        /// <see cref="InvalidOperationException"/> says why with the last of its error stream.</summary>
        public string Ask(string question, double seconds, string what)
        {
            // a line nobody asked for would be taken for the answer to this question
            if (answers.TryTake(out string stray)) throw Failed($"it wrote '{Short(stray)}' when nothing was asked: its standard output is for the answers only");
            Tell(question);
            string answer;
            bool ended = false;
            for (var watch = Stopwatch.StartNew(); !answers.TryTake(out answer, 100) && !answers.IsCompleted && watch.Elapsed.TotalSeconds < seconds;)
                // its output stays open while a program it started lives: its own end is looked at too, its last words read first
                if (HasEnded() && !answers.TryTake(out answer, 500)) { ended = true; break; }
                else if (answer != null) break;
            if (answer != null) return answer;
            if (unreadable != null) throw Failed(unreadable);
            if (!ended && !answers.IsCompleted)
                throw Failed($"it did not answer {what} within {seconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} s of real time");
            if (!ended && !HasEnded() && !process.WaitForExit(500)) throw Failed($"it closed its standard output instead of answering {what}");
            string code = "";
            try { if (process.WaitForExit(2000)) code = $" (exit code {process.ExitCode})"; } catch (Exception e) when (e is InvalidOperationException || e is SystemException) { }
            throw Failed($"it ended{code} instead of answering {what}");
        }

        private bool HasEnded() { try { return process.HasExited; } catch (InvalidOperationException) { return true; } }

        private void Tell(string message)
        {
            try { questions.Add(message); } catch (InvalidOperationException) { /* closed: the next question says so */ }
        }

        /// <summary>Ends it at once and gives the error for the caller to throw.</summary>
        public InvalidOperationException Failed(string problem)
        {
            Kill();
            return new InvalidOperationException(problem + ErrorTail());
        }

        private string ErrorTail()
        {
            errorThread?.Join(500);   // what it wrote as it ended
            lock (errors) return errors.Count == 0 ? "" : ". The last of its error stream:\n" + string.Join("\n", errors);
        }

        private static string Short(string s) => s.Length <= 200 ? s : s.Substring(0, 200) + "…";

        // ── its streams ──────────────────────────────────────────────────────

        private void WriteQuestions()
        {
            try
            {
                using (var to = process.StandardInput.BaseStream)
                    foreach (string q in questions.GetConsumingEnumerable())
                    {
                        byte[] bytes = Utf8.GetBytes(q + "\n");
                        to.Write(bytes, 0, bytes.Length);
                        to.Flush();
                    }
            }
            catch (Exception) { /* it does not read any more: its answers end too, or the time runs out */ }
        }

        private void ReadAnswers()
        {
            try
            {
                foreach (string answer in Lines(process.StandardOutput.BaseStream, Utf8, MaxLine))
                {
                    if (answer == null) { unreadable = "it wrote a line without end"; return; }
                    string text = answer.Trim();
                    if (text.Length > 0) answers.Add(text);
                }
            }
            catch (DecoderFallbackException) { unreadable = "its standard output is not UTF-8"; }
            catch (Exception) { /* ended */ }
            finally { try { answers.CompleteAdding(); } catch (ObjectDisposedException) { } }
        }

        // The lines of a stream, each as soon as its end comes. A StreamReader does not serve: when what has come fills its buffer
        // exactly it waits for more before it gives any of it. In UTF-8 no other character holds the byte of a line's end.
        // One longer than longest gives a null; beyond kept bytes the rest of a line is passed over;
        // unfinished: what comes after the last line end counts too.
        private static IEnumerable<string> Lines(Stream from, Encoding encoding, int longest, int kept = int.MaxValue, bool unfinished = false)
        {
            var buffer = new byte[16384];
            var line = new MemoryStream();
            bool first = true;
            string Text()
            {
                byte[] bytes = line.GetBuffer();
                int length = (int)line.Length, mark = first && length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
                first = false;
                line.SetLength(0);
                return encoding.GetString(bytes, mark, length - mark);
            }
            for (int n; (n = from.Read(buffer, 0, buffer.Length)) > 0;)
                for (int i = 0; i < n;)
                {
                    int end = Array.IndexOf(buffer, (byte)'\n', i, n - i), stop = end < 0 ? n : end;
                    line.Write(buffer, i, (int)Math.Min(stop - i, Math.Max(0, kept - line.Length)));
                    if (line.Length > longest) { yield return null; yield break; }
                    if (end >= 0) yield return Text();
                    i = stop + 1;
                }
            if (unfinished && line.Length > 0) yield return Text();
        }

        private void ReadErrors()
        {
            try
            {
                foreach (string line in Lines(process.StandardError.BaseStream, new UTF8Encoding(false, false), int.MaxValue, 4 * ErrorLineLength, unfinished: true))
                {
                    string text = line.TrimEnd();
                    if (text.Length == 0) continue;
                    if (text.Length > ErrorLineLength) text = text.Substring(0, ErrorLineLength);
                    lock (errors) { errors.Enqueue(text); if (errors.Count > ErrorLines) errors.Dequeue(); }
                }
            }
            catch (Exception) { /* ended */ }
        }

        // ── its end ──────────────────────────────────────────────────────────

        /// <summary>Asks it to end by closing its input; one that goes on is ended. Then <paramref name="ended"/>.</summary>
        public void Close(Action ended)
        {
            if (Interlocked.Exchange(ref closed, 1) != 0) return;
            questions.CompleteAdding();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { process.WaitForExit(3000); } catch (Exception) { /* already gone */ }
                ended();
            });
        }

        /// <summary>Ends it at once.</summary>
        public void Kill()
        {
            Interlocked.Exchange(ref closed, 1);
            questions.CompleteAdding();
            tree.End();
            answers.CompleteAdding();   // the thread that reads them may be waiting for room
        }
    }

    /// <summary>
    /// The live planner processes of this program. Starting one is slow (an interpreter, a solver), so a process serves one
    /// run after another: it is lent to a run, the same for all its teams, and given back when the run ends. Never more of a
    /// program than it allows; runs that wait for one are served as they came. One that waits unused for a while is closed.
    /// </summary>
    internal static class PlannerProcesses
    {
        /// <summary>How long (s) an unused process is kept, and how long a run waits for one when those there are do nothing.</summary>
        internal static double IdleSeconds = 60, StuckSeconds = 300;

        private sealed class Pool
        {
            public int Live;                                  // lent, unused, starting and ending: each may hold a licence
            public int Asked;                                 // with a question to answer, for as long as its program allows
            public readonly List<(PlannerProcess process, long since)> Unused = new List<(PlannerProcess, long)>();   // the last one used at the end
            public readonly LinkedList<object> Waiting = new LinkedList<object>();
            public long LastUse = Stopwatch.GetTimestamp();
        }

        private sealed class Loan
        {
            public PlannerProcess Process;
            public Pool Pool;
            public int Users;
        }

        /// <summary>What a run holds, by program. Its finaliser ends the processes of a run that nobody ended.</summary>
        private sealed class Loans
        {
            public readonly Dictionary<string, Loan> Held = new Dictionary<string, Loan>(StringComparer.Ordinal);
            ~Loans() { foreach (var h in Held.Values) End(h.Process, h.Pool); }
        }

        private static readonly object gate = new object();
        private static readonly Dictionary<string, Pool> pools = new Dictionary<string, Pool>(StringComparer.Ordinal);
        private static readonly HashSet<PlannerProcess> all = new HashSet<PlannerProcess>();
        private static readonly ConditionalWeakTable<object, Loans> runs = new ConditionalWeakTable<object, Loans>();
        private static Timer sweeper;

        static PlannerProcesses()
        {
            // a reload of the editor's code, or the end of the program: none is left behind
            AppDomain.CurrentDomain.DomainUnload += (s, e) => EndAll();
            AppDomain.CurrentDomain.ProcessExit += (s, e) => EndAll();
        }

        /// <summary>The processes alive now.</summary>
        internal static int Count { get { lock (gate) return all.Count; } }

        /// <summary>The process of <paramref name="program"/> that serves <paramref name="run"/>: the one it holds already, an
        /// unused one, or a new one; waits its turn while all it may have are lent, at most <paramref name="patience"/> s.</summary>
        public static PlannerProcess Take(object run, PlannerProgram program, double patience = double.PositiveInfinity)
        {
            string problem = program.Problem();
            if (problem != null) throw new InvalidOperationException(problem);
            string key = program.Key();
            long changed = program.Changed();
            Loans loans = runs.GetOrCreateValue(run);
            Pool pool;
            lock (gate)
            {
                if (loans.Held.TryGetValue(key, out var held)) { held.Users++; return held.Process; }
                bool collected = false;
                if (!pools.TryGetValue(key, out pool)) pools[key] = pool = new Pool();
                var turn = pool.Waiting.AddLast(new object());
                long since = Stopwatch.GetTimestamp();
                try
                {
                    while (true)
                    {
                        if (pool.Waiting.First == turn)
                        {
                            while (pool.Unused.Count > 0)
                            {
                                var u = pool.Unused[pool.Unused.Count - 1].process;
                                pool.Unused.RemoveAt(pool.Unused.Count - 1);
                                if (u.Alive && !u.HasStray && u.Changed == changed)
                                {
                                    loans.Held[key] = new Loan { Process = u, Pool = pool, Users = 1 };
                                    pool.LastUse = Stopwatch.GetTimestamp();
                                    return u;
                                }
                                End(u, pool);   // ended, or it runs files that have changed
                            }
                            if (pool.Live < program.MaxProcesses) { pool.Live++; pool.LastUse = Stopwatch.GetTimestamp(); break; }
                        }
                        double silent = pool.Asked > 0 ? 0 : Seconds(pool.LastUse), waited = Seconds(since);
                        if (silent >= StuckSeconds && waited >= StuckSeconds || waited >= patience)
                            throw new InvalidOperationException($"its {pool.Live} process(es), the most it may have, are held by other runs (a study, or a scene that is paused?): end them, or allow it more processes");
                        // the run that holds it may be one that nobody ended: this one, waiting, makes no garbage of its own
                        if (!collected && silent >= 1 && waited >= 1) { collected = true; GC.Collect(); }
                        Monitor.Wait(gate, 200);
                    }
                }
                finally
                {
                    pool.Waiting.Remove(turn);
                    Monitor.PulseAll(gate);
                }
            }
            PlannerProcess process;
            try { process = new PlannerProcess(program); }
            catch
            {
                lock (gate) { pool.Live--; Monitor.PulseAll(gate); }
                throw;
            }
            lock (gate)
            {
                all.Add(process);
                loans.Held[key] = new Loan { Process = process, Pool = pool, Users = 1 };
                if (sweeper == null) sweeper = new Timer(_ => Sweep(), null, 1000, 1000);
            }
            return process;
        }

        private static Loan LoanOf(object run, PlannerProcess process, out Loans loans, out string key)
        {
            key = null;
            if (runs.TryGetValue(run, out loans))
                foreach (var h in loans.Held)
                    if (ReferenceEquals(h.Value.Process, process)) { key = h.Key; return h.Value; }
            return null;
        }

        /// <summary><see cref="PlannerProcess.Ask"/> for its run: those who wait for a process go on waiting meanwhile.</summary>
        public static string Ask(object run, PlannerProcess process, string question, double seconds, string what)
        {
            Pool pool;
            lock (gate)
            {
                pool = LoanOf(run, process, out _, out _)?.Pool;
                if (pool != null) pool.Asked++;
            }
            try { return process.Ask(question, seconds, what); }
            finally
            {
                if (pool != null) lock (gate) { pool.Asked--; pool.LastUse = Stopwatch.GetTimestamp(); }
            }
        }

        /// <summary>One user of the run's process is done with it: the last one gives it back; a <paramref name="failed"/> one
        /// is ended, for all.</summary>
        public static void Return(object run, PlannerProcess process, bool failed)
        {
            lock (gate)
            {
                var loan = LoanOf(run, process, out var loans, out string key);
                if (loan == null) return;
                if (!failed && --loan.Users > 0) return;
                loans.Held.Remove(key);
                loan.Pool.LastUse = Stopwatch.GetTimestamp();
                if (!failed && process.Alive && !process.HasStray) loan.Pool.Unused.Add((process, Stopwatch.GetTimestamp()));
                else End(process, loan.Pool);
                Monitor.PulseAll(gate);
            }
        }

        private static void End(PlannerProcess process, Pool pool)
        {
            process.Kill();
            lock (gate)
            {
                if (all.Remove(process)) pool.Live--;
                Monitor.PulseAll(gate);
            }
        }

        private static double Seconds(long since) => (Stopwatch.GetTimestamp() - since) / (double)Stopwatch.Frequency;

        private static void Sweep() => Close(IdleSeconds);

        /// <summary>Closes the processes that serve no run now, and waits for the end of those closed, at most
        /// <paramref name="seconds"/>.</summary>
        public static void CloseUnused(double seconds)
        {
            Close(0);
            long since = Stopwatch.GetTimestamp();
            lock (gate)
                for (double left; (left = seconds - Seconds(since)) > 0 && all.Any(p => p.Closed);) Monitor.Wait(gate, TimeSpan.FromSeconds(left));
        }

        private static void Close(double unusedFor)
        {
            var old = new List<(PlannerProcess process, Pool pool)>();
            lock (gate)
            {
                foreach (var pool in pools.Values)
                    pool.Unused.RemoveAll(u =>
                    {
                        if (Seconds(u.since) < unusedFor && u.process.Alive) return false;
                        old.Add((u.process, pool));
                        return true;
                    });
                if (all.Count == 0) { sweeper?.Dispose(); sweeper = null; }
            }
            foreach (var (p, pool) in old) p.Close(() => End(p, pool));   // it counts until it has ended
        }

        private static void EndAll()
        {
            List<PlannerProcess> now;
            lock (gate) { now = new List<PlannerProcess>(all); all.Clear(); pools.Clear(); }
            foreach (var p in now) p.Kill();
        }
    }
}
