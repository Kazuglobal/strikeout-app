#nullable enable
using System.IO;
using NUnit.Framework;
using StrikeOut.Config;
using UnityEngine;

namespace StrikeOut.Tests.EditMode.Config
{
    /// <summary>MiniYaml パーサのテスト (modes.yaml 実物 + 構文単体)。</summary>
    [TestFixture]
    public sealed class MiniYamlTests
    {
        private static string ModesYamlPath =>
            Path.Combine(Application.streamingAssetsPath, "StrikeOut", "modes.yaml");

        // ---- modes.yaml 実物のパース ----

        [Test]
        public void Parse_実物modesYaml_5モードが読める()
        {
            var root = (YamlMap)MiniYaml.Parse(File.ReadAllText(ModesYamlPath));
            var modes = (YamlList)root.Require("modes");
            Assert.AreEqual(5, modes.Count);
        }

        [Test]
        public void Parse_実物modesYaml_モード1の各値()
        {
            var root = (YamlMap)MiniYaml.Parse(File.ReadAllText(ModesYamlPath));
            var mode1 = (YamlMap)((YamlList)root.Require("modes"))[0];
            Assert.AreEqual(1, ((YamlScalar)mode1.Require("id")).AsInt());
            Assert.AreEqual("基本モード", ((YamlScalar)mode1.Require("name")).AsString());
            Assert.AreEqual(10, ((YamlScalar)mode1.Require("throwLimit")).AsInt());
            Assert.AreEqual(1.0, ((YamlScalar)mode1.Require("targetSizePct")).AsDouble(), 1e-9);
            Assert.AreEqual("allHit", ((YamlScalar)mode1.Require("win")).AsString());
        }

        [Test]
        public void Parse_実物modesYaml_難易度インラインマップとHard070()
        {
            var root = (YamlMap)MiniYaml.Parse(File.ReadAllText(ModesYamlPath));
            var mode2 = (YamlMap)((YamlList)root.Require("modes"))[1];
            var difficulty = (YamlMap)mode2.Require("difficulty");
            var hard = (YamlMap)difficulty.Require("hard");
            Assert.AreEqual(0.70, ((YamlScalar)hard.Require("targetSizePct")).AsDouble(), 1e-9);
            var easy = (YamlMap)difficulty.Require("easy");
            Assert.AreEqual(1.30, ((YamlScalar)easy.Require("targetSizePct")).AsDouble(), 1e-9);
        }

        [Test]
        public void Parse_実物modesYaml_revealLayers5種とmultiプレイヤー()
        {
            var root = (YamlMap)MiniYaml.Parse(File.ReadAllText(ModesYamlPath));
            var mode5 = (YamlMap)((YamlList)root.Require("modes"))[4];
            Assert.AreEqual("multi", ((YamlScalar)mode5.Require("players")).AsString());
            var layers = (YamlList)mode5.Require("revealLayers");
            Assert.AreEqual(5, layers.Count);
            Assert.AreEqual("dinosaur", ((YamlScalar)layers[0]).AsString());
            Assert.AreEqual("robot", ((YamlScalar)layers[4]).AsString());
            Assert.AreEqual("reveal-default", ((YamlScalar)mode5.Require("skinId")).AsString());
        }

        // ---- 構文単体 ----

        [Test]
        public void Parse_インラインマップ()
        {
            var root = (YamlMap)MiniYaml.Parse("point: { x: 1, y: 2.5 }");
            var point = (YamlMap)root.Require("point");
            Assert.AreEqual(1, ((YamlScalar)point.Require("x")).AsInt());
            Assert.AreEqual(2.5, ((YamlScalar)point.Require("y")).AsDouble(), 1e-9);
        }

        [Test]
        public void Parse_インラインリスト()
        {
            var root = (YamlMap)MiniYaml.Parse("items: [\"a\", b, 3]");
            var items = (YamlList)root.Require("items");
            Assert.AreEqual(3, items.Count);
            Assert.AreEqual("a", ((YamlScalar)items[0]).AsString());
            Assert.IsTrue(((YamlScalar)items[0]).IsQuoted);
            Assert.AreEqual("b", ((YamlScalar)items[1]).AsString());
            Assert.AreEqual(3, ((YamlScalar)items[2]).AsInt());
        }

        [Test]
        public void Parse_コメント行と行末コメントが無視される()
        {
            var yaml = "# 先頭コメント\nkey: value   # 行末コメント\nquoted: \"a # b\"  # これはコメント\n";
            var root = (YamlMap)MiniYaml.Parse(yaml);
            Assert.AreEqual("value", ((YamlScalar)root.Require("key")).AsString());
            Assert.AreEqual("a # b", ((YamlScalar)root.Require("quoted")).AsString());
        }

        [Test]
        public void Parse_bool値()
        {
            var root = (YamlMap)MiniYaml.Parse("flag: true\nother: false");
            Assert.IsTrue(((YamlScalar)root.Require("flag")).AsBool());
            Assert.IsFalse(((YamlScalar)root.Require("other")).AsBool());
        }

        [Test]
        public void Parse_ブロックリストのスカラー項目()
        {
            var root = (YamlMap)MiniYaml.Parse("names:\n  - alpha\n  - \"beta\"");
            var names = (YamlList)root.Require("names");
            Assert.AreEqual(2, names.Count);
            Assert.AreEqual("alpha", ((YamlScalar)names[0]).AsString());
            Assert.AreEqual("beta", ((YamlScalar)names[1]).AsString());
        }

        [Test]
        public void Parse_4スペースインデントのネスト()
        {
            var yaml = "outer:\n    inner:\n        leaf: 42";
            var root = (YamlMap)MiniYaml.Parse(yaml);
            var outer = (YamlMap)root.Require("outer");
            var inner = (YamlMap)outer.Require("inner");
            Assert.AreEqual(42, ((YamlScalar)inner.Require("leaf")).AsInt());
        }

        // ---- エラー系 ----

        [Test]
        public void Parse_タブインデント_行番号付き例外()
        {
            var ex = Assert.Throws<MiniYamlException>(() => MiniYaml.Parse("key:\n\tchild: 1"));
            Assert.AreEqual(2, ex!.LineNo);
        }

        [Test]
        public void Parse_値なしキー_例外()
        {
            Assert.Throws<MiniYamlException>(() => MiniYaml.Parse("key:"));
        }

        [Test]
        public void Parse_重複キー_例外()
        {
            Assert.Throws<MiniYamlException>(() => MiniYaml.Parse("a: 1\na: 2"));
        }

        [Test]
        public void AsInt_数値でないスカラー_行番号付き例外()
        {
            var root = (YamlMap)MiniYaml.Parse("v: abc");
            var ex = Assert.Throws<MiniYamlException>(() => ((YamlScalar)root.Require("v")).AsInt());
            StringAssert.Contains("abc", ex!.Message);
        }

        [Test]
        public void Parse_空入力_空マップ()
        {
            var root = (YamlMap)MiniYaml.Parse("");
            Assert.AreEqual(0, root.Count);
        }
    }
}
