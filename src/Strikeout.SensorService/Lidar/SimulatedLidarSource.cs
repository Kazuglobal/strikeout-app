using Strikeout.SensorService.Model;
using Strikeout.Shared;

namespace Strikeout.SensorService.Lidar;

/// <summary>
/// Deterministic, hardware-free stand-in for <see cref="Scip2LidarSource"/>: generates
/// <see cref="ScanFrame"/>s at the canonical 40Hz (25ms) scan period from a constant
/// wall-parallel background distance, with zero or more injected <see cref="PitchScenario"/>
/// ball crossings composited on top. Used both by unit tests (via the synchronous
/// <see cref="GenerateFrames"/>) and as a runnable no-hardware demo source (via
/// <see cref="StartAsync"/>), so both paths exercise identical scan-generation logic.
/// </summary>
public sealed class SimulatedLidarSource : IScanSource
{
    /// <summary>Canonical scan period: 40Hz.</summary>
    public const int ScanPeriodMs = 25;

    /// <summary>Default constant background (wall-parallel plane) return distance.</summary>
    public const double DefaultBackgroundDistanceMm = 2000.0;

    /// <summary>Canonical ball diameter (docs/10_canonical_decisions.md).</summary>
    public const double DefaultBallDiameterMm = 50.0;

    /// <summary>Default angular sweep matching a Hokuyo UST-10LX-class sensor's full range.</summary>
    public const double DefaultAngleMinDeg = -135.0;

    public const double DefaultAngleMaxDeg = 135.0;

    public const double DefaultAngleStepDeg = 0.25;

    private const byte BackgroundIntensity = 50;
    private const byte BallIntensity = 200;

    private readonly IReadOnlyList<PitchScenario> _scenarios;
    private readonly double _angleMinDeg;
    private readonly double _angleStepDeg;
    private readonly int _stepCount;
    private readonly double _backgroundDistanceMm;
    private readonly int _idleFramesBeforeFirstPitch;
    private readonly int _idleFramesBetweenPitches;

    public event Action<ScanFrame>? OnScan;
    public event Action<SensorState>? OnStateChanged;

    /// <param name="scenarios">Ball crossings to composite, played back in order.</param>
    /// <param name="angleMinDeg">Lower bound of the simulated angular sweep, in degrees.</param>
    /// <param name="angleMaxDeg">Upper bound of the simulated angular sweep, in degrees.</param>
    /// <param name="angleStepDeg">Angular spacing between consecutive simulated beams.</param>
    /// <param name="backgroundDistanceMm">Constant background return distance when no ball
    /// occupies a given beam (the canonical wall-parallel scan plane is modelled as a flat
    /// distance value rather than true wall geometry; see docs/10_canonical_decisions.md, 10.7,
    /// for why real background subtraction cannot assume this in production).</param>
    /// <param name="idleFramesBeforeFirstPitch">Background-only frames emitted before the
    /// first scenario starts.</param>
    /// <param name="idleFramesBetweenPitches">Background-only frames emitted after each
    /// scenario (including the last).</param>
    public SimulatedLidarSource(
        IReadOnlyList<PitchScenario> scenarios,
        double angleMinDeg = DefaultAngleMinDeg,
        double angleMaxDeg = DefaultAngleMaxDeg,
        double angleStepDeg = DefaultAngleStepDeg,
        double backgroundDistanceMm = DefaultBackgroundDistanceMm,
        int idleFramesBeforeFirstPitch = 4,
        int idleFramesBetweenPitches = 8)
    {
        ArgumentNullException.ThrowIfNull(scenarios);
        if (angleStepDeg <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(angleStepDeg), angleStepDeg, "Angle step must be positive.");
        }

        if (angleMaxDeg < angleMinDeg)
        {
            throw new ArgumentOutOfRangeException(nameof(angleMaxDeg), angleMaxDeg, "Angle max must be >= angle min.");
        }

        _scenarios = scenarios;
        _angleMinDeg = angleMinDeg;
        _angleStepDeg = angleStepDeg;
        _stepCount = (int)Math.Round((angleMaxDeg - angleMinDeg) / angleStepDeg) + 1;
        _backgroundDistanceMm = backgroundDistanceMm;
        _idleFramesBeforeFirstPitch = idleFramesBeforeFirstPitch;
        _idleFramesBetweenPitches = idleFramesBetweenPitches;
    }

    /// <summary>
    /// Synchronously generates the full deterministic frame sequence: idle background frames,
    /// then for each scenario in turn its crossing frames followed by idle frames. Exposed so
    /// tests can assert exact frame counts and trajectories without real-time delays.
    /// </summary>
    public IReadOnlyList<ScanFrame> GenerateFrames()
    {
        var frames = new List<ScanFrame>();
        long t = 0;

        void AppendIdleFrames(int count)
        {
            for (var i = 0; i < count; i++)
            {
                frames.Add(BuildFrame(t, scenario: null, elapsedMsInScenario: 0));
                t += ScanPeriodMs;
            }
        }

        AppendIdleFrames(_idleFramesBeforeFirstPitch);

        foreach (var scenario in _scenarios)
        {
            var frameCount = Math.Max(1, (int)Math.Ceiling(scenario.DurationMs / ScanPeriodMs));
            for (var i = 0; i < frameCount; i++)
            {
                frames.Add(BuildFrame(t, scenario, elapsedMsInScenario: i * (double)ScanPeriodMs));
                t += ScanPeriodMs;
            }

            AppendIdleFrames(_idleFramesBetweenPitches);
        }

        return frames;
    }

    /// <summary>Replays <see cref="GenerateFrames"/> in real time (one frame every 25ms) as an <see cref="IScanSource"/>.</summary>
    public async Task StartAsync(CancellationToken ct)
    {
        OnStateChanged?.Invoke(SensorState.Connecting);
        var frames = GenerateFrames();
        OnStateChanged?.Invoke(SensorState.Streaming);

        foreach (var frame in frames)
        {
            if (ct.IsCancellationRequested)
            {
                break;
            }

            OnScan?.Invoke(frame with { TimestampMs = Environment.TickCount64 });

            try
            {
                await Task.Delay(ScanPeriodMs, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        OnStateChanged?.Invoke(SensorState.Disconnected);
    }

    private ScanFrame BuildFrame(long timestampMs, PitchScenario? scenario, double elapsedMsInScenario)
    {
        (double X, double Y)? ballCenter = scenario?.PositionAt(elapsedMsInScenario);
        var ballRadiusMm = (scenario?.BallDiameterMm ?? 0.0) / 2.0;

        var points = new List<ScanPoint>(_stepCount);
        for (var i = 0; i < _stepCount; i++)
        {
            var angleDeg = _angleMinDeg + (i * _angleStepDeg);
            var (distanceMm, intensity) = SampleBeam(angleDeg, ballCenter, ballRadiusMm);
            points.Add(new ScanPoint(angleDeg, distanceMm, intensity));
        }

        return new ScanFrame(timestampMs, points);
    }

    private (double DistanceMm, byte Intensity) SampleBeam(double angleDeg, (double X, double Y)? ballCenter, double ballRadiusMm)
    {
        if (ballCenter is { } center)
        {
            var hitDistanceMm = RayCircleNearestIntersectionMm(angleDeg, center.X, center.Y, ballRadiusMm);
            if (hitDistanceMm is { } d && d < _backgroundDistanceMm)
            {
                return (d, BallIntensity);
            }
        }

        return (_backgroundDistanceMm, BackgroundIntensity);
    }

    /// <summary>
    /// Nearest positive intersection distance (mm) of the ray from the origin at
    /// <paramref name="angleDeg"/> with a circle of radius <paramref name="radiusMm"/>
    /// centered at (<paramref name="centerXMm"/>, <paramref name="centerYMm"/>), or null if
    /// the ray misses the circle entirely (or the circle lies entirely behind the sensor).
    /// </summary>
    private static double? RayCircleNearestIntersectionMm(double angleDeg, double centerXMm, double centerYMm, double radiusMm)
    {
        var angleRad = angleDeg * Math.PI / 180.0;
        var dirX = Math.Cos(angleRad);
        var dirY = Math.Sin(angleRad);

        var projection = (dirX * centerXMm) + (dirY * centerYMm); // ray-direction . center
        var centerDistanceSq = (centerXMm * centerXMm) + (centerYMm * centerYMm);
        var discriminant = (projection * projection) - (centerDistanceSq - (radiusMm * radiusMm));

        if (discriminant < 0)
        {
            return null;
        }

        var sqrtDiscriminant = Math.Sqrt(discriminant);
        var tNear = projection - sqrtDiscriminant;
        if (tNear > 0)
        {
            return tNear;
        }

        var tFar = projection + sqrtDiscriminant;
        return tFar > 0 ? tFar : null;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
