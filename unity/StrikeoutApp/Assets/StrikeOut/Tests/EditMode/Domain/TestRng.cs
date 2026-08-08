using StrikeOut.Core;

namespace StrikeOut.Tests.EditMode.Domain
{
    /// <summary>テスト用の決定的 IRng (シード固定で同一列を再現する)。</summary>
    internal sealed class SeededRng : IRng
    {
        private readonly System.Random _random;

        public SeededRng(int seed)
        {
            _random = new System.Random(seed);
        }

        public int Next(int maxExclusive) => _random.Next(maxExclusive);

        public float Value() => (float)_random.NextDouble();
    }
}
