# 25A. StoneEngine.Skeletal 数据格式 v1（`.skel` / `.skatlas`）—— 冻结稿

> 状态：**v1.0 冻结**（2026-12-19，P1-0 / task-12）；**P2-A 扩展已冻结（v1.1，2026-12-19，task-16）见 §12**；**P2-B 扩展已冻结（v1.2，2026-12-19，task-20）见 §13**；**P2-C1 扩展已冻结（v1.3，2026-12-19，task-24）见 §14**；**P2-C2 扩展已冻结（v1.4，2026-12-19，task-33）见 §15**；**P3a-1 扩展已冻结（v1.5，2026-12-20，task-38）见 §16**；**P3a-2（Physics）扩展见 §17（v1.6，2026-12-20）**；**P3a-2b 约束 mix 时间轴见 §18（v1.7，2026-12-20）**；**P3a-2b LinkedMesh 见 §19（v1.8，2026-12-20）**；**P3a-2b Clipping 见 §20（v1.9，2026-12-20，task-44）**；**P4 Physics 可选渲染插值见 §21（v1.10，2026-12-20）**；**P4 `.skelb` 二进制容器见 §22（v1.11，2026-12-20，task-47）**。
> P4 渲染（动态缓冲/统计/DebugDraw）见 [25-skeletal-p4-rendering.md](25-skeletal-p4-rendering.md)；实现/验收（Round 9 终局）：P0–P4 自动验收通过（ConsoleVerify PASS 2405 / FAIL 5 仅既有 SD01/02/05/09/10；SKEL 439/0、SKELBIN 29/0、P3B 7/7、P4V 17/17、SKELDBG 6/6；`--bench` pass=9/fail=0/blocked=1；SkeletalDemo run7 61.94fps/24.1MB PASS、`--validate` exit 0）；**H2 已修复**（Editor selfcheck exit 0/57 PASS）；H1 既有 5 条 SD FAIL 保留（不写全量回归全绿）；GPU 实屏/像素对拍与 F3/Profiler 人工待办，见 [implementation-status §19](reviews/25-skeletal-animation/implementation-status.md)。
> 与 [25-skeletal-animation.md](25-skeletal-animation.md) 的关系：**数据表示、值域、事件命名/参数契约、图集文法与资源命名以本文为准**；动画求值/约束/渲染语义仍以 25 号方案 §7 为准。
> **纯自研声明**：本格式、解析器与夹具均为团队原创；不依赖、不链接、不 vendor 任何 Spine 或第三方运行时；不含任何真实 Spine 导出或商业素材。Spine 公开格式只作为 P2 导入器（`tools/StoneEngine.SpineImport`）的公开参考，本格式不是其拷贝。
> **冻结规则**：v1 冻结后，任何破坏兼容的修改（新增 P1 读者必须认识的字段、改语义/默认值/值域/命名）必须同时提升 `version` 并更新本文与夹具。P2+ 字段按 §9 的预留名扩展；P1 读者遇到 P2 字段必须**显式报错**（`P2_NOT_SUPPORTED`），不得静默忽略或降级。

## 1. 通用约定

| 项 | 约定 |
|---|---|
| 编码 | UTF-8。读入器须容忍 UTF-8 BOM；写出器不得写 BOM。 |
| JSON | 严格 RFC 8259：无注释、无尾逗号；**重复键非法**；数字必须有限（拒绝 NaN/Infinity）；除 §4.6 的 attachment 时间轴 `name: null` 外，**不使用 `null`**（缺省 = 省略字段）。 |
| 坐标 | 1 单位 = 1 像素；+X 向右、+Y 向下（与引擎一致）；`skeleton.x/y`、骨骼局部坐标、region 偏移与顶点均为此坐标系。 |
| 角度 | 度（degree），加载时转弧度。正方向 = Y 向下坐标下的屏幕顺时针，等价于引擎行向量 `Matrix.CreateRotationZ(θ)`（`x' = x·cosθ − y·sinθ`，`y' = x·sinθ + y·cosθ`）。 |
| 时间 | 秒；JSON number；有效范围 `0 ≤ t ≤ 86400`。动画时长 = 该动画所有关键帧（含事件/插槽）`time` 的最大值，无关键帧为 0。 |
| 颜色 | 8 位十六进制字符串 `rrggbbaa`（可大小写，写出小写，禁止 `#`、禁止 6 位）。分量 0–255。 |
| 布尔/整数 | 必须是 JSON `true/false`（不是 0/1）；整数必须是 JSON 整数字面量，不得用 `1.0` 代替。 |
| 名称 | 普通名称（bone/slot/skin/attachment/animation/region）：非空字符串，≤128 字符，无控制字符、无首尾空白；作用域内按 **Ordinal** 唯一，引用也按 Ordinal。 |
| 事件名 | 额外约束：`^[A-Za-z_][A-Za-z0-9_]{0,63}$`，且必须是目标回调方法名（§4.5）。 |
| 资源名 | Content 相对路径去“最后一个扩展名”，`/` 分隔，无前导 `/`、无 `..`、无盘符；`^[A-Za-z0-9_][A-Za-z0-9_./-]*$`。 |
| 未知字段 | 默认**错误**（`UNKNOWN_FIELD`，带 JSON 路径，如 `bones[1].foo`）；P2 已预留字段/类型 → `P2_NOT_SUPPORTED`。 |

值域与上限见 §6；错误码见 §8。所有加载错误必须携带**来源文件 + JSON 路径/行号**（`.skatlas` 用物理行号）。

> 注意：本文中标为 `jsonc` 的代码块只用于**示意结构**（含 `//` 说明与 `...` 占位符）；真实 `.skel` 文件是严格 JSON，**不得含注释或省略号**。可加载的权威样例是夹具 `hero.skel`。

## 2. 资源命名约定（冻结；与 25 §6.2/§9 一致）

`ResourceManager` 以 **name 单键**注册、`Load<T>` 对类型不符直接抛异常（`ResourceManager.cs:142-153,188-193`），`AssetCatalog` 的 name = 相对路径去**最后一个**扩展名（`AssetCatalog.cs:153-159`）。因此 v1 强制三者互不重名：

| 文件（Content 下） | 资源名（name） | 类型（ManifestType） | 被谁引用 |
|---|---|---|---|
| `Characters/hero.skel` | `Characters/hero` | `SkeletonData` | `SkeletonRenderer.SkeletonAsset` |
| `Characters/hero.atlas.skatlas` | `Characters/hero.atlas` | `SkeletonAtlas` | `.skel` 的 `skeleton.atlas` |
| `Characters/hero_tex.png` | `Characters/hero_tex` | `Texture2D` | `.skatlas` 每页第一行（页名） |

规则：
1. 骨骼资源名 = `.skel` 去扩展名（`Characters/hero`）；图集资源名 = `.skatlas` 去扩展名（例如文档约定 `hero.atlas.skatlas` → `Characters/hero.atlas`；**2026-12-21 导入器默认输出 `<stem>_atlas.skatlas` → `<stem>_atlas`，页名同骨时 `<stem>_tex`**）。**不得**把图集命名为 `hero.skatlas`（会与 `.skel` 同名）。
2. `skeleton.atlas` 存**图集资源名**（`Characters/hero.atlas`），不存文件路径、不带扩展名。
3. `.skatlas` 每页第一行是该页**纹理资源名**（`Characters/hero_tex`，Content 相对去扩展名，不带 `.png`）；多页时每个页名都必须唯一，且都不得等于 `.skel`/`.skatlas` 的资源名。
4. 三者及所有页名在**整个工程**内不得与其他资产重名（`ResourceManager` 是全局 name 单键）；大小写不同视为不同名，但建议避免仅大小写不同的资源。
5. 导入器（P2）在写出 `.skel`/`.skatlas`/PNG 时必须校验并写入转换报告；夹具（[README](../../tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/README.md)）即按此命名：`hero.skel`、`hero.atlas.skatlas`、`hero_tex.png`，`skeleton.atlas = "Characters/hero.atlas"`，页名 `Characters/hero_tex`。
6. 夹具仓库位置 `tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/`；作为工程内容时放到 `Content/Characters/`，文件名不变，name 由上述规则生成。
7. 另见 25 §6.4/§9 的命名条目与评审 B03：**任何同名都会使 `Load<T>` 抛异常**；不要用“先注册哪个算哪个”的侥幸。

## 3. `.skel` 顶层对象

```jsonc
{
  "format": "stone-skeleton",        // 必填，精确匹配
  "version": 1,                        // 必填，整数 1
  "skeleton": { ... },                 // 必填，§4.1
  "bones": [ ... ],                    // 必填，非空，§4.2
  "slots": [ ... ],                    // 必填，可空数组，§4.3
  "skins": [ ... ],                    // 必填，§4.4
  "events": { ... },                   // 可选（默认 {}），§4.5
  "animations": { ... }                // 可选（默认 {}），§4.6
}
```

| 顶层键 | 必填 | 说明 |
|---|---|---|
| `format` | 是 | 必须精确等于 `"stone-skeleton"`（区分大小写）；否则 `BAD_FORMAT`。 |
| `version` | 是 | 整数 `1`；其他 → `UNSUPPORTED_VERSION`（不得静默降级）。 |
| `skeleton` | 是 | §4.1。 |
| `bones` | 是 | 非空数组，1..512；父索引必须小于子索引；**恰有一个根骨且为 `bones[0]`**。 |
| `slots` | 是 | `0..1024` 个；数组顺序 = 默认 draw order（索引小者先画）。可空数组。 |
| `skins` | 是 | P1 必须恰好 1 个、名为 `default`；多皮肤/非 default → `P2_NOT_SUPPORTED`。**P2-A（§12.1）起允许多皮肤，仍须含 `default`（位置任意）**；P1 单 default 文件继续有效。 |
| `events` | 否 | 对象；事件名 → 事件默认参数（§4.5）。 |
| `animations` | 否 | 对象；动画名 → 动画（§4.6）。可为 `{}`（setup-only 资产）。 |
| `constraints` | P2 | P1：省略或 `[]` 视为无；非空 → `P2_NOT_SUPPORTED`（结构见 §9）。 |
| 其他键 | — | `UNKNOWN_FIELD`。 |

P1 完整示例 = 夹具 [`hero.skel`](../../tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/hero.skel)（2 骨/2 region/1 事件/2 动画）；其内容与期望值见 §7。

## 4. 对象定义

### 4.1 `skeleton`

| 字段 | 类型 | 必填 | 默认 | 说明/值域 |
|---|---|---|---|---|
| `atlas` | string | 是 | — | 图集**资源名**（§2），必须与 `.skel` 资源名、所有页名不同。 |
| `x`, `y` | number | 否 | 0 | setup 根位置偏移（px），有限，`[-1e7, 1e7]`；按 25 §7.2 组合进根世界变换。 |
| `width`, `height` | number | 否 | 0 | setup 名义 AABB 尺寸；仅编辑器/调试提示，**不参与裁剪/命中/渲染**；`[0, 1e7]`。 |
| `fps` | number | 否 | 30 | `(0, 240]`；仅编辑器时间轴与后续 sequence 展开用，**不影响秒制采样**。 |
| `hash` | string | 否 | — | ≤128 字符；不透明、仅信息用途，读取器不校验内容。 |

### 4.2 `bones[]`

| 字段 | 类型 | 必填 | 默认 | 说明/值域 |
|---|---|---|---|---|
| `name` | string | 是 | — | 唯一名称。 |
| `parent` | string | 否 | 无（根） | 必须指向前面的骨；恰有一个根且是 `bones[0]`。 |
| `length` | number | 否 | 0 | `[0, 1e7]` px；仅调试绘制/IK 长度用，不直接改变渲染几何。 |
| `x`, `y` | number | 否 | 0 | 相对父骨的局部平移（px），`[-1e7, 1e7]`。 |
| `rotation` | number | 否 | 0 | 局部旋转（度），`[-360000, 360000]`。 |
| `scaleX`, `scaleY` | number | 否 | 1 | `[-1000, 1000]`，**允许 0 与负数**（镜像）；0 时矩阵奇异，分解归运行时约定（25 §7.2）。 |
| `shearX`, `shearY` | number | 否 | 0 | 局部斜切（度），`[-360000, 360000]`。语义见 25 §7.2 的冻结公式。 |
| `inherit` | string | 否 | `"normal"` | 枚举：`normal`, `onlyTranslation`, `noRotationOrReflection`, `noScale`, `noScaleOrReflection`（严格小驼峰）；其他 → 错误。 |
| `skin` | bool | P2 | — | 仅皮肤系统（P2）；P1 出现 `true` → `P2_NOT_SUPPORTED`（出现 `false` 可接受）。 |

- 局部矩阵/继承/分解的数学以 25 §7.2 为准（v1 数据只承载上述字段，角度为度、Y 向下）。
- 未出现于表中的字段一律未知字段。

### 4.3 `slots[]`

| 字段 | 类型 | 必填 | 默认 | 说明/值域 |
|---|---|---|---|---|
| `name` | string | 是 | — | 唯一名称。 |
| `bone` | string | 是 | — | 必须引用已有骨名。 |
| `attachment` | string | 否 | 无 | setup 姿态附件名（在该 slot 的 skin 中查找）；省略 = 无附件（不绘制）。 |
| `blend` | string | 否 | `"normal"` | 枚举：`normal`, `additive`, `multiply`, `screen`。P1 仅支持 `normal`；**P3a-1 §16 起四值均支持**（未知字符串 `UNSUPPORTED_BLEND`）。 |
| `color` | string | 否 | `"ffffffff"` | slot 基础 RGBA tint（`rrggbbaa`）。顶点色 = 该色 × 附件色 × 组件 Tint（运行时语义）。 |
| `dark` | string | 否 | `"ffffffff"` | 双色染色暗色（rrggbbaa）；**P3a-1 §16 起支持**（P1 出现 → `P2_NOT_SUPPORTED`）；RGB 非白才启用双色。 |

- 数组下标即 slot 索引；`slots` 顺序即默认 draw order。
- P1：`slot.attachment` 非空时必须在 `default` skin 的该 slot 下能找到（否则 `ATTACHMENT_NOT_FOUND`）。

### 4.4 `skins[]`、附件与 `region`

```jsonc
skins: [
  { "name": "default", "attachments": {
      "<slotName>": { "<attachmentKey>": { "type": "region", ... } }
  } }
]
```

| 字段 | 类型 | 必填 | 默认 | 说明 |
|---|---|---|---|---|
| `skins[].name` | string | 是 | — | P1 只允许恰好一个 `default`。 |
| `skins[].attachments` | object | 是 | — | slot 名 → 附件 key → 附件对象。`slotName` 必须存在于 `slots`。 |
| 附件 `type` | string | 否 | `"region"` | P1 只允许 `region`；`mesh/linkedmesh/point/boundingbox/clipping/path` → `P2_NOT_SUPPORTED`。 |

**region 附件字段**：

| 字段 | 类型 | 必填 | 默认 | 说明/值域 |
|---|---|---|---|---|
| `type` | string | 否 | `"region"` | 见上。 |
| `path` | string | 否 | 附件 key | 对应 `.skatlas` 区域名（不含页面名）；绑定必须在 `SkeletonAtlas` 找到，否则 `REGION_NOT_FOUND`（不得静默跳过）。 |
| `x`, `y` | number | 否 | 0 | **四边形中心**相对 slot 骨原点的偏移（px），`[-1e7, 1e7]`。 |
| `rotation` | number | 否 | 0 | 绕四边形中心旋转（度），`[-360000, 360000]`。 |
| `scaleX`, `scaleY` | number | 否 | 1 | 绕中心缩放，`[-1000, 1000]`（0/负允许）。 |
| `width`, `height` | number | 是 | — | 未缩放前的四边形尺寸（px），`(0, 1e7]`。 |
| `color` | string | 否 | `"ffffffff"` | 附件 RGBA tint。 |

**region 几何（冻结）**：

- 局部四角 = `(±width/2, ±height/2)` → 按 `(scaleX, scaleY)` 缩放 → 按 `rotation` 旋转 → 加 `(x, y)` → 用 slot 所属骨的世界矩阵变换到世界。
- 顶点 UV（页坐标原点在**左上**，`+u` 右、`+v` 下：`u = pageX / pageW`，`v = pageY / pageH`）：
  `localTopLeft → (xy.x/W, xy.y/H)`；`TopRight → ((x+w)/W, y/H)`；`BottomRight → ((x+w)/W, (y+h)/H)`；`BottomLeft → (x/W, (y+h)/H)`。
- 夹具 setup 几何（验算用）：`body`（root，`x=16,y=8,w=32,h=16`）→ 世界矩形 `[0,32]×[0,16]`；`tip`（arm 在 `(16,16)`，`x=-8,y=8,w=16,h=16`）→ `[0,16]×[16,32]`；合计即 32×32 的「上红 / 左下绿 / 右下透明」。

**查找规则**：setup 附件按 `(slot, slot.attachment)` 查找：先当前皮肤，再 `default` 皮肤；P1 只有 `default`。**加载期校验** `slot.attachment` 与 `animations.*.slots.*.attachment` 引用的名字在 `default` skin 中存在。

### 4.5 `events` 与事件命名/参数契约（冻结，解决评审 RC-02）

**结论（RC-02 选项③，侵入性最低、零反射改动）**：**事件键 = 目标回调方法名**。`ScriptEventMethodReflection.TryFindMethod` 以 `m.Name == name`（Ordinal，精确）匹配、不读 `[EventCallback(Label=…)]`（`ScriptEventMethodReflection.cs:195-230`）；v1 直接沿用既有的“.anim 事件名=方法名”约定，不新增 payload 类型、不改反射。

```jsonc
"events": { "OnFootstep": { "int": 1, "float": 0, "string": "" } }
```

| 字段 | 类型 | 必填 | 默认 | 值域 |
|---|---|---|---|---|
| 键（事件名） | string | 是 | — | `^[A-Za-z_][A-Za-z0-9_]{0,63}$`；**即目标 `[EventCallback]` 方法名**；不得重名；不得为 C# 保留字。 |
| `int` | 整数 | 否 | 0 | Int32（`-2147483648..2147483647`）；JSON 整数字面量。 |
| `float` | number | 否 | 0 | 有限；`[-1e6, 1e6]`。 |
| `string` | string | 否 | `""` | ≤1024 字符，不得含 `\u0000`。 |

**单参数约束（v1 硬约束）**：`int`、`float`、`string` 三者中**至多一个**为非默认值（non-default：`int != 0`、`float != 0`、`string.Length != 0`）；若两个及以上非默认 → 加载错误 `EVENT_PAYLOAD_AMBIGUOUS`。原因：Core `AnimationEvent` 只承载单个 `ArgumentKind/Argument`（`Core/ScriptEventArgumentKind.cs:85-131`）。需要多值请拆成多个事件（不同方法名）或在 string 内编码。

**派发契约**（P1 必须按此实现；`SkeletonEventDispatcher`）：

| 回调签名（`[EventCallback]`，public 实例，0/1 参） | 传入 |
|---|---|
| `void M()` | 无参数直接调用。 |
| `void M(int v)` | 事件定义 `int` 字段。 |
| `void M(float v)` | 事件定义 `float` 字段。 |
| `void M(string v)` | 事件定义 `string` 字段。 |
| `void M(Node n)` | 挂载节点。 |
| `void M(AnimationEvent e)` | `new AnimationEvent(time, eventName, kind, argument)`：`time` = 事件关键帧时间（秒，≥0）；`Name` = 事件名（= 方法名）；`kind/argument` = 唯一非默认字段；三者全默认 → `ScriptEventArgumentKind.None` 且 `argument = null`。 |

- 按方法名 + 参数种类调用现有 `TryFindMethod(node, name, kind, out …)`；未找到/签名不符：**告警一次（按事件名去重）**，不抛、不中断播放，不缓存 `MethodInfo`/实例（热重载安全，参照 `AnimationEventDispatcher.cs:17-71`）。
- 反射派发有分配 → **事件帧不纳入 0 B/frame 断言**（与评审 RC-02/RC-09 一致）。
- 事件关键帧（§4.6）只引用 `events` 中存在的键；未定义 → `REF_NOT_FOUND`。
- v1 不支持 `audio` 字段（P3 再留）；未知字段 → `UNKNOWN_FIELD`。
- **连带修订**：25 号方案 §10 的 `footstep`/`OnFootstep` 示例与 §6.1 的 `events` 示例应改为键 `OnFootstep`（或任何方法名）；`footstep` 不是合法目标方法名。本文为事件契约的权威来源。

### 4.6 `animations`、关键帧与曲线

`animations`: 动画名（唯一，≤128）→ 动画对象。P1 动画对象允许的键：`bones`、`slots`、`events`；P2 键：`deform`、`drawOrder`、`constraints`（P1 出现 → `P2_NOT_SUPPORTED`）。

| 时间轴 | 关键帧 | P1? |
|---|---|---|
| `bones.<bone>.rotate / translate / translateX / translateY / scaleX / scaleY / shearX / shearY` | `{ time, value, curve? }` | ✅ |
| `bones.<bone>.inherit` | `{ time, value: inherit 枚举字符串 }`，无 curve | P2 |
| `slots.<slot>.attachment` | `{ time, name: string|null }`，无 curve | ✅ |
| `slots.<slot>.rgba / rgb / alpha / rgb2 / rgba2` | `{ time, value: number 或 number[], curve? }` | P2 |
| `deform` / `drawOrder` / 约束时间轴 | — | P2（§9） |
| `events` | `{ time, name }`，无 curve | ✅ |

**关键帧 `{ time, value, curve? }`**

| 字段 | 类型 | 必填 | 说明 |
|---|---|---|---|
| `time` | number | 是 | 秒，`[0, 86400]`；**严格递增**（事件时间轴例外，非递减）。 |
| `value` | number / 2 元 number 数组 | 是 | 标量时间轴→number；`translate`→`[dx, dy]`；见下表。 |
| `curve` | `"stepped"` 或 `[cx1,cy1,cx2,cy2]` | 否 | 缺省=线性；作用于**本关键帧→下一关键帧**（最后关键帧**必须省略**，否则 `CURVE_ON_LAST_KEY`）。`cx1,cx2 ∈ [0,1]`；`cy` 有限（`[-1e6,1e6]`）；数组长度必须为 4。 |

**P1 骨骼通道的值域与语义**（每骨每动画最多一条同通道时间轴）：

| 通道 | `value` | 值域 | 语义（相对 setup） |
|---|---|---|---|
| `rotate` | number | `[-360000, 360000]` 度 | **相对 setup 的增量**：目标局部角 = `setup.rotation + value` |
| `translate` | `[dx,dy]` 或 `translateX`/`translateY` 标量 | 每分量 `[-1e7, 1e7]` px | **相对 setup 的增量**：目标 = `setup.x + dx`、`setup.y + dy` |
| `scaleX` / `scaleY` | number | `[-1000, 1000]` | **setup 的倍率**：目标 = `setup.scaleX * value`（1 = setup；0/负允许） |
| `shearX` / `shearY` | number | `[-360000, 360000]` 度 | **相对 setup 的增量**：目标 = `setup.shearX + value` |

- 同骨同动画不得同时出现 `translate` 与 `translateX`/`translateY`（`DUPLICATE_CHANNEL`）；`rotate`/`scaleX` 等无向量别名。
- **RC-14 冻结**：`rotate`/`translate`/`shear` 的关键帧 `value` 是**相对 setup 的增量**，`scale` 是 **setup 的倍率**（先按上表算目标值，再按 25 §7.5 做角度展开/最短路径；与 Spine 公开语义一致，P2 导入器可直接映射，无需逐关键帧加/改 setup 基准）。夹具的 `arm.rotation`、`root.rotation`、各 shear 均为 0，故示例数值不受该约定影响。`Setup/First/Replace/Add` 的逐类型混合公式仍按 25 §7.7（评审 RC-08 另行细化），不在本 schema 的数据表示范围。曲线仅给出归一化 progress，不改变角度展开语义。
- `slots.<slot>.attachment`：`name` 是目标附件名（在 default/当前 skin 的该 slot 下必须存在，加载期按 default 校验）或 `null`（清空附件）；`time` 严格递增；无 `curve`；未知字段 → 错误。
- `events`：数组；`time` **非递减**（同一时刻多条按数组顺序触发）；`name` ∈ `events` 键；无 `curve`；未知字段 → 错误。

**求值约定（冻结）**：
1. `t < 首帧.time` → 取首帧 `value`；`t ≥ 末帧.time` → 取末帧 `value`。
2. 段 `[t_i, t_{i+1}]`：`u = (t − t_i)/(t_{i+1} − t_i)`。`curve` 缺省：`progress = u`；`"stepped"`：`progress = 0`（保持左值到下一帧）；Bezier：求 `s` 使 `Bx(s) = u`（`Bx(s)=3(1−s)²s·cx1+3(1−s)s²·cx2+s³`，允许 Newton/二分），`progress = By(s)`（同式用 cy）。
3. `value = v_i + (v_{i+1} − v_i) · progress`（`translate` 两分量同一 progress；`scale` 是对因子插值）。角度按 25 §7.5 的展开后数值代入。
4. `stepped`/Bezier 的 `progress` 在 `u=0` 为 0、`u=1` 为 1（`By(0)=0`, `By(1)=1` 恒成立）。
5. 求值在动画 `duration` 后按循环/单次策略由 25 §7.7 决定；本 schema 只定义段内。

**夹具验算（与 README 一致）**：`run` 的 Bezier 段 `u=0.5` → `s≈0.699572439`、`progress≈0.802403388`；`rotate = −30 + 60×0.802403388 = +18.144203°`。

### 4.7 渲染侧冻结约定（P1，lead 确认）

- **顶点顺序**（每个 region）：`TL, TR, BR, BL`；索引 `TL,TR,BR` / `TL,BR,BL`。
- **世界变换**：`v_world = v_local * BoneWorld * Flip * NodeWorld`；`Flip = Scale(FlipX ? -1 : 1, FlipY ? -1 : 1, 1)`（绕节点原点镜像，等价节点负缩放）；`BoneWorld` 已含 `skeleton.x/y`（runtime 把 data.x/y 折进 root 骨世界矩阵）；`NodeWorld = MountNode.Transform.GetWorldMatrix()`。
  - 2026-12-20 扩展：`SkeletonRenderer` 复用 Sprite 的 `PivotPreset` 锚点系统（`Anchor` 枚举 + 0..1 `Pivot`，按 setup 内容 AABB）；解析出的局部像素锚点 `AnchorPoint` 非零时，渲染/调试 root 前再乘 `T(-AnchorPoint)` → `v_world = (v_skeleton − AnchorPoint) * Flip * NodeWorld`（默认未设 Pivot 时 AnchorPoint=(0,0)，与原式一致；见 [指南 §3.1](25-skeletal-animation-guide.md) / [26 §5](26-spine-import.md)）。编辑期拾取/选中框用 `TryGetWorldPickBounds`（当前姿态内容 AABB，含锚点与节点变换）。
- **顶点色**：`attachment.color × slot.color × 组件 Tint`（8 位四舍五入 `(a*b+127)/255`），再 `A = round(A × clamp(Opacity,0,1))`；直通 alpha，PS 输出 `tex.rgb * Color.rgb, tex.a * Color.a`，Blend = `NonPremultiplied`。
- **UV**：`u = x / pageW`、`v = y / pageH`（页左上原点、v 向下）。采样优先级：组件 `Filter`（Point/Linear 强制）→ 页 filter（Point/Linear）→ 引擎默认采样器（`Inherit`）。
- **分段键** = 页纹理对象身份 × 混合模式 × 采样器；仅合并**相邻**同键段；单段顶点上限 65535（16 位索引）；不同图集同页索引不合并。P1 仅 Normal 混合。
- **相机**：`layer.ApplyCameraTransform && input.Camera != null` → 用 `input.ViewMatrix/ProjectionMatrix`；否则 `View = Identity` + 自建 `CreateOrthographicOffCenter(0,W,H,0,0,-1)`（W/H = 当前视口；**不**用 input.ProjectionMatrix）。VS 行向量：`mul(mul(float4(pos,1), View), Projection)`。
- **返回 RenderInfo**：7 参，保留上游 Camera/ViewMatrix/ProjectionMatrix/FrameIndex/OutputTarget/InputTexture（不得照抄 SpriteRenderer 的 4 参收尾）。

（P1-2 实现：`StoneEngine.Skeletal/Rendering/*` + `SkeletalMeshRenderer.cs` + `shaders_sources/skeletal.fx`；无头入口 `SkeletalRenderDataBuilder.BuildAssemblyInput` + `SkeletalVertexAssembler.Build`。）

**P2-A（MeshAttachment）渲染实现补充（task-18，2026-12-19 冻结）**

- **分流**：`SkeletalRenderDataBuilder` 用 `slot.CurrentAttachment`（`is MeshAttachment` / `is RegionAttachment`）；`slot.Attachment` 对 mesh 为 null（P1 兼容属性），勿用于判 mesh。两类按 **`Skeleton.DrawOrder`**（当前 draw order；默认=setup 顺序，drawOrder 时间轴后为新序）混排进同一 `DrawItems` 列表；`point`/`boundingbox` 附件不属于 region/mesh → 自然跳过（不生成 item、不报错）。`slot.Color` 取当前值（颜色时间轴生效）。
- **数据表示**：`SkeletalDrawItem.IsMesh`（默认 false = region）+ `MeshItemIndex`；`SkeletalAssemblyInput.MeshItems`（`SkeletalMeshItem{ RegionName, WorldVertices(Vector2[], skeleton 空间), UVs(IReadOnlyList<Vector2>), Triangles(IReadOnlyList<int>), VertexCount(0=数组长), IndexCount(0=数组长) }`）+ `MeshItemCount`。P1 region-only 输入/输出不变。
- **Mesh 世界变换**：`v_world = v_skeleton * Flip * NodeWorld`。`v_skeleton` 由 runtime `MeshAttachment.ComputeWorldVertices(slot, Span<Vector2>)` 给出（已含槽骨/权重骨世界与 `skeleton.x/y`）；**不再乘 BoneWorld**（避免重复蒙皮）。
- **索引**：`triangles` 顺序原样 + 段内 `localBase = buffer.VertexCount − segment.VertexStart`；**每个段的索引都相对本段 VertexStart 从 0 起**（跨段/跨骨架不累加全局索引；Draw 时 `vertexOffset=VertexStart`）。region 与 mesh 同键可共享同一段。
- **跨骨架续接**：`AppendSkeleton` 从缓冲末段续接（页纹理对象同一引用 + PageIndex + Blend + Sampler 相同，且段顶点 ≤65535 → 合并）；连续同页骨架自动合 1 段。
- **65535 上限**：单 mesh V ≤ 65535 整块放入当前同键段（放不下则先新段）；**单 mesh V > 65535 → 跳过 + `SkippedItems++`/`OversizedMeshItems++`，渲染器一次性告警**（P2-A 限制；不做 32 位索引/拆块）。
- **统计**：`Vertices`=顶点总数、`Triangles`=索引数/3、`Segments`=段数、`DrawCalls`=实际提交段数、`RebuiltMeshes`=装配骨架数；另 `SkippedDrawItems` / `OversizedMeshItems`。
- **无头入口（与 P1 同一签名）**：`SkeletalRenderDataBuilder.BuildAssemblyInput(...)` → `SkeletalVertexAssembler.Build/AppendSkeleton`；`SkeletalFrameBuffer` 暴露 `VertexCount/IndexCount/TriangleCount/SegmentCount/SkippedItems/OversizedMeshItems` 与 `VertexArray/IndexArray/SegmentArray`。

**P2-C1（DrawOrder / Deform / Point / BBox / 颜色时间轴）渲染补充（task-26，2026-12-19 冻结）**

- **DrawOrder**：builder 遍历 `skeleton.DrawOrder`（当前绘制序；默认=setup 索引序，drawOrder 时间轴后为新序）；`Slots` 不用于渲染遍历。默认顺序输出与 P1/P2-A 相同。
- **`SkeletalDrawItem.SlotName`**（新增，slot 名；调试）与 `RegionName`（atlas 区域名）都只用于标识、不参与计算：hero_fx 的 `body` 项 `SlotName=body`、`RegionName=cloak_alt`。drawOrder 后 items 以 `SlotName` 顺序为准：hero_fx t<.5 或 ≥1 = `[body,badge,tag]`，.5≤t<1 = `[tag,badge,body]`；同页相邻合并，页序变化使 2 段顺序/顶点/索引变化（setup：page1 4v → page0 8v；swapped：page0 8v → page1 4v）。
- **Deform**：builder 直接调 `MeshAttachment.ComputeWorldVertices(slot, world)`（runtime 自动含当前 deform offsets，线性绑定空间；不重复应用；无 deform 全 0）；builder 顶点 == runtime `WorldVertices(slot)`。
- **Point / BBox**：`slot.CurrentAttachment` 为 `PointAttachment`/`BoundingBoxAttachment` 时 builder `continue`（不生成 item、不报错、不计入 DrawItemCount/统计）；`Slot.Attachment`/`Slot.Mesh` 为 null。
- **颜色 / inherit**：builder 取 `slot.Color` 当前值（rgba/rgb/alpha 时间轴已写入）；顶点色=attachment×slot.Color×Tint×Opacity。inherit 时间轴由 runtime 改 `Bone.Inherit` 与世界矩阵，builder 读 `Bone.World` 无感。
- **验证**：P1 45 + P2-A mesh + P2-C1 hero_fx 共 186 条无头 probe 断言（`.temp/skeletal-render-probe/Program.cs`）。

## 5. `.skatlas` v1 文法（多页，冻结）

`.skatlas` 是**自研文本图集**（行式、UTF-8；与常见文本图集布局相似但不是 Spine `.atlas` 的完整语法）。**不接受** `bounds`/`offsets`/`pma: true`/数字 `rotate`（那是外部 `.atlas` 的写法，由导入器转换）。

### 5.1 文法

```text
atlas     := page ( blank-line, page )* [ blank-line ] EOF
page      := page-name, NEWLINE, page-property+, region+
page-property   := key, ":", value, NEWLINE
region    := region-name, NEWLINE, region-property+
region-property := key, ":", value, NEWLINE
```

- 行 = 去 `\r` 后按 `\n` 分隔；**去首尾空白**后判空行；行首缩进可有可无（读取器原样 trim）。
- **空行 = 页分隔**。页内不得有空行（包括页属性与区域之间）。文件末尾换行可有可无。
- 第一行 = 页名（纹理资源名）；其后是页属性（含 `:` 的行）；**第一个不含 `:` 的行**开始区域（区域名）；其后是区域属性（含 `:` 的行）；再遇到不含 `:` 的行即下一区域。区域名/页名中不得含 `:`。
- 注释不支持（`#` 不是注释，按名字/未知属性处理并报错）；未知页属性/区域属性 → 错误（带行号）。同一页/区域中同名属性重复 → 错误。
- 页属性必须出现在该页第一个区域之前；区域属性必须完整。
- 多页：每页以空行结束；下一页从下一个非空行开始。页顺序 = 图集页顺序。

### 5.2 页属性（`page-property`）

| 键 | 类型/值 | 必填 | 默认 | 说明 |
|---|---|---|---|---|
| 页名（第一行） | 资源名 | 是 | — | `Content` 相对去扩展名（`Characters/hero_tex`）；规则见 §2；不得含 `.png` 扩展名、不得含 `:`。 |
| `size` | `W,H` 整数 | 是 | — | `W,H > 0`（像素）；两数可带空格，逗号分隔、各自 trim；整数。 |
| `filter` | `Min,Mag` | 否 | 省略=引擎当前默认采样器（默认 `PointClamp`） | 仅允许 `Nearest,Nearest` 或 `Linear,Linear`（大小写敏感，逗号两侧空白可忽略）。`MipMap*`/混合对 → `UNSUPPORTED_FILTER`。 |
| `repeat` | `none` | 否 | `none` | v1 只允许 `none`；`x`/`y`/`xy` → `UNSUPPORTED_REPEAT`。 |
| `pma` | `false` | 否 | `false` | v1 只允许 `false`（或省略）；`true` → `PMA_UNSUPPORTED`（直通 alpha 管线，PMA 必须由导入器转换/拒绝）。 |
| `format` | `RGBA8888` | 否 | `RGBA8888` | 仅允许 `RGBA8888`（或省略）；其他 → `UNSUPPORTED_FORMAT`（当前引擎纹理一律按 RGBA 读取）。 |

### 5.3 区域属性（`region-property`）

| 键 | 类型/值 | 必填 | 默认 | 说明 |
|---|---|---|---|---|
| 区域名（首行，不含 `:`） | 名称 | 是 | — | 全图集唯一（跨页唯一）；≤128；无首尾空白；区域名不得等于任何页属性键（避免解析歧义）。 |
| `rotate` | 布尔 | 否 | `false` | v1 语法：`false` 或 `true`；**2026-12-21 起支持 `rotate: true`（90°）**（`AtlasRegion.Rotate=true`；`Width/Height` 为未旋转尺寸，页面占位为 h×w；region UV 映射 TL=(u0,v1)、TR=(u0,v0)、BR=(u1,v0)、BL=(u1,v1)）。`rotate: 180/270` 仍 → `UNSUPPORTED_ROTATE`。`SpineAtlasConverter` 也接受数字 `90` 并输出 `true`。 |
| `xy` | `X,Y` 整数 | 是 | — | 页内左上角像素坐标；`X,Y ≥ 0`；`X+W ≤ pageW` 且 `Y+H ≤ pageH`（未旋转时）→ 否则 `REGION_OUT_OF_PAGE`。 |
| `size` | `W,H` 整数 | 是 | — | 页内打包尺寸（px），`W,H > 0`。 |
| `orig` | `W,H` 整数 | 否 | = `size` | 原图尺寸。**P1 仅支持未裁剪**：`orig == size`，否则 `UNSUPPORTED_TRIM`。 |
| `offset` | `X,Y` 数字 | 否 | `0,0` | 裁剪偏移。**P1 仅支持 `0,0`**，否则 `UNSUPPORTED_TRIM`。 |
| `index` | 整数 | 否 | `-1` | **P1 仅支持 `-1`**；其他 → `UNSUPPORTED_REGION_INDEX`（sequence 帧由导入器展开/报告）。 |
| 其他 | — | — | — | `bounds`/`offsets`/`pad`/`split` 等 → `UNKNOWN_FIELD`/`UNSUPPORTED_ATLAS_FIELD`（导入器先转成 v1 键）。 |

坐标与 UV：页坐标原点在左上，`+x` 右、`+y` 下；`u = x / pageW`、`v = y / pageH`（v 向下，与引擎 Texture2D 一致）。region 的像素矩形 = `[xy.x, xy.x+size.w) × [xy.y, xy.y+size.h)`。

### 5.4 多页示例（仅语法；非夹具文件）

```text
Characters/hero_tex
size: 32,32
filter: Linear,Linear
repeat: none
body
  rotate: false
  xy: 0, 0
  size: 32, 16
  orig: 32, 16
  offset: 0, 0
  index: -1
tip
  rotate: false
  xy: 0, 16
  size: 16, 16
  orig: 16, 16
  offset: 0, 0
  index: -1

Characters/hero_extra_tex
size: 16,16
filter: Nearest,Nearest
repeat: none
icon
  rotate: false
  xy: 0, 0
  size: 16, 16
  orig: 16, 16
  offset: 0, 0
  index: -1
```

即：第一页结束后用**一个空行**分隔第二页；两页页名 `Characters/hero_tex`、`Characters/hero_extra_tex` 都必须各自对应一个已注册的 `Texture2D` 资产，且不与骨骼/图集/其他页同名。`SkeletonAtlas` = 有序页列表（每页：资源名、filter、区域表）；不持有 GPU 纹理。

## 6. 校验、值域与上限

### 6.1 校验顺序（读取 `.skel`）
1. 读字节 → 剥 BOM → JSON 解析（严格）→ 顶层键白名单 → `format` → `version`。
2. 结构/类型/必填 → 值域 → 引用完整性（bone parent、slot bone、attachment key、时间轴目标、events 引用）→ P1 能力闸门（P2 字段、blend、attachment type 等）。
3. 绑定阶段（`SceneSkeletonBinder`/Loader 之后）：按 `skeleton.atlas` 载入 `SkeletonAtlas`，校验所有 region `path` 存在、页面资源均已注册为 `Texture2D`；缺页/缺区域 → 明确告警/错误（不静默）。
4. 任一步失败 → 返回/抛出带路径的错误；**不得半加载可用、不得静默忽略**。

### 6.2 上限（超过 → 明确错误 `LIMIT_EXCEEDED`；不得 OOM/崩溃）

| 项 | 上限 |
|---|---|
| `.skel` 字节 | 16 MiB；`.skatlas` 字节 1 MiB |
| bones / slots / skins | 512 / 1024 / 256 |
| 附件总数 / region 附件 | 65535 / 4096 |
| animations / events | 4096 / 4096 |
| 单时间轴关键帧数 / 单动画关键帧总数 | 100000 / 1000000 |
| 名称长度 / 事件 string | 128 字符 / 1024 字符 |
| `.skatlas` 页数 / 每页区域数 / 页尺寸 | 64 / 4096 / 边长 ≤16384 |

### 6.3 数值值域（P1，`VALUE_OUT_OF_RANGE` / `NON_FINITE_NUMBER`）

| 量 | 范围 |
|---|---|
| `time` | `[0, 86400]` 秒，有限；骨骼/插槽时间轴严格递增 |
| `rotation`, `shearX/Y`, 角度时间轴 | `[-360000, 360000]` 度 |
| `x`, `y`, `translate`, `length`, 附件 x/y | `[-1e7, 1e7]`（`length` ≥ 0） |
| `scaleX/Y`, scale 时间轴 | `[-1000, 1000]`（0 允许） |
| `fps` | `(0, 240]` |
| 颜色分量（十六进制 0..255）；颜色时间轴分量（P2） | `[0, 1]` |
| 事件 `float` | `[-1e6, 1e6]`；`int` Int32 |
| 曲线控制点 | `cx1,cx2 ∈ [0,1]`；`cy1,cy2 ∈ [-1e6,1e6]` |
| 颜色十六进制 | 必须 8 位；非十六进制字符 → 错误 |

## 7. P1 夹具（`tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/`）

全部自编、程序化：**无 Spine 导出、无商业素材、无第三方运行时/素材**。详细清单/逐项预期值/哈希见同目录 [README.md](../../tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/README.md)。

| 文件 | 说明 |
|---|---|
| [`hero.skel`](../../tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/hero.skel) | 2 骨（`root`,`arm`）+ 2 slots + 1 `default` skin + 2 region + 1 event + 2 animations（`run` 0.4s / `idle` 1.0s） |
| [`hero.atlas.skatlas`](../../tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/hero.atlas.skatlas) | 单页 `Characters/hero_tex`；区域 `body`/`tip`；`filter: Linear,Linear`；`pma: false` |
| [`hero_tex.png`](../../tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/hero_tex.png) | 32×32 RGBA：上 32×16 红、左下 16×16 绿、右下透明（未裁剪/未旋转） |
| [`make_hero_tex.py`](../../tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/make_hero_tex.py) | 生成 `hero_tex.png` 的确定性脚本（仅 Pillow） |
| [`README.md`](../../tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/README.md) | 文件清单 + SHA-256 + 期望几何/采样值 + 使用方式 |

**夹具冻结断言（可直接写进 SKEL 测试）**：bones=2、slots=2、skins=1、region attachments=2、events=1、animations=2；`run.duration=0.4`、`idle.duration=1.0`；`run` 的 `arm.rotate` 3 帧（Bezier `[0.25,0.1,0.25,1]` → stepped → linear），`run.events[0] = {0.1, OnFootstep}`，`events.OnFootstep.int=1`；setup 世界矩形 `body=[0,32]×[0,16]`、`tip=[0,16]×[16,32]`；`run` t=0 `tip` 中心 `(13.071797, 26.928203)`；`run` t=0.1 `rotate≈+18.144203°`；`idle` t=0.5 `root.rotation=4°`。

> 使用注意：`StoneEngine.ConsoleVerify.csproj` 目前只复制 `TestAssets\Video\**\*` 到输出（csproj:45）。要让测试从 `AppContext.BaseDirectory/TestAssets/Skeletal` 读取，需由 P0/验证任务补一行 `None Include="TestAssets\Skeletal\**\*" CopyToOutputDirectory="PreserveNewest"`（task-12 写范围不含 csproj，已在交接中标注）。

## 8. 错误码与错误策略

| 错误码 | 触发 |
|---|---|
| `BAD_FORMAT` / `UNSUPPORTED_VERSION` | `format` 不是 `stone-skeleton` / `version` 不是 1 |
| `INVALID_JSON` / `DUPLICATE_KEY` | JSON 语法错 / 对象重复键 |
| `UNKNOWN_FIELD` / `P2_NOT_SUPPORTED` | 未知键 / P1 遇到 P2 字段或类型 |
| `MISSING_FIELD` / `TYPE_MISMATCH` | 必填缺失 / 类型不符 |
| `VALUE_OUT_OF_RANGE` / `NON_FINITE_NUMBER` / `LIMIT_EXCEEDED` | 值域 / 非有限数 / 上限 |
| `DUPLICATE_NAME` / `DUPLICATE_CHANNEL` | 作用域内重名 / 同骨混用 `translate` 与 `translateX/Y` |
| `TIME_NOT_INCREASING` / `CURVE_ON_LAST_KEY` / `CURVE_INVALID` | 时间顺序 / 末帧带曲线 / 曲线不合法 |
| `REF_NOT_FOUND` / `ATTACHMENT_NOT_FOUND` / `REGION_NOT_FOUND` | 骨/插槽/slot附件/region 引用缺失 |
| `EVENT_NAME_INVALID` / `EVENT_PAYLOAD_AMBIGUOUS` | 事件名非法 / 多个非默认载荷字段 |
| `UNSUPPORTED_BLEND` / `UNSUPPORTED_ROTATE` / `UNSUPPORTED_TRIM` / `UNSUPPORTED_REGION_INDEX` / `UNSUPPORTED_FILTER` / `UNSUPPORTED_REPEAT` / `UNSUPPORTED_FORMAT` / `PMA_UNSUPPORTED` | P1 明确不支持的能力 |
| `REGION_OUT_OF_PAGE` / `ATLAS_SYNTAX` | 区域越界 / 图集文法错（带物理行号） |

错误对象至少含：`code`、`file`、`path`（JSON 路径或 `file:line`）、人类可读 message。批量校验可收集全部错误后再抛，但**不得继续使用半加载结果**。

> P2-A（§12.3）新增：`MESH_VERTEX_COUNT`、`MESH_UV_LENGTH`、`MESH_UV_RANGE`、`MESH_TRIANGLE_LENGTH`、`MESH_INDEX_OUT_OF_RANGE`、`MESH_WEIGHT_COUNT`、`MESH_WEIGHT_VALUE`、`MESH_WEIGHT_SUM`、`MESH_VERTEX_SHAPE`；`skins` 缺失 `default` 沿用 `MISSING_FIELD`@`skins`（不另设码）。

> P2-B（§13.3）**不新增错误码**：沿用 `TYPE_MISMATCH` / `MISSING_FIELD` / `VALUE_OUT_OF_RANGE` / `REF_NOT_FOUND` / `DUPLICATE_NAME` / `LIMIT_EXCEEDED` / `UNKNOWN_FIELD` / `P2_NOT_SUPPORTED`。

> P2-C1（§14.7）**不新增错误码**：沿用 `TYPE_MISMATCH` / `MISSING_FIELD` / `VALUE_OUT_OF_RANGE` / `REF_NOT_FOUND` / `DUPLICATE_NAME` / `DUPLICATE_CHANNEL` / `LIMIT_EXCEEDED` / `UNKNOWN_FIELD` / `NON_FINITE_NUMBER` / `TIME_NOT_INCREASING` / `CURVE_ON_LAST_KEY` / `CURVE_INVALID` / `P2_NOT_SUPPORTED`。

> P2-C2（§15.5）**不新增错误码**：沿用 `TYPE_MISMATCH` / `MISSING_FIELD` / `VALUE_OUT_OF_RANGE` / `REF_NOT_FOUND` / `LIMIT_EXCEEDED` / `UNKNOWN_FIELD` / `P2_NOT_SUPPORTED`。

> P3a-1（§16.5）**不新增错误码**：沿用 `TYPE_MISMATCH` / `VALUE_OUT_OF_RANGE` / `UNSUPPORTED_BLEND` / `DUPLICATE_CHANNEL` / `UNKNOWN_FIELD` / `NON_FINITE_NUMBER` / `CURVE_*` / `TIME_NOT_INCREASING` / `MISSING_FIELD` / `P2_NOT_SUPPORTED`。

## 9. 范围：P1 必需 / P2 预留 / P3+ / 明确不做

### 9.1 P1（v1 冻结范围）
bones（含 5 种 inherit）、slots（`normal` 混合 + `color`）、单 `default` skin、`region` 附件、`events`、`animations` 的 `bones` 8 通道 + `slots.attachment` + `events`、linear/stepped/Bezier、`.skatlas` 单/多页文法、命名约定、事件契约。

### 9.2 P2 预留（**P1 读取器必须报 `P2_NOT_SUPPORTED`，不得忽略**）

- **附件**：`mesh`（`uvs`,`triangles`,`vertices`,`hull`,`width`,`height`,`path`,`color` 等）、`linkedmesh`、`point`、`boundingbox`、`clipping`、`path`；非 `default` 皮肤与 `skin` 标记。
- **约束 `constraints[]`**（P2 结构；字段名预留，默认值/求解语义在 P2 冻结）：`{ type: ik|transform|path|physics, name, order?:0, skin?:false, ... }`；
  `ik`: `bones[1..2]`, `target`, `mix=1`, `bendPositive=true`, `compress=false`, `stretch=false`, `uniform=false`, `softness=0`；
  `transform`: `source`, `bones[]`, `rotation/x/y/scaleX/scaleY/shearY=0`, `rotateMix/translateMix/scaleMix/shearMix=1`, `local=false`, `relative=false`；
  `path`: `bones[]`, `target`(slot), `positionMode=percent`, `spacingMode=length`, `rotateMode=tangent`, `rotation/position/spacing=0`, `rotateMix/translateMix=1`；
  `physics`: `bone`, `x/y/rotate/scaleX/shearX=0`, `limit=5000`, `fps=60`, `inertia=1`, `strength=100`, `damping=1`, `mass=1`, `wind=0`, `gravity=0`, `mix=1`, 以及 `inertiaGlobal/strengthGlobal/dampingGlobal/massGlobal/windGlobal/gravityGlobal/mixGlobal=false`（4.2 风格；**strength/damping 为全局标量，不是每通道**）。
- **时间轴**：`inherit`；`slots.<slot>.rgba|rgb|alpha|rgb2|rgba2`（`value`：rgba/rgba2 为 4 元 0..1 数组、rgb/rgb2 为 3 元、alpha 为 number；`curve` 允许）；`deform`（`skin.slot.attachment → [{time, value:[dx0,dy0,…]}]`，长度=2×顶点数）；`drawOrder`（`[{time, offsets:[{slot, offset:int}]}]`）；约束时间轴（`constraints.<name>`）。
- P2 的**具体字段/默认值**在本轮不冻结为验收口径；P2 开工时必须先把补充写入本文（作为 v1.x）再实现，并保证 P1 读取器继续对它们报 `P2_NOT_SUPPORTED`。

> **P2-B 冻结状态（v1.2，task-20）**：`constraints[]` 中的 `ik`（1/2 骨）与 `transform`（source→bones[]）已在 **§13** 解冻并冻结；`path`/`physics` 约束、`skin:true`、约束时间轴（`animations.<anim>.constraints`）等**仍 `P2_NOT_SUPPORTED`**（`deform`/`drawOrder` 已由 P2-C1 §14 支持）。

> **P2-C1 冻结状态（v1.3，task-24）**：槽颜色（`rgba/rgb/alpha`）、`inherit`、`deform`、`drawOrder` 时间轴，以及 `point`/`boundingbox` 附件已在 **§14** 解冻并冻结；`rgb2`/`rgba2`、`linkedmesh`/`clipping` 附件、约束时间轴（`animations.<anim>.constraints`）等仍 `P2_NOT_SUPPORTED`。

> **P2-C2 冻结状态（v1.4，task-33）**：`path` 附件与 `constraints[]` 的 `type:"path"` 约束已在 **§15** 解冻并冻结；`physics` 约束、`linkedmesh`/`clipping` 附件、约束时间轴等仍 `P2_NOT_SUPPORTED`。

> **P3a-1 冻结状态（v1.5，task-38）**：`slot.dark`、暗色时间轴 `rgb2`/`rgba2`、`slot.blend` 的 `additive`/`multiply`/`screen` 已在 **§16** 解冻并冻结；默认 dark 白 + Normal 旧输出不变；仍无 `alpha2`/`rgb3`；`physics` 约束、`linkedmesh`/`clipping` 附件、约束时间轴等仍 `P2_NOT_SUPPORTED`。

> **P2-A 冻结状态（v1.1，task-16）**：上面「附件：`mesh`」与「非 `default` 皮肤」两项已在 **§12** 解冻并冻结；P2-A 读取器（v1.1）接受 `mesh` 与多皮肤。其余 P2/P3 项（`linkedmesh`/`point`/`boundingbox`/`clipping`/`path` 附件、`skin` 标记、`constraints`、`deform`、`drawOrder`、槽颜色/inherit/约束时间轴、非 normal 混合、双色等）**仍 `P2_NOT_SUPPORTED`**。P1-only 读者（v1.0）对 mesh/多皮肤仍报 `P2_NOT_SUPPORTED`。

### 9.3 P3+ / P4 / 明确不做（v1）
- P3：`blend` 非 `normal`；`dark`/双色；sequence 展开；事件音效；clipping 模板。
- P4：`.skelb`（二进制）——不在 v1；`.skel` 文件名不得被解释为 Spine 二进制（读取器遇非 JSON 应给明确错误提示）。**2026-12-21：Spine 4.0/4.1/4.2 二进制 `.skel` + 4.3 二进制基础子集走独立导入入口（SpineImport 自动识别 + 版本选择 → 内部 Stone 缓存），见 [29](29-spine-binary-import.md)。**
- 明确不做/不支持（v1）：Spine 二进制 `.skel` 直读；`.skatlas` 内出现 `bounds`/`offsets`/`pma:true`/数字 rotate；trim（orig≠size 或 offset≠0）；`index != -1`；`filter` 的 MipMap 变体；`repeat` ≠ none；`format` ≠ RGBA8888；PMA 纹理。

## 10. 冻结决策记录与待同步项

| # | 决策 | 依据/影响 |
|---|---|---|
| D1 | 事件键 = 目标回调方法名（Ordinal），`int/float/string` 最多一个非默认 | 复用 `ScriptEventMethodReflection.TryFindMethod`（按方法名匹配，不读 Label）；Core `AnimationEvent` 单参；不改反射/payload 类型。**需同步**：25 号方案 §6.1/§10 的 `footstep` 示例改为 `OnFootstep`。 |
| D2 | 命名：`hero.skel` / `hero.atlas.skatlas` / `hero_tex.png` → `Characters/hero` / `Characters/hero.atlas` / `Characters/hero_tex`；`skeleton.atlas="Characters/hero.atlas"`；页名 `Characters/hero_tex` | 解决 `ResourceManager` name 单键 + `Load<T>` 类型校验（评审 B03）；已写入 25 §6.1/§6.2/§6.4。 |
| D3 | region 的 `x,y` = 四边形中心相对骨原点偏移；UV 原点左上、v 向下 | 与 25 §6.1 示例的「x=0,y=-40,width=64,height=96」语义一致（中心偏移）；夹具按此验算 32×32 红绿块。 |
| D4 | P1 仅 `normal`、单 `default` skin、region 附件、`rotate:false`、未裁剪（orig=size/offset=0）、`index=-1`、`pma:false`、filter 仅 Nearest/Linear | 与 25 §13 P1 交付一致；其余显式报错而非降级。 |
| D5 | 不使用 `null`（除 attachment 时间轴 `name:null`）；未知字段报错 | 避免隐式默认/静默丢字段。 |
| D6 | 值域/上限见 §6；动画时长 = 全部关键帧最大 time | 与 25 §7.5 时间轴/事件语义对齐。 |
| D7 | 关键帧 `value` 域（RC-14）：`rotate`/`translate`/`shear` 为 setup 相对增量，`scale` 为 setup 倍率；段内 progress = 线性/stepped/Bezier，`value = v0 + (v1−v0)·progress` | 与 Spine 公开语义一致、P2 导入器无需改基准；先算目标值再走 §7.5 的角度展开；`Setup/First/Replace/Add` 混合公式仍归 §7.7（RC-08）。 |

**待同步（不在 task-12 写范围）**：
1. 25 号方案 §6.1 的 `events`/`footstep` 与 §10 示例（事件键应写 `OnFootstep`）；
2. `tools/StoneEngine.ConsoleVerify/StoneEngine.ConsoleVerify.csproj` 增加 `TestAssets\Skeletal\**\*` 复制项；
3. P2 开工时把 `constraints`/mesh/额外时间轴的最终字段与默认值补入本文（v1.x），再实现。

## 11. 参考（仅公开资料；无代码/数据依赖）

- 25 号方案：[25-skeletal-animation.md](25-skeletal-animation.md)（§6 资产管线、§7 运行时/动画/约束/混合语义、§12 性能与验收）。
- 团队评审：`docs/CodeWiki/reviews/25-skeletal-animation/`（03-render-assets 的 R1–R10、04-editor-save 的 B03、06-verification 的夹具要求、02-runtime-core 的 RC-02）。
- 公开格式参考（仅供 P2 导入器映射，不是依赖）：Spine JSON export format <https://en.esotericsoftware.com/spine-json-format.md>；Atlas export format <https://en.esotericsoftware.com/spine-atlas-format.md>。
- 引擎既有契约：`StoneEngine.Core/ScriptEventArgumentKind.cs`（`AnimationEvent` 单参）、`StoneEngine.SceneAssets/ScriptEventMethodReflection.cs`（方法名匹配）、`ResourceManager.cs` / `AssetCatalog.cs`（资源命名）。

---

## 12. P2-A 扩展（v1.1，2026-12-19，task-16 冻结）：多皮肤 + `mesh` 附件（unweighted / weighted 蒙皮）

> 本节是 §3 / §4.4 / §4.6 / §8 / §9.2 的**加性**增补。P1（v1.0）单 `default` + region 文件与语义保持有效；P2-A 读取器（v1.1）在 P1 基础上额外接受 §12.1 的多皮肤与 §12.2 的 `mesh` 附件。
> **范围边界**：只做多皮肤 + `mesh`（unweighted/weighted）及其渲染数据/错误语义。**不**含 `constraints`、`deform`、`drawOrder`、多轨状态机、槽颜色时间轴、`inherit` 时间轴、`linkedmesh`/`point`/`boundingbox`/`clipping`/`path` 附件、非 `normal` 混合、双色、`skin` 标记——继续 `P2_NOT_SUPPORTED`。
> **JSON 版本**：`format` 仍 `"stone-skeleton"`、`version` 仍整数 `1`（不升版本号）；「v1.1」只是本文修订号。P1-only 读者（v1.0）遇到 mesh/多皮肤仍报 `P2_NOT_SUPPORTED`；P2-A 读者接受。
> **实现状态**：P2-A-2（runtime-core，`task-17`）与 P2-A-3（render-assets，`task-18`）按本节字段/错误码实现；夹具与期望值见 §12.5 与同目录 [README](../../tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/README.md) 的 P2-A 节。

### 12.1 多皮肤 `skins[]`

| 项 | P2-A 冻结规则 |
|---|---|
| `skins` | 仍必填；JSON 数组，长度 **1..256**；空数组 → `MISSING_FIELD`@`skins`；>256 → `LIMIT_EXCEEDED`@`skins`；非数组 → `TYPE_MISMATCH`@`skins`。 |
| 皮肤对象 | 允许键仅 `name`、`attachments`；其他 → `UNKNOWN_FIELD`。`name` 必填 string，按 §1 名称规则（唯一作用域 Ordinal）；重复 → `DUPLICATE_NAME`@`skins[i].name`。`attachments` 必填 object（结构同 P1：slotName → 附件 key → 附件对象）。 |
| `default` | **必须恰有一个**名为 `default` 的皮肤；**位置任意**（不要求 `skins[0]`）。缺失 → `MISSING_FIELD`@`skins`；重复 default 已被 `DUPLICATE_NAME` 拦截。P1 单 default 文件继续有效。 |
| 顺序 | `SkeletonData.Skins` 按**文件序**保留全部皮肤（本夹具为 `["alt","default"]`）；`DefaultSkin` = 名为 `default` 的那一个，**不按 index 0 取**。 |
| 上限 | 皮肤 ≤ 256；全部皮肤的附件定义总数 ≤ 65535（`LIMIT_EXCEEDED`）；其中 region 附件 ≤ 4096（`LIMIT_EXCEEDED`）；mesh 附件只计附件总数，不单设上限。 |
| 附件类型 | `type` 省略/`"region"` → P1 region（规则不变）；`"mesh"` → §12.2；`linkedmesh`/`point`/`boundingbox`/`clipping`/`path` 或未知 → `P2_NOT_SUPPORTED`@`.type`。 |
| 插槽引用 | `attachments` 的 slot 名必须在 `slots` 存在，否则 `REF_NOT_FOUND`@`skins[i].attachments.<slot>`；附件 key 按名称规则；同 (skin, slot) 内重复 key 由 JSON 重复键 `DUPLICATE_KEY` 拦截；同一 key 可出现在不同 slot/不同 skin。 |

**查找规则（数据语义，冻结）**：对 `(slot, attachmentKey)`：
1. 若当前活动皮肤（非 `default`）在该 slot 的附件表中有该 key → 取活动皮肤的定义；
2. 否则若 `default` 皮肤在该 slot 有该 key → 取 `default` 的定义（回退）；
3. 否则找不到。活动皮肤为 `default`/null 时等价于只查 `default`。附件 key 只在**该 slot** 的表内查。

**加载期校验（冻结）**：
- `slots[i].attachment`（setup）非空时必须在 **`default` 皮肤**的该 slot 下存在（P1 规则保留，与 `default` 的数组位置无关）→ 否则 `ATTACHMENT_NOT_FOUND`@`slots[i].attachment`。setup 初始活动皮肤 = `default`。
- 动画 `slots.<slot>.attachment` 的非 null `name`：必须在 **`default` 或任一皮肤**的该 slot 下可解析 → 否则 `ATTACHMENT_NOT_FOUND`@`animations.<anim>.slots.<slot>.attachment[k].name`；空串 `""` 同样 `ATTACHMENT_NOT_FOUND`（清空请用 `null`）；`null` 合法。P1「仅按 default 校验」在 P2-A 放宽为「default 或任一皮肤」；单 default 文件行为不变。
- **所有皮肤**（含非 default）的 region/mesh `path` 都必须在 `SkeletonAtlas` 存在（绑定阶段校验；缺失按 P1 既有策略报 `REGION_NOT_FOUND`/告警，不得静默）。P2-A 实现需提供全部皮肤用到的 path 查询（runtime-core：`SkeletonData.RequiredAtlasRegions`，出现序去重）；`SkeletonRenderer` 的 atlas 预检应改用全部皮肤而非只扫 default。

**运行时语义（与 P2-A-2 对齐；非 JSON schema）**：
- 初始 `ActiveSkin = default`；`SetSkin(null|""|空白)` → `default`；`SetSkin("default")` 成功；未知皮肤 → 返回 `false` + 日志告警，活动皮肤与附件不变；成功 → 返回 `true`。
- 成功后按每个 slot 的**当前 `AttachmentName`** 用新活动皮肤重新解析（活动皮肤→default）：找不到 → `CurrentAttachment = null` 但 **`AttachmentName` 保留**（切回含该附件的皮肤可恢复）。`SetSkin` 不改变 `Slot.Color`、不改变 draw order。
- `Slot.SetAttachment(null|"")` → 清空并置名 null；非空 → 记录 `AttachmentName` 并按活动皮肤→default 解析；找不到 → `CurrentAttachment=null` 且**保留**名字。`SetToSetupPose` 只重置骨骼/槽位（槽位回到 setup 附件名，按**当前**活动皮肤解析；颜色回 setup），**不改变活动皮肤**。
- 兼容：`Slot.Attachment`（`RegionAttachment?`）保持 P1 语义——当前为 mesh 或空时为 `null`；P2-A 请用 `Slot.CurrentAttachment`（`Attachment?`）或 `Slot.Mesh`。`SkeletonData.TryGetAttachment(... out RegionAttachmentData)` 仍只查 default 的 region；新增 `TryGetAttachmentData`（联合）/ `TryGetSkin` / `GetSkin` / `Skeleton.ResolveAttachment(...)`（联合，活动→default）。`SkinData.TryGetAttachment(... out RegionAttachmentData)` 保留（仅 region）；新增 `TryGetAttachmentData(... out AttachmentData)`。

### 12.2 `mesh` 附件（`type:"mesh"`）

附件对象允许的键**精确为**：`type`、`path`、`uvs`、`triangles`、`vertices`、`weighted`、`hull`、`width`、`height`、`color`。其他键 → `UNKNOWN_FIELD`@`...<key>`。

| 字段 | 类型 | 必填 | 默认 | 值域 / 语义 |
|---|---|---|---|---|
| `type` | string | 是（mesh 必须显式） | — | 必须为 `"mesh"`。省略 `type` 视为 region（P1）。 |
| `path` | string | 否 | = 附件 key | 名称规则（≤128、非空、无控制/首尾空白）；必须为 `SkeletonAtlas` 的 region 名（绑定阶段校验）。**决定页**（`region.PageIndex`/`Page`）与绑定；**不参与、不限制、不重算 UV**。 |
| `uvs` | number[] | 是 | — | 长度必须 = `2V`；`uvs[2i], uvs[2i+1]` = 顶点 i 的 `(u,v)`；**页归一化 [0,1]**，页左上原点、+u 右、+v 下。有限值越界（容差 ±1e-6，即 `u∈[-1e-6,1.000001]`）→ `MESH_UV_RANGE`@`uvs[k]`；非有限 → `NON_FINITE_NUMBER`。 |
| `triangles` | int[] | 是 | — | 长度必须为 `3T`（**T 可为 0**，0 = 不画三角形）；每项为 JSON 整数字面量、`0 ≤ idx < V`；第 t 个三角形 = `(triangles[3t], triangles[3t+1], triangles[3t+2])`；顺序原样保留。长度 `%3≠0` → `MESH_TRIANGLE_LENGTH`@`.triangles`；索引越界 → `MESH_INDEX_OUT_OF_RANGE`@`.triangles[k]`；非整数字面量/非数组 → `TYPE_MISMATCH`。渲染 CullNone，不依赖绕序。 |
| `vertices` | array | 是 | — | 长度 `V`；**`1 ≤ V ≤ 65535`**；`V=0` 或 `>65535` → `MESH_VERTEX_COUNT`@`.vertices`。每项形态由 `weighted` 决定（见下）。 |
| `weighted` | bool | 否 | `false` | `true` = 加权蒙皮（每顶点 `weights[]`）；`false` = 单骨（槽骨）。非 bool → `TYPE_MISMATCH`@`.weighted`。 |
| `hull` | int[] | 否 | `[]` | 仅元数据（调试/编辑器；不参与蒙皮/UV/渲染）。可为空；每项整数且 `0 ≤ idx < V`，越界 → `MESH_INDEX_OUT_OF_RANGE`@`.hull[k]`；不校验凸性/顺序/长度。 |
| `width`, `height` | number | 否 | `0` | 名义尺寸元数据（不参与顶点/UV/颜色/分段/裁剪）；有限，`[0, 1e7]`；越界 → `VALUE_OUT_OF_RANGE`；非有限 → `NON_FINITE_NUMBER`。 |
| `color` | string | 否 | `"ffffffff"` | 附件 RGBA tint（`rrggbbaa`，同 region）；错误语义同 §4.4。 |

**顶点形态（`weighted=false`，默认）**：`vertices[i]` 必须是对象，允许键仅 `x`、`y`；两者必填、有限 number、`[-1e7, 1e7]`（越界 `VALUE_OUT_OF_RANGE`、非有限 `NON_FINITE_NUMBER`、缺失 `MISSING_FIELD`）；**坐标是槽骨 `slot.bone` 的局部坐标**。
- 世界顶点：`p_i = slot.Bone.World.TransformPoint(x_i, y_i)`（skeleton 空间）。
- 顶点带 `weights`（或其它多余键）→ `UNKNOWN_FIELD`@`...vertices[i].<key>`；顶点非对象 → `MESH_VERTEX_SHAPE`@`...vertices[i]`。

**顶点形态（`weighted=true`）**：`vertices[i]` 必须是对象，允许键仅 `weights`；缺 `weights` 或 `weights` 非数组 → `MESH_VERTEX_SHAPE`@`...vertices[i]`（或 `.weights`）；顶点带 `x`/`y` 或其它键 → `UNKNOWN_FIELD`。`weights` 数组长度 **1..8**，否则 `MESH_WEIGHT_COUNT`@`...vertices[i].weights`。每项必须是对象，允许键仅 `bone`、`x`、`y`、`weight`：
- `bone`：string，必须是已存在的骨名 → 否则 `REF_NOT_FOUND`@`...weights[j].bone`；
- `x`、`y`：number，有限，`[-1e7, 1e7]`，该骨的**骨局部坐标**（`VALUE_OUT_OF_RANGE`/`NON_FINITE_NUMBER`/`MISSING_FIELD` 同规则）；
- `weight`：number，有限且 **`0 < weight ≤ 1,000,000`**；`≤0` 或 `>1e6` → `MESH_WEIGHT_VALUE`@`...weights[j].weight`；
- 权重项缺失字段 → `MISSING_FIELD`；权重项非对象 → `MESH_VERTEX_SHAPE`@`...weights[j]`；多余键 → `UNKNOWN_FIELD`。
- **归一化（加载期，冻结）**：`S = Σ_j weight_j`（double，按数组序；`S` 必须有限且 `>0`，否则 `MESH_WEIGHT_SUM`@`...vertices[i].weights`——防御性检查）；存 `w_j = weight_j / S`（float）。所有 `weight>0` 且有 1..8 项时 `S>0` 恒成立，故负例「权重和 ≤ 0」实际以 `weight:0`/负值触发 `MESH_WEIGHT_VALUE`。
- 同一顶点可重复引用同一骨（按普通求和等价处理；不去重、不报错）。
- **世界顶点（skeleton 空间）**：`p_i = Σ_j w_j · (bone_j.World.TransformPoint(x_j, y_j))`，按数组序累加（float/double 均可，验收容差 `1e-3`）。`bone_j.World` 已含 `skeleton.x/y`。

**UV / 三角形 / 颜色 / 页**：
- UV 直接使用 `uvs`（**页归一化**，不是 region 内归一化、不是像素）；不按 `path` 的 region 矩形缩放/重算；不要求 UV 落在该 region 矩形内。页 = `path` 对应 region 的页（`PageIndex`）。
- 三角形索引 0 基、每 3 个一三角形；`triangles[]` 顺序原样。
- 顶点色 = `attachment.color × slot.color × 组件 Tint × Opacity`，与 P1 公式相同（`Mul255(a,b)=(a*b+127)/255`；`A=round(A×clamp(Opacity,0,1),AwayFromZero)`；25A §4.7）。
- `hull`、`width`、`height` 不参与上述任何计算。

**渲染语义（冻结，P2-A；详见 25A §4.7 与 25 号方案 §8.2）**：
- draw order = `Skeleton.Slots` 数组序；同一骨架可混排 region 与 mesh。每 mesh 在顶点/索引流中贡献 `V` 个顶点、`T` 个三角形（`3T` 索引）。
- mesh 顶点由运行时以 **skeleton 空间** 给出（含槽骨/权重骨世界与 `skeleton.x/y`）；渲染侧再乘 `Flip × NodeWorld`（`v_world = v_skeleton * Flip * NodeWorld`）。region 路径仍为 `LocalVertices * BoneWorld * Flip * NodeWorld`（P1 不变）。
- 分段键 = **页纹理对象身份 × 混合模式（P2-A 仅 Normal）× 采样器**；仅合并**相邻**同键段；单段顶点上限 65535（超过则拆段）；段内索引为相对段 `VertexStart` 的 0 基局部索引（`triangles + localBase`）。
- 采样器按 P1：组件 `Filter`（Point/Linear）→ 页 filter（Linear/Nearest）→ 引擎默认；页 filter 不同（本夹具页 0 Linear、页 1 Nearest）会经页身份/采样器影响分段。
- mesh 的 UV 原样进入顶点；页/纹理由 `path` 决定；`RegionName` 等调试字段非契约。

### 12.3 P2-A 错误码（新增/沿用；均带 `code`、`file`、`path`）

| 错误码 | 触发（path 示例） |
|---|---|
| `MESH_VERTEX_COUNT` | `vertices` 为空或长度 >65535（`...vertices`）；缺 `vertices` → `MISSING_FIELD`，非数组 → `TYPE_MISMATCH` |
| `MESH_UV_LENGTH` | `uvs.Length != 2V`（`...uvs`）；缺 `uvs` → `MISSING_FIELD`；非数组/元素非 number → `TYPE_MISMATCH` |
| `MESH_UV_RANGE` | 有限 UV 分量超出 `[−1e-6, 1.000001]`（`...uvs[k]`）；非有限 → `NON_FINITE_NUMBER` |
| `MESH_TRIANGLE_LENGTH` | `triangles.Length % 3 != 0`（`...triangles`）；0 长度合法 |
| `MESH_INDEX_OUT_OF_RANGE` | `triangles[k]` 或 `hull[k]` 不在 `0..V-1`（`...triangles[k]` / `...hull[k]`） |
| `MESH_WEIGHT_COUNT` | 某顶点 `weights` 长度 0 或 >8（`...vertices[i].weights`） |
| `MESH_WEIGHT_VALUE` | 某权重 `≤0` 或 `>1e6`（`...vertices[i].weights[j].weight`）；非有限 → `NON_FINITE_NUMBER` |
| `MESH_WEIGHT_SUM` | 单顶点权重和 `≤0` 或非有限（`...vertices[i].weights`）；防御性（合法正权重下不可达） |
| `MESH_VERTEX_SHAPE` | 顶点/权重项不是对象；`weighted=true` 缺 `weights` 或 `weights` 非数组（`...vertices[i]` / `.weights`） |
| `MISSING_FIELD`（沿用） | 缺 `vertices`/`uvs`/`triangles`/`x`/`y`/`bone`/`weight`；`skins` 为空或缺失 `default`（`skins`） |
| `UNKNOWN_FIELD`（沿用） | mesh/顶点/权重项多余键；含 unweighted 顶点带 `weights`、weighted 顶点带 `x`/`y`（`...<key>`） |
| `REF_NOT_FOUND`（沿用） | `weights[j].bone` 不存在（`...weights[j].bone`）；skin 引用不存在 slot（`skins[i].attachments.<slot>`） |
| `DUPLICATE_NAME`（沿用） | 皮肤重名（`skins[i].name`） |
| `ATTACHMENT_NOT_FOUND`（沿用） | setup `slot.attachment` 不在 default（`slots[i].attachment`）；动画 attachment 名不在 default/任一皮肤（`animations.<anim>.slots.<slot>.attachment[k].name`）；空串 name |
| `P2_NOT_SUPPORTED`（沿用） | 其它附件类型；`constraints`（P2-A 视角；**P2-B §13 起 `ik`/`transform` 支持**，`path`/`physics`/`skin:true` 仍不支持）；`deform`/`drawOrder`/约束时间轴；`rgba/rgb/alpha/rgb2/rgba2` 槽颜色时间轴；`inherit` 时间轴；`bone.skin=true`；`dark`；非 `normal` blend（`UNSUPPORTED_BLEND` 保持 P1） |
| `VALUE_OUT_OF_RANGE` / `NON_FINITE_NUMBER` / `TYPE_MISMATCH` / `LIMIT_EXCEEDED`（沿用） | 顶点/权重局部 x,y 越界；width/height 越界；类型错误；skins/附件/region 等上限 |

- PAT H 约定：`path` 使用 JSON 点/下标路径（如 `skins[1].attachments.cloak.cloak.vertices[0].weights[1].weight`）；表内 `...` 省去 `skins[i].attachments.<slot>.<attKey>` 前缀。
- 校验顺序（建议与 P1 一致）：结构/类型 → 必填 → 值域/上限 → 权重归一化（加载期）→ 名称/皮肤唯一 → default/动画引用校验；不半加载、不静默。
- **旧断言迁移**：P1 的 SKEL02F（`type:"mesh"` → `P2_NOT_SUPPORTED`）在 P2-A 起应改为仍不支持的 P2 类型（`point`/`linkedmesh` 等）；`constraints` 自 P2-B（§13）起支持 `ik`/`transform`（`path`/`physics` 仍 `P2_NOT_SUPPORTED`）。P1 region 相关断言全部保持。

### 12.4 P2-A 数据 API 对齐（供 task-17/18/19；非 JSON 字段）

- `AttachmentData`（抽象：`Key`、`Path`、`Color`）→ `RegionAttachmentData`（P1，API 不变）/ `MeshAttachmentData`（`Weighted`、`Uvs`（2V 原始 float）、`Triangles`、`Hull`、`Width`、`Height`、`VertexCount`、`Influences`（每顶点 1..8 个 `MeshInfluenceData{BoneIndex,BoneName,X,Y,Weight}`；unweighted 单影响 `BoneIndex=-1, Weight=1`））。
- `MeshAttachment` 运行时：`ComputeWorldVertices(Slot slot, Span<Vector2> dest)`（填 V 个 skeleton 空间世界顶点，`dest.Length ≥ V` 否则 `ArgumentException`）、`WorldVertices(Slot slot)`；只读、不写 bone/slot；在 `UpdateWorldTransform` 之后任意时刻可调。页由 `path`→`Region` 决定；`UVs` 为 V 对。
- `SkeletonData.RequiredAtlasRegions`：全部皮肤全部 region+mesh 的 `path` 出现序去重（本夹具 = `["cloak_alt","cloak","badge","tag"]`）；绑定阶段据此校验 atlas。
- 渲染：`SkeletalRenderDataBuilder` 用 `slot.CurrentAttachment`（`is MeshAttachment` / `is RegionAttachment`）分流；旧 `slot.Attachment` 对 mesh 为 null。mesh 顶点已是 skeleton 空间，渲染只乘 `Flip × NodeWorld`；UV 原样；页由 `Region.PageIndex`；颜色公式同 P1；段键/相邻合并/65535 拆段同上。

### 12.5 夹具 `hero_mesh`（P2-A-1，task-16）

位置：`tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/`（新增；**未改动 `hero.*` P1 夹具**）：`hero_mesh.skel`、`hero_mesh.atlas.skatlas`、`hero_mesh_tex.png`（页 0，64×32）、`hero_mesh_extra_tex.png`（页 1，32×32）、`make_hero_mesh_tex.py`；文件清单/SHA-256/逐顶点世界坐标/权重/UV/三角形/颜色/皮肤切换/分段/索引/错误覆盖见 [README](../../tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/README.md) 的「P2-A 多皮肤 + MeshAttachment 蒙皮夹具」节。

**夹具摘要**：资源 `Characters/hero_mesh` / `hero_mesh.atlas` / 页 `hero_mesh_tex`(page0, Linear)+`hero_mesh_extra_tex`(page1, Nearest)；3 骨 `root`(identity)、`arm`(x40,y8,rot30°,scaleX1.2,scaleY0.8,shearX10°)、`hand`(parent arm,x30,rot−15°)；3 槽 `cloak`(bone hand)、`badge`(bone arm,slot.color=ff8000ff)、`tag`(bone root)；`skins` 文件序 `[alt, default]`（default 在 index 1）：`alt` 覆盖 `cloak`（key `cloak`→path `cloak_alt`，unweighted 3v/1tri/page1/color ff8080ff，hand 局部）；`default` 的 `cloak` 为 weighted 4v/2tri/page0（arm+hand，归一化 0.25/0.75）、`cloak_alt` 为 unweighted 3v/1tri/page1/color ffcc00ff、`badge` 为 unweighted 4v/2tri/page0/color 80ffffff、`tag` 为 region 8×8 center(6,6)；动画 `swap`：`slots.cloak.attachment` `0→"cloak"`、`0.25→"cloak_alt"`（duration 0.25s）。
**夹具预期**：default setup 12 顶点/6 三角形/1 段（page0 LinearClamp）；alt setup 11 顶点/5 三角形/2 段（page1 PointClamp 3v + page0 LinearClamp 8v；badge/tag 回退 default）；`swap` t≥0.25 同 alt 计数（cloak_alt 自 default）。默认 Tint 白/Opacity 1：badge 有效色 `(128,128,0,255)`，cloak_alt `ffcc00ff`，alt cloak `ff8080ff`，cloak/tag 白。

### 12.6 P2-A 兼容性 / 仍不支持清单

- **P1 文件**：单 `default` + region（`hero.*`）逐字节/逐断言不变（SHA 见 README）。P1 单 skin 时 `Skins.Count=1`、`DefaultSkin` 不变、`TryGetAttachment` 行为不变。
- **仍 `P2_NOT_SUPPORTED`**（P2-A 视角；后续解冻见 §13/§14）：`constraints`（P2-B 解冻 `ik`/`transform`；`path`/`physics`/`skin:true` 仍不支持）；附件 `linkedmesh`/`clipping`/`path`（`point`/`boundingbox` 自 P2-C1 §14 支持）；`bone.skin=true`；动画键 `constraints`（`deform`/`drawOrder` 自 P2-C1 §14 支持）；槽时间轴 `rgb2`/`rgba2` 与 `dark`/双色、非 `normal` 混合（**P3a-1 §16 起支持**；P1 曾用 `UNSUPPORTED_BLEND`）。多轨状态机、Physics/Path 求解器等属后续 P2/P3，未包含在 P2-A。
- **P2-A 视角的显式拒绝**（后续解冻）：`blend` 非 normal → `UNSUPPORTED_BLEND`（P1 语义；**P3a-1 §16 起四值合法**）；`bone.skin=true` → `P2_NOT_SUPPORTED`；`slot.dark` → `P2_NOT_SUPPORTED`（**P3a-1 §16 起合法**）。

---

## 13. P2-B 扩展（v1.2，2026-12-19，task-20 冻结）：IK / Transform 约束 + `(order, 文件序)` 求解序

> 本节是 §3 / §9.2 的**加性**增补：顶层 `constraints[]` 从「P2 预留」解冻为 `ik` 与 `transform` 两类约束。P1/P2-A 文件与语义保持有效。**不含** `path`/`physics` 约束、`skin` 标记、约束时间轴、`deform`/`drawOrder`、多轨状态机；这些继续 `P2_NOT_SUPPORTED`。
> **JSON 版本**：`format` 仍 `"stone-skeleton"`、`version` 仍整数 `1`；「v1.2」只是本文修订号。**P2-B 不新增错误码**（全部沿用 §8）。
> **实现状态**：P2-B-2（runtime-core，`task-21`）按 §13 实现；P2-B-3 独立数学审计与 `IkChainSolver`（`task-22`）另行交接；夹具/数值见 §13.4 与 [README](../../tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/README.md) 的 P2-B 节。

### 13.1 `constraints[]` 公共结构与排序

- 顶层 `constraints` 可选数组，长度 **0..512**；省略/`[]` = 无约束；`>512` → `LIMIT_EXCEEDED`@`constraints`；非数组 → `TYPE_MISMATCH`@`constraints`。空数组合法。
- 每项为约束对象。共同字段：

| 字段 | 类型 | 必填 | 默认 | 规则 |
|---|---|---|---|---|
| `type` | string | 是 | — | `"ik"` 或 `"transform"`；`"path"`/`"physics"`/其它未知值 → `P2_NOT_SUPPORTED`@`constraints[i].type`；非 string → `TYPE_MISMATCH`。 |
| `name` | string | 是 | — | 普通名称（§1 名称规则）；在全部约束中 **Ordinal 全局唯一**；重复 → `DUPLICATE_NAME`@`constraints[i].name`。 |
| `order` | int（JSON 整数字面量） | 否 | `0` | `[-1000000, 1000000]`；非整数 → `TYPE_MISMATCH`；越界 → `VALUE_OUT_OF_RANGE`。 |
| `skin` | bool | 否 | `false` | P2-B 只接受 `false`/省略；`true` → `P2_NOT_SUPPORTED`@`constraints[i].skin`。 |

- 约束对象内未知字段 → `UNKNOWN_FIELD`；缺 `type`/`name` 或各类型必填字段 → `MISSING_FIELD`。
- **排序（冻结）**：`SkeletonData.Constraints` 保留**文件序**；`SkeletonData.SortedConstraints` = 按 `(order asc, 文件序 asc)` 稳定排序（tie-break 是 `DataIndex` = `constraints[]` 声明下标，不是骨索引/类型）；`Skeleton.Constraints` 的运行时实例顺序 = 该求解序；`ConstraintData.DataIndex` 为文件序（0 基）。同 order 的跨类型约束按文件序；`Path`/`Physics` 不参与（未支持）。
- **每帧求解（P2-B 实现）**：`Skeleton.UpdateWorldTransform()`：先全量正序（父先子后）算世界矩阵 → 按 `SortedConstraints` 依次 Solve → **每个约束后全量重算世界矩阵** → 全部完成后 `poseVersion++`（**每次调用只 +1**）。P2-B 取全量重算（未做 25 §7.4 的「仅重算子树」性能优化）；结果与按序求解等价。`SkeletonRenderer.ApplyPose → UpdateWorldTransform` 自动获得约束结果，渲染仍只读姿态。
- **API（P2-B 对齐）**：`ConstraintType{Ik,Transform}`；`ConstraintData{Name,Type,Order,DataIndex}`；`IkConstraintData{BoneIndices,BoneNames,TargetBoneIndex,TargetBoneName,Mix,BendPositive,Compress,Stretch,Uniform,Softness}`；`TransformConstraintData{SourceBoneIndex,SourceBoneName,BoneIndices,BoneNames,Rotation,X,Y,ScaleX,ScaleY,ShearY,RotateMix,TranslateMix,ScaleMix,ShearMix,Local,Relative}`；`SkeletonData.Constraints/SortedConstraints/ConstraintCount/TryGetConstraint(name,out)`；`Skeleton.Constraints/TryGetConstraint`；运行时实例 `ConstraintInstance`/`IkConstraintInstance{Data,Bones,Target}`/`TransformConstraintInstance{Data,Source,Bones}`（**不是** `IkConstraint`/`TransformConstraint` 命名）。`IkChainSolver`（多骨链）不由约束链调度，见 §7.4 / task-22。

### 13.2 `ik` 约束（`type:"ik"`）

允许键：`type`、`name`、`order`、`skin`、`bones`、`target`、`mix`、`bendPositive`、`compress`、`stretch`、`uniform`、`softness`；其它 → `UNKNOWN_FIELD`。

| 字段 | 类型 | 必填 | 默认 | 值域 / 规则 |
|---|---|---|---|---|
| `bones` | string[] | 是 | — | 长度 **1..2**；每项必须是已存在的骨名（`REF_NOT_FOUND`@`constraints[i].bones[j]`）；长度非 1..2 → `VALUE_OUT_OF_RANGE`@`constraints[i].bones`；**2 骨时 `bones[1]` 必须是 `bones[0]` 的直接子骨**，否则 `VALUE_OUT_OF_RANGE`@`constraints[i].bones[1]`。 |
| `target` | string | 是 | — | 已存在的骨名（目标骨的世界原点，`REF_NOT_FOUND`@`constraints[i].target`）。 |
| `mix` | number | 否 | `1` | `[0,1]`；越界 `VALUE_OUT_OF_RANGE`。`mix=0` 不求解（无变化）。 |
| `bendPositive` | bool | 否 | `true` | 2 骨：`s=+1`（肘在 A→T 的 +Y/屏幕顺时针侧）；`false` → `s=−1` 镜像。1 骨无效果。 |
| `compress` | bool | 否 | `false` | 过近缩放开关：`d < |L1−L2|`（1 骨 `d<L`）时缩放 P。 |
| `stretch` | bool | 否 | `false` | 过远缩放开关：`d > L1+L2`（1 骨 `d>L`）时缩放 P。 |
| `uniform` | bool | 否 | `false` | 缩放时同时乘 `P.ScaleY`（否则只乘 `P.ScaleX`）。 |
| `softness` | number | 否 | `0` | `[0, 1000000]`；仅 2 骨影响旋转修正量（见下）。1 骨无效果。 |

**空间与符号（冻结）**：所有方向在 **R-local** 空间计算：R = 第一根骨 P 的父骨；`RWorld = P.Parent?.World`，P 为根骨时 `RWorld = Translate(skeleton.x, skeleton.y)`；`T_local = RWorld⁻¹ × target.World.origin`；`A=(P.X,P.Y)`（R-local）；`P_lin = FromLocal(0,0,P.rotation,P.scaleX,P.scaleY,P.shearX,P.shearY)`（局部线性）；`β=atan2(T_local.y−A.y, T_local.x−A.x)`，`d=|T_local−A|`。本夹具 P 父为 `root`(identity)、`skeleton.x=y=0` → R-local = world。

**1 骨**：`L = P.Data.Length × |P.ScaleX|`；`φ = atan2(sin(P.rotation+P.shearX)·sx, cos(P.rotation+P.shearX)·sx)`；`θ = atan2(T_local.y−A.y, T_local.x−A.x)`；`P.Rotation += normalize(θ−φ) × mix`。
- 缩放（先做；仅当 `mix>0` 且 L>1e-5）：`stretch && d>L` → `k=d/L`；`compress && d<L` → `k=d/L`；`k_eff = 1+(k−1)·mix` → `P.ScaleX *= k_eff`；`uniform` 时 `P.ScaleY *= k_eff`（**只缩 P**，不缩子骨）。之后按当前角求方向角（方向不受缩放影响）。
- `bendPositive` / `softness` 对 1 骨无效果；`d<1e-6` 或 L<1e-5 时不做旋转（缩放仍已应用）。
- 负 `ScaleX` 时 `φ` 按 `atan2(sin·sx, cos·sx)` 自动翻转 180°；非 Normal 继承/非均匀父的精确性不在 P2-B 数值验收范围（公式仍可算）。

**2 骨**：`C = bones[1]`；`cTrans=(C.X,C.Y)`；`seg0 = P_lin · cTrans`；`L1=|seg0|`；`L2 = C.Data.Length × |C.ScaleX| × |unit(C.rotation+C.shearX) · P_lin|`（**含 `|C.ScaleX|`**）；`reach=L1+L2`，`minReach=|L1−L2|`。
1. **缩放（先做；`mix>0`；不缩 C）**：
   - `stretch && d>reach && reach>1e-5` → `k=d/reach`；`k_eff=1+(k−1)·mix`；`P.ScaleX*=k_eff`；`uniform` 时 `P.ScaleY*=k_eff`。
   - `else if compress && d<minReach && minReach>1e-5` → `k=d/minReach`；`k_eff` 同上；`P.ScaleX*=k_eff`；`uniform` 时 `P.ScaleY*=k_eff`。
   - 若发生缩放 → 重算 P_lin、L1、L2、reach、minReach（`C.ScaleX` 不变）。
2. **softness（仅旋转修正量）**：`softness>0 && reach>1e-5` → `q=clamp((d−(reach−softness))/softness, 0, 1)`；`alphaRot = mix × (1−0.5·q)`；否则 `alphaRot=mix`。（`d≤reach−softness`→`alphaRot=mix`；`d≥reach`→`0.5·mix`；缩放 `k_eff` 只用 mix，不含 softness。）
3. `if L1<1e-5 || L2<1e-5`: 只保留缩放，不做旋转。`d_c = clamp(d, minReach, reach)`；`d_c<1e-6` → 不旋转。**2 骨不因 `d=0` 提前返回**：`β=atan2(0,0)=0`，`d_c=clamp(0,minReach,reach)`（通常 `d_c=minReach`，折叠求解；仅当 `d_c<1e-6`，如 `L1=L2` 且 `d=0` 时才不旋转）。
4. `cosA=(d_c²+L1²−L2²)/(2·d_c·L1)`（先 clamp[-1,1]）→ `α=acos(cosA)`；`cosG=(L1²+L2²−d_c²)/(2·L1·L2)`（clamp[-1,1]）→ `γ=acos(cosG)`；`s = bendPositive ? +1 : −1`。**数值清理（冻结）**：若 `cosA > 0.999999` 或 `cosA < −0.999999` → 吸附为 `±1`；`cosG` 同（|cos| 距 1 不足 1e-6，对应角度 <0.08°；即 α/γ 取 0 或 π）。效果：stretch/compress 精确命中时臂/子骨残角为 0（避免 float 在 acos 边界放大成 ~0.03° 残角）。
5. `θ1=β+s·α`；`θ2=θ1−s·(π−γ)`；`φ1=atan2(seg0.y, seg0.x)`；`P.Rotation += normalize(θ1−φ1) × alphaRot`。
6. 重算 `P_lin′`（新 P.Rotation）；`v = inv(P_lin′) · unit(θ2)`；`φCDes=atan2(v.y,v.x)`；**`φC0 = C.Rotation + C.ShearX`**（P-local 当前子 X 角）；`C.Rotation += normalize(φCDes−φC0) × alphaRot`。

- **结果**：`mix=1` 且 `d_c=d` 时，肘 `B′=A+L1·unit(θ1)`，末端 `=B′+L2·unit(θ2)`，在 `β` 方向距 A 为 d → 命中目标；`stretch`（`d>reach`）后 `L1+L2=d` → 命中；`compress`（`d<minReach`）后 `|L1−L2|=d` → 命中（`L1>L2` 时折返）；`stretch=false` 且过远 → `d_c=reach`，末端为 β 方向最近可达点；`compress=false` 且过近 → `d_c=minReach`，末端为 β 方向最近点。`mix<1`/`softness>0` 不保证命中（按 `alphaRot` 线性插值）。
- **示例（冻结）**：`L1=L2=1, A=(0,0), T=(1,0), mix=1, bendPositive=true` → `α=60°, γ=60°, θ1=+60°, θ2=−60°`；P 目标 X 角 +60°，C 目标世界 X 角 −60°，肘 `(0.5, 0.866)`，末端 `(1,0)`（Y 向下 → 肘在 A→T 顺时针侧）。`bendPositive=false` 镜像：θ1=−60°、θ2=+60°、肘 `(0.5,−0.866)`。
- **精确性前提**：2 骨在 Normal 继承、正缩放、C 局部 X 与 P X 共线（如 `C=(x,0), rotation=0`）下精确命中；非 Normal/负缩放/剪切父按 R-local 公式计算但不在 P2-B 数值验收范围。

### 13.3 Transform 约束（`type:"transform"`）

允许键：`type`、`name`、`order`、`skin`、`source`、`bones`、`rotation`、`x`、`y`、`scaleX`、`scaleY`、`shearY`、`rotateMix`、`translateMix`、`scaleMix`、`shearMix`、`mixRotate`、`mixX`、`mixY`、`mixScaleX`、`mixScaleY`、`mixShearY`、`local`、`relative`；其它 → `UNKNOWN_FIELD`。

| 字段 | 类型 | 必填 | 默认 | 值域 / 规则 |
|---|---|---|---|---|
| `source` | string | 是 | — | 源骨名（`REF_NOT_FOUND`@`constraints[i].source`）。 |
| `bones` | string[] | 是 | — | 目标骨名数组，长度 **1..512**；每项已存在（`REF_NOT_FOUND`@`...bones[j]`）；**空** → `VALUE_OUT_OF_RANGE`@`constraints[i].bones`；**>512** → `LIMIT_EXCEEDED`@`...bones`；**含重复骨名** → `VALUE_OUT_OF_RANGE`@`constraints[i].bones[j]`（重复项）；元素非字符串 → `TYPE_MISMATCH`。 |
| `rotation` | number | 否 | `0` | 偏移（度；加载转弧度）；加性；角度域 `[-360000,360000]`。 |
| `x`, `y` | number | 否 | `0` | 偏移（px）；加性；`[-1e7,1e7]`。 |
| `scaleX`, `scaleY` | number | 否 | `0` | 偏移（**加性**：`offset=0.5 → sourceScale+0.5`）；`[-1000,1000]`。 |
| `shearY` | number | 否 | `0` | 偏移（度→弧度）；加性；`[-360000,360000]`。 |
| `rotateMix` | number | 否 | `1` | `[0,1]`；作用于 rotation。 |
| `translateMix` | number | 否 | `1` | `[0,1]`；作用于 x 与 y。 |
| `scaleMix` | number | 否 | `1` | `[0,1]`；作用于 scaleX 与 scaleY。 |
| `shearMix` | number | 否 | `1` | `[0,1]`；作用于 shearY（旧四 mix 兼容）。 |
| `mixRotate` / `mixX` / `mixY` / `mixScaleX` / `mixScaleY` / `mixShearY` | number | 否 | 旧 mix 或同轴值 | **Spine 4.x 官方六 mix（2026-12-20）**：`[-1,1]`，负值反向混合；缺省 `mixRotate←rotateMix`、`mixX←translateMix`、`mixY←mixX`、`mixScaleX←scaleMix`、`mixScaleY←mixScaleX`、`mixShearY←shearMix`。 |
| `local` | bool | 否 | `false` | `true`=局部字段；`false`=世界量（含回写）。 |
| `relative` | bool | 否 | `false` | `false`=绝对 `source+offset`；`true`=相对 `targetSetup+(source−sourceSetup)+offset`。 |

**旧四 mix 仍兼容**（`rotateMix`→rotation；`translateMix`→x,y；`scaleMix`→scaleX,scaleY；`shearMix`→shearY）。**2026-12-20 起支持 Spine 4.x 官方六 mix**：`mixRotate`→rotation、`mixX`→x、`mixY`→y、`mixScaleX`→scaleX、`mixScaleY`→scaleY、`mixShearY`→shearY；X/Y 与 scaleX/scaleY 可独立混合并支持负值（[-1,1] 反向混合）。**6 个 offset**（rotation/x/y/scaleX/scaleY/shearY，全部加性）。

**语义（冻结；每个目标骨独立；源先快照再写全部目标；无迭代）**：
1. **源值**：`local=true` → `S.rotation/S.x/S.y/S.scaleX/S.scaleY/S.shearY`；`local=false` → 世界量 `ReadWorldMetrics(S.World)`：`r=atan2(M12,M11)`、`x=M31`、`y=M32`、`sx=√(M11²+M12²)`、`sy=√(M21²+M22²)`、`shy=normalize(atan2(M22,M21)−r−π/2)`。
2. **源 setup 基准**：`local=true` → `S.Data` 的 setup 局部字段；`local=false` → `Skeleton.GetSetupWorld(S.Index)` 的上述世界量（由 setup 数据算出，与当前姿态无关）。
3. **目标基准 = 目标 setup**（`local=true`: `T.Data.*`；`local=false`: `GetSetupWorld(T.Index)` 世界量）。
4. **desired**：`relative=false → desired = source + offsets`；`relative=true → desired = targetBase + (source − sourceSetup) + offsets`。offsets 全加性（rotation/shearY 弧度；scale 加性）。
5. **混合（最终冻结；以代码为准）**：`base + (desired−base) × mix`；rotation/shearY 用最短角 `normalize(desired−base)`；translate/scale 线性。**`mix==0` 的通道不写**：保留该骨当前值（可能是动画/上一约束/手工值），**不是**回到 setup；`mix∈(0,1]` 才以 setup 为基线混合（`mR>0` 写 rotation；`mT>0` 写 x,y；`mS>0` 写 scaleX,scaleY；`mSh>0` 写 shearY）。**四个 mix 全 0 时整个约束提前返回（不写任何通道）**。
6. **`local=true` 写入**：`T.Rotation=base.r+normalize(desR−base.r)·mR`；`T.X=base.x+(desX−base.x)·mT`（Y 同）；`T.ScaleX=base.sx+(desSx−base.sx)·mS`（Y 同）；`T.ShearY=base.shy+normalize(desShy−base.shy)·mSh`。
7. **`local=false` 写入**：先算期望世界量：`wantR=base.rW+normalize(desR−base.rW)·mR`；`wantX/Y=base.xW/yW+(desX/Y−base.xW/yW)·mT`；`wantSxW/SyW=base.sxW/syW+(desSx/Sy−base.sxW/syW)·mS`；`wantShyW=base.shyW+normalize(desShy−base.shyW)·mSh`。再回写局部（父世界 `P = T.Parent?.World`，根骨用 `Translate(skeleton.x,skeleton.y)`）：旋转 `v=P_lin⁻¹·unit(wantR)`、`T.Rotation=atan2(v)−T.Data.ShearX`；平移 `(T.X,T.Y)=P⁻¹·(wantX,wantY)`；缩放 `T.ScaleX=T.Data.ScaleX·(wantSxW/base.sxW)`（分母≈0 保持 base）、Y 同理；shear `T.ShearY=T.Data.ShearY+normalize(wantShyW−base.shyW)·mSh`。**父骨非共形（非均匀缩放/剪切）时世界缩放与 shear 回写为近似**（旋转/平移仍精确；夹具 `wf_b` 父 `anchor` 即示例）。
8. 若 `source` 同时也在 `bones` 中：本约束内使用约束开始时的源快照，不迭代；同一 `source` 被多个 Transform 约束共享时各自取当时快照。
9. **已知限制（自引用 source∈bones 不幂等）**：因为快照在每次 `UpdateWorldTransform()` 开头重新读取，第 1 次调用修改 source 自身后，第 2 次读到的源已变大 → 结果逐次累积（`local`/`relative` 均如此；`relative=true` 不消除该累积，因源相对 setup 的差量也随源被改而增大）。最小例：a,b setup rotation=0；constraint source=a, bones=[a,b], local=true, relative=false, rotation=10°, rotateMix=1（其余 mix=0）→ 第 1 次 a=b=10°，第 2 次 a=b=20°。**建议 `source` 不列入 `bones`**；如必须自引用，应在每次求解前先把源恢复到 setup（`SetToSetupPose` 或显式设回），且**不得对自引用约束断言幂等**。

### 13.4 错误码（P2-B；全部沿用 §8，不新增）

| 情况 | 错误码 @ path |
|---|---|
| `constraints` 非数组 | `TYPE_MISMATCH`@`constraints` |
| 约束数 >512 | `LIMIT_EXCEEDED`@`constraints` |
| 约束项非对象 / 缺 `type`/`name` / ik 缺 `bones`、`target` / transform 缺 `source`、`bones` | `TYPE_MISMATCH` / `MISSING_FIELD` |
| `type` 为 `path`/`physics`/未知 | `P2_NOT_SUPPORTED`@`constraints[i].type` |
| `name` 重名 / 非法 | `DUPLICATE_NAME`@`constraints[i].name` / `VALUE_OUT_OF_RANGE` |
| `order` 非整数 / 越界 | `TYPE_MISMATCH` / `VALUE_OUT_OF_RANGE`@`constraints[i].order` |
| `skin:true` | `P2_NOT_SUPPORTED`@`constraints[i].skin` |
| 骨引用不存在 | `REF_NOT_FOUND`@`constraints[i].bones[j]` / `.target` / `.source` |
| ik.bones 数量非 1..2 | `VALUE_OUT_OF_RANGE`@`constraints[i].bones` |
| 2 骨非父子（`bones[1]` 非 `bones[0]` 直接子骨） | `VALUE_OUT_OF_RANGE`@`constraints[i].bones[1]` |
| transform.bones 空/含重复/非字符串 | `VALUE_OUT_OF_RANGE`@`constraints[i].bones`（重复项 @`...bones[j]`）/ `TYPE_MISMATCH` |
| `mix`/`softness`/`order`/offset 数值越界 | `VALUE_OUT_OF_RANGE`@对应字段 |
| 未知字段 | `UNKNOWN_FIELD`@对应 path |
| 动画 `constraints` 时间轴、`deform`、`drawOrder`、槽颜色/inherit 时间轴；`physics` 约束（`path` 自 P2-C2 §15 支持）；`skin:true` | `P2_NOT_SUPPORTED` |

- 不得静默忽略/截断；不半加载。所有错误带 `code`、`file`、`path`。
- **旧断言迁移**：P1 `SKEL02E`（`constraints` 非空 → `P2_NOT_SUPPORTED`）现应改为 `type:"physics"` 或未知约束类型（仍 `P2_NOT_SUPPORTED`@`constraints[0].type`；`path` 自 P2-C2 §15 支持，不再可用）；`{type:"ik", name:"c"}` 缺 `bones`/`target` 现报 `MISSING_FIELD`。

### 13.5 夹具 `hero_ik`（P2-B-1，task-20）

`tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/hero_ik.skel`（3696 B，sha256 `667da54008f4f67c45ae7d670167deedee933d89dfb1dd4947b2300e3c0b7620`；资源 `Characters/hero_ik`，**复用 P1 `Characters/hero.atlas` / `Characters/hero_tex`**，不新增 atlas/PNG；`RequiredAtlasRegions=["body","tip"]`）。15 骨 / 2 槽 / 1 `default` 皮肤 / 2 region 附件 / **6 constraints（2 IK + 4 Transform）** / 0 animations / 0 events。

**约束（文件序 ≠ 求解序）**：文件序 `[0 xf_world_abs(40) · 1 ik_leg(10) · 2 xf_local_rel(20) · 3 ik_head(0) · 4 xf_world_rel(30) · 5 xf_local_abs(40)]`；**求解序** `ik_head(0,idx3) → ik_leg(10,idx1) → xf_local_rel(20,idx2) → xf_world_rel(30,idx4) → xf_world_abs(40,idx0) → xf_local_abs(40,idx5)`（order 40 tie 按文件序）。

**基准期望（setup → 逐约束）**：`ik_head` → `head.Rotation=63.4349°`；`ik_leg`（target=(55,45)，可达，不缩放）→ `upper.Rotation=6.6389°`、`lower.Rotation=−105.7139°`、lower 原点 `(59.7318,74.6245)`、`end` 世界 `(55,45)=target`；`xf_local_rel`（source=`head`，local+relative）→ `lf_a` local `(64,114,44.2175°,1.225,0.65,10°)`、`lf_b` `(94,114,19.2175°,0.925,0.95,25°)`；`xf_world_rel`（source=`upper`）→ `wr_a` `(68,154,16.6389°,1.25,0.75,8°)`；`xf_world_abs`（source=`src`）→ `wf_a` local `(234.1034,30.1423,31.9830°,1.465524,1.057606,43.7383°)`、`wf_b` local `(12.8522,−21.8838,34.6247°,1.153874,1.161945,28.4765°)`（实际世界 sxW=1.517778/syW=1.610232/shyW=54.6436°，父非共形近似）；`xf_local_abs` → `la_a` `(19,−5,55°,1.3,1.0,22°)`。**IK 变体**（仅 ik_leg 单约束）：bendPositive=false → upper −77.7143°、lower +105.7139°、end=target；mix=0.5 → upper 3.3195°、lower −51.1972°、end=(80.0543,50.0647)；过近 target=(25,72) compress → P.ScaleX/Y=0.538516、upper 21.8014°、lower 180°、end=target；过远 target=(105,70) stretch → P.ScaleX/Y=1.214286、upper 0°、lower 0°、end=target；softness=20 target=(88,70) → q=0.9、alphaRot=0.55、upper 6.5194°、lower −12.3280°、end=(89.5873,71.5054)。逐项推导/公式/范围与排序敏感值见 README 的 P2-B 节与 `.temp/skeletal-p2b/ref_hero_ik.py`（独立参考，临时）。

### 13.6 P2-B 兼容性 / 仍不支持

- P1/P2-A 全部文件与 API 保持：无 `constraints` 的骨架 `Skeleton.Constraints` 为空；`UpdateWorldTransform` 无约束时与 P1/P2-A 逐项一致（PoseVersion++ 一次）。
- **仍 `P2_NOT_SUPPORTED`**（P2-B 视角）：`physics` 约束（`constraints[i].type`；`path` 自 P2-C2 §15 支持）；`skin:true`（约束/骨）；动画 `constraints` 时间轴（`animations.<anim>.constraints`）；多轨状态机等。（`deform`/`drawOrder`、槽颜色/inherit 时间轴、`point`/`boundingbox` 自 P2-C1 §14 支持。）
- `P2-B` **不包含**：`IkChainSolver`（多骨链 FABRIK/CCD，脚本/程序化工具，不写 `.skel`、不参与 updateOrder；risk-decisions task-22）；`Path`/`Physics` 求解器（后续 P2-C/P3）。
- **已知限制**：Transform `source` 同时列入 `bones` 时跨多次 `UpdateWorldTransform()` 不幂等（见 §13.3 第 9 条）；`mix==0` 的通道保留当前值、不写，不会回 setup（见 §13.3 第 5 条）。

---

## 14. P2-C1 扩展（v1.3，2026-12-19，task-24 冻结）：槽颜色 / inherit / deform / drawOrder 时间轴 + Point / BoundingBox 附件

> 本节是 §3 / §4.4 / §4.6 / §8 / §9.2 的**加性**增补。P1/P2-A/P2-B 文件与语义保持有效。**不含**：`linkedmesh`/`clipping` 附件、约束时间轴（`animations.<anim>.constraints`）、`physics` 约束、多轨混合、`skin` 标记；仍 `P2_NOT_SUPPORTED`。（`path` 附件/约束自 P2-C2 §15 支持；`rgb2`/`rgba2`/`dark`/非 normal 混合自 P3a-1 §16 支持。）
> **JSON 版本**：`format` 仍 `"stone-skeleton"`、`version` 仍整数 `1`；「v1.3」只是本文修订号。**P2-C1 不新增错误码**（全部沿用 §8）。
> **实现状态**：runtime-core `task-25` 按 §14 实现（Reader/动画/Deform/DrawOrder/Point/BBox）；render-assets `task-26` 读 `Skeleton.DrawOrder` + deform 顶点；verification `task-27`。夹具/数值见 §14.8 与 [README](../../tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/README.md) 的 P2-C1 节（`hero_fx`）。

### 14.1 动画对象新增键与通用规则

- `animations.<anim>` 允许键扩展为：`bones`、`slots`、`events`、`deform`、`drawOrder`；`constraints` **仍 `P2_NOT_SUPPORTED`**（约束时间轴不在 P2-C1）；其它未知键 `UNKNOWN_FIELD`。
- `bones.<bone>` 通道：既有 P1 8 通道 + **`inherit`**；`slots.<slot>` 时间轴：既有 `attachment` + **`rgba`/`rgb`/`alpha`**；P2-C1 时 `rgb2`/`rgba2` 为 `P2_NOT_SUPPORTED`，**P3a-1 §16 起改为合法**（写 `Slot.DarkColor`）；未知 slot / 不存在 slot 引用 → `REF_NOT_FOUND`；未知通道 → `UNKNOWN_FIELD`。
- 所有新增时间轴的 `time`：必填 number、`[0,86400]`、**严格递增**（`TIME_NOT_INCREASING`）；`curve` 规则同 P1 骨时间轴（省略=线性、`"stepped"`、`[cx1,cy1,cx2,cy2]`；末帧必须省略 curve → `CURVE_ON_LAST_KEY`；非法 → `CURVE_INVALID`）；不允许 curve 的时间轴带 curve → `UNKNOWN_FIELD`。
- **时长与计数**：`AnimationData.Duration` = 该动画**全部**关键帧（含新时间轴）最大 `time`；`KeyframeCount` 每个关键帧计 1（`rgba`/`rgb`/`alpha`/`inherit`/`deform`/`drawOrder` 的每个 key 各计 1）；上限沿用 `MaxKeyframesPerTimeline` / `MaxKeyframesPerAnimation`。新增计数属性：`SlotColorTimelineCount`（rgba/rgb/alpha 各算 1 条）、`InheritTimelineCount`、`DeformTimelineCount`、`DrawOrderTimelineCount`；`BoneTimelineCount` 仍只计 `BoneTimeline`（rotate/translate/…），`AttachmentTimelineCount` 仍只计 `AttachmentTimeline`。
- 每帧 `SkeletalAnimationState.Apply(skeleton)` 仍先 `skeleton.SetToSetupPose()`，再按 `Animation.Timelines` 顺序逐个 `Apply`；新时间轴全部继承 `SkeletonTimeline` 并由现有遍历自动生效（`Animating` 不改）。`UpdateWorldTransform` 随后计算世界矩阵。

### 14.2 槽颜色时间轴（`slots.<slot>.rgba|rgb|alpha`）

| 通道 | 关键帧 `value` | 语义 |
|---|---|---|
| `rgba` | `[r,g,b,a]` 4 个 number，各 `[0,1]` | **绝对**四通道：写 `Slot.Color.R/G/B/A` 全部 |
| `rgb` | `[r,g,b]` 3 个 number，各 `[0,1]` | 仅写 R,G,B；A 保持当前（`SetToSetupPose` 后=setup，若同动画有 `alpha` 则取 alpha 结果） |
| `alpha` | number，`[0,1]` | 仅写 A；R,G,B 保持当前（setup，或同动画 `rgb` 结果） |

- 每帧从 `SetToSetupPose()` 的 setup 色开始；`rgba` 为绝对色（非 setup 相对）；`rgb`+`alpha` 可同 slot 共存并组合；**`rgba` 与 `rgb`/`alpha` 同 slot 同动画混用 → `DUPLICATE_CHANNEL`@`animations.<anim>.slots.<slot>`**。
- 值域：每个分量必须 number、有限、`[0,1]`（非有限 `NON_FINITE_NUMBER`；越界 `VALUE_OUT_OF_RANGE`；元素数/类型错 `TYPE_MISMATCH`）。曲线缺省线性；段内同一 `progress` 逐分量 `v0+(v1−v0)·progress`；`t≤首帧` 取首值、`t≥末帧` 取末值。
- **字节换算（冻结）**：`byte = (byte)Math.Clamp((int)MathF.Floor(clamp(v,0,1)*255f + 0.5f), 0, 255)`（0.5→128、0.75→191、0.25→64）。`Slot.Color = new Color(r,g,b,a)`；渲染顶点色仍 = `attachment.color × slot.color × 组件 Tint × Opacity`（§4.7）。
- `Slot.SetToSetupPose()` 把颜色恢复 `SlotData.Color`；`SetSkin` 不改颜色。`SlotColorTimeline{SlotIndex, Kind(SlotColorKind{Rgba,Rgb,Alpha}), Times, KeyframeCount}`。

### 14.3 `inherit` 时间轴（`bones.<bone>.inherit`）

- 关键帧 `{time, value}`，**仅 `time`/`value`**（带 `curve` → `UNKNOWN_FIELD`）；`value` 必须为字符串枚举 `normal|onlyTranslation|noRotationOrReflection|noScale|noScaleOrReflection`（非字符串 `TYPE_MISMATCH`；非法字符串 `VALUE_OUT_OF_RANGE`@`animations.<anim>.bones.<bone>.inherit[k].value`）；`time` 严格递增。
- **离散语义（冻结）**：`t < 首帧` → setup `BoneData.Inherit`；否则取最新 `time ≤ t` 的 value（同 `AttachmentTimeline` 的取值法），**不插值**。
- 写入 `Bone.Inherit`（当前值；新增可写属性，初始/`Bone.SetToSetupPose`/`Skeleton.SetToSetupPose` 复位为 `Data.Inherit`）。`Bone.UpdateWorldTransform`、`Skeleton.UpdateWorldTransform` 与约束求解均使用**当前** `Bone.Inherit`；`Skeleton.GetSetupWorld`（Transform 约束 `local=false` 的 setup 基准）仍按 **`Data.Inherit`** 的 setup 姿态（不随当前 inherit 变）。
- 可与其他骨通道同动画共存（各写不同字段）。`InheritTimeline{BoneIndex, Times, Values(InheritMode), KeyframeCount}`。

### 14.4 `deform` 时间轴（`animations.<anim>.deform`）

`deform` 为数组，每项：`{ slot, attachment, keys }`；允许键仅 `slot`、`attachment`、`keys`；未知 → `UNKNOWN_FIELD`；缺 → `MISSING_FIELD`。

| 项 | 类型 | 必填 | 规则 |
|---|---|---|---|
| `slot` | string | 是 | 已存在 slot 名，否则 `REF_NOT_FOUND`@`animations.<anim>.deform[i].slot`。 |
| `attachment` | string | 是 | 必须在该 slot 的 **`default` skin** 附件表中：不存在 → `REF_NOT_FOUND`@`...deform[i].attachment`；存在但非 `mesh`（region/point/bbox 等）→ `TYPE_MISMATCH`@`...deform[i].attachment`。 |
| `keys` | array | 是 | 必填数组；**`keys=[]` 合法**（无时间轴，仍校验 slot/attachment/非 mesh）；每项 `{time, value, curve?}`（未知字段 `UNKNOWN_FIELD`）。 |

- `value`：number 数组。**unweighted** 长度必须 **= 2×V**（V=mesh 顶点数）；**weighted（2026-12-21）** 长度必须 = **2×I**（I=权重影响总数，`MeshAttachmentData.InfluenceCount`；每影响一对 dx,dy，与权重数组同序）；旧 Stone weighted **2×V**（每顶点）仍兼容，reader 按首帧长度自动区分并置 `DeformTimeline.PerInfluence`。长度不符 → `VALUE_OUT_OF_RANGE`@`animations.<anim>.deform[i].keys[k].value`；元素非 number → `TYPE_MISMATCH`；非有限 → `NON_FINITE_NUMBER`；`|v|>1e7` → `VALUE_OUT_OF_RANGE`。
- 同一动画内同 `(slot, attachment)` 重复条目 → `DUPLICATE_CHANNEL`@`animations.<anim>.deform[i].attachment`；不同 attachment 或不同 slot 可各有一条。`deform` 条目无 `skin` 字段。
- `time` 严格递增（`TIME_NOT_INCREASING`）；`curve` 线性/stepped/Bezier（末帧不得带 curve 等同上）。
- **取值（冻结）**：`t < 首帧` → **全 0 偏移**（不是首值）；`t ≥ 末帧` → 末值；段内 `off[i] = v0[i] + (v1[i]−v0[i])·progress`（线性/stepped/Bezier 同一 progress；逐分量线性）。无该条目/未应用 → 0。
- **应用（线性绑定空间）**：`unweighted` → 每顶点 `dx=off[2i]`、`dy=off[2i+1]`，`slot.Bone.World.TransformPoint(顶点局部 x+dx, y+dy)`；`weighted` 旧 2V → 每顶点 `(dx,dy)` 作用于该顶点所有影响；**weighted 官方 2I** → 每个影响 k 取 `dx=off[2j]`、`dy=off[2j+1]`（j 为按顶点顺序展平的影响序号），`(bx_k+dx, by_k+dy)` 经 `bone_k.World` 后按权重混合。偏移加到**骨局部绑定坐标**后再蒙皮（不是世界空间偏移）。
- **查表键**：按 `(slot.Index, 当前 mesh.Data.Key)` 查 offsets；仅当当前附件是 mesh 且长度匹配（unweighted 2V；weighted 2I 或旧 2V）时应用；不匹配则忽略该 deform（不报错）。其他附件（region/point/bbox/null）不受影响。
- `MeshAttachment.ComputeWorldVertices(Slot, Span<Vector2>)` / `WorldVertices(Slot)` 与 `Skeleton.ComputeWorldVertices(slotIndex, span)` 自动包含当前 deform；无 deform → 全 0，P1/P2-A/P2-B 数值完全不变。
- `Skeleton.SetToSetupPose()` 清空全部 deform；`Skeleton.GetDeformOffsets(slotIndex, attachmentKey) → float[]?`（副本；无则 null）；`Skeleton.ActiveDeformCount`（当前非零条目数）。`DeformTimeline{SlotIndex, SlotName, AttachmentKey, VertexCount, Times, Values, KeyframeCount, EvaluateOffsets(double)}`。

### 14.5 `drawOrder` 时间轴（`animations.<anim>.drawOrder`）

`drawOrder` 为数组，每项 `{ time, offsets? }`；仅允许 `time`、`offsets`（带 `curve` 或其它键 → `UNKNOWN_FIELD`）；`time` 必填、严格递增（`TIME_NOT_INCREASING`）。

| 字段 | 类型 | 必填 | 规则 |
|---|---|---|---|
| `offsets` | array | 否 | 省略或 `[]` = **恢复 setup 顺序**；`null` → `TYPE_MISMATCH`；非数组 → `TYPE_MISMATCH`。每项 `{slot, offset}`（仅这两键；未知 `UNKNOWN_FIELD`；缺 `MISSING_FIELD`）。 |
| `slot` | string | 是 | 必须存在 → 否则 `REF_NOT_FOUND`@`animations.<anim>.drawOrder[k].offsets[j].slot`；**同一 key 内 slot 重复** → `DUPLICATE_NAME`@`...offsets[j].slot`。 |
| `offset` | int（JSON 整数字面量） | 是 | 非整数/非数字 → `TYPE_MISMATCH`；Int32 外 → `VALUE_OUT_OF_RANGE`；**不另设 ±1e6 上限**（应用时 clamp）。 |

- **离散语义**：`t < 首帧` → setup 顺序；否则取最新 `time ≤ t` 的 key；该 key 的 offsets 为 `null/[]/省略` → setup 顺序。
- **应用算法（冻结）**：`Skeleton.Slots` 保持 setup 索引序；`Skeleton.DrawOrder`（`IReadOnlyList<Slot>`，默认=Slots 序）为当前绘制顺序。每个 key 从 **setup 顺序副本** `order` 开始；按 `offsets` **数组顺序**逐项：`i = order.IndexOf(slot); order.RemoveAt(i); order.Insert(clamp(i+offset, 0, order.Count−1), slot)`（`order.Count` 为 remove 后的数量）。数组顺序影响结果。
- `Skeleton.ApplyDrawOrderOffsets(IReadOnlyList<DrawOrderOffset>? offsets)`（null/空=Reset）；`Skeleton.ResetDrawOrder()`；`DrawOrderOffset{SlotIndex, Offset}`。`Skeleton.SetToSetupPose()` 重置 `DrawOrder` 为 setup；`SetSkin` 不改；`UpdateWorldTransform` 不改 `DrawOrder`；`state.Apply(skeleton)` 在 `UpdateWorldTransform` 之前应用 drawOrder。
- 渲染/构建器按 `Skeleton.DrawOrder` 遍历（而非 `Slots` 原序）；point/bbox 等无绘制项跳过。`DrawOrderTimeline{Times, KeyOffsets, KeyframeCount, EvaluateOffsets(double)}`。

### 14.6 Point / BoundingBox 附件

| 附件 | 允许键（精确） | 语义 / API |
|---|---|---|
| `type:"point"` | `type`、`path?`、`x?`、`y?`、`rotation?`、`color?` | x/y 默认 0（±1e7，px，slot 骨局部）；`rotation` 默认 0（度→弧度）；`color` 默认 `ffffffff`；`path` 默认=key（仅存储；**不要求 atlas 存在、不进 `RequiredAtlasRegions`**）。`PointAttachmentData{X,Y,Rotation}`；`PointAttachment.Data/X/Y/Rotation`；`Vector2 ToWorld(Slot) = slot.Bone.World.TransformPoint(X,Y)`；`float WorldRotation(Slot) = slot.Bone.WorldRotation + Rotation`（`WorldRotation=atan2(World.M12,World.M11)`）。 |
| `type:"boundingbox"` | `type`、`path?`、`vertices`（必填）、`color?` | `vertices` 数组长度 **3..65535**（<3 → `VALUE_OUT_OF_RANGE`@`...vertices`；>65535 → `LIMIT_EXCEEDED`）；每项对象只含 `x`、`y`（二者必填、number、有限、±1e7）；局部坐标（slot 骨局部）；`BoundingBoxAttachmentData{Vertices, VertexCount}`；`BoundingBoxAttachment.ComputeWorldVertices(Slot, Span<Vector2>)`（dest≥V，否则 `ArgumentException`）/`WorldVertices(Slot)`；世界 = `slot.Bone.World.TransformPoint(local)`。 |

- 两者均 `: Attachment`（`AttachmentData` 子类；Key、Path、Color）；`Slot.CurrentAttachment` 返回；旧 `Slot.Attachment`（RegionAttachment?）对它们为 null；`Slot.Mesh` null；新增 `Slot.Point`、`Slot.BoundingBox` 便捷属性。`SkinData.AttachmentCount` 计全部附件（含 point/bbox）；`TryGetAttachmentData` 可返回它们；`TryGetAttachment` 仍仅 region。
- 可位于任意 skin（default/alt），受 P2-A 的 `活动 skin → default` 查找与 `slot.attachment`/动画 attachment 时间轴切换；`slot.attachment` setup 仍须在 default 可解析。`path` 不进 `RequiredAtlasRegions`（仅 region+mesh）。
- 渲染跳过 point/bbox（不出 item、不报错、不计入统计）；`Skeleton.ComputeWorldVertices(slotIndex, span)` 对 bbox 返回 true（需 ≥V），对 point 返回 false。
- 不允许 `width`/`height`/`skin`/`rotation`（bbox）/`vertices`（point）等；未知键 → `UNKNOWN_FIELD`。`linkedmesh`/`clipping` 附件仍 `P2_NOT_SUPPORTED`（`path` 附件自 P2-C2 §15 支持）。

### 14.7 P2-C1 错误码（全部沿用 §8，不新增）

| 情况 | 错误码 @ path |
|---|---|
| 同 slot 同动画 `rgba` 与 `rgb`/`alpha` 混用 | `DUPLICATE_CHANNEL`@`animations.<anim>.slots.<slot>` |
| `rgb2`/`rgba2` 槽时间轴（P2-C1 视角） | 当时 `P2_NOT_SUPPORTED`@`animations.<anim>.slots.<slot>.rgb2|rgba2`；**P3a-1 §16 起合法**（写 `Slot.DarkColor`，见 §16.2/§16.5） |
| 槽颜色 value 形态/元素数错、元素类型错 | `TYPE_MISMATCH`@`...value` |
| 槽颜色分量越界 / 非有限 | `VALUE_OUT_OF_RANGE` / `NON_FINITE_NUMBER`@`...value[k]` |
| `inherit` 非法字符串 / 非字符串；带 curve；未知骨 | `VALUE_OUT_OF_RANGE`@`...inherit[k].value` / `TYPE_MISMATCH` / `UNKNOWN_FIELD` / `REF_NOT_FOUND`@`...bones.<bone>` |
| `deform` slot / attachment 不存在（default） / 非 mesh | `REF_NOT_FOUND`@`...deform[i].slot` / `REF_NOT_FOUND`@`...deform[i].attachment` / `TYPE_MISMATCH`@`...deform[i].attachment` |
| `deform` 同 (slot,attachment) 重复条目 | `DUPLICATE_CHANNEL`@`...deform[i].attachment` |
| `deform` value 长度 ≠ 2V（unweighted）/ 2I 或旧 2V（weighted）/ 元素 ±1e7 外 / 非有限 | `VALUE_OUT_OF_RANGE`@`...deform[i].keys[k].value` / `VALUE_OUT_OF_RANGE` / `NON_FINITE_NUMBER` |
| `deform` keys 缺失/非数组；keys=[] | 缺失 → `MISSING_FIELD`；`[]` 合法（仍校验目标） |
| `drawOrder` offsets slot 不存在 / 同 key 重复 / offset 非整数 / Int32 外 | `REF_NOT_FOUND`@`...offsets[j].slot` / `DUPLICATE_NAME`@`...offsets[j].slot` / `TYPE_MISMATCH` / `VALUE_OUT_OF_RANGE` |
| `drawOrder` 项缺 slot/offset；`offsets:null`；未知字段/curve | `MISSING_FIELD` / `TYPE_MISMATCH` / `UNKNOWN_FIELD` |
| `point` 未知字段/x,y,rotation 类型或越界 | `UNKNOWN_FIELD` / `TYPE_MISMATCH` / `VALUE_OUT_OF_RANGE` |
| `boundingbox` vertices <3 / >65535；项非对象/缺 x,y/非数字/越界/多余键 | `VALUE_OUT_OF_RANGE`@`...vertices` / `LIMIT_EXCEEDED`；`TYPE_MISMATCH`/`MISSING_FIELD`/`VALUE_OUT_OF_RANGE`/`UNKNOWN_FIELD` |
| 通用：time 不递增 / 末帧带 curve / 曲线非法 / 缺 time/value | `TIME_NOT_INCREASING` / `CURVE_ON_LAST_KEY` / `CURVE_INVALID` / `MISSING_FIELD` |
| 仍不支持（P2-C1 视角）：`linkedmesh`/`clipping` 附件；动画 `constraints` 时间轴；`physics` 约束；`skin:true`（`rgb2`/`rgba2`、`dark`、非 normal 混合自 P3a-1 §16 起支持） | `P2_NOT_SUPPORTED`（`blend` 用 `UNSUPPORTED_BLEND`） |

- **旧断言迁移（重要）**：`SKEL02F` 原以 `type:"point"` 验证 `P2_NOT_SUPPORTED` —— P2-C1 起 point/bbox 合法，P2-C2 §15 起 path 也合法；请只用 **`linkedmesh` 或 `clipping`**（`P2_NOT_SUPPORTED@...type`）。P1/P2-A/P2-B 其它旧断言保持。

### 14.8 夹具 `hero_fx`（P2-C1-1，task-24）

`tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/hero_fx.skel`（3286 B，sha256 `d26b4729dcb09f7738b6b250afd355e0e3cbec9936b76308aae64bac66081dae`；资源 `Characters/hero_fx`，**复用 `hero_mesh.atlas`** 的 `cloak_alt`/`badge`/`tag` 区域，不新增 atlas/PNG；`RequiredAtlasRegions=["cloak_alt","badge","tag"]`）。4 骨（`root`,`anchor`,`pivot`,`tip`）；5 槽 setup 序 `[body,badge,tag,fx_point,fx_hit]`；1 `default` skin；5 附件（mesh `body`(4v/2t, page1 `cloak_alt`) + region `badge`(16×16 center(10,0)) + region `tag`(8×8) + point `marker`{x10,y−4,rotation15°} + boundingbox `hitbox`(4 点 ±8)；`fx_point`/`fx_hit` 挂 tip）；1 动画 `fx`（duration 1.0 s；`SlotColorTimelineCount=3`、`InheritTimelineCount=1`、`DeformTimelineCount=1`、`DrawOrderTimelineCount=1`、`Timelines.Count=6`、`KeyframeCount=18`）。

**动画 `fx` 关键帧**：`badge.rgba` 0红→.5绿→1蓝；`tag.rgb` 0红→.5绿→1蓝 + `tag.alpha` 0:1→.5:.5→1:1；`pivot.inherit` 0 normal→.5 noScale→1 normal；`deform`(body/body) 0 zeros→.5 `[4,0,4,0,0,6,0,6]`→1 zeros；`drawOrder` 0 `{}`→.5 `[{body,2},{tag,−2}]`→1 `{}`。**t=0.5 的 drawOrder 工作序 = `[tag,badge,body,fx_point,fx_hit]`**（先 body 0→插 2，再 tag 1→插 0）；其余 t（<.5、≥1）= setup。**inherit noScale**：pivot pos(65.9808,45) rW45.3724° sx1 sy1；tip pos(80.0307,59.2337) rW45.3724° sx1 sy1；**normal**：pivot (65.9808,45) rW35.3724° sx1.483729 sy.829788；tip (90.1776,62.1783) rW35.3724° sx1.483729 sy.829788。**颜色字节**（t=0/.25/.5/.75/1）：badge `(255,0,0,255)/(128,128,0,255)/(0,255,0,255)/(0,128,128,255)/(0,0,255,255)`；tag `(255,0,0,255)/(128,128,0,191)/(0,255,0,128)/(0,128,128,191)/(0,0,255,255)`。**deform body 世界顶点**（t=0/.25/.5/.75/1）：`[(85.4549,50.8905),(104.8124,64.6331),(94.9004,73.4660),(75.5429,59.7234)]` / `[(87.8746,52.6083),(107.2321,66.3509),(93.0419,75.1222),(73.6844,61.3796)]` / `[(82.9142,50.7670),(94.1541,62.1540),(75.6870,74.7622),(64.4471,63.3752)]` / `[(81.5092,49.3436),(92.7492,60.7306),(77.8221,72.6547),(66.5822,61.2677)]` / 同 t0。badge 世界：normal `[(97.5533,59.4796),(116.9108,73.2222),(106.9988,82.0552),(87.6413,68.3126)]`；noScale `[(87.1292,55.0371),(98.3691,66.4241),(86.9821,77.6641),(75.7422,66.2771)]`。point：normal `ToWorld=(104.7541,68.5591)`, `WorldRotation=50.3724°`；noScale `(89.9024,63.5406)`, `60.3724°`。bbox 世界 = body t0 列表（normal）/ noScale `[(80.1042,47.9203),(91.3442,59.3073),(79.9572,70.5472),(68.7172,59.1602)]`。`tag` 世界固定 `[(-4,-4),(4,-4),(4,4),(-4,4)]`。
**渲染**（point/bbox 跳过）：t=0/.25/1 items `[body(page1 PointClamp), badge(page0 LinearClamp), tag(page0 LinearClamp)]`、12v/6t/18idx、2 段（page1 4v → page0 8v）；t=.5/.75 items `[tag,badge,body]`、2 段（page0 8v → page1 4v）。逐步推导、逐点表、UV/索引/颜色与错误码见 README 的 P2-C1 节。

### 14.9 P2-C1 兼容性 / 仍不支持

- P1/P2-A/P2-B 文件与旧断言保持（`hero*`/`hero_mesh*`/`hero_ik*` 未改动）；`Skeleton.UpdateWorldTransform` 在无新时间轴/无 deform 时数值不变（deform 无条目=全 0）。
- **仍 `P2_NOT_SUPPORTED`**：`linkedmesh`/`clipping` 附件（`path` 自 P2-C2 §15 支持）；`animations.<anim>.constraints` 时间轴；`constraints` 的 `physics`/`skin:true`（`path` 自 P2-C2 §15 支持）；`deform` 条目的 `skin` 字段（未知键）；`skin` 标记骨；多轨混合（多轨文档见 editor-save）。（`rgb2`/`rgba2`、`dark`、非 normal 混合自 P3a-1 §16 支持。）
- **P2-C1 不含**：约束时间轴（P2-C2/后续）、Path/Physics、多轨状态机、Clipping/双色、LinkedMesh。

---

## 15. P2-C2 扩展（v1.4，2026-12-19，task-33 冻结）：`PathAttachment` + Path 约束（`type:"path"`）

> 本节是 §8 / §9.2 / §13.1 的**加性**增补：附件 `type:"path"` 与顶层 `constraints[]` 的 `type:"path"` 解冻。P1/P2-A/P2-B/P2-C1 文件与语义保持有效。**不含**：`physics` 约束、`linkedmesh`/`clipping` 附件、约束时间轴、多轨混合、`skin` 标记（`rgb2`/`rgba2`/`dark`/非 normal 混合自 P3a-1 §16 支持）。
> **JSON 版本**：`format` 仍 `"stone-skeleton"`、`version` 仍整数 `1`；「v1.4」只是本文修订号。**P2-C2 不新增错误码**（全部沿用 §8）。
> **实现状态**：runtime-core `task-34` 按本节实现（`PathAttachment`/`PathSolver`/Reader/排序）；verification `SKEL32+`；夹具 `hero_path` 与数值见 §15.6 与 README 的 P2-C2 节。

### 15.1 `path` 附件（`type:"path"`）

允许键**精确为**：`type`、`path?`、`closed?`、`constantSpeed?`、`vertices`（必填）、`color?`；其它 → `UNKNOWN_FIELD`。

| 字段 | 类型 | 必填 | 默认 | 规则 |
|---|---|---|---|---|
| `type` | string | 是 | — | `"path"`。 |
| `path` | string | 否 | =附件 key | 仅存储（图集/区域名，**不要求 atlas 存在、不进 `RequiredAtlasRegions`**）。 |
| `closed` | bool | 否 | `false` | 是否闭合。`true` 要求 N≥2（≥7 点）且**末点==首点**（`|dx|,|dy| ≤ 1e-4`，否则 `VALUE_OUT_OF_RANGE@...vertices[last]`）。非 bool → `TYPE_MISMATCH`。 |
| `constantSpeed` | bool | 否 | `false` | 仅影响 `positionMode=percent` 的起点映射（§15.3）。非 bool → `TYPE_MISMATCH`。 |
| `vertices` | array | 是 | — | 长度必须 **= 3N+1**（N≥1；open ≥4；closed N≥2 且 ≥7，末点==首点）；否则 `VALUE_OUT_OF_RANGE@...vertices`；总点数 >65535 → `LIMIT_EXCEEDED@...vertices`。每项对象仅 `{x,y}`：非对象 `TYPE_MISMATCH`；缺 x/y `MISSING_FIELD`；非数字 `TYPE_MISMATCH`；非有限 `NON_FINITE_NUMBER`；±1e7 外 `VALUE_OUT_OF_RANGE`；多余键 `UNKNOWN_FIELD`。**坐标为 target slot 的骨局部绝对控制点**（不是相对前一端点）；每段 `P0=C[3i], C1=C[3i+1], C2=C[3i+2], P3=C[3i+3]`。 |
| `color` | string | 否 | `ffffffff` | `rrggbbaa`（调试/通用色；path 不渲染，仅存储）。 |

- **世界控制点** = `targetSlot.Bone.World.TransformPoint(local)`（`PathAttachment.ComputeWorldVertices(Slot, Span<Vector2>)`，dest≥控制点数否则 `ArgumentException`；`WorldVertices(Slot)`）。
- path 可放任意 skin、可被 `slot.attachment`/skin/attachment 时间轴切换；`Slot.CurrentAttachment` 返回；新增 `Slot.Path`（`PathAttachment?`）；旧 `Slot.Attachment`/`Slot.Mesh` 对 path 为 null。渲染跳过 path（不出 item、不报错）；`Skeleton.ComputeWorldVertices(slotIndex, span)` 对 path 返回 **true** 并写世界控制点（span≥控制点数）。
- **约束 target 的加载校验只看 target slot 的 setup 附件名（`Slots[i].attachment`）+ default skin**：setup 附件名为 null/空 → `TYPE_MISMATCH@...target`；default 无该附件 → `REF_NOT_FOUND@...target`；存在但非 PathAttachment → `TYPE_MISMATCH@...target`；slot 不存在 → `REF_NOT_FOUND@...target`。**运行期用 `targetSlot.CurrentAttachment as PathAttachment`**（当前不是 path → 该约束本轮 no-op）。
- API：`PathAttachmentData : AttachmentData {Vertices(IReadOnlyList<Vector2> 局部控制点), Closed, ConstantSpeed, SegmentCount=(count−1)/3}`；`PathAttachment : Attachment {Data, Closed, ConstantSpeed, Vertices, SegmentCount, ComputeWorldVertices, WorldVertices}`。

### 15.2 `path` 约束（`constraints[]` 的 `type:"path"`）

允许键：`type`、`name`、`order`、`skin`、`bones`、`target`、`positionMode`、`spacingMode`、`rotateMode`、`rotation`、`position`、`spacing`、`rotateMix`、`translateMix`；其它 → `UNKNOWN_FIELD`。`type` 为 `physics`/未知 → `P2_NOT_SUPPORTED`；`"path"` 已解冻；`skin:true` → `P2_NOT_SUPPORTED`。

| 字段 | 类型 | 必填 | 默认 | 规则 |
|---|---|---|---|---|
| `bones` | string[] | 是 | — | 路径上的骨（按顺序）；长度 1..512；每项已存在（`REF_NOT_FOUND@...bones[j]`）；空 → `VALUE_OUT_OF_RANGE@...bones`；>512 → `LIMIT_EXCEEDED@...bones`；重复 → `VALUE_OUT_OF_RANGE@...bones[j]`；非字符串 → `TYPE_MISMATCH`。 |
| `target` | string | 是 | — | 目标 **slot 名**；slot 不存在 → `REF_NOT_FOUND@...target`；setup 附件非 PathAttachment → `TYPE_MISMATCH@...target` / `REF_NOT_FOUND@...target`（见 §15.1 校验）。 |
| `positionMode` | string | 否 | `"percent"` | `"fixed"`（`position`=绝对弧长 px）或 `"percent"`（`position`∈[0,1] 比例）；非字符串 `TYPE_MISMATCH`；非法字符串 `VALUE_OUT_OF_RANGE@...positionMode`。 |
| `spacingMode` | string | 否 | `"length"` | `"length"` \| `"fixed"` \| `"percent"` \| `"proportional"`；同上错误。 |
| `rotateMode` | string | 否 | `"tangent"` | `"tangent"` \| `"chain"` \| `"chainScale"`；同上错误。 |
| `rotation` | number | 否 | `0` | 度→弧度；角度域 ±360000°；加在世界目标角上。 |
| `position` | number | 否 | `0` | ±1e7；fixed=px，percent=[0,1] 比例（越界按 wrap/clamp）。 |
| `spacing` | number | 否 | `0` | ±1e7；各 spacingMode 含义见 §15.3。 |
| `rotateMix` | number | 否 | `1` | `[0,1]`；0=不写旋转/不缩放。 |
| `translateMix` | number | 否 | `1` | `[0,1]`；0=不写 X/Y。 |

- API/枚举：`ConstraintType` 增 `Path`（Ik=0, Transform=1, Path=2）；`PathPositionMode{Fixed,Percent}`、`PathSpacingMode{Length,Fixed,Percent,Proportional}`、`PathRotateMode{Tangent,Chain,ChainScale}`；`PathConstraintData : ConstraintData {BoneIndices, BoneNames, TargetSlotIndex, TargetSlotName, PositionMode, SpacingMode, RotateMode, Rotation, Position, Spacing, RotateMix, TranslateMix}`；`PathConstraintInstance : ConstraintInstance {new PathConstraintData Data, IReadOnlyList<Bone> Bones, Slot Target}`；`PathSolver` public static：`Solve(Skeleton, PathConstraintInstance)`、`ComputeLength(PathAttachment, Slot)`、`SamplePoint(PathAttachment, Slot, float distance)`、`SampleTangent(PathAttachment, Slot, float distance)`；常量 **`SubdivisionsPerSegment=16`**。
- 排序/调度与其他约束完全一致：与 IK/Transform 一起按 `(order, 文件序)` 稳定排序；每次 `UpdateWorldTransform` 全量算 world → 逐个约束 Solve（每个约束后全量重算 world）→ 末 `PoseVersion++`（一次）。`SetToSetupPose` 后下一次 `UpdateWorldTransform` 重新求解。

### 15.3 `PathSolver` 算法（冻结；纯自研）

世界 = skeleton 空间；`C[k]` = 世界控制点（`targetSlot.Bone.World × path 局部点`）；N=(控制点数−1)/3；第 i 段 `P0=C[3i],P1=C[3i+1],P2=C[3i+2],P3=C[3i+3]`；`B(u)=(1−u)³P0+3(1−u)²uP1+3(1−u)u²P2+u³P3`；`B′(u)=3(1−u)²(P1−P0)+6(1−u)u(P2−P1)+3u²(P3−P2)`。

**1) 弧长表（K=16）**：`u_j=j/16`（j=0..16）；`acc[0]=0`，`acc[j]=acc[j−1]+|B(u_j)−B(u_{j−1})|`；`segLen=acc[16]`；`cum[i]=Σ_{<i}segLen`；`L=cum[N]`。

**2) `Sample(s)`（全程弧长）**：open → `s=clamp(s,0,L)`；closed → `s=wrap(s,[0,L))`。取最大 i 使 `cum[i]≤s`（clamp 到 N−1）；`local=s−cum[i]`；取最大 j∈[0,15] 使 `acc[j]≤local`（`local≥segLen` 时 j=15、local=segLen）；`den=acc[j+1]−acc[j]`，`t=den≤1e-12?0:(local−acc[j])/den`；`u=clamp((j+t)/16,0,1)`；`Point=B_i(u)`；`Tangent=normalize(B′_i(u))`（`|B′|<1e-6` 时回退 `normalize(P3−P0)`）。

**3) `PctToArc(p)`（仅 `positionMode=percent` 的起点）**：
- `constantSpeed=true`：closed → `p=wrap(p,[0,1))`，`s=p·L`；open → `p=clamp(p,0,1)`，`s=p·L`。
- `constantSpeed=false`：closed → `q=wrap(p·N,[0,N))`，`seg=min(floor(q),N−1)`，`u=q−seg`；open → `p=clamp(p,0,1)`，`p=1→s=L`，否则 `q=p·N`，`seg=min(floor(q),N−1)`，`u=q−seg`；`s=cum[seg]+InterpAcc(seg, u·16)`（acc 表线性插值）。
- `positionMode=fixed`：`s0=Position`（px；**不受 constantSpeed 影响**）。

**4) 起点与间距（B=bones 数）**：`s0 = positionMode=="fixed" ? Position : PctToArc(Position)`；`Offset_i`（i=0..B−1）：
| spacingMode | `Offset_i` |
|---|---|
| `length` | `i·Spacing`（px） |
| `percent` | `i·Spacing·L` |
| `fixed` | `i·(L/B)`（**忽略 Spacing，等分整条路径**） |
| `proportional` | `Spacing·Σ_{k<i} len_k`，`len_k = bone_k.Data.Length × sqrt(bone_k.World.M11²+M12²)`（**约束开始时快照**） |

`s_i=s0+Offset_i`；`L<1e-6` → no-op；`(P_i,T_i)=Sample(s_i)`。骨头数不设可达性限制（超出则停在端点 / 绕圈）。

**5) 平移（先做；translateMix）**：快照全部当前世界原点 `cur_i=bone.World.Translation`；`newWorld=cur_i+(P_i−cur_i)·translateMix`；`local=parentWorld⁻¹·newWorld`（根骨：`newWorld−(skeleton.x,y)`）；写 `Bone.X/Y`。`translateMix=0` 不写；全部写完后全量重算世界矩阵。

**6) 旋转（后做；rotateMix；按 bones 顺序逐骨，写后全量重算世界）**：`desired` 世界角 `R_i`：`tangent` → `angle(T_i)`；`chain`/`chainScale` → `i<B−1` 用 `angle(P_{i+1}−P_i)`（`|P_{i+1}−P_i|<1e-5` 用 `angle(T_i)`），`i=B−1` 用 `angle(T_i)`；B=1 → tangent。`R_i += Rotation`（弧度）。
- 局部写回：`P_lin`=父世界线性（根=单位）；`v=P_lin⁻¹·unit(R_i)`；`φ=atan2(v.y,v.x)`；`desiredLocal=φ−bone.Data.ShearX`；`newRotation=bone.Rotation+NormalizeAngle(desiredLocal−bone.Rotation)·rotateMix`。`rotateMix=0` 不写旋转/不缩放。
- **chainScale**（`i<B−1 && rotateMix>0`）：`d=|P_{i+1}−P_i|`；`curLen=bone.Data.Length×sqrt(M11²+M12²)`（调整前当前世界）；`curLen>1e-5 && d>1e-5` → `factor=d/curLen`；`bone.ScaleX *= 1+(factor−1)·rotateMix`；随后重算世界再写旋转。**最后一段不缩放**。
- 旋转后重算世界；后续骨用更新后的父世界。

**7) 退化 / 幂等 / 近似**：`L<1e-6`、`rotateMix=translateMix=0`、目标当前附件非 PathAttachment → no-op；open clamp、closed wrap；越界/负 position 按上述 clamp/wrap；退化控制点不抛异常（tangent 回退 `P3−P0`）。**base（mixes=1、路径世界不变）两次 `UpdateWorldTransform` 幂等**（第二次已对齐）；`mix<1` 不幂等（逐次逼近）。非 Normal 继承 / 负缩放 / 父旋转+非均匀缩放的局部角/缩放回写按父线性逆近似（同 Transform world 写回，§13.3 第 7 条）。`SetToSetupPose` 复位骨/附件/DrawOrder/deform；Path 约束不参与 setup 姿态，之后 `UpdateWorldTransform` 重新求解。

**8) 与 IK/Transform 共存**：同一个 `constraints[]` 按 `(order, 文件序)` 统一调度；路径约束修改 `bones` 的 X/Y/Rotation(/ScaleX) 后，后续约束看到更新后的世界（每个约束后全量重算）；约束求值目标 slot 的**当前** PathAttachment。

### 15.4 错误码（P2-C2；全部沿用 §8，不新增）

| 情况 | 错误码 @ path |
|---|---|
| path 附件 vertices 非数组 / 长度非 3N+1 / closed N<2 / closed 末点≠首点（>1e-4） | `TYPE_MISMATCH` / `VALUE_OUT_OF_RANGE@...vertices` / `VALUE_OUT_OF_RANGE@...vertices` / `VALUE_OUT_OF_RANGE@...vertices[last]` |
| vertices 项非对象 / 缺 x,y / 非数字 / 非有限 / ±1e7 外 / 多余键；总点数>65535 | `TYPE_MISMATCH` / `MISSING_FIELD` / `TYPE_MISMATCH` / `NON_FINITE_NUMBER` / `VALUE_OUT_OF_RANGE` / `UNKNOWN_FIELD`；`LIMIT_EXCEEDED@...vertices` |
| closed/constantSpeed 非 bool；未知键 | `TYPE_MISMATCH`；`UNKNOWN_FIELD` |
| path 约束 bones 空 / >512 / 重复 / 非字符串 / 不存在 | `VALUE_OUT_OF_RANGE@...bones` / `LIMIT_EXCEEDED@...bones` / `VALUE_OUT_OF_RANGE@...bones[j]` / `TYPE_MISMATCH` / `REF_NOT_FOUND@...bones[j]` |
| target 缺失 / slot 不存在 / setup 附件 null / default 无附件 / 非 path | `MISSING_FIELD` / `REF_NOT_FOUND@...target` / `TYPE_MISMATCH@...target` / `REF_NOT_FOUND@...target` / `TYPE_MISMATCH@...target` |
| positionMode/spacingMode/rotateMode 非字符串 / 非法字符串 | `TYPE_MISMATCH` / `VALUE_OUT_OF_RANGE@对应字段` |
| rotation > ±360000° / position,spacing > ±1e7 / mixes 越界 / 类型错 | `VALUE_OUT_OF_RANGE`（mixes [0,1]）/ `TYPE_MISMATCH` |
| `skin:true`；`type` 为 `physics`/未知；`linkedmesh`/`clipping` 附件 | `P2_NOT_SUPPORTED` |
| 其它：缺/未知字段、order 等 | `MISSING_FIELD` / `UNKNOWN_FIELD` / 同 §13 |

- 约束 `type` 为 `path` 现在**合法**；P2-B 时用于 `SKEL02E` 的 `type:"path"` 负例需改为 `type:"physics"`（或未知值）。`SKEL02F` 负例请只用 `linkedmesh` 或 `clipping`（`path`、point、bbox 均已合法）。

### 15.5 夹具 `hero_path`（P2-C2-2，task-33）

`tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/hero_path.skel`（1742 B，sha256 `01e0e7e5a5d3862d8f09c79f681b81aaa4b06aeaf756b0442ae947aa0e03a955`；资源 `Characters/hero_path`；`skeleton.atlas` 仅占位 `Characters/hero.atlas`；**`RequiredAtlasRegions=[]`**；未改旧夹具/无新 atlas/PNG）。

**结构**：bones 4：`root` + `b0`,`b1`,`b2`（均 parent root、x=0,y=0,length=20，兄弟骨）；slots 2：`track`（bone root，attachment `track`=open path）、`track_closed`（bone root，attachment `track_closed`=closed path）；均不渲染（render builder 0 items）。attachments：`track` open 2 段 7 点 `(0,0),(20,40),(60,40),(80,0),(95,5),(115,25),(140,40)`；`track_closed` closed 2 段 7 点 `(0,0),(0,−30),(90,−30),(90,0),(90,30),(0,30),(0,0)`、`closed:true`；constantSpeed 均 false。constraints 1：`path_main`（type path，order 0，bones `[b0,b1,b2]`，target `track`，percent/length/tangent，rotation0，position0，spacing24，rotateMix1，translateMix1）。

**路径弧长（K=16）**：`track` segLen=[105.284367, 72.277032]、cum=[0,105.284367]、**L=177.561398**；`track_closed` segLen=[109.718717,109.718717]、cum=[0,109.718717]、**L=219.437434**。

**base 期望**：`s=[0,24,48]`；Sample → `P=(0,0)/(14.1566,19.2695)/(35.3713,29.6818)`，切线角 `63.4349°/42.1567°/7.8457°`；b0/b1/b2 局部 X,Y = 世界 pos = 上述 P；Rotation = 63.4349°/42.1567°/7.8457°；ScaleX=ScaleY=1；base 幂等。

**变体摘要**（详表/推导见 README 的 P2-C2 节）：fixed position=10 → s=[10,34,58]、rot 55.8252/29.5500/−9.0470；percent position=.25 cs=false → s0=52.642183、P=(40,30)/(62.2732,22.2071)/(77.7691,4.1558)、rot 0/−36.6485/−60.0574；cs=true → s0=44.390350、P=(31.8369,29.0055)/(55.2104,26.4814)/(73.2553,11.0491)、rot 13.7921/−25.4174/−53.3160；spacing=fixed → s=[0,59.187133,118.374266]；spacing=percent .2 → s=[0,35.512280,71.024559]；spacing=proportional 1.0 → s=[0,20,40]；rotate=chain → rot 53.6966/26.1422/7.8457（P 同 base）；rotate=chainScale → 同角度 + sx 1.195534/1.181613/1（b2 不缩）；rotateMix=0 → pos=P,rot=0；translateMix=0 → pos=(0,0),rot=tangent；both .5 → pos=P×.5、rot=.5×tangent；closed（target 改 `track_closed`，position .9）→ s0=201.477798、s=[201.477798,225.477798→wrap 6.040364,249.477798→30.040364]、P=(9.36,14.4)/(1.2711,−5.8807)/(20.4579,−19.2133)、rot −147.9946/−65.4791/−16.6143；closed+chain：position 0 → rot −49.3361/−12.2817/−3.9334；position .9 → rot −111.7443/−34.7950/−16.6143。

### 15.6 P2-C2 兼容性 / 仍不支持

- P1/P2-A/P2-B/P2-C1 文件与旧 SKEL 断言保持（`hero*`/`hero_mesh*`/`hero_ik*`/`hero_fx*` 未改动）。无 `path` 附件/约束时渲染与姿态与旧版逐项一致。
- **仍 `P2_NOT_SUPPORTED`**：`physics` 约束；`linkedmesh`/`clipping` 附件；`animations.<anim>.constraints` 时间轴；`skin:true`；`skin` 标记骨；多轨混合。（`rgb2`/`rgba2`、`dark`/双色、非 normal 混合自 P3a-1 §16 支持。）
- **P2-C2 不含**：`physics` 约束（P3/后续）、多轨状态机（由 P2-C2-1 editor-save 另行负责，不在 §15）、Clipping/双色、LinkedMesh。

---

## 16. P3a-1 扩展（v1.5，2026-12-20，task-38 冻结）：双色染色（`dark` / `rgb2` / `rgba2`）+ 四混合模式

> 本节是 §4.4 / §4.6 / §8 / §9.2 的**加性**增补：`slot.dark`、槽暗色时间轴 `rgb2`/`rgba2`、`slot.blend` 的 `additive`/`multiply`/`screen` 解冻。P1/P2-A/P2-B/P2-C1/P2-C2 文件与语义保持有效（默认 dark=白 + Normal 输出逐字节不变）。**多轨文档**由 editor-save 另行负责（不在 §16）；仍不含 `alpha2`/`rgb3`、`linkedmesh`/`clipping`、`physics` 约束、约束时间轴、`skin` 标记。
> **JSON 版本**：`format` 仍 `"stone-skeleton"`、`version` 仍整数 `1`；「v1.5」只是本文修订号。**P3a-1 不新增错误码**（沿用 §8）。
> **实现状态**：`slot.dark`/`rgb2`/`rgba2`/`slot.blend` 由 lead 落盘（Reader/Runtime/Animating 颜色混合）；双色+混合由 render-assets `task-37` 落盘（`SkeletalColorMath`/`SkeletalVertex.DarkColor`/`SkeletalDrawItem.DarkColor`/`ResolveBlendState`）；夹具 `hero_top` 见 §16.6 与 README 的 P3a-1 节。

### 16.1 `slot.dark`（双色暗色）

`slots[i].dark` 可选，**rrggbbaa** 8 位十六进制字符串（大小写 hex 均可；`slot.color` 同一解析规则）；省略 = `ffffffff`（白）。非字符串 `TYPE_MISMATCH`；非 8 位字符串/非法 hex 字符 `VALUE_OUT_OF_RANGE`@`slots[i].dark`。

- 数据/运行时：`SlotData.DarkColor`、`Slot.DarkColor`（`Microsoft.Xna.Framework.Color`）；setup 取 `slot.dark`。`Slot.SetToSetupPose()`/`Skeleton.SetToSetupPose()` 复位为 `SlotData.DarkColor`；`SetSkin` **不改**。`Slot.Blend` 来自 `SlotData.Blend`。
- **启用判据（只看 RGB）**：`slot.DarkColor.R<255 || G<255 || B<255` → 双色启用；RGB 全 255（含 `ffffff80` 这类 A≠255）→ 双色关闭、走旧路径。默认 `ffffffff` 关闭。是否启用由 `slot.DarkColor`（运行时当前值）决定，不由 `slot.color`/Tint/attachment.color 决定。
- `dark.a`：**不参与**最终 RGB/alpha（只存储/时间轴/顶点字段携带）。`slot.dark` 的 A 值保留在 `Slot.DarkColor` 与顶点 `DarkColor` 中。

### 16.2 暗色时间轴 `rgb2` / `rgba2`（`animations.<a>.slots.<slot>.rgb2|rgba2`）

| 通道 | 关键帧 `value` | 目标与语义 |
|---|---|---|
| `rgb2` | `[r,g,b]` 3 个 number，各 `[0,1]` | 写 `Slot.DarkColor` **R,G,B**；A 保持当前（setup，或同动画 `rgba2` 结果——但两者互斥） |
| `rgba2` | `[r,g,b,a]` 4 个 number，各 `[0,1]` | **绝对**写 `Slot.DarkColor` 四通道 |

- 关键帧形状 `{time,value,curve?}`；`time` 严格递增/[0,86400]；线性/`"stepped"`/Bezier 规则同 P2-C1 槽颜色（末帧不得带 curve → `CURVE_ON_LAST_KEY`；非法 `CURVE_INVALID`）；分段统一 progress 逐分量线性；`t≤首帧` 首值、`t≥末帧` 末值；字节换算 `floor(clamp(v,0,1)*255+0.5)`；时长计入 `AnimationData.Duration`、每 key 计 1 帧。
- **可共存**：`rgb2`/`rgba2` 与 light 的 `rgb`/`rgba`/`alpha` 可在同 slot 同动画共存（light→`Slot.Color`，dark→`Slot.DarkColor`，互不干扰）；`rgb`/`rgba`/`alpha` 的旧互斥不变。
- **互斥**：同 slot 同动画 `rgba2` 与 `rgb2` 混用 → `DUPLICATE_CHANNEL`@`animations.<a>.slots.<slot>`（`rgba2` 与 `rgb2` 不能同时存在，即使只写 dark 不同分量）。
- **仍无** `alpha2` / `rgb3`：作为 slot 通道键 → `UNKNOWN_FIELD`@`animations.<a>.slots.<slot>.<key>`。
- 类型/值域：value 元素数不符（rgb2≠3、rgba2≠4）→ `TYPE_MISMATCH`；元素非数字 → `TYPE_MISMATCH`；非有限 `NON_FINITE_NUMBER`；越界 `[0,1]` → `VALUE_OUT_OF_RANGE`；其它未知通道 `UNKNOWN_FIELD`。
- 实现：复用 `SlotColorTimeline`；`SlotColorKind` 增 `Rgb2=3`、`Rgba2=4`；`ComponentCount`：rgba/rgba2=4、rgb/rgb2=3、alpha=1；**`SlotColorTimelineCount` 计入全部 5 种 kind**（rgb2/rgba2 各算 1 条，不另加 dark 计数）。`Apply` 直接写 `Slot.DarkColor`；多轨颜色混合已由 lead 扩到 dark（light 0..3 + dark 4..7 per slot，计数/行为一致；多轨细则见 editor-save 文档）。

### 16.3 双色染色渲染公式（冻结；render-assets 最终实现）

- `light` = 旧顶点色 = `attachment.color × slot.Color × Tint`（逐通道 8 位 `(a*b+127)/255`），再 `light.A = round(light.A × clamp(Opacity))`（与旧 `ComposeColor` 完全相同）。`Opacity` 只作用于 `light.A`。
- 启用双色时：**顶点 `DarkColor` = `slot.DarkColor × Tint`**（RGB 与 A 均 8 位 `(a*b+127)/255`；Tint 白=原字节）。`attachment.color`、`slot.Color`、`Opacity` **不**乘进 dark。`SkeletalDrawItem.DarkColor` = `slot.DarkColor`（渲染数据层；Tint 在装配期乘入顶点）。
- **shader（PS）**：`a = tex.a * light.a`；`darkEnabled = (vertex.DarkColor.r<0.998 || g<0.998 || b<0.998)`（8 位：255=白关闭、254=启用）；启用 → `straight = tex.rgb * lerp(dark.rgb, light.rgb, tex.r)`；否则旧式 `straight = tex.rgb * light.rgb`。`straight` 是**直通 alpha** 的 RGB（未乘 a）；最终 alpha 恒 `a`。`dark.a` 不参与（`lerp` 只用 `dark.rgb`）。
- 等价：`lerp(dark,light,tex.r)=dark+(light−dark)·tex.r`；`tex.r` 是纹理采样 R ∈[0,1]。
- CPU 参考（`Rendering/SkeletalColorMath.cs`）：`SkeletalColorMath.StraightRgb(texRgb, texR, lightRgb, darkRgb)`、`IsDualColorEnabled(darkColor)`、`ComposeDarkColor(slotDark, tint)`、`BlendReference(mode, straight, a, dstRgb)`、`BlendAlphaReference(...)`。
- **默认 `dark=白`（或 RGB 白）→ 旧路径 `straight=tex·light`，PS 输出 `(straight,a)`；配合 Normal 旧 BlendState → 与 P1/P2 输出逐字节一致。**

### 16.4 `slot.blend` 与四混合模式

`slot.blend` 允许 `normal|additive|multiply|screen`（默认 `normal`）；非字符串 `TYPE_MISMATCH`；未知字符串 → **`UNSUPPORTED_BLEND`@`slots[i].blend`**（P1 曾拒绝 additive/multiply/screen；P3a-1 放行四值）。`SkeletalBlendMode{Normal=0,Additive=1,Multiply=2,Screen=3}`。

记 `straight` = 上节双色/旧路径得到的直通 alpha RGB；`a = tex.a*light.a`。**先双色得 `straight`/`a`，再按模式**：所有模式 `ColorBlendFunction=Add`、`AlphaBlendFunction=Add`、`BlendFactor` 不用（White）、`ColorWriteChannels=All`。

| mode | PS 输出 RGB | PS 输出 A | ColorSource | ColorDest | AlphaSource | AlphaDest | 等价 `dst′ RGB` |
|---|---|---|---|---|---|---|---|
| `normal` | `straight` | `a` | SourceAlpha | InverseSourceAlpha | One | InverseSourceAlpha | `straight·a + dst·(1−a)`（`BlendState.NonPremultiplied`，对象与旧完全相同） |
| `additive` | `straight·a`（预乘） | `a` | One | One | One | One | `dst + straight·a`；alpha `dstA + a` |
| `multiply` | `straight·a`（预乘） | `a` | DestinationColor | InverseSourceAlpha | One | InverseSourceAlpha | `dst·(1−a + straight·a)`（a=1→`dst·straight`；a=0→dst） |
| `screen` | `straight·a`（预乘） | `a` | One | InverseSourceColor | One | InverseSourceAlpha | `straight·a + dst·(1−straight·a)`（a=1→`dst+straight−dst·straight`） |

- shader 统一：`float4 BlendParams; // x = 0 Normal,1 Additive,2 Multiply,3 Screen`；PS 双色后 `if (BlendParams.x > 0.5) rgb *= a;`，输出 `float4(rgb,a)`；Normal 不预乘。
- C#：`SkeletalMeshRenderer.ResolveBlendState(SkeletalBlendMode)`（Normal→`BlendState.NonPremultiplied`；Additive/Multiply/Screen→按上表自定义静态 BlendState）、`GetShaderBlendMode(mode)`（0..3）；每段设置 `gd.BlendState=ResolveBlendState(seg.Blend)` + `BlendParams.x`，batch 结束 try/finally 恢复旧 BlendState。**非 Normal 不再跳过/不再告警。**
- **段键不变**：`页纹理对象身份 × Blend × Sampler`（仅相邻同键合并）；不同 blend 自然不同段。Normal 仍用旧 `BlendState.NonPremultiplied` 对象 → 旧输出逐字节不变（P1 render probe 186 保持）。

### 16.5 错误码（P3a-1；全部沿用 §8，不新增）

| 情况 | 错误码 @ path |
|---|---|
| `slot.dark` 非 8 位 / 非 hex 字符 / 非字符串 | `VALUE_OUT_OF_RANGE` / `TYPE_MISMATCH`@`slots[i].dark` |
| `slot.blend` 未知字符串 / 非字符串 | `UNSUPPORTED_BLEND` / `TYPE_MISMATCH`@`slots[i].blend` |
| `rgba2` + `rgb2` 同 slot 同动画 | `DUPLICATE_CHANNEL`@`animations.<a>.slots.<slot>` |
| `rgb2`/`rgba2` value 元素数错 / 非数字 / 越界 / 非有限 | `TYPE_MISMATCH` / `NON_FINITE_NUMBER` / `VALUE_OUT_OF_RANGE`@`...value` |
| `alpha2` / `rgb3` | `UNKNOWN_FIELD`@`animations.<a>.slots.<slot>.<key>` |
| time/curve/缺字段 | `TIME_NOT_INCREASING` / `CURVE_ON_LAST_KEY` / `CURVE_INVALID` / `MISSING_FIELD`（同 P2-C1） |

- **旧断言迁移**：① `blend` 非 normal 旧 `UNSUPPORTED_BLEND` 断言应改为合法（additive/multiply/screen 均通过）；未知 blend 仍 `UNSUPPORTED_BLEND`；② `rgb2`/`rgba2` 旧 `P2_NOT_SUPPORTED` 断言现为合法；③ `slot.dark` 旧 `P2_NOT_SUPPORTED` 断言现为合法；④ `SKEL02F` 仍只用 `linkedmesh`/`clipping`；`SKEL02E` 仍只用 `physics`。

### 16.6 夹具 `hero_top`（P3a-1，task-38）

`tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/hero_top.skel`（2275 B，sha256 `ae8c9cc4fde77609199189f4e7d91cc44938904aa0a03f9264dd2d78e1a492a6`；资源 `Characters/hero_top`；**复用 `hero_mesh.atlas` page0 `badge`**；`RequiredAtlasRegions=["badge"]`；无新 atlas/PNG；未改旧夹具）。

**结构**：bones=1（`root`）；slots=4 setup 序 `normal(normal, dark白)`,`additive(additive, dark ff4040ff)`,`multiply(multiply, dark 20408080)`,`screen(screen, dark白)`；每槽 region `badge` 16×16，x=10/40/70/100；skins=1 default；attachments=4；animations=1 `top`（duration 1.0，5 条 `SlotColorTimeline`、15 帧、`SlotColorTimelineCount=5`）。

**时间轴**：`additive.rgba` 0 [1,1,1,1]→.5 [1,.5,.5,1]→1 [.5,.5,1,1]；`additive.rgba2` 0 [1,.25,.25,1]→.5 [.25,.5,1,.5]→1 [.25,.25,.25,1]；`multiply.rgb` 0 [1,.5,.5]→.5 [.5,1,.5]→1 [.5,.5,1]；`multiply.alpha` 0:1→.5:.5→1:1；`multiply.rgb2` 0 [.25,.5,.75]→.5 [.75,.75,.25]→1 [.5,.25,.5]（A 保 setup 128）。

**颜色字节（t=0/.25/.5/.75/1；light / dark）**：additive light `(255,255,255,255)/(255,191,191,255)/(255,128,128,255)/(191,128,191,255)/(128,128,255,255)`，dark `(255,64,64,255)/(159,96,159,191)/(64,128,255,128)/(64,96,159,191)/(64,64,64,255)`；multiply light `(255,128,128,255)/(191,191,128,191)/(128,255,128,128)/(128,191,191,191)/(128,128,255,255)`，dark `(64,128,191,128)/(128,159,128,128)/(191,191,64,128)/(159,128,96,128)/(128,64,128,128)`；normal/screen 恒 `(255,255,255,255)`。顶点 `Color`=light、`DarkColor`=dark×Tint(白)=dark 原字节。

**渲染**：4 items / 16v / 8t / 24idx / **4 段**（段序 normal→additive→multiply→screen，每段 4v/2t、页 page0 `badge`、LinearClamp；段内索引均 `[0,1,2,0,2,3]`）。`SkeletalDrawItem.Blend` 依次 Normal/Additive/Multiply/Screen；`DarkColor` 依次白/(255,64,64,255) 等按表/白。CPU 双色参考（`tex=(r,0.5,0.25,1)`，r=0/.25/.5/.75/1）与完整表见 README 的 P3a-1 节。

### 16.7 P3a-1 兼容性 / 仍不支持

- 旧 `hero*`/`hero_mesh*`/`hero_ik*`/`hero_fx*`/`hero_path*` 未改动；默认 dark 白 + Normal 输出/顶点逐字节不变（P1 render probe 186 保持）。
- **仍 `P2_NOT_SUPPORTED`**：`linkedmesh`/`clipping` 附件；`animations.<anim>.constraints` 时间轴；`skin:true`；`skin` 标记骨；`dark` 的 `alpha2`/`rgb3` 通道（未知字段 `UNKNOWN_FIELD`，不是 P2_NOT_SUPPORTED）；多轨混合文档不在此节。（`physics` 约束自 §17 起支持。）

---

## 17. P3a-2 扩展（v1.6，2026-12-20）：Physics 约束（自研；非 Spine 4.2 逐比特兼容）

> 加性增补：解冻 `constraints[]` 的 `type:"physics"`（单骨通道弹簧）。**不含**：`animations.<anim>.constraints` 约束时间轴、`physics` 渲染插值 opt-in、`linkedmesh`/`clipping`（后续）。JSON 版本仍 `format="stone-skeleton"`、`version=1`。

### 17.1 字段与默认值

| 字段 | 类型 | 默认 | 约束 |
|---|---|---|---|
| `type` | string | 必填 | `"physics"` |
| `name` | string | 必填 | 全局唯一（沿用 §13 约束名规则） |
| `order` | int | 0 | [-1000000,1000000]；与 IK/Transform/Path 同按 `(order, 文件序)` 稳定排序 |
| `skin` | bool | false | true → `P2_NOT_SUPPORTED` |
| `bone` | string | 必填 | 目标骨名；必须存在 → `REF_NOT_FOUND@...bone` |
| `x` `y` `rotate` `scaleX` `shearX` | bool | false | 通道开关；至少一个 true，否则 `VALUE_OUT_OF_RANGE@constraints[i]` |
| `strength` | number | 100 | [0,1e6] 弹簧刚度 k |
| `damping` | number | 10 | [0,1e6] 阻尼 c |
| `inertia` | number | 0 | [0,1000] 惯性倍率 |
| `mass` | number | 1 | [1e-4,1e4] 惯性除数 |
| `mix` | number | 1 | [0,1] 偏移并入局部的比例 |
| `limit` | number | 1e6 | [0,1e6] 各通道偏移绝对值上限 |
| `gravity` | number[2] | [0,0] | 世界 space 外部目标向量；每分量 [-1e5,1e5] |
| `wind` | number[2] | [0,0] | 世界 space 外部目标向量；与 gravity 相加 |

- 未知字段 → `UNKNOWN_FIELD`；类型/数组长度错误 → `TYPE_MISMATCH`；数值越界 → `VALUE_OUT_OF_RANGE`（含 `gravity[j]`/`wind[j]`）；非有限数沿用 `NON_FINITE_NUMBER`。
- 同一骨允许被多个 physics 约束引用（按排序逐个捕获/应用；不建议，文档不保证物理耦合合理）。

### 17.2 运行时与固定子步

- `PhysicsConstraintData : ConstraintData`（`ConstraintType.Physics=3`）；`PhysicsConstraintInstance : ConstraintInstance`（`Data`/`Bone`；`GetOffset(PhysicsChannel)`/`GetVelocity(PhysicsChannel)`；`ResetState()`）。`PhysicsChannel { X=0,Y=1,Rotate=2,ScaleX=3,ShearX=4 }`。
- `PhysicsSolver`：`SubstepsPerSecond=120`、`FixedStep=1/120s`、`MaxStepsPerAdvance=8`；`RotateDriveScale=0.01`、`ShearDriveScale=0.01`、`ScaleDriveScale=0.0001`；`PrepareInertia`、`Step`、`SolvePose`。
- `Skeleton.AdvancePhysics(double dt)`：dt≤0/NaN/∞ no-op；否则先用当前局部姿态刷新 World（供父骨惯性采样），逐 Physics 约束更新惯性目标，再把 dt 加入累加器，循环至多 8 步：每步对所有 Physics 约束积分并 `u/ω` 更新、扣 h。仍有 ≥h 余量则丢弃并累加到 `PhysicsDroppedStepCount`、余量取模；`PhysicsStepCount` 累计步数、`PhysicsAccumulator` 余量。**不写骨骼、不递增 PoseVersion**。
- 调用顺序：`state.Apply(skeleton)`（内部 `SetToSetupPose`）→ `Skeleton.AdvancePhysics(dt)` → `Skeleton.UpdateWorldTransform()`。`SkeletonRenderer.Advance` 已按此接线（dt 已乘组件 TimeScale）；`Play/CrossFade/ClearTrack/Seek` 会 `ResetPhysicsState()`。
- `Skeleton.ResetPhysicsState()`：清零全部 Physics 的 u/ω/惯性采样、累加器、步数/丢弃计数；**base 捕获保留**（下次 Update = base+0）。`SetToSetupPose()` 只重新捕获 base（`PhysicsSolver.ResetCapture`），**不清 u/ω**（state.Apply 每帧会调它；物理积分必须跨帧保留）。
- `SolvePose` 在约束列表中按排序执行：每个姿态代次首次遇到该约束时捕获 base（x,y,rotation,scaleX,scaleY,shearX,shearY），写回 `base + u×clamp(mix)`（只写启用通道）；重复 `UpdateWorldTransform` 幂等；`SetToSetupPose` 后重捕获。

### 17.3 积分公式（每固定步 h=1/120）

```text
worldForce = gravity + wind                         // 世界 space 外部目标
localForce = parent==null ? worldForce : parent.World^-1 · worldForce（线性逆）
inertiaTarget = -parentLocalAcceleration × (inertia / max(mass,1e-4))   // 每 Advance 调用采样一次父骨世界位移加速度
driveX = localForce.x + inertiaTarget.x ;  driveY = localForce.y + inertiaTarget.y
channel target: x→driveX ; y→driveY ; rotate→driveX×0.01 ; shearX→driveX×0.01 ; scaleX→driveX×0.0001
for each enabled channel: a=(target−u)×strength − ω×damping ; ω+=a×h ; u+=ω×h
if u>limit {u=limit; if ω>0 ω=0} ; if u<−limit {u=−limit; if ω<0 ω=0}
```

- 初始 u=0、ω=0；`mix` 只影响写回（不影响积分）。`gravity/wind` 是『外部目标偏移』（非加速度积分量），单位约定：x/y 为 px、rotate/shearX 为弧度、scaleX 为倍率增量；世界向量投影到父局部后按上面的通道比例换算。
- 惯性：`PrepareInertia` 在 `AdvancePhysics` 开始时对父骨当前 World 平移采样，`vel=(pos−prevPos)/dt`（dt=本次 Advance 的 deltaSeconds）、`acc=(vel−prevVel)/dt`、再经父骨世界线性逆投影到局部；首帧仅建立样本、目标 0。父骨静止时 0；父骨运动时**按帧率采样**，因此跨帧率严格确定性只保证 gravity/wind（静止父骨）场景（见 §17.5）。
- 退化：非有限值归零；不可逆父世界 → 按世界向量；limit 对外部目标远大于上限时 u 钳制、外推速度清零。

### 17.4 夹具 `hero_physics`（自编，task-38 后补）

`tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/hero_physics.skel`（2 约束；无动画；复用 `hero.atlas` 的 `body`）：
- bones：root；swing(parent root,x=50,y=20,length=40)；arm(parent root,x=10,y=60,length=20)。
- constraints：`sway`(order0,bone swing,x/y/rotate=true,strength100,damping10,gravity[40,0],limit60)；`arm_sway`(order10,bone arm,rotate=true,strength50,damping8,wind[20,0],mix0.5,limit0.5)。
- 1.0s（120 步）结果（30/60/144Hz 一致，无丢弃）：sway u=(40.10361,0,0.40104)，swing local=(90.10361,20,0.40104)；arm uRotate=0.19789，arm.Rotation=0.09895。
- 1 步（1/120s）：sway ux=0.277778、swing.X=50.277779、uRotate=0.002778。单次 `AdvancePhysics(1.0)` → 8 步 + 丢弃 112 步。
- limit 参考：x only, gravity[1000,0], limit20 → 2s 后 u=20、b.X=30、ω=0；`ResetPhysicsState` 后 u=0、b.X=10。mix=.25, gravity[100], limit1000, 1s → u=100.25903、b.X=35.06476。

### 17.5 兼容性/限制

- 旧 `hero*/hero_mesh*/hero_ik*/hero_fx*/hero_path*/hero_top*` 不变；无 physics 约束时 `AdvancePhysics` no-op、旧行为完全一致。
- 新增错误路径：`SKEL02E`/`SKEL18F` 以前用 `type:"physics"` 测未知类型，P3a-2 起改为 `type:"slider"`；`SKEL18G` 的 physics 缺 `bone` 现在报 `MISSING_FIELD@constraints[0]`。
- **未做**：约束 mix 时间轴（`animations.<anim>.constraints`）、物理渲染插值（`Skeleton.PhysicsInterpolation`/alpha 未提供；opt-in 留后续）、Physics 物理耦合（多约束同骨/父骨由物理驱动）；惯性跨帧率不承诺严格一致。以上不改变本格式冻结字段；后续加性扩展。
- `physics` 约束现为自研模型：与 Spine 4.2 字段/公式不逐比特一致；不可据此要求官方运行时可读。

---

## 18. P3a-2b 扩展（v1.7，2026-12-20）：约束 mix 时间轴（`animations.<a>.constraints`）

> 加性增补：解冻 `animations.<anim>.constraints`（此前为 `P2_NOT_SUPPORTED`）。仅支持各约束的 **mix 类通道**；IK softness/bend、Physics strength/damping 等非 mix 参数不在此时间轴内。

### 18.1 格式

`animations.<a>.constraints` 是对象：键=约束名（必须已存在，否则 `REF_NOT_FOUND@animations.<a>.constraints.<name>`）。每约束值为对象，键=通道名：

| 约束 type | 允许通道（→ `ConstraintMixChannel`） |
|---|---|
| `ik` | `mix` → Mix；`softness`→Softness（[0,∞)）、`bendPositive`/`compress`/`stretch`/`uniform`→对应 bool 属性（2026-12-21） |
| `transform` | 旧四：`rotateMix`→RotateMix、`translateMix`→TranslateMix、`scaleMix`→ScaleMix、`shearMix`→ShearMix；官方六：`mixRotate`→RotateMix、`mixX`→MixX、`mixY`→MixY、`mixScaleX`→MixScaleX、`mixScaleY`→MixScaleY、`mixShearY`→ShearMix |
| `path` | `rotateMix`/`mixRotate`→RotateMix、`translateMix`/`mixX`→TranslateMix；`position`→Position、`spacing`→Spacing（2026-12-21） |
| `physics` | `mix` → Mix |

- 每通道是关键帧数组 `[{time,value,curve?}]`：IK/Physics `mix` 为 [0,1]；Transform/Path mix 通道支持 [-1,1]（负=反向混合）；time 严格递增、[0,86400]；curve 同骨通道（linear/stepped/Bezier；末帧不得带 curve）。
- 错误：未知约束→`REF_NOT_FOUND@...constraints.<name>`；该 type 不支持通道→`UNKNOWN_FIELD@...<name>.<channel>`；非对象→`TYPE_MISMATCH@...constraints`/`...<name>`；非数组→`TYPE_MISMATCH@...<channel>`；缺 value/非数字→`MISSING_FIELD`/`TYPE_MISMATCH`；越界 [0,1]→`VALUE_OUT_OF_RANGE@...<channel>[i].value`；time/curve 沿用既有码。
- `AnimationData.ConstraintTimelineCount` 计 `ConstraintMixTimeline` 条数；关键帧数/时长纳入；`constraints` 为动画允许键。


**属性时间轴（2026-12-21）**：`ConstraintPropertyTimeline` 使用 `ConstraintPropertyChannel { Softness=0, BendPositive=1, Compress=2, Stretch=3, Uniform=4, Position=5, Spacing=6 }`；数值通道（softness/position/spacing）linear/stepped/Bezier 插值，bool 通道按 key 阶梯生效（不受 curve 影响）。`ConstraintInstance.GetEffectiveProperty(channel)` = override 或 Data 默认；`SetPropertyOverride` 写 per-frame 覆盖；`SetToSetupPose` 清空。IK solver 的 softness/bendPositive/compress/stretch/uniform 与 PathSolver 的 position/spacing 均读有效值。

### 18.2 运行时语义

- `ConstraintMixTimeline { ConstraintName, ConstraintIndex(DataIndex), Channel, Times, Values, Evaluate(time), Apply, ApplyBlended }`；`ConstraintMixChannel { Mix=0, RotateMix=1, TranslateMix=2, ScaleMix=3, ShearMix=4, MixX=5, MixY=6, MixScaleX=7, MixScaleY=8 }`。
- `ConstraintInstance`：`GetEffectiveMix(channel)` = 时间轴 override（若存在）否则 **Data 声明的 mix**（`ConstraintMixTimeline.DataMix`：IK/Physics 取 `mix`；Transform 六 mix；Path 取两 mix）；旧通道覆盖会向新独立通道回退（TranslateMix→MixX/MixY、ScaleMix→MixScaleX/MixScaleY）；`GetMixOverride(channel)` 返回 null/float；`SetMixOverride` 钳制 [-1,1]。`SetToSetupPose` 清空所有覆盖；状态机 Apply 在 SetToSetupPose 后写覆盖；四个 Solver 全部改读有效 mix。
- 单条目 `ApplyBlended`：T=Evaluate(time)，S=DataMix，P0=当前 override 或 DataMix；Replace/Setup/Add/First 与其它标量同公式（Add=P0+α(T−S)），clamp [0,1] 写 override。
- 多轨链：按 `(ConstraintIndex×5+channel)` 做与颜色/骨通道同式的 anchor 加权：Replace/Setup=`anchor+Σa_i·Δ(anchor→T_i)+(1−Σa)·Δ(anchor→ref)`；Add=`P0+Σa_i(T_i−S)`；First=`anchor`；P0 为低轨覆盖或 DataMix，S=DataMix。A(mix0)→B(mix1) 交叉淡化半程 → effective mix .5。

### 18.3 测试/兼容

- SKEL47：IK mix 0→1→0（aim.Rotation 20/10/0/10/20°）；Transform 四 mix 时间轴（rotateMix .5→15°、translateMix .5→hand.X 30）；Path translate .25/rotate .5 → b1=(3.53915,4.81738)/21.07835°；Physics mix .5/.25 → swing.X=50.138889、Rot=.001389、arm=.0001736；A→B 交叉淡化半程 effective mix .5、aim 10°；错误码。
- 旧 `SKEL18AA` 迁移为引用不存在约束 → `REF_NOT_FOUND@animations.a.constraints.ghost`。
- 仍未支持：非 mix 属性时间轴（ik.softness、physics.strength 等）、约束启用切换、约束 `skin` 标记时间轴等。

---

## 19. P3a-2b 扩展（v1.8，2026-12-20）：LinkedMesh（克隆式；自研最小实现）

> 加性增补：附件 `type:"linkedmesh"` 解冻。语义：**加载期把 default 皮肤中父 mesh 的几何/权重/UV/三角形克隆到本附件**，保留自己的 key/path/颜色/尺寸；不跟随父的变形（独立 deform key）。与 Spine LinkedMesh 的动态父引用/变形继承不逐比特一致。

### 19.1 字段

| 字段 | 类型 | 默认 | 说明 |
|---|---|---|---|
| `type` | string | 必填 | `"linkedmesh"` |
| `parentAttachment` | string | 必填 | 父附件 key（在 default 皮肤中查找） |
| `parentSlot` | string | 当前附件所在 slot | 父附件所在 slot；必须存在 → `REF_NOT_FOUND@...parentSlot` |
| `path` | string | 本附件 key | 自己的图集区域（决定页与 RequiredAtlasRegions）；缺省/空→key |
| `color` | string | 继承父 `color` | rrggbbaa |
| `width` / `height` | number | 继承父值 | [0,1e7] |

- **继承**：父的顶点（含 weighted influences/权重）、`uvs`、`triangles`、`hull`、`weighted`；共享只读数组。**不得**出现 `vertices/uvs/triangles/hull/weighted` 字段（→ UNKNOWN_FIELD）。
- 父解析在**全部皮肤解析完成后**进行（允许 default 在 skins 后部、alt 先引用 default）；支持链式 linkedmesh；循环/过深 → `VALUE_OUT_OF_RANGE@...parentAttachment`；父不存在 → `REF_NOT_FOUND@...parentAttachment`；父不是 mesh/linkedmesh → `TYPE_MISMATCH@...parentAttachment`。
- 克隆后 `RequiredAtlasRegions` 用各自 `path`（自己的路径必须进图集）；UV 仍是父的页归一化值，`path` 选自己的页/区域——若跨页请保证两页布局归一化一致。
- 运行时：`SkinData.TryGetAttachmentData` 返回克隆后的 `MeshAttachmentData`；`MeshAttachment`/渲染/deform/collision 自动可用；deform 时间轴以 linked 的 key 独立（不自动跟随父 key 的 deform）。
- 旧 `SKEL02F` 改测 `clipping`（仍不支持）；`linkedmesh` 自 §19 起支持。

### 19.2 测试（SKEL48）

- 48A 解析/克隆：alias(父 base→cloak_alt, color ff8040ff, 32×32)、alias2(链式父 alias→badge, 继承色)、far(跨 slot 父 m/base→badge)、alt.altlink(alt 先于 default→cloak_alt/白)；几何/UV/tri 继承、RequiredAtlasRegions 含 cloak_alt/cloak/badge。
- 48B 运行时：SetAttachment(alias/alias2/alt.altlink) 得 MeshAttachment，世界顶点=父；path/color 各自生效。
- 48C 渲染：m(alias→cloak_alt page1) + s2(far→badge page0) → 2 mesh items / 6v / 6i / 2tri / 2 段。
- 48D–I 错误码：缺 parentAttachment、父不存在、父非 mesh、parentSlot 不存在、循环、未知字段。


---

## 20. P3a-2b 扩展（v1.9，2026-12-20，task-44）：Clipping 附件（单级模板裁剪）

> 本节是 §3 / §4.4 / §4.6 / §8 / §9.2 的**加性**增补：解冻附件 `type:"clipping"`，并定义渲染侧**单级** stencil 裁剪（纯自研，不是 Spine 逐比特兼容实现）。P1/P2-A/P2-B/P2-C/P3a-1 文件与语义保持有效。
> **明确不做**：嵌套/重叠 clip（见 20.2 忽略语义）、inverse、逐顶点 clip、mask 纹理/羽化、`mask`/`inverse` 字段（未知键 → `UNKNOWN_FIELD`）；多边形必须为简单多边形（自交/退化结果未定义）。

### 20.1 `type:"clipping"` 附件

允许键（严格，其他 → `UNKNOWN_FIELD`）：

| 字段 | 类型 | 必填 | 默认 | 规则 |
|---|---|---|---|---|
| `type` | string | 是 | — | 必须 `"clipping"`；`clipping` 自 P3a-2b 起合法（旧 `SKEL02F` 负例需改用其它仍在 `P2_NOT_SUPPORTED` 的类型/未知 type）。 |
| `path` | string | 否 | 附件 key | 名称规则同其它附件；仅存储，**不进 `RequiredAtlasRegions`、不查图集**。 |
| `endSlot` | string | 否 | 无（裁到 draw order 末尾） | 必须是 `slots` 中存在的 slot 名；不存在 → `REF_NOT_FOUND@...endSlot`；非 string → `TYPE_MISMATCH`。endSlot 排除，见 20.2。 |
| `vertices` | array | 是 | — | 3..65535 个 `{x,y}` 对象（骨局部简单多边形；顺序=多边形边序）；<3 → `VALUE_OUT_OF_RANGE`；>65535 → `LIMIT_EXCEEDED`；非数组/非对象/缺 x|y/未知键 → `TYPE_MISMATCH`/`MISSING_FIELD`/`UNKNOWN_FIELD`；x,y ∈ [−1e7,1e7] → 否则 `VALUE_OUT_OF_RANGE`。 |
| `color` | string | 否 | `ffffffff` | 8 位 rrggbbaa；仅存储，不参与裁剪/渲染。 |

- 类型：`ClippingAttachmentData : AttachmentData { string? EndSlot; IReadOnlyList<Vector2> Vertices; int VertexCount; }`；
  `ClippingAttachment : Attachment { Data, EndSlot, Vertices, VertexCount, WorldVertices(Slot) → Vector2[]（skeleton 空间）, ComputeWorldVertices(Slot, Span<Vector2>) }`。
- `Slot.Clipping`（`ClippingAttachment?`）；`Slot.CurrentAttachment` 返回它；`Slot.Attachment` / `Slot.Mesh` 为 null；**不生成 draw item**，不参与 `RequiredAtlasRegions`。
- `Skeleton.ComputeWorldVertices(slotIndex, span)` 对 clipping 返回 true（span 需 ≥ VertexCount）；写入 skeleton 空间多边形世界顶点（`slot.Bone.World.TransformPoint`）。
- 附件可被 setup / skin / 动画 `slots.<slot>.attachment` 切换；未被任何 slot 当前使用的 clipping 不参与裁剪。

### 20.2 Clip 范围语义（按当前 `Skeleton.DrawOrder`；clip 只作用于其所属骨架）

1. 遍历当前 draw order；遇到 `CurrentAttachment is ClippingAttachment` 的 slot：该 slot 自身无 item；**从它的下一个 draw-order slot 起** 应用 clip，直到某个 slot 名 == `endSlot` **之前**为止（**endSlot 排除**：endSlot 自身内容不裁剪、按正常方式绘制后 clip 结束）；`endSlot` 省略 → 裁到本骨架 draw order 末尾。
2. `endSlot` 在当前 draw order 中位于 clipping slot 之前/相同（找不到于其后）→ 该 clip 范围**无效**：不裁剪、不生成 mask，`SkeletalAssemblyInput.InvalidClipRanges`/`SkeletalFrameBuffer.InvalidClipRanges` 计 1（renderer 一次性告警 `clip-range`）。
3. `endSlot` 紧随 clipping slot → 有效但**空范围**（无 slot 在其中）：不裁剪、不生成 mask、不计 Invalid。
4. 顺序 clip：前一个 clip 在 endSlot 处结束后，后面再出现 clipping 可再开一个 clip（各自独立 mask）；裁剪段不跨 clip 合并。
5. **嵌套**：活动 clip 未结束时又遇到 clipping → **忽略**新 clipping（不开启、不建 mask、不绘制；原 clip 继续到其 endSlot/末尾），`NestedClipsIgnored` 计 1（renderer 一次性告警 `clip-nested`）。不报错。
6. `inverse` 无字段 → 未知键 `UNKNOWN_FIELD`。

### 20.3 Mask 几何与三角化

- 顶点：clipping 顶点为 **clipping slot 的骨局部** → `slot.Bone.World.TransformPoint(x,y)` = skeleton 空间 → 世界再乘渲染 root：`v_world = v_skeleton * Flip * NodeWorld`（与 mesh/region 同一 root）。builder 产 skeleton 空间；assembler 乘 root 后写入 frame。
- 三角化（`SkeletalClipMath.TriangulatePolygon`，纯 CPU 可无头断言）：
  - **凸**多边形（`IsConvex`，允许共线）：固定顶点 0 的三角扇 `(0,i,i+1) i=1..n−2`（quad → `[0,1,2, 0,2,3]`）；
  - **凹简单多边形**：ear clipping（按有符号面积归一为 CCW 后找耳，输出原顶点下标）；无法完成（退化/自交/共线）→ 回退顶点 0 扇；
  - n=3 → `[0,1,2]`。
- 生成的 mask 顶点（世界）与 0 基三角形在 `SkeletalFrameBuffer.ClipMaskArray[i]`（别名 `ClipMasks`）；`Input.ClipMasks[i]` 是 skeleton 空间的同一几何（便于无头断言，不含 root）。

### 20.4 CPU 计划数据（无头入口）

- `SkeletalDrawItem.ClipIndex`（默认 -1）：所属 clip mask 下标；`SkeletalAssemblyInput.ClipMasks`（`SkeletalClipMaskItem{ WorldVertices, Triangles, VertexCount, TriangleCount, SlotName, EndSlot }`）+ `ClipMaskCount` + `NestedClipsIgnored` + `InvalidClipRanges`；builder 仍用 `Skeleton.DrawOrder`，clipping slot 与 point/bbox/path 一样不产 item。
- **段键新增 ClipIndex**：`PageTexture 引用 × PageIndex × Blend × Sampler × ClipIndex`，仅相邻全同键合并；跨 clip 边界必断段（即使页/混合/采样相同）→ 每段要么整段被剪要么整段不剪。段内局部索引仍相对本段 `VertexStart` 从 0 起。
- `SkeletalSegment.ClipIndex`（-1=未裁剪；≥0 = frame `ClipMaskArray` 下标，跨骨架全局唯一：assembler 用 `clipBase` 偏移，不同骨架同号 clip 不合并）。
- `SkeletalFrameBuffer`：`ClipCount`、`ClipMaskArray/ClipMasks`（`SkeletalClipMask{ WorldVertices(世界), Triangles, VertexCount, TriangleCount, SlotName, EndSlot, FirstSegment, SegmentCount }`）、`NestedClipsIgnored`、`InvalidClipRanges`。
- 空 clip（无段引用）`FirstSegment=-1, SegmentCount=0`（builder 的有效空范围不建 mask；若有槽但无可绘制项，mask 仍会在 ClipMasks 中但无段引用）。
- 旧输入（`ClipMasks` 空 / 无 ClipIndex）→ 全部未裁剪、输出与 P3a-1 逐字节一致。

### 20.5 Stencil 渲染（SkeletalMeshRenderer，单级）

- 复用 `Rendering/Compositing`：`StencilMode.Write/Test/Erase` + `StencilStates.For` + `StencilScope`。`DepthBufferEnable=false`；reference=1；Write: Always/Replace（StencilMask=0xFF, WriteMask=0xFF）；Test: Equal/Keep（WriteMask=0）；Erase: Always/Zero（WriteMask=0xFF）。
- 每个 clip 的段（按段序连续）执行：`StencilScope(Write)` 画 mask → 该 clip 所有段在 `StencilScope(Test)` 内绘制（各段自己的 BlendState/采样器照旧）→ `StencilScope(Erase)` 用同一 mask 清 0。多个 clip 顺序重复；无 clip 段用 `SpriteRenderConfiguration.EffectiveDepthStencilState` 正常绘制（不碰 stencil）。
- **mask 绘制**：复用同一 `skeletal.fx` + 同一 View/Projection；mask 顶点用 `SkeletalVertex{ Position=世界, Color=white, TexCoord=(0,0), DarkColor=white }`，`BlendState` 为 `MaskWriteBlendState`（`ColorWriteChannels=None`，只写 stencil 不写颜色/alpha），绑定该 clip 首个段的页纹理（采样结果被颜色写掩码丢弃），`BlendParams.x=0`；`DrawUserIndexedPrimitives` 画 mask 三角形。未新增 shader/mgfxo 资源。
- **整批状态**：blit 上游在任何 stencil scope 之外；`SubmitSegments` 的 `try/finally` 还原 Blend/Depth/Raster/Sampler/Texture；mask 结束必 Erase（不残留 stencil；RT 清屏由 RenderManager 按模板格式清）。
- **fallback**：`RenderingSettings.Current.StencilEnabled == false` 或当前 RT 的 `DepthStencilFormat != Depth24Stencil8` → **不启用裁剪**：所有段按原顺序未裁剪绘制（不画 mask/不设 Test/Erase）；`SkeletalMeshRenderer.ClipFallback=true`、`ClipFallbackSegments=被剪段数`，一次性 `WarnOnce("clip-stencil-off", ...)` 标红（计入诊断，**不计 error**）。纯函数：`SkeletalMeshRenderer.ShouldUseClipStencil(bool stencilSettingEnabled, DepthFormat targetFormat)`。
- 诊断统计（renderer，每帧 Reset）：`ClipMaskCount`、`ClippedSegments`、`ClipMaskDraws`（实际 mask draw：Write+Erase）、`ClipFallback`、`ClipFallbackSegments`、`NestedClipsIgnored`、`InvalidClipRanges`；`Segments`/`DrawCalls` 含 clip 拆分后的段；`ClipFallback` 下段数仍可为拆分后段数（未裁剪顺序绘制）。
- **未做**：GPU 像素级对拍（人工）；nested/inverse；clip 跨骨架/跨 renderer（每骨架独立）；mask 抗锯齿/纹理。

### 20.6 夹具 `hero_clip.skel`（task-44）

- `tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/hero_clip.skel`（3223 B，sha256 `0aebaa368a6c81fe784dad5f3117abb870732b4a0b8c39a1d70f30692ba5bf14`，`Characters/hero_clip`）；复用 hero_mesh 两页 atlas（不动旧夹具）。README 的 P3a-2b 节给全部期望。
- 结构：bones 2（root；arm(parent root, x10,y5,rot15)）；slots 7（setup/draw 序）`pre, clipA, in1, in2, stop, clipB, tail`；attachments 7 = 5 region（badge/tag 复用）+ 2 clipping；RequiredAtlasRegions=`["badge","tag"]`；animations={}。
- clipA（bone arm）`endSlot:"stop"` 4 顶点凸 quad；clipB（bone root）无 endSlot 5 顶点 V-notch 凹多边形。期望（见 README）：clip 计划 2 masks；items `[pre(-1), in1(0), in2(0), stop(-1), tail(1)]`；20v/30i/10tri/4 段（clip 边界拆段）；clipA 扇 `[0,1,2,0,2,3]`，clipB ear-clip `[1,2,3,0,1,3,0,3,4]`；mask 世界顶点（skeleton）等。

### 20.7 兼容性 / 旧断言迁移

- 无 clipping 文件（旧 P1/P2/P3a-1 全部夹具）→ `ClipMaskCount=0`、所有 `ClipIndex=-1`、`Segments`/顶点/索引/颜色/混合输出与 §4.7/§16 完全一致；`SkeletalMeshRenderer` 正常路径（StencilEnabled=false 且无 clip）不触碰 stencil，不告警。
- 旧 `SKEL02F`（`type:"clipping"` → `P2_NOT_SUPPORTED`）必须迁移为其它仍不支持的附件 type 或未知 type；`clipping` 现合法。
- `Point`/`BoundingBox`/`Path`/`LinkedMesh` 行为不变；clipping 只影响 clip plan 与渲染 stencil。

---

## 21. P4 扩展（v1.10，2026-12-20）：Physics 可选渲染插值

> 加性、默认关闭；关闭时与 P3a-2 逐字节/逐值一致。用于消除固定 120Hz 物理步与渲染帧率不一致的抖动。

- `Skeleton.PhysicsInterpolationEnabled`（默认 false）与 `Skeleton.PhysicsInterpolationAlpha`（默认 1，clamp 0..1）；`Skeleton.PhysicsAccumulatorFraction = _physicsAccumulator / h`（[0,1)）。
- `AdvancePhysics(dt)`：在子步前把 `Offsets → PreviousOffsets`；每步 `Step` 前再快照一次；循环结束后 `PreviousOffsets` = 最后一步之前的状态、`Offsets` = 当前步（0 步时 previous=current；reset 清 previous=0）。`PhysicsConstraintInstance.GetPreviousOffset(channel)` 暴露。
- `PhysicsSolver.SolvePose(inst, skeleton)`：开启时 `u = PreviousOffsets[c] + (Offsets[c] − PreviousOffsets[c]) × alpha`，仍写 `base + u×mix`；关闭时 alpha=1 → 旧行为。
- `SkeletonRenderer.PhysicsInterpolation`（`[SceneProperty]` 分组 Skeleton，Order 15，默认 false）：BindData/重载时同步到 Skeleton；`Advance` 在 `AdvancePhysics` 后、`UpdateWorldTransform` 前设 `Skeleton.PhysicsInterpolationAlpha = Skeleton.PhysicsAccumulatorFraction`。手动可设 alpha 或 `PhysicsInterpolationEnabled`。
- 测试 SKEL50：SKEL50A（acc=h/2→fraction=.5 无步→0；一步 u=(.277778,.000694)，alpha 0/.5/1 → swing.X 50/50.138889/50.277778、swing.Rotation 0/.001389/.002778、arm.Rotation 0/.0001736/.0003472（mix .5）；previous=0）；SKEL50B（默认关闭 alpha=.5 仍写当前步；ResetPhysicsState 清 previous/current/累加器）。
- 限制：插值只对 Physics 通道偏移，不插值动画骨通道；alpha 由帧累加器占比给出（60Hz 常在 0，显示 last fixed step 之前状态，属标准 fixed-step 插值延迟）；不支持手动外部时钟冻结插值。

---

## 22. P4 扩展（v1.11，2026-12-20，task-47）：`.skelb` 二进制容器 v1（STSK + 长度 + CRC32 + UTF-8 JSON payload）

> 加性、可选：`.skel` JSON 格式/读取器/P1–P3 行为完全不变。**明确：v1 只是封装容器，不是紧凑二进制编码、不做压缩**——payload 即源 `.skel` 的 UTF-8 JSON 文本（去 BOM）逐字节原样；无 string-table / 扁平数组 / 更小体积优化（后续真正紧凑编码另立 v2，届时升 version）。主要收益：稳定魔数/版本/CRC 完整性校验 + 加载器按魔数分流 + 将来二进制升级的稳定入口。

### 22.1 容器布局（小端序；头 16 字节）

| 偏移 | 大小 | 字段 | 值/规则 |
|---|---|---|---|
| 0 | 4 | magic | ASCII `STSK`（0x53 0x54 0x53 0x4B） |
| 4 | 2 | version | uint16 LE；v1 = **1**（其它 → `UNSUPPORTED_VERSION`） |
| 6 | 2 | flags | uint16 LE；v1 必须 **0**（其它 → `UNSUPPORTED_FLAGS`） |
| 8 | 4 | payloadLength | uint32 LE；payload 字节数；上限 **16 MiB**（= SkeletonJsonReader.MaxBytes；更大 → `LIMIT_EXCEEDED`） |
| 12 | 4 | crc32 | uint32 LE；IEEE 802.3 CRC-32（反射多项式 0xEDB88320，初值 0xFFFFFFFF，末异或 0xFFFFFFFF）**仅对 payload 计算**；"123456789" → 0xCBF43926 |
| 16 | payloadLength | payload | UTF-8 Stone JSON 字节（**无 BOM**；与源 .skel 文本去 BOM 后逐字节相同） |

- 文件总长必须**严格等于** 16+payloadLength：不足 → `TRUNCATED`；多出 → `TRAILING_BYTES`。
- 没有额外 header/元数据段；v1 不存 assetName/atlasName（从 payload 的 skeleton.atlas / 文件名/loader 上下文得到）。
- 性能预期：v1 只省 text→DOM 前的容器校验不省 JSON 解析（读取仍走 SkeletonJsonReader → 完整语义校验/错误码/NaN/越界与 .skel 相同）；大小 = JSON+16 字节（不压缩）——**不要当作体积/加载优化宣称**。

### 22.2 API（`StoneEngine.Skeletal.SkeletalBinaryCodec`，public static）

- 常量：`MagicText="STSK"`、`HeaderSize=16`、`FormatVersion=1`、`MaxPayloadBytes=16MiB`、`OffsetMagic=0`、`OffsetVersion=4`、`OffsetFlags=6`、`OffsetPayloadLength=8`、`OffsetCrc32=12`。
- `uint ComputeCrc32(ReadOnlySpan<byte>)` / `ComputeCrc32(byte[])`。
- `bool IsBinary(byte[]?)` / `IsBinary(ReadOnlySpan<byte>)`：前 4 字节 == STSK（null/不足→false）。
- `byte[] Write(SkeletonData data)`：payload = `SkeletonData.SourceUtf8`（Reader 解析时记录的源 JSON 字节，去 BOM）。**同一 data 两次 Write 逐字节一致；Read(Write(data)) 后再 Write 也一致**。data 若非由 `SkeletonJsonReader` 解析得到（无源 JSON）→ `InvalidOperationException`（v1 **没有** 对象→JSON 序列化器）。
- `SkeletonData Read(byte[] bytes, string? file = null, string? assetName = null)`：按 22.1 校验 → payload 交给 `SkeletonJsonReader.Parse(payload, file, assetName)`（语义校验/错误码/路径同 .skel）。
- `bool TryRead(byte[] bytes, out SkeletonData? data, out string? error, string? file = null, string? assetName = null)`：仅捕获 `SkeletonLoadException`；成功 data!=null/error=null；失败 data=null/error=异常消息（含错误码）。
- `SkeletonData ReadFile(string path, string? assetName = null)`（assetName 缺省=文件名去扩展名）；`WriteFile(string path, SkeletonData data)`。
- 加载器选择：`SkeletonDataLoader.Construct(raw, ctx)` **先看魔数**：`IsBinary(raw)` → `SkeletalBinaryCodec.Read`（即使 URI 是 .skel）；否则若 URI 以 `.skelb` 结尾 → `BAD_MAGIC`；否则走 `SkeletonJsonReader.Parse`（旧 .skel 100% 原路径；.skelb 扩展名由 editor-save 负责登记/路由）。
- `SkeletonData.SourceUtf8` 为 internal（源 JSON 字节，去 BOM；只读语义）；`SkeletonJsonReader.Parse` 设置。

### 22.3 错误码（`SkeletonLoadException`；file = 传入 file 或 `<memory>`）

| 情况 | code @ path |
|---|---|
| <4 字节 / 头不足 16 / 声明 payloadLength 大于可用 | `TRUNCATED` @ `header` / `payload` |
| 前 4 字节非 STSK（含 .skelb 扩展名但 JSON 内容） | `BAD_MAGIC` @ `magic` |
| version ≠ 1 | `UNSUPPORTED_VERSION` @ `version` |
| flags ≠ 0 | `UNSUPPORTED_FLAGS` @ `flags` |
| payloadLength > 16 MiB | `LIMIT_EXCEEDED` @ `payloadLength` |
| 头+payload 之后有多余字节 | `TRAILING_BYTES` @ `payload` |
| CRC32 不匹配（payload 或头 crc 字段被篡改） | `CRC_MISMATCH` @ `crc` |
| payload 不是合法 JSON / 语义错误 | 沿用 `SkeletonJsonReader`（`INVALID_JSON`、`MISSING_FIELD`、`VALUE_OUT_OF_RANGE` 等；file/path 同 .skel） |

- 校验顺序：null→ArgumentNullException；长度<4→TRUNCATED；魔数→BAD_MAGIC；头<16→TRUNCATED；version→flags→payloadLength 上限→长度截断→尾随→CRC→Reader。
- 不新增 §8 之外的错误码（`UNSUPPORTED_FLAGS`/`TRAILING_BYTES`/`CRC_MISMATCH` 为容器专属；旧 .skel 路径不会产生它们）。

### 22.4 测试（`tools/StoneEngine.ConsoleVerify/SkeletalBinaryTests.cs` → `SkeletalBinaryVerification`；Program 独立块 `SKELBIN_ALL_PASS` / `SKELBIN_FAILED=n`）

- **SKELBIN01**：容器布局/魔数/小端头/payload==原样 UTF-8 JSON（非紧凑/不压缩）/CRC 向量/两次 Write 与 Read 后再 Write 逐字节稳定。
- **SKELBIN02**：全部现有 `.skel` 夹具（hero、hero_mesh、hero_ik、hero_fx、hero_path、hero_clip、hero_physics、hero_top、P4 bench_* 等，运行时枚举）roundtrip：payload 一致、公共 API 结构指纹（骨全部字段/slot+dark/皮肤+全部附件类型字段/约束/排序/事件/动画名称+时长+关键帧+各 TimelineCount/RequiredAtlasRegions）一致、写稳定；同内容 .skel 与 .skelb 解析一致。
- **SKELBIN03**：坏魔数 BAD_MAGIC、版本≠1 UNSUPPORTED_VERSION、flags≠0 UNSUPPORTED_FLAGS、CRC 篡改 CRC_MISMATCH（payload/头字段）、头不足/短于4/payload 截断 TRUNCATED、尾部多余 TRAILING_BYTES、payloadLength>上限 LIMIT_EXCEEDED、声明长度超可用 TRUNCATED、非法 JSON payload→INVALID_JSON；IsBinary/TryRead/空输入。
- **SKELBIN04**：WriteFile/ReadFile（缺省 assetName=去扩展名）、SkeletonDataLoader 按魔数分流（.skelb→binary、.skel 名字+STSK→binary、普通 .skel→JSON、.skelb 名+JSON 内容→BAD_MAGIC）。
- 旧 SKEL00–50 全 PASS（`.skel` 路径未改；Program 另起块不并入 SKEL 计数）。

### 22.5 限制 / 未做

- **v1 不做真正紧凑二进制编码**（无字符串表/扁平数组/变长整数/压缩）：payload 为原样 UTF-8 JSON；大小仅比 .skel 多 16 字节；加载仍需 JSON 解析。真正紧凑编码为后续 v2（届时 version=2，读端保留 v1）。
- 不存 assetName/atlasName/文件名；`Write` 必须由 Reader 解析所得（无对象→JSON 序列化）；payload 上限=16 MiB（与 .skel 相同）；尾随字节拒绝；仅小端 v1；`SkeletonData.SourceUtf8` 占一份源 JSON 内存（不可变共享）。
- 编辑器侧扩展名/资产路由（`.skelb`）由 editor-save/P4 任务负责，不在本节范围。

