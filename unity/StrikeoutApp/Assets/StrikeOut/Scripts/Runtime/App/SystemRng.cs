using System;
using StrikeOut.Core;

namespace StrikeOut.App
{
    /// <summary>
    /// 決定的な擬似乱数 (xorshift128)。UnityEngine.Random を使わないのは、
    /// シード固定で同一系列を再現でき EditMode テストと実行時で挙動が一致するため。
    /// </summary>
    public sealed class SystemRng : IRng
    {
        private uint _x, _y, _z, _w;

        public SystemRng(int seed)
        {
            // seed=0 でも全状態が 0 にならないよう定数で撹拌する。
            unchecked
            {
                uint s = (uint)seed;
                _x = s == 0 ? 0x9E3779B9u : s;
                _y = _x * 1812433253u + 1u;
                _z = _y * 1812433253u + 1u;
                _w = _z * 1812433253u + 1u;
            }
        }

        /// <summary>[0, maxExclusive) の整数。</summary>
        public int Next(int maxExclusive)
        {
            if (maxExclusive <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxExclusive), maxExclusive, "上限は正の値");
            return (int)(NextUInt() % (uint)maxExclusive);
        }

        /// <summary>[0, 1) の実数。</summary>
        public float Value()
        {
            // 上位24bit を使い [0,1) を等間隔に量子化する (float の仮数precision に合わせる)。
            return (NextUInt() >> 8) / 16777216f;
        }

        private uint NextUInt()
        {
            unchecked
            {
                uint t = _x ^ (_x << 11);
                _x = _y; _y = _z; _z = _w;
                _w = _w ^ (_w >> 19) ^ t ^ (t >> 8);
                return _w;
            }
        }
    }
}
