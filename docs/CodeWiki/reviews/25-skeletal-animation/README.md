# 25-skeletal-animation 评审工作底稿

本目录是 2026-12-19 团队评审的**原始工作底稿**，共 7 份；由 `lead` 汇总、裁决并写入 [../../25-skeletal-animation-review.md](../../25-skeletal-animation-review.md)。

| 文件 | 分工（共享任务） | 主要内容 |
|---|---|---|
| [01-module-catalog.md](01-module-catalog.md) | module-catalog / task-1 | 模块目录版本 3→4、计数、闭包、构建/测试接线、§9 逐行核对 |
| [02-runtime-core.md](02-runtime-core.md) | runtime-core / task-2 | 数学/继承/分解、IK/Transform/Path/Physics、时间轴/混合、`.asm` 桥接、预算与夹具清单 |
| [03-render-assets.md](03-render-assets.md) | render-assets / task-3 | 数据格式、Spine 4.x 导入、渲染器/批处理/相机/模板/Shader、资产命名 |
| [04-editor-save.md](04-editor-save.md) | editor-save / task-4 | 组件生命周期、检查器/预览/素材图标、存档、人工冒烟流程 |
| [05-diagram.md](05-diagram.md) | diagram / task-5 | 原图逐节点/逐箭头核对、阶段标注、问题 D-01..D-16、修正 Mermaid |
| [06-verification.md](06-verification.md) | verification / task-6 | 本机基线实测、§12/§13 验收矩阵、`SKELB01–09`、人工 M1–M10、命令 |
| [07-risk-decisions.md](07-risk-decisions.md) | risk-decisions / task-7 | 许可证公开源核查、范围/阶段一致性、预算可测性、用户决策台账、缺失验收 |

## 阅读约定

- **行号**：底稿引用的是**评审前**的 `25-skeletal-animation.md`（526 行）；评审后正文已做修订，部分行号发生偏移。
- **证据等级**：底稿保留各自 `[已确认] / [推断] / [未验证]` 标注；`lead` 在总报告中对高严重度结论抽样复核并裁决。
- **状态**：7 个共享任务均为 `completed`；评审期间未改 `src/`，未回滚工作树；只有 `docs/` 下的评审报告、原始底稿、架构图与方案正文修订是本次新增/修改。
- **后续（2026-12-20）**：本目录 7 份底稿保持 12-19 评审原始记录，不随后续实现改写；P1–P4 的实现/验收/收尾状态见 [implementation-status.md](implementation-status.md)（P4 进行中：§19；.skelb §22 / 渲染 P4 [25-skeletal-p4-rendering.md](../../25-skeletal-p4-rendering.md)）。
- **未验证**：未运行的测试、未实测的性能和 Mermaid 实际渲染等限制见总报告 §10 与各底稿。
- **用户决策**：总报告 §6 记录 5 项已发出但未在超时前收到答复的问题；推荐值仅为暂定默认，不是已批准决定。
