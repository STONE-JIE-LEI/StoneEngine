# 02. 核心模型：Node / Component / Scene

引擎实体模型是 **Node 树 + Component 组合**（非 ECS）：树负责层级、空间与生命周期，组件承载渲染、物理、音频等行为。公开 C# 签名与扩展示例见 [CoreAPI：运行时生命周期](../CoreAPI/01-runtime-lifecycle.md)。

## Node

- `Guid`：**不可变身份**。无参构造时生成，可用 `new Node(Guid)` 注入（存档/稳定身份使用），`Id` 是可自定义的 `long`，`Name` 用于显示/路径查找，三者不要混用。
- 父子关系：`AddChild`、`AddChild(path, child)`、`InsertChild`、`RemoveChild`、`RemoveSelf`、`GetParent`、`GetChildren()`/`ChildCount`/`GetChildAt`、`GetPath()`。集合读取返回**快照**，不能在外部拿到内部可变集合。
- 场景关系：`OwnerScene` 表示所属场景；`Parent`、`GetRoot()` 查询层级。子树挂入场景时递归绑定 `OwnerScene`。
- 状态：`Enabled`、`UpdateOrder`、`TimeScale`、`TimeScaleMode`；变更通过 `EnabledChanged`、`UpdateOrderChanged`、`TimeScaleChanged` 等通知。
- 组件：`AddComponent<T>()`、`AddComponent(instance)`、`GetComponent<T>()`、`GetComponents<T>()`、`HasComponent<T>()`、`RemoveComponent(...)`、`ComponentCount`。数组与集合均为快照。
- 场景外静态查找糖：`Node.Find(scene, path)`、`FindByName`、`FindById`、`FindByGuid`、`All`、`Count`、`Create`、`Attach`、`ForEach`；常用实例入口等价于 `Node.GetPath`/`Scene.FindNode*`。
- 事件：`SubscribeEvent<T>(handler)`（返回 `IDisposable` 退订句柄）与 `FireEvent<T>(e)`，约束 `T : IEvent`；全局事件总线见 `StoneEngine.Events.EventBus`。
- `Transform`：**每个节点必有且唯一**的组件，不继承 `Component`，只实现 `IComponent` 与 `IUniversalComponent`；遍历通用组件时不要假设它一定是 `Component` 子类。提供 2D/3D 位置、旋转、缩放、世界矩阵与局部/世界坐标转换。

## Component 与对象生命周期

`IComponent` 是挂载契约；通用组件可继承 `Component`。`Component` 提供 `Enabled`、`MountNode`、`Name`、`UserTag`、`Tag`、`EnabledChanged`、`Disposed`，以及可覆写的 `InitializeCore`、`LoadContentCore`、`UnloadContentCore`、`OnEnable`、`OnDisable`、`OnEnteredSceneOwner`、`Disposing`。**引擎驱动链调用这些钩子，业务代码不要手工调用初始化/销毁来绕过生命周期**。

**挂载顺序自由（延迟初始化队列）**：

| 挂载时机 | 行为 |
|---|---|
| 节点已在 `OwnerScene` 中，再 `AddComponent` | 按挂载链顺序补齐初始化、内容加载、进入场景通知 |
| 先 `AddComponent`，后把节点/子树挂入场景 | 进入待初始化队列；节点获得 `OwnerScene` 后统一补齐 |
| 组件在节点禁用或场景尚未激活时加入 | 仍完成结构挂载；`Enabled=false` 会被保留，不能由初始化逻辑强制改回 true。`OnEnable` 只在可用且启用时触发 |

- 组件初始化是“一次”语义：`SceneOwnerNotificationSent` 等状态用于防止子树重复挂载导致 `OnEnteredSceneOwner` 重复触发。
- `OnEnable`/`OnDisable` 管理组件启停副作用（暂停/恢复、订阅/退订等）；`EnabledChanged` 也会由外部设置触发。`OnDisposed`/`Disposing` 是移除链的清理时机。
- `UpdateableComponent` 已实现逐帧与固定步驱动面；子类覆写 `protected UpdateCore(GameTime)` / `FixedUpdateCore(GameTime)`。直接继承 `Component` 的外部组件也可实现公开的 `IUpdatable` / `IFixedUpdatable`。
- `[UniqueComponent]` 禁止同节点重复挂载（可按 `TargetNodeType` 限定），`[RequiredComponent]` 禁止移除（`Transform` 即如此）。`[DependsOn]` 在缺少所需组件时输出诊断，帮助纠正挂载顺序；它不做自动补组件。
- `Node.ClearComponents()` 是结构重建专用入口，不校验必需组件；普通业务不要用。
- 销毁只能通过移除链：`Scene.Nodes.Remove`/`Scene.RemoveNode`、`Node.RemoveComponent`、`SceneManager.RemoveScene/ClearScenes`。`Dispose` 不是公开的任意调用入口。

## Scene 生命周期

```text
Uninitialized → Initializing → Active ↔ Frozen / Wait → Exiting → Unloaded
```

- 初始化/内容钩子：`InitializeCore`、`LoadContentCore`、`UnloadContentCore`；生命周期事件：`Initialized`、`ContentLoaded`、`ContentUnloaded`、`Entering`、`Entered`、`Exiting`、`Exited`、`StateChanged`。
- 场景由 `SceneManager` 激活时才执行初始化/加载；根场景与子场景均有生命周期。`Exit(UnloadPolicy)` 的三种策略：
  - `KeepInMemory`：保留内容，便于重新进入；
  - `UnloadContent`：默认，退出并卸载内容；
  - `DestroyImmediately`：退出并立即销毁，之后不可再作为活动场景。
- `Freeze`/`Unfreeze` 用于主动暂停，`SetWait` 用于 `Push` 后让下层等待；状态向子场景传播，节点树跳过被冻结/禁用的更新。**ESC 暂停需要冻结子场景时用递归冻结，而不是只改根场景标志。**
- **活动 ≠ 可见**：`IsActive`/`ActiveSubScene` 描述更新语义；`IsParticipatingInDisplay`/`VisibleSubScene` 描述显示语义（活动、冻结、等待均可参与显示）。清屏色、后处理等视觉属性按显示语义解析：
  - `ScreenClearColor` 为 `Color?`，`null` 表示继承；
  - `EffectiveScreenClearColor` 沿 `VisibleSubScene` 取最深有效值，全无则黑色。
- 身份：`Id`/`Name`/`Tag` 与 `SaveIdentity` 不同。`SaveIdentity` 默认是类型全名，**同类型的多个存档实例必须重写**；`SkeletonGuid(key)` 从场景身份与 key 派生稳定 Guid，使代码骨架与存档覆盖相匹配。
- 节点树集合 API 归位到场景/节点自身：`Scene.GetNodes/FindNode*/CreateNode/AddNode/RemoveNode/ForEachNode/ClearNodes/SetRoot` 返回快照或执行语义变更；`Scene.Nodes` 不是公开字段。

## 场景管理

`SceneManager` 是带历史栈的场景集合：

- `Push` 叠加并冻结下层（`Wait`），`Pop` 退出栈顶（`KeepInMemory`）并恢复下层；历史栈不足两层时 `Pop` 返回 `false`。
- `Change` / `Goto` 做替换式切换并清空其它历史场景；`Goto` 的目标必须已加入集合。`AddScene` 只入集合不激活。
- `RemoveScene` / `ClearScenes` 走退出链；不要调用 `ICollection<Scene>` 的显式集合方法绕过导航和历史栈。
- `Scenes.SceneChanged` 只属于一个栈；编辑器会话切换栈时使用 `EngineGame.SceneStackChanged`。
- `ActiveCamera`、`CameraOverride`、`EnumerateStackCameras` 处理主相机选举与多相机栈，详见 [03 渲染](03-rendering.md)。

## 时间缩放

`Node.TimeScale` 与 `TimeScaleMode` 沿树累乘/覆盖/自用/绝对；场景与子场景也各自有 `TimeScale`。驱动链把累计有效因子作用到 `GameTime`，并在组件更新前通知 `ITimeScaleAware.OnEffectiveTimeScale`。本地时钟对象（如视频/音频）不能只依赖 `GameTime` 自动变速，应实现该接口并正确处理 ≤ 0 的暂停语义。`GetEffectiveTimeScale` 返回节点当前有效系数。

## 更新契约与可见性

- 业务配置：`IUpdatableSettings` / `IFixedUpdateableSettings`（`Enabled`、`UpdateOrder`）为公开可读写面。
- 外部回调：`IUpdatable` / `IFixedUpdatable` 为公开兼容面，自定义组件可实现；`IFixedUpdateable` 已标记 `[Obsolete]`，新代码改用 `IFixedUpdatable`。
- 内部驱动：`IUpdatableDriver`、`IFixedUpdateDriver`、`IInitializableDriver`、`IEngineDisposable` 是 `internal`。脚本看不到类型、具体组件也调不到显式接口方法，这是 C# 可见性保证，不靠运行时扫描。
- `[EngineBottom]` 只是文档标注 + `ScriptBoundaryGuard` 运行期诊断观测，不阻断执行；不要把它理解为安全沙箱。

## 对象池

- `StoneEngine.Core.Pooling.ObjectPool<T>` 线程安全，支持构造/借还钩子、预热与空闲上限。`IPoolable` 提供 `IsInUse`、`OnRentedFromPool`、`OnReturnedToPool`；`NodePoolingExtensions` 帮助借还节点子树并挂到父节点。
- **需存档的节点不要池化**：复用导致 `Guid`/身份与外部引用失效，破坏“按稳定身份匹配/覆盖”的存档语义。`DerivedNodeTag` 是另一个方向：运行时派生节点不参与存档，采集时跳过整棵子树。

## 与存档、资源的关系

- 加载是**覆盖语义**：场景代码先建立骨架节点（稳定 `Guid` 或 `SkeletonGuid`），存档按身份匹配并回填字段；缺失实体才创建。派生节点（碰撞体/事件区/生成对象）由功能组件根据地图数据重建，不写入存档。
- 资源通过引用计数管理：组件在进入场景/加载内容时取得引用，卸载/销毁时对称释放；同步/异步加载与 `IResourceManager` 见 [14-resources.md](14-resources.md)。
- 存档格式、引用回填与组件参与方式见 [13-save-system.md](13-save-system.md)。
