using System;
using System.Collections.Generic;
using StoneEngine.GUI.Controls; // TabControl/TabPage/RichTextBox/GroupBox 在 .Controls

namespace StoneEngine.GUI
{
    /// <summary>
    /// 「文本」作为绑定目标的统一分派。
    /// <para>
    /// ★ <c>text</c> 不是 schema 键（<see cref="GuiNodeData.Text"/> 是一等字段），所以这里单列一张类型白名单 ——
    /// 与编辑器检查器里「文本」行的判据**同源**（<c>GuiEditorPanel.TypeHasText</c> 已委托到这里）。
    /// </para>
    /// <para>
    /// ★ <c>TabControl</c> 刻意不在白名单：它的 <c>Text</c> setter 会改写**当前选中页**的标签，
    /// 把绑定写到它上面等于偷偷改页标题。页标题请在 <c>TabPage</c> 节点上绑。
    /// </para>
    /// </summary>
    public static class GuiTextTargets
    {
        /// <summary>有「文本」语义的控件类型（顺序仅用于可读性，不参与判据）。</summary>
        private static readonly HashSet<string> TextTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            "Button", "Label", "CheckBox", "TextBox", "InputBox", "TextArea",
            "GroupBox", "RichTextBox", "TabPage", "GameForm",
        };

        /// <summary>该控件类型是否有「文本」目标。</summary>
        public static bool Supports(string? type) => type != null && TextTypes.Contains(type);

        /// <summary>
        /// 把文本写到控件上（分派顺序与 <see cref="GuiTreeBuilder.ApplyToControl"/> 保持一致）。
        /// <para>★ 这里**复制**而非重构构建主路径：构建路径还有「空串不写」等历史语义，
        /// 绑定要的是「明确写入（含空串）」，两者不能共用同一个函数。</para>
        /// </summary>
        public static void Apply(Control? control, string text)
        {
            switch (control)
            {
                case null:
                    return;
                case GameForm form:
                    form.Text = text;
                    return;
                case TabControl:
                    // 绝不写：会改写当前选中页的标签（见类型注释）。
                    return;
                case ITextControl textControl:
                    textControl.Text = text;
                    return;
                case RichTextBox rich:
                    rich.Text = text; // 不实现 ITextControl，但 Text 就是 BBCode 源
                    return;
                case GroupBox group:
                    group.Text = text;
                    return;
                case TabPage page:
                    page.Text = text;
                    return;
            }
        }
    }

    /// <summary>
    /// 可绑定的**目标目录**：<c>text</c> + <see cref="GuiPropertySchema"/> 里可写的键。
    /// <para>
    /// ★ 编辑器下拉与运行时写入都只读这一份（照 <c>GuiEventKeys.Bindings</c> 的"单一目录"纪律），
    /// 避免出现「下拉列得出来、运行时写不进去」的漂移。
    /// </para>
    /// </summary>
    public static class GuiBindableTargets
    {
        /// <summary>「文本」目标的键。</summary>
        public const string TextKey = "text";

        /// <summary>某类型可绑定的全部目标（键 + 中文标签 + 是否文本目标）。</summary>
        public static IReadOnlyList<(string Key, string Label, bool IsText)> For(string? type)
        {
            var list = new List<(string, string, bool)>();
            if (GuiTextTargets.Supports(type)) list.Add((TextKey, "文本", true));
            foreach (GuiPropertyDef def in GuiPropertySchema.For(type))
            {
                if (def.NotWritable) continue; // 控件不绘制/只读的属性不给绑（写进去也没视觉）
                list.Add((def.Key, TargetLabel(def), false));
            }
            return list;
        }

        /// <summary>解析单个目标；<paramref name="isText"/> = 走 <see cref="GuiTextTargets"/>。</summary>
        public static bool TryFind(string? type, string? key, out GuiPropertyDef? def, out bool isText)
        {
            def = null;
            isText = false;
            if (string.IsNullOrWhiteSpace(key)) return false;
            if (string.Equals(key, TextKey, StringComparison.OrdinalIgnoreCase))
            {
                if (!GuiTextTargets.Supports(type)) return false;
                isText = true;
                return true;
            }
            GuiPropertyDef? found = GuiPropertySchema.Find(type, key);
            if (found == null || found.NotWritable) return false;
            def = found;
            return true;
        }

        /// <summary>目标的显示标签（编辑器/日志用）。</summary>
        public static string Label(string? type, string? key)
        {
            if (string.Equals(key, TextKey, StringComparison.OrdinalIgnoreCase)) return "文本";
            GuiPropertyDef? def = GuiPropertySchema.Find(type, key);
            return def != null ? TargetLabel(def) : (key ?? string.Empty);
        }

        /// <summary>
        /// 绑定目标显示名：属性面板里 <c>value</c> 是设计期「初始值」，但在数据绑定里写的是运行时<b>当前值</b>，
        /// 若沿用「初始值」会让用户误以为当前数值不可绑定（TrackBar / NumericUpDown 曾因此踩坑）。
        /// 只改显示标签，不改 key，旧 <c>.gui</c> 资产完全兼容。
        /// </summary>
        private static string TargetLabel(GuiPropertyDef def)
            => string.Equals(def.Key, "value", StringComparison.OrdinalIgnoreCase) ? "当前值" : def.Label;
    }
}
