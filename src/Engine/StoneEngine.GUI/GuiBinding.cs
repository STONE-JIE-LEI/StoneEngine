using System;
using System.Collections.Generic;
using System.Text;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 一条 GUI 数据绑定：**单向**（源 → 控件）。
    /// <para>源 = 场景节点上组件的 <c>[SceneProperty]</c> 属性（路径见 <see cref="GuiBindingPath"/>）；</para>
    /// <para>目标 = <c>text</c> 或 <see cref="GuiPropertyDef.Key"/>（见 <see cref="GuiBindableTargets"/>）。</para>
    /// <para>★ 只存「路径」，**值从不落盘**：运行时每帧解析并写控件；资产里永远只有设计值。</para>
    /// <para>★ 不复用 <c>Binding.cs</c>（WPF 风格内核）：它要求源实现 <c>INotifyPropertyChanged</c>、
    /// 目标是 CLR 属性，而组件属性不发通知、<c>text</c> 也不是 CLR 属性 —— 那套在这里只能写成"假绑定"。</para>
    /// </summary>
    public sealed class GuiBinding
    {
        /// <summary>目标键：<c>"text"</c> 或 <see cref="GuiPropertyDef.Key"/>（如 <c>value</c> / <c>foreground</c>）。</summary>
        public string Target { get; set; } = string.Empty;

        /// <summary>源路径（语法见 <see cref="GuiBindingPath"/>）。</summary>
        public string Path { get; set; } = string.Empty;

        /// <summary>
        /// 可选格式串（.NET 复合格式，如 <c>"HP {0:0}"</c>）；空 = 直接按类型默认格式。
        /// <para>只在 <paramref name="Target"/> 为 <c>text</c> 时建议使用；数值型 schema 目标应留空。</para>
        /// </summary>
        public string? Format { get; set; }

        /// <summary>深拷贝（撤销命令必须用它，别用 <c>new List&lt;GuiBinding&gt;(...)</c> 浅拷贝）。</summary>
        public GuiBinding Clone() => new()
        {
            Target = Target,
            Path = Path,
            Format = Format,
        };

        /// <summary>空壳（缺目标或缺路径）。</summary>
        public bool IsEmpty => string.IsNullOrWhiteSpace(Target) || string.IsNullOrWhiteSpace(Path);

        /// <summary>内容等价（撤销比较用）。</summary>
        public bool SameAs(GuiBinding? other)
            => other != null
               && string.Equals(Target, other.Target, StringComparison.OrdinalIgnoreCase)
               && string.Equals(Path, other.Path, StringComparison.Ordinal)
               && string.Equals(Format ?? string.Empty, other.Format ?? string.Empty, StringComparison.Ordinal);

        /// <inheritdoc/>
        public override string ToString()
            => string.IsNullOrEmpty(Format) ? $"{Target} ← {Path}" : $"{Target} ← {Path} ({Format})";
    }

    /// <summary>
    /// 绑定源路径：<c>[ "/" ] [节点段...] 组件键 "/" 属性名</c>。
    /// <para>
    /// 最后一段 = 属性名，倒数第二段 = 组件键（<c>Type.FullName</c>，不含 <c>/</c>，所以规则无歧义）；
    /// 其余段 = 节点名，逐段从基准节点往下找。
    /// </para>
    /// <para>
    /// <c>/</c> 开头 ⇒ 从**最顶层节点**（<c>Parent == null</c>）起算；否则**相对挂载节点**
    /// （<c>UIDesktop</c> 所在节点）。
    /// </para>
    /// <para>★ 不引入转义与 <c>..</c>：节点名含 <c>/</c> 时无法表达（编辑器标红，属已知限制）。</para>
    /// </summary>
    public sealed class GuiBindingPath
    {
        /// <summary>是否绝对路径（从最顶层节点起算）。</summary>
        public bool Absolute { get; }

        /// <summary>节点路径（空 = 基准节点本身）。</summary>
        public IReadOnlyList<string> Nodes { get; }

        /// <summary>组件键（全名或短名）。</summary>
        public string ComponentKey { get; }

        /// <summary>属性名。</summary>
        public string PropertyName { get; }

        private GuiBindingPath(bool absolute, IReadOnlyList<string> nodes, string componentKey, string propertyName)
        {
            Absolute = absolute;
            Nodes = nodes;
            ComponentKey = componentKey;
            PropertyName = propertyName;
        }

        /// <summary>归一化成存储文本（绝对路径保留前导 <c>/</c>）。</summary>
        public string ToText() => Format(Absolute, Nodes, ComponentKey, PropertyName);

        /// <summary>拼装路径文本。</summary>
        public static string Format(bool absolute, IEnumerable<string>? nodes, string componentKey,
            string propertyName)
        {
            var builder = new StringBuilder();
            if (absolute) builder.Append('/');
            if (nodes != null)
            {
                foreach (string node in nodes)
                {
                    if (string.IsNullOrWhiteSpace(node)) continue;
                    builder.Append(node.Trim()).Append('/');
                }
            }
            builder.Append(componentKey).Append('/').Append(propertyName);
            return builder.ToString();
        }

        /// <summary>
        /// 归一化路径文本：trim、<c>\</c>→<c>/</c>、折叠重复分隔符、去 <c>./</c> 前缀与尾 <c>/</c>。
        /// <para>非法输入返回原串去空白（不在这里判错：解析失败要保留用户数据，交给运行时报失效）。</para>
        /// </summary>
        public static string Normalize(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;
            string raw = text!.Trim().Replace('\\', '/');
            bool absolute = raw.StartsWith('/');
            var segments = new List<string>();
            foreach (string part in raw.Split('/'))
            {
                string segment = part.Trim();
                if (segment.Length == 0 || segment == ".") continue;
                segments.Add(segment);
            }
            if (segments.Count < 2) return raw;
            string property = segments[^1];
            string component = segments[^2];
            segments.RemoveRange(segments.Count - 2, 2);
            return Format(absolute, segments, component, property);
        }

        /// <summary>解析路径；失败给出中文原因（编辑器红字/运行时日志直接可用）。</summary>
        public static bool TryParse(string? text, out GuiBindingPath? path, out string? error)
        {
            path = null;
            error = null;
            if (string.IsNullOrWhiteSpace(text))
            {
                error = "路径为空";
                return false;
            }
            string raw = text!.Trim().Replace('\\', '/');
            bool absolute = raw.StartsWith('/');
            var segments = new List<string>();
            foreach (string part in raw.Split('/'))
            {
                string segment = part.Trim();
                if (segment.Length == 0) continue;
                if (HasWhitespace(segment))
                {
                    error = $"路径段含空白：{segment}";
                    return false;
                }
                segments.Add(segment);
            }
            if (segments.Count < 2)
            {
                error = "路径至少需要「组件键/属性名」两段";
                return false;
            }
            string property = segments[^1];
            string component = segments[^2];
            segments.RemoveRange(segments.Count - 2, 2);
            path = new GuiBindingPath(absolute, segments, component, property);
            return true;
        }

        private static bool HasWhitespace(string value)
        {
            foreach (char c in value)
            {
                if (char.IsWhiteSpace(c)) return true;
            }
            return false;
        }
    }
}
