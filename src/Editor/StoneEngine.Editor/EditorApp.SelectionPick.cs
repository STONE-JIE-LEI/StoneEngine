using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using StoneEngine.Editor.SceneViewport;
using StoneEngine.Editor.Scenes;
using StoneEngine.Rendering;

namespace StoneEngine.Editor
{
    /// <summary>
    /// 视口左键选择 +「选择穿透」列表状态机（与 EditorUi 的 SelectionPickerPanel 配对）。
    /// <para>
    /// 选择顺序从 2026-12-27 起改为：图层绘制顺序 → 对象 Order（由 <see cref="UiFlags.SelectionOrder"/> 决定正/倒序），
    /// 完全独立于层级面板的父子/兄弟顺序。命中多个节点且开启 <see cref="UiFlags.SelectionPenetrate"/> 时，
    /// 不立即改变选中节点，而是在鼠标旁弹出全部候选（见 <see cref="UI.SelectionPickerPanel"/>），由用户点选。
    /// </para>
    /// </summary>
    public partial class EditorApp
    {
        private IReadOnlyList<ScenePickerHit> _selectionPickerHits = Array.Empty<ScenePickerHit>();
        private Vector2 _selectionPickerAnchor;
        private EditorScene? _selectionPickerContextScene;
        private Guid? _selectionPickerSelectionAtOpen;
        private bool _selectionPickerOpen;
        private bool _selectionPickerJustOpened;
        private bool _selectionPickerAwaitingRelease;
        private bool _selectionPickerPanelShotOpened;

        /// <summary>选择穿透列表面板是否打开（状态机视角，供自检与 UI 读取）。</summary>
        public bool SelectionPickerOpen => _selectionPickerOpen;

        /// <summary>当前列表中的候选节点（按当前选择排序方向排好序）。</summary>
        public IReadOnlyList<ScenePickerHit> SelectionPickerHits => _selectionPickerHits;

        /// <summary>弹窗锚点（点击时的窗口屏幕坐标）。</summary>
        public Vector2 SelectionPickerAnchor => _selectionPickerAnchor;

        /// <summary>打开列表时所在的编辑场景；切换标签/场景后列表自动收起，避免选中过期节点。</summary>
        public EditorScene? SelectionPickerContextScene => _selectionPickerContextScene;

        /// <summary>打开列表瞬间的选中节点（null = 当时未选中）；用于识别外部选择变化并使列表过期。</summary>
        public Guid? SelectionPickerSelectionAtOpen => _selectionPickerSelectionAtOpen;

        /// <summary>面板绘制用：本次打开是否发生在当前帧（避免把打开它的那一下点击误判为"点外面关闭"）。</summary>
        public bool SelectionPickerJustOpened => _selectionPickerJustOpened;

        public void ConsumeSelectionPickerJustOpened() => _selectionPickerJustOpened = false;

        /// <summary>打开列表的那次左键尚未松开时，不把后续同一次按压的释放/拖移误判为"点外面"。</summary>
        public bool SelectionPickerAwaitingRelease => _selectionPickerAwaitingRelease;

        public void NotifySelectionPickerMouseState(bool mouseDown)
        {
            if (_selectionPickerAwaitingRelease && !mouseDown) _selectionPickerAwaitingRelease = false;
        }

        /// <summary>
        /// 视口左键拾取入口（原 EditorApp.cs 中匿名 lambda 的具名版本，由
        /// <see cref="EditorViewportController.PickRequested"/> 调用）。
        /// </summary>
        /// <param name="viewportLocal">视口局部像素坐标（相机 ScreenToWorld 输入）。</param>
        /// <param name="screenPos">窗口/ImGui 屏幕坐标（弹窗锚点）。</param>
        public void HandleViewportPick(Vector2 viewportLocal, Vector2 screenPos)
        {
            // ★ GUI 控件编辑模式：左键归控件编辑（点选/拖动/缩放手柄/框选），
            //   不能再顺手改选中节点 —— 否则"点一下控件"会把 GUIDesktop 选中换成别的节点并退出 GUI 模式。
            if (GuiEditMode) return;
            EditorScene? editScene = EditScene;
            if (editScene?.EditorCamera == null) return;
            if (_gizmo.IsOverHandle(viewportLocal)) return;

            SelectionOrderDirection direction = Flags.SelectionOrder;
            List<EditorScene> pickScenes = EnumerateEditScenes().Reverse().ToList();
            IReadOnlyList<ScenePickerHit> hits = ScenePicker.PickAll(pickScenes, editScene.EditorCamera, viewportLocal, direction);
            if (hits.Count == 0)
            {
                CloseSelectionPicker();
                SelectNode(null);
                return;
            }

            if (Flags.SelectionPenetrate && hits.Count > 1)
            {
                // 选择穿透：先不选，弹出全部候选；用户从列表点选（或 Esc / 点外面取消）。
                _selectionPickerHits = hits;
                _selectionPickerAnchor = screenPos;
                _selectionPickerContextScene = EditScene;
                _selectionPickerSelectionAtOpen = SelectedNodeGuid;
                _selectionPickerOpen = true;
                _selectionPickerJustOpened = true;
                _selectionPickerAwaitingRelease = true;
                return;
            }

            CloseSelectionPicker();
            SelectNode(hits[0].Node.Guid);
        }

        /// <summary>选择穿透列表：选中第 index 个候选项并收起面板。越界返回 false。</summary>
        public bool ChooseSelectionPickerHit(int index)
        {
            if (!_selectionPickerOpen || index < 0 || index >= _selectionPickerHits.Count) return false;
            ScenePickerHit hit = _selectionPickerHits[index];
            CloseSelectionPicker();
            SelectNode(hit.Node.Guid);
            return true;
        }

        /// <summary>收起选择穿透列表（不改变当前选中）。</summary>
        public void CloseSelectionPicker()
        {
            _selectionPickerOpen = false;
            _selectionPickerJustOpened = false;
            _selectionPickerAwaitingRelease = false;
            _selectionPickerHits = Array.Empty<ScenePickerHit>();
            _selectionPickerContextScene = null;
            _selectionPickerSelectionAtOpen = null;
        }

        /// <summary>自检/取证：以给定候选与锚点直接展示选择穿透列表（不经过左键事件与 Gizmo 手柄判定）。</summary>
        public void ShowSelectionPickerForProbe(IReadOnlyList<ScenePickerHit> hits, Vector2 screenPos)
        {
            if (hits == null || hits.Count == 0) return;
            _selectionPickerHits = hits;
            _selectionPickerAnchor = screenPos;
            _selectionPickerContextScene = EditScene;
            _selectionPickerSelectionAtOpen = SelectedNodeGuid;
            _selectionPickerOpen = true;
            _selectionPickerJustOpened = true;
            _selectionPickerAwaitingRelease = true;
        }

        /// <summary>
        /// 取证入口（<c>--panel=selection-picker</c>）：在视口内扫描节点世界位置/采样点，
        /// 找到命中数最多的点并打开真实的选择穿透候选列表，配合 <c>--shot</c> 抓真帧。
        /// 不修改场景/工程；只写运行时状态。
        /// </summary>
        private void OpenSelectionPickerProbeForShot()
        {
            EditorScene? scene = EditScene;
            Camera2D? camera = scene?.EditorCamera;
            if (scene == null || camera == null)
            {
                Console.WriteLine("[取证] selection-picker：无编辑场景/相机，跳过");
                return;
            }
            IReadOnlyList<EditorScene> scenes = EnumerateEditScenes().Reverse().ToList();
            IReadOnlyList<ScenePickerHit> best = Array.Empty<ScenePickerHit>();
            Vector2 bestLocal = new Vector2(ViewportScreenRect.Width * 0.5f, ViewportScreenRect.Height * 0.5f);

            void TryPoint(Vector2 local)
            {
                if (local.X < 12f || local.Y < 12f
                    || local.X > ViewportScreenRect.Width - 12f || local.Y > ViewportScreenRect.Height - 12f)
                    return;
                IReadOnlyList<ScenePickerHit> hits = ScenePicker.PickAll(scenes, camera, local, Flags.SelectionOrder);
                if (hits.Count > best.Count)
                {
                    best = hits;
                    bestLocal = local;
                }
            }

            // 优先试各节点世界原点（常见重叠/居中位置）；不足多个时退化为网格采样。
            foreach (var node in Scene.EnumerateAllNodesRecursive(scene))
            {
                if (node.Transform == null) continue;
                TryPoint(camera.WorldToScreen(node.Transform.GetWorldPosition2D()));
            }
            if (best.Count < 2)
            {
                int w = Math.Max(1, ViewportScreenRect.Width);
                int h = Math.Max(1, ViewportScreenRect.Height);
                for (int y = 24; y < h - 24; y += 32)
                    for (int x = 24; x < w - 24; x += 32)
                        TryPoint(new Vector2(x, y));
            }

            if (best.Count == 0)
            {
                Console.WriteLine("[取证] selection-picker：视口内未找到命中节点");
                return;
            }
            // 视口屏幕矩形 = 视口局部空间在窗口中的位置（ScreenToViewportLocal 反向）。
            Vector2 screen = new Vector2(ViewportScreenRect.X + bestLocal.X, ViewportScreenRect.Y + bestLocal.Y);
            // 仅取证：把 ImGui 指针停在点击锚点（面板外），避免自动化环境里真实光标恰好压在别的面板上，
            // 导致底层 tooltip 盖到候选面板上（真实用户点击时指针本来就在锚点处，不会悬停候选行）。
            StoneEngine.ImGui.ImGuiSystem.SelfCheckMouseOverride = PickerAutoMouse(screen, false);
            ShowSelectionPickerForProbe(best, screen);
            Console.WriteLine($"[取证] selection-picker：hits={best.Count} anchor=({screen.X:0},{screen.Y:0}) " +
                              $"order={(Flags.SelectionOrder == SelectionOrderDirection.Ascending ? "asc" : "desc")} " +
                              $"first={best[0].Node.Name}[{best[0].Layer.Name}:{best[0].ObjectOrder}]");
        }
    }
}
