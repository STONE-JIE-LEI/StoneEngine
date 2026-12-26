using System;
using System.Collections.Generic;
using ImGuiNET;
using StoneEngine.Core;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 普通枚举单选 Combo（builtin.enum）：逐字保留旧 InspectorPanel.DrawEnumEditor 行为——
    /// Enum.GetNames、null/未定义值回退第一项、Enum.Parse 写回。
    /// 注意：EngineSettings 旧行为对 [Flags] 枚举也用单选 Combo（Kind=Enum），所以这里不按 Flags 类型拒绝。
    /// </summary>
    public sealed class EnumField : IPropertyFieldDrawer
    {
        public EnumField()
        {
            Key = "builtin.enum";
        }

        public string Key { get; }

        public bool CanDraw(PropertyFieldDescriptor descriptor)
            => descriptor != null && descriptor.Kind == PropertyFieldKind.Enum;

        public PropertyFieldResult Draw(in PropertyFieldContext context)
        {
            Type? enumType = ResolveEnumType(context.Descriptor);
            if (enumType == null) return PropertyFieldResult.Unchanged;
            string[] names = Enum.GetNames(enumType);
            if (names.Length == 0) return PropertyFieldResult.Unchanged;

            object? current = context.Value;
            // 旧实现直接 Enum.GetName(t, current)；这里对类型不符的值做防御（回退首项，不抛异常）。
            string? currentName = current != null && enumType.IsInstanceOfType(current)
                ? Enum.GetName(enumType, current)
                : null;
            int selected = currentName != null ? Array.IndexOf(names, currentName) : 0;
            if (selected < 0) selected = 0;

            if (!ImGuiNET.ImGui.Combo("##v", ref selected, names, names.Length))
                return PropertyFieldResult.Unchanged;

            return PropertyFieldResult.Commit(Enum.Parse(enumType, names[selected]));
        }

        /// <summary>EnumType 优先；否则从 ValueType 取（支持 Nullable&lt;TEnum&gt;）。非枚举返回 null。</summary>
        internal static Type? ResolveEnumType(PropertyFieldDescriptor descriptor)
        {
            Type? type = descriptor.EnumType
                         ?? Nullable.GetUnderlyingType(descriptor.ValueType)
                         ?? descriptor.ValueType;
            return type != null && type.IsEnum ? type : null;
        }
    }

    /// <summary>
    /// [Flags] 枚举多选编辑器（builtin.flags）：提升 InspectorPanel.DrawFlagsEnumEditor 的已验证实现。
    /// <para>
    /// 弹窗用 BeginCombo 手动循环（非 Combo() 封装），勾选一项后不自动关闭，可连续切换多位；
    /// 顶部「全选/清空」、可选自定义预设（覆盖语义）与逐位 Checkbox（ScenePropertyFlags.ToggleFlag）
    /// 点击后立即 Commit（同旧 Inspector 每次修改立即写回）。BeginCombo 返回 false 时不得 EndCombo，
    /// 展开后由 try/finally 保证 EndCombo 配对。
    /// </para>
    /// </summary>
    public sealed class FlagsEnumField : IPropertyFieldDrawer
    {
        public FlagsEnumField()
        {
            Key = "builtin.flags";
        }

        public string Key { get; }

        public bool CanDraw(PropertyFieldDescriptor descriptor)
        {
            if (descriptor == null) return false;
            if (descriptor.Kind == PropertyFieldKind.Flags) return true;
            // 兼容直接按类型判断的调用方：Kind=Enum 但底层类型确实是 [Flags] 时也声明可画。
            return ScenePropertyFlags.IsFlagsEnum(EnumField.ResolveEnumType(descriptor));
        }

        public PropertyFieldResult Draw(in PropertyFieldContext context)
        {
            PropertyFieldDescriptor descriptor = context.Descriptor;
            Type? enumType = EnumField.ResolveEnumType(descriptor);
            if (enumType == null) return PropertyFieldResult.Unchanged;

            IReadOnlyList<ScenePropertyFlags.FlagOption> options = ScenePropertyFlags.EnumerateFlags(enumType);
            if (options.Count == 0) return PropertyFieldResult.Unchanged;

            object? current = context.Value;
            object? edited = current;

            // BeginCombo 返回 false 表示未展开 —— 按 ImGui 约定不得调用 EndCombo。
            if (!ImGuiNET.ImGui.BeginCombo("##v", ScenePropertyFlags.DescribeFlags(current, enumType)))
                return PropertyFieldResult.Unchanged;

            try
            {
                if (ImGuiNET.ImGui.SmallButton("全选##v~all"))
                    edited = ScenePropertyFlags.AllFlags(enumType);
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.SmallButton("清空##v~none"))
                    edited = ScenePropertyFlags.ZeroFlags(enumType);
                ImGuiNET.ImGui.Separator();

                // 自定义命名预设（来自工程「自定义枚举」）：点击 = 设为该组合（覆盖语义），与逐位切换分开。
                List<FlagPresetItem> presets = ResolvePresets(in context, enumType);
                if (presets.Count > 0)
                {
                    ImGuiNET.ImGui.TextDisabled("预设");
                    ulong editedBits = ScenePropertyFlags.ToBits(edited, enumType);
                    for (int i = 0; i < presets.Count; i++)
                    {
                        FlagPresetItem preset = presets[i];
                        ulong presetBits = ScenePropertyFlags.ToBits(preset.Value, enumType);
                        // 精确相等才高亮：应用是覆盖语义，“包含”不代表当前值就是这个预设。
                        bool active = editedBits == presetBits;
                        if (ImGuiNET.ImGui.Selectable($"{preset.Name}##v~p{i}", active))
                            // 统一按位掩码重建目标枚举类型：即使服务传入的是数字/其它装箱值，写回的也是正确枚举实例。
                            edited = ScenePropertyFlags.FromBits(presetBits, enumType);
                        string? tooltip = preset.Tooltip;
                        if (!string.IsNullOrEmpty(tooltip) && ImGuiNET.ImGui.IsItemHovered())
                            ImGuiNET.ImGui.SetTooltip(tooltip);
                        if (active) ImGuiNET.ImGui.SetItemDefaultFocus();
                    }
                    ImGuiNET.ImGui.Separator();
                    ImGuiNET.ImGui.TextDisabled("位");
                }

                foreach (ScenePropertyFlags.FlagOption option in options)
                {
                    bool on = ScenePropertyFlags.HasFlag(edited, enumType, option);
                    // 选项 ID 在字段 PushID 内唯一：label 已隔离字段，再拼选项名/预设下标。
                    if (ImGuiNET.ImGui.Checkbox($"{option.Name}##v~{option.Name}", ref on))
                        edited = ScenePropertyFlags.ToggleFlag(edited, enumType, option);
                }
            }
            finally
            {
                ImGuiNET.ImGui.EndCombo();
            }

            // 与旧实现一致：最终位组合没变就不产生值（点开又关 / 点已选项不写撤销）。
            if (object.Equals(edited, current)) return PropertyFieldResult.Unchanged;
            return PropertyFieldResult.Commit(edited);
        }

        /// <summary>
        /// 预设来源：优先宿主注入的 <see cref="IPropertyEditorServices.GetFlagPresets"/>（可带 Tooltip）；
        /// 最小服务实现返回空时回退到 Core 的工程自定义预设，与旧 Inspector 同源。
        /// </summary>
        private static List<FlagPresetItem> ResolvePresets(in PropertyFieldContext context, Type enumType)
        {
            IReadOnlyList<FlagPresetItem>? provided = context.Services?.GetFlagPresets(context.Descriptor);
            if (provided != null && provided.Count > 0)
                return new List<FlagPresetItem>(provided);

            IReadOnlyList<ScenePropertyFlags.CustomOption> custom = ScenePropertyFlags.GetCustomOptions(enumType);
            var presets = new List<FlagPresetItem>(custom.Count);
            foreach (ScenePropertyFlags.CustomOption option in custom)
                presets.Add(new FlagPresetItem(option.Name, ScenePropertyFlags.ApplyCustomOption(enumType, option)));
            return presets;
        }
    }
}
