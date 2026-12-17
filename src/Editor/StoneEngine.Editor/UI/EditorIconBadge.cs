using System;
using System.Numerics;
using ImGuiNET;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 图标右下角的原生 ImGui 文本徽标（C#/JSON/XML/FX）。
    /// <para>
    /// 不再为这些类型使用独立位图：通用文本图标统一为 text_file_icon.png，徽标由字体图集
    /// 直接按当前缩放绘制，小尺寸/大图标下都清晰可辨。
    /// </para>
    /// </summary>
    internal static class EditorIconBadge
    {
        public static void Draw(ImDrawListPtr drawList, string? badge, Vector2 iconMin, float iconSize)
        {
            if (string.IsNullOrEmpty(badge) || iconSize <= 0f) return;

            ImFontPtr font = ImGuiNET.ImGui.GetFont();
            float baseSize = MathF.Max(1f, ImGuiNET.ImGui.GetFontSize());
            float fontSize = Math.Clamp(iconSize * 0.25f, 8f, 13f);
            float scale = fontSize / baseSize;
            float textW = ImGuiNET.ImGui.CalcTextSize(badge).X * scale;
            float padX = MathF.Max(1.5f, iconSize * 0.035f);
            float boxW = textW + padX * 2f;
            float boxH = fontSize + 2f;
            float margin = MathF.Max(1f, iconSize * 0.03f);
            float x = iconMin.X + iconSize - boxW + margin;
            float y = iconMin.Y + iconSize - boxH + margin;

            drawList.AddRectFilled(new Vector2(x, y), new Vector2(x + boxW, y + boxH), 0xD0101218u, 3f);
            drawList.AddText(font, fontSize, new Vector2(x + padX, y + 1f), 0xFFFFFFFFu, badge);
        }
    }
}
