using System;
using System.Numerics;
using ImGuiNET;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 编辑器统一主题：Unity / Godot 风格的中性深色工作台 + 单一蓝色强调色。
    /// 所有面板共用同一套颜色、圆角、内边距、行距与标签栏下划线；
    /// 每次 EditorUi.Draw 开头调用 <see cref="Apply"/>，按当前字体缩放重建度量。
    /// </summary>
    internal static class EditorUiTheme
    {
        public static readonly Vector4 Accent = new(0.30f, 0.56f, 1.00f, 1f);
        public static readonly Vector4 AccentHover = new(0.42f, 0.65f, 1.00f, 1f);
        public static readonly Vector4 AccentActive = new(0.24f, 0.47f, 0.88f, 1f);
        public static readonly Vector4 Text = new(0.86f, 0.89f, 0.92f, 1f);
        public static readonly Vector4 TextMuted = new(0.56f, 0.60f, 0.66f, 1f);
        public static readonly Vector4 TextDim = new(0.43f, 0.47f, 0.53f, 1f);
        public static readonly Vector4 Surface = new(0.125f, 0.14f, 0.165f, 1f);
        public static readonly Vector4 SurfaceRaised = new(0.16f, 0.18f, 0.21f, 1f);
        public static readonly Vector4 Border = new(0.21f, 0.24f, 0.28f, 1f);
        public static readonly Vector4 BorderSoft = new(0.16f, 0.18f, 0.22f, 1f);
        public static readonly Vector4 Success = new(0.35f, 0.76f, 0.49f, 1f);
        public static readonly Vector4 Warning = new(0.88f, 0.70f, 0.36f, 1f);
        public static readonly Vector4 Danger = new(0.88f, 0.42f, 0.46f, 1f);
        public static readonly Vector4 Info = new(0.42f, 0.63f, 0.95f, 1f);

        /// <summary>每帧入口：按字体大小还原 1× 基准度量，保证 ui-scale 切换后布局一致。</summary>
        public static void Apply()
        {
            float s = Math.Clamp(ImGuiNET.ImGui.GetFontSize() / 18f, 0.5f, 4f);
            ImGuiStylePtr style = ImGuiNET.ImGui.GetStyle();

            style.DisabledAlpha = 0.42f;
            style.WindowPadding = new Vector2(10f * s, 8f * s);
            style.FramePadding = new Vector2(8f * s, 3.5f * s);
            style.ItemSpacing = new Vector2(8f * s, 5f * s);
            style.ItemInnerSpacing = new Vector2(6f * s, 4f * s);
            style.CellPadding = new Vector2(6f * s, 3.5f * s);
            style.IndentSpacing = 16f * s;
            style.ScrollbarSize = 10f * s;
            style.GrabMinSize = 10f * s;
            style.WindowRounding = 0f;
            style.ChildRounding = 3f * s;
            style.PopupRounding = 5f * s;
            style.FrameRounding = 4f * s;
            style.ScrollbarRounding = 6f * s;
            style.GrabRounding = 3f * s;
            style.TabRounding = 4f * s;
            style.WindowBorderSize = 0f;
            style.ChildBorderSize = 1f;
            style.PopupBorderSize = 1f;
            style.FrameBorderSize = 1f;
            style.TabBorderSize = 0f;
            style.TabBarBorderSize = 1f;
            style.TabBarOverlineSize = 2f * s;
            style.DockingSeparatorSize = 2f * s;
            style.SeparatorTextBorderSize = 1f;
            style.SeparatorTextPadding = new Vector2(2f * s, 5f * s);
            style.WindowTitleAlign = new Vector2(0f, 0.5f);
            style.ButtonTextAlign = new Vector2(0.5f, 0.5f);
            style.SelectableTextAlign = new Vector2(0f, 0.5f);
            style.SeparatorTextAlign = new Vector2(0f, 0.5f);

            Set(ImGuiCol.Text, Text);
            Set(ImGuiCol.TextDisabled, TextDim);
            Set(ImGuiCol.WindowBg, new Vector4(0.105f, 0.118f, 0.137f, 1f));
            Set(ImGuiCol.ChildBg, new Vector4(0.09f, 0.10f, 0.117f, 1f));
            Set(ImGuiCol.PopupBg, new Vector4(0.13f, 0.148f, 0.173f, 0.99f));
            Set(ImGuiCol.Border, Border);
            Set(ImGuiCol.BorderShadow, new Vector4(0f, 0f, 0f, 0f));
            Set(ImGuiCol.FrameBg, new Vector4(0.145f, 0.165f, 0.194f, 1f));
            Set(ImGuiCol.FrameBgHovered, new Vector4(0.18f, 0.205f, 0.24f, 1f));
            Set(ImGuiCol.FrameBgActive, new Vector4(0.21f, 0.24f, 0.285f, 1f));
            Set(ImGuiCol.TitleBg, new Vector4(0.105f, 0.118f, 0.137f, 1f));
            Set(ImGuiCol.TitleBgActive, new Vector4(0.13f, 0.15f, 0.175f, 1f));
            Set(ImGuiCol.TitleBgCollapsed, new Vector4(0.10f, 0.11f, 0.13f, 1f));
            Set(ImGuiCol.MenuBarBg, new Vector4(0.083f, 0.093f, 0.108f, 1f));
            Set(ImGuiCol.ScrollbarBg, new Vector4(0.09f, 0.10f, 0.117f, 1f));
            Set(ImGuiCol.ScrollbarGrab, new Vector4(0.24f, 0.27f, 0.32f, 1f));
            Set(ImGuiCol.ScrollbarGrabHovered, new Vector4(0.33f, 0.37f, 0.43f, 1f));
            Set(ImGuiCol.ScrollbarGrabActive, new Vector4(0.42f, 0.47f, 0.55f, 1f));
            Set(ImGuiCol.CheckMark, Accent);
            Set(ImGuiCol.SliderGrab, Accent);
            Set(ImGuiCol.SliderGrabActive, AccentHover);
            Set(ImGuiCol.Button, new Vector4(0.17f, 0.195f, 0.23f, 1f));
            Set(ImGuiCol.ButtonHovered, new Vector4(0.225f, 0.26f, 0.31f, 1f));
            Set(ImGuiCol.ButtonActive, new Vector4(0.27f, 0.32f, 0.38f, 1f));
            Set(ImGuiCol.Header, new Vector4(0.16f, 0.185f, 0.22f, 1f));
            Set(ImGuiCol.HeaderHovered, new Vector4(0.21f, 0.245f, 0.295f, 1f));
            Set(ImGuiCol.HeaderActive, new Vector4(0.21f, 0.28f, 0.38f, 1f));
            Set(ImGuiCol.Separator, Border);
            Set(ImGuiCol.SeparatorHovered, Accent);
            Set(ImGuiCol.SeparatorActive, Accent);
            Set(ImGuiCol.ResizeGrip, new Vector4(0f, 0f, 0f, 0f));
            Set(ImGuiCol.ResizeGripHovered, Accent);
            Set(ImGuiCol.ResizeGripActive, AccentHover);
            Set(ImGuiCol.Tab, new Vector4(0.095f, 0.107f, 0.125f, 1f));
            Set(ImGuiCol.TabHovered, new Vector4(0.17f, 0.20f, 0.245f, 1f));
            Set(ImGuiCol.TabSelected, new Vector4(0.145f, 0.17f, 0.205f, 1f));
            Set(ImGuiCol.TabSelectedOverline, Accent);
            Set(ImGuiCol.TabDimmed, new Vector4(0.09f, 0.102f, 0.12f, 1f));
            Set(ImGuiCol.TabDimmedSelected, new Vector4(0.12f, 0.14f, 0.17f, 1f));
            Set(ImGuiCol.TabDimmedSelectedOverline, new Vector4(0.30f, 0.40f, 0.58f, 1f));
            Set(ImGuiCol.DockingPreview, new Vector4(0.30f, 0.56f, 1f, 0.50f));
            Set(ImGuiCol.DockingEmptyBg, new Vector4(0.07f, 0.08f, 0.095f, 1f));
            Set(ImGuiCol.PlotLines, new Vector4(0.55f, 0.63f, 0.74f, 1f));
            Set(ImGuiCol.PlotLinesHovered, AccentHover);
            Set(ImGuiCol.PlotHistogram, new Vector4(0.48f, 0.60f, 0.78f, 1f));
            Set(ImGuiCol.PlotHistogramHovered, AccentHover);
            Set(ImGuiCol.TableHeaderBg, new Vector4(0.145f, 0.165f, 0.195f, 1f));
            Set(ImGuiCol.TableBorderStrong, new Vector4(0.235f, 0.27f, 0.32f, 1f));
            Set(ImGuiCol.TableBorderLight, new Vector4(0.17f, 0.195f, 0.23f, 1f));
            Set(ImGuiCol.TableRowBg, new Vector4(0f, 0f, 0f, 0f));
            Set(ImGuiCol.TableRowBgAlt, new Vector4(1f, 1f, 1f, 0.025f));
            Set(ImGuiCol.TextSelectedBg, new Vector4(0.30f, 0.56f, 1f, 0.35f));
            Set(ImGuiCol.TextLink, AccentHover);
            Set(ImGuiCol.DragDropTarget, Accent);
            Set(ImGuiCol.NavCursor, Accent);
            Set(ImGuiCol.NavWindowingHighlight, new Vector4(1f, 1f, 1f, 0.70f));
            Set(ImGuiCol.NavWindowingDimBg, new Vector4(0f, 0f, 0f, 0.20f));
            Set(ImGuiCol.ModalWindowDimBg, new Vector4(0f, 0f, 0f, 0.58f));
        }

        private static void Set(ImGuiCol slot, Vector4 color)
            => ImGuiNET.ImGui.GetStyle().Colors[(int)slot] = color;
    }
}
