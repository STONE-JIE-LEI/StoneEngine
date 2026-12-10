using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StoneEngine.Rendering.Canvas;
using XnaButtonState = Microsoft.Xna.Framework.Input.ButtonState;
using XnaKeys = Microsoft.Xna.Framework.Input.Keys;
using StoneEngine.Editor.SceneViewport;
using System;

namespace StoneEngine.Editor.CanvasEdit
{
    /// <summary>
    /// 画布内容编辑作用域的守卫：只负责"进入/退出"，不做任何拖拽。
    /// <para>
    /// 它是输入链的<b>第一环</b>（在视口拾取与 Gizmo 之前），因为"这一击归谁"必须先于"谁来处理"确定。
    /// </para>
    /// <para>
    /// 进入方式（三选一，落到同一个状态）：
    /// <list type="bullet">
    /// <item><b>双击画布内容区</b>（主入口：符合"直接对着内容双击进入"的直觉）；</item>
    /// <item><b>Tab</b>（键盘快捷，作用于当前选中的画布节点）；</item>
    /// <item>检查器/面板按钮（调 <c>EditorApp.EnterCanvasContent</c>）。</item>
    /// </list>
    /// 退出方式：Esc / 双击内容区之外 / 选中别的节点 / 进 Play / 关面板。
    /// </para>
    /// <para>
    /// 为什么不用 <c>ImGui.IsMouseDoubleClicked</c>：编辑器视口交互全部走原生 <c>Mouse.GetState()</c>
    /// （Gizmo / 视口拾取 / 瓦片笔刷同款），而 ImGui 的双击语义绑定在它的 item hover 状态上 ——
    /// 视口里没有一个真实 ImGui item，靠它判断不可靠。这里自带时间+距离判定。
    /// </para>
    /// </summary>
    public sealed class CanvasScopeController
    {
        private readonly EditorApp _app;

        private long _lastDownMs;
        private Vector2 _lastDownViewPos;
        private bool _leftPrev;
        private bool _tabPrev;
        private bool _escPrev;

        /// <summary>构造守卫。</summary>
        /// <param name="app">编辑器应用。</param>
        public CanvasScopeController(EditorApp app)
            => _app = app ?? throw new ArgumentNullException(nameof(app));

        /// <summary>每帧驱动（必须是输入链第一位）。</summary>
        public void Update()
        {
            var mouse = Mouse.GetState();
            var keyboard = Keyboard.GetState();

            bool esc = keyboard.IsKeyDown(XnaKeys.Escape);
            bool tab = keyboard.IsKeyDown(XnaKeys.Tab);
            bool left = mouse.LeftButton == XnaButtonState.Pressed;
            bool leftPressed = left && !_leftPrev;
            long now = Environment.TickCount64;
            var raw = new Vector2(mouse.X, mouse.Y);

            if (_app.Scope.IsCanvasContent)
                UpdateContentScope(raw, leftPressed, esc, now);
            else
                UpdateSceneScope(raw, leftPressed, tab, now);

            _leftPrev = left;
            _tabPrev = tab;
            _escPrev = esc;
        }

        // ===== 场景作用域：只处理"进入" =====

        private void UpdateSceneScope(Vector2 raw, bool leftPressed, bool tab, long now)
        {
            // Tab：对当前选中的画布节点进入（不要求鼠标位置）
            if (tab && !_tabPrev)
            {
                if (ResolveSelectedCanvas(out var selected, out _))
                {
                    _app.EnterCanvasContent(selected!.Guid, out _);
                    ResetDoubleClick();
                    return;
                }
            }

            if (!leftPressed || !_app.IsInputFocused || !_app.IsMouseOverViewport) return;

            Vector2? viewPoint = _app.ScreenToViewportLocal(raw);
            if (viewPoint == null) return;

            bool isDouble = IsDoubleClick(now, viewPoint.Value, _lastDownMs, _lastDownViewPos);

            // ★ 先判双击再做别的：第一击照常选中节点（交给视口拾取），第二击才进入内容编辑。
            if (isDouble && ResolveSelectedCanvas(out var node, out _))
            {
                var camera = _app.EditScene?.EditorCamera;
                var view = CanvasViewTransform.For(node, camera);
                if (TryResolveEntryTarget(node, view, viewPoint.Value, out _))
                {
                    _app.EnterCanvasContent(node!.Guid, out _);
                    ResetDoubleClick();
                    return;
                }
            }

            RecordDown(viewPoint.Value, now);
        }

        // ===== 内容作用域：只处理"退出" =====

        private void UpdateContentScope(Vector2 raw, bool leftPressed, bool esc, long now)
        {
            if (esc && !_escPrev)
            {
                _app.ExitCanvasContent(CanvasScopeExitReason.UserEscape);
                ResetDoubleClick();
                return;
            }

            // 节点/资产在编辑期间失效（被删、资产解绑）→ 主动退出，避免"左键永远归画布"
            if (!ResolveSelectedCanvas(out _, out _))
            {
                _app.ExitCanvasContent(CanvasScopeExitReason.AssetUnbound);
                ResetDoubleClick();
                return;
            }

            if (!leftPressed || !_app.IsMouseOverViewport) return;

            Vector2? viewPoint = _app.ScreenToViewportLocal(raw);
            if (viewPoint == null) return;

            bool isDouble = IsDoubleClick(now, viewPoint.Value, _lastDownMs, _lastDownViewPos);
            if (isDouble && !HitContent(viewPoint.Value))
            {
                _app.ExitCanvasContent(CanvasScopeExitReason.DoubleClickBlank);
                ResetDoubleClick();
                return;
            }

            RecordDown(viewPoint.Value, now);
        }

        // ===== 判定辅助（纯函数，可无人值守断言）=====

        /// <summary>双击判定：间隔在 <paramref name="intervalMs"/> 内且位移不超过 <paramref name="maxDistance"/> 像素。</summary>
        /// <param name="nowMs">本次按下时刻（毫秒）。</param>
        /// <param name="pos">本次按下位置（视口像素）。</param>
        /// <param name="lastMs">上次按下时刻（0 = 没有上一次）。</param>
        /// <param name="lastPos">上次按下位置。</param>
        /// <param name="intervalMs">最大间隔（默认 400ms）。</param>
        /// <param name="maxDistance">最大位移（默认 4 像素）。</param>
        public static bool IsDoubleClick(long nowMs, Vector2 pos, long lastMs, Vector2 lastPos,
            int intervalMs = 400, float maxDistance = 4f)
        {
            if (lastMs <= 0L) return false;
            long dt = nowMs - lastMs;
            if (dt < 0L || dt > intervalMs) return false;
            return Vector2.DistanceSquared(pos, lastPos) <= maxDistance * maxDistance;
        }

        /// <summary>
        /// 判定"这一点是否算画布内容区"（进入内容编辑的门槛）。
        /// <para>
        /// 用资产包围盒 + 4 视图像素外扩，<b>两种 <see cref="CanvasSpaceMode"/> 都适用</b> ——
        /// 不用 <c>CanvasNode.GetLocalPickBounds()</c>，因为它在 Screen 模式刻意返回空（服务于另一条拾取链）。
        /// </para>
        /// </summary>
        /// <param name="node">目标画布节点。</param>
        /// <param name="view">坐标变换。</param>
        /// <param name="viewPoint">视口像素坐标。</param>
        /// <param name="reason">不通过时的原因（通过时为空串）。</param>
        public static bool TryResolveEntryTarget(CanvasNode? node, CanvasViewTransform view,
            Vector2 viewPoint, out string reason)
        {
            reason = string.Empty;
            if (node == null) { reason = "未选中画布节点"; return false; }

            var asset = node.ShapeAsset;
            if (asset == null) { reason = "画布未装载矢量内容"; return false; }

            var bounds = asset.GetLocalBounds();
            if (bounds.IsEmpty) { reason = "画布内容为空"; return false; }

            Vector2 local = view.ViewToLocal(viewPoint);
            float pad = view.ViewToLocalLength(4f);
            var inflated = CanvasShapeGeometry.Inflate(bounds, pad);
            if (!inflated.Contains(local.X, local.Y)) { reason = "光标不在画布内容区"; return false; }

            return true;
        }

        // ===== 内部 =====

        private bool ResolveSelectedCanvas(out CanvasNode? node, out string reason)
        {
            node = null;
            reason = string.Empty;
            Guid? guid = _app.Scope.IsCanvasContent ? _app.Scope.CanvasNodeGuid : _app.SelectedNodeGuid;
            if (!guid.HasValue) { reason = "未选中节点"; return false; }

            node = _app.FindLiveNode(guid.Value) as CanvasNode;
            if (node == null) { reason = "当前节点不是画布节点"; return false; }
            if (node.ShapeAsset == null || string.IsNullOrWhiteSpace(node.ShapeAssetName))
            {
                reason = "画布未绑定矢量内容";
                return false;
            }
            return true;
        }

        private bool HitContent(Vector2 viewPoint)
        {
            if (!ResolveSelectedCanvas(out var node, out _)) return false;
            var camera = _app.EditScene?.EditorCamera;
            var view = CanvasViewTransform.For(node, camera);
            return TryResolveEntryTarget(node, view, viewPoint, out _);
        }

        private void RecordDown(Vector2 viewPoint, long now)
        {
            _lastDownMs = now;
            _lastDownViewPos = viewPoint;
        }

        private void ResetDoubleClick()
        {
            _lastDownMs = 0L;
            _lastDownViewPos = Vector2.Zero;
        }
    }
}
