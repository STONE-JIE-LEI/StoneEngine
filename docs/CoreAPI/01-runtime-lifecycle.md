# 运行时生命周期与场景对象模型

本文说明宿主启动后谁持有谁、各阶段何时调用，以及 `SceneManager` / `Scene` / `Node` / `Component` 的公开契约。更偏使用场景的说明见 [核心模型](../CodeWiki/02-core-model.md) 与 [架构与启动流程](../CodeWiki/01-architecture.md)。

## 1. 对象关系总览

```text
EngineGame (MonoGame Game)
├─ Services (MonoGame GameServiceContainer)
├─ Scenes : SceneManager            当前活跃场景栈（编辑器运行会话可切换为独立栈）
│  └─ Scene                         活动场景，拥有 NodeTree
│     └─ Node (根 + 子树)            Transform 必有且唯一；组件可增删
├─ InputPipeline : IInputPipeline    层注册、采样快照与消费追踪
└─ RenderManager : IRenderManager    由渲染模块初始化器注入
```

`Scene` 构造器为 `protected`，场景子类通过 `base(game)` 绑定宿主。`Scene.Nodes`、`Node.Children`、`Node.Components` 均不是公开 API；外部使用快照/语义方法，避免绕过生命周期与历史栈。

## 2. 启动流程

```text
RuntimeHost.RunCustom<MyGame>(config) 或 new MyGame(config).Run()
  → EngineGame 构造：应用 GameStartConfig（窗口、虚拟分辨率、适配模式、目标帧率）
  → Initialize
      ├─ 创建 SceneManager 并加入 Components
      ├─ InitializeComponents：按固定顺序消费 I*Initializer（见下表）
      ├─ ScanGameService：兼容扫描 IGameService
      └─ InitializeInput：创建 InputSystem、默认设备/上下文/四个轴动作
  → LoadContent（OnLoadContent 回调可在此完成资源准备）
  → 每帧 Update（固定步循环 + 活动场景更新） / Draw（渲染管线）
```

`EngineGame.InitializeComponents()` 当前接线顺序（与源码一致）：

```text
Rendering → Audio → InputPipeline → Resources → Script → Physics
→ Triggers → Particles → AI → Save → ImGui
```

未注册的初始化器为 `null`，通过 `?.` 跳过；某些子系统会被隐式跳过而不报错。新增 `I*Initializer` 必须同时在 `EngineGame.Design.cs` 中消费，并更新接线验证。`EngineGame.Instance` 在宿主 Initialize 完成前不可用作依赖。

### 关键公开成员

| 成员 | 语义 |
|---|---|
| `Services`、`RegisterService<T>()`、`RegisterService<T>(T)`、`GetService<T>()` | 原生服务容器与便捷包装；子系统初始化器在游戏构造函数中注册到 `Services` |
| `Scenes : SceneManager` | 当前活跃场景栈；编辑器运行时可切换到会话独立栈，因此不要长期缓存 `SceneManager` |
| `SceneStackChanged` | 跨场景栈的切换通知；比直接订阅 `Scenes.SceneChanged` 更适合长期监听 |
| `InputPipeline : IInputPipeline` | 由输入初始化器创建；读取输入层和消费状态 |
| `RenderManager : IRenderManager` | 由渲染初始化器注入；`null` 表示未接线 |
| `VirtualResolution`、`AutoVirtualResolution`、`AdapterMode`、`RenderResolution` | 设计分辨率、窗口适配与独立的世界层渲染分辨率 |
| `TargetFrameRate`、`MaxFrameDelta`、`MaxFixedStepsPerFrame` | 帧率与固定步长限流参数 |
| `Ticking` / `FixedTicking` / `Rendering` | 每帧更新、固定步和绘制阶段的宿主事件；参数为 `GameLifecycleEventArgs` |
| `Starting`、`OnInitialize()`、`OnLoadContent()`、`OnUnloadContent()`、`Start()`、`Tick()`、`FixedTick()`、`Render()` | 生命周期钩子；`OnInitialize`/`OnLoadContent` 最常用于子类扩展 |
| `CatchLoopExceptions`、`IsRunning`、`TryRequestExit(GameExitReason)` | 主循环异常守卫与宿主级退出请求；编辑器会话结束与 Player 退出由宿主决定 |
| `RenderInactiveFrame`、`InactiveRepaintEnabled` | 失焦时保持画面刷新的诊断/编辑器能力，不改变场景逻辑 |

### 固定步长

`EngineGame.FixedTimeStep` 为 1/60 秒。`FixedStepAccumulator` 先限制超长帧 (`MaxFrameDelta`)，再用 `MaxFixedStepsPerFrame` 限制单帧固定步数量；超出的积压步记入 `DroppedFixedStepCount`，余量保留到后续帧。`LastFixedStepCount` 与 `FixedStepAlpha` 可用于诊断和渲染插值。

物理等固定步逻辑由 `IFixedUpdateDriver`/`IFixedUpdatable` 接收固定步 `GameTime`；普通 `Update` 使用每帧时间。不要自行在游戏代码里再次累计一整轮固定步。

## 3. 场景管理

`SceneManager` 是 `GameComponent`，同时实现 `ICollection<Scene>`（集合变更方法显式实现）和固定步驱动。公开导航入口：

| API | 行为 |
|---|---|
| `AddScene(scene)` | 把顶层场景加入集合但不激活；重复加入忽略；已有 `ParentScene` 的场景不能直接作为顶层加入 |
| `Push(scene)` | 叠加式切换：当前场景进入 `Wait`，新场景成为 `Current`；用于暂停菜单等需保留下层的场景 |
| `Pop()` | 退出栈顶场景（`KeepInMemory`）并恢复下一层；历史栈不足两层返回 `false` |
| `Change(scene, currentPolicy = UnloadContent)` | 替换式切换，退出当前场景并清空其它历史场景；`DestroyImmediately` 会同步移除旧场景 |
| `Goto(scene)` / `Goto(index/name/tag/id/predicate)` | 跳转到已加入集合的场景，本质是 `Change(..., UnloadContent)`；目标不在集合时抛 `ElementNotFoundException` |
| `Next()` / `Previous()` | 按当前索引对集合做 `Goto` |
| `RemoveScene(scene)` / `ClearScenes()` | 语义化移除/清空；会先走场景退出链 |
| `Current`、`ActiveIndex`、`Count`、`SceneCount`、索引器 | 当前场景与集合查询 |
| `SceneAdded`、`SceneRemoved`、`SceneChanged` | 场景集合/切换事件；跨栈监听使用 `EngineGame.SceneStackChanged` |
| `ActiveCamera`、`CameraOverride`、`RegisterCamera`、`UnregisterCamera` | 主相机选举与相机栈枚举 |

`Push` / `Pop` 维护历史栈；`Change` / `Goto` 清空历史。不要在外部通过 `ICollection<Scene>.Add/Remove/Clear` 绕过导航语义。

### 场景生命周期与状态

`SceneState`：`Uninitialized → Initializing → Active ↔ Frozen / Wait → Exiting → Unloaded`。

| 成员 | 语义 |
|---|---|
| `InitializeCore()` / `LoadContentCore()` / `UnloadContentCore()` | 子类覆写的一次初始化、内容装载与卸载钩子 |
| `Update(GameTime)` / `FixedUpdate(GameTime)` | 核心更新入口（`protected internal virtual`）；常规玩法优先使用组件更新契约 |
| `Exit()` / `Exit(UnloadPolicy)` | 退出场景并选择卸载策略 |
| `State`、`IsActive`、`IsFreeze`、`Enabled` | 状态查询与参与控制 |
| `Freeze()` / `Unfreeze()` / `SetWait()` | 主动冻结、恢复、等待状态；状态传播到子场景 |
| `Initialized`、`ContentLoaded`、`ContentUnloaded`、`Entering`、`Entered`、`Exiting`、`Exited`、`StateChanged` | 生命周期事件 |
| `ScreenClearColor` / `EffectiveScreenClearColor` | 本地清屏色（可空继承）与沿可见子场景解析后的有效值 |
| `Name`、`Id`、`Tag`、`ParentScene`、`SubScenes`、`ActiveSubScene`、`VisibleSubScene` | 身份与组合场景；活动语义与显示语义分离 |
| `AddSubScene` / `RemoveSubScene` / `SwitchSubScene` / `GetSubScene` | 父子场景管理 |
| `CreateNode`、`AddNode`、`RemoveNode`、`FindNode*`、`GetNodes`、`ForEachNode`、`ClearNodes`、`SetRoot` | 节点树操作；读取集合均为快照 |
| `SaveIdentity`、`SkeletonGuid(key)` | 存档身份与稳定骨架 Guid 派生；同类多实例应重写 `SaveIdentity` |

`UnloadPolicy`：`KeepInMemory`（保留内容）、`UnloadContent`（默认卸载内容）、`DestroyImmediately`（退出并立即销毁）。

> **生命周期提醒**：`Scene` 的初始化/加载由挂载或场景切换链驱动；普通组件逻辑使用 `OnEnteredSceneOwner`、`OnEnable`、`IUpdatable` 等，不直接调用引擎驱动的 `Initialize/Update/Dispose`。节点/组件的销毁通过移除链触发。

## 4. 节点与组件

### Node

- 身份：`Guid` 为不可变身份（可由 `new Node(guid)` 注入），`Id` 为可自定义的 `long`；`Name` 亦可在节点树中重复，因此按路径/名称查找时注意重名。
- 树：`AddChild`、`AddChild(path, child)`、`InsertChild`、`RemoveChild`、`RemoveSelf`、`FindChild`、`GetPath`、`GetChildren`（快照）、`ChildCount`、`GetChildAt`。
- 状态：`Enabled`、`UpdateOrder`、`TimeScale`、`TimeScaleMode`、`OwnerScene`、`Parent`、`Transform`、`IsReadOnly`。
- 组件：`AddComponent<T>()`、`AddComponent(instance)`、`GetComponent<T>()`、`GetComponents<T>()`、`HasComponent<T>()`、`RemoveComponent`、`ClearComponents`、`ComponentCount`。
- 事件：`SubscribeEvent<T>(handler)` 返回退订句柄；`FireEvent<T>(e)` 在节点树广播（`T : IEvent`）。

组件初始化是顺序无关的：场景内 `AddComponent` 立即补齐，挂到场景前加入组件会进入待初始化队列，节点获得 `OwnerScene` 后统一执行。

### Component 与组件约束

| 类型/成员 | 语义 |
|---|---|
| `IComponent` | 组件最小契约；节点 `AddComponent` 与移除钩子按此接口工作 |
| `Component` | 通用组件基类，提供 `Enabled`、`MountNode`、`Name`、`Tag`、`EnabledChanged`/`Disposed`。可覆写 `InitializeCore`、`LoadContentCore`、`UnloadContentCore`、`OnEnable`、`OnDisable`、`OnEnteredSceneOwner`、`Disposing` |
| `Transform` | 每个节点唯一必需的变换组件，**不继承 `Component`**；提供 2D/3D 位置、旋转、缩放、世界矩阵与坐标转换 |
| `[UniqueComponent]` / `[RequiredComponent]` | 唯一性/不可移除约束；可指定 `TargetNodeType` 限定节点类型 |
| `[DependsOn(typeof(T), bool isSoftDependency)]` | 声明同节点依赖；缺失时由 `AddComponent` 路径输出诊断，便于纠正挂载顺序 |
| `UpdateableComponent` | 内置可更新组件基类；新外部组件优先直接实现公开更新契约并按需组合 `Component` |
| `Timer`、`FrameTimer`、`SecondTimer`、`TickEventArgs` | 计时器；`[TimerEventCallback]` 标记编辑器可选的事件回调 |
| `DerivedNodeTag` | 运行时派生节点标记，存档采集会跳过该子树 |

`Transform` 常用 API：`GetPosition2D/SetPosition2D/AddPosition2D`、`GetWorldPosition2D`、`GetRotation2D/SetRotation2D/AddRotation2D`、`GetWorldRotation2D`、`GetScale2D/SetScale2D/AddScale2D`、`GetWorldScale2D`、`GetLocalMatrix/GetWorldMatrix`、`Local2DToWorld2D`、`World2DToLocal2D`、`LocalToWorld`、`WorldToLocal`。`WorldMatrixChanged` 在世界矩阵变化时通知。

## 5. 更新与时间缩放

公开更新契约分为“配置面”和“回调面”：

| 接口 | 用途 |
|---|---|
| `IUpdatableSettings` / `IFixedUpdateableSettings` | `Enabled` 与 `UpdateOrder` 配置（数值越小越先） |
| `IUpdatable` | 外部逐帧更新回调 `Update(GameTime)` |
| `IFixedUpdatable` | 外部固定步更新回调 `FixedUpdate(GameTime)` |
| `IFixedUpdateable` | 已标记 `[Obsolete]` 的旧契约，新代码不要使用 |
| `ITimeScaling` | `TimeScale`、`TimeScaleMode` 与变更事件 |
| `ITimeScaleAware` | 节点链在组件更新前通知累计有效时间系数；音频/视频等独立时间轴据此同步或暂停 |

`TimeScaleMode`：`Multiply`（默认，自身与子树累乘）、`SelfOnly`（仅自身）、`Override`（重置子节点基准）、`Absolute`（忽略祖先缩放）。节点 `GetEffectiveTimeScale()` 返回当前有效系数；`NodeTree`/`SceneManager` 为驱动面，不应被外部直接调用。

## 6. 事件与对象池

- 节点事件 `Node.SubscribeEvent<T>` / `Node.FireEvent<T>` 以 `IEvent` 为约束；全局事件总线 `StoneEngine.Events.EventBus` 提供 `Subscribe<T>`（返回退订）、`Publish<T>` 及非泛型入口。
- `StoneEngine.Core.Pooling.ObjectPool<T>` 为线程安全泛型池；`IPoolable` 提供 `IsInUse`、`OnRentedFromPool`、`OnReturnedToPool`。`NodePoolingExtensions` 便于取出/归还节点子树。
- **需要存档的节点不要池化**：复用会改变身份与引用关系，破坏基于 `Guid` 的存档匹配。脚本/组件实例也不应把引擎 `Dispose` 当作可随意调用的 API，释放应走节点/场景移除链。

相关：[公开更新契约源码](../../src/Engine/StoneEngine.Core/UpdateContracts.cs)、[场景管理器](../../src/Engine/StoneEngine/SceneManager.cs)、[节点](../../src/Engine/StoneEngine/Nodes/Node.cs)。
