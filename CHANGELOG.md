# 更新日志

本项目遵循 [Keep a Changelog](https://keepachangelog.com/) 风格，版本号采用
[语义化版本](https://semver.org/lang/zh-CN/)。

## [Unreleased]

### 新增

- **骨骼预览界面简化（2026-12-22）**：默认只显示贴图（骨骼/插槽/骨名/包围盒/事件刻度全关）；工具栏「叠加层」统一开关 + 「详情」默认隐藏；左侧动画滚动列表、皮肤下拉、94 插槽默认折叠；时间轴精简；骨骼叠加只画层级连线+关节点+选中骨朝向轴。更新 `P4V10` 默认断言；**PASS 2452 / FAIL 5**、P4V 51/51、Editor 0 error；新版 Editor.dll 已写入 bin（重启生效）。

- **全局异常捕获系统（2026-12-22）**：`StoneEngine.Core.GlobalExceptionGuard`（Capture/RecentExceptions/ExceptionCaptured/AppDomain+TaskScheduler 兜底/临时日志）；`EngineGame.CatchLoopExceptions` 包裹 Update/Draw 主循环；`ImGuiSystem.OnFrame` 改为逐个订阅者隔离；`EditorApp.ExceptionGuard.cs` 异常弹窗（错误/警告 + 堆栈 + 复制/控制台/关闭）并在 F6 运行时异常后 `StopPlay` 回编辑态，绝不终止编辑器；`--exception-guard-test` E2E 验证 PASS（exit 0）；新增 ConsoleVerify `EXC-GUARD`；**PASS 2449 / FAIL 5**、P4V 51/51、self-test 159。

- **InputPipeline 层别名机制（2026-12-22）**：`LayerAliases` 别名表；`RegisterLayer` 自动登记类型名别名（`GamePlayerInputLayer` ↔ `GamePlayer`），新增 `RegisterLayerAlias` / `UnregisterLayerAlias`；索引器、`GetLayer(string)` 及全部按名输入查询统一解析别名；`IInputPipeline` 接口同步。默认类型名别名使 `CurrentScene.InputPipelineImpl.GetLayer("GamePlayerInputLayer")` 不再返回 null（PlayerController NRE 根因）。新增 ConsoleVerify `INPUT-ALIAS`；**PASS 2448 / FAIL 5**、P4V 51/51。

- **Spine 4.3 sequence 附件元数据（2026-12-21）**：`SequenceData`（Count/Start/Digits/SetupIndex/GetRegionPath）挂到 region/mesh 附件；二进制 flags&64 读四整数（不再报不支持）；JSON/Reader 全链路。自编 `selfmade_4.3_sequence_region.skel` 与 `P4V17v`（count3/start1/digits2/setup1 → seq_01/seq_03）；**PASS 2447 / FAIL 5**、P4V 51/51、self-test 159。sequence 时间轴与选帧渲染仍待后续。

- **Spine 4.3 drawOrderFolder 时间轴（2026-12-21）**：`DrawOrderFolderTimeline`（Times/FolderSlots/Orders）+ `Skeleton.ApplyDrawOrderFolder`（只在 folderSlots 当前占位内重排、其余 slot 保留；null=identity）；二进制/JSON `drawOrderFolder` 段全链路；状态机单轨/链式离散路径接入。新增 `selfmade_4.3_draworderfolder.skel` 与 `P4V17u`（t=.5→b,c,a,d；t=1→a,b,c,d）；**PASS 2446 / FAIL 5**、P4V 50/50、self-test 159、Editor 0 error。

- **Spine 4.3 Physics reset 时间轴（2026-12-21）**：`PhysicsResetTimeline` + `animations.<a>.physicsReset [{constraint,times}]`；Reader/导入器全链路；状态机 `LastResetTime` 游标单轨 Apply 跨越 `(prev,t]` 触发 `Skeleton.ResetPhysicsForAnimation`（ResetState + ResetCapture）；loop 回绕/Seek 处理。P4V17q 扩展：reset times=[.5,1]；.4833 非零偏移 → .5 Apply 后归 0。**PASS 2445 / FAIL 5**、P4V 49/49、self-test 159。

- **Spine 4.3 Slider 约束 + SliderTime/SliderMix 时间轴（2026-12-21）**：新增 `SliderConstraintData`/`SliderConstraintInstance`（动画 scrub：骨属性→time、loop/additive、`ApplyAnimationAt` Replace/Add）、`ConstraintType.Slider`、`SliderTime/SliderMix` 属性通道；二进制 type=4 读取（flags、property、动画后 index 回填、slider 时间轴）；JSON 导入器/Reader 全链路；Y 镜像对变号属性翻转 propertyOffset/scale。新增 `selfmade_4.3_slider.skel`/`selfmade_4.3_slider_timeline.skel` 与 `P4V17s`（target.X=5.5）/`P4V17t`（time=.5/mix=.75→target.X=1.875）；**PASS 2445 / FAIL 5**、P4V 49/49、self-test 159、Editor 0 error。

- **Spine 4.3 Transform 完整 From/To 模型（2026-12-21）**：不再限制 canonical；新增 From/To 数据模型（跨属性、多 To、offset/max/scale、clamp、localSource/localTarget/additive）与 `SolveTransform43`（local/world 六属性 From.Value/To.Apply、world→local DecomposeCanonical 回写）；Y 镜像对 offset/max 及跨变号类型 To.scale 取反。新增 `selfmade_4.3_transform_adv.skel` 与 `P4V17r`（跨属性 X→Y、scaleX→scaleY、clamp、local/additive；P4V17n 保持 PASS）；**PASS 2443 / FAIL 5**、P4V 47/47、self-test 159、Editor 0 error。

- **Spine 4.3 Physics 属性时间轴（2026-12-21）**：二进制 physics 时间轴→`constraints.<name>.{inertia,strength,damping,mass,wind,gravity,mix}`（group index=raw−1；reset 警告跳过）；`ConstraintPropertyChannel` 增加 Physics 6 属性，`PhysicsConstraintInstance.Effective*` + `PhysicsSolver` 改读 effective（wind/gravity 标量 X 分量）；导入器/Reader 全链路支持。新增自编 `selfmade_4.3_physics_timeline.skel` 与 `P4V17q`（t=.5 有效值 .7/70/.4/2/2/7/.5；reset 警告、skipped=0）；**PASS 2442 / FAIL 5**、P4V 46/46、self-test 159。

- **Spine 4.3 加权 deform（2I）二进制转换（2026-12-21）**：`ReadDeformTimelines` 对 weighted mesh 改输出官方 `animations.attachments.default.<slot>.<attachment>.deform`（vertices/offset/curve），importer 归一化 2I；旧 2V/unweighted 路径不变。新增自编 `selfmade_4.3_weighted_deform.skel` 与 `P4V17p`（3 顶点/4 影响，PerInfluence=true、DeformLength=8、key0=[1,-2,3,-4,5,-6,0,0]、t=.5=[0.5,-1,1.5,-2,2.5,-3,0,0]）；**PASS 2441 / FAIL 5**、P4V 45/45、self-test 159。

- **Spine 4.3 附件 deform 时间轴 + mesh timelineSlots（2026-12-21）**：4.3 mesh 附件 triangles 后新增的 `timelineSlots` 计数/索引跳读（>0 警告）；4.3 附件时间轴组复用 `ReadDeformTimelines`（default 皮肤、非加权；sequence/加权仍跳过）。新增自编 `selfmade_4.3_deform.skel` 与 `P4V17o`（DeformLength=8；key0=(1.5,-2)、t=.5=(0.75,-1)）；**PASS 2440 / FAIL 5**、P4V 44/44、self-test 159。

- **Spine 4.3 Transform canonical From→To 子集（2026-12-21）**：`SpineBinaryToJson` 读取统一约束 type=2 的 canonical 映射（同属性 1:1、scale=1、无 clamp 范围、localSource==localTarget）；From/To offset 与 offsets 合并为旧 offset；4.3 六 mix（缺省 0）与 local/additive→relative/skin 映射；跨属性/多 To/scale≠1/clamp 范围/分离 local 明确报不支持。新增自编 `selfmade_4.3_transform.skel` 与 `P4V17n`（目标世界角 -20°、世界 X=2.5）；**PASS 2439 / FAIL 5**、P4V 43/43、self-test 159。

- **Spine 4.3 Physics 约束数据（2026-12-21）**：`SpineBinaryToJson` 读取统一约束 type=3 → 旧 `physics[]`（bone、x/y/rotate/scaleX/shearX 影响、limit、fps、inertia/strength/damping、massInverse→mass、wind/gravity、mix）；scaleX 符号解码 scaleYMode（Volume/Uniform）并警告（Stone 无 scaleY 物理通道）；*Global 忽略并警告。新增自编 `selfmade_4.3_physics.skel` 与 `P4V17m`（PhysicsConstraintData 全字段 + skipped=0）；**PASS 2438 / FAIL 5**、P4V 42/42、self-test 159。

- **Spine 4.3 IK scaleYMode=volume + IK 属性时间轴（2026-12-21）**：`IkScaleYMode`（None/Uniform/Volume）× JSON `scaleYMode` 读入/导入透传；`ConstraintSolver` volume 公式与 effective 属性修正（2 骨/compress）。4.3 二进制 IK 时间轴转换 softness/bendPositive/compress/stretch（含独立 softness 曲线）；4.0–4.2 仍只 mix。新增 `SKEL19V`、`P4V17l` 与自编 `selfmade_4.3_ik_timeline.skel`；**PASS 2437 / FAIL 5**、P4V 41/41、self-test 159。

- **Spine 4.3 统一 Path 约束 + path 时间轴（2026-12-21）**：`SpineBinaryToJson` 读取 4.3 `constraints[]` type=1（Path）→ 旧 `path[]`（positionMode/spacingMode/rotateMode flags、rotation/position/spacing、mixRotate/mixX；mixY 忽略并警告）；4.3 path 时间轴组支持 position/spacing/mix（写入 consOut；4.3 动画末尾补 `constraints` 挂载修复）。新增自编 `selfmade_4.3_path.skel` 与 `P4V17j`（path1 percent .25 + position 时间轴 → t=.5 EffectivePosition=.375）。ConsoleVerify **PASS 2434 / FAIL 5**、P4V 39/39、self-test 159；4.3 样本仍 PASS。

- **Spine 4.3 统一 IK 约束（2026-12-21）**：`SpineBinaryToJson` 读取 4.3 `constraints[]` type=0（统一 IK）→ 旧 `ik[]` 映射（order=统一序号；bones/target/flags/mix/softness/compress/stretch/bendPositive；scaleYMode uniform 映射、volume/未知警告）；仍不支持 4.3 Transform/Path/Physics/Slider 统一约束。新增自编最小 fixture `selfmade_4.3_ik.skel` 与 `P4V17i`（arm.ScaleX=1.25 stretch）；ConsoleVerify **PASS 2433 / FAIL 5**、P4V 38/38、self-test 159；4.3 样本仍 PASS。

- **Spine 4.3 二进制基础子集（2026-12-21）**：`SpineBinaryToJson` 接受 4.3；适配 4.3 骨骼布局、非 default 皮肤（bones/constraints 两列表）、统一约束计数（>0 报 `UNSUPPORTED_BINARY_FEATURE`）、动画段顺序（path/physics/slider/attachment/deform/sequence/drawOrderFolder 不支持时报错）、4.3 内联事件时间轴、动画尾 color。`spineboy-ess-4.3` + atlas：PASS（18 骨/20 槽/8 动画/1 事件，skipped=0）。版本选择标签改为「4.3（JSON / 二进制基础子集）」；P4V17g 改为 4.3 PASS、P4V13c 更新；ConsoleVerify **PASS 2432 / FAIL 5**、self-test 159。4.3 统一约束/From*/IK scaleYMode 与新时间轴仍待后续。

- **atlas rotate:90 + 页 UV（2026-12-21）**：`SpineAtlasConverter` 接受 rotate 90/true 并记录 `RegionInfos`；`.skatlas` 解析支持 `rotate:true`（未旋转 w/h，页面占位 h×w）；`RegionAttachment`/`SkeletalRenderDataBuilder`/Editor viewer 按 rotate 90 映射 UV；importer 将官方 mesh regionUV 转为页归一化 UV（含旋转公式）；`rotate:180/270` 仍不支持。spineboy-pro：**PASS，skipped=0**，atlasRegions 30→40。自测 AR-01..03 → **SMOKE_PASS 159**；ConsoleVerify 新增 SKEL51、更新 SKEL03G/G2 → **PASS 2432 / FAIL 5**；P4V37/37。

- **linkedmesh / clipping 导入（2026-12-21）**：JSON importer 支持官方 `type:"linkedmesh"`（parent/parentSlot/默认父皮肤/path/width/height/color；`timelines=false` 警告）与 `type:"clipping"`（end→endSlot、扁平 vertices→{x,y}+y 取反、vertexCount；weighted clipping 跳过）；现代 4.2+ 二进制转换器读取 linkedmesh/clipping（legacy 4.0/4.1 stub 仍待补）。自测新增 LC-01..03 → `SPINEIMPORT_SMOKE_PASS 156`；`UNS-02/07/09/11` 预期更新；spineboy-pro 仍 PASS，仅剩 atlas rotate skipped。

- **加权 mesh deform（Spine 4.x weighted deform，2I）与 legacy 2V 兼容（2026-12-21）**：`MeshAttachmentData.InfluenceCount/DeformLength`；`DeformTimeline.DeformLength/PerInfluence`；`MeshAttachment.ComputeWorldVertices` 对官方 weighted deform 按每权重影响应用 `(dx,dy)`（旧 Stone 2V 仍按每顶点）；state machine deform group 使用 DeformLength。importer 导入官方 `armMesh` weighted deform（2I=14，按官方 arrayCopy 截断 20→14 并告警）；reader 按首帧长度自动区分 2I/2V。legacy42 **skipped=0**（issues: 12, error=0, warning=8；deformTimelines=2）。新增 SKEL16D；P4V17h 扩展；ConsoleVerify **PASS 2430 / FAIL 5**、P4V 37/37、self-test 153。

- **官方 Spine 4.x attachments deform（非加权）与事件关键帧内联 payload（2026-12-21）**：importer 读取官方 `attachments.<skin>.<slot>.<attachment>.deform`，按 offset 归一化补零并 y 取反输出 Stone `deform`（仅非加权 mesh；加权 mesh → `WEIGHTED_DEFORM_UNSUPPORTED`）；事件 keyframe 的 `int`/`float`/`string` 直通并逐 key 覆盖事件定义值（Engine `EventTimeline` 支持）。legacy42 `issues: 12 (error=0, skipped=1, warning=7)`，`deformTimelines=1`，最后仅剩 `armMesh` 加权 deform。P4V17h 扩展断言 deform/event；ConsoleVerify **PASS 2429 / FAIL 5**、self-test 153。

- **IK 非 mix 与 Path position/spacing 约束属性时间轴（2026-12-21）**：新增 `ConstraintPropertyTimeline` / `ConstraintPropertyChannel`（Softness/BendPositive/Compress/Stretch/Uniform/Position/Spacing）；IK softness、bend/compress/stretch/uniform 与 Path position/spacing 可按关键帧覆盖；数值插值、bool 阶梯。JSON importer 转换官方 IK 非 mix 字段与 path.position/spacing；legacy42 `skipped 19→4`，constraintTimelines 18→27。新增 SKEL47J/K；self-test 153（更新 UNS-04/07/09/11 预期）；ConsoleVerify **PASS 2429 / FAIL 5**、P4V 37/37。

- **Transform 六 mix / 负 mix 精确支持 + 官方 4.2 JSON 兼容扩展（2026-12-20）**：`TransformConstraintData` 新增 `MixX/MixY/MixScaleX/MixScaleY`；`ConstraintMixChannel` 新增对应通道；Solver 独立混合 X/Y 与 scaleX/scaleY，负 mix（[-1,1]）反向混合不再截断；二进制 4.0/4.1/4.2 六 mix 数据/时间轴精确输出。JSON importer 接受官方 `mixRotate/mixX/...`、lowercase 骨骼通道、附件 `name`、skin 字段（告警）、`rgba2/rgb2 light/dark`、path 非标准点数归一化、事件多 payload 投影；legacy42 best-effort `skipped 83→19`，constraints 9→10。新增 SKEL21B2/B3；ConsoleVerify **PASS 2427 / FAIL 5**、P4V 37/37、self-test 153。

- **官方 Spine 4.2 JSON 的 best-effort 导入 + 无 atlas 可用（2026-12-20）**：Editor 的 JSON 导入改为与二进制一致默认 best-effort（CLI 仍 strict）；修复 legacy42 阻塞：官方 rgba2/rgb2 的 `light`/`dark` 关键帧拆成主色+暗色时间轴、path 非标准点数按 lengths 归一化、事件多 payload 投影。无 atlas 候选时跳过 atlas 对话框；legacy42 无 atlas → PASS（30 骨/7 槽/2 动画/9 约束；best-effort 跳过 83 项）。新增 P4V17h；ConsoleVerify **PASS 2425 / FAIL 5**、P4V 37/37。

- **atlas 选择对话框不再无条件弹出（2026-12-20）**：选完 `.json/.skel` 后按同目录 `.atlas` 候选自动处理——唯一候选自动使用；0 候选直接跳过（`.json` 可无图集）；仅多个候选时提示选择（同名 stem 优先）。新增 `P4V14c` 自动匹配测试；ConsoleVerify **PASS 2424 / FAIL 5**、P4V 36/36。

- **修复 Spine 版本选择对话框导致 ImGui 断言崩溃（2026-12-20）**：初版 WinForms `Form` 在 ImGui 菜单回调里模态弹出 → `IMGUI ASSERT`（FrameCount ended 不匹配）。改为 ImGui modal（菜单请求 flag → 下一帧根作用域 `OpenPopup` → `BeginPopupModal` + `Combo`）；选完版本点「选择文件…」后才走既有 WinForms `OpenFileDialog`。新增 `--spine-import-version-shot` 取证与截图 `templates/SpineSombreroDemo/evidence/spine-version-modal.png`；`--smoke=200` 实屏验证无断言。改后 ConsoleVerify 仍 **PASS 2423 / FAIL 5**、P4V 35/35。

- **Spine 二进制导入：版本选择 + 4.0/4.1 支持（2026-12-20，第一阶段）**：Editor「资产 → 导入 Spine 数据…」先弹出 **选择 Spine 版本**（4.0/4.1/4.2/4.3；4.3 标注二进制待支持，JSON 仍可用），选择值经 `--spine-version` 传到 CLI 做**文件头版本校验**；不匹配 → `SPINE_VERSION_MISMATCH`；4.3 二进制 → `UNSUPPORTED_BINARY_VERSION` 且不写输出。`SpineBinaryToJson` 增加 4.0/4.1 分支（旧附件格式/无 referenceScale/IK、transform 非压缩字段/4.0 deform 无 timelineType/4.0-4.1 事件 string bool 等）；4.2 回归完成。真实 Spineboy 4.0/4.1 样本 PASS（18 骨/20 槽/8 动画，error=0）；新增 P4V13b/c、P4V17d/e/f/g；ConsoleVerify **PASS 2423 / FAIL 5**、P4V 35/35、`SPINEIMPORT_SMOKE_PASS 153`。文档：[29](docs/CodeWiki/29-spine-binary-import.md)。

- **Spine 4.2 二进制 `.skel` 自动导入；`.spine` 工程不做（2026-12-20）**
  - 新增自研 `tools/StoneEngine.SpineImport/SpineBinaryToJson.cs`：Spine 4.2 二进制 `.skel` → 4.2 风格 JSON → 复用 `SpineJsonImporter` / `SkeletonJsonReader` 读回校验。`SpineImport --spine` 自动识别 JSON/二进制；CLI 语义与报告保留。支持 header/bones/slots/约束数据(IK/transform/path)/skins(region/bbox/mesh/path/point, linkedmesh/clipping 交 importer unsupported)/events/动画(attachment、rgba/rgb/rgba2/rgb2/alpha、bone rotate/translate/scale/shear/inherit、IK/transform mix 时间轴、drawOrder、event、非加权 deform)。限制：仅 4.2；transform 六 mix→四 mix 近似、负 mix 截断；path/physics 时间轴、加权 deform、clipping/linkedmesh、atlas rotate 等沿用 best-effort 跳过；4.3 二进制未接。
  - Editor：**资产 → 导入 Spine 数据…** 接受 `.json`/`.skel`；二进制输入自动 best-effort，产物始终写 `Content/Skeletal/<stem>.skel` + `.skatlas`（不覆盖源）；原始二进制 `.skel` 不再登记为 SkeletonData 资产（AssetCatalog 跳过），避免当坏骨骼显示。
  - 真实夹具：`Fixtures/Binary/spineboy-ess.skel`（18 骨/20 槽/8 动画）与 `spineboy-pro.skel`（67 骨/52 槽/11 动画/15 约束）——best-effort 下 error=0、Stone 读回校验通过。新增 P4V14b / P4V17b / P4V17c；ConsoleVerify **PASS 2417 / FAIL 5**、P4V 29/29、`SpineImport --self-test` 153 PASS。
  - 文档：[29-spine-binary-import.md](docs/CodeWiki/29-spine-binary-import.md)（决策/流程/支持范围/限制）；[26](docs/CodeWiki/26-spine-import.md)、指南、README、设计文档同步。**内部 Stone `.skel`/`.skelb` 仅作缓存/旧测试兼容；用户只维护 Spine 导出源；`.spine` 工程文件不解析。**

- **2D 骨骼动画模块 `StoneEngine.Skeletal`（纯自研；P0–P4 自动验收通过（Round 9）；H2 已修复；H1 基线保留；不写全量回归全绿）**：
  - **模块 / 数据格式**：新增 L2 可选模块 `skeletal`（依赖 `animation`）；数据格式见 [25A](docs/CodeWiki/25-skeletal-format-v1.md)（v1 冻结 + v1.1–v1.11 扩展，P2–P4）：`.skel` JSON / `.skatlas` 文本图集 / `.skelb` 容器；严格错误码+路径、linear/stepped/Bezier；附件 region / mesh（unweighted/weighted）/ point / boundingbox / path / clipping / linkedmesh；约束 IK（1/2 骨）/ Transform / Path / Physics；时间轴 骨通道、槽颜色（rgba/rgb/alpha + dark 的 rgb2/rgba2）、inherit、deform、drawOrder、events、constraint mix；**不依赖、不链接任何 Spine 或第三方运行时**；夹具全部自编（`hero*`）。
  - **运行时 / 渲染 / 集成**：`Skeleton` / `SkeletonData` / 多皮肤 / 变形 / 多轨 `SkeletalAnimationState`（循环、队列、交叉淡化、混合、阈值） / 事件派发；`SkeletalMeshRenderer` + 自研 `skeletal.fx` 分段批渲染（Normal / Additive / Multiply / Screen 四混合、双色染色 `dark`、Clipping 单级模板、deform、LinkedMesh）；`SkeletonRenderer` 组件（`IAnimationClipHost` 与 `.asm` 状态机桥接、存档参与者、`[EventCallback]` 0/1 参、`PhysicsInterpolation`）。
  - **工具 / 示例 / 文档**：自研 `tools/StoneEngine.SpineImport`（Spine 4.x JSON → `.skel` / `.skatlas`，覆盖 P1–P3a-2b 子集；内部 smoke **153**）；[templates/SkeletalDemo](templates/SkeletalDemo/README.md)（300 骨架 / 48 骨 / 共享 `SkeletonData` / 单图集；**重建后新包 run7：avgFps 61.94 / windows 69.19,58.58,61.68,60.08 / peakManagedMB 24.1 / active=300 / shared=true / result=PASS**；run6=62.49 PASS（修前包）；run1–5 共享负载 avgFps 29–51 FAIL 留档；**重建包 `--validate` exit 0 / `PLAYER_VALIDATE_PASS errors=0 warnings=0`**（`evidence/validate-r9.log`）；F3/Profiler 人工复核 pending；WorkingSet 349.2MB 非 250MB 托管预算）；文档 [25 方案](docs/CodeWiki/25-skeletal-animation.md) / [25A 格式](docs/CodeWiki/25-skeletal-format-v1.md) / [25-P4 渲染](docs/CodeWiki/25-skeletal-p4-rendering.md) / [26 导入器](docs/CodeWiki/26-spine-import.md) / [27 多轨](docs/CodeWiki/27-skeletal-multitrack-state.md) / [评审](docs/CodeWiki/25-skeletal-animation-review.md) / [实施验收](docs/CodeWiki/reviews/25-skeletal-animation/implementation-status.md)。
  - **已验收的 P2–P3b**：P2 多皮肤/mesh 蒙皮、IK/Transform、槽颜色/inherit/deform/drawOrder、Point/BBox、Path、多轨；P3a-1 dark/rgb2/rgba2/四混合/存档参与者/事件端到端；P3a-2a Physics 约束；P3a-2b 约束 mix 时间轴、LinkedMesh、Clipping 单级模板、导入器覆盖 153；P3b `IAnimationClipHost` + `.asm` 状态机桥接（P3B01–07）；`SKEL_ALL_PASS`（SKEL00–50）、`P3B_ALL_PASS`；Physics 可选渲染插值 SKEL50A/B。
  - **P4 自动验收通过（Round 9 终局；H2 已修复；H1 基线保留；GPU/人工待办保留）**：Engine/Editor/ConsoleVerify build 0 err、verify-save PASS；ConsoleVerify **PASS 2405 / FAIL 5**（仅既有 SD01/SD02/SD05/SD09/SD10）；**SKEL 439/0（SKEL00–50）**、**SKELBIN 29/0**、**P3B 7/7**、**P4V 17/17**、**SKELDBG 6/6（P4D01–06）**；五标记 `SKEL_ALL_PASS` / `SKELBIN_ALL_PASS` / `P3B_ALL_PASS` / `P4VIEWER_ALL_PASS` / `SKELDBG_ALL_PASS`（日志 `%TEMP%\lead-r9-consoleverify.log`）。`--bench` Release（bench-release-4/5）**`SKELBENCH_ALL_PASS`（pass=9/fail=0/blocked=1，唯一 blocked=SKELB06G GPU draw call 无头）**；SKELB01 12.809ms、02 17.710µs、03 9.085µs、04 0.818ms、05 0B/600f、06 1 段 ≤2、07 15156B/16384、08 max_delta=0；SKELB04B（300×1024v mesh）8.957ms 为信息项/无预算；**SKELB09 改为 evidence=run7：avgFps 61.94 / 24.1MB / 300 / shared=true / result=PASS**（F3/Profiler 人工 pending）。`.skelb` 容器 v1（STSK + 长度 + CRC32 + 原样 UTF-8 JSON payload；**是封装容器，不是紧凑编码/不压缩**）；动态顶点/索引缓冲复用 + 渲染统计 + `SkeletalDebugDraw`（render probe **235/235**；hero_mesh 300 帧 **0 B**）；Editor Viewer/导入菜单（P4V 17/17）+ DebugDraw 视口叠层（P4D01–06 6/6）；SkeletalDemo run7 PASS + validate exit 0；task-46..55 全部完成。**H2 已修复**：Editor `--selfcheck` **exit 0 / 8.6s / 57 PASS / 0 FAIL**（`EditorApp.SelfCheck.cs` 断言改为工程设计分辨率；`.temp/skeletal-r9-editor-selfcheck-fixed.log`）。**不写「全量回归全绿」**：H1 既有 5 条 SD FAIL 仍在（模板已删基线）、保留豁免；verify-all 仍受 H1 影响。**人工待办**：GPU 实屏/像素对拍、DebugDraw 真帧、F3/Profiler、Player 运行态 DebugDraw。H4 预算裁决见 25 §12。
  - **文档（Round 10 新增）**：新增 [2D 骨骼动画使用指南 + 文档地图](docs/CodeWiki/25-skeletal-animation-guide.md) 与 [API 参考](docs/CodeWiki/25-skeletal-animation-api.md)（反射导出的 107 个公开类型完整签名 + XML 摘要）；根 README/docs 索引已加入口（25-GUIDE / 25-API）。

- **修复 RenderManager 同层多批次误报“RT 自我采样”（2026-12-20）**：同一 `RenderLayer`（如 `Default (50)`）同时有 `SkeletonRenderer` 与 `SpriteRenderer` 两个批次时，`RenderGroup` 在层内 ping-pong 后 `RenderLayerChain` 仍拿进入本层时的 `outputTarget` 比较，误判“未写本层 RT”，每帧 WARN 并多切一次双缓冲（90 帧 24 次告警；画面会自动纠正）。现以 `RenderGroup` 返回后的当前 target 判断 `wroteOwnTarget`：复现场景（3 个 Sombrero + 矩形 Sprite，同层 50）`--smoke=120` 的 RT 告警从多次降到 **0**；日志/截图见 `templates/SpineSombreroDemo/evidence/rt-self-sample-*`。

- **骨骼动画状态机模块 + 只读骨骼详情预览（2026-12-20）**：① 复用通用 `.asm` 状态机与 `GraphEditorPanel`：图编辑器 `clip` 候选 = `.anim` ∪ 全部 `.skel/.skelb` 动画名（`CollectStateMachineClipNames`）；新菜单「资产 → 新建 → 骨骼状态机…」/ 预览面板「据此新建骨骼状态机…」→ `SkeletalStateMachineScaffold.FromAnimations` 按动画去重保序铺状态（默认首动画、3 列布局）并写 `Content/AnimationStateMachines/<stem>_fsm.asm`、打开既有图编辑器；编辑按钮只在确有同名 `.anim` 时显示。运行时仍走 P3b `SkeletonRenderer : IAnimationClipHost` + `AnimationStateMachineComponent`。② `SkeletonViewerPanel` 三栏详情（只读）：右栏「骨骼」层级树+局部/世界变换/骨尖、「动画」分类计数+逐时间轴明细+事件、「约束」摘要、「概览」；`SkeletonViewerState.GetBones/GetAnimationDetail/GetConstraints/SelectedBoneIndex`；新增 `--skeleton-viewer=<path>` Editor 取证参数。③ 测试 P4V18–23（骨骼/变换/动画轨道/约束/脚手架/图往返）PASS、`P4VIEWER_ALL_PASS`；既有 FAIL 仅基线 SD01/02/05/09/10。另外，`SkeletonViewerPanel` 新增 **贴图预览选项**：中栏「贴图」复选框（默认开）；优先经 Catalog 用 `AtlasName` 找 `.skatlas`、按页名找 PNG，失败回退 `Content`/同目录路径；`SkeletonViewerGeometry` 生成 region 四边形/mesh 三角形并用 ImGui `AddImageQuad` 绘制，保留线框叠加；无图集/纹理自动回退线框并提示；关闭/重载释放纹理。修正预览 Y 投影（旧线框上下翻转）；`ShowTexture` 默认 true；新增 P4V24/24b（几何 + 路径回退），ConsoleVerify **PASS 2413 / FAIL 5**、**P4V 25/25**、`P4VIEWER_ALL_PASS`。**随后修复实屏反馈**：① 面板每帧 `Advance`（旧版未调 → 时间永远 0.000s）；② `GetBounds` 改当前姿态 region/mesh 内容 AABB（不再混入名义 500×950 把框画歪）；③ 预览支持滚轮缩放（0.1–16×，鼠标锚点）/中键右键拖动平移/双击重置；④ 贴图预览 Y 投影改为与 skeleton 同向。新增 P4V25；ConsoleVerify **PASS 2414 / FAIL 5**、**P4V 26/26**、`P4VIEWER_ALL_PASS`。 **再修预览骨骼线框**：Sombrero 所有 setup rotation=0，旧线框只画 `origin→+X×Data.Length` 且无父子连线 → 看起来像“一个点+统一向右”；现补父骨→子骨层级连线（选中/父链金色）、短轴箭头（18/26px，不再按 Data.Length 拉长）与关节，关系清晰；截图更新。文档：[28-skeletal-state-machine-and-viewer.md](docs/CodeWiki/28-skeletal-state-machine-and-viewer.md)。

- **免费 Spine 完整角色示例新工程 `templates/SpineSombreroDemo`（2026-12-20）**：从 `GenielabsOpenSource/spine-animation-ai`（commit 702b7168）下载免费（PolyForm Noncommercial 1.0.0，仅非商业）Spine 4.2 完整 Sombrero（`examples/sombrero/sombrero.json/.atlas/.png` + LICENSE，原文件存 `assets_src/`；16 骨/10 region/1 个 2s `idle`），经自研 `StoneEngine.SpineImport` 严格模式 PASS（1 anim/14 轴/0 error；4 条 overshoot `CURVE_X_CLAMPED` WARN）。为真实 4.2 导出补强导入器：**translate 8 元逐分量 Bezier 拆 `translateX`/`translateY`**；overshoot `cx>1` 钳制并 WARN（`--self-test` 仍 153）。新 `.smgproj`：3 个完整 Sombrero 实例错峰 0/0.6/1.2s 循环 `idle` + `SombreroShowcase`（P 暂停、R 重播、1/2/3 速度）；Editor 构建、`--validate` PASS、`--smoke` PASS、`--shot` 两帧截图。**早先误用的 `skeleton.json` 是上游简化骨棒版（15 骨/12 矩形/6 示意动画，肢体本身分离），已从工程移除；不是解析错误。** 详见 [README](templates/SpineSombreroDemo/README.md) 与 26-spine-import §6.2。**许可仅非商业；未引入 Spine Runtime。** 另修：导入器不再把 Spine `skeleton.x/y`（AABB 元数据）当 Stone 根偏移（旧版取反成 250 导致角色右移、锚点落左下；现写 0 + `SKELETON_AABB_XY_IGNORED` INFO）。`SkeletonRenderer` **复用 Sprite 锚点系统**：`Anchor`（`PivotPreset` 枚举，与 Sprite 同枚举/映射/内容方向语义）+ `Pivot`（0.0–1.0 归一化，按 setup 内容 AABB，`EnabledWhen=Anchor==Custom`，双向 SyncProperties，setter 夹紧）；`AnchorPoint` 解析为局部像素锚点，渲染/DebugDraw 按 `(v−AnchorPoint)×Flip×NodeWorld`；未显式设 Pivot 时保持旧行为（skeleton root）。示例 `Anchor=BottomCenter` / `Pivot=[0.5,1]`（脚底中心）。锚点枚举与 0..1 归一化沿用 Sprite 交互，但映射按**锚点在内容上的位置**（TopRight=右上角；修正了上一版照搬 Sprite“内容方向”反向映射：TopRight 曾落到左下）。**按包围盒选中**：`ScenePicker` 对 SkeletonRenderer 用 `TryGetWorldPickBounds`（当前姿态 region/mesh world AABB，含锚点/Flip/节点矩阵），`EditorOverlay` 选中框同源；点击角色任意部位即可选中（旧版只能点原点 10px）。Editor/ConsoleVerify build 0 err，`--validate` PASS、`--smoke` PASS、`--shot` 两帧通过。

- **可选视频模块 `StoneEngine.Video`（模块 ID `video`）**：
  - `VideoPlayer`（现为抽象基类，统一入口 `MediaPlayer`）继承 `Sprite`，播放中的每一帧解码为 RGBA8888 并实时上传到组件持有的普通
    `Texture2D`（`Texture` / `CurrentFrameTexture`）；图层/排序/变换/尺寸/颜色与 `Tex2DMaterial`
    自定义 Shader/Effect/材质参数全部复用既有 Sprite 渲染管线，可作为纹理参数交给任意 Effect/SpriteBatch；
    支持 `Play/Pause/Stop/Seek`（回退关键帧后精确到目标帧）、循环、`PlaybackSpeed`、`PlayOnStart`、
    `UpdateOrder`、`Volume`、`FramePresented` 事件、手动 `Advance(TimeSpan)` 时钟；
  - **容器音频轨同步播放**：`FFmpegAudioDecoder` 用 libswresample 把最佳音频轨统一转为 48 kHz / 立体声 / S16LE PCM，
    `VideoClip` 缓存并跨播放器共享；`VideoPlayer` 通过 `DynamicSoundEffectInstance` 按 100ms 缓冲排队播放，
    与 `Play/Pause/Stop/Seek/Loop/PlayOnStart` 同步起停、归位与回绕；`Volume` 场景属性（0–1）控制音量；
    `PlaybackSpeed` 在 0.5–2× 用 Pitch 同步音调速率（超范围仅视频时钟精确）；无音轨、音频设备不可用或解码失败时
    自动静音降级并记日志；新增 `HasPlayableAudio` / `AudioDuration` 只读属性；
  - `VideoClip`（媒体元数据 + 独立解码器工厂）、`IVideoDecoder` 与 `FFmpegVideoDecoder`（FFmpeg 8.1
    LGPL 软件解码，RGBA 转换、帧时间戳归一化、当前/预读帧双缓冲、TS seek 落点异常自动从头重解）；
    支持 MP4/MOV/M4V/WebM/MKV/AVI/WMV/FLV/MPEG-TS/OGV/3GP 等（由 FFmpeg 解码器决定）；
  - `VideoClipLoader : IAssetLoader<VideoClip>` 与 `assets.json` 类型 `VideoClip`；资源管理器新增
    `IEngineModule.OnResourceManagerInitializing` 钩子（在内置加载器之后、默认清单之前），Video 模块在该钩子
    登记加载器/别名；`SceneVideoBinder` 在 `OnSceneInitialized`/EditorScene 按 `MediaPlayer.ClipName` 装载并管理
    `ResourceManager` 引用计数；组件被移除/节点释放时自动归还解码器、帧纹理与资源引用；
  - 编辑器接入：`AssetKind.Video` / `AssetCatalog.Videos` / `ScenePropertyAssetType.Video`、视频扩展名分类、
    清单 `VideoClip`、检查器视频下拉与 `Play/Pause/Stop` 场景方法按钮、视频资产预检引用校验、模块分组「视频」；
  - 安全三包按模块裁剪 FFmpeg：启用 `video` 保留 `StoneEngine.Video`、`FFmpeg.AutoGen` 及 7 个 FFmpeg 原生库
    （约 130MB，win-x64）和 LGPL 许可文本；未启用时从暂存宿主 `runtimes/*/native` 与根目录删除并清理 `deps.json`；
  - 依赖：`FFmpeg.AutoGen` 8.1.0（MIT 绑定）+ `Joshooaj.FFmpeg.LGPL.win-x64` 8.1.2（LGPL-3.0 FFmpeg 原生库），
    许可文本与说明见 `THIRD-PARTY-NOTICES.md`、`licenses/FFmpeg/LICENSE.LGPLv3.txt` 与
    [视频播放文档](docs/CodeWiki/24-video-playback.md)；
  - 回归：`ConsoleVerify VIDEO_ALL_PASS`（VIDEO01–VIDEO43 + VIDEO04A/B：9 个真实容器/编码夹具的元数据/45 帧顺序解码/RGBA/
    时间戳/EOF/精确 Seek 矩阵、内存来源、AAC 音轨→48kHz 立体声 PCM 非静音校验、无音轨降级、无头 MediaPlayer 状态机/循环/倍速/事件/清理、ResourceManager+清单+
    SceneVideoBinder 引用计数（含清空 ClipName 卸载）、模块目录/脚本程序集/场景属性/编辑器资产管线）；`MB08/MB16` 扩展 FFmpeg 裁剪断言，
    新增 `MBV1–MBV5` 覆盖启用 video 的模块构建/引擎包/校验/deps/清单。
  - 实机验证：临时工程（`EnabledModules=[rendering,script,resources,video]`，H.264/AAC MP4 + 场景中的
    `VideoPlayer`，自动播放/循环/2× 缩放）经 Editor `--build` 生成受保护三包并得到
    `PLAYER_VALIDATE_PASS`；直接运行 Player（明文 manifest，`--smoke=30 --shot --shot-frame=5 --probe`）
    退出码 0，640×360 截图中可见 320×180 居中的真实视频帧（160×90 放大），probe 报告 `tex=160x90`；
    另有 `--smoke=8` 的 `PLAYER_SMOKE_PASS`。
  - `templates/VideoDemo` 示例工程：`Assets/friday.mp4`（MDN CC0、带真实可听 AAC 音轨）使用 `MediaPlayer` 经安全三包构建后运行，
    Player 日志确认 `[MediaPlayer] 音频经由 AudioSystem 播放：分类=SFX，48000 Hz 立体声 / 16-bit，时长 6.15s` 与音频缓冲提交，
    1024×768 截图中可见 1.25× 居中的 640×480 视频帧；素材来源/许可记录在工程 `ASSET_SOURCES.md`。
- **`MediaPlayer` 媒体组件（`StoneEngine.Video.MediaPlayer`）**：
  - `sealed`，继承抽象基类 `VideoPlayer` 并标注 `[UniqueComponent]`：一个组件同时拥有视频放映（Texture2D 实时帧、Shader 材质）与
    `AudioSource` 风格音频设置；同一节点无法重复添加第二个 `MediaPlayer`；
  - 装载视频时自动拆分两条轨：视频轨沿用 `FFmpegVideoDecoder`，音频轨由 `FFmpegAudioDecoder` 单独解码为
    48 kHz 立体声 PCM；检查器分为「Video」（ClipName/PlayOnStart/Loop/PlaybackSpeed/UpdateOrder）与
    「Audio」（Volume/Category/Pitch/Pan/Spatialized3D/MinDistance/MaxDistance/PanRange，默认值与 AudioSource 对齐）
    两组分别编辑；
  - 音频经新增的 `AudioSystem.PlayDynamic(DynamicSoundEffectInstance, …)` + `SoundChannel` 声道池接入现有音频系统：
    分类/主音量/静音、`PauseAll/ResumeAll`、淡变、Pitch/Pan、2D 空间距离衰减与声像统一生效；`SoundChannel`
    新增 `Category` 可写与 `IsBoundTo(instance)`，MediaPlayer 在音频播完、声道被池回收/复用前安全解耦；
    无 AudioSystem 时退回 VideoPlayer 的直连 `DynamicSoundEffectInstance`，无设备/无音轨自动静音降级；
  - `VideoPlayer` 的音频钩子改为 `protected virtual`（StartAudioAt/PauseAudio/StopAudio/ApplyAudioPlaybackRate/
    ReleasePlaybackResources/OnVolumeChanged，Advance virtual），使子类可替换音频输出而不改视频逻辑；
  - **统一视频播放入口**：`VideoPlayer` 改为 `abstract` 基类（构造函数改 `protected`、移除 `[UniqueComponent]`），
    不再被 `SceneComponentRegistry.ScanAssembly` 注册、不再出现在编辑器「添加组件」菜单，也不能 `AddComponent<VideoPlayer>()`；
    不保留旧场景 `StoneEngine.Video.VideoPlayer` 组件兼容，请统一改用 `MediaPlayer`。演示场景与文档同步更新；
  - 模块目录：`video` 新增直接依赖 `audio`（启用 video 自动启用 audio）、`CatalogVersion` 升为 **3**；
    VideoDemo 场景改用 `MediaPlayer`；回归新增/更新 `VIDEO31`（VideoPlayer 抽象且未注册、显式 Register 被拒，MediaPlayer 是唯一注册项）、
    `VIDEO33–VIDEO38` 与 `MBV5` 依赖闭包断言。
- **时间缩放系统作用于视频/音频时间轴（`ITimeScaleAware` + PCM 重采样）**：
  - Core 新增 `ITimeScaleAware.OnEffectiveTimeScale(float)`：`SceneManager` 把根场景 `TimeScale`、`Scene.Update` 把子场景
    `TimeScale`（并修复此前子场景未应用自身 TimeScale 的问题）累计到 `CurrentUpdateTimeScale` 并传入 `NodeTree`；
    NodeTree 按与 `GetSelfTime/GetChildTime` 完全一致的 Multiply/Override/SelfOnly/Absolute 规则计算节点累计因子，
    在每个组件 Update/FixedUpdate 前通知；`Node.CurrentEffectiveTimeScale` 为本帧有效因子；
  - `VideoPlayer` 实现 `ITimeScaleAware`，新增只读 `EffectiveTimeScale` 与 `EffectivePlaybackRate = PlaybackSpeed × EffectiveTimeScale`；
    视频时钟仍直接使用 NodeTree 已缩放的 GameTime（不重复乘因子），音频设备通过同一因子重采样，解决降低时间缩放时
    声画仍按原速（或音频不减速）的问题；时间缩放/倍速变化时从当前视频位置重建音频缓冲队列，0× 冻结时暂停音频、恢复后续播；
  - 新增 `PcmResamplingReader`：对 48 kHz 立体声 S16 PCM 做任意正速率输出（1× 零重采样直通，其他速率线性插值、
    小数帧游标跨块连续），替代此前仅靠 `SoundEffectInstance.Pitch` 的 0.5–2× 限速；`MediaPlayer.Pitch` 回归为纯用户音高，
    仅透传 AudioSystem 声道 Pitch；`MediaPlayer` 与基类直连回退路径共用同一套重采样/时间缩放逻辑；
  - 节点树增删节点时对无 `Scene` 的独立 `NodeTree`（Game 为 null）做空安全，便于无头测试驱动真实 NodeTree；
  - 回归新增 `VIDEO39`（重采样 0.25×/0.5×/1×/2× 帧数与 440Hz 音调比例）、`VIDEO40`（NodeTree 有效因子/视频推进：
    节点 0.5×、倍速 2×、场景基因子 0.25×、冻结 0×）、`VIDEO41`（父子 Multiply、父 SelfOnly/Absolute）；
    真实 VideoDemo 以场景 `TimeScale=0.5` 重构建运行，日志确认 `有效速率=0.50x` / `时间缩放=0.50x`，7 秒长跑未循环。
- **节点禁用/启用与媒体音频生命周期修复**：
  - `VideoPlayer` 监听所属节点 `EnabledChanged`（`NodeTree` 跳过禁用节点更新，不会调用组件 `OnDisable`）：
    节点禁用时若正在播放则记录 `_pausedByNodeDisable` 并 `Pause()`（视频时钟停、音频暂停）；重新启用时从原位置
    `Play()` 续播，不重载剪辑、不重建第二个音频输出，连续多次禁用/启用不再叠加声音；
  - 组件在节点禁用期间被禁用时保留标记，组件重新启用且节点可用后再续播；节点初始禁用时 `OnEnable` 检查
    `Node.Enabled` 与父链，`PlayOnStart` 不偷跑（`LoadClip`/`BindClipFromResource` 同样守卫），首次启用节点才自动播放一次；
  - 编辑器 `EditorApp.ReloadScene` 旧场景策略默认由 `UnloadContent` 改为 `DestroyImmediately`：旧场景节点此前既不
    Update 也不销毁，MediaPlayer 音频（音频设备独立于场景刷新）会持续出声，每次切换节点 Enabled 重建场景再启动一份新
    音频而叠加。现在销毁旧场景 → 组件 Dispose → `MediaPlayer` 停止并释放 AudioSystem 声道（AudioSource 等同样受益）；
  - 回归新增 `VIDEO42`（节点禁用暂停/启用续播、位置与剪辑引用保持、连续 4 次切换无重载）与 `VIDEO43`（初始禁用节点
    +PlayOnStart 不偷跑、首次启用自动播放）；真实 VideoDemo 临时副本把 FridayVideo 节点初始 `Enabled=false` 构建运行，
    退出码 0 且日志无任何 MediaPlayer 音频启动记录；`VIDEO24` 场景绑定 PlayOnStart 测试显式启用节点以符合新语义。
- **引擎功能模块接入系统**：必要模块固定为渲染、脚本、资源管理；Audio/Physics/Animation/
  Particles/Triggers/Tilemap/GUI/AI/Save/Video 为按需可选模块，带自动依赖闭包与额外第三方引用（Physics→Aether）。
- **新建项目三步向导**：项目名称/路径 → 引擎功能模块配置 → 确认创建；每一步校验通过才能下一步；
  支持已有工程「项目 → 引擎功能模块…」设置窗口。
- 脚本工程 `.Scripts.csproj` 按启用模块生成 ProjectReference，并禁传递引用以防可选模块命名空间泄漏；
  运行期 Roslyn scope 与脚本工程/构建预检/Player 使用同一模块解析结果。
- 构建输出按模块配置裁剪未启用模块 DLL/PDB/XML、模块独占第三方与 deps；GameProjectValidator 双向校验模块 DLL。
- Player 改为动态模块宿主：可选模块以 `[ModuleInitializer]` 自注册 `IEngineModule`，
  按 `game.json.EnabledModules` 加载并驱动服务注册、场景绑定、Tick；SceneAssets/Script 已去可选模块硬依赖。
- **受保护三包构建/发布**：所有构建（F5 / Headless `--build` / Release）输出目录只含
  `<项目名>.exe`（单文件 Launcher + 加密 SEP2 引擎载荷 + footer，可直接双击）、
  `<项目名>.gpkg`（AES-256-GCM 加密资产包）、`<项目名>.spak`（加密脚本包）；
  不再生成 `Content/`、`Scenes/`、`Scripts/`、`game.json`、`Player.exe` 等明文文件。
- Launcher 自解压引擎包并解密资产到受控缓存，K_game 经环境变量传给 Player（`--save-root/--log-dir` 存用户数据）；
  `--smoke/--shot/--probe/--gui-resize-test/--validate` 等参数全量透传；旧明文 `--manifest` 与旧 ZIP 包保留只读兼容。
- **真正的渲染分辨率**：「引擎设置 → 渲染 → 渲染分辨率」支持 Native / Scale（0.25–4.0）/ FixedHeight
  （≥180，360p/540p/720p/1080p 快捷）；配置随 `.smgproj` 与 `game.json` 持久化，仅影响世界层离屏 RT，UI 原生 1:1。
- **新建工程默认停靠布局**：无 `imgui.ini` 的工程首次进入编辑器时用原生 DockBuilder 建立
  左「层级」、中「视口」、右「检查器」、底「场景/内容/控制台/欢迎」tabs 的游戏编辑布局；已有 `imgui.ini` 不覆盖。
- 编辑器创建管线补齐 `Directory.Build.props`；新工程首次打开即有可用的默认布局。
- **图标化文件/内容资源管理器**：重写「内容」与「项目文件」面板为 Unity 风格两栏（左栏只显示文件夹
  层级展开/折叠；右栏只以“大图标 + 图标下方名称”的网格显示当前文件夹下的文件，不显示子文件夹），
  支持懒加载、选中、双击打开、右键、拖拽；详情/纹理预览栏已删除；默认底部 tabs 高度调为 34%。
- 编辑器图标系统：`src/Editor/Resources` 的文件夹/文本/图像/引擎 Logo 映射，未知格式与引擎特殊格式
  回退 `stone_engine_logo.png`；`stone_engine_logo_icon.ico` 嵌入 Editor/SelfCheck/Launcher/Player exe，
  并在编辑器启动时通过 `WM_SETICON` 设置窗口/任务栏图标（快捷方式继承 exe 图标）。
- 文件/文件夹右键快捷操作：新建文件夹/文件、重命名、删除；新建/重命名带模态输入框与重名/非法字符/越界校验；
  删除必须二次确认，并经 `Microsoft.VisualBasic.FileIO.FileSystem` 移入系统回收站（不是永久删除），
  `Content`/工程根目录禁止重命名与删除。
- 图标精简：删除 `csharp_script_file_icon.png` / `json_file_icon.png` / `xml_file_icon.png` / `fx_file_icon.png`
  四张低分辨率位图；C#/JSON/XML/FX 统一使用 `text_file_icon.png`，改由 ImGui 原生文本徽标
  （`C#`/`JSON`/`XML`/`FX`）绘制在图标右下角；引擎特殊格式仍回退 `stone_engine_logo.png`。
- 接入新资源 `image_file_icon.png`：常见图像格式（`.png/.jpg/.jpeg/.jpe/.jfif/.gif/.bmp/.tif/.tiff/.webp/.tga/.dds/.ico/.svg/.avif/.heic/.heif`）
  使用图像图标，并用 ImGui 原生文本在右下角标注格式大写扩展名（PNG/JPG/JPEG/GIF/BMP/TIFF/WEBP...）；
  图像扩展名从引擎特殊格式列表中移出，不再回退为引擎 Logo。
- 回归：ConsoleVerify `FILEICONS_ALL_PASS`（FI01–FI14）。
- **2D 几何节点预设**：新建节点菜单新增 `2D → 圆形 / 椭圆 / 三角形 / 矩形 / 正方形 / 圆角矩形 / 菱形 / 线段` 共 8 种。
  不新增引擎节点/组件类型：每个预设是普通 Node + 现有 Sprite，白色透明形状 PNG 由编辑器按需生成到
  `Content/EngineContent/Shapes/`（默认浅蓝着色，可在 Sprite 中改色/缩放/旋转/排序）；保存、重开与构建沿用 Sprite 资产管线。
- **节点剪贴板与默认视口右键菜单**：无选中时右键提供「添加节点（2D 预设 / 普通节点 / 更多节点类型…）」、
  「粘贴到根节点」、「视口放大 10% / 缩小 10% / 重置 100%」；选中节点时提供「添加子节点」「复制」「原地复制」
  「粘贴」「剪切」「聚焦到节点」「删除节点」。复制/剪切使用进程内子树快照，粘贴/原地复制重新分配 Guid 并重映射子树内部引用；
  结构操作走 `DocSnapshotCommand` 可一步撤销/重做。层级面板根按钮改为「+ 新建节点」，节点右键为「新建节点」子菜单。
- 回归：ConsoleVerify `GEOMETRYNODES_ALL_PASS`（GN01–GN04，8 种预设顺序/命名/资源键及 Node+Transform+Sprite 数据构造）。
- 接入新资源 `audio_file_icon.png` / `viedo_file_icon.png`：常见音频格式（`wav/wave/mp3/ogg/oga/opus/flac/aac/m4a/m4b/wma/aiff/aif/ape/mid/midi/amr/ac3/mka/caf/au`）
  使用 Audio 图标，常见视频格式（`mp4/m4v/avi/mov/mkv/wmv/flv/f4v/webm/mpg/mpeg/mpe/ts/mts/m2ts/3gp/3g2/ogv/vob/rmvb/rm/asf`）
  使用 Video 图标；右下角均用 ImGui 原生文本标注大写扩展名（`WAV/MP3/FLAC...`、`MP4/MKV/WEBM...`）。
  原引擎特殊格式中的 `.wav/.ogg/.mp3/.flac` 已移出，不再回退引擎 Logo；Text/Image 映射不变。
- 回归：ConsoleVerify `FILEICONS_ALL_PASS`（FI01–FI17；新增 FI15–FI17 音频/视频格式与原生徽标、资源完整性）。

### 修复

- **全局脚本 EventCallback 执行失败根因（2026-12-23）**：`ScriptHost.MakeContext(null)` 给全局脚本的 `Scene` 恒为 null（`Scene=node?.OwnerScene`）→ `GoL.TimePassing/TimeStop` 的 `CurrentScene.TimeScale` NRE（TargetInvocationException）；且 GuiEventBridge 把执行失败当“未找到”继续回退并误报。修复：全局脚本 context.Scene=当前活跃场景、NotifySceneChanged 刷新快照、Script.CurrentScene 空快照回退 active scene；GuiEventBridge 三态结果（失败即停）+ 解包 inner exception 记录真实异常。Editor 0 error；CV 2455/5。

- **编辑器稳定性第六批（2026-12-22）**：① F6/编辑态视口预览统一 Stretch 铺满：F6 期间 VR 保持 1280×720 与 Play 相机同构（zoom/pos 一致），AdapterMode 临时 Stretch 铺满整块视口 RT——无黑边、无额外世界；编辑态 SyncGuiHost 也改 Stretch（修复未运行时控件内缩）；UIDesktop 设计画布取资产 DesignWidth/Height（修复 F6 控件消失）；② SaveProject 抓取 RenderingSettings 快照（修复引擎设置假保存），面板应用/恢复含渲染，补 Hdr/Stencil；③ 节点重命名失焦即提交；④ Component.InitializeCore 不再覆盖显式 Enabled=false（光源被强制启用）；⑤ Light2DRenderer 用 effectiveRealCount 早退并正确 PassThrough 上游纹理（全灯禁用后图层消失）；⑥ 回收站删除改 STA 后台线程 + modal 内收口（首次卡顿）。Editor 0 error；ConsoleVerify 2455/5；F6 截图验证 PASS。\n\n- **编辑器第五批反馈修复（2026-12-22）**：① 骨骼预览按骨架/atlas/贴图指纹自动重载并保留会话，源文件删除即关闭；`CatalogRefreshed` → ContentPanel 文件网格/选项同步；② SkeletonRenderer 默认 `_pivot=(0.5,0.5)`（显示 Center=实际 Center，SKEL12A2）；③ RigidBody2D.GenerateCollider 改 Optional 显隐（无 Sprite/Text 不提示不依赖），首次 Box/Circle 默认 100×100/100，Polygon/Loop 默认 100 方框；④ 矩形碰撞体改为四边独立手柄（对边固定，BoxSize+BoxOffset 一次提交）；⑤ Gizmo 不再叠加 Transform 三轴，仅选中组件 Provider + 独立中心小矩形（14px，MoveXY）。Editor 0 error；ConsoleVerify **PASS 2455 / FAIL 5**（仅 SD 基线）；E2E 自动重载/删除关闭 PASS。

- **UNIT_DELTA 姿态错位根因：Spine 4.2 Bezier 控点归一化（2026-12-22）**：Spine 的 `curve` cx 是绝对时间、cy 是绝对数值；Stone `CurveEvaluator` 要归一化 progress。`SpineJsonImporter.ReadBezierTuples` 之前只钳制 cx、cy 未归一化 → 长动画 t>1 的曲线全退化，202 骨中 164 根偏离官方、武器拉飞。修复：按 `(cx−t0)/(t1−t0)`、`(cy−v0)/(v1−v0)` 归一化（骨标量/双分量传原始端点）；同步更新 hero 夹具；附带补齐 4.2 IK 时间轴 bendPositive/compress/stretch/softness 通道。重导 UNIT_DELTA 后 ASTAND 2.504 偏差 164→6 根（≤0.29px）；`SpineImport --self-test` 159 PASS。

- **骨骼预览手臂被拉大真正根因（2026-12-22）**：`SkeletonViewerState` 以 `new Skeleton(data)`（无 atlas）构造 → RegionAttachment trim 几何未应用（`front_right_arm_2` 155×59 而非裁剪后 151×41，被放大 44%）；场景 SkeletonRenderer 带 atlas 所以正常。修复：`SkeletonViewerState(..., SkeletonAtlas? atlas)` + `new Skeleton(data, atlas)`；`SkeletonViewerPanel.Load()` 预解析 atlas 传入。新增 `P4V17x`；**PASS 2452 / FAIL 5**、P4V 51/51、self-test 159；新 Editor.dll 已写入正式 bin，重启生效。

- **FSM 循环 ExitTime 与 Bool 条件修复（2026-12-22）**：`AnimationStateMachineInstance.Evaluate` 识别 Loop 归一化回绕为到达 ExitTime=1.0（Trigger 循环末尾能命中；此前 ASTAND→ATTACK1 永不触发）；FSM 条件编辑：新建参数条件按首个非 Trigger 变量类型初始化（`CreateDefaultParameterCondition`）、变量下拉空值占位不再假装选中、选中 Bool 变量自动 `==/!=` + true/false 下拉、历史 Float 行按声明类型归一化。新增 `P3B03b`、`M6b`；**PASS 2451 / FAIL 5**、P4V 51/51、self-test 159。

- **drawOrder 应用算法修正（2026-12-22，骨骼预览臂部仍放大）**：`Skeleton.ApplyDrawOrderOffsets` 旧实现按当前下标 remove→insert，与官方 offset 相对原始 setup 槽索引语义不符；重写为官方 `drawOrder[slotIndex+offset]=slotIndex` + 未移动槽回填算法（越界回退 setup）。ASTAND 3.217 预览右臂叠层恢复正常；**PASS 2447 / FAIL 5**、P4V 51/51、self-test 159。

- **4.2 二进制 drawOrder 偏移列表修复（2026-12-21，UNIT_C_JOO 手臂贴图变大）**：`SpineBinaryToJson.ReadDrawOrder` 只输出显式 changed slot 的 offset（之前把被挤位未改变槽也写入 → apply 二次移动，层次错乱）；修复后 ASTAND offsets 与源 JSON 9 项完全一致，手臂层不再被错误遮挡/放大。**PASS 2447 / FAIL 5**、P4V 51/51、self-test 159。

- **4.2 NoScale 继承 + IK bendPositive 修复（2026-12-21，UNIT_C_JOO PASSIVE 姿态）**：`BoneInheritance.Compose` 的 NoScale/NoScaleOrReflection 局部基不再重复旋转（local 去掉 Rotation，仅 Scale·Shear）；`SpineJsonImporter` IK `bendPositive` 不再镜像取反（与 Stone 求解器/Spine 同符号，修 2 骨 IK 膝盖反侧）。已与官方 spine-core 4.2.121 在 PASSIVE t=1.667 逐骨比对一致（证据 log）；重导 UNIT_C_JOO；P4V17i 断言更新；**PASS 2447 / FAIL 5**、P4V 51/51、self-test 159。

- **Trimmed mesh UV 错位修复（2026-12-21，UNIT_C_JOO 姿势/贴图散架）**：`SpineJsonImporter` 的 mesh regionUV→page UV 改为官方 `MeshAttachment.updateRegion` 语义：按原图 originalWidth/Height + trim offset（含 rotate90）映射，而非裁剪后 Width/Height；重导 UNIT_C_JOO 后 RA_PASSIVE 手臂/腿/刀/飘带恢复正确。**PASS 2447 / FAIL 5**、P4V 51/51、self-test 159。

- **Spine atlas trim + PMA 支持（2026-12-21，UNIT_C_JOO 导入修复）**：`SpineAtlasConverter`/`SkeletonAtlasParser` 支持 `pma:true` 与裁剪区域（`orig`/`offset`）；`AtlasPage.Pma`；`RegionAttachment` 按裁剪矩形映射局部四边形；`SkeletalTexturePma.UnpremultiplyIfPma` 在 Renderer 与 Viewer 加载后反预乘为直通 alpha；更新 SKEL03E/H。`UNIT_C_JOO_SHI_YOON_AP_SUMMER` 导入 **PASS**（91 骨/94 槽/20 动画/91 atlasRegions/1 page，error=0/skipped=0）；Editor 预览正常显示贴图；**PASS 2447 / FAIL 5**、P4V 51/51、self-test 159。

- **资产同名导致运行时 SkeletonRenderer 装载失败修复（2026-12-21）**：旧默认 `.skel/.skatlas/.png` 同 stem，`ResourceManager` 单键类型冲突（“注册类型为 SkeletonData，与请求 SkeletonAtlas 不符”）。默认 atlas 输出改 `<stem>_atlas.skatlas`；页名与骨骼同名时改 `<stem>_tex`；PNG 自动拷贝为 `<stem>_tex.png`。当前 `1797789730333` 已迁移（`_atlas.skatlas` / `_tex.png` / `skeleton.atlas=_atlas` / manifest 唯一）；`P4V14`/`P4V17k` 覆盖；**PASS 2435 / FAIL 5**、P4V 40/40。

- **导入图集页 PNG 自动拷贝 + 预览同名资产查找修复（2026-12-21）**：`SpineImport` 成功后从 atlas 源目录拷贝页 PNG 到输出 `.skatlas` 同目录（缺源 `PAGE_TEXTURE_MISSING` 警告）；`AssetCatalog.Find(name, kind)` 按 Kind 查找，`SkeletonViewerPanel` 分别用 SkeletonAtlas / Texture 查询，避免同名 `.skatlas` 被当纹理导致 “This image format is not supported”。已为当前 `1797789730333` 导入补拷 PNG。新增 P4V17k；**PASS 2435 / FAIL 5**、P4V 40/40。

- 移除 `TextSupersample` 热路径里的无条件 `Console.WriteLine`：`[TSS] scale=... alpha=...` 诊断日志
  之前每帧多次刷控制台，现仅在 `STONE_TSS_TRACE=1` 时输出；文本超采样本身不变。
- 运行设置恢复「适配模式」（`AdapterMode`）下拉框：`LetterBox（保持比例）` / `Stretch（拉伸铺满）`。
  它不影响“世界层始终铺满窗口”的 task-20 行为，但继续控制 Player 的 GUI 设计画布呈现（Fit/Stretch）
  与编辑器/F6 的设计分辨率适配；修改后立即调用 `ApplyProjectWindowSettings` 同步编辑器。
- 自包含发布说明：明确 `自包含` 只是把 .NET 运行时写入 `<项目名>.exe` 的加密引擎负载；安全输出始终固定为
  `.exe + .gpkg + .spak` 三件套，不会输出散落 DLL。
- 修复相机取景框重叠：不再在“仅选中相机节点”时绘制一套额外的 `DrawCameraFrustumOverlay`；
  现在以选中 `Camera2D` 组件时 `CameraGizmo` 的带四角手柄取景框为唯一最终样式。
  “所有相机视锥”调试开关仍保留，并跳过由 CameraGizmo 绘制的那台，避免再次叠框。
- 修复 2D 几何节点放大后的大块锯齿：根因是几何图形为 1× 低分辨率 PNG，而 Sprite 默认 `PointClamp` 最近邻
  放大。现在形状 PNG 按逻辑尺寸 8× 生成（保持世界尺寸），预设 Sprite 使用 `TextureFilter=Linear`；
  新增 `Sprite.TextureFilter`（Inherit/Point/Linear）并让 SpriteRenderer 默认批次按连续采样器分段绘制，
  普通像素风 Sprite 的默认 PointClamp 不变。已在场景中的旧几何节点会在 `ReloadScene` 装配前自动迁移：
  补 `TextureFilter=Linear`、`SizeMode=Absolute`+原逻辑尺寸，并把旧 1× PNG 升级为 8×（显式其他尺寸模式不覆盖）。
  ConsoleVerify 增加 GN05–GN07（8× 尺寸、资源键反查、采样器切换）。
- 修复高分辨率几何节点选中框/拾取范围放大 8 倍：`EditorOverlay` 与 `ScenePicker` 改用
  `Sprite.LocalDrawSize`（按 SizeMode/SizeAbsolute/SizeRelative 的逻辑尺寸，None 按源尺寸）乘
  `Sprite.WorldScale`（含 Transform 与 Sprite.Scale），不再用贴图原始 `SourceSize`；
  ConsoleVerify 增加 GN08（LocalDrawSize 逻辑尺寸检查）。

### 变更

- **引擎模块目录版本升为 3**：新增可选 `video` 模块（`StoneEngine.Video`，依赖 `audio`），可选模块由 9 个增至 10 个、模块总数 13；
  构建缓存/模块签名随 `CatalogVersion` 失效重建；模块目录/新工程向导/工程模块设置窗口/Player 动态宿主自动适配。
- **引擎功能模块窗口排版重做**：从“每行模块名 + 长说明逐项铺满”改为紧凑卡片网格（3 列）：
  必要模块为带「必需」徽标的锁定卡，可选模块只显示名称与类别/依赖数；说明与依赖改为悬停时在底部
  信息条显示（单条提示，不再整屏文字）；预设按钮有选中态，已启用计数右对齐；窗口尺寸 880×670。
- `.smgproj` 格式版本升为 2，新增 `EnabledModules`；旧 v1 工程兼容为全量模块。
- `ScriptBehaviour.StateMachine` 属性移除；启用 Animation 模块时用 `Get<AnimationStateMachineComponent>()`。
- `build-info.json` 新增 `enabledModules`/`excludedModules`/`moduleCatalogVersion`；构建缓存版本升为 3。
- **虚拟分辨率/后备缓冲不再单独配置**：`EngineGame.AutoVirtualResolution` 让 Player 的 `VirtualResolution`
  始终等于实际窗口/BackBuffer（随 resize/全屏同步）；`GameWindowSettings.VirtualWidth/Height` 改为只读派生且不写 JSON；
  `WindowWidth/Height` 仅作初始窗口大小。运行设置移除虚拟分辨率/适配模式入口。
- `StoneEngine.Scaffold` 移除 `new/create/init/all` 手动创建项目入口（exit 2 并提示使用编辑器）；
  `templates/` 仅作示例/回归，不再作为项目创建模板。
- 编辑器 `OutputType=WinExe` 下 `tools/verify-all.ps1` 改用异步启动并捕获 stdout/stderr，兼容三包模式验证。
- `verify-all.ps1` 禁用 MSBuild 节点复用与 Roslyn 共享编译服务器（`MSBUILDDISABLENODEREUSE=1`、`UseSharedCompilation=false`），
  避免验证脚本跑完后在任务管理器残留一批 `.NET Host` 后台进程。

### 已知限制

- 视频模块音频采用**整轨预解码缓存**（48 kHz 立体声 S16 约 192 KB/秒，长视频占内存且首次装载有解码延迟），
  非流式音频解码；`PlaybackSpeed` 仅 0.5–2× 用 Pitch 精确同步音频速率，超出范围音频速率被封顶；
  不支持多音轨切换/独立音轨选择、字幕、硬件解码、自动应用旋转元数据、HDR 色调映射；
  FFmpeg 原生库仅提供 win-x64（`Joshooaj.FFmpeg.LGPL.win-x64`），启用 video 的构建产物会增大约 130MB
  （FFmpeg 为 LGPL-3.0，发布前请阅读第三方许可义务）。
- 单文件发布（SingleFile）不支持显式模块子集裁剪（会明确报错）；旧工程/未配置清单保持全量兼容。
- 单文件发布不支持运行时脚本（含加密三包）；有脚本请关闭单文件。
- 编辑器自身仍为全功能宿主；模块配置约束脚本可见性、Player 加载与游戏构建输出，不卸载编辑器面板。
- Tilemap→Physics/Triggers、AI→Tilemap、Save→六个可选模块是本轮保留的真实依赖闭包。
- 三包为客户端加密：平台密钥 K0 / 运行时密钥最终可在客户端提取，防随手解压与静态阅读，不抵御内存 dump/逆向；
  引擎与资产在运行期解密到本机受控缓存（`%LOCALAPPDATA%`），脚本仍只在内存解密；VFS 运行期零明文未实现。
- 旧 `.segpkg/.sepkg` 明文 ZIP、旧 `--manifest` 明文输出在运行期只读兼容，但不再由编辑器构建产出。
- 同一 `SafeName` 的工程共用用户存档/日志与资产缓存目录（按工程名隔离，不按工程路径隔离）。

## [1.0.0] - 2026-12-17

首个正式发布版本。

### 新增

- **引擎**：2D/3D 渲染、物理、音频、动画、粒子、触发器、Tilemap、
  GUI、ImGui、运行时脚本、场景资产、存档、AI 等模块。
- **编辑器**：基于 ImGui 的 `StoneEngine.Editor`，提供场景/节点/组件编辑、
  属性检查器、资源导入、撤销/重做、F5 独立运行构建与 F6 视口预览。
- **启动主页**：启动时可从最近项目列表打开工程，支持新建、打开、移除最近项目。
- **拖拽工作流**：纹理可从内容列表、预览大图、项目文件面板或 Windows 资源管理器
  拖入视口，在落点创建绑定该纹理的 Sprite 节点。
- **工程格式**：`.smgproj` 增加 `FormatVersion`（当前为 1）；旧格式继续读取。
- **工具**：`tools/StoneEngine.Scaffold`、`StoneEngine.ConsoleVerify`、
  `StoneEngine.SelfCheck`、`StoneEngine.TilemapEditor`、脚本打包器与 API 文档生成器。
- **模板**：`EmptyProject`、`EngineFunctionTestProject`、`AIDemo`、`2d-TestProject`。

### 修复

- 修复编辑器 IME 中文输入在多个输入消费者之间的冲突。
- 修复新建名为 `MyGame` 的脚手架工程时入口类名冲突。
- 修复编辑器纹理拖拽到视口后无法创建节点的问题。
- 修复使用 `--project` 正常启动时工程未加载的问题。

### 发布工程

- 仓库根 `Directory.Build.props` 自动定位引擎源码，不再要求手动配置环境变量。
- 根目录临时日志、截图、旧交接文档和构建产物已清理或移出源码树。
- 工具项目统一归入 `tools/`。
- 增加 MIT `LICENSE`、第三方许可说明、贡献指南、CI 工作流和版本记录。

### 已知限制

- 正式版发布目标为 Windows + .NET 8。
- 编辑器与 Player 的图形运行需要 Windows 桌面会话；CI 中的自检步骤需使用 Windows Runner。