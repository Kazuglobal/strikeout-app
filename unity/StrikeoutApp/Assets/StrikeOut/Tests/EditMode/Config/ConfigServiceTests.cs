#nullable enable
using System;
using System.IO;
using NUnit.Framework;
using StrikeOut.Config;
using StrikeOut.Core;
using UnityEngine;

namespace StrikeOut.Tests.EditMode.Config
{
    /// <summary>
    /// ConfigService の探索順・ロード・検証のテスト。
    /// StreamingAssets/StrikeOut の実既定ファイル一式を正として代表値を検証する。
    /// </summary>
    [TestFixture]
    public sealed class ConfigServiceTests
    {
        private static string DefaultsDir => Path.Combine(Application.streamingAssetsPath, "StrikeOut");

        private string? _tempDir;

        [TearDown]
        public void TearDown()
        {
            // 自分が作った一時ディレクトリのみ削除する (プレフィックス確認付きの安全策)
            if (_tempDir != null
                && _tempDir.StartsWith(Path.GetTempPath(), StringComparison.OrdinalIgnoreCase)
                && Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, true);
            }
            _tempDir = null;
        }

        private string CreateTempDir()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "StrikeOutConfigTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            return _tempDir;
        }

        // ---- StreamingAssets 既定一式のロード ----

        [Test]
        public void Load_StreamingAssets既定一式_成功して代表値が正しい()
        {
            var svc = ConfigService.Load(new[] { DefaultsDir }, _ => { });

            // network.json — ポートの正典 9100/9101 (docs/10 §10.1)
            Assert.AreEqual(9100, svc.Network.Unity.ListenPort);
            Assert.AreEqual(9101, svc.Network.SensorService.ListenPort);
            Assert.AreEqual("127.0.0.1", svc.Network.Unity.Bind);
            Assert.AreEqual(1500, svc.Network.Heartbeat.LostMs);

            // settings.json — 基本球数 10 / Hard 0.70 (docs/10 §10.4)
            Assert.AreEqual(10, svc.Settings.Modes.Basic.BallCount);
            Assert.AreEqual(0.70f, svc.Settings.Modes.Difficulty.HardTargetScale, 1e-4f);
            Assert.AreEqual(150, svc.Settings.Input.CellCooldownMs);
            Assert.AreEqual("ja", svc.Settings.Language);

            // calibration.json — レターボックス有効領域 y=60 (1920×1200 の上下黒帯 60px)
            Assert.AreEqual(60, svc.Calibration.Projector.ActiveRegionPx.Y);
            Assert.AreEqual(1080, svc.Calibration.Projector.ActiveRegionPx.H);
            Assert.AreEqual(3, svc.Calibration.Homography.Count);

            // targets.json — 3x3 / 5x5 両レイアウト
            Assert.IsTrue(svc.Targets.Layouts.ContainsKey("3x3"));
            Assert.IsTrue(svc.Targets.Layouts.ContainsKey("5x5"));
            Assert.AreEqual(3, svc.Targets.Layouts["3x3"].Cols);

            // modes.yaml — 5モード / Hard 0.70 / revealLayers 5種
            Assert.AreEqual(5, svc.Modes.Modes.Count);
            Assert.AreEqual(10, svc.Modes.Get(GameModeId.Basic).ThrowLimit);
            Assert.AreEqual(0.70f, svc.Modes.Get(GameModeId.Difficulty).Difficulty!.Hard, 1e-4f);
            Assert.AreEqual(5, svc.Modes.Get(GameModeId.Reveal).RevealLayers.Count);
            Assert.IsTrue(svc.Modes.Get(GameModeId.Reveal).IsMultiplayer);

            // messages — カタログがロードされ ja 文言が引ける
            Assert.AreEqual("ボールを投げてスタート！", svc.Messages.Get("common.start"));
        }

        // ---- 欠落キーの既定補完 ----

        [Test]
        public void ParseSettings_空オブジェクト_全キー既定値で補完()
        {
            var s = ConfigService.ParseSettings("{}");
            Assert.AreEqual("ja", s.Language);
            Assert.AreEqual(80, s.Audio.Master);
            Assert.AreEqual(45, s.Attract.ModeSelectIdleSec);
            Assert.AreEqual(0.30f, s.Input.ConfidenceThreshold, 1e-4f);
            Assert.AreEqual(10, s.Modes.Basic.BallCount);
            Assert.AreEqual(0.70f, s.Modes.Difficulty.HardTargetScale, 1e-4f);
            Assert.AreEqual(Difficulty.Normal, s.Modes.Difficulty.DefaultLevelParsed);
            Assert.AreEqual(5, s.Modes.Reveal.Sets.Count);
            Assert.AreEqual(3000, s.Result.RankThresholds.S);
        }

        [Test]
        public void ParseSettings_部分指定_指定キーのみ上書きされ他は既定()
        {
            var s = ConfigService.ParseSettings("{ \"audio\": { \"master\": 50 }, \"modes\": { \"basic\": { \"ballCount\": 7 } } }");
            Assert.AreEqual(50, s.Audio.Master);
            Assert.AreEqual(70, s.Audio.Bgm);            // 未指定 → 既定
            Assert.AreEqual(7, s.Modes.Basic.BallCount);
            Assert.AreEqual(15, s.Modes.Designated.PromptCount); // 未指定 → 既定
        }

        // ---- 壊れた JSON / 検証エラー ----

        [Test]
        public void ParseSettings_壊れたJSON_ファイル名入りの例外()
        {
            var ex = Assert.Throws<ConfigException>(() => ConfigService.ParseSettings("{ broken"));
            StringAssert.Contains("settings.json", ex!.Message);
            StringAssert.Contains("JSON構文", ex.Message);
        }

        [Test]
        public void ParseSettings_範囲外の値_キー名入りの例外()
        {
            var ex = Assert.Throws<ConfigException>(
                () => ConfigService.ParseSettings("{ \"input\": { \"confidenceThreshold\": 5.0 } }"));
            StringAssert.Contains("input.confidenceThreshold", ex!.Message);
        }

        [Test]
        public void ParseNetwork_ポート欠落_キー名入りの例外()
        {
            var ex = Assert.Throws<ConfigException>(() => ConfigService.ParseNetwork("{}"));
            StringAssert.Contains("unity.listenPort", ex!.Message);
        }

        [Test]
        public void ParseCalibration_ホモグラフィ不正_キー名入りの例外()
        {
            var json = "{ \"homography\": [[1,0],[0,1]], \"projector\": { \"width\": 1920, \"height\": 1200, \"activeRegionPx\": { \"x\": 0, \"y\": 60, \"w\": 1920, \"h\": 1080 } } }";
            var ex = Assert.Throws<ConfigException>(() => ConfigService.ParseCalibration(json));
            StringAssert.Contains("homography", ex!.Message);
        }

        [Test]
        public void Load_壊れたsettingsが上位ディレクトリにある_例外にファイルパス()
        {
            var dir = CreateTempDir();
            File.WriteAllText(Path.Combine(dir, "settings.json"), "{ broken");
            var ex = Assert.Throws<ConfigException>(() => ConfigService.Load(new[] { dir, DefaultsDir }, _ => { }));
            StringAssert.Contains("settings.json", ex!.Message);
        }

        // ---- 探索順 ----

        [Test]
        public void ResolveSearchDirs_config指定が最優先でProgramDataとStreamingAssetsが続く()
        {
            var dirs = ConfigService.ResolveSearchDirs(
                new[] { "--config", "X:/custom" }, "P:/programData", "S:/streaming", _ => true);
            Assert.AreEqual(3, dirs.Count);
            Assert.AreEqual("X:/custom", dirs[0]);
            Assert.AreEqual("P:/programData", dirs[1]);
            Assert.AreEqual("S:/streaming", dirs[2]);
        }

        [Test]
        public void ResolveSearchDirs_イコール形式のconfig指定も解釈()
        {
            var dirs = ConfigService.ResolveSearchDirs(
                new[] { "--config=X:/custom" }, "P:/programData", "S:/streaming", _ => true);
            Assert.AreEqual("X:/custom", dirs[0]);
        }

        [Test]
        public void ResolveSearchDirs_ProgramData無し_StreamingAssetsのみ()
        {
            var dirs = ConfigService.ResolveSearchDirs(
                null, "P:/programData", "S:/streaming", d => d == "S:/streaming");
            Assert.AreEqual(1, dirs.Count);
            Assert.AreEqual("S:/streaming", dirs[0]);
        }

        [Test]
        public void ResolveSearchDirs_config指定が存在しない_例外()
        {
            var ex = Assert.Throws<ConfigException>(() => ConfigService.ResolveSearchDirs(
                new[] { "--config", "X:/missing" }, "P:/pd", "S:/sa", d => d != "X:/missing"));
            StringAssert.Contains("--config", ex!.Message);
        }

        [Test]
        public void Load_上位ディレクトリのsettingsだけが上書きされ他は同梱既定から解決()
        {
            var dir = CreateTempDir();
            File.WriteAllText(Path.Combine(dir, "settings.json"),
                "{ \"modes\": { \"basic\": { \"ballCount\": 7 } } }");
            var svc = ConfigService.Load(new[] { dir, DefaultsDir }, _ => { });
            Assert.AreEqual(7, svc.Settings.Modes.Basic.BallCount);   // 上位で上書き
            Assert.AreEqual(9100, svc.Network.Unity.ListenPort);      // 同梱既定へフォールバック
            Assert.AreEqual(5, svc.Modes.Modes.Count);
        }

        [Test]
        public void Load_必須ファイル欠落_ファイル名入りの例外()
        {
            var dir = CreateTempDir(); // 空ディレクトリのみを探索させる
            var ex = Assert.Throws<ConfigException>(() => ConfigService.Load(new[] { dir }, _ => { }));
            StringAssert.Contains("network.json", ex!.Message);
        }
    }
}
