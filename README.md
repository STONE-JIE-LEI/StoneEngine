# StoneEngine

基于 **.NET 8 + MonoGame（WindowsDX）** 的 2D 游戏引擎。以 **Node 树 / Component 组合**为骨，
渲染/脚本/资源管理为必要模块，物理/音频/动画/粒子/触发器/Tilemap/GUI/AI/存档为按需可选模块：
新建项目向导逐项选择，脚本工程只引用已接入模块，游戏构建只输出已启用模块的引擎 DLL。
详见 [引擎功能模块接入配置](docs/CodeWiki/21-engine-module-config.md)。

---

## 特性一览

| 领域 | 能力 |
|---|---|
| 场景 | 场景栈（Push/Pop/Change）、子场景叠加、冻结/恢复、清屏色按 VisibleSubScene 继承 |
| 组件模型 | 组件延迟初始化队列（先 AddComponent 后挂场景 / 先挂场景后 AddComponent 均安全）、对象池（IPoolable）|
| 渲染 | 虚拟分辨率=实际窗口（Player 随 resize 自动跟随）+ 可调**渲染分辨率**（世界层 Native/Scale/FixedHeight，UI 后置叠加不受影响）、SpriteBatch 扩展图元、Camera2D（像素对齐/平滑跟随/GetViewToScreenMatrix）、Sprite/Text/Canvas、2D 灯光（Point/Spot/Directional/Texture + 阴影）、后处理链、DebugDraw 世界空间叠层 |
| 输入 | 输入层栈（DebugConsole → UI → GamePlayer）+ 消费模型、按键/鼠标/轴动作（InputAction）、事件订阅（MouseDown/Up/Move/Wheel/KeyDown/Up）|
| 物理 | Aether Physics2D 封装：RigidBody2D + Box/Circle/Polygon 碰撞体、碰撞层/触发器/单边/传感器、射线（RaycastHit2D）、懒初始化同步；可选**帧间渲染插值**（`PhysicsController.InterpolationEnabled`，opt-in，仅渲染期生效不改逻辑 Transform） |
| Tilemap | Setmx v6 加载/写入（RLE 分块）、Tiled 兼容加载、分块流式（千万级瓦片按相机半径装/卸）、碰撞/事件区/对象生成 Functional 组件、覆盖块（override）存档自包含；覆盖块写盘走后台串行队列（同块合并 + `FlushPendingWrites`/`Save()` 落盘保证） |
| 动画 | 剪辑播放器 Animator、状态机（AnimationStateMachine + 黑板/条件/过渡）、Tween 属性动画、轨道播放 TrackPlayer |
| 骨骼动画 | 可选 `StoneEngine.Skeletal` 模块（L2，纯自研，不依赖 Spine/第三方运行时）：`.skel`/`.skatlas` 数据格式（v1 + P2/P3/P4 扩展）、多皮肤/蒙皮网格、IK/Transform/Path/Physics 约束、槽颜色/inherit/deform/drawOrder、双色染色与四混合模式、Clipping/LinkedMesh、多轨混合/交叉淡化、事件/存档、`.asm` 状态机桥接（`IAnimationClipHost`）、Spine 4.x JSON 自研导入器、`.skelb` 容器（v1 容器，非紧凑编码）；P0–P4 自动验收通过（Round 9：ConsoleVerify PASS 2405 / FAIL 5 仅既有 SD01/02/05/09/10；SKEL 439/0、SKELBIN 29/0、P3B 7/7、P4V 17/17、SKELDBG 6/6；`--bench` pass=9/fail=0/blocked=1；SkeletalDemo run7 61.94fps/24.1MB PASS、`--validate` exit 0；H2 已修复）；GPU 实屏/像素对拍与 F3/Profiler 人工待办；H1 5 条 SD 基线保留（不写全量回归全绿）；示例 `templates/SkeletalDemo` |
| 音频 | 通道式音效（Category/3D 定位）、MusicPlayer、AudioFormat 加载 |
| 视频 | 可选 `StoneEngine.Video` 模块：统一入口 **`MediaPlayer`**（`[UniqueComponent]`，继承 Sprite 的抽象基类 `VideoPlayer`，视频与 AudioSource 音频语义合一；`VideoPlayer` 不再出现在「添加组件」列表）+ `VideoClip` 加载器 + FFmpeg 8.1 LGPL 解码；支持 MP4/MOV/WebM/MKV/AVI/WMV/FLV/MPEG-TS 等主流容器，当前帧实时写入普通 `Texture2D`，可播放/暂停/停止/精确 Seek/循环/倍速；`MediaPlayer` 装载时自动拆分视频轨与音频轨（48 kHz 立体声 PCM），音频经 `AudioSystem.PlayDynamic` 声道池接入分类/主音量、静音、`PauseAll/ResumeAll`、Pitch/Pan 与 2D 空间衰减（无 AudioSystem 时退回 `DynamicSoundEffectInstance`，无设备自动静音降级）；**完整响应场景/子场景/节点时间缩放**（`ITimeScaleAware` + PCM 重采样），降低 TimeScale/慢动作时视频与音频同速，冻结 0× 暂停声画，支持任意正倍率而非 Pitch 的 0.5–2× 限制；**节点禁用即暂停音频、启用从原位置续播**（不重载剪辑/不叠加声道；初始禁用节点上 `PlayOnStart` 不偷跑），编辑器重建场景销毁旧场景并释放音频 |
| 粒子 | 发射器 + 曲线/渐变（ParticleEmitterData/Presets）、CPU 模拟 |
| 触发器 | Trigger/TriggerTarget（Enter/Stay/Exit、区域形状裁剪、跨场景触发、可以存档持久化）|
| AI | 网格寻路（NavGrid + A* 4/8 邻域 + 视线平滑 + 分帧寻路服务）、追击（Steering + ChaseAgent：直接追击↔寻路跟随/重寻路/卡住恢复）、感知（视锥/视线/听觉）、AI 状态机（黑板条件/AnyState/优先级，`.aifsm`）、轻量行为树；编辑器 AI 工作台（导航网格绘制/A* 测试/追击预览/状态机编辑）+ 视口 AI 叠加；演示工程 `templates/AIDemo` |
| GUI | 即时/保留混合 2D GUI：Button/Label/Panel/TabControl/TextBox/ComboBox/ListBox/GameForm/RichTextBox 等、主题系统（XML 换肤不重建）、数据绑定 |
| 脚本 | 运行时 C# 脚本（Roslyn 编译 + 热重载，**受信代码**：无内容扫描/沙箱，仅 ALC 拦截非白名单程序集与原生库）、脚本包加密分发（`.spak` AES-GCM，密钥内嵌入口程序集 = 混淆级） |
| 存档 | 多槽位二进制存档、元数据/缩略图、Tilemap 覆盖块自包含、异步三阶段保存、版本迁移管道 |
| 场景资产 | 声明式 `.scene.json`（节点树 + 组件属性）、SceneBuilder 文档→场景、组件工厂注册表、编辑器与运行时共用 |
| 编辑器 | `StoneEngine.Editor`（ImGui 技术栈）：工程/场景管理、视口漫游与选择、层级树、属性检查器（[SceneProperty] 元数据）、**Unity 风格图标化文件/内容资源管理器**（左文件夹树 / 右文件大图标网格；右键新建/重命名/删除，删除进回收站；C#/JSON/XML/FX 原生文本徽标，PNG/JPG/GIF/BMP/TIFF 等图像原生格式徽标，WAV/MP3/FLAC 等音频与 MP4/MKV/WEBM 等视频原生格式徽标）、StoneEngine Logo 窗口与 exe 图标、**2D 几何节点预设（圆形/椭圆/三角形/矩形/正方形/圆角矩形/菱形/线段，高分辨率 + 线性过滤放大）**、**默认视口右键快捷菜单（添加/复制/原地复制/粘贴/剪切/删除节点、视口缩放）**、F5 独立运行（安全三包输出）/ F6 视口预览、撤销/重做、资源导入；视图 → 性能面板（最小 Profiler：FPS/帧耗时/固定步/分配/GC/内存/渲染统计） |
| 工具 | `StoneEngine.Scaffold`（setup/smoke/verify-* 无图形设备验证与维护；已移除 `new`/`all` 项目创建入口）、脚本打包器、API 文档生成器 |

---

## 目录结构

```
StoneEngine/
├── src/
│   ├── Engine/                  # 引擎本体（StoneEngine.sln，20 个项目）
│   │   ├── StoneEngine.Utils/       # L0 基础工具
│   │   ├── StoneEngine.Core/        # L0 契约：I*Initializer / ISave* / 元类型（无引擎依赖）
│   │   ├── StoneEngine/             # L1 宿主+运行时：EngineGame、SceneManager、Scene、Node/Component、InputPipeline
│   │   ├── StoneEngine.Rendering/   # L2 渲染
│   │   ├── StoneEngine.Physics/     # L2 物理（Aether）
│   │   ├── StoneEngine.Audio/       # L2 音频
│   │   ├── StoneEngine.Video/       # L2 视频（统一入口 MediaPlayer / VideoPlayer 抽象基类 / VideoClipLoader / FFmpeg 音视频解码，可选模块）
│   │   ├── StoneEngine.Animation/   # L2 动画（剪辑/状态机/Tween/轨道）
│   ├── StoneEngine.Skeletal/    # L2 可选骨骼动画（纯自研：数据/运行时/约束/蒙皮/渲染/DebugDraw；`.skel`/`.skatlas`/`.skelb`）
│   │   ├── StoneEngine.Particles/   # L2 粒子
│   │   ├── StoneEngine.Triggers/    # L2 触发器
│   │   ├── StoneEngine.Resources/   # L2 资源管理（类型化缓存 + 引用计数 + 异步预载）
│   │   ├── StoneEngine.Tilemap/     # L2 瓦片地图
│   │   ├── StoneEngine.GUI/         # L2 GUI 框架
│   │   ├── StoneEngine.ImGui/       # L2 ImGui 集成（自持渲染后端 + 输入桥 + 剪贴板）
│   │   ├── StoneEngine.SceneAssets/ # L2 场景资产（.scene.json 读写 + SceneBuilder + 组件工厂注册表）
│   │   ├── StoneEngine.Script/      # L2 运行时脚本
│   │   ├── StoneEngine.AI/          # L2 AI（寻路/追击/感知/AI 状态机/行为树）
│   │   ├── StoneEngine.Runtime/     # 启动器 + game.json 清单/窗口设置/输出校验
│   │   ├── StoneEngine.Player/      # 新增：独立运行宿主（编辑器 F5 构建并启动）
│   │   └── StoneEngine.Save/        # L3 存档编排模块
│   └── Editor/                  # 编辑器（独立解决方案，不包含引擎项目节点）
│       ├── StoneEngine.Editor.sln
│       └── StoneEngine.Editor/  # ImGui 编辑器 + Play/ 构建服务
├── templates/
│   ├── AIDemo/                  # AI 示例工程（.smgproj，编辑器打开；演示/回归，不是创建入口）
│   ├── SkeletalDemo/            # 300 骨架压力示例（48 骨 / 共享 SkeletonData / 运行期 FPS·内存采集；P4；见 README）
│   ├── SpineSombreroDemo/       # 免费 Spine 4.2 完整 Sombrero（16 骨/1 idle）→ 自研导入器 → 新工程（3 实例错峰；PolyForm NC 仅非商业；见 README）
│   ├── 2d-TestProject/          # 渲染实验示例工程（.smgproj，编辑器打开；演示/回归，不是创建入口）
│   ├── GameWorkExamples/        # 完整玩法示例工程（.smgproj，编辑器打开；演示/回归，不是创建入口）
│   ├── EmptyProject/            # 最小独立宿主示例（旧 csproj；构建/脚本回归夹具，不是创建入口）
│   └── EngineFunctionTestProject/ # 全量功能演示（旧 csproj；演示/回归，不是创建入口）
├── tools/
│   ├── StoneEngine.Scaffold/    # 无图形设备验证/维护自检（项目创建已统一到编辑器向导）
│   ├── StoneEngine.ScriptPackager/  # 脚本打包/加密分发
│   ├── ScriptApiDocGen/         # 脚本 API 文档生成
│   ├── StoneEngine.ConsoleVerify/   # 无窗口控制台等价回归
│   ├── StoneEngine.SelfCheck/   # 一键回归工具
│   ├── StoneEngine.TilemapEditor/   # WinForms 瓦片地图编辑器（独立解决方案）
│   ├── StoneEngine.SpineImport/     # 自研 Spine 4.x JSON → Stone `.skel/.skatlas` 导入器（P2–P3 子集；smoke 153）
│   └── stone-build-env.sh / recompile-shaders.sh
├── docs/CodeWiki/               # 引擎技术文档（按主题编号，见 §文档索引）
├── _temp/                       # 本地临时归档（已忽略，不提交）
├── LICENSE                      # MIT 许可证
├── CHANGELOG.md                 # 版本变更记录
└── CONTRIBUTING.md              # 参与开发与验证说明
```

**解决方案划分**
- `src/Engine/StoneEngine.sln`：引擎项目 + 独立运行宿主 `StoneEngine.Player`，不含编辑器。
- `src/Editor/StoneEngine.Editor.sln`：只含编辑器项目；引擎项目通过 `ProjectReference` 传递构建。
- 工具项目（`tools/StoneEngine.TilemapEditor` 及 `tools/*`）保持独立解决方案。

---

## 架构分层

```
L4  游戏工程 ──────────────────────────────────────────
      templates/*        （MyGame : EngineGame，构造时注册服务）
L3  编排层  ──────────────────────────────────────────
      StoneEngine.Save    参与各模块参与者，提供跨模块能力（存档）
L2  功能模块 ──────────────────────────────────────────
      Rendering  Physics  Audio  Video  Animation  Particles  Triggers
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

> ⚠️ 存档等子系统请使用原生 `Services.AddService/GetService`。`GameServiceLocator`
> 仅保留兼容（2026-12-15 已修 `Get<T>()` 丢弃已注册实例导致重复实例化的问题、`ScanAssembly`
> 的 `iface.GetType()` 旧 bug 也已修，但仍不建议新代码使用该静态门面）。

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

- 需 .NET SDK **8.0.422**（仓库根、`src/Engine`、`src/Editor` 均有 `global.json`）。
- **不需要设置 `STONE_ENGINE_ROOT` 环境变量**：仓库根目录的 `Directory.Build.props` 会自动把
  引擎根目录推导为当前仓库路径。只有把引擎源码放在仓库外、需要显式指定时，才设置
  `STONE_ENGINE_ROOT` 覆盖（`source tools/stone-build-env.sh` 仍可用）。
- 依赖使用标准 NuGet 还原。离线环境可把 `--source` 指向本地 NuGet 缓存（例如
  `dotnet restore --source "<本地缓存目录>"`），再 `dotnet build -c Debug --no-restore`。

### 2. 构建

```bash
# 引擎（含独立运行宿主）
cd src/Engine
dotnet build StoneEngine.sln -c Debug

# 编辑器（会同时构建 Player 并复制 PlayerHost）
cd ../Editor
dotnet build StoneEngine.Editor.sln -c Debug
```

> **自检代码独立工程（Tier 3 自检外移）**：产品编辑器 `StoneEngine.Editor`（Debug/Release）**均不编入** 10 个 `*SelfCheck.cs`
> （约 13.6k 行），仅保留 `EditorApp.SelfCheckStubs.cs` 薄桩（调用自检入口打印“未包含自检代码”并以退出码 2 失败）。
> 自检专用可执行 = 独立工程 `src/Editor/StoneEngine.Editor.SelfCheck/`（编译整套编辑器源码 + 自检分部）：
> `dotnet build src/Editor/StoneEngine.Editor.SelfCheck/StoneEngine.Editor.SelfCheck.csproj -c Debug --no-restore`
> ⇒ `src/Editor/StoneEngine.Editor.SelfCheck/bin/Debug/net8.0-windows/StoneEngine.Editor.exe --selfcheck --smoke=90`。
> 一键工具 `tools/StoneEngine.SelfCheck` 会自动构建并运行该产物；`StoneEngine.Editor.sln` 已包含该工程。

### 2.1 工程目录

```text
<工程根>/
├─ MyGame.smgproj
├─ Data/{Scenes,Content}          # Content/Saves 存档也在这里
├─ CSharpProject-NET8.0/{Scripts,bin,obj,*.csproj,*.slnx}
└─ Builds/{Debug,Release}/{.staging,MyGame}     # MyGame 内只有三个受保护包
```

旧工程（根下 Content/Scenes/Scripts/Saves）打开时自动迁移；资源扫描只走 Content。

### 2.2 运行游戏（编辑器 Play）

- **F5**：落盘当前工程 → 构建三包输出 → 启动 `<项目名>.exe`（自解压引擎包/Launcher）独立窗口。
  输出目录：`<项目根>/Builds/<Debug|Release>/<项目名>/`，**只含三个受保护文件**：
  `<项目名>.exe`（自解压引擎包 + 启动器）、`<项目名>.gpkg`（加密游戏资产包）、
  `<项目名>.spak`（加密脚本包）。不再生成 `Content/`、`Scenes/`、`Scripts/`、`game.json`、
  `Player.exe` 等明文文件；双击 `<项目名>.exe` 即可独立运行（详见 [22-secure-packaging.md](docs/CodeWiki/22-secure-packaging.md)）。
  启动器将引擎/资产解密到 `%LOCALAPPDATA%\StoneEngine\Packages`，存档与日志在
  `%LOCALAPPDATA%\StoneEngine\Games\<项目名>\{Saves,Logs}`；脚本仍在内存解密、不落盘。
- **Shift+F5**：停止独立游戏进程。
- **F6 / Shift+F6**：进程内视口预览（快速调试；存档测试面板也在这里使用）。
- **运行 → 引擎设置...**：调整物理/音频/场景管理器/粒子总系统/输入/脚本等 EngineGame 级组件；
  配置仅 F6/F5 运行期生效，F6 停止后恢复编辑态。
- **运行设置 → 构建配置**：可选 profile 并编辑版本/产品名；F5 前会做场景/资产引用/脚本编译预检，
  失败时不破坏上一次可运行输出，并显示 `BUILD_PASS/FAIL` 报告摘要。M1b 支持可选的
  “裁剪未引用资源”（保守闭包）、win-x64 自包含/单文件发布；**所有构建统一输出受保护三包**，
  不再提供明文脚本或普通文件夹输出选项（旧工程的旧模式字段自动按安全三包执行）。
- **运行 → 引擎设置 → 渲染 → 渲染分辨率**：可调世界层渲染分辨率（原生/比例缩放/固定高度）；
  虚拟分辨率与后备缓冲始终等于实际窗口大小，随拖拽/全屏同步（详见 [23-render-resolution.md](docs/CodeWiki/23-render-resolution.md)）。
- F5 前会自动保存场景、脏 `.setmx`、`Content/assets.json` 与 `.smgproj`；若场景没有磁盘路径或瓦片地图无法落盘，会明确阻止并提示原因。

### 3. 新建游戏工程

游戏项目**统一通过 StoneEngine Editor 的「新建项目」向导创建**（唯一入口）：

1. 启动编辑器，在启动主页点「新建项目」，或使用菜单「文件 → 新建 → 工程…」/ 快捷键 `Ctrl+Shift+N`；
2. 向导第 1 步填写项目名称与工程根目录；
3. 第 2 步选择引擎功能模块：渲染/脚本/资源管理为必要模块（锁定），其余 10 个可选模块按需勾选，依赖自动补齐；
4. 第 3 步确认后创建：生成 `.smgproj`、`Data/{Content,Scenes}`、`CSharpProject-NET8.0/`（脚本 csproj/slnx）、
   `Directory.Build.props`（记录引擎源码根，脚本 IDE 工程无需手工配置 `STONE_ENGINE_ROOT`）与默认场景，并直接进入编辑器。

> `StoneEngine.Scaffold` **不再提供 `new`/`create`/`init`/`all`** 手动创建项目（调用会提示请用编辑器并返回非 0）。
> `templates/` 下的工程仅作演示/回归用途，**不是项目创建入口**：`AIDemo`、`2d-TestProject`、
> `GameWorkExamples/` 是 `.smgproj` 编辑器示例（编辑器「打开项目…」→ F5）；`EmptyProject`、
> `EngineFunctionTestProject` 是历史独立宿主示例（仍可用 `dotnet build`/`run` 做回归演示）。

### 4. 回归自检（CI 可用）

```bash
# 一键：构建 + 引擎 ConsoleVerify + 编辑器 selfcheck + Player validate/smoke
dotnet run --project tools/StoneEngine.SelfCheck -- --build

# 只跑 M1 相关
dotnet run --project tools/StoneEngine.SelfCheck -- --m1

dotnet run --project tools/StoneEngine.Scaffold -- verify-save          # 存档端到端
dotnet run --project tools/StoneEngine.Scaffold -- verify-scene         # 清屏色解析
dotnet run --project tools/StoneEngine.Scaffold -- verify-component-timing  # 组件时序

# GitHub Actions 中同样会运行 ConsoleVerify 与编辑器 --selfcheck
# 本地完整验证（需要指定一个可运行工程）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\verify-all.ps1 -Project <你的工程目录>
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
| 19 | AI 系统（寻路 / 追击 / 感知 / AI 状态机 / 行为树）| [docs/CodeWiki/19-ai.md](docs/CodeWiki/19-ai.md) |
| 20 | 启动主页、最近项目与纹理拖拽 | [docs/CodeWiki/20-startup-and-dragdrop.md](docs/CodeWiki/20-startup-and-dragdrop.md) |
| 21 | 引擎功能模块接入配置与项目创建向导 | [docs/CodeWiki/21-engine-module-config.md](docs/CodeWiki/21-engine-module-config.md) |
| 22 | 受保护三包发布架构（游戏资产包 / 脚本包 / 引擎包）| [docs/CodeWiki/22-secure-packaging.md](docs/CodeWiki/22-secure-packaging.md) |
| 23 | 渲染分辨率与窗口等值虚拟分辨率 | [docs/CodeWiki/23-render-resolution.md](docs/CodeWiki/23-render-resolution.md) |
| 24 | 视频播放（MediaPlayer 统一入口 / VideoPlayer 抽象基类 / FFmpeg） | [docs/CodeWiki/24-video-playback.md](docs/CodeWiki/24-video-playback.md) |
| 25 | 2D 骨骼动画系统（`StoneEngine.Skeletal` 方案 / 评审 / 实施验收）| [docs/CodeWiki/25-skeletal-animation.md](docs/CodeWiki/25-skeletal-animation.md)（[团队评审](docs/CodeWiki/25-skeletal-animation-review.md) · [实施进度与验收](docs/CodeWiki/reviews/25-skeletal-animation/implementation-status.md)） |
| 25A | 骨骼数据格式 v1（`.skel` / `.skatlas` 冻结稿；§12–22 扩展：P2–P4）| [docs/CodeWiki/25-skeletal-format-v1.md](docs/CodeWiki/25-skeletal-format-v1.md) |
| 25-P4 | 骨骼渲染 P4：动态顶点/索引缓冲、渲染统计、DebugDraw | [docs/CodeWiki/25-skeletal-p4-rendering.md](docs/CodeWiki/25-skeletal-p4-rendering.md) |
| 25-GUIDE | **2D 骨骼动画使用指南 + 文档地图**（快速开始/示例/文档全集） | [docs/CodeWiki/25-skeletal-animation-guide.md](docs/CodeWiki/25-skeletal-animation-guide.md) |
| 25-API | **2D 骨骼动画 API 参考**（107 个公开类型 · 完整公开签名） | [docs/CodeWiki/25-skeletal-animation-api.md](docs/CodeWiki/25-skeletal-animation-api.md) |
| 26 | 骨骼动画 Spine 4.x JSON 导入器（`StoneEngine.SpineImport`）| [docs/CodeWiki/26-spine-import.md](docs/CodeWiki/26-spine-import.md) |
| 27 | 多轨骨骼动画状态机与混合语义 | [docs/CodeWiki/27-skeletal-multitrack-state.md](docs/CodeWiki/27-skeletal-multitrack-state.md) |
| 28 | 骨骼动画状态机模块（复用 `.asm` 图/通用状态机）与只读骨骼详情预览 | [docs/CodeWiki/28-skeletal-state-machine-and-viewer.md](docs/CodeWiki/28-skeletal-state-machine-and-viewer.md) |
| 29 | Spine 二进制 `.skel` 导入（4.0/4.1/4.2 + 版本选择；4.3 待第三批；无 `.spine`/无骨骼编辑） | [docs/CodeWiki/29-spine-binary-import.md](docs/CodeWiki/29-spine-binary-import.md) |

> 骨骼动画入口：**25-GUIDE（使用指南/文档地图）→ 25-API（API 参考）→ 25（方案）→ 25A（数据格式）→ 25-P4（渲染优化/DebugDraw）→ 26（Spine 导入器）/ 27（多轨状态机）**；实施进度/验收见 [implementation-status](docs/CodeWiki/reviews/25-skeletal-animation/implementation-status.md)；示例工程 [templates/SkeletalDemo](templates/SkeletalDemo/README.md)（300 骨架压力，实测与限制见 README；P0–P4 自动验收通过（Round 9），H2 已修复、H1 基线保留；GPU 实屏/F3 人工待办）。

---

## 许可证

本项目采用 [MIT License](LICENSE)。随引擎分发的第三方组件与字体许可详见
[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
