namespace StrikeOut.SensorService.HitEmit;

/// <summary>
/// 時間方向ゲート (docs/10 §10.7 の3点セット「ROI内包・点数/広がり・時間方向」の第3要素)。
/// <para>
/// 走査面内に留まる静止物 (人・腕・立て掛けた物) はセルを毎走査 (25ms 周期) 占有し続ける。
/// デバウンス (150ms) だけでは窓が明けるたびに /hit を再送出してしまうため、
/// 「観測がほぼ連続 (間隔 ≤ <see cref="ChainGapMs"/>) している区間 = 1 エピソード」を追跡し、
/// 同一エピソードからの再送出を <see cref="HitEmitter"/> 側で抑止できるようにする。
/// </para>
/// <para>
/// ボールの横断は 1〜2 走査 (25〜50ms) で消えるため 1 エピソード = 1 命中。
/// バウンドや別ボールによる同一セルへの再命中は観測が途切れる (ギャップ &gt; ChainGapMs) ため
/// 新エピソードとなり、通常どおりデバウンスのみで判定される。
/// 時刻は呼び出し側注入 (単調時計)。逆行観測は記録を維持する (安全側 = 抑止方向)。
/// 本クラス自体はスレッド安全ではない。HitEmitter 側で直列化する。
/// </para>
/// </summary>
public sealed class PresenceGate
{
    /// <summary>エピソード連鎖と見なす最大観測間隔 [ms]。走査周期 25ms × 2 + ジッタ余裕。</summary>
    public const int DefaultChainGapMs = 60;

    private readonly record struct Presence(long EpisodeStartMs, long LastSeenMs);

    private readonly Dictionary<int, Presence> _cells = new();

    /// <summary>エピソード連鎖と見なす最大観測間隔 [ms]。</summary>
    public int ChainGapMs { get; }

    /// <param name="chainGapMs">エピソード連鎖と見なす最大観測間隔 [ms]。</param>
    /// <exception cref="ArgumentOutOfRangeException">chainGapMs が 0 以下。</exception>
    public PresenceGate(int chainGapMs = DefaultChainGapMs)
    {
        if (chainGapMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(chainGapMs), chainGapMs, "連鎖間隔は正の値が必要です。");
        ChainGapMs = chainGapMs;
    }

    /// <summary>
    /// セルの占有観測を記録し、現在のエピソードの開始時刻を返す。
    /// 前回観測から <see cref="ChainGapMs"/> 以内なら同一エピソード (開始時刻は据え置き)、
    /// 超えていれば新エピソード (開始時刻 = tMs)。
    /// </summary>
    /// <param name="cell">セル番号 (ガター -1 を含む)。</param>
    /// <param name="tMs">観測時刻 [ms] (走査確定時刻 t_capture_ms)。</param>
    /// <returns>現在エピソードの開始時刻 [ms]。</returns>
    public long Observe(int cell, long tMs)
    {
        if (_cells.TryGetValue(cell, out var p))
        {
            if (tMs < p.LastSeenMs)
            {
                // 時刻逆行 (順序入れ替わり): 記録を変えず現行エピソードとして扱う (安全側)。
                return p.EpisodeStartMs;
            }
            if (tMs - p.LastSeenMs <= ChainGapMs)
            {
                _cells[cell] = new Presence(p.EpisodeStartMs, tMs);
                return p.EpisodeStartMs;
            }
        }

        _cells[cell] = new Presence(tMs, tMs);
        return tMs;
    }
}
