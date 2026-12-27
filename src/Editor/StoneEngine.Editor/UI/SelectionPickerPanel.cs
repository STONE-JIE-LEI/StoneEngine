using System;
using System.Collections.Generic;
using System.Numerics;
using ImGuiNET;
using StoneEngine.Editor.SceneViewport;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 「选择穿透」候选面板：点击处命中多个节点时，在鼠标旁列出全部节点（按图层 → 对象 Order 排序）。
    /// 列表行点击即选中对应节点并收起；Esc、右上角 ×、点击面板外或其它选择动作都会收起。
    /// 纯视图：数据与状态机在 <see cref="EditorApp"/>（SelectionPick partial）。
    /// </summary>
    internal static class SelectionPickerPanel
    {
        private const float PanelWidth = 330f;
        private const float RowHeight = 29f;
        private const int MaxVisibleRows = 8;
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
            float innerW = width - 20f * s;
            float headerH = lineH + 7f * s;
            int visibleRows = Math.Min(hits.Count, MaxVisibleRows);
            bool scrollable = hits.Count > MaxVisibleRows;
            float listH = visibleRows * rowH + (scrollable ? 4f * s : 0f);
            float height = 7f * s + headerH + listH + 8f * s;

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

            // 打开的这一帧主动获取焦点/置顶：保证候选窗口在真实点击路径里位于最前并接收鼠标，
            // 而不是只"画在上面"却仍被视口/控制台窗口抢先命中。
            if (app.SelectionPickerJustOpened)
                ImGuiNET.ImGui.SetNextWindowFocus();
            ImGuiNET.ImGui.SetNextWindowPos(new Vector2(posX, posY), ImGuiCond.Always);
            ImGuiNET.ImGui.SetNextWindowSize(new Vector2(width, height), ImGuiCond.Always);

            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(10f * s, 7f * s));
            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, 7f * s);
            ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1f);
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.WindowBg, new Vector4(0.125f, 0.145f, 0.175f, 0.995f));
            ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.25f, 0.30f, 0.37f, 1f));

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
                // 左侧强调色竖条，与菜单栏品牌、活动标签下划线同一视觉语言。
                dl.AddRectFilled(new Vector2(winPos.X + 10f * s, winPos.Y + 9f * s),
                    new Vector2(winPos.X + 13f * s, winPos.Y + 9f * s + lineH + 2f * s),
                    ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.Accent), 2f * s);

                // —— 标题行：选择穿透 + 命中数 + 当前排序方向 + 关闭 ——
                ImGuiNET.ImGui.SetCursorPos(new Vector2(9f * s, 1f * s));
                ImGuiNET.ImGui.TextColored(EditorUiTheme.Text, "选择穿透");
                ImGuiNET.ImGui.SameLine(0f, 7f * s);
                ImGuiNET.ImGui.TextColored(EditorUiTheme.Accent, hits.Count.ToString());
                EditorUiKit.TopTip("命中节点数");

                string sortLabel = app.Flags.SelectionOrder == SelectionOrderDirection.Ascending ? "正序" : "倒序";
                float sortW = ImGuiNET.ImGui.CalcTextSize(sortLabel).X;
                float closeW = 24f * s;
                float chipPadX = 7f * s;
                float chipW = sortW + chipPadX * 2f;
                float chipH = lineH + 2f * s;
                float chipX = innerW - closeW - 8f * s - chipW;
                Vector2 chipMin = new Vector2(winPos.X + 10f * s + chipX, winPos.Y + 7f * s + 2f * s);
                // 排序方向做成小状态徽标（不是按钮），避免和标题/关闭按钮挤在一起。
                dl.AddRectFilled(chipMin, chipMin + new Vector2(chipW, chipH),
                    ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.SurfaceRaised), 4f * s);
                ImGuiNET.ImGui.SetCursorPos(new Vector2(chipX + chipPadX, 2f * s));
                ImGuiNET.ImGui.TextColored(EditorUiTheme.TextMuted, sortLabel);
                EditorUiKit.TopTip(app.Flags.SelectionOrder == SelectionOrderDirection.Ascending
                    ? "选择顺序：图层由低到高 → 对象 Order 由低到高"
                    : "选择顺序：图层由高到低 → 对象 Order 由高到低");

                // 关闭按钮去边框，只在悬停时给一层淡底；不与标题争视觉重心。
                ImGuiNET.ImGui.SetCursorPos(new Vector2(innerW - closeW, 0f));
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0f, 0f, 0f, 0f));
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(1f, 1f, 1f, 0.10f));
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(1f, 1f, 1f, 0.16f));
                bool closeClicked = ImGuiNET.ImGui.Button("×", new Vector2(closeW, lineH + 2f * s));
                ImGuiNET.ImGui.PopStyleColor(3);
                if (closeClicked) closeRequested = true;
                EditorUiKit.TopTip("关闭  Esc");

                // 标题行与候选列表之间的细分隔线。
                dl.AddLine(new Vector2(winPos.X + 10f * s, winPos.Y + 7f * s + headerH - 0.5f * s),
                    new Vector2(winPos.X + width - 10f * s, winPos.Y + 7f * s + headerH - 0.5f * s),
                    ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.BorderSoft), 1f);

                // —— 候选行 ——
                ImGuiNET.ImGui.SetCursorPos(new Vector2(0f, headerH));
                ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
                ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
                ImGuiNET.ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(5f * s, 2f * s));
                ImGuiNET.ImGui.PushStyleColor(ImGuiCol.ChildBg, new Vector4(0f, 0f, 0f, 0f));
                ImGuiNET.ImGui.BeginChild("##selection_hits", new Vector2(innerW, listH), ImGuiChildFlags.None,
                    scrollable ? ImGuiWindowFlags.None : ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
                for (int i = 0; i < hits.Count; i++)
                {
                    ScenePickerHit hit = hits[i];
                    bool selected = app.SelectedNodeGuid == hit.Node.Guid;
                    float rowW = ImGuiNET.ImGui.GetContentRegionAvail().X;
                    if (selected)
                    {
                        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Header, new Vector4(0.30f, 0.56f, 1f, 0.28f));
                        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.HeaderHovered, new Vector4(0.30f, 0.56f, 1f, 0.36f));
                        ImGuiNET.ImGui.PushStyleColor(ImGuiCol.HeaderActive, new Vector4(0.30f, 0.56f, 1f, 0.45f));
                    }
                    bool clicked = ImGuiNET.ImGui.Selectable($"##selection_hit_{i}", selected,
                        ImGuiSelectableFlags.None, new Vector2(rowW, rowH));
                    if (selected) ImGuiNET.ImGui.PopStyleColor(3);
                    if (clicked)
                    {
                        chooseRequested = true;
                        chooseIndex = i;
                    }

                    // 行内容：名称左对齐；右侧是排序键「图层名 + 对象 Order」。名称过长自动截断。
                    Vector2 rowMin = ImGuiNET.ImGui.GetItemRectMin();
                    Vector2 rowMax = ImGuiNET.ImGui.GetItemRectMax();
                    string nodeName = hit.Node.Name ?? hit.Node.GetType().Name;
                    string meta = $"{hit.Layer.Name}  {hit.ObjectOrder}";
                    float metaW = ImGuiNET.ImGui.CalcTextSize(meta).X;
                    float nameMax = MathF.Max(30f * s, rowW - metaW - 26f * s);
                    nodeName = FitText(nodeName, nameMax);
                    float textY = rowMin.Y + (rowH - lineH) * 0.5f;
                    if (selected)
                    {
                        dl.AddRectFilled(new Vector2(rowMin.X, rowMin.Y + 4f * s),
                            new Vector2(rowMin.X + 2f * s, rowMax.Y - 4f * s),
                            ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.Accent), 1f);
                    }
                    dl.AddText(new Vector2(rowMin.X + 10f * s, textY),
                        ImGuiNET.ImGui.ColorConvertFloat4ToU32(EditorUiTheme.Text), nodeName);
                    dl.AddText(new Vector2(rowMax.X - 10f * s - metaW, textY),
                        ImGuiNET.ImGui.ColorConvertFloat4ToU32(selected ? EditorUiTheme.AccentHover : EditorUiTheme.TextMuted), meta);
                    SelfCheckRowCenters.Add(new Vector2(rowMin.X + rowW * 0.5f, rowMin.Y + rowH * 0.5f));
                }
                ImGuiNET.ImGui.EndChild();
                ImGuiNET.ImGui.PopStyleColor();
                ImGuiNET.ImGui.PopStyleVar(3);

                // 打开列表的那一下左键不算"点外面"；之后的左键若不在面板（含子窗口）上 → 收起。
                bool justOpened = app.SelectionPickerJustOpened;
                app.ConsumeSelectionPickerJustOpened();
                app.NotifySelectionPickerMouseState(ImGuiNET.ImGui.IsMouseDown(ImGuiMouseButton.Left));
                // ★ 不能用 IsWindowHovered(ChildWindows) 判断"点外面"：真实点击候选行时，按下帧
                //   ImGui 会暂时把 HoveredWindow 吃掉（IsItemHovered=true 但 IsWindowHovered=false），
                //   旧逻辑就在按下帧把列表关掉，选中永远等不到松开帧 → 表现为"点选项没反应/选不到节点"。
                //   改为直接以面板外矩形判定：鼠标在面板矩形内（标题/候选行/关闭）就绝不当作点外面。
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
