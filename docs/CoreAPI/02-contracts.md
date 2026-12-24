# 核心契约与服务接线

本页汇总 `StoneEngine.Core` 中面向游戏代码和可选模块的稳定契约。实现类通常位于对应功能程序集，Core 只持有接口与 DTO，从而避免反向依赖。

## 1. 服务注册模型

### 1.1 宿主生命周期服务：`Services` + `I*Initializer`

`EngineGame` 继承 MonoGame `Game`，其 `Services` 是原生 `GameServiceContainer`。子系统在游戏构造函数中注册初始化器，宿主 `InitializeComponents()` 在启动期按固定顺序调用 `Initialize(object game)`。

```csharp
// 在自定义 EngineGame 构造函数中：以接口为键注册初始化器
Services.AddService(typeof(IRenderManagerInitializer), new RenderManagerInitializer());
Services.AddService(typeof(IAudioSystemInitializer), new AudioSystemInitializer());

// 运行期按契约取服务
IRenderManager? renderer = GetService<IRenderManager>();
IAudioSystem? audio = Services.GetService(typeof(IAudioSystem)) as IAudioSystem;
```

实际游戏/Player 的接线由模块配置决定；不要假定未启用模块的初始化器已注册。结构性的初始化器一览：

| 契约 | 实现位置（典型） | 用途 |
|---|---|---|
| `IRenderManagerInitializer` | `StoneEngine.Rendering.RenderManagerInitializer` | 创建 `RenderManager` 并接入 `SpriteBatch` |
| `IAudioSystemInitializer` | `StoneEngine.Audio.AudioSystemInitializer` | 创建音频系统并注册服务 |
| `IInputPipelineInitializer` | `StoneEngine.InputPipelineInitializer` | 创建输入管线/层 |
| `IResourceManagerInitializer` | `StoneEngine.Resources.ResourceManagerInitializer` | 创建资源管理器、加载器、清单 |
| `IScriptSystemInitializer` | `StoneEngine.Script.ScriptManagerInitializer` | 创建脚本系统 |
| `IPhysicsControllerInitializer` | `StoneEngine.Physics.PhysicsControllerInitializer` | 创建物理世界驱动 |
| `ITriggerSystemInitializer` | `StoneEngine.Triggers.TriggerSystemInitializer` | 触发器调度 |
| `IParticleSystemInitializer` | `StoneEngine.Particles.ParticleSystemInitializer` | 粒子总系统 |
| `IAISystemInitializer` | `StoneEngine.AI.AISystemInitializer` | 寻路请求队列、感知等系统调度 |
| `ISaveSystemInitializer` | `StoneEngine.Save.SaveSystemInitializer` | 存档编排与参与者收集 |
| `IImGuiInitializer` | `StoneEngine.ImGui.ImGuiSystemInitializer` | 编辑器/调试 ImGui 后端 |

**初始化的精确顺序**是 Rendering → Audio → InputPipeline → Resources → Script → Physics → Triggers → Particles → AI → Save → ImGui。`Save` 置于其它玩法模块之后，方便收集参与者。新增子系统必须同步修改宿主消费代码与接线自检。

> 不必为了可替换性把所有业务对象都塞进 `Services`；轻量场景对象直接用构造注入或显式引用更容易测试。

### 1.2 可选服务契约：`IGameService`

`IGameService` 声明 `Lifetime`（`Singleton`/`Scoped`/`Transient`）与 `InterfaceTypes`，用于兼容的服务发现/解析。`GameServiceLocator` 是遗留静态门面，**新代码应优先原生 `Services`**。不论使用哪种方式，服务解析失败时应能降级或给出清晰诊断。

## 2. 初始化、更新与可见性契约

| 契约 | 成员 | 说明 |
|---|---|---|
| `IInitializable` | `Initialize()` | 外部组件的初始化兼容面；由引擎驱动链调用，不应手工调用来绕过生命周期 |
| `IUpdatableSettings` / `IFixedUpdateableSettings` | `Enabled`、`UpdateOrder` | 参与开关与排序配置 |
| `IUpdatable` | `Enabled`、`UpdateOrder`、`Update(GameTime)` | 逐帧更新兼容面；引擎组件优先走内部驱动 |
| `IFixedUpdatable` | `Enabled`、`UpdateOrder`、`FixedUpdate(GameTime)` | 固定步更新兼容面 |
| `IFixedUpdateable` | 同上 | 兼容旧代码的 `[Obsolete]` 接口 |
| `ITimeScaleAware` | `OnEffectiveTimeScale(float)` | 通知本地时钟对象当前累计缩放；不借助引擎 `GameTime` 自动变速的音频/视频应实现 |
| `IEngineDisposable` | `internal` | 仅引擎内部移除链使用，不属于外部 API |

自定义可更新对象的典型选择：脚本用 `Script.OnUpdate` / `OnFixedUpdate`；引擎外 C# 行为组件实现 `IUpdatable`/`IFixedUpdatable` 并由节点树自动驱动。不要直接调用这些回调或手工推进节点。

## 3. 输入契约

输入上下文包含语义动作；输入管线按层处理每帧不可变快照，高优先级层可标记消费，低优先级层查询时自动过滤。

| 类型 | 关键成员 | 语义 |
|---|---|---|
| `IInputSystem` | `Devices`、`GetDevice<T>()`、`ActiveContext`、`this[name]`、`PushContext/PopContext`、`Update(GameTime)`、`ActionTriggered` | 设备与输入上下文栈；由宿主创建并通过 `Input` 门面访问 |
| `IInputAction` | `Name`、`IsPressed`、`IsHeld`、`IsReleased`、`GetValue()`、`GetVector()`、`Pressed/Released` | 设备无关动作；边沿与电平查询并存 |
| `IInputContext` | 动作集合、上下文事件 | 一组动作与上下文级输入查询；`InputContextEventArgs` 携带事件信息 |
| `IInputPipeline` | `RegisterLayer`、`UnregisterLayer`、`GetLayer<T>()`、`GetLayer(name)`、索引器、`LayerAliases`、`RegisterLayerAlias`、`CurrentSnapshot`、`CurrentConsumed` | 层的注册、别名与逐帧分发 |
| `IInputLayer` | `Name`、`Priority`、`Enabled`、`ProcessInput(in InputSnapshot, IConsumedInput)` | 优先级越小越先；自行决定消费 |
| `IConsumedInput` | `Consume(...)`、`ConsumeAllKeyboard/Mouse`、`Is*Consumed` | 消费账本；由管线每帧创建 |
| `InputSnapshot` | 当前/上一帧键盘与鼠标、`MousePosition`、`MouseDelta`、`ScrollWheelDelta` | 只读值类型；层据此判定边沿 |

默认层优先级：`DebugConsole=100`、`UI=200`（GUI 模块按需注册）、`GamePlayer=300`。`Input` 静态门面不自动做层消费过滤；分层游戏查询应使用输入管线/`InputLayer` 或其由 `Scene` 提供的便捷方法。详细机制见 [输入系统](../CodeWiki/04-input.md)。

## 4. 渲染与相机契约

- `IRenderManager : IGameComponent, IDrawable`：唯一公开成员为 `Rendered` 事件（`RenderManagerEventArgs.SpriteBatch` 为已结束的只读批次）。具体渲染 API 在 `StoneEngine.Rendering`，不要通过 Core 接口做层管理。
- `ICamera2D`：`Position`、`Origin`、`Zoom`、`Rotation`、`Center`、`Priority`、`Enabled`、`Tag`；矩阵 `GetViewMatrix()`、`GetProjectionMatrix()`、`GetViewProjectionMatrix()`、`GetInverseMatrix()`、`GetViewToScreenMatrix()`；坐标转换 `ScreenToWorld`/`WorldToScreen`；`PresentBounds`；相机栈字段 `CullingMask`、`ParticipatesInStack`、`StackBlend`。
- `CameraStackBlendMode`：`Override`、`Additive`。`ICameraFactory.CreateCamera()` 用于模块解耦地创建相机实例。
- 渲染分辨率由 `RenderingSettings` 与 `RenderResolutionMath` 控制；虚拟分辨率跟随窗口，世界层按 Native/Scale/FixedHeight 渲染，详见 [渲染分辨率](../CodeWiki/23-render-resolution.md)。

## 5. 资源契约

`IResourceManager : IGameService` 是资源访问入口：

| API | 行为 |
|---|---|
| `RegisterLoader<T>(IAssetLoader<T>)` | 注册某类型的默认加载器 |
| `Register<T>(name, uri, loader?)` / `Register(name, uri, Type)` | 注册具名资产；不传 loader 时复用类型默认加载器 |
| `Load<T>(name)` | 同步带缓存读取并增加引用计数；缓存未命中时在主线程构造 |
| `LoadHandle<T>(name)` | 返回 `ResourceHandle<T>`，`Dispose` 自动 `Release` 一次，推荐 `using var handle = ...` |
| `Release(name)` / `UnloadUnreferenced()` / `Clear()` | 减引用并按计数释放；场景切换清理零引用资产；`Clear` 为强制退出/重载 |
| `Invalidate(name)` | 丢弃单个缓存条目供热重载；不改变已持有实例，也不看引用计数 |
| `PreloadBatch(names, progress?)` | 异步预载：后台 `LoadBytes`，主线程 `Construct`；完成后继续 |

资源加载器两阶段协议 `IAssetLoader<T>`：

```csharp
public interface IAssetLoader<T>
{
    byte[] LoadBytes(ResourceContext ctx);       // 后台线程：只做 IO，不创建 GPU 对象
    T Construct(byte[] raw, ResourceContext ctx); // 主线程：创建 Texture2D/Effect 等
    void Release(T asset);                        // 引用计数归零时释放
}
```

`ResourceContext` 提供 `Uri`、`BaseDirectory`、`ResAssembly` 与 `GraphicsDevice`。文件、程序集嵌入资源（`res://Assembly/Name`、`res:Name`）的 URI 解析由实现/加载器处理；清单格式与缓存细节见 [资源加载与管理](../CodeWiki/14-resources.md)。

## 6. 存档契约

存档分为三阶段，参与者由 Save 模块收集：

| 阶段 | 发生的事 | 可用的跨对象能力 |
|---|---|---|
| `Capturing` | 主线程采集状态到 `ISaveWriter`；**禁止 IO** | `WriteGuidRef` 登记引用，`SaveContext.InternGuid` 分配引用索引 |
| `Applying` | 所有实体已建好后回填自包含字段 | `ResolveNode` / `ResolveComponent`；用 `DeferBackpatch` 延后引用赋值 |
| `Backpatching` | 执行所有已登记回填 | 解析并写入跨对象引用；`WarnUnresolvedRef` 记录悬挂引用 |

`ISaveParticipant`：`SaveTypeKey`（稳定唯一，建议 `"模块.类名"`）、`SaveOrder`（小值先，依赖优先）、`OnSave(object target, ISaveWriter writer, SaveContext context)`、`OnLoad(object target, ISaveReader reader, SaveContext context)`。参与者应为**无状态单例**，状态放在 `target` 与 `context` 中。

- `ISaveTargetProvider.TargetType` / `SaveParticipantBase`：声明目标类型并提供基类实现。
- `ISaveWriter` / `ISaveReader`：基元、字符串、`Vector2/3`、`Quaternion`、`Color`、`Rectangle`、`Guid`、`GuidRef`、原始字节；`BeginRecord/EndRecord` 与 `RecordRemaining/SkipRecordRemainder` 提供记录长度与向前兼容。
- `SaveContext`：`Phase`、`Scene`（`object`，Core 不引用 `Scene` 类型）、`Scratch`、`Warnings`、`UnresolvedReferenceCount`、`DeferBackpatch`、`Warn`。
- `ISaveSystem`：`SaveRoot`、`EnumerateSlots`、`GetSlot`、`Save`（异步）、`Load`（同步，失败看 `LastError`）、`DeleteSlot`、`QueryStatus`、`GetSlotChunksDirectory`、`RegisterMigration`、`SaveCompleted`/`SaveFailed`。
- `ISaveMigration`：`FromVersion`、`ToVersion = FromVersion + 1`、`Migrate(ISaveMigrationContext)`；只改读出的模型，不访问运行时对象，不改磁盘旧档。

字段版本建议以负载首字节自描述，未知/多余字段用 `SkipRecordRemainder()` 跳过；不重命名已发布 `SaveTypeKey`，兼容变化用迁移。完整格式、参与者接入和 Tilemap 自包含见 [存档系统](../CodeWiki/13-save-system.md)。

## 7. 脚本、AI 与 ImGui 边界

- **脚本**：`IScriptSystem : IGameService` 提供 `IsRunning`、`IsCompiling`、`LastReloadSucceeded`、`LastErrors`、`Reload()`、`ScheduleDelayed(seconds, action)`、`ClearDelayedCallbacks()`、`PendingDelayedCount`、`SetScriptsEnabled(bool)`、`ReloadStarted`/`Reloaded`。运行会话结束必须清空调度队列。
- **AI**：`IAISystemInitializer` 仅负责系统级调度接入；NavGrid、A*、追击、感知、AI 状态机与行为树是 `StoneEngine.AI` 的独立 API，未注册系统调度时仍可使用同步算法，详见 [AI 系统](../CodeWiki/19-ai.md)。
- **ImGui**：`IImGuiSystem : IDisposable` 用于编辑器/调试 UI；游戏运行时通常不启用。它不替代游戏内 `StoneEngine.GUI`。
- **脚本公开边界**：`ScriptBoundaryGuard`、`ScriptViolation`、`ScriptCompileError`、`ScriptReloadResult`、`EventCallbackAttribute`、`ScriptEventArgumentKind`、`IScriptEventPayload` 用于诊断、事件参数和回调元数据；详见 [脚本 API 参考](../CodeWiki/11-script-api.md) 与 [运行时脚本](../CodeWiki/11-script.md)。

## 8. 实现契约时的检查清单

1. **放在正确的程序集**：只有所有模块都可依赖的契约才进入 Core；不要为了便利让 Core 引用可选模块。
2. **保持可见性边界**：不要把内部驱动接口或可变集合直接暴露出去，优先快照 + 语义方法。
3. **明确线程与阶段**：只在主线程创建/销毁 GPU 对象；存档 `Capturing` 不 IO；异常通过 `GlobalExceptionGuard.Capture` 记录并保留上下文。
4. **保持持久化键稳定**：`SaveTypeKey`、模块 ID、事件参数类型与场景属性名都会进入用户资产，改动应提供兼容路径。
5. **验证真实装配**：扩展模块时覆盖启用与裁剪两种构建，并在无头验证中实际跑初始化/场景/存档链路，而不是只测单个类。
