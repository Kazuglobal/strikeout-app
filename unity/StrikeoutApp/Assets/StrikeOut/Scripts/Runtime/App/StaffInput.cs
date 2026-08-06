using StrikeOut.Core;
using StrikeOut.Modes;
using UnityEngine;

namespace StrikeOut.App
{
    /// <summary>
    /// スタッフ操作 (docs/05 §5.4.3)。legacy Input Manager を使う (com.unity.inputsystem 不使用 = D-5)。
    /// 数字1–5=モード / Space=スタート・一時停止 / Esc=アトラクト / F1=設定 / Ctrl+Shift+S=保守オーバーレイ。
    /// </summary>
    internal static class StaffInput
    {
        /// <summary>保守オーバーレイが要求されたか (PIN 入力 UI は設定オーバーレイ側の責務)。</summary>
        internal static bool MaintenanceRequested { get; private set; }

        internal static void Poll(Bootstrap app, ScreenStateMachine screen, FileLogger logger)
        {
            // 隠しホットキー Ctrl+Shift+S (docs/10 §10.4 正準)。
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            if (ctrl && shift && Input.GetKeyDown(KeyCode.S))
            {
                MaintenanceRequested = !MaintenanceRequested;
                logger.Info($"保守オーバーレイ {(MaintenanceRequested ? "表示" : "非表示")} 要求 (PIN 必須)");
                return;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                screen.NotifyReturnToAttract();
                return;
            }

            if (Input.GetKeyDown(KeyCode.F1))
            {
                logger.Info("設定タブ要求");
                return;
            }

            if (Input.GetKeyDown(KeyCode.Space))
            {
                // Result からは「もう一度」、それ以外は入力扱い (アイドル計測リセット/ウェイク)。
                if (screen.State == ScreenState.Result) screen.NotifyPlayAgain();
                else screen.NotifyInput();
                return;
            }

            // 数字キー 1–5 = モード選択。
            if (Input.GetKeyDown(KeyCode.Alpha1)) app.StartMode(GameModeId.Basic);
            else if (Input.GetKeyDown(KeyCode.Alpha2)) app.StartMode(GameModeId.Difficulty);
            else if (Input.GetKeyDown(KeyCode.Alpha3)) app.StartMode(GameModeId.Designated);
            else if (Input.GetKeyDown(KeyCode.Alpha4)) app.StartMode(GameModeId.TimeAttack);
            else if (Input.GetKeyDown(KeyCode.Alpha5)) app.StartMode(GameModeId.Reveal);
        }
    }
}
