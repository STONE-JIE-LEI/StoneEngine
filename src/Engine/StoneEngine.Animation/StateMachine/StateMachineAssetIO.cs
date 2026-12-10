using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace StoneEngine.Animation
{
    /// <summary>
    /// <b>状态机编辑器布局</b>（节点坐标）：仅编辑器使用，<b>不进入运行时类型</b>——
    /// 以 <c>layout</c> 段外挂在 .asm 中，从而保证运行时数据结构干净、可复用。
    /// </summary>
    public sealed class StateMachineLayout
    {
        /// <summary>状态名 → 画布坐标。</summary>
        public Dictionary<string, (float X, float Y)> Positions { get; }
            = new Dictionary<string, (float X, float Y)>(StringComparer.Ordinal);

        /// <summary>读取坐标（不存在返回 false）。</summary>
        public bool TryGet(string stateName, out float x, out float y)
        {
            if (Positions.TryGetValue(stateName, out var p)) { x = p.X; y = p.Y; return true; }
            x = 0f;
            y = 0f;
            return false;
        }

        /// <summary>写入/更新坐标。</summary>
        public void Set(string stateName, float x, float y) => Positions[stateName] = (x, y);

        /// <summary>移除坐标（状态被删除时）。</summary>
        public void Remove(string stateName) => Positions.Remove(stateName);
    }

    /// <summary>
    /// <b>动画状态机资产 IO（.asm）</b>：运行时 <see cref="AnimationStateMachine"/> ↔ JSON，含编辑器布局外挂段。
    /// <para>
    /// 与 <c>.anim</c> / 图文档同一套约定：<b>手写 JSON</b>（首行 <c>version</c>、camelCase、缺省字段不写）、
    /// <b>宽容加载</b>（缺字段回退、非法项跳过并写入 warnings，绝不抛异常以免坏档导致装配中断）。
    /// 另含「条件 / 参数表」的<b>文本语法</b>互转（编辑器侧编辑用）——全部为纯函数，可无窗口验证。
    /// </para>
    /// </summary>
    public static class StateMachineAssetIO
    {
        /// <summary>当前格式版本。</summary>
        /// <remarks>
        /// v2：过渡新增 <c>logic</c>（AND/OR 组合逻辑）；条件新增 <c>valueType</c>（比较值类型）与
        /// <c>value</c>（Bool / String / Vector 的比较值文本），数值类型继续用 <c>threshold</c>。
        /// v3：条件新增 <c>kind: "Event"</c> —— <b>动画事件条件</b>，用
        /// <c>scope</c>（SourceState 前置 / Current 当前）+ <c>event</c>（ClipStarted / ClipFinished /
        /// ClipLooped / NamedClipEvent，命名事件另带 <c>eventName</c>）表达，不需要 <c>param</c>。
        /// v4：参数类型新增 <c>String</c> / <c>Vector2</c> / <c>Vector3</c> / <c>Vector4</c>
        /// （默认值分别走 <c>defaultString</c> 与 <c>defaultVector</c> 数组）；条件新增
        /// <c>kind: "Trigger"</c>（触发器条件：显式声明"一次性事件"，与布尔比较区分开）。
        /// v1 / v2 / v3 文件无需迁移——缺字段按旧语义回退（缺 <c>kind</c> = 参数条件）。
        /// </remarks>
        public const int CurrentVersion = 4;

        // ==================== 保存 ====================

        /// <summary>序列化为 .asm JSON。</summary>
        /// <param name="machine">状态机（运行时结构）。</param>
        /// <param name="layout">编辑器布局（可为 null）。</param>
        public static string ToJson(AnimationStateMachine machine, StateMachineLayout? layout = null)
        {
            if (machine == null) throw new ArgumentNullException(nameof(machine));

            var sb = new StringBuilder();
            sb.Append("{\n  \"version\": ").Append(CurrentVersion);
            sb.Append(",\n  \"name\": ").Append(Str(machine.Name));
            sb.Append(",\n  \"defaultState\": ").Append(Str(machine.DefaultState));

            // parameters
            sb.Append(",\n  \"parameters\": [");
            for (int i = 0; i < machine.Parameters.Count; i++)
            {
                var p = machine.Parameters[i];
                if (i > 0) sb.Append(',');
                sb.Append("\n    {");
                sb.Append("\"name\": ").Append(Str(p.Name));
                sb.Append(", \"type\": ").Append(Str(p.Type.ToString()));
                switch (p.Type)
                {
                    case AnimationParameterType.Float:
                        if (MathF.Abs(p.DefaultFloat) > 0.000001f)
                            sb.Append(", \"defaultFloat\": ").Append(Num(p.DefaultFloat));
                        break;
                    case AnimationParameterType.Int:
                        if (p.DefaultInt != 0) sb.Append(", \"defaultInt\": ").Append(p.DefaultInt);
                        break;
                    case AnimationParameterType.Bool:
                    case AnimationParameterType.Trigger:
                        if (p.DefaultBool) sb.Append(", \"defaultBool\": true");
                        break;
                    case AnimationParameterType.String:
                        if (!string.IsNullOrEmpty(p.DefaultString))
                            sb.Append(", \"defaultString\": ").Append(Str(p.DefaultString));
                        break;
                    case AnimationParameterType.Vector2:
                    case AnimationParameterType.Vector3:
                    case AnimationParameterType.Vector4:
                    {
                        // 非零才写（缺省 = 零向量），与其余类型的"省略默认值"约定一致
                        int n = AnimationParameterTypes.ComponentCount(p.Type);
                        bool any = false;
                        for (int k = 0; k < n; k++) any |= MathF.Abs(p.GetDefaultComponent(k)) > 0.000001f;
                        if (any)
                        {
                            sb.Append(", \"defaultVector\": [");
                            for (int c = 0; c < n; c++)
                            {
                                if (c > 0) sb.Append(", ");
                                sb.Append(Num(p.GetDefaultComponent(c)));
                            }
                            sb.Append(']');
                        }
                        break;
                    }
                }
                sb.Append('}');
            }
            sb.Append(machine.Parameters.Count > 0 ? "\n  ]" : "]");

            // states
            sb.Append(",\n  \"states\": [");
            for (int i = 0; i < machine.States.Count; i++)
            {
                var s = machine.States[i];
                if (i > 0) sb.Append(',');
                sb.Append("\n    {");
                sb.Append("\"name\": ").Append(Str(s.Name));
                sb.Append(", \"clip\": ").Append(Str(s.ClipName));
                if (MathF.Abs(s.Speed - 1f) > 0.000001f) sb.Append(", \"speed\": ").Append(Num(s.Speed));
                if (!s.RestartOnEnter) sb.Append(", \"restartOnEnter\": false");
                sb.Append('}');
            }
            sb.Append(machine.States.Count > 0 ? "\n  ]" : "]");

            // transitions
            sb.Append(",\n  \"transitions\": [");
            for (int i = 0; i < machine.Transitions.Count; i++)
            {
                var t = machine.Transitions[i];
                if (i > 0) sb.Append(',');
                sb.Append("\n    {");
                sb.Append("\"from\": ").Append(Str(t.FromState));
                sb.Append(", \"to\": ").Append(Str(t.ToState));
                if (t.FromAnyState) sb.Append(", \"fromAnyState\": true");
                if (t.HasExitTime)
                {
                    sb.Append(", \"hasExitTime\": true");
                    if (MathF.Abs(t.ExitTime - 1f) > 0.000001f) sb.Append(", \"exitTime\": ").Append(Num(t.ExitTime));
                }
                if (MathF.Abs(t.Duration) > 0.000001f) sb.Append(", \"duration\": ").Append(Num(t.Duration));
                if (t.CanTransitionToSelf) sb.Append(", \"canTransitionToSelf\": true");
                if (t.Logic != AnimationLogicMode.All) sb.Append(", \"logic\": ").Append(Str(t.Logic.ToString()));
                if (t.Conditions.Count > 0)
                {
                    sb.Append(", \"conditions\": [");
                    for (int c = 0; c < t.Conditions.Count; c++)
                        WriteCondition(sb, t.Conditions[c], comma: c > 0);
                    sb.Append(']');
                }
                sb.Append('}');
            }
            sb.Append(machine.Transitions.Count > 0 ? "\n  ]" : "]");

            // layout（编辑器外挂段；仅编辑器使用）
            if (layout != null && layout.Positions.Count > 0)
            {
                sb.Append(",\n  \"layout\": {");
                bool first = true;
                foreach (var kv in layout.Positions)
                {
                    if (!first) sb.Append(',');
                    first = false;
                    sb.Append("\n    ").Append(Str(kv.Key)).Append(": {");
                    sb.Append("\"x\": ").Append(Num(kv.Value.X));
                    sb.Append(", \"y\": ").Append(Num(kv.Value.Y));
                    sb.Append('}');
                }
                sb.Append("\n  }");
            }

            sb.Append("\n}\n");
            return sb.ToString();
        }

        /// <summary>
        /// 写入文件（<b>UTF-8 无 BOM</b>）。
        /// ★ 切勿传 <c>Encoding.UTF8</c>：那会写入 BOM（EF BB BF），而装载路径是
        /// <c>Load&lt;byte[]&gt;</c> + <c>Encoding.UTF8.GetString</c>（不剥 BOM）⇒ 字符串以 U+FEFF 开头，
        /// <c>JsonDocument.Parse</c> 会报 “'0xEF' is an invalid start of a value”（已报并修复）。
        /// </summary>
        public static void SaveToFile(string path, AnimationStateMachine machine, StateMachineLayout? layout = null)
            => System.IO.File.WriteAllText(path, ToJson(machine, layout));

        // ==================== 加载 ====================

        /// <summary>从文件读取（宽容：失败返回空状态机并写 warnings）。</summary>
        public static AnimationStateMachine LoadFromFile(string path, string fallbackName = "",
            List<string>? warnings = null, StateMachineLayout? layoutOut = null)
        {
            try
            {
                if (!System.IO.File.Exists(path))
                {
                    warnings?.Add($"[StateMachine] 文件不存在：{path}");
                    return new AnimationStateMachine { Name = fallbackName };
                }
                return LoadFromJson(System.IO.File.ReadAllText(path), fallbackName, warnings, layoutOut);
            }
            catch (Exception ex)
            {
                warnings?.Add($"[StateMachine] 读取失败（{ex.GetType().Name}: {ex.Message}）");
                return new AnimationStateMachine { Name = fallbackName };
            }
        }

        /// <summary>
        /// 从 JSON 加载（<b>宽容</b>：缺字段回退、非法项跳过并记 warnings）。
        /// </summary>
        /// <param name="json">JSON 文本。</param>
        /// <param name="fallbackName">缺 name 时的回退名（通常是资产名）。</param>
        /// <param name="warnings">告警收集（可为 null）。</param>
        /// <param name="layoutOut">非 null 时填充布局。</param>
        public static AnimationStateMachine LoadFromJson(string json, string fallbackName = "",
            List<string>? warnings = null, StateMachineLayout? layoutOut = null)
        {
            var machine = new AnimationStateMachine { Name = fallbackName };
            if (string.IsNullOrWhiteSpace(json)) return machine;

            // ★ 容忍 UTF-8 BOM：经 Load<byte[]> + Encoding.UTF8.GetString 转码的字符串会以 U+FEFF 开头，
            //   JsonDocument.Parse 会直接抛 JsonReaderException（"'0xEF' is an invalid start of a value"）。
            //   这里统一剥离，保证历史文件（曾带 BOM 保存的 .asm）仍可加载。
            json = json.TrimStart('\uFEFF');

            JsonDocument parsed;
            try
            {
                parsed = JsonDocument.Parse(json);
            }
            catch (Exception ex)
            {
                warnings?.Add($"[StateMachine] JSON 解析失败（{ex.GetType().Name}: {ex.Message}）");
                return machine;
            }

            using (parsed)
            {
                var root = parsed.RootElement;

                if (root.TryGetProperty("version", out var ver) && ver.TryGetInt32(out int version)
                    && version > CurrentVersion)
                    warnings?.Add($"[StateMachine] 文件版本 {version} 高于当前支持的 {CurrentVersion}（按当前规则尽力读取）");

                machine.Name = GetString(root, "name", fallbackName);
                machine.DefaultState = GetString(root, "defaultState");

                if (root.TryGetProperty("parameters", out var parameters) && parameters.ValueKind == JsonValueKind.Array)
                {
                    foreach (var p in parameters.EnumerateArray())
                    {
                        string name = GetString(p, "name");
                        if (string.IsNullOrEmpty(name)) { warnings?.Add("[StateMachine] 参数缺 name，已跳过"); continue; }
                        var type = ParseEnum(GetString(p, "type", "Float"), AnimationParameterType.Float);
                        var parameter = new AnimationParameter(name, type)
                        {
                            DefaultFloat = GetFloat(p, "defaultFloat"),
                            DefaultInt = GetInt(p, "defaultInt"),
                            DefaultBool = GetBool(p, "defaultBool"),
                            DefaultString = GetString(p, "defaultString"),
                        };
                        // 向量默认值：按类型分量数读；分量不足按 0，多余忽略（宽容）
                        int want = AnimationParameterTypes.ComponentCount(type);
                        if (want > 0 && p.TryGetProperty("defaultVector", out var dv)
                            && dv.ValueKind == JsonValueKind.Array)
                        {
                            int i = 0;
                            foreach (var comp in dv.EnumerateArray())
                            {
                                if (i >= want) break;
                                if (comp.ValueKind == JsonValueKind.Number
                                    && comp.TryGetSingle(out float value))
                                    parameter.SetDefaultComponent(i, value);
                                i++;
                            }
                            if (i < want)
                                warnings?.Add($"[StateMachine] 参数「{name}」的 defaultVector 只有 {i} 个分量" +
                                              $"（{type} 需要 {want} 个，缺的按 0）");
                        }
                        machine.AddParameter(parameter);
                    }
                }

                if (root.TryGetProperty("states", out var states) && states.ValueKind == JsonValueKind.Array)
                {
                    foreach (var s in states.EnumerateArray())
                    {
                        string name = GetString(s, "name");
                        if (string.IsNullOrEmpty(name)) { warnings?.Add("[StateMachine] 状态缺 name，已跳过"); continue; }
                        machine.AddState(new AnimationState
                        {
                            Name = name,
                            ClipName = GetString(s, "clip"),
                            Speed = GetFloat(s, "speed", 1f),
                            RestartOnEnter = GetBool(s, "restartOnEnter", true),
                        });
                    }
                }

                if (root.TryGetProperty("transitions", out var transitions) && transitions.ValueKind == JsonValueKind.Array)
                {
                    foreach (var t in transitions.EnumerateArray())
                    {
                        string to = GetString(t, "to");
                        bool fromAny = GetBool(t, "fromAnyState");
                        string from = GetString(t, "from");
                        if (string.IsNullOrEmpty(to))
                        {
                            warnings?.Add("[StateMachine] 过渡缺 to，已跳过");
                            continue;
                        }
                        if (!fromAny && string.IsNullOrEmpty(from))
                        {
                            warnings?.Add($"[StateMachine] 过渡 {to} 缺 from（且非 fromAnyState），已跳过");
                            continue;
                        }
                        var transition = new AnimationTransition(from, to)
                        {
                            FromAnyState = fromAny,
                            HasExitTime = GetBool(t, "hasExitTime"),
                            ExitTime = GetFloat(t, "exitTime", 1f),
                            Duration = GetFloat(t, "duration"),
                            CanTransitionToSelf = GetBool(t, "canTransitionToSelf"),
                            Logic = ParseEnum(GetString(t, "logic", "All"), AnimationLogicMode.All),
                        };
                        if (t.TryGetProperty("conditions", out var conds) && conds.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var c in conds.EnumerateArray())
                            {
                                var condition = ReadCondition(c, $"过渡 {from}->{to}", warnings);
                                if (condition.HasValue) transition.Conditions.Add(condition.Value);
                            }
                        }
                        machine.AddTransition(transition);
                    }
                }

                // —— 引用完整性检查（宽容：只告警，不阻止加载；剪辑存在性由装载期校验）——
                if (!string.IsNullOrEmpty(machine.DefaultState) && machine.GetState(machine.DefaultState) == null)
                    warnings?.Add($"[StateMachine] 初始状态「{machine.DefaultState}」不存在于状态列表");
                foreach (var tr in machine.Transitions)
                {
                    if (!tr.FromAnyState && machine.GetState(tr.FromState) == null)
                        warnings?.Add($"[StateMachine] 过渡引用了不存在的源状态「{tr.FromState}」");
                    if (machine.GetState(tr.ToState) == null)
                        warnings?.Add($"[StateMachine] 过渡引用了不存在的目标状态「{tr.ToState}」");
                    foreach (var cond in tr.Conditions)
                    {
                        // 事件条件不引用参数（它引用剪辑/事件），不参与"未定义参数"检查
                        if (cond.IsEvent) continue;
                        var declared = machine.GetParameter(cond.ParameterName);
                        if (declared == null)
                        {
                            warnings?.Add($"[StateMachine] 条件引用了未定义的参数「{cond.ParameterName}」");
                            continue;
                        }
                        // ★ 触发器条件引用的变量必须**声明为 Trigger**：写成布尔比较永远不命中
                        //   （触发器值不在布尔的存储里），这里显式告警而不是让它静默失效。
                        if (cond.IsTrigger && declared.Type != AnimationParameterType.Trigger)
                            warnings?.Add($"[StateMachine] 触发器条件引用的「{cond.ParameterName}」声明为 " +
                                          $"{declared.Type}（不是 trigger）⇒ 运行期永远不会命中");
                        // 反向：把触发器变量写成布尔比较，同样永远不会命中（老档常见误用）
                        if (!cond.IsTrigger && !cond.IsEvent
                            && declared.Type == AnimationParameterType.Trigger)
                            warnings?.Add($"[StateMachine] 条件「{cond.ParameterName}」是 trigger 参数，却被写成" +
                                          $"普通比较（{cond.Mode}/{cond.ValueType}）⇒ 运行期永远不会命中；" +
                                          "请改成触发器条件（kind: Trigger）");
                    }
                }

                if (layoutOut != null && root.TryGetProperty("layout", out var layout)
                    && layout.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in layout.EnumerateObject())
                    {
                        float x = GetFloat(prop.Value, "x");
                        float y = GetFloat(prop.Value, "y");
                        layoutOut.Set(prop.Name, x, y);
                    }
                }
            }
            return machine;
        }

        // ==================== 条件结构 ↔ JSON（.asm 与编辑器载荷共用） ====================

        /// <summary>
        /// 写一条条件对象。
        /// <para>
        /// 数值类型（Float / Int）沿用 <c>threshold</c> 数值字段——v1 文件长这样，保持同形便于人工编辑；
        /// 其余类型写 <c>valueType</c> + <c>value</c>（字符串）。
        /// 旧式 <c>If</c> / <c>IfNot</c>（布尔 / 触发器）不写类型与值（其语义由 mode 本身决定）。
        /// </para>
        /// </summary>
        private static void WriteCondition(StringBuilder sb, in AnimationCondition condition, bool comma)
        {
            if (comma) sb.Append(',');
            // —— 动画事件条件：只写 kind / scope / event（+ 命名事件名）——
            //    不写 param/mode：它的语义完全由事件三要素决定，写空洞的默认值只会误导读档的人。
            if (condition.IsEvent)
            {
                sb.Append("{\"kind\": ").Append(Str(condition.Kind.ToString()));
                sb.Append(", \"scope\": ").Append(Str(condition.EventScope.ToString()));
                sb.Append(", \"event\": ").Append(Str(condition.Event.ToString()));
                if (condition.Event == AnimationBuiltinEvent.NamedClipEvent)
                    sb.Append(", \"eventName\": ").Append(Str(condition.EventName ?? string.Empty));
                sb.Append('}');
                return;
            }

            // —— 触发器条件（v4）：只写 kind + param ——
            //    与"布尔比较"区分开是重点：两者渲染出来都像"真/假"，但语义（一次性事件 vs 电平）完全不同。
            if (condition.IsTrigger)
            {
                sb.Append("{\"kind\": \"Trigger\"");
                sb.Append(", \"param\": ").Append(Str(condition.ParameterName));
                sb.Append('}');
                return;
            }

            sb.Append("{\"param\": ").Append(Str(condition.ParameterName));
            sb.Append(", \"mode\": ").Append(Str(condition.Mode.ToString()));
            if (AnimationConditionModes.IsTyped(condition.Mode))
            {
                sb.Append(", \"valueType\": ").Append(Str(condition.ValueType.ToString()));
                if (condition.IsNumeric)
                    sb.Append(", \"threshold\": ").Append(Num(condition.Threshold));
                else
                    sb.Append(", \"value\": ").Append(Str(condition.ValueText ?? string.Empty));
            }
            sb.Append('}');
        }

        /// <summary>
        /// 读一条条件对象（<b>宽容</b>：缺字段回退；缺 <c>param</c> 返回 null 并告警）。
        /// <para>
        /// 兼容路径：<c>valueType</c> 缺省 = Float（v1 语义）；数值条件只写了 <c>value</c> 时从文本回填
        /// <c>Threshold</c>，保证"两条读路径终值一致"。
        /// </para>
        /// <para>
        /// v3 新增：<c>kind: "Event"</c>（动画事件条件）—— 它<b>不需要 param</b>，
        /// 由 <c>scope</c> + <c>event</c>（+ 命名事件的 <c>eventName</c>）决定语义；
        /// 缺 <c>kind</c> 一律按 <c>Parameter</c> 解析（v1/v2 旧档零迁移）。
        /// </para>
        /// </summary>
        private static AnimationCondition? ReadCondition(JsonElement element, string context,
            List<string>? warnings)
        {
            // —— 动画事件条件（v3）——
            // ★ 落盘写的是枚举名（"AnimationEvent"，与 mode/valueType 同款）；这里同时接受
            //   手写档常用的短写 "Event"（宽容加载：写错不该静默变成"缺 param 的参数条件"）。
            var kind = ParseConditionKind(GetString(element, "kind"));

            // —— 触发器条件（v4）——
            if (kind == AnimationConditionKind.Trigger)
            {
                string triggerName = GetString(element, "param");
                if (string.IsNullOrEmpty(triggerName))
                {
                    warnings?.Add($"[StateMachine] {context} 的触发器条件缺 param，已跳过该条件");
                    return null;
                }
                return AnimationCondition.ForTrigger(triggerName);
            }

            if (kind == AnimationConditionKind.AnimationEvent)
            {
                var scope = ParseEnum(GetString(element, "scope", "SourceState"), AnimationEventScope.SourceState);
                var builtin = ParseEnum(GetString(element, "event", "ClipStarted"), AnimationBuiltinEvent.ClipStarted);
                if (builtin == AnimationBuiltinEvent.NamedClipEvent)
                {
                    string eventName = GetString(element, "eventName");
                    if (string.IsNullOrEmpty(eventName))
                    {
                        warnings?.Add($"[StateMachine] {context} 的命名剪辑事件条件缺 eventName，已跳过该条件");
                        return null;
                    }
                    return AnimationCondition.ForNamedEvent(scope, eventName);
                }
                return AnimationCondition.ForEvent(scope, builtin);
            }

            string paramName = GetString(element, "param");
            if (string.IsNullOrEmpty(paramName))
            {
                warnings?.Add($"[StateMachine] {context} 的条件缺 param，已跳过该条件");
                return null;
            }

            var mode = ParseEnum(GetString(element, "mode", "If"), AnimationConditionMode.If);
            var condition = new AnimationCondition(paramName, mode, GetFloat(element, "threshold"));
            if (!AnimationConditionModes.IsTyped(mode)) return condition;   // 旧式布尔 / 触发器

            condition.ValueType = ParseEnum(GetString(element, "valueType", "Float"), AnimationValueType.Float);
            string valueText = GetString(element, "value");
            condition.ValueText = valueText.Length > 0 ? valueText : null;

            if (condition.IsNumeric)
            {
                // 数值：threshold 为准；只写了 value 时回填，避免"读到 0"
                if (condition.ValueText != null
                    && AnimationValueParser.TryParseNumber(condition.ValueText, out float parsed))
                    condition.Threshold = parsed;
                return condition;
            }

            if (condition.ValueText == null)
            {
                warnings?.Add($"[StateMachine] {context} 的条件「{paramName}」缺少比较值" +
                              $"（类型 {condition.ValueType}，按空值处理）");
                condition.ValueText = string.Empty;
            }
            else if (condition.ValueType is AnimationValueType.Vector2 or AnimationValueType.Vector3
                     or AnimationValueType.Vector4)
            {
                Span<float> probe = stackalloc float[4];
                int need = AnimationValueParser.ComponentCount(condition.ValueType);
                if (!AnimationValueParser.TryParseVector(condition.ValueText, need, probe))
                    warnings?.Add($"[StateMachine] {context} 的条件「{paramName}」的值「{condition.ValueText}」" +
                                  $"不是 {need} 维向量（如 1,2），运行期不会命中");
            }
            return condition;
        }

        /// <summary>比较方式 → 运算符文本（编辑器「逻辑运算符」下拉的取值域）。</summary>
        /// <param name="mode">比较方式。</param>
        public static string OperatorText(AnimationConditionMode mode) => mode switch
        {
            AnimationConditionMode.Greater => ">",
            AnimationConditionMode.GreaterOrEqual => ">=",
            AnimationConditionMode.Less => "<",
            AnimationConditionMode.LessOrEqual => "<=",
            AnimationConditionMode.NotEquals => "!=",
            AnimationConditionMode.Equals => "==",
            AnimationConditionMode.If => "为真",
            _ => "为假",
        };

        /// <summary>运算符文本 → 比较方式（仅编辑器可选的 6 种；<c>为真 / 为假</c>不参与解析）。</summary>
        /// <param name="text">运算符文本，如 <c>&gt;=</c>。</param>
        /// <param name="mode">比较方式。</param>
        public static bool TryParseOperator(string? text, out AnimationConditionMode mode)
        {
            switch ((text ?? string.Empty).Trim())
            {
                case ">": mode = AnimationConditionMode.Greater; return true;
                case ">=": mode = AnimationConditionMode.GreaterOrEqual; return true;
                case "<": mode = AnimationConditionMode.Less; return true;
                case "<=": mode = AnimationConditionMode.LessOrEqual; return true;
                case "==": mode = AnimationConditionMode.Equals; return true;
                case "!=": mode = AnimationConditionMode.NotEquals; return true;
                default: mode = AnimationConditionMode.Equals; return false;
            }
        }

        /// <summary>
        /// 条件的比较值文本（编辑器「默认值」输入框的回显）：
        /// 数值取 <see cref="AnimationCondition.Threshold"/>，其余取 <see cref="AnimationCondition.ValueText"/>；
        /// 旧式 If / IfNot 回显 <c>true</c> / <c>false</c>；事件条件回显事件名（无比较值）。
        /// </summary>
        /// <param name="condition">条件。</param>
        public static string ConditionValueText(in AnimationCondition condition)
        {
            if (condition.IsEvent) return BuiltinEventText(condition.Event);
            if (condition.IsTrigger) return string.Empty;      // 触发器条件没有比较值
            if (!AnimationConditionModes.IsTyped(condition.Mode))
                return condition.Mode == AnimationConditionMode.If ? "true" : "false";
            return condition.IsNumeric
                ? AnimationValueParser.FormatNumber(condition.Threshold)
                : (condition.ValueText ?? string.Empty);
        }

        /// <summary>事件作用对象文本（编辑器下拉与展示共用）。</summary>
        /// <param name="scope">作用对象。</param>
        public static string EventScopeText(AnimationEventScope scope) => scope switch
        {
            AnimationEventScope.Current => "当前动画",
            _ => "前置动画",
        };

        /// <summary>内置事件文本（编辑器下拉与展示共用）。</summary>
        /// <param name="builtinEvent">内置事件。</param>
        public static string BuiltinEventText(AnimationBuiltinEvent builtinEvent) => builtinEvent switch
        {
            AnimationBuiltinEvent.ClipFinished => "剪辑结束",
            AnimationBuiltinEvent.ClipLooped => "循环一轮结束",
            AnimationBuiltinEvent.NamedClipEvent => "命名剪辑事件",
            _ => "剪辑开始",
        };

        /// <summary>作用对象文本 → 枚举（编辑器载荷解析；无法识别回退"前置动画"）。</summary>
        /// <param name="text">文本（如「当前动画」或枚举名 <c>Current</c>）。</param>
        public static AnimationEventScope ParseEventScope(string? text)
            => (text ?? string.Empty).Trim() switch
            {
                "当前动画" => AnimationEventScope.Current,
                "前置动画" => AnimationEventScope.SourceState,
                var t => ParseEnum(t, AnimationEventScope.SourceState),
            };

        /// <summary>内置事件文本 → 枚举（编辑器载荷解析；无法识别回退"剪辑开始"）。</summary>
        /// <param name="text">文本（如「剪辑结束」或枚举名 <c>ClipFinished</c>）。</param>
        public static AnimationBuiltinEvent ParseBuiltinEvent(string? text)
            => (text ?? string.Empty).Trim() switch
            {
                "剪辑开始" => AnimationBuiltinEvent.ClipStarted,
                "剪辑结束" => AnimationBuiltinEvent.ClipFinished,
                "循环一轮结束" => AnimationBuiltinEvent.ClipLooped,
                "命名剪辑事件" => AnimationBuiltinEvent.NamedClipEvent,
                var t => ParseEnum(t, AnimationBuiltinEvent.ClipStarted),
            };

        /// <summary>
        /// 单条条件的展示文本。
        /// <para>参数条件：<c>[变量名][运算符][值]</c>，如 <c>speed &gt;= 0.1</c>；</para>
        /// <para>事件条件：<c>[前置/当前动画][事件]</c>，如 <c>前置动画 剪辑结束</c>、<c>当前动画 事件(AttackEnd)</c>。</para>
        /// </summary>
        /// <param name="condition">条件。</param>
        public static string ConditionSummary(in AnimationCondition condition)
        {
            if (condition.IsEvent)
            {
                string scope = EventScopeText(condition.EventScope);
                if (condition.Event == AnimationBuiltinEvent.NamedClipEvent)
                    return $"{scope} 事件({condition.EventName ?? string.Empty})";
                return $"{scope} {BuiltinEventText(condition.Event)}";
            }

            // ★ 触发器条件与布尔条件必须一眼能区分：触发器的语义是"一次性事件"
            if (condition.IsTrigger) return $"触发器 {condition.ParameterName ?? string.Empty}";

            string name = condition.ParameterName ?? string.Empty;
            string value = ConditionValueText(condition);
            if (condition.Mode == AnimationConditionMode.If) return name;
            if (condition.Mode == AnimationConditionMode.IfNot) return "!" + name;
            return $"{name} {OperatorText(condition.Mode)} {value}";
        }

        // ==================== 参数表文本 ↔ 结构 ====================

        /// <summary>
        /// 参数表 → 文本（每行：<c>名字: 类型 = 默认值</c>）。
        /// <para>类型：<c>float / int / bool / trigger / string / vector2 / vector3 / vector4</c>；
        /// 默认值：数值直接写，布尔写 <c>true</c>/<c>false</c>，字符串原样（不含换行），
        /// 向量写 <c>1,2</c> / <c>1,2,3</c> / <c>1,2,3,4</c>；触发器不写默认值。</para>
        /// </summary>
        public static string FormatParameters(IReadOnlyList<AnimationParameter>? parameters)
        {
            if (parameters == null || parameters.Count == 0) return string.Empty;
            var sb = new StringBuilder();
            for (int i = 0; i < parameters.Count; i++)
            {
                var p = parameters[i];
                if (i > 0) sb.Append('\n');
                sb.Append(p.Name).Append(": ").Append(p.Type.ToString().ToLowerInvariant());
                switch (p.Type)
                {
                    case AnimationParameterType.Float:
                        sb.Append(" = ").Append(Num(p.DefaultFloat));
                        break;
                    case AnimationParameterType.Int:
                        sb.Append(" = ").Append(p.DefaultInt.ToString(CultureInfo.InvariantCulture));
                        break;
                    case AnimationParameterType.Bool:
                        sb.Append(" = ").Append(p.DefaultBool ? "true" : "false");
                        break;
                    case AnimationParameterType.String:
                        sb.Append(" = ").Append(p.DefaultString ?? string.Empty);
                        break;
                    case AnimationParameterType.Vector2:
                    case AnimationParameterType.Vector3:
                    case AnimationParameterType.Vector4:
                    {
                        int n = AnimationParameterTypes.ComponentCount(p.Type);
                        sb.Append(" = ");
                        for (int c = 0; c < n; c++)
                        {
                            if (c > 0) sb.Append(',');
                            sb.Append(Num(p.GetDefaultComponent(c)));
                        }
                        break;
                    }
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// 参数表文本 → 结构（每行：<c>名字: 类型 [= 默认值]</c>；类型 float/int/bool/trigger，大小写不敏感）。
        /// 非法行跳过并写入 <paramref name="warnings"/>。
        /// </summary>
        public static List<AnimationParameter> ParseParameters(string? text, List<string>? warnings = null)
        {
            var result = new List<AnimationParameter>();
            if (string.IsNullOrWhiteSpace(text)) return result;

            foreach (var rawLine in text.Split('\n'))
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;

                int colon = line.IndexOf(':');
                if (colon <= 0)
                {
                    warnings?.Add($"[StateMachine] 参数行「{line}」缺少「名字: 类型」，已跳过");
                    continue;
                }
                string name = line.Substring(0, colon).Trim();
                string rest = line.Substring(colon + 1).Trim();

                string typeText = rest;
                string defaultText = string.Empty;
                int eq = rest.IndexOf('=');
                if (eq >= 0)
                {
                    typeText = rest.Substring(0, eq).Trim();
                    defaultText = rest.Substring(eq + 1).Trim();
                }

                var type = typeText.ToLowerInvariant() switch
                {
                    "float" => AnimationParameterType.Float,
                    "int" => AnimationParameterType.Int,
                    "bool" => AnimationParameterType.Bool,
                    "trigger" => AnimationParameterType.Trigger,
                    "string" => AnimationParameterType.String,
                    "vector2" => AnimationParameterType.Vector2,
                    "vector3" => AnimationParameterType.Vector3,
                    "vector4" => AnimationParameterType.Vector4,
                    _ => (AnimationParameterType?)null,
                };
                if (type == null)
                {
                    warnings?.Add($"[StateMachine] 参数行「{line}」的类型「{typeText}」无法识别，已跳过");
                    continue;
                }
                if (name.Length == 0)
                {
                    warnings?.Add($"[StateMachine] 参数行「{line}」缺少参数名，已跳过");
                    continue;
                }

                var parameter = new AnimationParameter(name, type.Value);
                switch (type.Value)
                {
                    case AnimationParameterType.Float:
                        if (float.TryParse(defaultText, NumberStyles.Float, CultureInfo.InvariantCulture, out float f))
                            parameter.DefaultFloat = f;
                        break;
                    case AnimationParameterType.Int:
                        if (int.TryParse(defaultText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int iv))
                            parameter.DefaultInt = iv;
                        break;
                    case AnimationParameterType.Bool:
                        parameter.DefaultBool = string.Equals(defaultText, "true", StringComparison.OrdinalIgnoreCase);
                        break;
                    case AnimationParameterType.String:
                        parameter.DefaultString = defaultText;
                        break;
                    case AnimationParameterType.Vector2:
                    case AnimationParameterType.Vector3:
                    case AnimationParameterType.Vector4:
                    {
                        int want = AnimationParameterTypes.ComponentCount(type.Value);
                        string[] parts = defaultText.Split(',');
                        for (int c = 0; c < want; c++)
                        {
                            if (c >= parts.Length) break;
                            if (float.TryParse(parts[c].Trim(), NumberStyles.Float,
                                    CultureInfo.InvariantCulture, out float comp))
                                parameter.SetDefaultComponent(c, comp);
                        }
                        if (defaultText.Length > 0 && parts.Length != want)
                            warnings?.Add($"[StateMachine] 参数行「{line}」的向量默认值有 {parts.Length} 个分量" +
                                          $"（{type.Value} 需要 {want} 个，缺的按 0）");
                        break;
                    }
                }
                result.Add(parameter);
            }
            return result;
        }

        // ==================== 手写 JSON 小工具 ====================

        private static string Num(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        private static string Str(string? s) => JsonSerializer.Serialize(s ?? string.Empty);

        private static string GetString(JsonElement e, string name, string fallback = "")
            => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                ? (v.GetString() ?? fallback)
                : fallback;

        private static float GetFloat(JsonElement e, string name, float fallback = 0f)
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return fallback;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out float f)) return f;
            if (v.ValueKind == JsonValueKind.String
                && float.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
                return parsed;
            return fallback;
        }

        private static int GetInt(JsonElement e, string name, int fallback = 0)
            => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
               && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? i : fallback;

        private static bool GetBool(JsonElement e, string name, bool fallback = false)
            => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v)
               && (v.ValueKind == JsonValueKind.True || v.ValueKind == JsonValueKind.False) ? v.GetBoolean() : fallback;

        /// <summary>
        /// 条件种类文本 → 枚举：接受枚举名 <c>AnimationEvent</c> / <c>Parameter</c>，
        /// 也接受手写档常用的短写 <c>Event</c>；缺省 / 未知一律按参数条件（v1/v2 语义）。
        /// </summary>
        /// <param name="text">文本（缺省为空）。</param>
        public static AnimationConditionKind ParseConditionKind(string? text)
            => (text ?? string.Empty).Trim() switch
            {
                "Event" => AnimationConditionKind.AnimationEvent,      // 短写别名
                var t => ParseEnum(t, AnimationConditionKind.Parameter),
            };

        /// <summary>条件种类文本（编辑器展示与下拉取值域；与枚举名一致）。</summary>
        /// <param name="kind">条件种类。</param>
        public static string ConditionKindText(AnimationConditionKind kind) => kind.ToString();

        private static T ParseEnum<T>(string text, T fallback) where T : struct
            => Enum.TryParse<T>(text, ignoreCase: true, out var value) ? value : fallback;
    }
}
