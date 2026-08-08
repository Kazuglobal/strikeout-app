using UnityEngine;

namespace Strikeout.Core
{
    /// <summary>
    /// Lifecycle state of a single target cell. Per task contract this is intentionally the
    /// simplified 3-state model (Active/Hit/Hidden); the richer 6-state model sketched in
    /// docs/05_game_design.md 5.3.2 (HIDDEN/SPAWNING/ACTIVE/HIT_ANIM/EXTINGUISHED/RESPAWNING) is a
    /// presentation-layer concern layered on top of this by mode/VFX code, not by this contract.
    /// </summary>
    public enum TargetState
    {
        /// <summary>Not part of the currently playable layout (e.g. unused cell, pre-spawn).</summary>
        Hidden,

        /// <summary>Live and accepting hits.</summary>
        Active,

        /// <summary>Already struck once (extinguished); further hits are resolved as HitDead/Debounced.</summary>
        Hit
    }

    /// <summary>
    /// Outcome of resolving a hit against a specific target's current state and its per-cell
    /// debounce window (docs/10_canonical_decisions.md 10.4: cellCooldownMs = 150ms;
    /// docs/05_game_design.md 5.2.4 resolveHit pseudocode).
    /// </summary>
    public enum HitResolution
    {
        /// <summary>First strike while Active: scores, target becomes Hit (extinguished).</summary>
        Hit,

        /// <summary>Re-hit of an already-extinguished target outside the debounce window: no score, no double count.</summary>
        HitDead,

        /// <summary>Re-hit of an already-extinguished target inside the debounce window: ignored entirely.</summary>
        Debounced
    }

    /// <summary>
    /// A single target cell belonging to a 3x3 or 5x5 <see cref="TargetGrid"/>. Cell ids are
    /// row-major (0..8 for 3x3, 0..24 for 5x5) and must match the `cell` field the sensor service
    /// resolves for the same active layout (docs/10_canonical_decisions.md 10.1; docs/05_game_design.md 5.2.4).
    /// </summary>
    public sealed class Target
    {
        /// <summary>Row-major cell id within its grid (0-based).</summary>
        public int CellId { get; }

        /// <summary>Projected-pixel rectangle this cell occupies within the active display rect.</summary>
        public RectInt CellRect { get; }

        /// <summary>
        /// Background illustration key for the 5x5 reveal mode (one of the five canonical keys:
        /// dinosaur/monster/meteor/volcano/robot, docs/10_canonical_decisions.md 10.4). Null/empty
        /// for 3x3 grids, which have no illustration reveal concept.
        /// </summary>
        public string BackgroundIllustrationKey { get; }

        public TargetState State { get; private set; }

        /// <summary>OS-uptime ms (same clock as HitEvent.t_capture_ms) of the last hit registered here.</summary>
        public long LastHitTCaptureMs { get; private set; } = long.MinValue;

        public Target(int cellId, RectInt cellRect, string backgroundIllustrationKey = null)
        {
            CellId = cellId;
            CellRect = cellRect;
            BackgroundIllustrationKey = backgroundIllustrationKey;
            State = TargetState.Active;
        }

        /// <summary>Center point of this cell in projected pixels.</summary>
        public Vector2 Center => new Vector2(
            CellRect.x + (CellRect.width * 0.5f),
            CellRect.y + (CellRect.height * 0.5f));

        /// <summary>Restores this target to a fresh Active state (new round / new mode entry).</summary>
        public void Reset()
        {
            State = TargetState.Active;
            LastHitTCaptureMs = long.MinValue;
        }

        /// <summary>Removes this target from play entirely (e.g. not used by the current mode/layout).</summary>
        public void Hide() => State = TargetState.Hidden;

        /// <summary>
        /// Applies a hit captured at <paramref name="tCaptureMs"/> (OS-uptime ms). While Active, the
        /// target is extinguished (State becomes Hit) and the result is <see cref="HitResolution.Hit"/>.
        /// While already Hit, a re-hit within <paramref name="cellDebounceMs"/> of the previous hit is
        /// <see cref="HitResolution.Debounced"/> (ignored); otherwise it is <see cref="HitResolution.HitDead"/>
        /// (no score, but not silently dropped either — callers may still play a minor dud effect).
        /// </summary>
        public HitResolution RegisterHit(long tCaptureMs, int cellDebounceMs)
        {
            if (State == TargetState.Active)
            {
                State = TargetState.Hit;
                LastHitTCaptureMs = tCaptureMs;
                return HitResolution.Hit;
            }

            if (LastHitTCaptureMs != long.MinValue && (tCaptureMs - LastHitTCaptureMs) < cellDebounceMs)
            {
                return HitResolution.Debounced;
            }

            LastHitTCaptureMs = tCaptureMs;
            return HitResolution.HitDead;
        }
    }
}
