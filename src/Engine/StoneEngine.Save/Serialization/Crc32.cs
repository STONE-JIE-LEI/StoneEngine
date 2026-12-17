using System;

namespace StoneEngine.Save.Serialization
{
    /// <summary>
    /// CRC-32（IEEE 802.3，反射多项式 0xEDB88320）——存档文件尾完整性校验用。
    /// <para>
    /// 与 <see cref="Crc32WriteStream"/> / <see cref="SaveFileReader"/> 共享同一实现，避免写出与校验口径分叉。
    /// </para>
    /// </summary>
    internal static class Crc32
    {
        /// <summary>初始值（未取反）。</summary>
        public const uint Initial = 0xFFFFFFFFu;

        private static readonly uint[] Table = BuildTable();

        private static uint[] BuildTable()
        {
            var table = new uint[256];
            const uint poly = 0xEDB88320u;
            for (uint i = 0; i < table.Length; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++)
                    c = (c & 1u) != 0 ? (c >> 1) ^ poly : c >> 1;
                table[i] = c;
            }
            return table;
        }

        /// <summary>增量更新（未终态）：返回新的内部状态。</summary>
        public static uint Update(uint state, ReadOnlySpan<byte> data)
        {
            for (int i = 0; i < data.Length; i++)
                state = (state >> 8) ^ Table[(state ^ data[i]) & 0xFF];
            return state;
        }

        /// <summary>终态化：对内部状态取反得到最终 CRC32。</summary>
        public static uint Finish(uint state) => ~state;

        /// <summary>一步计算（含初始/终态）。</summary>
        public static uint Compute(ReadOnlySpan<byte> data) => Finish(Update(Initial, data));
    }
}
