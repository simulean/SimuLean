using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SimuLean;
using SimuLean.Gis;
using SimuLean.Optimization;
using SimuLean.Serialization;

// An import that looks first and asks, roads that share no point, and the downloads.
static partial class Program
{
    static void SurveyTests()
    {
        Run("A map of OpenStreetMap only asks for the speeds to assume", TestAsksSpeeds);
        Run("A layer with names of its own: every question, its proposal, and none left once answered", TestOwnLayer);
        Run("Classes answered with a speed, no, a class like another, the rest at once; names a factor path can hold", TestClassAnswers);
        Run("Directions: values nobody explained, initials, no property at all", TestDirections);
        Run("Yes and no as other programs write them; a limit of 0 is none; miles", TestValues);
        Run("Two files with names of their own", TestTwoFiles);
        Run("Names of the places", TestPlaceNames);
        Run("Ends that touch nothing are joined within reach, by hand", TestEnds);
        Run("Crossings: over by default, joined when asked, never a bridge nor a motorway", TestCrossings);
        Run("What is proposed for crossings follows from what hangs loose", TestCrossingProposal);
        Run("Answers: kept as JSON, wrong ones say why, those of another file are asked again", TestAnswers);
        Run("A layer as a GIS program writes it", TestGisLayer);
        Run("Twenty thousand pieces looked at and joined", TestJointsSize);
        Run("The area of a download: corners, points and links", TestArea);
        Run("The question to a server, and what is not asked", TestQuery);
        Run("Downloads from a server: whole, in pages, busy, cut short, not a map, stopped", TestDownload);
        Run("A picture of a map: its size, its kind, the rectangle it covers", TestPictures);
        Run("Buildings: outlines and courtyards, heights said and asked, their shape by hand", TestBuildings);
    }

    static RoadSurvey Look(Drawn d, string answers = "") => RoadSurvey.Of(GeoFiles.Parse(d.Json), RoadAnswers.Parse(answers));
    static string Asked(RoadSurvey s) => string.Join(" ", s.Open.Select(q => q.Key + (q.Of == null ? "" : ":" + q.Of) + "=" + (q.Proposal == null ? "?" : Convert.ToString(q.Proposal, System.Globalization.CultureInfo.InvariantCulture))));
    static void Asks(RoadSurvey s, string expected, string what) => Check(Asked(s) == expected, what + ": " + Asked(s));

    static void TestAsksSpeeds()
    {
        var d = new Drawn().Road("highway=primary", 0, 0, 1000, 0).Road("highway=primary,maxspeed=50", 1000, 0, 2000, 0).Road("highway=residential,maxspeed=30", 0, 0, 0, 500)
            .Road("highway=footway", 0, 0, 0, -50);
        var s = Look(d);
        Asks(s, "classes:primary=70", "one speed to assume");
        Near(s.Questions[0].Km, 2, "km of the class", 0.001);
        Check(s.Notes.Count == 1 && s.Notes[0].Contains("footway 1"), "what is not for vehicles is said: " + string.Join("; ", s.Notes));
        s = s.Assume();
        Asks(s, "", "agreed");
        var r = RoadImport.Build(s.Map, s.Settings);
        Near(r.Report.AssumedKm["primary"], 1, "assumed on one kilometre", 0.001);
        Check(r.Report.ToString().Contains("was assumed (primary 1 km)"), r.Report.ToString());
        s = Look(d, "{\"classes\":{\"primary\":90}}");
        Asks(s, "", "answered");
        Near(RoadImport.Build(s.Map, s.Settings).Network.Profiles.Find(p => p.Id == "primary").MaxSpeed, 25, "at the speed said", 1e-3);
    }

    static Drawn OwnLayer() => new Drawn()
        .Road("kind=A-road,limit=90,dir=H,ref=1", 0, 0, 3000, 0).Road("kind=A-road,limit=0,dir=B,ref=2", 3000, 0, 6000, 0).Road("kind=Local,limit=50,dir=B,ref=3", 3000, 0, 3000, 2000)
        .Road("kind=Local,limit=50,dir=B,ref=4", 3000, 2000, 0, 0).Road("kind=Farm,dir=B,ref=5", 0, 0, 0, 900).Road("limit=30,dir=B,ref=6", 6000, 0, 6000, 500);

    static void TestOwnLayer()
    {
        var s = Look(OwnLayer());
        Asks(s, "classProperty=? speedProperty=limit oneWayProperty=dir oneWay:H=?", "which property is which; no value is known to be a class");
        Check(s.Questions[0].Text.Contains("kind (") && !s.Questions[0].Text.Contains("limit ("), "candidates: " + s.Questions[0].Text);
        Check(s.Preview(out string problem) == null && problem == null, "no network while something needs an answer");
        s = Look(OwnLayer(), "{\"classProperty\":\"kind\",\"oneWayProperty\":\"dir\"}");
        Asks(s, "speedProperty=limit oneWay:H=? classes:A-road=? classes:Local=? classes:Farm=? classes:(none)=40", "classes and directions");
        s = Look(OwnLayer(), "{\"classProperty\":\"kind\",\"oneWayProperty\":\"dir\",\"oneWay\":{\"H\":\"along\"},\"classes\":{\"A-road\":80,\"Local\":50,\"Farm\":\"no\"}}");
        Asks(s, "speedProperty=limit classes:(none)=40", "what is left has a proposal");
        Check(s.Preview(out problem) != null, "and shows what there would be: " + problem);
        s = s.Assume();
        var r = RoadImport.Build(s.Map, s.Settings);
        Check(r.Network.Profiles.Select(p => p.Id + " " + F(p.MaxSpeed)).SequenceEqual(new[] { "road 11.1111", "A-road 22.2222", "Local 13.8889" })
              || r.Network.Profiles.Select(p => p.Id).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(new[] { "A-road", "Local", "road" }), "classes: " + string.Join(", ", r.Network.Profiles.Select(p => p.Id + " " + F(p.MaxSpeed))));
        Check(r.Network.Tracks.Count(t => !t.Bidirectional) == 1 && r.Report.LeftOutByClass["Farm"] == 1, "one street of one way, the farm roads left out: " + r.Report);
    }

    static void TestClassAnswers()
    {
        var d = new Drawn().Road("highway=Toll. 1", 0, 0, 1000, 0).Road("highway=Toll. 1", 1000, 0, 500, -200, 0, 0).Road("highway=access", 0, 0, 0, 1000).Road("highway=X1", 0, 1000, 1000, 1000).Road("highway=X2", 1000, 1000, 1000, 0)
            .Road("highway=Slip", 0, 0, 1000, 1000).Place("Shop", 500, 20);
        var s = Look(d, "{\"classes\":{\"Toll. 1\":{\"kmh\":120,\"like\":\"motorway\"},\"access\":30,\"Slip\":\"tertiary\",\"(rest)\":60}}");
        Asks(s, "", "all answered");
        var r = RoadImport.Build(s.Map, s.Settings);
        string Of(string id) => F(Math.Round(r.Network.Profiles.Find(p => p.Id == id)?.MaxSpeed * 3.6 ?? -1, 1));
        Check(Of("Toll 1") == "120" && Of("access 2") == "30" && Of("X1") == "60" && Of("X2") == "60" && Of("tertiary") == "50" && Of("access") == "20", "speeds: " + string.Join(", ", r.Network.Profiles.Select(p => p.Id + " " + Of(p.Id))));
        Check(r.Network.Tracks.Where(t => t.Profile == "Toll 1").All(t => !t.Bidirectional), "a motorway's roads are of one way");
        Check(r.Report.Places[0].Value > 100, "and no place is joined to them: " + r.Report.Places[0].Value);
        // the class of one's own is a factor of a study
        var a = Look(new Drawn().Road("highway=A-road", 0, 0, 1000, 0).Place("P", 0, 10).Place("Q", 1000, 10), "{\"classes\":{\"A-road\":36}}");
        var cfg = new SimulationConfig { Network = RoadImport.Build(a.Map, a.Settings).Network };
        var study = new Study(cfg) { Threads = 1, RunTime = 10, Replications = 1 }.Factor("network:A-road.speedFactor", "1", "0.5").Metric("made", "Sink.input");
        Check(!study.Check().Errors.Any(e => e.Contains("A-road")), "a factor of a study: " + string.Join("; ", study.Check().Errors));
    }

    static void TestDirections()
    {
        string Tracks(string answers, params string[] values)
        {
            // each value on a road of its own, with a way round it
            var d = new Drawn();
            for (int i = 0; i < values.Length; i++)
                d.Road("highway=primary,maxspeed=50,oneway=" + values[i], 0, 1000 * i, 1000, 1000 * i).Road("highway=primary,maxspeed=50", 0, 1000 * i, 500, 1000 * i + 400, 1000, 1000 * i)
                 .Road("highway=primary,maxspeed=50", 0, 1000 * i, 0, 1000 * i + 1000).Road("highway=primary,maxspeed=50", 1000, 1000 * i, 1000, 1000 * i + 1000);
            var s = Look(d, answers);
            if (s.Open.Any()) return Asked(s);
            s.Settings.Origin = Drawn.Ground.Origin;
            var tracks = RoadImport.Build(s.Map, s.Settings).Network;
            double X(string id) => tracks.Nodes.Find(n => n.Id == id).X;
            double Z(string id) => tracks.Nodes.Find(n => n.Id == id).Z;
            return string.Join(" ", Enumerable.Range(0, values.Length).Select(i => tracks.Tracks.Where(t => Math.Abs(Z(t.From) - 10 * i) < 0.01 && Math.Abs(Z(t.To) - 10 * i) < 0.01 && t.Length < 1010)
                                                                                      .Select(t => t.Bidirectional ? "both" : X(t.From) < X(t.To) ? "along" : "against").FirstOrDefault()));
        }
        Check(Tracks("", "yes", "-1", "no", "True") == "along against both along", "known values: " + Tracks("", "yes", "-1", "no", "True"));
        Check(Tracks("", "F", "T", "B") == "along against both", "from, to and both: " + Tracks("", "F", "T", "B"));
        Check(Tracks("", "F", "T") == "oneWay:F=? oneWay:T=?", "without both, they may be false and true: " + Tracks("", "F", "T"));
        Check(Tracks("{\"oneWay\":{\"F\":\"both\",\"T\":\"along\"}}", "F", "T") == "both along", "as answered: " + Tracks("{\"oneWay\":{\"F\":\"both\",\"T\":\"along\"}}", "F", "T"));
        Check(Tracks("", "H", "yes") == "oneWay:H=both", "an odd value of OpenStreetMap has a proposal: " + Tracks("", "H", "yes"));
        Asks(Look(new Drawn().Road("highway=primary,maxspeed=50", 0, 0, 1000, 0).Road("highway=emergency_bay,maxspeed=50", 0, 0, 0, 9)), "classes:emergency_bay=no", "and an odd class of road");
        // a property is proposed by its name: also one filled in on the one-way roads only, not one whose name begins alike
        string Proposed(string on, string off) => (string)Look(new Drawn().Road("kind=primary,limit=50" + on, 0, 0, 1000, 0).Road("kind=primary,limit=60" + off, 1000, 0, 2000, 0)
                                                               .Road("kind=primary,limit=60" + off, 2000, 0, 3000, 0)).Questions.Find(q => q.Key == "oneWayProperty").Proposal;
        foreach (string name in new[] { "one_way", "ONEWAY", "Direction", "dir", "SENS_CIRC" })
            Check(Proposed($",{name}=yes", "") == name && Proposed($",{name}=yes", $",{name}=no") == name, name + " says the direction");
        foreach (string name in new[] { "dirt", "sentier", "direct", "sensor" })
            Check(Proposed($",{name}=yes", $",{name}=no") == "none", name + " does not");
        Check(Look(new Drawn().Road("highway=primary,maxspeed=urban", 0, 0, 1000, 0)).Questions[0].Text.Contains("'urban' is not a number"), "a limit that is not a number is said when asking");
    }

    static void TestValues()
    {
        // a bridge property that says no in every way does not make bridges of the roads
        foreach (string no in new[] { "F", "False", "0", "no", "N" })
            Check(new Drawn().Road("highway=primary,bridge=" + no, 0, 0, 1000, 0).Place("Shop", 500, 10).Import().Report.Places.Count == 1, "bridge=" + no);
        Throws<FormatException>(() => new Drawn().Road("highway=primary,bridge=T", 0, 0, 1000, 0).Place("Shop", 500, 10).Import(), "no road", "a bridge takes no place");
        var s = Look(new Drawn().Road("fclass=primary,maxspeed=0", 0, 0, 1000, 0).Road("fclass=primary,maxspeed=50", 1000, 0, 2000, 0), "{\"speedUnit\":\"mph\",\"oneWayProperty\":\"none\"}");
        Asks(s, "classProperty=fclass classes:primary=70", "the property whose values are known classes is proposed, and 0 is no limit");
        s = s.Assume();
        var r = RoadImport.Build(s.Map, s.Settings);
        Near(r.Network.Tracks.Max(t => t.MaxSpeed), 50 * 1.609344 / 3.6, "50 miles per hour", 1e-3);
        Check(r.Report.NotUnderstood.Count == 0, "0 is understood");
    }

    static void TestTwoFiles()
    {
        string folder = Path.Combine(Path.GetTempPath(), "simulean-gis-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string a = Path.Combine(folder, "town.geojson"), b = Path.Combine(folder, "estate.geojson");
            File.WriteAllText(a, new Drawn().Road("highway=primary,maxspeed=50", 0, 0, 1000, 0).Json);
            File.WriteAllText(b, new Drawn().Road("type=Yard road", 1000, 0, 1000, 500).Road("type=Yard road", 1000, 500, 1500, 500).Place("Gate", 1500, 510).Json);
            GeoMap Map() => GeoFiles.Read(a).Add(GeoFiles.Read(b));
            var s = RoadSurvey.Of(Map());
            Asks(s, "classProperty:estate.geojson=?", "only the file that lacks it is asked");
            s = RoadSurvey.Of(Map(), RoadAnswers.Parse("{\"classProperty\":{\"estate.geojson\":\"type\"},\"classes\":{\"Yard road\":20}}"));
            Asks(s, "", "answered");
            Asks(RoadSurvey.Of(Map(), RoadAnswers.Parse("{\"classProperty\":\"type\",\"classes\":{\"Yard road\":20}}")), "", "or said of both, which holds where there is such a property");
            Asks(RoadSurvey.Of(GeoFiles.Read(b), RoadAnswers.Parse("{\"classProperty\":{\"estate.geojson\":\"type\"},\"classes\":{\"Yard road\":20}}")), "", "and what was said of a file holds when it comes alone");
            var r = RoadImport.Build(s.Map, s.Settings);
            Check(r.Network.Profiles.Select(p => p.Id).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(new[] { "Yard road", "access", "primary" }) && r.Report.RoadsKept == 3, "one network of the two: " + r.Report);
        }
        finally { Directory.Delete(folder, true); }
    }

    static void TestPlaceNames()
    {
        string Point(string properties, double lon) => $"{{\"type\":\"Feature\",\"properties\":{{{properties}}},\"geometry\":{{\"type\":\"Point\",\"coordinates\":[{F(lon)},43.5]}}}}";
        string file = "{\"type\":\"FeatureCollection\",\"features\":[" + Point("\"fid\":1,\"code\":\"0A1B2C3D\",\"customer\":\"NORTH\"", -8.2) + "," + Point("\"fid\":2,\"code\":\"0A1B2C3E\",\"customer\":\"SOUTH\"", -8.19)
                      + ",{\"type\":\"Feature\",\"properties\":{\"highway\":\"primary\",\"maxspeed\":50},\"geometry\":{\"type\":\"LineString\",\"coordinates\":[[-8.2,43.5],[-8.19,43.5]]}}]}";
        var s = RoadSurvey.Of(GeoFiles.Parse(file));
        Asks(s, "nameProperty=customer", "neither a number nor a code");
        s = s.Assume();
        Check(RoadImport.Build(s.Map, s.Settings).Report.Places.Select(p => p.Key).SequenceEqual(new[] { "NORTH", "SOUTH" }), "named");
        s = RoadSurvey.Of(GeoFiles.Parse(file), RoadAnswers.Parse("{\"nameProperty\":\"none\"}"));
        Check(!s.Open.Any() && RoadImport.Build(s.Map, s.Settings).Report.Places[0].Key == "Place 1", "or numbered");
        // two of one name, and names nobody wants
        file = file.Replace("\"customer\":\"NORTH\"", "\"name\":\"Shop\"").Replace("\"customer\":\"SOUTH\"", "\"name\":\"Shop\"");
        s = RoadSurvey.Of(GeoFiles.Parse(file)).Assume();
        Check(RoadImport.Build(s.Map, s.Settings).Report.Places.Select(p => p.Key).SequenceEqual(new[] { "Shop", "Shop 2" }), "of one name");
        s = RoadSurvey.Of(GeoFiles.Parse(file), RoadAnswers.Parse("{\"nameProperty\":\"none\"}"));
        Check(RoadImport.Build(s.Map, s.Settings).Report.Places.Select(p => p.Key).SequenceEqual(new[] { "Place 1", "Place 2" }), "numbered though they have a name");
    }

    static void TestEnds()
    {
        // a loop of 1200 m that ends 0.3 m from its own middle, and one that ends 0.4 m from where it began
        foreach (var (loop, far) in new[] { (new Drawn().Road("highway=primary,maxspeed=50", 0, 0, 200, 0, 400, 0, 400, 400, 200, 400, 200, 0.3), 200.3), (new Drawn().Road("highway=primary,maxspeed=50", 0, 0, 300, 0, 300, 300, 0, 300, 0, 0.4), 0.0) })
        {
            loop.Place("P", 0, 0).Place("Q", far > 0 ? 200 : 0, far > 0 ? 200 : 300);
            var self = Look(loop);
            Asks(self, "ends=join", "within 1 m of a road that share no point with it: 1");
            self = self.Assume();
            Near(Way(RoadImport.Build(self.Map, self.Settings), "P", "Q"), far > 0 ? 200 + 199.7 : 300, "a road that meets itself", 0.6);
        }
        // a road that ends under a bridge, at a point of it: not joined; one that ends where the bridge does, joined
        var under = new Drawn().Road("highway=primary,maxspeed=50,bridge=yes", 0, 0, 500, 0, 1000, 0).Road("highway=primary,maxspeed=50", 0, 0, 0, -500, 500, -500, 500, -0.3).Road("highway=primary,maxspeed=50", 1000.4, 0, 1500, 0);
        var kept = Look(under).Assume();
        Check(RoadImport.Build(kept.Map, kept.Settings).Report.EndsJoined == 1, "a bridge is met at its ends");
        // a street that ends 0.6 m from the middle of a road, another 0.5 m from its end, a third 3 m away
        var d = new Drawn().Road("highway=primary,maxspeed=50", 0, 0, 1000, 0).Road("highway=primary,maxspeed=50", 400, 0.6, 400, 300).Road("highway=primary,maxspeed=50", 1000.5, 0, 1500, 0)
            .Road("highway=primary,maxspeed=50", 700, 3, 700, 200).Place("P", 0, 5).Place("Q", 400, 300).Place("R", 1500, 5);
        var s = Look(d);
        Asks(s, "ends=join", "two ends");
        Check(s.Notes.Exists(n => n.Contains("left apart: 1. The nearest: ") && n.Contains("joinReach=4 joins them")), "the one 3 m away is told, and what would join it: " + string.Join("; ", s.Notes));
        Check(!Look(d, "{\"joinReach\":4}").Notes.Exists(n => n.Contains("left apart")), "within reach: no gap");
        Check(!Look(new Drawn().Road("highway=primary,maxspeed=50", 0, 0, 1000, 0).Road("highway=primary,maxspeed=50", 400, 0, 410, 12)).Notes.Exists(n => n.Contains("left apart")), "a short branch of the road is no gap");
        Check(s.Questions[0].Text.Contains("point with it: 2."), s.Questions[0].Text);
        s = s.Assume();
        var r = RoadImport.Build(s.Map, s.Settings);
        Check(r.Report.EndsJoined == 2 && r.Report.CrossingsJoined == 0, r.Report.ToString());
        Near(Way(r, "P", "Q"), 5 + 400 + 299.4, "to the street", 0.5);
        Check(r.Report.ToString().Contains("driven at 20 km/h"), "the way to a place: " + r.Report);
        Near(Way(r, "P", "R"), 5 + 1000 + 500 + 5, "to the road's end", 1.1);
        Near(r.Report.KilometresCutOff, 0.197, "the one 3 m away hangs loose", 0.001);
        s = Look(d, "{\"ends\":\"leave\"}");
        Check(!s.Open.Any() && !s.Settings.JoinEnds, "or left");
        // ends that meet one another, three within reach, and the same twice
        d = new Drawn().Road("highway=primary,maxspeed=50", 0, 0, 500, 0).Road("highway=primary,maxspeed=50", 500.4, 0.3, 900, 0).Road("highway=primary,maxspeed=50", 500.2, -0.4, 500, -400);
        string Net1() { var x = Look(d).Assume(); var n = RoadImport.Build(x.Map, x.Settings); return n.Report.EndsJoined + " " + n.Network.Nodes.Count + " " + F(n.Report.KilometresCutOff) + " " + string.Join(",", n.Network.Tracks.Select(t => t.From + ">" + t.To)); }
        Check(Net1().StartsWith("2 4 0 ") && Net1() == Net1(), "three ends are one junction: " + Net1());
    }

    static void TestCrossings()
    {
        // one line that crosses itself, between its points and at one of them
        foreach (double y in new[] { 200.0, 300.0 })
        {
            var knot = new Drawn().Road("highway=primary,maxspeed=50", 0, 0, 0, 300, 0, 500, 700, 500, 700, y, -200, y).Place("A", 0, 0).Place("B", -200, y);
            Near(Way(RoadImport.Build(GeoFiles.Parse(knot.Json)), "A", "B"), 500 + 700 + (500 - y) + 900, "as it is drawn", 0.5);
            Near(Way(RoadImport.Build(GeoFiles.Parse(knot.Json), new RoadImportSettings { JoinCrossings = true }), "A", "B"), y + 200, "joined where it crosses itself", 0.5);
            RoadImport.Joints(GeoFiles.Parse(knot.Json), new RoadImportSettings(), out _, out int own, out _, out _);
            Check(own == 1, $"counted: {own}");
        }
        Drawn Cross(string a, string b) => new Drawn().Road(a, -500, 0, 500, 0).Road(b, 0, -300, 0, 300).Road("highway=primary,maxspeed=50", 500, 0, 0, 300);
        const string road = "highway=primary,maxspeed=50";
        var s = Look(Cross(road, road));
        Asks(s, "crossings=over", "one crossing, and all of it hangs together");
        var over = RoadImport.Build(s.Map, s.Settings);
        s = Look(Cross(road, road), "{\"crossings\":\"join\"}");
        var joined = RoadImport.Build(s.Map, s.Settings);
        Check(over.Report.CrossingsJoined == 0 && joined.Report.CrossingsJoined == 1 && joined.Network.Nodes.Count == over.Network.Nodes.Count + 1, $"{over.Network.Nodes.Count} and {joined.Network.Nodes.Count} nodes");
        Near(joined.Network.Tracks.Sum(t => t.Length), over.Network.Tracks.Sum(t => t.Length), "no metre more", 0.1);
        var at = joined.Network.Nodes.Find(n => Math.Abs(n.X) < 0.01 && Math.Abs(n.Z) < 0.01);
        Check(at != null && joined.Network.Tracks.Count(t => t.From == at.Id || t.To == at.Id) == 4, "four roads meet where they cross");
        Asks(Look(Cross(road + ",bridge=yes", road)), "", "a bridge is over the other");
        Asks(Look(Cross("highway=motorway,maxspeed=100,oneway=no", road)), "", "nobody turns off a motorway where another road crosses it");
        // one passes through a point of the other: that point is the crossing
        s = Look(new Drawn().Road(road, -500, 0, 0, 0, 500, 0).Road(road, 0, -300, 0, 300), "{\"crossings\":\"join\"}");
        var r = RoadImport.Build(s.Map, s.Settings);
        Check(r.Report.CrossingsJoined == 1 && r.Network.Tracks.Count == 4 && r.Report.KilometresCutOff == 0, "through a point: " + r.Report);
        // two crossings on one stretch, and one-way streets keep their direction
        s = Look(new Drawn().Road(road + ",oneway=yes", 0, 0, 1000, 0).Road(road, 300, -100, 300, 100).Road(road, 700, -100, 700, 100).Road(road, 0, 0, 300, 100, 700, 100, 1000, 0), "{\"crossings\":\"join\"}");
        r = RoadImport.Build(s.Map, s.Settings);
        Check(r.Report.CrossingsJoined == 2 && r.Network.Tracks.Count(t => !t.Bidirectional) == 3, "two on one street: " + r.Report);
    }

    static void TestCrossingProposal()
    {
        // a grid of whole streets, each drawn from end to end
        var d = new Drawn();
        for (int i = 0; i < 6; i++) d.Road("highway=residential,maxspeed=30", -50, 100 * i, 600, 100 * i).Road("highway=residential,maxspeed=30", 100 * i, -50, 100 * i, 600);
        var s = Look(d);
        Asks(s, "crossings=join", "nearly everything hangs loose");
        s = s.Assume();
        var r = RoadImport.Build(s.Map, s.Settings);
        Check(r.Report.CrossingsJoined == 36 && r.Report.KilometresCutOff == 0, r.Report.ToString());
    }

    static void TestAnswers()
    {
        // two spellings are one class; two names that clean to the same are two
        var t = Look(new Drawn().Road("highway=Local", 0, 0, 1000, 0).Road("highway=LOCAL", 1000, 0, 1000, 500).Road("highway=A.1", 0, 0, 0, 500).Road("highway=A 1", 0, 500, 1000, 500), "{\"classes\":{\"Local\":50,\"A.1\":60,\"A 1\":80}}");
        Asks(t, "", "spellings");
        var net = RoadImport.Build(t.Map, t.Settings).Network;
        Check(net.Profiles.Select(p => p.Id + "=" + F(Math.Round(p.MaxSpeed * 3.6))).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(new[] { "A 1 2=60", "A 1=80", "Local=50" })
              || net.Profiles.Select(p => F(Math.Round(p.MaxSpeed * 3.6))).OrderBy(x => x, StringComparer.Ordinal).SequenceEqual(new[] { "50", "60", "80" }), "classes: " + string.Join(", ", net.Profiles.Select(p => p.Id + "=" + F(p.MaxSpeed * 3.6))));
        // what a source says of its file, what the person said before, and what is kept
        var known = RoadAnswers.Parse("{\"classProperty\":\"kind\"}");
        known.AddOfSource("b.osm", new Dictionary<string, object> { ["classProperty"] = "frc", ["tag"] = "shop" });
        Check((string)known.Of("classProperty", "a.geojson") == "kind" && (string)known.Of("classProperty", "b.osm") == "frc" && (string)known.Of("tag", "b.osm") == "shop" && known.Of("tag", "a.geojson") == null, known.ToJson());
        var kept = RoadAnswers.Parse("{\"classProperty\":\"kind\"}").OfEach(new[] { "a.geojson" });
        kept.AddOfSource("a.geojson", new Dictionary<string, object> { ["classProperty"] = "frc" });
        Check((string)kept.Of("classProperty", "a.geojson") == "kind" && (string)kept.Of("classProperty", "a2.geojson") == "kind", "the person's answer goes first, also for a renamed file: " + kept.ToJson());
        Throws<FormatException>(() => RoadAnswers.Parse("{\"scale\":{\"a\":1}}"), "one answer", "a map of a single answer");
        // a class of the settings goes before what is usually not for vehicles
        Check(new Drawn().Road("highway=track", 0, 0, 1000, 0).Import(x => x.Classes.Add(new RoadClass("track", 15))).Report.RoadsKept == 1, "a class of one's own called track");
        var a = RoadAnswers.Parse("{\"classProperty\":\"kind\",\"classes\":{\"A\":90}}").With(RoadAnswers.Parse("{\"classes\":{\"B\":\"no\"},\"scale\":250}"));
        Check(a.ToJson() == RoadAnswers.Parse(a.ToJson()).ToJson() && a.Of("classes", "A") != null && a.Of("classes", "b") != null, a.ToJson());
        Near(RoadSurvey.Of(GeoFiles.Parse(OwnLayer().Json), a).Settings.Scale, 250, "the drawing too", 0);
        Throws<FormatException>(() => RoadAnswers.Parse("{\"clases\":{\"A\":90}}"), "classes", "a key misspelt");
        Throws<FormatException>(() => RoadAnswers.Parse("{\"classes\":90}"), "per value", "one for all");
        Throws<FormatException>(() => RoadAnswers.Parse("[1]"), "object", "not an object");
        Throws<FormatException>(() => Look(new Drawn().Road("highway=A", 0, 0, 9, 0), "{\"classes\":{\"A\":\"fast\"}}"), "motorway", "a class like none");
        Throws<FormatException>(() => Look(new Drawn().Road("highway=A", 0, 0, 9, 0), "{\"classes\":{\"A\":-5}}"), "0 (no limit)", "a speed below 0");
        Throws<FormatException>(() => Look(new Drawn().Road("highway=primary,oneway=H", 0, 0, 9, 0), "{\"oneWay\":{\"H\":\"left\"}}"), "along", "a direction there is not");
        var s = Look(OwnLayer(), "{\"classProperty\":\"category\"}");
        Check(s.Questions[0].Open && s.Questions[0].Text.Contains("'category'"), "a property that is not in the file is asked again: " + s.Questions[0].Text);
        s = Look(new Drawn().Road("highway=primary", 0, 0, 900, 0), "{\"classes\":{\"primry\":90}}");
        Check(s.Open.Count() == 1 && s.Notes.Any(n => n.Contains("primry")), "a class misspelt is said");
    }

    static void TestGisLayer()
    {
        string Line(string properties, string coordinates) => "{\"type\":\"Feature\",\"properties\":{" + properties + "},\"geometry\":{\"type\":\"MultiLineString\",\"coordinates\":[" + coordinates + "]}}";
        string file = "{\"type\":\"FeatureCollection\",\"name\":\"roads\",\"crs\":{\"type\":\"name\",\"properties\":{\"name\":\"urn:ogc:def:crs:EPSG::4258\"}},\"features\":["
                      + Line("\"fid\":1,\"TYPE\":\"Main\",\"NAME\":null,\"SPEED\":90.0", "[[-8.2,43.5],[-8.19,43.5]]") + "," + Line("\"fid\":2,\"TYPE\":\"Minor\",\"NAME\":\"High St\",\"SPEED\":null", "[[-8.19,43.5],[-8.19,43.51]]")
                      + ",{\"type\":\"Feature\",\"properties\":{},\"geometry\":{\"type\":\"MultiPoint\",\"coordinates\":[[-8.2,43.5001]]}},{\"type\":\"Feature\",\"properties\":{},\"geometry\":{\"type\":\"Polygon\",\"coordinates\":[]}}]}";
        var s = RoadSurvey.Of(GeoFiles.Parse(file));
        Check(s.Open.Select(q => q.Key).SequenceEqual(new[] { "classProperty", "speedProperty", "oneWayProperty" }) && (string)s.Questions[1].Proposal == "SPEED", Asked(s));
        Check(s.Map.Places.Count == 1 && s.Notes.Any(n => n.Contains("type Polygon, 1")), "a point of many is a place; an area is said: " + string.Join("; ", s.Notes));
        s = RoadSurvey.Of(GeoFiles.Parse(file), RoadAnswers.Parse("{\"classProperty\":\"TYPE\",\"classes\":{\"Main\":80,\"Minor\":40}}")).Assume();
        var r = RoadImport.Build(s.Map, s.Settings);
        Check(!s.Open.Any() && Math.Abs(r.Network.Tracks.Where(t => t.Profile == "Main").Max(t => t.MaxSpeed) - 25) < 1e-9 && r.Report.ClassSpeed == 1, r.Report.ToString());
    }

    static void TestJointsSize()
    {
        // three thousand lines over oceans: the squares they pass stay few
        var random = new Random(3);
        string Any() => $"[{F(random.NextDouble() * 300 - 150)},{F(random.NextDouble() * 120 - 60)}]";
        var oceans = GeoFiles.Parse(Collection(Enumerable.Range(0, 1000).Select(_ => Feature("LineString", $"[{Any()},{Any()}]")).ToArray()));
        var time = System.Diagnostics.Stopwatch.StartNew();
        RoadImport.Joints(oceans, new RoadImportSettings(), out _, out int over, out _, out _);
        // some seconds alone; the limit leaves room for a small machine that runs other suites at the same time
        Console.WriteLine($"    oceans: {over} crossings in {time.Elapsed.TotalSeconds:0.0} s");
        Check(over > 1000 && time.Elapsed.TotalSeconds < 60, $"{over} crossings in {time.Elapsed.TotalSeconds:0.0} s");
        var d = new Drawn();
        for (int i = 0; i < 100; i++) { d.Road("highway=residential", Enumerable.Range(0, 202).Select(k => k % 2 == 0 ? 60.0 * k : 100.0 * i).ToArray()); d.Road("highway=residential", Enumerable.Range(0, 202).Select(k => k % 2 == 1 ? 60.0 * k : 100.0 * i + 37).ToArray()); }
        var map = GeoFiles.Parse(d.Json);
        var watch = Stopwatch.StartNew();
        var s = RoadSurvey.Of(map);
        double look = watch.Elapsed.TotalSeconds;
        s = s.Assume();
        watch.Restart();
        var r = RoadImport.Build(s.Map, s.Settings);
        Console.WriteLine($"    {map.Roads.Sum(x => x.Points.Count - 1)} pieces: looked at in {look:0.00} s, {r.Report.CrossingsJoined} crossings joined in {watch.Elapsed.TotalSeconds:0.00} s");
        Check(r.Report.CrossingsJoined > 9000 && look < 5 && watch.Elapsed.TotalSeconds < 10, "in time");
        // the same town and three roads to points that are far away by mistake
        for (int i = 0; i < 3; i++) d.Road("highway=residential", 0, 100 * i, 3e6 + 1e5 * i, 2e6);
        map = GeoFiles.Parse(d.Json);
        watch.Restart();
        RoadSurvey.Of(map);
        Check(watch.Elapsed.TotalSeconds < 10, $"with points far away: {watch.Elapsed.TotalSeconds:0.0} s");
    }

    // ── downloads ────────────────────────────────────────────────────────────

    static void TestArea()
    {
        foreach (string t in new[] { "43.48,-8.23", " 43.48 , -8.23 ", "https://www.openstreetmap.org/#map=13/43.48/-8.23", "https://maps.example.com/@43.48,-8.23,13z" })
        {
            var a = GeoArea.Parse(t, 5);
            Near(a.SquareKm, 100, "10 by 10 km: " + t, 0.2);
            Near((a.South + a.North) / 2, 43.48, "its latitude", 1e-6);
            Near((a.West + a.East) / 2, -8.23, "its longitude", 1e-6);
        }
        Check(GeoArea.Parse("-8.3,43.4,-8.1,43.6", 0).ToString() == "-8.3,43.4,-8.1,43.6", "corners");
        foreach (string t in new[] { "Paris", "", "95,10", "-8.1,43.4,-8.3,43.6", "1,2,3" }) Throws<FormatException>(() => GeoArea.Parse(t, 5), "", "area '" + t + "'");
        Throws<FormatException>(() => GeoArea.Parse("43,-8", 0), "km", "no distance");
        Throws<FormatException>(() => new RoadRequest { Area = GeoArea.Parse("43,-8", 40), Streets = true }.Check(), "2500", "too large with streets");
        new RoadRequest { Area = GeoArea.Parse("43,-8", 40) }.Check();
    }

    static void TestQuery()
    {
        var q = new RoadRequest { Area = GeoArea.Parse("-8.3,43.4,-8.1,43.6", 0), PlaceTag = "shop=supermarket" };
        Check(q.Query() == "[out:xml][timeout:90][bbox:43.4,-8.3,43.6,-8.1];(way[\"highway\"~\"^(motorway|trunk|primary|secondary|tertiary|motorway_link|trunk_link|primary_link|secondary_link|tertiary_link)$\"];nwr[\"shop\"=\"supermarket\"];);(._;>;);out body;", q.Query());
        q.Streets = true;
        Check(q.Query().Contains("|residential|") && !q.Query().Contains("footway"), "streets");
        q.PlaceTag = "a\"];node;(";
        Throws<FormatException>(q.Check, "key=value", "a tag that would be a query");
        Check(RoadSource.Known().All(s => s.Problem() == null), "the sources described are well described");
        Check(new RoadSource { Name = "x", Url = "file:///c/x" }.Problem() != null && new RoadSource { Name = "x", Url = "https://a.b/items", Kind = RoadSource.Way.GeoJson }.Problem() != null, "an address that is none, one without the rectangle");
    }

    // A PNG that says its size and its end, and nothing else.
    static byte[] Png(int width, int height)
        => new byte[] { 0x89, 0x50, 0x4E, 0x47, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82, 0, 0, (byte)(width >> 8), (byte)width, 0, 0, (byte)(height >> 8), (byte)height, 8, 2, 0, 0, 0, 0, 0, 0, 0,
                        0, 0, 0, 0, 73, 69, 78, 68, 0xAE, 0x42, 0x60, 0x82 };

    static void TestBuildings()
    {
        var ground = new GeoProjection(new GeoPoint(-8.2, 43.5));
        List<GeoPoint> Ring(params double[] xy) => Enumerable.Range(0, xy.Length / 2).Select(i => ground.ToGeo(xy[2 * i], xy[2 * i + 1])).ToList();

        // the volume a closed shape holds (its faces turned out), the ground under its roofs, and every normal where its face looks
        (double volume, double roof) Measure(BuildingShape s)
        {
            double volume = 0, roof = 0;
            double[] P(int i) => new double[] { s.Points[3 * i], s.Points[3 * i + 1], s.Points[3 * i + 2] };
            foreach (var part in new[] { s.Walls, s.Roofs })
                for (int i = 0; i < part.Count; i += 3)
                {
                    double[] a = P(part[i]), b = P(part[i + 1]), c = P(part[i + 2]);
                    double[] u = { b[0] - a[0], b[1] - a[1], b[2] - a[2] }, v = { c[0] - a[0], c[1] - a[1], c[2] - a[2] };
                    double[] n = { u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0] };
                    volume += (a[0] * n[0] + a[1] * n[1] + a[2] * n[2]) / 6;
                    int k = 3 * part[i];
                    if (n[0] * s.Normals[k] + n[1] * s.Normals[k + 1] + n[2] * s.Normals[k + 2] <= 0) volume = double.NaN;
                    if (part == s.Roofs && n[1] > 0) roof += n[1] / 2;
                }
            return (volume, roof);
        }
        GeoBuilding B(double h, params List<GeoPoint>[] rings) => new GeoBuilding { Rings = rings.ToList(), Height = h };
        void Shape(string what, GeoBuilding b, double area)
        {
            var s = BuildingShape.Of(new[] { b }, ground);
            var (volume, roof) = Measure(s);
            // (a shape without its floor lacks nothing: the ground is at height 0)
            Check(s.Drawn == 1 && Math.Abs(roof - area) < 0.02 * Math.Sqrt(area) && Math.Abs(volume - area * (b.Height - b.Base)) < 0.2 * b.Height, $"{what}: roof {roof:0.00} of {area}, volume {volume:0.0}");
        }
        Shape("a box", B(10, Ring(0, 0, 20, 0, 20, 10, 0, 10)), 200);
        Shape("drawn the other way round, closed", B(10, Ring(0, 0, 0, 10, 20, 10, 20, 0, 0, 0)), 200);
        Shape("an L", B(6, Ring(0, 0, 30, 0, 30, 10, 10, 10, 10, 30, 0, 30)), 500);
        Shape("a comb", B(6, Ring(0, 0, 50, 0, 50, 30, 40, 30, 40, 10, 30, 10, 30, 30, 20, 30, 20, 10, 10, 10, 10, 30, 0, 30)), 1100);
        Shape("a courtyard", B(12, Ring(0, 0, 40, 0, 40, 40, 0, 40), Ring(10, 10, 30, 10, 30, 30, 10, 30)), 1200);
        Shape("three courtyards", B(12, Ring(0, 0, 70, 0, 70, 30, 0, 30), Ring(10, 10, 20, 10, 20, 20, 10, 20), Ring(50, 10, 50, 20, 60, 20, 60, 10), Ring(30, 5, 40, 5, 40, 25, 30, 25)), 1700);
        var raised = B(8, Ring(0, 0, 20, 0, 20, 10, 0, 10)); raised.Base = 5;
        Shape("a roof on nothing", raised, 200);
        var crossed = BuildingShape.Of(new[] { B(5, Ring(0, 0, 20, 20, 20, 0, 0, 20)), B(5, Ring(0, 0, 10, 0, 20, 0)) }, ground);
        Check(crossed.Drawn == 0 && crossed.Wrong == 2, "an outline that crosses itself and one without ground are counted, not drawn");
        // (one with ground: its lobes are of different sizes)
        var odd = BuildingShape.Of(new[] { B(5, Ring(0, 0, 30, 0, 30, 20, 10, -10, 0, 20)) }, ground);
        Check(odd.Drawn == 0 && odd.Wrong == 1, "nor one that crosses itself with ground left");
        // a courtyard on the wall, one twice, one that comes out of the outline: the building is drawn, and they are counted
        void Touching(string what, double area, int filled, params List<GeoPoint>[] rings)
        {
            var s = BuildingShape.Of(new[] { B(9, rings) }, ground);
            Check(s.Drawn == 1 && s.Filled == filled && Math.Abs(Measure(s).roof - area) < 1, $"{what}: roof {Measure(s).roof:0.0} of {area}, {s.Filled} filled");
        }
        var block = Ring(0, 0, 40, 0, 40, 40, 0, 40);
        Touching("a corner on the wall", 1600, 1, block, Ring(20, 20, 40, 20, 20, 30));
        Touching("along the wall", 1600, 1, block, Ring(30, 10, 40, 10, 40, 20, 30, 20));
        Touching("the same twice", 1500, 1, block, Ring(10, 10, 20, 10, 20, 20, 10, 20), Ring(10, 10, 20, 10, 20, 20, 10, 20));
        Touching("out of the outline", 1600, 1, block, Ring(30, 10, 60, 10, 60, 20, 30, 20));
        // two or three courtyards anywhere that touch nothing: all are cut out
        var where = new Random(5);
        for (int t = 0, tried = 0; t < 2000; t++)
        {
            int w = where.Next(8, 31), h = where.Next(8, 21);
            var courts = new List<(int x, int y, int w, int h)>();
            for (int k = where.Next(2, 4); k > 0; k--)
            {
                var c = (x: where.Next(1, w - 2), y: where.Next(1, h - 2), w: where.Next(2, 9), h: where.Next(2, 9));
                if (c.x + c.w < w && c.y + c.h < h && courts.TrueForAll(o => c.x > o.x + o.w || o.x > c.x + c.w || c.y > o.y + o.h || o.y > c.y + c.h)) courts.Add(c);
            }
            if (courts.Count < 2) continue;
            tried++;
            var s = BuildingShape.Of(new[] { B(9, new[] { Ring(0, 0, w, 0, w, h, 0, h) }.Concat(courts.Select(c => Ring(c.x, c.y, c.x + c.w, c.y, c.x + c.w, c.y + c.h, c.x, c.y + c.h))).ToArray()) }, ground);
            double area = w * h - courts.Sum(c => c.w * c.h);
            if (s.Filled != 0 || Math.Abs(Measure(s).roof - area) > 0.2) { Check(false, $"{t}: {w} x {h} with {string.Join(" ", courts)}: roof {Measure(s).roof:0.0} of {area}, {s.Filled} filled"); break; }
            if (t > 1900 && tried > 400) { Check(true, "every one"); break; }
        }
        // round towers of many sides, and stars, turned at random: the ground of each by its corners
        var dice = new Random(7);
        for (int t = 0; t < 200; t++)
        {
            int n = 3 + dice.Next(60);
            double x0 = dice.Next(-9000, 9000), y0 = dice.Next(-9000, 9000), area = 0;
            var xy = Enumerable.Range(0, n).SelectMany(i => { double r = 5 + 30 * dice.NextDouble(), g = 2 * Math.PI * (i + 0.4 * dice.NextDouble()) / n; return new[] { x0 + r * Math.Cos(g), y0 + r * Math.Sin(g) }; }).ToArray();
            for (int i = 0; i < n; i++) { int j = (i + 1) % n; area += ((xy[2 * i] - x0) * (xy[2 * j + 1] - y0) - (xy[2 * j] - x0) * (xy[2 * i + 1] - y0)) / 2; }
            var s = BuildingShape.Of(new[] { B(9, Ring(xy)) }, ground);
            if (s.Drawn != 1 || Math.Abs(Measure(s).roof - area) > 0.01 * area + 0.2) { Check(false, $"star {t}: {n} corners, {Measure(s).roof} of {area}"); break; }
        }

        // an OpenStreetMap file: a house with floors, a hall of a relation in two lines with a courtyard, one cut at the edge, a road
        string Node(int id, double x, double y) { var p = ground.ToGeo(x, y); return FormattableString.Invariant($"<node id=\"{id}\" lat=\"{p.Lat:R}\" lon=\"{p.Lon:R}\"/>"); }
        string Way(int id, string nodes, string tags) => $"<way id=\"{id}\">" + string.Concat(nodes.Split(' ').Select(n => $"<nd ref=\"{n}\"/>")) + tags + "</way>";
        string Tag(string k, string v) => $"<tag k=\"{k}\" v=\"{v}\"/>";
        string osm = "<osm version=\"0.6\">" + Node(1, 0, 0) + Node(2, 10, 0) + Node(3, 10, 10) + Node(4, 0, 10) +
                     Node(11, 100, 0) + Node(12, 160, 0) + Node(13, 160, 40) + Node(14, 100, 40) + Node(15, 120, 10) + Node(16, 140, 10) + Node(17, 140, 30) + Node(18, 120, 30) +
                     Way(1, "1 2 3 4 1", Tag("building", "house") + Tag("building:levels", "2")) + Way(2, "11 12 13", "") + Way(3, "11 14 13", "") + Way(4, "15 16 17 18 15", "") +
                     Way(5, "1 2 99 1", Tag("building", "yes")) + Way(6, "1 11", Tag("highway", "primary")) + Way(7, "15 16 17 18 15", Tag("building", "no")) + Way(8, "15 16 17 18 15", Tag("building", "shed")) +
                     "<relation id=\"1\"><member type=\"way\" ref=\"2\" role=\"outer\"/><member type=\"way\" ref=\"3\" role=\"outer\"/><member type=\"way\" ref=\"4\" role=\"inner\"/>" +
                     Tag("type", "multipolygon") + Tag("building", "industrial") + Tag("height", "12 m") + "</relation></osm>";
        Check(GeoFiles.Parse(osm).Shapes.Count == 0 && GeoFiles.Parse(osm).Roads.Count == 1, "roads as before");
        var shapes = GeoFiles.Parse(osm, shapes: true).Shapes;
        var look = MapBuildings.Of(shapes, new BuildingAnswers());
        Check(look.Buildings.Count == 3 && look.Said == 2 && look.Unsaid.Count == 1 && look.Unsaid["shed"] == 1 && look.Proposal == MapBuildings.Usual, $"found {look.Buildings.Count}, {look.Said} say it");
        Check(look.Buildings.Single(b => b.Kind == "house").Height == 6, "two floors");
        var hall = look.Buildings.Single(b => b.Kind == "industrial");
        Shape("the hall of a relation", hall, 60 * 40 - 20 * 20);
        Check(hall.Height == 12, "12 m");
        look = MapBuildings.Of(shapes, BuildingAnswers.Parse("{\"height\":4,\"heights\":{\"shed\":2.5},\"floor\":3.5}"));
        Check(!look.Open && look.Buildings.Single(b => b.Kind == "shed").Height == 2.5 && look.Buildings.Single(b => b.Kind == "house").Height == 7, "answered by kind; the height of a floor");
        Check(BuildingAnswers.Parse(BuildingAnswers.Parse("{\"height\":4,\"heights\":{\"shed\":2.5}}").ToJson()).Heights["shed"] == 2.5, "kept as text");
        Throws<FormatException>(() => BuildingAnswers.Parse("{\"heigth\":4}"), "height", "a key misspelt");
        Throws<FormatException>(() => BuildingAnswers.Parse("{\"height\":-1}"), "in metres", "no height");

        // a street that is not all alike: about the height said, each the same every time and whoever is beside it; what the data say stays
        var street = Enumerable.Range(0, 400).Select(i => { var g = new GeoShape(); g.Rings.Add(Ring(20 * i, 0, 20 * i + 10, 0, 20 * i + 10, 10)); g.Tags["building"] = "yes"; if (i == 0) g.Tags["height"] = "20"; return g; }).ToList();
        var vary = BuildingAnswers.Parse("{\"height\":12,\"spread\":0.25}");
        var heights = MapBuildings.Of(street, vary).Buildings.Select(b => b.Height).ToList();
        var said12 = heights.Skip(1).ToList();
        Check(heights[0] == 20 && said12.Min() >= 9 && said12.Max() <= 15 && said12.Max() - said12.Min() > 5 && Math.Abs(said12.Average() - 12) < 0.3, $"from {said12.Min()} to {said12.Max()}, {said12.Average():0.00} on average");
        Check(MapBuildings.Of(street.Skip(300), BuildingAnswers.Parse(vary.ToJson())).Buildings.Select(b => b.Height).SequenceEqual(heights.Skip(300)), "each always the same");
        Throws<FormatException>(() => BuildingAnswers.Parse("{\"spread\":25}"), "from 0 to 0.9", "a percentage");

        // the line of a relation tagged as a building too is one building; a relation that lists its parts is none of its own
        string twice = "<osm version=\"0.6\">" + string.Concat(Enumerable.Range(0, 8).Select(i => Node(i + 1, new[] { 0, 40, 40, 0, 10, 20, 20, 10 }[i], new[] { 0, 0, 40, 40, 10, 10, 20, 20 }[i]))) +
            Way(1, "1 2 3 4 1", Tag("building", "yes")) + Way(2, "5 6 7 8 5", "") +
            "<relation id=\"1\"><member type=\"way\" ref=\"1\" role=\"outer\"/><member type=\"way\" ref=\"2\" role=\"inner\"/>" + Tag("type", "multipolygon") + Tag("building", "yes") + "</relation>" +
            "<relation id=\"2\"><member type=\"way\" ref=\"1\" role=\"outline\"/><member type=\"way\" ref=\"2\" role=\"part\"/>" + Tag("type", "building") + Tag("building", "yes") + "</relation></osm>";
        var once = GeoFiles.Parse(twice, shapes: true).Shapes;
        Check(once.Count == 1 && once[0].Rings.Count == 2, $"{once.Count} buildings of one");
        Check(GeoFiles.Parse("{\"type\":\"Feature\",\"properties\":{},\"geometry\":{\"type\":\"Polygon\",\"coordinates\":[[]]}}", shapes: true).Shapes.Count == 0, "an empty outline is none");

        // where: round the places, or in a rectangle
        var near = new BuildingRequest { Points = { ground.ToGeo(-50, 0) }, Metres = 80 };
        Check(MapBuildings.Of(shapes, new BuildingAnswers(), near).Buildings.Count == 1, "round a place");
        var wide = new GeoShape { Tags = { ["building"] = "yes", ["height"] = "9" } };
        wide.Rings.Add(Ring(-400, 100, 400, 100, 400, 150, -400, 150));
        int Found(BuildingRequest q) => MapBuildings.Of(new[] { wide }, new BuildingAnswers(), q).Buildings.Count;
        Check(Found(new BuildingRequest { Points = { ground.ToGeo(0, 0) }, Metres = 120 }) == 1 && Found(new BuildingRequest { Points = { ground.ToGeo(0, 0) }, Metres = 90 }) == 0, "the wall of a long hall is near, its corners are not");
        GeoPoint low = ground.ToGeo(-20, 80), high = ground.ToGeo(20, 200), above = ground.ToGeo(20, 400), over = ground.ToGeo(-20, 160);
        Check(Found(new BuildingRequest { Area = new GeoArea(low.Lon, low.Lat, high.Lon, high.Lat) }) == 1 && Found(new BuildingRequest { Area = new GeoArea(over.Lon, over.Lat, above.Lon, above.Lat) }) == 0, "one that crosses the rectangle");
        var arabic = new GeoShape { Tags = { ["building"] = "yes", ["building:levels"] = "\u0663" } };
        arabic.Rings.Add(Ring(0, 0, 10, 0, 10, 10));
        Check(MapBuildings.Of(new[] { arabic }, new BuildingAnswers()).Said == 0, "digits of another script: not said, not an error");
        Check(near.Query().Contains("way[\"building\"](around:80,43.5,") && near.Query().Contains("relation[\"building\"]"), near.Query());
        Throws<FormatException>(() => new BuildingRequest { Area = GeoArea.Around(new GeoPoint(-8.2, 43.5), 10) }.Check(), "km² of ground", "a whole region");
        Throws<FormatException>(() => new BuildingRequest().Check(), "no place", "nowhere");

        // a layer of a GIS program, with names of its own
        string Poly(string properties, double x) => "{\"type\":\"Feature\",\"properties\":{" + properties + "},\"geometry\":{\"type\":\"MultiPolygon\",\"coordinates\":[[[" +
            string.Join(",", Ring(x, 0, x + 10, 0, x + 10, 10, x, 10, x, 0).Select(p => FormattableString.Invariant($"[{p.Lon:R},{p.Lat:R}]"))) + "]]]}}";
        string layer = "{\"type\":\"FeatureCollection\",\"features\":[" + Poly("\"h_max\":21.5,\"name\":\"A\"", 0) + "," + Poly("\"h_max\":9", 20) + "]}";
        var ofLayer = GeoFiles.Parse(layer, shapes: true);
        look = MapBuildings.Of(ofLayer.Shapes, new BuildingAnswers());
        Check(look.Unsaid["yes"] == 2 && look.Properties.SequenceEqual(new[] { "h_max" }), "what may be the height is said");
        Check(MapBuildings.Of(ofLayer.Shapes, BuildingAnswers.Parse("{\"heightProperty\":\"h_max\"}")).Buildings[0].Height == 21.5, "by its name");
        Throws<FormatException>(() => MapBuildings.Of(ofLayer.Shapes, BuildingAnswers.Parse("{\"heightProperty\":\"h_mx\"}")), "h_max", "a name nobody has");
        Check(GeoFiles.Parse(layer).NotRead["MultiPolygon"] == 2, "an import of roads says it left them");

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var many = BuildingShape.Of(Enumerable.Range(0, MapBuildings.Most).Select(i => B(9, Ring(i, 0, i + 12, 0, i + 12, 8, i + 6, 8, i + 6, 12, i, 12))), ground);
        Console.WriteLine($"    {many.Drawn} buildings, {many.Points.Count / 3} points, in {watch.Elapsed.TotalSeconds:0.00} s");
        Check(many.Drawn == MapBuildings.Most && watch.Elapsed.TotalSeconds < 5, "a whole town in a moment");
    }

    static void TestPictures()
    {
        // square pixels on the ground: a degree of longitude at 43.5 is some 0.73 of one of latitude
        MapPicture.Size(GeoArea.Around(new GeoPoint(-8.2, 43.5), 10), 4096, out int w, out int h);
        Check(w >= 4090 && h >= 4090 && w <= 4096 && h <= 4096, $"a square of ground: {w} x {h}");
        MapPicture.Size(new GeoArea(-8.3, 43.4, -8.1, 43.5), 1000, out w, out h);
        Check(w == 1000 && h > 670 && h < 705, $"a rectangle: {w} x {h}");
        for (int i = 0; i < 50; i++) { MapPicture.Size(new GeoArea(-8.3, 43.4, -8.1, 43.41 + 0.003 * i), 4096, out w, out h); if (w % 4 != 0 || h % 4 != 0 || w > 4096 || h > 4096) Check(false, $"{w} x {h} does not go in fours"); }
        // finer pictures round the places: neighbours share one
        var at = new GeoPoint(-8.2, 43.5);
        var town = new GeoProjection(at);
        var squares = MapPicture.Round(new[] { at, town.ToGeo(300, -300), town.ToGeo(900, 0), town.ToGeo(9000, 0) }, 1);
        Check(squares.Count == 3 && Math.Abs(squares[0].SquareKm - 4) < 0.05, $"{squares.Count} squares");
        Throws<FormatException>(() => MapPicture.Round(Enumerable.Range(0, 20).Select(i => town.ToGeo(5000 * i, 0)), 1), "the most is 12", "too many");
        // rows go down from the centre of the first pixel
        var a = MapPicture.OfWorldFile("0.001\n0\n0\n-0.002\n-8.2995\n43.599\n", 200, 100, "a.pgw");
        Check(a.ToString() == "-8.3,43.4,-8.1,43.6", "a world file: " + a);
        Throws<FormatException>(() => MapPicture.OfWorldFile("5 0 0 -5 560000 4810000", 200, 100, "b.jgw"), "not in degrees", "metres");
        Throws<FormatException>(() => MapPicture.OfWorldFile("0.001 0.0001 0 -0.001 -8 43", 200, 100, "b.jgw"), "turned", "a turned one");
        Throws<FormatException>(() => MapPicture.OfWorldFile("1.8 0 0 -1.8 -179.1 89.1", 200, 100, "b.pgw"), "beyond 85", "the whole world");
        Throws<FormatException>(() => MapPicture.OfWorldFile("hello", 200, 100, "b.jgw"), "not a world file", "a text");

        string folder = Path.Combine(Path.GetTempPath(), "simulean-gis-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string png = Path.Combine(folder, "a.png"), jpg = Path.Combine(folder, "a.jpg");
            File.WriteAllBytes(png, Png(300, 200));
            Check(MapPicture.TrySize(png, out w, out h, out string e) && w == 300 && h == 200 && e == ".png", $"png {w} x {h}");
            Throws<FormatException>(() => MapPicture.AreaOf(png, ""), "Nothing says which rectangle", "no rectangle");
            Check(MapPicture.AreaOf(png, "-8.3,43.4,-8.1,43.6").North == 43.6, "said");
            Throws<FormatException>(() => MapPicture.AreaOf(png, "43.4,-8.3"), "west,south,east,north", "a point is no rectangle");
            File.WriteAllText(Path.Combine(folder, "a.pgw"), "0.001\n0\n0\n-0.001\n-8.2995\n43.5995\n");
            Check(MapPicture.AreaOf(png, "").ToString() == "-8.3,43.4,-8,43.6", "from the file beside it: " + MapPicture.AreaOf(png, ""));
            // a JPEG with a comment before the segment of its size
            var j = new List<byte> { 0xFF, 0xD8, 0xFF, 0xFE, 0, 6, 1, 2, 3, 4, 0xFF, 0xC0, 0, 17, 8, 1, 44, 2, 88, 3, 1, 0x22, 0, 2, 0x11, 1, 3, 0x11, 1, 0xFF, 0xD9 };
            File.WriteAllBytes(jpg, j.ToArray());
            Check(MapPicture.TrySize(jpg, out w, out h, out e) && w == 600 && h == 300 && e == ".jpg", $"jpg {w} x {h}");
            File.WriteAllBytes(jpg, j.Take(29).ToArray());
            Check(!MapPicture.TrySize(jpg, out _, out _, out _), "a JPEG cut short");
        }
        finally { Directory.Delete(folder, true); }
    }

    static void TestDownload()
    {
        // a server of this test, on this computer
        int port;
        var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        probe.Start(); port = ((IPEndPoint)probe.LocalEndpoint).Port; probe.Stop();
        string root = $"http://localhost:{port}/", folder = Path.Combine(Path.GetTempPath(), "simulean-gis-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string osm = "<osm version=\"0.6\"><node id=\"1\" lat=\"43.5\" lon=\"-8.2\"/><node id=\"2\" lat=\"43.5\" lon=\"-8.19\"/><way id=\"9\"><nd ref=\"1\"/><nd ref=\"2\"/><tag k=\"highway\" v=\"primary\"/></way>";
        string page = new Drawn().Road("kind=1", 0, 0, 100, 0).Json;
        string agent = null, asked = null, answer = "";
        var listener = new HttpListener();
        listener.Prefixes.Add(root);
        listener.Start();
        var serve = Task.Run(() =>
        {
            while (true)
            {
                HttpListenerContext c;
                try { c = listener.GetContext(); } catch (Exception) { return; }
                agent = c.Request.Headers["User-Agent"];
                using (var r = new StreamReader(c.Request.InputStream)) asked = r.ReadToEnd();
                string text = "";
                byte[] raw = null;
                switch (c.Request.Url.AbsolutePath)
                {
                    case "/whole": text = osm + "</osm>"; break;
                    case "/remark": text = osm + "<remark> runtime error: Query timed out in \"query\" at line 1 after 91 seconds. </remark></osm>"; break;
                    case "/said": text = answer; break;
                    case "/cut": text = osm; break;
                    case "/empty": text = "<osm version=\"0.6\"></osm>"; break;
                    case "/web": text = "<html><body>Hello</body></html>"; break;
                    case "/busy": c.Response.StatusCode = 429; break;
                    case "/full": c.Response.StatusCode = 502; break;
                    case "/items":
                        string at = c.Request.QueryString["page"] ?? "1";
                        text = at == "3" ? page : page.Substring(0, page.Length - 1) + $",\"links\":[{{\"rel\":\"self\",\"href\":\"x\"}},{{\"rel\":\"next\",\"href\":\"/items?page={int.Parse(at) + 1}\"}}]}}";
                        if (at == "1") asked = c.Request.QueryString["bbox"];
                        break;
                    case "/loop": text = page.Substring(0, page.Length - 1) + ",\"links\":[{\"rel\":\"next\",\"href\":\"/loop\"}]}"; break;
                    case "/away": text = page.Substring(0, page.Length - 1) + ",\"links\":[{\"rel\":\"next\",\"href\":\"http://example.invalid/items\"}]}"; break;
                    case "/moved": c.Response.StatusCode = 307; c.Response.RedirectLocation = "http://example.invalid/whole"; break;
                    case "/part": text = page.Substring(0, page.Length - 1) + ",\"numberMatched\":5000}"; break;
                    case "/limit": text = page.Substring(0, page.Length - 1) + ",\"exceededTransferLimit\":true}"; break;
                    case "/photo": asked = c.Request.Url.Query; raw = Png(1000, 688); break;
                    case "/half": raw = Png(1000, 688).Take(40).ToArray(); break;
                    case "/refused": text = "<ServiceExceptionReport><ServiceException code=\"x\">Layer &lt;photo&gt; is not defined</ServiceException></ServiceExceptionReport>"; break;
                    case "/slow": Thread.Sleep(1500); text = osm + "</osm>"; break;
                }
                byte[] b = raw ?? Encoding.UTF8.GetBytes(text);
                try { c.Response.OutputStream.Write(b, 0, b.Length); c.Response.Close(); } catch (Exception) { }
            }
        });
        try
        {
            var ask = new RoadRequest { Area = GeoArea.Parse("-8.3,43.4,-8.1,43.6", 0) };
            string to = Path.Combine(folder, "a.osm");
            RoadSource Server(string path) => new RoadSource { Name = "Test", Url = root + path };
            RoadSource Service(string path) => new RoadSource { Name = "Test", Kind = RoadSource.Way.GeoJson, Url = root + path + "?bbox={west},{south},{east},{north}" };
            long bytes = 0;
            var map = RoadDownload.Save(Server("whole"), ask, to, "SimuLean/test", default, n => bytes = n);
            Check(map.Roads.Count == 1 && File.Exists(to) && bytes == new FileInfo(to).Length, "whole");
            Check(agent == "SimuLean/test" && asked == "data=" + Uri.EscapeDataString(ask.Query()), "it says the program and the question: " + agent + " " + asked);
            string kept = File.ReadAllText(to);
            void Fails(RoadSource s, string why)
            {
                Throws<IOException>(() => RoadDownload.Save(s, ask, to, "SimuLean/test"), why, s.Url);
                Check(File.ReadAllText(to) == kept && Directory.GetFiles(folder, "*.part").Length == 0, "what was there stays, and no half file: " + s.Url);
            }
            Fails(Server("remark"), "timed out in \"query\"");
            Fails(Server("cut"), "cut short");
            Fails(Server("empty"), "no road");
            Fails(Server("web"), "not a map");
            Fails(Server("busy"), "busy (429)");
            Fails(Server("full"), "busy (502)");
            Fails(Server("nothing"), "");
            Fails(Service("loop"), "does not end");
            Fails(Service("away"), "another server");
            Fails(Service("web"), "not JSON");
            Fails(Server("moved"), "has moved to http://example.invalid/whole");
            Fails(Service("part"), "only part");
            Fails(Service("limit"), "only part");
            map = RoadDownload.Save(Service("items"), ask, Path.Combine(folder, "b.geojson"), "SimuLean/test");
            Check(map.Roads.Count == 3 && GeoFiles.Read(Path.Combine(folder, "b.geojson")).Roads.Count == 3, "three pages in one file: " + map.Roads.Count);
            // buildings
            string town = osm + "<way id=\"10\"><nd ref=\"1\"/><nd ref=\"2\"/><nd ref=\"3\"/><nd ref=\"1\"/><tag k=\"building\" v=\"yes\"/></way><node id=\"3\" lat=\"43.51\" lon=\"-8.2\"/></osm>";
            answer = town;
            string built = Path.Combine(folder, "c.osm");
            var round = new BuildingRequest { Points = { new GeoPoint(-8.2, 43.5) } };
            Check(MapBuildings.Save(Server("said"), round, built, "SimuLean/test") == 1 && File.Exists(built) && asked == "data=" + Uri.EscapeDataString(round.Query()), "the buildings round a place: " + asked);
            Throws<IOException>(() => MapBuildings.Save(Server("whole"), round, built, "x"), "no building", "a map without any");
            Throws<IOException>(() => MapBuildings.Save(Server("cut"), round, built, "x"), "cut short", "half an answer");
            Check(File.Exists(built) && Directory.GetFiles(folder, "*.part").Length == 0, "what was there stays");
            Throws<FormatException>(() => MapBuildings.Save(Service("items"), round, built, "x"), "not a server of OpenStreetMap", "another kind of server");

            // pictures
            RoadSource Photo(string path) => new RoadSource { Name = "Test", Kind = RoadSource.Way.Picture, Url = root + path + "?bbox={west},{south},{east},{north}&size={width},{height}" };
            string laid = MapPicture.Save(Photo("photo"), new GeoArea(-8.3, 43.4, -8.1, 43.5), Path.Combine(folder, "map"), "SimuLean/test", default, null, 1000);
            Check(laid.EndsWith("map.png") && File.Exists(laid) && asked.StartsWith("?bbox=-8.3,43.4,-8.1,43.5&size=1000,"), "a picture, with the extension of what it is: " + laid + " " + asked);
            void NoPicture(string path, string why)
            {
                Throws<IOException>(() => MapPicture.Save(Photo(path), ask.Area, Path.Combine(folder, "map"), "SimuLean/test"), why, path);
                Check(File.Exists(laid) && Directory.GetFiles(folder, "*.part").Length == 0, "what was there stays: " + path);
            }
            NoPicture("half", "not a picture");
            NoPicture("refused", "not a picture: Layer <photo> is not defined");
            NoPicture("busy", "busy (429)");
            NoPicture("moved", "has moved");
            Throws<FormatException>(() => MapPicture.Save(Server("whole"), ask.Area, to, "x"), "does not give pictures", "roads for a picture");
            Throws<FormatException>(() => RoadDownload.Save(Photo("photo"), ask, to, "x"), "gives pictures, not roads", "a picture for roads");
            Check(new RoadSource { Name = "x", Url = "https://a.b/?{west}{south}{east}{north}", Kind = RoadSource.Way.Picture }.Problem().Contains("{width}"), "an address without the size");

            using (var stop = new CancellationTokenSource(200))
            {
                bool stopped = false;
                try { RoadDownload.Save(Server("slow"), ask, to, "SimuLean/test", stop.Token); } catch (OperationCanceledException) { stopped = true; }
                Check(stopped && File.ReadAllText(to) == kept, "stopped by the person");
            }
            listener.Stop();
            Fails(Server("whole"), "cannot be reached");
        }
        finally { listener.Close(); Directory.Delete(folder, true); }
    }
}
