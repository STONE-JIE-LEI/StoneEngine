using System;
using ImGuiNET;
using StoneEngine.Particles;
using XnaColor = Microsoft.Xna.Framework.Color;
using NumVec2 = System.Numerics.Vector2;
using NumVec4 = System.Numerics.Vector4;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// Particle 颜色渐变自定义 Drawer（custom.particle.gradient）：
    /// 色条 + 锚点拖拽 + 关键帧时间/颜色/删除；纯控件，不接触宿主/命令栈。
    /// 拖拽状态只服务本 Drawer 实例（与旧 ParticleEditorPanel 字段同生命周期）。
    /// </summary>
    public sealed class ParticleGradientField : IPropertyFieldDrawer
    {
        public const string DrawerKey = "particle.gradient";
        private int _dragGradientKey = -1;

        public string Key => DrawerKey;

        public bool CanDraw(PropertyFieldDescriptor descriptor)
            => descriptor != null && descriptor.Kind == PropertyFieldKind.Custom
               && string.Equals(descriptor.CustomDrawerKey, DrawerKey, StringComparison.Ordinal);

        public PropertyFieldResult Draw(in PropertyFieldContext context)
        {
            if (context.Value is not ParticleGradient gradient) return PropertyFieldResult.Unchanged;
            bool changed = DrawGradientEditor(context.Descriptor.Label ?? string.Empty, gradient);
            return changed ? PropertyFieldResult.Commit(context.Value) : PropertyFieldResult.Unchanged;
        }

        private bool DrawGradientEditor(string label, ParticleGradient gradient)
        {
            bool changed = false;
            ImGuiNET.ImGui.PushID("##gradient_editor");
            try
            {
                ImGuiNET.ImGui.TextUnformatted(label);
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled(gradient.Enabled
                    ? $"（{gradient.Count} 帧，覆盖起止色）"
                    : "（未启用：需 ≥2 帧）");
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("+ 关键帧"))
                {
                    float t = 0.5f;
                    gradient.AddKey(t, gradient.IsEmpty ? XnaColor.White : gradient.Evaluate(t));
                    changed = true;
                }
                if (!gradient.IsEmpty)
                {
                    ImGuiNET.ImGui.SameLine();
                    if (ImGuiNET.ImGui.SmallButton("清空"))
                    {
                        gradient.Clear();
                        changed = true;
                    }
                }

                changed |= DrawGradientBar(gradient);
                changed |= GradientKeyRows(gradient);
            }
            finally
            {
                ImGuiNET.ImGui.PopID();
            }
            return changed;
        }

        private bool DrawGradientBar(ParticleGradient gradient)
        {
            bool changed = false;
            // ★ 色条 + 下方锚点必须都落在同一个 InvisibleButton 的命中区内：
            //   旧实现把三角锚点画到 size.Y 之外，下一行的「时间/颜色/删除」控件会盖住它，
            //   关键帧一多就点不到（用户报障）。这里把 item 高度加到 54，锚点画在 34..42。
            const float barHeight = 34f;
            const float markerTop = barHeight;
            const float markerBottom = barHeight + 9f;
            float height = 54f;
            NumVec2 size = new(ImGuiNET.ImGui.GetContentRegionAvail().X, height);
            NumVec2 origin = ImGuiNET.ImGui.GetCursorScreenPos();
            ImGuiNET.ImGui.InvisibleButton("##gradient_bar", size);
            bool hovered = ImGuiNET.ImGui.IsItemHovered();
            bool active = ImGuiNET.ImGui.IsItemActive();
            var dl = ImGuiNET.ImGui.GetWindowDrawList();
            dl.AddRectFilled(origin, origin + size, 0xFF1B1B1B);

            const int strips = 64;
            for (int i = 0; i < strips; i++)
            {
                float t = (i + 0.5f) / strips;
                XnaColor c = gradient.IsEmpty ? XnaColor.White : gradient.Evaluate(t);
                uint col = ImGuiNET.ImGui.ColorConvertFloat4ToU32(
                    new NumVec4(c.R / 255f, c.G / 255f, c.B / 255f, 1f));
                float x0 = origin.X + size.X * i / strips;
                float x1 = origin.X + size.X * (i + 1) / strips;
                dl.AddRectFilled(new NumVec2(x0, origin.Y), new NumVec2(x1, origin.Y + barHeight), col);
            }
            // 锚点轨道分隔线（让用户看出三角是"色条下方"的可拖锚点，而不是表格的一部分）
            dl.AddLine(new NumVec2(origin.X, origin.Y + markerTop),
                new NumVec2(origin.X + size.X, origin.Y + markerTop), 0xFF444444);

            NumVec2 mouse = ImGuiNET.ImGui.GetIO().MousePos;
            const uint marker = 0xFFFFFFFF;
            for (int i = 0; i < gradient.RawKeys.Count; i++)
            {
                float x = origin.X + gradient.RawKeys[i].Time * size.X;
                dl.AddTriangleFilled(
                    new NumVec2(x, origin.Y + markerTop),
                    new NumVec2(x - 5f, origin.Y + markerBottom),
                    new NumVec2(x + 5f, origin.Y + markerBottom),
                    _dragGradientKey == i ? 0xFFFFD040u : marker);
            }

            if (hovered && ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                float best = 10f;
                int bestIndex = -1;
                for (int i = 0; i < gradient.RawKeys.Count; i++)
                {
                    float x = origin.X + gradient.RawKeys[i].Time * size.X;
                    float d = MathF.Abs(mouse.X - x);
                    if (d < best) { best = d; bestIndex = i; }
                }
                _dragGradientKey = bestIndex;
            }

            if (active && _dragGradientKey >= 0 && _dragGradientKey < gradient.RawKeys.Count)
            {
                if (ImGuiNET.ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0f))
                {
                    float t = Math.Clamp((mouse.X - origin.X) / MathF.Max(1f, size.X), 0f, 1f);
                    ParticleGradientKey k = gradient.RawKeys[_dragGradientKey];
                    k.Time = t;
                    gradient.RawKeys[_dragGradientKey] = k;
                    gradient.RawKeys.Sort((a, b) => a.Time.CompareTo(b.Time));
                    _dragGradientKey = gradient.RawKeys.FindIndex(x => MathF.Abs(x.Time - t) < 1e-5f);
                    changed = true;
                }
            }

            if (ImGuiNET.ImGui.IsMouseReleased(ImGuiMouseButton.Left))
                _dragGradientKey = -1;

            return changed;
        }

        private bool GradientKeyRows(ParticleGradient gradient)
        {
            for (int i = 0; i < gradient.RawKeys.Count; i++)
            {
                ImGuiNET.ImGui.PushID($"gk{i}");
                ParticleGradientKey k = gradient.RawKeys[i];
                float t = k.Time;
                ImGuiNET.ImGui.SetNextItemWidth(72f);
                bool changed = ImGuiNET.ImGui.DragFloat("时间", ref t, 0.005f, 0f, 1f, "%.3f");
                if (changed)
                {
                    k.Time = Math.Clamp(t, 0f, 1f);
                    gradient.RawKeys[i] = k;
                    gradient.RawKeys.Sort((a, b) => a.Time.CompareTo(b.Time));
                }
                ImGuiNET.ImGui.SameLine();
                var c = k.Color;
                NumVec4 v4 = new(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f);
                if (ImGuiNET.ImGui.ColorEdit4("颜色", ref v4,
                        ImGuiColorEditFlags.AlphaBar | ImGuiColorEditFlags.AlphaPreviewHalf))
                {
                    k.Color = new XnaColor(
                        (byte)Math.Clamp(v4.X * 255f, 0f, 255f),
                        (byte)Math.Clamp(v4.Y * 255f, 0f, 255f),
                        (byte)Math.Clamp(v4.Z * 255f, 0f, 255f),
                        (byte)Math.Clamp(v4.W * 255f, 0f, 255f));
                    gradient.RawKeys[i] = k;
                    changed = true;
                }
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("删除"))
                {
                    gradient.RawKeys.RemoveAt(i);
                    ImGuiNET.ImGui.PopID();
                    return true;
                }
                ImGuiNET.ImGui.PopID();
                if (changed) return true;
            }
            return false;
        }

    }
}
