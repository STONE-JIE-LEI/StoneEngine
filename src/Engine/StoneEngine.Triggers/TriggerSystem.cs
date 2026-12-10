using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Nodes;
using System;
using System.Collections.Generic;

namespace StoneEngine.Triggers
{
    /// <summary>
    /// 全局触发器调度器：注册到 <c>EngineGame.Components</c> 即可启用整个触发器系统。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 设计要点（与物理控制器 <c>PhysicsController</c> 同范式，但**零物理依赖**）：
    /// <list type="bullet">
    /// <item>不使用触发器：不添加此组件 → 零开销；</item>
    /// <item>使用触发器：<c>new TriggerSystem(game)</c> 注册到 Components → 监听 <c>SceneManager</c> 场景切换，
    /// 固定步遍历当前场景全部节点，收集 <see cref="Trigger"/> 与候选目标，按三种接触方式做 Enter / Stay / Exit 状态机检测。</item>
    /// </list>
    /// </para>
    /// <para>
    /// 固定步（<c>EngineGame.FixedTick</c> 调度）中，<see cref="TriggerSystem"/> 推荐 <see cref="UpdateOrder"/>
    /// 置于 <c>SceneManager</c>（0）之后，以保证场景树变换已更新（<c>Transform</c> 世界矩阵就绪）。
    /// </para>
    /// </remarks>
    /// <example>
    /// 在游戏初始化阶段注册（常见于 <c>Demo.OnInitialize</c> 中、<c>base.OnInitialize()</c> 之前）：
    /// <code>
    /// _triggerSystem = new TriggerSystem(this);
    /// Components.Add(_triggerSystem);
    /// </code>
    /// </example>
    public sealed class TriggerSystem : IGameComponent, IFixedUpdateableSettings, IFixedUpdateDriver, IDisposable
    {
        private static TriggerSystem? _instance;
        private readonly EngineGame _game;
        private Scene? _previousScene;

        /// <summary>
        /// 获取全局唯一实例。
        /// </summary>
        /// <value>
        /// 当前进程中的 <see cref="TriggerSystem"/> 实例；未创建时为 <see langword="null"/>。
        /// 构造函数创建后即赋值，<see cref="Dispose"/> 时清空。
        /// </value>
        public static TriggerSystem? Instance => _instance;

        /// <summary>
        /// 获取或设置是否启用检测。
        /// </summary>
        /// <value><see langword="false"/> 时 <see cref="FixedUpdate"/> 直接返回，不发生任何检测。</value>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// 获取或设置更新顺序。
        /// </summary>
        /// <value>默认 <c>10</c>，置于 <c>SceneManager</c>（0）之后，确保场景变换先行更新。</value>
        public int UpdateOrder { get; set; } = 10;

        /// <summary>
        /// 创建全局触发器调度器。
        /// </summary>
        /// <param name="game">宿主游戏实例（<see cref="EngineGame"/>）。</param>
        /// <remarks>
        /// 构造函数不会自动注册到 <c>game.Components</c>，需用户显式 <c>game.Components.Add(this)</c>。
        /// 全进程仅允许一个实例（重复创建将抛出异常）。
        /// </remarks>
        /// <exception cref="ArgumentNullException">当 <paramref name="game"/> 为 <see langword="null"/> 时抛出。</exception>
        /// <exception cref="InvalidOperationException">当进程中已存在实例时抛出。</exception>
        public TriggerSystem(EngineGame game)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            if (_instance != null)
                throw new InvalidOperationException("TriggerSystem 只能被实例化一次。请移除重复添加。");
            _instance = this;
        }

        // ==================== IGameComponent ====================

        private bool _isInitialized;

        /// <summary>
        /// <see cref="IGameComponent"/> 初始化入口（由游戏组件系统调用；内部为懒初始化）。
        /// </summary>
        /// <remarks>
        /// 若组件系统在 <c>base.Initialize</c> 之后才被注册（如 Demo 在 <c>OnInitialize</c> 内注册），
        /// MonoGame 不会再自动回调本方法；此时 <see cref="FixedUpdate"/> 也会自行调用
        /// <see cref="EnsureInitialized"/> 兜底。
        /// </remarks>
        public void Initialize()
        {
            EnsureInitialized();
        }

        /// <summary>
        /// 懒初始化：兼容 <c>Components.Add</c> 在 <c>base.Initialize</c> 之后才调用的情况。
        /// </summary>
        /// <remarks>
        /// 采用与 <c>StoneEngine.Physics.PhysicsController</c> 相同的范式：
        /// 延迟到首次 <see cref="FixedUpdate"/> 或 <see cref="Initialize"/> 时再行查找
        /// <c>SceneManager</c> 并订阅其 <c>SceneChanged</c> 事件，避免在注册时机较晚时找不到 <c>SceneManager</c>。
        /// </remarks>
        private void EnsureInitialized()
        {
            if (_isInitialized) return;
            _isInitialized = true;

            // 不缓存 SceneManager：会话期宿主会切活跃栈，缓存会让播放结束后仍读旧栈。
            if (_game.Scenes == null)
                throw new InvalidOperationException("找不到 SceneManager，请确认 EngineGame 已初始化 SceneManager。");

            _game.SceneStackChanged += OnSceneChanged;
            if (_game.Scenes.Current != null)
            {
                _previousScene = _game.Scenes.Current;
            }
        }

        /// <summary>
        /// 场景切换回调：清空上一场景残留的活跃对，避免跨场景误判。
        /// </summary>
        /// <param name="sender">事件源（<c>SceneManager</c>）。</param>
        /// <param name="e">场景变更事件参数。</param>
        private void OnSceneChanged(object? sender, EventArgs e)
        {
            _previousScene = _game.Scenes.Current;
            // 切换场景时清空上一场景的活跃对，避免跨场景残留（新场景会从空开始检测）
            _activePairs.Clear();
        }

        // ==================== 状态机 ====================

        // 记录上一帧仍活跃的 (trigger, target) 对，用于推导 Enter/Stay/Exit
        private readonly HashSet<(Trigger, Node)> _activePairs = new();

        // ==================== IFixedUpdateableSettings, IFixedUpdateDriver ====================

        /// <summary>
        /// 固定步更新：执行触发器检测与 Enter / Stay / Exit 状态机推导。
        /// </summary>
        /// <param name="gameTime">当前帧时间信息。</param>
        /// <remarks>
        /// 执行流程：
        /// <list type="number">
        /// <item>若 <see cref="Enabled"/> 为 <see langword="false"/>、尚未初始化或当前场景冻结（暂停菜单）则直接返回；</item>
        /// <item>收集当前场景全部 <see cref="Trigger"/> 与候选目标节点（不再要求目标必须挂
        ///   <see cref="TriggerTarget"/> —— 方式 1 的「普通碰撞体」目标可以只有 RigidBody2D）；</item>
        /// <item>每对 (trigger, target) 交给 <see cref="TriggerContactResolver.TryResolve"/>：
        ///   按 <see cref="Trigger.DetectColliders"/> / <see cref="Trigger.DetectTriggerBodies"/> /
        ///   <see cref="Trigger.DetectTriggerShapes"/> 三种可独立开关的方式判定；</item>
        /// <item>根据上一帧活跃对推导 Enter / Stay，并补充推导 Exit；</item>
        /// <item>提交本帧活跃对。</item>
        /// </list>
        /// </remarks>
        void IFixedUpdateDriver.FixedUpdate(GameTime gameTime)
        {
            if (!Enabled) return;
            EnsureInitialized(); // 懒初始化（注册时机晚于 base.Initialize 时也能正常工作）
            if (_game.Scenes.Current is not Scene active) return;
            if (active.IsFreeze) return; // 场景冻结（暂停菜单）时不检测，避免暂停时仍触发

            // 1) 收集当前场景的 Trigger 与全部候选节点
            //    注意：不在此处过滤 Consumed（OneShot 已触发过的触发器），
            //    否则状态机会把已消费的触发器从 _activePairs 误判为 Exit。
            //    Consumed 的触发器在 RaiseXxx 内部直接 return，不再产生事件。
            var triggers = new List<Trigger>();
            var candidates = new List<Node>();
            foreach (var node in active.Nodes.GetNodes())
            {
                var t = node.GetComponent<Trigger>();
                if (t != null && t.MountNode != null) triggers.Add(t);
                candidates.Add(node);
            }

            // 2) 两两检测 + 状态机（几何口径见 TriggerContactResolver 的三种方式说明）
            var currentPairs = new HashSet<(Trigger, Node)>();
            foreach (var trigger in triggers)
            {
                foreach (var targetNode in candidates)
                {
                    if (!TriggerContactResolver.TryResolve(trigger, targetNode, out _, out Vector2 contact))
                        continue;

                    currentPairs.Add((trigger, targetNode));
                    var pairKey = (trigger, targetNode);
                    if (_activePairs.Contains(pairKey))
                    {
                        trigger.RaiseStay(targetNode, new TriggerEventArgs(trigger, targetNode, TriggerPhase.Stay, contact));
                    }
                    else
                    {
                        trigger.RaiseEnter(targetNode, new TriggerEventArgs(trigger, targetNode, TriggerPhase.Enter, contact));
                    }
                }
            }

            // 3) 推导 Exit：上一帧在、本帧不在
            foreach (var pair in _activePairs)
            {
                if (!currentPairs.Contains(pair))
                {
                    var (trigger, targetNode) = pair;
                    if (trigger.MountNode == null) continue;
                    var contact = targetNode.Transform.GetWorldPosition2D();
                    trigger.RaiseExit(targetNode, new TriggerEventArgs(trigger, targetNode, TriggerPhase.Exit, contact));
                }
            }

            // 4) 提交本帧状态
            _activePairs.Clear();
            foreach (var p in currentPairs) _activePairs.Add(p);
        }

        // ==================== 释放 ====================

        /// <summary>
        /// 释放触发器系统：取消 <c>SceneManager</c> 订阅、清空活跃对、清空全局实例引用。
        /// </summary>
        /// <remarks>
        /// 释放后 <see cref="Instance"/> 被置空，允许重新创建实例；
        /// <see cref="Enabled"/> 置 <see langword="false"/> 以防后续误用。
        /// </remarks>
        public void Dispose()
        {
            _game.SceneStackChanged -= OnSceneChanged;
            _activePairs.Clear();
            if (_instance == this) _instance = null;
            Enabled = false;
        }
    }
}
