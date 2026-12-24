using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using System;

namespace StoneEngine.Animation
{
    /// <summary>
    /// 动画状态机组件：按 <see cref="AnimationStateMachine"/> 资产驱动同节点上的 <b>动画剪辑宿主</b>
    /// （<see cref="IAnimationClipHost"/>）：优先 <see cref="Animator"/>（.anim 帧动画，旧路径零变化）；
    /// 否则取同节点实现该接口的组件（典型为 <c>StoneEngine.Skeletal.SkeletonRenderer</c>，.skel 骨骼动画）。
    /// 过渡通过宿主的 <see cref="IAnimationClipHost.CrossFade(string, float)"/> 淡入淡出；
    /// 过渡条件引用参数黑板（<see cref="AnimationBlackboard"/>），由游戏逻辑每帧写入
    /// （<see cref="SetFloat(string, float)"/> / <see cref="SetTrigger(string)"/> 等）。
    /// 状态机不推翻既有剪辑库用法——不挂本组件时宿主仍可手动 Play。
    /// <para>
    /// P3b 说明：Animator 由 .anim 的 LoopMode 决定循环；SkeletonRenderer 宿主由 <c>SkeletonRenderer.Loop</c>
    /// （默认 true）决定循环（.asm 本身没有 loop 字段）。仅挂 SkeletonRenderer 的节点不再要求挂 Animator。
    /// 宿主未就绪（如运行时 binder 顺序下 SkeletonRenderer 尚未绑定 SkeletonData）时，应用请求挂起并在
    /// Update 里重试；Animator 宿主恒就绪，行为与 P3a 前完全一致。
    /// </para>
    /// </summary>
    /// <remarks>
    /// 设计要点：
    /// 1) <see cref="UniqueComponentAttribute"/> 标记 → 同一 Node 仅可挂载一个状态机组件；
    /// 2) 实现 <see cref="IUpdatableDriver"/> → 由 NodeTree 按节点的 TimeScale 自动驱动；
    /// 3) 资产（AnimationStateMachine）与运行时实例（AnimationStateMachineInstance）分离，
    ///    同一份资产可被多个节点共享，各自持有独立的参数黑板与状态游标。
    /// </remarks>
    [UniqueComponent]
    public class AnimationStateMachineComponent : Component, IUpdatableSettings, IUpdatableDriver
    {
        private AnimationStateMachine? _machine;
        private AnimationStateMachineInstance? _instance;
        // P3b：宿主抽象（Animator 或 SkeletonRenderer 等 IAnimationClipHost）。不再硬依赖 Animator。
        private IAnimationClipHost? _host;
        // 宿主未就绪时挂起的应用请求（Update 在宿主就绪后补 ApplyState；Animator 恒就绪 → 不会挂起）。
        private AnimationState? _pendingState;
        private float _pendingFade;
        // P3b：宿主上次 Update 时是否已就绪。用于「已就绪 → 未就绪（如编辑器重绑 SkeletonAsset）→ 又就绪」时重放当前状态。
        private bool _wasHostReady;
        private bool _playing;
        private bool _playOnInitialize = true;
        /// <summary>缺失剪辑的告警去重（同一剪辑名只告警一次，避免每帧刷屏）。</summary>
        private readonly System.Collections.Generic.HashSet<string> _warnedMissingClips = new(StringComparer.Ordinal);
        private int _updateOrder;

        /// <summary>状态机资产。运行期替换资产会重建实例并回到初始状态（黑板写回默认值）。</summary>
        public AnimationStateMachine? Machine
        {
            get => _machine;
            set
            {
                if (ReferenceEquals(_machine, value)) return;
                _machine = value;
                RebuildInstance();
            }
        }

        /// <summary>
        /// <b>状态机资产名</b>（.asm；Content 相对路径去扩展名，与 Animator.ClipName 同款）。
        /// 由 <c>SceneStateMachineBinder</c> 在场景装配后装载并写入 <see cref="Machine"/>。
        /// </summary>
        [SceneProperty(AssetType = ScenePropertyAssetType.StateMachine)]
        public string StateMachineAsset { get; set; } = string.Empty;

        /// <summary>
        /// 装载状态机资产（由 Binder 调用）：记录资产名、写入 <see cref="Machine"/>，
        /// 并在 <see cref="PlayOnInitialize"/> 为真时立即开始驱动。
        /// <para>
        /// 之所以需要本方法而不是直接赋 <see cref="Machine"/>：装配顺序是「组件 Initialize → 场景 Binder」，
        /// Initialize 时资产尚未装载（<c>_machine == null</c>）⇒ 那里的自动播放不会生效，必须在此补一次。
        /// </para>
        /// </summary>
        /// <param name="machine">反序列化得到的状态机（可为 null = 清空）。</param>
        /// <param name="assetName">资产名（写入 <see cref="StateMachineAsset"/>）。</param>
        public void LoadAsset(AnimationStateMachine? machine, string assetName)
        {
            StateMachineAsset = assetName ?? string.Empty;
            Machine = machine;                  // setter 内部会 RebuildInstance
            if (machine != null && _playOnInitialize && !_playing)
                Play();
        }

        /// <summary>运行时实例（含参数黑板与状态游标）；未设置资产时为 null。</summary>
        public AnimationStateMachineInstance? Instance => _instance;

        /// <summary>参数黑板快捷访问；未设置资产时为 null。</summary>
        public AnimationBlackboard? Blackboard => _instance?.Blackboard;

        /// <summary>当前状态名称；未启动时为 null。</summary>
        public string? CurrentStateName => _instance?.CurrentStateName;

        /// <summary>是否处于过渡中。</summary>
        public bool IsTransitioning => _instance?.IsTransitioning ?? false;

        /// <summary>当前过渡权重（0~1）；不在过渡中为 0。</summary>
        public float TransitionWeight => _instance?.TransitionWeight ?? 0f;

        /// <summary>是否正在驱动动画。</summary>
        public bool IsPlaying => _playing;

        /// <summary>组件初始化后是否自动开始驱动状态机（进入初始状态并播放其剪辑）。默认 true。</summary>
        [SceneProperty]
        public bool PlayOnInitialize
        {
            get => _playOnInitialize;
            set => _playOnInitialize = value;
        }

        /// <summary>
        /// <b>是否自动判定过渡</b>。默认 true（勾选 = 由状态机按过渡条件自动切换）。
        /// <para>
        /// 取消勾选 ⇒ 状态机退化为<b>纯数据 + 纯剪辑库</b>：不再每帧检索过渡条件，
        /// 切换时机完全由脚本通过 <see cref="SetState"/> / <see cref="Play"/> / <see cref="Stop"/> 决定
        /// （条件与过渡参数仍作为数据保留在 .asm 中，供脚本自行读取判断）。
        /// </para>
        /// </summary>
        [SceneProperty]
        public bool AutoEvaluate { get; set; } = true;

        /// <summary>
        /// 引擎级 IUpdatableSettings：更新顺序。值越小越先更新（与 Node 的 ComponentCollection 排序规则一致）。
        /// </summary>
        [SceneProperty]
        public int UpdateOrder
        {
            get => _updateOrder;
            set
            {
                if (_updateOrder == value) return;
                _updateOrder = value;
                OnUpdateOrderChanged(this, EventArgs.Empty);
            }
        }

        /// <inheritdoc cref="IUpdatableSettings.UpdateOrderChanged"/>
        public event EventHandler<EventArgs>? UpdateOrderChanged;

        private void OnUpdateOrderChanged(object sender, EventArgs e)
        {
            UpdateOrderChanged?.Invoke(sender, e);
        }

        /// <summary>写入浮点参数（快捷转发到参数黑板）。</summary>
        public void SetFloat(string name, float value) => _instance?.Blackboard.SetFloat(name, value);

        /// <summary>写入整数参数（快捷转发到参数黑板）。</summary>
        public void SetInt(string name, int value) => _instance?.Blackboard.SetInt(name, value);

        /// <summary>写入布尔参数（快捷转发到参数黑板）。</summary>
        public void SetBool(string name, bool value) => _instance?.Blackboard.SetBool(name, value);

        /// <summary>置位触发器参数（快捷转发到参数黑板；被过渡条件命中后自动消费）。</summary>
        public void SetTrigger(string name) => _instance?.Blackboard.SetTrigger(name);

        /// <summary>写入字符串参数（快捷转发到参数黑板；供 String 类型的过渡条件比较）。</summary>
        public void SetString(string name, string? value) => _instance?.Blackboard.SetString(name, value);

        /// <summary>写入二维向量参数（快捷转发到参数黑板）。</summary>
        public void SetVector2(string name, float x, float y) => _instance?.Blackboard.SetVector2(name, x, y);

        /// <summary>写入三维向量参数（快捷转发到参数黑板）。</summary>
        public void SetVector3(string name, float x, float y, float z) => _instance?.Blackboard.SetVector3(name, x, y, z);

        /// <summary>写入四维向量参数（快捷转发到参数黑板）。</summary>
        public void SetVector4(string name, float x, float y, float z, float w)
            => _instance?.Blackboard.SetVector4(name, x, y, z, w);

        /// <summary>开始驱动状态机：进入当前状态对应的剪辑（若尚未播放）。</summary>
        public void Play()
        {
            _playing = true;
            EnsureHost();
            _pendingState = null;
            _pendingFade = 0f;
            ApplyCurrentState(0f);
        }

        /// <summary>停止驱动状态机（不清参数；宿主保持当前剪辑继续播放）。</summary>
        public void Stop()
        {
            _playing = false;
            _pendingState = null;
            _pendingFade = 0f;
        }

        /// <summary>重置状态机：回到初始状态、清空过渡并把参数黑板写回默认值。</summary>
        public void ResetState()
        {
            _instance?.Reset();
            if (_playing) ApplyCurrentState(0f);
        }

        /// <summary>
        /// 强制切换到指定状态（绕过过渡条件；仍可带淡入淡出）。
        /// </summary>
        /// <param name="stateName">目标状态名称；不存在时不做任何事。</param>
        /// <param name="fadeDuration">淡入淡出时长（秒）；0 = 立即切换。</param>
        public void SetState(string stateName, float fadeDuration = 0f)
        {
            if (_instance == null) return;
            AnimationState? state = _machine?.GetState(stateName);
            if (state == null) return;

            _instance.SetState(stateName);
            if (_playing) ApplyState(state, fadeDuration);
        }

        /// <summary>引擎每帧调用：推进状态机判定（过渡条件、权重推进）。</summary>
        void IUpdatableDriver.Update(GameTime gameTime)
        {
            if (!Enabled || !_playing) return;
            EnsureHost();
            if (_instance == null || _host == null) return;

            // ★ P3b：宿主晚就绪（典型：运行时 OnSceneInitialized 中 Animation 模块 Order=30 先于 Skeletal=35，
            //   binder 调用 Play 时 SkeletonRenderer 还没绑定 SkeletonData）→ 补上被挂起的应用请求。
            if (_pendingState != null && _host.IsReady)
            {
                AnimationState pending = _pendingState;
                float pendingFade = _pendingFade;
                _pendingState = null;
                _pendingFade = 0f;
                ApplyState(pending, pendingFade);
            }

            // P3b：宿主从「未就绪」恢复（编辑器实况改 SkeletonAsset 重绑 / 读档重绑）→ 重新应用当前状态。
            // Animator 宿主恒就绪且首次 ApplyState 已把 _wasHostReady 置 true ⇒ 本分支不会触发（零回归）。
            bool hostReady = _host.IsReady;
            if (hostReady && !_wasHostReady)
            {
                ApplyCurrentState(0f);
            }
            _wasHostReady = hostReady;

            // ★ 事件条件的数据源：把「实际正在播放的剪辑」同步给实例（"当前动画"作用对象）；
            //   生命周期事件订阅在 EnsureHost() 内完成（Animator 宿主恒就绪且零行为变化）。
            _instance.PlayingClipName = _host.CurrentClipName;

            // ★ AutoEvaluate = false ⇒ 不检索过渡条件（切换时机交给脚本，见属性说明）。
            //   注意：这与「停止推进」同义——过渡权重也不会自行推进；需要淡入淡出的脚本请用 SetState(name, fade)。
            //   事件锁存仍在累积（订阅是独立的），只是没有过渡去消费它。
            if (!AutoEvaluate) return;

            // GameTime 已由 NodeTree 按节点的 TimeScale 缩放，这里直接使用即可。
            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
            float normalized = _host.NormalizedTime;
            _instance.Evaluate(dt, normalized);
        }

        // ==================== 宿主解析 / 生命周期事件 → 锁存表 ====================
        // P3b：不再直接订阅 Animator.Player，而是订阅宿主 IAnimationClipHost 的带剪辑名事件。
        // · Animator 只转发主 _player 的 Started/Completed/LoopCompleted/EventTriggered（不含 _fadeOutPlayer）
        //   —— 与旧「只订阅主播放器」的语义一致：淡出中的出场剪辑不会误触发当前剪辑事件。
        // · SkeletonRenderer 只发 track0 的 Clip* 事件（ClipLoopCompleted / ClipCompleted 由 Advance 的
        //   before/after 快照检测；ClipEventTriggered 在 DrainEvents 随 EventTriggered 一并派发）。
        // · 宿主解析：优先 Animator（旧路径）；否则取同节点实现 IAnimationClipHost 的组件（如 SkeletonRenderer，
        //   Animation 程序集不引用 Skeletal，靠接口识别）。

        private IAnimationClipHost? _subscribedHost;

        /// <summary>（幂等）解析同节点宿主并按需订阅生命周期事件；宿主被替换或后挂载时自动切换订阅。</summary>
        private void EnsureHost()
        {
            IAnimationClipHost? host = ResolveHost();
            if (!ReferenceEquals(host, _host))
            {
                UnsubscribeHost();
                _host = host;
            }
            if (_host == null || ReferenceEquals(_host, _subscribedHost)) return;
            _subscribedHost = _host;
            _subscribedHost.ClipStarted += OnClipStarted;
            _subscribedHost.ClipCompleted += OnClipCompleted;
            _subscribedHost.ClipLoopCompleted += OnClipLoopCompleted;
            _subscribedHost.ClipEventTriggered += OnClipEventTriggered;
        }

        /// <summary>解析宿主：优先 Animator（旧路径零变化）；否则取同节点实现 <see cref="IAnimationClipHost"/> 的组件。</summary>
        private IAnimationClipHost? ResolveHost()
        {
            var node = MountNode;
            if (node == null) return null;
            Animator? animator = node.GetComponent<Animator>();
            if (animator != null) return animator;
            foreach (IComponent component in node.Components)
            {
                if (component is IAnimationClipHost host && !ReferenceEquals(component, this)) return host;
            }
            return null;
        }

        private void UnsubscribeHost()
        {
            if (_subscribedHost == null) return;
            _subscribedHost.ClipStarted -= OnClipStarted;
            _subscribedHost.ClipCompleted -= OnClipCompleted;
            _subscribedHost.ClipLoopCompleted -= OnClipLoopCompleted;
            _subscribedHost.ClipEventTriggered -= OnClipEventTriggered;
            _subscribedHost = null;
        }

        /// <summary>剪辑开始（含重播与 CrossFade 的入场）：置"剪辑开始"并作废该剪辑上一轮的其它事件。</summary>
        private void OnClipStarted(string clip) => _instance?.Events.NotifyClipStarted(clip);

        /// <summary>剪辑播完（非循环剪辑到末尾）。</summary>
        private void OnClipCompleted(string clip) => _instance?.Events.NotifyClipFinished(clip);

        /// <summary>循环一轮结束（Loop 每轮 / PingPong 回到起点）。</summary>
        private void OnClipLoopCompleted(string clip) => _instance?.Events.NotifyClipLooped(clip);

        /// <summary>命名剪辑事件（.anim / .skel 里定义的事件名，如 AttackEnd / OnFootstep）。</summary>
        private void OnClipEventTriggered(string clip, AnimationEvent e)
            => _instance?.Events.NotifyNamedEvent(clip, e.Name);

        /// <summary>订阅清理（组件被移除/销毁时）。</summary>
        protected override void Disposing(bool disposing)
        {
            if (disposing) UnsubscribeHost();
            base.Disposing(disposing);
        }

        /// <inheritdoc/>
        protected override void InitializeCore()
        {
            base.InitializeCore(); // Component.Initialize 会设置 Enabled=true 并触发 OnEnable
            EnsureHost();
            if (_machine != null && _instance == null)
            {
                RebuildInstance();
            }
            if (_playOnInitialize)
            {
                Play();
            }
        }

        /// <summary>重建运行时实例并订阅其过渡事件。</summary>
        private void RebuildInstance()
        {
            if (_instance != null)
            {
                _instance.TransitionStarted -= OnTransitionStarted;
                _instance.StateChanged -= OnStateChanged;
            }

            if (_machine == null)
            {
                _instance = null;
                return;
            }

            _instance = new AnimationStateMachineInstance(_machine);
            _instance.TransitionStarted += OnTransitionStarted;
            // ★ 直接切状态（SetState / 脚本 Animator.SetState）**不产生过渡**，只触发 StateChanged——
            //   若不订阅，内部状态变了但**实际剪辑不会被切换**（表现为"切了状态但画面还停在旧动画/旧帧"，已报并修复）。
            _instance.StateChanged += OnStateChanged;

            if (_playing && Enabled)
            {
                ApplyCurrentState(0f);
            }
        }

        /// <summary>
        /// 直接切状态回调（<see cref="AnimationStateMachineInstance.SetState"/>）：立即应用目标状态的剪辑。
        /// <para>
        /// 说明：<c>SetState</c> 语义就是"立即切换（无淡入淡出）"，因此这里用 <c>fadeDuration = 0</c>；
        /// 需要淡入淡出请走"过渡"（条件触发）或脚本里的 <c>Animator.SetState(name, fade)</c> 之外的过渡路径。
        /// </para>
        /// </summary>
        private void OnStateChanged(AnimationStateMachineInstance instance, string? fromState, string toState)
        {
            if (_machine == null) return;
            AnimationState? target = _machine.GetState(toState);
            if (target == null) return;
            ApplyState(target, 0f);
        }

        /// <summary>过渡开始回调：让宿主淡入淡出到目标状态的剪辑，并应用其速率。</summary>
        private void OnTransitionStarted(AnimationStateMachineInstance instance, string fromState, string toState, float duration)
        {
            if (_machine == null) return;
            AnimationState? target = _machine.GetState(toState);
            if (target == null) return;
            ApplyState(target, duration);
        }

        /// <summary>把当前状态对应的剪辑应用到宿主（若与正在播放的剪辑一致且不重启则跳过）。</summary>
        private void ApplyCurrentState(float fadeDuration)
        {
            AnimationState? state = _instance?.CurrentState;
            if (state == null) return;
            ApplyState(state, fadeDuration);
        }

        /// <summary>应用状态到宿主：切剪辑（Play 或 CrossFade）并写入播放速率。宿主未就绪时挂起（见 P3b）。</summary>
        private void ApplyState(AnimationState state, float fadeDuration)
        {
            if (string.IsNullOrEmpty(state.ClipName)) return;
            EnsureHost();
            IAnimationClipHost? host = _host;
            if (host == null || !host.IsReady)
            {
                // P3b：宿主尚未就绪（无宿主组件 / SkeletonRenderer 尚未绑定 SkeletonData / 运行时 binder 顺序）
                // → 挂起本次应用，Update 在宿主就绪后补 ApplyState；不在此刻误报「剪辑未装载」。
                _pendingState = state;
                _pendingFade = fadeDuration;
                return;
            }
            _pendingState = null;
            _pendingFade = 0f;
            _wasHostReady = true;

            // ★ 防御：目标剪辑未装载时**告警并跳过**，而不是让宿主 Play 抛 KeyNotFoundException
            //   （状态机引用的剪辑应由 SceneStateMachineBinder 在装配期全部装入 / 存在于 SkeletonData.Animations；此处兜住漏装/资产缺失的坏档）。
            if (!host.HasClip(state.ClipName))
            {
                if (_warnedMissingClips.Add(state.ClipName))
                {
                    StoneEngine.Core.DebugLog.Warn(
                        $"[StateMachine] 状态「{state.Name}」引用的剪辑「{state.ClipName}」未装载" +
                        "（请确认该 .anim / .skel 动画存在且已被状态机引用；已跳过本次切换）");
                }
                return;
            }

            bool sameClip = string.Equals(host.CurrentClipName, state.ClipName, StringComparison.Ordinal)
                && !host.IsFading;
            if (state.RestartOnEnter || !sameClip)
            {
                if (fadeDuration > 0f)
                {
                    host.CrossFade(state.ClipName, fadeDuration);
                }
                else
                {
                    host.Play(state.ClipName);
                }
            }

            host.PlaybackSpeed = state.Speed;

            // ★ 进入状态 ⇒ 该状态的剪辑"已经在播"：显式置"剪辑开始"锁存。
            //   为什么不能只靠宿主的 Started 事件：源/目标共用同一剪辑且 RestartOnEnter=false 时
            //   `Play` 会被上面的判定跳过 ⇒ 没有 Started ⇒ 从该状态出发的"前置动画开始后"条件永远不成立。
            _instance?.Events.NotifyClipStarted(state.ClipName);
        }
    }
}
