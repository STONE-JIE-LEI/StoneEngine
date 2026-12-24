# 25-skeletal-animation 运行时内核评审报告（task-2 · runtime-core）

| 项 | 值 |
|---|---|
| 审阅对象 | docs/CodeWiki/25-skeletal-animation.md（read totalLines=526；下文简写 25-*.md:行） |
| 代码基线 | main @ be7683a；git status --porcelain = 128 项未提交（未回滚、未改 src/ 与 docs/；本报告仅写 .temp/skeletal-review/runtime-core.md） |
| 实现现状 | Test-Path src/Engine/StoneEngine.Skeletal → False；Get-ChildItem src -Recurse -File -Include *.cs,*.csproj \| Select-String -SimpleMatch StoneEngine.Skeletal → 命中 0。即：全部结论均为设计评审，无任何实现可运行/可基准 |
| 审阅范围 | §5.2、§7.1–§7.7、§12；兼及 §5.2/§7.8 的 Update 接入与 §11 存档交界 |
| 方法 | 全文精读 + grep/read 现有代码；对照公开 Spine 4.2 源码（仅做语义比对，不 vendor、不复制代码）；少量 float32 数值模拟（已标注「模拟」）；未运行构建/测试（无可编译实现，且不触碰基线） |
| 证据等级 | 【已确认】=文档/代码/命令输出直接可见；【推断】=由代码/数学推导；【未验证】=需实现后 spike/测试/基准才能定 |

> 本地文件简写（下文直接写文件名:行）：UpdateContracts.cs = src/Engine/StoneEngine.Core/UpdateContracts.cs；ScriptEventArgumentKind.cs / EventCallbackAttribute.cs = src/Engine/StoneEngine.Core/…；Node.cs / NodeTree.cs = src/Engine/StoneEngine/Nodes/…；Transform.cs / Component.cs / RenderInterpolation.cs / ComponentCollection.cs = src/Engine/StoneEngine/Components/…；EngineGame.cs / FixedStepAccumulator.cs / SpriteBatchExpansion.cs = src/Engine/StoneEngine/…；ScriptEventMethodReflection.cs = src/Engine/StoneEngine.SceneAssets/…；AnimationPlayer.cs / Animator.cs / AnimationEventDispatcher.cs / Lerpers.cs / SceneStateMachineBinder.cs = src/Engine/StoneEngine.Animation/…；AnimationStateMachineComponent.cs / AnimationState.cs = src/Engine/StoneEngine.Animation/StateMachine/…；AnimationStateMachineSaveParticipant.cs = src/Engine/StoneEngine.Animation/Save/…；PhysicsController.cs = src/Engine/StoneEngine.Physics/…；RenderManager.cs = src/Engine/StoneEngine.Rendering/…；25-*.md = docs/CodeWiki/25-skeletal-animation.md。
> 外部参考（仅语义对照，访问于 2026-12-19，Spine 4.2 分支）：Bone.cs <https://raw.githubusercontent.com/EsotericSoftware/spine-runtimes/4.2/spine-csharp/src/Bone.cs>；IkConstraint.cs / IkConstraintData.cs / TransformConstraintData.cs / PathConstraint.cs / PathConstraintData.cs / PathAttachment.cs / PhysicsConstraint.cs / AnimationState.cs / Animation.cs 为同目录文件。许可说明：文档 §14:505 明确「不复制源码」；本报告只引用公开行为的行号作对照，不提供可直接搬用的源码片段。

## 0. 执行摘要（5 行内）

- **总评**：方向可行（数据/实例二分、行向量与现有 Transform 同构、分阶段）；但按现文直接开工，P0/P1 会撞上 **1 个编译硬阻塞、1 个事件契约硬冲突、3 处数值语义不唯一、4 项互相矛盾/不可达的预算**。
- **①编译/契约**：IUpdatableDriver 是 internal，InternalsVisibleTo 白名单没有 StoneEngine.Skeletal（UpdateContracts.cs:9-26,126；至少还要补 StoneEngine/AssemblyInfo.cs、StoneEngine.Rendering/AssemblyInfo.cs，见 RC-01）；Core AnimationEvent 只能带单个参数（ScriptEventArgumentKind.cs:85-130），TryFindMethod 只按「方法名==事件名」匹配（ScriptEventMethodReflection.cs:245-259）——§7.7:327/§10:433-435 的 footstep → [EventCallback(Label="脚步音效")] OnFootstep 示例**不会命中**，且事件帧必然有分配（:297、:120-122）。
- **②数学**：§7.2:240-248 的 5 种 inherit 只有散文、无公式，OnlyTranslation 的「仅保留 P 的平移分量」会算错位置；分解在 shear≠0 时 atan2(M12,M11) 得到的是 r+shearX 而不是 r，且 7 个局部参数→6 个矩阵元**不唯一**（r−c, shx+c, shy+c 同矩阵），必须指定 canonical 并定义退化分支（§7.2:250-251）。
- **③预算/确定性**：300×30μs=9ms > 4ms（§12:456-457）；每实例 16KB 仅 worldXY+deformXY 两个 1024 顶点 float2 数组就恰好 16,384B，48 骨等尚无空间（§12:460、§7.6:315）；0 B/frame 与 Node.cs:811（每节点每帧 new IComponent[]）及事件反射分配冲突；h=1/120 + 溢出丢弃 与「30/60/144Hz 一致」冲突（§7.4:294-296、§12:461；float32 模拟 10s：60Hz=1200 步、144Hz=1199 步）。
- **④状态/混合**：文档只列 3 个阈值（Spine 4.2 有 4 个，含 alphaAttachmentThreshold）且把阈值方向/作用对象写反（AnimationState.cs:370-380,1184-1208）；交叉淡化公式没有冻结（缺 alphaHold=from.alpha*interruptAlpha、逐 timeline 的 First/Subsequent/Hold* 模式等，Spine AnimationState.cs:356-446）；Transform 约束写「五个 mix*」而字段是 6 个（Spine TransformConstraintData.cs:36-53）；IAnimationClipHost 草图成员不够，且 .asm 的 ClipName 是 .anim 剪辑名、.asm 无 Loop 字段（AnimationState.cs:5-21、SceneStateMachineBinder.cs:50-77）。

## 1. 最高优先级发现（按严重度）

| ID | 级别 | 结论 | 关键证据 | 建议处置 |
|---|---|---|---|---|
| RC-01 | **P0 阻断** | SkeletonRenderer 按文档实现 IUpdatableDriver **编译不过**：接口 internal，IVT 白名单无 Skeletal；§9 接线清单也未列这些文件。另：RenderableComponent<T> 只实现 IRenderable<T>，还不是 IRenderable<IRenderer>；Layer/Visible 默认值会丢弃渲染（render-assets 复核） | UpdateContracts.cs:9-26（白名单 18 项无 Skeletal）、:126-131（internal）、Node.cs:827（comp is IUpdatableDriver 才走内部驱动）；文档 §2.1:30、§7.8:341；render-assets：IRenderable.cs:10、RenderableComponent.cs:12,14,17,30-41,71-80、RenderManager.cs:1355,1235-1237、Camera3D.cs:85、ParticleSystem.cs:16、Sprite.cs:328,346 | P0 补 [assembly: InternalsVisibleTo("StoneEngine.Skeletal")] 到 StoneEngine.Core/UpdateContracts.cs、StoneEngine/AssemblyInfo.cs、StoneEngine.Rendering/AssemblyInfo.cs；把 3 个文件写进 §9/P0；SkeletonRenderer 显式实现 IRenderable<IRenderer> 并在构造器设 Layer=RenderLayer.Default、Visible=true；TimeScale 走 ITimeScaleAware（Node.cs:831-833，VideoPlayer.cs:70,686-693 先例） |
| RC-02 | **P0 契约** | Core AnimationEvent 装不下（int,float,string）三元组；文档示例的事件名/方法名映射按现有反射**不成立**；事件派发必然分配，破 0 B/frame | ScriptEventArgumentKind.cs:85-130（只有单个 ArgumentKind/Argument）、:109-130（构造仅 0/1 值）；ScriptEventMethodReflection.cs:245-259（m.Name == name，Ordinal 精确；不看 Label）、:297（new object?[1]）、:120-122（LINQ Where 迭代器）；EventCallbackAttribute.cs:26-27；文档 §7.7:327、§10:433-435 | 三选一并写进 P1：①改 .skel 事件为「单参数」（失去 int/float/string 三元组）；②新增 SkeletalEventPayload : IScriptEventPayload + 改 ScriptEventMethodReflection 支持（破坏「复用不改」承诺）；③仅为骨架事件约定「事件名=方法名」并在导入报告校验。0 分配须声明「事件帧除外」或放弃反射派发 |
| RC-03 | **P0 语义** | 5 种 inherit 的规则不可据以实现；OnlyTranslation 的表述与 Spine 相反（位置仍由父级完整线性矩阵变换，只是自身线性部分不继承） | 文档 §7.2:240-248；Spine Bone.cs:196-198（先算 worldX/Y = P_lin·(x,y)+P_t）、:214-222（OnlyTranslation 仅置 a..d，位置不变）；:223-276（NoRotationOrReflection、NoScale 的精确投影/符号分支） | 在 §7.2 加「伪代码公式表」（见 §5.3），并以 5×（含负行列式、skeleton scale、shear）夹具锁定；skeleton.scaleX/Y 在当前文档的 SkeletonData 中根本不存在（§6.1:142 只有 x/y/width/height），必须声明取 1 或补字段。shearX/shearY 的 Y 翻转/取反见 §5.2 与 render-assets §3.5 |
| RC-04 | **P0 语义** | 分解在 shear≠0 时不稳定/不唯一：atan2(M12,M11)=r+shearX；(r,shx,shy) 共享一个自由度；「含翻转符号判定」不是规则；缺退化分支；把「矩阵分解」与「带 inherit 的世界→局部 applied transform」混为一谈 | 文档 §7.2:250-251；Spine Bone.cs:304-305（原文承认 world transform 分解有歧义，如 −1,−1 scale vs 180° rotation）、:307-387（UpdateAppliedTransform 按 5 种 inherit 求 applied local）；数值示例见 §5.4 | 冻结 canonical（建议 shx=0, sx≥0, sy=sign(det)·\|v\|, shy=atan2(−dot,det)，见 §5.4）、退化阈值、WorldToAppliedLocal 单独实现；往返断言按「矩阵→canonical→矩阵」而非「参数→矩阵→原参数」 |
| RC-05 | **P0 预算** | 300 骨架 ≤4ms/帧 与 单骨架加权网格 ≤30μs 互斥；16KB/实例按 §7.6 的 SoA 口径**不可能**；0 B/frame 的现成路径有每帧分配 | 文档 §12:456-457、:460、:458、§7.6:312-315；Node.cs:811；ScriptEventMethodReflection.cs:297；算术见 §10.1 | 改预算文字：300 骨架须限定顶点数（如 ≤256），或 4ms 明确不含网格装配；16KB 改为「不含共享静态网格数据与 worldXY 渲染暂存」并给逐项字节表；0B/frame 明确测量边界（见 §10.2） |
| RC-06 | **P0 确定性** | 物理「固定子步 1/120 + 每帧≤4步 + 溢出丢弃」与「30/60/144Hz 终态误差≤1e-2」冲突/未定义；现有 RenderInterpolation.Alpha 是引擎 **60Hz** 固定步余量，不是骨架的 1/120 累积器；文档的物理模型不是 Spine 4.2 | 文档 §7.4:294-299、§12:461；EngineGame.cs:68（FixedTimeStep=1.6666668E-2）、:157-167（FixedStepAlpha=Remainder/步长）；RenderManager.cs:424；Spine PhysicsConstraint.cs:134-256（skeleton.time、step、世界空间偏移、data.x/y/rotate/shearX/scaleX 权重、referenceScale、Bone.yDown）；模拟结果见 §10.3 | 明确「自研物理」不宣称 4.2 兼容；定义 30/60/144Hz 对比协议（同子步数或末帧 flush）与量纲；alpha 由骨架自持 accumulator 残差提供并给公式；写清丢步对动画/物理相位的影响 |
| RC-07 | **P0 桥接** | .asm 状态机桥接被低估：IAnimationClipHost 草图缺 NormalizedTime/HasClip/IsFading/PlaybackSpeed 读写/Started/Completed/LoopCompleted/EventTriggered；[DependsOn(typeof(Animator))] 硬绑；.asm 的 ClipName 是 .anim 资源名且 .asm **无 Loop 字段**；文档没有正向用例 | AnimationStateMachineComponent.cs:23,197,211,230-233,355,366-380,386；SceneStateMachineBinder.cs:50-77；AnimationState.cs:5-21；AnimationStateMachineSaveParticipant.cs:114-120；文档 §7.7:328、§13:488 | 重画 IAnimationClipHost（含归一化时间、has/playing/fading、四类生命周期事件带 clip 名、速率读写）；SceneStateMachineBinder 增加 Skeleton 分支并把 .asm 的 ClipName 解析到 SkeletonData.animations；定义每状态 loop 策略；P3 加「.asm 正向驱动 SkeletonRenderer」验收 |
| RC-08 | **P0 混合** | 交叉淡化/混合/阈值语义未冻结且与 Spine 不同：缺 alphaHold/interruptAlpha、逐 timeline First/Subsequent/Hold* 模式、scale 的符号混合；阈值数量 3≠4 且方向写反；Setup 语义与 timeline 的 delta/absolute 前提未定 | 文档 §7.7:322-326；Spine AnimationState.cs:356-446（alphaHold = from.alpha*to.interruptAlpha, alphaMix=alphaHold*(1-mix), timelineMode）、:370-380、:1184-1208、:832-861；Animation.cs:439-474（Relative vs Absolute）、:760-800（scale 符号混合）；Spine TransformConstraintData.cs:36-53 | 冻结：每 timeline 的「keyframe 值域（delta/绝对/倍率）」、各 MixBlend 对每类 timeline 的公式、from/timeline 模式表、4 阈值与不等式；写 0/0.5/1 与阈值±ε 夹具 |
| RC-09 | **P1 事件** | 事件区间 (lastTime, time] 与现有 AnimationPlayer/文档相反；t=0、t=duration、多圈、timeScale=0、Seek 行为未定义；「逐圈补发」与「单帧超大跳变只发一圈并告警」自相矛盾；float lastTime/time 与 double 累计冲突 | 文档 §7.5:303,305,307；AnimationPlayer.cs:419-448（[from,to)）、:280-325（逐圈）；07-animation.md:126-127（事件时间必须 < 剪辑时长） | 明确 lastTime=-1 首帧哨兵、t=0/t=duration 规则、多圈发几圈、Seek 不发事件、负 timeScale；Apply 的 lastTime/time 改 double 或只传局部 [0,duration)；给出表格式事件边界用例 |
| RC-10 | **P1 顺序** | §5.2:117 写死 Transform→IK→Path→Physics，§7.4:265 写按 (updateOrder,数据顺序) 全局排序，二者冲突；IK/Path/Physics 字段清单均未列 updateOrder；「父索引<子索引」不能推出「子树在索引上连续」 | 文档 §5.2:117、§7.4:265,269,282,292、§7.1:232；Spine 4.2 约束按 updateOrder 统一调度（Skeleton.updateCache，非固定类型序） | 二选一（建议全局 (updateOrder, 数据索引)，类型仅作默认 updateOrder 的来源），在 §7.4 定义默认值与并列 tie-break；给 IK/Path/PhysicsData 补 updateOrder；要「截断到子树末尾」须要求骨按 DFS 前序存储或维护子树区间 |
| RC-11 | **P1 IK** | 2 骨 IK 的 compress 不是 Spine 语义（Spine 仅 1 骨有 compress；2 骨直接忽略）；2 骨对 inherit != Normal 直接 return；非均匀缩放分支是精确解而非「近似可由导入器承担」（缩放可运行时动画）；l1 是父原点到子原点距离而非 data.length；softness 公式未定 | 文档 §7.4:269-277；Spine IkConstraint.cs:93-100（只 1/2 骨）、:167-231（1 骨 compress/stretch）、:235-384（2 骨无 compress）、:239（inherit 条件）、:288-298（softness）、:318-367（非均匀缩放精确分支）；IkConstraintData.cs:66-90 | 删掉 2 骨 compress 或标为「引擎扩展」并给公式；补 inherit!=Normal、非均匀缩放的测试与误差口径；softness 直接引用 Spine 公式并给夹具；补 1 骨负缩放/剪切处理 |
| RC-12 | **P1 Path/Transform** | Path 缺 positionMode/rotateMode 三值/offsetRotation/mixRotate,mixX,mixY 语义；PathAttachment 顶点是**绝对**局部坐标不是「相对前一端点」；Transform 写「五个 mix*」实际 6 个；「取源相对参考姿态的差量」并非 Spine 的 Transform 语义 | 文档 §7.4:282-288；Spine PathConstraintData.cs:36-72、PathConstraint.cs:100-…、:372-457；PathAttachment.cs:34-44；TransformConstraintData.cs:36-63 | 补全字段与逐模式公式；.skel 若采用相对控制点须在 §6.1 写公式并让导入器换算；Transform 改为「按 mix 从当前向 source 推导的目标插值」并给 local/world/relative 三开关的夹具；六 mix 改「六个 mix*」 |
| RC-13 | **P1 时间轴** | 「每时间轴缓存游标」若放在共享 Timeline 上：100 实例共享 + 同帧 crossfade 同一 timeline 被 from/to 两次 Apply + 多轨同动画 → 单游标必错；float lastTime/time 与 double trackTime 冲突；多值时间轴的逐值曲线被「归一化为单 curve」会丢语义 | 文档 §7.1:232、§7.5:303,305、§7.7:322、§6.1:175-176；AnimationPlayer.cs:401-413（游标是 Player 字段） | 游标放 TrackEntry（按 timeline 索引并行数组，entry 创建时分配）或改为无状态 lastTime 搜索；对「同帧同 timeline 多 entry」加测试；Apply 用 double；多值时间轴曲线：要么 curves[] 为每分量数组，要么导入器显式报「per-value curve → 近似/拒绝」 |
| RC-14 | **P1 键值域** | 文档从未说明骨骼/插槽时间轴的 keyframe value 是 **setup 相对增量**还是绝对值：Spine 中 rotate/translate 是相对 setup 的增量、scale 是 setup 的倍率，且 scale 混合有符号处理；混用会导致 Setup/First/Replace 全部算错 | 文档 §6.1:175、§7.5 全节未定义；Spine Animation.cs:439-459（GetRelativeValue=setup+value）、:572-576（rotate 用 RelativeValue）、:620-633（translate=setup+x）、:760-800（scale=setup*key 且按符号混合） | 在 §7.5/§6.1 明确每个 timeline 的 value 域与 Setup/First/Replace/Add 公式；首个关键帧前、最后关键帧后的行为；写入夹具（同一数值在 delta 与 absolute 语义下结果不同） |
| RC-15 | **P1 渲染契约** | 仅继承 RenderableComponent<SkeletalMeshRenderer> 不足以被 RenderManager 收集；默认 Layer=null/Visible=false 会导致骨架被丢弃不画；Vertex 路径并未覆盖 | render-assets 复核：IRenderable.cs:10、RenderableComponent.cs:12,14,17,30-41,71-80、RenderManager.cs:1355,1235-1237；文档 §7.8:332、§8.1:350 | 归入 P0/P1 接线；SkeletonRenderer 显式实现 IRenderable<IRenderer>、ctor 设 Layer/Visible；像素对拍加「默认构造即可见」用例 |

---
## 2. 与现有代码逐项对账（文档断言 vs 事实）

| # | 文档断言 | 现有代码事实 | 判定 |
|---|---|---|---|
| F1 | §2.1:30「IUpdatableDriver（节点 TimeScale 驱动）」可直接复用；§7.8:341「SkeletonRenderer 在 IUpdatableDriver.Update 里推进」 | IUpdatableDriver 为 internal（UpdateContracts.cs:126）；InternalsVisibleTo 名单 18 个程序集无 Skeletal（:9-26）；Node.Update 仅对 comp is IUpdatableDriver 调内部面（Node.cs:827-835），对 public IUpdatable 走第二段（:837-857）；同节点先全部内部驱动、再全部外部兼容。render-assets 另确认还需 StoneEngine/AssemblyInfo.cs、StoneEngine.Rendering/AssemblyInfo.cs 的 IVT（RenderManager.Renderers internal、Node.Components internal） | 【已确认】需补白名单或改契约；§9 漏项 |
| F2 | §2.1:35「Core AnimationEvent … 支持 AnimationEvent/int/float/string/Node」；§7.7:327「把（事件名, int, float, string, time）包装为 Core 的 AnimationEvent」 | AnimationEvent 只有 Time/Name/Payload/ArgumentKind/Argument（ScriptEventArgumentKind.cs:85-107），只有一个 ArgumentKind 与一个 Argument；BuildArguments 也按单一 evt.ArgumentKind 生成 args（ScriptEventMethodReflection.cs:287-329）；构造要求 time >= 0（:111-112、:123-124） | 【已确认】**不能**同时携带 int+float+string；「复用同一反射/参数白名单」需设计变更 |
| F3 | §7.7:327「在同节点找 [EventCallback] 方法」；§10:433-435 示例：事件 footstep，方法 [EventCallback(Label="脚步音效")] public void OnFootstep(AnimationEvent e) | TryFindMethod 对每个组件/脚本枚举 EnumerateEventMethods，TryMatch 以 string.Equals(m.Name, name, Ordinal) 比较；EventCallbackAttribute.Label 只用于展示（ScriptEventMethodReflection.cs:174-177） | 【已确认】按现反射，footstep 与 OnFootstep 不匹配（大小写/前缀均不同）；文档示例是坏例 |
| F4 | §7.7:327「幂等挂接，模式同 AnimationEventDispatcher」 | AnimationEventDispatcher 是 ConditionalWeakTable<Animator, …>，订阅 Animator.Player.EventTriggered（AnimationEventDispatcher.cs:25-39,49-83）；其回调每次 TryFindMethod→BuildArguments→MethodInfo.Invoke，分配 args 数组并反射 | 【已确认】可仿模式，但不能 0 分配；且当前签名绑定 Animator，骨架要新写同类（Skeletal 程序集可引用 Animation） |
| F5 | §7.5:307 事件区间 (lastTime, time] | AnimationPlayer.FireEventsBetween 正向是 e.Time >= fromTime && e.Time < toTime，即 [from, to)（AnimationPlayer.cs:423-433）；07-animation.md:126-127 明确「事件时间必须 < 剪辑时长；等于时长的永远不触发」；Seek 同步游标不触发事件（:176-183） | 【已确认】新文档与既有语义**相反**（0/duration 两端都反）；须在文档写明「骨骼事件不复用 .anim 语义」或统一 |
| F6 | §7.7:328「IAnimationClipHost（CurrentClipName、IsPlaying、Play/CrossFade、播放速率写入、生命周期事件）」 | 实际使用还有：_animator.Player.NormalizedTime（AnimationStateMachineComponent.cs:211，喂 Evaluate(dt, normalized) 的退出时间条件）、Player.PlaybackSpeed 写（:380）、Player 的 Started/Completed/LoopCompleted/EventTriggered 订阅（:230-233,260-265；事件带 Clip.Name）、HasClip（:355）、IsFading（:367）、GetComponent<Animator>()（:278）；类上 [DependsOn(typeof(Animator), isSoftDependency:false)]（:23） | 【已确认】接口草图不足；DependsOn 当前只告警（Component.cs:20 注释「当前框架表现为 warning」）但仍需处理 |
| F7 | §7.7:328「.asm 格式不改、现有状态机回归可全额保留」 | .asm 的 AnimationState 仅有 Name/ClipName/Speed/RestartOnEnter，**无 loop**；注释写明「循环方式由剪辑自身的 LoopMode 决定」（AnimationState.cs:5-21）。ClipName 由 SceneStateMachineBinder 当 .anim 资源用 rm.Load<byte[]> + AnimatorClipAssets.LoadClipAsset 装进 Animator（SceneStateMachineBinder.cs:50-77），无 Animator 只告警「状态机不会播放」（:74-77）。.skel animations 本身无 loop 字段（§6.1:139-172），而新组件 Loop 默认 true（§7.8:335） | 【已确认】.asm 零改动 + 驱动骨架需要：ClipName 双语义解析、loop 来源、binder 分支；文档都没定义 |
| F8 | §7.4:298「参考 PhysicsController.InterpolationEnabled」的可选渲染插值 | 现有机制：PhysicsController.InterpolationEnabled 转发 RenderInterpolation.Enabled（PhysicsController.cs:113-117）；RenderInterpolation.Alpha 来自 EngineGame.FixedStepAlpha = _fixedStep.Remainder / step（EngineGame.cs:68 60Hz 步长、:157-167），由 RenderManager.BeginRenderFrame 设置（RenderManager.cs:424）；仅 RenderManager.Draw 作用域生效（RenderInterpolation.cs:41）；Transform 的插值只在 _renderPoseFixedStep == FixedStepGeneration 时用（Transform.cs:500-508） | 【已确认】跨系统语义可参考，但 **alpha 相位/频率不是骨架自己的**；直接复用会导致插值与骨架 1/120 子步不同步 |
| F9 | §7.2:238 行向量约定「对齐引擎 Vector2.Transform(v,M)==v*M」；§7.2:239 L = S·Shear·R·T；§7.4:265 W = L·P 风格 | 现有 Transform.GetLocalMatrix() = Scale * Rotation * Translation（Transform.cs:393-398）；UpdateWorldMatrix: _worldMatrix = GetLocalMatrix() * parentWorld（:450-457,481-482）；Vector2.Transform 走 XNA 行向量（:426-429）；但 XNA Matrix 平移存于 **M41/M42**，不是文档 Affine2D 的 M31/M32；Camera2D 投影 OrthoOffCenter(0,W,H,0,0,-1)（Camera2D.cs:388）、View = T(-pos)*R*S*T(origin)（:385） | 【已确认】约定一致（S·R·T、local*parent）；**Affine2D↔Matrix 字段映射未定义**，需补并测 |
| F10 | §2.1:38「数学参考 SpriteBatchExpansion 的 Bezier/Catmull-Rom 与三角剖分、Lerpers」 | SpriteBatchExpansion.DrawBezier 是 GDI+ 风格 de Casteljau **采样画线**（SpriteBatchExpansion.cs:410-436）、Catmull 为渲染采样（:465-482）；没有 x(t)→y 的求根、弧长、时间轴裁剪；Lerpers 只是标量/向量插值（Lerpers.cs:21-62） | 【已确认】只能当思路参考，**无可复用求解器**；P1 的 Bezier 时间轴需从零写 Newton + 兜底并用新夹具 |
| F11 | §7.1:232「SkeletonData 不可变、跨实例共享」+ §7.5:305「每时间轴缓存游标」 | 现有 AnimationPlayer 的游标 _lastEventCursor 是**实例字段**（AnimationPlayer.cs:401-413），不是下放 clip/timeline。Skeleton 只有一份 data；同帧 crossfade 会让 from/to 两 entry 对同一 timeline 各 Apply 一次 | 【已确认】游标不能省到共享 Timeline 上；需要 per-entry 游标数组或纯函数式 lastTime 搜索 |
| F12 | §7.4:265「约束按 (updateOrder, 数据顺序) 稳定排序」 | 现有引擎无对应约束调度可参考；Spine 4.2 是 Skeleton.updateCache 按 updateOrder 排序统一调度（非 §5.2 的固定类型序） | 【已确认】文档内部冲突；见 RC-10 |
| F13 | §7.7:327「事件名→[EventCallback] 方法」 vs 现有 .anim 约定 | 现有 .anim 的事件 Name 就是「目标方法名」（ScriptEventArgumentKind.cs:76-78）；编辑器方法下拉选的也是方法名（07-animation.md:121-127） | 【已确认】.skel 的 EventData 是（name + int/float/string），如果 name 仍当方法名则只能传 1 个参数（见 F2），二者不可兼得；需裁决 |

---

## 3. §5.2 数据流与更新时序（文档 104–127）

### 3.1 文档内部矛盾（已确认）

1. **状态 API 两套写法**：§5.2:115 写 [Update] SkeletalAnimationState.Apply(dt)；§7.7:321 列 Update(dt) / Apply(skeleton)；§7.5:303 的 Timeline.Apply(skeleton, lastTime, time, events, alpha, blend, direction) 需要 alpha/blend/direction，而 Apply(skeleton) 没这些入参。**建议**：以 State.Update(dt)（推进 trackTime/delay/mixTime/事件区间）→ State.Apply(skeleton)（写姿态/混合/派发阈值）为准，删除 §5.2 的 Apply(dt) 写法；diagram 队友亦报此冲突。
2. **约束顺序**：§5.2:117「按约束 UpdateOrder 依次求解：Transform → IK → Path → Physics」vs §7.4:265「统一规则 … 按（updateOrder, 数据顺序）稳定排序」。两者只有在「同类型内按 updateOrder、类型间固定」时才同时成立，但 §7.4 明说是统一规则。**建议**采用全局 (updateOrder, dataIndex)（与 Spine 4.2 一致），把 §5.2 改为「按已排序约束列表」，并给 IK/Path/Physics 的 Data 补 updateOrder 字段（当前字段清单 269/282/292 都没写）。并列时 dataIndex = 数据声明顺序（加载时一次性稳定排序，结果数组缓存）。
3. **poseVersion**：§7.1:233「poseVersion（脏标记）」、§5.2:118「③ 计算世界变换（父先子后）并累加 poseVersion」、§7.6:315「每插槽脏标记 + poseVersion，同一帧多处读取只重建一次」。到底是每帧 ++1、每约束 ++1、还是每次局部写 ++1 未定。**建议**：PoseVersion（每次完整姿态求解结束 ++1，含约束/世界矩阵）只作为「本帧姿态代次」；MeshCacheVersion/每插槽 dirty 由 PoseVersion 与 attachment/颜色/deform 版本共同决定；SetToSetupPose/换肤/换附件/改 slot 颜色/改 drawOrder 也必须使版本失效（它们可能不经过 Update）。禁止消费者跨帧保留 poseVersion 比较以外的假设。
4. **「每约束后仅对受影响骨骼及其子树按需重算…可截断到子树末尾」与「父先子后正序」**（§7.4:265、§7.1:232）：parentIndex < childIndex **只保证拓扑序，不保证子树在索引上连续**。反例：root(0), arm(1), leg(2), hand(parent=arm)(3)；arm 的子树 {1,3} 不连续，「截断到子树末尾」会连带重算 leg(2)。**建议**：①要求骨骼按 DFS 前序存储并保存 subtreeEnd[]（hand 必须在 leg 之前）；或 ②维护 children[]/subtreeEnd 且不承诺「连续区间」；并给「子树跳过」测试。此点影响 20μs 更新预算的可实现性，必须写进数据校验。
5. **首次/最终世界矩阵重算与逐约束重算的关系**：§5.2:117–118 先「按约束依次求解（必要时重算世界矩阵）」再「③ 计算世界变换（父先子后）」。**建议流程**：Apply 后先做一次完整正序世界矩阵（约束需要读到最新父级）；按排序求解每个约束（约束内读/写局部→对受影响骨+子树重算）；全部约束后再一次完整正序重算 + poseVersion++；这样「最终正序」是兜底不是唯一一次。

### 3.2 驱动面与「Update 末尾」（已确认 + 建议）

- **【已确认】** Node.Update 的两段式：先所有 internal IUpdatableDriver（按 GetUpdateOrderedComponents 排序），再所有 public IUpdatable（Node.cs:808-857）；组件自身被 NodeTree.UpdateNodeRecursive 调用（NodeTree.cs:509-513），gameTime 的 elapsed 已被节点 TimeScale 乘过（NodeTree.cs:582-596）。render-assets 也确认应走 ITimeScaleAware（Node.cs:831-833；VideoPlayer.cs:70,686-693 先例）——注意这与「node 已缩放 gameTime」并存：视频类组件在读 elapsed 时需自己避免二次乘 Node.TimeScale；本组件须明确同一口径。
- **【已确认】** 因此「事件由状态机/组件在本帧 Update 末尾统一派发」（§7.5:307）**不是节点级末尾**：只可能是 SkeletonRenderer/状态机自身的 Update 末尾，仍早于同节点其它 public IUpdatable 与其它节点；若别的组件同帧读姿态/事件，需知道顺序。**建议**：明确派发点在 SkeletonRenderer.Update 末尾（姿态求解后、返回前），而非节点级；并说明同帧 Script 的事件回调相对其它 IUpdatable 的先后。
- **【已确认】** 若状态机组件与 SkeletonRenderer 同节点且都默认 UpdateOrder=0，谁先跑由组件插入顺序决定（GetUpdateOrderedComponents 稳定排序），会出现「状态机先 Evaluate→Play，骨架后 Apply」或反之一帧延迟。**建议**：给 AnimationStateMachineComponent 明确默认 UpdateOrder（如 −100）或在 SkeletonRenderer 侧消费「pending next track」；并在测试中对两种挂载顺序都断言同帧生效。
- **【已确认】** SkeletonRenderer.UpdateOrder（§7.8:335）与约束 updateOrder（§7.4）同名不同义（diagram 亦报），文档应区分命名/注释。
- **【推断】** SkeletonRenderer.TimeScale（§7.8:335）与 SkeletalAnimationState.TimeScale（§7.7:321）、以及节点 Node.TimeScale 三层缩放的乘积关系未定义。NodeTree 已缩放 elapsed（NodeTree.cs:594-595），组件不得再乘 Node.TimeScale。建议：effectiveDt = gameTime.ElapsedGameTime.TotalSeconds；状态时间 = effectiveDt × state.TimeScale × entry.timeScale；物理/约束用不受 entry timeScale 影响的 effectiveDt（或明确也受 SkeletonRenderer.TimeScale 影响）。此外节点 TimeScale=0 会让 elapsed=0 → 现在「暂停/timeScale=0 不推进累积器」（§7.4:299）只能覆盖节点/组件级；entry.timeScale=0 是另一回事。

---

## 4. §7.1 数据 / 实例二分（文档 230–234）

- **【已确认】共享数据 vs 可变游标冲突**（RC-13）：见 F11。SkeletonData 只有一份，AnimationState → TrackEntry 可以有多个；同帧 crossfade 时 from/to 两个 entry 同时 Apply 同一 animation。把游标存在 Timeline（§7.5:305 字面）会让 100 实例互相污染。**建议**冻结为：SkeletonData 只读；每个 Skeleton 持 TrackCursor[trackCount][]（或每个 entry 创建时从池取），或不用游标而按 lastTime 做 galloping/binary search（同时满足 O(1) 平摊与随机 Seek）。此决策要在 P2「多轨」前落定，影响内存预算。
- **【已确认】父索引拓扑必须加载校验**：§7.1:232 说「父索引一定小于子索引」，但 §6.1 的 JSON 没有说作者必须按序；SkeletonJsonReader 必须：(a) 稳定拓扑排序并重映射所有引用（timelines 用骨名引用所以可行），或 (b) 发现违反即报错（带骨名）。不能静默接受——否则正序计算世界矩阵会得到未就绪父级。建议选 (a)+告警，(b) 也行；要有反例夹具（子在前、父在后）。
- **【推断】SkeletonPool.Reset()「清状态不重建数组」**（§7.1:234）：要清的东西至少：局部/世界矩阵、constraints 的 runtime 值（mix 等）、PhysicsState（u/ω/prev/accumulator）、每 entry 的游标与事件队列、deform 缓冲、drawOrder、skin/attachment、AABB/dirty 版本。文档没列；建议在 §7.1 补清单并在测试里用「复用后与全新实例逐字段相等」断言。
- **【未验证】每实例内存**：见 §10.1。共享的只应是真正不可变的数据（骨/插槽/皮肤/时间轴/网格的 boneIndices/localXY/weights）。

---

## 5. §7.2 Affine2D / 局部矩阵 / 继承 / 分解（文档 236–251）

### 5.1 布局与互操作（已确认缺口）

- 文档 §7.2:238：Affine2D 6 个 float M11,M12,M21,M22,M31,M32，平移在第三行（行向量）。XNA/MonoGame Matrix 是 4×4，平移在 **M41/M42**；Affine2D 的 M31/M32 与 Matrix.M31/M32 同名但含义不同（后者是 Z 行）。**必须冻结转换**：Affine2D→Matrix 时 Matrix.M11=M11, M12=M12, M21=M21, M22=M22, M41=M31, M42=M32，其余 0（M33=M44=1）。**建议**加夹具：用 Matrix.CreateRotationZ/CreateScale/CreateTranslation 的乘积与 Vector2.Transform 对拍 Affine2D 的 ToWorld（行向量）。否则 §8.3 的 pos*View*Projection 顶点路径与 §7.2 的骨骼世界矩阵会错位。render-assets 另确认 Camera2D 投影 OffCenter(0,W,H,0,0,-1)（Camera2D.cs:388）、View=T(-pos)*R*S*T(origin)（:385），可作像素对拍参考。
- **【推断】** M31/M32 命名容易让实现者直接赋给 XNA Matrix 的同名字段（错误）；建议文档直接画出行向量布局并写映射表，或用 Tx/Ty 命名。

### 5.2 局部矩阵顺序与 Shear（部分已确认，公式缺失）

- 文档 §7.2:239：L = Scale(sx, sy) · Shear(shx, shy) · Rotate(r) · Translate(x, y)（行向量依次作用）。与现有 Transform.GetLocalMatrix() = S*R*T、W = local*parent（Transform.cs:393-398,450-457,481-482）同构；W = L·P 在 Normal 下正确（Spine Bone.cs:201-212 对照）。
- **【已确认】缺 Shear(shx, shy) 的矩阵定义与单位**。若采用「Spine 风格的角度剪切」：
  - Sh = [[cos shx, sin shx], [−sin shy, cos shy]]（shx/shy 为弧度）；
  - 则 S·Sh·R 的 X 基方向 = r + shx、长度 \|sx\|；Y 基方向 = r + 90° + shy、长度 \|sy\|——与 Spine 的局部基（Bone.cs:201-207：rx=r+shearX, ry=r+90+shearY）一致。
  - 若实现成常见线性剪切 [[1, shy],[shx, 1]]，基方向不再是 r+shx，**与 Spine 不兼容**；必须写明。render-assets 亦确认 Spine 4.2 Bone.ts 的 a=cos(rotation+shearX)*scaleX, b=cos(rotation+90+shearY)*scaleY, c=sin(rotation+shearX)*scaleX, d=sin(rotation+90+shearY)*scaleY——这正是本式（Y 翻转时 shearX/shearY 也取反，附件/顶点/deform/path/bbox/clip 顶点与约束偏移全部要同步翻转）。
  - 若为弧度/角度：§6.1:135 说 JSON 角度写度、加载转弧度；请明确 rotation/shearX/shearY 与 IK/Transform/Path 的旋转 offset 在运行时全为弧度、在 .skel 中全为度（§6.1:217 说导入器保留「度」写入 .skel，则 loader 统一转弧度）。
- **数值示例（我已实算，建议作 RF-01）**：r=30°, shx=20°, shy=10°, sx=2, sy=3, t=(10,20)，按上述 Sh 定义：M11=1.285575, M12=1.532089, M21=−1.928363, M22=2.298133, M31=10, M32=20；X 基方向 atan2(M12,M11)=50°=r+shx（不是 30°）；det=5.9088；Y 基 (M21,M22)=(−1.928363, 2.298133) 方向 130°、长度 3。
- 正方向：Rotate(r) 应与 Matrix.CreateRotationZ(r) 同号（X 向 +Y 转；Y 向下屏幕即视觉顺时针）。§8.3 的 pos*View*Projection 与 Sprite 对拍（§13:478）覆盖此点；再补一个 Transform.Rotation 对照测试。

### 5.3 五种 inherit 的精确语义（文档 240–248；必须重写）

下式统一使用行向量：父 P = [[pa, pc],[pb, pd]]（pa=P.M11, pc=P.M12, pb=P.M21, pd=P.M22），父平移 P_t；子局部 L = [[la, lc],[lb, ld]]，la=cos(r+shx)·sx, lc=sin(r+shx)·sx, lb=cos(r+90°+shy)·sy, ld=sin(r+90°+shy)·sy。**所有模式都先**：W_t = (x,y)·P_lin + P_t（Spine Bone.cs:196-198）——「位置受父级完整线性变换」是文档整张表缺掉的一行。然后：

| 模式 | 线性部分 | 文档表（240–248）判定 |
|---|---|---|
| Normal | W_lin = L · P | ✓ 正确 |
| OnlyTranslation | W_lin = L；W_t 仍为 (x,y)·P_lin + P_t | ✗「仅保留 P 的平移分量」若按字面（丢弃 P_lin 对位置的作用）就错；也是 Spine Bone.cs:196-198,214-222 的实际行为 |
| NoRotationOrReflection | 需按 Spine Bone.cs:223-248 的投影：先除以 skeleton.scale，s = \|pa·pd·sy − pb·sx·pc\| / (pa²+pc²)（分母 > 1e-4 时），重写 pb=pc·s, pd=pa·s, prx=atan2(pc,pa)；否则 pa=pc=0, prx=90°−atan2(pd,pb)；再用 rx=r+shx−prx, ry=r+shy−prx+90° 组局部基，W11=pa·la−pb·lc, W12=pa·lb−pb·ld, W21=pc·la+pd·lc, W22=pc·lb+pd·ld；最后两轴乘 skeleton.scaleX/scaleY | ✗ 散文「去掉旋转与反射（保留尺度绝对值，必要时翻转符号）」不足以实现；s/prx/± 分支全缺 |
| NoScale | 按 Spine Bone.cs:250-276：用局部 r 投影父矩阵 za=(pa·cos r+pb·sin r)/skelSx, zc=(pc·cos r+pd·sin r)/skelSy；单位化后 s=±1（当 (pa·pd−pb·pc)<0 与 (skelSx<0)≠(skelSy<0) 不一致时 s=−s）；再构造 zb=cos(π/2+atan2(zc,za))·s, zd=sin(… )·s，与局部 shear/scale 合成 | ✗「去掉 P 的缩放/剪切（保留旋转与平移）」不是可执行规则（反射是否保留取决于行列式/skeleton scale 奇偶）；位置也不脱父 |
| NoScaleOrReflection | 同 NoScale，但 s 一律取正（不保留反射） | ✗ 同上；「去掉…反射」方向对但对 shear/旋转处理没写 |

- **【已确认】** 公式依赖 skeleton.scaleX/scaleY（Spine Bone.cs:184,224-226,254-261,278-281）；文档 §6.1:142 的 skeleton 只有 x/y/width/height/fps/hash/atlas，**没有 skeleton scale**；§8.2:359 又说「节点世界变换（位置/旋转/缩放 × 骨架根 × Flip）」。必须声明：skeleton 自身 scale 恒 1 且 Flip 只在节点层（则以上公式里的 skelSx/Sy=1、Flip 不影响 inherit），或把 skeleton scale 纳入 Skeleton 并在 SkeletonRoot 处应用；无论如何要写公式并用负翻转夹具测。render-assets 也确认 NoRotationOrReflection/NoScale 依赖 skeleton.scaleX/scaleY。
- **【推断】** 5 种模式都可**精确**实现（每骨 O(1) 少量 trig），不需要近似；代价是公式必须按上表冻结并逐模式有数值夹具。Inherit 还是可动画字段（§6.1:175 列表含 inherit），所以 W 重算必须骨序正序、不能缓存后忽略 inherit 变化。
- **【已确认】** 约束回写（IK/Transform 等改写世界再回写局部）与 inherit 强耦合：Spine 的 UpdateAppliedTransform 对 5 种模式分别反解（Bone.cs:307-387），尤其在 NoRotationOrReflection/NoScale 下与 Normal 不同。文档 §7.2:250 只写「分解（约束回写、编辑器属性显示用）」一句，未提按 inherit 逆变换。**建议**单列 WorldToAppliedLocal(bone, world, parentWorld, inherit) 的实现与夹具。

### 5.4 分解：非唯一、退化、canonical（必须数值锁定）

- **【已确认】7→6 不唯一**：局部 (r, shx, shy, sx, sy) 中线性部分只有 4 个自由度；(r−c, shx+c, shy+c) 对任意 c 产生**同一个矩阵**。因此不存在「从矩阵恢复原始 5 参数」；文档的「所有分解/组合做往返数值测试（容差 1e-4）」若指 参数→矩阵→参数 必然失败（原参数带 shx≠0 时）。必须定义测试为 矩阵→canonical 参数→矩阵。
- **【已确认】atan2(M12,M11) 不是 r**：它等于 r+shx（X 基方向）。数值示例：r=30°, shx=20° → atan2=50°。只有 canonical shx=0 时才等于 r；否则文档「旋转=atan2(M12,M11)」与 §7.2:239 的 L 定义互相矛盾（除非把 shx 归零——文档没说）。
- **【建议 canonical】（我推导，可直接用；需夹具验证）**：令 X 基 u=(M11,M12)，Y 基 v=(M21,M22)，dot=u·v，det=M11·M22−M12·M21。定义：
  - shx ≡ 0；r = atan2(M12, M11)；
  - sx = \|u\| = sqrt(M11²+M12²)（≥0）；sy = sign(det)·\|v\| = sign(det)·sqrt(M21²+M22²)（把反射折叠进 sy 的符号）；
  - shy = atan2(−dot, det)（即 angle(v) − angle(u) − 90°，归一化到 (−π,π]；dot 用 M11·M21+M12·M22）；
  - 对上面 RF-01 矩阵：r=50°、sx=2、sy=3、shy=−10°、shx=0、det=5.9088；与 r=30, shx=20, shy=10, sx=2, sy=3 不等价于参数但**矩阵完全一致**。
  - 退化分支必须单独定义：sx < ε（建议 1e-4，Spine Bone.cs:376-386 用 1e-4）时 r = π/2 − atan2(M22,M21)、sx=0、sy=\|v\|、shy=0；ε 以下如何、det==0、u==0、NaN 输入都要写。
  - 备选 canonical：sx≥0, sy≥0 而把反射放入 180° 旋转（Spine 注释 Bone.cs:304-305 明确 −I 可解释为 (−1,−1) scale 或 180° rotation）。无论选哪个，写进文档并给 det<0 夹具；只写「含翻转符号判定」不可实现。
- **【已确认】WorldRotation 取 X 轴方向角**（§7.2:251）在有 shear 时 = r+shx，不是 r。若编辑器属性面板显示 rotation 用 atan2，编辑后回写会改变形状——必须写明「编辑器显示为 canonical 值（shx=0 化）」，或者面板同时显示/保留原参数。
- **【已确认】world→local 的 ToLocal 需要奇异保护**（scale 0 时矩阵不可逆）：文档 §7.2:251 只说「矩阵求逆，含仿射逆平移」。必须定义 det≈0 返回值/异常/日志（建议：返回 false 或原样，不抛每帧异常）；并给 det=0 测试。

---## 6. §7.4 约束求解器（文档 263–299）

### 6.1 调度与 updateOrder

见 §3.1 第 2 条与 RC-10。补充：**默认 updateOrder**（缺省值）要定义；若按 (updateOrder,dataIndex) 排序，则「数据顺序」是 JSON 中的声明序，不是骨索引序；混合不同类型时 updateOrder 相同的 tie 需要明确。P2 验收要有一条「同 updateOrder 跨类型 tie」快照。

### 6.2 IK（文档 269–278）

- **【已确认】1 骨/2 骨支持范围**：Spine 仅 1 或 2 骨（IkConstraint.cs:93-100），>2 静默不处理——此点文档 bones[]（1~2 根）对。
- **【已确认】2 骨没有 compress**：IkConstraint.Update 对 2 骨调用 Apply(parent, child, targetX, targetY, bendDir, stretch, uniform, softness, mix)（IkConstraint.cs:98），无 compress 参数；Compress 的文档说明是「for one bone IK」（IkConstraintData.cs:79-83、IkConstraint.cs:136-140）。文档 §7.4:272/275 给 2 骨赋予 compress 语义（「允许压到 |la−lb| 以下时相应放宽」「compress 对称处理」），且 §6.1:160 的 2 骨示例 JSON 也写了 "compress": false——**若追求 Spine 兼容，这是非标准扩展**。请二选一：删掉 2 骨 compress；或标「引擎扩展」并定义缩放公式/与 stretch 的优先级/夹具（target 距离 < |l1−l2| 时如何缩短、缩哪根骨、是否回写 scale）。
- **【已确认】2 骨要求双骨 inherit=Normal**：IkConstraint.cs:239 首行 if (parent.inherit != Inherit.Normal || child.inherit != Inherit.Normal) return;。文档未提；若不处理，NoScale 骨上的 IK 会行为未定义。**建议**写明与 Spine 同（跳过）或给出扩展公式。
- **【已确认】l1/l2 不是「两骨有效长度」这么简单**（IkConstraint.cs:240-278）：l1 = 父骨原点到子骨原点的世界距离（子骨局部 (cx, cy) 经父世界变换后与父原点之差）；l2 = child.data.length × child.ascaleX；父骨负 scaleX 有 os1=180°/s2=-1 的翻转处理（:242-258），非均匀缩放走另一分支（:260-269,318-367）。文档的 la/lb 要按这个定义，否则有 x/y/scale 时结果不对。
- **【已确认】2 骨精确解包含非均匀缩放的 quartic 分支**（IkConstraint.cs:318-367）：文档 §7.4:277 说「缩放/剪切下的近似与 Spreading 由导入器/数据转换承担」——**不成立**：scaleX/scaleY 是运行时时间轴字段（§6.1:175），且父骨可以是任意缩放；导入器不能把运行时可变缩放烘焙掉。必须明确：引擎的 2 骨 IK 在非均匀缩放/剪切下是 (a) 实现 Spine 的精确分支，还是 (b) 只支持 uniform、遇非均匀则退化并告警/跳过，以及误差上界。Spine 的 Spreading 是另一回事（IK 扩展选项），不宜与数值分支混为一谈。
- **【已确认】softness 不是「接近完全伸直时衰减修正量」这么泛**（IkConstraint.cs:288-298）：Spine 把 softness × psx × (csx+1)/2 后，在 td − l1 − l2·psx + softness > 0 时按 p = min(1, sd/(2·softness))−1; p=(sd − softness(1−p²))/td; tx−=p·tx; ty−=p·ty 缩短目标向量；且 softness>0 时 2 骨不应用 stretch（IkConstraintData.cs:85-89）。文档 §7.4:276 写「公式落实现时用测试锁定」= 未冻结；若验收以 Spine 为参考，必须照该式；否则给自研公式和数值夹具。
- **【已确认】2 骨 bendPositive 的符号与子骨公式需核**：Spine bendDir = bendPositive ? 1 : −1；等边夹具 l1=l2=1, target=(1,0)：a2 = acos((dd−l1²−l2²)/(2 l1 l2))·bendDir = acos(−0.5)=+120°（bendDir=+1），a1 = atan2(ty·a−tx·b, tx·a+ty·b) = −60°；父 delta −60°、子 delta +120° → 肘 (0.5,−0.866)、末端 (1,0)。文档 §7.4:274 写「子骨局部旋转 = −(π−acos(cosB))」，其中 cosB=(l1²+l2²−d²)/(2 l1 l2)=+0.5 → −(180°−60°)=−120°，**符号与 Spine（+120°）相反**（除非约定 bendPositive 反向，但文档未定义）。**建议**直接冻结：a1、a2 用上式并以该等边夹具（bendDir=+1 与 −1 各一）锁 1e-4。
- **【已确认】mix 的施加对象**：Spine 把 a1*alpha 加到父局部 rotation、a2*alpha 加到子局部 rotation（IkConstraint.cs:369-383），并在 Alpha<1 时保留原 rotation 做插值——这比文档「换算到局部后按 mix 插值（旋转走最短角）」具体（并且用 atan2 归一化到 ±180 的 −os 修正）。请冻结「最短角」的归一化区间与公式；mix=0/0.5/1 三值各一夹具。
- **【已确认】1 骨 IK 的简化描述不够**：Spine 1 骨（IkConstraint.cs:167-231）还包含 inherit 分支（OnlyTranslation/NoRotationOrReflection 的 target 坐标换算）、rotationIK = −ashearX − arotation + atan2(ty,tx)、scaleX<0 时 +180、compress/stretch 只沿骨长并按 (sqrt(dd)/b −1)·alpha +1 缩放（uniform 时同时缩 sy）。文档 §7.4:270 只写「求方向角，与当前世界旋转差 × mix 施加到局部旋转」，会漏掉这些。请补公式或明确「简化版行为」并测（负缩放/剪切/OnlyTranslation 的 1 骨 IK）。
- **【已确认/建议】IkChainSolver**（§7.4:278）：「迭代 ≤8 次或误差 ≤1e-3；再由骨位反推旋转」缺：收敛失败的报告/返回、零长骨、骨长固定 vs 骨位自由（FABRIK 的骨长约束）、mix、CCD 的关节角限制从哪个数据来（文档没说有 angle limit 字段）、确定性（迭代顺序/浮点）、**scratch 缓冲 0 分配**、多骨 ≥3 与 2 骨的切换、脚本公共 API 的形状（§11:444 说暴露 IkChainSolver 工具）。该工具是「P2 交付」但不在约束 UpdateOrder 链（diagram 亦提醒）——文档应说明它不属于 .skel 约束、由脚本显式调用、不参与自动调度。

### 6.3 Transform 约束（文档 280–283）

- **【已确认】数量笔误**：§7.4:282 写「五个 mix*」但字段列了 6 个 offset（rotation/x/y/scaleX/scaleY/shearY）；Spine 4.2 有 6 个 mix（TransformConstraintData.cs:36-53：mixRotate, mixX, mixY, mixScaleX, mixScaleY, mixShearY）。请改 6。
- **【已确认】「source 骨、targets[]」与 Spine 命名相反**：Spine 数据是单个 target（源）与 bones（被约束目标）（TransformConstraintData.cs:35-41）。若 .skel 用 source/targets 需在 §6.1/§6.4 明示映射。
- **【已确认】语义未冻结**：Spine 的 TransformConstraint 不是「取源相对参考姿态的差量」的泛化描述：它按 local/world 读源的世界/local 旋转、位移、缩放、shear，加上 offset*（rotation 为度、scale 为倍率增量的加/乘规则不同），再按 mix* 向目标当前值插值（旋转走最短角；relative 决定是相对当前还是绝对）；具体分支很多（TransformConstraint.cs）。文档 §7.4:283 自己承认「实现后以规范夹具数值快照锁定」——**这是未冻结项**，且文档没有写出 offsetRotation/offsetX/… 的单位与公式、local/world 的取值来源、旋转最短角范围。建议先写公式表（至少 local=true 的 rotation/x/y/scale；world 是否 v1 支持需决定），再给「源=父骨、目标=子骨、6 个 mix 各 0/0.5/1、offset 非零、local/relative 各组合」的参考快照。
- **【已确认】offsets 里的 rotation/shear 单位**：Spine 是度还是弧度需在 .skel schema 写明（Spine 是度）。

### 6.4 Path 约束（文档 285–288）

- **【已确认】PathAttachment 的顶点数据不是「每段控制点相对前一端点」**：Spine 的 vertices 是骨局部空间的**绝对**控制点；每段是「前一段终点 + 3 个绝对控制点」（PathConstraint.cs:319-354，ComputeWorldVertices 从 curve*6+2 取 8 个数：c1,c2,end 等）。若 .skel 要存相对坐标，必须在 §6.1 明写「相对前一端点」的公式，并让导入器每段做差分；否则实现者按 Spine 参照会错位。
- **【已确认】字段/模式严重不全**：Spine PathConstraintData 有 positionMode（Fixed/Percent）、spacingMode（Length/Fixed/Percent/Proportional）、rotateMode（Tangent/Chain/ChainScale）、offsetRotation、position、spacing、mixRotate/mixX/mixY（PathConstraintData.cs:36-72）；目标是一个**插槽**（其 attachment 必须是 PathAttachment；不是附件本身，PathConstraint.cs:48,66,100-102）；closed/constantSpeed（PathAttachment.cs:34-44）。文档只提「spacingMode（长度/百分比/比例/固定）」「rotateMode 决定是否跟随切线」「position 偏移与各 mix*」——**三个枚举值的公式、Chain/ChainScale 的骨长缩放、PositionMode、offsetRotation、mix 三量都未定义**。
- **【推断】Newton 细节**：文档 §7.4:288「二分定位段 → Newton 3~4 次 → 导数过小时退化二分」未给收敛阈值、导数阈值、最大迭代、失败兜底、弧长表分辨率；而这些决定数值结果。**建议**写清：弧长表每段采样数（Spine 用 4 段线性累加 PathConstraint.cs:331-351 估长，再 10 段局部 segments 权重 :414-456）；或直接规定「以 1e-4 精度求解」并给参考点。注意 Spine 4.2 的运动路径不是解析弧长而是查表近似；如果验收参考值是 Spine 的采样，Newton 精确解会与它有小差（需容差或指定参考实现）。
- **【未验证】PathAttachment 排期冲突**（diagram 同报）：§7.3:259 把 PathAttachment 列 P3，但 §7.4:287 的 PathSolver 依赖它，§13:482–483 又把 Path 求解器/路径采样放 P2 验收。需二选一（建议 PathAttachment 提前到 P2）。同理 LinkedMesh：§7.3:259 写 P3、§7.6:317 写 P2、§13 P2 交付里又没有。

### 6.5 Physics 约束（文档 290–299）

- **【已确认】不是 Spine 4.2 行为，只是同名风格**：Spine 4.2 PhysicsConstraint（4.2 分支）使用：skeleton.time 的 delta + data.step 自己的累加器 remaining、lastTime；x/y 作用在**世界坐标**（bone.worldX += xOffset*mix*data.x）而非「相对 setup 的局部修正 u」；旋转/缩放用 world 的 atan2(c,a) 与世界尺度；通道权重 data.x/data.y/data.rotate/data.shearX/data.scaleX；strength/damping/massInverse/inertia/wind/gravity/mix/limit/step 为约束级数据；wind/gravity 乘 referenceScale 与 skeleton scale，gravity 的符号还要看 Bone.yDown；Physics 模式有 None/Update/Reset/Pose，Reset 语义单独存在（PhysicsConstraint.cs:87-99,134-256；字段 :43）。文档的「每通道 strength、damping」「u/ω 局部偏移弹簧、target=0+externalLocal」是**自研模型**。**建议**：§7.4 标「自研（概念参考 Spine）」；.skel schema 用哪组字段（Spine 的 step/inertia/strength/damping/massInverse/wind/gravity/mix/limit + x/y/rotate/shearX/scaleX 通道权重，还是文档的 per-channel strength/damping）必须冻结；§6.4 导入映射要说明哪些 Spine physics 字段可映射、哪些丢弃（并在转换报告列出）。
- **【已确认】固定子步/丢步与确定性**：h=1/120，每帧最多 4 步、溢出丢弃（§7.4:294-296）——4×h = 1/30s 恰是 30Hz 一帧。平稳的 30/60/144Hz 理论步数相同（120 步/秒），但：**①** 只要 dt 轻微 >1/30（帧抖动、vSync 30fps 略低、TimeScale>1、卡顿），多出的部分被丢弃 → 物理时间变慢，且丢弃量与帧率相关，终态不可能一致；**②** 144Hz 的浮点累加残差会带来步数差异：我以 float32 acc += 1/144; while(acc>=h) {acc-=h; steps++} 模拟 10 秒得 **60Hz=1200 步、144Hz=1199 步**（残差 0.008333≈h）；30Hz=1200；59.94Hz×599 帧=1199。这是模拟（未验证实现），但足以说明「30/60/144Hz 终态误差 ≤1e-2」必须先定义对比协议：按「相同子步数」比较，或「相同时长 + 末帧 flush 余数」，以及误差的量纲（位置 px？旋转弧度？）；否则测试不可写。文档 §14:511 仍写「固定子步 + 溢出丢弃 + 步数上限；确定性测试覆盖 30/60/144Hz」，属同一未解决冲突。建议：固定子步的「确定性」承诺改为「相同子步序列下逐位/容差一致」；跨帧率只承诺「步数对齐后」；溢出丢弃用例单独断言「时间被丢弃的计数、不追帧」。
- **【已确认】累加器与动画 dt 不同源**：骨架在 Update（可变帧 dt）里推进，h=1/120 累加器只驱动 physics 子步；而动画姿态每帧采样一次（父骨/目标只在帧点变化）。**「惯性项由父骨/骨世界速度差分」**若按帧差分，30/60/144Hz 得到不同加速度（差分跨帧），即使子步固定也不同；若按子步内读取动画姿态（每子步重新 Apply 动画？）成本高且与「每帧一次 Apply」冲突。**必须定义**：世界速度是用 (world_t − world_{t−1})/dt 在每帧更新时重算、还是逐子步以固定 h 重算；父骨动画在本帧只更新一次的话，子步期间其世界速度是否保持不变；「外部 local」究竟指什么（target 是否 0+风力/重力投影）。文档 §7.4:296-297 只有一句；这决定确定性/惯性手感，必须给公式 + 夹具。
- **【已确认】RenderInterpolation 相位不匹配**（RC-06，F8）：现有 RenderInterpolation.Alpha = _fixedStep.Remainder / 1/60（EngineGame.cs:157-167），骨架自己的 physics accumulator 残差是 /(1/120)；直接复用会把 60Hz 的相位套到 120Hz 物理上。**建议**：PhysicsState 自持 u_prev/u 与该骨架 accumulator 的 alpha = acc/h，渲染时读它（仅在 render 作用域、_uPrev 与 _u 间 lerp），不碰全局 RenderInterpolation；或把骨架物理改为挂在 FixedUpdate（但文档把约束放在 Update 链路，且引擎固定步是 1/60，与 1/120 仍不同）——不推荐后者。另外「暂停/timeScale=0 不推进累积器」需同时定义 acc 是否清零、u_prev 是否保留（建议暂停保留、Reset 清零）。
- **【已确认】Reset 时机**：「动画切换/SetToSetupPose 时重置状态」（§7.4:299）未说「动画切换」是否包含 AddAnimation 排队、crossfade 进入、换肤、SetAttachment；也没有区分「mix 变为 0」「mix 归 1」。若每次 SetAnimation 都重置，hair 会在每次切动画时瞬间回弹（可能想要，但需明说）。PhysicsState 每实例不共享 ✓；SkeletonPool.Reset 也要清。建议列 reset 触发矩阵。
- **【未验证】limit**：文档只说「limit」；Spine 的 limit 是**每帧位移上限**（qx = limit*delta，PhysicsConstraint.cs:160-162,198-205），不是弹簧位移的 clamp；文档 §7.4:296「钳制到 limit」与 Spine 的不同。要写清语义（单位/px 或 rad、每子步还是每帧）。
- **【未验证】质量/惯性/重力/风/参考尺度**：inertia/mass 如何缩放（Spine 使用 massInverse 且没有独立 mass 通道）、gravity 的方向（Y 向下时 g 取负？Bone.yDown 分支）、wind 的世界/local 方向、strength 与 k 的关系、damping 与 c 的关系（Spine 用 damping^(60*step) 的每步衰减）——这些公式的选取直接决定「头发手感」，文档全留给实现。建议逐条写入 §7.4 并锁定一个自由落体/单摆数值用例。

### 6.6 求解器零分配（跨约束）

- **【推断】** Path 的曲线数组、segments、输出、world 临时数组（Spine 用 ExposedList<float> 字段复用，PathConstraint.cs:53-55）必须在 Skeleton/约束实例构造时分配；IkChainSolver 的迭代缓冲同理。文档只对渲染「禁止每帧 new」（§12:458）泛泛提及，未把约束列为 0 分配范围。**建议** §7.4 增加「稳态求解 0 分配」并列出复用缓冲（或明确「仅测量 state update + mesh，不含 path 首次建表」）。

---

## 7. §7.5 时间轴、曲线与事件（文档 301–308）

### 7.1 Timeline 接口、时间与游标

- 见 RC-13/RC-09：Apply(…, float lastTime, float time, …) 与 TrackEntry.time 用 double（§7.7:322「避免长时间循环精度漂移」）矛盾。float 在 24h 处 ULP≈7.8ms；即使循环回 [0,duration)，只要用绝对轨道时间传入就会丢精度。**建议**：Apply(..., double lastTime, double time, ...)（内部在 0..duration 用 double 定位、单段插值用 float）或外层先求 loopLocal = trackTime % duration 再传 float（并在跨圈时按 [0,duration) 分段）。事件比较用 double；事件 Time 仍 float 可接受（事件时间来自资源，通常 <duration）。
- Timeline.Apply 的 direction 参数：文档只在签名里出现，从未定义（正向/反向/Out？）。TrackEntry 也没有 reverse 字段（Spine 4.2 有 reverse、shortestRotation、holdPrevious、interruptAlpha、trackEnd、animationStart/End、trackLast/nextTrackLast 等，AnimationState.cs:1010-1018）。**建议**：P1/P2 明确 v1 是否支持反向播放；不支持就删 direction（或只给 Out 用）；支持则补 reverse 字段、负 timeScale、事件区间反向、loop 方向。
- 游标：见 RC-13；另 Seek/重置语义（§7.5:305「Seek/回绕时重置」）要与 Seek 是否触发事件（应不触发，参考 AnimationPlayer.cs:176-183）一起写。

### 7.2 时间轴 keyframe 的值域（未定义，关键）

**【已确认】§6.1:175 / §7.5 全节没有说明各 timeline 的 value 是相对 setup 的增量、绝对值、还是倍率。** 这是实现 Setup/First/Replace/Add 的前提，不同选择会让同一份 .skel 结果不同：

- Spine：rotate/translate 的 key 值是**相对 setup** 的增量（rotate = data.rotation + value；translate = data.x + value，Animation.cs:439-459,572-576,620-633）；scale = data.scale * key（乘 setup，:760-762）；scale 的混合要按符号处理（:763-800）；Setup 是 setup + value*alpha，First/Replace 是 current + (setup+value − current)*alpha，Add 是 current + value*alpha（:619-633）。
- **建议**：在 §6.1/§7.5 为每个 timeline 写清 value 域与混合公式（可直接照 Spine 的 Relative/Absolute/Scale 三类，但必须写进文档并测试），并在首个关键帧之前、最后一个关键帧之后两块给出「回到 setup」的规则（Spine 有 time < frames[0] 分支，Animation.cs:602-613,726-737）。
- 插槽颜色/alpha：是覆盖、乘、还是加？rgb/rgb2 与 rgba/rgba2 的优先级（同时出现否）？文档未定义；建议明说。

### 7.3 曲线求值（部分已确认）

- **【已确认】Bezier 求解未冻结**：§7.5:306「预计算多项式 + Newton 3 次，越界回退二分/夹紧」缺：Newton 终止条件（固定 3 次 vs 残差阈值）、初值（t = x）、x 控制点范围校验（§6.1:176 要 x 在 [0,1]，y 是否允许越界/overshoot？）、t 夹紧到 [0,1]、退化（x1=x2=0 等）、迭代后仍不满足的兜底。**建议**：固定「Newton 3 次 + 越界夹紧；若仍不收敛则 8 次二分」并给真值夹具（双精度高精度解）。
- **真值示例**：curve=[0.25, 0.1, 0.25, 1]（§6.1:166 的示例）：在归一化 x=0.5 处，t≈0.69957244、y≈0.80240339（我用双精度二分 80 次算出）；可用作 RF-07 断言（容差按 float 定，如 1e-5）。注意 Spine 4.2 的 CurveTimeline 用 10 段折线近似（Animation.cs:367-390），把它当黄金值需容忍其近似误差。
- **【已确认】「旋转关键帧装载时做角度展开（最短路径），插值后再 wrap」有风险且和 Spine 不同**：Spine 的 rotate timeline 不自动取最短路径（要转 360° 就写 360），shortestRotation 只影响 crossfade 时的旋转混合（AnimationState.cs:1010、:389-428）；装最短路径会让 0→720° 的旋转动画变成 0→0（或 0→±180° 极限），作者无法做多圈旋转。**建议**：取消「装载时最短路径展开」，改为「线性插值原值；wrap 仅用于世界角/约束回写」；如果要最短路径，作为每个 keyframe/每 entry 的 opt-in（Spine 的 shortestRotation），并给正/反例夹具（0→720° 应得 360°@x=0.5；0→−90° 也应保持原值，不需要 wrap）。
- **【已确认】Stepped 边界**：Spine 取左值（frames[i]，Animation.cs:433-434）；§7.5:306「Stepped 直接取左值」与之一致；关键帧时刻本身归哪段（frames[ii] > time 才取前一段，故 time == key 取右侧 key 的值）要写清；线性/Bezier 同样。最后一段：time > 最后 key → 取最后值；重复 key time（同一时间多个 key）未定义 → 加载校验拒绝或后者覆盖。
- **【已确认】角度 wrap 区间/位置**：§7.5:306「插值后再 wrap」没说 wrap 到 (−π,π] 还是 [0,2π)、是否也 wrap 世界旋转、是否影响父子角度累加（角度差 2π 对世界矩阵无影响，但影响后续最短角混合/IK）。建议：局部 rotation 不 wrap（保留连续值；矩阵用 cos/sin 不受影响）；WorldRotation/UI 显示时归一化；IK/Transform 的「最短角」单独归一化差。

### 7.4 事件时间与队列（文档 307）

- **【已确认】区间与现有相反**（F5）：(lastTime, time] 会在 time==duration 时触发事件、time==0 不触发；现有 AnimationPlayer [from,to) 在 0 触发、duration 不触发（AnimationPlayer.cs:419-448；07-animation.md:126-127）。**必须**在 §7.5 显式说明选取，并给边界表：event@0、event@duration、event@key、dt=0、dt=duration、dt=2.5×duration、dt 负、loop/once、Seek。建议采用 Spine 的 animationLast=-1 首帧规则：首次 Apply (lastTime=-1, time] 时 0 时刻也触发；之后按 (lastTime, time]；循环时对 (lastTime,duration] 与 [0,remaining] 分别处理 0 的边界并说明是否重复触发 0 时刻事件。
- **【已确认】多圈矛盾**：§7.5:307 同时写「跨循环回绕时逐圈按序补发」与「单帧超大跳变只发一圈并告警」。**建议**改为可执行规则：dt 跨 n 圈时对所有圈逐圈补发（可能很大，给上限/告警）或只发最后一圈（丢的计数+告警）并明确；不要两句并存。另：timeScale=0 不发；但 timeScale 为负/NaN 未定义；delay 期间是否发事件（Spine 的 trackTime 未到 delay 时 animationTime < 0，不会触发）未定义；mixDuration=0 的 crossfade 瞬时切换时原来 from 的事件如何；Attachment/DrawOrder 离散时间轴在 (lastTime,time] 之内若跨多个 keyframe 是否依次应用（应只应用最后一个？Spine 的 attachment 时间轴只在查询 time 定位，不遍历事件）——文档把事件与离散切换混在同一段，需要分别定义。
- **【已确认】事件入队与派发**：SkeletonEventQueue 的生命周期（每次 Update 清空？一次 Apply 可追加多条；重复订阅？）；「由状态机/组件在本帧 Update 末尾统一派发」的时机（见 §3.2）；监听器回调再 Play/SetAnimation/ClearTrack 时的重入安全（建议先复制/冻结队列再派发，或置 draining 防重入；新产生的事件下一帧派发）；队列按派发顺序保存（事件名、int、float、string、time、trackIndex、animationName？）需要结构体/池，不应每事件 new。文档没有事件载荷结构；建议给 SkeletalEvent readonly struct + 数组/池。
- **【未验证】SkeletonEventDispatcher**：见 RC-02；此外「告警按事件名去重」需与现有 AnimationEventDispatcher._warned 相同（HashSet 在首次警告时才增长，不是每帧）；热重载安全要求不缓存 MethodInfo/instance（现有 AnimationEventDispatcher.cs:17-20,54-71 每次重查）；TryFindMethod 会 GetAll<IComponent>() 遍历 + EnumerateEventMethods LINQ 分配 → 每事件 O(组件数×方法数) 且分配，需注明预算或优化（缓存类型级方法表 + 每次重新解析实例，保持热重载安全）。

---

## 8. §7.6 蒙皮网格与形变（文档 310–317）

- **【已确认】绑定空间与 deform 空间未冻结**：§7.6:313「加权：加载期把每顶点影响预转为『骨局部绑定坐标 + 权重』」——需写明输入 .skel 的 weighted mesh 顶点坐标处于哪个空间（Spine 的 weighted mesh 每 influence 是骨局部坐标；unweighted 是 attachment 所属骨局部）。若导入器从世界/骨架坐标转换，必须列出公式 bindLocal_i = ToLocal_i(worldVertexSetup)；否则「预转」对象错。§7.6:314 自己写「deform 偏移在绑定/骨局部空间加到顶点后再蒙皮（按规范锁定，并做数值测试）」——**这是明确的未冻结项**；对加权网格，deform 加在「哪个骨局部」不唯一（Spine 的 deform 加到加权顶点的每 influence 局部坐标？还是按权重分布？）；若按顶点世界偏移加，与按骨局部加的结果不同。请给 2 骨 50/50 加权 + deform 的数值夹具，并选一种写死。
- **【已确认】影响数上限未定义**：§7.6:315「按影响数 1~4 展开快路径、>4 走通用循环」；但 §6.1 没有 maxInfluences 字段/校验，Spine 导出可设不等的最大影响数（常见 4）。**建议**：.skel 加 maxInfluences（或每顶点 count 校验）；>4 的通用路径要有夹具；boneIndices/localXY/weights 的 SoA 布局、每顶点 count 的存储（偏移数组）也要写，否则无法估内存。
- **【已确认】内存/数据归属与预算冲突**：见 §10.1。worldXY 是渲染期产物；若它计入「每实例 ≤16KB」，就放不下。建议：boneIndices/localXY/weights 只读放共享 MeshAttachment；deformXY 每实例懒分配（仅当该 mesh 有 deform timeline 才分配）；worldXY 用渲染静态暂存（按设备/帧复用）或每骨架一块但排除在「逻辑实例」预算外。文档 §12:460 必须与 §7.6:315 的 SoA 列表一致。
- **【已确认】AABB/包围盒**：§7.6:316「每骨架维护 AABB 与可选 SkeletonBounds」——谁触发重算（poseVersion 变更时懒算？）、AABB 是否含 deform/attachment/约束、空骨架/无附件时值、与 BoundingBoxAttachment 的区分（§7.3:258）未定义。建议挂在 poseVersion 上懒算并给测试。
- **【已确认】LinkedMesh**：§7.6:317 说 P2、§7.3:259 说 P3、§13:482 的 P2 交付不含；且「指向父网格/父插槽，复用几何与权重、叠加自身形变与皮肤」没定义父网格删除/换肤/不同 atlas 页/timeline 对父/子生效时的行为。需统一阶段并补夹具（diagram 亦报）。
- **【已确认】PointAttachment**：§7.3:258「世界位置/朝向」——朝向是 attachment rotation 还是切线/骨轴？ToWorld 是点还是返回 pos+angle？需定义（小）。

---

## 9. §7.7 状态、混合与事件（文档 319–328）

### 9.1 字段与 API 缺口（已确认）

文档 §7.7:322：SkeletonTrackEntry 有 animation / loop / delay / trackTime / timeScale / alpha / mixDuration / mixTime / blend（Setup/First/Replace/Add/Multiply）/ 三个阈值 / mixingFrom / listeners。对照 Spine 4.2 TrackEntry（AnimationState.cs:1010-1018）缺：eventThreshold, alphaAttachmentThreshold, mixAttachmentThreshold, mixDrawOrderThreshold（是 **4** 个，不是 3 个；文档只列 3 个）+ reverse + shortestRotation + holdPrevious + interruptAlpha + trackEnd + animationStart/animationEnd + trackLast/nextTrackLast + previous/next/mixingTo + totalAlpha/timelineMode/timelineHoldMix/timelinesRotation + listeners 的具体事件（Start/Interrupt/End/Dispose/Complete/Event）。其中一些 v1 可不支持，但**必须显式列「不支持/默认值」**，否则实现者会漏。

SkeletalAnimationState API（§7.7:321）SetAnimation(name, loop)/AddAnimation(name, delay, loop)/AddEmptyAnimation/ClearTrack/ClearTracks/TimeScale/Update(dt)/Apply(skeleton) 缺：SetAnimation(name, loop, trackIndex)（多轨如何指定轨？「默认 1 条基础轨 + 按需叠加轨」但 API 没 trackIndex 参数——**必须补**）、AddAnimation 的 trackIndex；CrossFade 是否等于 SetAnimation 带 mixDuration；SkeletalStateData 默认 mix 与按 (from,to) 覆盖的 GetMix 规则；SetEmptyAnimation；GetCurrent(track)/TrackEntries 只读；ClearTrack(track)；TimeScale 是 state 全局还是 track（§7.7:321 列 TimeScale 在 state；entry 也有 timeScale）；AddAnimation 返回 SkeletonTrackEntry（Spine 返回 entry 可 set mixDuration 等）还是 void？文档未写，SkeletalStateData 也未见 per-entry 配置 API。

MixBlend：文档写 Setup/First/Replace/Add/Multiply 且「Multiply 视需求」。Spine 只有 Setup/First/Replace/Add（无 Multiply）。v1 若不做 Multiply 请删；若做，需给每个 timeline 的 Multiply 公式（尤其颜色/缩放/旋转）。

### 9.2 混合公式未冻结（核心缺口）

文档 §7.7:324-325 的混合语义是五行概括；实际要实现「多轨 + 交叉淡化 + mixingFrom 链」需要明确至少：

- **权重结构**：Spine ApplyMixingFrom：mix = min(to.mixTime/to.mixDuration, 1)；alphaHold = from.alpha * to.interruptAlpha；alphaMix = alphaHold*(1−mix)；from.totalAlpha 累计；to.alpha 是入场权重；track 0 忽略 mixBlend（blend == First 时改 Setup）。文档只写「出场 entry 继续推进并按 1−α 维持」，没有 from.alpha/interruptAlpha/to.alpha 的乘链，也没有「新 entry 的 alpha 自身是什么」（Spine 默认 1；mixTime/mixDuration 是相对权重）。
- **逐 timeline 模式**：Spine 为每个 timeline 计算 First/Subsequent/HoldFirst/HoldSubsequent/HoldMix（由「to 是否覆盖该属性」「from 是否覆盖」「timeline 是否被下层覆盖」决定），决定它的 blend 与 alpha（AnimationState.cs:382-437、AnimationsChanged 附近）。文档的「混合按 mixingFrom 链递归向上」没有这一层：简单对 from/to 全部 timeline 做线性混合，在「to 不含某 timeline（如只改手臂而保留腿）」时会把腿重置为 setup 或叠加错误。**建议**：要么实现完整模式表（并给「to 只含 X、from 含 X/Y；to 不含 X」夹具），要么明确 v1 语义为「每条轨道的混合作用于该轨道全部 timeline，to 缺失的 timeline 保留 from/下层」的简化模型并写进文档；不要用「Spine 语义」四字带过。
- **mixingFrom 链**：Spine 递归处理多层（ApplyMixingFrom 先递归 from.mixingFrom），同一 timeline 可能被多层以不同 alpha 叠加（HoldMix）。文档「限制链深并防止自混合」需给具体上限（建议 8?）与达到上限时行为；「防止自混合」的判定（同一 animation 名？同一 entry？）要写；同动画再次 SetAnimation(sameName) 是重播还是从当前姿态混合（Spine：setAnimation 会新建 entry，mixingFrom=current，即使同名）。
- **mixDuration==0**：Spine 直接 mix=1 并把 First 变 Setup（AnimationState.cs:361-363），文档没写。mixTime 推进用 dt（raw）还是 dt×timeScale？delay 阶段是否推进 mixTime？timeScale=0 时混合是否完成？mixDuration 默认来自 stateData，mixDuration=-1 语义？这些都要定。
- **alpha 的施加**：文档「Setup：先把目标通道重置到 setup 再按 alpha 写值；First：直接写；Replace：当前值×(1−α)+期望值×α；Add：当前值+期望值×α」。这不是对所有 timeline 通用的：旋转的 Replace 是「最短角插值」不是线性；scale 的 Replace 要按符号（Spine Animation.cs:763-800）；不同 timeline 的 value 域是 delta/绝对/倍率（§7.2）；Setup 对 Replace 的「期望值」是 setup+value 还是绝对值？**必须按 timeline 类型列公式**，并给「α=0/0.5/1 × {Setup,First,Replace,Add}」的逐类快照。

### 9.3 阈值语义（文档 326；与 Spine 相反）

文档：「事件阈值只对混合权重低于阈值期间抑制事件，附件/绘制顺序同理」+「沿用 Spine 语义」。Spine 4.2 的实际（AnimationState.cs:1183-1208 注释 + :370-380 用法）：

- EventThreshold：当 mix = to.mixTime/to.mixDuration < from.eventThreshold 时，**才**对 mixing-out 的 from 应用 EventTimeline（默认 0 ⇒ 混合出期间**不**应用事件）；即阈值越大，混合出期间发事件的窗口越长。只影响 from（mixing out），不影响当前 entry 自己的事件。
- MixAttachmentThreshold：mix < from.mixAttachmentThreshold 时，mixing-out 的 from 的 attachment timeline 才应用（默认 0 ⇒ 混合出期间不应用）；另有 AlphaAttachmentThreshold：入场/当前 entry 仅当 alpha > threshold 才应用 attachment（AnimationState.cs:429-431、:1190-1194）。
- MixDrawOrderThreshold：mix < from.mixDrawOrderThreshold 时才应用 from 的 drawOrder timeline。

所以文档的「低于阈值期间抑制」方向反了，且漏了第 4 个 alphaAttachmentThreshold、没写「谁对谁」「mix 而非 alpha」「< 严格」「默认 0 的含义」。**建议**直接采用 Spine 4 个阈值定义（写公式+默认值），并给 mix = threshold−ε / ==threshold / +ε、alpha = threshold 的夹具；用「普通播放」「crossfade 出」「出+入」三种场景。P2 验收「混合权重/队列/事件边界」才能落地。

### 9.4 事件派发与 SkeletonEventDispatcher（文档 327）

- 见 RC-02 与 §7.4。补充：AnimationEventDispatcher 是按 ConditionalWeakTable<Animator,…> 键的 Animator 专用类型（AnimationEventDispatcher.cs:25）；骨架要么复制为 ConditionalWeakTable<SkeletonRenderer,…> 或直接写 SkeletonRenderer 上的字段；「幂等挂接（先 -= 再 +=）」参考 :33-39。
- 文档 §7.7:327 说「把（事件名, int, float, string, time）包装为 Core 的 AnimationEvent」——AnimationEvent 的 Name 语义在 Core 注释中是「目标方法名」（ScriptEventArgumentKind.cs:76-78），而骨骼的 EventData.name 是「事件名」（可能 footstep）；若要映射「事件名→方法名」必须新增映射或改命名约定（见 F3）。建议：.skel 的事件名直接约定为方法名（同 .anim 的既有约定：编辑器下拉选方法名），这样 TryFindMethod 可复用；若必须「事件名可与方法名不同」，则需要新反射 API TryFindByEventName + EventCallback(Label/EventName)，并写进 §9/§11 的 API 清单。
- AnimationEvent 构造会拒绝负 time；事件派发若把「循环内相对时间」当 time（非负）没问题；若用绝对累计时间（可能 >0）也行；若用 (lastTime,time] 且 lastTime 为负哨兵，不要把负值传给 ctor。

### 9.5 IAnimationClipHost 与 .asm 桥接（文档 328；RC-07）

- **【已确认】接口成员不足**：按 AnimationStateMachineComponent.cs 实际用法，至少需：CurrentClipName、IsPlaying、IsFading、NormalizedTime（:211）、PlaybackSpeed { get; set; }（:380；Animator.Player.PlaybackSpeed）、HasClip(name)（:355）、Play(name)、CrossFade(name, float)（:372,376）、Play(name,float)/Seek（读档）、生命周期事件 Started/Completed/LoopCompleted/EventTriggered(clipName, eventName)（:230-233,260-265）。这些事件在现有代码中来自 AnimationPlayer，且 AnimationStateMachineInstance.Events 需要 (clipName, eventName)（:261、:249,253,257）。仅列「CurrentClipName/IsPlaying/Play/CrossFade/速率写入/生命周期事件」不足。
- **【已确认】AnimationStateMachineComponent 自身是 [DependsOn(typeof(Animator))]（:23）且 _animator 字段类型为 Animator**；由于 Animation 程序集不引用 Skeletal（§5.1:102 依赖方向），「否则 SkeletonRenderer」只能通过 IAnimationClipHost 接口 GetComponent<IAnimationClipHost>() 实现；[DependsOn] 需改为软/移除，否则添加组件永远提示 Animator 缺失（Component.cs:14-26 说目前仅 warning）。
- **【已确认】.asm 零改动与骨架动画名冲突**：.asm 的 ClipName 目前由 SceneStateMachineBinder 以 .anim 资源装载并塞进 Animator.Clips（SceneStateMachineBinder.cs:50-77）；骨架动画名在 SkeletonData.animations 中。**需定义**：同一个 .asm 在 Skeleton 节点上时 ClipName 指向 SkeletonData.animations 的键；SceneStateMachineBinder 如何判断/分支（先找 Animator 的 .anim，还是找 Skeleton 的动画名）、资源预检/模块裁剪、.asm 里 ClipName 写 idle 而 .anim 资源叫 Characters/hero/idle 的命名差异。没有定义的话，P3「.asm 状态机驱动骨架」无法落地。
- **【已确认】Loop 策略缺失**：.asm AnimationState 无 Loop（AnimationState.cs:5-21 明说由 clip.LoopMode 决定）；.skel animation 没有 loop 字段（§6.1:139-172）；SkeletonRenderer.Loop 组件级默认 true（§7.8:335）；SkeletonRenderer.Play(name, loop) 是调用级。.asm 状态循环模式来自 .anim 的 LoopMode（AnimationState.cs:7 注释），骨架侧对应什么？**必须裁决**：给 .asm 加可选 loop（违反「格式不改」）、或给 SkeletonData.animations 加 loop 元数据（.skel 新字段）、或规定骨架状态默认用组件 Loop / Once 语义。否则 ClipFinished/ExitTime 条件与 Loop 行为不确定（AnimationStateMachineInstance 依赖 LoopCompleted 等）。
- **【已确认】Update 顺序**：状态机与 SkeletonRenderer 同为 internal driver（AnimationStateMachineComponent.cs:194），同节点默认 UpdateOrder=0 时谁先跑取决于挂载顺序（见 §3.2）；须给默认值/时序约定，并在测试里两种顺序都测。
- **【已确认】存档（§11）**：AnimationStateMachineSaveParticipant.SaveOrder=162（AnimationStateMachineSaveParticipant.cs:32），恢复时 SetState→ApplyState→_animator.Play（:114-120；AnimationStateMachineComponent.cs:349-387）。SkeletonRenderer 参与者未给 SaveOrder；若晚于 162 会覆盖状态机 Play 的结果，若早于 162 又被状态机覆盖；「由 .asm 驱动时谁为准」未定义。且 §11:442 说读档「按名重新装载并 Seek 到保存时间」，但 §7.7/§7.8 的公共 API 无 Seek/TrackTime（Animator 用 Play(name,startTime) 代替，Animator.cs:350-363）。建议补 SkeletonRenderer.Seek(track,time) 或 SkeletalAnimationState.Seek，并给参与者的 SaveOrder/优先级规则。editor-save 核实：Animator=160、TrackPlayer=161、AnimationStateMachine=162、Tween=163、Particles=180。
- **【已确认】测试缺口**：P3 验收（§13:488）只要求「Animation 既有状态机/事件/存档测试逐条 PASS」，没有「.asm 正向驱动 SkeletonRenderer」的用例（state → skeleton 的 Start/Finished/ExitTime/Loop/NamedClipEvent/参数）；建议 P3 加 SKEL 段正向验收。

---## 10. §12 性能预算、0 分配与确定性（文档 448–462）

### 10.1 预算算术（已确认冲突）

| 文档指标 | 文档行 | 核对 | 判定 |
|---|---|---|---|
| 加权网格重建 ≤30μs/骨架（1024 顶点×≤4 影响） | :456 | 若 300 个 48 骨角色也各自有 1024 顶点加权网格：300×30μs = **9,000μs = 9ms > 4ms** | 【已确认】互斥，除非 300 骨架场景顶点数远小于 1024（需写明，例如 ≤256 顶点：300×~7.5μs≈2.25ms） |
| 300 个 48 骨角色 CPU 合计 ≤4ms/帧 | :457 | 每角色 13.3μs；单骨架 64 骨+约束 ≤20μs（:455）→ 300×20μs = 6ms 也超；48 骨无约束的实际值未测 | 【推断】需在场景中限定「300 角色 = 48 骨、无约束、每角色顶点数 N」；否则三项指标冲突 |
| 每实例运行数据 ≤16KB（48 骨 + 1024 顶点网格缓冲） | :460、§7.6:315 | worldXY：1024×2×4B = 8,192B；deformXY：8,192B → **已 16,384B**；48 骨 ×(7 局部+6 世界 float)×4B = 2,496B；合计 ≥18,880B；另 slot/RGBA/RGB2/drawOrder/constraint state/PhysicsState/event queue/cursors 未计 | 【已确认】按 §7.6 字面无法达标。要么把 worldXY 移出「逻辑实例」（共享渲染暂存），deformXY 懒分配（无 deform 不占），并明确静态 boneIndices/localXY/weights 属于共享 MeshAttachment；要么把预算改为 32KB/64KB。需给逐项字节表 |
| 单骨架 Update（64 骨+2 IK+1 Transform+1 Path）≤20μs | :455 | Path 含 Newton×N 骨 + 弧长表/世界顶点；4 个约束；未测。20μs 在现代 CPU 可能可达，但若逐约束做子树重算、Path 每帧重算整条曲线世界顶点，风险高 | 【未验证】P4 实测；建议先做微基准 spike（含 GC 关闭、Release、warmup） |
| 数据加载 200KB JSON <15ms | :454 | System.Text.Json/自定义 reader 的分配与解析；未测 | 【未验证】建议用 200KB 夹具在 ConsoleVerify 基准 |
| 稳态分配 0B/frame（600 帧 GC.GetAllocatedBytesForCurrentThread() 差为 0） | :458 | 如果测量经过真实 NodeTree：Node.Update 每帧每节点 var snapshot = new IComponent[n];（Node.cs:811）即分配；SkeletonRenderer 节点的组件数≥2；事件反射每次 new object?[1]（ScriptEventMethodReflection.cs:297）+ LINQ 迭代器（:120-122）；DebugLog/warn 字符串、闭包等另计。若只测「Skeleton 内核 Update+顶点装配」的紧循环，可做到 0（需确认无 LINQ/闭包/new）。 | 【已确认】「0 B/frame」必须写清测量边界：非 NodeTree、非事件派发、Release、预热后 600 帧、无 GC 竞争、单线程；并明确 SkeletonRenderer.Update 走 NodeTree 时**不计入**该断言（或把 Node.cs:811 改为池化/复用——但那超出骨骼模块范围）。否则必失败 |
| 300 骨架压力 60FPS、托管内存 <250MB | :462 | 300×16KB=4.8MB 逻辑 + 数据/纹理/顶点缓冲；可能达标；但动态顶点缓冲每帧分配 if not pooled | 【未验证】随 4ms/顶点预算一起测 |

### 10.2 0 分配的实际障碍清单（已确认/推断）

- 【已确认】Node.cs:811：var snapshot = new IComponent[n]; 每个有组件的节点每帧 new 一次（注释声称两段式零每帧分配，但 snapshot 数组实际分配）。对 300 个骨架节点（每节点至少 SkeletonRenderer+Transform+…）→ 每帧 ≥300 个数组。若「0 B/frame」断言包含 NodeTree，不可达。
- 【已确认】ScriptEventMethodReflection.TryFindMethod 每次事件调用 EnumerateEventMethods（LINQ .Where + iterator 分配）、遍历组件、BuildArguments new object?[1]、MethodInfo.Invoke 的 object[] 装箱；AnimationEvent 结构体本身可能被装箱作为 args[0]（BuildArguments 的 args[0] = evt 会装箱）。→ 事件帧有分配。**建议**：0B/frame 断言中排除事件帧；事件派发另设「事件次数×分配」预算或允许少量；若必须 0，需缓存 MethodInfo/委托 + 池化参数（但破坏热重载安全，需重新解析）。
- 【已推断】AnimationPlayer.Update 的 new AnimationEventTriggeredEventArgs(e,_clip) 每事件分配（AnimationPlayer.cs:431,444）；AnimationStateMachineComponent 的 LINQ/.ToList() 仅在 bind（SceneStateMachineBinder.cs:36,38）非逐帧；Animator 的 ApplyCurrentFrame 可能走 SpriteAnimationOutput 无分配。骨骼实现若沿用 List<...>、HashSet per frame、字符串拼接/插值、闭包/委托捕获、LINQ、ToArray()、Enum.GetValues()、new EventPayload 都会破 0。建议在文档写「逐帧路径禁用清单」（§14:509 已有但可操作化），并让 --bench 用 GC.GetAllocatedBytesForCurrentThread() 断言「每帧 0」，附测量函数（只在 Skeleton 核心循环、预热 60 帧、跳过的 Debug/日志/事件）。
- 【已推断】「0 分配」与「渲染期懒算顶点」：若懒算触发 List 扩容、Array.Resize、顶点缓冲 new，则第一帧/容量增长帧有分配；断言 600 帧稳态时只测无扩容帧。文档应说「容量按高水位预分配；稳态 0，允许首次/扩容帧分配」。§8.2:362 已说「顶点/索引暂存数组按设备静态复用，禁止每帧 new」；但 Skeleton 侧的可变缓冲（deform/world）也要预分配。

### 10.3 确定性（已确认冲突 + 模拟）

- 见 §6.5：h=1/120、每帧 ≤4 步、溢出丢弃；平稳帧率下步数可对齐，但 144Hz 的 float32 累加残差会让 10s 末少 1 步（60Hz=1200、144Hz=1199；30Hz=1200；59.94Hz 599 帧=1199）。模拟代码为 acc=fround(acc+fround(1/fps)); while(acc>=fround(1/120) && steps<4){acc=fround(acc-fround(1/120)); steps++}。**这是推断/模拟，不是实现测试**；但已足够说明「终态误差≤1e-2」必须先写对比协议与容差定义（如 max|u| 或 max|world pos|，样本时刻，帧数/时长，是否含余量 flush）。
- 【已确认】FixedStepAccumulator（引擎现有）的语义是「达到上限后丢弃整步积压并 DroppedSteps++」（FixedStepAccumulator.cs:88-119）；文档 §7.4 的「溢出丢弃并计数」可复用其模式，但它的 StepSeconds=1/60（EngineGame.cs:68）不是 1/120。若骨架也自建 1/120 accumulator，需说明与引擎固定步（1/60）的关系：二者并行，物理和动画分别在不同相位推进；抖动/丢步行为是否一致要测。
- 【未验证】跨平台确定性：float 三角函数（MathF.Sin/Cos/Atan2）在不同平台/版本可能有 1ulp 差异；1e-2 终态容差可吸收，但「逐位一致」不可承诺。建议只承诺同平台/同运行时同输入 bit-equal（如果做到），跨平台容差。

---

## 11. 必须数值夹具锁定清单（建议 SKEL 编号 / SKEL-T 测试）

> 这些是「实现后不做这些断言，就无法判断是否按文档实现」的点；建议 P1/P2/P3 各自落到 SkeletalTests.cs。每条给出「输入→可期望输出/断言」。带 * 的是我算出的参考值（双精度/数学推导，需实现后复核）；非 * 为必须由实现/Spine 黄金值填的占位。

| ID | 主题 | 输入 / 断言 | 目的 |
|---|---|---|---|
| T-A01 | Affine 布局互操作 | Affine2D 构造 r=30°, shx=20°, shy=10°, sx=2, sy=3, t=(10,20)（Shear 用角度定义）→ M=(1.285575,1.532089,−1.928363,2.298133,10,20)*；ToWorld((1,1)) 与 Vector2.Transform((1,1), MonoMatrix) 误差 <1e-5；M31/M32↔M41/M42 映射 | 锁定行向量/平移行/Shear 公式 |
| T-A02 | L 顺序 | 同 T-A01；X 基角 atan2(M12,M11)=50°*、长 2；Y 基角 130°*、长 3；若按 Scale*Rotate*Shear*Translate 不同值；t 不被旋转/缩放 | 锁定 S·Sh·R·T 顺序与 Shear 定义 |
| T-A03 | 5 种 inherit | 父 r=40°, sx=2, sy=−1.5, shx=15°, shy=−10°, t=(20,−30)；子 r=25°, sx=1.2, sy=0.8, shx=5°, shy=8°, t=(10,5)；逐模式对黄金矩阵（Spine 或公式表）1e-4；重点：位置均按 P_lin·(x,y)+P_t；OnlyTranslation 线性=L；NoScale/NoScaleOrReflection 的 det 符号分支；skeleton scale±；无 skeleton scale 时 skelSx=skelSy=1 | 锁定 RC-03；防「仅保留 P 平移」错误 |
| T-A04 | 分解 canonical | 对 T-A01 矩阵：shx=0, r=50°, sx=2, sy=3, shy=−10°*；det<0 例（sx=2, sy=−3, r=0 → sy<0 或 r=180°，按选定 canonical）；−I 的歧义按 canonical 固定；sx=0 退化分支；det=0 | 锁定 RC-04；roundtrip=matrix→params→matrix |
| T-A05 | 参数 roundtrip | 非 canonical 原参数 (r=30, shx=20, shy=10, sx=2, sy=3) → M → canonical 参数 ≠ 原参数但再组合 M 误差 <1e-5；**不要**断言参数相等 | 澄清「往返」定义 |
| T-A06 | ToWorld/ToLocal | 随机仿射（含负缩放）100 组，ToLocal(ToWorld(p))≈p；det=0 的行为（不抛/返回 false） | 防逆矩阵奇异 |
| T-A07 | WorldRotation | 有 shear 时 WorldRotation=atan2(M12,M11)=r+shx*；与 editor 显示口径一致；写回不 churn | 锁定 |
| T-C01 | Bezier | [0.25,0.1,0.25,1] @x=0.5 → y≈0.80240339*（t≈0.69957244*），1e-5；端点 x=0→0、x=1→1 精确；曲线越界 x 控制点加载报错；y 越界行为（允许/夹紧）明确 | 锁定 Newton 细节 |
| T-C02 | 旋转多圈 | 0→720° 线性 @x=0.5 → 360°*（不是 0）；0→−90° 不 wrap；wrap 只在显示/混合最短角；若实现 shortestRotation opt-in，则其单测 | 防「最短路径」毁多圈 |
| T-C03 | key 边界 | time==key_i 取 right/left 按冻结规则；time<first / time>last；重复 time 加载报错；Stepped 取左值；单 key；空 timeline | 锁定 |
| T-C04 | 多值曲线 | translate x/y 各自 curve 不同（Spine 4.x per-value）→ 导入器结果；若 engine 只有单 curve，应报错/有损项；断言 | 锁定 RC-13 的曲线语义 |
| T-E01 | 事件区间 | event@0, event@0.2, event@duration, event 恰好落在 key；首帧 lastTime=−1；dt=0；dt=duration；dt=2.5 duration；loop/once；timeScale=0；timeScale<0；Seek 不触发 | 锁定 RC-09；写入表 |
| T-E02 | 事件队列 | 一次 Update 跨多个 key → 按时间顺序入队；派发顺序=入队顺序；监听器回调内 Play 不重入崩溃、新事件下一帧；连续 600 帧无事件 0 分配（若承诺） | 锁定派发时机/重入 |
| T-E03 | 事件映射 | .skel 事件 footstep：按选定的「事件名=方法名」或新映射，[EventCallback] OnFootstep(AnimationEvent) 命中；未命中告警只一次；int/float/string 载荷能否满足（按选型）；Label 不参与匹配（现状） | 锁定 RC-02 |
| T-M01 | 混合权重 | 两轨/单轨 crossfade 0→1：alpha=0,0.25,0.5,0.75,1；from alpha=0.5 时 alphaHold；interruptAlpha；mixDuration=0；chain from→mid→to；同动画重入；delay>0；timeScale=0；mixTime 推进源（dt vs dt×timeScale） | 锁定 §9.2 |
| T-M02 | timeline 模式 | to 含 X 不含 Y、from 含 X+Y：X 由 to 混合、Y 保留 from；from 不含；to 首次；多层链 | 防「简单线性混合」错 |
| T-M03 | 值域/混合 | rotate/translate/scale/alpha/rgb/deform 各自 Setup/First/Replace/Add × α=0/0.5/1；scale 符号混合（from 负 scale 到正）；Multiply 若支持 | 锁定 RC-14/RC-08 |
| T-M04 | 4 阈值 | mix=thr−ε, ==thr, +ε 对 event/attachment/drawOrder；alpha=alphaAttachmentThreshold；默认 0 行为；仅影响 from/entry | 锁定 §9.3 |
| T-M05 | 队列 | AddAnimation(a,0)→AddAnimation(b,0) 顺序；AddAnimation delay 计时从 0？；ClearTrack 中断正在 mixing；SetAnimation 替换队列 | 锁定 |
| T-I01 | 2 骨等边 | l1=l2=1, target=(1,0)：bendDir=+1 → 父 delta −60°*、子 delta +120°*、肘 (0.5,−0.866)*、末端 (1,0)*；bendDir=−1 镜像；mix=0.5 与文献值；inherit≠Normal 跳过 | 锁定 RC-11 符号 |
| T-I02 | 2 骨距离 | l1=2,l2=1：d=0.2（<|l1−l2|）不 compress 时末端在方向上的最近点（1）；d=3.2（>3）stretch → 父 sx=1+((3.2/3)−1)*alpha；uniform true/false；softness>0 时 stretch 关；非均匀父 scale（psx≠psy）用 Spine 精确分支或按选定策略 | 锁定 RC-11 |
| T-I03 | 1 骨 | 目标可达/过近 compress/过远 stretch/uniform；负 scaleX → +180°；inherit OnlyTranslation/NoRotationOrReflection；mix 0/0.5/1 | 锁定 1 骨 |
| T-I04 | IK 顺序 | 同 updateOrder 跨类型 tie、两个 IK 相邻、IK→Transform→IK 交替；子骨重算不污染兄弟；DFS 子树区间 | 锁定 RC-10 |
| T-T01 | Transform | local/world × relative × offset 非零 × 6 mix 0/0.5/1；rotation 最短角；scale 混合；源=父/目标=子；source 与 target 同一骨 | 锁定 §6.3 |
| T-P01 | Path | 直线段：spacingMode Length/Fixed/Percent/Proportional 下第 i 骨位置；Percent positionMode；offsetRotation；rotateMode Tangent/Chain/ChainScale；closed wrap；position<0 / >length 的 before/after 外推；mix 三量；target slot 无 PathAttachment → 不动；弧长精度/参考点容差 | 锁定 §6.4 |
| T-P02 | Path 数据 | 顶点绝对坐标载入后世界位置正确；若用相对坐标则与导入公式一致；closed/constantSpeed | 锁定 RC-12 |
| T-PHY01 | 物理子步 | 30/60/144Hz 按「相同子步数」比较 → 逐字段容差；按「相同时长」→ 记录步数/残差（模拟 10s：144Hz 1199 步 vs 60Hz 1200 步）；加一帧/末帧 flush 的约定；dt=1/20（超过 4 步）→ 丢弃步数计数、状态只推进 4 步 | 锁定 RC-06 |
| T-PHY02 | 物理力学 | 单通道 rotate：重力/风/惯性/strength/damping/mass 各取简单值（如 g=1, strength=1, damping=0.9, mass=1）→ 前 10 子步 u/ω 参考值；limit 每步上限；limit 触发；mix=0/0.5/1 对姿态；Reset 后 u=ω=0；SetToSetupPose 后；暂停（dt=0）；timeScale=0 | 锁定自研公式 |
| T-PHY03 | 插值 | 保存 u_prev/u，alpha=acc/h：渲染时取插值，逻辑读取为 u；alpha=0/0.5/1；禁用时零开销/原值；与 60Hz RenderInterpolation 不混用 | 锁定 RC-06 |
| T-S01 | 蒙皮 | 1 骨非加权：world = v·W；2 骨 50/50 加权：0.5(v1·W1)+0.5(v2·W2)；4 影响；5 影响通用路径；绑定坐标空间（setup 逆矩阵）夹具；零权重/权重和≠1（归一化？） | 锁定 §7.6 |
| T-S02 | deform | 非加权 deform（局部偏移）；加权 deform 位置按冻结空间；add/replace；多轨混合；deform 缺失=0；长度校验；SetToSetupPose 清 deform | 锁定未冻结的 deform 语义 |
| T-S03 | AABB/可见 | 空附件/换肤后；deform 后；约束后；poseVersion 触发重建；同帧多处读只重建一次（计数器） | 锁定 |
| T-D01 | drawOrder | key offsets 递增/递减/交叉；不重建对象只重排索引；阈值；回 setup；与 Slot[] 表示的统一 | 锁定 §7.3 与 §7.6 |
| T-Z01 | 0 分配 | 预热 60 帧后 600 帧：测「State.Update+Apply+constraints+world+mesh 装配」；GC.GetAllocatedBytesForCurrentThread 差=0；事件帧/NodeTree 驱动日单独测（见 §10.2）；另记录 300 骨架/帧 | 锁定 0B/frame 口径 |
| T-Z02 | 内存 | 按字段拆：48 骨、20 slot、1024 顶点 worldXY/deformXY、共享 Mesh 静态数据、约束/PhysicsState/游标；实测 per-instance 与 §12:460 对比 | 锁定 16KB |
| T-Z03 | 性能 | 单骨架 64 骨+2 IK+Transform+Path ≤20μs；1024 顶点加权网格 ≤30μs；300×48 骨（明确顶点数）≤4ms；200KB JSON <15ms；均在 Release/x64/预热后中位数，打印实测 | 锁定 §12 |
| T-SM01 | 状态机正向 | .asm（含 ExitTime/参数/ClipFinished/NamedClipEvent/Loop 的 state）驱动 SkeletonRenderer：Start/Complete/Loop/NamedEvent、NormalizedTime、PlaybackSpeed；.anim 旧路径回归；缺失动画/缺失 Animator 的告警与分支；与 SkeletonRenderer 同节点两种 UpdateOrder | 锁定 RC-07 |
| T-SM02 | 存档 | 保存/读档后轨道时间、皮肤、附件、插槽色、物理重置；SaveOrder 与状态机 162 的优先级；Seek API | 锁定 §11 交界 |

---

## 12. 需要 lead/评审裁决的事项（不要由实现者默默选）

1. **约束顺序**：全局 (updateOrder, 数据索引)（推荐）还是固定类型序？IK/Path/Physics 的 updateOrder 字段与默认值？SkeletonRenderer.UpdateOrder 与约束 updateOrder 是否改名消歧。
2. **inherit 语义基准**：是否承诺与 Spine 4.2 一致（则按 §5.3 公式并加 skeleton scale 字段/约定）；还是引擎简化版（须明确简化规则与夹具）。OnlyTranslation 的位置规则必须先改。
3. **分解 canonical**：采用本报告 §5.4 的 shx=0, sx≥0, sy=sign(det)\|v\|, shy=atan2(−dot,det)，还是其他；−I 归 180° 还是负缩放；退化阈值；world→applied-local 是否按 inherit 分支。
4. **物理**：自研模型（推荐，明说不是 Spine 4.2 行为）vs 尽量贴 Spine 4.2；字段 schema（channel 权重、strength/damping 位置、limit 语义、mass/inertia、step）；h=1/120 与引擎 1/60 固定步的关系；30/60/144Hz 的「一致」如何定义与量纲；alpha 来源（骨架 accumulator 残差 vs 全局 RenderInterpolation）；Reset 触发矩阵。
5. **事件契约**：Core AnimationEvent 原地扩展（需新增骨骼 payload/多字段），还是 SkeletalEventPayload；事件名→方法名约定（建议事件名=方法名）；int/float/string 怎么传；0 分配是否排除事件帧。
6. **事件区间**：(lastTime,time] + lastTime=-1 首帧（推荐，Spine 式）还是保持 [from,to) 与 .anim 一致；t=0/t=duration/多圈/Seek/timeScale=0 的规则。
7. **预算修订**：300 骨架的顶点数/约束数定义；16KB 是「逻辑实例」还是含 worldXY；0B/frame 的测量边界（是否走 NodeTree、是否事件帧）；是否值得为 0 B/frame 改 Node.cs:811（超模块范围，建议不改、改口径）。
8. **状态机桥接范围**：IAnimationClipHost 完整成员；.asm ClipName 双语义（.anim vs .skel 动画名）由谁解析；.asm 无 Loop 字段时循环策略；[DependsOn] 处理；是否 v1（P3）就做还是后移；SaveOrder 与「谁为准」；补正向验收。
9. **时间轴 keyframe 值域**：rotate/translate 相对 setup、scale 乘 setup（Spine）还是绝对值；每 timeline 的 blend 公式；多值逐分量曲线是否支持（不支持则导入报告有损）。
10. **2 骨 compress**：删除或标为扩展；非均匀缩放下 IK 是精确实现还是限制/告警；softness 用 Spine 公式还是自研；IkChainSolver 是否公开 API、是否参与调度。
11. **排期冲突**：PathAttachment（P3 vs P2 验收）、LinkedMesh（P3 vs P2）、PathSolver P2；统一后同步摘要/§13/§7.3/§7.6（diagram 已报）。
12. **游标策略**：per-entry 游标数组（内存↑）vs 无状态 lastTime 搜索（CPU↑）；在 P2 多轨前定。

---

## 13. 未验证 / 待办与建议 spike 顺序

**【未验证】**（不能在本次评审中证明，必须 spike/实现后测）：

- 20μs/30μs/4ms/15ms 的真实可达性（无实现，未跑基准；未测 CPU 型号/Release 配置）。
- 0 B/frame 在「Skeleton 核心循环」能否 0：需实际写 600 帧测试；本报告只确认「经过 NodeTree/事件反射必有分配」。
- 16KB 实例内存在实际数据结构下的值（本报告仅为 §7.6 字面 SoA 的算术下界 ≥18,880B）。
- 物理 30/60/144Hz 的误差是否 ≤1e-2：需按定义好的协议实测；本报告只给出浮点累加模拟（10s：1199 vs 1200 步）和「丢步」的反例推理。
- Spine 4.2 参考行为与本引擎自研语义的逐项差异（本报告对照的是 4.2 分支源码；4.0–4.3 的字段差异未核；§6.4 导入器需单独核）。
- Spine 4.2 UpdateAppliedTransform 的精确公式细节（本报告 §5.4 给的是我独立推导的自洽 canonical，不保证与 Spine 内部 canonical 逐位一致；若要以 Spine 为黄金值，需用它做对拍并定义 canonical——**不要**照抄源码，注意 §14:505 许可）。
- .asm 正向驱动骨架的实际可运行性、存档/读档顺序、SceneStateMachineBinder 的改造成本。
- 现有 Animation 模块回归是否会被 IAnimationClipHost 抽取影响：未做（无实现）；需按 §13:488 逐条跑。
- 0 B/frame 与「高水位预分配」：容量增长帧必然分配，需明确稳态定义。

**建议 spike 顺序（投入产出比）**：

1. **S0（0.5 天）**：3 份 IVT 白名单 + 最小 SkeletonRenderer 继承 IUpdatableDriver/实现 IRenderable<IRenderer> 的编译验证（RC-01/RC-15）；AnimationEvent 选型 spike（能否不改反射就满足 §10 示例）。
2. **S1**：Affine2D + 5 inherit + canonical 分解 + 夹具 T-A01..A07；这是所有约束/IK/蒙皮的基础。
3. **S2**：事件区间/首帧/多圈 + 阈值 4 个的纯逻辑原型（不依赖渲染），锁 T-E01/T-M04。
4. **S3**：物理独立 sim（无渲染）验证 30/60/144 协议 + alpha 来源；决定自研模型公式。
5. **S4**：0 分配/性能基准骨架（64 骨+约束、1024 顶点蒙皮）先测再回填预算；同时核实 16KB。
6. **S5**：.asm 桥接的接口草图 + binder 分支 + 一个 .asm→Skeleton 正向用例，再决定 P3 范围。

---

## 附录 A：本次实际执行的核对命令与结果（摘要）

- Test-Path src/Engine/StoneEngine.Skeletal → False；Select-String -SimpleMatch StoneEngine.Skeletal（src 下全部 .cs/.csproj）→ 0。
- git rev-parse --abbrev-ref HEAD → main；git log -1 --oneline → be7683a feat: add audio and video file icons with format badges；git status --porcelain | Measure-Object → 128（未回滚/未改；仅新建本报告）。
- read docs/CodeWiki/25-skeletal-animation.md → totalLines=526（注：PowerShell Get-Content 因编码显示 357，行数以 read 工具为准）。
- grep 命中关键点：UpdateContracts.cs:9-26,126,138；Node.cs:811,827；ScriptEventArgumentKind.cs:85-130；ScriptEventMethodReflection.cs:195-259,297；AnimationPlayer.cs:419-448；AnimationStateMachineComponent.cs:23,211,230-233,355-380；SceneStateMachineBinder.cs:50-77；Transform.cs:397,454,481-482；EngineGame.cs:68,157-167；RenderManager.cs:424；RenderInterpolation.cs:25-62；PhysicsController.cs:113-117；FixedStepAccumulator.cs:88-119；SpriteBatchExpansion.cs:410-436。
- 外部：Spine 4.2 raw 源码（Bone.cs、IkConstraint.cs、IkConstraintData.cs、TransformConstraintData.cs、PathConstraint.cs、PathConstraintData.cs、PathAttachment.cs、PhysicsConstraint.cs、AnimationState.cs、Animation.cs）只读；行号已在正文标注（4.2 分支，2026-12-19 访问）。
- 交叉并入：render-assets 的 RC-01/RC-15（IRenderable<IRenderer>、Layer/Visible、3 份 IVT、ITimeScaleAware、Affine2D 映射、Y 翻转 shear/附件；详见 .temp/skeletal-review/render-assets.md）；risk-decisions 的预算/桥接复核；diagram 的时序/顺序/排期冲突；editor-save 的 SaveOrder 162 与 Seek API 缺口；module-catalog 的 IVT 接线。
- 数值演算（本报告使用的自算/模拟，不是仓库测试）：T-A01 矩阵、T-A04 canonical、T-I01 等边 IK、T-C01 Bezier、10s float32 累加步数。脚本为临时 JS（未写入仓库）；可复现的公式已在对应小节给出。

## 附录 B：给 lead 的一句话结论

**「可以立项，但 P0 前必须先冻结 3 张表（inherit/分解公式、事件与阈值语义、物理+预算口径），并补 3 份 IVT 白名单 + IRenderable<IRenderer> 契约；否则 P1 起会用测试返工埋单。」** 本报告所有高优先项均为**文档/现有代码可复核的确定性问题**；性能数字与 Spine 对照的少量细节是未验证项，已在 §13 单列。
