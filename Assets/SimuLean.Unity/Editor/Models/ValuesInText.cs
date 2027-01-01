using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The fields of an asset serialised as text, or of a layout's file, with their values: to look at what another person's file
    /// holds, and to change some, without Unity loading it. An override of a prefab's, and an operation of a layout, count as the
    /// field that they set.
    /// </summary>
    internal sealed class ValuesInText
    {
        internal sealed class Value
        {
            /// <summary>The name of the field; of an entry of a list, the list's.</summary>
            public string Field = "";
            public string Text = "";
            internal int Start, Length, Column;
            internal bool First;        // the first line of an entry of a list
            internal JValue Json;
        }

        public List<Value> All { get; } = new List<Value>();
        /// <summary>Whether it is written as Unity never writes it, so that what is read here may be other than what Unity reads.</summary>
        public bool IsOdd { get; private set; }

        /// <summary>The whole text, without the escapes of a layout's file.</summary>
        internal string Plain => json != null ? json.ToString(Formatting.Indented) : text;

        private readonly string text;
        private readonly JToken json;

        private ValuesInText(string text, JToken json) { this.text = text; this.json = json; }

        // ── a layout's file ──────────────────────────────────────────────────

        internal static ValuesInText OfJson(string text)
        {
            JToken root;
            try { root = JsonConvert.DeserializeObject<JToken>(text, new JsonSerializerSettings { DateParseHandling = DateParseHandling.None, MaxDepth = 128 }); }
            catch (JsonException) { return new ValuesInText(text, null) { IsOdd = true }; }
            var found = new ValuesInText(text, root);
            if (root is JContainer c)
                foreach (var v in c.DescendantsAndSelf().OfType<JValue>().Where(v => v.Type == JTokenType.String))
                {
                    var property = v.Ancestors().OfType<JProperty>().FirstOrDefault();
                    string field = property?.Name ?? "";
                    if (field == "value" && property.Parent is JObject o && o["key"] is JValue key && key.Type == JTokenType.String) field = (string)key;
                    found.All.Add(new Value { Field = NameIn(field), Text = (string)v, Json = v });
                }
            return found;
        }

        // ── an asset ─────────────────────────────────────────────────────────

        internal static ValuesInText OfAsset(string text)
        {
            var found = new ValuesInText(text, null);
            found.Scan();
            // an override: the name of the field is one value and what it is given another, in any order
            var all = found.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (all[i].Field != "propertyPath") continue;
                int from = i, to = i + 1;
                while (from > 0 && !all[from].First) from--;
                while (to < all.Count && !all[to].First) to++;
                for (int k = from; k < to; k++)
                    if (all[k].Field == "value") all[k].Field = NameIn(all[i].Text);
            }
            return found;
        }

        // the last name of a path of properties, without the places in its lists
        private static string NameIn(string path)
        {
            path = Regex.Replace(path, @"\.Array\.(?:data\[\d+\]|size)|\[\d+\]", "");
            return path.Substring(path.LastIndexOf('.') + 1);
        }

        private void Scan()
        {
            string last = "";
            for (int at = 0; at < text.Length;)
            {
                int end = LineEnd(at), i = at;
                while (i < end && text[i] == ' ') i++;
                if (i == end || text[at] == '%') { at = After(end); continue; }
                if (end - at >= 3 && string.CompareOrdinal(text, at, "---", 0, 3) == 0)
                {
                    if (text.IndexOfAny(new[] { '{', '[', ':', '"', '\'' }, at, end - at) >= 0) IsOdd = true;
                    at = After(end);
                    continue;
                }
                bool first = false;
                while (i < end && text[i] == '-' && (i + 1 == end || text[i + 1] == ' '))
                {
                    first = true;
                    for (i++; i < end && text[i] == ' '; i++) { }
                }
                if (i == end) { at = After(end); continue; }
                int column = i - at, value = i;
                string key = null;
                if ("?|>&*!".IndexOf(text[i]) >= 0 || text[i] == '\t') IsOdd = true;
                if (text[i] != '{' && text[i] != '[') key = KeyAt(ref value, end);
                var v = new Value { Field = key ?? last, Column = column, First = first, Start = value };
                if (key != null) last = key;
                int stop = value;
                if (value < end)
                {
                    char c = text[value];
                    if (c == '"' || c == '\'') { stop = QuotedEnd(value); v.Text = Unquoted(value, stop); }
                    else if (c == '{' || c == '[') { stop = FlowEnd(value); v.Text = text.Substring(value, stop - value); }
                    else
                    {
                        if (key != null && "|>&*!".IndexOf(c) >= 0) IsOdd = true;
                        stop = PlainEnd(value, end, key == null && first ? column - 2 : key == null ? column - 1 : column);
                        v.Text = Folded(text.Substring(value, stop - value));
                    }
                }
                v.Length = stop - value;
                All.Add(v);
                at = After(LineEnd(stop));
            }
        }

        // the key at that place, which is then moved to the value; null when there is none
        private string KeyAt(ref int i, int end)
        {
            int close;
            string key;
            if (text[i] == '"' || text[i] == '\'')
            {
                close = QuotedEnd(i);
                if (close >= end || text[close] != ':' && text[close] != ' ') return null;
                int colon = close;
                while (colon < end && text[colon] == ' ') colon++;
                if (colon >= end || text[colon] != ':') return null;
                key = Unquoted(i, close);
                if (text.IndexOf('\\', i, close - i) >= 0) IsOdd = true;   // a name that is not to be found by reading it
                close = colon;
            }
            else
            {
                for (close = i; close < end && !(text[close] == ':' && (close + 1 == end || text[close + 1] == ' ')); close++) { }
                if (close == end) return null;
                key = text.Substring(i, close - i).TrimEnd();
            }
            for (i = close + 1; i < end && text[i] == ' '; i++) { }
            return key;
        }

        private static bool Breaks(char c) => c == '\n' || c == '\r' || c == '\x85' || c == '\u2028' || c == '\u2029';
        private int LineEnd(int i) { while (i < text.Length && !Breaks(text[i])) i++; return i; }
        private int After(int end) => end >= text.Length ? text.Length : text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? end + 2 : end + 1;

        private int QuotedEnd(int i)
        {
            char quote = text[i];
            for (i++; i < text.Length; i++)
            {
                if (quote == '"' && text[i] == '\\') i++;
                else if (text[i] == quote)
                {
                    if (quote == '\'' && i + 1 < text.Length && text[i + 1] == '\'') i++;
                    else return i + 1;
                }
            }
            IsOdd = true;
            return text.Length;
        }

        private int FlowEnd(int i)
        {
            int depth = 0;
            for (; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '"' || c == '\'')
                {
                    int close = QuotedEnd(i);
                    if (c == '"' && text.IndexOf('\\', i, close - i) >= 0) IsOdd = true;
                    i = close - 1;
                }
                else if (c == '{' || c == '[') depth++;
                else if ((c == '}' || c == ']') && --depth == 0) return i + 1;
            }
            IsOdd = true;
            return text.Length;
        }

        // a plain text goes on in the lines that are further in than its field
        private int PlainEnd(int start, int end, int column)
        {
            for (int next = After(end), stop = end;;)
            {
                int line = next, i = next, e = LineEnd(next);
                while (i < e && text[i] == ' ') i++;
                if (next >= text.Length || i < e && i - line <= column) return stop;
                if (i < e) stop = e;
                next = After(e);
            }
        }

        private static string Folded(string s) => !s.Any(Breaks) ? s.Trim() : Regex.Replace(s.Trim(), @" *(\r\n|[\n\r\x85\u2028\u2029])(?: *(?:\r\n|[\n\r\x85\u2028\u2029]))* *", m =>
        {
            int lines = m.Value.Replace("\r\n", "\n").Count(Breaks);
            return lines == 1 ? " " : new string('\n', lines - 1);
        });

        private string Unquoted(int start, int stop)
        {
            string s = text.Substring(start + 1, Math.Max(0, stop - start - 2));
            if (text[start] == '\'') return Inner(s).Replace("''", "'");
            return Regex.Replace(Inner(Regex.Replace(s, @"((?<!\\)(?:\\\\)*)\\(?:\r\n|[\n\r]) *", "$1")), @"\\(?:x([0-9a-fA-F]{2})|u([0-9a-fA-F]{4})|U([0-9a-fA-F]{8})|(.))", m =>
            {
                string code = m.Groups[1].Value + m.Groups[2].Value + m.Groups[3].Value;
                if (code.Length > 0)
                {
                    long at = Convert.ToInt64(code, 16);
                    return at < 0x10000 ? ((char)at).ToString() : at <= 0x10ffff ? char.ConvertFromUtf32((int)at) : "?";
                }
                switch (m.Groups[4].Value)
                {
                    case "n": return "\n"; case "r": return "\r"; case "t": return "\t"; case "0": return "\0"; case "a": return "\a"; case "b": return "\b";
                    case "v": return "\v"; case "f": return "\f"; case "e": return "\x1b"; case "N": return "\x85"; case "_": return "\xa0"; case "L": return "\u2028"; case "P": return "\u2029";
                    default: return m.Groups[4].Value;
                }
            }, RegexOptions.Singleline);
        }

        // the lines of a quoted text put together, its spaces at the ends kept
        private static string Inner(string s)
        {
            string folded = Folded("\u0001" + s + "\u0001");
            return folded.Substring(1, folded.Length - 2);
        }

        // ── change ───────────────────────────────────────────────────────────

        /// <summary>The text with other values, where <paramref name="change"/> gives one (null: as it is).</summary>
        internal string With(Func<Value, string> change)
        {
            var now = All.Select(v => (v, text: change(v))).Where(c => c.text != null && c.text != c.v.Text).ToList();
            if (now.Count == 0) return text;
            if (json != null)
            {
                foreach (var (v, to) in now) { v.Json.Value = to; v.Text = to; }
                return json.ToString(Formatting.Indented).Replace("\r\n", "\n") + "\n";   // as LayoutFiles writes it
            }
            var made = new StringBuilder();
            int at = 0;
            foreach (var (v, to) in now)
            {
                made.Append(text, at, v.Start - at);
                if (v.Start > 0 && text[v.Start - 1] == ':') made.Append(' ');
                made.Append(JsonConvert.ToString(to, '"', StringEscapeHandling.EscapeNonAscii));
                at = v.Start + v.Length;
            }
            return made.Append(text, at, text.Length - at).ToString();
        }
    }
}
