# StoneEngine.Skeletal 实施进度与验收记录

- 更新时间：2026-12-20 下午（Asia/Shanghai；**Round 9 终局**；自动验收通过；H2 已修复；H1 基线保留；**不写全量全绿**）
- 用户约束：**不使用任何 Spine 运行时或第三方 Spine 运行时；纯自研**；无预算获取 Spine 授权；夹具必须自编、不依赖真实 Spine 导出/商业素材。
- 范围口径：按修订后的 [25 号方案](../../25-skeletal-animation.md) 与 [25A 数据格式 v1](../../25-skeletal-format-v1.md) 推进；未单独拍板的 Q2/Q4/Q5/Q6 按评审报告推荐默认执行。
- 本轮结论（Round 9 终局）：**P0–P4 自动验收通过**——Engine/Editor/ConsoleVerify build **0 err**、verify-save exit 0（13 阶段）；ConsoleVerify normal **PASS 2405 / FAIL 5（仅既有 SD01/SD02/SD05/SD09/SD10）**；**SKEL 439/0（SKEL00–50）**、**SKELBIN 29/0**、**P3B 7/7**、**P4V 17/17**、**SKELDBG 6/6（P4D01–06）**；五标记 `SKEL_ALL_PASS`/`SKELBIN_ALL_PASS`/`P3B_ALL_PASS`/`P4VIEWER_ALL_PASS`/`SKELDBG_ALL_PASS`；`--bench` Release（bench-release-4/5）**pass=9 fail=0 blocked=1（仅 SKELB06G）→ `SKELBENCH_ALL_PASS`**；SKELB09 证据=run7 **61.94fps / 24.1MB / 300 / shared=true / result=PASS**；重建包 `--validate` exit 0（`PLAYER_VALIDATE_PASS errors=0 warnings=0`）。**H2 已修复**：lead 修改 `EditorApp.SelfCheck.cs` 断言比较对象（应恢复为工程设计分辨率 `Project.PlayWindow.VirtualWidth/Height`；旧断言误比启动被覆盖的编辑 VR 1463x818）→ `Editor.exe --selfcheck` **exit 0 / 8.6s / 57 PASS / 0 FAIL**（`.temp/skeletal-r9-editor-selfcheck-fixed.log`）。**不写「全量回归全绿」**：**H1 既有 5 条 SD FAIL 仍在（模板已删基线）保留豁免；verify-all 仍受 H1 影响**。人工待办：GPU 实屏/像素对拍、DebugDraw 真帧、F3/Profiler、Player 运行态 DebugDraw；§12 H4/预算裁决见 [25 §12](../../25-skeletal-animation.md)。详见 §19。

## 1. 阶段状态

| 阶段 | 状态 | 说明 |
|---|---|---|
| P0 模块地基 | **完成（已验收）** | 新工程/模块目录/CatalogVersion 4/三处 IVT/编辑器和构建接线/裁剪/测试 |
| P1 运行时 + Region 闭环 | **实现完成；自动化验收通过；GPU 人工项未做** | v1 解析、Affine2D/继承、Skeleton/Bone/Slot/Region、单轨状态机、事件派发、Region 顶点装配、真实渲染器/shader |
| P2-A 多皮肤 + MeshAttachment 蒙皮渲染 | **完成（自动验收通过）** | schema v1.1、`hero_mesh` 夹具、多皮肤查找、unweighted/weighted mesh、动态骨重算、mesh 渲染数据/分段/蒙皮 |
| P2-B IK(1/2 骨)/Transform 约束 + updateOrder + IkChainSolver | **完成（自动验收通过）** | schema v1.2 §13、`hero_ik` 夹具、约束 Reader/Solver/排序/共存；SKEL18–24 新增 80 条 |
| P2-C1 槽颜色/inherit/deform/drawOrder 时间轴 + Point/BBox + 渲染 | **完成（自动验收通过）** | schema v1.3 §14、`hero_fx` 夹具；SKEL25–30 新增 62 条；P2-C1 renderer probe 186/186 |
| P2-C0 自研最小 Spine 4.x JSON→Stone `.skel` 导入器 | **完成（自测通过）** | `tools/StoneEngine.SpineImport`，0 PackageReference；P3a-2b 覆盖后 smoke **153 PASS**（含 constraints 时间轴/path 附件/约束/physics）；见 [26 导入器文档](../../26-spine-import.md) |
| P2-C2 多轨状态机/交叉淡化/阈值 + Path 约束/PathAttachment | **完成（自动验收通过）** | 27 号契约；`hero_path` 夹具；SKEL31–39 新增 73 条（多轨 35 + Path 38）；独立多轨审计 60+ 断言通过 |
| P2 自动验收（逻辑/渲染数据/导入） | **完成；GPU 实屏/像素对拍/bench 未做** | SKEL00–39 全 PASS；见 §10 与评审 §7 |
| P3a-1 双色染色/四混合模式/存档参与者/事件端到端 | **完成（自动验收通过）** | schema v1.5 §16、`hero_top`；SKEL40–43 新增 26 条；verify-save 13 阶段含骨架往返；importer smoke 134 |
| P3a-2a Physics 约束（固定子步/弹簧/惯性/limit/mix/重置/确定性） | **完成（自动验收通过）** | schema v1.6 §17；`hero_physics`；SKEL44–46 新增 16 条；30/60/144Hz 一致 120 步 |
| P3a-2b 约束 mix 时间轴（IK/Transform/Path/Physics；链式混合） | **完成（自动验收通过）** | 25A §18；`ConstraintMixTimeline`/effective mix override；SKEL47 新增 9 条；旧 395 条保 PASS |
| P3a-2b LinkedMesh（克隆式；default 父解析/链式/渲染） | **完成（自动验收通过）** | 25A §19；Reader 后置解析；SKEL48 新增 9 条；旧 404 条保 PASS |
| P3a-2b Clipping（单级 stencil；clip plan/mask/段键/fallback） | **完成（自动验收通过）** | 25A §20 v1.9；`hero_clip`；SKEL49 24 条；renderer probe 216/216 |
| P3a-2b 剩余：Editor 导入菜单 + Physics 渲染插值 + P3a 总验收 | **完成（自动验收）** | Physics 渲染插值完成（§18 / SKEL50A/B）；Editor 导入菜单并入 P4 task-46 完成；P3a/P4 自动验收随全量通过（§19） |
| P3b `.asm` 状态机桥接（IAnimationClipHost） | **完成（正向验收通过；editor-save）** | `IAnimationClipHost` + Animator/SkeletonRenderer 适配 + 状态机 host 选择/IsReady pending + SceneStateMachineBinder；P3B01–07 共 7 条；Animator 旧回归全过 |
| P4 编辑器面板/.skelb/性能收尾 | **自动验收通过（H2 已修复；H1 基线保留；GPU/人工项保留）** | Round 9 终局：task-46..55 completed；`.skelb`（SKELBIN 29/0）、渲染优化/统计/DebugDraw（probe 235/235、0B、P4D 6/6）、SkeletalDemo run7 61.94fps/24.1MB PASS + validate exit0、Editor Viewer 17/17、`--bench` pass=9/fail=0/blocked=1；H2 已修复见 §19.3；见 §19 |

## 2. P0 实测验收（2026-12-19）

| 项 | 结果 |
|---|---|
| `dotnet build src/Engine/StoneEngine.sln -c Debug` | exit 0，0 error（约 20–28s；旧 638 warning 非本次） |
| `dotnet build src/Editor/StoneEngine.Editor.sln -c Debug` | exit 0，0 error（约 36–53s） |
| `dotnet run --project tools/StoneEngine.ConsoleVerify -c Debug --no-build`（P0 时点） | PASS 1915，FAIL 仅既有 5（SCRIPTDOC），`SKEL00A–H` 全 PASS，`MBS1–MBS5` 全 PASS，`SKEL_ALL_PASS` |
| `dotnet run --project tools/StoneEngine.Scaffold -c Debug -- verify-save` | exit 0，12 阶段 PASS / 0 FAIL（P0 时点） |
| 既有 5 FAIL + Editor selfcheck 基线红灯 | 仍存在（工作树删除了两个模板；Editor 自检虚拟分辨率断言），**不属于本次新增**；P0/P1 以“FAIL 集合不扩大”验收；正式全量门禁需负责人修复或书面豁免 |

P0 交付要点：
- 新工程 `src/Engine/StoneEngine.Skeletal/`（csproj 无任何 PackageReference/第三方运行时；纯自研）。
- `EngineModuleIds.Skeletal="skeletal"`、CatalogVersion=4、可选 11、全量 14；条目位于 animation 后 / particles 前，依赖 `[animation]`。
- 三处 IVT：`Core/UpdateContracts.cs`、`StoneEngine/AssemblyInfo.cs`、`Rendering/AssemblyInfo.cs`。
- Engine.sln、Player/Editor/SelfCheck/ConsoleVerify 项目引用；Editor 资产/Kind/Registry/ModuleGroup/scan/Inspector 下拉/实况重绑/AssetDependencyGraph 闭包/HeadlessBuild registry/EditorScene binder。
- `EngineModuleCatalog` 相关测试：EM02 11、MB12 excluded=10、MB08/MB16/MB36、假宿主 libs、新增 MBS1–5。
- 测试资产复制：`TestAssets\Skeletal\**\*` 已加入 ConsoleVerify.csproj。

## 3. P1 交付内容

### 3.1 数据/运行时（runtime-core）

- `Math/Affine2D.cs`、`Math/BoneInheritance.cs`：行向量 3x3 仿射、`S·Sh·R·T`、5 种 inherit（OnlyTranslation 位置按父完整线性）、canonical 分解（含 det<0 与 rank-1/退化修复）、求逆/角度工具。
- `Data/SkeletalDataTypes.cs`、`CurveEvaluator.cs`、`SkeletonTimeline.cs`、`SkeletonLoadException.cs`、`SkeletonJsonReader.cs`、`SkeletonAtlasParser.cs`：严格 v1 JSON/图集解析、错误码+路径、linear/stepped/Bezier、8 个骨骼通道、slot attachment/event 时间轴。
- `Runtime/Bone.cs`、`Slot.cs`、`RegionAttachment.cs`、`Skeleton.cs`、`SkeletonEventQueue.cs`、`SkeletonEventDispatcher.cs`。
- `Animating/SkeletalAnimationState.cs`、`SkeletonTrackEntry.cs`：单轨播放/队列/循环/once/Seek/TimeScale/事件区间；多轨与 CrossFade 真正混合留 P2（当前 CrossFade 等价立即 Play）。
- `SkeletonData.cs`/`SkeletonAtlas.cs`/两个 Loader 已由占位替换为真实解析。

### 3.2 渲染（render-assets）

- `Rendering/SkeletalVertex.cs`、`SkeletalAssemblyTypes.cs`、`SkeletalFrameBuffer.cs`、`SkeletalVertexAssembler.cs`、`SkeletalRenderDataBuilder.cs`、`SkeletalShaderAssets.cs`。
- `SkeletalMeshRenderer.cs`：真实 7 参 RenderInfo、InputTexture blit + finally、行向量矩阵、分段 `DrawUserIndexedPrimitives`、统计字段、状态 try/finally 还原；无相机时自建视口正交；未实现/不接入 `IStencilRenderable`。
- `shaders_sources/skeletal.fx` → 构建期 `skeletal.mgfxo`（mgfxc 真编译，EmbeddedResource，magic=MGFX 1412B）；`StoneEngineShaderCompileFatal=true`。
- 无头 probe 45/45 PASS（含 setup/run/idle 几何、UV、Flip、分段等）；**GPU 实屏尚未验证**（见 §5）。

### 3.3 组件与集成（lead）

- `SkeletonRenderer`：显式 `IRenderable<IRenderer>`/`IUpdatableSettings`/`IUpdatableDriver`/`ITimeScaleAware`；默认 Layer/Visible；`Skeleton`/`AnimationState`/`PageTextures` 属性；SkeletonData→SkeletonAtlas→Texture2D 绑定（缺 region 失败并保留旧绑定、缺页告警）；AutoPlay；Play/SetAnimation/AddAnimation/CrossFade(P1 等价 Play)/Seek/ApplyPose/Update(float)/SetAttachment/SetSlotColor/FindBone/BoneToWorld；事件派发 + `EventTriggered`；资源换绑/Unload/Disposing/`Mount→Components.Removed` 释放。
- `SceneSkeletonBinder`（原 P0 桩）已通过 SkeletonRenderer 的 BindFromResource 工作；`EditorScene` 已补 `SceneSkeletonBinder.Bind(...)`。
- 组件移除泄漏（SKEL11E）修复：订阅所属节点 `Components.Removed`，移除时释放并清理；与 Unload/Disposing 幂等。

### 3.4 自编夹具与格式

- [25-skeletal-format-v1.md](../../25-skeletal-format-v1.md) 冻结 v1；[Skeletal fixtures](../../../../tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/README.md)：`hero.skel`、`hero.atlas.skatlas`、`hero_tex.png`、生成脚本；全部团队自编，无 Spine/第三方素材。
- 事件契约：事件键=回调方法名（`OnFootstep`），int/float/string 至多一个非默认；复用既有反射，不改 payload。

## 4. P1 自动化验收（lead 实跑，最新结果）

命令：`dotnet build tools\StoneEngine.ConsoleVerify\StoneEngine.ConsoleVerify.csproj -c Debug` → exit 0；`dotnet run --project tools\StoneEngine.ConsoleVerify -c Debug --no-build` → exit 0。

| 指标 | 结果 |
|---|---|
| ConsoleVerify PASS | **2003**（P0 基线 1902 → +101，含 SKEL 与 MBS 等） |
| FAIL | **5**（仅既有 SCRIPTDOC：SD01/SD02/SD05/SD09/SD10；无 SKEL/新增 FAIL） |
| `*_ALL_PASS` 段 | 98 |
| **SKEL 断言** | **96 PASS / 0 FAIL**（SKEL00A–H、SKEL01A–E、02A–S、03A–P、04A/B、05A/B、06A–I、07A–H、08A–F、09A–E、10A–C、11A–E、12A–G） |
| `SKEL_ALL_PASS` | 出现 |
| 日志 | `%TEMP%\p1-consoleverify-run4.log`；`tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal` 可从输出读取 |

覆盖：Affine2D/inherit 黄金值；解析/错误码（19 条 SKEL02；图集 16 条 SKEL03）；setup 几何/UV；Bezier/stepped/线性；循环/once/队列/空洞/Seek/TimeScale；事件边界、跨圈、t=0/末帧；六种回调签名、Drain/去重；ResourceManager 引用计数；Binder 幂等/失败保留；组件绑定/API/Update/ManualTick/TimeScale/EventTriggered/Installer/嵌入 shader。

## 5. P1 未完成 / 必须人工验收的部分

1. **GPU 实屏路径**：`SkeletalMeshRenderer.BatchRender` 的真实 GraphicsDevice 绘制、blit 保前层、skeletal.fx 的矩阵/颜色/alpha（NonPremultiplied）像素、sampler 每段切换、状态还原、统计与 `--probe/--shot` 尚未实屏验证；目前仅有 CPU 装配/probe（45/45）与 shader 嵌入/生成验证。
2. **编辑器/Player 端到端**：尚未创建正式 `templates/SkeletalDemo` 夹具工程，也没有本次的 `--shot` 像素对拍图；按评审报告 §7 的 M1/M2/M3 流程人工验收（F6/F5、视口、像素 diff）留待有 GPU 的桌面环境。
3. **0 B/frame 基准**、性能预算、压力场景未测；P1 仅覆盖正确性断言，不含基准（`--bench` 仍未实现）。
4. **AssetDependencyGraph** 的 P1 闭包已实现并通过 Editor 逻辑 probe（`.temp/skeletal-p0/task-10-editor-save.md`），未在真实 GPU 构建中再验。
5. 现有基线：ConsoleVerify 仍有 5 条 SCRIPTDOC FAIL、Editor selfcheck 仍崩溃；未修（保留为既有基线问题，需负责人处理或用户书面豁免）。

## 6. 后续（按方案默认推进）

- P2：MeshAttachment/加权蒙皮/形变、多轨混合与交叉淡化/阈值、IK/Transform/Path 约束、Point/BoundingBox、Skin/SetAttachment、SpineImport 最小版 + 4.x 自编夹具。
- P3a/P3b（默认拆分）：Physics/Clipping/混合模式/事件/存档/完整导入；`IAnimationClipHost` + `.asm` 桥接独立立项。
- P4：编辑器 Viewer/DebugDraw、`.skelb`、DynamicBuffer、SkeletalDemo、`--bench`。
- 无任何 Spine/第三方运行时依赖；后续也不得引入。

---

## 18. P4 Physics 可选渲染插值（2026-12-20，lead）

- 25A §21（v1.10）：`Skeleton.PhysicsInterpolationEnabled`（默认 false）/`PhysicsInterpolationAlpha`（默认 1）/`PhysicsAccumulatorFraction`；`PhysicsConstraintInstance.PreviousOffsets/GetPreviousOffset`；`AdvancePhysics` 每步前快照 previous；`SolvePose(inst, skeleton)` 用 `u=lerp(previous,current,alpha)` 再 base+u×mix；关闭时 alpha=1 保持 P3a-2 行为。
- `SkeletonRenderer.PhysicsInterpolation`（SceneProperty，默认 false）：BindData/重载同步到 Skeleton；`Advance` 在 AdvancePhysics 后、UpdateWorldTransform 前设 alpha=PhysicsAccumulatorFraction。
- SKEL50A：一步 u=(.277778,.000694)；alpha 0/.5/1 → swing.X 50/50.138889/50.277778、swing.Rotation 0/.001389/.002778、arm.Rotation 0/.0001736/.0003472（mix .5）；fraction h/2=.5；previous=0。SKEL50B：关闭后 alpha=.5 仍写当前步；ResetPhysicsState 清 previous/current/累加器。
- 验收：Skeletal/ConsoleVerify build 0 error；ConsoleVerify PASS 2353 / FAIL 5 / SKEL 439 / SKEL_FAIL 0 / `SKEL_ALL_PASS` / `P3B_ALL_PASS`（日志 `%TEMP%\lead-p4-physinterp-cv.log`）。
- 限制：只插值 Physics 偏移，不插值动画骨通道；alpha 用累加器占比（60Hz alpha 常为 0 → 标准 fixed-step 一子步延迟）；不提供外部时钟冻结。

---

## 19. Round 9 终局验收状态（2026-12-20 下午；diagram / task-56 整理，lead 当前树串行复核）

> 本节记录当前树最终自动验收数字、书面豁免与人工待办；**不修改 §13–18 既有验收记录**。**P0–P4 自动验收通过**；**不写「全量回归全绿」**：ConsoleVerify 仍有 H1 既有 5 条 SD FAIL（保留豁免）；**H2 已修复**（Editor selfcheck exit 0 / 8.6s / 57 PASS / 0 FAIL）；GPU 实屏/像素对拍、F3/Profiler 等仍为人工待办；verify-all 仍受 H1 影响。

### 19.1 已确认交付

| 项 | 状态 | 证据 / 摘要 |
|---|---|---|
| Physics 可选渲染插值 | **完成** | §18；SKEL50A/B（2 条）；默认关闭保持 P3a-2 行为 |
| `.skelb` 容器 v1 + 加载器选择（task-47） | **完成** | 25A §22（v1.11）；**SKELBIN 29/0**、`SKELBIN_ALL_PASS`、**SKEL 439**（含 SKEL50 2 条）；STSK+长度+CRC32+原样 UTF-8 JSON payload 的封装容器（**不是紧凑编码/不压缩**）；旧 `.skel` 路径未改 |
| 动态缓冲/统计/DebugDraw（task-48） | **完成** | [25-skeletal-p4-rendering.md](../../25-skeletal-p4-rendering.md)；render probe **235/235**（旧 216 + P4 19）；`BuildInto+AppendSkeleton`/`hero_mesh` 300 帧 **0 B**；Editor 视口 DebugDraw 接线完成、**P4D01–06 6/6**（见 task-52/下）；GPU 真帧手工待验 |
| SkeletalDemo 300（task-50/53/55） | **完成** | [templates/SkeletalDemo/README.md](../../../../templates/SkeletalDemo/README.md)：300 骨架/48 骨/共享 Data=1/单图集；**重建后新包 run7：avgFps=61.94 / windows 69.19,58.58,61.68,60.08 / peakManagedMB 24.1 / active=300 / sharedData=true / result=PASS**（`evidence/run7.*`）；run6=62.49 PASS（修前包）；run1–5 共享负载 avgFps 29–51 FAIL（如实保留）；**`--validate` exit 0 / `PLAYER_VALIDATE_PASS errors=0 warnings=0`**（`evidence/validate-r9.log`）；F3/Profiler 人工复核 pending；WorkingSet 349.2MB 非 250MB 托管预算 |
| Editor Viewer/导入菜单 + DebugDraw 叠加（task-46/52） | **完成（窄探针；真帧人工）** | **P4V 17/17**（`P4VIEWER_ALL_PASS`）；**P4D01–06 6/6**（`SKELDBG_ALL_PASS`；`SceneViewport/SkeletalDebugOverlay.cs` + `EditorOverlay.DrawForEditor` + `UiFlags.ShowSkeletonDebug/ShowSkeletonDebugAll/SkeletonDebugLayers` + 视图→视口叠加菜单）；ImGui 真帧/文件对话框/GPU 真帧人工；Player 运行态 DebugDraw 未做 |
| `--bench`（task-49/55） | **完成（自动）** | Release **`bench-release-4.log`/`-5.log`**：**`SKELBENCH_SUMMARY pass=9 fail=0 blocked=1` → `SKELBENCH_ALL_PASS`、exit 0**；唯一 BLOCKED=**SKELB06G**（GPU draw call 无头）；SKELB09=证据校验 run7 **PASS**（avgFps 61.94、peak 24.1MB、active 300、sharedData=true、windows=[69.19,58.58,61.68,60.08]、passingRuns=2/7、validate=PASS；F3/Profiler 人工 pending）；数值见 §19.2 |
| P4 文档收尾（task-51/56） | **完成** | CHANGELOG / 根 README / docs 索引 / 25A、25、评审、implementation-status 状态头 / P4 rendering / Demo README / 交叉链接；**新增 [使用指南+文档地图](../../25-skeletal-animation-guide.md) 与 [API 参考](../../25-skeletal-animation-api.md)（107 公开类型，自动生成）** |

### 19.2 最终自动化数字（lead 当前树串行；2026-12-20）

- **构建 / 存档**：Engine.sln、Editor.sln、ConsoleVerify Debug **build 0 error**；`verify-save` exit 0（13 阶段 PASS）。
- **ConsoleVerify normal**：**PASS 2405 / FAIL 5**（仅既有 **SD01/SD02/SD05/SD09/SD10**；无新增 FAIL）；**SKEL 439 PASS / 0 FAIL（SKEL00–50）**；**SKELBIN 29/0**；**P3B 7/7**；**P4V 17/17**；**SKELDBG 6/6（P4D01–06）**；五标记 `SKEL_ALL_PASS` / `SKELBIN_ALL_PASS` / `P3B_ALL_PASS` / `P4VIEWER_ALL_PASS` / `SKELDBG_ALL_PASS`。日志 `%TEMP%\lead-r9-consoleverify.log`（TEMP=`C:\Users\STONE\AppData\Local\Temp`）。
- **`--bench` Release（bench-release-4/5）**：**`SKELBENCH_SUMMARY pass=9 fail=0 blocked=1` → `SKELBENCH_ALL_PASS`、exit 0**；唯一 blocked=**SKELB06G**（无头无 GPU draw call；headless segment=1 ≤2 证据 + GPU 人工）。bench-release-5：SKELB01 12.809ms/15；02 17.710µs/20；03 9.085µs/30；04 0.818ms/4；**SKELB04B 8.957ms（信息项、无预算，不参与 PASS/FAIL；release-4 为 7.554ms）**；05 **0B/600f**；06 **1 段 ≤2**；07 **15156B/16384**；08 **max_delta=0**；SKELB09 evidence=run7 PASS（见 §19.1）。日志 `%TEMP%\skeletal-verify\bench-release-4.log` / `bench-release-5.log`。
- **SKELB09（证据校验，非 bench 现场跑 Player）**：读取 `templates/SkeletalDemo/evidence/run7.metrics.log` → `result=PASS`、avgFps=61.94≥59、peakManagedMB=24.1<250、activeSkeletons=300、sharedData=true；**F3/Profiler 人工复核仍 pending**。
- **SkeletalDemo / `--validate`**：新包（01:47:17 重建）**`--validate` exit 0**、`PLAYER_VALIDATE_PASS errors=0 warnings=0`（`templates/SkeletalDemo/evidence/validate-r9.log`）；**run7 61.94fps / 24.1MB / 300 / shared=true / result=PASS**（`evidence/run7.*`，空闲桌面）；run6=62.49 PASS（修前包）；run1–5 共享负载 avgFps 29–51（FAIL，如实保留）。`--validate` 修复=Player validate 分支先预加载启用模块（`GameProjectManifest.Load` + `EngineModuleHost.Load`）再校验；其它直接调用 `GameProjectValidator` 的入口未改。
- **H2 已修复（2026-12-20 下午）**：lead 修改 `src/Editor/StoneEngine.Editor/EditorApp.SelfCheck.cs` 的 `SelfCheckRuntimeExit` 断言比较对象——应恢复为工程设计分辨率 `Project.PlayWindow.VirtualWidth/Height`（旧断言误比启动时被覆盖的编辑 VR 1463x818）；Editor.sln build 0 err；**`Editor.exe --selfcheck` → exit 0 / 8.6s / 57 PASS 行 / 0 FAIL**（日志 `.temp/skeletal-r9-editor-selfcheck-fixed.log`）。**H1 既有 5 条 SD FAIL 仍在（模板已删基线）、保留豁免；verify-all 仍受 H1 影响 → 不写「全量回归全绿」**。
- **任务**：task-46/47/48/49/50/51/52/53/54/55 全部 completed（task-56=本文档刷新）。
- 旧记录：此前的 `lead-p4-final-*` / PASS 2399 / bench pass=8 blocked=2 已被 Round 9 全量串行结果取代。

### 19.3 人工 / 待办 / 豁免（未计入自动 PASS）

- **H2 已修复（不再是豁免项）**：`Editor.exe --selfcheck` exit 0 / 57 PASS / 0 FAIL（`.temp/skeletal-r9-editor-selfcheck-fixed.log`）；见 §19.2。**H1 5 条 SD 基线保留豁免**；verify-all 仍受 H1 影响。
- **GPU 实屏/像素对拍**：动态缓冲 `DrawIndexedPrimitives` 像素、DebugDraw 真帧绘制（Editor 视口 RT）、stencil/裁剪像素 — 仍人工；无头只覆盖数据/统计/计划/fallback/P4D 逻辑（6/6）。**Player 运行态 DebugDraw 未做**。**SkeletalDemo 实屏初步取证（2026-12-20 下午）**：Player `--shot` 1280×720 截图 `templates/SkeletalDemo/evidence/shot-gpu-300.png`（85,515 B；`--smoke=120 --shot-frame=60`）可见 300 个彩色小骨架网格按 20×15 排布、非黑/非空 — 仅人工目视取证，无参考图像素 diff。
- **F3/Profiler**：SkeletalDemo FPS/内存的 F3/Profiler 人工复核 pending（run7 运行期证据已 PASS）；`peakWorkingSetMB=349.2` 非 250MB 托管预算（250MB 指 `GC.GetTotalMemory(false)` 托管堆峰值 24.1MB）。
- **Editor 人工**：`SkeletonViewerPanel` 的 ImGui 真帧绘制、WinForms 文件对话框/`ImportSpineJson` 的 EditorApp 接线未 headless 测（底层 `SpineImportLauncher` 已测）。
- **`--validate`**：SkeletalDemo 路径已修复 PASS；其它直接调用 `GameProjectValidator` 的入口未改。
- **P4 自动验收通过 ≠ 全量回归全绿 / GPU 实屏完成**；不写「全量回归全绿」或 overall/GPU complete。

---

## 17. P3a-2b Clipping 补充验收（2026-12-20，render-assets）

### 17.1 交付

- 25A §20（v1.9）：附件 `type:"clipping"`（`path?`、`endSlot?`、`vertices` 3..65535、`color?`）；单级 stencil 裁剪；clip 起点=clipping slot **之后**，`endSlot` **排除**，省略=draw order 末尾；空/无效/嵌套/顺序 clip 语义；mask 凸扇/凹 ear clipping；`ClipIndex` 加入段键；fallback（StencilEnabled=false / RT 非 Depth24Stencil8）未裁剪顺序绘制 + WarnOnce + stats。
- 新增 `Data/ClippingAttachmentData.cs`、`Runtime/ClippingAttachment.cs`、`Rendering/SkeletalClipMath.cs`；Reader/ Skeleton 工厂/ Slot.Clipping/ AssemblyTypes/FrameBuffer/Assembler/Builder/MeshRenderer 接入；mask 复用 `skeletal.fx` + `MaskWriteBlendState(ColorWriteChannels=None)`，无新 shader；`StencilScope` Write→Test→Erase，blit 在 scope 外，try/finally 还原。
- `hero_clip.skel`（7 slots/2 bones/2 clipping+5 region；复用 hero_mesh 两页 atlas）与 README P3a-2b Clipping 节；probe 216/216（旧 186 + clipping 30）。
### 17.2 自动验收（lead 实跑）

| 项 | 结果 |
|---|---|
| Engine / Editor / Scaffold build | Engine 0 err；Editor 既有 MSB3030 flake 重编 Packaging 后 0 err；verify-save PASS |
| ConsoleVerify | **PASS 2351 / FAIL 5（仅既有 SCRIPTDOC）/ suites 99 / SKEL_PASS 437 / SKEL_FAIL 0 / `SKEL_ALL_PASS`（SKEL00–49） / `P3B_ALL_PASS`（7/7）** |
| SKEL 分组（本轮） | 新增 SKEL44–46 16、47 9、48 9、49 Clipping 24 = **58 条**（379→437）；旧 379 条全 PASS |
| 关键 Clipping 期望 | hero_clip：2 masks；items [pre(-1),in1(0),in2(0),stop(-1),tail(1)]；20v/30i/10tri/4 段（v[4,8,4,4]）；clipA 扇 [0,1,2,0,2,3]、clipB ear-clip [1,2,3,0,1,3,0,3,4]；无效/嵌套/空范围统计；fallback 纯函数/状态 |
| 日志 | `%TEMP%\lead-p3a2b-consoleverify.log`；`%TEMP%\skeletal-verify\consoleverify-p3a2b-final*.log` |

### 17.3 限制/未做

- **GPU 实屏 stencil 像素对拍仍人工**：`ClipMaskDraws>0`/可见裁剪只能真机确认；无头覆盖计划/三角化/段拆/状态纯函数/fallback 统计。
- 单级不嵌套/inverse；clip 仅影响所属骨架；mask 无纹理/羽化/抗锯齿；多边形需为简单多边形。
- 仍待：Editor 导入菜单（Spine JSON 导入动作）、Physics 渲染插值、P3a 总验收/文档收尾；P4（SkeletonViewerPanel/DebugDraw/.skelb/性能/demo/bench/像素 diff）。

---

## 15. P3b `.asm` 状态机桥接补充验收（2026-12-20，editor-save）

### 15.1 交付

- 新增 `StoneEngine.Animation.StateMachine.IAnimationClipHost`：`CurrentClipName`、`IsPlaying`、`IsReady`、`NormalizedTime`、`IsFading`、`HasClip(name)`、`PlaybackSpeed`(get/set)、`Play`、`CrossFade(name,duration)`、`Seek(float)` + `ClipStarted/ClipCompleted/ClipLoopCompleted/ClipEventTriggered`。
- `Animator` 实现接口：新增 NormalizedTime/PlaybackSpeed/IsReady + 事件（转发主 AnimationPlayer 的 Started/Completed/LoopCompleted/EventTriggered，不监听淡出 player，语义与旧 `EnsurePlayerSubscribed` 一致）；Play/CrossFade/Update 主逻辑不变。
- `SkeletonRenderer` 实现接口（track0）：CurrentClipName、NormalizedTime=LocalTime/Duration、IsPlaying、IsFading(entry.MixingFrom!=null)、IsReady(Data/Skeleton!=null)、HasClip=Data.TryGetAnimation、PlaybackSpeed↔track0 entry.TimeScale、Play/CrossFade(loop=`SkeletonRenderer.Loop`)、Seek(float)；在 Play/CrossFade/AutoPlay/AddAnimation 即时成 current 时发 ClipStarted；Advance 用 before/after 快照检测 loop 边界/once 完成发 ClipLoopCompleted/ClipCompleted；DrainEvents 追加 ClipEventTriggered。
- `AnimationStateMachineComponent`：移除 `[DependsOn(typeof(Animator))]`；`_host` 解析优先 Animator 否则枚举组件找 `IAnimationClipHost`（Animation 不反引 Skeletal）；用 `IsReady` + `_pendingState/_pendingFade` + `_wasHostReady` 解决 Animation Order=30 先于 Skeletal=35 的 binder 顺序与重绑重放；Animator 路径零变化。
- `SceneStateMachineBinder`：Animator 旧路径原样（.anim 预载）；非 Animator host 不载 .anim，仅 ready 时校验 `machine.States[].ClipName ∈ SkeletonData.Animations`，缺则 warning；未 ready 延后告警；两者皆无 → warning。`.asm` 格式/语义未改。
- 测试：`tools/StoneEngine.ConsoleVerify/AnimationBridgeTests.cs` P3B01–P3B07（宿主契约、参数过渡 CrossFade(.2)、ExitTime(.6)、命名事件 OnStep→Hit→LoopCompleted→Idle、Loop 策略、Animator 实现接口、运行时 binder 顺序挂起补应用）；Program.cs 在 SKEL 块后挂调用并输出 `P3B_ALL_PASS`。

### 15.2 验证（editor-save；lead 将在最终全量复跑）

- `.temp/consoleverify-p3b4.log`：PASS 2327 / FAIL 5（仅基线）/ `SKEL_ALL_PASS` / `P3B_ALL_PASS`（7/7）；既有 Animation 全套全过；Engine/Editor/Scaffold build 0 err；verify-save PASS。
- 限制：完整 EngineGame+ResourceManager 的 SceneStateMachineBinder 绑定路径无独立用例（P3B07 用等价 LoadAsset→未 ready→BindData→首帧补应用模拟）；编辑器实况改 StateMachineAsset 即时重绑未扩展；未改模块 Order/.asm 格式/既有 SKEL 语义。

---

## 16. P3a-2b 导入器覆盖（2026-12-20，module-catalog；smoke 153）

- 新支持：`animations.constraints` mix 时间轴（Stone 形状 + Spine 原生 ik/transform/path/physics 动画段；缺省字段补齐；未知约束 REF_NOT_FOUND；非法通道 CONSTRAINT_CHANNEL_UNSUPPORTED；非 mix 时间轴 CONSTRAINT_NONMIX_TIMELINE_UNSUPPORTED）；path 附件+path 约束（扁平 vertices→[{x,y}]、y 反、closed/constantSpeed/color、rotation 反；4.2 根级/4.3 type）；Spine 4.2 physics→§17（通道 0/1→bool，0<f<1 严格 ERROR/best-effort 近似；数值显式补默认 strength100/damping1/inertia1/mass1/mix1/limit5000；gravity/wind 标量→[v,0]；fps 忽略；*Global 不支持）。
- 新增 `hero_mix_spine4.3.json` + golden（12 骨/2 slot/region+path/5 约束 ik,transform,path,physics×2；timeline/native 两动画共 18 值运行时校验）；golden 7 skel + 1 skatlas；unsupported 负例改 7 ERROR / best-effort 7 SKIPPED；CLI 校验 golden SHA。
- Smoke **SPINEIMPORT_SMOKE_PASS 153**（+19：MIX 18 + UNS 1）；build 0 error；docs/CodeWiki/26 v1.7 支持矩阵/§7.7/§7.8/限制；未使用真实 Spine 导出。
- 仍不支持：linkedmesh/clipping 导入、加权 bbox、rgb3/alpha2、约束非 mix 时间轴、slider、skin:true、deform 非 default 皮肤、事件 audio/内联载荷、逐分量曲线、atlas pma/rotate/trim/index 等；physics 为自研模型不逐比特兼容 Spine 4.2。

---

## 14. P3a-2b LinkedMesh 补充验收（2026-12-20）

### 14.1 交付

- 25A §19（v1.8）：`type:"linkedmesh"`（parentAttachment/parentSlot?/path?/color?/width?/height?）；继承父 mesh 顶点/权重/UV/三角形/hull，自身 key/path/colors/尺寸；全部皮肤解析后解析父（default 皮肤；支持 alt 先于 default、链式）；循环/不存在/非 mesh 报错；RequiredAtlasRegions 含 own path；deform 以 linked key 独立（不跟随父 deform）。
- 实现：`MeshAttachmentData.CloneAsLinked`；`SkeletonJsonReader` 增加 `LinkedMeshPlaceholder/PendingLinkedMesh/ReadLinkedMeshAttachment/ResolvePendingLinkedMeshes/ResolveLinkedParent`，skins 后置解析；无需改动 Runtime/Rendering（克隆成 MeshAttachmentData）。
- 测试 SKEL48A–I：克隆字段/链式/跨 slot/alt 先于 default；运行时 world 顶点=父；渲染 2 items/6v/6i/2tri/2段；6 个错误码。旧 SKEL02F 改测 clipping（仍不支持）。

### 14.2 自动验收

| 项 | 结果 |
|---|---|
| Skeletal 构建 | exit 0 / 0 error |
| ConsoleVerify（最新含 SKEL48） | **SKEL_PASS 413 / SKEL_FAIL 0 / `SKEL_ALL_PASS`**（旧 404 条全 PASS；SKEL48 新增 9 条） |
| 已知限制 | 克隆式 LinkedMesh：不跟随父 deform；UV 继承父页归一化值、跨页需布局一致；父只能 default 皮肤；与 Spine 动态 linkedmesh 不逐比特一致 |
| 未做 | Clipping、导入器 constraints/Physics/LinkedMesh 覆盖与导入菜单、Physics 渲染插值、P3b（editor-save 进行中）、P4 |

---

## 13. P3a-2b 约束 mix 时间轴补充验收（2026-12-20）

**范围**：`animations.<anim>.constraints.<name>.<channel>` 标量 mix 时间轴（IK `mix`；Transform 四 mix；Path 两 mix；Physics `mix`），单条目与多轨链式合成，四位 Solver 读 effective mix。**未做**：非 mix 属性的时间轴、Clipping、LinkedMesh、导入菜单。

### 13.1 交付

- 新增 `Data/ConstraintMixTimeline.cs`（`ConstraintMixChannel`、`ConstraintMixTimeline`、`DataMix` 默认值）；`ConstraintInstance` 增加 per-frame mix override（`GetEffectiveMix/GetMixOverride/SetMixOverride/ResetRuntimeOverrides`）；`Skeleton.SetToSetupPose` 清 override；`GetConstraintByDataIndex`。
- `SkeletalAnimationState` 单条目走 `ApplyBlended`；`ApplyTrackChain` 新增约束 mix 的 anchor 加权通道（`ConstraintIndex×5+channel`）。
- Solver：IK（SolveIk1/2 传 effective mix）、Transform 四 mix、Path rotate/translateMix、Physics SolvePose 均改读 `GetEffectiveMix`。
- Reader：`constraints` 移入 `AnimationAllowed`；constraints 解析提前到 animations 之前并建 name→Data/DataIndex 映射；`ReadConstraintMixTimeline` 解析/校验/curve/时长/计数；`AnimationData.ConstraintTimelineCount`。
- 25A §18（v1.7）与 README P3a-2b 节；SKEL47A–E 正例 + F–I 错误码；旧 SKEL18AA 迁为未知约束 REF_NOT_FOUND。

### 13.2 自动验收（lead 实跑）

| 项 | 结果 |
|---|---|
| Skeletal / Engine.sln Debug | exit 0 / 0 error |
| ConsoleVerify | **PASS 2311 / FAIL 5（仅既有 SCRIPTDOC）/ suites 98 / SKEL_PASS 404 / SKEL_FAIL 0 / `SKEL_ALL_PASS`（SKEL00–47）** |
| 旧回归 | SKEL00–46 共 395 条全 PASS；新增 SKEL47 共 9 条全 PASS |
| 关键值 | IK mix 0→1→0 → rotation 20/10/0/10/20°；Transform t=.5 rotateMix .5→15°、translateMix .5→hand.X 30；Path t=.5 b1=(3.53915,4.81738)/21.07835°；Physics mix .5/.25→swing.X 50.138889/rot .001389/arm .0001736；A→B 交叉淡化半程 effective mix .5/aim 10° |
| 日志 | `%TEMP%\p3a2b-consoleverify-run4.log` |

### 13.3 发现/限制

- 首轮因 `GetEffectiveMix` 兜底用 1 而非 Data 声明 mix，导致全部旧 IK/Transform/Path/Physics 声明的非 1 mix 回归；已改为 `DataMix(Data, channel)` 并令链式 Setup/Add 用 DataMix；第二轮修两处测试期望（Transform hand base X=40→30、Physics arm 一步 u=.000694×.25）。
- 约束时间轴仅 mix 类通道；IK softness/bend、Physics strength/damping 等不可动画；约束启用/禁用不可时间轴；`animations.constraints` 现为合法。
- 未做：Clipping、LinkedMesh、导入器 constraints 时间轴/Physics 覆盖、导入菜单、Physics 渲染插值、P3b `.asm` 桥接、P4。

---

## 12. P3a-2a Physics 约束补充验收（2026-12-20）

**范围**：单骨 5 通道阻尼弹簧 Physics 约束（`x/y/rotate/scaleX/shearX`）、固定子步 h=1/120s（每次最多 8 步，溢出丢弃计数）、world gravity/wind 投影、父骨惯性、limit/mix、`ResetPhysicsState`、姿态重捕获、与约束排序/`SkeletonRenderer.Advance` 接线。**未做**：约束 mix 时间轴、Physics 渲染插值、Clipping、LinkedMesh、导入菜单。

### 12.1 交付

- **schema/夹具（lead）**：25A §17（v1.6）；`hero_physics.skel`（root/swing/arm；`sway` x/y/rotate gravity[40,0] limit60；`arm_sway` rotate wind[20,0] mix .5 limit .5）；README P3a-2 节（期望值/错误码/迁移）。
- **运行时（lead）**：新增 `Data/PhysicsConstraintData.cs`、`Runtime/PhysicsConstraintInstance.cs`、`Runtime/PhysicsSolver.cs`；`ConstraintType.Physics=3`；Reader `constraints[type=physics]`（字段/范围/错误码）；`Skeleton` 构建 Physics 实例、`AdvancePhysics(dt)`、`ResetPhysicsState()`、`PhysicsStepCount/PhysicsDroppedStepCount/PhysicsAccumulator`、`SetToSetupPose` 重捕获 base（不清 u/ω）；`UpdateWorldTransform` 按排序逐个 `SolvePose`（base+u×mix，幂等）；`SkeletonRenderer.Advance` 在 state.Apply 后调用 `AdvancePhysics(scaled)`；Play/CrossFade/ClearTrack/Seek 重置 Physics 瞬态。
- **测试（lead）**：SKEL44 Physics 解析/实例/排序 + 8 错误码；SKEL45 30/60/144Hz 确定性（120 步、0 丢弃、u≈40.10361/0.40104、arm u≈0.19789）、单次 1s→8 步+丢弃112、非法 dt；SKEL46 limit/mix/reset/idempotency/SetToSetupPose 重捕获/惯性（父骨 0→100→停 → u −20→+20）。旧 `SKEL02E`/`18F` 迁到 `slider`，`18G` 改测 physics 缺 bone。

### 12.2 自动验收（lead 实跑）

| 项 | 结果 |
|---|---|
| Skeletal 单工程 build | exit 0 / 0 error |
| ConsoleVerify | **PASS 2302 / FAIL 5（仅既有 SCRIPTDOC）/ suites 98 / SKEL_PASS 395 / SKEL_FAIL 0 / `SKEL_ALL_PASS`（SKEL00–46）** |
| 旧回归 | SKEL00–43 共 379 条全 PASS；新增 SKEL44–46 共 16 条全 PASS |
| lead 独立 probe | 30/60/144Hz 各 1s 结果逐项相同（u=40.10361/0.40104/0.19789）；单次 1s→8步+丢弃112；limit→u20/b.X30；mix→u100.25903/b.X35.06476；inertia 第2帧 −20/第3帧 +20；reset 回 b.X10 |
| 日志 | `%TEMP%\p3a2-consoleverify-run2.log`；`%TEMP%\lead-p3a2-probe2.log` |

**验收基准**：h=1/120s；`PhysicsStepCount` 30/60/144Hz 各 120；`PhysicsDroppedStepCount=0`；`PhysicsAccumulator≈0`；`sway u=(40.10361,0,0.40104)`、`swing=(90.10361,20,0.40104)`、`arm uRotate=0.19789`/`arm.Rotation=0.09895`。

### 12.3 已知限制/未做

- 自研模型，不宣称与 Spine 4.2 逐比特一致；gravity/wind 是外部目标偏移（非加速度积分），rotate/shearX 使用局部 x×0.01、scaleX 使用局部 x×0.0001 的通道比例。
- 惯性按每次 `AdvancePhysics` 调用的父骨世界位移差分采样（dt=本次 deltaSeconds）；父骨静止时 0；跨帧率严格确定性只对 gravity/wind 静止父骨场景保证（已验证 30/60/144 完全一致）。
- **未做**：约束 mix 时间轴（`animations.<anim>.constraints`）、Physics opt-in 渲染插值、多 Physics 约束同骨耦合、Clipping、LinkedMesh、导入器 Physics 覆盖与导入菜单。这些留 P3a-2b / P3b / P4。

### 12.4 下一步

- **P3a-2b**：Clipping（StencilScope/降级告警、单级、开/关两态）、LinkedMesh、约束 mix 时间轴（ik/transform/path/physics）、导入器覆盖 Physics/LinkedMesh/Clipping/约束时间轴与编辑器导入菜单。
- **P3b**：`IAnimationClipHost` + `.asm` 状态机桥接。
- **P4**：SkeletonViewerPanel、DebugDraw、`.skelb`、DynamicVertex/IndexBuffer、SkeletalDemo/300 骨架、`--bench`、像素 diff。

---

## 11. P3a-1 补充验收（2026-12-20）

**范围**：`slot.dark` + `rgb2`/`rgba2` 暗色时间轴 + 四混合模式（normal/additive/multiply/screen）+ 双色染色；`SkeletonRendererSaveParticipant`（Q2 Save 闭包：Save→Skeletal）+ `verify-save` 骨架往返；事件端到端（`[EventCallback]` 0/1 参、移除/重绑安全）；SpineImport 对 P3a-1 的导入覆盖。**未做**：Physics、Clipping（P3a-2）。

### 11.1 交付

- **schema/夹具（diagram）**：25A §16（v1.5）；`hero_top.skel`（1 骨/4 槽/4 region，同页同采样四 blend → 4 段；additive 用 `rgba2`、multiply 用 `rgb2`、normal/screen 白 dark 旧路径）与 README P3a-1 数值表；§16 冻结 dark.a 忽略、双色启用判据、四 BlendState 公式、段键。
- **运行时（lead）**：`SlotData.DarkColor`/`Slot.DarkColor`；Reader `slot.dark`、`rgb2/rgba2`（复用 `SlotColorTimeline`；`SlotColorKind.Rgb2/Rgba2`；`SlotColorTimelineCount` 计入）、四 blend 放行（未知仍 `UNSUPPORTED_BLEND`）；`SlotColorTimeline.Apply/ApplyBlended` 与多轨 chain 颜色解算扩到 light(0..3)+dark(4..7) 分量；`SetToSetupPose` 复位 dark。
- **渲染（render-assets）**：`SkeletalColorMath`（CPU 参考）；`SkeletalVertex.DarkColor`（COLOR1）与 `SkeletalDrawItem.DarkColor`；`SkeletalVertexAssembler`/`SkeletalRenderDataBuilder` 写入；`skeletal.fx` 双色/预乘 Blender；`SkeletalMeshRenderer.ResolveBlendState/GetShaderBlendMode`：Normal=NonPremultiplied，Additive/Multiply/Screen=自定义 BlendState（One/One、DestColor/InvSrcAlpha、One/InvSrcColor），按段设置；非 Normal 不再跳过/告警。默认白 dark + Normal 保持旧输出。
- **存档（editor-save）**：`Save/SkeletonRendererSaveParticipant.cs`（SaveOrder 170、Key `Skeletal.SkeletonRenderer`、LocalVersion 1；asset/skin/各轨 current 动画名+TrackTime+Loop+TimeScale /附件覆盖/slot Color+DarkColor 覆盖）；`SkeletalSaveRegistration`；`StoneEngine.Save` 新增 Skeletal ProjectReference、`SaveSystemInitializer` 登记、`EngineModuleCatalog` Save.Dependencies 加 skeletal；Scaffold `verify-save` 增阶段 3b（BindData→Save→Load 往返/未绑定安全）。
- **导入器（module-catalog）**：SpineImport 支持 `slots[].dark`、`rgb2/rgba2`、四 blend；`hero_top_spine4.2.json` + golden；自测 **134 PASS**（+14）；文档更新。
- **测试（verification）**：SKEL40 双色 12、SKEL41 四混合/CPU 参考/状态映射 8、SKEL42 Save 往返 3、SKEL43 事件端到端 3（共 +26）；EM06 Save 闭包断言更新；旧 353 条全 PASS。

### 11.2 自动验收（lead 实跑）

| 项 | 结果 |
|---|---|
| Skeletal / Engine.sln Debug | exit 0 / 0 error |
| Editor.sln Debug | 首轮仍遇既有 MSB3030 Packaging pdb/xml flake；重建 Packaging 后 exit 0 / 0 error（§7.3） |
| `verify-save` | exit 0，**13 阶段 PASS**（含新增阶段 3b Skeletal 存档往返）；日志 `%TEMP%\p3a1-lead-verify-save.log` |
| ConsoleVerify | **PASS 2286 / FAIL 5（仅既有 SCRIPTDOC）/ suites 98 / SKEL_PASS 379 / SKEL_FAIL 0 / `SKEL_ALL_PASS`（SKEL00–43）** |
| 旧回归 | SKEL00–39 共 353 条全 PASS；SKEL40–43 新增 26 条全 PASS |
| 导入器 | build 0 error；`--self-test` exit 0，**SPINEIMPORT_SMOKE_PASS 134** |
| lead 独立 probe | dark `ff4040ff` 单轨 t=.5 → dark(128,128,0,255)；A→B 交叉淡化 chain t=.5 → dark(64,64,128,255)（与公式一致）；CPU 双色/混合参考与 shader 代码核对一致 |
| 日志 | `%TEMP%\p3a1-lead-consoleverify.log`；`%TEMP%\skeletal-verify\consoleverify-p3a-final2.log`；`%TEMP%\lead-importer3-selftest.log`；`.temp/skeletal-p3a1/task-39-verification.md` |

**关键验收**：hero_top 4 items/16v/8t/24i/**4 段**（normal/additive/multiply/screen）；`SkeletalDrawItem.DarkColor` = slot.DarkColor × Tint（白 Tint=原字节）；CPU `SkeletalColorMath.StraightRgb`/`BlendReference`；`ResolveBlendState` 属性；dark 五时刻颜色字节；`rgba2`+`rgb2` 互斥错误；Save 多轨/skin/附件/Color/Dark 往返；事件 7 签名、组件移除/重绑不重复派发。

### 11.3 已知限制/未做

- **无 GPU 实屏像素对拍**：四混合与双色目前以 CPU 公式、shader 源码、BlendState 属性与顶点/段断言覆盖；真实像素采样仍属人工。
- 事件端到端未做真实热重载（用 BindData 重绑近似）；未覆盖 attachment.color 非白 dark、Opacity/Tint 半透明组合、Save Next/MixingFrom 丢弃的显式断言、经 RM 未绑定 Rebind、完整 SaveSystem 场景存档（verify-save 3b 覆盖 BindData 往返）。
- dark.a 忽略（只存储/携带）；RGB 全 255 视为关闭（`ffffff80` 也关闭）；`rgb2` 不写 A。
- **P3a-2 待做**：PhysicsConstraint（固定子步/确定性/时间轴）、Clipping（StencilScope 接线/降级告警）、LinkedMesh、导入器完整覆盖与编辑器导入菜单；**P3b**（`.asm` 桥接）；**P4**（面板/.skelb/bench/demo/像素对拍）。
- **流程备注**：本轮后段上游模型账户返回 `ACCOUNT_QUOTA`（HTTP 402），6 个子代理在收尾时被中断；其已落盘代码/文档由 lead 逐项构建、全量测试与 probe 复核后收版（task-36/37/38/40/41 由 lead 复核后关闭）；未完成的独立 risk 审计只留下参考草稿，由 lead 用 CPU 参考/实际 probe 替代核对。

### 11.4 下一步

- **P3a-2**：Physics（固定子步 + 惯性/重力/风 + 可选插值 + 确定性 30/60/144Hz）+ physics 约束时间轴；Clipping（`StencilScope` + 降级告警，单级）；LinkedMesh；导入器完整覆盖与导入菜单。
- **P3b**：`IAnimationClipHost` + `.asm` 状态机桥接（独立正向验收）。
- **P4**：SkeletonViewerPanel、DebugDraw、`.skelb`、DynamicVertex/IndexBuffer、SkeletalDemo/300 骨架、`--bench`、像素 diff。

---

## 10. P2-C2 补充验收（2026-12-20）

**范围**：多轨 `SkeletalAnimationState`（`MixBlend` Setup/First/Replace/Add、交叉淡化、队列、4 阈值、多轨事件、空动画退场）；PathAttachment + Path 约束 + `PathSolver`（positionMode fixed/percent、spacingMode length/fixed/percent/proportional、rotateMode tangent/chain/chainScale、constantSpeed、closed）；`SkeletonRenderer` 多轨/CrossFade 接线；导入器 P2-C1 覆盖。

### 10.1 交付

- **多轨状态机（editor-save）**：新增 [27 号多轨契约](../../27-skeletal-multitrack-state.md)（API/有效 alpha 公式/Apply anchor 加权/阈值/Seek/Clear/最小算例）；改 `Animating/SkeletalAnimationState.cs`、`SkeletonTrackEntry.cs`、`Data/SkeletonTimeline.cs`、`Data/ExtendedTimelines.cs`（Alpha/Blend 支持覆盖 Bone/Attachment/SlotColor/Inherit/Deform/DrawOrder）；`SetAnimation(track,name,loop,mixDuration)`、`AddAnimation(track,...)`、`SetEmptyAnimation/AddEmptyAnimation(int,...)`、`GetCurrent/GetNext(int)`、`ClearTrack(int)`、`Seek(int,...)`、`MaxTracks=16`；旧 0 轨 API 全保留。修复两处：queue mix=0 被接替 previous 的完成帧事件保留（`_keepIntervals`，P1 回归）；空退场到点 1e-7 容差。
- **Path（runtime-core + diagram）**：25A §15（v1.4）；`hero_path.skel`（open/closed 两条 2 段 Bezier；4 骨；constraint path_main）；新增 `Data/PathAttachmentData.cs`、`Data/PathConstraintData.cs`、`Runtime/PathAttachment.cs`、`Runtime/PathSolver.cs`；Reader 解析/严格校验 path 附件/约束；`ConstraintType.Path` 与其他约束按 `(order, 文件序)` 排序求解；`Slot.Path`/`Skeleton.ComputeWorldVertices(path)=true`；path 不渲染、不进 RequiredAtlasRegions。
- **组件（lead）**：`SkeletonRenderer.CrossFade(name,duration)` 真正走 `SetAnimation(name,loop:true,mixDuration:duration)` + ApplyPose；新增 `Play(int track,...)`、`SetAnimation` 0 轨、`AddAnimation(int track,...mixDuration)`、`ClearTrack(int)`、`Seek(int,...)` 便捷；0 轨旧签名保持。
- **导入器（module-catalog）**：SpineImport 扩展 P2-C1：slots rgba/rgb/alpha、inherit、deform、drawOrder、point、boundingbox（Y 镜像/映射/严格+best-effort）；自编 `hero_p2c1` 复合 fixture + golden；smoke **120 PASS**（+25）。仍不支持：rgb2/rgba2、linkedmesh/clipping/path 附件、path/physics 约束、约束时间轴、非 default deform 皮肤等（26 文档）。
- **独立审计（risk-decisions）**：多轨参考模型 60+ 断言通过；发现并验证 queue mix=0 事件 P1 回归修补（最终 `NO_DIFF`）；报告 `.temp/skeletal-p2c2/audit-result.md`。
- **测试（verification）**：SKEL31 多轨基线 6、SKEL32 MixBlend 9、SKEL33 交叉淡化/空退场 5、SKEL34 队列 mix/空动画 4、SKEL35 四阈值 5、SKEL36 多轨事件/Seek/Clear 6、SKEL37 Path 解析/采样/base 4、SKEL38 Path 变体 16、SKEL39 Path 错误码/约束 order/动画共存 18（共 **73 条**）。

### 10.2 自动验收（lead 实跑）

| 项 | 结果 |
|---|---|
| Skeletal / Engine.sln Debug | exit 0 / 0 error |
| Editor.sln Debug | 首轮遇既有 Launcher 发布缺 Packaging pdb/xml flake（MSB3030）；按 §7.3 重建 Packaging 后 exit 0 / 0 error |
| `verify-save` | exit 0，12 阶段 PASS |
| ConsoleVerify | **PASS 2260 / FAIL 5（仅既有 SCRIPTDOC）/ suites 98 / SKEL_PASS 353 / SKEL_FAIL 0 / `SKEL_ALL_PASS`（SKEL00–39）** |
| 旧回归 | SKEL00–30 共 280 条全 PASS；SKEL31–39 新增 73 条全 PASS |
| 独立 lead probe | hero_fx 5 时点 + hero_path base/变体与 README/§15 一致（Path harness 40/40；多轨审计 60+） |
| 导入器 | build 0 error；`--self-test` exit 0，**SPINEIMPORT_SMOKE_PASS 120**；`hero_p2c1` 输出复现 hero_fx 表 |
| 日志 | `%TEMP%\lead-p2c2-consoleverify.log`；`%TEMP%\skeletal-verify\consoleverify-p2c2-final.log`；`%TEMP%\lead-importer2-selftest.log`；`.temp/skeletal-p2c2/task-30-verification.md`、`task-35-verification.md` |

**多轨关键验收**：`MixBlend` 四模式 × alpha .5/1；A→B 交叉淡化 t=0/半程/结束（含旋转最短弧、translate、scale、颜色）；队列 `AddAnimation` 的 mixDuration 与 mix=0 的 P1 事件保留；`SetEmptyAnimation` 退场 45→31.5→0；三链 anchor 权重；四阈值（Event `>=`、Attachment/AlphaAttachment `> max`、DrawOrder `>`、Inherit `>0`）；多轨事件按 track 升序；Seek/Clear/非法参数。

**Path 关键验收**：hero_path L=177.561401；s=[0,24,48] → b0 (0,0)/63.4349°、b1 (14.1566,19.2695)/42.1567°、b2 (35.3713,29.6819)/7.8457°；fixed10、percent .25、constantSpeed、4 spacing、chain/chainScale、mixes、closed.9、closed+chain 全与 README 一致；path 约束/附件解析错误码、与 IK/Transform 的 `(order,文件序)` 顺序、动画/SetSkin/SetToSetupPose 共存、不渲染。

### 10.3 已知限制/未做

- 多轨：`MixBlend.Multiply` 与 `SkeletalStateData` 默认混合时长留 P3；阈值统一按各 entry EffectiveAlpha（非 Spine from/current 角色模型）；无 listeners/完成回调；无逐 timeline 游标优化；链深上限 32；>2 条混合链、非法枚举、TimeScale 负/∞、多轨×hero_fx 全时间轴尚未逐项覆盖。
- Path：非 Normal inherit/负缩放/非共形父的局部角/缩放回写为近似；`L<1e-6`、当前附件非 path、两 mix 均 0 → no-op；open clamp/closed wrap；path 不渲染；Path 约束时间轴、physics 约束、linkedmesh/clipping、rgb2/rgba2、skin:true 仍未实现。
- 导入器：仍未支持 rgb2/rgba2、path/linkedmesh/clipping 附件、path/physics 约束与约束时间轴、非 default deform 皮肤、加权 bbox 等（26 文档）。
- **P2 尚未人工验收**：GPU 实屏/像素对拍（加权变形/绘制顺序/换肤）、0 分配稳态与 `--bench` 属 P4；Editor 面板/.skelb 属 P4。

### 10.4 后续

- **P3a**：PhysicsConstraint（固定子步/确定性）、Clipping、全混合模式/双色、`SkeletonEventDispatcher` 端到端、存档参与者（Q2 Save 闭包）、完整导入、导入菜单。
- **P3b**：`IAnimationClipHost` 抽取 + `.asm` 状态机桥接（独立正向验收）。
- **P4**：SkeletonViewerPanel、DebugDraw、`.skelb`、DynamicVertex/IndexBuffer、`SkeletalDemo`/300 骨架压力、`--bench`、像素 diff、文档/CHANGELOG。
- 全程纯自研；仍无任何 Spine/第三方运行时依赖。

---

## 9. P2-C1 + P2-C0 补充验收（2026-12-19）

**P2-C1 范围**：槽颜色时间轴（`rgba`/`rgb`/`alpha`）、`inherit` 时间轴、`deform` 时间轴（线性绑定空间）、`drawOrder` 时间轴；`Point`/`BoundingBox` 附件；`Skeleton.DrawOrder` 渲染读取与 deform 顶点；`hero_fx` 自编夹具。**P2-C0**：自研最小 Spine 4.x JSON 导入器（不引用任何 Spine/第三方运行时；输入夹具自编）。

### 9.1 交付

- **schema/夹具（diagram）**：25A §14（v1.3）；`TestAssets/Skeletal/hero_fx.skel`（4 骨、5 槽、5 附件：mesh+2 region+point+bbox；动画 `fx` duration=1.0：颜色/inherit/deform/drawOrder；复用 `hero_mesh.atlas`）与 README P2-C1 期望表。
- **运行时（runtime-core）**：新增 `Data/ExtendedTimelines.cs`、`Data/ExtendedAttachmentData.cs`、`Runtime/PointAttachment.cs`、`Runtime/BoundingBoxAttachment.cs`；Reader 解析颜色/inherit/deform/drawOrder/point/bbox 并严格校验；`Bone.Inherit` 可覆盖；`Skeleton.DrawOrder`、`ApplyDrawOrderOffsets/ResetDrawOrder`；per-skeleton deform 缓冲与 `MeshAttachment.ComputeWorldVertices` 自动含 deform；`Skeleton.ComputeWorldVertices` 支持 bbox/point；`AnimationData` 新计数/时长。
- **渲染（render-assets）**：`SkeletalRenderDataBuilder` 改为遍历 `skeleton.DrawOrder`（默认次序输出不变）；`SkeletalDrawItem.SlotName` 新字段；deform 由 runtime 顶点直接带入（不重复应用）；point/bbox 不出 item；probe **186/186 PASS**。
- **导入器（module-catalog）**：`tools/StoneEngine.SpineImport`（csproj 0 PackageReference；仅引用 Skeletal）实现 Spine 4.x JSON→Stone `.skel` + atlas→`.skatlas`；支持 bones/slots/多皮肤/region/mesh/events/动画 bones+attachment+events/ik+transform 约束；逐输出 `SkeletonJsonReader` 读回校验；Y 镜像映射/IKE bend 取反等见 [26-spine-import.md](../../26-spine-import.md)；自编 fixtures + golden；smoke **95 PASS**。P2-C1 的 deform/drawOrder/槽颜色/inherit 时间轴与 point/bbox 在导入器侧**尚未支持**（默认 ERROR，`--best-effort` 显式 SKIP）。
- **测试（verification）**：SKEL25 槽颜色 14、SKEL26 inherit 9、SKEL27 deform 15、SKEL28 drawOrder 11、SKEL29 Point/BBox 10、SKEL30 hero_fx 集成 3（共 +62）。

### 9.2 自动验收（lead 实跑）

| 项 | 结果 |
|---|---|
| Skeletal / Engine.sln Debug | exit 0 / 0 error |
| Editor.sln Debug | exit 0 / 0 error（首轮即通过；既有 Launcher 发布缺 Packaging pdb/xml 的 flake 见 §7.3） |
| `verify-save` | exit 0，12 阶段 PASS |
| ConsoleVerify | **PASS 2187 / FAIL 5（仅既有 SCRIPTDOC）/ suites 98 / SKEL_PASS 280 / SKEL_FAIL 0 / `SKEL_ALL_PASS`** |
| 旧回归 | SKEL00–24 共 218 条全 PASS；旧 ConsoleVerify 段无新增 FAIL |
| 新增断言 | SKEL25–30 共 62 条（颜色/inherit/deform/drawOrder/Point/BBox/hero_fx 渲染集成） |
| 独立 lead probe | `hero_fx` t=0/.25/.5/.75/1 颜色字节、DrawOrder、inherit、deform 顶点、point/bbox、渲染 items/段 全部与 README 一致 |
| 导入器 | build 0 error；`--self-test` exit 0，**SPINEIMPORT_SMOKE_PASS 95** |
| 日志 | `%TEMP%\lead-p2c1-consoleverify.log`；`%TEMP%\skeletal-verify\consoleverify-p2c-final.log`；`%TEMP%\lead-importer-selftest.log`；`.temp/skeletal-p2c/task-27-verification.md` |

