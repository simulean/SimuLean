using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace SimuLean.Serialization
{
    /// <summary>
    /// An optional engine module: element types the core does not reference, in an assembly of their own that references
    /// the engine (the <i>Continuous</i> module, a downloadable pack). Derive a public class with a public parameterless constructor;
    /// the engine finds it among the loaded assemblies (<see cref="EngineModules"/>) and adds what it declares to the closed
    /// lists of the core — the handler registry (<see cref="ElementHandlerRegistry.CreateDefault"/>), the settings class of
    /// each type (<see cref="ElementSettings.TypeFor"/>), the statistic vocabulary
    /// (<see cref="SimuLean.Optimization.Vocabulary.DeclaredStatistics"/>) and the reference models
    /// (<see cref="SimuLean.Testing.ReferenceModels.All"/>) — so the module registers with no core edit and the
    /// conformance suite covers its types like the core's.
    /// </summary>
    public abstract class EngineModule
    {
        /// <summary>The module's name (its vocabulary group, the owner named by a clash).</summary>
        public abstract string Name { get; }

        /// <summary>The handlers of its element types; a new instance of each on every call (a registry owns them).</summary>
        public virtual IEnumerable<IElementHandler> Handlers() => Enumerable.Empty<IElementHandler>();

        /// <summary>The settings class (an <see cref="ElementSettings"/>) of each of its element types, by type name: one per
        /// handler.</summary>
        public virtual IEnumerable<KeyValuePair<string, Type>> SettingsTypes() => Enumerable.Empty<KeyValuePair<string, Type>>();

        /// <summary>The statistic names its elements report (<see cref="SimuLean.IElementMetrics"/>) that the core's
        /// <see cref="SimuLean.Results.ResultMetrics"/> does not declare.</summary>
        public virtual IEnumerable<string> Statistics() => Enumerable.Empty<string>();

        /// <summary>Its reference models, by name (stable order): they exercise its statistics for the conformance suite.</summary>
        public virtual IEnumerable<KeyValuePair<string, SimulationConfig>> ReferenceModels()
            => Enumerable.Empty<KeyValuePair<string, SimulationConfig>>();
    }

    /// <summary>
    /// The engine modules of the loaded assemblies (<see cref="EngineModule"/>), sorted by name, and the index of what they
    /// add. Found once and cached (<see cref="Refresh"/> after loading an assembly). A module that cannot be built, an
    /// element type declared twice (by the core or another module), a handler without its settings class or the reverse
    /// fails here, naming the modules — and keeps failing with the same message until <see cref="Refresh"/> (no rescan). A
    /// module's constructor, <c>Name</c>, <c>Handlers</c> and <c>SettingsTypes</c> must not use the type registries
    /// (<see cref="ElementSettings"/>, <see cref="ElementHandlerRegistry"/>, a new <see cref="ElementConfig"/>): discovery
    /// refuses that re-entry. The scan runs once, at the first lookup of a type the core does not have.
    /// </summary>
    public static class EngineModules
    {
        private sealed class Index
        {
            public List<EngineModule> Modules = new List<EngineModule>();
            public Dictionary<string, Type> Settings = new Dictionary<string, Type>(StringComparer.Ordinal);
        }

        private static Index index;
        private static Exception failure;
        private static bool building;
        private static readonly object gate = new object();

        /// <summary>Every module, by name.</summary>
        public static IReadOnlyList<EngineModule> All => Get().Modules;

        /// <summary>The settings class of a module's element type, null for a type no module declares.</summary>
        public static Type SettingsTypeFor(string typeName)
            => typeName != null && Get().Settings.TryGetValue(typeName, out var t) ? t : null;

        /// <summary>Every element type name the modules declare.</summary>
        public static IEnumerable<string> TypeNames => Get().Settings.Keys;

        /// <summary>Forgets the modules (an assembly loaded since).</summary>
        public static void Refresh() { lock (gate) { index = null; failure = null; } }

        private static Index Get()
        {
            lock (gate)
            {
                if (index != null) return index;
                if (failure != null) throw new InvalidOperationException(failure.Message, failure);
                // the lock is re-entrant: a module that reads the registries while being discovered would scan again forever
                if (building) throw new InvalidOperationException("An engine module used the element type registries while the modules were being discovered (its constructor, Name, Handlers or SettingsTypes).");
                building = true;
                try
                {
                    var built = new Index();
                    foreach (var t in AssemblyScan.ConcreteTypes(typeof(EngineModule)))
                    {
                        if (!t.IsVisible) continue;   // a module is a public class (a test's private one is built by hand)
                        if (t.GetConstructor(Type.EmptyTypes) == null)
                            throw new InvalidOperationException($"Engine module {t.FullName} has no public parameterless constructor.");
                        try { built.Modules.Add((EngineModule)Activator.CreateInstance(t)); }
                        catch (TargetInvocationException e)
                        { throw new InvalidOperationException($"Engine module {t.FullName} could not be built: {e.InnerException?.Message}", e.InnerException); }
                    }
                    built.Modules.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
                    built.Settings = Validate(built.Modules);
                    return index = built;
                }
                catch (Exception e)
                {
                    failure = e;
                    throw;
                }
                finally { building = false; }
            }
        }

        /// <summary>The settings class of each module type, checked: one name per module, no type declared twice (by the
        /// core or another module), a concrete settings class and a handler for each, no handler without its settings class.</summary>
        internal static Dictionary<string, Type> Validate(IReadOnlyList<EngineModule> modules)
        {
            var settings = new Dictionary<string, Type>(StringComparer.Ordinal);
            var owner = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string core in ElementSettings.CoreTypeNames) owner[core] = "the core";
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var m in modules)
            {
                if (string.IsNullOrEmpty(m.Name) || !names.Add(m.Name))
                    throw new InvalidOperationException($"Engine module {m.GetType().FullName}: its name '{m.Name}' is empty or another module's.");
                var handled = new HashSet<string>(StringComparer.Ordinal);
                foreach (var h in m.Handlers())
                    if (!handled.Add(h.TypeName))
                        throw new InvalidOperationException($"Engine module '{m.Name}' has two handlers for '{h.TypeName}'.");
                var declared = new HashSet<string>(StringComparer.Ordinal);
                foreach (var kv in m.SettingsTypes())
                {
                    if (declared.Contains(kv.Key))
                        throw new InvalidOperationException($"Engine module '{m.Name}' declares the element type '{kv.Key}' twice.");
                    if (owner.TryGetValue(kv.Key, out string other))
                        throw new InvalidOperationException($"Engine module '{m.Name}' declares the element type '{kv.Key}', already declared by {other}.");
                    if (kv.Value == null || !typeof(ElementSettings).IsAssignableFrom(kv.Value) || kv.Value.IsAbstract)
                        throw new InvalidOperationException($"Engine module '{m.Name}': the settings class of '{kv.Key}' must be a concrete ElementSettings.");
                    if (!handled.Contains(kv.Key))
                        throw new InvalidOperationException($"Engine module '{m.Name}' declares settings for '{kv.Key}' but no handler.");
                    owner[kv.Key] = "module '" + m.Name + "'";
                    declared.Add(kv.Key);
                    settings[kv.Key] = kv.Value;
                }
                foreach (string h in handled)
                    if (!declared.Contains(h))
                        throw new InvalidOperationException($"Engine module '{m.Name}' has a handler for '{h}' but declares no settings class for it"
                            + (owner.TryGetValue(h, out string o) ? $" (the type is {o}'s)." : "."));
            }
            return settings;
        }
    }

    /// <summary>The engine's own scan of the loaded assemblies (it has no Unity reference, so no <c>TypeCache</c>): the
    /// engine and every loaded, non-dynamic assembly that references it.</summary>
    public static class AssemblyScan
    {
        /// <summary>Every concrete class assignable to <paramref name="baseType"/>, sorted by full name (a stable order).</summary>
        public static List<Type> ConcreteTypes(Type baseType)
        {
            var list = new List<Type>();
            var engine = typeof(AssemblyScan).Assembly;
            string engineName = engine.GetName().Name;
#pragma warning disable UAC0005
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
#pragma warning restore UAC0005
            {
                if (a.IsDynamic) continue;
                if (a != engine)
                {
                    bool refs;
                    try { refs = a.GetReferencedAssemblies().Any(n => n.Name == engineName); }
                    catch { refs = false; }
                    if (!refs) continue;
                }
                foreach (var t in TypesOf(a))
                    if (t.IsClass && !t.IsAbstract && !t.ContainsGenericParameters && baseType.IsAssignableFrom(t)) list.Add(t);
            }
            list.Sort((x, y) => string.CompareOrdinal(x.FullName, y.FullName));
            return list;
        }

        /// <summary>The types of an assembly that load (one that fails to load — a missing optional dependency — is left out).</summary>
        public static Type[] TypesOf(Assembly a)
        {
            try { return a.GetTypes(); }
            catch (ReflectionTypeLoadException e) { return e.Types.Where(t => t != null).ToArray(); }
        }
    }
}
