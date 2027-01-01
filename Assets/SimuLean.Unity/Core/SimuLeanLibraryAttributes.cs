using System;

namespace SimuLean.Unity
{
    /// <summary>
    /// Registers a model-element wrapper (<see cref="SElement"/>) in the SimuLean window
    /// (SimuLean ▸ Open SimuLean, Library tab), grouped by <see cref="Module"/>. Every concrete
    /// <see cref="SElement"/> must carry it (checked by an EditMode test), so the library always lists
    /// the whole element set. Pure metadata: nothing happens at run time.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class SimuLeanElementAttribute : Attribute
    {
        public SimuLeanElementAttribute(string module, string displayName)
        {
            Module = module; DisplayName = displayName;
        }

        /// <summary>Library group (use the <see cref="SimuLeanModules"/> constants).</summary>
        public string Module { get; }
        public string DisplayName { get; }
        public string Description { get; set; } = "";

        /// <summary>Prefab file under <c>Assets/SimuLean.Unity/Prefabs/Elements</c> (empty = a bare
        /// GameObject with the component).</summary>
        public string Prefab { get; set; } = "";

        /// <summary>The tile icon when there is no prefab: a library model id, a model / prefab (its preview) or a
        /// texture asset path.</summary>
        public string Icon { get; set; } = "";

        /// <summary>Sort order inside the module.</summary>
        public int Order { get; set; }

        /// <summary>Shown in the SimuLean window's Library (default). False: placed through presets only — the element
        /// in the raw is confusing next to them (the Length-Limited Lane behind Conveyor / Accumulation Lane);
        /// the pipeline commands still list it.</summary>
        public bool InLibrary { get; set; } = true;

        /// <summary>For an element without a prefab: the library model it shows when placed (a model id,
        /// as the presets' models: a <see cref="StationModel"/> child); empty = none. Without it the
        /// Separator and other elements are placed as empty objects.</summary>
        public string Model { get; set; } = "";

        /// <summary>The library pack it belongs to (<see cref="SimuLeanPacks"/>; empty = by its module:
        /// <see cref="SimuLeanPacks.OfModule"/>).</summary>
        public string Pack { get; set; } = "";

        /// <summary>Its role in the Library (<see cref="SimuLeanRoles"/>; empty = by its module:
        /// <see cref="SimuLeanRoles.OfModule"/>).</summary>
        public string Role { get; set; } = "";
    }

    /// <summary>
    /// A decoration rule of a library pack: every element with the role <see cref="Role"/> gets the library model
    /// <see cref="Asset"/> beside it when the scene is dressed (<c>simulean_place_model action=dress kits=decor</c>) —
    /// on <see cref="Side"/> of its footprint in its own frame, <see cref="Gap"/> m clear, lined up by <see cref="Align"/>,
    /// <see cref="Count"/> copies in a row (<see cref="Fill"/>: as many as fit along that side). The roles are the
    /// dressing's (<c>SceneDress.Roles</c>: <c>manual-station</c>, <c>rack</c>, <c>people-queue</c>); the rule is the pack's
    /// data, written on a class of the pack (its presets), so a sector's look stays in its pack and no scene hard-codes it.
    /// Pure metadata: nothing happens at run time.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
    public sealed class SimuLeanDecorAttribute : Attribute
    {
        public SimuLeanDecorAttribute(string pack, string role, string asset)
        {
            Pack = pack; Role = role; Asset = asset;
        }

        /// <summary>The pack the rule belongs to (<see cref="SimuLeanPacks"/>).</summary>
        public string Pack { get; }
        /// <summary>The role of the elements it decorates.</summary>
        public string Role { get; }
        /// <summary>A library model id: a folder (its own model) or <c>Folder/File</c> (a kit piece).</summary>
        public string Asset { get; }
        /// <summary>The name of the decoration after its element's: '&lt;element&gt; &lt;Name&gt;' (empty = the model's).</summary>
        public string Name { get; set; } = "";
        /// <summary>front, back, upstream or downstream of the element, in its own frame (front = its −Z).</summary>
        public string Side { get; set; } = "back";
        /// <summary>Metres clear of the element's footprint.</summary>
        public float Gap { get; set; } = 0.5f;
        /// <summary>center, upstream / downstream (in front or behind), front / back (beside an end).</summary>
        public string Align { get; set; } = "center";
        /// <summary>Copies in a row along the side.</summary>
        public int Count { get; set; } = 1;
        /// <summary>As many copies as fit along the element's side (at least one), side by side.</summary>
        public bool Fill { get; set; }
        /// <summary>The model's turn from the element's (degrees about the vertical).</summary>
        public float RotY { get; set; }
    }

    /// <summary>
    /// The element a preset is a variant of — the script it places and sets: the Library draws it folded under that
    /// element's tile (its ▾) when the tile is of its own pack and role, not as a tile of its own; an element left out of
    /// the Library (<see cref="SimuLeanElementAttribute.InLibrary"/>) is drawn by its first variant. E.g. the Pallet Rack
    /// under the Storage Rack. A preset of several elements declares none: it is a template
    /// (<see cref="SimuLeanRoles.Templates"/>). Pure metadata.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    public sealed class SimuLeanVariantOfAttribute : Attribute
    {
        public SimuLeanVariantOfAttribute(Type element, string family = null) { Element = element; Family = family; }
        public Type Element { get; }

        /// <summary>A family among the presets of one type that has no tile of its own (the robots among the resource teams):
        /// its first preset is the tile, the others fold under it. Empty = the element's own tile.</summary>
        public string Family { get; }
    }

    /// <summary>
    /// A pack a preset needs besides its own (<see cref="SimuLeanPacks"/>): it places an element type of that pack — a
    /// sector's preset built on a module's element, say a dairy's tank on the <i>Continuous</i> module. The Library and
    /// <c>simulean_types</c> list the preset only while that pack is installed (<see cref="LibraryModels.IsInstalled"/>),
    /// and an EditMode test fails on a preset that places another pack's type without declaring it. One attribute per
    /// pack. Pure metadata.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
    public sealed class SimuLeanRequiresAttribute : Attribute
    {
        public SimuLeanRequiresAttribute(string pack) { Pack = pack ?? ""; }

        /// <summary>The pack whose element types the preset places.</summary>
        public string Pack { get; }
    }

    /// <summary>
    /// The SimuLean window's tile icon of a preset (a <c>GameObject/SimuLean/…</c> menu method): an asset path — a model
    /// or prefab (its asset preview is drawn) or a texture (drawn as it is). Presets without it show their initials.
    /// Pure metadata.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    public sealed class SimuLeanPresetIconAttribute : Attribute
    {
        public SimuLeanPresetIconAttribute(string assetPath) { AssetPath = assetPath; }

        /// <summary>The icon asset: a library model id (e.g. <c>CncMachine/CncMachine.fbx</c>) or a project path.</summary>
        public string AssetPath { get; }
    }

    /// <summary>
    /// The one-line description of a preset (a <c>GameObject/SimuLean/…</c> menu method): its Library tile's tooltip, the
    /// window's search and <c>simulean_types</c>. Presets without it are described by their menu path ("Creates a ready
    /// …"). Pure metadata.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = false)]
    public sealed class SimuLeanPresetDescriptionAttribute : Attribute
    {
        public SimuLeanPresetDescriptionAttribute(string text) { Text = text ?? ""; }

        /// <summary>What the preset places, in one line.</summary>
        public string Text { get; }
    }

    /// <summary>
    /// A parameterless action of a scene component that an agent may run through <c>simulean_invoke</c> (fill a
    /// travel matrix, rebuild a floor zone…, without reflection through <c>eval</c>). Editor-time actions on
    /// the scene; never run by a simulation. Pure metadata.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method, Inherited = true)]
    public sealed class SimuLeanActionAttribute : Attribute
    {
        public SimuLeanActionAttribute(string description) { Description = description ?? ""; }

        /// <summary>What the action does (listed by <c>simulean_invoke</c>).</summary>
        public string Description { get; }
    }

    /// <summary>
    /// Registers a tool — a scene component that is not a model element (simulation clock, operator
    /// pools, downtime generators, transport networks, reports, runtime views, experimentation) — in
    /// the SimuLean window: by its category in the Library (Resources, Lists, Transport, Downtime), the
    /// Experiments tab (Experiments, Analysis) or the Settings tab (Simulation, Visualization; singletons as
    /// on / off switches). Pure metadata.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class SimuLeanToolAttribute : Attribute
    {
        public SimuLeanToolAttribute(string category, string displayName)
        {
            Category = category; DisplayName = displayName;
        }

        /// <summary>Library group (use the <see cref="SimuLeanToolCategories"/> constants).</summary>
        public string Category { get; }
        public string DisplayName { get; }
        public string Description { get; set; } = "";

        /// <summary>At most one instance per scene (Create selects the existing one).</summary>
        public bool Singleton { get; set; }

        /// <summary>Added to the main camera instead of a new GameObject (camera tools).</summary>
        public bool OnMainCamera { get; set; }

        /// <summary>The tile icon: a library model id, a model / prefab (its preview) or a texture asset path (empty =
        /// the initials).</summary>
        public string Icon { get; set; } = "";

        /// <summary>Sort order inside the category.</summary>
        public int Order { get; set; }

        /// <summary>The library pack it belongs to (<see cref="SimuLeanPacks"/>; empty = <see cref="SimuLeanPacks.Core"/>).</summary>
        public string Pack { get; set; } = "";
    }

    /// <summary>
    /// The library's packs: <see cref="Core"/> — the general elements, resources, transport, storage,
    /// building kit and the model tools — is always shown; the others the user shows or hides in the Library tab (the
    /// project's choice in <c>ProjectSettings/SimuLeanSettings.json</c>; a pack an open scene uses is shown while it
    /// does). Hiding a pack only filters the window: its types still build and run, and the MCP commands see every entry.
    /// A pack is of one of two kinds: a <b>module</b> (<see cref="Modules"/>) brings element types of its own, for a
    /// kind of system (material that flows); a <b>sector</b> brings presets of the elements there are, for one
    /// industry. A sector's preset that places a module's element declares it (<see cref="SimuLeanRequiresAttribute"/>).
    /// A pack's content — models, prefabs, example scenes — is installed apart from its code
    /// (<see cref="LibraryModels.IsInstalled"/>).
    /// </summary>
    public static class SimuLeanPacks
    {
        public const string Core          = "Core";
        /// <summary>The <i>Continuous</i> module: material that flows (tanks, flow stations, pipes, batches poured in or cut
        /// out), with its process equipment as examples.</summary>
        public const string Continuous    = "Continuous";
        public const string Manufacturing = "Manufacturing";
        public const string Intralogistics   = "Intralogistics";
        /// <summary>The car-plant presets (dip tank, curing oven, paint tunnel stations, skid conveyors and turntables, the final line).</summary>
        public const string Automotive    = "Automotive";
        public const string Healthcare    = "Healthcare";
        public const string Shipbuilding  = "Shipbuilding";
        /// <summary>The container-terminal presets (container ship, quay crane, quay sequence, container AGVs and chargers,
        /// stacking-crane block, truck gate and appointments).</summary>
        public const string Ports         = "Ports";
        /// <summary>The departures-baggage presets (check-in desk, screening machine, baggage tractors), with the bags and two
        /// parked aircraft among its models.</summary>
        public const string Airport       = "Airport";
        /// <summary>Transport by road: deliveries on a network with speed limits, drawn or read from a map file.</summary>
        public const string Roads         = "Roads";
        /// <summary>Content only: the practicals of a simulation course, with their start models and solutions.</summary>
        public const string Education     = "Education";
        /// <summary>Content only: the large example scenes.</summary>
        public const string Showcases     = "Showcases";

        /// <summary>The packs that are only content: they have no library entries, so they are never shown or hidden.</summary>
        public static readonly string[] ContentOnly = { Education, Showcases };

        /// <summary>The packs beside core, in display order. A sector pack can be hidden; a module pack is always shown.</summary>
        public static readonly string[] Optional = { Continuous, Manufacturing, Intralogistics, Automotive, Healthcare, Shipbuilding, Ports, Roads, Airport };

        /// <summary>The module packs: each brings element types of its own (the others are sectors). Their entries are
        /// always shown, like core's: a module's elements are part of what SimuLean models, not a field of application.</summary>
        public static readonly string[] Modules = { Continuous };

        /// <summary>The sector packs shown in a new project.</summary>
        public static readonly string[] DefaultShown = { Manufacturing, Intralogistics };

        /// <summary>The colour that tells a pack from the others wherever it is named (0xRRGGBB); grey for the core.</summary>
        public static int ColorOf(string pack)
        {
            switch (pack)
            {
                case Continuous: return 0x76B7B2;
                case Manufacturing: return 0x9C755F;
                case Intralogistics: return 0xF28E2B;
                case Automotive: return 0xE15759;
                case Healthcare: return 0x59A14F;
                case Shipbuilding: return 0x4E79A7;
                case Ports: return 0xB07AA1;
                case Airport: return 0xEDC948;
                case Roads: return 0xFF9DA7;
                case Education: return 0xA0CBE8;
                default: return 0x8A8A8A;
            }
        }

        /// <summary>True for a pack the Library can hide: a sector pack.</summary>
        public static bool CanHide(string pack) => Array.IndexOf(Optional, pack) >= 0 && !IsModule(pack);

        /// <summary>True for a module pack (<see cref="Modules"/>).</summary>
        public static bool IsModule(string pack) => Array.IndexOf(Modules, pack) >= 0;

        /// <summary>The pack of an element module (the sector modules and the Continuous module are their packs; the rest
        /// is core).</summary>
        public static string OfModule(string module)
            => module == SimuLeanModules.Healthcare ? Healthcare : module == SimuLeanModules.Shipbuilding ? Shipbuilding
               : module == SimuLeanModules.Continuous ? Continuous : Core;

    }

    /// <summary>
    /// The roles of the Library: what an entry is for in a model. A role is one section of the Library tab — under
    /// <i>Elements</i> or <i>Tools</i>, in its pack — and one folder of the <c>GameObject/SimuLean/…</c> menu, so the
    /// window and the menu share one path. An element's role comes from its module (<see cref="OfModule"/>, or
    /// <see cref="SimuLeanElementAttribute.Role"/>), a tool's from its category (<see cref="OfToolCategory"/>); a preset
    /// declares it in its menu path, <c>GameObject/SimuLean/[Pack/]Role[/Sub-heading]/Name</c>, written with these
    /// constants (<see cref="TryParseMenu"/>).
    /// </summary>
    public static class SimuLeanRoles
    {
        /// <summary>Where items enter and leave the model.</summary>
        public const string Arrivals  = "Arrivals";
        /// <summary>Where items wait or travel between stations.</summary>
        public const string Queues    = "Queues";
        /// <summary>Where work is done on items.</summary>
        public const string Stations  = "Stations";
        public const string Storage   = "Storage";
        /// <summary>Teams and the paths they travel on.</summary>
        public const string Resources = "Resources";
        /// <summary>Ready groups of several elements (a room with its team, a whole pathway).</summary>
        public const string Templates = "Templates";
        /// <summary>Decoration only — buildings, furniture, fences: models, no element or resource, and a run is the same
        /// without it. Hidden unless the Library's <i>Visuals</i> switch is on.</summary>
        public const string Visuals   = "Visuals";

        public const string Lists     = "Lists";
        public const string Downtimes = "Downtimes";
        public const string Logic     = "Logic";
        public const string Data      = "Data";
        public const string Analysis  = "Analysis";

        /// <summary>The roles of the Library's <i>Elements</i> switch, in their order.</summary>
        public static readonly string[] Elements = { Arrivals, Queues, Stations, Storage, Resources, Templates, Visuals };

        /// <summary>The roles of the Library's <i>Tools</i> switch — what has no place in the layout and carries no
        /// items — in their order.</summary>
        public static readonly string[] Tools = { Lists, Downtimes, Logic, Data, Analysis };

        public static bool IsKnown(string role) => Array.IndexOf(Elements, role) >= 0 || Array.IndexOf(Tools, role) >= 0;

        public static bool IsTool(string role) => Array.IndexOf(Tools, role) >= 0;

        /// <summary>The heading the Library draws a role under.</summary>
        public static string Heading(string role)
        {
            switch (role)
            {
                case Arrivals: return "Arrivals & exits";
                case Queues: return "Queues & conveyors";
                case Resources: return "Resources & paths";
                default: return role ?? "";
            }
        }

        /// <summary>The role of an element by its module.</summary>
        public static string OfModule(string module)
        {
            switch (module)
            {
                case SimuLeanModules.Sources: case SimuLeanModules.Sinks: return Arrivals;
                case SimuLeanModules.Buffers: case SimuLeanModules.Transport: return Queues;
                case SimuLeanModules.Storage: return Storage;
                default: return Stations;   // processors, assembly, the sector modules, a module pack's units
            }
        }

        /// <summary>The role of a tool by its category; null = not a Library entry (the clock, experiments and views are
        /// in the window's other tabs).</summary>
        public static string OfToolCategory(string category)
        {
            switch (category)
            {
                case SimuLeanToolCategories.Resources: case SimuLeanToolCategories.Transport: return Resources;
                case SimuLeanToolCategories.Lists: return Lists;
                case SimuLeanToolCategories.Downtime: return Downtimes;
                case SimuLeanToolCategories.Logic: return Logic;
                case SimuLeanToolCategories.Data: return Data;
                case SimuLeanToolCategories.Analysis: return Analysis;
                default: return null;
            }
        }

        /// <summary>The root of the presets' menu.</summary>
        public const string MenuRoot = "GameObject/SimuLean/";

        /// <summary>Reads a preset's menu path, <c>GameObject/SimuLean/[Pack/]Role[/Sub-heading]/Name</c>: no pack folder
        /// = <see cref="SimuLeanPacks.Core"/>; the sub-heading is a caption inside the role's section (<i>Examples</i>,
        /// <i>Rooms</i>). False when the path is not of that form (an unknown role, more folders).</summary>
        public static bool TryParseMenu(string menuItem, out string pack, out string role, out string subheading, out string name)
        {
            pack = SimuLeanPacks.Core; role = subheading = name = "";
            if (menuItem == null || !menuItem.StartsWith(MenuRoot, StringComparison.Ordinal)) return false;
            string[] parts = menuItem.Substring(MenuRoot.Length).Split('/');
            name = parts[parts.Length - 1];
            int i = 0;
            if (parts.Length > 1 && Array.IndexOf(SimuLeanPacks.Optional, parts[0]) >= 0) pack = parts[i++];
            int folders = parts.Length - 1 - i;   // role, then an optional sub-heading
            if (folders < 1 || folders > 2 || !IsKnown(parts[i]) || name.Length == 0) return false;
            role = parts[i];
            if (folders == 2) subheading = parts[i + 1];
            return true;
        }
    }

    /// <summary>Element modules of the library (one tab group each).</summary>
    public static class SimuLeanModules
    {
        public const string Sources    = "Sources";
        public const string Buffers    = "Buffers";
        public const string Processors = "Processors";
        public const string Assembly   = "Assembly & Kitting";
        public const string Sinks      = "Sinks";
        public const string Transport  = "Transport";
        public const string Storage    = "Storage";
        /// <summary>The naval library (erection dock, …).</summary>
        public const string Shipbuilding = "Shipbuilding";
        /// <summary>The healthcare library (agenda, …).</summary>
        public const string Healthcare = "Healthcare";
        /// <summary>Material that flows (tanks, flow stations, pipes, batches poured in or cut out): the optional engine
        /// module <i>Continuous</i>, whose wrappers register here by name only.</summary>
        public const string Continuous = "Continuous";

        /// <summary>Display order of the modules.</summary>
        public static readonly string[] Order = { Sources, Buffers, Processors, Assembly, Sinks, Transport, Storage, Shipbuilding, Healthcare, Continuous };
    }

    /// <summary>Tool categories of the library.</summary>
    public static class SimuLeanToolCategories
    {
        public const string Simulation    = "Simulation";
        public const string Resources     = "Resources";
        public const string Lists         = "Lists";
        public const string Downtime      = "Downtime";
        /// <summary>Reactions: model logic triggered by what elements do.</summary>
        public const string Logic         = "Logic";
        public const string Transport     = "Transport";
        public const string Data          = "Data";
        public const string Analysis      = "Analysis";
        public const string Experiments   = "Experiments";
        public const string Visualization = "Visualization";
        /// <summary>Model data tables (e.g. the naval library's block breakdown, read from the project database).</summary>

        /// <summary>Display order of the categories.</summary>
        public static readonly string[] Order = { Simulation, Data, Lists, Resources, Downtime, Logic, Transport, Analysis, Experiments, Visualization };
    }
}
