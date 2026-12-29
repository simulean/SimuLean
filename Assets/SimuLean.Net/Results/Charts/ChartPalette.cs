namespace SimuLean.Results.Charts
{
    /// <summary>
    /// The colours of charts and state views (0xRRGGBB), one source for the engine's charts and the Unity inspector
    /// (<c>InspectorPalette</c> reads them): a series palette, the known states' colours and display order.
    /// </summary>
    public static class ChartPalette
    {
        /// <summary>Series colours, in order.</summary>
        public static readonly int[] Series =
        {
            0x4E79A7, 0xF28E2B, 0x59A14F, 0xE15759, 0x76B7B2, 0xEDC948, 0xB07AA1, 0xFF9DA7, 0x9C755F, 0xBAB0AC,
        };

        public static int SeriesColor(int index) => Series[((index % Series.Length) + Series.Length) % Series.Length];

        /// <summary>The symbols of the states, one per family, so that a state is told without its colour: working, on its way,
        /// changing over, waiting, blocked, down, not available.</summary>
        public const string Working = "▶", Moving = "→", Changing = "S", Waiting = "…", Held = "II", Down = "×", Off = "–";

        // THE table of the states: display order, colour and symbol. A new state of the engine gets its row here (a test of the
        // engine and one of the editor fail on a state without one).
        private static readonly (string Name, int Colour, string Symbol)[] States =
        {
            ("PROCESSING", Rgb(0.30f, 0.75f, 0.35f), Working),
            // busy with items but not processing (a combiner gathering its components): khaki, told apart from
            // PROCESSING's green at a glance (a lighter green was hard to tell from it)
            ("RECEIVING", Rgb(0.78f, 0.70f, 0.45f), Working),
            ("TRAVELING", Rgb(0.30f, 0.72f, 0.82f), Moving),
            ("TRAVELING_LOADED", Rgb(0.30f, 0.75f, 0.35f), Moving),
            ("LOADING", Rgb(0.30f, 0.72f, 0.82f), Working),
            ("UNLOADING", Rgb(0.16f, 0.50f, 0.62f), Working),
            ("TRAVELING_EMPTY", Rgb(0.62f, 0.80f, 0.98f), Moving),
            ("SETUP", Rgb(0.95f, 0.80f, 0.25f), Changing),
            ("WAITING_FOR_RESOURCE", Rgb(0.80f, 0.60f, 0.85f), Waiting),
            ("WAITING_FOR_MATERIAL", Rgb(0.86f, 0.52f, 0.68f), Waiting),
            ("STARVED", Rgb(0.86f, 0.52f, 0.68f), Waiting),
            ("WAITING", Rgb(0.70f, 0.64f, 0.86f), Waiting),
            // the waits of traffic are one family, brown, in a shade each: one vehicle can have several of them
            ("TRAFFIC_WAIT", Rgb(0.58f, 0.40f, 0.27f), Waiting),
            ("ZONE_WAIT", Rgb(0.42f, 0.28f, 0.18f), Waiting),
            ("CROSSING_WAIT", Rgb(0.73f, 0.55f, 0.41f), Waiting),
            ("TRAFFIC_ZONE_WAIT", Rgb(0.87f, 0.73f, 0.60f), Waiting),
            ("BLOCKED", Rgb(0.97f, 0.56f, 0.18f), Held),
            // kept by a task that does not let it go: salmon, next to BLOCKED; it counts as busy, so it is told apart from STARVED_VEHICLE
            ("HELD", Rgb(0.94f, 0.60f, 0.54f), Held),
            // a crane waiting for a vehicle (its platform full, its next load not there): a paler orange
            ("STARVED_VEHICLE", Rgb(0.96f, 0.76f, 0.50f), Waiting),
            // a tank with no room, as BLOCKED; one with nothing, as STARVED
            ("FULL", Rgb(0.97f, 0.56f, 0.18f), Held),
            ("EMPTY", Rgb(0.86f, 0.52f, 0.68f), Waiting),
            ("STOPPED", Rgb(0.88f, 0.28f, 0.24f), Down),
            // down and waiting for the repair crew: a darker red, told apart from the repair itself
            ("WAITING_FOR_REPAIR", Rgb(0.62f, 0.16f, 0.20f), Down),
            ("BREAKDOWN", Rgb(0.88f, 0.28f, 0.24f), Down),
            ("SCHEDULED_DOWN", Rgb(0.38f, 0.50f, 0.90f), Off),
            ("OFF_SHIFT", Rgb(0.38f, 0.50f, 0.90f), Off),
            ("CHARGING", Rgb(0.45f, 0.78f, 0.68f), Off),
            // reserved but not busy (a milk-run train waiting for departure): a lighter grey, next to IDLE
            ("WAITING_DEPARTURE", Rgb(0.74f, 0.76f, 0.80f), Waiting),
            ("IDLE", Rgb(0.55f, 0.57f, 0.61f), Off),
        };

        /// <summary>Preferred display order of the known states (others follow).</summary>
        public static readonly string[] StateOrder = System.Array.ConvertAll(States, s => s.Name);

        private static readonly System.Collections.Generic.Dictionary<string, int> ranks = Ranks();

        private static System.Collections.Generic.Dictionary<string, int> Ranks()
        {
            var d = new System.Collections.Generic.Dictionary<string, int>(System.StringComparer.Ordinal);
            for (int i = 0; i < States.Length; i++) d.Add(States[i].Name, i);
            return d;
        }

        /// <summary>A state's symbol (<see cref="Working"/>, <see cref="Held"/>…); empty for a state the table does not know.</summary>
        public static string StateSymbol(string name) => name != null && ranks.TryGetValue(name, out int i) ? States[i].Symbol : "";

        /// <summary>A state's colour (known states fixed, others from a stable hash of the name).</summary>
        public static int StateColor(string name)
        {
            if (name == null) return 0x808080;
            if (ranks.TryGetValue(name, out int i)) return States[i].Colour;
            unchecked
            {
                int h = 17;
                foreach (char c in name) h = h * 31 + c;
                return Hsv((h & 0xFFFF) / 65535f, 0.45f, 0.85f);
            }
        }

        /// <summary>The index of a state in <see cref="StateOrder"/> (unknown states after the known ones).</summary>
        public static int StateRank(string name)
        {
            return name != null && ranks.TryGetValue(name, out int i) ? i : 999;
        }

        public static int Rgb(float r, float g, float b) => (Byte(r) << 16) | (Byte(g) << 8) | Byte(b);
        public static (float r, float g, float b) ToFloats(int rgb) => (((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f);

        /// <summary>Black or white, the one that is read better on <paramref name="rgb"/>.</summary>
        public static int TextOn(int rgb) => 0.299 * ((rgb >> 16) & 255) + 0.587 * ((rgb >> 8) & 255) + 0.114 * (rgb & 255) > 150 ? 0x1F2328 : 0xFFFFFF;

        private static int Byte(float v) => v <= 0 ? 0 : v >= 1 ? 255 : (int)(v * 255 + 0.5f);

        private static int Hsv(float h, float s, float v)
        {
            float c = v * s, x = c * (1 - System.Math.Abs(h * 6 % 2 - 1)), m = v - c;
            float r, g, b;
            switch ((int)(h * 6) % 6)
            {
                case 0: r = c; g = x; b = 0; break;
                case 1: r = x; g = c; b = 0; break;
                case 2: r = 0; g = c; b = x; break;
                case 3: r = 0; g = x; b = c; break;
                case 4: r = x; g = 0; b = c; break;
                default: r = c; g = 0; b = x; break;
            }
            return Rgb(r + m, g + m, b + m);
        }
    }
}
