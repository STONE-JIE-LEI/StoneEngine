using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StoneEngine.Rendering.Canvas;
using System;
using System.Collections.Generic;
using XnaButtonState = Microsoft.Xna.Framework.Input.ButtonState;
using XnaRectangleF = StoneEngine.Core.RectangleF;

namespace StoneEngine.Editor.CanvasEdit
{
    /// <summary>
    /// 画布内容编辑控制器：手柄拖拽（改单条边/控制点）→ 图元整体平移。
    /// <para>
    /// <b>拾取优先级</b>：选中图元的手柄 &gt; 图元本体 &gt; 未命中（交给正常节点拾取）。
    /// 手柄永远比本体"更小更准"，所以必须先判 —— 否则角点拖拽会被本体命中吃掉。
    /// </para>
    /// <para>
    /// <b>一次拖拽 = 一个撤销单元</b>：按下 <c>BeginGesture</c>（抓快照）、拖动只 <c>MarkDirty</c>、
    /// 抬起 <c>EndGesture</c>（推一次快照命令）。手柄与整体平移共用这条协议。
    /// </para>
    /// <para>
    /// 吸附按"累计位移"计算（<see cref="_appliedTotal"/>），不是逐帧增量 —— 否则吸附会随帧抖动、
    /// 且松手位置与视觉位置不一致。
    /// </para>
    /// </summary>
    public sealed class CanvasEditController
    {
        private readonly EditorApp _app;
        private readonly List<CanvasSnapGuide> _guides = new();

        private bool _dragging;
        private bool _handleDragging;
        private bool _leftPrev;
        private bool _rightPrev;

        /// <summary>本次拖拽是否移动整个选中集（Alt 拖 = true；默认只移动被抓取的那个）。</summary>
        private bool _dragWhole;

        /// <summary>正在拖拽旋转手柄。</summary>
        private bool _rotating;
        private Vector2 _rotCenter;
        private float _rotStartAngle;
        private float _rotStartRotation;

        /// <summary>上次左键按下的时间/位置（双击判定：350ms + 2 倍容差内）。</summary>
        private long _lastClickTicks = long.MinValue / 2;
        private Vector2 _lastClickLocal;

        /// <summary>本次拖拽真正会移动的图元 Id（吸附时要把它们排除，其它选中成员仍是合法目标）。</summary>
        private readonly HashSet<string> _dragMoveIds = new(StringComparer.Ordinal);
        private bool _scopeWasActive;

        private Vector2 _dragStartLocal;
        private Vector2 _appliedTotal;
        private XnaRectangleF _dragStartBounds;

        /// <summary>
        /// 本次拖拽的吸附目标（锚点，局部坐标）。**手势开始时构建一次**，拖动中不再遍历资产
        /// —— 每帧重建在 1000 图元上就是每帧 O(N) 的锚点收集（性能红线）。
        /// </summary>
        private readonly List<Vector2> _snapTargets = new();

        /// <summary>上次构建目标集时拖拽包围盒的中心（用于"移动够远才重算"）。</summary>
        private Vector2 _targetsBuildCenter;

        /// <summary>上次构建目标集使用的邻近半径。</summary>
        private float _targetsBuildMargin;

        /// <summary>诊断：累计"重建吸附目标"次数（性能断言：一次拖拽只允许 +1）。</summary>
        public static int LastSnapTargetBuilds { get; private set; }

        private int _handleIndex = -1;
        private CanvasHandleKind _handleKind;

        /// <summary>构造控制器。</summary>
        /// <param name="app">编辑器应用。</param>
        public CanvasEditController(EditorApp app) => _app = app ?? throw new ArgumentNullException(nameof(app));

        /// <summary>是否正在拖拽（整体或手柄）。</summary>
        public bool IsDragging => _dragging || _handleDragging || _rotating;

        /// <summary>
        /// 本帧命中的对齐线（叠加层绘制用）。
        /// <para>
        /// <b>只在拖拽中暴露</b>：否则松手后残留的最后一次对齐线会一直挂在视口里
        /// （用户看到的是"满屏橙线"，实际是历史帧没清）。
        /// </para>
        /// </summary>
        public IReadOnlyList<CanvasSnapGuide> Guides
            => IsDragging ? _guides : Array.Empty<CanvasSnapGuide>();

        /// <summary>
        /// 本次拖拽的吸附目标锚点（<b>供叠加层可视化</b>：用户要能看见"能吸到哪"，
        /// 否则吸附生效了也像没生效）。非拖拽时返回空。
        /// </summary>
        public IReadOnlyList<Vector2> SnapTargets
            => IsDragging ? _snapTargets : Array.Empty<Vector2>();

        /// <summary>本帧真正命中的目标锚点（没有命中 = null）。</summary>
        public Vector2? HitAnchor { get; private set; }

        /// <summary>每帧驱动（输入链第二位：作用域守卫之后、视口拾取与 Gizmo 之前）。</summary>
        public void Update()
        {
            var mouse = Mouse.GetState();
            bool left = mouse.LeftButton == XnaButtonState.Pressed;

            if (!_app.Scope.IsCanvasContent)
            {
                CancelDrag();
                _scopeWasActive = false;
                _leftPrev = left;
                return;
            }

            // ★ UI 盖在视口上（检查器 popup / 内联面板 / 悬浮窗）：画布一律不处理输入。
            //   否则会出现"点面板上的按钮，画布里的图元也被改/被新建"的穿透（实测反馈）。
            //   判据用编辑器已有的语义：光标在视口矩形内、但视口已不被认为"悬停" ⇒ 有 UI 压在上面。
            if (_app.IsMouseInsideViewportRect && !_app.IsMouseOverViewport)
            {
                CancelDrag();
                _scopeWasActive = false;
                _leftPrev = left;
                _rightPrev = mouse.RightButton == XnaButtonState.Pressed;
                return;
            }

            // 进入作用域的那一帧整块跳过：双击的第二下不该立刻开始拖
            if (!_scopeWasActive)
            {
                _scopeWasActive = true;
                _leftPrev = left;
                return;
            }

            var session = _app.ActiveCanvasSession;
            var node = session?.Node;
            var asset = session?.Asset;
            var camera = _app.EditScene?.EditorCamera;
            if (session == null || node == null || asset == null || camera == null)
            {
                CancelDrag();
                _leftPrev = left;
                return;
            }

            Vector2? viewPoint = _app.ScreenToViewportLocal(new Vector2(mouse.X, mouse.Y));
            if (viewPoint == null)
            {
                if (IsDragging) session.EndGesture();
                ResetDragState();
                _leftPrev = left;
                return;
            }

            var view = CanvasViewTransform.For(node, camera);

            // —— 按下：手柄优先，其次图元本体 ——
            if (left && !_leftPrev)
            {
                Vector2 local = view.ViewToLocal(viewPoint.Value);
                float tolerance = view.ViewToLocalLength(6f);
                _guides.Clear();

                // ===== 旋转手柄（在包围盒外接圆外侧，优先于顶点/角点判定）=====
                if (session.SelectedShape is { } rShape && session.SelectedCount > 0)
                {
                    Vector2 rHandle = RotateHandleLocal(rShape, view);
                    if (Vector2.Distance(local, rHandle) <= view.ViewToLocalLength(9f))
                    {
                        // 旋转也要有吸附目标（角度对齐到其它图元的锚点方向）
                        _dragMoveIds.Clear();
                        _dragMoveIds.Add(rShape.Id);
                        BuildSnapTargets(asset, rShape.GetBounds());

                        session.BeginGesture();
                        _rotating = true;
                        _rotCenter = rShape.RotationCenter;
                        _rotStartAngle = MathF.Atan2(local.Y - _rotCenter.Y, local.X - _rotCenter.X);
                        _rotStartRotation = rShape.Rotation;
                        StoneEngine.Core.DebugLog.Info($"[画布] 开始旋转：{rShape.Id} 当前 {rShape.Rotation:0.#}°");
                        _leftPrev = left;
                        return;
                    }
                }


                // ===== 顶点编辑（折线 / 多边形 / 曲线）=====
                // ① Alt+点顶点 = 删除该顶点；② 双击线段 = 在投影点插入顶点。
                //    两条都只在"主选就是这个图元"时生效，避免误伤别的图元。
                KeyboardState vkeys = Keyboard.GetState();
                bool vAlt = vkeys.IsKeyDown(Microsoft.Xna.Framework.Input.Keys.LeftAlt)
                         || vkeys.IsKeyDown(Microsoft.Xna.Framework.Input.Keys.RightAlt);
                long nowTicks = Environment.TickCount64;
                bool vDoubleClick = nowTicks - _lastClickTicks <= 350
                                    && Vector2.Distance(local, _lastClickLocal) <= tolerance * 2f;
                _lastClickTicks = nowTicks;
                _lastClickLocal = local;

                if (session.SelectedShape is { } vShape && CanvasVertexEdit.Supports(vShape))
                {
                    if (vAlt && CanvasHandleProvider.Supports(vShape)
                        && TryPickHandle(vShape, local, tolerance, out int vIndex, out CanvasHandle vHandle)
                        && vHandle.Kind == CanvasHandleKind.Vertex)
                    {
                        bool removed = session.RemoveVertex(vShape.Id, vIndex);
                        StoneEngine.Core.DebugLog.Info(
                            $"[画布] 删除顶点：第 {vIndex} 个 → {(removed ? "成功" : "被拒绝（低于下限/锁定）")}");
                        _leftPrev = left;
                        return;
                    }

                    if (vDoubleClick
                        && CanvasVertexEdit.TryFindNearestSegment(vShape, local, out int vAfter, out Vector2 vPoint, out float vDist)
                        && vDist <= tolerance * 2f)
                    {
                        bool inserted = session.InsertVertex(vShape.Id, vAfter, vPoint);
                        StoneEngine.Core.DebugLog.Info(
                            $"[画布] 插入顶点：第 {vAfter + 1} 位 → {(inserted ? "成功" : "被拒绝（锁定）")}");
                        _leftPrev = left;
                        return;
                    }
                }

                if (session.SelectedShape is { } selected
                    && CanvasHandleProvider.Supports(selected)
                    && TryPickHandle(selected, ToShapeLocal(selected, local), tolerance, out int handleIndex, out CanvasHandle handle))
                {
                    session.BeginGesture();
                    _handleDragging = true;
                    _handleIndex = handleIndex;
                    _handleKind = handle.Kind;
                    _dragStartLocal = local;
                    _dragStartBounds = selected.GetLocalBounds();
                    _appliedTotal = Vector2.Zero;
                }
                else if (asset.HitTest(local, tolerance, out var hit) && hit != null)
                {
                    // ★ 修饰键取自 Keyboard，不用 ImGui.GetIO()：本方法在 ImGui 帧之外跑，
                    //   GetIO().KeyCtrl 拿到的可能是旧值/false —— 这就是"Ctrl+点选不中"的实测成因。
                    KeyboardState keys = Keyboard.GetState();
                    bool additive = keys.IsKeyDown(Microsoft.Xna.Framework.Input.Keys.LeftControl) || keys.IsKeyDown(Microsoft.Xna.Framework.Input.Keys.RightControl)
                                 || keys.IsKeyDown(Microsoft.Xna.Framework.Input.Keys.LeftShift) || keys.IsKeyDown(Microsoft.Xna.Framework.Input.Keys.RightShift);
                    bool alreadySelected = session.SelectedShapeIds.Contains(hit.Id);

                    if (additive)
                    {
                        // Ctrl/Shift+点：切换选中（不加手势 —— 点一下不拖不该产生撤销单元）
                        session.ToggleSelect(hit.Id);
                        StoneEngine.Core.DebugLog.Info($"[画布] 切换选中 {hit.Id} → 已选 {session.SelectedCount} 个");
                        _leftPrev = left;
                        return;
                    }

                    if (!alreadySelected)
                    {
                        session.SelectOnly(hit.Id);
                    }
                    else if (!string.Equals(session.SelectedShapeId, hit.Id, StringComparison.Ordinal))
                    {
                        // 已选中但抓的是别的成员：把主选换成它（多选保留，用于整组操作；拖动只动它）
                        session.MakePrimary(hit.Id);
                    }

                    // Alt = 整组移动；否则只移动被抓取的那个（选中整组时也能逐个调整成员）
                    _dragWhole = keys.IsKeyDown(Microsoft.Xna.Framework.Input.Keys.LeftAlt)
                              || keys.IsKeyDown(Microsoft.Xna.Framework.Input.Keys.RightAlt);
                    _dragMoveIds.Clear();
                    if (_dragWhole)
                    {
                        foreach (string id in session.SelectedShapeIds) _dragMoveIds.Add(id);
                    }
                    else
                    {
                        _dragMoveIds.Add(hit.Id);
                    }

                    session.BeginGesture();
                    _dragging = true;
                    _dragStartLocal = local;
                    _dragStartBounds = _dragWhole
                        ? ToLocalRectF(session.SelectionBounds(), hit)
                        : hit.GetBounds();
                    BuildSnapTargets(asset, _dragStartBounds);
                    _appliedTotal = Vector2.Zero;
                    RefreshDragAnchors(session);
                    StoneEngine.Core.DebugLog.Info(
                        $"[画布] 拖拽开始：移动 {_dragMoveIds.Count} 个（Alt 整组={_dragWhole}），" +
                        $"自身锚点 {_dragAnchors.Count} 个，吸附目标 {_snapTargets.Count} 个，" +
                        $"吸附={_app.Flags.CanvasSnapEnabled}，锚点掩码={CanvasSnapEngine.ActiveAnchors}");
                }
            }

            // —— 拖拽旋转手柄：按极角算角度（Shift 吸附 15°）——
            if (_rotating && left)
            {
                CanvasShape? rShape = session.SelectedShape;
                if (rShape != null)
                {
                    Vector2 local = view.ViewToLocal(viewPoint.Value);
                    if (IsFinite(local))
                    {
                        float angle = MathF.Atan2(local.Y - _rotCenter.Y, local.X - _rotCenter.X);
                        float deltaDeg = (angle - _rotStartAngle) * 180f / MathF.PI;
                        float next = NormalizeDegrees(_rotStartRotation + deltaDeg);
                        HitAnchor = null;
                        if (_app.Flags.CanvasSnapEnabled)
                        {
                            KeyboardState rotKeys = Keyboard.GetState();
                            bool shift = rotKeys.IsKeyDown(Microsoft.Xna.Framework.Input.Keys.LeftShift)
                                      || rotKeys.IsKeyDown(Microsoft.Xna.Framework.Input.Keys.RightShift);
                            if (shift)
                            {
                                next = MathF.Round(next / 15f) * 15f;   // Shift = 吸附 15°
                            }
                            else if (CanvasSnapEngine.TrySnapAngle(_rotCenter, next, _snapTargets, 4f,
                                         out float snappedDeg, out Vector2 snappedTarget))
                            {
                                next = snappedDeg;        // 对准某个锚点的方向
                                HitAnchor = snappedTarget;
                            }
                        }
                        rShape.Rotation = NormalizeDegrees(next);
                        session.MarkDirty();
                        RefreshDragAnchors(session);   // 锚点跟着转（吸附目标集是其它图元，不需要重建）
                    }
                }
            }


            // —— 拖动手柄：直接改字段（缩放/端点/顶点）——
            if (_handleDragging && left)
            {
                _guides.Clear();   // ★ 每帧重建：accumulate 会让线越拖越多
                var shape = session.SelectedShape;
                if (shape != null)
                {
                    Vector2 local = view.ViewToLocal(viewPoint.Value);
                    if (!IsFinite(local)) return;   // 脏输入不写进去（NaN 会让矩阵退化、图元锁死）
                    local = ToShapeLocal(shape, local);   // 旋转图元：手柄坐标在未旋转空间里
                    if (_app.Flags.CanvasSnapEnabled && !shape.HasRotation)
                    {
                        float threshold = view.ViewToLocalLength(_app.Flags.CanvasSnapThresholdPx);
                        local = CanvasSnapEngine.SnapPoint(local,
                            CollectSnapTargets(asset, shape), CanvasAreaOf(asset),
                            _app.Flags.CanvasGridStep, threshold, _guides);
                    }
                    CanvasHandleProvider.Apply(shape, new CanvasHandle(local, _handleKind, _handleIndex), local);
                    session.MarkDirty();

                    // 缩放/改顶点时，自身锚点与目标集都要**实时**跟着变：
                    // 否则锚点停在被拖之前的包围盒上，看起来就是"锚点不更新"。
                    RefreshDragAnchors(session);
                    BuildSnapTargets(asset, shape.GetBounds());
                }
            }

            // —— 整体平移：按累计位移吸附（避免逐帧抖动）——
            if (_dragging && left)
            {
                _guides.Clear();   // ★ 同上：每帧重建，不累积
                Vector2 local = view.ViewToLocal(viewPoint.Value);
                if (!IsFinite(local)) return;
                Vector2 total = local - _dragStartLocal;

                var moving = session.SelectedShape;
                HitAnchor = null;
                RefreshDragAnchors(session);                      // 自身锚点随拖拽实时更新
                RefreshSnapTargetsIfMoved(asset, total);          // 靠近集合跟随移动重算
                if (_app.Flags.CanvasSnapEnabled && session.SelectedCount > 0)
                {
                    float threshold = view.ViewToLocalLength(_app.Flags.CanvasSnapThresholdPx);
                    Vector2 raw = total;
                    // 锚点对锚点（矩形中心/圆心/端点/中点/顶点）；目标集在按下时已缓存，这里只做线性比较
                    total = CanvasSnapEngine.SnapMoveByAnchors(_dragStartBounds, total, _snapTargets,
                        _app.Flags.CanvasGridStep, threshold, _guides);
                    if (total != raw) HitAnchor = FindHitAnchor(_dragStartBounds, total, _snapTargets);
                }

                Vector2 step = total - _appliedTotal;
                if (step != Vector2.Zero)
                {
                    // 移动范围在按下时就定了（Alt = 整组；否则只动被抓的那个）
                    session.UpdateGesture(step, _dragWhole);
                    _appliedTotal = total;
                }
            }

            // —— 抬起：整段操作提交为一个撤销单元 ——
            if (IsDragging && !left)
            {
                session.EndGesture();
                ResetDragState();
            }

            // —— 右键：图元上 → 图元菜单；空白烘焙区 → 新建图元菜单 ——
            bool right = mouse.RightButton == XnaButtonState.Pressed;
            if (right && !_rightPrev)
            {
                Vector2 local = view.ViewToLocal(viewPoint.Value);
                float tolerance = view.ViewToLocalLength(6f);
                if (asset.HitTest(local, tolerance, out var hit) && hit != null)
                {
                    if (!session.SelectedShapeIds.Contains(hit.Id)) session.SelectOnly(hit.Id);
                    _app.RequestCanvasContextMenu(CanvasContextMenuKind.Shape);
                }
                else if (InsideBakeArea(asset, local))
                {
                    // 空白处右键 = 在此新建（烘焙范围内才给，避开画布外的死区）
                    _app.RequestCanvasContextMenu(CanvasContextMenuKind.Create);
                }
            }
            _rightPrev = right;

            _leftPrev = left;
        }

        /// <summary>强制结束当前拖拽（切作用域/失焦/离开视口；不产生撤销条目）。</summary>
        public void CancelDrag()
        {
            if (!IsDragging)
            {
                _guides.Clear();
                return;
            }
            _app.ActiveCanvasSession?.EndGesture(commit: false);
            ResetDragState();
        }

        /// <summary>坐标是否有限（NaN/∞ 一律视为脏输入）。</summary>
        private static bool IsFinite(Vector2 v) => float.IsFinite(v.X) && float.IsFinite(v.Y);

        private void ResetDragState()
        {
            _dragging = false;
            _handleDragging = false;
            _rotating = false;
            _handleIndex = -1;
            _handleKind = CanvasHandleKind.None;
            _appliedTotal = Vector2.Zero;
            _guides.Clear();
        }

        /// <summary>角点/端点拾取：返回距离最近且落在容差内的手柄。</summary>
        private static bool TryPickHandle(CanvasShape shape, Vector2 local, float tolerance,
            out int index, out CanvasHandle handle)
        {
            index = -1;
            handle = default;

            int count = CanvasHandleProvider.GetCount(shape);
            float best = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                if (!CanvasHandleProvider.TryGet(shape, i, out var candidate)) continue;
                float distance = Vector2.DistanceSquared(candidate.Local, local);
                if (distance > tolerance * tolerance || distance >= best) continue;
                best = distance;
                index = i;
                handle = candidate;
            }
            return index >= 0;
        }

        /// <summary>对齐目标 = 其他可见图元的内容包围盒。</summary>
        /// <summary>
        /// 构建本次拖拽的吸附目标点集：其它图元的锚点（按类型裁剪） + 画布区域锚点。
        /// **手势开始时调用一次**；拖动中复用（<see cref="LastSnapTargetBuilds"/> 可断言）。
        /// </summary>
        private void BuildSnapTargets(CanvasShapeAsset asset, XnaRectangleF nearArea)
        {
            LastSnapTargetBuilds++;
            float margin = NearMargin();
            CanvasSnapEngine.CollectTargets(asset, _dragMoveIds, _snapTargets,
                CanvasAreaOf(asset), nearArea, margin);
            _targetsBuildCenter = new Vector2(nearArea.X + nearArea.Width * 0.5f, nearArea.Y + nearArea.Height * 0.5f);
            _targetsBuildMargin = margin;

            // 画布区域：4 角 + 4 边中点 + 中心（让内容能吸到"画布中线/边缘"）
            XnaRectangleF? area = CanvasAreaOf(asset);
            if (area is { Width: > 0f, Height: > 0f } r)
            {
                float cx = r.X + r.Width * 0.5f;
                float cy = r.Y + r.Height * 0.5f;
                _snapTargets.Add(new Vector2(r.Left, r.Top));
                _snapTargets.Add(new Vector2(r.Right, r.Top));
                _snapTargets.Add(new Vector2(r.Left, r.Bottom));
                _snapTargets.Add(new Vector2(r.Right, r.Bottom));
                _snapTargets.Add(new Vector2(cx, r.Top));
                _snapTargets.Add(new Vector2(cx, r.Bottom));
                _snapTargets.Add(new Vector2(r.Left, cy));
                _snapTargets.Add(new Vector2(r.Right, cy));
                _snapTargets.Add(new Vector2(cx, cy));
            }
        }

        private static List<XnaRectangleF> CollectSnapTargets(CanvasShapeAsset asset, CanvasShape? exclude)
        {
            var list = new List<XnaRectangleF>();
            foreach (var shape in asset.EnumerateDrawable())
            {
                if (ReferenceEquals(shape, exclude)) continue;
                var bounds = shape.GetLocalBounds();
                if (!bounds.IsEmpty) list.Add(bounds);
            }
            return list;
        }

        /// <summary>
        /// 画布区域（对齐到画布边/中线）。
        /// <para>只在资产显式声明了 <see cref="CanvasShapeAsset.DesignSize"/> 时生效 ——
        /// 否则回退到"内容并集"，而那会随拖动变化 ⇒ 自己吸附自己。</para>
        /// </summary>
        /// <summary>
        /// 找出本帧真正对齐上的目标锚点（用于叠加层高亮）。
        /// 判据：目标的 X 或 Y 与"移动后包围盒的 9 个锚点"之一重合（0.51 局部单位容差）。
        /// </summary>
        private static Vector2? FindHitAnchor(XnaRectangleF bounds, Vector2 delta, List<Vector2> targets)
        {
            float left = bounds.Left + delta.X;
            float right = bounds.Right + delta.X;
            float centerX = left + bounds.Width * 0.5f;
            float top = bounds.Top + delta.Y;
            float bottom = bounds.Bottom + delta.Y;
            float centerY = top + bounds.Height * 0.5f;
            const float eps = 0.51f;

            foreach (Vector2 t in targets)
            {
                if (!float.IsFinite(t.X) || !float.IsFinite(t.Y)) continue;
                bool hitX = MathF.Abs(t.X - left) <= eps || MathF.Abs(t.X - centerX) <= eps || MathF.Abs(t.X - right) <= eps;
                bool hitY = MathF.Abs(t.Y - top) <= eps || MathF.Abs(t.Y - centerY) <= eps || MathF.Abs(t.Y - bottom) <= eps;
                if (hitX || hitY) return t;
            }
            return null;
        }

        /// <summary>选中集的局部包围盒（无选中时退回命中图元的包围盒），整数化后给吸附用。</summary>
        /// <summary>"靠近"的判定距离（局部单位）：至少 24，且不小于吸附阈值的 2 倍（缩放小时也够用）。</summary>
        private float NearMargin()
            => MathF.Max(24f, _app.Flags.CanvasSnapThresholdPx * 3f);

        /// <summary>
        /// 拖拽移动超过半个邻近半径时重算目标集：既保证"靠近才显示/才吸附"跟随移动，
        /// 又不会每帧全量遍历资产（性能断言里 <c>LastSnapTargetBuilds</c> 仍在可控范围）。
        /// </summary>
        private void RefreshSnapTargetsIfMoved(CanvasShapeAsset asset, Vector2 total)
        {
            var cur = new XnaRectangleF(_dragStartBounds.X + total.X, _dragStartBounds.Y + total.Y,
                _dragStartBounds.Width, _dragStartBounds.Height);
            var center = new Vector2(cur.X + cur.Width * 0.5f, cur.Y + cur.Height * 0.5f);
            if (Vector2.Distance(center, _targetsBuildCenter) <= _targetsBuildMargin * 0.5f) return;
            BuildSnapTargets(asset, cur);
        }

        /// <summary>被拖拽图元自己的锚点（随拖拽实时更新；叠加层用它提示"自身锚点"）。</summary>
        public IReadOnlyList<Vector2> DragAnchors => IsDragging ? _dragAnchors : Array.Empty<Vector2>();

        private readonly List<Vector2> _dragAnchors = new();

        /// <summary>刷新被拖拽对象的锚点（每帧调用；选中集通常只有几个图元，成本可忽略）。</summary>
        private void RefreshDragAnchors(CanvasEditSession session)
        {
            _dragAnchors.Clear();
            var buffer = new Vector2[CanvasSnapEngine.MaxAnchorsPerShape];
            foreach (CanvasShape shape in session.ResolveSelectedShapes())
            {
                int count = CanvasSnapEngine.CollectAnchors(shape, buffer);
                for (int i = 0; i < count; i++) _dragAnchors.Add(buffer[i]);
            }
        }

        private static Microsoft.Xna.Framework.Rectangle ToLocalRect(
            Microsoft.Xna.Framework.Rectangle? selectionBounds, CanvasShape fallback)
        {
            if (selectionBounds is { Width: > 0, Height: > 0 } r) return r;
            XnaRectangleF b = fallback.GetLocalBounds();
            return new Microsoft.Xna.Framework.Rectangle(
                (int)MathF.Round(b.X), (int)MathF.Round(b.Y),
                Math.Max(1, (int)MathF.Round(b.Width)), Math.Max(1, (int)MathF.Round(b.Height)));
        }

        /// <summary>角度归一化到 (-180,180]。</summary>
        private static float NormalizeDegrees(float degrees)
        {
            if (!float.IsFinite(degrees)) return 0f;
            float d = degrees % 360f;
            if (d > 180f) d -= 360f;
            if (d <= -180f) d += 360f;
            return d;
        }

        /// <summary>旋转手柄距包围盒外接圆的屏幕像素间距。</summary>
        public const float RotateHandlePaddingPx = 26f;

        /// <summary>
        /// 旋转手柄的局部坐标：从中心沿"形状自身的上方向"外移（跟着旋转走）。
        /// 叠加层与拾取共用这一处，避免两边算的不是一个点。
        /// </summary>
        public static Vector2 RotateHandleLocal(CanvasShape shape, CanvasViewTransform view)
        {
            StoneEngine.Core.RectangleF b = shape.GetLocalBounds();
            float halfDiag = 0.5f * MathF.Sqrt(b.Width * b.Width + b.Height * b.Height);
            float pad = view.ViewToLocalLength(RotateHandlePaddingPx);
            Vector2 center = shape.RotationCenter;
            Vector2 up = StoneEngine.Rendering.Canvas.CanvasShapeGeometry.RotatePoint(
                new Vector2(0f, -(halfDiag + pad)) + center, center, shape.Rotation);
            return up;
        }

        /// <summary>
        /// 点是否落在"烘焙范围"内（= 内容包围盒 ∪ 设计尺寸；都为空时退回节点原点附近一小块）。
        /// 右键新建菜单只在这个范围内弹，避免在画布外误触发。
        /// </summary>
        private static bool InsideBakeArea(CanvasShapeAsset asset, Vector2 local)
        {
            XnaRectangleF area = asset.GetLocalBounds();
            if (area.Width <= 0f || area.Height <= 0f)
            {
                // 空资产：以原点为中心给 200×200 的建图区域（与"画布中心"语义一致）
                area = new XnaRectangleF(-100f, -100f, 200f, 200f);
            }
            if (asset.DesignSize is { X: > 0f, Y: > 0f } design)
            {
                var designRect = new XnaRectangleF(-design.X * 0.5f, -design.Y * 0.5f, design.X, design.Y);
                float left = MathF.Min(area.Left, designRect.Left);
                float top = MathF.Min(area.Top, designRect.Top);
                float right = MathF.Max(area.Right, designRect.Right);
                float bottom = MathF.Max(area.Bottom, designRect.Bottom);
                area = new XnaRectangleF(left, top, right - left, bottom - top);
            }
            return local.X >= area.Left && local.X <= area.Right
                && local.Y >= area.Top && local.Y <= area.Bottom;
        }

        /// <summary>把画布局部点转到图元的"未旋转空间"（手柄拾取/拖动都在这个空间里）。</summary>
        private static Vector2 ToShapeLocal(CanvasShape shape, Vector2 local)
            => shape.HasRotation
                ? StoneEngine.Rendering.Canvas.CanvasShapeGeometry.RotatePoint(local, shape.RotationCenter, -shape.Rotation)
                : local;

        /// <summary>选中集的浮点包围盒（用于整组拖拽的吸附基准，避免整数化丢精度）。</summary>
        private static XnaRectangleF ToLocalRectF(Microsoft.Xna.Framework.Rectangle? selectionBounds, CanvasShape fallback)
        {
            if (selectionBounds is { Width: > 0, Height: > 0 } r)
                return new XnaRectangleF(r.X, r.Y, r.Width, r.Height);
            return fallback.GetLocalBounds();
        }

        private static XnaRectangleF? CanvasAreaOf(CanvasShapeAsset asset)
            => asset.DesignSize is { } design && design.X > 0f && design.Y > 0f
                ? new XnaRectangleF(-design.X * 0.5f, -design.Y * 0.5f, design.X, design.Y)
                : null;
    }
}
