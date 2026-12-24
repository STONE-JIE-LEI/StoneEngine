# 元数据、数据与诊断 API

本页整理跨模块复用的元数据特性、几何与设置数据、日志/异常/性能诊断。它们大多由引擎与编辑器共同读取，因此在 Core 中保持无重依赖。

## 1. 场景与编辑元数据

### `[SceneProperty]`

`StoneEngine.Core.ScenePropertyAttribute` 标注 public 属性，使 `StoneEngine.SceneAssets` 与编辑器 Inspector 能识别、序列化、校验和编辑。关键选项：

| 属性 | 用途 |
|---|---|
| `Label`、`Category`、`Order`、`HoverTip` | 检查器显示名、分组、排序与 `(?)` 帮助 |
| `Min`、`Max`、`Step` | 数值范围与步进（仅数值类型生效） |
| `AssetType` | 将 string 属性按资产类型筛选（`Texture`、`Audio`、`Video`、`TileMap`、`Json`、`Gui`、`Font`、`Animation`、`Sepa`、`StateMachine`、`Script`、`Shader`、`TimerCallback`、`EventCallback`、`CanvasShape`、`NavGrid`、`AIStateMachine`、`Skeleton`） |
| `EnabledWhen` | 简单条件联动：`Prop == Value` / `Prop != Value`，支持枚举短名/带类型名、bool、数值和 `null`；不满足时只读显示 |
| `SyncProperties` | 某属性 setter 连带修改其它属性时，让编辑器把实时组件的新值同步回文档（仅编辑器写入路径生效，一层） |
| `GetterMethod` / `SetterMethod` | 通过 public 方法读取/写入没有 setter 的属性的值 |

反射发现使用 `ScenePropertyReflection`，本页不重复其支持类型白名单。相关接口：`IScenePropertyInlineEditable`（检查器自绘编辑）、`IScenePropertyRangeProvider`（动态范围）；两者用于需要自定义编辑体验的组件。

### 方法与操作入口

| 元数据 | 目标 | 约束 |
|---|---|---|
| `[SceneMethod]` | public 实例无参方法，检查器可一键执行 | 通过 `SceneMethodReflection` 发现；不能带参、静态或泛型 |
| `[SceneAction]` | 编辑期功能入口，可声明依赖并支持对话框形态 | `SceneActionKind.Invoke` / `OpenDialog`；`RequiresAnyOf` 是组件类型全名数组（OR 语义），可配置提示/补齐；`Optional` 时缺依赖直接隐藏 |
| `[EventCallback]` | 可被动画/GUI/触发器事件选择的方法 | public 实例、非泛型、0 或 1 个参数；参数限 `int`、`float`、`string`、`Node`、`AnimationEvent`（脚本侧对应脚本事件载荷） |
| `[TimerEventCallback]` | 计时器回调方法 | 固定 `void (object? sender, TickEventArgs e)` 形状；用于 `Timer` 事件通道 |

`SceneActionReflection` 提供 `GetActions`、`TryInvoke`、`EvaluateDependencies`；`TimerEventCallbackReflection` 统一校验与查找规则。编辑器可能根据签名/特性过滤；运行时代码也应校验方法存在，避免资产指向已删除方法。

### 组件与节点约束

- `[UniqueComponent(TargetNodeType = ...)]`、`[RequiredComponent(TargetNodeType = ...)]`：见 [组件约束](01-runtime-lifecycle.md#component-与组件约束)。
- `[DependsOn(type, isSoftDependency)]`：同上。
- `[OnlyAcceptComponent]` 与 `IUniversalComponent`：将组件挂载限制在特定宿主/通用标记；`TargetNodeType` 可按节点类型收窄。
- `[EngineBottom(category, reason)]`：文档与诊断标注，不阻止执行。真正不能外部调用的驱动接口是 `internal`；`ScriptBoundaryGuard` 只在脚本触发底层入口时记录观测。
- `IEditorNodePolicy`、`EditorViewportModes`：节点对编辑器的视口与锁定策略，不影响运行行为。

## 2. 几何与数学值类型

以下值类型使用整数或单精度坐标，不依赖渲染模块，可在无图形设备环境中使用：

| 类型 | 内容 |
|---|---|
| `Size2`、`Size2F` | 二维尺寸（整数/浮点） |
| `RectangleF` | 浮点矩形；与 MonoGame `Rectangle` 互操作 |
| `PointEx` | 点辅助计算 |
| `Circle`、`CircleF` | 圆与浮点圆；包含相交/包含/边界框/膨胀等几何运算 |
| `Ellipse`、`EllipseF` | 椭圆与浮点椭圆；包含几何属性、相交/偏移/缩放/距离等 |
| `Polygon`、`PolygonF` | 多边形及浮点版本 |
| `ColliderOutline` | 像素 alpha 轮廓 → 凸包 → 简化 → 归一化，生成碰撞体轮廓的纯算法 |
| `Vector2Ex`、`Vector3Ex`、`MathUtil` | 向量与数学辅助 |
| `RoundedRectangleMask` | GUI 圆角覆盖率遮罩缓存（宿主程序集） |

几何 struct 的可选方法以源码签名为准；不要假定渲染模块的 `Rectangle` 扩展与 Core 的浮点矩形相同。

## 3. 设置快照与解析

- `RenderingSettings.Current`：全局渲染配置（工作流、HDR、后处理开关等）；`RenderingSettingsSnapshot` 用于可序列化保存/恢复。
- `RenderResolutionMath.Compute(surface, mode, scale, fixedHeight)`：按虚拟/表面尺寸计算世界层实际渲染分辨率；相关枚举与设置见 `RenderingSettings.cs`。
- `PostProcessingSettings`、`PostProcessingEffectEntry`、`PostProcessingEffectKinds`：后处理链配置和效果种类。
- `EngineSettings`、`GameWindowSettings`、`BuildProfile`、`GameProjectManifest`、`GameProjectValidator`：运行配置与 `game.json`/构建元数据，位于 `StoneEngine.Runtime`（非 Core 契约）。`GameWindowSettings.VirtualWidth/Height` 是只读派生兼容属性；当前窗口尺寸同时是虚拟分辨率，独立渲染分辨率由 `RenderingSettings` 控制。

这些设置对象通常由编辑器或清单应用，游戏运行期修改 `RenderingSettings.Current` 需考虑已创建的 RenderTarget/Effect 状态；需要跨帧一致性的代码应在初始化前应用并保存快照。

## 4. 日志与异常

### `DebugLog`

`StoneEngine.Core.DebugLog` 提供 `Info` / `Warn` / `Error` / `Debug` 等日志入口，写入有界环形缓冲，编辑器控制台按帧读取快照；同时桥接 `Console` 与 `Trace` 输出。适用于引擎/模块的无 UI 依赖诊断，不用于游戏玩法对话或资产文本输出。

### `GlobalExceptionGuard`

`GlobalExceptionGuard.Capture(exception, source, context?)` 会规范化 `TargetInvocationException`/单内层 `AggregateException`，记录到日志/最近异常（最多 64 条），触发 `ExceptionCaptured`，并返回 `GameExceptionInfo`。`InstallGlobalHandlers()` 安装 `AppDomain.UnhandledException` 与 `TaskScheduler.UnobservedTaskException` 兜底（幂等）。

它适合包裹**主循环与 UI 帧**，`EngineGame.CatchLoopExceptions` 默认开启。它不使进程对任意非主线程崩溃免疫，也不代替显式错误处理；订阅者必须自行捕获异常，避免在异常处理路径二次崩溃。`LastLogPath` 指向临时日志，重启不保证保留。

## 5. 性能与诊断

- `FrameProfiler`（`StoneEngine.Diagnostics`）只订阅宿主 `Ticking`/`FixedTicking`/`Rendering` 事件，须显式创建；默认不挂载即零采样开销。
- `FrameStatsWindow`、`FrameProfileSnapshot`、`FrameSample` 为纯数据/统计窗口，可在控制台测试中直接使用。
- `FixedStepAccumulator`：见 [固定步长](01-runtime-lifecycle.md#固定步长)；`DroppedFixedStepCount` 用于发现持续掉帧或单帧工作量过大。
- `EngineGame.RenderedFrameCount`、`InactiveRepaintCount` 用于验证渲染循环是否实际推进；不要用它判断场景逻辑更新。

## 6. 委托事件与回调命名

核心事件类型均为普通 .NET `event`：

- 生命周期：`EngineGame.Ticking/FixedTicking/Rendering` 使用 `GameLifecycleEventHandler<T>`，参数包含 `GameTime`、`FramesPerSecond`、`FrameCount`，可选 `Duration`、`MemoryUsage`、`UserData`。
- 场景：`Scene` 的 `Initialized/ContentLoaded/Entering/Entered/Exiting/Exited`、`SceneManager.SceneChanged`、`EngineGame.SceneStackChanged`。
- 输入：动作的 `Pressed/Released`、上下文事件、层输入事件（见 [输入系统](../CodeWiki/04-input.md)）。
- `IDisposable` 退订令牌：`Node.SubscribeEvent<T>`、`EventBus.Subscribe<T>`、部分模块事件。长期存活的订阅者必须在对象销毁/会话结束时退订。

相关源码：[元数据特性](../../src/Engine/StoneEngine.Core/ScenePropertyAttribute.cs)、[异常守卫](../../src/Engine/StoneEngine.Core/GlobalExceptionGuard.cs)、[性能数据](../../src/Engine/StoneEngine/Diagnostics/FrameProfiler.cs)。
