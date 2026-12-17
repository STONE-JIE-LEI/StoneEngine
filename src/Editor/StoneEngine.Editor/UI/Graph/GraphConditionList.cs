using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace StoneEngine.Editor.UI.Graph
{
    /// <summary>
    /// <b>条件行</b>（编辑器模板）：条件类型 + 变量类型 / 变量名称 / 逻辑运算符 / 值（参数条件），
    /// 或 事件作用对象 / 内置事件 / 命名事件（动画事件条件）。
    /// <para>
    /// 全部字段以文本存放——取值域由 schema 给出（<see cref="GraphParamDef.ValueTypes"/> /
    /// <see cref="GraphParamDef.Operators"/>），通用层不解释语义。
    /// </para>
    /// </summary>
    public struct GraphConditionRow
    {
        /// <summary>变量名称（引用宿主参数表中的名字）。</summary>
        public string Param;

        /// <summary>变量类型（取值 = schema <c>ValueTypes</c> 的 Value，如 <c>Float</c> / <c>String</c>）。</summary>
        public string ValueType;

        /// <summary>逻辑运算符（取值 = schema <c>Operators</c> 的 Value，即符号文本 <c>&gt; &lt; &gt;= &lt;= == !=</c>）。</summary>
        public string Mode;

        /// <summary>
        /// 值（文本）。数值、布尔、字符串、向量（<c>1,2</c>）都用同一字段承载——
        /// 与引擎条件的"数值用 threshold / 其余用 value"约定不同，落盘由宿主转换（见 <see cref="Serialize"/> 注释）。
        /// </summary>
        public string Value;

        /// <summary>
        /// 条件类型（<c>Parameter</c> = 参数条件，<c>Event</c> = 动画事件条件）。
        /// 缺省（含旧载荷）按 <c>Parameter</c> 解释，保证旧图文档零迁移。
        /// </summary>
        public string Kind;

        /// <summary>事件作用对象（<c>SourceState</c> = 前置动画 / <c>Current</c> = 当前动画）。</summary>
        public string EventScope;

        /// <summary>内置事件（<c>ClipStarted</c> / <c>ClipFinished</c> / <c>ClipLooped</c> / <c>NamedClipEvent</c>）。</summary>
        public string Event;

        /// <summary>命名剪辑事件名（仅 <c>NamedClipEvent</c> 使用）。</summary>
        public string EventName;

        /// <summary>是否为动画事件条件。</summary>
        public readonly bool IsEvent => string.Equals(Kind, GraphConditionList.KindEvent, StringComparison.Ordinal);

        /// <summary>
        /// 是否为<b>触发器条件</b>（引用一个 Trigger 类型变量；一次性事件，过渡命中时消费）。
        /// <para>★ 必须与"布尔比较"分开：两者编辑出来都像"真/假"，但触发器写进布尔比较**永远不会命中**，
        /// 用户也根本分不清——所以条件类型在数据里显式区分。</para>
        /// </summary>
        public readonly bool IsTrigger => string.Equals(Kind, GraphConditionList.KindTrigger, StringComparison.Ordinal);
    }

    /// <summary>
    /// <b>条件列表的载荷读写</b>（纯函数，可无窗口验证）。
    /// <para>
    /// 载荷 = <b>JSON 数组文本</b>（存在连线载荷的某个键里，如 <c>conditions</c>），
    /// 每个元素形如 <c>{"param":"speed","valueType":"Float","mode":"&gt;=","value":"0.1"}</c>——
    /// <b>键名</b>与引擎 <c>.asm</c> 条件对象一致（param / valueType / mode / value），
    /// <b>取值</b>则用编辑器自己的词汇：<c>mode</c> 是符号文本（<c>&gt;=</c>）而非引擎枚举名（<c>GreaterOrEqual</c>），
    /// 由宿主在 <c>SyncToMachine</c> / <c>SyncFromMachine</c> 两侧翻译。
    /// </para>
    /// <para>读侧另有两处宽容回退：<c>value</c> 缺省时取 <c>threshold</c>；<c>valueType</c> 缺省为 Float。</para>
    /// </summary>
    public static class GraphConditionList
    {
        /// <summary>缺省变量类型（旧载荷 / v1 条件的语义）。</summary>
        public const string DefaultValueType = "Float";

        /// <summary>缺省运算符（<c>==</c>，对所有值类型都成立，比"第一项"更安全）。</summary>
        public const string DefaultMode = "==";

        /// <summary>条件类型：参数条件（缺省）。</summary>
        public const string KindParameter = "Parameter";

        /// <summary>条件类型：动画事件条件。</summary>
        public const string KindEvent = "Event";

        /// <summary>条件类型：触发器条件（引用 Trigger 类型变量）。</summary>
        public const string KindTrigger = "Trigger";

        /// <summary>缺省事件作用对象（前置动画 = 过渡源状态的剪辑）。</summary>
        public const string DefaultEventScope = "SourceState";

        /// <summary>缺省内置事件。</summary>
        public const string DefaultEvent = "ClipStarted";

        /// <summary>解析载荷（空/非法 ⇒ 空表；非法项跳过并写 <paramref name="warnings"/>，绝不抛异常）。</summary>
        /// <param name="json">JSON 数组文本。</param>
        /// <param name="warnings">告警收集（可为 null）。</param>
        public static List<GraphConditionRow> Parse(string? json, List<string>? warnings = null)
        {
            var rows = new List<GraphConditionRow>();
            if (string.IsNullOrWhiteSpace(json)) return rows;

            JsonDocument parsed;
            try
            {
                parsed = JsonDocument.Parse(json);
            }
            catch (Exception ex)
            {
                warnings?.Add($"[Graph] 条件载荷解析失败（{ex.GetType().Name}: {ex.Message}）");
                return rows;
            }

            using (parsed)
            {
                if (parsed.RootElement.ValueKind != JsonValueKind.Array)
                {
                    warnings?.Add("[Graph] 条件载荷不是数组，已忽略");
                    return rows;
                }
                foreach (var element in parsed.RootElement.EnumerateArray())
                {
                    if (element.ValueKind != JsonValueKind.Object) continue;
                    rows.Add(new GraphConditionRow
                    {
                        Param = GetString(element, "param"),
                        ValueType = GetString(element, "valueType", DefaultValueType),
                        Mode = GetString(element, "mode", DefaultMode),
                        Value = ReadValue(element),
                        Kind = GetString(element, "kind", KindParameter),
                        EventScope = GetString(element, "scope", DefaultEventScope),
                        Event = GetString(element, "event", DefaultEvent),
                        EventName = GetString(element, "eventName"),
                    });
                }
            }
            return rows;
        }

        /// <summary>序列化载荷（空表 ⇒ 空字符串，便于"无键"回退到 schema 默认）。</summary>
        /// <param name="rows">条件行列表。</param>
        public static string Serialize(IReadOnlyList<GraphConditionRow>? rows)
        {
            if (rows == null || rows.Count == 0) return string.Empty;
            var sb = new StringBuilder("[");
            for (int i = 0; i < rows.Count; i++)
            {
                if (i > 0) sb.Append(',');
                if (rows[i].IsEvent)
                {
                    // 事件条件：只写事件三要素（与 .asm v3 同形），不写 param/mode/value
                    sb.Append("{\"kind\":").Append(Str(KindEvent));
                    sb.Append(",\"scope\":").Append(Str(rows[i].EventScope));
                    sb.Append(",\"event\":").Append(Str(rows[i].Event));
                    if (string.Equals(rows[i].Event, "NamedClipEvent", StringComparison.Ordinal))
                        sb.Append(",\"eventName\":").Append(Str(rows[i].EventName));
                    sb.Append('}');
                    continue;
                }
                if (rows[i].IsTrigger)
                {
                    // 触发器条件：只写 kind + param（与 .asm v4 同形）
                    sb.Append("{\"kind\":").Append(Str(KindTrigger));
                    sb.Append(",\"param\":").Append(Str(rows[i].Param));
                    sb.Append('}');
                    continue;
                }
                sb.Append("{\"param\":").Append(Str(rows[i].Param));
                sb.Append(",\"valueType\":").Append(Str(rows[i].ValueType));
                sb.Append(",\"mode\":").Append(Str(rows[i].Mode));
                sb.Append(",\"value\":").Append(Str(rows[i].Value));
                sb.Append('}');
            }
            sb.Append(']');
            return sb.ToString();
        }

        /// <summary>
        /// 行的展示文本：参数条件 = <c>[变量名称][运算符][值]</c>；
        /// 事件条件 = <c>[作用对象][事件]</c>（命名事件带事件名）。
        /// </summary>
        /// <param name="row">条件行。</param>
        /// <param name="operatorLabel">运算符显示文本（来自 schema，如 <c>&gt;=</c>；为空则用原始取值）。</param>
        /// <param name="eventScopes">「作用对象」候选（来自 schema；用于事件条件的显示名）。</param>
        /// <param name="builtinEvents">「事件」候选（来自 schema；用于事件条件的显示名）。</param>
        /// <param name="valueOptional">该行运算符是否无需比较值（来自 <see cref="GraphParamDef.ValueOptionalModes"/>；默认 false = 既有行为）。</param>
        public static string Summary(in GraphConditionRow row, string? operatorLabel,
            IReadOnlyList<GraphEnumOption>? eventScopes = null,
            IReadOnlyList<GraphEnumOption>? builtinEvents = null,
            bool valueOptional = false)
        {
            if (row.IsEvent)
            {
                string scope = DisplayOf(eventScopes, row.EventScope, "前置动画");
                string evt = DisplayOf(builtinEvents, row.Event, "剪辑开始");
                if (string.Equals(row.Event, "NamedClipEvent", StringComparison.Ordinal))
                {
                    string name = string.IsNullOrWhiteSpace(row.EventName) ? "（未填事件名）" : row.EventName;
                    return $"{scope} 事件({name})";
                }
                return $"{scope} {evt}";
            }

            // ★ 触发器条件一眼可辨（与布尔比较区分）：前缀"触发器 "
            if (row.IsTrigger)
            {
                string triggerName = string.IsNullOrWhiteSpace(row.Param) ? "（未选变量）" : row.Param;
                return $"触发器 {triggerName}";
            }

            string nameOfParam = string.IsNullOrWhiteSpace(row.Param) ? "（未命名）" : row.Param;
            string op = string.IsNullOrEmpty(operatorLabel) ? row.Mode : operatorLabel;
            if (valueOptional) return $"{nameOfParam} {op}";
            string value = row.Value ?? string.Empty;
            if (value.Length == 0) return $"{nameOfParam} {op}（未填值）";
            return $"{nameOfParam} {op} {value}";
        }

        /// <summary>候选清单里某个取值的显示名（找不到则用回退文本）。</summary>
        private static string DisplayOf(IReadOnlyList<GraphEnumOption>? options, string? value, string fallback)
        {
            int index = IndexOf(options, value);
            return index >= 0 ? LabelAt(options, index) : fallback;
        }

        /// <summary>取候选清单中与 <paramref name="value"/> 相同项的下标（找不到返回 -1）。</summary>
        /// <param name="options">候选清单。</param>
        /// <param name="value">目标取值。</param>
        public static int IndexOf(IReadOnlyList<GraphEnumOption>? options, string? value)
        {
            if (options == null) return -1;
            for (int i = 0; i < options.Count; i++)
            {
                if (string.Equals(options[i].Value, value, StringComparison.Ordinal)) return i;
            }
            return -1;
        }

        /// <summary>候选清单某下标的显示文本（越界返回空串）。</summary>
        /// <param name="options">候选清单。</param>
        /// <param name="index">下标。</param>
        public static string LabelAt(IReadOnlyList<GraphEnumOption>? options, int index)
            => options != null && index >= 0 && index < options.Count ? options[index].Display : string.Empty;

        /// <summary>
        /// 取 <paramref name="preferred"/>（若在候选清单中）否则取第一项——
        /// 用于"新建条件行"的默认类型 / 运算符（默认 <c>==</c> 对所有类型都成立，比第一项更安全）。
        /// </summary>
        /// <param name="options">候选清单。</param>
        /// <param name="preferred">偏好取值。</param>
        public static string PreferredOrFirst(IReadOnlyList<GraphEnumOption>? options, string? preferred)
        {
            if (options == null || options.Count == 0) return preferred ?? string.Empty;
            int index = IndexOf(options, preferred);
            return index >= 0 ? options[index].Value : options[0].Value;
        }

        // —— 手写 JSON 小工具（与 GraphDocument / StateMachineAssetIO 同款：不引入额外类型）——

        private static string GetString(JsonElement e, string name, string fallback = "")
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                ? (v.GetString() ?? fallback)
                : fallback;

        /// <summary>读值：<c>value</c> 优先；缺省回退 <c>threshold</c>（旧载荷 / .asm 数值形态）。</summary>
        private static string ReadValue(JsonElement e)
        {
            if (e.TryGetProperty("value", out var v))
            {
                return v.ValueKind switch
                {
                    JsonValueKind.String => v.GetString() ?? string.Empty,
                    JsonValueKind.Number => v.GetRawText(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    _ => string.Empty,
                };
            }
            if (e.TryGetProperty("threshold", out var t) && t.ValueKind == JsonValueKind.Number)
                return t.GetRawText();
            return string.Empty;
        }

        private static string Str(string? s) => JsonSerializer.Serialize(s ?? string.Empty);

        // ==================== 值文本 ↔ 编辑器控件（纯函数，可无窗口验证）====================

        /// <summary>向量分量标签（0=X / 1=Y / 2=Z / 3=W；越界返回空串）。</summary>
        /// <param name="index">分量下标。</param>
        public static string ComponentLabel(int index) => index switch
        {
            0 => "X",
            1 => "Y",
            2 => "Z",
            3 => "W",
            _ => string.Empty,
        };

        /// <summary>
        /// 解析向量值文本（<c>1,2</c> / <c>1,2,3</c> / <c>1,2,3,4</c>）到分量数组。
        /// 分量缺失按 0，多余忽略；<paramref name="text"/> 为空时全 0 且返回 true（= 合法空值）。
        /// </summary>
        /// <param name="text">值文本（可为 null）。</param>
        /// <param name="components">需要的分量数（2/3/4）。</param>
        /// <param name="values">目标数组（长度须 ≥ components）。</param>
        /// <returns>全部分量都能解析返回 true。</returns>
        public static bool TryParseVector(string? text, int components, Span<float> values)
        {
            for (int i = 0; i < components && i < values.Length; i++) values[i] = 0f;
            if (string.IsNullOrWhiteSpace(text)) return true;

            string[] parts = text!.Split(',');
            bool ok = true;
            for (int i = 0; i < components; i++)
            {
                if (i >= parts.Length) break;
                if (float.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture,
                        out float v))
                {
                    if (i < values.Length) values[i] = v;
                }
                else ok = false;
            }
            return ok;
        }

        /// <summary>格式化向量值文本（与 <see cref="TryParseVector"/> 互逆；空分量写 0）。</summary>
        /// <param name="values">分量数组。</param>
        /// <param name="components">写出的分量数。</param>
        public static string FormatVector(ReadOnlySpan<float> values, int components)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < components; i++)
            {
                if (i > 0) sb.Append(',');
                float v = i < values.Length ? values[i] : 0f;
                sb.Append(AnimationValueText.FormatNumber(v));
            }
            return sb.ToString();
        }

        /// <summary>解析布尔值文本（<c>true</c>/<c>false</c>，大小写不敏感；非法返回 false）。</summary>
        /// <param name="text">值文本。</param>
        /// <param name="value">解析结果。</param>
        public static bool TryParseBool(string? text, out bool value)
        {
            switch ((text ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "true": value = true; return true;
                case "false": value = false; return true;
                default: value = false; return false;
            }
        }
    }

    /// <summary>值文本格式化（与引擎 <c>AnimationValueParser</c> 同口径，避免两处小数格式分叉）。</summary>
    internal static class AnimationValueText
    {
        /// <summary>数值 → 文本（整数写整数；其余固定小数位并去尾零）。</summary>
        /// <param name="value">数值。</param>
        public static string FormatNumber(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return "0";
            if (MathF.Abs(value - MathF.Round(value)) < 0.000001f) return ((int)MathF.Round(value)).ToString(CultureInfo.InvariantCulture);
            return value.ToString("0.####", CultureInfo.InvariantCulture);
        }
    }
}
