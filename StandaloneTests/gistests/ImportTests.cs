using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SimuLean;
using SimuLean.Gis;
using SimuLean.Optimization;
using SimuLean.Resources;
using SimuLean.Serialization;
using SimuLean.Transport;

static partial class Program
{
    static void ImportTests()
    {
        Run("Distances against known lengths of a degree; the drawing is metres east and north", TestGeodesy);
        Run("GeoJSON: lines are roads, points are places, with their properties", TestGeoJson);
        Run("OpenStreetMap: roads by the ids of their points, places by a tag, a road that leaves the extract broken there", TestOsm);
        Run("Files that cannot be used say why", TestBadFiles);
        Run("A bridge is not joined to the road under it; no place on it", TestBridge);
        Run("One-way streets, roundabouts and motorways; what one cannot leave is left out and counted", TestOneWay);
        Run("Classes, speeds and who may enter", TestClasses);
        Run("Places: joined to the nearest road, two on one road, on a point of it, too far, names", TestPlaces);
        Run("Places on a map of many degrees: the nearest road there, at its nearest point; and over the 180° meridian", TestFarFromTheMiddle);
        Run("A place on a road left out: the refusal says so and why, and an import that takes it elsewhere is told", TestPlaceOnARoadLeftOut);
        Run("Places drawn with an outline, at its middle", TestPlacesWithOutline);
        Run("Points left out are named, five at most, and how to take them is said when the tag suits none of their file", TestLeftOutByName);
        Run("An .osm file read without a tag says the shops and amenities it has, and how to ask for them", TestNotAskedFor);
        Run("A place too far from the roads: what to do about it, by how far it is", TestWayOutOfTooFar);
        Run("What another map changed: the places that moved and the kilometres of each class", TestChanges);
        Run("At another scale no place moved, however coarse the drawing; one that did is told", TestMovedAtAnotherScale);
        Run("A place that comes back after the drawing changed its scale did not move: it is told apart", TestPlaceThatComesBack);
        Run("The limits of the classes that change are told", TestLimitsChanged);
        Run("An .osm file in which nothing has the tag says so, and the shops and amenities it has", TestTagNothingHas);
        Run("A tag of all takes the place of those of one file, but of a file that was given none", TestTagOfAll);
        Run("What the files lack is said: roads without points, points missing between others, a point far away", TestLacking);
        Run("Two files with an editor's own ids of points are two sets of points", TestOwnIds);
        Run("The encoding a file says, UTF-8 when it says none, and neither", TestEncodings);
        Run("Simplified: fewer points, the same distances between places, curves within the tolerance", TestSimplified);
        Run("Two roads between the same junctions, and a ring, are told apart", TestSameEnds);
        Run("The same map gives the same network; one road more does not rename the rest", TestSameNames);
        Run("A round of deliveries on an imported map, by hand; the roads a fifth slower in a study", TestDeliveries);
        Run("A map somewhere else than the one before it is told, and one with latitude and longitude exchanged by its name; a corrected one is not", TestElsewhere);
        Run("Twenty thousand pieces of road", TestSize);
    }

    static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    // A map written by hand: points on a grid of metres round (-8.2, 43.5)
    sealed class Drawn
    {
        public static readonly GeoProjection Ground = new GeoProjection(new GeoPoint(-8.2, 43.5));
        readonly List<string> features = new List<string>();

        static string At(double x, double y) { var p = Ground.ToGeo(x, y); return $"[{F(Math.Round(p.Lon, 9))},{F(Math.Round(p.Lat, 9))}]"; }

        public Drawn Road(string tags, params double[] xy)
        {
            var points = Enumerable.Range(0, xy.Length / 2).Select(i => At(xy[2 * i], xy[2 * i + 1]));
            var properties = tags.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(t => t.Split('=')).Select(t => $"\"{t[0].Trim()}\":\"{t[1].Trim()}\"");
            features.Add($"{{\"type\":\"Feature\",\"properties\":{{{string.Join(",", properties)}}},\"geometry\":{{\"type\":\"LineString\",\"coordinates\":[{string.Join(",", points)}]}}}}");
            return this;
        }

        public Drawn Place(string name, double x, double y)
        {
            features.Add($"{{\"type\":\"Feature\",\"properties\":{{\"name\":\"{name}\"}},\"geometry\":{{\"type\":\"Point\",\"coordinates\":{At(x, y)}}}}}");
            return this;
        }

        public string Json => "{\"type\":\"FeatureCollection\",\"features\":[" + string.Join(",", features) + "]}";
        public RoadImportResult Import(Action<RoadImportSettings> set = null)
        {
            var s = new RoadImportSettings { Origin = Ground.Origin };
            set?.Invoke(s);
            return RoadImport.Build(GeoFiles.Parse(Json), s);
        }
    }

    static double Way(RoadImportResult r, string a, string b) => Net(r.Network).GetRoute(a, b)?.Distance ?? double.NaN;

    static void TestGeodesy()
    {
        // the length of a degree of latitude and of longitude on WGS84
        foreach (var (lat, north, east) in new[] { (0.0, 110574.4, 111319.5), (45.0, 111131.7, 78846.8), (60.0, 111412.3, 55800.0) })
        {
            Near(new GeoPoint(5, lat - 0.5).DistanceTo(new GeoPoint(5, lat + 0.5)), north, $"a degree north at {lat}", north * 1e-4);
            Near(new GeoPoint(5, lat).DistanceTo(new GeoPoint(6, lat)), east, $"a degree east at {lat}", east * 1e-4);
        }
        Drawn.Ground.ToMetres(Drawn.Ground.ToGeo(1200, -350), out double x, out double y);
        Near(x, 1200, "there and back, east", 1e-6); Near(y, -350, "there and back, north", 1e-6);
        Near(Drawn.Ground.Origin.DistanceTo(Drawn.Ground.ToGeo(3000, 4000)), 5000, "the drawing against the ground at 5 km", 2.5);
    }

    static void TestGeoJson()
    {
        var map = GeoFiles.Parse("{\"type\":\"FeatureCollection\",\"features\":[" +
            "{\"type\":\"Feature\",\"properties\":{\"highway\":\"primary\",\"maxspeed\":50,\"other\":null},\"geometry\":{\"type\":\"LineString\",\"coordinates\":[[-8,43],[-8.1,43.1,12]]}}," +
            "{\"type\":\"Feature\",\"properties\":{\"tags\":{\"highway\":\"service\"}},\"geometry\":{\"type\":\"MultiLineString\",\"coordinates\":[[[0,0],[1,1]],[[2,2],[3,3],[4,4]]]}}," +
            "{\"type\":\"Feature\",\"properties\":{\"name\":\"Depot\"},\"geometry\":{\"type\":\"Point\",\"coordinates\":[-8,43]}}," +
            "{\"type\":\"Feature\",\"properties\":{},\"geometry\":{\"type\":\"Polygon\",\"coordinates\":[[[0,0],[1,1],[1,0],[0,0]]]}}," +
            "{\"type\":\"Feature\",\"properties\":{},\"geometry\":null}]}");
        Check(map.Roads.Count == 3 && map.Places.Count == 1, $"three lines and a point ({map.Roads.Count}, {map.Places.Count})");
        Check(map.Roads[0].Tags["maxspeed"] == "50" && !map.Roads[0].Tags.ContainsKey("other") && map.Roads[1].Tags["highway"] == "service", "their properties");
        TestGeoJsonPoints(map);
        map = GeoFiles.Parse("{\"type\":\"FeatureCollection\",\"features\":[{\"type\":\"Feature\",\"properties\":{\"highway\":\"crossing\"},\"geometry\":{\"type\":\"Point\",\"coordinates\":[-8,43]}}," +
            "{\"type\":\"Feature\",\"properties\":{\"shop\":\"food\",\"name\":\"S\"},\"geometry\":{\"type\":\"Point\",\"coordinates\":[-8,43]}}]}", "shop");
        Check(map.Places.Count == 1 && map.Places[0].Name == "S" && map.LeftOut.Count == 1, "with a tag, only the points that have it");
    }

    static void TestGeoJsonPoints(GeoMap map)
    {
        Check(map.Roads[0].Points[1].Lat == 43.1 && map.Roads[2].Points.Count == 3 && map.Places[0].Name == "Depot", "their points");
    }

    const string Osm = @"<?xml version='1.0'?><osm version='0.6'>
      <node id='1' lat='43.5000' lon='-8.2000'/> <node id='2' lat='43.5000' lon='-8.1900'/>
      <node id='-3' lat='43.5050' lon='-8.1900'/> <node id='4' lat='43.5050' lon='-8.2000'/>
      <node id='9' lat='43.5001' lon='-8.1950'><tag k='name' v='North shop'/><tag k='shop' v='food'/></node>
      <node id='10' lat='43.5049' lon='-8.1950'><tag k='name' v='Tree'/><tag k='natural' v='tree'/></node>
      <node id='11' lat='43.5060' lon='-8.2000'/> <node id='12' lat='43.5070' lon='-8.2000'/>
      <way id='100'><nd ref='1'/><nd ref='2'/><nd ref='-3'/><tag k='highway' v='primary'/></way>
      <way id='101'><nd ref='-3'/><nd ref='4'/><nd ref='1'/><tag k='highway' v='residential'/></way>
      <way id='102'><nd ref='4'/><nd ref='11'/><nd ref='999'/><nd ref='12'/><tag k='highway' v='service'/></way>
      <relation id='7'><member type='way' ref='100' role=''/><tag k='highway' v='primary'/></relation>
      <way id='103'><nd ref='1'/><nd ref='4'/><tag k='building' v='yes'/></way>
    </osm>";

    static void TestOsm()
    {
        var map = GeoFiles.Parse(Osm, "shop");
        Check(map.Roads.Count == 3 && map.Roads[0].PointIds.SequenceEqual(new[] { "1", "2", "-3" }), $"the ways with a highway tag ({map.Roads.Count})");
        Check(map.Roads[2].PointIds.SequenceEqual(new[] { "4", "11" }), "broken where the extract ends, not joined over the gap");
        Check(map.Places.Count == 1 && map.Places[0].Name == "North shop", "the nodes with the tag are places");
        // points on the ways themselves (what a query returns), and what an editor marks as deleted
        var other = GeoFiles.Parse("<osm><way id='1'><nd ref='1' lat='43' lon='-8'/><nd ref='2' lat='43' lon='-8.1'/><tag k='highway' v='road'/></way>" +
            "<way id='2' action='delete'><nd ref='1'/><nd ref='2'/><tag k='highway' v='road'/></way><node id='7' action='delete' lat='43' lon='-8'><tag k='shop' v='x'/></node></osm>", "shop");
        Check(other.Roads.Count == 1 && other.Roads[0].Points[1].Lon == -8.1 && other.Places.Count == 0, $"points inside the ways; nothing deleted ({other.Roads.Count}, {other.Places.Count})");
        Check(GeoFiles.Parse(Osm, "shop=books").Places.Count == 0 && GeoFiles.Parse(Osm).Places.Count == 0, "of that value; none asked for, none read");
        var r = RoadImport.Build(map, new RoadImportSettings());
        Check(r.Network.Nodes[0].Id == "North shop" && r.Network.Nodes.Exists(n => n.Id == "nm3") && r.Network.Nodes.Exists(n => n.Id == "n4"),
              "places first; the data's ids kept: " + string.Join(" ", r.Network.Nodes.Select(n => n.Id)));
        Check(r.Report.ClassSpeed == 3, r.Report.ToString());
    }

    static void TestBadFiles()
    {
        Throws<FormatException>(() => GeoFiles.Parse("PK.."), "GeoJSON", "another format");
        Throws<FormatException>(() => GeoFiles.Parse("{\"type\":"), "JSON", "a file cut short");
        Throws<FormatException>(() => GeoFiles.Parse("{\"type\":\"Topology\"}"), "Topology", "another kind of JSON");
        Throws<FormatException>(() => GeoFiles.Parse("<osm><node id='1'"), "XML", "XML cut short");
        Throws<FormatException>(() => GeoFiles.Parse("<osm><node lat='1' lon='1'/></osm>"), "without its id", "a point with no id");
        Throws<FormatException>(() => GeoFiles.Parse("<gpx/>"), "gpx", "another kind of XML");
        Throws<FormatException>(() => GeoFiles.Parse("{\"type\":\"Feature\",\"properties\":{},\"geometry\":{\"type\":\"Point\",\"coordinates\":[564000.5,4816000]}}"), "WGS84", "metres instead of degrees");
        Throws<FormatException>(() => GeoFiles.Parse("{\"type\":\"FeatureCollection\",\"crs\":{\"type\":\"name\",\"properties\":{\"name\":\"urn:ogc:def:crs:EPSG::25829\"}},\"features\":[]}"), "25829", "another system");
        Throws<FormatException>(() => new Drawn().Place("A", 0, 0).Import(), "No road", "places and no road");
        Throws<FormatException>(() => new Drawn().Road("highway=footway", 0, 0, 100, 0).Import(), "footway 1", "no road kept: what was left out");
        Throws<FormatException>(() => new Drawn().Road("", 0, 0, 100, 0).Import(s => s.Scale = 0), "scale", "no scale");
    }

    static void TestBridge()
    {
        // two roads that cross at 500, 0 without a point in common; a ring road joins their ends
        var d = new Drawn().Road("highway=primary,bridge=yes", 0, 0, 1000, 0).Road("highway=primary", 500, -500, 500, 500)
            .Road("highway=primary", 0, 0, 0, -500, 500, -500).Road("highway=primary", 1000, 0, 1000, 500, 500, 500).Place("A", 490, 20);
        var r = d.Import();
        Check(!r.Network.Nodes.Exists(n => Math.Abs(n.X - 5) < 0.01 && Math.Abs(n.Z) < 0.01), "no node where they cross");
        Near(r.Report.Places[0].Value, 10, "the place joins the road below, though the bridge is as near", 0.01);
        Near(Way(r, "A", Corner(r, 0, 0)), 10 + 520 + 500 + 500, "and goes round to get on it", 1);
    }

    static string Corner(RoadImportResult r, double x, double y)
        => r.Network.Nodes.OrderBy(n => Math.Abs(n.X * 100 - x) + Math.Abs(n.Z * 100 - y)).First().Id;

    static void TestOneWay()
    {
        // a block driven one way (its last side drawn against the traffic), a dead end one cannot leave, a road elsewhere
        var d = new Drawn().Road("oneway=yes", 0, 0, 100, 0, 100, 100).Road("oneway=-1", 0, 0, 0, 100, 100, 100)
            .Road("oneway=yes", 100, 0, 300, 0).Road("", 5000, 5000, 5050, 5000).Road("oneway=perhaps", 0, 0, -50, 0);
        var r = d.Import();
        string a = Corner(r, 0, 0), b = Corner(r, 100, 0);
        Near(Way(r, a, b), 100, "with the traffic", 0.1); Near(Way(r, b, a), 300, "round the block", 0.1);
        Near(r.Report.KilometresCutOff, 0.25, "what one cannot leave, and what is elsewhere", 1e-3);
        Check(r.Report.NotUnderstood.TryGetValue("oneway=perhaps", out int odd) && odd == 1 && r.Report.ToString().Contains("oneway=perhaps 1"), "a value not understood is said");
        // a roundabout says nothing and is one-way; so is a motorway
        r = new Drawn().Road("junction=roundabout", 0, 0, 20, 0, 20, 20, 0, 20, 0, 0).Road("", 0, 0, -100, 0).Road("", 20, 20, 120, 20).Import(s => s.Tolerance = 0);
        Near(Way(r, Corner(r, -100, 0), Corner(r, 120, 20)), 240, "over the roundabout", 0.1);
        Near(Way(r, Corner(r, 20, 20), Corner(r, 0, 0)), 40, "and by its other half back", 0.1);
        Check(!r.Network.Tracks.Exists(t => t.Bidirectional && Math.Abs(t.Length - 40) < 1), "its halves are one-way");
        r = new Drawn().Road("highway=motorway", 0, 0, 1000, 0).Road("highway=motorway,oneway=no", 1000, 0, 1000, 900, 0, 900, 0, 0).Import();
        Near(Way(r, Corner(r, 1000, 0), Corner(r, 0, 0)), 2800, "a motorway is one-way unless it says no", 1);
        r = new Drawn().Road("highway=motorway,oneway=reversible", 0, 0, 1000, 0).Road("highway=motorway,oneway=T", 0, 0, 0, 900, 1000, 900, 1000, 0).Import();
        Near(Way(r, Corner(r, 1000, 0), Corner(r, 0, 0)), 2800, "also when what it says is not understood; T is against its points", 1);
    }

    static void TestClasses()
    {
        var r = new Drawn().Road("highway=primary", 0, 0, 1000, 0).Road("highway=primary,maxspeed=50", 1000, 0, 2000, 0).Road("highway=primary,maxspeed=30 mph", 2000, 0, 3000, 0)
            .Road("highway=primary,maxspeed=80;60", 3000, 0, 4000, 0).Road("highway=primary,maxspeed=ES:urban", 4000, 0, 5000, 0).Road("highway=primary,maxspeed=70", 5000, 0, 6000, 0)
            .Road("highway=path", 0, 0, 0, 50).Road("highway=service,access=private", 0, 0, 0, 60).Road("highway=service,access=no,motor_vehicle=yes", 0, 0, 0, 70)
            .Road("highway=service,area=yes", 0, 0, 0, 80, 80, 80).Import();
        string Of(double x) => r.Network.Tracks.Select(t => (t, Math.Min(X(t.From), X(t.To)))).Where(t => t.t.Profile == "primary" && Math.Abs(t.Item2 - x) < 1).Select(t => F(t.t.MaxSpeed)).FirstOrDefault() ?? "none";
        double X(string id) => r.Network.Nodes.Find(n => n.Id == id).X * 100;
        Check(string.Join(" ", new[] { 0.0, 1000, 2000, 3000, 4000 }.Select(Of)) == "0 13.8889 13.4112 16.6667 0", "limits in m/s: " + string.Join(" ", new[] { 0.0, 1000, 2000, 3000, 4000 }.Select(Of)));
        Near(r.Network.Tracks.Where(t => t.Profile == "primary").Max(t => t.Length), 2000, "a road that says its class's speed is one with the next", 1);
        Check(r.Network.Profiles.Select(p => p.Id + " " + F(p.MaxSpeed)).SequenceEqual(new[] { "primary 19.4444", "service 5.5556" }), "the classes used: " + string.Join(", ", r.Network.Profiles.Select(p => p.Id + " " + F(p.MaxSpeed))));
        var rep = r.Report;
        Check(rep.LeftOutByClass["path"] == 1 && rep.LeftOutByClass["service (an area)"] == 1 && rep.NoEntry == 1 && rep.RoadsKept == 7 && rep.RoadsRead == 10, rep.ToString());
        Check(rep.NotUnderstood.Keys.SequenceEqual(new[] { "maxspeed=ES:urban" }) && rep.ClassSpeed == 3, "speeds: " + rep);
        // other names for the same things, and classes of one's own
        r = new Drawn().Road("kind=A,limit=90", 0, 0, 1000, 0).Road("kind=B", 1000, 0, 1000, 500).Road("kind=C", 0, 0, 0, 500)
            .Import(s => { s.Reading.ClassProperty = "kind"; s.Reading.SpeedProperty = "limit"; s.Classes = new List<RoadClass> { new RoadClass("A", 100), new RoadClass("B", 0) }; });
        Check(r.Network.Tracks.Count == 2 && r.Network.Profiles.Find(p => p.Id == "B").MaxSpeed == 0 && r.Report.LeftOutByClass["C"] == 1, "one's own classes: " + r.Report);
        Throws<FormatException>(() => new Drawn().Road("", 0, 0, 9, 0).Import(s => s.Classes.Add(new RoadClass("access", 5))), "access", "a class with the name of the places' own");
    }

    static void TestPlaces()
    {
        var d = new Drawn().Road("", 0, 0, 1000, 0).Road("highway=motorway,oneway=no", 0, 0, 0, 1000)
            .Place("Depot", 300, 40).Place("Shop", 700, -30).Place("Corner", 1000, 0).Place("Dr. Ruiz: 2nd", 300, -20).Place("", 10, 400);
        Throws<FormatException>(() => d.Import(s => s.PlaceReach = 100), "Place 5", "too far from the only road it may join, though the motorway is beside it");
        var r = d.Import();
        Check(r.Network.Nodes.Take(5).Select(n => n.Id).SequenceEqual(new[] { "Depot", "Shop", "Corner", "Dr Ruiz 2nd", "Place 5" }), "places first, by name: " + string.Join(", ", r.Network.Nodes.Select(n => n.Id)));
        Near(Way(r, "Depot", "Shop"), 40 + 400 + 30, "to the road, along it, and off it", 0.1);
        Near(Way(r, "Depot", "Dr Ruiz 2nd"), 60, "two that face each other share the point", 0.1);
        Near(Way(r, "Shop", "Corner"), 30 + 300, "one that stands on the end of the road", 0.1);
        Near(r.Network.Nodes[0].X, 3, "drawn at 1:100", 1e-3);
        Check(r.Report.Renamed.Count == 2 && r.Report.ToString().Contains("'Dr. Ruiz: 2nd' is called 'Dr Ruiz 2nd'"), r.Report.ToString());
        var travel = new NetworkTravel(Net(r.Network), 10) { RouteBy = RouteCriterion.Time };
        var (v, clock) = Truck(travel, "Shop");
        double there = double.NaN;
        v.Execute(new TaskSequence(TaskType.Transport).Travel("Corner").Callback(() => there = clock.GetSimulationTime()));
        clock.AdvanceClock(1000);
        Near(there, 30 / (20 / 3.6) + 300 / 10.0, "driven, with an access of no length at its end", 0.05);
        // a road that is slower one way than the other: a place on it goes both ways
        r = new Drawn().Road("oneway=yes,maxspeed=50", 0, 0, 1000, 0).Road("oneway=yes,maxspeed=30", 1000, 0, 0, 0).Place("W", 0, 0).Place("X", 300, 10).Place("Y", 600, -10).Import();
        Near(Way(r, "W", "X"), 310, "there", 0.1); Near(Way(r, "X", "W"), 310, "and back by the same road", 0.1); Near(Way(r, "Y", "X"), 320, "between two on it", 0.1);
        Near(new NetworkTravel(Net(r.Network), 100).TimeOf("Y", "X", false), 20 / (20 / 3.6) + 300 / (30 / 3.6), "each way at its own speed", 0.05);
        // names given twice: the second has a number, never that of a place called so
        r = new Drawn().Road("", 0, 0, 100, 0).Place("A", 0, 0).Place("A", 100, 0).Place("A 2", 70, 0).Place("road", 50, 0).Import();
        Check(r.Report.Places.Select(p => p.Key).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(new[] { "A", "A 2", "A 3", "road 2" }), string.Join(", ", r.Report.Places.Select(p => p.Key)));
        Check(r.Report.ToString().Contains("The place 'A' is called 'A 3'."), r.Report.ToString());
        // the same points twice, the faster road closed to places
        r = new Drawn().Road("highway=secondary,maxspeed=80", 0, 0, 1000, 0).Road("highway=trunk,maxspeed=100", 0, 0, 1000, 0).Place("X", 500, 10).Import();
        Near(r.Report.Places[0].Value, 10, "joined to the road that takes it", 0.01);
    }

    static void TestPlaceOnARoadLeftOut()
    {
        // the village on a road that leaves the main one: one-way, or with 12 m missing
        Drawn Village(string tags, double gap) => new Drawn().Road("", 0, 0, 5000, 0).Road("", 0, 0, 0, 5000).Road(tags, 3000, gap, 3000, 3000).Place("Depot", 0, 0).Place("Village", 3000, 3000);
        string Why(Drawn d, double reach = 500)
        {
            try { d.Import(s => s.PlaceReach = reach); return ""; }
            catch (FormatException e) { return e.Message; }
        }
        // (a crossing in the middle of a road is a common point only if both have it)
        Drawn OneWay() => new Drawn().Road("", 0, 0, 3000, 0, 5000, 0).Road("", 0, 0, 0, 5000).Road("oneway=yes", 3000, 0, 3000, 3000).Place("Depot", 0, 0).Place("Village", 3000, 3000);
        string way = Why(OneWay()), gap = Why(Village("", 12));
        Check(way.Contains("'Village'") && way.Contains("left out") && way.Contains("one-way") && way.Contains("a larger reach", StringComparison.OrdinalIgnoreCase), "the end of a one-way road: " + way);
        Check(gap.Contains("'Village'") && gap.Contains("left out") && gap.Contains("12 m") && gap.Contains("joinReach"), "the road that does not touch the rest: " + gap);
        foreach (var d in new[] { OneWay(), Village("", 12) })
        {
            var r = d.Import(s => s.PlaceReach = 5000).Report;
            Check(r.Warnings.Count == 1 && r.Warnings[0].Contains("'Village'") && r.Warnings[0].Contains("left out") && r.ToString().Contains(r.Warnings[0]), "imported with a larger reach, it is told: " + string.Join(" | ", r.Warnings));
        }
        var fine = Village("", 12).Import(s => { s.JoinEnds = true; s.JoinReach = 13; });
        Check(fine.Report.Warnings.Count == 0 && Math.Abs(Way(fine, "Depot", "Village") - 6000) < 20, "joined, in silence: " + string.Join(" | ", fine.Report.Warnings));
        string over = Why(Village("", -500));
        Check(over.Contains("'Village'") && over.Contains("crosses the rest without a common point") && !over.Contains("missing"), "the road that crosses the rest: " + over);
        // a place that is really far; and one on a road kept with another left out a little nearer
        string far = Why(new Drawn().Road("", 0, 0, 5000, 0).Place("Farm", 2000, 3000));
        Check(far.Contains("'Farm' is 3000 m") && !far.Contains("left out"), "really far: " + far);
        var near = new Drawn().Road("", 0, 0, 1000, 0, 5000, 0).Road("oneway=yes", 1000, 0, 1000, 60).Place("Shop", 1010, 60).Import().Report;
        Check(near.KilometresCutOff > 0 && near.Warnings.Count == 0, "a lane left out beside its road: " + string.Join(" | ", near.Warnings));
    }

    static string Feature(string type, string coordinates, string properties = "")
        => $"{{\"type\":\"Feature\",\"properties\":{{{properties}}},\"geometry\":{{\"type\":\"{type}\",\"coordinates\":{coordinates}}}}}";
    static string Collection(params string[] features) => "{\"type\":\"FeatureCollection\",\"features\":[" + string.Join(",", features) + "]}";

    static void TestFarFromTheMiddle()
    {
        // the shop at 65° N, on a map from 37°: a road 100 m east of it, another 130 m north; and a slanting road, where its nearest point is
        GeoPoint At(double x, double y) => new GeoProjection(new GeoPoint(20, 65)).ToGeo(x, y);
        string P(double x, double y) { var p = At(x, y); return $"[{F(p.Lon)},{F(p.Lat)}]"; }
        var map = GeoFiles.Parse(Collection(Feature("LineString", $"[{P(100, -5000)},{P(100, 5000)}]"), Feature("LineString", $"[{P(100, 5000)},{P(-3000, 130)},{P(3000, 130)}]"),
                                            Feature("LineString", $"[{P(100, -5000)},[20,37]]"), Feature("Point", P(0, 0), "\"name\":\"Shop\"")));
        var r = RoadImport.Build(map);
        Near(r.Report.Places[0].Value, 100, "the nearest", 0.1);
        map = GeoFiles.Parse(Collection(Feature("LineString", $"[{P(0, 0)},{P(2000, 2000)}]"), Feature("LineString", $"[{P(0, 0)},[20,37]]"), Feature("Point", P(0, 0), "\"name\":\"A\""), Feature("Point", P(1200, 800), "\"name\":\"B\"")));
        r = RoadImport.Build(map);
        Near(Way(r, "A", "B"), Math.Sqrt(2) * 1000 + Math.Sqrt(2) * 200, "at the nearest point", 1);
        Near(r.Report.Middle.Lat, 51, "where the map is", 0.1);

        map = GeoFiles.Parse(Collection(Feature("LineString", "[[179.98,-16.8],[179.995,-16.8],[-179.99,-16.8],[-179.98,-16.8]]"), Feature("Point", "[179.98,-16.8]", "\"name\":\"W\""), Feature("Point", "[-179.98,-16.8]", "\"name\":\"E\""), Feature("Point", "[-179.9975,-16.8]", "\"name\":\"M\"")));
        r = RoadImport.Build(map);
        Near(Way(r, "W", "E"), 4264, "not round the Earth", 1);
        Near(Way(r, "W", "M"), 4264 * 0.0225 / 0.04, "a place on the piece over it", 1);
        // cut at the meridian, as the format asks
        var cut = RoadImport.Build(GeoFiles.Parse(Collection(Feature("LineString", "[[179.99,-16.8],[180,-16.8]]"), Feature("LineString", "[[-180,-16.8],[-179.99,-16.8]]"),
                                                             Feature("Point", "[179.99,-16.8]", "\"name\":\"W\""), Feature("Point", "[-179.99,-16.8]", "\"name\":\"E\""))));
        Near(Way(cut, "W", "E"), 2132, "one road", 1);
        Check(Math.Abs(r.Report.Middle.Lon) > 179.99 && r.Network.Nodes.All(n => Math.Abs(n.X) < 30), $"drawn together: {r.Report.Middle.Lon}");
    }

    static void TestPlacesWithOutline()
    {
        string osm = "<osm version='0.6'><node id='1' lat='43.5' lon='-8.2'/><node id='2' lat='43.5' lon='-8.19'/>"
            + "<node id='3' lat='43.501' lon='-8.198'/><node id='4' lat='43.501' lon='-8.197'/><node id='5' lat='43.502' lon='-8.197'/><node id='6' lat='43.502' lon='-8.198'/>"
            + "<node id='7' lat='43.501' lon='-8.195'><tag k='shop' v='supermarket'/><tag k='name' v='Point'/></node>"
            + "<way id='1'><nd ref='1'/><nd ref='2'/><tag k='highway' v='primary'/></way>"
            + "<way id='2'><nd ref='3'/><nd ref='4'/><nd ref='5'/><nd ref='6'/><nd ref='3'/><tag k='building' v='yes'/><tag k='shop' v='supermarket'/><tag k='name' v='Hall'/></way>"
            + "<way id='3'><nd ref='3'/><nd ref='4'/><nd ref='5'/></way><way id='4'><nd ref='5'/><nd ref='6'/><nd ref='3'/><tag k='shop' v='supermarket'/></way>"
            + "<relation id='1'><member type='way' ref='3' role='outer'/><member type='way' ref='4' role='outer'/><tag k='type' v='multipolygon'/><tag k='shop' v='supermarket'/><tag k='name' v='Two lines'/></relation></osm>";
        var map = GeoFiles.Parse(osm, "shop=supermarket");
        Check(map.Places.Select(p => p.Name).OrderBy(n => n).SequenceEqual(new[] { "Hall", "Point", "Two lines" }), string.Join(", ", map.Places.Select(p => p.Name)));
        foreach (var p in map.Places.Where(p => p.Name != "Point")) { Near(p.At.Lon, -8.1975, p.Name, 1e-9); Near(p.At.Lat, 43.5015, p.Name, 1e-9); }
        Check(GeoFiles.Parse(osm).Places.Count == 0 && GeoFiles.Parse(osm, "shop=bakery").Places.Count == 0, "those asked for only");

        string ground = Collection(Feature("Polygon", "[[[-8.2,43.5],[-8.19,43.5],[-8.19,43.51],[-8.2,43.5]]]", "\"kind\":\"depot\",\"name\":\"Yard\""));
        map = GeoFiles.Parse(ground, "kind=depot");
        Check(map.Places.Count == 1 && map.NotRead.Count == 0, "of a layer too");
        Near(map.Places[0].At.Lon, -8.195, "at its middle", 1e-9);
        Check(GeoFiles.Parse(ground).Places.Count == 0 && GeoFiles.Parse(ground).NotRead["Polygon"] == 1, "not when nobody asked");
    }

    static void TestOwnIds()
    {
        string folder = Path.Combine(Path.GetTempPath(), "simulean-gis-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string One(string file, double lat, params int[] ids)
            {
                string path = Path.Combine(folder, file);
                File.WriteAllText(path, "<osm>" + string.Concat(ids.Select((id, i) => $"<node id='{id}' lat='{F(lat)}' lon='{F(-8.2 + 0.01 * i)}'/>"))
                    + "<way id='-1'>" + string.Concat(ids.Select(id => $"<nd ref='{id}'/>")) + "<tag k='highway' v='primary'/></way></osm>");
                return path;
            }
            GeoMap Both(string a, string b) => GeoFiles.Read(a).Add(GeoFiles.Read(b));
            string first = One("a.osm", 43.5, -1, -2);
            var r = RoadImport.Build(Both(first, One("b.osm", 43.6, -1, -2, -4)));
            Near(r.Report.KilometresKept, 2 * 0.80876, "the longer of the two, no road between them", 0.01);
            Near(r.Report.KilometresCutOff, 0.80876, "the other apart", 0.01);
            r = RoadImport.Build(Both(first, One("c.osm", 43.5, -1, -2)));
            Check(r.Report.KilometresCutOff == 0 && r.Network.Nodes.Count == 2, "the same point in both is one");
            // files that number their points 1, 2, 3…
            r = RoadImport.Build(Both(One("d.osm", 43.5, 1, 2), One("e.osm", 43.6, 1, 2, 4)));
            Near(r.Report.KilometresKept, 2 * 0.80876, "two sets of points", 0.01);
            Check(r.Report.SameNumbers == 2 && r.Report.ToString().Contains("2 points have the number of another"), "said: " + r.Report);
            r = RoadImport.Build(Both(Path.Combine(folder, "d.osm"), One("f.osm", 43.50001, 1, 2)));
            Check(r.Report.SameNumbers == 0 && r.Network.Nodes.Count == 2, "moved by a metre it is the same point");
        }
        finally { Directory.Delete(folder, true); }
    }

    static void TestEncodings()
    {
        string path = Path.Combine(Path.GetTempPath(), "simulean-gis-" + Guid.NewGuid().ToString("N") + ".osm");
        string Osm(string declared) => $"<?xml version='1.0'{declared}?><osm><node id='1' lat='43.5' lon='-8.2'><tag k='shop' v='yes'/><tag k='name' v='Göta'/></node></osm>";
        string layer = Collection(Feature("Point", "[-8.2,43.5]", "\"name\":\"Göta\""));
        var latin = System.Text.Encoding.GetEncoding("ISO-8859-1");
        try
        {
            foreach (var (text, encoding) in new[] { (Osm(" encoding='ISO-8859-1'"), latin), (Osm(" encoding=\"UTF-8\""), new System.Text.UTF8Encoding(false)), (Osm(""), new System.Text.UTF8Encoding(true)), (layer, System.Text.Encoding.Unicode), (layer, new System.Text.UTF8Encoding(false)) })
            {
                File.WriteAllText(path, text, encoding);
                Check(GeoFiles.Read(path, text == layer ? null : "shop").Places.Single().Name == "Göta", $"{encoding.WebName}: {text.Substring(0, 50)}");
            }
            File.WriteAllText(path, layer, latin);
            Throws<FormatException>(() => GeoFiles.Read(path), "save it in UTF-8", "accents that would be lost");
        }
        finally { File.Delete(path); }
        Throws<FormatException>(() => GeoFiles.Parse(""), "empty", "an empty file");
        Throws<FormatException>(() => GeoFiles.Parse(Collection(Feature("LineString", "[[[1,2],[3,4]]]")).Replace("LineString", "MultiPoint")), "two numbers", "nested too deep");
        Throws<FormatException>(() => GeoFiles.Parse(Collection(Feature("LineString", "[[[1,2],[3,4]],[[5,6],[7,8]]]"))), "two numbers", "a line nested too deep");
    }

    static void TestSimplified()
    {
        // a bend of 90° with a radius of 200 m, a point every degree, and a straight with twenty points
        var bend = Enumerable.Range(0, 91).SelectMany(i => new[] { 200 * Math.Sin(i * Math.PI / 180), 200 - 200 * Math.Cos(i * Math.PI / 180) }).ToArray();
        var straight = Enumerable.Range(0, 21).SelectMany(i => new[] { 200.0, 200 + 50.0 * i }).ToArray();
        Drawn Map() => new Drawn().Road("", bend).Road("", straight).Place("A", 0, 0).Place("B", 200, 1200).Place("C", 210, 700);
        RoadImportResult all = Map().Import(s => s.Tolerance = 0), few = Map().Import(s => s.Tolerance = 5);
        Check(few.Network.Nodes.Count <= 11 && all.Network.Nodes.Count > 90, $"nodes: {all.Network.Nodes.Count} before, {few.Network.Nodes.Count} after");
        foreach (var (a, b) in new[] { ("A", "B"), ("A", "C"), ("B", "C") })
            Near(Way(few, a, b), Way(all, a, b), $"{a} to {b}", 0.5);
        Near(Way(few, "A", "B"), 200 * Math.PI / 2 + 1000, "the length of the curve, not of its drawing", 0.5);
        var drawn = few.Network.Nodes.Where(n => n.Z * 100 < 199 && n.Id != "A").ToList();
        Check(drawn.Count > 1 && drawn.All(n => Math.Abs(Math.Sqrt(n.X * n.X * 1e4 + Math.Pow(n.Z * 100 - 200, 2)) - 200) < 0.2), "what stays is on the curve");
    }

    static void TestSameEnds()
    {
        // two roads from P to Q, both nearly straight, and a ring at Q
        var r = new Drawn().Road("", 0, 0, 500, 1, 1000, 0).Road("", 0, 0, 500, -2, 1000, 0).Road("", 1000, 0, 1050, 50, 1100, 0, 1050, -50, 1000, 0).Road("", 0, 0, -100, 0)
            .Import(s => s.Tolerance = 200);
        var names = r.Network.Tracks.Select(t => string.CompareOrdinal(t.From, t.To) < 0 ? t.From + "-" + t.To : t.To + "-" + t.From).ToList();
        Check(names.Distinct().Count() == names.Count && !r.Network.Tracks.Exists(t => t.From == t.To), "every track by its ends: " + string.Join(" ", names));
        Near(r.Network.Tracks.Sum(t => t.Length), 2000 + 4 * Math.Sqrt(5000) + 100, "with all its length", 0.5);
        // a map that is only a ring
        r = new Drawn().Road("", 0, 0, 100, 0, 100, 100, 0, 100, 0, 0).Import(s => s.Tolerance = 1000);
        Check(r.Network.Nodes.Count == 3 && r.Network.Tracks.Count == 3, $"a ring alone: {r.Network.Nodes.Count} nodes, {r.Network.Tracks.Count} tracks");
        Net(r.Network);
        // the same road twice is one
        r = new Drawn().Road("", 0, 0, 100, 0).Road("", 100, 0, 0, 0).Import();
        Check(r.Network.Tracks.Count == 1, "a road drawn twice");
    }

    static void TestSameNames()
    {
        Drawn Map(bool more)
        {
            var d = new Drawn();
            if (more) d.Road("", 0, 0, -300, -200);
            return d.Road("", 0, 0, 400, 100, 800, 0).Road("", 400, 100, 400, 600).Place("A", 200, 0).Place("B", 420, 500);
        }
        string Text(RoadImportResult r) => SimuLean.Serialization.ConfigJson.Serialize(new SimulationConfig { Network = r.Network });
        var a = Map(false).Import(); var b = Map(false).Import(); var c = Map(true).Import();
        Check(Text(a) == Text(b), "the same twice");
        var names = new HashSet<string>(c.Network.Nodes.Select(n => n.Id));
        Check(a.Network.Nodes.All(n => names.Contains(n.Id)) && c.Network.Nodes.Count == a.Network.Nodes.Count + 1, "one road more, one node more");
    }

    static void TestDeliveries()
    {
        // Depot –3.6 km at 90– crossing –1 km at 50– Shop: the lorry goes at 80 km/h
        var r = new Drawn().Road("highway=secondary,maxspeed=90", 0, 0, 3600, 0).Road("highway=residential,maxspeed=50", 3600, 0, 3600, 1000)
            .Place("Depot", 0, 0).Place("Shop", 3600, 1000).Import();
        var c = new SimulationConfig { UseFixedSeed = true, Seed = 1, MaxSimulationTime = 120, TimeUnitSeconds = 60, Network = r.Network };
        ElementConfig El(string id, string type, params (string, object)[] keys) { var e = new ElementConfig(id, type, id); foreach (var (k, v) in keys) e.Set(k, v); c.Elements.Add(e); return e; }
        El("orders", "Source", ("mode", "InterArrival"), ("interArrivalDistribution.strategyType", "Constant"), ("interArrivalDistribution.constantValue", 20.0));
        El("depot", "Queue", ("capacity", 100), ("location", "Depot"), ("transportBy.team", "lorries"));
        El("shop", "Queue", ("capacity", 100), ("location", "Shop"));
        El("done", "Sink");
        c.Connections.Add(new ConnectionConfig("orders", "depot", "General")); c.Connections.Add(new ConnectionConfig("depot", "shop", "General")); c.Connections.Add(new ConnectionConfig("shop", "done", "General"));
        var team = new ResourceTeamConfig { Id = "lorries", Name = "lorries", Travel = TravelKind.Network, Units = ResourceUnits.Physical, Speed = 80 / 3.6, RouteBy = RouteCriterion.Time, ReturnHome = true };
        team.Members.Add(new ResourceMemberConfig { Name = "L1", HomeNode = "Depot" });
        c.ResourceTeams.Add(team);
        double way = 3600 / (80 / 3.6) / 60 + 1000 / (50 / 3.6) / 60;        // minutes: 2.7 + 1.2
        var f = Built(c, out var clock);
        f.StartModel();
        clock.AdvanceClock(120);
        var results = SimuLean.Results.RunResults.Capture(f);
        double[] stays = { f.Executors.First().DistanceLoaded, f.Executors.First().DistanceEmpty };
        long done = (long)f.Find("done").GetStatsInputCount();
        Check(done == 5 || done == 6, $"an order every 20 minutes ({done})");
        Near(stays[0], done * 4600.0, "loaded, metres", 1); Near(stays[1], done * 4600.0, "and back empty", 1);
        Near(f.Executors.First().GetTimeInState(ResourceStates.TRAVELING_LOADED), done * way, "minutes on the road, loaded", 0.01);
        Check(results != null, "its results are read as any other's");

        var study = new Study(c) { Threads = 2, RunTime = 120, Replications = 1 }.Factor("network:secondary.speedFactor", "1", "0.8").Metric("loaded", "team:lorries.utilization");
        Check(study.Check().Ok, "a class of roads is a factor: " + string.Join("; ", study.Check().Errors));
        var set = study.Run();
        double[] busy = set.Runs.Select(x => x.Metrics["loaded"]).ToArray();
        // at 0.8 the 90 of the road is 72, under the lorry's 80
        double slower = 3600 / (72 / 3.6) / 60 + 1000 / (50 / 3.6) / 60;
        Near(busy[1] / busy[0], slower / way, "a fifth slower: busier by as much as the way takes longer", 0.01);
    }

    static void TestElsewhere()
    {
        var d = new Drawn().Road("highway=primary", 0, 0, 4000, 0).Road("highway=primary", 4000, 0, 4000, 3000).Place("Shop", 4000, 2000);
        RoadImportReport Read(string json, GeoPoint? origin) => RoadImport.Build(GeoFiles.Parse(json), new RoadImportSettings { Origin = origin }).Report;
        var before = Drawn.Ground.Origin;
        Check(Read(d.Json, before).Elsewhere == null, "the same region");
        Check(Read(d.Json, Drawn.Ground.ToGeo(-8000, 1000)).Elsewhere == null, "the region a little farther on: " + Read(d.Json, Drawn.Ground.ToGeo(-8000, 1000)).Elsewhere);
        Check(Read(d.Json, null).Elsewhere == null, "the first map of a network has nothing to be compared with");
        Check(RoadImport.Build(GeoFiles.Parse(d.Json), new RoadImportSettings { Before = new GeoPoint(before.Lon + 3, before.Lat) }).Report.Elsewhere is string own && !own.Contains("in the scene"),
              "drawn from its own middle, it is told all the same");
        string exchanged = System.Text.RegularExpressions.Regex.Replace(d.Json, @"\[(-?[\d.E-]+),(-?[\d.E-]+)\]", "[$2,$1]");
        var r = Read(exchanged, before);
        Check(r.Elsewhere != null && r.Elsewhere.Contains("wrong way round: exchanged") && r.ToString().Contains(r.Elsewhere), "exchanged: " + r.Elsewhere);
        var far = Read(d.Json, new GeoPoint(before.Lon + 3, before.Lat)).Elsewhere;
        Check(far != null && far.Contains("a network of its own") && far.Contains("elsewhere = yes") && !far.Contains("exchanged"), "another region: " + far);
        RoadImportSettings Said(string answers) => RoadSurvey.Of(GeoFiles.Parse(d.Json), RoadAnswers.Parse(answers)).Settings;
        foreach (string yes in new[] { "\"yes\"", "true" })
        {
            var meant = Said($"{{\"elsewhere\":{yes}}}");
            meant.Before = new GeoPoint(before.Lon + 3, before.Lat);
            Check(RoadImport.Build(GeoFiles.Parse(d.Json), meant).Report.Elsewhere == null, "another region, and it is meant: in silence");
        }
        Check(Said("{\"elsewhere\":\"no\"}").MeantElsewhere == false && Said("").MeantElsewhere == null, "no, and nothing said");
        try { Said("{\"elsewhere\":\"perhaps\"}"); Check(false, "an answer that is not one"); }
        catch (FormatException e) { Check(e.Message.Contains("yes or no"), "an answer that is not one: " + e.Message); }
    }

    static void TestSize()
    {
        // 100 × 100 crossings 200 m apart, a point between each two: 39 600 pieces; sixty places
        var text = new StringBuilder();
        var d = new Drawn();
        for (int i = 0; i < 100; i++)
        {
            d.Road(i % 10 == 0 ? "highway=primary" : "", Enumerable.Range(0, 199).SelectMany(k => new[] { k * 100.0, i * 200.0 + (k % 2) * 3 }).ToArray());
            d.Road("", Enumerable.Range(0, 199).SelectMany(k => new[] { i * 200.0 + (k % 2) * 3, k * 100.0 }).ToArray());
        }
        for (int i = 0; i < 60; i++) d.Place("P" + i, (i * 7919) % 19800 + 30, (i * 6101) % 19800 + 40);
        string json = d.Json;
        var watch = Stopwatch.StartNew();
        var map = GeoFiles.Parse(json); double read = watch.Elapsed.TotalSeconds; watch.Restart();
        var r = RoadImport.Build(map); double built = watch.Elapsed.TotalSeconds; watch.Restart();
        var net = Net(r.Network); double model = watch.Elapsed.TotalSeconds; watch.Restart();
        var travel = new NetworkTravel(net, 20) { RouteBy = RouteCriterion.Time };
        double sum = 0;
        for (int i = 0; i < 60; i++) for (int j = 0; j < 60; j++) if (i != j) sum += travel.TimeOf("P" + i, "P" + j, false);
        double routed = watch.Elapsed.TotalSeconds; watch.Restart();
        var c = new SimulationConfig { Network = r.Network };
        c.Clone(); double copy = watch.Elapsed.TotalSeconds;
        Console.WriteLine($"    {json.Length / 1e6:0.0} MB, {r.Network.Nodes.Count} nodes, {r.Network.Tracks.Count} tracks: read {read:0.00} s, import {built:0.00}, network {model:0.00}, 3540 ways {routed:0.00}, copied {copy:0.00}");
        Check(r.Network.Nodes.Count < 10300 && r.Network.Tracks.Count < 20200 && sum > 0, "simplified to the crossings and the places");
        Check(read + built + model + routed < 30, "in seconds");
    }

    static readonly string Whole = Osm.Replace("<nd ref='999'/>", "");     // (the map without its hole)

    // Reads files of these names from a folder of their own, each with the tag the answers give it, as the import does.
    static GeoMap ReadAll(string answers, params (string name, string text)[] files)
    {
        string folder = Path.Combine(Path.GetTempPath(), "simulean-gis-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var said = RoadAnswers.Parse(answers);
            var map = new GeoMap();
            foreach (var (name, text) in files)
            {
                File.WriteAllText(Path.Combine(folder, name), text);
                string tag = said.Of("tag", name) as string;
                map.Add(GeoFiles.Read(Path.Combine(folder, name), string.IsNullOrWhiteSpace(tag) ? null : tag));
            }
            return map;
        }
        finally { Directory.Delete(folder, true); }
    }

    // The JSON a sentence says to answer.
    static string AnswersIn(string said)
    {
        int from = said.IndexOf("answers=", StringComparison.Ordinal) + 8, open = 0, to = from;
        do { if (said[to] == '{') open++; else if (said[to] == '}') open--; to++; } while (open > 0);
        return said.Substring(from, to - from);
    }

    static void TestLeftOutByName()
    {
        string own = new Drawn().Place("Warehouse", 0, 10).Json;
        var map = ReadAll("{\"tag\":\"shop\"}", ("town.osm", Whole), ("own.geojson", own));
        string said = map.Remarks().Single();
        Check(said.StartsWith("'own.geojson': 1 point without the tag of the places, left out: 'Warehouse'."), said);
        Check(RoadSurvey.Of(map).Notes.Contains(said) && RoadImport.Build(map).Report.ToString().Contains(said), "said before and after the import");
        // what it says to answer, on top of the tag of all
        map = ReadAll(new RoadAnswers().With(RoadAnswers.Parse("{\"tag\":\"shop\"}")).With(RoadAnswers.Parse(AnswersIn(said))).ToJson(), ("town.osm", Whole), ("own.geojson", own));
        Check(map.Places.Select(p => p.Name).SequenceEqual(new[] { "North shop", "Warehouse" }) && map.Remarks().Count == 0, "followed, both are places: " + string.Join(" ", map.Remarks()));
        // some of the file have it: those left out are named, and nothing is advised
        string At(int i) => $"[{F(-8.2 + 0.001 * i)},43.5]";
        var points = Enumerable.Range(1, 6).Select(i => Feature("Point", At(i), $"\"name\":\"P{i}\"")).ToList();
        points.Add(Feature("Point", At(7), "\"shop\":\"yes\""));
        said = ReadAll("{\"tag\":\"shop\"}", ("p.geojson", Collection(points.ToArray()))).Remarks().Single();
        Check(said == "'p.geojson': 6 points without the tag of the places, left out: 'P1', 'P2', 'P3', 'P4', 'P5' and 1 more.", said);
        said = GeoFiles.Parse(Collection(Feature("Point", At(1), "\"code\":7,\"site\":\"Quarry\""), Feature("Point", At(2)), Feature("Point", "[564000,4816000]", "\"name\":\"In metres\"")), "shop").Remarks().Single();
        Check(said.Contains("'site=Quarry', the one at latitude 43.5, longitude -8.198, 'In metres'."), "without a name; and one that is nowhere is no error: " + said);
        Check(ReadAll("", ("own.geojson", own)).Remarks().Count == 0, "no tag asked for: nothing is left out");
    }

    static void TestNotAskedFor()
    {
        string town = Whole.Replace("</osm>", "<node id='20' lat='43.5001' lon='-8.1940'><tag k='shop' v='food'/></node><node id='21' lat='43.5001' lon='-8.1930'><tag k='shop' v='books'/></node>" +
            "<way id='110'><nd ref='1'/><nd ref='2'/><nd ref='4'/><nd ref='1'/><tag k='amenity' v='bank'/></way></osm>");
        string own = new Drawn().Place("Warehouse", 0, 10).Json;
        var files = new[] { ("town.osm", town), ("own.geojson", own) };
        string said = ReadAll("", files).Remarks().Single();
        // a building with a courtyard is a relation of lines; the line that has the relation's tags is the same place
        const string Mall = "<way id='120'><nd ref='1'/><nd ref='2'/><nd ref='4'/><nd ref='1'/><tag k='amenity' v='school'/></way><relation id='1'><member type='way' ref='120' role='outer'/><tag k='type' v='multipolygon'/><tag k='amenity' v='school'/></relation>" +
            "<way id='121'><nd ref='1'/><nd ref='2'/><nd ref='4'/><nd ref='1'/></way><relation id='2'><member type='way' ref='121' role='outer'/><tag k='type' v='multipolygon'/><tag k='shop' v='mall'/></relation></osm>";
        string withMall = town.Replace("</osm>", Mall), schools = ReadAll("", ("town.osm", withMall)).Remarks().Single();
        Check(schools.Contains("shop 4 (food 2, books 1, mall 1), amenity 2 (bank 1, school 1)"), "a shape of several lines counts, once: " + schools);
        Check(ReadAll("{\"tag\":\"amenity\"}", ("town.osm", withMall)).Places.Count == 2 && ReadAll("{\"tag\":\"shop\"}", ("town.osm", withMall)).Places.Count == 4, "as many as there are when asked for");
        Check(said.StartsWith("'town.osm' has points or outlines that were not read, as no tag says which are places: shop 3 (food 2, books 1), amenity 1 (bank 1)."), said);
        var map = ReadAll(AnswersIn(said), files);
        Check(map.Places.Count == 3 && map.Places.Exists(p => p.Name == "Warehouse") && map.Remarks().Count == 0, $"followed, those shops are places and the other file keeps its own ({map.Places.Count})");
        Check(GeoFiles.Parse(town).Remarks().Single().Contains("answers={\"tag\":\"shop=food\"}"), "a text without a file's name");
        Check(ReadAll("", ("t.osm", Whole.Replace("k='shop'", "k='highway'"))).Remarks().Count == 0, "an .osm with roads only");
    }

    static void TestTagNothingHas()
    {
        string town = Whole.Replace("</osm>", "<node id='20' lat='43.5001' lon='-8.1940'><tag k='shop' v='food'/></node><node id='21' lat='43.5001' lon='-8.1930'><tag k='shop' v='food'/></node></osm>");
        string roads = Whole.Replace("k='shop'", "k='highway'");
        var map = ReadAll("{\"tag\":\"shops\"}", ("town.osm", town));
        string said = string.Join(" ", map.Remarks());
        Check(map.Places.Count == 0 && said.StartsWith("'town.osm' has nothing with the tag 'shops', so no places come from it. It has shop 3 (food 3)."), said);
        Check(said.Contains("answers=") && ReadAll(AnswersIn(said), ("town.osm", town)).Places.Count == 3, "followed, those are places");
        said = string.Join(" ", ReadAll("{\"tag\":\"shop\"}", ("town.osm", town), ("roads.osm", roads)).Remarks());
        Check(said == "'roads.osm' has nothing with the tag 'shop', so no places come from it. It has no shops nor amenities.", "of two files, the one without it: " + said);
        Check(ReadAll("{\"tag\":\"shop\"}", ("town.osm", town)).Remarks().Count == 0, "found: nothing to say of the others");
    }

    static void TestLimitsChanged()
    {
        var first = new Drawn().Road("highway=primary", 0, 0, 4000, 0).Road("highway=residential", 4000, 0, 4000, 1000).Import();
        var km = RoadChanges.KilometresByClass(first.Network.Tracks, "access");
        string Told(params (string id, double kmH)[] had) => string.Join(" ", RoadChanges.Told(new KeyValuePair<string, double>[0], km, km, had.Select(p => NetworkProfileConfig.Of(p.id, p.kmH / 3.6)), first.Network.Profiles));
        Check(Told(("primary", 70), ("residential", 30)).StartsWith("No place moved"), "as they were");
        string said = Told(("primary", 55), ("residential", 0), ("secondary", 60));
        Check(said == "Limits of the classes of road, before → after: primary 55 → 70 km/h, residential none → 30 km/h.", said);
    }

    static void TestWayOutOfTooFar()
    {
        string Why(GeoMap map, double reach = 500)
        {
            try { RoadImport.Build(map, new RoadImportSettings { PlaceReach = reach }); return ""; }
            catch (FormatException e) { return e.Message; }
        }
        GeoMap Farm(double y) => GeoFiles.Parse(new Drawn().Road("", 0, 0, 5000, 0).Place("Farm", 2000, y).Place("Depot", 0, 0).Json);
        string said = Why(Farm(2610));
        Check(said.Contains("'Farm' is 2610 m") && said.Contains("Correct the coordinates") && AnswersIn(said) == "{\"reach\":2700}", said);
        Check(RoadSurvey.Of(Farm(2610), RoadAnswers.Parse(AnswersIn(said))).Assume().Preview(out string problem) != null, "followed, it is imported: " + problem);
        said = Why(Farm(300000));
        Check(!said.Contains("answers=") && said.Contains("the wrong way round"), "hundreds of kilometres off, no reach is advised: " + said);
        said = Why(GeoFiles.Parse(new Drawn().Road("highway=motorway,oneway=no", 0, 0, 5000, 0).Place("Farm", 2000, 10).Json));
        Check(said.Contains("lesser roads too") && !said.Contains("answers="), "only a motorway: " + said);
        // with a place on a road left out, a larger reach would take that one to the wrong road
        said = Why(GeoFiles.Parse(new Drawn().Road("", 0, 0, 3000, 0, 5000, 0).Road("", 0, 0, 0, 5000).Road("oneway=yes", 3000, 0, 3000, 3000).Place("Village", 3000, 3000).Place("Farm", 5000, -900).Json));
        Check(said.Contains("'Village'") && said.Contains("'Farm' is 900 m") && !said.Contains("answers=") && said.Contains("Correct the coordinates"), said);
    }

    static void TestChanges()
    {
        List<string> Told(RoadImportResult was, RoadImportResult now, params (string, double)[] moved)
            => RoadChanges.Told(moved.Select(m => new KeyValuePair<string, double>(m.Item1, m.Item2)), RoadChanges.KilometresByClass(was.Network.Tracks, "access"), RoadChanges.KilometresByClass(now.Network.Tracks, "access"));
        Drawn Map(double shop) => new Drawn().Road("highway=primary", 0, 0, 2000, 300, 4000, 0).Road("highway=residential", 4000, 0, 4000, 1000).Place("Depot", 0, 20).Place("Shop", 4030, shop);
        var first = Map(900).Import();
        Near(RoadChanges.KilometresByClass(first.Network.Tracks, "access").Values.Sum(), first.Report.KilometresKept, "the kilometres are those of the report", 1e-3);
        Check(Told(first, Map(900).Import()).Single() == "No place moved, and each class of road has the kilometres it had.", "the same map again");
        Check(Told(first, Map(400).Import()).Single().StartsWith("No place moved"), "a road cut elsewhere by its place is as long");
        var second = Map(900).Road("highway=secondary", 0, 0, 0, 2500).Import();
        string said = Told(first, second).Single();
        Check(said == "Kilometres of road by class, before → after: secondary 0 → 2.5. The other classes have what they had.", said);
        said = Told(second, first).Single();
        Check(said.Contains("secondary 2.5 → 0"), "one that went: " + said);
        var both = Told(first, second, ("Depot", 80.4), ("Shop", 12345));
        Check(both.Count == 2 && both[0] == "Places moved: 'Shop' 12.35 km, 'Depot' 80 m.", string.Join(" | ", both));
        both = Told(first, first, Enumerable.Range(1, 12).Select(i => ("P" + i, 100.0 + i)).ToArray());
        Check(both.Single().EndsWith("'P3' 103 m and 2 more, less."), string.Join(" | ", both));
    }

    static void TestMovedAtAnotherScale()
    {
        // forty cities along a road of 1200 km
        var d = new Drawn().Road("highway=primary", Enumerable.Range(0, 41).SelectMany(i => new[] { i * 30000.0, i % 2 * 7000.0 }).ToArray());
        Drawn Cities(Drawn on, double off = 0) { for (int i = 0; i < 40; i++) on.Place("C" + i, i * 30000 + 137.77 * (i % 9) + 11.3, i % 2 * 7000 + 43.21 * (i % 7) + (i == 5 ? off : 0)); return on; }
        Cities(d);
        const double Before = 20000, After = 50000;
        RoadImportResult At(Drawn map, double scale) => map.Import(s => { s.Scale = scale; s.PlaceReach = 9000; s.Origin = null; });
        var first = At(d, Before);
        // where they stand in the scene, as a transform keeps it
        var ground = first.Report.Places.Select(p => first.Network.Nodes.Find(n => n.Id == p.Key)).ToDictionary(n => n.Id, n => first.Projection.ToGeo((float)n.X * Before, (float)n.Z * Before));
        var moved = RoadChanges.Moved(ground, Before, At(d, After), After).ToList();
        Check(ground.Count == 40 && moved.Count == 0, "none moved: " + string.Join(", ", moved.Select(m => m.Key + " " + F(m.Value))));
        Check(RoadChanges.Moved(ground, Before, At(d, 100), 100).Count() == 0, "nor to a finer one");
        var corrected = Cities(new Drawn().Road("highway=primary", Enumerable.Range(0, 41).SelectMany(i => new[] { i * 30000.0, i % 2 * 7000.0 }).ToArray()), 12);
        moved = RoadChanges.Moved(ground, Before, At(corrected, After), After).ToList();
        Check(moved.Count == 1 && moved[0].Key == "C5" && Math.Abs(moved[0].Value - 12) < 6, "one that moved 12 m: " + string.Join(", ", moved.Select(m => m.Key + " " + F(m.Value))));
    }

    static void TestPlaceThatComesBack()
    {
        Drawn Map(double shop, bool farm)
        {
            var d = new Drawn().Road("highway=primary", 0, 0, 5000, 0).Place("Depot", 0, 20).Place("Shop", 4000, shop);
            return farm ? d.Place("Farm", 2500, 30) : d;
        }
        RoadImportResult At(Drawn map, double scale) => map.Import(s => { s.Scale = scale; s.Origin = null; });
        // the scene as an import leaves it: the places of its files where the map says, the others where they stood
        var scene = new Dictionary<string, (double x, double z)>(StringComparer.Ordinal);
        RoadImportResult roads = null;
        double drawn = 0;
        List<string> Import(Drawn map, double scale)
        {
            var made = At(map, scale);
            List<string> told = null;
            if (roads != null)
            {
                var ground = scene.ToDictionary(p => p.Key, p => roads.Projection.ToGeo(p.Value.x * drawn, p.Value.z * drawn));
                var notBefore = RoadChanges.NotInTheMapBefore(scene.Keys, roads.Network.Tracks, made);
                told = RoadChanges.Told(RoadChanges.Moved(ground, drawn, made, scale, notBefore), RoadChanges.KilometresByClass(roads.Network.Tracks, "access"),
                                        RoadChanges.KilometresByClass(made.Network.Tracks, "access"), notBefore: notBefore);
            }
            foreach (string id in made.Report.Places.Select(p => p.Key)) { var n = made.Network.Nodes.Find(o => o.Id == id); scene[id] = (n.X, n.Z); }
            (roads, drawn) = (made, scale);
            return told;
        }
        Import(Map(40, true), 100);
        Check(Import(Map(40, true), 50).Single().StartsWith("No place moved"), "every place in the files: another scale moves none");
        Import(Map(40, false), 50);
        Import(Map(40, false), 100);
        string said = string.Join(" ", Import(Map(340, true), 100));
        Check(said == "Places moved: 'Shop' 300 m. Places of the scene that the map before did not have, put where the files say: 'Farm'.", "only the one that moved: " + said);
        said = string.Join(" ", Import(Map(340, true), 100));
        Check(said.StartsWith("No place moved"), "from then on it is one of the map: " + said);
    }

    static void TestTagOfAll()
    {
        string Tags(string had, string tag, params string[] files)
        {
            var a = RoadAnswers.Parse(had);
            a.SetTagOfAll(tag);
            return string.Join(" ", files.Select(f => a.Of("tag", f) ?? "-"));
        }
        // as an import keeps them: what holds for all, file by file too
        string Kept(string said, params string[] files) => RoadAnswers.Parse(said).OfEach(files).ToJson();
        Check(Tags(Kept("{\"tag\":{\"own.geojson\":\"\",\"(rest)\":\"shop\"}}", "town.osm", "own.geojson"), "amenity", "town.osm", "own.geojson", "new.osm") == "amenity  amenity", "a file that was given none keeps having none");
        Check(Tags(Kept("{\"tag\":\"shop\"}", "a.osm", "b.osm"), "amenity", "a.osm", "b.osm") == "amenity amenity", "a tag of all, kept file by file");
        Check(Tags(Kept("{\"tag\":{\"a.osm\":\"shop\",\"b.osm\":\"office\"}}", "a.osm", "b.osm"), "amenity", "a.osm", "b.osm") == "amenity amenity", "the tag of one file");
        Check(Tags(Kept("{\"tag\":\"\"}", "a.geojson", "b.geojson"), "shop", "a.geojson", "b.geojson") == "shop shop", "none of all");
        Check(Tags("", "shop", "a.osm") == "shop", "the first");
    }

    static void TestLacking()
    {
        string Nodes(params int[] ids) => string.Concat(ids.Select(i => $"<node id='{i}' lat='43.5' lon='{F(-8.2 + 0.001 * i)}'/>"));
        string Road(params int[] ids) => "<way id='1'>" + string.Concat(ids.Select(i => $"<nd ref='{i}'/>")) + "<tag k='highway' v='primary'/></way>";
        var broken = GeoFiles.Parse("<!DOCTYPE osm><osm>" + Nodes(6, 1, 3, 7) + Road(6, 1, 2, 3, 7) + "</osm>");
        Check(broken.Roads.Count == 2 && broken.RoadsBroken == 1 && broken.Remarks().Single().Contains("lack points in the middle: 1"), string.Join(" ", broken.Remarks()));
        Check(RoadSurvey.Of(broken).Notes.Exists(n => n.Contains("lack points in the middle")) && RoadImport.Build(broken).Report.ToString().Contains("lack points in the middle"), "said before and after");
        Check(GeoFiles.Parse("<osm>" + Nodes(1, 2) + Road(9, 1, 2, 8) + "</osm>").Remarks().Count == 0, "at the edge of an extract it is usual");
        var none = GeoFiles.Parse("<osm>" + Road(1, 2) + "</osm>");
        Check(none.RoadsWithoutPoints == 1, "no point at all");
        Throws<FormatException>(() => RoadImport.Build(none), "points are not in the file: 1", "not only that there are none");
        var far = GeoFiles.Parse(Collection(Feature("LineString", "[[-8.2,43.5],[-8.19,43.5],[0,0]]")));
        Check(far.Remarks().Single().Contains("km straight") && far.Remarks()[0].Contains("to 0, 0:"), "a point at 0, 0");
    }
}
