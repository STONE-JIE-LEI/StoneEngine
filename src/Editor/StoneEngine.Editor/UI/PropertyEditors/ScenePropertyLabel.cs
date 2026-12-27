using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    /// <summary>
    /// 属性显示名清洗：Unity / Godot 风格检查器只显示简短名字，不把「（说明）」「——说明」塞进标签。
    /// 元数据里的括号说明（单位/类型/只读状态等）抽出来合并进 HoverTip，保持信息不丢。
    /// </summary>
    public static class ScenePropertyLabel
    {
        private static readonly Regex Parenthetical = new(@"\s*（[^（）]*）", RegexOptions.Compiled);

        /// <summary>去掉标签中的全角括号说明；若清空则回退原标签。</summary>
        public static string Clean(string? label)
        {
            if (string.IsNullOrWhiteSpace(label)) return label ?? string.Empty;
            string cleaned = Parenthetical.Replace(label, string.Empty).Trim();
            // 「功能——说明」只保留功能名；说明进 HoverTip。
            int dash = cleaned.IndexOf("——", StringComparison.Ordinal);
            if (dash > 0) cleaned = cleaned[..dash].Trim();
            return cleaned.Length > 0 ? cleaned : label!.Trim();
        }

        /// <summary>抽取标签里原本的括号说明，与已有 HoverTip 合并（去重）。</summary>
        public static string? Tooltip(string? label, string? existingHoverTip)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(existingHoverTip)) parts.Add(existingHoverTip!.Trim());
            if (!string.IsNullOrWhiteSpace(label))
            {
                foreach (Match m in Parenthetical.Matches(label!))
                {
                    string hint = m.Value.Trim().Trim('（', '）').Trim();
                    if (hint.Length > 0 && !parts.Contains(hint)) parts.Add(hint);
                }
                int dash = label!.IndexOf("——", StringComparison.Ordinal);
                if (dash > 0 && dash + 2 < label.Length)
                {
                    string hint = label[(dash + 2)..].Trim();
                    if (hint.Length > 0 && !parts.Contains(hint)) parts.Add(hint);
                }
            }
            return parts.Count == 0 ? null : string.Join("\n", parts);
        }
    }
}
