using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using SimuLean.Planning;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// What a model of another person could make this computer start or reach once it is open, without any code of its own: its
    /// scene, prefabs, layouts and other assets are only data, but some fields name a program, a method or a place. What a model
    /// has no reason to say is taken out; the rest is for the person to accept, as code is.
    /// <para>A new field that names a program, a file to write or an address belongs here.</para>
    /// </summary>
    internal sealed class ModelReach
    {
        /// <summary>What it would do by itself: a line for each.</summary>
        internal List<string> Does { get; } = new List<string>();
        /// <summary>What was taken out: a sentence for each.</summary>
        internal List<string> TakenOut { get; } = new List<string>();
        /// <summary>Why it cannot be opened at all, or null.</summary>
        internal string Refused { get; private set; }

        private readonly List<PlannerProgram> planners;

        /// <param name="planners">The programs registered as planners (null = those of this person).</param>
        internal ModelReach(List<PlannerProgram> planners = null) => this.planners = planners ?? Planners();

        // Unity hands these to the program that makes them, which may run what is written in them
        private static readonly string[] MadeByPrograms = { ".blend", ".ma", ".mb", ".max", ".c4d", ".jas", ".lxo" };
        // (m_Listeners: the name that Unity gave the same list before, and still reads)
        private static readonly Regex Calls = new Regex(@"m_(?:Calls|Listeners)(?!: \[\])");
        private static readonly Regex Wrapper = new Regex(@"[gG]enerateWrapperCode(?!: ""?0""?\s)");
        // the operations of a layout may write a name with holes, ${…}
        private static readonly Regex HoleInField = new Regex(@"""key"": ""[^""]*\$\{|""[^""\r\n]*\$\{[^""\r\n]*"":");
        // \\computer\… or //computer/…, also after the first part of a table source; not the // of an address
        private static readonly Regex OtherComputer = new Regex(@"(?:^|[=;,]|(?<!https?):)\s*(?:file:)?((?:\\\\|//)[^\\/\s]+[\\/][^;,]*)", RegexOptions.IgnoreCase);

        /// <summary>The programs that this person registered as planners: a model starts one by its name.</summary>
        private static List<PlannerProgram> Planners()
        {
            try { return PlannerRegistry.Load(); }
            catch (Exception e) when (e is FormatException || e is InvalidOperationException || e is IOException || e is UnauthorizedAccessException) { return new List<PlannerProgram>(); }   // none of them starts
        }

        /// <summary>Looks at a file that is not a text: <paramref name="rel"/> is its path in the model.</summary>
        internal void LookAt(string rel)
        {
            if (MadeByPrograms.Contains(Path.GetExtension(rel).ToLowerInvariant())) Add(Does, $"{Path.GetFileName(rel)}: Unity opens it with the program that it was made with");
        }

        /// <summary>Looks at a text of the model; the text without what a model does not say.</summary>
        internal string LookAt(string rel, string text, bool json)
        {
            var values = json ? ValuesInText.OfJson(text) : ValuesInText.OfAsset(text);
            if (values.IsOdd) { Refused = Refused ?? $"its file '{rel}' is not written as Unity writes it, and cannot be checked"; return text; }
            text = values.With(Allowed);
            values = json ? ValuesInText.OfJson(text) : ValuesInText.OfAsset(text);
            string plain = values.Plain;
            if (Wrapper.IsMatch(plain)) Refused = Refused ?? $"its file '{rel}' would write code in your project";
            if (Calls.IsMatch(plain)) AddCalls(values);
            if (json && HoleInField.IsMatch(plain)) Add(Does, $"the layout {Path.GetFileName(rel)} sets fields whose names it makes when it is opened");
            if (plain.Contains("Unity.VisualScripting")) Add(Does, "visual scripts: " + Path.GetFileName(rel));
            foreach (var v in values.All)
            {
                if (string.IsNullOrWhiteSpace(v.Text)) continue;
                if (v.Field == "functionName") Add(Does, $"an animation calls the method {v.Text}");
                if (v.Field == "m_Url") Add(Does, $"it opens the address {v.Text}");
                if ((v.Field == "tableDatabase" || v.Field == "databasePath") && LeavesTheProject(v.Text)) Add(Does, $"it opens or creates the database {v.Text}");
                if (OtherComputer.Match(v.Text) is var far && far.Success) Add(Does, $"it reads from another computer: {far.Groups[1].Value}");
            }
            foreach (var program in PlannersIn(values)) Add(Does, $"it starts your planner '{program.Name}': {string.Join(" ", program.Arguments.Prepend(program.Executable))}");
            return text;
        }

        /// <summary>The planners registered here that those values name.</summary>
        internal IEnumerable<PlannerProgram> PlannersIn(ValuesInText values)
            => planners.Where(p => FleetPlanners.Find(p.Name) == null && values.All.Any(v => v.Text.Contains(p.Name) && v.Text.Split(';', ',', '=', '|', '\n').Any(t => t.Trim() == p.Name)));

        // the value that a field may have, or null when it is the one it has
        private string Allowed(ValuesInText.Value v)
        {
            if (string.IsNullOrWhiteSpace(v.Text)) return null;
            switch (v.Field)
            {
                case nameof(SimRecorder.ffmpegPath):
                    Add(TakenOut, $"the program of its recorder ({v.Text}). Which ffmpeg starts is for you to say, in Ffmpeg Path; empty, it is the one installed");
                    return "";
                case nameof(SimRecorder.outputFolder) when LeavesTheProject(v.Text):
                    Add(TakenOut, $"the folder of its recordings ({v.Text}), which is outside your project. They go to Recordings");
                    return "Recordings";
                case nameof(UnityModelExtractor.configFileName) when LeavesTheProject(v.Text):
                    Add(TakenOut, $"the file that its extractor writes ({v.Text}), which is outside its folder");
                    return "simulation_config.json";
                case "generateWrapperCode" when v.Text != "0":
                case "m_GenerateWrapperCode" when v.Text != "0":
                    Add(TakenOut, "the code that its input actions write in the project");
                    return "0";
                default: return null;
            }
        }

        private static bool LeavesTheProject(string path)
            => path.IndexOf('"') >= 0 || path.IndexOf(':') >= 0 || path.TrimStart().StartsWith("/") || path.TrimStart().StartsWith("\\") || path.Split('/', '\\').Any(p => p.Trim() == "..");

        // the methods that a button or another event of the scene calls: any method of the project or of the system
        private void AddCalls(ValuesInText values)
        {
            string type = "", method = null, argument = "";
            int before = Does.Count;
            void One()
            {
                if (!string.IsNullOrEmpty(method)) Add(Does, $"an event calls the method {(type.Length > 0 ? type.Split(',')[0] + "." : "")}{method}{(argument.Length > 0 ? $" (\"{argument}\")" : "")}");
                type = argument = "";
                method = null;
            }
            foreach (var v in values.All)
            {
                if (v.Field == "m_Target" || v.Field == "m_TargetAssemblyTypeName" && method != null) One();
                if (v.Field == "m_TargetAssemblyTypeName") type = v.Text;
                else if (v.Field == "m_MethodName" || v.Field == "methodName") { if (method != null) One(); method = v.Text; }
                else if (v.Field == "m_StringArgument") argument = v.Text;
            }
            One();
            if (Does.Count == before && !Does.Any(d => d.StartsWith("an event calls"))) Add(Does, "an event calls methods of its objects");
        }

        private static void Add(List<string> to, string what)
        {
            what = Regex.Replace(what, @"[\p{Cc}\p{Cf}]", " ");
            if (what.Length > 300) what = what.Substring(0, 300) + "…";
            if (!to.Contains(what)) to.Add(what);
        }

        /// <summary>Whether a file begins as a program does, whatever its name says: of Windows, Linux or macOS.</summary>
        internal static bool IsProgram(string file)
        {
            if (!File.Exists(file)) return false;   // a folder
            var head = new byte[64];
            int n;
            using (var s = File.OpenRead(file)) n = s.Read(head, 0, head.Length);
            if (n < 4) return false;
            uint first = (uint)(head[0] << 24 | head[1] << 16 | head[2] << 8 | head[3]);
            if (first == 0x7f454c46 || first == 0xfeedface || first == 0xfeedfacf || first == 0xcefaedfe || first == 0xcffaedfe || first == 0xcafebabe || first == 0xbebafeca) return true;
            // a table may begin with the letters MZ: a program has a zero among its first bytes, a text has none
            return head[0] == 'M' && head[1] == 'Z' && Array.IndexOf(head, (byte)0, 0, n) >= 0;
        }

        /// <summary>
        /// Of an asset that Unity keeps in its binary form, which cannot be read before it is in the project, why it is not accepted;
        /// null when it holds only data (baked light, a terrain, a walking surface). Loading it calls nothing.
        /// </summary>
        internal static string ProblemOfBinary(string path)
        {
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
                if (o == null || o is GameObject || o is Component || o is ScriptableObject || o is AnimationClip clip && AnimationUtility.GetAnimationEvents(clip).Length > 0)
                    return $"its file '{Path.GetFileName(path)}' is saved in Unity's binary form, and cannot be checked. Ask who sent it to export it with Asset Serialization set to Force Text (Project Settings ▸ Editor)";
            return null;
        }
    }
}
