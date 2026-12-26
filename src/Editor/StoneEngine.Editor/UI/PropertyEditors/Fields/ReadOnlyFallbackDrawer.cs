using ImGuiNET;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 兜底 Drawer：只用于「不支持编辑的非只读类型」，沿用 Inspector / EngineSettings 旧文案
    /// <c>（不支持编辑的类型：TypeName）</c>。只读值由 Host/RowChrome 走 IPropertyEditorServices.FormatReadOnly，
    /// 不会进入这里；本 Drawer 不写值、不产生手势，始终返回 <see cref="PropertyFieldResult.Unchanged"/>。
    /// </summary>
    public sealed class ReadOnlyFallbackDrawer : IPropertyFieldDrawer
    {
        public string Key => "builtin.fallback";

        public bool CanDraw(PropertyFieldDescriptor descriptor) => true;

        public PropertyFieldResult Draw(in PropertyFieldContext context)
        {
            PropertyFieldDescriptor descriptor = context.Descriptor;

            // 只读文本由 RowChrome 负责格式化；直接调用时也不擅自编辑只读值。
            if (descriptor.IsReadOnly) return PropertyFieldResult.Unchanged;

            string typeName = descriptor.ValueType?.Name ?? "Unknown";
            ImGuiNET.ImGui.TextDisabled($"（不支持编辑的类型：{typeName}）");
            return PropertyFieldResult.Unchanged;
        }
    }
}
