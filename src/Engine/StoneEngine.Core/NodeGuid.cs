using System;
using System.Text;

namespace StoneEngine.Core
{
    /// <summary>
    /// 骨架节点的<b>稳定身份</b>工具：由「作用域 + 键」确定性地派生 Guid。
    /// <para>
    /// <b>为什么需要它</b>：<see cref="StoneEngine.Nodes.Node.Guid"/> 默认是 <c>Guid.NewGuid()</c>，
    /// 每次构造都不同。而存档是按 Guid 把实体与「场景代码建好的骨架」对齐的 ——
    /// 若骨架节点的 Guid 每次进程启动都变，存档里的实体就找不到对应骨架，
    /// 会被当作"存档中新出现的节点"重新建一份游离副本，表现为：
    /// <i>读档后玩家/相机没回到存档位置，但走文件通道的地图数据却正常</i>。
    /// </para>
    /// <para>
    /// <b>用法</b>：场景为需要跨进程保持身份的骨架节点分配稳定 Guid：
    /// <code>
    /// var player = new Node(NodeGuid.From("MyScene", "Player")) { Name = "Player" };
    /// </code>
    /// 或直接使用 <see cref="StoneEngine.Scene.SkeletonGuid"/>（自动以场景身份为作用域）。
    /// </para>
    /// <para>
    /// 实现用 FNV-1a 128（两次不同基值的 64 位哈希），<b>不依赖任何加密库</b>，
    /// 跨进程 / 跨平台 / 跨 .NET 版本结果一致。它只用于生成标识，不承担安全职责。
    /// </para>
    /// </summary>
    public static class NodeGuid
    {
        private const ulong FnvOffsetA = 0xCBF2_9CE4_8422_2325UL;
        private const ulong FnvOffsetB = 0x9E37_79B9_7F4A_7C15UL;
        private const ulong FnvPrime = 0x0000_0100_0000_01B3UL;

        /// <summary>
        /// 由「作用域 + 键」派生稳定 Guid。
        /// </summary>
        /// <param name="scope">作用域，通常用场景标识（如类型全名）。</param>
        /// <param name="key">作用域内唯一的键（如 "Player" / "TileMap"）。</param>
        /// <returns>确定性 Guid：同样的入参在任何进程/任何时间都得到同一个值。</returns>
        public static Guid From(string scope, string key)
        {
            // 用 '/' 分隔并加命名空间前缀，避免 ("a","b/c") 与 ("a/b","c") 撞车
            ReadOnlySpan<byte> data = Encoding.UTF8.GetBytes(
                string.Concat("StoneEngine.NodeGuid/", scope ?? string.Empty, "/", key ?? string.Empty));

            byte[] bytes = new byte[16];
            WriteUInt64(bytes, 0, Fnv1a64(data, FnvOffsetA));
            WriteUInt64(bytes, 8, Fnv1a64(data, FnvOffsetB ^ (ulong)data.Length));
            return new Guid(bytes);
        }

        /// <summary>FNV-1a 64 位哈希。</summary>
        private static ulong Fnv1a64(ReadOnlySpan<byte> data, ulong basis)
        {
            ulong hash = basis;
            foreach (byte b in data)
            {
                hash ^= b;
                hash *= FnvPrime;
            }
            return hash;
        }

        private static void WriteUInt64(byte[] target, int offset, ulong value)
        {
            for (int i = 0; i < 8; i++)
                target[offset + i] = (byte)(value >> (i * 8));
        }
    }
}
