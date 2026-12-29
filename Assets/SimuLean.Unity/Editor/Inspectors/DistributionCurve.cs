using System;
using UnityEditor;
using UnityEngine;
using SimuLean.Stochastics;
using SimuLean.Unity.Editor;

namespace SimuLean.Unity
{
    /// <summary>
    /// The shape of a configured distribution, drawn under its parameters: what the numbers mean, seen at once, with the mean marked.
    /// Only the shape: heights are relative to the highest point, so no scale is given and nothing is computed for the model here.
    /// </summary>
    internal sealed class DistributionCurve
    {
        public const float Height = 70;
        private const float MeanLine = 14;

        /// <summary>The values shown, from <see cref="Low"/> to <see cref="High"/>.</summary>
        public double Low { get; private set; }
        public double High { get; private set; }
        /// <summary>The ends are only where the drawing stops, not limits the user has typed.</summary>
        public bool Open { get; private set; }

        private Func<double, double> at;      // relative height; null: the bars are given
        private double[] values, heights;     // the bars of a distribution of separate values

        /// <summary>The shape, or null for a distribution without one (a single value, an expression, parameters that are not valid).</summary>
        public static DistributionCurve Of(SerializedProperty p, RandomProcessType type)
        {
            if (Problem(p, type) != null) return null;
            double D(string f) => Value(p, f);
            DistributionCurve c;
            switch (type)
            {
                case RandomProcessType.Uniform: c = Smooth(D("uniformMin"), D("uniformMax"), false, x => 1); break;
                case RandomProcessType.Triangular:
                {
                    double a = D("triangularMin"), m = D("triangularMode"), b = D("triangularMax");
                    c = Smooth(a, b, false, x => x < m ? (x - a) / (m - a) : x > m ? (b - x) / (b - m) : 1);
                    break;
                }
                case RandomProcessType.Normal:
                {
                    double mean = D("normalMean"), sd = D("normalStdDev");
                    c = Smooth(mean - 3.5 * sd, mean + 3.5 * sd, true, x => Math.Exp(-(x - mean) * (x - mean) / (2 * sd * sd)));
                    break;
                }
                case RandomProcessType.Exponential: { double rate = D("exponentialRate"); c = Smooth(0, 5 / rate, true, x => Math.Exp(-rate * x)); break; }
                case RandomProcessType.Gamma: c = Gamma(D("gammaShape"), D("gammaScale")); break;
                case RandomProcessType.ChiSquare: c = Gamma(D("chiSquareDf") / 2, 2); break;
                case RandomProcessType.Weibull:
                {
                    double k = D("weibullShape"), l = D("weibullScale");
                    c = Smooth(0, Probability.WeibullQuantile(0.995, k, l), true, x => Math.Pow(x / l, k - 1) * Math.Exp(-Math.Pow(x / l, k)));
                    break;
                }
                case RandomProcessType.LogNormal:
                {
                    double mu = D("logNormalMu"), s = D("logNormalSigma");
                    c = Smooth(0, Math.Exp(mu + 2.6 * s), true, x => x <= 0 ? 0 : Math.Exp(-(Math.Log(x) - mu) * (Math.Log(x) - mu) / (2 * s * s)) / x);
                    break;
                }
                case RandomProcessType.Beta:
                {
                    double a = D("betaAlpha"), b = D("betaBeta"), lo = D("betaMin"), hi = D("betaMax");
                    c = Smooth(lo, hi, false, x => Math.Pow((x - lo) / (hi - lo), a - 1) * Math.Pow((hi - x) / (hi - lo), b - 1));
                    break;
                }
                case RandomProcessType.FDistribution:
                {
                    double d1 = D("fDistD1"), d2 = D("fDistD2");
                    c = Smooth(0, Probability.FQuantile(0.995, d1, d2), true, x => Math.Pow(x, d1 / 2 - 1) * Math.Pow(1 + d1 * x / d2, -(d1 + d2) / 2));
                    break;
                }
                case RandomProcessType.Poisson:
                {
                    double l = D("poissonLambda"), sd = Math.Sqrt(l);
                    c = Counts(Math.Max(0, Math.Floor(l - 4 * sd)), Math.Ceiling(l + 4 * sd) + 1, true, k => Probability.PoissonPmf(k, l));
                    break;
                }
                case RandomProcessType.Binomial:
                {
                    int n = (int)D("binomialN"); double q = D("binomialP"), sd = Math.Sqrt(n * q * (1 - q));
                    c = Counts(Math.Max(0, Math.Floor(n * q - 4 * sd)), Math.Min(n, Math.Ceiling(n * q + 4 * sd)), true, k => Probability.BinomialPmf(k, n, q));
                    break;
                }
                case RandomProcessType.DiscreteUniform: c = Counts(D("discreteUniformMin"), D("discreteUniformMax"), false, k => 1); break;
                case RandomProcessType.Discrete: c = Listed(p.FindPropertyRelative("discreteValues"), p.FindPropertyRelative("discreteWeights")); break;
                default: return null;
            }
            return c != null && c.High > c.Low && !double.IsInfinity(c.High) ? c : null;
        }

        /// <summary>What is wrong with the parameters, in a few words, or null.</summary>
        public static string Problem(SerializedProperty p, RandomProcessType type)
        {
            double D(string f) => Value(p, f);
            string Above0(params (string field, string name)[] fields)
            {
                foreach (var (field, name) in fields) if (!(D(field) > 0)) return name + " must be above 0";
                return null;
            }
            switch (type)
            {
                case RandomProcessType.Uniform: return D("uniformMin") <= D("uniformMax") ? null : "min must not be above max";
                case RandomProcessType.Triangular:
                    return D("triangularMin") <= D("triangularMode") && D("triangularMode") <= D("triangularMax") ? null : "must be in order: min ≤ mode ≤ max";
                case RandomProcessType.Normal: return D("normalStdDev") >= 0 ? null : "std dev must not be negative";
                case RandomProcessType.Exponential: return Above0(("exponentialRate", "rate"));
                case RandomProcessType.Gamma: return Above0(("gammaShape", "shape"), ("gammaScale", "scale"));
                case RandomProcessType.Weibull: return Above0(("weibullShape", "shape"), ("weibullScale", "scale"));
                case RandomProcessType.LogNormal: return D("logNormalSigma") >= 0 ? null : "sigma must not be negative";
                case RandomProcessType.Beta: return Above0(("betaAlpha", "alpha"), ("betaBeta", "beta")) ?? (D("betaMin") <= D("betaMax") ? null : "min must not be above max");
                case RandomProcessType.ChiSquare: return Above0(("chiSquareDf", "df"));
                case RandomProcessType.StudentT: return Above0(("studentTDf", "df"));
                case RandomProcessType.FDistribution: return Above0(("fDistD1", "d1"), ("fDistD2", "d2"));
                case RandomProcessType.Poisson: return Above0(("poissonLambda", "lambda"));
                case RandomProcessType.Binomial: return Above0(("binomialN", "n")) ?? (D("binomialP") >= 0 && D("binomialP") <= 1 ? null : "p must be between 0 and 1");
                case RandomProcessType.DiscreteUniform: return D("discreteUniformMin") <= D("discreteUniformMax") ? null : "min must not be above max";
                default: return null;
            }
        }

        private static double Value(SerializedProperty p, string field)
        {
            var q = p.FindPropertyRelative(field);
            return q == null ? double.NaN : q.propertyType == SerializedPropertyType.Integer ? q.intValue : q.doubleValue;
        }

        private static DistributionCurve Smooth(double low, double high, bool open, Func<double, double> height)
            => new DistributionCurve { Low = low, High = high, Open = open, at = height };

        private static DistributionCurve Gamma(double shape, double scale)
            => Smooth(0, shape * scale + 4 * Math.Sqrt(shape) * scale, true, x => x <= 0 ? (shape > 1 ? 0 : shape < 1 ? double.PositiveInfinity : 1)
                                                                               : Math.Exp((shape - 1) * Math.Log(x / scale) - x / scale - (shape > 1 ? (shape - 1) * (Math.Log(shape - 1) - 1) : 0)));

        private static DistributionCurve Counts(double low, double high, bool open, Func<int, double> weight)
        {
            // more bars than pixels say nothing: a wide range is thinned
            int first = (int)Math.Ceiling(low), last = (int)Math.Floor(high), step = Math.Max(1, (last - first) / 200);
            int n = (last - first) / step + 1;
            if (n < 2) return null;
            var c = new DistributionCurve { Low = first, High = last, Open = open, values = new double[n], heights = new double[n] };
            for (int i = 0; i < n; i++) { c.values[i] = first + i * step; c.heights[i] = weight(first + i * step); }
            return c;
        }

        private static DistributionCurve Listed(SerializedProperty values, SerializedProperty weights)
        {
            if (values == null || values.arraySize < 2) return null;
            bool weighted = weights != null && weights.arraySize == values.arraySize;
            var c = new DistributionCurve { Low = double.MaxValue, High = double.MinValue, Open = true, values = new double[values.arraySize], heights = new double[values.arraySize] };
            for (int i = 0; i < values.arraySize; i++)
            {
                double v = c.values[i] = values.GetArrayElementAtIndex(i).doubleValue;
                c.heights[i] = weighted ? weights.GetArrayElementAtIndex(i).doubleValue : 1;
                c.Low = Math.Min(c.Low, v); c.High = Math.Max(c.High, v);
            }
            return c;
        }

        /// <summary>The relative height (0 to 1) at <paramref name="n"/> points spread evenly from <see cref="Low"/> to <see cref="High"/>;
        /// null for separate values.</summary>
        internal double[] Heights(int n)
        {
            if (at == null) return null;
            var h = new double[n];
            double top = 0;
            for (int i = 0; i < n; i++)
            {
                h[i] = at(Low + (High - Low) * i / (n - 1));
                if (!double.IsNaN(h[i]) && !double.IsInfinity(h[i])) top = Math.Max(top, h[i]);
            }
            for (int i = 0; i < n; i++) h[i] = double.IsNaN(h[i]) || top <= 0 ? 0 : Math.Min(1, h[i] / top);
            return h;
        }

        // ── drawing ──────────────────────────────────────────────────────────

        public void Draw(Rect r, double mean)
        {
            if (Event.current.type != EventType.Repaint || r.width < 40) return;
            var line = SimuLeanGUI.Accent;
            var fill = new Color(line.r, line.g, line.b, 0.28f);
            // whole pixels of the screen, so that the columns of the filling neither overlap nor leave gaps
            float pixel = 1f / EditorGUIUtility.pixelsPerPoint;
            var plot = GUIUtility.AlignRectToDevice(new Rect(r.x + 6, r.y, r.width - 12, r.height));
            float x0 = plot.x, width = plot.width, floor = r.yMax - MeanLine - 2, tall = floor - r.y - 6;
            float X(double v) => x0 + (float)((v - Low) / (High - Low)) * width;

            if (at != null)
            {
                int n = Mathf.Max(2, Mathf.RoundToInt(width / pixel) + 1);
                var h = Heights(n);
                var path = new Vector3[n + 2];
                path[0] = new Vector3(x0, floor); path[n + 1] = new Vector3(x0 + width, floor);
                for (int i = 0; i < n; i++)
                {
                    float x = x0 + width * i / (n - 1), y = floor - (float)h[i] * tall;
                    if (i < n - 1) EditorGUI.DrawRect(new Rect(x0 + i * pixel, y, pixel, floor - y), fill);
                    path[i + 1] = new Vector3(x, y);
                }
                var before = Handles.color;
                Handles.color = line;
                Handles.DrawAAPolyLine(2f, path);
                Handles.color = before;
            }
            else
            {
                double top = 0;
                foreach (double v in heights) top = Math.Max(top, v);
                float bar = Mathf.Clamp(width / heights.Length * 0.5f, 1, 10);
                if (top > 0)
                    for (int i = 0; i < heights.Length; i++)
                    {
                        float y = (float)(heights[i] / top) * tall;
                        EditorGUI.DrawRect(new Rect(Mathf.Clamp(X(values[i]) - bar / 2, x0, x0 + width - bar), floor - y, bar, y), line);
                    }
            }
            EditorGUI.DrawRect(new Rect(x0, floor, width, 1), fill);

            float left = x0, right = x0 + width;
            var under = new Rect(x0, floor + 2, width, MeanLine);
            if (Open)
            {
                var low = new GUIContent(Short(Low)); var high = new GUIContent(Short(High));
                float lw = Width(low), hw = Width(high);
                GUI.Label(new Rect(x0, under.y, lw, MeanLine), low, SimuLeanGUI.Dim);
                GUI.Label(new Rect(x0 + width - hw, under.y, hw, MeanLine), high, SimuLeanGUI.Dim);
                left += lw + 4; right -= hw + 4;
            }
            if (double.IsNaN(mean) || mean < Low || mean > High) return;
            var stroke = EditorStyles.label.normal.textColor;
            for (float y = r.y + 2; y < floor; y += 6) EditorGUI.DrawRect(new Rect(Mathf.Round(X(mean)), y, 1, Mathf.Min(3, floor - y)), stroke);
            var text = new GUIContent("mean " + Short(mean) + " " + SimuLeanGUI.TimeUnit);
            float w = Width(text);
            GUI.Label(new Rect(Mathf.Clamp(X(mean) - w / 2, left, Mathf.Max(left, right - w)), under.y, w, MeanLine), text, SimuLeanGUI.Dim);
        }

        // measured with the style that does not shorten: the one that does answers with the width of its dots
        private static float Width(GUIContent text) => Mathf.Ceil(EditorStyles.miniLabel.CalcSize(text).x) + 2;

        // enough figures to read, none of the noise: 5.333333 is 5.33 and 12345.678 is 12346
        internal static string Short(double v)
        {
            double size = Math.Abs(v);
            return SimuLeanGUI.Format(Math.Round(v, size >= 100 ? 0 : size >= 10 ? 1 : size >= 1 ? 2 : 4));
        }
    }
}
