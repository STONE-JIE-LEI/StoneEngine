using System;
using ImGuiNET;
using XnaColor = Microsoft.Xna.Framework.Color;
using XnaVector4 = Microsoft.Xna.Framework.Vector4;
using NVector4 = System.Numerics.Vector4;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 颜色字段：DirectColorEdit（Inspector / EngineSettings 旧 ColorEdit4）与
    /// SwatchPopupRow（EditorUiKit.ColorRow：色块弹窗 + 透明预设 + Hex + 复位）。
    /// <para>
    /// 输入统一归一化为 RGBA Vector4 / XnaColor；输出 CLR 类型按 Descriptor.ValueType（回退当前值运行时类型）：
    /// XnaColor、System.Numerics.Vector4、XNA Vector4、Hex 字符串。字符串口径由 Options.HexFormatHint 决定：
    /// "ARGB" 保留旧 EditorUiKit #AARRGGBB；其余（默认 / "RGBA"）写 #RRGGBBAA。
    /// </para>
    /// </summary>
    public sealed class ColorField : IPropertyFieldDrawer
    {
        private const string DirectGestureSlot = "color.active";
        private const string PopupOpenSlot = "color.popupOpen";

        public string Key => "builtin.color";

        public bool CanDraw(PropertyFieldDescriptor descriptor)
            => descriptor != null && descriptor.Kind == PropertyFieldKind.Color;

        public PropertyFieldResult Draw(in PropertyFieldContext context)
        {
            PropertyFieldDescriptor descriptor = context.Descriptor;
            PropertyFieldOptions options = context.Options ?? new PropertyFieldOptions();
            IFieldTransientState state = context.State ?? new FieldTransientState();

            // 只读由 Host/RowChrome 用 FormatReadOnly 呈现；直接调用本 Drawer 时防御性返回，不改只读值。
            if (descriptor.IsReadOnly) return PropertyFieldResult.Unchanged;

            if (options.ColorLayout == ColorRowLayout.SwatchPopupRow)
                return DrawSwatchPopup(in context, options, state);
            if (options.ColorLayout == ColorRowLayout.SchemaDefaultFallback)
                return DrawSchemaDefaultFallback(in context, options);
            return DrawDirectColorEdit(in context, options, state);
        }

        /// <summary>
        /// GUI schema 旧样式：空串 = 跟随默认；勾选「使用默认」写空串，取消后写当前生效色。
        /// 覆盖态 ColorEdit4 连续预览 + 释放收手势，透明预设立即提交；与旧 Checkbox+TrackEdit 语义一致。
        /// </summary>
        private static PropertyFieldResult DrawSchemaDefaultFallback(
            in PropertyFieldContext context, PropertyFieldOptions options)
        {
            PropertyFieldDescriptor descriptor = context.Descriptor;
            string id = context.Id ?? string.Empty;
            string current = context.Value as string ?? string.Empty;
            bool useDefault = string.IsNullOrWhiteSpace(current);
            XnaColor effective = useDefault
                ? ToXnaColor(options.ResetValue, options)
                : ToXnaColor(current, options);
            Func<XnaColor, string> format = options.HexFormatter
                ?? (c => PropertyValueConverter.ColorToHexRgba(c));

            bool toggled = ImGuiNET.ImGui.Checkbox("使用默认##" + id, ref useDefault);
            PropertyFieldResult result = toggled
                ? PropertyFieldResult.Commit(useDefault ? string.Empty : format(effective))
                : PropertyFieldResult.Unchanged;

            if (useDefault)
            {
                NVector4 rgba = new(effective.R / 255f, effective.G / 255f, effective.B / 255f,
                    effective.A / 255f);
                ImGuiNET.ImGui.ColorButton("##" + id + "_default", rgba,
                    ImGuiColorEditFlags.AlphaBar | ImGuiColorEditFlags.AlphaPreviewHalf |
                    ImGuiColorEditFlags.NoTooltip,
                    new System.Numerics.Vector2(Math.Max(80f, ImGuiNET.ImGui.GetContentRegionAvail().X),
                        ImGuiNET.ImGui.GetFrameHeight()));
                if (ImGuiNET.ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                    ImGuiNET.ImGui.SetTooltip("跟随主题：" + format(effective));
                return result;
            }

            NVector4 v4 = new(effective.R / 255f, effective.G / 255f, effective.B / 255f,
                effective.A / 255f);
            ImGuiNET.ImGui.SetNextItemWidth(-(20f + ImGuiNET.ImGui.GetStyle().ItemSpacing.X + 4f));
            bool changed = ImGuiNET.ImGui.ColorEdit4("##" + id, ref v4,
                ImGuiColorEditFlags.AlphaBar | ImGuiColorEditFlags.AlphaPreviewHalf |
                ImGuiColorEditFlags.NoInputs);
            bool gestureEnded = ImGuiNET.ImGui.IsItemDeactivatedAfterEdit();
            ImGuiNET.ImGui.SameLine();
            if (EditorUiKit.TransparentSwatch(id, 20f))
            {
                var cleared = new XnaColor(
                    (byte)Math.Clamp(v4.X * 255f, 0f, 255f),
                    (byte)Math.Clamp(v4.Y * 255f, 0f, 255f),
                    (byte)Math.Clamp(v4.Z * 255f, 0f, 255f), (byte)0);
                return PropertyFieldResult.Commit(format(cleared));
            }
            if (changed)
            {
                var edited = new XnaColor(
                    (byte)Math.Clamp(v4.X * 255f, 0f, 255f),
                    (byte)Math.Clamp(v4.Y * 255f, 0f, 255f),
                    (byte)Math.Clamp(v4.Z * 255f, 0f, 255f),
                    (byte)Math.Clamp(v4.W * 255f, 0f, 255f));
                return new PropertyFieldResult(format(edited), true, FieldEditPhase.Preview, gestureEnded);
            }
            if (gestureEnded) return PropertyFieldResult.EndGesture();
            return result;
        }

        /// <summary>Inspector / EngineSettings 旧样式：单个 ColorEdit4，flags 原样透传；返回 RGBA 0..1。</summary>
        private static PropertyFieldResult DrawDirectColorEdit(
            in PropertyFieldContext context, PropertyFieldOptions options, IFieldTransientState state)
        {
            PropertyFieldDescriptor descriptor = context.Descriptor;
            NVector4 v4 = ToVector4(context.Value, options);
            bool changed = ImGuiNET.ImGui.ColorEdit4("##v", ref v4, options.ColorFlags);
            bool active = ImGuiNET.ImGui.IsItemActive();
            bool gestureEnded = FieldGestureState.Update(state, DirectGestureSlot, active);

            if (changed)
            {
                object value = BuildOutput(descriptor, context.Value, v4, options);
                // 松手/失焦帧可能同时带回最后一次改值，手势结束标志不能丢。
                return new PropertyFieldResult(value, true, FieldEditPhase.Preview, gestureEnded);
            }
            if (gestureEnded)
                return PropertyFieldResult.EndGesture();
            return PropertyFieldResult.Unchanged;
        }

        /// <summary>
        /// GUI / Overrides / Theme 旧样式：EditorUiKit.ColorRow（标签/Hex/复位都画在控件内部，Host 已抑制外层标签）。
        /// 取色弹窗打开期间的改值算连续预览；透明/复位/弹窗内一次点击等不在弹窗中的改值算离散提交；
        /// 弹窗由开到关的收尾帧单独上报 GestureEnded。
        /// </summary>
        private static PropertyFieldResult DrawSwatchPopup(
            in PropertyFieldContext context, PropertyFieldOptions options, IFieldTransientState state)
        {
            PropertyFieldDescriptor descriptor = context.Descriptor;
            string id = context.Id ?? string.Empty;
            string label = descriptor.Label ?? string.Empty;

            XnaColor edited = ToXnaColor(context.Value, options);
            XnaColor resetColor = ToXnaColor(options.ResetValue, options);

            bool wasOpen = state.TryGet<bool>(PopupOpenSlot, out bool previous) && previous;
            bool changed = EditorUiKit.ColorRow(id, label, ref edited, resetColor,
                options.SwatchTooltip, options.HexFormatter);
            bool popupOpen = ImGuiNET.ImGui.IsPopupOpen("pick_" + id);
            state.Set(PopupOpenSlot, popupOpen);

            if (changed)
            {
                object value = BuildOutput(descriptor, context.Value,
                    PropertyValueConverter.ColorToVector4(edited), options);
                // 弹窗内取色 → Preview；透明预设 / 复位（以及弹窗关闭同帧的改值）→ Commit。
                return popupOpen ? PropertyFieldResult.Preview(value) : PropertyFieldResult.Commit(value);
            }
            if (wasOpen && !popupOpen)
                return PropertyFieldResult.EndGesture();
            return PropertyFieldResult.Unchanged;
        }

        // ---------------- 值归一化 / 输出 ----------------

        private static NVector4 ToVector4(object? value, PropertyFieldOptions options) => value switch
        {
            XnaColor color => PropertyValueConverter.ColorToVector4(color),
            NVector4 numerics => numerics,
            XnaVector4 xna => PropertyValueConverter.XnaVector4ToNumerics(xna),
            string hex => PropertyValueConverter.ColorToVector4(ParseHexOrWhite(hex, options)),
            _ => PropertyValueConverter.ColorToVector4(XnaColor.White),
        };

        private static XnaColor ToXnaColor(object? value, PropertyFieldOptions options) => value switch
        {
            XnaColor color => color,
            NVector4 numerics => PropertyValueConverter.Vector4ToColor(numerics),
            XnaVector4 xna => PropertyValueConverter.Vector4ToColor(PropertyValueConverter.XnaVector4ToNumerics(xna)),
            string hex => ParseHexOrWhite(hex, options),
            _ => XnaColor.White,
        };

        /// <summary>六位 #RRGGBB 两种口径都能读；八位按 HexFormatHint 选择 legacy ARGB 或默认 RGBA。非法/空回退白色。</summary>
        private static XnaColor ParseHexOrWhite(string? hex, PropertyFieldOptions options)
        {
            if (IsLegacyArgb(options.HexFormatHint)
                && PropertyValueConverter.TryColorFromHexLegacyAarrggbb(hex, out XnaColor legacy))
                return legacy;
            return PropertyValueConverter.TryColorFromHexRgba(hex, out XnaColor color) ? color : XnaColor.White;
        }

        /// <summary>
        /// 返回类型：优先 Descriptor.ValueType；若其不是颜色可表达类型（如 object / 自定义包装），
        /// 再看当前值的运行时类型；都不认识时回退 XnaColor。字符串按 HexFormatHint 输出。
        /// </summary>
        private static object BuildOutput(PropertyFieldDescriptor descriptor, object? current,
            NVector4 v4, PropertyFieldOptions options)
        {
            Type? target = descriptor.ValueType;
            if (!IsKnownOutputType(target) && current != null)
                target = current.GetType();

            if (target == typeof(NVector4)) return v4;
            if (target == typeof(XnaVector4)) return PropertyValueConverter.NumericsToXnaVector4(v4);

            XnaColor color = PropertyValueConverter.Vector4ToColor(v4);
            if (target == typeof(string)) return FormatHex(color, options);
            return color;
        }

        private static bool IsKnownOutputType(Type? type)
            => type == typeof(XnaColor) || type == typeof(NVector4)
               || type == typeof(XnaVector4) || type == typeof(string);

        private static string FormatHex(XnaColor color, PropertyFieldOptions options)
            => IsLegacyArgb(options.HexFormatHint)
                ? PropertyValueConverter.ColorToHexLegacyAarrggbb(color)
                : PropertyValueConverter.ColorToHexRgba(color);

        private static bool IsLegacyArgb(string? hexFormatHint)
            => string.Equals(hexFormatHint?.Trim(), "ARGB", StringComparison.OrdinalIgnoreCase);
    }
}
