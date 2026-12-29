using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using SimuLean.Data;
using SimuLean.Serialization;

namespace SimuLean.Gis
{
    /// <summary>
    /// What a person said of the data of a map, as JSON: what its properties are called, the classes of road and their speeds, whether
    /// roads that share no point are joined, and how it is drawn. Kept with the roads, so a corrected file is not asked again; a
    /// source of the web brings its own.
    /// <code>{"classProperty":"kind","classes":{"A-road":90,"Track":"no","Slip":"primary_link"},"oneWay":{"H":"along"},"ends":"join"}</code>
    /// </summary>
    public sealed class RoadAnswers
    {
        public const string None = "none", Rest = "(rest)", Unnamed = "(none)";

        // each key, and whether it holds one answer per file or per value of the data
        private static readonly string[] PerFile = { "classProperty", "speedProperty", "speedUnit", "oneWayProperty", "nameProperty", "tag" };
        private static readonly string[] PerValue = { "classes", "oneWay" };
        private static readonly string[] Single = { "ends", "crossings", "scale", "tolerance", "reach", "joinReach", "lorries", "elsewhere" };

        private readonly Dictionary<string, object> said = new Dictionary<string, object>(StringComparer.Ordinal);

        public static RoadAnswers Parse(string json)
        {
            var a = new RoadAnswers();
            if (string.IsNullOrWhiteSpace(json)) return a;
            object o;
            try { o = MiniJson.Parse(json); }
            catch (Exception e) when (!(e is OutOfMemoryException)) { throw new FormatException("The answers are not valid JSON: " + e.Message, e); }
            return a.With(o as Dictionary<string, object> ?? throw new FormatException("The answers are a JSON object, as {\"classes\":{\"A-road\":90}}."));
        }

        public string ToJson() => said.Count == 0 ? "" : MiniJson.Serialize(said);

        /// <summary>Adds those of <paramref name="other"/>, which go first; returns this.</summary>
        public RoadAnswers With(Dictionary<string, object> other)
        {
            if (other == null) return this;
            foreach (var kv in other)
            {
                if (Array.IndexOf(PerFile, kv.Key) < 0 && Array.IndexOf(PerValue, kv.Key) < 0 && Array.IndexOf(Single, kv.Key) < 0)
                    throw new FormatException($"Answers: '{kv.Key}' is not one.{NameSuggestions.DidYouMean(kv.Key, PerFile.Concat(PerValue).Concat(Single).ToList())}");
                if (kv.Value is Dictionary<string, object> many && Array.IndexOf(Single, kv.Key) < 0)
                    foreach (var each in many) Set(kv.Key, each.Key, each.Value);
                else if (kv.Value is Dictionary<string, object> || kv.Value is List<object>) throw new FormatException($"Answers: '{kv.Key}' takes one answer.");
                else if (Array.IndexOf(PerValue, kv.Key) >= 0) throw new FormatException($"Answers: '{kv.Key}' takes one per value, as {{\"{kv.Key}\":{{\"value\":…}}}}.");
                else Set(kv.Key, null, kv.Value);
            }
            return this;
        }

        public RoadAnswers With(RoadAnswers other) => With(other?.said);

        /// <summary>Answers <paramref name="key"/> for a file or a value of the data (null: for all). A null value takes the answer back.</summary>
        public void Set(string key, string of, object value)
        {
            if (of == null) { if (value == null) said.Remove(key); else said[key] = value; return; }
            var had = said.TryGetValue(key, out object o) ? o : null;
            var many = had as Dictionary<string, object>;
            if (many == null)
            {
                many = new Dictionary<string, object>(StringComparer.Ordinal);
                if (had != null) many[Rest] = had;      // what was said of every file holds for the others
                said[key] = many;
            }
            if (value == null) many.Remove(of); else many[of] = value;
            if (many.Count == 0) said.Remove(key);
        }

        /// <summary>Says the tag of the places of every file, in place of those said before. A file that was given none keeps having none, unless none had:
        /// a tag of all is kept file by file too (<see cref="OfEach"/>), so another tag of one file cannot be told from it.</summary>
        public void SetTagOfAll(string tag)
        {
            var none = Has("tag", Rest) ? new List<string>() : Each("tag").Where(t => string.IsNullOrWhiteSpace(t.Value as string)).Select(t => t.Key).ToList();
            Set("tag", null, tag);
            foreach (string file in none) Set("tag", file, "");
        }

        /// <summary>The answer; null: none. <paramref name="rest"/>: that of the rest holds for one nobody named.</summary>
        public object Of(string key, string of = null, bool rest = true)
        {
            if (!said.TryGetValue(key, out object o)) return null;
            if (!(o is Dictionary<string, object> many)) return o;
            if (of != null && many.TryGetValue(of, out object each)) return each;
            if (of != null)
                foreach (var kv in many) if (string.Equals(kv.Key, of, StringComparison.OrdinalIgnoreCase)) return kv.Value;
            return rest && many.TryGetValue(Rest, out object others) ? others : null;
        }

        /// <summary>Whether <paramref name="of"/> itself was answered (null: whether anything was).</summary>
        public bool Has(string key, string of = null) => said.TryGetValue(key, out object o) && (of == null || o is Dictionary<string, object> many && many.ContainsKey(of));

        /// <summary>Adds what a source says of its <paramref name="file"/>, where the person said nothing of that file.</summary>
        public void AddOfSource(string file, Dictionary<string, object> answers)
        {
            foreach (var kv in new RoadAnswers().With(answers).said)
                if (Array.IndexOf(PerFile, kv.Key) >= 0) { if (!Has(kv.Key, file)) Set(kv.Key, file, kv.Value); }
                else if (!(kv.Value is Dictionary<string, object> many)) { if (!Has(kv.Key)) Set(kv.Key, null, kv.Value); }
                else foreach (var each in many) if (Of(kv.Key, each.Key, rest: false) == null) Set(kv.Key, each.Key, each.Value);
        }

        /// <summary>The same with what each file calls things said of that file, and of the rest where all agree: to keep.</summary>
        public RoadAnswers OfEach(IEnumerable<string> files)
        {
            var a = new RoadAnswers().With(this);
            var names = files.ToList();
            foreach (string key in PerFile)
            {
                var each = names.Select(f => Of(key, f)).ToList();
                if (each.TrueForAll(o => o == null)) continue;
                a.said.Remove(key);
                for (int i = 0; i < names.Count; i++) if (each[i] != null) a.Set(key, names[i], each[i]);
                if (each.TrueForAll(o => Equals(o, each[0]))) a.Set(key, Rest, each[0]);
            }
            return a;
        }

        internal string Text(string key, string of = null) => Of(key, of) is object o ? Convert.ToString(o, CultureInfo.InvariantCulture).Trim() : null;

        internal double Number(string key, double otherwise)
        {
            string t = Text(key);
            if (t == null) return otherwise;
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : throw new FormatException($"Answers: '{key}' is a number, not '{t}'.");
        }

        internal IEnumerable<KeyValuePair<string, object>> Each(string key) => said.TryGetValue(key, out object o) && o is Dictionary<string, object> d ? d : new Dictionary<string, object>();
    }

    /// <summary>Something the data of a map do not say, or say in a way nobody has explained.</summary>
    public sealed class RoadQuestion
    {
        /// <summary>The answer it asks for (<see cref="RoadAnswers"/>), and of which file or value of the data (null: of all).</summary>
        public string Key, Of;
        public string Text;
        /// <summary>The roads it is about and their kilometres.</summary>
        public int Roads;
        public double Km;
        /// <summary>What it would be if the person agrees; null: only they know.</summary>
        public object Proposal;
        /// <summary>What was answered; null: nothing yet.</summary>
        public object Answer;
        /// <summary>The answers there are, when they are a few.</summary>
        public List<string> Options = new List<string>();

        public bool Open => Answer == null;
        /// <summary>Whether agreeing is not enough.</summary>
        public bool NeedsAnswer => Answer == null && Proposal == null;
        internal object Now => Answer ?? Proposal;
    }

    /// <summary>
    /// Looks at the files of a map before they are imported and asks what they lack: nothing is assumed that the person was not shown.
    /// Its <see cref="Settings"/> are those of the import (<see cref="RoadImport.Build"/>), with what is proposed where nothing was answered yet.
    /// </summary>
    public sealed class RoadSurvey
    {
        public GeoMap Map { get; private set; }
        public RoadAnswers Answers { get; private set; }
        public RoadImportSettings Settings { get; private set; }
        /// <summary>Every question the data raise, answered or not.</summary>
        public List<RoadQuestion> Questions { get; } = new List<RoadQuestion>();
        /// <summary>What was seen and needs no answer.</summary>
        public List<string> Notes { get; } = new List<string>();

        public IEnumerable<RoadQuestion> Open => Questions.Where(q => q.Open);

        /// <summary>The network there would be if the person agreed with what is proposed; null while something needs their answer, or
        /// with what is wrong in <paramref name="problem"/> (a place too far from any road).</summary>
        public RoadImportResult Preview(out string problem)
        {
            problem = null;
            if (Map.Roads.Count > 0 && Questions.Exists(q => q.NeedsAnswer)) return null;
            try { return RoadImport.Build(Map, Settings); }
            catch (FormatException e) { problem = e.Message; return null; }
        }

        /// <summary>Looks at a map with the answers there are.</summary>
        public static RoadSurvey Of(GeoMap map, RoadAnswers answers = null)
        {
            var s = new RoadSurvey { Map = map, Answers = answers ?? new RoadAnswers() };
            s.Look();
            return s;
        }

        /// <summary>Takes the proposals of every open question and looks again, until nothing with a proposal is open.</summary>
        public RoadSurvey Assume()
        {
            var s = this;
            for (int turn = 0; turn < 8 && s.Open.Any(q => q.Proposal != null); turn++)
            {
                foreach (var q in s.Open.Where(q => q.Proposal != null)) s.Answers.Set(q.Key, q.Of, q.Proposal);
                s = Of(Map, Answers);
            }
            return s;
        }

        private void Look()
        {
            var a = Answers;
            var s = Settings = new RoadImportSettings
            {
                Scale = a.Number("scale", 100), Tolerance = a.Number("tolerance", 5), PlaceReach = a.Number("reach", 500), JoinReach = a.Number("joinReach", 1),
                DefaultClass = null,
            };
            if (a.Text("lorries")?.ToLowerInvariant() != "false") s.AccessProperties.Add("hgv");

            string elsewhere = a.Text("elsewhere")?.ToLowerInvariant();
            s.MeantElsewhere = elsewhere switch
            {
                null => (bool?)null, "yes" => true, "true" => true, "no" => false, "false" => false,
                _ => throw new FormatException($"Answers: 'elsewhere' is yes or no, not '{elsewhere}'."),
            };

            var files = new List<string>();
            foreach (string f in Map.Roads.Select(r => r.File).Concat(Map.Places.Select(p => p.File))) if (!files.Contains(f ?? "")) files.Add(f ?? "");
            bool settled = true;
            foreach (string f in files)
            {
                var reading = new RoadReading();
                s.ReadingOf[f] = reading;
                var roads = Map.Roads.FindAll(r => (r.File ?? "") == f);
                if (roads.Count > 0) settled &= Names(f, files.Count > 1, roads, reading);
                var places = Map.Places.FindAll(p => (p.File ?? "") == f);
                if (places.Count > 0) PlaceNames(f, files.Count > 1, places, reading);
            }
            if (s.ReadingOf.TryGetValue("", out var only)) { s.Reading = only; s.ReadingOf.Remove(""); }
            Notes.AddRange(Map.Remarks());
            // what the classes are is asked when it is known which property says them
            if (!settled || Map.Roads.Count == 0) return;
            Classes();
            Joints();
        }

        private RoadQuestion Ask(string key, string of, string text, object proposal, IEnumerable<string> options = null, bool rest = true, bool ofTheData = false, string file = null)
        {
            var q = new RoadQuestion { Key = key, Of = of, Text = text, Proposal = proposal, Answer = Answers.Of(key, file ?? of, rest) };
            if (options != null) q.Options.AddRange(options);
            bool odd = q.Answer != null && q.Options.Count > 0 && !q.Options.Contains(Convert.ToString(q.Answer, CultureInfo.InvariantCulture));
            // (an answer to another file, or misspelt)
            if (odd && ofTheData) { q.Text = $"'{q.Answer}', answered before, is not in these data. " + text; q.Answer = null; }
            else if (odd)
                throw new FormatException($"Answers: '{key}'{(of == null ? "" : $" of '{of}'")} is one of {string.Join(", ", q.Options)}, not '{q.Answer}'.");
            Questions.Add(q);
            return q;
        }

        // ── what a file calls things ─────────────────────────────────────────

        // whole words, or the beginning of longer ones: "dir" and "direction", not "dirt"
        private static readonly Regex SaysTheWay = new Regex(@"^(one[ _-]?way|directi|direcci|direzi|sentid|richtung|einbahn|(dir|sens|senso)(?![a-z]))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private sealed class Column
        {
            public string Name;
            public Dictionary<string, int> Values = new Dictionary<string, int>(StringComparer.Ordinal);
            public int Roads;
        }

        private static List<Column> Columns(IEnumerable<Dictionary<string, string>> rows)
        {
            var d = new Dictionary<string, Column>(StringComparer.Ordinal);
            var order = new List<Column>();
            foreach (var row in rows)
                foreach (var kv in row)
                {
                    string v = kv.Value.Trim();
                    if (v.Length == 0) continue;
                    if (!d.TryGetValue(kv.Key, out var c)) { d[kv.Key] = c = new Column { Name = kv.Key }; order.Add(c); }
                    c.Roads++;
                    c.Values[v] = c.Values.TryGetValue(v, out int n) ? n + 1 : 1;
                }
            return order;
        }

        private static string Some(Column c) => $"{c.Name} ({string.Join(", ", c.Values.OrderByDescending(v => v.Value).ThenBy(v => v.Key, StringComparer.Ordinal).Take(4).Select(v => v.Key))}{(c.Values.Count > 4 ? "…" : "")})";

        // Which properties of a file say class, limit and direction. False: which one says the class is still open.
        private bool Names(string file, bool several, List<GeoRoad> roads, RoadReading reading)
        {
            string of = several ? file : null, where = file.Length > 0 ? $"'{file}': " : "";
            var columns = Columns(roads.Select(r => r.Tags));
            bool Has(string name) => name != null && columns.Exists(c => c.Name == name);
            // an answer for every file holds in those that have such a property
            string Given(string key) { string t = Answers.Text(key, file); return t != null && (t == RoadAnswers.None || !several || Has(t) || Answers.Has(key, file)) ? t : null; }
            bool osm = reading.Osm = Has(reading.ClassProperty) && Given("classProperty") == null;
            string Property(string key, string usual, List<Column> candidates, object proposal, string text, string none)
            {
                string given = Given(key);
                if (Has(usual) && !(given != null && given != RoadAnswers.None && Has(given))) return usual;
                if (candidates.Count == 0 && given == null) return null;
                var q = Ask(key, of, where + text + (candidates.Count > 0 ? " The data have " + string.Join("; ", candidates.Take(8).Select(Some)) + "." : "") + " " + none, proposal,
                            columns.Select(c => c.Name).Concat(new[] { RoadAnswers.None }), ofTheData: true, file: file);
                if (given == null) q.Answer = null;     // (said of the other files)
                q.Roads = roads.Count;
                given = Convert.ToString(q.Now, CultureInfo.InvariantCulture);
                return given.Length == 0 || given == RoadAnswers.None ? null : given;
            }

            bool Known(string v) => Settings.TryClass(v, out _);
            // a class is one of a few values that many roads share
            var kinds = columns.FindAll(c => c.Values.Count <= Math.Min(60, Math.Max(5, roads.Count / 2)) && !Limits(c, roads.Count));
            var kind = kinds.Where(c => c.Values.Where(v => Known(v.Key)).Sum(v => v.Value) * 2 >= c.Roads).OrderByDescending(c => c.Values.Where(v => Known(v.Key)).Sum(v => v.Value)).FirstOrDefault();
            reading.ClassProperty = Property("classProperty", "highway", kinds, kind?.Name, "which property says the class of a road?", "none: they are all of one class.");
            bool settled = !Questions.Exists(q => q.Key == "classProperty" && q.Of == of && q.NeedsAnswer);

            // (data that speak OpenStreetMap's language say a limit or a direction with its names, or do not say it)
            var limits = columns.FindAll(c => c.Name != reading.ClassProperty && Limits(c, roads.Count));
            var limit = limits.Find(c => new[] { "speed", "limit", "max" }.Any(w => c.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)) ?? limits.FirstOrDefault();
            reading.SpeedProperty = osm && Given("speedProperty") == null ? "maxspeed"
                : Property("speedProperty", "maxspeed", limits, limit?.Name, "which property says the speed limit?", "none: that of the class is used.");
            string unit = Given("speedUnit");
            if (unit != null && unit != "km/h" && unit != "mph") throw new FormatException($"Answers: 'speedUnit' is km/h or mph, not '{unit}'.");
            reading.Mph = unit == "mph";
            if (reading.SpeedProperty != null && !osm && unit == null) Notes.Add($"{where}limits of '{reading.SpeedProperty}' that name no unit are read as km/h (speedUnit: mph for miles).");

            var ways = columns.FindAll(c => c.Name != reading.ClassProperty && c.Name != reading.SpeedProperty && c.Values.Count <= 5 && (c.Values.Count > 1 || c.Roads < roads.Count));
            // (told by its name, in several languages: proposing "none" beside it would make every road two-way)
            var way = ways.Find(c => SaysTheWay.IsMatch(c.Name));
            reading.OneWayProperty = osm && Given("oneWayProperty") == null ? "oneway"
                : Property("oneWayProperty", "oneway", ways, way?.Name ?? RoadAnswers.None, way != null ? "which property says the roads that are one-way?" : "no property is known to say which roads are one-way.", "none: they are all two-way.");
            if (reading.OneWayProperty == null && ways.Count == 0) Notes.Add($"{where}no property says which roads are one-way: they are all two-way.");
            var direction = columns.Find(c => c.Name == reading.OneWayProperty);
            if (direction != null)
            {
                bool initials = direction.Values.Keys.All(v => v == "T" || v == "F");    // from / to, or true / false: nobody can tell
                foreach (var v in direction.Values.OrderBy(v => v.Key, StringComparer.Ordinal))
                {
                    if (RoadImport.WayOf(v.Key, reading) != null && !initials) continue;
                    if (Questions.Exists(o => o.Key == "oneWay" && o.Of == v.Key)) { Read(v.Key, Questions.Find(o => o.Key == "oneWay" && o.Of == v.Key)); continue; }
                    var q = Ask("oneWay", v.Key, $"{where}what does '{reading.OneWayProperty}' = '{v.Key}' mean? along: one-way as the road is drawn; against; both.", osm && !initials ? "both" : null, new[] { "along", "against", "both" });
                    q.Roads = v.Value;
                    Read(v.Key, q);
                }
                void Read(string value, RoadQuestion q)
                {
                    if (q.Now != null) reading.OneWay[value] = (string)q.Now == "along" ? 1 : (string)q.Now == "against" ? -1 : 0;
                }
            }
            return settled;
        }

        // Numbers as speed limits are: of a few values, multiples of five from 5 to 200.
        private static bool Limits(Column c, int roads)
        {
            if (c.Values.Count > 30) return false;
            int good = 0, all = 0;
            foreach (var kv in c.Values)
            {
                if (RoadImport.NoNumber(kv.Key)) continue;
                double v = RoadImport.SpeedOf(kv.Key);
                all += kv.Value;
                if (v >= 5 && v <= 200 && v % 5 == 0) good += kv.Value;
            }
            return all > 0 && good * 10 >= all * 9 && c.Values.Keys.Any(v => RoadImport.SpeedOf(v) >= 20);
        }

        private void PlaceNames(string file, bool several, List<GeoPlace> places, RoadReading reading)
        {
            string of = several ? file : null;
            if (places.All(p => !string.IsNullOrWhiteSpace(p.Name)) && Answers.Of("nameProperty", file) == null) return;
            var columns = Columns(places.Select(p => p.Tags));
            string given = Answers.Text("nameProperty", file);
            if (several && given != null && given != RoadAnswers.None && !Answers.Has("nameProperty", file) && !columns.Exists(c => c.Name == given)) given = null;
            var names = columns.FindAll(c => c.Name != "name" && c.Roads == places.Count && c.Values.Count == c.Roads);
            if (given == null && (names.Count == 0 || columns.Exists(c => c.Name == "name"))) return;
            // (a number names nothing a person would look for)
            var name = names.Find(c => c.Values.Keys.Any(v => v.Any(char.IsLetter)) && !c.Values.Keys.All(v => v.Length >= 8 && v.All(ch => ch == '-' || ch == '{' || ch == '}' || Uri.IsHexDigit(ch))));
            var q = Ask("nameProperty", of, $"{(file.Length > 0 ? $"'{file}': " : "")}which property names the places?{(names.Count > 0 ? " The data have " + string.Join("; ", names.Take(8).Select(Some)) + "." : "")} none: Place 1, Place 2…",
                        name?.Name ?? RoadAnswers.None, columns.Select(c => c.Name).Concat(new[] { RoadAnswers.None }), ofTheData: true, file: file);
            if (given == null) q.Answer = null;
            reading.NameProperty = (string)q.Now == RoadAnswers.None ? "" : (string)q.Now;
        }

        // ── classes and speeds ───────────────────────────────────────────────

        private void Classes()
        {
            var s = Settings;
            var seen = new SortedDictionary<string, (int roads, double km, double without, bool osm, string odd)>(StringComparer.OrdinalIgnoreCase);
            var usual = s.Classes.ToDictionary(c => c.Id, c => c.KmH, StringComparer.Ordinal);
            foreach (var r in Map.Roads)
            {
                var reading = s.ReadingFor(r.File);
                string v = RoadImport.TagOf(r, reading.ClassProperty) ?? RoadAnswers.Unnamed;
                seen.TryGetValue(v, out var had);
                double km = RoadImport.LengthOf(r) / 1000;
                string limit = RoadImport.TagOf(r, reading.SpeedProperty), odd = had.odd ?? "";
                bool says = !double.IsNaN(RoadImport.SpeedOf(limit, reading.Mph));
                if (!says && limit != null && limit != "none" && !RoadImport.NoNumber(limit) && odd.Length < 60 && !odd.Contains($"'{limit}'")) odd += (odd.Length > 0 ? ", " : "") + $"'{limit}'";
                seen[v] = (had.roads + 1, had.km + km, had.without + (says ? 0 : km), had.osm || reading.Osm, odd);
            }
            string N(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
            var leftOut = new List<string>();
            foreach (var kv in seen.OrderByDescending(k => k.Value.km).ThenBy(k => k.Key, StringComparer.Ordinal))
            {
                bool unnamed = kv.Key == RoadAnswers.Unnamed;
                RoadClass cls = null;
                bool known = !unnamed && s.TryClass(kv.Key, out cls);
                if (cls != null && !usual.ContainsKey(cls.Id)) { known = false; cls = null; }       // (the name of a class made here for another)
                object given = Answers.Of("classes", kv.Key, rest: false);
                if (known && cls == null && given == null) { leftOut.Add($"{kv.Key} {kv.Value.roads}"); continue; }
                if (known && cls != null && kv.Value.without == 0 && given == null) continue;
                string text = unnamed ? $"{kv.Value.roads} roads say no class. Their speed in km/h, no to leave them out, or the class they are."
                    : cls != null ? $"'{kv.Key}': {N(kv.Value.without)} of {N(kv.Value.km)} km say no limit{(kv.Value.odd.Length > 0 ? $" ({kv.Value.odd} is not a number)" : "")}. The speed to assume, in km/h."
                    : known ? $"'{kv.Key}' is not for vehicles: left out unless it has a speed."
                    : $"'{kv.Key}' is not a class SimuLean knows. Its speed in km/h, no to leave it out, or the class it is like (motorway: one-way and with no places on it).";
                var q = Ask("classes", kv.Key, text, unnamed ? (object)40.0 : cls != null ? usual[cls.Id] : kv.Value.osm ? "no" : null, rest: !known && !unnamed);
                q.Roads = kv.Value.roads;
                q.Km = kv.Value.km;
                if (q.Now != null) Take(kv.Key, cls, q.Now);
            }
            var strange = Answers.Each("classes").Select(k => k.Key).Where(k => k != RoadAnswers.Rest && !seen.Keys.Any(v => string.Equals(v, k, StringComparison.OrdinalIgnoreCase))).ToList();
            if (strange.Count > 0) Notes.Add($"Answered and not in these data: {string.Join(", ", strange)}.");
            if (leftOut.Count > 0) Notes.Add($"Left out, not for vehicles: {string.Join(", ", leftOut)}.");
        }

        // A class as answered: a speed, no, a class it is like, or {"kmh":120,"like":"motorway"}.
        private void Take(string value, RoadClass cls, object answer)
        {
            var s = Settings;
            bool unnamed = value == RoadAnswers.Unnamed;
            string like = null;
            double kmH = double.NaN;
            if (answer is Dictionary<string, object> both)
            {
                like = both.GetString("like");
                kmH = both.GetDouble("kmh", double.NaN);
                string odd = both.Keys.FirstOrDefault(k => k != "like" && k != "kmh");
                if (odd != null || like == null && double.IsNaN(kmH)) throw new FormatException($"Answers: the class '{value}' takes kmh and like{(odd != null ? $", not '{odd}'" : "")}.");
            }
            else
            {
                string t = Convert.ToString(answer, CultureInfo.InvariantCulture).Trim();
                if (t.ToLowerInvariant() == "no" || t == "False") { if (!unnamed) s.Values[value] = ""; return; }      // (and none is left out)
                if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out kmH)) { like = t; kmH = double.NaN; }
            }
            RoadClass model = null;
            if (like != null && (model = s.Classes.Find(c => string.Equals(c.Id, like, StringComparison.OrdinalIgnoreCase))) == null)
                throw new FormatException($"Answers: the class '{value}' is a speed in km/h, no, or like one of {string.Join(", ", s.Classes.Select(c => c.Id))}; not '{like}'.");
            if (!double.IsNaN(kmH) && !(kmH >= 0 && kmH <= 500)) throw new FormatException($"Answers: the speed of '{value}' is 0 (no limit) to 500 km/h, not {kmH.ToString(CultureInfo.InvariantCulture)}.");
            if (cls != null && model == null) { cls.KmH = kmH; return; }
            if (model != null && double.IsNaN(kmH)) { if (unnamed) s.DefaultClass = model.Id; else s.Values[value] = model.Id; return; }
            // a class of its own, with a name a factor path can hold and nobody has
            string id = unnamed ? "road" : RoadImport.Clean(value);
            if (id.Length == 0) id = "class";
            var own = unnamed && model == null ? s.Classes.Find(c => c.Id == id) : null;
            if (own != null && !Map.Roads.Exists(r => RoadImport.TagOf(r, s.ReadingFor(r.File).ClassProperty) == id)) own.KmH = kmH;
            else
            {
                string free = id;
                for (int i = 2; free == "network" || free == s.PlaceAccess.Id || s.Classes.Exists(c => string.Equals(c.Id, free, StringComparison.OrdinalIgnoreCase)); i++) free = id + " " + i.ToString(CultureInfo.InvariantCulture);
                s.Classes.Add(own = new RoadClass(free, kmH, model?.Access ?? true, model?.OneWay ?? false));
            }
            if (unnamed) s.DefaultClass = own.Id; else s.Values[value] = own.Id;
        }

        // ── roads that share no point ────────────────────────────────────────

        private void Joints()
        {
            RoadImport.Joints(Map, Settings, out int ends, out int crossings, out double share, out var gaps);
            string reach = Settings.JoinReach.ToString("0.##", CultureInfo.InvariantCulture);
            if (ends > 0 || Answers.Of("ends") != null)
                Settings.JoinEnds = !Said(Ask("ends", null, $"Ends of roads within {reach} m of a road that share no point with it: {ends}. join them, or leave them apart?", "join", new[] { "join", "leave" }), "leave");
            if (crossings > 0 || Answers.Of("crossings") != null)
                Settings.JoinCrossings = Said(Ask("crossings", null, $"Crossings without a common point, not marked as bridge or tunnel: {crossings}. over: they pass over each other; join: they meet." +
                    (share < 0.75 ? $" As they are, {(1 - share) * 100:0} % of the roads hang from nothing." : ""), share < 0.75 ? "join" : "over", new[] { "over", "join" }), "join");
            if (gaps.Count > 0)
            {
                string N(double v, string form) => v.ToString(form, CultureInfo.InvariantCulture);
                double wider = Math.Ceiling(gaps[Math.Min(gaps.Count, 5) - 1].far) + 1;
                Notes.Add($"Ends that stop short of another road, within {N(Math.Max(RoadImport.GapReach, Settings.JoinReach), "0.##")} m, and are left apart: {gaps.Count}. The nearest: " +
                          string.Join("; ", gaps.Take(5).Select(g => $"{N(Math.Ceiling(g.far * 10) / 10, "0.#")} m at {N(g.at.Lat, "0.#####")}, {N(g.at.Lon, "0.#####")}")) +
                          (wider > Settings.JoinReach ? $". If they are gaps of the drawing, joinReach={N(wider, "0")} joins {(gaps.Count > 5 ? "these" : "them")}." : "."));
            }
            bool Said(RoadQuestion q, string what) => Convert.ToString(q.Now, CultureInfo.InvariantCulture) == what;
        }
    }
}
