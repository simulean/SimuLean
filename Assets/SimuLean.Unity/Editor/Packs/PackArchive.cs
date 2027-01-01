using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Reads a pack archive (<c>.unitypackage</c>: a gzipped tar with one folder per asset GUID holding <c>asset</c>,
    /// <c>asset.meta</c> and <c>pathname</c>) into a staging folder, as plain files at their paths — and refuses anything
    /// that is not a content pack's: an entry that is no plain file, a path outside the pack's folder, a code file. The
    /// installer writes what this reader validated, so nothing is imported through another parser's reading of the
    /// same bytes.
    /// </summary>
    internal static class PackArchive
    {
        /// <summary>The most a pack may unpack to (a release's largest pack is ~110 MB).</summary>
        public const long MaxBytes = 4L * 1024 * 1024 * 1024;
        public const int MaxEntries = 200000;

        /// <summary>File types a content pack never carries: its code is the core's.</summary>
        static readonly string[] Code =
        {
            ".cs", ".dll", ".asmdef", ".asmref", ".rsp", ".js", ".exe", ".bat", ".cmd", ".ps1", ".sh", ".so", ".dylib", ".bundle",
            ".jar", ".aar", ".py", ".app", ".com", ".msi", ".vbs",
        };

        static readonly string[] Devices =
        {
            "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
            "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
        };

        sealed class Item { public string Path; public bool HasAsset, HasMeta; }

        /// <summary>
        /// Unpacks <paramref name="archive"/> under <paramref name="staging"/> (emptied first): each asset at
        /// <c>&lt;staging&gt;/&lt;its project path&gt;</c> with its <c>.meta</c>. Every path must be the pack's folder
        /// <c>Assets/SimuLean.Packs/&lt;pack&gt;</c>, a path below it, or the packs' root folder (its <c>.meta</c> only).
        /// Returns the project paths unpacked; throws <see cref="InvalidDataException"/> saying why the archive is refused.
        /// </summary>
        public static List<string> Unpack(string archive, string pack, string staging)
        {
            if (Directory.Exists(staging)) Patiently(() => Directory.Delete(staging, true));
            string raw = Path.Combine(staging, "raw");
            Directory.CreateDirectory(raw);
            var items = new Dictionary<string, Item>(StringComparer.Ordinal);
            long total = 0;
            int entries = 0;
            using (var file = File.OpenRead(archive))
            using (var gzip = new GZipStream(file, CompressionMode.Decompress))
            {
                var header = new byte[512];
                int zeroBlocks = 0;
                while (zeroBlocks < 2)
                {
                    if (!Fill(gzip, header)) { if (zeroBlocks == 0 && entries == 0) throw Refused("it is empty"); break; }
                    if (header.All(b => b == 0)) { zeroBlocks++; continue; }
                    zeroBlocks = 0;
                    if (++entries > MaxEntries) throw Refused("it has too many entries");
                    if (!ChecksumHolds(header)) throw Refused("a header is damaged");
                    string name = Text(header, 345, 155);
                    name = (name.Length > 0 ? name + "/" : "") + Text(header, 0, 100);
                    long size = Octal(header, 124, 12);
                    char type = (char)header[156];
                    if (type == '5') { if (size != 0) throw Refused("a folder entry has data"); continue; }
                    if (type != '0' && type != '\0') throw Refused($"'{name}' is not a plain file (links and special entries are refused)");
                    total += size;
                    if (total > MaxBytes) throw Refused("it unpacks to more than a pack may hold");
                    var parts = (name.StartsWith("./", StringComparison.Ordinal) ? name.Substring(2) : name).Split('/');
                    if (parts.Length != 2 || !IsGuid(parts[0])) throw Refused($"'{name}' is not an entry of a Unity package");
                    if (!items.TryGetValue(parts[0], out var item)) items[parts[0]] = item = new Item();
                    switch (parts[1])
                    {
                        case "pathname":
                            if (size > 4096) throw Refused("a path is too long");
                            item.Path = FirstLine(ReadAll(gzip, (int)size));
                            Skip(gzip, Padding(size));
                            break;
                        case "asset":
                            if (item.HasAsset) throw Refused($"'{name}' is listed twice");
                            item.HasAsset = true;
                            CopyTo(gzip, Path.Combine(raw, parts[0] + ".asset"), size);
                            Skip(gzip, Padding(size));
                            break;
                        case "asset.meta":
                            if (item.HasMeta) throw Refused($"'{name}' is listed twice");
                            item.HasMeta = true;
                            CopyTo(gzip, Path.Combine(raw, parts[0] + ".meta"), size);
                            Skip(gzip, Padding(size));
                            break;
                        default:                                  // a preview image: not part of the asset
                            Skip(gzip, size + Padding(size));
                            break;
                    }
                }
            }

            string root = LibraryModels.PacksRoot.TrimEnd('/');
            string home = root + "/" + pack;
            var paths = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in items.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                var item = kv.Value;
                if (item.Path == null) throw Refused($"the entry {kv.Key} has no path");
                if (!item.HasMeta) throw Refused($"'{item.Path}' has no .meta");
                CheckPath(item.Path, root, home);
                if (item.Path == root && item.HasAsset) throw Refused("the packs' folder is listed as a file");
                if (!seen.Add(item.Path)) throw Refused($"'{item.Path}' is listed twice");
                string target = Path.Combine(staging, "tree", item.Path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                if (item.HasAsset) Patiently(() => File.Move(Path.Combine(raw, kv.Key + ".asset"), target));
                else Directory.CreateDirectory(target);
                Patiently(() => File.Move(Path.Combine(raw, kv.Key + ".meta"), target + ".meta"));
                paths.Add(item.Path);
            }
            if (!seen.Contains(home)) throw Refused($"it does not hold the {pack} pack's folder");
            try { Directory.Delete(raw, true); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { /* goes with the staging folder */ }
            return paths;
        }

        /// <summary>Does a move or a deletion that Windows refuses while another program reads one of the files: a virus
        /// scanner or an indexer opens what was just written, for a moment. Tried again until <paramref name="patience"/>
        /// (ms) is over; the last refusal is thrown.</summary>
        internal static void Patiently(Action action, int patience = 5000)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            for (int pause = 50; ; pause = Math.Min(2 * pause, 500))
            {
                try { action(); return; }
                catch (Exception e) when ((e is IOException && !(e is FileNotFoundException) && !(e is DirectoryNotFoundException)
                                           || e is UnauthorizedAccessException) && clock.ElapsedMilliseconds < patience)
                {
                    System.Threading.Thread.Sleep(pause);
                }
            }
        }

        /// <summary>Moves a folder just unpacked to its place, <paramref name="to"/>, which must not exist; when a file in it
        /// stays in use, copies it instead (reading is allowed; what is left goes with the staging folder).</summary>
        internal static void MoveFolder(string from, string to, int patience = 5000)
        {
            if (Directory.Exists(to)) throw new IOException($"'{to}' exists");
            try { Patiently(() => Directory.Move(from, to), patience); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                if (!Directory.Exists(from)) throw;
                CopyFolder(from, to);
            }
        }

        static void CopyFolder(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
            foreach (string folder in Directory.GetDirectories(from)) CopyFolder(folder, Path.Combine(to, Path.GetFileName(folder)));
        }

        /// <summary>Refuses a path that is not the packs' root, the pack's folder or a plain content path below it.</summary>
        internal static void CheckPath(string path, string root, string home)
        {
            if (string.IsNullOrEmpty(path) || path.Length > 400) throw Refused("a path is empty or too long");
            foreach (char c in path)
                if (c < 0x20 || c == '\\' || c == ':' || c == '*' || c == '?' || c == '"' || c == '<' || c == '>' || c == '|' || c == 0x7f)
                    throw Refused($"the path '{Printable(path)}' has a character a pack's path never has");
            bool inside = path == root || path == home || path.StartsWith(home + "/", StringComparison.Ordinal);
            if (!inside) throw Refused($"'{path}' is outside the pack's folder ({home})");
            foreach (string part in path.Split('/'))
                if (part.Length == 0 || part == "." || part == ".." || part.EndsWith(".", StringComparison.Ordinal)
                    || part.EndsWith(" ", StringComparison.Ordinal) || part.StartsWith(" ", StringComparison.Ordinal))
                    throw Refused($"'{path}' is not a plain path");
            foreach (string part in path.Split('/'))
            {
                if (IsDevice(part)) throw Refused($"'{path}' names a device, not a file");
            }
            if (IsCode(path)) throw Refused($"'{path}' is code: a pack holds content only");
        }

        /// <summary>Whether a file is code or a program, by its extension.</summary>
        internal static bool IsCode(string path) => Array.IndexOf(Code, Path.GetExtension(path).ToLowerInvariant()) >= 0;

        /// <summary>Whether a name is a device's for Windows, whatever its extension.</summary>
        internal static bool IsDevice(string name) => Array.IndexOf(Devices, name.Split('.')[0].ToUpperInvariant()) >= 0;

        static InvalidDataException Refused(string why) => new InvalidDataException("the archive is refused: " + why);

        static string Printable(string s) => new string(s.Select(c => c < 0x20 || c == 0x7f ? '?' : c).ToArray());

        static bool IsGuid(string s) => s.Length == 32 && s.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));

        static long Padding(long size) => (512 - size % 512) % 512;

        static string Text(byte[] header, int start, int length)
        {
            int end = Array.IndexOf(header, (byte)0, start, length);
            return Encoding.UTF8.GetString(header, start, (end < 0 ? start + length : end) - start);
        }

        static long Octal(byte[] header, int start, int length)
        {
            if ((header[start] & 0x80) != 0) throw Refused("an entry is too large");
            long value = 0;
            bool any = false;
            for (int i = start; i < start + length; i++)
            {
                byte b = header[i];
                if (b == 0 || b == (byte)' ') { if (any) break; continue; }
                if (b < (byte)'0' || b > (byte)'7') throw Refused("a header is damaged");
                value = value * 8 + (b - (byte)'0');
                any = true;
            }
            return value;
        }

        // the header's own checksum: the sum of its bytes with the checksum field read as spaces
        static bool ChecksumHolds(byte[] header)
        {
            long stored;
            try { stored = Octal(header, 148, 8); } catch (InvalidDataException) { return false; }
            long sum = 0;
            for (int i = 0; i < 512; i++) sum += i >= 148 && i < 156 ? (byte)' ' : header[i];
            return sum == stored;
        }

        static string FirstLine(byte[] bytes)
        {
            string text = Encoding.UTF8.GetString(bytes);
            int end = text.IndexOfAny(new[] { '\n', '\r', '\0' });
            return end < 0 ? text : text.Substring(0, end);
        }

        // false at the end of the stream before any byte; a partial block is a damaged archive
        static bool Fill(Stream s, byte[] buffer)
        {
            int got = 0;
            while (got < buffer.Length)
            {
                int n = s.Read(buffer, got, buffer.Length - got);
                if (n <= 0) { if (got == 0) return false; throw Refused("it ends in the middle of an entry"); }
                got += n;
            }
            return true;
        }

        static byte[] ReadAll(Stream s, int size)
        {
            var bytes = new byte[size];
            if (size > 0 && !Fill(s, bytes)) throw Refused("it ends in the middle of an entry");
            return bytes;
        }

        static void Skip(Stream s, long count)
        {
            var buffer = new byte[81920];
            while (count > 0)
            {
                int n = s.Read(buffer, 0, (int)Math.Min(buffer.Length, count));
                if (n <= 0) throw Refused("it ends in the middle of an entry");
                count -= n;
            }
        }

        static void CopyTo(Stream s, string path, long size)
        {
            var buffer = new byte[81920];
            using (var output = File.Create(path))
                while (size > 0)
                {
                    int n = s.Read(buffer, 0, (int)Math.Min(buffer.Length, size));
                    if (n <= 0) throw Refused("it ends in the middle of an entry");
                    output.Write(buffer, 0, n);
                    size -= n;
                }
        }
    }
}
