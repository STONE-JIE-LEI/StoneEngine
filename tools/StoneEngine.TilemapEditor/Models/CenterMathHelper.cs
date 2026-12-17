using System.Drawing;
using StoneEngine.Tilemap;

namespace StoneEngine.TilemapEditor.Models;

/// <summary>
/// 复刻引擎 TileMap.RecomputeCenters / GetLayerWorldOrigin 的居中数学（编辑器侧，假设 WorldPosition=0）。
/// <para>让预览渲染与引擎渲染像素级一致。</para>
/// </summary>
public static class CenterMathHelper
{
    /// <summary>
    /// 按 EditorTileMap 的 CenterReference × CenterScope 预计算每层居中偏移 + 整图居中偏移。
    /// 返回 (layerCenters[li], wholeMapCenter)。
    /// </summary>
    public static (PointF[] layerCenters, PointF wholeMapCenter) Recompute(EditorTileMap map)
    {
        int tw = Math.Max(1, map.GridWidth);
        int th = Math.Max(1, map.GridHeight);
        bool useNonEmpty = map.CenterReference == TileMapCenterReference.NonEmptyBounds;

        var layerCenters = new PointF[map.Layers.Count];
        int uMinX = int.MaxValue, uMinY = int.MaxValue, uMaxX = int.MinValue, uMaxY = int.MinValue;
        bool anyNonEmpty = false;

        for (int li = 0; li < map.Layers.Count; li++)
        {
            var layer = map.Layers[li];
            int ltw = Math.Max(1, layer.GridWidth);
            int lth = Math.Max(1, layer.GridHeight);
            float gridCx = layer.Grid.Cols * ltw / 2f;
            float gridCy = layer.Grid.Rows * lth / 2f;
            PointF center = new(gridCx, gridCy);

            if (useNonEmpty)
            {
                var (mnX, mnY, mxX, mxY) = NonEmptyTileBounds(layer);
                if (mxX >= mnX)
                {
                    center = new PointF((mnX + mxX + 1) / 2f * ltw, (mnY + mxY + 1) / 2f * lth);
                    anyNonEmpty = true;
                    if (mnX < uMinX) uMinX = mnX;
                    if (mnY < uMinY) uMinY = mnY;
                    if (mxX > uMaxX) uMaxX = mxX;
                    if (mxY > uMaxY) uMaxY = mxY;
                }
            }
            layerCenters[li] = center;
        }

        PointF wholeMapCenter = PointF.Empty;
        if (map.CenterScope == TileMapCenterScope.WholeMap)
        {
            if (useNonEmpty && anyNonEmpty)
                wholeMapCenter = new PointF((uMinX + uMaxX + 1) / 2f * tw, (uMinY + uMaxY + 1) / 2f * th);
            else
                wholeMapCenter = new PointF(0, 0);   // WholeMap + LayerGrid: 整图中心已在各层 layerCenter 中算出
        }

        return (layerCenters, wholeMapCenter);
    }

    /// <summary>
    /// 获取指定图层 (0,0) 瓦片左上角的世界坐标（= ResolvedOffset - refCenter，编辑器侧 WorldPosition=0）。
    /// </summary>
    public static PointF GetLayerOrigin(EditorLayer layer, EditorTileMap map, PointF[] layerCenters, PointF wholeMapCenter, int layerIndex)
    {
        if (layerIndex < 0 || layerIndex >= layerCenters.Length)
            return PointF.Empty;

        float offX = layer.ResolvedOffsetX;
        float offY = layer.ResolvedOffsetY;

        PointF refCenter = map.CenterScope == TileMapCenterScope.WholeMap
            ? wholeMapCenter
            : layerCenters[layerIndex];

        return new PointF(offX - refCenter.X, offY - refCenter.Y);
    }

    /// <summary>返回图层非空瓦片包围盒（瓦片坐标，含端点）。空层返回 (MaxValue..MinValue)。</summary>
    private static (int minX, int minY, int maxX, int maxY) NonEmptyTileBounds(EditorLayer layer)
    {
        int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
        var grid = layer.Grid;
        for (int y = 0; y < grid.Rows; y++)
        for (int x = 0; x < grid.Cols; x++)
        {
            if (grid[x, y] == -1) continue;
            if (x < minX) minX = x;
            if (x > maxX) maxX = x;
            if (y < minY) minY = y;
            if (y > maxY) maxY = y;
        }
        return (minX, minY, maxX, maxY);
    }
}
