using System.IO;
using StrikeOut.App;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StrikeOut.EditorTools
{
    /// <summary>
    /// Main.unity をコードから生成する (シーン/プレハブを手作業で作らない方針 — docs/04 §4.3)。
    /// batchmode から -executeMethod StrikeOut.EditorTools.SceneBuilder.Build で呼べる。冪等。
    /// </summary>
    public static class SceneBuilder
    {
        public const string SceneDir = "Assets/Scenes";
        public const string ScenePath = SceneDir + "/Main.unity";

        [MenuItem("StrikeOut/シーンを生成")]
        public static void Build()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            // カメラ: 投影 1920×1200 のレターボックス。UI は CanvasScaler が px 等倍で写像する。
            var cameraGo = new GameObject("MainCamera", typeof(Camera));
            cameraGo.tag = "MainCamera";
            var camera = cameraGo.GetComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;   // 黒帯 (docs/05 §5.2.1)
            camera.orthographic = true;
            camera.orthographicSize = 600f;         // 1200px / 2
            camera.transform.position = new Vector3(0f, 0f, -10f);

            // EventSystem (uGUI の入力処理に必要)。
            new GameObject("EventSystem",
                typeof(UnityEngine.EventSystems.EventSystem),
                typeof(UnityEngine.EventSystems.StandaloneInputModule));

            // アプリのエントリポイント。
            new GameObject("Bootstrap", typeof(Bootstrap));

            Directory.CreateDirectory(SceneDir);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            RegisterInBuildSettings();
            Debug.Log($"[StrikeOut] シーンを生成: {ScenePath}");
        }

        /// <summary>生成したシーンを EditorBuildSettings の先頭へ登録する (重複登録しない)。</summary>
        private static void RegisterInBuildSettings()
        {
            var scenes = EditorBuildSettings.scenes;
            foreach (var s in scenes)
            {
                if (s.path == ScenePath) return;
            }

            var updated = new EditorBuildSettingsScene[scenes.Length + 1];
            updated[0] = new EditorBuildSettingsScene(ScenePath, true);
            for (int i = 0; i < scenes.Length; i++) updated[i + 1] = scenes[i];
            EditorBuildSettings.scenes = updated;
        }
    }
}
