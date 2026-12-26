using System.Globalization;
using ImGuiNET;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 数值字段（builtin.int / builtin.long / builtin.float / builtin.double）。
    /// 按 Descriptor + Options 复刻各面板旧的步进/范围/格式：
    /// float 默认 DragFloat；double 保持双精度 InputDouble（ImGui 没有 SliderDouble）；
    /// int 的范围先经 <see cref="PropertyValueConverter.ToIntBound"/> 防溢出；long 用 InputText 草稿。
    /// 连续控件本帧有值变化 → Preview；控件由激活转失活（松手）→ 独立 GestureEnded，
    /// 因为 ImGui 的 Drag/Input/Slider 在松手帧通常返回 false。
    /// </summary>
    public sealed class NumericField : IPropertyFieldDrawer
    {
        private const string Id = "##v";
        private const string ActiveSlot = "numeric.active";
        private const string LongBufferSlot = "numeric.long";
        private const string LongActiveSlot = LongBufferSlot + ".active";

        public NumericField(string key = "builtin.numeric")
        {
            Key = key;
        }

        public string Key { get; }

        public bool CanDraw(PropertyFieldDescriptor descriptor)
            => descriptor != null
               && descriptor.Kind is PropertyFieldKind.Int or PropertyFieldKind.Long
                   or PropertyFieldKind.Float or PropertyFieldKind.Double;

        public PropertyFieldResult Draw(in PropertyFieldContext context)
        {
            PropertyFieldOptions options = context.Options ?? new PropertyFieldOptions();
            return context.Descriptor.Kind switch
            {
                PropertyFieldKind.Int => DrawInt(in context, options),
                PropertyFieldKind.Long => DrawLong(in context),
                PropertyFieldKind.Float => DrawFloat(in context, options),
                PropertyFieldKind.Double => DrawDouble(in context, options),
                _ => PropertyFieldResult.Unchanged,
            };
        }

        // ---------------- 浮点 ----------------

        private static PropertyFieldResult DrawFloat(in PropertyFieldContext context, PropertyFieldOptions options)
        {
            PropertyFieldDescriptor descriptor = context.Descriptor;
            float value = context.Value is float current ? current : 0f;
            float step = (float)ResolveFloatStep(descriptor, options);
            string format = options.FormatOverride ?? descriptor.Format ?? "%.3f";
            float min = (float)descriptor.Min;
            float max = (float)descriptor.Max;

            bool changed;
            switch (options.NumericMode)
            {
                case NumericFieldMode.Input:
                    // 旧面板的 InputFloat 调用均传 step/fast = 0（不显示 ± 步进按钮），保持同一外观。
                    changed = ImGuiNET.ImGui.InputFloat(Id, ref value, 0f, 0f, format);
                    break;
                case NumericFieldMode.Slider:
                    changed = ImGuiNET.ImGui.SliderFloat(Id, ref value, min, max, format);
                    break;
                case NumericFieldMode.Drag:
                default:
                    changed = ImGuiNET.ImGui.DragFloat(Id, ref value, step, min, max, format);
                    break;
            }

            bool ended = TrackGesture(in context, ActiveSlot);
            return changed
                ? new PropertyFieldResult(value, true, FieldEditPhase.Preview, ended)
                : ended ? PropertyFieldResult.EndGesture() : PropertyFieldResult.Unchanged;
        }

        /// <summary>float 步进：显式覆盖优先；否则 Step &gt; 0 用 Step，再否则 FallbackStep，最后旧 Inspector 的 0.1。</summary>
        private static double ResolveFloatStep(PropertyFieldDescriptor descriptor, PropertyFieldOptions options)
        {
            if (options.NumericStepOverride.HasValue) return options.NumericStepOverride.Value;
            if (descriptor.Step > 0) return descriptor.Step;
            return options.FallbackStep ?? 0.1;
        }

        // ---------------- 双精度 ----------------

        private static PropertyFieldResult DrawDouble(in PropertyFieldContext context, PropertyFieldOptions options)
        {
            PropertyFieldDescriptor descriptor = context.Descriptor;
            double value = context.Value is double current ? current : 0d;
            double step = ResolveDoubleStep(descriptor, options);
            string format = options.FormatOverride ?? descriptor.Format ?? "%.6f";

            // ImGui 没有 SliderDouble：double 在 Drag/Input/Slider 三档都走 InputDouble，
            // 与旧 Inspector（InputDouble + step + "%.6f"）及 EngineSettings 的行为一致，避免降精度成 float。
            bool changed = ImGuiNET.ImGui.InputDouble(Id, ref value, step, 0d, format);

            bool ended = TrackGesture(in context, ActiveSlot);
            return changed
                ? new PropertyFieldResult(value, true, FieldEditPhase.Preview, ended)
                : ended ? PropertyFieldResult.EndGesture() : PropertyFieldResult.Unchanged;
        }

        /// <summary>double 步进：显式覆盖优先；否则 Step &gt; 0 用 Step，再否则 FallbackStep，最后旧 Inspector 的 0.01。</summary>
        private static double ResolveDoubleStep(PropertyFieldDescriptor descriptor, PropertyFieldOptions options)
        {
            if (options.NumericStepOverride.HasValue) return options.NumericStepOverride.Value;
            if (descriptor.Step > 0) return descriptor.Step;
            return options.FallbackStep ?? 0.01;
        }

        // ---------------- 整数 ----------------

        private static PropertyFieldResult DrawInt(in PropertyFieldContext context, PropertyFieldOptions options)
        {
            PropertyFieldDescriptor descriptor = context.Descriptor;
            int value = context.Value is int current ? current : 0;
            int lo = PropertyValueConverter.ToIntBound(descriptor.Min, int.MinValue);
            int hi = PropertyValueConverter.ToIntBound(descriptor.Max, int.MaxValue);
            float step = ResolveIntStep(descriptor, options);

            bool changed;
            switch (options.NumericMode)
            {
                case NumericFieldMode.Input:
                    changed = ImGuiNET.ImGui.InputInt(Id, ref value, 0, 0);
                    break;
                case NumericFieldMode.Slider:
                    changed = ImGuiNET.ImGui.SliderInt(Id, ref value, lo, hi);
                    break;
                case NumericFieldMode.Drag:
                default:
                    // 旧 Inspector：Step 仅在 (0, 1024) 内才作为拖拽速度，否则回退 1（含默认 double.MaxValue 溢出防护）。
                    changed = ImGuiNET.ImGui.DragInt(Id, ref value, step, lo, hi);
                    break;
            }

            bool ended = TrackGesture(in context, ActiveSlot);
            return changed
                ? new PropertyFieldResult(value, true, FieldEditPhase.Preview, ended)
                : ended ? PropertyFieldResult.EndGesture() : PropertyFieldResult.Unchanged;
        }

        private static float ResolveIntStep(PropertyFieldDescriptor descriptor, PropertyFieldOptions options)
        {
            if (options.NumericStepOverride.HasValue)
            {
                double overridden = options.NumericStepOverride.Value;
                return overridden > 0 && overridden < 1024 ? (float)overridden : 1f;
            }
            return descriptor.Step > 0 && descriptor.Step < 1024 ? (float)descriptor.Step : 1f;
        }

        // ---------------- long（无 ref long 的 ImGui 重载） ----------------

        private static PropertyFieldResult DrawLong(in PropertyFieldContext context)
        {
            long current = context.Value is long currentLong ? currentLong : 0L;
            string currentText = current.ToString(CultureInfo.InvariantCulture);
            IFieldTransientState state = context.State ?? new FieldTransientState();
            var buffer = new FieldTextBuffer(state, LongBufferSlot);
            string draft = buffer.Get(currentText);

            // 旧 Inspector：InputText(..., 24)，只有 long.TryParse 成功才写回；
            // 草稿由 FieldTextBuffer 持有，允许 "-" / 多位数等中间态，不被模型值每帧回填。
            bool changed = ImGuiNET.ImGui.InputText(Id, ref draft, 24u);
            bool activeNow = ImGuiNET.ImGui.IsItemActive();
            bool ended = FieldGestureState.Update(state, LongActiveSlot, activeNow);

            bool parsed = PropertyValueConverter.TryParseLong(draft, out long parsedValue);
            if (changed) buffer.Set(draft);

            if (changed && parsed)
                return new PropertyFieldResult(parsedValue, true, FieldEditPhase.Preview, ended);

            if (ended)
            {
                // 失焦时仍非法：草稿回到模型值，避免下一帧重新进入编辑时显示旧输入。
                if (!parsed) buffer.Reset(currentText);
                return PropertyFieldResult.EndGesture();
            }

            return PropertyFieldResult.Unchanged;
        }

        // ---------------- 手势聚合 ----------------

        /// <summary>在控件绘制后立即调用：读取 IsItemActive，沿用 FieldGestureState 的“上帧激活→本帧失活”判定。</summary>
        private static bool TrackGesture(in PropertyFieldContext context, string slot)
        {
            IFieldTransientState state = context.State ?? new FieldTransientState();
            return FieldGestureState.Update(state, slot, ImGuiNET.ImGui.IsItemActive());
        }
    }
}
