using System;
using System.Collections.Generic;
using SimuLean.Data;
using SimuLean.Storage;

namespace SimuLean.Serialization
{
    /// <summary>A storage's contents table (<c>contentsFrom</c>) read into its loads (<see cref="InitialLoad"/>): the
    /// column layout of <see cref="StorageContents"/>. In the serialization layer, which reads the model's data tables.</summary>
    public static class StorageContentsTable
    {
        /// <summary>
        /// The loads of <paramref name="table"/>, ordered by position (stable: rows of one position keep their order).
        /// Fails naming the table, the row and the column: no lane column, an empty lane, a position that is not a whole
        /// number ≥ 1, a position / type / labels column named explicitly (not the default) that the table lacks, or a
        /// label record that is not <c>name=value</c>.
        /// </summary>
        public static List<InitialLoad> FromTable(ModelTable table, string laneColumn = null, string positionColumn = null, string typeColumn = null,
                                                  string labelsColumn = null)
        {
            if (table == null) throw new ArgumentNullException(nameof(table));
            string lane = Column(laneColumn, StorageContents.DefaultLaneColumn), position = Column(positionColumn, StorageContents.DefaultPositionColumn),
                   type = Column(typeColumn, StorageContents.DefaultTypeColumn), records = Column(labelsColumn, StorageContents.DefaultLabelsColumn);
            table.Require(lane);
            // a column named on purpose must be there; the default ones are optional
            if (position != StorageContents.DefaultPositionColumn) table.Require(position);
            if (type != StorageContents.DefaultTypeColumn) table.Require(type);
            if (records != StorageContents.DefaultLabelsColumn) table.Require(records);
            bool hasPosition = table.HasColumn(position), hasType = table.HasColumn(type), hasRecords = table.HasColumn(records);
            var labelColumns = new List<string>();
            foreach (string c in table.Columns)
                if (c != lane && !(hasPosition && c == position) && !(hasType && c == type) && !(hasRecords && c == records)) labelColumns.Add(c);

            var loads = new List<InitialLoad>(table.RowCount);
            for (int r = 0; r < table.RowCount; r++)
            {
                string laneId = (table.Text(r, lane) ?? "").Trim();
                if (laneId.Length == 0)
                    throw new FormatException($"Data table '{table.Name}': row {r + 1} has no lane (column '{lane}').");
                int pos = 0;
                if (hasPosition)
                {
                    string text = (table.Text(r, position) ?? "").Trim();
                    if (!ModelTable.TryNumber(text, out double p) || p < 1 || p != Math.Floor(p) || p > int.MaxValue)
                        throw new FormatException($"Data table '{table.Name}': row {r + 1}, column '{position}': '{text}' is not a position " +
                                                  "(a whole number from 1, the first load stored in the lane).");
                    pos = (int)p;
                }
                string itemType = hasType ? (table.Text(r, type) ?? "").Trim() : "";
                var labels = new List<KeyValuePair<string, string>>();
                foreach (string c in labelColumns)
                {
                    string v = table.Text(r, c);
                    if (!string.IsNullOrEmpty(v)) labels.Add(new KeyValuePair<string, string>(c, v));
                }
                if (hasRecords) AddRecords(table, r, records, labels);
                loads.Add(new InitialLoad
                {
                    LaneId = laneId, Type = itemType.Length > 0 ? itemType : StorageContents.DefaultType, Labels = labels, Position = pos, Row = r + 1,
                });
            }
            if (hasPosition)
            {
                // a stable sort: List.Sort is not
                var ordered = new List<InitialLoad>(loads);
                ordered.Sort((a, b) => a.Position != b.Position ? a.Position.CompareTo(b.Position) : a.Row.CompareTo(b.Row));
                return ordered;
            }
            return loads;
        }

        // The label records of a row's labels cell: `name=value` separated by ';' (blank records skipped; an empty value
        // sets none, as an empty cell of a label column does)
        private static void AddRecords(ModelTable table, int row, string column, List<KeyValuePair<string, string>> labels)
        {
            string cell = table.Text(row, column);
            if (string.IsNullOrWhiteSpace(cell)) return;
            foreach (string raw in cell.Split(';'))
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                int eq = raw.IndexOf('=');
                string name = eq > 0 ? raw.Substring(0, eq).Trim() : "";
                if (name.Length == 0)
                    throw new FormatException($"Data table '{table.Name}': row {row + 1}, column '{column}': '{raw.Trim()}' is not a label " +
                                              "record (name=value, records separated by ';').");
                string value = raw.Substring(eq + 1).Trim();
                if (value.Length > 0) labels.Add(new KeyValuePair<string, string>(name, value));
            }
        }

        private static string Column(string name, string fallback) => string.IsNullOrWhiteSpace(name) ? fallback : name.Trim();
    }
}
