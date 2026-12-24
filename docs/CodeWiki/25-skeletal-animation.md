> 状态：**P0–P4 自动验收通过**（2026-12-20 Round 9 终局）：全量 ConsoleVerify **PASS 2405 / FAIL 5（仅既有 SD01/02/05/09/10）**、**SKEL 439/0（SKEL00–50）**、**SKELBIN 29/0**、**P3B 7/7**、**P4V 17/17**、**SKELDBG 6/6（P4D01–06）**；`--bench` Release **`SKELBENCH_ALL_PASS`**（pass=9/fail=0/blocked=1；唯一 blocked=SKELB06G GPU draw call 无头）；SkeletalDemo run7 **61.94fps / 24.1MB / 300 / shared=true / result=PASS**，重建包 `--validate` exit 0。**H2 已修复**：Editor `--selfcheck` **exit 0 / 8.6s / 57 PASS / 0 FAIL**（`EditorApp.SelfCheck.cs` 断言改为工程设计分辨率；`.temp/skeletal-r9-editor-selfcheck-fixed.log`）。**不写「全量回归全绿」**：H1 既有 5 条 SD FAIL 仍在（模板已删基线）、保留豁免；verify-all 仍受 H1 影响。**人工待办**：GPU 实屏/像素对拍与 DebugDraw 真帧、F3/Profiler、Player 运行态 DebugDraw。详见 [实施验收 §19](reviews/25-skeletal-animation/implementation-status.md)、[25A 数据格式 v1](25-skeletal-format-v1.md) 与 [骨骼渲染 P4](25-skeletal-p4-rendering.md)。方案已按团队评审修订；用户确认：**纯自研，不接入任何 Spine/第三方运行时**；未另指定的决策按评审推荐默认执行。
> 模块 ID `skeletal`，程序集 `StoneEngine.Skeletal`，L2 可选模块，依赖 `animation`。
> 评审记录：[25-skeletal-animation-review.md](25-skeletal-animation-review.md)。团队结论：**修订后通过（有条件）**；阻断项已按本稿修订并在 P0 验证。
> 实施进度与验收：[implementation-status.md](reviews/25-skeletal-animation/implementation-status.md)；数据格式冻结稿：[25-skeletal-format-v1.md](25-skeletal-format-v1.md)。
## 1. 结论先行

| 决策项 | 结论 | 理由 |
|---|---|---|
| 模块归属 | 新建 L2 可选模块 `StoneEngine.Skeletal`，不塞进现有 `StoneEngine.Animation` | 骨骼运行时比帧动画重一个数量级；可选模块体系天然支持按需启用与依赖闭包（`skeletal → animation`） |
| 技术路线 | **纯自研运行时 + 自研数据结构 + 可选自研结构导入**（不接入任何 Spine/第三方运行时） | 用户 2026-12-19 明确：无预算获取 Spine 授权，必须纯自研；与引擎渲染/资源/场景/存档/脚本深度集成 |
| 资产格式 | 原生 `.skel`（JSON，v1）+ 自研 `.skatlas` 文本图集（语法兼容常见文本图集布局，但解析/渲染全自研）+ 后续 `.skelb`（二进制） | 可读可 diff、好写测试夹具；页名直接是引擎资源名，复用 `ResourceManager`；不使用任何官方/第三方图集运行时 |
| 美术入口 | 自研 `tools/StoneEngine.SpineImport` 可选地将外部 4.x 文本 JSON/atlas 结构转为 `.skel/.skatlas`（纯自研解析，不含/不链接任何官方或第三方运行时；不要求真实 Spine 导出）；引擎内不做完整绑定/刷权重编辑器 | 无预算获取 Spine 授权；保留数据导入兼容但不依赖其运行时/Editor；测试夹具全部自编；v1 聚焦「导入 → 播放 → 调试」闭环 |
| 运行时组件 | 单组件 `SkeletonRenderer`（组件即渲染对象，内含 `Skeleton` + `SkeletalAnimationState`） | 对标 `MediaPlayer`/`Sprite` 的使用体验；一个组件即可在场景里看见骨骼动画 |
| 渲染 | 新增 `IRenderer`：`SkeletalMeshRenderer`，CPU 世界变换 + 顶点/索引批处理，按（纹理页 × 混合模式 × 模板状态）分段 | 现有 `SpriteBatch` 只能画矩形；`Renderer3D`/`SpriteBatchExpansion` 是逐网格/逐三角形，不能承载批量蒙皮网格 |
| 混合与状态机 | v1 内置多轨 `SkeletalAnimationState`（循环/队列/交叉淡化/混合模式/事件）；P3 抽 `IAnimationClipHost` 让 `.asm` 状态机同时驱动 `Animator` 与 `SkeletonRenderer` | `.asm` 资产零改动、现有状态机回归可全额保留 |
| 兼容性 | 全部 opt-in：**显式** `EnabledModules` 未列 `skeletal`（也不含依赖它的模块）的工程不新增骨骼运行依赖；旧 `.anim/.asm` 行为不变。legacy `EnabledModules=null` 仍按“缺省=全量”语义自动包含 `skeletal`；`CatalogVersion` 递增会使构建缓存签名重建一次 | 对齐「新增能力优先向后兼容 + opt-in」；不掩盖旧工程缺省全量的既有约定 |

---

## 2. 现状盘点（可直接复用的基础设施 vs 缺口）

### 2.1 已有、直接复用

| 能力 | 现有实现（文件） | 复用方式 |
|---|---|---|
| 可选模块生命周期 | `IEngineModule` / `EngineModuleRegistry`（`StoneEngine/Modules/EngineModuleRegistry.cs`）：`RegisterServices / OnSceneInitialized / OnResourceManagerInitializing / OnTick` | 新增 `SkeletalEngineModule`，`[ModuleInitializer]` 自注册；`OnResourceManagerInitializing` 登记加载器/别名，`OnSceneInitialized` 调 `SceneSkeletonBinder` |
| 资产加载与清单 | `IAssetLoader<T>`（`Core/IAssetLoader.cs`）、`ManifestParser` 别名表（`Resources/AssetManifest.cs`）、`ResourceManager.RegisterLoader<T>` | `SkeletonData` / `SkeletonAtlas` 各写一个 `IAssetLoader<T>`；清单别名 `SkeletonData` / `SkeletonAtlas` |
| 资源引用计数与场景绑定 | `SceneVideoBinder`（`StoneEngine.Video/SceneVideoBinder.cs`） | 复制同款模式：`SceneSkeletonBinder.Bind/BindOne`，逐页 `rm.Load<Texture2D>` 并管理释放 |
| 组件模型 | `Component`、`RenderableComponent<T>`、`IUpdatableDriver`（节点 TimeScale 驱动）、`SceneComponentRegistry.ScanAssembly` | 组件 public 无参构造即可被 Editor/Player 自动扫入「添加组件」；`[SceneProperty]` 暴露检查器字段 |
| 场景属性资产类型 | `ScenePropertyAssetType`（`Core/ScenePropertyInfo.cs`） | 追加 `Skeleton`（保持枚举末尾追加原则） |
| 渲染收集与批处理 | `RenderManager` 按层/Order/渲染器类型分组，连续同 `IRenderer` 走一次 `BatchRender`；`IRenderInfo.ViewMatrix/ProjectionMatrix` | 新增 `SkeletalMeshRenderer`，由幂等 installer 加入 `RenderManager.Renderers`（同 `GridRendererInstaller` / `ParticleRendererInstaller`） |
| 内置 Shader 管线 | `StoneEngine.Rendering/shaders_sources/*.fx → *.mgfxo` 构建期编译并 `<EmbeddedResource>` 嵌入；`Shader.Shader` 封装 | 模块自带 `shaders_sources/skeletal.fx`，沿用同一套编译/嵌入方式（见 §8.3） |
| 模板裁剪 | `Compositing/StencilScope` + `SpriteRenderConfiguration.EffectiveDepthStencilState/EffectiveRasterizerState` | 裁剪附件（Clipping）复用；无模板缓冲时降级并告警（见 §14 风险） |
| 动画事件派发 | Core `AnimationEvent`（`Core/ScriptEventArgumentKind.cs`）+ `ScriptEventMethodReflection` + `AnimationEventDispatcher` | 骨骼事件转成 `AnimationEvent` 载荷，复用同一反射/参数白名单（`[EventCallback]` 0/1 参，支持 `AnimationEvent/int/float/string/Node`） |
| 存档参与者 | `ISaveParticipant` + 各模块 `*SaveRegistration.CreateParticipants()`（`Save/SaveSystemInitializer.cs` 汇总） | P3 提供 `SkeletonRendererSaveParticipant`（见 §11 依赖闭包取舍） |
| 编辑器 | `AssetCatalog.AssetKind`、`AssetKindRegistry`、`AssetEditorRegistry`、`EditorApp`（模块引导 / 组件扫描 / 模块分组）、`EditorScene` 显式调 binder、`HeadlessBuild` | 逐项对照 Video 模块接线点（见 §9） |
| 数学参考 | `SpriteBatchExpansion` 的 Bezier / Catmull-Rom 与三角剖分、`Lerpers` | 曲线求值与多边形工具思路复用，不直接依赖 |

### 2.2 缺口（本模块要补的）

1. 骨骼层级、局部/世界变换分解（含非均匀缩放 + shear）与继承模式；
2. 蒙皮网格（UV 网格、权重、形变时间轴、linked mesh）及其批量 GPU 渲染路径；
3. IK / 变换 / 路径 / 物理约束求解器与约束顺序；
4. 多轨动画状态、交叉淡化混合、时间轴混合语义（现有 `Animator` 只做两剪辑帧切换）；
5. Spine 数据/图集解析与导入工具、骨骼调试叠加、预览面板。

---

## 3. 外部参考与选型（纯自研约束）

| 项目 / 来源 | 许可证与可用性 | 可借鉴点 | 是否直接依赖 |
|---|---|---|---|
| **EsotericSoftware/spine-runtimes**：`spine-csharp`、`spine-monogame`、`spine-unity` | **不接入、不 vendor、不复制源码、不包 NuGet**；官方运行时受 Spine Runtimes License 约束，用户已明确无预算获取授权。仅可阅读公开文档/行为做语义对照，不得把任何官方或第三方运行时代码带入 | 数据/实例二分、`Bone/Slot/Attachment/Skin`、`Timeline` 混合语义、约束求解顺序等 **设计思路参考** | **❌ 绝对不依赖、不接入**；Skeletal 运行时、求解器、渲染与导入器全部自研；测试只使用自编夹具，不要求真实 Spine 导出 |
| NuGet `Spine` 2.1.18 | 2015 年发布，.NET Framework 2.0，早已过时 | — | ❌ 不使用（也不得引入任何第三方 Spine 运行时） |
| **DragonBonesCSharp**（GitHub） | MIT | 仅作数据组织参考；不作为运行时依赖 | ❌ v1 不依赖、不引入；后续若做导入也为纯自研解析 |
| **OpenBone**（`OpenBone.Runtime` / `OpenBone.MonoGame` NuGet） | MIT；较新、稳定性待评估 | 只作渲染思路阅读参考；不作为依赖 | ❌ 不引入；渲染与网格提交全部自研 |
| 引擎内 `SpriteBatchExpansion` / `Lerpers` | 自有 | Bezier/Catmull-Rom 采样、多边形三角剖分 | ✅ 思路复用 |
| 算法公开文献 | — | 解析二骨 IK、FABRIK（Aristidou & Lasenby 2011）、CCD、三次 Bezier/Newton 求根、阻尼弹簧/PBD | ✅ 自研实现 |

**选型结论（硬约束，2026-12-19 用户确认）**：**Skeletal 运行时、数学求解、数据模型、状态机、渲染与导入器全部纯自研**；不接入、不 vendor、不复制任何 Spine 或第三方运行时/绑定/源码，不新增运行时 NuGet 依赖，不依赖 Spine Editor 或真实商业素材。参考只限公开文档、论文与行为语义；测试夹具由团队自编。任何外部实现（含 MIT）也不作为运行时依赖；引入任何第三方代码前必须先登记 `THIRD-PARTY-NOTICES.md`（本版不需要新增第三方依赖）。

---

## 4. 目标与范围（v1）

**做**：
- 数据：骨骼（含 5 种继承模式）、插槽、皮肤、附件（Region / Mesh 加权与非加权 / LinkedMesh / Point / BoundingBox / Clipping / Path）、事件、约束（IK / Transform / Path / Physics）、动画时间轴（骨骼/插槽/约束/形变/绘制顺序/事件）、linear/stepped/Bezier 曲线；
- 运行时：姿态求解、约束顺序、蒙皮与形变、多轨状态机与混合、事件队列、零分配稳态；
- 渲染：批量网格渲染器（多纹理页、混合模式、单色/双色 tint、模板裁剪）、RenderLayer/Order/Camera 集成；
- 集成：模块/资源/场景绑定/编辑器（检查器、预览面板、骨骼调试叠加、导入菜单）/脚本 API/存档/演示工程/导入工具；
- 导入：Spine 4.x JSON + `.atlas` → `.skel` + `.skatlas`（4.0–4.3 字段子集，转换报告）。

**不做（v1）**：引擎内完整绑定与权重绘制（交给 Spine/DragonBones）、3D 骨骼、DragonBones 导入（P5 候选）、逐附件法线贴图/灯光烘焙。**（2026-12-21 更新：Spine 4.0/4.1/4.2 二进制 `.skel` 已支持导入（版本选择）；4.3 二进制基础子集已接入（无约束骨架），见 [29](29-spine-binary-import.md)；`.spine` 工程文件不做。）**

---

## 5. 总体架构

### 5.1 工程布局

```
src/Engine/StoneEngine.Skeletal/           # 新 L2 可选模块（依赖 animation）
├── Math/          Affine2D, Curve, MathUtil, ColorUtil
├── Data/          SkeletonData, BoneData, SlotData, Skin, Attachment 系列,
│                  Timeline 系列, ConstraintData 系列, SkeletonAtlas, SkeletonJsonReader, SkeletonBinaryReader
├── Runtime/       Skeleton, Bone, Slot, MeshDeformer, SkeletonBounds,
│                  IkSolver, TransformSolver, PathSolver, PhysicsSolver, PhysicsState
├── Animating/     SkeletalAnimationState, SkeletonTrackEntry, SkeletalStateData, SkeletonEventQueue
├── Components/    SkeletonRenderer（组件 + 可渲染 + 驱动）, ISkeletalRenderable
├── Rendering/     SkeletalMeshRenderer（IRenderer）, SkeletonRenderBatch, SkeletalVertex,
│                  SkeletalRendererInstaller, SkeletalShaderLibrary
├── Scene/         SceneSkeletonBinder, SkeletalModuleBootstrap, EngineModule.Skeletal.cs
├── Save/          SkeletalSaveRegistration, SkeletonRendererSaveParticipant   (P3)
└── shaders_sources/ skeletal.fx (+ 构建期产物 skeletal.mgfxo)

tools/StoneEngine.SpineImport/             # CLI 转换器（P2 起；编辑器「导入 Spine JSON」调用它）
tools/StoneEngine.ConsoleVerify/SkeletalTests.cs   # 无头断言 SKEL01.. / SKEL_ALL_PASS
templates/SkeletalDemo/                    # P3+ 演示/回归工程（含压力场景）
```

依赖方向：`StoneEngine.Skeletal → StoneEngine / Rendering / Resources / SceneAssets / Animation / Core`；被依赖的底座与 `Animation` 均不反向引用它（模块可选、Editor/Player 通过项目引用与动态加载接入）。

### 5.2 数据流与更新/渲染时序

```
.skel + .skatlas + PNG
        │ ResourceManager（SkeletonDataLoader / SkeletonAtlasLoader / Texture2D；资源名互不重名）
        ▼
SkeletonData（不可变、多实例共享；只存 AtlasName，不内嵌区域表）
        │ 按 AtlasName 再取 SkeletonAtlas（区域表）→ 逐页 Texture2D
        │ new Skeleton(data) / 绑定 Atlas 与页纹理
        ▼
Skeleton 实例 ── Bone[] / Slot[] / drawOrder[] / 约束列表 / 附件形变缓冲
        │
[Update] SkeletalAnimationState.Update(dt) → Apply(skeleton)   # 不是 Apply(dt)
        │  ① 按 mixBlend（Setup/First/Replace/Add…）写局部姿态（骨骼/插槽/约束 mix/形变/绘制序）
        │  ② 先做完整正序世界矩阵；再按加载期稳定排好的约束列表 (updateOrder, 数据顺序) 求解
        │      （类型不固定；Transform / IK(1–2 骨) / Path / Physics 由数据决定）
        │  ③ 全部约束后重新完整正序求世界矩阵，并递增 poseVersion
        ▼
[Render] SkeletonRenderer（可渲染对象）→ SkeletalMeshRenderer.BatchRender
        │  ④ 顶点装配：Region 四边形 / 蒙皮网格（世界空间）+ 颜色 + UV
        │  ⑤ 按（纹理页 × 混合模式 × 模板状态）分段，设置 GPU 状态并提交 DrawUserIndexedPrimitives
        ▼
RenderManager 世界层 RT → 后处理 / 灯光叠加 → present
```

**每帧次序硬约束**：动画状态求值 → 约束求解 → 世界变换 → 网格顶点 → 渲染提交。`SkeletonRenderer` 在 `IUpdatableDriver.Update` 里先 `state.Update(dt)`、再 `state.Apply(skeleton)`，随后按约束列表求解并更新世界矩阵；渲染阶段只读姿态（必要时懒算尚未构建的顶点），保证 `RenderManager` 收集/排序不被更新污染、也保证 `BatchRender` 可跨骨架合批。

> 评审注（2026-12-19）：`RenderManager` 的收集/排序发生在 Update/FixedUpdate 的 `RefreshRenderDataIfDirty`，不是 GPU 提交之后；原架构示意图与本节原稿的 `Skeleton→SkeletalAnimationState`、固定类型约束序和 `RenderManager` 位置有误。以本稿修正文字与评审报告 §4 的修正 Mermaid 为准（原图保留作审计对象）。

---

## 6. 数据与资产管线

> 数据格式、值域、事件命名/参数契约、`.skatlas` 文法与资源命名以冻结稿 [25-skeletal-format-v1.md](25-skeletal-format-v1.md) 为准；本节给设计与导入映射概览。

### 6.1 原生 `.skel`（JSON，格式版本 1）

- 坐标：**1 单位 = 1 像素，Y 向下（与引擎一致）**；角度在 JSON 中写**度**（美术友好，加载转弧度）；时间单位秒；颜色 `"rrggbbaa"`。Spine 导入器负责 Y 轴翻转与角度换算（见 §6.4）。
- 顶层对象：`format` / `version` / `skeleton`（宽高、初始位置、fps、hash、atlas 资源名）/ `bones` / `slots` / `skins` / `constraints` / `events` / `animations`。
- 字段节选（完整 schema 必须实现前落到 `Data/SkeletonJsonReader.cs` 的注释与测试夹具并冻结：附件/约束/时间轴字段、关键帧 value 值域、多分量曲线、事件参数均在评审中标记为不足）。资源命名暂定：`.skel` 用 `Characters/hero`；图集用 `Characters/hero.atlas.skatlas`（资源名 `Characters/hero.atlas`）；页贴图用 `Characters/hero_tex.png`，三者不可同名（见 §6.2/§9 与评审 B03）。

```json
{
  "format": "stone-skeleton", "version": 1,
  "skeleton": { "atlas": "Characters/hero.atlas", "x": 0, "y": 0, "width": 256, "height": 256, "fps": 30 },
  "bones": [
    { "name": "root" },
    { "name": "torso", "parent": "root", "length": 96, "y": -60 },
    { "name": "arm_upper", "parent": "torso", "x": 24, "y": -70, "rotation": 0, "length": 48 },
    { "name": "arm_lower", "parent": "arm_upper", "x": 48, "length": 44 },
    { "name": "hand_target", "parent": "root", "x": 112, "y": -72 }
  ],
  "slots": [
    { "name": "body", "bone": "torso", "attachment": "body", "blend": "normal" },
    { "name": "hand", "bone": "arm_lower", "attachment": "hand" }
  ],
  "skins": [
    { "name": "default", "attachments": {
        "body": { "body": { "type": "region", "path": "body", "x": 0, "y": -40, "width": 64, "height": 96 } },
        "hand": { "hand": { "type": "region", "path": "hand", "width": 24, "height": 24 } } } }
  ],
  "constraints": [
    { "type": "ik", "name": "hand_ik", "bones": ["arm_upper", "arm_lower"], "target": "hand_target",
      "mix": 1, "bendPositive": true, "compress": false, "stretch": true }
  ],
  "events": { "OnFootstep": { "int": 0, "float": 0, "string": "" } },
  "animations": {
    "run": {
      "bones": {
        "arm_upper": { "rotate": [ { "time": 0, "value": -30, "curve": [0.25, 0.1, 0.25, 1] }, { "time": 0.4, "value": 30 } ] }
      },
      "slots": { "body": { "attachment": [ { "time": 0, "name": "body" } ] } },
      "events": [ { "time": 0.2, "name": "OnFootstep" } ]
    }
  }
}
```

- **时间轴统一写法**：`bones[name][rotate|translate|translateX|translateY|scaleX|scaleY|shearX|shearY|inherit]`，`slots[name][attachment|rgba|rgb|alpha|rgb2|rgba2]`，`constraints[name][...]`（ik/transform/path/physics 的 mix 等），`deform`（按 skin/slot/attachment）、`drawOrder`、`events`。关键帧字段 `time` / `value`（或分量数组）/ 可选 `curve`。
- **曲线**：缺省 = 线性；`"stepped"` = 阶梯；`[cx1, cy1, cx2, cy2]` = 归一化三次 Bezier（x 方向控制点需在 `[0,1]`），加载期预计算多项式系数。Spine 4.x 的逐值曲线在导入器里归一化为本引擎格式。
- 版本字段：读取时校验 `format` + `version`；未知版本报错不静默降级。

### 6.2 `.skatlas`（Spine 兼容文本图集）

```text
Characters/hero_tex
size: 1024,1024
filter: Linear,Linear
repeat: none
body
  rotate: false
  xy: 2, 4
  size: 64, 96
  orig: 64, 96
  offset: 0, 0
  index: -1
```

- 第一行 = 页面**纹理资源名**（`Content` 相对路径去扩展名，由 `ResourceManager.Load<Texture2D>` 装载，示例 `Characters/hero_tex`）；一个图集可多页（`size`/`filter` 行重复分隔，多页文法须在 P1 前冻结）。图集自身的资源名由文件名基名决定（`hero.atlas.skatlas` → `Characters/hero.atlas`），`SkeletonData.AtlasName` 指向它；**不得与 `.skel` 或页贴图同名**（`ResourceManager` 是 name 单键 + 类型校验，重名会使 `Load<T>` 抛异常；评审 B03）。
- 区域表解析为 `SkeletonAtlas`（CPU 纯数据，不持 GPU 资源；`SkeletonData` 只存 `AtlasName`）；`rotate` 支持 90°（导入器/打包器负责把旋转区域展开或运行时在 UV 中处理；4.1+ 的 `bounds/offsets/pma` 与 0–360° rotate 兼容需按评审 render-assets 报告处理）。`pma:true` 与直通 alpha 冲突：导入器应拒绝或转换为非预乘并在报告说明。
- 复用引擎纹理采样约定：默认 `PointClamp`；图集 `filter: Linear` 则骨架渲染显式分段为线性采样（同 `Sprite.TextureFilter` 的分段思路）。

### 6.3 二进制 `.skelb`（P4 优化，可选）

- 魔数 `STSK` + 版本 + 字符串表（偏移索引）+ 扁平数组段；小端序。加载器先看魔数再决定走 JSON 或二进制（文件名仍可 `.skel`）。
- 目的：减少加载解析时间与资产体积；格式稳定后才启用，JSON 永久保留为调试/编辑格式。
- **P4/task-47 落地状态（v1 容器，25A §22）**：先落地稳定封装容器（非紧凑编码）：16B 头 `STSK` + uint16 version=1 + uint16 flags=0 + uint32 payloadLength + uint32 CRC32（IEEE）+ **原样 UTF-8 Stone JSON payload**（去 BOM，无压缩/无字符串表/无扁平数组）；`SkeletalBinaryCodec.Write/Read/TryRead/IsBinary/ReadFile/WriteFile`；`SkeletonDataLoader` 按魔数分流（`.skelb` 扩展名无魔数→BAD_MAGIC；`.skel` 也可因魔数走 binary）。真正 string-table/flat arrays 紧凑编码未做，留待 v2；v1 大小≈JSON+16B，加载仍走 SkeletonJsonReader。

### 6.4 Spine 4.x → `.skel/.skatlas` 导入器

`tools/StoneEngine.SpineImport`（net8 控制台，零第三方依赖）：

```
StoneEngine.SpineImport --spine hero.json --atlas hero.atlas \
  --out Content/Characters/hero.skel --out-atlas Content/Characters/hero.atlas.skatlas \
  [--copy-textures --texture-dir Content/Characters] [--report hero.import.txt]
```

| 源（Spine 4.x JSON） | 目标 | 转换规则 |
|---|---|---|
| `skeleton.spine` 版本 | 版本闸门 | 识别 4.0 / 4.1 / 4.2 / 4.3 字段差异；未知更高版本报错并提示 |
| `bones`（x/y/rotation/scaleX/scaleY/shearX/shearY/inherit/length/skin；4.0/4.1 字段名为 `transform`） | `bones` | **Y 取反、旋转取反**（保持屏幕朝向一致）；Y 翻转还必须覆盖动画 translate、附件/网格/路径/包围盒控制点、约束 offset 与 `shearX/shearY` 的符号/交换；须用逐字段清单+像素/数值夹具锁定，不能只翻 bones。角度保持「度」写入 `.skel` |
| `slots`（bone/attachment/color/dark/blend） | `slots` | `blend` 映射 `normal/additive/multiply/screen` |
| `skins`（region/mesh/linkedmesh/clipping/point/path/boundingbox） | `skins` | 区域 `path` 对应 `.skatlas` 区域名；权重网格展开为 bone 索引 + 绑定局部坐标 + 权重 |
| `constraints`（ik/transform/path/physics；4.2 根级分数组，4.3 为 `constraints[]+type`） | `constraints` | 保留 `order`/`skin` 标记；4.3 `slider`/clipping inverse 等不支持项须显式列入报告；4.2 physics 的 `strength/damping/inertia/fps` 为全局标量 + `*Global`，不是“每通道 strength/damping” |
| `animations`（bones/slots/deform/drawOrder/events/约束时间轴/sequence） | `animations` | 逐值曲线数组 → `[cx1,cy1,cx2,cy2]`；`sequence` 首期展开为 `attachment` 切换帧 |
| `.atlas` | `.skatlas` | 页名改写为目标资源名（页贴图与 `.skel`、`.skatlas` 均不得同名）；支持旧 `xy/size/orig/offset/index` 与 4.1+ `bounds/offsets/pma`、rotate 90/180/270；`pma:true` 拒绝或转换并报告 |

输出**转换报告**（成功项 / 有损项 / 不支持项 + 数量），不支持的附件/曲线类型显式列出而不是静默丢弃。测试使用**团队自编的迷你 4.x 结构夹具**（不要求真实 Spine 导出、不打入真实商业素材），从 4.0–4.3 各取一个结构样本做黄金快照；P2 验收使用同一批自编夹具，不写“真实 Spine 角色”。版本承诺暂定：4.2/4.3 主支持，4.0/4.1 best-effort（报告显式列不支持项）；导入器为纯自研，不含/不链接任何官方或第三方运行时。

---

## 7. 运行时内核设计

### 7.1 数据 / 实例二分

- `SkeletonData`：不可变、可跨实例共享（100 个同角色实例只解析/存一份）；包含骨列表（父索引一定小于子索引，保证正序即拓扑序；若要按“子树区间”优化，需 DFS 前序存储或维护 `subtreeEnd[]`）、插槽、皮肤、约束描述、动画、事件默认值、**AtlasName**。Atlas 区域表归独立不可变的 `SkeletonAtlas`，不重复内嵌在 `SkeletonData` 中。
- `Skeleton`：每实体一份；持 `Bone[]`、`Slot[]`、`drawOrder[]`、约束实例状态、形变缓冲、`poseVersion`（脏标记）。提供 `SetToSetupPose()` / `SetBonesToSetupPose()` / `SetSlotsToSetupPose()`。
- `SkeletonPool`：按 `SkeletonData` 复用实例，`Reset()` 清状态不重建数组（P4 池化）。

### 7.2 骨骼与变换继承

- 局部变换字段：`x, y, rotation, scaleX, scaleY, shearX, shearY`；世界矩阵用 `Affine2D`（行向量约定，对齐引擎 `Vector2.Transform(v, M) == v * M`）：6 个 float（`M11, M12, M21, M22, M31, M32`，平移在第三行）。
- 局部矩阵顺序固定并在测试中锁定：`L = Scale(sx, sy) · Shear(shx, shy) · Rotate(r) · Translate(x, y)`（行向量依次作用）。
- 继承模式（`BoneData.Inherit`）：

| 模式 | 组合规则（`P` = 父世界矩阵） |
|---|---|
| `Normal` | `W = L · P` |
| `OnlyTranslation` | 子骨局部原点仍由父级**完整线性矩阵**旋转/缩放后再加父平移；自身朝向/缩放/剪切不继承父级线性部分。不是“P 只保留平移” |
| `NoRotationOrReflection` | 去掉 `P` 的旋转与反射分量（保留平移与尺度绝对值，必要时翻转符号） |
| `NoScale` | 去掉 `P` 的缩放/剪切分量（保留旋转与平移） |
| `NoScaleOrReflection` | 去掉 `P` 的缩放/剪切/反射分量 |

- **继承公式待冻结**：上表只是语义摘要，不能直接据此实现；必须按 `Normal / OnlyTranslation / NoRotationOrReflection / NoScale / NoScaleOrReflection` 逐项写出含父级缩放/反射/剪切的公式与退化分支，并用 5 模式 × 负行列式 × 运行时非均匀缩放夹具锁定（评审 RC-03）。
- 分解（约束回写、编辑器属性显示用）：7 个局部参数→6 个矩阵元不唯一，且 `atan2(M12, M11)` 在 `shearX≠0` 时得到的是 `r+shearX` 而非 `r`。必须先冻结 canonical（建议 `shearX=0`、`scaleX≥0`、`scaleY` 带行列式符号、`shearY` 由点积/行列式解出）及退化阈值；以「矩阵→canonical→矩阵」往返锁定（容差 1e-4），世界→局部 applied transform 需按 inherit 模式单独求解（评审 RC-04）。
- 世界↔局部：`ToWorld` / `ToLocal`（矩阵求逆，含仿射逆平移），`WorldRotation` 取 X 轴方向角。

### 7.3 插槽 / 附件 / 皮肤 / 绘制顺序

- `Slot`：所属骨索引、当前附件、RGBA 与 RGB2 双色、混合模式；`drawOrder` 是 `Slot[]` 的排列（默认按数据顺序）。
- 附件类型与阶段：
  - **P1**：`RegionAttachment`（四边形：偏移、旋转、缩放、宽高、图集 UV）。
  - **P2**：`MeshAttachment`（UV 顶点、三角形、凸包、可加权）、`PointAttachment`（世界位置/朝向，供挂特效/武器）、`BoundingBoxAttachment`（命中检测/调试）、`PathAttachment`（路径约束数据；与 P2 Path 求解器配套）。
  - **P3**：`ClippingAttachment`（模板裁剪）、`LinkedMesh`。
- `Skin`：`default` + 任意命名皮肤；按（插槽名, 附件名）查表；`skin` 标记的骨骼/插槽/约束仅在当前皮肤包含它时生效；支持换肤保留已装备附件（mix-and-match）与 `SetAttachment(slot, name)`。
- 绘制顺序时间轴：把 `drawOrder` 关键帧转成「偏移 + 目标数组」应用；不重建对象，只重排索引数组。

### 7.4 约束求解器

**统一规则**：约束数据带 `updateOrder`（IK/Path/Physics 的数据字段清单也必须补列）；加载时按（`updateOrder`, 数据顺序）稳定排序，类型不构成固定顺序。每帧在时间轴写姿态之后：先完整正序求一次世界矩阵 → 按排序后的约束列表求解，每个约束后只对受影响骨及其子树按需重算 → 全部约束后再完整正序重算世界矩阵并递增 `poseVersion`。若要截断到子树末尾，骨必须按 DFS 前序存储或维护 `subtreeEnd[]`（仅 `parentIndex < childIndex` 不足以保证子树连续）。

#### IK 约束

- 支持 1 骨与 2 骨（Spine 语义）。`IkConstraintData`：`bones[]`（1~2 根）、`target`、`mix`、`bendPositive`、`compress`、`stretch`、`uniform`、`softness`。
- **1 骨**：求骨到目标的世界方向角，与当前世界旋转差 × `mix` 施加到局部旋转。
- **2 骨解析解**（目标空间取父骨局部坐标，`la`、`lb` 为两骨有效长度）：
  1. `d = clamp(|target|, |la − lb|, la + lb)`；Spine 4.2 的 2 骨 IK 不处理 `compress`（`compress` 仅 1 骨语义）；若保留 2 骨 `compress` 必须标为引擎扩展并给公式；
  2. 余弦定理：`cosA = (la² + d² − lb²) / (2·la·d)`，`cosB = (la² + lb² − d²) / (2·la·lb)`；
  3. 父骨世界旋转 = `atan2(target.y, target.x) ± acos(cosA)`（符号由 `bendPositive` 决定）；子骨局部旋转 = `−(π − acos(cosB))`（同样带符号），换算到局部后按 `mix` 插值（旋转走最短角）。
  4. `stretch`：`d > la + lb` 时沿骨 X 轴按 `d/(la+lb)` 拉伸（按骨长比例分配）；`uniform` 时对两个轴取同一缩放因子。
  5. `softness`：接近完全伸直时按 `softness` 衰减 IK 修正量（避免硬拐点）；公式落实现时用测试锁定行为。
  6. 非均匀缩放/负缩放/剪切是**运行时姿态量**（可被动画驱动），不能推给导入器；`inherit != Normal` 的 2 骨 IK 需按参考语义单独处理；数值测试覆盖「可达 / 过近 / 过远 stretch / 混合 0/0.5/1 / 反向 bend / 负缩放」。
- **多骨链（引擎扩展，不写入 `.skel` 标准约束）**：暴露 `IkChainSolver`（FABRIK：正向从末梢触达目标、反向回根，迭代 ≤ 8 次或误差 ≤ 1e-3；再由骨位反推旋转；CCD 作为旋转受限备选）。供脚本/触手/尾巴程序化使用。

#### 变换约束（Transform）

- `TransformConstraintData`：`source` 骨、`targets[]`、`offsets`（rotation/x/y/scaleX/scaleY/shearY，六个 offset）、**旧四个 `mix*`**（rotateMix/translateMix/scaleMix/shearMix）+ **Spine 4.x 六 mix**（MixX/MixY/MixScaleX/MixScaleY 独立，支持负值）、`local`/`world`、`relative`、`updateOrder`/`order`。
- 语义：取源骨当前世界（或局部）变换相对参考姿态的差量，按各 `mix*` × 混合权重写入目标骨；旋转走最短角，缩放/平移分别按分量混合，必要时对目标回写局部并重算世界。实现后以规范夹具数值快照锁定，避免与 IK 顺序耦合出现隐性差异。

#### 路径约束（Path）

- `PathAttachment` 的顶点为骨局部空间内的**绝对坐标**（不是“每段相对前一端点”；若 `.skel` 自定义格式采用相对控制点，须在 §6.1 写换算公式并由导入器换算）；`closed` 决定是否闭合；加载期预计算每段多项式系数与累计弧长表。
- `PathSolver`：给定路径距离 `s`，二分定位曲线段 → Newton 迭代解归一化 `t`（3~4 次，导数过小时退化二分）→ 返回位置与切线角；按 `spacingMode`（长度 / 百分比 / 比例 / 固定）把 N 根骨沿路径分布，`rotateMode` 决定是否跟随切线；`position` 偏移与各 `mix*` 混合回姿态。

#### 物理约束（Physics，Spine 4.2 风格）

- **自研模型（不宣称与 Spine 4.2 逐比特一致）**。数据：绑定骨、通道 `x / y / rotate / scaleX / shearX`（`strength/damping` 等为通用标量，按通道启用；具体字段须按自研 schema 冻结），通用 `inertia / gravity / wind / mass / mix / limit`（可缺省）。
- 状态：每通道偏移量 `u` 与速度 `ω`（相对 setup 姿态的局部修正）；`PhysicsState` 每实例持有，不共享。
- 积分（**固定子步**，目标为 30/60/144Hz 确定性）：
  - `h = 1/120s`，每帧用累加器最多跑 4 步，溢出丢弃并计数（防死亡螺旋）；**注意**：30Hz 正好占满 4 步，帧抖动即丢步，无法仅凭此保证 30/60/144Hz 终态误差 ≤1e-2；必须明确对齐协议并提高步数上限或保留余量（评审 RC-06）。
  - 阻尼弹簧半隐式 Euler：`target = 0 + externalLocal`（惯性 + 重力 + 风力投影到骨局部坐标），`a = (target − u)·k − ω·c`，`ω += a·h`，`u += ω·h`，钳制到 limit；`mix` 后并入局部姿态；
  - 惯性项：由父骨/骨的世界速度差分得到局部加速度，反向施加并按 `inertia/mass` 缩放（头发/披风拖尾）；
  - 可选渲染插值（opt-in）：参考 `PhysicsController.InterpolationEnabled` 的思路，但 `RenderInterpolation.Alpha` 来自引擎 60Hz 固定步余量，不是本模块 1/120 累积器；需由骨架自持 `accumulator` 残差并把 `alpha` 传给渲染，且不改逻辑状态；
  - 动画切换/`SetToSetupPose` 时重置状态；暂停/`timeScale=0` 不推进累积器。

### 7.5 时间轴、曲线与事件

- `Timeline` 基类：`Apply(Skeleton skeleton, float lastTime, float time, SkeletonEventQueue events, float alpha, MixBlend blend, float direction)`。
- 覆盖范围：`Rotate` / `Translate(X/Y)` / `Scale(X/Y)` / `Shear(X/Y)` / `Inherit`（P2）；`Attachment` / `RGBA` / `RGB` / `Alpha` / `RGB2`（P2 双色）；`Deform`（P2）；`DrawOrder`（P2）；`Event`（P1）；`Ik` / `Transform` / `Path` / `Physics` 约束 mix 时间轴（P2/P3）。
- 关键帧存储：并行数组 `times[]`、`values[][]`、`curves[]`；游标按 `TrackEntry` 实例持有（**不得放在共享 `Timeline` 上**：100 实例共享、同帧交叉淡化时 from/to 同时 Apply 同一 timeline，单游标必错）；顺序播放 O(1) 平摊，Seek/回绕时重置；二分仅用于随机访问。
- 曲线求值：`Stepped` 直接取左值；`Linear` 线性；`Bezier` 用预计算多项式 + Newton 求归一化时间 `t`（3 次迭代，越界回退二分/夹紧）。旋转关键帧装载时做角度展开（最短路径），插值后再 wrap。
- 事件时间轴：在 `(lastTime, time]` 区间内触发（**与现有 `.anim` 的 `[from,to)` 相反**；t=0、t=duration、多圈、Seek、timeScale=0 必须有显式边界用例）；跨循环回绕时逐圈按序补发；事件进入 `SkeletonEventQueue`，由组件在本帧 `Update` 末尾（不是节点级末尾）统一派发；`float lastTime/time` 与 double 累计的精度/区间须统一。
- 附件/绘制顺序时间轴：离散切换，受四个阈值（`eventThreshold` / `attachmentThreshold` / `drawOrderThreshold` / `alphaAttachmentThreshold`）控制；阈值方向与比较对象、以及关键帧 value 是 setup 相对增量/绝对/倍率须冻结（评审 RC-08/RC-14）；序列帧（sequence）首期由导入器展开为附件切换。

### 7.6 蒙皮网格与形变

- **非加权网格**：世界顶点 = 所属骨世界矩阵 × (绑定顶点 + 形变偏移)。
- **加权网格**：加载期把每顶点影响预转为「骨局部绑定坐标 + 权重」（避免运行期再乘逆绑定矩阵）；每帧 `M_i = W_i`（骨世界矩阵），`v_world = Σ w_i · (bindLocal_i · M_i)`（线性混合蒙皮）。
- 形变（deform）偏移在绑定/骨局部空间加到顶点后再蒙皮（按规范锁定，并做数值测试）；时间轴偏移与多轨混合按 add/replace 处理。
- 数据结构用扁平数组（SoA：`boneIndices[]`、`localXY[]`、`weights[]`、`deformXY[]`、`worldXY[]`），按影响数 1~4 展开快路径、>4 走通用循环；每插槽脏标记 + `poseVersion`，同一帧多处读取只重建一次。
- 每骨架维护 AABB 与可选 `SkeletonBounds`（点/多边形命中与编辑器拾取）；`PointAttachment` 提供 `ToWorld` 位置与朝向。
- LinkedMesh（P3）：指向父网格/父插槽，复用几何与权重、叠加自身形变与皮肤。

### 7.7 状态、混合与事件

- `SkeletalStateData`：默认混合时长 + 按（from, to）覆盖；`SkeletalAnimationState`：轨道数组（默认 1 条基础轨 + 按需叠加轨，索引 0 = 基础），API：`SetAnimation(name, loop)` / `AddAnimation(name, delay, loop)` / `AddEmptyAnimation` / `ClearTrack` / `ClearTracks` / `TimeScale` / `Update(dt)` / `Apply(skeleton)`。
- `SkeletonTrackEntry`：`animation / loop / delay / trackTime / timeScale / alpha / mixDuration / mixTime / blend（Setup/First/Replace/Add/Multiply）/ 四个阈值 / mixingFrom / listeners`。时间用 `double` 累计、采样时转 float；`Apply` 的 lastTime/time 至少应在单圈 `[0,duration)` 内避免精度丢失（评审 RC-09/RC-13）。
- 混合语义：
  - `Setup`：先把目标通道重置到 setup 再按 `alpha` 写值；`First`：直接写；`Replace`：当前值×(1−α)+期望值×α；`Add`：当前值 + 期望值×α（叠加轨后坐力/呼吸）；`Multiply` 视需求。
  - 交叉淡化：新 entry 以 `alpha = mixTime/mixDuration` 从当前姿态混合入场；出场 entry 继续推进并按 `1−α` 维持；混合按 `mixingFrom` 链递归向上，限制链深并防止自混合。
  - 事件/附件/绘制顺序阈值沿用 Spine 语义（事件阈值只对混合权重低于阈值期间抑制事件，附件/绘制顺序同理）。**评审注**：上列混合公式/阈值不是最终规格；需补 `alphaHold`/`interruptAlpha`、逐 timeline 的 First/Subsequent/Hold*、scale 符号混合、4 阈值方向与比较对象，并以 0/0.5/1 及阈值±ε 夹具锁定（评审 RC-08）。
- 事件派发：现有 Core `AnimationEvent` 只能携带单一 `ArgumentKind`/`Argument`，`TryFindMethod` 按方法名精确匹配（不读 Label）且反射派发有分配。**格式 v1 已冻结（[25A](25-skeletal-format-v1.md) §4.5）：事件键 = 目标回调方法名（如 `OnFootstep`），`int/float/string` 至多一个非默认；** `SkeletonEventDispatcher` 按此实现，不新增 payload/不改反射。告警按名去重、热重载安全；事件派发路径不纳入 0 B/frame（评审 RC-02/RC-09）。
- 与 `.asm` 状态机桥接（P3，**高风险跨模块改动**）：抽 `IAnimationClipHost` 时至少覆盖 `CurrentClipName`、`IsPlaying`、`NormalizedTime`、`HasClip`、`IsFading`、`PlaybackSpeed` 读写、`Play/CrossFade`、以及带 clip 名的 `Started/Completed/LoopCompleted/EventTriggered`，还要定义每个状态的 loop 策略（`.asm` 无 loop 字段，现由 `.anim` 的 LoopMode 决定）。`SceneStateMachineBinder` 需增加 Skeleton 分支（不能把骨架 ClipName 当 `.anim` 载入），并处理 `[DependsOn(typeof(Animator))]`；`.asm` 格式不改，既有状态机测试必须原样 PASS，且补“仅挂 SkeletonRenderer 的节点被 `.asm` 正向驱动”用例。评审建议拆为 P3b（默认暂定，待用户确认；见评审 Q4）。

### 7.8 组件 `SkeletonRenderer`

- 命名与声明：`StoneEngine.Skeletal.SkeletonRenderer : RenderableComponent<SkeletalMeshRenderer>, IRenderable<IRenderer>, IUpdatableSettings, IUpdatableDriver, ITimeScaleAware`，`[UniqueComponent]`。必须显式实现 `IRenderable<IRenderer>`（`IRenderable<T>` 不变，`RenderManager` 只收集 `IRenderable<IRenderer>`）；构造器必须设 `Layer = RenderLayer.Default; Visible = true;`（基类默认 null/false 会被收集器丢弃）。渲染器类叫 `SkeletalMeshRenderer`，避免同名。
- 检查器/场景字段（`[SceneProperty]`，分组 `Skeleton`）：
  - `SkeletonAsset`（`AssetType = ScenePropertyAssetType.Skeleton`，存资源名，如 `Characters/hero`）；
  - `SkinName`（默认 `default`）、`InitialAnimation`、`Loop`（默认 true）、`AutoPlay`（默认 true）、`TimeScale`（默认 1）、`Tint` / `Opacity`、`FlipX/FlipY`（可选；也可用节点负缩放）、`Filter`（继承图集 / Point / Linear）、`MaterialShader`（可选自定义 Shader，P3）、`UpdateOrder`；
  - 继承自 `RenderableComponent` 的 `Layer/Order/Depth/Visible` 直接生效。
- 运行时成员：`SkeletonData Data`、`Skeleton Skeleton`、`SkeletalAnimationState AnimationState`、`SkeletonAtlas Atlas`、`Play(name, loop)`、`CrossFade(name, duration)`、`SetAnimation`、`AddAnimation`、`SetSkin(name)`、`SetAttachment(slot, attachment)`、`SetSlotColor`、`FindBone(name)`、`BoneToWorld`、`EventTriggered` 事件、`ApplyPose()`/`Update(dt)`（手动步进模式）。
- 生命周期：
  - `InitializeCore` 时若资源管理器可用则尝试自行绑定（`Component.Initialize` 为显式接口实现，子类应覆写 `InitializeCore`）；场景装配后由 `SceneSkeletonBinder` 调 `Bind(rm)` 兜底（幂等，同 `SceneVideoBinder`）；
  - 绑定时：`rm.Load<SkeletonData>(assetName)` → 读 `SkeletonData.AtlasName` → `rm.Load<SkeletonAtlas>(atlas)` → 逐页 `rm.Load<Texture2D>(pageResourceName)`；资源释放必须放 `UnloadContentCore`（组件移除/节点销毁时框架调用；不能依赖 `Disposing`，既有 `VideoPlayer` 注释已说明 `RemoveComponent` 不保证 Dispose），按 ResourceManager 引用计数规则成对释放；
  - `IUpdatableDriver.Update` 推进 `state.Update(dt)` + `state.Apply(skeleton)`（编辑态与运行期一致，预览面板可设 `ManualTick` 接管）；基类 setter 已对 `Layer/Order/Depth/Visible` 调 `RenderManager.Invalidate`，`Tint/Filter/SkinName` 等影响绘制/合批的属性变更也须在 setter 触发 Invalidate 或实况重绑（基类没有 `RenderConfiguration`）；
  - 首次初始化时调用 `SkeletalRendererInstaller.EnsureInstalled(game)` 注册渲染器（双检锁 + 幂等，同 `ParticleRendererInstaller`）。

---

## 8. 渲染接入

### 8.1 与 `RenderManager` 的衔接

- `SkeletalMeshRenderer : IRenderer`，`CanRender` 判断 `GetMatchRendererType() == typeof(SkeletalMeshRenderer)`；`Render` 单对象直接转 `BatchRender`。
- 真实排序键：`Layer.Order` → `Order` →（`YSortEnabled` 且实现 `ITransform2DRenderable` 时）`WorldY` → 渲染器类型哈希 → 节点树收集前序；相机不是排序键。只有同一 Batch 层中连续同 `IRenderer` 且 `StencilMode` 未变才进一次 `BatchRender`；自定义层 `RegisterCustom` 默认 `ProcessMode=Single`，逐对象调 `Render` 而非 `BatchRender`。不要假设同层所有 `SkeletonRenderer` 同批。
- 相机与视差：读取 `input.ViewMatrix`（`layer.ApplyCameraTransform == true` 时作为视图矩阵；视差层已包含视差平移）与 `input.ProjectionMatrix`。**注意**：无相机时 `input.ProjectionMatrix` 为 `Identity`；`ApplyCameraTransform=false` 时主链仍可能下发带 Zoom 的矩阵，故“View=Identity + 视口正交投影”必须由骨架渲染器自行计算并忽略 input 矩阵。**矩阵约定**：行向量，顶点着色器 `pos * View * Projection`；实现后与同位置 `Sprite` 做像素对拍，锁定投影/翻转方向。
- `input.InputTexture != null` 时先用 `SpriteBatch` 把上游图层内容 blit 到当前 RT（`Immediate` 并在 finally 中 `End()`）；若 BatchRender 内自管 clipping 的 `StencilScope`，**blit 必须在任何模板 scope 之外**（否则带模板测试/写入污染），scope 在 try/finally 中释放，返回前断言 `StencilDepth == 0`；`SkeletonRenderer` 不应实现 `IStencilRenderable`（避免 RenderManager 外层 scope 与内部裁剪叠加）。
- 返回 `RenderInfo`：从 `GraphicsDevice.GetRenderTargets()` 取当前 RT；用 **7 参构造**保留上游 `InputTexture/OutputTarget/Camera/ViewMatrix/ProjectionMatrix/FrameIndex`（不要照抄 `SpriteRenderer` 的 4 参写法，它会丢 View/Projection/FrameIndex；GridRenderer 3 参还会丢 Camera；`StrictCameraPropagation` 只兜底 Camera）。

### 8.2 批次构建与提交

1. `BatchRender` 接收 `IEnumerable<IRenderable<IRenderer>>`：过滤不可见/未绑定/无页纹理项。
2. 对每个骨架：用节点世界变换（位置/旋转/缩放 × 骨架根 × Flip）把网格顶点变到世界空间坐标；生成顶点（位置、UV、RGBA tint）与索引；按绘制顺序记录「段」`Segment(Texture2D page, BlendMode blend, ClipState clip, Shader/Material override)`。
3. 仅合并**相邻**同键段（跨段合并会破坏骨架内部绘制顺序）；跨骨架按提交顺序续排，因此同页同混合模式的连续骨架自动并成 1 次 draw call。
4. 提交（P1 首版）：每个段 `Effects[].CurrentTechnique.Passes[0].Apply()` + `GraphicsDevice.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, vertexArray, vbOffset, vertexCount, indexArray, ibOffset, primitiveCount)`。
   优化（P4）：`DynamicVertexBuffer`/`DynamicIndexBuffer` 容量按高水位缓存复用，`SetData` 只写追加区间；小段保持用户数组直传。顶点/索引暂存数组按设备静态复用，禁止每帧 new。
5. GPU 状态设置/还原包在 `try/finally`：`BlendState`、`SamplerState`（按段/图集过滤）、`RasterizerState = CullNone`、`DepthStencilState`（默认沿用 `EffectiveDepthStencilState`，裁剪段走 `StencilScope`）；**不得把 `SpriteBatch.Begin/End` 留在打开状态**（引擎文档已记录 `DrawUserPrimitives` 与未结束批次混用会破坏批次状态）。
6. 统计字段（供 Profiler/Debug）：`LastFrameSkeletons / Vertices / Triangles / Segments / DrawCalls / RebuiltMeshes`。

### 8.3 顶点格式、Shader 与混合

- `SkeletalVertex : IVertexType`：`Vector3 Position`（世界坐标，z=0）、`Vector2 TexCoord`、`Color Color`（直通 alpha tint）。P3 双色染色追加 `Color DarkColor`（单独顶点声明/着色器变体或统一结构）。
- 顶点声明手动构造（Position/Color/TextureCoordinate 布局对齐 MonoGame `VertexPositionColorTexture` 语义），支持 `IVertexType` 直接传 `DrawUserIndexedPrimitives`。
- 内置 `skeletal.fx`（随模块嵌入）：
  - VS：`o.Position = mul(float4(pos, 1), View); o.Position = mul(o.Position, Projection);`（或合并矩阵常量，实现期与引擎行向量约定对齐并测试）；
  - PS：`tex = tex2D(MainTex, uv)`；`rgb = tex.rgb * Tint.rgb`，`a = tex.a * Tint.a`（直通 alpha，与引擎 `SpriteRenderer` 默认 `BlendState.NonPremultiplied` 一致）；
  - 混合模式分支（`float BlendMode`）：Normal（直通输出 + `NonPremultiplied`）、Additive（输出预乘 `rgb*a` + 自定义 `One/One` 混合状态）、Multiply/Screen（对应混合状态，必要时预乘/反预乘）；每种模式在像素测试里对参考图取样验证；
  - 双色染色（P3）：`rgb = tex.rgb * lerp(Dark.rgb, Light.rgb, tex.r)`（Spine `SpineEffect` 同思路的常规两色染色；不追求与官方逐比特一致，以本引擎规范为准）。
- 采样器：图集 `filter` 优先；未指定时跟随引擎默认（`PointClamp`）；必要时按「连续同采样器」分段（同 `SpriteRenderer.BatchRender` 现有实现）。

### 8.4 裁剪附件（Clipping，P3）

- 模板前提已存在于引擎：默认世界层 RT 是 `Depth24`（不是 `DepthFormat.None`），`RenderingSettings.StencilEnabled`（默认 false）会选 `LdrChainStencil`/`Depth24Stencil8`，设备不支持时会降级。`StencilScope`/`StencilStates` 目前只有单一 Reference=1 的 Write/Test/Erase，无嵌套引用计数，因此首期仅支持单级 clipping（不支持嵌套与 inverse）；多级裁剪需先扩展模板状态。开启 `StencilEnabled` 且模板可用时按裁剪覆盖链绘制；关闭/不支持时**一次告警 + 跳过裁剪**（按未裁剪绘制）并在调试叠加标红，不能静默画错；补开/关两态像素验收。
- 复用现有 `RenderingSettings.StencilEnabled`（无需新造开关；默认关闭意味着开箱 clipping 不生效，需在文档/检查器提示）。

### 8.5 与 2D 灯光/后处理的关系

骨架绘制进世界层 RT，天然参与现有后处理链与呈现；逐附件法线贴图/自发光、被 `Light2DRenderer` 逐像素采样不在 v1 范围（后续若需要，可由导入工具烘焙图集法线页并扩展 shader）。

---

## 9. 引擎集成点清单（按现有代码接线点逐一核对）

| 文件 / 工程 | 改动 |
|---|---|
| `src/Engine/StoneEngine.Core/EngineModuleCatalog.cs` | 新增 `EngineModuleIds.Skeletal = "skeletal"`；条目插在 `animation` 之后、`save` 之前（加载顺序依赖先于依赖方），显示名「骨骼动画」、程序集 `StoneEngine.Skeletal`、可选、`Dependencies = [animation]`、`IEngineModule.Order` 建议 35（> animation 30、< particles 40）；`CatalogVersion` **3 → 4**（当前已是 3；总数 13 → 14、可选 10 → 11）。 |
| `src/Engine/StoneEngine.Core/ScenePropertyInfo.cs` | `ScenePropertyAssetType` 末尾追加 `Skeleton`；同时补 `InspectorPanel` 下拉分支（见下）。 |
| `src/Engine/StoneEngine.Skeletal/`（新） | csproj（显式 refs：Core、StoneEngine、Rendering、Resources、SceneAssets、Animation；Import `StoneEngine.Shaders` 的 props+targets 并设 `EngineBuiltin`，嵌入 `shaders_sources/skeletal.mgfxo`）；模块自注册 `SkeletalEngineModule`（`OnResourceManagerInitializing` 注册 **两个**别名与 **两个**加载器：`SkeletonData`/`SkeletonAtlas` 的 `IAssetLoader<T>` 实例；`OnSceneInitialized` 调 `SceneSkeletonBinder.Bind`）；`SkeletalModuleBootstrap.EnsureRegistered()`；P0 先提供可编译的 `SkeletonData`/`SkeletonAtlas` 占位类型。 |
| `src/Engine/StoneEngine.sln` | 加入新工程（GUID/配置）。`src/Editor/StoneEngine.Editor.sln` 实际仅 Editor + Editor.SelfCheck 两工程，**不需要**加入 Skeletal（Video 也不在其中）；Editor/SelfCheck 由 ProjectReference 带入。 |
| `src/Engine/StoneEngine.Player/StoneEngine.Player.csproj`、`src/Editor/StoneEngine.Editor/StoneEngine.Editor.csproj`、SelfCheck 工程 | 按 `StoneEngine.Video` 的相同位置追加 `ProjectReference`（保证 DLL 进入输出/扫描/自检宿主） |
| `src/Editor/StoneEngine.Editor/EditorApp.cs` | `ModuleGroupNameOf` 增加「骨骼动画」；**`ModuleGroupOrder` 定长数组扩容并插入该组**（当前 13 项，仅改 Name 会排到末尾）；构造函数 `SkeletalModuleBootstrap.EnsureRegistered()`；`OnInitialize` 里 `Scan(typeof(SkeletonRenderer).Assembly)`；SelfCheck 的 `mustHave` 补组件；补齐 Video 引用点（EditorApp 构造/Scan 已有先例）。 |
| `src/Editor/StoneEngine.Editor/Scenes/EditorScene.cs` | 在 `SceneVideoBinder.Bind(...)` 旁调用 `SceneSkeletonBinder.Bind(Game, this, bindWarnings)` |
| `src/Editor/StoneEngine.Editor/Data/AssetCatalog.cs` | `AssetKind` 在 `Other` 之前追加 `Skeleton`、`SkeletonAtlas`；集合 `Skeletons`、`SkeletonAtlases`；`AssetsOf` 两分支；重名冲突约束见 §6/评审 B03。 |
| `src/Editor/StoneEngine.Editor/Data/AssetKindRegistry.cs` | `RuntimeType` / `ManifestType` 映射 `SkeletonData` / `SkeletonAtlas`；扩展名 `.skel`、`.skelb` → `Skeleton`，`.skatlas` → `SkeletonAtlas`；`_extensionOrder` 同步补齐（`ValidateConsistency` 自检） |
| `src/Editor/StoneEngine.Editor/Data/AssetEditorRegistry.cs` | P0 只加 `ToAssetKind` 映射；`Capabilities` 语义是「可编辑并保存」，P4 的只读预览不要直接登记为可编辑能力，需单独只读路由（团队决定：P0 仅 ToAssetKind，Caps 留 P4 前置；详见 editor-save 底稿）。 |
| `src/Editor/StoneEngine.Editor/UI/EditorUi.cs` | 注册 `SkeletonViewerPanel` 的打开动作；新增面板文件 `UI/SkeletonViewerPanel.cs`；检查器节点分组/下拉（资产选择复用现有 `AssetType` 下拉通路）；「导入 Spine JSON」菜单 |
| `src/Editor/StoneEngine.Editor/Play/HeadlessBuild.cs` 等 | `HeadlessBuild.CreateRegistry()` 加入 `typeof(SkeletonRenderer).Assembly`（否则无头预检扫不到组件/资产引用）；`AssetDependencyGraph` 增加 `.skel/.skatlas` 依赖闭包（见下）。 |
| `tools/StoneEngine.ConsoleVerify/Program.cs`、新增 `SkeletalTests.cs` | 新增 `SKEL` 段/`SKEL_ALL_PASS`；`EM02` 可选模块 10 → 11 并加 `skeletal`；**`MB12` 的 `biExcluded.Count == 9` → 10**；`MbCreateHost` 假宿主 libs 加 `StoneEngine.Skeletal`；`MB08/MB16/MB36` 名单与排除断言补 Skeletal；新增 MBS1–MBS5 启用裁剪回归（仿 MBV1–MBV5）；ConsoleVerify 增加参数解析与失败退出码（供 `--bench`）。 |
| `tools/StoneEngine.SpineImport/`（新） | 转换器 + 黄金夹具测试 |
| `StoneEngine.Save`（P3） | 按评审推荐/暂定：`Save.Dependencies` 加 `skeletal`（闭包可选 7 → 8、总有效模块 10 → 11）；`Save.csproj` 引用 Skeletal；`SaveSystemInitializer.cs` 与 **`tools/StoneEngine.Scaffold/Program.cs:171-178` 手抄参与者清单**同步加 `SkeletalSaveRegistration.CreateParticipants()`；若改选严格 opt-in 则必须改反射/条件登记（不是零成本）。 |
| 文档 | 本文件、`docs/CodeWiki/README.md` 与根 `README.md` 的索引（25 已收录，不要重复）、根 README 特性/目录/模块计数、`CHANGELOG.md`；并同步 `docs/CodeWiki/21-engine-module-config.md`（可选 10→11、Save 闭包 6→7/7→8、向导计数）、`22-secure-packaging.md`（10 个可选）、`07-animation.md`/`13-save-system.md`/`14-resources.md`/`15-editor.md`/`12-tools.md` 相关数字与流程。 |

> 注：`SceneSkeletonBinder` 放在 `StoneEngine.Skeletal` 程序集但保留 `StoneEngine.SceneAssets` 命名空间（与 Animation/Video 一致），`SceneAssetScene` 通过 `EngineModuleRegistry.OnSceneInitialized` 回调到达它，核心/必要模块不产生对可选模块的编译依赖。

> **评审补充的必需接线点（2026-12-19，§9 原表遗漏；完整证据见评审报告与各原始报告）**：
> 1. **三处 `InternalsVisibleTo`**：`StoneEngine.Core/UpdateContracts.cs`（`IUpdatableDriver` 为 internal）、`StoneEngine/AssemblyInfo.cs`（`Node.Components/Children` internal；`SceneSkeletonBinder` 需要）、`StoneEngine.Rendering/AssemblyInfo.cs`（`RenderManager.Renderers` internal；installer 需要）。缺任一 → CS0122/CS0246。
> 2. **资产命名冲突**：`AssetCatalog.Name` 去扩展名 + `ResourceManager` 以 name 单键注册 + `Load<T>` 类型校验 ⇒ `hero.skel` 与 `hero.skatlas` 不能同名。暂定约定（待用户确认）：`hero.skel`（资源名 `Characters/hero`）+ `hero.atlas.skatlas`（资源名 `Characters/hero.atlas`）+ 纹理页 `hero_tex.png`（资源名 `Characters/hero_tex`），`skeleton.atlas = "Characters/hero.atlas"`。
> 3. **无头/编辑器接线**：`InspectorPanel` 的资产下拉 switch（`ScenePropertyAssetType.Skeleton` → `Catalog.Skeletons`）；`EditorApp.NodeOps` 实况修改 `SkeletonAsset/SkinName` 后的重绑（或 setter 自绑）；`ContentPanel` 双击/菜单打开预览；`EditorFileIconCatalog` 的 `.skel/.skelb/.skatlas` 图标/徽标；`SceneProjectGame.DumpRenderProbe` 加骨骼/段/draw call 统计；`ConsoleVerify` 的 `--bench`、像素对比工具与 `GC.GetAllocatedBytesForCurrentThread` 断言均为新增交付。
> 4. **裁剪依赖**：`AssetDependencyGraph` 目前只闭包 `.anim/.asm/.sepa/.setmx`，开启 `PruneUnusedAssets`（默认 false）会删 `.skatlas` 与页 PNG；须沿 `.skel → atlas 名 → .skatlas → 页名 → Texture2D` 解析并加断言。
> 5. **构建/Assertions**：`ConsoleVerify` 目前恒 exit 0（有 FAIL 也 0）；新增 `--bench` 必须显式设置失败退出码并打印 `SKELBENCH_ALL_PASS/FAILED`，门禁需解析 `^FAIL ` 标记。
> 6. **阶段重定义（待用户确认）**：`.skelb` 读写 P4；P0 是否先登记 `.skelb` 扩展名需定策略；P3 建议拆 P3a/P3b（`.asm` 桥接独立）。

---

## 10. 编辑器与调试工作流

1. **制作管线**：Spine 4.x 做绑定/动画/网格/IK → 导出 **Binary `.skel`**（或旧 JSON）+ Atlas + PNG → 编辑器「导入 Spine 数据…」或命令行 `StoneEngine.SpineImport` → 自动转内部 `.skel` + `.skatlas` + 报告 → 资源面板可见内部缓存资产（带格式徽标）。**用户只需维护 Spine 导出源，不做骨骼编辑、不维护 `.spine` 工程文件；见 [29](29-spine-binary-import.md)。**
2. **场景使用**：给节点添加 `SkeletonRenderer` → 检查器选 `SkeletonAsset` / `SkinName` / `InitialAnimation` / `Loop` / `AutoPlay` / `Tint` → 视口即时显示（编辑器内直接播放预览）。
3. **骨骼预览面板**（`AssetEditorRegistry` 的「骨骼预览面板」）：
   - 左：动画列表（时长/循环）、皮肤下拉、插槽与附件列表、事件列表；
   - 中：离屏预览或复用视口（播放/暂停/倍速/循环、时间轴拖动）；
   - 右/底：骨骼树（局部变换只读）、当前动画事件标记、调试叠加开关（骨骼轴/关节、相连线、包围盒、网格线框、IK 目标/连线、路径采样点）；
   - P4 先做只读预览与拖动（不保存关键帧）；完整骨骼/时间轴创作放到 P5 之后评估。
4. **运行时调试**：世界空间 `DebugDraw` 叠层显示所有 `SkeletonRenderer` 的骨骼（含未选中的可选开关）；选中节点时显示层级连接与 IK/path 目标；Profiler 显示 `SkeletalMeshRenderer` 统计（骨架数/顶点/三角形/段/draw call/重建数）。
5. **脚本用法示例**：

```csharp
var sk = node.GetComponent<StoneEngine.Skeletal.SkeletonRenderer>();
sk.Play("run", loop: true);
sk.CrossFade("attack", 0.12f);
sk.SetSkin("armored");
sk.SetAttachment("weapon", "sword");
sk.AddAnimation("idle", 0f, loop: true);

// 同节点脚本方法（[EventCallback]，0 参或 AnimationEvent / string / int / float / Node 单参）
// 事件契约（25A v1）：事件键 = 目标回调方法名（此例 OnFootstep）；反射按方法名精确匹配、不读 Label；
// int/float/string 至多一个非默认。事件契约已冻结，不再是 footstep → OnFootstep 的旧示例。
[EventCallback(Label = "脚步音效")]
public void OnFootstep(AnimationEvent e) => PlaySfx("step");
```

---

## 11. 存档与脚本 API

- 存档（P3）：`SkeletonRendererSaveParticipant` 保存 `SkeletonAsset` 资源名、`SkinName`、各轨道的动画名/轨道时间/循环/倍速、附件覆盖/插槽色覆写；**不存** `SkeletonData`/图集/纹理，读档后按名重新装载并 `Seek` 到保存时间（`Seek` 必须进入公共 API）。不保存交叉淡化中间态（沿用 `AnimatorSaveParticipant` 先例）；物理偏移默认重置（可选保存）。还需定义：`SaveOrder`（避免与 Animator 160 / TrackPlayer 161 / 状态机 162 / Tween 163 冲突）、未绑定态 `OnLoad` 的 pending 应用、`.asm` 驱动时与状态机的恢复优先级（评审 editor-save §4/§5）。
- 依赖闭包取舍：**评审推荐并暂按 A 方案**——把 `skeletal` 加进 `Save.Dependencies` 与 `Save.csproj` 引用，`SaveSystemInitializer` 与 `Scaffold verify-save` 的参与者清单同步登记；代价是启用 `save` 的工程自动带 `skeletal`（可选模块 7→8、有效模块 10→11）。文档原“只引用程序集、不加依赖”不是零成本备选：裁剪后的 save-only 工程会缺 `StoneEngine.Skeletal.dll`，调用 `CreateParticipants` 将抛异常；若保留 DLL 又会经 `ModuleInitializer` 绕过 `EngineModuleHost` 隔离。若要严格 opt-in，必须改反射/懒加载+门禁（评审 Q2，待用户确认；未答复暂按推荐 A）。
- 脚本 API：只暴露稳定入口（`SkeletonRenderer` 的播放/换肤/附件/事件、`Skeleton`/`Bone` 的只读访问与 `ToWorld/ToLocal`、`IkChainSolver` 工具）；内部求解器/缓冲区类型不进入公共面，避免 API 膨胀与文档生成噪音。模块启用后脚本工程由 `EngineModuleCatalog.GetScriptAssemblies` + 约定的 `src\Engine\<AssemblyName>\<AssemblyName>.csproj` 自动生成引用并进入 Roslyn scope（`ProjectRelativePath` 实际未被脚本生成器调用）；`ScriptApiDocGen` 若保留为承诺，需在 P1/P3 交付与验收中列明（当前无阶段条目）。

---

## 12. 性能目标与验收口径

预算以 **Release / x64 桌面** 基准为准，由 `ConsoleVerify --bench` 实测打印，超预算即失败。**评审注（2026-12-19，历史）**：立项时 `--bench`/GC 断言/像素 diff 等设施不存在，三处口径冲突（300 角色 vs 30µs、16KB vs SoA、0B/frame）待 Q5 重定。**Round 9 终局（2026-12-20，lead 裁决，已落 `bench-release-4/5.log`）**：`--bench` Release **`SKELBENCH_SUMMARY pass=9 fail=0 blocked=1 → SKELBENCH_ALL_PASS`、exit 0**；**H4/D3 口径** = ① 300×48 骨**无网格** ≤4ms（SKELB04 实测 0.818ms/PASS）；② `SKELB04B` 300×(48 骨+1024v weighted mesh+deform) **信息项、无预算**（release-4 7.554ms / release-5 8.957ms；H4 冲突未定稿，**不参与 PASS/FAIL**）；③ 16KB 实例口径 = **仅 Skeleton 运行时**（SKELB07 实测 **15156B/16384B PASS**；不含 `SkeletalAnimationState`/transform 缓冲；原 18,880B 理论假设含 worldXY+deformXY 不适用）；④ `SKELB06G` GPU draw call **BLOCKED**（无头仅 headless 1 段≤2 证据；GPU 人工）；⑤ `SKELB09` = **run7 证据校验 PASS**（avgFps 61.94/24.1MB/300/shared=true；F3/Profiler 人工仍 pending）。详见 [实施验收 §19](reviews/25-skeletal-animation/implementation-status.md) 与 [06-verification](reviews/25-skeletal-animation/06-verification.md)。

| 指标 | 预算（上限） | 测量方式 |
|---|---|---|
| 数据加载 | 200KB `.skel` JSON 解析 + 构建 < 15 ms | 计时夹具（预热后中位数） |
| 单骨架 Update（64 骨 + 2 IK + 1 Transform + 1 Path，无网格） | ≤ 20 μs | 循环 10k 次 `Stopwatch`，含约束与世界矩阵 |
| 加权网格重建（1024 顶点 × ≤4 影响） | ≤ 30 μs / 骨架 | 同上 |
| 300 个 48 骨角色同屏（单图集，**无网格**，H4 裁决）CPU 合计 | ≤ 4 ms / 帧；**SKELB04 实测 0.818ms（release-5）/0.528ms（release-4）PASS** | 无头逻辑基准（只算 Update+Apply+World，含约束）；N=31 中位；固定 fixture；`bench-release-4/5.log` |
| 300×(48 骨+1024v weighted mesh+deform)（`SKELB04B`） | **信息项、无预算**（H4 冲突未定稿；**不参与 PASS/FAIL**；实测 release-4 7.554ms / release-5 8.957ms） | `--bench` 输出 `BENCHINFO SKELB04B`；不按 4ms 判失败，也不宣称达标 |
| 稳态分配 | **0 B / frame**（600 帧 `GC.GetAllocatedBytesForCurrentThread()` 差为 0；**仅 Skeleton 内核**：state.Update/Apply→约束→世界→顶点装配；不含 NodeTree、事件反射、日志、字符串） | 无头回归断言；热路径禁止 LINQ/闭包/new 数组；`Node.Update` 每节点 new IComponent[] 与事件反射会破整帧 0B |
| GPU 提交 | 同图集、同混合模式的连续骨架合并为 1 段；整屏示例 ≤ 2 draw call（300 骨架单页单 blend + 1 Sprite 背景） | **SKELB06 headless 1 段 ≤2 PASS**（300 骨架追加到同帧缓冲）；**SKELB06G GPU draw call BLOCKED**（无头无 GPU batch；整屏 ≤2 与 Player probe 未测 → GPU 人工） |
| 实例内存 | `SkeletonData` 跨 100 实例共享 1 份；**≤16KB = Skeleton 运行时逻辑状态**（Round 9 裁决）：**SKELB07 实测 15156B/16384B PASS**（仅 Skeleton runtime，不含 `SkeletalAnimationState`/transform 缓冲；原 18,880B（含 worldXY+deformXY）理论假设不适用） | `GC.GetTotalMemory(true)` delta/100 实例，3 轮中位；`ReferenceEquals(Data)`/共享 Data=1 |
| 物理约束子步 | 每帧 ≤ 4 × (1/120s) 子步；30/60/144Hz 终态误差 ≤ 1e-2（**须先定对齐协议/基准**；原 h=1/120 + 最多 4 步与 30Hz 帧抖动 / “帧率一致”冲突，见 RC-06） | 确定性回归测试；固定 1.0s / 120 子步对比，记录丢步计数 |
| 压力场景 | `templates/SkeletalDemo` 300 骨架 60 FPS，托管内存 < 250 MB | **run7（重建后新包）：avgFps=61.94 / windows 69.19,58.58,61.68,60.08 / peakManagedMB=24.1 / active=300 / shared=true / result=PASS**；run6=62.49（修前包）；run1–5 共享负载 avgFps 29–51 FAIL 留档；`evidence/run7.*`；**F3/Profiler 人工复核 pending**；WorkingSet 349.2MB 非 250MB 托管预算 |

> **基准协议（评审建议，`SKELB01–09` 详见 `docs/CodeWiki/reviews/25-skeletal-animation/06-verification.md` §3）**：Release / x64；固定机器与 fixture（断言骨/顶点/约束数防“空跑”）；预热后 N=31 取中位并打印原始样本；通过 `ConsoleVerify --bench` 输出 `BENCH ... PASS/FAIL`，失败显式非零退出并打印 `SKELBENCH_FAILED`；禁止把 exit 0 当唯一判据（现有 ConsoleVerify 有 FAIL 仍 exit 0）。`--bench`、像素 diff、`--probe` 骨骼统计和运行期 FPS/内存采集均需新增，不是既有能力（历史）。**Round 9 现状**：`--bench` 已实现并 `SKELBENCH_ALL_PASS`（pass=9/fail=0/blocked=1）；SKELB09 改为读取 run7 evidence（F3/Profiler 人工 pending）；像素 diff 仍人工。

---

## 13. 阶段拆分（每阶段独立可构建、可验证）

每阶段收尾统一执行：`dotnet build src/Engine/StoneEngine.sln -c Debug` + `dotnet build src/Editor/StoneEngine.Editor.sln -c Debug`（含 SelfCheck 工程）→ `StoneEngine.Scaffold verify-save` → 对应 ConsoleVerify 段 `*_ALL_PASS` → 更新文档与 `CHANGELOG.md` → 记忆归档。任何一阶段不得让既有回归退化为 FAIL。**评审基线实测（2026-12-19）**：两套解决方案构建与 `verify-save` PASS；但 ConsoleVerify 有 5 条 `SCRIPTDOC_FAILED=5`（模板目录被工作树删除），Editor `--selfcheck` 在虚拟分辨率断言处崩溃（54 PASS 后 exit -532462766）。须由模板/断言负责人修复或书面豁免，并以“FAIL 集合不扩大 + SKEL 段 + 全 PASS（修复后）”为准；ConsoleVerify 有 FAIL 仍 exit 0，门禁必须解析 `^FAIL ` 与 `*_ALL_PASS`。

### P0 模块地基（最小、可回滚）

- 交付：`StoneEngine.Skeletal` 工程骨架 + `EngineModuleCatalog` 条目/版本 **4**（当前已为 3）+ 三处 `InternalsVisibleTo` + 显式 `IRenderable<IRenderer>` 且构造器设 `Layer/Visible` 的 `SkeletonRenderer` 空组件 + 别名/加载器空实现 + `EditorApp` 引导/扫描/分组（含 `ModuleGroupOrder`）+ `InspectorPanel` 下拉 + `HeadlessBuild.CreateRegistry` + 资产种类（`.skel/.skatlas`；`.skelb` 先登记扩展名、loader 明确报“P4 才支持”或暂缓登记，需在 P0 前定策略）分类 + 解决方案/项目引用/Player/Editor/SelfCheck/ConsoleVerify 接线 + `EngineModule.Skeletal.cs` 自注册 + `AssetDependencyGraph` 的 `.skel/.skatlas` 闭包 + `ConsoleVerify` 新 `SKEL` 段（`SKEL00` 模块注册/闭包断言、`EM02` 10→11、**`MB12` 9→10**、`MbCreateHost`/`MB08`/`MB16`/`MB36` 补 `StoneEngine.Skeletal`、新增 `MBS1–MBS5`）+ `verify-save`。
- 验收：两套解决方案构建 0 error；`verify-save` PASS；`EM02`/模块闭包与 MBS 裁剪断言 PASS；**显式** `EnabledModules` 未含 `skeletal`（且未启用依赖它的 `save`）的工程 DLL/资源/脚本引用集合不变（CatalogVersion 3→4 导致构建缓存签名重建属预期）；legacy `EnabledModules=null` 按既有语义自动包含 `skeletal`；`skeletal` 工程启用时脚本工程引用与模块裁剪断言 PASS；基线 H1/H2 已修复或书面豁免，无新增 FAIL。

### P1 运行时内核 + Region 渲染闭环（MVP）

- 交付：`Affine2D`/继承模式/分解；`SkeletonData` 读取 `.skel`（bones/slots/skins/region/events/骨骼与插槽基础时间轴/linear+stepped+Bezier 曲线）；`Skeleton`/`Bone`/`Slot`/`RegionAttachment`；`SkeletalAnimationState` 单轨（play/loop/once、时间累积、事件队列）；`SkeletonRenderer` 绑定/播放 + `SkeletalMeshRenderer`（`DrawUserIndexedPrimitives`+`skeletal.fx` 单色 tint、纹理页分段、图层/相机/InputTexture blit/RT 返回、状态还原）；`SceneSkeletonBinder`；`SkeletalRendererInstaller`；`ConsoleVerify` 数学/曲线/时间轴/绑定/顶点生成断言（`SKEL01–SKEL12`）。
- 验收：手写 2 骨 2 Region 夹具在编辑器视口与 Player 中按关键帧动起来；`--shot/--probe` 像素对拍（与同位置 `Sprite` 的位移/旋转/缩放/翻转/alpha 对齐，误差 ≤ 1px/1 色阶；像素 diff 工具当前不存在，须新增；见评审验证报告）；单骨架稳态 0 分配（仅 Skeleton 内核）；既有测试在基线修复/豁免后无新增 FAIL。

### P2 网格蒙皮、约束、皮肤与多轨混合

- 交付：`MeshAttachment`（非加权/加权/形变）与 `MeshDeformer`；`PointAttachment`/`BoundingBoxAttachment`；Skin 换肤与 mix-and-match；IK（1/2 骨解析 + stretch/compress/uniform/softness/mix）、Transform、Path 求解器与 `IkChainSolver`(FABRIK/CCD)；`Transform`/`Ik`/`Path` 约束时间轴与约束 `updateOrder`；`DrawOrder`/`Deform`/完整插槽时间轴；多轨 `SkeletalAnimationState`（交叉淡化、队列、混合模式、阈值、事件跨循环）；`SkeletalAnimationState` 与 `AnimationStateMachine` 的差异以测试锁定；最小版 `StoneEngine.SpineImport`（region/mesh/约束/基础时间轴）+ 4.x 黄金夹具；像素对拍扩展（加权变形/裁剪前的绘制顺序/换肤）。
- 验收：**自编 4.x 结构夹具**（不要求真实 Spine 导出/商业素材）中 idle/run/attack + IK 脚 + 加权网格正确播放；`SKEL13–SKEL30` PASS（IK 数值容差 1e-3、Path 采样对照参考点、混合权重/队列/事件边界、权重网格与 CPU 参考实现一致、0 分配）；既有 Animation 模块测试无新增 FAIL。

### P3 物理约束、裁剪、混合模式、状态机桥接、存档与完整导入

> **评审建议（暂定，待用户确认）**：本阶段同时含 9 大块、且 `.asm` 桥接牵动 Animation 的组件/Binder/事件/loop；建议拆为 **P3a**（Physics、Clipping、混合/双色、EventDispatcher、存档、完整导入、导入菜单）与 **P3b**（`IAnimationClipHost` + `.asm` 桥接，独立正向验收）。若不拆，须为桥接单列里程碑与回归预算。

- 交付：`PhysicsConstraint`（固定子步 + 惯性/重力/风 + 可选渲染插值 + 确定性测试）+ 物理时间轴；Clipping（模板可用时启用、不可用降级告警）与 `StencilScope` 接线；`skeletal.fx` 全混合模式（Additive/Multiply/Screen）与双色染色；`IAnimationClipHost` 抽取 + `.asm` 状态机驱动骨架；`SkeletonEventDispatcher` + `[EventCallback]` 端到端；存档参与者与读档恢复；`StoneEngine.SpineImport` 完整附件/曲线覆盖与报告；编辑器导入菜单；模块构建/裁剪回归（`MBV` 同款）；`SKEL_ALL_PASS`。
- 验收：`Animation` 既有状态机/事件/存档测试逐条 PASS（桥接零回归）；**新增正向验收：仅挂 `SkeletonRenderer` 的节点被 `.asm` 状态机驱动**（初始状态/参数过渡/ExitTime/生命周期事件/loop 策略）；物理约束 30/60/144Hz 确定性断言 PASS（先定对齐协议）；Clipping 开/关两态像素与降级告警验收；`[EventCallback]` 端到端（0/1 参、白名单、去重告警、热重载）；混合模式像素取样与参考色一致；存读档后轨道时间/皮肤/附件一致；启用 `skeletal` 的三包构建/模块裁剪测试 PASS；`verify-save` PASS。

### P4 编辑器工作流、二进制与性能收尾

- 交付：`SkeletonViewerPanel`（动画列表/皮肤/插槽/时间轴拖动/播放控制/事件标记/调试叠加开关）+ `AssetEditorRegistry` 路由 + 自检；选中节点骨骼层级/IK 目标/网格线框 `DebugDraw` 叠加；检查器分组完善；`.skelb` 读写与加载器选择；`DynamicVertexBuffer/IndexBuffer` 复用与顶点批处理优化；`templates/SkeletalDemo`（演示 + 300 骨架压力场景）；`ConsoleVerify --bench` 性能断言与报告；文档/CHANGELOG/README 索引更新。
- 验收：编辑器自检 PASS（面板打开/切换/拖动/路由；先修复/豁免基线 H2）；`.skelb` 往返一致；§12 全部预算按修订口径达标并打印实测（`--bench` 需先新增）；压力场景 60 FPS / 托管内存 < 250 MB（运行时采集 + F3/Profiler 人工复核）；全量回归（两套解决方案构建 + `verify-save` + 所有 ConsoleVerify 段 + Editor SelfCheck）PASS（基线 H1/H2 须先解决或书面豁免）。

### P5 之后（评估，不纳入本轮承诺）

- 引擎内骨骼/关键帧轻量编辑与保存；DragonBones 导入；Path 附件完整编辑器可视化；逐附件法线贴图/自发光；序列帧/事件音效辅助工具。

---

## 14. 风险与对策

| 风险 | 影响 | 对策 |
|---|---|---|
| **运行时许可红线**：误用 Spine/第三方运行时 | 违反用户硬约束、引擎分发受许可约束 | **纯自研硬约束**：不接入、不 vendor、不复制任何官方/第三方运行时或绑定；不新增运行时 NuGet；测试只用自编夹具，不依赖真实 Spine 导出/商业素材；评审/实现/验收均以“能不用 Spine 运行时”为前提 |
| **坐标系/矩阵约定**：Y 向下、行向量、投影矩阵不一致 | 渲染镜像/缩放错位、旋转方向反 | 导入器统一翻转 Y 与角度；矩阵运算层单测；与 `Sprite` 做像素对拍锁定 |
| **渲染状态互相污染**：`SpriteBatch` 批次与 `DrawUserIndexedPrimitives` 混用 | 后续精灵/图层花屏 | 自定义渲染器独立批处理；`try/finally` 还原 Blend/Depth/Raster/Sampler；`InputTexture` blit 用 Immediate 且 `End()`；自检覆盖前后图层 |
| **Clipping 前提**：默认 `StencilEnabled=false`，RT 默认 `Depth24`；`StencilStates` 仅单级 Reference=1 | Clipping 默认不生效；嵌套/inverse 画错 | 复用现有 `RenderingSettings.StencilEnabled`（默认关）与 `StencilScope`；BatchRender 内按段自管 scope，blit 在 scope 外；首期仅单级、不支持 inverse；关闭/不支持时一次告警+跳过并标红；两态像素验收 |
| **逐帧分配陷阱**：LINQ、闭包、字符串查找、数组 new | GC 抖动，破坏 60FPS/内存基线 | 加载期预解析名称→索引；热路径 `for` + 池化缓冲；ConsoleVerify 0 分配断言 |
| **状态机桥接回归**：桥接牵动 `AnimationStateMachineComponent`、`SceneStateMachineBinder`、事件与 loop 语义（非纯抽接口） | 既有 `.anim` 状态机失效，或骨架状态机不工作 | 扩展 `IAnimationClipHost` 覆盖归一化时间、HasClip/IsFading、速率读写、四类生命周期事件；补 Binder 分支与 loop 策略；加仅挂骨架的正向用例；既有 Animation 回归全 PASS；建议拆 P3b（评审 Q4） |
| **物理/帧率确定性**：可变 dt 下弹簧发散或抖动；`h=1/120`+最多 4 步与 30Hz 帧抖动 | 高刷/低刷表现不一致、丢步 | 明确自研物理；冻结 30/60/144Hz 对齐协议与终态度量；提高步数上限或保留余量；可选渲染插值用骨架自持残差，不改逻辑状态 |
| **导入覆盖不足**：Spine 4.x 版本差异与高级特性 | 美术资产导入后缺件 | 转换报告显式列出有损/不支持项；每版本黄金夹具；`sequence`/`linkedmesh` 分层支持 |
| **模块闭包膨胀**：加入 Save/Editor 依赖链 | 未用骨骼的项目体积变大 | `skeletal` 不进入必要模块；Save 闭包取舍评审确认；构建裁剪断言保证未启用工程不含 DLL |
| **长时间循环精度** | 轨道时间 float 漂移导致事件偏移 | 轨道时间用 `double` 累计，事件按区间比较 |
| **资产重名**：`.skel`/`.skatlas`/PNG 同 stem；`ResourceManager` 单键+类型校验 | `Load<T>` 抛异常、资源丢失 | 定死命名约定（暂定 `hero.skel` + `hero.atlas.skatlas` + `hero_tex.png`），跨 `.skel/.skatlas/导入器/夹具/清单` 一致；加自动断言（评审 B03） |
| **基线测试红灯（非本模块引入）**：工作树删了两个模板 → ConsoleVerify `SCRIPTDOC_FAILED=5`；Editor SelfCheck 新断言崩溃 | 无法宣称“既有回归全 PASS” | 负责人修复或书面豁免；门禁改为“FAIL 集合不扩大 + 修复后全 PASS”；ConsoleVerify 有 FAIL 仍 exit 0，必须解析日志标记 |
| **验收设施不存在**：`--bench`、GC 断言、像素 diff、draw call 统计、Player 骨骼 probe 均无 | §12/P1 像素验收无法执行 | 全部列为显式交付并新增测试；按评审验证报告的 `SKELB01–09` 与人工流程执行，不得用“沿用现有能力”表述 |
| **事件契约不匹配**：Core `AnimationEvent` 仅单参数；反射按方法名匹配；派发有分配 | 事件丢失/编译错；0B/frame 破功 | 先冻结事件契约（单参/新 payload/事件名=方法名）；示例与导入报告一致；事件帧排除出 0B 断言 |
| **裁剪构建丢依赖**：`AssetDependencyGraph` 不识别 `.skel/.skatlas` | 开 `PruneUnusedAssets` 后丢图集/贴图 | 将 `.skel/.skatlas` 纳入闭包并沿 atlas/page 链解析；加 prune 断言（评审 B06） |
| **文档/目录计数漂移**：`CatalogVersion`、模块数、Save 闭包、可选数散落多处 | 测试断言/向导/发布说明不一致 | 以 `EngineModuleCatalog` 为唯一来源；同步 21/22/README/12/13/14/15 等；评审报告已列修订点 |

---

## 15. 参考资料

- Spine Runtimes 架构（Data/Instance、类关系）: <https://esotericsoftware.com/spine-runtime-architecture>
- Spine Runtimes 许可证（现行版 2026-11-14；检索 2026-12-19）: <https://esotericsoftware.com/spine-runtimes-license>；Spine Editor 许可: <https://esotericsoftware.com/spine-editor-license>
- `spine-csharp` / `spine-monogame` / `spine-unity`（EsotericSoftware/spine-runtimes，仅设计参考）: <https://github.com/EsotericSoftware/spine-runtimes>
- Spine Unity 渲染与组件说明（SkeletonRenderer/MeshGenerator/SkeletonRenderSeparator）: <https://esotericsoftware.com/spine-unity-rendering>
- DragonBonesCSharp（MIT）: <https://github.com/DragonBones/DragonBonesCSharp>
- OpenBone（MIT，含 MonoGame 运行时参考）: <https://github.com/UXCentury/open-bone>
- 团队评审记录（2026-12-19）: [25-skeletal-animation-review.md](25-skeletal-animation-review.md)；架构示意图（原始审计对象）: [assets/25-skeletal-animation-architecture.png](assets/25-skeletal-animation-architecture.png)
- 引擎内相关文档: [03-rendering.md](03-rendering.md)、[07-animation.md](07-animation.md)、[14-resources.md](14-resources.md)、[15-editor.md](15-editor.md)、[21-engine-module-config.md](21-engine-module-config.md)、[24-video-playback.md](24-video-playback.md)
