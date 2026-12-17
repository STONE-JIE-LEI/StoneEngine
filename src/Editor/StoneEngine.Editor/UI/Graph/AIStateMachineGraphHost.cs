using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;
using StoneEngine.AI;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;

namespace StoneEngine.Editor.UI.Graph
{
    /// <summary>
    /// <b>AI 状态机图宿主</b>：把通用节点图复用为 AI 状态机编辑器 —— 节点 = 状态 / 任意状态，连线 = 过渡，
    /// 侧栏按 schema 编辑标签 / 初始状态 / 组合逻辑 / 优先级 / 最短停留 / 条件；参数表（变量）走通用变量面板。
    /// <para>
    /// 与动画 <see cref="StateMachineGraphHost"/> 同款设计：<b>图 ↔ 模型双向同步是纯函数</b>
    /// （<see cref="SyncFromMachine"/> / <see cref="SyncToMachine"/>），无需打开窗口即可验证；
    /// 布局直接读写 <see cref="AIStateMachine.Layout"/>（节点 X/Y ↔ 状态名 / "*" 键），不污染运行时语义。
    /// </para>
    /// <para>
    /// 与动画宿主的差异（均在 <see cref="IGraphHost"/> 的可选钩子里声明，动画默认行为不变）：
    /// 允许同两状态间多条并行过渡（不同条件/优先级）；使用通用变量面板（Bool/Float/Int/String）；
    /// 条件只有「参数比较」一种（无触发器/动画事件）；一元运算符（IsTrue/IsFalse/IsSet/IsNotSet）无需比较值。
    /// </para>
    /// </summary>
    public sealed class AIStateMachineGraphHost : IGraphHost
    {
        /// <summary>状态节点种类 Id。</summary>
        public const string KindState = "state";

        /// <summary>「任意状态」节点种类 Id（AnyState 过渡的源；全图最多一个）。</summary>
        public const string KindAnyState = "anystate";

        /// <summary>「任意状态」节点的标题（固定显示名；与 <see cref="AIStateMachine.AnyStateKey"/> 对应）。</summary>
        public const string AnyStateTitle = "任意状态";

        // 节点载荷键
        /// <summary>状态标签（<see cref="AIStateDefinition.Tag"/>）。</summary>
        public const string KeyTag = "tag";
        /// <summary>是否初始状态（<see cref="AIStateMachine.InitialState"/>）。</summary>
        public const string KeyIsInitial = "isInitial";

        // 连线载荷键
        /// <summary>条件组合逻辑：<c>All</c>（全部满足） / <c>Any</c>（任一满足）。</summary>
        public const string KeyLogic = "logic";
        /// <summary>过渡优先级（大者先判）。</summary>
        public const string KeyPriority = "priority";
        /// <summary>最短停留时间（秒；0 = 不限制）。</summary>
        public const string KeyMinimumDuration = "minimumDuration";
        /// <summary>条件列表（<see cref="GraphConditionList"/> JSON 数组文本）。</summary>
        public const string KeyConditions = "conditions";

        /// <summary>条件「比较值类型」候选（取值 = Bool/Float/Int/String，与 AI 参数类型同名）。</summary>
        public static readonly IReadOnlyList<GraphEnumOption> ConditionValueTypeOptions = new GraphEnumOption[]
        {
            new() { Value = "Bool", Label = "Bool" },
            new() { Value = "Float", Label = "Float" },
            new() { Value = "Int", Label = "Int" },
            new() { Value = "String", Label = "String" },
        };

        /// <summary>
        /// 条件运算符候选：<b>Value = <see cref="AIConditionOperator"/> 枚举名</b>（稳定落盘到图载荷），
        /// Label = 画布/侧栏显示文本（符号或中文短词）。
        /// </summary>
        public static readonly IReadOnlyList<GraphEnumOption> ConditionOperatorOptions = new GraphEnumOption[]
        {
            new() { Value = nameof(AIConditionOperator.Equals), Label = "==" },
            new() { Value = nameof(AIConditionOperator.NotEquals), Label = "!=" },
            new() { Value = nameof(AIConditionOperator.Greater), Label = ">" },
            new() { Value = nameof(AIConditionOperator.GreaterOrEqual), Label = ">=" },
            new() { Value = nameof(AIConditionOperator.Less), Label = "<" },
            new() { Value = nameof(AIConditionOperator.LessOrEqual), Label = "<=" },
            new() { Value = nameof(AIConditionOperator.IsTrue), Label = "为真" },
            new() { Value = nameof(AIConditionOperator.IsFalse), Label = "为假" },
            new() { Value = nameof(AIConditionOperator.IsSet), Label = "已设置" },
            new() { Value = nameof(AIConditionOperator.IsNotSet), Label = "未设置" },
        };

        /// <summary>一元运算符（无需比较值）：IsTrue / IsFalse / IsSet / IsNotSet。</summary>
        private static readonly string[] UnaryOperatorModes =
        {
            nameof(AIConditionOperator.IsTrue),
            nameof(AIConditionOperator.IsFalse),
            nameof(AIConditionOperator.IsSet),
            nameof(AIConditionOperator.IsNotSet),
        };

        /// <summary>数值型比较值类型（允许大小比较运算符）。</summary>
        private static readonly string[] NumericValueTypes = { "Float", "Int" };

        private static readonly GraphNodeKind[] Kinds =
        {
            new() { Id = KindState, Label = "状态", HeaderColor = 0xFF5A8E3E, HasInput = true, HasOutput = true },
            new() { Id = KindAnyState, Label = "任意状态", HeaderColor = 0xFF3E7B8E, HasInput = false, HasOutput = true },
        };

        private static readonly GraphParamDef[] StateParams =
        {
            new()
            {
                Name = KeyTag, Label = "标签", Kind = GraphParamKind.String, Default = string.Empty,
                Tooltip = "状态标签（写入 .aifsm states[].tag，供脚本/调试识别；可为空）",
            },
            new()
            {
                Name = KeyIsInitial, Label = "初始状态", Kind = GraphParamKind.Bool, Default = "false",
                Tooltip = "运行起点：保存时取第一个勾选的节点作为 InitialState（未勾选则取第一个状态）",
            },
        };

        private static readonly GraphParamDef[] EdgeParams =
        {
            new()
            {
                Name = KeyLogic, Label = "组合逻辑", Kind = GraphParamKind.Enum, Default = "All",
                EnumOptions = new GraphEnumOption[]
                {
                    new() { Value = "All", Label = "All（全部满足）" },
                    new() { Value = "Any", Label = "Any（任一满足）" },
                },
                Tooltip = "条件组合方式：All = AND（全部满足）、Any = OR（任一满足）；空条件列表视为无条件通过",
            },
            new()
            {
                Name = KeyPriority, Label = "优先级", Kind = GraphParamKind.Int, Default = "0",
                Tooltip = "同一 Tick 内取满足条件的最高优先级过渡（大者先判；同优先级按声明顺序）",
            },
            new()
            {
                Name = KeyMinimumDuration, Label = "最短停留（秒）", Kind = GraphParamKind.Float, Default = "0",
                Tooltip = "当前状态至少停留这么久才允许该过渡；0 = 不限制",
            },
            new()
            {
                Name = KeyConditions, Label = "条件", Kind = GraphParamKind.ConditionList,
                ValueTypes = ConditionValueTypeOptions,
                Operators = ConditionOperatorOptions,
                ValueOptionalModes = UnaryOperatorModes,
                Tooltip = "空列表 = 无条件通过。条件 = 变量（参数表）+ 运算符 + 比较值；" +
                          "一元运算符（为真/为假/已设置/未设置）不需要比较值。变量须先在侧栏「参数（参数表）」声明；" +
                          "未声明的键仍可保存（脚本写入黑板），但不会按参数类型校验。",
            },
        };

        private static readonly GraphVariableTypeOption[] VariableTypeList =
        {
            new() { Value = "Bool", Label = "Bool", DefaultValue = "false", EditorKind = GraphVariableEditorKind.Bool },
            new() { Value = "Float", Label = "Float", DefaultValue = "0", EditorKind = GraphVariableEditorKind.Float },
            new() { Value = "Int", Label = "Int", DefaultValue = "0", EditorKind = GraphVariableEditorKind.Int },
            new() { Value = "String", Label = "String", DefaultValue = string.Empty, EditorKind = GraphVariableEditorKind.String },
        };

        /// <summary>创建 AI 状态机图宿主（无状态，可复用）。</summary>
        public AIStateMachineGraphHost() { }

        // ==================== IGraphHost：图能力 ====================

        /// <inheritdoc />
        public string Title => "AI 状态机";

        /// <inheritdoc />
        public IReadOnlyList<GraphNodeKind> NodeKinds => Kinds;

        /// <inheritdoc />
        public (float Width, float Height) DefaultNodeSize => (200f, 88f);

        /// <inheritdoc />
        public string DefaultNodeTitle => "状态";

        /// <inheritdoc />
        public bool AllowParallelEdges => true;

        /// <inheritdoc />
        public (float X, float Y, float Width, float Height)? SelfCheckWindowRect => (16f, 52f, 820f, 700f);

        /// <inheritdoc />
        public bool SupportsTriggerConditions => false;

        /// <inheritdoc />
        public bool SupportsEventConditions => false;

        /// <inheritdoc />
        public string SuggestNodeTitle(GraphDocument document, GraphNodeKind kind)
        {
            bool any = kind != null && string.Equals(kind.Id, KindAnyState, StringComparison.Ordinal);
            if (any)
            {
                bool anyTaken = false;
                foreach (GraphNode n in document.Nodes)
                {
                    if (string.Equals(n.Kind, KindAnyState, StringComparison.Ordinal)) { anyTaken = true; break; }
                }
                if (!anyTaken) return AnyStateTitle;
            }
            for (int i = 1; i < 10000; i++)
            {
                string candidate = $"State{i}";
                bool taken = false;
                foreach (GraphNode n in document.Nodes)
                {
                    if (string.Equals(n.Title, candidate, StringComparison.Ordinal)) { taken = true; break; }
                }
                if (!taken) return candidate;
            }
            return "State";
        }

        /// <inheritdoc />
        public bool CanConnect(GraphDocument document, GraphPort from, GraphPort to, out string reason)
        {
            reason = string.Empty;
            GraphNode? target = document.FindNode(to.NodeId);
            if (target != null && string.Equals(target.Kind, KindAnyState, StringComparison.Ordinal))
            {
                reason = "「任意状态」是全局入口，不能作为过渡目标";
                return false;
            }
            // 允许自环（From == To 的显式自过渡）、允许同两状态间多条并行过渡（不同条件/优先级）。
            return true;
        }

        /// <inheritdoc />
        public void OnNodeCreated(GraphDocument document, GraphNode node)
        {
            if (node == null) return;
            bool isAny = string.Equals(node.Kind, KindAnyState, StringComparison.Ordinal);
            string payload = GraphParamStore.Set(node.Payload, KeyTag, string.Empty);
            if (!isAny)
            {
                bool hasInitial = false;
                foreach (GraphNode other in document.Nodes)
                {
                    if (ReferenceEquals(other, node)) continue;
                    if (string.Equals(other.Kind, KindAnyState, StringComparison.Ordinal)) continue;
                    if (GraphParamStore.GetBool(other.Payload, KeyIsInitial)) { hasInitial = true; break; }
                }
                payload = GraphParamStore.SetBool(payload, KeyIsInitial, !hasInitial);
            }
            node.Payload = payload;
        }

        /// <inheritdoc />
        public void OnNodeRenamed(GraphDocument document, GraphNode node, string oldTitle)
        {
            // 连线用节点 Id 引用；状态名在 SyncToMachine 时按 Title 生成，无需维护引用。
        }

        /// <inheritdoc />
        public void OnNodeDeleted(GraphDocument document, GraphNode node)
        {
        }

        /// <inheritdoc />
        public void OnEdgeCreated(GraphDocument document, GraphEdge edge)
        {
            if (edge == null) return;
            // 默认过渡：All / 优先级 0 / 最短停留 0 / 空条件（= 无条件通过，保存后可继续编辑）
            string payload = GraphParamStore.Set(edge.Payload, KeyLogic, "All");
            payload = GraphParamStore.SetNumber(payload, KeyPriority, 0);
            payload = GraphParamStore.SetNumber(payload, KeyMinimumDuration, 0f);
            payload = GraphParamStore.Set(payload, KeyConditions, string.Empty);
            edge.Payload = payload;
        }

        /// <inheritdoc />
        public void OnEdgeDeleted(GraphDocument document, GraphEdge edge)
        {
        }

        /// <inheritdoc />
        public void OnPayloadChanged(GraphDocument document, GraphNode node)
        {
        }

        /// <inheritdoc />
        public string SerializeDomainPayload(GraphDocument document) => document?.DomainPayload ?? string.Empty;

        /// <inheritdoc />
        public void LoadDomainPayload(GraphDocument document, string payload)
        {
            if (document != null) document.DomainPayload = payload ?? string.Empty;
        }

        /// <inheritdoc />
        public IReadOnlyList<GraphParamDef> GetNodeParamSchema(GraphDocument document, GraphNode node)
        {
            if (node == null) return Array.Empty<GraphParamDef>();
            if (string.Equals(node.Kind, KindAnyState, StringComparison.Ordinal)) return Array.Empty<GraphParamDef>();
            return StateParams;
        }

        /// <inheritdoc />
        public IReadOnlyList<GraphParamDef> GetEdgeParamSchema(GraphDocument document, GraphEdge edge) => EdgeParams;

        /// <inheritdoc />
        public string? GetNodeBadge(GraphDocument document, GraphNode node)
        {
            if (node == null) return null;
            if (string.Equals(node.Kind, KindAnyState, StringComparison.Ordinal)) return "全局入口";
            // 字体图集仅含 0x2000-0x206F 标点，几何符号（● U+25CF）会渲染成 ?；用安全项目符号。
            return GraphParamStore.GetBool(node.Payload, KeyIsInitial) ? EditorGlyphs.Bullet + " 初始" : null;
        }

        /// <inheritdoc />
        public string? GetEdgeSummary(GraphEdge edge)
        {
            if (edge == null) return null;
            string logic = GraphParamStore.Get(edge.Payload, KeyLogic, "All");
            int priority = GraphParamStore.GetInt(edge.Payload, KeyPriority);
            float minDuration = GraphParamStore.GetFloat(edge.Payload, KeyMinimumDuration);
            List<GraphConditionRow> rows = GraphConditionList.Parse(GraphParamStore.Get(edge.Payload, KeyConditions, string.Empty));
            var parts = new List<string>(4);
            if (rows.Count == 0)
            {
                parts.Add("无条件");
            }
            else
            {
                string head = FormatConditionRow(rows[0]);
                if (rows.Count == 1) parts.Add(head);
                else parts.Add(head + (IsAnyLogic(logic) ? $" 或 {rows.Count - 1} 条" : $" 且 {rows.Count - 1} 条"));
            }
            if (priority != 0) parts.Add($"P{priority}");
            if (minDuration > 0f) parts.Add($">={minDuration.ToString("0.##", CultureInfo.InvariantCulture)}s");
            return string.Join(" ", parts);
        }

        /// <inheritdoc />
        public string? GetEdgeTooltip(GraphDocument document, GraphEdge edge)
        {
            if (edge == null) return null;
            GraphNode? fromNode = document?.FindNode(edge.FromNode);
            GraphNode? toNode = document?.FindNode(edge.ToNode);
            string logic = GraphParamStore.Get(edge.Payload, KeyLogic, "All");
            int priority = GraphParamStore.GetInt(edge.Payload, KeyPriority);
            float minDuration = GraphParamStore.GetFloat(edge.Payload, KeyMinimumDuration);
            List<GraphConditionRow> rows = GraphConditionList.Parse(GraphParamStore.Get(edge.Payload, KeyConditions, string.Empty));
            var sb = new StringBuilder(160);
            sb.Append("过渡：").Append(fromNode?.Title ?? "?").Append(" -> ").Append(toNode?.Title ?? "?").Append('\n');
            sb.Append("组合逻辑：").Append(IsAnyLogic(logic) ? "Any（任一满足）" : "All（全部满足）").Append('\n');
            sb.Append("优先级：").Append(priority.ToString(CultureInfo.InvariantCulture))
              .Append("    最短停留：").Append(minDuration.ToString("0.##", CultureInfo.InvariantCulture)).Append("s").Append('\n');
            if (rows.Count == 0)
            {
                sb.Append("条件：（空 = 无条件通过）");
            }
            else
            {
                sb.Append("条件（").Append(IsAnyLogic(logic) ? "任一满足" : "全部满足").Append("）：");
                for (int i = 0; i < rows.Count; i++)
                    sb.Append('\n').Append("  ").Append(i + 1).Append(". ").Append(FormatConditionRow(rows[i]));
            }
            return sb.ToString();
        }

        // ==================== 通用变量面板（参数表） ====================

        /// <inheritdoc />
        public bool UseGenericVariables => true;

        /// <inheritdoc />
        public string VariablesPanelTitle => "参数（参数表）";

        /// <inheritdoc />
        public IReadOnlyList<GraphVariableTypeOption> VariableTypes => VariableTypeList;

        /// <inheritdoc />
        public string ConditionValueTypeForVariable(string variableType) => NormalizeValueType(variableType);

        /// <summary>
        /// 条件比较值类型 → 允许的运算符（public static，供面板/自检复用；接口实现见下方显式实现）。
        /// 数值（Float/Int）→ 10 种；Bool/String → 相等/不等 + 一元判定（6 种）。
        /// </summary>
        /// <param name="valueType">比较值类型文本（Bool/Float/Int/String，大小写不敏感）。</param>
        public static IReadOnlyList<string> AllowedConditionOperators(string valueType)
        {
            string normalized = NormalizeValueType(valueType);
            bool numeric = string.Equals(normalized, "Float", StringComparison.Ordinal)
                        || string.Equals(normalized, "Int", StringComparison.Ordinal);
            if (numeric)
            {
                var all = new string[ConditionOperatorOptions.Count];
                for (int i = 0; i < all.Length; i++) all[i] = ConditionOperatorOptions[i].Value;
                return all;
            }
            // 非数值：相等/不等 + 一元判定（运行期大小比较对非数值恒 false，不提供以免误用）
            return new[]
            {
                nameof(AIConditionOperator.Equals),
                nameof(AIConditionOperator.NotEquals),
                nameof(AIConditionOperator.IsTrue),
                nameof(AIConditionOperator.IsFalse),
                nameof(AIConditionOperator.IsSet),
                nameof(AIConditionOperator.IsNotSet),
            };
        }

        /// <inheritdoc />
        IReadOnlyList<string> IGraphHost.AllowedConditionOperators(string valueType) => AllowedConditionOperators(valueType);

        /// <inheritdoc />
        public string VariableTypeDisplay(string type) => NormalizeValueType(type);

        /// <inheritdoc />
        public IReadOnlyList<GraphVariableDef> ParseVariables(string domainPayload, List<string>? warnings = null)
        {
            var result = new List<GraphVariableDef>();
            if (string.IsNullOrWhiteSpace(domainPayload)) return result;
            try
            {
                using JsonDocument doc = JsonDocument.Parse(domainPayload);
                if (doc.RootElement.ValueKind != JsonValueKind.Array)
                {
                    warnings?.Add("[AI 状态机] 参数表载荷不是 JSON 数组，已忽略");
                    return result;
                }
                int index = 0;
                foreach (JsonElement item in doc.RootElement.EnumerateArray())
                {
                    index++;
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        warnings?.Add($"[AI 状态机] 参数表第 {index} 项不是对象，已跳过");
                        continue;
                    }
                    string name = ReadJsonText(item, "name");
                    string type = NormalizeValueType(ReadJsonText(item, "type"));
                    string defaultValue = ReadJsonText(item, "default");
                    if (!item.TryGetProperty("default", out _)) defaultValue = DefaultValueForType(type);
                    result.Add(new GraphVariableDef { Name = name, Type = type, DefaultValue = defaultValue });
                }
            }
            catch (Exception ex)
            {
                warnings?.Add($"[AI 状态机] 参数表载荷解析失败（{ex.GetType().Name}），已按空表处理");
            }
            return result;
        }

        /// <inheritdoc />
        public string FormatVariables(IReadOnlyList<GraphVariableDef> variables)
        {
            if (variables == null || variables.Count == 0) return string.Empty;
            var sb = new StringBuilder(128);
            sb.Append('[');
            for (int i = 0; i < variables.Count; i++)
            {
                GraphVariableDef v = variables[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"name\":").Append(JsonSerializer.Serialize(v.Name ?? string.Empty));
                sb.Append(",\"type\":").Append(JsonSerializer.Serialize(NormalizeValueType(v.Type)));
                sb.Append(",\"default\":").Append(JsonSerializer.Serialize(v.DefaultValue ?? string.Empty));
                sb.Append('}');
            }
            sb.Append(']');
            return sb.ToString();
        }

        /// <inheritdoc />
        public IReadOnlyList<(string Name, string SuggestedType)> CollectUndeclaredVariables(GraphDocument document)
        {
            var result = new List<(string, string)>();
            if (document == null) return result;
            var declared = new HashSet<string>(StringComparer.Ordinal);
            foreach (GraphVariableDef v in ParseVariables(document.DomainPayload))
            {
                if (!string.IsNullOrEmpty(v.Name)) declared.Add(v.Name);
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (GraphEdge edge in document.Edges)
            {
                foreach (GraphConditionRow row in GraphConditionList.Parse(GraphParamStore.Get(edge.Payload, KeyConditions, string.Empty)))
                {
                    string name = (row.Param ?? string.Empty).Trim();
                    if (name.Length == 0) continue;
                    if (declared.Contains(name) || !seen.Add(name)) continue;
                    result.Add((name, string.IsNullOrEmpty(row.ValueType) ? GuessValueType(row.Value) : NormalizeValueType(row.ValueType)));
                }
            }
            return result;
        }

        /// <inheritdoc />
        public int AddUndeclaredVariables(GraphDocument document, List<string>? warnings = null)
        {
            if (document == null) return 0;
            IReadOnlyList<(string Name, string SuggestedType)> missing = CollectUndeclaredVariables(document);
            if (missing.Count == 0) return 0;
            var variables = new List<GraphVariableDef>(ParseVariables(document.DomainPayload, warnings));
            foreach (var (name, suggested) in missing)
            {
                string type = NormalizeValueType(suggested);
                variables.Add(new GraphVariableDef { Name = name, Type = type, DefaultValue = DefaultValueForType(type) });
            }
            document.DomainPayload = FormatVariables(variables);
            return missing.Count;
        }

        // ==================== 条件运算符工具（public static，供面板/自检复用） ====================

        /// <summary>运算符是否为「无需值」的一元运算符（IsTrue/IsFalse/IsSet/IsNotSet）。</summary>
        /// <param name="mode">运算符取值（<see cref="AIConditionOperator"/> 枚举名）。</param>
        public static bool IsUnaryOperator(string? mode)
        {
            if (string.IsNullOrEmpty(mode)) return false;
            for (int i = 0; i < UnaryOperatorModes.Length; i++)
            {
                if (string.Equals(UnaryOperatorModes[i], mode, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        /// <summary>运算符取值 → 显示文本（==、!=、为真…；未知回退原值）。</summary>
        public static string OperatorLabel(string? mode)
        {
            int idx = GraphConditionList.IndexOf(ConditionOperatorOptions, mode);
            return idx >= 0 ? ConditionOperatorOptions[idx].Display : (mode ?? string.Empty);
        }

        /// <summary>运算符取值 → <see cref="AIConditionOperator"/>（接受枚举名/短名/符号/中文标签；未知返回 false）。</summary>
        public static bool TryParseOperator(string? mode, out AIConditionOperator op)
        {
            op = AIConditionOperator.Equals;
            if (string.IsNullOrWhiteSpace(mode)) return false;
            string text = mode.Trim();
            if (Enum.TryParse(text, ignoreCase: true, out op) && Enum.IsDefined(typeof(AIConditionOperator), op)) return true;
            switch (text.ToLowerInvariant())
            {
                case "eq": case "==": case "=": case "等于": op = AIConditionOperator.Equals; return true;
                case "neq": case "!=": case "<>" : case "不等于": op = AIConditionOperator.NotEquals; return true;
                case "gt": case ">": case "大于": op = AIConditionOperator.Greater; return true;
                case "gte": case ">=": case "大于等于": op = AIConditionOperator.GreaterOrEqual; return true;
                case "lt": case "<": case "小于": op = AIConditionOperator.Less; return true;
                case "lte": case "<=": case "小于等于": op = AIConditionOperator.LessOrEqual; return true;
                case "istrue": case "为真": op = AIConditionOperator.IsTrue; return true;
                case "isfalse": case "为假": op = AIConditionOperator.IsFalse; return true;
                case "isset": case "已设置": op = AIConditionOperator.IsSet; return true;
                case "isnotset": case "未设置": op = AIConditionOperator.IsNotSet; return true;
            }
            op = AIConditionOperator.Equals;
            return false;
        }

        // ==================== 图 ←→ 模型 同步（纯函数） ====================

        /// <summary>
        /// <b>状态机 → 图</b>：状态 → 节点、过渡 → 连线、参数表 → <see cref="GraphDocument.DomainPayload"/>；
        /// 坐标取自 <see cref="AIStateMachine.Layout"/>（缺失时自动 2 列布局）。会清空 <paramref name="document"/>。
        /// <para>
        /// 「任意状态」节点仅在存在 AnyState 过渡（From = "*"）或 <see cref="AIStateMachine.Layout"/> 含 "*" 键时创建；
        /// 过渡引用了未声明的 From/To 状态名时补建占位状态节点（便于在图上修复，保存后成为正式状态）；
        /// To 为空的坏过渡无法在图上表示，跳过（其余非法项由 Validate 报告）。
        /// </para>
        /// </summary>
        /// <param name="machine">状态机模型（只读）。</param>
        /// <param name="document">目标图文档（清空后重建）。</param>
        public static void SyncFromMachine(AIStateMachine machine, GraphDocument document)
        {
            if (machine == null || document == null) return;
            document.Nodes.Clear();
            document.Edges.Clear();
            document.DomainPayload = FormatVariableDefs(machine.Parameters);

            bool hasAnyTransition = false;
            foreach (AIStateTransitionDefinition t in machine.Transitions)
            {
                if (t != null && t.IsAnyState) { hasAnyTransition = true; break; }
            }
            bool hasAnyLayout = false;
            if (machine.Layout != null)
            {
                foreach (string key in machine.Layout.Keys)
                {
                    if (string.Equals(key, AIStateMachine.AnyStateKey, StringComparison.Ordinal)) { hasAnyLayout = true; break; }
                }
            }
            bool hasAnyNode = hasAnyTransition || hasAnyLayout;

            // 自动布局：2 列 × 400/140 间距（节点默认 168×74）。列间距留 232 → 水平过渡的中段标签
            // （如 targetVisible == true）落在两节点之间不压节点（左右各留余量）；行间距 66（对角标签错开绘制）
            // 且整体紧凑，适合 T18 嵌入状态机页（停靠页签高度有限时仍能 fit ≥ 0.55 显示正文/标签）。
            const float colW = 400f;
            const float rowH = 140f;
            float stateOffsetY = hasAnyNode ? rowH : 0f;
            var idByState = new Dictionary<string, string>(StringComparer.Ordinal);
            var stateNodes = new List<GraphNode>();
            int slot = 0;

            foreach (AIStateDefinition state in machine.States)
            {
                if (state == null) continue;
                string name = state.Name ?? string.Empty;
                if (idByState.ContainsKey(name)) continue;   // 重名状态：保留先出现者（Validate 另行报告）
                float x, y;
                if (!machine.TryGetLayout(name, out XnaVector2 pos))
                {
                    x = (slot % 2) * colW;
                    y = (slot / 2) * rowH + stateOffsetY;
                }
                else
                {
                    x = pos.X;
                    y = pos.Y;
                }
                slot++;
                string payload = GraphParamStore.Set(string.Empty, KeyTag, state.Tag ?? string.Empty);
                payload = GraphParamStore.SetBool(payload, KeyIsInitial,
                    string.Equals(name, machine.InitialState, StringComparison.Ordinal));
                var node = new GraphNode
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Kind = KindState,
                    Title = name,
                    X = x,
                    Y = y,
                    Payload = payload,
                };
                document.Nodes.Add(node);
                stateNodes.Add(node);
                idByState[name] = node.Id;
            }

            // 初始状态指向未知/空 ⇒ 标首个状态节点（运行期本就会回退到首个状态，保存时归一）
            bool hasInitialMarked = false;
            foreach (GraphNode n in stateNodes)
            {
                if (GraphParamStore.GetBool(n.Payload, KeyIsInitial)) { hasInitialMarked = true; break; }
            }
            if (!hasInitialMarked && stateNodes.Count > 0)
                stateNodes[0].Payload = GraphParamStore.SetBool(stateNodes[0].Payload, KeyIsInitial, true);

            // 任意状态节点
            string anyStateId = string.Empty;
            if (hasAnyNode)
            {
                float ax = 0f, ay = 0f;
                if (machine.TryGetLayout(AIStateMachine.AnyStateKey, out XnaVector2 anyPos))
                {
                    ax = anyPos.X;
                    ay = anyPos.Y;
                }
                var anyNode = new GraphNode
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Kind = KindAnyState,
                    Title = AnyStateTitle,
                    X = ax,
                    Y = ay,
                    Payload = string.Empty,
                };
                document.Nodes.Add(anyNode);
                anyStateId = anyNode.Id;
            }

            // 过渡引用的未声明状态：补建占位状态节点（标题 = 状态名；保存后成为正式状态）
            GraphNode EnsurePlaceholder(string stateName)
            {
                if (idByState.TryGetValue(stateName, out string? existingId))
                    return document.FindNode(existingId)!;
                float x = (slot % 2) * colW;
                float y = (slot / 2) * rowH + stateOffsetY;
                slot++;
                string payload = GraphParamStore.Set(string.Empty, KeyTag, string.Empty);
                var node = new GraphNode
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Kind = KindState,
                    Title = stateName,
                    X = x,
                    Y = y,
                    Payload = payload,
                };
                document.Nodes.Add(node);
                stateNodes.Add(node);
                idByState[stateName] = node.Id;
                return node;
            }

            foreach (AIStateTransitionDefinition t in machine.Transitions)
            {
                if (t == null) continue;
                string fromId;
                if (t.IsAnyState)
                {
                    if (string.IsNullOrEmpty(anyStateId)) continue;
                    fromId = anyStateId;
                }
                else
                {
                    string fromName = t.From ?? string.Empty;
                    if (string.IsNullOrEmpty(fromName)) continue;
                    fromId = EnsurePlaceholder(fromName).Id;
                }
                string toName2 = t.To ?? string.Empty;
                if (string.IsNullOrEmpty(toName2)) continue;   // To 为空：图上无法表示（Validate 已报告），跳过
                string toId = EnsurePlaceholder(toName2).Id;

                var rows = new List<GraphConditionRow>(t.Conditions.Count);
                foreach (AICondition condition in t.Conditions)
                {
                    if (condition == null) continue;
                    rows.Add(new GraphConditionRow
                    {
                        Kind = GraphConditionList.KindParameter,
                        Param = condition.Key ?? string.Empty,
                        ValueType = ValueTypeForCondition(machine, condition),
                        Mode = condition.Operator.ToString(),
                        Value = condition.Value ?? string.Empty,
                    });
                }
                string payload = GraphParamStore.Set(string.Empty, KeyLogic, t.Logic == AIConditionLogic.Any ? "Any" : "All");
                payload = GraphParamStore.SetNumber(payload, KeyPriority, t.Priority);
                payload = GraphParamStore.SetNumber(payload, KeyMinimumDuration, t.MinimumDuration);
                payload = GraphParamStore.Set(payload, KeyConditions, GraphConditionList.Serialize(rows));

                document.Edges.Add(new GraphEdge
                {
                    FromNode = fromId,
                    FromPort = 0,
                    ToNode = toId,
                    ToPort = 0,
                    Payload = payload,
                });
            }
        }

        /// <summary>
        /// <b>图 → 状态机</b>：节点 → 状态、连线 → 过渡、<see cref="GraphDocument.DomainPayload"/> → 参数表；
        /// 节点 X/Y 写回 <see cref="AIStateMachine.Layout"/>（含 "*" 键）。就地重写 <paramref name="machine"/> 的
        /// <c>Parameters / States / Transitions / InitialState / Layout</c>（<c>Name</c> 保持）。
        /// <para>
        /// 布局：保留旧 <see cref="AIStateMachine.Layout"/> 中当前图已不存在状态的键（不因删节点丢历史布局）；
        /// 图里没有「任意状态」节点时移除 "*" 键。空标题状态跳过、重名状态保留先出现者、悬空连线跳过（均写 warnings）。
        /// </para>
        /// </summary>
        /// <param name="document">图文档。</param>
        /// <param name="machine">目标状态机（就地更新）。</param>
        /// <param name="warnings">告警收集（可为 null）。</param>
        public static void SyncToMachine(GraphDocument document, AIStateMachine machine, List<string>? warnings = null)
        {
            if (document == null || machine == null) return;

            // —— 参数表 ——
            var parameters = new List<AIParameterDefinition>();
            foreach (GraphVariableDef v in ParseVariableDefs(document.DomainPayload, warnings))
            {
                if (string.IsNullOrEmpty(v.Name))
                {
                    warnings?.Add("[AI 状态机] 参数表存在空名字变量，已跳过");
                    continue;
                }
                parameters.Add(new AIParameterDefinition(v.Name, ParseParameterType(v.Type), v.DefaultValue ?? string.Empty));
            }
            machine.Parameters.Clear();
            machine.Parameters.AddRange(parameters);

            // —— 状态 / 任意状态节点 ——
            GraphNode? anyNode = null;
            var stateNodes = new List<GraphNode>();
            foreach (GraphNode n in document.Nodes)
            {
                if (string.Equals(n.Kind, KindAnyState, StringComparison.Ordinal))
                {
                    if (anyNode == null) anyNode = n;
                    else warnings?.Add("[AI 状态机] 存在多个「任意状态」节点，仅使用第一个");
                }
                else
                {
                    stateNodes.Add(n);
                }
            }

            var nameById = new Dictionary<string, string>(StringComparer.Ordinal);
            var usedNames = new HashSet<string>(StringComparer.Ordinal);
            var stateOrder = new List<(GraphNode Node, string Name)>();
            machine.States.Clear();
            foreach (GraphNode n in stateNodes)
            {
                string name = (n.Title ?? string.Empty).Trim();
                if (name.Length == 0)
                {
                    warnings?.Add("[AI 状态机] 状态节点标题为空，已跳过");
                    continue;
                }
                if (!usedNames.Add(name))
                {
                    warnings?.Add($"[AI 状态机] 状态重名「{name}」：保留先出现者，跳过后者");
                    continue;
                }
                nameById[n.Id] = name;
                stateOrder.Add((n, name));
                machine.States.Add(new AIStateDefinition(name, GraphParamStore.Get(n.Payload, KeyTag, string.Empty)));
            }

            // —— 初始状态：第一个勾选 isInitial 的状态节点；没有则取首个状态 ——
            string initialState = string.Empty;
            foreach (var (node, name) in stateOrder)
            {
                if (GraphParamStore.GetBool(node.Payload, KeyIsInitial))
                {
                    initialState = name;
                    break;
                }
            }
            if (initialState.Length == 0 && machine.States.Count > 0) initialState = machine.States[0].Name;
            machine.InitialState = initialState;

            // —— 布局：保留旧 Layout 中当前图已不存在的状态键（不丢历史布局）；当前节点/“*” 以图为准 ——
            var layout = new Dictionary<string, XnaVector2>(StringComparer.Ordinal);
            Dictionary<string, XnaVector2>? oldLayout = machine.Layout;
            if (oldLayout != null)
            {
                foreach (KeyValuePair<string, XnaVector2> kv in oldLayout)
                {
                    if (string.Equals(kv.Key, AIStateMachine.AnyStateKey, StringComparison.Ordinal)) continue;
                    if (usedNames.Contains(kv.Key)) continue;
                    layout[kv.Key] = kv.Value;
                }
            }
            foreach (var (node, name) in stateOrder)
                layout[name] = new XnaVector2(node.X, node.Y);
            if (anyNode != null)
                layout[AIStateMachine.AnyStateKey] = new XnaVector2(anyNode.X, anyNode.Y);
            machine.Layout = layout;

            // —— 过渡 ——
            machine.Transitions.Clear();
            foreach (GraphEdge edge in document.Edges)
            {
                bool fromAny = anyNode != null && string.Equals(edge.FromNode, anyNode.Id, StringComparison.Ordinal);
                string fromName;
                if (fromAny)
                {
                    fromName = AIStateMachine.AnyStateKey;
                }
                else if (!nameById.TryGetValue(edge.FromNode, out fromName!))
                {
                    warnings?.Add("[AI 状态机] 过渡的源节点不存在或已删除，已跳过");
                    continue;
                }
                if (!nameById.TryGetValue(edge.ToNode, out string? toName))
                {
                    warnings?.Add("[AI 状态机] 过渡的目标节点不存在或已删除，已跳过");
                    continue;
                }

                string logicText = GraphParamStore.Get(edge.Payload, KeyLogic, "All");
                AIConditionLogic logic = IsAnyLogic(logicText) ? AIConditionLogic.Any : AIConditionLogic.All;
                int priority = GraphParamStore.GetInt(edge.Payload, KeyPriority);
                float minDuration = GraphParamStore.GetFloat(edge.Payload, KeyMinimumDuration);
                var transition = new AIStateTransitionDefinition(fromName, toName, logic, priority, minDuration);

                foreach (GraphConditionRow row in GraphConditionList.Parse(GraphParamStore.Get(edge.Payload, KeyConditions, string.Empty), warnings))
                {
                    AIConditionOperator op;
                    if (!TryParseOperator(row.Mode, out op))
                    {
                        warnings?.Add($"[AI 状态机] 未知条件运算符「{row.Mode}」，已回退 Equals");
                    }
                    transition.Conditions.Add(new AICondition(row.Param ?? string.Empty, op, row.Value ?? string.Empty));
                }
                machine.Transitions.Add(transition);
            }
        }

        // ==================== 内部辅助 ====================

        /// <summary>逻辑文本是否 Any（忽略大小写；其余按 All）。</summary>
        private static bool IsAnyLogic(string? logic)
            => string.Equals(logic, "Any", StringComparison.OrdinalIgnoreCase);

        /// <summary>条件行显示文本（「变量 运算符 [值]」；一元运算符不带值）。</summary>
        private static string FormatConditionRow(in GraphConditionRow row)
        {
            int opIndex = GraphConditionList.IndexOf(ConditionOperatorOptions, row.Mode);
            string label = GraphConditionList.LabelAt(ConditionOperatorOptions, opIndex);
            return GraphConditionList.Summary(row, label, null, null, IsUnaryOperator(row.Mode));
        }

        /// <summary>参数类型文本归一为 Bool/Float/Int/String（无法识别回退 String）。</summary>
        private static string NormalizeValueType(string? type)
        {
            string text = (type ?? string.Empty).Trim();
            if (string.Equals(text, "Bool", StringComparison.OrdinalIgnoreCase)) return "Bool";
            if (string.Equals(text, "Float", StringComparison.OrdinalIgnoreCase)) return "Float";
            if (string.Equals(text, "Int", StringComparison.OrdinalIgnoreCase)) return "Int";
            if (string.Equals(text, "String", StringComparison.OrdinalIgnoreCase)) return "String";
            return "String";
        }

        /// <summary>类型默认值文本（Bool=false、Float/Int="0"、String=""）。</summary>
        private static string DefaultValueForType(string? type) => NormalizeValueType(type) switch
        {
            "Bool" => "false",
            "Float" => "0",
            "Int" => "0",
            _ => string.Empty,
        };

        /// <summary>类型文本 → <see cref="AIParameterType"/>（无法识别回退 String）。</summary>
        private static AIParameterType ParseParameterType(string? type) => NormalizeValueType(type) switch
        {
            "Bool" => AIParameterType.Bool,
            "Float" => AIParameterType.Float,
            "Int" => AIParameterType.Int,
            _ => AIParameterType.String,
        };

        /// <summary>读 JSON 文本属性（字符串原样；数字/布尔转文本；缺失返回空串）。</summary>
        private static string ReadJsonText(JsonElement item, string name)
        {
            if (!item.TryGetProperty(name, out JsonElement v)) return string.Empty;
            switch (v.ValueKind)
            {
                case JsonValueKind.String: return v.GetString() ?? string.Empty;
                case JsonValueKind.Number: return v.GetRawText();
                case JsonValueKind.True: return "true";
                case JsonValueKind.False: return "false";
                default: return string.Empty;
            }
        }

        /// <summary>参数定义 → 通用变量表（SyncFromMachine 写 DomainPayload 用）。</summary>
        private static string FormatVariableDefs(IReadOnlyList<AIParameterDefinition> parameters)
        {
            if (parameters == null || parameters.Count == 0) return string.Empty;
            var defs = new List<GraphVariableDef>(parameters.Count);
            foreach (AIParameterDefinition p in parameters)
            {
                if (p == null) continue;
                defs.Add(new GraphVariableDef
                {
                    Name = p.Name ?? string.Empty,
                    Type = p.Type.ToString(),
                    DefaultValue = p.DefaultValue ?? string.Empty,
                });
            }
            return FormatVariableDefsCore(defs);
        }

        /// <summary>通用变量表 → 参数表（SyncToMachine 解析 DomainPayload 用；与实例 ParseVariables 同口径）。</summary>
        private static IReadOnlyList<GraphVariableDef> ParseVariableDefs(string domainPayload, List<string>? warnings)
        {
            var host = new AIStateMachineGraphHost();
            return host.ParseVariables(domainPayload, warnings);
        }

        /// <summary>变量表 → JSON 数组文本（与实例 FormatVariables 同实现；静态同步路径复用）。</summary>
        private static string FormatVariableDefsCore(IReadOnlyList<GraphVariableDef> variables)
        {
            var host = new AIStateMachineGraphHost();
            return host.FormatVariables(variables);
        }

        /// <summary>条件对应参数的值类型文本：优先参数表声明类型；未声明键按比较值文本猜测。</summary>
        private static string ValueTypeForCondition(AIStateMachine machine, AICondition condition)
        {
            string key = condition.Key ?? string.Empty;
            if (key.Length > 0 && machine.Parameters != null)
            {
                foreach (AIParameterDefinition p in machine.Parameters)
                {
                    if (p != null && string.Equals(p.Name, key, StringComparison.Ordinal))
                        return NormalizeValueType(p.Type.ToString());
                }
            }
            return GuessValueType(condition.Value);
        }

        /// <summary>按比较值文本猜类型（true/false→Bool；整数→Int；小数→Float；其余→String）。</summary>
        private static string GuessValueType(string? value)
        {
            string text = (value ?? string.Empty).Trim();
            if (string.Equals(text, "true", StringComparison.OrdinalIgnoreCase)
                || string.Equals(text, "false", StringComparison.OrdinalIgnoreCase)) return "Bool";
            if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out _)) return "Int";
            if (float.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out float f)
                && !float.IsNaN(f) && !float.IsInfinity(f)) return "Float";
            return "String";
        }
    }
}
