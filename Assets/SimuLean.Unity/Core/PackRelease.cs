using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace SimuLean.Unity
{
    /// <summary>
    /// The content packs attached to this SimuLean release: one archive per pack,
    /// <c>SimuLean-&lt;Pack&gt;-&lt;version&gt;.unitypackage</c>, beside the runners (<see cref="RunnerRelease"/>). The
    /// archives of a release are listed, with their size and SHA-256, in <see cref="TablePath"/> — a release constant
    /// like the engine fingerprint, written when the release is made — so a download is checked against the hash this
    /// project's own core came with, never against anything downloaded. One release, one set of archives; each also
    /// carries the hash of its pack's content, which is the same in every release that leaves the pack untouched, so an
    /// installed pack is out of date only when its content is.
    /// </summary>
    public static class PackRelease
    {
        /// <summary>The archives of the release this core belongs to (empty between releases).</summary>
        public const string TablePath = "Assets/SimuLean.Unity/Core/PackArchives.json";

        /// <summary>The version of this core: the release a pack is downloaded from.</summary>
        public static string Version => RunnerRelease.Version;

        [Serializable]
        public class Archive
        {
            public string name;
            public string file;
            public long size;
            public string sha256;
            /// <summary>The hash of the pack's assets (paths, bytes, <c>.meta</c>): what an installed pack's
            /// <c>pack.json</c> is compared with.</summary>
            public string content;
        }

        [Serializable]
        public class Table
        {
            /// <summary>The release the archives were built for.</summary>
            public string version = "";
            public List<Archive> packs = new List<Archive>();
        }

        /// <summary>The archive's name for <paramref name="pack"/>.</summary>
        public static string ArchiveName(string pack) => ArchiveName(pack, Version);

        public static string ArchiveName(string pack, string version) => $"SimuLean-{pack}-{version}.unitypackage";

        /// <summary>The folder of this release's files in the public repository.</summary>
        public static string ReleaseUrl => $"{RunnerRelease.Repository}/releases/download/v{Version}";

        /// <summary>Where the archive of <paramref name="pack"/> is downloaded from: built from the release constants only.</summary>
        public static string Url(string pack) => $"{ReleaseUrl}/{ArchiveName(pack)}";

        /// <summary>The table in <see cref="TablePath"/>; empty when the file is missing or unreadable.</summary>
        public static Table Read() => Read(TablePath);

        public static Table Read(string path)
        {
            try
            {
                if (File.Exists(path)) return JsonUtility.FromJson<Table>(File.ReadAllText(path)) ?? new Table();
            }
            catch { /* an unreadable table lists no archive: nothing can be installed, and the Library says so */ }
            return new Table();
        }

        /// <summary>The archive this release has for <paramref name="pack"/>; null when it has none — the table is of
        /// another version (a development tree between releases) or does not list the pack.</summary>
        public static Archive Of(string pack) => Of(Read(), pack, Version);

        public static Archive Of(Table table, string pack, string version)
        {
            if (table == null || table.version != version) return null;
            foreach (var a in table.packs)
                if (a != null && a.name == pack) return a;
            return null;
        }
    }
}
