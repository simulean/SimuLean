using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace SimuLean.Serialization
{
    /// <summary>
    /// Deep copy of the config DTOs by reflection: every public property and field, lists, arrays and dictionaries,
    /// so a field added to a config is copied without anyone having to remember it (the GA used to copy each field by
    /// hand and silently lost new ones). Strings, numbers, enums and other immutable values are shared.
    /// </summary>
    public static class ConfigCloner
    {
        public static T DeepClone<T>(T value) => (T)Clone(value);

        // a DTO type's parameterless constructor and copied members, read once per type: a large model is cloned once per
        // study check, and asking reflection for the members of every object every time was most of that clone's cost
        private sealed class Shape
        {
            public ConstructorInfo Ctor;
            public PropertyInfo[] Properties;
            public FieldInfo[] Fields;
        }

        private static readonly ConcurrentDictionary<Type, Shape> Shapes = new ConcurrentDictionary<Type, Shape>();

        private static Shape ShapeOf(Type type) => Shapes.GetOrAdd(type, t => new Shape
        {
            Ctor = t.GetConstructor(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null, Type.EmptyTypes, null),
            Properties = t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.GetIndexParameters().Length == 0 && p.CanRead).ToArray(),
            Fields = t.GetFields(BindingFlags.Public | BindingFlags.Instance).Where(f => !f.IsInitOnly).ToArray(),
        });

        private static bool Immutable(Type type) => type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal) || type == typeof(DateTime);

        private static object Clone(object value)
        {
            if (value == null) return null;
            var type = value.GetType();
            if (Immutable(type)) return value;
            if (type.IsArray)
            {
                var src = (Array)value;
                if (Immutable(type.GetElementType())) return src.Clone();   // its cells are shared anyway
                var dst = Array.CreateInstance(type.GetElementType(), src.Length);
                for (int i = 0; i < src.Length; i++) dst.SetValue(Clone(src.GetValue(i)), i);
                return dst;
            }
            // the cells of a data table: thousands of strings, shared as they are
            if (type == typeof(List<string>)) return new List<string>((List<string>)value);
            if (type == typeof(List<double>)) return new List<double>((List<double>)value);
            if (value is IDictionary dict)
            {
                var copy = (IDictionary)Activator.CreateInstance(type);
                foreach (DictionaryEntry kv in dict) copy[kv.Key] = Clone(kv.Value);
                return copy;
            }
            if (value is IList list)
            {
                var copy = (IList)Activator.CreateInstance(type);
                foreach (var item in list) copy.Add(Clone(item));
                return copy;
            }
            if (type.IsValueType) return value;   // structs: copied by value (their reference fields are not DTOs)

            var shape = ShapeOf(type);
            if (shape.Ctor == null) return value;       // not a DTO (no parameterless constructor): shared, as immutable
            object clone = shape.Ctor.Invoke(null);
            foreach (var p in shape.Properties)
            {
                object v = Clone(p.GetValue(value));
                if (p.CanWrite) p.SetValue(clone, v);
                else if (v is IList || v is IDictionary)
                {
                    // read-only collection property (e.g. initialised in the constructor): fill it
                    object target = p.GetValue(clone);
                    if (target is IDictionary td && v is IDictionary vd) { td.Clear(); foreach (DictionaryEntry kv in vd) td[kv.Key] = kv.Value; }
                    else if (target is IList tl && v is IList vl) { tl.Clear(); foreach (var item in vl) tl.Add(item); }
                }
            }
            foreach (var f in shape.Fields) f.SetValue(clone, Clone(f.GetValue(value)));
            return clone;
        }
    }
}
