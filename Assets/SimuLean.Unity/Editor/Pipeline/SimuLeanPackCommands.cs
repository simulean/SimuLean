using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Pipeline.Commands;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// <c>simulean_packs</c>: the content packs as an agent sees them — which are installed, and the explicit install or
    /// removal of one (<see cref="PackInstaller"/>). An install downloads from the release; nothing else does.
    /// </summary>
    public static partial class SimuLeanCommands
    {
        [CliCommand("simulean_packs", "The content packs (a sector's or a module's models, prefabs and example scenes, installed apart " +
                                      "from SimuLean itself): by default each pack's state — installed, not installed, update available — " +
                                      "with its version, the size of its download and its example scenes ('needs': the other packs an example takes models from). action=install pack=<name> " +
                                      "downloads the pack's archive from the release of the project's SimuLean version, checks it and " +
                                      "installs it (an update replaces the pack's folder): it answers at once and the install goes on " +
                                      "beside the editor — ask simulean_packs again, its 'install' says running, installed or failed " +
                                      "and why; action=remove pack=<name> moves its folder to " +
                                      "the system's bin. A pack that is not installed still lists its entries in simulean_types; its " +
                                      "presets are refused by simulean_add_element until it is installed.", Tags = new[] { Tag })]
        public static object Packs(
            [CliArg("action", "list (default), install or remove.")] string action = "",
            [CliArg("pack", "With install / remove: the pack (Continuous, Automotive, Healthcare, Shipbuilding, Ports, Roads, Airport, Education, Showcases).")] string pack = "",
            [CliArg("path", "With install: a folder (or a file:// / http(s):// address) that holds the release's archives, or one " +
                              "archive file downloaded by hand, instead of the release on the web; it is checked the same way.")] string path = "")
            => AgentReply.Of(() =>
            {
                string a = (action ?? "").Trim().ToLowerInvariant();
                if (a.Length == 0 || a == "list")
                {
                    if (IsGiven(pack) || IsGiven(path)) throw new ArgumentException("pack / path: with action=install or action=remove.");
                    return PackList();
                }
                if (a != "install" && a != "remove") throw new ArgumentException($"action: '{action}' — list, install or remove.");
                var packs = PackInstaller.Packs();
                string name = packs.FirstOrDefault(p => string.Equals(p, (pack ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
                              ?? throw new ArgumentException($"pack: no content pack '{pack}'." + SimuLean.Serialization.NameSuggestions.DidYouMean((pack ?? "").Trim(), packs) +
                                                             $" Packs: {string.Join(", ", packs)}.");
                if (a == "remove" && IsGiven(path)) throw new ArgumentException("path: with action=install.");
                string error = a == "install" ? PackInstaller.StartInstall(name, IsGiven(path) ? path : null) : PackInstaller.Remove(name);
                if (error != null) throw new InvalidOperationException($"The {name} pack was not {(a == "install" ? "installed" : "removed")}: {error}. The project is unchanged.");
                if (a == "install")
                    return new Dictionary<string, object>
                    {
                        ["started"] = name,
                        ["more"] = "the install runs beside the editor (download, check, import): simulean_packs gives its state under 'install'.",
                    };
                return new Dictionary<string, object> { ["removed"] = name, ["packs"] = PackRows() };
            });

        private static object PackList()
        {
            var answer = new Dictionary<string, object> { ["version"] = PackRelease.Version, ["packs"] = PackRows() };
            var job = PackInstaller.CurrentJob;
            if (job != null)
            {
                var install = new Dictionary<string, object> { ["pack"] = job.Pack, ["state"] = job.State };
                if (job.Error != null) install["error"] = job.Error + " (the project is unchanged)";
                answer["install"] = install;
            }
            answer["more"] = "action=install pack=<name> downloads and installs a pack (action=remove removes it); simulean_types pack=<name> lists its entries.";
            return answer;
        }

        private static List<object> PackRows()
            => PackInstaller.Packs().Select(PackInstaller.Status).Select(s =>
            {
                var row = new Dictionary<string, object> { ["pack"] = s.Pack, ["state"] = StateName(s.State) };
                if (s.InstalledVersion.Length > 0) row["version"] = s.InstalledVersion;
                if (s.Development) row["note"] = "in the project's tree (no release version)";
                if (s.Archive != null) row["download"] = PackInstaller.Megabytes(s.Archive.size);
                else if (s.State != PackState.Installed) row["note"] = $"SimuLean {PackRelease.Version} lists no archive for it (packs are installed from a release)";
                var scenes = ExampleScenesOf(s.Pack);
                if (scenes.Count > 0) row["examples"] = scenes;
                var needs = PackContents.ScenesOf(s.Pack).Select(p => (scene: p, packs: PackContents.PacksOfScene(p).Skip(1).ToList()))
                    .Where(x => x.packs.Count > 0).ToDictionary(x => System.IO.Path.GetFileNameWithoutExtension(x.scene), x => (object)x.packs);
                if (needs.Count > 0) row["needs"] = needs;
                return (object)row;
            }).ToList();

        /// <summary>A pack's example scenes by the classification, by name.</summary>
        internal static List<string> ExampleScenesOf(string pack)
            => PackContents.ScenesOf(pack).Select(System.IO.Path.GetFileNameWithoutExtension).ToList();

        /// <summary>What to tell an agent of a scene whose models are in packs that are not installed; null when none is.</summary>
        internal static string MissingPacksWarning(string scene, IReadOnlyList<string> missing)
            => missing.Count == 0 ? null
             : $"{scene} takes models from {PackInstaller.NameWithSize(missing)}, not installed: it runs, but its objects are drawn incomplete and " +
               "the console warns of missing prefabs. " + string.Join(", then ", missing.Select(p => $"simulean_packs action=install pack={p}")) +
               " (ask the user first: it downloads); the models then appear in the copy too.";

        private static string StateName(PackState state)
            => state == PackState.Installed ? "installed" : state == PackState.UpdateAvailable ? "update available" : "not installed";

        /// <summary>Why a Library entry cannot be placed now: a preset of a pack that is not installed, or one that needs a
        /// pack that is not; null when it can.</summary>
        internal static string NotPlaceable(SimuLeanWindow.Entry entry)
        {
            if (entry == null) return null;
            string missing = entry.NotInstalled ? entry.Pack : entry.Requires.FirstOrDefault(p => !LibraryModels.IsInstalled(p));
            if (missing == null) return null;
            return $"'{entry.Name}' {(entry.NotInstalled ? "is a preset of" : "needs")} the {missing} pack, which is not installed: " +
                   $"simulean_packs action=install pack={missing} (or the SimuLean window ▸ Library ▸ Pack content ▸ Install). Nothing was placed.";
        }
    }
}
