using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 组合实例的**单条覆盖补丁**（<c>.gui</c> 节点 <c>overrides[]</c> 的元素）。
    /// <para>
    /// ★ 为什么不用 <see cref="GuiNodeData"/> 承载补丁：它的字段都是非空 <c>int/bool</c>，
    /// 无法区分「没写」与「写成默认值」（例如把宽度改成 0 与不写宽度），且
    /// <c>GuiTreeSerializer.Normalize</c> 会清掉空串键 ⇒ 「把文本清空」表达不出来。
    /// 这里全部用可空类型 = 只表达「这一项被覆盖了」。
    /// </para>
    /// <para>
    /// 路径 <see cref="Target"/> 相对**模板根的子级**（<c>Header/Title</c>），
    /// 特殊值 <c>.</c> = 模板根自己。匹配发生在烘焙之前（名字还没加 <c>实例名/</c> 前缀）。
    /// </para>
    /// </summary>
    public sealed class GuiNodeOverride
    {
        /// <summary>覆盖目标（模板内相对名字路径，<c>/</c> 分隔；<c>.</c> = 模板根）。</summary>
        public string Target { get; set; } = string.Empty;

        /// <summary>删除该控件（<c>true</c> 时其余字段忽略；模板根不可删）。</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
        public bool? Removed { get; set; }

        /// <summary>覆盖左上角 X（模板设计像素，随实例缩放）。</summary>
        public int? X { get; set; }

        /// <summary>覆盖左上角 Y。</summary>
        public int? Y { get; set; }

        /// <summary>覆盖宽。</summary>
        public int? Width { get; set; }

        /// <summary>覆盖高。</summary>
        public int? Height { get; set; }

        /// <summary>覆盖可见性。</summary>
        public bool? Visible { get; set; }

        /// <summary>覆盖启用状态。</summary>
        public bool? Enabled { get; set; }

        /// <summary>覆盖输入穿透。</summary>
        public bool? InputTransparent { get; set; }

        /// <summary>覆盖字号（0 = 回到「继承父容器」）。</summary>
        public float? FontSize { get; set; }

        /// <summary>覆盖文本（空串 = 清空文本，与「未覆盖」不同）。</summary>
        public string? Text { get; set; }

        /// <summary>覆盖悬停提示（空串 = 清除提示）。</summary>
        public string? ToolTip { get; set; }

        /// <summary>覆盖背景色（空串 = 回到控件/主题默认）。</summary>
        public string? BackgroundColor { get; set; }

        /// <summary>覆盖锚点（空串 = 清除锚点）。</summary>
        public string? Anchor { get; set; }

        /// <summary>覆盖控件字体资产名（空串 = 回到继承）。</summary>
        public string? Font { get; set; }

        /// <summary>
        /// 类型专属属性补丁（键 = <see cref="GuiPropertyDef.Key"/>）。
        /// ★ 与其它地方的约定相反：**空串值 = 删除该键**（回退模板默认），因为「清空」在这里是有效意图。
        /// </summary>
        public Dictionary<string, string>? Properties { get; set; }

        /// <summary>
        /// 事件补丁（事件键 → 方法名）。补丁打在**模板克隆**上，所以：
        /// 非空值 = 换方法；**空串值 = 解绑**（删键即模板绑定消失）；键缺席 = 跟随模板。
        /// </summary>
        public Dictionary<string, string>? Events { get; set; }

        /// <summary>是否没有任何有效内容（全 null/空表）——归一化时丢弃，避免资产里留空壳。</summary>
        [JsonIgnore]
        public bool IsEmpty
            => Removed == null && X == null && Y == null && Width == null && Height == null
               && Visible == null && Enabled == null && InputTransparent == null && FontSize == null
               && Text == null && ToolTip == null && BackgroundColor == null && Anchor == null
               && Font == null
               && (Properties == null || Properties.Count == 0)
               && (Events == null || Events.Count == 0);

        /// <summary>深拷贝（实例克隆/撤销快照用，避免共享补丁字典）。</summary>
        public GuiNodeOverride Clone() => new()
        {
            Target = Target,
            Removed = Removed,
            X = X,
            Y = Y,
            Width = Width,
            Height = Height,
            Visible = Visible,
            Enabled = Enabled,
            InputTransparent = InputTransparent,
            FontSize = FontSize,
            Text = Text,
            ToolTip = ToolTip,
            BackgroundColor = BackgroundColor,
            Anchor = Anchor,
            Font = Font,
            Properties = Properties == null
                ? null
                : new Dictionary<string, string>(Properties, StringComparer.OrdinalIgnoreCase),
            Events = Events == null
                ? null
                : new Dictionary<string, string>(Events, StringComparer.Ordinal),
        };

        /// <inheritdoc/>
        public override string ToString()
            => Removed == true ? Target + "（删除）" : Target;
    }
}
