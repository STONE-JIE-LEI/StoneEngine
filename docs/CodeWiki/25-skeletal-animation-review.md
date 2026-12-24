# 25-skeletal-animation 团队评审报告

> 归档说明：这是实现前/验收前的团队评审记录，其中的缺陷编号、阶段计数和路径引用为当时快照，不应视为当前实现状态；当前能力见 [使用指南](25-skeletal-animation-guide.md) 与 [实施验收](reviews/25-skeletal-animation/implementation-status.md)。

- **评审对象**：[25-skeletal-animation.md](25-skeletal-animation.md)（原稿 526 行）与架构示意图 [assets/25-skeletal-animation-architecture.png](assets/25-skeletal-animation-architecture.png)（SHA-256 `1990aa77…8e3e`，与用户附图归一化副本一致）。
- **评审日期**：2026-12-19（Asia/Shanghai）。
- **评审基线**：`main` @ `be7683a` + 工作树 128 项未提交改动（video 等既有改动即基线；未回滚、评审未改产品代码）。当前无 `StoneEngine.Skeletal` 实现、无 `.skel/.skatlas` 资产、无 `SpineImport`。
- **评审结论**：**修订后通过（有条件）**。方向、数据/实例拆分与 P0–P4 主线成立；**不要按原稿直接动工**——先处理 §3 的 6 类阻断项；2026-12-19 22:24 用户已确认按默认方案推进实现。
- **实施状态**：P0–P4 自动验收通过（Round 9 终局，2026-12-20）：builds 0 err、verify-save PASS；ConsoleVerify **PASS 2405 / FAIL 5（仅既有 SD01/02/05/09/10）**；**SKEL 439/0（SKEL00–50）**、**SKELBIN 29/0**、**P3B 7/7**、**P4V 17/17**、**SKELDBG 6/6（P4D01–06）**；`--bench` Release **`SKELBENCH_ALL_PASS`**（pass=9/fail=0/blocked=1，仅 SKELB06G GPU draw call 无头 blocked）；SkeletalDemo run7 **61.94fps / 24.1MB / 300 / shared=true / result=PASS**、重建包 `--validate` exit 0；H4 预算裁决见 25 §12。**H2 已修复**：Editor `--selfcheck` **exit 0 / 8.6s / 57 PASS / 0 FAIL**（`EditorApp.SelfCheck.cs` 断言改为工程设计分辨率；`.temp/skeletal-r9-editor-selfcheck-fixed.log`）。**不写「全量回归全绿」**：H1 既有 5 条 SD FAIL 保留豁免；verify-all 仍受 H1 影响；GPU 实屏/像素对拍、DebugDraw 真帧、F3/Profiler 为人工待办。见 [实施进度记录 §19](reviews/25-skeletal-animation/implementation-status.md) 与 [骨骼渲染 P4](25-skeletal-p4-rendering.md)。
- **用户确认（2026-12-19 22:24）**：不使用任何 **Spine 运行时或第三方 Spine 运行时**，运行时与导入器纯自研；不依赖真实 Spine 导出/商业素材，夹具全部自编。Q3 已据此定案；其余未单独指定的议题按推荐默认执行（Q2 纳入 Save 闭包、Q4 拆 P3a/P3b、Q5 重定性能口径、Q6 4.2/4.3 主支持）。

> 原始行号以评审前正文为准；评审后的正文已把部分硬错误直接修订（见 §8）。7 份原始工作底稿在 [reviews/25-skeletal-animation/](reviews/25-skeletal-animation/README.md)。

---

## 0. 结论摘要

1. **可做，但现在不能承诺“按稿施工”**。团队 8 人（lead + 7 名队员）完成了模块接入、运行时、渲染/资产、编辑器/存档、架构图、验证、风险/许可 7 条线交叉复核；7 个共享任务全部完成，7 份底稿共约 49 万字节（490 KiB），发现直接冲突与阻断项均给了 `file:line` 证据。
2. **P0 就有 6 类硬阻塞**：`SkeletonRenderer` 只继承 `RenderableComponent<T>` 会被 `RenderManager` **静默漏收**；缺 3 份 `InternalsVisibleTo`；`.skel` 与 `.skatlas` 资源同名必抛；`CatalogVersion` 应 **3→4** 而非 2→3，且 `MB12` 等断言漏改；基线自身有 **5 FAIL + 自检崩溃**；开 `PruneUnusedAssets` 会丢图集/贴图。
3. **运行时设计有 8 组高优先级缺口**：`Apply(dt)` 与 `Update/Apply` API 冲突、约束序不一、继承/分解数学未冻结、事件契约不兼容且必分配、物理 30/60/144Hz 口径不成立、`.asm` 桥接被低估、渲染/相机/模板假设与现有代码不符、时间轴值域/阈值/事件区间未定义。
4. **架构图有 4 个严重问题**：`Skeleton → SkeletalAnimationState` 方向反；约束写成固定类型序；`RenderManager` 收集/排序被画到 GPU 提交之后（实际在 Update/FixedUpdate）；主链绕开两排节点、没有阶段标注；另缺 `SkeletonAtlasLoader`/逐页纹理。已给修正版 Mermaid。
5. **基线实测**：Engine/Editor 构建、Release 构建、`verify-save` 通过；但 ConsoleVerify 1902 PASS 中夹 **5 FAIL**（`SCRIPTDOC_FAILED=5`），Editor `--selfcheck` 在 54 PASS 后崩溃；`--bench`、GC 分配断言、像素 diff、draw call 统计、Player 骨骼 probe **全部不存在**。
6. **人工测试不是现在的动作，而是实现后的验收门**：本报告 §7 给出可直接执行的完整人工验收流程（编辑器 / Player / 像素对拍 / 裁剪 / 状态机 / 存档 / 预览 / 压力）；自动化矩阵见验证底稿与 §8。

---

## 1. 团队分工、进度与验收

| 成员 | 共享任务 | 负责范围 | 产出（底稿） | 状态 |
|---|---|---|---|---|
| lead | — | 建基线、派发/跟踪、交叉质询、冲突裁决、修订文档、总验收 | 本报告 + 修订后的方案正文 | 完成 |
| module-catalog | task-1 | 模块目录/版本/闭包、项目与测试接线、P0 验收、Save 闭包约束 | [01-module-catalog.md](reviews/25-skeletal-animation/01-module-catalog.md) | completed |
| runtime-core | task-2 | §5.2、§7.1–7.7 数学/约束/物理/状态机/事件/预算；数值夹具清单 | [02-runtime-core.md](reviews/25-skeletal-animation/02-runtime-core.md) | completed |
| render-assets | task-3 | §6/§8 资源格式、导入、RenderManager/Shader/裁剪/相机/顶点 | [03-render-assets.md](reviews/25-skeletal-animation/03-render-assets.md) | completed |
| editor-save | task-4 | 组件、编辑器工作流、脚本/存档、人工冒烟流程 | [04-editor-save.md](reviews/25-skeletal-animation/04-editor-save.md) | completed |
| diagram | task-5 | 图—正文逐节点/逐边核对、阶段标注、修正 Mermaid | [05-diagram.md](reviews/25-skeletal-animation/05-diagram.md) | completed |
| verification | task-6 | 实测基线、§12/§13 验收矩阵、夹具/bench 协议、人工流程 | [06-verification.md](reviews/25-skeletal-animation/06-verification.md) | completed |
| risk-decisions | task-7 | 许可证、范围/阶段 sweep、预算可测性、用户决策台账 | [07-risk-decisions.md](reviews/25-skeletal-animation/07-risk-decisions.md) | completed |

### 1.1 交流、交叉复核与裁决

- 第一轮并行核查后，7 名成员都把阶段性结论回传 lead，并互相 `send_message` 核对跨域问题；共形成 6 组关键交叉复核：
  - **渲染契约**：render-assets 提出 `IRenderable<IRenderer>` + `Layer/Visible` 默认值 → runtime-core、module-catalog、editor-save 各自独立读源码复核确认；lead 抽查 `RenderableComponent.cs:12,14,17`、`RenderManager.cs:1235-1237,1355` 后纳入阻断项。
  - **资源重名**：editor-save 与 render-assets 独立发现 `hero.skel`/`hero.skatlas` 同名冲突；lead 抽查 `AssetCatalog.cs:154`、`ResourceManager.cs:147,188-193` 后确认为 P0，并把暂定命名约定写回方案。
  - **裁剪与依赖**：module-catalog 发现 `AssetDependencyGraph` 不识别 `.skel/.skatlas`，editor-save/render-assets 补出 atlas→页贴图三层链与 prune 断言；三方一致。
  - **模板/RT**：render-assets 与 risk-decisions 复核出“世界 RT 默认 `Depth24` 且 `StencilEnabled` 早已存在”，共同建议不实现 `IStencilRenderable`、由 `BatchRender` 内自管 scope 且 blit 放 scope 外；lead 采纳入正文。
  - **架构图**：diagram 与 runtime-core 独立认定状态方向/约束序/RenderManager 先后有误；risk-decisions 裁定 Atlas 归属、PathAttachment(P2)/LinkedMesh(P3) 阶段冲突；已落正文与修正图。
  - **`.asm` 桥接**：runtime-core、risk-decisions、verification 三线一致认定是跨模块大改（Animator 的 Player/事件/NormalizedTime/HasClip/IsFading 等），不是“抽接口 + 加分支”；推荐拆 P3b（暂定）。
- **验收方式**：lead 逐项检查底稿文件是否存在、任务是否 `completed`；对高严重度结论做抽样回读（`RenderableComponent`、`RenderManager`、`ResourceManager`、`AssetCatalog`、`EngineModuleCatalog`、`AnimationStateMachineComponent`、`StencilScope`、`Node.Update` 等源码）；把存在分歧的事项按“证据优先、以当前工作树为准”裁决并记录在 §3–§5。原始底稿保留其证据级别与未验证标注，不代替本报告的裁决。
- **边界**：评审没有改 `src/`、没有新增实现、没有伪造绿灯；构建/ConsoleVerify/verify-save 是 verification 在本机实测（日志见 §2）。

---

## 2. 基线实测与当前门禁

环境：Windows 10.0.26300 x64、.NET SDK 8.0.422（`global.json` 钉死）、`main` @ `be7683a` + 128 项未提交改动（其中 53 个为删除的模板路径）。

| 检查 | 命令（工作目录 `D:\StoneEngine`） | 实测 | 判读 |
|---|---|---|---|
| Engine 构建 | `dotnet build src/Engine/StoneEngine.sln -c Debug --nologo -v q -nodeReuse:false` | exit 0 / 31.9s / 0 error，938 warning | 可构建；未含 Skeletal |
| Editor 构建 | `dotnet build src/Editor/StoneEngine.Editor.sln -c Debug ...` | exit 0 / 34.0s / 0 error，1082 warning | 含 Editor.SelfCheck；可构建 |
| Release 构建 | `dotnet build src/Engine/StoneEngine.sln -c Release ...` | exit 0 / 22.8s / 0 error | 性能基准配置可用 |
| ConsoleVerify | `dotnet run --project tools/StoneEngine.ConsoleVerify/StoneEngine.ConsoleVerify.csproj -c Debug --no-build` | **exit 0** / 12.4s；1902 PASS，97 个 `*_ALL_PASS`，**5 FAIL** → `SCRIPTDOC_FAILED=5` | **红灯**：SD01/SD02/SD05/SD09/SD10 读已删除的 `templates/EmptyProject` 与 `templates/EngineFunctionTestProject`；且有 FAIL 仍 exit 0，门禁必须解析 `^FAIL ` |
| verify-save | `dotnet run --project tools/StoneEngine.Scaffold/StoneEngine.Scaffold.csproj -c Debug -- verify-save` | exit 0 / 21.6s / 12 阶段 PASS，0 FAIL | 唯一全绿项 |
| Editor SelfCheck | `StoneEngine.Editor.exe --selfcheck`（SelfCheck 构建） | **exit -532462766** / 17.2s；54 PASS 后 unhandled `InvalidOperationException`：虚拟分辨率未恢复（播放前 1463×818，现在 1024×768） | **红灯**：`EditorApp.SelfCheck.cs:8121-8125` 工作树新增断言，本机 1463×914 屏幕触发；与 skeletal 无关 |
| SelfCheck 编排 | `dotnet run --project tools/StoneEngine.SelfCheck -- --engine --editor` | exit 1 / 34.4s；FAILED (3) | 受上两项阻断 |
| Player 管道 | VideoDemo 已有三包 `--probe` / `--shot` | probe exit 0 / 9.6s / `PLAYER_PROBE_PASS`（无骨骼字段）；shot ≈3.5s / 1024×768 PNG / 346,380 B | 可复用管道；**无像素 diff**、无骨骼统计 |

**结论**：在 H1/H2 修复或书面豁免前，P0/P4 的“既有回归全 PASS”无法成立；验收口径应为“已知 FAIL 集合不扩大 + SKEL 段全 PASS + 修复后全绿”。实测日志在 `%TEMP%\skeletal-verify\` 与 `%TEMP%\StoneEngineSelfCheck\20261219-214926\`。

---

## 3. 阻断级发现（P0 前必须处理）

| ID | 级别 | 发现与证据 | 需要动作 |
|---|---|---|---|
| **B01** | 阻断（静默不上屏） | `SkeletonRenderer : RenderableComponent<SkeletalMeshRenderer>` 只会得到 `IRenderable<SkeletalMeshRenderer>`；`IRenderable<T>` 不变，`RenderManager` 只收 `IRenderable<IRenderer>`（`IRenderable.cs:10`、`RenderableComponent.cs:12`、`RenderManager.cs:1355`）。基类 `_layer=null`、`_visible=false`（`:14,17`），收集时 null Layer 被丢（`RenderManager.cs:1235-1237`）。仓库已有同类自检 `N3.11`（`Program.cs:7605-7618`），`ParticleSystem` 显式实现 `IRenderable<IRenderer>`（`:16`）。 | `SkeletonRenderer` 显式实现 `IRenderable<IRenderer>`，构造器设 `Layer=RenderLayer.Default; Visible=true`；加“直接 new 即可收集”的单测（无头 + Player）。 |
| **B02** | 阻断（编译/驱动） | `IUpdatableDriver` 是 internal（`Core/UpdateContracts.cs:126`），三份 `InternalsVisibleTo` 均无 `StoneEngine.Skeletal`：Core `UpdateContracts.cs:9-26`、`StoneEngine/AssemblyInfo.cs:21-40`、`Rendering/AssemblyInfo.cs:11-20`。`SkeletonRenderer` 若只实现 `IUpdatableDriver` 而不实现 `IUpdatableSettings`，组件排序调用 `GetUpdateOrder` 会抛（`ComponentCollection.cs:316-327`）；节点驱动/时间缩放还要求 `ITimeScaleAware` 的正确用法（`Node.cs:831-833`、`VideoPlayer.cs:70`）。Binder 需要 `Node.Components`（`SceneVideoBinder.cs:36`），installer 需要 `RenderManager.Renderers`（`ParticleRegistration.cs:40`）。 | 三处补 `[assembly: InternalsVisibleTo("StoneEngine.Skeletal")]`；组件实现 `IRenderable<IRenderer>, IUpdatableSettings, IUpdatableDriver, ITimeScaleAware`；installer 幂等注册；把三份 IVT 写进 §9/P0（已写入补充项）。 |
| **B03** | 阻断（资源加载） | 资产名 = 相对路径去扩展名（`AssetCatalog.cs:154`），`ResourceManager` 以 name 单键覆盖（`:147`），`Load<T>` 校验类型不符即抛（`:188-193`）。`hero.skel` 与 `hero.skatlas` 都是 `Characters/hero`，至少一个 `Load<T>` 必抛；还可能与 `hero.png` 三方同名。 | 冻结互不重名约定。**暂定默认**：`hero.skel` → `Characters/hero`；`hero.atlas.skatlas` → `Characters/hero.atlas`；`hero_tex.png` → `Characters/hero_tex`；`skeleton.atlas="Characters/hero.atlas"`。同步导入器/夹具/清单。若坚持同名，须改 `ResourceManager` 键模型（成本高，不推荐）。 |
| **B04** | 阻断（门禁） | 工作树删除两个模板目录 → ConsoleVerify 5 FAIL；Editor SelfCheck 新增虚拟分辨率断言崩溃；ConsoleVerify 有 FAIL 仍 exit 0。见 §2。 | 由模板/断言的负责人修复或用户书面豁免；门禁解析 `^FAIL ` / `*_ALL_PASS` 与 SelfCheck 退出码；新增 `--bench` 显式设失败退出码。 |
| **B05** | 阻断（测试会断） | 文档原写 `CatalogVersion 2→3` 已过时——当前 `EngineModuleCatalog.cs:57` 为 **3**，video 已占用，加 skeletal 应 **3→4**；13→14/可选 10→11/`EM02`→11 正确。另 `MB12` 的 `biExcluded.Count == 9` 必变 10（`Program.cs:16367`）；`MbCreateHost` stub libs（`:16154-16160`）、`MB08` excluded（`:16322-16329`）、`MB16` deps（`:16386-16390`）、`MB36` legacy（`:16618-16621`）都无 Skeletal；`Editor.sln` 实际只有 Editor+SelfCheck，加入新工程并非 Video 先例。 | 修订版本为 3→4；按 module-catalog 清单补 EM02/MB12/MB08/MB16/MB36/假宿主/ConsoleVerify.csproj；新增 MBS1–MBS5 正向裁剪回归；Engine.sln 加工程，Editor.sln 可不加。 |
| **B06** | 阻断（接线/裁剪） | §9 漏了多条真实接线：`InspectorPanel` 下拉 switch（`:2119-2136`，否则列全量资产）、`EditorApp.ModuleGroupOrder` 定长 13（`:109-113`）、`HeadlessBuild.CreateRegistry`（`:217-241`）、实况修改 `SkeletonAsset/SkinName` 的重绑（`EditorApp.NodeOps.cs:831-905`）、`ContentPanel` 打开预览、图标/格式徽标（`EditorFileIconCatalog.cs:61-70,179-196`）、`Scaffold/Program.cs:171-178` 手抄存档参与者清单、`Player --probe` 骨骼统计。**`AssetDependencyGraph.cs:54-95` 不认 `.skel/.skatlas`**：开启 `PruneUnusedAssets`（默认 false）会删图集与页 PNG。 | 按 §9 补充清单逐项接线；`AssetDependencyGraph` 沿 `.skel → atlas名 → .skatlas → 页名 → PNG` 解析并加 prune 断言；无头构建 registry 加 `typeof(SkeletonRenderer).Assembly`。 |

> 结论：B01 是最危险的一种“编译能过但完全看不见”；B03 是“资产导入能过但运行必抛”；B05/B06 说明 §9 原表不足以指导施工。

---

## 4. 高优先级设计与验收缺口（P1，开工前要冻结）

| ID | 发现 | 关键证据 / 影响 | 处置 |
|---|---|---|---|
| **D01** | API/时序自相矛盾 | §5.2 原写 `SkeletalAnimationState.Apply(dt)`，§7.7 是 `Update(dt)` + `Apply(skeleton)`；约束序原写死 `Transform→IK→Path→Physics`，§7.4 又说全局 `(updateOrder, 数据顺序)`；`poseVersion` 何时递增未定；“父索引<子索引”不等于子树连续，不能直接截断。 | 已改正文：`Update(dt)→Apply(skeleton)`；全局 `(updateOrder,数据序)`；先完整正序世界矩阵→逐约束按需重算→全量正序并 `poseVersion++`；子树区间需 DFS 前序/`subtreeEnd[]`。 |
| **D02** | 继承/分解数学未冻结且原稿有错 | `OnlyTranslation` 不是“P 只留平移”——子骨位置仍被父级完整线性变换（Spine 4.2 `Bone.cs:196-198,214-222`）。`atan2(M12,M11)` 在 `shearX≠0` 时是 `r+shearX`；7 局部参数→6 矩阵元不唯一，须 canonical 与退化分支；`skeleton.scaleX/Y` 字段在自定义 schema 中未定义；非均匀缩放是运行时量，不能推给导入器。 | 已改正文加警告；实现前补 5 种 inherit 公式表、canonical 分解与数值夹具（`RC-03/04`；夹具 T-Axx 见 runtime 底稿 §11）。 |
| **D03** | 事件契约不兼容 | Core `AnimationEvent` 只有一个 `ArgumentKind/Argument`，装不下 (int,float,string)；`TryFindMethod` 按方法名精确匹配，不读 `[EventCallback(Label=…)]`，故示例 `footstep → OnFootstep` 不命中；每次反射 `new object?[1]` + LINQ，事件帧必分配。 | 已改正文说明。先三选一冻结：单参数 / 新 payload（改反射/白名单）/ 事件名=方法名；同步导入报告与示例；0 B/frame 排除事件路径。 |
| **D04** | 时间轴/混合语义未冻结 | 事件区间原稿 `(lastTime,time]` 与现有 `.anim` 的 `[from,to)` 相反；`t=0/t=duration`、多圈、Seek、`timeScale=0` 未定；“逐圈补发”与“超大跳变只发一圈”冲突。double 累计却以 float `lastTime/time` 传入。每 Timeline 游标会跨实例/同帧 from+to 污染。原稿只列 3 阈值且方向写反（Spine 4.2 有 4 个，含 `alphaAttachmentThreshold`）；缺 `alphaHold/interruptAlpha`、逐 timeline 模式、keyframe value 域（delta/绝对/倍率）、scale 符号混合。 | 已改正文方向与游标放置；实现前冻结每 timeline 的 value 域、混合公式、4 阈值方向、事件边界表，并以 0/0.5/1、阈值±ε、同帧 from/to 夹具锁定（`RC-08/09/13/14`）。 |
| **D05** | 物理 30/60/144Hz 声明不成立 | `h=1/120`、每帧最多 4 步且溢出丢弃：30Hz 正好用满 4 步，帧抖动即丢步；只用 `(u,ω)` 不能保证终态 ≤1e-2，且未定 reference/单位/末帧对齐。现有 `RenderInterpolation.Alpha` 来自引擎 60Hz 固定步余量（`EngineGame.cs:68,157-167`），不是骨架 1/120 累积器。原稿“Spine 4.2 风格”的通道/全局字段也不对。 | 已改正文为“自研模型 + 风险注记”。冻结对齐协议与终态度量；提高步数上限/留余量；自持 accumulator 残差；补确定性夹具（`RC-06`、`SKELB08`）。 |
| **D06** | `.asm` 桥接被严重低估 | `AnimationStateMachineComponent` 依赖 `Animator.Player.NormalizedTime`（`:211`）、`PlaybackSpeed`（`:380`）、四类 Player 事件（`:230-233,248-261`）、`HasClip`（`:355`）、`IsFading`（`:367`）；`[DependsOn(typeof(Animator))]`（`:23`）；`SceneStateMachineBinder` 只认 Animator 且逐状态 `rm.Load<byte[]>` `.anim`（`:50-77`）；`.asm` 无 loop 字段；P3 验收无 `.asm` 正向骨架用例。 | 已改正文扩充契约/验收并加 P3 拆分建议。必须扩 `IAnimationClipHost`、改 Binder/事件/loop 策略，补仅挂 SkeletonRenderer 的正向用例；推荐拆 P3b（暂定）。 |
| **D07** | 渲染/相机/模板假设与现有代码不符 | 排序键是 `Layer.Order→Order→(YSort?WorldY)→渲染器哈希→收集前序`，不是“同层全部骨架同批”；只有 Batch 层、连续同 IRenderer 且 StencilMode 未变才进一次 BatchRender；自定义层默认 Single 不走 BatchRender。`SpriteRenderer` 的 4 参 RenderInfo 会丢 View/Projection/FrameIndex，正确样板是 7 参；无相机时 Projection=Identity，`ApplyCameraTransform=false` 时仍可能下发带 Zoom 矩阵。现有 `StencilEnabled`（默认 false）与 `Depth24`/`Depth24Stencil8` 已有；`StencilStates` 仅 Reference=1 单级，无嵌套/inverse；纹理页与 atlases 需 PMA 决策。 | 已改 §8.1/§8.4 等；实现用 7 参 RenderInfo、自行算视口正交、blit 在模板 scope 外、不实现 `IStencilRenderable`；首期只支持单级 clipping；补开/关两态像素验收；PMA 由导入器拒绝或转换。 |
| **D08** | 导入/数据契约/阶段仍不完整 | `.skel` 完整 schema 未冻结（附件/约束/时间轴字段、keyframe 值域、多分量曲线）；`.skatlas` 多页文法未定义；Y 翻转只写 bones 不够（translate/网格/路径/shear 等）；Spine 4.0/4.1 继承字段为 `transform`、4.2 根级约束分数组 vs 4.3 `constraints[]+type`、4.2 physics 为全局 `*Global`、4.3 `slider`/inverse 不支持；4.1+ atlas `bounds/offsets/pma` 等；PathAttachment 顶点是绝对坐标；`LinkedMesh` 原稿 P2/P3 与 `PathAttachment` P2/P3 冲突；P2 验收“真实 Spine 角色”与“自制夹具”冲突。 | 已改正文的命名、atlas 归属、阶段（Path P2/LinkedMesh P3）与来源口径待确认；P1 前冻结 schema；P2 前定版本承诺（暂定 4.2/4.3 主支持、4.0/4.1 best-effort）与合法夹具。 |
| **D09** | 存档/预览细节未收口 | 无 `SaveOrder`（Animator 160 / TrackPlayer 161 / 状态机 162 / Tween 163）；`Seek` 未列公共 API；交叉淡化中间态是否保存未定（Animator 先例不保存）；未绑定态 `OnLoad` 可能早于 binder；`AssetEditorRegistry.Capabilities` 语义是“可编辑并保存”，P4 只读预览直接登记会造成假编辑按钮。 | 已改 §11；P3 前定 SaveOrder、Seek、pending、状态机优先级；P0 仅加 `ToAssetKind`，只读预览走单独路由（见 §5）。 |
| **D10** | 预算与度量不可执行 | 300×20µs=6ms、300×30µs=9ms 均超 4ms；16KB/实例按 §7.6 SoA 至少 18,880B；0B/frame 被 `Node.Update` 每节点 `new IComponent[]`（`Node.cs:811`）与事件反射打破；`--bench`、GC 断言、像素 diff、draw call 统计、Player 骨骼 probe 全不存在（0/9 具备）；“校准一次”无批准规则。 | 已改 §12 为风险注记并补基准协议；先按推荐口径重定预算、新增 `SKELB01–09` 与 `--bench`，见 §6/§8。 |
| **D11** | 许可证与夹具来源 | 原稿引用了 Spine 许可与“真实角色”验收。**用户已确认：不接入任何 Spine/第三方运行时，纯自研；不依赖真实 Spine 导出或商业素材。** 因此移除官方运行时/许可夹具相关方案；只保留自研运行时、纯自编结构夹具与可选的自研结构导入。 | 已改正文许可证/选型/验收；`SpineImport` 仅作自研格式转换器，不含/不链接官方或第三方运行时；不再把“真实 Spine 角色”作为验收前提（Q3 已定案）。 |
| **D12** | 文档/范围与零变化口径 | “未启用 skeletal 的工程零变化”不严谨：显式未列才不变，legacy `null` 自动全量；Save 加 `skeletal` 后启用 save 的工程自动带骨骼；Save 闭包方案 B 不是零成本；docs/21、22 数量与 README 需同步。 | 已改 §1/§11/§13 口径与 §9 文档表；Save 闭包按推荐 A（暂定）；测试/文档同步见底稿 module-catalog。 |

---

## 5. 架构示意图审计与修正时序

![原始架构示意图（审计对象）](assets/25-skeletal-animation-architecture.png)

### 5.1 主要问题

| # | 问题 | 说明 / 证据 |
|---|---|---|
| G1 | **状态与骨架方向反** | 图中 `Skeleton → SkeletalAnimationState → Physics`；实际是 `SkeletonRenderer.Update(dt)` → `State.Update(dt)` → `State.Apply(skeleton)` 把局部姿态写进 Skeleton（方案 §7.7、§7.5、§5.2）；约束列表属于 Skeleton。原图把 State 画成消费 Skeleton，容易让实现把求值顺序写反。 |
| G2 | **约束顺序固定化** | 图中 `Transform → IK → Path → Physics`；实际加载期按 `(updateOrder, 数据顺序)` 统一排序，类型不构成固定链（§7.4）。`IkChainSolver` 是脚本扩展，不在 `.skel` 约束链。 |
| G3 | **RenderManager 先后倒置** | 图把“收集与排序”放在 GPU 批次段之后；实际 `RefreshRenderDataIfDirty` 在 Update/FixedUpdate 运行（`RenderManager.cs:298-311,1189-1209`）。排序键也不含相机；相机 View/Projection 是 `IRenderInfo` 输入。只有连续同 IRenderer 且模板模式未变才进一次 BatchRender。 |
| G4 | **主链不连通 + 节点重复** | 纵向主链 `State→Physics→GPU→footer→RenderManager` 绕过 Transform/IK/Path、顶点装配、SkeletalMeshRenderer；两排横向节点只有出边没有入边。SkeletonRenderer 只出现在“引擎接线”footer，不在主链。 |
| G5 | **Loader/Atlas 归属缺失** | 图只写 `ResourceManager SkeletonData 加载器`，缺 `SkeletonAtlasLoader` 与逐页 `Texture2D`；原文 §5.2/§7.1 说 SkeletonData 含 Atlas 区域表，而 §6.2/§7.8 又有独立 SkeletonAtlas。**已裁决**：SkeletonData 只存 `AtlasName`，区域表归 SkeletonAtlas。 |
| G6 | **无阶段标注 / 阶段混列** | `.skelb` 是 P4 可选（原稿 §6.3）；SpineImport 是 P2 最小/P3 完整；Physics/Clipping/全混合/双色/EventCallback/存档为 P3；P4 才有 Viewer/DebugDraw。原图把 v1 全能力与 `.skelb` 混在一起，无法指导阶段验收。 |
| G7 | **术语/缺项** | “IK 解析二骨 / 链式”把标准约束与 `IkChainSolver` 混为一谈；“顶点装配 … LBS / Deform”顺序应为 Deform → LBS；`ResourceManager` 加载器不止 SkeletonData。 |

### 5.2 修正版逻辑时序（可直接替换正文的图）

> 这是**逻辑更新/渲染时序**，不是类依赖图；实线=数据/调用方向，虚线=可选/非主链。阶段标签按暂定范围；用户确认 P3 拆分/夹具后再微调。

```mermaid
flowchart TB
  subgraph OFF["离线（P2 最小 → P3 完整）"]
    SPINE["Spine 4.x JSON + .atlas + PNG"] -->|"校验/Y翻转/转换报告"| IMP["StoneEngine.SpineImport"]
    IMP --> ASSET["hero.skel + hero.atlas.skatlas + hero_tex.png"]
  end
  subgraph LOAD["装载（P0 注册加载器；P1 首次绑定）"]
    RM["ResourceManager：SkeletonData / SkeletonAtlas / Texture2D 加载器"] --> SD["SkeletonData（共享不可变；只存 AtlasName）"]
    SD -->|"AtlasName"| SA["SkeletonAtlas（区域表，CPU 纯数据）"]
    SA -->|"逐页 pageResourceName"| TEX["Texture2D 页"]
    BIN["P4 可选 .skelb（STSK）"] -.->|"P4 加载器选择"| RM
  end
  subgraph UPDATE["Update（逻辑；唯一改姿态阶段）"]
    SR["SkeletonRenderer（P1）"] -->|"Update(dt)"| SAT["SkeletalAnimationState（P1 单轨→P2 多轨）"]
    SAT -->|"Apply(skeleton)"| SK["Skeleton 实例（每实体 1 份）"]
    SK --> CONS["约束列表（按 updateOrder, 数据序稳定排序）<br/>Transform / IK(1–2骨) / Path / Physics(P3)；不是固定类型链"]
    CONS --> WT["完整正序世界变换 + poseVersion++"]
    SAT --> EQ["事件队列 → 本组件 Update 末尾派发（P1 队列；P3 EventCallback）"]
    ICH["IAnimationClipHost（P3）"] -.->|"映射 0 号轨"| SAT
    CHAIN["IkChainSolver（P2 脚本扩展）"] -.->|"显式调用"| SK
  end
  subgraph DRAW["Draw（只读姿态）"]
    RMGR["RenderManager 收集/排序（在 Update/FixedUpdate 已完成）<br/>Layer.Order→Order→(YSort?)WorldY→渲染器哈希→收集前序"] -->|"Batch 层：连续同 IRenderer"| MR["SkeletalMeshRenderer.BatchRender（P1）"]
    MR --> VA["顶点装配：Region(P1)/Deform→LBS(P2)；按 poseVersion 懒重建"]
    VA --> SEG["相邻同键段：页×blend×clip×sampler×shader"]
    SEG --> GPU["GPU 提交：DrawUserIndexedPrimitives（P1 Normal；P3 全混合/双色/裁剪）"]
    GPU --> RT["世界层 RT → 后处理 → present"]
  end
  ASSET -->|"按资源名装载"| RM
  SD -->|"new Skeleton(data)"| SK
  SR -.->|"IRenderable<IRenderer> + RenderManager.Renderers"| RMGR
  WT -->|"只读当前姿态"| VA
  SA -.->|"区域 UV"| VA
  TEX -.->|"页纹理"| SEG
  INIT["SkeletonRenderer 初始化：安装渲染器（幂等）+ 自绑/SceneSkeletonBinder"] -.-> RMGR
  SAVE["SkeletonRendererSaveParticipant（P3）"] -.->|"只存资源名/状态"| SR
  VIEW["SkeletonViewerPanel + DebugDraw（P4）"] -.->|"只读预览/调试"| WT
```

**硬约束**：① 状态求值 → ② 约束求解 → ③ 世界变换 → ④ 顶点装配 → ⑤ 提交；①②③ 在 Update，④⑤ 在 Draw 的 BatchRender。事件派发在本组件 Update 末尾（不是节点级末尾）。

---

## 6. 用户决策与默认执行口径（2026-12-19 已确认）

| 议题 | 选项与推荐 | 不决策/选别的后果 | 最晚时点 | 当前状态 |
|---|---|---|---|---|
| **Q1 下一步范围** | **先交付评审与修订（推荐）** / 进入 P0 / 持续 P0–P4 | 若直接按原稿开工会撞 B01–B06；若本轮仅评审则不改产品代码，待确认后启动 | 现在 | **已确认按默认推进实现：先完成 P0，再逐阶段推进；每阶段验收后继续** |
| **Q2 Save 依赖闭包** | **纳入 `Save.Dependencies`（推荐）** / 不纳入改反射条件登记 / P3 不做骨骼存档 | 纳入→save 工程自动带 skeletal（可选 7→8、有效 10→11）；不纳入需额外反射+隔离，成本更高 | P3 前 | 按推荐默认执行：P3 接入时纳入 |
| **Q3 Spine 运行时/夹具** | **纯自研，不接入任何 Spine 或第三方运行时；不依赖真实 Spine 导出/商业素材，夹具全部自编（已确认）** | 用户无预算获取 Spine 许可；任何官方/第三方运行时或相关代码都不得引入、不得作为可选方案 | 立即 | **已确认（2026-12-19 22:24）**：Q3 关闭；只保留纯自研运行时、纯自编夹具与自研结构导入 |
| **Q4 P3 桥接范围** | **拆 P3a/P3b（推荐）** / 维持一个 P3 / 桥接推迟到 P4/v1.1 | 不拆则 P3 集中物理、裁剪、混合、事件、存档、导入、`.asm` 等 9 块，风险集中、正向验收缺失 | P2 结束前 | 按推荐默认执行：拆 P3a/P3b |
| **Q5 性能/内存口径** | **按报告重定义（推荐）**：300 角色=无网格 48 骨、另立网格场景；16KB 仅逻辑状态；0B 仅 Skeleton 内核；校准只收紧或批准 / 保持原预算 / 推迟 | 原数值互斥：300×20µs=6ms、300×30µs=9ms>4ms；1024 顶点 SoA=18,880B>16KB；走 NodeTree/事件必分配 | P2/P4 前（300 场景定义宜 P2 前） | 按推荐默认执行：采用重定口径 |
| **Q6 Spine 版本承诺** | **4.2/4.3 主支持，4.0/4.1 best-effort（推荐）** / 4.0–4.3 全量 / 只 4.3 | 全量需 4 套夹具与适配，QA 面大；只 4.3 旧工程导入受限 | P2 前 | 按推荐默认执行；兼容导入为自研实现，不引入任何官方/第三方运行时 |

> 以上为 2026-12-19 22:24 用户指示后的执行口径：**Q3 以“纯自研、无任何 Spine/第三方运行时”为硬约束**；其余未单独确认的议题按推荐默认推进，不再阻塞 P0 开始。若后续要改默认值，直接回复 Q 编号。

---

## 7. 人工测试流程（实现后必须做；当前无实现，未执行）

以下步骤覆盖“必须人在编辑器/Player/屏幕上确认”的部分。自动化不能替代：真实 GPU/窗口的视觉、编辑器交互、资源面板预览、裁剪两态、物理手感与压力场景 FPS。更细的 M1–M10 与命令在 [06-verification.md](reviews/25-skeletal-animation/06-verification.md) §6；故障定位见 [04-editor-save.md](reviews/25-skeletal-animation/04-editor-save.md) §8。

### 7.0 前置

1. 先修复/书面豁免基线 H1/H2；按 P0 修订后的方案实现并构建：`dotnet build src/Engine/StoneEngine.sln -c Debug`、`dotnet build src/Editor/StoneEngine.Editor.sln -c Debug` 均 0 error。
2. 准备最小夹具（暂定命名）：`Characters/hero.skel`、`Characters/hero.atlas.skatlas`、`Characters/hero_tex.png`；`.skel` 里 `atlas`=`Characters/hero.atlas`，含 2 骨+2 Region+1 事件+2 动画；`hero.atlas.skatlas` 第一行页名 `Characters/hero_tex`。
3. 新工程只启用必要模块 + `animation` + `skeletal`，确认向导可选模块显示 **11**、勾选 skeletal 自动勾上 animation；保存 `.smgproj` 的 `EnabledModules` 含两者。

### 7.1 M1 — 资源导入与资产可见（P0/P1）

| 步 | 操作/输入 | 预期 | 失败判据 |
|---|---|---|---|
| 1 | 把夹具放进 `Content/Characters/`，打开编辑器刷新内容面板 | 出现 `.skel`、`.atlas.skatlas`；图标/徽标按计划显示，不只是一个 EngineLogo | 没有文件/点击报错 → 资产枚举或图标目录漏接 |
| 2 | 查看生成的 `Content/assets.json` | 两条 `name` 不同：`Characters/hero`（SkeletonData）、`Characters/hero.atlas`（SkeletonAtlas），无同名覆盖 | 同名/只有一个 → B03 未解决 |
| 3 | 双击 `.skel` 或使用「导入 Spine JSON」（P3）并打开转换报告 | 预览面板/导入报告可读；报告列出成功/有损/不支持项；不支持的附件不被静默丢弃 | 崩溃、无报告、错误被吞 → 导入器/菜单未接 |
| 4 | 用自编的 4.x 结构夹具复核（不依赖真实 Spine 导出或商业素材） | 动画 idle/run/attack 与 skin/IK/加权网格可播放；报告值与资产一致 | 资源缺失/朝向反/权重错/只出现默认姿势 → D08 未达标 |

### 7.2 M2 — 编辑器内组件、检查器与视口（P0/P1）

| 步 | 操作/输入 | 预期 | 失败判据 |
|---|---|---|---|
| 1 | 层级中新建节点 → 添加组件 → 搜索/查找 `SkeletonRenderer` | 在「骨骼动画」分组可见；可添加一次，第二次被 `[UniqueComponent]` 拒绝 | 找不到/可重复添加 → 扫描、分组、Unique 漏 |
| 2 | 选中节点，看检查器 `SkeletonAsset` 下拉 | 只列 `.skel` 资产（不含 png/anim/audio） | 列全量 → InspectorPanel switch 未补 |
| 3 | 选 `Characters/hero`；确认初始 `Layer=Default、Visible=true`、`InitialAnimation=run`、`Loop=true`、`AutoPlay=true`、`TimeScale=1` | 视口立即出现 32×32 红/绿块并按 0.4s 摆动；无控制台异常 | 黑屏/不显示→先查 B01（Layer/Visible/IRenderable）、installer、binder；不动→查 `IUpdatableDriver`/AutoPlay/TimeScale |
| 4 | 改 `TimeScale=0`；改回 1；改 `AutoPlay=false` 后重新启用/重选资产 | TimeScale=0 冻结；AutoPlay=false 不自动播；恢复后可播 | 双倍速/继续动/不能启动 → 时间缩放或生命周期错误 |
| 5 | 设 `Visible=false`、`Enabled=false`；再启用；改节点位置/旋转/缩放/FlipX；改 `Order` 与同位置 Sprite 比前后 | 显隐正确、无重复渲染/重复安装；与 Sprite 同向同位置；Order 控制遮挡 | 残影/重复/方向错/遮挡不对 → 收集或排序问题 |
| 6 | 实况改 `SkeletonAsset` 到第二个 `.skel`；改 `SkinName`/`Tint`/`Opacity`/`Filter` | 立即换绑/改色/采样，无旧画面叠加 | 要重开场景才生效 → 实况重绑/Invalidate 漏（B06） |
| 7 | 删除组件、删除节点、Ctrl+Z、重开工程、重加组件 | 无异常；无 `ObjectDisposedException`/“未注册加载器”；旧资产释放 | 重新添加不显示/内存持续涨 → 释放/绑定生命周期问题 |

### 7.3 M3 — F6/F5、Player、截图与像素对拍（P1）

1. **F6 视口预览**：编辑态按 F6，场景重建后动画照常播放一次，无双重播放；退出 F6 恢复编辑视口。若只 F5 正常而 F6 不动 → `OnSceneInitialized`/binder 漏。
2. **F5**：F5 构建三包并启动 Player；`player.log` 无 `[Skeletal]` 告警/错误。模块关闭 skeletal 时不加载 Skeleton DLL（显式列表工程）。
3. **`--probe`**：用新构建的 Player（或三包 exe）`--probe`，日志须有 `PLAYER_PROBE_PASS` 且包含 `skeletal=<N> segments=<N> drawCalls=<N>` 等新字段；缺少即 B06/统计未做。
4. **`--shot`**：用空格形式 `--shot <绝对路径>.png --shot-frame 30` 生成 1024×768 PNG（等号形式曾出现 exit 3，先不用）；画面见骨架，无花屏。
5. **像素对拍**：同场景放一个参照 Sprite（同位置/尺寸/旋转/缩放/flip/alpha；必须用默认 Batch 层且无自定义 shader，避免 SpriteRenderer 单对象 AlphaBlend 与批处理 NonPremultiplied 语义差）；用新增 ImageDiff 工具比较两图，判据：位移 ≤1 px、颜色 ≤1 色阶；覆盖平移/旋转/缩放/翻转/alpha。无 diff 工具/无参考图 → 像素验收不算通过。
6. **裁剪**：工程勾选 `PruneUnusedAssets` 再构建，Player 仍能显示 `.skatlas`/页贴图；若丢图，按 B06 `AssetDependencyGraph` 修。

### 7.4 M4 — P2 动画/约束/换肤（目视 + 数值）

- 导入/手写夹具含 idle/run/attack、IK 脚、加权网格、skin 替换：逐个播放；`drawOrder` 关键帧改变遮挡；`deform` 变形；切换 skin 保留正确附件；IK 过近/过远/混合/反向 bend 不抖动。用无头数值测试（SKEL13–30）配合，不依赖肉眼判断数值。
- 检查视口中**无残影**：A 动画切 B 后不出场层残留（死亡/挂起），B 淡入后 alpha 正确；事件在阈值附近按新契约只触发一次（日志计数）。

### 7.5 M5 — P3 物理/裁剪/混合/事件

- **物理**：用确定夹具（1 个约束、已知重力/风/惯性），分别在 30/60/144Hz 跑 1.0s；按冻结协议比较终态（建议最大通路差 ≤1e-2），记录丢步计数；暂停/`timeScale=0`/重置后状态正确；改帧率后视感不炸。无 reference/对齐协议的红/绿不算通过。
- **Clipping**：用裁剪夹具分别在 `RenderingSettings.StencilEnabled=false`（默认）与 true 运行。false/不支持设备：日志一次 `[Skeletal]` 裁剪不可用告警、按未裁剪绘制且调试叠加标红，不崩溃；true：裁剪区域内/外像素符合参考图，嵌套/inverse 若不支持应在报告/文档列为不支持。
- **混合与双色**：Normal/Additive/Multiply/Screen 与 DarkColor 各一已知色块，与参考图/期望色在容差内；不要只看“看起来差不多”。
- **事件**：`[EventCallback]` 0 参/`AnimationEvent`/int/float/string 单参；不存在方法时告警按名只一次；脚本热重载后仍能命中；事件名=方法名按冻结契约。

### 7.6 M6 — 存档与 `.asm` 桥接（P3）

1. 构造含 `SkeletonRenderer` 的场景，播放 `run` 到 0.25s，切非默认皮肤/附件、改颜色，存档；继续推进/改状态后读档。预期：资源、皮肤、附件、轨道时间（±1 帧）、循环/倍速恢复；交叉淡化中间态不要求恢复；物理偏移默认重置；SaveOrder 不抢状态机时序；日志无未解释告警。
2. 读档场景中组件在加载时尚未绑定（或后加）：应先 `pending` 再应用，不应因未绑定而丢状态。
3. `.asm` 正向：场景只放 `SkeletonRenderer` + `AnimationStateMachineComponent`（无 Animator），使用现有 `.asm` 资产；初始状态播放、参数过渡、ExitTime、Started/Finished/Looped/NamedEvent 条件、RestartOnEnter=false 保留进度均生效；`.asm` 文件字节不变；既有 Animator 状态机回归全过。失败定位：Binder 仍尝试 `.anim`、缺 loop、`[DependsOn]` 阻塞。
4. 反向：节点同时有 Animator 与 SkeletonRenderer 时按预定义优先级（需冻结）；读档后状态机优先/骨架优先不来回覆盖。

### 7.7 M7 — P4 预览、调试、压力与性能

- **SkeletonViewerPanel**：从内容面板打开 `.skel` 预览；左侧动画列表（run/idle，时长）、皮肤下拉、插槽/附件、事件列表；播放/暂停/倍速/循环/拖动时间轴生效；事件标记与调试叠加开关（骨骼轴/关节/连线/包围盒/网格线框/IK 目标/路径采样）可见；只读（无保存关键帧）。检查器里不应出现按钮说“可编辑保存”却无保存路由。
- **DebugDraw**：选中节点可看层级连接与 IK/path 目标；未选中可选显示全部；Player 是否支持按 D 决策验证。
- **压力**：运行 `templates/SkeletalDemo` 的 300 骨架 60FPS 场景，固定分辨率，记录机器/窗口/GPU，F3/Profiler 留图；托管内存峰值 <250MB；`--bench` 打印各项中位/PASS 与原始样本，失败非零退出。仅看任务管理器帧率不算通过。

---

## 8. 自动化验证与已修订内容

### 8.1 自动化验收缺口与建议新增

- **现成可用**：两套解决方案构建、Release 构建、`verify-save`、Player `--probe/--shot` 管道。
- **必须新增（当前 0/9）**：`ConsoleVerify --bench`（参数解析 + 显式失败退出码 + `SKELBENCH_ALL_PASS/FAILED`）、GC 分配断言、像素 diff 工具/基准图、`SkeletalMeshRenderer` 的分段/draw call 统计、Player `--probe` 骨骼字段、压力场景运行期采集、`templates/SkeletalDemo`、`SpineImport`、全部 `SKEL` 断言。
- **预算协议**：Release/x64；固定机器与 fixture；预热后 N=31 取中位并打印原始样本；fixture 必须断言骨/顶点/约束数防空跑；失败非零退出；校准仅收紧或经用户书面批准。`SKELB01–09` 的逐项 fixture、判据和输出格式见 [06-verification.md](reviews/25-skeletal-animation/06-verification.md) §3。
- **测试编号**：原稿只定义到 `SKEL01–30` 与 P3/P4 的 `SKEL_ALL_PASS`；验证报告建议 P3 用 `SKEL31–50`、P4 用 `SKEL51–60`，新增 `MBS1–MBS5`（模块裁剪）与 `SKEL00`（模块注册/闭包）；这些编号待实现前确认。
- **门禁修正**：`ConsoleVerify` 有 FAIL 仍 exit 0（实测）；解析 `^FAIL ` 与 `*_ALL_PASS`，并给 `--bench`/新测试明确失败退出码。

### 8.2 本次直接修订的方案正文

修订目标是**去掉会误导实现的硬错误与自相矛盾**，不代替用户做商业/范围决策：

- 头部加评审记录；§1 兼容性改为“显式列表才不变，legacy null 全量”；§3 许可证补官方日期/双路径。
- §5.1 统一 `SkeletalEngineModule`/`SkeletalModuleBootstrap`；§5.2 改为 `Update(dt)→Apply(skeleton)`、约束按 `(updateOrder,数据序)`、AtlasName 与 SkeletonAtlas 分离，并加原图纠错注记；§7.1 同步 Atlas 归属。
- §6.1 示例补 `hand_target` 骨并采用暂定资产命名；§6.2/§6.4 改图集/页名/CLI 输出名、补 Y 翻转覆盖范围/4.x 差异/PMA/真实夹具口径。
- §7.2 修 `OnlyTranslation` 与分解注记；§7.3 归位 PathAttachment P2 / LinkedMesh P3；§7.4 修统一规则/子树连续性/2 骨 compress/非均匀缩放/六 mix/物理自研+步进风险/插值相位；§7.5 修游标归属、事件区间警示、4 阈值；§7.7/7.8 改 `IAnimationClipHost` 风险、显式 `IRenderable<IRenderer>`/`Layer`/`Visible`/`IUpdatableSettings`/`ITimeScaleAware`、生命周期入口与 `UnloadContentCore`、事件/混合注记；§8.1/8.4 改排序/批处理/7 参 RenderInfo/相机/模板。
- §9 修版本 3→4、Editor.sln 说法、模块命名/引用、测试断言、Save/Scaffold/文档同步，并补“必需接线点”清单（IVT、命名、编辑器、`AssetDependencyGraph`、--bench、阶段）。
- §10 事件示例加“按方法名匹配、当前不成立”警示；§11 补 SaveOrder/Seek/pending/混合态/优先级，Save 闭包推荐 A，脚本引用机制校正；§12 改预算注记并补基准协议；§13 补 P0 启动条件/对抗基线红灯/P1/P2/P3/P4 验收项与 P3 拆分建议；§14 增加资产重名、基线红灯、验收设施、事件契约、裁剪丢依赖等风险；§15 加评审记录与架构图链接。

---

## 9. 建议的 P0 准入顺序

1. **先决策**：至少确认 Q1（是否开实现）、Q2（Save 闭包）、Q3（Spine 夹具/许可）、Q4（P3 拆分）、Q5（预算口径）；未确认前可按暂定值做 P0 中不涉这些决策的部分。
2. **先清基线**：解决/书面豁免 H1（模板删除导致 5 FAIL）与 H2（Editor SelfCheck 虚拟分辨率崩溃）；把门禁改为解析 `^FAIL ` 与 `*_ALL_PASS`，禁止只看 exit code。
3. **P0 必做清单**：三处 IVT；`SkeletonRenderer` 的完整声明/默认 Layer+Visible；资产命名约定+`AssetCatalog`/`AssetKindRegistry`/`InspectorPanel`/`ModuleGroupOrder`/`HeadlessBuild`/`NodeOps`/`ContentPanel`/图标；`AssetDependencyGraph` 闭包；`EngineModuleCatalog` 3→4、条目插位、可选 10→11；EM02/MB12/MB08/MB16/MB36/MbCreateHost/MBS；`Scaffold` 与 `Save` 闭包（P3 若选 A）；`--bench` 框架与测量设施列交付。
4. **P1 前冻结**：`.skel`/`.skatlas` schema；5 种 inherit/分解 canonical；混合/阈值/值域/事件边界；事件契约；物理对齐协议；资源/atlas 归属与命名。
5. **阶段门**：每阶段按 §13 修订后的交付/验收与 §7 人工流程执行；没有证据不得写 PASS；未知项保留“未验证”。

---

## 10. 未验证 / 限制

- 没有 Skeletal 实现，因此所有运行时数值、性能、内存、GPU 渲染、编辑器界面均为设计评审/静态证据，不是实测；只有 §2 的基线命令是本次真实运行。
- 未运行：完整 `tools/verify-all.ps1`（会写 `tools/verify-last.log`）、Editor `--build`、`--validate`、`--smoke`、Release ConsoleVerify、`--bench`（不存在）、其它机器分辨率。
- 外部对照：Spine 4.2/4.3 公开源码与官方许可页面，仅作语义比对（未 vendor、未复制源码）；公开页可能更新，发布前复核。许可证总结不是法律意见。
- 架构图修正 Mermaid 未用 `mmdc` 实际渲染（环境无 CLI）；语法手检，若目标 Markdown 渲染器较旧可降级标签/`<br/>`。
- 原始底稿各自保留“已确认/推断/未验证”标注与不同 ID；引用时以本报告裁决为准（原始报告不替代最终版）。

---

## 11. 证据与底稿索引

- 原始报告目录：[reviews/25-skeletal-animation/README.md](reviews/25-skeletal-animation/README.md)
- 关键源码证据已在各发现中随文列出；统一索引见 [07-risk-decisions.md](reviews/25-skeletal-animation/07-risk-decisions.md) §10、[06-verification.md](reviews/25-skeletal-animation/06-verification.md) 附录。
- 实测日志（临时，不在仓库）：`%TEMP%\skeletal-verify\`、`%TEMP%\StoneEngineSelfCheck\20261219-214926\`。
