using StoneEngine.Core;
using StoneEngine.Core.Pooling;
using StoneEngine.Nodes;
using System;

namespace StoneEngine.Components
{
    /// <summary>
    /// 声明组件 A 依赖同节点上已存在组件 B。
    /// 当 Node.AddComponent&lt;A&gt;() 被调用时若 B 不存在，框架会在控制台输出警告提示正确的挂载顺序。
    /// 例：[DependsOn(typeof(Sprite))] 放在 Animator 上，表明 Animator 需要同节点的 Sprite 才能输出动画帧。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
    public sealed class DependsOnAttribute : Attribute
    {
        public Type DependencyType { get; }
        public bool IsSoftDependency { get; }

        /// <param name="dependencyType">依赖的组件类型（会检查同节点的 GetComponent 是否返回非 null）</param>
        /// <param name="isSoftDependency">true=仅输出警告不中断；false=硬依赖，缺失时抛异常（保留位，当前框架表现为 warning）</param>
        public DependsOnAttribute(Type dependencyType, bool isSoftDependency = false)
        {
            DependencyType = dependencyType ?? throw new ArgumentNullException(nameof(dependencyType));
            IsSoftDependency = isSoftDependency;
        }
    }

    /// <summary>
    /// 引擎内通用组件的抽象基类，需要子类集成并实现功能。
    /// 实现 <see cref="IPoolable"/>：当组件挂载的节点被对象池复用，组件也会跟着被重置、二次初始化。
    /// </summary>
    public abstract class Component : IComponent, IInitializable, IInitializableDriver, IUsableContent, IUsableContentDriver, IEngineDisposable, IPoolable
    {
        protected Node mountNode;

        private bool _enabled;

        /// <summary>
        /// Enabled 是否被显式赋值过（场景构建/存档回填/脚本调用）。
        /// 2026-12-22：与 Node 同一根因修复 —— InitializeCore 的默认启用只能作用于「未显式设置」的组件；
        /// 否则 SceneBuilder 写入的 Enabled=false 会在组件挂入场景树时被 InitializeCore 无条件改回 true
        /// （用户实测：光源组件未勾选「启用」，运行时被强制打开）。
        /// </summary>
        private bool _enabledExplicitlySet;

        /// <summary>true 表示 Initialize() 已被框架至少调用过一次；子类 LazyEnsureInitialized 用此避免重复初始化。</summary>
        internal bool HasInitializeBeenCalled { get; private set; }

        /// <summary>true 表示 LoadContent() 已被框架至少调用过一次。</summary>
        internal bool HasLoadContentBeenCalled { get; private set; }

        /// <summary>true 表示 OnEnteredSceneOwner() 已被框架分发过（节点进入场景时）。池化复用 Reset 时清掉，使重挂载时重新分发到外部系统。</summary>
        internal bool SceneOwnerNotificationSent { get; set; }

        /// <summary>对象池使用状态：true 表示组件当前正在被业务使用；false 表示当前处于对象池空闲中。</summary>
        public bool IsInUse { get; set; }

        /// <summary>由 Node.Components_Added 在框架显式调用 Initialize 后打标记，避免 LazyEnsureInitialized 里重复执行。</summary>
        internal void MarkInitializeExplicitlyCalled() => HasInitializeBeenCalled = true;

        /// <summary>由 Node.Components_Added 在框架显式调用 LoadContent 后打标记。</summary>
        internal void MarkLoadContentExplicitlyCalled() => HasLoadContentBeenCalled = true;

        /// <summary>
        /// 对象池复用路径：当挂载的节点被从池中取出并重新进入场景时，需要把「显式初始化」标记清掉，
        /// 让 Components_Added / LazyEnsureInitialized 在二次进入时再次执行完整流程。
        /// </summary>
        internal void ResetInitializationMarkersForPooling()
        {
            HasInitializeBeenCalled = false;
            HasLoadContentBeenCalled = false;
            SceneOwnerNotificationSent = false;
        }

        /// <summary>
        /// 获取组件的类型名称
        /// </summary>
        public string ClassName 
        { 
            get 
            { 
                return GetType().Name; 
            } 
        }

        /// <summary>
        /// 获取或修改组件的名称
        /// </summary>
        [SceneProperty(Category = "Component", Label = "组件别名")]
        public virtual string Name { get; set; }

        /// <summary>
        /// 用户自定义字符串标记 —— 组件的<b>语义化标记</b>（区别于 <see cref="Name"/> 这种引擎内部标识）。
        /// <para>
        /// ★ 取代了「默认组件名称」在编辑器/场景资产中的暴露：带 <see cref="ScenePropertyAttribute"/>，
        /// 可在检查器编辑、随场景文件落盘；而 <see cref="Name"/> 只作为引擎内部标识，不再进场景资产。
        /// </para>
        /// </summary>
        [SceneProperty(Category = "Component", Label = "用户标签")]
        public string UserTag { get; set; } = string.Empty;

        /// <summary>
        /// 获取或修改组件的标签属性，在标签为null值时不可用
        /// </summary>
        public object Tag { get; set; }

        /// <summary>
        /// 获取或修改一个值，该值表示组件是否已启用。当值为true时，执行OnEnable方法回调，反之执行OnDisable方法回调。
        /// 访问 getter 时会触发一次 <see cref="LazyEnsureInitialized"/>：若初始化回调因时序被跳过会被补执行。
        /// </summary>
        [SceneProperty(Category = "Component", Label = "启用")]
        public bool Enabled
        {
            get 
            { 
                LazyEnsureInitialized();
                return _enabled; 
            }
            set
            {
                LazyEnsureInitialized();
                _enabledExplicitlySet = true;
                if (_enabled == value) return;
                _enabled = value;
                if (_enabled)
                {
                    OnEnable();
                }
                else
                {
                    OnDisable();
                }
                OnEnabledChanged(this, EventArgs.Empty);
            }
        }

        /// <summary>组件当前挂载的节点；未挂载时为 null。</summary>
        public Node MountNode 
        { 
            get 
            { 
                return mountNode; 
            } 
        }

        /// <summary>
        /// 当组件的Enabled属性值被修改后触发的事件
        /// </summary>
        public event EventHandler<EventArgs> EnabledChanged;

        /// <summary>
        /// 当组件被释放后触发的事件
        /// </summary>
        public event EventHandler<EventArgs> Disposed;

        public Component()
        {
            Name = ClassName;
        }

        /// <summary>
        /// 懒初始化兜底：若组件 Initialize() 因任何原因（如 Node 未挂载到 SceneTree 导致 Components_Added 没触发）未执行，
        /// 访问 Enabled 或 Update 入口处会自动补执行 Initialize + LoadContent，避免 Enabled=false 导致 Update 永久被跳过。
        /// </summary>
        protected void LazyEnsureInitialized()
        {
            if (mountNode == null) return;   // Mount 还没发生，没法初始化（依赖 mountNode.OwnerScene 等）
            // 节点尚未进入场景（OwnerScene == null）：交给 Node 的延迟初始化队列在场景就绪时统一初始化，
            // 避免「先 AddComponent 再挂场景」时因场景未就绪而报错。
            if (mountNode.OwnerScene == null) return;
            if (!HasInitializeBeenCalled)
            {
                HasInitializeBeenCalled = true;
                try
                {
                    InitializeCore();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[Component.LazyEnsureInitialized] {ClassName}.Initialize() 补执行失败：{ex.Message}");
                }
            }
            if (!HasLoadContentBeenCalled && this is IUsableContent)
            {
                HasLoadContentBeenCalled = true;
                try
                {
                    LoadContentCore();
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[Component.LazyEnsureInitialized] {ClassName}.LoadContent() 补执行失败：{ex.Message}");
                }
            }
        }

        /// <summary>
        /// 初始化（<see cref="IInitializable"/> 外部面）：委托 <see cref="InitializeCore"/>。
        /// <para>★ 2026-12-02：显式接口实现 ⇒ 方法不再出现在类型上，外部 <c>component.Initialize()</c> 编译失败。</para>
        /// </summary>
        void IInitializable.Initialize() => InitializeCore();

        /// <summary>初始化（<see cref="IInitializableDriver"/> 内部面）：委托 <see cref="InitializeCore"/>。</summary>
        void IInitializableDriver.Initialize()
        {
            // 运行期守卫：脚本主动回调上来时记录上报（观测层，不阻断）
            StoneEngine.Core.ScriptBoundaryGuard.CheckEntry(
                "StoneEngine.Components.Component.Initialize",
                StoneEngine.Core.EngineBottomCategory.UpdateLoop,
                "初始化入口，只能由节点/场景挂载链调用。脚本请改用 Script.OnCreate。");
            InitializeCore();
        }

        /// <summary>
        /// 子类覆写：实现初始化逻辑。默认置 <see cref="HasInitializeBeenCalled"/> 并启用组件。
        /// <para><b>这是子类写初始化逻辑的唯一入口</b>；驱动面 <c>Initialize</c> 本身对外不可见。</para>
        /// </summary>
        protected virtual void InitializeCore()
        {
            HasInitializeBeenCalled = true;
            // 显式 Enabled=false（场景文档回填 / 脚本设置）不得被初始化默认值覆盖。
            if (!_enabledExplicitlySet) Enabled = true;
        }

        /// <summary>加载内容（<see cref="IUsableContent"/> 外部面）：委托 <see cref="LoadContentCore"/>。</summary>
        void IUsableContent.LoadContent() => LoadContentCore();

        /// <summary>卸载内容（<see cref="IUsableContent"/> 外部面）：委托 <see cref="UnloadContentCore"/>。</summary>
        void IUsableContent.UnloadContent() => UnloadContentCore();

        /// <summary>加载内容（内部驱动面）：委托 <see cref="LoadContentCore"/>。</summary>
        void IUsableContentDriver.LoadContent()
        {
            StoneEngine.Core.ScriptBoundaryGuard.CheckEntry(
                "StoneEngine.Components.Component.LoadContent",
                StoneEngine.Core.EngineBottomCategory.UpdateLoop,
                "内容加载入口，只能由节点/场景挂载链调用。请勿手动重跑（会重复创建 GPU 资源）。");
            LoadContentCore();
        }

        /// <summary>卸载内容（内部驱动面）：委托 <see cref="UnloadContentCore"/>。</summary>
        void IUsableContentDriver.UnloadContent() => UnloadContentCore();

        /// <summary>
        /// 子类覆写：加载 GPU 内容（纹理/RT/Effect 等）。默认只置标记。
        /// <para><b>这是子类写内容加载逻辑的唯一入口</b>；驱动面 <c>LoadContent</c> 对外不可见。</para>
        /// </summary>
        protected virtual void LoadContentCore()
        {
            HasLoadContentBeenCalled = true;
        }

        /// <summary>子类覆写：卸载 GPU 内容、释放引用。默认空实现。</summary>
        protected virtual void UnloadContentCore()
        {
        }

        /// <summary>
        /// 释放组件（内部驱动面）：委托 <see cref="Disposing"/>。
        /// <para>★ 2026-12-03：改为显式接口实现 ⇒ 外部 <c>component.Dispose()</c> 编译失败。
        /// 用户移除组件的正确入口是 <c>Node.RemoveComponent(...)</c> / <c>node.RemoveComponent&lt;T&gt;()</c>。</para>
        /// </summary>
        void IEngineDisposable.Dispose()
        {
            StoneEngine.Core.ScriptBoundaryGuard.CheckEntry(
                "StoneEngine.Components.Component.Dispose",
                StoneEngine.Core.EngineBottomCategory.Driver,
                "组件释放入口，只能由节点移除链/对象池调用。请改用 Node.RemoveComponent 控制生命周期。");
            Disposing(true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// 把组件挂载到节点（传 null 卸载）。仅允许挂载一次；重复挂载抛 <see cref="InvalidOperationException"/>。
        /// </summary>
        /// <param name="node">目标节点；null 表示卸载。</param>
        public virtual void Mount(Node node)
        {
            if(mountNode != null)
            {
                throw new InvalidOperationException($"Component '{ClassName}' has been mounted on node '{mountNode.Name}', and it is not possible to modify the mounted component.");
            }
            mountNode = node;
        }

        protected virtual void Disposing(bool isDisposing)
        {
            OnDisposed(this, EventArgs.Empty);
        }

        protected internal virtual void OnEnable() 
        {
        
        }

        protected internal virtual void OnDisable() 
        {
        
        }

        protected internal virtual void OnEnabledChanged(object sender, EventArgs e)
        {
            EnabledChanged?.Invoke(sender, e);
        } 

        protected internal virtual void OnDisposed(object sender, EventArgs e)
        {
            Disposed?.Invoke(sender, e);
        }

        /// <summary>
        /// 当 MountNode 的 OwnerScene 从 null 变成可用、或 Node 被挂到已进入 Scene 的父节点下时触发。
        /// 子类可覆写此方法重新尝试注册到外部系统（如 PhysicsWorld、RenderRegistry、AnimationController）。
        /// 与 Mount()/Initialize() 不同，本方法会在"OwnerScene 可用后"之后到"首帧 Update 之前"被调用，
        /// 且不依赖 Components_Added 的触发时机，彻底解决时序问题。
        /// </summary>
        protected internal virtual void OnEnteredSceneOwner()
        {
        }

        // =====================================================
        // 对象池支持（IPoolable）
        // =====================================================

        /// <summary>
        /// 组件所在节点从对象池取出时由框架调用。默认空实现；
        /// 子类可在此重放运行时依赖（如清空缓存、重设动画控制器当前进度等）。
        /// </summary>
        public virtual void OnRentedFromPool()
        {
        }

        /// <summary>
        /// 组件归还对象池时由框架调用。默认空实现；
        /// 子类可在此清理事件订阅、引用，避免内存泄漏。
        /// </summary>
        public virtual void OnReturnedToPool()
        {

        }
    }

    /// <summary>
    /// 表示组件具有唯一属性的特性。
    /// 当指定 <see cref="TargetNodeType"/> 时，特性约束只在挂载到该类型节点时生效；
    /// 不指定则对所有节点生效。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class UniqueComponentAttribute : Attribute 
    {
        /// <summary>
        /// 指定特性生效的目标节点类型。
        /// null 表示对所有节点生效；指定后只有挂载到该类型（或其子类）节点时才生效。
        /// </summary>
        public Type? TargetNodeType { get; set; }
    }

    /// <summary>
    /// 表示组件具有不可被移除属性的特性。
    /// 当指定 <see cref="TargetNodeType"/> 时，特性约束只在挂载到该类型节点时生效；
    /// 不指定则对所有节点生效。
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class RequiredComponentAttribute : Attribute 
    {
        /// <summary>
        /// 指定特性生效的目标节点类型。
        /// null 表示对所有节点生效；指定后只有挂载到该类型（或其子类）节点时才生效。
        /// </summary>
        public Type? TargetNodeType { get; set; }
    }
}
