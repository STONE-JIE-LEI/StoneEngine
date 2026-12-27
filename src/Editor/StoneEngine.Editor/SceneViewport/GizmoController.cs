using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using StoneEngine.Components;
using StoneEngine.Editor.Scenes;
using StoneEngine.Nodes;
using StoneEngine.Rendering;
using ButtonState = Microsoft.Xna.Framework.Input.ButtonState;

namespace StoneEngine.Editor.SceneViewport
{
    /// <summary>
    /// 视图组件可视化调度器：把选中节点的每个组件分发给匹配的 <see cref="IComponentGizmo"/> Provider
    /// （Transform → TransformGizmo；刚体碰撞形状 → ColliderGizmo；后续触发器/网格体各自注册）。
    /// 统一驱动鼠标按下/拖拽/释放时序，Provider 只实现 绘制/拾取/增量/提交。
    /// 编辑器不认识组件类型，只做「组件实例 → Provider」分发。
    /// </summary>
    public sealed class GizmoController
    {
        private readonly EditorApp _app;
        private readonly Func<EditorScene?> _getScene;
        private readonly Func<Node?> _getSelected;
        private readonly IReadOnlyList<IComponentGizmo> _providers;
        private readonly TransformGizmo _transformGizmo;   // 兼容自检 DebugHitTest（Transform 语义）
        private readonly TransformGizmo _centerMoveGizmo;  // 2026-12-22：非 Transform 焦点时的独立中心小矩形（只移动节点）

        private IComponentGizmo? _activeProvider;
        private IComponent? _activeComponent;
        private Node? _activeNode;
        private bool _wasLeftDown;

        public GizmoController(EditorApp app, Func<EditorScene?> getScene, Func<Node?> getSelected,
            IReadOnlyList<IComponentGizmo>? providers = null)
        {
            _app = app;
            _getScene = getScene;
            _getSelected = getSelected;
            _transformGizmo = new TransformGizmo(app);
            _centerMoveGizmo = new TransformGizmo(app);
            _centerMoveGizmo.SetCenterOnly(true);
            _providers = providers ?? new IComponentGizmo[]
            {
                _transformGizmo,
                new ColliderGizmo(app),
                new TriggerGizmo(app),
                new CameraGizmo(app),
            };
        }

        /// <summary>自检桥接：当前注册的 Provider 列表（断言新 Provider 已接入调度）。</summary>
        internal IReadOnlyList<IComponentGizmo> DebugProviders => _providers;

        /// <summary>是否正在拖拽某个手柄。</summary>
        public bool IsDragging => _activeProvider != null;

        /// <summary>
        /// 取消当前拖拽：调 Provider 的 <see cref="IComponentGizmo.CancelDrag"/>（有能力还原的会还原初值），
        /// 然后清空三元组。切换作用域 / 失焦 / Esc 都用它。
        /// </summary>
        public void CancelActiveDrag()
        {
            if (_activeProvider != null && _activeNode != null && _activeComponent != null)
            {
                try { _activeProvider.CancelDrag(_activeNode, _activeComponent); }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Editor] Gizmo 取消拖拽异常（{_activeProvider.GetType().Name}）：{ex.Message}");
                }
            }
            _activeProvider = null;
            _activeComponent = null;
            _activeNode = null;
            _wasLeftDown = false;
        }

        /// <summary>
        /// 内容编辑作用域下的节点轮廓：只有边框 + 原点十字，无手柄、无填充。
        /// 用节点内容包围盒（而非整张网格）保证"框住的是看得见的东西"。
        /// </summary>
        private static void DrawContentScopeOutline(SpriteBatch sb, Camera2D cam, Node node)
        {
            using var g = DebugDraw.World(sb, cam);
            var color = new Microsoft.Xna.Framework.Color(80, 190, 255, 90);
            Vector2 pos = node.Transform?.GetWorldPosition2D() ?? Vector2.Zero;

            if (node is StoneEngine.Core.IWorldBoundsProvider provider
                && provider.GetLocalContentBounds() is { IsEmpty: false } bounds)
            {
                // 与选中框/拾取同源：本地内容包围盒经节点世界矩阵（含旋转/缩放）取 AABB。
                WorldAabb aabb = node.Transform != null
                    ? NodeWorldBounds.TransformLocalBounds(node.Transform, bounds)
                    : new WorldAabb(new Vector2(bounds.X, bounds.Y), new Vector2(bounds.X + bounds.Width, bounds.Y + bounds.Height));
                g.DrawRectangle(new StoneEngine.Core.RectangleF(
                    aabb.Min.X, aabb.Min.Y, aabb.Size.X, aabb.Size.Y), color, 1f);
                return;
            }

            float len = cam.ScreenLengthToWorld(8f);
            g.DrawLine(pos.X - len, pos.Y, pos.X + len, pos.Y, color, 1f);
            g.DrawLine(pos.X, pos.Y - len, pos.X, pos.Y + len, color, 1f);
        }

        /// <summary>每帧更新输入处理（EditorViewportController.Update 之后调用）。</summary>
        public void Update()
        {
            // ★ 瓦片编辑模式：左键归画笔 ⇒ 整块跳过 Gizmo 交互（手柄仍被绘制，但不可拖），
            //   否则 Transform 手柄会先抢走左键按下（"想画画却拖动了节点"）。判据单一来源 = EditorApp.TileEditMode。
            if (_app.TileEditMode)
            {
                if (_activeProvider != null && _activeNode != null && _activeComponent != null)
                    _activeProvider.CommitDrag(_activeNode, _activeComponent);
                _activeProvider = null;
                _activeComponent = null;
                _activeNode = null;
                _wasLeftDown = false;
                return;
            }

            // 画布内容编辑作用域：节点级 Gizmo 完全让位（左键归画布），且**取消**进行中的拖拽 ——
            // 切换作用域是"中断"，不该把半截位移提交进撤销栈。
            if (_app.Scope.IsCanvasContent)
            {
                CancelActiveDrag();
                return;
            }

            // ★ GUI 控件编辑模式：左键归 <see cref="GuiViewportController"/>（控件点选/拖动/缩放/框选），
            //   GUIDesktop 的 Transform 是锁定的，但组件 Provider 仍会做数学拾取 —— 不早退会出现
            //   “点控件的同时把手柄抓住”，节点位置跟着乱动。
            if (_app.GuiEditMode)
            {
                if (_activeProvider != null && _activeNode != null && _activeComponent != null)
                    _activeProvider.CommitDrag(_activeNode, _activeComponent);
                _activeProvider = null;
                _activeComponent = null;
                _activeNode = null;
                _wasLeftDown = false;
                return;
            }

            var scene = _getScene();
            var selected = _getSelected();
            if (scene?.EditorCamera == null || selected == null)
            {
                _activeProvider = null; _activeComponent = null; _activeNode = null;
                return;
            }

            // ★ 输入焦点门控：窗口失焦 / 被上层窗口遮挡时不处理 Gizmo 交互，
            //   并先 CommitDrag 复位 provider 内部拖拽态（否则黄色高亮手柄残留——同类外观穿透）。
            //   注：本控制器读原生 Mouse.GetState()，不经设备层的输入中立化 ⇒ 必须在此显式门控。
            if (!_app.IsInputFocused)
            {
                if (_activeProvider != null && _activeNode != null && _activeComponent != null)
                    _activeProvider.CommitDrag(_activeNode, _activeComponent);
                _activeProvider = null;
                _activeComponent = null;
                _activeNode = null;
                _wasLeftDown = false;
                return;
            }

            var cam = scene.EditorCamera;
            var mouse = Mouse.GetState();
            // ★ 视口化：Gizmo 命中检测用视口局部坐标（否则手柄抓不住）。
            //   拖拽进行中必须用「不裁剪」的外插坐标：ScreenToViewportLocal 在 rect 外返回 null，
            //   若回退 rawMouse（窗口坐标）会被相机误当视口局部解释 —— 从左/上边拖出时
            //   节点/手柄被"弹回"视图内，与拖拽意图脱节（轴线/旋转环可视化错位的根因）。
            var rawMouse = new Vector2(mouse.X, mouse.Y);
            var mouseScreen = ConvertMouseForDrag(_activeProvider != null, _app, rawMouse);
            bool leftDown = mouse.LeftButton == ButtonState.Pressed;
            bool leftPressed = leftDown && !_wasLeftDown;
            bool leftReleased = !leftDown && _wasLeftDown;

            if (_activeProvider != null && _activeComponent != null && _activeNode != null)
            {
                if (leftReleased)
                {
                    _activeProvider.CommitDrag(_activeNode, _activeComponent);
                    _activeProvider = null; _activeComponent = null; _activeNode = null;
                }
                else
                {
                    _activeProvider.UpdateDrag(_activeNode, _activeComponent, cam, mouseScreen);
                }
            }
            // ★ 鼠标<b>不在视口上</b>（被浮动面板/弹层遮挡，坐标却仍落在视口 rect 内）时不得开始拖拽 ——
            //   否则"在面板上点一下"会命中视口里的手柄并开始拖动（输入穿透）。
            //   拖拽<b>进行中</b>刻意不检查：一旦抓住手柄，鼠标移出视口也应继续跟随
            //   （与「拖拽出视口连续性」的既有语义一致，见 ConvertMouseForDrag）。
            else if (leftPressed && _app.IsMouseOverViewport)
            {
                // 2026-12-22：不再叠加 Transform 三轴 Gizmo。
                // 焦点组件 Provider 只画自己的拾取画面；非 Transform 焦点额外提供独立中心小矩形（仅移动节点）。
                // 拾取优先级：中心小矩形 → 焦点组件 Provider（避免大形状内部命中吞掉中心点）。
                bool screenSpace = IsScreenSpaceNode(selected);
                _transformGizmo.SetScreenSpace(screenSpace);
                _centerMoveGizmo.SetScreenSpace(screenSpace);
                var entries = EnumerateEditable(selected);
                bool picked = false;
                for (int pass = 0; pass < 2 && !picked; pass++)
                {
                    foreach (var (provider, comp) in entries)
                    {
                        bool isCenter = ReferenceEquals(provider, _centerMoveGizmo);
                        if ((pass == 0) != isCenter) continue;
                        if (provider.Pick(selected, comp, cam, mouseScreen))
                        {
                            _activeProvider = provider;
                            _activeComponent = comp;
                            _activeNode = selected;
                            provider.BeginDrag(selected, comp, cam, mouseScreen);
                            picked = true;
                            break;
                        }
                    }
                }
            }
            _wasLeftDown = leftDown;
        }

        /// <summary>
        /// 鼠标坐标换算（<b>纯函数</b>，供自检注入断言）：
        /// 拖拽进行中用 <see cref="EditorApp.ScreenToViewportLocalUnclamped"/>（rect 外仍外插，
        /// 节点保持跟随鼠标）；拾取/悬停用严格版（rect 外 null → 回退窗口原始坐标，rect 外本就不响应）。
        /// </summary>
        internal static Vector2 ConvertMouseForDrag(bool dragging, EditorApp app, Vector2 rawMouse)
            => dragging ? app.ScreenToViewportLocalUnclamped(rawMouse)
                        : app.ScreenToViewportLocal(rawMouse) ?? rawMouse;

        /// <summary>
        /// 收集选中节点上参与可视化/交互的 (Provider, Component) 对，<b>顺序即语义</b>：
        /// <para>
        /// ① <b>焦点 Provider 对</b>（编辑焦点类型 ≠ Transform 时）：焦点组件的可视化<b>先 Pick、先绘制</b>
        ///    （背景层）—— 其交互手柄不被 Transform 手柄区抢占；焦点类型在节点上无实例 /
        ///    无 Provider 认领时静默跳过（仍回退 Transform，用户不失移动能力）。
        /// ② <b>TransformGizmo 兜底对</b>：恒追加（<c>Node.Transform</c> 非可空恒存在）——
        ///    移动轴线/旋转环/缩放方块<b>常驻可拖</b>（「边拖节点边看焦点组件可视化」），
        ///    且<b>最后绘制</b>（前景交互元素）。焦点=Transform 时只回此条目，与历史行为逐位一致。
        /// </para>
        /// </summary>
        /// <summary>Screen 模式画布：内容在视口像素空间，Gizmo 必须跟随同一坐标系。</summary>
        private static bool IsScreenSpaceNode(Node? node)
            => node is StoneEngine.Rendering.Canvas.CanvasNode { Mode: StoneEngine.Rendering.Canvas.CanvasSpaceMode.Screen };

        private List<(IComponentGizmo Provider, IComponent Component)> EnumerateEditable(Node node)
        {
            var list = new List<(IComponentGizmo, IComponent)>();
            Type? targetType = _app.EditComponentType;

            // 焦点=Transform（默认）或无效键：完整 Transform Gizmo（移动/旋转/缩放）——历史行为不变。
            if (targetType == null || targetType == typeof(Components.Transform))
            {
                list.Add((_transformGizmo, node.Transform));
                return list;
            }

            IComponent? targetComponent = null;
            foreach (var comp in node.Components)
                if (comp.GetType() == targetType) { targetComponent = comp; break; }

            // 焦点键在当前节点没有实例（或未注册）：回退完整 Transform，用户仍能移动节点。
            if (targetComponent == null)
            {
                list.Add((_transformGizmo, node.Transform));
                return list;
            }

            // 2026-12-22：只绘制/拾取当前选中组件自己的 Provider；**不再叠加** TransformGizmo。
            foreach (var provider in _providers)
            {
                if (ReferenceEquals(provider, _transformGizmo)) continue;
                if (provider.CanEdit(targetComponent)) { list.Add((provider, targetComponent)); break; }
            }

            // 必须提供中心点来移动节点：独立的小矩形（TransformGizmo center-only 实例，不是完整 Transform Gizmo）。
            list.Add((_centerMoveGizmo, node.Transform));
            return list;
        }

        /// <summary>屏幕坐标是否命中任一 Provider 的手柄（阻止视口拾取误触）。</summary>
        public bool IsOverHandle(Vector2 mouseScreen)
        {
            var scene = _getScene();
            var selected = _getSelected();
            if (scene?.EditorCamera == null || selected == null) return false;
            foreach (var (provider, comp) in EnumerateEditable(selected))
                if (provider.Pick(selected, comp, scene.EditorCamera, mouseScreen))
                    return true;
            return false;
        }

        /// <summary>自检桥接：精确返回 Transform 手柄命中的模式（兼容既有断言）。</summary>
        internal GizmoMode DebugHitTest(Node selected, Camera2D cam, Vector2 mouseScreen)
            => _transformGizmo.HitTestMode(selected, cam, mouseScreen);

        /// <summary>自检桥接：EnumerateEditable 的调度结果（条目顺序 = Pick 优先级；Transform 恒最后绘制=前景）。</summary>
        internal List<(IComponentGizmo Provider, IComponent Component)> DebugEnumerate(Node node)
            => EnumerateEditable(node);

        /// <summary>绘制全部可编辑组件的可视化（EditorOverlay.Draw 中调用）。</summary>
        public void Draw(SpriteBatch sb, EditorScene scene, Node selected)
        {
            var cam = scene.EditorCamera;
            if (cam == null) return;

            // 画布内容编辑作用域：节点 Gizmo 降为"淡色轮廓" ——
            // 保留空间锚点（知道节点在哪、占多大），但不画手柄、不参与拾取（左键已归画布）。
            if (_app.Scope.IsCanvasContent)
            {
                DrawContentScopeOutline(sb, cam, selected);
                return;
            }

            // Screen 模式画布的内容画在视口像素空间，Gizmo 必须用同一坐标系（否则手柄与内容错位）
            bool screenSpace = IsScreenSpaceNode(selected);
            _transformGizmo.SetScreenSpace(screenSpace);
            _centerMoveGizmo.SetScreenSpace(screenSpace);

            using var g = screenSpace ? DebugDraw.Screen(sb) : DebugDraw.World(sb, cam);
            foreach (var (provider, comp) in EnumerateEditable(selected))
            {
                bool active = ReferenceEquals(_activeProvider, provider) && ReferenceEquals(_activeComponent, comp);
                try { provider.Draw(g, scene, selected, comp, active); }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Editor] Gizmo 绘制异常（{provider.GetType().Name} / {comp.GetType().Name}）：{ex.Message}");
                }
            }
        }
    }
}
