using System;
using System.Collections.Generic;
using System.Numerics;
using ImGuiNET;
using StoneEngine.Editor.SceneViewport;
using StoneEngine.Rendering;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 「选择穿透」候选面板：点击处命中多个节点时，在鼠标旁列出全部节点（按图层 → 对象 Order 排序）。
    /// 行点击即选中对应节点并收起；Esc、右上角 ×、点击面板外或其它选择动作都会收起。
    /// <para>
    /// 视觉（2026-12-27 像素对齐版）：标题行（列表图标 + 选择穿透 + 命中数药丸 + 排序方向药丸 + 自绘关闭）；
    /// 两行式候选卡片（单选圆点 + 节点名 + 图层彩色徽标 / 缩进 Order 小字）；选中 = 强调色淡底 + 左侧强调条 + 实心单选。
    /// </para>
    /// <para>
    /// ★ 所有矩形/边界/中心都取整到屏幕像素（先按逻辑尺寸 × 缩放求值再四舍五入），尺寸优先取偶数，避免 125%/175%
    /// 缩放下的半像素边与 1~2px 错位；文字按实际字形墨迹中心对齐到控件中心（<see cref="InkOffset"/> 校正 ImGui
    /// 行盒中心的字形下偏），而不是让图标/药丸/单选点各自按行盒中心摆放。
    /// </para>
    /// 纯视图：数据与状态机在 <see cref="EditorApp"/>（SelectionPick partial）。
    /// </summary>
    internal static class SelectionPickerPanel
    {
        private const float PanelWidth = 340f;
        private const float RowHeight = 50f;
        private const int MaxVisibleRows = 6;
        private static readonly List<Vector2> SelfCheckRowCenters = new();

        /// <summary>[自检/取证] 最近一帧绘制出的候选行中心（屏幕坐标）；用于模拟真实鼠标点选。</summary>
        internal static bool TryGetSelfCheckRowCenter(int index, out Vector2 center)
        {
            if (index >= 0 && index < SelfCheckRowCenters.Count)
            {
                center = SelfCheckRowCenters[index];
                return true;
            }
            center = default;
            return false;
        }

        /// <summary>逻辑尺寸 → 整数像素（四舍五入，远离零）。</summary>
        private static int Px(float logical, float s)
            => (int)MathF.Round(logical * s, MidpointRounding.AwayFromZero);

        /// <summary>边长/高度取偶数：中心 = 整数 + 边长/2 仍是整数，左右/上下各半像素不会错位。</summary>
        private static int Even(int value) => (value & 1) == 0 ? value : value + 1;

        /// <summary>
        /// ImGui 文本以行盒顶为锚点绘制，而 CJK/拉丁字形的可见墨迹中心通常在行盒中心下方约 3.5% 字号处。
        /// 控件（图标/药丸/单选点）以墨迹中心对齐时，文字顶 = 目标中心 − 行高/2 − InkOffset；统一由此计算。
        /// </summary>
        private static int InkOffset(float fontSize)
            => (int)MathF.Round(fontSize * 0.035f, MidpointRounding.AwayFromZero);

        /// <summary>把一行文本按「可见墨迹中心 = 目标 Y」求其绘制顶 Y（像素取整）。</summary>
        private static int TextTopForInkCenter(int inkCenterY, float lineHeight, float fontSize)
            => inkCenterY - (int)MathF.Round(lineHeight * 0.5f, MidpointRounding.AwayFromZero) - InkOffset(fontSize);

        private static int TextW(string text) => (int)MathF.Ceiling(ImGuiNET.ImGui.CalcTextSize(text).X);

        public static void Draw(EditorApp app)
        {
            SelfCheckRowCenters.Clear();
            if (!app.SelectionPickerOpen) return;
            if (app.GuiEditMode || app.IsPlaying)
            {
                app.CloseSelectionPicker();
                return;
            }
            if (ImGuiNET.ImGui.IsKeyPressed(ImGuiNET.ImGuiKey.Escape, false))
            {
                app.CloseSelectionPicker();
                return;
            }

            IReadOnlyList<ScenePickerHit> hits = app.SelectionPickerHits;
            if (hits.Count == 0)
            {
                app.CloseSelectionPicker();
                return;
            }
            if (!ReferenceEquals(app.SelectionPickerContextScene, app.EditScene))
            {
                // 已切换标签/场景：列表里的节点属于旧场景，自动收起。
                app.CloseSelectionPicker();
                return;
            }
            if (app.SelectedNodeGuid != app.SelectionPickerSelectionAtOpen)
            {
                // 外部（Undo/Redo、层级选择等）改变了选中：列表已过期，自动收起。
                app.CloseSelectionPicker();
                return;
            }

            float s = Math.Clamp(ImGuiNET.ImGui.GetFontSize() / 18f, 0.65f, 3f);
            float fontSize = ImGuiNET.ImGui.GetFontSize();
            float lineH = ImGuiNET.ImGui.GetTextLineHeight();
            float smallFontSize = fontSize * 0.8f;
            float smallLineH = lineH * 0.8f;
            int inkShift = InkOffset(fontSize);
            int smallInkShift = InkOffset(smallFontSize);

            // —— 像素栅格：所有尺寸取整；宽/高/头部/行高取偶数，保证中心是整数像素。——
            int padX = Px(12f, s);
            int padY = Px(9f, s);
            int width = Even(Px(PanelWidth, s));
            int headerH = Even(Px(34f, s));
            int rowH = Even(Px(RowHeight, s));
            int innerW = width - padX * 2;
            int iconSize = Even(Px(24f, s));
            int iconGap = Px(8f, s);
            int titleCountGap = Px(8f, s);
            int countPadX = Px(7f, s);
            int sortPadX = Px(8f, s);
            int controlGap = Px(6f, s);
            int closeSize = Even(Px(24f, s));
            int countPillH = Even((int)MathF.Round(lineH - 2f * s, MidpointRounding.AwayFromZero));
            int sortPillH = Even((int)MathF.Round(lineH + 2f * s, MidpointRounding.AwayFromZero));
            int cardInset = Px(2f, s);
            int rightPad = Px(8f, s);
            int anchorOff = Px(16f, s);

            // 可用区域：排除主视口 WorkPos 之外（菜单栏）与自定义底部状态栏 24px；按锚点上下可容纳行数决定
            // 面板显示几行（最多 6 行，超出滚动）与放在锚点下方还是上方，避免高 UI 缩放下被底/顶裁切。
            ImGuiViewportPtr vp = ImGuiNET.ImGui.GetMainViewport();
            int vpX = (int)MathF.Round(vp.WorkPos.X);
            int vpY = (int)MathF.Round(vp.WorkPos.Y);
            int vpW = (int)MathF.Floor(vp.WorkSize.X);
            int vpH = (int)MathF.Floor(vp.WorkSize.Y);
            int anchorX = (int)MathF.Round(app.SelectionPickerAnchor.X);
            int anchorY = (int)MathF.Round(app.SelectionPickerAnchor.Y);
            int topSafe = vpY + 8;
            int bottomSafe = vpY + vpH - 8 - 24;   // 底部状态栏高度（固定 24px）
            int anchorTopY = anchorY + anchorOff;
            int anchorBottomY = anchorY - anchorOff;
            int spaceBelow = Math.Max(0, bottomSafe - anchorTopY);
            int spaceAbove = Math.Max(0, anchorBottomY - topSafe);
            int rowsBelow = Math.Max(1, (spaceBelow - padY * 2 - headerH) / rowH);
            int rowsAbove = Math.Max(1, (spaceAbove - padY * 2 - headerH) / rowH);
            int visibleRows = Math.Min(hits.Count, Math.Max(1, Math.Min(MaxVisibleRows, Math.Max(rowsBelow, rowsAbove))));
            bool scrollable = hits.Count > visibleRows;
            int listH = visibleRows * rowH;
            int height = padY + headerH + listH + padY;
            bool placeAbove = rowsBelow < visibleRows && rowsAbove >= visibleRows;
            int posX = anchorX + anchorOff;
            int posY = placeAbove ? anchorBottomY - height : anchorTopY;
            if (posX + width > vpX + vpW - 8) posX = anchorX - width - anchorOff;
            posX = Math.Clamp(posX, vpX + 8, Math.Max(vpX + 8, vpX + vpW - width - 8));
            posY = Math.Clamp(posY, topSafe, Math.Max(topSafe, bottomSafe - height));

            // 打开的这一帧主动获取焦点/置顶：保证候选窗口在真实点击路径里位于最前并接收鼠标。
            if (app.SelectionPickerJustOpened)
                ImGuiNET.ImGui.SetNextWindowFocus();
            ImGuiNET.ImGui.SetNextWindowPos(new Vector2(posX, posY), ImGuiCond.Always);
            ImGuiNET.ImGui.SetNextWindowSize(new Vector2(width, height), ImGuiCond.Always);

            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(padX, padY));
            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, Px(9f, s));
            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1f);
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.137f, 0.157f, 0.192f, 0.997f));
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.26f, 0.31f, 0.385f, 1f));

            bool open = true;
            bool chooseRequested = false;
            int chooseIndex = -1;
            bool closeRequested = false;

            const ImGuiWindowFlags flags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoResize
                | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoCollapse | ImGuiWindowFlags.NoSavedSettings
                | ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse;

            if (ImGuiNET.ImGui.Begin("##selection_picker", ref open, flags))
            {
                Vector2 winPosF = ImGuiNET.ImGui.GetWindowPos();
                ImDrawListPtr dl = ImGuiNET.ImGui.GetWindowDrawList();
                ImFontPtr font = ImGuiNET.ImGui.GetFont();
                int winX = (int)MathF.Round(winPosF.X);
                int winY = (int)MathF.Round(winPosF.Y);
                int contentX = winX + padX;
                int contentY = winY + padY;
                int headerCenterY = contentY + headerH / 2;

                // ===== 标题行 =====
                // 列表图标：强调色淡底圆角方块 + 三条横线（不依赖字体图标/emoji）；几何全整数。
                int iconX = contentX;
                int iconTop = headerCenterY - iconSize / 2;
                dl.AddRectFilled(new Vector2(iconX, iconTop), new Vector2(iconX + iconSize, iconTop + iconSize),
                    ImGuiNET.ImGui.ColorConvertFloat4ToU32(new Vector4(EditorUiTheme.Accent.X, EditorUiTheme.Accent.Y,
                        EditorUiTheme.Accent.Z, 0.16f)), Px(7f, s));
                int glyphBarH = Math.Max(1, Px(1.8f, s));
                int glyphBarGap = Math.Max(2, Px(4.4f, s));
                int glyphBarAreaH = glyphBarH * 3 + glyphBarGap * 2;
                int glyphBarTop = iconTop + (iconSize - glyphBarAreaH) / 2;
                for (int k = 0; k < 3; k++)
                {
                    int barW = k == 1 ? Px(8f, s) : Px(12f, s);
                    int bx = iconX + (iconSize - barW) / 2;
                    dl.AddRectFilled(new Vector2(bx, glyphBarTop + k * (glyphBarH + glyphBarGap)),
                        new Vector2(bx + barW, glyphBarTop + k * (glyphBarH + glyphBarGap) + glyphBarH),
                        ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.Accent), Math.Max(1, glyphBarH / 2f));
                }

                // 文本统一按墨迹中心 = headerCenterY 求顶 Y；标题/命中数/排序方向三者基线一致。
                int titleTop = TextTopForInkCenter(headerCenterY, lineH, fontSize);
                string title = "选择穿透";
                int titleX = contentX + iconSize + iconGap;
                dl.AddText(font, fontSize, new Vector2(titleX, titleTop),
                    ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.Text), title);
                int titleW = TextW(title);

                // 命中数药丸（强调色淡底 + 数字），与标题同一墨迹中心。
                string countText = hits.Count.ToString();
                int countW = TextW(countText);
                int countPillW = countW + countPadX * 2;
                int countPillX = titleX + titleW + titleCountGap;
                int countPillTop = headerCenterY - countPillH / 2;
                dl.AddRectFilled(new Vector2(countPillX, countPillTop),
                    new Vector2(countPillX + countPillW, countPillTop + countPillH),
                    ImGuiNET.ImGui.ColorConvertFloat4ToU32(new Vector4(EditorUiTheme.Accent.X, EditorUiTheme.Accent.Y,
                        EditorUiTheme.Accent.Z, 0.20f)), countPillH / 2f);
                dl.AddText(font, fontSize, new Vector2(countPillX + countPadX, titleTop),
                    ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.AccentHover), countText);

                // 右侧：排序方向状态药丸 + 自绘关闭按钮；文本与药丸/图标共用墨迹中心。
                string sortLabel = app.Flags.SelectionOrder == SelectionOrderDirection.Ascending ? "正序" : "倒序";
                int sortW = TextW(sortLabel);
                int sortPillW = sortW + sortPadX * 2;
                int closeX = contentX + innerW - closeSize;
                int closeTop = headerCenterY - closeSize / 2;
                int sortPillX = closeX - controlGap - sortPillW;
                int sortPillTop = headerCenterY - sortPillH / 2;
                dl.AddRectFilled(new Vector2(sortPillX, sortPillTop),
                    new Vector2(sortPillX + sortPillW, sortPillTop + sortPillH),
                    ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.SurfaceRaised), sortPillH / 2f);
                dl.AddText(font, fontSize, new Vector2(sortPillX + sortPadX, titleTop),
                    ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.TextMuted), sortLabel);

                // 排序药丸的悬停提示（只覆盖这个小药丸，不会遮挡候选行）。
                ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(sortPillX, sortPillTop));
                ImGuiNET.ImGui.InvisibleButton("##selection_sort_order", new Vector2(sortPillW, sortPillH));
                EditorUiKit.TopTip(app.Flags.SelectionOrder == SelectionOrderDirection.Ascending
                    ? "选择顺序：图层由低到高 → 对象 Order 由低到高"
                    : "选择顺序：图层由高到低 → 对象 Order 由高到低");

                // 关闭按钮：无边框；悬停时淡底圆角；X 用两条线自绘（避免主题 FrameBorder 的方框）。
                ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(closeX, closeTop));
                ImGuiNET.ImGui.InvisibleButton("##selection_close", new Vector2(closeSize, closeSize));
                bool closeHovered = ImGuiNET.ImGui.IsItemHovered();
                bool closeActive = ImGuiNET.ImGui.IsItemActive();
                if (closeHovered || closeActive)
                {
                    dl.AddRectFilled(new Vector2(closeX, closeTop), new Vector2(closeX + closeSize, closeTop + closeSize),
                        ImGuiNET.ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, closeActive ? 0.16f : 0.09f)),
                        Px(6f, s));
                }
                uint closeColor = ImGuiNET.ImGui.ColorConvertFloat4ToU32(closeHovered ? EditorUiTheme.Text : EditorUiTheme.TextMuted);
                int closeCenterX = closeX + closeSize / 2;
                int closeCenterY = closeTop + closeSize / 2;
                int xArm = Math.Max(2, Px(4.2f, s));
                float xThick = Math.Max(1f, Px(1.6f, s));
                dl.AddLine(new Vector2(closeCenterX - xArm, closeCenterY - xArm),
                    new Vector2(closeCenterX + xArm, closeCenterY + xArm), closeColor, xThick);
                dl.AddLine(new Vector2(closeCenterX + xArm, closeCenterY - xArm),
                    new Vector2(closeCenterX - xArm, closeCenterY + xArm), closeColor, xThick);
                if (ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Left) || closeActive)
                    closeRequested = true;
                EditorUiKit.TopTip("关闭  Esc");

                // 标题行与候选列表之间的细分隔线（1px 整数像素）。
                int dividerY = contentY + headerH - 1;
                dl.AddLine(new Vector2(contentX, dividerY), new Vector2(contentX + innerW, dividerY),
                    ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.BorderSoft), 1f);

                // ===== 候选行 =====
                // ★ ImGui 的 SetCursorPos 以窗口左上角（含 WindowPadding 之外）为原点：写 (0, headerH) 会把
                //   列表画到窗口最左边并向上顶 padY（实测行起点 = winPos + (0,headerH)，而标题内容从
                //   winPos + (padX,padY) 开始）→ 卡片左贴边、与标题差一个 padding、并压住图标底部。
                //   必须用 SetCursorScreenPos(contentX, contentY + headerH)，让行与标题共用同一像素内容原点。
                ImGuiNET.ImGui.SetCursorScreenPos(new Vector2(contentX, contentY + headerH));
                ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
                ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
                ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, Vector2.Zero);
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(0f, 0f, 0f, 0f));
                ImGuiNET.ImGui.BeginChild("##selection_hits", new Vector2(innerW, listH), ImGuiChildFlags.None,
                    scrollable ? ImGuiWindowFlags.None : ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
                for (int i = 0; i < hits.Count; i++)
                {
                    ScenePickerHit hit = hits[i];
                    bool selected = app.SelectedNodeGuid == hit.Node.Guid;
                    int rowW = Math.Max(1, (int)MathF.Floor(ImGuiNET.ImGui.GetContentRegionAvail().X));
                    Vector2 rowMinF = ImGuiNET.ImGui.GetCursorScreenPos();
                    int rowX = (int)MathF.Round(rowMinF.X);
                    int rowY = (int)MathF.Round(rowMinF.Y);
                    bool clicked = ImGuiNET.ImGui.InvisibleButton($"##selection_hit_{i}", new Vector2(rowW, rowH));
                    bool hovered = ImGuiNET.ImGui.IsItemHovered();
                    bool active = ImGuiNET.ImGui.IsItemActive();
                    if (clicked)
                    {
                        chooseRequested = true;
                        chooseIndex = i;
                    }

                    // 卡片矩形：行内缩进 cardInset；行高/内缩均整数 → 卡片高、中心均为整数像素。
                    int cardX0 = rowX + cardInset;
                    int cardY0 = rowY + cardInset;
                    int cardX1 = rowX + rowW - cardInset;
                    int cardY1 = rowY + rowH - cardInset;
                    int cardCenterY = (cardY0 + cardY1) / 2;
                    if (selected || hovered || active)
                    {
                        Vector4 bg = selected
                            ? new Vector4(EditorUiTheme.Accent.X, EditorUiTheme.Accent.Y, EditorUiTheme.Accent.Z,
                                active ? 0.30f : hovered ? 0.24f : 0.18f)
                            : new Vector4(1f, 1f, 1f, active ? 0.13f : 0.065f);
                        dl.AddRectFilled(new Vector2(cardX0, cardY0), new Vector2(cardX1, cardY1),
                            ImGuiNET.ImGui.ColorConvertFloat4ToU32(bg), Px(6f, s));
                    }
                    if (selected)
                    {
                        int barX = cardX0 + Math.Max(2, Px(3f, s));
                        int barW = Math.Max(2, Px(2.5f, s));
                        int barTop = cardY0 + Math.Max(4, Px(10f, s));
                        int barBottom = cardY1 - Math.Max(4, Px(10f, s));
                        dl.AddRectFilled(new Vector2(barX, barTop), new Vector2(barX + barW, barBottom),
                            ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.Accent), Math.Max(1, barW / 2f));
                    }

                    // 两行文字的墨迹中心相对卡片中心对称：nameInkCenter = cardCenter − lineH/2；
                    // orderInkCenter = cardCenter + lineH/2。单选点与二者中点同高（cardCenter）。
                    int nameInkCenter = cardCenterY - (int)MathF.Round(lineH * 0.5f, MidpointRounding.AwayFromZero);
                    int orderInkCenter = cardCenterY + (int)MathF.Round(lineH * 0.5f, MidpointRounding.AwayFromZero);
                    int nameY = nameInkCenter - (int)MathF.Round(lineH * 0.5f, MidpointRounding.AwayFromZero) - inkShift;
                    int orderY = orderInkCenter - (int)MathF.Round(smallLineH * 0.5f, MidpointRounding.AwayFromZero) - smallInkShift;

                    // 单选圆点：选中 = 强调色实心圆 + 深色圆心；未选 = 细描边圆环；圆心 = 卡片中心。
                    int radioX = cardX0 + Px(17f, s);
                    int radioY = cardCenterY;
                    int radioR = Math.Max(4, Px(7f, s));
                    if (selected)
                    {
                        dl.AddCircleFilled(new Vector2(radioX, radioY), radioR,
                            ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.Accent), 24);
                        dl.AddCircleFilled(new Vector2(radioX, radioY), Math.Max(2, Px(3f, s)),
                            ImGuiNET.ImGui.ColorConvertFloat4ToU32(new Vector4(0.137f, 0.157f, 0.192f, 1f)), 20);
                    }
                    else
                    {
                        dl.AddCircle(new Vector2(radioX, radioY), radioR,
                            ImGuiNET.ImGui.ColorConvertFloat4ToU32(hovered ? EditorUiTheme.TextMuted : EditorUiTheme.TextDim),
                            24, Math.Max(1f, Px(1.5f, s)));
                    }

                    // 第一行：节点名（左，与单选点垂直中线对齐）+ 右侧图层彩色徽标（徽标中心 = 名称墨迹中心）。
                    int nameX = cardX0 + Px(32f, s);
                    string nodeName = hit.Node.Name ?? hit.Node.GetType().Name;
                    Vector4 layerColor = LayerColor(hit.Layer);
                    string layerName = hit.Layer.Name;
                    int layerTextW = TextW(layerName);
                    int badgePadX = Px(8f, s);
                    int dotR = Math.Max(2, Px(3f, s));
                    int dotGap = Px(5f, s);
                    int badgeH = Even((int)MathF.Round(lineH + 2f * s, MidpointRounding.AwayFromZero));
                    int badgeW = badgePadX * 2 + dotR * 2 + dotGap + layerTextW;
                    int badgeX = cardX1 - rightPad - badgeW;
                    int badgeTop = nameInkCenter - badgeH / 2;
                    dl.AddRectFilled(new Vector2(badgeX, badgeTop), new Vector2(badgeX + badgeW, badgeTop + badgeH),
                        ImGuiNET.ImGui.ColorConvertFloat4ToU32(new Vector4(layerColor.X, layerColor.Y, layerColor.Z,
                            selected ? 0.24f : hovered ? 0.20f : 0.14f)), badgeH / 2f);
                    dl.AddCircleFilled(new Vector2(badgeX + badgePadX + dotR, nameInkCenter), dotR,
                        ImGuiNET.ImGui.ColorConvertFloat4ToU32(layerColor), 16);
                    Vector4 layerTextColor = Vector4.Lerp(layerColor, EditorUiTheme.Text, 0.62f);
                    dl.AddText(font, fontSize, new Vector2(badgeX + badgePadX + dotR * 2 + dotGap, nameY),
                        ImGuiNET.ImGui.ColorConvertFloat4ToU32(layerTextColor), layerName);

                    int nameMax = Math.Max(24, badgeX - nameX - Px(12f, s));
                    nodeName = FitText(nodeName, nameMax);
                    dl.AddText(font, fontSize, new Vector2(nameX, nameY),
                        ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.Text), nodeName);

                    // 第二行：对象 Order（0.8× 字号；墨迹中心 = cardCenter + lineH/2；左边缘与节点名同 X）。
                    string orderText = $"Order {hit.ObjectOrder}";
                    Vector4 orderColor = selected ? new Vector4(0.72f, 0.82f, 1f, 1f) : EditorUiTheme.TextMuted;
                    dl.AddText(font, smallFontSize, new Vector2(nameX, orderY),
                        ImGuiNET.ImGui.ColorConvertFloat4ToU32(orderColor), orderText);

                    SelfCheckRowCenters.Add(new Vector2(rowX + rowW * 0.5f, rowY + rowH * 0.5f));
                }
                ImGuiNET.ImGui.EndChild();
                ImGuiNET.ImGui.PopStyleColor();
                ImGuiNET.ImGui.PopStyleVar(3);

                // 打开列表的那一下左键不算"点外面"；之后的左键若不在面板矩形内 → 收起。
                // ★ 不能用 IsWindowHovered(ChildWindows)：真实按下候选行那一帧它为 false（行却 hover=true），
                //   会在按下帧把面板关掉，选中永远等不到松开帧（2026-12-27 实际 bug，见 40 §40.7）。
                bool justOpened = app.SelectionPickerJustOpened;
                app.ConsumeSelectionPickerJustOpened();
                app.NotifySelectionPickerMouseState(ImGuiNET.ImGui.IsMouseDown(ImGuiMouseButton.Left));
                Vector2 outsideMouse = ImGuiNET.ImGui.GetIO().MousePos;
                bool mouseInsidePanel = outsideMouse.X >= winX && outsideMouse.X < winX + width
                    && outsideMouse.Y >= winY && outsideMouse.Y < winY + height;
                if (!chooseRequested && !justOpened && !app.SelectionPickerAwaitingRelease
                    && ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Left)
                    && !mouseInsidePanel)
                {
                    closeRequested = true;
                }
            }
            ImGuiNET.ImGui.End();
            ImGuiNET.ImGui.PopStyleColor(2);
            ImGuiNET.ImGui.PopStyleVar(3);

            if (chooseRequested)
            {
                app.ChooseSelectionPickerHit(chooseIndex);
                return;
            }
            if (!open || closeRequested)
                app.CloseSelectionPicker();
        }

        /// <summary>图层的识别色（仅 UI 提示用；未知名回退中性蓝灰）。</summary>
        private static Vector4 LayerColor(RenderLayer layer) => layer.Name switch
        {
            "Background" => new Vector4(0.48f, 0.58f, 0.72f, 1f),
            "Default" => new Vector4(0.38f, 0.62f, 1f, 1f),
            "Foreground" => new Vector4(0.36f, 0.78f, 0.58f, 1f),
            "Lighting" => new Vector4(0.95f, 0.75f, 0.38f, 1f),
            "PostProcessing" => new Vector4(0.74f, 0.56f, 0.96f, 1f),
            "UI" => new Vector4(0.36f, 0.78f, 0.86f, 1f),
            _ => new Vector4(0.58f, 0.65f, 0.76f, 1f),
        };

        private static string FitText(string text, float maxWidth)
        {
            if (text.Length == 0 || ImGuiNET.ImGui.CalcTextSize(text).X <= maxWidth) return text;
            const string suffix = "...";
            float suffixW = ImGuiNET.ImGui.CalcTextSize(suffix).X;
            int len = text.Length;
            while (len > 1 && ImGuiNET.ImGui.CalcTextSize(text[..len]).X + suffixW > maxWidth) len--;
            return text[..Math.Max(0, len)] + suffix;
        }
    }
}
