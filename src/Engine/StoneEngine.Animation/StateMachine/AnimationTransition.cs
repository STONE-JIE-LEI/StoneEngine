using System;
using System.Collections.Generic;

namespace StoneEngine.Animation
{
    /// <summary>过渡条件的比较方式。</summary>
    /// <remarks>
    /// <see cref="If"/> / <see cref="IfNot"/> 是<b>旧式布尔/触发器语义</b>（触发器命中即消费）；
    /// 其余 6 种是<b>类型化比较</b>，按 <see cref="AnimationCondition.ValueType"/> 解释比较值。
    /// 编辑器统一用 6 种运算符文本（<c>&gt; &lt; &gt;= &lt;= == !=</c>）展示。
    /// </remarks>
    public enum AnimationConditionMode
    {
        /// <summary>布尔参数为真，或触发器已置位（判定命中后自动消费该触发器）。</summary>
        If = 0,
        /// <summary>布尔参数为假，或触发器未置位。</summary>
        IfNot = 1,
        /// <summary>大于。</summary>
        Greater = 2,
        /// <summary>小于。</summary>
        Less = 3,
        /// <summary>等于。</summary>
        Equals = 4,
        /// <summary>不等于。</summary>
        NotEquals = 5,
        /// <summary>大于等于。</summary>
        GreaterOrEqual = 6,
        /// <summary>小于等于。</summary>
        LessOrEqual = 7,
    }

    /// <summary>过渡条件的<b>比较值类型</b>（编辑器「变量类型」下拉的取值域）。</summary>
    public enum AnimationValueType
    {
        /// <summary>浮点数。</summary>
        Float = 0,
        /// <summary>整数。</summary>
        Int = 1,
        /// <summary>布尔。</summary>
        Bool = 2,
        /// <summary>字符串（按序号比较，区分大小写）。</summary>
        String = 3,
        /// <summary>二维向量（文本形如 <c>1,2</c>）。</summary>
        Vector2 = 4,
        /// <summary>三维向量（文本形如 <c>1,2,3</c>）。</summary>
        Vector3 = 5,
        /// <summary>四维向量（文本形如 <c>1,2,3,4</c>）。</summary>
        Vector4 = 6,
    }

    /// <summary>同一过渡内多条条件的<b>组合逻辑</b>。</summary>
    public enum AnimationLogicMode
    {
        /// <summary>全部满足（AND）。</summary>
        All = 0,
        /// <summary>任一满足（OR）——短路求值：一旦命中即停止，后续条件不再判定。</summary>
        Any = 1,
    }

    /// <summary>过渡条件的<b>种类</b>：引用参数黑板，还是订阅动画事件。</summary>
    /// <remarks>
    /// <see cref="Parameter"/> 是既有语义（比较参数/触发器）；<see cref="AnimationEvent"/> 是新增的
    /// <b>事件订阅式条件</b>：由引擎按剪辑生命周期（开始 / 播完 / 循环一轮 / 命名剪辑事件）置位，
    /// 让"前置动画结束后自动接下一段"这类切换不必再靠轮询变量。
    /// ★ 旧档（.asm v1/v2）没有 <c>kind</c> 字段 ⇒ 缺省 <see cref="Parameter"/>，零迁移。
    /// </remarks>
    public enum AnimationConditionKind
    {
        /// <summary>参数条件（引用参数黑板里的变量 / 触发器）。</summary>
        Parameter = 0,

        /// <summary>动画事件条件（内置剪辑事件或命名剪辑事件）。</summary>
        AnimationEvent = 1,

        /// <summary>
        /// <b>触发器条件</b>：引用一个声明为 <see cref="AnimationParameterType.Trigger"/> 的变量，
        /// 语义是"一次性事件"——过渡**真正命中**时才消费（见 <see cref="AnimationTransition.ConsumeTriggers"/>）。
        /// <para>
        /// 为什么要单独一个种类：触发器与布尔<b>值</b>长得像（都是"真/假"），但语义完全不同
        /// （一次性事件 vs 电平）。此前两者在编辑器里都渲染成 <c>Bool == true</c> ⇒ 用户根本无法区分，
        /// 而且把触发器写成布尔比较后<b>永远不会命中</b>（触发器不在布尔的存储里）。显式种类 + 变量声明双重把关。
        /// </para>
        /// </summary>
        Trigger = 2,
    }

    /// <summary>
    /// 事件条件的<b>作用对象</b>（"哪一段动画"）。
    /// <para>用户拍板的定义：<b>前置动画 = 过渡源状态的剪辑</b>（本轮正在播的那段）；
    /// <b>当前动画 = 实际正在播放的剪辑</b>（<c>Animator.CurrentClipName</c>）。
    /// 常规情况下两者是同一段；脚本/其它系统改过剪辑、或淡入淡出交叠时才会不同。</para>
    /// </summary>
    public enum AnimationEventScope
    {
        /// <summary>前置动画：过渡<b>源状态</b>对应的剪辑（from-state 的 ClipName）。</summary>
        SourceState = 0,

        /// <summary>当前动画：<b>实际正在播放</b>的剪辑（跟随 Animator，而非状态表）。</summary>
        Current = 1,
    }

    /// <summary>内置动画事件（事件条件的取值域）。</summary>
    public enum AnimationBuiltinEvent
    {
        /// <summary>剪辑开始（进入状态应用该剪辑时；重播/淡入也视为开始）。</summary>
        ClipStarted = 0,

        /// <summary>剪辑播完（<c>Once</c> / <c>ClampForever</c> 到达末尾）。</summary>
        ClipFinished = 1,

        /// <summary>循环一轮结束（<c>Loop</c> 每轮边界 / <c>PingPong</c> 每次回到起点）。</summary>
        ClipLooped = 2,

        /// <summary>按名字的剪辑事件（.anim 里定义的事件名，见 <see cref="AnimationCondition.EventName"/>）。</summary>
        NamedClipEvent = 3,
    }

    /// <summary>
    /// 过渡条件：引用一个参数名并给出比较方式与比较值。
    /// <para>
    /// <b>比较值的存放规则</b>：数值类型（<see cref="AnimationValueType.Float"/> /
    /// <see cref="AnimationValueType.Int"/>）用 <see cref="Threshold"/>（数值字段，兼容旧档）；
    /// 其余类型用 <see cref="ValueText"/>（文本字段）。这样旧条件（只写 <c>threshold</c>）
    /// 无需迁移即可继续工作，且判定不会出现"两份值互相矛盾"的歧义。
    /// </para>
    /// <para>
    /// ★ 当 <see cref="Kind"/> = <see cref="AnimationConditionKind.AnimationEvent"/> 时，
    /// <see cref="ParameterName"/> / <see cref="Mode"/> / 比较值<b>都不参与判定</b>：
    /// 判定只看 <see cref="EventScope"/> + <see cref="Event"/>（+ <see cref="EventName"/>）。
    /// </para>
    /// </summary>
    public struct AnimationCondition
    {
        /// <summary>参数名称（仅 <see cref="AnimationConditionKind.Parameter"/> 使用）。</summary>
        public string ParameterName;

        /// <summary>比较方式（仅参数条件使用）。</summary>
        public AnimationConditionMode Mode;

        /// <summary>比较阈值（仅数值类型使用；<see cref="ValueText"/> 非空时优先取文本）。</summary>
        public float Threshold;

        /// <summary>比较值类型。</summary>
        public AnimationValueType ValueType;

        /// <summary>比较值文本（Bool / String / Vector2~4 使用；数值类型留空）。</summary>
        public string? ValueText;

        /// <summary>条件种类；缺省 <see cref="AnimationConditionKind.Parameter"/>（旧档零迁移）。</summary>
        public AnimationConditionKind Kind;

        /// <summary>事件条件的作用对象（前置动画 / 当前动画）。</summary>
        public AnimationEventScope EventScope;

        /// <summary>事件条件的（内置）事件种类。</summary>
        public AnimationBuiltinEvent Event;

        /// <summary>事件条件的命名剪辑事件名（仅 <see cref="AnimationBuiltinEvent.NamedClipEvent"/> 使用）。</summary>
        public string? EventName;

        /// <summary>创建数值条件（旧式构造，等价于 <see cref="AnimationValueType.Float"/>）。</summary>
        /// <param name="parameterName">参数名称。</param>
        /// <param name="mode">比较方式。</param>
        /// <param name="threshold">比较阈值。</param>
        public AnimationCondition(string parameterName, AnimationConditionMode mode, float threshold = 0f)
        {
            ParameterName = parameterName;
            Mode = mode;
            Threshold = threshold;
            ValueType = AnimationValueType.Float;
            ValueText = null;
            Kind = AnimationConditionKind.Parameter;
            EventScope = AnimationEventScope.SourceState;
            Event = AnimationBuiltinEvent.ClipStarted;
            EventName = null;
        }

        /// <summary>创建类型化条件（Bool / String / Vector 等）。</summary>
        /// <param name="parameterName">参数名称。</param>
        /// <param name="mode">比较方式（仅 6 种类型化运算符有效）。</param>
        /// <param name="valueType">比较值类型。</param>
        /// <param name="valueText">比较值文本。</param>
        public AnimationCondition(string parameterName, AnimationConditionMode mode,
            AnimationValueType valueType, string? valueText)
        {
            ParameterName = parameterName;
            Mode = mode;
            Threshold = 0f;
            ValueType = valueType;
            ValueText = valueText;
            Kind = AnimationConditionKind.Parameter;
            EventScope = AnimationEventScope.SourceState;
            Event = AnimationBuiltinEvent.ClipStarted;
            EventName = null;
        }

        /// <summary>创建<b>内置动画事件</b>条件（如「前置动画结束后」）。</summary>
        /// <param name="scope">作用对象（前置 / 当前）。</param>
        /// <param name="builtinEvent">内置事件。</param>
        public static AnimationCondition ForEvent(AnimationEventScope scope, AnimationBuiltinEvent builtinEvent)
        {
            if (builtinEvent == AnimationBuiltinEvent.NamedClipEvent)
                throw new ArgumentException("命名剪辑事件请用 ForNamedEvent(scope, name)。", nameof(builtinEvent));
            return MakeEvent(scope, builtinEvent, null);
        }

        /// <summary>创建<b>命名剪辑事件</b>条件（如「前置动画的 AttackEnd 事件发生后」）。</summary>
        /// <param name="scope">作用对象（前置 / 当前）。</param>
        /// <param name="eventName">剪辑里定义的事件名（.anim 的 AnimationEvent.Name）。</param>
        public static AnimationCondition ForNamedEvent(AnimationEventScope scope, string eventName)
            => MakeEvent(scope, AnimationBuiltinEvent.NamedClipEvent, eventName ?? string.Empty);

        /// <summary>创建<b>触发器条件</b>（引用一个 Trigger 类型的变量；一次性事件，命中即消费）。</summary>
        /// <param name="parameterName">Trigger 类型参数名。</param>
        public static AnimationCondition ForTrigger(string parameterName)
        {
            return new AnimationCondition
            {
                ParameterName = parameterName ?? string.Empty,
                Mode = AnimationConditionMode.If,          // 兜底：旧读法也把它当 If
                Threshold = 0f,
                ValueType = AnimationValueType.Bool,
                ValueText = null,
                Kind = AnimationConditionKind.Trigger,
                EventScope = AnimationEventScope.SourceState,
                Event = AnimationBuiltinEvent.ClipStarted,
                EventName = null,
            };
        }

        /// <summary>是否为触发器条件。</summary>
        public readonly bool IsTrigger => Kind == AnimationConditionKind.Trigger;

        private static AnimationCondition MakeEvent(AnimationEventScope scope,
            AnimationBuiltinEvent builtinEvent, string? eventName)
        {
            return new AnimationCondition
            {
                ParameterName = string.Empty,
                Mode = AnimationConditionMode.If,
                Threshold = 0f,
                ValueType = AnimationValueType.Float,
                ValueText = null,
                Kind = AnimationConditionKind.AnimationEvent,
                EventScope = scope,
                Event = builtinEvent,
                EventName = eventName,
            };
        }

        /// <summary>是否为事件条件。</summary>
        public readonly bool IsEvent => Kind == AnimationConditionKind.AnimationEvent;

        /// <summary>是否为数值类型（Float / Int）。</summary>
        public readonly bool IsNumeric =>
            ValueType == AnimationValueType.Float || ValueType == AnimationValueType.Int;
    }

    /// <summary>
    /// 状态过渡：从 <see cref="FromState"/>（或任意状态）在满足组合条件且满足退出时间后切到 <see cref="ToState"/>。
    /// 过渡列表中的先后顺序即优先级，首个命中的过渡生效。
    /// </summary>
    public sealed class AnimationTransition
    {
        private const float Epsilon = 1e-4f;

        /// <summary>源状态名称；<see cref="FromAnyState"/> 为 true 时忽略此值。</summary>
        public string FromState { get; set; } = string.Empty;

        /// <summary>目标状态名称。</summary>
        public string ToState { get; set; } = string.Empty;

        /// <summary>是否从任意状态都可发起（用于「受击 / 死亡」这类全局过渡）。</summary>
        public bool FromAnyState { get; set; }

        /// <summary>是否需要等待当前剪辑播放到 <see cref="ExitTime"/> 才允许过渡。</summary>
        public bool HasExitTime { get; set; }

        /// <summary>允许过渡的剪辑归一化进度（0~1）；仅 <see cref="HasExitTime"/> 为 true 时生效。</summary>
        public float ExitTime { get; set; } = 1f;

        /// <summary>过渡时长（秒）；传入 <see cref="Animator.CrossFade(string, float)"/> 做淡入淡出。0 = 立即切换。</summary>
        public float Duration { get; set; }

        /// <summary>是否允许过渡到自身（false 时目标等于源状态的过渡会被跳过）。</summary>
        public bool CanTransitionToSelf { get; set; }

        /// <summary>多条条件的组合逻辑（<see cref="AnimationLogicMode.All"/> = AND，<see cref="AnimationLogicMode.Any"/> = OR）。</summary>
        public AnimationLogicMode Logic { get; set; } = AnimationLogicMode.All;

        /// <summary>
        /// 过渡条件列表。按 <see cref="Logic"/> 组合判定；
        /// <b>列表为空时视为无条件</b>（恒成立）。
        /// </summary>
        public List<AnimationCondition> Conditions { get; } = new List<AnimationCondition>();

        /// <summary>创建空过渡。</summary>
        public AnimationTransition() { }

        /// <summary>创建指定源/目标状态的过渡。</summary>
        /// <param name="fromState">源状态名称。</param>
        /// <param name="toState">目标状态名称。</param>
        /// <param name="duration">过渡时长（秒）。</param>
        public AnimationTransition(string fromState, string toState, float duration = 0f)
        {
            FromState = fromState;
            ToState = toState;
            Duration = duration;
        }

        /// <summary>清空全部条件（编辑器「新建过渡」/批量重置用）。</summary>
        public void ClearConditions() => Conditions.Clear();

        /// <summary>移除指定下标的条件（越界忽略；编辑器「删除条件」用）。</summary>
        /// <param name="index">条件下标。</param>
        /// <returns>确实移除返回 true。</returns>
        public bool RemoveConditionAt(int index)
        {
            if (index < 0 || index >= Conditions.Count) return false;
            Conditions.RemoveAt(index);
            return true;
        }

        /// <summary>判断本过渡的源状态是否匹配给定状态。</summary>
        /// <param name="stateName">当前状态名称。</param>
        /// <returns>匹配返回 true。</returns>
        public bool MatchesFrom(string stateName)
        {
            if (FromAnyState) return true;
            return string.Equals(FromState, stateName, StringComparison.Ordinal);
        }

        /// <summary>判断是否满足退出时间约束（未启用退出时间时恒为 true）。</summary>
        /// <param name="clipNormalizedTime">当前剪辑的归一化进度（0~1）。</param>
        /// <returns>满足返回 true。</returns>
        public bool MatchesExitTime(float clipNormalizedTime)
        {
            if (!HasExitTime) return true;
            return clipNormalizedTime >= ExitTime;
        }

        /// <summary>
        /// <b>消费本过渡用到的触发器</b>（由状态机在过渡<b>真正命中</b>时调用）。
        /// <para>
        /// 为什么消费要挪到"命中之后"：触发器条件与守卫条件
        /// （如 <c>speed &gt; 0.1</c>）按 <see cref="AnimationLogicMode.All"/> 组合时，若在<b>评估期</b>就消费，
        /// 守卫不满足也会把触发器吃掉 ⇒ 玩家的输入**凭空消失**（且与条件书写顺序有关：触发器写在守卫前面才踩）。
        /// 挪到命中后消费 ⇒ 判定无副作用、与顺序无关，守卫稍后满足时输入仍生效（等价于输入缓冲）。
        /// </para>
        /// <para>只摘"触发器集合里存在的名字"，因此对布尔/数值/字符串参数是无副作用的空操作。</para>
        /// </summary>
        /// <param name="blackboard">参数黑板。</param>
        public void ConsumeTriggers(AnimationBlackboard blackboard)
        {
            if (blackboard == null) return;
            for (int i = 0; i < Conditions.Count; i++)
            {
                var c = Conditions[i];
                if (c.IsEvent) continue;                                  // 事件条件消费的是锁存，不是触发器
                // 触发器条件（显式种类）与旧式 If 都消费；IfNot 不消费（既有语义）
                if (!c.IsTrigger && c.Mode != AnimationConditionMode.If) continue;
                if (string.IsNullOrEmpty(c.ParameterName)) continue;
                blackboard.ConsumeTrigger(c.ParameterName);
            }
        }

        /// <summary>
        /// 按 <see cref="Logic"/> 组合判定全部条件（<b>纯判定、无副作用</b>）。
        /// <para>
        /// 触发器条件（<see cref="AnimationConditionMode.If"/>）在这里只<b>读</b>触发器是否置位，
        /// <b>不消费</b>；消费发生在过渡<b>真正命中</b>之后（<see cref="ConsumeTriggers"/>，由
        /// <see cref="AnimationStateMachineInstance"/> 在选中该过渡时调用）。
        /// 这样"条件满足 AND 触发器触发"才成立：守卫不满足时触发器保留（输入缓冲），
        /// 与条件书写顺序无关，前一条过渡守卫不满足也不会挡住后一条。
        /// </para>
        /// </summary>
        /// <param name="blackboard">参数黑板。</param>
        /// <returns>组合成立返回 true；条件列表为空时同样返回 true。</returns>
        public bool EvaluateConditions(AnimationBlackboard blackboard)
            => EvaluateConditions(blackboard, default);

        /// <summary>
        /// 按 <see cref="Logic"/> 组合判定全部条件（<b>含动画事件条件</b>）。
        /// <para>
        /// 事件条件（<see cref="AnimationConditionKind.AnimationEvent"/>）不读黑板，而是查
        /// <see cref="AnimationEventContext"/> 里的锁存表：<b>命中不在此处消费</b> ——
        /// 锁存的清空由状态机在"过渡命中 / 进入新状态"时统一执行
        /// （见 <see cref="AnimationStateMachineInstance.Events"/>），这样 AND 里别的条件当帧不满足时
        /// 事件不会丢，且 OR 短路不会产生"部分条件被消费"的歧义。
        /// </para>
        /// </summary>
        /// <param name="blackboard">参数黑板。</param>
        /// <param name="events">事件上下文（默认值 = 无事件源 ⇒ 事件条件恒 false）。</param>
        /// <returns>组合成立返回 true；条件列表为空时同样返回 true。</returns>
        public bool EvaluateConditions(AnimationBlackboard blackboard, in AnimationEventContext events)
        {
            if (blackboard == null) return false;
            if (Conditions.Count == 0) return true;

            if (Logic == AnimationLogicMode.Any)
            {
                for (int i = 0; i < Conditions.Count; i++)
                {
                    if (EvaluateCondition(Conditions[i], blackboard, in events)) return true;
                }
                return false;
            }

            for (int i = 0; i < Conditions.Count; i++)
            {
                if (!EvaluateCondition(Conditions[i], blackboard, in events)) return false;
            }
            return true;
        }

        /// <summary>判定单条条件（类型化比较；If / IfNot 走旧式布尔 + 触发器语义；事件条件走锁存表）。</summary>
        private static bool EvaluateCondition(AnimationCondition c, AnimationBlackboard bb, in AnimationEventContext events)
        {
            // —— 动画事件条件：不读参数，查事件锁存 ——
            if (c.IsEvent) return events.IsSet(in c);

            string name = c.ParameterName ?? string.Empty;
            if (name.Length == 0) return false;

            // —— 显式触发器条件：与旧式 If 同判定（读置位/布尔值），消费交给命中后的 ConsumeTriggers ——
            if (c.IsTrigger)
            {
                if (bb.IsTriggerSet(name)) return true;
                return bb.GetBool(name, false);
            }

            // —— 旧式布尔 / 触发器（消费语义）——
            switch (c.Mode)
            {
                case AnimationConditionMode.If:
                    // ★ 只**判定**、不消费（消费挪到过渡真正命中时，见 ConsumeTriggers）：
                    //   在评估期消费会让"守卫条件不满足"也把触发器吃掉 ⇒ 玩家输入凭空消失，
                    //   而且是否踩坑取决于条件书写顺序（触发器写在守卫前面才丢）——实测复现过。
                    if (bb.IsTriggerSet(name)) return true;
                    return bb.GetBool(name, false);

                case AnimationConditionMode.IfNot:
                    if (bb.IsTriggerSet(name)) return false;
                    return !bb.GetBool(name, false);
            }

            // —— 类型化比较 ——
            switch (c.ValueType)
            {
                case AnimationValueType.String:
                {
                    bool equal = string.Equals(bb.GetString(name, string.Empty),
                        c.ValueText ?? string.Empty, StringComparison.Ordinal);
                    return c.Mode == AnimationConditionMode.NotEquals ? !equal : equal;
                }

                case AnimationValueType.Bool:
                {
                    bool expected = AnimationValueParser.TryParseBool(c.ValueText, out bool parsed)
                        ? parsed
                        : c.Threshold != 0f;
                    bool equal = bb.GetBool(name, false) == expected;
                    return c.Mode == AnimationConditionMode.NotEquals ? !equal : equal;
                }

                case AnimationValueType.Vector2:
                case AnimationValueType.Vector3:
                case AnimationValueType.Vector4:
                {
                    int components = AnimationValueParser.ComponentCount(c.ValueType);
                    Span<float> expected = stackalloc float[4];
                    if (!AnimationValueParser.TryParseVector(c.ValueText, components, expected))
                        return false;

                    bool equal = true;
                    for (int i = 0; i < components; i++)
                    {
                        bb.TryGetVectorComponent(name, i, out float actual);
                        if (Math.Abs(actual - expected[i]) > Epsilon) { equal = false; break; }
                    }
                    return c.Mode == AnimationConditionMode.NotEquals ? !equal : equal;
                }

                default:   // Float / Int
                {
                    float expected = AnimationValueParser.TryParseNumber(c.ValueText, out float parsed)
                        ? parsed
                        : c.Threshold;
                    float actual = bb.GetNumber(name);
                    return c.Mode switch
                    {
                        AnimationConditionMode.Greater => actual > expected,
                        AnimationConditionMode.GreaterOrEqual => actual >= expected,
                        AnimationConditionMode.Less => actual < expected,
                        AnimationConditionMode.LessOrEqual => actual <= expected,
                        AnimationConditionMode.NotEquals => Math.Abs(actual - expected) > Epsilon,
                        _ => Math.Abs(actual - expected) <= Epsilon,
                    };
                }
            }
        }
    }
}
