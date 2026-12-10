# CanvasNode 后续补全 · 交接文档

> 交接时间：2026-11-13
> 上一阶段完成情况：**P1（运行时能力）已全部交付并验证通过**
> 下一步：**P2（烘焙闭环）**

---

## 0. 一句话状态

CanvasNode 的运行时能力（编辑门面、扇形图元、文本契约、运行时装载、画质三档）已全部落地；
**P2.1（导出即注册 / 透明底导出）与 P2.2（通用九宫格 NineSliceDrawer）已交付**；`P2.3 画布九宫格图元 → P2.4 运行时烘焙服务 → P3 批量操作 → P4 性能 → P5 文档` 尚未开始。

---

## 1. 环境与验证命令

```bash
# 必须：SDK 8.0.422 由 global.json 钉住，CWD 决定 SDK —— 必须在 sln 目录构建
export PATH="/c/Users/STONE/.workbuddy/binaries/PortableGit/versions/1.2.0/usr/bin:$PATH"
source D:/StoneEngine/tools/stone-build-env.sh
```

**六目标构建**（缺一不可，不接受只跑 main sln）：

```bash
cd D:/StoneEngine/src/Engine && dotnet build StoneEngine.sln -c Debug --nologo
dotnet build D:/StoneEngine/src/Editor/StoneEngine.Editor/StoneEngine.Editor.csproj -c Debug
dotnet build D:/StoneEngine/tools/StoneEngine.Scaffold/StoneEngine.Scaffold.csproj -c Debug
dotnet build D:/StoneEngine/templates/EngineFunctionTestProject/EngineFunctionTestProject.csproj -c Debug
dotnet build D:/StoneEngine/templates/EmptyProject/EmptyProject.csproj -c Debug
dotnet build D:/StoneEngine/StoneEngine.TilemapEditor/StoneEngine.TilemapEditor.csproj -c Debug
```

**行为验证**（缺一不可）：

```bash
# 自检：EXIT=0 才算过；日志是 GBK，必须按 gbk 解码再 grep
"D:/StoneEngine/src/Editor/StoneEngine.Editor/bin/Debug/net8.0-windows/StoneEngine.Editor.exe" --selfcheck --smoke=12

# 单元断言
cd D:/StoneEngine/tools/StoneEngine.ConsoleVerify && dotnet run -c Debug --no-build
```

**当前基线**（2026-11-13 实测）：六目标 Debug 0 错误；自检 EXIT=0（含新增 2 条画布导出 PASS）；
ConsoleVerify **62 段 `*_ALL_PASS` + 5 条 FAIL 断言**（失败均与本阶段无关，见 §5.1 末尾清单）。

---

## 2. P1 已交付（**不要重做**）

| 能力 | 入口 | 关键文件 |
|---|---|---|
| 图元写入门面 | `CanvasShapeAsset.AddShape/RemoveShape/MoveOrder/MoveToLayer/AddLayer/RemoveLayer/IsEditable/SetLocked/SetVisible` | `Shapes/CanvasShapeAsset.cs` |
| 内容修订号 | `CanvasShapeAsset.Revision`（全局单调戳）+ `Invalidate()` + `Changed` 事件 + `BatchScope` | 同上 |
| 锁定 / 编组字段 | `CanvasShape.Locked` / `GroupId`（只拒绝写入，不影响绘制与拾取） | `Shapes/CanvasShape.cs` |
| 扇形图元 | `CanvasSectorCommand`（Center/Radius/InnerRadius/StartAngle/SweepAngle/Filled/Thickness/Segments） | `Shapes/CanvasShape.cs` |
| 扇形高性能填充 | `SpriteBatchExpansion.FillTriangles`（1 次 DrawUserPrimitives + 共享 BasicEffect） | `SpriteBatchExpansion.cs` |
| 文本契约 | 共享字体 `FontLoader.GetSharedBuiltinFont` + 字号写回 + `MeasureString` 实测包围盒 | `Text/FontLoader.cs`、`Shapes/CanvasShape.cs` |
| 运行时装载 | `CanvasAssetLoader.Load/LoadFromBytes/BindRuntimeAssets`；`CanvasNode.ReloadShapeAsset/LoadShapeAsset` | `Canvas/CanvasAssetLoader.cs`、`CanvasNode.cs` |
| 脚本取功能节点 | `Node.As<TNode>()` / `TryAs` | `Nodes/Node.cs` |
| 引用节点跟随排序 | `CanvasNode.SyncReferencedOrdering`（默认关） | `CanvasNode.cs` |
| 画质三档 | `Canvas.CanvasQualityPreset { Low, Medium, High }` + `CanvasNode.Quality` | `Canvas.cs`、`CanvasNode.cs` |
| 细分唯一真源 | `Canvas.ComputeSegments(quality, radius, explicit)` | `Canvas.cs` |
| 描边接头 | `CanvasDrawContext.DrawPolyline`（miter join，按夹角自适应） | `CanvasDrawContext.cs` |
| 线宽居中 | `DrawLine(..., bool centered)`；画布路径传 `true` | `SpriteBatchExpansion.cs` |

**`.cvsh` 版本：4**（v3 → v4 纯追加：`kind:"sector"`、`locked`、`group`；无迁移函数，v1~v3 读取路径未动）。

**已有断言（改这些行为会被它们拦住）**：

| 断言 | 位置 | 覆盖 |
|---|---|---|
| `CANVASEDIT_ALL_PASS` | ConsoleVerify | 门面（Revision 递增 / 锁定拒绝 / BatchScope 合并） |
| `CANVASSECTOR_ALL_PASS` | ConsoleVerify | 扇形（紧包围 / 跨 0° / 内环 / 负扫掠 / JSON v4 / v3 兼容） |
| `CANVASBULK_ALL_PASS` | ConsoleVerify | 批量添加不漂移 / 极端包围盒 / 吸附抗 NaN / 内容居中 / 区域中心=原点 |
| `CANVASQUALITY_ALL_PASS` | ConsoleVerify | 细分随档位（`r=100: 32/120/160`，上限 `192/384`，显式优先） |
| `CANVASLOADER_ALL_PASS` | ConsoleVerify | 运行时装载（合法 / 空字节 / 坏 JSON） |
| `SelfCheckStrokeJoinShape` | 自检（**无条件执行**） | 描边 miter 补齐 + 线宽居中对称 |
| `SelfCheckQualityTiers` | 自检（**无条件执行**） | 三档梯度（Low=0 / Medium=128 / High=104） |

---

## 3. 硬性约定（违反会返工）

### 3.1 坐标系：四处必须同步
Screen 模式的画布内容画在**视口像素空间**。任何涉及坐标的功能都要一起改：
**渲染**（`CanvasRenderer.ComputeTransform`）、**拾取**（`ScenePicker`）、**Gizmo**（`TransformGizmo.SetScreenSpace`）、**叠加层**（`CanvasOverlay`）。
漏一处就是"看得见点不到 / 点得到拖不动"。

### 3.2 单一真源
被多个图元共用的几何量必须收敛成一个静态纯函数，并配**不需要 GPU** 的纯逻辑断言。
反例（已修）：细分段数曾在四处各写一套系数（1.2/24..256、1.2/32..192、1.2/32..256），档位还只分两档。

### 3.3 断言必须无条件执行
`if (frame == N)` 的断言若位于 `RunSelfCheck` 的前置 `return` 之后就是**死代码**。
关键回归断言写成独立方法，在 `RunSelfCheck()` 第一行调用（参考 `SelfCheckStrokeJoinShape` / `SelfCheckQualityTiers`）。

### 3.4 批次规则
- `DrawUserPrimitives` / `DrawIndexedPrimitives` **绝不能**夹在 `SpriteBatch.Begin/End` 之间 → 用 `CanvasDrawContext.RunOutsideBatch`。
- 画布内的 `SpriteBatch.Begin` 参数必须与 `CanvasRenderer.RenderOne` / `Canvas.Bake` 一致；`RunOutsideBatch` 里重开时用的是同一套。
- 视口 SSAA 会切换 RenderTarget → 必须 `GetRenderTargets()` 保存并在 `finally` 里 `SetRenderTargets` 恢复。

### 3.5 大段代码搬移
只能用**括号匹配**算成员范围（剥掉行内注释与字符串后数 `{}`），**不能**按行号目测或锚点字符串匹配。
搬之前先 `cp` 备份。参考移出的 `EditorApp.SelfCheck.cs`（`RunSelfCheck` 5126 行）。

---

### 3.6 未保存快照要"重建即推回"，不能懒重放

`ReloadScene` 会按磁盘内容重绑画布资产（`SceneCanvasBinder`）。若等面板下次访问 `session.Asset` 才重放，
**重建后那一帧**的渲染（先于 ImGui）用的是磁盘旧内容，而叠加层/检查器（后于渲染）用编辑后内容
⇒ 画面与选中框、手柄脱节（实测："加一个挂 Sprite 的节点，图元错位"）。规则：

1. 任何触发重建的路径结束后立刻 `session.RestoreUnsavedToLiveNode()`（`EditorApp.ReloadScene` 已统一做）；
2. **不要**在"节点暂时没绑定资产"（`live == null`）时清 `_unsaved` —— 它是未保存改动的唯一副本，
   只有资产名被清空（真的解绑）才丢。

## 4. 血泪教训（本阶段真实踩过）

| 现象 | 根因 | 正确做法 |
|---|---|---|
| 圆变成齿轮 | 每个顶点补圆点，1px 圆沿圆周排列 | 接头**按夹角**决定（曲线 5~12° 不补，只补尖角） |
| 尖角处鼓包 | 补圆以顶点为心、半径 = 线宽/2 | 用 miter/bevel 三角填缺口，顶点不动 |
| 顶点缺一块 | bevel 只补到 `half`，实际缺口是 `half/sin(θ/2)` | 先算准缺口几何尺寸，再选算法 |
| miter 补到反面 | Y 向下坐标系里把内法线当外法线 | 屏幕坐标：`cross>0` 时外侧 = `(d.Y, -d.X)` |
| 线宽偏移 | `SpriteBatch.Draw` 的 `origin` 是**纹素**单位、会乘 scale | 1×1 纹理用 `0.5`，别用实际长度 |
| 图元整体错位 | 在批次中间调 `DrawUserPrimitives` 破坏 SpriteBatch | 批次外执行（`RunOutsideBatch`） |
| 椭圆像像素画 | `FillEllipse` 是软件逐行光栅化（`Ceiling` + `(int)` 取整） | 改三角扇（GPU 光栅化，MSAA 才生效） |
| 关掉后处理整屏黑 | 透传渲染器没写本层 RT，但双缓冲照样翻转 → 自我采样 | 只在真写了 RT 时翻转 + 撞车自愈 |
| 坐标"锁死"在原点 | NaN 被吸附引擎当成最优解（`NaN > x` 恒 false） | 所有"取最优"比较前加 `float.IsFinite` |
| **内容与 gizmo/网格缩放不一致并整体错位**（内容 0.66×、gizmo 0.49×，比值=1/呈现缩放） | ① `EnsureViewportTarget` 把 `VirtualResolution = RT 尺寸` 放在 early-return **之后**，尺寸相同时不再同步，VR 一旦被改就永久不一致；② 视口 RT 只在 ImGui 面板（Draw 之后）Ensure ⇒ 本帧渲染用的是上一帧/更旧的尺寸。世界 RT 尺寸、相机中心 `Bounds/2`、呈现矩形全都取 VR，VR≠RT 时世界与叠加层必然缩放不一致 | VR 同步提到 `EnsureViewportTarget` 开头；新增 `SyncViewportTargetBeforeRender()` 在 Ticking（渲染前）按上一帧面板尺寸对齐；`ViewportPanel` 自检断言 `VirtualResolution == ViewportTarget 尺寸` |
| **画布内容永远画在屏幕坐标（移动相机不动），且只在"同图层还有 Sprite"时出现** | `CanvasRenderer.BuildOutputInfo()` = `new RenderInfo(gd, currentRT, currentRT)`：**第 4 个参数 Camera 省略 = null**。`RenderGroup` 把该返回值当同图层**下一批次**的输入 ⇒ 那一批 `input.Camera == null` ⇒ `ComputeTransform(node, null)` 只返回节点矩阵（不吃相机）。`InputTexture = currentRT` 还是自引用，正是 "RT 自我采样" 告警的来源。Sprite/Light2D/Renderer3D 同样丢相机 | 四个渲染器的 `BuildOutputInfo` 透传 `input.Camera`、`InputTexture` 透传上游；`RenderManager.EnsureCameraPropagated` 丢相机即补回+告警，`StrictCameraPropagation`（自检开）直接抛；断言 `RENDERCAM_ALL_PASS` |
| **画布内容挤在视口左上角、gizmo 却在中间** | 相机视图矩阵 = `T(-pos)·R·S(zoom)·T(Bounds/2)`，中心项来自 `Bounds`；`RebuildMatricesIfNeeded` 只看 `_dirty`+节点变换，**不看 Bounds**。编辑器把 `VirtualResolution` 绑到视口 RT 尺寸，布局一变矩阵中心就停在旧值（VR 为 0 时中心=0） | `RebuildMatricesIfNeeded` 比对 `Bounds.Size`；`Bounds` 逐级兜底（VR→BackBuffer→1600×900）；断言 `SelfCheckCameraMatrixTracksViewportSize`（只改 VR，M41 必须变化） |
| **加一个节点，画布图元"错位/跳回存档位置"** | 未保存快照的重放是**懒**的（等检查器/面板访问会话才推回实况节点）。`ReloadScene` 后那一帧渲染用的是**磁盘旧内容**，而本帧后段的叠加层已经用编辑后的内容 ⇒ 画面与选中框/手柄脱节 | `ReloadScene` 末尾逐会话 `RestoreUnsavedToLiveNode()`（重建即推回）；`CanvasEditSession.Asset` **不再**在 `live == null` 时清 `_unsaved`（那是唯一副本，会真丢改动，只在资产名清空时才丢） |

---

## 5. P2 计划（P2.1 / P2.2 已交付，其余按序）

### P2.1 导出即注册 + 一键挂 Sprite（**已交付，2026-11-13**）

**问题**：`EditorApp.ProcessPendingCanvasBake` 导出 PNG 到 `Content/Exports/<name>_bake.png` 后**不刷新资产目录**
⇒ 资产名不可用、`assets.json` 无记录、`BuildPreflight` 报 error。

**改动**：`src/Editor/StoneEngine.Editor/EditorApp.cs`（`ProcessPendingCanvasBake` 附近）

```
1) BakeToTexture2D → SaveAsPng
2) ★ RefreshCatalog();                     // 关键：让资产名可用 + 重写 assets.json
3) assetName = "Exports/" + baseName + "_bake"
4) if (attachToSprite && 选中节点有 Sprite)
       SetProperty(nodeGuid, spriteKey, "TextureName", assetName)   // 必须走属性通道，才能落文档
```

**风险**：`Sprite.TextureName` 是纯自动属性，直接赋值不会重载纹理也不落文档 —— 必须走 `SetProperty`。

#### 5.1 已交付细节

- 抽公共入口 **`EditorApp.ExportCanvasPng(Canvas)`**，返回 `CanvasExportResult(Path, AssetName, Registered, Width, Height, Error)`：
  文件写出 / 资产注册 / 尺寸 三段分开回报。`ProcessPendingCanvasBake` 退化为队列消费（返回结果）。
- 产物命名 **优先 `ShapeAssetName`，其次矢量资产自身的 `Name`**，都没有才退化成 `canvas`。
- 检查器「矢量内容」操作区：`保存`（主）/ `预览烘焙` `导出 PNG` `复制纹理名`（次）/ `放弃未保存改动`（危险，两步确认）。

**验收（自检无条件方法 `SelfCheckCanvasExport`）**：

| 断言 | 实测 |
|---|---|
| 导出 PNG 角像素 A == 0（透明底） | A=0 |
| 导出 PNG 中心 == 内容（红） | RGBA 255,0,0,255 |
| 导出尺寸 = 内容+内边距（不被兜底 256 撑大） | 56×40（content 48×32 + padding 4） |
| `Catalog.Find` + `assets.json` 命中 | 命中 |
| 真跑 `BuildPreflight.Run`：引用被扫到且不报缺失 | 引用 2 条，无缺失 |
| 反证：清空 `assets.json` 后必须报缺失 | 命中 |
| 预览：实底（角 A=255）、落在临时目录、**查看器已打开** | 全部命中 |
| 按用户流程手动挂纹理（AddComponent + `SetProperty`）后预检仍放行 | 通过 |

#### 5.2.1 未保存画布改动跨重建（2026-11-16 修复）

**症状**：加一个"挂 Sprite 组件的节点"，画布图元位置变了（与选中框/手柄不同步），
等价于"编辑到一半，加个节点就跳回存档状态"。

**根因**（自检探针实测，逐条打印）：加节点/加组件都会 `ReloadScene`，重建后的实况画布节点由
`SceneCanvasBinder` 按磁盘内容重绑；而会话的未保存快照只在**面板下次访问 `session.Asset`** 时才懒重放。
于是重建后那一帧：渲染（`RenderManager.Draw`，先发生）用磁盘旧内容，叠加层/检查器（后发生）用编辑后内容
⇒ 用户看到"图元错位"。极端情况下若节点短暂未绑定（`live == null`），旧代码还会**清掉 `_unsaved`**，
未保存改动直接丢失。

**修复**：
- `CanvasEditSession.RestoreUnsavedToLiveNode()`：幂等推回（实例没换/无脏数据直接返回）；
- `EditorApp.ReloadScene` 末尾逐会话调用 ⇒ 重建后同帧一致；
- `Asset` getter 的 `live == null` 分支**不再清 `_unsaved`**（只有资产名为空 = 真的解绑才丢）。

**断言**（`SelfCheckCanvasUnsavedSurvivesReload`，无条件执行）：
磁盘高 124.9 → 编辑后 174.9 → 加 Sprite 节点重建后**未触碰会话**实况高已是 174.9，
`IsDirty` 保留，随后 `Save()` 落盘内容含编辑后的坐标（57.5）。
修复前同一探针读到实况高 = 124.9（= 磁盘旧内容），即复现。

#### 5.2 P2.1 返工（2026-11-15，用户实测反馈）

| 反馈 | 根因 | 处理 |
|---|---|---|
| 「烘焙预览」点了没反应 | 按钮只入队，`ProcessPendingCanvasBake` 只写文件、**从不打开查看器**（注释却写着会打开） | 拆 `CanvasBakeMode.Preview`：实底烤到临时目录 → `OpenTextureViewerFresh`（同名覆盖 + 强制重读）；自检断言"查看器已打开" |
| 挂到 Sprite 后是一整块黑板 | `Canvas.Bake` 清屏色恒为资产背景色（深灰），导出的是不透明图 | `Bake/BakeToTexture2D` 增加 `clearColor` 覆盖：**导出恒透明**、预览保留实底 |
| 挂出来的 Sprite 不跟画布走 | 自动新建的节点在用户场景里成了 **Root 下的兄弟节点**（不是 `CanvasNode.Children`），且位置是世界坐标 | **删除"导出并挂 Sprite"** 整条功能（用户建议），改为 `复制纹理名` + 手动挂 —— 不做"猜用户要哪种挂法"的自动化 |
| 「最大烘焙区域」被当成节点工作区域 | ① `ActualBakeSize` 用 `max(兜底, 内容)`；② 叠加层把导出范围画成亮线、内容框反而更淡 | ① 改为**只按内容**（兜底仅空内容；`CANVASBAKE` 断言 40×20 命中）；② 叠加层主次对调（内容=青色主色，导出范围=黄色提示） |
| 内容 509×37 但导出 511×89，仍"大一圈" | 导出区域是**以节点原点为中心做对称扩展**（`2×max(|left|,|right|)`），内容偏离原点就白留一倍 | 改为**严格紧贴内容**：`size = ceil(右/下)-floor(左/上)+padding×2`、`origin = floor(左/上)-padding`；黄色提示框只在"真的有内边距"时才画（尺寸相同=两线重合，不画） |
| 矢量内容区重复一个「画布空间」下拉 | 与「节点属性」里的同一属性两个入口 | 删掉区块内那份，只留节点属性区 |
| 按钮没有主次/危险分层 | 保存/放弃/导出塞进同一等宽组 | `PrimaryButton`（保存）+ 等宽次操作组 + `DangerButton`（两步确认，分隔线以下） |
| 折叠面板点开是空的 | `SectionHeader` = `SeparatorText` + **空标签** `CollapsingHeader`，正文画在折叠头外面 | 标题即折叠头（返回是否展开），6 处调用全部 `if (...) { ...; SectionEnd(true); }` |

**ConsoleVerify 基线的 5 条 FAIL（本阶段未动、与本阶段无关，留待后续）**：

1. `SCRIPTANIM` ×2：`ScriptBehaviour.StateMachine` 为 null；`Get/Add/Has/Find/StateMachine` 五项 API 缺失
   （脚本门面精简未收口）。
2. `SCRIPTGATE` ×1：SG23 端到端脚本编译 `CS0103/CS0234`（依赖上一条）。
3. `CANVASSHAPE2` ×1：v1 旧档断言要求 `warnings == 0`，但 v1→v3 迁移**按设计**会写一条迁移告警
   （`bg/count` 均已正确）⇒ **断言过期，不是产品 bug**。
4. `GUICOMPOSITE`/`GUISCHEMA` ×1：ComboBox `itemHoverBackground` / `dropButtonHover` 颜色缺 `Reset`
   （清空无法还原主题色）。

### P2.2 九宫格（**已完成** 2026-11-21）

| 层 | 状态 |
|---|---|
| 核心 `NineSliceDrawer`（切片/降级/Tile/像素级断言） | ✅ `NINESLICE_ALL_PASS` + 自检「九宫格绘制 PASS」（四角不被污染、过小降级） |
| **载体：纹理图元的属性**（`CanvasImageCommand.NineSlice / NineSliceCenter`） | ✅ 九宫格**不是独立图元**，是"一张纹理怎么切 3×3 再缩放"的绘制规则；`.cvsh` 仍是 `kind:"image"`，多写 `left/top/right/bottom/center`（旧 `kind:"nine"` 资产读成纹理图元） |
| 画布属性面板 | ✅ 纹理选择 + 四边 DragInt（即时预览）+ 中央模式三连按钮（拉伸/平铺/中空）+ 水平/垂直合计提示 |
| Sprite / GUI 复用 | ✅ Sprite 分组恢复「九宫格」；GUI 背景布局下拉恢复 `NineSlice`（此前为延期隐藏） |

**仍未做**：① 图集选块（`.sepa` → `SourceRect` 的拖拽交互）；② **自定义九宫格切分面板**（可视化拉线定四边，替代手输像素）。

**新增**：`src/Engine/StoneEngine.Rendering/NineSliceDrawer.cs`（完整用法见 `docs/NINESLICE.md`）

```csharp
public enum NineSliceCenterMode { Stretch, Tile, None }
public readonly struct NineSliceBorder { int Left/Top/Right/Bottom; static Uniform(int); static TryParse; }

public static void ComputeSlices(Rectangle dest, NineSliceBorder b, Span<Rectangle> nine);          // 纯函数：目标 9 块
public static void ComputeSourceSlices(Rectangle src, NineSliceBorder b, Span<Rectangle> nine);     // 纯函数：图集源 9 块
public static bool TryComputeTileRepetitions(Rectangle dest, Rectangle src, NineSliceBorder b,
                                             out int columns, out int rows);
public static bool Validate(Rectangle dest, Rectangle src, NineSliceBorder b,
                            NineSliceCenterMode mode, out string reason);
public static bool Draw(SpriteBatch batch, Texture2D tex, Rectangle dest, NineSliceBorder b,
                        Color color, NineSliceCenterMode center = Stretch,
                        Rectangle? source = null, float depth = 0f);   // false = 已降级整图拉伸
```

**降级规则（永不抛、永不画破）**：边框全 0 / 目标小于边宽和 / 边框吃掉源中央 / Tile 超 64 片 → 整图 Stretch。

**接入**
- **GUI**：`BackgroundImageLayout.NineSlice`（枚举末尾）；`Control.BackgroundImageBorder` + `BackgroundImageCenterMode`；
  schema 追加 5 个键（`backgroundBorderLeft/Top/Right/Bottom`、`backgroundCenterMode`，仅在 `backgroundLayout=NineSlice` 时可见）；
  `.gui` 缺省不写 ⇒ 旧档零影响。
- **Sprite**：4 个 `[SceneProperty]` 边宽 + `NineSliceCenter`（分组「九宫格」，全 0 = 关）；
  目标矩形沿用 Sprite 锚点语义（`Sprite.ToTopLeftDestination` 纯函数）；
  **旋转/翻转/自定义 Effect 时安静降级**为普通绘制（这三种组合"看着对、边角会错"，宁可不做）。

**验收（实测）**
| 断言 | 结果 |
|---|---|
| `NINESLICE_ALL_PASS`（CV，纯逻辑） | 9 块面积和 == 目标面积、两两不重叠、中央 `68×68`；图集源切片；三条降级 reason 非空；Tile 3×3 与上限拒绝；边框负数钳 0 / 解析往返；Sprite 锚点换算 + 5 个属性可被检查器识别 |
| `SelfCheckNineSliceRender`（编辑器，真画 RT 读像素） | 12×12 探针画到 100×60：四角保持 4×4、`(20,10)` 未被红色污染（整图拉伸会是红）、中央已填充；目标 10×10 < 边宽 16 ⇒ 整图拉伸且返回 false |

### P2.3 `CanvasNineSliceCommand`

**新增图元**：`TextureName` / `Texture` / `Destination` / 四边距 / `CenterMode`。
纹理缺失时复用 `CanvasImageCommand` 的洋红占位（把那 10 行抽成 `CanvasShape.DrawMissingTexturePlaceholder` 共用）。

**验收**：`CANVASNINE_ALL_PASS` —— JSON 往返（kind/纹理名/边框/中央模式），缺省边框不写。

### P2.4 `CanvasBakeService`（运行时烘焙泵）

**新增**：`src/Engine/StoneEngine.Rendering/Canvas/CanvasBakeService.cs`

```csharp
public static CanvasBakeService Attach(EngineGame game);   // 挂 RenderManagerInitializer 末尾，不新增 I*Initializer
public void Request(Canvas canvas, CanvasBakeKind kind);
public int Pump(GraphicsDevice gd, GameTime time, int budgetMs = 4);
```

**泵逻辑**：版本未变 → 跳过；尺寸抖动 → 等下一帧确认（连续 2 帧同尺寸才烤）；预算耗尽 → 留到下一帧。

**为什么必须泵而不是就地烤**：`Canvas.Bake` 依赖 `EngineGame.SpriteBatch` 且必须在**活动批次外**（编辑器为此专门延迟到 Ticking）。

**验收**：`CANVASBAKESVC_ALL_PASS` —— `ShouldBake` 纯函数 6 种组合（版本相等 / 尺寸变 / 连续 2 帧…）。

---

## 6. P3 计划（编辑器批量操作）

| 项 | 要点 |
|---|---|
| **Delete 抢回**（优先，单点修复） | `EditorUi.HandleShortcuts` 里画布态没分支 ⇒ `Delete` 会删整个节点。照抄 `guiSession != null` 分支的形状 |
| 多选 | `CanvasEditSession.SelectedShapeIds`；`SelectedShapeId` 保留为"主选"（旧调用零改动）；手柄只对主选 |
| 剪贴板 | 新增 `Canvas/CanvasShapeClipboard.cs`，Ctrl+C/X/V/D，偏移 `(8,8)×n` |
| 编组 | **扁平 `GroupId`**，不做 Group 容器（嵌套会让 `.cvsh` 结构级迁移） |
| 图元锁定 | 可选中、不可拖（否则解不了锁） |
| 网格叠加 | 仅内容编辑态 + `CanvasGridStep > 0` + 屏幕间距 ≥4px；超 2000 条自动抽稀 |
| 历史面板 | `Commands` 加 `UndoLabels/RedoLabels`（O(1) 快照），点击 = 连续 Undo，不做索引跳转 |
| 等距吸附 | `SnapAnchors`（矩形中心/圆心/端点/顶点）+ `TryEqualSpacing` |

**验收**：自检 —— 多选整体平移 + 一次 Undo 全回；锁定不位移；复制粘贴 Id 不重复；**画布态 Delete ⇒ 节点仍在、图元 −1**；编组点选一个 ⇒ 全组选中。

---

## 7. P4 计划（性能，保守）

| 项 | 要点 |
|---|---|
| 内容缓存 | `Canvas.EnableContentCache` + `ShouldUseContentCache(node, transform, maxTexture, out reason)` 纯函数 |
| 缓存粒度 | 缓存**内容**（局部像素、透明底），blit 时用 `ComputeTransform` ⇒ **World/Screen 共用一份** |
| 启用条件 | 非子类、无 `Drawing`、无 `Commands`、版本未脏、尺寸未脏、**缩放 ≤1.05 倍** |
| 诊断 | `CanvasDiagnostics.EstimateDrawCalls(asset)` 纯函数 + `Describe()`；Sector 应计 **1** 次 draw |
| 设备上限 | `ActualBakeSize` 语义不变，只在**创建 RT 时**按 `MaxTextureSize` 二次钳制 |

**验收**：`CANVASCACHE_ALL_PASS`（7 条降级逐条 false + reason 非空）、`CANVASDIAG_ALL_PASS`（`1 线 + 1 描边圆(32) + 1 五点多边形 + 1 扇形` == `1+32+3+1`）。

---

## 8. P5 文档

`docs/CANVASNODE-CONVENTIONS.md` 补：
- §7 **画布 vs GUI vs 引用节点 选型表**（交互性 / 分辨率无关 / 每帧变化 / 拾取 / 编辑体验 / 性能 / 持久化）
- §5 烘焙改写：导出 → `RefreshCatalog` → 资产名 `Exports/<name>_bake` → 消费方对照（Sprite/GUI/粒子/动画 ✅，瓦片 `ImageUri` 是**文件路径** ⚠）
- §6 补「内容缓存只在 ≤1.05 倍且无代码绘制时启用」

---

## 9. 已知遗留 / 待确认

| 项 | 说明 |
|---|---|
| 视口 SSAA 未实机验证 | `CanvasRenderer.RenderSupersampled` 只验证了编译与"不破坏其他自检"；**需实机看是否闪烁/错位**（重点检查 RenderTarget 栈恢复） |
| 填充圆走预渲染纹理 | `FillCircle` 用 256×256 圆纹理缩放 ⇒ **大圆会糊**；若出现，改成和椭圆一样的三角扇 |
| `CanvasQualityPreset.High` 的 MSAA | High 只用 SSAA，不叠 MSAA（省带宽）；若实机觉得边缘仍硬可再加 |
| GUI 背景九宫格已支持；`PictureBox.Image` 仍无 | `Control` 背景（面板/按钮/容器底图）已支持 `BackgroundImageLayout.NineSlice`；`PictureBox` 的 `Image` 走自己的 `SizeMode` 绘制，**未接入**（需要给 `PictureBoxSizeMode` 加一个九宫格值，属后续） |
| 画布图元还没有九宫格 | `CanvasNineSliceCommand` 属 P2.3：纹理名 + Destination + 四边距 + 中心模式 |
| Sprite 九宫格未做像素级取证 | 共用已取证的 `NineSliceDrawer`；适配层只做锚点换算（`ToTopLeftDestination` 已单测），未做 GPU 渲染取证 |
| 编辑器视口 RT 无 MSAA | 图层 RT 开了 4×，视口 RT 仍是 1×；P4 可评估 |

---

## 10. 新对话的第一步建议

1. **先跑一遍基线**（六目标 + 自检 + CV），确认起点是绿的（P1 交付时是 `0 错误 / EXIT=0 / 96 PASS / 62 段`）。
2. **读 `docs/CANVASNODE-CONVENTIONS.md`** 了解设计约定，再读本文档第 3、4 节。
3. **P2.1 / P2.2 已交付**（导出闭环见 §5.1；九宫格见 §P2.2 与 `docs/NINESLICE.md`）；下一项是 **P2.3 `CanvasNineSliceCommand`**。
   每完成一项：六目标 → 自检 → CV → 更新本文档的「已交付」表与「已知遗留」。
4. **不要重做 P1 的任何内容**；改 P1 行为前先看第 2 节的断言表，它们会拦住你。