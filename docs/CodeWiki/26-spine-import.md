# 26. StoneEngine.SpineImport —— 纯自研最小 Spine 4.x 导入器（JSON + 4.0/4.1/4.2 二进制 `.skel`）

> 状态：**P3a-2b 扩展版 + Spine 二进制 `.skel` 自动导入（4.0/4.1/4.2 + 4.3 基础子集，带版本选择）**（2026-12-21）。**二进制入口见 [29-spine-binary-import.md](29-spine-binary-import.md)**；本文主体仍是 JSON → Stone 导入器说明。目标格式：`25A. StoneEngine.Skeletal 数据格式 v1` **v1.7**（P1/P2-A/P2-B/P2-C1/P2-C2 + §16 P3a-1 双色/四混合 + §17 physics + §18 约束 mix 时间轴）。
> 纯自研：不引用、不链接、不 vendor 任何 Spine / 第三方运行时；导入器自测夹具全部自编。2026-12-20 起，`templates/SpineSombreroDemo` 额外用真实免费 Spine 4.2 导出（PolyForm NC，仅非商业；见该工程 README）做了实机验证。
> **仍不支持**（默认严格模式给清晰 ERROR，`--best-effort` 显式跳过并写入报告）：`rgb3`/`alpha2` 等未定义槽颜色通道、`linkedmesh`/`clipping` 附件、约束非 mix 时间轴（IK `bendPositive/softness/...`、physics `strength/damping/...`、`*Global` 开关）、`slider` 约束、`skin:true`、事件 audio/关键帧内联载荷、**嵌套数组**逐分量曲线（平铺 4/8 元已支持）、deform 非 default 皮肤段、加权 bbox、atlas `pma:true`/rotate/trim/`index`/MipMap 等。

## 1. 结论先行

- 新工具目录 `tools/StoneEngine.SpineImport/`：net8.0-windows 控制台，**0 个第三方包**；只引用自研 `StoneEngine.Skeletal`（用于 `SkeletonJsonReader.Parse` 输出校验与 smoke 断言）。
- CLI 输入 Spine 4.x 风格 JSON **或 Spine 4.0/4.1/4.2 二进制 `.skel`**（+ 可选 4.x `.atlas`；用 `--spine-version` 做预期版本校验），输出 Stone `.skel` v1.7（+ 可选 `.skatlas`）与可读转换报告。二进制由 `SpineBinaryToJson` 自动识别并转成 4.2 风格 JSON，再走同一 `SpineJsonImporter` / 读回校验/报告。
- **每条生成的 `.skel` 在写出前都会用 `SkeletonJsonReader.Parse` 读回校验**；任何 Reader 错误码/路径原样进入报告并使转换失败（不写半成品）。
- 坐标：数据级全量 Y 镜像（`x` 不变、`y` 取反、`rotation` 取反、`shearX/shearY` 取反、`scale` 不变）；动画 translate.y、rotate/shear 增量、网格/权重局部 y、约束 offset 同步镜像；**IK `bendPositive` 取反**；Transform 的 Spine `target` 映射为 Stone `source`。
- **P2-C1（P3a-1 前已支持）**：槽颜色 `rgba/rgb/alpha`、bone `inherit`、`deform`（Spine `skin.slot.attachment` 对象 + 局部空间偏移）、`drawOrder`、`point`/`boundingbox` 附件（Spine 扁平顶点 → Stone `{x,y}`）；全部经 `SkeletonJsonReader` 读回并在真实 Skeleton/状态机上按 hero_fx 参考表采样断言。
- **P3a-1**：`slots[].dark`（rrggbbaa 双色暗色）、槽时间轴 `rgb2`/`rgba2`（分别写 `Slot.DarkColor` 的 RGB / 全 4 通道，与 light 的 rgba/rgb/alpha 共存）、`slot.blend` 四值（normal/additive/multiply/screen）；输出经 `SkeletonJsonReader` 读回并在真实 `Skeleton`+`SkeletalAnimationState` 上断言 `Slot.Color` / `Slot.DarkColor` 字节与 blend 枚举。
- **P3a-2b（本版新增）**：Spine 4.x 动画约束 mix 时间轴（`ik.mix`、`transform` 四 mix、`path` rotateMix/translateMix、`physics.mix`）→ Stone `animations.<a>.constraints.<name>.<channel>`（同时接受 Stone 形状 `constraints` 段与 Spine 原生 `ik/transform/path/physics` 段）；`path` 附件 + `path` 约束；Spine 4.2 physics 约束 → Stone §17 physics（通道影响系数 0/1→bool、数值字段按 Spine 默认补齐、gravity/wind 标量→[x,0]）。输出经 Reader 读回并在运行时断言 `ConstraintInstance` 有效 mix。
- Smoke harness：`--self-test`，当前 **`SPINEIMPORT_SMOKE_PASS 156`**（7 份可转换夹具含 P2-C1、P3a-1、P3a-2b 复合用例 + 2 份负例 + atlas 正负例）。

## 2. 纯自研 / 零第三方依赖证据

- 项目文件 `tools/StoneEngine.SpineImport/StoneEngine.SpineImport.csproj`：只有 1 条 `<ProjectReference>` 指向 `src/Engine/StoneEngine.Skeletal/StoneEngine.Skeletal.csproj`；**没有 `<PackageReference>`**。
- C# 源码只 `using System.*`、`System.Text.Json*` 与 `StoneEngine.Skeletal`；没有 `Spine` 命名空间/类型（`Spine` 只出现在输入格式名与本工具名/文案中）。
- 本工具不是动态链接官方运行时的包装器：解析/映射/写 JSON/atlas 文本转换全部在本目录 `*.cs` 中实现；`StoneEngine.Skeletal` 只被用来做**输出目标格式的读回校验**与 smoke 断言（项目允许引用 Skeletal 工程）。
- JSON/golden 夹具为自编（原创数值/名称）；**例外**：`Fixtures/Binary/` 新增真实 Spine 4.2 导出样本（Spineboy essential/pro，用于二进制导入回归）——来源/许可见 `Fixtures/Binary/SOURCE.md` 与 `LICENSE-spineboy.txt`；不含 PNG 页图，不参与运行时资产。

## 3. 目录与文件

```text
tools/StoneEngine.SpineImport/
├── StoneEngine.SpineImport.csproj      # net8.0-windows Exe；仅 ProjectReference→StoneEngine.Skeletal
├── Program.cs                          # CLI：参数/退出码/报告/输出读取与写入
├── SpineJsonImporter.cs                # Spine 4.x JSON → Stone .skel v1.7（P1/P2-A/P2-B/P2-C1/P2-C2/P3a-1/P3a-2b 子集）+ 诊断
├── SpineBinaryToJson.cs                # Spine 4.0/4.1/4.2 二进制 .skel → 4.2 风格 JSON（版本分支；header/bones/slots/skins/attachments/constraints/animations；自研）
├── SpineAtlasConverter.cs              # Spine 4.x .atlas → Stone .skatlas（简易、严格拒绝不支持项）
├── ImportReport.cs                     # 报告/诊断/计数模型（Info/Warning/Skipped/Error）
├── SelfTestRunner.cs                   # smoke harness（--self-test）
└── Fixtures/
    ├── hero_spine4.2.json              # P1：bones/slots/region/events/rotate+translate+scale+shear/attachment
    ├── hero_mesh_spine4.2.json         # P2-A：多皮肤（alt/default 乱序）+ 加权/非加权 mesh；swap 附加权 deform
    ├── hero_p2c1_spine4.2.json         # P2-C1 复合用例：颜色+inherit+deform+drawOrder+point+bbox（5 槽/4 骨）
    ├── hero_top_spine4.2.json          # P3a-1 复合用例：dark + rgb2/rgba2 + 四 blend（5 槽/1 骨）
    ├── hero_mix_spine4.3.json          # P3a-2b 复合用例：约束 mix 时间轴（generic+原生）+ path 附件/约束 + physics 约束
    ├── hero_ik_spine4.3.json           # P2-B：4.3 constraints[]（IK + Transform）+ 求解序
    ├── hero41_legacy.json              # 4.1：transform 继承字段 + 根级 ik/transform 数组
    ├── unsupported_p2c.json            # 负例：linkedmesh/clipping 附件 / slider 约束 / alpha2 槽时间轴 / 约束时间轴非 mix 字段与非法通道
    ├── bad_version.json                # 负例：skeleton.spine=5.0.1
    ├── atlas/hero_spine4.atlas         # 自编 4.x atlas：新式 bounds/offsets + 旧式 xy/size/orig/offset 两页
    └── golden/                         # 7 份 .skel + 1 份 .skatlas 确定性快照
```

运行产物/证据日志在 `.temp/skeletal-import/`（build.log、selftest.log、cli/、报告）。

## 4. CLI 用法

```text
StoneEngine.SpineImport --spine <input.json|input.skel> --out <output.skel>
    [--atlas <input.atlas> --out-atlas <output.skatlas>]
    [--atlas-name <resourceName>] [--skeleton-name <resourceName>]
    [--report <report.txt>] [--best-effort | --strict]
StoneEngine.SpineImport --self-test
```

构建/运行示例（仓库根目录）：

```powershell
dotnet build tools/StoneEngine.SpineImport/StoneEngine.SpineImport.csproj -c Debug
dotnet run --project tools/StoneEngine.SpineImport -c Debug -- --self-test

# 4.1 legacy fixture + atlas → Content/Characters 资源名（按 out 路径推导）
dotnet run --project tools/StoneEngine.SpineImport -c Debug -- `
  --spine tools/StoneEngine.SpineImport/Fixtures/hero41_legacy.json `
  --atlas tools/StoneEngine.SpineImport/Fixtures/atlas/hero_spine4.atlas `
  --out .temp/skeletal-import/cli/Content/Legacy/legacy.skel `
  --out-atlas .temp/skeletal-import/cli/Content/Legacy/legacy.atlas.skatlas `
  --report .temp/skeletal-import/cli/legacy.import.txt
```

### 4.1 退出码

| 退出码 | 含义 |
|---|---|
| `0` | 成功（写出 .skel 与可选 .skatlas；`--best-effort` 下报告可能含 SKIPPED/WARN） |
| `1` | 参数/用法错误（缺 `--spine`/`--out`、未知选项、`--strict` 与 `--best-effort` 同用等） |
| `2` | 输入/转换/校验失败（默认严格模式遇任何不支持项也是 2）；**不写输出文件**；有 `--report` 时仍写报告 |
| `1`（`--self-test`） | smoke 有 FAIL；`0` 表示全部 PASS |

### 4.2 `--strict`（默认）与 `--best-effort`

- **默认 `--strict`**：遇到任何不支持/会丢语义的项，记 `ERROR` 并列出全部问题，最终退出 2，**不写输出**。适合 CI 与不丢功能。
- **`--best-effort`**：跳过不支持的附件/时间轴/约束/字段，记 `SKIPPED`（保留 code/path/原因）；只转换支持的部分并照常经 `SkeletonJsonReader` 校验。若跳过导致 Reader 无法通过（如被跳过的附件仍被 setup 引用且无法修复），仍会失败，不会产出坏文件。
- 不改变语义的输入非必要字段（`skeleton.images/audio`、`bones[].color`、`mesh.edges`、atlas `edges`）记 `INFO`，两种模式都不失败。

### 4.3 报告

- stdout 总打印文本报告；`--report <file>` 额外写 UTF-8（无 BOM）文件（内容相同）。
- 报告包含：`source`、`output`/`outputAtlas`、`status: PASS|FAIL`、稳定计数字典（`bones/slots/skins/regionAttachments/meshAttachments/meshVertices/meshTriangles/constraints/animations/events/...`）、`issues`（`[ERROR]|[SKIPPED]|[WARN]|[INFO] CODE @path — message`）。
- 固定文本不含时间戳，便于做快照/CI 留存；诊断的 `path` 用输入 JSON 路径（例如 `animations.wave.drawOrder`、`skins[0].attachments.body.hit.type`）或 atlas 的 `file:line`。

## 5. 坐标 / 镜像映射（核心约定）

Spine 公开 JSON 约定 Y 向上、角度逆时针；Stone 25A 约定 Y 向下、角度按 Y 向下屏幕坐标系。本导入器采用 **数据级全量镜像**：令 `F = diag(1, -1)`，对每个局部矩阵 `M` 用 `M′ = F·M·F`；因为 `F·R(θ)·F = R(−θ)`、`F·Sh(shx,shy)·F = Sh(−shx,−shy)`、`F·S·F = S`、`F·T(x,y)·F = T(x,−y)`。

| 对象 | Y 翻转后的映射 | 不变的量 |
|---|---|---|
| `skeleton` | `y → −y`（`x` 不变） | `x`、`width`、`height`、`fps`、`hash` |
| `bones[]` | `y → −y`；`rotation → −rotation`；`shearX → −shearX`；`shearY → −shearY` | `x`、`length`、`scaleX`、`scaleY`、`inherit`、`parent` |
| `slots[]` | 无 | 名称/骨/附件/颜色；`blend` 仅 normal |
| `region` | `y → −y`；`rotation → −rotation` | `x`、`scaleX/Y`、`width/height`、`color`、`path` |
| `mesh` 顶点/权重局部坐标 | `y → −y`（x 不变）；权重 `weight` 原样（由 Reader 归一化） | `uvs`（页归一化，左上原点 v 向下，原样透传）、`triangles`、`hull` 索引、`width/height`、`color`、`path` |
| 动画 `bones.rotate` | 关键帧增量 `value → −value`（度） | 时间/曲线/关键帧数 |
| 动画 `bones.translate` | `(x, y) → (x, −y)`；输出 Stone `translate` 的 `value:[x,−y]` | 时间/曲线 |
| 动画 `bones.scale` | 不变（`x`,`y` 值分别拆为 Stone `scaleX`/`scaleY` 两条时间轴） | 时间/曲线 |
| 动画 `bones.shear` | `x → −x`、`y → −y`（拆为 Stone `shearX`/`shearY`） | 时间/曲线 |
| 动画 `slots.attachment` / `events` | 无 | 时间、名字（null 清空）；事件 `time` 非递减 |
| `ik` 约束 | **`bendPositive → !bendPositive`**（镜像后保持同一肘侧：Spine Y-up 的 +角→Stone Y-down 的 −角方向；2 骨 true→false）；`compress/stretch/uniform/softness/mix/order` 不变 | `bones`、`target`、`order` |
| `transform` 约束 | `rotation → −rotation`；`y → −y`；`shearY → −shearY`；Spine 源骨字段 `target` → Stone `source` | `x`、`scaleX/Y`、`rotateMix/translateMix/scaleMix/shearMix`、`local`、`relative`、`order` |

说明与限制：

- `skeleton.x/y`：Spine 公开文档把其描述为 setup AABB 左下角/尺寸（**不参与**骨骼世界变换）；Stone 的 `skeleton.x/y` 是**根位置偏移**（会整体平移骨架）。二者语义不同，故导入器**固定写 `x=0,y=0`**（保留 `width/height` 名义尺寸），源值非零时记 `SKELETON_AABB_XY_IGNORED` INFO。历史教训：Sombrero 的 `x=-250` 被旧版取反写成 `x=250` → 整只角色右移 250、节点原点落到画面左下；2026-12-20 已修正。自编夹具均为 x=y=0，无行为变化。
- 节点锚点（渲染侧，沿用 Sprite 的 `PivotPreset` 枚举与 0..1 交互，映射按锚点在内容上的位置）：`SkeletonRenderer.Anchor`（TopLeft…BottomRight/Custom；TopRight=右上角）+ `Pivot`（0..1；X 0=左→1=右，Y 0=上→1=下；按 setup 内容 AABB；`EnabledWhen=Anchor==Custom`）；`AnchorPoint` 为解析后的 skeleton 局部像素点，渲染/DebugDraw 按 `(v − AnchorPoint) × Flip × NodeWorld`；节点 Transform 位置即锚点。示例 `Anchor=BottomCenter`、`Pivot=[0.5,1]`（脚底中心）。
- 按包围盒拾取：`ScenePicker` 对 SkeletonRenderer 用 `TryGetWorldPickBounds`（当前姿态 region/mesh world AABB，含 Anchor/Flip/NodeWorld）；`EditorOverlay` 选中框同源。
- `skeleton.width/height` 原样作为名义尺寸（仅提示，不参与渲染/裁剪）。
- 颜色：输入为 8 位 `rrggbbaa`（也接受 6 位 `rrggbb` 自动补 `ff`），统一写小写；颜色不随 Y 翻转。
- `uvs` 假设与 25A 相同：页归一化 `[0,1]`、页左上原点、v 向下 → 原样写入；不做 V 翻转。
- 本映射不是对官方 Spine Runtime 的逐比特承诺；它是按团队 25 号方案 §6.4「数据级全量镜像」与 25A 冻结节约定实现的自研子集，夹具/断言锁定上述逐字段语义。

## 6. 支持矩阵（P3a-2b 扩展版，对应 25A v1.7）

| Spine 4.x 输入 | 目标 Stone .skel v1.7 | 支持 | 备注 |
|---|---|---|---|
| `skeleton.spine` / `skeleton.version` | `skeleton.*` | ✅ 4.0–4.3；未知更高报错 | `5.0.1` → `UNSUPPORTED_SPINE_VERSION`；缺失则 Warning 按 4.2。`hash/x/y/width/height/fps` 映射；`images/audio` 忽略 INFO。 |
| `bones[]`：`name,parent,length,x,y,rotation,scaleX,scaleY,shearX,shearY,inherit`（4.0/4.1 为 `transform`） | `bones[]` | ✅ | 两种继承字段写法都接受（版本错配仅 Warning）；`skin:true` → 不支持（默认 ERROR / best-effort 记 SKIPPED 仍按普通骨）；`color` 忽略 INFO。 |
| `slots[]`：`name,bone,attachment,color,blend,dark` | `slots[]` | ✅ 四 blend + dark（P3a-1） | color/dark 6/8 位十六进制归一化小写（dark 缺省白）；`blend` 放行 `normal/additive/multiply/screen`（normal 默认不写出，未知输入 → `VALUE_OUT_OF_RANGE`）；颜色/dark 与 Y 翻转无关。 |
| `skins[]`（多皮肤，含 `default`，位置任意） | `skins[]` | ✅ | 文件序保留；`default` 按名，setup 附件只允许 default；skin 内额外数组（`bones/ik/...`）不支持。 |
| `region` 附件 | `type:"region"` | ✅ | `path` 缺省=附件 key；缺 `width/height` 时可用 `--atlas` 的区域尺寸回退（并记 `ATLAS_SIZE_FALLBACK` INFO）；给出 `--atlas` 时 path 必须在图中（否则 `REGION_NOT_FOUND`）。 |
| `mesh` 附件（非加权/加权） | `type:"mesh"` | ✅ | 见 §7.1；`hull`（Spine 数字=首部 hull 顶点数）→ Stone 索引数组；`edges` 忽略 INFO；`weighted` 缺省按 `vertices.length > uvs.length` 判定（公开规则）。 |
| `point` 附件：`type:"point"`, `path?`, `x?`, `y?`, `rotation?`, `color?` | `type:"point"` | ✅ | y/rotation 取反；path 缺省=附件 key、不进图集（`RequiredAtlasRegions` 不含）、`--atlas` 时不要求图中有该区域；color 缺省不写（Stone 默认白，不保留 Spine 调试默认色）。 |
| `boundingbox` 附件：`type:"boundingbox"`, `vertexCount?`, `vertices`（Spine 扁平数字 2V）, `path?`, `color?` | `type:"boundingbox"` | ✅ | 扁平数字 → `[{x,y}]`（y 取反、顶点顺序原样）；`vertexCount` 只作输入校验、不写出；仅未加权；加权（vertices > 2×vertexCount）→ `BBOX_WEIGHTED_UNSUPPORTED`；不进图集。 |
| `path` 附件：`type:"path"`, `path?`, `closed?`, `constantSpeed?`, `vertexCount?`, `vertices`（Spine 扁平数字 2M，M=3N+1）, `color?`, `lengths?` | `type:"path"`（P3a-2b） | ✅ | 扁平顶点 → `[{x,y}]`（y 取反、顺序原样）；`vertexCount` 校验后不写出；`lengths` Info 忽略；`closed`/`constantSpeed`/`color` 透传；仅 `PathSolver`/路径约束使用，不进图集（`RequiredAtlasRegions` 不含）；`linkedmesh`/`clipping` 仍不支持。 |
| `events` 顶层定义（`int,float,string`） | `events{}` | ✅ | 事件键=目标 `[EventCallback]` 方法名；`audio/volume/balance` 不支持（默认 ERROR / best-effort 跳过）；`name` 需匹配 `^[A-Za-z_][A-Za-z0-9_]{0,63}$`。 |
| `constraints[]`（4.3）或根级 `ik[]`/`transform[]`/`path[]`/`physics[]`（4.0–4.2） | `constraints[]` | ✅ `ik`/`transform`/`path`/`physics` | 4.3 项需 `type`；4.0–4.2 根数组按输入出现顺序合并（同 `order` 的 tie-break=合并后文件序）；`slider`、`skin:true` 不支持。Spine 4.2 physics 字段映射见 §7.8。 |
| `animations.*.bones.<bone>.rotate` | `rotate` | ✅ | 关键帧 `value`（或 `angle`）为相对 setup 增量（度）→取反；`time` 缺省 0；`curve` 支持 `"stepped"` / 4 元数组 / 线性。 |
| `...bones.<bone>.translate`（x,y） | `translate`（`[x,−y]`）或 `translateX`+`translateY` | ✅ | 缺省 x/y=0；curve 为 4 元时输出 `translate`（Reader 拆两轴）；**curve 为 8 元逐分量**时拆成 `translateX`/`translateY` 标量通道（各带自己的 4 元 curve）。 |
| `...bones.<bone>.scale`（x,y） | `scaleX` + `scaleY` | ✅ | 缺省 x/y=1；一条输入时间轴拆两条输出（关键帧计数相应 ×2）；值不取反；4 元 curve 两轴共用，8 元 curve 各轴独立。 |
| `...bones.<bone>.shear`（x,y） | `shearX` + `shearY` | ✅ | 缺省 0；x/y 各自取反后拆两条；4 元共用 / 8 元逐轴。 |
| `...bones.<bone>.inherit` | `inherit`（P2-C1） | ✅ | 关键帧 `{time,value}`（也接受值写在 `inherit` 字段）；5 种枚举原样；离散、无 curve（带 curve → `UNSUPPORTED_FIELD`）；time 严格递增。 |
| `...slots.<slot>.attachment` | `attachment` | ✅ | `name` 字符串或 null（清空）；`time` 严格递增。 |
| `...slots.<slot>.rgba`（`value:[r,g,b,a]`；也兼容旧式 `color:"rrggbbaa"`） | `rgba`（P2-C1） | ✅ | 绝对色 0..1 原样透传；可带 curve；不参与 Y 翻转。 |
| `...slots.<slot>.rgb` / `.alpha` | `rgb` / `alpha`（P2-C1） | ✅ | rgb `[r,g,b]`、alpha number；两者可同 slot 共存；与 rgba 同 slot 混用由 Reader 报 `DUPLICATE_CHANNEL`。 |
| `...slots.<slot>.rgba2` | `rgba2`（P3a-1） | ✅ | 绝对写 `Slot.DarkColor` 的 R/G/B/A（4 元 0..1）；可与 light `rgb`/`rgba`/`alpha` 共存；与 `rgb2` 同 slot → Reader `DUPLICATE_CHANNEL`。 |
| `...slots.<slot>.rgb2` | `rgb2`（P3a-1） | ✅ | 仅写 `Slot.DarkColor` 的 R/G/B（3 元 0..1），A 保持当前/setup；可与 light 通道共存；与 `rgba2` 同 slot → Reader `DUPLICATE_CHANNEL`。 |
| `...deform`（Spine 对象 `skin → slot → attachment → keys[]`） / 官方 `attachments...deform` | `deform[]`（P2-C1） | ✅ default 皮肤 | 值字段 `vertices`（兼容 `value`）是**局部空间偏移**（dx,dy）；dy 取反；非加权 2V（每顶点），加权 2I（每权重影响，2026-12-21 加权 deform）；V/I 取自 default 皮肤 mesh；官方 `offset` 为浮点数组起始下标；输出 `[{slot,attachment,keys:[{time,value,curve?}]}]`；只支持 `default` 皮肤段。 |
| `...drawOrder`（或 `draworder`） | `drawOrder`（P2-C1） | ✅ | `{time, offsets?:[{slot,offset}]}`；offsets 缺省/[] = setup；引用不存在的 slot → `REF_NOT_FOUND`；同 key slot 重复 → `DUPLICATE_NAME`；无 curve；时间严格递增；不做 Y 翻转。 |
| `...constraints.<name>.<channel>`（Stone 形状）或 Spine 原生 `...ik` / `...transform` / `...path` / `...physics` 段 | `constraints`（P3a-2b） | ✅ 4 类约束的 mix 类通道 | 见 §7.8：`ik→mix`；`transform→rotateMix/translateMix/scaleMix/shearMix`；`path→rotateMix/translateMix`；`physics→mix`。标量 [0,1]、curve 同骨；引用未定义约束 → `REF_NOT_FOUND`。 |
| `...events` | `events` | ✅ | `{time,name}`；time 非递减；name 必须在顶层 events 定义中。 |
| `.atlas`（4.x 文本）→ `.skatlas` | `--atlas/--out-atlas` | ✅ 简易 | 支持 `bounds/offsets`（4.1+）与 `xy/size/orig/offset`（旧式）；详见 §8。 |

### 6.1 仍不支持（默认 ERROR，`--best-effort` SKIP + 报告）

- 附件：`linkedmesh`、`clipping`；**加权** `boundingbox`（Spine vertices 数 > 2×vertexCount）。（`point`/`boundingbox`/`path` 已支持。）
- 槽时间轴：`rgb3`、`alpha2` 等未定义通道（导入器 `SLOT_COLOR_UNSUPPORTED`；Reader 为 `UNKNOWN_FIELD`）；旧式 `color` 十六进制槽时间轴（请用 `rgba/rgb/alpha`）。`rgb2`/`rgba2` 已于 P3a-1 支持。
- 约束时间轴的非 mix 字段/通道：IK `bendPositive`/`softness`/`compress`/`stretch`/`uniform`；physics `strength`/`damping`/`inertia`/`mass`/`wind`/`gravity`/`reset`；path `position`/`spacing` 等 → `CONSTRAINT_NONMIX_TIMELINE_UNSUPPORTED`；该 type 不支持的时间轴通道 → `CONSTRAINT_CHANNEL_UNSUPPORTED`（Reader 为 `UNKNOWN_FIELD`）；约束 `*Global` 开关 → `PHYSICS_GLOBAL_TIMELINE_UNSUPPORTED`。
- 动画段：`attachments`、`sequence`；`deform` 的非 `default` 皮肤段（`DEFORM_SKIN_UNSUPPORTED`）；顶层 `inherit` 段（应写在 `bones.<bone>.inherit`）。
- 约束：`slider`、任何 `skin:true` 的约束；physics 通道影响系数为 0..1 小数（`PHYSICS_CHANNEL_INFLUENCE_UNSUPPORTED`，best-effort 按 >0 启用近似）。
- 字段/能力：`bone.skin=true`、事件 `audio/volume/balance`、事件关键帧内联载荷覆盖（`int/float/string`）、**嵌套数组**逐分量曲线（平铺 8 元已支持）。
- atlas：`pma:true`、`rotate` 非 false/0、trim（`orig != size` 或 `offset != 0`）、`index != -1`、MipMap/混合 filter、`repeat != none`、`format != RGBA8888`。
- 其他：`.skelb` 二进制（P4）、`--copy-textures` 纹理复制（未实现，需自行把 PNG 放到页名对应的 Content 路径）。
- **Spine 4.0/4.1/4.2 二进制 `.skel` 已支持自动识别与导入，导入时选择对应版本**（见 [29](29-spine-binary-import.md)）；`.spine` 编辑器工程文件不支持（本引擎不做骨骼编辑）；**4.3 二进制基础子集（无约束骨架 + 统一 IK/Path/Physics/Transform canonical；IK 支持 scaleYMode=volume 与属性时间轴；spineboy-ess-4.3 PASS、自编 IK P4V17i / Path P4V17j / IK 时间轴 P4V17l / Physics P4V17m / Transform P4V17n/r 完整 From/To / Slider P4V17s/t / deform P4V17o / 加权 deform P4V17p / physics 时间轴 P4V17q PASS）** 已支持，4.3 sequence 附件元数据已支持，sequence 时间轴与选帧渲染仍待后续（drawOrderFolder/physics reset 已支持）。

> 说明：P2-C1（point/bbox/槽颜色/inherit/deform/drawOrder）、P3a-1（dark/rgb2/rgba2/四 blend）、P3a-2b（path 附件与约束、physics 约束、约束 mix 时间轴）均已在本版支持；未列入支持矩阵的相近字段/能力仍按上表明确诊断（不静默丢弃）。

### 6.2 真实 Spine 4.2 导出回归：Sombrero（2026-12-20）

- 输入：`templates/SpineSombreroDemo/assets_src/` 的 `sombrero.json` / `sombrero.atlas` / `sombrero.png`（上游 `GenielabsOpenSource/spine-animation-ai` 的 `examples/sombrero/`，PolyForm NC 仅非商业；详见该工程 README/SOURCE）。
- 严格模式导入结果：**PASS**；16 bones / 10 slots / 10 region / 1 个 `idle`（2s）/ 14 条骨骼时间轴；报告中 error=0、skipped=0、warning=4（均为 `CURVE_X_CLAMPED`），另有 3 条 INFO（其中 `SKELETON_AABB_XY_IGNORED`：源 `skeleton.x=-250` 不再误当根偏移）。报告：`templates/SpineSombreroDemo/assets_src/sombrero.import.txt`。
- 本真实导出首次暴露并已修复：`translate` 8 元逐分量 Bezier（`hip/torso/head.translate[0].curve`）→ 拆成 `translateX`/`translateY`；4 条 overshoot `cx2` > 1（head/hat/left-shoulder/left-hand-bone）→ 钳制 cx 并 WARN；`skeleton.x/y` AABB 误当根偏移 → 固定 0 并记 `SKELETON_AABB_XY_IGNORED`（同时新增 `SkeletonRenderer.Anchor`/`Pivot`（沿用 Sprite `PivotPreset` 枚举 + 0..1 归一化，映射按锚点位置：TopRight=右上；示例 `BottomCenter` = 脚底中心）与包围盒拾取 `TryGetWorldPickBounds`）。
- 导入器自测 `--self-test` 仍为 **SPINEIMPORT_SMOKE_PASS 156**。示例工程 `templates/SpineSombreroDemo` 已用 Editor 构建，`--validate` / `--smoke` / `--shot` 实测（见该工程 README 与 evidence）。旧 `skeleton.json`（简化骨棒版）不用于示例。

## 7. 字段映射细则与夹具锁定

### 7.1 `mesh` 顶点（Spine 扁平数组）

自编输入采用 Spine 公开的扁平 `vertices` 形式：

- 非加权：`vertices = [x0,y0, x1,y1, …]`（长度 `2V`；`V = uvs.length / 2`）。
- 加权：每个顶点 = `[boneCount, boneIndex, x, y, weight, …]`（`boneCount` 个四元组；`boneIndex` 是输入 `bones[]` 的全局下标）。`weighted` 未显式给出时按 `vertices.length > uvs.length` 判定（显式 `"weighted": bool` 也接受）；本工具转成 Stone 的 `{"weights":[{"bone":<名字>,"x":…,"y":…,"weight":…},…]}`，权重原样写出、由 `SkeletonJsonReader` 归一化。
- 例（`hero_mesh_spine4.2.json`）：`bones = [root, arm, hand]`，顶点 1 的 `[2, 1, 16, −8, 0.25, 2, 4, 0, 0.75]` → Stone `weights: arm (16, 8) 0.25 + hand (4, 0) 0.75`（Y 取反；骨索引 1→arm、2→hand；归一化后 .25/.75）。
- `hull`：Spine 数字（例如 `4`）表示前 4 个顶点构成 hull → Stone `hull:[0,1,2,3]`；同时接受已展开的整数索引数组。
- `uvs`、`triangles` 原样透传；`width/height` 可选原样；`color` 归一化；`edges` 忽略 INFO；`path` 缺省=附件 key。

### 7.2 动画关键帧

- `rotate`：Spine `{time?, value}`（也兼容 `angle`）→ Stone `{time, value}`，`value` 取反；`time` 缺省 0。
- `translate`：`{time?, x?, y?}`（缺省 0,0）→ Stone `translate` 的 `value:[x,−y]`。
- `scale`：`{time?, x?, y?}`（缺省 1,1）→ Stone 拆 `scaleX` / `scaleY` 两条时间轴（每帧 `value` 为 x / y）。
- `shear`：`{time?, x?, y?}`（缺省 0,0）→ Stone 拆 `shearX` / `shearY`（`value` 分别 −x / −y）。
- `curve`：`"stepped"`、4 元 `[cx1,cy1,cx2,cy2]`，或双分量时间轴（translate/scale/shear）的 8 元 `[x1,y1,x2,y2, x1,y1,x2,y2]`（Spine 4.2 逐分量平铺；平移/缩放/斜切各分量独立）。缺省线性。**末关键帧 curve 丢弃并 Warning `TRAILING_CURVE_DROPPED`**；嵌套数组 → `COMPONENT_CURVE_UNSUPPORTED`。
- **Overshoot x（2026-12-20 真导出兼容）**：Spine 允许 Bezier 控制点 x 超出 [0,1]（如 1.225/1.4），Stone 冻结格式要求 `cx∈[0,1]`；导入器把 cx 钳制到 [0,1]、保留 cy，并记 Warning `CURVE_X_CLAMPED`（时间分布为近似）。真实 Sombrero 4 条。
- **8 元 curve 落盘**：`translate` 当各关键帧 CurveX/CurveY 相同（共用）时仍写 `translate [x,−y]`；不同时自动改写成 Stone 标量 `translateX`/`translateY` 两通道（scale/shear 原本就拆通道，直接各取 CurveX/CurveY）。
- 关键帧 `time`：rotate/translate/scale/shear/attachment 必须严格递增，events 非递减；否则记 `TIME_NOT_INCREASING`（并最终由 Reader 再次校验）。
- `slots.attachment.name`：字符串或 `null`；输出显式写 `"name": null` 表示清空。
- `events` 顶层定义 + 关键帧 `{time,name}`；事件关键帧上的 `int/float/string/audio/volume/balance` 覆盖字段本版不支持（`EVENT_KEYFRAME_PAYLOAD_UNSUPPORTED`）。

### 7.3 约束

- **IK（`type:"ik"` / 根级 `ik[]`）**：`bones`（1..2）、`target` 保留；`mix` 默认 1、`bendPositive` 默认 true（输出 **取反**）、`compress/stretch/uniform` 默认 false（仅 true 写出）、`softness` 默认 0（输入给出才写出）、`order`（输入给出才写出，默认 0）。
- **Transform（`type:"transform"` / 根级 `transform[]`）**：Spine 的 `target` 是源骨 → Stone `source`（也接受输入直接写 `source`，两者不一致报 `CONFLICTING_FIELD`）；`bones` 原样；6 个 offset `rotation/y/shearY` 取反、`x/scaleX/scaleY` 不变（输入给出的才写出）；4 个 mix 原样；`local`/`relative` 仅 true 写出；`order` 输入给出才写出。
- 4.3 `constraints[]` 按输入文件序输出 → `DataIndex` = 文件序；4.0–4.2 根级 `ik[]`/`transform[]` 按输入对象出现顺序合并；`SkeletonData.SortedConstraints` 由 Reader 按 `(order, 文件序)` 排序（夹具 `hero_ik_spine4.3.json` 锁定 40 并列时 idx0 先于 idx5）。
- 夹具数值锁定：`hero_ik_spine4.3.json` 的 6 约束验证了文件序/求解序、IK bendPositive 双向取反、Transform target→source 与 offset 符号。

### 7.4 `events` 命名与载荷

- 键即目标 `[EventCallback]` 方法名（`^[A-Za-z_][A-Za-z0-9_]{0,63}$`）；`int`/`float`/`string` 原样；至少一个匹配或全默认（`None`）。事件名不合法 → `EVENT_NAME_INVALID`；载荷不满足约束时由 Reader 报错（如 `EVENT_PAYLOAD_AMBIGUOUS`）。
- 自编夹具：`OnFootstep{int:3}`、`OnEffect{string:"dust"}`、`OnTick{}`；`run.events` 时间轴 0.1/0.3。

### 7.5 P2-C1 字段与语义映射（Spine 4.x → Stone v1.3）

#### 槽颜色时间轴：`slots.<slot>.rgba|rgb|alpha`

- 输入关键帧：`{ "time": number, "value": ... , "curve"?: "stepped" | [cx1,cy1,cx2,cy2] }`；`rgba` 的 `value` 是 4 元数字数组（[r,g,b,a]），`rgb` 是 3 元（[r,g,b]），`alpha` 是单个数字；分量范围 0..1 由 Reader 校验。
- 也兼容 `rgba` 关键帧用 `"color":"rrggbbaa"` 十六进制（值转 0..1，逐值曲线仍可用）；`rgb`/`alpha` 不支持 `color` 字段。
- **不参与 Y 翻转**；值原样写出（`value` 数值与顺序不变）。`rgba` 是绝对色；`rgb` 只改 RGB；`alpha` 只改 A；三者同 key 的 `rgb`+`alpha` 可共存；`rgba` 与 `rgb`/`alpha` 同 slot 混用留给 Reader 报 `DUPLICATE_CHANNEL`。
- 时间：缺省 0（与 P1 一致），必须严格递增；末帧 `curve` 丢弃并记 Warning `TRAILING_CURVE_DROPPED`；逐分量嵌套数组 → `COMPONENT_CURVE_UNSUPPORTED`。
- `rgb2`/`rgba2` → `SLOT_COLOR_DOUBLE_UNSUPPORTED`（默认 ERROR / best-effort SKIP）；旧式 `color` 槽时间轴 → `SLOT_TIMELINE_UNSUPPORTED`。

#### `inherit` 时间轴：`animations.<anim>.bones.<bone>.inherit`

- 关键帧 `{ "time": number, "value": "normal|onlyTranslation|noRotationOrReflection|noScale|noScaleOrReflection" }`；也接受把值写在 `"inherit"` 字段（输出统一写 `value`）。
- 无 curve（带 curve 的 key 由 `CheckFields` 报 `UNSUPPORTED_FIELD`；默认 ERROR / best-effort 忽略该 curve 字段并保留离散值）；value 非字符串 → `TYPE_MISMATCH`；非法枚举 → `VALUE_OUT_OF_RANGE`；time 严格递增。
- 语义离散、不插值（`t < 首帧` → setup `BoneData.Inherit`；否则取 `time ≤ t` 最新值）；写出后由 Reader 的 `InheritTimeline` 生效。

#### `deform` 时间轴：Spine 对象 → Stone `deform[]`

- **输入结构（Spine 4.x 风格）**：`deform` 是对象，按 `skin → slot → attachment → keyframes[]` 组织；本工具只支持 `default` 皮肤段：
  ```json
  "deform": { "default": { "body": { "body": [
    { "time": 0,   "vertices": [0,0, 0,0, 0,0, 0,0] },
    { "time": 0.5, "vertices": [4,0, 4,0, 0,-6, 0,-6] },
    { "time": 1,   "vertices": [0,0, 0,0, 0,0, 0,0] }
  ] } } }
  ```
- **偏移语义**：`vertices`（也接受别名 `value`）是 **2V 个局部空间偏移 `dx,dy`**（相对 setup 顶点的增量，不是绝对位置）；每个顶点一项，顺序 = 该 mesh `vertices` 的顶点顺序；长度必须 = `2 × V`（`V` 为该 `(slot, attachmentKey)` 在 default 皮肤中 mesh 的顶点数）。`dy` 按 Y 镜像取反，`dx` 不变；`X/Y` 不改写顶点数/三角/UV。
- 对 **unweighted** mesh：偏移在骨局部空间加到顶点（Reader/runtime 的 `MeshAttachment`）；对 **weighted** mesh：同一顶点的 `(dx,dy)` 加到它的每个影响骨的绑定局部坐标后再蒙皮（25A §14.4）；本工具只做上述值映射，绑定/求解由 Reader+Runtime 完成。`t < 首帧` 偏移=0；`t ≥ 末帧` 取末值；`curve` 规则同 P1；末帧 curve 丢弃 Warning；time 严格递增。
- **输出**：`[{ "slot": slotName, "attachment": attKey, "keys": [ { "time": ..., "value": [dx,dy,...], "curve"?: ... } ] }]`，条目顺序=输入对象顺序；`keys: []` 合法（Reader 语义保留）。
- **诊断**：目标 slot 不存在 → `REF_NOT_FOUND`；附件不在 default 皮肤 → `REF_NOT_FOUND`；目标不是 mesh（region/point/bbox）→ `TYPE_MISMATCH`；偏移长度/类型/非有限 → `VALUE_OUT_OF_RANGE`/`TYPE_MISMATCH`；非 default 皮肤段 → `DEFORM_SKIN_UNSUPPORTED`（默认 ERROR / best-effort SKIP）。

#### `drawOrder` 时间轴

- 输入键 `drawOrder` 或 `draworder` 均可（输出统一 `drawOrder`）；数组 key 为 `{ "time": number, "offsets"?: [ { "slot": string, "offset": int }, ... ] }`。
- `offsets` 缺省或 `[]` = setup 顺序；offsets 中 `offset` 是相对该 slot **当前下标** 的有符号偏移，按写出顺序逐项 remove→insert（clamp 到 `[0,n-1]`），与 Spine/25A §14.5 语义一致；本工具只改写结构，不改排序语义。
- 校验：slot 必须存在（`REF_NOT_FOUND`）；同一 key 内 slot 不得重复（`DUPLICATE_NAME`）；`offset` 缺省或非整数报错；`offsets:null` → `TYPE_MISMATCH`（省略或 `[]` 才是 setup）；`curve` 不允许（`UNSUPPORTED_FIELD`）；time 严格递增。

#### `point` / `boundingbox` 附件

- **point**：输入 `{ "type":"point", "path"?, "x"?, "y"?, "rotation"?, "color"? }` → Stone `type:"point"`；`x` 不变、`y`/`rotation` 取反；`path` 缺省=附件 key（只存储，不进图集、`--atlas` 不要求存在）；`color` 缺省不写（Stone 默认白，不保留 Spine 调试默认 `F1F100FF`）。
- **boundingbox**：输入 `{ "type":"boundingbox", "vertexCount"?, "vertices": [x0,y0,x1,y1,...], "path"?, "color"? }` → Stone `type:"boundingbox"`；扁平数字每两个 → `{"x":x,"y":−y}`，**顶点顺序原样**；`vertexCount` 只用于校验输入长度（并检测加权 `vertices.length > 2×vertexCount` → `BBOX_WEIGHTED_UNSUPPORTED`），不写入输出；`path` 缺省=附件 key、不进图集。Reader 校验 `VertexCount ≥ 3` 等。
- 二者在 `RequiredAtlasRegions` 中不出现；给出 `--atlas` 时只校验 region/mesh 的 `path`，不校验 point/bbox。

#### 自编 P2-C1 夹具与参考值

`hero_p2c1_spine4.2.json` 以 hero_fx 的 Stone 表为期望、按 Y 镜像反推编写：`anchor y=-30/rotation=-30` → Stone `(y=30,rot=30)`；网格/bbox 输入 y 取反；point `(10,4,−15°)` → Stone `(10,−4,15°)`；deform 输入 `.5` 的 `[4,0,4,0,0,−6,0,−6]` → Stone `[4,0,4,0,0,6,0,6]`。Smoke 在真实 `Skeleton` + `SkeletalAnimationState` 上 t=0/.25/.5/.75/1 采样，逐项对齐 hero_fx README：tip 世界（normal `(90.1776,62.1783)` rW35.3724° / noScale `(80.0307,59.2337)` rW45.3724°）、槽颜色字节、deform 偏移、DrawOrder 名序、point 世界/角、bbox 世界顶点、body mesh 变形后世界顶点（±0.05 px / 0.02°）。

### 7.6 P3a-1 字段与语义映射（`dark` / `rgb2` / `rgba2` / 四 `blend`）

#### `slots[].dark`

- Spine 输入 `slots[]` 增加可选 `dark` 十六进制颜色（8 位 `rrggbbaa`；也兼容 6 位 `rrggbb` 自动补 `ff`，统一小写写出）；缺省不写 → Reader 默认 `ffffffff` 白（=关闭双色，旧路径逐字节不变）。
- 写出到 Stone `slots[]` 的 `dark`；不参与 Y 翻转；与 `color` 一样与 slot 绑定，不随 `SetSkin` 改变（Reader/Runtime 语义）。`SlotData.DarkColor` / `Slot.DarkColor` 由 Reader/Runtime 提供；`SetToSetupPose` 复位。
- 自编 `hero_top_spine4.2.json`：`body.color=ffffffff` / `dark=ff8040ff`；`badge.color=80ffffff` / `dark=ffffffff`；`add` 输入 `color:"FF8000"` / `dark:"8040C0"` → 输出 `color:"ff8000ff"` / `dark:"8040c0ff"`；`mul`/`scr` 省略 `dark` → 白。

#### `slots.<slot>.rgb2` / `rgba2`（写入 DarkColor）

- 关键帧形状与 light 槽颜色相同：`{ "time": number, "value": ... , "curve"?: "stepped" | [cx1,cy1,cx2,cy2] }`；`rgb2` 为 3 元 `[r,g,b]`（`[0,1]`），`rgba2` 为 4 元 `[r,g,b,a]`（`[0,1]`）。time 缺省 0、严格递增；末帧 curve 丢弃 Warning；逐分量嵌套数组 → `COMPONENT_CURVE_UNSUPPORTED`。
- **语义**：`rgb2` 只写 `Slot.DarkColor` 的 R/G/B，A 保持当前（setup 或同动画 `rgba2` 结果）；`rgba2` 绝对写 DarkColor 四通道。与 light 的 `rgba`/`rgb`/`alpha` 在同一 slot 同动画**可共存**（两套彼此独立的目标）；`rgba2` 与 `rgb2` 同 slot 同动画 → Reader `DUPLICATE_CHANNEL`（本工具透传后在输出校验报错、不产出）。
- 输入值原样透传（0..1）；**不做 Y 翻转**；`rgb2`/`rgba2` 均计入 `SlotColorTimelineCount`（Reader 的 `SlotColorKind.Rgb2`/`Rgba2`）。`rgb3`/`alpha2` 等未定义通道 → 导入器 `SLOT_COLOR_UNSUPPORTED`（默认 ERROR / best-effort SKIP）；Reader 对未知通道报 `UNKNOWN_FIELD`。
- 自编 `hero_top`：`body` 同 slot 有 `rgba2`(dark) + `rgb`/`alpha`(light) 共存；`badge` 有 `rgba`(light) + `rgb2`(dark) 共存；t=.25 采样：body light `(128,255,128,191)` / dark `(128,64,159,255)`；badge light `(255,255,128,255)` / dark `(128,128,255,255)`；5 个时刻字节由真实 Skeleton 采样断言（TOP-09/10）。

#### `slots[].blend` 四混合模式

- 输入 `blend`：`normal` | `additive` | `multiply` | `screen`；输出原样写到 Stone `slots[].blend`（`normal` 是默认值，不显式写出）。未知字符串 → 导入器 `VALUE_OUT_OF_RANGE`（Reader 对未知 blend 报 `UNSUPPORTED_BLEND`）；缺省=normal。
- 该字段只做透传，不改变数值/颜色；渲染层（`SkeletalBlendMode.Normal/Additive/Multiply/Screen`）的分段/混合状态由 Skeletal/Rendering 负责（见 25A §16 与 render-assets P3a-1 文档）。`hero_top` 5 槽覆盖 Normal(body/badge)、Additive(add)、Multiply(mul)、Screen(scr)。

### 7.7 P3a-2b：`path` 附件 / `path` 约束 / Spine 4.2 physics → Stone §17

#### `path` 附件（Spine 4.x `type:"path"`）

- 输入：`type:"path"`、`path?`、`closed?`、`constantSpeed?`、`vertexCount?`、`vertices`（Spine 扁平数字，长度=2M，M=3N+1；也兼容 `{x,y}` 对象数组）、`color?`、`lengths?`。
- 输出 `{type:"path", path?, closed?, constantSpeed?, vertices:[{x,y}...], color?}`：**每点 y 取反**、顶点顺序原样；`vertexCount` 只作校验（必须等于点数）不写出；`lengths` 记 `IGNORED_NONESSENTIAL` INFO（Stone `PathSolver` 用固定细分重算弧长，不存 lengths）；`closed` 末点==首点等结构规则由 Reader 校验。`path` 的 `path` 字段只是存储名，不进 `RequiredAtlasRegions`、不要求 `--atlas`。

#### `path` 约束（`type:"path"` 或 4.2 根级 `path[]`）

- 允许字段/默认值与 25A §15.2 相同：`bones`、`target`（**slot 名**，setup 附件须为 PathAttachment）、`positionMode`（percent/fixed）、`spacingMode`（length/fixed/percent/proportional）、`rotateMode`（tangent/chain/chainScale）、`rotation`、`position`、`spacing`、`rotateMix`、`translateMix`；`skin:true` 不支持。
- 映射：字段名/枚举/数值原样；`rotation` 是度，按 Y 镜像**取反**（Reader 转弧度）；`position`/`spacing`/mixes 不取反。`target` 的 slot 存在性/setup 附件校验交给 Reader 输出校验。

#### Spine 4.2 physics 约束 → Stone §17（自研模型，非逐比特兼容）

| Spine 4.2 字段 | Stone §17 字段 | 映射/规则 |
|---|---|---|
| `name`, `order`, `bone` | 同名 | 直接映射；`bone` 必须存在；同名约束唯一。 |
| `x`, `y`, `rotate`, `scaleX`, `shearX`（number 0..1，缺省 0） | 同名 **bool** 开关 | `0→false`、`1→true`；`0<f<1` → `PHYSICS_CHANNEL_INFLUENCE_UNSUPPORTED`（严格 ERROR / best-effort 按 >0 启用近似并 SKIP 诊断）；也接受 bool 别名；至少一个通道启用，否则 `VALUE_OUT_OF_RANGE`。 |
| `strength`（默认 100） | `strength` | 输入值；缺省显式写 100。 |
| `damping`（Spine 默认 1） | `damping` | 输入值；缺省显式写 **1**（Stone §17 自身默认 10，故显式补齐以保留 Spine 默认）。 |
| `inertia`（Spine 默认 1） | `inertia` | 输入值；缺省显式写 **1**（Stone 自身默认 0）。 |
| `mass`（默认 1） | `mass` | 输入值；缺省显式写 1。 |
| `mix`（默认 1） | `mix` | 输入值；缺省显式写 1。 |
| `limit`（Spine 默认 5000） | `limit` | 输入值；缺省显式写 **5000**（Stone 自身默认 1e6）。 |
| `gravity`（标量，默认 0） | `gravity:[x,y]` | 标量 → `[v,0]`（仅 X 分量；记 `PHYSICS_SCALAR_VECTOR_AS_X` INFO）；扩展接受 `[x,y]` 数组 → `[x,−y]`（世界向量 Y 镜像）。 |
| `wind`（标量，默认 0） | `wind:[x,y]` | 同 gravity。 |
| `fps`（默认 60） | — | Stone §17 固定 120Hz 子步、无 fps 字段 → `PHYSICS_FPS_IGNORED` INFO（语义不逐比特）。 |
| `inertiaGlobal`/`strengthGlobal`/`dampingGlobal`/`massGlobal`/`windGlobal`/`gravityGlobal`/`mixGlobal` | — | 全局时间轴开关：false/0 忽略；true → `PHYSICS_GLOBAL_TIMELINE_UNSUPPORTED`（默认 ERROR / best-effort SKIP）。 |
| `skin:true` | — | `CONSTRAINT_SKIN_UNSUPPORTED`。 |

- **限制**：Spine 4.2 physics 的积分模型/单位/惯性采样/固定步长与 Stone §17 自研弹簧**不逐比特一致**；本工具只做数据映射。通道影响系数是小数的 Spine 输入无法在 Stone bool 开关中精确表达（严格模式报错，best-effort 近似）。`fps` 被忽略。物理约束不参与 `UpdateWorldTransform` 的普通求解；需按 §17 调 `Skeleton.AdvancePhysics(dt)`（importer 只写数据）。

### 7.8 P3a-2b：约束 mix 时间轴（Spine 4.x → Stone §18）

Stone 输出形状（§18）：`animations.<a>.constraints.<name>.<channel> = [{time, value, curve?}]`；通道按约束类型限定：`ik→mix`；`transform→旧 rotateMix/translateMix/scaleMix/shearMix 或 2026-12-20 起官方六 mix（mixRotate/mixX/mixY/mixScaleX/mixScaleY/mixShearY，可负 [-1,1]）`；`path→rotateMix/translateMix`；`physics→mix`。

**接受两种输入形状（同动画可混用，合并进同一个 Stone `constraints` 对象）：**
1. **Stone 形状**：`animations.<a>.constraints.<name>.<channel> = [{time,value,curve?}]`（值必填；`type` 用顶层 `constraints[]` 的 type）。
2. **Spine 原生动画段**（自动转换为上述通道数组）：
   - `ik`: `{ "<name>": [{time, mix?, curve?, bendPositive?, softness?, compress?, stretch?, uniform?}] }` → `constraints.<name>.mix/softness/bendPositive/compress/stretch/uniform`（2026-12-21 起非 mix 属性转为 `ConstraintPropertyTimeline`；bool 通道阶梯生效）。
   - `transform`: 官方 4.x 形状 `{ "<name>": [{time, mixRotate?, mixX?, mixY?, mixScaleX?, mixScaleY?, mixShearY?, curve?}] }` → 拆成 6 条通道；缺 `mixY` 继承 `mixX`、缺 `mixScaleY` 继承 `mixScaleX`；`curve` 同一 key 各通道共用；负值允许（[-1,1]）。也兼容旧形状 `[{time, rotateMix?, translateMix?, scaleMix?, shearMix?, curve?}]` → 拆成旧 4 通道（缺省 1）。两形状都输出 `[{time,value,curve?}]`。
   - `path`: 官方 `mix` 数组接受 `mixRotate`/`mixX`（映射为 rotateMix/translateMix）及旧 `rotateMix`/`translateMix`；`position`/`spacing` → `constraints.<name>.position/spacing`（`ConstraintPropertyTimeline`）。也接受 name 直接为数组或直接 `rotateMix`/`translateMix` 标量通道数组。
   - `physics`: `{ "<name>": { "mix": [{time, value?|mix?, curve?}], <other channel>: [...] } }` → `constraints.<name>.mix`（`value`/`mix` 别名，缺省 1）；其它通道（strength/damping/inertia/mass/wind/gravity/reset 等）→ `CONSTRAINT_NONMIX_TIMELINE_UNSUPPORTED`。
   - `attachments`: 官方 `attachments.<skin>.<slot>.<attachment>.deform` → Stone `deform`（仅非加权 mesh；`offset` 为浮点数组起始下标；缺 vertices 的 key 全 0；Y 取反）。加权 mesh → `WEIGHTED_DEFORM_UNSUPPORTED`。事件 keyframe 的内联 `int`/`float`/`string` 现直通输出（缺省用事件定义值）。

- 校验：未知约束名 → `REF_NOT_FOUND@...constraints.<name>`；该 type 不允许的通道 → `CONSTRAINT_CHANNEL_UNSUPPORTED`；非对象/非数组/缺 value/非数字 → `TYPE_MISMATCH`/`MISSING_FIELD`；标量越界/非有限由 Reader 校验（`VALUE_OUT_OF_RANGE`/`NON_FINITE_NUMBER`）；time 严格递增（`TIME_NOT_INCREASING`）；curve 同骨通道（linear/stepped/Bezier、末帧 curve 丢弃 Warning）。
- 值不取反（mix 标量 0..1、Y 无关）；时间轴合并后由 Reader `ConstraintMixTimeline` 应用为 `ConstraintInstance` 的 per-frame override；`SetToSetupPose` 清空 override 回落到 Data mix。报告新增计数 `constraintTimelines`（通道数）与 `constraintKeyframes`。

**2026-12-21 atlas rotate:90**：`SpineAtlasConverter` 接受 rotate 90/true，输出 `.skatlas rotate:true` 并记录 `RegionInfos`；importer 将官方 mesh regionUV 转为页 UV（含旋转映射）；Runtime `SkeletonAtlasParser`/`RegionAttachment`/`SkeletalRenderDataBuilder`/Editor viewer 均支持 rotate 90（180/270 仍不支持）。`spineboy-pro` 二进制：**PASS，skipped=0**，atlasRegions 30→40。

**2026-12-20 官方 4.2 JSON 兼容（legacy42）**：importer 接受官方 `rgba2/rgb2` 的 `light`/`dark` 十六进制关键帧（拆主色+暗色）、lowercase 骨骼通道（translatex/scaley/...）、附件 `name`、skin bones/constraints 字段（警告并忽略皮肤粒度语义）、`skin:true` 骨骼/约束（告警但按普通导入）、path 非标准控制点数归一化（按 lengths）、事件多 payload 投影。Editor 导入默认 best-effort（CLI 仍 strict）；legacy42 无 atlas：PASS，30 骨/7 槽/2 动画/10 约束，`issues: 12 (error=0, skipped=0, warning=8)`，`deformTimelines=2`；官方 attachments deform（`offset` 归一化；非加权 2V + 加权 2I）与事件关键帧内联 int/float/string 已支持。回归 P4V17h。

**自编 `hero_mix_spine4.3.json`**：12 骨 / 2 slot / 2 附件（region+path）/ 5 约束（`ik_leg`, `xf_follow`, `path_main`, `phy_sway`, `phy_tail`）；动画 `timeline` 用 Stone `constraints` 形状（9 条通道/27 keys；`ik_leg.mix` 首帧 `stepped`），`native` 用 Spine 原生 `ik/transform/path/physics` 段（8 条/24 keys；transform 中间 key 省略字段按默认 1 补齐）。smoke 断言：PathAttachmentData 7 控制点、两种输入形状的时间轴值/评估、`ConstraintInstance.GetEffectiveMix` 在 t=.25/.5 的 9 项取值、`SetToSetupPose` 清 override、physics 通道小数的严格 ERROR 与 best-effort 近似（MIX-01..17）。`phy_sway`/`phy_tail` 的 Spine 4.2 映射断言见 MIX-07/08。

## 8. `.atlas` → `.skatlas` 简易转换

- **支持的输入**：4.x 多页文本；页属性 `size`（必填）、`format: RGBA8888`、`filter: Linear,Linear|Nearest,Nearest`、`repeat: none`、`pma: false`；区域用 `bounds: x,y,w,h` + `offsets: left,bottom,origW,origH`（4.1+）**或** `xy: x,y` + `size: w,h` + `orig`/`offset`（旧式）。
- **输出**：Stone `.skatlas` v1（未旋转/未裁剪/`index:-1`/`pma:false`）；页名 = 输出 atlas 所在 Content 相对目录 + 源页文件 basename（去扩展名）；**若与骨骼基名相同则追加 `_tex`**。例如输出 `Content/Characters/hero.atlas.skatlas` + 源页 `hero_tex.png` → 页资源名 `Characters/hero_tex`（**`.png` 不得在页名里**）。默认导入 atlas 输出名为 `<stem>_atlas.skatlas`。
- **拒绝/诊断**：`pma:true` → `PMA_UNSUPPORTED`；`rotate: 90/true` 已支持（2026-12-21；`RegionInfos` + mesh regionUV→page UV 旋转映射）；`rotate: 180/270` 仍 → `UNSUPPORTED_ROTATE`；trim → `UNSUPPORTED_TRIM`；`index != -1` → `UNSUPPORTED_REGION_INDEX`；filter MipMap/混合 → `UNSUPPORTED_FILTER`；`repeat` 非 none → `UNSUPPORTED_REPEAT`；format 非 RGBA8888 → `UNSUPPORTED_FORMAT`；未知页/区域属性 → `UNKNOWN_ATLAS_FIELD`；区域越界/缺 size/缺 xy → `ATLAS_SYNTAX`/`REGION_OUT_OF_PAGE`。默认严格模式 Error；`--best-effort` 跳过并记 Skipped；`pma:true` 的页在 best-effort 下仍整页跳过（无法正确表示）。
- 生成的 `.skatlas` 会先经 `SkeletonAtlasParser.Parse` 读回校验再写出。
- 纹理文件不复制（无 `--copy-textures`）：请自行把 PNG 放到页资源名对应路径（`Content/Characters/hero_tex.png`）。

## 9. 资源命名推导（需要与工程内容一致）

- **skeleton 资源名**：`--skeleton-name` 缺省时由 `--out` 路径推导：取最后一个 `/Content/` 之后的部分（去最后扩展名）；否则取文件名去扩展名。例：`Content/Characters/hero.skel` → `Characters/hero`（仅写进 `SkeletonData.Name`/校验参数；JSON 顶层不存 skeleton 名）。
- **skeleton.atlas**：`--atlas-name` 缺省：若给了 `--out-atlas`，取其路径 Content 相对去最后扩展名（`Content/Characters/hero.atlas.skatlas` → `Characters/hero.atlas`）；否则 `<skeleton>.atlas`。
- **页资源名**：由 `--out-atlas` 的 Content 相对目录 + 源页文件 basename 决定（见 §8）。
- 命名规则按 25A §2：`.skel` 资源名 `Characters/hero`、图集资源名 `Characters/hero.atlas`、页 `Characters/hero_tex` 三者（及全工程其它资产）不得重名；本工具的 smoke 用 `hero41_legacy` + 示例 atlas（`body`/`tip` 两区域都存在于示例 atlas）验证。若 `--atlas` 提供，所有 region/mesh 的 `path` 必须在图集存在，否则 `REGION_NOT_FOUND`（不会写出会坏绑定的 .skel）。

## 10. 自编夹具、golden 与 smoke harness

| 夹具 | 覆盖 | 主要断言（详见 `SelfTestRunner.cs`） |
|---|---|---|
| `hero_spine4.2.json` → `golden/hero_spine4.2.skel` | P1：3 骨/3 slot/region/skin/3 events/2 animations；rotate+translate+scale+shear；attachment 时间轴；Bezier+stepped | 骨骼/附件 Y 翻转；Bezier 进度 → −18.1442°；translate.y −4；shear 双向取反；attachment null；events；duration |
| `hero_mesh_spine4.2.json` → `golden/hero_mesh_spine4.2.skel` | P2-A：多皮肤 alt/default 乱序；weighted 4v/2tri；unweighted alt/default；badge；tag region；swap + 加权 mesh deform | 加权扁平解码、骨索引→名字、权重 .25/.75、局部 y 取反、hull 数字→索引、edges INFO、skin 顺序、RequiredAtlasRegions；MESH-19/20：swap.deform 对加权 cloak（V4）的偏移 `[4,0,4,0,0,6,0,6]`（Y 镜像） |
| `hero_ik_spine4.3.json` → `golden/hero_ik_spine4.3.skel` | P2-B：15 骨/6 约束（2 IK+4 Transform）/4.3 constraints[]；文件序≠求解序 | 求解序、IK bendPositive 取反、Transform target→source、offset 取反、mix/local/relative、Skeleton 构造+更新烟测 |
| `hero41_legacy.json` → `golden/hero41_legacy.skel` | 4.1：transform 继承字段；根级 ik/transform 数组；slot color | 继承 NoScale、根数组按输入序合并、求解序 xf(1)→ik(2)、target→source、offset 取反 |
| `hero_p2c1_spine4.2.json` → `golden/hero_p2c1_spine4.2.skel` | **P2-C1 复合用例**：5 槽/4 骨/5 附件（mesh+2 region+point+bbox）；`fx` 动画含槽颜色 rgba/rgb/alpha、inherit、deform、drawOrder | 结构/计数/RequiredAtlasRegions；颜色/inherit/deform/drawOrder 时间轴求值；真实 `Skeleton`+`SkeletalAnimationState` 在 t=0/.25/.5/.75/1 采样：tip 世界、颜色字节、pivot.Inherit、deform 偏移、DrawOrder、point 世界/角、bbox 世界顶点、body mesh 世界顶点逐项对齐 hero_fx README（P2C1-01..22） |
| `hero_top_spine4.2.json` → `golden/hero_top_spine4.2.skel` | **P3a-1 复合用例**：5 slot/1 骨；`dark` ff8040ff/白/6 位归一化；`rgba2`(dark)+`rgb`/`alpha`(light) 共存；`rgba`(light)+`rgb2`(dark) 共存；四 blend（normal×2/additive/multiply/screen） | slot.dark 解析；blend 枚举与输出省略 normal；`SlotColorTimeline` 5 条/评估；真实 Skeleton 在 5 个时刻的 `Slot.Color`/`Slot.DarkColor` 字节；SetToSetupPose 复位；rgba2+rgb2 → DUPLICATE_CHANNEL（TOP-01..13） |
| `hero_mix_spine4.3.json` → `golden/hero_mix_spine4.3.skel` | **P3a-2b 复合用例**：12 骨/2 slot/2 附件（region+path）/5 约束（ik, transform, path, physics×2）；动画 `timeline`（Stone `constraints` 形状，9 通道/27 keys，含 stepped）与 `native`（Spine 原生 `ik/transform/path/physics` 段，8 通道/24 keys，缺省字段补齐 1） | PathAttachmentData（7 点/constantSpeed）；path 约束；Spine 4.2 physics→§17 各字段（通道 bool、默认值补齐、gravity/wind 标量→向量、数组 Y 镜像）；时间轴值/Evaluate；运行时 `GetEffectiveMix`（t=.25/.5 共 18 值）；SetToSetupPose 清 override；physics 小数通道严格 ERROR + best-effort 近似（MIX-01..17） |
| `unsupported_p2c.json`（负例） | linkedmesh/clipping 附件；slider 约束；alpha2 槽时间轴；IK 关键帧非 mix 字段 bendPositive；ik 约束的非法通道 rotateMix | 严格：7 ERROR 且不产出；best-effort：7 SKIPPED、0 error；输出经 Reader 读回：2 骨/1 slot/1 skin/1 region/1 ik 约束（ik_leg）；wave 保留 root.rotate + ik_leg.mix 时间轴（UNS-13 独立严格用例验证 ghost → REF_NOT_FOUND） |
| `bad_version.json`（负例） | `spine: 5.0.1` | `UNSUPPORTED_SPINE_VERSION`，不产出 |
| `atlas/hero_spine4.atlas` → `golden/hero_spine4.skatlas` | 2 页 3 区域；bounds/offsets + 旧式；Linear/Nearest；edges INFO | 页名/尺寸/filter、区域 xy/size、RegionSizes、与 `.skatlas` Parser 读回一致 |

Smoke 结果（本次）：

```text
SPINEIMPORT_SMOKE_PASS 156
```

命令：`dotnet run --project tools/StoneEngine.SpineImport/StoneEngine.SpineImport.csproj -c Debug -- --self-test`（或构建后直接运行 exe `--self-test`）。
覆盖 153 项：hero 26 项（含 golden）+ mesh 21 项（含 golden）+ IK 15 项（含 golden）+ legacy 11 项（含 golden）+ **P2-C1 复合用例 23 项** + **P3a-1 复合用例 14 项** + **P3a-2b 复合用例 18 项** + 负例 13 项 + atlas 12 项（含 golden）= 153（各复合用例计数均含 golden 断言）。

**golden 更新方式（开发用）**：设置环境变量 `SPINEIMPORT_UPDATE_GOLDEN=1` 后运行 `--self-test`；它会把（换行归一化后的）实际输出写入 `Fixtures/golden/` 并仍做比较。仓库已提交的 golden 为无该环境变量时比较用；普通运行不应设置该变量。

## 11. 验证记录（命令 / 结果）

所有命令在仓库根 `D:\StoneEngine` 执行；完整输出见 `.temp/skeletal-import/`。

| 检查 | 命令 | 结果 |
|---|---|---|
| 工具构建 | `dotnet build tools/StoneEngine.SpineImport/StoneEngine.SpineImport.csproj -c Debug -v m --nologo -nodeReuse:false` | **0 errors / 工具自身 0 warning**（依赖工程有既有 warning，总 272） |
| smoke | `dotnet run --project tools/StoneEngine.SpineImport/StoneEngine.SpineImport.csproj -c Debug --no-build -- --self-test` | `SPINEIMPORT_SMOKE_PASS 156`，exit 0 |
| CLI 成功（无 atlas） | `StoneEngine.SpineImport.exe --spine .../hero_spine4.2.json --out .temp/skeletal-import/cli/Content/Characters/hero.skel --report .../hero.import.txt` | exit 0；CLI 输出与 golden SHA-256 完全一致（`ACEA3F2C…`）；`skeleton.atlas=Characters/hero.atlas` |
| CLI 成功（legacy + atlas） | 见 §4 示例（`hero41_legacy.json` + `hero_spine4.atlas`） | exit 0；写出 `legacy.skel` 2193 B、`legacy.atlas.skatlas` 460 B；报告 INFO 说明 4.1 版本子集 |
| CLI 成功（P2-C1 复合） | `--spine .../hero_p2c1_spine4.2.json --out .../Content/Characters/hero_p2c1.skel --atlas-name Characters/hero_mesh.atlas --skeleton-name Characters/hero_p2c1` | exit 0；与 golden `hero_p2c1_spine4.2.skel` SHA-256 一致（`A7E46D6F…`） |
| CLI 成功（P3a-1 复合） | `--spine .../hero_top_spine4.2.json --out .../Content/Characters/hero_top.skel --atlas-name Characters/hero_top.atlas --skeleton-name Characters/hero_top` | exit 0；与 golden `hero_top_spine4.2.skel` SHA-256 一致（`FBED7D83…`） |
| CLI 成功（P3a-2b 复合） | `--spine .../hero_mix_spine4.3.json --out .temp/skeletal-import/cli/Content/Characters/hero_mix.skel --atlas-name Characters/hero_mix.atlas --skeleton-name Characters/hero_mix` | exit 0；与 golden `hero_mix_spine4.3.skel` SHA-256 一致（`4814917C…`）；报告 `constraints=5 pathAttachments=1 constraintTimelines=17 constraintKeyframes=51` |
| 严格负例 | `--spine .../unsupported_p2c.json --out .../u.skel` | exit 2；列出 7 条 ERROR（linkedmesh、clipping、slider、alpha2、bendPositive×2、ik_leg.rotateMix）；不创建输出 |
| `--best-effort` 负例 | 同上 + `--best-effort` | exit 0；SKIPPED=7、0 error；输出经 Reader 读回（2 骨/1 slot/1 region/1 ik 约束；wave 保留 root.rotate + ik_leg.mix 2 keys） |
| 版本闸门 | `bad_version.json`（self-test 内） | `UNSUPPORTED_SPINE_VERSION`，不产出 |
| Reader 读回 | 转换器内每次写出前 `SkeletonJsonReader.Parse`；smoke 再逐夹具 Parse | 全部成功；错误码/路径一致 |
| atlas 读回 | `SkeletonAtlasParser.Parse` 生成校验 + smoke 断言 | 2 页 3 区域一致；pma:true 负例 ERROR |

## 12. 已知限制 / 后续扩展点

- **P3a-2b 已实现**（v1.6 §17 physics + v1.7 §18 约束 mix 时间轴）：`path` 附件 + `path` 约束（字段/枚举同 §15.2，rotation 取反）；Spine 4.2 physics 约束 → Stone §17（自研模型，**不逐比特兼容**；通道系数 0/1→bool、小数 → `PHYSICS_CHANNEL_INFLUENCE_UNSUPPORTED`，best-effort 按 >0 近似；数值缺省按 Spine 默认显式补齐 strength100/damping1/inertia1/mass1/mix1/limit5000；gravity/wind 标量→`[v,0]`、数组→`[x,−y]`；fps Info 忽略；`*Global` 开关不支持）；约束 mix 时间轴（Stone `constraints` 形状 + Spine 原生 `ik/transform/path/physics` 段 → 统一 `constraints.<name>.<channel>`）。
- **仍不在本版子集**（默认 ERROR / best-effort SKIP，见 §6.1）：`linkedmesh`/`clipping` 附件；加权 bbox；`rgb3`/`alpha2`；约束非 mix 时间轴（IK bend/softness、physics strength/damping/…、path position/spacing、`*Global`）；`slider` 约束；`skin:true`；非 default deform 皮肤段；事件 audio/关键帧内联载荷；逐分量曲线；atlas pma/rotate/trim/index/MipMap 等。
- **physics 限制**：Spine 4.2 physics 的积分/惯性采样/固定步长（fps=60）与 Stone §17 自研弹簧（固定 120Hz、不同默认值/公式）不一致；导入只做数据映射。Stone physics 约束需 `Skeleton.AdvancePhysics(dt)` 才积分（不参与普通 `UpdateWorldTransform`）。
- **Spine 4.0–4.3 版本差异**：只识别已冻结子集里与本任务相关的形态（`transform` vs `inherit`；根级 `ik/transform/path/physics` 数组 vs `constraints[]+type`；动画原生约束段 vs Stone `constraints`）；`slider`、skin-specific 数组、缺省字段差异等按文档诊断。
- **不校验**：`--atlas` 缺省时 region/mesh path 的绑定存在性（交给运行时/后续；给出 `--atlas` 时校验全部 region/mesh path 存在）；point/bbox/path 的 `path` 不进图集；Spine 导出中的 `name`/`images` 路径/音频/网格 `edges` 等非必要信息；`width/height` 等与 atlas 的一致性（仅用于回退）。
- **页 PNG 自动拷贝（2026-12-21）**：导入时从 atlas 源目录拷贝页 PNG 到输出 `.skatlas` 同目录（页资源名 + `.png`；若页名追加 `_tex` 则 PNG 同名 `_tex.png`）；缺失给 `PAGE_TEXTURE_MISSING` 警告并提示目标路径；不覆盖导出位置以外的文件。
- **坐标系/语义**：按 §5 数据镜像；不承诺与 Spine Runtime 逐比特一致；`skeleton.x/y` AABB 已忽略（固定根偏移 0，见 §5/§6.2）；`uvs` 原样透传的约定见 §5；约束 mix 标量/颜色不做 Y 翻转。
- **输入编码**：`File.ReadAllText(..., Encoding.UTF8)` 容忍 BOM；输出 UTF-8 无 BOM、LF（`\n`）换行、严格 JSON（无注释/尾逗号；未知输入字段默认诊断）。
- **未做性能基准**：JSON 解析/转换是离线工具，非热路径；大文件仅受 System.Text.Json 与内存限制，未加 25A 的 16MiB 上限（输入为可信美术导出）。

## 13. 与 25 号方案 / 25A 的对应关系

- 25 号方案 §6.4（Spine 4.x → .skel/.skatlas）与 §13 P2 的「最小自研 SpineImport + 4.x 自编夹具」；本工具已补齐 P1/P2-A/P2-B/P2-C1/P3a-1/P3a-2b 导入子集（P2-C2 的 path 附件/约束本轮亦补齐），并保留 linkedmesh/clipping、非 mix 约束时间轴、slider 等的明确未支持诊断。
- 25A **v1.7**（P1+P2-A+P2-B+P2-C1+P2-C2 + §16 P3a-1 + §17 physics + §18 约束 mix 时间轴）为输出 schema；本工具不修改 25A，也不引入新字段；输出格式为 `format:"stone-skeleton", version:1`，经 `SkeletonJsonReader.Parse` 验证。
- 演示工程交叉索引：[templates/SkeletalDemo/README.md](../../templates/SkeletalDemo/README.md) —— 用本导入器生成的 `hero48`（48 骨 / 4 mesh / 16 顶点 / 48 条 rotate 时间轴）做 300 个 `SkeletonRenderer` 共享 `SkeletonData` 的 FPS/托管内存压力 Demo。
- 相关文档：[25-skeletal-animation.md](25-skeletal-animation.md)、[25-skeletal-format-v1.md](25-skeletal-format-v1.md)、[25-skeletal-animation-review.md](25-skeletal-animation-review.md)。
- 第三方参考仅限公开文档（不执行/不复制代码）：Spine JSON export format、Atlas export format 的公开页面（见 25 号方案 §15 / 评审 03-render-assets §3.4）；本工具不包含任何 Spine Runtimes 源码或数据。

