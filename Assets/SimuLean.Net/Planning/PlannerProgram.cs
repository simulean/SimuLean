using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SimuLean.Planning
{
    /// <summary>
    /// A planner that is another program (Python, or any language): what to start and within which limits. It speaks the
    /// messages of <see cref="PlanJson"/>, one per line, over its standard input and output (<see cref="ExternalPlanner"/>).
    /// A model never holds one: it names it, and the program is registered on each machine by a person.
    /// </summary>
    public sealed class PlannerProgram
    {
        /// <summary>The name a model uses for it.</summary>
        public string Name { get; set; }
        /// <summary>The full path of what is started (for Python, its <c>python.exe</c>): never a name to look for, nor a
        /// command line.</summary>
        public string Executable { get; set; }
        /// <summary>Its arguments, one each (for Python, the full path of the script).</summary>
        public List<string> Arguments { get; set; } = new List<string>();
        /// <summary>The folder it runs in (null = that of the first argument that is a file, else the executable's).</summary>
        public string Folder { get; set; }
        /// <summary>The most processes of it at once, one per run at the same time (a solver's licence may allow few). A run
        /// that finds them all taken waits its turn.</summary>
        public int MaxProcesses { get; set; } = Math.Max(1, Environment.ProcessorCount);
        /// <summary>The real time (s) it may take to start, and to answer one question. Past it the run stops with an error:
        /// going on without its plan would make the results depend on the speed of the machine.</summary>
        public double StartSeconds { get; set; } = 60;
        public double AnswerSeconds { get; set; } = 60;

        /// <summary>What stops it from being started (null = nothing).</summary>
        public string Problem()
        {
            if (string.IsNullOrWhiteSpace(Name)) return "it has no name";
            if (Name != Name.Trim()) return $"its name '{Name}' begins or ends with a space";
            string path = PathProblem(Executable, "the program");
            if (path != null) return path;
            if (!File.Exists(Executable)) return $"the program '{Executable}' is not on this machine";
            string extension = Path.GetExtension(Executable).ToLowerInvariant();
            // Windows gives these to its shell, which reads the arguments as commands
            if (extension == ".bat" || extension == ".cmd") return $"'{Executable}' is a script of the command shell: give the program it starts, and its arguments";
            foreach (string a in Arguments ?? new List<string>())
                if (a == null || a.IndexOf('\0') >= 0) return "an argument is not a text";
            if (!string.IsNullOrEmpty(Folder))
            {
                path = PathProblem(Folder, "the folder");
                if (path != null) return path;
                if (!Directory.Exists(Folder)) return $"the folder '{Folder}' is not on this machine";
            }
            if (MaxProcesses < 1) return "it must be allowed at least one process";
            if (!(StartSeconds > 0) || !(AnswerSeconds > 0) || StartSeconds > MaxSeconds || AnswerSeconds > MaxSeconds)
                return "its times to start and to answer must be above 0 and at most a day";
            return null;
        }

        private const double MaxSeconds = 86400;

        /// <summary><paramref name="text"/> without where the program lies: a run's error travels with its results.</summary>
        internal string WithoutPaths(string text)
        {
            if (!string.IsNullOrEmpty(Executable)) text = text.Replace(Executable, Path.GetFileName(Executable));
            return string.IsNullOrEmpty(Folder) ? text : text.Replace(Folder, "(its folder)");
        }

        private static string PathProblem(string path, string what)
        {
            if (string.IsNullOrWhiteSpace(path)) return $"{what} is not given";
            try
            {
                // rooted is not enough: "\x" and "C:x" depend on the current drive and folder
                if (Path.IsPathRooted(path) && string.Equals(Path.GetFullPath(path), path.Replace('/', Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) return null;
            }
            catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is IOException) { return $"{what} '{path}' is not a path: {e.Message}"; }
            return $"{what} '{path}' must be a full path";
        }

        internal string WorkingFolder()
        {
            if (!string.IsNullOrEmpty(Folder)) return Folder;
            foreach (string a in Arguments)
                if (PathProblem(a, "") == null && File.Exists(a)) return Path.GetDirectoryName(a);
            return Path.GetDirectoryName(Executable);
        }

        /// <summary>What two of them have in common to share their processes: the same program with the same arguments.</summary>
        internal string Key() => Executable + "\0" + WorkingFolder() + "\0" + string.Join("\0", Arguments);

        /// <summary>The newest change of its files: a process started before runs the old ones. The files are the executable, the
        /// arguments that are files (a script) and the files of their kind beside them (what a script imports).</summary>
        internal long Changed()
        {
            // every file counts, not only the newest: one may be put back as it was, or taken away
            long all = 0;
            void Add(string file)
            {
                long one = File.GetLastWriteTimeUtc(file).Ticks;
                foreach (char c in file) one = unchecked(one * 31 + c);
                all = unchecked(all * 1000003 + one);
            }
            Add(Executable);
            var files = new List<string>(new HashSet<string>(SourceFiles(), StringComparer.Ordinal));
            files.Sort(StringComparer.Ordinal);
            foreach (string file in files) Add(file);
            return all;
        }

        // The arguments that are files and, beside each, the files of its kind.
        private IEnumerable<string> SourceFiles()
        {
            string folder = WorkingFolder();
            foreach (string a in Arguments)
            {
                string file;
                try { file = Path.Combine(folder, a); } catch (ArgumentException) { continue; }
                if (!File.Exists(file)) continue;
                yield return file;
                string kind = Path.GetExtension(file);
                if (kind.Length < 2) continue;
                foreach (string beside in Directory.EnumerateFiles(Path.GetDirectoryName(file), "*" + kind)) yield return beside;
            }
        }

        /// <summary>The first 8 hexadecimal digits of the SHA-256 of its files (<see cref="Changed"/>): the executable, those its
        /// arguments name and the ones of their kind beside them; names and contents, carriage returns left out as for a choice
        /// rule. What the program finds by itself (<c>python -m module</c>, a library) is not in it.</summary>
        internal string SourceHash()
        {
            var files = new SortedDictionary<string, string>(StringComparer.Ordinal);   // by name: the folder it lies in changes nothing
            foreach (string f in SourceFiles()) files[Path.GetFileName(f)] = f;
            files[Path.GetFileName(Executable)] = Executable;
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                foreach (var kv in files)
                {
                    byte[] name = System.Text.Encoding.UTF8.GetBytes(kv.Key + "\n");
                    sha.TransformBlock(name, 0, name.Length, null, 0);
                    var block = new byte[65536];   // a block at a time: a data file may be large
                    using (var from = File.OpenRead(kv.Value))
                        for (int n; (n = from.Read(block, 0, block.Length)) > 0;)
                        {
                            int kept = 0;
                            for (int i = 0; i < n; i++) if (block[i] != 13) block[kept++] = block[i];
                            sha.TransformBlock(block, 0, kept, null, 0);
                        }
                }
                sha.TransformFinalBlock(new byte[0], 0, 0);
                return string.Concat(Array.ConvertAll(sha.Hash, b => b.ToString("x2"))).Substring(0, 8);
            }
        }

        /// <summary>The arguments as one text that every program reads back as they are (no shell takes part).</summary>
        internal string CommandArguments()
        {
            var b = new StringBuilder();
            foreach (string a in Arguments)
            {
                if (b.Length > 0) b.Append(' ');
                if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0) { b.Append(a); continue; }
                b.Append('"');
                for (int i = 0; i < a.Length; i++)
                {
                    int slashes = 0;
                    while (i < a.Length && a[i] == '\\') { slashes++; i++; }
                    if (i == a.Length) { b.Append('\\', 2 * slashes); break; }   // before the closing quote
                    if (a[i] == '"') b.Append('\\', 2 * slashes + 1).Append('"');
                    else b.Append('\\', slashes).Append(a[i]);
                }
                b.Append('"');
            }
            return b.ToString();
        }
    }
}
