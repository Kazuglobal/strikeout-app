#nullable enable
using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using StrikeOut.Core;

namespace StrikeOut.Config
{
    /// <summary>
    /// UI 文言カタログ (docs/05 §5.4.6)。messages.&lt;lang&gt;.json の
    /// 「キー → { "ja": …, "en": … }」形式を読み、現在言語の文言を返す。
    /// キー欠落時はキー自身を返し、警告ログはキーごとに1回だけ出す (落とさない契約)。
    /// カタログ内容は不変。可変状態は現在言語と警告済みキー集合のみ。
    /// </summary>
    public sealed class MessageCatalog : IMessageCatalog
    {
        public const string DefaultLanguage = "ja";

        private readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> _entries;
        private readonly Action<string> _warn;
        private readonly HashSet<string> _warnedKeys = new HashSet<string>();
        private string _language;

        /// <param name="entries">キー → (言語コード → 文言)。</param>
        /// <param name="language">初期言語 ("ja"/"en" 等)。</param>
        /// <param name="warn">警告ログ出力先。null なら UnityEngine.Debug.LogWarning。</param>
        public MessageCatalog(IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> entries,
                              string language, Action<string>? warn = null)
        {
            _entries = entries ?? throw new ArgumentNullException(nameof(entries));
            if (string.IsNullOrWhiteSpace(language)) throw new ArgumentException("言語コードが空です", nameof(language));
            _language = language;
            _warn = warn ?? (m => UnityEngine.Debug.LogWarning(m));
        }

        public string Language => _language;

        public int Count => _entries.Count;

        public void SetLanguage(string lang)
        {
            if (string.IsNullOrWhiteSpace(lang)) throw new ArgumentException("言語コードが空です", nameof(lang));
            _language = lang;
        }

        /// <summary>
        /// キーの現在言語文言を返す。エントリに現在言語が無ければ ja → 任意の言語の順で代替し、
        /// キー自体が無ければキー自身を返す (いずれも警告はキーごとに1回)。
        /// </summary>
        public string Get(string key)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;
            if (_entries.TryGetValue(key, out var langs))
            {
                if (langs.TryGetValue(_language, out var text)) return text;
                if (langs.TryGetValue(DefaultLanguage, out var ja))
                {
                    WarnOnce(key, $"文言キー '{key}' に言語 '{_language}' がないため '{DefaultLanguage}' で代替します");
                    return ja;
                }
                foreach (var kv in langs)
                {
                    WarnOnce(key, $"文言キー '{key}' に言語 '{_language}'/'{DefaultLanguage}' がないため '{kv.Key}' で代替します");
                    return kv.Value;
                }
            }
            WarnOnce(key, $"文言キー '{key}' がカタログにありません。キー自身を表示します");
            return key;
        }

        private void WarnOnce(string key, string message)
        {
            if (_warnedKeys.Add(key)) _warn(message);
        }

        /// <summary>
        /// messages.&lt;lang&gt;.json のテキストからカタログを構築する。
        /// JSON 構文・形式エラーは「どのファイルか」明示の <see cref="ConfigException"/> にする。
        /// </summary>
        public static MessageCatalog FromJson(string json, string language,
                                              string fileLabel = "messages.json", Action<string>? warn = null)
        {
            if (json == null) throw new ArgumentNullException(nameof(json));
            Dictionary<string, Dictionary<string, string>>? parsed;
            try
            {
                parsed = JsonConvert.DeserializeObject<Dictionary<string, Dictionary<string, string>>>(json);
            }
            catch (JsonException ex)
            {
                throw new ConfigException(fileLabel, "(JSON構文)", ex.Message, ex);
            }
            if (parsed == null)
                throw new ConfigException(fileLabel, "(ルート)", "文言カタログが空 (null) です");

            var entries = new Dictionary<string, IReadOnlyDictionary<string, string>>(parsed.Count);
            foreach (var kv in parsed)
            {
                if (kv.Value == null || kv.Value.Count == 0)
                    throw new ConfigException(fileLabel, kv.Key, "言語→文言のオブジェクト ({\"ja\":…}) が必要です");
                entries[kv.Key] = kv.Value;
            }
            return new MessageCatalog(entries, language, warn);
        }
    }
}
