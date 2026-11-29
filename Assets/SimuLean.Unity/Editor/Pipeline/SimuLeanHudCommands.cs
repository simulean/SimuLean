using System;
using System.Collections.Generic;
using System.Linq;
using SimuLean.Results.Live;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The runtime HUD through the MCP: <c>simulean_hud</c> reads and sets the scene's <see cref="SimHud"/> profile — preset,
    /// model kind, panels, pins, theme, state dots, the bottleneck mark — and the clock's KPI display records, and answers
    /// what the HUD will show: its panels, the tiles, and the pins or records that do not resolve. Undoable as one step.
    /// </summary>
    public static partial class SimuLeanCommands
    {
        [CliCommand("simulean_hud", "The scene's runtime HUD. No argument = what it shows: preset, model kind (auto: read from " +
                                    "the model in Play), panels on / off, pinned KPIs and elements, theme, state dots, the bottleneck " +
                                    "mark, the clock's KPI display records and the problems (a pin or a record naming what the model " +
                                    "does not have); in Play also live: each KPI tile's current value, text, target and status " +
                                    "(Good, Warn, Bad). preset (Standard, Minimal, Analyst, Presentation), kind (Auto, Basic, Manufacturing, " +
                                    "Logistics, Service), panels 'flow=off;teams=on' (topBar, kpiStrip, flow, queues, teams, downtime, " +
                                    "legend, charts, names, connections), pins 'oee;Exit.output' (the KPI strip's tiles, in that order; 'element:Name' pins " +
                                    "an element), display 'oee: label=OEE format=P1 target=0.85;…' (the KPI display records, replaced; " +
                                    "append=true adds), theme (Dark, Light), badges (None, Stations, All), bottleneck (Auto, On, Off). " +
                                    "Undoable as one step.", Tags = new[] { Tag })]
        public static object Hud(
            [CliArg("preset", "Standard, Minimal, Analyst or Presentation (sets the panels and the rows; pins, theme and what is drawn over the model are kept).")] string preset = "",
            [CliArg("kind", "The model kind the panels are laid out for: Auto (from the model), Basic, Manufacturing, Logistics, Service.")] string kind = "",
            [CliArg("panels", "Panels on / off: 'flow=off;teams=on' (topBar, kpiStrip, flow, queues, teams, downtime, legend, charts, names, connections).")] string panels = "",
            [CliArg("pins", "KPI names or metric paths the KPI strip shows, in that order ('oee;Exit.output'; none = chosen automatically); 'element:Name' pins an element; '-' clears.")] string pins = "",
            [CliArg("display", "KPI display records 'name: key=value …' separated by ';' (replace the clock's list; with append=true, add).")] string display = "",
            [CliArg("append", "With display: add the records instead of replacing the list.")] bool append = false,
            [CliArg("theme", "Dark or Light.")] string theme = "",
            [CliArg("badges", "State dots over the model: None, Stations or All.")] string badges = "",
            [CliArg("bottleneck", "Mark the likely bottleneck: Auto (Manufacturing models), On, Off.")] string bottleneck = "")
            => AgentReply.Of(() => HudOf(preset, kind, panels, pins, display, append, theme, badges, bottleneck));

        private static T EnumArg<T>(string arg, string value) where T : struct
        {
            if (Enum.TryParse(value.Trim(), true, out T v) && Enum.IsDefined(typeof(T), v)) return v;
            throw new ArgumentException($"{arg}: '{value}' is not one of {string.Join(", ", Enum.GetNames(typeof(T)))}.");
        }

        private static object HudOf(string preset, string kind, string panels, string pins, string display, bool append,
                                    string theme, string badges, string bottleneck)
        {
            var scene = SceneManager.GetActiveScene();
            var hud = UnityCompat.FindInScene<SimHud>(scene)
                      ?? throw new ArgumentException("The scene has no runtime HUD: Tools ▸ SimuLean ▸ Set Up Scene adds it with the clock.");
            var clock = hud.simClock != null ? hud.simClock : UnityCompat.FindInScene<UnitySimClock>(scene);
            bool change = new[] { preset, kind, panels, pins, display, theme, badges, bottleneck }.Any(a => !string.IsNullOrWhiteSpace(a));
            if (change)
            {
                Undo.RecordObjects(clock != null ? new Object[] { hud, clock } : new Object[] { hud }, "SimuLean HUD");
                var p = hud.profile;
                if (!string.IsNullOrWhiteSpace(preset)) p.Apply(EnumArg<HudPreset>("preset", preset));
                if (!string.IsNullOrWhiteSpace(kind)) p.kind = EnumArg<HudKind>("kind", kind);
                if (!string.IsNullOrWhiteSpace(theme)) p.theme = EnumArg<HudTheme>("theme", theme);
                if (!string.IsNullOrWhiteSpace(badges)) p.badges = EnumArg<HudBadges>("badges", badges);
                if (!string.IsNullOrWhiteSpace(bottleneck)) p.bottleneck = EnumArg<HudBottleneck>("bottleneck", bottleneck);
                foreach (string part in (panels ?? "").Split(';').Select(x => x.Trim()).Where(x => x.Length > 0))
                {
                    int eq = part.IndexOf('=');
                    if (eq <= 0) throw new ArgumentException($"panels: '{part}' is not panel=on|off.");
                    string panel = part.Substring(0, eq).Trim(), v = part.Substring(eq + 1).Trim().ToLowerInvariant();
                    bool on = v == "on" || v == "true" || v == "1";
                    if (!on && v != "off" && v != "false" && v != "0") throw new ArgumentException($"panels: '{part}': on or off.");
                    SetPanel(p, panel, on);
                }
                if (!string.IsNullOrWhiteSpace(pins))
                {
                    p.pinnedKpis.Clear(); p.pinnedElements.Clear();
                    if (pins.Trim() != "-")
                        foreach (string pin in pins.Split(';').Select(x => x.Trim()).Where(x => x.Length > 0))
                            if (pin.StartsWith("element:", StringComparison.OrdinalIgnoreCase)) p.pinnedElements.Add(pin.Substring(8).Trim());
                            else p.pinnedKpis.Add(pin);
                }
                if (!string.IsNullOrWhiteSpace(display))
                {
                    if (clock == null) throw new ArgumentException("display: the scene has no simulation clock to keep the records on.");
                    var records = display.Split(';').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                    KpiDisplay.ParseAll(records);   // a malformed record fails here, naming it
                    if (!append) clock.KpiDisplay.Clear();
                    clock.KpiDisplay.AddRange(records);
                    EditorUtility.SetDirty(clock);
                }
                EditorUtility.SetDirty(hud);
                EditorSceneManager.MarkSceneDirty(scene);
            }
            return Describe(hud, clock);
        }

        private static void SetPanel(HudProfile p, string panel, bool on)
        {
            switch (panel.ToLowerInvariant())
            {
                case "topbar": p.topBar = on; break;
                case "kpistrip": case "kpis": p.kpiStrip = on; break;
                case "flow": p.flow = on; break;
                case "queues": p.queues = on; break;
                case "teams": p.teams = on; break;
                case "downtime": p.downtime = on; break;
                case "legend": p.legend = on; break;
                case "charts": p.charts = on; break;
                case "names": p.names = on; break;
                case "connections": p.connections = on; break;
                default:
                    throw new ArgumentException($"panels: '{panel}' is not a panel (topBar, kpiStrip, flow, queues, teams, downtime, legend, charts, names, connections).");
            }
        }

        /// <summary>The KPI tiles the HUD shows now (Play, after its first refresh), the strip's and its "more" menu's: name,
        /// label, value, the text drawn with its unit, target, status (Good, Warn, Bad, None), warming up (no value before the warm-up's end); null outside Play.</summary>
        internal static List<Dictionary<string, object>> LiveTiles(SimHud hud)
        {
            var summary = UnityEngine.Application.isPlaying ? hud?.Summary : null;
            if (summary == null) return null;
            return summary.Tiles.Select(t => (t, shown: true)).Concat(summary.MoreTiles.Select(t => (t, shown: false))).Select(x => new Dictionary<string, object>
            {
                ["name"] = x.t.Name, ["label"] = x.t.Label,
                ["value"] = double.IsNaN(x.t.Value) || double.IsInfinity(x.t.Value) ? null : (object)x.t.Value,
                ["text"] = (x.t.Text + (x.t.Unit.Length > 0 ? " " + x.t.Unit : "")).Trim(),
                ["target"] = double.IsNaN(x.t.Target) ? null : (object)x.t.Target,
                ["status"] = x.t.Status.ToString(),
                ["warmingUp"] = x.t.WarmingUp,
                ["inStrip"] = x.shown,
            }).ToList();
        }

        // what the HUD will show, and what it cannot resolve (checked against the scene's model, built as a run builds it)
        private static object Describe(SimHud hud, UnitySimClock clock)
        {
            var p = hud.profile;
            var problems = new List<string>();
            var kpiNames = new List<string>();
            SimuLean.Headless.HeadlessModelFactory model = null;
            try
            {
                var config = SceneExtractor.Extract(null).Config;
                model = new SimuLean.Headless.HeadlessModelFactory(new SimClock(1));
                model.BuildModel(config);
                if (model.Kpis != null) kpiNames.AddRange(model.Kpis.Names);
            }
            catch (Exception e) { problems.Add("the model does not build: " + e.Message); model = null; }
            if (model != null)
            {
                foreach (string pin in p.pinnedKpis)
                {
                    string why = KpiDisplayCheck.Problem(pin, model);
                    if (why != null) problems.Add("pin " + why);
                }
                foreach (string e in p.pinnedElements)
                    if (model.Find(e) == null) problems.Add($"pinned element '{e}': no such element.");
            }
            var panels = new Dictionary<string, bool>
            {
                ["topBar"] = p.topBar, ["kpiStrip"] = p.kpiStrip, ["flow"] = p.flow, ["queues"] = p.queues, ["teams"] = p.teams,
                ["downtime"] = p.downtime, ["legend"] = p.legend, ["charts"] = p.charts, ["names"] = p.names, ["connections"] = p.connections,
            };
            return new
            {
                preset = p.preset.ToString(), kind = p.kind.ToString(), theme = p.theme.ToString(), badges = p.badges.ToString(),
                bottleneck = p.bottleneck.ToString(), panels, rows = new { stations = p.topStations, queues = p.topQueues, tiles = p.maxTiles },
                pins = p.pinnedKpis, pinnedElements = p.pinnedElements, kpis = kpiNames.Where(k => !k.StartsWith("_", StringComparison.Ordinal)).ToList(),
                display = clock != null ? clock.KpiDisplay.ToList() : new List<string>(),
                // in Play: what each KPI tile shows now — its value, the text drawn, its target and its state (read-only)
                live = LiveTiles(hud),
                problems,
                note = p.kind == HudKind.Auto ? "kind Auto: the HUD reads the kind from the model when it runs (Manufacturing marks the likely bottleneck)." : null,
            };
        }
    }
}
