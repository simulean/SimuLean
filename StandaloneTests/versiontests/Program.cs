// What people made with a released version of SimuLean goes on working in this one:
//   - kept/<version>.zip: model files that each release wrote. All of them open and run; those of the last release give the
//     figures they gave then (accepted.txt: the ones that a change moves on purpose, each with its reason);
//   - what reading a file of another version says, and the old names of settings that are still understood.
//   dotnet run                 check
//   dotnet run -- --keep       write kept/<this version>.zip (release.ps1 does it when a release is made; --again over one there)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;
using SimuLean;
using SimuLean.Optimization;
using SimuLean.Serialization;
using SimuLean.Stochastics.Streams;
using SimuLean.Testing;

static class Program
{
    /// <summary>The largest model kept: five reference models are 85 % of the text of them all.</summary>
    const int LargestKept = 60_000;
    const string Figures = ".figures";

    static int passed, failed;

    static void Check(bool ok, string what)
    {
        if (ok) passed++;
        else { failed++; Console.WriteLine("  FAIL: " + what); }
    }

    static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var warn = SimLog.WarningSink;
        SimLog.WarningSink = null;   // some of these models stall, or have a dead end, to be told so
        if (args.Contains("--keep")) return Keep(args.Contains("--again"));
        KeptFiles();
        SimLog.WarningSink = warn;
        FilesSayTheirVersion();
        OldMilkRuns();
        Console.WriteLine($"{passed} passed, {failed} failed");
        return failed == 0 ? 0 : 1;
    }

    // ── the files of each release ────────────────────────────────────────────

    static string Folder()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "versiontests.csproj"))) return d.FullName;
        throw new DirectoryNotFoundException("versiontests");
    }

    static int Keep(bool again)
    {
        string file = Path.Combine(Folder(), "kept", SimuLeanVersion.Current + ".zip");
        if (File.Exists(file) && !again)
        {
            // until the next release the code has the last one's version, and would write its own figures as that one's
            Console.WriteLine($"{file} is what that release wrote: it is left alone (--again writes it all the same).");
            return 1;
        }
        var models = ReferenceModels.All().ToList();
        using var bytes = new MemoryStream();
        using (var zip = new ZipArchive(bytes, ZipArchiveMode.Create, true))
        {
            void Add(string name, string text)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.SmallestSize);
                entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);   // the same models give the same file
                using var w = new StreamWriter(entry.Open());
                w.Write(text);
            }
            foreach (var m in models.OrderBy(m => m.Key, StringComparer.Ordinal))
            {
                string text = ConfigJson.Serialize(m.Value);
                if (text.Length > LargestKept) continue;
                Add(m.Key + ".json", text);
                Add(m.Key + Figures + ".json", ReferenceModelRunner.ToJson(ReferenceModelRunner.Run(m.Key, m.Value)));
            }
        }
        File.WriteAllBytes(file, bytes.ToArray());
        Console.WriteLine($"{file} written ({bytes.Length / 1024} KB)");
        return 0;
    }

    /// <summary>The differences with a release that are meant (accepted.txt, under its name).</summary>
    static HashSet<string> Accepted(string release)
        => File.ReadLines(Path.Combine(Folder(), "accepted.txt")).SkipWhile(l => l.Trim() != $"[since {release}]").Skip(1).TakeWhile(l => !l.StartsWith("["))
               .Select(l => l.Split("  # ")[0].Trim()).ToHashSet();

    static void KeptFiles()
    {
        var kept = Directory.GetFiles(Path.Combine(Folder(), "kept"), "*.zip").OrderBy(f => Version.Parse(Path.GetFileNameWithoutExtension(f))).ToList();
        Check(kept.Count > 0, "there are kept files");
        var accepted = Accepted(Path.GetFileNameWithoutExtension(kept[^1]));
        foreach (string file in kept)
        {
            string version = Path.GetFileNameWithoutExtension(file);
            var texts = new Dictionary<string, string>();
            using (var zip = ZipFile.OpenRead(file))
                foreach (var e in zip.Entries)
                    using (var r = new StreamReader(e.Open())) texts[Path.GetFileNameWithoutExtension(e.Name)] = r.ReadToEnd();
            var opened = new Dictionary<string, SimulationConfig>();
            foreach (string name in texts.Keys.Where(n => !n.EndsWith(Figures)))
            {
                if (file == kept[^1] && accepted.Contains("refused " + name)) continue;
                try { opened[name] = ConfigJson.Deserialize(texts[name]); }
                catch (Exception e) { Check(false, $"{version}, refused {name}: {e.Message}"); }
            }
            var wrong = new List<string>();
            Parallel.ForEach(opened, m =>
            {
                string said = null;
                try
                {
                    var run = ReferenceModelRunner.Run(m.Key, m.Value);
                    if (file == kept[^1] && !accepted.Contains("figures " + m.Key))
                    {
                        var other = ReferenceModelRunner.Compare(texts[m.Key + Figures], run);
                        if (other.Count > 0) said = $"figures {m.Key}: {other.Count} statistics, such as {other[0]}";
                    }
                }
                catch (Exception e) { said = $"{m.Key} does not run: {e.Message}"; }
                if (said != null) lock (wrong) wrong.Add(said);
            });
            foreach (string w in wrong.OrderBy(w => w, StringComparer.Ordinal)) Check(false, version + ", " + w);
            passed += opened.Count - wrong.Count;
            Console.WriteLine($"  {version}: {opened.Count} models open and run{(file == kept[^1] ? ", with the figures of then" : "")}");
        }
    }

    // ── what reading a file says ─────────────────────────────────────────────

    /// <summary>The warnings of reading a file, or how it was refused.</summary>
    static (List<string> warnings, string refused) Read(string text, Action<string> read = null)
    {
        var warnings = new List<string>();
        var before = SimLog.WarningSink;
        SimLog.WarningSink = warnings.Add;
        try { (read ?? (t => ConfigJson.Deserialize(t)))(text); return (warnings, null); }
        catch (FormatException e) { return (warnings, e.Message); }
        finally { SimLog.WarningSink = before; }
    }

    static void FilesSayTheirVersion()
    {
        const string Now = SimuLeanVersion.Current, Newer = "99.0.0", Older = "1.0.0";
        var model = ReferenceModels.All().First(m => m.Key == "basic_line").Value;
        string text = ConfigJson.Serialize(model), study = StudySpec.Serialize(model, new StudySpec());
        string batch = StudyBatch.Serialize(new Study(model).Batch());
        string own = $"\"simulean\":\"{Now}\",\"random\":\"{DefaultRandomEngine.Algorithm}\",";
        foreach (var (what, file, read) in new (string, string, Action<string>)[]
                 { ("model", text, t => ConfigJson.Deserialize(t)), ("study", study, t => StudySpec.Deserialize(t)), ("batch", batch, t => StudyBatch.Deserialize(t)) })
        {
            Check(file.Contains(own), $"a {what} file says its version and its random generator");
            string By(string version, string random = DefaultRandomEngine.Algorithm) => file.Replace(own, $"\"simulean\":\"{version}\",\"random\":\"{random}\",");
            var r = Read(file, read);
            Check(r.refused == null && r.warnings.Count == 0, $"{what}: nothing to say of a file of this version");
            r = Read(file.Replace(own, ""), read);
            Check(r.refused == null && r.warnings.Count == 0, $"{what}: nor of one that does not say its version");
            r = Read(By(Older), read);
            Check(r.refused == null && r.warnings.Count == 0, $"{what}: nor of an older one with the same random numbers");
            r = Read(By(Newer), read);
            Check(r.refused == null && r.warnings.Count == 1 && r.warnings[0].Contains(Newer) && r.warnings[0].Contains("newer") && r.warnings[0].Contains("Update"),
                  $"{what}: a newer one is told: " + string.Join(" / ", r.warnings));
            r = Read(By(Older, "another"), read);
            Check(r.refused == null && r.warnings.Count == 1 && r.warnings[0].Contains(Older) && r.warnings[0].Contains("same seed"),
                  $"{what}: other random numbers are told: " + string.Join(" / ", r.warnings));
            r = Read(By(Newer).Replace("\"Elements\"", "\"Gadgets\""), read);
            Check(r.refused != null && r.refused.Contains("Gadgets") && r.refused.Contains(Newer) && r.refused.Contains("update SimuLean"),
                  $"{what}: a refusal of a newer one says so: " + r.refused);
            r = Read(By(Older).Replace("\"Elements\"", "\"Gadgets\""), read);
            Check(r.refused != null && r.refused.Contains(Older) && r.refused.Contains("changelog"), $"{what}: and one of an older: " + r.refused);
        }
        Check(ConfigJson.Serialize(ConfigJson.Deserialize(text)) == text, "the file round-trips");
        Check(!ConfigJson.Serialize(model, withVersion: false).Contains(Now), "a model's fingerprint does not depend on the version that takes it");
    }

    static void OldMilkRuns()
    {
        string file = Directory.GetFiles(Path.Combine(Folder(), "kept"), "1.5.1.zip").FirstOrDefault();
        if (file == null) return;   // its year is over
        string text;
        using (var zip = ZipFile.OpenRead(file))
        using (var r = new StreamReader(zip.GetEntry("milk_run_two_tours.json").Open())) text = r.ReadToEnd();
        var fixedTours = Read(text);
        Check(fixedTours.refused == null && fixedTours.warnings.Count > 0 && fixedTours.warnings.All(w => w.Contains("tourMode") && w.Contains("policy")),
              "fixed tours of before 1.6.0 are read, with a warning that names what is left out: " + string.Join(" / ", fixedTours.warnings.Take(1)) + fixedTours.refused);
        string rewritten = null;
        Read(text, t => rewritten = ConfigJson.Serialize(ConfigJson.Deserialize(t)));
        var again = Read(rewritten);
        Check(again.refused == null && again.warnings.Count == 0, "written again, nothing old is left in the file");
        var dynamic = Read(text.Replace("\"tourMode\":\"Fixed\"", "\"tourMode\":\"Dynamic\""));
        Check(dynamic.refused != null && dynamic.refused.Contains("'Dynamic'") && dynamic.refused.Contains("Resource Team") && dynamic.refused.Contains("1.5.1"),
              "tours on demand are refused, with the way out: " + dynamic.refused);
    }
}
