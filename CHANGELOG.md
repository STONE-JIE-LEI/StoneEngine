# 更新日志

本项目遵循 [Keep a Changelog](https://keepachangelog.com/) 风格，版本号采用
[语义化版本](https://semver.org/lang/zh-CN/)。

## [Unreleased]

### 新增

- **引擎功能模块接入系统**：必要模块固定为渲染、脚本、资源管理；Audio/Physics/Animation/
  Particles/Triggers/Tilemap/GUI/AI/Save 为按需可选模块，带自动依赖闭包与额外第三方引用（Physics→Aether）。
- **新建项目三步向导**：项目名称/路径 → 引擎功能模块配置 → 确认创建；每一步校验通过才能下一步；
  支持已有工程「项目 → 引擎功能模块…」设置窗口。
- 脚本工程 `.Scripts.csproj` 按启用模块生成 ProjectReference，并禁传递引用以防可选模块命名空间泄漏；
  运行期 Roslyn scope 与脚本工程/构建预检/Player 使用同一模块解析结果。
- 构建输出按模块配置裁剪未启用模块 DLL/PDB/XML、模块独占第三方与 deps；EngineGamePackages 引擎包
  同样按工程模块集生成；GameProjectValidator 双向校验模块 DLL。
- Player 改为动态模块宿主：可选模块以 `[ModuleInitializer]` 自注册 `IEngineModule`，
  按 `game.json.EnabledModules` 加载并驱动服务注册、场景绑定、Tick；SceneAssets/Script 已去可选模块硬依赖。

### 变更

- `.smgproj` 格式版本升为 2，新增 `EnabledModules`；旧 v1 工程兼容为全量模块。
- `ScriptBehaviour.StateMachine` 属性移除；启用 Animation 模块时用 `Get<AnimationStateMachineComponent>()`。
- `build-info.json` 新增 `enabledModules`/`excludedModules`/`moduleCatalogVersion`；构建缓存版本升为 2。

### 已知限制

- 单文件发布（SingleFile）不支持显式模块子集裁剪（会明确报错）；旧工程/未配置清单保持全量兼容。
- 编辑器自身仍为全功能宿主；模块配置约束脚本可见性、Player 加载与游戏构建输出，不卸载编辑器面板。
- Tilemap→Physics/Triggers、AI→Tilemap、Save→六个可选模块是本轮保留的真实依赖闭包。

## [1.0.0] - 2026-12-17

首个正式发布版本。

### 新增

- **引擎**：2D/3D 渲染、物理、音频、动画、粒子、触发器、Tilemap、
  GUI、ImGui、运行时脚本、场景资产、存档、AI 等模块。
- **编辑器**：基于 ImGui 的 `StoneEngine.Editor`，提供场景/节点/组件编辑、
  属性检查器、资源导入、撤销/重做、F5 独立运行构建与 F6 视口预览。
- **启动主页**：启动时可从最近项目列表打开工程，支持新建、打开、移除最近项目。
- **拖拽工作流**：纹理可从内容列表、预览大图、项目文件面板或 Windows 资源管理器
  拖入视口，在落点创建绑定该纹理的 Sprite 节点。
- **工程格式**：`.smgproj` 增加 `FormatVersion`（当前为 1）；旧格式继续读取。
- **工具**：`tools/StoneEngine.Scaffold`、`StoneEngine.ConsoleVerify`、
  `StoneEngine.SelfCheck`、`StoneEngine.TilemapEditor`、脚本打包器与 API 文档生成器。
- **模板**：`EmptyProject`、`EngineFunctionTestProject`、`AIDemo`、`2d-TestProject`。

### 修复

- 修复编辑器 IME 中文输入在多个输入消费者之间的冲突。
- 修复新建名为 `MyGame` 的脚手架工程时入口类名冲突。
- 修复编辑器纹理拖拽到视口后无法创建节点的问题。
- 修复使用 `--project` 正常启动时工程未加载的问题。

### 发布工程

- 仓库根 `Directory.Build.props` 自动定位引擎源码，不再要求手动配置环境变量。
- 根目录临时日志、截图、旧交接文档和构建产物已清理或移出源码树。
- 工具项目统一归入 `tools/`。
- 增加 MIT `LICENSE`、第三方许可说明、贡献指南、CI 工作流和版本记录。

### 已知限制

- 正式版发布目标为 Windows + .NET 8。
- 编辑器与 Player 的图形运行需要 Windows 桌面会话；CI 中的自检步骤需使用 Windows Runner。
