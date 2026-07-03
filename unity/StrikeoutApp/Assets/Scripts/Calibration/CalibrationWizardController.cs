using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using Strikeout.Config;
using Strikeout.Networking;

namespace Strikeout.Calibration
{
    /// <summary>
    /// Drives the on-screen staff calibration wizard (docs/10_canonical_decisions.md 10.4:
    /// maintenance hotkey Ctrl+Shift+S; docs/04_software_architecture.md D5: app-side calibration
    /// with 4+ point homography):
    ///
    /// 1. Shows reference markers one at a time, each paired with a known wall-mm coordinate
    ///    (physical marker layout supplied by the caller/config, not hardcoded here).
    /// 2. Once the operator confirms the marker's observed projected-pixel position, records the
    ///    (wallXMm, wallYMm, px, py) correspondence.
    /// 3. After all markers are confirmed, estimates the homography via
    ///    <see cref="HomographyEstimatorUnity"/>, writes the result into a
    ///    <see cref="CalibrationConfigDto"/>, persists it to
    ///    <c>{Application.persistentDataPath}/calibration.json</c>, and notifies SensorService over
    ///    the B-&gt;A OSC control channel (`/calib/set`, 127.0.0.1:9101 per network.json,
    ///    docs/10_canonical_decisions.md 10.1) with the whole config serialized as a single JSON
    ///    string argument (explicitly allowed as a simple implementation by the task contract).
    ///
    /// DEPENDENCY ASSUMPTION: Strikeout.Config.CalibrationConfigDto mirrors
    /// Strikeout.Shared.Config.CalibrationConfig's shape (Homography: double[][],
    /// CalibrationPoints: CalibrationPointDto[] with WallXMm/WallYMm/Px/Py, ActiveDisplayRect:
    /// DisplayRectDto with X/Y/Width/Height, Grid3x3/Grid5x5: GridLayoutDto with Rows/Cols/MarginPx).
    /// JSON is hand-serialized below (rather than relying on UnityEngine.JsonUtility) so persistence
    /// does not depend on whether the DTOs use public fields or properties.
    /// Strikeout.Networking.OscCommandSender is assumed to expose an instance method
    /// <c>void Send(string address, params object[] args)</c> for the B-&gt;A control channel.
    /// </summary>
    public sealed class CalibrationWizardController : MonoBehaviour
    {
        public enum WizardState
        {
            Idle,
            AwaitingMarkerConfirmation,
            Completed,
            Failed
        }

        /// <summary>One calibration marker: a known wall-mm position and the pixel position the
        /// operator confirms once the marker is aligned/observed on the projected surface.</summary>
        public sealed class MarkerStep
        {
            public double WallXMm { get; }
            public double WallYMm { get; }
            public Vector2 ConfirmedPx { get; internal set; }
            public bool Confirmed { get; internal set; }

            public MarkerStep(double wallXMm, double wallYMm)
            {
                WallXMm = wallXMm;
                WallYMm = wallYMm;
            }
        }

        private const string CalibrationFileName = "calibration.json";
        private const string CalibSetOscAddress = "/calib/set";

        [SerializeField]
        [Tooltip("Sends OSC commands to SensorService on the B->A control channel (127.0.0.1:9101).")]
        private OscCommandSender _oscCommandSender;

        private readonly List<MarkerStep> _steps = new();
        private CalibrationConfigDto _baseConfig = new CalibrationConfigDto();

        public WizardState State { get; private set; } = WizardState.Idle;
        public int CurrentStepIndex { get; private set; }
        public IReadOnlyList<MarkerStep> Steps => _steps;
        public string LastError { get; private set; }

        /// <summary>Raised each time a new marker should be displayed (step index, marker data).</summary>
        public event Action<int, MarkerStep> MarkerShown;

        /// <summary>Raised once calibration succeeds, with the freshly built config.</summary>
        public event Action<CalibrationConfigDto> Completed;

        /// <summary>Raised if estimation fails (degenerate/insufficient points).</summary>
        public event Action<string> Failed;

        /// <summary>
        /// Starts a new wizard run against a known physical marker layout (wall-mm positions, at
        /// least 4) and the calibration config whose display-rect/grid fields should be preserved
        /// through the round-trip.
        /// </summary>
        public void BeginWizard(IReadOnlyList<(double wallXMm, double wallYMm)> knownWallMarkers, CalibrationConfigDto baseConfig)
        {
            if (knownWallMarkers == null)
            {
                throw new ArgumentNullException(nameof(knownWallMarkers));
            }

            if (knownWallMarkers.Count < 4)
            {
                throw new ArgumentException("Calibration requires at least 4 known wall markers.", nameof(knownWallMarkers));
            }

            _baseConfig = baseConfig ?? new CalibrationConfigDto();
            _steps.Clear();
            foreach (var (wallXMm, wallYMm) in knownWallMarkers)
            {
                _steps.Add(new MarkerStep(wallXMm, wallYMm));
            }

            CurrentStepIndex = 0;
            LastError = null;
            State = WizardState.AwaitingMarkerConfirmation;
            ShowCurrentMarker();
        }

        private void ShowCurrentMarker()
        {
            if (CurrentStepIndex >= _steps.Count)
            {
                FinishAndEstimate();
                return;
            }

            MarkerShown?.Invoke(CurrentStepIndex, _steps[CurrentStepIndex]);
        }

        /// <summary>
        /// Called by the wizard UI once the operator has aligned/confirmed the current marker at
        /// <paramref name="observedPx"/> (e.g. from a `/calib/hit` echo relayed by SensorService, or
        /// manual pointer placement), and advances to the next marker (or finishes).
        /// </summary>
        public void ConfirmCurrentMarker(Vector2 observedPx)
        {
            if (State != WizardState.AwaitingMarkerConfirmation || CurrentStepIndex >= _steps.Count)
            {
                return;
            }

            var step = _steps[CurrentStepIndex];
            step.ConfirmedPx = observedPx;
            step.Confirmed = true;

            CurrentStepIndex++;
            ShowCurrentMarker();
        }

        /// <summary>Aborts the in-progress wizard without writing any calibration state.</summary>
        public void Cancel()
        {
            State = WizardState.Idle;
            _steps.Clear();
            CurrentStepIndex = 0;
        }

        private void FinishAndEstimate()
        {
            try
            {
                var correspondences = new List<(double wallXMm, double wallYMm, double px, double py)>(_steps.Count);
                foreach (var step in _steps)
                {
                    correspondences.Add((step.WallXMm, step.WallYMm, step.ConfirmedPx.x, step.ConfirmedPx.y));
                }

                var homography = HomographyEstimatorUnity.Estimate(correspondences);
                var config = BuildCalibrationConfig(homography, correspondences);

                SaveToPersistentData(config);
                SendCalibSetCommand(config);

                State = WizardState.Completed;
                Completed?.Invoke(config);
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentException)
            {
                LastError = ex.Message;
                State = WizardState.Failed;
                Failed?.Invoke(LastError);
            }
        }

        private CalibrationConfigDto BuildCalibrationConfig(
            HomographyEstimatorUnity homography,
            IReadOnlyList<(double wallXMm, double wallYMm, double px, double py)> correspondences)
        {
            var points = new CalibrationPointDto[correspondences.Count];
            for (var i = 0; i < correspondences.Count; i++)
            {
                var (wallXMm, wallYMm, px, py) = correspondences[i];
                points[i] = new CalibrationPointDto
                {
                    WallXMm = wallXMm,
                    WallYMm = wallYMm,
                    Px = px,
                    Py = py
                };
            }

            return new CalibrationConfigDto
            {
                Homography = homography.ToRowMajor(),
                CalibrationPoints = points,
                ActiveDisplayRect = _baseConfig.ActiveDisplayRect,
                Grid3x3 = _baseConfig.Grid3x3,
                Grid5x5 = _baseConfig.Grid5x5
            };
        }

        private static void SaveToPersistentData(CalibrationConfigDto config)
        {
            var json = ToJson(config);
            var path = Path.Combine(Application.persistentDataPath, CalibrationFileName);
            File.WriteAllText(path, json);
        }

        private void SendCalibSetCommand(CalibrationConfigDto config)
        {
            if (_oscCommandSender == null)
            {
                Debug.LogWarning("CalibrationWizardController: no OscCommandSender assigned; skipping /calib/set send.");
                return;
            }

            // Simple payload: the whole calibration state as a single JSON string OSC argument
            // (B->A control channel, docs/10_canonical_decisions.md 10.1: 127.0.0.1:9101).
            var json = ToJson(config);
            _oscCommandSender.Send(CalibSetOscAddress, json);
        }

        /// <summary>
        /// Minimal hand-rolled JSON writer for <see cref="CalibrationConfigDto"/>. Avoids relying on
        /// UnityEngine.JsonUtility (which only serializes public fields, not properties) so this
        /// works regardless of how the Config DTO project chose to declare its members. Produces
        /// PascalCase keys compatible with System.Text.Json's PropertyNameCaseInsensitive reader
        /// used by Strikeout.Shared.Config.ConfigLoader.
        /// </summary>
        private static string ToJson(CalibrationConfigDto config)
        {
            var sb = new StringBuilder();
            sb.Append('{');

            sb.Append("\"Homography\":");
            AppendMatrix(sb, config.Homography);
            sb.Append(',');

            sb.Append("\"CalibrationPoints\":[");
            for (var i = 0; i < config.CalibrationPoints.Length; i++)
            {
                if (i > 0) sb.Append(',');
                var p = config.CalibrationPoints[i];
                sb.Append('{');
                AppendNumberField(sb, "WallXMm", p.WallXMm, first: true);
                AppendNumberField(sb, "WallYMm", p.WallYMm, first: false);
                AppendNumberField(sb, "Px", p.Px, first: false);
                AppendNumberField(sb, "Py", p.Py, first: false);
                sb.Append('}');
            }
            sb.Append("],");

            sb.Append("\"ActiveDisplayRect\":");
            AppendDisplayRect(sb, config.ActiveDisplayRect);
            sb.Append(',');

            sb.Append("\"Grid3x3\":");
            AppendGridLayout(sb, config.Grid3x3);
            sb.Append(',');

            sb.Append("\"Grid5x5\":");
            AppendGridLayout(sb, config.Grid5x5);

            sb.Append('}');
            return sb.ToString();
        }

        private static void AppendMatrix(StringBuilder sb, double[][] matrix)
        {
            sb.Append('[');
            for (var r = 0; r < matrix.Length; r++)
            {
                if (r > 0) sb.Append(',');
                sb.Append('[');
                var row = matrix[r];
                for (var c = 0; c < row.Length; c++)
                {
                    if (c > 0) sb.Append(',');
                    sb.Append(row[c].ToString(CultureInfo.InvariantCulture));
                }
                sb.Append(']');
            }
            sb.Append(']');
        }

        private static void AppendDisplayRect(StringBuilder sb, DisplayRectDto rect)
        {
            sb.Append('{');
            AppendNumberField(sb, "X", rect.X, first: true);
            AppendNumberField(sb, "Y", rect.Y, first: false);
            AppendNumberField(sb, "Width", rect.Width, first: false);
            AppendNumberField(sb, "Height", rect.Height, first: false);
            sb.Append('}');
        }

        private static void AppendGridLayout(StringBuilder sb, GridLayoutDto layout)
        {
            sb.Append('{');
            AppendNumberField(sb, "Rows", layout.Rows, first: true);
            AppendNumberField(sb, "Cols", layout.Cols, first: false);
            AppendNumberField(sb, "MarginPx", layout.MarginPx, first: false);
            sb.Append('}');
        }

        private static void AppendNumberField(StringBuilder sb, string name, double value, bool first)
        {
            if (!first) sb.Append(',');
            sb.Append('"').Append(name).Append("\":").Append(value.ToString(CultureInfo.InvariantCulture));
        }

        private static void AppendNumberField(StringBuilder sb, string name, int value, bool first)
        {
            if (!first) sb.Append(',');
            sb.Append('"').Append(name).Append("\":").Append(value.ToString(CultureInfo.InvariantCulture));
        }
    }
}
