using System;
using UnityEditor;
using UnityEngine;
using SimuLean.Unity.Editor;

namespace SimuLean.Unity
{
    /// <summary>
    /// A distribution: the label and its type; the parameters of that type side by side, each under its name (rounded display); and
    /// its shape with the mean marked (<see cref="DistributionCurve"/>), or what is wrong with the parameters. A constant takes one line.
    /// Every element's sampler uses it.
    /// </summary>
    [CustomPropertyDrawer(typeof(RandomProcessConfig))]
    public class RandomProcessConfigDrawer : PropertyDrawer
    {
        private static readonly (string field, string label)[] None = new (string, string)[0];

        /// <summary>The parameters of each distribution, with their short labels.</summary>
        public static (string field, string label)[] Parameters(RandomProcessType t)
        {
            switch (t)
            {
                case RandomProcessType.Constant: return new[] { ("constantValue", "value") };
                case RandomProcessType.Uniform: return new[] { ("uniformMin", "min"), ("uniformMax", "max") };
                case RandomProcessType.Normal: return new[] { ("normalMean", "mean"), ("normalStdDev", "std dev") };
                case RandomProcessType.Exponential: return new[] { ("exponentialRate", "rate") };
                case RandomProcessType.Triangular: return new[] { ("triangularMin", "min"), ("triangularMode", "mode"), ("triangularMax", "max") };
                case RandomProcessType.Gamma: return new[] { ("gammaShape", "shape"), ("gammaScale", "scale") };
                case RandomProcessType.Weibull: return new[] { ("weibullShape", "shape"), ("weibullScale", "scale") };
                case RandomProcessType.LogNormal: return new[] { ("logNormalMu", "mu"), ("logNormalSigma", "sigma") };
                case RandomProcessType.Beta: return new[] { ("betaAlpha", "alpha"), ("betaBeta", "beta"), ("betaMin", "min"), ("betaMax", "max") };
                case RandomProcessType.ChiSquare: return new[] { ("chiSquareDf", "df") };
                case RandomProcessType.StudentT: return new[] { ("studentTDf", "df"), ("studentTClamp", "≥ 0") };
                case RandomProcessType.FDistribution: return new[] { ("fDistD1", "d1"), ("fDistD2", "d2") };
                case RandomProcessType.Poisson: return new[] { ("poissonLambda", "lambda") };
                case RandomProcessType.Binomial: return new[] { ("binomialN", "n"), ("binomialP", "p") };
                case RandomProcessType.DiscreteUniform: return new[] { ("discreteUniformMin", "min"), ("discreteUniformMax", "max") };
                default: return None;
            }
        }

        /// <summary>The mean of the configured distribution (NaN when it has none or depends on the item).</summary>
        public static double Mean(SerializedProperty p, RandomProcessType t)
        {
            double D(string f) { var q = p.FindPropertyRelative(f); return q == null ? double.NaN : q.propertyType == SerializedPropertyType.Integer ? q.intValue : q.doubleValue; }
            switch (t)
            {
                case RandomProcessType.Constant: return D("constantValue");
                case RandomProcessType.Uniform: return (D("uniformMin") + D("uniformMax")) / 2;
                case RandomProcessType.Normal: return D("normalMean");
                case RandomProcessType.Exponential: return D("exponentialRate") > 0 ? 1 / D("exponentialRate") : double.NaN;
                case RandomProcessType.Triangular: return (D("triangularMin") + D("triangularMode") + D("triangularMax")) / 3;
                case RandomProcessType.Gamma: return D("gammaShape") * D("gammaScale");
                case RandomProcessType.Weibull: return D("weibullShape") > 0 ? D("weibullScale") * SimuLean.Stochastics.Probability.Gamma(1 + 1 / D("weibullShape")) : double.NaN;
                case RandomProcessType.LogNormal: return Math.Exp(D("logNormalMu") + D("logNormalSigma") * D("logNormalSigma") / 2);
                case RandomProcessType.Beta:
                    double a = D("betaAlpha"), b = D("betaBeta");
                    return D("betaMin") + (D("betaMax") - D("betaMin")) * a / (a + b);
                case RandomProcessType.ChiSquare: return D("chiSquareDf");
                case RandomProcessType.FDistribution: return D("fDistD2") > 2 ? D("fDistD2") / (D("fDistD2") - 2) : double.NaN;
                case RandomProcessType.Poisson: return D("poissonLambda");
                case RandomProcessType.Binomial: return D("binomialN") * D("binomialP");
                case RandomProcessType.DiscreteUniform: return (D("discreteUniformMin") + D("discreteUniformMax")) / 2;
                case RandomProcessType.Discrete:
                {
                    var values = p.FindPropertyRelative("discreteValues");
                    var weights = p.FindPropertyRelative("discreteWeights");
                    if (values == null || values.arraySize == 0) return double.NaN;
                    bool weighted = weights != null && weights.arraySize == values.arraySize;
                    double sum = 0, total = 0;
                    for (int i = 0; i < values.arraySize; i++)
                    {
                        double w = weighted ? weights.GetArrayElementAtIndex(i).doubleValue : 1;
                        sum += values.GetArrayElementAtIndex(i).doubleValue * w;
                        total += w;
                    }
                    return total > 0 ? sum / total : double.NaN;
                }
                default: return double.NaN;
            }
        }

        private static float Line => EditorGUIUtility.singleLineHeight;
        private static float Gap => EditorGUIUtility.standardVerticalSpacing;
        private const float NameLine = 14;

        private static bool MixedParameters(SerializedProperty property, RandomProcessType type)
        {
            if (!property.hasMultipleDifferentValues) return false;
            if (type == RandomProcessType.Discrete) return true;
            foreach (var (f, _) in Parameters(type))
                if (property.FindPropertyRelative(f)?.hasMultipleDifferentValues ?? false) return true;
            return false;
        }

        // what goes under the parameters: the shape, or the problem; neither when several objects differ
        private static float Under(SerializedProperty property, RandomProcessType type, out DistributionCurve curve, out string problem)
        {
            curve = null; problem = null;
            if (MixedParameters(property, type)) return 0;
            problem = DistributionCurve.Problem(property, type);
            if (problem != null) return Line;
            curve = DistributionCurve.Of(property, type);
            return curve != null ? DistributionCurve.Height : 0;
        }

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            EditorGUI.BeginProperty(position, label, property);
            var typeProp = property.FindPropertyRelative("strategyType");
            var type = (RandomProcessType)typeProp.enumValueIndex;

            // line 1: label | type | the value of a constant, or the mean when no shape shows it
            var r = new Rect(position.x, position.y, position.width, Line);
            var field = EditorGUI.PrefixLabel(r, label);
            int indent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;
            // several objects: a different type each shows no parameters (they are not the same ones); different
            // parameters show "—" and no mean
            bool mixedType = typeProp.hasMultipleDifferentValues;
            double mean = mixedType ? double.NaN : Mean(property, type);
            DistributionCurve curve = null;
            string problem = null;
            float under = mixedType ? 0 : Under(property, type, out curve, out problem);
            bool constant = !mixedType && type == RandomProcessType.Constant;
            bool mixedMean = !mixedType && MixedParameters(property, type);
            float meanWidth = constant ? Mathf.Max(70, field.width * 0.45f) : double.IsNaN(mean) || under > 0 ? 0 : Mathf.Min(110, field.width * 0.4f);
            EditorGUI.PropertyField(new Rect(field.x, field.y, field.width - (meanWidth > 0 ? meanWidth + 4 : 0), Line), typeProp, GUIContent.none);
            if (constant)
            {
                var value = property.FindPropertyRelative("constantValue");
                var unit = new GUIContent(SimuLeanGUI.TimeUnit);
                float unitWidth = EditorStyles.miniLabel.CalcSize(unit).x;
                SimuLeanGUI.Number(new Rect(field.xMax - meanWidth, field.y, meanWidth - unitWidth - 4, Line), value, GUIContent.none);
                GUI.Label(new Rect(field.xMax - unitWidth, field.y, unitWidth, Line), unit, EditorStyles.miniLabel);
            }
            else if (meanWidth > 0)
                GUI.Label(new Rect(field.xMax - meanWidth, field.y, meanWidth, Line),
                          mixedMean ? "mean —" : "mean " + SimuLeanGUI.Format(mean) + " " + SimuLeanGUI.TimeUnit, EditorStyles.miniLabel);

            // below: the parameters side by side (or the expression), then the shape
            var row = new Rect(field.x, position.y + Line + Gap, field.width, Line);
            if (mixedType || constant) { }
            else if (type == RandomProcessType.Expression)
            {
                var expr = property.FindPropertyRelative("expression");
                row.height = EditorGUI.GetPropertyHeight(expr, GUIContent.none);
                EditorGUI.PropertyField(row, expr, GUIContent.none);
            }
            else if (type == RandomProcessType.Discrete)
            {
                // the values and weights as one line, value:weight; ... (a value alone weighs 1)
                string text = SimuLeanCommands.DistributionText(property);
                string shown = text.StartsWith("Discrete~") ? text.Substring("Discrete~".Length).Replace("~", "; ") : "";
                var tip = new GUIContent("", "value:weight; value:weight ... (e.g. 1:0.6; 2:0.3; 5:0.1); a value alone weighs 1");
                string edited = EditorGUI.DelayedTextField(row, tip, shown);
                if (edited != shown)
                {
                    try { SimuLeanCommands.AssignDistribution(property, "Discrete~" + edited.Replace(";", "~")); }
                    catch (System.ArgumentException e) { Debug.LogWarning("[SimuLean] " + e.Message); }
                }
            }
            else
            {
                var ps = Parameters(type);
                if (ps.Length > 0)
                {
                    row.height = NameLine + Line;
                    float w = row.width / ps.Length;
                    for (int i = 0; i < ps.Length; i++)
                    {
                        var q = property.FindPropertyRelative(ps[i].field);
                        if (q == null) continue;
                        float width = i < ps.Length - 1 ? w - 4 : w;
                        GUI.Label(new Rect(row.x + i * w, row.y, width, NameLine), new GUIContent(ps[i].label, q.tooltip), SimuLeanGUI.Dim);
                        var cell = new Rect(row.x + i * w, row.y + NameLine, width, Line);
                        if (q.propertyType == SerializedPropertyType.Float) SimuLeanGUI.Number(cell, q, GUIContent.none);
                        else EditorGUI.PropertyField(cell, q, GUIContent.none);
                    }
                }
            }
            var below = new Rect(row.x, row.yMax + Gap, row.width, under);
            if (problem != null) GUI.Label(below, problem, SimuLeanGUI.Wrong);
            else curve?.Draw(below, mean);
            EditorGUI.indentLevel = indent;
            EditorGUI.EndProperty();
        }

        public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
        {
            var typeProp = property.FindPropertyRelative("strategyType");
            if (typeProp.hasMultipleDifferentValues) return Line;
            var type = (RandomProcessType)typeProp.enumValueIndex;
            if (type == RandomProcessType.Expression) return Line + Gap + EditorGUI.GetPropertyHeight(property.FindPropertyRelative("expression"), GUIContent.none);
            if (type == RandomProcessType.Constant || (type != RandomProcessType.Discrete && Parameters(type).Length == 0)) return Line;
            float under = Under(property, type, out _, out _);
            return Line + Gap + (type == RandomProcessType.Discrete ? 0 : NameLine) + Line + (under > 0 ? Gap + under : 0);
        }
    }
}
