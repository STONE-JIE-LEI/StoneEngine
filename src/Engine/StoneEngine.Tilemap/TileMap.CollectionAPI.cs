using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.Tilemap
{
    /// <summary>
    /// <b>TileMap 的集合访问分类</b>（partial）：图层与瓦片集的读取。
    /// <para>
    /// 2026-12-01 起不再提供 <c>TilemapAPI</c> 静态类 —— 集合 API 归位到类型自身，
    /// 用 partial 文件分分类组织。
    /// </para>
    /// <para>
    /// <c>TileMap.Layers</c> / <c>TileMap.Tilesets</c> 保持 <c>internal</c>：
    /// 直接暴露 <c>Collection&lt;T&gt;</c> 会绕过 GID ↔ 瓦片集绑定、碰撞层掩码同步与分块索引维护。
    /// 增删图层走 <see cref="AddLayer"/> / <see cref="RemoveLayer"/> / <see cref="MoveLayer"/>。
    /// </para>
    /// </summary>
    public sealed partial class TileMap
    {
        // ══════════════════════ 图层（只读快照 + 计数）══════════════════════

        /// <summary>全部瓦片图层（<b>快照</b>，顺序即渲染与碰撞判定顺序）。</summary>
        public IReadOnlyList<TileLayer> GetLayers() => Layers.ToArray();

        /// <summary>图层数量。</summary>
        public int LayerCount => Layers.Count;

        // ══════════════════════ 瓦片集（只读快照 + 计数）══════════════════════

        /// <summary>全部瓦片集（<b>快照</b>）。</summary>
        public IReadOnlyList<Tileset> GetTilesets() => Tilesets.ToArray();

        /// <summary>瓦片集数量。</summary>
        public int TilesetCount => Tilesets.Count;

        /// <summary>按下标取瓦片集（越界返回 null）。</summary>
        public Tileset? GetTilesetAt(int index)
        {
            if (index < 0 || index >= Tilesets.Count) return null;
            return Tilesets[index];
        }
    }
}
