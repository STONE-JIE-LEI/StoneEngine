# StoneEngine 2D 骨骼动画：使用指南与文档地图

> 模块：`StoneEngine.Skeletal`（纯自研；0 PackageReference；不接入 Spine 或任何第三方运行时）
> 维护状态：**Round 9 终局（2026-12-20 下午）· P0–P4 自动验收通过**。完整验收与豁免见 [implementation-status](reviews/25-skeletal-animation/implementation-status.md)。
> API 签名全集：[25-skeletal-animation-api.md](25-skeletal-animation-api.md)（自动生成，107 个公开类型）。

---

## 1. 按目标快速导航

| 我想… | 先读 |
|---|---|
| 了解整体架构/阶段/验收口径 | [25 方案](25-skeletal-animation.md) · [团队评审](25-skeletal-animation-review.md) · [实施验收记录](reviews/25-skeletal-animation/implementation-status.md) |
| 写/读 `.skel`、`.skatlas`、`.skelb` 数据 | [25A 数据格式 v1](25-skeletal-format-v1.md) |
| 导入 Spine（4.0/4.1/4.2 二进制 `.skel`；4.3 二进制基础子集或旧 JSON） | **[29 Spine 二进制导入与版本选择](29-spine-binary-import.md)** · [26 Spine 导入器](26-spine-import.md) · 本文 `3.8 |
| 播放/混合多轨动画 | [27 多轨状态机契约](27-skeletal-multitrack-state.md) · 本文 `3.3 |
| 接入渲染 / 动态缓冲 / 统计 / DebugDraw | [25-P4 渲染](25-skeletal-p4-rendering.md) · 本文 `3.4 |
| 查某个类/方法的签名 | [25-skeletal-animation-api.md](25-skeletal-animation-api.md)（本页 `4 有分组索引） |
| 在编辑器看预览/导入 | 本文 `3.2、`3.8；[P4 渲染 `4](25-skeletal-p4-rendering.md)（Editor 视口骨骼叠加）· **[28 状态机模块 + 只读详情预览](28-skeletal-state-machine-and-viewer.md)** · **[29 Spine 二进制 .skel 导入（4.0/4.1/4.2）](29-spine-binary-import.md)** |
| 用 `.asm` 图做骨骼动画状态机 | **[28 骨骼状态机模块](28-skeletal-state-machine-and-viewer.md)** · 本文 `3.8 |
| 跑示例 / 压力测试 | [templates/SkeletalDemo/README.md](../../templates/SkeletalDemo/README.md) · [templates/SpineSombreroDemo/README.md](../../templates/SpineSombreroDemo/README.md)（免费 Spine 导入新工程） |
| 写测试 / 查夹具期望 | [TestAssets/Skeletal/README.md](../../tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/README.md) |
| 查历次评审/验证/风险 | [reviews 索引](reviews/25-skeletal-animation/README.md)（01–07 + 实施验收） |
| 看变更记录 | [CHANGELOG.md](../../CHANGELOG.md) · [根 README](../../README.md) |

---

## 2. 完整文档地图

### 2.1 规范 / 方案 / 契约

| 文档 | 大小 | 内容 |
|---|---|---|
| [25-skeletal-animation.md](25-skeletal-animation.md) | ~78 KB | **总方案**：架构与数据流、格式摘要、编辑器/资产、渲染与混合、物理/裁剪/约束、多轨、导入、阶段 P0–P4、性能预算与 H4 裁决、验收、测试策略、风险。 |
| [25-skeletal-format-v1.md](25-skeletal-format-v1.md) | ~166 KB | **25A 数据格式冻结稿**：`1–11 基础（通用约定/顶层对象/对象定义/`.skatlas`/校验与上限/错误码）；`12 多皮肤+mesh；`13 IK/Transform；`14 颜色/inherit/deform/drawOrder/Point/BBox；`15 Path；`16 dark/rgb2/rgba2/四混合；`17 Physics；`18 约束 mix 时间轴；`19 LinkedMesh；`20 Clipping；`21 Physics 插值；`22 `.skelb` 容器 v1。 |
| [27-skeletal-multitrack-state.md](27-skeletal-multitrack-state.md) | ~27 KB | **多轨状态机契约**：track 0–15、Alpha/MixBlend、交叉淡化、队列、空动画、四阈值、事件、seek、与 Spine 4.x 的差异。 |
| [25-skeletal-p4-rendering.md](25-skeletal-p4-rendering.md) | ~16 KB | **P4 渲染**：DynamicVertex/IndexBuffer 高水位复用、`SkeletalRenderingStats`、0B 热路径、`SkeletalDebugDraw`（图层/API/公式）、Editor 视口标注接线（菜单/开关）、P4D 测试与限制。 |
| [26-spine-import.md](26-spine-import.md) | ~56 KB | **自研 Spine 4.x JSON → Stone 导入器**：CLI、字段映射、4.0–4.3 差异、physics/path/constraints 时间轴、golden、smoke 153、限制/不支持项。 |
| [29-spine-binary-import.md](29-spine-binary-import.md) | ~9 KB | **Spine 二进制 `.skel` 导入与版本选择**：4.0/4.1/4.2 支持、4.3 基础子集（无约束）、版本头校验、自动转换、`.spine` 不支持、无骨骼编辑、内部缓存策略、测试与限制。 |
| [28-skeletal-state-machine-and-viewer.md](28-skeletal-state-machine-and-viewer.md) | ~4 KB | **骨骼动画状态机模块 + 只读骨骼详情预览（2026-12-20）**：复用 `.asm` 图/通用状态机；骨骼动画进入剪辑下拉；`资产 → 新建 → 骨骼状态机…` 一键铺状态；三栏详情预览（骨骼树/局部世界变换/动画轨道/约束/概览）。 |
| [25-skeletal-animation-review.md](25-skeletal-animation-review.md) | ~46 KB | 团队评审报告：D1–D9 决策、H1/H2/H3/H4 缺口、口径修订、验收建议。 |
| [implementation-status.md](reviews/25-skeletal-animation/implementation-status.md) | ~53 KB | **实施进度与验收记录**：`1–19（各阶段交付、实测数字、Round 9 终局、H1 豁免/H2 修复、人工待办、最终 bench/测试日志）。 |
| [reviews/25-skeletal-animation/README.md](reviews/25-skeletal-animation/README.md) | ~2.6 KB | 评审文件索引与阅读顺序。 |
| 评审 01–07（同目录） | 46–103 KB/篇 | [01 模块目录](reviews/25-skeletal-animation/01-module-catalog.md) · [02 运行时核心](reviews/25-skeletal-animation/02-runtime-core.md) · [03 渲染与资源](reviews/25-skeletal-animation/03-render-assets.md) · [04 编辑器/存档](reviews/25-skeletal-animation/04-editor-save.md) · [05 图表/文档](reviews/25-skeletal-animation/05-diagram.md) · [06 验证](reviews/25-skeletal-animation/06-verification.md) · [07 风险/决策](reviews/25-skeletal-animation/07-risk-decisions.md) |
| [25-skeletal-animation-api.md](25-skeletal-animation-api.md) | 自动生成 | **API 参考（本页配套）**：反射导出的 107 个公开类型 + 公开字段/属性/方法/事件 + XML 注释摘要，按 7 个功能分组。 |
| 架构图 | — | [25-skeletal-animation-architecture.png](assets/25-skeletal-animation-architecture.png) |

### 2.2 示例 / 工具 / 测试

| 路径 | 内容 |
|---|---|
| [templates/SkeletalDemo/README.md](../../templates/SkeletalDemo/README.md) | **300 骨架压力示例**：48 骨/4 mesh 槽/共享 SkeletonData/单图集；`--smoke=600` 运行期 FPS/托管内存采集；run1–7 实测、`--validate`、限制与证据。 |
| [templates/SpineSombreroDemo/README.md](../../templates/SpineSombreroDemo/README.md) | **免费 Spine 完整角色导入新工程**：Spine 4.2 Sombrero（16 骨/10 region/1 个 2s `idle`；PolyForm NC 仅非商业）→ 自研 SpineImport（8 元逐分量 curve、overshoot clamp）→ Stone；3 实例错峰 + `P/R/1/2/3`；`--validate`/`--smoke`/`--shot` 证据、来源与 SHA256。 |
| [TestAssets/Skeletal/README.md](../../tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/README.md) | 全部 `.skel` 夹具与逐条期望：`hero`/`hero_mesh`/`hero_ik`/`hero_fx`/`hero_path`/`hero_top`/`hero_physics`/`hero_clip` + bench 夹具；SKEL00–50 期望值。 |
| [tools/StoneEngine.SpineImport](../../tools/StoneEngine.SpineImport) | 独立控制台导入器（0 第三方依赖）；`--self-test`（156 PASS）、golden 在 `Fixtures/golden`。 |
| [tools/StoneEngine.ConsoleVerify](../../tools/StoneEngine.ConsoleVerify) | 全量自动验证：正常模式 `PASS 2452 / FAIL 5（既有 SD01/02/05/09/10）`；`--bench`（Release pass=9/fail=0/blocked=1）；`SkeletalTests.cs` / `SkeletalBinaryTests.cs` / `SkeletonViewerTests.cs` / `AnimationBridgeTests.cs` / `SkeletalBench.cs`。 |
| [templates/README.md](../../templates/README.md) | 示例工程索引（含 SkeletalDemo）。 |
| [CHANGELOG.md](../../CHANGELOG.md) · [根 README](../../README.md) · [docs/CodeWiki/README.md](README.md) | 变更、模块/工具索引与文档阅读路径。 |
| 生成的 XML 文档 | `src/Engine/StoneEngine.Skeletal/bin/Debug/net8.0-windows/StoneEngine.Skeletal.xml`（源码 XML 注释；本 API 参考的摘要来源）。 |

---

## 3. 使用指南

### 3.1 模块与资产接入

- 可选模块：`skeletal`（L2，依赖 `animation`）。在工程清单启用 `skeletal`；编辑器「新建项目」模块选择或 `EnabledModules` 中包含 `skeletal`。
- 资产清单（`assets.json`）登记（名称/URI 随工程约定；示例来自 SkeletalDemo）：

```json
{
  "basePath": "",
  "assets": [
    { "name": "SkeletalDemo/hero48", "type": "SkeletonData", "uri": "SkeletalDemo/hero48.skel" },
    { "name": "SkeletalDemo/hero48_atlas", "type": "SkeletonAtlas", "uri": "SkeletalDemo/hero48_atlas.skatlas" },
    { "name": "SkeletalDemo/hero48_tex", "type": "Texture2D", "uri": "SkeletalDemo/hero48_tex.png" }
  ]
}
```

- 模块初始化器会注册 `SkeletonData`/`SkeletonAtlas` 清单别名与加载器；`SkeletonDataLoader` 按 `STSK` 魔数在 `.skel` JSON 与 `.skelb` 容器间自动分派（`.skelb` 名无魔数 → `BAD_MAGIC`）。
- `.skatlas` 页名就是引擎资源名；页面贴图由资源系统加载；`SkeletonRenderer` 绑定后按页取 `Texture2D`。
- `SkeletonRenderer` 组件在场景装配时由 `SceneSkeletonBinder` 按 `SkeletonAsset` 绑定；`SkeletalRendererInstaller.EnsureInstalled` 幂等安装唯一 `SkeletalMeshRenderer`。

**场景节点（示例片段）：**

```json
{
  "Type": "StoneEngine.Skeletal.SkeletonRenderer",
  "Properties": {
    "SkeletonAsset": "SkeletalDemo/hero48",
    "SkinName": "default",
    "InitialAnimation": "run",
    "Loop": true,
    "AutoPlay": true,
    "Enabled": true,
    "Name": "SkeletonRenderer"
  }
}
```

`SkeletonRenderer` 关键属性：`SkeletonAsset`、`SkinName`、`InitialAnimation`、`Loop`、`AutoPlay`、`TimeScale`、`FlipX/FlipY`、`Tint`、`Opacity`、`Filter`、`MaterialShader`、`PhysicsInterpolation`、`UpdateOrder`、`ManualTick`、**`Anchor`（锚点 `PivotPreset`，复用 Sprite 的锚点系统）**、**`Pivot`（0..1 归一化）**；组件自动处理 Update → Apply → AdvancePhysics → UpdateWorldTransform → 事件派发/Clip* 生命周期事件。

> **节点锚点（沿用 Sprite 的 `PivotPreset` 枚举与 0..1 归一化交互；映射按“锚点在内容上的位置”，2026-12-20）**：`SkeletonRenderer.Anchor`（TopLeft…BottomRight / Custom；**TopRight = 内容右上角**）+ `Pivot`（0.0–1.0；X 0=左→1=右，Y 0=上→1=下；按 skeleton setup 内容 AABB；setter 夹紧；`EnabledWhen="Anchor == Custom"`；与 `Anchor` 双向 `SyncProperties`）。`AnchorPoint`（skeleton 局部像素）由 `Pivot × setup 内容包围盒` 解析；渲染 / `SkeletalDebugDraw` 按 `(v − AnchorPoint) × Flip × NodeWorld`。示例 `Anchor=BottomCenter` / `Pivot=[0.5,1]` = 脚底中心。默认未显式设置 Pivot 时保持旧行为：锚点=skeleton root。**注意：Sprite 的 PivotPreset 是“内容方向”反向映射；SkeletonRenderer 只沿用枚举/0..1 交互，映射按锚点位置（TopRight→Pivot=(1,0)，BottomCenter→(0.5,1)）。**
> **包围盒拾取**：`ScenePicker` 对 SkeletonRenderer 节点用 `TryGetWorldPickBounds`（当前姿态 region/mesh 的 world AABB，含锚点/翻转/旋转/缩放）；`EditorOverlay` 选中框用同一 AABB。以前只能点中节点原点 10px 内，现点击角色任意部位即可选中。
> 另：Spine 导出的 `skeleton.x/y` 是 AABB 元数据，**不再**当 Stone 根偏移（旧版取反写入导致角色右移 250、锚点看似在画面左下）；导入器现固定写 `x=y=0` 并记 `SKELETON_AABB_XY_IGNORED` INFO（见 26 §5/§6.2）。

### 3.2 编辑器工作流（只读预览/导入/叠加）

- **骨骼预览（只读）**：内容面板双击/右键「骨骼预览（只读）」，或内容面板/检查器「预览」按钮/「资产」菜单「骨骼预览…」→ `SkeletonViewerPanel`：动画列表、皮肤、slots、时间轴拖动、播放/暂停/速度/循环/单步、事件标记与日志、调试叠加开关；**新三栏详情**：右栏「骨骼」树（局部/世界变换只读）、「动画」轨道明细、「约束」、「概览」；点选插槽会高亮所属骨；`.skel` 与 `.skelb` 均可读。只读路由存于 `AssetEditorRegistry` 的并行只读表，不把只读预览标成可编辑能力。CLI 取证：`--skeleton-viewer=<.skel>`。详见 [28](28-skeletal-state-machine-and-viewer.md)。
- **导入 Spine JSON**：「资产 → 导入 Spine JSON…」→ 选 `.json` + 可选 `.atlas` → 调 `StoneEngine.SpineImport` → 同目录 `<stem>.skel`/`<stem>_atlas.skatlas`（重名自动 `_2`；atlas 不与骨骼同名）。工具缺失/失败给出 toast/日志，不崩。**2026-12-21 起导入时自动把 atlas 页 PNG 从 atlas 源目录拷贝到输出 `.skatlas` 同目录**（页资源 basename 与骨骼基名相同时改 `<stem>_tex`；缺失时报告 `PAGE_TEXTURE_MISSING` 警告并提示目标路径）。
- **视口骨骼调试叠加**：视图 → 视口叠加 → 「骨骼调试」开关（默认关）、范围「仅选中/全部」、7 个图层（骨骼/关节/骨轴/网格线框/IK 目标/Path 控制点/包围盒）；实现为 `SceneViewport/SkeletalDebugOverlay.cs` + `EditorOverlay.DrawForEditor`（仅编辑态；F6 不叠加；无快捷键）。图层/API 见 [P4 渲染 `4](25-skeletal-p4-rendering.md)。
- **导入后**：资产扫描 → 资产清单登记 → 场景节点挂 `SkeletonRenderer` → 编辑器 F6 预览或 F5 运行。完整菜单/路由见 implementation-status `19。

### 3.3 程序化运行：最小闭环

```csharp
using Microsoft.Xna.Framework;
using StoneEngine.Skeletal;

// 1) 读取数据（磁盘 / 内存 / 资源管理器均可）
SkeletonData data = SkeletonJsonReader.ParseFile("Content/Characters/hero.skel", "Characters/hero");
SkeletonAtlas atlas = SkeletonAtlasParser.ParseFile("Content/Characters/hero.atlas.skatlas");

// .skelb 容器：
// SkeletonData data2 = SkeletalBinaryCodec.ReadFile("Content/Characters/hero.skelb");
// 也可用 SkeletonDataLoader.Construct(rawBytes, resourceContext)（自动按 STSK 魔数分流）

// 2) 每实体一份 Skeleton + 状态机（共享不可变 SkeletonData）
var skeleton = new Skeleton(data, atlas);
var state = new SkeletalAnimationState(data);

state.SetAnimation("idle", loop: true);                              // track 0
state.AddAnimation("run", delay: 0f, loop: true, mixDuration: 0.2f); // 排队+交叉淡化
state.SetAnimation(1, "wave", loop: true, mixDuration: 0.15f);       // 叠加轨 1（optional）

// 3) 每帧（60Hz 示例；dt 单位秒）
const double dt = 1.0 / 60.0;
state.Update(dt);                 // 推进时间 + 收事件到 state.Events
state.Apply(skeleton);            // 先 SetToSetupPose，再按轨写入骨/槽/约束覆盖
skeleton.AdvancePhysics(dt);      // 有 physics 约束时；state.Apply 之后、UpdateWorldTransform 之前
skeleton.UpdateWorldTransform();  // 求解约束/世界矩阵 + PoseVersion++
```

- 多轨（track 0–15）、`Alpha`/`MixBlend`、阈值、队列、`Seek` 的精确语义见 [27 多轨契约](27-skeletal-multitrack-state.md)。
- `SkeletalAnimationState` 自身不派人；事件在 `state.Events`（`SkeletonEventQueue`：`Events`/`Count`/`Clear()`/`ToArray()`）。
- 只是回放/取样不需要 GPU；可无头直接驱动（测试即如此）。

### 3.4 渲染：两种入口

**A. 场景组件（推荐，自动管线）**

`SkeletonRenderer` 自动完成：绑定 `SkeletonData`/`SkeletonAtlas`/页纹理、状态机推进、姿态求解、装配、批量渲染、事件与 Clip* 事件；多实例共享 `SkeletonData`，同一帧按 `SkeletalMeshRenderer` 合并段（页 × 混合 × 采样器 × 裁剪）。
需要手动绑定（测试/编辑期）：`renderer.BindData(data, atlas)` 或 `renderer.BindFromResource(resourceManager, warnings)`；重绑 `Rebind(rm, assetName, warnings)`。运行时换肤 `SetSkin` / 换附件 `SetAttachment` / 槽颜色 `SetSlotColor` / 手动 Seek `Seek` 等见 [API 的 SkeletonRenderer 段](25-skeletal-animation-api.md#type-skeletonrenderer)。

**B. 低层 CPU 渲染计划（无头/自定义渲染）**

```csharp
// 纯 CPU：从姿态生成 draw items + 顶点/索引/段（不触碰 GraphicsDevice）
SkeletalAssemblyInput input = SkeletalRenderDataBuilder.BuildAssemblyInput(
    skeleton, atlas, Matrix.Identity, flipX: false, flipY: false,
    tint: Color.White, opacity: 1f, filter: SkeletalFilter.Inherit);

SkeletalFrameBuffer frame = SkeletalVertexAssembler.Build(input); // 或复用 frame + AppendSkeleton(frame, input)
// frame 内含顶点/索引/段/ClipMask 等；检查可用 input.DrawItemCount / frame.SegmentCount 等（API 参考）
```

- 渲染细节（动态缓冲/DrawIndexedPrimitives/混合/裁剪 stencil/0B 分配/统计）见 [P4 渲染](25-skeletal-p4-rendering.md)。
- 纯自研校验：`ResolveBlendState`（Normal/Additive/Multiply/Screen）、`SkeletalColorMath`（双色公式 CPU 参考）、`SkeletalClipMath`。
- 约束排序为 `(order, 文件序)`；`Skeleton.UpdateWorldTransform()` 全量世界矩阵 → 逐个约束求解 → 再全量。

### 3.5 事件与回调

- 动画事件由 `animations.<a>.events` 时间轴按区间收集到 `state.Events`（阈值：`EffectiveAlpha ≥ EventThreshold`）。
- 组件已自动派发：实现 `[EventCallback]` 方法（方法名=事件名）可接 0 参 / `int` / `float` / `string` / `Node` / `AnimationEvent` 单参；反射按事件名重新解析（热重载安全），告警去重；事件帧有反射分配（不纳入 0B）。
- 低层：`var dispatcher = new SkeletonEventDispatcher(); dispatcher.Drain(node, state.Events);`（或逐条 `Dispatch`）。
- 组件事件：`EventTriggered`（派发后的 `SkeletonEvent`）、`ClipStarted`/`ClipCompleted`/`ClipLoopCompleted`/`ClipEventTriggered`（track 0 生命周期；供 host/状态机）；`UpdateOrderChanged`。

### 3.6 Physics 可选渲染插值

```csharp
// 组件方式（默认关闭）：
renderer.PhysicsInterpolation = true;
// 低层：每帧 AdvancePhysics 后、UpdateWorldTransform 前
skeleton.PhysicsInterpolationEnabled = true;
skeleton.AdvancePhysics(dt);
skeleton.PhysicsInterpolationAlpha = skeleton.PhysicsAccumulatorFraction; // 0..1
skeleton.UpdateWorldTransform();
```

- `AdvancePhysics`：固定步 `h=1/120s`，单次最多 8 步，多余丢弃并计 `PhysicsDroppedStepCount`；父骨惯性按调用采样（跨帧率严格一致仅对静止父骨/gravity-wind 场景）。
- 插值写回 `base + lerp(previous, current, alpha) × mix`；默认关闭时 alpha=1，与 P3a-2 完全一致。契约见 [25A `17](25-skeletal-format-v1.md) / [`21](25-skeletal-format-v1.md)。

### 3.7 存档与 `.skelb`

- 存档参与者 `SkeletonRendererSaveParticipant`（Key `Skeletal.SkeletonRenderer`、SaveOrder 170、LocalVersion 1）随 `SaveSystemInitializer` 注册；保存绑定/轨道状态/皮肤/附件等，读档恢复；`verify-save` 13 阶段中含骨架往返。
- `.skelb`（v1）是 `STSK` + version + flags + payload length + CRC32 + **原样 UTF-8 Stone JSON**（去 BOM）的容器，**不是紧凑编码/不压缩**；同 data 两次写一致、往返一致；错误码 `TRUNCATED/BAD_MAGIC/UNSUPPORTED_VERSION/UNSUPPORTED_FLAGS/LIMIT_EXCEEDED/TRAILING_BYTES/CRC_MISMATCH`。读写：`SkeletalBinaryCodec.Write/Read/TryRead/ReadFile/WriteFile`。CLI/资产加载自动按魔数分流。

### 3.8 Spine 4.x 导入

```powershell
# 自测（当前 156 PASS）
dotnet run --project tools/StoneEngine.SpineImport -c Debug -- --self-test
# 单次转换
StoneEngine.SpineImport --spine <in.json> --out <out.skel> --atlas <in.atlas> --out-atlas <out.skatlas> [--report <report.txt>] [--best-effort | --strict]
```

- 支持字段/默认补齐/诊断/不支持项见 [26 文档](26-spine-import.md)；自编夹具与 golden 在 `tools/StoneEngine.SpineImport/Fixtures`。
- 自测夹具全部自编；另外 `templates/SpineSombreroDemo` 使用真实免费 Spine 4.2 导出（PolyForm NC，仅非商业）做示例与回归（见该工程 README）。导入器为独立工具（0 第三方运行时）。
- **骨骼动画状态机**：复用通用 `.asm` 状态机与 `GraphEditorPanel`；图编辑器剪辑下拉已包含 `.skel/.skelb` 动画名；「资产 → 新建 → 骨骼状态机…」按骨骼动画一键铺状态。运行时在带 `SkeletonRenderer` 的节点上加 `AnimationStateMachineComponent` 并选 `.asm`。详见 [28](28-skeletal-state-machine-and-viewer.md)。

---

## 4. API 分组索引（详见 [25-skeletal-animation-api.md](25-skeletal-animation-api.md)）

| 分组 | 核心类型（点击进 API 明细） |
|---|---|
| 运行时核心 | [Skeleton](25-skeletal-animation-api.md#type-skeleton) · [Bone](25-skeletal-animation-api.md#type-bone) · [Slot](25-skeletal-animation-api.md#type-slot) · [Attachment](25-skeletal-animation-api.md#type-attachment) · [RegionAttachment](25-skeletal-animation-api.md#type-regionattachment) · [MeshAttachment](25-skeletal-animation-api.md#type-meshattachment) · [PathAttachment](25-skeletal-animation-api.md#type-pathattachment) · [ClippingAttachment](25-skeletal-animation-api.md#type-clippingattachment) · [SkeletonEvent](25-skeletal-animation-api.md#type-skeletonevent) · [SkeletonEventDispatcher](25-skeletal-animation-api.md#type-skeletoneventdispatcher) |
| 动画状态机 | [SkeletalAnimationState](25-skeletal-animation-api.md#type-skeletalanimationstate) · [SkeletonTrackEntry](25-skeletal-animation-api.md#type-skeletontrackentry) · [MixBlend](25-skeletal-animation-api.md#type-mixblend) |
| 数据模型/时间轴 | [SkeletonData](25-skeletal-animation-api.md#type-skeletondata) · [BoneData](25-skeletal-animation-api.md#type-bonedata) · [SlotData](25-skeletal-animation-api.md#type-slotdata) · [SkinData](25-skeletal-animation-api.md#type-skindata) · [MeshAttachmentData](25-skeletal-animation-api.md#type-meshattachmentdata) · [AnimationData](25-skeletal-animation-api.md#type-animationdata) · [BoneTimeline](25-skeletal-animation-api.md#type-bonetimeline) · [SlotColorTimeline](25-skeletal-animation-api.md#type-slotcolortimeline) · [DeformTimeline](25-skeletal-animation-api.md#type-deformtimeline) · [DrawOrderTimeline](25-skeletal-animation-api.md#type-drawordertimeline) · [IkConstraintData](25-skeletal-animation-api.md#type-ikconstraintdata) · [TransformConstraintData](25-skeletal-animation-api.md#type-transformconstraintdata) · [PathConstraintData](25-skeletal-animation-api.md#type-pathconstraintdata) · [PhysicsConstraintData](25-skeletal-animation-api.md#type-physicsconstraintdata) · [ConstraintMixTimeline](25-skeletal-animation-api.md#type-constraintmixtimeline) |
| 数学/约束求解 | [Affine2D](25-skeletal-animation-api.md#type-affine2d) · [BoneInheritance](25-skeletal-animation-api.md#type-boneinheritance) · [ConstraintInstance](25-skeletal-animation-api.md#type-constraintinstance) · [ConstraintSolver](25-skeletal-animation-api.md#type-constraintsolver) · [PathSolver](25-skeletal-animation-api.md#type-pathsolver) · [PhysicsSolver](25-skeletal-animation-api.md#type-physicssolver) · [IkChainSolver](25-skeletal-animation-api.md#type-ikchainsolver) |
| 加载/图集/.skelb | [SkeletonJsonReader](25-skeletal-animation-api.md#type-skeletonjsonreader) · [SkeletonAtlasParser](25-skeletal-animation-api.md#type-skeletonatlasparser) · [SkeletonDataLoader](25-skeletal-animation-api.md#type-skeletondataloader) · [SkeletonAtlasLoader](25-skeletal-animation-api.md#type-skeletonatlasloader) · [SkeletalBinaryCodec](25-skeletal-animation-api.md#type-skeletalbinarycodec) · [SkeletonLoadException](25-skeletal-animation-api.md#type-skeletonloadexception) |
| 渲染/DebugDraw | [SkeletonRenderer](25-skeletal-animation-api.md#type-skeletonrenderer) · [SkeletalMeshRenderer](25-skeletal-animation-api.md#type-skeletalmeshrenderer) · [SkeletalRenderDataBuilder](25-skeletal-animation-api.md#type-skeletalrenderdatabuilder) · [SkeletalVertexAssembler](25-skeletal-animation-api.md#type-skeletalvertexassembler) · [SkeletalFrameBuffer](25-skeletal-animation-api.md#type-skeletalframebuffer) · [SkeletalAssemblyInput](25-skeletal-animation-api.md#type-skeletalassemblyinput) · [SkeletalRenderingStats](25-skeletal-animation-api.md#type-skeletalrenderingstats) · [SkeletalDebugDraw](25-skeletal-animation-api.md#type-skeletaldebugdraw) |
| 模块/场景/存档 | [SkeletalEngineModule](25-skeletal-animation-api.md#type-skeletalenginemodule) · [SkeletalModuleBootstrap](25-skeletal-animation-api.md#type-skeletalmodulebootstrap) · [SceneSkeletonBinder](25-skeletal-animation-api.md#type-sceneskeletonbinder) · [SkeletalSaveRegistration](25-skeletal-animation-api.md#type-skeletalsaveregistration) · [SkeletonRendererSaveParticipant](25-skeletal-animation-api.md#type-skeletonrenderersaveparticipant) |

> API 参考页包含 107 个公开类型的完整签名、枚举值、字段/属性/方法/事件、XML 摘要。部分没有 XML 注释的成员摘要为空，但签名齐全；需要行为语义时以对应规范文档/源码 XML 注释为准。

---

## 5. 数据格式一页速览

- **`.skel`（JSON，v1）顶层**：`format`、`version`、`skeleton`（atlas/x/y/width/height/fps/hash…）、`bones`、`slots`、`skins`、可选 `events`、`animations`、`constraints`。详细对象字段/校验/错误码见 [25A `1–`8](25-skeletal-format-v1.md)。
- **`.skatlas`**：多页文本图集（页名行=资源名，页属性，区域行+属性）；严格文法见 25A `5。
- **支持特性**（25A 扩展节）：多皮肤+加权 mesh（`12）、IK/Transform（`13）、槽颜色/inherit/deform/drawOrder/Point/BBox（`14）、Path（`15）、dark/rgb2/rgba2/四混合（`16）、Physics（`17）、约束 mix 时间轴（`18）、LinkedMesh（`19）、Clipping（`20）、Physics 插值（`21）、`.skelb`（`22）。
- **错误模型**：`SkeletonLoadException { Code, File, Path }`（`Message` 含 `[CODE] file: path: message`）；冻结错误码如 `INVALID_JSON`、`BAD_FORMAT`、`UNKNOWN_FIELD`、`REF_NOT_FOUND`、`VALUE_OUT_OF_RANGE`、`LIMIT_EXCEEDED`、`P2_NOT_SUPPORTED`、`DUPLICATE_CHANNEL`、`BAD_MAGIC`、`CRC_MISMATCH` 等；完整表见 25A `8、`18–`20、`22。
- **限制**：`.skelb` v1 非紧凑编码；`.skel` 上限 16 MiB；`.skatlas` 1 MiB/页 4096/等（见 25A `6）；约束时间轴仅 mix 类通道；Clipping 单级；LinkedMesh 克隆式；Physics 非 Spine 逐比特模型。

---

## 6. 常用命令 / 验收

```powershell
# 工程构建
dotnet build src/Engine/StoneEngine.sln -c Debug
dotnet build src/Editor/StoneEngine.Editor.sln -c Debug

# 全量测试（普通模式不改退出码：解析 ^FAIL / *_ALL_PASS）
dotnet run --project tools/StoneEngine.ConsoleVerify -c Debug --no-build

# 基准（Release；仅 SKELB；--bench-report 可落盘）
dotnet build tools/StoneEngine.ConsoleVerify -c Release
dotnet run --project tools/StoneEngine.ConsoleVerify -c Release --no-build -- --bench

# 存档 / 导入器自测
dotnet run --project tools/StoneEngine.Scaffold -c Debug --no-build -- verify-save
dotnet run --project tools/StoneEngine.SpineImport -c Debug --no-build -- --self-test

# Editor 自检（H2 已修复）
src/Editor/StoneEngine.Editor.SelfCheck/bin/Debug/net8.0-windows/StoneEngine.Editor.exe --selfcheck

# SkeletalDemo（300 骨架，--smoke=600 约 10s；--shot 可截图）
templates/SkeletalDemo/Builds/Debug/SkeletalDemo/SkeletalDemo.exe --smoke=600 --log-dir .temp/skeletal-demo/run
```

**Round 9 终局自动验收**：Engine/Editor/ConsoleVerify build 0 error；`verify-save` 13 阶段 PASS；ConsoleVerify **PASS 2452 / FAIL 5（仅既有 SD01/02/05/09/10）**、SKEL 439/0、SKELBIN 29/0、P3B 7/7、P4V 51/51（原 17 + 详情/状态机 6 + 贴图 2 + 内容包围盒 1 + 二进制 11）、SKELDBG 6/6、五 `*_ALL_PASS`；`--bench` Release **pass=9 / fail=0 / blocked=1（仅 GPU draw call SKELB06G）** → `SKELBENCH_ALL_PASS`；Editor selfcheck exit0 / 57 PASS / 0 FAIL；SkeletalDemo run7 **61.94 FPS / 24.1MB 托管 / 300 骨架 PASS** + `--validate` PASS。见 [implementation-status `19](reviews/25-skeletal-animation/implementation-status.md)。

**人工/豁免（如实保留）**：H1 既有 5 条 SD 基线 FAIL（旧模板被删，非 Skeletal；保留豁免，不写全量全绿）；GPU 实屏像素对拍/Editor DebugDraw 真帧、F3/Profiler 复核仍待人工；Player 运行态 DebugDraw 未做；`SKELB06G` GPU draw call 无头 blocked（headless segment=1 证据）；`SKELB04B` 为信息项、无预算；16KB 实例口径=仅 Skeleton runtime。

---

*本指南与 API 参考为 2026-12-20 Round 9 终局状态。源码变更后请同步更新本文件/重新生成 API 参考。*