// Entry point for the Strikeout Sensor Service (process A). Loads the config/ JSON files,
// selects the simulated or real (SCIP2.0/TCP) LiDAR source per SensorDetectionConfig, and wires
// its scans through Pipeline.PipelineRunner to the /hit and /heartbeat OSC publishers, plus the
// inbound /calib,/mode,/ping command listener. Kept deliberately thin: all pipeline logic lives
// in PipelineRunner so it can be exercised without sockets in tests.
// Contract/schema details: docs/10_canonical_decisions.md.
using Strikeout.SensorService.Lidar;
using Strikeout.SensorService.Networking;
using Strikeout.SensorService.Pipeline;
using Strikeout.Shared.Config;

return await RunAsync(args).ConfigureAwait(false);

static async Task<int> RunAsync(string[] args)
{
    try
    {
        var configDir = Path.Combine(AppContext.BaseDirectory, "config");
        var networkConfig = ConfigLoader.LoadNetworkConfig(Path.Combine(configDir, "network.json"));
        var detectionConfig = ConfigLoader.LoadSensorDetectionConfig(Path.Combine(configDir, "sensor.json"));
        var calibrationConfig = ConfigLoader.LoadCalibrationConfig(Path.Combine(configDir, "calibration.json"));

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true; // request cooperative shutdown instead of an abrupt process kill
            cts.Cancel();
        };

        var pipeline = new PipelineRunner(detectionConfig, calibrationConfig);
        using var hitPublisher = new HitEventPublisher(networkConfig.SensorToUnity);
        using var heartbeatPublisher = new HeartbeatPublisher(networkConfig.SensorToUnity, detectionConfig);
        using var commandListener = new CommandListener(networkConfig.UnityToSensor);

        pipeline.OnHitEvent += hit =>
        {
            Console.WriteLine($"[Hit] seq={hit.Seq} cell={hit.Cell} u={hit.U} v={hit.V} cluster={hit.ClusterSize} conf={hit.Confidence:F2}");
            hitPublisher.Send(hit);
        };

        IScanSource scanSource = detectionConfig.UseSimulatedSource
            ? new SimulatedLidarSource(BuildDemoScenarios(), idleFramesBeforeFirstPitch: 120, idleFramesBetweenPitches: 60)
            : new Scip2LidarSource(networkConfig.Lidar);

        scanSource.OnScan += pipeline.ProcessScan;
        scanSource.OnStateChanged += heartbeatPublisher.UpdateState;
        scanSource.OnStateChanged += state => Console.WriteLine($"[SensorState] {state}");

        Console.WriteLine($"Strikeout Sensor Service starting (simulated source: {detectionConfig.UseSimulatedSource}).");
        Console.WriteLine($"  /hit,/heartbeat -> {networkConfig.SensorToUnity.Host}:{networkConfig.SensorToUnity.Port}");
        Console.WriteLine($"  /calib,/mode,/ping listening on {networkConfig.UnityToSensor.Host}:{networkConfig.UnityToSensor.Port}");

        var scanTask = scanSource.StartAsync(cts.Token);
        var heartbeatTask = heartbeatPublisher.RunAsync(cts.Token);
        var commandTask = commandListener.RunAsync(cts.Token);

        try
        {
            await Task.WhenAll(scanTask, heartbeatTask, commandTask).ConfigureAwait(false);
        }
        finally
        {
            await scanSource.DisposeAsync().ConfigureAwait(false);
        }

        Console.WriteLine("Strikeout Sensor Service stopped.");
        return 0;
    }
    catch (Exception ex)
    {
        Console.Error.WriteLine($"Fatal error: {ex}");
        return 1;
    }
}

/// <summary>
/// Illustrative dev-mode ball crossings for the no-hardware simulated source, landing roughly
/// near the center, top-left and bottom-right of the default 1920x1200 active display rect
/// under the identity-homography default calibration, so a developer running the service
/// without hardware sees a handful of /hit events land in different grid cells.
/// </summary>
static IReadOnlyList<PitchScenario> BuildDemoScenarios() => new[]
{
    new PitchScenario(Name: "demo-center", StartXMm: 960, StartYMm: 600, SpeedMmPerSec: 300, DirectionDeg: 0, DurationMs: 100),
    new PitchScenario(Name: "demo-top-left", StartXMm: 200, StartYMm: 200, SpeedMmPerSec: 300, DirectionDeg: 0, DurationMs: 100),
    new PitchScenario(Name: "demo-bottom-right", StartXMm: 1400, StartYMm: 900, SpeedMmPerSec: 300, DirectionDeg: 0, DurationMs: 100),
};
