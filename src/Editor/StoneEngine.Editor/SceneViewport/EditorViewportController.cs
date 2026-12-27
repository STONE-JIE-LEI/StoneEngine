using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StoneEngine.Core;
using StoneEngine.Editor.Scenes;
using StoneEngine.Rendering;
using StoneEngine.SceneAssets;
using StoneEngine.Nodes;
using ButtonState = Microsoft.Xna.Framework.Input.ButtonState;

namespace StoneEngine.Editor.SceneViewport
{
    /// <summary>
    /// 视口漫游控制器：中键拖拽平移、滚轮缩放、左键点选。
    /// 受 ImGui 输入抢占门控（WantCaptureMouse 时不处理，避免与 UI 面板冲突）。
    /// </summary>
    public sealed class EditorViewportController
    {
        private readonly EngineGame _app;
        private readonly IImGuiSystem? _imgui;
        private bool _panning;
        private Vector2 _lastMouse;
        private int _lastWheel;
        private bool _leftPrev;
        private bool _leftDragged;

        /// <summary>
        /// 左键拾取时触发（参数：视口局部拾取坐标、窗口屏幕坐标）。由 EditorApp 订阅：
        /// 按图层 → 对象 Order 取候选；选择穿透开启且命中多个时在鼠标旁弹出候选列表。
        /// </summary>
        public event Action<Vector2, Vector2>? PickRequested;

        public EditorViewportController(EngineGame app)
        {
            _app = app;
            _imgui = app.GetService<IImGuiSystem>();
        }

        /// <summary>每帧更新（EditorApp Ticking 中调用）。</summary>
        public void Update(GameTime gameTime, EditorScene scene, bool allowPick = true)
        {
            var cam = scene.EditorCamera;
            if (cam == null) return;

            // ★ 输入焦点门控：窗口失焦 / 被上层窗口遮挡时不处理视口交互
            //   （gizmo 拖拽 / 中键平移 / 滚轮缩放 / 左键拾取），并复位内部拖拽态避免恢复首帧跳变。
            if (!_app.IsInputFocused)
            {
                _panning = false;
                _leftPrev = false;
                _leftDragged = false;
                return;
            }

            var mouse = Mouse.GetState();

            // ★ 视口化后不能再看 WantCaptureMouse：视口本身是 ImGui 窗口，悬停它就恒为 true
            //   ⇒ 视口交互（缩放/平移/拾取/Gizmo）会被全部禁用（"视口无法获得鼠标输入"的根因）。
            //   正确规则：鼠标<b>真的在视口上</b>才算视口交互 —— 由 EditorApp 统一判定
            //   （rect 内含 <b>且</b>未被浮动面板/弹层遮挡）；无视口时它内部回退 WantCaptureMouse。
            //   ⚠ 不要再在这里手写 rect 包含判断：浮动面板浮在视口上时坐标仍在 rect 内，
            //     那样"在面板上滚轮/中键/左键"会同时驱动视口（输入穿透）。
            bool wantMouse = (_app as EditorApp)?.ViewportInputBlockedByUi
                             ?? !(_imgui?.WantCaptureMouse ?? false);

            // —— 滚轮缩放（悬停视口即可）——
            if (!wantMouse)
            {
                int wheel = mouse.ScrollWheelValue - _lastWheel;
                if (wheel != 0)
                {
                    // GUI 编辑模式下：页条上的滚轮先交给界面控制器（滚动页条/翻页），
                    // 没被消费才当作视口缩放。
                    var editorApp = _app as EditorApp;
                    Microsoft.Xna.Framework.Vector2? guiLocal = editorApp?.ScreenToViewportLocal(
                        new Microsoft.Xna.Framework.Vector2(mouse.X, mouse.Y));
                    bool consumedByGui = allowPick && guiLocal != null
                        && editorApp?.GuiViewport is { } guiViewport
                        && guiViewport.HandleWheel(editorApp.GuiViewTransform.ToDesign(guiLocal.Value), wheel);
                    if (!consumedByGui)
                    {
                        float factor = MathF.Pow(1.1f, wheel / 120f);
                        float zoom = Math.Clamp(cam.Zoom * factor, 0.05f, 32f);
                        if (zoom != cam.Zoom)
                        {
                            cam.Zoom = zoom;
                            MarkCameraDirty(cam);
                        }
                    }
                }
            }

            // —— 中键平移 ——
            if (!wantMouse)
            {
                if (mouse.MiddleButton == ButtonState.Pressed && !_panning)
                {
                    _panning = true;
                    _lastMouse = new Vector2(mouse.X, mouse.Y);
                }
                if (_panning)
                {
                    var now = new Vector2(mouse.X, mouse.Y);
                    var delta = (now - _lastMouse) / cam.ScreenScale; // 平移：鼠标像素→世界（含 presentScale）
                    if (delta != Vector2.Zero)
                    {
                        cam.Position -= new Vector2(delta.X, delta.Y);
                        MarkCameraDirty(cam);
                    }
                    _lastMouse = now;
                }
                if (mouse.MiddleButton == ButtonState.Released)
                    _panning = false;
            }

            // —— 左键点选（非拖拽、不经过 UI）——
            //   ★ 瓦片编辑模式下左键归画笔：跳过拾取（否则"画一笔"会顺手改选中节点）
            bool tileMode = (_app as EditorApp)?.TileEditMode ?? false;
            // 画布内容编辑作用域：左键全归画布（图元/手柄），节点拾取不参与
            bool canvasMode = (_app as EditorApp)?.Scope.IsCanvasContent ?? false;
            // 选择穿透候选列表打开期间，左键属于该列表：即使鼠标位于视口上方，也不允许底层视口再发起一次拾取
            // （否则点在候选行上会同时被视口当成"点场景"，重写候选列表/改选成别的节点）。
            bool pickerOpen = (_app as EditorApp)?.SelectionPickerOpen ?? false;
            bool left = mouse.LeftButton == ButtonState.Pressed;
            if (allowPick && !wantMouse && left && !_leftPrev && !tileMode && !canvasMode && !pickerOpen)
            {
                if (!_leftDragged)
                {
                    // ★ 换算到虚拟分辨率空间：场景渲染进视口 RT 后，窗口坐标漏了
                    //   "视口原点 + 信箱偏移/缩放" ⇒ 直接拾取会点不中节点
                    //   （缩放/平移用增量，所以看起来正常 —— 问题只出在拾取）。
                    var pickPos = (_app as EditorApp)?.ScreenToViewportLocal(new Vector2(mouse.X, mouse.Y));
                    if (pickPos != null)
                        PickRequested?.Invoke(pickPos.Value, new Vector2(mouse.X, mouse.Y));
                }
            }
            if (left) _leftDragged = true; else _leftDragged = false;

            _leftPrev = left;
            _lastWheel = mouse.ScrollWheelValue;
        }

        /// <summary>
        /// 视口导航（滚轮缩放 / 中键平移）改动相机后标脏其所属场景文档。
        /// <para>
        /// ★ 为什么需要：滚轮/中键改的是场景主相机的 <c>Zoom</c> 与 <c>Position</c>
        /// （<see cref="Camera2D.Position"/> setter 反解写入持久化的 <c>Offset</c>），
        /// 二者都是 <c>[SceneProperty]</c>。不标脏则用户调完取景后忘记保存，改动静默丢失。
        /// </para>
        /// <para>
        /// ★ 标脏目标 = 相机挂载节点所属 <see cref="EditorScene.GraphNode"/>（精确归属），
        /// <b>不是</b> <c>ActiveSceneNode</c>：主相机在入口场景，而用户当前编辑的可能是子场景。
        /// </para>
        /// <para>
        /// ★ 自由相机（场景无主相机时兜底的动态节点）不在文档里 —— 用 Guid 是否在文档树中
        /// 排除它，避免标脏出一个"假未保存"。
        /// </para>
        /// </summary>
        internal void MarkCameraDirty(Camera2D cam)
        {
            var app = _app as EditorApp;
            if (app?.Workspace == null) return;

            Node? node = cam.MountNode;
            if (node?.OwnerScene is not EditorScene owner) return;
            if (owner.GraphNode == null) return;

            // 自由相机 / 动态节点不在文档树里 ⇒ 不标脏（否则"假未保存"）
            if (!DocumentContainsNode(owner.Document, node.Guid)) return;

            app.Workspace.MarkDirty(owner.GraphNode);
        }

        /// <summary>文档的（内存展开态）节点树是否含指定 Guid —— 用于区分文档相机与动态自由相机。</summary>
        private static bool DocumentContainsNode(SceneDocument doc, Guid guid)
        {
            return Contains(doc.Root, guid);

            static bool Contains(SceneNodeData n, Guid g)
            {
                if (n.Guid == g) return true;
                foreach (var child in n.Children)
                    if (Contains(child, g)) return true;
                return false;
            }
        }
    }
}
