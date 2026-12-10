using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Nodes;
using StoneEngine.Tilemap.Chunking;
using System.Diagnostics;

namespace StoneEngine.Tilemap.Functional;

/// <summary>
/// 瓦片地图功能组件抽象基类：扫描 TileMap 中含 <see cref="HandledMask"/> 位的图层，为每层生成功能产物。
/// <para>
/// 挂在持有 TileMap 的同一 Node 上，进入场景时自动 Rebuild，退出时自动 Clear。
/// 核心掩码判断：<c>(layer.Mask &amp; HandledMask) != 0</c> 即生效（运行期生效掩码，
/// 可用 <see cref="TileLayer.EnableMask"/> / <see cref="TileLayer.DisableMask"/> 动态开关）。
/// </para>
/// <para>
/// 分块感知：图层为分块 <see cref="ChunkedTileGrid"/> 时，产物按块 (layer, cx, cy) 粒度构建/销毁——
/// Rebuild 只为"当前已装载块"调用 <see cref="OnApplyToChunk"/>，并订阅 TileMap 的
/// <see cref="TileMap.ChunkLoaded"/> / <see cref="TileMap.ChunkUnloaded"/> 事件做增量构建与销毁，
/// 天然适配流式（Streaming）调度的动态装载。稠密图层仍走整层 <see cref="OnApplyToLayer"/>。
/// </para>
/// <para>
/// 用户实现自定义掩码（Custom1-3）：继承本类，声明 <see cref="HandledMask"/>，
/// 实现 <see cref="OnApplyToLayer"/>（稠密）与 <see cref="OnApplyToChunk"/>（分块）。
/// </para>
/// </summary>
public abstract class TileMapComponent : Component
{
    /// <summary>本组件处理的掩码位。层 Mask 与之 AND 非 0 即受影响。</summary>
    public abstract TileLayerMask HandledMask { get; }

    /// <summary>
    /// <b>实际生效的掩码</b>（默认 = <see cref="HandledMask"/>；子类可覆写以支持"退化/宽松"策略）。
    /// 所有门控点（Rebuild / 块事件 / RebuildChunk）统一用它，避免多处各判一套。
    /// <para>
    /// ★ <b>对外公开</b>：调用方（编辑器轮廓、调试工具）需要按"与组件完全同一口径"判定
    /// "哪些层参与本功能"——例如给 TileMap 画"非碰撞层"蓝色轮廓时，排除掩码必须是本值
    /// （在外部重算这套"宽松/退化"策略必然与组件漂移）。
    /// </para>
    /// </summary>
    public virtual TileLayerMask EffectiveMask => HandledMask;

    /// <summary>该图层是否参与本组件（按 <see cref="EffectiveMask"/> 判定）。</summary>
    protected bool MatchesMask(TileLayer layer) => (layer.Mask & EffectiveMask) != 0;

    /// <summary>TileMap 节点引用（进入场景后自动发现）。</summary>
    protected TileMap? TileMap { get; private set; }

    private readonly List<Node> _artifactNodes = new();

    /// <summary>
    /// <b>已生成的【稠密图层】产物节点</b>（只读；碰撞体/交互体等的实际载体）。
    /// <para>
    /// ⚠ <b>不含分块图层产物</b>（它们按块归档在块注册表中，随块卸载销毁），而
    /// <see cref="StoneEngine.Tilemap.Chunking.TileChunkingOptions.Enabled"/> <b>默认 true</b>
    /// ⇒ 默认形态就是分块地图。依赖产物做可视化/统计（编辑器碰撞体轮廓、数量显示）的调用方
    /// 必须用 <see cref="AllArtifacts"/>，否则分块地图上恒为空
    /// ——"碰撞体轮廓不显示、检查器计数恒 0"的根因。
    /// </para>
    /// </summary>
    public IReadOnlyList<Node> Artifacts => _artifactNodes;

    /// <summary>
    /// <b>全部产物节点</b>：<see cref="Artifacts"/>（稠密）+ 分块产物注册表（按块）的并集。
    /// <para>
    /// 为什么需要：分块图层的产物按块 (layer,cx,cy) 归档、随块卸载销毁（生命周期与稠密不同），
    /// 但"要看哪些产物"的语义是<b>全量</b>——两个存储必须对外呈现为一个视图，
    /// 否则调用方极易只拿到一半（编辑器轮廓/计数就踩过这个坑）。
    /// </para>
    /// <para>惰性枚举：调用期间不要触发 Rebuild / 块装载卸载等会改动产物集合的操作。</para>
    /// </summary>
    public IEnumerable<Node> AllArtifacts
    {
        get
        {
            foreach (var n in _artifactNodes) yield return n;
            foreach (var kv in _chunkArtifacts)
            {
                foreach (var n in kv.Value) yield return n;
            }
        }
    }

    /// <summary>全部产物节点数（<see cref="AllArtifacts"/> 的计数；零分配，供编辑器逐帧显示）。</summary>
    public int AllArtifactCount
    {
        get
        {
            int count = _artifactNodes.Count;
            foreach (var kv in _chunkArtifacts) count += kv.Value.Count;
            return count;
        }
    }

    // —— 分块模式产物注册表：块坐标 → 该块的产物节点（卸载时按块销毁） ——
    private readonly Dictionary<(int Layer, int Cx, int Cy), List<Node>> _chunkArtifacts = new();

    // chunk 局部构建上下文（BuildChunkArtifacts 期间非 null，CreateChildNode/RegisterChunkArtifact 据此归档）
    private (int Layer, int Cx, int Cy)? _currentChunkKey;

    private bool _chunkEventsSubscribed;

    /// <summary>
    /// 节点进入场景时自动触发：发现 TileMap 节点并执行 Rebuild。
    /// </summary>
    protected internal override void OnEnteredSceneOwner()
    {
        TileMap = MountNode as TileMap;
        if (TileMap != null && !_dataChangesSubscribed)
        {
            // ★ 关键：本钩子可能早于地图数据/分块装载（TileMapRenderer.LoadContent 另走一条链），
            //   此时 Layers 还是空的 ⇒ 一次性 Rebuild 什么也建不出来，且之后再无重试机会。
            //   订阅数据变更做"数据到齐后重建"，这才是"加了组件毫无反应"的深层原因。
            TileMap.DataChanged += OnTileMapDataChangedForArtifacts;
            _dataChangesSubscribed = true;
        }
        Rebuild();
    }

    private bool _dataChangesSubscribed;

    private void OnTileMapDataChangedForArtifacts(object? sender, EventArgs e)
    {
        if (TileMap == null) return;
        Rebuild();
    }

    /// <summary>
    /// 重新扫描图层并构建功能产物。地图数据运行时变更后可手动调用。
    /// <para>分块图层只为当前已装载块构建产物，并挂接块加载/卸载事件做增量维护。</para>
    /// </summary>
    public void Rebuild()
    {
        ClearArtifacts();
        if (TileMap == null) return;

        bool hasChunkedLayer = false;
        int matchedLayers = 0;
        for (int i = 0; i < TileMap.Layers.Count; i++)
        {
            var layer = TileMap.Layers[i];
            // 按运行期生效掩码判定：DisableMask 关掉 HandledMask 后 Rebuild 即跳过该层
            if (!MatchesMask(layer)) continue;
            matchedLayers++;

            if (layer.ChunkedGrid is { } grid)
            {
                // 分块模式：只为已装载块构建（流式模式初始为 0 块，等 ChunkLoaded 事件增量构建）
                hasChunkedLayer = true;
                foreach (var (cx, cy) in grid.GetLoadedChunkCoords())
                    BuildChunkArtifacts(i, layer, cx, cy);
            }
            else
            {
                // 稠密模式：整层一次性构建（原有路径）
                OnApplyToLayer(i, layer);
            }
        }

        if (hasChunkedLayer)
            SubscribeChunkEvents();
    }

    /// <summary>为单个匹配图层构建功能产物（稠密图层路径，子类实现）。</summary>
    /// <param name="layerIndex">图层在 TileMap.Layers 中的索引。</param>
    /// <param name="layer">图层实例。</param>
    protected abstract void OnApplyToLayer(int layerIndex, TileLayer layer);

    /// <summary>
    /// 为单个已装载块的匹配图层构建块级产物（分块图层路径，子类实现）。
    /// <para>块范围：<c>[cx*ChunkSize, cx*ChunkSize+块宽) × [cy*ChunkSize, cy*ChunkSize+块高)</c>，
    /// 可经 <c>layer.ChunkedGrid</c> 的 <c>ChunkWidth/ChunkHeight</c> 求得（边缘块小于 ChunkSize）。
    /// 期间创建的产物节点经 <see cref="CreateChildNode"/> / <see cref="RegisterChunkArtifact"/>
    /// 自动归档到本块，卸载时自动销毁。</para>
    /// </summary>
    /// <param name="layerIndex">图层在 TileMap.Layers 中的索引。</param>
    /// <param name="layer">图层实例。</param>
    /// <param name="cx">块列坐标。</param>
    /// <param name="cy">块行坐标。</param>
    protected virtual void OnApplyToChunk(int layerIndex, TileLayer layer, int cx, int cy)
    {
        Debug.WriteLine(
            $"[TileMapComponent] {GetType().Name} 未实现 OnApplyToChunk，" +
            $"分块图层 {layerIndex} 块 ({cx},{cy}) 跳过产物构建。");
    }

    /// <summary>清除所有已生成的产物节点（含分块注册表）。Rebuild / 组件销毁时调用。</summary>
    protected virtual void ClearArtifacts()
    {
        UnsubscribeChunkEvents();
        foreach (var n in _artifactNodes)
        {
            ((StoneEngine.Core.IEngineDisposable)n).Dispose();
        }
        _artifactNodes.Clear();

        foreach (var kv in _chunkArtifacts)
        {
            foreach (var n in kv.Value)
            {
                ((StoneEngine.Core.IEngineDisposable)n).Dispose();
            }
        }
        _chunkArtifacts.Clear();
    }

    /// <summary>创建一个挂在 TileMap 节点下的子节点（功能产物容器）。
    /// 分块构建上下文中自动归档到当前块，卸载时随块销毁。
    /// <para>产物节点自动携带 <see cref="DerivedNodeTag"/>，存档采集时整棵子树跳过
    /// （加载时由本组件依据地图数据重建）。</para></summary>
    /// <param name="name">节点名称。</param>
    /// <param name="localPos">相对父节点的局部坐标。</param>
    /// <returns>新建的子节点。</returns>
    protected Node CreateChildNode(string name, Vector2 localPos)
    {
        var node = new Node(name);
        node.Transform.SetPosition2D(localPos);
        node.Components.Add(new DerivedNodeTag(GetType().Name));
        MountNode?.AddChild(node);
        if (_currentChunkKey.HasValue)
            _chunkArtifacts[_currentChunkKey.Value].Add(node);
        else
            _artifactNodes.Add(node);
        return node;
    }

    /// <summary>
    /// 分块构建上下文中注册外部创建的产物节点（如对象工厂产物）到当前块，
    /// 块卸载时自动销毁。非分块上下文调用为空操作。
    /// <para>注册时自动补齐 <see cref="DerivedNodeTag"/>（若尚未携带），
    /// 确保产物不入档。</para>
    /// </summary>
    /// <param name="node">产物节点。</param>
    protected void RegisterChunkArtifact(Node node)
    {
        EnsureDerivedTag(node);
        if (_currentChunkKey.HasValue)
            _chunkArtifacts[_currentChunkKey.Value].Add(node);
    }

    /// <summary>为产物节点补齐 <see cref="DerivedNodeTag"/>（幂等）。</summary>
    protected static void EnsureDerivedTag(Node node)
    {
        foreach (var c in node.Components)
        {
            if (c is DerivedNodeTag) return;
        }
        node.Components.Add(new DerivedNodeTag(nameof(TileMapComponent)));
    }

    // ============ 分块事件维护 ============

        private void SubscribeChunkEvents()
        {
            if (TileMap == null || _chunkEventsSubscribed) return;
            TileMap.ChunkLoaded += OnTileMapChunkLoaded;
            TileMap.ChunkUnloaded += OnTileMapChunkUnloaded;
            TileMap.TileChanged += OnTileMapTileChanged;
            _chunkEventsSubscribed = true;
        }

        private void UnsubscribeChunkEvents()
        {
            if (!_chunkEventsSubscribed) return;
            if (TileMap != null)
            {
                TileMap.ChunkLoaded -= OnTileMapChunkLoaded;
                TileMap.ChunkUnloaded -= OnTileMapChunkUnloaded;
                TileMap.TileChanged -= OnTileMapTileChanged;
            }
            _chunkEventsSubscribed = false;
        }

        private void OnTileMapTileChanged(object? sender, TileChangedEventArgs e) =>
            OnTileChanged(e);

        private void OnTileMapChunkLoaded(object? sender, ChunkEventArgs e)
    {
        if (TileMap == null) return;
        var layer = TileMap.GetLayer(e.LayerIndex);
        // ★ 门控统一走 MatchesMask（EffectiveMask）：类文档承诺"所有门控点统一用它"。
        //   旧实现按 HandledMask 判定 ⇒ FallbackToRenderLayers 回退模式下块加载事件被全部跳过
        //   （流式卸载再装载 / 分块增量都会悄悄丢产物）。
        if (layer == null || !MatchesMask(layer)) return;
        BuildChunkArtifacts(e.LayerIndex, layer, e.ChunkX, e.ChunkY);
    }

    private void OnTileMapChunkUnloaded(object? sender, ChunkEventArgs e) =>
        RemoveChunkArtifacts(e.LayerIndex, e.ChunkX, e.ChunkY);

    /// <summary>
    /// 运行时单格修改（<see cref="TileMap.SetTile"/> 等）触发的钩子，子类可据此做块内产物即时重建。
    /// 仅分块模式（Rebuild 时检测到分块图层）下订阅；稠密模式不触发，维持"手动 Rebuild"旧语义。
    /// </summary>
    /// <param name="e">瓦片变化事件（图层索引 + 瓦片坐标 + 新旧 GID）。</param>
    protected virtual void OnTileChanged(TileChangedEventArgs e)
    {
    }

    /// <summary>
    /// 重建单个块的产物（先销毁后构建）。用于运行时编辑（放置/破坏瓦片）后的即时刷新。
    /// 掩码不匹配或图层不存在时为空操作。
    /// </summary>
    public void RebuildChunk(int layerIndex, int cx, int cy)
    {
        if (TileMap == null) return;
        var layer = TileMap.GetLayer(layerIndex);
        // ★ 同上：统一走 MatchesMask（EffectiveMask），否则回退掩码下本方法（运行时编辑即时刷新）
        //   在 HandledMask 门控处提前返回 —— 表现为"画了瓦片碰撞不变"。
        if (layer == null || !MatchesMask(layer)) return;
        RemoveChunkArtifacts(layerIndex, cx, cy);
        BuildChunkArtifacts(layerIndex, layer, cx, cy);
    }

    private void BuildChunkArtifacts(int layerIndex, TileLayer layer, int cx, int cy)
    {
        var key = (layerIndex, cx, cy);
        if (_chunkArtifacts.ContainsKey(key)) return;   // 幂等：重复事件不重复构建

        _chunkArtifacts[key] = new List<Node>();
        var prev = _currentChunkKey;
        _currentChunkKey = key;
        try
        {
            OnApplyToChunk(layerIndex, layer, cx, cy);
        }
        finally
        {
            _currentChunkKey = prev;
        }
    }

    private void RemoveChunkArtifacts(int layerIndex, int cx, int cy)
    {
        if (!_chunkArtifacts.Remove((layerIndex, cx, cy), out var nodes)) return;
        foreach (var n in nodes)
        {
            ((StoneEngine.Core.IEngineDisposable)n).Dispose();
        }
    }

    /// <summary>组件销毁时退订块事件，避免悬挂订阅。</summary>
    protected internal override void OnDisposed(object sender, EventArgs e)
    {
        UnsubscribeChunkEvents();
        base.OnDisposed(sender, e);
    }
}
