# 28. 骨骼动画状态机模块与只读骨骼详情预览（2026-12-20）

> 定位：**不在引擎内重做骨骼编辑器**。Spine 等专业软件负责绑定/动画/导出；StoneEngine 只负责把导出的动画**用起来**（状态机）并**看明白**（只读详情预览）。
> 复用既有能力：通用 `.asm` 状态机运行时（`StoneEngine.Animation`）、现有可视化节点图编辑器（`GraphEditorPanel` / `StateMachineGraphHost`）、`SkeletonRenderer : IAnimationClipHost`（P3b）与 `SkeletonViewerPanel`（P4）。

## 1. 骨骼动画状态机模块

### 1.1 运行时（P3b 既有 + 本轮可直接使用）

- 节点同时挂 `SkeletonRenderer` 与 `AnimationStateMachineComponent`（同名节点）。组件按 `IAnimationClipHost` 找到宿主：优先 `Animator`，否则找同节点实现该接口的组件（骨骼即 `SkeletonRenderer`）。
- `.asm` 的状态 `clip` 字段 = 骨骼动画名（如 `idle` / `walk` / `run`）；过渡用 `CrossFade`，过渡时长来自过渡的 `duration`；状态 `speed` 写入播放速率；`restartOnEnter` 决定重新进入是否从头播放。
- 状态机仍用通用参数黑板：脚本取 `node.GetComponent<AnimationStateMachineComponent>()` 后调用 `SetFloat / SetBool / SetInt / SetString / SetTrigger`；过渡条件（含 `ClipStarted / ClipFinished / ClipLooped / NamedClipEvent` 事件条件）与 `.asm` 图编辑器里的一致。
- 循环策略：`SkeletonRenderer.Loop`（默认 true）；`.asm` 本身无 loop 字段。宿主未就绪（Skeleton 尚未绑定）时组件挂起应用请求并在后续帧重试（P3b）。
- 运行时挂载示例（场景中）：`AnimationStateMachineComponent.StateMachineAsset = "AnimationStateMachines/SombreroIdle_fsm"`（存资产名，Edit 资产下拉）。

### 1.2 本轮新增：骨骼动画进入现有 `.asm` 图编辑器

- **剪辑候选**：打开任意 `.asm` 图编辑器时，`clip` 下拉 = 工程内 `.anim` 动画名 ∪ **全部 `.skel/.skelb` 骨骼资产的动画名**（去重保序）。标签为「动画剪辑（.anim / 骨骼）」。
- **编辑按钮**：仅当目录里确有同名 `.anim` 资产时显示「编辑」；骨骼动画名不是 `.anim` 资产，不会误触发 `.anim` 编辑器。
- **新建骨骼状态机**：
  1. 菜单 **资产 → 新建 → 骨骼状态机…** → 选一份 `.skel/.skelb`；或先打开该骨骼的只读预览，点工具栏 **「据此新建骨骼状态机…」**。
  2. 自动读取该骨骼全部动画，用 `SkeletalStateMachineScaffold.FromAnimations` 生成初始状态机：**每个动画一个状态**（`Name=ClipName=动画名`、`Speed=1`、`RestartOnEnter=true`），**默认状态=第一个动画**，按 3 列网格写布局。
  3. 写 `Content/AnimationStateMachines/<骨骼名>_fsm.asm`（重名自动 `_2`…），刷新资产目录并打开**现有图编辑器**；之后点保存仍走既有 `.asm` 保存/热重载链路。
  4. 在图中连过渡线、配参数/条件；把 `AnimationStateMachineComponent` 加到带 `SkeletonRenderer` 的节点，选择生成的 `.asm` 即可运行。
- 初始生成的是「状态 + 布局」，**不自动编造过渡**；具体状态转换由用户在图里连。`.asm` 文件仍是标准通用格式，不新增一套骨骼专用状态机 schema。
- 关键纯函数：`StoneEngine.Editor.UI.Graph.SkeletalStateMachineScaffold.FromAnimations(name, animationNames, layout)`（可无头测试；去重、保序、默认态）。
- 本轮在 `SpineSombreroDemo` 实跑：`Editor.exe --project=... --skeletal-state-machine=<sombrero.skel> --smoke=120 --shot=...` → 自动生成 `Data/Content/AnimationStateMachines/sombrero_fsm.asm`（单状态 `idle`，因 Sombrero 只有 1 个动画）并打开既有图编辑器（截图 `templates/SpineSombreroDemo/evidence/skeletal-state-machine-graph.png`）。

### 1.3 已验证

- `P4V22`：`idle/walk/run/idle/""` → 3 状态、ClipName=Name、默认 `idle`、布局坐标递增；`P4V23`：生成的机器铺进 `GraphDocument` 后 `clip` 下拉含 idle/walk/run，图→状态机往返保留 3 状态/默认态/布局。
- P3B01–07 既有 `.asm` ↔ SkeletonRenderer 桥接测试仍通过（本次未改运行时桥接）。

## 2. 只读骨骼详情预览面板

既有 `SkeletonViewerPanel`（资产双击 `.skel/.skelb` / 内容面板「骨骼预览（只读）」/「资产 → 骨骼预览…」）在本轮扩展为 **三栏详情预览**（仍完全只读，不写回资产、不保存关键帧、不改场景里的 SkeletonRenderer）：

- **左栏**：动画列表、皮肤、当前姿态插槽（点选插槽会同步选中其所属骨骼并高亮）。
- **中栏**：时间轴拖动/播放/暂停/单步/倍速/循环、事件标记与日志、调试叠加开关（**贴图** / 骨骼 / 骨名 / 插槽 / 包围盒 / 事件刻度）、**贴图预览（默认开）** 与线框叠加；预览交互：**滚轮缩放（以鼠标为中心）· 中键/右键拖动平移 · 左键双击重置视图**。
- **右栏（新）**：4 个只读页签：
  - **骨骼**：层级树（点击选中，线框预览高亮）；选中骨详情 = 索引/深度/子骨数/父骨/长度/继承方式、**局部变换**（x,y,旋转°,斜切 X/Y°,scaleX/Y）、**世界空间**（位置/旋转/骨尖）；默认选中第一根骨。
  - **动画**：当前动画时长/关键帧数/时间轴数/事件数；骨骼/附件/槽颜色/继承/deform/绘制顺序/约束时间轴分类计数；**逐时间轴明细**（Kind + Target + key 数，如 `骨骼 arm · Rotate (3 keys)`）；事件标记。
  - **约束**：文件顺序列出名称/type/order/DataIndex 与摘要（IK: 骨→目标/mix/bendPositive/compress/stretch/uniform/softness；Transform: 源骨→骨/4 mix/local/relative；Path: 骨→槽/mode/mix；Physics: 骨/开关/strength/damping/inertia/mass/mix）。
  - **概览**：名称/图集名/AABB/fps/hash、骨/槽/皮肤/动画/事件/约束数量、皮肤列表、事件定义、图集区域清单。
- 纯状态层新增只读快照（无 ImGui、可无头测试）：`SkeletonViewerState.GetBones()`、`GetAnimationDetail(name?)`、`GetConstraints()`、`SelectedBoneIndex`、`ShowTexture`（默认 true）。
- **贴图预览（2026-12-20 新增）**：中栏「贴图」复选框（默认开）。优先经 Editor `AssetCatalog` 用 `SkeletonData.AtlasName` 找 `.skatlas`、按 `AtlasPage.Name` 找页 PNG；Catalog 找不到时回退到 skeleton/atlas 同目录或 `Content` 根的资源名路径（`SkeletonViewerGeometry.FindAtlasPath/FindPageTexturePath`）。
  - 几何：`SkeletonViewerGeometry.Build(skeleton, atlas)` 生成当前姿态的 region 四边形 / mesh 三角形（skeleton 空间 + 页归一化 UV + 槽色×附件色）；面板用 ImGui `AddImageQuad` 贴图绘制，线框仍可叠加。
  - 纹理按页 `Texture2D.FromStream` 加载、`RegisterTexture` 注册；面板关闭/重载时 `UnregisterTexture` + `Dispose`（`EditorUi` 回收时调 `Dispose()`）。
  - 无图集/缺页贴图/加载失败时**自动回退线框**并在预览区显示原因；绝不抛出、不写盘。默认 Y 向下投影，已修正旧预览的 Y 翻转。
- 新增 Editor 取证/回归参数：`--skeleton-viewer=<.skel 路径>`（配合 `--project` / `--smoke` / `--shot`）启动即打开只读骨骼预览窗口；`--skeletal-state-machine=<.skel 路径>` 启动即走「从骨骼生成状态机 + 打开图编辑器」。

### 2.1 已验证

- `P4V18`：骨骼树快照/父子/深度/长度/局部/世界坐标；默认选 root。
- `P4V19`：切到 Run@.25s 后 arm 的局部/世界旋转=18.75°；骨尖=世界位置+旋转×长度。
- `P4V20`：动画详情 Run → .8s / 1 骨骼轴 arm · Rotate / 3 keys / 1 事件 OnStep@.2s；分类计数。
- `P4V21`：无约束为空；加 `constraints[]` ik「Aim」(arm→root,mix .75) → 1 行，摘要含骨/目标/mix。
- `P4V22`/`P4V23`：见 §1.3。
- `P4V24`：贴图几何（body/tip → 2 个 region 绘制项，4 顶点/4 UV，页0，body UV 0..0.25，tip u 起 .25）；`ShowTexture` 默认开可切；`P4V24b`：AtlasName/页名 → `.skatlas`/PNG 路径回退。
- `P4V25`：`GetBounds` 改为当前姿态 region/mesh 内容 AABB（Idle@0 为 -8..18），不再混入名义 width/height=32。
- `SkeletonViewerVerification` 输出 `P4VIEWER_ALL_PASS`（P4V 共 51 项全通过）；ConsoleVerify `PASS 2452 / FAIL 5`（其余既有 FAIL 仅基线 SD01/02/05/09/10）。
- Editor 实屏取证：`templates/SpineSombreroDemo/evidence/skeletal-detail-viewer-textured.png`（**贴图预览默认开**；可见 Sombrero 贴图 + 层级骨线/短轴/关节叠加 + 右侧骨骼详情；0.883→1.033s 播放推进）、`skeletal-detail-viewer.png`（三栏面板 + 新页签的早期线框取证）。

### 2.2 2026-12-20 后续修复（实屏反馈）

- **播放不推进**：旧 `SkeletonViewerPanel.Draw` 从未调用 `SkeletonViewerState.Advance` ⇒ 时间永远 0.000s（但显示“播放中”）。现每帧在面板绘制前用 `ImGui.GetIO().DeltaTime`（clamp 0.1s）推进独立预览副本；实屏 `--smoke=150` 截图显示 **0.883s / 2.000s、归一化 0.442**。
- **包围盒错误**：旧 `SkeletonViewerState.GetBounds` 用骨骼+`skeleton.width/height` 名义 AABB；Sombrero 名义 500×950 与真实内容不符，且经 Y 投影后框歪。现改为遍历当前姿态 region/mesh 顶点取真实内容 AABB（无附件才退回骨骼）；预览 fit/包围盒同源；`P4V25` 锁定。
- **预览不能平移/缩放**：中栏预览现支持滚轮缩放（0.1×–16×，鼠标位置为锚点）、中键/右键拖动平移、左键双击重置；只改预览视图状态（`_previewZoom/_previewPan`），不改资产；左下角显示当前缩放倍率与操作提示。
- 纹理预览 Y 投影修正（Y 向下与 skeleton 同向）；贴图/线框/骨尖/包围盒全部同一 `Map`。
- **骨骼线框“全是一个点、统一往右”**：Sombrero 的 16 根骨 setup `rotation` 全为 0（局部 `+X` 全朝右），旧预览只画 `origin → +X × Data.Length`，又没有父→子连线 ⇒ 看不出树形。现骨骼叠加改为：① **父骨原点→子骨原点** 的层级连接线（浅蓝；选中骨/其父链金色，2.6px）；② 局部 `+X` 朝向的**屏幕恒定短轴**（普通 18px、选中 26px，带箭头）；③ 关节圆点；骨长/朝向数值在右栏「骨骼」详情。旧版长轴（`Data.Length` 可达 410）不再拉成一片横线。

## 3. 边界与后续（本轮不做）

- **不做骨骼编辑器**：不保存关键帧、不在引擎里改骨骼/时间轴；编辑请在 Spine 等专业软件完成再导入。
- 状态机编辑器**不内置实时动画预览**：仍用现有场景预览（F5/F6）；只读 `SkeletonViewerPanel` 负责离线查看骨骼数据。
- 贴图预览依赖工程内可定位的 `.skatlas` + 页 PNG（Catalog 或 Content 路径回退）；无图集/缺贴图时自动回退线框。Viewer 仍不运行动画状态机；贴图只读、不生成/修改任何资产。
- `.asm` 图编辑器的剪辑下拉包含骨骼动画名，但**不记录**该 `.asm` 专属绑定哪份骨骼资产；运行时由节点上的 `SkeletonRenderer` 自行解析同名 clip。重名时请以宿主骨骼的动画为准。
- 新建的初始状态机只生成状态与布局，不自动添加过渡；Sombrero 示例只有 `idle` 一个动画，因此会生成单状态机器（其余过渡需真实多动画骨骼数据）。