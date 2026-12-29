using SimuLean.Stochastics.Distributions;
using SimuLean.Unity;
using System.Collections.Generic;
using System.Globalization;
using System;
using UnityEngine;

namespace SimuLean.Serialization
{
    internal static class ExtractorHelpers
    {
        /// <summary>
        /// Writes a RandomProcessConfig as the element's setting at the path of its field (<c>delayStrategy</c> →
        /// <c>delayStrategy.strategyType</c>, <c>delayStrategy.constantValue</c>…; a typed
        /// <see cref="SamplerSettings"/> with the chosen distribution's fields only; the build side is
        /// <c>ElementBuildHelpers.BuildRandomProcess</c>).
        /// </summary>
        public static void ExtractRandomProcessConfig(
            RandomProcessConfig randomConfig, ElementConfig config, string field)
        {
            if (randomConfig == null) return;
            config.Set(field, randomConfig.ToSettings());
        }

        public static void ExtractOutputStrategyConfig(
            OutputStrategyConfig strategyConfig, ElementConfig elementConfig) => ExtractOutputStrategyConfig(strategyConfig, elementConfig, "outputStrategy");

        /// <summary>A routing under <paramref name="key"/> (<c>outputStrategy</c>, a picking station's <c>returnsStrategy</c>).
        /// A rule's parameters are the element's own records (<c>rule</c>): each routing's merged into them, so a returns rule
        /// gets its parameters as the main routing's rule does.</summary>
        public static void ExtractOutputStrategyConfig(
            OutputStrategyConfig strategyConfig, ElementConfig elementConfig, string key)
        {
            if (strategyConfig == null) return;
            elementConfig.Set(key + ".strategyType", strategyConfig.strategyType.ToString());
            elementConfig.Set(key + ".parameterKey", strategyConfig.parameterKey ?? "");
            elementConfig.Set(key + ".routingExpression", strategyConfig.routingExpression ?? "");
            if (strategyConfig.strategyType == OutputStrategyType.BestScore)
            {
                elementConfig.Set(key + ".scoreExpression", strategyConfig.scoreExpression ?? "");
                elementConfig.Set(key + ".whenBestFull", strategyConfig.whenBestFull);
            }
            if (strategyConfig.strategyType == OutputStrategyType.Rule)
            {
                // a routing rule (a choice rule): its type name, the full policy and its parameters
                elementConfig.Set(key + ".rule", (strategyConfig.rule ?? "").Trim());
                elementConfig.Set(key + ".whenBestFull", strategyConfig.whenBestFull);
                RuleParameterValue.Extract(elementConfig, strategyConfig.ruleParameters);
            }
            if (strategyConfig.strategyType == OutputStrategyType.TowardDestination)
            {
                elementConfig.Set(key + ".destinationLabel", (strategyConfig.destinationLabel ?? "").Trim());
                elementConfig.Set(key + ".loadWeight", strategyConfig.loadWeight.AsTyped());
                elementConfig.Set(key + ".requireRoom", strategyConfig.requireRoom);
                elementConfig.Set(key + ".fallbackOutput", strategyConfig.fallbackOutput);
            }
            if (strategyConfig.strategyType == OutputStrategyType.Probability)
            {
                // each weight as its shortest text, read back as a double (0.9f is 0.9, as it always was)
                var weights = new List<double>();
                if (strategyConfig.weights != null)
                    foreach (float w in strategyConfig.weights)
                        weights.Add(w.AsTyped());
                elementConfig.Set(key + ".weights", weights.ToArray());
            }
        }
        /// <summary>A MultiLabel admission's records, typed.</summary>
        public static List<LabelValueSettings> LabelValues(List<LabelValuePair> pairs)
        {
            var list = new List<LabelValueSettings>();
            if (pairs != null)
                foreach (var p in pairs)
                    if (p != null) list.Add(LabelValueSettings.Of(p.label, p.value));
            return list;
        }

        public static void ExtractInputStrategyConfig(
            InputStrategyConfig strategyConfig, ElementConfig elementConfig)
        {
            if (strategyConfig == null) return;
            elementConfig.Set("inputStrategy.strategyType", strategyConfig.strategyType.ToString());
            elementConfig.Set("inputStrategy.singleLabelName", strategyConfig.singleLabelName ?? "");
            elementConfig.Set("inputStrategy.condition", strategyConfig.condition ?? "");
            elementConfig.Set("inputStrategy.singleLabelValue", strategyConfig.singleLabelValue ?? "");

            if (strategyConfig.multiLabelPairs != null)
                elementConfig.Set("inputStrategy.multiLabelPairs", LabelValues(strategyConfig.multiLabelPairs));

            var first = new List<string>();
            if (strategyConfig.priority != null)
                foreach (var e in strategyConfig.priority)
                    if (e != null) first.Add(e.name);
            if (first.Count > 0)
            {
                elementConfig.Set("inputStrategy.priority", first);
                elementConfig.Set("inputStrategy.priorityLimit", strategyConfig.priorityLimit);
            }
        }
    }
}
