using System;
using System.Collections.Generic;
using System.Numerics;
using ImGuiNET;
using StoneEngine.Core;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>通用属性字段的语义种类；具体控件由 <see cref="PropertyDrawerRegistry"/> 按此分发。</summary>
    public enum PropertyFieldKind
    {
        Bool,
        Int,
        Long,
        Float,
        Double,
        String,
        MultilineText,
        Enum,
        Flags,
        Choice,
        Asset,
        Color,
        Vector2,
        Vector3,
        Vector4,
        Size2,
        Size2F,
        Rectangle,
        Sequence,
        Nested,
        ReadOnlyText,
        Custom,
    }

    /// <summary>一帧内字段交互的阶段；连续型控件松手帧通常为 <see cref="None"/> + GestureEnded。</summary>
    public enum FieldEditPhase
    {
        None,
        Preview,
        Commit,
        Cancel,
    }

    /// <summary>值何时进入目标模型与撤销栈。绑定决定策略，Host/Coordinator 只按策略执行。</summary>
    public enum FieldCommitPolicy
    {
        /// <summary>每次值变化立即提交（场景 SetProperty 现状）。</summary>
        ExecuteImmediate,

        /// <summary>连续编辑只预览，手势结束补一条撤销（GUI TrackEdit / Canvas 手势）。</summary>
        PreviewThenPush,

        /// <summary>只预览/写草稿并通知刷新，不产生撤销（EngineSettings / Theme / Anim）。</summary>
        DraftOnly,
    }

    public enum NumericFieldMode
    {
        Drag,
        Input,
        Slider,
    }

    public enum VectorRowLayout
    {
        /// <summary>Inspector 现状：X/Y/... 标签在左、控件占满余下行宽。</summary>
        StackedComponents,

        /// <summary>半宽两列成对排布。</summary>
        HalfRowPairs,

        /// <summary>单个 DragFloat2/3/4 控件（材质参数、引擎设置等）。</summary>
        NativeDragN,

        /// <summary>EngineSettings 的 Rectangle 旧样式：无可见分量标签、逐行整宽。</summary>
        BareStackedComponents,

        /// <summary>Canvas 检查器旧样式：每个分量「Tag  X」灰标签在上、控件下一行整宽。</summary>
        LabeledAboveComponents,

        /// <summary>
        /// 紧凑行内：各分量并排一行（如 X[ ] Y[ ] Z[ ] / X[ ] Y[ ] W[ ] H[ ]），
        /// 标签后紧跟等宽控件；只有一个分量时标签 + 控件铺满整行。
        /// </summary>
        InlineComponents,
    }

    public enum ColorRowLayout
    {
        /// <summary>直接 ColorEdit4（Inspector / EngineSettings）。</summary>
        DirectColorEdit,

        /// <summary>色块弹窗 + 透明预设 + Hex + 复位（GUI / Overrides / Theme）。</summary>
        SwatchPopupRow,

        /// <summary>
        /// GUI schema Color 旧样式：使用默认 Checkbox + 默认态只读色块 / 覆盖态 ColorEdit4 + 透明预设。
        /// 值类型 String（空=默认，#RRGGBB/#RRGGBBAA）；ResetValue=生效的默认色，HexFormatter=存入格式。
        /// </summary>
        SchemaDefaultFallback,
    }

    /// <summary>行外观档；只吸收各面板既有视觉差异，不改变字段语义。</summary>
    public enum FieldRowStyle
    {
        /// <summary>Inspector：近白标签在上、可选 (?) 提示、控件用 ImGui 当前宽度。</summary>
        InspectorStacked,

        /// <summary>EngineSettings：普通标签在上、全宽控件（SetNextItemWidth(-1)）。</summary>
        EngineSettingsRow,

        /// <summary>GUI/Overrides/Particle/Canvas：灰标签在上、全宽控件、可选「是/否」后缀。</summary>
        MutedStacked,

        /// <summary>只画值单元格；外层表格推进行/列。</summary>
        TableRowValueOnly,

        /// <summary>对话框内的固定标签列（由调用方/外层设置列宽）。</summary>
        DialogInline,

        /// <summary>DialogInline 的旧名；与 DialogInline 等价。</summary>
        InlineFixedLabel,
    }

    /// <summary>字符串候选（Choice）。写回的是 <see cref="Value"/>，显示的是 <see cref="Label"/>。</summary>
    public sealed record PropertyChoice(
        string Value,
        string Label,
        string? Group = null,
        string? Tooltip = null);

    /// <summary>资产/脚本方法下拉候选；<see cref="StoredValue"/> 是写回属性的持久化键。</summary>
    public sealed record AssetCandidateItem(
        string StoredValue,
        string DisplayLabel,
        string? Tooltip = null,
        bool IsCurrentMissing = false,
        nint ThumbnailHandle = 0);

    /// <summary>Flags 的自定义命名预设（来自工程的自定义枚举）。</summary>
    public sealed record FlagPresetItem(
        string Name,
        object? Value,
        string? Tooltip = null);

    /// <summary>
    /// 字段语义元数据（与控件长什么样无关）。由 Binding 根据模型元数据构造。
    /// <see cref="ValueType"/> 是交给 Drawer 的值类型；Color 可统一用 Vector4 由 Binding 转换。
    /// </summary>
    public sealed record PropertyFieldDescriptor
    {
        public required string Key { get; init; }
        public required string Label { get; init; }
        public required Type ValueType { get; init; }
        public required PropertyFieldKind Kind { get; init; }

        /// <summary>原类型为 Nullable&lt;T&gt; 时为 T；否则 null。</summary>
        public Type? NullableUnderlyingType { get; init; }

        public double Min { get; init; } = double.MinValue;
        public double Max { get; init; } = double.MaxValue;
        public double Step { get; init; }
        public string? Format { get; init; }
        public int MaxLength { get; init; } = 512;
        public string? Hint { get; init; }
        public string? HoverTip { get; init; }
        public string? Category { get; init; }
        public int Order { get; init; }

        public bool IsReadOnly { get; init; }
        public bool IsEnabled { get; init; } = true;
        public bool IsNullable { get; init; }

        public ScenePropertyAssetType AssetType { get; init; } = ScenePropertyAssetType.None;
        public string? AssetKindFilter { get; init; }
        public string? CallbackCandidateKind { get; init; }
        public string? HostComponentTypeKey { get; init; }

        /// <summary>解析后的宿主 CLR 类型（组件或节点类型）；RenderLayer 过滤与嵌套子字段复用。</summary>
        public Type? HostComponentType { get; init; }

        public IReadOnlyList<PropertyChoice>? Choices { get; init; }
        public Type? EnumType { get; init; }
        public string? CustomDrawerKey { get; init; }
    }

    /// <summary>
    /// 视觉与交互排布选项。默认值服务于 InspectorStacked；其它面板只需覆盖有差异的项。
    /// 这里出现的 ImGui flags/宽度/格式都对应某个旧面板的真实调用，迁移时逐项传入。
    /// </summary>
    public sealed record PropertyFieldOptions
    {
        public FieldRowStyle RowStyle { get; init; } = FieldRowStyle.InspectorStacked;
        public VectorRowLayout VectorLayout { get; init; } = VectorRowLayout.StackedComponents;
        public NumericFieldMode NumericMode { get; init; } = NumericFieldMode.Drag;
        public ColorRowLayout ColorLayout { get; init; } = ColorRowLayout.DirectColorEdit;

        public bool ShowBoolYesNoSuffix { get; init; }
        public bool ShowClearButton { get; init; } = true;
        public bool ShowRevertOverrideButton { get; init; } = true;

        public ImGuiColorEditFlags ColorFlags { get; init; }
        public ImGuiInputTextFlags InputTextFlags { get; init; }

        /// <summary>非 null 时对主控件调用 SetNextItemWidth；null 时由 RowStyle 决定。</summary>
        public float? ExplicitControlWidth { get; init; }

        /// <summary>资产下拉是否带「（无）」。默认 true；TileMap 等必选资源由调用方设 false。</summary>
        public bool AllowEmptyAsset { get; init; } = true;

        public string? FormatOverride { get; init; }
        public bool SuppressRowSpacing { get; init; }

        /// <summary>Hex 显示口径：默认/“RGBA” = #RRGGBBAA；“ARGB” = 旧 EditorUiKit 口径 #AARRGGBB。</summary>
        public string? HexFormatHint { get; init; }

        /// <summary>描述符 Step &lt;= 0 时的后退步进（各面板旧默认值不同）。</summary>
        public double? FallbackStep { get; init; }

        /// <summary>直接覆盖非零 Step（个别旧面板忽略元数据 Step 的场合）。</summary>
        public double? NumericStepOverride { get; init; }

        /// <summary>向量分量的拖拽步进（Inspector 0.01、EngineSettings 0.1 等）。</summary>
        public double? VectorStepOverride { get; init; }
        public string? VectorFormatOverride { get; init; }

        /// <summary>HalfRowPairs 时按可用宽度均分两列（Script Vector2 旧样式）；false 时用固定 70f。</summary>
        public bool HalfRowFillWidth { get; init; }

        /// <summary>分量索引 → 锁定显示值（0=X, 1=Y, 2=Z, 3=W）；用于 Transform 的 2D Z 锁。</summary>
        public IReadOnlyDictionary<int, float>? LockedVectorComponents { get; init; }

        /// <summary>多行输入框高度；默认 96f（GUI 旧值）。</summary>
        public float MultilineHeight { get; init; } = 96f;

        /// <summary>覆盖文本缓冲区长度；0 = 用 Descriptor.MaxLength。</summary>
        public int MaxLengthOverride { get; init; }

        /// <summary>只读文本格式化器；null 时用 IPropertyEditorServices.FormatReadOnly。</summary>
        public Func<object?, Type, string>? ReadOnlyFormatter { get; init; }

        /// <summary>给 Vector 的隐式满宽（Inspector Old FieldLabel 使用 -1f；Stacked 普通字段不设宽度）。</summary>
        public bool FullWidthVectorComponents { get; init; } = true;

        /// <summary>逐分量可见标签覆盖（如 Canvas RectangleF 用 X/Y/宽/高）；null 用默认 X/Y/Z/W。</summary>
        public string[]? ComponentLabelsOverride { get; init; }

        /// <summary>逐分量数值范围覆盖（仅向量/矩形分量的 DragFloat/DragInt 使用；缺省 0,0 = 不夹取）。</summary>
        public IReadOnlyDictionary<int, (double Min, double Max)>? ComponentRanges { get; init; }

        /// <summary>色块行的「复位」目标值（XnaColor 或 Vector4）；仅 SwatchPopupRow 使用。</summary>
        public object? ResetValue { get; init; }

        /// <summary>DialogInline 的固定标签列宽（0 = 仅 SameLine，由控件用 ExplicitControlWidth）。</summary>
        public float LabelWidth { get; init; }

        /// <summary>自检/取证用：强制展开容器折叠头（产品默认 false，保持旧“默认收起”行为）。</summary>
        public bool ForceOpen { get; init; }

        /// <summary>Choice 当前值为空时的显示占位（默认「(未知)」；schema Enum 用 def.DefaultValue）。</summary>
        public string? EmptyChoiceLabel { get; init; }

        /// <summary>MutedStacked 标签后的额外灰字说明（如 GUI items 多行字段的提示）。</summary>
        public string? InlineHint { get; init; }

        /// <summary>
        /// Bool 行内复选标签（非空时抑制外层标签，Checkbox 自身显示该文案；
        /// 用于 Canvas「可见/填充/水平翻转/垂直翻转」等旧 Inline Checkbox 布局）。
        /// </summary>
        public string? InlineCheckboxLabel { get; init; }

        /// <summary>ColorField SwatchPopupRow 的 Hex 显示格式（空=EditorUiKit 旧 AARRGGBB；Theme 传 #RRGGBB/#AARRGGBB）。</summary>
        public Func<Microsoft.Xna.Framework.Color, string>? HexFormatter { get; init; }

        /// <summary>ColorField SwatchPopupRow 色块的悬停提示（空=「点击取色」；Theme 追加 field.Affects）。</summary>
        public string? SwatchTooltip { get; init; }

        /// <summary>Drawer 结束后对最后一个控件（如 Slider）挂的悬停提示（空=不挂）。</summary>
        public string? ControlTooltip { get; init; }
    }
}
