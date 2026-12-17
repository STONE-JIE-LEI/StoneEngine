using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Xna.Framework;

namespace StoneEngine.AI
{
    /// <summary>
    /// <b>AI 状态机资产 IO（.aifsm）</b>：<see cref="AIStateMachine"/> ↔ UTF-8 JSON。
    /// <para>格式（format 1，字段名严格按契约）：</para>
    /// <code>
    /// {
    ///   "format": 1,
    ///   "name": "Guard",
    ///   "initialState": "Patrol",
    ///   "parameters": [ { "name": "targetVisible", "type": "Bool", "default": "false" } ],
    ///   "states": [ { "name": "Patrol", "tag": "patrol" } ],
    ///   "transitions": [
    ///     { "from": "Patrol", "to": "Chase", "logic": "All", "priority": 0, "minimumDuration": 0.0,
    ///       "conditions": [ { "key": "targetVisible", "op": "Eq", "value": "true" } ] }
    ///   ],
    ///   "layout": [ { "state": "Patrol", "x": 120.0, "y": 80.0 }, { "state": "*", "x": 0.0, "y": 0.0 } ]
    /// }
    /// </code>
    /// <para>
    /// 写入：<c>type</c> 写枚举名（Bool/Float/Int/String）；<c>logic</c> 写 All/Any；
    /// <c>op</c> 写契约短名（Eq/Neq/Gt/Gte/Lt/Lte/IsTrue/IsFalse/IsSet/IsNotSet）；
    /// <c>default</c> 统一写字符串；除 <c>layout</c> 外的字段总是写出（缺省值也写，便于人工编辑与往返一致）。
    /// </para>
    /// <para>
    /// <b>layout（可选，format 1 扩展字段）</b>：编辑器节点布局数组，项为
    /// <c>{ "state": "状态名" | "*", "x": 有限数值, "y": 有限数值 }</c>；<c>"*"</c> = 任意状态节点。
    /// 模型侧对应 <see cref="AIStateMachine.Layout"/>（<c>Dictionary&lt;string, Vector2&gt;</c>）。
    /// 缺省/空/仅含无效项时不写 <c>layout</c> 字段（旧文件往返不强制补空 layout）；
    /// 写出顺序：非 <c>"*"</c> 键按序数升序，然后 <c>"*"</c> 最后；空键与非有限坐标的项跳过不写。
    /// 读取：缺失/空数组/null ⇒ 空布局且不告警；非数组 ⇒ warning 忽略；非对象项/缺 state/缺 x 或 y/
    /// 坐标非数值或非有限 ⇒ 各写 warning 并跳过该项；重复 state ⇒ 保留先出现者 + warning 跳过后者；
    /// 未知状态与 <c>"*"</c> 一律保留、不告警；layout 不参与 <see cref="AIStateMachine.Validate"/> 与运行语义。
    /// </para>
    /// <para>
    /// 读取：<b>宽容</b>——缺字段按默认值、类型/运算符不可识别时回退并写 warning、
    /// 未知 From/To 的状态保留在模型中（运行时忽略）等；<c>op</c> 同时接受枚举全名，大小写不敏感；
    /// 只有不可恢复的错误（空文本/非法 JSON/根不是对象）才抛出 <see cref="FormatException"/>/<see cref="JsonException"/>。
    /// 所有结构/语义告警统一以 <c>[AIFSM]</c> 前缀写入 <c>warnings</c>。
    /// </para>
    /// </summary>
    public static class AIStateMachineAssetIO
    {
        /// <summary>当前支持的 .aifsm 格式版本（写入 <c>format</c> 字段；更高版本读取时告警但仍尽量解析）。</summary>
        public const int FormatVersion = 1;

        /// <summary>.aifsm 资产文件扩展名（含点）。</summary>
        public const string Extension = ".aifsm";

        // ==================== 保存 ====================

        /// <summary>
        /// 序列化为 .aifsm JSON 文本（UTF-8 无 BOM 的字符串；字段顺序与格式见类注释）。
        /// </summary>
        /// <param name="machine">状态机模型（不可为 null）。</param>
        /// <param name="name">覆盖写入的 <c>name</c> 字段；null 时使用 <see cref="AIStateMachine.Name"/>。</param>
        /// <param name="indented">true=缩进美化（默认）；false=紧凑单行。</param>
        public static string ToJson(AIStateMachine machine, string? name = null, bool indented = true)
        {
            if (machine == null) throw new ArgumentNullException(nameof(machine));

            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions
            {
                Indented = indented,
                // 中文/非 ASCII 原样输出（不转 \uXXXX），便于人工编辑与审查；JSON 仍然合法。
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            }))
            {
                writer.WriteStartObject();
                writer.WriteNumber("format", FormatVersion);
                writer.WriteString("name", name ?? machine.Name ?? string.Empty);
                writer.WriteString("initialState", machine.InitialState ?? string.Empty);

                // —— parameters ——
                writer.WriteStartArray("parameters");
                List<AIParameterDefinition> parameters = machine.Parameters;
                for (int i = 0; i < parameters.Count; i++)
                {
                    AIParameterDefinition? parameter = parameters[i];
                    if (parameter == null) continue;
                    writer.WriteStartObject();
                    writer.WriteString("name", parameter.Name ?? string.Empty);
                    writer.WriteString("type", parameter.Type.ToString());
                    writer.WriteString("default", parameter.DefaultValue ?? string.Empty);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();

                // —— states ——
                writer.WriteStartArray("states");
                List<AIStateDefinition> states = machine.States;
                for (int i = 0; i < states.Count; i++)
                {
                    AIStateDefinition? state = states[i];
                    if (state == null) continue;
                    writer.WriteStartObject();
                    writer.WriteString("name", state.Name ?? string.Empty);
                    writer.WriteString("tag", state.Tag ?? string.Empty);
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();

                // —— transitions ——
                writer.WriteStartArray("transitions");
                List<AIStateTransitionDefinition> transitions = machine.Transitions;
                for (int i = 0; i < transitions.Count; i++)
                {
                    AIStateTransitionDefinition? transition = transitions[i];
                    if (transition == null) continue;
                    writer.WriteStartObject();
                    writer.WriteString("from", transition.From ?? "*");
                    writer.WriteString("to", transition.To ?? string.Empty);
                    writer.WriteString("logic", transition.Logic.ToString());
                    writer.WriteNumber("priority", transition.Priority);
                    // NaN/Infinity 不是合法 JSON 数字：按 0（不限制）写出，避免保存抛异常。
                    writer.WriteNumber("minimumDuration",
                        float.IsFinite(transition.MinimumDuration) ? transition.MinimumDuration : 0f);
                    writer.WriteStartArray("conditions");
                    List<AICondition> conditions = transition.Conditions;
                    for (int c = 0; c < conditions.Count; c++)
                    {
                        AICondition? condition = conditions[c];
                        if (condition == null)
                        {
                            // 空条件项按「空 key」写出：读回后仍恒假，不会把 All 过渡意外变成无条件通过。
                            writer.WriteStartObject();
                            writer.WriteString("key", string.Empty);
                            writer.WriteString("op", "Eq");
                            writer.WriteString("value", string.Empty);
                            writer.WriteEndObject();
                            continue;
                        }
                        writer.WriteStartObject();
                        writer.WriteString("key", condition.Key ?? string.Empty);
                        writer.WriteString("op", OperatorShortName(condition.Operator));
                        writer.WriteString("value", condition.Value ?? string.Empty);
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }
                writer.WriteEndArray();

                // —— layout（可选编辑器布局：空布局不写；非 "*" 键按序数升序，然后 "*" 最后；
                //    空键/非有限坐标的项跳过，避免 WriteNumber 对 NaN/Infinity 抛异常）——
                List<KeyValuePair<string, Vector2>>? layoutItems = CollectLayoutForWrite(machine.Layout);
                if (layoutItems != null)
                {
                    writer.WriteStartArray("layout");
                    for (int i = 0; i < layoutItems.Count; i++)
                    {
                        KeyValuePair<string, Vector2> item = layoutItems[i];
                        writer.WriteStartObject();
                        writer.WriteString("state", item.Key);
                        writer.WriteNumber("x", item.Value.X);
                        writer.WriteNumber("y", item.Value.Y);
                        writer.WriteEndObject();
                    }
                    writer.WriteEndArray();
                }

                writer.WriteEndObject();
            }

            string text = Encoding.UTF8.GetString(stream.ToArray());
            if (indented) text += "\n";
            return text;
        }

        /// <summary>写入 .aifsm 文件（UTF-8 无 BOM；必要时自动创建父目录）。</summary>
        /// <param name="path">目标文件路径。</param>
        /// <param name="machine">状态机模型。</param>
        /// <param name="name">覆盖写入的 name 字段；null 时用模型 Name。</param>
        public static void SaveToFile(string path, AIStateMachine machine, string? name = null)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("状态机文件路径为空。", nameof(path));
            if (machine == null) throw new ArgumentNullException(nameof(machine));
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            // ★ 明确 UTF-8 无 BOM：读取路径可能是 Load<byte[]> + Encoding.UTF8.GetString（不剥 BOM）。
            File.WriteAllText(path, ToJson(machine, name), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        // ==================== 加载 ====================

        /// <summary>
        /// 从 JSON 文本解析 .aifsm（宽容：缺字段回退、非法项跳过或保留并写 warning）。
        /// 不可恢复（空文本/非法 JSON/根不是对象）时抛 <see cref="FormatException"/> 或 <see cref="JsonException"/>。
        /// 语义问题不会抛出：未知 From/To 保留在模型中，初始状态缺失/未知留给实例回退并在此写 warning。
        /// 可选 <c>layout</c> 同样宽容读取（非法项 warning 跳过；不参与 Validate/运行语义）。
        /// </summary>
        /// <param name="json">JSON 文本（可带 UTF-8 BOM）。</param>
        /// <param name="fallbackName">JSON 缺 <c>name</c> 或为空时的回退名（通常是资产名）。</param>
        /// <param name="warnings">告警收集（可为 null）。</param>
        public static AIStateMachine FromJson(string json, string? fallbackName = null, List<string>? warnings = null)
        {
            if (json == null) throw new FormatException("[AIFSM] JSON 文本为 null。");
            // ★ 容忍 UTF-8 BOM：经 Load<byte[]> + Encoding.UTF8.GetString 转码的字符串会以 U+FEFF 开头。
            json = json.TrimStart('\uFEFF');
            if (string.IsNullOrWhiteSpace(json)) throw new FormatException("[AIFSM] JSON 文本为空。");

            using var parsed = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
            });
            JsonElement root = parsed.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new FormatException("[AIFSM] 根节点必须是 JSON 对象。");

            var machine = new AIStateMachine();
            // name：缺失/空/空白都回退 fallbackName（与 NavGridAssetIO 的「空 name 视为缺失」口径一致）。
            string machineName = ReadString(root, "name", fallbackName ?? string.Empty, warnings, "状态机");
            if (string.IsNullOrWhiteSpace(machineName)) machineName = fallbackName ?? string.Empty;
            machine.Name = machineName;
            machine.InitialState = ReadString(root, "initialState", string.Empty, warnings, "状态机");
            ReadFormat(root, warnings);

            // —— parameters ——
            if (root.TryGetProperty("parameters", out JsonElement parametersEl))
            {
                if (parametersEl.ValueKind == JsonValueKind.Array)
                {
                    var seenParameters = new HashSet<string>(StringComparer.Ordinal);
                    int index = 0;
                    foreach (JsonElement p in parametersEl.EnumerateArray())
                    {
                        index++;
                        if (p.ValueKind != JsonValueKind.Object)
                        {
                            warnings?.Add($"[AIFSM] 第 {index} 个参数不是对象，已跳过");
                            continue;
                        }
                        string parameterName = ReadString(p, "name", string.Empty, warnings, $"第 {index} 个参数");
                        if (string.IsNullOrWhiteSpace(parameterName))
                        {
                            warnings?.Add($"[AIFSM] 第 {index} 个参数缺少 name，已跳过");
                            continue;
                        }

                        AIParameterType type = AIParameterType.Bool;
                        string typeText = ReadString(p, "type", string.Empty, warnings, $"参数「{parameterName}」");
                        if (string.IsNullOrWhiteSpace(typeText))
                        {
                            warnings?.Add($"[AIFSM] 参数「{parameterName}」缺少 type，按 Bool 处理");
                        }
                        else if (!TryParseParameterType(typeText, out type))
                        {
                            type = AIParameterType.Bool;
                            warnings?.Add($"[AIFSM] 参数「{parameterName}」的 type「{typeText}」无法识别，按 Bool 处理");
                        }

                        string defaultValue = ReadValueText(p, "default", warnings, $"参数「{parameterName}」");
                        if (type != AIParameterType.String) defaultValue = defaultValue.Trim();
                        if (!string.IsNullOrWhiteSpace(defaultValue)
                            && !AIParameterValueParser.TryParseDefault(type, defaultValue, out _))
                        {
                            warnings?.Add($"[AIFSM] 参数「{parameterName}」的默认值「{defaultValue}」无法解析为 {type}（运行时按类型默认值处理）");
                        }
                        if (!seenParameters.Add(parameterName))
                            warnings?.Add($"[AIFSM] 参数名重复：「{parameterName}」（全部保留，运行时以后写入者为准）");
                        machine.Parameters.Add(new AIParameterDefinition(parameterName, type, defaultValue));
                    }
                }
                else if (parametersEl.ValueKind != JsonValueKind.Null)
                {
                    warnings?.Add("[AIFSM] parameters 不是数组，已忽略");
                }
            }

            // —— states ——
            if (root.TryGetProperty("states", out JsonElement statesEl))
            {
                if (statesEl.ValueKind == JsonValueKind.Array)
                {
                    var seenStates = new HashSet<string>(StringComparer.Ordinal);
                    int index = 0;
                    foreach (JsonElement s in statesEl.EnumerateArray())
                    {
                        index++;
                        if (s.ValueKind != JsonValueKind.Object)
                        {
                            warnings?.Add($"[AIFSM] 第 {index} 个状态不是对象，已跳过");
                            continue;
                        }
                        string stateName = ReadString(s, "name", string.Empty, warnings, $"第 {index} 个状态");
                        if (string.IsNullOrWhiteSpace(stateName))
                        {
                            warnings?.Add($"[AIFSM] 第 {index} 个状态缺少 name，已跳过");
                            continue;
                        }
                        string tag = ReadString(s, "tag", string.Empty, warnings, $"状态「{stateName}」");
                        if (!seenStates.Add(stateName))
                            warnings?.Add($"[AIFSM] 状态名重复：「{stateName}」（全部保留，运行时以第一个为准）");
                        machine.States.Add(new AIStateDefinition(stateName, tag));
                    }
                }
                else if (statesEl.ValueKind != JsonValueKind.Null)
                {
                    warnings?.Add("[AIFSM] states 不是数组，已忽略");
                }
            }

            // —— transitions ——
            if (root.TryGetProperty("transitions", out JsonElement transitionsEl))
            {
                if (transitionsEl.ValueKind == JsonValueKind.Array)
                {
                    int index = 0;
                    foreach (JsonElement t in transitionsEl.EnumerateArray())
                    {
                        index++;
                        string transitionLabel = $"过渡 #{index}";
                        if (t.ValueKind != JsonValueKind.Object)
                        {
                            warnings?.Add($"[AIFSM] {transitionLabel}不是对象，已跳过");
                            continue;
                        }

                        // from：缺失/空/null = AnyState，统一记为 "*"（IsAnyState 为真）。
                        string from = ReadString(t, "from", "*", warnings, transitionLabel);
                        if (string.IsNullOrEmpty(from)) from = "*";
                        string to = ReadString(t, "to", string.Empty, warnings, transitionLabel);

                        var transition = new AIStateTransitionDefinition(from, to);

                        // logic：缺失 = All；All/Any 大小写不敏感；其它告警并按 All。
                        string logicText = ReadString(t, "logic", string.Empty, warnings, transitionLabel);
                        if (!string.IsNullOrWhiteSpace(logicText))
                        {
                            string trimmedLogic = logicText.Trim();
                            if (string.Equals(trimmedLogic, "All", StringComparison.OrdinalIgnoreCase))
                                transition.Logic = AIConditionLogic.All;
                            else if (string.Equals(trimmedLogic, "Any", StringComparison.OrdinalIgnoreCase))
                                transition.Logic = AIConditionLogic.Any;
                            else
                            {
                                transition.Logic = AIConditionLogic.All;
                                warnings?.Add($"[AIFSM] {transitionLabel}的 logic「{logicText}」无法识别，按 All 处理");
                            }
                        }

                        // priority：缺失 = 0；仅接受数字；非整数四舍五入并告警；其它类型告警并按 0。
                        if (t.TryGetProperty("priority", out JsonElement priorityEl)
                            && priorityEl.ValueKind != JsonValueKind.Null)
                        {
                            if (priorityEl.ValueKind == JsonValueKind.Number)
                            {
                                if (priorityEl.TryGetInt32(out int priorityValue))
                                {
                                    transition.Priority = priorityValue;
                                }
                                else if (priorityEl.TryGetDouble(out double priorityDouble)
                                         && !double.IsNaN(priorityDouble) && !double.IsInfinity(priorityDouble)
                                         && priorityDouble >= int.MinValue && priorityDouble <= int.MaxValue)
                                {
                                    transition.Priority = (int)Math.Round(priorityDouble, MidpointRounding.AwayFromZero);
                                    if (priorityDouble != Math.Truncate(priorityDouble))
                                        warnings?.Add($"[AIFSM] {transitionLabel}的 priority 不是整数（{priorityEl.GetRawText()}），" +
                                                      $"已四舍五入为 {transition.Priority}");
                                }
                                else
                                {
                                    warnings?.Add($"[AIFSM] {transitionLabel}的 priority 超出整数范围（{priorityEl.GetRawText()}），按 0 处理");
                                }
                            }
                            else
                            {
                                warnings?.Add($"[AIFSM] {transitionLabel}的 priority 类型无效（应为整数），按 0 处理");
                            }
                        }

                        // minimumDuration：缺失 = 0；仅接受数字；其它类型告警并按 0。
                        if (t.TryGetProperty("minimumDuration", out JsonElement durationEl)
                            && durationEl.ValueKind != JsonValueKind.Null)
                        {
                            if (durationEl.ValueKind == JsonValueKind.Number)
                            {
                                if (durationEl.TryGetSingle(out float durationValue))
                                    transition.MinimumDuration = durationValue;
                                else if (durationEl.TryGetDouble(out double durationDouble))
                                    transition.MinimumDuration = (float)durationDouble;
                                else
                                    warnings?.Add($"[AIFSM] {transitionLabel}的 minimumDuration 无效（{durationEl.GetRawText()}），按 0 处理");
                            }
                            else
                            {
                                warnings?.Add($"[AIFSM] {transitionLabel}的 minimumDuration 类型无效（应为数字），按 0 处理");
                            }
                        }

                        // conditions：缺失 = 空列表（无条件通过）；非数组告警并视为空。
                        if (t.TryGetProperty("conditions", out JsonElement conditionsEl))
                        {
                            if (conditionsEl.ValueKind == JsonValueKind.Array)
                            {
                                int conditionIndex = 0;
                                foreach (JsonElement c in conditionsEl.EnumerateArray())
                                {
                                    conditionIndex++;
                                    string conditionLabel = $"{transitionLabel}的第 {conditionIndex} 条条件";
                                    if (c.ValueKind != JsonValueKind.Object)
                                    {
                                        // 保留为「空 key」条件（运行时恒假），避免坏条件把 All 过渡变成无条件通过。
                                        warnings?.Add($"[AIFSM] {conditionLabel}不是对象，已按恒假条件保留");
                                        transition.Conditions.Add(new AICondition(string.Empty, AIConditionOperator.Equals, string.Empty));
                                        continue;
                                    }

                                    string key = ReadString(c, "key", string.Empty, warnings, conditionLabel);
                                    if (string.IsNullOrWhiteSpace(key))
                                    {
                                        warnings?.Add($"[AIFSM] {conditionLabel}缺少 key（运行时恒假；请在编辑器中补齐）");
                                    }

                                    AIConditionOperator op = AIConditionOperator.Equals;
                                    string opText = ReadString(c, "op", string.Empty, warnings, conditionLabel);
                                    if (string.IsNullOrWhiteSpace(opText))
                                    {
                                        warnings?.Add($"[AIFSM] {conditionLabel}缺少 op，按 Eq 处理");
                                    }
                                    else if (!TryParseOperator(opText, out op))
                                    {
                                        op = AIConditionOperator.Equals;
                                        warnings?.Add($"[AIFSM] {conditionLabel}的运算符「{opText}」无法识别，按 Eq 处理");
                                    }

                                    string value = ReadValueText(c, "value", warnings, conditionLabel);
                                    transition.Conditions.Add(new AICondition(key, op, value));
                                }
                            }
                            else if (conditionsEl.ValueKind != JsonValueKind.Null)
                            {
                                warnings?.Add($"[AIFSM] {transitionLabel}的 conditions 不是数组，已忽略（该过渡视为无条件）");
                            }
                        }

                        machine.Transitions.Add(transition);
                    }
                }
                else if (transitionsEl.ValueKind != JsonValueKind.Null)
                {
                    warnings?.Add("[AIFSM] transitions 不是数组，已忽略");
                }
            }

            // —— layout（可选编辑器布局；不参与 Validate/运行时；未知状态与 "*" 保留、不告警）——
            if (root.TryGetProperty("layout", out JsonElement layoutEl))
            {
                if (layoutEl.ValueKind == JsonValueKind.Array)
                {
                    int index = 0;
                    foreach (JsonElement item in layoutEl.EnumerateArray())
                    {
                        index++;
                        string layoutLabel = $"第 {index} 个布局项";
                        if (item.ValueKind != JsonValueKind.Object)
                        {
                            warnings?.Add($"[AIFSM] {layoutLabel}不是对象，已跳过");
                            continue;
                        }

                        // state：必须是非空字符串（"*" 表示任意状态节点）；未知状态名保留、不告警。
                        string stateKey = string.Empty;
                        if (item.TryGetProperty("state", out JsonElement stateEl) && stateEl.ValueKind == JsonValueKind.String)
                            stateKey = stateEl.GetString() ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(stateKey))
                        {
                            warnings?.Add($"[AIFSM] {layoutLabel}缺少有效的 state（需为非空字符串），已跳过");
                            continue;
                        }

                        // x / y：必须是有限数值（缺失/非数字/NaN/Infinity/越界都算非法，整项跳过）。
                        if (!TryReadFiniteFloat(item, "x", out float x))
                        {
                            warnings?.Add($"[AIFSM] 布局项「{stateKey}」的 x 无效（需为有限数值），已跳过");
                            continue;
                        }
                        if (!TryReadFiniteFloat(item, "y", out float y))
                        {
                            warnings?.Add($"[AIFSM] 布局项「{stateKey}」的 y 无效（需为有限数值），已跳过");
                            continue;
                        }

                        // 重复状态：保留先出现者（与状态重名「运行时以第一个为准」口径一致）。
                        if (machine.Layout.ContainsKey(stateKey))
                        {
                            warnings?.Add($"[AIFSM] 布局项「{stateKey}」重复，已忽略后者（保留先出现者）");
                            continue;
                        }
                        machine.Layout[stateKey] = new Vector2(x, y);
                    }
                }
                else if (layoutEl.ValueKind != JsonValueKind.Null)
                {
                    warnings?.Add("[AIFSM] layout 不是数组，已忽略");
                }
            }

            // —— 引用完整性告警（宽容：保留模型，不阻止加载）——
            if (machine.States.Count == 0)
            {
                warnings?.Add("[AIFSM] 状态机没有定义任何状态");
            }
            else if (string.IsNullOrWhiteSpace(machine.InitialState))
            {
                warnings?.Add($"[AIFSM] 未设置 initialState，运行时回退到第一个状态「{machine.States[0].Name}」");
            }
            else if (machine.FindState(machine.InitialState) == null)
            {
                warnings?.Add($"[AIFSM] 初始状态「{machine.InitialState}」不存在，运行时回退到第一个状态「{machine.States[0].Name}」");
            }

            for (int i = 0; i < machine.Transitions.Count; i++)
            {
                AIStateTransitionDefinition transition = machine.Transitions[i];
                string label = $"过渡 #{i + 1}";
                if (string.IsNullOrWhiteSpace(transition.To))
                    warnings?.Add($"[AIFSM] {label}缺少目标状态（to），运行时忽略");
                else if (machine.FindState(transition.To) == null)
                    warnings?.Add($"[AIFSM] {label}的目标状态「{transition.To}」不存在，运行时忽略");
                if (!transition.IsAnyState && machine.FindState(transition.From) == null)
                    warnings?.Add($"[AIFSM] {label}的源状态「{transition.From}」不存在，运行时忽略");
            }

            return machine;
        }

        /// <summary>
        /// 宽容解析入口：任何异常都不抛出，失败时写 warning 并返回 null。
        /// 成功返回解析到的模型（语义告警仍写入 <paramref name="warnings"/>）。
        /// </summary>
        /// <param name="json">JSON 文本。</param>
        /// <param name="fallbackName">缺 name 时的回退名。</param>
        /// <param name="warnings">告警收集（可为 null）。</param>
        public static AIStateMachine? TryFromJson(string json, string? fallbackName = null, List<string>? warnings = null)
        {
            try
            {
                return FromJson(json, fallbackName, warnings);
            }
            catch (Exception ex)
            {
                warnings?.Add($"[AIFSM] 解析失败（{ex.GetType().Name}: {ex.Message}）");
                return null;
            }
        }

        /// <summary>
        /// 从原始 UTF-8 字节装载（Binder 经 <c>IResourceManager.Load&lt;byte[]&gt;</c> 读取后使用）：
        /// 解码 → <see cref="TryFromJson"/>；字节为空/解码失败/JSON 非法时写 warning 并返回 null（不抛出）。
        /// </summary>
        /// <param name="utf8">UTF-8 原始字节（可带 BOM）。</param>
        /// <param name="assetName">资产名（作为缺 name 时的回退名，也用于告警文案）。</param>
        /// <param name="warnings">告警收集（可为 null）。</param>
        public static AIStateMachine? TryLoadFromBytes(byte[] utf8, string assetName, List<string>? warnings = null)
        {
            string name = assetName ?? string.Empty;
            if (utf8 == null || utf8.Length == 0)
            {
                warnings?.Add($"[AIFSM] 状态机资产《{name}》内容为空（0 字节），无法装载");
                return null;
            }
            // 跳过 UTF-8 BOM；严格 UTF-8 解码（非法字节序列按解码失败处理，不静默替换）。
            int offset = utf8.Length >= 3 && utf8[0] == 0xEF && utf8[1] == 0xBB && utf8[2] == 0xBF ? 3 : 0;
            if (offset == utf8.Length)
            {
                warnings?.Add($"[AIFSM] 状态机资产《{name}》内容为空（仅 BOM），无法装载");
                return null;
            }
            string json;
            try
            {
                json = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true)
                    .GetString(utf8, offset, utf8.Length - offset);
            }
            catch (Exception ex)
            {
                warnings?.Add($"[AIFSM] 状态机资产《{name}》UTF-8 解码失败（{ex.GetType().Name}: {ex.Message}）");
                return null;
            }
            return TryFromJson(json, name, warnings);
        }

        /// <summary>
        /// 从文件读取 .aifsm：读取失败（文件不存在/IO 错误）抛 <see cref="IOException"/> 系列；
        /// 内容非法抛 <see cref="FormatException"/>/<see cref="JsonException"/>；语义问题写 warning 并保留模型。
        /// 缺 <c>name</c> 时以文件名（不含扩展名）作为回退名。
        /// </summary>
        /// <param name="path">.aifsm 文件路径。</param>
        /// <param name="warnings">告警收集（可为 null）。</param>
        public static AIStateMachine LoadFromFile(string path, List<string>? warnings = null)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("状态机文件路径为空。", nameof(path));
            if (!File.Exists(path))
            {
                warnings?.Add($"[AIFSM] 状态机文件不存在：{path}");
                throw new FileNotFoundException($"AI 状态机文件不存在：{path}", path);
            }
            byte[] bytes = File.ReadAllBytes(path);
            string fallbackName = Path.GetFileNameWithoutExtension(path);
            AIStateMachine? machine = TryLoadFromBytes(bytes, fallbackName, warnings);
            if (machine == null) throw new FormatException($"[AIFSM] AI 状态机文件解析失败：{path}");
            return machine;
        }

        // ==================== 内部辅助 ====================

        /// <summary>
        /// 收集可写出的布局项：跳过空键与非有限坐标（NaN/Infinity）；非 <c>"*"</c> 键按序数升序，
        /// 然后 <see cref="AIStateMachine.AnyStateKey"/>（<c>"*"</c>）最后；无有效项返回 null（调用方据此省略 layout 字段）。
        /// </summary>
        private static List<KeyValuePair<string, Vector2>>? CollectLayoutForWrite(Dictionary<string, Vector2>? layout)
        {
            if (layout == null || layout.Count == 0) return null;
            var items = new List<KeyValuePair<string, Vector2>>(layout.Count);
            KeyValuePair<string, Vector2>? anyStateItem = null;
            foreach (KeyValuePair<string, Vector2> kv in layout)
            {
                if (string.IsNullOrEmpty(kv.Key)) continue;
                if (!float.IsFinite(kv.Value.X) || !float.IsFinite(kv.Value.Y)) continue;
                if (string.Equals(kv.Key, AIStateMachine.AnyStateKey, StringComparison.Ordinal))
                {
                    anyStateItem = kv;
                    continue;
                }
                items.Add(kv);
            }
            items.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
            if (anyStateItem.HasValue) items.Add(anyStateItem.Value);
            return items.Count == 0 ? null : items;
        }

        /// <summary>
        /// 读取有限浮点字段：必须是 JSON 数字，且转换为 float 后有限（NaN/Infinity/超出 float 范围均无效）。
        /// </summary>
        private static bool TryReadFiniteFloat(JsonElement obj, string property, out float value)
        {
            value = 0f;
            if (!obj.TryGetProperty(property, out JsonElement el) || el.ValueKind != JsonValueKind.Number) return false;
            if (el.TryGetSingle(out float single))
            {
                if (!float.IsFinite(single)) return false;
                value = single;
                return true;
            }
            if (el.TryGetDouble(out double number) && double.IsFinite(number)
                && number >= -float.MaxValue && number <= float.MaxValue)
            {
                float cast = (float)number;
                if (!float.IsFinite(cast)) return false;
                value = cast;
                return true;
            }
            return false;
        }

        /// <summary>读取 format 字段并告警：缺失/1 接受；更高版本告警但仍解析；非法值告警。</summary>
        private static void ReadFormat(JsonElement root, List<string>? warnings)
        {
            if (!root.TryGetProperty("format", out JsonElement formatEl) || formatEl.ValueKind == JsonValueKind.Null) return;
            int format = FormatVersion;
            bool parsed = false;
            if (formatEl.ValueKind == JsonValueKind.Number)
            {
                if (formatEl.TryGetInt32(out format))
                {
                    parsed = true;
                }
                else if (formatEl.TryGetDouble(out double formatDouble) && double.IsFinite(formatDouble)
                         && Math.Floor(formatDouble) == formatDouble
                         && formatDouble >= int.MinValue && formatDouble <= int.MaxValue)
                {
                    // 接受 1.0 这类整值浮点写法（与 NavGridAssetIO 口径一致）。
                    format = (int)formatDouble;
                    parsed = true;
                }
            }
            else if (formatEl.ValueKind == JsonValueKind.String
                     && int.TryParse(formatEl.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int stringFormat))
            {
                format = stringFormat;
                parsed = true;
                warnings?.Add($"[AIFSM] format 字段为字符串「{formatEl.GetString()}」（应为整数），已按数值 {format} 处理");
            }
            if (!parsed)
            {
                warnings?.Add($"[AIFSM] format 字段无效（{formatEl.GetRawText()}），按当前版本 {FormatVersion} 尽力读取");
                return;
            }
            if (format > FormatVersion)
                warnings?.Add($"[AIFSM] format 版本 {format} 高于当前支持的 {FormatVersion}（按当前规则尽力读取）");
            else if (format < 1)
                warnings?.Add($"[AIFSM] format 版本 {format} 无效（按当前规则尽力读取）");
        }

        /// <summary>读取字符串字段（宽容）：缺失/null → fallback；数字/bool 原样转文本；数组/对象 → 告警 + fallback。</summary>
        private static string ReadString(JsonElement obj, string property, string fallback, List<string>? warnings, string context)
        {
            if (!obj.TryGetProperty(property, out JsonElement el)) return fallback;
            switch (el.ValueKind)
            {
                case JsonValueKind.String: return el.GetString() ?? fallback;
                case JsonValueKind.Null: return fallback;
                case JsonValueKind.Number: return el.GetRawText();
                case JsonValueKind.True: return "true";
                case JsonValueKind.False: return "false";
                default:
                    warnings?.Add($"[AIFSM] {context}的字段「{property}」类型无效（应为字符串），已忽略");
                    return fallback;
            }
        }

        /// <summary>读取「值文本」字段（default / condition.value）：字符串原样；数字/bool 转文本；缺失/null → ""；数组/对象 → 告警 + ""。</summary>
        private static string ReadValueText(JsonElement obj, string property, List<string>? warnings, string context)
        {
            if (!obj.TryGetProperty(property, out JsonElement el)) return string.Empty;
            switch (el.ValueKind)
            {
                case JsonValueKind.String: return el.GetString() ?? string.Empty;
                case JsonValueKind.Number: return el.GetRawText();
                case JsonValueKind.True: return "true";
                case JsonValueKind.False: return "false";
                case JsonValueKind.Null: return string.Empty;
                default:
                    warnings?.Add($"[AIFSM] {context}的字段「{property}」类型无效（应为字符串），已按空串处理");
                    return string.Empty;
            }
        }

        /// <summary>解析参数类型名（Bool/Float/Int/String，大小写不敏感）。</summary>
        private static bool TryParseParameterType(string text, out AIParameterType type)
        {
            switch (text.Trim().ToLowerInvariant())
            {
                case "bool": type = AIParameterType.Bool; return true;
                case "float": type = AIParameterType.Float; return true;
                case "int": type = AIParameterType.Int; return true;
                case "string": type = AIParameterType.String; return true;
                default: type = AIParameterType.Bool; return false;
            }
        }

        /// <summary>解析条件运算符：接受契约短名与枚举全名（大小写不敏感）。</summary>
        private static bool TryParseOperator(string text, out AIConditionOperator op)
        {
            op = AIConditionOperator.Equals;
            if (string.IsNullOrWhiteSpace(text)) return false;
            switch (text.Trim().ToLowerInvariant())
            {
                case "eq":
                case "equals":
                    op = AIConditionOperator.Equals; return true;
                case "neq":
                case "notequals":
                    op = AIConditionOperator.NotEquals; return true;
                case "gt":
                case "greater":
                    op = AIConditionOperator.Greater; return true;
                case "gte":
                case "greaterorequal":
                    op = AIConditionOperator.GreaterOrEqual; return true;
                case "lt":
                case "less":
                    op = AIConditionOperator.Less; return true;
                case "lte":
                case "lessorequal":
                    op = AIConditionOperator.LessOrEqual; return true;
                case "istrue":
                    op = AIConditionOperator.IsTrue; return true;
                case "isfalse":
                    op = AIConditionOperator.IsFalse; return true;
                case "isset":
                    op = AIConditionOperator.IsSet; return true;
                case "isnotset":
                    op = AIConditionOperator.IsNotSet; return true;
                default:
                    return false;
            }
        }

        /// <summary>枚举运算符 → 契约 JSON 短名（写入用）。</summary>
        private static string OperatorShortName(AIConditionOperator op)
        {
            switch (op)
            {
                case AIConditionOperator.Equals: return "Eq";
                case AIConditionOperator.NotEquals: return "Neq";
                case AIConditionOperator.Greater: return "Gt";
                case AIConditionOperator.GreaterOrEqual: return "Gte";
                case AIConditionOperator.Less: return "Lt";
                case AIConditionOperator.LessOrEqual: return "Lte";
                case AIConditionOperator.IsTrue: return "IsTrue";
                case AIConditionOperator.IsFalse: return "IsFalse";
                case AIConditionOperator.IsSet: return "IsSet";
                case AIConditionOperator.IsNotSet: return "IsNotSet";
                default: return op.ToString();
            }
        }
    }
}
