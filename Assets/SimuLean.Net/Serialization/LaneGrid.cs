using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using SimuLean.Storage;

namespace SimuLean.Serialization
{
    /// <summary>
    /// The lanes of a storage's <c>laneGrids[i]</c> (<see cref="StorageLaneGridSettings"/>): one lane per column x, row z and
    /// level y, at the first lane's position plus the pitches along the grid's axes (the model's X and Z turned by the grid's
    /// yaw, as a scene object's: x' = x·cos + z·sin, z' = −x·sin + z·cos; Y straight up), ids from the grid's pattern. Each
    /// lane's <see cref="StorageLane.Level"/> is the grid's <c>level</c> plus its level index, and it takes the grid's
    /// properties.
    /// </summary>
    public static class LaneGrid
    {
        /// <summary>The pattern of a grid that gives none (<c>{x}_{z}</c>; with several levels <c>{x}_{z}_{y}</c>).</summary>
        public const string DefaultPattern = "{x}_{z}";

        /// <summary>Every lane of the grids, in order (grid by grid, level y by level, row z by row, column x by column). Fails
        /// on a count under 1, a pattern that does not tell its lanes apart and an id written twice.</summary>
        public static List<StorageLane> Expand(IList<StorageLaneGridSettings> grids, string owner)
        {
            var lanes = new List<StorageLane>();
            if (grids == null) return lanes;
            var ids = new HashSet<string>();
            for (int g = 0; g < grids.Count; g++)
            {
                var grid = grids[g];
                if (grid == null) continue;
                string at = $"Storage '{owner}', laneGrids[{g}]";
                if (grid.CountX < 1 || grid.CountZ < 1 || grid.CountY < 1)
                    throw new FormatException($"{at}: countX, countY and countZ must be 1 or more (got {grid.CountX} × {grid.CountY} × {grid.CountZ}).");
                if (grid.Capacity < 1) throw new FormatException($"{at}: capacity must be 1 or more.");
                string pattern = string.IsNullOrWhiteSpace(grid.Pattern) ? DefaultPattern : grid.Pattern.Trim();
                if (grid.CountY > 1 && pattern == DefaultPattern) pattern = DefaultPattern + "_{y}";   // the default tells levels apart too
                if ((grid.CountX > 1 && pattern.IndexOf("{x", StringComparison.Ordinal) < 0)
                    || (grid.CountZ > 1 && pattern.IndexOf("{z", StringComparison.Ordinal) < 0)
                    || (grid.CountY > 1 && pattern.IndexOf("{y", StringComparison.Ordinal) < 0))
                    throw new FormatException($"{at}: its pattern '{pattern}' must hold {{x}} for its {grid.CountX} columns, {{z}} for its " +
                                              $"{grid.CountZ} rows and {{y}} for its {grid.CountY} levels (each lane needs its own id).");
                var props = StorageLane.ParseProperties(grid.Properties, at);
                double yaw = grid.Yaw * Math.PI / 180.0, cos = Math.Cos(yaw), sin = Math.Sin(yaw);
                for (int y = 0; y < grid.CountY; y++)
                    for (int z = 0; z < grid.CountZ; z++)
                        for (int x = 0; x < grid.CountX; x++)
                        {
                            string id = Id(pattern, x + 1, z + 1, at, y + 1);
                            if (!ids.Add(id)) throw new FormatException($"{at}: lane id '{id}' is given twice (by its pattern or another grid).");
                            double lx = x * grid.PitchX, lz = z * grid.PitchZ;
                            var c = new Coordinate(grid.X + lx * cos + lz * sin, grid.Y + y * grid.PitchY, grid.Z - lx * sin + lz * cos);
                            var lane = new StorageLane(id, c, grid.Capacity, grid.Access, grid.Sku) { Level = grid.Level + y };
                            foreach (var kv in props) lane.SetProperty(kv.Key, kv.Value);
                            lanes.Add(lane);
                        }
            }
            return lanes;
        }

        /// <summary>A lane id from <paramref name="pattern"/>: <c>{x}</c> / <c>{z}</c> / <c>{y}</c> the 1-based column / row /
        /// level, <c>{x:N}</c> zero-padded to N digits.</summary>
        public static string Id(string pattern, int x, int z, string owner = null, int y = 1)
        {
            var sb = new StringBuilder(pattern.Length + 4);
            for (int i = 0; i < pattern.Length; i++)
            {
                char ch = pattern[i];
                if (ch == '{' && i + 2 < pattern.Length && (pattern[i + 1] == 'x' || pattern[i + 1] == 'z' || pattern[i + 1] == 'y'))
                {
                    int close = pattern.IndexOf('}', i);
                    if (close > 0)
                    {
                        int value = pattern[i + 1] == 'x' ? x : pattern[i + 1] == 'z' ? z : y;
                        string spec = pattern.Substring(i + 2, close - i - 2);
                        int width = 0;
                        if (spec.Length > 0 && (spec[0] != ':' || !int.TryParse(spec.Substring(1), NumberStyles.None, CultureInfo.InvariantCulture, out width)))
                            throw new FormatException($"{owner ?? "Lane grid"}: '{{{pattern[i + 1]}{spec}}}' in the pattern '{pattern}' is not {{x}} or {{x:N}}.");
                        sb.Append(value.ToString(width > 0 ? "D" + width : "D", CultureInfo.InvariantCulture));
                        i = close;
                        continue;
                    }
                }
                sb.Append(ch);
            }
            return sb.ToString();
        }
    }
}
