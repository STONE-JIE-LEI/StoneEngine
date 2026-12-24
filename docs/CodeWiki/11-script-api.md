# 脚本 API 参考

> 本文件由 `tools/ScriptApiDocGen` 生成/维护。带 `<!-- generated:* -->` 标记的段落
> 每次运行都会被整段替换，**不要在标记内手写内容**。

> 生成命令：`dotnet run --project tools/ScriptApiDocGen -- --init`


## 概述

脚本支持**按已接入模块直连引擎真实类型**：可直接 `using` 当前工程
`EnabledModules` 启用的引擎程序集（`Node` / `Scene` / `Component` / `Transform` 始终可用；
`RigidBody2D` 等需要对应模块已启用）。未启用模块不会进入脚本工程/运行时 Roslyn 引用集，
会得到编译期 CS0234/CS0246——这是 csproj 的 ProjectReference 配置，不是沙箱或运行时拦截。
模块配置见 [21-engine-module-config.md](21-engine-module-config.md)。
旧的简称 `SE` 门面已移除；全局脚本环境通过 `ScriptEnvironment` 访问。

**2026-12-01 架构调整 —— 编译期不再做任何代码检查**：沙箱扫描器（`DangerousApiScanner`）、
类型/命名空间黑名单、`[EngineBottom]` 编译期拦截全部移除。脚本与普通 C# 代码等价：
IO、反射、线程、网络、`unsafe` 全部可用。

底层访问限制改由 **C# 语言可见性**承担（不是靠标注正确，而是根本看不见）：

| 想做的事 | 正确做法 | 为什么不能用旧写法 |
|---|---|---|
| 自定义组件参与逐帧/固定步长更新 | 实现 `StoneEngine.Core.IUpdatable` / `IFixedUpdatable`（public） | `IUpdatableDriver` / `IFixedUpdateDriver` 是 `internal`，脚本编译期 CS0122 |
| 用属性名与引擎类型同名（`Node`/`Scene`/`Game`/`Transform`） | **禁止**。属性会遮蔽类型名，让 `Node.AddComponent<T>()` 这类静态调用失效 | 统一用 `BoundNode` / `BoundTransform` / `GameHost` / `CurrentScene` |
| 驱动 GUI 控件（Update/Draw） | **不允许**。控件由 Desktop 的输入派发与绘制链驱动 | `Control.Update/Draw` 已改 `internal`（CS1061）、`IControl` 不再声明它们；子类写逻辑请覆写 `protected UpdateCore/DrawCore` |
| 销毁节点/组件/场景 | **不允许**。销毁只能由移除链触发 | `Dispose()` 已从 `IDisposable` 改为内部 `IEngineDisposable`（CS1061/CS0122）；请用 `Scene.Nodes.Remove(node)` / `node.RemoveComponent(comp)` / `SceneManager.RemoveScene(scene)` |
| 手动初始化节点/场景或组件 | **不允许**。`Initialize` 由挂载链驱动 | `Component` / `Node` / `Scene` 的 `Initialize` 均为显式接口实现（CS1061）；`IInitializableDriver` 是 internal（CS0246）。子类要写初始化逻辑请覆写 `protected void InitializeCore()` |
| 手动推进某个节点/场景一帧 | **不允许**。节点/场景的更新由引擎驱动链负责 | `Node.Update` 已显式实现（方法不可见，CS1061）；`Scene.Update` 是 `protected internal`（外部 CS0122）；想写逻辑请用 `Script.OnUpdate` / `OnFixedUpdate` |
| 调整组件的开关与顺序 | 实现 `IUpdatableSettings` / `IFixedUpdateableSettings` | 同上 |
| 增删查场景节点 | `scene.GetNodes()/FindNode(path)/CreateNode(name)`、`Node.Find/Create/All/ForEach` | `Scene.Nodes` 是 `internal` |
| 增删查组件 | `node.GetComponent<T>()/GetComponents<T>()/HasComponent<T>()/AddComponent/RemoveComponent` | `Node.Components` 是 `internal` |
| 拿子节点 | `node.GetChildren()/ChildCount/GetChildAt(i)` | `Node.Children` 是 `internal` |
| 读瓦片图层/瓦片集 | `map.GetLayers()/LayerCount/GetLayer(i)/GetTilesets()/TilesetCount/GetTilesetAt(i)` | `TileMap.Layers`/`Tilesets` 是 `internal` |

`[EngineBottom]` 标注仍保留，但只作为「这是引擎内部驱动入口」的**文档标记**；
运行期 `ScriptBoundaryGuard` 会记录「脚本主动回调到底层入口」的诊断日志，**不阻断**。


## ① 引擎直连 API 速查（推荐写法）

<!-- generated:begin:DirectApi -->
| 成员 | 签名 | 说明 |
|------|------|------|
| `ChildCount` | `public int ChildCount { get; }` |  |
| `ComponentCount` | `public int ComponentCount { get; }` |  |
| `Enabled` | `public bool Enabled { get; set; }` |  |
| `Guid` | `public Guid Guid { get; }` |  |
| `Id` | `public long Id { get; set; }` |  |
| `IsInUse` | `public bool IsInUse { get; set; }` |  |
| `IsNodeDisposed` | `public bool IsNodeDisposed { get; }` |  |
| `IsReadOnly` | `public bool IsReadOnly { get; }` |  |
| `Name` | `public string Name { get; set; }` |  |
| `OwnerScene` | `public StoneEngine.Scene OwnerScene { get; }` |  |
| `Parent` | `public StoneEngine.Nodes.Node Parent { get; set; }` |  |
| `PoolRentCount` | `public int PoolRentCount { get; }` |  |
| `Tag` | `public object Tag { get; set; }` |  |
| `TimeScale` | `public float TimeScale { get; set; }` |  |
| `TimeScaleMode` | `public TimeScaleMode TimeScaleMode { get; set; }` |  |
| `Transform` | `public StoneEngine.Components.Transform Transform { get; }` |  |
| `UpdateOrder` | `public int UpdateOrder { get; set; }` |  |
| `AddChild` | `public void AddChild(StoneEngine.Nodes.Node child)` |  |
| `AddChild` | `public void AddChild(string path, StoneEngine.Nodes.Node child)` |  |
| `AddComponent` | `public void AddComponent(StoneEngine.Components.IComponent component)` |  |
| `AddComponent` | `public T AddComponent<T>() where T : StoneEngine.Components.IComponent, new()` |  |
| `All` | `public static IReadOnlyList<StoneEngine.Nodes.Node> All(StoneEngine.Scene scene)` |  |
| `As` | `public TNode As<TNode>() where TNode : StoneEngine.Nodes.Node` |  |
| `Attach` | `public static void Attach(StoneEngine.Scene scene, StoneEngine.Nodes.Node node)` |  |
| `ClearComponents` | `public void ClearComponents()` |  |
| `ContainsChild` | `public bool ContainsChild(StoneEngine.Nodes.Node node)` |  |
| `Count` | `public static int Count(StoneEngine.Scene scene)` |  |
| `Create` | `public static StoneEngine.Nodes.Node Create(StoneEngine.Scene scene, string name)` |  |
| `Find` | `public static StoneEngine.Nodes.Node Find(StoneEngine.Scene scene, string path)` |  |
| `FindByGuid` | `public static StoneEngine.Nodes.Node FindByGuid(StoneEngine.Scene scene, Guid guid)` |  |
| `FindById` | `public static StoneEngine.Nodes.Node FindById(StoneEngine.Scene scene, long id)` |  |
| `FindByName` | `public static StoneEngine.Nodes.Node FindByName(StoneEngine.Scene scene, string name)` |  |
| `FindChild` | `public StoneEngine.Nodes.Node FindChild(string path)` |  |
| `FireEvent` | `public void FireEvent<T>(T e) where T : StoneEngine.Events.IEvent` |  |
| `ForEach` | `public static void ForEach(StoneEngine.Scene scene, Action<StoneEngine.Nodes.Node> visitor)` |  |
| `GetChildAt` | `public StoneEngine.Nodes.Node GetChildAt(int index)` |  |
| `GetChildren` | `public IReadOnlyList<StoneEngine.Nodes.Node> GetChildren()` |  |
| `GetComponent` | `public T GetComponent<T>() where T : StoneEngine.Components.IComponent` |  |
| `GetComponents` | `public IReadOnlyList<StoneEngine.Components.IComponent> GetComponents()` |  |
| `GetComponents` | `public IReadOnlyList<T> GetComponents<T>() where T : class, StoneEngine.Components.IComponent` |  |
| `GetEffectiveTimeScale` | `public float GetEffectiveTimeScale()` |  |
| `GetPath` | `public string GetPath()` |  |
| `GetRoot` | `public StoneEngine.Nodes.Node GetRoot()` |  |
| `HasComponent` | `public bool HasComponent<T>() where T : class, StoneEngine.Components.IComponent` |  |
| `InsertChild` | `public void InsertChild(int index, StoneEngine.Nodes.Node child)` |  |
| `InsertChild` | `public void InsertChild(int index, string path, StoneEngine.Nodes.Node child)` |  |
| `OnRentedFromPool` | `public virtual void OnRentedFromPool()` |  |
| `OnReturnedToPool` | `public virtual void OnReturnedToPool()` |  |
| `RemoveChild` | `public bool RemoveChild(StoneEngine.Nodes.Node child)` |  |
| `RemoveChild` | `public bool RemoveChild(string path)` |  |
| `RemoveComponent` | `public bool RemoveComponent(StoneEngine.Components.IComponent component)` |  |
| `RemoveComponent` | `public T RemoveComponent<T>() where T : StoneEngine.Components.IComponent, new()` |  |
| `RemoveSelf` | `public void RemoveSelf()` |  |
| `SetPreviousTimeScaling` | `public void SetPreviousTimeScaling(ITimeScaling previous)` |  |
| `SetReadOnly` | `public void SetReadOnly(bool readOnly)` |  |
| `SubscribeEvent` | `public IDisposable SubscribeEvent<T>(Action<T> handler) where T : StoneEngine.Events.IEvent` |  |
| `TryAs` | `public bool TryAs<TNode>(TNode node) where TNode : StoneEngine.Nodes.Node` |  |
| `EnabledChanged` | `public event EventHandler<EventArgs> EnabledChanged` |  |
| `TimeScaleChanged` | `public event EventHandler<EventArgs> TimeScaleChanged` |  |
| `TimeScaleModeChanged` | `public event EventHandler<EventArgs> TimeScaleModeChanged` |  |
| `UpdateOrderChanged` | `public event EventHandler<EventArgs> UpdateOrderChanged` |  |
| `ActiveSubScene` | `public StoneEngine.Scene ActiveSubScene { get; }` |  |
| `DeclaresMainCamera` | `public bool DeclaresMainCamera { get; }` |  |
| `DesiredMouseCursor` | `public Input.MouseCursor DesiredMouseCursor { get; set; }` |  |
| `DesiredMouseVisible` | `public bool? DesiredMouseVisible { get; set; }` |  |
| `EffectiveScreenClearColor` | `public Color EffectiveScreenClearColor { get; }` |  |
| `Enabled` | `public bool Enabled { get; set; }` |  |
| `Game` | `public StoneEngine.EngineGame Game { get; }` |  |
| `Id` | `public long Id { get; set; }` |  |
| `InputPipelineImpl` | `public StoneEngine.InputPipeline InputPipelineImpl { get; }` |  |
| `IsActive` | `public bool IsActive { get; }` |  |
| `IsEditorScene` | `public bool IsEditorScene { get; }` |  |
| `IsFreeze` | `public bool IsFreeze { get; }` |  |
| `IsParticipatingInDisplay` | `public bool IsParticipatingInDisplay { get; }` |  |
| `Name` | `public string Name { get; set; }` |  |
| `NodeCount` | `public int NodeCount { get; }` |  |
| `ParentScene` | `public StoneEngine.Scene ParentScene { get; }` |  |
| `SaveIdentity` | `public string SaveIdentity { get; }` |  |
| `ScreenClearColor` | `public Color? ScreenClearColor { get; set; }` |  |
| `State` | `public StoneEngine.SceneState State { get; }` |  |
| `SubScenes` | `public IReadOnlyList<StoneEngine.Scene> SubScenes { get; }` |  |
| `Tag` | `public object Tag { get; set; }` |  |
| `TimeScale` | `public float TimeScale { get; set; }` |  |
| `VisibleSubScene` | `public StoneEngine.Scene VisibleSubScene { get; }` |  |
| `AddNode` | `public void AddNode(StoneEngine.Nodes.Node node)` |  |
| `AddSubScene` | `public void AddSubScene(StoneEngine.Scene subScene)` |  |
| `ClearNodes` | `public void ClearNodes()` |  |
| `ContainsNode` | `public bool ContainsNode(StoneEngine.Nodes.Node node)` |  |
| `CreateNode` | `public StoneEngine.Nodes.Node CreateNode(string name)` |  |
| `CreateNode` | `public StoneEngine.Nodes.Node CreateNode(string name, long id)` |  |
| `EnumerateAllNodesRecursive` | `public static IEnumerable<StoneEngine.Nodes.Node> EnumerateAllNodesRecursive(StoneEngine.Scene scene)` |  |
| `Exit` | `public virtual void Exit(StoneEngine.UnloadPolicy policy)` |  |
| `Exit` | `public void Exit()` |  |
| `FindNode` | `public StoneEngine.Nodes.Node FindNode(string path)` |  |
| `FindNodeByGuid` | `public StoneEngine.Nodes.Node FindNodeByGuid(Guid guid)` |  |
| `FindNodeById` | `public StoneEngine.Nodes.Node FindNodeById(long id)` |  |
| `FindNodeByName` | `public StoneEngine.Nodes.Node FindNodeByName(string name)` |  |
| `ForEachNode` | `public void ForEachNode(Action<StoneEngine.Nodes.Node> visitor)` |  |
| `Freeze` | `public void Freeze()` |  |
| `GetMainCamera` | `public ICamera2D GetMainCamera()` |  |
| `GetNodes` | `public IReadOnlyList<StoneEngine.Nodes.Node> GetNodes()` |  |
| `GetSubScene` | `public T GetSubScene<T>() where T : StoneEngine.Scene` |  |
| `GetSubScene` | `public StoneEngine.Scene GetSubScene(string name)` |  |
| `RemoveNode` | `public void RemoveNode(StoneEngine.Nodes.Node node)` |  |
| `RemoveNode` | `public void RemoveNode(string path)` |  |
| `RemoveSubScene` | `public void RemoveSubScene(StoneEngine.Scene subScene, StoneEngine.UnloadPolicy policy = UnloadContent)` |  |
| `Reset` | `public virtual void Reset()` |  |
| `SetRoot` | `public void SetRoot(StoneEngine.Nodes.Node root)` |  |
| `SetState` | `public void SetState(StoneEngine.SceneState newState)` |  |
| `SetWait` | `public void SetWait()` |  |
| `SkeletonGuid` | `public Guid SkeletonGuid(string key)` |  |
| `SwitchSubScene` | `public void SwitchSubScene(StoneEngine.Scene newSubScene, StoneEngine.UnloadPolicy oldPolicy = DestroyImmediately)` |  |
| `Unfreeze` | `public void Unfreeze()` |  |
| `Active` | `public event EventHandler<StoneEngine.SceneEventArgs> Active` |  |
| `ContentLoaded` | `public event EventHandler ContentLoaded` |  |
| `ContentUnloaded` | `public event EventHandler ContentUnloaded` |  |
| `Entered` | `public event EventHandler<StoneEngine.SceneEnterEventArgs> Entered` |  |
| `Entering` | `public event EventHandler<StoneEngine.SceneEnterEventArgs> Entering` |  |
| `Exited` | `public event EventHandler<StoneEngine.SceneUnloadEventArgs> Exited` |  |
| `Exiting` | `public event EventHandler<StoneEngine.SceneUnloadEventArgs> Exiting` |  |
| `Inactive` | `public event EventHandler<StoneEngine.SceneEventArgs> Inactive` |  |
| `Initialized` | `public event EventHandler Initialized` |  |
| `Reseted` | `public event EventHandler Reseted` |  |
| `StateChanged` | `public event EventHandler<StoneEngine.SceneEventArgs> StateChanged` |  |
| `SubSceneAdded` | `public event EventHandler<StoneEngine.SceneManagerEventArgs> SubSceneAdded` |  |
| `SubSceneRemoved` | `public event EventHandler<StoneEngine.SceneManagerEventArgs> SubSceneRemoved` |  |
| `ClassName` | `public string ClassName { get; }` |  |
| `Enabled` | `public bool Enabled { get; set; }` |  |
| `FixedUpdateOrder` | `public int FixedUpdateOrder { get; set; }` |  |
| `IsInUse` | `public bool IsInUse { get; set; }` |  |
| `MountNode` | `public StoneEngine.Nodes.Node MountNode { get; }` |  |
| `Name` | `public string Name { get; set; }` |  |
| `Tag` | `public object Tag { get; set; }` |  |
| `UpdateOrder` | `public int UpdateOrder { get; set; }` |  |
| `UserTag` | `public string UserTag { get; set; }` |  |
| `Mount` | `public virtual void Mount(StoneEngine.Nodes.Node node)` |  |
| `OnRentedFromPool` | `public virtual void OnRentedFromPool()` |  |
| `OnReturnedToPool` | `public virtual void OnReturnedToPool()` |  |
| `Disposed` | `public event EventHandler<EventArgs> Disposed` |  |
| `EnabledChanged` | `public event EventHandler<EventArgs> EnabledChanged` |  |
| `FixedUpdateOrderChanged` | `public event EventHandler<EventArgs> FixedUpdateOrderChanged` |  |
| `UpdateOrderChanged` | `public event EventHandler<EventArgs> UpdateOrderChanged` |  |
| `Enabled` | `public bool Enabled { get; set; }` | 是否参与逐帧更新。禁用后引擎不再驱动它。 |
| `UpdateOrder` | `public int UpdateOrder { get; set; }` | 逐帧更新顺序（数值越小越先执行）。 |
| `Enabled` | `public bool Enabled { get; set; }` | 是否参与固定步长更新。 |
| `UpdateOrder` | `public int UpdateOrder { get; set; }` | 固定步长更新顺序（数值越小越先执行）。 |
<!-- generated:end:DirectApi -->

## ⚠ 底层入口（[EngineBottom] 文档标注 —— 2026-12-01 起不再拦截）

<!-- generated:begin:BottomZone -->
| 底层成员 | 类别 | 说明 / 外部替代方案 |
|---|---|---|
| `EngineGame.LoadContent()` | Assembly | 内容加载流程入口（sealed override）。脚本请按名从资源管理器获取已加载资源。 |
| `EngineGame.OnLoadContent()` | Assembly | 内容加载钩子，只能由引擎 LoadContent 流程调用。脚本请用资源管理器按名获取已加载资源。 |
| `EngineGame.OnUnloadContent()` | Assembly | 内容卸载钩子，只能由引擎 UnloadContent 流程调用。脚本请勿卸载引擎资源。 |
| `EngineGame.UnloadContent()` | Assembly | 内容卸载流程入口（sealed override）。脚本请勿卸载引擎资源。 |
| `**IFixedUpdateDriver**（类型级：全部成员）` | Driver | 引擎内部固定步长驱动入口。外部请实现 IFixedUpdatable（外部兼容接口），行为完全一致，由引擎在内部驱动之后调用。 |
| `**IUpdatableDriver**（类型级：全部成员）` | Driver | 引擎内部逐帧驱动入口。外部请实现 IUpdatable（外部兼容接口），行为完全一致，由引擎在内部驱动之后调用。 |
| `EngineGame.Draw(GameTime)` | RenderLoop | 核心绘制循环本体（sealed override）。脚本请通过渲染管线/组件提交绘制内容。 |
| `EngineGame.Graphics` | RenderLoop | 全局图形设备管理器：拿到即可 ApplyChanges() 改分辨率、或经 .Device 直接接管呈现。脚本如需读视口尺寸请用 ScriptEnvironment.ActiveScene 对应视口 / EngineGame.VirtualResolution。 |
| `EngineGame.ManagedRender(GameTime)` | RenderLoop | 托管渲染本体。脚本请通过渲染管线/组件提交绘制内容。 |
| `EngineGame.Render(GameTime)` | RenderLoop | 自定义渲染钩子：RenderHostMode.Custom 下重写它即全权接管整个渲染循环。脚本请勿使用。 |
| `EngineGame.SetRenderMode(StoneEngine.RenderHostMode)` | RenderLoop | 切到 Custom 后子类重写的 Render 即全权接管渲染循环。脚本请勿切换渲染宿主模式。 |
| `EngineGame.SpriteBatch` | RenderLoop | 引擎共享 SpriteBatch：Begin/End 未配对会造成状态泄漏（引擎侧已有 ForceEndBatch 兜底，说明这是已知脆弱点）。脚本请通过渲染管线/组件提交绘制，不要直接 Begin/End。 |
| `**ComponentCollection**（类型级：全部成员）` | Traversal | 节点组件表本体，继承 Collection<IComponent>，脚本可直接 Clear()/RemoveAt() 破坏节点结构。脚本请用 Node.Components 的查询与 Node.AddComponent/RemoveComponent 做结构变更。 |
| `EngineGame.BeginRun()` | UpdateLoop | 引擎启动入口（sealed override）。脚本请勿调用。 |
| `EngineGame.FixedTick(GameTime)` | UpdateLoop | 固定步长驱动钩子，只能由引擎 Update 的累积循环调用。脚本请用 Script.OnFixedUpdate。 |
| `EngineGame.Initialize()` | UpdateLoop | 引擎初始化流程入口（sealed override）。脚本请勿调用。 |
| `EngineGame.OnInitialize()` | UpdateLoop | 引擎初始化钩子，只能由引擎 Initialize 流程调用。脚本请用 Script.OnCreate。 |
| `EngineGame.Start()` | UpdateLoop | 引擎启动钩子，只能由引擎 BeginRun 流程调用。脚本请用 Script.OnCreate。 |
| `EngineGame.Tick(GameTime)` | UpdateLoop | 逐帧驱动钩子，只能由引擎 Update 调用。脚本请用 Script.OnUpdate。 |
| `EngineGame.Update(GameTime)` | UpdateLoop | 核心更新循环本体（sealed override），脚本调用即伪造帧驱动。脚本请用 Script.OnUpdate。 |
| `Node.StoneEngine.Core.IFixedUpdateDriver.FixedUpdate(GameTime)` | UpdateLoop | 节点树固定步长驱动点，只能由 NodeTree 调用。脚本请改用组件属性 + Script.OnFixedUpdate。 |
| `Node.StoneEngine.Core.IUpdatableDriver.Update(GameTime)` | UpdateLoop | 节点树逐帧驱动点，只能由 NodeTree 调用。脚本请改用 Node.Transform/组件属性 + Script.OnUpdate。 |
| `NodeTree.StoneEngine.Core.IFixedUpdateDriver.FixedUpdate(GameTime)` | UpdateLoop | 整棵子树的固定步长递归驱动入口，只能由引擎场景更新链调用。脚本请用 Script.OnFixedUpdate。 |
| `NodeTree.StoneEngine.Core.IUpdatableDriver.Update(GameTime)` | UpdateLoop | 整棵子树的逐帧递归驱动入口，只能由引擎场景更新链调用。脚本请用 Script.OnUpdate。 |
| `SceneManager.StoneEngine.Core.IFixedUpdateDriver.FixedUpdate(GameTime)` | UpdateLoop | 场景固定步长驱动点，只能由引擎 FixedTick 链调用。脚本请用 Script.OnFixedUpdate。 |
| `ScriptManager.StoneEngine.Core.IFixedUpdateDriver.FixedUpdate(GameTime)` | UpdateLoop | 脚本管理器固定步长驱动点，只能由引擎 FixedTick 链调用。 |

> **2026-12-01 架构调整**：编译期扫描器（`DangerousApiScanner`）与代码黑名单已删除，
> 上表<b>不再产生任何编译期拦截</b>，`[EngineBottom]` 仅作为「这是引擎内部驱动入口」的文档标注。
> 真正的访问限制改由 C# 可见性承担：内部驱动接口 `IUpdatableDriver`/`IFixedUpdateDriver` 为 `internal`
> （脚本编译期看不到），外部请实现 `IUpdatable`/`IFixedUpdatable`；
> 集合属性 `Scene.Nodes`/`Node.Children`/`Node.Components` 为 `internal`，外部通过公共快照/语义方法访问（如 `Scene.GetNodes()`/`FindNode()`/`CreateNode()`，`Node.GetChildren()`/`GetComponents()`/`AddComponent`/`RemoveComponent`）。
> 运行期 `ScriptBoundaryGuard` 仍会记录「脚本主动回调到底层入口」的诊断日志，但<b>不阻断</b>。
<!-- generated:end:BottomZone -->

## ② ScriptEnvironment（脚本环境门面）

<!-- generated:begin:ScriptEnvironment -->
| 成员 | 签名 | 说明 |
|------|------|------|
| `ActiveScene` | `public static StoneEngine.Scene ActiveScene { get; }` | 当前活跃场景（等价于 EngineGame.Scenes.Current）。 |
| `CurrentGame` | `public static StoneEngine.IGameHost CurrentGame { get; }` | 当前宿主门面（全局唯一引擎实例的门面视图）。 |
| `Events` | `public static ScriptEventDispatcher Events { get; }` | 脚本事件分发器（本周期有效；热重载时自动弃置）。 |
| `IsReady` | `public static bool IsReady { get; }` | 脚本系统是否已就绪（CurrentGame / ActiveScene 可访问）。 |
| `Log` | `public static ScriptLog Log { get; }` | 日志门面。 |
| `Reload` | `public static void Reload()` | 触发热重载（编译失败时保留旧脚本运行）。 |
<!-- generated:end:ScriptEnvironment -->

## ③ Script 基类

<!-- generated:begin:Script -->
| 成员 | 签名 | 说明 |
|------|------|------|
| `CurrentScene` | `public StoneEngine.Scene CurrentScene { get; }` | 本脚本激活时的所属场景（实例上下文快照；节点脱树后仍可取）。 与 的区别见 。 |
| `Enabled` | `public bool Enabled { get; set; }` | 是否启用（禁用后 Single) / Single) 不再被驱动）。 |
| `GameHost` | `public StoneEngine.IGameHost GameHost { get; }` | 本脚本激活时的宿主门面（实例上下文快照；全局脚本与行为脚本一致可用）。 与 的区别：本属性是激活期快照， 热重载 / 节点脱树后依然可读；静态门面返回的是当前运行态。★ 结束运行请调用 （可被宿主拦截）， 不要绕过门面去关进程——编辑器视口预览与编辑器共用同一个进程。 |
| `Name` | `public string Name { get; set; }` | 脚本名称（默认取类型名）。 |
<!-- generated:end:Script -->

## ④ ScriptBehaviour（节点绑定脚本）

<!-- generated:begin:ScriptBehaviour -->
| 成员 | 签名 | 说明 |
|------|------|------|
| `BoundNode` | `public StoneEngine.Nodes.Node BoundNode { get; }` | 当前绑定的引擎节点（未挂载时为 null）。 用法：BoundNode.AddComponent<MyComponent>() / BoundNode.Parent / BoundNode.Children。 节点销毁时本脚本随之销毁。★ 命名刻意避开 Node：属性名与类型名相同时，Node.AddComponent 这类"类型静态调用" 会被解析成实例属性访问而编译失败。 |
| `BoundTransform` | `public StoneEngine.Components.Transform BoundTransform { get; }` | 当前绑定节点的 Transform（未挂载时为 null）。命名避开 Transform 同理。 |
| `CurrentScene` | `public StoneEngine.Scene CurrentScene { get; }` | 本脚本激活时的所属场景（实例上下文快照；节点脱树后仍可取）。 与 的区别见 。 |
| `Enabled` | `public bool Enabled { get; set; }` | 是否启用（禁用后 Single) / Single) 不再被驱动）。 |
| `GameHost` | `public StoneEngine.IGameHost GameHost { get; }` | 本脚本激活时的宿主门面（实例上下文快照；全局脚本与行为脚本一致可用）。 与 的区别：本属性是激活期快照， 热重载 / 节点脱树后依然可读；静态门面返回的是当前运行态。★ 结束运行请调用 （可被宿主拦截）， 不要绕过门面去关进程——编辑器视口预览与编辑器共用同一个进程。 |
| `Name` | `public string Name { get; set; }` | 脚本名称（默认取类型名）。 |
| `Add` | `public T Add<T>() where T : class, StoneEngine.Components.IComponent, new()` | 给本节点添加组件（未挂载返回 null）。 |
| `AddBehaviour` | `public T AddBehaviour<T>() where T : ScriptBehaviour, new()` | 在本节点上挂一个行为脚本。 用法：AddBehaviour<WeaponController>(); |
| `After` | `public void After(float seconds, Action action)` | 延迟 seconds 秒后在主线程调用一次 action。 与 同一条引擎侧调度链；脚本销毁不会取消已排队的回调（与 Defer 语义一致）。 |
| `Defer` | `public void Defer(Action action)` | 在下一帧调用一次 action（引擎侧排队，不受脚本销毁影响）。 用途：销毁前把收尾工作推迟到本帧逻辑跑完，避免遍历中途改结构。 |
| `Detach` | `public void Detach()` | 把自己从节点上移除（移除后脚本实例被销毁）。 |
| `Find` | `public StoneEngine.Nodes.Node Find(string path)` | 按相对路径查找后代节点（/ 分隔；未挂载返回 null）。 |
| `Fire` | `public void Fire<T>(T e) where T : IEvent` |  |
| `Get` | `public T Get<T>() where T : class, StoneEngine.Components.IComponent` | 取本节点上的组件（真实引擎类型；未挂载或未找到返回 null）。 |
| `GetBehaviour` | `public T GetBehaviour<T>() where T : ScriptBehaviour` | 取本节点上第一个指定类型的行为脚本（用于脚本间通信）。 用法：var hud = GetBehaviour<HudController>(); |
| `Has` | `public bool Has<T>() where T : class, StoneEngine.Components.IComponent` | 本节点是否挂有该组件。 |
| `RemoveBehaviour` | `public bool RemoveBehaviour<T>() where T : ScriptBehaviour` | 移除本节点上指定类型的行为脚本。 |
| `Subscribe` | `public IDisposable Subscribe<T>(Action<T> handler) where T : IEvent` |  |
| `Unsubscribe` | `public static void Unsubscribe(IDisposable subscription)` | 退订（等价于 Subscribe 返回句柄的 Dispose， 但读起来语义更直白）。 |
<!-- generated:end:ScriptBehaviour -->

## ⑤ ScriptLog（日志门面）

<!-- generated:begin:ScriptLog -->
| 成员 | 签名 | 说明 |
|------|------|------|
| `Error` | `public void Error(string message)` | 错误级日志。 |
| `Info` | `public void Info(string message)` | 信息级日志。 |
| `Warn` | `public void Warn(string message)` | 警告级日志。 |
<!-- generated:end:ScriptLog -->

## ⑥ 脚本事件（ScriptEventDispatcher + IEvent）

<!-- generated:begin:Events -->
| 成员 | 签名 | 说明 |
|------|------|------|
| `SubscriptionCount` | `public int SubscriptionCount { get; }` | 当前订阅总数（诊断 / 会话边界自检用）。 |
| `DisposeAll` | `public void DisposeAll()` | 整体弃置所有订阅（热重载时由宿主调用）。 |
| `Fire` | `public void Fire<T>(T e) where T : IEvent` |  |
| `RemoveByOwner` | `public int RemoveByOwner(object owner)` | 摘掉某个 owner 注册的全部订阅，返回移除数量。 节点销毁 / 会话结束时由宿主调用，避免委托跨会话残留。 |
| `Subscribe` | `public IDisposable Subscribe<T>(Action<T> handler, object owner = null) where T : IEvent` |  |
<!-- generated:end:Events -->

## ⑦ 宿主侧 API（引擎 C# 代码调用脚本用）

<!-- generated:begin:Host -->
| 成员 | 签名 | 说明 |
|------|------|------|
| `BehaviourTypes` | `public static IReadOnlyList<Type> BehaviourTypes { get; }` | 当前已编译脚本程序集中的全部可用 ScriptBehaviour 派生类 （非抽象；按类型全名引用）。检查器「脚本类」下拉数据源；未加载程序集时为空列表。 |
| `GlobalScripts` | `public static IReadOnlyList<Script> GlobalScripts { get; }` | 当前由 ScriptHost 实例化并驱动的全局脚本实例（Script 派生、非 ScriptBehaviour）。 全局脚本没有宿主节点，但它们是真实存在的实例，可作为 GUI 控件事件 / 动画事件的回调目标。 未初始化脚本系统时返回空列表。 |
| `GlobalScriptTypes` | `public static IReadOnlyList<Type> GlobalScriptTypes { get; }` | 当前已编译脚本程序集中的全部可用全局脚本类（Script 派生、非 ScriptBehaviour、非抽象）。 这些类型由 ScriptHost 自动实例化；按类型全名排序，未加载程序集时为空列表。 |
| `IsInitialized` | `public static bool IsInitialized { get; }` | 脚本系统是否已就绪。 |
| `AttachBehaviour` | `public static bool AttachBehaviour(string scriptTypeFullName, StoneEngine.Nodes.Node node)` | 把行为脚本按类型全名挂载到节点（类型须在当前已加载的脚本程序集中，且派生自 ScriptBehaviour）。 |
| `Reload` | `public static void Reload()` | 触发热重载（编译失败时保留旧脚本运行）。 |
| `TryGetBehaviour` | `public static bool TryGetBehaviour(string scriptTypeFullName, StoneEngine.Nodes.Node node, ScriptBehaviour instance)` |  |
| `AdditionalReferencePaths` | `public List<string> AdditionalReferencePaths { get; set; }` | 额外放行的程序集完整路径（非引擎程序集但脚本需要的DLL）。 |
| `AllowedAssemblyNames` | `public List<string> AllowedAssemblyNames { get; set; }` | 额外放行的程序集精确名集合（不含 .dll）。 ★ 精确匹配，不是前缀匹配：前缀会把 StoneEngineXxx 之类第三方程序集一并放行。 为 null（旧工程/模板/无工程）时，引擎程序集（StoneEngine.*） 由 ScriptReferencePolicy 动态发现，无需在此列出；设置了 时， 引擎程序集以模块 scope 为硬上限（这里写未启用模块名也不会放行），本集合只用于额外第三方程序集。2026-11-30 起脚本不再做代码内容检查：只要某个 DLL 进了引用集，脚本就能用它的 全部类型与命名空间。要把自研/第三方库开放给脚本，往这里加名字即可。 |
| `AutoReload` | `public bool AutoReload { get; set; }` | 是否启用文件监视自动热重载（默认 true）。 |
| `BclAssemblyPrefixes` | `public List<string> BclAssemblyPrefixes { get; set; }` | BCL 程序集名前缀（仅用于 BCL —— 它们的程序集名天然以这些开头）。 ★ 原先含 MonoGame / Microsoft.Xna.Framework，已移除：前缀会匹配 Content.Pipeline 等构建期程序集，不应放行给脚本。MonoGame.Framework 由 ScriptReferencePolicy 显式添加。 |
| `CreateDirectoryIfMissing` | `public bool CreateDirectoryIfMissing { get; set; }` | 脚本目录不存在时是否自动创建（默认 true；加密包模式下不创建）。 |
| `HotkeyReload` | `public bool HotkeyReload { get; set; }` | 是否启用 F5 手动热重载（默认 true）。 |
| `InitialCompileSynchronous` | `public bool InitialCompileSynchronous { get; set; }` | 首次脚本编译是否同步完成（默认 false = 后台编译，不阻塞启动）。 ★ 宿主若在 OnInitialize 里立即构建场景（独立运行 Player、模板游戏）， 必须置 true：否则场景绑定发生时后台编译尚未应用，SceneScriptBinder 会因脚本 程序集为空而跳过全部 ScriptComponent（表现为“脚本没创建/没挂载”）。 后续热重载仍走后台编译，不阻塞游戏帧。 |
| `Instance` | `public static ScriptOptions Instance { get; }` | 全局脚本配置单例（默认实例，可现场修改字段后生效）。 |
| `Mode` | `public ScriptSourceMode Mode { get; set; }` | 脚本来源模式（默认 Auto）：有包走包、无包走明文目录。 显式设为 PlainFiles 可强制忽略已嵌入的包（调试用）。 |
| `PackageKeyOverride` | `public byte[] PackageKeyOverride { get; set; }` | 手动注入的脚本包解密密钥（32 字节）。留空则自动反射读取构建期生成的 ScriptPackageKey 常量类。仅用于自定义打包/分发流程。 |
| `ReferenceScope` | `public Sandbox.ScriptReferenceScope ReferenceScope { get; set; }` | 脚本引用范围（当前工程/构建启用的引擎模块程序集 + 模块额外程序集，如 Physics 的 Aether.Physics2D）。 null = 不裁剪，允许动态发现的全部 StoneEngine* 程序集（旧工程、模板脚本、无工程/自检兼容行为）。 宿主在打开工程、模块配置变更、Player 启动或构建校验前通过 设置本属性；设置后必须调用 ，使引擎程序集发现缓存与 MetadataReference 缓存失效。 引用集与 ALC 放行判定（）共用本范围。 |
| `ReloadDebounceMs` | `public int ReloadDebounceMs { get; set; }` | 文件变更后的防抖毫秒数（默认 400；IDE 连续保存时避免重复编译）。 |
| `ScriptDirectory` | `public string ScriptDirectory { get; set; }` | 脚本源目录（默认 <运行目录>/Scripts；相对路径基于运行目录解析）。 |
| `ScriptPackagePath` | `public string ScriptPackagePath { get; set; }` | 显式脚本包（.spak）文件路径；留空则从入口程序集的嵌入资源中查找。 用于"单独分发脚本包"的部署方式（热更/分包）。 |
| `WhiteListRevision` | `public int WhiteListRevision { get; set; }` | 引用集配置修订号。改动下方任一引用集集合后必须自增（引用集缓存按此失效）。 见 ScriptReferencePolicy。 |
| `Configure` | `public static void Configure(Action<ScriptOptions> action)` | 执行一次配置动作（可在初始化前按需定制）。 |
| `Initialize` | `public virtual void Initialize(object game)` | 创建 ScriptManager 并接入引擎：注册 IScriptSystem 服务、 初始化（触发首次后台编译）、挂载为 GameComponent 并启动文件监视。 |
| `IsCompiling` | `public bool IsCompiling { get; }` | 当前是否正在编译（后台编译期间为 true）。 |
| `IsRunning` | `public bool IsRunning { get; }` | 脚本系统是否已初始化并处于运行状态。 |
| `LastErrors` | `public ScriptCompileError[] LastErrors { get; }` | 最近一次重载 / 编译的错误集合（成功为空）。 |
| `LastReloadSucceeded` | `public bool LastReloadSucceeded { get; }` | 最近一次重载是否成功。 |
| `PendingDelayedCount` | `public int PendingDelayedCount { get; }` | 当前待执行的延迟回调数量（诊断 / 会话边界自检用）。 |
| `Violations` | `public ScriptViolation[] Violations { get; }` | 底层边界守卫累计观测到的越界记录（脚本主动触发了底层调用级成员）。 观测层语义，不阻断：编译期扫描才是硬门禁；此项供编辑器面板展示与诊断。 |
| `ClearDelayedCallbacks` | `public abstract void ClearDelayedCallbacks()` | 清空延迟调度队列。运行会话结束时宿主必须调用：会话里排的回调会捕获 即将销毁的场景/节点，残留到下一次播放就是幽灵行为。 |
| `Reload` | `public abstract void Reload()` | 手动触发热重载（从脚本目录重新编译并加载；失败时保留旧脚本运行）。 |
| `ScheduleDelayed` | `public abstract void ScheduleDelayed(float seconds, Action action)` | 宿主侧延迟调度：seconds 秒后调用 action （与脚本 ScriptBehaviour.After 同一条队列，由脚本系统在帧末统一驱动）。 |
| `SetScriptsEnabled` | `public abstract void SetScriptsEnabled(bool enabled)` | 启用 / 禁用脚本执行（禁用后脚本的 OnUpdate 不再被驱动，但已挂载的行为桥仍在节点上）。 |
| `Reloaded` | `public event Action<ScriptReloadResult> Reloaded` | 一次重载流程结束时触发，携带结果（成功或失败）。 |
| `ReloadStarted` | `public event Action ReloadStarted` | 一次重载流程开始时触发（编译阶段）。 |
| `Initialize` | `public abstract void Initialize(object game)` | 创建脚本管理器并接入引擎生命周期。 |
| `Column` | `public int Column { get; set; }` | 出错列号（从 1 开始；无列号信息时为 0）。 |
| `ErrorCode` | `public string ErrorCode { get; set; }` | 诊断编号：CSxxxx 为 Roslyn 编译错误，SE1xxx 为危险 API 沙箱违规，SE3xxx 为语法级沙箱违规。 |
| `File` | `public string File { get; set; }` | 出错文件路径（语法/编译错误时非空；配置类错误可为空）。 |
| `IsSandboxViolation` | `public bool IsSandboxViolation { get; set; }` | 是否属于沙箱违规（危险 API / 语法黑名单命中）。 |
| `Line` | `public int Line { get; set; }` | 出错行号（从 1 开始；无行号信息时为 0）。 |
| `Message` | `public string Message { get; set; }` | 人类可读的错误描述（中文）。 |
| `BehaviourTypeCount` | `public int BehaviourTypeCount { get; set; }` | 加载的行为脚本类型数（ScriptBehaviour 子类数量）。 |
| `ElapsedMs` | `public double ElapsedMs { get; set; }` | 本次重载总耗时（毫秒，含后台编译与主线程应用）。 |
| `Errors` | `public ScriptCompileError[] Errors { get; set; }` | 失败时的错误集合（成功时为空）。 |
| `ScriptCount` | `public int ScriptCount { get; set; }` | 加载的全局脚本实例数。 |
| `Success` | `public bool Success { get; set; }` | 本次重载是否成功（编译 + 沙箱校验 + 加载均通过）。 |
<!-- generated:end:Host -->
