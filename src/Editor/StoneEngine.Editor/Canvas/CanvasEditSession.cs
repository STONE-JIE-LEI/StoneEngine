using Microsoft.Xna.Framework;
using StoneEngine.Editor.Commands;
using StoneEngine.Nodes;
using StoneEngine.Rendering.Canvas;
using System;
using System.Collections.Generic;
using System.IO;

namespace StoneEngine.Editor.CanvasEdit
{
    /// <summary>
    /// 画布矢量内容的编辑会话：图元增删改 + 整份快照式撤销 + 未保存脏数据重放 + 写盘。
    /// <para>
    /// <b>为什么是整份快照而不是逐图元 delta</b>：矢量资产是 KB 级数据，深拷贝成本远低于
    /// "逐字段逆向"的实现复杂度与出错面；代价是撤销粒度落在"一次操作"（拖拽一次 / 属性提交一次）。
    /// </para>
    /// <para>
    /// <b>为什么选中态用 Id 而不是对象引用</b>：快照替换会换掉图元实例，Id 在 <c>Clone</c> 中保留 ⇒ 选中不丢。
    /// </para>
    /// <para>
    /// <b>脏数据重放</b>：场景重建（ReloadScene / 进 Play）会换掉节点持有的资产实例。
    /// 会话每次访问都检查"实况实例是否还是我编辑的那一份"，不是就把未保存快照推回去 ——
    /// 否则用户编辑到一半按 F6 回来就全没了。
    /// </para>
    /// </summary>
    public sealed class CanvasEditSession
    {
        private readonly EditorApp _app;
        private readonly Guid _nodeGuid;

        /// <summary>会话正在编辑的资产实例（用于识别场景重建）</summary>
        private CanvasShapeAsset? _assetRef;

        /// <summary>未保存快照（null = 无未保存改动）。</summary>
        private CanvasShapeAsset? _unsaved;

        /// <summary>拖拽手势开始前的快照（一次拖拽 = 一个撤销单元）。</summary>
        private CanvasShapeAsset? _gestureBefore;
        private IDisposable? _gestureScope;

        /// <summary>构造会话。</summary>
        /// <param name="app">编辑器应用。</param>
        /// <param name="nodeGuid">目标画布节点。</param>
        public CanvasEditSession(EditorApp app, Guid nodeGuid)
        {
            _app = app ?? throw new ArgumentNullException(nameof(app));
            _nodeGuid = nodeGuid;

            // 先解析一次，触发脏数据重放
            _ = Asset;
        }

        /// <summary>目标节点（实况；场景重建后是新实例）。</summary>
        public CanvasNode? Node => _app.FindLiveNode(_nodeGuid) as CanvasNode;

        /// <summary>目标节点 Guid。</summary>
        public Guid NodeGuid => _nodeGuid;

        /// <summary>当前选中的图元 Id（用 Id 而非索引，重排/快照替换后仍稳定）。</summary>
        public string? SelectedShapeId
        {
            get => _primarySelection;
            set => SelectOnly(value);
        }

        /// <summary>主选（最后一次点击的图元）：手柄只画它，属性面板只显示它。</summary>
        private string? _primarySelection;

        /// <summary>多选集合（含主选）。用 HashSet 保证 O(1) 命中判断。</summary>
        private readonly HashSet<string> _selection = new(StringComparer.Ordinal);

        /// <summary>全部选中图元 Id（只读快照；顺序不保证）。</summary>
        public IReadOnlyCollection<string> SelectedShapeIds => _selection;

        /// <summary>选中数量。</summary>
        public int SelectedCount => _selection.Count;

        /// <summary>诊断：累计产生的撤销快照数（性能断言用：拖拽手势期间不得增长）。</summary>
        public static int SnapshotCount { get; private set; }

        /// <summary>清空选择。</summary>
        public void ClearSelection()
        {
            _selection.Clear();
            _primarySelection = null;
        }

        /// <summary>
        /// 只选一个（清空其它选中）。**不再自动扩展到整组** ——
        /// 组内成员必须能单独选中/编辑；整组选中改为显式动作
        /// （SelectGroupOf / 列表里点组标题 / 右键「选中整组」）。
        /// </summary>
        public void SelectOnly(string? shapeId)
        {
            _selection.Clear();
            _primarySelection = shapeId;
            if (!string.IsNullOrEmpty(shapeId)) _selection.Add(shapeId!);
        }

        /// <summary>选中某个图元所属的整个组（同层同 GroupId；未编组时等价于只选它）。</summary>
        public int SelectGroupOf(string? shapeId)
        {
            SelectOnly(shapeId);
            if (string.IsNullOrEmpty(shapeId)) return 0;

            CanvasShapeAsset? asset = Asset;
            CanvasShape? shape = asset?.FindShape(shapeId);
            if (asset == null || shape == null || string.IsNullOrEmpty(shape.GroupId)) return _selection.Count;
            if (!asset.TryLocate(shapeId!, out int layerIndex, out _)) return _selection.Count;

            string groupId = shape.GroupId!;
            foreach (CanvasShape other in asset.Layers[layerIndex].Shapes)
            {
                if (string.Equals(other.GroupId, groupId, StringComparison.Ordinal))
                    _selection.Add(other.Id);
            }
            return _selection.Count;
        }


        /// <summary>
        /// 把主选换成"已选中的某个图元"（多选保留）。用于"选中整组后，抓哪个成员就只动哪个"。
        /// 不在选中集里的 Id 会被忽略（避免主选与选中集脱节）。
        /// </summary>
        public void MakePrimary(string? shapeId)
        {
            if (string.IsNullOrEmpty(shapeId)) return;
            if (!_selection.Contains(shapeId!)) return;
            _primarySelection = shapeId;
        }

        /// <summary>切换某个图元的选中态（Ctrl+点击）。主选随之更新。</summary>
        public void ToggleSelect(string? shapeId)
        {
            if (string.IsNullOrEmpty(shapeId)) return;
            if (_selection.Remove(shapeId!))
            {
                if (string.Equals(_primarySelection, shapeId, StringComparison.Ordinal))
                    _primarySelection = _selection.Count > 0 ? FirstSelected() : null;
                return;
            }
            _selection.Add(shapeId!);
            _primarySelection = shapeId;
        }

        /// <summary>选中指定图层的全部图元（Ctrl+A）。</summary>
        public int SelectAllInLayer()
        {
            CanvasShapeAsset? asset = Asset;
            if (asset == null || asset.Layers.Count == 0) return 0;
            int li = Math.Clamp(_activeLayerIndex, 0, asset.Layers.Count - 1);
            _selection.Clear();
            foreach (CanvasShape shape in asset.Layers[li].Shapes) _selection.Add(shape.Id);
            _primarySelection = _selection.Count > 0 ? FirstSelected() : null;
            return _selection.Count;
        }

        private string FirstSelected()
        {
            foreach (string id in _selection) return id;
            return null!;
        }

        /// <summary>选中图元对象列表（跳过已不存在的 Id）。</summary>
        public List<CanvasShape> ResolveSelectedShapes()
        {
            var list = new List<CanvasShape>(_selection.Count);
            CanvasShapeAsset? asset = Asset;
            if (asset == null) return list;
            foreach (string id in _selection)
            {
                CanvasShape? shape = asset.FindShape(id);
                if (shape != null) list.Add(shape);
            }
            return list;
        }

        /// <summary>选中内容的合并包围盒（空选择返回 null）。</summary>
        public Microsoft.Xna.Framework.Rectangle? SelectionBounds()
        {
            List<CanvasShape> shapes = ResolveSelectedShapes();
            if (shapes.Count == 0) return null;

            StoneEngine.Core.RectangleF union = shapes[0].GetBounds();
            for (int i = 1; i < shapes.Count; i++)
            {
                StoneEngine.Core.RectangleF b = shapes[i].GetBounds();
                float left = MathF.Min(union.Left, b.Left);
                float top = MathF.Min(union.Top, b.Top);
                float right = MathF.Max(union.Right, b.Right);
                float bottom = MathF.Max(union.Bottom, b.Bottom);
                union = new StoneEngine.Core.RectangleF(left, top, right - left, bottom - top);
            }
            return new Microsoft.Xna.Framework.Rectangle(
                (int)MathF.Round(union.X), (int)MathF.Round(union.Y),
                Math.Max(1, (int)MathF.Round(union.Width)), Math.Max(1, (int)MathF.Round(union.Height)));
        }

        /// <summary>
        /// 删除所有选中图元（一次撤销单元；锁定/图层锁定的会被门面拒绝，返回实际删除数）。
        /// </summary>
        public int RemoveSelectedShapes()
        {
            CanvasShapeAsset? asset = Asset;
            if (asset == null || _selection.Count == 0) return 0;

            var before = asset.Clone();
            int removed = 0;
            foreach (string id in new List<string>(_selection))
            {
                if (asset.RemoveShape(id)) removed++;
            }
            if (removed == 0) return 0;

            ClearSelection();
            PushSnapshot($"删除 {removed} 个图元", before);
            return removed;
        }

        /// <summary>批量设置可见性（一次撤销单元）。</summary>
        public int SetSelectedVisible(bool visible)
        {
            CanvasShapeAsset? asset = Asset;
            if (asset == null || _selection.Count == 0) return 0;

            var before = asset.Clone();
            int changed = 0;
            foreach (string id in _selection)
            {
                if (asset.SetVisible(id, visible)) changed++;
            }
            if (changed == 0) return 0;
            PushSnapshot(visible ? "显示图元" : "隐藏图元", before);
            return changed;
        }

        /// <summary>批量设置锁定（一次撤销单元）。</summary>
        public int SetSelectedLocked(bool locked)
        {
            CanvasShapeAsset? asset = Asset;
            if (asset == null || _selection.Count == 0) return 0;

            var before = asset.Clone();
            int changed = 0;
            foreach (string id in _selection)
            {
                if (asset.SetLocked(id, locked)) changed++;
            }
            if (changed == 0) return 0;
            PushSnapshot(locked ? "锁定图元" : "解锁图元", before);
            return changed;
        }

        /// <summary>把选中图元编成一组（一次撤销单元；组 Id 由引擎生成）。</summary>
        public bool GroupSelected()
        {
            CanvasShapeAsset? asset = Asset;
            if (asset == null || _selection.Count < 2) return false;

            var before = asset.Clone();
            string groupId = Guid.NewGuid().ToString("N");
            foreach (string id in _selection)
            {
                CanvasShape? shape = asset.FindShape(id);
                if (shape != null) shape.GroupId = groupId;
            }
            asset.Invalidate();
            PushSnapshot($"编组 {_selection.Count} 个图元", before);
            return true;
        }

        /// <summary>解组：清掉选中图元所在组的全部成员（一次撤销单元）。</summary>
        public bool UngroupSelected()
        {
            CanvasShapeAsset? asset = Asset;
            if (asset == null || _selection.Count == 0) return false;

            var groupIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in _selection)
            {
                CanvasShape? shape = asset.FindShape(id);
                if (!string.IsNullOrEmpty(shape?.GroupId)) groupIds.Add(shape!.GroupId!);
            }
            if (groupIds.Count == 0) return false;

            var before = asset.Clone();
            int cleared = 0;
            foreach (CanvasShapeLayer layer in asset.Layers)
            {
                foreach (CanvasShape shape in layer.Shapes)
                {
                    if (shape.GroupId != null && groupIds.Contains(shape.GroupId))
                    {
                        shape.GroupId = null;
                        cleared++;
                    }
                }
            }
            if (cleared == 0) return false;
            asset.Invalidate();
            PushSnapshot("解组", before);
            return true;
        }

        // ==================== 顶点编辑（折线 / 多边形 / 曲线） ====================

        /// <summary>在指定图元的第 <paramref name="afterIndex"/> 段之后插入一个顶点（一次撤销单元）。</summary>
        public bool InsertVertex(string? shapeId, int afterIndex, Vector2 point)
        {
            CanvasShapeAsset? asset = Asset;
            CanvasShape? shape = asset?.FindShape(shapeId);
            if (asset == null || shape == null || !CanvasVertexEdit.Supports(shape)) return false;
            if (!asset.IsEditable(shape)) return false;

            var before = asset.Clone();
            if (!CanvasVertexEdit.Insert(shape, afterIndex, point)) return false;
            asset.Invalidate();
            PushSnapshot("插入顶点", before);
            return true;
        }

        /// <summary>删除指定图元的第 <paramref name="index"/> 个顶点（一次撤销单元；低于下限拒绝）。</summary>
        public bool RemoveVertex(string? shapeId, int index)
        {
            CanvasShapeAsset? asset = Asset;
            CanvasShape? shape = asset?.FindShape(shapeId);
            if (asset == null || shape == null || !CanvasVertexEdit.Supports(shape)) return false;
            if (!asset.IsEditable(shape)) return false;

            var before = asset.Clone();
            if (!CanvasVertexEdit.Remove(shape, index)) return false;
            asset.Invalidate();
            PushSnapshot("删除顶点", before);
            return true;
        }

        /// <summary>
        /// 把图元重排到指定图层的指定索引（列表拖拽用；一次撤销单元）。
        /// 支持跨图层拖动（同层内即"调整前后顺序"）。
        /// </summary>
        public bool ReorderShape(string? id, int targetLayerIndex, int targetIndex)
        {
            CanvasShapeAsset? asset = Asset;
            if (asset == null || string.IsNullOrEmpty(id)) return false;
            if (!asset.TryLocate(id, out int srcLayer, out int srcIndex)) return false;
            if (targetLayerIndex < 0 || targetLayerIndex >= asset.Layers.Count) return false;

            List<CanvasShape> src = asset.Layers[srcLayer].Shapes;
            List<CanvasShape> dst = asset.Layers[targetLayerIndex].Shapes;
            if (ReferenceEquals(src, dst) && (srcIndex == targetIndex || srcIndex == targetIndex - 1)) return false;

            CanvasShape shape = src[srcIndex];
            if (!asset.IsEditable(shape)) return false;

            var before = asset.Clone();
            src.RemoveAt(srcIndex);
            int insert = Math.Clamp(targetIndex, 0, dst.Count);
            dst.Insert(insert, shape);
            asset.Invalidate();
            PushSnapshot("调整图元顺序", before);
            return true;
        }

        // ==================== 剪贴板（P3） ====================

        /// <summary>复制选中图元到剪贴板。返回复制的数量。</summary>
        public int CopySelection() => CanvasShapeClipboard.Copy(ResolveSelectedShapes());

        /// <summary>粘贴剪贴板内容到<b>当前活动图层</b>（一次撤销单元；自动选中新图元）。</summary>
        public int PasteClipboard()
        {
            CanvasShapeAsset? asset = Asset;
            if (asset == null || !CanvasShapeClipboard.HasContent) return 0;

            List<CanvasShape> copies = CanvasShapeClipboard.CreatePaste();
            if (copies.Count == 0) return 0;

            var before = asset.Clone();
            int layerIndex = Math.Clamp(_activeLayerIndex, 0, Math.Max(0, asset.Layers.Count - 1));
            foreach (CanvasShape copy in copies) asset.AddShape(copy, layerIndex);

            ClearSelection();
            foreach (CanvasShape copy in copies) _selection.Add(copy.Id);
            _primarySelection = copies[0].Id;
            PushSnapshot($"粘贴 {copies.Count} 个图元", before);
            return copies.Count;
        }

        /// <summary>剪切选中图元（复制 + 删除，一次撤销单元）。返回剪切数量。</summary>
        public int CutSelection()
        {
            int copied = CopySelection();
            if (copied == 0) return 0;
            return RemoveSelectedShapes() > 0 ? copied : 0;
        }

        /// <summary>原地复制选中图元（不经过剪贴板，偏移 8,8；一次撤销单元）。</summary>
        public int DuplicateSelection()
        {
            CanvasShapeAsset? asset = Asset;
            if (asset == null || _selection.Count == 0) return 0;

            var copies = new List<CanvasShape>(_selection.Count);
            foreach (CanvasShape shape in ResolveSelectedShapes())
            {
                CanvasShape copy = shape.CloneWithBase();   // 保留 Rotation
                copy.Id = Guid.NewGuid().ToString("N");
                copy.Name = string.IsNullOrEmpty(shape.Name) ? "副本" : shape.Name + " 副本";
                copy.Translate(new Microsoft.Xna.Framework.Vector2(8f, 8f));
                copies.Add(copy);
            }
            if (copies.Count == 0) return 0;

            var before = asset.Clone();
            int layerIndex = Math.Clamp(_activeLayerIndex, 0, Math.Max(0, asset.Layers.Count - 1));
            foreach (CanvasShape copy in copies) asset.AddShape(copy, layerIndex);

            ClearSelection();
            foreach (CanvasShape copy in copies) _selection.Add(copy.Id);
            _primarySelection = copies[0].Id;
            PushSnapshot($"复制 {copies.Count} 个图元", before);
            return copies.Count;
        }

        /// <summary>是否有未保存改动。</summary>
        public bool IsDirty => _unsaved != null;

        /// <summary>
        /// 内容修订号（转发自 <see cref="CanvasShapeAsset.Revision"/>）。
        /// <para>
        /// 修订号的唯一真源在资产上：编辑器与运行时脚本改内容都走同一批写入 API，
        /// 这里只是给 UI 一个方便读取的入口（不再自己维护计数，避免两套号打架）。
        /// </para>
        /// </summary>
        public int Revision => Asset?.Revision ?? 0;

        /// <summary>资产名（节点上的持久化值）。</summary>
        public string? AssetName => Node?.ShapeAssetName;

        /// <summary>
        /// 当前编辑的资产（可能为重放后的快照）。
        /// 若节点尚未绑定资产，返回 null（先让用户在检查器里选/新建资产）。
        /// </summary>
        public CanvasShapeAsset? Asset
        {
            get
            {
                var node = Node;
                if (node == null) return null;

                var live = node.ShapeAsset;
                if (live == null)
                {
                    _assetRef = null;
                    // ★ 不要在这里清 _unsaved：场景重建的瞬间节点可能还没绑定资产（绑定器稍后才跑），
                    //   清掉快照 = 未保存改动永久丢失（实测：加一个节点就让画布跳回存档状态）。
                    //   只有"真的解绑"（资产名为空）才算用户放弃这份内容。
                    if (string.IsNullOrWhiteSpace(node.ShapeAssetName)) _unsaved = null;
                    return null;
                }

                if (!ReferenceEquals(live, _assetRef))
                {
                    // 场景重建换了实例：把未保存快照推回去（重放）
                    _assetRef = live;
                    if (_unsaved != null)
                    {
                        node.SetShapeAsset(_unsaved.Clone());
                        _assetRef = node.ShapeAsset;
                        return _assetRef;
                    }
                }
                return live;
            }
        }

        /// <summary>
        /// <b>场景重建后立刻把未保存快照推回新的实况资产</b>（幂等：实例没换、没脏数据都直接返回）。
        /// <para>
        /// 为什么不能只靠 <see cref="Asset"/> 的懒重放：渲染在 <c>RenderManager.Draw</c> 里发生，
        /// 而懒重放要等检查器/面板下一帧访问会话。两者之间渲染用的是<b>磁盘上的旧内容</b> ——
        /// 用户看到的就是"加一个节点，画布图元跳回存档位置"（实测故障）。
        /// 由 <c>EditorApp.ReloadScene</c> 在重建后逐会话调用本方法，保证渲染与编辑态同帧一致。
        /// </para>
        /// </summary>
        public void RestoreUnsavedToLiveNode()
        {
            var node = Node;
            if (node == null) return;

            var live = node.ShapeAsset;
            if (live == null || ReferenceEquals(live, _assetRef)) return;   // 没重建 / 还没绑定
            _assetRef = live;
            if (_unsaved == null) return;

            node.SetShapeAsset(_unsaved.Clone());
            _assetRef = node.ShapeAsset;
        }

        /// <summary>选中图元（可能为 null）。</summary>
        public CanvasShape? SelectedShape => Asset?.FindShape(SelectedShapeId);

        /// <summary>
        /// 添加图元（一次撤销单元）。
        /// </summary>
        /// <param name="shape">图元。</param>
        /// <param name="layerIndex">目标图层索引（-1 = 最后一个图层）。</param>
        public CanvasShape? AddShape(CanvasShape shape, int layerIndex = -1)
        {
            var asset = Asset;
            if (asset == null || shape == null) return null;

            var before = asset.Clone();
            // -1 = 落到"当前活动图层"（检查器里点选的图层），而不是永远最后一个
            if (layerIndex < 0) layerIndex = _activeLayerIndex;
            asset.AddShape(shape, layerIndex);      // 门面：改 List + Invalidate
            PushSnapshot("添加图元", before);
            SelectedShapeId = shape.Id;
            return shape;
        }

        /// <summary>把内容整体居中到节点原点（一次撤销单元）。</summary>
        public bool CenterContent()
        {
            var asset = Asset;
            if (asset == null) return false;

            var before = asset.Clone();
            if (!asset.CenterContent()) return false;
            PushSnapshot("内容居中", before);
            return true;
        }

        /// <summary>删除图元（一次撤销单元；撤销后回到原索引）。</summary>
        public bool RemoveShape(string? shapeId)
        {
            var asset = Asset;
            if (asset == null || string.IsNullOrEmpty(shapeId)) return false;
            if (!asset.TryLocate(shapeId, out int layerIndex, out int shapeIndex)) return false;

            var before = asset.Clone();
            if (!asset.RemoveShape(shapeId)) return false;   // 门面：锁定/图层锁拒绝
            PushSnapshot("删除图元", before);
            if (string.Equals(SelectedShapeId, shapeId, StringComparison.Ordinal)) SelectedShapeId = null;
            return true;
        }

        /// <summary>在同一图层内上移/下移（delta = -1 上移 / +1 下移）。</summary>
        public bool MoveShape(string? shapeId, int delta)
        {
            var asset = Asset;
            if (asset == null || string.IsNullOrEmpty(shapeId) || delta == 0) return false;
            if (!asset.TryLocate(shapeId, out int layerIndex, out int shapeIndex)) return false;

            var shapes = asset.Layers[layerIndex].Shapes;
            int target = shapeIndex + delta;
            if (target < 0 || target >= shapes.Count) return false;

            var before = asset.Clone();
            (shapes[shapeIndex], shapes[target]) = (shapes[target], shapes[shapeIndex]);
            PushSnapshot(delta < 0 ? "图元上移" : "图元下移", before);
            return true;
        }

        /// <summary>
        /// 当前活动图层（新增图元落到这里）。
        /// <para>为 0 表示第一个图层；越界时自动钳制（图层被删/清空后不会指向不存在的图层）。</para>
        /// </summary>
        public int ActiveLayerIndex
        {
            get => _activeLayerIndex;
            set
            {
                var asset = Asset;
                int max = Math.Max(0, (asset?.Layers.Count ?? 1) - 1);
                _activeLayerIndex = Math.Clamp(value, 0, max);
            }
        }

        private int _activeLayerIndex;

        /// <summary>
        /// 不依赖"选中图元"的编辑提交（图层可见性/名称、活动图层等）。
        /// <para>
        /// 为什么要单独一个方法：<see cref="CommitProperty"/> 的委托参数是 <c>CanvasShape</c>，
        /// 且没选中图元时会直接 return —— 拿它改图层属性会**静默失效**（实测：图层可见性点不动）。
        /// </para>
        /// </summary>
        /// <param name="label">命令名。</param>
        /// <param name="apply">就地修改资产（图层级）。</param>
        public void CommitEdit(string label, Action apply)
        {
            var asset = Asset;
            if (asset == null || apply == null) return;

            var before = asset.Clone();
            apply();
            PushSnapshot(label, before);
        }

        /// <summary>属性面板的一次提交（一次撤销单元）。</summary>
        /// <param name="label">命令名。</param>
        /// <param name="apply">就地修改选中图元。</param>
        public void CommitProperty(string label, Action<CanvasShape> apply)
        {
            var asset = Asset;
            var shape = SelectedShape;
            if (asset == null || shape == null || apply == null) return;

            var before = asset.Clone();
            apply(shape);
            PushSnapshot(label, before);
        }

        /// <summary>拖拽开始：抓快照（不产生撤销单元）。</summary>
        public void BeginGesture()
        {
            var asset = Asset;
            _gestureBefore = asset?.Clone();
            // 拖拽期间每帧都会 Invalidate：用批处理把通知合并成一次（Revision 仍每次涨）
            _gestureScope = asset?.BatchScope("拖拽图元");
        }

        /// <summary>拖拽中：就地平移选中图元（不入撤销栈）。</summary>
        public void UpdateGesture(Vector2 localDelta, bool wholeSelection = false)
        {
            if (_gestureBefore == null) return;
            // 非有限位移一律丢弃：写进 Transform 会让矩阵退化，图元"锁死"在原点
            if (!float.IsFinite(localDelta.X) || !float.IsFinite(localDelta.Y)) return;

            // 默认**只移动被抓取的那个**（= 主选）：选中整组时也要能逐个调整成员；
            // 需要整组一起动时按住 Alt 拖（wholeSelection = true）。
            if (wholeSelection)
            {
                List<CanvasShape> shapes = ResolveSelectedShapes();
                if (shapes.Count == 0) return;
                foreach (CanvasShape shape in shapes) shape.Translate(localDelta);
            }
            else
            {
                CanvasShape? primary = SelectedShape;
                if (primary == null) return;
                primary.Translate(localDelta);
            }
            MarkUnsaved();
        }

        /// <summary>拖拽结束：整段位移 = 一个撤销单元。</summary>
        public void EndGesture(bool commit = true)
        {
            _gestureScope?.Dispose();
            _gestureScope = null;

            var before = _gestureBefore;
            _gestureBefore = null;
            if (!commit || before == null) return;

            var asset = Asset;
            if (asset == null) return;
            PushSnapshot("拖拽图元", before);
        }

        /// <summary>把当前资产写到 <c>Content</c> 下同名路径（不存在则新建 <c>Content/Canvas/&lt;name&gt;.cvsh</c>）。</summary>
        /// <returns>成功返回 null；失败返回错误文案。</returns>
        public string? Save()
        {
            var asset = Asset;
            if (asset == null) return "没有可保存的矢量内容";
            string? name = AssetName;
            if (string.IsNullOrWhiteSpace(name)) return "节点未绑定资产名";

            string path = ResolveAssetPath(name!);
            string? error = CanvasShapeAssetWriter.SaveToFile(asset, path);
            if (error != null) return error;

            _unsaved = null;
            _app.NotifyAssetChanged(name!);
            return null;
        }

        /// <summary>放弃未保存改动（回到磁盘内容）。</summary>
        public void Discard()
        {
            var node = Node;
            _unsaved = null;
            _gestureBefore = null;
            if (node == null) return;

            _assetRef = null;
            // 重新按名字装载（force 让同名资产也重读磁盘）
            SceneAssets.SceneCanvasBinder.BindOne(_app, node, null, force: true);
            _assetRef = node.ShapeAsset;
        }

        /// <summary>资产绝对路径：已存在的资产用其 Uri，否则落到 <c>Content/Canvas/&lt;name&gt;.cvsh</c>。</summary>
        public string ResolveAssetPath(string name)
        {
            var entry = _app.Catalog?.Find(name);
            if (entry != null && !string.IsNullOrEmpty(entry.Uri)) return entry.Uri;

            string contentDir = _app.Project?.ContentDir ?? AppContext.BaseDirectory;
            return Path.Combine(contentDir, "Canvas", name + ".cvsh");
        }

        /// <summary>新增图层（一次撤销单元）。</summary>
        /// <param name="name">图层名。</param>
        public void AddLayer(string name)
        {
            var asset = Asset;
            if (asset == null) return;
            var before = asset.Clone();
            asset.Layers.Add(new CanvasShapeLayer { Name = name });
            PushSnapshot("新增图层", before);
        }

        /// <summary>记为脏（不发撤销单元，只更新未保存快照；供"拖拽中/输入中"的即时编辑使用）。</summary>
        public void MarkDirty() => MarkUnsaved();

        /// <summary>记为脏（不发撤销单元，只更新未保存快照）。</summary>
        private void MarkUnsaved()
        {
            var asset = Asset;
            if (asset != null)
            {
                asset.Invalidate();      // 修订号由资产持有
                _unsaved = asset.Clone();
            }
        }

        /// <summary>推送一个"整份快照"撤销命令。</summary>
        private void PushSnapshot(string label, CanvasShapeAsset before)
        {
            var asset = Asset;
            if (asset == null) return;

            var after = asset.Clone();
            _unsaved = after.Clone();
            _assetRef = asset;
            SnapshotCount++;   // 诊断：拖拽手势期间不得增长（性能/撤销粒度断言）

            _app.Commands?.Push(new CanvasSnapshotCommand(label, this, before, after));
        }

        /// <summary>
        /// 应用一份快照（撤销/重做/命令 Do 共用）：
        /// 换实例的同时把会话的 <c>_assetRef</c> / <c>_unsaved</c> 对齐 ——
        /// 否则下一次访问 <see cref="Asset"/> 会把旧脏快照"重放"上去，把撤销结果覆盖掉。
        /// </summary>
        internal void ApplySnapshot(CanvasShapeAsset snapshot)
        {
            var node = Node;
            if (node == null || snapshot == null) return;

            var copy = snapshot.Clone();
            node.SetShapeAsset(copy);
            _assetRef = copy;
            _unsaved = copy.Clone();
        }

        /// <summary>整份快照撤销命令：Do/Undo 都通过会话应用，保证会话状态与实况一致。</summary>
        private sealed class CanvasSnapshotCommand : IEditorCommand
        {
            private readonly CanvasEditSession _session;
            private readonly CanvasShapeAsset _before;
            private readonly CanvasShapeAsset _after;

            public CanvasSnapshotCommand(string name, CanvasEditSession session,
                CanvasShapeAsset before, CanvasShapeAsset after)
            {
                Name = name;
                _session = session;
                _before = before;
                _after = after;
            }

            public string Name { get; }

            public void Do() => _session.ApplySnapshot(_after);

            public void Undo() => _session.ApplySnapshot(_before);
        }
    }
}
