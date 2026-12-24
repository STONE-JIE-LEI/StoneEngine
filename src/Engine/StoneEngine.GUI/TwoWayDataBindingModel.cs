using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Serialization;

namespace StoneEngine.GUI
{
    /// <summary>双向数据源绑定的方向模式。</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum TwoWayBindingMode
    {
        /// <summary>单向：数据源 → 控件（默认，向后兼容）。</summary>
        OneWay = 0,

        /// <summary>双向：数据源 ↔ 控件。</summary>
        TwoWay = 1,

        /// <summary>单向回写：控件 → 数据源（只把用户操作写进源，源值变化不主动覆盖控件）。</summary>
        OneWayToSource = 2,
    }

    /// <summary>控件 → 数据源方向的触发时机。</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum TwoWayUpdateTrigger
    {
        /// <summary>默认：文本类在失焦/回车提交时回写，数值/勾选/选择类立即回写。</summary>
        Default = 0,

        /// <summary>每次属性变化立即回写（文本边打字边回写，半成品字符串解析失败自动拒写）。</summary>
        PropertyChanged = 1,

        /// <summary>仅失焦/回车提交时回写（所有类型通用）。</summary>
        LostFocus = 2,
    }

    /// <summary>双向数据源绑定的源类别。</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public enum TwoWaySourceKind
    {
        /// <summary>全局脚本（Script 派生、非 ScriptBehaviour）实例上的 [ScriptField] 字段。</summary>
        GlobalScriptField = 0,

        /// <summary>节点 ScriptComponent 对应脚本实例上的 [ScriptField] 字段（编辑态可回退读场景配置值）。</summary>
        NodeScriptField = 1,

        /// <summary>场景节点上组件的 [SceneProperty] 属性（须 CanWriteEffective 才能回写）。</summary>
        ComponentProperty = 2,

        /// <summary>通过 <see cref="TwoWayDataSources.Register"/> 注册的命名 C# 对象上的公共属性或字段。</summary>
        NamedObject = 3,
    }

    /// <summary>
    /// 一条「双向数据源绑定」配置（独立模块，与旧 <see cref="GuiBinding"/> 数据绑定互不依赖）。
    /// <para>存放在 <see cref="GuiNodeData.TwoWayBindings"/>（JSON 键 <c>twoWayBindings</c>），</para>
    /// <para>运行由 <see cref="TwoWayDataBindingEngine"/> 驱动；只存源定位与规则，值从不落盘。</para>
    /// </summary>
    public sealed class TwoWayDataBinding
    {
        /// <summary>目标控件属性键（由 <see cref="TwoWayTargetAdapters.KeyOf"/> / 目录定义，如 text / value / checked / selectedIndex）。</summary>
        public string Target { get; set; } = string.Empty;

        /// <summary>源类别。</summary>
        public TwoWaySourceKind SourceKind { get; set; } = TwoWaySourceKind.GlobalScriptField;

        /// <summary>
        /// 源主键：全局/节点脚本类型全名（如 <c>Game.GoL</c>）、组件类型全名、或命名数据源的注册名。
        /// </summary>
        public string SourceKey { get; set; } = string.Empty;

        /// <summary>
        /// 成员路径：首段为字段名或属性名（脚本源须为 [ScriptField] 字段，组件源须为 [SceneProperty] 属性），
        /// 可用 <c>.</c> 分隔子成员（如 <c>Position.X</c>）。
        /// </summary>
        public string Member { get; set; } = string.Empty;

        /// <summary>
        /// 目标节点路径（仅 NodeScriptField / ComponentProperty 使用）：
        /// 语法见 <see cref="TwoWayNodePath"/>；空串 = 相对挂载节点本身，<c>/</c> 开头 = 从最顶层节点起算。
        /// </summary>
        public string NodePath { get; set; } = string.Empty;

        /// <summary>绑定方向模式（默认 OneWay）。</summary>
        public TwoWayBindingMode Mode { get; set; } = TwoWayBindingMode.OneWay;

        /// <summary>反向回写触发时机（默认 Default）。</summary>
        public TwoWayUpdateTrigger Trigger { get; set; } = TwoWayUpdateTrigger.Default;

        /// <summary>线性映射系数（可空，默认 1）：控件值 = 源值 × Scale + Offset；反向 (控件值 - Offset) / Scale。</summary>
        public double? Scale { get; set; }

        /// <summary>线性映射偏移（可空，默认 0）。</summary>
        public double? Offset { get; set; }

        /// <summary>可选复合格式串（如 "HP {0:0}"）：仅在源 → 控件且目标为文本时生效；双向回写时忽略。</summary>
        public string? Format { get; set; }

        /// <summary>深拷贝。</summary>
        public TwoWayDataBinding Clone() => new()
        {
            Target = Target,
            SourceKind = SourceKind,
            SourceKey = SourceKey,
            Member = Member,
            NodePath = NodePath,
            Mode = Mode,
            Trigger = Trigger,
            Scale = Scale,
            Offset = Offset,
            Format = Format,
        };

        /// <summary>空壳判据（目标、源主键、成员路径缺一不可；NodePath 空串代表基准节点本身，合法）。</summary>
        public bool IsEmpty => string.IsNullOrWhiteSpace(Target)
            || string.IsNullOrWhiteSpace(SourceKey) || string.IsNullOrWhiteSpace(Member);

        /// <summary>内容等价（撤销比较用；忽略 Target 大小写，其余精确）。</summary>
        public bool SameAs(TwoWayDataBinding? other)
            => other != null
               && string.Equals(Target, other.Target, StringComparison.OrdinalIgnoreCase)
               && SourceKind == other.SourceKind
               && string.Equals(SourceKey, other.SourceKey, StringComparison.Ordinal)
               && string.Equals(Member, other.Member, StringComparison.Ordinal)
               && string.Equals(NodePath ?? string.Empty, other.NodePath ?? string.Empty, StringComparison.Ordinal)
               && Mode == other.Mode
               && Trigger == other.Trigger
               && Nullable.Equals(Scale, other.Scale)
               && Nullable.Equals(Offset, other.Offset)
               && string.Equals(Format ?? string.Empty, other.Format ?? string.Empty, StringComparison.Ordinal);

        /// <summary>供检查器/日志显示的源描述（非存储格式）。</summary>
        public string DescribeSource() => SourceKind switch
        {
            TwoWaySourceKind.GlobalScriptField => $"[全局脚本] {SourceKey}.{Member}",
            TwoWaySourceKind.NodeScriptField =>
                $"[节点脚本] {SourceKey}.{Member} @ {(string.IsNullOrEmpty(NodePath) ? "(挂载节点)" : NodePath)}",
            TwoWaySourceKind.ComponentProperty =>
                $"[组件] {SourceKey}.{Member} @ {(string.IsNullOrEmpty(NodePath) ? "(挂载节点)" : NodePath)}",
            TwoWaySourceKind.NamedObject => $"[数据源] {SourceKey}.{Member}",
            _ => $"{SourceKind}:{SourceKey}.{Member}",
        };

        /// <inheritdoc/>
        public override string ToString() => $"{Target} ←({Mode})→ {DescribeSource()}";
    }

    /// <summary>
    /// 双向数据源绑定的节点路径解析（独立轻量实现，不依赖旧 <c>GuiBindingPath</c>）。
    /// <para>规则：空串 = 相对基准节点本身；<c>/</c> 开头 = 绝对路径（<c>/</c> 本身代表最顶层节点）；其余按 <c>/</c> 分段相对下钻。
    /// 段内允许空格（只 trim 两端），不允许控制字符。</para>
    /// </summary>
    public sealed class TwoWayNodePath
    {
        /// <summary>是否绝对路径。</summary>
        public bool Absolute { get; }

        /// <summary>节点名段（空列表 = 基准节点本身）。</summary>
        public IReadOnlyList<string> Segments { get; }

        private TwoWayNodePath(bool absolute, IReadOnlyList<string> segments)
        {
            Absolute = absolute;
            Segments = segments;
        }

        /// <summary>转成存储文本。</summary>
        public string ToText() => Format(Absolute, Segments);

        /// <summary>拼装路径文本。</summary>
        public static string Format(bool absolute, IEnumerable<string>? segments)
        {
            var list = (segments ?? Enumerable.Empty<string>())
                .Select(s => (s ?? string.Empty).Trim())
                .Where(s => s.Length > 0)
                .ToList();
            if (absolute) return "/" + string.Join("/", list);
            return string.Join("/", list);
        }

        /// <summary>解析路径（永不对合法调用抛异常）。</summary>
        public static bool TryParse(string? text, out TwoWayNodePath? path, out string? error)
        {
            path = null;
            error = null;
            if (string.IsNullOrWhiteSpace(text))
            {
                path = new TwoWayNodePath(false, Array.Empty<string>());
                return true;
            }
            string raw = text!.Trim().Replace('\\', '/');
            bool absolute = raw.StartsWith('/');
            var segments = new List<string>();
            foreach (string part in raw.Split('/'))
            {
                string seg = part.Trim();
                if (seg.Length == 0 || seg == ".") continue;
                foreach (char c in seg)
                {
                    if (char.IsControl(c))
                    {
                        error = $"节点段含控制字符：{seg}";
                        return false;
                    }
                }
                segments.Add(seg);
            }
            path = new TwoWayNodePath(absolute, segments);
            return true;
        }
    }
}
