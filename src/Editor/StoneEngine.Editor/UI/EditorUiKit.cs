using ImGuiNET;
using XnaColor = Microsoft.Xna.Framework.Color;
using System;
using System.Collections.Generic;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 编辑器 UI 排版原语（只抽被两处以上复用的，其余留在各自面板里）。
    /// <para>
    /// 存在理由：此前 <c>EqualButtons</c> / 色块行 / 棋盘背景在各面板里各写一份（`TileMapInspectorSection`、
    /// `TilemapPanel`、`ThemeEditorPanel`、4 处棋盘），改一处要改四处且风格漂移。
    /// </para>
    /// <para>
    /// <b>字符约束</b>：字体图集只有中文 + ASCII，禁止几何符号/箭头/勾选/emoji（用 <c>×</c> <c>+</c> <c>(?)</c>
    /// 或中文短词）。
    /// </para>
    /// </summary>
    internal static class EditorUiKit
    {
        /// <summary>
        /// 分区标题（<b>可折叠，标题本身就是折叠头</b>）。
        /// <para>
        /// ★ 旧实现是「SeparatorText(标题) + 空标签 CollapsingHeader」——箭头指向一个空标题，
        /// 点开也什么都收不起来（内容画在折叠头外面），实测被用户当成摆设。
        /// 现在标题即折叠头：<b>调用方必须用 <c>if (SectionHeader(...)) { ... SectionEnd(open: true); }</c> 包住正文</b>。
        /// </para>
        /// </summary>
        /// <param name="label">标题。</param>
        /// <param name="count">计数（&lt;0 不显示）。</param>
        /// <param name="defaultOpen">是否默认展开。</param>
        /// <returns>正文是否展开。</returns>
        public static bool SectionHeader(string label, int count = -1, bool defaultOpen = true)
        {
            string text = count >= 0 ? $"{label}  {count}" : label;
            bool open = ImGuiNET.ImGui.CollapsingHeader(text,
                defaultOpen ? ImGuiNET.ImGuiTreeNodeFlags.DefaultOpen : ImGuiNET.ImGuiTreeNodeFlags.None);
            if (open) ImGuiNET.ImGui.Indent(6f);
            return open;
        }

        /// <summary>与 <see cref="SectionHeader"/> 成对：只有展开时才需要收尾（缩进弹回 + 一点留白）。</summary>
        /// <param name="open"><see cref="SectionHeader"/> 的返回值。</param>
        public static void SectionEnd(bool open)
        {
            if (!open) return;
            ImGuiNET.ImGui.Unindent(6f);
            ImGuiNET.ImGui.Spacing();
        }

        /// <summary>主操作按钮（强调色；一个面板里只应有一个）。</summary>
        public static bool PrimaryButton(string label)
        {
            ImGuiNET.ImGui.PushStyleColor(ImGuiNET.ImGuiCol.Button, EditorUiTheme.Accent);
            ImGuiNET.ImGui.PushStyleColor(ImGuiNET.ImGuiCol.ButtonHovered, EditorUiTheme.AccentHover);
            ImGuiNET.ImGui.PushStyleColor(ImGuiNET.ImGuiCol.ButtonActive, EditorUiTheme.AccentActive);
            bool clicked = ImGuiNET.ImGui.Button(label, new System.Numerics.Vector2(ImGuiNET.ImGui.GetContentRegionAvail().X, 0f));
            ImGuiNET.ImGui.PopStyleColor(3);
            return clicked;
        }

        /// <summary>危险操作按钮（红；默认尺寸，调用方自行决定位置与二次确认）。</summary>
        public static bool DangerButton(string label)
        {
            var baseColor = new System.Numerics.Vector4(0.42f, 0.20f, 0.23f, 1f);
            var hoverColor = new System.Numerics.Vector4(0.56f, 0.25f, 0.29f, 1f);
            var activeColor = new System.Numerics.Vector4(0.34f, 0.15f, 0.18f, 1f);
            ImGuiNET.ImGui.PushStyleColor(ImGuiNET.ImGuiCol.Button, baseColor);
            ImGuiNET.ImGui.PushStyleColor(ImGuiNET.ImGuiCol.ButtonHovered, hoverColor);
            ImGuiNET.ImGui.PushStyleColor(ImGuiNET.ImGuiCol.ButtonActive, activeColor);
            bool clicked = ImGuiNET.ImGui.Button(label);
            ImGuiNET.ImGui.PopStyleColor(3);
            return clicked;
        }

        /// <summary>占满整行的按钮（竖排动作组的标准写法）。</summary>
        public static bool FullWidthButton(string label)
            => ImGuiNET.ImGui.Button(label, new System.Numerics.Vector2(ImGuiNET.ImGui.GetContentRegionAvail().X, 0f));

        /// <summary>
        /// 等宽按钮组（每行 <paramref name="perRow"/> 个，间距 6）。
        /// </summary>
        /// <param name="labels">按钮文字。</param>
        /// <param name="perRow">每行个数。</param>
        /// <param name="selected">需要高亮的索引（-1 = 无）。</param>
        /// <summary>
        /// 按钮流式布局（检查器统一规则）：
        /// <para>
        /// ① 先量每个按钮的"自然宽度"，从左往右装进当前行，**最多一行 3 个**；
        /// ② 装得下就同排，装不下就换行（已排好的按钮不受影响）；
        /// ③ 每行的按钮**等分铺满整行**（1 个 = 100%，2 个 = 50/50，3 个 = 33/33/33）。
        /// </para>
        /// <para>
        /// 这样"单列只有一个按钮"自动铺满整列，多个按钮也不会出现右侧留白。
        /// </para>
        /// </summary>
        /// <param name="labels">按钮文字。</param>
        /// <param name="perRow">每行最多几个（默认 3；传 1 = 每个按钮独占一行且铺满）。</param>
        /// <param name="selected">高亮索引（-1 = 无）。</param>
        /// <returns>被点击的索引（-1 = 没点）。</returns>
        public static int ButtonGroup(IReadOnlyList<string> labels, int perRow, int selected = -1)
        {
            if (labels == null || labels.Count == 0) return -1;
            if (perRow < 1) perRow = 1;

            float avail = ImGuiNET.ImGui.GetContentRegionAvail().X;
            float spacing = ImGuiNET.ImGui.GetStyle().ItemSpacing.X;
            float framePad = ImGuiNET.ImGui.GetStyle().FramePadding.X * 2f;

            // 自然宽度：文字宽 + 内边距（用于判断"这一行还装不装得下"）
            var natural = new float[labels.Count];
            for (int i = 0; i < labels.Count; i++)
                natural[i] = ImGuiNET.ImGui.CalcTextSize(labels[i]).X + framePad + 2f;

            int clicked = -1;
            int start = 0;
            while (start < labels.Count)
            {
                // ① 贪心装箱：自然宽度之和装得下就留在本行，且不超过 perRow
                int count = 0;
                float sum = 0f;
                while (start + count < labels.Count && count < perRow)
                {
                    float next = natural[start + count] + (count > 0 ? spacing : 0f);
                    if (count > 0 && sum + next > avail) break;   // 装不下 → 换行
                    sum += next;
                    count++;
                }
                if (count == 0) count = 1;   // 单个按钮超宽也必须画出来

                // ② 本行等分铺满
                float width = Math.Max(32f, (avail - (count - 1) * spacing) / count);
                for (int k = 0; k < count; k++)
                {
                    if (k > 0) ImGuiNET.ImGui.SameLine(0f, spacing);
                    int index = start + k;
                    bool highlight = index == selected;
                    if (highlight)
                        ImGuiNET.ImGui.PushStyleColor(ImGuiNET.ImGuiCol.Button,
                            new System.Numerics.Vector4(EditorUiTheme.Accent.X, EditorUiTheme.Accent.Y,
                                EditorUiTheme.Accent.Z, 0.9f));
                    if (ImGuiNET.ImGui.Button(labels[index], new System.Numerics.Vector2(width, 0f))) clicked = index;
                    if (highlight) ImGuiNET.ImGui.PopStyleColor();
                }
                start += count;
            }
            return clicked;
        }

        /// <summary>
        /// 与属性控件配对的单个按钮：放在属性控件右侧，宽度取整行的 25%。
        /// </summary>
        /// <param name="label">按钮文字。</param>
        /// <param name="rowWidth">属性控件所在行的可用宽度（调用前用 GetContentRegionAvail 取）。</param>
        public static bool PropertyAction(string label, float rowWidth)
        {
            ImGuiNET.ImGui.SameLine();
            float width = Math.Max(48f, rowWidth * 0.25f);
            return ImGuiNET.ImGui.Button(label, new System.Numerics.Vector2(width, 0f));
        }

        /// <summary>
        /// 专业色块行：左色块（点击弹取色器）+ 名称 + 右侧十六进制 + 复位。
        /// <para>窄栏自动退化为两行（不裁行尾）。</para>
        /// </summary>
        /// <param name="id">唯一 ID（面板内不重复）。</param>
        /// <param name="label">属性名。</param>
        /// <param name="color">颜色值（就地修改）。</param>
        /// <param name="defaultColor">复位值。</param>
        /// <returns>颜色是否变化。</returns>
        /// <summary>
        /// 通用「透明」预设：棋盘格小方块，点一下 = <b>保留 RGB、A 置 0</b>。
        /// <para>
        /// 挂在颜色编辑器的共有位置（而不是某个属性旁边）：颜色是通用能力，
        /// 任何颜色属性都该能一键去 alpha；否则每加一个属性就得再补一个按钮（耦合）。
        /// </para>
        /// </summary>
        public static bool TransparentSwatch(string id, float size = 20f)
        {
            bool clicked = ImGuiNET.ImGui.ColorButton("##tr_" + id,
                new System.Numerics.Vector4(0f, 0f, 0f, 0f),
                ImGuiNET.ImGuiColorEditFlags.AlphaPreviewHalf
                | ImGuiNET.ImGuiColorEditFlags.NoTooltip
                | ImGuiNET.ImGuiColorEditFlags.NoDragDrop,
                new System.Numerics.Vector2(size, size));
            if (ImGuiNET.ImGui.IsItemHovered()) ImGuiNET.ImGui.SetTooltip("设为透明（A=0，保留 RGB）");
            return clicked;
        }

        public static bool ColorRow(string id, string label, ref XnaColor color, XnaColor defaultColor,
            string? swatchTooltip = null, Func<XnaColor, string>? hexFormatter = null)
        {
            bool changed = false;
            var rgba = new System.Numerics.Vector4(color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f);
            Func<XnaColor, string> formatHex = hexFormatter ?? ToHex;

            const float swatchWidth = 44f;
            float rowWidth = ImGuiNET.ImGui.GetContentRegionAvail().X;
            float hexWidth = ImGuiNET.ImGui.CalcTextSize("#FFFFFFFF").X + 6f;
            float resetWidth = ImGuiNET.ImGui.CalcTextSize("复位").X + 14f;
            bool narrow = rowWidth < swatchWidth + hexWidth + resetWidth + 120f;

            if (ImGuiNET.ImGui.ColorButton("##swatch_" + id, rgba,
                    ImGuiNET.ImGuiColorEditFlags.AlphaPreviewHalf | ImGuiNET.ImGuiColorEditFlags.NoTooltip,
                    new System.Numerics.Vector2(swatchWidth, 20f)))
            {
                ImGuiNET.ImGui.OpenPopup("pick_" + id);
            }
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip(string.IsNullOrEmpty(swatchTooltip) ? "点击取色" : swatchTooltip!);

            // 通用透明预设：任何颜色属性都能一键 A=0（保留 RGB）
            ImGuiNET.ImGui.SameLine();
            if (TransparentSwatch(id, 20f))
            {
                color = new XnaColor((int)color.R, (int)color.G, (int)color.B, 0);
                changed = true;
            }

            if (ImGuiNET.ImGui.BeginPopup("pick_" + id))
            {
                if (ImGuiNET.ImGui.ColorPicker4("##picker_" + id, ref rgba,
                        ImGuiNET.ImGuiColorEditFlags.AlphaBar | ImGuiNET.ImGuiColorEditFlags.AlphaPreviewHalf))
                {
                    color = ToColor(rgba);
                    changed = true;
                }
                ImGuiNET.ImGui.EndPopup();
            }

            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.AlignTextToFramePadding();
            ImGuiNET.ImGui.TextUnformatted(label);

            if (!narrow)
            {
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.SetCursorPosX(ImGuiNET.ImGui.GetCursorPosX()
                    + MathF.Max(4f, ImGuiNET.ImGui.GetContentRegionAvail().X - hexWidth - resetWidth - 10f));
                ImGuiNET.ImGui.TextDisabled(formatHex(color));
                ImGuiNET.ImGui.SameLine();
            }

            if (ImGuiNET.ImGui.SmallButton("复位##" + id))
            {
                color = defaultColor;
                changed = true;
            }
            if (narrow) ImGuiNET.ImGui.TextDisabled(formatHex(color));

            return changed;
        }

        /// <summary>
        /// 列表行：整行可选中的摘要（<b>行内不放按钮</b>，操作统一放列表下方，避免误删）。
        /// </summary>
        /// <param name="title">主标题（名称/类型）。</param>
        /// <param name="summary">次要摘要（右对齐提示或几何信息）。</param>
        /// <param name="selected">是否选中。</param>
        /// <param name="tooltip">悬停提示（可空）。</param>
        public static bool ListRow(string title, string summary, bool selected, string? tooltip = null)
        {
            string label = string.IsNullOrEmpty(summary) ? title : $"{title}   {summary}";
            bool clicked = ImGuiNET.ImGui.Selectable(label, selected);
            if (!string.IsNullOrEmpty(tooltip) && ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip(tooltip);
            return clicked;
        }

        /// <summary>状态行（成功绿 / 失败橙 / 中性灰）。</summary>
        /// <param name="message">消息（空 = 只占位）。</param>
        /// <param name="ok">是否成功态。</param>
        public static void StatusLine(string? message, bool ok)
        {
            if (string.IsNullOrEmpty(message))
            {
                ImGuiNET.ImGui.TextDisabled(" ");
                return;
            }
            var color = ok
                ? EditorUiTheme.Success
                : EditorUiTheme.Warning;
            ImGuiNET.ImGui.TextColored(color, message);
        }

        /// <summary>当前控件悬停提示（统一入口；必要说明只放 Tooltip，不占界面正文）。</summary>
        public static void TopTip(string? text)
        {
            if (!string.IsNullOrEmpty(text) && ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip(text);
        }

        /// <summary>控件旁的「(?)」悬停说明（HoverTip）。</summary>
        public static void HoverTip(string? text)
        {
            if (string.IsNullOrEmpty(text)) return;
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.TextDisabled("(?)");
            if (ImGuiNET.ImGui.IsItemHovered()) ImGuiNET.ImGui.SetTooltip(text);
        }

        /// <summary>紧凑工具栏按钮：normal/hover/active 走主题色，选中态使用强调色描边。</summary>
        public static bool ToolbarButton(string label, bool selected = false, string? tooltip = null)
        {
            if (selected) ImGuiNET.ImGui.PushStyleColor(ImGuiNET.ImGuiCol.Button, EditorUiTheme.AccentActive);
            bool clicked = ImGuiNET.ImGui.Button(label);
            if (selected) ImGuiNET.ImGui.PopStyleColor();
            TopTip(tooltip);
            return clicked;
        }

        /// <summary>统一搜索框（左侧放大镜由占位符代替，避免额外说明文本）。</summary>
        public static bool SearchBox(string id, ref string query, string hint = "搜索", float width = -1f)
        {
            ImGuiNET.ImGui.SetNextItemWidth(width);
            string edited = query ?? string.Empty;
            bool changed = ImGuiNET.ImGui.InputTextWithHint(id, hint, ref edited, 128,
                ImGuiNET.ImGuiInputTextFlags.None);
            if (changed) query = edited;
            return changed;
        }

        /// <summary>单色底（替代 4 处复制粘贴的棋盘格背景）。</summary>
        public static void ImageBackdrop(ImDrawListPtr dl, System.Numerics.Vector2 min, System.Numerics.Vector2 max, uint color)
            => dl.AddRectFilled(min, max, color);

        /// <summary>
        /// 主从布局：预留底部状态行高度，返回可用正文高度。
        /// </summary>
        /// <param name="footerReserve">底部预留（像素）。</param>
        /// <param name="bodyHeight">正文高度（最小 120）。</param>
        public static bool BeginBody(float footerReserve, out float bodyHeight)
        {
            bodyHeight = MathF.Max(120f, ImGuiNET.ImGui.GetContentRegionAvail().Y - footerReserve);
            return true;
        }

        /// <summary>XNA 颜色 → ImGui 浮点四元组。</summary>
        public static System.Numerics.Vector4 ToVector4(XnaColor color)
            => new(color.R / 255f, color.G / 255f, color.B / 255f, color.A / 255f);

        /// <summary>ImGui 浮点四元组 → XNA 颜色。</summary>
        public static XnaColor ToColor(System.Numerics.Vector4 v)
            => new(ClampByte(v.X), ClampByte(v.Y), ClampByte(v.Z), ClampByte(v.W));

        private static byte ClampByte(float v) => (byte)Math.Clamp((int)MathF.Round(v * 255f), 0, 255);

        private static string ToHex(XnaColor c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
    }
}
