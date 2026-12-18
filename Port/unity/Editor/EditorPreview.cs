#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace BroforceAndroid
{
    /// <summary>
    /// Local preview harness. Device builds cost half an hour, so visual changes (shaders,
    /// texture sampling, sprite materials) are checked here first: this opens the game's
    /// first scene and enters play mode in the editor, where a change is visible in seconds.
    /// </summary>
    static class EditorPreview
    {
        [MenuItem("Broforce Preview/Play First Scene")]
        public static void PlayFirstScene()
        {
            var scenes = EditorBuildSettings.scenes;
            if (scenes.Length == 0)
            {
                Debug.LogError("[preview] no scenes in Build Settings");
                return;
            }
            EditorSceneManager.OpenScene(scenes[0].path);
            EditorApplication.isPlaying = true;
        }

        /// <summary>Entry point for `Unity -executeMethod BroforceAndroid.EditorPreview.PlayFromCommandLine`.</summary>
        public static void PlayFromCommandLine()
        {
            EditorApplication.delayCall += PlayFirstScene;
        }
    }
}
#endif
