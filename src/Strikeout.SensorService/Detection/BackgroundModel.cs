using Strikeout.SensorService.Model;

namespace Strikeout.SensorService.Detection;

/// <summary>
/// Learns a per-angle-step background range profile from repeated no-target scans and
/// classifies each point of a later scan as foreground (candidate ball) or background.
///
/// Geometry model (docs/10_canonical_decisions.md 10.7; docs/03_sensor_design.md 3.1.1/3.3.2/3.3.3):
/// the scan plane runs parallel to the wall (a "light curtain"), so the background each beam
/// sees is the far boundary of the room, or no return at all (maximum range) -- never the wall
/// itself. A ball crossing the plane therefore returns from *much closer* than its background
/// (dr can be hundreds of millimeters to several meters), so a beam is foreground when its
/// distance drops well below its learned background -- not merely when it stays within some
/// tight band around a fixed offset. There is deliberately no upper bound on dr.
/// </summary>
public sealed class BackgroundModel
{
    /// <summary>Default per-step foreground margin, matching the canonical dr_min_mm (docs/03_sensor_design.md 3.9.2).</summary>
    public const double DefaultForegroundMarginMm = 60.0;

    /// <summary>Default number of learning scans before the background is considered established (bg_learn_scans, docs/03_sensor_design.md 3.9.2).</summary>
    public const int DefaultRequiredLearnScans = 100;

    /// <summary>Sentinel distance assigned to invalid/no-return beam samples so they can never masquerade as a nearby background.</summary>
    private const double NoReturnDistanceMm = 1_000_000.0;

    private readonly double _angleStepDeg;
    private readonly int _requiredLearnScans;
    private readonly double _foregroundMarginMm;
    private readonly int _maxSamplesPerStep;
    private readonly Dictionary<int, Queue<double>> _samplesByStep = new();
    private readonly Dictionary<int, double> _backgroundByStep = new();
    private int _framesLearned;

    /// <param name="angleStepDeg">Angular resolution between scan steps, in degrees (UST-10LX representative Delta-theta = 0.25 deg, docs/03_sensor_design.md 3.2.2).</param>
    /// <param name="requiredLearnScans">Number of <see cref="Learn"/> calls after which <see cref="IsLearned"/> becomes true.</param>
    /// <param name="foregroundMarginMm">Minimum dr (background - measured) for a point to be treated as foreground.</param>
    /// <param name="maxSamplesPerStep">Rolling window size per step; older samples are discarded so slow background drift can still be tracked (docs/03_sensor_design.md 3.8.3).</param>
    public BackgroundModel(
        double angleStepDeg = 0.25,
        int requiredLearnScans = DefaultRequiredLearnScans,
        double foregroundMarginMm = DefaultForegroundMarginMm,
        int maxSamplesPerStep = DefaultRequiredLearnScans)
    {
        if (angleStepDeg <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(angleStepDeg), "Angle step must be positive.");
        }

        if (requiredLearnScans <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(requiredLearnScans), "Required learn scans must be positive.");
        }

        if (foregroundMarginMm < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(foregroundMarginMm), "Foreground margin cannot be negative.");
        }

        if (maxSamplesPerStep <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxSamplesPerStep), "Max samples per step must be positive.");
        }

        _angleStepDeg = angleStepDeg;
        _requiredLearnScans = requiredLearnScans;
        _foregroundMarginMm = foregroundMarginMm;
        _maxSamplesPerStep = maxSamplesPerStep;
    }

    /// <summary>True once at least the configured number of scans have been accumulated via <see cref="Learn"/>.</summary>
    public bool IsLearned => _framesLearned >= _requiredLearnScans;

    /// <summary>Number of frames accumulated into the background model so far.</summary>
    public int FramesLearned => _framesLearned;

    /// <summary>Returns the learned background distance for the step nearest <paramref name="angleDeg"/>, or null if that step has never been observed.</summary>
    public double? GetBackgroundDistanceMm(double angleDeg)
    {
        return _backgroundByStep.TryGetValue(StepIndex(angleDeg), out var backgroundMm) ? backgroundMm : null;
    }

    /// <summary>
    /// Accumulates one scan's points into the per-step background history and refreshes the
    /// median background distance for every step observed. Invalid/no-return readings are
    /// folded in as a very large distance so a permanently silent beam still yields a valid
    /// (effectively infinite) background rather than corrupting the median with zero/garbage.
    /// </summary>
    public void Learn(ScanFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame.Points);

        foreach (var point in frame.Points)
        {
            var step = StepIndex(point.AngleDeg);
            var effectiveDistanceMm = EffectiveDistanceMm(point.DistanceMm);

            if (!_samplesByStep.TryGetValue(step, out var samples))
            {
                samples = new Queue<double>(_maxSamplesPerStep);
                _samplesByStep[step] = samples;
            }

            samples.Enqueue(effectiveDistanceMm);
            while (samples.Count > _maxSamplesPerStep)
            {
                samples.Dequeue();
            }

            _backgroundByStep[step] = Median(samples);
        }

        _framesLearned++;
    }

    /// <summary>
    /// Returns, for each point in <paramref name="frame"/> (same order and length), whether it
    /// is a foreground candidate: a valid return sitting significantly closer than the learned
    /// background for its angle step. Steps with no learned background yet, and points with an
    /// invalid/no-return reading, are never reported as foreground.
    /// </summary>
    public bool[] GetForegroundMask(ScanFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame.Points);

        var mask = new bool[frame.Points.Count];
        for (var i = 0; i < frame.Points.Count; i++)
        {
            var point = frame.Points[i];
            if (!_backgroundByStep.TryGetValue(StepIndex(point.AngleDeg), out var backgroundMm))
            {
                continue; // no baseline yet for this step -- cannot claim foreground
            }

            if (!IsValidReturn(point.DistanceMm))
            {
                continue; // a no-return reading is never a ball candidate
            }

            var dr = backgroundMm - point.DistanceMm;
            mask[i] = dr >= _foregroundMarginMm;
        }

        return mask;
    }

    private int StepIndex(double angleDeg) => (int)Math.Round(angleDeg / _angleStepDeg, MidpointRounding.AwayFromZero);

    private static bool IsValidReturn(double distanceMm) => distanceMm > 0 && double.IsFinite(distanceMm) && distanceMm < NoReturnDistanceMm;

    private static double EffectiveDistanceMm(double distanceMm) => IsValidReturn(distanceMm) ? distanceMm : NoReturnDistanceMm;

    private static double Median(Queue<double> samples)
    {
        var sorted = samples.OrderBy(v => v).ToArray();
        var mid = sorted.Length / 2;
        return sorted.Length % 2 == 0 ? (sorted[mid - 1] + sorted[mid]) / 2.0 : sorted[mid];
    }
}
