using System.Numerics;
using ImGuiNET;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 文本字段（builtin.text / builtin.multiline）：单行 InputText / 带 Hint 的 InputTextWithHint /
    /// 多行 InputTextMultiline。文本始终合法，键入即 Preview（旧 InputText 实时写模型）；
    /// 失焦由 FieldGestureState 独立产出 GestureEnded，避免只靠控件返回 true 而漏掉结束帧。
    /// </summary>
    public sealed class TextField : IPropertyFieldDrawer
    {
        private const string Id = "##v";
        private const string BufferSlot = "text.buffer";
        private const string ActiveSlot = BufferSlot + ".active";

        public TextField(string key = "builtin.text")
        {
            Key = key;
        }

        public string Key { get; }

        public bool CanDraw(PropertyFieldDescriptor descriptor)
            => descriptor != null
               && descriptor.Kind is PropertyFieldKind.String or PropertyFieldKind.MultilineText;

        public PropertyFieldResult Draw(in PropertyFieldContext context)
        {
            PropertyFieldDescriptor descriptor = context.Descriptor;
            PropertyFieldOptions options = context.Options ?? new PropertyFieldOptions();
            IFieldTransientState state = context.State ?? new FieldTransientState();

            string current = context.Value as string ?? string.Empty;
            int maxLength = options.MaxLengthOverride > 0 ? options.MaxLengthOverride : descriptor.MaxLength;
            if (maxLength < 1) maxLength = 1;
            uint capacity = (uint)maxLength;

            // 草稿槽：编辑过程中保留用户输入（含中间态），失焦且外部值变化时由 FieldTextBuffer 丢弃旧草稿。
            var buffer = new FieldTextBuffer(state, BufferSlot);
            string draft = buffer.Get(current);

            bool changed;
            if (descriptor.Kind == PropertyFieldKind.MultilineText)
            {
                changed = ImGuiNET.ImGui.InputTextMultiline(
                    Id,
                    ref draft,
                    capacity,
                    new Vector2(-1f, options.MultilineHeight),
                    options.InputTextFlags);
            }
            else
            {
                string hint = descriptor.Hint ?? string.Empty;
                changed = hint.Length > 0
                    ? ImGuiNET.ImGui.InputTextWithHint(Id, hint, ref draft, capacity, options.InputTextFlags)
                    : ImGuiNET.ImGui.InputText(Id, ref draft, capacity, options.InputTextFlags);
            }

            bool activeNow = ImGuiNET.ImGui.IsItemActive();
            bool ended = FieldGestureState.Update(state, ActiveSlot, activeNow);
            if (changed) buffer.Set(draft);

            if (changed)
                return new PropertyFieldResult(draft, true, FieldEditPhase.Preview, ended);
            if (ended)
                return PropertyFieldResult.EndGesture();
            return PropertyFieldResult.Unchanged;
        }
    }
}
