# 01. 架构与启动流程

StoneEngine 是面向 Windows、基于 .NET 8 + MonoGame（WindowsDX）的 2D 游戏引擎。整体由宿主核心、可选功能模块、工程资产与编辑器/工具组成；**游戏内容以 Node 树组织、能力通过组件组合**，不是 ECS。

## 1. 分层与程序集

```text
L4  游戏工程         .smgproj、Data/ 场景与资产、CSharpProject-NET8.0/ 脚本工程
L3  编排与发布       StoneEngine.Save / Packaging / Launcher / Player / Runtime
L2  功能模块         Rendering Audio Video Physics Animation Skeletal
                     Particles Triggers Resources Tilemap GUI Script AI SceneAssets ImGui
L1  宿主与运行时     StoneEngine：EngineGame / SceneManager / Scene / Node / Component / InputPipeline
L0  基础与契约       StoneEngine.Core（接口、DTO、元数据）/ StoneEngine.Utils
```

- `src/Engine/StoneEngine.sln` 当前包含 **23 个项目**：宿主、Core/Utils、各功能模块、Save/Packaging/Launcher/Player 与 Runtime，不含编辑器。
- `src/Editor/StoneEngine.Editor.sln` 只包含产品编辑器与 `StoneEngine.Editor.SelfCheck`；引擎各项目经 `ProjectReference` 构建。编辑器项目还负责准备 `PlayerHost/` 与 `LauncherHost/` 输出。
- `StoneEngine.Core` 不引用宿主/可选模块；`I*Initializer` 的 `object game` 参数就是为此保留的桥接方式。基础契约、共享值类型与模块目录均在此定义。
- 模块间存在真实依赖，不是任意堆叠：例如 Video → Audio，Skeletal → Animation，Tilemap → Physics/Triggers，AI → Tilemap，Save → Skeletal/Animation/Audio/Physics/Particles/Tilemap/Triggers。清单与依赖闭包以 [EngineModuleCatalog.cs](../../src/Engine/StoneEngine.Core/EngineModuleCatalog.cs) 为准，详见 [21 模块配置](21-engine-module-config.md)。
- 仓库根 [Directory.Build.props](../../Directory.Build.props) 自动把引擎源码根推导为当前仓库，通常无需设置 `STONE_ENGINE_ROOT`；仅当引擎源码在仓库外时才显式覆盖。

## 2. 服务接线（`I*Initializer`）

引擎提供两层服务注册方式：

1. **子系统初始化器**：Core 定义 `IXxxInitializer { void Initialize(object game); }`，实现在对应模块，游戏或 Player 在构造期通过 `Services.AddService(typeof(IXxxInitializer), ...)` 注册；宿主在 `InitializeComponents()` 中取出并调用。
2. **运行期服务**：初始化器可在 `Services` 注册 `IRenderManager`、`IResourceManager`、`IAudioSystem` 等，业务代码用 `GetService<T>()` 或 `Services.GetService(typeof(T))` 查询。

实际顺序见 [EngineGame.Design.cs](../../src/Engine/StoneEngine/EngineGame.Design.cs) 的 `InitializeComponents()`：

```text
创建 SceneManager
→ Rendering → Audio → InputPipeline → Resources → Script
→ Physics → Triggers → Particles → AI → Save → ImGui
```

- 未注册的初始化器为 `null`，通过 `?.` 跳过；因此**新增子系统必须同步接线**，否则会被静默禁用。
- Save 放在玩法模块之后，以便收集各模块的存档参与者；ImGui 最后接入，服务于编辑器/调试 UI。
- `GameServiceLocator` 是遗留静态门面；新代码统一使用 `EngineGame.Services` 与其 `RegisterService/GetService` 包装，不再新增 `ScanAssembly` 依赖。
- 宿主与模块的初始化器对接点由 `Scaffold verify-save` 等验证覆盖；模块启用的裁剪另由 `21` 与 `22` 描述。

更细的契约表见 [CoreAPI：核心契约与服务接线](../CoreAPI/02-contracts.md)。

## 3. 启动流程

```text
Program / 场景工程入口
  → new MyGame(GameStartConfig) 或 new MyGame()
      · 应用窗口初始尺寸、虚拟分辨率、适配模式、帧率等启动配置
      · 游戏构造函数向 Services 注册各模块初始化器
  → Game.Run()
      → EngineGame.Initialize()
          · InitializeComponents()：创建场景管理器并消费初始化器
          · ScanGameService()：兼容性扫描 IGameService
          · InitializeInput()：创建 InputSystem、默认键鼠与输入动作
          · OnInitialize()：游戏/Player 回调，例如推入首个场景
      → LoadContent() → OnLoadContent()
      → 每帧 Update / Draw
```

- `RuntimeHost.RunCustom<T>(...)` 是独立游戏的可选入口，`Player` 则由 `game.json` 驱动 `SceneProjectGame`。
- 编辑器 F5 的 Player 与 F6 的进程内预览是两种宿主语义：F5 在独立进程读取构建快照，F6 共享编辑器图形设备并切换到会话场景栈。
- `EngineGame.Instance` 在宿主完成 Initialize 前不可用；`EngineGame.Scenes` 可能切换到独立运行会话栈，跨栈监听使用 `EngineGame.SceneStackChanged`。

## 4. 每帧循环

- **固定步**：`FixedStepAccumulator` 用 1/60 秒步长驱动固定更新；超长帧先钳制再限量，积压计数可诊断。
- **Update**：先执行固定步，再推进当前活动场景的普通更新、输入动作和脚本。场景根/子场景/节点树按时间缩放规则产生有效 `GameTime`，并向 `ITimeScaleAware` 组件通知累计因子。
- **Draw**：`RenderManager` 收集当前参与渲染的场景对象，按图层/相机链与后处理绘制，最终呈现到窗口；`Rendered` 在 blit 后触发；用户绘制和调试叠层需区分设计空间与窗口像素空间。
- 主循环可用 `CatchLoopExceptions` 与 `GlobalExceptionGuard` 捕获并上报异常；编辑器订阅后展示诊断并安全结束预览，Player 由宿主决定退出。
- 场景切换、输入、渲染、物理等模块的细节由各自专题文档说明。

## 5. 场景与组合

- `SceneManager` 以集合 + 历史栈管理顶层场景：`Push/Pop` 用于叠加（如下层保留、上层暂停菜单），`Change/Goto` 做替换式切换并清空其它历史场景。
- 场景可拥有子场景：`ActiveSubScene` 表示活动/更新语义，`VisibleSubScene` 表示显示语义；冻结与等待状态沿父子传播。
- `Node` 组成树；每个节点必有且唯一的 `Transform`。**活动不等于可见、显示不等于可更新**，清除色/后处理/渲染等应使用正确的显示或活动语义。
- 代码骨架与场景资产通过稳定 `Guid` 和 `SaveIdentity` 对接；核心模型详见 [02-core-model.md](02-core-model.md)，组合场景详见 [16-scene-graph.md](16-scene-graph.md)，存档详见 [13-save-system.md](13-save-system.md)。

## 6. 工程与发布

- 新项目统一由编辑器向导创建，写入 `.smgproj`、`Data/{Scenes,Content}`、`CSharpProject-NET8.0/` 与默认场景/脚本工程。
- 运行时脚本工具链与编辑器共用模块启用清单：脚本工程引用、Roslyn 引用集、预检和 Player 装载来自同一解析。
- F5/`--build` 在暂存目录按模块裁剪并打包为三件套 `<项目名>.exe/.gpkg/.spak`；启动器解密引擎/资产并启动 Player，存档与日志位于用户数据目录。详见 [17](17-play-and-layout.md)、[22](22-secure-packaging.md)。
- 当前工作树不含历史示例 `templates/`；它不参与引擎解决方案构建，新项目也不依赖它。
