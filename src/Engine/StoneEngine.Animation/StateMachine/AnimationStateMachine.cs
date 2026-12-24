using System;
using System.Collections.Generic;

namespace StoneEngine.Animation
{
    /// <summary>
    /// 动画状态机资产：由状态、过渡与参数定义组成的纯数据描述，可被多个实例共享。
    /// 它不持有任何运行时数值——运行时游标在 <see cref="AnimationStateMachineInstance"/> 中，
    /// 参数当前值在 <see cref="AnimationBlackboard"/> 中。
    /// </summary>
    public sealed class AnimationStateMachine
    {
        /// <summary>状态机名称（便于编辑器与调试显示）。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>参数定义集合。</summary>
        public List<AnimationParameter> Parameters { get; } = new List<AnimationParameter>();

        /// <summary>状态集合。</summary>
        public List<AnimationState> States { get; } = new List<AnimationState>();

        /// <summary>过渡集合。列表顺序即判定优先级，首个命中的过渡生效。</summary>
        public List<AnimationTransition> Transitions { get; } = new List<AnimationTransition>();

        /// <summary>初始状态名称（实例 Reset 时进入）。</summary>
        public string DefaultState { get; set; } = string.Empty;

        /// <summary>按名称查找状态；不存在返回 null。</summary>
        public AnimationState? GetState(string name)
        {
            if (name == null) return null;
            for (int i = 0; i < States.Count; i++)
            {
                if (string.Equals(States[i].Name, name, StringComparison.Ordinal)) return States[i];
            }
            return null;
        }

        /// <summary>按名称查找参数定义；不存在返回 null。</summary>
        public AnimationParameter? GetParameter(string name)
        {
            if (name == null) return null;
            for (int i = 0; i < Parameters.Count; i++)
            {
                if (string.Equals(Parameters[i].Name, name, StringComparison.Ordinal)) return Parameters[i];
            }
            return null;
        }

        /// <summary>添加状态（重名将被覆盖）。</summary>
        public AnimationStateMachine AddState(AnimationState state)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            int idx = States.FindIndex(s => string.Equals(s.Name, state.Name, StringComparison.Ordinal));
            if (idx >= 0) States[idx] = state;
            else States.Add(state);
            return this;
        }

        /// <summary>添加过渡。</summary>
        public AnimationStateMachine AddTransition(AnimationTransition transition)
        {
            if (transition == null) throw new ArgumentNullException(nameof(transition));
            Transitions.Add(transition);
            return this;
        }

        /// <summary>添加参数定义（重名将被覆盖）。</summary>
        public AnimationStateMachine AddParameter(AnimationParameter parameter)
        {
            if (parameter == null) throw new ArgumentNullException(nameof(parameter));
            int idx = Parameters.FindIndex(p => string.Equals(p.Name, parameter.Name, StringComparison.Ordinal));
            if (idx >= 0) Parameters[idx] = parameter;
            else Parameters.Add(parameter);
            return this;
        }

        /// <summary>
        /// 在给定状态下查找首个成立的过渡。
        /// 判定顺序：源状态匹配 → 是否允许过渡到自身 → 退出时间 → 条件全成立。
        /// </summary>
        /// <param name="fromState">当前状态名称。</param>
        /// <param name="clipNormalizedTime">当前剪辑归一化进度（0~1），用于退出时间判定。</param>
        /// <param name="blackboard">参数黑板。</param>
        /// <returns>命中的过渡；无命中返回 null。</returns>
        public AnimationTransition? FindTransition(string fromState, float clipNormalizedTime, AnimationBlackboard blackboard)
            => FindTransition(fromState, clipNormalizedTime, blackboard, null, null);

        /// <summary>
        /// 在给定状态下查找首个成立的过渡（<b>含动画事件条件</b>）。
        /// 判定顺序：源状态匹配 → 是否允许过渡到自身 → 退出时间 → 条件全成立。
        /// </summary>
        /// <param name="fromState">当前状态名称（同时决定"前置动画"= 该状态的剪辑）。</param>
        /// <param name="clipNormalizedTime">当前剪辑归一化进度（0~1），用于退出时间判定。</param>
        /// <param name="blackboard">参数黑板。</param>
        /// <param name="events">动画事件锁存表（可为 null ⇒ 事件条件恒 false）。</param>
        /// <param name="playingClip">实际正在播放的剪辑名（"当前动画"；可为 null）。</param>
        /// <returns>命中的过渡；无命中返回 null。</returns>
        public AnimationTransition? FindTransition(string fromState, float clipNormalizedTime,
            AnimationBlackboard blackboard, AnimationEventLatch? events, string? playingClip)
        {
            if (fromState == null || blackboard == null) return null;

            // "前置动画" = 过渡源状态的剪辑：状态表说了算（而不是实际播放的那段）
            var eventContext = new AnimationEventContext(events, GetState(fromState)?.ClipName, playingClip);

            for (int i = 0; i < Transitions.Count; i++)
            {
                AnimationTransition t = Transitions[i];
                if (!t.MatchesFrom(fromState)) continue;

                bool toSelf = string.Equals(t.ToState, fromState, StringComparison.Ordinal);
                if (toSelf && !t.CanTransitionToSelf) continue;
                if (!t.MatchesExitTime(clipNormalizedTime)) continue;
                if (!t.EvaluateConditions(blackboard, in eventContext)) continue;
                return t;
            }
            return null;
        }
    }

    /// <summary>
    /// 状态机运行时实例：持有当前状态、过渡游标与参数黑板。
    /// 每帧由 <see cref="AnimationStateMachineComponent"/> 调用 <see cref="Evaluate(float, float)"/> 推进。
    /// </summary>
    public sealed class AnimationStateMachineInstance
    {
        private readonly AnimationStateMachine _machine;
        private string? _currentStateName;
        private string? _transitionToName;
        private float _transitionWeight;
        private float _transitionDuration;
        // 2026-12-22：上一帧剪辑归一化进度（用于识别 Loop 剪辑回绕；ExitTime=1 应视为到达循环末尾）。
        private float _lastClipNormalized = -1f;

        /// <summary>所依据的状态机资产。</summary>
        public AnimationStateMachine Machine => _machine;

        /// <summary>参数黑板（本实例独占）。</summary>
        public AnimationBlackboard Blackboard { get; } = new AnimationBlackboard();

        /// <summary>
        /// 动画事件锁存表（本实例独占）：由 <see cref="AnimationStateMachineComponent"/> 按剪辑生命周期写入，
        /// 供 <see cref="AnimationConditionKind.AnimationEvent"/> 条件查询。
        /// <para>
        /// 清空时机（"锁存到被消费或离开状态"）：① 某条过渡命中时（消费）；
        /// ② <see cref="SetState"/> / <see cref="Reset"/> 直接换状态时。进入新状态后由组件重新置"剪辑开始"。
        /// </para>
        /// </summary>
        public AnimationEventLatch Events { get; } = new AnimationEventLatch();

        /// <summary>
        /// 实际正在播放的剪辑名（"当前动画"作用对象）；由组件每帧同步
        /// （<c>Animator.CurrentClipName</c>）。null = 未知 ⇒ 该作用对象的事件条件恒 false。
        /// </summary>
        public string? PlayingClipName { get; set; }

        /// <summary>当前状态名称；尚未进入任何状态时为 null。</summary>
        public string? CurrentStateName => _currentStateName;

        /// <summary>当前状态；不存在或尚未进入时为 null。</summary>
        public AnimationState? CurrentState => _currentStateName != null ? _machine.GetState(_currentStateName) : null;

        /// <summary>正在过渡到的目标状态名称；无过渡时为 null。</summary>
        public string? TransitionToName => _transitionToName;

        /// <summary>过渡权重（0 = 完全处于源状态，1 = 完全进入目标状态）。</summary>
        public float TransitionWeight => _transitionWeight;

        /// <summary>当前过渡总时长（秒）。</summary>
        public float TransitionDuration => _transitionDuration;

        /// <summary>是否处于过渡中。</summary>
        public bool IsTransitioning => _transitionToName != null;

        /// <summary>在当前状态已停留的时长（秒）。</summary>
        public float ElapsedInState { get; private set; }

        /// <summary>过渡开始（参数：实例、源状态名、目标状态名、过渡时长）。</summary>
        public event Action<AnimationStateMachineInstance, string, string, float>? TransitionStarted;

        /// <summary>状态被直接设置而改变（参数：实例、源状态名、目标状态名）。过渡自然完成不触发此事件。</summary>
        public event Action<AnimationStateMachineInstance, string?, string>? StateChanged;

        /// <param name="machine">状态机资产。</param>
        public AnimationStateMachineInstance(AnimationStateMachine machine)
        {
            _machine = machine ?? throw new ArgumentNullException(nameof(machine));
            Reset();
        }

        /// <summary>重置到初始状态，清空过渡与黑板并写入参数默认值。</summary>
        public void Reset()
        {
            _transitionToName = null;
            _transitionWeight = 0f;
            _transitionDuration = 0f;
            ElapsedInState = 0f;
            _lastClipNormalized = -1f;
            Events.Clear();
            Blackboard.Reset();
            Blackboard.ApplyDefaults(_machine.Parameters);

            string? target = string.IsNullOrEmpty(_machine.DefaultState) ? null : _machine.DefaultState;
            string? previous = _currentStateName;
            _currentStateName = (_machine.GetState(target ?? string.Empty) != null) ? target : null;
            if (!string.Equals(previous, _currentStateName, StringComparison.Ordinal))
            {
                StateChanged?.Invoke(this, previous, _currentStateName ?? string.Empty);
            }
        }

        /// <summary>立即切换到指定状态（取消进行中的过渡，不产生淡入淡出）。</summary>
        /// <param name="stateName">目标状态名称；状态不存在时不做任何事。</param>
        public void SetState(string stateName)
        {
            if (stateName == null) throw new ArgumentNullException(nameof(stateName));
            if (_machine.GetState(stateName) == null) return;
            if (string.Equals(_currentStateName, stateName, StringComparison.Ordinal) && _transitionToName == null)
            {
                return;
            }

            string? previous = _currentStateName;
            _transitionToName = null;
            _transitionWeight = 0f;
            _transitionDuration = 0f;
            ElapsedInState = 0f;
            _lastClipNormalized = -1f;
            Events.Clear();                     // 离开原状态 ⇒ 旧锁存作废
            _currentStateName = stateName;
            StateChanged?.Invoke(this, previous, stateName);
        }

        /// <summary>
        /// 推进状态机。过渡进行中时只推进权重；否则累计状态停留时长并判定过渡条件。
        /// </summary>
        /// <param name="deltaTime">帧间隔（秒）。</param>
        /// <param name="clipNormalizedTime">当前剪辑归一化进度（0~1），用于退出时间判定。</param>
        public void Evaluate(float deltaTime, float clipNormalizedTime = 0f)
        {
            if (_currentStateName == null) return;

            // Loop 剪辑的 NormalizedTime 在每轮末尾回绕（1→0），永远不会正好等于 1；
            // 因此把「归一化进度明显回退」视为到达循环末尾（exitTime=1 的循环过渡可在回绕帧命中；
            // 之前 hasExitTime=true + 默认 ExitTime=1.0 的 Trigger 过渡永远不会触发）。
            bool loopWrapped = _lastClipNormalized >= 0f && clipNormalizedTime < _lastClipNormalized - 0.25f;
            float exitNormalized = loopWrapped ? 1f : clipNormalizedTime;
            _lastClipNormalized = clipNormalizedTime;

            if (_transitionToName != null)
            {
                _transitionWeight = _transitionDuration > 0f
                    ? Math.Min(1f, _transitionWeight + deltaTime / _transitionDuration)
                    : 1f;
            }
            else
            {
                ElapsedInState += deltaTime;
                AnimationTransition? t = _machine.FindTransition(_currentStateName, exitNormalized,
                    Blackboard, Events, PlayingClipName);
                if (t != null)
                {
                    // ★ 过渡命中 ⇒ 事件锁存被"消费"（先清再切：随后新剪辑的"开始"事件会重新置位）
                    Events.Clear();
                    // ★ 触发器也在**命中这一刻**才消费（判定期不消费 ⇒ 守卫不满足不会白吞输入；
                    //   顺序无关；前一条过渡守卫不满足也不会挡住后一条用同一触发器的过渡）。
                    t.ConsumeTriggers(Blackboard);
                    _lastClipNormalized = -1f;
                    _transitionToName = t.ToState;
                    _transitionDuration = t.Duration > 0f ? t.Duration : 0f;
                    _transitionWeight = _transitionDuration > 0f ? 0f : 1f;
                    TransitionStarted?.Invoke(this, _currentStateName, t.ToState, _transitionDuration);
                }
            }

            // 权重满 → 提交为目标状态（不触发 StateChanged，剪辑切换已在 TransitionStarted 中处理）
            if (_transitionToName != null && _transitionWeight >= 1f)
            {
                _currentStateName = _transitionToName;
                _transitionToName = null;
                _transitionWeight = 0f;
                _transitionDuration = 0f;
                ElapsedInState = 0f;
                _lastClipNormalized = -1f;
            }
        }
    }
}
