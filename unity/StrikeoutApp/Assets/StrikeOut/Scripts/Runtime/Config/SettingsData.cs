#nullable enable
using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using StrikeOut.Core;

namespace StrikeOut.Config
{
    /// <summary>
    /// settings.json (docs/05 §5.7) の不変スキーマ。
    /// 欠落キーはコンストラクタで既定値に補完される (ファイル自体が無い場合は <see cref="Default"/>)。
    /// ネットワーク設定 (ポート等) は本型に含めない — network.json が単一の真実源 (D4, docs/10 §10.1)。
    /// </summary>
    public sealed class SettingsData
    {
        public static readonly SettingsData Default = new SettingsData(null, null, null, null, null, null);

        public string Language { get; }
        public SoundSettings Audio { get; }
        public AttractSettings Attract { get; }
        public InputSettings Input { get; }
        public ModesSettings Modes { get; }
        public ResultSettings Result { get; }

        [JsonConstructor]
        public SettingsData(string? language, SoundSettings? audio, AttractSettings? attract,
                            InputSettings? input, ModesSettings? modes, ResultSettings? result)
        {
            Language = language ?? "ja";
            Audio = audio ?? SoundSettings.Default;
            Attract = attract ?? AttractSettings.Default;
            Input = input ?? InputSettings.Default;
            Modes = modes ?? ModesSettings.Default;
            Result = result ?? ResultSettings.Default;
        }
    }

    /// <summary>音量設定 (0–100)。UnityEngine.AudioSettings と衝突しない名前にしている。</summary>
    public sealed class SoundSettings
    {
        public static readonly SoundSettings Default = new SoundSettings(null, null, null, null);

        public int Master { get; }
        public int Bgm { get; }
        public int Se { get; }
        public bool QuietPreset { get; }

        [JsonConstructor]
        public SoundSettings(int? master, int? bgm, int? se, bool? quietPreset)
        {
            Master = master ?? 80;
            Bgm = bgm ?? 70;
            Se = se ?? 85;
            QuietPreset = quietPreset ?? false;
        }
    }

    /// <summary>アトラクト遷移の秒数 (docs/10 §10.4 正典: 45/20/60)。</summary>
    public sealed class AttractSettings
    {
        public static readonly AttractSettings Default = new AttractSettings(null, null, null);

        public int ModeSelectIdleSec { get; }
        public int ResultIdleSec { get; }
        public int PlayRetireSec { get; }

        [JsonConstructor]
        public AttractSettings(int? modeSelectIdleSec, int? resultIdleSec, int? playRetireSec)
        {
            ModeSelectIdleSec = modeSelectIdleSec ?? 45;
            ResultIdleSec = resultIdleSec ?? 20;
            PlayRetireSec = playRetireSec ?? 60;
        }
    }

    /// <summary>命中入力の判定パラメータ (docs/05 §5.7 判定分類)。</summary>
    public sealed class InputSettings
    {
        public static readonly InputSettings Default = new InputSettings(null, null, null, null);

        public float ConfidenceThreshold { get; }
        public int MaxSimultaneousHits { get; }
        public int CellCooldownMs { get; }
        public int HitRadiusPx { get; }

        [JsonConstructor]
        public InputSettings(float? confidenceThreshold, int? maxSimultaneousHits, int? cellCooldownMs, int? hitRadiusPx)
        {
            ConfidenceThreshold = confidenceThreshold ?? 0.30f;
            MaxSimultaneousHits = maxSimultaneousHits ?? 8;
            CellCooldownMs = cellCooldownMs ?? 150;      // docs/10 §10.4 正典 150ms
            HitRadiusPx = hitRadiusPx ?? 120;
        }
    }

    /// <summary>モード別設定のコンテナ。</summary>
    public sealed class ModesSettings
    {
        public static readonly ModesSettings Default = new ModesSettings(null, null, null, null, null);

        public BasicModeSettings Basic { get; }
        public DifficultyModeSettings Difficulty { get; }
        public DesignatedModeSettings Designated { get; }
        public TimeAttackModeSettings TimeAttack { get; }
        public RevealModeSettings Reveal { get; }

        [JsonConstructor]
        public ModesSettings(BasicModeSettings? basic, DifficultyModeSettings? difficulty,
                             DesignatedModeSettings? designated, TimeAttackModeSettings? timeAttack,
                             RevealModeSettings? reveal)
        {
            Basic = basic ?? BasicModeSettings.Default;
            Difficulty = difficulty ?? DifficultyModeSettings.Default;
            Designated = designated ?? DesignatedModeSettings.Default;
            TimeAttack = timeAttack ?? TimeAttackModeSettings.Default;
            Reveal = reveal ?? RevealModeSettings.Default;
        }
    }

    /// <summary>モード1 基本 (規定投球数の正典 = 10球, docs/10 §10.4)。</summary>
    public sealed class BasicModeSettings
    {
        public static readonly BasicModeSettings Default = new BasicModeSettings(null);

        public int BallCount { get; }

        [JsonConstructor]
        public BasicModeSettings(int? ballCount)
        {
            BallCount = ballCount ?? 10;
        }
    }

    /// <summary>モード2 難易度 (Hard 的サイズの正典 = 0.70×, docs/10 §10.4)。</summary>
    public sealed class DifficultyModeSettings
    {
        public static readonly DifficultyModeSettings Default = new DifficultyModeSettings(null, null, null);

        /// <summary>既定難易度名 (JSON キーは "default")。</summary>
        public string DefaultLevel { get; }
        public bool HardMovingTargets { get; }
        public float HardTargetScale { get; }

        [JsonConstructor]
        public DifficultyModeSettings(string? @default, bool? hardMovingTargets, float? hardTargetScale)
        {
            DefaultLevel = @default ?? "Normal";
            HardMovingTargets = hardMovingTargets ?? false;
            HardTargetScale = hardTargetScale ?? 0.70f;
        }

        /// <summary>既定難易度を Core.Difficulty に解決する (不正値は例外。ロード時に検証済みの前提)。</summary>
        public Difficulty DefaultLevelParsed =>
            TryParseLevel(DefaultLevel, out var d)
                ? d
                : throw new InvalidOperationException($"modes.difficulty.default が不正です: '{DefaultLevel}'");

        public static bool TryParseLevel(string? name, out Difficulty difficulty)
        {
            switch (name?.Trim().ToLowerInvariant())
            {
                case "easy": difficulty = Difficulty.Easy; return true;
                case "normal": difficulty = Difficulty.Normal; return true;
                case "hard": difficulty = Difficulty.Hard; return true;
                default: difficulty = Difficulty.Normal; return false;
            }
        }
    }

    /// <summary>モード3 指定ターゲット。</summary>
    public sealed class DesignatedModeSettings
    {
        public static readonly DesignatedModeSettings Default = new DesignatedModeSettings(null, null, null);

        public int PromptCount { get; }
        /// <summary>出題タイムアウト秒。0 は無効 (off)。</summary>
        public int PromptTimeoutSec { get; }
        public bool MissAdvances { get; }

        [JsonConstructor]
        public DesignatedModeSettings(int? promptCount, int? promptTimeoutSec, bool? missAdvances)
        {
            PromptCount = promptCount ?? 15;
            PromptTimeoutSec = promptTimeoutSec ?? 8;
            MissAdvances = missAdvances ?? false;
        }
    }

    /// <summary>モード4 タイムアタック。</summary>
    public sealed class TimeAttackModeSettings
    {
        public static readonly TimeAttackModeSettings Default = new TimeAttackModeSettings(null, null, null, null);

        public int TimeLimit { get; }
        public float RespawnDelay { get; }
        public float BonusTargetRate { get; }
        public float TimeBonusRate { get; }

        [JsonConstructor]
        public TimeAttackModeSettings(int? timeLimit, float? respawnDelay, float? bonusTargetRate, float? timeBonusRate)
        {
            TimeLimit = timeLimit ?? 60;
            RespawnDelay = respawnDelay ?? 0.4f;
            BonusTargetRate = bonusTargetRate ?? 0.05f;
            TimeBonusRate = timeBonusRate ?? 0.03f;
        }
    }

    /// <summary>モード5 イラスト出現 (素材キー5種の正典 = docs/10 §10.4)。</summary>
    public sealed class RevealModeSettings
    {
        /// <summary>隠しイラスト素材キーの正典 (提案書③〜⑧由来)。</summary>
        public static readonly IReadOnlyList<string> CanonicalSets =
            Array.AsReadOnly(new[] { "dinosaur", "monster", "meteor", "volcano", "robot" });

        public static readonly RevealModeSettings Default = new RevealModeSettings(null, null, null, null);

        /// <summary>"endless" | "timed"。</summary>
        public string Mode { get; }
        public int TimeLimit { get; }
        public string Grid { get; }
        public IReadOnlyList<string> Sets { get; }

        [JsonConstructor]
        public RevealModeSettings(string? mode, int? timeLimit, string? grid, string[]? sets)
        {
            Mode = mode ?? "endless";
            TimeLimit = timeLimit ?? 90;
            Grid = grid ?? "5x5";
            Sets = sets != null ? Array.AsReadOnly(sets) : CanonicalSets;
        }
    }

    /// <summary>リザルト設定。</summary>
    public sealed class ResultSettings
    {
        public static readonly ResultSettings Default = new ResultSettings(null);

        public RankThresholds RankThresholds { get; }

        [JsonConstructor]
        public ResultSettings(RankThresholds? rankThresholds)
        {
            RankThresholds = rankThresholds ?? RankThresholds.Default;
        }
    }

    /// <summary>ランク閾値 (S ≥ A ≥ B ≥ C, docs/05 §5.4.5)。</summary>
    public sealed class RankThresholds
    {
        public static readonly RankThresholds Default = new RankThresholds(null, null, null, null);

        public int S { get; }
        public int A { get; }
        public int B { get; }
        public int C { get; }

        [JsonConstructor]
        public RankThresholds(int? s, int? a, int? b, int? c)
        {
            S = s ?? 3000;
            A = a ?? 2000;
            B = b ?? 1000;
            C = c ?? 0;
        }

        /// <summary>スコアからランク文字 (S/A/B/C) を返す。</summary>
        public string RankFor(int score)
        {
            if (score >= S) return "S";
            if (score >= A) return "A";
            if (score >= B) return "B";
            return "C";
        }
    }
}
