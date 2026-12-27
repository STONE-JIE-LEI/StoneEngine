# CodeWiki 文档索引

CodeWiki 从**原理、使用与验证**角度记录 StoneEngine 各子系统：架构、数据格式、模块边界、编辑器工作流和已知限制。文档基线为 2026-12-24 的 `main`（`v1.0.0` 之后的未发布开发状态）。

- 想查**核心公开 C# 契约、调用关系和全部公开类型**：见 [CoreAPI 文档索引](../CoreAPI/README.md)。
- 想查**运行时脚本可用成员**：[脚本 API 参考](11-script-api.md)。
- 想查**2D 骨骼动画**：从 [使用指南](25-skeletal-animation-guide.md) 与 [API 参考](25-skeletal-animation-api.md) 开始。

> 当前仓库检出不含历史提交中的 `templates/` 示例工程及证据图片；本文中涉及这些路径的内容仅作为历史验收记录或素材来源说明，不表示文件存在于当前检出。`30`–`37` 与 `25-*-review` 等是按时间记录的根因/评审档案，不代表当前所有数字与阶段状态；功能使用以对应主文档与源码为准。

## 主题文档

| 编号 | 主题 | 文件 |
|---|---|---|
| 01 | 架构、分层与启动接线 | [01-architecture.md](01-architecture.md) |
| 02 | 核心模型：Node / Component / Scene、更新与对象池 | [02-core-model.md](02-core-model.md) |
| 03 | 渲染管线、相机、灯光、后处理与叠放次序 | [03-rendering.md](03-rendering.md) |
| 04 | 输入系统：设备、动作、上下文、输入层与消费 | [04-input.md](04-input.md) |
| 05 | 物理系统 | [05-physics.md](05-physics.md) |
| 06 | 音频系统 | [06-audio.md](06-audio.md) |
| 07 | 动画：剪辑、状态机、Tween 与轨道 | [07-animation.md](07-animation.md) |
| 08 | 粒子与触发器 | [08-particles-triggers.md](08-particles-triggers.md) |
| 09 | Tilemap 瓦片地图 | [09-tilemap.md](09-tilemap.md) |
| 10 | GUI 框架（控件、主题、数据绑定、双向绑定） | [10-gui.md](10-gui.md) |
| 11 | 运行时脚本（编译、热重载、可见性与安全边界） | [11-script.md](11-script.md) |
| 11-API | 脚本 API 参考（生成段记录当前可见成员） | [11-script-api.md](11-script-api.md) |
| 12 | 工具与验证（ConsoleVerify / SelfCheck / Scaffold / SpineImport / 构建） | [12-tools.md](12-tools.md) |
| 13 | 存档系统（格式、参与者和版本迁移） | [13-save-system.md](13-save-system.md) |
| 14 | 资源加载与管理（缓存、引用计数、异步预载、清单） | [14-resources.md](14-resources.md) |
| 15 | 编辑器（ImGui 技术栈、场景资产、使用与验证） | [15-editor.md](15-editor.md) |
| 16 | 组合场景（多场景/子场景：格式、装配与工作区） | [16-scene-graph.md](16-scene-graph.md) |
| 17 | 独立 Play、工程目录、三包构建与 `game.json` | [17-play-and-layout.md](17-play-and-layout.md) |
| 18 | 引擎级配置与 EngineGame 组件检查器 | [18-engine-settings.md](18-engine-settings.md) |
| 19 | AI 系统（寻路、追击、感知、状态机、行为树） | [19-ai.md](19-ai.md) |
| 20 | 启动主页、最近项目与纹理拖拽 | [20-startup-and-dragdrop.md](20-startup-and-dragdrop.md) |
| 21 | 引擎功能模块接入配置与项目创建向导 | [21-engine-module-config.md](21-engine-module-config.md) |
| 22 | 受保护三包发布架构 | [22-secure-packaging.md](22-secure-packaging.md) |
| 23 | 渲染分辨率与窗口等值虚拟分辨率 | [23-render-resolution.md](23-render-resolution.md) |
| 24 | 视频播放（MediaPlayer、FFmpeg 解码、时间缩放与生命周期） | [24-video-playback.md](24-video-playback.md) |

## 2D 骨骼动画与 Spine 导入

| 文档 | 内容 |
|---|---|
| [25-skeletal-animation-guide.md](25-skeletal-animation-guide.md) | **使用指南与文档地图**：数据、运行时、渲染与集成路径 |
| [25-skeletal-animation-api.md](25-skeletal-animation-api.md) | **API 参考**：公开类型、签名与说明 |
| [25-skeletal-animation.md](25-skeletal-animation.md) | 模块方案、阶段划分与验收结论（设计基线，含历史记录） |
| [25-skeletal-format-v1.md](25-skeletal-format-v1.md) | `.skel` JSON / `.skatlas` 图集 / `.skelb` 封装格式 |
| [25-skeletal-p4-rendering.md](25-skeletal-p4-rendering.md) | 动态缓冲复用、渲染统计与 DebugDraw |
| [25-skeletal-animation-review.md](25-skeletal-animation-review.md) | 团队设计评审归档 |
| [reviews/25-skeletal-animation/implementation-status.md](reviews/25-skeletal-animation/implementation-status.md) | 实施进度、验收记录与待办（历史快照） |
| [26-spine-import.md](26-spine-import.md) | Spine 4.x JSON 导入器：映射、选项与支持范围 |
| [27-skeletal-multitrack-state.md](27-skeletal-multitrack-state.md) | 多轨骨骼状态机与混合语义 |
| [28-skeletal-state-machine-and-viewer.md](28-skeletal-state-machine-and-viewer.md) | `.asm` 状态机桥接与只读骨骼预览 |
| [29-spine-binary-import.md](29-spine-binary-import.md) | Spine 二进制 `.skel` 导入与版本选择（4.0–4.3 子集） |

> 当前导入器覆盖 JSON 与二进制子集，4.3 仍有跳过/限制项；不支持 `.spine` 工程文件解析，也不提供骨骼编辑。导入前请用 `StoneEngine.SpineImport --self-test` 并阅读导入报告。

## 专题变更与根因记录

以下文章主要记录一次问题定位、修复验收或界面调整，适合查阅背景；其中测试计数、阶段结论与模板路径可能是当时状态，不应作为后续回归基线。

| 编号 | 记录 |
|---|---|
| 30 | [全局异常捕获（GlobalExceptionGuard）](30-global-exception-guard.md) |
| 31 | [Fsm 循环 ExitTime 与 Bool 条件](31-fsm-loop-exit-bool-conditions.md) |
| 32 | [骨骼预览的 trim/atlas 根因](32-skeleton-viewer-trim-atlas-fix.md) |
| 33 | [骨骼预览界面简化](33-skeleton-viewer-clean-ui.md) |
| 34 | [Spine 曲线绝对时间/绝对数值归一化](34-spine-curve-absolute-handles.md) |
| 35 | [预览热同步、锚点、RigidBody2D 与 Gizmo 体验](35-editor-viewer-anchor-rigidbody-gizmo.md) |
| 36 | [编辑器稳定性第六批](36-editor-stability-batch-six.md) |
| 37 | [全局脚本 CurrentScene 与 GUI 事件失败](37-global-script-currentscene-gui-events.md) |

## 架构方案与交接

| 编号 | 方案 |
|---|---|
| 38 | [Editor ImGui 通用属性编辑组件化交接方案（Inspector/EngineSettings/PPEF/Canvas/Particle/Theme/GUI/Track/Anim/Graph 通用属性行已全部迁移完成（含共享自定义 Drawer 与 opt-in 手势合并）；2026-12-27 追加 Inspector 增强（向量并排、可注册属性列表面板、可检索资产选择器）；剩余仅为有意保留的专用画布/列表/操作 UI）](38-editor-property-editors-handoff.md) |
| 39 | [编辑器 UI 重构：Unity / Godot 风格统一深色工作台、设计系统与文案规范](39-editor-ui-redesign.md) |
| 40 | [编辑器节点选择顺序（图层 → Order，正序/倒序）与「选择穿透」候选列表](40-editor-selection-order-penetration.md) |
| 41 | [节点包围盒纳入旋转：选中框 / 拾取 AABB 随节点旋转变化](41-editor-rotated-node-aabb.md) |
| 42 | [新建项目「一点击就弹回主界面」：Esc key-repeat 误取消向导](42-editor-new-project-wizard-escape-repeat-fix.md) |
| 43 | [聚焦输入框立刻失焦、无法输入：Esc 残留 + ImGui InputText 重复 Esc](43-editor-stuck-escape-input-focus-fix.md) |

## 推荐阅读路径

- **新接触引擎**：01 架构 → 02 核心模型 → [CoreAPI 运行时生命周期](../CoreAPI/01-runtime-lifecycle.md) → 04 输入 → 03 渲染。
- **做玩法**：02 核心模型 → 04 输入 → 07 动画 → 05 物理 → 08 粒子/触发器。
- **做瓦片世界或 AI**：09 Tilemap → 19 AI → 13 存档（Tilemap 覆盖块与参与者）。
- **做界面**：10 GUI（含主题、布局与双向绑定）；只有编辑器/调试扩展才使用 ImGui。
- **做 2D 骨骼动画**：25-GUIDE → 25-API → 25A 格式 → 25-P4 渲染 → 26/29 导入器 → 27 多轨状态机。
- **导入或发布素材**：24 视频；26/29 Spine 导入；21 模块配置；22 三包架构；17 目录与构建契约。
- **查公开契约**：[CoreAPI 索引](../CoreAPI/README.md)：生命周期、服务接线、资源/存档扩展、元数据与类型索引。

## 维护约定

- 功能说明以当前源码、csproj 与构建脚本为准；模块 ID、依赖、`CatalogVersion` 和项目数量统一引用 [EngineModuleCatalog.cs](../../src/Engine/StoneEngine.Core/EngineModuleCatalog.cs) / 解决方案文件，避免在多个文档手写漂移。
- 历史评审页与根因记录请保留日期和结论上下文；若流程/接口已变化，在主文档或页首加状态说明，不把旧数字回填为“当前全部通过”。
- 失效的模板/证据链接改为文字路径或补上“仅在历史提交中包含”的说明；新增相对链接必须可解析。
- 文档改动与 API/行为改动同 PR 提交；构建与验证命令见 [CONTRIBUTING](../../CONTRIBUTING.md)，核心契约变动同步 [CoreAPI](../CoreAPI/README.md)。
