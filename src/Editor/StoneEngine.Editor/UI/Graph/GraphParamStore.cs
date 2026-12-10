using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace StoneEngine.Editor.UI.Graph
{
    /// <summary>
    /// <b>节点/连线的参数存储</b>：把参数以「扁平 JSON 对象」形式存进 <c>Payload</c> 文本。
    /// <para>
    /// 全部值以<b>字符串</b>存放（面板按 schema 做类型转换）——这样通用层无需理解各域的类型系统，
    /// 且旧档缺键时天然回退到 schema 默认值。
    /// <b>纯函数，可无窗口验证</b>。
    /// </para>
    /// </summary>
    public static class GraphParamStore
    {
        /// <summary>读取参数（缺键/空载荷/JSON 非法 ⇒ 返回 <paramref name="fallback"/>）。</summary>
        public static string Get(string? payload, string key, string fallback = "")
        {
            if (string.IsNullOrEmpty(payload) || string.IsNullOrEmpty(key)) return fallback;
            try
            {
                using var doc = JsonDocument.Parse(payload);
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return fallback;
                if (!doc.RootElement.TryGetProperty(key, out var v)) return fallback;
                return v.ValueKind switch
                {
                    JsonValueKind.String => v.GetString() ?? fallback,
                    JsonValueKind.Number => v.GetRawText(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    _ => fallback,
                };
            }
            catch
            {
                return fallback;
            }
        }

        /// <summary>写入参数（保留载荷中的其它键；载荷为空/非法时新建对象）。</summary>
        public static string Set(string? payload, string key, string value)
        {
            var map = ToMap(payload);
            map[key] = value ?? string.Empty;
            return ToJson(map);
        }

        /// <summary>移除参数（键不存在时原样返回）。</summary>
        public static string Remove(string? payload, string key)
        {
            var map = ToMap(payload);
            if (!map.Remove(key)) return payload ?? string.Empty;
            return ToJson(map);
        }

        /// <summary>载荷 → 键值表（非法 JSON 视为空表）。</summary>
        public static Dictionary<string, string> ToMap(string? payload)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(payload)) return map;
            try
            {
                using var doc = JsonDocument.Parse(payload);
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return map;
                foreach (var prop in doc.RootElement.EnumerateObject())
                {
                    map[prop.Name] = prop.Value.ValueKind switch
                    {
                        JsonValueKind.String => prop.Value.GetString() ?? string.Empty,
                        JsonValueKind.Number => prop.Value.GetRawText(),
                        JsonValueKind.True => "true",
                        JsonValueKind.False => "false",
                        _ => string.Empty,
                    };
                }
            }
            catch
            {
                // 非法载荷 ⇒ 视作空（不抛异常，保证编辑器不因坏档崩溃）
            }
            return map;
        }

        /// <summary>键值表 → 载荷 JSON（键排序，保证输出稳定、便于 diff 与版本对比）。</summary>
        public static string ToJson(Dictionary<string, string> map)
        {
            if (map == null || map.Count == 0) return string.Empty;
            var keys = new List<string>(map.Keys);
            keys.Sort(StringComparer.Ordinal);
            var sb = new StringBuilder("{");
            for (int i = 0; i < keys.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(JsonSerializer.Serialize(keys[i]));
                sb.Append(':');
                sb.Append(JsonSerializer.Serialize(map[keys[i]] ?? string.Empty));
            }
            sb.Append('}');
            return sb.ToString();
        }

        // —— 类型化读取（面板用；非法值回退默认）——

        /// <summary>读 Bool。</summary>
        public static bool GetBool(string? payload, string key, bool fallback = false)
            => Get(payload, key, fallback ? "true" : "false") == "true";

        /// <summary>读 Int。</summary>
        public static int GetInt(string? payload, string key, int fallback = 0)
            => int.TryParse(Get(payload, key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;

        /// <summary>读 Float。</summary>
        public static float GetFloat(string? payload, string key, float fallback = 0f)
            => float.TryParse(Get(payload, key), NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;

        /// <summary>写数值（InvariantCulture，避免区域设置影响落盘）。</summary>
        public static string SetNumber(string? payload, string key, float value)
            => Set(payload, key, value.ToString("0.###", CultureInfo.InvariantCulture));

        /// <summary>写整数。</summary>
        public static string SetNumber(string? payload, string key, int value)
            => Set(payload, key, value.ToString(CultureInfo.InvariantCulture));

        /// <summary>写布尔。</summary>
        public static string SetBool(string? payload, string key, bool value)
            => Set(payload, key, value ? "true" : "false");
    }
}
