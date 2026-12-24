# 资产来源与许可 / Asset Source & License

- 下载日期：2026-12-20（Asia/Shanghai）
- 上游仓库：https://github.com/GenielabsOpenSource/spine-animation-ai
- 上游 commit：`702b71689cac826efee942ee4564fef9560d6ef8`（main，2026-08-26）
- 上游路径：`examples/sombrero/`
- 下载方式：通过 jsDelivr CDN 镜像（raw.githubusercontent 下载不稳定）：
  - https://cdn.jsdelivr.net/gh/GenielabsOpenSource/spine-animation-ai@main/examples/sombrero/sombrero.json
  - https://cdn.jsdelivr.net/gh/GenielabsOpenSource/spine-animation-ai@main/examples/sombrero/sombrero.atlas
  - https://cdn.jsdelivr.net/gh/GenielabsOpenSource/spine-animation-ai@main/examples/sombrero/sombrero.png
  - https://cdn.jsdelivr.net/gh/GenielabsOpenSource/spine-animation-ai@main/LICENSE
- 使用文件：完整版 Sombrero 角色（`sombrero.json` + `sombrero.atlas` + `sombrero.png`）：10 个部件 / 16 骨 / 10 槽 / 1 个 `idle` 循环（2.000 s）。
- **未使用**：同目录的 `skeleton.json` / `skeleton.atlas` / `skeleton.png` —— 上游的“简化骨架版”（15 骨/12 个纯色矩形/6 个简单动画；肢体本来就分离，且不含真实角色贴图）。最初误用了它，导致奇怪的“头在身体前、腿分离”截图；现已从本工程移除。
- 许可：**PolyForm Noncommercial License 1.0.0**，Copyright (c) 2025 Spine Animation AI Contributors。
  - 许可全文：`assets_src/LICENSE`（4005 B）
  - 许可说明：https://polyformproject.org/licenses/noncommercial/1.0.0/
  - **仅限非商业用途**；不得直接或间接用于商业收入。若需商用，请替换资产或联系原作者授权。
  - 本工程仅使用导出的数据文件（JSON/atlas/PNG），不包含 Spine Runtime / Spine 编辑器；转换与运行时均为 StoneEngine 自研。

## 文件完整性（SHA256，大写）

| 文件 | 字节 | SHA256 |
|---|---:|---|
| assets_src/sombrero.json | 10929 | B7938C5685670BDF8B12B233DD32D1B9DA482DC107D67E5A1AB2DBB62519EF5C |
| assets_src/sombrero.atlas | 1081 | CDA84D476C558C02F94B51676A0F0427C7AF58EF676BF2B5B13A8428DBF3F8C0 |
| assets_src/sombrero.png | 3815830 | 60ACFC18DD492730D4705A0B33222D03F18737765D03455DDFB687A8575E7A90 |
| assets_src/LICENSE | 4005 | 5C6DCDA76CF9F56E9C8EF27E033D6DA0D7F855FB10B4420B7D06E43976DB2419 |
| Data/Content/SpineSombrero/sombrero.skel | 11970 | 23E7D973E6CB914E52D581CA355DAFF24C0A89BCEDEFE8F7A3E4C372EF27CBEE |
| Data/Content/SpineSombrero/sombrero_atlas.skatlas | 1107 | 7C254139028C8876AF3175EC6BB513D9A9CE58DCA67EAF04640258559D631DD5 |
| Data/Content/SpineSombrero/sombrero_tex.png | 3815830 | 60ACFC18DD492730D4705A0B33222D03F18737765D03455DDFB687A8575E7A90 |

> 转换后 `sombrero_tex.png` 与源 `sombrero.png` 字节相同（仅重命名/资源名对齐）；`sombrero_atlas.skatlas` 第一行页名已由导入器/手工对齐为 `SpineSombrero/sombrero_tex`（对应 assets.json Texture2D 资源名）。

## 上游元数据（sombrero.json）

- `skeleton.spine = "4.2"`，`skeleton.hash = "sombrero_idle"`，AABB: x=-250, y=0, width=500, height=950
- 16 bones, 10 slots, 1 skin(default), 10 region attachments, 1 animation `idle`（2.000 s），无 events/constraints。
- 部件：`torso`、`right-arm`、`left-hand`、`waist`、`head`、`hat`、左右大腿/小腿/脚（10 个 region）。
- 字体/贴图：`sombrero.png` 4096×2048，10 个 atlas region。

## 导入报告摘要（assets_src/sombrero.import.txt）

- `status: PASS`；`errors=0, skipped=0, warnings=4`（另有 3 条 INFO）
- `counts: animations=1 atlasPages=1 atlasRegions=10 attachments=10 boneTimelines=14 bones=16 regionAttachments=10 skeleton=1 skins=1 slots=10`
- 4 条 `CURVE_X_CLAMPED`：Spine overshoot Bezier 的 `cx2` = 1.225 / 1.225 / 1.4 / 1.05 超出 Stone 冻结范围 [0,1]，导入器钳制到 1.0（保留 y 超调；时间分布为近似）。
- 8 元逐分量 translate curve 已由导入器拆成 `translateX` / `translateY` 标量通道（见 26-spine-import.md 更新）。
- `SKELETON_AABB_XY_IGNORED`：源 `skeleton.x=-250, y=0` 是 AABB 元数据，不是根偏移；旧导入器把它取反写进 Stone 根偏移（x=250），导致角色相对节点原点整体右移 250、锚点落到画面左下。现导入器固定 `skeleton.x=0,y=0`（保留 width/height），节点原点回到真实 skeleton root。
- 复导后 `sombrero.skel` 新 hash `23E7D973…27CBEE`（11970 B）；场景 3 个实例设 `Anchor=BottomCenter` / `Pivot=[0.5,1]`（沿用 Sprite 的 PivotPreset 枚举/0..1 交互，按锚点位置映射；脚底中心）。
