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
| 24 | 视频播放（MediaPlayer 统一入口 / VideoPlayer 抽象基类 / FFmpeg 解码与纹理采样） | [24-video-playback.md](24-video-playback.md) |
| 25 | 2D 骨骼动画系统（`StoneEngine.Skeletal` 策划方案）| [25-skeletal-animation.md](25-skeletal-animation.md)（[团队评审报告](25-skeletal-animation-review.md) · [实施验收](reviews/25-skeletal-animation/implementation-status.md)） |
| 25A | 骨骼数据格式 v1（`.skel` / `.skatlas` 冻结稿；§12–22：P2–P4 扩展）| [25-skeletal-format-v1.md](25-skeletal-format-v1.md) |
| 25-P4 | 骨骼渲染 P4：动态缓冲复用 / 渲染统计 / DebugDraw | [25-skeletal-p4-rendering.md](25-skeletal-p4-rendering.md) |
| 25-GUIDE | **2D 骨骼动画使用指南 + 完整文档地图**（按目标导航 / 快速开始 / 代码示例 / 文档全集） | [25-skeletal-animation-guide.md](25-skeletal-animation-guide.md) |
| 25-API | **2D 骨骼动画 API 参考**（107 个公开类型，完整公开签名 + XML 摘要，自动生成） | [25-skeletal-animation-api.md](25-skeletal-animation-api.md) |
| 26 | 骨骼动画 Spine 4.x JSON 导入器（`StoneEngine.SpineImport` · P1–P3a-2b 子集：含颜色/inherit/deform/drawOrder/Point/BBox/path/physics/约束 mix 时间轴/dark/rgb2/rgba2/四混合） | [26-spine-import.md](26-spine-import.md) |
| 27 | 多轨骨骼动画状态机与混合语义（`SkeletalAnimationState` · P2-C2 契约） | [27-skeletal-multitrack-state.md](27-skeletal-multitrack-state.md) |
| 28 | **骨骼动画状态机模块（复用 `.asm` 图/通用状态机）与只读骨骼详情预览** | [28-skeletal-state-machine-and-viewer.md](28-skeletal-state-machine-and-viewer.md) |
| 29 | **Spine 二进制 `.skel` 导入与版本选择（4.0/4.1/4.2 + 4.3 基础子集；无 `.spine` 工程/无骨骼编辑）** | [29-spine-binary-import.md](29-spine-binary-import.md) |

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
- 做 2D 骨骼动画：**25-GUIDE（使用指南/文档地图）→ 25-API（API 参考）** → 25（方案）→ 25A（数据格式）→ 25-P4（P4 渲染优化/DebugDraw）→ 26（Spine 导入器）/ 27（多轨状态机）；实施验收 `reviews/25-skeletal-animation/implementation-status.md`；示例工程 [templates/SkeletalDemo](../../templates/SkeletalDemo/README.md)（300 骨架压力，实测/限制见 README）。
- 播放视频、把视频当前帧作为普通纹理交给 Sprite/Shader：24（视频播放）。
- 接入 2D 骨骼动画（数据/约束/蒙皮/多轨/导入/渲染优化）：25-GUIDE → 25-API → 25 → 25A → 25-P4 → 26 / 27；示例工程 [templates/SkeletalDemo](../../templates/SkeletalDemo/README.md)（300 骨架压力，实测/限制见 README）；实施验收 [implementation-status](reviews/25-skeletal-animation/implementation-status.md)。
- 想接入存档：直接看 13（含组件接入指南全文）。

所有页面均以实际代码为准；与代码不一致处请以 [13-save-system](13-save-system.md)
等模块 README / 源码注释为准。
