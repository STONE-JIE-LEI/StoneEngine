# 29. Spine 二进制 `.skel` 导入与版本选择（4.0 / 4.1 / 4.2 / 4.3 基础子集）

> 决策：**只为播放负责，不做骨骼动画编辑器**。不实现 `.spine` 工程文件解析；不再要求用户导出 Spine JSON 或维护「StoneEngine 专属 `.skel`」；**Spine 二进制 `.skel`（+ `.atlas` + PNG）+ 导入时版本选择**作为用户入口。
> 运行时的归一化数据模型仍保留（`SkeletonData`）；Stone `.skel` JSON / `.skelb` 仅作为**内部缓存 / 旧测试兼容**，不是用户需要编辑或手动维护的格式。

## 1. 支持的输入

| 输入 | 状态 | 说明 |
|---|---|---|
| Spine **4.0 / 4.1 / 4.2** 二进制 `.skel` + `.atlas` | ✅ | 导入时选择对应版本；`SpineImport` 自动识别二进制并按版本分支解析；转成现有 `SpineJsonImporter` 可接受的 JSON，再生成内部缓存 |
| Spine 4.3 二进制 `.skel` | ✅ 基础子集 + IK/Path（2026-12-21） | 无约束骨架：spineboy-ess-4.3 → PASS（18 骨/20 槽/8 动画，skipped=0）；**4.3 统一 IK（type=0，含 scaleYMode=volume 与 IK 属性时间轴）、Path（type=1，含 position/spacing/mix 时间轴）、Physics（type=3，映射 Stone 单骨弹簧子集）与 Transform canonical 子集（type=2，同属性 1:1 From→To、scale=1）已支持**（自编样本 P4V17i/j/l/m/n）。4.3 Transform 高级 From/To（跨属性/多 To/scale≠1/clamp 范围/分离 local）、Slider 统一约束、slider/sequence 时间轴、drawOrderFolder 仍明确报/跳过；**4.3 附件 deform 时间轴（default 皮肤，含加权 2I）与 Physics 属性时间轴已支持**（§5.14–§5.16）；见 §5.6–§5.8、§5.11–§5.14 |
| Spine 4.x JSON（4.0–4.3 子集）+ `.atlas` | ✅ 兼容保留 | 旧流程不变；4.3 JSON 仍可导入 |
| `.spine` | ❌ 不支持 | Spine 编辑器工程文件；本引擎不提供骨骼编辑，也不解析工程文件 |
| Stone 内部 `.skel` JSON / `.skelb` | 内部/兼容 | 导入产物（`Content/Skeletal/*.skel`）与旧测试夹具；不作为用户格式宣传 |

## 2. 用户流程（Editor）与版本选择

1. 在 Spine 里导出 **Binary** 数据：得到 `.skel` + `.atlas` + 页 PNG；`.spine` 工程文件不用交给引擎。
2. Editor：**资产 → 导入 Spine 数据…** → 弹出 **「选择 Spine 版本」** 对话框（4.0 / 4.1 / 4.2 / 4.3）。
3. 选择版本后选 `.skel`（或旧的 `.json`）→ 选 `.atlas`。
4. 工具按所选版本做**文件头校验**并解析；输出 **`Content/Skeletal/<stem>.skel` + `<stem>_atlas.skatlas`**（内部缓存；atlas 不再与骨骼同名）；Spine 源文件保持原位、不被覆盖/删除。
5. 刷新资产目录后按既有流程使用（骨骼预览、`SkeletonRenderer`、状态机等）。

- 版本选择为 **ImGui modal**（不是 WinForms Form，避免帧内嵌套消息循环断言）。默认 4.2；`4.3` 项标注「JSON / 二进制基础子集」。选 4.3 后二进制 `.skel` 支持无约束骨架（spineboy-ess-4.3）与 **IK / Path 约束**；其它 4.3 统一约束明确报 `UNSUPPORTED_BINARY_FEATURE`；4.3 JSON 旧路径仍可用。
- 版本号实际权威来源是 `.skel` 文件头（如 `4.2.22` / `4.1.17` / `4.0.64`）；对话框选择值作为**预期版本**传给 `--spine-version`，不一致直接 `SPINE_VERSION_MISMATCH`，避免用户选错后静默用错解析器。CLI 不传 `--spine-version` 时按文件头自动识别。
- 二进制输入无论源文件是否位于 Content 内，产物统一写 `Content/Skeletal/`；重名自动 `_2`… 不覆盖。
- `AssetCatalog` 会跳过 Content 内的 **原始 Spine 二进制 `.skel`**（它不是 Stone 运行时资产，避免被当成坏骨骼）；导入后使用生成的缓存资产。
- 二进制导入默认走 **best-effort**（真实导出可能含未支持项；严格模式会整体失败）；跳过项会记录在转换报告/日志中。JSON 旧流程仍保持严格语义。
- **atlas 选择不再无条件弹窗**：选完 `.json/.skel` 后，`SpineImportLauncher.FindAtlasCandidates` 查同目录 `.atlas` 候选——恰好 1 个 → 自动使用；0 个 → 跳过（`.json` 可无图集导入）；>1 个才弹选择对话框（同名 stem 排最前）。
- 页 PNG 仍不自动拷贝（沿用现有 `SpineImport` 行为）：按 `.skatlas` 页资源名放到对应 Content 路径。

### 2.1 版本选择 UI 的崩溃修复（2026-12-20）

- 初版用 WinForms `Form` 在 ImGui 菜单回调里模态弹出 → 嵌套消息循环导致 IMGUI 原生断言（`FrameCount == FrameCountEnded` / "Forgot to call Render() or EndFrame()"）。
- 现改为 **ImGui modal**：菜单只设请求 flag → 下一帧根作用域 `OpenPopup("选择 Spine 版本")` → `DrawSpineImportVersionModal()` 用 `BeginPopupModal/Combo` 选择版本；点「选择文件…」后才走既有 WinForms `OpenFileDialog`（与旧导入一致）。不在 ImGui 帧内创建 WinForms `Form`。
- 取证参数 `--spine-import-version-shot`（启动即请求该 modal）；截图：`templates/SpineSombreroDemo/evidence/spine-version-modal.png`。`--smoke=200` 实屏绘制 77 帧无断言后正常截屏。

## 3. CLI

```powershell
StoneEngine.SpineImport --spine <input.skel|input.json> --out <output.skel> \
    [--spine-version <4.0|4.1|4.2|4.3>] \
    [--atlas <input.atlas> --out-atlas <output.skatlas>] [--best-effort | --strict] [--report <file>]
```

`--spine` 自动检测：JSON 文本走原 `SpineJsonImporter`；二进制走 `SpineBinaryToJson` → 同一 `SpineJsonImporter`（读回校验、相同报告）。`--spine-version` 仅接受 `4.0/4.1/4.2/4.3`；省略时按文件头自动识别。退出码与 `--strict/--best-effort` 语义不变。

## 4. 架构 / 版本分支

```text
Spine 4.0 / 4.1 / 4.2 binary .skel   （文件头 version 校验）
        │  SpineBinaryToJson（自研二进制 reader；_minor 分支）
        ▼
SpineJsonImporter（既有 Y 镜像/版本/字段校验/输出 Stone .skel）
        ▼
SkeletonJsonReader.Parse 读回校验 → internal Stone .skel + .skatlas
```

- 4.0/4.1 与 4.2 的二进制差异已做版本分支：无 `referenceScale`、骨继承为 `transformMode` varint、IK/transform 数据无 flag 压缩、无 physics 数据段、附件旧格式（4.0 无 sequence；4.1 sequence 读取但忽略）、skin/event 名走 string ref、4.0 deform 无 timelineType、4.0/4.1 事件时间轴多一个 string 存在 bool、4.0/4.1 IK 时间轴逐帧读 bend/compress/stretch 等。
- 不引入官方 Spine Runtime、不复制/链接第三方二进制解析库；二进制 reader 为自研 C#（参考公开的官方 binary reader 格式布局，未 vendor 官方源码）。
- 后续可把转换移到加载时内存（不再落盘内部 `.skel`）；4.3 非 IK/Path 统一约束与剩余时间轴仍待后续。

## 5. 支持范围（4.0 / 4.1 / 4.2 binary，best-effort 实测）

- **基础**：header/hash/version/x/y/width/height（4.2 另含 referenceScale）/nonessential、string table。
- **骨骼/槽/皮肤/事件**：bones（含 inherit/transformMode、skinRequired）、slots（color/dark/attachment/blend）、default+额外 skins、events 定义与事件时间轴（时间轴内联载荷不保留）。
- **附件**：region、boundingBox（未加权；加权交既有 importer 限制）、mesh（加权/未加权，顶点/UV/三角形/hull）、path、point；**linkedmesh/clipping（2026-12-21 已支持，modern 4.2+）**：二进制读取为官方 JSON，经 importer 映射到 Stone linkedmesh/clipping（legacy 4.0/4.1 格式仍待补）。
- **数据约束**：IK、transform、path（映射到既有 JSON 字段）；physics 数据暂不支持。
- **动画**：slot attachment / rgba / rgb / rgba2 / rgb2 / alpha；bone rotate / translate(X/Y) / scale(X/Y) / shear(X/Y) / inherit（4.2）；IK 与 transform 约束 mix 时间轴（转成 Stone `constraints.<name>.<channel>` 形状）；drawOrder；event；非加权 mesh deform（default 皮肤；4.0/4.1/4.2 分支）。
- **精度/近似（仍待第二批/第三批处理）**：
  - ~~transform 六 mix → Stone 四 mix 近似~~ → **2026-12-20 已精确支持**：`TransformConstraintData.MixX/MixY/MixScaleX/MixScaleY`、`ConstraintMixChannel` 新通道、Solver 独立混合；负 mix（[-1,1]）不再截断 0；二进制 4.0/4.1/4.2 的六 mix 数据与六通道时间轴按值输出（`mixRotate/mixX/mixY/mixScaleX/mixScaleY/mixShearY`）。旧四 mix 仍兼容（新通道继承旧 translateMix/scaleMix）。
  - Spine 负 mix（如 `translateMix=-1`）Stone 暂不支持 → 截断到 0（警告）。
  - 4.0–4.2 的 IK 时间轴只保留 `mix`（softness 动画警告近似）；**4.3 IK 时间轴已支持 `mix`/`softness`/`bendPositive`/`compress`/`stretch` 五通道**（见 §5.11）。
  - path/physics 约束时间轴、physics 数据、legacy 二进制 linkedmesh/clipping 等仍按 best-effort 跳过；加权 deform、atlas rotate（2026-12-21）已支持。
  - slot color 逐通道 Bezier curve 不同时省略该帧 curve（线性近似，警告）；4.1 sequence 读取后忽略（警告）。

### 5.1 官方 Spine 4.2 JSON 的 best-effort 导入（legacy42，2026-12-20）

- 用户样例：`templates/SpineSombreroDemo/assets_src/free/Bone2D-legacy42/legacy42.json`（官方 Spine 4.2.43 JSON，无 atlas）。
- **不是版本不匹配**：`SPINE_VERSION` 正确识别 4.2.43；失败原因是官方 JSON 含 importer 窄子集未接受的字段/形状。
- Editor 的 JSON 导入现已与二进制一致默认 **best-effort**（CLI 默认仍 strict）；不支持项记 SKIPPED，不再整体失败。
- 本轮为 legacy42 顺带修复的阻塞点：
  - 官方 `rgba2`/`rgb2` 的 `light`/`dark` 十六进制关键帧 → 拆成主色 `rgba`/`rgb` 与暗色 `rgba2`/`rgb2` 两条 Stone 时间轴；
  - path 非标准控制点数（legacy42 的 9 / 12 点）→ 按 `lengths` 归一化到 3N+1（警告；可能改变曲线形状）；
  - 事件定义同时含 int/float/string → 投影为至多一个 payload（string>float>int）并警告；
  - 以及此前已加的 `FindAtlasCandidates`：0 候选时不再弹 atlas 对话框、无 atlas 仍可导入。
- 结果（2026-12-21 后）：legacy42 无 atlas → **PASS**，30 骨 / 7 槽 / 2 动画 / 10 约束；`issues: 12 (error=0, skipped=0, warning=8)`；`constraintTimelines=27 / constraintKeyframes=57`；`deformTimelines=2`。**legacy42 已无 error、无 skipped**。已支持：官方六 mix、负 mix、lowercase bone 通道、`rgba2/rgb2 light/dark`、附件 `name`、skin 字段告警、path 归一化、IK 非 mix 属性时间轴、Path position/spacing 时间轴、官方 attachments deform（non-weighted 2V 与 **weighted 2I**）与事件关键帧内联 int/float/string 覆盖。
- 回归测试 `P4V17h` 锁定 legacy42 无 atlas 的 best-effort 成功路径，并断言 tailMesh deform 3 key（offset 归一化/y 取反）与事件关键帧内联载荷覆盖。

### 5.2 约束属性时间轴（IK 非 mix / Path position/spacing，2026-12-21）

- 新 `ConstraintPropertyTimeline`（`ConstraintPropertyChannel`）：`Softness`、`BendPositive`、`Compress`、`Stretch`、`Uniform`、`Position`、`Spacing`。
- Stone schema：`animations.<a>.constraints.<name>.<channel> = [{time,value,curve?}]`；数值通道插值，bool 通道按 key 阶梯生效；`SetToSetupPose` 清空覆盖。
- `ConstraintInstance.GetEffectiveProperty/SetPropertyOverride`；IK solver 读取 effective softness/bend/compress/stretch/uniform，PathSolver 读取 effective position/spacing。
- importer：官方 `ik` 关键帧的 `softness/bendPositive/compress/stretch/uniform` 拆成属性通道；官方 `path.position/spacing` 转换为属性通道。
- 回归：`SKEL47J`（softness 50 @.5；bendPositive true→false 离散使手臂正/负角）、`SKEL47K`（t=.5 pos=.25/spacing=12 与直接改 Data 值等价）。

### 5.3 官方 attachments deform 与事件内联 payload（2026-12-21）

- **官方 deform**：importer 读取 `animations.<a>.attachments.<skin>.<slot>.<attachment>.deform`，把 `vertices` 片段按 `offset`（浮点数组起始下标）补零成完整偏移并做 y 取反，输出 Stone `animations.<a>.deform` 条目。**2026-12-21 加权 deform**：`deformLength=2I`（I=权重影响总数，与权重顺序一致）；超出槽位的尾随值按官方 `arrayCopy` 截断并告警（legacy42 armMesh 20→14）。旧 Stone 加权 deform `2V`（每顶点）仍兼容——reader 按首帧长度自动区分并置 `DeformTimeline.PerInfluence`。
- **事件内联 payload**：`EventKeyframeAllowed` 增加 `int`/`float`/`string`；`ReadEventTimeline` 每 key 以事件定义值为缺省、内联字段覆盖，生成该 key 的 `EventData`。顶层事件定义仍保留“至多一个非默认 payload”的既有校验；importer 仍投影多 payload 的定义。
- legacy42：`tailMesh` 非加权 deform 导入（3 key；offset=2 的 `[-6,1,2,2]` → 完整 `[0,0,-6,-1,2,-2,0,0]`）；`armMesh` weighted deform 导入（2 key，2I=14；首 14 值 `[1,-2,3,-4,0,0,5,-6,7,-8,1,-1,2,-2]`；尾随 6 值告警截断）；事件第二 key `int=3,float=1.5,string="late"` 生效；**skipped=0**。
- 回归：`SKEL16D`（1 顶点 2 影响加权 deform，DeformLength=4=2I，世界顶点==手算）；`P4V17h` 断言 tailMesh 3-key + armMesh 2-key 加权 deform（2I=14）且 `skipped=0`。

### 5.4 linkedmesh / clipping 导入（2026-12-21）

- 官方 JSON：`type:"linkedmesh"` → Stone linkedmesh（`parentSlot=当前 slot`、`parentAttachment=parent`、path/width/height/color；仅 default 父皮肤；`timelines=false` 警告忽略；已知父非 mesh → `LINKEDMESH_PARENT_NOT_MESH` 跳过）。`type:"clipping"` → Stone clipping（`end`→`endSlot`；扁平 vertices → `{x,y}` 并 y 取反；`vertexCount` 校验；加权 clipping → `WEIGHTED_CLIPPING_UNSUPPORTED`）。
- 二进制 modern 4.2+：linkedmesh（path/color/inheritTimelines/skinIndex/parent/width/height）与 clipping（endSlot/weighted vertices/color）读取为官方 JSON；非 default 父皮肤 linkedmesh 跳过；legacy 4.0/4.1 linkedmesh/clipping 仍为 stub。
- 自测：`LC-01..03`（严格 JSON 导入成功；linkedmesh 克隆父 base 3 顶点；clipping y 取反+endSlot）；`UNS-02/07/09/11` 预期更新。
- pro 二进制（spineboy-pro）：**PASS，skipped=0**（atlasRegions 30→40：rotate 90 区域已展开 UV；见 §5.5）。

### 5.5 atlas rotate:90 与页 UV（2026-12-21）

- `SpineAtlasConverter` 接受 `rotate: true/90`，输出 `.skatlas` 的 `rotate: true`（width/height 仍为未旋转尺寸；页面占位按 h×w 校验）；新增 `RegionInfos`（X/Y/Width/Height/PageW/PageH/Rotate）。`rotate:180/270` 仍不支持。
- `SkeletonAtlasParser` 接受 `rotate: true/90`（`AtlasRegion.Rotate=true`；bounds 占位 h×w）；`RegionAttachment`/`SkeletalRenderDataBuilder` 的 region UV 按 rotate 90 映射 TL=(u0,v1)、TR=(u0,v0)、BR=(u1,v0)、BL=(u1,v1)。
- **mesh UV 修复**：官方 mesh `uvs` 为 region 归一化；importer 在提供 `RegionInfos` 时转换为页归一化（rotate90：`pageU=(X+rv·Height)/PageW`、`pageV=(Y+(1−ru)·Width)/PageH`；`(0,0)→(.1,.5)`、`(1,0)→(.1,.2)`、`(1,1)→(.5,.2)`、`(0,1)→(.5,.5)`）；未提供 atlas 元数据时保持原样。
- Editor `SkeletonViewerGeometry` 的 region UV 也支持 rotate 90（无 atlas 附件回退）。
- 自测：AR-01..03（atlas rotate 转换、RegionInfos、mesh UV 旋转映射）；`SPINEIMPORT_SMOKE_PASS 159`。ConsoleVerify：SKEL03G/G2（rotate:true 支持、180 仍拒绝）、SKEL51（RegionAttachment 旋转 UV）→ **PASS 2434**。spineboy-pro：**skipped=0**。

### 5.6 Spine 4.3 二进制基础子集（2026-12-21）

- `SpineBinaryToJson` 接受 4.3 版本（`_minor=3`），适配：4.3 骨骼布局（inherit 在 length 前 + nonessential iconSize/iconRotation/visible）、4.3 非 default 皮肤（bones/constraints 两列表 + slots）、**统一约束：IK=0 已支持**（其它类型报 `UNSUPPORTED_BINARY_FEATURE`）、动画段顺序（path/physics/slider/attachment/deform/sequence/drawOrderFolder 计数；>0 报不支持；支持 drawOrder）、4.3 事件时间轴（event index + 内联 int/float/string）、动画尾部 nonessential color。
- `spineboy-ess-4.3.skel` + `spineboy-4.3.atlas`：**PASS**，18 骨 / 20 槽 / 8 动画 / 1 事件，`issues: 237 (error=0, skipped=0, warning=233)`；与 4.2 essential 计数基线一致（166 boneTimelines、9 attachment、1 slot color、1 drawOrder、3 event keys）。
- `P4V17g` 从“4.3 拒绝”改为“4.3 essentials PASS”（18/20/8/1）；`P4V13c` 标签更新为「JSON / 二进制基础子集」；版本选择 UI 不再标注二进制待支持。
- **§5.7 4.3 IK**：`P4V17i`（自编最小 4.3 IK 二进制 fixture `selfmade_4.3_ik.skel`）→ `constraints[0] type=0` → Stone `ik1`（stretch、mix=1；bendPositive 经 Y 镜像取反）；`arm.ScaleX=1.25`（target 50 > len 40）→ PASS。
- **§5.8 4.3 Path**：`P4V17j`（自编最小 4.3 Path fixture `selfmade_4.3_path.skel`：path 附件 + `path1` + position 时间轴）→ `path1` percent/position=.25/rotateMix=translateMix=1；position timeline 读回为 `ConstraintPropertyTimeline(Position)`，t=.5 → EffectivePosition=.375；PASS。
- 当前已支持：4.3 统一 IK（含 `scaleYMode` none/uniform/volume 与 IK 五通道属性时间轴，§5.7/§5.11）、统一 Path（含 position/spacing/mix 时间轴，§5.8）、统一 Physics 数据（映射到既有 Stone 单骨弹簧子集，§5.12）、**统一 Transform 完整 From/To 通用模型**（§5.13/§5.17）、**附件 deform 时间轴**（default 皮肤，含加权 2I；§5.14/§5.15）、**Physics 属性时间轴**（inertia/strength/damping/mass/wind/gravity + mix）与 **physics reset 时间点**（§5.16/§5.19）、**Slider 约束 + SliderTime/SliderMix 时间轴**（§5.18）；mesh 的 4.3 `timelineSlots` 计数已跳读（非 0 警告）。
- **4.3 sequence 现状**：region/mesh sequence 元数据（count/start/digits/setupIndex）已解析并存 `SequenceData`；sequence 时间轴（mode/index/delay）与按帧选择 atlas region/UV 的渲染仍待后续（sequence timeline 仍按旧路径跳过警告）。
- **4.3 Transform 已知语义/限制**：按 Spine 4.3 一次 apply 语义；非 additive 且 mix<1 时重复 `UpdateWorldTransform` 不重置姿态会累积（需状态机 Apply 重置；P4V17n/r 用单次 Update 验证）。world target 的回写按 `local = world × parent⁻¹` 后 `DecomposeCanonical`（shearX→0）；对非 Normal 继承为近似。

### 5.9 atlas 页 PNG 自动拷贝与预览查找修复（2026-12-21）

- **现象**：导入 `assets_src/free/1797789730333` 后，图集/骨骼正常但预览提示「贴图加载失败：This image format is not supported」。
- **根因**：`SkeletonViewerPanel` 用 `AssetCatalog.Find(page.Name)` 查页纹理，而 `.skel` / `.skatlas` / `.png` 同名时 `Find` 可能先返回 `.skatlas`/`.skel`；`Texture2D.FromStream` 读到非图片文件而报该错。源 PNG 也从未拷贝进 Content。
- **修复**：
  - `AssetCatalog.Find(name, kind)` 按种类查找；预览改为 `Find(atlasName, SkeletonAtlas)` / `Find(page.Name, Texture)`，再走 `FindAtlasPath`/`FindPageTexturePath` 回退。
  - `SpineImport` 导入成功后自动把 atlas 页 PNG 从 atlas 源目录拷贝到输出 `.skatlas` 同目录（`<页 basename>.png`）；缺失 → `PAGE_TEXTURE_MISSING` 警告；拷贝失败 → `PAGE_TEXTURE_COPY_FAILED`。
  - 已为当前工程补拷 `Data/Content/Skeletal/1797789730333.png`（源 PNG 2048×2000 RGBA，Pillow 解码通过）。
- 回归：`P4V17k`（默认命名冲突避让 + 页 PNG 自动拷贝：`spineboy.skel` / `spineboy_atlas.skatlas` / page `spineboy_tex` → `spineboy_tex.png`；`skeleton.atlas=spineboy_atlas`；`pageTexturesCopied=1`）→ PASS；ConsoleVerify **PASS 2452 / FAIL 5**、P4V 51/51。

### 5.10 资源同名冲突修复与命名避让（2026-12-21）

- **现象**：预览已恢复，但场景里的 `SkeletonRenderer` 装载失败：`资产 'Skeletal/1797789730333' 注册类型为 SkeletonData，与请求的 SkeletonAtlas 不符`。
- **根因**：旧导入默认把 `.skel`、`.skatlas`、`.png` 都命名为同 stem；`ResourceManager` 全局 name 单键 + 类型校验，`skeleton.atlas`/页名与骨骼同名 → `Load<SkeletonAtlas>` / `Load<Texture2D>` 类型冲突。
- **修复**：
  - 默认 atlas 输出改 `<stem>_atlas.skatlas`（`SpineImportLauncher.ResolveOutputs`）；`skeleton.atlas` 由 outAtlas 推导为 `<stem>_atlas`。
  - 页资源名与骨骼 basename 相同时追加 `_tex`（`SpineAtlasConverter.Convert(..., skeletonBaseName)`；Program 传 outSkel basename）；PNG 自动拷贝到对应 `<stem>_tex.png`。
  - 当前 1797789730333 资源已迁移：`1797789730333_atlas.skatlas`（page `Skeletal/1797789730333_tex`）、`1797789730333_tex.png`、`skel.atlas=Skeletal/1797789730333_atlas`；manifest 三条名称唯一（SkeletonData / SkeletonAtlas / Texture2D）。
  - 旧的同 stem `.skatlas`/`.png` 资产需重新导入或按上述方式改名；同名冲突仍按 25A §2 命名约定禁止。
- 测试：`P4V14` / `P4V14b`（`<stem>_atlas.skatlas`）；`P4V17k`（默认同 stem 时 `_atlas`/`_tex` 避让 + 页 PNG 自动拷贝）；ConsoleVerify **PASS 2452 / FAIL 5**、P4V 51/51。

### 5.11 4.3 IK `scaleYMode=volume` 与 IK 属性时间轴（2026-12-21）

- **运行时**：`IkConstraintData.ScaleYMode`（`IkScaleYMode`: None/Uniform/Volume）；旧 `uniform:true` 等价 Uniform。`ConstraintSolver` 在 IK stretch/compress 处统一调用 `ApplyIkScaleY`：Uniform 乘同一 kEff；Volume 用 Spine 4.3 公式 `ScaleY /= (s < 0.7 ? 0.25 + 0.642857*s : s)`。`IkConstraintInstance.EffectiveScaleYMode` 读静态 Data；同时修正 2 骨/compress 分支误用静态 `d.Stretch/Compress/Uniform/Softness` 的问题，全部走 effective 属性。
- **JSON 读入**：`ik.constraints` 新增可选 `scaleYMode`：接受 `none/uniform/volume` 或 `0/1/2`；JSON 导入器透传，Engine Reader 校验并构造。旧 `uniform` 兼容保留。
- **4.3 二进制**：`ReadIkConstraint43` 输出 `scaleYMode`（不再把 volume 降级/告警）；`ReadIkTimelineGroup` 对 4.3 输出 5 条通道：`mix`、`softness`、`bendPositive`、`compress`、`stretch`（bend 按 Y 镜像转为 Stone 空间；softness 曲线用独立第 2 条 curve）。4.0–4.2 仍保持只转 mix。
- **测试**：`SKEL19V`（1 骨 volume stretch k=2 → ScaleX=2/ScaleY=.5；compress k=.5 → .5/1.75；字符串 uniform 等价）；`P4V17l`（自编 `selfmade_4.3_ik_timeline.skel`：ik1 stretch + volume → arm 1.25/.8；5 条约束时间轴；t=0 soft=2/bend=false/compress=true/stretch=true，t=1 soft=4/bend=true/compress=false/stretch=true）。
- 结果：ConsoleVerify **PASS 2452 / FAIL 5**、P4V 51/51、self-test 159、Editor build 0 error。

### 5.12 4.3 Physics 约束数据（2026-12-21）

- `SpineBinaryToJson` 读取 4.3 统一约束 type=3 → 旧 `physics[]`：`bone`；flag 可选 `x/y/rotate/scaleX/shearX`（0..1 影响系数；缺省 0）、`limit`（缺省 5000）、`fps`（`step=1/fps` → 整数 fps，Stone 固定 120Hz 仍 Info 忽略）、`inertia/strength/damping`、`massInverse`→`mass`、`wind/gravity` 标量→Stone 向量 [v,0]。
- **scaleX 符号 encoding**：4.3 用负数编码 scaleYMode；读取时解码（<-2 → Volume，<0 → Uniform）并还原 scaleX 值；Stone 无 scaleY 物理通道 → 警告按普通 scaleX 导入。`*Global` 时间轴开关忽略并警告；`skinRequired` → `skin:true`。
- **已知近似**：Stone 物理是自研单骨弹簧子集（非 Spine 4.2/4.3 逐比特）；4.3 通道影响系数若为 (0,1) 分数 → 旧 JSON 导入器 `PHYSICS_CHANNEL_INFLUENCE_UNSUPPORTED`（best-effort 按 >0 启用通道、skipped 报告）；`channels > 0` 且为 1 时 skipped=0。
- **测试**：自编 `selfmade_4.3_physics.skel`（2 骨；ph1 bone=swing；5 通道、strength80/damping.6/inertia.8/mass2.5/mix.5/limit1000/wind3/gravity9.8；scaleX=-2 编码 uniform+1）→ `P4V17m` PASS：`PhysicsConstraintData` 字段一致、scaleX 模式警告、skipped=0。
- 结果：ConsoleVerify **PASS 2452 / FAIL 5**、P4V 51/51、self-test 159。

### 5.13 4.3 Transform canonical From→To 子集（2026-12-21）

- `SpineBinaryToJson` 读取 4.3 统一约束 type=2，但只接受 **canonical 同属性 1:1 映射**：每个 FromP 恰好 1 个 ToP（同属性、`scale=1`）；`clamp` 仅允许无范围（max==offset）；`localSource==localTarget`；`additive` 以旧 `relative=true` 近似并警告；未配对的 mix 置 0 并警告。
- 映射：`legacyOffset[P] = data.offsets[P] - from.offset + to.offset`；`mix` 取 4.3 setup 的六 mix（4.3 缺省为 0，与旧 4.2 缺省1不同）；`source`→旧 target；`local/additive/skin` 映射；输出旧 `transform[]` 并加入 `_trNames`（4.3 transform 时间轴索引可按统一序号解析）。
- **明确不支持（报 `UNSUPPORTED_BINARY_FEATURE`）**：From→To 跨属性、多 To、`to.scale≠1`、`clamp` 有范围、`localSource≠localTarget`；同一属性多个 From。
- 测试：自编 `selfmade_4.3_transform.skel`（3 骨 root/src/tgt；`tf1` bones=[tgt] source=src；FromRotate→ToRotate + FromX→ToX；offsets rotation=10°；mixRotate=.5/mixX=.25）→ `P4V17n` PASS：`TransformConstraintData` 六 mix（0 默认）、rotation 弧度、目标世界角 -20°、世界 X=2.5。
- 结果：ConsoleVerify **PASS 2452 / FAIL 5**、P4V 51/51、self-test 159。

### 5.14 4.3 附件 deform 时间轴 + mesh timelineSlots（2026-12-21）

- **4.3 mesh 布局差异**：mesh 附件在 triangles 之后多出 `timelineSlots` 计数 + 索引列表（在 nonessential 之前）。`ReadAttachment` 现已跳读该列表（>0 警告 `4.3 mesh ... timelineSlots 未映射`），避免 4.3 mesh 读偏。
- **4.3 附件时间轴**：`attachT43` 组结构与旧 4.0–4.2 deform 嵌套一致（skin→slot→attachment→timelineType/frameCount）；4.3 分支现调用既有 `ReadDeformTimelines` 读出 `animations.<a>.deform`（default 皮肤、非加权 mesh）。sequence 时间轴仍按旧路径跳过并警告；后文 §5.15 又把加权 deform 也接上。
- **测试**：自编 `selfmade_4.3_deform.skel`（1 骨；slot s；mesh `quad`：4 顶点/hull4/6 索引/4.3 timelineSlots=0；动画 go 的 deform：key0 区间 [0,2) delta=(1.5,2)，key1 清零）→ `P4V17o` PASS：读回 1 个 `DeformTimeline`（`DeformLength=8`，AttachmentKey=quad）；key0=(1.5,-2)（Y 镜像）、t=.5 线性=(0.75,-1)。
- 结果：ConsoleVerify **PASS 2452 / FAIL 5**、P4V 51/51、self-test 159。

### 5.15 4.3 加权 deform（2I）二进制转换（2026-12-21）

- **旧路径限制**：旧 `animations.<a>.deform` JSON 形状只接受 2V；加权 mesh 的二进制 deform 是 2I（每权重影响一对 dx,dy）。
- **转换**：`ReadDeformTimelines` 对 `meta.Weighted` 改为输出官方形状 `animations.<a>.attachments.default.<slot>.<attachment>.deform = [{time, offset?, vertices?, curve?}]`（区间切片；end=0 省略 vertices）；`ReadOfficialDeformKeys` 归一化到 `deformLength = 2I` 并做 Y 镜像。旧 2V/unweighted 路径保持原样。
- **权重 JSON**：`VertexData.ToFlatJson` 沿用 Spine 二进制权重 JSON 形状 `[bc, bone, x, y, weight]`；importer 要求 weight>0。
- **测试**：自编 `selfmade_4.3_weighted_deform.skel`（3 顶点；首顶点 2 影响，共 I=4 → deformLength=8；hull3/1 三角形；deform key0 区间 6 值 [1,2,3,4,5,6]，key1 清零）→ `P4V17p` PASS：`PerInfluence=true`、`DeformLength=8`、key0=[1,-2,3,-4,5,-6,0,0]、t=.5=[0.5,-1,1.5,-2,2.5,-3,0,0]。
- 结果：ConsoleVerify **PASS 2452 / FAIL 5**、P4V 51/51、self-test 159。

### 5.16 4.3 Physics 属性时间轴（2026-12-21）

- **二进制**：`SpineBinaryToJson` 将 4.3 physics 时间轴转成 `constraints.<name>.<channel>`：inertia(0)/strength(1)/damping(2)/mass(4)/wind(5)/gravity(6)/mix(7)；group index = 二进制 rawIndex−1（统一约束序号）；reset(8) 只读时间并警告跳过。
- **运行时**：`ConstraintPropertyChannel` 增加 PhysicsInertia/Strength/Damping/Mass/Wind/Gravity；`ConstraintPropertyTimeline.DataValue` 取 PhysicsConstraintData 默认；`PhysicsConstraintInstance.Effective*` 读覆盖值；`PhysicsSolver` 的 inertia/mass/strength/damping/gravityX/windX 改读 effective（gravityY/windY 仍来自 Data；时间轴标量只作用 X 分量，与 JSON 标量→[v,0] 一致）。mix 仍走既有 `ConstraintMixTimeline`。
- **导入器**：`AllowedConstraintChannels("physics")` 增加上述 6 属性通道；`ReadAnimationConstraintNative` physics 通道支持标量数组；`SkeletonJsonReader` 映射到新属性通道。
- **测试**：自编 `selfmade_4.3_physics_timeline.skel`（同一 physics ph1：inertia .5→.9、strength 60→80、damping .3→.5、mass 1.5→2.5、wind 1→3、gravity 4→10、mix .25→.75；另含 reset 帧 0.5/1.0）→ `P4V17q` PASS：6 条 ConstraintPropertyTimeline + 1 mix；t=.5 有效值 .7/70/.4/2/2/7/.5；reset 警告、skipped=0。
- 结果：ConsoleVerify **PASS 2452 / FAIL 5**、P4V 51/51、self-test 159、Editor build 0。

### 5.17 4.3 Transform 完整 From/To 通用模型（2026-12-21）

- **数据**：`TransformFromProperty{FromType,Offset,To[]}` / `TransformToProperty{ToType,Offset,Max,Scale}`；`TransformConstraintData` 增加 `FromProperties / LocalSource / LocalTarget / Additive / Clamp / IsFromTo`。JSON 新字段：`localSource/localTarget/additive/clamp/properties`（`properties[].from/offset/to[]{to,offset,max,scale}`）。
- **转换/镜像**：二进制完整读取所有 From/To（不再 canonical 限制）；Y 镜像时对 rotate/y/shearY 的 offset/max 取反；**跨“变号类型”映射时 `To.scale` 也取反**（`flip(sourceType) != flip(targetType)`），保证反射一致性。offsets/mixes 仍按旧字段携带（reader 新模型用 `d.Rotation` 等作为 offsets）。
- **求解器** `SolveTransform43`：移植 Spine 4.3 `TransformConstraint`：From.Value（local/world 六属性）、To.Apply local/world 六属性、`value=to.Offset+(from.Value−from.Offset)*to.Scale`、clamp 到 [offset,max]、六 mix（Rotate/X/Y/ScaleX/ScaleY/ShearY）；local target 直接写本地字段；world target 写 `Affine2D` 后 `local=world×parent⁻¹` + `DecomposeCanonical` 回写。既有 4.0–4.2 旧模型分支保持不变。
- **测试**：`P4V17n` 仍通过（canonical：目标世界角 -20°、世界 X=2.5）；新增 `selfmade_4.3_transform_adv.skel` + `P4V17r`：FromX→ToY（镜像 offset=-4/scale=-2）→世界 Y=-24；FromScaleX→ToScaleY（offset1/scale2）→Y 缩放 3；FromScaleX→ToX clamp[0,5]→X=1；tf3 localSource/localTarget/additive → t2 旋转 -45°。
- 结果：ConsoleVerify **PASS 2452 / FAIL 5**、P4V 51/51、self-test 159、Editor build 0。

### 5.18 4.3 Slider 约束（2026-12-21）

- **数据**：`SliderConstraintData`（AnimationName/Loop/Additive/Time/Mix/Max/HasProperty/Local/Bone/Property/PropertyOffset/Offset/Scale）；`ConstraintType.Slider=4`；隐式动画索引在 4.3 动画之后读取（每个 Slider 一个 VarInt → animation 名）。
- **二进制**：统一约束 type=4 → 旧 JSON `slider[]`（flags: skin/loop/additive/time/mix/explicitMix/hasProperty/local；time 在 nonessential+hasProperty 时表示 max）；slider 时间轴组→`constraints.<name>.time|mix`；动画后 slider animation index 回填。
- **运行时**：`SliderConstraintInstance`：`GetEffectiveProperty(SliderTime/SliderMix)`（Data 缺省 time/mix；`ConstraintPropertyTimeline` 新通道）；骨驱动时读 driver 属性（local/world：rotate/shearY 角度、x/y/px、scale 长度）→ `time=Offset+(value−PropertyOffset)*Scale`；或直接用 time override；loop 取模、非 loop 钳到 ≥0；`SliderConstraintInstance.ApplyAnimationAt` 把目标动画在 time 处以 mix/additive 写入姿态（BoneTimeline 用 Replace/Add 语义；事件跳过）。约束按统一 order 求解：Solve 后 Skeleton 重算 world。
- **Y 镜像**：Slider 属性类型为 rotate/y/shearY（变号类型）时 importer 对 `propertyOffset` 与 `scale` 取反（`offset` 不变）以保持 scrub 时间不变。
- **测试**：自编 `selfmade_4.3_slider.skel` + `P4V17s`：driver.X=100 → time=.1+100*.01=1.1 → driven(t=1.1) translateX=5.5 → target.X=5.5；重复 Update 仍 5.5。自编 `selfmade_4.3_slider_timeline.skel` + `P4V17t`：无驱动骨 slider，go 的 SliderTime(0→1)/SliderMix(.5→1)，t=.5 有效 time=.5/mix=.75 → driven(t=.5)=2.5×.75=1.875 → target.X=1.875。
- 结果：ConsoleVerify **PASS 2452 / FAIL 5**、P4V 51/51、self-test 159、Editor build 0。

### 5.19 4.3 Physics reset 时间轴（2026-12-21）

- **数据**：`PhysicsResetTimeline`（Times / ConstraintIndex=DataIndex / ConstraintName；空 Apply）；JSON 新段 `animations.<a>.physicsReset = [{ constraint: "ph1", times:[...] }]`（仅支持有 constraint 名；-1 全约束可后续扩展）；Reader 校验 physics 约束存在、时间严格递增非负；加入 timelines/duration。
- **状态机**：`SkeletonTrackEntry.LastResetTime` 游标；`ApplySingleEntry` 对 `PhysicsResetTimeline` 特判：单轨 Apply 跨越 `(prev,t]`（loop 回绕含 `(prev,dur]∪[0,t]`）触发 `skeleton.ResetPhysicsForAnimation(ConstraintIndex)`；`Skeleton.ResetPhysicsForAnimation` 调 `ResetState()` + `PhysicsSolver.ResetCapture`（dataIndex 匹配；-1 全部）。Seek 时 LastResetTime=seek 时间（不回溯触发）。
- **限制**：目前仅在单轨 Apply 路径触发（多轨混合链未处理 reset）；JSON 只能指定具名 physics 约束。
- **测试**：`selfmade_4.3_physics_timeline.skel` 的 reset 帧 0.5/1.0 现转为 `physicsReset`（P4V17q 断言 times=[.5,1]、constraint=ph1）；运行时步进到 .4833 得非零 X 偏移，Update 到 .5 后 Apply 触发 reset → X 偏移归 0。
- 结果：ConsoleVerify **PASS 2452 / FAIL 5**、P4V 51/51、self-test 159、Editor build 0。

### 5.20 4.3 drawOrderFolder 时间轴（2026-12-21）

- **数据**：`DrawOrderFolderTimeline`（Times / FolderSlots / Orders[global slot 顺序或 null=identity]）；JSON 新段 `animations.<a>.drawOrderFolder = [{folderSlots:[名], keys:[{time, drawOrder?:[名]}]}]`；二进制 folder 组：folderSlotCount/folderSlots/keyCount/每 key time + readDrawOrder(changeCount/slotIndex/offset 压缩编码)；key changeCount==0 → null（identity）。
- **运行时**：`Skeleton.ApplyDrawOrderFolder(folderSlots, order)`：在当前 DrawOrder 中找 folderSlots 占据的位置，仅在这些位置按 order 重排（null=slot index 升序/setup 序）；其他 slot 位置保留。状态机单轨 `ApplySingleEntry` 按 DrawOrderThreshold 门控应用；多轨 chain 的离散段也按通过者应用（同 DrawOrder 循环内按 timeline 顺序）。
- **测试**：自编 `selfmade_4.3_draworderfolder.skel`（4 slots a/b/c/d；folderSlots=[a,b,c]；key0 drawOrder=[b,c,a]；key1 空）→ `P4V17u` PASS：t=.5 全局顺序 `b,c,a,d`；t=1 → `a,b,c,d`（d 保留）。
- 结果：ConsoleVerify **PASS 2452 / FAIL 5**、P4V 51/51、self-test 159、Editor build 0。

### 5.21 4.3 sequence 附件元数据（2026-12-21）

- 新增 `SequenceData(Count,Start,Digits,SetupIndex)` + `GetRegionPath(base,index)`（`base_` + `(start+index)` 左补零到 digits）；`RegionAttachmentData.Sequence` / `MeshAttachmentData.Sequence` 可选。
- 二进制 region/mesh 的 flags&64 现读取 4 个序列整数（不再报 UNSUPPORTED）；JSON 中间层/Stone JSON `attachments.<slot>.<key>.sequence = {count,start,digits,setupIndex}`；Reader 校验并写入 attachment 数据。
- **未完成**：sequence 时间轴（时间/mode/index/delay → `Slot.SequenceIndex`）与渲染选帧（按当前 index 取 atlas region / UV / 尺寸）；mesh 的 timelineSlots 仍仅跳读。
- 测试：自编 `selfmade_4.3_sequence_region.skel`（region flags64：count3/start1/digits2/setupIndex1）→ `P4V17v` PASS：读回 `SequenceData` 且 `GetRegionPath(seq,0)=seq_01`、`(seq,2)=seq_03`。
- 结果：ConsoleVerify **PASS 2452 / FAIL 5**、P4V 51/51、self-test 159、Editor build 0。

### 5.22 atlas trim + PMA 支持（2026-12-21，UNIT_C_JOO 导入修复）

- **现象**：`UNIT_C_JOO_SHI_YOON_AP_SUMMER.skel` 导入 FAIL：atlas 42 个 `UNSUPPORTED_TRIM` + `PMA_UNSUPPORTED`，最终 `ATLAS_SYNTAX 未解析到任何可用 atlas 页`（counts 已读到 91 骨/94 槽/20 动画）。
- **修复**：
  - `SpineAtlasConverter` 接受 `pma:true`（输出 `pma: true`）与 `offsets` 裁剪（输出真实 `orig`/`offset`，不再跳过区域）；
  - `SkeletonAtlasParser` 接受 pma true/false、`orig >= size`、任意 offset；`AtlasPage.Pma`；`AtlasRegion.Original*/Offset*` 正常填充；
  - `RegionAttachment` 局部四边形按裁剪矩形映射回原图尺寸（`leftTrim/offsetX`、`topTrim=origH-offsetY-rh`）——viewer/渲染自动复用；
  - **PMA 渲染**：`SkeletalTexturePma.UnpremultiplyIfPma` 在纹理加载后反预乘为直通 alpha（`SkeletonRenderer` 与 `SkeletonViewerPanel` 均接入），保持既有 straight-alpha 渲染管线。
  - 更新 `SKEL03E/SKEL03H` 断言（pma:true、trim 现已成功）。
  - **2026-12-21 追加（姿势/贴图错位）**：trimmed mesh 的 UV 必须按官方 `MeshAttachment.updateRegion` 用**原图**范围 + trim offset 映射（`u0=X-offsetX`, `v0=Y-(origH-offsetY-rh)`, `w=origW/W`, `h=origH/H`；rotate90 对应公式），不能用裁剪后 Width/Height —— 否则 mesh 贴图采样错位，视觉上手脚/刀/飘带“散架、方向不对”。已修正 `SpineJsonImporter` mesh UV 转换并重导 `UNIT_C_JOO`；RA_PASSIVE 姿态恢复自然。
- **实测**：源 `UNIT_C_JOO_SHI_YOON_AP_SUMMER.skel` + atlas → **PASS**：91 骨/94 槽/181 附件/20 动画/91 atlasRegions/1 page；`issues: 4 (error=0, skipped=0, warning=0)`，`pageTexturesCopied=1`；已把 `UNIT_C_JOO..._atlas.skatlas` 与 `..._tex.png` 写入 `Data/Content/Skeletal`；Editor 骨骼预览打开正常显示贴图。证据：`templates/SpineSombreroDemo/evidence/UNIT_C_JOO-texture-preview.png`（已更新为 mesh UV 修复后的 RA_PASSIVE 画面）。
- 回归：ConsoleVerify **PASS 2452 / FAIL 5**、P4V 51/51；Editor 0 error；self-test 159。

### 5.23 4.2 非 normal 继承 / IK 弯折方向修复（2026-12-21，UNIT_C_JOO PASSIVE 姿态）

- **现象**：对照官方 spine-core 4.2.121 在线预览，PASSIVE 任意帧的手/脚/武器扭曲；与官方 4.2 运行时逐骨世界坐标比对后定位两处运行时 bug（与二进制转换无关，JSON 直导也复现）：
  1. **NoScale/NoScaleOrReflection 局部基重复旋转**：`BoneInheritance.Compose` 直接用含 local Rotation 的局部矩阵基；官方 `Bone.updateWorldTransformWith` 在 NoScale 分支中 rotation 已用于把父轴对齐到局部旋转，局部基只用 `Scale·Shear`（无 rotation）。修复：`localNoRot = local * CreateRotation(-rot)` 再取 M11..M22。影响 11 根 noScale 骨（B1_ARM/L_ARM/R_ARM/L_HAND/R_HAND 等）。
  2. **IK bendPositive 被错误镜像取反**：Stone IK 求解器与 Spine 的 bendPositive 同符号；之前 importer 把该值 `!` 取反，导致 2 骨 IK 膝盖弯到反侧（脚仍到目标但腿形相反）。修复：`SpineJsonImporter.ReadIk` 直接写 `bendPositive`（不再取反）。
- **验证**：官方 `spine-core@4.2.121` 对源 JSON 在 PASSIVE t=1.667s 求值（`Animation.apply(... MixBlend.setup, MixDirection.mixIn)` + `updateWorldTransform(Physics)`）；Stone 同一时刻逐骨比对（Y 镜像）结果一致：
  - L_UPLEG: official (-325.343,358.302) rot -10.69° → Stone (-325.344,-358.306) rot 10.69°；L_LEG official (-121.789,319.874) rot -61.40° → Stone (-121.789,-319.873) rot 61.40°；
  - L_ARM official (-138.688,417.504) rot -170.40° → Stone (-138.700,-417.464) rot 170.41°；R_HAND official (-464.722,562.465) rot -114.99° → Stone (-464.712,-562.472) rot 115.00°；PELVIS/HEAD/weapon_b 同样一致。
  - 证据：`templates/SpineSombreroDemo/evidence/UNIT_C_JOO-passive1667-official.log` 与 `...-stone.log`。
- 回归：更新 P4V17i 断言（bendPositive 不再取反）；ConsoleVerify **PASS 2452 / FAIL 5**、P4V 51/51、self-test 159、Editor 0 error。

### 5.24 4.2 二进制 drawOrder 偏移列表修复（2026-12-21，UNIT_C_JOO 手臂“变大”）

- **现象**：ASTAND 等动画手臂层次明显变粗/前景遮挡错误；与源 JSON 对比 `animations.ASTAND.drawOrder[0].offsets` 发现问题：
  - 源 JSON 只有 9 个**显式移动**的 weapon 槽（offset -39..-77）。
  - 二进制中间 JSON 却输出了 **86 个 offset（多数 +4）**，把「被挤位但未移动」的槽也写进 offsets；apply 时这些槽再次移动 → drawOrder 错乱 → 手臂/袖子层被画到前面，看起来“贴图更大”。
- **修复**：`SpineBinaryToJson.ReadDrawOrder` 记录二进制中显式 `slotIndex/offset` 的 changed[]，转换 offsets 时只输出 changed slot（`newPos[s]-s`）；未显式移动槽由应用算法自动补位。修复后 ASTAND offsets 与源 JSON **完全一致**（9 项数值逐项相同）；运行时 drawOrder 与官方一致，手臂层次恢复正常。
- 证据：`templates/SpineSombreroDemo/evidence/UNIT_C_JOO-texture-preview.png` 已更新为修复后的 ASTAND 画面。
- 回归：ConsoleVerify **PASS 2452 / FAIL 5**、P4V 51/51、self-test 159、Editor 0 error。

### 5.25 drawOrder 应用算法修正（2026-12-22，骨骼预览手臂仍然放大）

- **现象**：二进制 drawOrder offsets 已与源 JSON 一致（§5.24），但骨骼预览中右臂仍叠得更大；实际场景正常。
- **根因**：`Skeleton.ApplyDrawOrderOffsets` 旧实现按 offsets 数组顺序做**当前下标**的 remove→insert（`idx + offset`）；官方语义是 offset 相对**原始 setup 槽索引**（`drawOrder[slotIndex+offset]=slotIndex`，未移动槽回填）。多个 offset 时结果顺序不同（对比官方 3.217：weapon_c1..c5 与 front_body 区块顺序不同），错误层次把右臂/袖层叠到前景 → 预览看起来“更大”。
- **修复**：`ApplyDrawOrderOffsets` 重写为官方 DrawOrderTimeline 算法：按 slotIndex 升序，target=slotIndex+offset 放显式移动槽，未移动槽按原序回填；越界/冲突回退 setup 顺序。
- **验证**：ASTAND 3.217 骨骼预览手臂恢复正常；`front_right_arm_2` region 四边形/UV、`front_right_arm_1_original` 等 mesh UV、全部 91 骨世界矩阵在修复前后均与官方 4.2.121 一致（所以问题只在槽顺序）。
- 回归：ConsoleVerify **PASS 2452 / FAIL 5**、P4V 51/51、self-test 159、Editor 0 error。证据：`templates/SpineSombreroDemo/evidence/UNIT_C_JOO-texture-preview.png`（已更新为修复后 ASTAND）。

## 6. 验证

- **真实夹具**：`tools/StoneEngine.SpineImport/Fixtures/Binary/`：`spineboy-ess.skel`（4.2）、`spineboy-ess-4.0.skel`、`spineboy-ess-4.1.skel`、`spineboy-ess-4.3.skel`（4.3 仅用于拒绝校验）、`spineboy-pro.skel` 及对应 `.atlas`；来源/许可见 `SOURCE.md`。
- **实测（--best-effort）**：
  - 4.0 / 4.1 `spineboy-ess`：`status: PASS`，error=0；Stone 读回 18 骨/20 槽/8 动画/1 事件；计数与 4.2 JSON 基线一致（166 boneTimelines、9 attachment、1 slot color、1 draw order、3 event keys）。atlas 各 skipped=17（4.0/4.1 atlas 只有 23 个可用 region；rotate 等既有跳过）。
  - 4.2 `spineboy-ess` 回归：同上；4.2 `spineboy-pro`：67 骨/52 槽/11 动画/15 约束，error=0。
  - 4.3 二进制：无约束 spineboy-ess-4.3 + atlas → PASS（18 骨/20 槽/8 动画/1 事件，skipped=0）；4.3 IK → P4V17i PASS；4.3 Path → P4V17j PASS；4.3 IK scaleYMode=volume + 五通道时间轴 → P4V17l PASS；4.3 Physics 数据 → P4V17m PASS；4.3 Transform canonical 子集 → P4V17n PASS；4.3 附件 deform 时间轴（非加权）→ P4V17o PASS；4.3 加权 deform → P4V17p PASS；4.3 Physics 属性时间轴 → P4V17q PASS；4.3 Transform 完整 From/To → P4V17r PASS；4.3 Slider（骨驱动 scrub）→ P4V17s PASS；Slider time/mix 时间轴 → P4V17t PASS。
  - 版本错选：4.1 文件选 4.0 → exit 2，`SPINE_VERSION_MISMATCH`，不写输出。
- **测试**：
  - `P4V13b`：`BuildArguments` 追加 `--spine-version`；`P4V13c`：版本清单 4.0/4.1/4.2/4.3（4.3 标注 JSON / 二进制基础子集）；`P4V14c`：atlas 同目录候选自动匹配（唯一/同名优先/0/多候选）；`P4V17h`：legacy42 官方 JSON 无 atlas best-effort E2E；`P4V17i`：4.3 统一 IK 约束（自编最小二进制）；`P4V17j`：4.3 Path 约束 + position 时间轴（自编最小二进制）；`P4V17l`：4.3 IK scaleYMode=volume + IK 时间轴属性通道（自编最小二进制）；`P4V17m`：4.3 Physics 统一约束（自编最小二进制）；`P4V17n`：4.3 Transform canonical From→To（自编最小二进制）；`P4V17o`：4.3 附件 deform 时间轴 + mesh timelineSlots（自编最小 mesh 二进制）；`P4V17p`：4.3 加权 deform 2I（自编最小加权 mesh 二进制）；`P4V17q`：4.3 Physics 属性时间轴（自编二进制）；`P4V17r`：4.3 Transform 完整 From/To（自编二进制）；`P4V17s`：4.3 Slider 骨驱动 scrub；`P4V17t`：Slider time/mix 时间轴（自编二进制）。
  - `P4V17d/e`：4.0/4.1 真实 binary E2E；`P4V17f`：版本错选；`P4V17g`：4.3 明确拒绝；4.2 原 P4V17b/c 回归。
  - `SpineImport --self-test`：`SPINEIMPORT_SMOKE_PASS 159`（新增 LC-01..03 linkedmesh/clipping、AR-01..03 atlas rotate/mesh UV 正向）。
  - ConsoleVerify：**PASS 2452 / FAIL 5**（仅既有基线 SD01/02/05/09/10；新增 SKEL21B2 六 mix、SKEL21B3 负 mix、SKEL47J IK 属性时间轴、SKEL47K Path position/spacing 时间轴、SKEL16D 加权 deform、SKEL51 atlas rotate、P4V17i 4.3 IK、P4V17j 4.3 Path、P4V17l 4.3 IK scaleYMode/属性时间轴、P4V17m 4.3 Physics、P4V17n 4.3 Transform canonical、P4V17o 4.3 deform、P4V17p 4.3 加权 deform、P4V17q 4.3 Physics 属性时间轴、P4V17r 4.3 Transform 完整 From/To、P4V17s/t 4.3 Slider、SKEL19V IK volume）；P4V 51/51、`P4VIEWER_ALL_PASS`；`SpineImport --self-test` 159 PASS。

## 7. 限制 / 后续（按用户确认的分批）

- **第二批**：transform 六 mix / 负 mix、加权 deform、clipping/linkedmesh（JSON + modern 二进制读取）、atlas rotate（均 2026-12-21 已做）。
- **官方 JSON**：legacy42 的所有项已清零（skipped=0）；linkedmesh/clipping/atlas rotate 已支持。
- **第三批（进行中）**：4.3 二进制基础子集已接入（无约束骨架 + IK（含 volume/属性时间轴）+ Path + Physics 数据与属性时间轴 + Transform 完整 From/To + Slider（含 time/mix 时间轴）+ deform（含加权 2I））；剩余 4.3 sequence 时间轴 + 选帧渲染仍待后续。
- 4.0/4.1/4.2 完整样本与 4.3 essentials 样本当前均 PASS，skipped=0。
- 内部缓存仍会写 `Content/Skeletal/*.skel` + `.skatlas`；「零 Stone 文件落盘」需要后续把转换移到加载时内存。
- `.spine` 工程文件永久不做（不提供骨骼编辑）。
