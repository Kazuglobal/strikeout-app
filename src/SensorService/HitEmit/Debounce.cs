namespace StrikeOut.SensorService.HitEmit;

/// <summary>
/// セル単位デバウンス (docs/10 §10.4: cellDebounceMs = 150。バウンド/多重検知の二重加点抑止)。
/// <para>
/// 時刻は呼び出し側から ms で注入する (内部で時計を持たない。単調時計 = GetTickCount64 相当を想定)。
/// 受理条件: 当該セルの初回、または (tMs − 前回受理時刻) ≥ WindowMs。
/// docs/03 §3.3.6 の除去条件は「直前ヒットから T_debounce **未満**」のため、
/// ちょうど WindowMs 経過した命中は受理する (クールダウン明け。Unity 側 Judge と同一境界)。
/// 棄却された命中はウィンドウを延長しない。
/// 時刻が逆行した場合 (順序入れ替わり) も安全側に倒して棄却する。
/// </para>
/// <para>
/// ガター (cell = -1) も 1 つのセルとして扱い、連続ガターのスパムを抑止する。
/// 本クラス自体はスレッド安全ではない。<see cref="HitEmitter"/> 側でアクセスを直列化する。
/// </para>
/// </summary>
public sealed class Debounce
{
    private readonly Dictionary<int, long> _lastAcceptedMs = new();

    /// <summary>デバウンス窓 [ms]。</summary>
    public int WindowMs { get; }

    /// <param name="windowMs">デバウンス窓 [ms] (SensorTuningConfig.Hit.CellDebounceMs)。</param>
    /// <exception cref="ArgumentOutOfRangeException">windowMs が負。</exception>
    public Debounce(int windowMs)
    {
        if (windowMs < 0)
            throw new ArgumentOutOfRangeException(nameof(windowMs), windowMs, "デバウンス窓は 0 以上が必要です。");
        WindowMs = windowMs;
    }

    /// <summary>
    /// 命中を受理できるか判定し、受理した場合のみ当該セルの最終受理時刻を更新する。
    /// </summary>
    /// <param name="cell">セル番号 (ガター -1 を含む)。</param>
    /// <param name="tMs">命中時刻 [ms] (呼び出し側注入の単調時計)。</param>
    /// <returns>受理 = true / デバウンス棄却 = false。</returns>
    public bool TryAccept(int cell, long tMs)
    {
        if (_lastAcceptedMs.TryGetValue(cell, out var last) && tMs - last < WindowMs)
            return false;

        _lastAcceptedMs[cell] = tMs;
        return true;
    }

    /// <summary>
    /// 当該セルの最終受理時刻を取得する (時間方向ゲートがエピソード開始と突き合わせるために使う)。
    /// </summary>
    /// <returns>受理履歴があれば true。</returns>
    public bool TryGetLastAccepted(int cell, out long tMs) => _lastAcceptedMs.TryGetValue(cell, out tMs);
}
