using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Pipeline.Commands;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The runtime HUD driven as a user drives it, in Play: an object selected as a click selects it (the inspector drawer
    /// opens on its element, item, team or member), a top-bar menu opened, a workspace shown, everything closed — and the
    /// HUD's state answered as text. What it looks like is <c>simulean_capture screen=true</c>. Read-only towards the model:
    /// it selects and opens panels, it never moves an item or schedules an event.
    /// </summary>
    public static class SimuLeanHudInteractCommands
    {
        private const string Tag = "simulean";

        [CliCommand("simulean_hud_interact", "The runtime HUD in Play, driven as a user drives it (simulean_hud configures it): action=state (default) answers what it " +
                                    "shows — the workspace, the open menu, the selection and what the inspector drawer shows (its title, state and the rows " +
                                    "of its open tab as text); " +
                                    "select object=… selects it as a click does (an element, a team member by name, item@Element: the first " +
                                    "item inside it; the " +
                                    "drawer opens on it); tab name=kpis|charts|detail opens that tab of the drawer; menu name=views|customize|kpis|run|seed|help opens that top-bar menu; " +
                                    "workspace name=run|data|experiment|results; close closes the menus and the selection. See it with simulean_capture " +
                                    "screen=true. Needs Play (simulean_capture at=… exitPlay=false pauses the run at a moment).",
                    Tags = new[] { Tag })]
        public static object HudInteract(
            [CliArg("action", "state (default) | select | tab | menu | workspace | close.")] string action = "state",
            [CliArg("object", "select: the object (a name or path; a team member by its name, e.g. 'Robots 3'; item@Element = the first item inside that element).")] string @object = "",
            [CliArg("name", "tab: kpis, charts or detail; menu: views, customize, kpis, run, seed or help; workspace: run, data, experiment or results.")] string name = "")
            => AgentReply.Of(() => HudOf(action, @object, name));

        private static object HudOf(string action, string target, string name)
        {
            if (!EditorApplication.isPlaying)
                throw new InvalidOperationException("simulean_hud_interact needs Play: pause the run at a moment with simulean_capture at=… exitPlay=false.");
            var hud = UnityCompat.FindAll<SimHud>().FirstOrDefault(h => h != null && !h.ForVideo)
                      ?? throw new InvalidOperationException("No runtime HUD in the scene (SimuLean ▸ Set Up Scene adds one to the clock).");
            switch ((action ?? "").Trim().ToLowerInvariant())
            {
                case "":
                case "state":
                    break;
                case "select":
                {
                    var camera = hud.cameraController ?? throw new InvalidOperationException("No camera controller: nothing selects in this scene.");
                    var picked = SelectionOf(target);
                    var team = picked.GetComponent<UnityResourceTeam>();
                    if (team != null) hud.OpenTeam(team.TeamName);   // as a click on its row: a team has no visual to pick
                    else camera.Select(picked);
                    break;
                }
                case "tab":
                    SelectTab(hud.Inspector, name);
                    break;
                case "menu":
                    if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException($"menu: give its name, one of {string.Join(", ", SimHud.MenuNames)}.");
                    hud.OpenMenuNamed(name);
                    break;
                case "workspace":
                {
                    string w = (name ?? "").Trim().ToLowerInvariant();
                    if (w == "run") hud.ShowWorkspace(HudWorkspace.Run);
                    else if (w == "data") hud.ShowWorkspace(HudWorkspace.Data);
                    else if (w == "experiment" || w == "results")
                    {
                        var asked = w == "experiment" ? HudWorkspace.Experiment : HudWorkspace.Results;
                        hud.ShowWorkspace(asked);
                        if (hud.Workspace != asked)
                            throw new ArgumentException(asked == HudWorkspace.Experiment ? "workspace: this model declares no experiment (its model card has none), so its HUD has no Experiment tab."
                                                                                         : "workspace: no results to show yet: the Results tab opens after an experiment has run.");
                    }
                    else throw new ArgumentException($"workspace: '{name}' — run, data, experiment or results.");
                    break;
                }
                case "close":
                    hud.ClosePopover();
                    hud.Inspector?.Close();
                    hud.cameraController?.Select(null);
                    break;
                default:
                    throw new ArgumentException($"action: '{action}' — state, select, tab, menu, workspace or close.");
            }
            return StateOf(hud);
        }

        /// <summary>The drawer's tabs, by the names <c>action=tab</c> takes.</summary>
        internal static readonly string[] Tabs = { "kpis", "charts", "detail" };

        /// <summary>Opens a tab of the drawer, as a click on it does; refuses one that what is shown does not have.</summary>
        internal static void SelectTab(ElementInspector inspector, string name)
        {
            int tab = Array.IndexOf(Tabs, (name ?? "").Trim().ToLowerInvariant());
            if (tab < 0) throw new ArgumentException($"tab: '{name}' — kpis, charts or detail.");
            if (inspector == null || !inspector.IsOpen) throw new InvalidOperationException("tab: the drawer is closed: open it with action=select object=….");
            if (tab == 1 && !inspector.ShowsElement) throw new ArgumentException("tab: a team or an item has no charts: kpis or detail.");
            inspector.SelectTab(tab);
        }

        /// <summary>What the drawer shows, as text: its title, state, open tab and that tab's rows (a chart by its title and
        /// series); null when it is closed.</summary>
        internal static Dictionary<string, object> DrawerRows(ElementInspector inspector)
        {
            var view = inspector != null ? inspector.Refresh() : null;   // now: the next frame may be far (a paused editor)
            if (view == null) return null;
            int tab = inspector.CurrentTab;
            var answer = new Dictionary<string, object> { ["title"] = view.Title, ["subtitle"] = view.Subtitle, ["state"] = view.StateText, ["tab"] = Tabs[tab] };
            if (tab == 1)
                answer["charts"] = view.Charts.Select(ch => (object)new Dictionary<string, object>
                {
                    ["title"] = ch.Title, ["series"] = ch.Series.Select(s => string.IsNullOrEmpty(s.Note) ? s.Name : s.Name + ": " + s.Note).ToList(),
                }).ToList();
            else
                answer["rows"] = (tab == 2 ? view.Detail : view.Kpis).Select(r => (object)(r.Header
                    ? new Dictionary<string, object> { ["section"] = r.Label }
                    : string.IsNullOrEmpty(r.Note) ? new Dictionary<string, object> { ["label"] = (r.Label ?? "").Trim(), ["value"] = r.Value }
                    : new Dictionary<string, object> { ["label"] = (r.Label ?? "").Trim(), ["value"] = r.Value, ["note"] = r.Note })).ToList();
            return answer;
        }

        // what select= names: item@Element (the first item inside that element that has a visual), else an object by name
        internal static GameObject SelectionOf(string target)
        {
            string t = (target ?? "").Trim();
            if (!t.StartsWith("item@", StringComparison.OrdinalIgnoreCase)) return SimuLeanCommands.FindObject(t);
            string holder = t.Substring(5).Trim();
            var element = UnityCompat.FindAll<SElement>().FirstOrDefault(e => e != null && e.name == holder)
                          ?? throw new ArgumentException($"select: no element '{holder}' (item@ names the element that holds the item).");
            // all its engine elements: a sorter's or a carousel's items are on the parts of its loop
            foreach (var part in ViewStateCheck.EngineElementsOf(element))
                if (part.StatsCollector?.ItemsInside is { } inside)
                    foreach (Item item in inside)
                        if (item.vItem is GameObject g && g != null) return g;
            throw new ArgumentException($"select: '{holder}' holds no item with a visual now.");
        }

        private static Dictionary<string, object> StateOf(SimHud hud)
        {
            var rows = DrawerRows(hud.Inspector);   // first: what has left the model closes the drawer
            var shown = hud.Inspector != null ? hud.Inspector.Shown : null;
            string drawer = shown switch
            {
                null => null,
                Element e => $"element '{e.Name}'",
                Item it => $"item #{it.GetId()}",
                _ => $"team '{shown}'",
            };
            var state = new Dictionary<string, object>
            {
                ["workspace"] = hud.Workspace.ToString().ToLowerInvariant(),
                ["menu"] = hud.OpenMenuName,
                ["selected"] = hud.cameraController != null && hud.cameraController.Selected != null ? hud.cameraController.Selected.name : null,
                ["drawer"] = drawer,
                ["drawerShows"] = rows,
                ["menus"] = SimHud.MenuNames.ToList(),
                ["see"] = "simulean_capture screen=true",
            };
            var sim = UnitySimClock.Instance;
            if (sim != null && sim.clock != null) state["now"] = sim.clock.GetSimulationTime();
            return state;
        }
    }
}
