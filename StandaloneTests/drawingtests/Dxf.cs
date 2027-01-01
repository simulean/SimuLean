using System;
using System.Globalization;
using System.Linq;
using System.Text;

/// <summary>Writes small drawings as text, piece by piece.</summary>
sealed class Dxf
{
    readonly StringBuilder header = new StringBuilder(), tables = new StringBuilder(), blocks = new StringBuilder(), entities = new StringBuilder();
    StringBuilder into;
    public Dxf() { into = entities; }

    static string Said(object v) => v is double d ? d.ToString("R", CultureInfo.InvariantCulture) : Convert.ToString(v, CultureInfo.InvariantCulture);

    /// <summary>Pairs of a code and its value.</summary>
    public static string Tags(params object[] pairs) => string.Concat(Enumerable.Range(0, pairs.Length / 2).Select(i => $"{pairs[2 * i],3}\r\n{Said(pairs[2 * i + 1])}\r\n"));

    public Dxf Says(string variable, int code, object value) { header.Append(Tags(9, variable, code, value)); return this; }
    public Dxf Layer(string name, int flags = 0, int colour = 7) { tables.Append(Tags(0, "LAYER", 100, "AcDbSymbolTableRecord", 2, name, 70, flags, 62, colour, 6, "CONTINUOUS")); return this; }
    public Dxf Block(string name, double x, double y, Action inside, int flags = 0)
    {
        blocks.Append(Tags(0, "BLOCK", 8, "0", 2, name, 70, flags, 10, x, 20, y, 30, 0, 3, name, 1, ""));
        into = blocks;
        inside();
        into = entities;
        blocks.Append(Tags(0, "ENDBLK", 8, "0"));
        return this;
    }

    /// <summary>A piece of any kind on a layer.</summary>
    public Dxf Put(string kind, string layer, params object[] pairs) { into.Append(Tags(0, kind, 5, "2F", 100, "AcDbEntity", 8, layer)).Append(Tags(pairs)); return this; }
    public Dxf Line(string layer, double x0, double y0, double x1, double y1) => Put("LINE", layer, 10, x0, 20, y0, 30, 0.0, 11, x1, 21, y1, 31, 0.0);
    public Dxf Insert(string layer, string block, double x, double y, params object[] pairs) => Put("INSERT", layer, new object[] { 2, block, 10, x, 20, y, 30, 0.0 }.Concat(pairs).ToArray());

    /// <summary>Lines drawn together along some corners, as a CAD program writes them: at each corner the way to the next, the mitre and, for each line, what
    /// <paramref name="says"/> gives for it (the corner, the line, how far along the mitre it passes), which is that and a zero if it gives nothing.</summary>
    public Dxf Wall(string layer, (double x, double y)[] corners, double[] offsets, bool closed = false, Func<int, int, double, double[]> says = null, params object[] pairs)
    {
        int n = corners.Length;
        (double x, double y) Way(int i) { var a = corners[(i + n) % n]; var b = corners[(i + 1 + n) % n]; double l = Math.Sqrt((b.x - a.x) * (b.x - a.x) + (b.y - a.y) * (b.y - a.y)); return ((b.x - a.x) / l, (b.y - a.y) / l); }
        var tags = new StringBuilder(Tags(2, "STANDARD", 340, "18", 40, 1.0, 70, 1, 71, closed ? 3 : 1, 72, n, 73, offsets.Length, 10, corners[0].x, 20, corners[0].y, 30, 0.0)).Append(Tags(pairs));
        for (int i = 0; i < n; i++)
        {
            var next = closed || i < n - 1 ? Way(i) : Way(i - 1);
            var before = closed || i > 0 ? Way(i - 1) : next;
            // the mitre halves the corner, to the left of the way
            double mx = -(before.y + next.y), my = before.x + next.x, l = Math.Sqrt(mx * mx + my * my), along = (mx * -next.y + my * next.x) / l;
            tags.Append(Tags(11, corners[i].x, 21, corners[i].y, 31, 0.0, 12, next.x, 22, next.y, 32, 0.0, 13, mx / l, 23, my / l, 33, 0.0));
            for (int k = 0; k < offsets.Length; k++)
            {
                double off = offsets[k] / along;
                double[] values = says?.Invoke(i, k, off) ?? new[] { off, 0.0 };
                tags.Append(Tags(74, values.Length)).Append(string.Concat(values.Select(v => Tags(41, v)))).Append(Tags(75, 0));
            }
        }
        into.Append(Tags(0, "MLINE", 5, "2F", 100, "AcDbEntity", 8, layer, 100, "AcDbMline")).Append(tags);
        return this;
    }

    public string Text() => Tags(999, "made for a test", 0, "SECTION", 2, "HEADER") + header + Tags(0, "ENDSEC", 0, "SECTION", 2, "CLASSES", 0, "ENDSEC", 0, "SECTION", 2, "TABLES", 0, "TABLE", 2, "LAYER", 70, 1)
        + tables + Tags(0, "ENDTAB", 0, "ENDSEC", 0, "SECTION", 2, "BLOCKS") + blocks + Tags(0, "ENDSEC", 0, "SECTION", 2, "ENTITIES") + entities + Tags(0, "ENDSEC", 0, "SECTION", 2, "OBJECTS", 0, "DICTIONARY", 0, "ENDSEC", 0, "EOF");
}
