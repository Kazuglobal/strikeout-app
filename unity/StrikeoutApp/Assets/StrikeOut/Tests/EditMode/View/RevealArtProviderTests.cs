using NUnit.Framework;
using StrikeOut.View;
using UnityEngine;

namespace StrikeOut.Tests.EditMode.View
{
    /// <summary>
    /// 手続き生成イラスト供給 (IRevealArtProvider) の検証。
    /// 生成コスト削減のため小サイズ (160×90) で検証する (供給契約はサイズ非依存)。
    /// </summary>
    [TestFixture]
    public sealed class RevealArtProviderTests
    {
        private const int W = 160;
        private const int H = 90;

        private ProceduralRevealArtProvider _provider;

        [SetUp]
        public void SetUp() => _provider = new ProceduralRevealArtProvider();

        [TearDown]
        public void TearDown() => _provider.Dispose();

        [Test]
        public void CanonicalSetIds_AreTheFiveCanonicalKeys()
        {
            // docs/05 §5.5.5: キー名は全章統一 (dino 等の略記は不可)
            CollectionAssert.AreEqual(
                new[] { "dinosaur", "monster", "meteor", "volcano", "robot" },
                ProceduralRevealArtProvider.CanonicalSetIds);
        }

        [Test]
        public void GetArt_ReturnsTextureOfRequestedSize_ForAllCanonicalSets()
        {
            foreach (var setId in ProceduralRevealArtProvider.CanonicalSetIds)
            {
                var tex = _provider.GetArt(setId, W, H);
                Assert.IsNotNull(tex, setId);
                Assert.AreEqual(W, tex.width, setId);
                Assert.AreEqual(H, tex.height, setId);
            }
        }

        [Test]
        public void GetArt_IsCached_SameInstanceForSameKey()
        {
            var a = _provider.GetArt("dinosaur", W, H);
            var b = _provider.GetArt("dinosaur", W, H);
            Assert.AreSame(a, b);
        }

        [Test]
        public void GetArt_UnknownSetId_ReturnsFallbackWithoutThrowing()
        {
            Texture2D tex = null;
            Assert.DoesNotThrow(() => tex = _provider.GetArt("unknown-set", W, H));
            Assert.IsNotNull(tex);
            Assert.DoesNotThrow(() => tex = _provider.GetArt(null, W, H));
            Assert.IsNotNull(tex);
        }

        [Test]
        public void GetArt_SetsAreVisuallyDistinct_ByCenterPixelSampling()
        {
            // 5セットの平均色が互いに一定距離以上離れていること (色調で区別可能)
            var ids = ProceduralRevealArtProvider.CanonicalSetIds;
            var means = new Color[ids.Count];
            for (var i = 0; i < ids.Count; i++)
            {
                means[i] = MeanColor(_provider.GetArt(ids[i], W, H));
            }
            for (var i = 0; i < means.Length; i++)
            {
                for (var j = i + 1; j < means.Length; j++)
                {
                    var d = Mathf.Abs(means[i].r - means[j].r)
                          + Mathf.Abs(means[i].g - means[j].g)
                          + Mathf.Abs(means[i].b - means[j].b);
                    Assert.Greater(d, 0.05f, $"{ids[i]} と {ids[j]} の色調差");
                }
            }
        }

        private static Color MeanColor(Texture2D tex)
        {
            var pixels = tex.GetPixels32();
            float r = 0f, g = 0f, b = 0f;
            foreach (var p in pixels)
            {
                r += p.r; g += p.g; b += p.b;
            }
            var n = pixels.Length * 255f;
            return new Color(r / n, g / n, b / n);
        }
    }
}
