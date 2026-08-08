#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;

namespace StrikeOut.Config
{
    /// <summary>
    /// modes.yaml 専用の最小 YAML パーサ (D-2: YamlDotNet 不使用)。
    /// 対応範囲 (固定スキーマに必要な分のみ):
    ///   - 2/4 スペースインデントのブロックマップ・ブロックリスト
    ///   - インラインマップ {k: v, ...} / インラインリスト [a, b, ...]
    ///   - スカラー: 文字列 ("..." / '...' / 裸)・整数・実数・bool
    ///   - コメント行および行末コメント (# 以降。引用符内は除外)
    /// アンカー・マルチライン文字列・フロースタイルの深いネスト等の汎用 YAML は対象外。
    /// </summary>
    public sealed class MiniYamlException : Exception
    {
        public int LineNo { get; }

        public MiniYamlException(string message, int lineNo)
            : base($"MiniYaml 解析エラー (行 {lineNo}): {message}")
        {
            LineNo = lineNo;
        }
    }

    /// <summary>YAML ノード基底 (不変)。</summary>
    public abstract class YamlNode
    {
        public int LineNo { get; }

        protected YamlNode(int lineNo)
        {
            LineNo = lineNo;
        }
    }

    /// <summary>スカラー値。型変換は取得時に行い、失敗は行番号付き例外にする。</summary>
    public sealed class YamlScalar : YamlNode
    {
        /// <summary>引用符を外した後の生文字列。</summary>
        public string Raw { get; }

        /// <summary>元表記が引用符付きだったか (bool/数値と文字列の区別に使用可)。</summary>
        public bool IsQuoted { get; }

        public YamlScalar(string raw, bool isQuoted, int lineNo) : base(lineNo)
        {
            Raw = raw ?? throw new ArgumentNullException(nameof(raw));
            IsQuoted = isQuoted;
        }

        public string AsString() => Raw;

        public int AsInt() =>
            int.TryParse(Raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
                ? v
                : throw new MiniYamlException($"整数として解釈できません: '{Raw}'", LineNo);

        public double AsDouble() =>
            double.TryParse(Raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
                ? v
                : throw new MiniYamlException($"数値として解釈できません: '{Raw}'", LineNo);

        public float AsFloat() => (float)AsDouble();

        public bool AsBool() => Raw switch
        {
            "true" => true,
            "false" => false,
            _ => throw new MiniYamlException($"bool として解釈できません: '{Raw}'", LineNo),
        };
    }

    /// <summary>キー順を保持する不変マップ。</summary>
    public sealed class YamlMap : YamlNode
    {
        private readonly Dictionary<string, YamlNode> _byKey;
        private readonly List<string> _order;

        public YamlMap(List<string> order, Dictionary<string, YamlNode> byKey, int lineNo) : base(lineNo)
        {
            _order = order ?? throw new ArgumentNullException(nameof(order));
            _byKey = byKey ?? throw new ArgumentNullException(nameof(byKey));
        }

        public IReadOnlyList<string> Keys => _order;
        public int Count => _order.Count;

        public bool TryGet(string key, out YamlNode node) => _byKey.TryGetValue(key, out node!);

        public YamlNode? GetOrNull(string key) => _byKey.TryGetValue(key, out var n) ? n : null;

        public YamlNode Require(string key) =>
            _byKey.TryGetValue(key, out var n)
                ? n
                : throw new MiniYamlException($"必須キー '{key}' がありません", LineNo);
    }

    /// <summary>不変リスト。</summary>
    public sealed class YamlList : YamlNode
    {
        private readonly List<YamlNode> _items;

        public YamlList(List<YamlNode> items, int lineNo) : base(lineNo)
        {
            _items = items ?? throw new ArgumentNullException(nameof(items));
        }

        public IReadOnlyList<YamlNode> Items => _items;
        public int Count => _items.Count;
        public YamlNode this[int index] => _items[index];
    }

    /// <summary>行指向の再帰下降パーサ本体。</summary>
    public static class MiniYaml
    {
        private struct Line
        {
            public int Indent;
            public string Text;
            public int No;
        }

        /// <summary>YAML テキスト全体をパースしてルートノードを返す。空入力は空マップ。</summary>
        public static YamlNode Parse(string text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            var lines = Preprocess(text);
            if (lines.Count == 0) return new YamlMap(new List<string>(), new Dictionary<string, YamlNode>(), 0);
            var i = 0;
            var root = ParseNode(lines, ref i, lines[0].Indent);
            if (i < lines.Count) throw new MiniYamlException("トップレベルに解釈できない行があります", lines[i].No);
            return root;
        }

        // ---- 前処理 ----

        private static List<Line> Preprocess(string text)
        {
            var result = new List<Line>();
            var raw = text.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n');
            for (var n = 0; n < raw.Length; n++)
            {
                var lineNo = n + 1;
                var stripped = StripComment(raw[n]);
                if (stripped.Trim().Length == 0) continue;
                var indent = 0;
                while (indent < stripped.Length && (stripped[indent] == ' ' || stripped[indent] == '\t'))
                {
                    if (stripped[indent] == '\t')
                        throw new MiniYamlException("タブインデントは非対応です (スペースを使用してください)", lineNo);
                    indent++;
                }
                result.Add(new Line { Indent = indent, Text = stripped.Substring(indent).TrimEnd(), No = lineNo });
            }
            return result;
        }

        /// <summary>引用符外の '#' 以降を除去する。</summary>
        private static string StripComment(string s)
        {
            var inQuote = false;
            var quote = '"';
            for (var idx = 0; idx < s.Length; idx++)
            {
                var c = s[idx];
                if (inQuote)
                {
                    if (c == quote && (idx == 0 || s[idx - 1] != '\\')) inQuote = false;
                    continue;
                }
                if (c == '"' || c == '\'')
                {
                    inQuote = true;
                    quote = c;
                    continue;
                }
                if (c == '#') return s.Substring(0, idx);
            }
            return s;
        }

        // ---- ブロック構造 ----

        private static YamlNode ParseNode(List<Line> lines, ref int i, int indent)
        {
            if (lines[i].Indent != indent)
                throw new MiniYamlException("インデントが不正です", lines[i].No);
            return IsListItem(lines[i].Text)
                ? ParseList(lines, ref i, indent)
                : (YamlNode)ParseMap(lines, ref i, indent);
        }

        private static YamlMap ParseMap(List<Line> lines, ref int i, int indent)
        {
            var order = new List<string>();
            var byKey = new Dictionary<string, YamlNode>();
            var startNo = lines[i].No;
            while (i < lines.Count && lines[i].Indent >= indent)
            {
                var ln = lines[i];
                if (ln.Indent > indent)
                    throw new MiniYamlException("インデントが不正です (親キーより深い位置に孤立した行)", ln.No);
                if (IsListItem(ln.Text)) break; // 同一インデントのリスト項目 → このマップの終端 (呼出元が判断)
                var colon = FindColon(ln.Text);
                if (colon < 0) throw new MiniYamlException("『key: value』形式ではありません", ln.No);
                var key = Unquote(ln.Text.Substring(0, colon).Trim(), out _);
                var rest = ln.Text.Substring(colon + 1).Trim();
                i++;
                YamlNode value;
                if (rest.Length == 0)
                {
                    if (i < lines.Count && lines[i].Indent > indent)
                        value = ParseNode(lines, ref i, lines[i].Indent);
                    else
                        throw new MiniYamlException($"キー '{key}' に値がありません", ln.No);
                }
                else
                {
                    value = ParseInlineValue(rest, ln.No);
                }
                if (byKey.ContainsKey(key)) throw new MiniYamlException($"キー '{key}' が重複しています", ln.No);
                order.Add(key);
                byKey.Add(key, value);
            }
            return new YamlMap(order, byKey, startNo);
        }

        private static YamlList ParseList(List<Line> lines, ref int i, int indent)
        {
            var items = new List<YamlNode>();
            var startNo = lines[i].No;
            while (i < lines.Count && lines[i].Indent >= indent)
            {
                var ln = lines[i];
                if (ln.Indent > indent)
                    throw new MiniYamlException("インデントが不正です (リスト項目より深い位置に孤立した行)", ln.No);
                if (!IsListItem(ln.Text)) break;
                var afterDash = ln.Text.Length == 1 ? "" : ln.Text.Substring(1);
                var content = afterDash.TrimStart();
                if (content.Length == 0)
                {
                    i++;
                    if (i < lines.Count && lines[i].Indent > indent)
                        items.Add(ParseNode(lines, ref i, lines[i].Indent));
                    else
                        throw new MiniYamlException("リスト項目に値がありません", ln.No);
                }
                else if (FindColon(content) >= 0)
                {
                    // 「- key: value」形式: 行を子インデントのマップ先頭行として再解釈する
                    var childIndent = indent + (ln.Text.Length - content.Length);
                    lines[i] = new Line { Indent = childIndent, Text = content, No = ln.No };
                    items.Add(ParseMap(lines, ref i, childIndent));
                }
                else
                {
                    items.Add(ParseInlineValue(content, ln.No));
                    i++;
                }
            }
            return new YamlList(items, startNo);
        }

        // ---- インライン値 ----

        private static YamlNode ParseInlineValue(string s, int lineNo)
        {
            if (s.StartsWith("{", StringComparison.Ordinal)) return ParseInlineMap(s, lineNo);
            if (s.StartsWith("[", StringComparison.Ordinal)) return ParseInlineList(s, lineNo);
            var raw = Unquote(s, out var quoted);
            return new YamlScalar(raw, quoted, lineNo);
        }

        private static YamlMap ParseInlineMap(string s, int lineNo)
        {
            if (!s.EndsWith("}", StringComparison.Ordinal))
                throw new MiniYamlException("インラインマップが '}' で閉じていません", lineNo);
            var inner = s.Substring(1, s.Length - 2).Trim();
            var order = new List<string>();
            var byKey = new Dictionary<string, YamlNode>();
            if (inner.Length > 0)
            {
                foreach (var part in SplitTopLevel(inner, ','))
                {
                    var p = part.Trim();
                    var colon = FindColon(p);
                    if (colon < 0) throw new MiniYamlException($"インラインマップ要素が『k: v』形式ではありません: '{p}'", lineNo);
                    var key = Unquote(p.Substring(0, colon).Trim(), out _);
                    var value = ParseInlineValue(p.Substring(colon + 1).Trim(), lineNo);
                    if (byKey.ContainsKey(key)) throw new MiniYamlException($"キー '{key}' が重複しています", lineNo);
                    order.Add(key);
                    byKey.Add(key, value);
                }
            }
            return new YamlMap(order, byKey, lineNo);
        }

        private static YamlList ParseInlineList(string s, int lineNo)
        {
            if (!s.EndsWith("]", StringComparison.Ordinal))
                throw new MiniYamlException("インラインリストが ']' で閉じていません", lineNo);
            var inner = s.Substring(1, s.Length - 2).Trim();
            var items = new List<YamlNode>();
            if (inner.Length > 0)
            {
                foreach (var part in SplitTopLevel(inner, ','))
                    items.Add(ParseInlineValue(part.Trim(), lineNo));
            }
            return new YamlList(items, lineNo);
        }

        // ---- 字句ユーティリティ ----

        private static bool IsListItem(string text) =>
            text == "-" || text.StartsWith("- ", StringComparison.Ordinal);

        /// <summary>引用符・ブレース外の『: 』(または行末コロン) の位置。無ければ -1。</summary>
        private static int FindColon(string s)
        {
            var inQuote = false;
            var quote = '"';
            var depth = 0;
            for (var idx = 0; idx < s.Length; idx++)
            {
                var c = s[idx];
                if (inQuote)
                {
                    if (c == quote && (idx == 0 || s[idx - 1] != '\\')) inQuote = false;
                    continue;
                }
                if (c == '"' || c == '\'') { inQuote = true; quote = c; continue; }
                if (c == '{' || c == '[') depth++;
                else if (c == '}' || c == ']') depth--;
                else if (c == ':' && depth == 0 && (idx == s.Length - 1 || s[idx + 1] == ' ')) return idx;
            }
            return -1;
        }

        private static List<string> SplitTopLevel(string s, char sep)
        {
            var parts = new List<string>();
            var inQuote = false;
            var quote = '"';
            var depth = 0;
            var start = 0;
            for (var idx = 0; idx < s.Length; idx++)
            {
                var c = s[idx];
                if (inQuote)
                {
                    if (c == quote && (idx == 0 || s[idx - 1] != '\\')) inQuote = false;
                    continue;
                }
                if (c == '"' || c == '\'') { inQuote = true; quote = c; continue; }
                if (c == '{' || c == '[') depth++;
                else if (c == '}' || c == ']') depth--;
                else if (c == sep && depth == 0)
                {
                    parts.Add(s.Substring(start, idx - start));
                    start = idx + 1;
                }
            }
            parts.Add(s.Substring(start));
            return parts;
        }

        private static string Unquote(string s, out bool quoted)
        {
            quoted = false;
            if (s.Length >= 2 && (s[0] == '"' || s[0] == '\'') && s[s.Length - 1] == s[0])
            {
                quoted = true;
                var inner = s.Substring(1, s.Length - 2);
                return s[0] == '"'
                    ? inner.Replace("\\\"", "\"").Replace("\\\\", "\\")
                    : inner.Replace("''", "'");
            }
            return s;
        }
    }
}
