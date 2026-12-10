using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using StoneEngine.Editor.Commands;
using StoneEngine.Tilemap;

namespace StoneEngine.Editor.Tilemap
{
    /// <summary>
    /// <b>一次瓦片编辑会话</b>（模式开启期间的状态机 + 绘制逻辑）。
    /// <para>
    /// 只依赖 <see cref="TileMap"/> 的公开 API 与注入的 <see cref="CommandStack"/> / <see cref="TileEditJournal"/>，
    /// 不碰 ImGui / 窗口 ⇒ 可在 ConsoleVerify 里用合成地图逐条断言（含"一次笔画 = 一个撤销单元"）。
    /// </para>
    /// <para>
    /// 语义要点：
    /// <list type="bullet">
    /// <item>画笔/橡皮<b>沿拖拽路径插值</b>（<see cref="TilemapPaintMath.LineCells"/>）⇒ 快速拖动不漏格；</item>
    /// <item>矩形/直线是<b>预览 + 抬起时一次提交</b>（拖拽期间不改数据，避免每帧反复写）；</item>
    /// <item>油漆桶自己算连通区域（<see cref="FloodRegion"/>）再批量写入 —— 这样撤销记录是精确的，
    ///       也便于与引擎 <c>FloodFill</c> 做交叉验证；区域过大(> <see cref="MaxFloodCells"/>)直接拒绝，防卡死/OOM；</item>
    /// <item>同一格在一次笔画里被反复画过只记<b>第一次的旧值</b>（撤销要回到笔画前）。</item>
    /// </list>
    /// </para>
    /// </summary>
    public sealed class TilemapEditSession
    {
        /// <summary>单次油漆桶最多填充的格数（超出直接拒绝，防止一张巨图卡死编辑器）。</summary>
        public const int MaxFloodCells = 2_000_000;

        private readonly Dictionary<(int Layer, int X, int Y), TileCellChange> _stroke = new();
        private readonly List<(int X, int Y)> _floodScratch = new();

        private int _strokeLayer;
        private (int X, int Y) _strokeAnchor;
        private (int X, int Y) _strokeLast;
        private bool _strokePreviewDirty;

        /// <summary>会话绑定的节点 Guid（模式期间锁定）。</summary>
        public Guid NodeGuid { get; }

        /// <summary>实况地图解析委托（场景重建后仍能取到新实例）。</summary>
        public Func<TileMap?> ResolveMap { get; }

        /// <summary>未保存改动日志。</summary>
        public TileEditJournal Journal { get; }

        /// <summary>撤销栈（可为 null ⇒ 只画不记撤销，测试/无头场景用）。</summary>
        public CommandStack? Commands { get; }

        /// <summary>活动图层索引（自动夹取到图层数内）。</summary>
        public int ActiveLayer { get; set; }

        /// <summary>当前工具。</summary>
        public TilePaintTool Tool { get; set; } = TilePaintTool.Brush;

        /// <summary>笔刷形状。</summary>
        public TileBrushShape BrushShape { get; set; } = TileBrushShape.Circle;

        /// <summary>笔刷半径（0 = 单格）。</summary>
        public int BrushRadius { get; set; }

        /// <summary>当前笔刷 GID（调色板选中项；0 = 空）。</summary>
        public int BrushGid { get; set; } = 1;

        /// <summary>是否正在一次笔画中（按下未抬起）。</summary>
        public bool InStroke { get; private set; }

        /// <summary>本次笔画已改动的格数（状态栏显示）。</summary>
        public int StrokeChangeCount => _stroke.Count;

        /// <summary>悬停格（由控制器按鼠标更新；供叠加层画高亮）。</summary>
        public (int X, int Y)? HoverCell { get; set; }

        /// <summary>最近一次操作失败原因（UI 显示）。</summary>
        public string? LastError { get; private set; }

        /// <summary>矩形/直线的预览格（拖拽中；由叠加层绘制，抬起时提交）。</summary>
        public IReadOnlyList<(int X, int Y)> PreviewCells { get; private set; } = Array.Empty<(int, int)>();

        /// <summary>构造。</summary>
        /// <param name="nodeGuid">目标节点 Guid。</param>
        /// <param name="resolveMap">实况地图解析委托。</param>
        /// <param name="journal">未保存改动日志。</param>
        /// <param name="commands">撤销栈（可为 null）。</param>
        public TilemapEditSession(Guid nodeGuid, Func<TileMap?> resolveMap, TileEditJournal journal,
            CommandStack? commands = null)
        {
            NodeGuid = nodeGuid;
            ResolveMap = resolveMap ?? (() => null);
            Journal = journal ?? new TileEditJournal();
            Commands = commands;
        }

        /// <summary>地图尺寸（无数据 ⇒ (0,0)）。</summary>
        public (int W, int H) MapSize
        {
            get
            {
                var d = ResolveMap()?.Data;
                return d == null ? (0, 0) : (d.Width, d.Height);
            }
        }

        /// <summary>图层数（无数据 ⇒ 0）。</summary>
        public int LayerCount => ResolveMap()?.Layers.Count ?? 0;

        /// <summary>把活动图层夹取到当前图层数内（图层增删后调用）。</summary>
        public void ClampActiveLayer()
        {
            int n = LayerCount;
            ActiveLayer = n <= 0 ? 0 : Math.Clamp(ActiveLayer, 0, n - 1);
        }

        // ==================== 笔画 ====================

        /// <summary>
        /// 开始一次笔画（鼠标按下）。按工具语义立即或延迟应用。
        /// </summary>
        /// <param name="x">格列。</param>
        /// <param name="y">格行。</param>
        /// <returns>是否开始了笔画（吸管不算笔画，返回 false）。</returns>
        public bool BeginStroke(int x, int y)
        {
            LastError = null;
            var map = ResolveMap();
            if (map?.Data == null) { LastError = "没有地图数据"; return false; }
            ClampActiveLayer();

            _stroke.Clear();
            _strokePreviewDirty = false;
            PreviewCells = Array.Empty<(int, int)>();

            if (Tool == TilePaintTool.Eyedropper)
            {
                int gid = PickAt(x, y);
                if (gid >= 0) BrushGid = gid;
                return false;
            }

            InStroke = true;
            _strokeLayer = ActiveLayer;
            _strokeAnchor = (x, y);
            _strokeLast = (x, y);

            switch (Tool)
            {
                case TilePaintTool.Brush:
                case TilePaintTool.Eraser:
                    PaintBrush(map, x, y);
                    break;
                case TilePaintTool.Fill:
                    ApplyFlood(map, x, y);
                    break;
                case TilePaintTool.Rectangle:
                case TilePaintTool.Line:
                    UpdatePreview(x, y);   // 抬起时才提交
                    break;
            }
            return true;
        }

        /// <summary>
        /// 拖拽到某格（鼠标移动且按键仍按下）。画笔/橡皮沿路径插值；矩形/直线只更新预览。
        /// </summary>
        /// <param name="x">格列。</param>
        /// <param name="y">格行。</param>
        public void DragTo(int x, int y)
        {
            if (!InStroke) return;
            var map = ResolveMap();
            if (map?.Data == null) return;

            switch (Tool)
            {
                case TilePaintTool.Brush:
                case TilePaintTool.Eraser:
                {
                    // 沿上一次位置 → 当前位置插值，快速拖动不漏格
                    foreach (var (cx, cy) in TilemapPaintMath.LineCells(
                                 _strokeLast.X, _strokeLast.Y, x, y, map.Data.Width, map.Data.Height))
                        PaintBrush(map, cx, cy);
                    break;
                }
                case TilePaintTool.Rectangle:
                case TilePaintTool.Line:
                    UpdatePreview(x, y);
                    break;
            }
            _strokeLast = (x, y);
        }

        /// <summary>
        /// 结束笔画（鼠标抬起）：矩形/直线在此提交；有改动则入栈<b>一条</b>撤销命令。
        /// </summary>
        /// <returns>本笔画是否产生了改动。</returns>
        public bool EndStroke()
        {
            if (!InStroke) return false;
            var map = ResolveMap();
            InStroke = false;

            if (map?.Data != null && (Tool == TilePaintTool.Rectangle || Tool == TilePaintTool.Line))
            {
                foreach (var (cx, cy) in PreviewCells) PaintCell(map, _strokeLayer, cx, cy, BrushGid);
            }
            PreviewCells = Array.Empty<(int, int)>();

            if (_stroke.Count == 0) return false;
            var changes = new List<TileCellChange>(_stroke.Values);
            _stroke.Clear();
            Commands?.Push(new TileEditCommand(BuildCommandName(changes.Count), changes, ResolveMap,
                Journal, NodeGuid));
            return true;
        }

        /// <summary>
        /// 取消当前笔画（Esc / 失焦）：把已写入的格<b>回滚</b>到笔画前，且不入撤销栈。
        /// </summary>
        /// <returns>是否发生了回滚。</returns>
        public bool CancelStroke()
        {
            if (!InStroke && _stroke.Count == 0)
            {
                InStroke = false;
                PreviewCells = Array.Empty<(int, int)>();
                return false;
            }
            var map = ResolveMap();
            InStroke = false;
            PreviewCells = Array.Empty<(int, int)>();
            if (map?.Data == null || _stroke.Count == 0)
            {
                _stroke.Clear();
                return false;
            }
            foreach (var c in _stroke.Values)
            {
                map.SetTile(c.LayerIndex, c.X, c.Y, c.OldGid);
                Journal.Mark(NodeGuid, c.LayerIndex, c.X, c.Y, c.OldGid);
            }
            _stroke.Clear();
            return true;
        }

        /// <summary>
        /// 右键快速擦除（一次按下=一次独立命令）。
        /// </summary>
        /// <param name="x">格列。</param>
        /// <param name="y">格行。</param>
        /// <returns>是否有改动。</returns>
        public bool EraseOnce(int x, int y)
        {
            var map = ResolveMap();
            if (map?.Data == null) return false;
            ClampActiveLayer();
            _stroke.Clear();
            _strokeLayer = ActiveLayer;
            var savedTool = Tool;
            Tool = TilePaintTool.Eraser;
            PaintBrush(map, x, y);
            Tool = savedTool;
            if (_stroke.Count == 0) return false;
            var changes = new List<TileCellChange>(_stroke.Values);
            _stroke.Clear();
            Commands?.Push(new TileEditCommand($"擦除瓦片（{changes.Count} 格）", changes, ResolveMap,
                Journal, NodeGuid));
            return true;
        }

        /// <summary>吸管：取某格 GID（不改数据）。</summary>
        /// <param name="x">格列。</param>
        /// <param name="y">格行。</param>
        /// <returns>GID；无地图数据返回 -1。</returns>
        public int PickAt(int x, int y)
        {
            var map = ResolveMap();
            if (map?.Data == null) return -1;
            ClampActiveLayer();
            if (x < 0 || y < 0 || x >= map.Data.Width || y >= map.Data.Height) return -1;
            return map.GetTile(ActiveLayer, x, y);
        }

        // ==================== 内部：写入 ====================

        private string BuildCommandName(int count) => Tool switch
        {
            TilePaintTool.Eraser => $"擦除瓦片（{count} 格）",
            TilePaintTool.Rectangle => $"矩形填充（{count} 格）",
            TilePaintTool.Line => $"直线绘制（{count} 格）",
            TilePaintTool.Fill => $"油漆桶（{count} 格）",
            _ => $"绘制瓦片（{count} 格）",
        };

        private void PaintBrush(TileMap map, int x, int y)
        {
            int gid = Tool == TilePaintTool.Eraser ? TilemapPaintMath.EmptyGid : BrushGid;
            int layer = _strokeLayer;
            foreach (var (dx, dy) in TilemapPaintMath.BrushOffsets(BrushRadius, BrushShape))
            {
                int cx = x + dx, cy = y + dy;
                if (!TilemapPaintMath.InBounds(cx, cy, map.Data!.Width, map.Data.Height)) continue;
                PaintCell(map, layer, cx, cy, gid);
            }
        }

        /// <summary>写一格并登记改动（同一格只保留<b>第一次</b>的旧值）。</summary>
        private void PaintCell(TileMap map, int layer, int x, int y, int gid)
        {
            var key = (layer, x, y);
            int old = map.GetTile(layer, x, y);
            if (_stroke.TryGetValue(key, out var existing))
            {
                if (existing.NewGid == gid) return;             // 本次笔画里已经是这个值
                _stroke[key] = existing with { NewGid = gid };   // 保留最初 OldGid
            }
            else
            {
                if (old == gid) return;                          // 无变化：不进撤销记录
                _stroke[key] = new TileCellChange(layer, x, y, old, gid);
            }
            map.SetTile(layer, x, y, gid);
            Journal.Mark(NodeGuid, layer, x, y, gid);
        }

        private void UpdatePreview(int x, int y)
        {
            var map = ResolveMap();
            if (map?.Data == null) return;
            int w = map.Data.Width, h = map.Data.Height;
            PreviewCells = Tool == TilePaintTool.Line
                ? TilemapPaintMath.LineCells(_strokeAnchor.X, _strokeAnchor.Y, x, y, w, h)
                : TilemapPaintMath.RectCells(_strokeAnchor.X, _strokeAnchor.Y, x, y, w, h);
            _strokePreviewDirty = true;
        }

        /// <summary>矩形/直线的预览是否已更新（叠加层据此跳过重复计算）。</summary>
        public bool ConsumePreviewDirty()
        {
            bool v = _strokePreviewDirty;
            _strokePreviewDirty = false;
            return v;
        }

        private void ApplyFlood(TileMap map, int x, int y)
        {
            int gid = Tool == TilePaintTool.Eraser ? TilemapPaintMath.EmptyGid : BrushGid;
            var cells = FloodRegion(map, _strokeLayer, x, y, gid);
            if (cells == null)
            {
                LastError = $"填充区域过大（超过 {MaxFloodCells} 格）或地图无效，已取消";
                return;
            }
            foreach (var (cx, cy) in cells) PaintCell(map, _strokeLayer, cx, cy, gid);
        }

        /// <summary>
        /// <b>4 向连通区域</b>（与引擎 <c>TileLayer.FloodFill</c> 同一连通语义：只吞掉与起点同 GID 的格）。
        /// <para>返回 null 表示被拒绝（起点非法 / 无地图 / 区域超过 <see cref="MaxFloodCells"/>）。</para>
        /// </summary>
        /// <param name="map">实况地图。</param>
        /// <param name="layerIndex">图层索引。</param>
        /// <param name="x">起点列。</param>
        /// <param name="y">起点行。</param>
        /// <param name="newGid">目标 GID（与起点同值 ⇒ 无需填充，返回空集）。</param>
        public List<(int X, int Y)>? FloodRegion(TileMap map, int layerIndex, int x, int y, int newGid)
        {
            if (map?.Data == null) return null;
            int w = map.Data.Width, h = map.Data.Height;
            if (!TilemapPaintMath.InBounds(x, y, w, h)) return null;

            int target = map.GetTile(layerIndex, x, y);
            _floodScratch.Clear();
            if (target == newGid) return new List<(int, int)>();

            var visited = new HashSet<(int, int)>();
            var queue = new Queue<(int, int)>();
            queue.Enqueue((x, y));
            visited.Add((x, y));

            while (queue.Count > 0)
            {
                var (cx, cy) = queue.Dequeue();
                _floodScratch.Add((cx, cy));
                if (_floodScratch.Count > MaxFloodCells) return null;

                TryPush(cx + 1, cy); TryPush(cx - 1, cy);
                TryPush(cx, cy + 1); TryPush(cx, cy - 1);
            }
            return new List<(int, int)>(_floodScratch);

            void TryPush(int nx, int ny)
            {
                if (!TilemapPaintMath.InBounds(nx, ny, w, h)) return;
                if (!visited.Add((nx, ny))) return;
                if (map.GetTile(layerIndex, nx, ny) != target) return;
                queue.Enqueue((nx, ny));
            }
        }

        /// <summary>当前会话是否还有未保存改动。</summary>
        public bool IsDirty => Journal.IsDirty(NodeGuid);

        /// <summary>未保存改动格数。</summary>
        public int DirtyCellCount => Journal.DirtyCellCount(NodeGuid);

        /// <summary>活动图层数据（无则 null）——UI 读可见性/掩码/不透明度用。</summary>
        public TileLayerData? ActiveLayerData
        {
            get
            {
                var map = ResolveMap();
                if (map?.Data == null) return null;
                ClampActiveLayer();
                return ActiveLayer < map.Layers.Count ? map.Layers[ActiveLayer].Data : null;
            }
        }

        /// <summary>活动图层的世界原点（叠加层画网格用，已含渲染器偏移）。</summary>
        /// <param name="rendererPosition">渲染器局部像素偏移。</param>
        public Vector2 ActiveLayerOrigin(Vector2 rendererPosition)
        {
            var map = ResolveMap();
            return map == null ? rendererPosition : TilemapPaintMath.LayerOrigin(map, rendererPosition, ActiveLayer);
        }
    }
}
