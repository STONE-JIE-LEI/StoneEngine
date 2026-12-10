using System;
using ImGuiNET;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 编辑器视口面板：把场景渲染目标（<see cref="EditorApp.ViewportTarget"/>）作为<b>图像</b>显示。
    /// <para>
    /// 编辑器视口化的核心：场景渲染进 RT（<c>RenderManager.PresentTarget</c>），面板只负责显示与提供
    /// <b>视口矩形</b>。视口尺寸随面板大小（= 编辑器 UI 占比）自动增减。
    /// 输入分流（阶段 B）依赖本面板上报的 <see cref="EditorApp.ViewportScreenRect"/>。
    /// </para>
    /// <para>★ 不写任何位置/尺寸初始化 —— 布局由工程目录的 imgui.ini 决定（用户约定）。</para>
    /// </summary>
    public sealed class ViewportPanel
    {
        private readonly EditorApp _app;
        private readonly SceneTabBar _tabBar;
        private bool _rtChecked;

        public ViewportPanel(EditorApp app)
        {
            _app = app;
            _tabBar = new SceneTabBar(app);
        }

        public void Draw()
        {
            // ★ 视口是<b>永久面板</b>：不传 ref open ⇒ 没有关闭按钮（×），只可自由停靠。
            //   自检时把它置前，保证截帧能拍到视口内容（否则会被浮动面板压住）。
            if (_app.IsSelfCheck)
            {
                ImGuiNET.ImGui.SetNextWindowFocus();
                // 自检在全新构建（无历史 imgui.ini）上运行时，浮动视口默认只有几十像素，
                // 会让依赖 RT 坐标的像素取证（4.6AN）误判。给首次使用一个足够大的尺寸；
                // 用户工程有 imgui.ini 时 FirstUseEver 不会覆盖其布局。
                ImGuiNET.ImGui.SetNextWindowSize(
                    new System.Numerics.Vector2(1500f, 800f), ImGuiCond.FirstUseEver);
            }

            if (!ImGuiNET.ImGui.Begin("视口"))
            {
                // 视口不可见（停靠标签未选中 / 折叠）⇒ 撤销 rect 与 hover 上报。
                // 否则输入层会拿着一份"看不见的视口"区域去分流：切到别的标签后，
                // 鼠标划进那块旧区域仍会被判成"在视口内"而放行给游戏（既有隐患）。
                _app.ViewportScreenRect = default;
                _app.ViewportHoveredByMouse = false;
                ImGuiNET.ImGui.End();
                return;
            }

            _app.GameViewportFocused |= ImGuiNET.ImGui.IsWindowFocused(
                ImGuiFocusedFlags.RootAndChildWindows)
                || (ImGuiNET.ImGui.IsWindowHovered()
                    && ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Left));
            try
            {
                // ★ 输入穿透修复的关键一项：视口窗口是否为"鼠标下最顶层窗口"。
                //   IsWindowHovered() 默认 flags 要求当前窗口被 hover 且<b>未被其它窗口/popup 遮挡</b> ——
                //   浮动面板、Combo 下拉、右键菜单盖在视口上时它返回 false，输入层据此改为消费，
                //   而不是因为"鼠标坐标落在视口 rect 内"就把输入放行给游戏。
                //   时序：本值在 Draw 阶段算出，输入分发在下一帧 Update 读取（差一帧，与鼠标输入本身的
                //   采样延迟同量级，无感知）。
                _app.ViewportHoveredByMouse = ImGuiNET.ImGui.IsWindowHovered();

                // ★ 场景标签栏（P0）：画在视口窗口内部顶部 ⇒ 不新增窗口、不动用户 imgui.ini 布局。
                //   必须在 GetContentRegionAvail 之前画：标签栏会吃掉 ~28px 高度，
                //   否则 RT 尺寸会把标签栏那一条也算进去 ⇒ 世界按"更高"的分辨率绘制，
                //   与叠加层/设计分辨率错位（本面板末尾那条硬断言会直接炸）。
                _tabBar.Draw();

                var avail = ImGuiNET.ImGui.GetContentRegionAvail();
                int w = Math.Max(64, (int)avail.X);
                int h = Math.Max(64, (int)avail.Y);

                // 视口 RT 尺寸 = 面板内容区尺寸（占比变化 → RT 随之重建）
                _app.EnsureViewportTarget(w, h);

                var p0 = ImGuiNET.ImGui.GetCursorScreenPos();
                _app.ViewportScreenRect = new Microsoft.Xna.Framework.Rectangle((int)p0.X, (int)p0.Y, w, h);

                // ★ 视口 RT 内容断言（自检、一次）：此时场景已渲染进 RT 且 RT 已解除绑定
                //   （RenderManager 帧末解除），读回内容才有效。
                if (_app.IsSelfCheck && !_rtChecked && _app.ViewportTarget != null)
                {
                    _rtChecked = true;
                    var rt = _app.ViewportTarget;
                    var px = new Microsoft.Xna.Framework.Color[rt.Width * rt.Height];
                    rt.GetData(px);
                    int nb = 0;
                    foreach (var c in px) if (c.R > 18 || c.G > 18 || c.B > 18) nb++;
                    double ratio = (double)nb / px.Length;
                    var rm2 = _app.RenderManager as StoneEngine.Rendering.RenderManager;
                    var actScene = _app.Scenes?.Current;
                    Console.WriteLine(
                        $"[视口诊断] RT={rt.Width}x{rt.Height} 非黑={ratio:P1} | PresentTarget={(rm2?.PresentTarget != null ? "OK" : "null")} " +
                        $"| PresentRectInTarget={(rm2 != null ? rm2.PresentRectInTarget.ToString() : "-")} " +
                        $"| 活动场景={actScene?.GetType().Name ?? "null"} 根节点数={actScene?.Nodes?.Root?.Children?.Count ?? -1} " +
                        $"| 虚拟分辨率={_app.VirtualResolution.Width}x{_app.VirtualResolution.Height} " +
                        $"| 适配={_app.AdapterMode} | 面板内容区={w}x{h}");
                    // ★ 硬断言：设计分辨率必须 == 视口 RT 尺寸。
                    //   两者不一致 ⇒ 世界按旧尺寸绘制、叠加层按新尺寸绘制 ⇒ 内容与 gizmo/网格整体错位
                    //   （实测：内容缩放 0.66×、gizmo 0.49×，比值正好是呈现缩放）。
                    if (_app.VirtualResolution.Width != rt.Width || _app.VirtualResolution.Height != rt.Height)
                    {
                        throw new InvalidOperationException(
                            $"[SelfCheck] 设计分辨率 {_app.VirtualResolution.Width}x{_app.VirtualResolution.Height} " +
                            $"≠ 视口 RT {rt.Width}x{rt.Height}（世界与叠加层会用不同尺寸绘制 ⇒ 整体错位）");
                    }
                    // ⚠ 实测：本后端在此处 GetData 读回全 0（屏幕却显示着来自该 RT 的内容）
                    //    ⇒ 该读数不可作为判据，降级为诊断输出（不 throw）。
                    //    真正的硬校验仍是「渲染真实性 PASS」（整屏）+ 用户目视。
                    Console.WriteLine(
                        $"[SelfCheck][诊断] 视口 RT 读回：{rt.Width}x{rt.Height} 非黑 {ratio:P0}（{nb}/{px.Length}）" +
                        "（注：此读数在本后端不可靠，仅作观测）");
                }

                nint tex = _app.ViewportTextureId;
                if (tex != nint.Zero)
                {
                    ImGuiNET.ImGui.Image(tex, new System.Numerics.Vector2(w, h));
                    // ★ 运行时边框/标签画在本面板的 draw list 里（不是前景）：前景会压住菜单下拉，
                    //   实测「运行」菜单项被橙线横穿。面板内绘制 ⇒ 菜单/弹窗天然在它之上。
                    if (_app.IsPlaying)
                    {
                        _app.DrawViewportRuntimeFrame(
                            ImGuiNET.ImGui.GetWindowDrawList(), p0,
                            new System.Numerics.Vector2(p0.X + w, p0.Y + h));
                    }
                    // 控件列表（Toolbox）拖入：在视口内松开 → 按落点添加控件/组合控件实例。
                    if (_app.GuiEditMode && !_app.IsPlaying
                        && (_app.GuiToolboxDragType != null || _app.GuiToolboxDragTemplate != null)
                        && ImGuiNET.ImGui.IsItemHovered()
                        && ImGuiNET.ImGui.IsMouseReleased(ImGuiMouseButton.Left))
                    {
                        var mouse = ImGuiNET.ImGui.GetMousePos();
                        var local = new System.Numerics.Vector2(mouse.X - p0.X, mouse.Y - p0.Y);
                        Microsoft.Xna.Framework.Vector2 design = _app.GuiViewTransform.ToDesign(
                            new Microsoft.Xna.Framework.Vector2(local.X, local.Y));
                        string? draggedTemplate = _app.GuiToolboxDragTemplate;
                        string? draggedType = _app.GuiToolboxDragType;
                        _app.ClearGuiToolboxDrag();
                        if (!string.IsNullOrEmpty(draggedTemplate))
                            _app.AddGuiCompositeAt(draggedTemplate, design);
                        else if (!string.IsNullOrEmpty(draggedType))
                            _app.AddGuiControlAt(draggedType, design);
                    }

                    // 视口拖放：模板 → 世界落点实例化；场景 → 以标签页打开。
                    // ★ 两个 payload 合并在同一个 BeginDragDropTarget 里处理（对同一 item 连开两次目标不可靠）。
                    string? droppedTemplateName = StoneEngine.Editor.Scenes.NodeTemplateDragDrop.PendingAssetName;
                    string? droppedScenePath = StoneEngine.Editor.Scenes.SceneTabDragDrop.PendingScenePath;
                    bool draggingOverViewport = !_app.IsPlaying
                        && (droppedTemplateName is { Length: > 0 } || droppedScenePath is { Length: > 0 });
                    if (draggingOverViewport && ImGuiNET.ImGui.IsItemHovered())
                    {
                        ImGuiNET.ImGui.GetWindowDrawList().AddRect(
                            p0, new System.Numerics.Vector2(p0.X + w, p0.Y + h), 0xCC40A0FFu, 0f,
                            ImGuiNET.ImDrawFlags.None, 2f);
                        ImGuiNET.ImGui.SetTooltip(droppedScenePath is { Length: > 0 }
                            ? "松开：以标签页打开场景《" + System.IO.Path.GetFileName(droppedScenePath) + "》"
                            : "松开：在此落点实例化模板");
                        if (ImGuiNET.ImGui.BeginDragDropTarget())
                        {
                            try
                            {
                                ImGuiNET.ImGui.AcceptDragDropPayload(StoneEngine.Editor.Scenes.SceneTabDragDrop.PayloadId);
                                ImGuiNET.ImGui.AcceptDragDropPayload(StoneEngine.Editor.Scenes.NodeTemplateDragDrop.PayloadId);
                                if (ImGuiNET.ImGui.IsMouseReleased(ImGuiMouseButton.Left))
                                {
                                    if (droppedScenePath is { Length: > 0 })
                                    {
                                        _app.OpenSceneTab(droppedScenePath, focus: true);
                                        StoneEngine.Editor.Scenes.SceneTabDragDrop.Clear();
                                    }
                                    else if (droppedTemplateName is { Length: > 0 })
                                    {
                                        var mousePos = ImGuiNET.ImGui.GetMousePos();
                                        var local = new System.Numerics.Vector2(mousePos.X - p0.X, mousePos.Y - p0.Y);
                                        var designPoint = new Microsoft.Xna.Framework.Vector2(local.X, local.Y);
                                        Microsoft.Xna.Framework.Vector2 world = _app.EditScene?.EditorCamera is { } cam
                                            ? cam.ScreenToWorld(designPoint)
                                            : designPoint;
                                        _app.InstantiateTemplate(droppedTemplateName, null,
                                            new Microsoft.Xna.Framework.Vector3(world.X, world.Y, 0f));
                                        StoneEngine.Editor.Scenes.NodeTemplateDragDrop.Clear();
                                    }
                                }
                            }
                            finally
                            {
                                ImGuiNET.ImGui.EndDragDropTarget();
                            }
                        }
                    }

                    // 视口右键控件：弹出功能菜单（复制/剪切/粘贴/删除/顺序）。
                    if (_app.GuiEditMode && !_app.IsPlaying && _app.ActiveGuiSession is { } ctxSession
                        && ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Right))
                    {
                        var mouse = ImGuiNET.ImGui.GetMousePos();
                        var local = new System.Numerics.Vector2(mouse.X - p0.X, mouse.Y - p0.Y);
                        Microsoft.Xna.Framework.Vector2 design = _app.GuiViewTransform.ToDesign(
                            new Microsoft.Xna.Framework.Vector2(local.X, local.Y));
                        StoneEngine.GUI.GuiNodeData? hit = StoneEngine.GUI.GuiTreeLayout.HitTest(
                            ctxSession.Root, design, ctxSession.RectOverride, ctxSession.VisibleOverride);
                        if (hit != null && StoneEngine.GUI.GuiControlFactory.IsNonVisual(hit.Type)) hit = null;
                        if (hit != null)
                        {
                            if (!ctxSession.IsSelected(hit)) ctxSession.Select(hit);
                            ImGuiNET.ImGui.OpenPopup("##gui_viewport_ctx");
                        }
                    }
                    if (ImGuiNET.ImGui.BeginPopup("##gui_viewport_ctx"))
                    {
                        if (_app.IsPlaying)
                        {
                            // 预览运行中：若有残留菜单，立即关闭（不显示任何编辑项）。
                            ImGuiNET.ImGui.CloseCurrentPopup();
                        }
                        else
                        {
                            var popupSession = _app.ActiveGuiSession;
                            if (popupSession != null)
                            {
                                bool hasSelection = popupSession.Primary != null;
                                if (ImGuiNET.ImGui.MenuItem("复制", "Ctrl+C", false, hasSelection))
                                    popupSession.CopySelection();
                                if (ImGuiNET.ImGui.MenuItem("剪切", "Ctrl+X", false, hasSelection))
                                    popupSession.CutSelection();
                                if (ImGuiNET.ImGui.MenuItem("粘贴", "Ctrl+V"))
                                    popupSession.Paste();
                                ImGuiNET.ImGui.Separator();
                                if (ImGuiNET.ImGui.MenuItem("删除", "Del", false, hasSelection))
                                    popupSession.DeleteSelected();
                                ImGuiNET.ImGui.Separator();
                                if (ImGuiNET.ImGui.MenuItem("上移", "", false, hasSelection))
                                    popupSession.MoveSelected(-1);
                                if (ImGuiNET.ImGui.MenuItem("下移", "", false, hasSelection))
                                    popupSession.MoveSelected(+1);
                                if (ImGuiNET.ImGui.MenuItem("置顶", "", false, hasSelection))
                                    popupSession.MoveSelectedToEnd(+1);
                                if (ImGuiNET.ImGui.MenuItem("置底", "", false, hasSelection))
                                    popupSession.MoveSelectedToEnd(-1);
                            }
                        }
                        ImGuiNET.ImGui.EndPopup();
                    }
                }
                else
                {
                    ImGuiNET.ImGui.TextDisabled("（视口纹理不可用）");
                }
            }
            finally
            {
                ImGuiNET.ImGui.End();
            }
        }
    }
}
