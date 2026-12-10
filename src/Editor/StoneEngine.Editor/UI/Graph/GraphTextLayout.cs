using System;
using System.Collections.Generic;
using System.Text;

namespace StoneEngine.Editor.UI.Graph
{
    /// <summary>
    /// <b>图节点文本换行引擎（纯函数，无 ImGui 依赖）</b>：把长文本按"可断点"切段后贪心装箱为多行。
    /// <para>
    /// 断点规则（切段后装箱 ⇒ 等效于"就近断裂"）：<br/>
    /// 空格后 > 英文分隔符（<c>_ . - / : \</c>）后 > 驼峰边界（小写/数字 → 大写之前）> CJK 字符之间
    /// > 任意字符（超宽段按字符级强拆兜底，<b>不丢字符</b>）。
    /// </para>
    /// <para>
    /// 测量函数由调用方<b>注入</b>（字符串 → 宽度，与 <c>maxWidth</c> 同口径）——
    /// 因此本引擎不依赖 ImGui 上下文，可在 ConsoleVerify 中用等宽测量器做无窗口断言。
    /// </para>
    /// </summary>
    public static class GraphTextLayout
    {
        /// <summary>
        /// 把文本折行为多行（每行宽 ≤ <paramref name="maxWidth"/>；单字符即超宽时该行允许溢出，保证不丢字符）。
        /// </summary>
        /// <param name="text">原文（null/空 ⇒ 返回空列表）。</param>
        /// <param name="maxWidth">每行最大宽度（与 <paramref name="measure"/> 同口径）。</param>
        /// <param name="measure">测量函数：字符串 → 宽度（同口径）。</param>
        /// <returns>折行结果（顺序保留原文全部字符）。</returns>
        public static List<string> WrapLines(string? text, float maxWidth, Func<string, float> measure)
        {
            var lines = new List<string>();
            if (string.IsNullOrEmpty(text) || measure == null) return lines;
            if (float.IsNaN(maxWidth) || maxWidth <= 1f) maxWidth = 1f;   // 防御：退化宽度（不抛、不死循环）

            // 原文可能含显式换行（防御性支持）：逐段折行，空行保留
            foreach (var hardLine in text.Split('\n'))
            {
                if (hardLine.Length == 0)
                {
                    lines.Add(string.Empty);
                    continue;
                }
                WrapSingleLine(hardLine, maxWidth, measure, lines);
            }
            return lines;
        }

        /// <summary>
        /// 节点卡片 body 区所需高度 = 上固定 + 行数 × 行高 + 下固定；行数按下限 1 计（空值占位一行）。
        /// </summary>
        public static float RequiredCardHeight(int valueLines, float lineHeight, float top, float bottom)
            => top + MathF.Max(1, valueLines) * lineHeight + bottom;

        // ==================== 内部实现 ====================

        private static void WrapSingleLine(string line, float maxWidth, Func<string, float> measure, List<string> lines)
        {
            var segments = SplitSegments(line);
            var cur = new StringBuilder();

            foreach (var seg in segments)
            {
                // 装不下 ⇒ 先落行；再从空行开始装新段
                if (cur.Length > 0 && measure(cur.ToString() + seg) > maxWidth)
                {
                    lines.Add(cur.ToString());
                    cur.Clear();
                }

                if (cur.Length == 0 && measure(seg) > maxWidth)
                {
                    // 单段超宽（如无分隔的长词）⇒ 字符级强拆；剩余的尾部留在 cur 里
                    HardSplit(seg, maxWidth, measure, lines, cur);
                }
                else
                {
                    cur.Append(seg);
                }
            }

            if (cur.Length > 0) lines.Add(cur.ToString());
        }

        /// <summary>按可断点把一行文本切成原子段（段内不再断；分段符随前段尾部）。</summary>
        private static List<string> SplitSegments(string s)
        {
            var segs = new List<string>();
            var cur = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                char next = i + 1 < s.Length ? s[i + 1] : '\0';
                cur.Append(c);
                if (IsBreakAfter(c, next))
                {
                    segs.Add(cur.ToString());
                    cur.Clear();
                }
            }
            if (cur.Length > 0) segs.Add(cur.ToString());
            return segs;
        }

        /// <summary>字符 <paramref name="c"/> 之后是否是可断点（<paramref name="next"/> 用于驼峰判定）。</summary>
        private static bool IsBreakAfter(char c, char next)
        {
            if (c == ' ') return true;                                            // 空格后
            if (c is '_' or '.' or '-' or '/' or ':' or '\\') return true;        // 分隔符后（符号随前行）
            if (IsCjk(c)) return true;                                            // CJK 逐字可断
            if (next != '\0' && char.IsUpper(next) && (char.IsLower(c) || char.IsDigit(c)))
                return true;                                                      // 驼峰：小写/数字 → 大写 之前断
            return false;
        }

        /// <summary>CJK / 全角区判定（0x2E80 起：部首、假名、统一表意、全角符号……）。</summary>
        private static bool IsCjk(char c) => c >= 0x2E80;

        /// <summary>
        /// 字符级强拆：逐字符装入，超宽就落行；单字符即超宽时保留（该行溢出）——
        /// 数学上保证不死循环、不丢字符。<paramref name="rest"/> 接收尾部余量（可能为空）。
        /// </summary>
        private static void HardSplit(string seg, float maxWidth, Func<string, float> measure,
            List<string> lines, StringBuilder rest)
        {
            foreach (char ch in seg)
            {
                rest.Append(ch);
                if (rest.Length > 1 && measure(rest.ToString()) > maxWidth)
                {
                    char last = ch;
                    rest.Length -= 1;                 // 退回最后一个字符
                    lines.Add(rest.ToString());
                    rest.Clear();
                    rest.Append(last);
                }
            }
        }
    }
}
