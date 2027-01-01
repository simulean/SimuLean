using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NUnit.Framework;

namespace SimuLean.Unity.Editor.Tests
{
    /// <summary>
    /// The pack installer's file work against a folder that stands for a project: a verified archive lands in the pack's
    /// folder, and anything else — a wrong checksum, no archive, another version, a path outside the pack, a link, code —
    /// installs nothing and leaves what was there. The archives are written here, entry by entry, so a test can make
    /// the ones a release never would.
    /// </summary>
    public class PackInstallerTests
    {
        private const string Pack = "Samples", Version = "9.8.7";
        private const string Home = "Assets/SimuLean.Packs/Samples";
        private string root, project, release;

        [SetUp]
        public void SetUp()
        {
            root = Path.Combine(Path.GetTempPath(), "simulean-pack-tests-" + Guid.NewGuid().ToString("N"));
            project = Path.Combine(root, "project");
            release = Path.Combine(root, "release");
            Directory.CreateDirectory(Path.Combine(project, "Assets"));
            Directory.CreateDirectory(release);
        }

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }

        // ── writing archives ─────────────────────────────────────────────────

        private sealed class Entry
        {
            public string Name; public byte[] Data = new byte[0]; public char Type = '0';
        }

        private static string Guid32(int n) => n.ToString("x32");

        // one asset as a Unity package holds it: <guid>/asset (a file), <guid>/asset.meta, <guid>/pathname
        private static IEnumerable<Entry> Asset(int n, string path, string content)
        {
            string g = Guid32(n);
            if (content != null) yield return new Entry { Name = g + "/asset", Data = Encoding.UTF8.GetBytes(content) };
            yield return new Entry { Name = g + "/asset.meta", Data = Encoding.UTF8.GetBytes($"fileFormatVersion: 2\nguid: {g}\n") };
            yield return new Entry { Name = g + "/pathname", Data = Encoding.UTF8.GetBytes(path) };
        }

        private static string Manifest(string version, string content = null)
            => "{\n  \"name\": \"" + Pack + "\",\n  \"version\": \"" + version + "\"" +
               (content == null ? "" : ",\n  \"content\": \"" + content + "\"") + "\n}\n";

        // the pack as a release builds it: the packs' folder, the pack's folder, its manifest and one model file
        private static List<Entry> PackEntries(string version = Version, string model = "v1")
        {
            var list = new List<Entry>();
            list.AddRange(Asset(1, "Assets/SimuLean.Packs", null));
            list.AddRange(Asset(2, Home, null));
            list.AddRange(Asset(3, Home + "/pack.json", Manifest(version)));
            list.AddRange(Asset(4, Home + "/Content/Crate/Crate.txt", model));
            return list;
        }

        private static void WriteArchive(string file, IEnumerable<Entry> entries)
        {
            using (var output = File.Create(file))
            using (var gzip = new GZipStream(output, CompressionLevel.Fastest))
            {
                foreach (var e in entries)
                {
                    var header = new byte[512];
                    Encoding.ASCII.GetBytes(e.Name, 0, e.Name.Length, header, 0);
                    Put(header, 100, "0000644"); Put(header, 108, "0000000"); Put(header, 116, "0000000");
                    Put(header, 124, Convert.ToString(e.Data.Length, 8).PadLeft(11, '0'));
                    Put(header, 136, "00000000000");
                    header[156] = (byte)e.Type;
                    Put(header, 257, "ustar"); header[263] = (byte)'0'; header[264] = (byte)'0';
                    for (int i = 148; i < 156; i++) header[i] = (byte)' ';
                    Put(header, 148, Convert.ToString(header.Sum(b => (int)b), 8).PadLeft(6, '0'));
                    header[155] = (byte)' ';
                    gzip.Write(header, 0, 512);
                    gzip.Write(e.Data, 0, e.Data.Length);
                    int pad = (512 - e.Data.Length % 512) % 512;
                    gzip.Write(new byte[pad], 0, pad);
                }
                gzip.Write(new byte[1024], 0, 1024);
            }
        }

        private static void Put(byte[] header, int at, string text) => Encoding.ASCII.GetBytes(text, 0, text.Length, header, at);

        // the archive in the release folder, and the table a core of that release would carry for it
        private PackRelease.Table Publish(IEnumerable<Entry> entries, string version = Version)
        {
            string name = PackRelease.ArchiveName(Pack, version);
            string file = Path.Combine(release, name);
            WriteArchive(file, entries);
            return new PackRelease.Table
            {
                version = version,
                packs = { new PackRelease.Archive { name = Pack, file = name, size = new FileInfo(file).Length, sha256 = PackInstaller.Sha256(file) } },
            };
        }

        private string Install(PackRelease.Table table, string source = null) => PackInstaller.InstallFiles(Pack, source ?? release, table, Version, project);

        private string InProject(string path) => Path.Combine(project, path.Replace('/', Path.DirectorySeparatorChar));

        private void AssertNothingInstalled()
        {
            Assert.IsFalse(Directory.Exists(InProject("Assets/SimuLean.Packs")), "the project has no packs folder");
            CollectionAssert.IsEmpty(Directory.GetFileSystemEntries(Path.Combine(project, "Assets")), "nothing was written under Assets");
        }

        // ── installing ───────────────────────────────────────────────────────

        [Test]
        public void AVerifiedArchiveLandsInThePacksFolderWithItsMetaFiles()
        {
            var table = Publish(PackEntries());
            Assert.AreEqual(PackState.NotInstalled, PackInstaller.Status(Pack, project, table, Version).State);
            Assert.IsNull(Install(table));
            Assert.AreEqual("v1", File.ReadAllText(InProject(Home + "/Content/Crate/Crate.txt")));
            StringAssert.Contains(Guid32(4), File.ReadAllText(InProject(Home + "/Content/Crate/Crate.txt.meta")), "an asset keeps its GUID");
            StringAssert.Contains(Guid32(2), File.ReadAllText(InProject(Home + ".meta")), "the pack's folder too");
            StringAssert.Contains(Guid32(1), File.ReadAllText(InProject("Assets/SimuLean.Packs.meta")), "and the packs' folder, in every project");
            var status = PackInstaller.Status(Pack, project, table, Version);
            Assert.AreEqual(PackState.Installed, status.State);
            Assert.AreEqual(Version, status.InstalledVersion);
            Assert.IsFalse(Directory.Exists(Path.Combine(project, "Temp", "SimuLeanPacks", Pack)), "the staging folder is gone");
        }

        [Test]
        public void TheSameArchiveInstallsFromAFolderAFileAndAFileAddress()
        {
            var table = Publish(PackEntries());
            string file = Path.Combine(release, PackRelease.ArchiveName(Pack, Version));
            foreach (string source in new[] { release, file, new Uri(release).AbsoluteUri })
            {
                if (Directory.Exists(InProject("Assets/SimuLean.Packs"))) Directory.Delete(InProject("Assets/SimuLean.Packs"), true);
                Assert.IsNull(Install(table, source), source);
                Assert.IsTrue(File.Exists(InProject(Home + "/pack.json")), source);
            }
        }

        // a started install to its end: the editor's side is pumped here as the editor's update would
        private static PackInstaller.Job Finish()
        {
            var until = DateTime.UtcNow.AddSeconds(30);
            while (!PackInstaller.PumpJob())
            {
                Assert.Less(DateTime.UtcNow, until, "the install did not end");
                System.Threading.Thread.Sleep(10);
            }
            return PackInstaller.CurrentJob;
        }

        [Test]
        public void AStartedInstallRunsBesideTheEditorAndSaysHowItEnded()
        {
            var table = Publish(PackEntries());
            Assert.IsNull(PackInstaller.StartInstallFiles(Pack, release, table, Version, project));
            Assert.AreEqual("running", PackInstaller.CurrentJob.State);
            var job = Finish();
            Assert.AreEqual("installed", job.State, job.Error);
            Assert.AreEqual("v1", File.ReadAllText(InProject(Home + "/Content/Crate/Crate.txt")));

            Directory.Delete(InProject("Assets/SimuLean.Packs"), true);
            File.Delete(InProject("Assets/SimuLean.Packs.meta"));
            table.packs[0].sha256 = new string('0', 64);
            Assert.IsNull(PackInstaller.StartInstallFiles(Pack, release, table, Version, project));
            job = Finish();
            Assert.AreEqual("failed", job.State);
            StringAssert.Contains("checksum", job.Error);
            AssertNothingInstalled();
        }

        [Test]
        public void AChecksumMismatchInstallsNothing()
        {
            var table = Publish(PackEntries());
            table.packs[0].sha256 = new string('0', 64);
            string error = Install(table);
            StringAssert.Contains("checksum", error);
            AssertNothingInstalled();
            // another content of the listed size: the size alone does not pass it
            var good = Publish(PackEntries());
            string file = Path.Combine(release, good.packs[0].file);
            WriteArchive(file, PackEntries(model: "v2"));
            good.packs[0].size = new FileInfo(file).Length;
            StringAssert.Contains("checksum", Install(good));
            AssertNothingInstalled();
        }

        [Test]
        public void AnArchiveOfAnotherSizeIsRefusedBeforeItIsUnpacked()
        {
            var table = Publish(PackEntries());
            table.packs[0].size += 7;
            StringAssert.Contains("incomplete", Install(table));
            table.packs[0].size -= 8;
            StringAssert.Contains("larger than the release's", Install(table));
            AssertNothingInstalled();
        }

        [Test]
        public void AMissingArchiveInstallsNothingAndSaysWhere()
        {
            var table = Publish(PackEntries());
            File.Delete(Path.Combine(release, table.packs[0].file));
            string error = Install(table);
            StringAssert.Contains("no archive at", error);
            StringAssert.Contains(table.packs[0].file, error);
            AssertNothingInstalled();
        }

        [Test]
        public void APackIsInstalledOnlyFromTheReleaseOfTheProjectsVersion()
        {
            // the core's table is of another release (a development tree between releases): no archive to install
            var other = Publish(PackEntries("1.0.0"), "1.0.0");
            StringAssert.Contains("no pack archives listed", Install(other));
            // the table lists the pack, and the archive inside says another version
            var mislabelled = Publish(PackEntries("1.0.0"));
            StringAssert.Contains("is of SimuLean 1.0.0", Install(mislabelled));
            // a file of another release chosen by hand
            var table = Publish(PackEntries());
            string old = Path.Combine(release, PackRelease.ArchiveName(Pack, "1.0.0"));
            StringAssert.Contains("not this release's archive", Install(table, old));
            // a release that does not list the pack
            table.packs[0].name = "Other";
            StringAssert.Contains("no archive for the Samples pack", Install(table));
            AssertNothingInstalled();
        }

        [Test]
        public void APathOutsideThePacksFolderIsRefused()
        {
            foreach (string path in new[]
                     {
                         "Assets/SimuLean.Packs/Other/Model.txt", Home + "/../../Escaped.txt", Home + "/../Other/x.txt", "Assets/Escaped.txt",
                         "/Escaped.txt", "C:/Escaped.txt", Home + "\\..\\Escaped.txt", "../Escaped.txt", Home + "/./x.txt", Home + "//x.txt",
                         Home + "Evil/x.txt", "ProjectSettings/ProjectSettings.asset", Home + "/Art/NUL.png", Home + "/con/x.txt",
                     })
            {
                var entries = PackEntries();
                entries.AddRange(Asset(9, path, "x"));
                string error = Install(Publish(entries));
                StringAssert.Contains("the archive is refused", error, path);
                AssertNothingInstalled();
                Assert.IsFalse(File.Exists(Path.Combine(root, "Escaped.txt")) || File.Exists(Path.Combine(project, "Escaped.txt")), path);
            }
        }

        [Test]
        public void CodeLinksAndForeignEntriesAreRefused()
        {
            var code = PackEntries();
            code.AddRange(Asset(9, Home + "/Editor/Hook.cs", "class Hook {}"));
            StringAssert.Contains("is code", Install(Publish(code)));

            var library = PackEntries();
            library.AddRange(Asset(9, Home + "/Plugins/Native.DLL", "MZ"));
            StringAssert.Contains("is code", Install(Publish(library)));

            var link = PackEntries();
            link.Add(new Entry { Name = Guid32(9) + "/asset", Type = '2' });
            StringAssert.Contains("not a plain file", Install(Publish(link)));

            var foreign = PackEntries();
            foreign.Add(new Entry { Name = "Assets/SimuLean.Packs/Samples/loose.txt", Data = new byte[] { 1 } });
            StringAssert.Contains("not an entry of a Unity package", Install(Publish(foreign)));

            var noMeta = PackEntries();
            noMeta.Add(new Entry { Name = Guid32(9) + "/asset", Data = new byte[] { 1 } });
            noMeta.Add(new Entry { Name = Guid32(9) + "/pathname", Data = Encoding.UTF8.GetBytes(Home + "/x.txt") });
            StringAssert.Contains("has no .meta", Install(Publish(noMeta)));

            var twice = PackEntries();
            twice.AddRange(Asset(9, Home + "/content/crate/crate.txt", "x"));
            StringAssert.Contains("listed twice", Install(Publish(twice)));

            var anotherPack = new List<Entry>();
            anotherPack.AddRange(Asset(1, "Assets/SimuLean.Packs", null));
            StringAssert.Contains("does not hold the Samples pack's folder", Install(Publish(anotherPack)));
            AssertNothingInstalled();
        }

        [Test]
        public void ADamagedArchiveIsRefused()
        {
            var table = Publish(PackEntries());
            string file = Path.Combine(release, table.packs[0].file);
            var bytes = File.ReadAllBytes(file);
            File.WriteAllBytes(file, bytes.Take(bytes.Length / 2).ToArray());
            table.packs[0].size = new FileInfo(file).Length;
            table.packs[0].sha256 = PackInstaller.Sha256(file);
            Assert.IsNotNull(Install(table), "a truncated archive, even with a matching table");
            File.WriteAllText(file, "not an archive");
            table.packs[0].size = new FileInfo(file).Length;
            table.packs[0].sha256 = PackInstaller.Sha256(file);
            Assert.IsNotNull(Install(table));
            AssertNothingInstalled();
        }

        // ── updating ─────────────────────────────────────────────────────────

        private void PutInstalled(string version, string leftover)
        {
            Directory.CreateDirectory(InProject(Home + "/Art"));
            File.WriteAllText(InProject(Home + "/pack.json"), version == null ? "{ \"name\": \"Samples\" }" : Manifest(version));
            File.WriteAllText(InProject(Home + "/Art/" + leftover), "old");
            File.WriteAllText(InProject(Home + ".meta"), "guid: old");
        }

        [Test]
        public void AnUpdateReplacesTheWholeFolder()
        {
            PutInstalled("1.0.0", "Retired.txt");
            var table = Publish(PackEntries());
            var before = PackInstaller.Status(Pack, project, table, Version);
            Assert.AreEqual(PackState.UpdateAvailable, before.State);
            StringAssert.Contains("1.0.0 → " + Version, before.Label());
            Assert.IsNull(Install(table));
            Assert.IsFalse(File.Exists(InProject(Home + "/Art/Retired.txt")), "a file the new version does not have is gone");
            Assert.AreEqual("v1", File.ReadAllText(InProject(Home + "/Content/Crate/Crate.txt")));
            Assert.AreEqual(PackState.Installed, PackInstaller.Status(Pack, project, table, Version).State);
        }

        [Test]
        public void AReleaseThatLeavesAPackUntouchedDoesNotAskForItAgain()
        {
            Directory.CreateDirectory(InProject(Home));
            File.WriteAllText(InProject(Home + "/pack.json"), Manifest("1.0.0", "content-a"));
            var table = Publish(PackEntries());
            table.packs[0].content = "content-a";
            var same = PackInstaller.Status(Pack, project, table, Version);
            Assert.AreEqual(PackState.Installed, same.State, "the pack of an earlier release, its content the one this release has");
            StringAssert.Contains("unchanged in " + Version, same.Label());
            table.packs[0].content = "content-b";
            Assert.AreEqual(PackState.UpdateAvailable, PackInstaller.Status(Pack, project, table, Version).State, "the release changed the pack");
        }

        // a virus scanner or an indexer reads the files just unpacked: Windows then refuses to move their folder
        [TestCase(true, TestName = "AFolderAnotherProgramIsReadingIsMovedOnceItIsFree")]
        [TestCase(false, TestName = "AFolderAnotherProgramKeepsReadingIsCopied")]
        public void AFolderInUseStillReachesItsPlace(bool released)
        {
            string from = Path.Combine(root, "unpacked"), to = Path.Combine(root, "placed");
            Directory.CreateDirectory(Path.Combine(from, "Content"));
            Directory.CreateDirectory(Path.Combine(from, "Empty"));
            File.WriteAllText(Path.Combine(from, "Content", "a.txt"), "a");
            using (var reader = new FileStream(Path.Combine(from, "Content", "a.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var free = released ? System.Threading.Tasks.Task.Run(() => { System.Threading.Thread.Sleep(300); reader.Dispose(); }) : null;
                PackArchive.MoveFolder(from, to, released ? 5000 : 300);
                free?.Wait();
            }
            Assert.AreEqual("a", File.ReadAllText(Path.Combine(to, "Content", "a.txt")));
            Assert.IsTrue(Directory.Exists(Path.Combine(to, "Empty")));
            if (released) Assert.IsFalse(Directory.Exists(from), "moved, not copied");
        }

        [Test]
        public void AFailedUpdateKeepsThePackThatWasThere()
        {
            PutInstalled("1.0.0", "Kept.txt");
            var table = Publish(PackEntries());
            table.packs[0].sha256 = new string('f', 64);
            StringAssert.Contains("checksum", Install(table));
            Assert.AreEqual("old", File.ReadAllText(InProject(Home + "/Art/Kept.txt")));
            Assert.AreEqual("guid: old", File.ReadAllText(InProject(Home + ".meta")));
            Assert.AreEqual("1.0.0", PackInstaller.Status(Pack, project, table, Version).InstalledVersion);
        }

        [Test]
        public void APackOfTheDevelopmentTreeIsNeverReplaced()
        {
            PutInstalled(null, "Mine.txt");
            var table = Publish(PackEntries());
            var status = PackInstaller.Status(Pack, project, table, Version);
            Assert.AreEqual(PackState.Installed, status.State, "a folder without a release version is the tree's own");
            Assert.IsTrue(status.Development);
            StringAssert.Contains("in the project's tree", Install(table));
            Assert.AreEqual("old", File.ReadAllText(InProject(Home + "/Art/Mine.txt")));
        }

        // ── where it comes from ──────────────────────────────────────────────

        [Test]
        public void TheDownloadAddressIsBuiltFromTheReleaseConstants()
        {
            Assert.AreEqual($"{RunnerRelease.Repository}/releases/download/v{RunnerRelease.Version}/SimuLean-Healthcare-{RunnerRelease.Version}.unitypackage",
                            PackRelease.Url(SimuLeanPacks.Healthcare));
            StringAssert.StartsWith("https://github.com/", PackRelease.Url(SimuLeanPacks.Healthcare));
            Assert.AreEqual(SimuLeanPacks.Healthcare, SimuLeanWindow.PackOfArchive("C:/Downloads/SimuLean-Healthcare-1.5.0.unitypackage"));
            Assert.IsNull(SimuLeanWindow.PackOfArchive("C:/Downloads/Healthcare.unitypackage"));
            Assert.IsFalse(PackInstaller.IsPackName("../Other"));
            Assert.IsFalse(PackInstaller.IsPackName(""));
            StringAssert.Contains("not a pack's name", PackInstaller.InstallFiles("../Other", release, new PackRelease.Table(), Version, project));
        }

        [Test]
        public void TheArchiveTableOfTheCoreIsReadAndEveryContentPackHasAState()
        {
            var table = PackRelease.Read();
            Assert.IsNotNull(table, PackRelease.TablePath);
            foreach (var a in table.packs)
            {
                Assert.AreEqual(PackRelease.ArchiveName(a.name, table.version), a.file, a.name);
                Assert.AreEqual(64, a.sha256.Length, a.name);
                Assert.Greater(a.size, 0, a.name);
            }
            var packs = PackInstaller.Packs();
            CollectionAssert.IsSubsetOf(SimuLeanPacks.ContentOnly, packs, "the packs without library entries too");
            CollectionAssert.Contains(packs, SimuLeanPacks.Continuous);
            CollectionAssert.DoesNotContain(packs, SimuLeanPacks.Core);
            CollectionAssert.DoesNotContain(packs, SimuLeanPacks.Manufacturing, "a pack without content of its own has nothing to install");
            foreach (string pack in packs)
                Assert.AreEqual(LibraryModels.IsInstalled(pack), PackInstaller.Status(pack).State != PackState.NotInstalled, pack);
        }
    }
}
