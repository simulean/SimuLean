using System;
using System.IO;
using System.Linq;
using SimuLean.Unity;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Gis.Editor
{
    /// <summary>Raises the buildings of a map round the places of a network (<see cref="BuildingsOnMap"/>): from a server of OpenStreetMap data, or a file of
    /// the person. It says how many there are and asks the height of those whose data do not say it before anything is raised.</summary>
    public sealed class MapBuildingsWindow : EditorWindow
    {
        [SerializeField] private UnityTransportNetwork network;
        [SerializeField] private float around = 0.3f;
        [SerializeField] private string area = "", file = "", height = "", property = "";
        [SerializeField] private bool ofArea;
        private readonly ServerList servers = new ServerList(RoadSource.Way.Overpass);
        private MapBuildings.Look look;
        private BuildingAnswers answers;
        private BuildingRequest where, asked;
        private string said = "";
        private MessageType kind;
        private Vector2 scroll;
        private float spread;
        private RoadDownloads.Job shown;

        public static void Open(UnityTransportNetwork network)
        {
            var w = GetWindow<MapBuildingsWindow>(true, "The Buildings round the Places");
            w.minSize = new Vector2(430, 460);
            w.network = network != null ? network : UnityCompat.FindAny<UnityTransportNetwork>();
        }

        private void OnInspectorUpdate()
        {
            if (shown == null) return;
            if (shown.State != "running")
            {
                var job = shown;
                shown = null;
                job.Told = true;
                if (job.State == "done") Try(() => LookAt(job.File, asked));
                else { said = job.State == "failed" ? job.Error : "Stopped."; kind = MessageType.Warning; }
            }
            Repaint();
        }

        private void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            EditorGUI.BeginChangeCheck();
            network = (UnityTransportNetwork)EditorGUILayout.ObjectField(new GUIContent("Network", "The roads the buildings go beside: imported from a map, they say where."), network, typeof(UnityTransportNetwork), true);
            if (EditorGUI.EndChangeCheck()) look = null;
            var there = BuildingsOnMap.Of(network);
            if (there != null)
            {
                bool now = EditorGUILayout.Toggle(new GUIContent("Show the Buildings", "In the editor and in the runs."), there.gameObject.activeSelf);
                if (now != there.gameObject.activeSelf) { Undo.RecordObject(there.gameObject, "Show the buildings"); there.gameObject.SetActive(now); }
                if (there.credit.Length > 0) EditorGUILayout.LabelField("Name their source where you show them: " + there.credit, EditorStyles.wordWrappedMiniLabel);
            }
            EditorGUILayout.Space();

            EditorGUILayout.LabelField("Which", EditorStyles.boldLabel);
            ofArea = EditorGUILayout.Popup("Look", ofArea ? 1 : 0, new[] { "Round Each Place of the Network", "In an Area" }) == 1;
            if (ofArea) area = EditorGUILayout.TextField(new GUIContent("Place", "The link of a map page, a point 'latitude,longitude', or corners 'west,south,east,north'."), area);
            around = EditorGUILayout.FloatField(new GUIContent("Kilometres Around", "To each side. A town has thousands of buildings in each square kilometre: a few hundred metres are enough to know a place."), around);
            string wrong = "";
            servers.Draw(ref wrong);
            if (!string.IsNullOrEmpty(wrong)) { said = wrong; kind = MessageType.Error; } else if (wrong == null) said = "";
            var source = servers.Chosen("Server");
            var job = RoadDownloads.Current;
            bool ready = network != null && !EditorApplication.isPlayingOrWillChangePlaymode;
            if (job != null && job.State == "running")
            {
                EditorGUILayout.LabelField($"Downloading… {job.Bytes / 1048576.0:0.0} MB");
                if (GUILayout.Button("Stop", GUILayout.Height(28))) job.Stop.Cancel();
            }
            else
                using (new EditorGUI.DisabledScope(source == null || !ready))
                    if (GUILayout.Button(new GUIContent(source == null ? "Turn On a Server First" : "Look for Them", "The server gets the area, or the points of the places and the distance; nothing else of the model."), GUILayout.Height(28)))
                        Try(() =>
                        {
                            look = null;
                            asked = Asked();
                            string had = BuildingsOnMap.Had(network, asked);
                            if (had != null) return LookAt(had, asked);
                            shown = BuildingsOnMap.Ask(network, source, asked);
                            return "";
                        });
            using (new EditorGUI.DisabledScope(!ready))
                if (GUILayout.Button(new GUIContent("Or Choose a File…", "The outlines of a layer (GeoJSON, in longitude and latitude) or an OpenStreetMap file (.osm): all of them, or those of the area above.")))
                {
                    string f = EditorUtility.OpenFilePanelWithFilters("The buildings of a map", "", new[] { "Maps", "geojson,json,osm" });
                    if (!string.IsNullOrEmpty(f)) 
                    {
                        shown = null;       // (one that is on its way stays in its folder: this file was chosen after it)
                        Try(() => LookAt(f, ofArea ? Asked() : null));
                    }
                    GUIUtility.ExitGUI();
                }

            if (look != null) Found(ready);
            if (said.Length > 0) EditorGUILayout.HelpBox(said, kind);
            EditorGUILayout.EndScrollView();
        }

        private BuildingRequest Asked()
        {
            if (ofArea && string.IsNullOrWhiteSpace(area)) throw new FormatException("Say the area: a point 'latitude,longitude', the link of a map page, or corners.");
            return BuildingsOnMap.Request(network, ofArea ? area : "", around);
        }

        private string LookAt(string f, BuildingRequest w)
        {
            file = f;
            where = w;
            look = null;
            answers = BuildingsOnMap.Known(network, f, w);
            look = BuildingsOnMap.Look(f, answers, w);
            property = answers.HeightProperty ?? "";
            spread = (float)answers.Spread * 100;
            height = (answers.Height ?? look.Proposal).ToString(System.Globalization.CultureInfo.InvariantCulture);
            return "";
        }

        private void Found(bool ready)
        {
            EditorGUILayout.Space();
            int unsaid = look.Buildings.Count(b => b.Assumed);
            EditorGUILayout.LabelField($"{look.Buildings.Count} buildings; {look.Said} say their height.", EditorStyles.boldLabel);
            if (look.Properties.Count > 0 || property.Length > 0)
            {
                var names = new[] { "(none)" }.Concat(look.Properties).Concat(property.Length > 0 && !look.Properties.Contains(property) ? new[] { property } : new string[0]).ToArray();
                int at = Math.Max(0, Array.IndexOf(names, property)), now = EditorGUILayout.Popup(new GUIContent("Which Is the Height", "The property of the data with the height in metres."), at, names.Select(n => new GUIContent(n)).ToArray());
                if (now != at)
                    Try(() =>
                    {
                        property = now == 0 ? "" : names[now];
                        answers.HeightProperty = property.Length > 0 ? property : null;
                        look = BuildingsOnMap.Look(file, answers, where);
                        return "";
                    });
            }
            if (unsaid > 0) height = EditorGUILayout.TextField(new GUIContent($"Height of the {(look.Said == 0 ? "Buildings" : "Others")} (m)", answers.Height.HasValue ? "What you said of these before." : look.Said >= 10 ? "Proposed: the middle height of those that say it." : "Proposed: two floors."), height);
            if (unsaid > 0) spread = EditorGUILayout.Slider(new GUIContent("Vary It by up to (%)", "Each building a little higher or lower, always the same one, so a street is not all alike (0: none)."), spread, 0, 90);
            if (answers.Heights.Count > 0) EditorGUILayout.LabelField("But, as you said before: " + string.Join(", ", answers.Heights.Select(h => $"{h.Key} {h.Value} m")), EditorStyles.wordWrappedMiniLabel);
            using (new EditorGUI.DisabledScope(!ready))
                if (GUILayout.Button("Raise Them", GUILayout.Height(28)) &&
                    (look.Buildings.Count <= BuildingsOnMap.Many || EditorUtility.DisplayDialog("Many buildings", $"{look.Buildings.Count} buildings make a large file and a heavier scene. Fewer metres round each place are lighter.", "Raise Them", "Cancel")))
                    Try(() =>
                    {
                        if (unsaid > 0) answers.With("{\"height\":" + SimuLean.Data.MiniJson.Serialize(height.Trim()) + ",\"spread\":" + (spread / 100).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "}");
                        look = BuildingsOnMap.Look(file, answers, where);
                        string but = BuildingsOnMap.Raise(network, look, answers, file, where);
                        string done = $"{look.Buildings.Count} buildings looked at and raised. {but}";
                        look = null;
                        return done;
                    });
        }

        private void Try(Func<string> act)
        {
            try { said = act(); kind = MessageType.Info; }
            catch (Exception e) when (e is FormatException || e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException) { said = e.Message; kind = MessageType.Error; }
        }
    }
}
