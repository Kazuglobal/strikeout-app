namespace Strikeout.SensorService.Model;

/// <summary>
/// A clustered candidate accepted as a hit, expressed in wall-plane millimeter
/// coordinates, prior to homography projection and OSC emission as a <see cref="Strikeout.Shared.HitEvent"/>.
/// </summary>
/// <param name="WallXMm">Wall-plane X in millimeters.</param>
/// <param name="WallYMm">Wall-plane Y in millimeters.</param>
/// <param name="ClusterSize">Number of scan points composing the source cluster.</param>
/// <param name="Confidence">Composite hit confidence in [0.0, 1.0].</param>
/// <param name="TimestampMs">Detection time as OS-uptime milliseconds (Environment.TickCount64).</param>
public readonly record struct Detection(
    double WallXMm,
    double WallYMm,
    int ClusterSize,
    float Confidence,
    long TimestampMs);
