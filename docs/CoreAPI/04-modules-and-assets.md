# 模块接入、资产与扩展配方

本页说明工程如何按需携带功能模块，可选模块如何在运行期注册自己，以及编写资产加载器和业务组件时应注意的边界。面向玩家/编辑器操作的使用说明见对应 CodeWiki 页面。

## 1. 功能模块目录

`EngineModuleCatalog` 是模块唯一来源，`EngineModuleIds` 是持久化 ID（不要改动）。当前 `CatalogVersion = 4`，共 **14 个模块：3 个必要 + 11 个可选**。

| ID | 显示名 | 程序集 | 依赖（未列出的基础设施始终存在） | 默认 |
|---|---|---|---|---|
| `rendering` | 渲染 | `StoneEngine.Rendering` | — | 必要 |
| `script` | 脚本 | `StoneEngine.Script` | — | 必要 |
| `resources` | 资源管理 | `StoneEngine.Resources` | — | 必要 |
| `audio` | 音频 | `StoneEngine.Audio` | — | 可选 |
| `video` | 视频 | `StoneEngine.Video` | `audio` | 可选 |
| `physics` | 物理 | `StoneEngine.Physics` | — | 可选 |
| `animation` | 动画 | `StoneEngine.Animation` | — | 可选 |
| `skeletal` | 骨骼动画 | `StoneEngine.Skeletal` | `animation` | 可选 |
| `particles` | 粒子 | `StoneEngine.Particles` | — | 可选 |
| `triggers` | 触发器 | `StoneEngine.Triggers` | — | 可选 |
| `tilemap` | 瓦片地图 | `StoneEngine.Tilemap` | `physics`、`triggers` | 可选 |
| `gui` | 界面（GUI） | `StoneEngine.GUI` | — | 可选 |
| `ai` | 人工智能 | `StoneEngine.AI` | `tilemap`（并传递 `physics`、`triggers`） | 可选 |
| `save` | 存档 | `StoneEngine.Save` | `audio`、`animation`、`particles`、`physics`、`tilemap`、`triggers`、`skeletal` | 可选 |

要点：

- 显式 `EnabledModules` 总是补齐必要模块与依赖闭包；未知/空/重复 ID 可由 `Validate` 检出。**`null` 表示旧工程语义：启用全部模块**，不是“只启用必要模块”。
- 启用 `save` 会通过依赖自动拉入 `skeletal`、`animation`、`audio` 等较重模块；需要最小发布体积时应检查实际闭包并选择显式模块列表。
- `physics` 的脚本引用需要额外第三方程序集 `Aether.Physics2D`；`GetScriptExtraAssemblies` 汇总这一映射。
- 模块配置影响脚本工程引用、Player 加载、构建裁剪与缓存签名，不卸载编辑器自身面板。详见 [引擎功能模块接入配置](../CodeWiki/21-engine-module-config.md)。

### 目录 API

| API | 用途 |
|---|---|
| `All`、`RequiredIds`、`OptionalIds`、`AllIds`、`Find(id)`、`IsKnown(id)` | 目录查询 |
| `ResolveEnabled(enabled?)` | 补齐必要模块与依赖，返回稳定顺序的启用集合 |
| `Validate(enabled?)` | 返回错误列表；`null`（全量兼容）视为合法 |
| `GetDirectDependents(id)` | 取消某模块时需要提示的依赖方 |
| `GetScriptAssemblies(enabled?)` / `GetScriptExtraAssemblies(enabled?)` | 脚本编译/工程引用解析，不含 SceneAssets/Runtime/ImGui/Editor |
| `FindByAssemblyName(name)` | 由程序集反查模块（构建校验、类型来源诊断） |
| `GetSignature(enabled?)` | 构建缓存指纹（`legacy` 或 `v4:<模块列表>`） |

## 2. 可选模块运行时协议

`StoneEngine.Modules.IEngineModule` 让基础宿主不必静态引用可选模块。可选模块在自身加载时用 `[ModuleInitializer]` 向 `EngineModuleRegistry.Register(module)` 自注册；未加载程序集即未注册。

| 钩子 | 时机/职责 |
|---|---|
| `Id`、`Order` | 稳定模块 ID 与注册顺序（`Order` 默认 0） |
| `RegisterServices(EngineGame game)` | 构造期/初始化前向宿主添加 `I*Initializer` 或服务 |
| `OnEngineStarting(game, args)` | 引擎启动阶段的早期配置 |
| `OnResourceManagerInitializing(resources)` | 内置加载器登记后、默认 `assets.json` 应用前，登记资产加载器/别名 |
| `OnSceneInitialized(game, scene, isRootScene, warnings)` | 场景资产完成装载后挂接功能 binder（例如视频/存档组件） |
| `OnTick(game, gameTime)` | 每帧场景更新之后驱动模块级系统 |

`EngineModuleRegistry` 提供 `Register`、`Find`、`Has`、`Modules`，以及逐模块广播 `RegisterServices/OnEngineStarting/OnResourceManagerInitializing/OnSceneInitialized/OnTick`。测试可使用 `Clear()`，正常运行期不应调用。注册同 ID 会覆盖旧实现，供开发期热更；不要依赖覆盖顺序处理业务冲突。

## 3. 资产加载器扩展流程

推荐按以下顺序接入新资产类型：

1. 定义类型 `T`（通常是运行时对象或可释放资源）。
2. 实现 `IAssetLoader<T>`：`LoadBytes` 只做 IO/解码，`Construct` 在主线程运行，`Release` 释放持有的资源。
3. 在模块初始化阶段调用 `resources.RegisterLoader<T>(loader)`，再 `Register<T>(name, uri)` 注册具名资产，或在 `OnResourceManagerInitializing` 里完成登记，使其先于默认 `assets.json` 生效。
4. 组件/场景绑定器通过 `LoadHandle<T>` 或 `Load<T>` 得到资源，在卸载时对称 `Release` 或释放句柄。
5. 把加载器类型与资源名纳入编辑器资产目录/预检校验（可选模块自动裁剪时确认资产类型也按模块处理）。

### 资源生命周期

```csharp
// 同步引用
var clip = resources.Load<MyAsset>("UI/Logo");
try
{
    // 使用 clip
}
finally
{
    resources.Release("UI/Logo");
}

// 推荐的作用域写法
using (var handle = resources.LoadHandle<MyAsset>("UI/Logo"))
{
    MyAsset asset = handle.Asset;
    // 离开作用域时 Release 一次
}
```

缓存未命中时的 `Load<T>` 会增加引用计数；`Release` 只减一次，归零后真正释放。`Invalidate` 用于热重载，会丢弃缓存但不改动已发给使用者的对象，也不会释放仍被引用的实例。`UnloadUnreferenced` 应在场景切换等安全边界调用，`Clear` 仅用于退出/显式全量重载。异步 `PreloadBatch` 的 `Construct` 必须回到主线程执行。

### 资源 URI

`ResourceContext` 的 `Uri` 可为相对/绝对文件路径或嵌入资源 URI；`BaseDirectory` 与 `ResAssembly` 帮助解析。`ResourceHelper`（全局命名空间）统一提供文件/嵌入资源字节读取。具体清单（`assets.json`）、类型注册与模块裁剪说明见 [资源加载与管理](../CodeWiki/14-resources.md)。

## 4. 组件扩展配方

### 4.1 带可检查属性的组件

```csharp
using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;

public sealed class Mover : Component
{
    [SceneProperty(Category = "移动", Label = "速度", Min = 0, Max = 2000, Step = 10)]
    public float Speed { get; set; } = 240f;

    [SceneProperty(Category = "移动", AssetType = ScenePropertyAssetType.Texture)]
    public string TextureName { get; set; } = string.Empty;

    private float _elapsed;

    protected override void InitializeCore()
    {
        base.InitializeCore(); // 维护初始化标记与默认启用逻辑
        _elapsed = 0;
    }

    protected override void OnEnteredSceneOwner()
    {
        // 此时已绑定 OwnerScene；可查找/注册场景级系统
    }

    protected override void OnEnable() { /* 恢复游戏行为，不重建资源为佳 */ }
    protected override void OnDisable() { /* 停止本组件行为；后续可被重新启用 */ }
}
```

`Component` 的 `InitializeCore`/`LoadContentCore` 由挂载链调用；覆写这些基类钩子时应按需调用 `base`；不要从外部调用它们。每帧逻辑可继承 `UpdateableComponent` 并覆写 `protected UpdateCore(GameTime)` / `FixedUpdateCore(GameTime)`，或让组件类直接实现公开的 `IUpdatable`/`IFixedUpdatable`（配合 `IUpdatableSettings` 调整 `Enabled`/`UpdateOrder`）。若组件的更新由引擎内部驱动面负责，不要重复驱动外部兼容面。

### 4.2 自定义节点

继承 `Node` 可添加领域语义，但 `Transform` 仍自动存在且唯一。新节点的公共 API 应返回快照、提供语义结构操作；不要暴露可变子集合或让调用者绕过 `OwnerScene`/移除链。需要区分编辑器视图时实现 `IEditorNodePolicy`，不要污染运行期逻辑。

### 4.3 可存档组件

1. 让无状态单例参与者继承 `SaveParticipantBase`（或实现 `ISaveParticipant`/`ISaveTargetProvider`）。
2. 选定稳定 `SaveTypeKey` 与 `SaveOrder`；按记录写字段，读取时先确认记录类型与长度，未知字段跳过。
3. 跨对象引用用 `WriteGuidRef`；`OnLoad` 中在 `Applying` 阶段解析并登记 `DeferBackpatch`，最终在 `Backpatching` 阶段赋值。
4. 在模块初始化时把参与者注册到存档系统；需要跨模块持久化时确认该模块依赖存在（不要自行强引未启用模块）。
5. 增加/改版字段时保留旧档读取路径，发布后不重命名类型键；详见 [存档系统](../CodeWiki/13-save-system.md)。

## 5. 模块实现与验证建议

- **依赖方向**：Core ← 宿主 ← 功能模块；Save 可以收拢参与者但不能被下层模块反引。Core 不引用渲染/物理/可选模块。
- **资源裁剪**：可选模块通过 `[ModuleInitializer]` 自注册；若构建裁剪了程序集，相关 binder 也不应被宿主静态引用。
- **线程**：GPU 对象只在主线程构造；后台解码/IO 仅产出字节或纯数据，必须回主线程上传。
- **失败可诊断**：模块加载失败/缺失依赖应通过 `DebugLog`/构建校验产生明确错误，不能只表现为画面空白。
- **验证层级**：无头逻辑测试（`StoneEngine.ConsoleVerify`）→ 编辑器自检（桌面）→ 实际 Player 构建/运行/裁剪；模块相关测试见 [工具与验证](../CodeWiki/12-tools.md) 与 [贡献指南](../../CONTRIBUTING.md)。
