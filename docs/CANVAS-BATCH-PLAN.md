# 画布批量操作 + 吸附增强 + 性能 + 脚本接入（阶段 3 施工计划）

> 前置：`docs/CANVAS-HANDOVER.md`（约定/坑/阶段 1-2 交付）。
> 本文只写**这一阶段要做什么、怎么拆、怎么验**。施工按 S1→S5 顺序，每阶段独立可构建可回滚。
> **九宫格（P2.2）已延期**，不在本阶段范围（见 §6）。

## 0. 目标（用户原话）

> 编辑器批量操作模块（包含吸附增强：矩形中心/圆心/端点/中点/顶点）→ 优化性能 → 脚本全面接入与运行时操作功能。

## 1. 现状核实（带证据）

| 能力 | 状态 | 证据 |
|---|---|---|
| 图元写入门面（AddShape/RemoveShape/MoveOrder/MoveToLayer/AddLayer/SetLocked/SetVisible/IsEditable） | ✅ 已有 | `CanvasShapeAsset.cs:119-258` |
| `Revision` 全局单调戳 + `Changed` + `BatchScope` | ✅ 已有 | 同上 `:62/:69/:90` |
| 图元 `Locked` / `GroupId` 字段 + `.cvsh` 序列化（`locked` / `group`） | ✅ 已有 | `CanvasShape.cs:38/41`、`CanvasShapeAssetJson.cs:66/88-89` |
| 脚本拿画布节点 | ✅ 已有 | `Node.As<TNode>()` `Node.cs:307` |
| **多选** | ❌ 只有 `SelectedShapeId` 单个 | `CanvasEditSession.cs:60` |
| **编组行为**（点一个选全组） | ❌ 只有字段，无逻辑 | — |
| **剪贴板**（复制/粘贴/剪切/原地复制） | ❌ 全无 | — |
| **画布态 Delete 抢回** | ❌ 会删整节点 | `EditorUi.cs:1543` 唯一分支 |
| **吸附锚点** | ⚠️ 只有矩形「左/中/右 × 上/中/下」 | `CanvasSnapEngine.SnapMove` `:72` |
| **网格叠加** | ❌ 无 | — |
| **历史面板** | ❌ 无 | — |
| **批量脚本 API** | ⚠️ 只能逐个调 | `CanvasShapeAsset` 无批量方法 |

## 2. 架构决策（先定，再写代码）

**D1 多选状态放会话，主选语义不变。**
`CanvasEditSession` 增加 `HashSet<string> SelectedShapeIds`；`SelectedShapeId` 保留 = **主选**（最后一次点击的那个）。
所有旧调用（检查器、手柄、属性面板）零改动。主选必须 ∈ 选中集（不变量，加断言）。

**D2 手柄只给主选，拖动作用于整组。**
多选时出 4 个手柄会有"拖哪个"歧义 ⇒ 手柄只画主选；拖动任一选中图元 = 整组同 delta。
缩放/旋转（若后续加）只改主选。

**D3 吸附升级为「锚点集」，纯函数、可断言。**
`CanvasSnapEngine` 增加：
```csharp
[Flags] enum SnapAnchor { None=0, RectCorners=1, RectCenters=2, CircleCenter=4, Endpoints=8, Midpoints=16, Vertices=32, All=... }
static bool TryGetAnchors(CanvasShape shape, SnapAnchor mask, Span<Vector2> buffer, out int count);
static Vector2 SnapMoveByAnchors(RectangleF movingBounds, Vector2 proposedDelta, ..., out SnapAnchor hit);
```
- 目标侧：其它图元的同类锚点 + 画布区域（内容框/设计尺寸）+ 网格（兜底）。
- **锚点来源按形状类型**：矩形 → 4 角 + 4 边中点 + 中心；圆/椭圆/扇形 → 圆心（+ 上下左右极值点）；线/折线/多边形 → 端点 + 顶点 + 线段中点；文本 → 包围盒 4 角 + 中心。
- 命中阈值仍是 `CanvasSnapThresholdPx`（屏幕像素 → 局部长度），网格兜底逻辑保留。

**D4 剪贴板是进程内静态仓，不是系统剪贴板。**
`CanvasShapeClipboard`：`Copy(IEnumerable<CanvasShape>)` / `HasContent` / `Paste(int n)`（偏移 `(8,8)×n`，n>16 归零）。
粘贴走会话（一次撤销单元），落点是**当前活动图层**，粘贴后自动选中新图元。

**D5 Delete/Ctrl+C/V/A 在画布作用域内抢回。**
`EditorUi.HandleShortcuts`：在 GUI 会话分支之后、节点删除分支之前，加画布会话分支（`ActiveCanvasSession != null && Scope.IsCanvasContent`）。

**D6 编组 = 扁平 `GroupId`，不做容器。**
点中组内任一成员 ⇒ 选中全组（同层）；`Group`/`Ungroup` 两个命令写/清 `GroupId`（一次撤销）。组跨图层不合并。

**D7 锁定语义：可选中、不可写。**
图元锁：仍可点选（否则解不了锁），拖动/属性写入被拒（`IsEditable` 已经这么设计）。
图层锁：整层只读，点选允许、拖拽拒绝。

**D8 性能口径（这一阶段就要定死，不能等 S4 再补）**
- 拖动**手势期间不产快照**：`BeginGesture` 记 before，`EndGesture` 才 `PushSnapshot`（现有 API 已支持，检查是否每帧 Push）。
- 吸附目标列表在**手势开始时构建一次**（`_snapTargets` 缓存），拖动中不再遍历资产。
- 网格叠加：屏幕间距 < 4px 不画；线数 > 2000 自动按步长抽稀。
- 诊断量（静态只读）：`CanvasEditController.LastSnapTargetBuilds`、`CanvasEditSession.SnapshotCount`、`CanvasSnapEngine.LastAnchorTests`，供断言与 F3 面板读取。

**D9 脚本接入 = 复用同一门面，不加平行 API。**
- 补齐批量方法：`RemoveShapes(IEnumerable<string>, bool force=false)`、`SetLockedMany` / `SetVisibleMany`、`MoveOrderMany`。
- 运行时**不做**多选 UI；脚本侧批量 = 循环 + `BatchScope` 合并通知。
- `CanvasNode.ContentVersion`（已有）作为"内容变了"的唯一判据，编辑器按它重烤/重绘（阶段 2 已接）。

## 3.0 施工进度（2026-11-18 第一轮）

| 阶段 | 状态 | 证据 |
|---|---|---|
| S1 多选 + 整组拖动 + 锚点吸附 + Delete 抢回 | ✅ 完成 | 自检 `吸附锚点 PASS`（矩形 9 / 线 3 / 圆 5，X=103 Y=87，阈值外保持、NaN 免疫）；`画布批量操作 PASS`（全选 3、整组平移三个都动、手势期快照 +0、提交 +1、一次撤销全回） |
| S2 剪贴板 + 编组 | ✅ 完成 | 同上断言里的「复制 3 粘贴 3（偏移 8）」；`CanvasEditSession.GroupSelected/UngroupSelected` + 检查器批量按钮 |
| S3 锁定/可见性 + 网格叠加 + 历史面板 | ✅ 完成 | 批量「隐藏/锁定」+ 面板按钮；内容网格 `CanvasOverlay.DrawGrid`（仅内容编辑态，屏幕间距 <4px 按 2 的幂抽稀、线数 >2000 再抽）；历史面板（`CommandStack.UndoLabels/RedoLabels` + 点击连续撤销 + 重做一条） |
| S4 性能 | ✅ 完成 | `CollectTargets` 统一目标构建（手势开始一次，`LastSnapTargetBuilds` 可断言）；`SelfCheckCanvasBatchPerf`：1000 图元 → **9000 目标点 1ms**、锚点测试 54000 次/吸附 0ms、网格抽稀 0.5px→×8、10000 单位区域 1681 条线（上限 2000） |
| S5 脚本接入 | ✅ 完成（文档 + 断言） | 门面批量 `RemoveShapes/SetVisibleMany/SetLockedMany/MoveToLayerMany`；`CANVASBATCHAPI_ALL_PASS`（BatchScope 只发 1 次 Changed + 锁定守卫）；`docs/CANVASNODE-CONVENTIONS.md §5.5` 脚本示例。**Scaffold `verify-canvas-batch` 未加**（CV 已覆盖同一逻辑，避免两处重复断言漂移） |

**收尾状态**：S1–S5 全部落地，唯一偏离计划的是"Scaffold verify 示例"改为 CV 断言 + 文档示例。

## 3. 阶段拆分与验收

### S1 多选 + 整组拖动 + 吸附锚点 + Delete 抢回
改动：`CanvasEditSession`（多选/组选/手势）、`CanvasEditController`（整组 delta、锚点吸附、目标缓存）、`CanvasSnapEngine`（锚点 API）、`CanvasOverlay`（多选高亮）、`EditorUi`（快捷键抢回）、`CanvasNodeInspectorSection`（选中计数 + 批量按钮）。
验收：
- `CANVASSNAP_ALL_PASS`：12 种锚点命中/阈值外/网格兜底/NaN 安全；矩形中心与圆心各一例。
- `CANVASBATCH_ALL_PASS`：多选 3 个平移 (10,10) ⇒ 三个都动；一次 Undo 全部回滚；`SnapshotCount` 手势期间不增长。
- 自检：**画布态 Delete ⇒ 节点仍在、图元 −1**；Ctrl+A 选中当前层全部。

### S2 剪贴板 + 编组
改动：新增 `CanvasShapeClipboard`、会话 `Copy/Paste/Cut/Duplicate/Group/Ungroup`、检查器按钮、`EditorUi` 快捷键。
验收：`CANVASCLIP_ALL_PASS`（复制粘贴 Id 不重复、偏移递增、跨节点粘贴落到活动图层）；`CANVASGROUP_ALL_PASS`（点一个选全组、解组后独立、跨层不合并）。

### S3 锁定/可见性 + 网格叠加 + 历史面板
改动：会话批量锁/显、`CanvasOverlay` 网格（抽稀）、`EditorUi` 历史标签（`UndoLabels/RedoLabels` O(1)）。
验收：`CANVASLOCK_ALL_PASS`；网格抽稀断言（>2000 条时步长翻倍且仍对齐内容框）。

### S4 性能（基于 D8 的度量，不猜）
改动：吸附目标缓存、拖动期零快照、批量写入走 `BatchScope`、诊断量接 F3。
验收：`CANVASPERF_ALL_PASS`：1000 图元资产下，拖动一帧 `LastSnapTargetBuilds == 0`（命中缓存）、快照 0 次；批量删除 200 个图元 ≤ 1 次 `Changed`。

### S5 脚本接入与运行时批量 API
改动：`CanvasShapeAsset` 批量方法 + XML 示例；`docs/CANVASNODE-CONVENTIONS.md` 补「脚本侧批量写入」；Scaffold 加一个 verify 脚本示例。
验收：`CANVASSCRIPT_ALL_PASS`（脚本 `As<CanvasNode>()` → 批量删/改可见 → `Revision` 递增、`Changed` 次数符合 `BatchScope`）。

## 4. 破坏性变更

| 项 | 影响 | 处理 |
|---|---|---|
| `CanvasEditSession.SelectedShapeId` 语义 | 变为"主选" | 旧调用零改动；新增不变量断言（主选 ∈ 选中集） |
| **无 `.cvsh` 版本变化** | `group`/`locked` 已在 v4 序列化 | 不需要迁移 |
| 批量方法新增 | 纯追加 | — |

## 5. 不在本阶段

- 九宫格（延期，见 §6）。
- 画布内富文本/自动换行。
- 运行时多选 UI、运行时画布内编辑。

## 6. 九宫格（P2.2）延期说明

| 项 | 状态 |
|---|---|
| 核心 `NineSliceDrawer`（切片/降级/Tile + 断言） | ✅ 已交付、可用 |
| GUI `BackgroundImageLayout.NineSlice` + 4 边宽 + 中央模式 | ⚠️ 可用但**没有编辑规则**：不能预览、不能按九宫格拖边、不能从图集选块 |
| Sprite 九宫格（4 边宽 + 中央模式） | ⚠️ 同上 |
| 画布 `CanvasNineSliceCommand` | ✅ 已补（2026-11-21，含属性面板与 JSON） |

**状态（2026-11-21）**：已按"恢复入口"补齐画布图元 + 边宽编辑/预览面板，GUI 下拉与 Sprite 分组同时恢复。
唯一缺口是**图集选块**（`.sepa` → `SourceRect` 的拖拽交互），字段与序列化已就位。
代码保留（不与批量操作冲突）；Sprite 检查器分组已标注「九宫格（未完成）」避免误用。
