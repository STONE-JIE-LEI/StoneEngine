using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;

namespace StoneEngine
{
    /// <summary>场景退出时的资源卸载策略。</summary>
    public enum UnloadPolicy
    {
        /// <summary>保留内存（不卸载内容，便于快速重新进入）。</summary>
        KeepInMemory,
        /// <summary>卸载内容（默认）。</summary>
        UnloadContent,
        /// <summary>立即销毁并标记为 Unloaded。</summary>
        DestroyImmediately
    }

    /// <summary>场景生命周期状态。</summary>
    public enum SceneState
    {
        /// <summary>未初始化。</summary>
        Uninitialized,
        /// <summary>初始化中。</summary>
        Initializing,
        /// <summary>活动（更新/渲染中）。</summary>
        Active,
        /// <summary>冻结（暂停更新，用于暂停菜单等主动冻结场景）。</summary>
        Frozen,
        /// <summary>等待（Push 压栈后被动冻结，非当前场景，GUI 不应穿透更新）。</summary>
        Wait,
        /// <summary>退出中。</summary>
        Exiting,
        /// <summary>已卸载（DestroyImmediately 后）。</summary>
        Unloaded
    }

    /// <summary>
    /// 场景基类。一个场景 = 一棵节点树（<see cref="Nodes"/>）+ 生命周期（初始化/加载/更新/退出）。
    /// 由 <see cref="SceneManager"/> 以栈形式管理，只有活动场景被更新与渲染。
    /// 支持子场景（<see cref="SubScenes"/>）：父场景生命周期、Freeze/Wait 状态会递归传播到子场景，
    /// 适用于「主场景常驻 GUI、关卡子场景可独立切换」的组合模式。
    /// ⚠️ MVP 限制：UIDesktop 仅建议挂在根场景（ParentScene==null）上；子场景内的桌面控件 GUI
    /// 不会被 UIInputLayer 正确驱动（UIInputLayer 当前为单一 Desktop 模式），如子场景需 GUI
    /// 请把 UIDesktop 挂在父/根场景上，子场景内可使用普通节点放游戏世界内的可渲染控件。
    /// 子类重写 <see cref="Initialize"/> / <see cref="LoadContent"/> / <see cref="Update"/> / <see cref="UnloadContent"/> 实现游戏逻辑。
    /// </summary>
    public abstract partial class Scene : IInitializable, IInitializableDriver, IUsableContent, IUsableContentDriver, IEngineDisposable
    {
        EngineGame _game;
        protected internal bool initialized = false;
        protected internal bool loaded = false;
        protected bool freeze = false;
        private SceneState _state = SceneState.Uninitialized;
        private float timeScale = 1f;
        private Scene _parentScene;
        private readonly List<Scene> _subScenes = new List<Scene>();

        // —— 鼠标/光标状态的「进入期望 + 快照还原」（Scene 基类统一管理，避免子类各自保存遗漏）——
        /// <summary>进入场景后期望的 <see cref="EngineGame.IsMouseVisible"/>；null 表示不干涉。</summary>
        public bool? DesiredMouseVisible { get; set; }
        /// <summary>进入场景后期望的 <see cref="MouseCursor"/> 形状；null 表示不干涉。
        /// （MonoGame 的 MouseCursor 是引用类型，此处直接用 null 表示"不设置"。）</summary>
        public MouseCursor DesiredMouseCursor { get; set; }  // null = don't care
        /// <summary>进入时保存的鼠标快照，Exit 时由 <see cref="OnExiting"/> 严格还原。
        /// Item1 = IsMouseVisible，Item2 = 进入前最后一次被 SceneManager / 代码显式设置的 Cursor 形状（若未知则 Arrow）。</summary>
        private (bool Visible, MouseCursor Cursor) _mouseSnapshot;
        /// <summary>标记快照是否已保存（防止重入 OnEntered 多次覆盖快照为错误值）。</summary>
        private bool _mouseSnapshotTaken;

        /// <summary>场景名称。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>任意用户标签。</summary>
        public object Tag { get; set; }

        /// <summary>场景唯一 Id。</summary>
        public long Id { get; set; } = 0;

        /// <summary>所属游戏宿主。</summary>
        public EngineGame Game { get { return _game; } }

        /// <summary>场景级时间流速（影响整个节点树的更新；负数抛 <see cref="InvalidDataException"/>）。</summary>
        public float TimeScale
        {
            get { return timeScale; }
            set
            {
                if (value < 0)
                {
                    throw new InvalidDataException($"Invalid value '{value}', the time flow rate cannot be a negative number.");
                }
                timeScale = value;   
            }
        }

        /// <summary>
        /// 本帧已乘入传入 <see cref="Update(GameTime)"/> 的累计场景时间缩放（祖先场景 × 自身）。
        /// 由 <see cref="SceneManager"/> 在每个根场景更新前写入；子场景由父场景按
        /// <c>父累计因子 × 子场景.TimeScale</c> 写入。供 NodeTree 把完整有效因子通知给
        /// <see cref="ITimeScaleAware"/> 组件（仅场景/节点树时间轴使用，默认 1）。
        /// </summary>
        internal float CurrentUpdateTimeScale { get; set; } = 1f;

        /// <summary>当前生命周期状态。</summary>
        public SceneState State { get { return _state; } }

        /// <summary>是否处于冻结状态（<see cref="Freeze"/> 后为 true，<see cref="SetWait"/> 后也为 true）。</summary>
        public bool IsFreeze { get { return freeze || State == SceneState.Wait; } }

        /// <summary>是否处于活动状态。</summary>
        public bool IsActive { get { return State == SceneState.Active; } }

        /// <summary>是否启用。</summary>
        public bool Enabled { get; set; }

        /// <summary>
        /// 场景节点树（根节点为只读容器）。
        /// <para>
        /// ★ 2026-12-01 起为 <c>internal</c>：外部（脚本 / 用户游戏）请改用
        /// <c>StoneEngine.API.NodeAPI</c> 的静态 API —— 直接暴露 <c>NodeTree</c>
        /// （继承 <c>Collection&lt;T&gt;</c>）会让调用方绕过遍历期延迟队列与场景归属维护。
        /// 引擎仓库内部程序集通过 <c>InternalsVisibleTo</c> 继续使用本属性。
        /// </para>
        /// </summary>
        internal NodeTree Nodes { get; }

        /// <summary>父场景引用；null 表示根场景。</summary>
        public Scene ParentScene { get { return _parentScene; } }

        /// <summary>直接子场景集合（只读）。多个子场景可同时 Active，按添加顺序分层叠加。</summary>
        public IReadOnlyList<Scene> SubScenes => _subScenes.AsReadOnly();

        /// <summary>当前处于 Active 状态的第一个子场景；若不存在则返回 null。</summary>
        public Scene ActiveSubScene => _subScenes.FirstOrDefault(s => s.IsActive);

        /// <summary>
        /// 本场景是否<b>参与显示</b>：已初始化且未处于退出/卸载流程。
        /// <para>
        /// <see cref="SceneState.Active"/> / <see cref="SceneState.Frozen"/>（暂停）/ <see cref="SceneState.Wait"/>（被压栈等待）
        /// 都仍在屏幕上，只是不再更新；只有 <see cref="SceneState.Uninitialized"/> /
        /// <see cref="SceneState.Initializing"/> / <see cref="SceneState.Exiting"/> / <see cref="SceneState.Unloaded"/>
        /// 才算不参与显示。
        /// </para>
        /// </summary>
        public bool IsParticipatingInDisplay => State is SceneState.Active or SceneState.Frozen or SceneState.Wait;

        /// <summary>
        /// 当前<b>参与显示的最上层</b>子场景（子场景按添加顺序分层叠加，故取最后一个）；没有则返回 null。
        /// <para>
        /// 与 <see cref="ActiveSubScene"/> 的区别：后者只看 <see cref="SceneState.Active"/>，
        /// 因此暂停（<see cref="Freeze"/> → Frozen）时会返回 null。视觉继承类属性（如清屏色）
        /// 应使用本属性 —— 暂停的场景仍在屏幕上，不该丢掉自己的视觉配置。
        /// </para>
        /// </summary>
        public Scene? VisibleSubScene => _subScenes.LastOrDefault(s => s.IsParticipatingInDisplay);

        /// <summary>当前游戏的输入管线具体实现（取自 <c>Game.InputPipeline</c> 强转）；未初始化时为 null。</summary>
        public InputPipeline? InputPipelineImpl => Game.InputPipeline as InputPipeline;

        /// <summary>
        /// 本场景的每帧清屏颜色。
        /// <para>
        /// <see langword="null"/> 表示<b>未指定</b>（默认）：此时沿用上层场景的清屏色，
        /// 见 <see cref="EffectiveScreenClearColor"/>。子场景通常只在需要改变背景时设值，
        /// 其余情况保持 <see langword="null"/> 以便继承父场景 —— 例如关卡子场景设自己的环境色，
        /// 而叠加在其上的 UI 子场景不设值，背景仍是关卡的。
        /// </para>
        /// </summary>
        public Color? ScreenClearColor { get; set; }

        /// <summary>
        /// 本场景链上「当前生效」的清屏颜色。
        /// <para>
        /// 解析规则：先上溯到<b>根场景</b>，再沿 <see cref="VisibleSubScene"/> 下潜收集
        /// 「根 → … → 最上层参与显示的子场景」整条链，然后从<b>最具体（最深）</b>的场景向根回退，
        /// 取其中<b>第一个显式设置过</b> <see cref="ScreenClearColor"/> 的颜色；
        /// 整条链都没指定时回退 <see cref="Color.Black"/>。
        /// </para>
        /// <para>
        /// 因此：<b>子场景设置的颜色会覆盖父场景</b>（这正是关卡子场景改环境色的用法）；
        /// 子场景不设值时自动继承父场景；从链上任意一个场景查询都得到同一个结果。
        /// </para>
        /// <para>
        /// 注意这里用的是 <see cref="VisibleSubScene"/> 而非 <see cref="ActiveSubScene"/>：
        /// 暂停（Frozen）或被压栈（Wait）的子场景依旧在屏幕上，必须继续贡献自己的清屏色，
        /// 否则一开暂停菜单背景就会掉回父场景的颜色。
        /// </para>
        /// </summary>
        /// <remarks>
        /// 渲染清屏（<c>EngineGame.Draw</c> / <c>RenderManager</c>）以活动顶层场景为入口取值。
        /// 上溯/下潜均有深度上限（<see cref="MaxSceneChainDepth"/>），防御异常的父子环路。
        /// </remarks>
        public Color EffectiveScreenClearColor
        {
            get
            {
                // ① 上溯到根场景（无父者）
                Scene root = this;
                for (int i = 0; i < MaxSceneChainDepth && root.ParentScene != null; i++)
                    root = root.ParentScene;

                // ② 从根沿「最上层参与显示的子场景」下潜；色彩语义=取链中「最深」的显式颜色
                //    （子场景越深越具体，覆盖父场景）。沿链每步覆盖记住即可，无需缓冲数组——
                //    免每帧分配（清屏色在每帧 Draw 多次解析，旧版每帧 new List<Scene>(4)）。
                Color result = Color.Black;
                bool found = false;
                Scene? s = root;
                for (int depth = 0; s != null && depth < MaxSceneChainDepth; depth++)
                {
                    if (s.ScreenClearColor.HasValue)
                    {
                        result = s.ScreenClearColor!.Value;
                        found = true;
                    }
                    s = s.VisibleSubScene;
                }
                return found ? result : Color.Black;
            }
        }

        /// <summary>沿场景链解析清屏色时的最大深度（防御父子环路）。</summary>
        private const int MaxSceneChainDepth = 32;

        /// <summary>场景初始化完成时触发。</summary>
        public event EventHandler Initialized;
        /// <summary>场景内容加载完成时触发。</summary>
        public event EventHandler ContentLoaded;
        /// <summary>场景内容卸载完成时触发。</summary>
        public event EventHandler ContentUnloaded;
        /// <summary>场景开始进入（即将变为 Active）时触发。对标 <see cref="Exiting"/>，用于进入前的准备工作。</summary>
        public event EventHandler<SceneEnterEventArgs> Entering;
        /// <summary>场景进入完成（已变为 Active）时触发。对标 <see cref="Exited"/>，用于重入（KeepInMemory 后再 Push）时重新应用配置。</summary>
        public event EventHandler<SceneEnterEventArgs> Entered;
        /// <summary>场景开始退出时触发。</summary>
        public event EventHandler<SceneUnloadEventArgs> Exiting;
        /// <summary>场景退出完成时触发。</summary>
        public event EventHandler<SceneUnloadEventArgs> Exited;
        /// <summary>场景重置完成时触发。</summary>
        public event EventHandler Reseted;
        /// <summary>场景状态切换时触发。</summary>
        public event EventHandler<SceneEventArgs> StateChanged;
        /// <summary>场景变为活动时触发。</summary>
        public event EventHandler<SceneEventArgs> Active;
        /// <summary>场景变为非活动时触发。</summary>
        public event EventHandler<SceneEventArgs> Inactive;
        /// <summary>子场景被加入本场景时触发。</summary>
        public event EventHandler<SceneManagerEventArgs> SubSceneAdded;
        /// <summary>子场景从本场景移除时触发。</summary>
        public event EventHandler<SceneManagerEventArgs> SubSceneRemoved;

        /// <summary>构造场景并创建其节点树。</summary>
        /// <param name="game">所属游戏宿主（不可为 null）。</param>
        protected Scene(EngineGame game)
        {
            _game = game ?? throw new ArgumentNullException(nameof(game));
            Nodes = new NodeTree(this);
            Nodes.Root.SetReadOnly(true);
        }

        // ======================================================================
        //  子场景管理（SubScene API）
        // ======================================================================

        /// <summary>
        /// 添加子场景：建立父子引用，按父场景当前状态同步初始化/加载内容与状态。
        /// 触发 <see cref="SubSceneAdded"/> 并通知 Game 中全部 <see cref="IMarkableInvalidate"/> 刷新缓存。
        /// </summary>
        /// <param name="subScene">要添加的子场景（非 null、且不能是父链中的祖先，否则抛回环异常）。</param>
        public void AddSubScene(Scene subScene)
        {
            if (subScene == null) throw new ArgumentNullException(nameof(subScene));
            if (subScene == this) throw new InvalidOperationException("Cannot add a scene as a sub-scene of itself.");
            if (subScene._parentScene != null) throw new InvalidOperationException($"Scene '{subScene.Name}' is already a sub-scene of another scene ('{subScene._parentScene.Name}'). Remove it first.");
            // 回环检测：沿当前场景的父链向上追溯，若 subScene 已在祖先链中则禁止（防止 A→B→A 死循环）。
            for (var ancestor = this; ancestor != null; ancestor = ancestor._parentScene)
            {
                if (ReferenceEquals(ancestor, subScene))
                    throw new InvalidOperationException("Circular subscene reference detected: the added subscene is already an ancestor of this scene.");
            }
            if (_subScenes.Contains(subScene)) return;

            subScene._parentScene = this;
            _subScenes.Add(subScene);

            // 按父场景当前生命周期同步子场景：若父已初始化/加载，则子立即跟上。
            if (this.initialized && !subScene.initialized)
                subScene.DoInitialize();
            if (this.loaded && !subScene.loaded)
                subScene.DoLoadContent();

            // 状态同步：与父场景保持一致（Frozen/Wait/Active）。
            switch (this.State)
            {
                case SceneState.Frozen:
                    subScene.Freeze();
                    break;
                case SceneState.Wait:
                    subScene.SetWait();
                    break;
                case SceneState.Active:
                    // 若子场景在初始化后被冻结（例如上面没走分支），确保解冻。
                    if (subScene.State != SceneState.Active)
                        subScene.Unfreeze();
                    break;
            }

            // 触发事件 + 通知引擎核心组件刷新缓存（RenderManager 等）。
            OnSubSceneAdded(this, new SceneManagerEventArgs(subScene));
            NotifyMarkableInvalidates();
        }

        /// <summary>
        /// 移除子场景：按策略退出子场景、断开父子引用，触发 <see cref="SubSceneRemoved"/>
        /// 并通知 Game 中全部 <see cref="IMarkableInvalidate"/> 刷新缓存。
        /// </summary>
        /// <param name="subScene">要移除的子场景。</param>
        /// <param name="policy">子场景的退出卸载策略。</param>
        public void RemoveSubScene(Scene subScene, UnloadPolicy policy = UnloadPolicy.UnloadContent)
        {
            if (subScene == null) throw new ArgumentNullException(nameof(subScene));
            if (!_subScenes.Contains(subScene)) return;

            _subScenes.Remove(subScene);
            subScene.Exit(policy);
            subScene._parentScene = null;

            OnSubSceneRemoved(this, new SceneManagerEventArgs(subScene));
            NotifyMarkableInvalidates();
        }

        /// <summary>按类型查找第一个匹配的子场景（递归到后代）。</summary>
        public T GetSubScene<T>() where T : Scene
        {
            foreach (var sub in _subScenes)
            {
                if (sub is T t) return t;
                var inner = sub.GetSubScene<T>();
                if (inner != null) return inner;
            }
            return null;
        }

        /// <summary>按名称查找第一个匹配的子场景（递归到后代）。</summary>
        public Scene GetSubScene(string name)
        {
            foreach (var sub in _subScenes)
            {
                if (sub.Name == name) return sub;
                var inner = sub.GetSubScene(name);
                if (inner != null) return inner;
            }
            return null;
        }

        /// <summary>
        /// 切换子场景：先退出所有现有 Active 子场景（按 <paramref name="oldPolicy"/>），
        /// 再添加 <paramref name="newSubScene"/>，最后重置鼠标光标为 Arrow。
        /// 适合关卡切换等「替换当前子场景」的场景。
        /// </summary>
        /// <param name="newSubScene">新的子场景。</param>
        /// <param name="oldPolicy">旧 Active 子场景的退出卸载策略。</param>
        public void SwitchSubScene(Scene newSubScene, UnloadPolicy oldPolicy = UnloadPolicy.DestroyImmediately)
        {
            if (newSubScene == null) throw new ArgumentNullException(nameof(newSubScene));
            // 先收集当前 Active 的快照，避免遍历中修改 _subScenes。
            var actives = _subScenes.Where(s => s.IsActive).ToList();
            foreach (var old in actives)
                RemoveSubScene(old, oldPolicy);
            AddSubScene(newSubScene);
            // 切换子场景后重置鼠标光标为默认箭头：避免旧子场景 GUI 残留手型/输入光标等形状。
            Mouse.SetCursor(MouseCursor.Arrow);
        }

        /// <summary>枚举本场景及其全部后代子场景的节点（用于跨场景相机选举 / 渲染收集等）。</summary>
        public static IEnumerable<Node> EnumerateAllNodesRecursive(Scene scene)
        {
            foreach (var n in scene.Nodes.GetNodes()) yield return n;
            foreach (var sub in scene._subScenes)
            {
                foreach (var n in EnumerateAllNodesRecursive(sub)) yield return n;
            }
        }

        // ======================================================================
        //  生命周期（级联子场景）
        // ======================================================================

        /// <summary>
        /// 退出场景：先级联退出全部子场景（倒序）→ 再置自身 Exiting → 构造带鼠标还原信息的 <see cref="SceneUnloadEventArgs"/>
        /// → 触发 Exiting（基类里自动把鼠标还原到进入前快照）→ 按策略卸载内容/注销相机
        /// → 必要时置 Unloaded → 触发 Exited → 清除鼠标快照标志（下次再 Push 进入重新 capture）。
        /// </summary>
        /// <param name="policy">资源卸载策略。</param>
        public virtual void Exit(UnloadPolicy policy)
        {
            if (_state == SceneState.Exiting || _state == SceneState.Unloaded) return;

            // 级联退出所有子场景（倒序，避免栈式依赖问题）。
            for (int i = _subScenes.Count - 1; i >= 0; i--)
            {
                var sub = _subScenes[i];
                sub.Exit(policy);
                sub._parentScene = null;
            }
            _subScenes.Clear();

            SetState(SceneState.Exiting);

            // —— 鼠标还原：优先使用"本场景最新一次 OnEntering 捕获的快照"
            //    （若 _mouseSnapshotTaken==false 说明场景从未真正进入过 Active，
            //     回退值：Visible=true（引擎默认初始值），Cursor=Arrow。）
            bool restoredVisible = _mouseSnapshotTaken ? _mouseSnapshot.Visible : true;
            MouseCursor restoredCursor = _mouseSnapshotTaken ? _mouseSnapshot.Cursor : MouseCursor.Arrow;

            var args = new SceneUnloadEventArgs(policy, restoredVisible, restoredCursor);
            OnExiting(this, args);

            // 基类保证：Exiting 事件分发后立即应用还原（子类/订阅者不再需要自己写 Game.IsMouseVisible = _prevXxx）
            if (_game != null) _game.IsMouseVisible = restoredVisible;
            Mouse.SetCursor(restoredCursor);

            DoUnloadContent(policy);
            UnregisterAllCameras();

            if (policy == UnloadPolicy.DestroyImmediately)
            {
                // ★ 销毁语义必须真的销毁节点树（而不只是打个 Unloaded 标记）。
                //   Node.Dispose 是组件 Disposing → 行为桥 OnDestroy 的唯一触发源：
                //   不销毁节点 ⇒ 脚本的 OnDestroy 永远不会执行 ⇒ 在 OnCreate 里订阅的
                //   长生命周期事件（如 EngineGame.Rendering）会永久残留（编辑器每次 Play 泄漏一份）。
                //   NodeTree.Clear 递归 Dispose 根节点并重建空根，天然幂等。
                Nodes.Clear();
                SetState(SceneState.Unloaded);
            }

            // 清除快照标志：下次再 Push 进入时重新 capture 当时的 Previous 鼠标状态
            // （否则"进 Main(A) → Push TileMap(B) → Pop 还原到 A → 再次 Push TileMap(B)"
            //   第二次进入会沿用第一次进入时的快照，若 A 已经修改了鼠标则不对。）
            _mouseSnapshotTaken = false;

            OnExited(this, args);
        }

        /// <summary>以默认策略（<see cref="UnloadPolicy.UnloadContent"/>）退出场景。</summary>
        public void Exit()
        {
            Exit(UnloadPolicy.UnloadContent);
        }

        /// <summary>
        /// 重置场景：先级联重置所有子场景 → 再清空自身节点树并回到 Uninitialized
        /// （下次进入会重新初始化）。
        /// </summary>
        public virtual void Reset()
        {
            if (_state == SceneState.Uninitialized) return;
            foreach (var sub in _subScenes)
                sub.Reset();
            Nodes.Clear();
            initialized = false;
            loaded = false;
            SetState(SceneState.Uninitialized);
            OnReseted(this, EventArgs.Empty);
        }

        /// <summary>切换场景状态并触发 <see cref="StateChanged"/>（状态未变则不触发）。
        /// 当目标状态为 <see cref="SceneState.Active"/> 时，按序：
        ///   捕获鼠标可见性快照 → 构造 <see cref="SceneEnterEventArgs"/>（含 Previous/Desired 鼠标信息）
        ///   → <see cref="Entering"/> → 状态切换 → <see cref="StateChanged"/> → <see cref="Active"/>
        ///   → <see cref="OnEntered"/> 应用 <see cref="DesiredMouseVisible"/>/<see cref="DesiredMouseCursor"/>
        ///   → <see cref="Entered"/>。
        /// 确保进入（含重入 KeepInMemory 场景）生命周期与 <see cref="Exit"/> 对称，且鼠标状态不会串场。</summary>
        public void SetState(SceneState newState)
        {
            if (_state == newState) return;

            SceneState oldState = _state;

            // —— 进入（Active）生命周期：对标 Exit 中 Exiting → 操作 → Exited 的顺序 ——
            if (newState == SceneState.Active)
            {
                // ① 快照：Previous 鼠标可见性（实时读 Game.IsMouseVisible）；
                //   PreviousCursor：SceneManager.SwitchTo 已经先把系统光标重置为 Arrow，
                //   且 Pop.Unfreeze() 之前上层已还原过，因此用 Arrow 作为基准是正确的。
                bool prevMouseVisible = _game?.IsMouseVisible ?? true;
                MouseCursor prevCursor = MouseCursor.Arrow;
                bool? desiredVisible = DesiredMouseVisible;
                MouseCursor desiredCursor = DesiredMouseCursor;  // 引用类型：null = 未指定

                // 首次进入/首次进入后的重入：只在"还没有快照"时保存一次
                // （避免已激活后又通过 SetState(Active) 错误地把当前场景设置的 Desired 值当作下一次快照）
                if (!_mouseSnapshotTaken)
                {
                    _mouseSnapshot = (prevMouseVisible, prevCursor);
                    _mouseSnapshotTaken = true;
                }

                bool isReentry = oldState != SceneState.Uninitialized;
                var enterArgs = new SceneEnterEventArgs(
                    oldState,
                    isReentry,
                    previousMouseVisible:  prevMouseVisible,
                    previousMouseCursor:   prevCursor,
                    desiredMouseVisible:   desiredVisible,
                    desiredMouseCursor:    desiredCursor);

                // ② Entering 阶段（子类/订阅者可在这里做额外准备；Desired 尚未应用）
                OnEntering(this, enterArgs);

                // ③ 切换状态 → StateChanged → Active
                _state = newState;
                OnSceneStateChanged(this, new SceneEventArgs(newState));

                // ④ OnEntered 内应用 Desired（让子类在 OnEntered override 里"已经能看到 Desired 应用后的效果"）
                if (desiredVisible.HasValue) _game.IsMouseVisible = desiredVisible.Value;
                if (desiredCursor != null)   Mouse.SetCursor(desiredCursor);

                // ⑤ Entered 事件
                OnEntered(this, enterArgs);
            }
            else
            {
                _state = newState;
                OnSceneStateChanged(this, new SceneEventArgs(newState));
            }
        }

        internal void DoInitialize()
        {
            if (_state != SceneState.Uninitialized) return;
            SetState(SceneState.Initializing);
            InitializeCore();
            SetState(SceneState.Active);
            initialized = true;
            // 父场景初始化完成 → 级联初始化已添加但未初始化的子场景。
            foreach (var sub in _subScenes)
            {
                if (!sub.initialized) sub.DoInitialize();
            }
            OnInitialized(this, EventArgs.Empty);
        }

        internal void DoLoadContent()
        {
            if (loaded) return;
            LoadContentCore();
            loaded = true;
            // 父场景加载完成 → 级联加载已添加但未加载的子场景。
            foreach (var sub in _subScenes)
            {
                if (!sub.loaded) sub.DoLoadContent();
            }
            OnContentLoaded(this, EventArgs.Empty);
        }

        internal void DoUnloadContent(UnloadPolicy policy)
        {
            // 先级联子场景卸载。
            foreach (var sub in _subScenes)
                sub.DoUnloadContent(policy);

            if (!loaded && policy != UnloadPolicy.DestroyImmediately) return;
            UnloadContentCore();
            loaded = false;
            OnContentUnloaded(this, EventArgs.Empty);
        }

        /// <summary>
        /// 场景的<b>存档身份</b>：用于派生骨架节点的稳定 Guid（场景根节点、引擎自动创建的主相机节点）。
        /// <para>
        /// 默认取类型全名。<b>同类多实例场景必须重写</b>为彼此不同的值，否则它们的骨架身份会相同。
        /// </para>
        /// </summary>
        public virtual string SaveIdentity => GetType().FullName ?? GetType().Name;

        /// <summary>
        /// 按「场景身份 + 键」派生骨架节点的<b>稳定 Guid</b>（跨进程一致）。
        /// <para>
        /// 场景代码为需要跨进程保持身份的骨架节点分配它，读档时才能与存档实体对齐：
        /// <code>
        /// _playerNode = new Node(SkeletonGuid("Player")) { Name = "Player" };
        /// AddNode(_playerNode);
        /// </code>
        /// 若骨架节点用默认的随机 Guid，重启进程后读档会因身份对不上而
        /// <b>另建一份游离副本</b>（表现为玩家/相机位置不恢复，而走文件的资源通道却正常）。
        /// </para>
        /// </summary>
        /// <param name="key">场景内唯一的键。</param>
        /// <returns>跨进程稳定的 Guid。</returns>
        public Guid SkeletonGuid(string key) => StoneEngine.Core.NodeGuid.From(SaveIdentity, key);

        /// <summary>
        /// 本场景是否<b>声明主相机</b>（默认 <see langword="true"/>）。
        /// <para>
        /// 为 <see langword="false"/> 时 <see cref="Initialize"/> 不会自动创建 <c>MainCameraNode</c>
        /// 并注册相机 —— 用于<b>子场景</b>：全局只有一个视口，主相机应由根场景提供。
        /// </para>
        /// <para>
        /// 为什么必须是引擎级开关：注册了 <see cref="ICameraFactory"/> 的宿主（模板游戏都注册了）
        /// 会让<b>每个</b>场景自动获得一个 <c>Tag="MainCamera"</c>、<c>Priority=999</c> 的相机。
        /// 组合场景下多个同级优先级的相机并存时，<see cref="SceneManager.FindHighestPriorityMainCamera"/>
        /// 的 <c>MaxBy(Priority)</c> 结果取决于节点遍历顺序 —— 没有确定语义。
        /// 由场景自己声明"我不参与主相机选举"，才能从根上消除这种歧义。
        /// </para>
        /// </summary>
        public virtual bool DeclaresMainCamera => true;

        /// <summary>
        /// 本场景是否为<b>编辑器编辑态场景</b>（<c>EditorScene</c>）。
        /// <para>编辑态下需要自动模拟的玩法组件（AI 追击移动、状态机自动 Tick 等）应跳过逐帧模拟，
        /// 避免用户一打开场景就出现「敌人自己走、状态机自己切」；
        /// F6 视口预览 / F5 Player / 正常运行都使用 <c>SceneAssetScene</c>，本属性为 false，模拟照常运行。</para>
        /// </summary>
        public virtual bool IsEditorScene => false;

        /// <summary>
        /// 场景初始化（由 SceneManager 调用）。基类默认：若本场景声明主相机（<see cref="DeclaresMainCamera"/>）
        /// 且游戏注册了 <see cref="ICameraFactory"/>，创建主相机节点并注册到 <see cref="SceneManager"/>。
        /// 子类重写以构建场景结构（通常在其中 CreateNode / AddNode）。
        /// </summary>
        /// <summary>初始化（<see cref="IInitializable"/> 外部面）：委托 <see cref="InitializeCore"/>。</summary>
        void IInitializable.Initialize() => InitializeCore();

        /// <summary>初始化（内部驱动面）：委托 <see cref="InitializeCore"/>。</summary>
        void IInitializableDriver.Initialize() => InitializeCore();

        /// <summary>
        /// 子类覆写：构建场景结构（通常在其中 CreateNode / AddNode）。基类默认按需创建主相机节点。
        /// <para>★ 2026-12-02：驱动面 <c>Initialize()</c> 改为显式接口实现 ⇒ 外部 <c>scene.Initialize()</c> 编译失败。</para>
        /// </summary>
        protected virtual void InitializeCore()
        {
            if (!DeclaresMainCamera) return;

            var cameraFactory = Game.Services.GetService(typeof(ICameraFactory)) as ICameraFactory;
            if (cameraFactory != null)
            {
                // 主相机节点由引擎创建，同样使用稳定 Guid，保证重启进程后读档能对齐
                // （否则相机的 Position/Zoom 会随"游离副本"一起丢失）。
                var mainCameraNode = Nodes.CreateNode("MainCameraNode", SkeletonGuid("MainCameraNode"));
                var mainCamera = (Component)cameraFactory.CreateCamera();
                mainCameraNode.Components.Add(mainCamera);
                if (mainCamera is ICamera2D camera)
                {
                    camera.Tag = "MainCamera";
                    camera.Priority = 999;
                    // 相机默认以视口中心为原点（Camera2D 内部按 Bounds/2 自动居中），随窗口尺寸变化自适应，无需手动设置 Origin。
                    Game.Scenes.RegisterCamera(camera);
                }
            }
        }

        /// <summary>加载场景内容（GPU 资源）。子类重写。</summary>
        /// <summary>加载内容（<see cref="IUsableContent"/> 外部面）。</summary>
        void IUsableContent.LoadContent() => LoadContentCore();

        /// <summary>加载内容（内部驱动面）。</summary>
        void IUsableContentDriver.LoadContent() => LoadContentCore();

        /// <summary>子类覆写：加载场景级 GPU 资源。默认空实现。</summary>
        protected virtual void LoadContentCore() { }

        /// <summary>卸载场景内容。子类重写释放资源。</summary>
        /// <summary>卸载内容（<see cref="IUsableContent"/> 外部面）。</summary>
        void IUsableContent.UnloadContent() => UnloadContentCore();

        /// <summary>卸载内容（内部驱动面）。</summary>
        void IUsableContentDriver.UnloadContent() => UnloadContentCore();

        /// <summary>子类覆写：卸载场景级 GPU 资源。默认空实现。</summary>
        protected virtual void UnloadContentCore() { }

        /// <summary>
        /// 场景逐帧更新：先更新节点 Transform 世界矩阵 → 驱动 <see cref="Nodes"/> 更新 →
        /// （仅当本场景 Active 时）递归驱动全部 Active 子场景的 Update。
        /// 注：节点树总体时间缩放与场景一致，此处不重复计算；子场景各自独立应用自己的 TimeScale。
        /// </summary>
        /// <param name="gameTime">当前帧游戏时间。</param>
        protected internal virtual void Update(GameTime gameTime)
        {
            //不需要在此处计算时间缩放，因为NodeTree总体时间缩放应该与场景一致。
            //且游戏循环内时间缩放是按层级线性相乘的，而NodeTree内部的节点可以有自己的时间缩放。
            UpdateNodeTransforms(Nodes.Root, Matrix.Identity);
            if (Nodes != null) Nodes.Update(gameTime, CurrentUpdateTimeScale);

            // 递归驱动 Active 子场景。
            if (IsActive && _subScenes.Count > 0)
            {
                int count = _subScenes.Count;
                for (int i = 0; i < count; i++)
                {
                    var sub = _subScenes[i];
                    if (sub != null && sub.IsActive)
                    {
                        // 子场景各自应用自己的 TimeScale（沿用父场景已缩放的 GameTime 作为输入），
                        // 并把「祖先场景累计因子 × 子场景 TimeScale」作为其 NodeTree 的场景基因子。
                        sub.CurrentUpdateTimeScale = CurrentUpdateTimeScale * sub.TimeScale;
                        sub.Update(ScaleElapsedTime(gameTime, sub.TimeScale));
                    }
                }
            }
        }

        /// <summary>
        /// 场景固定步长更新：驱动节点树中所有 <see cref="IFixedUpdateable"/> 组件 →
        /// （仅当本场景 Active 时）递归驱动全部 Active 子场景的 FixedUpdate。
        /// </summary>
        /// <param name="gameTime">固定步长游戏时间。</param>
        protected internal virtual void FixedUpdate(GameTime gameTime)
        {
            if (Nodes != null) Nodes.FixedUpdate(gameTime, CurrentUpdateTimeScale);

            if (IsActive && _subScenes.Count > 0)
            {
                int count = _subScenes.Count;
                for (int i = 0; i < count; i++)
                {
                    var sub = _subScenes[i];
                    if (sub != null && sub.IsActive)
                    {
                        sub.CurrentUpdateTimeScale = CurrentUpdateTimeScale * sub.TimeScale;
                        sub.FixedUpdate(ScaleElapsedTime(gameTime, sub.TimeScale));
                    }
                }
            }
        }

        private static GameTime ScaleElapsedTime(GameTime gameTime, float timeScale)
        {
            if (timeScale == 1.0f) return gameTime;
            return new GameTime(gameTime.TotalGameTime,
                TimeSpan.FromTicks((long)(gameTime.ElapsedGameTime.Ticks * timeScale)));
        }

        /// <summary>获取场景主相机（Tag 为 "MainCamera" 的 <see cref="ICamera2D"/> 组件）；仅在本场景内查找，不递归子场景。</summary>
        /// <returns>主相机；未找到返回 null。</returns>
        public ICamera2D GetMainCamera()
        {
            var nodes = Nodes.GetNodes();
            var mainCamera = nodes
            .SelectMany(node => node.Components)
            .OfType<ICamera2D>()
            .FirstOrDefault(cam => cam.Tag.Equals("MainCamera"));
            return mainCamera;
        }

        /// <summary>冻结场景：设置状态为 Frozen 并递归冻结全部子场景（暂停更新；常用于暂停菜单）。</summary>
        public void Freeze()
        {
            freeze = true;
            SetState(SceneState.Frozen);
            foreach (var sub in _subScenes)
                sub.Freeze();
        }

        /// <summary>解冻场景：恢复 Active 并递归解冻全部子场景。</summary>
        public void Unfreeze()
        {
            freeze = false;
            SetState(SceneState.Active);
            foreach (var sub in _subScenes)
                sub.Unfreeze();
        }

        /// <summary>
        /// 置为等待状态（Push 压栈导致的被动冻结，暂停更新；
        /// 与 <see cref="Freeze"/> 区分：Frozen 是主动暂停（如暂停菜单），Wait 是被压栈等待栈顶弹出）。
        /// 会递归传播到全部子场景。
        /// </summary>
        public void SetWait()
        {
            freeze = true;
            SetState(SceneState.Wait);
            foreach (var sub in _subScenes)
                sub.SetWait();
        }

        /// <summary>释放场景：先级联 Dispose 全部子场景（倒序）→ 销毁自身节点树并退出。</summary>
        /// <remarks>★ 2026-12-03：改为显式接口实现（内部驱动面），外部改为 <c>SceneManager.RemoveScene(...)</c>。</remarks>
        void IEngineDisposable.Dispose()
        {
            for (int i = _subScenes.Count - 1; i >= 0; i--)
            {
                var sub = _subScenes[i];
                sub._parentScene = null;
                ((IEngineDisposable)sub).Dispose();
            }
            _subScenes.Clear();
            _parentScene = null;

            ((IEngineDisposable)Nodes).Dispose();
            Exit();
        }

        /// <summary>在场景节点树中创建节点。</summary>
        /// <param name="name">节点名称。</param>
        /// <returns>新节点。</returns>
        public Node CreateNode(string name) => Nodes.CreateNode(name);

        /// <summary>在场景节点树中创建节点并指定 Id。</summary>
        /// <param name="name">节点名称。</param>
        /// <param name="id">节点 Id。</param>
        /// <returns>新节点。</returns>
        public Node CreateNode(string name, long id) => Nodes.CreateNode(name, id);

        /// <summary>把节点添加到场景根节点。</summary>
        /// <param name="node">要添加的节点。</param>
        public void AddNode(Node node) => Nodes.Root.AddChild(node);

        /// <summary>从场景根节点移除节点。</summary>
        /// <param name="node">要移除的节点。</param>
        public void RemoveNode(Node node) => Nodes.Root.RemoveChild(node);

        /// <summary>按路径从场景根节点移除节点。</summary>
        /// <param name="path">节点路径。</param>
        public void RemoveNode(string path) => Nodes.Root.RemoveChild(path);

        protected virtual void OnInitialized(object sender, EventArgs e)
        {
            Initialized?.Invoke(sender, e);
        }

        protected virtual void OnContentLoaded(object sender, EventArgs e)
        {
            ContentLoaded?.Invoke(sender, e);
        }

        protected virtual void OnContentUnloaded(object sender, EventArgs e)
        {
            ContentUnloaded?.Invoke(sender, e);
        }

        protected virtual void OnEntering(object sender, SceneEnterEventArgs e)
        {
            Entering?.Invoke(sender, e);
        }

        protected virtual void OnEntered(object sender, SceneEnterEventArgs e)
        {
            Entered?.Invoke(sender, e);
        }

        protected virtual void OnExiting(object sender, SceneUnloadEventArgs e)
        {
            Exiting?.Invoke(sender, e);
        }

        protected virtual void OnExited(object sender, SceneUnloadEventArgs e)
        {
            Exited?.Invoke(sender, e);
        }

        protected virtual void OnReseted(object sender, EventArgs e)
        {
            Reseted?.Invoke(sender, e);
        }

        protected virtual void OnSceneStateChanged(object sender, SceneEventArgs e)
        {
            StateChanged?.Invoke(sender, e);
            if (e.State == SceneState.Active)
            {
                OnActive(sender, e);
            }
            else
            {
                OnInactive(sender, e);
            }
        }

        protected virtual void OnActive(object sender, SceneEventArgs e)
        {
            Active?.Invoke(sender, e);
        }

        protected virtual void OnInactive(object sender, SceneEventArgs e)
        {
            Inactive?.Invoke(sender, e);
        }

        protected virtual void OnSubSceneAdded(object sender, SceneManagerEventArgs e)
        {
            SubSceneAdded?.Invoke(sender, e);
        }

        protected virtual void OnSubSceneRemoved(object sender, SceneManagerEventArgs e)
        {
            SubSceneRemoved?.Invoke(sender, e);
        }

        private void UnregisterAllCameras()
        {
            foreach (var node in Nodes.GetNodes())
            {
                foreach (var comp in node.Components.OfType<ICamera2D>())
                {
                    Game.Scenes.UnregisterCamera(comp);
                }
            }
        }

        private void UpdateNodeTransforms(Node node, Matrix parentWorld)
        {
            if (node == null) return;
            var transform = node.GetComponent<Transform>();
            if (transform != null)
            {
                transform.UpdateWorldMatrix(ref parentWorld);
                parentWorld = transform.GetWorldMatrix();
            }
            foreach (var child in node.Children)
            {
                UpdateNodeTransforms(child, parentWorld);
            }
        }

        /// <summary>通知 Game.Components 中全部 IMarkableInvalidate 刷新缓存（等价 NodeTree.Children_Added 里的处理）。</summary>
        private void NotifyMarkableInvalidates()
        {
            foreach (IMarkableInvalidate markInvComp in Game?.Components.OfType<IMarkableInvalidate>() ?? Enumerable.Empty<IMarkableInvalidate>())
            {
                markInvComp.Invalidate();
            }
        }
    }

    /// <summary>场景状态变化事件参数，携带目标状态。</summary>
    public class SceneEventArgs : EventArgs
    {
        /// <summary>切换后的场景状态。</summary>
        public SceneState State { get; }

        /// <summary>构造事件参数。</summary>
        /// <param name="newState">目标状态。</param>
        public SceneEventArgs(SceneState newState)
        {
            State = newState;
        }
    }

    /// <summary>场景进入事件参数，携带进入前的旧状态、是否重入，以及鼠标可见性/光标形状的「进入前快照」与「本场景声明的期望值」。
    /// （快照由 Scene 基类在 <see cref="Scene.OnEntering"/> 中保存，期望值由 <see cref="Scene.DesiredMouseVisible"/> / <see cref="Scene.DesiredMouseCursor"/> 提供，
    ///  退出时基类会把鼠标状态严格还原到快照，杜绝"进过子场景后主场景鼠标依然隐藏/形状错位"。）</summary>
    public class SceneEnterEventArgs : EventArgs
    {
        /// <summary>进入前的场景状态。</summary>
        public SceneState OldState { get; }

        /// <summary>是否为重入：true 表示场景之前已初始化过（如 KeepInMemory 后被再次激活），
        /// false 表示首次进入（从 Uninitialized → Active）。</summary>
        public bool IsReentry { get; }

        /// <summary>进入前的鼠标可见性（快照）——退出时将还原到此值。</summary>
        public bool PreviousMouseVisible { get; }

        /// <summary>进入前的光标形状（快照）——退出时将还原到此形状。</summary>
        public MouseCursor PreviousMouseCursor { get; }

        /// <summary>本场景声明的进入后期望鼠标可见性；null = 不干涉。</summary>
        public bool? DesiredMouseVisible { get; }

        /// <summary>本场景声明的进入后期望光标形状；null = 不干涉（MouseCursor 为引用类型，null 即未指定）。</summary>
        public MouseCursor DesiredMouseCursor { get; }

        /// <summary>构造事件参数。</summary>
        /// <param name="oldState">进入前的状态。</param>
        /// <param name="isReentry">是否为重入（非首次进入）。</param>
        /// <param name="previousMouseVisible">进入前的鼠标可见性快照。</param>
        /// <param name="previousMouseCursor">进入前的光标形状快照。</param>
        /// <param name="desiredMouseVisible">本场景期望的鼠标可见性。</param>
        /// <param name="desiredMouseCursor">本场景期望的光标形状（null 表示不干涉）。</param>
        public SceneEnterEventArgs(
            SceneState oldState,
            bool isReentry,
            bool previousMouseVisible,
            MouseCursor previousMouseCursor,
            bool? desiredMouseVisible,
            MouseCursor desiredMouseCursor)
        {
            OldState = oldState;
            IsReentry = isReentry;
            PreviousMouseVisible = previousMouseVisible;
            PreviousMouseCursor = previousMouseCursor;
            DesiredMouseVisible = desiredMouseVisible;
            DesiredMouseCursor = desiredMouseCursor;
        }
    }

    /// <summary>场景退出事件参数，携带卸载策略，以及本次退出时还原到的鼠标可见性 + 光标形状。</summary>
    public class SceneUnloadEventArgs : EventArgs
    {
        /// <summary>退出策略。</summary>
        public UnloadPolicy Policy { get; }

        /// <summary>是否正在卸载内容（策略非 KeepInMemory）。</summary>
        public bool IsUnloadingContent => Policy != UnloadPolicy.KeepInMemory;

        /// <summary>是否立即销毁。</summary>
        public bool IsDestroying => Policy == UnloadPolicy.DestroyImmediately;

        /// <summary>退出时已还原到的鼠标可见性（即进入前的 <see cref="SceneEnterEventArgs.PreviousMouseVisible"/>）。</summary>
        public bool RestoredMouseVisible { get; }

        /// <summary>退出时已还原到的光标形状（即进入前的 <see cref="SceneEnterEventArgs.PreviousMouseCursor"/>）。</summary>
        public MouseCursor RestoredMouseCursor { get; }

        /// <summary>构造事件参数（不包含鼠标还原信息；用于未发生进入/快照的早期退出场景）。</summary>
        /// <param name="policy">退出策略。</param>
        public SceneUnloadEventArgs(UnloadPolicy policy)
            : this(policy, false, MouseCursor.Arrow)
        {
        }

        /// <summary>构造事件参数（携带鼠标还原信息）。</summary>
        /// <param name="policy">退出策略。</param>
        /// <param name="restoredMouseVisible">退出时还原的鼠标可见性。</param>
        /// <param name="restoredMouseCursor">退出时还原的光标形状。</param>
        public SceneUnloadEventArgs(UnloadPolicy policy, bool restoredMouseVisible, MouseCursor restoredMouseCursor)
        {
            Policy = policy;
            RestoredMouseVisible = restoredMouseVisible;
            RestoredMouseCursor = restoredMouseCursor;
        }
    }
}
