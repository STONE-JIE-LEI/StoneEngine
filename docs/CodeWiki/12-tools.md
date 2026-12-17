# 12. 工具与验证

工程配套工具集中在 `tools/`，用于回归自检、脚本打包、文档生成与独立编辑器。

## 环境

- `STONE_ENGINE_ROOT`：引擎根环境变量。仓库根 `Directory.Build.props` 会自动推导为当前仓库路径，
  模板工程经 `$(STONE_ENGINE_ROOT)\src\Engine\...` 引用引擎项目；只有引擎源码在仓库外时才需显式覆盖。
- `tools/stone-build-env.sh`：构建环境（补齐 Windows 环境变量，避免 NuGet `LoadDefaultSettings` 崩；
  可通过环境变量覆盖引擎根目录）。
  ⚠️ 该脚本会把 PATH 收敛到 git 的 bin（无 grep/head/find），source 后需重建 PATH
  才能用 coreutils。
- `tools/recompile-shaders.sh`：**已自动化**（构建期 `tools/StoneEngine.Shaders` 共享 targets 自动编译
  `.fx → .mgfxo`，Debug/Release 一视同仁）；本脚本仅留作手工全量重编/诊断（`.bak` 备份、Git Bash 兼容），
  常规流程无需再跑。

## StoneEngine.SelfCheck（一键自检/冒烟）

`tools/StoneEngine.SelfCheck` 把引擎 ConsoleVerify、编辑器 `--selfcheck`、Player
`--validate/--smoke` 编排到一个控制台入口；测试代码仍保留在各自宿主内，由该入口以子进程
方式调用，避免把 ImGui/私有编辑器状态复制进测试项目。

```powershell
# 构建 + 全量检查（引擎 / 编辑器 / 最近一次 Play 输出）
dotnet run --project tools/StoneEngine.SelfCheck -- --build

# 只跑 M1 相关（引擎 PLAYBUILD + 编辑器 selfcheck + Player）
dotnet run --project tools/StoneEngine.SelfCheck -- --m1

# 指定配置 / 不带 Play 输出
dotnet run --project tools/StoneEngine.SelfCheck -- --engine --editor --configuration Release
```

- 退出码：全部 PASS 为 0；任一失败为 1。
- 日志：`%TEMP%/StoneEngineSelfCheck/<时间戳>/`（consoleverify / editor-selfcheck /
  player-validate / player-smoke 分别落盘）。
- 失败判据：进程退出码、日志中的 `FAIL` / `Unhandled exception`、超时。
- `--player` 自动选 `bin/<Config>/Play` 下最新的 `StoneEngine.Player.exe`；没有 Play
  输出时只跳过 Player 检查，不误判为失败。

## StoneEngine.Scaffold（验证/维护工具）

`tools/StoneEngine.Scaffold`（`dotnet run --project ... -- <命令>`）当前只承担**无图形设备回归/维护**能力。
**游戏项目创建的唯一入口是 StoneEngine Editor 的「新建项目」向导**（见
[21-engine-module-config.md](21-engine-module-config.md) 与 [20-startup-and-dragdrop.md](20-startup-and-dragdrop.md)）：
`Scaffold` 已移除 `new`/`create`/`init`/`all`；误调用会打印「请通过 StoneEngine Editor 新建项目」并以退出码 `2` 结束，不会写盘。

| 命令 | 功能 |
|---|---|
| `setup` | 打印当前引擎仓库根并为当前进程设置 STONE_ENGINE_ROOT（诊断用；Directory.Build.props 已自动推导，日常无需运行）|
| `smoke` / `verify` | 冒烟：探测全部引擎模块公共 API 可用 |
| `verify-save` | 存档系统端到端自检（13 阶段，**无需图形设备**，CI 回归）|
| `verify-scene` | 场景清屏色解析自检（子场景覆盖/继承/暂停，10 断言）|
| `verify-component-timing` | 组件初始化时序自检（延迟队列 8 断言）|
| `verify-shaders` | 着色器产物自检（构建期 `.fx → .mgfxo`：存在/非空/MGFX Magic，无需图形设备）|
| 其余 `verify-*`（如 `verify-sceneassets`、`verify-scene-graph`、`verify-scene-workspace`、`verify-node-types`、`verify-sprite-pivot`、`verify-scene-property-kinds`、`verify-scene-frozen` 等）| 其余无图形设备回归项（完整命令以 `Scaffold help` 输出为准）|

> **已移除的项目创建命令**：`new`、`create`、`init`、`all`。原 `new` 的模板复制/改名、`Directory.Build.props`、
> `dotnet restore` 等后台能力已并入编辑器创建流程（`EditorProject.Create` + `ProjectBuildProps.Ensure` +
> `EnsureScriptProjectFile` + 默认场景；编辑器内运行不依赖 `dotnet restore`，IDE/独立构建时按 SDK 自动还原）。
> 需要新建项目请用编辑器：启动主页「新建项目」/ 菜单「文件 → 新建 → 工程…」/ `Ctrl+Shift+N`。

**verify-save 阶段一览**（12+1）：宿主接线（枚举 Core 全部 `I*Initializer` 核对
InitializeComponents 消费 + 反射调用真实接线）→ 结构/Guid/Transform 往返 →
模块组件往返 + 派生节点排除 → 跨对象 Guid 引用两阶段回填 → Tilemap 集成 →
Tilemap 自包含（删覆盖块目录仍恢复）→ 跨进程骨架匹配 → 异步流水线 →
多槽位元数据 → 缩略图缩放 → 版本迁移（手造 v0 → 迁移 → 缺迁移优雅失败）。

> 自检可无人值守（EngineGame 不 Run 就不会建 GraphicsDevice）。
> ★ 装配相关断言必须走真实 `InitializeComponents()`，手工 new Registry+SaveSystem
> 会绕过宿主装配路径，造成验证盲区。

## StoneEngine.TilemapEditor（瓦片地图编辑器）

`tools/StoneEngine.TilemapEditor/`（WinForms）：编辑 `.xml` 地图源文件，并导出 `.setmx` 运行时二进制格式。
`SetmxExporter` **复用引擎**的 `XmlMapLoader.Construct`（XML→TileMapData）+ `SetmxWriter.Write`，
使 .setmx 与引擎直接从 .xml 加载的结果一致（firstgid / PerTile / 路径相对化逻辑同源）。

- **⚠️ 独立还原线（踩过）**：该工程**不在** `StoneEngine.sln` 内、目录下也无 `global.json`
  （走系统 SDK），因此 `dotnet restore StoneEngine.sln` **不覆盖它**。引擎的 MonoGame 依赖是浮动的
  （`MonoGame.Framework.WindowsDX` = `3.8.*`）⇒ 引擎升级 MonoGame 后，本工程输出目录仍是**旧版**
  `MonoGame.Framework.dll`，而引擎 DLL 要求新版；.NET 对「请求版本 > 目录内版本」**不做向上回滚**，
  于是调用引擎代码时抛 `FileNotFoundException: Could not load file or assembly 'MonoGame.Framework,
  Version=x.y.z'`。**现象很迷惑**：只有**导出 .setmx** 会弹「系统找不到指定的文件」，
  打开/编辑/画布/图层全部正常 —— 因为只有导出链路才第一次进引擎代码
  （`XmlMapLoader` / `SetmxWriter` 用了 `Microsoft.Xna.Framework` 类型）。
  **处置**：对本工程执行 `dotnet restore` 后重建；**不要用 `--no-restore` 构建本工程**（会一直沿用旧依赖图）。
  编辑器侧的 `DependencyDiagnostics` 会把这类异常翻成上段的中文处置提示。
- **无 GUI 导出（CI / 控制台回归）**：
  `StoneEngine.TilemapEditor.exe --export <map.xml> <out.setmx>`，退出码 0/1，
  状态（失败时含异常全文）写入 `<out.setmx>.log`。与菜单「导出 .setmx」走**同一条**
  `SetmxExporter.Export`，因此可用于无人值守回归。
- `tools/asmver.py`：只依赖标准库的 .NET 程序集元数据读取器（`python tools/asmver.py <dll>...`
  → 打印 `Name Version`）。用于核对输出目录里 DLL 的**真实 AssemblyVersion**，
  排查上面这类「请求版本 vs 实际版本」不一致。

## 脚本工具链

- `tools/StoneEngine.ScriptPackager`：把脚本打包/加密为可分发包
  （配合 [11-script.md](11-script.md) 的 ScriptPackage 系列）。
- `tools/ScriptApiDocGen`：为脚本门面 API 生成文档。

## 示例工程（仅演示/回归，不是创建入口）

> 游戏项目**只通过 StoneEngine Editor 新建项目向导创建**。`templates/` 下保留的工程是已经创建好的
> 示例工程（或历史独立宿主示例），只用于演示/回归与编辑器使用参考；它们不能再作为“手动创建项目”的模板、
> `Scaffold new` 的输入或脚手架复制源。`Scaffold` 已移除 `new`/`create`/`init`/`all`。

| 路径 | 内容 | 用法 |
|---|---|---|
| `templates/AIDemo` | AI 示例工程（`.smgproj`，含 AI 工作台/调试叠加层、`.ainav` / `.aifsm` 资产与 `GuardBrain` 等脚本；旧 v1 工程，模块语义=全量）| 编辑器「打开项目…」→ F5 |
| `templates/2d-TestProject` | 渲染实验示例工程（`.smgproj`，`RenderLab.scene.json`）| 编辑器「打开项目…」→ F5 |
| `templates/GameWorkExamples/Fruit Ninja` | 完整玩法示例工程（`.smgproj`，显式 `EnabledModules`：渲染/脚本/资源 + 音频/粒子/触发器/GUI）| 编辑器「打开项目…」→ F5 |
| `templates/EmptyProject` | 最小独立宿主示例（历史 `.csproj`：`Program.cs` + `GameEntry.cs` + `GameScene.cs` + `.Scripts` 示例）| `dotnet build`/`dotnet run`；仅演示/回归夹具，**不是编辑器工程格式、不是创建入口** |
| `templates/EngineFunctionTestProject` | GameDemo：全量功能演示（历史 `.csproj`，12+ 个演示场景，见下表）| VS 打开或 `dotnet run`；仅演示/回归，**不是创建入口** |

⚠️ `.smgproj` 示例（AIDemo / 2d-TestProject / Fruit Ninja）由编辑器打开并用 F5 构建运行（`PlayBuildService` → `StoneEngine.Player`），
不走 `dotnet build` 主 csproj；`EmptyProject` / `EngineFunctionTestProject` 是历史独立宿主工程，保留作构建/演示/回归夹具。
两者都**不是**创建新项目的途径：新项目只由编辑器向导生成。

### EngineFunctionTestProject / GameDemo 演示场景

| 场景文件 | 演示 |
|---|---|
| `MainScene` + `Level1/2/3SubScene` | 场景栈 / 子场景 / F4/F5 切关 / 常驻 HUD + 动态关内实体 / Esc 暂停递归冻结 |
| `TileMapDemoScene` | Tilemap 加载、画笔放置/破坏、碰撞剖面 |
| `TilemapChunkStressTestScene` | 分块流式压力（8400×2400×4）、F7 分块往返自检、F8 整档保存/加载往返自检、形状测试区 |
| `SaveLoadDemoScene` | 多槽位存档 / 缩略图 / 元数据（↑↓ 选槽，F8 存 / F9 读 / F10 打乱 / F11 拆骨架 / F7 删除）|
| `2DSideScrollingDemoScene` | 2D 横版（物理 + 相机跟随）|
| `TriggerDemoScene` | 触发器 Enter/Stay/Exit |
| `StateMachineDemoScene` | 动画状态机 |
| `ParticleDemoScene` | 粒子发射器/预设 |
| `ShadowDemoScene` | 2D 灯光/阴影 |
| `PostProcessingDemoScene` | 后处理链 |
| `GUITemplateDemoScene` | 控件图库 + 主题热切换 |
| `UIScene` | TabControl/滚动/锚定/绑定 |

⚠️ 这些历史模板工程不在 `StoneEngine.sln` 内：改引擎公共 API 后要单独 build 它们验证订阅方（CI 会构建
`EmptyProject.csproj` 与 `EngineFunctionTestProject.csproj`）。
