using System;
using System.Collections.Generic;
using ImGuiNET;
using StoneEngine.Core;
using XnaRectangle = Microsoft.Xna.Framework.Rectangle;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;
using XnaVector4 = Microsoft.Xna.Framework.Vector4;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;
using NVector4 = System.Numerics.Vector4;
using RectangleFCore = StoneEngine.Core.RectangleF;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 向量 / 尺寸 / 矩形字段：按 <see cref="VectorRowLayout"/> 拆分量或合成单个 DragFloatN，
    /// 聚合全部子控件的变更与手势结束（松手帧 DragFloat 通常返回 false，必须独立判断）。
    /// <para>
    /// 返回值 CLR 类型严格按 <see cref="PropertyFieldDescriptor.ValueType"/>：XNA Vector2/3/4、
    /// System.Numerics Vector2/3/4、Core Size2/Size2F、XNA Rectangle。纯控件，不写模型、不压撤销。
    /// </para>
    /// </summary>
    public sealed class VectorField : IPropertyFieldDrawer
    {
        private const string GestureSlot = "vector.active";

        private static readonly string[] XyzwLabels = { "X", "Y", "Z", "W" };
        private static readonly string[] XyzwIds = { "##x", "##y", "##z", "##w" };
        private static readonly string[] WhLabels = { "W", "H" };
        private static readonly string[] WhIds = { "##w", "##h" };
        private static readonly string[] RectangleLabels = { "X", "Y", "W", "H" };
        private static readonly string[] RectangleIds = { "##x", "##y", "##w", "##h" };

        public VectorField(string key = "builtin.vector2")
        {
            Key = key;
        }

        public string Key { get; }

        public bool CanDraw(PropertyFieldDescriptor descriptor)
            => descriptor != null
               && descriptor.Kind is PropertyFieldKind.Vector2
                   or PropertyFieldKind.Vector3
                   or PropertyFieldKind.Vector4
                   or PropertyFieldKind.Size2
                   or PropertyFieldKind.Size2F
                   or PropertyFieldKind.Rectangle;

        public PropertyFieldResult Draw(in PropertyFieldContext context)
        {
            PropertyFieldDescriptor descriptor = context.Descriptor;
            PropertyFieldOptions options = context.Options ?? new PropertyFieldOptions();
            IFieldTransientState state = context.State ?? new FieldTransientState();

            if (!TryGetShape(descriptor.Kind, out int count, out bool isInt, out string[] labels, out string[] ids))
                return PropertyFieldResult.Unchanged;

            // Canvas 的浮点矩形（RectangleF）沿用 Rectangle 的 4 分量形状，但分量是 float 且标签为 X/Y/宽/高。
            bool floatRectangle = descriptor.Kind == PropertyFieldKind.Rectangle
                                  && descriptor.ValueType == typeof(RectangleFCore);
            if (floatRectangle) isInt = false;
            if (options.ComponentLabelsOverride is { Length: > 0 } labelOverride)
                labels = labelOverride.Length >= count ? labelOverride : labels;

            // 中性分量缓冲：按 Kind 读入，返回时再按 ValueType 装回目标 CLR 结构体。
            var floats = new float[4];
            var ints = new int[4];
            ReadComponents(descriptor.Kind, context.Value, floats, ints);

            IReadOnlyDictionary<int, float>? locks = options.LockedVectorComponents;

            // NativeDragN 只覆盖浮点向量；尺寸/矩形以及带锁定分量的场合回退逐分量布局，
            // 这样锁定项仍能按旧 Inspector 显示为禁用控件且不参与写回。
            VectorRowLayout layout = options.VectorLayout;
            bool hasLocks = locks != null && locks.Count > 0;
            bool nativeEligible = descriptor.Kind is PropertyFieldKind.Vector2
                or PropertyFieldKind.Vector3
                or PropertyFieldKind.Vector4;
            if (layout == VectorRowLayout.NativeDragN && (!nativeEligible || hasLocks))
                layout = VectorRowLayout.StackedComponents;

            bool changed = false;
            bool anyActive = false;

            if (layout == VectorRowLayout.NativeDragN)
            {
                // 材质参数 / 引擎设置旧样式：单个 DragFloat2/3/4；步进默认 0.01（或元数据 Step），格式 %.3f。
                float step = (float)(options.VectorStepOverride ?? (descriptor.Step > 0 ? descriptor.Step : 0.01));
                string format = options.VectorFormatOverride ?? "%.3f";
                switch (count)
                {
                    case 2:
                    {
                        var v = new NVector2(floats[0], floats[1]);
                        if (ImGuiNET.ImGui.DragFloat2("##v", ref v, step, 0f, 0f, format))
                        {
                            floats[0] = v.X;
                            floats[1] = v.Y;
                            changed = true;
                        }
                        break;
                    }
                    case 3:
                    {
                        var v = new NVector3(floats[0], floats[1], floats[2]);
                        if (ImGuiNET.ImGui.DragFloat3("##v", ref v, step, 0f, 0f, format))
                        {
                            floats[0] = v.X;
                            floats[1] = v.Y;
                            floats[2] = v.Z;
                            changed = true;
                        }
                        break;
                    }
                    default:
                    {
                        var v = new NVector4(floats[0], floats[1], floats[2], floats[3]);
                        if (ImGuiNET.ImGui.DragFloat4("##v", ref v, step, 0f, 0f, format))
                        {
                            floats[0] = v.X;
                            floats[1] = v.Y;
                            floats[2] = v.Z;
                            floats[3] = v.W;
                            changed = true;
                        }
                        break;
                    }
                }
                anyActive = ImGuiNET.ImGui.IsItemActive();
            }
            else
            {
                // 逐分量：Inspector 旧 FieldLabel（标签左置 + 控件占满余宽）、EngineSettings 无标签整宽、半宽两列。
                float floatStep = (float)(options.VectorStepOverride ?? 0.01);
                string floatFormat = options.VectorFormatOverride ?? "%.2f";
                float halfWidth = options.HalfRowFillWidth
                    ? MathF.Max(60f, (ImGuiNET.ImGui.GetContentRegionAvail().X
                                       - ImGuiNET.ImGui.GetStyle().ItemSpacing.X) / 2f)
                    : 70f;
                // InlineComponents：按当前可用宽度给「标签 + 等宽控件」分配预算，一行放下全部分量。
                // 标签宽度实际测量（X/Y/W/H 或中文标签），组内间距略小于普通 ItemSpacing，避免窄面板被裁切。
                float inlineGap = 2f;
                float inlineGroupSpacing = MathF.Max(4f, ImGuiNET.ImGui.GetStyle().ItemSpacing.X * 0.75f);
                float inlineWidth = -1f;
                if (layout == VectorRowLayout.InlineComponents && count > 1)
                {
                    float avail = ImGuiNET.ImGui.GetContentRegionAvail().X;
                    float labelTotal = 0f;
                    for (int i = 0; i < count; i++)
                        labelTotal += ImGuiNET.ImGui.CalcTextSize(labels[i]).X;
                    float reserved = labelTotal + count * inlineGap + (count - 1) * inlineGroupSpacing;
                    inlineWidth = MathF.Max(32f, (avail - reserved) / count);
                }
                for (int i = 0; i < count; i++)
                {
                    float lockedDisplay = 0f;
                    bool locked = locks != null && locks.TryGetValue(i, out lockedDisplay);

                    switch (layout)
                    {
                        case VectorRowLayout.BareStackedComponents:
                            // 旧 EngineSettings Rectangle 样式：无可见分量标签、逐行整宽。
                            ImGuiNET.ImGui.SetNextItemWidth(-1f);
                            break;
                        case VectorRowLayout.HalfRowPairs:
                            // 旧 EditValueInPlace 向量样式：两分量一行；Script 旧样式按可用宽度均分。
                            if ((i & 1) == 1) ImGuiNET.ImGui.SameLine();
                            ImGuiNET.ImGui.SetNextItemWidth(halfWidth);
                            break;
                        case VectorRowLayout.LabeledAboveComponents:
                            // Canvas 检查器旧样式：标签（父标签 + 分量）在上、控件整宽在下一行。
                            ImGuiNET.ImGui.TextDisabled(
                                string.IsNullOrEmpty(descriptor.Label)
                                    ? labels[i]
                                    : descriptor.Label + "  " + labels[i]);
                            ImGuiNET.ImGui.SetNextItemWidth(options.ExplicitControlWidth ?? -1f);
                            break;
                        case VectorRowLayout.StackedComponents:
                        default:
                            ImGuiNET.ImGui.TextUnformatted(labels[i]);
                            ImGuiNET.ImGui.SameLine();
                            if (options.FullWidthVectorComponents) ImGuiNET.ImGui.SetNextItemWidth(-1f);
                            break;
                        case VectorRowLayout.InlineComponents:
                            if (i > 0) ImGuiNET.ImGui.SameLine(0f, inlineGroupSpacing);
                            ImGuiNET.ImGui.TextUnformatted(labels[i]);
                            ImGuiNET.ImGui.SameLine(0f, inlineGap);
                            // 只有一个分量时默认铺满整行；多分量时均分可用宽度。
                            ImGuiNET.ImGui.SetNextItemWidth(count == 1 ? -1f : inlineWidth);
                            break;
                    }

                    if (locked) ImGuiNET.ImGui.BeginDisabled();
                    try
                    {
                        if (isInt)
                        {
                            // Size2 / Rectangle：旧 Inspector 用无范围 DragInt（默认步进 1）。
                            int value = locked ? PropertyValueConverter.ToIntBound(lockedDisplay, 0) : ints[i];
                            bool itemChanged;
                            if (options.ComponentRanges != null
                                && options.ComponentRanges.TryGetValue(i, out (double Min, double Max) intRange))
                            {
                                itemChanged = ImGuiNET.ImGui.DragInt(ids[i], ref value,
                                    PropertyValueConverter.ToIntBound(intRange.Min, int.MinValue),
                                    PropertyValueConverter.ToIntBound(intRange.Max, int.MaxValue));
                            }
                            else
                            {
                                itemChanged = ImGuiNET.ImGui.DragInt(ids[i], ref value);
                            }
                            if (itemChanged && !locked)
                            {
                                ints[i] = value;
                                changed = true;
                            }
                        }
                        else
                        {
                            float value = locked ? lockedDisplay : floats[i];
                            float compMin = 0f, compMax = 0f;
                            if (options.ComponentRanges != null
                                && options.ComponentRanges.TryGetValue(i, out (double Min, double Max) range))
                            {
                                compMin = (float)range.Min;
                                compMax = (float)range.Max;
                            }
                            // Size2F 保持旧 Inspector 的 DragFloat(step) 口径（默认格式 %.3f）；
                            // Vector2/3/4 与浮点矩形用固定 (step, min, max, format) 口径。
                            bool itemChanged = descriptor.Kind == PropertyFieldKind.Size2F && options.ComponentRanges == null
                                ? ImGuiNET.ImGui.DragFloat(ids[i], ref value, floatStep)
                                : ImGuiNET.ImGui.DragFloat(ids[i], ref value, floatStep, compMin, compMax, floatFormat);
                            if (itemChanged && !locked)
                            {
                                floats[i] = value;
                                changed = true;
                            }
                        }

                        // 锁定分量不参与手势：禁用控件本就不会激活，这里再显式排除保险。
                        if (!locked && ImGuiNET.ImGui.IsItemActive()) anyActive = true;
                    }
                    finally
                    {
                        if (locked) ImGuiNET.ImGui.EndDisabled();
                    }
                }
            }

            bool gestureEnded = FieldGestureState.Update(state, GestureSlot, anyActive);
            if (changed)
            {
                object value = BuildValue(descriptor, floats, ints);
                // 改值帧可以是手势最后一帧（松手帧 DragFloat 已经不 active），所以 GestureEnded 与 Preview 并存。
                return new PropertyFieldResult(value, true, FieldEditPhase.Preview, gestureEnded);
            }
            if (gestureEnded)
                return PropertyFieldResult.EndGesture();
            return PropertyFieldResult.Unchanged;
        }

        /// <summary>各 Kind 的分量数、分量类型（int/float）与标签/隐藏 ID。</summary>
        private static bool TryGetShape(PropertyFieldKind kind, out int count, out bool isInt,
            out string[] labels, out string[] ids)
        {
            switch (kind)
            {
                case PropertyFieldKind.Vector2:
                    count = 2; isInt = false; labels = XyzwLabels; ids = XyzwIds; return true;
                case PropertyFieldKind.Vector3:
                    count = 3; isInt = false; labels = XyzwLabels; ids = XyzwIds; return true;
                case PropertyFieldKind.Vector4:
                    count = 4; isInt = false; labels = XyzwLabels; ids = XyzwIds; return true;
                case PropertyFieldKind.Size2:
                    count = 2; isInt = true; labels = WhLabels; ids = WhIds; return true;
                case PropertyFieldKind.Size2F:
                    count = 2; isInt = false; labels = WhLabels; ids = WhIds; return true;
                case PropertyFieldKind.Rectangle:
                    count = 4; isInt = true; labels = RectangleLabels; ids = RectangleIds; return true;
                default:
                    count = 0; isInt = false; labels = Array.Empty<string>(); ids = Array.Empty<string>(); return false;
            }
        }

        /// <summary>把当前值读进中性分量缓冲；XNA / System.Numerics 两种向量输入都接受，null 按零值。</summary>
        private static void ReadComponents(PropertyFieldKind kind, object? value, float[] floats, int[] ints)
        {
            switch (kind)
            {
                case PropertyFieldKind.Vector2:
                    if (value is NVector2 n2)
                    {
                        floats[0] = n2.X;
                        floats[1] = n2.Y;
                    }
                    else if (value is XnaVector2 x2)
                    {
                        NVector2 n = PropertyValueConverter.XnaVector2ToNumerics(x2);
                        floats[0] = n.X;
                        floats[1] = n.Y;
                    }
                    break;
                case PropertyFieldKind.Vector3:
                    if (value is NVector3 n3)
                    {
                        floats[0] = n3.X;
                        floats[1] = n3.Y;
                        floats[2] = n3.Z;
                    }
                    else if (value is XnaVector3 x3)
                    {
                        NVector3 n = PropertyValueConverter.XnaVector3ToNumerics(x3);
                        floats[0] = n.X;
                        floats[1] = n.Y;
                        floats[2] = n.Z;
                    }
                    break;
                case PropertyFieldKind.Vector4:
                    if (value is NVector4 n4)
                    {
                        floats[0] = n4.X;
                        floats[1] = n4.Y;
                        floats[2] = n4.Z;
                        floats[3] = n4.W;
                    }
                    else if (value is XnaVector4 x4)
                    {
                        NVector4 n = PropertyValueConverter.XnaVector4ToNumerics(x4);
                        floats[0] = n.X;
                        floats[1] = n.Y;
                        floats[2] = n.Z;
                        floats[3] = n.W;
                    }
                    break;
                case PropertyFieldKind.Size2:
                    if (value is Size2 size2)
                    {
                        (int width, int height) = PropertyValueConverter.Size2ToComponents(size2);
                        ints[0] = width;
                        ints[1] = height;
                    }
                    break;
                case PropertyFieldKind.Size2F:
                    if (value is Size2F size2F)
                    {
                        (float width, float height) = PropertyValueConverter.Size2FToComponents(size2F);
                        floats[0] = width;
                        floats[1] = height;
                    }
                    break;
                case PropertyFieldKind.Rectangle:
                    if (value is RectangleFCore rectangleF)
                    {
                        floats[0] = rectangleF.X;
                        floats[1] = rectangleF.Y;
                        floats[2] = rectangleF.Width;
                        floats[3] = rectangleF.Height;
                    }
                    else if (value is XnaRectangle rectangle)
                    {
                        (int x, int y, int width, int height) = PropertyValueConverter.RectangleToComponents(rectangle);
                        ints[0] = x;
                        ints[1] = y;
                        ints[2] = width;
                        ints[3] = height;
                    }
                    break;
            }
        }

        /// <summary>按 Descriptor.ValueType 装回目标结构体：XNA 或 System.Numerics 向量 / Core Size2/Size2F / XNA Rectangle。</summary>
        private static object BuildValue(PropertyFieldDescriptor descriptor, float[] floats, int[] ints)
        {
            switch (descriptor.Kind)
            {
                case PropertyFieldKind.Vector2:
                    if (descriptor.ValueType == typeof(NVector2))
                        return new NVector2(floats[0], floats[1]);
                    return PropertyValueConverter.NumericsToXnaVector2(new NVector2(floats[0], floats[1]));
                case PropertyFieldKind.Vector3:
                    if (descriptor.ValueType == typeof(NVector3))
                        return new NVector3(floats[0], floats[1], floats[2]);
                    return PropertyValueConverter.NumericsToXnaVector3(new NVector3(floats[0], floats[1], floats[2]));
                case PropertyFieldKind.Vector4:
                    if (descriptor.ValueType == typeof(NVector4))
                        return new NVector4(floats[0], floats[1], floats[2], floats[3]);
                    return PropertyValueConverter.NumericsToXnaVector4(new NVector4(floats[0], floats[1], floats[2], floats[3]));
                case PropertyFieldKind.Size2:
                    return PropertyValueConverter.Size2FromComponents(ints[0], ints[1]);
                case PropertyFieldKind.Size2F:
                    return PropertyValueConverter.Size2FFromComponents(floats[0], floats[1]);
                case PropertyFieldKind.Rectangle:
                    if (descriptor.ValueType == typeof(RectangleFCore))
                        return new RectangleFCore(floats[0], floats[1], floats[2], floats[3]);
                    return PropertyValueConverter.RectangleFromComponents(ints[0], ints[1], ints[2], ints[3]);
                default:
                    throw new ArgumentOutOfRangeException(nameof(descriptor.Kind), descriptor.Kind, "unsupported vector kind");
            }
        }
    }
}
