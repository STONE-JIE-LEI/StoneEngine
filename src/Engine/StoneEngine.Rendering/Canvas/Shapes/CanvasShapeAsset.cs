using Microsoft.Xna.Framework;
using StoneEngine.Core;
using System;
using System.Collections.Generic;
using System.Threading;

namespace StoneEngine.Rendering.Canvas
{
    /// <summary>
    /// 画布图层：一级分组（不做嵌套），承载一组有序图元。
    /// <para>绘制顺序 = 图层数组顺序 × 图层内图元数组顺序（<c>SpriteSortMode.Immediate</c> 下不支持深度排序）。</para>
    /// </summary>
    public sealed class CanvasShapeLayer
    {
        /// <summary>图层名（编辑器清单显示）。</summary>
        public string Name { get; set; } = "Layer";

        /// <summary>是否可见（不可见图层不绘制、不拾取）。</summary>
        public bool Visible { get; set; } = true;

        /// <summary>是否锁定（锁定后编辑器禁止在视口拖拽其中的图元）。</summary>
        public bool Locked { get; set; }

        /// <summary>图层内图元（数组顺序即绘制顺序）。</summary>
        public List<CanvasShape> Shapes { get; } = new();
    }

    /// <summary>
    /// 画布矢量内容资产：可编辑图元的容器（对应 <c>Content/**/*.cvsh</c>）。
    /// <para>
    /// 纯数据 + 几何，不含任何编辑器概念（选中/脏标记）。实例由 <see cref="CanvasNode"/> 持有
    /// （与 <c>TileMap.Data</c> 同构），编辑器会话直接就地修改它 —— 所以"编辑即可见"不需要烘焙。
    /// </para>
    /// </summary>
    public sealed class CanvasShapeAsset
    {
        /// <summary>资产格式版本（写盘时置首行）。</summary>
        public const int CurrentVersion = 4;

        /// <summary>资产名（Content 相对路径去扩展名）。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>设计尺寸（可选；为空时取图元并集）。用于编辑器参考框与 Screen 模式对齐。</summary>
        public Vector2? DesignSize { get; set; }

        /// <summary>
        /// 纹理 → 九宫格四边宽度的<b>记忆表</b>（按纹理资产名）。
        /// <para>
        /// 九宫格是"这张图怎么切"的规则：切换图元纹理时，把旧纹理的规则存进来、把新纹理的规则取出去，
        /// 这样同一张纹理在不同图元上共享同一套切分参数（换回去也能恢复）。运行时/脚本同样可读写。
        /// </para>
        /// </summary>
        public Dictionary<string, NineSliceBorder> NineSliceRules { get; } =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// 烘焙/预览的背景色（<b>属于内容外观</b>，随资产保存）。
        /// 默认深灰而非透明：棋盘格背景会让"图元边界"与"背景"混在一起，也不符合专业软件的单色底习惯。
        /// </summary>
        public Color BackgroundColor { get; set; } = new Color(32, 32, 36, 255);

        /// <summary>图层列表（数组顺序即绘制顺序）。</summary>
        public List<CanvasShapeLayer> Layers { get; } = new();

        /// <summary>
        /// 内容修订号（<b>全局单调戳</b>）：任何写入后递增，供烘焙缓存/脏判使用。
        /// <para>
        /// 为什么用全局戳而不是"每实例 +1 计数"：<c>CanvasEditSession.ApplySnapshot</c> 会换掉整个资产实例，
        /// 新实例从 0 计数会与旧缓存键撞车 ⇒ 缓存命中脏数据。全局戳 + 缓存键含实例身份，双重保险。
        /// </para>
        /// </summary>
        public int Revision { get; private set; }

        private static int _revisionSeed;
        private int _batchDepth;
        private bool _pendingNotify;

        /// <summary>内容变化通知（烘焙/缓存/编辑器脏判订阅）。批处理期间会合并为一次。</summary>
        public event Action<CanvasShapeAsset>? Changed;

        /// <summary>
        /// 标记内容已变（递增 <see cref="Revision"/> 并通知）。
        /// <para>
        /// <b>直接改 <c>Layers[i].Shapes</c> 或图元字段是允许的，但必须调一次本方法</b>，
        /// 否则修订号不变 ⇒ 烘焙/缓存认为内容没变、不刷新。
        /// </para>
        /// </summary>
        public void Invalidate()
        {
            Revision = Interlocked.Increment(ref _revisionSeed);
            if (_batchDepth > 0) { _pendingNotify = true; return; }
            Changed?.Invoke(this);
        }

        /// <summary>
        /// 批处理作用域：期间多次 <see cref="Invalidate"/> 只发一次 <see cref="Changed"/>
        /// （<see cref="Revision"/> 仍然每次都涨，避免漏掉中间态）。
        /// <para>拖拽这类"每帧改一次"的场景用它，避免订阅方每帧重建缓存。</para>
        /// </summary>
        public IDisposable BatchScope(string label)
        {
            _batchDepth++;
            return new BatchHandle(this);
        }

        private void EndBatch()
        {
            if (--_batchDepth > 0) return;
            if (!_pendingNotify) return;
            _pendingNotify = false;
            Changed?.Invoke(this);
        }

        private sealed class BatchHandle : IDisposable
        {
            private CanvasShapeAsset? _owner;
            public BatchHandle(CanvasShapeAsset owner) => _owner = owner;
            public void Dispose()
            {
                var owner = _owner;
                _owner = null;
                owner?.EndBatch();
            }
        }

        // ===== 写入门面（运行时脚本与编辑器共用；唯一写入点）=====

        /// <summary>加入图元（<paramref name="layerIndex"/> = -1 表示最后一层，<paramref name="shapeIndex"/> = -1 表示追加）。</summary>
        public CanvasShape AddShape(CanvasShape shape, int layerIndex = -1, int shapeIndex = -1)
        {
            if (shape == null) throw new ArgumentNullException(nameof(shape));
            if (string.IsNullOrEmpty(shape.Id)) shape.Id = Guid.NewGuid().ToString("N");

            if (layerIndex < 0 || layerIndex >= Layers.Count) layerIndex = Layers.Count - 1;
            if (layerIndex < 0) { EnsureLayer(); layerIndex = 0; }

            List<CanvasShape> shapes = Layers[layerIndex].Shapes;
            if (shapeIndex < 0 || shapeIndex > shapes.Count) shapes.Add(shape);
            else shapes.Insert(shapeIndex, shape);

            Invalidate();
            return shape;
        }

        /// <summary>删除图元（锁定/图层锁定时拒绝，除非 <paramref name="force"/>）。</summary>
        public bool RemoveShape(string? id, bool force = false)
        {
            if (!TryLocate(id, out int layerIndex, out int shapeIndex)) return false;
            var shape = Layers[layerIndex].Shapes[shapeIndex];
            if (!force && !IsEditable(shape)) return false;

            Layers[layerIndex].Shapes.RemoveAt(shapeIndex);
            Invalidate();
            return true;
        }

        // ==================== 批量门面（脚本 / 运行时批量操作） ====================
        // 设计原则：**批量只是循环 + 一次通知**，规则（锁定/图层锁）与单个方法完全一致，
        // 不做"批量特例"。脚本侧建议再套 BatchScope 把 Changed 合并成一次。

        /// <summary>
        /// 批量删除（返回实际删除数；被锁定/图层锁拒绝的计入失败、不抛）。
        /// </summary>
        /// <param name="ids">图元 Id 集合。</param>
        /// <param name="force">true = 忽略图元锁/图层锁（脚本逃生门）。</param>
        public int RemoveShapes(IEnumerable<string?>? ids, bool force = false)
        {
            if (ids == null) return 0;
            int removed = 0;
            foreach (string? id in ids)
            {
                if (string.IsNullOrEmpty(id)) continue;
                if (RemoveShape(id, force)) removed++;
            }
            return removed;
        }

        /// <summary>批量设置可见性（返回实际改动数）。不可见图元不绘制、不拾取。</summary>
        public int SetVisibleMany(IEnumerable<string?>? ids, bool visible)
        {
            if (ids == null) return 0;
            int changed = 0;
            foreach (string? id in ids)
            {
                if (string.IsNullOrEmpty(id)) continue;
                if (SetVisible(id, visible)) changed++;
            }
            return changed;
        }

        /// <summary>批量设置锁定（返回实际改动数）。锁定后门面写入会被拒绝。</summary>
        public int SetLockedMany(IEnumerable<string?>? ids, bool locked)
        {
            if (ids == null) return 0;
            int changed = 0;
            foreach (string? id in ids)
            {
                if (string.IsNullOrEmpty(id)) continue;
                if (SetLocked(id, locked)) changed++;
            }
            return changed;
        }

        /// <summary>批量移动到指定图层（返回成功数；顺序按传入顺序追加）。</summary>
        public int MoveToLayerMany(IEnumerable<string?>? ids, int layerIndex, bool force = false)
        {
            if (ids == null || layerIndex < 0 || layerIndex >= Layers.Count) return 0;
            int moved = 0;
            foreach (string? id in ids)
            {
                if (string.IsNullOrEmpty(id)) continue;
                var shape = FindShape(id);
                if (shape == null) continue;
                if (!force && !IsEditable(shape)) continue;
                if (MoveToLayer(id, layerIndex)) moved++;
            }
            return moved;
        }

        /// <summary>同层内重排（-1 上移 / +1 下移）。</summary>
        public bool MoveOrder(string? id, int delta)
        {
            if (delta == 0 || !TryLocate(id, out int layerIndex, out int shapeIndex)) return false;

            List<CanvasShape> shapes = Layers[layerIndex].Shapes;
            var shape = shapes[shapeIndex];
            if (!IsEditable(shape)) return false;

            int target = shapeIndex + delta;
            if (target < 0 || target >= shapes.Count) return false;

            shapes.RemoveAt(shapeIndex);
            shapes.Insert(target, shape);
            Invalidate();
            return true;
        }

        /// <summary>跨图层移动。</summary>
        public bool MoveToLayer(string? id, int layerIndex, int shapeIndex = -1)
        {
            if (!TryLocate(id, out int fromLayer, out int fromIndex)) return false;
            if (layerIndex < 0 || layerIndex >= Layers.Count) return false;

            var shape = Layers[fromLayer].Shapes[fromIndex];
            if (!IsEditable(shape)) return false;

            Layers[fromLayer].Shapes.RemoveAt(fromIndex);

            List<CanvasShape> target = Layers[layerIndex].Shapes;
            if (shapeIndex < 0 || shapeIndex > target.Count) target.Add(shape);
            else target.Insert(shapeIndex, shape);

            Invalidate();
            return true;
        }

        /// <summary>新增图层（<paramref name="index"/> = -1 追加到末尾）。</summary>
        public CanvasShapeLayer AddLayer(string name, int index = -1)
        {
            var layer = new CanvasShapeLayer
            {
                Name = string.IsNullOrWhiteSpace(name) ? $"Layer{Layers.Count + 1}" : name,
            };
            if (index < 0 || index > Layers.Count) Layers.Add(layer);
            else Layers.Insert(index, layer);

            Invalidate();
            return layer;
        }

        /// <summary>删除图层（<b>保留至少一层</b>，避免出现"无从添加图元"的空资产）。</summary>
        public bool RemoveLayer(int index)
        {
            if (Layers.Count <= 1) return false;
            if (index < 0 || index >= Layers.Count) return false;

            Layers.RemoveAt(index);
            Invalidate();
            return true;
        }

        /// <summary>
        /// 图元是否可写：图元自身未锁 && 所在图层未锁。
        /// <para>编辑器的"锁定"和脚本的"拒绝写入"共用这一条判定，语义不会分叉。</para>
        /// </summary>
        public bool IsEditable(CanvasShape? shape)
        {
            if (shape == null) return false;
            if (shape.Locked) return false;
            if (TryLocate(shape.Id, out int layerIndex, out _) && Layers[layerIndex].Locked) return false;
            return true;
        }

        /// <summary>
        /// 把全部内容整体平移，使<b>内容包围盒中心落在局部原点</b>（= 节点位置 = 烘焙区域中心）。
        /// <para>
        /// 为什么需要：烘焙区域恒以原点为中心对称扩展，但内容可能因为逐步添加而偏向一侧 ——
        /// 这时 Gizmo 仍在区域中心，可用户看到的是"框（内容包围盒）的中心不是 Gizmo"。
        /// 本方法一键把内容摆正，之后两者重合。
        /// </para>
        /// </summary>
        /// <returns>有内容且发生了平移返回 true；空内容返回 false。</returns>
        public bool CenterContent()
        {
            var bounds = GetLocalBounds();
            if (bounds.IsEmpty) return false;

            var offset = new Vector2(
                -(bounds.X + bounds.Width * 0.5f),
                -(bounds.Y + bounds.Height * 0.5f));
            if (offset == Vector2.Zero) return true;

            foreach (var shape in EnumerateAll()) shape.Translate(offset);
            Invalidate();
            return true;
        }

        /// <summary>设置图元锁定。</summary>
        public bool SetLocked(string? id, bool locked)
        {
            var shape = FindShape(id);
            if (shape == null) return false;
            if (shape.Locked == locked) return true;

            shape.Locked = locked;
            Invalidate();
            return true;
        }

        /// <summary>设置图元可见性。</summary>
        public bool SetVisible(string? id, bool visible)
        {
            var shape = FindShape(id);
            if (shape == null) return false;
            if (shape.Visible == visible) return true;

            shape.Visible = visible;
            Invalidate();
            return true;
        }

        /// <summary>是否没有任何图元。</summary>
        public bool IsEmpty
        {
            get
            {
                foreach (var layer in Layers)
                    if (layer.Shapes.Count > 0) return false;
                return true;
            }
        }

        /// <summary>全部图元（含不可见；编辑器清单用）。</summary>
        public IEnumerable<CanvasShape> EnumerateAll()
        {
            foreach (var layer in Layers)
                foreach (var shape in layer.Shapes)
                    yield return shape;
        }

        /// <summary>可绘制图元（过滤不可见图层/图元，按绘制顺序）。</summary>
        public IEnumerable<CanvasShape> EnumerateDrawable()
        {
            foreach (var layer in Layers)
            {
                if (!layer.Visible) continue;
                foreach (var shape in layer.Shapes)
                    if (shape.Visible) yield return shape;
            }
        }

        /// <summary>内容包围盒（全部可见图元并集；空资产返回 <see cref="RectangleF.Empty"/>）。</summary>
        public RectangleF GetLocalBounds()
        {
            var bounds = RectangleF.Empty;
            foreach (var shape in EnumerateDrawable())
                bounds = CanvasShapeGeometry.Union(bounds, shape.GetBounds());
            return bounds;
        }

        /// <summary>设计尺寸 → 实际用于对齐的尺寸（未声明时回退内容包围盒）。</summary>
        public Vector2 GetDesignSize()
        {
            if (DesignSize.HasValue && DesignSize.Value.X > 0f && DesignSize.Value.Y > 0f)
                return DesignSize.Value;
            var b = GetLocalBounds();
            return new Vector2(b.Width, b.Height);
        }

        /// <summary>
        /// 拾取：从<b>最后画的</b>图元往前找（与绘制顺序一致，上层优先）。
        /// </summary>
        /// <param name="local">画布局部坐标。</param>
        /// <param name="tolerance">局部空间容差。</param>
        /// <param name="hit">命中的图元（未命中为 null）。</param>
        /// <returns>是否命中。</returns>
        public bool HitTest(Vector2 local, float tolerance, out CanvasShape? hit)
        {
            for (int li = Layers.Count - 1; li >= 0; li--)
            {
                var layer = Layers[li];
                if (!layer.Visible) continue;
                for (int si = layer.Shapes.Count - 1; si >= 0; si--)
                {
                    var shape = layer.Shapes[si];
                    if (!shape.Visible) continue;
                    if (!shape.HitTestWorld(local, tolerance)) continue;
                    hit = shape;
                    return true;
                }
            }
            hit = null;
            return false;
        }

        /// <summary>按 Id 查找图元（编辑器选中态用 Id，重排/快照替换后仍稳定）。</summary>
        public CanvasShape? FindShape(string? id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var shape in EnumerateAll())
                if (string.Equals(shape.Id, id, StringComparison.Ordinal)) return shape;
            return null;
        }

        /// <summary>按 Id 定位图元所在图层与索引。</summary>
        public bool TryLocate(string? id, out int layerIndex, out int shapeIndex)
        {
            layerIndex = -1;
            shapeIndex = -1;
            if (string.IsNullOrEmpty(id)) return false;
            for (int li = 0; li < Layers.Count; li++)
            {
                var shapes = Layers[li].Shapes;
                for (int si = 0; si < shapes.Count; si++)
                {
                    if (!string.Equals(shapes[si].Id, id, StringComparison.Ordinal)) continue;
                    layerIndex = li;
                    shapeIndex = si;
                    return true;
                }
            }
            return false;
        }

        /// <summary>确保至少有一个图层（空资产/新资产用）。</summary>
        public CanvasShapeLayer EnsureLayer(string name = "Layer")
        {
            if (Layers.Count == 0) Layers.Add(new CanvasShapeLayer { Name = name });
            return Layers[^1];
        }

        /// <summary>深拷贝（撤销快照用）。</summary>
        public CanvasShapeAsset Clone()
        {
            var copy = new CanvasShapeAsset { Name = Name, DesignSize = DesignSize, BackgroundColor = BackgroundColor };
            foreach (var layer in Layers)
            {
                var lc = new CanvasShapeLayer { Name = layer.Name, Visible = layer.Visible, Locked = layer.Locked };
                foreach (var shape in layer.Shapes) lc.Shapes.Add(shape.CloneWithBase());
                copy.Layers.Add(lc);
            }
            return copy;
        }

        /// <summary>创建带一个空图层的新资产。</summary>
        public static CanvasShapeAsset CreateDefault(string name)
        {
            var asset = new CanvasShapeAsset { Name = name };
            asset.Layers.Add(new CanvasShapeLayer { Name = "Layer" });
            return asset;
        }
    }
}
