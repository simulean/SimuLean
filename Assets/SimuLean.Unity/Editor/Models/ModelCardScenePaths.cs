using System;
using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// A model's or an example's card names its scene (<see cref="SimuLeanModelCard.scenePath"/>): when the scene is moved or
    /// renamed (Project window, <c>AssetDatabase.MoveAsset</c>, a model folder moved) the card is pointed at the new path,
    /// after the import (a card is not saved while assets are being imported). On save, <c>SimuLeanModels</c> does the same.
    /// </summary>
    internal sealed class ModelCardScenePaths : AssetPostprocessor
    {
        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (Application.isBatchMode || moved == null) return;
            for (int i = 0; i < moved.Length && i < movedFrom.Length; i++)
            {
                if (!moved[i].EndsWith(".unity", StringComparison.OrdinalIgnoreCase)) continue;
                string to = moved[i], from = movedFrom[i];
                EditorApplication.delayCall += () =>
                {
                    try { SimuLeanModels.SceneMoved(from, to); }
                    catch (Exception e) { Debug.LogWarning($"[SimuLean] The card of '{to}' could not follow the scene: {e.Message}"); }
                };
            }
        }
    }
}
