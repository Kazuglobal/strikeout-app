// StrikeOut UST-10LX シミュレータ — エントリポイント。
// 起動・接続・投球のコンソール出力は本層のみで行う (E2E は下記の
// "SIM: throw t=... cell=... x=... y=..." 行を投球毎にアサートする)。
using StrikeOut.Simulator;

const int DefaultPort = 10940; // UST-10LX 既定ポート (docs/03 §3.6, config/network.json sensor.port)

int port = DefaultPort;
string scenarioArg = "default";
bool loop = false;

for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--port":
            if (++i >= args.Length || !int.TryParse(args[i], out port) || port is < 0 or > 65535)
            {
                return Usage("--port には 0〜65535 の整数を指定してください。");
            }

            break;
        case "--scenario":
            if (++i >= args.Length || string.IsNullOrWhiteSpace(args[i]))
            {
                return Usage("--scenario には default またはシナリオファイルパスを指定してください。");
            }

            scenarioArg = args[i];
            break;
        case "--loop":
            loop = true;
            break;
        case "--help":
        case "-h":
            PrintUsage(Console.Out);
            return 0;
        default:
            return Usage($"不明な引数です: {args[i]}");
    }
}

BallScenario scenario;
try
{
    scenario = scenarioArg == "default"
        ? BallScenario.CreateDefault()
        : BallScenario.LoadFromFile(scenarioArg);
}
catch (Exception ex) when (ex is InvalidDataException or ArgumentException or NotSupportedException)
{
    Console.Error.WriteLine($"SIM: シナリオ読込失敗: {ex.Message}");
    return 1;
}

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true; // 即時プロセス終了を抑止し、サーバの安全停止 (接続クローズ) を通す
    cts.Cancel();
};

try
{
    await using var server = new ScipServer(
        port, scenario, loop, log: message => Console.WriteLine($"SIM: {message}"));

    // E2E が期待する投球ログ (1 投球 = 1 行。書式を変えないこと)
    server.OnThrowStreamed += t =>
        Console.WriteLine($"SIM: throw t={t.TimeMs} cell={t.Cell} x={t.XWallMm:F0} y={t.YWallMm:F0}");

    server.Start();
    Console.WriteLine(
        $"SIM: listening port={server.Port} scenario={scenarioArg} " +
        $"throws={scenario.Throws.Count} durationMs={scenario.DurationMs} loop={loop}");
    Console.WriteLine("SIM: Ctrl+C で停止します。");

    try
    {
        await Task.Delay(Timeout.Infinite, cts.Token);
    }
    catch (OperationCanceledException)
    {
        // Ctrl+C — 正常停止経路
    }

    await server.StopAsync();
    Console.WriteLine("SIM: stopped");
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"SIM: 致命的エラー: {ex}");
    return 1;
}

static int Usage(string message)
{
    Console.Error.WriteLine($"SIM: {message}");
    PrintUsage(Console.Error);
    return 2;
}

static void PrintUsage(TextWriter writer)
{
    writer.WriteLine("使い方: Simulator [--port <int>] [--scenario <default|ファイルパス>] [--loop]");
    writer.WriteLine("  --port     待受 TCP ポート (既定 10940 = UST-10LX 既定)");
    writer.WriteLine("  --scenario 投球シナリオ。default = 3x3 の 9 セル + ガター 1 投。");
    writer.WriteLine("             ファイル指定時は JSON 配列 [{\"timeMs\":6000,\"xWallMm\":2995,\"yWallMm\":1583}, ...]");
    writer.WriteLine("  --loop     シナリオを繰り返す");
}
