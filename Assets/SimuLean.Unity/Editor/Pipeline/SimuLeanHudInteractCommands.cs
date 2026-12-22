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
                                    "shows — the workspace, the open menu, the selection and what the inspector drawer shows; " +
                                    "select object=… selects it as a click does (an element, a team member by name, item@Element: the first " +
                                    "item inside it; the " +
                                    "drawer opens on it); menu name=views|customize|kpis|run|seed|help opens that top-bar menu; " +
                                    "workspace name=run|data; close closes the menus and the selection. See it with simulean_capture " +
                                    "screen=true. Needs Play (simulean_capture at=… exitPlay=false pauses the run at a moment).",
                    Tags = new[] { Tag })]
        public static object HudInteract(
            [CliArg("action", "state (default) | select | menu | workspace | close.")] string action = "state",
            [CliArg("object", "select: the object (a name or path; a team member by its name, e.g. 'Robots 3'; item@Element = the first item inside that element).")] string @object = "",
            [CliArg("name", "menu: views, customize, kpis, run, seed or help; workspace: run or data.")] string name = "")
            => AgentReply.Of(() => HudOf(action, @object, name));

        private static object HudOf(string action, string target, string name)
        {
            if (!EditorApplication.isPlaying)
                throw new InvalidOperationException("simulean_hud_interact needs Play: pause the run at a moment with simulean_capture at=… exitPlay=false.");
            var hud = UnityCompat.FindAll<SimHud>().FirstOrDefault(h => h != null && !h.ForVideo)
                      ?? throw new InvalidOperationException("No runtime HUD in the scene (Tools ▸ SimuLean ▸ Set Up Scene adds one to the clock).");
            switch ((action ?? "").Trim().ToLowerInvariant())
            {
                case "":
                case "state":
                    break;
                case "select":
                {
                    var camera = hud.cameraController ?? throw new InvalidOperationException("No camera controller: nothing selects in this scene.");
                    camera.Select(SelectionOf(target));
                    break;
                }
                case "menu":
                    if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException($"menu: give its name, one of {string.Join(", ", SimHud.MenuNames)}.");
                    hud.OpenMenuNamed(name);
                    break;
                case "workspace":
                {
                    string w = (name ?? "").Trim().ToLowerInvariant();
                    if (w == "run") hud.ShowWorkspace(HudWorkspace.Run);
                    else if (w == "data") hud.ShowWorkspace(HudWorkspace.Data);
                    else throw new ArgumentException($"workspace: '{name}' — run or data.");
                    break;
                }
                case "close":
                    hud.ClosePopover();
                    hud.Inspector?.Close();
                    hud.cameraController?.Select(null);
                    break;
                default:
                    throw new ArgumentException($"action: '{action}' — state, select, menu, workspace or close.");
            }
            return StateOf(hud);
        }

        // what select= names: item@Element (the first item inside that element that has a visual), else an object by name
        private static GameObject SelectionOf(string target)
        {
            string t = (target ?? "").Trim();
            if (!t.StartsWith("item@", StringComparison.OrdinalIgnoreCase)) return SimuLeanCommands.FindObject(t);
            string holder = t.Substring(5).Trim();
            var element = UnityCompat.FindAll<SElement>().FirstOrDefault(e => e != null && e.name == holder)
                          ?? throw new ArgumentException($"select: no element '{holder}' (item@ names the element that holds the item).");
            var inside = element.GetElement()?.StatsCollector?.ItemsInside;
            if (inside != null)
                foreach (Item item in inside)
                    if (item.vItem is GameObject g && g != null) return g;
            throw new ArgumentException($"select: '{holder}' holds no item with a visual now.");
        }

        private static Dictionary<string, object> StateOf(SimHud hud)
        {
            var shown = hud.Inspector != null ? hud.Inspector.Shown : null;
            string drawer = shown switch
            {
                null => null,
                Element e => $"element '{e.Name}'",
                Item it => $"item #{it.GetId()}",
                _ => shown.ToString(),
            };
            var state = new Dictionary<string, object>
            {
                ["workspace"] = hud.Workspace.ToString().ToLowerInvariant(),
                ["menu"] = hud.OpenMenuName,
                ["selected"] = hud.cameraController != null && hud.cameraController.Selected != null ? hud.cameraController.Selected.name : null,
                ["drawer"] = drawer,
                ["menus"] = SimHud.MenuNames.ToList(),
                ["see"] = "simulean_capture screen=true",
            };
            var sim = UnitySimClock.Instance;
            if (sim != null && sim.clock != null) state["now"] = sim.clock.GetSimulationTime();
            return state;
        }
    }
}
