# StoneEngine

基于 **.NET 8 + MonoGame（WindowsDX）** 的 2D 游戏引擎。以 **Node 树 / Component 组合**为骨，
分层模块（渲染 / 物理 / 音频 / 动画 / 粒子 / 触发器 / Tilemap / GUI / 脚本 / 存档）即插即用，
子系统通过 **`I*Initializer` 服务注接线**自由裁剪——注册什么用什么，未注册的子系统静默禁用。

---

## 特性一览

| 领域 | 能力 |
|---|---|
| 场景 | 场景栈（Push/Pop/Change）、子场景叠加、冻结/恢复、清屏色按 VisibleSubScene 继承 |
| 组件模型 | 组件延迟初始化队列（先 AddComponent 后挂场景 / 先挂场景后 AddComponent 均安全）、对象池（IPoolable）|
| 渲染 | 虚拟分辨率 + 信箱/拉伸适配、SpriteBatch 扩展图元、Camera2D（像素对齐/平滑跟随/GetViewToScreenMatrix）、Sprite/Text/Canvas、2D 灯光（Point/Spot/Directional/Texture + 阴影）、后处理链、DebugDraw 世界空间叠层 |
| 输入 | 输入层栈（DebugConsole → UI → GamePlayer）+ 消费模型、按键/鼠标/轴动作（InputAction）、事件订阅（MouseDown/Up/Move/Wheel/KeyDown/Up）|
| 物理 | Aether Physics2D 封装：RigidBody2D + Box/Circle/Polygon 碰撞体、碰撞层/触发器/单边/传感器、射线（RaycastHit2D）、懒初始化同步 |
| Tilemap | Setmx v6 加载/写入（RLE 分块）、Tiled 兼容加载、分块流式（千万级瓦片按相机半径装/卸）、碰撞/事件区/对象生成 Functional 组件、覆盖块（override）存档自包含 |
| 动画 | 剪辑播放器 Animator、状态机（AnimationStateMachine + 黑板/条件/过渡）、Tween 属性动画、轨道播放 TrackPlayer |
| 音频 | 通道式音效（Category/3D 定位）、MusicPlayer、AudioFormat 加载 |
| 粒子 | 发射器 + 曲线/渐变（ParticleEmitterData/Presets）、CPU 模拟 |
| 触发器 | Trigger/TriggerTarget（Enter/Stay/Exit、区域形状裁剪、跨场景触发、可以存档持久化）|
| GUI | 即时/保留混合 2D GUI：Button/Label/Panel/TabControl/TextBox/ComboBox/ListBox/GameForm/RichTextBox 等、主题系统（XML 换肤不重建）、数据绑定 |
| 脚本 | 运行时 C# 脚本（Roslyn 编译 + 热重载）、门面 API 沙箱 + 危险 API 扫描、脚本包加密分发 |
| 存档 | 多槽位二进制存档、元数据/缩略图、Tilemap 覆盖块自包含、异步三阶段保存、版本迁移管道 |
| 场景资产 | 声明式 `.scene.json`（节点树 + 组件属性）、SceneBuilder 文档→场景、组件工厂注册表、编辑器与运行时共用 |
| 编辑器 | `StoneEngine.Editor`（ImGui 技术栈）：工程/场景管理、视口漫游与选择、层级树、属性检查器（[SceneProperty] 元数据）、F5 独立运行（构建游戏输出）/ F6 视口预览、撤销/重做、资源导入 |
| 工具 | `StoneEngine.Scaffold`（setup/smoke/verify-save/verify-sceneassets/verify-scene/verify-component-timing/new）、脚本打包器、API 文档生成器 |

---

## 目录结构

```
StoneEngine/
├── src/
│   ├── Engine/                  # 引擎本体（StoneEngine.sln，19 个项目）
│   │   ├── StoneEngine.Utils/       # L0 基础工具
│   │   ├── StoneEngine.Core/        # L0 契约：I*Initializer / ISave* / 元类型（无引擎依赖）
│   │   ├── StoneEngine/             # L1 宿主+运行时：EngineGame、SceneManager、Scene、Node/Component、InputPipeline
│   │   ├── StoneEngine.Rendering/   # L2 渲染
│   │   ├── StoneEngine.Physics/     # L2 物理（Aether）
│   │   ├── StoneEngine.Audio/       # L2 音频
│   │   ├── StoneEngine.Animation/   # L2 动画（剪辑/状态机/Tween/轨道）
│   │   ├── StoneEngine.Particles/   # L2 粒子
│   │   ├── StoneEngine.Triggers/    # L2 触发器
│   │   ├── StoneEngine.Resources/   # L2 资源管理（类型化缓存 + 引用计数 + 异步预载）
│   │   ├── StoneEngine.Tilemap/     # L2 瓦片地图
│   │   ├── StoneEngine.GUI/         # L2 GUI 框架
│   │   ├── StoneEngine.ImGui/       # L2 ImGui 集成（自持渲染后端 + 输入桥 + 剪贴板）
│   │   ├── StoneEngine.SceneAssets/ # L2 场景资产（.scene.json 读写 + SceneBuilder + 组件工厂注册表）
│   │   ├── StoneEngine.Script/      # L2 运行时脚本
│   │   ├── StoneEngine.AI/          # L2 AI（占位/扩展点）
│   │   ├── StoneEngine.Runtime/     # 启动器 + game.json 清单/窗口设置/输出校验
│   │   ├── StoneEngine.Player/      # 新增：独立运行宿主（编辑器 F5 构建并启动）
│   │   └── StoneEngine.Save/        # L3 存档编排模块
│   └── Editor/                  # 编辑器（独立解决方案，不包含引擎项目节点）
│       ├── StoneEngine.Editor.sln
│       └── StoneEngine.Editor/  # ImGui 编辑器 + Play/ 构建服务
├── templates/
│   ├── EmptyProject/            # 最小模板（MyGame + GameScene + Program）
│   └── EngineFunctionTestProject/  # 功能演示工程（GameDemo：含 12+ 个演示场景）
├── tools/
│   ├── StoneEngine.Scaffold/    # 脚手架 + 无图形设备回归自检
│   ├── StoneEngine.ScriptPackager/  # 脚本打包/加密分发
│   ├── ScriptApiDocGen/         # 脚本 API 文档生成
│   ├── StoneEngine.ConsoleVerify/   # 无窗口控制台等价回归
│   └── stone-build-env.sh / recompile-shaders.sh
├── StoneEngine.TilemapEditor/   # 独立工具（WinForms，原地保留）
├── StoneEngine.EnvironmentalVariableSetup/  # 环境变量工具（原地保留）
├── docs/CodeWiki/               # 引擎技术文档（按主题编号，见 §文档索引）
└── taskplans/                   # 功能实现方案（存档系统等）
```

**解决方案划分**
- `src/Engine/StoneEngine.sln`：引擎项目 + 独立运行宿主 `StoneEngine.Player`，不含编辑器。
- `src/Editor/StoneEngine.Editor.sln`：只含编辑器项目；引擎项目通过 `ProjectReference` 传递构建。
- 工具项目（`StoneEngine.TilemapEditor`、`StoneEngine.EnvironmentalVariableSetup`、`tools/*`）保持独立解决方案。

---

## 架构分层

```
L4  游戏工程 ──────────────────────────────────────────
      templates/*        （MyGame : EngineGame，构造时注册服务）
L3  编排层  ──────────────────────────────────────────
      StoneEngine.Save    参与各模块参与者，提供跨模块能力（存档）
L2  功能模块 ──────────────────────────────────────────
      Rendering  Physics  Audio  Animation  Particles  Triggers
      Resources  Tilemap  GUI   ImGui     Script     AI
L1  宿主 + 运行时 ──────────────────────────────────────
      StoneEngine       EngineGame / SceneManager / Scene / Node / Component / InputPipeline
L0  基础 ──────────────────────────────────────────────
      StoneEngine.Core (契约)   StoneEngine.Utils (工具)
```

**接线规则**：子系统在 `StoneEngine.Core` 声明 `IXxxInitializer`（参数 `object game`，
避免 Core 反向依赖宿主）；游戏构造函数 `Services.AddService(typeof(IXxxInitializer), ...)`
注册；`EngineGame.InitializeComponents()` 按固定顺序消费：

```
Rendering → Audio → InputPipeline → Resources → Script → Physics → Triggers → AI → Save
```

未注册的初始化为 null，走 `?.` **静默跳过**。新增子系统必须在
[EngineGame.Design.cs](src/Engine/StoneEngine/EngineGame.Design.cs) 的 `InitializeComponents()`
追加消费，否则对应子系统会静默禁用（`StoneEngine.Scaffold verify-save` 阶段 0 会枚举
Core 中全部 `I*Initializer` 并逐一核对接线，遗漏报 FAIL）。

> ⚠️ 存档等子系统请使用原生 `Services.AddService/GetService`，**勿走
> `GameServiceLocator`**（其 `ScanAssembly` 存在已知 bug：`iface.GetType()` 应为 `iface`）。

---

## 核心模型（30 秒版）

- **Node**：场景树节点。`Guid` 为不可变身份（可 `new Node(Guid)` 注入，供存档重建），
  `Id` 为用户自定义 long；`Transform` 是 `[UniqueComponent, RequiredComponent]`。
- **Component**：组合到 Node 上。`AddComponent` 立即 Mount；`LoadContent/Initialize/
  OnEnteredSceneOwner` 由 Node 延迟队列在节点获得 OwnerScene 时统一补齐
  （加组件与挂场景先后顺序自由）。
- **Scene**：生命周期 `Initialize → LoadContent → Update/Draw → Exit`；支持子场景
  （`ActiveSubScene`=更新语义，`VisibleSubScene`=显示语义，ESC 暂停递归冻结）。
- **入口**：`RuntimeHost.RunCustom<MyGame>(config)` 或直接 `new MyGame().Run()`。

---

## 快速开始

### 1. 环境

- 需 .NET SDK **8.0.422**（`src/Engine`、`src/Editor` 与各项目目录均带 `global.json`；
  请在对应目录执行构建，避免从仓库根 fallback 到系统高版本）。
- 设置环境变量 `STONE_ENGINE_ROOT=D:\StoneEngine`（运行
  `StoneEngine.EnvironmentalVariableSetup.exe` 或 `source tools/stone-build-env.sh`）。
- 依赖走离线源 `C:\Users\STONE\.nuget\packages`；沙箱构建顺序：
  `dotnet restore --source "C:\Users\STONE\.nuget\packages"` 然后 `dotnet build -c Debug --no-restore`。

### 2. 构建

```bash
# 引擎（含独立运行宿主）
cd src/Engine
dotnet restore StoneEngine.sln --source "C:\Users\STONE\.nuget\packages"
dotnet build StoneEngine.sln -c Debug --no-restore

# 编辑器（会同时构建 Player 并复制 PlayerHost）
cd ../Editor
dotnet restore StoneEngine.Editor.sln --source "C:\Users\STONE\.nuget\packages"
dotnet build StoneEngine.Editor.sln -c Debug --no-restore
```

### 2.1 工程目录

```text
<工程根>/
├─ MyGame.smgproj
├─ Data/{Scenes,Content}          # Content/Saves 存档也在这里
├─ CSharpProject-NET8.0/{Scripts,bin,obj,*.csproj,*.slnx}
└─ Builds/{Debug,Release}/{.staging,MyGame,MyGame-packages}
```

旧工程（根下 Content/Scenes/Scripts/Saves）打开时自动迁移；资源扫描只走 Content。

### 2.2 运行游戏（编辑器 Play）

- **F5**：落盘当前工程 → 构建独立输出 → 启动 `StoneEngine.Player.exe` 独立窗口。
  输出目录：`<项目根>/Builds/<Debug|Release>/<项目名>/`
  （含 `game.json`、`Content/`、`Scenes/`、`Scripts/`、全部引擎 DLL 与 Player 宿主，可整目录拷走/双击运行）。
- **Shift+F5**：停止独立游戏进程。
- **F6 / Shift+F6**：进程内视口预览（快速调试；存档测试面板也在这里使用）。
- **运行 → 引擎设置...**：调整物理/音频/场景管理器/粒子总系统/输入/脚本等 EngineGame 级组件；
  配置仅 F6/F5 运行期生效，F6 停止后恢复编辑态。
- **运行设置 → 构建配置**：可选 profile 并编辑版本/产品名；F5 前会做场景/资产引用/脚本编译预检，
  失败时不破坏上一次可运行输出，并显示 `BUILD_PASS/FAIL` 报告摘要。M1b 支持可选的
  “裁剪未引用资源”（保守闭包）、win-x64 自包含/单文件发布、脚本加密包（需自包含）。
- F5 前会自动保存场景、脏 `.setmx`、`Content/assets.json` 与 `.smgproj`；若场景没有磁盘路径或瓦片地图无法落盘，会明确阻止并提示原因。

### 3. 新建游戏工程

```bash
dotnet run --project tools/StoneEngine.Scaffold -- new MyGame --out ./
```

或用模板 `templates/EmptyProject`（最小）与 `templates/EngineFunctionTestProject`
（功能全量演示，右键 F5 运行）。

### 4. 回归自检（无需图形设备，CI 可用）

```bash
# 一键：构建 + 引擎 ConsoleVerify + 编辑器 selfcheck + Player validate/smoke
dotnet run --project tools/StoneEngine.SelfCheck -- --build

# 只跑 M1 相关
dotnet run --project tools/StoneEngine.SelfCheck -- --m1

dotnet run --project tools/StoneEngine.Scaffold -- verify-save          # 存档端到端
dotnet run --project tools/StoneEngine.Scaffold -- verify-scene         # 清屏色解析
dotnet run --project tools/StoneEngine.Scaffold -- verify-component-timing  # 组件时序
```

---

## 文档索引（CodeWiki）

| 编号 | 主题 | 文件 |
|---|---|---|
| 01 | 架构与启动流程 | [docs/CodeWiki/01-architecture.md](docs/CodeWiki/01-architecture.md) |
| 02 | 核心模型：Node / Component / Scene | [docs/CodeWiki/02-core-model.md](docs/CodeWiki/02-core-model.md) |
| 03 | 渲染管线 | [docs/CodeWiki/03-rendering.md](docs/CodeWiki/03-rendering.md) |
| 04 | 输入系统 | [docs/CodeWiki/04-input.md](docs/CodeWiki/04-input.md) |
| 05 | 物理系统 | [docs/CodeWiki/05-physics.md](docs/CodeWiki/05-physics.md) |
| 06 | 音频系统 | [docs/CodeWiki/06-audio.md](docs/CodeWiki/06-audio.md) |
| 07 | 动画系统 | [docs/CodeWiki/07-animation.md](docs/CodeWiki/07-animation.md) |
| 08 | 粒子与触发器 | [docs/CodeWiki/08-particles-triggers.md](docs/CodeWiki/08-particles-triggers.md) |
| 09 | Tilemap 瓦片地图 | [docs/CodeWiki/09-tilemap.md](docs/CodeWiki/09-tilemap.md) |
| 10 | GUI 框架 | [docs/CodeWiki/10-gui.md](docs/CodeWiki/10-gui.md) |
| 11 | 运行时脚本 | [docs/CodeWiki/11-script.md](docs/CodeWiki/11-script.md) |
| 12 | 工具与验证（Scaffold / 打包 / 文档生成）| [docs/CodeWiki/12-tools.md](docs/CodeWiki/12-tools.md) |
| 13 | 存档系统（格式规范 + 组件接入 + 版本迁移）| [docs/CodeWiki/13-save-system.md](docs/CodeWiki/13-save-system.md) |
| 14 | 资源加载与管理（类型化缓存 + 引用计数 + 异步预载 + 发布打包）| [docs/CodeWiki/14-resources.md](docs/CodeWiki/14-resources.md) |
| 15 | 编辑器（ImGui 技术栈 / 场景资产 / 使用与验证）| [docs/CodeWiki/15-editor.md](docs/CodeWiki/15-editor.md) |
| 16 | 组合场景（多场景 / 子场景：格式 + 装配 + 工作区）| [docs/CodeWiki/16-scene-graph.md](docs/CodeWiki/16-scene-graph.md) |
| 17 | 独立 Play 运行与工程目录布局（F5/F6 / game.json / 输出目录）| [docs/CodeWiki/17-play-and-layout.md](docs/CodeWiki/17-play-and-layout.md) |
| 18 | 引擎级配置与 EngineGame 组件检查器 | [docs/CodeWiki/18-engine-settings.md](docs/CodeWiki/18-engine-settings.md) |