# StoneEngine 2D 骨骼动画 API 参考（StoneEngine.Skeletal）

> **自动生成，请勿手改此文件**：由 StoneEngine.Skeletal.dll 的公开 API 反射 + 源码 XML 注释（StoneEngine.Skeletal.xml）生成。
> 生成时间：2026-12-20（Round 9 终局，最后代码状态）。修改 API 文档请改源码 XML 注释后重新生成。

配套阅读：
- 使用指南 / 文档地图：[25-skeletal-animation-guide.md](25-skeletal-animation-guide.md)
- 总体方案：[25-skeletal-animation.md](25-skeletal-animation.md)
- 数据格式：[25-skeletal-format-v1.md](25-skeletal-format-v1.md)
- 多轨状态机契约：[27-skeletal-multitrack-state.md](27-skeletal-multitrack-state.md)
- 渲染/DebugDraw：[25-skeletal-p4-rendering.md](25-skeletal-p4-rendering.md)
- 导入器：[26-spine-import.md](26-spine-import.md)

本页按命名空间 StoneEngine.Skeletal（及 StoneEngine.Skeletal.Save、StoneEngine.SceneAssets.SceneSkeletonBinder）列出 **107 个公开类型**及公开字段/属性/方法/事件。成员签名用简化类型名；完整 CLR 名称可由 StoneEngine.Skeletal.dll 反射查看。未列入 internal/private 成员。

## 类型索引

### 运行时核心（Skeleton / Bone / Slot / Attachment / Event）

| 类型 | 种类 | 摘要 |
|---|---|---|
| [Attachment](#type-attachment) | class | 附件运行时基类（P2-A：region / mesh 联合）。世界顶点由各子类按当前骨骼世界矩阵计算（skeleton 空间）。 |
| [Bone](#type-bone) | class | 骨骼运行时实例（每 Skeleton 一份）：局部姿态字段（弧度）+ 世界仿射矩阵。 局部矩阵 L = Scale·Shear·Rotate·Translate；5 种 inherit 由 … |
| [BoundingBoxAttachment](#type-boundingboxattachment) | class | BoundingBox 附件运行时（P2-C1）：骨局部顶点（≥3）→ 世界（slot.Bone.World×局部）；不参与绘制（仅调试/命中）。 不支持 deform（P2-C1：defo… |
| [ClippingAttachment](#type-clippingattachment) | class | Clipping 附件运行时（P3a-2b）：骨局部简单多边形 → skeleton 空间世界顶点（不参与绘制；由 builder 生成单级 stencil 裁剪计划）。 顶点不要求 ≥3 … |
| [MeshAttachment](#type-meshattachment) | class | 网格附件运行时实例（P2-A，不可变数据 + 每 Skeleton 一份 bone 引用）： unweighted：world = slot.Bone.World × (x,y)（槽骨局部）… |
| [PathAttachment](#type-pathattachment) | class | Path 附件运行时（P2-C2）：控制点为 slot 骨局部坐标（世界 = slot.Bone.World×局部）；不参与绘制； 作为 Path 约束的目标（target slot 的当前… |
| [PointAttachment](#type-pointattachment) | class | Point 附件运行时（P2-C1）：无顶点/不参与绘制；提供骨局部点 → 世界位置/世界角。 世界位置 = slot.Bone.World.TransformPoint(X,Y)；世界角 … |
| [RegionAttachment](#type-regionattachment) | class | 区域附件运行时实例（不可变几何）：局部四角 + 图集 UV。 冻结几何：局部四角 (±w/2, ±h/2) → 缩放 (scaleX,scaleY) → 旋转 (rotation) → 加 … |
| [Skeleton](#type-skeleton) | class | 骨架运行时实例（每实体一份）：Bone[] / Slot[] / 世界矩阵 / poseVersion / 活动皮肤。 数据来自共享不可变 SkeletonData；附件运行时（region… |
| [SkeletonEvent](#type-skeletonevent) | struct | 一条已触发事件（不可变值）：事件名=目标方法名，Time=事件关键帧时间（秒，≥0），值来自 EventData 默认参数。 |
| [SkeletonEventDispatcher](#type-skeletoneventdispatcher) | class | 骨骼事件反射派发器（25A §4.5 冻结契约；不改现有反射/不新增 payload 类型）： 事件名=目标 [EventCallback] 方法名（Ordinal）；按唯一非默认字段决定参… |
| [SkeletonEventQueue](#type-skeletoneventqueue) | class | 事件队列（每 SkeletalAnimationState 一份）：Update 入队，由组件在 Update 末尾 drain。 |
| [Slot](#type-slot) | class | 插槽运行时实例：当前附件（region/mesh）、RGBA tint、所属骨。P1 仅 normal 混合。 |

### 动画状态机（多轨）

| 类型 | 种类 | 摘要 |
|---|---|---|
| [MixBlend](#type-mixblend) | enum | 混合模式（P2-C2）：Setup=从 setup 混入；First=直接写目标（忽略 alpha）；Replace=lerp(current,target,alpha)； Add=curr… |
| [SkeletalAnimationState](#type-skeletalanimationstate) | class | 多轨骨骼动画状态机（P2-C2）：track 0 为 base，track 1..15 为叠加/覆盖轨；支持 Alpha/MixBlend、 交叉淡化（SetAnimation mixDur… |
| [SkeletonTrackEntry](#type-skeletontrackentry) | class | 单条轨道条目（P1 单轨；P2-C2 启用混合字段：Alpha/MixDuration/MixTime/Blend/MixingFrom/四阈值/EffectiveAlpha）。 Track… |

### 数据模型 / 时间轴 / 约束数据

| 类型 | 种类 | 摘要 |
|---|---|---|
| [AnimationData](#type-animationdata) | class | 一个动画（不可变）：时长 + 全部时间轴 + 事件时间轴 + 关键帧计数。 |
| [AttachmentData](#type-attachmentdata) | class | 附件数据联合基类（P2-A：region / mesh）。Key = skin 中附件 key；Path = 图集区域名。 |
| [AttachmentTimeline](#type-attachmenttimeline) | class | 插槽附件时间轴（离散）：t<首帧 → setup 附件；否则取最后一个 time≤t 的 name（null=清空）。 |
| [BoneChannel](#type-bonechannel) | enum | 骨骼局部通道（每条 P1 时间轴只驱动一个标量通道；translate 在读取期拆成 X/Y 两条）。 |
| [BoneData](#type-bonedata) | class | 骨骼 setup 数据（不可变，由 SkeletonJsonReader 构造，跨 Skeleton 实例共享）。 |
| [BoneTimeline](#type-bonetimeline) | class | 单通道骨骼时间轴。值域（25A 冻结）：rotate / translate / shear = setup 相对增量；scale = setup 倍率。 段内 progress：linea… |
| [BoundingBoxAttachmentData](#type-boundingboxattachmentdata) | class | BoundingBox 附件数据（P2-C1）：骨局部顶点（≥3）；无图集区域（Path 默认=key，仅存储）。 |
| [ClippingAttachmentData](#type-clippingattachmentdata) | class | Clipping 附件数据（P3a-2b，单级 stencil 裁剪）：骨局部简单多边形 + 可选结束 slot（排除）。 无图集区域（path 只存储、不进 RequiredAtlasRe… |
| [ConstraintData](#type-constraintdata) | class | 约束数据基类（不可变）：Name 全局唯一；Order 为排序主键（升序，缺省 0）；DataIndex 为文件顺序（稳定 tie-break）。 |
| [ConstraintMixChannel](#type-constraintmixchannel) | enum | 约束 mix 通道（P3a-2b；2026-12-20 六 mix 扩展）：IK/Physics 用 Mix；Transform 用旧 4 mix + 官方独立 MixX/MixY/MixScaleX/MixScaleY；Path 用 RotateMix/TranslateMix。 |
| [ConstraintMixTimeline](#type-constraintmixtimeline) | class | 约束 mix 时间轴（P3a-2b；animations.<a>.constraints.<name>.<channel>）：标量 [0,1]，linear/stepped/Bezier。 … |
| [ConstraintType](#type-constrainttype) | enum | 约束类型（P2-B：ik / transform；P2-C2：path；P3a-2：physics）。 |
| [CurveEvaluator](#type-curveevaluator) | class | 归一化曲线求值（v1 冻结）：给定段内线性 u∈[0,1]，返回 progress。 Bezier：求 s 使 Bx(s)=u（Bx(s)=3(1−s)²s·cx1+3(1−s)s²·cx2… |
| [CurveKind](#type-curvekind) | enum | 关键帧段曲线类型（缺省 linear；"stepped"；Bezier [cx1,cy1,cx2,cy2]）。 |
| [DeformTimeline](#type-deformtimeline) | class | Deform 时间轴（P2-C1；mesh 顶点偏移，线性绑定空间）：每 key 的 value 为 2V 个偏移 [dx0,dy0,...]。 t<首帧 → 0 偏移（不写）；t≥末帧 →… |
| [DrawOrderOffset](#type-draworderoffset) | struct | DrawOrder 的单个槽位偏移（offsets[k]）：SlotIndex + 相对其当前下标的有符号偏移（应用时 clamp）。 |
| [DrawOrderTimeline](#type-drawordertimeline) | class | DrawOrder 时间轴（P2-C1；离散、无 curve）。t<首帧 → setup 顺序；否则取最新 time≤t 的 key： offsets 省略/空 → 恢复 setup 顺序；… |
| [EventData](#type-eventdata) | class | 事件定义（默认参数，来自 .skel 的 events 对象）。事件名 = 目标 [EventCallback] 方法名（Ordinal）。 |
| [EventTimeline](#type-eventtimeline) | class | 事件时间轴。事件不在 Apply 中触发：由 SkeletalAnimationState.Update 用绝对时间区间 (lastAbsolute, newAbsolute] 调 Skel… |
| [IkConstraintData](#type-ikconstraintdata) | class | IK 约束数据（P2-B）。bones 1..2；2 骨时 bones[1] 必须是 bones[0] 的直接子骨。 全部为自研语义（见 ConstraintSolver 顶部公式注释）：m… |
| [InheritTimeline](#type-inherittimeline) | class | 骨骼 inherit 时间轴（P2-C1；离散、无 curve）：t<首帧 → setup Data.Inherit；否则取最新 time≤t 的 InheritMode。 写 Bone.I… |
| [MeshAttachmentData](#type-meshattachmentdata) | class | 网格附件数据（P2-A；不可变）。uvs 为 2V 页归一化（[0,1]，左上原点 v 向下）；triangles 为 3T 顶点索引； vertices 中 weighted=false … |
| [MeshInfluenceData](#type-meshinfluencedata) | struct | 加权蒙皮的一条影响（不可变）：骨索引 + 该骨局部坐标 + 归一化权重（权重和=1，加载期归一化）。 |
| [PathAttachmentData](#type-pathattachmentdata) | class | Path 附件数据（P2-C2）：3N+1 个**骨局部**三次 Bezier 控制点（open: N≥1；closed: N≥2 且末点==首点）。 无图集区域（Path 默认=key，仅… |
| [PathConstraintData](#type-pathconstraintdata) | class | Path 约束数据（P2-C2）。bones 1..512（按序）；target 为目标 slot（其 setup/default 附件须为 PathAttachment）。 positio… |
| [PathPositionMode](#type-pathpositionmode) | enum |  |
| [PathRotateMode](#type-pathrotatemode) | enum |  |
| [PathSpacingMode](#type-pathspacingmode) | enum |  |
| [PhysicsConstraintData](#type-physicsconstraintdata) | class | Physics 约束数据（P3a-2，自研，不宣称与 Spine 4.2 逐比特一致）。 单骨通道：x/y/rotate/scaleX/shearX 各自独立偏移弹簧；外部目标 = loca… |
| [PointAttachmentData](#type-pointattachmentdata) | class | Point 附件数据（P2-C1）：骨局部锚点 (X,Y) 与局部旋转（弧度）；无图集区域（Path 默认=key，仅存储）。 |
| [RegionAttachmentData](#type-regionattachmentdata) | class | 区域附件数据（P1；不可变）。x/y 为四边形中心相对骨原点的偏移，rotation 为弧度。 |
| [SkeletalBlendMode](#type-skeletalblendmode) | enum | 插槽混合模式（数据枚举；P1 仅 normal，其余在读取期报 UNSUPPORTED_BLEND）。 |
| [SkeletonTimeline](#type-skeletontimeline) | class | 时间轴基类（P1 单轨；Apply 以 alpha=1 直接写入 setup 相对姿态）。 |
| [SkinData](#type-skindata) | class | 皮肤（P2-A 多皮肤）：slotName → attachmentKey → AttachmentData（region 或 mesh）。 |
| [SlotColorKind](#type-slotcolorkind) | enum | 槽颜色时间轴种类：P2-C1 light 为 rgba/rgb/alpha；P3a dark 为 rgb2（仅 RGB）/rgba2（绝对四通道）。 |
| [SlotColorTimeline](#type-slotcolortimeline) | class | 槽颜色时间轴（P2-C1；绝对色，非 setup 相对）：0..1 分量，段内组件线性/stepped/Bezier（同一 progress）。 t≤首帧取首值、t≥末帧取末值。写入 Slo… |
| [SlotData](#type-slotdata) | class | 插槽 setup 数据（不可变）。 |
| [TransformConstraintData](#type-transformconstraintdata) | class | Transform 约束数据（P2-B；2026-12-20 六 mix）：source 骨 → bones[] 目标骨；旧 4 mix（rotate/translate/scale/shear）+ 官方独立 MixX/MixY/MixScaleX/MixScaleY； offsets 6 个（… |

### 数学 / 继承 / 约束求解

| 类型 | 种类 | 摘要 |
|---|---|---|
| [Affine2D](#type-affine2d) | struct | 2D 仿射矩阵（行向量约定：v' = v * M；对齐引擎 Vector2.Transform(v, Matrix)）。 布局：[[M11, M12], [M21, M22], [M31, … |
| [BoneInheritance](#type-boneinheritance) | class | 骨骼继承合成（5 模式精确公式，行向量/弧度；v1 无 skeleton.scaleX/Y，故恒为 1）。 所有模式的位置都先按父级完整线性矩阵变换：W_t = (x,y)·P_lin + … |
| [ConstraintInstance](#type-constraintinstance) | class | 约束运行时实例基类（P2-B）。Data 为共享不可变数据；实例持有解析好的 Bone 引用。 |
| [ConstraintSolver](#type-constraintsolver) | class |  |
| [IkChainSolveMethod](#type-ikchainsolvemethod) | enum | 多骨 IK 链的求解算法（供 IkChainSolver 的通用入口使用）。 |
| [IkChainSolveResult](#type-ikchainsolveresult) | struct | IkChainSolver 的求解结果（值类型，不持有任何引用）。 所有距离/坐标均为世界空间像素；Error 是**实际末梢到原始目标**的距离（不是到钳制后目标）。 |
| [IkChainSolver](#type-ikchainsolver) | class | 多骨 IK 链求解器（脚本 / 程序化触手、尾巴、发辫等扩展；**不属于 .skel 标准约束**）。 设计约束（冻结）： 不读写任何 .skel/.skatlas 资产，不进入 <code… |
| [IkConstraintInstance](#type-ikconstraintinstance) | class | IK 约束运行时实例。 |
| [InheritMode](#type-inheritmode) | enum | 骨骼继承模式（与 25A v1 字符串枚举严格对应：normal / onlyTranslation / noRotationOrReflection / noScale / noScale… |
| [PathConstraintInstance](#type-pathconstraintinstance) | class | Path 约束运行时实例（P2-C2）：目标为目标 slot（当前 PathAttachment）。 |
| [PathSolver](#type-pathsolver) | class | P2-C2 Path 约束求解（纯自研；世界=skeleton 空间；不依赖任何第三方运行时）。 路径模型：控制点世界 Cp[j]=targetSlot.Bone.World×PathAtt… |
| [PhysicsChannel](#type-physicschannel) | enum | Physics 通道索引（与 PhysicsConstraintData 的 5 个 bool 对应）。 |
| [PhysicsConstraintInstance](#type-physicsconstraintinstance) | class | Physics 约束运行时实例（P3a-2）：每骨架一份状态（u=通道偏移，ω=速度，父骨惯性采样，base 捕获）。 不共享；不参与 Save（瞬态）。 |
| [PhysicsSolver](#type-physicssolver) | class | Physics 约束求解（P3a-2，纯自研）： 1) AdvancePhysics(dt) 用固定子步 h=1/120（每调用最多 8 步，溢出丢弃并计数）； 2) 每子步对每个启用通道独… |
| [TransformConstraintInstance](#type-transformconstraintinstance) | class | Transform 约束运行时实例。 |

### 加载 / 图集 / .skelb

| 类型 | 种类 | 摘要 |
|---|---|---|
| [AtlasPage](#type-atlaspage) | class | 图集页（有序；页序=文件序）。Name = 纹理资源名（Content 相对去扩展名），不持有 Texture2D。 |
| [AtlasRegion](#type-atlasregion) | class | .skatlas 解析后的图集区域（不可变）。P1 仅未旋转/未裁剪（rotate=false、orig==size、offset=0,0、index=-1）， 字段保留供 P2 扩展。区域… |
| [SkeletalBinaryCodec](#type-skeletalbinarycodec) | class | P4 <code>.skelb</code> 二进制容器 v1（自研；小端序）。**重要：v1 只是「STSK 头 + 长度 + CRC32 + 原样 UTF-8 Stone JSON pa… |
| [SkeletonAtlas](#type-skeletonatlas) | class | .skatlas 解析结果：有序页 + 跨页全局 Region 索引（Name→AtlasRegion）。纯 CPU 数据，不持纹理。 |
| [SkeletonAtlasLoader](#type-skeletonatlasloader) | class | <code>.skatlas</code> 资产加载器（IAssetLoader`1）：读取字节 → SkeletonAtlasParser 严格解析。 |
| [SkeletonAtlasParser](#type-skeletonatlasparser) | class | .skatlas v1 严格文本解析器（25A §5 冻结文法）： 页名行 → 页属性（含 ':'）→ 区域（首行不含 ':'，其属性含 ':'）；空行=页分隔；页内不得空行。 所有错误抛 … |
| [SkeletonData](#type-skeletondata) | class | 骨骼数据资产（.skel v1/P2-A 解析结果，不可变、跨 Skeleton 实例共享）。 只承载 setup 数据 + 不可变时间轴 + 全部皮肤；每实体可变状态在 Skeleton。 |
| [SkeletonDataLoader](#type-skeletondataloader) | class | <code>.skel</code> 资产加载器（IAssetLoader`1）：读取字节 → SkeletonJsonReader 严格解析。 失败抛 SkeletonLoadExcept… |
| [SkeletonJsonReader](#type-skeletonjsonreader) | class | .skel v1 严格 JSON 读取器（唯一数据契约：docs/CodeWiki/25-skeletal-format-v1.md）。 校验顺序：顶层键白名单 → format → ver… |
| [SkeletonLoadException](#type-skeletonloadexception) | class | .skel / .skatlas 加载错误（冻结错误码见 25A §8）。所有错误必须带来源文件与 JSON 路径（或 file:line）。 |

### 渲染 / 顶点装配 / DebugDraw

| 类型 | 种类 | 摘要 |
|---|---|---|
| [SkeletalAssemblyInput](#type-skeletalassemblyinput) | class | 一个骨架实例的 CPU 装配输入（纯数据，无 GPU 依赖，可无头构造/断言）。 世界变换（v1 冻结，lead 已确认）：<code>v_world = v_skeleton * Flip… |
| [SkeletalClipMask](#type-skeletalclipmask) | struct | P3a-2b：装配后的 clip mask（世界空间顶点：已乘 Flip×NodeWorld；三角形局部 0 基下标）。 位于 ClipMasks；渲染器按 ClipIndex 取用。 |
| [SkeletalClipMaskItem](#type-skeletalclipmaskitem) | struct | P3a-2b：builder 产出的 clip mask（skeleton 空间世界顶点；已含 slot.Bone.World，尚未乘 Flip/NodeWorld）。 与 ClipInde… |
| [SkeletalClipMath](#type-skeletalclipmath) | class | P3a-2b Clipping 纯 CPU 几何工具：mask 多边形三角化（凸→顶点 0 的三角扇；凹简单多边形→ear clipping；失败回退扇）。 全部无 GPU 依赖，可无头断言… |
| [SkeletalColorMath](#type-skeletalcolormath) | class | P3a-1 双色染色 + 四混合模式的**纯 CPU 参考实现**（无 GPU 依赖，供无头断言/文档样本；与 skeletal.fx + BlendState 逐式对应）。 双色（仅当 s… |
| [SkeletalDebugDraw](#type-skeletaldebugdraw) | class | P4 骨骼调试叠加数据生成（纯 CPU；无 GPU 依赖，可无头断言）。 输入 Skeleton 的**当前姿态**（调用前先 UpdateWorldTransform / Apply）；输… |
| [SkeletalDebugLayer](#type-skeletaldebuglayer) | enum | P4 DebugDraw 图层（位标志；用于只画需要的类别）。 |
| [SkeletalDebugOptions](#type-skeletaldebugoptions) | class | P4 DebugDraw 选项（class：默认 Layers=All、Root=Identity、JointSize=3、AxisLength=10）。 |
| [SkeletalDebugSegment](#type-skeletaldebugsegment) | struct | P4 调试线段（世界空间；A→B；Layer=所属图层；Color=固定图层色）。 |
| [SkeletalDrawItem](#type-skeletaldrawitem) | struct | CPU 装配的一条可绘制记录：一个 slot 当前 Region 附件的**骨局部四角** + **页归一化 UV** + 页/混合/采样键。 由 SkeletalRenderDataBui… |
| [SkeletalFilter](#type-skeletalfilter) | enum | 骨骼图集纹理采样过滤方式（P0 仅声明字段值，渲染接入在 P1 落地）。 |
| [SkeletalFrameBuffer](#type-skeletalframebuffer) | class | 一帧的 CPU 装配结果缓冲（跨帧复用；高水位扩容，稳态不分配）。 由 SkeletalVertexAssembler 追加多个骨架；按 draw order 顺序保存顶点/索引与相邻同键段。 |
| [SkeletalMeshItem](#type-skeletalmeshitem) | struct | 一个 Mesh 附件的 CPU 装配几何（P2-A）：**skeleton 空间世界顶点**（runtime 已按槽骨/权重骨完成蒙皮， 尚未乘 Flip/NodeWorld）、页归一化 U… |
| [SkeletalMeshRenderer](#type-skeletalmeshrenderer) | class | 骨骼网格批量渲染器（纯自研；P1 实绘制）：CPU 顶点装配 + 单 pass 着色器 + DrawUserIndexedPrimitives。 流程（25 号方案 §8，经评审修订）： ①… |
| [SkeletalRenderDataBuilder](#type-skeletalrenderdatabuilder) | class | 从运行时姿态构建 CPU 装配输入（纯 CPU、无 GPU 调用；可无头断言）。 只读 Skeleton：按 <code>Skeleton.DrawOrder</code>（当前 draw … |
| [SkeletalRendererInstaller](#type-skeletalrendererinstaller) | class | SkeletalMeshRenderer 的幂等注册器（双检锁 + try/catch 兜底，对齐 <code>ParticleRendererInstaller</code> / <cod… |
| [SkeletalRenderingStats](#type-skeletalrenderingstats) | struct | P4：SkeletalMeshRenderer 的渲染状态/性能统计快照（值类型；由 Stats 返回，可无头读取）。 - <code>LastFrame*</code>：最近一次 Batc… |
| [SkeletalSamplerMode](#type-skeletalsamplermode) | enum | 采样器选择（段键的一部分）。EngineDefault = 跟随引擎当前默认采样器 （<code>SpriteRenderConfiguration.DefaultSamplerState<… |
| [SkeletalSegment](#type-skeletalsegment) | struct | 一个连续同键绘制段：PageIndex × Blend × Sampler。 只合并**相邻**同键段；段内索引是相对 VertexStart 的 0 基局部索引 （MonoGame Dra… |
| [SkeletalShaderAssets](#type-skeletalshaderassets) | class | 内置骨骼着色器资源的发现/加载入口（纯自研；无 Spine/第三方）。 <code>shaders_sources/skeletal.fx</code> 由 <code>tools/Ston… |
| [SkeletalVertex](#type-skeletalvertex) | struct | 骨骼网格顶点：位置（世界空间，z=0）+ 直通 alpha 顶点色（light）+ 图集 UV + 双色暗色 DarkColor（P3a-1）。 布局：Position(Vector3)@0… |
| [SkeletalVertexAssembler](#type-skeletalvertexassembler) | class | 纯 CPU 顶点/索引装配器（无 GPU 依赖，可无头断言）。 P1：每个 Region 绘制项 → 4 顶点（TL,TR,BR,BL）+ 6 索引（TL,TR,BR / TL,BR,BL）… |
| [SkeletonRenderer](#type-skeletonrenderer) | class | 骨骼动画组件：把共享 SkeletonData 实例化为每实体 SkeletalAnimationState + Skeleton， 由节点更新链推进时间/姿态；渲染由 SkeletalMe… |

### 模块 / 场景绑定 / 存档

| 类型 | 种类 | 摘要 |
|---|---|---|
| [SceneSkeletonBinder](#type-sceneskeletonbinder) | class | 按 SkeletonAsset 做场景骨骼绑定：遍历场景节点，把带 <code>SkeletonAsset</code> 的 SkeletonRenderer 经 IResourceMana… |
| [SkeletalEngineModule](#type-skeletalenginemodule) | class | 骨骼动画可选模块（<code>skeletal</code>，L2，依赖 <code>animation</code>）的运行时生命周期实现。 IResourceManager)：登记 <c… |
| [SkeletalModuleBootstrap](#type-skeletalmodulebootstrap) | class | 显式保证骨骼模块初始化器已运行。编辑器/全量宿主在资源管理器初始化之前调用， 可确保 assets.json 的 SkeletonData / SkeletonAtlas 别名在首次清单解析… |
| [SkeletalSaveRegistration](#type-skeletalsaveregistration) | class | Skeletal 模块的存档参与者清单（P3a-1）。 分层说明：Skeletal 属 L2，不反向引用 <code>StoneEngine.Save</code>；本入口只产出参与者实例，… |
| [SkeletonRendererSaveParticipant](#type-skeletonrenderersaveparticipant) | class | SkeletonRenderer 存档参与者（无状态单例；P3a-1）。 持久化策略：只保存运行时覆盖态，不保存资源内容： <code>SkeletonAsset</code> 资源名、<c… |

## API 明细

## 运行时核心（Skeleton / Bone / Slot / Attachment / Event）

<a id="type-attachment"></a>
### Attachment

<code>StoneEngine.Skeletal.Attachment</code> · class

附件运行时基类（P2-A：region / mesh 联合）。世界顶点由各子类按当前骨骼世界矩阵计算（skeleton 空间）。

~~~csharp
public abstract class Attachment
~~~

#### 属性

- <code>public Color Color { get; }</code> — 
- <code>public float Height { get; }</code> — 名义高度（region=未缩放尺寸；mesh=可选 height，缺省 0）。
- <code>public string Name { get; }</code> — 附件 key（skin 中该 slot 下的名字）。
- <code>public string Path { get; }</code> — 图集区域名（用于定位页/UV）。
- <code>public float Width { get; }</code> — 名义宽度（region=未缩放尺寸；mesh=可选 width，缺省 0）。

<a id="type-bone"></a>
### Bone

<code>StoneEngine.Skeletal.Bone</code> · class

骨骼运行时实例（每 Skeleton 一份）：局部姿态字段（弧度）+ 世界仿射矩阵。 局部矩阵 L = Scale·Shear·Rotate·Translate；5 种 inherit 由 BoneInheritance 合成。

~~~csharp
public sealed class Bone
~~~

#### 属性

- <code>public BoneData Data { get; }</code> — 
- <code>public int Index { get; }</code> — 
- <code>public InheritMode Inherit { get; set; }</code> — 当前 inherit 模式（P2-C1；初始=Data.Inherit，可被 inherit 时间轴覆盖；SetToSetupPose 复位）。
- <code>public Bone Parent { get; }</code> — 
- <code>public float Rotation { get; set; }</code> — 局部旋转（弧度）。
- <code>public float ScaleX { get; set; }</code> — 
- <code>public float ScaleY { get; set; }</code> — 
- <code>public float ShearX { get; set; }</code> — 局部斜切 X（弧度）。
- <code>public float ShearY { get; set; }</code> — 局部斜切 Y（弧度）。
- <code>public Affine2D World { get; }</code> — 世界仿射矩阵（行向量；由 Skeleton.UpdateWorldTransform 写入）。
- <code>public Affine2D WorldMatrix { get; }</code> — 同 World（渲染侧别名）。
- <code>public Vector2 WorldPosition { get; }</code> — 
- <code>public float WorldRotation { get; }</code> — 世界旋转 = X 轴方向角（带 shear 时 = r+shearX）。
- <code>public float WorldX { get; }</code> — 
- <code>public float WorldY { get; }</code> — 
- <code>public float X { get; set; }</code> — 局部平移 X（px）。
- <code>public float Y { get; set; }</code> — 局部平移 Y（px）。

#### 方法

- <code>public Affine2D GetLocalMatrix()</code> — 
- <code>public Vector2 LocalToWorld(Vector2 localPoint)</code> — 本地点 → 世界点（矩阵变换）。
- <code>public void SetToSetupPose()</code> — 
- <code>public string ToString()</code> — 
- <code>public bool TryWorldToLocal(Vector2 worldPoint, out Vector2 localPoint)</code> — 世界点 → 本地点（矩阵求逆；不可逆返回 false）。

<a id="type-boundingboxattachment"></a>
### BoundingBoxAttachment

<code>StoneEngine.Skeletal.BoundingBoxAttachment</code> · class

BoundingBox 附件运行时（P2-C1）：骨局部顶点（≥3）→ 世界（slot.Bone.World×局部）；不参与绘制（仅调试/命中）。 不支持 deform（P2-C1：deform 仅 mesh）。

~~~csharp
public sealed class BoundingBoxAttachment
~~~

#### 属性

- <code>public Color Color { get; }</code> — 
- <code>public BoundingBoxAttachmentData Data { get; }</code> — 
- <code>public string Name { get; }</code> — 
- <code>public string Path { get; }</code> — 
- <code>public int VertexCount { get; }</code> — 
- <code>public IReadOnlyList<Vector2> Vertices { get; }</code> — 

#### 方法

- <code>public void ComputeWorldVertices(Slot slot, Span<Vector2> destination)</code> — V 个世界顶点（skeleton 空间）；destination.Length 必须 ≥ VertexCount，否则抛 ArgumentException。
- <code>public string ToString()</code> — 
- <code>public Vector2[] WorldVertices(Slot slot)</code> — 返回 V 个世界顶点（skeleton 空间）的新数组；热路径请用 Span 重载。

<a id="type-clippingattachment"></a>
### ClippingAttachment

<code>StoneEngine.Skeletal.ClippingAttachment</code> · class

Clipping 附件运行时（P3a-2b）：骨局部简单多边形 → skeleton 空间世界顶点（不参与绘制；由 builder 生成单级 stencil 裁剪计划）。 顶点不要求 ≥3 在此校验（Reader 已校验）；顶点未乘 Flip/NodeWorld（与 MeshAttachment 一致，由渲染装配再乘 root）。

~~~csharp
public sealed class ClippingAttachment
~~~

#### 属性

- <code>public Color Color { get; }</code> — 
- <code>public ClippingAttachmentData Data { get; }</code> — 
- <code>public string EndSlot { get; }</code> — 结束 slot 名（排除）；null/空 = 裁到 draw order 末尾。
- <code>public string Name { get; }</code> — 
- <code>public string Path { get; }</code> — 
- <code>public int VertexCount { get; }</code> — 
- <code>public IReadOnlyList<Vector2> Vertices { get; }</code> — 

#### 方法

- <code>public void ComputeWorldVertices(Slot slot, Span<Vector2> destination)</code> — V 个 skeleton 空间世界顶点（slot.Bone.World × 骨局部）；destination.Length 必须 ≥ VertexCount，否则抛 ArgumentException。
- <code>public string ToString()</code> — 
- <code>public Vector2[] WorldVertices(Slot slot)</code> — 返回 V 个 skeleton 空间世界顶点的新数组（热路径请用 Span 重载）。

<a id="type-meshattachment"></a>
### MeshAttachment

<code>StoneEngine.Skeletal.MeshAttachment</code> · class

网格附件运行时实例（P2-A，不可变数据 + 每 Skeleton 一份 bone 引用）： unweighted：world = slot.Bone.World × (x,y)（槽骨局部）； weighted：world = Σ normalizedWeight × boneWorld_i × (x_i,y_i)（权重加载期已归一化和=1）。 世界顶点在 skeleton 空间（已含骨架世界/骨世界，不含节点世界/Flip），只读、可随时计算（不写回 bone/slot）。

~~~csharp
public sealed class MeshAttachment
~~~

#### 属性

- <code>public Color Color { get; }</code> — 
- <code>public MeshAttachmentData Data { get; }</code> — 
- <code>public float Height { get; }</code> — 
- <code>public IReadOnlyList<int> Hull { get; }</code> — hull 顶点索引（可选；空=未提供）。
- <code>public string Name { get; }</code> — 
- <code>public string Path { get; }</code> — 
- <code>public AtlasRegion Region { get; }</code> — path 对应图集区域（页由它决定）；未传 atlas 时为 null。
- <code>public IReadOnlyList<int> Triangles { get; }</code> — 3T 个顶点索引（0..V-1）。
- <code>public IReadOnlyList<Vector2> UVs { get; }</code> — V 个 UV 对（便于与 RegionAttachment.UVs 一致）。
- <code>public IReadOnlyList<float> Uvs { get; }</code> — 2V 个 float 的页归一化 UV（[0,1]，v 向下）——与 .skel uvs 原始顺序一致。
- <code>public int VertexCount { get; }</code> — 
- <code>public bool Weighted { get; }</code> — 是否加权蒙皮（顶点影响 1..8，权重和=1）。
- <code>public float Width { get; }</code> — 

#### 方法

- <code>public void ComputeWorldVertices(Slot slot, Span<Vector2> destination)</code> — 计算 V 个世界顶点到 destination（skeleton 空间）。destination.Length 必须 ≥ VertexCount，否则抛 ArgumentException。 只读当前 bone.World；不修改任何骨骼/插槽状态。要求调用前 Skeleton.UpdateWorldTransform 已刷新世界矩阵。
- <code>public string ToString()</code> — 
- <code>public Vector2[] WorldVertices(Slot slot)</code> — 返回 V 个世界顶点（skeleton 空间）的新数组；便于测试/调试；热路径请用 Span 重载。

<a id="type-pathattachment"></a>
### PathAttachment

<code>StoneEngine.Skeletal.PathAttachment</code> · class

Path 附件运行时（P2-C2）：控制点为 slot 骨局部坐标（世界 = slot.Bone.World×局部）；不参与绘制； 作为 Path 约束的目标（target slot 的当前附件）。提供控制点世界的 ComputeWorldVertices/WorldVertices。

~~~csharp
public sealed class PathAttachment
~~~

#### 属性

- <code>public bool Closed { get; }</code> — 
- <code>public Color Color { get; }</code> — 
- <code>public bool ConstantSpeed { get; }</code> — 
- <code>public int ControlPointCount { get; }</code> — 
- <code>public PathAttachmentData Data { get; }</code> — 
- <code>public string Name { get; }</code> — 
- <code>public string Path { get; }</code> — 
- <code>public int SegmentCount { get; }</code> — 
- <code>public IReadOnlyList<Vector2> Vertices { get; }</code> — 

#### 方法

- <code>public void ComputeWorldVertices(Slot slot, Span<Vector2> destination)</code> — 控制点世界坐标（skeleton 空间）；destination.Length 必须 ≥ ControlPointCount，否则 ArgumentException。
- <code>public string ToString()</code> — 
- <code>public Vector2[] WorldVertices(Slot slot)</code> — 返回控制点世界坐标新数组；热路径请用 Span 重载。

<a id="type-pointattachment"></a>
### PointAttachment

<code>StoneEngine.Skeletal.PointAttachment</code> · class

Point 附件运行时（P2-C1）：无顶点/不参与绘制；提供骨局部点 → 世界位置/世界角。 世界位置 = slot.Bone.World.TransformPoint(X,Y)；世界角 = slot.Bone.WorldRotation + Rotation（X 轴角 + 局部旋转）。

~~~csharp
public sealed class PointAttachment
~~~

#### 属性

- <code>public Color Color { get; }</code> — 
- <code>public PointAttachmentData Data { get; }</code> — 
- <code>public string Name { get; }</code> — 
- <code>public string Path { get; }</code> — 
- <code>public float Rotation { get; }</code> — 局部旋转（弧度）。
- <code>public float X { get; }</code> — 
- <code>public float Y { get; }</code> — 

#### 方法

- <code>public string ToString()</code> — 
- <code>public Vector2 ToWorld(Slot slot)</code> — 本地点 → 世界点（skeleton 空间；需 UpdateWorldTransform 已刷新）。
- <code>public float WorldRotation(Slot slot)</code> — 世界角（弧度）= 槽骨世界 X 轴角 + 本地点局部旋转。

<a id="type-regionattachment"></a>
### RegionAttachment

<code>StoneEngine.Skeletal.RegionAttachment</code> · class

区域附件运行时实例（不可变几何）：局部四角 + 图集 UV。 冻结几何：局部四角 (±w/2, ±h/2) → 缩放 (scaleX,scaleY) → 旋转 (rotation) → 加 (x,y) → 骨世界。 顺序固定为 TL, TR, BR, BL（Y 向下）。UV 原点左上，+u 右、+v 下。 P2-A：继承 Attachment；本类 API 与 P1 完全一致。

~~~csharp
public sealed class RegionAttachment
~~~

#### 属性

- <code>public Color Color { get; }</code> — 
- <code>public RegionAttachmentData Data { get; }</code> — 
- <code>public float Height { get; }</code> — 
- <code>public IReadOnlyList<Vector2> LocalVertices { get; }</code> — 4 个局部顶点：TL(-w/2,-h/2), TR(w/2,-h/2), BR(w/2,h/2), BL(-w/2,h/2)，已应用 scale/rotation/中心偏移（相对骨原点）。
- <code>public string Name { get; }</code> — 
- <code>public string Path { get; }</code> — 
- <code>public AtlasRegion Region { get; }</code> — 解析到的图集区域；未传 atlas 时为 null（UV 全 0）。
- <code>public float Rotation { get; }</code> — 绕四边形中心旋转（弧度）。
- <code>public float ScaleX { get; }</code> — 
- <code>public float ScaleY { get; }</code> — 
- <code>public IReadOnlyList<Vector2> UVs { get; }</code> — 4 个 UV（顺序同 LocalVertices）。
- <code>public float Width { get; }</code> — 
- <code>public float X { get; }</code> — 
- <code>public float Y { get; }</code> — 

#### 方法

- <code>public void ComputeWorldVertices(Bone bone, Span<Vector2> destination)</code> — 把 4 个局部顶点经 bone.World 变到世界空间（destination 长度 ≥ 4）。
- <code>public void CopyUVs(Span<Vector2> destination)</code> — 把 4 个 UV 拷到 destination（长度 ≥ 4）。

<a id="type-skeleton"></a>
### Skeleton

<code>StoneEngine.Skeletal.Skeleton</code> · class

骨架运行时实例（每实体一份）：Bone[] / Slot[] / 世界矩阵 / poseVersion / 活动皮肤。 数据来自共享不可变 SkeletonData；附件运行时（region/mesh）在构造时按**全部皮肤**预解析， 活动皮肤优先、default 兜底（P2-A）。skeleton.x/y 折进根骨世界矩阵平移。

~~~csharp
public sealed class Skeleton
~~~

#### 构造函数

- <code>public Skeleton(SkeletonData data, SkeletonAtlas atlas = null)</code> — 

#### 属性

- <code>public int ActiveDeformCount { get; }</code> — 当前 per-skeleton deform 条目数（(slotIndex,attachmentKey) 条目；SetToSetupPose 清 0）。
- <code>public SkinData ActiveSkin { get; }</code> — 当前活动皮肤（P2-A）；构造时为 default；未知皮肤不会改变它。
- <code>public string ActiveSkinName { get; }</code> — 当前活动皮肤名（无则空串）。
- <code>public SkeletonAtlas Atlas { get; }</code> — 
- <code>public IReadOnlyList<Bone> Bones { get; }</code> — 骨骼实例（按索引 = 拓扑序：父索引小于子索引）。
- <code>public IReadOnlyList<ConstraintInstance> Constraints { get; }</code> — 约束运行时实例（P2-B）；顺序 = (order 升序, 文件序) 求解序，与 SkeletonData.SortedConstraints 一致。
- <code>public SkeletonData Data { get; }</code> — 
- <code>public IReadOnlyList<Slot> DrawOrder { get; }</code> — 当前 draw order（P2-C1：Slot 实例序列，默认/setup=Slots 索引序；由 drawOrder 时间轴经 ApplyDrawOrderOffsets 更新；SetToSetupPose 复位）。
- <code>public double PhysicsAccumulator { get; }</code> — Physics 固定步累加器余量（秒，< h）。
- <code>public float PhysicsAccumulatorFraction { get; }</code> — 固定步累加器占比 alpha = accumulator / h（[0,1)；可作渲染插值 alpha）。
- <code>public int PhysicsDroppedStepCount { get; }</code> — 因单次 AdvancePhysics 超过 MaxStepsPerAdvance 而丢弃的子步数（防死亡螺旋；P3a-2）。
- <code>public float PhysicsInterpolationAlpha { get; set; }</code> — P4：渲染插值 alpha（0..1；默认 1=当前步）；仅 PhysicsInterpolationEnabled=true 时生效。
- <code>public bool PhysicsInterpolationEnabled { get; set; }</code> — P4：Physics 渲染插值开关（默认 false → 与 P3a-2 完全一致）。开启后 SolvePose 写 base+lerp(prev,cur,alpha)×mix。
- <code>public int PhysicsStepCount { get; }</code> — 累计执行的 Physics 固定子步数（h=1/120s；P3a-2）。
- <code>public int PoseVersion { get; }</code> — 姿态代次：每次 UpdateWorldTransform 成功后自增（P1 每帧一次；缓存失效用）。
- <code>public string SkinName { get; }</code> — 当前活动皮肤名（别名）。
- <code>public IReadOnlyList<Slot> Slots { get; }</code> — 插槽实例（永远按索引/setup 顺序；索引=Slot.Index）。

#### 方法

- <code>public void AdvancePhysics(double deltaSeconds)</code> — 推进 Physics 约束固定子步（P3a-2）：h=1/120s，单次最多 8 步，多余丢弃并计数； 先刷新世界矩阵（父骨惯性采样），再按固定步积分 u/ω；不写姿态（随后 UpdateWorldTransform 才应用 base+u）。 应在每帧 state.Apply 之后、UpdateWorldTransform 之前调用；dt≤0/NaN/∞ 不推进。
- <code>public void ApplyDrawOrderOffsets(IReadOnlyList<DrawOrderOffset> offsets)</code> — 应用 drawOrder 时间轴的一个 key：以 setup 顺序为基准，按 offsets 数组顺序逐项：找该 slot 当前下标 i → 移除 → 插入到 clamp(i + offset, 0, n−1)。offsets null/空 → 恢复 setup 顺序。未知 slot 忽略（加载期已校验）。
- <code>public void ClearDeformOffsets()</code> — 
- <code>public bool ComputeWorldVertices(int slotIndex, Span<Vector2> destination)</code> — 把指定插槽当前附件的世界顶点写入 destination（skeleton 空间）。 region 需 destination.Length ≥ 4；mesh 需 ≥ VertexCount（不足抛 ArgumentException）；无附件返回 false 且不写。
- <code>public Bone FindBone(string name)</code> — 
- <code>public Slot FindSlot(string name)</code> — 
- <code>public float[] GetDeformOffsets(int slotIndex, string attachmentKey)</code> — 当前 deform 偏移（长度 2V；无则 null）；返回副本，修改不影响骨架。key=(slotIndex, attachmentKey)。
- <code>public Affine2D GetSetupWorld(int boneIndex)</code> — 按 setup 数据计算的世界矩阵（无约束、无动画）；供 Transform world/relative 基准。只读。
- <code>public void ResetDrawOrder()</code> — 
- <code>public void ResetPhysicsState()</code> — 
- <code>public Attachment ResolveAttachment(string slotName, string attachmentName)</code> — 解析附件（活动皮肤优先，再 default 兜底）。不存在返回 null。 注意：P2-A 起返回类型为 Attachment（region 或 mesh）。
- <code>public void SetBonesToSetupPose()</code> — 
- <code>public bool SetSkin(string name)</code> — 切换活动皮肤（null/空 = default）。未知皮肤：DebugLog.Warn 并返回 false，活动皮肤保持原状。 成功后按各插槽**当前 AttachmentName** 用新皮肤重新解析（活动皮肤→default；找不到则 CurrentAttachment=null 但保留名字）。 不改变 Slot.Color、不改变 draw order。
- <code>public void SetSlotsToSetupPose()</code> — 
- <code>public void SetToSetupPose()</code> — 
- <code>public bool TryGetConstraint(string name, out ConstraintInstance constraint)</code> — 按名查约束实例；不存在返回 false。
- <code>public void UpdateWorldTransform()</code> — 

<a id="type-skeletonevent"></a>
### SkeletonEvent

<code>StoneEngine.Skeletal.SkeletonEvent</code> · struct

一条已触发事件（不可变值）：事件名=目标方法名，Time=事件关键帧时间（秒，≥0），值来自 EventData 默认参数。

~~~csharp
public struct SkeletonEvent
~~~

#### 构造函数

- <code>public SkeletonEvent(EventData data, double time)</code> — 

#### 属性

- <code>public object Argument { get; }</code> — 装箱参数值（None → null）。
- <code>public ScriptEventArgumentKind ArgumentKind { get; }</code> — 唯一非默认字段对应的参数种类（全默认 → None）。
- <code>public float FloatValue { get; }</code> — 
- <code>public int IntValue { get; }</code> — 
- <code>public string Name { get; }</code> — 
- <code>public string StringValue { get; }</code> — 
- <code>public double Time { get; }</code> — 事件关键帧的本地时间（秒，相对动画起点；≥0）。

#### 方法

- <code>public AnimationEvent ToAnimationEvent()</code> — 
- <code>public string ToString()</code> — 

<a id="type-skeletoneventdispatcher"></a>
### SkeletonEventDispatcher

<code>StoneEngine.Skeletal.SkeletonEventDispatcher</code> · class

骨骼事件反射派发器（25A §4.5 冻结契约；不改现有反射/不新增 payload 类型）： 事件名=目标 [EventCallback] 方法名（Ordinal）；按唯一非默认字段决定参数种类； 兼容 0 参 / int / float / string / Node / AnimationEvent 单参回调。 每事件每次重新解析（热重载安全，不缓存 MethodInfo/实例）；告警按事件名去重；反射派发有分配（事件帧不纳入 0 B/frame）。 用法（由 SkeletonRenderer 集成方在 Update 末尾调用）： <code>dispatcher.Drain(MountNode, state.Events);</code> 或逐条 <code>dispatcher.Dispatch(node, in evt)</code>。

~~~csharp
public sealed class SkeletonEventDispatcher
~~~

#### 构造函数

- <code>public SkeletonEventDispatcher()</code> — 

#### 方法

- <code>public void Dispatch(Node node, ref SkeletonEvent evt)</code> — 派发一条事件到 node 上的 [EventCallback] 方法。
- <code>public static void DispatchOnce(Node node, ref SkeletonEvent evt)</code> — 静态便捷入口（共享告警去重集；与实例方法等价）。
- <code>public int Drain(Node node, SkeletonEventQueue queue)</code> — 把队列内全部事件派发后清空队列；返回派发的事件条数（无论是否命中方法）。

<a id="type-skeletoneventqueue"></a>
### SkeletonEventQueue

<code>StoneEngine.Skeletal.SkeletonEventQueue</code> · class

事件队列（每 SkeletalAnimationState 一份）：Update 入队，由组件在 Update 末尾 drain。

~~~csharp
public sealed class SkeletonEventQueue
~~~

#### 构造函数

- <code>public SkeletonEventQueue()</code> — 

#### 属性

- <code>public int Count { get; }</code> — 
- <code>public IReadOnlyList<SkeletonEvent> Events { get; }</code> — 
- <code>public SkeletonEvent Item[int index] { get; }</code> — 

#### 方法

- <code>public void Clear()</code> — 
- <code>public SkeletonEvent[] ToArray()</code> — 

<a id="type-slot"></a>
### Slot

<code>StoneEngine.Skeletal.Slot</code> · class

插槽运行时实例：当前附件（region/mesh）、RGBA tint、所属骨。P1 仅 normal 混合。

~~~csharp
public sealed class Slot
~~~

#### 属性

- <code>public RegionAttachment Attachment { get; }</code> — P1 兼容视图：当前附件若是 RegionAttachment 则返回它；当前为 mesh 或空时返回 null。 P2-A 起判断当前附件请用 CurrentAttachment（或 Mesh）。
- <code>public string AttachmentName { get; }</code> — 当前附件名（由 SetAttachment / 动画附件时间轴设置；null=无附件）。与 setup 的 AttachmentName 区分。
- <code>public SkeletalBlendMode Blend { get; }</code> — 
- <code>public Bone Bone { get; }</code> — 
- <code>public BoundingBoxAttachment BoundingBox { get; }</code> — 当前附件为 BoundingBoxAttachment 时的快捷视图；否则 null（P2-C1）。
- <code>public ClippingAttachment Clipping { get; }</code> — 当前附件为 ClippingAttachment 时的快捷视图；否则 null（P3a-2b）。
- <code>public Color Color { get; set; }</code> — 当前 RGBA tint（0..255；默认来自 SlotData.Color；SetSkin 不改变它）。
- <code>public Attachment CurrentAttachment { get; }</code> — 当前附件（region / mesh / null）。
- <code>public Color DarkColor { get; set; }</code> — 当前双色染色暗色（P3a；默认来自 SlotData.DarkColor，白色=关闭双色；SetSkin 不改变它）。
- <code>public SlotData Data { get; }</code> — 
- <code>public int Index { get; }</code> — 
- <code>public MeshAttachment Mesh { get; }</code> — 当前附件为 MeshAttachment 时的快捷视图；否则 null。
- <code>public string Name { get; }</code> — 
- <code>public Skeleton Owner { get; }</code> — 所属 Skeleton（deform 查询/内部用）。
- <code>public PathAttachment Path { get; }</code> — 当前附件为 PathAttachment 时的快捷视图；否则 null（P2-C2）。
- <code>public PointAttachment Point { get; }</code> — 当前附件为 PointAttachment 时的快捷视图；否则 null（P2-C1）。

#### 方法

- <code>public void SetAttachment(string attachmentName)</code> — 设置当前附件（按 活动皮肤 → default 查找 region/mesh）。记录 AttachmentName； 找不到则 CurrentAttachment=null 但保留名字（切回含该附件的皮肤后可恢复）；null/空 = 清空并置名 null。
- <code>public void SetToSetupPose()</code> — 
- <code>public string ToString()</code> — 

## 动画状态机（多轨）

<a id="type-mixblend"></a>
### MixBlend

<code>StoneEngine.Skeletal.MixBlend</code> · enum

混合模式（P2-C2）：Setup=从 setup 混入；First=直接写目标（忽略 alpha）；Replace=lerp(current,target,alpha)； Add=current + setup 相对增量 × alpha。<code>Multiply</code> 留 P3（未定义；非法/未知值按 Replace 处理）。

~~~csharp
public enum MixBlend
~~~

| 枚举值 | 值 | 说明 |
|---|---|---|
| Setup | 0 |  |
| First | 1 |  |
| Replace | 2 |  |
| Add | 3 |  |

<a id="type-skeletalanimationstate"></a>
### SkeletalAnimationState

<code>StoneEngine.Skeletal.SkeletalAnimationState</code> · class

多轨骨骼动画状态机（P2-C2）：track 0 为 base，track 1..15 为叠加/覆盖轨；支持 Alpha/MixBlend、 交叉淡化（SetAnimation mixDuration）、队列（AddAnimation）、空动画退场、四阈值与事件筛选。 语义冻结见 docs/CodeWiki/27-skeletal-multitrack-state.md（与 Spine 4.x 的差异见该文 §10）。 旧 P1 单轨 API（SetAnimation(name,loop)、AddAnimation(name,delay,loop)、AddEmptyAnimation(delay)、 ClearTrack()、Seek(double)、Current/Next/CurrentAnimationName）保持源码与默认行为兼容（track 0）。

~~~csharp
public sealed class SkeletalAnimationState
~~~

#### 构造函数

- <code>public SkeletalAnimationState(SkeletonData data)</code> — 

#### 字段

- <code>public const int MaxTracks</code> — 合法轨道索引上界：0..MaxTracks-1（固定 16 槽；稀疏合法）。

#### 属性

- <code>public SkeletonTrackEntry Current { get; }</code> — 轨道 0 的当前条目（P1 兼容；= GetCurrent(0)）。
- <code>public string CurrentAnimationName { get; }</code> — 轨道 0 当前动画名（P1 兼容）。
- <code>public SkeletonEventQueue Events { get; }</code> — 已触发事件队列；由组件在 Update 末尾 drain 后 Clear。
- <code>public SkeletonTrackEntry Next { get; }</code> — 轨道 0 的队首待播条目（P1 兼容；= GetNext(0)）。
- <code>public float TimeScale { get; set; }</code> — 状态级播放速率（默认 1；对全部轨生效；≤0/NaN/∞ 冻结）。

#### 方法

- <code>public SkeletonTrackEntry AddAnimation(string name, float delay = 0, bool loop = true, float mixDuration = 0)</code> — 轨道 0：在队尾追加动画（delay 秒后开始；mixDuration>0 时在开始处交叉淡化）；当前无 current/已结束时立即成为 current。
- <code>public SkeletonTrackEntry AddAnimation(int trackIndex, string name, float delay = 0, bool loop = true, float mixDuration = 0)</code> — 在指定轨队尾追加动画。未知动画抛 KeyNotFoundException；delay/mixDuration 负数/NaN/∞ 归零。
- <code>public SkeletonTrackEntry AddEmptyAnimation(float delay = 0)</code> — 轨道 0：追加空条目（P1 兼容；mixDuration=0）。
- <code>public SkeletonTrackEntry AddEmptyAnimation(int trackIndex, float delay = 0, float mixDuration = 0)</code> — 在指定轨队尾追加空条目（delay 后开始；mixDuration>0 → 作为退场目标淡出到 P0；之后可接下一队列条目）。
- <code>public void Apply(Skeleton skeleton)</code> — 把全部轨的姿态写入 skeleton：先 SetToSetupPose 一次（track0 的 P0=setup），再按 trackIndex 升序逐轨应用。 每轨按 current.Blend 组合；链上混合权重用 EffectiveAlpha。不发事件、不推进时间；开头刷新 EffectiveAlpha。
- <code>public void ClearTrack()</code> — 
- <code>public void ClearTrack(int trackIndex)</code> — 清空指定轨的 Current/Next 与 MixingFrom 链，并清空全局 Events（不触碰其他轨）。非法 trackIndex 抛 ArgumentOutOfRangeException。
- <code>public void ClearTracks()</code> — 
- <code>public SkeletonTrackEntry GetCurrent(int trackIndex)</code> — 取指定轨当前条目；trackIndex 非法（<0 或 ≥MaxTracks）返回 null。
- <code>public SkeletonTrackEntry GetNext(int trackIndex)</code> — 取指定轨队首待播条目；无队列或 trackIndex 非法返回 null。
- <code>public SkeletonTrackEntry Play(string name, bool loop = true, float mixDuration = 0)</code> — SetAnimation 的别名（P1）。
- <code>public SkeletonTrackEntry Play(int trackIndex, string name, bool loop = true, float mixDuration = 0)</code> — Play 的别名（多轨）。
- <code>public void Seek(double time)</code> — 不触发事件地定位轨道 0 的当前条目时间（秒）。
- <code>public void Seek(int trackIndex, double time)</code> — 不触发事件地定位指定轨的 current 时间（秒）。once 夹到 [0,duration]；loop 允许任意 ≥0（取模采样）。 强制结束 current 的入场混合（MixTime=MixDuration; MixingFrom=null）；清空 Events；不动 Next 队列。 非法 trackIndex 抛 ArgumentOutOfRangeException；current 为空或 time 为 NaN/∞ → no-op。
- <code>public SkeletonTrackEntry SetAnimation(string name, bool loop = true, float mixDuration = 0)</code> — 轨道 0：立即切换当前动画（清空该轨队列与全局 Events）。mixDuration>0 且已有 current 时交叉淡化入场。
- <code>public SkeletonTrackEntry SetAnimation(int trackIndex, string name, bool loop = true, float mixDuration = 0)</code> — 立即切换指定轨的当前动画（清空该轨队列与全局 Events）；返回新 current 条目。未知动画抛 KeyNotFoundException。
- <code>public SkeletonTrackEntry SetEmptyAnimation(int trackIndex, float mixDuration = 0)</code> — 立即把该轨置为空条目（清空该轨队列与全局 Events）。mixDuration>0 时从旧 current 交叉淡出到 P0（track0 → setup）。
- <code>public void Update(double dt)</code> — 推进全部轨的时间（按 track 升序独立推进；state.TimeScale 统一乘 dt；entry.TimeScale 再乘）并收集事件到 Events。 dt≤0/NaN/∞ 或 state.TimeScale≤0/NaN/∞ → no-op。事件阈值用本帧推进后的 EffectiveAlpha 比较（§4.1）。

<a id="type-skeletontrackentry"></a>
### SkeletonTrackEntry

<code>StoneEngine.Skeletal.SkeletonTrackEntry</code> · class

单条轨道条目（P1 单轨；P2-C2 启用混合字段：Alpha/MixDuration/MixTime/Blend/MixingFrom/四阈值/EffectiveAlpha）。 TrackTime 为自条目开始起的绝对秒数（double），Apply 时按 loop/once 折算到 [0,duration]。 语义冻结见 docs/CodeWiki/27-skeletal-multitrack-state.md。

~~~csharp
public sealed class SkeletonTrackEntry
~~~

#### 属性

- <code>public float Alpha { get; set; }</code> — 目标 alpha（默认 1）。使用时 clamp 到 [0,1]（非有限值按 0）；实际贡献 = EffectiveAlpha。
- <code>public float AlphaAttachmentThreshold { get; set; }</code> — Alpha 附件阈值（默认 0）：v1 无独立 alpha 附件类型，与 AttachmentThreshold 联合取大，共同门控 AttachmentTimeline。
- <code>public AnimationData Animation { get; }</code> — 动画数据；AddEmptyAnimation / SetEmptyAnimation 产生的空条目为 null。
- <code>public string AnimationName { get; }</code> — 
- <code>public float AttachmentThreshold { get; set; }</code> — 附件阈值（默认 0）：AttachmentTimeline 仅当 EffectiveAlpha > max(AttachmentThreshold, AlphaAttachmentThreshold) 时应用。
- <code>public MixBlend Blend { get; set; }</code> — 混合模式（默认 Replace）；整轨以 current 条目的 Blend 为准（mixingFrom 的 Blend 不参与）。
- <code>public float Delay { get; set; }</code> — 本条目成为 current 后、开始推进前要等待的秒数（AddAnimation 的 delay）。
- <code>public float DrawOrderThreshold { get; set; }</code> — DrawOrder 阈值（默认 0）：DrawOrderTimeline 仅当 EffectiveAlpha > DrawOrderThreshold 时应用。
- <code>public double Duration { get; }</code> — 动画时长（秒）；空条目为 0。
- <code>public float EffectiveAlpha { get; }</code> — 最近一次 Update/Apply 计算出的有效 alpha = clamp(Alpha) × 混合权重 w（无 MixingFrom 时 w=1）。
- <code>public float EventThreshold { get; set; }</code> — 事件阈值（默认 0）：本条目事件仅当 EffectiveAlpha >= EventThreshold 时入队（相等发）。
- <code>public bool IsComplete { get; }</code> — Once 播完（或空条目等待结束）后为 true。
- <code>public bool IsEmpty { get; }</code> — AddEmptyAnimation / SetEmptyAnimation 占位条目（Animation == null）。
- <code>public bool IsMixing { get; }</code> — 当前是否处于入场混合中（有 MixedingFrom 且 MixTime < MixDuration）。
- <code>public double LastEventTime { get; }</code> — 已用于事件区间的上界绝对时间（首帧 -1 哨兵，使 t=0 事件也触发）；Seek 后重置为 seek 时间。
- <code>public double LocalTime { get; }</code> — 当前采样时间（秒，[0,duration]）：loop 取模，once 夹到 duration。
- <code>public bool Loop { get; set; }</code> — 
- <code>public float MixDuration { get; set; }</code> — 入场/退场混合时长（秒，默认 0；≤0/NaN/∞ 归一化为 0）。
- <code>public float MixTime { get; set; }</code> — 自本次混合开始已推进的时长（秒）；Update 推进并封顶 MixDuration。公开可写（测试可设）。
- <code>public SkeletonTrackEntry MixingFrom { get; }</code> — 混合来源（旧 current）；仅 state 维护。链：current → MixingFrom → … → null（深度上限 32）。
- <code>public float TimeScale { get; set; }</code> — 单条目播放速率倍率（默认 1；≤0/NaN/∞ 冻结本条目的时间与 MixTime）。
- <code>public int TrackIndex { get; }</code> — 
- <code>public double TrackTime { get; }</code> — 自条目开始起的绝对时间（秒，double 累计；循环时不回绕；Apply 时取模）。

#### 方法

- <code>public string ToString()</code> — 

## 数据模型 / 时间轴 / 约束数据

<a id="type-animationdata"></a>
### AnimationData

<code>StoneEngine.Skeletal.AnimationData</code> · class

一个动画（不可变）：时长 + 全部时间轴 + 事件时间轴 + 关键帧计数。

~~~csharp
public sealed class AnimationData
~~~

#### 属性

- <code>public int AttachmentTimelineCount { get; }</code> — 
- <code>public int BoneTimelineCount { get; }</code> — 
- <code>public int ConstraintTimelineCount { get; }</code> — P3a-2b：约束 mix 时间轴条数（每约束每通道 1 条）。
- <code>public int DeformTimelineCount { get; }</code> — P2-C1：deform 时间轴条数（每个 (slot,attachment) 一条）。
- <code>public int DrawOrderTimelineCount { get; }</code> — P2-C1：drawOrder 时间轴条数（0/1）。
- <code>public double Duration { get; }</code> — 时长（秒）= 该动画全部关键帧（骨骼/插槽/事件）time 的最大值；无关键帧为 0。
- <code>public EventTimeline EventTimeline { get; }</code> — 
- <code>public int InheritTimelineCount { get; }</code> — P2-C1：bone inherit 时间轴条数。
- <code>public int KeyframeCount { get; }</code> — 关键帧总数（translate 的 X/Y 两个分量按 1 个关键帧计；与 25A README 的 keyframe 计数一致）。
- <code>public string Name { get; }</code> — 
- <code>public int SlotColorTimelineCount { get; }</code> — P2-C1：槽颜色时间轴条数（rgba/rgb/alpha 各算 1 条）。
- <code>public IReadOnlyList<SkeletonTimeline> Timelines { get; }</code> — 

#### 方法

- <code>public void CollectEvents(double lastAbsolute, double newAbsolute, bool loop, SkeletonEventQueue events)</code> — 把 (lastAbsolute, newAbsolute] 内的事件按时间顺序追加到队列。
- <code>public string ToString()</code> — 

<a id="type-attachmentdata"></a>
### AttachmentData

<code>StoneEngine.Skeletal.AttachmentData</code> · class

附件数据联合基类（P2-A：region / mesh）。Key = skin 中附件 key；Path = 图集区域名。

~~~csharp
public abstract class AttachmentData
~~~

#### 属性

- <code>public Color Color { get; }</code> — 
- <code>public string Key { get; }</code> — 
- <code>public string Path { get; }</code> — 

#### 方法

- <code>public string ToString()</code> — 

<a id="type-attachmenttimeline"></a>
### AttachmentTimeline

<code>StoneEngine.Skeletal.AttachmentTimeline</code> · class

插槽附件时间轴（离散）：t<首帧 → setup 附件；否则取最后一个 time≤t 的 name（null=清空）。

~~~csharp
public sealed class AttachmentTimeline
~~~

#### 属性

- <code>public int KeyframeCount { get; }</code> — 
- <code>public IReadOnlyList<string> Names { get; }</code> — 关键帧附件名（null = 清空附件）。
- <code>public int SlotIndex { get; }</code> — 
- <code>public IReadOnlyList<double> Times { get; }</code> — 

#### 方法

- <code>public void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue events)</code> — 
- <code>public void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend)</code> — P2-C2 离散写入：无条件写 time 处目标（阈值门由 SkeletalAnimationState 判定）。
- <code>public string EvaluateName(double time, string setupName)</code> — time 处应生效的附件名：t<首帧 → setupName；否则最后一个 time≤t 的 name（null=清空）。

<a id="type-bonechannel"></a>
### BoneChannel

<code>StoneEngine.Skeletal.BoneChannel</code> · enum

骨骼局部通道（每条 P1 时间轴只驱动一个标量通道；translate 在读取期拆成 X/Y 两条）。

~~~csharp
public enum BoneChannel
~~~

| 枚举值 | 值 | 说明 |
|---|---|---|
| Rotate | 0 |  |
| TranslateX | 1 |  |
| TranslateY | 2 |  |
| ScaleX | 3 |  |
| ScaleY | 4 |  |
| ShearX | 5 |  |
| ShearY | 6 |  |

<a id="type-bonedata"></a>
### BoneData

<code>StoneEngine.Skeletal.BoneData</code> · class

骨骼 setup 数据（不可变，由 SkeletonJsonReader 构造，跨 Skeleton 实例共享）。

~~~csharp
public sealed class BoneData
~~~

#### 属性

- <code>public int Index { get; }</code> — 
- <code>public InheritMode Inherit { get; }</code> — 
- <code>public float Length { get; }</code> — 
- <code>public string Name { get; }</code> — 
- <code>public int ParentIndex { get; }</code> — 
- <code>public float Rotation { get; }</code> — 局部旋转（弧度；.skel 中的度已转换）。
- <code>public float ScaleX { get; }</code> — 
- <code>public float ScaleY { get; }</code> — 
- <code>public float ShearX { get; }</code> — 角剪切（弧度；.skel 中的度已转换）。
- <code>public float ShearY { get; }</code> — 
- <code>public float X { get; }</code> — 
- <code>public float Y { get; }</code> — 

#### 方法

- <code>public string ToString()</code> — 

<a id="type-bonetimeline"></a>
### BoneTimeline

<code>StoneEngine.Skeletal.BoneTimeline</code> · class

单通道骨骼时间轴。值域（25A 冻结）：rotate / translate / shear = setup 相对增量；scale = setup 倍率。 段内 progress：linear / stepped（保持左值）/ Bezier；value = v0 + (v1−v0)·progress。 角度在读取期已转弧度；此处 raw 即数据域值（增量 or 倍率）。

~~~csharp
public sealed class BoneTimeline
~~~

#### 属性

- <code>public int BoneIndex { get; }</code> — 
- <code>public BoneChannel Channel { get; }</code> — 
- <code>public int KeyframeCount { get; }</code> — 
- <code>public IReadOnlyList<double> Times { get; }</code> — 关键帧时间（秒）。
- <code>public IReadOnlyList<float> Values { get; }</code> — 关键帧值（rotate/shear 为弧度增量；translate 为 px 增量；scale 为倍率）。

#### 方法

- <code>public void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue events)</code> — 
- <code>public void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend)</code> — P2-C2 单条目 alpha/blend 写入：Replace=lerp(current,target,a)；Setup=lerp(setup,target,a)； Add=current+a·Δsetup（rotate/shear/translate 加 raw；scale 加 setup*(raw−1)）；First=直接写 target。 旋转走最短弧（a=1 时精确等于 target）。
- <code>public float EvaluateRaw(double time)</code> — 求 time 处原始值（不做 setup 叠加）。t≤首帧取首值；t≥末帧取末值。

<a id="type-boundingboxattachmentdata"></a>
### BoundingBoxAttachmentData

<code>StoneEngine.Skeletal.BoundingBoxAttachmentData</code> · class

BoundingBox 附件数据（P2-C1）：骨局部顶点（≥3）；无图集区域（Path 默认=key，仅存储）。

~~~csharp
public sealed class BoundingBoxAttachmentData
~~~

#### 属性

- <code>public int VertexCount { get; }</code> — 
- <code>public IReadOnlyList<Vector2> Vertices { get; }</code> — 

<a id="type-clippingattachmentdata"></a>
### ClippingAttachmentData

<code>StoneEngine.Skeletal.ClippingAttachmentData</code> · class

Clipping 附件数据（P3a-2b，单级 stencil 裁剪）：骨局部简单多边形 + 可选结束 slot（排除）。 无图集区域（path 只存储、不进 RequiredAtlasRegions）。

~~~csharp
public sealed class ClippingAttachmentData
~~~

#### 属性

- <code>public string EndSlot { get; }</code> — 结束 slot 名（该 slot 起不再裁剪；排除）；null/空 = 裁到本骨架 draw order 末尾。
- <code>public int VertexCount { get; }</code> — 
- <code>public IReadOnlyList<Vector2> Vertices { get; }</code> — 

<a id="type-constraintdata"></a>
### ConstraintData

<code>StoneEngine.Skeletal.ConstraintData</code> · class

约束数据基类（不可变）：Name 全局唯一；Order 为排序主键（升序，缺省 0）；DataIndex 为文件顺序（稳定 tie-break）。

~~~csharp
public abstract class ConstraintData
~~~

#### 属性

- <code>public int DataIndex { get; }</code> — 在 constraints[] 中的文件序（0-based；稳定 tie-break）。
- <code>public string Name { get; }</code> — 
- <code>public int Order { get; }</code> — 求解顺序主键（升序；同 order 按文件序）。
- <code>public ConstraintType Type { get; }</code> — 

#### 方法

- <code>public string ToString()</code> — 

<a id="type-constraintmixchannel"></a>
### ConstraintMixChannel

<code>StoneEngine.Skeletal.ConstraintMixChannel</code> · enum

约束 mix 通道（P3a-2b；2026-12-20 六 mix 扩展）：IK/Physics 用 Mix；Transform 用旧 4 mix + 官方独立 MixX/MixY/MixScaleX/MixScaleY；Path 用 RotateMix/TranslateMix。

~~~csharp
public enum ConstraintMixChannel
~~~

| 枚举值 | 值 | 说明 |
|---|---|---|
| Mix | 0 |  |
| RotateMix | 1 |  |
| TranslateMix | 2 |  |
| ScaleMix | 3 |  |
| ShearMix | 4 |  |

<a id="type-constraintmixtimeline"></a>
### ConstraintMixTimeline

<code>StoneEngine.Skeletal.ConstraintMixTimeline</code> · class

约束 mix 时间轴（P3a-2b；animations.<a>.constraints.<name>.<channel>）：标量 [0,1]，linear/stepped/Bezier。 写 ConstraintInstance 的 per-frame override（SetToSetupPose 清覆盖回默认 1；状态机 Apply 后生效）。 单条目 ApplyBlended 与多轨链 ApplyTrackChain 都按 alpha/blend 合成。

~~~csharp
public sealed class ConstraintMixTimeline
~~~

#### 属性

- <code>public ConstraintMixChannel Channel { get; }</code> — 
- <code>public int ConstraintIndex { get; }</code> — 约束在 constraints[] 的文件序（DataIndex；用于链式混合数组索引）。
- <code>public string ConstraintName { get; }</code> — 
- <code>public int KeyframeCount { get; }</code> — 
- <code>public IReadOnlyList<double> Times { get; }</code> — 
- <code>public IReadOnlyList<float> Values { get; }</code> — 

#### 方法

- <code>public void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue events)</code> — 
- <code>public void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend)</code> — 
- <code>public static float DataMix(ConstraintData data, ConstraintMixChannel channel)</code> — 约束数据声明的默认 mix（时间轴未覆盖时）；所有未支持的组合回退 1。
- <code>public float Evaluate(double time)</code> — 

<a id="type-constrainttype"></a>
### ConstraintType

<code>StoneEngine.Skeletal.ConstraintType</code> · enum

约束类型（P2-B：ik / transform；P2-C2：path；P3a-2：physics）。

~~~csharp
public enum ConstraintType
~~~

| 枚举值 | 值 | 说明 |
|---|---|---|
| Ik | 0 |  |
| Transform | 1 |  |
| Path | 2 |  |
| Physics | 3 |  |

<a id="type-curveevaluator"></a>
### CurveEvaluator

<code>StoneEngine.Skeletal.CurveEvaluator</code> · class

归一化曲线求值（v1 冻结）：给定段内线性 u∈[0,1]，返回 progress。 Bezier：求 s 使 Bx(s)=u（Bx(s)=3(1−s)²s·cx1+3(1−s)s²·cx2+s³），progress=By(s)。 实现：Newton（最多 8 次）+ 越界/残差超限时二分 32 次兜底；u=0/1 精确返回 0/1。

~~~csharp
public static class CurveEvaluator
~~~

#### 方法

- <code>public static float BezierProgress(float u, float cx1, float cy1, float cx2, float cy2)</code> — 求 Bezier 段的归一化 progress（u=0→0，u=1→1）。

<a id="type-curvekind"></a>
### CurveKind

<code>StoneEngine.Skeletal.CurveKind</code> · enum

关键帧段曲线类型（缺省 linear；"stepped"；Bezier [cx1,cy1,cx2,cy2]）。

~~~csharp
public enum CurveKind
~~~

| 枚举值 | 值 | 说明 |
|---|---|---|
| Linear | 0 |  |
| Stepped | 1 |  |
| Bezier | 2 |  |

<a id="type-deformtimeline"></a>
### DeformTimeline

<code>StoneEngine.Skeletal.DeformTimeline</code> · class

Deform 时间轴（P2-C1；mesh 顶点偏移，线性绑定空间）：每 key 的 value 为 2V 个偏移 [dx0,dy0,...]。 t<首帧 → 0 偏移（不写）；t≥末帧 → 末值；段内统一 progress 逐分量混合（linear/stepped/Bezier）。 写入 Skeleton 的 per-skeleton deform 缓冲（(slotIndex, attachmentKey)）：unweighted 顶点各加 (dx,dy)； weighted 每个影响都用该顶点 (dx,dy) 加到其骨局部坐标后再蒙皮；MeshAttachment.ComputeWorldVertices 自动读取。

~~~csharp
public sealed class DeformTimeline
~~~

#### 属性

- <code>public string AttachmentKey { get; }</code> — 
- <code>public int KeyframeCount { get; }</code> — 
- <code>public int SlotIndex { get; }</code> — 
- <code>public string SlotName { get; }</code> — 
- <code>public IReadOnlyList<double> Times { get; }</code> — 
- <code>public IReadOnlyList<float[]> Values { get; }</code> — 各 key 的原始偏移数组（长度 2V；请勿修改）。
- <code>public int VertexCount { get; }</code> — 

#### 方法

- <code>public void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue events)</code> — 
- <code>public void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend)</code> — P2-C2 单条目 alpha/blend 写入（对整个 2V 偏移数组逐分量）： Replace=P0+a·(T−P0)；Setup=a·T（setup 参考=全 0）；Add=P0+a·T（T 即 setup 相对偏移）；First=T。 结果全 0 → RemoveDeformOffsets，否则 SetDeformOffsets 覆盖该 (slot,attachmentKey) 的整个数组。t<首帧 T=全 0。
- <code>public float[] EvaluateOffsets(double time)</code> — 求 time 处偏移数组（长度 2V）；t<首帧全 0。

<a id="type-draworderoffset"></a>
### DrawOrderOffset

<code>StoneEngine.Skeletal.DrawOrderOffset</code> · struct

DrawOrder 的单个槽位偏移（offsets[k]）：SlotIndex + 相对其当前下标的有符号偏移（应用时 clamp）。

~~~csharp
public struct DrawOrderOffset
~~~

#### 构造函数

- <code>public DrawOrderOffset(int slotIndex, int offset)</code> — 

#### 属性

- <code>public int Offset { get; }</code> — 
- <code>public int SlotIndex { get; }</code> — 

#### 方法

- <code>public string ToString()</code> — 

<a id="type-drawordertimeline"></a>
### DrawOrderTimeline

<code>StoneEngine.Skeletal.DrawOrderTimeline</code> · class

DrawOrder 时间轴（P2-C1；离散、无 curve）。t<首帧 → setup 顺序；否则取最新 time≤t 的 key： offsets 省略/空 → 恢复 setup 顺序；否则 Skeleton.ApplyDrawOrderOffsets（以 setup 顺序为基准逐项 remove→insert clamp(idx+offset)）。

~~~csharp
public sealed class DrawOrderTimeline
~~~

#### 属性

- <code>public IReadOnlyList<DrawOrderOffset[]> KeyOffsets { get; }</code> — 每 key 的 offsets（null/空 = 恢复 setup 顺序）。
- <code>public int KeyframeCount { get; }</code> — 
- <code>public IReadOnlyList<double> Times { get; }</code> — 

#### 方法

- <code>public void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue events)</code> — 
- <code>public void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend)</code> — P2-C2 离散写入：无条件写 time 处目标 offsets（阈值门由 SkeletalAnimationState 判定；Blend/alpha 不参与）。
- <code>public IReadOnlyList<DrawOrderOffset> EvaluateOffsets(double time)</code> — time 处生效的 offsets：null = setup 顺序。

<a id="type-eventdata"></a>
### EventData

<code>StoneEngine.Skeletal.EventData</code> · class

事件定义（默认参数，来自 .skel 的 events 对象）。事件名 = 目标 [EventCallback] 方法名（Ordinal）。

~~~csharp
public sealed class EventData
~~~

#### 属性

- <code>public object Argument { get; }</code> — 唯一非默认字段的装箱值（None → null）。
- <code>public ScriptEventArgumentKind ArgumentKind { get; }</code> — 唯一非默认字段对应的参数种类（三者全默认 → None）。
- <code>public float FloatValue { get; }</code> — 
- <code>public int IntValue { get; }</code> — 
- <code>public string Name { get; }</code> — 
- <code>public string StringValue { get; }</code> — 

#### 方法

- <code>public string ToString()</code> — 

<a id="type-eventtimeline"></a>
### EventTimeline

<code>StoneEngine.Skeletal.EventTimeline</code> · class

事件时间轴。事件不在 Apply 中触发：由 SkeletalAnimationState.Update 用绝对时间区间 (lastAbsolute, newAbsolute] 调 SkeletonEventQueue) 入队（首帧 last=-1，t=0 也触发；t=end 触发；跨循环逐圈补发）。

~~~csharp
public sealed class EventTimeline
~~~

#### 属性

- <code>public int KeyframeCount { get; }</code> — 
- <code>public IReadOnlyList<string> Names { get; }</code> — 
- <code>public IReadOnlyList<double> Times { get; }</code> — 

#### 方法

- <code>public void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue events)</code> — 
- <code>public void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend)</code> — 事件时间轴不写姿态（alpha/blend 无作用）。
- <code>public void CollectEvents(double lastAbsolute, double newAbsolute, double duration, bool loop, SkeletonEventQueue events)</code> — 

<a id="type-ikconstraintdata"></a>
### IkConstraintData

<code>StoneEngine.Skeletal.IkConstraintData</code> · class

IK 约束数据（P2-B）。bones 1..2；2 骨时 bones[1] 必须是 bones[0] 的直接子骨。 全部为自研语义（见 ConstraintSolver 顶部公式注释）：mix [0,1]；bendPositive 选肘侧； stretch/compress/uniform 缩放局部 ScaleX(/Y)；softness 衰减近伸直时的旋转修正量。

~~~csharp
public sealed class IkConstraintData
~~~

#### 属性

- <code>public bool BendPositive { get; }</code> — 
- <code>public IReadOnlyList<int> BoneIndices { get; }</code> — 
- <code>public IReadOnlyList<string> BoneNames { get; }</code> — 
- <code>public bool Compress { get; }</code> — 
- <code>public float Mix { get; }</code> — 
- <code>public float Softness { get; }</code> — 
- <code>public bool Stretch { get; }</code> — 
- <code>public int TargetBoneIndex { get; }</code> — 
- <code>public string TargetBoneName { get; }</code> — 
- <code>public bool Uniform { get; }</code> — 

<a id="type-inherittimeline"></a>
### InheritTimeline

<code>StoneEngine.Skeletal.InheritTimeline</code> · class

骨骼 inherit 时间轴（P2-C1；离散、无 curve）：t<首帧 → setup Data.Inherit；否则取最新 time≤t 的 InheritMode。 写 Bone.Inherit（运行时覆盖；SetToSetupPose 复位）。

~~~csharp
public sealed class InheritTimeline
~~~

#### 属性

- <code>public int BoneIndex { get; }</code> — 
- <code>public int KeyframeCount { get; }</code> — 
- <code>public IReadOnlyList<double> Times { get; }</code> — 
- <code>public IReadOnlyList<InheritMode> Values { get; }</code> — 

#### 方法

- <code>public void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue events)</code> — 
- <code>public void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend)</code> — P2-C2 离散写入：无条件写 time 处目标（阈值门由 SkeletalAnimationState 判定；Blend/alpha 不参与）。
- <code>public InheritMode Evaluate(double time, InheritMode setup)</code> — 

<a id="type-meshattachmentdata"></a>
### MeshAttachmentData

<code>StoneEngine.Skeletal.MeshAttachmentData</code> · class

网格附件数据（P2-A；不可变）。uvs 为 2V 页归一化（[0,1]，左上原点 v 向下）；triangles 为 3T 顶点索引； vertices 中 weighted=false → 每顶点 {x,y}（槽骨局部）；weighted=true → 每顶点 weights[1..8]（骨局部 + 归一化权重）。

~~~csharp
public sealed class MeshAttachmentData
~~~

#### 属性

- <code>public float Height { get; }</code> — 
- <code>public IReadOnlyList<int> Hull { get; }</code> — hull 顶点索引（可选；空 = 未提供）。
- <code>public IReadOnlyList<MeshInfluenceData[]> Influences { get; }</code> — 每顶点的影响数组（长度 V）：unweighted 时长度 1（BoneIndex=-1, Weight=1, X/Y=顶点）；weighted 时 1..8 且权重和=1。
- <code>public IReadOnlyList<int> Triangles { get; }</code> — 3T 个顶点索引（0..V-1）。
- <code>public IReadOnlyList<float> Uvs { get; }</code> — 2V 个 float：[u0,v0,u1,v1,...]（页归一化，v 向下）。
- <code>public int VertexCount { get; }</code> — 
- <code>public bool Weighted { get; }</code> — 
- <code>public float Width { get; }</code> — 可选名义尺寸（0 = 未提供）。

#### 方法

- <code>public Vector2 GetUv(int vertex)</code> — 第 vertex 个顶点的页归一化 UV。

<a id="type-meshinfluencedata"></a>
### MeshInfluenceData

<code>StoneEngine.Skeletal.MeshInfluenceData</code> · struct

加权蒙皮的一条影响（不可变）：骨索引 + 该骨局部坐标 + 归一化权重（权重和=1，加载期归一化）。

~~~csharp
public struct MeshInfluenceData
~~~

#### 构造函数

- <code>public MeshInfluenceData(int boneIndex, string boneName, float x, float y, float weight)</code> — 

#### 属性

- <code>public int BoneIndex { get; }</code> — 骨索引；-1 = 表示 unweighted 顶点的“槽骨”占位。
- <code>public string BoneName { get; }</code> — 
- <code>public float Weight { get; }</code> — 
- <code>public float X { get; }</code> — 该骨局部坐标（未加权时即顶点槽骨局部坐标）。
- <code>public float Y { get; }</code> — 

<a id="type-pathattachmentdata"></a>
### PathAttachmentData

<code>StoneEngine.Skeletal.PathAttachmentData</code> · class

Path 附件数据（P2-C2）：3N+1 个**骨局部**三次 Bezier 控制点（open: N≥1；closed: N≥2 且末点==首点）。 无图集区域（Path 默认=key，仅存储，不进 RequiredAtlasRegions）。

~~~csharp
public sealed class PathAttachmentData
~~~

#### 属性

- <code>public bool Closed { get; }</code> — 
- <code>public bool ConstantSpeed { get; }</code> — 
- <code>public int ControlPointCount { get; }</code> — 
- <code>public int SegmentCount { get; }</code> — 三次 Bezier 段数 N = (ControlPointCount−1)/3。
- <code>public IReadOnlyList<Vector2> Vertices { get; }</code> — 

<a id="type-pathconstraintdata"></a>
### PathConstraintData

<code>StoneEngine.Skeletal.PathConstraintData</code> · class

Path 约束数据（P2-C2）。bones 1..512（按序）；target 为目标 slot（其 setup/default 附件须为 PathAttachment）。 positionMode 默认 Percent；spacingMode 默认 Length；rotateMode 默认 Tangent； Rotation（弧度，世界角偏移）、Position、Spacing 默认 0；RotateMix/TranslateMix [0,1] 默认 1。

~~~csharp
public sealed class PathConstraintData
~~~

#### 属性

- <code>public IReadOnlyList<int> BoneIndices { get; }</code> — 
- <code>public IReadOnlyList<string> BoneNames { get; }</code> — 
- <code>public float Position { get; }</code> — 
- <code>public PathPositionMode PositionMode { get; }</code> — 
- <code>public float RotateMix { get; }</code> — 
- <code>public PathRotateMode RotateMode { get; }</code> — 
- <code>public float Rotation { get; }</code> — 世界角偏移（弧度，加性；.skel 中的度已转换）。
- <code>public float Spacing { get; }</code> — 
- <code>public PathSpacingMode SpacingMode { get; }</code> — 
- <code>public int TargetSlotIndex { get; }</code> — 
- <code>public string TargetSlotName { get; }</code> — 
- <code>public float TranslateMix { get; }</code> — 

<a id="type-pathpositionmode"></a>
### PathPositionMode

<code>StoneEngine.Skeletal.PathPositionMode</code> · enum

~~~csharp
public enum PathPositionMode
~~~

| 枚举值 | 值 | 说明 |
|---|---|---|
| Fixed | 0 |  |
| Percent | 1 |  |

<a id="type-pathrotatemode"></a>
### PathRotateMode

<code>StoneEngine.Skeletal.PathRotateMode</code> · enum

~~~csharp
public enum PathRotateMode
~~~

| 枚举值 | 值 | 说明 |
|---|---|---|
| Tangent | 0 |  |
| Chain | 1 |  |
| ChainScale | 2 |  |

<a id="type-pathspacingmode"></a>
### PathSpacingMode

<code>StoneEngine.Skeletal.PathSpacingMode</code> · enum

~~~csharp
public enum PathSpacingMode
~~~

| 枚举值 | 值 | 说明 |
|---|---|---|
| Length | 0 |  |
| Fixed | 1 |  |
| Percent | 2 |  |
| Proportional | 3 |  |

<a id="type-physicsconstraintdata"></a>
### PhysicsConstraintData

<code>StoneEngine.Skeletal.PhysicsConstraintData</code> · class

Physics 约束数据（P3a-2，自研，不宣称与 Spine 4.2 逐比特一致）。 单骨通道：x/y/rotate/scaleX/shearX 各自独立偏移弹簧；外部目标 = local(gravity + wind) 投影 + 父骨惯性项。 固定子步 h=1/120s；积分/钳制/重置见 PhysicsSolver 与 25A §17。

~~~csharp
public sealed class PhysicsConstraintData
~~~

#### 属性

- <code>public int BoneIndex { get; }</code> — 
- <code>public string BoneName { get; }</code> — 
- <code>public float Damping { get; }</code> — 阻尼 c。
- <code>public float GravityX { get; }</code> — 世界 space 外部目标偏移（与 wind 相加后投到父局部）。
- <code>public float GravityY { get; }</code> — 
- <code>public float Inertia { get; }</code> — 父骨世界加速度 → 局部反向目标偏移的倍率（除以 Mass）。
- <code>public float Limit { get; }</code> — 每个通道偏移绝对值上限（通道单位：px / 弧度 / scale 增量）。
- <code>public float Mass { get; }</code> — 惯性除数（≥1e-4）。
- <code>public float Mix { get; }</code> — 最终偏移并入骨局部的比例 [0,1]。
- <code>public bool Rotate { get; }</code> — 
- <code>public bool ScaleX { get; }</code> — 
- <code>public bool ShearX { get; }</code> — 
- <code>public float Strength { get; }</code> — 弹簧刚度 k（越大越快追目标）。
- <code>public float WindX { get; }</code> — 
- <code>public float WindY { get; }</code> — 
- <code>public bool X { get; }</code> — 
- <code>public bool Y { get; }</code> — 

<a id="type-pointattachmentdata"></a>
### PointAttachmentData

<code>StoneEngine.Skeletal.PointAttachmentData</code> · class

Point 附件数据（P2-C1）：骨局部锚点 (X,Y) 与局部旋转（弧度）；无图集区域（Path 默认=key，仅存储）。

~~~csharp
public sealed class PointAttachmentData
~~~

#### 属性

- <code>public float Rotation { get; }</code> — 局部旋转（弧度；.skel 中的度已转换）。
- <code>public float X { get; }</code> — 
- <code>public float Y { get; }</code> — 

<a id="type-regionattachmentdata"></a>
### RegionAttachmentData

<code>StoneEngine.Skeletal.RegionAttachmentData</code> · class

区域附件数据（P1；不可变）。x/y 为四边形中心相对骨原点的偏移，rotation 为弧度。

~~~csharp
public sealed class RegionAttachmentData
~~~

#### 属性

- <code>public float Height { get; }</code> — 
- <code>public float Rotation { get; }</code> — 
- <code>public float ScaleX { get; }</code> — 
- <code>public float ScaleY { get; }</code> — 
- <code>public float Width { get; }</code> — 
- <code>public float X { get; }</code> — 
- <code>public float Y { get; }</code> — 

<a id="type-skeletalblendmode"></a>
### SkeletalBlendMode

<code>StoneEngine.Skeletal.SkeletalBlendMode</code> · enum

插槽混合模式（数据枚举；P1 仅 normal，其余在读取期报 UNSUPPORTED_BLEND）。

~~~csharp
public enum SkeletalBlendMode
~~~

| 枚举值 | 值 | 说明 |
|---|---|---|
| Normal | 0 |  |
| Additive | 1 |  |
| Multiply | 2 |  |
| Screen | 3 |  |

<a id="type-skeletontimeline"></a>
### SkeletonTimeline

<code>StoneEngine.Skeletal.SkeletonTimeline</code> · class

时间轴基类（P1 单轨；Apply 以 alpha=1 直接写入 setup 相对姿态）。

~~~csharp
public abstract class SkeletonTimeline
~~~

#### 属性

- <code>public int KeyframeCount { get; }</code> — 本时间轴的关键帧数量。

#### 方法

- <code>public abstract void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue events)</code> — 把本时间轴在 time 处的值写入 Skeleton 局部姿态（调用前状态机已把姿态重置到 setup）。
- <code>public void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend)</code> — 按 alpha/blend 把本时间轴在 time 处的目标写入 Skeleton（P2-C2 单条目路径）。 公式见 docs/CodeWiki/27-skeletal-multitrack-state.md §5.1：Replace=lerp(current,target,a)；Setup=lerp(setup,target,a)； Add=current+a·setup相对增量；First=直接写目标（忽略 alpha）。离散时间轴由状态机先做阈值门控再调用（无条件写目标）。
- <code>public void CollectEvents(double lastAbsolute, double newAbsolute, double duration, bool loop, SkeletonEventQueue events)</code> — 事件时间轴在 (lastAbsolute, newAbsolute] 内追加事件（其余时间轴为空实现）。

<a id="type-skindata"></a>
### SkinData

<code>StoneEngine.Skeletal.SkinData</code> · class

皮肤（P2-A 多皮肤）：slotName → attachmentKey → AttachmentData（region 或 mesh）。

~~~csharp
public sealed class SkinData
~~~

#### 属性

- <code>public int AttachmentCount { get; }</code> — 本皮肤全部附件数（region + mesh）。
- <code>public IReadOnlyDictionary<string, IReadOnlyDictionary<string, AttachmentData>> Attachments { get; }</code> — 
- <code>public string Name { get; }</code> — 

#### 方法

- <code>public bool TryGetAttachment(string slotName, string attachmentKey, out RegionAttachmentData data)</code> — P1 兼容：仅查 region 附件（mesh 返回 false；请用 AttachmentData@)）。
- <code>public bool TryGetAttachmentData(string slotName, string attachmentKey, out AttachmentData data)</code> — 查任意附件（region / mesh）。

<a id="type-slotcolorkind"></a>
### SlotColorKind

<code>StoneEngine.Skeletal.SlotColorKind</code> · enum

槽颜色时间轴种类：P2-C1 light 为 rgba/rgb/alpha；P3a dark 为 rgb2（仅 RGB）/rgba2（绝对四通道）。

~~~csharp
public enum SlotColorKind
~~~

| 枚举值 | 值 | 说明 |
|---|---|---|
| Rgba | 0 |  |
| Rgb | 1 |  |
| Alpha | 2 |  |
| Rgb2 | 3 |  |
| Rgba2 | 4 |  |

<a id="type-slotcolortimeline"></a>
### SlotColorTimeline

<code>StoneEngine.Skeletal.SlotColorTimeline</code> · class

槽颜色时间轴（P2-C1；绝对色，非 setup 相对）：0..1 分量，段内组件线性/stepped/Bezier（同一 progress）。 t≤首帧取首值、t≥末帧取末值。写入 Slot.Color；字节 = floor(clamp(v,0,1)*255+0.5)。

~~~csharp
public sealed class SlotColorTimeline
~~~

#### 属性

- <code>public int ComponentCount { get; }</code> — 分量数：rgba/rgba2=4, rgb/rgb2=3, alpha=1。
- <code>public int KeyframeCount { get; }</code> — 
- <code>public SlotColorKind Kind { get; }</code> — 
- <code>public int SlotIndex { get; }</code> — 
- <code>public IReadOnlyList<double> Times { get; }</code> — 

#### 方法

- <code>public void Apply(Skeleton skeleton, double lastTime, double time, SkeletonEventQueue events)</code> — 
- <code>public void ApplyBlended(Skeleton skeleton, double time, float alpha, MixBlend blend)</code> — P2-C2 单条目 alpha/blend 写入（颜色在 0..1 float 空间混合，逐分量 clamp，最后统一字节四舍五入）： Replace=lerp(current,target,a)；Setup=lerp(setup,target,a)；Add=current+a*(target−setup)；First=直接写 target。 未覆盖分量保持当前值（RGB 保留 A；alpha 保留 RGB；rgba/rgba2 全写）。P3a：rgb2/rgba2 写 DarkColor，其余写 Color。
- <code>public float[] Evaluate(double time)</code> — 求 time 处分量值（长度=ComponentCount）：rgba → [r,g,b,a]；rgb → [r,g,b]；alpha → [a]。

<a id="type-slotdata"></a>
### SlotData

<code>StoneEngine.Skeletal.SlotData</code> · class

插槽 setup 数据（不可变）。

~~~csharp
public sealed class SlotData
~~~

#### 属性

- <code>public string AttachmentName { get; }</code> — setup 姿态附件名；null/空 = 无附件。
- <code>public SkeletalBlendMode Blend { get; }</code> — 
- <code>public int BoneIndex { get; }</code> — 
- <code>public string BoneName { get; }</code> — 
- <code>public Color Color { get; }</code> — 基础 RGBA tint（rrggbbaa 解析结果）。
- <code>public Color DarkColor { get; }</code> — 双色染色暗色（P3a；rrggbbaa 解析结果，默认白=关闭双色）。
- <code>public int Index { get; }</code> — 
- <code>public string Name { get; }</code> — 

#### 方法

- <code>public string ToString()</code> — 

<a id="type-transformconstraintdata"></a>
### TransformConstraintData

<code>StoneEngine.Skeletal.TransformConstraintData</code> · class

Transform 约束数据（P2-B；2026-12-20 六 mix）：source 骨 → bones[] 目标骨；旧 4 mix（rotate/translate/scale/shear）+ 官方独立 MixX/MixY/MixScaleX/MixScaleY； offsets 6 个（rotation/x/y/scaleX/scaleY/shearY，全部加性；rotation/shearY 弧度）；local/world 与 relative 语义见 ConstraintSolver。

~~~csharp
public sealed class TransformConstraintData
~~~

#### 属性

- <code>public IReadOnlyList<int> BoneIndices { get; }</code> — 
- <code>public IReadOnlyList<string> BoneNames { get; }</code> — 
- <code>public bool Local { get; }</code> — 
- <code>public bool Relative { get; }</code> — 
- <code>public float RotateMix { get; }</code> — 
- <code>public float Rotation { get; }</code> — rotation 偏移（弧度，加性）。
- <code>public float ScaleMix { get; }</code> — 
- <code>public float ScaleX { get; }</code> — scaleX 偏移（加性，源 scaleX + ScaleX）。
- <code>public float ScaleY { get; }</code> — 
- <code>public float ShearMix { get; }</code> — 
- <code>public float ShearY { get; }</code> — shearY 偏移（弧度，加性）。
- <code>public int SourceBoneIndex { get; }</code> — 
- <code>public string SourceBoneName { get; }</code> — 
- <code>public float TranslateMix { get; }</code> — 
- <code>public float X { get; }</code> — 
- <code>public float Y { get; }</code> — 

## 数学 / 继承 / 约束求解

<a id="type-affine2d"></a>
### Affine2D

<code>StoneEngine.Skeletal.Affine2D</code> · struct

2D 仿射矩阵（行向量约定：v' = v * M；对齐引擎 Vector2.Transform(v, Matrix)）。 布局：[[M11, M12], [M21, M22], [M31, M32]]——平移在第三行（注意与 MonoGame Matrix 的 M41/M42 不同名， 转 Matrix 时须映射 M31→M41、M32→M42）。 局部矩阵固定为 L = Scale(sx,sy) · Shear(shx,shy) · Rotate(r) · Translate(x,y)（行向量依次作用）。

~~~csharp
public struct Affine2D
~~~

#### 构造函数

- <code>public Affine2D(float m11, float m12, float m21, float m22, float m31, float m32)</code> — 

#### 字段

- <code>public float M11</code> — 
- <code>public float M12</code> — 
- <code>public float M21</code> — 
- <code>public float M22</code> — 
- <code>public float M31</code> — 
- <code>public float M32</code> — 

#### 属性

- <code>public float Determinant { get; }</code> — 线性部分行列式（负值 = 含反射）。
- <code>public static Affine2D Identity { get; }</code> — 单位矩阵。
- <code>public float RotationX { get; }</code> — X 轴方向角（弧度）= atan2(M12, M11)；带 shear 时等于 r + shearX，不是 r。
- <code>public Vector2 Translation { get; set; }</code> — 平移分量（第三行）。

#### 方法

- <code>public static Affine2D CreateRotation(float radians)</code> — 旋转矩阵（行向量：x 向 +Y 转；与 Matrix.CreateRotationZ 同号）。
- <code>public static Affine2D CreateScale(float sx, float sy)</code> — 缩放矩阵。
- <code>public static Affine2D CreateShear(float shearXRad, float shearYRad)</code> — 角度剪切矩阵：Sh = [[cos shx, sin shx], [−sin shy, cos shy]]。 与 S·R 组合后，X 基方向 = r + shx、长度 |sx|；Y 基方向 = r + 90° + shy、长度 |sy|（与 25A/25 §7.2 冻结语义一致）。
- <code>public static Affine2D CreateTranslation(float x, float y)</code> — 平移矩阵。
- <code>public void DecomposeCanonical(out float x, out float y, out float rotation, out float scaleX, out float scaleY, out float shearX, out float shearY)</code> — 规范化分解（canonical）：固定 shearX = 0；scaleX ≥ 0；反射折叠进 scaleY 的符号； shearY = atan2(−dot, det)。7 参数→6 矩阵元不唯一，故分解结果只是 canonical 等价类（测试按 矩阵→参数→矩阵）。 退化（|u| ≤ 1e-4）：scaleX=0，rotation 由 Y 基决定（atan2(M22,M21) − π/2），shearY=0。
- <code>public static float DeltaAngle(float a, float b)</code> — 两个角之间的最短有符号差（a - b 归一化到 (−π, π]）。
- <code>public static Affine2D FromLocal(float x, float y, float rotation, float scaleX, float scaleY, float shearX, float shearY)</code> — 由局部姿态构造 L = Scale · Shear(角度) · Rotate · Translate。 rotation/shear 为弧度；scale 可为 0/负。
- <code>public Affine2D Inverse()</code> — 
- <code>public static float NormalizeAngle(float radians)</code> — 把角度归一化到 (−π, π]。
- <code>public Matrix ToMatrix()</code> — 
- <code>public string ToString()</code> — 
- <code>public Vector2 TransformPoint(Vector2 p)</code> — 变换一个点（含平移）。
- <code>public Vector2 TransformPoint(float x, float y)</code> — 点变换（float 版）。
- <code>public Vector2 TransformVector(Vector2 v)</code> — 变换一个方向向量（不含平移）。
- <code>public bool TryInvert(out Affine2D inverse)</code> — 求逆；不可逆（|det| < 1e-12 或非有限）返回 false。
- <code>public static Affine2D op_Multiply(Affine2D a, Affine2D b)</code> — 行向量矩阵乘法：v*(A*B) = (v*A)*B。

<a id="type-boneinheritance"></a>
### BoneInheritance

<code>StoneEngine.Skeletal.BoneInheritance</code> · class

骨骼继承合成（5 模式精确公式，行向量/弧度；v1 无 skeleton.scaleX/Y，故恒为 1）。 所有模式的位置都先按父级完整线性矩阵变换：W_t = (x,y)·P_lin + P_t； 只有线性部分按模式不同。公式来源：公开 Spine 4.2 Bone.UpdateWorldTransform 语义（仅作对照，纯自研实现）。

~~~csharp
public static class BoneInheritance
~~~

#### 方法

- <code>public static Affine2D Compose(ref Affine2D local, ref Affine2D parent, InheritMode mode)</code> — 按继承模式合成子骨世界矩阵。local 为 L = S·Sh·R·T（其平移行即局部 (x,y)）。 注意：3 参重载因矩阵不保留局部 rotation 与 shearX 的分离，NoScale*/NoRotationOrReflection 的投影角取 atan2(local.M12, local.M11)（= r+shearX）；骨骼运行时请用 4 参重载传入真实局部 Rotation（与 Spine 语义一致）。
- <code>public static Affine2D Compose(ref Affine2D local, ref Affine2D parent, InheritMode mode, float localRotationRad)</code> — 按继承模式合成子骨世界矩阵；localRotationRad 为局部 rotation（弧度，不含 shearX）。

<a id="type-constraintinstance"></a>
### ConstraintInstance

<code>StoneEngine.Skeletal.ConstraintInstance</code> · class

约束运行时实例基类（P2-B）。Data 为共享不可变数据；实例持有解析好的 Bone 引用。

~~~csharp
public abstract class ConstraintInstance
~~~

#### 属性

- <code>public ConstraintData Data { get; }</code> — 
- <code>public int DataIndex { get; }</code> — 
- <code>public string Name { get; }</code> — 
- <code>public int Order { get; }</code> — 

#### 方法

- <code>public float GetEffectiveMix(ConstraintMixChannel channel)</code> — 该约束当前有效 mix（时间轴覆盖优先，否则 1=声明默认）。
- <code>public float? GetMixOverride(ConstraintMixChannel channel)</code> — 当前覆盖值；无覆盖返回 null（便于测试/调试）。
- <code>public abstract void Solve(Skeleton skeleton)</code> — 
- <code>public string ToString()</code> — 

<a id="type-constraintsolver"></a>
### ConstraintSolver

<code>StoneEngine.Skeletal.ConstraintSolver</code> · class

~~~csharp
public static class ConstraintSolver
~~~

#### 方法

- <code>public static void ReadWorldMetrics(ref Affine2D w, out float r, out float x, out float y, out float sx, out float sy, out float shy)</code> — 世界量：r=atan2(M12,M11)；x/y=M31/M32；sx=|X 基|；sy=|Y 基|；shy=angle(Y)−angle(X)−90°（归一化 (−π,π]）。
- <code>public static void SolveIk(Skeleton skeleton, IkConstraintInstance inst)</code> — 
- <code>public static void SolveTransform(Skeleton skeleton, TransformConstraintInstance inst)</code> — 

<a id="type-ikchainsolvemethod"></a>
### IkChainSolveMethod

<code>StoneEngine.Skeletal.IkChainSolveMethod</code> · enum

多骨 IK 链的求解算法（供 IkChainSolver 的通用入口使用）。

~~~csharp
public enum IkChainSolveMethod
~~~

| 枚举值 | 值 | 说明 |
|---|---|---|
| Fabrik | 0 | FABRIK：正向（末梢→根）与反向（根→末梢）交替迭代；默认 ≤ 8 次、误差 ≤ 1e-3。 |
| Ccd | 1 | CCD：从末梢关节向根逐个旋转；支持每步最大转角限制，适合需要“旋转受限/平滑”的场景。 |

<a id="type-ikchainsolveresult"></a>
### IkChainSolveResult

<code>StoneEngine.Skeletal.IkChainSolveResult</code> · struct

IkChainSolver 的求解结果（值类型，不持有任何引用）。 所有距离/坐标均为世界空间像素；Error 是**实际末梢到原始目标**的距离（不是到钳制后目标）。

~~~csharp
public struct IkChainSolveResult
~~~

#### 构造函数

- <code>public IkChainSolveResult(bool success, int iterations, float error, Vector2 tipPosition, bool targetReachable, int boneCount)</code> — 

#### 属性

- <code>public int BoneCount { get; }</code> — 链中骨骼数（= joints - 1）。
- <code>public float Error { get; }</code> — 求解后实际末梢（最后一根骨的 tip）到**原始目标**的世界距离（px）。
- <code>public int Iterations { get; }</code> — 实际执行的迭代/扫描轮数（初始误差已达标、或 FABRIK 的边界/不可达直解时为 0；不超过 maxIterations）。
- <code>public bool Success { get; }</code> — 是否达到容差：<code>Error <= tolerance</code>。目标不可达时为 false（仍会给出朝目标的最优姿态）。
- <code>public bool TargetReachable { get; }</code> — 原始目标是否在链的可达范围内（允许 tolerance 误差）。false 时 Success 必为 false。
- <code>public Vector2 TipPosition { get; }</code> — 求解后实际末梢的世界坐标。

#### 方法

- <code>public string ToString()</code> — 

<a id="type-ikchainsolver"></a>
### IkChainSolver

<code>StoneEngine.Skeletal.IkChainSolver</code> · class

多骨 IK 链求解器（脚本 / 程序化触手、尾巴、发辫等扩展；**不属于 .skel 标准约束**）。 设计约束（冻结）： 不读写任何 .skel/.skatlas 资产，不进入 <code>UpdateOrder</code> 约束链；只在**显式调用**时修改传入骨骼的局部 Rotation，并刷新世界矩阵。不修改局部平移/缩放/剪切，不增删骨骼，不改插槽/附件。输入 <code>chain</code> 必须按**根→末梢**顺序、且相邻元素严格是父子关系（<code>chain[i].Parent == chain[i-1]</code>）。 根关节（<code>chain[0]</code> 的骨原点）固定不动；末梢（end effector）= 最后一根骨的 tip，即其局部 <code>(Length, 0)</code> 的世界位置。每段连杆长度 = 初始姿态下相邻关节的世界距离（最后一段 = 最后一根骨原点到其 tip 的距离）；求解过程中视为刚体长度。 因此只旋转不改平移时，链的几何是自洽的。坐标/角度约定与 Affine2D 一致：世界空间像素、Y 向下（屏幕坐标）、角度为弧度； 局部 Rotation 增加 Δ 时世界朝向也增加 Δ（同一符号）。 精确性条件：链上骨骼（及其链外祖先）的世界线性部分应为相似变换（Normal 继承、无剪切、无**非均匀**缩放）。 存在剪切/非均匀缩放时仍执行求解（逐关节对齐会有 ≤ 数次修正），但段长在旋转后可能轻微变化，结果视为近似， 以返回的 Error 与 Success 为准。 与 UpdateWorldTransform 的关系：带 Skeleton 的重载会在开始时刷新一次世界矩阵、 结束时再次调用 UpdateWorldTransform（因此 PoseVersion 会自增，且链外依赖骨、 插槽/附件随之更新）；仅 <code>chain</code> 的重载只重算链上骨骼的世界矩阵（链外后代与槽需调用方自行刷新）。 目标位置按**世界坐标**传入（不是骨骼局部坐标）；Data 的 skeleton.x/y 偏移会被保留。 默认参数：FABRIK <code>maxIterations = 8</code>、<code>tolerance = 1e-3</code>；CCD <code>maxIterations = 64</code>、 <code>tolerance = 1e-3</code>、<code>maxStepRadians = 0.35</code>（每轮每关节最多转 0.35 rad；≤0 表示不限幅）。 目标到达或超过最大可达距离时：FABRIK 直接给出沿 root→target 伸直的最优解（<code>Iterations=0</code>；恰在可达边界时 <code>Success=true</code>，超出时 TargetReachable=false、Success=false、 Error = 原始距离 − 总链长）；CCD 不钳制目标，会自然朝目标伸直。目标近到链无法折叠 （短于最小可达距离）时同样返回 <code>Success=false</code> 与真实误差。**共线退化**：起始链与 root→target 近似共线 （含目标=根、目标在链的反向延长线上）时，FABRIK 会先施加约 1% 总长的确定性微小侧向扰动以脱离奇异位形；但目标 位于链的反方向（≈180° 大角度重构）时，默认 8 轮仍可能不收敛（<code>Success=false</code>，<code>Error</code> 为真实残差）—— 此时请增大 <code>maxIterations</code>（3 节等长链实测约需 23–25 轮），或改用 <code>SolveCcd</code>（默认 64 轮，约 23 轮收敛）。 线程/重入：会直接改传入的 Bone 与 Skeleton 状态，不是线程安全的；单次调用分配 O(chain.Count) 的 临时数组（不属于零分配热路径）。若需要在每帧动画状态机/约束求解中自动运行，请使用标准约束；本类仅作脚本/程序化显式调用。

~~~csharp
public static class IkChainSolver
~~~

#### 字段

- <code>public const int DefaultCcdMaxIterations</code> — CCD 默认最大迭代轮数。
- <code>public const float DefaultCcdMaxStepRadians</code> — CCD 默认每轮每关节最大转角（弧度）。
- <code>public const int DefaultFabrikMaxIterations</code> — FABRIK 默认最大迭代轮数（正向+反向各算一轮）。
- <code>public const float DefaultTolerance</code> — 默认收敛容差（世界像素）。

#### 方法

- <code>public static IkChainSolveResult Solve(IReadOnlyList<Bone> chain, Vector2 targetWorld, IkChainSolveMethod method = Fabrik, int maxIterations = -1, float tolerance = 0.001, float maxStepRadians = 0.35)</code> — 通用入口（不传 Skeleton）：只刷新链上骨骼的世界矩阵；skeleton.x/y 偏移从链根的当前世界平移保留。
- <code>public static IkChainSolveResult Solve(Skeleton skeleton, IReadOnlyList<Bone> chain, Vector2 targetWorld, IkChainSolveMethod method = Fabrik, int maxIterations = -1, float tolerance = 0.001, float maxStepRadians = 0.35)</code> — 通用入口：按 method 选择 FABRIK 或 CCD。 maxIterations < 0 时使用对应算法的默认值（FABRIK=8、CCD=64）。
- <code>public static IkChainSolveResult SolveCcd(IReadOnlyList<Bone> chain, Vector2 targetWorld, int maxIterations = 64, float tolerance = 0.001, float maxStepRadians = 0.35)</code> — CCD 求解（不带 Skeleton；只重算链上骨骼世界矩阵）。
- <code>public static IkChainSolveResult SolveCcd(Skeleton skeleton, IReadOnlyList<Bone> chain, Vector2 targetWorld, int maxIterations = 64, float tolerance = 0.001, float maxStepRadians = 0.35)</code> — CCD 求解（带 Skeleton；旋转受限备选）。每轮从末梢关节到根逐一朝目标旋转； maxStepRadians 限制每个关节单轮的最大转角（避免抖动/过冲；≤0 = 不限幅）。 默认 64 轮 / 1e-3 / 0.35 rad。
- <code>public static IkChainSolveResult SolveFabrik(IReadOnlyList<Bone> chain, Vector2 targetWorld, int maxIterations = 8, float tolerance = 0.001)</code> — FABRIK 求解（不带 Skeleton；只重算链上骨骼世界矩阵）。默认 ≤8 轮 / 1e-3。
- <code>public static IkChainSolveResult SolveFabrik(Skeleton skeleton, IReadOnlyList<Bone> chain, Vector2 targetWorld, int maxIterations = 8, float tolerance = 0.001)</code> — FABRIK 求解（带 Skeleton；求解后整骨世界矩阵刷新，PoseVersion 自增）。默认 ≤8 轮 / 1e-3。

<a id="type-ikconstraintinstance"></a>
### IkConstraintInstance

<code>StoneEngine.Skeletal.IkConstraintInstance</code> · class

IK 约束运行时实例。

~~~csharp
public sealed class IkConstraintInstance
~~~

#### 属性

- <code>public IReadOnlyList<Bone> Bones { get; }</code> — 受约束骨（1..2 根，按数据顺序；2 骨时 [0] 父、[1] 直接子骨）。
- <code>public IkConstraintData Data { get; }</code> — IK 数据（隐藏基类 Data 以便直接访问 IkConstraintData 字段）。
- <code>public Bone Target { get; }</code> — 目标骨（取其世界原点为目标点）。

#### 方法

- <code>public void Solve(Skeleton skeleton)</code> — 

<a id="type-inheritmode"></a>
### InheritMode

<code>StoneEngine.Skeletal.InheritMode</code> · enum

骨骼继承模式（与 25A v1 字符串枚举严格对应：normal / onlyTranslation / noRotationOrReflection / noScale / noScaleOrReflection）。

~~~csharp
public enum InheritMode
~~~

| 枚举值 | 值 | 说明 |
|---|---|---|
| Normal | 0 |  |
| OnlyTranslation | 1 |  |
| NoRotationOrReflection | 2 |  |
| NoScale | 3 |  |
| NoScaleOrReflection | 4 |  |

<a id="type-pathconstraintinstance"></a>
### PathConstraintInstance

<code>StoneEngine.Skeletal.PathConstraintInstance</code> · class

Path 约束运行时实例（P2-C2）：目标为目标 slot（当前 PathAttachment）。

~~~csharp
public sealed class PathConstraintInstance
~~~

#### 属性

- <code>public IReadOnlyList<Bone> Bones { get; }</code> — 
- <code>public PathConstraintData Data { get; }</code> — Path 数据（隐藏基类 Data）。
- <code>public Slot Target { get; }</code> — 

#### 方法

- <code>public void Solve(Skeleton skeleton)</code> — 

<a id="type-pathsolver"></a>
### PathSolver

<code>StoneEngine.Skeletal.PathSolver</code> · class

P2-C2 Path 约束求解（纯自研；世界=skeleton 空间；不依赖任何第三方运行时）。 路径模型：控制点世界 Cp[j]=targetSlot.Bone.World×PathAttachment 局部点；三次 Bezier 段 i=(Cp[3i],Cp[3i+1],Cp[3i+2],Cp[3i+3])，N 段。 每段以 K=16 等参数子区间作弦长表 acc[0..16]；segLen=acc[16]；cum[i]=Σ_{<i}segLen；L=cum[N]。 Sample(s)（弧长）：closed 把 s wrap 到 [0,L)，open clamp [0,L]；按 cum 选段 i，local=s−cum[i]，按 acc 线性插值定位 u=clamp((j+t)/16,0,1)； Point=B_i(u)；Tangent=normalize(B′_i(u))（|B′|<1e-6 用 normalize(P3−P0)，再退化取 (1,0)）。 constantSpeed 只影响 positionMode=percent 的起点映射 PctToArc(p)： true → closed p wrap [0,1)，open p clamp [0,1]；s=p*L。 false → 按 Bezier 参数：q=p*N（closed wrap [0,N)；open clamp p [0,1]，q=min(p*N,N)）；seg=min(floor(q),N−1)；u=q−seg； s=cum[seg]+Interp(acc[seg], u*16)。 各骨弧长 s_i=s0+Offset_i：positionMode=fixed → s0=Position（px）；percent → s0=PctToArc(Position)。 Offset：length → i*Spacing；percent → i*Spacing*L；fixed → i*(L/B)（忽略 Spacing）；proportional → Spacing*Σ_{k<i} len_k， len_k=bone_k.Data.Length×|bone_k.World X 轴|（约束开始时快照）。L<1e-6 → no-op；当前目标非 PathAttachment → no-op。 平移（translateMix；先做）：快照 cur_i=bone.World.Translation；newWorld=cur_i+(P_i−cur_i)*translateMix； local=parentWorld⁻¹·newWorld（根骨减 skeleton.x/y）；写 Bone.X/Y；全部写完全量重算世界。 旋转（rotateMix；后做，按 bones 顺序逐骨，每次写后全量重算世界）： tangent → angle(T_i)；chain/chainScale → i<B−1：angle(P_{i+1}−P_i)（|diff|<1e-5 用 tangent），i=B−1：angle(T_i)； 再加 Rotation（弧度）。转局部：v=parentLin⁻¹·unit(R)，desiredLocal=atan2(v)−bone.Data.ShearX； newRotation=currentRotation+normalize(desiredLocal−currentRotation)*rotateMix。 chainScale 且 i<B−1 且 rotateMix>0：d=|P_{i+1}−P_i|，curLen=Data.Length×|bone.World X 轴|， factor=d/curLen（curLen,d>1e-5 才做）→ bone.ScaleX *= 1+(factor−1)*rotateMix，重算世界后再写旋转。 假设 Normal/正缩放/可逆父（同 Transform 写回）；非 Normal/负缩放/非共形父为近似。mix==0 通道不写。

~~~csharp
public static class PathSolver
~~~

#### 字段

- <code>public const int SubdivisionsPerSegment</code> — 

#### 方法

- <code>public static float ComputeLength(PathAttachment path, Slot slot)</code> — 路径总弧长 L（控制点按 slot 当前世界变换；K=16 弦长表）。
- <code>public static void Sample(PathAttachment path, Slot slot, float distance, out Vector2 point, out Vector2 tangent)</code> — 弧长 s 处点与切线（一次构建几何）。
- <code>public static float SampleAngle(PathAttachment path, Slot slot, float distance)</code> — 弧长 s 处切线角（弧度，atan2(tangent.y,tangent.x)）。
- <code>public static Vector2 SamplePoint(PathAttachment path, Slot slot, float distance)</code> — 弧长 s 处世界点（closed wrap / open clamp）。
- <code>public static Vector2 SampleTangent(PathAttachment path, Slot slot, float distance)</code> — 弧长 s 处单位切线（closed wrap / open clamp）。
- <code>public static void Solve(Skeleton skeleton, PathConstraintInstance instance)</code> — 

<a id="type-physicschannel"></a>
### PhysicsChannel

<code>StoneEngine.Skeletal.PhysicsChannel</code> · enum

Physics 通道索引（与 PhysicsConstraintData 的 5 个 bool 对应）。

~~~csharp
public enum PhysicsChannel
~~~

| 枚举值 | 值 | 说明 |
|---|---|---|
| X | 0 |  |
| Y | 1 |  |
| Rotate | 2 |  |
| ScaleX | 3 |  |
| ShearX | 4 |  |

<a id="type-physicsconstraintinstance"></a>
### PhysicsConstraintInstance

<code>StoneEngine.Skeletal.PhysicsConstraintInstance</code> · class

Physics 约束运行时实例（P3a-2）：每骨架一份状态（u=通道偏移，ω=速度，父骨惯性采样，base 捕获）。 不共享；不参与 Save（瞬态）。

~~~csharp
public sealed class PhysicsConstraintInstance
~~~

#### 属性

- <code>public Bone Bone { get; }</code> — 
- <code>public PhysicsConstraintData Data { get; }</code> — 

#### 方法

- <code>public float GetOffset(PhysicsChannel channel)</code> — 当前通道偏移 u（通道单位；未启用通道恒 0）。
- <code>public float GetPreviousOffset(PhysicsChannel channel)</code> — 渲染插值用的前一固定步偏移（u_prev）；未推进/刚 reset 时=0。
- <code>public float GetVelocity(PhysicsChannel channel)</code> — 当前通道速度 ω（通道单位/秒）。
- <code>public void ResetState()</code> — 
- <code>public void Solve(Skeleton skeleton)</code> — 
- <code>public string ToString()</code> — 

<a id="type-physicssolver"></a>
### PhysicsSolver

<code>StoneEngine.Skeletal.PhysicsSolver</code> · class

Physics 约束求解（P3a-2，纯自研）： 1) AdvancePhysics(dt) 用固定子步 h=1/120（每调用最多 8 步，溢出丢弃并计数）； 2) 每子步对每个启用通道独立解阻尼弹簧：a=(target−u)·strength − ω·damping；ω+=a·h；u+=ω·h；clamp ±limit（越界速度清零）； 3) target = local(gravity+wind 的世界向量经父骨世界线性逆投影) + 父骨惯性项（父骨世界加速度 → 局部，取负 × inertia/mass）； X/Y 取局部 x/y；rotate/scaleX/shearX 取局部 x（自研约定；scaleX 为无量纲增量、rotate/shearX 为弧度）。 4) SolvePose 在 UpdateWorldTransform 约束排序中执行：捕获 base（本姿态首次）后写 base + u×mix； 所以 SetToSetupPose 后重捕获，重复 UpdateWorldTransform 幂等；AdvancePhysics 只改进度不应用。 与 Spine 4.2 物理不逐比特一致；见 25A §17。

~~~csharp
public static class PhysicsSolver
~~~

#### 字段

- <code>public static double FixedStep</code> — 
- <code>public const int MaxStepsPerAdvance</code> — 
- <code>public const float RotateDriveScale</code> — 局部 x 向驱动 → rotate 目标偏移比例（弧度 / 驱动单位）；自研约定。
- <code>public const float ScaleDriveScale</code> — 局部 x 向驱动 → scaleX 目标比例（scale 增量 / 驱动单位）。
- <code>public const float ShearDriveScale</code> — 局部 x 向驱动 → shearX 目标偏移比例（弧度 / 驱动单位）。
- <code>public const int SubstepsPerSecond</code> — 

#### 方法

- <code>public static void PrepareInertia(Skeleton skeleton, PhysicsConstraintInstance inst, double deltaSeconds)</code> — 在 AdvancePhysics 刷新世界后、子步循环前更新父骨惯性目标（每调用至多一次）。
- <code>public static void SolvePose(PhysicsConstraintInstance inst, Skeleton skeleton)</code> — 约束排序求解时把 base+u×mix 写回 Bone 局部字段（每个姿态代次首次捕获 base）。 P4 渲染插值：Skeleton.PhysicsInterpolationEnabled 时 u = lerp(PreviousOffsets, Offsets, alpha)（默认关闭→alpha=1→与 P3a-2 完全一致）。
- <code>public static void Step(Skeleton skeleton, PhysicsConstraintInstance inst, double h)</code> — 一个固定子步（h 秒）的积分；只更新实例状态，不写骨骼、不刷新 World。

<a id="type-transformconstraintinstance"></a>
### TransformConstraintInstance

<code>StoneEngine.Skeletal.TransformConstraintInstance</code> · class

Transform 约束运行时实例。

~~~csharp
public sealed class TransformConstraintInstance
~~~

#### 属性

- <code>public IReadOnlyList<Bone> Bones { get; }</code> — 
- <code>public TransformConstraintData Data { get; }</code> — Transform 数据（隐藏基类 Data）。
- <code>public Bone Source { get; }</code> — 

#### 方法

- <code>public void Solve(Skeleton skeleton)</code> — 

## 加载 / 图集 / .skelb

<a id="type-atlaspage"></a>
### AtlasPage

<code>StoneEngine.Skeletal.AtlasPage</code> · class

图集页（有序；页序=文件序）。Name = 纹理资源名（Content 相对去扩展名），不持有 Texture2D。

~~~csharp
public sealed class AtlasPage
~~~

#### 属性

- <code>public SkeletalFilter Filter { get; }</code> — 页级过滤：Inherit=页上省略 filter（引擎默认采样器）；Point=Nearest；Linear=Linear。
- <code>public int Height { get; }</code> — 
- <code>public int Index { get; }</code> — 
- <code>public string Name { get; }</code> — 
- <code>public IReadOnlyList<AtlasRegion> Regions { get; }</code> — 
- <code>public Point Size { get; }</code> — 
- <code>public int Width { get; }</code> — 

#### 方法

- <code>public string ToString()</code> — 

<a id="type-atlasregion"></a>
### AtlasRegion

<code>StoneEngine.Skeletal.AtlasRegion</code> · class

.skatlas 解析后的图集区域（不可变）。P1 仅未旋转/未裁剪（rotate=false、orig==size、offset=0,0、index=-1）， 字段保留供 P2 扩展。区域名跨页全局唯一。

~~~csharp
public sealed class AtlasRegion
~~~

#### 属性

- <code>public int Height { get; }</code> — 
- <code>public int Index { get; }</code> — 
- <code>public string Name { get; }</code> — 
- <code>public float OffsetX { get; }</code> — 
- <code>public float OffsetY { get; }</code> — 
- <code>public int OriginalHeight { get; }</code> — 
- <code>public int OriginalWidth { get; }</code> — 
- <code>public AtlasPage Page { get; }</code> — 所属页（多页渲染分段用）。
- <code>public int PageIndex { get; }</code> — 
- <code>public bool Rotate { get; }</code> — P1 恒为 false（rotate:true 在解析期报 UNSUPPORTED_ROTATE）。
- <code>public int Width { get; }</code> — 页内打包尺寸（px）。
- <code>public int X { get; }</code> — 页内左上角像素坐标。
- <code>public int Y { get; }</code> — 

#### 方法

- <code>public string ToString()</code> — 

<a id="type-skeletalbinarycodec"></a>
### SkeletalBinaryCodec

<code>StoneEngine.Skeletal.SkeletalBinaryCodec</code> · class

P4 <code>.skelb</code> 二进制容器 v1（自研；小端序）。**重要：v1 只是「STSK 头 + 长度 + CRC32 + 原样 UTF-8 Stone JSON payload」的封装**， payload 与源 <code>.skel</code> 文本逐字节相同（去 BOM），**不是紧凑二进制编码、不做压缩、无 string-table/扁平数组**； 目的是稳定的魔数/版本/完整性校验与加载器按魔数分流；真正紧凑编码留给后续 v2（见 25A §21 文档）。 布局（小端）：0..3 magic "STSK"；4..5 uint16 version=1；6..7 uint16 flags=0； 8..11 uint32 payloadLength；12..15 uint32 crc32（IEEE 802.3 / 反射多项式 0xEDB88320，仅对 payload 计算，初值 0xFFFFFFFF、末异或 0xFFFFFFFF）； 16.. payload UTF-8 JSON（无 BOM）。 错误（SkeletonLoadException；file=传入 file 或 <memory>）：TRUNCATED（<4 字节/头不足/声明长度大于可用）、BAD_MAGIC、UNSUPPORTED_VERSION、 UNSUPPORTED_FLAGS、LIMIT_EXCEEDED（payloadLength > MaxPayloadBytes=16MiB）、TRAILING_BYTES（尾部多余）、CRC_MISMATCH； payload 的 JSON 语义错误沿用 SkeletonJsonReader 的码（INVALID_JSON 等）与 JSON path。

~~~csharp
public static class SkeletalBinaryCodec
~~~

#### 字段

- <code>public const ushort FormatVersion</code> — 
- <code>public const int HeaderSize</code> — 
- <code>public const string MagicText</code> — 
- <code>public const int MaxPayloadBytes</code> — 
- <code>public const int OffsetCrc32</code> — 
- <code>public const int OffsetFlags</code> — 
- <code>public const int OffsetMagic</code> — 
- <code>public const int OffsetPayloadLength</code> — 
- <code>public const int OffsetVersion</code> — 

#### 方法

- <code>public static uint ComputeCrc32(ReadOnlySpan<byte> data)</code> — 标准 CRC-32（IEEE 802.3；反射多项式 0xEDB88320；"123456789" → 0xCBF43926）。
- <code>public static uint ComputeCrc32(byte[] data)</code> — 
- <code>public static bool IsBinary(byte[] bytes)</code> — 是否以 STSK 魔数开头（null/不足 4 字节 → false）。加载器据此在 binary / JSON 间分流。
- <code>public static bool IsBinary(ReadOnlySpan<byte> bytes)</code> — 是否以 STSK 魔数开头（span 版）。
- <code>public static SkeletonData Read(byte[] bytes, string file = null, string assetName = null)</code> — 读取 .skelb v1：校验魔数/版本/flags/长度/尾随/CRC 后，把 payload 交给 SkeletonJsonReader 严格解析（语义校验同 .skel）。 错误抛 SkeletonLoadException（码见类注释）。
- <code>public static SkeletonData ReadFile(string path, string assetName = null)</code> — 从磁盘读 .skelb（错误 file=path；assetName 缺省由文件名去扩展名）。
- <code>public static bool TryRead(byte[] bytes, out SkeletonData data, out string error, string file = null, string assetName = null)</code> — 非抛异常版 Read：成功 data!=null/error=null；失败 data=null/error=异常消息（含错误码）；仅捕获 SkeletonLoadException。
- <code>public static byte[] Write(SkeletonData data)</code> — 把 SkeletonData 写成 .skelb v1 容器（payload=其源 UTF-8 JSON 字节，去 BOM）。 同一 data 两次 Write 逐字节一致；Read(Write(data)) 后再 Write 也一致。 若 data 不是由 SkeletonJsonReader 解析得到（无源 JSON），抛 InvalidOperationException（v1 无对象→JSON 序列化器）。
- <code>public static void WriteFile(string path, SkeletonData data)</code> — 把 SkeletonData 写为 .skelb 磁盘文件（原子性由调用方决定；直接 WriteAllBytes）。

<a id="type-skeletonatlas"></a>
### SkeletonAtlas

<code>StoneEngine.Skeletal.SkeletonAtlas</code> · class

.skatlas 解析结果：有序页 + 跨页全局 Region 索引（Name→AtlasRegion）。纯 CPU 数据，不持纹理。

~~~csharp
public sealed class SkeletonAtlas
~~~

#### 属性

- <code>public string Name { get; }</code> — 
- <code>public IReadOnlyList<AtlasPage> Pages { get; }</code> — 
- <code>public int RegionCount { get; }</code> — 

#### 方法

- <code>public bool HasRegion(string name)</code> — 
- <code>public string ToString()</code> — 
- <code>public bool TryGetRegion(string name, out AtlasRegion region)</code> — 按区域名查（跨页全局唯一）。找不到返回 false。

<a id="type-skeletonatlasloader"></a>
### SkeletonAtlasLoader

<code>StoneEngine.Skeletal.SkeletonAtlasLoader</code> · class

<code>.skatlas</code> 资产加载器（IAssetLoader`1）：读取字节 → SkeletonAtlasParser 严格解析。

~~~csharp
public sealed class SkeletonAtlasLoader
~~~

#### 构造函数

- <code>public SkeletonAtlasLoader()</code> — 

#### 方法

- <code>public SkeletonAtlas Construct(byte[] raw, ResourceContext ctx)</code> — 
- <code>public byte[] LoadBytes(ResourceContext ctx)</code> — 
- <code>public void Release(SkeletonAtlas asset)</code> — 

<a id="type-skeletonatlasparser"></a>
### SkeletonAtlasParser

<code>StoneEngine.Skeletal.SkeletonAtlasParser</code> · class

.skatlas v1 严格文本解析器（25A §5 冻结文法）： 页名行 → 页属性（含 ':'）→ 区域（首行不含 ':'，其属性含 ':'）；空行=页分隔；页内不得空行。 所有错误抛 SkeletonLoadException，Path 为 file:line。P1 只接受 rotate:false / 未裁剪 / index:-1 / RGBA8888 / pma:false / repeat:none。

~~~csharp
public static class SkeletonAtlasParser
~~~

#### 字段

- <code>public const int MaxBytes</code> — 
- <code>public const int MaxPageDimension</code> — 
- <code>public const int MaxPages</code> — 
- <code>public const int MaxRegionsPerPage</code> — 

#### 方法

- <code>public static SkeletonAtlas Parse(string text, string file = null)</code> — 解析 .skatlas 文本。
- <code>public static SkeletonAtlas Parse(byte[] utf8, string file = null)</code> — 解析 .skatlas UTF-8 字节（容忍 BOM；超 1 MiB → LIMIT_EXCEEDED）。
- <code>public static SkeletonAtlas ParseFile(string path)</code> — 从磁盘读取并解析 .skatlas。

<a id="type-skeletondata"></a>
### SkeletonData

<code>StoneEngine.Skeletal.SkeletonData</code> · class

骨骼数据资产（.skel v1/P2-A 解析结果，不可变、跨 Skeleton 实例共享）。 只承载 setup 数据 + 不可变时间轴 + 全部皮肤；每实体可变状态在 Skeleton。

~~~csharp
public sealed class SkeletonData
~~~

#### 属性

- <code>public IReadOnlyList<AnimationData> AnimationList { get; }</code> — 动画声明顺序（与 Animations 同一批实例）。
- <code>public IReadOnlyDictionary<string, AnimationData> Animations { get; }</code> — 动画名 → 动画（Ordinal）。
- <code>public string AtlasName { get; }</code> — skeleton.atlas 的原始值（图集资源名，如 Characters/hero.atlas）。
- <code>public IReadOnlyList<BoneData> Bones { get; }</code> — 
- <code>public int ConstraintCount { get; }</code> — 约束数量。
- <code>public IReadOnlyList<ConstraintData> Constraints { get; }</code> — 约束（文件声明顺序；P2-B：ik / transform）。
- <code>public SkinData DefaultSkin { get; }</code> — default 皮肤（按名查找，位置任意）；不存在为 null（合规数据必有）。
- <code>public IReadOnlyList<EventData> Events { get; }</code> — 
- <code>public float Fps { get; }</code> — 
- <code>public string Hash { get; }</code> — 
- <code>public float Height { get; }</code> — 
- <code>public string Name { get; }</code> — 资源名（通常为 .skel 文件名去扩展名）。
- <code>public IReadOnlyList<string> RequiredAtlasRegions { get; }</code> — 本资产全部皮肤（region + mesh）用到的图集区域名（去重、出现序）。 绑定阶段应据此校验 SkeletonAtlas 是否缺区域（替代只扫 default skin）。
- <code>public IReadOnlyList<SkinData> Skins { get; }</code> — 全部皮肤（文件声明顺序；P2-A 允许多个，必须含 default）。
- <code>public IReadOnlyList<SlotData> Slots { get; }</code> — 
- <code>public IReadOnlyList<ConstraintData> SortedConstraints { get; }</code> — 约束按 (order 升序, 文件序升序) 稳定排序后的求解顺序（Skeleton.Constraints 与此一致）。
- <code>public float Width { get; }</code> — skeleton.width / height：名义 AABB 尺寸（仅提示，不参与裁剪/命中）。
- <code>public float X { get; }</code> — skeleton.x / y：setup 根位置偏移（px；折进根骨世界矩阵平移）。
- <code>public float Y { get; }</code> — 

#### 方法

- <code>public int FindBoneIndex(string name)</code> — 按名查骨索引；不存在返回 -1。
- <code>public int FindSlotIndex(string name)</code> — 按名查插槽索引；不存在返回 -1。
- <code>public AnimationData GetAnimation(string name)</code> — 
- <code>public SkinData GetSkin(string name)</code> — 按名查皮肤；不存在返回 null。
- <code>public string ToString()</code> — 
- <code>public bool TryGetAnimation(string name, out AnimationData animation)</code> — 
- <code>public bool TryGetAttachment(string slotName, string attachmentKey, out RegionAttachmentData data)</code> — P1 兼容：在 default 皮肤中按 (slotName, attachmentKey) 查 region 附件数据（mesh 返回 false）。
- <code>public bool TryGetAttachmentData(string slotName, string attachmentKey, out AttachmentData data)</code> — 在 default 皮肤中按 (slotName, attachmentKey) 查任意附件（region / mesh）。
- <code>public bool TryGetConstraint(string name, out ConstraintData constraint)</code> — 按名查约束（Ordinal）；不存在返回 false。
- <code>public bool TryGetEvent(string name, out EventData evt)</code> — 
- <code>public bool TryGetSkin(string name, out SkinData skin)</code> — 按名查皮肤（Ordinal）。

<a id="type-skeletondataloader"></a>
### SkeletonDataLoader

<code>StoneEngine.Skeletal.SkeletonDataLoader</code> · class

<code>.skel</code> 资产加载器（IAssetLoader`1）：读取字节 → SkeletonJsonReader 严格解析。 失败抛 SkeletonLoadException（由 ResourceManager 的加载失败路径处理）。

~~~csharp
public sealed class SkeletonDataLoader
~~~

#### 构造函数

- <code>public SkeletonDataLoader()</code> — 

#### 方法

- <code>public SkeletonData Construct(byte[] raw, ResourceContext ctx)</code> — 
- <code>public byte[] LoadBytes(ResourceContext ctx)</code> — 
- <code>public void Release(SkeletonData asset)</code> — 

<a id="type-skeletonjsonreader"></a>
### SkeletonJsonReader

<code>StoneEngine.Skeletal.SkeletonJsonReader</code> · class

.skel v1 严格 JSON 读取器（唯一数据契约：docs/CodeWiki/25-skeletal-format-v1.md）。 校验顺序：顶层键白名单 → format → version → 结构/类型/必填/值域 → 引用完整性 → P1 能力闸门。 所有错误抛 SkeletonLoadException（Code + File + JSON Path）；不半加载、不静默忽略。 P2 字段/类型（constraints、mesh 等附件、非 default 皮肤、inherit/插槽颜色/deform/drawOrder 时间轴）显式 P2_NOT_SUPPORTED。

~~~csharp
public static class SkeletonJsonReader
~~~

#### 字段

- <code>public const string ExpectedFormat</code> — 
- <code>public const int ExpectedVersion</code> — 
- <code>public const int MaxAnimations</code> — 
- <code>public const int MaxAttachments</code> — 
- <code>public const int MaxBones</code> — 
- <code>public const int MaxBytes</code> — 
- <code>public const int MaxConstraints</code> — 
- <code>public const int MaxEvents</code> — 
- <code>public const int MaxInfluencesPerVertex</code> — 
- <code>public const int MaxKeyframesPerAnimation</code> — 
- <code>public const int MaxKeyframesPerTimeline</code> — 
- <code>public const int MaxMeshVertices</code> — 
- <code>public const int MaxRegions</code> — 
- <code>public const int MaxSkins</code> — 
- <code>public const int MaxSlots</code> — 

#### 方法

- <code>public static SkeletonData Parse(string json, string file = null, string assetName = null)</code> — 解析 .skel JSON 文本（UTF-8）。
- <code>public static SkeletonData Parse(byte[] utf8, string file = null, string assetName = null)</code> — 解析 .skel UTF-8 字节（容忍 BOM；超 16 MiB → LIMIT_EXCEEDED）。
- <code>public static SkeletonData ParseFile(string path, string assetName = null)</code> — 从磁盘读取并解析 .skel。

<a id="type-skeletonloadexception"></a>
### SkeletonLoadException

<code>StoneEngine.Skeletal.SkeletonLoadException</code> · class

.skel / .skatlas 加载错误（冻结错误码见 25A §8）。所有错误必须带来源文件与 JSON 路径（或 file:line）。

~~~csharp
public sealed class SkeletonLoadException
~~~

#### 构造函数

- <code>public SkeletonLoadException(string code, string file, string path, string message)</code> — 

#### 属性

- <code>public string Code { get; }</code> — 冻结错误码，如 BAD_FORMAT / UNKNOWN_FIELD / P2_NOT_SUPPORTED / REF_NOT_FOUND。
- <code>public string File { get; }</code> — 来源文件名（内存解析时为传入的 file；缺省 <memory>）。
- <code>public string Path { get; }</code> — JSON 路径（如 bones[1].foo）或 .skatlas 的 file:line。

## 渲染 / 顶点装配 / DebugDraw

<a id="type-skeletalassemblyinput"></a>
### SkeletalAssemblyInput

<code>StoneEngine.Skeletal.SkeletalAssemblyInput</code> · class

一个骨架实例的 CPU 装配输入（纯数据，无 GPU 依赖，可无头构造/断言）。 世界变换（v1 冻结，lead 已确认）：<code>v_world = v_skeleton * Flip * NodeWorld</code>；其中 <code>Flip = Scale(FlipX ? -1 : 1, FlipY ? -1 : 1, 1)</code>（绕节点原点镜像）， <code>v_skeleton = v_local * BoneWorldMatrices[boneIndex]</code>（runtime 已把 skeleton.x/y 折进 root bone world）。

~~~csharp
public sealed class SkeletalAssemblyInput
~~~

#### 构造函数

- <code>public SkeletalAssemblyInput()</code> — 

#### 字段

- <code>public Vector2 Anchor</code> — **解析后的锚点（skeleton 局部像素；默认 (0,0)）**：世界 = <code>(v_skeleton − Anchor) × Flip × NodeWorld</code>；对应 <code>SkeletonRenderer.AnchorPoint</code>（由 <code>Anchor</code>/<code>Pivot</code> 按 setup 内容 AABB 计算）。
- <code>public Matrix[] BoneWorldMatrices</code> — 按骨索引排列的骨世界矩阵（<code>Affine2D.ToMatrix()</code> 的 MonoGame 形式：平移在 M41/M42）。
- <code>public int ClipMaskCount</code> — ClipMasks 的有效条数；-1 = 使用整个 ClipMasks 数组。
- <code>public SkeletalClipMaskItem[] ClipMasks</code> — P3a-2b：clip mask 数组（skeleton 空间；由 builder 生成；下标 = SkeletalDrawItem.ClipIndex）。
- <code>public int DrawItemCount</code> — DrawItems 的有效条数；-1 = 使用整个 DrawItems 数组（便于测试直接赋数组）。
- <code>public SkeletalDrawItem[] DrawItems</code> — 按当前 draw order 排列的绘制项（数组可大于有效数；有效数见 DrawItemCount）。
- <code>public bool FlipX</code> — 水平翻转（绕节点原点镜像）。
- <code>public bool FlipY</code> — 垂直翻转（绕节点原点镜像）。
- <code>public int InvalidClipRanges</code> — P3a-2b：无效 clip 范围个数（endSlot 不在 clipping slot 之后、或退化多边形无法三角化）；这些 clip 不裁剪。
- <code>public int MeshItemCount</code> — MeshItems 的有效条数；-1 = 使用整个 MeshItems 数组。
- <code>public SkeletalMeshItem[] MeshItems</code> — P2-A：DrawItems 中 IsMesh=true 的项引用的 Mesh 几何数组（P1 region-only 时为空数组）。
- <code>public Vector2[][] MeshWorldVertexBuffers</code> — P4：mesh 世界顶点可复用缓冲（按 mesh item 下标各一个数组；builder 高水位复用 → 稳态不再每帧 new Vector2[V]）。 仅供 builder 复用写入；SkeletalMeshItem.WorldVertices 指向其中（数组长度可 ≥ VertexCount；有效数看 VertexCount）。
- <code>public int NestedClipsIgnored</code> — P3a-2b：嵌套 clipping（活动 clip 未结束时又遇 clipping）被忽略的个数（诊断；renderer WarnOnce）。
- <code>public Matrix NodeWorld</code> — 节点世界矩阵（<code>Transform.GetWorldMatrix()</code>）。
- <code>public float Opacity</code> — 组件 Opacity（0..1；只乘最终 alpha；越界将被夹紧）。
- <code>public bool[] PageAvailable</code> — 页是否已加载（长度 ≥ PageCount；null = 全部可用；false 的页对应的 draw item 跳过）。
- <code>public int PageCount</code> — 页数量（用于页索引范围校验；0 = 不校验）。
- <code>public Color Tint</code> — 组件 Tint（默认白）。

<a id="type-skeletalclipmask"></a>
### SkeletalClipMask

<code>StoneEngine.Skeletal.SkeletalClipMask</code> · struct

P3a-2b：装配后的 clip mask（世界空间顶点：已乘 Flip×NodeWorld；三角形局部 0 基下标）。 位于 ClipMasks；渲染器按 ClipIndex 取用。

~~~csharp
public struct SkeletalClipMask
~~~

#### 字段

- <code>public string EndSlot</code> — 
- <code>public int FirstSegment</code> — 首段下标（-1 = 未被任何段使用/空 clip）。
- <code>public int SegmentCount</code> — 使用该 clip 的段数（连续段）。
- <code>public string SlotName</code> — 
- <code>public int TriangleCount</code> — 
- <code>public int[] Triangles</code> — 0 基三角形下标（局部顶点下标，长度 = 3*TriangleCount）。
- <code>public int VertexCount</code> — 
- <code>public Vector2[] WorldVertices</code> — 世界空间多边形顶点（已乘 root）；长度 = VertexCount。

<a id="type-skeletalclipmaskitem"></a>
### SkeletalClipMaskItem

<code>StoneEngine.Skeletal.SkeletalClipMaskItem</code> · struct

P3a-2b：builder 产出的 clip mask（skeleton 空间世界顶点；已含 slot.Bone.World，尚未乘 Flip/NodeWorld）。 与 ClipIndex / ClipMasks 对应。

~~~csharp
public struct SkeletalClipMaskItem
~~~

#### 字段

- <code>public string EndSlot</code> — endSlot（排除）；null = 到 draw order 末尾。
- <code>public string SlotName</code> — 定义该 clip 的 clipping 附件所在 slot 名（调试）。
- <code>public int TriangleCount</code> — 
- <code>public int[] Triangles</code> — 0 基三角形下标（长度 = 3*TriangleCount）。
- <code>public int VertexCount</code> — 
- <code>public Vector2[] WorldVertices</code> — skeleton 空间多边形世界顶点（clipping.WorldVertices(slot)）；长度 = VertexCount。

<a id="type-skeletalclipmath"></a>
### SkeletalClipMath

<code>StoneEngine.Skeletal.SkeletalClipMath</code> · class

P3a-2b Clipping 纯 CPU 几何工具：mask 多边形三角化（凸→顶点 0 的三角扇；凹简单多边形→ear clipping；失败回退扇）。 全部无 GPU 依赖，可无头断言。多边形为简单多边形（不自交）；退化/自交结果未定义。

~~~csharp
public static class SkeletalClipMath
~~~

#### 方法

- <code>public static bool IsConvex(Vector2[] verts, int count = -1)</code> — 凸性（允许共线）：所有边叉积同号（或 0）。退化/自交返回 false。
- <code>public static float SignedArea2(Vector2[] verts, int count = -1)</code> — 有符号面积的 2 倍（x_i*y_{i+1}−x_{i+1}*y_i 之和；>0 = 数学 CCW/屏幕 y 向下时为视觉顺时针）。
- <code>public static int[] TriangulatePolygon(Vector2[] verts, int count = -1)</code> — 三角化简单多边形，返回 0 基顶点下标（长度 = 3*(n−2)，至少 3 点 n≥3）。 凸多边形：固定从顶点 0 的三角扇 <code>(0,i,i+1) i=1..n−2</code>（quad → [0,1,2,0,2,3]）； 凹多边形：ear clipping（按有符号面积归一为 CCW 后找耳，输出原顶点下标）；无法完成时回退顶点 0 扇。

<a id="type-skeletalcolormath"></a>
### SkeletalColorMath

<code>StoneEngine.Skeletal.SkeletalColorMath</code> · class

P3a-1 双色染色 + 四混合模式的**纯 CPU 参考实现**（无 GPU 依赖，供无头断言/文档样本；与 skeletal.fx + BlendState 逐式对应）。 双色（仅当 slot.DarkColor 的 RGB 非白时启用；RGB 全 255 即关闭→旧路径）： <code>straight = tex.rgb * lerp(dark.rgb, light.rgb, tex.r)</code>；否则 <code>straight = tex.rgb * light.rgb</code>； <code>a = tex.a * light.a</code>。dark.a 不参与最终 RGB/alpha（只存储）。 顶点 <code>light</code> = attachment×slot.Color×Tint，A×Opacity（旧 ComposeColor）； 顶点 <code>dark</code> = slot.DarkColor×Tint（RGB/A 8 位 (a*b+127)/255；Tint 白时=slot.DarkColor 原字节；slot dark RGB 白→总为白=关闭）。 混合：先由 StraightRgb 得 straight，再按模式：Normal PS 输出 straight（Blend NonPremultiplied）； Additive/Multiply/Screen PS 输出 straight*a（预乘），BlendState 分别为 One/One、DestColor/InvSrcAlpha、One/InvSrcColor； alpha 通道 Additive=One/One，其余=One/InvSrcAlpha（详见 SkeletalMeshRenderer.ResolveBlendState 与 25A §4.7/§16）。

~~~csharp
public static class SkeletalColorMath
~~~

#### 字段

- <code>public const float DualColorWhiteThreshold</code> — shader 判定「暗色非白」的阈值：255/255=1 关闭；254/255≈0.9961 启用。

#### 方法

- <code>public static float BlendAlphaReference(SkeletalBlendMode mode, float alpha, float dstAlpha)</code> — 参考结果 alpha：Additive=alpha+dstAlpha（One/One）；其余=alpha+dstAlpha*(1−alpha)（One/InvSrcAlpha）。
- <code>public static Vector3 BlendReference(SkeletalBlendMode mode, Vector3 straightRgb, float alpha, Vector3 dstRgb)</code> — 参考结果 RGB（dst 为背景色 0..1）；对应上表 BlendState： Normal: straight*a + dst*(1−a)；Additive: dst + straight*a； Multiply: dst*(1−a) + dst*straight*a；Screen: straight*a + dst*(1−straight*a)。
- <code>public static Color ComposeDarkColor(Color slotDarkColor, Color tint)</code> — 顶点 DarkColor = slot.DarkColor × 组件 Tint（RGB/A 都做 8 位 (a*b+127)/255）。 若 slot.DarkColor 的 RGB 为白（双色关闭）→ 恒返回白（Tint 不会把关闭变成启用）。
- <code>public static bool IsDualColorEnabled(Color darkColor)</code> — 双色是否启用：仅看 slot.DarkColor 的 RGB；RGB 全 255（含 ffffff80 等 A≠255）→ 关闭（旧路径）。
- <code>public static Color NormalizeVertexDarkColor(Color darkColor)</code> — assembler 用：SkeletalDrawItem.DarkColor 的 struct 默认值（全 0）视为「未设置」→ 白（旧路径）；其余原样。
- <code>public static Vector3 ShaderOutputRgb(SkeletalBlendMode mode, Vector3 straightRgb, float alpha)</code> — PS 输出 RGB：Normal 直通 straight；Additive/Multiply/Screen 预乘 straight*a（随后由 BlendState 完成混合）。
- <code>public static Vector3 StraightRgb(Vector3 texRgb, float texR, Vector3 lightRgb, Vector3 darkRgb)</code> — 双色/旧路径的直通 RGB 输出（0..1）。与 skeletal.fx 的 PS 对应： 若 darkRgb 非白（任一分量 < 0.998）→ <code>texRgb * lerp(darkRgb, lightRgb, texR)</code>；否则 <code>texRgb * lightRgb</code>。
- <code>public static Vector3 StraightRgb(Vector3 texRgb, float texR, Color light, Color dark)</code> — Color 便捷重载：light 顶点色/ dark 顶点 DarkColor（按 /255 归一）。

<a id="type-skeletaldebugdraw"></a>
### SkeletalDebugDraw

<code>StoneEngine.Skeletal.SkeletalDebugDraw</code> · class

P4 骨骼调试叠加数据生成（纯 CPU；无 GPU 依赖，可无头断言）。 输入 Skeleton 的**当前姿态**（调用前先 UpdateWorldTransform / Apply）；输出世界空间线段数组， 由调用方用引擎 DebugDraw 绘制。典型接入（编辑器 RenderManager.Rendered 叠层，一个作用域画多个骨架）： using var g = DebugDraw.World(e.SpriteBatch, camera); foreach (var sr in selectedOrAllVisibleSkeletonRenderers) SkeletalDebugDraw.Draw(g, sr, new SkeletalDebugOptions { Layers = SkeletalDebugLayer.All }, 1.5f); 也可先取数据：<code>SkeletalDebugDraw.Build(skeleton, options)</code>（skeleton 空间默认）或 <code>Build(renderer, options)</code> （自动套用 renderer 的 <code>Flip × MountNode.Transform.GetWorldMatrix()</code>，与 SkeletalMeshRenderer 画出的骨架对齐）。 只读取姿态，不修改 skeleton；不参与也不影响正常渲染。

~~~csharp
public static class SkeletalDebugDraw
~~~

#### 字段

- <code>public static Color BoneAxisColor</code> — 
- <code>public static Color BoneColor</code> — 
- <code>public static Color BoundingBoxColor</code> — 
- <code>public static Color IkColor</code> — 
- <code>public static Color JointColor</code> — 
- <code>public static Color MeshColor</code> — 
- <code>public static Color PathColor</code> — 

#### 方法

- <code>public static SkeletalDebugSegment[] Build(Skeleton skeleton, SkeletalDebugOptions options = null)</code> — 生成线段数组（skeleton 空间按 options.Root 变换；默认 Root=Identity）。不修改 skeleton。
- <code>public static SkeletalDebugSegment[] Build(SkeletonRenderer renderer, SkeletalDebugOptions options = null)</code> — 对 SkeletonRenderer 生成调试段：自动使用与渲染一致的 root = <code>Flip × MountNode.Transform.GetWorldMatrix()</code>。 未绑定 Skeleton 返回空数组；不修改 renderer/skeleton。选中（只画选中项）由调用方只传该 renderer。
- <code>public static void BuildInto(Skeleton skeleton, List<SkeletalDebugSegment> destination, SkeletalDebugOptions options = null)</code> — 生成并追加到 destination（先 Clear；可逐帧复用列表避免分配）。不修改 skeleton。
- <code>public static int Draw(DebugDraw g, Skeleton skeleton, SkeletalDebugOptions options = null, float thickness = 1, float layerDepth = 0)</code> — 用已有 DebugDraw 作用域绘制该 skeleton 的调试段（调用方负责 <code>using var g = DebugDraw.World(...)</code>， 一次作用域内可连续画多个骨架）；返回绘制线段数。仅调用 DebugDraw.DrawLine → 不改变骨架/渲染状态之外的任何内容。
- <code>public static int Draw(DebugDraw g, SkeletonRenderer renderer, SkeletalDebugOptions options = null, float thickness = 1, float layerDepth = 0)</code> — 同上（SkeletonRenderer 重载：自动 root=Flip×NodeWorld）。

<a id="type-skeletaldebuglayer"></a>
### SkeletalDebugLayer

<code>StoneEngine.Skeletal.SkeletalDebugLayer</code> · enum

P4 DebugDraw 图层（位标志；用于只画需要的类别）。

~~~csharp
public enum SkeletalDebugLayer
~~~

| 枚举值 | 值 | 说明 |
|---|---|---|
| None | 0 |  |
| Bones | 1 | 骨骼层级连线：父骨原点 → 子骨原点（每个非 root 骨一条）。 |
| Joints | 2 | 关节十字：每根骨原点处两条正交短线（2 × 骨数）。 |
| BoneAxes | 4 | 骨骼轴：骨原点 → 骨局部 +X 方向 AxisLength 处（每骨一条）。 |
| MeshWireframe | 8 | Mesh 线框：每个当前 MeshAttachment 三角形三条边（3 × 三角形数，逐三角形，重复边不合并）。 |
| IkTargets | 16 | IK 目标：最末受约束骨原点 → 目标骨原点（1 线）+ 目标点十字（2 线）= 3 × IK 约束数。 |
| PathControls | 32 | Path 控制点：每个当前 PathAttachment 控制点十字（2 × 控制点数）+ 相邻控制点连线（控制点数−1）。 |
| BoundingBoxes | 64 | BoundingBox 边框：每槽当前 BoundingBoxAttachment 多边形闭合边（顶点数条）。 |
| All | 127 |  |

<a id="type-skeletaldebugoptions"></a>
### SkeletalDebugOptions

<code>StoneEngine.Skeletal.SkeletalDebugOptions</code> · class

P4 DebugDraw 选项（class：默认 Layers=All、Root=Identity、JointSize=3、AxisLength=10）。

~~~csharp
public sealed class SkeletalDebugOptions
~~~

#### 构造函数

- <code>public SkeletalDebugOptions()</code> — 

#### 属性

- <code>public float AxisLength { get; set; }</code> — 骨骼轴长度（骨局部 X 单位）；默认 10。
- <code>public static SkeletalDebugOptions Default { get; }</code> — 
- <code>public float JointSize { get; set; }</code> — 关节/十字半臂长（世界单位）；默认 3。
- <code>public SkeletalDebugLayer Layers { get; set; }</code> — 要生成的图层（默认 All）。
- <code>public Matrix Root { get; set; }</code> — skeleton 空间 → 场景世界：与渲染相同的 root（<code>Flip × NodeWorld</code>）；默认 Identity。

<a id="type-skeletaldebugsegment"></a>
### SkeletalDebugSegment

<code>StoneEngine.Skeletal.SkeletalDebugSegment</code> · struct

P4 调试线段（世界空间；A→B；Layer=所属图层；Color=固定图层色）。

~~~csharp
public struct SkeletalDebugSegment
~~~

#### 字段

- <code>public Color Color</code> — 
- <code>public Vector2 End</code> — 
- <code>public SkeletalDebugLayer Layer</code> — 
- <code>public Vector2 Start</code> — 

<a id="type-skeletaldrawitem"></a>
### SkeletalDrawItem

<code>StoneEngine.Skeletal.SkeletalDrawItem</code> · struct

CPU 装配的一条可绘制记录：一个 slot 当前 Region 附件的**骨局部四角** + **页归一化 UV** + 页/混合/采样键。 由 SkeletalRenderDataBuilder 从运行时 <code>Skeleton</code> 姿态只读生成（纯 CPU）； 也可由测试直接构造。LocalTopLeft 等已经是 v1 冻结几何（中心偏移 → scale → rotation → +x,y， TL/TR/BR/BL 顺序）在骨局部空间的结果；UV 原点在页左上、+v 向下。 本类型不带 GPU 资源：PageIndex 指向页，纹理由渲染器按 <code>PageTextures</code> 绑定。

~~~csharp
public struct SkeletalDrawItem
~~~

#### 构造函数

- <code>public SkeletalDrawItem()</code> — 

#### 字段

- <code>public Color AttachmentColor</code> — 附件 RGBA tint（region.color，默认白）。
- <code>public SkeletalBlendMode Blend</code> — 混合模式（P1 恒 Normal；P3a-1 起 Normal/Additive/Multiply/Screen，段键之一）。
- <code>public int BoneIndex</code> — 所属骨索引（指向 BoneWorldMatrices）。
- <code>public int ClipIndex</code> — P3a-2b：所属 clip mask 下标（指向 ClipMasks）；-1 = 未裁剪。段键之一（跨 clip 边界必断段）。
- <code>public Color DarkColor</code> — 双色染色暗色（P3a-1；= slot.DarkColor × 组件 Tint；RGB 白=双色关闭/旧路径）。 默认构造设为白；数组零初始化得到的全 0 值由 assembler 视为「未设置」→ 白（见 SkeletalColorMath.NormalizeVertexDarkColor）。
- <code>public bool IsMesh</code> — false（默认）= Region 项：用 Local*/Uv* 四角路径（P1 行为不变）； true = Mesh 项：几何在 MeshItems[MeshItemIndex]（可变顶点/索引）。
- <code>public Vector2 LocalBottomLeft</code> — 骨局部四边形四角（TL, TR, BR, BL；v1 冻结的 region 几何）。
- <code>public Vector2 LocalBottomRight</code> — 骨局部四边形四角（TL, TR, BR, BL；v1 冻结的 region 几何）。
- <code>public Vector2 LocalTopLeft</code> — 骨局部四边形四角（TL, TR, BR, BL；v1 冻结的 region 几何）。
- <code>public Vector2 LocalTopRight</code> — 骨局部四边形四角（TL, TR, BR, BL；v1 冻结的 region 几何）。
- <code>public int MeshItemIndex</code> — IsMesh=true 时指向 MeshItems 的下标（P1 region 项忽略）。
- <code>public int PageIndex</code> — 图集页索引（0 起，按 <code>SkeletonAtlas.Pages</code> 顺序）。
- <code>public Texture2D PageTexture</code> — 页纹理引用（渲染器绑定；仅用于段键的纹理身份，纯 CPU 测试可 null）。
- <code>public string RegionName</code> — 调试名（atlas 区域名；不参与计算）。
- <code>public SkeletalSamplerMode Sampler</code> — 采样器选择（段键；由组件 Filter 与页 filter 解析得到）。
- <code>public Color SlotColor</code> — 插槽当前 RGBA tint（v1 的 slot.color，默认白）。
- <code>public string SlotName</code> — 调试名（slot 名；drawOrder 后 item 顺序以它标识；不参与计算）。
- <code>public Vector2 UvBottomLeft</code> — 四角对应的页归一化 UV（TL, TR, BR, BL；原点页左上、v 向下）。
- <code>public Vector2 UvBottomRight</code> — 四角对应的页归一化 UV（TL, TR, BR, BL；原点页左上、v 向下）。
- <code>public Vector2 UvTopLeft</code> — 四角对应的页归一化 UV（TL, TR, BR, BL；原点页左上、v 向下）。
- <code>public Vector2 UvTopRight</code> — 四角对应的页归一化 UV（TL, TR, BR, BL；原点页左上、v 向下）。

<a id="type-skeletalfilter"></a>
### SkeletalFilter

<code>StoneEngine.Skeletal.SkeletalFilter</code> · enum

骨骼图集纹理采样过滤方式（P0 仅声明字段值，渲染接入在 P1 落地）。

~~~csharp
public enum SkeletalFilter
~~~

| 枚举值 | 值 | 说明 |
|---|---|---|
| Inherit | 0 | 继承图集 / 资产设置（默认）。 |
| Point | 1 | 强制点采样（PointClamp）。 |
| Linear | 2 | 强制线性采样（LinearClamp）。 |

<a id="type-skeletalframebuffer"></a>
### SkeletalFrameBuffer

<code>StoneEngine.Skeletal.SkeletalFrameBuffer</code> · class

一帧的 CPU 装配结果缓冲（跨帧复用；高水位扩容，稳态不分配）。 由 SkeletalVertexAssembler 追加多个骨架；按 draw order 顺序保存顶点/索引与相邻同键段。

~~~csharp
public sealed class SkeletalFrameBuffer
~~~

#### 构造函数

- <code>public SkeletalFrameBuffer()</code> — 

#### 属性

- <code>public int ClipCount { get; }</code> — P3a-2b：本帧 clip mask 数（<= ClipMaskArray.Length；未被段使用的空 clip 也可能在内）。
- <code>public SkeletalClipMask[] ClipMaskArray { get; }</code> — clip mask 底层数组（有效前缀 = ClipMaskArray[0..ClipCount)）；世界空间顶点 + 0 基三角形。
- <code>public SkeletalClipMask[] ClipMasks { get; }</code> — clip mask 数组别名（= ClipMaskArray）。
- <code>public short[] IndexArray { get; }</code> — 索引底层数组（有效前缀 = IndexArray[0..IndexCount)）。
- <code>public int IndexCount { get; }</code> — 已写入的索引数（<= IndexArray.Length）。
- <code>public int InvalidClipRanges { get; }</code> — P3a-2b：无效 clip 范围个数（endSlot 在 clip 前/空、退化多边形）；这些 clip 不裁剪。
- <code>public int NestedClipsIgnored { get; }</code> — P3a-2b：嵌套 clipping 被忽略的个数（累计自各骨架 input）。
- <code>public int OversizedMeshItems { get; }</code> — 本帧因「单 mesh 顶点数 > 65535」（P2-A 限制）被跳过的 mesh 项数；渲染器据此一次性告警。
- <code>public SkeletalSegment[] SegmentArray { get; }</code> — 段底层数组（有效前缀 = SegmentArray[0..SegmentCount)）。
- <code>public int SegmentCount { get; }</code> — 段数（<= SegmentArray.Length）。
- <code>public int SkippedItems { get; }</code> — 本帧被跳过的 draw item 数（骨索引越界 / 无页纹理 / 页索引越界 / 单 mesh 顶点超 65535）。
- <code>public int TriangleCount { get; }</code> — 三角形数 = IndexCount / 3。
- <code>public SkeletalVertex[] VertexArray { get; }</code> — 顶点底层数组（有效前缀 = VertexArray[0..VertexCount)）。
- <code>public int VertexCount { get; }</code> — 已写入的顶点数（<= VertexArray.Length）。

#### 方法

- <code>public void Clear()</code> — 

<a id="type-skeletalmeshitem"></a>
### SkeletalMeshItem

<code>StoneEngine.Skeletal.SkeletalMeshItem</code> · struct

一个 Mesh 附件的 CPU 装配几何（P2-A）：**skeleton 空间世界顶点**（runtime 已按槽骨/权重骨完成蒙皮， 尚未乘 Flip/NodeWorld）、页归一化 UV（[0,1]、v 向下）与三角形索引（0 基顶点下标，3 的倍数）。 仅承载几何；页/颜色/混合/采样器取对应的 SkeletalDrawItem。

~~~csharp
public struct SkeletalMeshItem
~~~

#### 字段

- <code>public int IndexCount</code> — 有效索引数；0 = 使用 Triangles.Length（使用前向下取 3 的倍数）。
- <code>public string RegionName</code> — 调试名（atlas 区域名）。
- <code>public IReadOnlyList<int> Triangles</code> — 三角形索引（0 基顶点下标；长度须为 3 的倍数；可直接引用 runtime MeshAttachment.Triangles）。
- <code>public IReadOnlyList<Vector2> UVs</code> — 页归一化 UV（[0,1]、原点左上、v 向下），与 WorldVertices 同下标（可直接引用 runtime MeshAttachment.UVs）。
- <code>public int VertexCount</code> — 有效顶点数；0 = 使用 WorldVertices.Length。
- <code>public Vector2[] WorldVertices</code> — skeleton 空间世界顶点（已蒙皮）。数组可大于有效数；有效数见 VertexCount。

<a id="type-skeletalmeshrenderer"></a>
### SkeletalMeshRenderer

<code>StoneEngine.Skeletal.SkeletalMeshRenderer</code> · class

骨骼网格批量渲染器（纯自研；P1 实绘制）：CPU 顶点装配 + 单 pass 着色器 + DrawUserIndexedPrimitives。 流程（25 号方案 §8，经评审修订）： ① 若 <code>input.InputTexture != null</code> 先用共享 SpriteBatch（Immediate, Opaque）把上游图层 blit 到当前 RT； **即使本批无任何可绘制骨架也必须 blit + 返回有效 RenderInfo**（否则本层清屏会抹掉前层）。 ② 逐 SkeletonRenderer 只读其 <code>Skeleton</code> 姿态：SkeletalRenderDataBuilder 生成绘制项 → SkeletalVertexAssembler 装配顶点/索引/段（相邻同键合并；跨骨架续排）。 ③ 按段绑定页纹理/采样器 + 混合模式（P3a-1：Normal→<code>BlendState.NonPremultiplied</code>；Additive/Multiply/Screen→自定义 BlendState， 同时写 shader <code>BlendParams.x</code> 控制是否预乘）、Rasterizer=CullNone、DepthStencil=EffectiveDepthStencilState， <code>pass.Apply()</code> + <code>DrawUserIndexedPrimitives(TriangleList, ...)</code>；状态在 try/finally 中还原。 ④ 返回 7 参 RenderInfo，保留上游 Camera/ViewMatrix/ProjectionMatrix/FrameIndex（及 OutputTarget）。 相机：当 <code>layer.ApplyCameraTransform</code> 为 true 且 <code>input.Camera != null</code> 时用 input 的 View/Projection；否则 View=Identity 且**自行**构造视口正交（不使用 input.ProjectionMatrix——它可能带相机 Zoom）。 翻转（冻结）：<code>v_world = v_skeleton * Flip * NodeWorld</code>，<code>Flip = Scale(FlipX ? -1 : 1, FlipY ? -1 : 1, 1)</code>。 裁剪（Stencil）不在 P1：本渲染器**不实现** IStencilRenderable；也不在 BatchRender 内创建 StencilScope。 纯 CPU 顶点装配入口：Boolean[]) + SkeletalAssemblyInput)（可无头断言，不触碰 GraphicsDevice）。

~~~csharp
public sealed class SkeletalMeshRenderer
~~~

#### 构造函数

- <code>public SkeletalMeshRenderer()</code> — 

#### 属性

- <code>public bool ClipFallback { get; }</code> — P3a-2b：有 clipping 但 StencilEnabled=false 或当前 RT 无模板 → 按未裁剪绘制（诊断标红，不计错误）。
- <code>public int ClipFallbackSegments { get; }</code> — P3a-2b：回退时未裁剪绘制的段数。
- <code>public int ClipMaskCount { get; }</code> — P3a-2b：本帧 clip mask 数（含空 clip）。
- <code>public int ClipMaskDraws { get; }</code> — P3a-2b：本帧实际绘制 mask 的 draw call 数（Write + Erase；无 stencil/回退时为 0）。
- <code>public int ClippedSegments { get; }</code> — P3a-2b：本帧属于某个 clip 的段数（ClipIndex ≥ 0）。
- <code>public int DrawCalls { get; }</code> — 本帧实际提交的 draw call 数（段被跳过/无纹理时不计数）。
- <code>public int InvalidClipRanges { get; }</code> — P3a-2b：无效 clip 范围数（endSlot 在 clipping 前/同、退化多边形；不裁剪）。
- <code>public int LastFrameSkeletons { get; }</code> — 本帧可见且已绑定（Skeleton != null）的 SkeletonRenderer 数。
- <code>public int NestedClipsIgnored { get; }</code> — P3a-2b：被忽略的嵌套 clipping 数（仅单级裁剪；活动 clip 继续）。
- <code>public int OversizedMeshItems { get; }</code> — 本帧因「单 mesh 顶点 > 65535」（P2-A 限制）被跳过的 mesh 项数（一次性告警）。
- <code>public int RebuiltMeshes { get; }</code> — 本帧实际执行 CPU 顶点装配的骨架数（逐帧重建；P1 不做跨帧缓存）。
- <code>public int Segments { get; }</code> — 本帧装配出的段数（Page × Blend × Sampler，仅相邻同键合并）。
- <code>public int SkippedDrawItems { get; }</code> — 本帧被过滤掉的 draw item 数（无页纹理/页索引越界/骨索引越界/单 mesh 顶点超限）。
- <code>public SkeletalRenderingStats Stats { get; }</code> — P4：最近一次 BatchRender 后的统计快照（LastFrame* + 累计 + 动态缓冲状态）。无头可直接读； bench SKELB05/06 可读 <code>LastFrameSegments/LastFrameDrawCalls/LastFrameVertices/LastFrameTriangles/LastFrameRebuiltMeshes/Frames</code> 以及动态缓冲分配/上传计数（稳态：BufferUploads 增长、*Allocations/Reallocations 不增）。
- <code>public int Triangles { get; }</code> — 本帧三角形总数（= 有效 Region 数 × 2）。
- <code>public int Vertices { get; }</code> — 本帧写入的顶点总数（= 有效 Region 数 × 4）。

#### 方法

- <code>public IRenderInfo BatchRender(IEnumerable<IRenderable<IRenderer>> renderables, GameTime gameTime, IRenderInfo input)</code> — 
- <code>public static Matrix BuildViewportProjection(int width, int height)</code> — 视口正交投影：左上 (0,0)、右下 (w,h)、z∈[0,1]（与 Camera2D 的投影同式）。
- <code>public bool CanRender(IRenderable<IRenderer> renderable)</code> — 
- <code>public void Dispose()</code> — 
- <code>public static int GetShaderBlendMode(SkeletalBlendMode mode)</code> — 段混合模式 → shader <code>BlendParams.x</code>：0 Normal、1 Additive、2 Multiply、3 Screen（>0.5 时 PS 预乘 rgb×a）。
- <code>public static int NextDynamicCapacity(int required, int current, int minimum = 256)</code> — 高水位容量策略（纯函数，可无头断言）：current 容量已 ≥ required 则不变；否则从 max(current, minimum) 起按 2 倍增长到 ≥ required。 例：required=100,current=0,minimum=256 → 256；required=600,current=256,minimum=256 → 1024。
- <code>public IRenderInfo Render(IRenderable<IRenderer> renderable, GameTime gameTime, IRenderInfo input = null)</code> — 
- <code>public void ResetCumulativeStats()</code> — 
- <code>public static BlendState ResolveBlendState(SkeletalBlendMode mode)</code> — 段混合模式 → BlendState（无头可断言）。Normal 返回既有的 NonPremultiplied（与 P1 同一对象/语义）； Additive/Multiply/Screen 返回自定义静态 BlendState（属性见类内注释：Additive One/One；Multiply DestColor/InvSrcAlpha；Screen One/InvSrcColor； alpha 通道 Additive One/One、其余 One/InvSrcAlpha）。未知枚举 → Normal。
- <code>public static void ResolveViewProjection(IRenderInfo input, bool applyCameraTransform, int viewportWidth, int viewportHeight, out Matrix view, out Matrix projection)</code> — 解析本批使用的 View/Projection（纯函数，可无头断言）： 当 <code>applyCameraTransform</code> 为 true 且 <code>input.Camera != null</code> 时 → 用 input 的 View/Projection； 否则 View = Identity，Projection = Int32)（**不**使用 input.ProjectionMatrix， 因为相机存在但层不应用相机时它仍带相机 Zoom/Ortho）。
- <code>public static bool ShouldUseClipStencil(bool stencilSettingEnabled, DepthFormat currentTargetDepthFormat)</code> — 

<a id="type-skeletalrenderdatabuilder"></a>
### SkeletalRenderDataBuilder

<code>StoneEngine.Skeletal.SkeletalRenderDataBuilder</code> · class

从运行时姿态构建 CPU 装配输入（纯 CPU、无 GPU 调用；可无头断言）。 只读 Skeleton：按 <code>Skeleton.DrawOrder</code>（当前 draw order；默认=setup 顺序，drawOrder 时间轴后为新序）遍历 slot 的当前附件 （<code>slot.CurrentAttachment</code> 联合：RegionAttachment / MeshAttachment）。 - Region：取 LocalVertices（v1 冻结几何 TL/TR/BR/BL）与图集区域/页（UV 原点左上、v 向下）。 - Mesh（P2-A）：用 runtime Vector2}) 填 skeleton 空间世界顶点（已按槽骨/权重骨蒙皮， 不含 Flip/NodeWorld）；UV 直接用 runtime 页归一化 <code>UVs</code>；索引直接用 <code>Triangles</code>；页由 <code>path</code>→<code>Region.PageIndex</code> 决定。 两者共用一个按 draw order 的 SkeletalDrawItem 列表（Mesh 项 IsMesh=true 并指向 <code>MeshItems</code>）， 颜色=attachment×slot×Tint×Opacity、采样器=组件 Filter→页 filter→引擎默认、页纹理引用写入 item（供段键区分图集/页）。

~~~csharp
public static class SkeletalRenderDataBuilder
~~~

#### 方法

- <code>public static SkeletalAssemblyInput BuildAssemblyInput(Skeleton skeleton, SkeletonAtlas atlas, Matrix nodeWorld, bool flipX, bool flipY, Color tint, float opacity, SkeletalFilter filter, IReadOnlyList<Texture2D> pageTextures = null, bool[] pageAvailable = null)</code> — 便捷入口：新建输入并填充（无头测试用）。P1 region-only 夹具行为与输出不变。
- <code>public static int BuildInto(SkeletalAssemblyInput target, Skeleton skeleton, SkeletonAtlas atlas, Matrix nodeWorld, bool flipX, bool flipY, Color tint, float opacity, SkeletalFilter filter, IReadOnlyList<Texture2D> pageTextures = null, bool[] pageAvailable = null)</code> — 把 skeleton 的当前可绘制项（Region 或 Mesh）写入可复用的 target。 返回写入的 draw item 数（可能少于槽数：无附件 / 无 atlas region / 页无效 / mesh 无顶点或无三角形）。
- <code>public static SkeletalSamplerMode ResolveSampler(SkeletalFilter componentFilter, SkeletalFilter pageFilter)</code> — 组件 Filter 优先（Point/Linear 强制）；Inherit 时跟随页 filter（Point/Linear）；页也 Inherit → 引擎默认采样器。 与 25 号方案 §8.3「图集 filter 优先；未指定时跟随引擎默认」一致（组件显式覆盖）。

<a id="type-skeletalrendererinstaller"></a>
### SkeletalRendererInstaller

<code>StoneEngine.Skeletal.SkeletalRendererInstaller</code> · class

SkeletalMeshRenderer 的幂等注册器（双检锁 + try/catch 兜底，对齐 <code>ParticleRendererInstaller</code> / <code>GridRendererInstaller</code> 约定）： 首次有 SkeletonRenderer 挂载/初始化时把唯一一个骨骼渲染器加入 Renderers。

~~~csharp
public static class SkeletalRendererInstaller
~~~

#### 方法

- <code>public static SkeletalMeshRenderer EnsureInstalled(EngineGame game)</code> — 确保骨骼渲染器已注册到渲染管理器并返回它（game 为 null 返回 null）。

<a id="type-skeletalrenderingstats"></a>
### SkeletalRenderingStats

<code>StoneEngine.Skeletal.SkeletalRenderingStats</code> · struct

P4：SkeletalMeshRenderer 的渲染状态/性能统计快照（值类型；由 Stats 返回，可无头读取）。 - <code>LastFrame*</code>：最近一次 BatchRender 的计数（与 renderer 既有 LastFrameSkeletons/Vertices/... 属性一致）。 - 无前缀（Frames/Skeletons/Vertices/Triangles/Segments/DrawCalls/RebuiltMeshes/ClipMaskDraws/AllocatedBytes）： 自构造或 ResetCumulativeStats 起的累计值。 - DynamicBuffer* / Upload* / *Allocations/Reallocations：高水位 DynamicVertexBuffer/DynamicIndexBuffer 的当前容量、 分配/增长次数与 SetData 字节数（诊断/bench：稳态应只有 BufferUploads 增长、Allocations/Reallocations 不增）。 - <code>LastFrameAllocatedBytes</code>：BatchRender 范围内 <code>GC.GetAllocatedBytesForCurrentThread()</code> 差（含 MonoGame 内部/引擎委托； 仅诊断，不是 SKELB05 的 0 B 口径；SKELB05 应只测 Skeleton 内核或复用 BuildInto+AppendSkeleton）。

~~~csharp
public struct SkeletalRenderingStats
~~~

#### 字段

- <code>public long AllocatedBytes</code> — 
- <code>public long BufferUploads</code> — SetData 调用总数（VB + IB）。
- <code>public long ClipMaskDraws</code> — 
- <code>public long DrawCalls</code> — 
- <code>public long DrawUserDrawCalls</code> — 
- <code>public bool DynamicBuffersAvailable</code> — 当前是否持有可用的 DynamicVertexBuffer + DynamicIndexBuffer。
- <code>public long DynamicDrawCalls</code> — 
- <code>public long Frames</code> — 
- <code>public int IndexBufferAllocations</code> — 
- <code>public int IndexBufferBytes</code> — 
- <code>public int IndexBufferCapacity</code> — DynamicIndexBuffer 容量（索引数，16 位索引）。
- <code>public int IndexBufferReallocations</code> — 
- <code>public long LastFrameAllocatedBytes</code> — BatchRender 范围内 GC.GetAllocatedBytesForCurrentThread 差（含引擎 API；仅诊断）。
- <code>public bool LastFrameClipFallback</code> — 
- <code>public int LastFrameClipFallbackSegments</code> — 
- <code>public int LastFrameClipMaskCount</code> — 
- <code>public int LastFrameClipMaskDraws</code> — 
- <code>public int LastFrameClippedSegments</code> — 
- <code>public int LastFrameDrawCalls</code> — 
- <code>public int LastFrameDrawUserCalls</code> — 本帧走旧 DrawUserIndexedPrimitives 回退路径的 draw call 数（无 dynamic buffer 时 = DrawCalls）。
- <code>public int LastFrameDynamicDrawCalls</code> — 本帧经 DynamicVertexBuffer 提交的 draw call 数。
- <code>public int LastFrameInvalidClipRanges</code> — 
- <code>public int LastFrameNestedClipsIgnored</code> — 
- <code>public int LastFrameOversizedMeshItems</code> — 
- <code>public int LastFrameRebuiltMeshes</code> — 
- <code>public int LastFrameSegments</code> — 
- <code>public int LastFrameSkeletons</code> — 
- <code>public int LastFrameSkippedItems</code> — 
- <code>public int LastFrameTriangles</code> — 
- <code>public bool LastFrameUsedDynamicBuffers</code> — 本帧主段是否经 DynamicVertexBuffer/DynamicIndexBuffer 提交。
- <code>public int LastFrameVertices</code> — 
- <code>public long RebuiltMeshes</code> — 
- <code>public long Segments</code> — 
- <code>public long Skeletons</code> — 
- <code>public long Triangles</code> — 
- <code>public long UploadedIndexBytes</code> — 
- <code>public long UploadedVertexBytes</code> — 
- <code>public int VertexBufferAllocations</code> — DynamicVertexBuffer 创建次数（含首次/设备切换/增长）。
- <code>public int VertexBufferBytes</code> — 
- <code>public int VertexBufferCapacity</code> — DynamicVertexBuffer 容量（顶点数）。
- <code>public int VertexBufferReallocations</code> — 因容量不足触发的增长次数（不含首次创建）。
- <code>public long Vertices</code> — 

#### 方法

- <code>public static SkeletalRenderingStats FromFrame(SkeletalFrameBuffer frame, int skeletonCount = 0)</code> — P4 bench（无 GPU）用：由 CPU 装配结果得到单帧统计（计划口径）。<code>LastFrameDrawCalls = frame.SegmentCount</code> （每段 = 一次 Draw 提交；真实 BatchRender 后以 renderer 的 DrawCalls 为准）。ClippedSegments 由段 ClipIndex 统计； ClipMaskDraws/ClipFallback/Dynamic* 等 GPU 专属字段为 0/false。

<a id="type-skeletalsamplermode"></a>
### SkeletalSamplerMode

<code>StoneEngine.Skeletal.SkeletalSamplerMode</code> · enum

采样器选择（段键的一部分）。EngineDefault = 跟随引擎当前默认采样器 （<code>SpriteRenderConfiguration.DefaultSamplerState</code>，默认 PointClamp）；其余为显式钳位采样。

~~~csharp
public enum SkeletalSamplerMode
~~~

| 枚举值 | 值 | 说明 |
|---|---|---|
| EngineDefault | 0 |  |
| PointClamp | 1 |  |
| LinearClamp | 2 |  |

<a id="type-skeletalsegment"></a>
### SkeletalSegment

<code>StoneEngine.Skeletal.SkeletalSegment</code> · struct

一个连续同键绘制段：PageIndex × Blend × Sampler。 只合并**相邻**同键段；段内索引是相对 VertexStart 的 0 基局部索引 （MonoGame DrawUserIndexedPrimitives 规定 16 位索引相对 vertexOffset）。

~~~csharp
public struct SkeletalSegment
~~~

#### 字段

- <code>public SkeletalBlendMode Blend</code> — 
- <code>public int ClipIndex</code> — P3a-2b：所属 clip mask 下标（-1 = 未裁剪）；段键 = Page×Blend×Sampler×ClipIndex（仅相邻同键合并）。
- <code>public int IndexCount</code> — 
- <code>public int IndexStart</code> — 在帧索引数组中的起始下标（即 indexOffset）。
- <code>public int PageIndex</code> — 
- <code>public Texture2D PageTexture</code> — 该段绑定的页纹理（段键含纹理引用身份：不同图集同页索引不合并）。
- <code>public SkeletalSamplerMode Sampler</code> — 
- <code>public int VertexCount</code> — 
- <code>public int VertexStart</code> — 在帧顶点数组中的起始下标（即 DrawUserIndexedPrimitives 的 vertexOffset）。

#### 属性

- <code>public int TriangleCount { get; }</code> — 三角形数 = IndexCount / 3。

<a id="type-skeletalshaderassets"></a>
### SkeletalShaderAssets

<code>StoneEngine.Skeletal.SkeletalShaderAssets</code> · class

内置骨骼着色器资源的发现/加载入口（纯自研；无 Spine/第三方）。 <code>shaders_sources/skeletal.fx</code> 由 <code>tools/StoneEngine.Shaders</code> 的 EngineBuiltin 目标在构建期以 mgfxc 编译为同目录 <code>skeletal.mgfxo</code>，再由 <code>StoneEngine.Skeletal.csproj</code> 的 <code><EmbeddedResource></code> 嵌入（资源名 <code>StoneEngine.Skeletal.shaders_sources.skeletal.mgfxo</code>）。 无头测试可只调 String@) 断言「构建期确实编译并嵌入」，无需 GraphicsDevice。

~~~csharp
public static class SkeletalShaderAssets
~~~

#### 字段

- <code>public const string ParamBlendParams</code> — Effect 参数名：混合模式参数（P3a-1；<code>BlendParams.x</code> = 0 Normal / 1 Additive / 2 Multiply / 3 Screen）。
- <code>public const string ParamMainTex</code> — Effect 参数名：页纹理。
- <code>public const string ParamProjection</code> — Effect 参数名：投影矩阵。
- <code>public const string ParamView</code> — Effect 参数名（必须与 skeletal.fx 的 cbuffer/纹理声明一致）。
- <code>public const string ResourceUri</code> — 嵌入资源 URI（程序集名/清单资源名）。
- <code>public const string TechniqueName</code> — 着色器技术名（单 pass：VS 行向量 View/Projection + 直通 alpha PS）。

#### 方法

- <code>public static Effect TryCreateEffect(GraphicsDevice device, out string error)</code> — 在指定 GraphicsDevice 上构造 Effect（需真实 GPU 设备；无头测试不要调用）。 失败返回 null 并给出原因（不抛异常，由渲染器一次性告警后跳过绘制、保持图层链）。
- <code>public static bool TryLoadBytes(out byte[] bytes, out string error)</code> — 读取嵌入式 skeletal.mgfxo 字节（不创建 GPU 资源；可无头断言）。

<a id="type-skeletalvertex"></a>
### SkeletalVertex

<code>StoneEngine.Skeletal.SkeletalVertex</code> · struct

骨骼网格顶点：位置（世界空间，z=0）+ 直通 alpha 顶点色（light）+ 图集 UV + 双色暗色 DarkColor（P3a-1）。 布局：Position(Vector3)@0、Color@12（COLOR0）、TexCoord(Vector2)@16、DarkColor@24（COLOR1），stride = 28。 Color 是最终 light tint（slot × attachment × 组件 Tint × Opacity，见 SkeletalVertexAssembler.ComposeColor）； DarkColor 是 slot.DarkColor × Tint（白=双色关闭/旧路径；见 SkeletalColorMath.ComposeDarkColor）。

~~~csharp
public struct SkeletalVertex
~~~

#### 构造函数

- <code>public SkeletalVertex()</code> — 
- <code>public SkeletalVertex(Vector3 position, Vector2 texCoord, Color color)</code> — 旧 P1/P2 构造（DarkColor=白 → 旧路径，逐字节不变）。
- <code>public SkeletalVertex(Vector3 position, Vector2 texCoord, Color color, Color darkColor)</code> — P3a-1 构造（含双色暗色）。

#### 字段

- <code>public Color Color</code> — light 顶点色（直通 alpha，配合 PS 输出 tex.rgb * Color.rgb / tex.a * Color.a）。
- <code>public Color DarkColor</code> — 双色暗色（COLOR1）；RGB 全 255（白）= 双色关闭（旧路径）。alpha 不参与着色。默认白。
- <code>public static VertexDeclaration Layout</code> — 手写顶点声明：POSITION0@0、COLOR0@12、TEXCOORD0@16、COLOR1@24（与 skeletal.fx 输入签名一致）。
- <code>public Vector3 Position</code> — 世界空间位置（z = 0）。
- <code>public const int SizeInBytes</code> — 顶点步长（字节）：3*4 + 4 + 2*4 + 4 = 28。
- <code>public Vector2 TexCoord</code> — 图集 UV（原点页左上、+u 右、+v 下）。

#### 属性

- <code>public VertexDeclaration VertexDeclaration { get; }</code> — 

<a id="type-skeletalvertexassembler"></a>
### SkeletalVertexAssembler

<code>StoneEngine.Skeletal.SkeletalVertexAssembler</code> · class

纯 CPU 顶点/索引装配器（无 GPU 依赖，可无头断言）。 P1：每个 Region 绘制项 → 4 顶点（TL,TR,BR,BL）+ 6 索引（TL,TR,BR / TL,BR,BL）； 世界 = <code>v_local * boneWorld * Flip * NodeWorld</code>。 P2-A：<code>SkeletalDrawItem.IsMesh</code> 的项从 MeshItems 取可变顶点网格： 世界顶点已是 skeleton 空间（runtime 已按槽骨/权重骨蒙皮）→ 仅乘 <code>Flip * NodeWorld</code>； 索引 = triangles + 段内 localBase；UV 直接取页归一化值；与 Region 共用段键/相邻合并/65535 拆段。 顶点色 = attachment × slot × 组件 Tint × Opacity（直通 alpha；见 Single)）。 段键 = 页纹理对象身份 × Blend × Sampler；只合并**相邻**同键段，且单段顶点数 ≤ 65535。 段内索引为 0 基局部索引（相对段的 VertexStart，符合 DrawUserIndexedPrimitives 的 vertexOffset 语义）。

~~~csharp
public static class SkeletalVertexAssembler
~~~

#### 字段

- <code>public const int IndicesPerRegion</code> — 每个 Region 的索引数（2 个三角形）。
- <code>public const int MaxVerticesPerSegment</code> — 16 位索引可覆盖的单段最大顶点数。
- <code>public const int VerticesPerRegion</code> — 每个 Region 的顶点数（TL,TR,BR,BL）。

#### 方法

- <code>public static void AppendSkeleton(SkeletalFrameBuffer buffer, SkeletalAssemblyInput input)</code> — 把一个骨架的绘制项追加到帧缓冲（按 draw order；可与前一骨架的末段合并）。 只读 input；不修改任何姿态。
- <code>public static SkeletalFrameBuffer Build(SkeletalAssemblyInput input)</code> — 便捷入口：为单个骨架输入新建一个缓冲并装配（测试用；逐帧路径请复用 SkeletalFrameBuffer）。
- <code>public static Color ComposeColor(Color attachmentColor, Color slotColor, Color tint, float opacity)</code> — 最终顶点色（直通 alpha）：<code>c = attachment × slot × tint</code>，再 <code>c.A = round(c.A × clamp(opacity))</code>。 RGB/Alpha 的 8 位乘法用四舍五入 <code>(a*b + 127) / 255</code>（确定性；便于无头断言）。 默认 slot/attachment/tint 均为白、opacity=1 → 白色 (255,255,255,255)。

<a id="type-skeletonrenderer"></a>
### SkeletonRenderer

<code>StoneEngine.Skeletal.SkeletonRenderer</code> · class

骨骼动画组件：把共享 SkeletonData 实例化为每实体 SkeletalAnimationState + Skeleton， 由节点更新链推进时间/姿态；渲染由 SkeletalMeshRenderer 只读 Skeleton 完成。 P1：单轨播放、Region 渲染、事件队列派发；多轨混合/约束/蒙皮等在后续阶段。P1 不接入任何 Spine/第三方运行时。

~~~csharp
public sealed class SkeletonRenderer
~~~

#### 构造函数

- <code>public SkeletonRenderer()</code> — 

#### 属性

- <code>public SkeletalAnimationState AnimationState { get; }</code> — 每实体单轨动画状态；未绑定为 null。
- <code>public SkeletonAtlas Atlas { get; }</code> — 已绑定的图集数据；未绑定为 null。
- <code>public bool AutoPlay { get; set; }</code> — 是否自动播放初始动画（InitialAnimation 非空时）。
- <code>public string CurrentClipName { get; }</code> — 宿主视图：track 0 当前剪辑名（空条目/无 current → null）。
- <code>public SkeletonData Data { get; }</code> — 已绑定的不可变骨骼数据；未绑定为 null。
- <code>public float EffectiveTimeScale { get; }</code> — 节点更新链最近一次通知的累计有效时间缩放（仅诊断；GameTime 已按它缩放，不得二次相乘）。
- <code>public SkeletalFilter Filter { get; set; }</code> — 纹理采样过滤（继承图集 / Point / Linear）。
- <code>public bool FlipX { get; set; }</code> — 水平翻转（绕节点原点镜像，组合顺序见 SkeletalVertexAssembler）。
- <code>public bool FlipY { get; set; }</code> — 垂直翻转（绕节点原点镜像）。
- <code>public string InitialAnimation { get; set; }</code> — 初始动画名（AutoPlay 时使用；空 = 不自动播放）。
- <code>public bool IsBound { get; }</code> — 是否已绑定骨骼数据。
- <code>public bool IsFading { get; }</code> — 宿主视图：track 0 是否正处于交叉淡化入场（MixingFrom 仍有效）。
- <code>public bool IsPlaying { get; }</code> — 宿主视图：track 0 是否在播（有非空 current 且 once 未播完）。
- <code>public bool IsReady { get; }</code> — 宿主视图：已绑定 SkeletonData / Skeleton / AnimationState（未绑定 → 状态机把应用挂起，稍后重试）。
- <code>public bool Loop { get; set; }</code> — 初始动画/显式 Play 默认是否循环。
- <code>public PivotPreset Anchor { get; set; }</code> — **锚点预设（沿用 Sprite 的 `StoneEngine.Rendering.Sprites.PivotPreset` 枚举；2026-12-20）**：TopLeft…BottomRight/Custom，按**锚点在内容上的位置**映射（TopRight=右上角→Pivot=(1,0)；BottomCenter=下边中点→(0.5,1)）。注意 Sprite 自身是“内容方向”反向映射，SkeletonRenderer 只复用枚举与 0..1 交互、不复用反向映射。选预设写入对应 Pivot，选 Custom 保留当前 Pivot。
- <code>public Vector2 Pivot { get; set; }</code> — **轴心（0.0–1.0 归一化；按 skeleton setup 内容 AABB）**：X 0=左→1=右、Y 0=上→1=下（Y 向下）；与 Anchor 双向 SyncProperties；仅在 Anchor==Custom 时显示/可编辑（与 Sprite 相同）；setter 夹紧到 [0,1]；未显式设置时默认=旧行为（skeleton root）。
- <code>public Vector2 AnchorPoint { get; }</code> — 由 <code>Pivot</code> 解析的 skeleton 局部像素锚点：<code>setupAABB.X + Pivot.X*W, setupAABB.Y + Pivot.Y*H</code>；渲染/DebugDraw 用它做 <code>(v − AnchorPoint) × Flip × NodeWorld</code>。
- <code>public bool TryGetLocalPickBounds(out RectangleF bounds)</code> — 当前姿态可绘制 region/mesh 的 skeleton 本地 AABB（供编辑器框选）。
- <code>public bool TryGetWorldPickBounds(out Vector2 min, out Vector2 max)</code> — 当前姿态内容的世界 AABB（含 AnchorPoint/Flip/NodeWorld）；<code>ScenePicker</code> 按此包围盒选中，<code>EditorOverlay</code> 选中框同源。
- <code>public bool ManualTick { get; set; }</code> — 为 true 时 GameTime) 不自动推进；由调用方手动 Single)（编辑器预览）。
- <code>public string MaterialShader { get; set; }</code> — 可选自定义着色器资源名（空 = 模块内置；P3 接线）。
- <code>public float NormalizedTime { get; }</code> — 宿主视图：track 0 当前剪辑归一化进度 [0,1]（loop 取当前圈 LocalTime；once 可到 1）。无剪辑/时长 0 → 0。
- <code>public float Opacity { get; set; }</code> — 整体不透明度（0..1；只乘最终 alpha）。
- <code>public IReadOnlyList<Texture2D> PageTextures { get; }</code> — 按 Atlas 页顺序持有的纹理页引用（缺页为 null；释放在 UnloadContentCore/换绑）。
- <code>public bool PhysicsInterpolation { get; set; }</code> — P4 可选 Physics 渲染插值（默认 false）：开启后 Advance 以累加器占比 alpha 在上一/当前固定步间插值写回。
- <code>public float PlaybackSpeed { get; set; }</code> — 宿主视图：写/读 track 0 当前条目的 TimeScale（无 current 时保留最近写入值，在下次 Play/CrossFade 后生效于新条目）。
- <code>public Skeleton Skeleton { get; }</code> — 每实体姿态实例（渲染器只读）；未绑定为 null。
- <code>public string SkeletonAsset { get; set; }</code> — 骨骼资产名（<code>.skel</code>，Content 相对路径去扩展名）。修改后由 Binder / 编辑器重绑。
- <code>public string SkinName { get; set; }</code> — 皮肤名；P1 仅支持 default（其他值告警并忽略）。
- <code>public float TimeScale { get; set; }</code> — 组件级播放速率倍率（乘到 effective dt；节点 TimeScale 已由引擎乘入 GameTime，不再二次相乘）。
- <code>public Color Tint { get; set; }</code> — 整体着色（乘到顶点颜色）。
- <code>public int UpdateOrder { get; set; }</code> — 组件逐帧更新顺序（数值越小越先执行；与动画时间轴/约束 updateOrder 不同义）。

#### 方法

- <code>public SkeletonTrackEntry AddAnimation(string animationName, float delay = 0, bool loop = true, float mixDuration = 0)</code> — 0 号轨在当前条目后追加动画（delay 秒、是否循环、可选交叉淡化时长）。
- <code>public SkeletonTrackEntry AddAnimation(int trackIndex, string animationName, float delay = 0, bool loop = true, float mixDuration = 0)</code> — 指定轨在当前条目后追加动画（P2-C2；delay 秒、是否循环、可选交叉淡化时长）。
- <code>public void ApplyPose()</code> — 
- <code>public bool BindData(SkeletonData data, SkeletonAtlas atlas = null)</code> — 直接写入已装载的数据（编辑期/测试用；不通过资源管理器，故不持有引用计数）。 传入 null 清空；非空时创建新的 Skeleton 与状态机，并按 AutoPlay 启动。
- <code>public bool BindFromResource(IResourceManager rm, List<string> warnings = null)</code> — 按 SkeletonAsset 装载：SkeletonData → SkeletonAtlas → 逐页 Texture2D； 成功后创建 Skeleton/状态机并按 AutoPlay 启动。同一资产重复绑定幂等；失败保留旧绑定并告警。
- <code>public Vector2 BoneToWorld(string boneName, Vector2 localPoint)</code> — 把指定骨骼局部坐标点变换到骨架世界坐标（找不到骨骼时原样返回）。
- <code>public void ClearTrack()</code> — 
- <code>public void ClearTrack(int trackIndex)</code> — 清空指定轨道并应用姿态（P2-C2）。
- <code>public void ClearTracks()</code> — 
- <code>public SkeletonTrackEntry CrossFade(string animationName, float duration = 0)</code> — 0 号轨交叉淡化到指定动画；duration 秒内从当前姿态混合到新动画（P2-C2）。
- <code>public Bone FindBone(string name)</code> — 按名查骨骼；未绑定或不存在返回 null。
- <code>public bool HasClip(string clipName)</code> — 宿主视图：骨骼数据里是否存在指定动画。
- <code>public void Mount(Node node)</code> — 挂载时订阅所属节点组件集合的 Removed 事件（Node.RemoveComponent 不保证调用 UnloadContentCore/Disposing）。
- <code>public SkeletonTrackEntry Play(string animationName, bool loop = true)</code> — 立即播放指定动画（0 号轨；清空该轨队列）。动画不存在返回 null 并告警。
- <code>public SkeletonTrackEntry Play(int trackIndex, string animationName, bool loop = true, float mixDuration = 0)</code> — 在指定轨立即播放（可选交叉淡化时长；P2-C2）。
- <code>public bool Rebind(IResourceManager rm, string assetName, List<string> warnings = null)</code> — 换绑到新的骨骼资产（等价于更新 SkeletonAsset 后重新按资源管理器绑定）。
- <code>public void Seek(double time)</code> — 不触发事件地定位 0 号轨当前动画时间并应用姿态。
- <code>public void Seek(int trackIndex, double time)</code> — 不触发事件地定位指定轨当前动画时间并应用姿态（P2-C2）。
- <code>public SkeletonTrackEntry SetAnimation(string animationName, bool loop = true)</code> — Boolean) 的别名（0 号轨）。
- <code>public bool SetAttachment(string slotName, string attachmentName)</code> — 设置指定插槽的附件（null/空清空）；插槽不存在返回 false。
- <code>public bool SetSkin(string skinName)</code> — 切换皮肤（活动 skin 优先、default 回退）；未知皮肤返回 false 且不改当前皮肤。
- <code>public bool SetSlotColor(string slotName, Color color)</code> — 设置指定插槽的 RGBA tint；插槽不存在返回 false。
- <code>public bool TryBoneToWorld(string boneName, Vector2 localPoint, out Vector2 worldPoint)</code> — 把指定骨骼局部坐标点变换到骨架世界坐标；骨骼不存在返回 false。
- <code>public void Update(float dt)</code> — 手动步进（ManualTick 或脚本）；dt 秒按组件 TimeScale 缩放。

#### 事件

- <code>public event Action<string> ClipCompleted</code> — 非循环剪辑播放到末尾（once）；参数 = 剪辑名。
- <code>public event Action<string, AnimationEvent> ClipEventTriggered</code> — 命名动画事件被派发（与 EventTriggered 同点；参数 = track0 当前剪辑名, 事件）。
- <code>public event Action<string> ClipLoopCompleted</code> — 循环剪辑完成一圈（TrackTime 跨过 duration 的整数倍）；参数 = 剪辑名。
- <code>public event Action<string> ClipStarted</code> — 剪辑开始（首次播放/重播/交叉淡化入场/队列接替，含同名重播）；参数 = 剪辑名。
- <code>public event Action<SkeletonEvent> EventTriggered</code> — 由组件在 Update 末尾派发完骨骼事件后触发（供脚本/调试监听；事件帧不纳入 0 分配断言）。
- <code>public event EventHandler<EventArgs> UpdateOrderChanged</code> — UpdateOrder 变化时触发（与引擎可更新组件约定一致）。

## 模块 / 场景绑定 / 存档

<a id="type-sceneskeletonbinder"></a>
### SceneSkeletonBinder

<code>StoneEngine.SceneAssets.SceneSkeletonBinder</code> · class

按 SkeletonAsset 做场景骨骼绑定：遍历场景节点，把带 <code>SkeletonAsset</code> 的 SkeletonRenderer 经 IResourceManager 装载 SkeletonData/SkeletonAtlas 并写入组件。 本类位于 <code>StoneEngine.Skeletal</code> 程序集，但**保留 <code>StoneEngine.SceneAssets</code> 命名空间** （与 Animation/Video 模块的 binder 一致）：<code>SceneAssetScene</code> 不静态引用可选模块， 由 String})（Player/运行时）或编辑器 <code>EditorScene</code> 显式调用。P0 仅做资产装载与占位数据绑定；P1 起再装载纹理页并建立 Skeleton 实例。

~~~csharp
public static class SceneSkeletonBinder
~~~

#### 方法

- <code>public static void Bind(EngineGame game, Scene scene, List<string> warnings = null)</code> — 绑定场景中全部 SkeletonRenderer 的 SkeletonAsset（重复调用幂等）。
- <code>public static bool BindOne(IResourceManager rm, SkeletonRenderer renderer, List<string> warnings = null)</code> — 为单个 SkeletonRenderer 按 SkeletonAsset 装载并绑定（资产名为空返回 false）。

<a id="type-skeletalenginemodule"></a>
### SkeletalEngineModule

<code>StoneEngine.Skeletal.SkeletalEngineModule</code> · class

骨骼动画可选模块（<code>skeletal</code>，L2，依赖 <code>animation</code>）的运行时生命周期实现。 IResourceManager)：登记 <code>SkeletonData</code>/<code>SkeletonAtlas</code> 清单别名与加载器；String})：场景装配后由 SceneSkeletonBinder 绑定带 <code>SkeletonAsset</code> 的组件；逐帧推进由 SkeletonRenderer 经节点更新链完成（P1 起有实际姿态计算，P0 为空）。

~~~csharp
public sealed class SkeletalEngineModule
~~~

#### 构造函数

- <code>public SkeletalEngineModule()</code> — 

#### 属性

- <code>public string Id { get; }</code> — 
- <code>public int Order { get; }</code> — 

#### 方法

- <code>public void OnResourceManagerInitializing(IResourceManager resources)</code> — 
- <code>public void OnSceneInitialized(EngineGame game, Scene scene, bool isRootScene, List<string> warnings)</code> — 

<a id="type-skeletalmodulebootstrap"></a>
### SkeletalModuleBootstrap

<code>StoneEngine.Skeletal.SkeletalModuleBootstrap</code> · class

显式保证骨骼模块初始化器已运行。编辑器/全量宿主在资源管理器初始化之前调用， 可确保 assets.json 的 SkeletonData / SkeletonAtlas 别名在首次清单解析前就位。

~~~csharp
public static class SkeletalModuleBootstrap
~~~

#### 方法

- <code>public static void EnsureRegistered()</code> — 

<a id="type-skeletalsaveregistration"></a>
### SkeletalSaveRegistration

<code>StoneEngine.Skeletal.Save.SkeletalSaveRegistration</code> · class

Skeletal 模块的存档参与者清单（P3a-1）。 分层说明：Skeletal 属 L2，不反向引用 <code>StoneEngine.Save</code>；本入口只产出参与者实例， 实际登记由上层（<code>SaveSystemInitializer</code>）与 <code>Scaffold verify-save</code> 完成。

~~~csharp
public static class SkeletalSaveRegistration
~~~

#### 方法

- <code>public static IEnumerable<ISaveParticipant> CreateParticipants()</code> — 

<a id="type-skeletonrenderersaveparticipant"></a>
### SkeletonRendererSaveParticipant

<code>StoneEngine.Skeletal.Save.SkeletonRendererSaveParticipant</code> · class

SkeletonRenderer 存档参与者（无状态单例；P3a-1）。 持久化策略：只保存运行时覆盖态，不保存资源内容： <code>SkeletonAsset</code> 资源名、<code>SkinName</code>；轨道 0..15 中非空 current 的：动画名、TrackTime、Loop、TimeScale； 不保存 Next 队列、MixingFrom/MixTime/MixDuration、Alpha、Blend、四阈值（读档落到目标时间；不保留交叉淡化中间态）；插槽覆盖：与 setup（SlotData）逐项比较，仅保存差异 —— 附件名（含清空）、Color、DarkColor。 不保存 SkeletonData / Atlas / 纹理（资源按名重新装载）；不保存 Layer/Order/Depth/Visible（场景属性）。 SaveOrder=170：位于 Animation 模块（160–163）之后、Triggers（170/171）附近；读取时 先恢复轨道，再 ApplyPose()，最后套用插槽覆盖（ApplyPose 会把姿态重置到 setup 再按动画求值， 故覆盖必须在 ApplyPose 之后写，写后不再 ApplyPose）。 未绑定/无 Data：保存时只写资产名/皮肤名 + 空轨道/空覆盖（不抛）；读档时若未绑定， 先尝试经 IResourceManager 按存档资产名 String})； 无法获取资源管理器或换绑失败时记 String) 并安全跳过（不抛、不清空已有绑定）。

~~~csharp
public sealed class SkeletonRendererSaveParticipant
~~~

#### 构造函数

- <code>public SkeletonRendererSaveParticipant()</code> — 

#### 字段

- <code>public const string Key</code> — 类型键（稳定；示例 <code>Skeletal.SkeletonRenderer</code>）。

#### 属性

- <code>public int SaveOrder { get; }</code> — 
- <code>public string SaveTypeKey { get; }</code> — 
- <code>public Type TargetType { get; }</code> — 

#### 方法

- <code>public void OnLoad(object target, ISaveReader reader, SaveContext context)</code> — 
- <code>public void OnSave(object target, ISaveWriter writer, SaveContext context)</code> — 

