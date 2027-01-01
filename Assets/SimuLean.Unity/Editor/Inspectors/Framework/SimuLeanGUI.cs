using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>A problem an inspector shows in its header: what is wrong, and optionally a button that fixes it.</summary>
    public sealed class InspectorIssue
    {
        public MessageType Severity;
        public string Text;
        public string FixLabel;
        public Action Fix;

        public InspectorIssue(MessageType severity, string text, string fixLabel = null, Action fix = null)
        {
            Severity = severity; Text = text; FixLabel = fixLabel; Fix = fix;
        }
    }

    /// <summary>
    /// The shared pieces of the SimuLean inspectors: section headers, number fields that
    /// show rounded values, issue boxes, read-only rows. One look for every element.
    /// </summary>
    public static class SimuLeanGUI
    {
        private static GUIStyle sectionStyle, rowValueStyle, badgeStyle, titleStyle, figureStyle, issueStyle;

        /// <summary>The model's time unit (the scene clock's <i>Seconds per Time Unit</i>: s, min, h, d): shown next to
        /// every time an inspector edits.</summary>
        public static string TimeUnit
        {
            get
            {
                var clock = UnitySimClock.Instance;
                return SimuLean.Results.ResultMetrics.TimeUnitName(clock != null && clock.TimeUnitSeconds > 0 ? clock.TimeUnitSeconds : 1.0);
            }
        }

        /// <summary>A time of the model with its unit, and what it is in hours or days when it is long: "28800 s (8 h)".</summary>
        public static string Duration(double time)
        {
            var clock = UnitySimClock.Instance;
            return Duration(time, clock != null && clock.TimeUnitSeconds > 0 ? clock.TimeUnitSeconds : 1.0);
        }

        public static string Duration(double time, double unitSeconds)
        {
            string written = $"{Format(time)} {SimuLean.Results.ResultMetrics.TimeUnitName(unitSeconds)}";
            double seconds = time * unitSeconds;
            var (size, name) = seconds >= 2 * 86400 ? (86400.0, "days") : seconds >= 3600 ? (3600.0, "h") : (60.0, "min");
            bool plainer = seconds >= 120 && !double.IsInfinity(seconds) && size > unitSeconds;
            return plainer ? $"{written} ({(Math.Round(seconds / size, 1) * size == seconds ? "" : "≈ ")}{Math.Round(seconds / size, 1).ToString("0.#", CultureInfo.InvariantCulture)} {name})" : written;
        }

        // ── sections ─────────────────────────────────────────────────────────

        /// <summary>A collapsible section (open state remembered per <paramref name="key"/> for the session).</summary>
        public static bool Section(string key, string title, bool defaultOpen = true, string note = null)
        {
            if (sectionStyle == null)
                sectionStyle = new GUIStyle(EditorStyles.foldout) { fontStyle = FontStyle.Bold };
            EditorGUILayout.Space(1);
            string state = "SimuLean.Section." + key;
            bool open = SessionState.GetBool(state, defaultOpen);
            var r = EditorGUILayout.GetControlRect(false, 26);
            EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, 1), Line);
            GuidedTour.Frame(r, key);
            var content = new GUIContent(title);
            var name = new Rect(r.x, r.y + 5, r.width, 20);
            bool now = EditorGUI.Foldout(name, open, content, true, sectionStyle);
            if (!string.IsNullOrEmpty(note))
            {
                float after = sectionStyle.CalcSize(content).x + 8;
                GUI.Label(new Rect(name.x + after, name.y, name.width - after, name.height), note, Dim);
            }
            if (now != open) SessionState.SetBool(state, now);
            return now;
        }

        // ── the look they share ──────────────────────────────────────────────

        private static Color Line => EditorGUIUtility.isProSkin ? new Color(0.14f, 0.14f, 0.14f) : new Color(0.6f, 0.6f, 0.6f);
        internal static Color CardColor => EditorGUIUtility.isProSkin ? new Color(0.27f, 0.27f, 0.27f) : new Color(0.85f, 0.85f, 0.85f);

        private static GUIStyle dimStyle;
        internal static GUIStyle Dim
        {
            get
            {
                if (dimStyle == null)
                {
                    dimStyle = new GUIStyle(EditorStyles.miniLabel) { clipping = TextClipping.Ellipsis, alignment = TextAnchor.MiddleLeft };
                    dimStyle.normal.textColor = dimStyle.hover.textColor = EditorGUIUtility.isProSkin ? new Color(0.64f, 0.64f, 0.64f) : new Color(0.28f, 0.28f, 0.28f);
                }
                return dimStyle;
            }
        }

        /// <summary>The colour of what the inspector points out without anything being wrong.</summary>
        internal static Color Accent => EditorGUIUtility.isProSkin ? new Color(0.365f, 0.792f, 0.647f) : new Color(0.06f, 0.43f, 0.34f);

        private static GUIStyle noticedStyle;

        /// <summary>What is not as it normally is, said beside a closed group.</summary>
        internal static GUIStyle Noticed
        {
            get
            {
                if (noticedStyle == null)
                {
                    noticedStyle = new GUIStyle(EditorStyles.miniBoldLabel) { clipping = TextClipping.Ellipsis };
                    noticedStyle.normal.textColor = noticedStyle.hover.textColor = Accent;
                }
                return noticedStyle;
            }
        }

        private static GUIStyle wrongStyle;

        /// <summary>What is wrong with a value, under it.</summary>
        internal static GUIStyle Wrong
        {
            get
            {
                if (wrongStyle == null)
                {
                    wrongStyle = new GUIStyle(EditorStyles.miniLabel);
                    wrongStyle.normal.textColor = wrongStyle.hover.textColor = EditorGUIUtility.isProSkin ? new Color(1f, 0.45f, 0.4f) : new Color(0.72f, 0.1f, 0.06f);
                }
                return wrongStyle;
            }
        }

        /// <summary>
        /// While it lasts, the rows of an inspector stand a little further apart than Unity's own. Every row laid out by
        /// <c>EditorGUILayout</c> takes its distance from one style of the editor, read when the whole inspector is laid out, after it is
        /// drawn: so that style is exchanged for a copy with more room, and put back. If Unity renames it, the rows are as usual.
        /// </summary>
        internal readonly struct RoomyRows : IDisposable
        {
            private const int Between = 6;
            private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            private static readonly FieldInfo Current = typeof(EditorStyles).GetField("s_Current", Any), Rows = typeof(EditorStyles).GetField("m_LayerMaskField", Any);
            private static GUIStyle usual, roomy;

            private readonly object styles;
            private readonly GUIStyle before;

            private RoomyRows(object styles, GUIStyle before) { this.styles = styles; this.before = before; }

            public static RoomyRows Begin()
            {
                object styles = Rows == null ? null : Current?.GetValue(null);
                if (styles == null || !(Rows.GetValue(styles) is GUIStyle now)) return default;
                if (ReferenceEquals(now, roomy)) return default;   // one inspector inside another
                if (!ReferenceEquals(usual, now) || roomy == null)
                {
                    usual = now;
                    roomy = new GUIStyle(now) { margin = new RectOffset(now.margin.left, now.margin.right, Between, Between) };
                }
                Rows.SetValue(styles, roomy);
                return new RoomyRows(styles, now);
            }

            public void Dispose()
            {
                if (styles != null) Rows.SetValue(styles, before);
            }
        }

        private static GUIStyle tabStyle, chosenTabStyle, bodyStyle;

        /// <summary>The sections of a window: names in a row, the chosen one underlined. Narrow, they share what there is, so none is out of reach.</summary>
        /// <param name="lastApart">The last one stands at the right end (settings).</param>
        internal static int Tabs(int chosen, IReadOnlyList<GUIContent> names, bool lastApart = false)
        {
            var r = EditorGUILayout.GetControlRect(false, 30);
            EditorGUI.DrawRect(new Rect(0, r.yMax - 1, r.xMax + 40, 1), Line);
            var cells = TabCells(r, names, lastApart);
            for (int i = 0; i < names.Count; i++)
            {
                var cell = cells[i];
                EditorGUIUtility.AddCursorRect(cell, MouseCursor.Link);
                if (GUI.Button(cell, names[i], i == chosen ? chosenTabStyle : tabStyle) && i != chosen)
                {
                    chosen = i;
                    GUIUtility.keyboardControl = 0;   // a field being typed in would go on in the other section
                    GUI.changed = true;
                }
                if (lastApart) GuidedTour.Frame(cell, names[i].text);   // the sections of the SimuLean window
                if (i == chosen) EditorGUI.DrawRect(new Rect(cell.x + 2, r.yMax - 3, cell.width - 4, 3), Accent);
            }
            return chosen;
        }

        /// <summary>Where <see cref="Tabs"/> draws each name in its row <paramref name="r"/>.</summary>
        internal static Rect[] TabCells(Rect r, IReadOnlyList<GUIContent> names, bool lastApart = false)
        {
            if (tabStyle == null)
            {
                tabStyle = new GUIStyle(EditorStyles.label) { alignment = TextAnchor.MiddleCenter, padding = new RectOffset(0, 0, 0, 0) };
                chosenTabStyle = new GUIStyle(tabStyle) { fontStyle = FontStyle.Bold };
            }
            float sum = 0;
            var widths = new float[names.Count];
            for (int i = 0; i < names.Count; i++) sum += widths[i] = chosenTabStyle.CalcSize(names[i]).x;   // as when chosen: choosing one moves none
            float pad = Mathf.Clamp((r.width - 8 - sum) / names.Count, 0, 22), squeeze = Mathf.Min(1, (r.width - 8) / sum), x = r.x + 4;
            var cells = new Rect[names.Count];
            for (int i = 0; i < names.Count; i++)
            {
                float w = widths[i] * squeeze + pad;
                cells[i] = new Rect(lastApart && i == names.Count - 1 ? r.xMax - 4 - w : x, r.y, w, r.height);
                x += w;
            }
            return cells;
        }

        /// <summary>
        /// The index of what is saved among the options of a popup. One that is not there (<paramref name="found"/> &lt; 0) is added at the end and said to be missing:
        /// a popup writes back what it shows, so showing another option would change the model just by drawing it.
        /// </summary>
        internal static int KeepSaved(List<(string value, string label)> options, string saved, int found)
        {
            if (found >= 0) return found;
            options.Add((saved, saved + " (not offered now)"));
            return options.Count - 1;
        }

        /// <summary>Under the pointer, the whole text of a menu that is too narrow for it.</summary>
        internal static void WholeText(Rect menu, string text)
        {
            if (Event.current.type != EventType.Repaint || string.IsNullOrEmpty(text) || EditorStyles.popup.CalcSize(new GUIContent(text)).x <= menu.width) return;
            GUI.Label(menu, new GUIContent("", text), GUIStyle.none);
        }

        /// <summary>The space between a window's edges and what it shows.</summary>
        internal const int Margin = 12;
        internal static GUIStyle Body => bodyStyle ??= new GUIStyle { padding = new RectOffset(Margin, Margin - 4, 6, 0) };

        // a filled rectangle with round corners
        private static void Card(Rect r, Color color, float radius = 6f)
            => GUI.DrawTexture(r, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0, color, Vector4.zero, radius);

        // ── numbers ──────────────────────────────────────────────────────────

        /// <summary>The text a number is shown with: at most 6 significant decimals, no float noise (2.0999999642 → 2.1).</summary>
        public static string Format(double v)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return v.ToString(CultureInfo.InvariantCulture);
            double r = Math.Round(v, 6);
            return r.ToString("0.######", CultureInfo.InvariantCulture);
        }

        /// <summary>A double field that shows the rounded value and keeps the typed one (delayed: applied on Enter / focus out).</summary>
        public static double Number(Rect rect, GUIContent label, double value)
        {
            Typed(rect, label, value, out double v);
            return v;
        }

        // false when what is typed is not a number: the value stays
        private static bool Typed(Rect rect, GUIContent label, double value, out double v)
        {
            string shown = Format(value), typed = EditorGUI.DelayedTextField(rect, label, shown);
            v = value;
            if (typed == shown) return true;
            if (double.TryParse(typed.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out double x)) { v = x; return true; }
            return false;
        }

        public static void Number(Rect rect, SerializedProperty p, GUIContent label)
        {
            EditorGUI.BeginProperty(rect, label, p);   // also sets showMixedValue for several objects ("—")
            EditorGUI.BeginChangeCheck();
            // with several elements, a text that is no number would give them all the value of the first
            bool number = Typed(rect, label, p.doubleValue, out double v);
            if (EditorGUI.EndChangeCheck() && number) p.doubleValue = v;
            EditorGUI.EndProperty();
        }

        /// <summary>A whole number, kept as it is when what is typed is no whole number; from <paramref name="least"/> to <paramref name="most"/>.</summary>
        public static void Whole(Rect rect, SerializedProperty p, double least = int.MinValue, double most = int.MaxValue)
        {
            EditorGUI.BeginProperty(rect, GUIContent.none, p);
            EditorGUI.BeginChangeCheck();
            bool number = Typed(rect, GUIContent.none, p.longValue, out double v);
            if (EditorGUI.EndChangeCheck() && number && IsWhole(v)) p.longValue = (long)Math.Min(most, Math.Max(least, v));
            EditorGUI.EndProperty();
        }

        internal static bool IsWhole(double v) => v == Math.Floor(v) && Math.Abs(v) <= int.MaxValue;

        public static void Number(SerializedProperty p, GUIContent label = null)
            => Number(EditorGUILayout.GetControlRect(), p, label ?? new GUIContent(p.displayName, p.tooltip));

        /// <summary>Any property, doubles through <see cref="Number(SerializedProperty, GUIContent)"/>.</summary>
        public static void Field(SerializedProperty p, GUIContent label = null, bool children = true)
        {
            if (p == null) return;
            if (p.propertyType == SerializedPropertyType.Float && p.type == "double") Number(p, label);
            else EditorGUILayout.PropertyField(p, label ?? new GUIContent(p.displayName, p.tooltip), children);
        }

        // ── several objects ──────────────────────────────────────────────────

        private static string pendingNotice;

        /// <summary>The note shown when an edit went to several objects: "Capacity → applied to 5 Queues".</summary>
        internal static string AppliedMessage(string property, int count, string typeName)
            => $"{property} → applied to {count} {Plural(typeName)}";

        internal static string Plural(string name)
        {
            if (string.IsNullOrEmpty(name)) return name;
            string lower = name.ToLowerInvariant();
            if (lower.EndsWith("s") || lower.EndsWith("x") || lower.EndsWith("z") || lower.EndsWith("ch") || lower.EndsWith("sh")) return name + "es";
            if (lower.Length > 1 && lower.EndsWith("y") && "aeiou".IndexOf(lower[lower.Length - 2]) < 0) return name.Substring(0, name.Length - 1) + "ies";
            return name + "s";
        }

        /// <summary>Says in the inspector, for a moment, that an edit went to <paramref name="count"/> objects (nothing for
        /// one). Shown when the edit gesture is over — a slider released, a text committed — so once per change, not per
        /// keystroke or drag frame; <see cref="FlushNotice"/> shows it.</summary>
        public static void NotifyApplied(string property, int count, string typeName)
        {
            if (count < 2) return;
            pendingNotice = AppliedMessage(property, count, typeName);
            FlushNotice();
        }

        /// <summary>Says something in the inspector for a moment, as <see cref="NotifyApplied"/> does.</summary>
        internal static void Say(string text)
        {
            pendingNotice = text;
            FlushNotice();
        }

        /// <summary>Shows the pending <see cref="NotifyApplied"/> note once no control is dragged and no text is being typed.
        /// Inspectors call it at the end of their GUI.</summary>
        public static void FlushNotice()
        {
            if (pendingNotice == null || GUIUtility.hotControl != 0 || EditorGUIUtility.editingTextField) return;
            var window = InspectorWindow();
            Notice.Show(window, pendingNotice);
            pendingNotice = null;
        }

        // The inspector the user is editing in (the one under the mouse, else the focused one).
        private static EditorWindow InspectorWindow()
        {
            var over = EditorWindow.mouseOverWindow;
            if (over != null && over.GetType().Name.Contains("Inspector")) return over;
            var focused = EditorWindow.focusedWindow;
            if (focused != null && focused.GetType().Name.Contains("Inspector")) return focused;
            return focused != null ? focused : over;
        }

        // ── header, issues, rows ─────────────────────────────────────────────

        public static void Header(string title, string subtitle, string badge, Color badgeColor, Texture icon, string about = null)
        {
            if (titleStyle == null)
            {
                titleStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 16, clipping = TextClipping.Ellipsis };
                badgeStyle = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Ellipsis };
            }
            EditorGUILayout.Space(4);
            var r = EditorGUILayout.GetControlRect(false, 46);
            var box = new Rect(r.x, r.y + 1, 44, 44);
            Card(box, CardColor, 8f);
            if (icon != null) GUI.DrawTexture(new Rect(box.x + 5, box.y + 5, 34, 34), icon, ScaleMode.ScaleToFit);
            float x = box.xMax + 10, right = r.xMax;
            if (!string.IsNullOrEmpty(badge))
            {
                // as wide as its text, up to half of the header; a longer one is cut at its end, so the symbol of a state stays
                float width = Mathf.Clamp(badgeStyle.CalcSize(new GUIContent(badge)).x + 20, 70, Mathf.Max(100, r.width * 0.5f));
                var b = new Rect(r.xMax - width, r.y + 13, width, 20);
                Card(b, badgeColor, 10f);
                badgeStyle.normal.textColor = badgeStyle.hover.textColor = InspectorPalette.TextOn(badgeColor);
                GUI.Label(b, badge, badgeStyle);
                right = b.x - 8;
            }
            GUI.Label(new Rect(x, r.y + 3, right - x, 22), new GUIContent(title, about), titleStyle);
            GUI.Label(new Rect(x, r.y + 25, right - x, 16), new GUIContent(subtitle, about), Dim);
            EditorGUILayout.Space(4);
        }

        /// <summary>Up to a few figures side by side, what each one is under it.</summary>
        public static void Figures(IReadOnlyList<(string value, string what)> figures)
        {
            if (figureStyle == null) figureStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 15, clipping = TextClipping.Ellipsis };
            var r = EditorGUILayout.GetControlRect(false, 46);
            Card(r, CardColor);
            float w = r.width / figures.Count;
            for (int i = 0; i < figures.Count; i++)
            {
                GUI.Label(new Rect(r.x + i * w + 10, r.y + 5, w - 14, 21), new GUIContent(figures[i].value, figures[i].value), figureStyle);
                GUI.Label(new Rect(r.x + i * w + 10, r.y + 26, w - 14, 15), new GUIContent(figures[i].what, figures[i].what), Dim);
            }
            EditorGUILayout.Space(4);
        }

        private static GUIStyle noteStyle;

        /// <summary>Figures of a window as cards: what it is, the value, and what its difference tells (green better, red worse).</summary>
        public static void Figures(IReadOnlyList<(string what, string value, string note, bool? good)> figures, int perRow, bool notes)
        {
            if (figureStyle == null) figureStyle = new GUIStyle(EditorStyles.boldLabel) { fontSize = 15, clipping = TextClipping.Ellipsis };
            noteStyle ??= new GUIStyle(Dim);
            const float gap = 10;
            var r = EditorGUILayout.GetControlRect(false, notes ? 72 : 54);
            float w = (r.width - gap * (perRow - 1)) / perRow;
            for (int i = 0; i < figures.Count; i++)
            {
                var c = new Rect(r.x + i * (w + gap), r.y, w, r.height);
                Card(c, CardColor);
                GUI.Label(new Rect(c.x + 12, c.y + 8, w - 20, 15), new GUIContent(figures[i].what, figures[i].what), Dim);
                GUI.Label(new Rect(c.x + 12, c.y + 24, w - 20, 21), new GUIContent(figures[i].value, figures[i].value), figureStyle);
                if (!notes) continue;
                noteStyle.normal.textColor = noteStyle.hover.textColor = figures[i].good == null ? Dim.normal.textColor : figures[i].good.Value ? Accent
                    : EditorGUIUtility.isProSkin ? new Color(1f, 0.55f, 0.5f) : new Color(0.7f, 0.15f, 0.12f);
                GUI.Label(new Rect(c.x + 12, c.y + 48, w - 20, 15), new GUIContent(figures[i].note, figures[i].note), noteStyle);
            }
            EditorGUILayout.Space(2);
        }

        /// <summary>One of a list to choose from: its name with a line under it; true when it is clicked.</summary>
        internal static bool Item(Rect r, string name, string line, bool chosen)
        {
            if (chosen) Card(r, new Color(Accent.r, Accent.g, Accent.b, 0.22f), 5f);
            EditorGUIUtility.AddCursorRect(r, MouseCursor.Link);
            GUI.Label(new Rect(r.x + 9, r.y + 3, r.width - 14, 18), new GUIContent(name, name), chosen ? EditorStyles.boldLabel : EditorStyles.label);
            GUI.Label(new Rect(r.x + 9, r.y + 20, r.width - 14, 15), line, Dim);
            return GUI.Button(r, GUIContent.none, GUIStyle.none) && !chosen;
        }

        /// <summary>The inspector standard's header for a SimuLean tool (clock, experimenter, optimizer…): its name, its Library
        /// entry and description.</summary>
        public static void ToolHeader(Component tool, string status = null)
        {
            var info = System.Reflection.CustomAttributeExtensions.GetCustomAttribute<SimuLeanToolAttribute>(tool.GetType());
            string subtitle = info != null ? $"{info.DisplayName} · {info.Category}" : ObjectNames.NicifyVariableName(tool.GetType().Name);
            Header(tool.name, subtitle, status, new Color(0.25f, 0.45f, 0.65f), AssetPreview.GetMiniThumbnail(tool));
            if (!string.IsNullOrEmpty(info?.Description)) EditorGUILayout.LabelField(info.Description, EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space(2);
        }

        public static void Issues(List<InspectorIssue> issues)
        {
            if (issueStyle == null) issueStyle = new GUIStyle(EditorStyles.label) { wordWrap = true, fontSize = 11, alignment = TextAnchor.MiddleLeft };
            foreach (var i in issues)
            {
                var text = new GUIContent(i.Text);
                var button = new GUIContent(i.FixLabel ?? "Fix");
                float fix = i.Fix == null ? 0 : GUI.skin.button.CalcSize(button).x + 14;
                float height = Mathf.Max(28, issueStyle.CalcHeight(text, Mathf.Max(80, EditorGUIUtility.currentViewWidth - 66 - fix)) + 10);
                var r = EditorGUILayout.GetControlRect(false, height);
                Card(r, CardColor);
                GUI.Label(new Rect(r.x + 8, r.center.y - 8, 18, 18), EditorGUIUtility.IconContent(i.Severity == MessageType.Error ? "console.erroricon.sml"
                    : i.Severity == MessageType.Warning ? "console.warnicon.sml" : "console.infoicon.sml"));
                GUI.Label(new Rect(r.x + 30, r.y, r.width - 36 - fix, r.height), text, issueStyle);
                if (i.Fix != null && GUI.Button(new Rect(r.xMax - fix, r.center.y - 10, fix - 6, 20), button)) i.Fix();
                EditorGUILayout.Space(2);
            }
        }

        /// <summary>A read-only row: label, value, optional note and colour swatch (statistics).</summary>
        public static void Row(string label, string value, string note = null, Color? swatch = null)
        {
            if (rowValueStyle == null) rowValueStyle = new GUIStyle(EditorStyles.label) { fontStyle = FontStyle.Bold };
            var r = EditorGUILayout.GetControlRect();
            float lw = EditorGUIUtility.labelWidth;
            if (swatch.HasValue) EditorGUI.DrawRect(new Rect(r.x, r.y + 5, 8, 8), swatch.Value);
            GUI.Label(new Rect(r.x + 12, r.y, lw - 12, r.height), label);
            GUI.Label(new Rect(r.x + lw, r.y, (r.width - lw) * 0.5f, r.height), value, rowValueStyle);
            if (!string.IsNullOrEmpty(note)) GUI.Label(new Rect(r.x + lw + (r.width - lw) * 0.5f, r.y, (r.width - lw) * 0.5f, r.height), note, EditorStyles.miniLabel);
        }

        public static void SubHeader(string text)
        {
            EditorGUILayout.Space(2);
            EditorGUILayout.LabelField(text, EditorStyles.miniBoldLabel);
        }
    }
}
