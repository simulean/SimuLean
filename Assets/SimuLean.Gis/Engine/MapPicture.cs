using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace SimuLean.Gis
{
    /// <summary>
    /// A picture of a rectangle of the Earth, evenly spaced in degrees (an aerial photo, a street map), to lay under the roads: asked of a
    /// <see cref="RoadSource"/> of kind <c>Picture</c>, or a file of the person with the rectangle it covers.
    /// </summary>
    public static class MapPicture
    {
        /// <summary>The most pixels a side has: what official services give at once.</summary>
        public const int MaxPixels = 4096;

        /// <summary>The pixels of a side of the finer pictures round the places (<see cref="Round"/>), and the most of them: together they weigh about as
        /// much as three large ones.</summary>
        public const int FinePixels = 2048, MostFine = 12;

        /// <summary>Squares of ground with <paramref name="km"/> kilometres round each place. One that already has some half of that round it in the square of
        /// another needs none of its own.</summary>
        public static List<GeoArea> Round(IEnumerable<GeoPoint> places, double km)
        {
            if (!(km > 0 && km <= 50)) throw new FormatException("The kilometres round each place must be over 0 and up to 50.");
            var squares = new List<GeoArea>();
            var centres = new List<GeoPoint>();
            foreach (var p in places)
            {
                bool there = centres.Exists(c => new GeoPoint(c.Lon, p.Lat).DistanceTo(p) <= km * 500 && new GeoPoint(p.Lon, c.Lat).DistanceTo(p) <= km * 500);
                if (there) continue;
                centres.Add(p);
                squares.Add(GeoArea.Around(p, km));
            }
            if (squares.Count > MostFine) throw new FormatException($"The places need {squares.Count} pictures of {km.ToString(CultureInfo.InvariantCulture)} km round them; the most is {MostFine}: more kilometres take several places in one.");
            return squares;
        }

        /// <summary>The size in pixels of a picture of <paramref name="area"/> with square pixels on the ground, in fours: graphics cards compress by
        /// squares of four, and a picture that cannot be compressed takes four times the memory.</summary>
        public static void Size(GeoArea area, int longest, out int width, out int height)
        {
            double middle = (area.South + area.North) / 2;
            double across = new GeoPoint(area.West, middle).DistanceTo(new GeoPoint(area.East, middle)), up = new GeoPoint(area.West, area.South).DistanceTo(new GeoPoint(area.West, area.North));
            double pixel = Math.Max(across, up) / longest;
            width = Math.Max(1, (int)Math.Round(across / pixel / 4)) * 4;
            height = Math.Max(1, (int)Math.Round(up / pixel / 4)) * 4;
        }

        /// <summary>Downloads the picture of <paramref name="area"/> into <paramref name="path"/> (given without extension: the picture says
        /// which) and returns the file. It is there only when the whole picture came. Sends the rectangle, its size in pixels and
        /// <paramref name="agent"/>, nothing else.</summary>
        public static string Save(RoadSource source, GeoArea area, string path, string agent, CancellationToken cancel = default, Action<long> progress = null, int longest = MaxPixels)
        {
            string wrong = source.Kind != RoadSource.Way.Picture ? $"'{source.Name}' does not give pictures" : source.Problem();
            if (wrong != null) throw new FormatException(wrong + ".");
            Size(area, longest, out int width, out int height);
            string part = path + ".part";
            try
            {
                RoadDownload.Ask(source, agent, cancel, (http, stop) =>
                {
                    var address = new Uri(RoadDownload.Address(source, area).Replace("{width}", width.ToString(CultureInfo.InvariantCulture)).Replace("{height}", height.ToString(CultureInfo.InvariantCulture)));
                    using (var to = File.Create(part)) RoadDownload.Receive(http, new HttpRequestMessage(HttpMethod.Get, address), source, to, 0, stop, progress);
                });
                if (!TrySize(part, out _, out _, out string extension)) throw new IOException($"The answer of {source.Name} is not a picture{Said(part)}.");
                string file = path + extension;
                if (File.Exists(file)) File.Delete(file);
                File.Move(part, file);
                return file;
            }
            finally { if (File.Exists(part)) File.Delete(part); }
        }

        // what a map service writes instead of the picture
        private static string Said(string file)
        {
            var head = new char[4096];
            int n;
            using (var r = new StreamReader(file, Encoding.UTF8)) n = r.ReadBlock(head, 0, head.Length);
            var m = Regex.Match(new string(head, 0, n), @"<(?:\w+:)?(?:ServiceException|ExceptionText)\b[^>]*>(.*?)<", RegexOptions.Singleline);
            return m.Success && m.Groups[1].Value.Trim().Length > 0 ? ": " + WebUtility.HtmlDecode(m.Groups[1].Value.Trim()) : "";
        }

        /// <summary>The size of a PNG or JPEG file, and the extension of its kind; false: it is neither, or it is cut short.</summary>
        public static bool TrySize(string file, out int width, out int height, out string extension)
        {
            width = height = 0;
            extension = null;
            using (var f = File.OpenRead(file))
            {
                var b = new byte[24];
                if (f.Read(b, 0, 24) < 24) return false;
                if (b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G')
                {
                    width = b[16] << 24 | b[17] << 16 | b[18] << 8 | b[19];
                    height = b[20] << 24 | b[21] << 16 | b[22] << 8 | b[23];
                    extension = ".png";
                    return width > 0 && height > 0 && EndsWith(f, new byte[] { (byte)'I', (byte)'E', (byte)'N', (byte)'D' });
                }
                if (b[0] != 0xFF || b[1] != 0xD8) return false;
                // the segments up to the one with the size of the picture
                f.Position = 2;
                while (true)
                {
                    int mark = f.ReadByte();
                    if (mark != 0xFF) return false;
                    while (mark == 0xFF) mark = f.ReadByte();
                    int length = f.ReadByte() << 8 | f.ReadByte();
                    if (length < 2 || f.Position >= f.Length) return false;
                    if (mark >= 0xC0 && mark <= 0xCF && mark != 0xC4 && mark != 0xC8 && mark != 0xCC)
                    {
                        f.ReadByte();
                        height = f.ReadByte() << 8 | f.ReadByte();
                        width = f.ReadByte() << 8 | f.ReadByte();
                        extension = ".jpg";
                        return width > 0 && height > 0 && EndsWith(f, new byte[] { 0xFF, 0xD9 });
                    }
                    f.Position += length - 2;
                }
            }
        }

        // the mark of the end of the picture, in its last bytes (some programs write a little after it)
        private static bool EndsWith(FileStream f, byte[] mark)
        {
            var end = new byte[Math.Min(1024, f.Length)];
            f.Seek(-end.Length, SeekOrigin.End);
            int n = 0;
            for (int r; n < end.Length && (r = f.Read(end, n, end.Length - n)) > 0;) n += r;
            for (int i = n - mark.Length; i >= 0; i--)
                if (!mark.Where((v, k) => end[i + k] != v).Any()) return true;
            return false;
        }

        /// <summary>The world file beside a picture; null: none.</summary>
        public static string WorldFile(string file) => WorldFiles.Select(e => Path.ChangeExtension(file, e)).FirstOrDefault(File.Exists);

        private static readonly string[] WorldFiles = { ".pgw", ".jgw", ".pngw", ".jpgw", ".jpegw", ".wld" };

        /// <summary>The rectangle a picture of the person covers: <paramref name="said"/> (<c>west,south,east,north</c>), else that of the world
        /// file beside it, which a GIS program writes with the picture.</summary>
        public static GeoArea AreaOf(string file, string said)
        {
            if (!TrySize(file, out int width, out int height, out _)) throw new FormatException($"'{Path.GetFileName(file)}' is not a whole PNG or JPEG picture.");
            if (!string.IsNullOrWhiteSpace(said))
            {
                if (said.Count(c => c == ',') != 3) throw new FormatException($"The rectangle of a picture is west,south,east,north in degrees, not '{said}'.");
                return GeoArea.Parse(said, 0);
            }
            string world = WorldFile(file);
            if (world == null)
                throw new FormatException($"Nothing says which rectangle '{Path.GetFileName(file)}' covers: give it as west,south,east,north in degrees, or export the picture with its world file (.pgw, .jgw).");
            return OfWorldFile(File.ReadAllText(world), width, height, Path.GetFileName(world));
        }

        // Six numbers: the size of a pixel, two turns, and the centre of the first pixel.
        internal static GeoArea OfWorldFile(string text, int width, int height, string name)
        {
            var v = text.Split(new[] { '\r', '\n', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(t => double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : double.NaN).ToArray();
            if (v.Length < 6 || v.Take(6).Any(double.IsNaN)) throw new FormatException($"'{name}' is not a world file: six numbers, one in each line.");
            if (v[1] != 0 || v[2] != 0 || v[0] <= 0 || v[3] >= 0) throw new FormatException($"'{name}': the picture is turned. Export it with north up.");
            double west = v[4] - v[0] / 2, north = v[5] - v[3] / 2;
            var area = new GeoArea(west, north + v[3] * height, west + v[0] * width, north);
            if (Math.Abs(area.West) > 180 || Math.Abs(area.East) > 180 || Math.Abs(area.South) > 90 || Math.Abs(area.North) > 90)
                throw new FormatException($"'{name}' is not in degrees: export the picture in EPSG:4326 (longitude and latitude).");
            if (!area.Valid) throw new FormatException($"'{name}': the picture goes beyond 85 degrees of latitude or across the 180th meridian. Export only the part round the roads.");
            return area;
        }
    }
}
