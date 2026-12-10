using Microsoft.Xna.Framework;
using StoneEngine.Core;
using System;

namespace StoneEngine.Components
{
    /// <summary>
    /// 计时器组件抽象基类。
    /// <para><b>Interval</b> 含义由子类决定：FrameTimer 为帧数，SecondTimer 为毫秒。</para>
    /// <para><b>运行控制</b>：<see cref="Start"/> 开始 / 继续，<see cref="Stop"/> 暂停（保留进度），
    /// <see cref="Reset"/> 清零进度并停止。要重新开始：Reset() → Start()。</para>
    /// <para><b>时间缩放</b>：默认 <see cref="TimeScaleMode.Multiply"/>，乘以节点有效缩放；
    /// 设为 <see cref="TimeScaleMode.Absolute"/> 则忽略节点层级，仅用自身 <see cref="TimeScale"/>。</para>
    /// <para><b>自动重置</b>：<see cref="AutoReset"/>=true（默认）到达 Interval 后自动继续；
    /// =false 触发一次后停止（一次性计时器）。</para>
    /// </summary>
    public abstract class Timer : Component, IUpdateable, ITimeScaling,
        IUpdatableSettings, IUpdatableDriver
    {
        private int _updateOrder;
        private float _timeScale = 1.0f;
        private TimeScaleMode _timeScaleMode = TimeScaleMode.Multiply;
        private int _interval = 1000;

        /// <summary>每次到达 <see cref="Interval"/> 时触发。</summary>
        public event EventHandler<TickEventArgs> Tick;

        public event EventHandler<EventArgs> UpdateOrderChanged;

        public event EventHandler<EventArgs> TimeScaleChanged;

        public event EventHandler<EventArgs> TimeScaleModeChanged;

        /// <summary>计时器是否正在运行（true=计时中，false=暂停/停止）。</summary>
        protected bool _running;

        /// <summary>
        /// 是否自动重置并继续计时。
        /// <para>true（默认）：触发 Tick 后保留溢出量，继续下一轮。</para>
        /// <para>false：触发一次 Tick 后停止运行（一次性计时器）。</para>
        /// </summary>
        [SceneProperty(Category = "Timer", Label = "自动重置")]
        public bool AutoReset { get; set; } = true;

        /// <summary>
        /// <b>编辑器配置的 Tick 回调方法名</b>（<c>[TimerEventCallback]</c> 通道）。
        /// <para>
        /// 目标方法须带 <c>[TimerEventCallback]</c> 且签名为
        /// <c>void(object? sender, TickEventArgs e)</c>（<b>访问修饰符不限</b>），
        /// 位于<b>本节点</b>的脚本实例或组件上
        /// （查找规则与动画事件一致：先组件后脚本）。
        /// </para>
        /// <para>
        /// <b>空 = 不派发</b>（opt-in，旧场景零行为变化）。派发由 <c>SceneAssets</c> 的
        /// 计时器事件派发器在场景装配时挂载 —— 组件本身不碰反射 / 脚本系统（保持依赖方向）。
        /// </para>
        /// </summary>
        [SceneProperty(Category = "Timer", Label = "Tick 回调方法",
            AssetType = ScenePropertyAssetType.TimerCallback, Order = 10)]
        public string? TickCallback { get; set; }

        /// <summary>
        /// 触发间隔。FrameTimer 单位为帧，SecondTimer 单位为毫秒。
        /// 设置值 &lt; 1 会被钳制为 1。
        /// </summary>
        public virtual int Interval
        {
            get => _interval;
            set => _interval = Math.Max(1, value);
        }

        /// <summary>计时器是否正在运行。</summary>
        public bool IsRunning => _running;

        /// <summary>当前进度（0~1），表示距离下一次触发已完成的比率。</summary>
        public abstract float Progress { get; }

        /// <inheritdoc/>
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

        /// <inheritdoc/>
        [SceneProperty(Category = "Timer", Label = "时间缩放模式")]
        public TimeScaleMode TimeScaleMode
        {
            get => _timeScaleMode;
            set
            {
                if (_timeScaleMode == value) return;
                _timeScaleMode = value;
                OnTimeScaleModeChanged(this, EventArgs.Empty);
            }
        }

        /// <inheritdoc/>
        [SceneProperty(Category = "Timer", Label = "时间缩放", Min = 0, Max = 100, Step = 0.05)]
        public float TimeScale
        {
            get => _timeScale;
            set
            {
                if (_timeScale == value) return;
                _timeScale = value;
                OnTimeScaleChanged(this, EventArgs.Empty);
            }
        }

        protected Timer()
        {
        }

        /// <summary>
        /// 引擎逐帧驱动调用（<see cref="IUpdateable"/> 与 <see cref="IUpdatableDriver"/> 共用）。
        /// <para>显式接口实现 ⇒ 该方法在类型上不可见，脚本拿到计时器组件也调用不到。</para>
        /// </summary>
        void IUpdateable.Update(GameTime gameTime) => UpdateCore(gameTime);

        /// <inheritdoc cref="IUpdateable.Update" />
        void IUpdatableDriver.Update(GameTime gameTime)
        {
            // 运行期守卫：脚本主动回调上来时记录上报（观测层，不阻断）
            ScriptBoundaryGuard.CheckEntry(
                "StoneEngine.Components.Timer.Update",
                EngineBottomCategory.UpdateLoop,
                "逐帧驱动入口，只能由引擎 Tick/Node 树更新链调用。脚本请改用 IUpdatableSettings 调整 UpdateOrder，并订阅 Tick 事件。");
            UpdateCore(gameTime);
        }

        /// <summary>
        /// 子类覆写：实现计时推进逻辑。
        /// <para><b>这是子类写计时逻辑的入口</b>；驱动面 <c>Update</c> 本身对脚本不可见。</para>
        /// </summary>
        protected abstract void UpdateCore(GameTime gameTime);

        /// <summary>开始计时。若已暂停则继续，不重置进度。</summary>
        public virtual void Start()
        {
            _running = true;
        }

        /// <summary>暂停计时，保留已累积的进度。</summary>
        public virtual void Stop()
        {
            _running = false;
        }

        /// <summary>重置进度归零并停止计时。要重新开始请先 Reset() 再 Start()。</summary>
        public virtual void Reset()
        {
            _running = false;
        }

        /// <summary>等价于 Reset() + Start()：清零进度并立即开始计时。</summary>
        /// <summary>从头重新计时（事件回调：可在动画事件 / 外部逻辑中触发重计时）。</summary>
        [StoneEngine.Core.EventCallback(Label = "重新计时", Description = "从头重新计时（重置已累计时间并继续运行）")]
        public void Restart()
        {
            Reset();
            Start();
        }

        /// <summary>
        /// 解析当前有效时间缩放系数。
        /// <para><see cref="TimeScaleMode.Absolute"/>：仅使用自身 <see cref="TimeScale"/>，忽略节点层级；</para>
        /// 其他模式：节点有效缩放 × 自身 <see cref="TimeScale"/>。
        /// </summary>
        protected float ResolveEffectiveScale()
        {
            if (mountNode == null || TimeScaleMode == TimeScaleMode.Absolute)
                return TimeScale;

            return mountNode.GetEffectiveTimeScale() * TimeScale;
        }

        /// <summary>
        /// 触发 Tick 事件。子类在到达 Interval 时调用此方法。
        /// </summary>
        /// <param name="e">包含本次触发次数和溢出量的事件参数。</param>
        protected virtual void OnTick(TickEventArgs e)
        {
            Tick?.Invoke(this, e);
        }

        protected virtual void OnUpdateOrderChanged(object sender, EventArgs e)
        {
            UpdateOrderChanged?.Invoke(sender, e);
        }

        protected virtual void OnTimeScaleChanged(object sender, EventArgs e)
        {
            TimeScaleChanged?.Invoke(sender, e);
        }

        protected virtual void OnTimeScaleModeChanged(object sender, EventArgs e)
        {
            TimeScaleModeChanged?.Invoke(sender, e);
        }
    }

    /// <summary>
    /// <see cref="Timer.Tick"/> 事件参数。
    /// </summary>
    public class TickEventArgs : EventArgs
    {
        /// <summary>本次触发是计时器启动以来第几次 Tick（从 1 开始）。</summary>
        public int TickCount { get; }

        /// <summary>
        /// 本次触发时超过 Interval 的溢出量（单位与 Interval 相同）。
        /// <para>例如 Interval=1000ms，本帧累加到 1050ms → Overshoot=50。</para>
        /// AutoReset=true 时该值会被 carry over 到下一轮。
        /// </summary>
        public float Overshoot { get; }

        /// <summary>距上一次 Tick 的实际经过时间（单位与 Interval 相同，已含缩放）。</summary>
        public float Delta { get; }

        public TickEventArgs(int tickCount, float overshoot, float delta)
        {
            TickCount = tickCount;
            Overshoot = overshoot;
            Delta = delta;
        }
    }
}
