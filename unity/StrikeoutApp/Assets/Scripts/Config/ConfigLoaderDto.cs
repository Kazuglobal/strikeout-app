// Unity側の独立実装。SensorService側 Strikeout.Shared.Config.ConfigLoader と同じ契約
// （欠落ファイル=既定値、破損ファイル=例外）を再現する。Application.streamingAssetsPath 配下の
// 既定JSONを読み、Application.persistentDataPath 配下に同名の上書きファイル（例: キャリブレーション
// 結果の保存）があればそちらを優先する。
//
// UnityEngine.JsonUtility は (a) double[][] のようなジャグ配列を扱えない
// （CalibrationConfigDto.Homography はジャグ配列）、(b) トップレベル配列を直接扱えない、という制約が
// あるため、依存を持たない最小限のJSONリーダー（MiniJson、本ファイル末尾）を自前実装して使う。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Strikeout.Config
{
    /// <summary>
    /// Loads the Unity-side config DTOs from StreamingAssets JSON (with an optional
    /// PersistentDataPath override), mirroring Strikeout.Shared.Config.ConfigLoader's contract:
    /// a missing file yields the type's built-in canonical defaults; a present-but-malformed file
    /// throws so misconfiguration is surfaced instead of silently falling back.
    /// </summary>
    public static class ConfigLoaderDto
    {
        public static NetworkConfigDto LoadNetworkConfig(string streamingAssetsJsonPath) =>
            Load(streamingAssetsJsonPath, ParseNetworkConfig, () => new NetworkConfigDto());

        public static ModesConfigDto LoadModesConfig(string streamingAssetsJsonPath) =>
            Load(streamingAssetsJsonPath, ParseModesConfig, () => new ModesConfigDto());

        public static CalibrationConfigDto LoadCalibrationConfig(string streamingAssetsJsonPath) =>
            Load(streamingAssetsJsonPath, ParseCalibrationConfig, () => new CalibrationConfigDto());

        private static T Load<T>(string streamingAssetsJsonPath, Func<Dictionary<string, object>, T> parse, Func<T> makeDefault)
        {
            var effectivePath = ResolveEffectivePath(streamingAssetsJsonPath);
            if (effectivePath == null)
            {
                return makeDefault();
            }

            string json;
            try
            {
                json = File.ReadAllText(effectivePath);
            }
            catch (IOException ex)
            {
                throw new InvalidOperationException($"Failed to read config file '{effectivePath}': {ex.Message}", ex);
            }

            try
            {
                var root = MiniJson.ParseObject(json);
                return parse(root);
            }
            catch (Exception ex) when (ex is FormatException || ex is InvalidOperationException)
            {
                throw new InvalidOperationException(
                    $"Failed to parse config file '{effectivePath}' as {typeof(T).Name}: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Prefers a same-named override under Application.persistentDataPath (e.g. a calibration
        /// wizard result saved as "calibration.json") over the given StreamingAssets path; falls back
        /// to the StreamingAssets path, then to null (caller returns type defaults) if neither exists.
        /// Note: StreamingAssets is a plain folder on desktop/Editor builds (the target dev
        /// environment here); platforms that pack it into an archive (Android/WebGL) would need
        /// UnityWebRequest instead, which is out of scope for this skeleton.
        /// </summary>
        private static string ResolveEffectivePath(string streamingAssetsJsonPath)
        {
            if (string.IsNullOrWhiteSpace(streamingAssetsJsonPath))
            {
                return null;
            }

            var overridePath = Path.Combine(Application.persistentDataPath, Path.GetFileName(streamingAssetsJsonPath));
            if (File.Exists(overridePath))
            {
                return overridePath;
            }

            return File.Exists(streamingAssetsJsonPath) ? streamingAssetsJsonPath : null;
        }

        // ---- DTO-specific mapping (JSON object graph -> DTO) ----

        private static NetworkConfigDto ParseNetworkConfig(Dictionary<string, object> root)
        {
            var dto = new NetworkConfigDto();
            dto.SensorToUnity = ParseEndpoint(root, "SensorToUnity", dto.SensorToUnity);
            dto.UnityToSensor = ParseEndpoint(root, "UnityToSensor", dto.UnityToSensor);
            dto.Lidar = ParseEndpoint(root, "Lidar", dto.Lidar);
            return dto;
        }

        private static NetworkEndpointDto ParseEndpoint(Dictionary<string, object> root, string key, NetworkEndpointDto fallback)
        {
            if (!TryGetObject(root, key, out var obj))
            {
                return fallback;
            }

            return new NetworkEndpointDto
            {
                Host = GetString(obj, "Host", fallback.Host),
                Port = GetInt(obj, "Port", fallback.Port)
            };
        }

        private static ModesConfigDto ParseModesConfig(Dictionary<string, object> root)
        {
            var dto = new ModesConfigDto();
            dto.BallCount = GetInt(root, "BallCount", dto.BallCount);
            dto.HardTargetScale = GetDouble(root, "HardTargetScale", dto.HardTargetScale);
            dto.ModeSelectIdleSec = GetInt(root, "ModeSelectIdleSec", dto.ModeSelectIdleSec);
            dto.ResultIdleSec = GetInt(root, "ResultIdleSec", dto.ResultIdleSec);
            dto.PlayRetireSec = GetInt(root, "PlayRetireSec", dto.PlayRetireSec);
            dto.HeartbeatLostMs = GetInt(root, "HeartbeatLostMs", dto.HeartbeatLostMs);
            dto.MaintenanceHotkey = GetString(root, "MaintenanceHotkey", dto.MaintenanceHotkey);
            dto.RevealBackgroundKeys = GetStringArray(root, "RevealBackgroundKeys", dto.RevealBackgroundKeys);
            return dto;
        }

        private static CalibrationConfigDto ParseCalibrationConfig(Dictionary<string, object> root)
        {
            var dto = new CalibrationConfigDto();

            if (TryGetArray(root, "Homography", out var homographyRows))
            {
                dto.Homography = ParseMatrix(homographyRows);
            }

            if (TryGetArray(root, "CalibrationPoints", out var pointsArray))
            {
                dto.CalibrationPoints = ParseCalibrationPoints(pointsArray);
            }

            if (TryGetObject(root, "ActiveDisplayRect", out var rectObj))
            {
                dto.ActiveDisplayRect = new DisplayRectDto
                {
                    X = GetInt(rectObj, "X", dto.ActiveDisplayRect.X),
                    Y = GetInt(rectObj, "Y", dto.ActiveDisplayRect.Y),
                    Width = GetInt(rectObj, "Width", dto.ActiveDisplayRect.Width),
                    Height = GetInt(rectObj, "Height", dto.ActiveDisplayRect.Height)
                };
            }

            dto.Grid3x3 = ParseGridLayout(root, "Grid3x3", dto.Grid3x3);
            dto.Grid5x5 = ParseGridLayout(root, "Grid5x5", dto.Grid5x5);

            return dto;
        }

        private static GridLayoutDto ParseGridLayout(Dictionary<string, object> root, string key, GridLayoutDto fallback)
        {
            if (!TryGetObject(root, key, out var obj))
            {
                return fallback;
            }

            return new GridLayoutDto
            {
                Rows = GetInt(obj, "Rows", fallback.Rows),
                Cols = GetInt(obj, "Cols", fallback.Cols),
                MarginPx = GetInt(obj, "MarginPx", fallback.MarginPx)
            };
        }

        private static double[][] ParseMatrix(List<object> rows)
        {
            var matrix = new double[rows.Count][];
            for (var r = 0; r < rows.Count; r++)
            {
                if (rows[r] is not List<object> row)
                {
                    throw new FormatException("Homography matrix rows must be JSON arrays.");
                }

                matrix[r] = row.Select(ToDouble).ToArray();
            }

            return matrix;
        }

        private static CalibrationPointDto[] ParseCalibrationPoints(List<object> arr)
        {
            var points = new CalibrationPointDto[arr.Count];
            for (var i = 0; i < arr.Count; i++)
            {
                if (arr[i] is not Dictionary<string, object> obj)
                {
                    throw new FormatException("CalibrationPoints entries must be JSON objects.");
                }

                points[i] = new CalibrationPointDto
                {
                    WallXMm = GetDouble(obj, "WallXMm", 0.0),
                    WallYMm = GetDouble(obj, "WallYMm", 0.0),
                    Px = GetDouble(obj, "Px", 0.0),
                    Py = GetDouble(obj, "Py", 0.0)
                };
            }

            return points;
        }

        // ---- Generic JSON-object-graph accessors ----

        private static bool TryGetObject(Dictionary<string, object> root, string key, out Dictionary<string, object> value)
        {
            if (root.TryGetValue(key, out var raw) && raw is Dictionary<string, object> obj)
            {
                value = obj;
                return true;
            }

            value = null;
            return false;
        }

        private static bool TryGetArray(Dictionary<string, object> root, string key, out List<object> value)
        {
            if (root.TryGetValue(key, out var raw) && raw is List<object> arr)
            {
                value = arr;
                return true;
            }

            value = null;
            return false;
        }

        private static string GetString(Dictionary<string, object> root, string key, string fallback) =>
            root.TryGetValue(key, out var raw) && raw is string s ? s : fallback;

        private static int GetInt(Dictionary<string, object> root, string key, int fallback) =>
            root.TryGetValue(key, out var raw) ? (int)Math.Round(ToDouble(raw)) : fallback;

        private static double GetDouble(Dictionary<string, object> root, string key, double fallback) =>
            root.TryGetValue(key, out var raw) ? ToDouble(raw) : fallback;

        private static string[] GetStringArray(Dictionary<string, object> root, string key, string[] fallback)
        {
            if (!root.TryGetValue(key, out var raw) || raw is not List<object> arr)
            {
                return fallback;
            }

            return arr.Select(item => item as string ?? item?.ToString() ?? string.Empty).ToArray();
        }

        private static double ToDouble(object value) => value switch
        {
            double d => d,
            string s => double.Parse(s, CultureInfo.InvariantCulture),
            bool b => b ? 1.0 : 0.0,
            null => throw new FormatException("Expected a JSON number but found null."),
            _ => throw new FormatException($"Expected a JSON number but found '{value.GetType().Name}'.")
        };

        /// <summary>
        /// Minimal, dependency-free recursive-descent JSON reader producing a plain object graph:
        /// JSON object -&gt; Dictionary&lt;string, object&gt;, JSON array -&gt; List&lt;object&gt;,
        /// JSON number -&gt; double, JSON string -&gt; string, true/false -&gt; bool, null -&gt; null.
        /// Supports exactly the JSON subset needed by the canonical config files (objects, arrays,
        /// numbers, strings, booleans, null); it is not a general-purpose JSON library.
        /// </summary>
        private static class MiniJson
        {
            public static Dictionary<string, object> ParseObject(string json)
            {
                var index = 0;
                SkipWhitespace(json, ref index);
                var value = ParseValue(json, ref index);
                SkipWhitespace(json, ref index);

                if (value is not Dictionary<string, object> obj)
                {
                    throw new FormatException("Expected a top-level JSON object.");
                }

                return obj;
            }

            private static object ParseValue(string s, ref int i)
            {
                SkipWhitespace(s, ref i);
                if (i >= s.Length)
                {
                    throw new FormatException("Unexpected end of JSON input.");
                }

                return s[i] switch
                {
                    '{' => ParseRawObject(s, ref i),
                    '[' => ParseArray(s, ref i),
                    '"' => ParseString(s, ref i),
                    't' or 'f' => ParseBool(s, ref i),
                    'n' => ParseNull(s, ref i),
                    _ => ParseNumber(s, ref i)
                };
            }

            private static Dictionary<string, object> ParseRawObject(string s, ref int i)
            {
                Expect(s, ref i, '{');
                var obj = new Dictionary<string, object>();
                SkipWhitespace(s, ref i);

                if (Peek(s, i) == '}')
                {
                    i++;
                    return obj;
                }

                while (true)
                {
                    SkipWhitespace(s, ref i);
                    var key = ParseString(s, ref i);
                    SkipWhitespace(s, ref i);
                    Expect(s, ref i, ':');
                    var value = ParseValue(s, ref i);
                    obj[key] = value;

                    SkipWhitespace(s, ref i);
                    var next = Peek(s, i);
                    if (next == ',')
                    {
                        i++;
                        continue;
                    }

                    if (next == '}')
                    {
                        i++;
                        break;
                    }

                    throw new FormatException($"Expected ',' or '}}' at position {i} while parsing a JSON object.");
                }

                return obj;
            }

            private static List<object> ParseArray(string s, ref int i)
            {
                Expect(s, ref i, '[');
                var list = new List<object>();
                SkipWhitespace(s, ref i);

                if (Peek(s, i) == ']')
                {
                    i++;
                    return list;
                }

                while (true)
                {
                    var value = ParseValue(s, ref i);
                    list.Add(value);

                    SkipWhitespace(s, ref i);
                    var next = Peek(s, i);
                    if (next == ',')
                    {
                        i++;
                        continue;
                    }

                    if (next == ']')
                    {
                        i++;
                        break;
                    }

                    throw new FormatException($"Expected ',' or ']' at position {i} while parsing a JSON array.");
                }

                return list;
            }

            private static string ParseString(string s, ref int i)
            {
                Expect(s, ref i, '"');
                var sb = new StringBuilder();

                while (true)
                {
                    if (i >= s.Length)
                    {
                        throw new FormatException("Unterminated JSON string.");
                    }

                    var c = s[i++];
                    if (c == '"')
                    {
                        break;
                    }

                    if (c == '\\')
                    {
                        if (i >= s.Length)
                        {
                            throw new FormatException("Unterminated JSON string escape sequence.");
                        }

                        var escape = s[i++];
                        switch (escape)
                        {
                            case '"': sb.Append('"'); break;
                            case '\\': sb.Append('\\'); break;
                            case '/': sb.Append('/'); break;
                            case 'b': sb.Append('\b'); break;
                            case 'f': sb.Append('\f'); break;
                            case 'n': sb.Append('\n'); break;
                            case 'r': sb.Append('\r'); break;
                            case 't': sb.Append('\t'); break;
                            case 'u':
                                if (i + 4 > s.Length)
                                {
                                    throw new FormatException("Truncated \\u escape sequence in JSON string.");
                                }

                                var hex = s.Substring(i, 4);
                                sb.Append((char)ushort.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                                i += 4;
                                break;
                            default:
                                throw new FormatException($"Unsupported JSON escape sequence '\\{escape}'.");
                        }
                    }
                    else
                    {
                        sb.Append(c);
                    }
                }

                return sb.ToString();
            }

            private static object ParseBool(string s, ref int i)
            {
                if (Matches(s, i, "true"))
                {
                    i += 4;
                    return true;
                }

                if (Matches(s, i, "false"))
                {
                    i += 5;
                    return false;
                }

                throw new FormatException($"Invalid JSON literal at position {i}.");
            }

            private static object ParseNull(string s, ref int i)
            {
                if (Matches(s, i, "null"))
                {
                    i += 4;
                    return null;
                }

                throw new FormatException($"Invalid JSON literal at position {i}.");
            }

            private static double ParseNumber(string s, ref int i)
            {
                var start = i;
                while (i < s.Length && (char.IsDigit(s[i]) || s[i] is '-' or '+' or '.' or 'e' or 'E'))
                {
                    i++;
                }

                var token = s.Substring(start, i - start);
                if (token.Length == 0 || !double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
                {
                    throw new FormatException($"Invalid JSON number '{token}' at position {start}.");
                }

                return value;
            }

            private static bool Matches(string s, int i, string literal) =>
                i + literal.Length <= s.Length && string.CompareOrdinal(s, i, literal, 0, literal.Length) == 0;

            private static char Peek(string s, int i) => i < s.Length ? s[i] : '\0';

            private static void Expect(string s, ref int i, char c)
            {
                if (i >= s.Length || s[i] != c)
                {
                    throw new FormatException($"Expected '{c}' at position {i}.");
                }

                i++;
            }

            private static void SkipWhitespace(string s, ref int i)
            {
                while (i < s.Length && char.IsWhiteSpace(s[i]))
                {
                    i++;
                }
            }
        }
    }
}
