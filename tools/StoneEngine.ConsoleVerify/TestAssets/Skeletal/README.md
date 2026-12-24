# Skeletal v1 最小测试夹具（纯自编）

> 对应任务：task-12（P1-0）。数据格式以 [docs/CodeWiki/25-skeletal-format-v1.md](../../../../docs/CodeWiki/25-skeletal-format-v1.md) 为准。
> 本目录所有文件均为团队原创：**没有任何 Spine 导出、商业素材、第三方运行时或第三方素材**；PNG 由 `make_hero_tex.py` 程序化生成。

## 文件清单

| 文件 | 角色 | 资产名（Content 相对去扩展名） | 字节 | SHA-256 |
|---|---|---|---|---|
| `hero.skel` | `.skel` JSON v1 夹具 | `Characters/hero` → SkeletonData | 1636 | `1965ddad13f26fa467187eaeeffa2147d494d1bc28d31d370f26d8576154d398` |
| `hero.atlas.skatlas` | `.skatlas` v1 图集 | `Characters/hero.atlas` → SkeletonAtlas | 256 | `84b344a7ba5fa2a7df7919c87cdab950fb4164082e96d40db7a2f6763f3d0da6` |
| `hero_tex.png` | 页纹理（32×32 RGBA） | `Characters/hero_tex` → Texture2D | 124 | `6f00b3c2e1fe0f8bfc0deaf29086315887c04c13306090134fbf5c049865e9fc` |
| `make_hero_tex.py` | `hero_tex.png` 的确定性生成器（仅 Pillow，可选重跑） | — | 1162 | `019e71f11461dcaf6f906117f553db21b9446f0f2c7d623ff32058c2aaea5b52` |
| `README.md` | 本清单与预期值 | — | — | — |

命名约定（全工程不重名）：`hero.skel` → `Characters/hero`；`hero.atlas.skatlas` → `Characters/hero.atlas`（`hero.skel` 的 `skeleton.atlas` 字段填这个）；`hero_tex.png` → `Characters/hero_tex`（`hero.atlas.skatlas` 第一行填这个）。三者在 `ResourceManager` 的 name 单键下互不相同，也互不等于其他资产。

## 夹具内容（期望值，供 SKEL 断言）

- **2 bones**：`root`（无 parent，原点 (0,0)）；`arm`（parent=`root`，x=16，y=16，rotation=0，length=24）。所有省略的 setup 字段取默认：scaleX=scaleY=1、shearX=shearY=0、inherit=normal。
- **2 slots**（draw order = 数组序）：`body`（bone=`root`，attachment=`body`，blend=`normal`）；`tip`（bone=`arm`，attachment=`tip`，blend=`normal`）。
- **1 skin**（`default`）+ **2 region attachments**：`body` → atlas 区域 `body`（32×16）；`tip` → atlas 区域 `tip`（16×16）。
- **1 event**：`OnFootstep`，`int=1, float=0, string=""`（恰有一个非默认字段 → 对应 `int` 单参回调 / `AnimationEvent.ArgumentKind=Int`）。事件键 = 目标回调方法名（见 schema §5.5）。
- **2 animations**：
  - `run`（duration **0.4 s**）：`bones.arm.rotate` 3 个关键帧 `0:-30° (Bezier [0.25,0.1,0.25,1]) → 0.2:+30° (stepped) → 0.4:-30°`；`slots.body.attachment` 1 帧 `{0, "body"}`；`events` 1 帧 `{0.1, "OnFootstep"}`。
  - `idle`（duration **1.0 s**）：`bones.root.rotate` 3 个关键帧 `0:0° → 0.5:4° → 1.0:0°`（线性）。
- 计数断言建议：bones=2、slots=2、skins=1、region attachments=2、events=1、animations=2、run 关键帧总数=5、idle=3、run.events=1。

## 几何与采样预期（Y 向下、行向量、角度为度）

- region 的 `x,y` 是**四边形中心**相对所属骨原点的偏移（见 schema §5.4）。setup 姿态世界坐标：
  - `body`：中心 (16,8)，32×16 → 世界矩形 x∈[0,32]，y∈[0,16]（红，上）。
  - `tip`：中心 (16−8,16+8) = (8,24)，16×16 → 世界矩形 x∈[0,16]，y∈[16,32]（绿，左下）。
  - 合起来即 32×32 的「上红 32×16 / 左下绿 16×16 / 右下透明」——即 PNG 的原始布局；setup 下与 `hero_tex.png` 的像素方位一一对应。
- `run`：`arm` 绕骨原点 (16,16) 在 −30° ↔ +30° 间摆动（周期 0.4 s）；`tip` 中心随之为：
  - t=0（−30°）：**(13.071797, 26.928203)**；t=0.2（+30°）：**(5.071797, 18.928203)**；t=0.4 回到 t=0。
- `run` 的 Bezier 段在 t=0.1（归一化 u=0.5）：由 x(s)=0.5 解得 s≈0.699572439，progress=y(s)≈0.802403388 → rotate ≈ **+18.144203°**（= −30 + 60×0.802403388）。
- `idle` 在 t=0.5：`root.rotation = +4°`。
- 动画采样约定：t<首帧取首值；t>末帧取末值；段内按 `curve` 求值；`stepped` 从左值保持到下一帧。

## 图集与纹理

- `hero_tex.png`：32×32 RGBA。行 0–15 全红 `(255,0,0,255)`；行 16–31 的 x 0–15 为绿 `(0,255,0,255)`；行 16–31 的 x 16–31 为透明 `(0,0,0,0)`。
- `hero.atlas.skatlas` 单页：页名 `Characters/hero_tex`，`size: 32,32`，`filter: Linear,Linear`，`repeat: none`，`pma: false`。
- 区域（UV：原点在页左上，+u 向右、+v 向下；u=x/W，v=y/H）：
  - `body`：xy(0,0) size(32,16) → u∈[0,1]，v∈[0,0.5]。
  - `tip`：xy(0,16) size(16,16) → u∈[0,0.5]，v∈[0.5,1]。
  - 均为未裁剪（orig=size，offset=0,0）、未旋转（rotate=false）、index=-1。

## 使用方式

1. 作为工程内容使用时：复制到 `<工程>/Content/Characters/hero.skel`、`hero.atlas.skatlas`、`hero_tex.png`（保持文件名）；编辑器/清单会生成三个不同 name（见上）。
2. ConsoleVerify 里：当前 `tools/StoneEngine.ConsoleVerify/StoneEngine.ConsoleVerify.csproj` 只把 `TestAssets\Video\**\*` 复制到输出（csproj:45）；**需要由 P0/验证任务补**：`<None Include="TestAssets\Skeletal\**\*" CopyToOutputDirectory="PreserveNewest" />`，之后用 `Path.Combine(AppContext.BaseDirectory, "TestAssets", "Skeletal")` 读取；否则可直接从仓库相对路径读取或按内容注册到 `ResourceManager`。
3. 重生成 PNG：`python make_hero_tex.py`（Pillow；结果字节确定，SHA-256 应与上表一致）。

## 范围说明

- 只覆盖 P1 必需：bones / slots / skins / region / events / 基础骨骼时间轴 / slot attachment 时间轴 / 事件时间轴 / linear+stepped+Bezier / `y` 翻转后的 Y 向下坐标。
- 不含 IK/Transform/Path/Physics、mesh、多皮肤、双色、裁剪、drawOrder、deform、sequence、`.skelb`（均为 P2+；见 schema 文档第 9 节）。
- 不含任何 PMA 纹理（`pma: false`）；所有像素 alpha 只有 0 或 255。

---

# P2-A 多皮肤 + MeshAttachment 蒙皮夹具（task-16，2026-12-19）

> 对应任务：task-16（P2-A-1）。数据契约以 [docs/CodeWiki/25-skeletal-format-v1.md](../../../../docs/CodeWiki/25-skeletal-format-v1.md) §12（P2-A，v1.1）为准。上文 P1 夹具与预期**不变**，`hero.*`、`hero_tex.png`、`make_hero_tex.py` 均未改动。
> **纯自编**：`hero_mesh*` 全部为团队原创；PNG 由 `make_hero_mesh_tex.py`（仅 Pillow）确定性生成；无 Spine 导出、无商业素材、无第三方运行时/素材。
> 本节的「世界坐标」= **skeleton 空间**（已乘骨骼世界矩阵，含 `skeleton.x/y=0`；**不含** `NodeWorld` / `Flip`）。渲染侧再乘 `Flip × NodeWorld`（25A §4.7 / §12.4）。数值容差建议 `1e-3`（源码 float 运算；下表保留 4–6 位小数）。

## P2-A 文件清单与 SHA-256

| 文件 | 角色 | 资源名（Content 相对去扩展名） | 字节 | SHA-256 |
|---|---|---|---|---|
| `hero_mesh.skel` | `.skel` JSON v1（P2-A 扩展） | `Characters/hero_mesh` → SkeletonData | 3347 | `1c7079eab9d02a097b9e18579473a477ce564ebd9dde8d79bc0d754cde64d5bb` |
| `hero_mesh.atlas.skatlas` | `.skatlas` 两页图集 | `Characters/hero_mesh.atlas` → SkeletonAtlas | 535 | `2410933d16fa6aabcbba647fca2166485829c63360a14edf1fc6b516aa5ce5ff` |
| `hero_mesh_tex.png` | 页 0 纹理（64×32 RGBA） | `Characters/hero_mesh_tex` → Texture2D | 183 | `3260b647928c91ba88f492e4ea788c399e7f8851068ccb45d724cabddcde1acb` |
| `hero_mesh_extra_tex.png` | 页 1 纹理（32×32 RGBA） | `Characters/hero_mesh_extra_tex` → Texture2D | 130 | `35029e7c68f38460744f089c61d7fe0b51e663dce9c88492fe7ee231a12456db` |
| `make_hero_mesh_tex.py` | 两页 PNG 的确定性生成器（仅 Pillow，可选重跑） | — | 2534 | `b80876b96d57381c4b65a5602519dfd145410c8cfa9585fb3f84122bc2dc4508` |

命名：`hero_mesh.skel` → `Characters/hero_mesh`；`hero_mesh.atlas.skatlas` → `Characters/hero_mesh.atlas`；页 0 `hero_mesh_tex.png` → `Characters/hero_mesh_tex`；页 1 `hero_mesh_extra_tex.png` → `Characters/hero_mesh_extra_tex`。`skeleton.atlas = "Characters/hero_mesh.atlas"`；四个资源名互不相同且不与 `hero.*` 重名（`ResourceManager` name 单键）。

## 结构总览（期望计数）

- **bones=3**：`root`、`arm`、`hand`；**slots=3**（draw order=数组序）：`cloak`(bone=`hand`)、`badge`(bone=`arm`)、`tag`(bone=`root`)。
- **skins=2**：**文件序为 `alt`, `default`**（`default` 在 `skins[1]`，**不在第 0 位**——验证「default 位置不限」）。`Skins[0].Name="alt"` 且 `AttachmentCount=1`；`Skins[1].Name="default"` 且 `AttachmentCount=4`；`DefaultSkin.Name="default"` 且 `DefaultSkin == Skins[1]`。
- **附件定义总数=5**（alt 1 + default 4）：mesh 4（`default.cloak.cloak`、`default.cloak.cloak_alt`、`default.badge.badge`、`alt.cloak.cloak`）+ region 1（`default.tag.tag`）。附件键：`cloak`（被 alt 覆盖）、`cloak_alt`、`badge`、`tag`。
- **RequiredAtlasRegions**（全部 skin 的 region+mesh `path`，出现序去重）= `["cloak_alt", "cloak", "badge", "tag"]`（`alt` 先出现，故 `cloak_alt` 第一；验证为同一集合即可）。
- **animations=1**：`swap`（duration **0.25 s**），仅 `slots.cloak.attachment` 2 帧；**events=0**（可省略 `events` 字段）。
- setup 附件：`cloak→cloak(default)`、`badge→badge(default)`、`tag→tag(default)`；三者均在 `default` 可解析。

## 骨骼与 setup 世界矩阵

| 骨 | parent | x, y | rotation | scaleX, scaleY | shearX | length | 世界矩阵 `(M11, M12, M21, M22, M31, M32)` |
|---|---|---|---|---|---|---|---|
| `root` | — | 0, 0 | 0 | 1, 1 | 0 | 0 | `(1, 0, 0, 1, 0, 0)`（单位） |
| `arm` | `root` | 40, 8 | 30° | 1.2, 0.8 | 10° | 36 | `(0.91925333, 0.77134513, -0.40000000, 0.69282032, 40, 8)` |
| `hand` | `arm` | 30, 0 | −15° | 1, 1 | 0 | 14 | `(0.99145815, 0.56574709, -0.14845006, 0.86885185, 67.57759995, 31.14035395)` |

- 局部矩阵按 25A/25 §7.2 冻结公式 `L = Scale · Shear · Rotate · Translate`（行向量）；`arm` 的 X 基方向 = 30°+10°=40°、长度 1.2；Y 基方向 = 30°+90°=120°、长度 0.8；`hand.World = L_hand × arm.World`。
- `skeleton.x=0, y=0`；`root` 无旋转/缩放/平移。**不含 NodeWorld/Flip**（渲染侧再乘）。
- 便于交叉验证：`hand` 原点世界 `(67.577600, 31.140354)`；`hand` 局部 `(10,0)` → 世界 `(77.4922, 36.7978)`。

## 图集与纹理

| 页序 | 页名（纹理资源名） | size | filter | 区域（xy, size） | 页内 UV 矩形 |
|---|---|---|---|---|---|
| 0 | `Characters/hero_mesh_tex` | 64×32 | `Linear,Linear` | `cloak` (0,0,32,32)；`badge` (32,0,16,16)；`tag` (48,0,8,8) | `cloak` u∈[0,0.5],v∈[0,1]；`badge` u∈[0.5,0.75],v∈[0,0.5]；`tag` u∈[0.75,0.875],v∈[0,0.25] |
| 1 | `Characters/hero_mesh_extra_tex` | 32×32 | `Nearest,Nearest` | `cloak_alt` (0,0,32,32) | `cloak_alt` u∈[0,1],v∈[0,1] |

- 全部 `rotate: false`、`orig == size`、`offset: 0, 0`、`index: -1`；页 `repeat: none`、`pma: false`；两页以空行分隔。
- **PNG 像素（原创、程序化）**：
  - `hero_mesh_tex.png`（64×32）：`cloak` 32×32 区域为 2×2 象限（每块 16×16）：TL `(64,64,255,255)`、TR `(64,255,64,255)`、BL `(255,180,64,255)`、BR `(255,64,200,255)`；`badge` (32,0,16,16) 纯黄 `(255,255,0,255)`；`tag` (48,0,8,8) 纯青 `(0,255,255,255)`；其余全透明 `(0,0,0,0)`。
  - `hero_mesh_extra_tex.png`（32×32）：`cloak_alt` 全页 2×2 象限：TL `(255,128,0,255)`、TR `(0,128,255,255)`、BL `(128,255,0,255)`、BR `(255,0,128,255)`。
  - alpha 仅 0 或 255。GPU 像素采样不在无头范围，但可用 UV+该布局人工核对。

## 皮肤与附件定义

| skin | slot | 附件 key | type | path | weighted | V / T | 页 | color（省略=ffffffff） | 备注 |
|---|---|---|---|---|---|---|---|---|---|
| `alt` | `cloak` | `cloak` | mesh | `cloak_alt` | false（省略） | 3 / 1 | 1 | `ff8080ff` | 覆盖 default 的 `cloak` 键；顶点在 **hand** 局部 |
| `default` | `cloak` | `cloak` | mesh | `cloak` | **true** | 4 / 2 | 0 | 省略=白 | 2 骨加权（arm+hand）；hull `[0,1,2,3]`；width/height 32/32 |
| `default` | `cloak` | `cloak_alt` | mesh | `cloak_alt` | false（省略） | 3 / 1 | 1 | `ffcc00ff` | 动画 `swap` 的目标；无 hull；width/height 省略→0 |
| `default` | `badge` | `badge` | mesh | 省略→`badge` | false（省略） | 4 / 2 | 0 | `80ffffff` | 顶点在 **arm** 局部；hull `[0,1,2,3]`；width/height 省略→0；slot.color=`ff8000ff` |
| `default` | `tag` | `tag` | region | 省略→`tag` | — | 4 / 2 | 0 | 省略=白 | 8×8，中心 (6,6)，root 局部；P1 区域几何 |

## Mesh 几何与期望值

### 1) `default.cloak.cloak` — weighted（V=4, T=2, 页 0）

`path:"cloak"`；`uvs:[0,0, 0.5,0, 0.5,1, 0,1]`；`triangles:[0,1,2, 0,2,3]`；`hull:[0,1,2,3]`；`width:32,height:32`；`color` 省略=白；`weighted:true`。每个顶点 2 个影响（arm + hand），**加载期归一化后全部为 0.25 / 0.75**（仅 v0 原始权重和为 4：1+3）。

| 顶点 | arm 局部 (x,y) | hand 局部 (x,y) | 原始权重 arm/hand | 归一化 arm/hand | 世界坐标（skeleton 空间） | UV |
|---|---|---|---|---|---|---|
| v0 | (0, 0) | (0, 0) | 1 / 3 | 0.25 / 0.75 | (60.6832, 25.3553) | (0, 0) |
| v1 | (16, −8) | (4, 0) | 0.25 / 0.75 | 0.25 / 0.75 | (68.1346, 28.7522) | (0.5, 0) |
| v2 | (16, 8) | (4, 12) | 0.25 / 0.75 | 0.25 / 0.75 | (65.1985, 39.3432) | (0.5, 1) |
| v3 | (0, 8) | (0, 12) | 0.25 / 0.75 | 0.25 / 0.75 | (58.5471, 34.5606) | (0, 1) |

- 公式：`p_i = 0.25 · arm.World·(armLocal_i) + 0.75 · hand.World·(handLocal_i)`（skeleton 空间）；更精确值（6 位）：v0 `(60.683200, 25.355265)`、v1 `(68.134588, 28.752247)`、v2 `(65.198537, 39.343195)`、v3 `(58.547149, 34.560573)`。
- 三角形：`(0,1,2)`、`(0,2,3)`；索引序 `[0,1,2,0,2,3]`；带 `hull [0,1,2,3]`。
- 归一化断言：`MeshAttachmentData.Influences[i][0].Weight ≈ 0.25`（arm）、`[1].Weight ≈ 0.75`（hand），`Σ=1`；`Influences[i][0].BoneName="arm"`、`[1].BoneName="hand"`。

### 2) `default.badge.badge` — unweighted（V=4, T=2, 页 0）

`path` 省略→`badge`；`uvs:[0.5,0, 0.75,0, 0.75,0.5, 0.5,0.5]`；`triangles:[0,1,2, 0,2,3]`；`hull:[0,1,2,3]`；`color:"80ffffff"`；`weighted` 省略=false。**顶点在槽骨 `arm` 的局部空间**。

| 顶点 | arm 局部 (x,y) | 世界坐标 | UV |
|---|---|---|---|
| v0 | (−8, −8) | (35.8460, −3.7133) | (0.5, 0) |
| v1 | (8, −8) | (50.5540, 8.6282) | (0.75, 0) |
| v2 | (8, 8) | (44.1540, 19.7133) | (0.75, 0.5) |
| v3 | (−8, 8) | (29.4460, 7.3718) | (0.5, 0.5) |

- 精确值：v0 `(35.845973, −3.713324)`、v1 `(50.554027, 8.628198)`、v2 `(44.154027, 19.713324)`、v3 `(29.445973, 7.371802)`；公式 `p_i = arm.World·(x_i,y_i)`。
- 三角形 `(0,1,2)`、`(0,2,3)`。

### 3) `default.cloak.cloak_alt` — unweighted（V=3, T=1, 页 1）

`path:"cloak_alt"`；`uvs:[0,0, 1,0, 0.5,1]`；`triangles:[0,1,2]`；`color:"ffcc00ff"`；`weighted` 省略=false；无 hull；width/height 省略→0。**顶点在槽骨 `hand` 的局部空间**。

| 顶点 | hand 局部 (x,y) | 世界坐标 | UV |
|---|---|---|---|
| v0 | (−8, 10) | (58.1614, 35.3029) | (0, 0) |
| v1 | (16, 10) | (81.9564, 48.8808) | (1, 0) |
| v2 | (4, −8) | (72.7310, 26.4525) | (0.5, 1) |

- 精确值：v0 `(58.161434, 35.302896)`、v1 `(81.956430, 48.880826)`、v2 `(72.731033, 26.452527)`；公式 `p_i = hand.World·(x_i,y_i)`。

### 4) `alt.cloak.cloak` — unweighted（V=3, T=1, 页 1）

`path:"cloak_alt"`；`uvs:[0,0, 1,0, 0.5,1]`；`triangles:[0,1,2]`；`color:"ff8080ff"`；`weighted` 省略=false。**顶点在槽骨 `hand` 的局部空间**。

| 顶点 | hand 局部 (x,y) | 世界坐标 | UV |
|---|---|---|---|
| v0 | (−4, 2) | (63.3149, 30.6151) | (0, 0) |
| v1 | (20, 2) | (87.1099, 44.1930) | (1, 0) |
| v2 | (8, −12) | (77.2907, 25.2401) | (0.5, 1) |

- 精确值：v0 `(63.314867, 30.615069)`、v1 `(87.109863, 44.192999)`、v2 `(77.290666, 25.240108)`。

### 5) `default.tag.tag` — region（V=4, T=2, 页 0）

`x:6, y:6, width:8, height:8`；`path` 省略→`tag`；root 骨；世界矩形 `[2,10]×[2,10]`；顶点序 TL,TR,BR,BL：`(2,2),(10,2),(10,10),(2,10)`；UV `(0.75,0),(0.875,0),(0.875,0.25),(0.75,0.25)`；索引 `[0,1,2, 0,2,3]`。

## 顶点色（attachment × slot × Tint × Opacity）

按 P1 冻结公式（25A §4.7）：`Mul255(a,b)=(a*b+127)/255`（整除）；`c = attachment × slot × Tint`；`A = round(A × clamp(Opacity,0,1), AwayFromZero)`。

**setup、Tint=白、Opacity=1**：

| 附件 | attachment | slot | 有效 RGBA | 十六进制 |
|---|---|---|---|---|
| `default.cloak.cloak` | ffffffff（省略） | ffffffff（省略） | (255,255,255,255) | `ffffffff` |
| `default.badge.badge` | `80ffffff` = (128,255,255,255) | `ff8000ff` = (255,128,0,255) | (128,128,0,255) | `808000ff` |
| `default.cloak.cloak_alt` | `ffcc00ff` = (255,204,0,255) | ffffffff | (255,204,0,255) | `ffcc00ff` |
| `alt.cloak.cloak` | `ff8080ff` = (255,128,128,255) | ffffffff | (255,128,128,255) | `ff8080ff` |
| `default.tag.tag` | ffffffff | ffffffff | (255,255,255,255) | `ffffffff` |

- 带组件 Tint/Opacity 的算例：`badge` + Tint `(255,128,255,255)` + Opacity `0.5` → `(128,64,0,128)` = `80400080`。（`badge` 的 attachment×slot 为 `(128,128,0,255)`；×Tint → `(128,64,0,255)`；A×0.5=127.5 → 128。）
- 同一附件（如 `cloak_alt`）挂在不同皮肤槽位时，slot.color 相同（3 个 slot 中仅 badge 非白），故颜色只随 attachment 变。

## 皮肤切换 / 查找期望

查找规则：**活动 skin 优先 → `default` 回退**；附件 key 只在该 slot 的附件表内查。初始活动 skin=`default`。

| 操作（从 setup 开始） | 返回值 | ActiveSkin | `cloak` 当前附件 | `badge` 当前附件 | `tag` 当前附件 |
|---|---|---|---|---|---|
| 初始 | — | `default` | `default.cloak.cloak`（weighted V4/T2/page0/白） | `default.badge.badge`（V4/T2/page0/808000ff） | `default.tag.tag`（region） |
| `SetSkin("alt")` | true | `alt` | **`alt.cloak.cloak`**（unweighted V3/T1/page1/ff8080ff） | default 回退 `default.badge.badge` | default 回退 `default.tag.tag` |
| `SetSkin("default")` 或 `SetSkin(null)` | true | `default` | 回到 `default.cloak.cloak` | `default.badge.badge` | `default.tag.tag` |
| `SetSkin("no_such_skin")` | false | 不变 | 不变 | 不变 | 不变 |
| default 下 `SetAttachment("cloak","cloak_alt")` | — | `default` | `default.cloak.cloak_alt`（V3/T1/page1/ffcc00ff）；`AttachmentName="cloak_alt"` | 不变 | 不变 |
| 继承上一行，再 `SetSkin("alt")` | true | `alt` | `cloak_alt` 不在 alt 的 cloak 表 → **default 回退** `default.cloak.cloak_alt`（同一个附件，不切到 alt 的 cloak） | default 回退 | default 回退 |
| `SetAttachment("cloak", null)` | — | 不变 | `CurrentAttachment=null`，`AttachmentName=null`，不绘制 | 不变 | 不变 |

- `ResolveAttachment("cloak","cloak")`：default 下返回 `default.cloak.cloak`；alt 下返回 `alt.cloak.cloak`。`ResolveAttachment("badge","badge")` 在 alt 下返回 default 的 badge（回退）。
- **兼容属性**：`Slot.Attachment`（P1，`RegionAttachment?`）对 mesh 槽（cloak/badge）恒为 `null`；请用 `Slot.CurrentAttachment` / `Slot.Mesh` 取 mesh。`tag` 的 `Slot.Attachment` 为 RegionAttachment。
- `SetToSetupPose` **保持当前活动皮肤**：只重解析 setup 附件名（按当前活动皮肤）并把槽位颜色回 setup。读档需保存 `SkinName` 后显式 `SetSkin` 恢复；不保存则新 `Skeleton` 默认 `default`。

## 动画 `swap` 期望

- `duration=0.25 s`；`slots.cloak.attachment`：`{time:0,name:"cloak"}`、`{time:0.25,name:"cloak_alt"}`（无 curve；时间严格递增）。
- `default` 皮肤：t<0.25 → `cloak`=default.cloak.cloak（weighted，12 顶点/6 三角形/1 段）；t≥0.25 → `cloak`=default.cloak.cloak_alt（V3/T1/page1），badge、tag 不变。
- `alt` 皮肤：t=0 → `cloak`=alt.cloak.cloak；t≥0.25 → `cloak_alt` 在 alt 不存在 → **default 回退** `default.cloak.cloak_alt`（**不是** alt 的 cloak；颜色 `ffcc00ff`，不是 `ff8080ff`）。
- 动画时间轴触发 `Slot.SetAttachment` 时用「活动皮肤→default」解析；切换后 `AttachmentName` 变为 `"cloak"` / `"cloak_alt"`。

## 渲染数据 / 装配期望（无头；供 SKEL + render probe）

默认 `Filter=Inherit`、`NodeWorld=Identity`、`FlipX=FlipY=false`、Tint=白、Opacity=1、所有页纹理可用。`SkeletalMeshRenderer.BatchRender` 只读姿态。

| 场景 | Draw items（按 draw order） | 顶点 | 三角形 | 索引 | 段数 |
|---|---|---|---|---|---|
| **default setup** | ① cloak: mesh V4/T2/page0/LinearClamp ② badge: mesh V4/T2/page0/LinearClamp ③ tag: region V4/T2/page0/LinearClamp | 12 | 6 | 18 | **1** |
| **alt setup** | ① cloak: mesh V3/T1/page1/PointClamp ② badge: mesh V4/T2/page0/LinearClamp ③ tag: region V4/T2/page0/LinearClamp | 11 | 5 | 15 | **2** |
| **default + `swap` t≥0.25** | ① cloak=cloak_alt: mesh V3/T1/page1/PointClamp ② badge 同上 ③ tag 同上 | 11 | 5 | 15 | **2** |
| **alt + `swap` t≥0.25** | ① cloak=default.cloak_alt（回退）V3/T1/page1/PointClamp ② badge ③ tag | 11 | 5 | 15 | **2** |
| default + `swap` t<0.25 | 同 default setup | 12 | 6 | 18 | 1 |

**段键**（`PageIndex` 由附件 `path` → atlas region → `PageIndex` 决定；仅相邻同键合并；段键=页纹理对象身份×Normal×采样器）：

- default：段 0 = 页 0 `Characters/hero_mesh_tex`，`Normal`，`LinearClamp`（页 filter Linear）；`VertexStart=0, VertexCount=12, IndexStart=0, IndexCount=18`。
- alt / swap(t≥0.25)：段 0 = 页 1 `Characters/hero_mesh_extra_tex`，`Normal`，`PointClamp`（页 filter Nearest）；`VertexStart=0, VertexCount=3, IndexStart=0, IndexCount=3`。段 1 = 页 0 `Characters/hero_mesh_tex`，`Normal`，`LinearClamp`；`VertexStart=3, VertexCount=8, IndexStart=3, IndexCount=12`。
- 显式 `Filter=Point` 时两页采样都为 `PointClamp`；default 仍 1 段（页/采样相同），alt 仍 2 段（页不同）。

**顶点顺序**（按 draw order 拼接；每 mesh 内按 `vertices[]` 索引序）：

- default：`[cloak.v0, cloak.v1, cloak.v2, cloak.v3, badge.v0, badge.v1, badge.v2, badge.v3, tag.TL, tag.TR, tag.BR, tag.BL]`（世界坐标见上表；tag 为 `(2,2),(10,2),(10,10),(2,10)`）。
- alt：`[alt.cloak.v0, alt.cloak.v1, alt.cloak.v2, badge.v0..v3, tag.TL..BL]`（共 11）。
- swap(t≥0.25) default：`[cloak_alt.v0, cloak_alt.v1, cloak_alt.v2, badge.v0..v3, tag.TL..BL]`（cloak 世界坐标用 `default.cloak.cloak_alt` 表）。

**索引**（按 P1 `SkeletalVertexAssembler` 的段内 `localBase` 语义：0 基、相对段 `VertexStart`；mesh 索引 = `triangles` + localBase）：

- default（单段）：`[0,1,2,0,2,3,  4,5,6,4,6,7,  8,9,10,8,10,11]`（cloak、badge、tag 各 6 个）。
- alt / swap(t≥0.25)（段 0 有 3 个顶点；段 1 的 `VertexStart=3`，段内顶点 0..7 = badge.v0..v3 + tag.TL..BL）：段 0 `[0,1,2]`；段 1 `[0,1,2,0,2,3,  4,5,6,4,6,7]`（badge 段内 localBase=0，tag 段内 localBase=4；索引均相对段 `VertexStart`）。
- 若 render-assets 实现为绝对索引或其它等价表示，以「三角形顶点内容」一致为准：default 三角形 = (cloak v0,v1,v2)、(v0,v2,v3)、(badge v0,v1,v2)、(v0,v2,v3)、(tag TL,TR,BR)、(TL,BR,BL)；alt = (alt.cloak v0,v1,v2)、badge 两三角、tag 两三角。

**UV/颜色**：每个顶点沿用上文 mesh/region 的 UV 与有效颜色（Tint=白/Opacity=1）。`SkeletalDrawItem` 的 `PageIndex`、`Sampler`、`Blend=Normal` 与 P1 同构；mesh 的 UV 直接取 `uvs`（页归一化），不按 atlas region 重算。

**NodeWorld/Flip 例（渲染侧）**：`v_final = v_skeleton × Flip × NodeWorld`；若 `NodeWorld=Translate(100,50)` 且不翻转，则 default cloak.v0 `(60.6832,25.3553)` → `(160.6832,75.3553)`；若 `FlipX=true` 且 NodeWorld=Identity，则 `(−60.6832,25.3553)`。

## 校验 / 错误码覆盖（供 SKEL13+）

- 成功解析：`hero_mesh.skel` 在 P2-A reader 下应成功（`skins=2`、`default` 在 index 1、`AttachmentCount` alt=1/default=4、`RequiredAtlasRegions` 同上）。
- **旧 SKEL02F 注意**：P1 时 `type:"mesh"` 是 `P2_NOT_SUPPORTED`；P2-A 现已支持 mesh，旧断言需改为仍不支持的 P2 类型（如 `"point"`/`"linkedmesh"`），或改为缺字段错误；`constraints` 在 P2-B（§13）已支持 `ik`/`transform`（`path`/`physics` 仍 `P2_NOT_SUPPORTED`）。
- P2-A 新增/相关错误码（详见 25A §12.3）：`MESH_VERTEX_COUNT`（V=0 或 >65535）、`MESH_UV_LENGTH`、`MESH_UV_RANGE`（有限值越界，容差 1e-6）、`MESH_TRIANGLE_LENGTH`（长度非 3 的倍数）、`MESH_INDEX_OUT_OF_RANGE`（triangles/hull 索引越界）、`MESH_WEIGHT_COUNT`（0 或 >8）、`MESH_WEIGHT_VALUE`（≤0 或 >1e6）、`MESH_WEIGHT_SUM`（防御：sum≤0/非有限）、`MESH_VERTEX_SHAPE`（顶点/权重项非对象、weighted=true 缺 weights / weights 非数组）。
- 其它：`MISSING_FIELD`（缺 vertices/uvs/triangles/顶点 x,y/权重项字段；`skins` 为空或缺失 default 也在 `skins` 报 `MISSING_FIELD`）、`DUPLICATE_NAME`（skin 重名，`skins[i].name`）、`REF_NOT_FOUND`（weight.bone 不存在、skin 引用不存在 slot）、`UNKNOWN_FIELD`（mesh/顶点/权重项的多余键；含 unweighted 顶点带 `weights`、weighted 顶点带 `x`/`y` 等形态外键）、`ATTACHMENT_NOT_FOUND`（setup/动画引用缺失）、`P2_NOT_SUPPORTED`（constraints/point/boundingbox/linkedmesh/clipping/path/deform/drawOrder/槽颜色时间轴/inherit 时间轴）。
- 说明：由于每个 `weight` 必须 >0 且至少 1 项，`MESH_WEIGHT_SUM` 实际不可由合法数值触发（防御性检查）；「权重和 ≤ 0」的负例请用 `weight: 0` 或负值验证 → 期望 `MESH_WEIGHT_VALUE`。

## 使用方式

1. 将 `hero_mesh.skel`、`hero_mesh.atlas.skatlas`、`hero_mesh_tex.png`、`hero_mesh_extra_tex.png` 复制到 `<工程>/Content/Characters/`（保持文件名）。
2. ConsoleVerify 使用 `Path.Combine(AppContext.BaseDirectory, "TestAssets", "Skeletal")`（csproj 已复制 `TestAssets\Skeletal\**\*`）；或直接从仓库相对路径读取。
3. 重生成 PNG：`python make_hero_mesh_tex.py`（仅 Pillow；字节确定，SHA 应与上表一致）。

> P2-A 范围：多皮肤、mesh（unweighted/weighted）、蒙皮世界顶点、UV/三角形/颜色、skin 查找与动画附件切换。不含 constraints/deform/drawOrder/多轨/双色/裁剪等（P2-A 时继续 `P2_NOT_SUPPORTED`；**P2-B §13 起 constraints 的 `ik`/`transform` 已支持**，path/physics 等仍不支持）。

---

# P2-B IK / Transform 约束 + updateOrder 夹具（task-20，2026-12-19）

> 对应任务：task-20（P2-B-1）。契约以 [docs/CodeWiki/25-skeletal-format-v1.md](../../../../docs/CodeWiki/25-skeletal-format-v1.md) **§13（P2-B）** 为准；算法与 runtime-core `ConstraintSolver` 定稿一致（含 2 骨子骨角 `phiC0 = C.Rotation + C.ShearX` 修正；stretch/compress **只缩 P.ScaleX**，uniform 只再缩 P.ScaleY；`L2 = C.Length × |C.ScaleX| × |unit(C.rot+C.shx)·L_Plin|`）。上文 P1 / P2-A 夹具与预期不变，`hero.*`、`hero_mesh.*` 未改动。
> **纯自编**：`hero_ik.skel` 为团队原创；无 Spine 导出、无商业素材、无第三方运行时/素材。数值由独立 Python 参考 `.temp/skeletal-p2b/ref_hero_ik.py`（临时、非交付）算出，与 runtime-core 实现互核。
> 坐标：`skeleton.x=y=0`、`root` 为 identity；下列「世界」= skeleton 空间（不含 NodeWorld/Flip）。角度为度，角度容差建议 `1e-3°`；IK 末端命中/位置容差建议 **`0.05 px`**（float 舍入；实测可达 0，stretch/compress 0~0.02px）。

## P2-B 文件清单与 SHA-256

| 文件 | 角色 | 资源名 | 字节 | SHA-256 |
|---|---|---|---|---|
| `hero_ik.skel` | `.skel` JSON v1（P2-B：含 6 个 constraints） | `Characters/hero_ik` → SkeletonData | 3696 | `667da54008f4f67c45ae7d670167deedee933d89dfb1dd4947b2300e3c0b7620` |
| `hero.atlas.skatlas`（复用 P1，未改） | 图集 | `Characters/hero.atlas` → SkeletonAtlas | 256 | `84b344a7ba5fa2a7df7919c87cdab950fb4164082e96d40db7a2f6763f3d0da6` |
| `hero_tex.png`（复用 P1，未改） | 页纹理 32×32 | `Characters/hero_tex` → Texture2D | 124 | `6f00b3c2e1fe0f8bfc0deaf29086315887c04c13306090134fbf5c049865e9fc` |

- `skeleton.atlas = "Characters/hero.atlas"`；**不新增 atlas/PNG**，直接复用 P1 `hero.atlas.skatlas` / `hero_tex.png`（两 region 附件使用既有区域 `body`、`tip`）。`RequiredAtlasRegions = ["body", "tip"]`。三个资源名互不重名。
- **计数**：bones=15、slots=2、skins=1（`default`）、region 附件=2、constraints=6（**IK 2 个 + Transform 4 个**）、animations=0、events=0；`ConstraintCount=6`。
- `slots`（draw order）：`body`（bone root → region `body`，x16,y8,w32,h16 → 世界 [0,32]×[0,16]）；`marker`（bone head → region `tip`，x8,y0,w16,h16；随 head 旋转）。用于可渲染性/SkeletonRenderer 绑定；约束断言不依赖它们。

## 骨骼 setup（`root` identity，`skeleton.x=y=0`）

| 骨 | parent | x, y | rotation° | scaleX, scaleY | shearX°, shearY° | length | 备注 |
|---|---|---|---|---|---|---|---|
| `root` | — | 0, 0 | 0 | 1, 1 | 0, 0 | 0 | identity |
| `upper` | root | 20, 70 | 0 | 1, 1 | 0, 0 | 40 | 2 骨 IK 第一骨 P |
| `lower` | upper | 40, 0 | 0 | 1, 1 | 0, 0 | 30 | 2 骨 IK 第二骨 C（直接子骨） |
| `end` | lower | 30, 0 | 0 | 1, 1 | 0, 0 | 0 | = lower 尖端，用于「末端到目标」断言 |
| `ik_target` | root | 55, 45 | 0 | 1, 1 | 0, 0 | 0 | 2 骨 IK 目标 |
| `head` | root | 140, 40 | 0 | 1, 1 | 0, 0 | 20 | 1 骨 IK 骨 |
| `head_target` | root | 160, 80 | 0 | 1, 1 | 0, 0 | 0 | 1 骨 IK 目标 |
| `anchor` | root | 210, 40 | 20 | 1.5, 0.8 | 0, 0 | 0 | 含非均匀缩放的静态父（世界模式近似用） |
| `src` | anchor | 12, −8 | 25 | 1.2, 0.8 | 0, 10 | 0 | Transform 源（local/world 两种读取） |
| `la_a` | root | 20, 120 | −10 | 1, 1 | 0, 0 | 0 | `xf_local_abs` 目标 |
| `lf_a` | root | 60, 120 | 5 | 1.1, 0.9 | 0, 0 | 0 | `xf_local_rel` 目标 1 |
| `lf_b` | root | 90, 120 | −20 | 0.8, 1.2 | 0, 15 | 0 | `xf_local_rel` 目标 2 |
| `wf_a` | root | 30, 150 | 10 | 1, 1 | 0, 0 | 0 | `xf_world_abs` 目标 1（父 root → 世界回写精确） |
| `wf_b` | anchor | 30, 10 | 12 | 1, 1 | 0, 0 | 0 | `xf_world_abs` 目标 2（父 anchor 非共形 → 世界缩放/shear 回写为近似） |
| `wr_a` | root | 60, 150 | 0 | 1, 1 | 0, 0 | 0 | `xf_world_rel` 目标 |

所有骨 `inherit=normal`。`upper/lower/end/ik_target/head/head_target/la_a/lf_a/lf_b/wf_a/wr_a` 直接挂 root → setup 世界量 = 局部值（位置/角度/scale/shear）。关键 setup 世界量（`ReadWorldMetrics`：r=atan2(M12,M11)、sx=|X 基|、sy=|Y 基|、shy=angle(Y)−r−90°）：

| 骨 | setup 世界 pos | rW° | sxW | syW | shyW° |
|---|---|---|---|---|---|
| `anchor` | (210.0000, 40.0000) | 20.0000 | 1.500000 | 0.800000 | 0.0000 |
| `src` | (229.1034, 40.1423) | 33.9660 | 1.681047 | 0.865212 | 38.7383 |
| `wf_b` | (249.5500, 62.9084) | 26.4676 | 1.476619 | 0.842375 | 15.2618 |

## 约束定义、文件序与求解序

**`constraints[]` 文件序（= `SkeletonData.Constraints` / `ConstraintData.DataIndex`）故意与 order 不同**：

| index | name | type | order | 关键字段 |
|---|---|---|---|---|
| 0 | `xf_world_abs` | transform | 40 | source=`src`；bones=[`wf_a`,`wf_b`]；offsets: rotation 20°, x 5, y −10, scaleX 0.25, scaleY 0.25, shearY 5°；mixes: rotate .5 / translate 1 / scale .5 / shear 1；local=false, relative=false |
| 1 | `ik_leg` | ik | 10 | bones=[`upper`,`lower`]，target=`ik_target`；mix 1，bendPositive true，compress **true**，stretch **true**，uniform **true**，softness 0 |
| 2 | `xf_local_rel` | transform | 20 | source=`head`；bones=[`lf_a`,`lf_b`]；offsets: rotation 15°, x 4, y −6, scaleX 0.25, scaleY −0.5, shearY 10°；mixes: rotate .5 / translate 1 / scale .5 / shear 1；local=true, relative=true |
| 3 | `ik_head` | ik | 0 | bones=[`head`]，target=`head_target`；mix 1，bendPositive true，compress/stretch/uniform false，softness 0 |
| 4 | `xf_world_rel` | transform | 30 | source=`upper`；bones=[`wr_a`]；offsets: rotation 10°, x 8, y 4, scaleX 0.25, scaleY −0.25, shearY 8°；mixes 全 1；local=false, relative=true |
| 5 | `xf_local_abs` | transform | 40 | source=`src`；bones=[`la_a`]；offsets: rotation 30°, x 7, y 3, scaleX 0.1, scaleY 0.2, shearY 12°；mixes 全 1；local=true, relative=false |

**求解序（`SkeletonData.SortedConstraints` = `Skeleton.Constraints`；按 `(order asc, 文件序 asc)` 稳定排序）**：

`[ ik_head(0, idx3) → ik_leg(10, idx1) → xf_local_rel(20, idx2) → xf_world_rel(30, idx4) → xf_world_abs(40, idx0) → xf_local_abs(40, idx5) ]`

- 同 `order=40` 的 `xf_world_abs`（idx0）先于 `xf_local_abs`（idx5）——验证 tie-break=文件序。
- 依赖链：`ik_head` 先于 `xf_local_rel`（后者 source=`head`，使用 IK 后的值）；`ik_leg` 先于 `xf_world_rel`（source=`upper`）。
- `Skeleton.UpdateWorldTransform()`：先全量正序世界矩阵 → 按上序逐个 Solve（每个约束后全量重算世界）→ 末尾 `PoseVersion++`（每次调用只 +1）。**P2-B 取全量重算（非子树截断优化）**，结果等价、实现简单；优化留后续。无约束时与 P1/P2-A 完全一致。

## 基准结果（base；逐约束后的局部/世界数值参考）

`local` = `(x, y, rotation°, scaleX, scaleY, shearY°)`；`world` = `(pos, rW°, sxW, syW, shyW°)`；其余骨/通道不变。角度容差建议 `1e-3`。

| 求解后 | 骨 | local | world |
|---|---|---|---|
| setup（约束前） | 全部 | 见上表；root identity | 直接 root 子骨 = local；anchor/src/wf_b 见 setup 世界量表 |
| ① after `ik_head` | `head` | (140, 40, **63.4349**, 1, 1, 0) | pos (140,40), rW **63.4349**, sxW 1, syW 1, shyW 0 |
| ② after `ik_leg` | `upper` | (20, 70, **6.6389**, 1, 1, 0) | pos (20,70), rW **6.6389**, 1, 1, 0 |
| ② | `lower` | (40, 0, **−105.7139**, 1, 1, 0) | pos **(59.7318, 74.6245)**, rW **−99.0749**, 1, 1, 0 |
| ② | `end`（lower 子 x=30） | (30, 0, 0, 1, 1, 0)（local 不变） | pos **(55.0000, 45.0000)** = `ik_target`，rW −99.0749 |
| ② | `ik_target` | 不变 (55,45,0,1,1,0) | pos (55,45), rW 0 |
| ③ after `xf_local_rel` | `lf_a` | (64, 114, **44.2175**, 1.225, 0.65, 10) | 同 local（父 root） |
| ③ | `lf_b` | (94, 114, **19.2175**, 0.925, 0.95, 25) | 同 local |
| ④ after `xf_world_rel` | `wr_a` | (68, 154, **16.6389**, 1.25, 0.75, 8) | 同 local |
| ⑤ after `xf_world_abs` | `wf_a` | (234.1034, 30.1423, **31.9830**, 1.465524, 1.057606, 43.7383) | 同 local（父 root，精确等于目标 world 量） |
| ⑤ | `wf_b` | (**12.8522, −21.8838, 34.6247, 1.153874, 1.161945, 28.4765**) | pos (234.1034, 30.1423), rW **40.2168**, sxW **1.517778**, syW **1.610232**, shyW **54.6436**（父 anchor 非共形 → 缩放/shear 只是近似） |
| ⑥ after `xf_local_abs` | `la_a` | (19, −5, **55.0000**, 1.3, 1.0, 22) | 同 local（父 root） |

- 最终状态 = 上表 ⑥ 之后；未列出的骨保持 setup / 上一步值。
- `ik_target`、`head_target` 只读（不被任何约束修改）；`la_a` 仅被 `xf_local_abs` 改；`lf_a/lf_b` 仅 `xf_local_rel`；`wf_a/wf_b` 仅 `xf_world_abs`；`wr_a` 仅 `xf_world_rel`。
- **运行时实测（diagram probe，.temp/skeletal-p2b/probe，引用当前 Skeletal 工程）**：整夹具解析成功（bones15/slots2/constraints6/skins1）；`SkeletonData.Constraints` 文件序与 `SortedConstraints` 求解序同上；构造后约束已应用（PoseVersion=1）；基准值与本表一致（float 差异：head 显示 63.4350、wf_b.sx 1.153875，均在 1e-3 容差内）；#1/#2 Update 幂等、PoseVersion 2/3；`SetToSetupPose` 后局部回 setup（World stale），再 Update 回到基准（PoseVersion=4）；`TryGetConstraint("ik_leg")` → `IkConstraintInstance`/`IkConstraintData`；目标变体（从 setup 单次求解）实测与下表一致。

## IK 公式与验算

统一在 R-local（第一根骨的父骨局部空间；本夹具第一骨父=`root` identity → R-local = world）求解：`A=(P.X,P.Y)`，`T_local=(target.World.origin)`，`β=atan2(T−A)`，`d=|T_local−A|`。`P`=第一骨；2 骨时 `C`=第二骨（必须为 P 直接子骨），`L1=|(C.X,C.Y)·L_Plin|`，`L2=C.Length×|C.ScaleX|×|unit(C.rotation+C.shearX)·L_Plin|`（`L_Plin` = P 的局部线性 `Scale·Shear·Rotate`）。

### 1 骨（`ik_head`）

`head`：A=(140,40)，target=(160,80)，d=√(20²+40²)=44.72135955；L=`Data.Length×|P.ScaleX|`=20；φ=`atan2(sin(rot+shearX)·sx, cos(rot+shearX)·sx)`=0；θ=atan2(40,20)=63.43494882°；`mix=1` → `P.Rotation += normalize(θ−φ)·mix` = **63.4349°**；X 轴方向 = 63.4349° = A→T 方向（`(cos,sin)=(0.447214,0.894427)`，A+44.72136·unit=(160,80)）。`head` 世界原点不变 (140,40)。
- `mix=0.5` → head.Rotation = **31.7175°**（=63.4349×0.5；方向不再指向目标，与 mix 语义一致）。
- 1 骨 `stretch`（inline 变体，target 同上 d=44.72>L=20）：`k=d/L=2.236068`，`k_eff=k` → `head.ScaleX=**2.236068**`、rotation 仍 63.4349°；`uniform` 时 ScaleY 同乘；`compress`（d<L）同理 k=d/L。`softness`/`bendPositive` 对 1 骨无效果；`d<1e-6` 或 L≈0 不加旋转。

### 2 骨（`ik_leg`，base：target=(55,45)，mix=1，bendPositive=true；目标可达 → d∈[10,70]，stretch/compress 均不触发）

- `A=(20,70)`；`T_local−A=(55−20, 45−70)=(35,−25)`（Y 向下）；`d=√1850=43.01162634`；`β=atan2(−25,35)=−35.53767779°`；`L1=40`，`L2=30`，`minReach=10`，`reach=70`。
- `cosA=(d²+L1²−L2²)/(2dL1)=0.741078697` → `α=42.176615°`；`cosG=(L1²+L2²−d²)/(2L1L2)=0.270833333` → `γ=74.286139°`；`s=+1`（bendPositive=true）。
- `θ1=β+sα=**6.638937°**`；`θ2=θ1−s(π−γ)=**−99.074924°**`。`φ1=atan2(seg0)=0`（lower setup 在 upper +X 上）→ `upper.Rotation=6.638937°`。
- `C.Rotation += normalize(atan2(pLinInv·unit(θ2)) − (C.Rotation+C.ShearX))` = `0 + (−(π−γ))` = **−105.713861°**（lower 局部旋转；世界 X 角 = 6.638937−105.713861 = −99.074924°=θ2）。
- 肘（lower 世界原点）= A + 40·unit(6.638937°) = **(59.7318, 74.6245)**；末端 `end` 世界 = 肘 + 30·unit(−99.074924°) = **(55.0000, 45.0000) = ik_target**（距离 0；不变量）。
- 缩放：P.ScaleX/Y 与 C.ScaleX/Y 均保持 1（目标可达）。

**IK 变体（测量前提：从 setup 姿态做单次求解——`new Skeleton` 后先 `SetToSetupPose()`，再改 `ik_target.X/Y`，调用一次 `UpdateWorldTransform()`；或仅对 `ik_leg` 单约束求解）**：整夹具实测的 IK 链（upper/lower/end）与仅 ik_leg 一致（其它约束不触及 upper/lower/end/ik_target）。若在**已求解姿态**上直接改 target 再 `UpdateWorldTransform()`（不重置 setup），`mix<1`/`softness>0` 会从当前姿态继续逼近、`stretch` 时 `L2` 随 lower 当前旋转方向变化 → 数值不同（**不要这样断言**）。

| 场景 | target | 关键结果 | end 世界 | 到 target |
|---|---|---|---|---|
| base reachable | (55,45) | P=upper.Rotation **6.6389°**；C.Rotation **−105.7139°**；PScale=(1,1)、CScale=(1,1) | (55.0000, 45.0000) | 0 |
| bendPositive=**false** | (55,45) | upper.Rotation **−77.7143°**；lower.Rotation **+105.7139°**；lower 世界原点 (28.5115,30.9161)；lower rW=27.9996° | (55.0000, 45.0000) | 0 |
| mix=**0.5** | (55,45) | upper.Rotation **3.3195°**；lower.Rotation **−51.1972°**；lower 世界原点 (59.9329,72.3161)、rW=−47.8777° | (80.0543, 50.0647) | 25.561118（mix 线性插值，不命中） |
| 过近 target=(25,72)，compress 生效（d=√29=5.385165 < 10） | (25,72) | `k=d/|L1−L2|=0.538516` → `P.ScaleX=P.ScaleY=**0.538516**`（uniform；只缩 P，C 不缩）；upper.Rotation **21.8014°**；lower.Rotation **180.0000°**；lower 世界原点 (40.0000,78.0000) | (25.0000, 72.0000) | 0 |
| 过远 target=(105,70)，stretch 生效（d=85 > 70） | (105,70) | `k=85/70=1.214286` → `P.ScaleX=P.ScaleY=**1.214286**`（uniform；只缩 P）；upper.Rotation **0°**；lower.Rotation **0°**；lower 世界原点 (68.5714,70.0000) | (105.0000, 70.0000) | 0 |
| softness=**20**，target=(88,70)（d=68；reach−softness=50 → q=(68−50)/20=**0.9** → alphaRot=mix×(1−0.5q)=**0.55**） | (88,70) | upper.Rotation **6.5194°**；lower.Rotation **−12.3280°**；lower 世界原点 (59.7413,74.5416)；P/C Scale 均 1 | (89.5873, 71.5054) | 2.187632（softness 衰减不命中） |
| 过远但 stretch=**false** | (105,70) | 不缩放；upper.Rotation 0、lower.Rotation 0；lower 原点 (60,70) | (90.0000, 70.0000) | 15（最近可达点） |
| 过近但 compress=**false** | (25,72) | 不缩放；upper.Rotation 21.8014°、lower.Rotation 180°；lower 原点 (57.1391,84.8556) | (29.2848, 73.7139) | 4.614835（最近可达点） |

- **缩放分支（最终冻结）**：stretch 条件 `d>L1+L2` → `k=d/(L1+L2)`、`k_eff=1+(k−1)·mix`、`P.ScaleX*=k_eff`（uniform 时 `P.ScaleY*=k_eff`）；compress 条件 `d<|L1−L2|` → `k=d/|L1−L2|`、同式缩放 P。**只缩 P（不缩 C）**；`L2` 含 `|C.ScaleX|`；缩放后重算 L1/L2。
- **softness**（仅 2 骨）：`q=clamp((d−(reach−softness))/softness, 0,1)`、`alpha=mix×(1−0.5q)`（只影响旋转修正；stretch/compress 的 k_eff 用 mix，不含 softness）。`d≤reach−softness → alpha=mix`；`d≥reach → alpha=0.5·mix`。
- **退化**：1 骨：缩放先做；`d<1e-6` 或 `L<1e-5` 不旋转（缩放已应用）。2 骨：`d=0` **不**提前返回——`β=atan2(0,0)=0`、`d_c=clamp(d,minReach,reach)`（通常 `=minReach`，折叠求解；仅 `L1<1e-5`/`L2<1e-5` 或 `d_c<1e-6`（如 L1=L2 且 d=0）不旋转）。`mix=0` 不进入 SolveIk（1/2 骨均无变化）。
- **数值清理（最终冻结）**：`cosA`/`cosG` 若 `>0.999999` 或 `<−0.999999` → 吸附为 ±1（|cos| 距 1 不足 1e-6 → α/γ 取 0 或 π）；stretch/compress 精确命中时残角为 0（原 ~0.028° 残角消除；base 值不变）。
- **精确命中前提**：Normal 继承、正缩放（本夹具）；2 骨的精确命中还要求 lower 的局部 X 与 upper 的 X 共线/对齐（本夹具 lower setup (40,0)、rot=0）；非 Normal/负缩放/剪切父不在 P2-B 数值验收范围（公式仍按 R-local 计算）。

## Transform 公式与验算

每个目标骨独立；源先快照（若 source 也是目标，只用快照，不迭代）。`local=true` 用局部字段 r/x/y/sx/sy/shy；`local=false` 用世界量 `rW=atan2(M12,M11), xW=M31, yW=M32, sxW=√(M11²+M12²), syW=√(M21²+M22²), shyW=normalize(atan2(M22,M21)−rW−π/2)`。**所有基线取 setup；`mix∈(0,1]` 才以 setup 为基线混合；`mix==0` 的通道不写（保留当前/动画值，不是回 setup）；四 mix 全 0 → 整个约束提前返回**。`relative=false → desired = source + offset`；`relative=true → desired = targetSetup + (source − sourceSetup) + offset`；offsets **全部加性**（rotation/shearY 已在加载期由度转弧度；scaleX/scaleY 加性）；mixes：rotate→rotation、translate→x/y、scale→scaleX/scaleY、shear→shearY；`base+(desired−base)×mix`（角度差走最短角 normalize）。

> **已知限制（自引用）**：`source` 同时列入 `bones` 时，本次约束内用快照（不迭代），但**跨多次 `UpdateWorldTransform()` 不幂等**：第 1 次修改 source 后，第 2 次快照读到已改的源 → 逐次累积（`relative=true` 也不能消除；例 a,b setup rot0；source=a, bones=[a,b], local=true, relative=false, rotation=10°, rotateMix=1 → #1 a=b=10°，#2 a=b=20°）。建议 source 不列入 targets；必须自引用时每次先恢复源到 setup；不要断言自引用幂等。`hero_ik` 的 6 个约束 source 均不在 targets，无此问题。

**`xf_local_rel`（source=`head`，local=true，relative=true；`ik_head` 后 head.Rotation=63.4349°，其余源通道无变化）**：源相对 setup 的差量 = `Δr=+63.4349°`（x,y,scaleX,scaleY,shearY 差=0）。offsets：rotation 15°, x4, y−6, scaleX .25, scaleY −.5, shearY 10°；mixes：mR=.5, mT=1, mS=.5, mSh=1。
- `lf_a` 基线 (60,120,5°,1.1,.9,0)：desired = (60+0+4, 120+0−6, 5+63.4349+15, 1.1+0+.25, .9+0−.5, 0+0+10) = (64,114,83.4349°,1.35,.4,10°) → 混合：rot=5+78.4349×.5=**44.2175°**；x=**64**，y=**114**；sx=1.1+.25×.5=**1.225**；sy=.9−.5×.5=**0.65**；shy=**10°**。
- `lf_b` 基线 (90,120,−20°,.8,1.2,15°)：desired=(94,114,−20+63.4349+15=**58.4349°**, .8+.25=1.05, 1.2−.5=.7, 25°) → rot=−20+78.4349×.5=**19.2175°**；x=**94**，y=**114**；sx=.8+.125=**0.925**；sy=1.2−.25=**0.95**；shy=**25°**。

**`xf_world_rel`（source=`upper`，local=false，relative=true；`ik_leg` 后 upper 世界 rW=6.6389°，位置/scale/shear 未变）**：`Δ(source−sourceSetup)` world = `Δr=+6.6389°`，其余 0。offsets rotation 10°, x8, y4, scaleX .25, scaleY −.25, shearY 8°；mixes 全 1。`wr_a` setup world = local = (60,150,0°,1,1,0)。desired world = (60+0+8, 150+0+4, 0+6.6389+10, 1+.25, 1−.25, 0+0+8) = (68,154,16.6389°,1.25,.75,8°) → 父 root identity → local=world = **x68,y154,rot16.6389°,sx1.25,sy.75,shy8°**。

**`xf_world_abs`（source=`src`，local=false，relative=false；source 为静态 setup，世界量见上：rW=33.9660°, x=229.1034, y=40.1423, sxW=1.681047, syW=.865212, shyW=38.7383°）**：desired world = source + offsets = **r=53.9660°, x=234.1034, y=30.1423, sx=1.931047, sy=1.115212, shy=43.7383°**；mixes mR=.5, mT=1, mS=.5, mSh=1。
- `wf_a`（基线 world = local = 30,150, r10°, sx1, sy1, shy0）：wantR=10+(53.966−10)×.5=**31.9830°**；want=(x234.1034, y30.1423)；wantSx=1+(1.931047−1)×.5=**1.465524**；wantSy=1+(1.115212−1)×.5=**1.057606**；wantShy=0+43.7383=**43.7383°**；父 root → local=want → **local (234.1034,30.1423,31.9830°,1.465524,1.057606,43.7383°) = world**。
- `wf_b`（父 `anchor`：setup world (249.55,62.9084, r26.4676°, sx1.476619, sy.842375, shy15.2618°)）：wantR=26.4676+(53.966−26.4676)×.5=**40.2168°**；wantX/Y=**234.1034/30.1423**；wantSx=1.476619+(1.931047−1.476619)×.5=1.703833；wantSy=.842375+(1.115212−.842375)×.5=.978794；wantShy=15.2618+(43.7383−15.2618)=43.7383°。**父 anchor 非共形（scale 1.5,0.8）→ 回写局部为近似**：最终 local = **(12.8522,−21.8838,34.6247°,1.153874,1.161945,28.4765°)**；最终实际 world = pos (234.1034,30.1423), rW **40.2168°**, sxW **1.517778**, syW **1.610232**, shyW **54.6436°**（位置/旋转精确；sxW/syW/shyW 为近似值，不是 want 1.703833/.978794/43.7383）。

**`xf_local_abs`（source=`src`，local=true，relative=false；source setup local = 12,−8,25°,1.2,.8,shearY10°）**：desired = source + offsets = (12+7, −8+3, 25+30=**55°**, 1.2+.1=**1.3**, .8+.2=**1.0**, 10+12=**22°**)；mixes 全 1 → `la_a` local = **x19, y−5, rot55°, sx1.3, sy1.0, shy22°**；父 root → world 同值。

## 排序 / 幂等 / 恢复不变量

- **顺序敏感（证明按 (order, 文件序)）**：若把 `ik_head` 的 order 改为 25（排在 `xf_local_rel` 之后），`xf_local_rel` 的 source 差量为 0 → `lf_a.Rotation = 12.5°`、`lf_b.Rotation = −12.5°`（而非 44.2175° / 19.2175°），其余 x/y/sx/sy/shy 不变；若把 `ik_leg` 的 order 改为 35（排在 `xf_world_rel` 之后），`wr_a.Rotation = 10°`（而非 16.6389°），其余不变。→ 验证 order 生效。
- **构造即求解**：`new Skeleton(data)` 的构造会执行 `SetToSetupPose(); UpdateWorldTransform()` → 构造后约束已应用、`PoseVersion=1`；之后每次 `UpdateWorldTransform()` 只 +1（实测 ctor=1 → #1=2 → #2=3，与约束数无关）。
- **幂等（有前提）**：对 base（所有 IK `mix=1`、`softness=0`、目标可达；Transform 的 source 不在 targets 且两次调用间源姿态不变）连续两次 `UpdateWorldTransform()`，全部骨 local/world 不变。**不幂等的情形**：① IK `mix<1` 或 `softness>0`（每次 Update 从当前姿态再按 mix/softness 施加一次修正，逐次逼近目标）；② Transform `source∈bones` 自引用（第 1 次改源后第 2 次快照更大，逐次累积；`relative=true` 也一样——详见上文「已知限制」与 25A §13.3 第 9 条）；③ 两次调用之间有动画/外部改姿态。`hero_ik` 的 6 个约束均无自引用，base 两次 Update 实测一致。
- **Setup 恢复**：`SetToSetupPose()` 后（未调用 UpdateWorldTransform）所有骨 local = setup（head=0°、upper=0°、lower=0°、lf_a=5°…）、槽恢复 setup；此时 **`Bone.World` 矩阵仍是上一次求解的旧值（stale），直到调用 `UpdateWorldTransform()` 才重算**（实测 SetToSetupPose 后 head.Rotation=0 而 head.World.rW 仍 63.435°）。再 `UpdateWorldTransform()` → 与上表基准最终态一致。`SetToSetupPose` 不改变 `ActiveSkin`。
- **通道隔离**：`xf_local_rel` 只改 `lf_a/lf_b` 的 rotation/x/y/scaleX/scaleY/shearY；`xf_world_rel` 只改 `wr_a`；`xf_world_abs` 只改 `wf_a/wf_b`；`xf_local_abs` 只改 `la_a`；`ik_head` 只改 `head.Rotation`；`ik_leg` 只改 `upper/lower` 的旋转（base 无缩放）；其他骨、插件/插槽/附件/皮肤不变。
- **约束数量/排序 API**：`SkeletonData.Constraints.Count=6`（文件序，名字为 `xf_world_abs, ik_leg, xf_local_rel, ik_head, xf_world_rel, xf_local_abs`）；`SkeletonData.SortedConstraints`/`Skeleton.Constraints` = 上列求解序（`ConstraintInstance` 类型：`IkConstraintInstance.Data/Bones/Target`；`TransformConstraintInstance.Data/Source/Bones`）；`TryGetConstraint("ik_leg", out _)` 可查。
- **渲染只读**：`SkeletonRenderer.ApplyPose → UpdateWorldTransform` 自动得到约束结果；网格/region 渲染只读最终骨 World；约束不写 GPU/渲染数据。

## 校验 / 错误码（P2-B；详见 25A §13.3）

| 情况 | 错误码 / 位置 |
|---|---|
| `constraints` 非数组 / >512 条 | `TYPE_MISMATCH`@`constraints` / `LIMIT_EXCEEDED`@`constraints` |
| 约束对象非对象 / 缺 `type`/`name`（及 ik 的 `bones`/`target`、transform 的 `source`/`bones`） | `TYPE_MISMATCH` / `MISSING_FIELD`@对应 path |
| 未知 type 或 `physics`（`path` 自 P2-C2 §15 支持） | `P2_NOT_SUPPORTED`@`constraints[i].type` |
| `name` 重名 / 非法 | `DUPLICATE_NAME`@`constraints[i].name` / `VALUE_OUT_OF_RANGE` |
| `order` 非整数 / 越界（±1e6） | `TYPE_MISMATCH` / `VALUE_OUT_OF_RANGE`@`constraints[i].order` |
| `skin:true` | `P2_NOT_SUPPORTED`@`constraints[i].skin`（`false`/省略合法） |
| 骨名不存在（bones/target/source） | `REF_NOT_FOUND`@对应 path |
| ik.bones 数量非 1..2 | `VALUE_OUT_OF_RANGE`@`constraints[i].bones` |
| 2 骨时 bones[1] 不是 bones[0] 直接子骨 | `VALUE_OUT_OF_RANGE`@`constraints[i].bones[1]` |
| transform.bones 空 / 含重复 / >512 / 非字符串元素 | 空 → `VALUE_OUT_OF_RANGE`@`constraints[i].bones`；重复 → `VALUE_OUT_OF_RANGE`@`...bones[j]`；>512 → `LIMIT_EXCEEDED`@`...bones`；非字符串 → `TYPE_MISMATCH` |
| mix/softness/offsets 越界或类型错 | `VALUE_OUT_OF_RANGE` / `TYPE_MISMATCH`（mix∈[0,1]、softness∈[0,1e6]、rotation/shearY 角度域、x/y ±1e7、scaleX/scaleY ±1000、order ±1e6） |
| 未知字段 | `UNKNOWN_FIELD`@对应 path |
| 动画 `constraints` 时间轴 / `deform` / `drawOrder` / 槽颜色与 inherit 时间轴 | `P2_NOT_SUPPORTED`（P2-B 不含） |

- **旧断言迁移**：P1 的 `SKEL02E`（`constraints` 非空 → `P2_NOT_SUPPORTED`）现在会变成 `MISSING_FIELD`（示例 `{type:"ik", name:"c"}` 缺 bones/target）；请把该负例改为 `type:"physics"` 或未知约束类型（仍 `P2_NOT_SUPPORTED`@`constraints[0].type`；`path` 自 P2-C2 §15 支持，不再可用）。P1 region/多皮肤/网格等旧断言保持。
- P2-B 仍不含：Physics 约束、`skin` 标记骨/约束、约束时间轴、deform/drawOrder/多轨；这些继续 `P2_NOT_SUPPORTED`（或 P2-C/P3 处理）。（`path` 约束自 P2-C2 §15 支持；deform/drawOrder 自 P2-C1 §14 支持。）

---

# P2-C1 扩展时间轴（槽颜色 / inherit / deform / drawOrder）+ Point / BoundingBox 夹具（task-24，2026-12-19）

> 对应任务：task-24（P2-C1-1）。契约以 [docs/CodeWiki/25-skeletal-format-v1.md](../../../../docs/CodeWiki/25-skeletal-format-v1.md) **§14（P2-C1）** 为准；字段/错误码/runtime API 与 runtime-core task-25 定稿一致。**复用 P2-A `hero_mesh.atlas` 三页/区域，不新增 atlas/PNG；未改 `hero*`/`hero_mesh*`/`hero_ik*`**。纯自编；无 Spine 导出/第三方素材。
> 坐标：`skeleton.x=y=0`、`root` 为 identity；下文「世界」= skeleton 空间（不含 NodeWorld/Flip）；角度为度；位置容差建议 `0.05 px`、角度 `1e-3°`、颜色字节精确。

## P2-C1 文件与资源

| 文件 | 角色 | 资源名 | 字节 | SHA-256 |
|---|---|---|---|---|
| `hero_fx.skel` | `.skel` JSON v1（P2-C1：5 槽 / 4 骨 / 动画 `fx`） | `Characters/hero_fx` → SkeletonData | 3286 | `d26b4729dcb09f7738b6b250afd355e0e3cbec9936b76308aae64bac66081dae` |
| `hero_mesh.atlas.skatlas`（复用，未改） | 两页图集 | `Characters/hero_mesh.atlas` → SkeletonAtlas | 535 | `2410933d16fa6aabcbba647fca2166485829c63360a14edf1fc6b516aa5ce5ff` |
| `hero_mesh_tex.png`（复用，未改） | 页 0 纹理 64×32（Linear） | `Characters/hero_mesh_tex` | 183 | `3260b647928c91ba88f492e4ea788c399e7f8851068ccb45d724cabddcde1acb` |
| `hero_mesh_extra_tex.png`（复用，未改） | 页 1 纹理 32×32（Nearest） | `Characters/hero_mesh_extra_tex` | 130 | `35029e7c68f38460744f089c61d7fe0b51e663dce9c88492fe7ee231a12456db` |

- `skeleton.atlas = "Characters/hero_mesh.atlas"`；**不新增 atlas/PNG**。动画只用到既有区域：`body` mesh → page1 `cloak_alt` (0,0,32,32)；`badge` → page0 `badge` (32,0,16,16)；`tag` → page0 `tag` (48,0,8,8)。
- **`RequiredAtlasRegions` = `["cloak_alt", "badge", "tag"]`**（仅 region+mesh；`marker`/`hitbox` 是 point/bbox 的默认 path，**不进** `RequiredAtlasRegions`、不要求图集存在）。
- **计数**：bones=4、slots=5、skins=1（`default`）、attachments=5（1 mesh + 2 region + 1 point + 1 boundingbox）、animations=1（`fx`）、events=0、constraints=0。

## 骨 / 槽 / 附件

**骨（setup；全部 `inherit=normal`）**：`root`（identity）；`anchor`（parent root，x40,y30,rot30°,scaleX1.5,scaleY0.8）；`pivot`（parent anchor，x20,y0,rot10°）；`tip`（parent pivot，x20,y0）。无 shear、无 `skeleton.x/y`。

**槽（setup/draw order = 数组序）**：

| slot index | 名称 | bone | setup attachment | 类型 | 说明 |
|---|---|---|---|---|---|
| 0 | `body` | tip | `body` | mesh | page1 `cloak_alt`；4v/2t（会被 deform） |
| 1 | `badge` | tip | `badge` | region | 16×16，center(10,0)，page0 |
| 2 | `tag` | root | `tag` | region | 8×8，center(0,0)，page0 |
| 3 | `fx_point` | tip | `marker` | point | x10,y−4,rotation15°；渲染跳过 |
| 4 | `fx_hit` | tip | `hitbox` | boundingbox | 4 点，tip 局部；渲染跳过 |

**附件（default skin）**：

| slot | key | type | 字段 |
|---|---|---|---|
| `body` | `body` | mesh | `path:"cloak_alt"`；`uvs:[0,0, 1,0, 1,1, 0,1]`；`triangles:[0,1,2, 0,2,3]`；`vertices:[(-8,-8),(8,-8),(8,8),(-8,8)]`（tip 局部，unweighted；`weighted` 省略）；color 省略=白 |
| `badge` | `badge` | region | `path:"badge"`；x10,y0,w16,h16；color 省略=白；UV = page0 `badge` 区域 TL(.5,0) TR(.75,0) BR(.75,.5) BL(.5,.5)；世界角点局部 (2,−8),(18,−8),(18,8),(2,8) |
| `tag` | `tag` | region | `path:"tag"`；x0,y0,w8,h8；color 省略=白；UV = page0 `tag` 区域 TL(.75,0) TR(.875,0) BR(.875,.25) BL(.75,.25)；世界 [−4,4]×[−4,4] |
| `fx_point` | `marker` | point | x10,y−4,rotation15°（path 省略→`marker`；仅存储，不进 RequiredAtlasRegions）；color 白 |
| `fx_hit` | `hitbox` | boundingbox | `vertices:[(-8,-8),(8,-8),(8,8),(-8,8)]`（tip 局部，4 点）；path 省略→`hitbox`；color 白 |

- 槽颜色 setup 全部 `ffffffff`（省略）；动画颜色时间轴覆盖。`Slot.Attachment`（旧 P1 视图）对 mesh/point/bbox 为 null；请用 `Slot.CurrentAttachment` / `Slot.Mesh` / `Slot.Point` / `Slot.BoundingBox`。

## 动画 `fx`（duration = 1.0 s）

| 时间轴 | 关键帧 | 规则 |
|---|---|---|
| `slots.badge.rgba` | t0 `[1,0,0,1]` → t.5 `[0,1,0,1]` → t1 `[0,0,1,1]`（linear，3 帧） | 绝对 RGBA；t≤首帧取首值、t≥末帧取末值 |
| `slots.tag.rgb` | t0 `[1,0,0]` → t.5 `[0,1,0]` → t1 `[0,0,1]`（linear，3 帧） | 仅改 RGB；A 保持当前/setup |
| `slots.tag.alpha` | t0 `1` → t.5 `0.5` → t1 `1`（linear，3 帧） | 仅改 A；与 rgb 同 slot 共存 |
| `bones.pivot.inherit` | t0 `normal` → t.5 `noScale` → t1 `normal`（3 帧，**无 curve**） | 离散：t<首帧→setup `normal`；否则最新 time≤t |
| `deform`（`slot:"body"`, `attachment:"body"`） | keys t0 zeros `[0,0,0,0,0,0,0,0]` → t.5 `[4,0,4,0,0,6,0,6]` → t1 zeros（linear，3 帧） | 2V=8；t<首帧→全 0；段内统一 progress；加到 tip 局部坐标后再蒙皮 |
| `drawOrder` | t0 `{}`（无 offsets）→ t.5 `offsets:[{slot:"body",offset:2},{slot:"tag",offset:-2}]` → t1 `{}`（3 帧，无 curve） | 离散；t<首帧→setup；无 offsets→setup；以 setup 序为基准 |

- **时间轴计数**：`SlotColorTimelineCount=3`（rgba/rgb/alpha 各 1）、`InheritTimelineCount=1`、`DeformTimelineCount=1`、`DrawOrderTimelineCount=1`；`Timelines.Count=6`；`KeyframeCount=18`（每个关键帧计 1；rgba/rgb 同 1 帧）；`BoneTimelineCount=0`、`AttachmentTimelineCount=0`、`EventTimeline=null`；`Duration=1.0`。
- 颜色字节换算（冻结）：`byte = floor(clamp(v,0,1)*255 + 0.5)`（0.5→128，0.75→191，0.25→64）。
- 所有 channel 的 `time` 严格递增；`curve` 规则同 P1（linear/`"stepped"`/Bezier[4]；末帧不得带 curve）；新时间轴时长计入 `Duration`。

## 时间点期望总表（t = 0 / 0.25 / 0.5 / 0.75 / 1.0）

| t | `pivot.Inherit` | `tip` 世界（pos; rW°; sx; sy） | `badge` 槽颜色 RGBA | `tag` 槽颜色 RGBA | deform offsets (body) | `DrawOrder` 名称序 |
|---|---|---|---|---|---|---|
| 0 | `normal` | (90.1776, 62.1783); 35.3724; 1.483729; 0.829788 | (255,0,0,255) | (255,0,0,255) | zeros | `[body,badge,tag,fx_point,fx_hit]` |
| 0.25 | `normal` | 同上 | (128,128,0,255) | (128,128,0,191) | `[2,0,2,0,0,3,0,3]` | setup 同上 |
| 0.5 | `noScale` | (80.0307, 59.2337); 45.3724; 1.0; 1.0 | (0,255,0,255) | (0,255,0,128) | `[4,0,4,0,0,6,0,6]` | **`[tag,badge,body,fx_point,fx_hit]`** |
| 0.75 | `noScale` | 同上 | (0,128,128,255) | (0,128,128,191) | `[2,0,2,0,0,3,0,3]` | swapped 同上 |
| 1.0 | `normal` | (90.1776, 62.1783); 35.3724; 1.483729; 0.829788 | (0,0,255,255) | (0,0,255,255) | zeros | setup |

- **pivot 世界**：normal → pos (65.9808, 45.0000)，rW 35.3724°，sxW 1.483729，syW 0.829788；noScale → pos (65.9808, 45.0000)，rW 45.3724°，sxW 1.0，syW 1.0。**tip 世界**见上（tip 位置随 pivot 世界旋转+局部 x=20 变化：normal (90.1776,62.1783) vs noScale (80.0307,59.2337)）。
- `tip`/`pivot` 世界矩阵（行向量；列 `M11,M12,M21,M22,M31,M32`）：normal `pivot` `(1.209844, 0.858913, -0.619499, 0.552059, 65.980762, 45)`、`tip` `(1.209844, 0.858913, -0.619499, 0.552059, 90.177633, 62.178256)`；noScale `pivot` `(0.702497, 0.711687, -0.711687, 0.702497, 65.980762, 45)`、`tip` `(0.702497, 0.711687, -0.711687, 0.702497, 80.030692, 59.233744)`。

## Deform 期望（`body` mesh；unweighted，tip 局部）

公式：`local_i = (x_i + dx_i, y_i + dy_i)` → `world_i = tip.World.TransformPoint(local_i)`；`(dx_i,dy_i)` 为 `EvaluateOffsets(t)` 的 `[2i],[2i+1]`；t<首帧→全 0，t≥末帧→末值，段内统一 progress 线性/stepped/Bezier。

| t | offsets (v0..v3 各 dx,dy) | body 世界顶点 v0,v1,v2,v3 |
|---|---|---|
| 0 | 0,0,0,0,0,0,0,0 | (85.4549,50.8905), (104.8124,64.6331), (94.9004,73.4660), (75.5429,59.7234) |
| 0.25 | 2,0, 2,0, 0,3, 0,3 | (87.8746,52.6083), (107.2321,66.3509), (93.0419,75.1222), (73.6844,61.3796) |
| 0.5 | 4,0, 4,0, 0,6, 0,6 | (82.9142,50.7670), (94.1541,62.1540), (75.6870,74.7622), (64.4471,63.3752) |
| 0.75 | 2,0, 2,0, 0,3, 0,3 | (81.5092,49.3436), (92.7492,60.7306), (77.8221,72.6547), (66.5822,61.2677) |
| 1.0 | zeros | 同 t=0 |

- t=0.25 时 tip=normal 且 offsets 半值；t=0.5 时 tip=noScale 且 offsets 全值；t=0.75 时 tip=noScale 且 offsets 半值 → 上表同时体现 inherit 与 deform 的耦合。
- `Skeleton.GetDeformOffsets(bodySlotIndex, "body")`：t=0.25 返回 `[2,0,2,0,0,3,0,3]`；t=0.5 返回 `[4,0,4,0,0,6,0,6]`；t=0/1 为 null（无偏移/清零后）；`ActiveDeformCount`：t=0 → 0、t=0.25/0.5/0.75 → 1、t=1 → 0（按 `Skeleton.ActiveDeformCount` 定义：当前非零条目数；t=.25 offsets 非零故为 1）。
- 仅目标 `(slot:"body", attachment:"body")` 生效；`badge`/`tag` 世界顶点不因 deform 变化。`SetToSetupPose` 清空 deform（Get=null，Count=0）。

## 其余世界期望（badge / tag / point / bbox）

**badge（region 16×16 center(10,0)，tip 局部四角 (2,−8),(18,−8),(18,8),(2,8)）**：世界 = tip.World × 局部；normal 与 noScale：

| tip 态 | v0 | v1 | v2 | v3 |
|---|---|---|---|---|
| normal（t=0,.25,1） | (97.5533,59.4796) | (116.9108,73.2222) | (106.9988,82.0552) | (87.6413,68.3126) |
| noScale（t=.5,.75） | (87.1292,55.0371) | (98.3691,66.4241) | (86.9821,77.6641) | (75.7422,66.2771) |

**tag（root；8×8 center(0,0)）**：世界四角固定 `(-4,-4), (4,-4), (4,4), (-4,4)`；颜色随时间轴变（见总表）。

**point `marker`（slot fx_point；x10,y−4,rotation15°；tip 骨）**：`ToWorld(slot) = tip.World.TransformPoint(10,−4)`；`WorldRotation(slot) = tip.WorldRotation + 15°`（tip.WorldRotation = atan2(M12,M11)）。

| tip 态 | `ToWorld`（pos） | `WorldRotation` |
|---|---|---|
| normal（t=0,.25,1） | (104.7541, 68.5591) | **50.3724°**（35.3724+15） |
| noScale（t=.5,.75） | (89.9024, 63.5406) | **60.3724°**（45.3724+15） |

**boundingbox `hitbox`（slot fx_hit；tip 局部 4 点 (−8,−8),(8,−8),(8,8),(−8,8)）**：`WorldVertices(slot)` = tip.World × 各点：

| tip 态 | v0 | v1 | v2 | v3 |
|---|---|---|---|---|
| normal（t=0,.25,1） | (85.4549,50.8905) | (104.8124,64.6331) | (94.9004,73.4660) | (75.5429,59.7234) |
| noScale（t=.5,.75） | (80.1042,47.9203) | (91.3442,59.3073) | (79.9572,70.5472) | (68.7172,59.1602) |

- `fx_point`/`fx_hit` 保持当前附件（未设 attachment 时间轴）；`Slot.CurrentAttachment` 分别为 `PointAttachment`/`BoundingBoxAttachment`，`Slot.Attachment=null`，`Slot.Point`/`Slot.BoundingBox` 非空；`Skeleton.ComputeWorldVertices(3, span)`（point）返回 **false**；`Skeleton.ComputeWorldVertices(4, span≥4)`（bbox）返回 **true** 并写 4 个世界点。

## DrawOrder 算法与期望

`Skeleton.Slots` 保持 setup 索引序；`Skeleton.DrawOrder` 为当前绘制顺序；`Apply(skeleton)` 先 `SetToSetupPose()`（Reset setup），再按 `drawOrder` 时间轴：t<首帧或最新 key 无 `offsets` → setup 顺序；有 offsets 时 **以 setup 顺序为副本**，按数组序逐项：`i = order.IndexOf(slot); order.RemoveAt(i); order.Insert(clamp(i+offset, 0, order.Count−1), slot)`（remove 后 Count = n−1）。

**t=0.5 的 key（`offset` 数组序：body +2，tag −2）**：
1. start `[body, badge, tag, fx_point, fx_hit]`；
2. `body` 当前 idx=0 → remove `[badge,tag,fx_point,fx_hit]` → insert clamp(0+2,0,3)=2 → `[badge,tag,body,fx_point,fx_hit]`；
3. `tag` 当前 idx=1 → remove `[badge,body,fx_point,fx_hit]` → insert clamp(1−2,0,3)=0 → **`[tag,badge,body,fx_point,fx_hit]`**。

- t=0 / 0.25：key t0 无 offsets → setup `[body,badge,tag,fx_point,fx_hit]`；t=0.5 / 0.75：`[tag,badge,body,fx_point,fx_hit]`；t=1：key t1 无 offsets → setup。
- `Skeleton.DrawOrder` 元素是 `Slot` 实例；`Skeleton.Slots` 不变；`ResetDrawOrder()`/`SetToSetupPose()` 恢复 setup；`DrawOrder` 不参与骨骼世界/约束。

## 渲染数据 / 分段期望（只读姿态；point/bbox 跳过）

渲染 builder 按 `DrawOrder` 遍历，且仅 `CurrentAttachment is MeshAttachment` / `RegionAttachment` 出 item；`fx_point`/`fx_hit` 不产生 item、不抛错、不计入统计。Tint=白、Opacity=1、Filter=Inherit、NodeWorld=Identity、无 Flip：

> `SkeletalDrawItem.RegionName` 是 atlas 区域名：body mesh 项显示为 **`cloak_alt`**（不是 `body`）；badge 项 `badge`；tag 项 `tag`。项顺序按 `DrawOrder`；`fx_point`/`fx_hit` 无 item。

| t | Draw items（按 DrawOrder；page/采样器） | Vertices | Triangles | Indices | Segments |
|---|---|---|---|---|---|
| 0 / 0.25 / 1 | ① body: mesh 4v/2t page1 `PointClamp` ② badge: region 4v/2t page0 `LinearClamp` ③ tag: region 4v/2t page0 `LinearClamp` | 12 | 6 | 18 | **2**：page1 4v/6idx → page0 8v/12idx |
| 0.5 / 0.75 | ① tag: region 4v/2t page0 `LinearClamp` ② badge: region 4v/2t page0 `LinearClamp` ③ body: mesh 4v/2t page1 `PointClamp` | 12 | 6 | 18 | **2**：page0 8v/12idx → page1 4v/6idx |

- page1 页 filter=Nearest → `PointClamp`；page0 filter=Linear → `LinearClamp`（组件的 `Filter=Inherit`）。`tag` 与 `badge` 同页同采样同 Normal → 相邻合并为 1 段；`body` 在另一页（且采样不同）→ 独立段。t=.5/.75 的 DrawOrder 把 page0 两区域排到 page1 mesh 之前 → 段顺序变化、顶点/索引顺序变化。
- **UV**：body（page1 Full）`[0,0],[1,0],[1,1],[0,1]`；badge `[.5,0],[.75,0],[.75,.5],[.5,.5]`；tag `[.75,0],[.875,0],[.875,.25],[.75,.25]`。UV 不随 deform 变化。
- **顶点顺序**：t0 顺序 `[body.v0..v3, badge.TL,TR,BR,BL, tag.TL,TR,BR,BL]`；t=.5 顺序 `[tag.TL..BL, badge.TL..BL, body.v0..v3]`。
- **段内索引**（P1 `localBase` 语义，相对段 `VertexStart`）：t0：段0 page1 为 body `[0,1,2,0,2,3]`；段1 page0 为 badge（局部 0..3）`[0,1,2,0,2,3]` + tag（局部 4..7）`[4,5,6,4,6,7]`。t=.5：段0 page0 为 tag `[0,1,2,0,2,3]` + badge `[4,5,6,4,6,7]`；段1 page1 为 body `[0,1,2,0,2,3]`。若实现用绝对索引，以顶点/三角形内容一致为准。
- **顶点色**（attachment 白 × slot 色 × Tint 白 × Opacity 1）：body 恒 `ffffffff`；badge = 上表 `badge` 槽颜色字节；tag = 上表 `tag` 槽颜色字节（如 t=.5：tag 顶点色 `(0,255,0,128)`、badge `(0,255,0,255)`、body 白）。
- 夹具无 attachments 时间轴；point/bbox 始终当前，故任何 t 下渲染统计固定 3 items / 12v / 6t / 18idx / 2 段（顶点位置与颜色随 t/deform/inherit 变）。
- **运行时实测（diagram probe，`.temp/skeletal-p2c/probe`，引用当前 Skeletal 工程）**：解析成功；`RequiredAtlasRegions=cloak_alt,badge,tag`；计数 `duration=1.0, timelines=6, keys=18, slotColor=3, inherit=1, deform=1, drawOrder=1, bone=0, att=0`；附件类型 body=Mesh/badge=Region/tag=Region/fx_point=Point/fx_hit=BBox；t=0/.25/.5/.75/1 的 `pivot.Inherit`、tip 世界、badge/tag 颜色字节、deform offsets、DrawOrder、point/bbox、body/badge/tag 世界顶点均与上表一致（float 末位差如 92.7491 vs 92.7492、68.3125 vs 68.3126，均在容差内）；`Skeleton.ComputeWorldVertices` bbox→true、point→false；`ClearTrack+Apply` → setup（normal/setup 顺序/ActiveDeform=0/白）；render builder 实测：t0/.25/1 items `[cloak_alt(p1 PointClamp mesh), badge(p0 LinearClamp), tag(p0 LinearClamp)]`，段 `[p1 v0+4 i0+6; p0 v4+8 i6+12]`；t.5/.75 items `[tag(p0), badge(p0), cloak_alt(p1 mesh)]`，段 `[p0 v0+8 i0+12; p1 v8+4 i12+6]`，索引序列与上节一致。

## Setup 复位 / 时间轴边界

- `SetToSetupPose()`：`Bone.Inherit` 回 `Data.Inherit`（此处 `normal`）、`DrawOrder` 回 setup 顺序、deform 清空（`GetDeformOffsets=null`、`ActiveDeformCount=0`）、槽颜色回 setup 白；骨骼局部回 setup。之后 `UpdateWorldTransform()` 得到 setup 世界（pivot/tip 为 normal 表值）。`SetToSetupPose` 不改 `ActiveSkin`。
- `t<首帧`：颜色/deform？颜色连续时间轴按 P1 约定 t≤首帧取首值；deform 特例 **t<首帧 → 全 0**；inherit/drawOrder 离散 **t<首帧 → setup**。本夹具首帧均为 t=0，故 `Apply` 的 t 被夹到 ≥0 时不涉及 t<0。
- 动画 `fx` 非循环播放到 t=1.0（`TrackTime` 夹到 duration）：inherit 回 normal、deform zeros、drawOrder setup、颜色蓝；`ClearTrack`/空状态 `Apply` → 先 `SetToSetupPose` → 全部 setup。
- `drawOrder` offset 越界由 clamp 处理（不报错）；`offsets` 省略/`[]` = setup；`offsets:null` → `TYPE_MISMATCH`（不要写 null）；`curve` 不允许（`UNKNOWN_FIELD`）。

## 校验 / 错误码（P2-C1；详见 25A §14.4）

| 情况 | 错误码 @ path |
|---|---|
| 同 slot 同动画 `rgba` 与 `rgb`/`alpha` 混用 | `DUPLICATE_CHANNEL`@`animations.<a>.slots.<slot>` |
| `rgb2`/`rgba2` 槽时间轴（P2-C1 视角） | 当时 `P2_NOT_SUPPORTED`@`animations.<a>.slots.<slot>.rgb2|rgba2`；**P3a-1 §16 起合法**（写 `Slot.DarkColor`，见 §16 与 README P3a-1 节） |
| 槽颜色值非数组/分量数错/元素非数字 | `TYPE_MISMATCH`@`...value`；分量越界 `[0,1]` → `VALUE_OUT_OF_RANGE`；非有限 → `NON_FINITE_NUMBER` |
| `inherit` value 非法字符串 / 非字符串；带 curve | `VALUE_OUT_OF_RANGE`@`...inherit[k].value` / `TYPE_MISMATCH`；`UNKNOWN_FIELD`（curve） |
| `deform` 的 slot 不存在 / default skin 无该 attachment / 非 mesh | `REF_NOT_FOUND`@`...deform[i].slot` / `REF_NOT_FOUND`@`...deform[i].attachment` / `TYPE_MISMATCH`@`...deform[i].attachment` |
| `deform` 同 (slot,attachment) 重复条目 | `DUPLICATE_CHANNEL`@`...deform[i].attachment` |
| `deform` value 长度 ≠ 2V / 元素越界 / 非有限 | `VALUE_OUT_OF_RANGE`@`...deform[i].keys[k].value` / `VALUE_OUT_OF_RANGE`（±1e7 外）/ `NON_FINITE_NUMBER` |
| `deform` keys 缺失/非数组、空 keys | 缺失 → `MISSING_FIELD`；`[]` 合法（无时间轴，仍校验目标） |
| `drawOrder` offsets 中 slot 不存在 / 同 key 重复 / offset 非整数 / Int32 外 | `REF_NOT_FOUND`@`...offsets[j].slot` / `DUPLICATE_NAME`@`...offsets[j].slot` / `TYPE_MISMATCH` / `VALUE_OUT_OF_RANGE` |
| `drawOrder` 项缺 slot/offset；未知字段/curve；offsets:null | `MISSING_FIELD` / `UNKNOWN_FIELD` / `TYPE_MISMATCH` |
| `point` 未知字段；x/y/rotation 类型/值域 | `UNKNOWN_FIELD` / `TYPE_MISMATCH` / `VALUE_OUT_OF_RANGE` |
| `boundingbox` vertices 长度 <3 / >65535；元素非对象/缺 x,y/非数字/越界/多余键 | `VALUE_OUT_OF_RANGE`@`...vertices` / `LIMIT_EXCEEDED`；`TYPE_MISMATCH`/`MISSING_FIELD`/`VALUE_OUT_OF_RANGE`/`UNKNOWN_FIELD` |
| 通用：time 非递增 / 末帧带 curve / 曲线非法 / 缺 time/value | `TIME_NOT_INCREASING` / `CURVE_ON_LAST_KEY` / `CURVE_INVALID` / `MISSING_FIELD` |
| 动画 `constraints` 时间轴；`physics` 约束；`linkedmesh`/`clipping` 附件；`skin:true`（`path` 自 P2-C2 §15 支持；`rgb2`/`rgba2`/`dark`/非 normal 混合自 P3a-1 §16 支持） | `P2_NOT_SUPPORTED` |

- **旧断言迁移（重要）**：`SKEL02F` 原用 `type:"point"` 验证 `P2_NOT_SUPPORTED` —— P2-C1 起 **point/bbox 合法**，P2-C2 §15 起 **path 也合法**；请只用 **`linkedmesh` 或 `clipping`**（`P2_NOT_SUPPORTED@...type`）。P1/P2-A/P2-B 其它旧断言保持。
- P2-C1 **不含**：`linkedmesh`/`clipping` 附件、约束时间轴（`animations.<a>.constraints`）、`physics` 约束、多轨混合、`skin` 标记；仍 `P2_NOT_SUPPORTED`。（`path` 附件/约束自 P2-C2 §15 支持；`rgb2`/`rgba2`/`dark`/非 normal 混合自 P3a-1 §16 支持。）

---

# P2-C2 PathAttachment + Path 约束 夹具（task-33，2026-12-19）

> 对应任务：task-33（P2-C2-2）。契约以 [docs/CodeWiki/25-skeletal-format-v1.md](../../../../docs/CodeWiki/25-skeletal-format-v1.md) **§15（P2-C2）** 为准；算法/错误码/API 与 runtime-core final Path 口径一致（K=16 弦长表、Sample 全弧长、constantSpeed 仅 percent 起点、spacing 四模式、rotate tangent/chain/chainScale、mixes 线性）。**新增 `hero_path.skel`；未改 hero*/hero_mesh*/hero_ik*/hero_fx*，无新 atlas/PNG**。纯自编；无 Spine 导出/第三方素材。
> 坐标：`skeleton.x=y=0`、`root` identity；下文世界=skeleton 空间。位置容差建议 `0.05 px`，角度 `1e-3°`。

## P2-C2 文件与资源

| 文件 | 角色 | 资源名 | 字节 | SHA-256 |
|---|---|---|---|---|
| `hero_path.skel` | `.skel` JSON v1（4 骨 / 2 槽 / 2 path 附件 / 1 path 约束） | `Characters/hero_path` | 1742 | `01e0e7e5a5d3862d8f09c79f681b81aaa4b06aeaf756b0442ae947aa0e03a955` |

- `skeleton.atlas = "Characters/hero.atlas"`（仅占位，夹具不使用任何图集区域）；**`RequiredAtlasRegions = []`**（path 附件的 key/path 不进 RequiredAtlasRegions）。不新增 atlas/PNG；未改旧夹具。
- **计数**：bones=4、slots=2、skins=1（`default`）、attachments=2（均 `path`）、constraints=1（`path`）、animations=0、events=0；`ConstraintCount=1`，`SortedConstraints`=`[path_main]`。
- **渲染**：两个槽的当前附件均为 PathAttachment → 渲染 builder 跳过（DrawItems=0、V=0、T=0、S=0）；`Skeleton.ComputeWorldVertices` 对 path 槽返回 true 并写世界控制点（dest≥7）；`Slot.Path` 非空、旧 `Slot.Attachment`/`Slot.Mesh` null。

## 骨 / 槽 / 附件 / 约束

**骨（全部 parent root；兄弟骨；setup x=0,y=0,rotation=0,scale=1,length=20）**：`root`（identity）；`b0`、`b1`、`b2`（有序链 `[b0,b1,b2]`）。兄弟关系使旋转/缩放不移动其他骨 → 最终骨世界原点 = 路径点 `P_i`。

**槽（setup 序）**：index0 `track`（bone root，attachment `track`）；index1 `track_closed`（bone root，attachment `track_closed`）。均为 path（不渲染）。

**附件（default skin）**：

| 槽 | key | type | 字段 |
|---|---|---|---|
| `track` | `track` | path | open 2 段 7 点：`(0,0),(20,40),(60,40),(80,0),(95,5),(115,25),(140,40)`；closed/constantSpeed 省略=false；color 省略=白；path 省略→`track` |
| `track_closed` | `track_closed` | path | **closed 2 段 7 点**：`(0,0),(0,−30),(90,−30),(90,0),(90,30),(0,30),(0,0)`（末==首）；`closed:true`；constantSpeed=false；color 白 |

**约束**（文件序=求解序）：`path_main`：type `path`，order 0，`bones:[b0,b1,b2]`，`target:"track"`；`positionMode:"percent"`，`spacingMode:"length"`，`rotateMode:"tangent"`；`rotation:0`，`position:0`，`spacing:24`，`rotateMix:1`，`translateMix:1`；skin 省略。target `track` 的 setup 附件 `track` 是 default skin 的 PathAttachment（加载校验通过）。

## 路径几何与 K=16 弧长表（冻结）

公式：第 i 段控制点 `P0=C[3i], P1=C[3i+1], P2=C[3i+2], P3=C[3i+3]`；`K=16`，`u_j=j/16`，`acc[j]=acc[j−1]+|B(u_j)−B(u_{j−1})|`；`segLen=acc[16]`；`cum[i]=Σ_{<i}segLen`；`L=cum[N]`；`Sample(s)` 全程按**弧长**：open clamp `[0,L]`、closed wrap `[0,L)`；定位段→弧长表线性插值 `t`→`u=(j+t)/16`→`B(u)`、`T=normalize(B′(u))`（`|B′|<1e-6` 回退 `normalize(P3−P0)`）。

**`track`（open，N=2）**：段 0 `P0(0,0),C1(20,40),C2(60,40),P3(80,0)`；段 1 `P0(80,0),C1(95,5),C2(115,25),P3(140,40)`。
- 段 0 `acc[0..16]` = `[0, 8.0769, 15.5842, 22.5856, 29.1500, 35.3527, 41.2756, 47.0074, 52.6422, 58.2769, 64.0088, 69.9317, 76.1343, 82.6988, 89.7002, 97.2075, 105.2844]`
- 段 1 `acc[0..16]` = `[0, 3.0776, 6.3907, 9.9425, 13.7286, 17.7399, 21.9637, 26.3850, 30.9876, 35.7542, 40.6673, 45.7093, 50.8630, 56.1117, 61.4398, 66.8326, 72.2770]`
- **segLen = [105.284367, 72.277032]；cum = [0, 105.284367]；L = 177.561398**。

**`track_closed`（closed，N=2）**：段 0 `(0,0),(0,−30),(90,−30),(90,0)`；段 1 `(90,0),(90,30),(0,30),(0,0)`。
- 两段 `acc[0..16]` 相同 = `[0, 5.3694, 10.7590, 16.6458, 23.2149, 30.4573, 38.2604, 46.4584, 54.8594, 63.2603, 71.4583, 79.2614, 86.5038, 93.0729, 98.9598, 104.3493, 109.7187]`
- **segLen = [109.718717, 109.718717]；cum = [0, 109.718717]；L = 219.437434**。

### `track` 采样表（s → P、T、切线角、seg、u）

| s | P | T（单位） | 切线角° | seg / u |
|---|---|---|---|---|
| 0 | (0.0000, 0.0000) | (0.447214, 0.894427) | 63.4349 | 0 / 0.00000 |
| 24 | (14.1566, 19.2695) | (0.741312, 0.671161) | 42.1567 | 0 / 0.20097 |
| 48 | (35.3713, 29.6818) | (0.990639, 0.136505) | 7.8457 | 0 / 0.44851 |
| 64 | (51.1634, 28.1279) | (0.946728, −0.322033) | −18.7859 | 0 / 0.62490 |
| 96 | (75.3463, 8.0746) | (0.552917, −0.833237) | −56.4327 | 0 / 0.92745 |
| 105.284367 | (80.0000, 0.0000) | (0.948683, 0.316228) | 18.4349 | 1 / 0.00000 |
| 120 | (92.9984, 6.7761) | (0.836753, 0.547581) | 33.2012 | 1 / 0.26538 |
| 140 | (109.2188, 18.4832) | (0.798606, 0.601855) | 37.0029 | 1 / 0.54888 |
| 160 | (125.3157, 30.3595) | (0.816939, 0.576724) | 35.2205 | 1 / 0.79588 |
| 177.561398 | (140.0000, 40.0000) | (0.857493, 0.514496) | 30.9638 | 1 / 1.00000 |

> 段 0 末（s=105.284367）与段 1 首（同 s）点相同 (80,0) 但切线不同（段 0 终点切线角 −63.4349°；段 1 起点 18.4349°）——采样定位「最大 i 使 cum[i]≤s」→ s 在段边界的切线取**段 1**。

### `track_closed` 采样表

| s（wrap 后） | P | 切线角° | 备注 |
|---|---|---|---|
| 0 | (0.0000, 0.0000) | −90.0000 | |
| 24 | (14.7546, −17.1758) | −23.0171 | |
| 48 | (38.1347, −22.2656) | −3.9334 | |
| 109.718717 | (90.0000, 0.0000) | 90.0000 | 段 1 起点 |
| 219.437434 | (0.0000, 0.0000) | −90.0000 | wrap 到 0 |
| 201.477798 | (9.3600, 14.4000) | −147.9946 | |
| 225.477798 | (1.2711, −5.8807) | −65.4791 | = s 6.040364 |
| 249.477798 | (20.4579, −19.2133) | −16.6143 | = s 30.040364 |

### `PctToArc(p)`（positionMode=percent；constantSpeed 只影响此处）

- `constantSpeed=true`：open `p=clamp(p,0,1)` → `s=p*L`；closed `p wrap [0,1)` → `s=p*L`。
- `constantSpeed=false`：按 Bezier 参数：`q=p*N`（open 先 `p=clamp`，`p=1→L`；closed `q wrap [0,N)`）→ `seg=min(floor(q),N−1)`，`u=q−seg` → `s=cum[seg]+acc[seg] 表在 u*16 处线性插值`。

| p | `track` cs=false | `track` cs=true | `track_closed` cs=false |
|---|---|---|---|
| 0 | 0 | 0 | 0 |
| 0.10 | 23.898501 | 17.756140 | 17.959635 |
| 0.20 | 43.568324 | 35.512280 | — |
| 0.25 | **52.642183** | **44.390350** | 54.859358 |
| 0.30 | 61.716043 | 53.268420 | — |
| 0.50 | 105.284367 | 88.780699 | 109.718717 |
| 0.75 | 136.271926 | 133.171049 | 164.578075 |
| 0.90 | — | — | 201.477798 |
| 1.00 | 177.561398 | 177.561398 | 0（wrap） |

## 基准结果：`path_main`（percent / length / tangent；position 0；spacing 24；mixes 1）

`s0=PctToArc(0)=0`；`Offset=[0,24,48]`（length：i×spacing）→ `s=[0,24,48]`。平移：初始骨世界原点=(0,0) → 新世界=P_i（translateMix=1；parent root identity → 局部 X/Y=P_i）。旋转：世界角=切线角（tangent；parent root identity）→ 局部 Rotation=切线角（初始 0；mix=1）。

| 骨 | s | 局部 X,Y（=世界 pos） | world rW° | 局部 Rotation° | ScaleX, ScaleY |
|---|---|---|---|---|---|
| b0 | 0 | (0.0000, 0.0000) | 63.4349 | 63.4349 | 1, 1 |
| b1 | 24 | (14.1566, 19.2695) | 42.1567 | 42.1567 | 1, 1 |
| b2 | 48 | (35.3713, 29.6818) | 7.8457 | 7.8457 | 1, 1 |

- 不变量：三骨世界原点 ≡ `P_i=Samples(s_i)`；旋转 ≡ 对应切线角；`translateMix=rotateMix=1` 时 base 两次 `UpdateWorldTransform` 幂等（第二次已在路径/角度上）；每次 Update `PoseVersion` 只 +1。
- 初始 setup（未约束）三骨 local/world 均 (0,0),rot 0；`SetToSetupPose` 后回到该 setup，下一次 `UpdateWorldTransform` 重新求解回上表。

## 变体期望（从 setup 单次求解；inline 替换 hero_path 后 `UpdateWorldTransform`；不重复叠加）

所有变体未覆盖字段同 `path_main`（target=`track`，percent/length/tangent，position0，spacing24，旋转0，mixes1）。`P_i` 与角度单位同前。

### A. positionMode（`position=10` / `position=0.25`）

| 变体 | s_i | 骨世界 pos (=local X,Y) | world rW°/Rotation° |
|---|---|---|---|
| fixed，position=10，spacing=24（length） | [10, 34, 58] | (5.0611,8.6816) / (22.2237,25.1456) / (45.3401,29.5762) | 55.8252 / 29.5500 / −9.0470 |
| percent，position=0.25，cs=false | [52.642183, 76.642183, 100.642183] | (40.0000,30.0000) / (62.2732,22.2071) / (77.7691,4.1558) | 0.0000 / −36.6485 / −60.0574 |
| percent，position=0.25，**constantSpeed=true** | [44.390350, 68.390350, 92.390350] | (31.8369,29.0055) / (55.2104,26.4814) / (73.2553,11.0491) | 13.7921 / −25.4174 / −53.3160 |

- 固定 `position=10` 是绝对弧长（px）：s0=10；`percent` 用 `PctToArc(position)`。`constantSpeed` 只影响 percent 起点；fixed 下无效果。

### B. spacingMode（target track，percent，position 0，tangent；mixes 1）

| spacingMode / spacing | s_i | 骨世界 pos | world rW°/Rotation° |
|---|---|---|---|
| `fixed`（spacing 被忽略） | [0, 59.187133, 118.374266]（i×L/3） | (0,0) / (46.5030,29.3706) / (91.6356,5.8975) | 63.4349 / −11.0062 / 32.3953 |
| `percent`，spacing=0.2 | [0, 35.512280, 71.024559]（i×0.2×L） | (0,0) / (23.5332,25.8567) / (57.5532,25.2711) | 63.4349 / 27.4483 / −29.1931 |
| `proportional`，spacing=1.0 | [0, 20, 40]（spacing×Σ_{k<i}len_k，len=20） | (0,0) / (11.3093,16.4862) / (27.6447,27.6994) | 63.4349 / 46.4786 / 20.7524 |
| `length`，spacing=24（base） | [0, 24, 48] | (0,0) / (14.1566,19.2695) / (35.3713,29.6818) | 63.4349 / 42.1567 / 7.8457 |

- `fixed` 为 `i*(L/B)`，忽略 Spacing；`percent` 为 `i*Spacing*L`；`proportional` 的 `len_k=Data.Length×|World X axis|`（约束开始前快照；本夹具=20/20/20；注意 spacing=1.0 时 offsets 0/20/40）。

### C. rotateMode（base s=[0,24,48]；mixes 1）

| rotateMode | b0 Rotation°/sx | b1 Rotation°/sx | b2 Rotation°/sx |
|---|---|---|---|
| `tangent`（base） | 63.4349 / 1 | 42.1567 / 1 | 7.8457 / 1 |
| `chain` | **53.6966** / 1（angle(P1−P0)） | **26.1422** / 1（angle(P2−P1)） | 7.8457 / 1（末骨用 tangent） |
| `chainScale` | 53.6966 / **1.195534** | 26.1422 / **1.181613** | 7.8457 / 1 |

- `chain`/`chainScale`：i<B−1 用 `angle(P_{i+1}−P_i)`（本夹具 d01=23.910685、d12=23.632253）；末骨 b2 用 `angle(T_2)`。`chainScale`：`factor=d/curLen`（curLen=20×1=20；调整前世界）→ `ScaleX*=1+(factor−1)*rotateMix` → b0=1.195534（23.910685/20）、b1=1.181613（23.632253/20）；末骨不缩放。位置仍 P_i。

### D. rotateMix / translateMix（base modes；target track；s=[0,24,48]）

| translateMix | rotateMix | 骨世界 pos / world rot°（b0 ; b1 ; b2）；sx |
|---|---|---|
| 1 | 1 | base：(0,0)&63.4349 ; (14.1566,19.2695)&42.1567 ; (35.3713,29.6818)&7.8457；sx=1,1,1 |
| 1 | 0 | pos=P；rot=0,0,0；sx=1,1,1（只平移） |
| 0 | 1 | pos=(0,0),(0,0),(0,0)；rot=63.4349,42.1567,7.8457；sx=1,1,1（只旋转） |
| 0.5 | 0.5 | (0,0)&31.7175 ; (7.0783,9.6347)&21.0783 ; (17.6857,14.8409)&3.9228；sx=1,1,1 |
| 1 | 0.5 | (0,0)&31.7175 ; (14.1566,19.2695)&21.0783 ; (35.3713,29.6818)&3.9228；sx=1,1,1 |
| 0.5 | 1 | (0,0)&63.4349 ; (7.0783,9.6347)&42.1567 ; (17.6857,14.8409)&7.8457；sx=1,1,1 |

- 平移先做：`newWorld=cur+(P−cur)*translateMix`（cur=setup (0,0)）→ `local=parentWorld⁻¹·newWorld`；**translateMix=0 不写 X/Y**。旋转后做：`R=desiredWorldAngle+Rotation`；`desiredLocal=atan2(P_lin⁻¹·unit(R))−Data.ShearX`；`newRotation=cur+NormalizeAngle(desiredLocal−cur)*rotateMix`；**rotateMix=0 不写旋转/不缩放**。`mix<1` 不幂等（逐次逼近）；`mixes` 都为 0 → no-op。

### E. closed（把约束 `target` 由 `"track"` 替换为 `"track_closed"` 后求解；percent/length/tangent；spacing 24）

| position | s_i | 骨世界 pos | world rW°/Rotation° |
|---|---|---|---|
| 0（默认） | [0, 24, 48] | (0.0000,0.0000) / (14.7546,−17.1758) / (38.1347,−22.2656) | −90.0000 / −23.0171 / −3.9334 |
| 0.9（测 wrap） | s0=PctToArc(.9)=201.477798 → [201.477798, 225.477798→**6.040364**, 249.477798→**30.040364**] | (9.3600,14.4000) / (1.2711,−5.8807) / (20.4579,−19.2133) | −147.9946 / −65.4791 / −16.6143 |
| 0 且 rotateMode=chain | [0, 24, 48] | (0.0000,0.0000) / (14.7546,−17.1758) / (38.1347,−22.2656) | −49.3361 / −12.2817 / −3.9334 |
| 0.9 且 rotateMode=chain | 同上 s | 同上 pos | **−111.7443 / −34.7950 / −16.6143** |

- closed：`Sample(s)` 对 s wrap 到 `[0,L)`；`PctToArc` 的 p wrap 到 `[0,1)`（p=1→0）。

### F. constantSpeed（把 `track` 附件加 `"constantSpeed": true`；percent position=0.25；spacing 24；tangent）

| 附件 | s0 | s_i | 骨世界 pos | rW°/Rotation° |
|---|---|---|---|---|
| `track`（false） | 52.642183 | [52.642183,76.642183,100.642183] | (40,30) / (62.2732,22.2071) / (77.7691,4.1558) | 0 / −36.6485 / −60.0574 |
| `track`+constantSpeed=true | 44.390350 | [44.390350,68.390350,92.390350] | (31.8369,29.0055) / (55.2104,26.4814) / (73.2553,11.0491) | 13.7921 / −25.4174 / −53.3160 |

- `constantSpeed=true` 时 `s0=position*L`（弧长均匀）；false 时 `s0` 由 Bezier 参数→弧长表插值（见 PctToArc 表）。只影响 percent 起点；fixed 与 spacing 的 s 叠加不变。

## 校验 / 错误码（P2-C2；详见 25A §15.5）

| 情况 | 错误码 @ path |
|---|---|
| path 附件 vertices 非数组 / 长度非 3N+1 / closed N<2 / closed 末点≠首点(>1e-4) / 点 ±1e7 外 | `TYPE_MISMATCH` / `VALUE_OUT_OF_RANGE@...vertices` / `VALUE_OUT_OF_RANGE@...vertices[last]` / `VALUE_OUT_OF_RANGE` |
| path 附件 vertices 项非对象 / 缺 x,y / 非数字 / 多余键；总点数>65535 | `TYPE_MISMATCH`/`MISSING_FIELD`/`TYPE_MISMATCH`/`UNKNOWN_FIELD`；`LIMIT_EXCEEDED@...vertices` |
| path 附件 closed/constantSpeed 非 bool；未知键 | `TYPE_MISMATCH`；`UNKNOWN_FIELD` |
| 约束 bones 空 / >512 / 重复 / 不存在 | `VALUE_OUT_OF_RANGE@...bones` / `LIMIT_EXCEEDED` / `VALUE_OUT_OF_RANGE@...bones[j]` / `REF_NOT_FOUND@...bones[j]` |
| target 缺失 / slot 不存在 / setup 附件名 null → 类型不符 / default 无该附件 / 非 path | `MISSING_FIELD` / `REF_NOT_FOUND@...target` / `TYPE_MISMATCH@...target` / `REF_NOT_FOUND@...target` / `TYPE_MISMATCH@...target` |
| positionMode/spacingMode/rotateMode 非字符串 / 非法字符串 | `TYPE_MISMATCH` / `VALUE_OUT_OF_RANGE@对应字段` |
| rotation > ±360000° / position,spacing > ±1e7 / mixes 越界 | `VALUE_OUT_OF_RANGE`（mixes [0,1]） |
| skin:true；type `physics`/未知；`linkedmesh`/`clipping` 附件 | `P2_NOT_SUPPORTED` |
| 其它：缺/未知字段、order/time 等 | `MISSING_FIELD` / `UNKNOWN_FIELD` / 同 §13 |

- **旧断言迁移**：`SKEL02F`（P2-C1 曾用 point，现 point 合法；上一版 README 建议 linkedmesh/clipping/path）——P2-C2 起 **path 也合法**；请只用 **`linkedmesh` 或 `clipping`** 作仍不支持的附件负例（`P2_NOT_SUPPORTED@...type`）。`path` 约束已支持（不再是 P2_NOT_SUPPORTED）。
- P2-C2 仍不含：`physics` 约束、`linkedmesh`/`clipping` 附件、约束时间轴、多轨混合、`skin` 标记；仍 `P2_NOT_SUPPORTED`。（`rgb2`/`rgba2`/`dark`/非 normal 混合自 P3a-1 §16 支持。）

---

# P3a-1 双色染色（dark / rgb2 / rgba2）+ 四混合模式 夹具（task-38，2026-12-20）

> 对应任务：task-38（P3a-1 文档/夹具）。契约以 [docs/CodeWiki/25-skeletal-format-v1.md](../../../../docs/CodeWiki/25-skeletal-format-v1.md) **§16（P3a-1）** 为准；双色/混合公式与 render-assets 最终实现一致；`slot.dark`/`rgb2`/`rgba2`/`blend` 运行时口径与 lead 实现一致。**新增 `hero_top.skel`；未改旧夹具；无新 atlas/PNG**。纯自编。
> 坐标：root identity；世界=skeleton 空间。Tint=白、Opacity=1、attachment.color=白、slot.color setup=白；因此 light 顶点色 = slot.Color 字节，**顶点 DarkColor = slot.DarkColor × Tint = slot.DarkColor 字节**（Tint 白）。

## P3a-1 文件与资源

| 文件 | 角色 | 资源名 | 字节 | SHA-256 |
|---|---|---|---|---|
| `hero_top.skel` | `.skel` JSON v1（1 骨 / 4 槽 / 4 region / 1 动画 `top`） | `Characters/hero_top` | 2275 | `ae8c9cc4fde77609199189f4e7d91cc44938904aa0a03f9264dd2d78e1a492a6` |

- `skeleton.atlas = "Characters/hero_mesh.atlas"`（**复用 P2-A `hero_mesh.atlas` + `hero_mesh_tex.png`**）；**`RequiredAtlasRegions = ["badge"]`**（page0 `badge` (32,0,16,16)，页 64×32，Linear）。不新增 atlas/PNG；未改 `hero*`/`hero_mesh*`/`hero_ik*`/`hero_fx*`/`hero_path*`。
- **计数**：bones=1、slots=4、skins=1（`default`）、attachments=4（均 region `badge`）、animations=1（`top`）、events=0、constraints=0。
- **动画 `top`**：duration=1.0；`timelines=5`、`KeyframeCount=15`；`SlotColorTimelineCount=5`（全部 `SlotColorTimeline`，含 `Rgb2`/`Rgba2`；无独立 dark 计数）；`BoneTimelineCount=0`、`AttachmentTimelineCount=0`、`InheritTimelineCount=0`、`DeformTimelineCount=0`、`DrawOrderTimelineCount=0`。

## 结构（槽 / 附件 / dark / blend）

**骨**：`root`（identity）。**槽 setup 序**：`normal`、`additive`、`multiply`、`screen`。**附件**：每槽一个 region，均 `path:"badge"`、`y:0`、`width:16`、`height:16`；`x` 分别为 10/40/70/100（中心）；无旋转/缩放。

| slot index | 名称 | blend | setup `dark` | 附件 key / x center | 世界角点（TL,TR,BR,BL） |
|---|---|---|---|---|---|
| 0 | `normal` | `normal` | 省略 → `ffffffff`（白） | `node` / x=10 | (2,−8),(18,−8),(18,8),(2,8) |
| 1 | `additive` | `additive` | `"ff4040ff"` → (255,64,64,255) | `add` / x=40 | (32,−8),(48,−8),(48,8),(32,8) |
| 2 | `multiply` | `multiply` | `"20408080"` → (32,64,128,128) | `mul` / x=70 | (62,−8),(78,−8),(78,8),(62,8) |
| 3 | `screen` | `screen` | 省略 → 白 | `scr` / x=100 | (92,−8),(108,−8),(108,8),(92,8) |

- 四槽附件同页 `badge`、同采样 `LinearClamp`、同 blend 外的键一致；**blend 不同 → 4 段**（见渲染节）。
- `rgb2`/`rgba2` 目标为 `Slot.DarkColor`；`SlotData.DarkColor` 来自 `slot.dark`（8 位 rrggbbaa，大小写 hex 均可；非 8 位/非法 hex → `VALUE_OUT_OF_RANGE`；非字符串 → `TYPE_MISMATCH`）；省略=白。`SetToSetupPose` 复位 setup dark；`SetSkin` 不改 dark。

## 动画 `top` 时间轴（全部 linear；3 帧/条）

| slot 通道 | 目标 | 0 | 0.5 | 1.0 |
|---|---|---|---|---|
| `additive.rgba`（light） | `Slot.Color` 绝对四通道 | [1,1,1,1] | [1,0.5,0.5,1] | [0.5,0.5,1,1] |
| `additive.rgba2`（dark） | `Slot.DarkColor` 绝对四通道 | [1,0.25,0.25,1] | [0.25,0.5,1,0.5] | [0.25,0.25,0.25,1] |
| `multiply.rgb`（light） | `Slot.Color` 仅 RGB | [1,0.5,0.5] | [0.5,1,0.5] | [0.5,0.5,1] |
| `multiply.alpha`（light） | `Slot.Color` 仅 A | 1 | 0.5 | 1 |
| `multiply.rgb2`（dark） | `Slot.DarkColor` **仅 RGB（A 保持 setup=128）** | [0.25,0.5,0.75] | [0.75,0.75,0.25] | [0.5,0.25,0.5] |

- `normal`/`screen` 无时间轴：light=白 `(255,255,255,255)`、dark=白，恒所有 t。
- 颜色字节换算（同 P2-C1）：`byte = floor(clamp(v,0,1)*255 + 0.5)`；段内逐分量 `v0+(v1−v0)·progress`；`t≤首帧` 首值、`t≥末帧` 末值。
- dark 与 light 独立通道：`rgba`/`rgb`/`alpha` 写 `Slot.Color`；`rgb2`/`rgba2` 写 `Slot.DarkColor`；可同 slot 共存。**同 slot 同动画 `rgba2` 与 `rgb2` 混用 → `DUPLICATE_CHANNEL`@`animations.<a>.slots.<slot>`**；`rgba` 与 `rgb`/`alpha` 的旧互斥仍只作用于 light。`alpha2`/`rgb3` 不存在 → 未知通道键 `UNKNOWN_FIELD`。
- `rgb2` 只写 `DarkColor` R,G,B（A 保留当前=setup/`rgba2` 结果）；`rgba2` 绝对写四通道。`SlotColorKind`: `Rgba=0?`（既有）、`Rgb2=3`、`Rgba2=4`；`ComponentCount`: rgba/rgba2=4、rgb/rgb2=3、alpha=1；`SlotColorTimelineCount` 计入全部 kind。

## 颜色字节总表（t = 0 / 0.25 / 0.5 / 0.75 / 1.0）

| t | normal light = dark | additive light | additive dark | multiply light | multiply dark | screen light = dark |
|---|---|---|---|---|---|---|
| 0 | (255,255,255,255) | (255,255,255,255) | (255,64,64,255) | (255,128,128,255) | (64,128,191,128) | (255,255,255,255) |
| 0.25 | (255,255,255,255) | (255,191,191,255) | (159,96,159,191) | (191,191,128,191) | (128,159,128,128) | (255,255,255,255) |
| 0.5 | (255,255,255,255) | (255,128,128,255) | (64,128,255,128) | (128,255,128,128) | (191,191,64,128) | (255,255,255,255) |
| 0.75 | (255,255,255,255) | (191,128,191,255) | (64,96,159,191) | (128,191,191,191) | (159,128,96,128) | (255,255,255,255) |
| 1.0 | (255,255,255,255) | (128,128,255,255) | (64,64,64,255) | (128,128,255,255) | (128,64,128,128) | (255,255,255,255) |

- **顶点 light 色**（顶点 `Color`）= 上表 light 字节（attachment 白 × slot light × Tint 白 × Opacity 1）。**顶点 DarkColor** = 上表 dark 字节 × Tint 白 = 原字节（normal/screen 为 `(255,255,255,255)`；注意 multiply 的 dark A 恒 128，rgb2 不改 A；additive 的 dark A 随 rgba2 变 191/128/…）。
- **setup / 复位**（`SetToSetupPose`、`ClearTrack+Apply`）：normal light/dark 白；additive light 白、dark `(255,64,64,255)`；multiply light 白、dark `(32,64,128,128)`；screen 白。

## 双色染色公式与启用判据（render-assets 冻结）

- `light` = 旧顶点色 = `attachment.color × slot.Color × Tint`（8 位 `(a*b+127)/255`），再 `light.A = round(light.A × clamp(Opacity))`（与旧 ComposeColor 完全相同）。
- **启用判据只看 `slot.DarkColor` 的 RGB**：`DarkColor.R<255 || G<255 || B<255` → 启用双色；RGB 全 255（含 `ffffff80` 之类）→ **双色关闭，走旧路径**。默认 `ffffffff` 关闭。Tint 不参与启用判定（白 dark 不会被 Tint 变成非白）。
- 启用时 **顶点 DarkColor = `slot.DarkColor × Tint`**（RGB、A 均 8 位 `(a*b+127)/255`；Tint 白=原字节）；`attachment.color`、`slot.Color`、`Opacity` **不**乘进 dark。`dark.a` **完全不参与最终 RGB/alpha**（只存储/时间轴/顶点携带；本夹具 multiply 的 dark A=128 即验证点）。
- **shader（PS）**：`a = tex.a * light.a`；若顶点 `DarkColor` RGB 非白（`r<0.998 || g<0.998 || b<0.998`；8 位即 255=白关闭、254 也算启用）→ `straight = tex.rgb * lerp(dark.rgb, light.rgb, tex.r)`；否则旧式 `straight = tex.rgb * light.rgb`。`straight` 为直通 alpha 的 RGB（未乘 a）；最终 alpha 恒 `a`。
- 等价：`lerp(dark,light,tex.r) = dark + (light−dark)·tex.r`；`tex.r` 是采样纹理 R 分量（0..1），不是顶点色 alpha。
- CPU 参考：`SkeletalColorMath.StraightRgb(texRgb, texR, lightRgb, darkRgb)`、`IsDualColorEnabled(darkColor)`、`ComposeDarkColor(slotDark, tint)`（render-assets 落盘于 `Rendering/SkeletalColorMath.cs`）。

### CPU 双色参考样本（`tex = (r, 0.5, 0.25, 1.0)`；r=tex.r ∈ {0,.25,.5,.75,1}）

**additive @ t=0.5**：light=(255,128,128,255)、dark.rgb=(64,128,255)（dark.a=128 不参与）；`a = 1.0 × 1.0 = 1`。

| tex.r | straight RGB（0..1） | 字节 RGB（+A） |
|---|---|---|
| 0 | (0.000000, 0.250980, 0.250000) | (0, 64, 64, 255) |
| 0.25 | (0.109559, 0.250980, 0.218873) | (28, 64, 56, 255) |
| 0.50 | (0.312745, 0.250980, 0.187745) | (80, 64, 48, 255) |
| 0.75 | (0.609559, 0.250980, 0.156618) | (155, 64, 40, 255) |
| 1.00 | (1.000000, 0.250980, 0.125490) | (255, 64, 32, 255) |

**multiply @ t=0.5**：light=(128,255,128,128)、dark.rgb=(191,191,64)（dark.a=128 不参与）；`a = 1.0 × (128/255) = 0.501961`。

| tex.r | straight RGB（0..1） | 字节 RGB（+A） |
|---|---|---|
| 0 | (0.000000, 0.374510, 0.062745) | (0, 96, 16, 128) |
| 0.25 | (0.171814, 0.405882, 0.078431) | (44, 104, 20, 128) |
| 0.50 | (0.312745, 0.437255, 0.094118) | (80, 112, 24, 128) |
| 0.75 | (0.422794, 0.468627, 0.109804) | (108, 120, 28, 128) |
| 1.00 | (0.501961, 0.500000, 0.125490) | (128, 128, 32, 128) |

- 对照旧路径（dark 关闭，`straight=tex.rgb*light.rgb`）：additive t=.5 → tex.r=0/.25/.5/.75/1 字节 `(0,64,32,255)/(64,64,32,255)/(128,64,32,255)/(191,64,32,255)/(255,64,32,255)`；multiply t=.5 → `(0,128,32,128)/(32,128,32,128)/(64,128,32,128)/(96,128,32,128)/(128,128,32,128)`。默认白 dark + Normal 的旧输出逐字节不变（P1 render probe 186 保持）。

## 四混合模式（冻结；render-assets 最终实现）

先按上节得到 `straight`（直通 alpha RGB）与 `a`，再按模式处理。**所有模式**：`ColorBlendFunction=Add`、`AlphaBlendFunction=Add`、`BlendFactor` 不使用（White）、`ColorWriteChannels=All`。

| mode | PS 输出 RGB | PS 输出 A | ColorSource | ColorDest | AlphaSource | AlphaDest | `dst′ RGB` |
|---|---|---|---|---|---|---|---|
| `normal` | `straight` | `a` | SourceAlpha | InverseSourceAlpha | One | InverseSourceAlpha | `straight·a + dst·(1−a)`（旧 `BlendState.NonPremultiplied`，对象与旧相同） |
| `additive` | `straight·a`（预乘） | `a` | One | One | One | One | `dst + straight·a`；alpha `dstA + a` |
| `multiply` | `straight·a`（预乘） | `a` | DestinationColor | InverseSourceAlpha | One | InverseSourceAlpha | `dst·(1−a + straight·a)`（a=1→`dst·straight`；a=0→dst） |
| `screen` | `straight·a`（预乘） | `a` | One | InverseSourceColor | One | InverseSourceAlpha | `straight·a + dst·(1−straight·a)`（a=1→`dst+straight−dst·straight`） |

- shader 统一：`float4 BlendParams; // x = 0 Normal,1 Additive,2 Multiply,3 Screen`；PS 双色后 `if (BlendParams.x > 0.5) rgb *= a;`，输出 `float4(rgb, a)`；Normal 不预乘。
- C#：`SkeletalMeshRenderer.ResolveBlendState(SkeletalBlendMode)`（Normal→`BlendState.NonPremultiplied`；其余自定义静态 BlendState=上表）、`GetShaderBlendMode(mode)`（0..3）；CPU 参考 `SkeletalColorMath.BlendReference(mode, straight, a, dstRgb)` / `BlendAlphaReference(...)`。每段 `gd.BlendState=ResolveBlendState(seg.Blend)` + `BlendParams.x`，batch 结束 try/finally 恢复旧 BlendState。
- **非 Normal 不再跳过/不再告警**；`slot.blend` 未知字符串仍 `UNSUPPORTED_BLEND`@`slots[i].blend`，非字符串 `TYPE_MISMATCH`。
- **段键不变**：仍 `页纹理对象身份 × Blend × Sampler`（相邻同键才合并）；不同 blend 自然不同段。

## 渲染期望（hero_top；Tint=白、Opacity=1、Filter=Inherit、NodeWorld=Identity、无 Flip）

| 段序 | item（slot） | RegionName | page / 采样器 | Blend | 顶点区间 | 索引区间 |
|---|---|---|---|---|---|---|
| 0 | normal | `badge` | page0 / LinearClamp | Normal | v0..3（4v/2t） | i0..5 |
| 1 | additive | `badge` | page0 / LinearClamp | Additive | v4..7 | i6..11 |
| 2 | multiply | `badge` | page0 / LinearClamp | Multiply | v8..11 | i12..17 |
| 3 | screen | `badge` | page0 / LinearClamp | Screen | v12..15 | i18..23 |

- 总计 **4 items / 16 vertices / 8 triangles / 24 indices / 4 segments**（`V=16,T=8,I=24,S=4`）；段内索引均 `[0,1,2,0,2,3]`（每段局部 0..3；若实现用绝对索引以顶点/三角形内容一致为准）。
- 每 item 4 顶点顺序 TL,TR,BR,BL（按 x center 10/40/70/100 的角点见表），UV 均 `[.5,0],[.75,0],[.75,.5],[.5,.5]`；顶点 `Color`=上表 light 字节，顶点 `DarkColor`=上表 dark 字节（Tint 白；normal/screen 白）。`SkeletalDrawItem.Blend` = Normal/Additive/Multiply/Screen；`SkeletalDrawItem.DarkColor` = slot.DarkColor（normal/screen 白；additive/multiply 见总表）。
- 旧路径不变：normal（白 dark + Normal）与 screen（白 dark）走旧 `straight=tex·light`；Default dark=白 + Normal 的 P1/P2 输出/顶点逐字节不变。

## 校验 / 错误码（P3a-1）

| 情况 | 错误码 @ path |
|---|---|
| `slot.dark` 非 8 位 / 非 hex 字符 | `VALUE_OUT_OF_RANGE`@`slots[i].dark`；非字符串 `TYPE_MISMATCH` |
| `slot.blend` 未知字符串 | `UNSUPPORTED_BLEND`@`slots[i].blend`；非字符串 `TYPE_MISMATCH` |
| `rgb2`/`rgba2` 同 slot 同动画混用 | `DUPLICATE_CHANNEL`@`animations.<a>.slots.<slot>` |
| `rgb2` value 非 3 元 / `rgba2` 非 4 元；元素非数字；越界/非有限 | `TYPE_MISMATCH`@`...value`；`VALUE_OUT_OF_RANGE`；`NON_FINITE_NUMBER` |
| `alpha2` / `rgb3` 通道 | `UNKNOWN_FIELD`@`animations.<a>.slots.<slot>.<key>`（仍无这些通道） |
| 时间轴 time/curve 规则 | 同 P2-C1（`TIME_NOT_INCREASING`/`CURVE_*`/`MISSING_FIELD` 等） |

- **旧断言迁移**：① `blend` 非 normal 旧 `UNSUPPORTED_BLEND` 断言现应改为合法（additive/multiply/screen 均通过）；未知 blend 字符串仍 `UNSUPPORTED_BLEND`；② `rgb2`/`rgba2` 旧 `P2_NOT_SUPPORTED` 断言现为合法（值/curve 校验）；③ `slot.dark` 旧 `P2_NOT_SUPPORTED` 断言现为合法；④ `SKEL02F` 仍只用 `linkedmesh`/`clipping`；**P3a-2 起 `SKEL02E`/`SKEL18F` 改 `slider`**（physics 已支持）；`SKEL18G` 的 physics 缺 `bone` → `MISSING_FIELD`。
- 仍 `P2_NOT_SUPPORTED`：`linkedmesh`/`clipping` 附件、约束时间轴、`skin` 标记 等；`physics` 约束自 P3a-2 起支持（见下节）；仍无 `alpha2`/`rgb3`。

## 运行时 probe 实测

`diagram probe`（`HeroTopProbe`）：解析成功；`RequiredAtlasRegions=["badge"]`；计数 `duration=1.0, timelines=5, keys=15, slotColor=5`；5 条时间轴均为 `SlotColorTimeline:3`；SlotData：normal(blend Normal,dark 白)、additive(Additive,dark ff4040ff)、multiply(Multiply,dark 20408080)、screen(Screen,dark 白)。t=0/.25/.5/.75/1 的 light/dark 字节与上表完全一致；`ClearTrack+Apply` 与 `SetToSetupPose` 后回 setup dark/light（additive dark 回 (255,64,64,255)、multiply 回 (32,64,128,128)、normal/screen 白）。渲染 builder/顶点 DarkColor/4 段由 render-assets 与 verification 的 probe 复核（见下；本 README 的段表/公式按其冻结口径）。

---

# P3a-2 Physics 约束（自研弹簧通道；2026-12-20）

> 契约见 [25A §17](../../../../docs/CodeWiki/25-skeletal-format-v1.md)；实现：`Data/PhysicsConstraintData.cs`、`Runtime/PhysicsConstraintInstance.cs`、`Runtime/PhysicsSolver.cs`、`Skeleton.AdvancePhysics`、Reader `constraints[type=physics]`、`SkeletonRenderer.Advance` 接线。非 Spine 4.2 逐比特兼容。

## 夹具 `hero_physics.skel`

`tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/hero_physics.skel`（无动画；复用 `hero.atlas` 的 `body`；`RequiredAtlasRegions=["body"]`）：
- bones：root；swing(parent root,x=50,y=20,length=40)；arm(parent root,x=10,y=60,length=20)。
- constraints（排序后顺序）：
  1. `sway` order0：bone swing；x/y/rotate=true；strength=100,damping=10,inertia=0,gravity=[40,0],wind=[0,0],mass=1,mix=1,limit=60。
  2. `arm_sway` order10：bone arm；rotate=true；strength=50,damping=8,inertia=0,wind=[20,0],mass=1,mix=0.5,limit=0.5。
- 公式摘要：每通道阻尼弹簧 `a=(target−u)·strength−ω·damping; ω+=a·h; u+=ω·h; clamp ±limit`，h=1/120s；target：x/y → 父局部(gravity+wind) 的 x/y；rotate/shearX → 局部 x×0.01；scaleX → 局部 x×0.0001；mix 仅写回 `base+u×mix`。

## 期望值（120 步 = 1.0s；30/60/144Hz 均相同）

| 量 | 值 |
|---|---|
| `PhysicsStepCount` / `PhysicsDroppedStepCount` / `PhysicsAccumulator` | 120 / 0 / 0.0 |
| sway `u` (x,y,rotate) | (40.10361, 0.00000, 0.40104) |
| swing local | (90.10361, 20.00000, 0.40104) |
| arm `u`(rotate) / arm.Rotation | 0.19789 / 0.09895 |
| 单步 1/120s | sway ux=0.277778、swing.X=50.277779、uRotate=0.002778 |
| 单次 `AdvancePhysics(1.0)` | 8 步 + 丢弃 112 步（累计 120−8）、累加器≈0；偏移==手工 8×h |
| `SetToSetupPose()` 后 `UpdateWorldTransform()` | u 保留；base 重捕获：`b.X = 10 + u` |
| limit 基准（x only, gravity[1000,0], limit20, 2s） | u=20、b.X=30、ω=0；`ResetPhysicsState` 后 u=0、b.X=10 |
| mix 基准（x only, gravity[100], mix=.25, limit1000, 1s） | u=100.25903、b.X=35.06476 |
| 惯性基准（root 0→100→停；b x=true, strength100,damping10,inertia1,mass1,limit20） | 第2帧 u=-20、b.X=-10；第3帧 u=+20、b.X=30；inertia=0 对照 u=0、b.X=10 |

## 错误码（新增/迁移）

| 情况 | 错误码 @ path |
|---|---|
| physics 缺 `bone` | `MISSING_FIELD@constraints[i]` |
| `bone` 不存在 | `REF_NOT_FOUND@constraints[i].bone` |
| 无启用通道 | `VALUE_OUT_OF_RANGE@constraints[i]` |
| gravity/wind 非二元数组 | `TYPE_MISMATCH@constraints[i].gravity`（wind 同） |
| gravity/wind 分量越界 | `VALUE_OUT_OF_RANGE@constraints[i].gravity[j]` |
| strength/damping/inertia/mass/limit/mix 越界 | `VALUE_OUT_OF_RANGE@...字段` |
| 通道非 bool | `TYPE_MISMATCH@constraints[i].x` 等 |
| 未知字段 | `UNKNOWN_FIELD@constraints[i].foo` |

- 旧 `SKEL02E` / `SKEL18F` 由 `type=physics` 迁移到 `type=slider`（未知类型仍 `P2_NOT_SUPPORTED`）；`SKEL18G` 改测 physics 缺 bone。
- 未实现：Physics 渲染插值、多约束物理耦合；惯性按帧率采样，跨帧率严格确定性仅对 gravity/wind 静止父骨场景成立。（约束 mix 时间轴见下一节 P3a-2b。）

---

# P3a-2b 约束 mix 时间轴（2026-12-20）

> 契约见 [25A §18](../../../../docs/CodeWiki/25-skeletal-format-v1.md)；实现：`Data/ConstraintMixTimeline.cs`、`ConstraintInstance` per-frame override、`SkeletalAnimationState` 单条目/链式合成、4 个 Solver 改读 effective mix。

## 格式

`animations.<a>.constraints.<name>.<channel>`：`[{time,value,curve?}]`，value 标量 [0,1]；time 严格递增；curve linear/stepped/Bezier；末帧不得带 curve。
- ik → `mix`；transform → `rotateMix`/`translateMix`/`scaleMix`/`shearMix`；path → `rotateMix`/`translateMix`；physics → `mix`。
- 未知约束 → `REF_NOT_FOUND@animations.<a>.constraints.<name>`；未知通道 → `UNKNOWN_FIELD@...`；非对象/非数组 → `TYPE_MISMATCH`；越界 → `VALUE_OUT_OF_RANGE@...<channel>[i].value`。
- `ConstraintTimelineCount` 计时间轴条数；keyframe 数/时长纳入。

## 运行时语义

- `ConstraintInstance.GetEffectiveMix(ch)` = override ?? Data 声明 mix（IK/Physics=`.mix`；Transform 四 mix；Path 两 mix）；`GetMixOverride`/`SetMixOverride`（[0,1]）。`SetToSetupPose` 清空 override；Apply 后时间轴重写。
- 单条目：Replace/Setup/Add/First 标量同公式，clamp [0,1]。多轨链：按 `DataIndex×5+channel` anchor 加权；A(mix0)→B(mix1) 半程 → effective mix .5。
- IK/Transform/Path/Physics Solver 全部用 effective mix 替代 Data 原值；Physics 积分（Step）不受 mix 影响，仅写回比例。

## SKEL47 期望值（无新增固定夹具；基于 Ik1Doc / ConstraintDoc / hero_path / hero_physics 注入动画）

| 项 | 期望 |
|---|---|
| 47A IK `mix` 0→1→0 | aim.Rotation 20/10/0/10/20°；count=1、duration=1、keys=3 |
| 47B Transform 四 mix | t=.5 rotateMix=.5→Rotation 15°；translateMix=.5 + x:20（base hand.X=40 → desired20）→ X=30；scale/shear mix=0 保持；count=4、duration=1、keys=6 |
| 47C Path `rotateMix` 0→1、`translateMix` 0→.5 | t=.5：translateMix=.25、rotateMix=.5 → b1=(3.53915,4.81738)/21.07835°，b2=(8.842825,7.42045)/3.92285°；t=1：b1=(7.0783,9.63475)/42.1567°；t=0 全 setup |
| 47D Physics `sway.mix=.5`/`arm_sway.mix=.25` | 一步 uRot=.002778/.000694；swing.X=50.138889、swing.Rotation=.001389、arm.Rotation=.0001736 |
| 47E 多轨链 A(mix0)→B(mix1) 交叉淡化 1s | 纯 A aim 20°；Update(.5) → effective mix=.5、aim 10° |
| 47F–I 错误码 | IK 未知通道 rotateMix → UNKNOWN_FIELD；value 1.5 → VALUE_OUT_OF_RANGE；mix 非数组/constraints 非对象 → TYPE_MISMATCH |

- 旧 SKEL18AA 迁移为引用不存在约束 → REF_NOT_FOUND。

---

# P3a-2b LinkedMesh（克隆式最小实现；2026-12-20）

> 契约见 [25A §19](../../../../docs/CodeWiki/25-skeletal-format-v1.md)。

## 语义

- 附件 `{type:"linkedmesh", parentAttachment, parentSlot?, path?, color?, width?, height?}`；父在 **default 皮肤**解析；继承父的顶点/权重/UV/三角形/hull；自己 key/path/颜色/尺寸；**不得**出现 vertices/uvs/triangles/hull/weighted。
- 全部皮肤解析后统一解析（允许 alt 先于 default、链式父）；循环/过深 → VALUE_OUT_OF_RANGE；父不存在 REF_NOT_FOUND；父非 mesh TYPE_MISMATCH；parentSlot 不存在 REF_NOT_FOUND。
- 加载期克隆为 `MeshAttachmentData`（共享只读几何数组）；运行时/渲染/deform 自动按 MeshAttachment 工作；deform 以 linked key 独立（不跟随父 deform）。RequiredAtlasRegions 含 own path；UV 是父的页归一化值，跨页需两页布局一致。

## SKEL48 测试

| 项 | 期望 |
|---|---|
| 48A 解析/克隆 | alias父base→cloak_alt、color ff8040ff、32×32；alias2链式父alias→badge、继承色；far跨slot父m/base→badge；alt.altlink（alt先于default）→cloak_alt/白；RequiredAtlasRegions 含 cloak_alt/cloak/badge |
| 48B 运行时 | SetAttachment(alias/alias2/alt.altlink)→MeshAttachment；世界顶点=父base（同slot/bone）；path/color 生效 |
| 48C 渲染 | m(alias→cloak_alt page1)+s2(far→badge page0)：2 mesh items / 6v / 6i / 2tri / 2段（每段3v/3i） |
| 48D–I 错误码 | 缺parentAttachment→MISSING_FIELD；父不存在→REF_NOT_FOUND@bad.parentAttachment；父非mesh→TYPE_MISMATCH；parentSlot不存在→REF_NOT_FOUND；循环→VALUE_OUT_OF_RANGE；未知字段→UNKNOWN_FIELD |

- 旧 SKEL02F 迁移为 `clipping`（仍不支持）。

---

# P3a-2b Clipping 单级模板裁剪夹具（task-44，2026-12-20）

> 对应 task-44（P3a-2b Clipping）；契约以 [docs/CodeWiki/25-skeletal-format-v1.md](../../../../docs/CodeWiki/25-skeletal-format-v1.md) **§20** 为准。**复用 `hero_mesh.atlas` 三页/区域，不新增 atlas/PNG；未改 hero*/hero_mesh*/hero_fx*/hero_top*/hero_path*/hero_physics* 等旧夹具**。纯自编。
> 坐标：skeleton.x=y=0、root=identity；下文「世界」= skeleton 空间（不含 NodeWorld/Flip），另注明者除外。

## 文件与资源

| 文件 | 角色 | 资源名 | 字节 | SHA-256 |
|---|---|---|---|---|
| `hero_clip.skel` | `.skel` JSON v1（P3a-2b：7 slots / 2 bones / 2 clipping + 5 region） | `Characters/hero_clip` → SkeletonData | 3223 | `0aebaa368a6c81fe784dad5f3117abb870732b4a0b8c39a1d70f30692ba5bf14` |
| `hero_mesh.atlas.skatlas`（复用，未改） | 两页图集 | `Characters/hero_mesh.atlas` | 535 | `2410933d16fa6aabcbba647fca2166485829c63360a14edf1fc6b516aa5ce5ff` |

- `skeleton.atlas = "Characters/hero_mesh.atlas"`；**`RequiredAtlasRegions = ["badge","tag"]`**（仅 region；clipping 的 path 不进）。
- **计数**：bones=2、slots=7、skins=1（`default`）、attachments=7（5 region + 2 clipping）、animations=0（空对象）、events=0、constraints=0。

## 骨 / 槽 / 附件（setup = draw order = 数组序）

**骨**：`root`（identity）；`arm`（parent root，x=10,y=5,rotation=15°）。`arm.World`：M11=0.9659258, M12=0.2588190, M21=−0.2588190, M22=0.9659258, 平移(10,5) → 局部(x,y) 世界 = (10+0.9659258x−0.2588190y, 5+0.2588190x+0.9659258y)。

| # | slot | bone | setup attachment | 类型 | 说明 |
|---|---|---|---|---|---|
| 0 | `pre` | root | `badge` | region | page0 badge 16×16，center (0,0) → 角 (−8,−8)…(8,8)；未裁剪 |
| 1 | `clipA` | arm | `cut1` | **clipping** | `endSlot:"stop"`；vertices 4（arm 局部）：(−16,−16),(40,−16),(40,16),(−16,16) → 世界 quad 见下；**不产 item** |
| 2 | `in1` | root | `badge` | region | center (20,10)，16×16；被 clipA 裁剪（clip 0） |
| 3 | `in2` | root | `tag` | region | center (30,10)，8×8；被 clipA 裁剪（clip 0） |
| 4 | `stop` | root | `badge` | region | center (70,10)，16×16；**endSlot：不裁剪** |
| 5 | `clipB` | root | `cut2` | **clipping** | 无 `endSlot` → 裁到 draw order 末尾；vertices 5：凹 V-notch 见下；**不产 item** |
| 6 | `tail` | root | `tag` | region | center (65,32)，8×8；被 clipB 裁剪（clip 1） |

- 附件键：`pre.badge`、`clipA.cut1`、`in1.badge`、`in2.tag`、`stop.badge`、`clipB.cut2`、`tail.tag`（全在 default；无 `path`/`color` 字段 → path=key、color 白）。
- `Slot.Attachment`（P1 视图）对 clipping 为 null；用 `Slot.Clipping` / `Slot.CurrentAttachment`（`ClippingAttachment`）。

## Clip 计划期望（builder：`SkeletalRenderDataBuilder.BuildAssemblyInput`）

- `ClipMaskCount=2`、`NestedClipsIgnored=0`、`InvalidClipRanges=0`、`DrawItemCount=5`、`MeshItemCount=0`。
- draw item（按 draw order；clipping 槽不产 item）与 `ClipIndex`：

| item # | SlotName | ClipIndex | 顶点区间 | 索引区间 |
|---|---|---|---|---|
| 0 | pre | −1 | 0..3 | 0..5 |
| 1 | in1 | 0 | 4..7 | 6..11 |
| 2 | in2 | 0 | 8..11 | 12..17 |
| 3 | stop | −1 | 12..15 | 18..23 |
| 4 | tail | 1 | 16..19 | 24..29 |

### ClipMasks（builder：skeleton 空间；assembler 再乘 root）

| # | SlotName | EndSlot | VertexCount | Triangles |
|---|---|---|---|---|
| 0 | clipA | stop | 4 | `[0,1,2, 0,2,3]`（凸→顶点0扇） |
| 1 | clipB | null | 5 | `[1,2,3, 0,1,3, 0,3,4]`（凹→ear clipping） |

- **clipA mask 世界顶点（skeleton 空间 = arm.World × 骨局部）**：
  `(−1.3137,−14.5959), (52.7781,−0.1021), (44.4959,30.8076), (−9.5959,16.3137)`。
- **clipB mask 世界顶点（root identity）**：`(50,20), (80,20), (80,50), (65,35), (50,50)`。
- 三角化规则（`SkeletalClipMath.TriangulatePolygon`）：凸（`IsConvex`，允许共线）→ `(0,i,i+1)` 扇；凹简单多边形 → ear clipping（输出原顶点下标）；无法完成 → 顶点0扇；n=3 → `[0,1,2]`。

## 装配期望（`SkeletalVertexAssembler.Build`）

- `VertexCount=20`、`IndexCount=30`、`TriangleCount=10`、`SegmentCount=4`、`SkippedItems=0`。
- **段键 = 页纹理引用 × PageIndex × Blend × Sampler × ClipIndex**（相邻全同才合并）；clip 边界强制断段：

| seg | ClipIndex | items | VertexStart | VertexCount | IndexStart | IndexCount | Page / Blend / Sampler |
|---|---|---|---|---|---|---|---|
| 0 | −1 | pre | 0 | 4 | 0 | 6 | page0 / Normal / LinearClamp |
| 1 | 0 | in1, in2 | 4 | 8 | 6 | 12 | page0 / Normal / LinearClamp |
| 2 | −1 | stop | 12 | 4 | 18 | 6 | page0 / Normal / LinearClamp |
| 3 | 1 | tail | 16 | 4 | 24 | 6 | page0 / Normal / LinearClamp |

- 段内局部索引：seg0 `[0,1,2,0,2,3]`；seg1 in1 `[0,1,2,0,2,3]` + in2 `[4,5,6,4,6,7]`（段内 localBase）；seg2 `[0,1,2,0,2,3]`；seg3 `[0,1,2,0,2,3]`。
- frame clip 引用：`ClipCount=2`；`ClipMaskArray[0].FirstSegment=1, SegmentCount=1`；`[1].FirstSegment=3, SegmentCount=1`；`ClipMaskArray[i].WorldVertices` 为世界（identity root 时同 skeleton 值）。
- root 变换：`NodeWorld=Translate(100,50), FlipX=true` → mask 世界 = `(−x+100, y+50)`（例如 mask0[0] → `(101.3137,35.4041)`），与 draw item 同一 root；三角形不变。
- 顶点色/UV/混合：与 §4.7/§16 相同（region 4 顶点 TL/TR/BR/BL；本夹具全白 Normal，颜色不随 clipping 改变）。

## 边界语义（与 `SkeletalClipMath`/builder/assembler 断言对应）

| 变体（改 `hero_clip.skel`） | 期望 |
|---|---|
| 去掉 clipA 的 `endSlot`（clipA 到末尾；clipB 落在活动 clip 内） | `NestedClipsIgnored=1`、`ClipMaskCount=1`（仅 clipA）；item ClipIndex `[−1,0,0,0,0]`；2 段：pre 4v/6i（clip −1）+ in1/in2/stop/tail 16v/18i（clip 0，VertexStart=4） |
| `endSlot:"pre"`（在 clipA 之前） | `InvalidClipRanges=1`；clipA 不裁剪不建 mask；`ClipMaskCount=1`（clipB）；item ClipIndex `[−1,−1,−1,−1,0]`；2 段：pre/in1/in2/stop 16v（clip −1）+ tail 4v（clip 0） |
| `endSlot:"in1"`（紧随 clipA → 空范围） | `InvalidClipRanges=0`、`NestedClipsIgnored=0`；clipA 不建 mask；`ClipMaskCount=1`（clipB）；item ClipIndex `[−1,−1,−1,−1,0]`；2 段同上 |
| 额外未知字段 `inverse:true` 于 clipping | `UNKNOWN_FIELD` |
| `endSlot:"nope"`（不存在 slot） | `REF_NOT_FOUND`@...clipping.endSlot |
| clipping `vertices` 只有 2 个 | `VALUE_OUT_OF_RANGE`@...vertices |

- 嵌套/重叠 clip 不支持（见上表：新 clipping 被忽略，原 clip 继续）；inverse 不支持（未知字段）；无逐顶点 clip/mask 纹理。

## 渲染侧（stencil / fallback / 无头入口）

- 复用 `Rendering/Compositing` 的 `StencilMode.Write/Test/Erase`、`StencilStates.For`、`StencilScope`（`DepthBufferEnable=false`，Reference=1）。每 clip：Write(mask) → 该 clip 段 Test → Erase(mask)；整批 try/finally 还原；blit 在 scope 外。
- mask 绘制复用同一 `skeletal.fx` + VP：`SkeletalVertex{Position=世界, Color=白, UV=0, DarkColor=白}`、`BlendState{ColorWriteChannels=None}`（`MaskWriteBlendState`，只写 stencil 不写颜色）、绑该 clip 首个段的页纹理、`BlendParams.x=0`；不新增 shader/mgfxo。
- **fallback**：`RenderingSettings.Current.StencilEnabled=false` 或当前 RT `DepthStencilFormat != Depth24Stencil8` → 不裁剪顺序绘制；`SkeletalMeshRenderer.ClipFallback=true`、`ClipFallbackSegments=被剪段数`、`ClipMaskDraws=0`，一次性 `WarnOnce("clip-stencil-off", ...)`（诊断标红，不计 error）。纯函数 `SkeletalMeshRenderer.ShouldUseClipStencil(stencilEnabled, depthFormat)` 可无头断言（true 仅当 `true && Depth24Stencil8`）。
- renderer 诊断统计：`ClipMaskCount`、`ClippedSegments`、`ClipMaskDraws`、`ClipFallback`、`ClipFallbackSegments`、`NestedClipsIgnored`、`InvalidClipRanges`（每帧 Reset）。
- 无头入口：`SkeletalRenderDataBuilder.BuildAssemblyInput` → `input.ClipMasks[i]`（skeleton 空间）/`input.ClipMaskCount`/`DrawItems[i].ClipIndex` → `SkeletalVertexAssembler.Build` → `frame.ClipMaskArray[i].WorldVertices/Triangles/FirstSegment/SegmentCount`、`frame.SegmentArray[i].ClipIndex`；`Slot.Clipping`；`ClippingAttachment.WorldVertices(slot)`；`Skeleton.ComputeWorldVertices(slotIndex,span)` 对 clipping=true；`SkeletalClipMath.TriangulatePolygon/IsConvex`。
- **未验证**：GPU 实屏像素对拍（人工）；`ClipMaskDraws` 需真 GPU 才 >0（无头只断言计划/fallback 纯函数）。
- 旧夹具/旧 probe（P1/P2/P3a-1 186 条）不变；clipping 新增 30 条无头断言 → 本机 probe **216/216 PASS**；ConsoleVerify SKEL_ALL_PASS（旧 SKEL02F 由 lead 迁移出 clipping）。

---

# P4 Physics 可选渲染插值（2026-12-20）

- `Skeleton.PhysicsInterpolationEnabled`（默认 false）/`PhysicsInterpolationAlpha`（默认 1，clamp 0..1）/`PhysicsAccumulatorFraction`；`PhysicsConstraintInstance.GetPreviousOffset(channel)`。
- `AdvancePhysics`: previous=最后一步之前状态，current=当前步（0 步时 previous=current）；`SolvePose`: u=lerp(previous,current,alpha) 再 base+u×mix。
- `SkeletonRenderer.PhysicsInterpolation`（SceneProperty，默认 false）→ BindData 同步；Advance 设 alpha=PhysicsAccumulatorFraction。
- SKEL50A：一步 u=(.277778,.000694)；alpha 0/.5/1 → swing.X 50/50.138889/50.277778、swing.Rot 0/.001389/.002778、arm.Rot 0/.0001736/.0003472（mix .5）；fraction h/2=.5；previous=0。SKEL50B：默认关闭 → 当前步；ResetPhysicsState 清空。

