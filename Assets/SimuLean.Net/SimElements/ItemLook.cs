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

        private static readonly ItemContentModel[] NoContents = new ItemContentModel[0];

        public ItemLook(LookColor? color, double scale = double.NaN, string variant = null, string model = null, bool keepScale = false,
                        IReadOnlyList<ItemContentModel> contents = null)
        {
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
        public bool IsEmpty => Color == null && double.IsNaN(Scale) && Variant == null && Model == null && Contents.Count == 0;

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
                                change.Model ?? Model, change.Model != null ? change.KeepScale : KeepScale, contents);
        }

        public override string ToString()
        {
            var parts = new List<string>();
            if (Model != null) parts.Add("model " + Model + (KeepScale ? " (own scale)" : ""));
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
