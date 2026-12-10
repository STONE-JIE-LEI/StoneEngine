using System;
using System.Globalization;

namespace StoneEngine.Animation
{
    /// <summary>比较方式分类（把 8 种 <see cref="AnimationConditionMode"/> 分成两族）。</summary>
    public static class AnimationConditionModes
    {
        /// <summary>
        /// 是否为<b>类型化比较</b>（即编辑器可选的 6 种运算符 <c>&gt; &lt; &gt;= &lt;= == !=</c>）。
        /// 返回 false 表示 <see cref="AnimationConditionMode.If"/> / <see cref="AnimationConditionMode.IfNot"/>
        /// ——旧式布尔 / 触发器语义（触发器命中即消费），不参与"变量类型"解释。
        /// </summary>
        /// <param name="mode">比较方式。</param>
        public static bool IsTyped(AnimationConditionMode mode)
            => mode != AnimationConditionMode.If && mode != AnimationConditionMode.IfNot;
    }

    /// <summary>
    /// <b>条件比较值的文本互转</b>（纯函数，可无窗口验证）。
    /// <para>
    /// 文本约定（与编辑器「默认值」输入框一致）：
    /// 数值 <c>0.1</c> / <c>-3</c>；布尔 <c>true</c>/<c>false</c>（兼容 <c>1</c>/<c>0</c>）；
    /// 向量 <c>1,2</c> / <c>1,2,3</c> / <c>1,2,3,4</c>（逗号分隔，允许空格）。
    /// </para>
    /// </summary>
    public static class AnimationValueParser
    {
        /// <summary>比较值类型对应的分量数（非向量类型返回 0）。</summary>
        /// <param name="type">比较值类型。</param>
        public static int ComponentCount(AnimationValueType type) => type switch
        {
            AnimationValueType.Vector2 => 2,
            AnimationValueType.Vector3 => 3,
            AnimationValueType.Vector4 => 4,
            _ => 0,
        };

        /// <summary>解析数值（InvariantCulture，允许前后空白）。</summary>
        /// <param name="text">文本。</param>
        /// <param name="value">解析结果。</param>
        public static bool TryParseNumber(string? text, out float value)
        {
            value = 0f;
            if (string.IsNullOrWhiteSpace(text)) return false;
            return float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>解析布尔（<c>true</c>/<c>false</c>，兼容 <c>1</c>/<c>0</c>）。</summary>
        /// <param name="text">文本。</param>
        /// <param name="value">解析结果。</param>
        public static bool TryParseBool(string? text, out bool value)
        {
            value = false;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string t = text.Trim();
            if (string.Equals(t, "true", StringComparison.OrdinalIgnoreCase)) { value = true; return true; }
            if (string.Equals(t, "false", StringComparison.OrdinalIgnoreCase)) { value = false; return true; }
            if (TryParseNumber(t, out float n))
            {
                value = Math.Abs(n) > 1e-4f;
                return true;
            }
            return false;
        }

        /// <summary>
        /// 解析向量文本（逗号分隔）。分量数必须<b>恰好</b>等于 <paramref name="components"/>，
        /// 否则失败（避免 <c>1</c> 被当作 <c>1,0</c> 这类静默半匹配）。
        /// </summary>
        /// <param name="text">文本，如 <c>1, 2, 3</c>。</param>
        /// <param name="components">期望分量数（2~4）。</param>
        /// <param name="destination">写入目标（长度须 >= components）。</param>
        public static bool TryParseVector(string? text, int components, Span<float> destination)
        {
            if (string.IsNullOrWhiteSpace(text) || components < 2 || destination.Length < components) return false;

            string[] parts = text.Split(',');
            if (parts.Length != components) return false;

            for (int i = 0; i < components; i++)
            {
                if (!TryParseNumber(parts[i], out float v)) return false;
                destination[i] = v;
            }
            return true;
        }

        /// <summary>数值 → 文本（<c>0.###</c>，InvariantCulture，与资产落盘同款）。</summary>
        /// <param name="value">数值。</param>
        public static string FormatNumber(float value) => value.ToString("0.###", CultureInfo.InvariantCulture);

        /// <summary>向量 → 文本（逗号分隔，分量按 <see cref="FormatNumber"/>）。</summary>
        /// <param name="components">分量（长度 2~4）。</param>
        public static string FormatVector(ReadOnlySpan<float> components)
        {
            if (components.Length == 0) return string.Empty;
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < components.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(FormatNumber(components[i]));
            }
            return sb.ToString();
        }
    }
}
