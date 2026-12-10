using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 富文本单段样式：粗体 / 斜体 / 下划线 / 颜色 / 字号缩放。
    /// 作为值类型保存于 Run 与布局段中，便于按 run/按段独立渲染。
    /// </summary>
    public struct RichTextStyle
    {
        /// <summary>是否加粗。</summary>
        public bool Bold;

        /// <summary>是否斜体。</summary>
        public bool Italic;

        /// <summary>是否下划线。</summary>
        public bool Underline;

        /// <summary>文本颜色；null 表示使用控件默认前景色（<see cref="RichTextBox.ForegroundColor"/>）。</summary>
        public Color? Color;
        /// <summary>相对基准字号的缩放（1 = 基准字号，&gt; 1 放大，&lt; 1 缩小）。</summary>
        public float SizeScale;
        /// <summary>本 run 的水平对齐方式；仅当被 [align=...] 标签或控件级 TextAlign 显式指定时非 Left。
        /// 段落对齐在 RebuildLayout 中按行施加。</summary>
        public TextAlign Alignment;
        /// <summary>true 表示该 run 是一段“未闭合的 BBCode 标签”字面文本（例如刚输入但尚未闭合的 [i]）。
        /// 渲染时以高亮底色 + 强调色提示用户，直到其闭合标签出现才真正生效并隐藏括号。</summary>
        public bool IsTagLiteral;

        public static readonly RichTextStyle Default = new RichTextStyle { SizeScale = 1f, Alignment = TextAlign.Left };

        /// <summary>值类型拷贝（struct 直接赋值即可，保留语义明确的工厂方法）。</summary>
        public RichTextStyle Clone() => this;
    }

    /// <summary>
    /// BBCode 颜色解析：支持常见英文色名（red/blue/...）与十六进制
    /// #RGB / #RRGGBB / #AARRGGBB / RGB / RRGGBB。
    /// 解析失败返回 null（调用方回落到默认前景色）。
    /// </summary>
    internal static class RichTextColorParser
    {
        private static readonly Dictionary<string, Color> Named =
            new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase)
        {
            { "black", Color.Black }, { "white", Color.White }, { "red", Color.Red },
            { "green", Color.Green }, { "blue", Color.Blue }, { "yellow", Color.Yellow },
            { "cyan", Color.Cyan }, { "magenta", Color.Magenta }, { "gray", Color.Gray },
            { "grey", Color.Gray }, { "darkgray", Color.DarkGray }, { "lightgray", Color.LightGray },
            { "orange", Color.Orange }, { "purple", Color.Purple }, { "pink", Color.Pink },
            { "brown", Color.Brown }, { "navy", Color.Navy }, { "teal", Color.Teal },
            { "lime", Color.Lime }, { "gold", Color.Gold }, { "silver", Color.Silver },
            { "cornflowerblue", Color.CornflowerBlue }, { "transparent", Color.Transparent },
        };

        public static Color? Parse(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = s.Trim();
            if (Named.TryGetValue(s, out var named)) return named;

            string hex = s.StartsWith("#") ? s.Substring(1) : s;
            if (hex.Length == 3)
            {
                // RGB → RRGGBB
                hex = new string(new[] { hex[0], hex[0], hex[1], hex[1], hex[2], hex[2] });
            }
            if (hex.Length == 6)
            {
                if (uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out uint c))
                {
                    return new Color((byte)((c >> 16) & 0xFF), (byte)((c >> 8) & 0xFF), (byte)(c & 0xFF));
                }
            }
            else if (hex.Length == 8)
            {
                if (uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out uint c))
                {
                    return new Color(
                        (byte)((c >> 16) & 0xFF), (byte)((c >> 8) & 0xFF), (byte)(c & 0xFF),
                        (byte)((c >> 24) & 0xFF));
                }
            }
            return null;
        }
    }
}
