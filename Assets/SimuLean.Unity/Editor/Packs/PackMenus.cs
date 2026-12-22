using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Keeps the <c>GameObject ▸ SimuLean ▸ …</c> menu in step with the installed packs: the presets of a pack that is
    /// not installed (and those that need one) leave the menu, and the pack's folder there holds one item that offers
    /// its install — so no door places a preset without its models. The Library and the commands refuse the same entries
    /// (<see cref="SimuLeanCommands.NotPlaceable"/>).
    /// <para>Unity builds the menu from the <c>[MenuItem]</c> attributes when scripts load and has no public call to take
    /// an item out, so this goes through <c>UnityEditor.Menu</c>'s own <c>RemoveMenuItem</c> / <c>AddMenuItem</c>, looked
    /// up by name here and nowhere else; an editor without them keeps the full menu (a preset then warns in the console
    /// about its missing models). A pack that comes back gets its presets back by a script reload, the only way to have
    /// Unity rebuild them.</para>
    /// </summary>
    [InitializeOnLoad]
    internal static class PackMenus
    {
        const BindingFlags Hidden = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        static readonly MethodInfo Remove = typeof(Menu).GetMethod("RemoveMenuItem", Hidden, null, new[] { typeof(string) }, null);
        static readonly MethodInfo Add = typeof(Menu).GetMethod("AddMenuItem", Hidden, null,
            new[] { typeof(string), typeof(string), typeof(bool), typeof(int), typeof(Action), typeof(Func<bool>) }, null);
        static readonly MethodInfo Exists = typeof(Menu).GetMethod("MenuItemExists", Hidden, null, new[] { typeof(string) }, null);

        /// <summary>The packs whose presets are out of the menu since the scripts loaded.</summary>
        static readonly HashSet<string> taken = new HashSet<string>();
        static List<SimuLeanWindow.Entry> presets;

        static PackMenus() { EditorApplication.delayCall += Apply; }

        /// <summary>True when this editor lets the menu be changed.</summary>
        internal static bool Supported => Remove != null && Add != null && Exists != null;

        internal static bool InMenu(string menuPath) => Supported && (bool)Exists.Invoke(null, new object[] { menuPath });

        /// <summary>The item that offers a pack's install, in its menu folder.</summary>
        internal static string InstallItem(string pack) => $"{SimuLeanRoles.MenuRoot}{pack}/Install the {pack} Pack…";

        static List<SimuLeanWindow.Entry> Presets()
            => presets ?? (presets = SimuLeanWindow.CollectEntries().Where(e => e.MenuPath != null).ToList());

        /// <summary>The pack a preset lacks: its own, or one it requires; null when it can be placed.</summary>
        static string Lacks(SimuLeanWindow.Entry e)
            => e.NotInstalled ? e.Pack : e.Requires.FirstOrDefault(p => !LibraryModels.IsInstalled(p));

        /// <summary>Takes out the presets that cannot be placed now. Safe to call again: a pack is handled once.</summary>
        internal static void Apply()
        {
            if (!Supported) return;
            foreach (var group in Presets().Select(e => (entry: e, pack: Lacks(e))).Where(x => x.pack != null).GroupBy(x => x.pack))
            {
                string pack = group.Key;
                if (!taken.Add(pack)) continue;
                foreach (var x in group) Remove.Invoke(null, new object[] { x.entry.MenuPath });
                Add.Invoke(null, new object[] { InstallItem(pack), "", false, 0, (Action)(() => PackInstaller.OfferInstall(pack)), null });
            }
        }

        /// <summary>The packs' folders changed (a pack installed, removed, deleted by hand): a pack that left loses its
        /// presets now; one that came back has them rebuilt by a script reload.</summary>
        internal static void ContentChanged()
        {
            if (!Supported) return;
            if (taken.Any(LibraryModels.IsInstalled)) EditorUtility.RequestScriptReload();
            else Apply();
        }
    }
}
