using Microsoft.Xna.Framework;

namespace StoneEngine.Tilemap
{
    /// <summary>
    /// <b>无瓦片集时的占位色板</b>：GID → 固定单色。
    /// <para>
    /// 用途：新建的 <see cref="TileMap"/> 还没配 <c>.sepa</c> 图集时，<see cref="TileMapRenderer"/> 仍然能按 GID
    /// 画出单色块 —— 否则画笔写进去的 GID 没有任何可见反馈，用户会以为"画不上/编辑器坏了"。
    /// </para>
    /// <para>
    /// ★ 颜色只由 <b>GID</b> 决定（不是随机/按格），所以：
    /// <list type="bullet">
    /// <item>同一张图每次打开颜色稳定，便于靠颜色辨认不同 GID；</item>
    /// <item>编辑器调色板与运行时渲染共用本表 ⇒ 面板上选中的色块和画出来的颜色一致；</item>
    /// <item>GID 超过色板长度时循环复用（仍能区分相邻 GID 的差异）。</item>
    /// </list>
    /// </para>
    /// </summary>
    public static class TileFallbackPalette
    {
        /// <summary>占位色数量（同时是"无图集时调色板可选的占位 GID 数"）。</summary>
        public const int ColorCount = 8;

        /// <summary>占位色表（按 GID 1..8 顺序；与深色视口背景对比度足够）。</summary>
        private static readonly Color[] Colors =
        {
            new(214, 74, 74),    // 1 红
            new(224, 146, 56),   // 2 橙
            new(214, 196, 72),   // 3 黄
            new(92, 186, 104),   // 4 绿
            new(74, 184, 196),   // 5 青
            new(88, 130, 214),   // 6 蓝
            new(154, 108, 208),  // 7 紫
            new(164, 168, 178),  // 8 灰
        };

        /// <summary>
        /// GID → 占位色（GID ≤ 0 返回中性灰）。
        /// <para>
        /// <paramref name="custom"/> 是编辑器里由用户调色盘新建的颜色列表：索引 i 对应
        /// <c>GID = ColorCount + 1 + i</c>（即自定义色从 GID 9 开始）。命中时优先返回自定义色；
        /// 否则回退到固定 8 色循环。这样"面板选的颜色"和"渲染出来的颜色"永远是同一个函数。
        /// </para>
        /// </summary>
        /// <param name="gid">全局瓦片 ID（从 1 开始）。</param>
        /// <param name="custom">可选：自定义色表（GID 9 起）。</param>
        public static Color ForGid(int gid, System.Collections.Generic.IReadOnlyList<Color>? custom = null)
        {
            if (gid <= 0) return new Color(120, 120, 128);
            int customIndex = gid - ColorCount - 1;
            if (custom != null && customIndex >= 0 && customIndex < custom.Count)
                return custom[customIndex];
            return Colors[(gid - 1) % Colors.Length];
        }
    }
}
