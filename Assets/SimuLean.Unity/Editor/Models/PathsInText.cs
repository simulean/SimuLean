using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// The project paths a text names: a table's file is kept in a scene as its path, not as a reference, so a copied or
    /// renamed model has to be told where its own files are.
    /// </summary>
    internal static class PathsInText
    {
        /// <summary><paramref name="text"/> with every path inside one of the folders <c>from</c> pointing at the same file of
        /// its folder <c>to</c>.</summary>
        internal static string Repoint(string text, IReadOnlyCollection<(string from, string to)> folders)
        {
            if (string.IsNullOrEmpty(text)) return text;
            foreach (var (from, to) in folders.OrderByDescending(f => f.from.Length))
                if (from != to) text = Pattern(from, @"(?=/|\\(?!" + Letter + "))").Replace(text, m => from.Any(c => c > 127) && Escape.IsMatch(m.Value) ? Escaped(to) : to);
            return text;
        }

        /// <summary>Whether <paramref name="text"/> names the file or folder <paramref name="path"/>, or something in it. Of a folder,
        /// <paramref name="beside"/> are those next to it: 'Line 2' is not something of 'Line', although nothing in a text tells
        /// where a name with spaces ends.</summary>
        internal static bool Names(string text, string path, IEnumerable<string> beside = null)
        {
            if (string.IsNullOrEmpty(text)) return false;
            const string end = @"(?![\w\-]|\.\w|\\" + Letter + ")";   // (a letter written as an escape goes on with the name)
            var others = new HashSet<int>((beside ?? new string[0]).Where(b => b.Length > path.Length && b.StartsWith(path, StringComparison.OrdinalIgnoreCase))
                                                                   .SelectMany(b => Pattern(b, end).Matches(text).Cast<Match>()).Select(m => m.Index));
            return Pattern(path, end).Matches(text).Cast<Match>().Any(m => !others.Contains(m.Index));
        }

        // a person may have typed the path with \ and another case; a scene's file breaks a long text at its spaces and writes a
        // letter outside ASCII, and a line break, as an escape. An absolute path is another matter (it may be of another
        // checkout): it is left as it is.
        private static Regex Pattern(string path, string after)
            => new Regex(@"(?:(?<![\w/\\])|(?<=(?<!\\)(?:\\\\)*\\[nrt]))" + string.Join(@"(?:/|\\{1,2})", path.Split('/').Select(p => string.Join(@"(?: |\r?\n +)", p.Split(' ').Select(Letters)))) + after,
                         RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static string Letters(string word) => string.Concat(word.Select(c => c < 128 ? Regex.Escape(c.ToString())
            : "(?:" + c + string.Concat(new[] { char.ToLowerInvariant(c), char.ToUpperInvariant(c) }.Distinct()
                .Select(x => (x < 256 ? $@"|\\x{(int)x:X2}" : "") + $@"|\\u{(int)x:X4}")) + ")"));

        private const string Letter = "(?:x[0-9a-f]{2}|u[0-9a-f]{4})";   // after its backslash
        private static readonly Regex Escape = new Regex(@"\\" + Letter, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // read alike by a scene's file and by a layout's
        private static string Escaped(string path) => string.Concat(path.Select(c => c < 128 ? c.ToString() : $"\\u{(int)c:X4}"));
    }
}
