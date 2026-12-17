using System;
using Microsoft.Xna.Framework;
using StoneEngine.AI;
using StoneEngine.Components;
using StoneEngine.Core;

namespace StoneEngine.AI.Components
{
    /// <summary>
    /// AI 状态机场景组件：把 <c>.aifsm</c> 资产（<see cref="AIStateMachine"/>）绑定到节点，并在每帧驱动
    /// <see cref="AIStateMachineInstance"/>。可由 <c>SceneAIBinder</c> 经 <see cref="LoadAsset"/> 装载，
    /// 也可在脚本/编辑器中直接设置 <see cref="StateMachine"/>。
    /// <para>
    /// 生命周期：没有资产时 <see cref="Instance"/> 为 null；<see cref="LoadAsset"/> 或给 <see cref="StateMachine"/>
    /// 赋新值会重建实例（黑板写回默认值并进入初始状态），并把实例的 <see cref="AIStateMachineInstance.StateChanged"/>
    /// 转发到组件的 <see cref="StateChanged"/>；<see cref="AutoTick"/> 为 true 时 <c>UpdateCore</c> 每帧调用 <c>Instance.Tick</c>。
    /// </para>
    /// <para>
    /// 实例与资产分离：同一份 <see cref="AIStateMachine"/> 资产可被多个组件/节点共享，各自持有独立的黑板与状态游标。
    /// </para>
    /// </summary>
    public sealed class AIStateMachineComponent : UpdateableComponent
    {
        private AIStateMachine? _machine;
        private AIStateMachineInstance? _instance;

        /// <summary>
        /// 状态机资产名（.aifsm；由 <c>SceneAIBinder</c> 在场景装配后读取并调用 <see cref="LoadAsset"/>）。
        /// 在检查器中以 AI 状态机资产下拉选择；直接改本属性不会自动装载资产。
        /// </summary>
        [SceneProperty(Category = "AI 状态机", Label = "状态机资产", Order = 0,
            AssetType = ScenePropertyAssetType.AIStateMachine)]
        public string StateMachineAsset { get; set; } = string.Empty;

        /// <summary>是否在 <c>UpdateCore</c> 中自动推进状态机（默认 true）；关闭后由脚本手动调用 <see cref="ForceState"/> / 实例 Tick。</summary>
        [SceneProperty(Category = "AI 状态机", Label = "自动推进", Order = 1)]
        public bool AutoTick { get; set; } = true;

        /// <summary>
        /// 状态机资产（运行时模型）。赋新值会重建 <see cref="Instance"/>（写默认值、进入初始状态）；
        /// 赋 null 会清空实例；赋同一个引用不重建（需要重新开始请用 <see cref="ResetStateMachine"/> 或 <see cref="LoadAsset"/>）。
        /// </summary>
        public AIStateMachine? StateMachine
        {
            get => _machine;
            set
            {
                if (ReferenceEquals(_machine, value)) return;
                _machine = value;
                RebuildInstance();
            }
        }

        /// <summary>当前运行时实例；未装载资产时为 null。</summary>
        public AIStateMachineInstance? Instance => _instance;

        /// <summary>当前状态名；未装载资产时为空串。</summary>
        public string CurrentState => _instance?.CurrentState ?? string.Empty;

        /// <summary>当前实例的参数黑板快捷访问；未装载资产时为 null。</summary>
        public Blackboard? Blackboard => _instance?.Blackboard;

        /// <summary>
        /// 状态变化事件（from, to）：转发自当前实例的 <see cref="AIStateMachineInstance.StateChanged"/>；
        /// 过渡触发或 <see cref="ForceState"/> 时触发，初始进入与 Reset 不触发。
        /// 重新 <see cref="LoadAsset"/> 后自动转发到新实例；组件订阅一次即可。
        /// </summary>
        public event Action<string, string>? StateChanged;

        /// <summary>
        /// 装载状态机资产（由 <c>SceneAIBinder</c> 调用）：记录资产名并重建实例。
        /// 即使传入的是与当前相同的模型引用也会强制重建（重新写默认值并回到初始状态）。
        /// 传入 null 表示清空资产（<see cref="Instance"/> 变为 null，保留资产名）。
        /// </summary>
        /// <param name="machine">反序列化得到的状态机模型（可为 null）。</param>
        /// <param name="assetName">资产名（写入 <see cref="StateMachineAsset"/>）。</param>
        public void LoadAsset(AIStateMachine? machine, string assetName)
        {
            StateMachineAsset = assetName ?? string.Empty;
            _machine = machine;
            RebuildInstance();
        }

        /// <summary>强制切换到指定状态（转发到实例 <see cref="AIStateMachineInstance.ForceState"/>）；不存在则忽略。无实例时忽略。</summary>
        /// <param name="state">目标状态名。</param>
        public void ForceState(string state) => _instance?.ForceState(state);

        /// <summary>重置状态机（转发到实例 <see cref="AIStateMachineInstance.Reset"/>）：回初始状态、清零计时、黑板写回默认值。无实例时忽略。</summary>
        public void ResetStateMachine() => _instance?.Reset();

        /// <summary>写入布尔参数（转发到实例黑板）；无实例时忽略。</summary>
        /// <param name="name">参数名。</param>
        /// <param name="value">值。</param>
        public void SetParameter(string name, bool value) => _instance?.SetParameter(name, value);

        /// <summary>写入浮点参数（转发到实例黑板）；无实例时忽略。</summary>
        /// <param name="name">参数名。</param>
        /// <param name="value">值。</param>
        public void SetParameter(string name, float value) => _instance?.SetParameter(name, value);

        /// <summary>写入整数参数（转发到实例黑板）；无实例时忽略。</summary>
        /// <param name="name">参数名。</param>
        /// <param name="value">值。</param>
        public void SetParameter(string name, int value) => _instance?.SetParameter(name, value);

        /// <summary>写入字符串参数（转发到实例黑板）；无实例时忽略。</summary>
        /// <param name="name">参数名。</param>
        /// <param name="value">值；null 归一为空字符串。</param>
        public void SetParameter(string name, string? value) => _instance?.SetParameter(name, value);

        /// <summary>
        /// 每帧驱动：<see cref="AutoTick"/> 为 true 且 <see cref="Instance"/> 非 null 时，
        /// 以 <c>gameTime.ElapsedGameTime.TotalSeconds</c> 调用 <see cref="AIStateMachineInstance.Tick"/>。
        /// </summary>
        /// <param name="gameTime">当前帧时间。</param>
        protected override void UpdateCore(GameTime gameTime)
        {
            if (!AutoTick) return;
            // 编辑态不自动 Tick（避免编辑器里状态机自己切换）；工作台预览直接驱动独立实例，F6/F5 照常运行。
            if (MountNode?.OwnerScene?.IsEditorScene == true) return;
            AIStateMachineInstance? instance = _instance;
            if (instance == null) return;
            instance.Tick((float)gameTime.ElapsedGameTime.TotalSeconds);
        }

        // ==================== 内部实现 ====================

        /// <summary>按当前 <see cref="_machine"/> 重建实例并重新订阅其 StateChanged（旧实例先退订）。</summary>
        private void RebuildInstance()
        {
            AIStateMachineInstance? old = _instance;
            if (old != null) old.StateChanged -= OnInstanceStateChanged;
            _instance = null;

            AIStateMachine? machine = _machine;
            if (machine == null) return;

            var instance = new AIStateMachineInstance(machine);
            instance.StateChanged += OnInstanceStateChanged;
            _instance = instance;
        }

        /// <summary>实例状态变化 → 转发到组件事件。</summary>
        private void OnInstanceStateChanged(string from, string to) => StateChanged?.Invoke(from, to);
    }
}
