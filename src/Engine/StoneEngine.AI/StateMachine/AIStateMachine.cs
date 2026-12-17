using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;

namespace StoneEngine.AI
{
    /// <summary>AI 状态机参数类型（决定默认值文本如何解析并写入 <see cref="Blackboard"/>）。</summary>
    public enum AIParameterType
    {
        /// <summary>布尔（默认值文本 "true"/"false"，也接受 "1"/"0"）。</summary>
        Bool = 0,
        /// <summary>单精度浮点。</summary>
        Float = 1,
        /// <summary>整数。</summary>
        Int = 2,
        /// <summary>字符串（原样写入，不做解析）。</summary>
        String = 3,
    }

    /// <summary>
    /// 状态机过渡条件的比较运算符。
    /// <para>
    /// 与 <c>.aifsm</c> JSON 短名的对应关系见 <see cref="AIStateMachineAssetIO"/>：
    /// <c>Equals→Eq</c>、<c>NotEquals→Neq</c>、<c>Greater→Gt</c>、<c>GreaterOrEqual→Gte</c>、
    /// <c>Less→Lt</c>、<c>LessOrEqual→Lte</c>，其余同名。
    /// </para>
    /// </summary>
    public enum AIConditionOperator
    {
        /// <summary>相等：先数值容差比较（|a-b| &lt; 1e-4），否则字符串忽略大小写比较；键缺失恒 false。</summary>
        Equals = 0,
        /// <summary>不等：<see cref="Equals"/> 的否定（键缺失时恒 true）。</summary>
        NotEquals = 1,
        /// <summary>大于（仅数值比较；缺失/非数值恒 false）。</summary>
        Greater = 2,
        /// <summary>大于等于（仅数值比较；缺失/非数值恒 false）。</summary>
        GreaterOrEqual = 3,
        /// <summary>小于（仅数值比较；缺失/非数值恒 false）。</summary>
        Less = 4,
        /// <summary>小于等于（仅数值比较；缺失/非数值恒 false）。</summary>
        LessOrEqual = 5,
        /// <summary>为真：把黑板值归一为布尔；键缺失恒 false。</summary>
        IsTrue = 6,
        /// <summary>为假：<see cref="IsTrue"/> 的否定（键缺失恒 true）。</summary>
        IsFalse = 7,
        /// <summary>黑板存在该键（不关心值）。</summary>
        IsSet = 8,
        /// <summary>黑板不存在该键。</summary>
        IsNotSet = 9,
    }

    /// <summary>同一过渡内多条条件的组合逻辑。</summary>
    public enum AIConditionLogic
    {
        /// <summary>全部满足（AND）。</summary>
        All = 0,
        /// <summary>任一满足（OR，短路求值）。</summary>
        Any = 1,
    }

    /// <summary>状态机参数定义：名称、类型与默认值文本（默认值统一以字符串存储，运行时按类型解析）。</summary>
    public sealed class AIParameterDefinition
    {
        /// <summary>创建空参数定义（名称空串、类型 <see cref="AIParameterType.Bool"/>、默认值空串）。</summary>
        public AIParameterDefinition() { }

        /// <summary>创建参数定义。</summary>
        /// <param name="name">参数名（写入黑板的键）。</param>
        /// <param name="type">参数类型。</param>
        /// <param name="defaultValue">默认值文本；空串表示类型默认值（false / 0 / 0 / ""）。</param>
        public AIParameterDefinition(string name, AIParameterType type, string defaultValue = "")
        {
            Name = name ?? string.Empty;
            Type = type;
            DefaultValue = defaultValue ?? string.Empty;
        }

        /// <summary>参数名（写入黑板的键，区分大小写）。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>参数类型；默认 <see cref="AIParameterType.Bool"/>。</summary>
        public AIParameterType Type { get; set; } = AIParameterType.Bool;

        /// <summary>
        /// 默认值文本（统一字符串）：Bool 存 "true"/"false"，Float/Int 存数值文本，String 原样存。
        /// 空串表示使用类型默认值；无法解析时运行时回退到类型默认值，并由 <see cref="AIStateMachine.Validate"/> 报告。
        /// </summary>
        public string DefaultValue { get; set; } = string.Empty;
    }

    /// <summary>状态定义：名称 + 可选用户标签（标签仅作编辑器/用户数据，运行时不解释）。</summary>
    public sealed class AIStateDefinition
    {
        /// <summary>创建空状态定义。</summary>
        public AIStateDefinition() { }

        /// <summary>创建状态定义。</summary>
        /// <param name="name">状态名（在状态机内应唯一）。</param>
        /// <param name="tag">可选用户标签。</param>
        public AIStateDefinition(string name, string tag = "")
        {
            Name = name ?? string.Empty;
            Tag = tag ?? string.Empty;
        }

        /// <summary>状态名。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>可选用户标签（不参与运行时判定）。</summary>
        public string Tag { get; set; } = string.Empty;
    }

    /// <summary>
    /// 过渡条件：引用黑板中的一个键，按 <see cref="Operator"/> 与 <see cref="Value"/> 判定。
    /// <para>比较语义（<see cref="Evaluate"/>）：</para>
    /// <list type="bullet">
    /// <item><see cref="AIConditionOperator.IsSet"/> / <see cref="AIConditionOperator.IsNotSet"/>：只判断黑板是否存在该键；</item>
    /// <item><see cref="AIConditionOperator.IsTrue"/> / <see cref="AIConditionOperator.IsFalse"/>：把值归一为布尔——
    /// bool 原样；数值非零为真（NaN 为假）；字符串去空白后空串为假、"true"/"false" 按布尔解析、数值串按非零判断、其余非空串为真；键缺失归一为假；</item>
    /// <item><see cref="AIConditionOperator.Equals"/> / <see cref="AIConditionOperator.NotEquals"/>：先尝试数值相等
    /// （|a-b| &lt; 1e-4，实际值可为数值类型或数值字符串，比较值必须可解析为数值），否则按字符串忽略大小写比较；
    /// 键缺失时 <c>Equals</c> 恒 false、<c>NotEquals</c> 恒 true；</item>
    /// <item><see cref="AIConditionOperator.Greater"/> / <see cref="AIConditionOperator.GreaterOrEqual"/> /
    /// <see cref="AIConditionOperator.Less"/> / <see cref="AIConditionOperator.LessOrEqual"/>：只做数值比较，
    /// 键缺失或任一侧非数值恒 false；</item>
    /// <item>键为空/空白的条件恒 false（避免缺少 key 的坏条件意外通过，尤其 <c>IsNotSet</c>）。</item>
    /// </list>
    /// </summary>
    public sealed class AICondition
    {
        /// <summary>数值相等/不等的容差。</summary>
        public const double NumericEpsilon = 1e-4;

        /// <summary>创建空条件（键空、运算符 <see cref="AIConditionOperator.Equals"/>、值空）。</summary>
        public AICondition() { }

        /// <summary>创建条件。</summary>
        /// <param name="key">黑板键名。</param>
        /// <param name="op">比较运算符。</param>
        /// <param name="value">比较值文本。</param>
        public AICondition(string key, AIConditionOperator op, string value = "")
        {
            Key = key ?? string.Empty;
            Operator = op;
            Value = value ?? string.Empty;
        }

        /// <summary>黑板键名（区分大小写）。</summary>
        public string Key { get; set; } = string.Empty;

        /// <summary>比较运算符；默认 <see cref="AIConditionOperator.Equals"/>。</summary>
        public AIConditionOperator Operator { get; set; } = AIConditionOperator.Equals;

        /// <summary>比较值文本（统一为字符串；数值比较时按不变文化解析）。</summary>
        public string Value { get; set; } = string.Empty;

        /// <summary>
        /// 在给定黑板上判定本条件是否成立（纯判定、无副作用）。
        /// 键为空/空白恒 false；<paramref name="board"/> 为 null 时返回 false。
        /// </summary>
        /// <param name="board">要判定的黑板。</param>
        /// <returns>条件成立返回 true。</returns>
        public bool Evaluate(Blackboard board)
        {
            if (board == null) return false;
            string key = Key ?? string.Empty;
            if (string.IsNullOrWhiteSpace(key)) return false;

            // —— 存在性 / 布尔归一：不需要比较值 ——
            switch (Operator)
            {
                case AIConditionOperator.IsSet:
                    return board.Has(key);
                case AIConditionOperator.IsNotSet:
                    return !board.Has(key);
                case AIConditionOperator.IsTrue:
                    return board.TryGet(key, out object? truthy) && AIParameterValueParser.NormalizeBool(truthy);
                case AIConditionOperator.IsFalse:
                    return !(board.TryGet(key, out object? falsy) && AIParameterValueParser.NormalizeBool(falsy));
            }

            // —— 比较类：键缺失时 Equals 恒 false / NotEquals 恒 true / 大小比较恒 false ——
            bool exists = board.TryGet(key, out object? actual);
            string expected = Value ?? string.Empty;

            switch (Operator)
            {
                case AIConditionOperator.Equals:
                    return exists && ValuesEqual(actual, expected);
                case AIConditionOperator.NotEquals:
                    return !(exists && ValuesEqual(actual, expected));
                case AIConditionOperator.Greater:
                case AIConditionOperator.GreaterOrEqual:
                case AIConditionOperator.Less:
                case AIConditionOperator.LessOrEqual:
                {
                    if (!exists) return false;
                    if (!AIParameterValueParser.TryGetNumber(actual, out double a)) return false;
                    if (!AIParameterValueParser.TryParseNumber(expected, out double b)) return false;
                    switch (Operator)
                    {
                        case AIConditionOperator.Greater: return a > b;
                        case AIConditionOperator.GreaterOrEqual: return a >= b;
                        case AIConditionOperator.Less: return a < b;
                        default: return a <= b;
                    }
                }
                default:
                    return false;
            }
        }

        /// <summary>相等判定：两侧都能取到数值时按 |a-b| &lt; 1e-4；否则按字符串忽略大小写比较。</summary>
        private static bool ValuesEqual(object? actual, string expected)
        {
            if (AIParameterValueParser.TryGetNumber(actual, out double a)
                && AIParameterValueParser.TryParseNumber(expected, out double b))
            {
                if (double.IsNaN(a) && double.IsNaN(b)) return true; // NaN 与 "NaN" 视为相等
                return Math.Abs(a - b) < NumericEpsilon;
            }
            return string.Equals(AIParameterValueParser.ToText(actual), expected, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// 状态过渡定义：从 <see cref="From"/> 到 <see cref="To"/>，满足条件且当前状态停留时间达到 <see cref="MinimumDuration"/> 时触发。
    /// <para>
    /// <see cref="From"/> 为 <c>"*"</c>、空串或 null 表示 AnyState（任意当前状态都可触发）。
    /// 判定顺序：优先级 <see cref="Priority"/> 大者先判，同优先级按声明顺序；每 Tick 至多触发一条过渡。
    /// 条件列表为空（或 <see cref="Logic"/> 对空列表）视为无条件通过。
    /// </para>
    /// </summary>
    public sealed class AIStateTransitionDefinition
    {
        private List<AICondition> _conditions = new List<AICondition>();

        /// <summary>创建空过渡（From="*"、To 空、All、优先级 0、最短停留 0）。</summary>
        public AIStateTransitionDefinition() { }

        /// <summary>创建过渡。</summary>
        /// <param name="from">源状态名；<c>"*"</c> 或空表示 AnyState。</param>
        /// <param name="to">目标状态名。</param>
        /// <param name="logic">条件组合逻辑。</param>
        /// <param name="priority">优先级（大者先判）。</param>
        /// <param name="minimumDuration">当前状态最短停留时间（秒）；&lt;=0 表示不限制。</param>
        public AIStateTransitionDefinition(string from, string to, AIConditionLogic logic = AIConditionLogic.All,
            int priority = 0, float minimumDuration = 0f)
        {
            From = from ?? "*";
            To = to ?? string.Empty;
            Logic = logic;
            Priority = priority;
            MinimumDuration = minimumDuration;
        }

        /// <summary>源状态名；<c>"*"</c>、空串或 null 表示 AnyState。默认 <c>"*"</c>。</summary>
        public string From { get; set; } = "*";

        /// <summary>目标状态名；空串或未定义的状态在运行时被忽略（保留在模型中供编辑器修复）。</summary>
        public string To { get; set; } = string.Empty;

        /// <summary>条件组合逻辑；默认 <see cref="AIConditionLogic.All"/>。空条件列表无论 All/Any 都视为通过。</summary>
        public AIConditionLogic Logic { get; set; } = AIConditionLogic.All;

        /// <summary>条件列表；空列表 = 无条件通过。可整体赋值（null 归一为空列表）或就地增删。</summary>
        public List<AICondition> Conditions
        {
            get => _conditions;
            set => _conditions = value ?? new List<AICondition>();
        }

        /// <summary>优先级：数值大者先判定；同优先级按过渡在列表中的声明顺序（先声明先判）。</summary>
        public int Priority { get; set; }

        /// <summary>当前状态最短停留时间（秒）：当前状态已停留时间小于该值时该过渡不触发；&lt;=0 表示不限制。</summary>
        public float MinimumDuration { get; set; }

        /// <summary>是否 AnyState 过渡（<see cref="From"/> 为空或等于 <c>"*"</c>）。</summary>
        public bool IsAnyState => string.IsNullOrEmpty(From) || From == "*";
    }

    /// <summary>
    /// AI 状态机资产（纯数据描述，可被多个 <see cref="AIStateMachineInstance"/> 共享）：
    /// 状态、过渡、参数定义与初始状态。运行时游标、计时与参数值都在实例中。
    /// <para>
    /// 未知 From/To 的状态保留在模型中（便于编辑器修复），运行时忽略；
    /// 初始状态缺失或未知时实例回退到第一个状态。问题清单由 <see cref="Validate"/> 给出。
    /// </para>
    /// <para>
    /// <see cref="Layout"/> 是不可选的编辑器布局（状态名/<c>"*"</c> → 画布坐标），仅随 .aifsm 存取，
    /// <b>不参与 <see cref="Validate"/> 与运行语义</b>。
    /// </para>
    /// </summary>
    public sealed class AIStateMachine
    {
        private List<AIStateDefinition> _states = new List<AIStateDefinition>();
        private List<AIStateTransitionDefinition> _transitions = new List<AIStateTransitionDefinition>();
        private List<AIParameterDefinition> _parameters = new List<AIParameterDefinition>();
        private Dictionary<string, Vector2> _layout = new Dictionary<string, Vector2>(StringComparer.Ordinal);

        /// <summary>
        /// AnyState 关键字（<c>"*"</c>）：过渡的 <see cref="AIStateTransitionDefinition.From"/> 与
        /// <see cref="Layout"/> 中「任意状态节点」统一使用该键。
        /// </summary>
        public const string AnyStateKey = "*";

        /// <summary>创建空状态机。</summary>
        public AIStateMachine() { }

        /// <summary>创建状态机。</summary>
        /// <param name="name">状态机名称。</param>
        /// <param name="initialState">初始状态名（可空，运行时会回退到第一个状态）。</param>
        public AIStateMachine(string name, string? initialState = null)
        {
            Name = name ?? string.Empty;
            InitialState = initialState ?? string.Empty;
        }

        /// <summary>状态机名称（便于编辑器与调试显示）。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>初始状态名；缺失/未知时实例回退到第一个合法状态（<see cref="Validate"/> 会报告）。</summary>
        public string InitialState { get; set; } = string.Empty;

        /// <summary>状态列表；可整体赋值（null 归一为空列表）或就地增删。</summary>
        public List<AIStateDefinition> States
        {
            get => _states;
            set => _states = value ?? new List<AIStateDefinition>();
        }

        /// <summary>过渡列表；声明顺序即同优先级下的判定顺序。</summary>
        public List<AIStateTransitionDefinition> Transitions
        {
            get => _transitions;
            set => _transitions = value ?? new List<AIStateTransitionDefinition>();
        }

        /// <summary>参数定义列表（构造实例/Reset 时按类型解析默认值并写入黑板）。</summary>
        public List<AIParameterDefinition> Parameters
        {
            get => _parameters;
            set => _parameters = value ?? new List<AIParameterDefinition>();
        }

        /// <summary>
        /// 可选编辑器布局：状态名（或 <see cref="AnyStateKey"/> = <c>"*"</c> 任意状态节点）→ 画布坐标；
        /// 缺省为空字典（旧 .aifsm 无 <c>layout</c> 字段 → 空）。仅供图编辑器保存/恢复节点位置，
        /// <b>不参与 <see cref="Validate"/> 与运行语义</b>（实例推演完全忽略它）。
        /// <para>
        /// 键区分大小写（与状态名一致）；不校验状态是否存在——已删除状态的布局可原样保留（写回不丢失）；
        /// 可整体赋值（null 归一为空字典）或就地增删（<c>Layout["Patrol"] = new Vector2(120, 80)</c>）。
        /// 直接写入字典的非有限坐标/空键在 <see cref="AIStateMachineAssetIO.ToJson"/> 导出时会被跳过；
        /// <see cref="SetLayout(string, Vector2)"/> 对空键或非有限坐标直接忽略。
        /// </para>
        /// </summary>
        public Dictionary<string, Vector2> Layout
        {
            get => _layout;
            set => _layout = value ?? new Dictionary<string, Vector2>(StringComparer.Ordinal);
        }

        /// <summary>尝试读取指定状态的布局坐标；键不存在或 <paramref name="state"/> 为空时返回 false（position=default）。</summary>
        /// <param name="state">状态名或 <see cref="AnyStateKey"/>（<c>"*"</c>）。</param>
        /// <param name="position">取到的坐标；失败为 default。</param>
        public bool TryGetLayout(string state, out Vector2 position)
        {
            if (string.IsNullOrEmpty(state)) { position = default; return false; }
            return _layout.TryGetValue(state, out position);
        }

        /// <summary>写入/更新布局坐标；<paramref name="state"/> 为空或坐标非有限（NaN/Infinity）时忽略。</summary>
        /// <param name="state">状态名或 <see cref="AnyStateKey"/>（<c>"*"</c>）。</param>
        /// <param name="x">画布 X 坐标。</param>
        /// <param name="y">画布 Y 坐标。</param>
        public void SetLayout(string state, float x, float y) => SetLayout(state, new Vector2(x, y));

        /// <summary>写入/更新布局坐标；<paramref name="state"/> 为空或坐标非有限（NaN/Infinity）时忽略。</summary>
        /// <param name="state">状态名或 <see cref="AnyStateKey"/>（<c>"*"</c>）。</param>
        /// <param name="position">画布坐标。</param>
        public void SetLayout(string state, Vector2 position)
        {
            if (string.IsNullOrEmpty(state)) return;
            if (!float.IsFinite(position.X) || !float.IsFinite(position.Y)) return;
            _layout[state] = position;
        }

        /// <summary>移除指定状态的布局项（不存在或 <paramref name="state"/> 为空时无操作）。</summary>
        /// <param name="state">状态名或 <see cref="AnyStateKey"/>（<c>"*"</c>）。</param>
        public void RemoveLayout(string state)
        {
            if (string.IsNullOrEmpty(state)) return;
            _layout.Remove(state);
        }

        /// <summary>按名称查找状态（区分大小写）；不存在或名称为空返回 null。</summary>
        /// <param name="name">状态名。</param>
        public AIStateDefinition? FindState(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            for (int i = 0; i < _states.Count; i++)
            {
                AIStateDefinition? state = _states[i];
                if (state != null && string.Equals(state.Name, name, StringComparison.Ordinal)) return state;
            }
            return null;
        }

        /// <summary>
        /// 校验模型并返回问题文本清单（空列表 = 未发现问题）。
        /// <para>覆盖：没有任何状态、状态/参数缺名或重名、初始状态缺失/未知、过渡缺少目标状态、
        /// 过渡引用了不存在的源/目标状态、条件缺少 key、大小比较条件的比较值不是数值、
        /// 参数类型/默认值无法解析、过渡最短停留时间为负、未知运算符等。</para>
        /// <para>注意：条件引用未在 <see cref="Parameters"/> 中声明的键<b>不算</b>问题——
        /// 黑板键可由脚本或外部系统直接写入，参数表只负责默认值。</para>
        /// </summary>
        public List<string> Validate()
        {
            var issues = new List<string>();

            // —— 状态 ——
            if (_states.Count == 0) issues.Add("状态机没有任何状态");
            var stateNames = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < _states.Count; i++)
            {
                AIStateDefinition? state = _states[i];
                if (state == null) { issues.Add($"状态 #{i + 1} 为空项"); continue; }
                if (string.IsNullOrWhiteSpace(state.Name)) { issues.Add($"状态 #{i + 1} 缺少名称"); continue; }
                if (!stateNames.Add(state.Name)) issues.Add($"状态名重复：「{state.Name}」");
            }

            // —— 参数 ——
            var parameterNames = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < _parameters.Count; i++)
            {
                AIParameterDefinition? parameter = _parameters[i];
                if (parameter == null) { issues.Add($"参数 #{i + 1} 为空项"); continue; }
                if (string.IsNullOrWhiteSpace(parameter.Name)) { issues.Add($"参数 #{i + 1} 缺少名称"); continue; }
                if (!parameterNames.Add(parameter.Name)) issues.Add($"参数名重复：「{parameter.Name}」");
                if (!Enum.IsDefined(typeof(AIParameterType), parameter.Type))
                {
                    issues.Add($"参数「{parameter.Name}」的类型值无效（{(int)parameter.Type}）");
                    continue;
                }
                if (parameter.Type == AIParameterType.String) continue;
                if (string.IsNullOrWhiteSpace(parameter.DefaultValue)) continue; // 空 = 类型默认值
                if (!AIParameterValueParser.TryParseDefault(parameter.Type, parameter.DefaultValue, out _))
                    issues.Add($"参数「{parameter.Name}」的默认值「{parameter.DefaultValue}」无法解析为 {parameter.Type}");
            }

            // —— 初始状态 ——
            if (_states.Count > 0)
            {
                if (string.IsNullOrWhiteSpace(InitialState))
                    issues.Add("未设置初始状态（initialState），运行时会回退到第一个状态");
                else if (FindState(InitialState) == null)
                    issues.Add($"初始状态「{InitialState}」不存在于状态列表中");
            }

            // —— 过渡 ——
            for (int i = 0; i < _transitions.Count; i++)
            {
                AIStateTransitionDefinition? transition = _transitions[i];
                string label = $"过渡 #{i + 1}";
                if (transition == null) { issues.Add($"{label} 为空项"); continue; }

                if (string.IsNullOrWhiteSpace(transition.To))
                    issues.Add($"{label} 缺少目标状态（to）");
                else if (FindState(transition.To) == null)
                    issues.Add($"{label} 的目标状态「{transition.To}」不存在");

                if (!transition.IsAnyState && FindState(transition.From) == null)
                    issues.Add($"{label} 的源状态「{transition.From}」不存在");

                if (transition.MinimumDuration < 0f)
                    issues.Add($"{label} 的最短停留时间不能为负（{transition.MinimumDuration}）");

                List<AICondition> conditions = transition.Conditions;
                for (int c = 0; c < conditions.Count; c++)
                {
                    AICondition? condition = conditions[c];
                    if (condition == null) { issues.Add($"{label} 的第 {c + 1} 条条件为空项"); continue; }
                    if (string.IsNullOrWhiteSpace(condition.Key))
                        issues.Add($"{label} 的第 {c + 1} 条条件缺少参数键（key）");
                    if (!Enum.IsDefined(typeof(AIConditionOperator), condition.Operator))
                    {
                        issues.Add($"{label} 的第 {c + 1} 条条件运算符值无效（{(int)condition.Operator}）");
                        continue;
                    }
                    if (IsOrderingOperator(condition.Operator)
                        && !AIParameterValueParser.TryParseNumber(condition.Value, out _))
                    {
                        issues.Add($"{label} 的第 {c + 1} 条条件使用 {condition.Operator}，但比较值「{condition.Value}」不是数值");
                    }
                }
            }

            return issues;
        }

        /// <summary>是否为大小比较运算符（仅数值比较）。</summary>
        internal static bool IsOrderingOperator(AIConditionOperator op)
            => op == AIConditionOperator.Greater || op == AIConditionOperator.GreaterOrEqual
               || op == AIConditionOperator.Less || op == AIConditionOperator.LessOrEqual;
    }

    /// <summary>
    /// AI 状态机运行时实例：持有一份独立的黑板、当前/上一状态、状态停留计时与过渡计数。
    /// <para>
    /// 生命周期：构造时写入参数默认值并进入合法初始状态（<see cref="AIStateMachine.InitialState"/> 缺失/未知时
    /// 回退到第一个合法状态）；<see cref="Tick"/> 推进时间并最多触发一条过渡；
    /// <see cref="ForceState"/> 强制切换（不触发 <see cref="TransitionFired"/>）；
    /// <see cref="Reset"/> 回到初始状态、清零计时并重置黑板默认值。
    /// </para>
    /// <para>
    /// 事件：<see cref="StateChanged"/>（from, to）在过渡触发或 <see cref="ForceState"/> 时触发，
    /// 构造/Reset 的初始进入<b>不</b>触发；<see cref="TransitionFired"/> 在过渡触发时携带命中的过渡定义。
    /// 过渡触发时先发 <see cref="TransitionFired"/> 再发 <see cref="StateChanged"/>（两者触发时状态与计数均已更新）。
    /// </para>
    /// </summary>
    public sealed class AIStateMachineInstance
    {
        /// <summary>过渡判定的最小时间容差（秒）：避免 0.1×10 之类的浮点累加误差导致最短停留晚一帧触发。</summary>
        private const float MinimumDurationEpsilon = 1e-5f;

        private readonly AIStateMachine _machine;
        private string _currentState = string.Empty;
        private string _previousState = string.Empty;
        private float _stateTime;
        private float _totalTime;
        private int _transitionCount;

        /// <summary>
        /// 使用指定状态机资产创建实例：写入参数默认值并进入初始状态（未知/缺失时回退到第一个合法状态）。
        /// 初始进入不触发 <see cref="StateChanged"/>。无状态时 <see cref="CurrentState"/> 为空串、<see cref="Tick"/> 空转。
        /// </summary>
        /// <param name="machine">状态机资产（不可为 null）。</param>
        public AIStateMachineInstance(AIStateMachine machine)
        {
            _machine = machine ?? throw new ArgumentNullException(nameof(machine));
            ApplyParameterDefaults();
            _currentState = ResolveInitialState();
        }

        /// <summary>所依据的状态机资产。</summary>
        public AIStateMachine Machine => _machine;

        /// <summary>当前状态名；无状态时为空串。</summary>
        public string CurrentState => _currentState;

        /// <summary>上一个状态名（最近一次 <see cref="ForceState"/> 或过渡的来源）；初始/Reset 后为空串。</summary>
        public string PreviousState => _previousState;

        /// <summary>在当前状态已停留的时长（秒）；进入新状态/ForceState 时清零。</summary>
        public float StateTime => _stateTime;

        /// <summary>实例累计推进的总时长（秒，不含 Reset 前的部分）；Reset 清零。</summary>
        public float TotalTime => _totalTime;

        /// <summary>本实例独占的参数黑板（构造/Reset 时写入参数默认值）。</summary>
        public Blackboard Blackboard { get; } = new Blackboard();

        /// <summary>已触发的过渡次数（<see cref="ForceState"/> 不计入）；Reset 清零。</summary>
        public int TransitionCount => _transitionCount;

        /// <summary>状态变化事件（from, to）：过渡触发或 <see cref="ForceState"/> 时触发；初始进入与 Reset 不触发。</summary>
        public event Action<string, string>? StateChanged;

        /// <summary>过渡触发事件：参数为命中的过渡定义；在 <see cref="StateChanged"/> 之前触发。</summary>
        public event Action<AIStateTransitionDefinition>? TransitionFired;

        /// <summary>
        /// 推进状态机：先累加时间（仅正有限 deltaTime），再检索过渡。
        /// <para>
        /// 过渡检索：源状态为当前状态或 AnyState（AnyState 过渡在目标等于当前状态时跳过，避免每帧重复进入）；
        /// 目标状态必须存在；当前状态停留时间须达到 <see cref="AIStateTransitionDefinition.MinimumDuration"/>；
        /// 条件按 <see cref="AIStateTransitionDefinition.Logic"/> 组合判定（空条件无条件通过）。
        /// 在全部满足的过渡中取 <see cref="AIStateTransitionDefinition.Priority"/> 最大者，同优先级取声明顺序靠前者；
        /// 每 Tick 至多触发一条。触发后重置当前状态停留时间、TransitionCount 自增，并依次触发
        /// <see cref="TransitionFired"/> 与 <see cref="StateChanged"/>。
        /// </para>
        /// <para>无状态时直接返回（空转）；当前状态若被外部从模型删除，会无事件地回退到初始状态。</para>
        /// </summary>
        /// <param name="deltaTime">帧间隔（秒）；&lt;=0 或非有限值不累加时间，但仍会判定一次过渡。</param>
        public void Tick(float deltaTime)
        {
            if (_machine.States.Count == 0) return;
            if (string.IsNullOrEmpty(_currentState) || _machine.FindState(_currentState) == null)
            {
                // 当前状态被外部从模型删除（编辑器热改）：无事件回退到初始状态，避免卡在无效状态。
                _currentState = ResolveInitialState();
                _stateTime = 0f;
                if (string.IsNullOrEmpty(_currentState)) return;
            }

            if (deltaTime > 0f && float.IsFinite(deltaTime))
            {
                _stateTime += deltaTime;
                _totalTime += deltaTime;
            }

            AIStateTransitionDefinition? chosen = null;
            List<AIStateTransitionDefinition> transitions = _machine.Transitions;
            for (int i = 0; i < transitions.Count; i++)
            {
                AIStateTransitionDefinition? transition = transitions[i];
                if (transition == null) continue;

                // 源状态匹配：AnyState 或与当前状态同名；AnyState 不重复进入当前状态。
                bool anyState = transition.IsAnyState;
                if (anyState)
                {
                    if (string.Equals(transition.To, _currentState, StringComparison.Ordinal)) continue;
                }
                else if (!string.Equals(transition.From, _currentState, StringComparison.Ordinal))
                {
                    continue;
                }

                // 目标状态必须存在且非空；未知/空目标保留在模型中但运行时忽略。
                if (string.IsNullOrEmpty(transition.To) || _machine.FindState(transition.To) == null) continue;

                // 最短停留：负值/0/NaN 视为不限制；带小容差避免浮点累加误差。
                if (transition.MinimumDuration > 0f
                    && _stateTime + MinimumDurationEpsilon < transition.MinimumDuration) continue;

                if (!EvaluateTransitionConditions(transition)) continue;

                // 优先级大者优先；同优先级保留先声明的（不替换）。
                if (chosen == null || transition.Priority > chosen.Priority) chosen = transition;
            }

            if (chosen == null) return;

            string from = _currentState;
            string to = chosen.To;
            _previousState = from;
            _currentState = to;
            _stateTime = 0f;
            _transitionCount++;
            TransitionFired?.Invoke(chosen);
            StateChanged?.Invoke(from, to);
        }

        /// <summary>
        /// 强制切换到指定状态（绕过过渡条件、最短停留与优先级）：重置当前状态停留时间，
        /// 设置 <see cref="PreviousState"/>，并触发 <see cref="StateChanged"/>（即使目标就是当前状态）；
        /// 不计入 <see cref="TransitionCount"/>，不触发 <see cref="TransitionFired"/>。
        /// 目标状态不存在（或为空）时忽略，不产生任何变化与事件。
        /// </summary>
        /// <param name="state">目标状态名。</param>
        public void ForceState(string state)
        {
            if (string.IsNullOrEmpty(state) || _machine.FindState(state) == null) return;
            string from = _currentState;
            _previousState = from;
            _currentState = state;
            _stateTime = 0f;
            StateChanged?.Invoke(from, state);
        }

        /// <summary>
        /// 重置实例：回到初始状态（未知/缺失回退第一个合法状态）、清零 StateTime/TotalTime/TransitionCount、
        /// 清空黑板并重新写入参数默认值。不触发 <see cref="StateChanged"/> / <see cref="TransitionFired"/>。
        /// </summary>
        public void Reset()
        {
            _previousState = string.Empty;
            _stateTime = 0f;
            _totalTime = 0f;
            _transitionCount = 0;
            Blackboard.Clear();
            ApplyParameterDefaults();
            _currentState = ResolveInitialState();
        }

        /// <summary>写入布尔参数（转发到 <see cref="Blackboard"/>）。</summary>
        /// <param name="name">参数名（黑板键）。</param>
        /// <param name="value">值。</param>
        public void SetParameter(string name, bool value) => Blackboard.Set(name, value);

        /// <summary>写入浮点参数（转发到 <see cref="Blackboard"/>）。</summary>
        /// <param name="name">参数名（黑板键）。</param>
        /// <param name="value">值。</param>
        public void SetParameter(string name, float value) => Blackboard.Set(name, value);

        /// <summary>写入整数参数（转发到 <see cref="Blackboard"/>）。</summary>
        /// <param name="name">参数名（黑板键）。</param>
        /// <param name="value">值。</param>
        public void SetParameter(string name, int value) => Blackboard.Set(name, value);

        /// <summary>写入字符串参数（转发到 <see cref="Blackboard"/>）。</summary>
        /// <param name="name">参数名（黑板键）。</param>
        /// <param name="value">值；null 归一为空字符串。</param>
        public void SetParameter(string name, string? value) => Blackboard.Set(name, value ?? string.Empty);

        /// <summary>
        /// 结构性判断能否从当前状态过渡到 <paramref name="state"/>：
        /// 目标状态必须存在，且存在一条源为当前状态或 AnyState、目标为该状态的过渡。
        /// <para>不评估条件、最短停留与优先级（即"图上可达"）；AnyState 到当前状态自身的过渡不算。</para>
        /// </summary>
        /// <param name="state">目标状态名。</param>
        /// <returns>存在可用过渡返回 true。</returns>
        public bool CanTransitionTo(string state)
        {
            if (string.IsNullOrEmpty(state) || _machine.FindState(state) == null) return false;
            List<AIStateTransitionDefinition> transitions = _machine.Transitions;
            for (int i = 0; i < transitions.Count; i++)
            {
                AIStateTransitionDefinition? transition = transitions[i];
                if (transition == null || !string.Equals(transition.To, state, StringComparison.Ordinal)) continue;
                if (transition.IsAnyState)
                {
                    if (string.Equals(state, _currentState, StringComparison.Ordinal)) continue;
                    return true;
                }
                if (string.Equals(transition.From, _currentState, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        // ==================== 内部实现 ====================

        /// <summary>初始状态：合法 InitialState 优先；否则回退到第一个合法（非空名）状态；无合法状态返回空串。</summary>
        private string ResolveInitialState()
        {
            List<AIStateDefinition> states = _machine.States;
            if (states.Count == 0) return string.Empty;
            string initial = _machine.InitialState ?? string.Empty;
            if (initial.Length > 0 && _machine.FindState(initial) != null) return initial;
            for (int i = 0; i < states.Count; i++)
            {
                AIStateDefinition? state = states[i];
                if (state != null && !string.IsNullOrEmpty(state.Name)) return state.Name;
            }
            return string.Empty;
        }

        /// <summary>按参数定义写入默认值（无法解析/未知类型回退到类型默认值；空名跳过）。</summary>
        private void ApplyParameterDefaults()
        {
            List<AIParameterDefinition> parameters = _machine.Parameters;
            for (int i = 0; i < parameters.Count; i++)
            {
                AIParameterDefinition? parameter = parameters[i];
                if (parameter == null || string.IsNullOrEmpty(parameter.Name)) continue;
                Blackboard.Set(parameter.Name, AIParameterValueParser.GetDefault(parameter.Type, parameter.DefaultValue));
            }
        }

        /// <summary>判定一条过渡的条件组合（空条件无条件通过；null 条件在 All 下令失败、在 Any 下跳过）。</summary>
        private bool EvaluateTransitionConditions(AIStateTransitionDefinition transition)
        {
            List<AICondition> conditions = transition.Conditions;
            if (conditions.Count == 0) return true;

            if (transition.Logic == AIConditionLogic.Any)
            {
                for (int i = 0; i < conditions.Count; i++)
                {
                    AICondition? condition = conditions[i];
                    if (condition != null && condition.Evaluate(Blackboard)) return true;
                }
                return false;
            }

            for (int i = 0; i < conditions.Count; i++)
            {
                AICondition? condition = conditions[i];
                if (condition == null || !condition.Evaluate(Blackboard)) return false;
            }
            return true;
        }
    }

    /// <summary>
    /// 参数值与条件比较的共享转换助手（内部）：默认值解析、数值提取、布尔归一与文本化。
    /// 状态机、黑板与 <c>.aifsm</c> IO 使用同一套规则，保证三处语义一致。
    /// </summary>
    internal static class AIParameterValueParser
    {
        /// <summary>解析数值文本（去空白、不变文化、NumberStyles.Float；允许 NaN/Infinity 字面量）。</summary>
        public static bool TryParseNumber(string? text, out double number)
        {
            number = 0d;
            if (string.IsNullOrWhiteSpace(text)) return false;
            return double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out number);
        }

        /// <summary>从任意值提取数值：数值类型直接转换；字符串按 <see cref="TryParseNumber"/>；bool/其它对象不算数值。</summary>
        public static bool TryGetNumber(object? value, out double number)
        {
            switch (value)
            {
                case float f: number = f; return true;
                case double d: number = d; return true;
                case int i: number = i; return true;
                case long l: number = l; return true;
                case short s: number = s; return true;
                case byte b: number = b; return true;
                case sbyte sb: number = sb; return true;
                case ushort us: number = us; return true;
                case uint ui: number = ui; return true;
                case ulong ul: number = ul; return true;
                case decimal m: number = (double)m; return true;
                case string text: return TryParseNumber(text, out number);
                default: number = 0d; return false;
            }
        }

        /// <summary>
        /// 把任意值归一为布尔：null→false；bool 原样；数值非零为真（NaN 为假）；
        /// 字符串去空白后：空→false、true/false→解析值、数值串→非零判断、其余非空→true；其它非 null 对象→true。
        /// </summary>
        public static bool NormalizeBool(object? value)
        {
            switch (value)
            {
                case null: return false;
                case bool b: return b;
                case float f: return !float.IsNaN(f) && f != 0f;
                case double d: return !double.IsNaN(d) && d != 0d;
                case decimal m: return m != 0m;
                case int i: return i != 0;
                case long l: return l != 0;
                case short s: return s != 0;
                case byte by: return by != 0;
                case sbyte sb: return sb != 0;
                case ushort us: return us != 0;
                case uint ui: return ui != 0;
                case ulong ul: return ul != 0;
                case string text:
                {
                    string trimmed = text.Trim();
                    if (trimmed.Length == 0) return false;
                    if (bool.TryParse(trimmed, out bool parsedBool)) return parsedBool;
                    if (TryParseNumber(trimmed, out double number)) return !double.IsNaN(number) && number != 0d;
                    return true;
                }
                default: return true;
            }
        }

        /// <summary>把值转为用于字符串比较/显示的文本：bool 为 "true"/"false"，数值用不变文化（"R" 往返格式）。</summary>
        public static string ToText(object? value)
        {
            switch (value)
            {
                case null: return string.Empty;
                case string s: return s;
                case bool b: return b ? "true" : "false";
                case float f: return f.ToString("R", CultureInfo.InvariantCulture);
                case double d: return d.ToString("R", CultureInfo.InvariantCulture);
                case IFormattable formattable: return formattable.ToString(null, CultureInfo.InvariantCulture) ?? string.Empty;
                default: return value.ToString() ?? string.Empty;
            }
        }

        /// <summary>
        /// 按参数类型解析默认值文本：空文本视为类型默认值（Bool=false / Float=0 / Int=0 / String=""）；
        /// 无法解析返回 false，并通过 <paramref name="value"/> 回退到类型默认值。
        /// Bool 额外接受 "1"/"0"；String 恒成功且原样保留。
        /// </summary>
        public static bool TryParseDefault(AIParameterType type, string? text, out object? value)
        {
            string raw = text ?? string.Empty;
            switch (type)
            {
                case AIParameterType.Bool:
                {
                    string trimmed = raw.Trim();
                    if (trimmed.Length == 0) { value = false; return true; }
                    if (bool.TryParse(trimmed, out bool parsed)) { value = parsed; return true; }
                    if (trimmed == "1") { value = true; return true; }
                    if (trimmed == "0") { value = false; return true; }
                    value = false;
                    return false;
                }
                case AIParameterType.Float:
                {
                    string trimmed = raw.Trim();
                    if (trimmed.Length == 0) { value = 0f; return true; }
                    if (float.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out float parsed))
                    {
                        value = parsed;
                        return true;
                    }
                    value = 0f;
                    return false;
                }
                case AIParameterType.Int:
                {
                    string trimmed = raw.Trim();
                    if (trimmed.Length == 0) { value = 0; return true; }
                    if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
                    {
                        value = parsed;
                        return true;
                    }
                    value = 0;
                    return false;
                }
                case AIParameterType.String:
                    value = raw;
                    return true;
                default:
                    value = raw;
                    return true;
            }
        }

        /// <summary>按类型取得默认值对象（解析失败/未知类型回退到类型默认值）。</summary>
        public static object GetDefault(AIParameterType type, string? text)
        {
            switch (type)
            {
                case AIParameterType.Bool:
                    return TryParseDefault(type, text, out object? boolValue) && boolValue is bool b ? b : false;
                case AIParameterType.Float:
                    return TryParseDefault(type, text, out object? floatValue) && floatValue is float f ? f : 0f;
                case AIParameterType.Int:
                    return TryParseDefault(type, text, out object? intValue) && intValue is int i ? i : 0;
                case AIParameterType.String:
                    return text ?? string.Empty;
                default:
                    return text ?? string.Empty;
            }
        }
    }
}
