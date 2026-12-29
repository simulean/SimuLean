using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SimuLean.Data;
using SimuLean.Unity;
using SimuLean.Unity.Editor;
using UnityEditor;

namespace SimuLean.Gis.Editor
{
    /// <summary>
    /// The sources of roads and of pictures of a map on the web, those a person turned on in this computer's project, and the download that is going on. A file is
    /// saved beside the model with a note of where it comes from; importing it is another step (<see cref="RoadImporter"/>).
    /// </summary>
    [InitializeOnLoad]
    public static class RoadDownloads
    {
        // of the person and this computer: never in the repository of the project
        internal static string SourcesFile = "UserSettings/SimuLeanRoadSources.json";

        /// <summary>A download: running, done or failed.</summary>
        public sealed class Job
        {
            public string Source, File, State = "running", Error;
            public long Bytes;
            public double SquareKm;
            public int Roads, Places;
            /// <summary>What it brings: <c>roads</c>, <c>pictures</c> or <c>buildings</c>.</summary>
            public string What = "roads";
            /// <summary>The buildings that came.</summary>
            public int Buildings;
            /// <summary>What was asked for, to know the same request again; whether its end was told to whom asked.</summary>
            internal string Request;
            internal bool Told;
            internal Task Task;
            internal Func<List<string>, List<FloorPlanUnderlay>> WhenDone;
            internal List<string> Files = new List<string>();
            /// <summary>The maps laid with it.</summary>
            internal List<FloorPlanUnderlay> Laid;
            internal CancellationTokenSource Stop = new CancellationTokenSource();
        }

        public static Job Current { get; private set; }

        static RoadDownloads()
        {
            EditorApplication.update += Pump;
            AssemblyReloadEvents.beforeAssemblyReload += () => Current?.Stop.Cancel();
        }

        // ── sources ──────────────────────────────────────────────────────────

        private static Dictionary<string, object> Saved()
        {
            try { return File.Exists(SourcesFile) ? MiniJson.Parse(File.ReadAllText(SourcesFile)) as Dictionary<string, object> ?? new Dictionary<string, object>() : new Dictionary<string, object>(); }
            catch (Exception e) when (e is IOException || e is FormatException || e is ArgumentException) { return new Dictionary<string, object>(); }
        }

        private static void Save(Dictionary<string, object> saved)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SourcesFile));
            File.WriteAllText(SourcesFile, MiniJson.Serialize(saved));
        }

        private static List<string> On(Dictionary<string, object> saved) => (saved.GetList("on") ?? new List<object>()).OfType<string>().ToList();

        /// <summary>Those that come described and those the person added.</summary>
        public static List<RoadSource> Sources()
        {
            var all = RoadSource.Known();
            foreach (var o in (Saved().GetList("own") ?? new List<object>()).OfType<Dictionary<string, object>>())
                all.Add(new RoadSource
                {
                    Name = o.GetString("name", ""), Url = o.GetString("url", ""), Kind = Enum.TryParse(o.GetString("kind"), out RoadSource.Way way) ? way : RoadSource.Way.Overpass,
                    Credit = o.GetString("credit", ""), Licence = o.GetString("licence", ""), Rule = "Added by you.", Reading = o.GetObject("answers"),
                });
            return all;
        }

        public static bool IsOwn(RoadSource s) => RoadSource.Known().All(k => k.Name != s.Name);
        // (turned on for an address: one that changes is asked again)
        private static string KeyOf(RoadSource s) => s.Name + " " + s.Url;
        public static bool IsOn(RoadSource s) => On(Saved()).Contains(KeyOf(s));

        /// <summary>Turns a source on or off: only from the window, where the person reads its rule.</summary>
        internal static void SetOn(RoadSource s, bool on)
        {
            var saved = Saved();
            var names = On(saved);
            names.Remove(KeyOf(s));
            if (on) names.Add(KeyOf(s));
            saved["on"] = names.Cast<object>().ToList();
            Save(saved);
        }

        internal static void Add(RoadSource s)
        {
            string wrong = s.Problem() ?? (Sources().Exists(o => o.Name == s.Name) ? $"there is a source called '{s.Name}'" : null);
            if (wrong != null) throw new FormatException(wrong + ".");
            var saved = Saved();
            var own = saved.GetList("own") ?? new List<object>();
            own.Add(new Dictionary<string, object> { ["name"] = s.Name, ["url"] = s.Url, ["kind"] = s.Kind.ToString(), ["credit"] = s.Credit, ["licence"] = s.Licence });
            saved["own"] = own;
            Save(saved);
        }

        internal static void Remove(RoadSource s)
        {
            SetOn(s, false);
            var saved = Saved();
            saved["own"] = (saved.GetList("own") ?? new List<object>()).Where(o => (o as Dictionary<string, object>)?.GetString("name") != s.Name).ToList();
            Save(saved);
        }

        // ── the download ─────────────────────────────────────────────────────

        /// <summary>Starts to download into the folder of the model of <paramref name="scenePath"/>. One at a time, from a source that is on.</summary>
        public static Job Start(RoadSource source, RoadRequest request, string name, string scenePath)
        {
            Ready(source);
            request.Check();
            string file = string.IsNullOrWhiteSpace(name)
                ? string.Format(CultureInfo.InvariantCulture, "roads_{0:0.###}_{1:0.###}", (request.Area.South + request.Area.North) / 2, (request.Area.West + request.Area.East) / 2)
                : name.Trim();
            if (file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new FormatException($"'{file}' cannot be the name of a file.");
            string folder = Path.GetDirectoryName(RoadImporter.AssetPathFor(file, scenePath)).Replace('\\', '/');
            Directory.CreateDirectory(folder);
            string path = Free(folder + "/" + file, RoadDownload.Extension(source));
            var job = Current = new Job { Source = source.Name, File = path, SquareKm = request.Area.SquareKm };
            string full = Path.GetFullPath(path);
            var note = NoteFor(source, request.Area);
            note["roads"] = request.Streets ? "main roads and streets" : "main roads";
            var answers = source.Reading != null ? new Dictionary<string, object>(source.Reading) : new Dictionary<string, object>();
            if (!string.IsNullOrWhiteSpace(request.PlaceTag) && source.Kind == RoadSource.Way.Overpass) answers["tag"] = request.PlaceTag.Trim();
            if (answers.Count > 0) note["answers"] = answers;
            job.Task = Task.Run(() =>
            {
                var map = RoadDownload.Save(source, request, full, Agent, job.Stop.Token, n => job.Bytes = n);
                job.Roads = map.Roads.Count;
                job.Places = map.Places.Count;
                WriteNote(full, note);
            });
            return job;
        }

        /// <summary>Starts to download the pictures of <paramref name="areas"/> into <paramref name="folder"/>, one after another, each with
        /// <paramref name="longest"/> pixels at most; <paramref name="whenDone"/> gets the files, on the editor's thread.</summary>
        internal static Job StartPictures(RoadSource source, IReadOnlyList<GeoArea> areas, int longest, string folder, string request, Func<List<string>, List<FloorPlanUnderlay>> whenDone)
        {
            Ready(source);
            Directory.CreateDirectory(folder);
            var job = Current = new Job { Source = source.Name, File = folder, SquareKm = areas.Sum(a => a.SquareKm), What = "pictures", Request = request, WhenDone = whenDone };
            string root = Path.GetFullPath(".") + Path.DirectorySeparatorChar;
            job.Task = Task.Run(() =>
            {
                long before = 0;
                foreach (var area in areas)
                {
                    if (job.Files.Count > 0 && job.Stop.Token.WaitHandle.WaitOne(500)) job.Stop.Token.ThrowIfCancellationRequested();     // (a server that is shared)
                    string name = string.Format(CultureInfo.InvariantCulture, "map_{0:0.###}_{1:0.###}", (area.South + area.North) / 2, (area.West + area.East) / 2);
                    string path = Free(folder + "/" + name, "", ".png", ".jpg");
                    string file = MapPicture.Save(source, area, root + path, Agent, job.Stop.Token, n => job.Bytes = before + n, longest);
                    before = job.Bytes;
                    var note = NoteFor(source, area);
                    note["pixels"] = longest;
                    WriteNote(file, note);
                    job.Files.Add(path + Path.GetExtension(file));
                }
            });
            return job;
        }

        /// <summary>Starts to download the buildings of <paramref name="request"/> into <paramref name="folder"/>.</summary>
        internal static Job StartBuildings(RoadSource source, BuildingRequest request, string folder, string name)
        {
            Ready(source);
            request.Check();
            Directory.CreateDirectory(folder);
            string path = Free(folder + "/" + name, ".osm"), full = Path.GetFullPath(path);
            var job = Current = new Job { Source = source.Name, File = path, SquareKm = request.SquareKm, What = "buildings", Request = request.Query() };
            var note = NoteFor(source, default);
            note.Remove("area");
            note["asked"] = request.Query();
            job.Task = Task.Run(() =>
            {
                job.Buildings = MapBuildings.Save(source, request, full, Agent, job.Stop.Token, n => job.Bytes = n);
                WriteNote(full, note);
            });
            return job;
        }

        private static string Agent => "SimuLean/" + RunnerRelease.Version;

        private static void Ready(RoadSource source)
        {
            if (Current != null && Current.State == "running") throw new InvalidOperationException("A download is going on: wait for it or stop it.");
            if (!IsOn(source)) throw new InvalidOperationException($"The source '{source.Name}' is off: a person turns it on after reading its rule (SimuLean window ▸ Build ▸ From a file ▸ Roads from a Map…).");
        }

        private static Dictionary<string, object> NoteFor(RoadSource source, GeoArea area) => new Dictionary<string, object>
        {
            ["source"] = source.Name, ["address"] = source.Url, ["date"] = DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), ["area"] = area.ToString(),
            ["credit"] = source.Credit, ["licence"] = source.Licence,
        };

        /// <summary><paramref name="path"/> with a number when there is a file of that name with one of the extensions; the first is added to it.</summary>
        internal static string Free(string path, params string[] extensions)
        {
            string free = path;
            for (int i = 2; extensions.Any(e => File.Exists(free + e)); i++) free = path + "_" + i.ToString(CultureInfo.InvariantCulture);
            return free + extensions[0];
        }

        /// <summary>Ends the download that finished: on the editor's thread, as the project takes the file.</summary>
        internal static void Pump()
        {
            var job = Current;
            if (job == null || job.State != "running" || !job.Task.IsCompleted) return;
            Exception e = job.Task.Exception?.GetBaseException();
            if (job.Task.IsCanceled || e is OperationCanceledException) { job.State = "stopped"; return; }
            if (e != null) { job.State = "failed"; job.Error = e.Message; return; }
            if (job.What == "pictures") job.File = job.Files[0];
            foreach (string f in job.What == "pictures" ? job.Files : new List<string> { job.File })
            {
                if (job.What != "pictures") AssetDatabase.ImportAsset(f);       // (a picture is imported when it is laid, with its settings)
                AssetDatabase.ImportAsset(NotePath(f));
            }
            job.State = "done";
            try { if (job.WhenDone != null) job.Laid = job.WhenDone(job.Files); }
            catch (Exception x) when (x is InvalidOperationException || x is FormatException || x is IOException) { job.State = "failed"; job.Error = $"{job.File} was downloaded, but: {x.Message}"; }
        }

        private static string NotePath(string file) => file + ".source.json";

        internal static void WriteNote(string file, Dictionary<string, object> note) => File.WriteAllText(NotePath(file), MiniJson.Serialize(note));

        /// <summary>The note of a file downloaded here; null: none.</summary>
        internal static Dictionary<string, object> NoteOf(string file)
        {
            if (!File.Exists(NotePath(file))) return null;
            try { return MiniJson.Parse(File.ReadAllText(NotePath(file))) as Dictionary<string, object>; }
            catch (Exception e) when (e is IOException || e is FormatException || e is ArgumentException) { return null; }
        }

        internal static string CreditOf(string file)
        {
            var n = NoteOf(file);
            return n == null ? null : $"{n.GetString("credit")} — {n.GetString("licence")}. Downloaded on {n.GetString("date")} from {n.GetString("source")}.";
        }
    }
}
