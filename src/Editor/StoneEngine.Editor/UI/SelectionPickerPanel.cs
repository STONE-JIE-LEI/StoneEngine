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
    /// 视觉结构（2026-12-27 重构）：标题行（列表图标 + 选择穿透 + 命中数药丸 + 排序方向药丸 + 自绘关闭）；
    /// 候选行是两行式卡片 —— 单选框 + 节点名 + 图层彩色徽标（第一行）、缩进的 Order 数值（第二行）；
    /// 选中 = 强调色淡底 + 左侧强调条 + 实心单选；悬停/按下有独立底色。行内已含排序键，不再弹遮挡列表的 tooltip。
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

        public static void Draw(EditorApp app)
        {
            SelfCheckRowCenters.Clear();
            if (!app.SelectionPickerOpen) return;
            if (app.GuiEditMode || app.IsPlaying)
            {
                app.CloseSelectionPicker();
                return;
            }
            if (ImGuiNET.ImGui.IsKeyPressed(ImGuiNET.ImGuiKey.Escape))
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
            float lineH = ImGuiNET.ImGui.GetTextLineHeight();
            float width = PanelWidth * s;
            float rowH = RowHeight * s;
            float innerW = width - 24f * s;
            float headerH = 34f * s;
            int visibleRows = Math.Min(hits.Count, MaxVisibleRows);
            bool scrollable = hits.Count > MaxVisibleRows;
            float listH = visibleRows * rowH + 4f * s;
            float height = 9f * s + headerH + listH + 9f * s;

            // 先放在鼠标右下方；贴近右/下边时翻到左/上方，并夹在工作区内。
            ImGuiViewportPtr vp = ImGuiNET.ImGui.GetMainViewport();
            float anchorX = app.SelectionPickerAnchor.X;
            float anchorY = app.SelectionPickerAnchor.Y;
            float posX = anchorX + 16f * s;
            float posY = anchorY + 16f * s;
            if (posX + width > vp.WorkPos.X + vp.WorkSize.X - 8f)
                posX = anchorX - width - 16f * s;
            if (posY + height > vp.WorkPos.Y + vp.WorkSize.Y - 8f)
                posY = anchorY - height - 16f * s;
            posX = Math.Clamp(posX, vp.WorkPos.X + 8f, MathF.Max(vp.WorkPos.X + 8f, vp.WorkPos.X + vp.WorkSize.X - width - 8f));
            posY = Math.Clamp(posY, vp.WorkPos.Y + 8f, MathF.Max(vp.WorkPos.Y + 8f, vp.WorkPos.Y + vp.WorkSize.Y - height - 8f));

            // 打开的这一帧主动获取焦点/置顶：保证候选窗口在真实点击路径里位于最前并接收鼠标。
            if (app.SelectionPickerJustOpened)
                ImGuiNET.ImGui.SetNextWindowFocus();
            ImGuiNET.ImGui.SetNextWindowPos(new Vector2(posX, posY), ImGuiCond.Always);
            ImGuiNET.ImGui.SetNextWindowSize(new Vector2(width, height), ImGuiCond.Always);

            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12f * s, 9f * s));
            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 9f * s);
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
                Vector2 winPos = ImGuiNET.ImGui.GetWindowPos();
                ImDrawListPtr dl = ImGuiNET.ImGui.GetWindowDrawList();
                ImFontPtr font = ImGuiNET.ImGui.GetFont();
                Vector2 contentOrigin = new Vector2(winPos.X + 12f * s, winPos.Y + 9f * s);

                // ===== 标题行 =====
                // 列表图标：强调色淡底圆角方块 + 三条横线（不依赖字体图标/emoji）。
                Vector2 iconMin = new Vector2(contentOrigin.X, contentOrigin.Y + (headerH - 24f * s) * 0.5f);
                Vector2 iconMax = iconMin + new Vector2(24f * s, 24f * s);
                dl.AddRectFilled(iconMin, iconMax,
                    ImGuiNET.ImGui.ColorConvertFloat4ToU32(new Vector4(EditorUiTheme.Accent.X, EditorUiTheme.Accent.Y,
                        EditorUiTheme.Accent.Z, 0.16f)), 7f * s);
                for (int k = 0; k < 3; k++)
                {
                    float barW = k == 1 ? 8f : 12f;
                    Vector2 a = new Vector2(iconMin.X + 6f * s, iconMin.Y + 7f * s + k * 4.5f * s);
                    dl.AddRectFilled(a, a + new Vector2(barW * s, 1.8f * s),
                        ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.Accent), 1f * s);
                }

                float titleY = contentOrigin.Y + (headerH - lineH) * 0.5f;
                string title = "选择穿透";
                float titleX = contentOrigin.X + 32f * s;
                dl.AddText(font, ImGuiNET.ImGui.GetFontSize(), new Vector2(titleX, titleY),
                    ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.Text), title);
                float titleW = ImGuiNET.ImGui.CalcTextSize(title).X;

                // 命中数药丸（强调色淡底 + 数字）。
                string countText = hits.Count.ToString();
                float countW = ImGuiNET.ImGui.CalcTextSize(countText).X;
                float pillH = lineH - 2f * s;
                float pillPadX = 7f * s;
                float countPillW = countW + pillPadX * 2f;
                Vector2 countPillMin = new Vector2(titleX + titleW + 8f * s,
                    contentOrigin.Y + (headerH - pillH) * 0.5f);
                dl.AddRectFilled(countPillMin, countPillMin + new Vector2(countPillW, pillH),
                    ImGuiNET.ImGui.ColorConvertFloat4ToU32(new Vector4(EditorUiTheme.Accent.X, EditorUiTheme.Accent.Y,
                        EditorUiTheme.Accent.Z, 0.20f)), pillH * 0.5f);
                dl.AddText(font, ImGuiNET.ImGui.GetFontSize(),
                    new Vector2(countPillMin.X + pillPadX, contentOrigin.Y + (headerH - lineH) * 0.5f),
                    ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.AccentHover), countText);

                // 右侧：排序方向小药丸（状态展示，不是按钮）+ 自绘关闭按钮。
                string sortLabel = app.Flags.SelectionOrder == SelectionOrderDirection.Ascending ? "正序" : "倒序";
                float sortW = ImGuiNET.ImGui.CalcTextSize(sortLabel).X;
                float sortPillW = sortW + 16f * s;
                float sortPillH = lineH + 2f * s;
                float closeSize = 24f * s;
                float closeX = contentOrigin.X + innerW - closeSize;
                float sortPillX = closeX - 6f * s - sortPillW;
                float headerControlY = contentOrigin.Y + (headerH - sortPillH) * 0.5f;
                Vector2 sortPillMin = new Vector2(sortPillX, headerControlY);
                dl.AddRectFilled(sortPillMin, sortPillMin + new Vector2(sortPillW, sortPillH),
                    ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.SurfaceRaised), sortPillH * 0.5f);
                dl.AddText(font, ImGuiNET.ImGui.GetFontSize(),
                    new Vector2(sortPillX + 8f * s, contentOrigin.Y + (headerH - lineH) * 0.5f),
                    ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.TextMuted), sortLabel);

                // 排序药丸的悬停提示（只覆盖这个小药丸，不会遮挡候选行）。
                ImGuiNET.ImGui.SetCursorScreenPos(sortPillMin);
                ImGuiNET.ImGui.InvisibleButton("##selection_sort_order", new Vector2(sortPillW, sortPillH));
                EditorUiKit.TopTip(app.Flags.SelectionOrder == SelectionOrderDirection.Ascending
                    ? "选择顺序：图层由低到高 → 对象 Order 由低到高"
                    : "选择顺序：图层由高到低 → 对象 Order 由高到低");

                // 关闭按钮：无边框；悬停时淡底圆角；X 用两条线自绘（避免主题 FrameBorder 的方框）。
                Vector2 closeMin = new Vector2(closeX, contentOrigin.Y + (headerH - closeSize) * 0.5f);
                ImGuiNET.ImGui.SetCursorScreenPos(closeMin);
                ImGuiNET.ImGui.InvisibleButton("##selection_close", new Vector2(closeSize, closeSize));
                bool closeHovered = ImGuiNET.ImGui.IsItemHovered();
                bool closeActive = ImGuiNET.ImGui.IsItemActive();
                if (closeHovered || closeActive)
                {
                    dl.AddRectFilled(closeMin, closeMin + new Vector2(closeSize, closeSize),
                        ImGuiNET.ImGui.ColorConvertFloat4ToU32(new Vector4(1f, 1f, 1f, closeActive ? 0.16f : 0.09f)),
                        6f * s);
                }
                uint closeColor = ImGuiNET.ImGui.ColorConvertFloat4ToU32(closeHovered ? EditorUiTheme.Text : EditorUiTheme.TextMuted);
                Vector2 closeCenter = closeMin + new Vector2(closeSize, closeSize) * 0.5f;
                float xArm = 4.2f * s;
                dl.AddLine(closeCenter - new Vector2(xArm, xArm), closeCenter + new Vector2(xArm, xArm), closeColor, 1.6f * s);
                dl.AddLine(closeCenter + new Vector2(xArm, -xArm), closeCenter + new Vector2(-xArm, xArm), closeColor, 1.6f * s);
                if (ImGuiNET.ImGui.IsItemClicked(ImGuiMouseButton.Left) || closeActive)
                    closeRequested = true;
                EditorUiKit.TopTip("关闭  Esc");

                // 标题行与候选列表之间的细分隔线。
                float dividerY = contentOrigin.Y + headerH - 1f * s;
                dl.AddLine(new Vector2(contentOrigin.X, dividerY), new Vector2(contentOrigin.X + innerW, dividerY),
                    ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.BorderSoft), 1f);

                // ===== 候选行 =====
                ImGuiNET.ImGui.SetCursorPos(new Vector2(0f, headerH));
                ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
                ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
                ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, Vector2.Zero);
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(0f, 0f, 0f, 0f));
                ImGuiNET.ImGui.BeginChild("##selection_hits", new Vector2(innerW, listH), ImGuiChildFlags.None,
                    scrollable ? ImGuiWindowFlags.None : ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
                float smallFontSize = ImGuiNET.ImGui.GetFontSize() * 0.8f;
                for (int i = 0; i < hits.Count; i++)
                {
                    ScenePickerHit hit = hits[i];
                    bool selected = app.SelectedNodeGuid == hit.Node.Guid;
                    float rowW = ImGuiNET.ImGui.GetContentRegionAvail().X;
                    Vector2 rowMin = ImGuiNET.ImGui.GetCursorScreenPos();
                    bool clicked = ImGuiNET.ImGui.InvisibleButton($"##selection_hit_{i}", new Vector2(rowW, rowH));
                    bool hovered = ImGuiNET.ImGui.IsItemHovered();
                    bool active = ImGuiNET.ImGui.IsItemActive();
                    Vector2 rowMax = ImGuiNET.ImGui.GetItemRectMax();
                    if (clicked)
                    {
                        chooseRequested = true;
                        chooseIndex = i;
                    }

                    // 卡片底：选中 = 强调色淡底；悬停/按下 = 白色轻叠层；其余透明。行内缩进 2s 形成 4s 视觉间距。
                    Vector2 cardMin = rowMin + new Vector2(2f * s, 2f * s);
                    Vector2 cardMax = rowMax - new Vector2(2f * s, 2f * s);
                    if (selected || hovered || active)
                    {
                        Vector4 bg = selected
                            ? new Vector4(EditorUiTheme.Accent.X, EditorUiTheme.Accent.Y, EditorUiTheme.Accent.Z,
                                active ? 0.30f : hovered ? 0.24f : 0.18f)
                            : new Vector4(1f, 1f, 1f, active ? 0.13f : 0.065f);
                        dl.AddRectFilled(cardMin, cardMax, ImGuiNET.ImGui.ColorConvertFloat4ToU32(bg), 6f * s);
                    }
                    if (selected)
                    {
                        dl.AddRectFilled(new Vector2(cardMin.X + 1f * s, cardMin.Y + 8f * s),
                            new Vector2(cardMin.X + 4f * s, cardMax.Y - 8f * s),
                            ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.Accent), 1.5f * s);
                    }

                    // 单选圆点：选中 = 强调色实心圆 + 深色中心点；未选 = 细描边圆环。
                    Vector2 radioCenter = new Vector2(cardMin.X + 17f * s, (cardMin.Y + cardMax.Y) * 0.5f);
                    float radioR = 7f * s;
                    if (selected)
                    {
                        dl.AddCircleFilled(radioCenter, radioR, ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.Accent), 20);
                        dl.AddCircleFilled(radioCenter, 3.0f * s,
                            ImGuiNET.ImGui.ColorConvertFloat4ToU32(new Vector4(0.105f, 0.12f, 0.15f, 1f)), 16);
                    }
                    else
                    {
                        dl.AddCircle(radioCenter, radioR,
                            ImGuiNET.ImGui.ColorConvertFloat4ToU32(hovered ? EditorUiTheme.TextMuted : EditorUiTheme.TextDim),
                            20, 1.5f * s);
                    }

                    // 第一行：节点名 + 右侧图层彩色徽标（圆点 + 图层名）。
                    string nodeName = hit.Node.Name ?? hit.Node.GetType().Name;
                    float nameX = cardMin.X + 32f * s;
                    float nameY = cardMin.Y + 6f * s;
                    Vector4 layerColor = LayerColor(hit.Layer);
                    string layerName = hit.Layer.Name;
                    float layerTextW = ImGuiNET.ImGui.CalcTextSize(layerName).X;
                    float badgePadX = 8f * s;
                    float dotR = 3f * s;
                    float dotGap = 5f * s;
                    float badgeH = lineH + 2f * s;
                    float badgeW = badgePadX * 2f + dotR * 2f + dotGap + layerTextW;
                    float badgeX = cardMax.X - 8f * s - badgeW;
                    float badgeY = cardMin.Y + 5f * s;
                    float badgeCenterY = badgeY + badgeH * 0.5f;
                    dl.AddRectFilled(new Vector2(badgeX, badgeY), new Vector2(badgeX + badgeW, badgeY + badgeH),
                        ImGuiNET.ImGui.ColorConvertFloat4ToU32(new Vector4(layerColor.X, layerColor.Y, layerColor.Z,
                            selected ? 0.24f : hovered ? 0.20f : 0.14f)), badgeH * 0.5f);
                    dl.AddCircleFilled(new Vector2(badgeX + badgePadX + dotR, badgeCenterY), dotR,
                        ImGuiNET.ImGui.ColorConvertFloat4ToU32(layerColor), 14);
                    Vector4 layerTextColor = Vector4.Lerp(layerColor, EditorUiTheme.Text, 0.62f);
                    dl.AddText(font, ImGuiNET.ImGui.GetFontSize(),
                        new Vector2(badgeX + badgePadX + dotR * 2f + dotGap, badgeCenterY - lineH * 0.5f),
                        ImGuiNET.ImGui.ColorConvertFloat4ToU32(layerTextColor), layerName);

                    float nameMax = MathF.Max(36f * s, badgeX - nameX - 12f * s);
                    nodeName = FitText(nodeName, nameMax);
                    dl.AddText(font, ImGuiNET.ImGui.GetFontSize(), new Vector2(nameX, nameY),
                        ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.Text), nodeName);

                    // 第二行：对象 Order（小一档字号，弱化展示；行内已有完整排序键）。
                    string orderText = $"Order {hit.ObjectOrder}";
                    Vector4 orderColor = selected ? new Vector4(0.72f, 0.82f, 1f, 1f) : EditorUiTheme.TextMuted;
                    dl.AddText(font, smallFontSize, new Vector2(nameX, cardMin.Y + 6f * s + lineH),
                        ImGuiNET.ImGui.ColorConvertFloat4ToU32(orderColor), orderText);

                    SelfCheckRowCenters.Add(new Vector2(rowMin.X + rowW * 0.5f, rowMin.Y + rowH * 0.5f));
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
                bool mouseInsidePanel = outsideMouse.X >= winPos.X && outsideMouse.X < winPos.X + width
                    && outsideMouse.Y >= winPos.Y && outsideMouse.Y < winPos.Y + height;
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
