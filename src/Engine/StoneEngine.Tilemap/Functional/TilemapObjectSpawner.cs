using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Tilemap.Chunking;

namespace StoneEngine.Tilemap.Functional;

/// <summary>
/// 瓦片地图对象功能组件：把含 <see cref="TileLayerMask.Object"/> 位的图层的非空瓦片
/// 根据预设的 <see cref="GidToFactory"/> 映射表实例化为场景节点。
/// <para>
/// 典型用途：在编辑器中用瓦片占位标记 NPC/道具/装饰物的位置，运行时自动生成对应实体。
/// 类似 Tiled 的"对象层"，但用瓦片 GID 作为对象类型标识。
/// </para>
/// <para>
/// 用法：
/// <code>
/// var spawner = new TileMapObjectSpawner();
/// spawner.GidToFactory[10] = () => CreateChestNode();    // GID=10 的瓦片 → 生成宝箱
/// spawner.GidToFactory[11] = () => CreateNpcNode("merchant"); // GID=11 → 生成 NPC
/// tileMapNode.Components.Add(spawner);
/// </code>
/// </para>
/// <para>
/// 未在映射表中的 GID 会被跳过（不生成节点），可在 <see cref="OnUnknownGid"/> 事件中收到通知。
/// 分块感知：分块图层按块 (cx,cy) 局部生成/销毁对象（经 <see cref="TileMapComponent.RegisterChunkArtifact"/>
/// 归档，块卸载时随块销毁），流式调度下只有已装载块持有对象实例。
/// </para>
/// </summary>
[UniqueComponent(TargetNodeType = typeof(TileMap))]
public sealed class TileMapObjectSpawner : TileMapComponent
{
    /// <inheritdoc/>
    public override TileLayerMask HandledMask => TileLayerMask.Object;

    /// <summary>
    /// GID → 节点工厂映射表。键为瓦片 GID，值为创建节点的工厂函数。
    /// <para>工厂返回的节点会被放置到对应瓦片的世界位置（作为 TileMap 节点的子节点）。
    /// 工厂内可自由配置节点的组件、子节点、初始状态等。</para>
    /// </summary>
    public Dictionary<int, Func<Node>> GidToFactory { get; } = new();

    /// <summary>
    /// 遇到未在 <see cref="GidToFactory"/> 中注册的 GID 时触发。
    /// <para>可用于日志记录或动态注册工厂（在回调中往 GidToFactory 添加项后返回即可，
    /// 但本帧该瓦片已被跳过，需手动调 <see cref="TileMapComponent.Rebuild"/> 重建）。</para>
    /// </summary>
    public event Action<(int LayerIndex, int TileX, int TileY, int Gid)>? OnUnknownGid;

    /// <inheritdoc/>
    protected override void OnApplyToLayer(int layerIndex, TileLayer layer)
    {
        BuildRange(layerIndex, layer, 0, 0, layer.Data.Width, layer.Data.Height,
            registerToChunk: false);
    }

    /// <inheritdoc/>
    protected override void OnApplyToChunk(int layerIndex, TileLayer layer, int cx, int cy)
    {
        var grid = layer.ChunkedGrid;
        if (grid == null) return;
        int x0 = cx * grid.ChunkSize, y0 = cy * grid.ChunkSize;
        BuildRange(layerIndex, layer, x0, y0, grid.ChunkWidth(cx), grid.ChunkHeight(cy),
            registerToChunk: true);
    }

    /// <summary>为图层指定矩形范围（瓦片坐标）实例化对象。整层与单块两条路径共用。</summary>
    /// <param name="registerToChunk">分块路径为 true：产物经 <see cref="TileMapComponent.RegisterChunkArtifact"/>
    /// 归档到当前块（卸载随块销毁），不进整层列表（避免双重释放）。</param>
    private void BuildRange(int layerIndex, TileLayer layer, int x0, int y0, int width, int height,
        bool registerToChunk)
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

            if (!GidToFactory.TryGetValue(gid, out var factory))
            {
                OnUnknownGid?.Invoke((layerIndex, x, y, gid));
                continue;
            }

            // ★ 格中心走 TileProjection（等距 = 菱形中心，错位 = 行步进 th/2 的格矩形中心）
            var center = TileMap.GetCellCenterWorld(x, y, layerIndex);

            var objNode = factory();
            objNode.Transform.SetPosition2D(center - parentWorld);
            EnsureDerivedTag(objNode);      // 产物不入档，加载时由本组件重建
            MountNode.AddChild(objNode);

            if (registerToChunk)
                RegisterChunkArtifact(objNode);
            else
                _spawnedNodes.Add(objNode);
        }
    }

    private readonly List<Node> _spawnedNodes = new();

    /// <inheritdoc/>
    protected override void ClearArtifacts()
    {
        foreach (var n in _spawnedNodes)
        {
            ((StoneEngine.Core.IEngineDisposable)n).Dispose();
        }
        _spawnedNodes.Clear();
        base.ClearArtifacts();   // 分块注册表 + 退订块事件在基类
    }
}
