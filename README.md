# StoneEngine

StoneEngine 是一个基于 **.NET 8 + MonoGame（WindowsDX）** 的 2D 游戏引擎。运行时采用 **Node 树 + Component 组合**模型，配套 ImGui 场景编辑器、运行时 C# 脚本、可裁剪的引擎功能模块，以及受保护的工程导出一体化构建流程。

当前仓库基于 `v1.0.0`（2026-12-17）之后的 `main` 开发状态。完整变更见 [CHANGELOG](CHANGELOG.md)，参与开发见 [CONTRIBUTING](CONTRIBUTING.md)。

## 特性一览

| 领域 | 能力 |
|---|---|
| 核心模型 | `Node` 树 + 组件组合；`Transform` 必有且唯一；组件延迟初始化使挂载顺序无关；场景栈、子场景与活动/显示语义分离；对象池 |
| 渲染 | 2D 精灵、文本、画布、相机与图层、2D 灯光/阴影、后处理、调试绘制；可调世界层渲染分辨率（`Native` / `Scale` / `FixedHeight`），UI 保持原生分辨率；支持 HDR 与自定义材质/着色器资产 |
| 输入 | 设备无关动作与上下文栈；输入层按优先级分发并追踪消费；键鼠/手柄布局；输入层别名；输入焦点门控与失焦中立化 |
| 物理 | `RigidBody2D`、盒/圆/多边形碰撞体、触发器/传感器、射线、碰撞层；可选的渲染插值 |
| 音频与视频 | 通道式音效、音乐、分类音量、空间化；可选 `StoneEngine.Video` 模块通过 `MediaPlayer` 同时播放视频与音频，FFmpeg 解码为纹理/48 kHz PCM，响应节点时间和场景时间缩放 |
| 动画 | 剪辑播放、动画状态机、Tween、属性轨道；可选 `StoneEngine.Skeletal` 纯自研 2D 骨骼动画：蒙皮网格、多皮肤、IK/Transform/Path/Physics 约束、多轨混合、事件、存档与批量渲染 |
| 瓦片世界 | Setmx v6 与 Tiled 兼容加载、分块流式装载、碰撞/事件区/对象生成、覆盖块自包含存档 |
| 界面 | 可取消事件、命中驱动输入、保留式控件树与即时绘制；主题热切换、布局/锚定、数据绑定、脚本源与双向绑定；与运行时 GUI 分离的 ImGui 工具界面 |
| AI | NavGrid + A*、视线平滑、分帧寻路、追击/重寻路、视锥/视线/听觉感知、黑板 AI 状态机与行为树；编辑器 AI 工作台 |
| 脚本 | 运行时 C# 脚本（Roslyn）、热重载；脚本可按启用模块直接访问引擎真实类型；脚本包加密分发 |
| 资源与存档 | 类型化缓存、引用计数、异步两阶段预载、资产清单；多槽位二进制存档、元数据/缩略图、三阶段回写、版本迁移、各模块存档参与者 |
| 编辑器 | 工程/场景/属性编辑、视口漫游/选择/Gizmo、撤销重做、图标化资源管理器与文件操作、2D 几何节点预设、视口右键菜单与节点剪贴板、F5 独立运行、F6 视口预览、性能面板 |
| 构建与发布 | 新建工程模块向导；脚本工程与 Player 仅包含启用模块；所有游戏构建输出加密三件套（引擎启动器 `.exe` + 资产 `.gpkg` + 脚本 `.spak`），F5 与无界面构建语义一致 |

> 主要入口：**StoneEngine Editor 的“新建项目”向导**是创建游戏工程的统一入口。仓库当前不包含历史提交中的 `templates/` 示例/回归素材，引擎和各解决方案不依赖它构建。

## 环境要求

- Windows 10/11（x64）
- [.NET SDK 8.0.422](https://dotnet.microsoft.com/download/dotnet/8.0)（仓库根及两个解决方案目录的 `global.json` 已固定版本）
- 运行编辑器、视口预览或 Player 的图形验证需要可用的 Windows 桌面会话
- 首次还原需要访问 NuGet；离线环境可使用本地包源

无需手工设置 `STONE_ENGINE_ROOT`：仓库根的 [Directory.Build.props](Directory.Build.props) 会自动把引擎根目录设为当前检出路径。只有从仓库外引用源码时才需显式覆盖。

## 快速开始

### 1. 还原并构建

在仓库根目录执行（PowerShell）：

```powershell
dotnet restore src\Engine\StoneEngine.sln
dotnet build src\Engine\StoneEngine.sln -c Debug --no-restore

dotnet restore src\Editor\StoneEngine.Editor.sln
dotnet build src\Editor\StoneEngine.Editor.sln -c Debug --no-restore
```

- 引擎解决方案包含 23 个项目，包括独立运行宿主 `StoneEngine.Player`、打包与启动器。
- 编辑器解决方案包含 `StoneEngine.Editor` 与自检专用工程 `StoneEngine.Editor.SelfCheck`。产品编辑器不编入自检分部，构建时同时准备 `PlayerHost` 与 `LauncherHost`。

### 2. 启动编辑器

```powershell
.\src\Editor\StoneEngine.Editor\bin\Debug\net8.0-windows\StoneEngine.Editor.exe
```

在启动主页选择“新建项目”，按向导填写位置、选择模块并创建；也可打开已有 `.smgproj`。新工程使用 `Data/{Scenes,Content}` 与 `CSharpProject-NET8.0/` 布局，旧工程打开时由编辑器迁移。

### 3. 编辑、预览与运行

| 操作 | 用途 |
|---|---|
| `F5` | 保存工程并构建独立的加密三件套，启动 `<项目名>.exe`；输出位于 `<工程根>\Builds\<Debug\|Release>\<项目名>\` |
| `Shift+F5` | 停止独立运行的游戏进程 |
| `F6` / `Shift+F6` | 启动/停止编辑器进程内视口预览；适合快速迭代与存档测试 |
| “运行 → 引擎设置…” | 调整物理、音频、渲染等引擎级组件；仅对 F6/F5 运行会话生效，停止预览后恢复编辑态 |
| “运行设置 → 构建配置” | 选择配置、版本/产品信息、资源裁剪与发布方式；构建前执行场景、资产、脚本预检 |
| “项目 → 引擎功能模块…” | 修改已有工程的启用模块；依赖自动补齐，脚本引用和 Player 输出随之裁剪 |

按 F5 前，编辑器会保存场景、地图覆盖块、资源清单与工程文件；缺少磁盘路径或无法落盘的脏数据会阻止构建并给出提示。

### 4. 验证

```powershell
# 还原并构建无头回归工具
dotnet restore tools\StoneEngine.ConsoleVerify\StoneEngine.ConsoleVerify.csproj
dotnet build tools\StoneEngine.ConsoleVerify\StoneEngine.ConsoleVerify.csproj -c Debug --no-restore
.\tools\StoneEngine.ConsoleVerify\bin\Debug\net8.0-windows\StoneEngine.ConsoleVerify.exe

# 编辑器自检（独立自检工程，需要桌面会话）
dotnet restore src\Editor\StoneEngine.Editor.SelfCheck\StoneEngine.Editor.SelfCheck.csproj
dotnet build src\Editor\StoneEngine.Editor.SelfCheck\StoneEngine.Editor.SelfCheck.csproj -c Debug --no-restore
.\src\Editor\StoneEngine.Editor.SelfCheck\bin\Debug\net8.0-windows\StoneEngine.Editor.exe --selfcheck --smoke=90

# 指定一个可运行的 .smgproj 或工程目录做联合验证
powershell -NoProfile -ExecutionPolicy Bypass -File tools\verify-all.ps1 -Project <工程目录>
```

`ConsoleVerify` 当前可能因当前检出缺少 `templates/` 夹具而报告历史失败；它不代表本次改动失败，但也不能只看退出码。提交前应在日志中区分基线夹具缺失与新增失败，详见 [CONTRIBUTING](CONTRIBUTING.md#验证)。

### 5. 新建工程模块

必要模块固定为 **渲染 / 脚本 / 资源管理**；可选模块共 11 个：音频、视频、物理、动画、骨骼动画、粒子、触发器、瓦片地图、界面（GUI）、人工智能、存档。视频依赖音频，骨骼动画依赖动画，瓦片地图依赖物理与触发器，AI 依赖瓦片地图，存档会带入骨骼动画、动画、音频、物理、粒子、瓦片地图与触发器。

模块清单源码为 [EngineModuleCatalog.cs](src/Engine/StoneEngine.Core/EngineModuleCatalog.cs)（当前目录版本 `4`）。启用模块会同时影响脚本工程引用、运行时脚本可见类型、Player 装载与游戏构建裁剪；说明见 [引擎功能模块接入配置](docs/CodeWiki/21-engine-module-config.md)。

## 目录结构

```text
StoneEngine/
├─ src/
│  ├─ Engine/                         StoneEngine.sln（23 个项目）
│  │  ├─ StoneEngine/                 宿主、场景/Nodes/Components、输入、事件、诊断
│  │  ├─ StoneEngine.Core/            契约、元数据、几何/设置、存档/资源接口
│  │  ├─ StoneEngine.Utils/           基础工具
│  │  ├─ StoneEngine.Rendering/       渲染、相机、文本、灯光、后处理
│  │  ├─ StoneEngine.Resources/       类型化资源缓存、异步预载、清单
│  │  ├─ StoneEngine.SceneAssets/     .scene.json、SceneBuilder、组件注册表
│  │  ├─ StoneEngine.Script/          Roslyn 编译、热重载、加密脚本包
│  │  ├─ StoneEngine.Physics/         Aether.Physics2D 封装
│  │  ├─ StoneEngine.Audio/           通道音效与音乐
│  │  ├─ StoneEngine.Video/           MediaPlayer、FFmpeg 解码、PCM 重采样
│  │  ├─ StoneEngine.Animation/       剪辑、Tween、轨道、通用状态机
│  │  ├─ StoneEngine.Skeletal/        2D 骨骼动画运行时、约束、蒙皮、渲染
│  │  ├─ StoneEngine.Particles/       粒子发射与模拟
│  │  ├─ StoneEngine.Triggers/        触发区与事件回调
│  │  ├─ StoneEngine.Tilemap/         瓦片地图、流式分块、覆盖块
│  │  ├─ StoneEngine.GUI/             运行时 GUI 控件、主题、数据绑定
│  │  ├─ StoneEngine.AI/              寻路、感知、追击、AI 状态机/行为树
│  │  ├─ StoneEngine.Save/            多槽存档、迁移、各模块存档参与者
│  │  ├─ StoneEngine.ImGui/           ImGui 渲染后端、输入桥、剪贴板
│  │  ├─ StoneEngine.Runtime/         game.json、运行设置、启动器
│  │  ├─ StoneEngine.Packaging/       包格式与资产/引擎载荷
│  │  ├─ StoneEngine.Launcher/        单文件启动器存根
│  │  └─ StoneEngine.Player/          独立运行宿主
│  └─ Editor/                         StoneEngine.Editor.sln
│     ├─ StoneEngine.Editor/          ImGui 编辑器、构建/发布服务
│     └─ StoneEngine.Editor.SelfCheck/ 编辑器自检专用构建
├─ tools/                             ConsoleVerify、SelfCheck、Scaffold、Packager、
│                                     ScriptApiDocGen、SpineImport、Shaders、TilemapEditor
├─ docs/
│  ├─ CodeWiki/                       子系统原理、使用、格式与验证文档
│  └─ CoreAPI/                        宿主核心公开契约与类型索引
├─ licenses/                          第三方许可文本
├─ .github/workflows/ci.yml           Windows CI：构建、ConsoleVerify、编辑器自检
├─ Directory.Build.props              引擎根目录自动推导
├─ global.json                        .NET SDK 版本
├─ THIRD-PARTY-NOTICES.md             第三方组件与字体许可
└─ LICENSE                            MIT
```

### 解决方案边界

- `src/Engine/StoneEngine.sln`：引擎本体、模块、运行时配置、打包、启动器与 Player，不含编辑器。
- `src/Editor/StoneEngine.Editor.sln`：只包含编辑器与编辑器自检工程；引擎通过项目引用按需带入。
- 工具与瓦片地图编辑器使用各自的项目/解决方案；脚本 API 文档生成器和服务于编辑器的着色器目标文件位于 `tools/`。

## 架构分层

```text
L4  游戏工程        .smgproj + 场景/资产/脚本；由编辑器向导或独立解决方案构建
L3  编排与发布      StoneEngine.Save / Packaging / Launcher / Player / Runtime
L2  功能模块        Rendering Audio Video Physics Animation Skeletal
                    Particles Triggers Resources Tilemap GUI Script AI SceneAssets ImGui
L1  宿主与运行时    StoneEngine：EngineGame / SceneManager / Scene / Node / Component / InputPipeline
L0  基础与契约      StoneEngine.Core / StoneEngine.Utils
```

**接线规则**：`StoneEngine.Core` 声明 `I*Initializer` 等契约；游戏或 Player 在构造阶段通过 `Services.AddService` 注册实现；`EngineGame.InitializeComponents()` 按固定顺序消费：

```text
Rendering → Audio → InputPipeline → Resources → Script → Physics
→ Triggers → Particles → AI → Save → ImGui
```

可选模块通过 `[ModuleInitializer]` 自注册到 `EngineModuleRegistry`，由 Player 根据启用模块加载并调用其生命周期。未注册初始化器会被跳过，因此新增子系统必须同步接线与验证；不要新增对 `GameServiceLocator` 静态门面的依赖。核心契约详见 [CoreAPI 索引](docs/CoreAPI/README.md)。

## 文档

- **[CodeWiki 索引](docs/CodeWiki/README.md)**：按主题编号的子系统原理、使用、格式与验证文档。
- **[CoreAPI 索引](docs/CoreAPI/README.md)**：宿主生命周期、服务契约、元数据/诊断、模块/资产扩展与公开类型索引。
- [脚本 API 参考](docs/CodeWiki/11-script-api.md)：运行时脚本可见成员、脚本基类与宿主接口。
- [引擎功能模块接入配置](docs/CodeWiki/21-engine-module-config.md)：模块 ID、依赖闭包、脚本引用与发布裁剪。
- [受保护三包发布架构](docs/CodeWiki/22-secure-packaging.md)：`.exe/.gpkg/.spak` 格式、启动与解包边界。
- [2D 骨骼动画使用指南](docs/CodeWiki/25-skeletal-animation-guide.md) 与 [API 参考](docs/CodeWiki/25-skeletal-animation-api.md)。
- [贡献指南](CONTRIBUTING.md) · [更新日志](CHANGELOG.md) · [第三方许可](THIRD-PARTY-NOTICES.md)。

推荐阅读顺序：新接触引擎从 [01 架构](docs/CodeWiki/01-architecture.md) → [02 核心模型](docs/CodeWiki/02-core-model.md) → [CoreAPI 运行时生命周期](docs/CoreAPI/01-runtime-lifecycle.md) 开始，再按所做的事选择 [渲染](docs/CodeWiki/03-rendering.md) / [输入](docs/CodeWiki/04-input.md) / [物理](docs/CodeWiki/05-physics.md) / [GUI](docs/CodeWiki/10-gui.md) / [AI](docs/CodeWiki/19-ai.md) 等主题。

## 已知限制

- 目标平台为 **Windows + .NET 8**；编辑器与 Player 的渲染/输入验证需要桌面会话，无头 CI 只能覆盖不等价于真机的逻辑部分。
- 运行时脚本和编辑器内构建脚本属于**受信代码**，不是安全沙箱；打包加密旨在防随手解压/静态阅读，不抵御内存转储或逆向，不能替代服务端校验。
- 视频模块依赖仅提供 `win-x64` 的 FFmpeg 原生库，启用时包体明显增大；音频采用整轨预解码，不支持字幕、多音轨切换、硬件解码或 HDR 色调映射。分发时须遵守 LGPL 等第三方许可。
- Spine 导入器覆盖 4.0–4.3 的 JSON/二进制子集（版本与功能覆盖不同，4.3 仍有跳过项），不解析 `.spine` 工程文件，也不是骨骼编辑器；导入前请用自测与报告确认目标素材特性。
- 单文件发布与运行时脚本/安全三包有已知互斥，发布前请查 [工具与验证](docs/CodeWiki/12-tools.md) 与构建报告；编辑器的模块配置不会卸载编辑器自身面板。

## 许可证

项目代码采用 [MIT License](LICENSE)。字体、NuGet 依赖、FFmpeg 与测试素材的许可和分发义务见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) 及 [licenses](licenses/)。
