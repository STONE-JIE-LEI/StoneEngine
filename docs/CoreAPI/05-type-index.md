# Core API 类型索引

> 范围：`StoneEngine`（宿主与核心运行时）、`StoneEngine.Core`（契约与数据）、`StoneEngine.Runtime`（运行配置）三个程序集的**公开导出类型**；不含 `StoneEngine.Utils`、渲染/物理等可选功能模块与编辑器内部类型。
> 本页为导航索引，不替代签名参考；参数、默认值与语义以源码和 XML 文档注释为准。`internal` 驱动接口及 `Windows.Win32` P/Invoke 类型不在公开 API 范围内。

## 全局命名空间

| 类型 | 种类 | 说明 |
|------|------|------|
| `ResourceHelper` | static class | 资源加载工具（全局命名空间，避免全引擎到处 using）：按 URI 读取字节， 支持文件路径（绝对/相对）与嵌入资源（`res://Assembly/Name`、`res:Name`）。 |

## `StoneEngine`

| 类型 | 种类 | 说明 |
|------|------|------|
| `ColorExpansion` | static class | `Microsoft.Xna.Framework.Color` 的颜色取反扩展。 |
| `ConsumedInput` | sealed class | IConsumedInput 的默认实现。 |
| `DebugConsoleInputLayer` | class | 调试控制台输入层（Priority 100，最高优先级）。 |
| `EngineGame` | class | 引擎宿主基类：窗口、帧循环、场景栈、输入管线与服务注册。 |
| `EngineGameSaveExtensions` | static class | `StoneEngine.EngineGame` 的存档外观扩展：把 `StoneEngine.Core.ISaveSystem` 的取用与常用调用 收敛到宿主上，避免游戏代码到处写 `GetService<ISaveSystem>()`。 |
| `FixedStepAccumulator` | sealed class | 固定步长累积器（只含时间推进逻辑，不依赖图形设备，可在 ConsoleVerify 中直接断言）。 |
| `GameExitReason` | enum | 游戏退出原因。 |
| `GameLifecycleEventArgs` | struct | 游戏生命周期事件参数（Ticking/FixedTicking/Rendering 共用）。 |
| `GameLifecycleEventHandler` | delegate | 游戏生命周期事件的委托（无载荷）。 |
| `GameLifecycleEventHandler<T>` | delegate | 游戏生命周期事件的泛型委托（携带事件参数 `TEventArgs`）。 |
| `GamePadDevice` | class | 手柄输入设备：每帧采样 `Microsoft.Xna.Framework.Input.GamePad.GetState`（指定玩家槽）， 提供按钮按下/按住/释放与摇杆/扳机轴值查询（Y 轴已按 MonoGame 屏幕坐标取反）。 |
| `GamePlayerInputLayer` | class | 游戏玩家输入层（Name = "GamePlayer"，Priority 300，最低优先级，最后处理）。 |
| `GameServiceContainerExpansion` | static class | `Microsoft.Xna.Framework.GameServiceContainer` 的便捷扩展：覆盖式注册、按类型/实例查询存在性。 |
| `GameServiceLocator` | static class | 游戏服务定位器（静态门面）。 |
| `GameStartConfig` | sealed class | 游戏启动配置：在 `StoneEngine.EngineGame` 构造阶段（即“启动游戏前”）集中描述窗口与渲染参数， 取代引擎构造函数中写死的默认值。 |
| `GameTimeExpansion` | static class | `Microsoft.Xna.Framework.GameTime` 的便捷扩展：以秒为单位的帧间隔与累计时间。 |
| `GameWindowExpansion` | static class | `Microsoft.Xna.Framework.GameWindow` 的 Win32 便捷扩展。 |
| `IGameHost` | interface | 脚本与游戏逻辑可见的宿主门面（取代此前直接暴露 `StoneEngine.EngineGame` 的做法）。 |
| `IMEWindowHook` | sealed class | 窗口 IME 消息拦截器（进程内共享，同一窗口只子类化一次）。 |
| `Input` | static class | 全局静态输入门面；不按输入层消费过滤，分层查询请使用 InputPipeline。 |
| `InputAction` | class | 输入动作：把一个或多个物理输入（按键/轴 + 设备 + 缩放）绑定为语义化动作（如 "Jump"、"Horizontal"）。 |
| `InputBinding` | class | 输入绑定：键码 + 设备 + 值缩放 + 轴标记（X/Y）。 |
| `InputContext` | class | 输入上下文：一组语义输入动作（`StoneEngine.Core.IInputAction`）的集合。 |
| `InputLayer` | abstract class | InputLayer 抽象基类：提供过滤版输入查询方法（自动跳过已被高优先级层消费的输入）。 |
| `InputLayerKeyEventArgs` | sealed class | 键盘按键按下/松开事件参数（`KeyDown` / `KeyUp`）。 |
| `InputLayerMouseButtonEventArgs` | sealed class | 鼠标按钮按下/松开事件参数（`MouseDown` / `MouseUp`）。 |
| `InputLayerMouseMoveEventArgs` | sealed class | 鼠标移动事件参数（`MouseMove`）。 |
| `InputLayerMouseWheelEventArgs` | sealed class | 鼠标滚轮事件参数（`MouseWheel`）。 |
| `InputNeutralizer` | static class | 输入状态「中立化」：窗口失焦 / 被上层窗口遮挡时，把设备状态中的按键类量清零 （鼠标按钮 / 滚轮 / 键盘按键），鼠标位置保留。 |
| `InputPipeline` | class | 输入管线系统级组件（GameComponent）。 |
| `InputPipelineInitializer` | class | 输入管线桥接初始化器（与 RenderManagerInitializer / AudioSystemInitializer 同模式）。 |
| `InputSystem` | class | 默认输入系统实现：管理键盘/鼠标/手柄设备、输入上下文栈（栈顶为活动上下文）， 每帧采样设备并刷新活动上下文；同时把上下文中动作的 Pressed/Released 转发为全局 `StoneEngine.InputSystem.ActionTriggered` 事件。 |
| `KeyboardDevice` | class | 键盘输入设备：每帧采样 `Microsoft.Xna.Framework.Input.Keyboard.GetState`，提供 `StoneEngine.Core.InputCode` 统一寻址的按下/按住/释放与轴值查询，并暴露原始 `StoneEngine.KeyboardDevice.CurrentState` 供 UI 等使用。 |
| `MouseDevice` | class | 鼠标输入设备：每帧采样 `Microsoft.Xna.Framework.Input.Mouse.GetState`，提供位置/位移增量/滚轮值、 按键按下/按住/释放查询，以及 `StoneEngine.MouseDevice.SetPosition` 光标定位。 |
| `RenderHostMode` | enum | 渲染宿主模式：决定引擎如何组织每帧的绘制流程。 |
| `RoundedRectangleMask` | static class | GUI 圆角的像素级遮罩缓存。 |
| `Scene` | abstract class | 场景基类：节点树容器、生命周期与子场景组合。 |
| `SceneEnterEventArgs` | class | 场景进入事件参数，携带进入前的旧状态、是否重入，以及鼠标可见性/光标形状的「进入前快照」与「本场景声明的期望值」。 |
| `SceneEventArgs` | class | 场景状态变化事件参数，携带目标状态。 |
| `SceneManager` | sealed class | 场景集合与栈管理器：Push/Pop/Change/Goto、相机选举与帧驱动。 |
| `SceneManagerEventArgs` | class | 场景集合变化事件参数，携带相关场景。 |
| `SceneState` | enum | 场景生命周期状态。 |
| `SceneUnloadEventArgs` | class | 场景退出事件参数，携带卸载策略，以及本次退出时还原到的鼠标可见性 + 光标形状。 |
| `SpriteBatchExpansion` | static class | `Microsoft.Xna.Framework.Graphics.SpriteBatch` 的 2D 图元绘制扩展：提供调试/占位常用的几何绘制， 无需外部资源即可画矩形、填充矩形、线段、折线、圆/椭圆（描边与填充）、圆弧、多边形（描边与填充）、 曲线（Catmull-Rom 平滑曲线）与贝塞尔曲线（二次/三次/任意阶/连续多段）。 |
| `UnloadPolicy` | enum | 场景退出时的资源卸载策略。 |
| `ViewportAdapterMode` | enum | 视口适配模式：决定窗口宽高比与虚拟分辨率不一致时如何显示。 |

## `StoneEngine.Components`

| 类型 | 种类 | 说明 |
|------|------|------|
| `Component` | abstract class | 可挂载到节点的组件抽象基类，管理启用、初始化与场景生命周期。 |
| `ComponentCollection` | class | 组件集合：管理挂载到节点上的所有 `StoneEngine.Components.IComponent`。 |
| `ComponentCollectionEventArgs` | class | 组件集合变化事件参数，携带发生变化的组件。 |
| `DependsOnAttribute` | sealed class | 声明组件 A 依赖同节点上已存在组件 B。 |
| `DerivedNodeTag` | sealed class | 运行期派生产物标记：凡由引擎功能组件在运行时生成、**不应进入存档**的节点都携带此组件。 |
| `FrameTimer` | sealed class | 帧计时器：每 `StoneEngine.Components.Timer.Interval` 帧触发一次 `StoneEngine.Components.Timer.Tick`。 |
| `IColliderShape2D` | interface | 「可提供 2D 碰撞体世界几何」的组件契约（由 `RigidBody2D` 实现）。 |
| `IComponent` | interface | 组件通用契约。 |
| `RenderInterpolation` | static class | 物理/渲染帧间插值（opt-in，默认关）的全局状态机。 |
| `RequiredComponentAttribute` | sealed class | 表示组件具有不可被移除属性的特性。 |
| `SecondTimer` | sealed class | 秒计时器：每 `StoneEngine.Components.Timer.Interval` 毫秒触发一次 `StoneEngine.Components.Timer.Tick`。 |
| `TickEventArgs` | class | `StoneEngine.Components.Timer.Tick` 事件参数。 |
| `Timer` | abstract class | 计时器组件抽象基类。 |
| `TimerEventCallbackAttribute` | sealed class | 计时器事件回调特性：标注「可被编辑器纳入 `StoneEngine.Components.Timer` 回调清单」的方法。 |
| `TimerEventCallbackReflection` | static class | [TimerEventCallback] 的签名规则与检索（纯反射、无副作用，可控制台自检）。 |
| `Transform` | class | 节点必有且唯一的空间变换组件（位置、旋转、缩放、世界矩阵）。 |
| `TransformSaveParticipant` | sealed class | `StoneEngine.Components.Transform` 的存档参与者（无状态单例）：序列化本地位置 / 旋转 / 缩放。 |
| `UniqueComponentAttribute` | sealed class | 表示组件具有唯一属性的特性。 |
| `UpdateableComponent` | abstract class |  |

## `StoneEngine.Diagnostics`

| 类型 | 种类 | 说明 |
|------|------|------|
| `FrameProfiler` | sealed class | 极简帧性能采样器：订阅 `StoneEngine.EngineGame` 的 `Ticking / FixedTicking / Rendering` 事件， 逐帧累计并写入 `StoneEngine.Diagnostics.FrameProfiler.Window`。 |
| `FrameProfileSnapshot` | struct | 滚动窗口汇总后的性能快照（供性能面板/日志/诊断使用）。 |
| `FrameSample` | struct | 一帧的性能采样（纯数据，可在控制台回归中直接构造）。 |
| `FrameStatsWindow` | sealed class | 纯统计滚动窗口（无引擎依赖，便于无窗口断言）：环形保存最近 `StoneEngine.Diagnostics.FrameStatsWindow.Capacity` 帧样本并计算汇总。 |

## `StoneEngine.Events`

| 类型 | 种类 | 说明 |
|------|------|------|
| `EventBus` | static class | 全局事件总线：实现类型安全的消息发布/订阅（弱耦合通信）。 |
| `IEvent` | interface | 事件总线消息契约（标记接口）。 |

## `StoneEngine.Modules`

| 类型 | 种类 | 说明 |
|------|------|------|
| `EngineModuleRegistry` | static class | 可选模块的运行时注册表，按模块 ID 驱动生命周期。 |
| `IEngineModule` | interface | 可选引擎模块的运行时生命周期契约（服务注册、资源、场景钩子与 Tick）。 |

## `StoneEngine.Nodes`

| 类型 | 种类 | 说明 |
|------|------|------|
| `Node` | class | 场景树节点：身份、层级、时间缩放、组件宿主与事件。 |
| `NodeCollection` | class | 节点子集合：继承 `System.Collections.ObjectModel.Collection`，在插入/移除/清空时触发 `StoneEngine.Nodes.NodeCollection.Added` / `StoneEngine.Nodes.NodeCollection.Removed` 事件（NodeTree 与 Node 据此做订阅、初始化与卸载）。 |
| `NodeCollectionEventArgs` | class | 节点集合变化事件参数，携带相关节点。 |
| `NodeTree` | class | 节点树：以「根节点 + 子节点递归」组织场景对象，负责每帧递归更新/固定更新整棵子树， 并在遍历期间对节点的增删进行延迟排队（`StoneEngine.Nodes.NodeTreePendingMutation`）以保证遍历安全。 |

## `StoneEngine.Pooling`

| 类型 | 种类 | 说明 |
|------|------|------|
| `NodePoolingExtensions` | static class | 针对 Node 子树的对象池扩展方法，用于让场景代码从 ObjectPoolManager 中获取 / 归还节点， 并在必要时将节点自动挂到指定父节点下。 |

## `StoneEngine.Animation`

| 类型 | 种类 | 说明 |
|------|------|------|
| `AnimationEvent` | struct | 动画事件：在 Clip 的指定时间点触发的命名事件。 |
| `IScriptEventPayload` | interface | 事件回调 payload 的通用契约（task-7）： 让 SceneAssets 的 `ScriptEventMethodReflection.BuildArguments` 以泛型 + 本接口读取 `StoneEngine.Animation.IScriptEventPayload.ArgumentKind` / `StoneEngine.Animation.IScriptEventPayload.Argument`，而**不必在编译期引用具体 AnimationEvent 类型**。 |
| `ScriptEventArgumentKind` | enum | 事件回调的参数种类（对标 Unity AnimationEvent 的参数类型白名单）。 |

## `StoneEngine.Core`

| 类型 | 种类 | 说明 |
|------|------|------|
| `AudioCategoryName` | enum | 音频分类枚举，用于分类音量控制。 |
| `CameraStackBlendMode` | enum | 相机栈叠加方式：决定后一台相机如何叠到前一台的输出上。 |
| `Circle` | struct | 整数圆（圆心 + 半径）。 |
| `CircleF` | struct | 浮点圆（圆心 + 半径），`StoneEngine.Core.Circle` 的浮点精度版本。 |
| `ColliderOutline` | static class | 碰撞体轮廓生成纯算法（无 GPU / 无窗口依赖，全部可无头断言）。 |
| `ColorSpaceMode` | enum | 色彩工作流模式。 |
| `ConsoleLogBridge` | static class | 把既有的 `Console.WriteLine / Console.Error.WriteLine / System.Diagnostics.Trace` 输出 重定向进 `StoneEngine.Core.DebugLog`（按行缓冲，收到换行才产出一条日志），同时转发给原始 writer 以保留 stdout/stderr（自检/CI 仍能看到）。 |
| `DebugLog` | static class | 引擎级调试日志门面：任何程序集均可调用 `DebugLog.Info/Warn/Error/Debug` 输出日志。 |
| `EditorViewportModes` | static class | 编辑器视口模式名（功能节点通过 `StoneEngine.Core.IEditorNodePolicy` 声明）。 |
| `Ellipse` | struct | 整数椭圆（中心 + 两半轴）。 |
| `EllipseF` | struct | 浮点椭圆（中心 + 两半轴），`StoneEngine.Core.Ellipse` 的浮点精度版本。 |
| `EngineBottomAttribute` | sealed class | 引擎底层标注：标记「只能由引擎内部驱动链调用」的调用级成员。 |
| `EngineBottomCategory` | enum | 引擎底层能力类别（诊断分组用）。 |
| `EngineCollection<T>` | abstract class | 引擎数据集合基类：把「集合规范」的三条需求做成默认实现。 |
| `EngineCollectionChangedEventArgs<T>` | sealed class | 集合新增元素时的事件参数。 |
| `EngineCollectionClearedEventArgs<T>` | sealed class | 集合清空时的事件参数（携带清空前的快照）。 |
| `EngineCollectionReplacedEventArgs<T>` | sealed class | 集合替换元素时的事件参数。 |
| `EngineModuleCatalog` | static class | 引擎功能模块唯一清单：需要模块（渲染/脚本/资源管理）始终启用，其余模块可选。 |
| `EngineModuleDefinition` | sealed class | 一个引擎功能模块的定义。 |
| `EngineModuleIds` | static class | 引擎功能模块的稳定 ID（持久化到 .smgproj / game.json，不要改）。 |
| `EventCallbackAttribute` | sealed class | 事件回调特性：标注「可被编辑器纳入事件回调清单」的方法 （动画事件 AnimationEvent / 计时器回调等时间点触发的回调）。 |
| `GameExceptionInfo` | sealed class | 一次被全局异常守卫捕获的异常快照（供日志/弹窗/诊断消费）。 |
| `GamePadCode` | enum | 手柄按键与轴枚举。 |
| `GameServiceLifetime` | enum | 游戏服务的生命周期模式，决定服务实例的复用粒度。 |
| `GlobalExceptionGuard` | static class | 主循环异常捕获、诊断与通知守卫（不替代进程级崩溃处理）。 |
| `IAISystemInitializer` | interface | AI 系统桥接初始化器接口。 |
| `IAssetLoader<T>` | interface | 可插拔资产加载器契约（两阶段加载，线程安全设计）。 |
| `IAudioSystem` | interface | 音频系统核心接口。 |
| `IAudioSystemInitializer` | interface | 音频系统桥接初始化器接口。 |
| `ICamera2D` | interface | 2D 相机契约。 |
| `ICameraFactory` | interface | 相机工厂契约。 |
| `IConsumedInput` | interface | 每帧输入消费追踪器。 |
| `IEditorNodePolicy` | interface | 功能节点对编辑器的通用策略：视口模式、Transform 锁定、组件属性锁定。 |
| `IFixedUpdatable` | interface | 固定步长更新 · 外部兼容接口：见 `StoneEngine.Core.IUpdatable` 的同类说明。 |
| `IFixedUpdateable` | interface | 【兼容期保留】旧的固定步长契约（业务面 + 驱动面合体）。 |
| `IFixedUpdateableSettings` | interface | 固定步长更新的业务语义面：见 `StoneEngine.Core.IUpdatableSettings` 的同类说明。 |
| `IGameService` | interface | 游戏服务契约。 |
| `IImGuiInitializer` | interface | ImGui 子系统接线契约。 |
| `IImGuiSystem` | interface | ImGui 系统服务契约。 |
| `IInitializable` | interface | 表示为类约定初始化方法的接口（外部兼容面）。 |
| `IInputAction` | interface | 输入动作契约。 |
| `IInputContext` | interface | 输入上下文契约。 |
| `IInputDevice` | interface | 输入设备契约。 |
| `IInputLayer` | interface | 输入轮询层接口。 |
| `IInputPipeline` | interface | 输入管线接口：系统级 GameComponent，管理输入层的注册与每帧分发。 |
| `IInputPipelineInitializer` | interface | 输入管线桥接初始化器接口（与 IRenderManagerInitializer / IAudioSystemInitializer 同模式）。 |
| `IInputSystem` | interface | 输入系统契约。 |
| `IMarkableInvalidate` | interface | 标记「需要失效重算」的对象契约。 |
| `ImGuiFrameCallback` | delegate | ImGui 帧回调：在 ImGui 每帧 Begin/End 之间调用，绘制 UI。 |
| `InputActionEventHandler` | delegate | 输入动作「按下」事件的委托（无载荷）。 |
| `InputActionEventHandler<T>` | delegate | 输入动作事件的泛型委托（携带事件参数 `TEventArgs`）。 |
| `InputActionEventHandler<T1,T2>` | delegate | 输入动作事件的泛型委托（携带发送者与事件参数）。 |
| `InputCode` | enum | 统一输入键码。 |
| `InputContextEventArgs` | class | 输入上下文注册/注销事件参数，携带发生变化的动作。 |
| `InputContextEventHandler` | delegate | 输入上下文状态变化事件的委托。 |
| `InputDeviceContainer` | class | 输入设备集合容器。 |
| `InputSnapshot` | struct | 单帧输入快照：包含当前帧与上一帧的设备原始状态。 |
| `IParticleSystemInitializer` | interface | 粒子总系统初始化器桥接接口：宿主注册后由 `EngineGame.InitializeComponents` 消费， 创建并挂载全局 `ParticleWorld` 组件。 |
| `IPhysicsControllerInitializer` | interface | 物理系统桥接初始化器接口。 |
| `IRenderManager` | interface | 渲染管理器契约。 |
| `IRenderManagerInitializer` | interface | 渲染管理器桥接初始化器接口。 |
| `IResourceManager` | interface | 统一资源管理器契约。 |
| `IResourceManagerInitializer` | interface | 资源管理器接线契约。 |
| `ISaveMigration` | interface | 存档版本迁移契约。 |
| `ISaveMigrationContext` | interface | 版本迁移上下文：`StoneEngine.Core.ISaveMigration.Migrate` 收到的「读出存档模型」受控改写视图。 |
| `ISaveParticipant` | interface | 可存档参与者契约。 |
| `ISaveReader` | interface | 存档读取抽象。 |
| `ISaveSystem` | interface | 存档系统契约。 |
| `ISaveSystemInitializer` | interface | 存档系统桥接初始化器。 |
| `ISaveTargetProvider` | interface | 允许 `StoneEngine.Core.ISaveParticipant` 自声明它负责序列化的目标对象类型， 供存档系统的自动发现机制关联「参与者 ↔ 被存档对象类型」。 |
| `ISaveWriter` | interface | 存档写入抽象。 |
| `IScenePropertyInlineEditable` | interface | 标记接口：当该类型作为 `StoneEngine.Core.ScenePropertyAttribute` 序列（`List<T>`/`T[]`）的元素时， 允许检查器内联展开编辑其成员（每个元素一棵可折叠子树）。 |
| `IScenePropertyRangeProvider` | interface | 节点/组件可以为自己的数值属性提供动态取值范围（覆盖 `[SceneProperty(Min/Max)]` 的静态值）。 |
| `IScriptSystem` | interface | 脚本系统契约。 |
| `IScriptSystemInitializer` | interface | 脚本系统接线契约。 |
| `ITimeScaleAware` | interface | 时间缩放感知接口：由节点更新链在每帧调用组件的 Update 之前通知其累计有效时间缩放， 供「本地时间轴」与引擎 GameTime 解耦的对象（视频/音频播放器等）同步速度。 |
| `ITimeScaling` | interface |  |
| `ITriggerSystemInitializer` | interface | 触发器系统桥接初始化器接口。 |
| `IUniversalComponent` | interface | 通用组件标记：不受节点 `StoneEngine.Core.OnlyAcceptComponentAttribute` 白名单限制， 可挂载到任意节点（如 Transform、ScriptComponent）。 |
| `IUpdatable` | interface | 逐帧更新 · 外部兼容接口：脚本 / 游戏代码的自定义组件实现它即可被引擎驱动， 与引擎内部组件的行为完全一致（同样参与 UpdateOrder 排序、同样受 Enabled 控制）。 |
| `IUpdatableSettings` | interface | 逐帧更新的业务语义面（外部可自由读写）：控制"自己的组件是否参与逐帧更新、 按什么顺序参与"。 |
| `IUsableContent` | interface | 需要加载/卸载 GPU 内容（纹理、字体、Effect 等）的对象契约。 |
| `IWorldBoundsProvider` | interface | 本地空间拾取包围盒提供者：让"没有 Sprite 的节点"（最典型的是 `TileMap`）也能被编辑器视口 正确拾取与框选。 |
| `KeyCode` | enum | 键盘按键枚举（与 `StoneEngine.Core.InputCode` 键盘段一一对应，单独列出便于强类型键盘键位）。 |
| `LogEntry` | sealed class | 一条日志记录（`StoneEngine.Core.DebugLog` 环形缓冲的元素，面板快照读取）。 |
| `LogLevel` | enum | 日志级别（控制台面板按级别着色与过滤）。 |
| `MathUtil` | static class |  |
| `MouseButton` | enum | 鼠标按键枚举（用于输入消费追踪）。 |
| `MouseCode` | enum | 鼠标按键与轴枚举。 |
| `NodeGuid` | static class | 骨架节点的稳定身份工具：由「作用域 + 键」确定性地派生 Guid。 |
| `OnlyAcceptComponentAttribute` | sealed class | 节点只接受指定类型组件的白名单约束。 |
| `PointEx` | static class | `Microsoft.Xna.Framework.Point`的拓展工具集 |
| `Polygon` | struct | 整数多边形（顶点数组）。 |
| `PolygonF` | struct | 浮点多边形（`Microsoft.Xna.Framework.Vector2` 顶点数组），`StoneEngine.Core.Polygon` 的浮点精度版本。 |
| `PostProcessingEffectEntry` | sealed class | 一条后处理效果配置：内置效果参数或 .ppef 引用 + 覆盖参数。 |
| `PostProcessingEffectKinds` | static class | 后处理效果条目的种类稳定键（写入工程/game.json，不要随意改名）。 |
| `PostProcessingSettings` | sealed class | 工程级后处理链配置（编辑器保存到 .smgproj；F5 写入 game.json）。 |
| `RectangleF` | struct | 浮点精度矩形（与 MonoGame `Microsoft.Xna.Framework.Rectangle` 等价，但分量使用 `System.Single`）。 |
| `RenderingSettings` | sealed class | 渲染基础设施的引擎级开关（色彩空间 / HDR / 模板 / 相机栈）。 |
| `RenderingSettingsSnapshot` | sealed class | `StoneEngine.Core.RenderingSettings` 的可序列化快照：工程（.smgproj）与构建清单（game.json）共用。 |
| `RenderManagerEventArgs` | class | 渲染管理器「一帧渲染完成」事件参数，携带本帧使用的 `StoneEngine.Core.RenderManagerEventArgs.SpriteBatch`。 |
| `RenderResolutionMath` | static class | 渲染分辨率纯计算规则（task-20）：把「实际窗口/表面尺寸 + 用户配置」换算成世界层离屏 RT 的内部分辨率。 |
| `ResourceContext` | class | 加载上下文：传递给 `StoneEngine.Core.IAssetLoader` 的 uri / 基目录 / 程序集 / GraphicsDevice。 |
| `ResourceHandle<T>` | sealed class | 资产句柄：包裹一次 `StoneEngine.Core.IResourceManager.Load` 的结果。 |
| `SaveBackpatch` | struct | 一条延迟回填条目（Phase B 执行）。 |
| `SaveCompletedEventArgs` | sealed class | 保存成功事件参数。 |
| `SaveContext` | sealed class | 存档运行时上下文。 |
| `SaveFailedEventArgs` | sealed class | 保存失败事件参数。 |
| `SaveJobStatus` | sealed class | 保存作业状态快照（供 UI 显示进度与错误）。 |
| `SaveMetadata` | sealed class | 一次存档的游戏元数据（供读档界面展示）。 |
| `SaveParticipantBase` | abstract class | 无状态存档参与者基类，声明类型键、顺序、目标类型及读写实现。 |
| `SavePhase` | enum | 存档处理阶段。 |
| `SaveSlotInfo` | sealed class | 槽位信息（枚举结果）。 |
| `SceneActionAttribute` | sealed class | 组件行为 / 编辑功能入口：把"组件上可做的一件事"声明成元数据， 由编辑器按依赖条件决定入口的显示，并在点击时分派（立即执行 / 打开对话框）。 |
| `SceneActionDependencyResult` | struct | 依赖判定结果（纯函数产物）。 |
| `SceneActionInfo` | sealed class | `StoneEngine.Core.SceneActionAttribute` 的元数据快照（发现结果的不可变视图）。 |
| `SceneActionKind` | enum | 编辑功能入口的两种形态（`StoneEngine.Core.SceneActionAttribute.Kind`）。 |
| `SceneActionReflection` | static class | 编辑功能的发现、排序、依赖判定与调用（全部可无窗口验证的纯逻辑）。 |
| `SceneMethodAttribute` | sealed class | 场景方法特性（对标 `StoneEngine.Core.ScenePropertyAttribute`）：声明组件内可被编辑器检查器直接调用 的方法。 |
| `SceneMethodInfo` | sealed class | 一个已声明的场景方法（反射 + 元数据快照，供检查器按钮列表消费）。 |
| `SceneMethodReflection` | static class | 场景方法的反射收集与调用（检查器与自检共用）。 |
| `ScenePropertyAssetType` | enum | 场景属性引用的资源类型（约定）：string 属性标注后，检查器按此分类 从工程资产目录过滤可选资源（纹理/音频/TileMap/Json/Font）。 |
| `ScenePropertyAttribute` | sealed class | 标记组件的 public 属性为「可被场景资产/属性检查器读写」。 |
| `ScenePropertyEnabledWhen` | static class | `StoneEngine.Core.ScenePropertyAttribute.EnabledWhen` 的值比较器（Inspector 与测试共用）。 |
| `ScenePropertyFlags` | static class | `[Flags]` 枚举的「面板编辑」元数据：把位掩码枚举拆成一组可切换的选项， 供编辑器 Inspector 绘制多选控件（单选 Combo 无法表达组合值）。 |
| `ScenePropertyInfo` | sealed class | 单个 `StoneEngine.Core.ScenePropertyAttribute` 标注属性的元数据快照（Inspector / 场景序列化共用）。 |
| `ScenePropertyReflection` | static class | 组件可编辑属性反射助手：枚举 `StoneEngine.Core.ScenePropertyAttribute` 标注的 public 属性。 |
| `ScriptBoundaryGuard` | static class | 脚本底层边界运行期守卫：观测「脚本主动回调到底层调用级入口」的行为并记录上报。 |
| `ScriptCompileError` | sealed class | 脚本编译 / 沙箱校验错误信息（DTO，纯数据，跨程序集传递）。 |
| `ScriptReloadResult` | sealed class | 脚本重载结果（DTO，纯数据，跨程序集传递）。 |
| `ScriptViolation` | sealed class | 脚本越界记录（底层成员被脚本主动触发的观测数据）。 |
| `Size2` | struct | 整数尺寸（宽/高）。 |
| `Size2F` | struct | 浮点尺寸（宽/高）。 |
| `TimeScaleMode` | enum |  |
| `TonemapMode` | enum | 输出端色调映射曲线（仅线性/HDR 模式生效）。 |
| `Vector2Ex` | static class | `Microsoft.Xna.Framework.Vector2` 的扩展工具集（叉积、分量相减等纯函数）。 |
| `Vector3Ex` | static class | `Microsoft.Xna.Framework.Vector3` 的扩展工具集。 |

## `StoneEngine.Core.Pooling`

| 类型 | 种类 | 说明 |
|------|------|------|
| `IPoolable` | interface | 对象池元素契约。 |
| `ObjectPool<T>` | class | 通用泛型对象池。 |
| `ObjectPoolManager` | sealed class | 全局对象池管理器（单例 + 类型字典）。 |
| `PooledObjectAttribute` | sealed class | 标记一个类型默认使用对象池创建，并可提供池化参数。 |
| `PoolStats` | sealed class | 对象池运行时统计快照。 |

## `StoneEngine.Runtime`

| 类型 | 种类 | 说明 |
|------|------|------|
| `BuildProfile` | sealed class | 工程构建配置（M1 第一版）：构建元数据与输出策略。 |
| `DistributionMode` | enum | 分发方式。 |
| `EngineSettings` | sealed class | 工程级引擎运行配置。 |
| `EngineSettingsApplier` | static class | 引擎级组件配置的捕获、应用与草稿读写。 |
| `EngineSettingsTarget` | sealed class | 一个可配置的 EngineGame 组件及其可编辑属性。 |
| `GameProjectManifest` | sealed class | 独立运行输出目录的入口描述（`game.json`）。 |
| `GameProjectValidationResult` | sealed class | 独立运行输出目录的校验结果（错误 = 不能启动；警告 = 可启动但需关注）。 |
| `GameProjectValidator` | static class | 校验一个已构建的独立运行输出目录：宿主文件、入口场景、组合场景图、资产清单、脚本目录、着色器产物。 |
| `GameWindowSettings` | sealed class | 独立运行游戏的窗口设置（初始窗口大小 + 窗口行为）。 |
| `RuntimeHost` | class | 运行时宿主：引擎进程的统一入口。 |
| `ScriptedInputScript` | sealed class | Player 脚本化输入时间线（`--input-script`）：按帧注入鼠标位置/左键， 用于无人值守验证「UI 点击 → [EventCallback]」端到端链路。 |
| `ScriptPackagingMode` | enum | 脚本构建模式。 |

## `StoneEngine.Runtime.Launchers`

| 类型 | 种类 | 说明 |
|------|------|------|
| `CustomLauncher<T>` | sealed class | 自治模式启动器：运行由调用方提供的（或按需构造的）`StoneEngine.EngineGame` 子类实例， 由开发者自行掌控生命周期，不自动加载任何 `IModule`。 |
| `IGameLauncher` | interface | 游戏启动器契约。 |
