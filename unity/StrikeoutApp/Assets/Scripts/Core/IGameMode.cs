using Strikeout.Networking;

namespace Strikeout.Core
{
    /// <summary>
    /// Contract every one of the five game modes (docs/05_game_design.md 5.5) implements.
    /// FIXED BY TASK CONTRACT: signatures must not change, since all mode implementations
    /// (written by other parallel agents) depend on this exact shape.
    ///
    /// <paramref name="hit"/> in <see cref="OnHit"/> mirrors the canonical <c>/hit</c> OSC payload
    /// (docs/10_canonical_decisions.md 10.1) via <see cref="Strikeout.Networking.HitEventDto"/>;
    /// <c>cell</c> is the sensor-service-resolved cell id (0-8 for 3x3, 0-24 for 5x5, -1 = outside
    /// the active grid). Modes must not attempt to re-derive <c>cell</c> from (u,v) themselves
    /// (docs/05_game_design.md 5.2.4: cell resolution is owned by the sensor service).
    /// </summary>
    public interface IGameMode
    {
        /// <summary>Stable identifier used for registration/lookup (e.g. "basic", "difficulty", ...).</summary>
        string Key { get; }

        /// <summary>Called once when the mode becomes active (state machine enters Playing).</summary>
        void OnEnter();

        /// <summary>Called for every accepted hit while this mode is active.</summary>
        void OnHit(HitEventDto hit, int cell);

        /// <summary>Called every frame while this mode is active (Unity Update-style delta time in seconds).</summary>
        void OnTick(float deltaTime);

        /// <summary>Called once when the mode is deactivated (completion, abort, or retire timeout).</summary>
        void OnExit();

        /// <summary>True once the mode's win/end condition is satisfied; ModeManager transitions to Result.</summary>
        bool IsComplete { get; }
    }
}
