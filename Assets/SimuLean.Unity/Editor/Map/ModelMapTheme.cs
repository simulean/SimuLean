using SimuLean.Results.Charts;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>The colours of the Model Map, on the screen and in what it exports. The light one has line colours of its own:
    /// the Scene view's are made for a dark ground and are lost on a white page.</summary>
    internal sealed class ModelMapTheme
    {
        public int Back, Box, Border, Text, Muted, Element, Chosen, Named, Badge, Note;
        private int flow, lists, resources, downtimes, logic;
        /// <summary>How strongly the lines of teams, reactions and downtimes are drawn while nothing is chosen.</summary>
        public float Faint;

        public static readonly ModelMapTheme Dark = new ModelMapTheme
        {
            Back = 0x292929, Box = 0x404040, Border = 0x5C5C5C, Text = 0xE4E4E4, Muted = 0xA6A6A6, Element = 0x8C919C,
            Chosen = 0x4D9EFF, Named = 0xFFCC40, Badge = 0x3D7ACC, Note = 0xFFBF33, Faint = 0.22f,
            flow = Rgb(ConnectionGroup.Flow), lists = Rgb(ConnectionGroup.Lists), resources = Rgb(ConnectionGroup.Resources),
            downtimes = Rgb(ConnectionGroup.Downtimes), logic = Rgb(ConnectionGroup.Logic),
        };

        public static readonly ModelMapTheme Light = new ModelMapTheme
        {
            Back = 0xFFFFFF, Box = 0xF3F5F8, Border = 0xAEB6C1, Text = 0x1B2027, Muted = 0x5A6470, Element = 0x6B7686,
            Chosen = 0x0B62D6, Named = 0xC98A00, Badge = 0x2F6DB8, Note = 0xFFBF33, Faint = 0.35f,
            flow = 0x0A78A8, lists = 0x7B3FC4, resources = 0xB85F00, downtimes = 0xC4312F, logic = 0xA63D9A,
        };

        private static int Rgb(ConnectionGroup g) { Color c = SceneConnections.ColorOf(g); return ChartPalette.Rgb(c.r, c.g, c.b); }

        public int Line(ConnectionGroup g)
            => g == ConnectionGroup.Lists ? lists : g == ConnectionGroup.Resources ? resources : g == ConnectionGroup.Downtimes ? downtimes
             : g == ConnectionGroup.Logic ? logic : flow;

        public int Kind(string kind)
            => kind == "list" ? lists : kind == "team" ? resources : kind == "reaction" ? logic : kind == "downtime" ? downtimes : Element;

        /// <summary>The strip of a decision in the panel, by its kind (darker in the light skin, to read on both).</summary>
        public static Color Site(string site, string verb)
        {
            bool dark = UnityEditor.EditorGUIUtility.isProSkin;
            if (verb == SimuLean.Logic.Decision.VerbRule) return dark ? new Color(0.62f, 0.38f, 0.78f) : new Color(0.50f, 0.28f, 0.66f);
            switch (site)
            {
                case "routing": return dark ? new Color(0.24f, 0.52f, 0.86f) : new Color(0.16f, 0.42f, 0.76f);
                case "admission": return dark ? new Color(0.22f, 0.62f, 0.40f) : new Color(0.13f, 0.50f, 0.30f);
                case "order": return new Color(0.68f, 0.41f, 0.06f);
                case "dispatch": case "resources": return dark ? new Color(0.16f, 0.62f, 0.66f) : new Color(0.08f, 0.48f, 0.52f);
                case "reaction": return dark ? new Color(0.80f, 0.36f, 0.48f) : new Color(0.68f, 0.24f, 0.36f);
                case "wait": return dark ? new Color(0.80f, 0.40f, 0.30f) : new Color(0.70f, 0.30f, 0.20f);
                case "labels": return dark ? new Color(0.50f, 0.54f, 0.60f) : new Color(0.40f, 0.44f, 0.50f);
                default: return dark ? new Color(0.45f, 0.48f, 0.70f) : new Color(0.34f, 0.37f, 0.60f);
            }
        }

        public static Color Of(int rgb, float alpha = 1f)
        {
            var (r, g, b) = ChartPalette.ToFloats(rgb);
            return new Color(r, g, b, alpha);
        }

        /// <summary><paramref name="rgb"/> at that strength over the ground, as one plain colour.</summary>
        public int OnBack(int rgb, float alpha)
        {
            Color c = Color.Lerp(Of(Back), Of(rgb), alpha);
            return ChartPalette.Rgb(c.r, c.g, c.b);
        }
    }
}
