using System;
using System.Collections.Generic;
using System.Text;
using SimuLean.Data;
using SimuLean.Stochastics.Streams;

namespace SimuLean.Serialization
{
    /// <summary>
    /// The version of SimuLean and what a file says of the one that wrote it. Model, study and batch files carry two keys at
    /// their root, <c>"simulean"</c> (the version) and <c>"random"</c> (the random generator), which the readers of every
    /// version leave alone. When the file is of another version, reading it warns of what may differ, and a refusal says
    /// which version wrote it and what to do. A file without them is read without a word.
    /// </summary>
    public static class SimuLeanVersion
    {
        /// <summary>The version of this code: the last release, until the next one is made (<c>release.ps1</c> sets it).</summary>
        public const string Current = "1.6.1";

        /// <summary>The root key with the version that wrote a file.</summary>
        public const string Key = "simulean";
        /// <summary>The root key with the random generator of that version.</summary>
        public const string RandomKey = "random";

        /// <summary>The version that wrote a parsed file; null when it does not say.</summary>
        public static string Of(Dictionary<string, object> root) => Text(root, Key);

        /// <summary>What a reader is to know of a file of another version; null when there is nothing to say.</summary>
        public static string Difference(Dictionary<string, object> root)
        {
            string by = Of(root), random = Text(root, RandomKey);
            int order = Order(by);
            if (order > 0)
                return $"The file was made with SimuLean {by}, newer than this one ({Current}): its results may differ here. Update SimuLean to run it as it was made.";
            if (random != null && random != DefaultRandomEngine.Algorithm)
                return $"The file was made with SimuLean {by ?? "(unknown)"}, which drew its random numbers in another way: with the same seed, the figures of this one ({Current}) may differ.";
            return null;
        }

        /// <summary>Runs <paramref name="read"/> on a parsed file: a refusal then says the version that wrote it and what to do,
        /// and a file that is read warns of <see cref="Difference"/>.</summary>
        internal static T Reading<T>(Dictionary<string, object> root, Func<T> read)
        {
            T value;
            try { value = read(); }
            catch (FormatException e) when (WayOut(root) != null) { throw new FormatException(e.Message + " " + WayOut(root), e); }
            string difference = Difference(root);
            if (difference != null) SimLog.Warning("[SimuLean] " + difference);
            return value;
        }

        /// <summary>Writes the two keys, each followed by a comma.</summary>
        internal static void Write(StringBuilder sb)
            => sb.Append('"').Append(Key).Append("\":\"").Append(Current).Append("\",\"")
                 .Append(RandomKey).Append("\":\"").Append(DefaultRandomEngine.Algorithm).Append("\",");

        private static string WayOut(Dictionary<string, object> root)
        {
            string by = Of(root);
            int order = Order(by);
            return order == 0 ? null
                 : order > 0 ? $"The file was made with SimuLean {by} and this one is {Current}: update SimuLean, and open it again."
                             : $"The file was made with SimuLean {by} and this one is {Current}: the changelog says what took the place of what is gone; SimuLean {by} still runs the file as it is.";
        }

        // > 0: newer than this one; 0 also when it does not say, or not as a version
        private static int Order(string version)
            => Version.TryParse(version, out var made) ? made.CompareTo(Version.Parse(Current)) : 0;

        private static string Text(Dictionary<string, object> root, string key) => root.TryGetValue(key, out object v) ? v as string : null;
    }
}
