using UnityEditor;
using UnityEngine;

namespace SimuLean.Unity.Editor
{
    /// <summary>
    /// Keeps the runtime HUD's profile as it was set in Play (<i>Customize ▸ Keep in the scene</i>): Unity drops changes
    /// made in Play, so the profile is stored when asked and written back to the scene's <see cref="SimHud"/> when Play
    /// ends — an undoable change that marks the scene modified (the user saves it). Editor only: a player build offers no
    /// Keep.
    /// </summary>
    [InitializeOnLoad]
    internal static class HudProfileKeeper
    {
        private const string Key = "SimuLean.Hud.KeptProfile";

        static HudProfileKeeper()
        {
            SimHud.KeepProfile = Keep;
            EditorApplication.playModeStateChanged += OnPlayMode;
        }

        private static void Keep(SimHud hud)
        {
            if (hud == null) return;
            string id = GlobalObjectId.GetGlobalObjectIdSlow(hud).ToString();
            SessionState.SetString(Key, id + "\n" + JsonUtility.ToJson(hud.profile));
        }

        private static void OnPlayMode(PlayModeStateChange change)
        {
            if (change != PlayModeStateChange.EnteredEditMode) return;
            string kept = SessionState.GetString(Key, "");
            if (kept.Length == 0) return;
            SessionState.EraseString(Key);
            int nl = kept.IndexOf('\n');
            if (nl <= 0 || !GlobalObjectId.TryParse(kept.Substring(0, nl), out var id)) return;
            if (!(GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id) is SimHud hud)) return;
            Undo.RecordObject(hud, "Keep the HUD's profile");
            JsonUtility.FromJsonOverwrite(kept.Substring(nl + 1), hud.profile);
            EditorUtility.SetDirty(hud);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(hud.gameObject.scene);
            AgentModels.ByHand(hud.gameObject.scene);
            Debug.Log("[SimuLean] The HUD's profile from Play is kept in the scene (save the scene to keep it).");
        }
    }
}
