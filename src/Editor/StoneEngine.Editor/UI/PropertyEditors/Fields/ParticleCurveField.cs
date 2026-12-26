using System;
using ImGuiNET;
using StoneEngine.Particles;
using XnaColor = Microsoft.Xna.Framework.Color;
using NumVec2 = System.Numerics.Vector2;
using NumVec4 = System.Numerics.Vector4;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// Particle 生命周期曲线自定义 Drawer（custom.particle.curve）：
    /// 曲线画布拖拽/双击加帧 + 关键帧行 + 插值组合 + 清空；纯控件，不接触宿主/命令栈。
    /// 拖拽状态只服务本 Drawer 实例（与旧 ParticleEditorPanel 字段同生命周期）。
    /// </summary>
    public sealed class ParticleCurveField : IPropertyFieldDrawer
    {
        public const string DrawerKey = "particle.curve";
        private int _dragCurve = -1;
        private int _dragKey = -1;

        public string Key => DrawerKey;

        public bool CanDraw(PropertyFieldDescriptor descriptor)
            => descriptor != null && descriptor.Kind == PropertyFieldKind.Custom
               && string.Equals(descriptor.CustomDrawerKey, DrawerKey, StringComparison.Ordinal);

        public PropertyFieldResult Draw(in PropertyFieldContext context)
        {
            if (context.Value is not ParticleCurve curve) return PropertyFieldResult.Unchanged;
            int curveId = ResolveCurveId(context.Descriptor.Key);
            XnaColor color = curveId switch
            {
                1 => new XnaColor(140, 240, 160),
                2 => new XnaColor(255, 200, 120),
                _ => new XnaColor(120, 200, 255),
            };
            bool changed = DrawCurveEditor(context.Descriptor.Label ?? string.Empty, curveId, curve, color);
            // DraftOnly 绑定：Commit 只用于让协调器调用 ApplyPreview 记录 changed（无撤销/无文案）。
            return changed ? PropertyFieldResult.Commit(context.Value) : PropertyFieldResult.Unchanged;
        }

        private static int ResolveCurveId(string? key)
        {
            if (!string.IsNullOrEmpty(key) && char.IsDigit(key![^1]))
                return Math.Clamp(key[^1] - '0', 0, 2);
            return 0;
        }

        private bool DrawCurveEditor(string label, int curveId, ParticleCurve curve, XnaColor color)
        {
            bool changed = false;
            ImGuiNET.ImGui.PushID("##curve_" + curveId);
            try
            {
                ImGuiNET.ImGui.TextUnformatted(label);
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled(curve.IsEmpty
                    ? "（空 = 不调制，倍率恒 1）"
                    : $"（{curve.Count} 帧，{curve.Interpolation}）");
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("+ 关键帧"))
                {
                    curve.AddKey(0.5f, curve.Evaluate(0.5f));
                    changed = true;
                }
                if (!curve.IsEmpty)
                {
                    ImGuiNET.ImGui.SameLine();
                    if (ImGuiNET.ImGui.SmallButton("清空"))
                    {
                        curve.Clear();
                        changed = true;
                    }
                }
                ImGuiNET.ImGui.SameLine();
                int interp = (int)curve.Interpolation;
                ImGuiNET.ImGui.SetNextItemWidth(96f);
                ImGuiNET.ImGui.Combo("##interp", ref interp,
                    new[] { "线性", "平滑" }, 2);
                if (interp != (int)curve.Interpolation)
                {
                    curve.Interpolation = (ParticleCurveInterpolation)interp;
                    changed = true;
                }

                changed |= DrawCurveCanvas(curveId, curve, color);
                changed |= CurveKeyRows(curveId, curve);
            }
            finally
            {
                ImGuiNET.ImGui.PopID();
            }
            return changed;
        }

        private bool DrawCurveCanvas(int curveId, ParticleCurve curve, XnaColor color)
        {
            bool changed = false;
            float height = 112f;
            NumVec2 size = new(ImGuiNET.ImGui.GetContentRegionAvail().X, height);
            NumVec2 origin = ImGuiNET.ImGui.GetCursorScreenPos();
            ImGuiNET.ImGui.InvisibleButton($"##curve_canvas_{curveId}", size);
            bool hovered = ImGuiNET.ImGui.IsItemHovered();
            bool active = ImGuiNET.ImGui.IsItemActive();
            var dl = ImGuiNET.ImGui.GetWindowDrawList();

            // 值域（含 0/1 基线，按关键帧扩展并留 12% 余量）
            float minV = 0f, maxV = 1f;
            foreach (ParticleCurveKey k in curve.RawKeys)
            {
                if (k.Value < minV) minV = k.Value;
                if (k.Value > maxV) maxV = k.Value;
            }
            if (maxV - minV < 1e-4f) { minV -= 0.5f; maxV += 0.5f; }
            float pad = (maxV - minV) * 0.12f;
            minV -= pad; maxV += pad;
            float span = maxV - minV;

            const uint bg = 0xFF1B1B1B;
            const uint grid = 0xFF3A3A3A;
            const uint axis = 0xFF5A5A5A;
            dl.AddRectFilled(origin, origin + size, bg);
            for (int i = 0; i <= 4; i++)
            {
                float x = origin.X + size.X * i / 4f;
                dl.AddLine(new NumVec2(x, origin.Y), new NumVec2(x, origin.Y + size.Y), grid);
            }
            // 倍率 1 基线
            if (minV <= 1f && maxV >= 1f)
            {
                float y1 = origin.Y + size.Y - (1f - minV) / span * size.Y;
                dl.AddLine(new NumVec2(origin.X, y1), new NumVec2(origin.X + size.X, y1), axis, 1f);
            }

            uint lineColor = ImGuiNET.ImGui.ColorConvertFloat4ToU32(
                new NumVec4(color.R / 255f, color.G / 255f, color.B / 255f, 1f));
            uint keyColor = ImGuiNET.ImGui.ColorConvertFloat4ToU32(
                new NumVec4(1f, 0.86f, 0.35f, 1f));

            // 曲线折线
            int samples = 72;
            NumVec2 prev = default;
            for (int i = 0; i <= samples; i++)
            {
                float t = i / (float)samples;
                float v = curve.IsEmpty ? 1f : curve.Evaluate(t);
                NumVec2 p = new(origin.X + t * size.X,
                    origin.Y + size.Y - Math.Clamp((v - minV) / span, 0f, 1f) * size.Y);
                if (i > 0) dl.AddLine(prev, p, lineColor, 1.6f);
                prev = p;
            }

            // 关键帧圆点 + 拖拽
            int hoverKey = -1;
            NumVec2 mouse = ImGuiNET.ImGui.GetIO().MousePos;
            for (int i = 0; i < curve.RawKeys.Count; i++)
            {
                ParticleCurveKey k = curve.RawKeys[i];
                NumVec2 p = new(origin.X + k.Time * size.X,
                    origin.Y + size.Y - Math.Clamp((k.Value - minV) / span, 0f, 1f) * size.Y);
                float dist = NumVec2.Distance(mouse, p);
                dl.AddCircleFilled(p, _dragCurve == curveId && _dragKey == i ? 6f : 4.5f, keyColor);
                if (hovered && dist <= 9f) hoverKey = i;
            }

            if (hovered && ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            {
                if (hoverKey >= 0)
                {
                    _dragCurve = curveId;
                    _dragKey = hoverKey;
                }
                else
                {
                    // 空白双击 = 在此处加关键帧（单击只清选中，避免误加）
                    if (ImGuiNET.ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                    {
                        float t = Math.Clamp((mouse.X - origin.X) / MathF.Max(1f, size.X), 0f, 1f);
                        float v = minV + (1f - (mouse.Y - origin.Y) / MathF.Max(1f, size.Y)) * span;
                        curve.AddKey(t, v);
                        changed = true;
                        _dragCurve = curveId;
                        _dragKey = curve.RawKeys.FindIndex(k =>
                            MathF.Abs(k.Time - t) < 1e-4f && MathF.Abs(k.Value - v) < 1e-4f);
                    }
                }
            }

            if (active && _dragCurve == curveId && _dragKey >= 0 && _dragKey < curve.RawKeys.Count)
            {
                if (ImGuiNET.ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0f))
                {
                    float t = Math.Clamp((mouse.X - origin.X) / MathF.Max(1f, size.X), 0f, 1f);
                    float v = minV + (1f - (mouse.Y - origin.Y) / MathF.Max(1f, size.Y)) * span;
                    ParticleCurveKey k = curve.RawKeys[_dragKey];
                    k.Time = t;
                    k.Value = v;
                    curve.RawKeys[_dragKey] = k;
                    curve.RawKeys.Sort((a, b) => a.Time.CompareTo(b.Time));
                    _dragKey = curve.RawKeys.FindIndex(x =>
                        MathF.Abs(x.Time - t) < 1e-5f && MathF.Abs(x.Value - v) < 1e-5f);
                    changed = true;
                }
            }

            if (ImGuiNET.ImGui.IsMouseReleased(ImGuiMouseButton.Left))
            {
                _dragCurve = -1;
                _dragKey = -1;
            }

            return changed;
        }

        private bool CurveKeyRows(int curveId, ParticleCurve curve)
        {
            bool changed = false;
            for (int i = 0; i < curve.RawKeys.Count; i++)
            {
                ImGuiNET.ImGui.PushID($"ck{curveId}_{i}");
                ParticleCurveKey k = curve.RawKeys[i];
                float t = k.Time, v = k.Value;
                ImGuiNET.ImGui.SetNextItemWidth(72f);
                if (ImGuiNET.ImGui.DragFloat("时间", ref t, 0.005f, 0f, 1f, "%.3f"))
                {
                    k.Time = Math.Clamp(t, 0f, 1f);
                    curve.RawKeys[i] = k;
                    curve.RawKeys.Sort((a, b) => a.Time.CompareTo(b.Time));
                    changed = true;
                }
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.SetNextItemWidth(72f);
                if (ImGuiNET.ImGui.DragFloat("数值", ref v, 0.01f, -1000f, 1000f, "%.3f"))
                {
                    k.Value = v;
                    curve.RawKeys[i] = k;
                    changed = true;
                }
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("删除"))
                {
                    curve.RawKeys.RemoveAt(i);
                    return true;
                }
                ImGuiNET.ImGui.PopID();
                if (changed) return true;       // 本帧提交，排序后的索引下一帧再看
            }
            return changed;
        }

    }
}
