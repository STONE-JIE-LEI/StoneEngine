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
        private Microsoft.Xna.Framework.Vector3 _sceneMenuWorld;
        private System.Numerics.Vector2 _sceneMenuShotPos;

        /// <summary>自检采样计数：等 RenderManager 用真实的 <c>PresentTarget</c> 完整跑过两帧再采样。</summary>
        private int _rtCheckFrames;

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

                // ★ RT 刚建/刚改尺寸：立刻补渲染一帧再取图。否则这一帧是
                //   「用旧矩形（甚至没有 RT）渲出的世界 + 用新矩形画的叠加层」，肉眼就是"取景框比画面大"；
                //   而编辑器是按需重绘的，静态画面会一直停在那错误的一帧。
                if (_app.ViewportNeedsRender) _app.RenderViewportNow();
                var p0 = ImGuiNET.ImGui.GetCursorScreenPos();
                _app.ViewportScreenRect = new Microsoft.Xna.Framework.Rectangle((int)p0.X, (int)p0.Y, w, h);

                // ★ 视口 RT 内容断言（自检、一次）：此时场景已渲染进 RT 且 RT 已解除绑定
                //   （RenderManager 帧末解除），读回内容才有效。
                // ★★ 必须等两帧：视口 RT 是在拿到面板尺寸的那一帧末尾才挂到 RenderManager.PresentTarget
                //   上的，那一帧的 PresentRectInTarget 仍是「PresentTarget == null → 按窗口视口」算出的旧值。
                //   首帧采样会读到 1439x809（窗口信箱）这类与视口 RT 无关的数字，误判成"呈现矩形错"。
                if (_app.IsSelfCheck && !_rtChecked && _app.ViewportTarget != null) _rtCheckFrames++;
                if (_app.IsSelfCheck && !_rtChecked && _rtCheckFrames >= 3 && _app.ViewportTarget != null)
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
                    StoneEngine.Core.Size2 vpRenderRes = _app.GetRenderResolutionFor(
                        new StoneEngine.Core.Size2(rt.Width, rt.Height));
                    Console.WriteLine(
                        $"[视口诊断] RT={rt.Width}x{rt.Height} 非黑={ratio:P1} | PresentTarget={(rm2?.PresentTarget != null ? "OK" : "null")} " +
                        $"| 目标尺寸={(rm2?.PresentTarget != null ? $"{rm2.PresentTarget.Width}x{rm2.PresentTarget.Height}" : "-")} " +
                        $"| PresentRectInTarget={(rm2 != null ? rm2.PresentRectInTarget.ToString() : "-")} " +
                        $"| 活动场景={actScene?.GetType().Name ?? "null"} 根节点数={actScene?.Nodes?.Root?.Children?.Count ?? -1} " +
                        $"| 虚拟分辨率={_app.VirtualResolution.Width}x{_app.VirtualResolution.Height} " +
                        $"| 渲染分辨率={vpRenderRes.Width}x{vpRenderRes.Height} " +
                        $"| 适配={_app.AdapterMode} | 面板内容区={w}x{h}");
                    // ★ 硬断言（2026-12-11 改口径）：设计分辨率<b>不再</b>要求等于视口 RT 尺寸。
                    //   视口面板可以是任意比例，世界 RT 按设计宽高比信箱缩放进它（与 Player 同一条公式）；
                    //   面板比例 ≠ 设计比例时出现黑边，这是 WYSIWYG 的正确表现。
                    //   真正必须成立的是「呈现矩形宽高比 == 设计分辨率宽高比」，否则世界被非等比拉伸。
                    //   旧断言（VR == RT）正是"编辑器改视口就改设计口径"的固化，已废弃。
                    if (rm2 != null && _app.AdapterMode != StoneEngine.ViewportAdapterMode.Stretch)
                    {
                        var presentRect = rm2.PresentRectInTarget;
                        var design = _app.VirtualResolution;
                        if (_app.CameraBoundsOverride is StoneEngine.Core.Size2 freeSpace
                            && freeSpace.Width > 0 && freeSpace.Height > 0)
                        {
                            // 编辑态自由比例视口（2026-12-16）：相机坐标系=视口 RT 像素空间，世界直接铺满整个 RT，
                            // 无信箱黑边；面板缩小/放大不改变场景缩放（1 单位=1 像素@zoom1），只改变可视范围。
                            if (presentRect.X != 0 || presentRect.Y != 0
                                || presentRect.Width != rt.Width || presentRect.Height != rt.Height
                                || freeSpace.Width != rt.Width || freeSpace.Height != rt.Height)
                            {
                                throw new InvalidOperationException(
                                    $"[SelfCheck] 自由比例视口呈现矩形 {presentRect} 应铺满视口 RT {rt.Width}x{rt.Height}" +
                                    $"（相机空间覆盖={freeSpace.Width}x{freeSpace.Height}）");
                            }
                        }
                        else
                        {
                            float designAspect = design.Height > 0 ? design.Width / (float)design.Height : 0f;
                            float presentAspect = presentRect.Height > 0 ? presentRect.Width / (float)presentRect.Height : 0f;
                            if (presentRect.Width <= 0 || presentRect.Height <= 0
                                || System.Math.Abs(designAspect - presentAspect) > 0.01f)
                            {
                                throw new InvalidOperationException(
                                    $"[SelfCheck] 呈现矩形 {presentRect.Width}x{presentRect.Height} 宽高比 {presentAspect:F3} " +
                                    $"≠ 设计分辨率 {design.Width}x{design.Height} 宽高比 {designAspect:F3}（世界会被非等比拉伸）");
                            }
                            // 呈现矩形必须落在呈现目标内 —— 越界意味着世界被裁掉（不是信箱）。
                            if (presentRect.X < 0 || presentRect.Y < 0
                                || presentRect.Right > rt.Width || presentRect.Bottom > rt.Height)
                            {
                                throw new InvalidOperationException(
                                    $"[SelfCheck] 呈现矩形 {presentRect} 越出视口 RT {rt.Width}x{rt.Height}（世界会被裁切）");
                            }
                        }
                    }

                    // ★ UI 空间契约（2026-12-12 深夜统一绘制模型后）：
                    //   布局空间 = 设计画布（Desktop.Width/Height == 设计分辨率）；
                    //   绘制缩放 = Desktop.Presentation（设计→表面，与世界的呈现矩形一致）；
                    //   指针缩放恒为 1（设计坐标换算由 Desktop 的逆矩阵完成）。
                    foreach (StoneEngine.Nodes.Node guiNode in StoneEngine.Scene.EnumerateAllNodesRecursive(actScene))
                    {
                        var guiDesktop = guiNode.GetComponent<StoneEngine.GUI.UIDesktop>()?.Desktop;
                        if (guiDesktop == null) continue;
                        var design = _app.VirtualResolution;
                        if (guiDesktop.Width != design.Width || guiDesktop.Height != design.Height)
                        {
                            throw new InvalidOperationException(
                                $"[SelfCheck] UI 布局空间错位：Desktop={guiDesktop.Width}x{guiDesktop.Height} " +
                                $"≠ 设计分辨率 {design.Width}x{design.Height}（UI 应按设计画布排版）");
                        }
                        var presentRect2 = rm2?.PresentRectInTarget ?? new Microsoft.Xna.Framework.Rectangle(0, 0, rt.Width, rt.Height);
                        float expectSx = presentRect2.Width / (float)System.Math.Max(1, design.Width);
                        float expectSy = presentRect2.Height / (float)System.Math.Max(1, design.Height);
                        var pres = guiDesktop.Presentation;
                        if (System.Math.Abs(pres.ScaleX - expectSx) > 1e-2f || System.Math.Abs(pres.ScaleY - expectSy) > 1e-2f)
                        {
                            throw new InvalidOperationException(
                                $"[SelfCheck] UI 呈现缩放错位：Presentation={pres.ScaleX:F4}x{pres.ScaleY:F4} " +
                                $"期望 {expectSx:F4}x{expectSy:F4}（= 呈现矩形/设计画布，与世界同源）");
                        }
                        var got = guiDesktop.PointerScale;
                        if (System.Math.Abs(got.X - 1f) > 1e-3f || System.Math.Abs(got.Y - 1f) > 1e-3f)
                        {
                            throw new InvalidOperationException(
                                $"[SelfCheck] UI 指针缩放应为 1（换算交给呈现变换逆矩阵）：PointerScale={got.X:F4},{got.Y:F4}");
                        }
                        Console.WriteLine(
                            $"[UI 空间] Desktop={guiDesktop.Width}x{guiDesktop.Height}（设计画布） " +
                            $"表面={guiDesktop.SurfaceSize} Presentation={pres.ScaleX:F3}x{pres.ScaleY:F3} " +
                            $"PointerOffset={guiDesktop.PointerOffset} PointerScale={got}");
                        break;
                    }
                    // ⚠ 实测：本后端在此处 GetData 读回全 0（屏幕却显示着来自该 RT 的内容）
                    //    ⇒ 该读数不可作为判据，降级为诊断输出（不 throw）。
                    //    真正的硬校验仍是「渲染真实性 PASS」（整屏）+ 用户目视。
                    Console.WriteLine(
                        $"[SelfCheck][诊断] 视口 RT 读回：{rt.Width}x{rt.Height} 非黑 {ratio:P0}（{nb}/{px.Length}）" +
                        "（注：此读数在本后端不可靠，仅作观测）");
                }

                // ===== UI 布局诊断 HUD（GUI 编辑态自动显示；视图菜单可常显）=====
                // 目的：在用户机器上（不同 DPI/窗口）直接读到"表面/设计/呈现变换/指针/根/选中控件"的真实数字，
                // 不用靠猜。数字之间任何一个不匹配，就是 UI 与叠加层分叉的那一环。
                if (_app.GuiEditMode || _app.Flags.ShowGuiDebugHud)
                {
                    try
                    {
                        var rmHud = _app.RenderManager as StoneEngine.Rendering.RenderManager;
                        var liveHud = _app.GuiPreview.Desktop;
                        var designHud = _app.VirtualResolution;
                        StoneEngine.Core.Size2 hudRender = _app.ViewportTarget is { } hudRt
                            ? _app.GetRenderResolutionFor(new StoneEngine.Core.Size2(hudRt.Width, hudRt.Height))
                            : default(StoneEngine.Core.Size2);
                        var hud = new System.Text.StringBuilder();
                        hud.AppendLine($"视口RT={(_app.ViewportTarget == null ? "-" : $"{_app.ViewportTarget.Width}x{_app.ViewportTarget.Height}")} 面板={w}x{h} 窗口={_app.Window.ClientBounds.Width}x{_app.Window.ClientBounds.Height}");
                        hud.AppendLine($"呈现矩形={(rmHud == null ? "-" : rmHud.PresentRectInTarget.ToString())} 设计={designHud.Width}x{designHud.Height}");
                        hud.AppendLine($"渲染分辨率={(hudRender.Width > 0 ? $"{hudRender.Width}x{hudRender.Height}" : "-")}（世界层；UI 原生 1:1）");
                        if (liveHud != null)
                        {
                            var p = liveHud.Presentation;
                            hud.AppendLine($"Desktop 表面={liveHud.SurfaceSize} 设计画布={liveHud.DesignSize} 根={(liveHud.Controls.FirstOrDefault() is { } r ? $"{r.Location}/{r.Size}" : "-")}");
                            hud.AppendLine($"Presentation={p.ScaleX:F4}x{p.ScaleY:F4} offset=({p.OffsetX:F1},{p.OffsetY:F1}) PointerOffset={liveHud.PointerOffset} PointerScale={liveHud.PointerScale}");
                        }
                        hud.AppendLine($"叠加层变换={_app.GuiViewTransform} 呈现缩放={_app.GuiViewTransform.ScaleX:F4}x{_app.GuiViewTransform.ScaleY:F4}");
                        ImGuiNET.ImGui.GetWindowDrawList().AddText(p0 + new System.Numerics.Vector2(6f, 6f), 0xFF00FFFFu, hud.ToString());
                    }
                    catch { }
                }
                nint tex = _app.ViewportTextureId;
                if (tex != nint.Zero)
                {
                    ImGuiNET.ImGui.Image(tex, new System.Numerics.Vector2(w, h));
                    // 默认场景视口右键菜单：无选中 → 添加节点 / 视口缩放；选中节点 → 节点编辑。
                    // 与 GUI 控件右键菜单、画布内容右键菜单互斥（后两者在各自作用域内处理）。
                    if (ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Right)
                        && SceneViewportContextMenu.CanOpen(_app))
                    {
                        var mousePos = ImGuiNET.ImGui.GetMousePos();
                        var local = new System.Numerics.Vector2(mousePos.X - p0.X, mousePos.Y - p0.Y);
                        var designPoint = new Microsoft.Xna.Framework.Vector2(local.X, local.Y);
                        Microsoft.Xna.Framework.Vector2 world = _app.EditScene?.EditorCamera is { } menuCam
                            ? menuCam.ScreenToWorld(designPoint)
                            : designPoint;
                        _sceneMenuWorld = new Microsoft.Xna.Framework.Vector3(world.X, world.Y, 0f);
                        ImGuiNET.ImGui.SetNextWindowPos(mousePos);
                        ImGuiNET.ImGui.OpenPopup(SceneViewportContextMenu.PopupId);
                    }
                    // 取证：--panel=viewport-menu / viewport-node-menu 打开默认视口右键菜单。
                    if (_app.IsPanelShot
                        && _app.PanelShotId is "viewport-menu" or "viewport-node-menu")
                    {
                        bool wantsSelected = _app.PanelShotId == "viewport-node-menu";
                        bool hasSelected = _app.SelectedNodeGuid is Guid selGuid
                            && _app.FindLiveNode(selGuid) != null;
                        if (wantsSelected == hasSelected && SceneViewportContextMenu.CanOpen(_app))
                        {
                            var shotMouse = new System.Numerics.Vector2(p0.X + w * 0.52f, p0.Y + h * 0.38f);
                            var shotDesign = new Microsoft.Xna.Framework.Vector2(
                                shotMouse.X - p0.X, shotMouse.Y - p0.Y);
                            Microsoft.Xna.Framework.Vector2 shotWorld =
                                _app.EditScene?.EditorCamera is { } shotCam
                                    ? shotCam.ScreenToWorld(shotDesign)
                                    : shotDesign;
                            _sceneMenuWorld = new Microsoft.Xna.Framework.Vector3(shotWorld.X, shotWorld.Y, 0f);
                            _sceneMenuShotPos = shotMouse;
                            ImGuiNET.ImGui.SetNextWindowPos(shotMouse);
                            ImGuiNET.ImGui.OpenPopup(SceneViewportContextMenu.PopupId);
                        }
                    }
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
                    // 纹理 → 世界落点创建 Sprite 节点。
                    // ★ 多个 payload 合并在同一个 BeginDragDropTarget 里处理（对同一 item 连开两次目标不可靠）。
                    string? droppedTemplateName = StoneEngine.Editor.Scenes.NodeTemplateDragDrop.PendingAssetName;
                    string? droppedScenePath = StoneEngine.Editor.Scenes.SceneTabDragDrop.PendingScenePath;
                    string? droppedTextureName = StoneEngine.Editor.Scenes.AssetDragDrop.PendingAssetName;
                    // 拖拽在视口外取消时清掉残留资产名（避免之后仅悬停就出现落点预览）。
                    if (droppedTextureName is { Length: > 0 }
                        && !ImGuiNET.ImGui.IsMouseDown(ImGuiMouseButton.Left)
                        && !ImGuiNET.ImGui.IsMouseReleased(ImGuiMouseButton.Left))
                    {
                        StoneEngine.Editor.Scenes.AssetDragDrop.Clear();
                        droppedTextureName = null;
                    }
                    bool draggingOverViewport = !_app.IsPlaying
                        && (droppedTemplateName is { Length: > 0 } || droppedScenePath is { Length: > 0 }
                            || droppedTextureName is { Length: > 0 });
                    // ★ 拖拽期间源 item 处于 Active 状态，普通 IsItemHovered 会被“被活动项阻塞”规则判 false；
                    //   必须允许 BlockedByActiveItem，否则目标永远不会进入 BeginDragDropTarget。
                    if (draggingOverViewport && ImGuiNET.ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem))
                    {
                        ImGuiNET.ImGui.GetWindowDrawList().AddRect(
                            p0, new System.Numerics.Vector2(p0.X + w, p0.Y + h), 0xCC40A0FFu, 0f,
                            ImGuiNET.ImDrawFlags.None, 2f);
                        ImGuiNET.ImGui.SetTooltip(droppedScenePath is { Length: > 0 }
                            ? "松开：以标签页打开场景《" + System.IO.Path.GetFileName(droppedScenePath) + "》"
                            : droppedTemplateName is { Length: > 0 }
                                ? "松开：在此落点实例化模板"
                                : "松开：在此落点创建 Sprite 节点");
                        if (droppedTextureName is { Length: > 0 })
                        {
                            // 落点预览：鼠标处的方框即 Sprite 节点锚点（默认中心 Pivot）。
                            var mouse = ImGuiNET.ImGui.GetMousePos();
                            const float half = 16f;
                            ImGuiNET.ImGui.GetWindowDrawList().AddRect(
                                new System.Numerics.Vector2(mouse.X - half, mouse.Y - half),
                                new System.Numerics.Vector2(mouse.X + half, mouse.Y + half),
                                0xCC40A0FFu, 0f, ImGuiNET.ImDrawFlags.None, 2f);
                        }
                        if (ImGuiNET.ImGui.BeginDragDropTarget())
                        {
                            try
                            {
                                // 用 AcceptDragDropPayload 的返回值判定“当前真正被接受的 payload 类型”，
                                // 不依赖静态资产名是否存在（取消拖拽后静态名可能残留）。
                                bool acceptedScene = false, acceptedTemplate = false, acceptedTexture = false;
                                unsafe
                                {
                                    acceptedScene = ImGuiNET.ImGui
                                        .AcceptDragDropPayload(StoneEngine.Editor.Scenes.SceneTabDragDrop.PayloadId).NativePtr != null;
                                    if (!acceptedScene)
                                    {
                                        acceptedTemplate = ImGuiNET.ImGui
                                            .AcceptDragDropPayload(StoneEngine.Editor.Scenes.NodeTemplateDragDrop.PayloadId).NativePtr != null;
                                        if (!acceptedTemplate)
                                        {
                                            acceptedTexture = ImGuiNET.ImGui
                                                .AcceptDragDropPayload(StoneEngine.Editor.Scenes.AssetDragDrop.PayloadId).NativePtr != null;
                                        }
                                    }
                                }
                                if (ImGuiNET.ImGui.IsMouseReleased(ImGuiMouseButton.Left))
                                {
                                    if (acceptedScene && droppedScenePath is { Length: > 0 })
                                    {
                                        _app.OpenSceneTab(droppedScenePath, focus: true);
                                        StoneEngine.Editor.Scenes.SceneTabDragDrop.Clear();
                                    }
                                    else if (acceptedTemplate && droppedTemplateName is { Length: > 0 })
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
                                    else if (acceptedTexture && droppedTextureName is { Length: > 0 })
                                    {
                                        var mousePos = ImGuiNET.ImGui.GetMousePos();
                                        var local = new System.Numerics.Vector2(mousePos.X - p0.X, mousePos.Y - p0.Y);
                                        var designPoint = new Microsoft.Xna.Framework.Vector2(local.X, local.Y);
                                        Microsoft.Xna.Framework.Vector2 world = _app.EditScene?.EditorCamera is { } cam
                                            ? cam.ScreenToWorld(designPoint)
                                            : designPoint;
                                        _app.CreateSpriteFromTexture(droppedTextureName,
                                            new Microsoft.Xna.Framework.Vector3(world.X, world.Y, 0f));
                                        StoneEngine.Editor.Scenes.AssetDragDrop.Clear();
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

                    if (_app.IsPanelShot
                        && _app.PanelShotId is "viewport-menu" or "viewport-node-menu")
                        ImGuiNET.ImGui.SetNextWindowPos(_sceneMenuShotPos, ImGuiCond.Always);
                    if (ImGuiNET.ImGui.BeginPopup(SceneViewportContextMenu.PopupId))
                    {
                        SceneViewportContextMenu.Draw(_app, _sceneMenuWorld);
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
