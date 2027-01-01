using System.Collections.Generic;
using UnityEngine;
using SimuLean.Serialization;
using SimuLean.Unity;

namespace SimuLean.Unity
{
    /// <summary>
    /// Extracts the simulation model configuration from the Unity scene.
    /// Walks all SElement components and produces a serializable SimulationConfig.
    /// Dispatches per-element extraction and connection logic to registered
    /// <see cref="IElementExtractor"/> implementations via <see cref="ElementExtractorRegistry"/>.
    /// </summary>
    [SimuLean.Unity.SimuLeanTool(SimuLean.Unity.SimuLeanToolCategories.Experiments, "Model Extractor", Description = "Exports the scene as a headless SimulationConfig (JSON)", Singleton = true, Order = 2)]
    public class UnityModelExtractor : MonoBehaviour
    {
        [Header("Model Elements")]
        [Tooltip("Model root - GameObject that contains all simulation elements. Leave null to search the entire scene.")]
        public GameObject modelRoot;

        [Header("Export Options")]
        [Tooltip("Output configuration file name")]
        public string configFileName = "simulation_config.json";

        /// <summary>The model of the scene (or of <see cref="modelRoot"/>) as a <see cref="SimulationConfig"/>.</summary>
        public SimulationConfig ExtractConfiguration() => SceneExtractor.ExtractForRun(modelRoot).Config;

        // =====================================================================
        //  JSON import / export helpers
        // =====================================================================

        /// <summary>Extracts the configuration and writes it as the model file (<see cref="ConfigJson"/>: the format the
        /// out-of-editor runner reads, an exact round trip — every parameter bag and DTO; JsonUtility lost them), saving it
        /// to persistentDataPath.</summary>
        public string ExportToJson()
        {
            var config = ExtractConfiguration();
            string json = ConfigJson.Serialize(config);

            // a scene may come from another person: it writes in its folder only
            string folder = System.IO.Path.GetFullPath(Application.persistentDataPath) + System.IO.Path.DirectorySeparatorChar, path = System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, configFileName));
            if (!path.StartsWith(folder, System.StringComparison.Ordinal))
                throw new System.InvalidOperationException($"Model Extractor: '{configFileName}' is not a file name (Config File Name): the file is written in {folder}.");
            System.IO.File.WriteAllText(path, json);

            Debug.Log($"[UnityModelExtractor] Configuration exported to: {path}");
            return json;
        }

        [ContextMenu("Extract Model Configuration")]
        public void TestExtractConfiguration()
        {
            var config = ExtractConfiguration();
            Debug.Log($"[UnityModelExtractor] Extracted {config.Elements.Count} elements " +
                      $"and {config.Connections.Count} connections");

            foreach (var elem in config.Elements)
                Debug.Log($"  Element: {elem.Name} (Type: {elem.Type}, ID: {elem.Id})");
        }

        [ContextMenu("Export to JSON")]
        public void TestExportToJson()
        {
            string json = ExportToJson();
            Debug.Log("[UnityModelExtractor] Exported:\n" + json);
        }
    }
}
