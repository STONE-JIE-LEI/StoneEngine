# 25-skeletal-animation 架构图一致性审计（task-5 / diagram）

| 项 | 内容 |
|---|---|
| 审计对象（图） | 附件 `1990aa77…8e3e`（PNG，1696×1374，sha256 `1990aa7770cc469165c73898901f4e2c7133f98203320ca819f8427ed2bf8e3e`）；`read_image` 原图 + PIL 裁剪逐箭头核对（裁剪临时图已删除） |
| 对照文档 | `docs/CodeWiki/25-skeletal-animation.md`（526 行，长度 54626 B，sha256 `A3ECEF24C4D9F9E599631E465B3C5C0A7C93ADA1DF7EECA59903F1F3CC80D882`，LastWrite 2026-12-19T20:18:40；状态「策划 / 待评审」:3） |
| 源码基线 | 当前工作树 `RenderManager.cs` / `IRenderer.cs` / `IRenderInfo.cs` / `RenderableComponent.cs` / `RenderLayer.cs` / `EngineGame.cs` / `Node.cs` / `UpdateContracts.cs` / `EngineModuleRegistry.cs` / `SceneAssetScene.cs` / `ParticleRegistration.cs` / `ParticleSystem.cs`（均为只读核对） |
| 写入范围 | 仅本报告 `.temp/skeletal-review/diagram.md`；**未改 src/docs**；未运行构建或测试 |
| 任务 | `task-5`（owner=diagram，先 claim 后 complete） |

## 0. 执行摘要（5 行）

- **结论**：图不能按现状随文发布——纵向主链 `SkeletalAnimationState → Physics → GPU 批次段 → 引擎接线 → RenderManager` 有 3 处次序/方向错误，并绕开 Transform/IK/Path、顶点装配、SkeletalMeshRenderer；另有 atlas loader 缺失与全图零阶段标注。
- **最严重 3 项**：① 图把 `Skeleton → SkeletalAnimationState` 画反；实际是 `State.Update(dt)` + `State.Apply(skeleton)` 写 Skeleton 局部姿态（§5.2:115-118 vs §7.7:321、§7.5:303）。② 图与 §5.2:117 把约束写成固定 `Transform→IK→Path→Physics`；§7.4:265 是加载期按 `(updateOrder, 数据顺序)` 稳定排序（risk-decisions 已裁决按此口径）。③ RenderManager 收集/排序被画在 BatchRender/GPU 之后；实际在 Update/FixedUpdate 的 `RefreshRenderDataIfDirty`（RenderManager.cs:298-311、1189-1209），`BatchRender` 在 Draw 的层批处理里（RenderManager.cs:1110-1136，调用点 :1134）。
- **这些不是只改图**：`Apply(dt)`（§5.2:115）、固定约束顺序（§5.2:117）、正文缺 RenderManager 收集/排序（§5.2:120-124）与图同源；须同步回改正文。
- **其它高优先**：图只写「SkeletonData 加载器」，缺 `SkeletonAtlasLoader`/`Texture2D`（§5.2:108、§7.8:340、§9:394）；且 §5.2:110/§7.1:232「SkeletonData 含 Atlas 区域表」与 §6.2:196/§7.8:337/340 独立 `SkeletonAtlas` 冲突（risk-decisions 已裁决：SkeletonData 只存 `AtlasName`）。全图无 v1/P1–P4 标注，`.skelb`（P4）与 v1 `.skel/.skatlas` 混列；§9 未列 `UpdateContracts.cs` 白名单——`IUpdatableDriver` 是 internal 且 `InternalsVisibleTo` 无 `StoneEngine.Skeletal`（UpdateContracts.cs:9-26,126）。
- **状态与限制**：`Test-Path src/Engine/StoneEngine.Skeletal` = **False**（无实现）；未运行 build/run，Skeletal 行为属设计推断/未验证；引擎侧事实全部以源码行号为准。已通知 runtime-core / render-assets / module-catalog / verification / risk-decisions / editor-save 并抄送 lead。

## 1. 最高优先级发现（Top 5，证据见 §4/§5）

| 排序 | 发现 | 已确认证据 | 建议/责任 |
|---|---|---|---|
| 1 | **D-01 状态↔骨架方向反 + API 冲突**：`Skeleton→State→Physics` 主链；`Apply(dt)` 与 §7.7 的 `Update(dt)`/`Apply(skeleton)` 两 API 冲突 | 图 row A/纵向；§5.2:115-118、§7.7:321、§7.5:303、§7.8:337 | 改 `State.Update(dt) → State.Apply(skeleton) → Skeleton 局部姿态`；同步改 §5.2:115；runtime-core 已确认 |
| 2 | **D-02 约束顺序被固化且入口错**：固定类型链 `Transform→IK→Path→Physics` + `IkChainSolver` 混入「链式」 | §5.2:117 vs §7.4:265；§7.4:269/278/282/287-299；risk-decisions 裁决；runtime-core 回复 | 按 `(updateOrder, 数据顺序)` 稳定排序；类型顺序仅示例；`IkChainSolver` 独立脚本工具；runtime-core/lead |
| 3 | **D-03 RenderManager 先后倒置**：图把「收集与排序」放在 GPU 批次段之后，且把顶点装配放在 Renderer 之前 | RenderManager.cs:298-311、1189-1209、1110-1136（:1134）、1146-1180；EngineGame.cs:699/710/723 | 收集/排序（Update 期）→ BatchRender（Draw 期，内含顶点装配/段/提交）→ RT 链；render-assets 已通知 |
| 4 | **D-05 loader/资源链缺失 + Atlas 归属矛盾**：只画 SkeletonData 加载器；SkeletonData「含 Atlas 区域表」vs 独立 SkeletonAtlas | §5.2:108/110；§6.2:195-197；§7.1:232；§7.8:337/340；§9:394/399-400；risk-decisions 裁决 | 图补 `SkeletonAtlasLoader` + 逐页 `Texture2D`；SkeletonData 只存 `AtlasName`，区域表归 SkeletonAtlas；module-catalog/lead |
| 5 | **D-07 全图零阶段标注 + 文内阶段矛盾**：`.skelb`(P4) 与 v1 混列；Physics/Clipping/全混合/双色/[EventCallback]/存档(P3) 无标签；PathAttachment/LinkedMesh 阶段冲突 | 图；§6.3:199-202；§13:477/482/487/492；§7.3:259 vs §7.6:317；§13:482-483；risk-decisions 裁决 | 逐节点标 P1–P4；`.skelb` 单独 P4 虚线；PathAttachment→P2、LinkedMesh→P3；verification/runtime-core/lead |

## 2. 证据分级、方法与图面转录

### 2.1 证据级别（全文统一）

- **【已确认】**：直接读到的文档行、现有源码行、或命令输出，给出 `路径:行`；可复核。
- **【推断】**：由多个已确认事实推导、但未在实现或运行中观察到（例如「按此图实现会如何」）。
- **【未验证】**：`StoneEngine.Skeletal` 尚未实现，涉及该模块运行期行为、性能、像素结果、Mermaid 实际渲染效果等。
- 图中所有「建议修改」都只是评审建议，不是已落地方案；任何实现相关结论在代码落地前均为【未验证】。

### 2.2 方法

1. `read_image` 读取附件原图（1696×1374 PNG）；因个别箭头较细，用 PIL 裁剪三处区域放大核对（裁剪文件在 `.temp/skeletal-review/crop-*.png`，核对后已删除，未留作交付物）。
2. `read` 通读 `docs/CodeWiki/25-skeletal-animation.md` 526 行（首次读取工具输出在 493 行处截断，已用 offset 补读 494–526）。
3. 用 `grep`/`read` 核对 `RenderManager` 收集、排序、分层、合批、Draw 调用链；`IRenderInfo`、`RenderableComponent`、`RenderLayer.YSortEnabled`、`EngineGame` 循环、`Node.Update`、`UpdateContracts` 白名单、模块生命周期、既有 installer 模式。
4. 对照 teammate 消息（runtime-core、module-catalog、risk-decisions）交叉验证；未独立复核的队友结论在 §9 标明来源。
5. 没有运行 `dotnet build`/测试；本任务为文档/图审计，构建基线由 verification 负责。

### 2.3 图面转录（我实际读到的节点与箭头）

**节点**：

- 顶行（蓝）：`Spine 4.x 导出`（JSON + atlas + PNG）→ `SpineImport`（Y 翻转 · 版本校验 · 报告）→ `原生资产`（.skel · .skatlas · .skelb）→ `ResourceManager`（SkeletonData 加载器）。
- 模块框标题：`StoneEngine.Skeletal · L2 可选模块（依赖 animation）`。
- Row A：`SkeletonData`（共享不可变数据）→ `Skeleton 实例`（姿态与约束求解）→ `SkeletalAnimationState`（多轨混合与事件）。
- Caption：`按 UpdateOrder 顺序求解：写局部姿态 → 按需重算世界矩阵`。
- Row B（紫）：`Transform`（变换混合约束）→ `IK`（解析二骨 / 链式）→ `Path`（Bezier 弧长采样）→ `Physics`（固定子步弹簧 / 惯性）。
- Row C（绿）：`顶点装配`（Region / 蒙皮 LBS / Deform）→ `SkeletalMeshRenderer`（IRenderer · 幂等安装）→ `GPU 批次段`（纹理页 × 混合模式 × 裁剪）。
- Footer（米）：`引擎接线：SkeletonRenderer 组件 · SceneSkeletonBinder · 存档参与者 · [EventCallback] 事件`。
- 底部：`RenderManager 收集与排序`（Layer · Order · 相机 View / Projection）→ `世界层 RT → 后处理 → 窗口`（与 Sprite / 粒子 / 网格共层叠放）。

**箭头（实测，含裁剪放大核对）**：

- 顶行横向：`Spine 4.x 导出 → SpineImport → 原生资产 → ResourceManager`。
- `ResourceManager` 向下进入**模块外框顶边**（不指向具体节点）。
- Row A：`SkeletonData → Skeleton 实例 → SkeletalAnimationState`。
- 纵向：`SkeletalAnimationState ↓ Physics`；`Physics ↓ GPU 批次段`；`GPU 批次段 ↓ 引擎接线`；`引擎接线 ↓ RenderManager 收集与排序`。
- Row B：`Transform → IK → Path → Physics`；Row C：`顶点装配 → SkeletalMeshRenderer → GPU 批次段`。
- 底部：`RenderManager 收集与排序 → 世界层 RT → 后处理 → 窗口`。

**按箭头走出来的实际主链**：`ResourceManager →（框）… → SkeletonData → Skeleton 实例 → SkeletalAnimationState → Physics → GPU 批次段 → 引擎接线 → RenderManager 收集与排序 → 世界层 RT → 后处理 → 窗口`。

> **关键图面事实**【已确认】：`Transform`、`IK`、`Path` 一侧只有 `Transform` 横向出边、没有来自 State/Skeleton 的入边；`顶点装配` 也只有横向出边、没有入边。纵向只需要 `State↓Physics` 与 `Physics↓GPU` 就能从 row A 走到 row C，因此 **Transform/IK/Path 与顶点装配/SkeletalMeshRenderer 都在主链之外**。这就是 D-04。

## 3. 问题清单总表（严重度 + 建议）

| ID | 严重度 | 位置 | 问题 | 建议 |
|---|---|---|---|---|
| D-01 | 严重 | 图 row A/纵向；§5.2:115 | `Skeleton → State → Physics` 方向反；`Apply(dt)` 与 §7.7 的 `Update(dt)`/`Apply(skeleton)` 冲突 | 改 `SkeletonRenderer.Update(dt) → State.Update(dt) → State.Apply(skeleton) → Skeleton 局部姿态`；同步改 §5.2:115；见 §4.1 |
| D-02 | 严重 | 图 row B/纵向；§5.2:117 vs §7.4:265 | 约束被画成固定 `Transform→IK→Path→Physics`；`IkChainSolver`「链式」混入；`Transform` 无入边；世界矩阵/poseVersion 两口径未统一；约束数据 `updateOrder` 字段缺失 | 约束改为 Skeleton 内「加载期已排序 constraints[] 逐项」；删固定类型箭头；`IkChainSolver` 独立为脚本工具；统一「每约束子树重算 + 最终世界变换 + poseVersion」；所有约束数据显式带 `updateOrder`；见 §4.1 |
| D-03 | 严重 | 图 row C/纵向/底部；§5.2:120-124 | RenderManager 收集/排序画在 BatchRender/GPU 之后；`顶点装配` 画在 Renderer 之前、又被单独当流水线阶段 | 收集/排序（Update 期）→ BatchRender（Draw 期；内含顶点装配→分段→提交）→ RT 链；§5.2 [Render] 补 RenderManager；见 §4.1 |
| D-04 | 严重 | 图整体拓扑 | 纵向主链 `State→Physics→GPU→footer→RenderManager` 绕过 Transform/IK/Path、顶点装配、SkeletalMeshRenderer；两条横排是断头孤链 | 不要小修；按 §9 的 Mermaid 重建，显式画出完整链路；见 §4.1 |
| D-05 | 高 | 顶行 ResourceManager；§5.2:108/110、§7.1:232 vs §6.2:196、§7.8:337/340、§9:394 | 缺 `SkeletonAtlasLoader` 与逐页 `Texture2D`；`SkeletonData`「含 Atlas 区域表」与独立 `SkeletonAtlas` 冲突 | 图补 `SkeletonAtlas`→`Texture2D` 装载边与 `AtlasName`；SkeletonData 只存 `AtlasName`，区域表归 SkeletonAtlas（risk-decisions 已裁决）；改 §5.2:110/§7.1:232；见 §4.2 |
| D-06 | 高 | 底部 RenderManager 节点；§8.1:351 | 排序键写成 `Layer · Order · 相机 View / Projection`：相机不是排序键（属 IRenderInfo 输入）；漏 YSort、渲染器哈希、收集前序；§8.1:351「同层全部 SkeletonRenderer 同批」过强 | 按 RenderManager.cs:113-144 重写排序键；相机移到 IRenderInfo 输入；§8.1:351 改为「连续同 IRenderer（且模板模式未变）才同批」；补 YSort；见 §4.2 |
| D-07 | 高 | 全图；§13 | 全图零阶段标签；`.skelb`（P4）与 v1 `.skel/.skatlas` 混列且从 SpineImport 箭头进入；P3 能力无标签；文内阶段冲突 | 逐节点加 P1/P2/P3/P4；`.skelb` 单独虚线 P4；SpineImport 标 P2 最小→P3 完整；PathAttachment→P2、LinkedMesh→P3（risk-decisions 裁决）；见 §7 |
| D-08 | 高 | 图 footer「引擎接线」 | 把 SkeletonRenderer（P1 主节点）、SceneSkeletonBinder（P1 装载）、存档参与者（P3）、[EventCallback]（P3）压成一层且置于 GPU 下游；缺事件链与 `IAnimationClipHost` | 提升 SkeletonRenderer 到 Update/Render 主体；Binder→LOAD；Save→EXT(P3)；补 `SkeletonEventQueue→Dispatcher→ScriptEventMethodReflection→[EventCallback]` 与 `.asm→IAnimationClipHost`；见 §4.2 |
| D-09 | 高 | 图 `顶点装配`/`世界变换` 缺失 | 「③ 世界变换」只在 caption；顶点装配缺输入：节点世界变换 × 骨架根 × Flip、`poseVersion` 只读、View/Projection、InputTexture blit、RenderInfo 返回；图上「LBS / Deform」顺序可能读反 | 加 `WorldTransform+poseVersion` 节点；标注「Deform → LBS → 节点×根×Flip」；BatchRender 标只读 pose + IRenderInfo + blit + RenderInfo 返回；见 §4.2、§4.1 |
| D-10 | 高 | §5.2:127、§7.8:341、§9；图未标 | `IUpdatableDriver` 是 internal，`UpdateContracts.cs:9-26` 的 `InternalsVisibleTo` 无 `StoneEngine.Skeletal`；§9 接线清单未列 `UpdateContracts.cs`；若改走 public `IUpdatable`，`Node.Update` 先内部后 public（Node.cs:815-857），事件派发「本帧 Update 末尾」不是节点级末尾 | 实现前加 `InternalsVisibleTo` 或明确用 public `IUpdatable`；图上 SR 入口标前置条件；事件队列标「本帧组件 Update 末尾」；§9 增一行；见 §4.2 |
| D-11 | 中 | 图 `SkeletalMeshRenderer · IRenderer · 幂等安装` | 混淆 renderer 与 installer；`EnsureInstalled` 在 SkeletonRenderer.Initialize 调用一次并向 `RenderManager.Renderers.Add`，不是 BatchRender 的阶段 | 拆出 `SkeletalRendererInstaller.EnsureInstalled(game)`（P1）到 INIT 节点；SkeletalMeshRenderer 只标 IRenderer / BatchRender；见 §4.2 |
| D-12 | 中 | 图 `GPU 批次段`、`顶点装配` | 段键漏 Sampler、Shader/Material override；未写「仅合并相邻同键段」；缺 DrawUserIndexedPrimitives / try-finally 状态还原 / Clipping 降级 / P4 动态 VB | 段键改为「纹理页 × BlendMode × Clip/模板 × Sampler × Shader/Material 覆盖」；注明仅相邻；补提交与降级；见 §4.3 |
| D-13 | 中 | 图缺节点 | 缺 `SkeletonAtlas`、`Texture2D`、`SkeletonEventQueue`、`SkeletonEventDispatcher`、`ScriptEventMethodReflection`、`IAnimationClipHost`、`SkeletalRendererInstaller`、`IRenderInfo`、`SkeletonViewerPanel`、`SkeletonPool`、`SkeletalDemo/bench`；`1 份 SkeletonData → N 个 Skeleton` 与 `new Skeleton(data)` 未表达 | 按 §9 Mermaid 补齐；P4 项目用虚线/附注；见 §4.3 与 §9 |
| D-14 | 中 | 图多处用词 | `UpdateOrder`（C# 属性）与约束数据 `updateOrder` 混用；`Transform 变换混合约束` 非文档术语；「网格」与 skeletal mesh 同词；「世界变换」两种含义（骨骼世界矩阵 vs 节点世界变换）；底部缺「灯光叠加」；「裁剪」未写模板/Clipping | 统一术语表（§4.3 D-14）；底部改「Sprite / Text / Tilemap / Particles」+「后处理 / 灯光叠加」；见 §4.3 D-14 |
| D-15 | 低 | 顶行/正文 | `ResourceManager ↓ 模块框顶` 无目标节点；`SpineImport → 原生资产 .skelb` 会被读成导入器产出 `.skelb`（实为 P4 可选）；PNG 的 `--copy-textures` 是可选；文档正文 0 处引用该图/Mermaid（grep `mermaid` 0 命中、`架构图` 0 命中） | 箭头直指装载节点；`.skelb` 单独 P4 虚线；若随文发布，在 §5.2 加图注与 Mermaid 源码；见 §4.3、§9 |
| D-16 | 低 | 图标题/§5.1/§9 | 标题只写「依赖 animation」；§5.1:102 的引用方向还含 StoneEngine/Rendering/Resources/SceneAssets/Core，§9:394 的 csproj 列表未列 Core（是否传递引用需 module-catalog 确认）；「存档参与者」未写类名/阶段，`Save.Dependencies` 待评审 | 图注区分「模块目录依赖 animation」与「程序集引用」；Save 节点写 `SkeletonRendererSaveParticipant（P3，待评审）`；见 §8 |

## 4. 关键问题展开（按严重度）

### 4.1 严重（D-01～D-04）

#### D-01 状态↔骨架方向反，且 API 写法冲突【严重】

- **图面**：`Skeleton 实例 → SkeletalAnimationState →（↓）Physics`；caption「写局部姿态」却位于约束行上方。整张图像是 State 消费 Skeleton 的产出，再把结果交给 Physics。
- **文档（【已确认】）**：
  - §5.2:110-118：`SkeletonData → new Skeleton(data) → Skeleton 实例（Bone[]/Slot[]/drawOrder[]/约束列表/形变缓冲）`；`[Update] SkeletalAnimationState.Apply(dt)`，① 写局部姿态 …；`[Render] SkeletonRenderer（可渲染对象）→ SkeletalMeshRenderer.BatchRender`。
  - §7.7:321：`SkeletalAnimationState` API 为 `... Update(dt)` / `Apply(skeleton)` —— 是 **两个** 方法，`Apply` 的形参是 `skeleton`，不是 `dt`。
  - §7.5:303：`Timeline.Apply(Skeleton skeleton, float lastTime, float time, SkeletonEventQueue events, float alpha, MixBlend blend, float direction)`。
  - §7.8:337：组件运行时成员同时持 `Skeleton Skeleton`、`SkeletalAnimationState AnimationState`、`SkeletonAtlas Atlas`（状态机是组件的子对象，不是 Skeleton 的下游）。
  - §7.4:265：约束求解发生在「时间轴写姿态之后」；约束列表属于 Skeleton（§5.2:113、§7.4:265）。
- **分析【推断】**：`State.Apply(skeleton)` 会读取当前姿态（做混合）并写入局部姿态，净数据流是 State → Skeleton；图只画 `Skeleton→State`，把写入方向丢了。若照图实现，在约束求解后 State 才消费 Skeleton，会把 ①写局部姿态 与 ②约束 的先后颠倒，混合与约束互相打架。
- **建议**：
  1. 图中改成两段调用：`SkeletonRenderer.Update(dt) → SkeletalAnimationState.Update(dt)`（推进时间/队列/权重）→ `SkeletalAnimationState.Apply(skeleton)`（写局部姿态）→ `Skeleton` 局部姿态 → 约束。
  2. §5.2:115 的 `SkeletalAnimationState.Apply(dt)` 改成 `SkeletalAnimationState.Update(dt)` + `Apply(skeleton)`；保留「①写局部姿态」描述。
  3. 图注说明 `Apply` 会读当前姿态做 blending 并写回局部姿态；不要画成单向 State 消费。
- **队友确认**：runtime-core 消息确认同一冲突（§5.2:115 vs §7.7:321；并指出 Timeline.Apply 还带 alpha/blend/direction）；risk-decisions 未反对。
- **证据级别**：文档层面【已确认】；实现层【未验证】（无 Skeletal 实现）。

#### D-02 约束顺序被固化、入口错、IkChainSolver 混入【严重】

- **图面**：`Transform → IK → Path → Physics` 横向固定链；caption「按 UpdateOrder 顺序求解：写局部姿态 → 按需重算世界矩阵」；纵向入口 `State ↓ Physics`。
- **文档（【已确认】）**：
  - §5.2:117：「② 按约束 UpdateOrder 依次求解：Transform → IK → Path → Physics（必要时重算世界矩阵）」。
  - §7.4:265：「约束数据带 `updateOrder`；加载时按（`updateOrder`, 数据顺序）稳定排序。每帧在时间轴写姿态之后，按序求解；每个约束后仅对受影响骨骼及其子树按需重算世界矩阵」。
  - §7.4:269：`IkConstraintData` 字段清单（bones/target/mix/bendPositive/compress/stretch/uniform/softness）**没有 `updateOrder`**；§7.4:282 `TransformConstraintData` 有 `updateOrder`；§7.4:287-288 Path、§7.4:290-299 Physics 的字段清单也未列 `updateOrder`。
  - §7.4:278：`IkChainSolver` 是「多骨链（引擎扩展，不写入 `.skel` 标准约束）」，供脚本/触手/尾巴程序化使用；不是 Skeleton 约束列表的成员。
  - §5.2:118：「③ 计算世界变换（父先子后）并累加 `poseVersion`」；§7.1:233 `poseVersion`（脏标记）；§7.6:315「每插槽脏标记 + `poseVersion`」。
- **裁决（risk-decisions 消息）**：§5.2:117 应改为「按 (updateOrder, 数据顺序) 稳定排序」，`Transform→IK→Path→Physics` 明确为「示例数据中常见配置」而非硬编码；tie-break 用 `(updateOrder, 数据顺序)`；`IkChainSolver` 不在约束链。runtime-core 消息也确认两处冲突。
- **分析【推断】**：若按图固定类型顺序，`updateOrder` 形同虚设，导入的 Spine 约束（任意排序）会被错误重排 → 姿态错误；若按 §7.4 但 `IkConstraintData` 等缺 `updateOrder`，则稳定排序的键不完整。两个方向都会在 P2 约束验收时暴露。
- **建议**：
  1. 图：将约束改成 Skeleton 节点内部的 **单一循环/子流程**：「加载期：constraints[] 按 (updateOrder, 数据顺序) 稳定排序；每帧：逐个 apply」；类型（Transform/IK(1–2 骨)/Path/Physics）作为成员标签或图例，**不要**用类型横向箭头。若画示例，加「顺序仅示例，实际由 updateOrder 决定」。
  2. 图：`IkChainSolver` 独立为「P2 脚本工具（FABRIK/CCD，不在 .skel，不参与 updateOrder）」，虚线连脚本调用，不连约束链；IK 行内只写「IK（1–2 骨解析）」。
  3. 文：§5.2:117 按裁决改；§7.4:269/287/290 补 `updateOrder` 字段（或 §7.4:265 明说「所有约束数据统一基类字段」并在各清单列出）；统一 `updateOrder` 大小写（数据字段）与 C# `UpdateOrder`（IUpdatableSettings / 检查器字段）。
  4. 世界矩阵/poseVersion 口径：建议写「每个约束后对受影响骨骼及子树做局部世界矩阵重算；全部约束结束后做最终父先子后世界变换并推进 poseVersion（每帧一次或按变化一次，由 runtime-core 定）」。图/正文必须二选一，不能既「每约束后重算」又「③才计算世界变换」。本报告 Mermaid 把 `WT（最终世界变换/poseVersion）` 放在 CONS 之后，并在 CONS 内注「每个约束后按需重算受影响子树」。
- **证据级别**：文档冲突【已确认】；`updateOrder` 在实现中是否落在基类字段【未验证】。

#### D-03 RenderManager 收集/排序被画到 BatchRender 之后【严重】

- **图面**：`顶点装配 → SkeletalMeshRenderer → GPU 批次段 → 引擎接线 → RenderManager 收集与排序 → 世界层 RT → 后处理 → 窗口`。
- **现有源码（【已确认】）**：
  - `RenderManager.Update(GameTime)` 调 `RefreshRenderDataIfDirty()`（RenderManager.cs:306-311）；`IFixedUpdateDriver.FixedUpdate` 同样（:298-302）。
  - `RefreshRenderDataIfDirty()`：`CollectRenderablesFromScene(currentScene)` → `SortAndBucketRenderables()`（RenderManager.cs:1189-1209）；`SortAndBucketRenderables` 调 `_renderables.Sort(SharedComparer)`（:1223），按 Layer 入桶（:1231-1247），重建 `_bucketList`（:1249-1264）。
  - `Draw` 的层链：`RenderManager.cs:1056 RenderGroup`，Batch 分支 `:1110`，逐项取 `Renderers.Get(renderable)`（:1150），按连续同 renderer 成批（:1146-1180），`currentRenderer.BatchRender(currentBatch, gameTime, renderInfo)`（:1134）。
  - 循环次序：`EngineGame.Update` 的 `Tick(gameTime)`（EngineGame.cs:699）→ `base.Update(gameTime)`（:710）；`Draw` 在 `EngineGame.cs:723`，`RenderFrameBody` → `ManagedRender` → `base.Draw`（:814-817）。
  - 批边界：`currentRenderer` 变化才 `SubmitBatch()`（:1171-1180）；`IStencilRenderable` 的 `StencilMode` 变化也强制切批（:1062-1065、:1153-1164）。
- **文档**：§5.2:120-124 的 `[Render]` 直接从 `SkeletonRenderer → SkeletalMeshRenderer.BatchRender` 开始，没有写 RenderManager 收集/排序；§8.1:350-351 才补「RenderManager 已把连续同渲染器对象组成一个批次调用 BatchRender」。图把 RenderManager 放到 BatchRender/GPU 之后，比 §5.2 更错。
- **影响【推断】**：若按图理解，读者会以为 RenderManager 的排序发生在 GPU 提交之后，且「SkeletonRenderer→BatchRender」无收集入口；实际上收集/排序由 `RenderableComponent` 的 Layer/Order/Visible 变化（`RenderableComponent.cs:25、101-127`）驱动 `RenderManager.Invalidate()`，在 Update 期完成，然后 Draw 期才调用 BatchRender。
- **建议**：按 §9 的 Mermaid 画：`Update 期`（逻辑 + `RenderManager.RefreshRenderDataIfDirty` 收集/排序）→ `Draw 期`（`RenderManager.RenderGroup` 连续同 renderer 成批 → `SkeletalMeshRenderer.BatchRender`，内部顶点装配→段→GPU 提交→返回 RenderInfo）→ `世界层 RT → 后处理/灯光 → present`。§5.2 的 [Render] 行补「（Update 期：RenderManager 收集/排序）」。
- **证据级别**：源码【已确认】；Skeletal 侧实现【未验证】。

#### D-04 纵向主链绕过关键节点（图不连通）【严重】

- **图面【已确认】**：由 §2.3 转录可见，纵向边只有 `State↓Physics`、`Physics↓GPU`、`GPU↓footer`、`footer↓RenderManager`；row B 只有 `Transform` 有出边、row C 只有 `顶点装配` 有出边。所以当沿箭头从 State 走，直接到 Physics → GPU，绕过 Transform/IK/Path、顶点装配、SkeletalMeshRenderer。
- **为什么单列**：即使 D-01（方向）、D-02（顺序）、D-03（RenderManager）都改对，图的边若不重连，仍会把 `Transform/IK/Path` 画成孤悬的类型链。**建议直接替换为 §9 的图**，不要只改标签。
- **证据级别**：图面【已确认】（原图 + 裁剪核对）。

### 4.2 高（D-05～D-10）

#### D-05 Atlas loader / 资源覆盖缺失，Atlas 归属冲突【高】

- **图面**：顶行 `ResourceManager（SkeletonData 加载器）`；`.skatlas` 在资产列表里，但没有 SkeletonAtlas 装载路径，也没有纹理页；图无 `SkeletonAtlas` 节点、无 `AtlasName`。
- **文档（【已确认】）**：
  - §5.2:108：`ResourceManager（SkeletonDataLoader / SkeletonAtlasLoader / Texture2D）`；
  - §6.2:195-197：`.skatlas` 第一行 = 页纹理资源名，由 `ResourceManager.Load<Texture2D>` 装载；区域表解析为 `SkeletonAtlas`（CPU 纯数据，不持 GPU 资源）；
  - §7.8:337：组件有 `SkeletonAtlas Atlas` 成员；§7.8:340：绑定时 `rm.Load<SkeletonData>(assetName)` → 读 `SkeletonData.AtlasName` → `rm.Load<SkeletonAtlas>(atlas)` → 逐页 `rm.Load<Texture2D>(pageResourceName)` → 释放按引用计数；
  - §9:394：`OnResourceManagerInitializing` 注册别名 `SkeletonData` / `SkeletonAtlas` 与两个 loader；§9:399-400：`Skeleton/SkeletonAtlas` 资产种类；
  - **冲突**：§5.2:110 写 `SkeletonData（不可变、多实例共享，含 Atlas 区域表）`；§7.1:232 也写 `SkeletonData ... Atlas 区域表`；而 §6.2:196 与 §7.8:337/340 把区域表放在独立的 `SkeletonAtlas`。
- **队友确认**：risk-decisions 消息：确认建议——`SkeletonData` 只存 `AtlasName`，不存区域表；`SkeletonAtlas` 独立；§5.2:110/§7.1:232 应删改；属团队可修文档不一致，不需用户。
- **建议**：
  1. 图：`ResourceManager（SkeletonDataLoader · SkeletonAtlasLoader · Texture2D）`；`SkeletonData --AtlasName→ SkeletonAtlas --逐页 pageResourceName→ Texture2D`；`SkeletonAtlas → UV 区域 → 顶点装配/段`；`Texture2D → 段`；`SkeletonRenderer` 持 `Atlas` 与页纹理引用（由 ResourceManager 管理引用计数）。
  2. 文：§5.2:110/§7.1:232 改为 `SkeletonData` 持 `AtlasName`；区域表归 `SkeletonAtlas`。
  3. 图/文补 `OnResourceManagerInitializing` 注册别名与 loader 的时机（§9:394；`EngineModuleRegistry.cs:32-35、97-100`）；PNG 页资源由 `.skatlas` 页名指向，`--copy-textures` 仅导入器可选复制（§6.4:209-211）。
- **证据级别**：文档【已确认】；加载时序实现【未验证】。

#### D-06 RenderManager 排序键 / batch 语义（图与 §8.1:351）【高】

- **图面**：底部 `RenderManager 收集与排序 / Layer · Order · 相机 View / Projection`。
- **源码（【已确认】）**：
  - 排序键 `CompareRenderablesForSort`（RenderManager.cs:104-144）：`Layer.Order`（:113）→ `x.Order`（Renderable.Order，:121）→ 若同层且 `YSortEnabled`，`WorldY` 升序（:124-131；`RenderLayer.YSortEnabled` 见 RenderLayer.cs:230）→ `GetMatchRendererType().GetHashCode()`（:133-136）→ 收集前序 `collectOrder`（:142-144，节点树前序，见 :1306-1311）。
  - YSort 参与条件（render-assets 复核补充）：`RefreshWorldYValues` 只对 `ITransform2DRenderable` 登记 `_worldY`，其余项 `_worldY.Remove(r)`（RenderManager.cs:1281-1290）；因此未实现该接口的骨架**不参与** Y 排序（仍按 Layer/Order/渲染器哈希/前序）；启用 Y 排序的层每帧刷新 Y 并重排（:1198-1204）。
  - 分桶：按 `Layer` 入桶（:1231-1247）、按 `Layer.Order` 插入 `_bucketList`（:1249-1264）。
  - 相机矩阵：`IRenderInfo.ViewMatrix/ProjectionMatrix`（IRenderInfo.cs:29-32）；`RenderManager` 在构造层 `RenderInfo` 时传入相机（RenderManager.cs:628），不是排序入参。
  - 批次：同层内连续 `currentRenderer == renderer` 合并（:1166-1180）；`StencilMode` 改变会主动切批（:1153-1164；`ModeOf` 读 `IStencilRenderable.Stencil`，:1062-1065）。
  - 单对象路径（render-assets 复核补充）：`layer.ProcessMode == Single` 时走 `renderer.Render(renderable, ...)` 逐项绘制（RenderManager.cs:1067-1108），**不走 `BatchRender`**；`RenderLayer.RegisterCustom` 创建的自定义层默认 `ProcessMode = Single`（RenderLayer.cs:41、358-363）。
- **文档的过强表述**：§8.1:351「同一图层内全部 `SkeletonRenderer` 实例会进入同一批」——只在不被其它 `Order`/其它 renderer 插入时成立；反例【推断，由排序键直接推导】：同层两个 SkeletonRenderer `Order=0` 与 `Order=10`，排序后中间若有 Sprite `Order=5`，则 SkeletonRenderer 不连续 → 不是一个 batch。§8.2:360「仅合并相邻同键段」与 §8.1:351 的口径需要统一。
- **建议**：
  1. 图底部把相机从「收集与排序」移走；排序键写全：`Layer.Order → Order →（YSortEnabled ? WorldY）→ 渲染器类型哈希 → 收集前序`。
  2. 图/正文注明「同一图层仅连续同 `IRenderer`（且模板模式未变）进入同一 `BatchRender` 调用」；`Order` 可让骨架与 Sprite/Text 交错，这会拆批；仅 `Layer.ProcessMode == Batch` 的层走合批，`RegisterCustom` 默认 `Single` 不走 `BatchRender`（`SkeletalMeshRenderer.Render` 单对象需直接转 `BatchRender`，§8.1:350）。
  3. §8.1:351 修正；补 `YSortEnabled` 对排序的影响（当前引擎已有该功能，文档未提），并明确 `SkeletonRenderer` 是否实现 `ITransform2DRenderable`——不实现则 Y 排序层中骨架不参与 Y 排序（`RefreshWorldYValues`，RenderManager.cs:1281-1290；见 Q11）。
  4. 【已澄清，render-assets 回复】若 Skeletal Clipping 在 `BatchRender` 内自管 `StencilScope`，则**不要**实现 `IStencilRenderable`；否则 RenderManager 外层 scope 会让 `InputTexture` blit 带模板测试/写入。文档应明确「Clipping 完全由 `SkeletalMeshRenderer.BatchRender` 内部管理，不声明 `IStencilRenderable`」。
- **队友**：render-assets 已复核一致并补充 YSort / ProcessMode / StencilScope 细节（§10.2）；runtime-core 未涉及。
- **证据级别**：源码【已确认】；反例属【推断】。

#### D-07 全图零阶段标注 + 阶段归属矛盾【高】

- **图面【已确认】**：全图没有任何 `v1` / `P1`–`P4` 字样。`.skelb` 与 `.skel/.skatlas` 同处「原生资产」，并由 `SpineImport` 箭头连入；`Physics`、`裁剪`、`双色`、`全混合模式`、`[EventCallback]`、`存档参与者` 等 P3 能力全无标签。
- **文内阶段冲突（【已确认】）**：
  - `PathAttachment`：§7.3:259 归 **P3**；但 §7.4:287 `PathSolver`（P2 交付，§13:482）需要 `PathAttachment` 三次曲线段；§13:483 P2 验收含「Path 采样对照参考点」。**risk-decisions 裁决：数据归 P2**（否则 P2 无法独立验收）。
  - `LinkedMesh`：§7.3:259 归 **P3**；§7.6:317 写「LinkedMesh（P2）」；§13 P2 交付（:482）未列 LinkedMesh；**risk-decisions 裁决：定 P3，§7.6:317 的 P2 是笔误**。
  - 约束 mix 时间轴：§7.5:304 写「`Ik` / `Transform` / `Path` / `Physics` 约束 mix 时间轴（P2/P3）」未逐项对齐；按 §13：IK/Transform/Path=P2（:482）、Physics=P3（:487）。
  - `.skelb`：§6.3:199-202 明确 P4 可选；§13:492 P4「`.skelb` 读写与加载器选择」；§6.4:209-222 导入器只产出 `.skel`+`.skatlas`；但 §13:472 P0 已要求资产种类分类含 `.skelb`；图把它放在 v1「原生资产」中。
  - `.skel` 的「v1」：§6.1:133「原生 `.skel`（JSON，格式版本 1）」；§4:65「目标与范围（v1）」= 全阶段总范围；不要把它误读成「只有 P1」。
- **建议**：逐节点加阶段徽标（映射见 §7.1）；`.skelb` 画成 P4 虚线（不接在导入器实线后）；导入器标「P2 最小 → P3 完整」；先按 risk-decisions 裁决改 §7.3:259/§7.6:317/§13:482 并登记风险表。
- **队友**：verification 已通知；runtime-core 已通知（PathAttachment/LinkedMesh）。

#### D-08「引擎接线」footer 混合生命周期与阶段；缺事件链/状态机桥接【高】

- **图面**：`引擎接线：SkeletonRenderer 组件 · SceneSkeletonBinder · 存档参与者 · [EventCallback] 事件`，作为 `GPU 批次段` 的下游、`RenderManager` 的上游。
- **文档（【已确认】）**：
  - `SkeletonRenderer`：P1 交付（§13:477），是 `RenderableComponent<SkeletalMeshRenderer>` 组件（§7.8:332），`[Render]` 的「可渲染对象」（§5.2:120）；组件持 `Skeleton`、`SkeletalAnimationState`、`SkeletonAtlas`（§7.8:337）。
  - `SceneSkeletonBinder`：P1（§13:477），`OnSceneInitialized` 回调（§9:409；EngineModuleRegistry.cs:28-35、92-100；SceneAssetScene.cs:136-140 调用）。
  - 存档：`SkeletonRendererSaveParticipant` P3（§5.1:94、§13:486-487）；只存资源名/皮肤/轨道状态/附件与插槽色覆写，不存 `SkeletonData`/图集/纹理（§11:442）。
  - 事件：事件时间轴 P1（§7.5:304「Event（P1）」）；`SkeletonEventQueue` P1（§13:477）；`SkeletonEventDispatcher` + `[EventCallback]` 端到端 P3（§7.7:327、§13:487）；派发时机「本帧 Update 末尾」（§7.5:307）。另组件有 `EventTriggered` 事件（§7.8:337），与 `[EventCallback]` 路径不要混为一谈。
  - 状态机桥接：`IAnimationClipHost` P3（§7.7:328、§13:487）；`AnimationStateMachineComponent` 优先 `Animator`，否则 `SkeletonRenderer`；`.asm` 不改。
- **问题**：footer 把「P1 每帧主链上的组件」「P1 装载回调」「P3 存档」「P3 反射事件」并列，且没有说明 `SkeletonRenderer` 在 Update/Render 中的位置；`[EventCallback]` 不是 GPU 之后才发生的东西；`IAnimationClipHost` 缺失；`SceneSkeletonBinder` 也不应在渲染链。
- **建议**：按 §9 图：`SkeletonRenderer` 进 Update 主体；`SceneSkeletonBinder` 进 LOAD；`SkeletonRendererSaveParticipant` 进 EXT(P3)；事件链 `SkeletonEventQueue → SkeletonEventDispatcher → ScriptEventMethodReflection → [EventCallback]` 单列；`.asm → IAnimationClipHost → 0 号轨` 虚线 P3。
- **队友**：runtime-core（事件/状态机）、editor-save（存档/Binder）已通知。

#### D-09「世界变换」缺失、顶点装配输入/顺序不完整【高】

- **图面**：③「计算世界变换（父先子后）并累加 poseVersion」只在 caption；图无独立节点；`顶点装配` 写成 `Region / 蒙皮 LBS / Deform`。
- **文档（【已确认】）**：
  - §5.2:118、§5.2:127：③ 世界变换+poseVersion；每帧次序「动画状态求值 → 约束求解 → 世界变换 → 网格顶点 → 渲染提交」；渲染阶段只读姿态（必要时懒算顶点）。
  - §7.6:312-314：非加权网格世界顶点 = 所属骨世界矩阵 ×（绑定顶点 + 形变偏移）；加权 = Σ w·(bindLocal·W)；**形变偏移先加到绑定/骨局部空间，再蒙皮**。
  - §8.2:359：BatchRender 内用节点世界变换（位置/旋转/缩放 × 骨架根 × Flip）把网格顶点变到世界空间；`Segment(page, blend, clip, Shader/Material override)`。
  - §8.1:352-354：读取 `input.ViewMatrix/ProjectionMatrix`；`input.InputTexture != null` 先用 SpriteBatch blit 上游图层（Immediate + finally End）；返回 `RenderInfo` 从 `GetRenderTargets()` 取当前 RT、保留 Camera/ViewMatrix/ProjectionMatrix/FrameIndex，`StrictCameraPropagation` 自检。
  - §7.6:315：每插槽脏标记 + poseVersion，同一帧多处读取只重建一次。
  - 术语区分：Skeleton 的**骨骼世界矩阵**（Update 期，§7.2:238-248）与**节点世界变换**（Render 期，§8.2:359）是两套东西，图中都叫「世界变换」会混。
- **建议**：图补 `WT` 节点（`世界变换（父先子后）→ poseVersion++`，承接 CONS）；`VA` 里边写 `Deform →（非加权）W 或（加权）LBS → × 节点世界变换 × 骨架根 × Flip`；BatchRender 入口标 `IRenderInfo`（InputTexture/View/Projection/OutputTarget/FrameIndex），出口标 `RenderInfo` 返回；注「只读 pose，按 poseVersion 懒重建」。图注用「骨骼世界矩阵」与「节点世界变换」两词区分。
- **证据级别**：文档【已确认】；实现【未验证】。

#### D-10 `IUpdatableDriver` 白名单缺失（前置条件）+ 节点/事件次序【高】

- **文档/图**：§5.2:127「`SkeletonRenderer` 在 `IUpdatableDriver.Update` 里推进运行时」；§7.8:341「`IUpdatableDriver.Update` 推进时间和状态」；图把 SkeletonRenderer 画成普通组件，无前置条件。§9 的接线点清单（:394-407）没有 `UpdateContracts.cs`。
- **源码（【已确认】）**：
  - `IUpdatableDriver` 是 `internal interface`（UpdateContracts.cs:126）；`[assembly: InternalsVisibleTo(...)]` 白名单（UpdateContracts.cs:9-26）含 StoneEngine/Animation/Audio/GUI/Particles/Physics/Rendering/Resources/Runtime/Save/SceneAssets/Script/Tilemap/Triggers/Video/Editor/ConsoleVerify/Scaffold，**没有 `StoneEngine.Skeletal`**。
  - 因此 `StoneEngine.Skeletal` 内写 `void IUpdatableDriver.Update(...)` 会编译失败（CS0122/CS0246 类）；必须先加 `InternalsVisibleTo("StoneEngine.Skeletal")` 或改走 public `IUpdatable`。
  - `Node.Update`（Node.cs:784-858）：先遍历内部驱动面 `IUpdatableDriver`（:822-836），再遍历 public `IUpdatable`/旧 `IUpdateable`（:837-857）；同一组件同时实现只走内部（:840）。所以「本帧 Update 末尾派发事件」（§7.5:307）指的是**组件自己的 Update 内**在逻辑之后派发；不是整个 Node 的末尾（public 组件后跑），图不能画成节点级末尾。
  - 若走 public `IUpdatable`：Node.cs:841-849 会先 `OnEffectiveTimeScale` 再 `Update`，并受 `Enabled` 控制；与 `IUpdatableSettings` 的 `UpdateOrder` 排序（GetUpdateOrderedComponents，:808）配合。§7.8:335 的 `UpdateOrder` 字段可能与此有关，需明确（不是约束 `updateOrder`）。
- **建议**：
  1. §9 接线清单加一行：`src/Engine/StoneEngine.Core/UpdateContracts.cs` 白名单加入 `StoneEngine.Skeletal`（或团队决定改用 public `IUpdatable` 并说明排序/时序影响）。
  2. 图 NOTE-1 标明此前置条件；`SkeletonRenderer` 入口写「逐帧驱动（实现路径待定：IUpdatableDriver 需白名单 / public IUpdatable）」。
  3. 事件队列派发标「本帧组件 Update 末尾（非节点级末尾）」。
- **队友**：runtime-core 已报告此问题，我独立复核确认；已抄送 lead。
- **证据级别**：源码【已确认】；选哪条路【待定】。

### 4.3 中（D-11～D-14）

#### D-11 installer 与 renderer 混淆【中】

- 图面 `SkeletalMeshRenderer` 下写「IRenderer · 幂等安装」。
- 文档：§7.8:342「首次初始化时调用 `SkeletalRendererInstaller.EnsureInstalled(game)` 注册渲染器（双检锁 + 幂等，同 `ParticleRendererInstaller`）」；§2.1:32「由幂等 installer 加入 `RenderManager.Renderers`（同 `GridRendererInstaller` / `ParticleRendererInstaller`）」；§5.2:120「SkeletalMeshRenderer.BatchRender」。
- 既有模式（【已确认】）：`ParticleRendererInstaller.EnsureInstalled(game)` 双检锁，`rm.Renderers.Add(renderer)`（ParticleRegistration.cs:8-10、:21-47）；由 `ParticleSystem` 在组件生命周期内调用（ParticleSystem.cs:182-191）。
- 建议：图拆两件事：INIT（P1，`SkeletonRenderer.Initialize → SkeletalRendererInstaller.EnsureInstalled(game) → RenderManager.Renderers.Add(SkeletalMeshRenderer)` 一次）与 RENDER（`SkeletalMeshRenderer : IRenderer`，`BatchRender` 做整批）。不要把「幂等安装」当作渲染阶段行为。

#### D-12 GPU 批次段描述不完整【中】

- 图面：`GPU 批次段 / 纹理页 × 混合模式 × 裁剪`。
- 文档：§5.2:122「按（纹理页 × 混合模式 × 模板状态）分段，设置 GPU 状态并提交 `DrawUserIndexedPrimitives`」；§8.2:359 Segment 还含 `Shader/Material override`；§8.3:375「必要时按连续同采样器分段」；§8.2:360「仅合并相邻同键段（跨段合并会破坏骨架内部绘制顺序）」；§8.2:361「提交（P1）：每段 `Effects[].CurrentTechnique.Passes[0].Apply()` + `DrawUserIndexedPrimitives`」；§8.2:363 状态还原 `try/finally`；§8.4:379-380 模板不可用一次告警+跳过；§8.2:362 P4 DynamicVertexBuffer/IndexBuffer；§8.2:364 统计字段。
- 建议：段键补 `Sampler` 与 `Shader/Material override`；标「仅相邻同键段」；标 P1/P3/P4 差异（Normal+单色=P1；Additive/Multiply/Screen+双色=P3；Clipping=P3；动态 VB=P4）；补 `try/finally` 状态还原与 `DrawUserIndexedPrimitives`。

#### D-13 缺失节点/覆盖不足【中】

- 缺：`SkeletonAtlas`、`Texture2D` 页、`SkeletonEventQueue`、`SkeletonEventDispatcher`、`ScriptEventMethodReflection`、`IAnimationClipHost`、`SkeletalRendererInstaller`、`IRenderInfo`、`SkeletonViewerPanel`、`SkeletonPool`、`SkeletalDemo/bench`。
- 未表达：`1 份 SkeletonData → N 个 Skeleton`（§7.1:232、§5.2:111）；`new Skeleton(data)`；`SkeletonRenderer` 持 `Atlas`；`poseVersion` 脏标记；P4 `SkeletonPool`；P4 编辑器预览/DebugDraw；P3 Save。
- 补全原则：主链节点必须画全（loader/atlas、RenderManager、BatchRender、IRenderInfo、事件链）；P4 编辑器/池化/bench 用虚线或附注，避免把 P4 当 v1 第一版；见 §9 图。

#### D-14 术语与命名【中】

| 图中/文档写法 | 问题 | 建议 |
|---|---|---|
| `按 UpdateOrder 顺序求解`（图） / `UpdateOrder`（§5.2:117） | 约束数据字段是小写 `updateOrder`（§7.4:265）；`UpdateOrder` 是 `IUpdatableSettings`/组件设置属性（UpdateContracts.cs:50-57）与 §7.8:335 检查器字段；两者同名易混 | 约束写 `updateOrder`（代码用反引号/italics 区分），组件写 `UpdateOrder`；图注分别说明 |
| `Transform 变换混合约束` | 非文档术语；文档叫 `TransformConstraintData` / 变换约束（§7.4:280-283） | 改「Transform 约束」 |
| `IK 解析二骨 / 链式` | 把 1--2 骨约束与 `IkChainSolver`（脚本扩展）混成同一行；后者不写入 `.skel`、不在 updateOrder 链（§7.4:278） | 改「IK（1–2 骨解析）」；`IkChainSolver` 单列 P2 脚本工具 |
| `网格`（底部「与 Sprite / 粒子 / 网格共层叠放」） | 与 skeletal mesh 同词，读者不知指 Tilemap/GridRenderer 还是骨骼网格 | 改「Sprite / Text / Tilemap / Particles」；与骨骼网格区分 |
| `世界变换`（caption） | 两义：Skeleton 骨骼世界矩阵（背景 §7.2）/ 节点世界变换（§8.2:359） | 分别写「骨骼世界矩阵」「节点世界变换 × 骨架根 × Flip」 |
| `纹理页 × 混合模式 × 裁剪` | 漏键（Sampler/Shader override）、漏「仅相邻」 | 见 D-12 |
| 底部「后处理 → 窗口」 | §5.2:124 为「后处理 / 灯光叠加 → present」；图漏灯光叠加 | 补「后处理 / 灯光叠加 → present」；并注 v1 不参与 `Light2DRenderer` 逐像素采样（§8.5:384） |
| `存档参与者` / `[EventCallback] 事件` | 未写 `SkeletonRendererSaveParticipant`、未标 P3、未区分 `EventTriggered` 组件事件 | 写全名与阶段；事件链单列（见 D-08） |
| `裁剪` | 文档是 `ClippingAttachment` / 模板裁剪（§8.4），且模板不可用会降级告警 | 写「Clip/模板裁剪（P3）」并注降级 |

### 4.4 低（D-15～D-16）

- **D-15**：`ResourceManager` 的下箭头命中模块外框顶边（没有落点），`SpineImport → 原生资产` 的写法把 `.skelb` 当成导入器产物；`--copy-textures` 是可选项；文档正文 0 处 `mermaid`/`架构图`（`tools.grep` 在 `docs` 搜索 `mermaid` = 0；`25` 中无「架构图」），图与文目前没有任何绑定，易漂移。建议把 §9 的 Mermaid 放回 §5.2 并加图题「逻辑更新时序（非类依赖图）」。
- **D-16**：标题「L2 可选模块（依赖 animation）」是模块目录依赖（§5.1:102 第 1 句、§9:392）；§5.1:102 的依赖方向又列 `StoneEngine / Rendering / Resources / SceneAssets / Animation / Core`，而 §9:394 csproj refs 列 `StoneEngine、Rendering、Resources、SceneAssets、Animation`（无 Core，可能经 StoneEngine 传递）——请 module-catalog 核对后统一；图的 Save 节点未写 `Save.Dependencies` 待评审（risk-decisions：推荐加入，需用户拍板）。

## 5. 逐节点核对表

判定说明：✅ 基本正确（可有措辞/阶段补充）；⚠ 部分正确但位置/阶段/术语需改；❌ 错误或缺失；— 见对应 ID。

| 图中节点（原文） | 判定 | 核对结论与 file:line | ID |
|---|---|---|---|
| `Spine 4.x 导出`（JSON + atlas + PNG） | ✅ | 外部离线输入；§6.4:206-224；不是 v1 运行时资产 | D-07 |
| `SpineImport`（Y 翻转 · 版本校验 · 报告） | ⚠ | 基本正确（还含旋转取反、4.0–4.3 字段子集、转换报告 §6.4:214-224）；未标 P2 最小 / P3 完整（§5.1:97、§13:482/487） | D-07 |
| `原生资产`（.skel · .skatlas · .skelb） | ❌ | `.skelb` 是 P4 可选、加载器先看魔数（§6.3:199-202）；导入器只出 `.skel`+`.skatlas`（§6.4:209-222）；`.skel` 是 JSON v1、`.skatlas` Spine 兼容文本（§6.1:133、§6.2:179-197）；三类对象阶段不同 | D-07/D-15 |
| `ResourceManager`（SkeletonData 加载器） | ❌ | 缺 `SkeletonAtlasLoader` 与 `Texture2D`（§5.2:108、§7.8:340、§9:394）；别名注册未体现；箭头落框顶无目标 | D-05/D-15 |
| `SkeletonData`（共享不可变数据） | ⚠ | 共享 1 份→N 实例正确（§5.2:111、§7.1:232）；但 §5.2:110/§7.1:232「含 Atlas 区域表」与独立 `SkeletonAtlas` 冲突（§6.2:196、§7.8:337/340）；图未画 `new Skeleton(data)` 与 Atlas 关系 | D-05 |
| `Skeleton 实例`（姿态与约束求解） | ⚠ | 是每实体姿态缓冲 + `constraints[]`（§5.2:113、§7.4:265）；但图把 State 画在它下游、约束画成另一排；`Skeleton` 与约束行语义重复，所有权不清 | D-01/D-02 |
| `SkeletalAnimationState`（多轨混合与事件） | ❌ | 方向/API 错（D-01）；P1 单轨/P2 多轨未标；事件经 `SkeletonEventQueue`（P1）/`SkeletonEventDispatcher`（P3），State 不直接派发（§7.5:307、§7.7:327）；P3 可被 `.asm` 经 `IAnimationClipHost` 驱动（§7.7:328） | D-01/D-07/D-08 |
| `Transform`（变换混合约束） | ⚠ | 术语应为 `Transform` 约束（§7.4:280-283）；在 `(updateOrder, 数据顺序)` 排序中不是固定第一，且图无入边 | D-02/D-14 |
| `IK`（解析二骨 / 链式） | ❌ | 1–2 骨解析属约束（§7.4:269）；`IkChainSolver` 是 P2 脚本扩展、不写入 `.skel`、不在约束链（§7.4:278）；图把两者并列 | D-02/D-14 |
| `Path`（Bezier 弧长采样） | ⚠ | `PathSolver` 三次曲线+弧长表 P2（§7.4:287-288、§13:482）；但 `PathAttachment` 数据 §7.3:259 写 P3 → risk-decisions 裁决归 P2；不是固定第三 | D-02/D-07 |
| `Physics`（固定子步弹簧 / 惯性） | ⚠ | 内容基本正确（h=1/120、≤4 子步、每实例 `PhysicsState`，§7.4:290-299）；P3（§13:485-487）未标；不是 Path 的固定后继 | D-02/D-07 |
| `顶点装配`（Region / 蒙皮 LBS / Deform） | ❌ | 应在 `BatchRender` 内（§5.2:120-122、§8.2:358-361）；Deform 先于 LBS（§7.6:312-314），图列序易读反；缺节点世界变换×根×Flip、poseVersion、只读、View/Projection；图无入边 | D-03/D-09 |
| `SkeletalMeshRenderer`（IRenderer · 幂等安装） | ❌ | `IRenderer` 正确；`EnsureInstalled` 属于 `SkeletalRendererInstaller`，由 SkeletonRenderer.Initialize 调（§7.8:342），不是渲染阶段；顶点装配/分段/提交都在它的 `BatchRender` 内部；图把它当独立阶段 | D-03/D-11 |
| `GPU 批次段`（纹理页 × 混合模式 × 裁剪） | ⚠ | 段键漏 Sampler、Shader/Material override（§8.2:359、§8.3:375）；漏「仅相邻合并」（§8.2:360）与 `DrawUserIndexedPrimitives`；P1/P3/P4 阶段未标 | D-12/D-07 |
| `引擎接线`（SkeletonRenderer 组件 · SceneSkeletonBinder · 存档参与者 · [EventCallback] 事件） | ❌ | 4 项生命周期/阶段不同（P1/P1/P3/P3）；不该是 GPU 下游；缺事件链、`IAnimationClipHost`；`SkeletonRenderer` 是 Update/Render 主体 | D-08 |
| `RenderManager 收集与排序`（Layer · Order · 相机 View / Projection） | ❌ | 位置错：应在 BatchRender 之前；排序键漏 YSort/渲染器哈希/收集前序（RenderManager.cs:113-144）；相机不是排序键（IRenderInfo.cs:29-32） | D-03/D-06 |
| `世界层 RT → 后处理 → 窗口`（与 Sprite / 粒子 / 网格共层叠放） | ⚠ | 方向正确；§5.2:124 还有「灯光叠加」；「网格」歧义；v1 不参与 `Light2DRenderer` 逐像素采样（§8.5:384） | D-14 |

## 6. 逐箭头核对表

| # | 图中箭头 | 判定 | 核对结论与 file:line |
|---|---|---|---|
| 1 | `Spine 4.x 导出 → SpineImport → 原生资产 → ResourceManager` | ⚠ | 导入链基本正确，但 `.skelb` 不是导入器产物（P4，§6.3:199-202、§6.4:209-222）；ResourceManager 端缺 AtlasLoader/Texture2D（§5.2:108） |
| 2 | `ResourceManager ↓ 模块框顶` | ❌ | 未指向节点；正确是 `ResourceManager → Load(SkeletonData) → SkeletonData → Load(SkeletonAtlas) → 逐页 Load(Texture2D)`（§7.8:340） |
| 3 | `SkeletonData → Skeleton 实例` | ✅（缺标注） | 正确方向；应标 `new Skeleton(data)`，且 1 份 SkeletonData 可生成 N 实例（§5.2:111、§7.1:232） |
| 4 | `Skeleton 实例 → SkeletalAnimationState` | ❌ 反向 | 主写入方向是 `State.Apply(skeleton)` 写 Skeleton 局部姿态（§5.2:115-118、§7.7:321、§7.5:303）；图漏回边 |
| 5 | `SkeletalAnimationState ↓ Physics` | ❌ | State 不直接调 Physics；约束在 Skeleton 的 `constraints[]` 中按排序逐个执行（§7.4:265），且入口应是 Transform/IK/Path/Physics 的已排序列表 |
| 6 | `Transform → IK → Path → Physics` | ❌ 固定序 | 与 §7.4:265 冲突；risk-decisions 裁决 `(updateOrder, 数据顺序)` 稳定排序、类型序仅示例；`IkChainSolver` 不在链（§7.4:278） |
| 7 | `Physics ↓ GPU 批次段` | ❌ | 缺 ④ 顶点装配、`SkeletalMeshRenderer.BatchRender`、RenderManager 收集/排序；不能从约束直接到 GPU |
| 8 | `顶点装配 → SkeletalMeshRenderer → GPU 批次段` | ❌ 顺序/归属误 | 顶点装配、分段、提交都在 `BatchRender` 内（§5.2:120-122、§8.2:358-364）；SkeletalMeshRenderer 是批处理入口不是中间阶段 |
| 9 | `GPU 批次段 ↓ 引擎接线` | ❌ | Footer 不是管线下游；SkeletonRenderer 在 Update/Render 主链；Save/Comment 是 P3 旁路（§11:442、§7.7:327、§13:487） |
| 10 | `引擎接线 ↓ RenderManager 收集与排序` | ❌ | 收集/排序由 RenderableComponent 的 Layer/Order/Visible + Invalidate 驱动（RenderableComponent.cs:25、101-127），在 Update/FixedUpdate 的 RefreshRenderDataIfDirty 完成（RenderManager.cs:298-311、1189-1209），不可能在 BatchRender/GPU 之后 |
| 11 | `RenderManager 收集与排序 → 世界层 RT → 后处理 → 窗口` | ⚠ | 漏 `RenderManager →（Draw）BatchRender → 世界层 RT`；相机不是排序输入而是 `IRenderInfo`（IRenderInfo.cs:29-32）；RT 是层链 ping-pong（`RenderManager.cs:592+`） |
| 12 | 图中完全没有的边（见下） | 缺失 | 修正图已补：`SkeletonAtlas → UV`、`Texture2D → 段`、`WT（世界变换/poseVersion）→ 顶点装配`、`节点世界变换 → 顶点装配`、`RenderManager → BatchRender`、`IRenderInfo → BatchRender`、`SkeletonRenderer → RenderManager（IRenderable）`、`SkeletonEventQueue → Dispatcher → [EventCallback]`、`.asm → IAnimationClipHost → State`、`SkeletonRenderer.Initialize → SkeletalRendererInstaller → Renderers.Add` |

## 7. 阶段标注（按 §13）与文内冲突

### 7.1 建议的阶段标签（逐能力）

| 图节点/能力 | 阶段 | 依据 |
|---|---|---|
| 模块工程/catalog 条目/别名与 loader 空实现/SkeletonRenderer 空组件/资产种类/ConsoleVerify SKEL00/verify-save | **P0** | §13:470-473 |
| `.skel` JSON + `.skatlas` 读取；`SkeletonData`/`Skeleton`/`Bone`/`Slot`/`RegionAttachment`；`Affine2D`/继承/分解；单轨 `SkeletalAnimationState`（play/loop/once/时间累积/事件队列）；骨骼+插槽基础时间轴；linear/stepped/Bezier；事件时间轴（Queue 入队）；`SkeletonRenderer` 绑定/播放；`SkeletalMeshRenderer`（DrawUserIndexedPrimitives + skeletal.fx 单色 tint + 纹理页分段 + 图层/相机/InputTexture blit/RT 返回/状态还原）；`SceneSkeletonBinder`；`SkeletalRendererInstaller` | **P1** | §13:475-478 |
| `MeshAttachment`（非加权/加权/形变）+ `MeshDeformer`；`PointAttachment`/`BoundingBoxAttachment`；Skin；IK（1/2 骨 + stretch/compress/uniform/softness/mix）、Transform、Path 求解器；`IkChainSolver`；Transform/Ik/Path 约束时间轴与 `updateOrder`；DrawOrder/Deform/完整插槽时间轴；多轨 State（交叉淡化/队列/混合模式/阈值/事件跨循环）；最小版 SpineImport（region/mesh/约束/基础时间轴）+ 黄金夹具 | **P2** | §13:480-483 |
| `PhysicsConstraint` + 物理时间轴；Clipping + StencilScope；skeletal.fx 全混合模式 + 双色染色；IAnimationClipHost + .asm 状态机；SkeletonEventDispatcher + [EventCallback] 端到端；存档参与者 + 读档恢复；SpineImport 完整附件/曲线 + 报告；编辑器导入菜单；MBV 模块构建/裁剪回归；SKEL_ALL_PASS | **P3** | §13:485-488 |
| SkeletonViewerPanel + AssetEditorRegistry 路由 + 自检；DebugDraw（层级/IK 目标/网格线框）；检查器分组完善；`.skelb` 读写与加载器选择；DynamicVertexBuffer/IndexBuffer 复用；SkeletalDemo + 300 骨架压力；--bench；文档/CHANGELOG/README | **P4** | §13:490-493 |
| `SkeletonPool` 池化 | **P4** | §7.1:234（P4 池化） |
| `SkeletonData.AtlasName`/`SkeletonAtlas`/`Texture2D` 页 | **P1**（数据装载） | §7.8:340；§13:477 SkeletonData 读 `.skel`；`.skatlas` 属 §6.2 |
| `.skelb` 二进制读写 | **P4 可选**（P0 仅登记资产扩展名） | §6.3:199-202；§13:472 vs :492 |

### 7.2 文内阶段矛盾（recommendation / 已裁决）

| 项 | 现文 | 冲突/裁决 | 建议改法 |
|---|---|---|---|
| `PathAttachment` | §7.3:259 归 P3 | §7.4:287 `PathSolver` 需要它；§13:482 P2 交付 Path 求解器；§13:483 P2 验收 Path 采样 → **risk-decisions 裁决：数据归 P2** | §7.3:259 改 P2（PathAttachment 数据）；Path 约束 P2；`PathAttachment` 完整编辑器可视化仍 P5（§13:495-497） |
| `LinkedMesh` | §7.3:259 P3 vs §7.6:317 P2 | §13 P2 交付未列；**risk-decisions 裁决：P3，§7.6:317 的 P2 是笔误** | §7.6:317 改 P3；必要时 §13 P2 注「不含 LinkedMesh」 |
| 约束 mix 时间轴 | §7.5:304 「Ik / Transform / Path / Physics 约束 mix 时间轴（P2/P3）」 | 未逐项对齐 §13 | 改为「Ik/Transform/Path 时间轴 P2；Physics 时间轴 P3」 |
| 事件/回调 | §7.5:307 事件队列；§7.7:327 Dispatcher；§13:477 P1 事件队列 vs §13:487 P3 `[EventCallback]` 端到端 | 非矛盾，但阶段要写清 | P1：事件时间轴+队列；P3：Dispatcher+[EventCallback] 端到端 |
| `.skelb` | §6.3:199-202 P4 可选；§13:492 P4 读写；§13:472 P0 资产种类分类已含 `.skelb` | P0 仅登记扩展名，不要读成 P0 实现读取 | 文档注「P0 只登记扩展名/分类；P4 才读写/加载器选择」 |
| `.skel` v1 | §6.1:133 JSON v1；§4:65「目标与范围（v1）」 | 不是「P1 专属」；v1 = P1–P4 总范围 | 图注/正文用「v1（P1 起可加载）」避免歧义 |

## 8. 待人工决策 / 待拍板事项

| # | 决策 | 现状/影响 | 建议 | 状态 |
|---|---|---|---|---|
| Q1 | **Save.Dependencies 是否加入 `skeletal`** | §11:443 推荐「先按现有闭包模式做」；§14:513 要求评审确认。risk-decisions：现有架构下 `Save.csproj` 静态引用并调用各模块 `*SaveRegistration`（Save.csproj:18-23、SaveSystemInitializer.cs:47-52），`Save.Dependencies` 就是其静态闭包（EngineModuleCatalog.cs:91-95）；若保留静态登记而不加依赖 → save-only 构建删 Skeletal.dll 后 JIT 缺 DLL；保留 DLL 则会 ModuleInitializer 绕过隔离。**需用户拍板 D2**：推荐加入（闭包 6→7），并说明「依赖自动启用不算严格 opt-in」 | 推荐加入；图中 Save 节点标「P3，待评审」；不与每帧主链混 | 需用户 |
| Q2 | **Atlas 区域表归属** | §5.2:110/§7.1:232 说 SkeletonData 含区域表；§6.2:196/§7.8:337/340 独立 SkeletonAtlas。risk-decisions 已确认建议：SkeletonData 只存 `AtlasName`；区域表归 SkeletonAtlas；改 :110/:232 | 按建议改文；本报告图按此画 | 已裁决（团队可修） |
| Q3 | **约束排序与 tie-break** | §5.2:117 固定类型序 vs §7.4:265 `(updateOrder, 数据顺序)`；risk-decisions 裁决按后者，`Transform→IK→Path→Physics` 仅示例；`IkChainSolver` 不在链；需给全部约束数据补 `updateOrder` 字段说明 | 按裁决改 §5.2:117、§7.4:269/287/290；图不再画固定类型链 | 已裁决（团队可修） |
| Q4 | **PathAttachment / LinkedMesh 阶段** | 见 §7.2；risk-decisions 裁决 PathAttachment→P2，LinkedMesh→P3；登记风险「P2 交付/验收不一致会导致 P2 无法独立验收」 | 改 §7.3:259、§7.6:317；风险表加行 | 已裁决（团队可修） |
| Q5 | **`IUpdatableDriver` 实现路径** | `UpdateContracts.cs` 白名单无 StoneEngine.Skeletal；两条路：加 `InternalsVisibleTo("StoneEngine.Skeletal")`（改 Core，§9 清单需加行）或改走 public `IUpdatable`（时序/排序语义不同，Node.cs:815-857） | 推荐加白名单（与其它 L2 模块一致，保持内部驱动面先跑）；若不想改 Core，必须明确用 public `IUpdatable` 并评估其排在内部驱动之后的后果 | 需 runtime-core/lead 定 |
| Q6 | **poseVersion 递增口径** | §5.2:118「累加」/§7.4:265「每约束后重算」/§7.6:315「每插槽脏标记 + poseVersion」；未说每帧一次还是每次变化一次 | 建议「每帧最终世界变换后递增一次；约束期间的子树重算不递增（或明确每次都递增，渲染只比较是否过期）」；由 runtime-core 落地时测试锁定 | 待 runtime-core |
| Q7 | **Skeletal Clipping 走哪一层模板分段** | §8.2:363 说裁剪段走 `StencilScope`（renderer 内）；RenderManager 另有 `IStencilRenderable.Stencil` 切批（RenderManager.cs:1062-1065、1153-1164）。**render-assets 回复：若 BatchRender 内自管 `StencilScope`，则不要实现 `IStencilRenderable`**（否则 RenderManager 外层 scope 会让 InputTexture blit 带模板测试/写入） | 按 render-assets 建议：不实现 `IStencilRenderable`，文档写明 Clipping 由 BatchRender 内部管理；RenderManager 只负责层/批 | 已建议（待文档写入） |
| Q8 | **`SkeletonData` 与 SkeletonAtlas 类型边界在公共 API** | 区域表归属（Q2）决定 `SkeletonRenderer.Atlas`、`SkeletonData.AtlasName`、`SkeletonAtlas` 数据所有；`SkeletonData` 是否缓存区域表引用 | 按 Q2 建议：SkeletonData 只 `AtlasName`；`SkeletonRenderer` 持 `Atlas` | 跟随 Q2 |
| Q9 | **是否把修正图嵌入正文** | 当前正文无图、无 Mermaid（docs 搜索 `mermaid` = 0；文内无「架构图」） | 把 §9 图放回 §5.2（或 §5.1 后），图题注明「逻辑更新/渲染时序，不是类依赖图」；并删/同步旧 ASCII 图 | 待 lead |
| Q10 | **Save 参与者是否存物理偏移** | §11:442「物理约束偏移默认重置（可选保存）」 | 如果留选项，图/文要写清；不影响主链 | 待定（低） |
| Q11 | **`SkeletonRenderer` 是否实现 `ITransform2DRenderable`** | `RefreshWorldYValues` 只登记 `ITransform2DRenderable`（RenderManager.cs:1281-1290）。不实现 → `YSortEnabled` 层中骨架不参与 Y 排序（只按 Layer/Order/哈希/前序）；实现 → 需提供 `WorldPosition`，且 Y 排序层每帧刷新 Y 并重排（:1198-1204）。另 `RegisterCustom` 层默认 `Single` 不走 BatchRender（RenderLayer.cs:41、358-363） | 建议先实现 `ITransform2DRenderable`（行为可预期）；或在 §8.1 明注「YSort 层中骨架不参与 Y 排序」；并在 §8.1 说明自定义层默认 Single 与 Batch 层差异 | 待 render-assets/lead |

## 9. 修正版 Mermaid（可直接放回 §5.2 / 报告）

**图注建议**：「图 5-1 StoneEngine.Skeletal 逻辑更新/渲染时序（v1；P1–P4）。本图为**逻辑更新时序图**，不是类依赖图；实线=数据/调用方向，虚线=可选/非主链/扩展；阶段标签见各节点与图例。」

```mermaid
flowchart TB
  %% 25-skeletal-animation.md §5.2 修正图：逻辑更新/渲染时序（不是类依赖图，也不代表全部程序集引用）
  %% 阶段：v1 = §4 总范围（含 P1–P4）；P1 内核+Region 闭环；P2 网格/约束/皮肤/多轨；P3 物理/裁剪/全混合/状态机桥接/存档/完整导入；P4 编辑器/.skelb/性能
  %% 实线 = 数据/调用方向；虚线 = 可选、非主链或扩展

  subgraph OFF["离线管线：tools/StoneEngine.SpineImport（P2 最小版 → P3 完整版）"]
    direction LR
    SP["Spine 4.x 导出<br/>JSON + .atlas + PNG"] -->|"Y 翻转、旋转取反、版本闸门、转换报告"| IMP["StoneEngine.SpineImport"]
    IMP --> ASSET["原生资产 v1（P1 起可加载）<br/>.skel（JSON，format=stone-skeleton v1）<br/>.skatlas（Spine 兼容文本）+ PNG（可选 --copy-textures）"]
  end

  subgraph LOAD["装载期（P0 注册 → P1 首次绑定；按资源名，幂等）"]
    direction TB
    BOOT["SkeletonEngineModule.OnResourceManagerInitializing<br/>ManifestParser.RegisterAlias(SkeletonData / SkeletonAtlas)<br/>RegisterLoader(SkeletonData) + RegisterLoader(SkeletonAtlas)"] -->|"登记别名与加载器"| RM["ResourceManager<br/>SkeletonDataLoader · SkeletonAtlasLoader · Texture2D"]
    RM -->|"Load(SkeletonData)"| SD["SkeletonData（不可变；同角色 100 实例共享 1 份）<br/>bones / slots / skins / attachments / constraints<br/>timelines / events 默认值 / AtlasName"]
    SD -->|"AtlasName → Load(SkeletonAtlas)"| SA["SkeletonAtlas（CPU 纯数据，不持 GPU）<br/>Atlas 区域表（rotate/xy/size/orig/offset/index）"]
    SA -->|"逐页 pageResourceName → Load(Texture2D)，引用计数"| TEX["Texture2D 页（GPU）"]
    BIND["SceneSkeletonBinder.Bind(rm)（P1，幂等兜底）<br/>SkeletonRenderer.Initialize 亦尝试自绑<br/>入口：EngineModuleRegistry.OnSceneInitialized"]
  end

  subgraph UPDATE["每帧 Update 期（逻辑；唯一允许改姿态的阶段）"]
    direction TB
    SR["SkeletonRenderer（P1）<br/>RenderableComponent，匹配 SkeletalMeshRenderer<br/>每组件持有 Skeleton + SkeletalAnimationState + SkeletonAtlas<br/>逐帧入口 Update(dt)（IUpdatableDriver 可见性见 NOTE-1）"]
    SAT["SkeletalAnimationState（每组件 1 份）<br/>P1 单轨 → P2 多轨、交叉淡化、阈值、事件跨循环<br/>P3 可由 .asm 状态机经 IAnimationClipHost 驱动 0 号轨"]
    SK["Skeleton 实例（每实体 1 份；P4 SkeletonPool 复用）<br/>Bone[] / Slot[] / drawOrder[] / constraints[] / 形变缓冲<br/>poseVersion 脏标记"]
    CONS["约束求解（Skeleton 的 constraints[] 实例，加载期已排序）<br/>排序键 = (updateOrder, 数据顺序) 稳定排序，每帧逐个执行<br/>类型 Transform / IK(1–2 骨) / Path / Physics(P3) 由数据决定<br/>不是固定 Transform→IK→Path→Physics 的顺序<br/>每个约束后按需重算受影响骨骼及其子树世界矩阵"]
    WT["Skeleton 当前帧最终姿态<br/>世界变换（父先子后）→ poseVersion++<br/>按插槽脏标记 + poseVersion 懒重建顶点"]
    EQ["SkeletonEventQueue（P1；本帧组件 Update 末尾派发，非节点级末尾）"]
    DISP["SkeletonEventDispatcher + ScriptEventMethodReflection（P3）<br/>[EventCallback] 0/1 参（AnimationEvent / int / float / string / Node）"]
    ICH["IAnimationClipHost（P3，Animation 侧）<br/>AnimationStateMachineComponent：优先 Animator，否则 SkeletonRenderer"]
    CHAIN["IkChainSolver（P2，脚本/程序化工具；FABRIK / CCD）<br/>引擎扩展：不写入 .skel，不在 updateOrder 约束链"]
    SR -->|"Update(dt)：推进轨道时间/队列/混合权重"| SAT
    SAT -->|"Apply(skeleton)：按 mixBlend 写局部姿态<br/>Setup/First/Replace/Add；骨骼/插槽/约束 mix/形变/drawOrder<br/>（注意：不是 Apply(dt)）"| SK
    SK --> CONS
    CONS --> WT
    SAT -->|"触发事件入队"| EQ
    EQ --> DISP
    ICH -.->|"映射 0 号轨：Play / CrossFade / 速率"| SAT
    CHAIN -.->|"脚本显式调用"| SK
  end

  subgraph DRAW["每帧 Draw 期（只读姿态；不推进时间/约束）"]
    direction TB
    RMGR["RenderManager 收集与排序（Update/FixedUpdate 期 RefreshRenderDataIfDirty）<br/>收集 SkeletonRenderer（IRenderable）→ 按层分桶<br/>排序：Layer.Order → Order →（YSortEnabled 且实现 ITransform2DRenderable 时 WorldY）→ GetMatchRendererType 哈希 → 节点树收集前序<br/>配置/可见性变化 → Invalidate 重收集"]
    BATCH["SkeletalMeshRenderer.BatchRender(batch, gameTime, renderInfo)（P1；IRenderer）<br/>顶点装配、分段、提交都在此函数内；GPU 状态 set/restore 包 try/finally"]
    VA["顶点装配（BatchRender 内；只读 pose，按 poseVersion 懒重建）<br/>Region 四边形（P1）／Mesh：Deform → LBS 加权（P2）<br/>再乘 节点世界变换 × 骨架根 × Flip；按 drawOrder 输出"]
    SEG["段键：纹理页 × BlendMode × Clip/模板 × Sampler × Shader/Material 覆盖<br/>仅合并相邻同键段（跨段合并会破坏骨架内部绘制顺序）"]
    GPU["GPU 提交：每段 Pass.Apply + DrawUserIndexedPrimitives（P1）<br/>Normal+单色 tint：P1；Additive/Multiply/Screen+双色：P3<br/>Clipping：P3（无模板 → 一次告警 + 跳过）；P4：DynamicVertexBuffer/IndexBuffer 高水位复用"]
    INFO["IRenderInfo（RenderManager 层链提供）<br/>InputTexture · ViewMatrix / ProjectionMatrix · OutputTarget · FrameIndex"]
    RT["世界层 RT（层链 ping-pong）→ 后处理 / 灯光叠加 → present<br/>同层与 Sprite / Text / Tilemap / Particles 按 Layer.Order、Order 交错叠放<br/>v1 不参与 Light2DRenderer 逐像素采样"]
    RMGR -->|"Layer 批处理（ProcessMode == Batch）：连续同 IRenderer（且模板模式未变）→ 调 BatchRender；Single 层走 Render 单对象"| BATCH
    BATCH --> VA
    VA --> SEG
    SEG --> GPU
    GPU --> RT
    BATCH -.->|"InputTexture 非空：先 SpriteBatch Immediate blit 上游图层（finally End）"| RT
    INFO -.-> BATCH
  end

  subgraph EXT["引擎接线（跨阶段，不是每帧主链的下游）"]
    direction TB
    INIT["SkeletonRenderer.Initialize（P1）<br/>调用 SkeletalRendererInstaller.EnsureInstalled(game)（双检锁 + 幂等）"]
    SAVE["SkeletonRendererSaveParticipant（P3，Save 模块）<br/>只存 SkeletonAsset 资源名/SkinName/轨道状态/附件与插槽色覆写<br/>不存 SkeletonData/图集/纹理；Save.Dependencies 闭包待评审（推荐加入）"]
    VIEW["SkeletonViewerPanel + DebugDraw（P4）<br/>编辑器预览 / 只读调试叠加"]
  end

  %% —— 跨子图关系（每帧硬约束：① 求值 ② 约束 ③ 世界变换 → ④ 顶点装配 ⑤ 提交；先 Update 后 Draw）——
  ASSET -->|"按资源名装载"| RM
  BIN["P4 可选：.skelb 二进制（魔数 STSK；加载器先看魔数，文件名仍可 .skel）"] -.->|"P4 读写/加载器选择"| RM
  SD -->|"new Skeleton(data)（每实体 1 份；100 实例共享 1 份 SkeletonData）"| SK
  INIT -->|"RenderManager.Renderers.Add(SkeletalMeshRenderer)，仅一次"| RMGR
  INIT -->|"尝试自绑（P1）"| BIND
  BIND -->|"Load(SkeletonData / SkeletonAtlas / Texture2D)"| RM
  SR -.->|"IRenderable；GetMatchRendererType() == typeof(SkeletalMeshRenderer)"| RMGR
  WT -->|"只读当前姿态（poseVersion）"| VA
  SA -.->|"Atlas 区域表 → UV"| VA
  TEX -.->|"页纹理"| SEG
  SAVE -.->|"P3 存档/读档；不进每帧主链"| SR
  VIEW -.->|"只读姿态 / 调试"| WT

  NOTE["每帧次序硬约束（§5.2:127）：① 动画状态求值 → ② 约束求解 → ③ 世界变换 → ④ 网格顶点 → ⑤ 渲染提交<br/>①②③ 在 Update 期；④⑤ 在 Draw 期的 BatchRender 内；渲染阶段只读姿态，仅按 poseVersion 懒重建顶点"]
  NOTE1["前置条件（§5.2:127、§7.8:341、§9）：IUpdatableDriver 为 internal，UpdateContracts.cs:9-26 的 InternalsVisibleTo 白名单暂无 StoneEngine.Skeletal<br/>实现前需加入白名单，或改用 public IUpdatable；Node.Update 先跑内部驱动再跑 public（Node.cs:815-857）<br/>因此事件派发是「本帧组件 Update 末尾」（§7.5:307），不能画成节点级末尾<br/>另：SkeletonRenderer 是否实现 ITransform2DRenderable 决定其能否参与 YSort 层；RegisterCustom 层默认 Single 不走 BatchRender；Clipping 在 BatchRender 内自管 StencilScope 时不要实现 IStencilRenderable"]
  DEC["待拍板（本图按已给建议画；详见报告 §8）<br/>Q1 Save.Dependencies 加 skeletal：需用户拍板（推荐加入）<br/>Q2 SkeletonData 只存 AtlasName，区域表归 SkeletonAtlas（risk-decisions 已确认建议；改 §5.2:110、§7.1:232）<br/>Q3 约束按 (updateOrder, 数据顺序) 排序；类型顺序仅示例（risk-decisions 确认）<br/>Q4 PathAttachment 数据归 P2；LinkedMesh 定 P3（risk-decisions 确认）"]
```

**图的使用说明**

- 本图是 **逻辑更新/渲染时序**，不是类依赖图：框内列出调用/数据方向；不表示所有程序集引用（程序集引用见 §5.1:102、§9:394）。
- 阶段：`v1` = §4 总范围（覆盖 P1–P4）；单节点上的 `P1/P2/P3/P4` 指该能力最早进入的阶段；P0 是模块地基（图未单列，见 §7.1）。
- `NOTE`/`NOTE1`/`DEC` 是图注节点，不属于运行时对象；若要端到端渲染到其它 Mermaid 渲染器，`<br/>` 和引号标签在现代 Mermaid（v10/v11）可用。
- 本报告未运行 `mmdc`（环境无 Mermaid CLI；`Get-Command mmdc` 无结果，仅有 node.exe），**Mermaid 实际渲染未验证**；语法按 Mermaid flowchart 规则手检（引号、子图、跨子图边）。如目标 Markdown 渲染器较旧，可按需把引号标签/`<br/>` 降级为纯文本。
- 写入后如确认 Q2/Q4 等决策不同，应同步改图：若 SkeletonData 内嵌区域表，删 `SA` 节点并把区域表并入 `SD`；若 PathAttachment 阶段另有裁决，改 `DEC`。

## 10. 跨领域沟通与队友反馈

### 10.1 已发出（send_message，均抄送 lead）

| 对象 | 已发内容摘要 |
|---|---|
| lead | 阶段回传：5 条最高优先级发现（D-01/D-02/D-03/D-05/D-07 对应要点，含 file:line）；另有本轮完整报告路径 |
| runtime-core | D-01 API/方向；D-02 约束排序/`updateOrder` 字段/`IkChainSolver`/world+poseVersion；D-07 PathAttachment/LinkedMesh 阶段；事件/State 术语 |
| render-assets | D-03 RenderManager 先后；D-06 排序键含 YSort/相机非排序键/仅连续同批/stencil 切批；D-12 段键漏 Sampler/Shader override/仅相邻；D-01 顶点装配在 BatchRender 内、节点世界变换、InputTexture/Info 返回、installer 概念 |
| module-catalog | D-05 Atlas loader/区域表归属；`.skelb` P4 与 P0 扩展名登记；PNG `--copy-textures` 可选；模块回调时机 |
| verification | 阶段标注映射；PathAttachment/LinkedMesh/约束时间轴阶段冲突；P1 事件队列 vs P3 [EventCallback]；`Apply(dt)` API 冲突 |
| risk-decisions | Save 闭包、Atlas 归属、阶段冲突、约束排序四项待决策 |
| editor-save | Save participant P3/只存资源名等；SceneSkeletonBinder P1；`.skelb` P4；P0 资产种类与 P4 读写；Save.Dependencies 待定 |

### 10.2 已收到并纳入的队友反馈

- **runtime-core**（消息）：复核确认 §5.2:115 vs §7.7:321 API 冲突、§5.2:117 vs §7.4:265 约束顺序冲突；补充 **§5.2:127 `IUpdatableDriver` 是 internal 且白名单无 Skeletal（UpdateContracts.cs:9-26,126）**、**Node.Update 先内部驱动再 public IUpdatable（Node.cs:815-857）**——我已独立读到源码确认，并入 D-10 与 NOTE-1。
- **risk-decisions**（消息）：接受/裁决 4 项：Save 闭包需用户拍板（推荐加入；闭包 6→7；「依赖自动启用不算严格 opt-in」）；Atlas 归属按「SkeletonData 只存 AtlasName、SkeletonAtlas 独立」；PathAttachment→P2、LinkedMesh→P3（§7.6:317 是笔误）；约束按 `(updateOrder, 数据顺序)` 排序、类型序仅示例、`IkChainSolver` 不在链。并建议风险表登记「P2 交付/验收不一致会导致 P2 无法独立验收」。详见 `.temp/skeletal-review/risk-decisions.md`。
- **render-assets**（消息）：复核一致 1)–5)（收集在 Update：RenderManager.cs:298-311、1189-1210；排序键 :113-146；连续同 renderer + StencilMode 切批 :1146-1181、1153-1164；仅相邻同键段；BatchRender 在 Draw :1110-1184；installer 不在 BatchRender）。补充 3 点：① YSort 需 `ITransform2DRenderable`（RenderLayer.cs:230；RenderManager.cs:125-131、1281-1290）——不实现则 YSort 层中骨架不参与 Y 排序；② 仅同层同 Order 的骨架连续；`RenderLayer.RegisterCustom` 默认 `Single`（RenderLayer.cs:41、358-363）→ Single 路径不走 `BatchRender`；StencilMode 变更强制切批；③ 若 Clipping 在 BatchRender 内自管 `StencilScope`，不要实现 `IStencilRenderable`（否则 RenderManager 外层 scope 会让 InputTexture blit 带模板测试/写入）。已并入 D-06、Q7、Q11 与 §9 图。报告见 `.temp/skeletal-review/render-assets.md`。
- **module-catalog**（消息，未由我独立全量复核，仅抽查）：`25-skeletal-animation.md:392/472` 的 `CatalogVersion 2→3` 过时——当前 `EngineModuleCatalog.cs:57` = 3（video 已占 3），加 skeletal 应为 **3→4**；§9:395 要加 `Editor.sln` 工程，但 `Editor.sln:5-8` 实际只有 Editor + SelfCheck 两个工程（我抽查 `EngineModuleCatalog.cs:57` 与 `Editor.sln:5-8` 确认属实）。完整见 `.temp/skeletal-review/module-catalog.md`；**不属本图审计范围**，供 lead 合并。

## 11. 未验证、限制与复现信息

- **无 Skeletal 实现**：`Test-Path src/Engine/StoneEngine.Skeletal` 输出 `False`；本报告对图/文的「错误」判断均基于文档自身前后矛盾或与现有引擎源码事实的冲突，不涉及对未实现 Skeletal 行为的运行观察。
- **未做构建/运行**：没有 `dotnet build`、没有运行 ConsoleVerify/Editor；与构建基线相关的问题由 verification 处理。
- **未验证 Skeletal 运行期**：混合语义、约束数值、`poseVersion` 递增次数、物理子步、GPU 状态、性能与像素结果均为设计推断/未验证。
- **Mermaid 渲染未验证**：环境无 `mmdc`（`Get-Command mmdc` 无输出；node.exe 有）；图按 Mermaid flowchart 语法手写检查。
- **行号基准**：文档 sha256 `A3ECEF24…D882`、526 行、LastWrite `2026-12-19T20:18:40`；若 lead 后续编辑文档，行号可能漂移，请以文件和行号双引。
- **图面核对方式**：原图直接观察 + 三处 PIL 裁剪放大（裁剪临时图已删除）；图面转录见 §2.3。
- **复现命令（建议）**：
  - `Get-Content docs/CodeWiki/25-skeletal-animation.md | Measure-Object -Line`（或 `read` 行号）；
  - `rg -n "Apply\(dt\)|Transform → IK → Path → Physics|SkeletonDataLoader|SkeletonAtlasLoader|RenderManager" docs/CodeWiki/25-skeletal-animation.md`；
  - `rg -n "CompareRenderablesForSort|RefreshRenderDataIfDirty|BatchRender\(|YSortEnabled|IStencilRenderable" src/Engine/StoneEngine.Rendering/RenderManager.cs`；
  - `rg -n "InternalsVisibleTo|interface IUpdatableDriver" src/Engine/StoneEngine.Core/UpdateContracts.cs`；
  - `git status --short -- docs/CodeWiki/25-skeletal-animation.md src/Engine/StoneEngine.Rendering/RenderManager.cs`（确认未被我修改；doc 当前为 `??` 未跟踪）。

---

*报告结束。task-5（diagram）｜完成。*
