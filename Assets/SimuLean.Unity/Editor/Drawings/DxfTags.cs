using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace SimuLean.Drawings
{
    /// <summary>The pairs of lines of a text DXF, a code and its value, one after another.</summary>
    internal sealed class DxfTags
    {
        private readonly byte[] bytes;
        private int at, line, start, length;
        private readonly int first;
        private Encoding old, utf8;

        public int Code { get; private set; }

        public DxfTags(byte[] bytes)
        {
            this.bytes = bytes;
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) at = 3;
            // blank lines before the first pair
            for (int i = at; i < bytes.Length && (bytes[i] == ' ' || bytes[i] == '\t' || bytes[i] == '\r' || bytes[i] == '\n'); i++) if (bytes[i] == '\n') { at = i + 1; line++; }
            first = line + 2;
            Written(null, null);
        }

        /// <summary>How the names are written: in UTF-8 from the format of 2007 on, before in the code page that the drawing says.</summary>
        public void Written(string version, string codePage)
        {
            bool late = version == null || string.CompareOrdinal(version, "AC1021") >= 0;
            utf8 = late || codePage == null ? new UTF8Encoding(false, true) : null;
            old = PageOf(codePage ?? "");
        }

        private static Encoding PageOf(string said)
        {
            string digits = new string(said.Reverse().TakeWhile(char.IsDigit).Reverse().ToArray());
            int page = digits.Length == 0 || !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? 1252 : n == 2312 ? 936 : n == 5601 ? 949 : n;
            if (said.StartsWith("BIG5", StringComparison.OrdinalIgnoreCase)) page = 950;
            if (said.StartsWith("ISO8859", StringComparison.OrdinalIgnoreCase)) page = 28590 + page;
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            foreach (int p in new[] { page, 1252 })
                try { return Encoding.GetEncoding(p); }
                catch (Exception e) when (e is ArgumentException || e is NotSupportedException) { }
            return Encoding.GetEncoding(28591);
        }

        /// <summary>The next pair, without the remarks; false at the end of the file.</summary>
        public bool Next()
        {
            do
            {
                if (!NextLine()) return false;
                string code = Ascii();
                if (!int.TryParse(code, NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out int c))
                {
                    if (code.Length == 0 && Rest()) return false;
                    throw new FormatException(line <= first ? "This is not a DXF drawing. In your CAD program, use Save As and choose DXF." : $"The drawing is damaged at line {line}: '{Short(code)}' is not a code. Save it as DXF again in your CAD program.");
                }
                Code = c;
                if (!NextLine()) return false;
            }
            while (Code == 999);
            return true;
        }

        private bool Rest() { for (int i = at; i < bytes.Length; i++) if (bytes[i] > 32 && bytes[i] != 0x1A) return false; return true; }

        private bool NextLine()
        {
            if (at >= bytes.Length) return false;
            start = at;
            while (at < bytes.Length && bytes[at] != '\n' && bytes[at] != '\r') at++;
            length = at - start;
            // (a file that went through a transfer as text may end its lines with two returns and a feed)
            int end = at;
            while (end < at + 2 && end < bytes.Length && bytes[end] == '\r') end++;
            if (at < bytes.Length) at = end < bytes.Length && bytes[end] == '\n' ? end + 1 : at + 1;
            line++;
            return true;
        }

        private string Ascii() => Encoding.ASCII.GetString(bytes, start, length);
        private static string Short(string s) => s.Length > 40 ? s.Substring(0, 40) + "…" : s;

        public bool Is(string value)
        {
            int from = start, to = start + length;
            while (to > from && bytes[to - 1] <= 32) to--;
            while (from < to && bytes[from] <= 32) from++;
            if (to - from != value.Length) return false;
            for (int i = 0; i < value.Length; i++) if (bytes[from + i] != value[i]) return false;
            return true;
        }

        /// <summary>A name that the format itself gives: of a section, a kind of piece, a variable.</summary>
        public string Word() => Ascii().Trim();

        /// <summary>A name that a person gave.</summary>
        public string Text()
        {
            string s;
            try { s = (utf8 ?? old).GetString(bytes, start, length); }
            catch (DecoderFallbackException) { s = old.GetString(bytes, start, length); }
            // a letter that the code page does not have
            for (int i = s.IndexOf("\\U+", StringComparison.Ordinal); i >= 0; i = s.IndexOf("\\U+", i + 1, StringComparison.Ordinal))
                if (i + 7 <= s.Length && ushort.TryParse(s.Substring(i + 3, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort letter))
                    s = s.Substring(0, i) + (char)letter + s.Substring(i + 7);
            return s.Trim();
        }

        /// <summary>The value as a number; what is not one is told in <see cref="Odd"/> the first time, and is not a number (NaN).</summary>
        public double Number()
        {
            string s = Ascii();
            if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v)) return v;
            Odd = Odd ?? $"The drawing is damaged at line {line}: '{Short(s.Trim())}' is not a number. Save it as DXF again in your CAD program.";
            return double.NaN;
        }

        /// <summary>The first value that had to be a number and is not; null: none.</summary>
        public string Odd { get; private set; }
    }
}
