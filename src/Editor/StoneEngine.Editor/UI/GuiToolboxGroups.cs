using System;
using System.Collections.Generic;
using StoneEngine.GUI;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 控件列表（Toolbox）的分组规则：按控件**自己声明**的 <see cref="ControlType"/> 位标志归类。
    /// <para>
    /// ★ 位组合取**第一个命中的类别**（按 <see cref="All"/> 的顺序，也就是用户看到的分组顺序）：
    /// 例如 <c>Label</c> = <c>TextControl | SelfRenderControl</c> ⇒ 归到「文本控件」，
    /// <c>CheckBox</c> 同理；<c>Button</c> 只有 <c>SelfRenderControl</c> ⇒ 归到「自渲染控件」。
    /// </para>
    /// <para>
    /// ★ 分类真源是 <see cref="GuiControlFactory.GetDeclaredControlType"/>（读控件属性），
    /// 这里只负责「取第一个位 + 中文标签 + 展示顺序」，不复制任何控件知识。
    /// </para>
    /// </summary>
    internal static class GuiToolboxGroups
    {
        /// <summary>一个分组：类别位、标题、悬停说明（顺序 = Toolbox 里的显示顺序）。</summary>
        internal readonly record struct Category(ControlType Type, string Label, string Hint);

        /// <summary>全部分组（顺序即显示顺序；普通控件是 <see cref="ControlType.None"/>，必须排第一）。</summary>
        public static readonly Category[] All =
        {
            new(ControlType.None, "普通控件", "没有特殊绘制语义：由容器统一批次绘制"),
            new(ControlType.ContainerControl, "容器控件", "可包含子控件，并参与子控件裁剪/布局"),
            new(ControlType.TextControl, "文本控件", "需要 TextRenderer 渲染文本"),
            new(ControlType.WindowControl, "窗口控件", "自管理批次（窗体级）"),
            new(ControlType.SelectionControl, "选择控件", "提供列表/下拉等选择语义"),
            new(ControlType.ClippingControl, "裁剪控件", "自身内容超出边界时裁剪"),
            new(ControlType.SelfRenderControl, "自渲染控件", "自己管理全部 SpriteBatch Begin/End"),
        };

        /// <summary>
        /// 取某控件类型的归属分组（按 <see cref="All"/> 顺序取第一个命中的位；全不命中 = 普通控件）。
        /// </summary>
        public static ControlType Classify(string? type)
        {
            ControlType flags = GuiControlFactory.GetDeclaredControlType(type);
            foreach (Category category in All)
            {
                if (category.Type == ControlType.None)
                {
                    if (flags == ControlType.None) return ControlType.None;
                    continue;
                }
                if ((flags & category.Type) != 0) return category.Type;
            }
            // 只有「声明了未知位」才会走到这里：按普通控件处理，不丢控件。
            return ControlType.None;
        }

        /// <summary>取分组标题（未知位回退「其它控件」）。</summary>
        public static string Label(ControlType category)
        {
            foreach (Category item in All)
                if (item.Type == category) return item.Label;
            return "其它控件";
        }

        /// <summary>取分组说明（未知位返回空串）。</summary>
        public static string Hint(ControlType category)
        {
            foreach (Category item in All)
                if (item.Type == category) return item.Hint;
            return string.Empty;
        }

        /// <summary>
        /// 按分组切分可添加控件（保持 <see cref="GuiControlFactory.AddableTypes"/> 的相对顺序），
        /// 空组不返回；<paramref name="search"/> 非空时按控件名做**大小写不敏感**的子串过滤。
        /// </summary>
        public static List<(Category Category, List<string> Types)> Build(string? search)
        {
            string filter = (search ?? string.Empty).Trim();
            var groups = new List<(Category, List<string>)>();
            foreach (Category category in All)
            {
                var types = new List<string>();
                foreach (string type in GuiControlFactory.AddableTypes)
                {
                    if (Classify(type) != category.Type) continue;
                    if (filter.Length > 0
                        && type.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    types.Add(type);
                }
                if (types.Count > 0) groups.Add((category, types));
            }
            return groups;
        }
    }
}
