using StrikeOut.SensorService.Contracts;

namespace StrikeOut.SensorService.Diagnostics;

/// <summary>
/// 周期 Tick 源の抽象 (テストでは手動 Tick できるフェイクを注入する)。
/// <see cref="Start"/> は 1 回のみ。<see cref="Stop"/> 以降 onTick は呼ばれないこと。
/// </summary>
public interface ITickSource : IDisposable
{
    /// <summary>interval 周期で onTick を呼び出す (初回は interval 経過後)。</summary>
    void Start(TimeSpan interval, Action onTick);

    /// <summary>Tick を停止する (多重呼び出し可)。</summary>
    void Stop();
}

/// <summary>
/// 実運用向け <see cref="ITickSource"/> (System.Threading.Timer ベース。コールバックはスレッドプール実行)。
/// コールバック内例外は呼び出し側 (HeartbeatService) が捕捉する契約
/// (Timer コールバックの未捕捉例外はプロセスを落とすため)。
/// </summary>
public sealed class ThreadingTickSource : ITickSource
{
    private readonly object _gate = new();
    private Timer? _timer;
    private bool _disposed;

    public void Start(TimeSpan interval, Action onTick)
    {
        ArgumentNullException.ThrowIfNull(onTick);
        if (interval <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(interval), interval, "interval は正の値でなければなりません。");

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_timer is not null)
                throw new InvalidOperationException("ThreadingTickSource は既に開始されています。");
            _timer = new Timer(static s => ((Action)s!)(), onTick, interval, interval);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            _disposed = true;
        }
    }
}

/// <summary>
/// /heartbeat 送出サービス (正典 = docs/10 §10.1)。
/// スキーマ: アドレス "/heartbeat"、引数順 <c>i seq, h t_ms, i sensor_state</c>
/// (seq = 0 起点の単調増加 int32、t_ms = OS 起動後ミリ秒 int64、sensor_state = 0–3)。
/// 既定周期 1000 ms (1 Hz)。受信側 (Unity) は 1500 ms 途絶で切断判定する (docs/10 §10.4 heartbeatLostMs)。
/// - <see cref="SensorState"/> は Func 注入で毎 Tick 評価する。
/// - 時計は Func 注入 (既定 = <see cref="Environment.TickCount64"/> = GetTickCount64 相当。docs/10 §10.1 時刻契約)。
/// - 送信失敗でサービスを落とさない: <see cref="SendErrorCount"/> に計上し (任意で onSendError 通知) 継続する。
///   seq は送信失敗時も進める (受信側は UDP 欠番許容のため、失敗 = 欠番として観測される)。
/// - 本サービスは注入された <see cref="ITickSource"/> の所有権を持ち Dispose する。
///   <see cref="IOscSender"/> は共有資源のため Dispose しない。
/// </summary>
public sealed class HeartbeatService : IDisposable
{
    /// <summary>OSC アドレス (docs/10 §10.1)。</summary>
    public const string OscAddress = "/heartbeat";

    /// <summary>既定送出周期 1000 ms = 1 Hz (docs/10 §10.1)。</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMilliseconds(1000);

    private readonly IOscSender _sender;
    private readonly Func<SensorState> _stateProvider;
    private readonly Func<long> _clockMs;
    private readonly ITickSource _tickSource;
    private readonly TimeSpan _interval;
    private readonly Action<Exception>? _onSendError;
    private readonly object _gate = new();

    private int _nextSeq;
    private long _sentCount;
    private long _sendErrorCount;
    private bool _started;
    private bool _disposed;

    /// <param name="sender">OSC 送信 (所有権は呼び出し側。Dispose しない)。</param>
    /// <param name="stateProvider">現在のセンサ状態 (毎 Tick 評価)。</param>
    /// <param name="tickSource">周期 Tick 源 (所有権は本サービスへ移り Dispose される)。</param>
    /// <param name="clockMs">t_ms 時計 (null なら Environment.TickCount64)。テストでは固定値を注入。</param>
    /// <param name="interval">送出周期 (null なら 1000 ms)。正の値であること。</param>
    /// <param name="onSendError">送信失敗通知 (任意)。コールバック内例外は握らずカウンタのみ計上する。</param>
    public HeartbeatService(
        IOscSender sender,
        Func<SensorState> stateProvider,
        ITickSource tickSource,
        Func<long>? clockMs = null,
        TimeSpan? interval = null,
        Action<Exception>? onSendError = null)
    {
        ArgumentNullException.ThrowIfNull(sender);
        ArgumentNullException.ThrowIfNull(stateProvider);
        ArgumentNullException.ThrowIfNull(tickSource);
        var iv = interval ?? DefaultInterval;
        if (iv <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(interval), iv, "interval は正の値でなければなりません。");

        _sender = sender;
        _stateProvider = stateProvider;
        _tickSource = tickSource;
        _clockMs = clockMs ?? (static () => Environment.TickCount64);
        _interval = iv;
        _onSendError = onSendError;
    }

    /// <summary>送信成功回数。</summary>
    public long SentCount
    {
        get { lock (_gate) return _sentCount; }
    }

    /// <summary>送信失敗回数 (失敗でも周期送出は継続する)。</summary>
    public long SendErrorCount
    {
        get { lock (_gate) return _sendErrorCount; }
    }

    /// <summary>周期送出を開始する。初回送出は 1 周期経過後。2 回目の呼び出しは例外。</summary>
    /// <exception cref="ObjectDisposedException">Dispose 後に呼ばれた場合。</exception>
    /// <exception cref="InvalidOperationException">既に開始済みの場合。</exception>
    public void Start()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started)
                throw new InvalidOperationException("HeartbeatService は既に開始されています。");
            _started = true;
            _tickSource.Start(_interval, OnTick);
        }
    }

    /// <summary>Tick を停止し TickSource を破棄する (多重呼び出し可)。IOscSender は破棄しない。</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _tickSource.Stop();
            _tickSource.Dispose();
        }
    }

    /// <summary>
    /// 1 Tick 分の送出。失敗はカウンタ計上のみで周期を止めない
    /// (Timer スレッド上の未捕捉例外はプロセスを落とすため、ここで全例外を境界処理する)。
    /// </summary>
    private void OnTick()
    {
        lock (_gate)
        {
            if (_disposed) return;

            var seq = _nextSeq;
            _nextSeq++; // 失敗時も進める (欠番として観測させる)

            try
            {
                _sender.Send(OscAddress, seq, _clockMs(), (int)_stateProvider());
                _sentCount++;
            }
            catch (Exception ex)
            {
                _sendErrorCount++;
                try
                {
                    _onSendError?.Invoke(ex);
                }
                catch (Exception)
                {
                    // 通知コールバック自身の例外で Tick スレッドを落とさない。
                    _sendErrorCount++;
                }
            }
        }
    }
}
