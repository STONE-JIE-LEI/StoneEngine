# 动画状态机编辑器：布线优化 + 节点标签换行（设计说明）

> 背景：状态节点与过渡条件增多后布线混乱、复杂度呈指数级增长；状态节点上显示动画名的标签
> 超出节点边界被裁剪。
> 目标：① 布线可读性随规模增长保持稳定（减少交叉与视觉干扰）；② 标签支持换行适配节点尺寸。
> 状态：**P1 / P2 已实施并验证（2026-10-16）——见文末「7. P1 实施记录」「8. P2 实施记录」**；P3 待排期（每阶段独立可构建、可验证）。

---

## 0. 现状诊断（已读代码定位）

| # | 根因 | 代码位置 | 表现 |
|---|------|----------|------|
| 1 | 端口单点汇聚：每个方向仅 1 个锚点（节点左/右中点） | `GraphAlgorithms.PortCanvasPos` | 所有出线从同一点爆发成扇形；入线汇聚于一点 |
| 2 | 固定「右出→左入」横向贝塞尔，无方位判断 / 无分离 / 无避障 | `GraphAlgorithms.EdgeCurve`（控制点仅横向偏移） | 目标在左侧时绕行全图；反向边剪式交叉；曲线穿越节点 |
| 3 | 标签单行裸绘 + 16 字符硬截断 | `GraphRenderer.DrawNodes`（属性行 `Substring(0,16)`）、`StateMachineGraphHost.GetEdgeSummary`（摘要截断） | 动画名溢出节点边界（诉求 2 直接原因）；连线标签互相堆叠 |
| 4 | 无视觉层级：所有边等权重、等透明度绘制 | `GraphRenderer.DrawEdges` | 交叉处不可追踪，"哪条线连哪"靠猜 |

---

## 1. 布线优化方案（三层结构）

### 1.1 端点层：端口槽位分离

- `PortCanvasPos(node, io)` 增加槽位重载：锚点沿节点边缘均匀分布，**间距 ≥ 14 画布单位**；
- 端口命中/创建吸附最近合法槽位；新连线自动分配下一个空槽；
- `GraphPort.Index` 字段已存在（当前恒 0）——升级为真实槽位号，数据结构不变；
- 效果：同边缘多条出线呈梳齿状平行出发，单点"扇形爆炸"消失。

### 1.2 形状层 A：方位感知出入边

- 按源 → 目标相对方位选择出入边缘，主导组合四种：
  - 目标在右：右出 → 左入（现状）
  - 目标在左：**左出 → 右入**（现状缺失，绕行全图的主因）
  - 目标在上/下：顶出 → 底入 / 底出 → 顶入
- 回边（目标在源左上/左下远距）走画布外侧通道（左外环 / 右外环）；
- 节点的多方向端口在各自边缘独立分配槽位。

### 1.3 形状层 B：通道化正交圆角路由

- 渲染形态：三次贝塞尔 → **"横平竖直 + 8px 圆角"折线**；
- 通道分级：节点之间的空隙视为垂直/水平通道带；同通道多条线按 lane 错开（8~10px）；
- 简单避障：路径段与节点矩形相交时偏移到最近空通道（确定性算法，不做全局 A*，稳定可测）；
- 方向表达：终点箭头（已有）+ 选中/悬停时方向流动虚线；
- 命中测试同步升级：`DistanceToBezier` → 折线段距离（`DistancePointToSegment` 已存在，直接复用采样逻辑）。
- 理由：增密场景下正交交叉是"清晰的十字"，人眼可沿线追踪；自由曲线交叉不可追踪。

### 1.4 信息层：多过渡聚合

- 同一对「源 → 目标」的多条过渡合并为 **1 条渲染线 + `×N` 徽标**；
- 悬停徽标展开条件摘要列表；点击徽标逐条选中编辑（复用现有 `DrawConditionList`）；
- 数据模型不变（落盘仍为多条 `GraphEdge`），仅渲染 + 命中层聚合——**直接消灭"过渡条件增多 ⇒ 重叠线爆炸"**。

### 1.5 视觉层级：聚焦模式（Focus + Context）

- 三档透明度：
  - 常态：连线 45% 细线（1.4px），标签只显示精简摘要；
  - 悬停/选中节点：相关连线 100% 加粗（2.2px），无关元素降到 15% 幽灵化；
  - 选中单条边：加粗 + 流动虚线动画；
- 现有 `GraphInteraction.HoverNode / HoverEdge` 可直接复用，改动集中在 `GraphRenderer.DrawEdges` 入参扩展；
- 连线与标签同样做视口粗裁剪（节点已有，连线补齐）。

### 1.6（P3）布局自动化与打磨

- 一键「整理布局」：Sugiyama 分层（拓扑分层 + 层内重心排序减交叉）+ 16px 网格吸附；
- 通道手动微调：选中连线后可拖动其垂直通道段切换 lane；
- 运行时激活路径高亮（配合 Play 预览，当前激活状态发光 + 激活过渡高亮）。

---

## 2. 标签体系（诉求 2 完整方案）

### 2.1 文本换行

- **排版以画布单位为唯一口径**（字号、行高、断行宽度都按画布语义计算），绘制时随 zoom 换算 ⇒
  任何缩放下"所见即布局"，行数不随 zoom 抖动；
- 断行优先级：空格 > `_` `.` `-` 分隔符 > 驼峰边界 > CJK 字符间 > 任意字符兜底；
- 绘制走 `ImDrawList.AddText(font, fontSize, pos, col, text, wrap_width)`，
  测量走 `CalcTextSize(text, wrap_width)`（ImGui 原生换行能力）；
- 字号随 zoom 缩放 clamp 到 [8, 16]，低于阅览阈值（zoom < 0.55 标签隐藏）保持既有行为。
- 备选（改动更小）：保持固定屏幕字号 + 屏幕空间换行预算——代价是行数随 zoom 变化，实施前定夺。

### 2.2 节点高度自适应

- `所需高度 = header + padding + Σ行高 + padding`；渲染取 `max(node.Height, 所需高度)`；
- 行数增加 → 节点自然变高，不截断、不溢出；
- 超长单 token 兜底：中间省略（保留头尾，如 `player_...cycle`）。

### 2.3 信息分级（节点卡片）

- 属性区改为两级排布：**label 行（小号灰）+ 值行（正常色，可折行多行）**；
- 主属性（动画剪辑）完整展示；次要属性压缩一行缩略；更细的编辑仍在右侧检查器；
- 标题行保持现状（状态名 + 头色条）。

### 2.4 连线标签

- 默认精简摘要（首条件 + `+N`）；悬停/选中显示完整条件列表；
- 透明度跟随连线聚焦档位一起降（幽灵化时标签一起淡出）；
- 视口内标签做简单栈式纵向避让，避免互相叠压。

---

## 3. 关键交互效果清单

| 场景 | 行为 |
|------|------|
| 悬停状态节点 | 该节点及其全部进出连线高亮，其余元素幽灵化 |
| 悬停连线 | 线加粗、完整条件浮出；点击 → 右侧栏编辑条件 |
| 悬停 `×N` 徽标 | 展开该对节点的条件摘要列表 |
| 从端口拖出新连线 | 预览折线实时跟随，吸附最近合法槽位；新线自动占空槽 |
| 拖动节点 | 所有相关连线实时重路由（正交跟随），松手后一条 Undo 入栈（现有机制） |
| 缩放 < 55% | 标签隐藏、徽标保留——保护低缩放下的结构可读性 |
| 「整理布局」按钮（P3） | 一键分层布局 + 通道重排 |
| 选中连线（P3） | 可拖动通道段换 lane 微调 |

---

## 4. 阶段拆分与验证

| 阶段 | 内容 | 主要改动文件 | 验证 |
|------|------|--------------|------|
| **P1** | 文本换行引擎 + 节点高度自适应 + 两级排布 + 连线标签分级 + 聚焦模式 | `GraphRenderer.cs`、新增 TextLayout 纯函数、`GraphEditorPanel.cs`（入参） | ConsoleVerify 新段落：`WrapText` 拼接还原 == 原文、每行 ≤ maxWidth、高度计算断言；编辑器 A/B 截图 |
| **P2** | 端口槽位 + 方位感知 + 正交圆角路由 + 避障 + 聚合徽标 | `GraphInteraction.cs`（GraphAlgorithms 路由纯函数）、`GraphRenderer.cs`、`GraphEditorPanel.cs`（命中/吸附） | ConsoleVerify：槽位互不重叠、路径不穿节点（采样断言）、同场景交叉数前后统计对比；截图 |
| **P3** | 自动布局（Sugiyama）+ 通道微调 + 运行时激活高亮 | 新增布局纯函数 + 交互扩展 | 布局断言（层序稳定、交叉数下降）+ 截图 |

### ★ P2 必做回归项（命中测试同步升级）

正交路由落地后，`HitTestEdge` 必须从贝塞尔距离改为折线距离；
否则会出现"看得到连线但点不中"的交互回归——实施时作为该阶段验收的一部分。

---

## 5. 兼容性与风险

- **数据格式零改动**：坐标、连接关系（节点 Id + Port Index）语义不变——纯渲染/交互层改造，
  `.asm` 与场景文件向后兼容；
- `Port Index` 从"恒 0"升级为真实槽位号：加载旧档后端口号会按需重分配（构建期计算，非持久化语义），风险低；
- 正交路由在画布单位下计算，`MinZoom 0.35` 下依然成立；
- 字体随 zoom 缩放绘制（P1 主推）需确认 ImGui 图集放大清晰度（zoom ≤ 1.25 区间无损）；
  备选方案见 2.1。

---

## 7. P1 实施记录（2026-10-16）

### 7.1 交付内容

| 文件 | 内容 |
|------|------|
| `UI/Graph/GraphTextLayout.cs`（新增） | 纯函数换行引擎：`WrapLines(text, maxWidth, measure)` + `RequiredCardHeight`。断点优先级 空格 > `_ . - / : \` > 驼峰 > CJK > 字符级强拆兜底（不丢字符、不死循环）；测量函数**注入**（无 ImGui 依赖，可无窗口断言） |
| `UI/Graph/GraphFocus.cs`（新增） | 聚焦档位纯函数：`ResolveEdgeFocus(...)` → Normal/Emphasized/Ghosted；`ShowsLabel`。规则：悬停边 > 悬停节点；选中项不幽灵化（降为 Normal）；无悬停=全常态 |
| `UI/Graph/GraphRenderer.cs` | `DrawNodes` 重写：字号 `clamp(全局字号×zoom, 10, 24)`、换行宽 `(Width−2×8)×zoom`（**画布口径** ⇒ 行数与 zoom 无关）、两级排布（label 灰行 + 值行可折行）、渲染高 `max(存储高, 所需高)`（只影响绘制、不写回数据）；`DrawEdges` 重写：视口粗裁剪 + 聚焦配色/线宽 + 幽灵化不画标签（zoom < 0.55 整体隐藏标签，既有策略） |
| `UI/Graph/GraphHost.cs` | 默认接口方法 `GetEdgeTooltip`（向后兼容，返回 null） |
| `UI/Graph/StateMachineGraphHost.cs` | 实现 `GetEdgeTooltip`：多行提示（过渡 源→目标 / 逻辑 AND·OR / 条件列表 / 时长 / 退出时间 / 自环标记） |
| `UI/Graph/GraphEditorPanel.cs` | `DrawEdges` 传入 hover 上下文；连线悬停 tooltip；`SelfCheckFittedZoom`（自检只读）；自检浮动窗口 460→**670 宽**（左缘 930，见 7.4） |
| `UI/EditorUi.cs` | 冒烟文档：Run 节点 X 360→280（收窄内容宽以保 fit ≥ 0.55）；clip 换长名 `animations/player/PlayerRunCycle_01`（让换行真帧可见）；相位机 case 1 新增**反向断言**（fit 已完成且 zoom ≥ 0.55，否则 throw） |
| `tools/StoneEngine.ConsoleVerify` | 新增 `GRAPHP1` 段 **25 条断言**：换行 9（拼接还原==原文 / 每行≤限 / 断点优先级 / CJK / 强拆兜底）+ 高度 3 + 聚焦真值表 13 + 边 tooltip 4；段末哨兵 `GRAPHP1_ALL_PASS` |

### 7.2 与设计稿的差异（3 项，均为收紧）

1. **换行实现**：设计 2.1 拟用 ImGui 原生 `AddText(wrap_width)`；实际改为**自研切段+贪心装箱**（理由：原生 wrap 按空白断行，对无空格的长资产名会整段溢出；且无法离线断言）。
2. **字号 clamp**：设计写 [8,16]，实际 `[10,24]`（下限 10 = 可读性底线；上限 24 = 深度放大时不虚）。
3. **兜底策略**：设计 2.2 拟"中间省略"，实际**字符级强拆不丢字符**（省略号丢信息，与"完整显示"目标冲突）。

### 7.3 验证证据（全部实测）

| 通道 | 结果 |
|------|------|
| 6 目标构建 | 主 sln / Scaffold / Editor / TilemapEditor / EmptyProject / EngineFunctionTestProject **全部 0 错误、EXIT=0**（实测耗时 15~46s/项 = 真实编译；产物 mtime 核对新鲜） |
| ConsoleVerify | `GRAPHP1_ALL_PASS`（25/25 PASS）；全量 FAIL 均为既有脚本侧基线（M2.1×2、SCRIPTANIM/BOM/XFADE/EDGEHIT 等，与本次无关） |
| verify-save | PASS（142 项 [OK]、0 FAIL，13 阶段全一致） |
| 编辑器自检 ×5 | EXIT=0 全绿；新反向断言（zoom ≥ 0.55）在每轮实际执行并通过 |
| 截帧取证 | 图面板节点区：**两行换行文本完整落在卡片内**（0 截断）、Run 卡明显高于 Idle 卡（高度自适应）、端口/选中边/tooltip 摘要正常；A/B 双跑节点区 **0 像素差异**（全局仅 0.18% 差异，全在动画面板上部，属既有 UI 帧时序） |
| 不变量 | 视口中心区非黑 **1148/38400 逐位保持**（面板加宽未侵入截图断言区）；根节点数=5、相机闭环 PASS |

### 7.4 冒烟取证链路的三处加固（为什么改冒烟而不是只改代码）

截帧是排版类改动的**唯一**视觉验证通道，但原冒烟布局下画布仅约 136px 宽 ⇒ auto-fit 缩到
MinZoom 0.35 < 0.55 文本门限 ⇒ **正文根本不绘制**：截帧里只有空卡片，P1 效果"看起来没实现"。
三处加固：① 自检浮动窗口加宽到 670（画布 ≈330px，fit ≈0.67）；② 冒烟节点收窄 + clip 换长名（保证换行真帧可见）；
③ **反向断言**（case 1：fit 未完成或 zoom < 0.55 即 throw）——防止将来布局漂移后截帧静默退化成"无正文卡片"。

### 7.5 已知近似项（转 P2）

- **端口/命中矩形仍按数据高（node.Height）定位**，而卡片渲染高按内容自适应 ⇒ 值折行变高后，
  端口圆点/连线端点会比卡片视觉中心略偏上（本截图约 6px@zoom0.67）。P2 做"端口槽位"时须引入
  **统一节点可视矩形**（edges/nodes/hit-test/拖拽共用），一次性消除该偏差——这也是 P2 命中测试升级的同一件事。
- **连线摘要标签仍会被节点卡片遮挡**（绘制次序：先边后节点；标签钉在曲线中点，长摘要两侧伸出
  卡片继续可见）。设计 2.4 的"标签栈式避让"属后续阶段；P1 的补偿手段=悬停显示完整 tooltip（已实现）。
- **截帧取证观察**：第 30 帧截帧落在图面板的**首帧绘制**（UI 帧 ≠ Ticking 帧），此时工具条文字先于
  本帧的 auto-fit 绘制 ⇒ 工具条显示"缩放 100%"，而画布实际按 fit 后的 0.67 绘制——一帧陈旧值，属良性
  伪影（几何三重测量：卡片宽 113/168、网格步长 21.5/32、节点间距 161/240 均为 0.672）。

### 7.6 发现项（建议跟进，未在本期修改）

- **编辑器自检对并行负载敏感**：自检与大型构建**并行**运行时（实测与 verify-save 同时跑），
  帧 30 的时序漂移会使 `Scenes.Current` 落到无自由相机的子场景 ⇒ 相机闭环/拾取链两条断言变 SKIP、
  `CaptureRegion` 未设置 ⇒ `视口中心区非黑=0/0`，且 `RegionPixels==0` 时该断言**静默跳过**（空洞 PASS）。
  同二进制独立连跑 3 次完全一致全绿 ⇒ 非代码缺陷，是验证链路的运行时序问题。
  建议：① 自检不与构建并行（流程纪律）；② 可选加固——`RegionPixels==0` 视为失败（截帧时视口必然存在，
  0 只能意味着链路没接上）。

---

## 8. P2 实施记录（2026-10-16）

### 8.1 交付内容

| 文件 | 内容 |
|------|------|
| `UI/Graph/GraphRouting.cs`（**新增**，948 行） | 路由纯函数层（零 ImGui 依赖 ⇒ 可离线断言）。`GraphSide`（Left/Right/Top/Bottom）；`GraphRect`（`Contains`/`ApproxEquals` 容差 0.01，服务自环判定与障碍排除）；`GraphNodeMetrics`（**画布口径真源**：LineHeight/HeaderHeight/PadX/PadY/MinWrapWidth/`Measure` 注入，`Default`=等宽近似）；常量 `StubLength 18 / LaneStep 12 / ChannelGap 20 / CornerRadius 8 / MaxObstacleTries 6 / ObstacleInflate 2 / SlotSpacingTarget 14`。纯函数：`DirX/DirY`（节点内部→外）、`ChooseSides`（水平主导 `\|dx\|>=\|dy\|`）、`SlotPoint`（`起点+边长×(slot+1)/(count+1)`，**count=1 恒边缘中点** ⇒ 与旧单点锚逐位一致）、`HitSlot`、`BuildPath`（三段 Z 形 / 五段回绕）、`ResolveChannelX/Y2`（整条候选路径避障）、`RoundCorners`、`BuildSelfLoopPath`、`DistanceToPolyline`、`PolylineMidPoint`、`CountCrossings`、`OrthoSegmentHitsRect`。数据结构：`GraphPortHit`、`GraphEdgeRoute`（Edge/Group/Path/RawPath/LabelAnchor/AnySelected）、**`GraphSceneLayout`（当帧几何唯一真源）**：`Build` = ① 可视矩形+折行 ② 按 `From+"\u0001"+To` 聚合 ③ 方位+槽位（两遍：先总数再序号） ④ `BuildPath`→`RoundCorners`；`HitTestNode`（可视矩形）/`HitTestEdge`（折线距离）/`HitPort`（平局保持先命中者）/`MeasureNodeRect`（fit 探测） |
| `UI/Graph/GraphInteraction.cs` | **删除** `DistanceToBezier`/`BezierPoint`/`EdgeCurve`；`HitTestEdge` 内部临时构图（`GraphSceneLayout.Build`）走**折线口径**（P2 必做回归项）；`PortCanvasPos`/`HitPort` 退化为主数据矩形 + 单槽位中点（兼容无 layout 上下文的旧调用）；`Update` 增 `GraphSceneLayout` 参数，悬停全部读布局快照；`_edgeFromPort → GraphPortHit?`；新增 `EdgePreviewPath` 与 `BuildEdgePreview`（与正式连线同口径：方位+正交圆角+避障+lane0，落点吸附槽位/否则跟鼠标） |
| `UI/Graph/GraphRenderer.cs` | `NodeScreenRect(GraphRect)`（**统一可视矩形**，闭合 P1 §7.5 端口偏移近似项）；`BuildMetrics(zoom)`（画布口径换算）；`DrawEdges` 遍历 `layout.Routes`（折线包围盒裁剪、`AnySelected` 组内任选⇒整线高亮、`AddPolyline`、标签锚用 `LabelAnchor`、**"N 条"聚合徽标**不受 0.55 门限）；`DrawEdgePreview` 折线口径；新增 `DrawNodePorts`（按各方位的实际槽位数画圆点 + 悬停端口高亮） |
| `UI/Graph/GraphEditorPanel.cs` | 每帧构建 `layout` 并下发（interaction/renderer/preview 同一快照）；fit 改用可视矩形（`MeasureNodeRect` 探测 + `FitToNodes(rects)`）；新增 **`DrawEdgeGroupSwitcher`**（`#1/#2…` 组内切换选中，闭合聚合渲染的交互缺口） |
| `UI/Graph/GraphCanvas.cs` | `FitToNodes(IReadOnlyList<GraphRect>)` 重载（可视矩形口径） |
| `UI/EditorUi.cs`（冒烟） | 补两条边：① `Run → Idle` 回边（**方位感知取证**：目标在左 ⇒ 左出/右入）；② 第二条 `Idle → Run`（**聚合取证**：1 线 + "2 条"徽标）。只动连线层、不改节点坐标 ⇒ 不影响 fit 与 P1 换行取证 |
| `tools/StoneEngine.ConsoleVerify` | **GRAPHP2 段 34 条断言**（① 方位 4 ② 槽位 5 ③ 路径 4 ④ 避障 2 ⑤ 交叉对比 2 ⑥ 聚合 3 ⑦ 双向边 3 ⑧ 布局命中 4 ⑨ 圆角 3 ⑩ 折线距离/交叉统计 4；旧贝塞尔仅作为"交叉数前后对比"的复刻基线出现在断言文件内）；**EDGEHIT 段升级折线口径**（新增 4 条：折线上点距≈0 / 折线命中 / 远点不命中 / 中点口径）；哨兵 `GRAPHP2_ALL_PASS` |

### 8.2 与设计稿的差异（4 项）

1. **lane 语义收紧**：设计 1.3 写"同通道多条线按 lane 错开"；实际 **lane = 全局路由序号 i**（偏移序列 0/+12/−12/+24…）——实测发现"不同端点对也可能撞进同一通道"（2×2 对角场景），按端点对分组不够；单条边场景恒 lane 0（通道落在中点、行为不变）。
2. **避障检测范围升级**：设计写"路径段与节点矩形相交时偏移"，实施中发现只检测竖直通道段不够——Z 形两条**水平臂**同样会横穿障碍（实测 40×200 障碍）。升级为**整条候选路径检测**（`PathHitsObstacles(trial, skipEnds: true)`），这也是 ConsoleVerify 避障断言真实抓出的缺陷。
3. **聚合徽标交互改道**：设计 1.4 写"悬停徽标展开摘要列表 / 点击徽标逐条选中"；实际徽标为纯视觉 + 组内切换在右侧检查器（`DrawEdgeGroupSwitcher` 列出 `#1/#2…` 按钮）——徽标绘制在边层、命中在节点/端口之后，直接把命中做进徽标会与"连线命中"抢优先级；检查器切换器以零命中冲突代价闭合了"第 2..N 条永远选不中"的缺口。
4. **`requireOutside` 保护（设计未提，实施必要）**：端口命中只接受边缘/外侧点（容差 1）——否则节点内部靠近边缘处的点被端口抢走 ⇒ **节点拖不动**。已加断言固化（⑧ 组）。

### 8.3 实施中真实抓出并修复的 3 处缺陷（断言的价值）

| # | 缺陷 | 症状（断言输出） | 修复 |
|---|------|------|------|
| 1 | 入侧 stub 方向写反（`p1 - Dir(inSide)*Stub`） | `FAIL P2 路径：末段沿入口法线 (-18,0)`——B 落进目标节点内部、末段方向反转 | `p1 + DirX(inSide)*StubLength`（主路径与自环两处；实测断言从 FAIL 转 PASS） |
| 2 | 端口命中平局覆盖（`d <= bestDist`） | `FAIL P2 端口命中：边缘点命中输出槽位`——A 右侧 1 出 1 入槽位重合，后判定的 Input 覆盖同距 Output | 平局保持先命中者 `d < bestDist - 1e-4f`（Output 分支在前 ⇒ 重合时优先起拖新连线） |
| 3 | 避障只检通道段不检水平臂 | `FAIL ★ P2 避障：路径不穿障碍节点 pts=6` | `ResolveChannelX/Y2` 接收完整端点、构造整条候选路径交 `PathHitsObstacles` |

### 8.4 验证证据（全部实测）

| 通道 | 结果 |
|------|------|
| 6+2 目标构建 | MAIN / EDITOR / TILEMAPEDITOR / EMPTY / EFTP / SCAFFOLD + CV-REBUILD + EDITOR-REBUILD **全部 0 个错误、exit=0**（EFTP 因目录 `global.json` 钉 SDK 8.0.422 不识别 `.slnx` ⇒ 改按 **csproj** 构建；另补跑 Scaffold 复验） |
| ConsoleVerify | `GRAPHP2_ALL_PASS`（**34/34**）；`GRAPHP1_ALL_PASS` 无回归；EDGEHIT 段折线口径 4 条全 PASS（`EDGEHIT_FAILED=2` 为既有脚本侧基线，与本改动无关） |
| verify-save | `VS_EXIT=0`，**142 个 `[OK]`、0 FAIL**，13 阶段全一致（含跨进程骨架 / 异步流水线 / 多槽位元数据 / 版本迁移） |
| 编辑器自检 | `EXIT=0` 全绿（无 Exception/FAIL/Unhandled）；**视口中心区非黑 1148/38400 与 P1 逐位一致**（未弱化既有断言） |
| 截帧取证 | `%TEMP%\stone_editor_capture.png`（311357 字节，1600×900）；裁剪区 `D:\StoneEngine\p2_route_nodes.png` 视觉可见：Run 卡两行完整文本（0 截断）、**黄色选中连线呈"水平段+圆角转折"正交折线**、**"2 条"聚合徽标**、Run↔Idle 真实连线 |
| 像素级定量 | Python/Pillow 扫描：选中色 `0xFFFFD040` 在 `y=479..480` 横扫 `x=1095..1107`（**严格水平段**），`x≈1107` 处 `y 479→483` 过渡（**圆角转折**）；徽标文字 `y=509` 横扫 `x=1120..1134`；普通连线 `0xB0B0B0` 在 `x=1115` 命中 `y=[481,486]` |

### 8.5 已知近似项（转 P3）

- **连线标签栈式纵向避让未做**（设计 2.4）：当前 3 条边场景标签仍有重叠/被卡片遮挡（绘制次序先边后节点）；补偿手段=悬停完整 tooltip（P1 已有）。
- **方向流动虚线未做**（设计 1.3"方向表达"）：终点箭头已有（P1），流动虚线属动效打磨，随 P3 通道微调一并做。
- **P3 范围不变**：Sugiyama 自动布局 + 通道 lane 手动拖动 + 运行时激活路径高亮（设计 1.6）。

### 8.6 用户反馈修复（2026-10-16 下午）：连线交互三处缺陷

**用户报告**：① 状态之间无法进行过渡连线；② 接线点不高亮显示，只能靠光标猜位置。

**根因（三处叠加，均已实测复现）**：

| # | 根因 | 机制 | 修复 |
|---|------|------|------|
| 1 | 端口命中"边缘带"过窄（`IsOutsideSide` 容差恒 1 画布单位 ≈ 0.67 屏幕 px @zoom0.67） | 端口圆点画在边缘线上，用户瞄准圆点点击时鼠标稍偏内侧即 miss ⇒ **按下分支落到"拖动节点"**（用户体感："一拖线节点就跑了"）；落线同样打不中目标端口 | 容差改为 **`PortEdgeDepth = 5f`**（与端口视觉半径同量级）：覆盖瞄准抖动（±2~3 单位）；同时节点内部明显处（标题中线 depth≈11）仍不命中 ⇒ 节点拖动不被抢 |
| 2 | 起拖/落线共用单一 `HitPort` 查询（wantIn+wantOut），**平局恒判 Output** | 目标左边缘"隐式输出点"与"输入槽位点"同在边缘中点（count 均为 1）⇒ 平局先命中者 = Output ⇒ 松开判定 `HoverPort is { IO: Input }` **永远 false** ⇒ 永远不落线 | **查询分离**：`HoverOutPort`（起拖，wantOutput-only）+ `HoverInPort`（落线，wantInput-only）+ `HoverPort = out ?? in`（悬停高亮）；Update 的按下 / 预览落点 / 松开三处全部改用对应意图查询 |
| 3 | `DrawNodePorts` 只画"已有槽位"圆点（`n = max(outN,inN) == 0` 时一个都不画） | 新节点 / 未连接方位完全无端口视觉 ⇒ 用户"只能猜位置"；悬停节点时也无提亮 | 无槽位方位绘制"隐式端口"暗色提示点（`ColPortIdle`，位置 = 命中判定的中点 ⇒「画的 = 点的」）；悬停节点时全部端口加高亮光圈 |

**验证证据**（全部实测）：

| 通道 | 结果 |
|------|------|
| ConsoleVerify | 新增断言全 PASS：起拖点 ±2 抖动采样 **25/25**、内深 5（= 容差）边界命中 / 内深 8 不命中、圆判定保留（深度带内但超出命中圆 ⇒ miss）、`wantInput-only` 落线查询返回 `b/Input/Left`、`both` 查询缺陷取证（目标边缘恒 Output）、落线条件模拟、**端到端**（空场景 起拖点 → 落点 全链 `IsConnectable` = `Output->Input`）；`GRAPHP1/GRAPHP2_ALL_PASS` 无回归 |
| 反向验证 | 临时将 `PortEdgeDepth` 改回 1f 复跑：**采样 20/25 + 边界断言 FAIL**（`GRAPHP2_FAILED=2`）⇒ 断言真能抓此缺陷；改回 5f 后全绿 |
| 6+2 目标构建 | 全部 0 个错误（MAIN/SCAFFOLD/TILEMAPEDITOR/EMPTY/EFTP + EDITOR/CV 复建） |
| 编辑器自检 | EXIT=0；视口中心区非黑 **1148/38400 逐位不变**；整屏非黑 671965 → **690725**（增量 ≈ 1.9 万 px = 新增端口圆点与光圈） |
| 截帧取证 | 4x 放大核对：**蓝色已接线圆点**（Idle 右 / Run 左边缘）+ **暗棕色隐式端口点**（Run / Idle 上边缘中点，位置与卡片几何严格吻合：Idle 卡宽 113px ⇒ 中点 1030 ≈ 实测 1032；Run 卡宽 107 ⇒ 中点 1194 ≈ 实测 1192）；正交折线 / 圆角 / 聚合徽标无回归 |
| ★ 像素扫描颜色规则（实测反推） | 编辑器渲染链中 ImU32 常量按 **`0xAARRGGBB`** 呈现（`0xFF60C0FF` → 屏幕 `RGB(96,192,255)`；`0xFFFFD040` → `RGB(255,208,64)`；`0xFF3E7B3E` → `RGB(62,123,62)` 三条一致，与 ImGui 文档的 0xAABBGGRR 相反，疑为 MonoGame 后端字节序交换）。**截图断言/扫描须按此规则匹配颜色** |

