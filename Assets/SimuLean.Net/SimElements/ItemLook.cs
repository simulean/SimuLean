using System;
using System.Collections.Generic;
using System.Globalization;

namespace SimuLean
{
    /// <summary>
    /// How an item looks in the 3D view — a colour and a scale of its visual, a look variant (a named material of its
    /// model: <c>Primer</c>, <c>Red</c>), its 3D model (a library model by name) and models shown inside it (a carton in an
    /// order tote) — set by a reaction's
    /// <c>SetItemLook</c> / <c>SetItemModel</c> action. View-only data: kept outside the item's labels (<see cref="SimEntity.Properties"/>), so no
    /// rule, statistic or admission reads it and setting it changes no result; headless runs carry it and nothing reads it.
    /// </summary>
    public sealed class ItemLook
    {
        /// <summary>The 3D model the item's visual becomes: a library model / prefab by name (null = its own visual).</summary>
        public string Model { get; }
        /// <summary>With <see cref="Model"/>: the new visual keeps the former visual's own scale (false = the model's).</summary>
        public bool KeepScale { get; }

        /// <summary>The colour that tints the visual (null = its own).</summary>
        public LookColor? Color { get; }
        /// <summary>The visual's scale, a factor of its own (NaN = its own).</summary>
        public double Scale { get; }
        /// <summary>The look variant: the name of a material its view shows instead of its own (null = unchanged; "" or a
        /// name the view does not know = its own material).</summary>
        public string Variant { get; }

        /// <summary>The models shown inside the item (a carton in an order tote), in the order they were added; empty = none.
        /// Each change that adds some appends them (several reactions, or one firing again, add several pieces).</summary>
        public IReadOnlyList<ItemContentModel> Contents { get; }

        /// <summary>The fill drawn inside the item from its labels (a stock tote's <c>stock_*</c> units against its capacity),
        /// following them as they change; null = none.</summary>
        public ItemFill Fill { get; }

        private static readonly ItemContentModel[] NoContents = new ItemContentModel[0];

        public ItemLook(LookColor? color, double scale = double.NaN, string variant = null, string model = null, bool keepScale = false,
                        IReadOnlyList<ItemContentModel> contents = null, ItemFill fill = null)
        {
            Fill = fill;
            if (!double.IsNaN(scale) && !(scale > 0) || double.IsInfinity(scale))
                throw new ArgumentOutOfRangeException(nameof(scale), $"the scale {scale} must be > 0.");
            Color = color;
            Scale = scale;
            Variant = variant?.Trim();
            Model = string.IsNullOrWhiteSpace(model) ? null : model.Trim();
            KeepScale = Model != null && keepScale;
            Contents = contents != null && contents.Count > 0 ? contents : NoContents;
        }

        /// <summary>True when it sets nothing.</summary>
        public bool IsEmpty => Color == null && double.IsNaN(Scale) && Variant == null && Model == null && Contents.Count == 0 && Fill == null;

        /// <summary>This look with what <paramref name="change"/> sets (what it leaves unset stays; its contents are added to
        /// these).</summary>
        public ItemLook With(ItemLook change)
        {
            if (change == null || change.IsEmpty) return this;
            IReadOnlyList<ItemContentModel> contents = Contents;
            if (change.Contents.Count > 0)
            {
                var all = new List<ItemContentModel>(Contents.Count + change.Contents.Count);
                all.AddRange(Contents);
                all.AddRange(change.Contents);
                contents = all;
            }
            return new ItemLook(change.Color ?? Color, double.IsNaN(change.Scale) ? Scale : change.Scale, change.Variant ?? Variant,
                                change.Model ?? Model, change.Model != null ? change.KeepScale : KeepScale, contents, change.Fill ?? Fill);
        }

        public override string ToString()
        {
            var parts = new List<string>();
            if (Model != null) parts.Add("model " + Model + (KeepScale ? " (own scale)" : ""));
            if (Fill != null) parts.Add(Fill.ToString());
            foreach (var c in Contents) parts.Add("+ " + c);
            if (Color != null) parts.Add(Color.Value.ToString());
            if (!double.IsNaN(Scale)) parts.Add("×" + Scale.ToString("0.###", CultureInfo.InvariantCulture));
            if (Variant != null) parts.Add("variant " + (Variant.Length == 0 ? "(own)" : Variant));
            return string.Join(" ", parts);
        }
    }

    /// <summary>How a reaction's <c>SetItemModel</c> uses its model: it becomes the item's visual, or it is shown inside it.</summary>
    public enum ItemModelMode
    {
        /// <summary>The item's visual becomes the model (the former one is removed).</summary>
        Replace,
        /// <summary>The model is shown inside the item (a carton in a tote): centred on its footprint, resting on its inner
        /// floor (or on the pieces already inside), scaled by a factor or fitted to its inside.</summary>
        AddInside,
    }

    /// <summary>A model shown inside an item (<see cref="ItemModelMode.AddInside"/>): a library model by name and its scale
    /// (a factor of the model's own size; NaN = fitted to the item's inside, with a margin).</summary>
    public readonly struct ItemContentModel
    {
        public readonly string Model;
        public readonly double Scale;

        public ItemContentModel(string model, double scale = double.NaN)
        {
            if (string.IsNullOrWhiteSpace(model)) throw new ArgumentException("give the model.", nameof(model));
            if (!double.IsNaN(scale) && !(scale > 0) || double.IsInfinity(scale))
                throw new ArgumentOutOfRangeException(nameof(scale), $"the scale {scale} must be > 0.");
            Model = model.Trim();
            Scale = scale;
        }

        /// <summary>True when it is fitted to the item's inside.</summary>
        public bool Fitted => double.IsNaN(Scale);

        public override string ToString() => Model + (Fitted ? " (fitted)" : " ×" + Scale.ToString("0.###", CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// The fill an item's view draws inside it from its labels (<see cref="ItemLook.Fill"/>): a container whose content is
    /// counted in labels, not carried as sub-items (a stock tote's <c>stock_&lt;sku&gt;</c> units), shows a fill level of
    /// <see cref="ValueOf"/> / <see cref="CapacityOf"/>, updated as the labels change. View-only data, as the rest of the look.
    /// </summary>
    public sealed class ItemFill
    {
        /// <summary>The label read, or with <see cref="IsPrefix"/> the prefix of the labels added up (<c>stock_</c>).</summary>
        public string Label { get; }
        /// <summary>True when every numeric label starting with <see cref="Label"/> counts (written <c>stock_*</c>).</summary>
        public bool IsPrefix { get; }
        /// <summary>The value drawn full; NaN = the item's <see cref="CapacityLabel"/> label.</summary>
        public double Capacity { get; }

        /// <summary>The item label read as the capacity when none is given.</summary>
        public const string CapacityLabel = "capacity";

        /// <param name="label">A label name, or a prefix ending in <c>*</c> (<c>stock_*</c>: every label starting with
        /// <c>stock_</c>, added up).</param>
        /// <param name="capacity">The value drawn full (NaN = the item's <c>capacity</c> label).</param>
        public ItemFill(string label, double capacity = double.NaN)
        {
            string t = label?.Trim() ?? "";
            IsPrefix = t.EndsWith("*", StringComparison.Ordinal);
            if (IsPrefix) t = t.Substring(0, t.Length - 1);
            if (t.Length == 0) throw new ArgumentException("give the label (or a prefix ending in *) the fill reads.", nameof(label));
            if (!double.IsNaN(capacity) && !(capacity > 0) || double.IsInfinity(capacity))
                throw new ArgumentOutOfRangeException(nameof(capacity), $"the capacity {capacity} must be > 0.");
            Label = t;
            Capacity = capacity;
        }

        /// <summary>True when a change of <paramref name="label"/> changes the fill (the capacity label too).</summary>
        public bool Reads(string label)
            => label != null && ((IsPrefix ? label.StartsWith(Label, StringComparison.Ordinal) : label == Label)
                                 || double.IsNaN(Capacity) && label == CapacityLabel);

        /// <summary>The item's content: the label's value, or the sum of the numeric labels with the prefix (0 when none).</summary>
        public double ValueOf(Item item)
        {
            if (item == null || !item.HasProperties) return 0;
            var bag = item.Properties;
            if (!IsPrefix) return bag.TryGetDouble(Label, out double v) && !double.IsNaN(v) ? v : 0;
            double sum = 0;
            bool capLabel = double.IsNaN(Capacity);   // the capacity label is never content, even when the prefix matches it
            foreach (string name in bag.Names)
                if (name.StartsWith(Label, StringComparison.Ordinal) && !(capLabel && name == CapacityLabel)
                    && bag.TryGetDouble(name, out double x) && !double.IsNaN(x)) sum += x;
            return sum;
        }

        /// <summary>The value drawn full: <see cref="Capacity"/>, else the item's <c>capacity</c> label; NaN when neither.</summary>
        public double CapacityOf(Item item)
        {
            if (!double.IsNaN(Capacity)) return Capacity;
            return item != null && item.HasProperties && item.Properties.TryGetDouble(CapacityLabel, out double c) && c > 0 ? c : double.NaN;
        }

        /// <summary>The share drawn, 0..1 (0 when the capacity is unknown).</summary>
        public double FractionOf(Item item)
        {
            double cap = CapacityOf(item);
            if (double.IsNaN(cap)) return 0;
            double f = ValueOf(item) / cap;
            return f > 1 ? 1 : f > 0 ? f : 0;
        }

        public override string ToString()
            => "fill " + Label + (IsPrefix ? "*" : "") + " / "
               + (double.IsNaN(Capacity) ? CapacityLabel : Capacity.ToString("0.###", CultureInfo.InvariantCulture));
    }

    /// <summary>A colour of an <see cref="ItemLook"/>: red, green, blue and alpha in 0..1. Written <c>#RRGGBB</c>,
    /// <c>#RRGGBBAA</c>, <c>#RGB</c> or a name (<see cref="Names"/>).</summary>
    public readonly struct LookColor : IEquatable<LookColor>
    {
        public readonly double R, G, B, A;

        public LookColor(double r, double g, double b, double a = 1)
        {
            R = Clamp(r); G = Clamp(g); B = Clamp(b); A = Clamp(a);
        }

        private static double Clamp(double v) => double.IsNaN(v) ? 0 : v < 0 ? 0 : v > 1 ? 1 : v;

        /// <summary>The colour names understood (lower case).</summary>
        public static readonly IReadOnlyDictionary<string, LookColor> Names = new Dictionary<string, LookColor>(StringComparer.OrdinalIgnoreCase)
        {
            ["red"] = Hex(0xE53935), ["green"] = Hex(0x43A047), ["blue"] = Hex(0x1E88E5), ["yellow"] = Hex(0xFDD835),
            ["orange"] = Hex(0xFB8C00), ["purple"] = Hex(0x8E24AA), ["cyan"] = Hex(0x00ACC1), ["magenta"] = Hex(0xD81B60),
            ["white"] = Hex(0xFFFFFF), ["black"] = Hex(0x000000), ["grey"] = Hex(0x9E9E9E), ["gray"] = Hex(0x9E9E9E),
            ["brown"] = Hex(0x6D4C41), ["pink"] = Hex(0xF48FB1),
        };

        private static LookColor Hex(int rgb) => new LookColor(((rgb >> 16) & 0xFF) / 255.0, ((rgb >> 8) & 0xFF) / 255.0, (rgb & 0xFF) / 255.0);

        /// <summary>Reads a colour; false (and why) when the text is none.</summary>
        public static bool TryParse(string text, out LookColor color, out string error)
        {
            color = default; error = null;
            string t = text?.Trim();
            if (string.IsNullOrEmpty(t)) { error = "no colour given"; return false; }
            if (Names.TryGetValue(t, out color)) return true;
            if (t[0] == '#')
            {
                string h = t.Substring(1);
                if (h.Length == 3) h = new string(new[] { h[0], h[0], h[1], h[1], h[2], h[2] });
                if ((h.Length == 6 || h.Length == 8)
                    && uint.TryParse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v))
                {
                    if (h.Length == 6) v = (v << 8) | 0xFF;
                    color = new LookColor(((v >> 24) & 0xFF) / 255.0, ((v >> 16) & 0xFF) / 255.0, ((v >> 8) & 0xFF) / 255.0, (v & 0xFF) / 255.0);
                    return true;
                }
            }
            error = $"'{t}' is not a colour: #RRGGBB, #RRGGBBAA, #RGB or a name ({string.Join(", ", Names.Keys)})";
            return false;
        }

        /// <summary><c>#RRGGBB</c>, or <c>#RRGGBBAA</c> when not opaque.</summary>
        public override string ToString()
        {
            int B8(double v) => (int)Math.Round(v * 255);
            string s = "#" + B8(R).ToString("X2") + B8(G).ToString("X2") + B8(B).ToString("X2");
            return A < 1 ? s + B8(A).ToString("X2") : s;
        }

        public bool Equals(LookColor o) => R == o.R && G == o.G && B == o.B && A == o.A;
        public override bool Equals(object obj) => obj is LookColor o && Equals(o);
        public override int GetHashCode() => (R, G, B, A).GetHashCode();
    }
}
