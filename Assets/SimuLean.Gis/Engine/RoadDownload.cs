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
using SimuLean.Data;

namespace SimuLean.Gis
{
    /// <summary>A rectangle of the Earth, in degrees (WGS84).</summary>
    public struct GeoArea
    {
        public double West, South, East, North;

        public GeoArea(double west, double south, double east, double north) { West = west; South = south; East = east; North = north; }

        /// <summary>The square whose sides are <paramref name="km"/> kilometres from a point.</summary>
        public static GeoArea Around(GeoPoint centre, double km)
        {
            var ground = new GeoProjection(centre);
            GeoPoint a = ground.ToGeo(-km * 1000, -km * 1000), b = ground.ToGeo(km * 1000, km * 1000);
            return new GeoArea(a.Lon, a.Lat, b.Lon, b.Lat);
        }

        public double SquareKm
            => new GeoPoint(West, (South + North) / 2).DistanceTo(new GeoPoint(East, (South + North) / 2)) * new GeoPoint(West, South).DistanceTo(new GeoPoint(West, North)) / 1e6;

        private const string Number = @"([-+]?\d+(?:\.\d+)?)";

        /// <summary>Reads what a person has at hand: two corners (<c>west,south,east,north</c>), or a point (<c>latitude,longitude</c>, as map
        /// pages give it, or the link of such a page) and the kilometres round it.</summary>
        public static GeoArea Parse(string text, double km)
        {
            string t = (text ?? "").Trim();
            var corners = Regex.Match(t, "^" + string.Join(@"\s*,\s*", Enumerable.Repeat(Number, 4)) + "$");
            GeoArea area;
            if (corners.Success) area = new GeoArea(Of(corners, 1), Of(corners, 2), Of(corners, 3), Of(corners, 4));
            else
            {
                var m = Regex.Match(t, "^" + Number + @"\s*,\s*" + Number + "$");
                if (!m.Success) m = Regex.Match(t, @"#map=[\d.]+/" + Number + "/" + Number);
                if (!m.Success) m = Regex.Match(t, "[@=]" + Number + "," + Number);
                if (!m.Success)
                    throw new FormatException($"The area '{t}' is not a point (latitude,longitude), the link of a map page that has one, nor two corners (west,south,east,north).");
                if (!(km > 0) || double.IsInfinity(km)) throw new FormatException("The distance round the point must be > 0 km.");
                double lat = Of(m, 1), lon = Of(m, 2);
                if (Math.Abs(lat) > 85 || Math.Abs(lon) > 180) throw new FormatException($"'{t}' is not a latitude and a longitude in degrees.");
                area = Around(new GeoPoint(lon, lat), km);
            }
            if (!area.Valid) throw new FormatException($"The area {area} is not west,south,east,north in degrees (one across the 180th meridian cannot be asked for).");
            return area;
        }

        internal bool Valid => West >= -180 && East <= 180 && South >= -85 && North <= 85 && West < East && South < North;

        private static double Of(Match m, int i) => double.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture);

        internal static string Degrees(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
        public override string ToString() => string.Join(",", new[] { West, South, East, North }.Select(Degrees));
    }

    /// <summary>
    /// A place on the web that gives the roads of a rectangle, or a picture of it. It is data: another one is added with its address, without code.
    /// </summary>
    public sealed class RoadSource
    {
        /// <summary>How it is asked: an <c>Overpass</c> server of OpenStreetMap data, or an address with <c>{west}</c>, <c>{south}</c>,
        /// <c>{east}</c> and <c>{north}</c> that answers GeoJSON, in pages or not (the standard of official services, OGC API Features).
        /// <c>Picture</c>: an address with those four, <c>{width}</c> and <c>{height}</c> (pixels) that answers a PNG or JPEG evenly spaced in
        /// degrees (a WMS service asked in CRS:84 does), for <see cref="MapPicture"/>.</summary>
        public enum Way { Overpass, GeoJson, Picture }

        public string Name = "", Url = "";
        public Way Kind;
        /// <summary>What its owner asks of who uses it, and where that is written.</summary>
        public string Rule = "", RuleLink = "";
        /// <summary>The credit to show with the data, and their licence.</summary>
        public string Credit = "", Licence = "";
        /// <summary>What its data call things: answers of <see cref="RoadImportSettings"/> as text (null: those of OpenStreetMap).</summary>
        public Dictionary<string, object> Reading;

        public const string OsmCredit = "© OpenStreetMap contributors", OsmLicence = "ODbL 1.0 (https://www.openstreetmap.org/copyright)";

        /// <summary>The sources that come described. None is asked until a person turns it on.</summary>
        public static List<RoadSource> Known() => new List<RoadSource>
        {
            new RoadSource
            {
                Name = "OpenStreetMap (overpass-api.de)", Url = "https://overpass-api.de/api/interpreter", Credit = OsmCredit, Licence = OsmLicence,
                Rule = "For the OpenStreetMap community. Its owners discourage programs that lean on it, and commercial use is against its rules.",
                RuleLink = "https://wiki.openstreetmap.org/wiki/Overpass_API",
            },
            new RoadSource
            {
                Name = "OpenStreetMap (private.coffee)", Url = "https://overpass.private.coffee/api/interpreter", Credit = OsmCredit, Licence = OsmLicence,
                Rule = "No limit of requests. Its owners ask to be told before a large project uses it.",
                RuleLink = "https://wiki.openstreetmap.org/wiki/Overpass_API",
            },
            new RoadSource
            {
                Name = "Netherlands, national road register", Kind = Way.GeoJson,
                Url = "https://api.pdok.nl/rws/nationaal-wegenbestand-wegen/ogc/v1/collections/wegvakken/items?f=json&limit=1000&bbox={west},{south},{east},{north}",
                Credit = "Nationaal Wegenbestand, Rijkswaterstaat", Licence = "CC0",
                Rule = "Open data. Its roads have a class and no limit: the import asks the speeds.",
                RuleLink = "https://api.pdok.nl/rws/nationaal-wegenbestand-wegen/ogc/v1",
                Reading = new Dictionary<string, object> { ["classProperty"] = "frc", ["oneWayProperty"] = "rijrichtng" },
            },
            Ign("Spain, aerial photo (IGN)", "pnoa-ma", "OI.OrthoimageCoverage", "jpeg"),
            Ign("Spain, street map (IGN)", "ign-base", "IGNBaseTodo", "png"),
        };

        private static RoadSource Ign(string name, string service, string layer, string format) => new RoadSource
        {
            Name = name, Kind = Way.Picture,
            Url = $"https://www.ign.es/wms-inspire/{service}?service=WMS&version=1.3.0&request=GetMap&layers={layer}&styles=&crs=CRS:84" +
                  "&bbox={west},{south},{east},{north}&width={width}&height={height}&format=image/" + format,
            Credit = "CC BY 4.0 scne.es", Licence = "CC BY 4.0",
            Rule = "Official maps of Spain. Free for any use that names their source.",
            RuleLink = $"https://www.ign.es/wms-inspire/{service}?service=WMS&request=GetCapabilities",
        };

        /// <summary>What is wrong with it; null when nothing.</summary>
        public string Problem()
        {
            if (string.IsNullOrWhiteSpace(Name)) return "a source needs a name";
            if (!Uri.TryCreate(Url.Replace("{", "").Replace("}", ""), UriKind.Absolute, out var u) || (u.Scheme != "https" && u.Scheme != "http")) return $"'{Name}': '{Url}' is not a web address";
            if (Kind == Way.Picture && !(Url.Contains("{width}") && Url.Contains("{height}")))
                return $"'{Name}': its address must have {{width}} and {{height}} where the size of the picture in pixels goes";
            if (Kind != Way.Overpass && new[] { "{west}", "{south}", "{east}", "{north}" }.Any(k => !Url.Contains(k)))
                return $"'{Name}': its address must have {{west}}, {{south}}, {{east}} and {{north}} where the rectangle goes";
            return null;
        }
    }

    /// <summary>What to download: the roads of an area.</summary>
    public sealed class RoadRequest
    {
        public GeoArea Area;
        /// <summary>Streets and service roads too, not only the main roads (motorway to tertiary).</summary>
        public bool Streets;
        /// <summary>The tag of the points that are places, <c>key</c> or <c>key=value</c> (OpenStreetMap; empty: none).</summary>
        public string PlaceTag = "";

        /// <summary>The largest area asked for, in square kilometres.</summary>
        public double MaxSquareKm => Streets ? 2500 : 20000;

        private static readonly string[] Main = { "motorway", "trunk", "primary", "secondary", "tertiary" };
        private static readonly string[] Small = { "unclassified", "residential", "living_street", "service", "road" };

        public void Check()
        {
            if (Area.SquareKm > MaxSquareKm)
                throw new FormatException(string.Format(CultureInfo.InvariantCulture, "The area has {0:0} km²; the most is {1:0}{2}. For a whole region download its file from a page such as Geofabrik.",
                                                        Area.SquareKm, MaxSquareKm, Streets ? " with streets (main roads only: 20000)" : ""));
            if (!string.IsNullOrWhiteSpace(PlaceTag) && !Regex.IsMatch(PlaceTag.Trim(), @"^[\w:.\-]+(=[^""\\\[\];\r\n]+)?$"))
                throw new FormatException($"The tag of the places '{PlaceTag}' is not key or key=value.");
        }

        /// <summary>The question to an Overpass server: the roads, their points and the places, as OpenStreetMap XML.</summary>
        public string Query()
        {
            string box = string.Join(",", new[] { Area.South, Area.West, Area.North, Area.East }.Select(GeoArea.Degrees));
            string kinds = string.Join("|", Main.Concat(Main.Select(k => k + "_link")).Concat(Streets ? Small : new string[0]));
            string places = "";
            if (!string.IsNullOrWhiteSpace(PlaceTag))
            {
                string[] kv = PlaceTag.Trim().Split(new[] { '=' }, 2);
                places = kv.Length == 1 ? $"nwr[\"{kv[0]}\"];" : $"nwr[\"{kv[0].Trim()}\"=\"{kv[1].Trim()}\"];";
            }
            return $"[out:xml][timeout:90][bbox:{box}];(way[\"highway\"~\"^({kinds})$\"];{places});(._;>;);out body;";
        }
    }

    /// <summary>Asks a source for the roads of an area and saves its answer as a map file (<see cref="GeoFiles"/>).</summary>
    public static class RoadDownload
    {
        /// <summary>The most a download may take, in bytes.</summary>
        public const long MaxBytes = 200L << 20;
        private const int MaxPages = 500;

        /// <summary>
        /// Downloads into <paramref name="path"/>, whose extension is that of <see cref="Extension"/>. The file is there only when the whole
        /// answer came and has roads. Sends the area, the classes and <paramref name="agent"/> (the program's name), nothing else.
        /// </summary>
        public static GeoMap Save(RoadSource source, RoadRequest request, string path, string agent, CancellationToken cancel = default, Action<long> progress = null)
        {
            string wrong = source.Kind == RoadSource.Way.Picture ? $"'{source.Name}' gives pictures, not roads" : source.Problem();
            if (wrong != null) throw new FormatException(wrong + ".");
            request.Check();
            string part = path + ".part";
            try
            {
                Ask(source, agent, cancel, (http, stop) =>
                {
                    if (source.Kind == RoadSource.Way.Overpass) Overpass(http, source, request.Query(), part, stop, progress);
                    else Pages(http, source, request, part, stop, progress);
                });
                GeoMap map;
                try { map = GeoFiles.Read(part, source.Kind == RoadSource.Way.Overpass && !string.IsNullOrWhiteSpace(request.PlaceTag) ? request.PlaceTag.Trim() : null); }
                catch (FormatException e) { throw new IOException($"The answer of {source.Name} is not a map: {e.Message}", e); }
                if (map.Roads.Count == 0) throw new IOException($"{source.Name} has no road in that area.");
                if (File.Exists(path)) File.Delete(path);
                File.Move(part, path);
                return map;
            }
            finally { if (File.Exists(part)) File.Delete(part); }
        }

        // One exchange with a source: within five minutes, only with the address the person turned on.
        internal static void Ask(RoadSource source, string agent, CancellationToken cancel, Action<HttpClient, CancellationToken> ask)
        {
            using (var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = Timeout.InfiniteTimeSpan })
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel))
            {
                limit.CancelAfter(TimeSpan.FromMinutes(5));
                http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", agent);
                try { ask(http, limit.Token); }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new IOException($"{source.Name} did not finish its answer in 5 minutes: ask for a smaller area."); }
                catch (HttpRequestException e) { throw new IOException($"{source.Name} cannot be reached: {(e.InnerException ?? e).Message}", e); }
            }
        }

        internal static string Address(RoadSource source, GeoArea area)
            => source.Url.Replace("{west}", GeoArea.Degrees(area.West)).Replace("{south}", GeoArea.Degrees(area.South)).Replace("{east}", GeoArea.Degrees(area.East)).Replace("{north}", GeoArea.Degrees(area.North));

        public static string Extension(RoadSource source) => source.Kind == RoadSource.Way.Overpass ? ".osm" : ".geojson";

        internal static void Overpass(HttpClient http, RoadSource source, string query, string part, CancellationToken cancel, Action<long> progress)
        {
            var ask = new HttpRequestMessage(HttpMethod.Post, source.Url)
            {
                Content = new StringContent("data=" + Uri.EscapeDataString(query), Encoding.ASCII, "application/x-www-form-urlencoded"),
            };
            using (var to = File.Create(part)) Receive(http, ask, source, to, 0, cancel, progress);
            // a query that ran out of time or memory ends its answer with a remark, after the roads it had
            string end = Tail(part, 4096);
            var remark = Regex.Match(end, "<remark>(.*?)</remark>", RegexOptions.Singleline);
            if (remark.Success && remark.Groups[1].Value.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new IOException($"{source.Name} did not finish: {WebUtility.HtmlDecode(remark.Groups[1].Value.Trim())}. Ask for a smaller area.");
            if (end.TrimStart('\uFEFF', ' ', '\r', '\n').StartsWith("<", StringComparison.Ordinal) && !end.TrimEnd().EndsWith("</osm>", StringComparison.Ordinal))
                throw new IOException($"The answer of {source.Name} is cut short or is not a map.");
        }

        private static string Tail(string path, int bytes)
        {
            using (var f = File.OpenRead(path))
            {
                f.Seek(-Math.Min(bytes, f.Length), SeekOrigin.End);
                using (var r = new StreamReader(f, Encoding.UTF8)) return r.ReadToEnd();
            }
        }

        // The pages of an answer as one file: each says where the next is.
        private static void Pages(HttpClient http, RoadSource source, RoadRequest request, string part, CancellationToken cancel, Action<long> progress)
        {
            var first = new Uri(Address(source, request.Area));
            var asked = new HashSet<string>(StringComparer.Ordinal);
            long received = 0;
            int features = 0;
            using (var to = new StreamWriter(File.Create(part), new UTF8Encoding(false)))
            {
                bool any = false;
                Uri next = first;
                for (int page = 0; next != null; page++)
                {
                    if (page == MaxPages || !asked.Add(next.AbsoluteUri)) throw new IOException($"{source.Name} does not end its answer ({page} pages): ask for a smaller area.");
                    Dictionary<string, object> answer;
                    using (var body = new MemoryStream())
                    {
                        received = Receive(http, new HttpRequestMessage(HttpMethod.Get, next), source, body, received, cancel, progress);
                        try { answer = MiniJson.Parse(Encoding.UTF8.GetString(body.ToArray()).TrimStart('\uFEFF')) as Dictionary<string, object>; }
                        catch (Exception e) when (!(e is OutOfMemoryException)) { throw new IOException($"The answer of {source.Name} is not JSON: {e.Message}", e); }
                    }
                    if (answer?.GetString("type") != "FeatureCollection") throw new IOException($"The answer of {source.Name} is not a GeoJSON FeatureCollection.");
                    if (page == 0)
                        to.Write("{\"type\":\"FeatureCollection\"," + (answer.GetObject("crs") is Dictionary<string, object> crs ? "\"crs\":" + MiniJson.Serialize(crs) + "," : "") + "\"features\":[");
                    foreach (object f in answer.GetList("features") ?? new List<object>())
                    {
                        if (any) to.Write(",\n");
                        to.Write(MiniJson.Serialize(f));
                        any = true;
                        features++;
                    }
                    string href = (answer.GetList("links") ?? new List<object>()).OfType<Dictionary<string, object>>().FirstOrDefault(l => l.GetString("rel") == "next")?.GetString("href");
                    next = string.IsNullOrEmpty(href) ? null : new Uri(next, href);
                    // (services behind a proxy give the links of the page with its inner scheme)
                    if (next != null && next.Host == first.Host && next.Scheme != first.Scheme) next = new UriBuilder(next) { Scheme = first.Scheme, Port = first.Port }.Uri;
                    if (next == null && (answer.GetBool("exceededTransferLimit") || (answer.GetObject("properties")?.GetBool("exceededTransferLimit") ?? false)
                                         || answer.TryGetValue("numberMatched", out object all) && (all is long || all is double) && Convert.ToDouble(all, CultureInfo.InvariantCulture) > features))
                        throw new IOException($"{source.Name} gives only part of the roads ({features}) and does not say where the rest are: ask for a smaller area.");
                    if (next != null && next.Host != first.Host) throw new IOException($"{source.Name} sends to another server ({next.Host}) for the rest of its answer.");
                }
                to.Write("]}");
            }
        }

        // Copies an answer; returns the bytes received so far.
        internal static long Receive(HttpClient http, HttpRequestMessage ask, RoadSource source, Stream to, long before, CancellationToken cancel, Action<long> progress)
        {
            using (ask)
            using (var answer = http.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, cancel).GetAwaiter().GetResult())
            {
                int code = (int)answer.StatusCode;
                if (code == 429 || code >= 502 && code <= 504) throw new IOException($"{source.Name} is busy ({code}): wait some minutes, ask for a smaller area or use another source.");
                // (the person turned on this server, not one it names)
                if (code >= 300 && code < 400 && answer.Headers.Location != null)
                    throw new IOException($"{source.Name} has moved to {new Uri(ask.RequestUri, answer.Headers.Location)}: add that address as a server if you accept it.");
                if (!answer.IsSuccessStatusCode) throw new IOException($"{source.Name} refused the request ({code} {answer.ReasonPhrase}).");
                using (var from = answer.Content.ReadAsStreamAsync().GetAwaiter().GetResult())
                {
                    var buffer = new byte[81920];
                    long all = before;
                    for (int n; (n = from.ReadAsync(buffer, 0, buffer.Length, cancel).GetAwaiter().GetResult()) > 0;)
                    {
                        all += n;
                        if (all > MaxBytes) throw new IOException($"The answer of {source.Name} is over {MaxBytes >> 20} MB: ask for a smaller area.");
                        to.Write(buffer, 0, n);
                        progress?.Invoke(all);
                    }
                    return all;
                }
            }
        }
    }
}
