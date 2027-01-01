using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SimuLean.Data;
using SimuLean.Unity;
using SimuLean.Unity.Editor;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Gis.Editor
{
    /// <summary>Imports the roads and places of map files into the scene's network (<see cref="RoadImporter"/>). It looks at each file as it is
    /// added and shows what the data do not say, with what would be assumed.</summary>
    public sealed class RoadImportWindow : EditorWindow
    {
        [SerializeField] private List<string> files = new List<string>();
        [SerializeField] private UnityTransportNetwork network;
        [SerializeField] private string answered = "";
        [SerializeField] private bool drawingShown;
        private GeoMap map;
        private RoadSurvey survey;
        private string mapOf = "", said = "", preview = "", good = "";
        private MessageType kind;
        private Vector2 scroll;
        private bool look = true;

        /// <summary>The folder where the choice of a file begins (empty: where the system left it).</summary>
        internal static string StartIn = "";

        public static void Open()
        {
            var w = GetWindow<RoadImportWindow>("Import Roads");
            w.minSize = new Vector2(430, 420);
            if (w.network == null) w.network = UnityCompat.FindAny<UnityTransportNetwork>();
        }

        internal static void AddFile(string file)
        {
            Open();
            var w = GetWindow<RoadImportWindow>("Import Roads");
            if (!w.files.Contains(file)) w.files.Add(file);
            w.look = true;
            w.Repaint();
        }

        private void OnEnable() => look = true;

        // Reads the files when they changed, and asks again what is open with the answers there are.
        private void Look()
        {
            look = false;
            preview = "";
            if (files.Count == 0) { map = null; survey = null; mapOf = said = ""; return; }
            try
            {
                var answers = RoadImporter.Known(network, files).With(RoadAnswers.Parse(answered));
                string of = string.Join("|", files.Select(f => f + answers.Of("tag", Path.GetFileName(f)) + File.GetLastWriteTimeUtc(f).Ticks));
                if (map == null || mapOf != of) { map = RoadImporter.Read(files, answers); mapOf = of; }
                survey = RoadSurvey.Of(map, answers);
                var made = survey.Preview(out string problem);
                preview = problem ?? (made == null ? "" : $"{made.Report.KilometresKept:0.#} km of road, {made.Report.Tracks} tracks, {made.Report.Places.Count} places.");
                kind = problem != null ? MessageType.Warning : MessageType.Info;
                said = "";
                good = answered;
            }
            catch (Exception e) when (Expected(e))
            {
                // an answer that cannot be goes, and what was asked stays on screen; a file that cannot be read has nothing to ask
                if (survey != null && answered != good) answered = good; else survey = null;
                said = e.Message;
                kind = MessageType.Error;
            }
        }

        private static bool Expected(Exception e) => e is FormatException || e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException;

        private void Answer(string key, string of, object value)
        {
            var a = RoadAnswers.Parse(answered);
            a.Set(key, of, value);
            answered = a.ToJson();
            look = true;
        }

        private void OnGUI()
        {
            if (look && Event.current.type == EventType.Layout) Look();
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUILayout.HelpBox("Roads and places from GeoJSON (what a GIS program exports) or OpenStreetMap (.osm) files, in longitude and latitude. The model keeps " +
                                    "the network and runs without the files. Read the licence of the data before publishing them.", MessageType.None);
            for (int i = 0; i < files.Count; i++)
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(new GUIContent(Path.GetFileName(files[i]), files[i]));
                    if (GUILayout.Button("Remove", GUILayout.Width(70))) { files.RemoveAt(i); look = true; break; }
                }
            using (new EditorGUILayout.HorizontalScope())
            {
                bool add = GUILayout.Button("Add a File…");
                GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Add a File…");
                if (add)
                {
                    string f = EditorUtility.OpenFilePanelWithFilters("Roads or places", StartIn, new[] { "Maps", "geojson,json,osm,xml", "All files", "*" });
                    if (!string.IsNullOrEmpty(f) && !files.Contains(f)) { files.Add(f); look = true; }
                }
                if (GUILayout.Button(new GUIContent("Download an Area…", "Asks a server of your choice for the roads of an area and adds its file here."))) RoadDownloadWindow.Open();
            }
            EditorGUILayout.Space();
            EditorGUI.BeginChangeCheck();
            network = (UnityTransportNetwork)EditorGUILayout.ObjectField(new GUIContent("Network", "Where they go (empty = a new one). One that has roads gets them replaced; its places are moved, not the elements on them, which keep them as their Location; what was answered is remembered."), network, typeof(UnityTransportNetwork), true);
            if (EditorGUI.EndChangeCheck()) look = true;
            if (survey != null) { Drawing(); Questions(); }
            EditorGUILayout.Space();
            if (preview.Length > 0) EditorGUILayout.HelpBox(preview, kind);
            int missing = survey?.Questions.Count(q => q.NeedsAnswer) ?? 0;
            string label = missing > 0 ? missing == 1 ? "1 Answer Missing" : $"{missing} Answers Missing" : survey != null && survey.Open.Any() ? "Import with These Assumptions" : "Import";
            using (new EditorGUI.DisabledScope(survey == null || missing > 0 || EditorApplication.isPlayingOrWillChangePlaymode))
            {
                bool import = GUILayout.Button(label, GUILayout.Height(28));
                GuidedTour.Frame(GUILayoutUtility.GetLastRect(), "Import");
                if (import) Import();
            }
            if (said.Length > 0) EditorGUILayout.HelpBox(said, kind);
            using (new EditorGUI.DisabledScope(network == null || network.roads == null))
            {
                if (GUILayout.Button(new GUIContent("The Map under the Roads…", "Lays an aerial photo or a street map under the imported roads, in its place and at their scale."))) MapPictureWindow.Open(network);
                if (GUILayout.Button(new GUIContent("The Buildings round the Places…", "Raises the buildings of the map near the places, or in an area."))) MapBuildingsWindow.Open(network);
            }
            EditorGUILayout.EndScrollView();
        }

        private void Drawing()
        {
            drawingShown = EditorGUILayout.Foldout(drawingShown, "Drawing and Places", true);
            if (!drawingShown) return;
            var s = survey.Settings;
            EditorGUI.indentLevel++;
            foreach (string f in files.Select(Path.GetFileName))
                Text("tag", "Tag of the Places" + (files.Count > 1 ? ", " + f : ""), "Which points are places, as shop or amenity=hospital (empty = every point of a GeoJSON file, none of an OpenStreetMap one).",
                     survey.Answers.Of("tag", f) as string ?? "", files.Count > 1 ? f : null);
            Number("scale", "Scale 1:", "Metres of the ground in a metre of the scene. Lengths and speeds stay real.", s.Scale);
            Number("tolerance", "Tolerance (m)", "How far the drawing may be from the road: points that change it less are left out. Lengths stay those of the road.", s.Tolerance);
            Number("reach", "Reach of a Place (m)", "A place farther than this from every road is an error.", s.PlaceReach);
            Number("joinReach", "Reach of a Joint (m)", "A road that ends within this distance of another without touching it is asked about.", s.JoinReach);
            bool lorries = s.AccessProperties.Contains("hgv"), now = EditorGUILayout.Toggle(new GUIContent("For Lorries", "Leaves out the roads closed to them (the hgv tag)."), lorries);
            if (now != lorries) Answer("lorries", null, now);
            if (network != null && network.roads != null)
            {
                bool meant = s.MeantElsewhere == true;
                now = EditorGUILayout.Toggle(new GUIContent("Another Region", "This map is meant to be far from the one the network had: neither the import nor a run warns of it."), meant);
                if (now != meant) Answer("elsewhere", null, now ? "yes" : null);
            }
            EditorGUI.indentLevel--;
        }

        private void Text(string key, string label, string tip, string value, string of)
        {
            string now = EditorGUILayout.DelayedTextField(new GUIContent(label, tip), value);
            if (now != value) Answer(key, of, now.Trim());
        }

        private void Number(string key, string label, string tip, double value)
        {
            double now = EditorGUILayout.DelayedDoubleField(new GUIContent(label, tip), value);
            if (now != value) Answer(key, null, now);
        }

        // ── what the data do not say ─────────────────────────────────────────

        private static readonly string[] Uses = { "Choose…", "Use", "As a motorway", "Leave out" };

        private void Questions()
        {
            EditorGUILayout.Space();
            if (survey.Questions.Count == 0) EditorGUILayout.LabelField("The data say everything that is needed.", EditorStyles.boldLabel);
            else EditorGUILayout.LabelField("What the data do not say", EditorStyles.boldLabel);
            foreach (var q in survey.Questions.Where(q => q.Key != "classes").ToList())
            {
                EditorGUILayout.LabelField(q.Text, EditorStyles.wordWrappedMiniLabel);
                var options = q.Options.ToList();
                string now = Convert.ToString(q.Answer ?? q.Proposal, System.Globalization.CultureInfo.InvariantCulture);
                int at = options.IndexOf(now);
                if (at < 0) { options.Insert(0, "Choose…"); at = 0; }
                int chosen;
                using (new EditorGUILayout.HorizontalScope())
                {
                    chosen = EditorGUILayout.Popup(q.Of ?? " ", at, options.ToArray());
                    State(q);
                }
                if (chosen != at && options[chosen] != "Choose…") Answer(q.Key, q.Of, options[chosen]);
                EditorGUILayout.Space(2);
            }
            var classes = survey.Questions.Where(q => q.Key == "classes").ToList();
            if (classes.Count > 0)
            {
                EditorGUILayout.LabelField("Classes of road: the speed to assume where the data say no limit, and what to do with those SimuLean does not know.", EditorStyles.wordWrappedMiniLabel);
                foreach (var q in classes) Class(q);
            }
            foreach (string n in survey.Notes) EditorGUILayout.LabelField(n, EditorStyles.wordWrappedMiniLabel);
        }

        private void Class(RoadQuestion q)
        {
            object now = q.Answer ?? q.Proposal;
            var both = now as Dictionary<string, object>;
            string text = both != null ? "" : Convert.ToString(now, System.Globalization.CultureInfo.InvariantCulture);
            double speed = both != null ? both.GetDouble("kmh", 100) : double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double v) ? v : double.NaN;
            bool leftOut = text == "no" || text == "False", like = both == null && !leftOut && double.IsNaN(speed) && text.Length > 0;
            Rect row = EditorGUILayout.GetControlRect();
            Rect Part(float from, float width) => new Rect(row.xMax - from, row.y, width, row.height);
            EditorGUI.LabelField(new Rect(row.x, row.y, row.width - 360, row.height), new GUIContent(q.Of, q.Text));
            EditorGUI.LabelField(Part(360, 65), $"{q.Km:0.#} km");
            int at = now == null ? 0 : both != null ? 2 : leftOut ? 3 : 1, chosen = EditorGUI.Popup(Part(295, 110), at, Uses);
            if (chosen != at && chosen > 0)
                Answer("classes", q.Of, chosen == 3 ? "no" : chosen == 2 ? (object)new Dictionary<string, object> { ["kmh"] = double.IsNaN(speed) ? 100 : speed, ["like"] = "motorway" } : double.IsNaN(speed) ? 40 : speed);
            if (like) EditorGUI.LabelField(Part(180, 85), "as " + text);
            else if (at == 1 || at == 2)
            {
                double set = EditorGUI.DelayedDoubleField(Part(180, 45), GUIContent.none, speed);
                EditorGUI.LabelField(Part(132, 35), "km/h");
                if (set != speed) Answer("classes", q.Of, at == 2 ? (object)new Dictionary<string, object> { ["kmh"] = set, ["like"] = "motorway" } : set);
            }
            EditorGUI.LabelField(Part(95, 95), StateOf(q), q.NeedsAnswer ? EditorStyles.miniBoldLabel : EditorStyles.miniLabel);
        }

        private static string StateOf(RoadQuestion q) => q.NeedsAnswer ? "needs an answer" : q.Open ? "assumed" : "";

        private static void State(RoadQuestion q)
            => EditorGUILayout.LabelField(StateOf(q), q.NeedsAnswer ? EditorStyles.miniBoldLabel : EditorStyles.miniLabel, GUILayout.Width(95));

        private void Import()
        {
            try
            {
                var agreed = survey.Assume();
                var done = RoadImporter.Import(network, files, agreed, RoadImporter.AssetPathFor(files[0], RoadImporter.SceneOf(network)));
                network = done.Network;
                answered = "";      // (kept with the roads)
                Look();
                preview = "";
                said = done.Report + (done.PlacesNotInTheFiles.Count > 0 ? "\nStill in the scene and not in the files: " + string.Join(", ", done.PlacesNotInTheFiles) : "") + string.Concat(done.Changes.Concat(done.Stranded).Select(s => "\n" + s)) + (done.LeftBehind != null ? "\n" + done.LeftBehind : "") + "\nSaved in " + done.AssetPath;
                kind = MessageType.Info;
                Selection.activeGameObject = network.gameObject;
            }
            catch (Exception e) when (Expected(e))
            {
                said = e.Message;
                kind = MessageType.Error;
            }
            GUIUtility.ExitGUI();
        }
    }

    /// <summary>Asks a server the person chose for the roads of an area (<see cref="RoadDownloads"/>).</summary>
    public sealed class RoadDownloadWindow : EditorWindow
    {
        [SerializeField] private string area = "", tag = "";
        [SerializeField] private float around = 5;
        [SerializeField] private bool streets;
        private string said = "";
        private MessageType kind;
        private Vector2 scroll;
        private readonly ServerList servers = new ServerList(RoadSource.Way.Overpass, RoadSource.Way.GeoJson);
        private RoadDownloads.Job shown;

        public static void Open()
        {
            var w = GetWindow<RoadDownloadWindow>(true, "Download the Roads of an Area");
            w.minSize = new Vector2(430, 420);
        }

        private void OnInspectorUpdate()
        {
            var job = RoadDownloads.Current;
            if (job == null) return;
            if (job == shown && job.State != "running")
            {
                shown = null;
                if (job.State == "done") { said = $"{job.Roads} roads in {job.File}, added to the import."; kind = MessageType.Info; RoadImportWindow.AddFile(Path.GetFullPath(job.File)); }
                else { said = job.State == "failed" ? job.Error : "Stopped."; kind = MessageType.Warning; }
            }
            Repaint();
        }

        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            string wrong = "";
            servers.Draw(ref wrong);
            if (!string.IsNullOrEmpty(wrong)) { said = wrong; kind = MessageType.Error; } else if (wrong == null) said = "";
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField("Or a file from a page:", GUILayout.Width(130));
                if (GUILayout.Button(new GUIContent("BBBike", "Draw a rectangle on its page and ask for OSM XML or GeoJSON; then Add a File."))) Application.OpenURL("https://extract.bbbike.org/");
                if (GUILayout.Button(new GUIContent("Geofabrik", "Whole regions, large: cut and export the part you need with a GIS program."))) Application.OpenURL("https://download.geofabrik.de/");
            }
            EditorGUILayout.Space();
            EditorGUILayout.LabelField("What", EditorStyles.boldLabel);
            area = EditorGUILayout.TextField(new GUIContent("Place", "The link of a map page (openstreetmap.org: go to the place and copy the address), a point 'latitude,longitude', or two corners 'west,south,east,north'."), area);
            around = EditorGUILayout.FloatField(new GUIContent("Kilometres Around", "To each side of the point."), around);
            streets = EditorGUILayout.Toggle(new GUIContent("Streets Too", "Streets and service roads, not only the main roads."), streets);
            tag = EditorGUILayout.TextField(new GUIContent("Places to Bring", "A tag of OpenStreetMap, as shop=supermarket or amenity=hospital (empty = none)."), tag);

            RoadRequest request = null;
            string why = "";
            if (area.Trim().Length > 0)
                try { request = new RoadRequest { Area = GeoArea.Parse(area, around), Streets = streets, PlaceTag = tag }; request.Check(); }
                catch (FormatException e) { why = e.Message; request = null; }
            if (request != null) EditorGUILayout.LabelField($"{request.Area.SquareKm:0} km²");
            else if (why.Length > 0) EditorGUILayout.HelpBox(why, MessageType.Warning);

            var source = servers.Chosen("Server");
            var job = RoadDownloads.Current;
            if (job != null && job.State == "running")
            {
                EditorGUILayout.LabelField($"Downloading… {job.Bytes / 1048576.0:0.0} MB");
                if (GUILayout.Button("Stop", GUILayout.Height(28))) job.Stop.Cancel();
            }
            else
                using (new EditorGUI.DisabledScope(request == null || source == null))
                    if (GUILayout.Button(source == null ? "Turn On a Server First" : "Download", GUILayout.Height(28)))
                        try { shown = RoadDownloads.Start(source, request, null, RoadImporter.SceneOf(UnityCompat.FindAny<UnityTransportNetwork>())); said = ""; }
                        catch (Exception e) when (e is FormatException || e is IOException || e is InvalidOperationException) { said = e.Message; kind = MessageType.Error; }
            if (said.Length > 0) EditorGUILayout.HelpBox(said, kind);
            EditorGUILayout.EndScrollView();
        }
    }
}
