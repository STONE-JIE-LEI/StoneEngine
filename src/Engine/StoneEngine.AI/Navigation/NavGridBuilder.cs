using System;
using Microsoft.Xna.Framework;
using StoneEngine.Tilemap;

namespace StoneEngine.AI.Navigation
{
    /// <summary>导航网格构建辅助：从瓦片地图或阻挡谓词生成 <see cref="NavGrid"/>。</summary>
    public static class NavGridBuilder
    {
        /// <summary>
        /// 从 <see cref="TileMap"/> 生成导航网格。
        /// <para>宽高取 <c>map.Data.Width/Height</c>；<c>CellSize = max(TileWidth, TileHeight)</c>（两者均非正时回退为 1）；
        /// <c>Origin = map.GetLayerWorldOriginPublic(0)</c>（即第 0 层 (0,0) 瓦片的世界坐标左上角；
        /// <b>非正交地图也沿用该图层原点</b>，此时格坐标与世界坐标的对应关系以正交约定近似，仅建议用于正交地图）；
        /// 阻挡 = <c>!map.IsWalkable(x, y)</c>（按碰撞掩码层判定，与瓦片碰撞一致）。</para>
        /// </summary>
        /// <param name="map">瓦片地图节点（须已 <c>SetData</c>）。</param>
        /// <param name="allowDiagonal">是否允许 8 邻域对角移动。</param>
        /// <param name="preventCornerCutting">是否禁止对角切角。</param>
        /// <returns>新导航网格（<see cref="NavGrid.Version"/> = 1）。</returns>
        /// <exception cref="ArgumentNullException"><paramref name="map"/> 为 null。</exception>
        /// <exception cref="InvalidOperationException">地图尚未设置数据或尺寸无效。</exception>
        public static NavGrid FromTileMap(TileMap map, bool allowDiagonal = true, bool preventCornerCutting = true)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            TileMapData? data = map.Data;
            if (data == null) throw new InvalidOperationException("TileMap 尚未设置地图数据（Data 为 null），无法生成导航网格。");
            if (data.Width <= 0 || data.Height <= 0)
                throw new InvalidOperationException($"TileMap 尺寸无效：{data.Width}x{data.Height}。");
            float cellSize = Math.Max(1, Math.Max(data.TileWidth, data.TileHeight));
            Vector2 origin = map.GetLayerWorldOriginPublic(0);
            return FromBlockedPredicate(data.Width, data.Height, cellSize, origin, (x, y) => !map.IsWalkable(x, y), allowDiagonal, preventCornerCutting);
        }

        /// <summary>
        /// 通过阻挡谓词生成导航网格：对每个格 (x, y) 调用 <paramref name="isBlocked"/>，返回 true 表示阻挡。
        /// </summary>
        /// <param name="width">宽度（格数，必须为正）。</param>
        /// <param name="height">高度（格数，必须为正）。</param>
        /// <param name="cellSize">单格边长（世界像素，必须为正的有限数）。</param>
        /// <param name="origin">格 (0, 0) 左上角的世界坐标。</param>
        /// <param name="isBlocked">阻挡谓词：(x, y) 返回 true 表示阻挡。</param>
        /// <param name="allowDiagonal">是否允许 8 邻域对角移动。</param>
        /// <param name="preventCornerCutting">是否禁止对角切角。</param>
        /// <returns>新导航网格（<see cref="NavGrid.Version"/> = 1，额外代价全为 0）。</returns>
        public static NavGrid FromBlockedPredicate(int width, int height, float cellSize, Vector2 origin,
            Func<int, int, bool> isBlocked, bool allowDiagonal = true, bool preventCornerCutting = true)
        {
            if (isBlocked == null) throw new ArgumentNullException(nameof(isBlocked));
            if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width), "宽度必须为正整数。");
            if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height), "高度必须为正整数。");
            var walkable = new bool[width * height];
            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    walkable[row + x] = !isBlocked(x, y);
                }
            }
            return new NavGrid(width, height, cellSize, origin, allowDiagonal, preventCornerCutting, walkable, new float[width * height]);
        }
    }
}