using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace StrikeOut.EditorTools
{
    /// <summary>
    /// Windows スタンドアロンビルド。batchmode から
    /// -executeMethod StrikeOut.EditorTools.BuildScript.BuildWindows [-buildPath &lt;dir&gt;] で呼ぶ。
    /// 開発/E2E は Mono バックエンド (高速ビルド)。納品ビルドの IL2CPP は別途 (implementation-notes A-3)。
    /// </summary>
    public static class BuildScript
    {
        public const string DefaultBuildDir = @"C:\Users\s1598\strikeout\build\win64";
        public const string ExeName = "StrikeOut.exe";

        [MenuItem("StrikeOut/Windows ビルド (Mono)")]
        public static void BuildWindows()
        {
            string buildDir = ParseArg("-buildPath") ?? DefaultBuildDir;
            string exePath = Path.Combine(buildDir, ExeName);

            try
            {
                Directory.CreateDirectory(buildDir);
                ConfigurePlayerSettings();

                if (EditorBuildSettings.scenes.Length == 0)
                {
                    // シーン未生成のまま呼ばれた場合は生成してから続行する (E2E の一発実行を可能にする)。
                    SceneBuilder.Build();
                }

                var options = new BuildPlayerOptions
                {
                    scenes = ScenePaths(),
                    locationPathName = exePath,
                    target = BuildTarget.StandaloneWindows64,
                    options = BuildOptions.Development,
                };

                BuildReport report = BuildPipeline.BuildPlayer(options);
                var summary = report.summary;

                if (summary.result == BuildResult.Succeeded)
                {
                    Debug.Log($"[StrikeOut] ビルド成功: {exePath} ({summary.totalSize} bytes, " +
                              $"{summary.totalTime.TotalSeconds:F1}s)");
                    Console.WriteLine($"BUILD_OK path={exePath}");
                    return;
                }

                Debug.LogError($"[StrikeOut] ビルド失敗: result={summary.result} " +
                               $"errors={summary.totalErrors} warnings={summary.totalWarnings}");
                Console.WriteLine($"BUILD_FAILED result={summary.result} errors={summary.totalErrors}");
                EditorApplication.Exit(1);
            }
            catch (Exception ex)
            {
                Debug.LogError($"[StrikeOut] ビルド中に例外: {ex}");
                Console.WriteLine($"BUILD_FAILED exception={ex.GetType().Name}");
                EditorApplication.Exit(1);
            }
        }

        /// <summary>キオスク/投影向けの PlayerSettings をコードで固定する (docs/05 §5.1 / §5.7)。</summary>
        private static void ConfigurePlayerSettings()
        {
            PlayerSettings.companyName = "StrikeOutPJM";
            PlayerSettings.productName = "StrikeOut";

            // 投影ネイティブ解像度 1920×1200 (WUXGA 16:10, docs/10 §10.2)。
            PlayerSettings.defaultScreenWidth = 1920;
            PlayerSettings.defaultScreenHeight = 1200;
            PlayerSettings.defaultIsNativeResolution = false;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;   // 別プロセスからの OSC 受信を止めない

            // E2E はウィンドウモード (プロジェクタなし)。本番のボーダレスは運用時に切替える。
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;

            // 開発/E2E は Mono (ビルド高速)。納品時は IL2CPP を別途検討。
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
        }

        private static string[] ScenePaths()
        {
            var scenes = EditorBuildSettings.scenes;
            var paths = new System.Collections.Generic.List<string>(scenes.Length);
            foreach (var s in scenes)
            {
                if (s.enabled) paths.Add(s.path);
            }
            return paths.ToArray();
        }

        private static string ParseArg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            }
            return null;
        }
    }
}
