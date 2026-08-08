#nullable enable
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using StrikeOut.Config;
using UnityEngine;

namespace StrikeOut.Tests.EditMode.Config
{
    /// <summary>MessageCatalog の言語切替・欠落フォールバック・ログ1回契約のテスト。</summary>
    [TestFixture]
    public sealed class MessageCatalogTests
    {
        private const string SampleJson = @"{
            ""common.start"":   { ""ja"": ""ボールを投げてスタート！"", ""en"": ""Throw a ball to start!"" },
            ""common.perfect"": { ""ja"": ""パーフェクト！"", ""en"": ""PERFECT!"" },
            ""ja.only"":        { ""ja"": ""日本語のみ"" }
        }";

        private List<string> _warnings = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _warnings = new List<string>();
        }

        private MessageCatalog CreateCatalog(string lang = "ja") =>
            MessageCatalog.FromJson(SampleJson, lang, "messages.test.json", _warnings.Add);

        [Test]
        public void Get_ja言語_ja文言が返る()
        {
            var catalog = CreateCatalog("ja");
            Assert.AreEqual("ボールを投げてスタート！", catalog.Get("common.start"));
            Assert.AreEqual("ja", catalog.Language);
            Assert.AreEqual(0, _warnings.Count);
        }

        [Test]
        public void SetLanguage_enへ切替_en文言が返る()
        {
            var catalog = CreateCatalog("ja");
            catalog.SetLanguage("en");
            Assert.AreEqual("en", catalog.Language);
            Assert.AreEqual("Throw a ball to start!", catalog.Get("common.start"));
            Assert.AreEqual("PERFECT!", catalog.Get("common.perfect"));
        }

        [Test]
        public void Get_キー欠落_キー自身が返りログは1回のみ()
        {
            var catalog = CreateCatalog("ja");
            Assert.AreEqual("missing.key", catalog.Get("missing.key"));
            Assert.AreEqual("missing.key", catalog.Get("missing.key"));
            Assert.AreEqual("missing.key", catalog.Get("missing.key"));
            Assert.AreEqual(1, _warnings.Count);
            StringAssert.Contains("missing.key", _warnings[0]);
        }

        [Test]
        public void Get_言語バリアント欠落_jaへフォールバックし警告1回()
        {
            var catalog = CreateCatalog("en");
            Assert.AreEqual("日本語のみ", catalog.Get("ja.only"));
            Assert.AreEqual("日本語のみ", catalog.Get("ja.only"));
            Assert.AreEqual(1, _warnings.Count);
        }

        [Test]
        public void Get_空キー_空文字が返る()
        {
            var catalog = CreateCatalog("ja");
            Assert.AreEqual(string.Empty, catalog.Get(""));
        }

        [Test]
        public void FromJson_壊れたJSON_ファイル名入りの例外()
        {
            var ex = Assert.Throws<ConfigException>(
                () => MessageCatalog.FromJson("{ broken", "ja", "messages.ja.json", _warnings.Add));
            StringAssert.Contains("messages.ja.json", ex!.Message);
        }

        [Test]
        public void FromJson_空エントリ_キー名入りの例外()
        {
            var ex = Assert.Throws<ConfigException>(
                () => MessageCatalog.FromJson(@"{ ""empty.key"": {} }", "ja", "messages.ja.json", _warnings.Add));
            StringAssert.Contains("empty.key", ex!.Message);
        }

        [Test]
        public void 実既定カタログ_jaとenの代表キーが引ける()
        {
            var path = Path.Combine(Application.streamingAssetsPath, "StrikeOut", "messages.ja.json");
            var catalog = MessageCatalog.FromJson(File.ReadAllText(path), "ja", path, _warnings.Add);
            Assert.AreEqual("ボールを投げてスタート！", catalog.Get("common.start"));
            Assert.AreEqual("ストライクマスター", catalog.Get("result.rankS"));
            catalog.SetLanguage("en");
            Assert.AreEqual("Strike Master", catalog.Get("result.rankS"));
            Assert.AreEqual("Basic", catalog.Get("mode1.title"));
            Assert.AreEqual(0, _warnings.Count);
        }
    }
}
