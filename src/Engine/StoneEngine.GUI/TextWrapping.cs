using StoneEngine.Rendering.Text;
using System;
using System.Collections.Generic;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 通用文本换行器：按显式换行符分段，段内按“词 / CJK 单字”贪心折行。
    /// 供 TextArea / TextBox / TabPage 共用，取代各自重复且存在边界缺陷的 ProcessParagraph。
    /// </summary>
    /// <remarks>
    /// 旧实现的问题（本类全部修复）：
    /// <list type="bullet">
    /// <item>O(n²) 前缀 MeasureString 且逐字符截断（英文单词被拦腰折断）。</item>
    /// <item>宽度不足容纳单个字符时 excessIndex=0 → 递归参数不变 → 栈溢出。</item>
    /// <item>空段落被跳过（ TextArea 丢失空行）。</item>
    /// <item> '\r' 未归一化（Windows 换行尾部残留 '\r' 参与测量）。</item>
    /// <item>换行边界与控件可用宽度无内边距关联，文字紧贴边框。</item>
    /// </list>
    /// </remarks>
    internal static class TextWrapping
    {
        /// <summary>
        /// 将文本按最大宽度换行。保留空行；'\r\n' 与 '\r' 统一视为换行。
        /// maxWidth &lt;= 0 或字体为 null 时不折行（防止零宽/负宽导致死循环）。
        /// </summary>
        public static List<string> Wrap(string text, IFont font, float maxWidth)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(text)) return result;

            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
            string[] paragraphs = normalized.Split('\n');
            foreach (string paragraph in paragraphs)
            {
                WrapParagraph(paragraph, font, maxWidth, result);
            }
            return result;
        }

        private static void WrapParagraph(string paragraph, IFont font, float maxWidth, List<string> result)
        {
            if (paragraph.Length == 0)
            {
                result.Add(string.Empty);   // 保留空行
                return;
            }
            if (font == null || maxWidth <= 0f)
            {
                result.Add(paragraph);      // 无法测量时不折行
                return;
            }

            string current = string.Empty;
            bool firstTokenOfParagraph = true;
            foreach (string token in Tokenize(paragraph))
            {
                // 单个 token 自身超宽（如超长英文单词/URL）：按字符硬拆
                if (token.Length > 1 && font.MeasureString(token).X > maxWidth)
                {
                    if (current.Length > 0)
                    {
                        result.Add(current.TrimEnd());
                        current = string.Empty;
                    }
                    HardSplit(token, font, maxWidth, result, ref current);
                    firstTokenOfParagraph = false;
                    continue;
                }

                if (current.Length == 0)
                {
                    // 段落首行保留前导空格（用户输入的缩进/空行上的空格，光标定位依赖它）；
                    // 自动折行产生的新行仍裁掉前导空格（悬挂空格不可见）
                    current = firstTokenOfParagraph ? token : token.TrimStart();
                }
                else if (font.MeasureString(current + token).X > maxWidth)
                {
                    result.Add(current.TrimEnd());   // 折行点行尾不保留悬挂空格
                    current = token.TrimStart();
                }
                else
                {
                    current += token;
                }
                firstTokenOfParagraph = false;
            }

            // 段落最后一行保留行尾空格：渲染上不可见，但 TextBox 光标需要按其宽度前进。
            // 段落长度 > 0 必然至少产出这一行，纯空格段落因此不会被丢弃（否则光标会回退到上一行）。
            result.Add(current);
        }

        /// <summary>把超宽 token 按字符贪心拆成多段；除最后一段外直接入列，最后一段通过 current 交由外层收尾。</summary>
        private static void HardSplit(string token, IFont font, float maxWidth, List<string> result, ref string current)
        {
            int start = 0;
            while (start < token.Length)
            {
                int len = 1;
                while (start + len < token.Length &&
                       font.MeasureString(token.Substring(start, len + 1)).X <= maxWidth)
                {
                    len++;
                }
                string piece = token.Substring(start, len);
                start += len;
                if (start >= token.Length)
                {
                    current = piece;
                }
                else
                {
                    result.Add(piece);
                }
            }
        }

        /// <summary>
        /// 分词：拉丁词（连续非空白非 CJK）为一个 token；连续空白合并为一个 token；CJK 字符逐字成 token。
        /// </summary>
        private static IEnumerable<string> Tokenize(string paragraph)
        {
            int i = 0;
            while (i < paragraph.Length)
            {
                char c = paragraph[i];
                if (IsCjk(c))
                {
                    yield return c.ToString();
                    i++;
                }
                else if (char.IsWhiteSpace(c))
                {
                    int j = i;
                    while (j < paragraph.Length && char.IsWhiteSpace(paragraph[j]) && !IsCjk(paragraph[j])) j++;
                    yield return paragraph[i..j];
                    i = j;
                }
                else
                {
                    int j = i;
                    while (j < paragraph.Length && !char.IsWhiteSpace(paragraph[j]) && !IsCjk(paragraph[j])) j++;
                    yield return paragraph[i..j];
                    i = j;
                }
            }
        }

        /// <summary>CJK 与全角字符判定（含假名、谚文、全角形式、扩展区）。</summary>
        private static bool IsCjk(char c)
        {
            return (c >= 0x2E80 && c <= 0x9FFF)      // CJK 部首/符号/假名/汉字
                || (c >= 0xAC00 && c <= 0xD7AF)      // 谚文音节
                || (c >= 0xF900 && c <= 0xFAFF)      // 兼容汉字
                || (c >= 0xFF00 && c <= 0xFF60)      // 全角形式
                || (c >= 0x20000 && c <= 0x2FA1F);   // 扩展 B~F
        }
    }
}
