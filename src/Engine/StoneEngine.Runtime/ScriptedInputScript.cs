using System;
using System.Collections.Generic;
using System.Text.Json;

namespace StoneEngine.Runtime
{
    /// <summary>
    /// Player 脚本化输入时间线（<c>--input-script</c>）：按帧注入鼠标位置/左键，
    /// 用于无人值守验证「UI 点击 → [EventCallback]」端到端链路。
    /// <para>
    /// JSON 格式（帧号从 0 开始，字段可选，按帧号排序后叠加）：
    /// <code>
    /// { "steps": [
    ///   { "frame": 10, "x": 100, "y": 200 },
    ///   { "frame": 15, "left": true },
    ///   { "frame": 17, "left": false }
    /// ] }
    /// </code>
    /// </para>
    /// <para>★ 纯解析/状态函数（无引擎依赖），ConsoleVerify 可直接断言。</para>
    /// </summary>
    public sealed class ScriptedInputScript
    {
        /// <summary>一条输入步骤（帧号 + 可选字段）。</summary>
        public sealed record Step(int Frame, int? X, int? Y, bool? Left);

        private readonly List<Step> _steps;

        private ScriptedInputScript(List<Step> steps) => _steps = steps;

        /// <summary>全部步骤（按帧号升序）。</summary>
        public IReadOnlyList<Step> Steps => _steps;

        /// <summary>最后一条步骤的帧号（空脚本 = 0）。</summary>
        public int LastFrame => _steps.Count == 0 ? 0 : _steps[^1].Frame;

        /// <summary>解析脚本 JSON；失败返回 false 并给出原因。</summary>
        public static bool TryParse(string? json, out ScriptedInputScript? script, out string error)
        {
            script = null;
            error = string.Empty;
            if (string.IsNullOrWhiteSpace(json))
            {
                error = "输入脚本为空。";
                return false;
            }
            try
            {
                using JsonDocument doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("steps", out JsonElement steps)
                    || steps.ValueKind != JsonValueKind.Array)
                {
                    error = "输入脚本缺少 steps 数组。";
                    return false;
                }
                var parsed = new List<Step>();
                foreach (JsonElement item in steps.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object
                        || !item.TryGetProperty("frame", out JsonElement frameElement)
                        || !frameElement.TryGetInt32(out int frame) || frame < 0)
                    {
                        error = "输入脚本的步骤必须带非负整数 frame。";
                        return false;
                    }
                    int? x = item.TryGetProperty("x", out JsonElement xe) && xe.TryGetInt32(out int xv) ? xv : null;
                    int? y = item.TryGetProperty("y", out JsonElement ye) && ye.TryGetInt32(out int yv) ? yv : null;
                    bool? left = item.TryGetProperty("left", out JsonElement le)
                        ? le.ValueKind == JsonValueKind.True
                        : null;
                    parsed.Add(new Step(frame, x, y, left));
                }
                parsed.Sort((a, b) => a.Frame.CompareTo(b.Frame));
                script = new ScriptedInputScript(parsed);
                return true;
            }
            catch (Exception ex)
            {
                error = $"输入脚本解析失败：{ex.GetType().Name}: {ex.Message}";
                return false;
            }
        }

        /// <summary>
        /// 取某帧生效的输入状态：从前往后叠加 <c>Frame &lt;= frame</c> 的步骤；
        /// 未覆盖的字段用 <paramref name="fallback"/>（通常是设备真实状态）。
        /// </summary>
        public (int X, int Y, bool Left) StateAt(int frame, int fallbackX, int fallbackY, bool fallbackLeft)
        {
            int x = fallbackX, y = fallbackY;
            bool left = fallbackLeft;
            foreach (Step step in _steps)
            {
                if (step.Frame > frame) break;
                if (step.X.HasValue) x = step.X.Value;
                if (step.Y.HasValue) y = step.Y.Value;
                if (step.Left.HasValue) left = step.Left.Value;
            }
            return (x, y, left);
        }
    }
}
