#nullable enable
// MonotonicClock の性質テスト。
// 絶対値は環境依存 (OS 起動後ms) のため、時間軸の性質 (非負・単調非減少) のみを検証する。

using NUnit.Framework;
using StrikeOut.Net;

namespace StrikeOut.Tests.Net
{
    public class MonotonicClockTests
    {
        [Test]
        public void NowMs_IsPositive()
        {
            var clock = new MonotonicClock();

            Assert.That(clock.NowMs, Is.GreaterThan(0L), "OS 起動直後より後に実行されるため正の値のはず");
        }

        [Test]
        public void NowMs_IsMonotonicNonDecreasing()
        {
            var clock = new MonotonicClock();

            var prev = clock.NowMs;
            for (var i = 0; i < 10_000; i++)
            {
                var now = clock.NowMs;
                Assert.That(now, Is.GreaterThanOrEqualTo(prev), "単調時計は巻き戻ってはならない");
                prev = now;
            }
        }
    }
}
