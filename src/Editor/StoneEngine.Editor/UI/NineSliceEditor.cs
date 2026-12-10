using Microsoft.Xna.Framework;
using StoneEngine.Rendering;
using System;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 可复用的九宫格切分编辑器（Sprite / GUI 背景 / 画布纹理共用）：
    /// 纹理预览 + 四条可拖分割线 + 四个数值框 + 「重置为 1/3」。
    /// <para>
    /// 只负责"算出新的四边宽度"，不碰数据模型 —— 调用方拿到 <c>changed</c> 后自己走撤销/属性写入，
    /// 这样 Sprite（[SceneProperty]）、GUI（属性 schema）、画布（图元字段）三条路径都不必各写一份切分 UI。
    /// </para>
    /// </summary>
    public static class NineSliceEditor
    {
        /// <summary>每帧调用；返回 true 表示四边宽度被修改（结果写在 <paramref name="border"/>）。</summary>
        /// <param name="id">唯一 ID 前缀（不同控件不能重名）。</param>
        /// <param name="textureHandle">纹理句柄（0 = 未装载，只画灰底 + 分割线）。</param>
        /// <param name="texW">源纹理宽（像素）。</param>
        /// <param name="texH">源纹理高。</param>
        /// <param name="border">当前四边宽度。</param>
        /// <param name="dragEdge">拖拽状态（调用方持有，跨帧保留）。</param>
        public static bool Draw(string id, nint textureHandle, int texW, int texH,
            ref NineSliceBorder border, ref int dragEdge)
        {
            if (texW <= 0 || texH <= 0) return false;

            bool changed = false;
            float maxW = MathF.Max(120f, ImGuiNET.ImGui.GetContentRegionAvail().X);
            float scale = MathF.Min(1f, MathF.Min(maxW / texW, 260f / texH));
            var size = new System.Numerics.Vector2(texW * scale, texH * scale);

            System.Numerics.Vector2 origin = ImGuiNET.ImGui.GetCursorScreenPos();
            ImGuiNET.ImGui.InvisibleButton("##nine_preview_" + id, size);
            bool active = ImGuiNET.ImGui.IsItemActive();
            bool hovered = ImGuiNET.ImGui.IsItemHovered();

            var dl = ImGuiNET.ImGui.GetWindowDrawList();
            if (textureHandle != 0)
                dl.AddImage(textureHandle, origin, origin + size,
                    System.Numerics.Vector2.Zero, System.Numerics.Vector2.One);
            else
                dl.AddRectFilled(origin, origin + size, 0xFF202020);

            float L = border.Left * scale, T = border.Top * scale;
            float R = (texW - border.Right) * scale, B = (texH - border.Bottom) * scale;
            const uint lineColor = 0xFFFF9A40;
            dl.AddRect(origin, origin + size, 0xFF808080);
            dl.AddLine(origin + new System.Numerics.Vector2(L, 0), origin + new System.Numerics.Vector2(L, size.Y), lineColor, 1.5f);
            dl.AddLine(origin + new System.Numerics.Vector2(R, 0), origin + new System.Numerics.Vector2(R, size.Y), lineColor, 1.5f);
            dl.AddLine(origin + new System.Numerics.Vector2(0, T), origin + new System.Numerics.Vector2(size.X, T), lineColor, 1.5f);
            dl.AddLine(origin + new System.Numerics.Vector2(0, B), origin + new System.Numerics.Vector2(size.X, B), lineColor, 1.5f);

            if (hovered || active)
            {
                System.Numerics.Vector2 m = ImGuiNET.ImGui.GetMousePos() - origin;
                if (ImGuiNET.ImGui.IsMouseClicked(ImGuiNET.ImGuiMouseButton.Left))
                {
                    float dL = MathF.Abs(m.X - L), dR = MathF.Abs(m.X - R);
                    float dT = MathF.Abs(m.Y - T), dB = MathF.Abs(m.Y - B);
                    float best = MathF.Min(MathF.Min(dL, dR), MathF.Min(dT, dB));
                    if (best <= 8f)
                        dragEdge = best == dL ? 0 : best == dR ? 2 : best == dT ? 1 : 3;
                }

                if (active && dragEdge >= 0 && ImGuiNET.ImGui.IsMouseDragging(ImGuiNET.ImGuiMouseButton.Left))
                {
                    int sx = Math.Clamp((int)MathF.Round(m.X / scale), 0, texW);
                    int sy = Math.Clamp((int)MathF.Round(m.Y / scale), 0, texH);
                    int l = border.Left, t = border.Top, r = border.Right, b = border.Bottom;
                    switch (dragEdge)
                    {
                        case 0: l = Math.Clamp(sx, 0, texW - r - 1); break;
                        case 2: r = Math.Clamp(texW - sx, 0, texW - l - 1); break;
                        case 1: t = Math.Clamp(sy, 0, texH - b - 1); break;
                        case 3: b = Math.Clamp(texH - sy, 0, texH - t - 1); break;
                    }
                    var next = new NineSliceBorder(l, t, r, b);
                    if (next != border) { border = next; changed = true; }
                }
                if (ImGuiNET.ImGui.IsMouseReleased(ImGuiNET.ImGuiMouseButton.Left)) dragEdge = -1;
            }

            ImGuiNET.ImGui.TextDisabled("拖动橙色分割线，或直接输像素（源纹理像素）");
            int cl = border.Left, ct = border.Top, cr = border.Right, cb = border.Bottom;
            bool edited = false;
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.DragInt("左##" + id + "_l", ref cl, 0.5f, 0, texW - cr - 1)) edited = true;
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.DragInt("上##" + id + "_t", ref ct, 0.5f, 0, texH - cb - 1)) edited = true;
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.DragInt("右##" + id + "_r", ref cr, 0.5f, 0, texW - cl - 1)) edited = true;
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.DragInt("下##" + id + "_b", ref cb, 0.5f, 0, texH - ct - 1)) edited = true;
            if (edited)
            {
                var next = new NineSliceBorder(cl, ct, cr, cb);
                if (next != border) { border = next; changed = true; }
            }

            float width = ImGuiNET.ImGui.GetContentRegionAvail().X;
            if (ImGuiNET.ImGui.Button("重置为默认 1/3##" + id + "_reset", new System.Numerics.Vector2(width, 0f)))
            {
                // 1/3 按"纹理与目标里较小者"的尺寸算由调用方决定不了，这里统一按纹理 1/3（最常见场景）
                int l = Math.Max(1, texW / 3), t = Math.Max(1, texH / 3);
                border = new NineSliceBorder(l, t, l, t);
                changed = true;
            }

            return changed;
        }
    }
}
