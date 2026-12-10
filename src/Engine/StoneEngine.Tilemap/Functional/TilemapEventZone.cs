using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Triggers;
using StoneEngine.Tilemap.Chunking;

namespace StoneEngine.Tilemap.Functional;

/// <summary>
/// 瓦片地图事件功能组件：把含 <see cref="TileLayerMask.Event"/> 位的图层的非空瓦片
/// 生成为 <see cref="Trigger"/> 触发区（矩形/菱形，瓦片尺寸大小）。
/// <para>
/// 生成的触发器挂在 TileMap 节点的子节点上，由全局 <see cref="TriggerSystem"/> 统一调度。
/// 这些触发器节点<b>没有 RigidBody2D</b>，因此只能走「方式 3：触发器 vs 触发器（只按形状）」——
/// 目标节点需同时挂 <see cref="Trigger"/> 与 <see cref="TriggerTarget"/>，并把
/// <see cref="TriggerTarget.UseTriggerShape"/> 勾上。
/// </para>
/// <para>
/// 可配置触发器层（<see cref="TriggerLayer"/>）、目标层掩码（<see cref="TargetMask"/>）、
/// 是否一次性触发（<see cref="OneShot"/>）。
/// </para>
/// <para>
/// 典型用途：传送门、陷阱区域、剧情触发点、拾取区域等预放置事件。
/// 分块感知：分块图层按块 (cx,cy) 局部构建/销毁触发器，流式调度下只有已装载块持有触发区。
/// </para>
/// </summary>
[UniqueComponent(TargetNodeType = typeof(TileMap))]
public sealed class TileMapEventZone : TileMapComponent
{
    /// <inheritdoc/>
    public override TileLayerMask HandledMask => TileLayerMask.Event;

    /// <summary>生成的触发器自身的语义层（仅标识，不参与匹配）。默认 <see cref="TriggerLayer.Zone"/>。</summary>
    [SceneProperty]
    public TriggerLayer TriggerLayer { get; set; } = TriggerLayer.Zone;

    /// <summary>触发器接受的目标层掩码（哪些 TriggerTarget 层会被检测）。默认 <see cref="TriggerLayer.Player"/>。</summary>
    [SceneProperty]
    public TriggerLayer TargetMask { get; set; } = TriggerLayer.Player;

    /// <summary>是否只触发一次（Enter 后禁用）。默认 false。</summary>
    [SceneProperty]
    public bool OneShot { get; set; } = false;

    /// <summary>
    /// 触发器 Enter 事件回调。每个生成的触发器都会订阅此回调，
    /// 事件参数 <see cref="TileTriggerEventArgs"/> 包含触发的瓦片坐标。
    /// </summary>
    public event Action<TileTriggerEventArgs>? OnTileEnter;

    /// <summary>触发器 Stay 事件回调（每帧，目标在区域内）。</summary>
    public event Action<TileTriggerEventArgs>? OnTileStay;

    /// <summary>触发器 Exit 事件回调（目标离开区域）。</summary>
    public event Action<TileTriggerEventArgs>? OnTileExit;

    /// <inheritdoc/>
    protected override void OnApplyToLayer(int layerIndex, TileLayer layer)
    {
        BuildRange(layerIndex, layer, 0, 0, layer.Data.Width, layer.Data.Height);
    }

    /// <inheritdoc/>
    protected override void OnApplyToChunk(int layerIndex, TileLayer layer, int cx, int cy)
    {
        var grid = layer.ChunkedGrid;
        if (grid == null) return;
        int x0 = cx * grid.ChunkSize, y0 = cy * grid.ChunkSize;
        BuildRange(layerIndex, layer, x0, y0, grid.ChunkWidth(cx), grid.ChunkHeight(cy));
    }

    /// <summary>为图层指定矩形范围（瓦片坐标）生成触发区。整层与单块两条路径共用。</summary>
    private void BuildRange(int layerIndex, TileLayer layer, int x0, int y0, int width, int height)
    {
        if (TileMap == null || TileMap.Data == null || MountNode == null) return;

        int tw = TileMap.Data.TileWidth;
        int th = TileMap.Data.TileHeight;
        if (tw <= 0 || th <= 0) return;

        var parentWorld = MountNode.Transform.GetWorldPosition2D();
        int x1 = x0 + width, y1 = y0 + height;

        for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++)
        {
            int gid = layer[x, y];
            if (gid == 0) continue;

            // ★ 格中心 / 触发形状都按"格形状"生成：
            //   正交/错位 = tw×th 矩形；等距 = 菱形（多边形触发器）—— 与可见瓦片一致，不是外接矩形近似。
            var center = TileMap.GetCellCenterWorld(x, y, layerIndex);
            var localPos = center - parentWorld;

            var node = CreateChildNode($"event_{x}_{y}", localPos);
            ITriggerShape shape = TileMap.Data.Orientation == TileMapOrientation.Isometric
                ? BuildDiamondShape(TileMap, x, y, layerIndex, center)
                : new RectangleTriggerShape(Vector2.Zero, tw, th);
            var trigger = new Trigger(shape)
            {
                Layer = TriggerLayer,
                TargetMask = TargetMask,
                OneShot = OneShot,
            };

            var tileCoord = new TileCoordinate(layerIndex, x, y, gid);
            trigger.OnEnter += e => OnTileEnter?.Invoke(new TileTriggerEventArgs(e, tileCoord));
            trigger.OnStay  += e => OnTileStay?.Invoke(new TileTriggerEventArgs(e, tileCoord));
            trigger.OnExit  += e => OnTileExit?.Invoke(new TileTriggerEventArgs(e, tileCoord));

            node.Components.Add(trigger);
        }
    }

    /// <summary>
    /// 等距地图的触发形状：<b>菱形</b>（顶点 = 格形状四角 − 格形状中心，相对节点原点；
    /// 节点本身已摆在格中心）。矩形触发器在等距下会把相邻格的角也圈进来，故必须用多边形。
    /// </summary>
    /// <param name="map">实况瓦片地图。</param>
    /// <param name="x">列。</param>
    /// <param name="y">行。</param>
    /// <param name="layerIndex">图层索引。</param>
    /// <param name="centerWorld">格形状中心（世界坐标）。</param>
    private static PolygonTriggerShape BuildDiamondShape(TileMap map, int x, int y, int layerIndex,
        Vector2 centerWorld)
    {
        var quad = map.GetCellQuadWorld(x, y, layerIndex);
        var verts = new Vector2[quad.Length];
        for (int i = 0; i < quad.Length; i++) verts[i] = quad[i] - centerWorld;
        return new PolygonTriggerShape(verts, Vector2.Zero);
    }
}

/// <summary>瓦片坐标信息（图层索引 + 瓦片 X/Y + GID）。</summary>
public readonly record struct TileCoordinate(int LayerIndex, int TileX, int TileY, int Gid);

/// <summary>瓦片触发器事件参数：在原始 TriggerEventArgs 基础上附加上触发的瓦片坐标。</summary>
public sealed class TileTriggerEventArgs : EventArgs
{
    /// <summary>原始触发器事件参数（含触发器、目标节点、相位、接触点）。</summary>
    public TriggerEventArgs Original { get; }

    /// <summary>被触发的瓦片坐标信息。</summary>
    public TileCoordinate Tile { get; }

    internal TileTriggerEventArgs(TriggerEventArgs original, TileCoordinate tile)
    {
        Original = original;
        Tile = tile;
    }
}
