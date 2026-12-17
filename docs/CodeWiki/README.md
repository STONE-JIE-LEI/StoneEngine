# CodeWiki 文档索引

引擎技术文档（CodeWiki）按主题编号收录，从**使用 / 接入视角**描述各子系统。
编号对齐仓库根 [README.md](../../README.md) 的文档索引；13 为存档系统
（[13-save-system.md](13-save-system.md)）。

| 编号 | 主题 | 文件 |
|---|---|---|
| 01 | 架构与启动流程 | [01-architecture.md](01-architecture.md) |
| 02 | 核心模型：Node / Component / Scene | [02-core-model.md](02-core-model.md) |
| 03 | 渲染管线 | [03-rendering.md](03-rendering.md) |
| 04 | 输入系统 | [04-input.md](04-input.md) |
| 05 | 物理系统 | [05-physics.md](05-physics.md) |
| 06 | 音频系统 | [06-audio.md](06-audio.md) |
| 07 | 动画系统 | [07-animation.md](07-animation.md) |
| 08 | 粒子与触发器 | [08-particles-triggers.md](08-particles-triggers.md) |
| 09 | Tilemap 瓦片地图 | [09-tilemap.md](09-tilemap.md) |
| 10 | GUI 框架 | [10-gui.md](10-gui.md) |
| 11 | 运行时脚本 | [11-script.md](11-script.md) |
| 12 | 工具与验证 | [12-tools.md](12-tools.md) |
| 13 | 存档系统（格式规范 + 组件接入 + 版本迁移）| [13-save-system.md](13-save-system.md) |
| 14 | 资源加载与管理（类型化缓存 + 引用计数 + 异步预载 + 发布打包）| [14-resources.md](14-resources.md) |
| 15 | 编辑器（ImGui 场景编辑器 + 场景资产）| [15-editor.md](15-editor.md) |
| 16 | 组合场景（多场景 / 子场景：格式 + 装配 + 工作区）| [16-scene-graph.md](16-scene-graph.md) |
| 17 | 独立 Play 运行与工程目录布局（F5/F6 / game.json / 输出目录）| [17-play-and-layout.md](17-play-and-layout.md) |
| 18 | 引擎级配置与 EngineGame 组件检查器 | [18-engine-settings.md](18-engine-settings.md) |
| 19 | AI 系统（寻路 / 追击 / 感知 / AI 状态机 / 行为树）| [19-ai.md](19-ai.md) |
| 20 | 启动主页、最近项目与纹理拖拽 | [20-startup-and-dragdrop.md](20-startup-and-dragdrop.md) |
| 21 | 引擎功能模块接入配置与项目创建向导 | [21-engine-module-config.md](21-engine-module-config.md) |
| 22 | 受保护三包发布架构（游戏资产包 / 脚本包 / 引擎包）| [22-secure-packaging.md](22-secure-packaging.md) |
| 23 | 渲染分辨率与窗口等值虚拟分辨率（Native/Scale/FixedHeight） | [23-render-resolution.md](23-render-resolution.md) |

## 阅读建议

- 新接触引擎：先读 01（架构）→ 02（核心模型）→ 04（输入）→ 03（渲染）。
- 做场景/玩法：02 + 04 + 07（动画）+ 05（物理）。
- 做瓦片世界：09（Tilemap）→ 13（存档的 Tilemap 集成节）。
- 做界面：10（GUI）；GUI 最小编辑器与下一阶段可视化编辑交接见
  [../GUI-HANDOFF.md](../GUI-HANDOFF.md)。
- 发布/分发与资产加密：22（三包：引擎包 `.exe` + 资产 `.gpkg` + 脚本 `.spak`）；画面清晰度/性能与窗口口径：23。
- 做「根场景 + 关卡/UI 子场景」的组合场景：16。
- 调画面清晰度/性能（渲染分辨率）或排查窗口/字体缩放口径：23。
- 加载/管理纹理、清单、图集等资产：14（资源加载与管理）。
- 做敌人 AI / 寻路 / 追击 / 状态机：19（AI 系统）；演示工程 `templates/AIDemo`（示例工程仅供演示/回归，不是创建入口）。
- 想接入存档：直接看 13（含组件接入指南全文）。

所有页面均以实际代码为准；与代码不一致处请以 [13-save-system](13-save-system.md)
等模块 README / 源码注释为准。
