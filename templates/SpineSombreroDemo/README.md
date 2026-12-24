# SpineSombreroDemo — 免费 Spine 完整角色示例（新工程）

> **独立新工程**：`templates/SpineSombreroDemo/SpineSombreroDemo.smgproj`（Editor 可直接打开；已由 Editor 构建/校验/运行）。
> **纯自研运行时**：解析/渲染/多轨全部用 `StoneEngine.Skeletal`；**没有引入 Spine Runtime 或任何第三方运行时**。
> **资产许可：PolyForm Noncommercial 1.0.0（仅非商业用途）** — 详见 [许可与来源](#许可与来源)。

![SpineSombreroDemo 截图（1280×720，帧 45）](evidence/screenshot-frame045.png)

---

## 1. 这个工程是什么

- 从网络下载免费 Spine 4.2 示例角色 **Sombrero** 的**完整版**（上游 `examples/sombrero/sombrero.json` + `sombrero.atlas` + `sombrero.png`，见 [assets_src/SOURCE.md](assets_src/SOURCE.md)）。
- 用自研转换器 `tools/StoneEngine.SpineImport` 转为 Stone 数据：
  `Data/Content/SpineSombrero/sombrero.skel` + `sombrero_atlas.skatlas` + `sombrero_tex.png`。
- 新工程 `MainScene`：**3 个完整 Sombrero 角色**（Left / Center / Right，共享同一 `SkeletonData`），都播放 2 秒 `idle` 循环，
  以 **0 / 0.6 / 1.2 秒错峰**（开场自动 `Seek`）；1280×720 画面内全部完整显示。
- 控制脚本 `SpineSombreroDemo.Scripts.SombreroShowcase`：
  - `P`：暂停 / 继续（暂停时把每个 `SkeletonRenderer.TimeScale` 设 0）
  - `R`：重播并恢复错峰
  - `1` / `2` / `3`：0.5× / 1× / 2× 速度
- 工程模块：`rendering, script, resources, animation, skeletal`。
- **节点锚点（沿用 Sprite 的锚点枚举/归一化交互，按锚点位置映射）**：`SkeletonRenderer.Anchor`（`PivotPreset`：TopLeft / TopCenter / TopRight / MiddleLeft / Center / MiddleRight / BottomLeft / BottomCenter / BottomRight / Custom）+ `Pivot`（0.0–1.0 归一化，按 setup 内容包围盒；X 0=左→1=右，Y 0=上→1=下）。3 个实例默认设 **`Anchor=BottomCenter` / `Pivot=[0.5,1]`**（锚点=脚底中心）；当前用户场景保留了手动调整的 `Sombrero_Center Anchor=Center` 与新增的 `矩形` Sprite（见 §7）。**TopRight 现在就是内容右上角**（`Pivot=[1,0]`）；上一版照搬 Sprite 的“内容方向”反向映射已修正。节点 Transform 位置即锚点，编辑器 Gizmo/旋转环落在这里。检查器「锚点」是下拉预设，选 Custom 才显示「轴心」X/Y（0..1，越界夹紧）。渲染/DebugDraw 按 `(v − AnchorPoint) × Flip × NodeWorld`（`AnchorPoint` = setup 包围盒上的 Pivot 点）。
- **按包围盒选中**：`ScenePicker` 现在对 `SkeletonRenderer` 节点调用 `TryGetWorldPickBounds`（当前姿态 region/mesh 的 world AABB，含 Anchor/Flip/节点变换），点击角色任意部位即可选中；`EditorOverlay` 的选中框也画同一 AABB（不再只能点中脚底中心 10px 兜底）。

> **为什么之前那张图很诡异？** 第一次误用了上游同目录的 **`skeleton.json`**：它是“简化骨架版”（仅 15 骨、12 个纯色矩形、无腰部/颈部、肢体本来就分离且 6 个简单动画），
> 不是完整角色；而且完整版 `sombrero.json` 当时会被导入器的两个限制拦住（translate 8 元逐分量 curve、overshoot 的 cx>1）。现已改用完整 `sombrero.json` 并修复导入器，见第 4 节。旧 `skeleton.json` 不在本工程内。

## 2. 文件

```text
templates/SpineSombreroDemo/
├─ SpineSombreroDemo.smgproj                 # 新工程
├─ CSharpProject-NET8.0/
│  ├─ SpineSombreroDemo.Scripts.csproj
│  ├─ SpineSombreroDemo.Scripts.slnx
│  └─ Scripts/SombreroShowcase.cs            # P/R/1/2/3 控制 + 错峰
├─ Data/
│  ├─ Content/
│  │  ├─ assets.json                         # SkeletonData / SkeletonAtlas / Texture2D
│  │  └─ SpineSombrero/
│  │     ├─ sombrero.skel                    # 11,972 B；16 骨/10 槽/10 region/1 动画 idle
│  │     ├─ sombrero_atlas.skatlas           # 页名 SpineSombrero/sombrero_tex
│  │     └─ sombrero_tex.png                 # 4096×2048（3.8 MB）
│  └─ Scenes/MainScene.scene.json            # 相机 + ShowcaseHost + 3 个 Sombrero SkeletonRenderer
├─ assets_src/
│  ├─ sombrero.json / sombrero.atlas / sombrero.png   # ★ 下载的完整角色原始文件
│  ├─ LICENSE                                # PolyForm Noncommercial 1.0.0（原文）
│  ├─ SOURCE.md                              # 来源/URL/commit/SHA256/许可
│  └─ sombrero.import.txt                    # StoneEngine.SpineImport 最终报告（PASS）
├─ evidence/                                 # 截图/校验/运行/脚本日志
└─ README.md
```

## 3. 构建 / 运行 / 验证（2026-12-20 实测）

```powershell
# 构建（仓库根；Editor 是 WinExe 会立即返回，等 Builds 时间戳刷新）
& src/Editor/StoneEngine.Editor/bin/Debug/net8.0-windows/StoneEngine.Editor.exe --build templates/SpineSombreroDemo --config Debug
# 产物：Builds/Debug/SpineSombreroDemo/SpineSombreroDemo.exe + .gpkg + .spak

$exe = "templates/SpineSombreroDemo/Builds/Debug/SpineSombreroDemo/SpineSombreroDemo.exe"
& $exe --validate --log-dir .temp/spine-sombrero-validate    # PLAYER_VALIDATE_PASS errors=0 warnings=0
& $exe --smoke=120 --shot .temp/spine-sombrero-shot.png --shot-frame=45 --log-dir .temp/spine-sombrero-shot
```

- **构建**：Editor 管线成功产出新三包（当前 gpkg ≈ 3.78 MB，含 3.8 MB 贴图）。
- **`--validate`**：exit 0 / `PLAYER_VALIDATE_PASS errors=0 warnings=0`（`evidence/validate.log`）。
- **`--smoke=90`**（不带 shot）：exit 0，`PLAYER_SMOKE_PASS frames=90`（`evidence/smoke90.player.log`）。**`--smoke=120/130 --shot`** 同样 exit 0（`evidence/smoke120-frame45.launch.log` / `smoke130-frame105.launch.log` 尾部为 `Player 退出码：0`；`--shot` 模式日志以 `[Shot] 已保存 BackBuffer` 结束，不打印 SMOKE_PASS 标记）；两张截图正常。
- **两帧截图**：`evidence/screenshot-frame045.png`（上方）与 `evidence/screenshot-frame105.png`：3 个完整角色入镜、姿态随 idle 推进变化。
- **脚本**：`evidence/showcase-script.log` 显示已发现 3 个 `SkeletonRenderer` 并错峰；P/R/1/2/3 输入逻辑已编译运行（按键路径未自动按键测试，人工 F5 可验）。
- **锚点/包围盒日志**：`evidence/showcase-script.log` 记录 `Anchor=BottomCenter, Pivot=(0.50,1.00), AnchorPoint=(-44.2,24.5)`；左实例世界包围盒 `min=(-514.1,-332.2) max=(-205.9,285.0)`（= 节点 x −360 ±154，y −332..285）。这就是 `ScenePicker` 的命中框，`EditorOverlay` 选中框同源；运行日志确认它非空且完整覆盖角色。
- **Editor 取证截图**：`evidence/editor-selection-anchor.png`（`Editor.exe --project=... --select=Sombrero_Right --smoke=150 --shot=...`）显示：右侧角色被完整世界 AABB 选中框框住（hat 顶到鞋底），Transform Gizmo/旋转环位于脚底中心（BottomCenter 锚点）。
- 3 个实例共享同一份 `SpineSombrero/sombrero` `SkeletonData`；每个角色完整连续（头/手/腰/腿均正确连接，hat、躯干、手臂、腿脚齐全）。

## 4. 转换与导入器修复（可复现）

```powershell
dotnet run --project tools/StoneEngine.SpineImport -c Debug -- --spine templates/SpineSombreroDemo/assets_src/sombrero.json --atlas templates/SpineSombreroDemo/assets_src/sombrero.atlas --out templates/SpineSombreroDemo/Data/Content/SpineSombrero/sombrero.skel --out-atlas templates/SpineSombreroDemo/Data/Content/SpineSombrero/sombrero_atlas.skatlas --atlas-name SpineSombrero/sombrero_atlas --skeleton-name SpineSombrero/sombrero --report templates/SpineSombreroDemo/assets_src/sombrero.import.txt
```

- 导入报告（`assets_src/sombrero.import.txt`）：**status PASS**；`animations=1, boneTimelines=14, bones=16, slots=10, regionAttachments=10, atlasRegions=10, skins=1`；`errors=0, skipped=0, warnings=4`（另 3 INFO）。
- 导入后把 `sombrero_atlas.skatlas` 第一行页名改为 `SpineSombrero/sombrero_tex`（对应 `assets.json` 的 Texture2D 资源名）；贴图文件 `sombrero_tex.png`。
- **本轮修复的导入器问题**（真实 Spine 4.2 导出暴露）：
  0. **AABB `skeleton.x/y` 被误当根偏移**：Spine 的 `skeleton.x=-250,y=0` 是 AABB 元数据（不参与骨骼变换）；旧版取反写成 Stone `skeleton.x=250`，把整只角色右移 250，于是节点原点（根）落在画面的左下角。现改为 `skeleton.x=0,y=0`（保留 width/height）并记 `SKELETON_AABB_XY_IGNORED` INFO；节点原点回到真实 skeleton root（Sombrero 为脚底中央附近），再由 `Anchor` 精确对齐到脚底中心。
  1. **8 元逐分量 Bezier curve**（Spine 4.2 对 translate/scale/shear 的每轴独立控制点）：旧版只接受 4 元；现支持在双分量时间轴上解析，并**自动拆成 `translateX`/`translateY`（或 `scaleX`/`scaleY`、`shearX`/`shearY`）标量通道**，各自保留 4 元 curve。
  2. **overshoot 曲线 `cx1/cx2 > 1`**（本角色 4 条：head/hat/left-shoulder/left-hand-bone）：Stone 冻结格式规定 `cx∈[0,1]`；导入器现把超范围 x **钳制到 [0,1]** 并记 `CURVE_X_CLAMPED` WARN（保持 y 超调；时间分布为近似）。示例报告 4 条该 WARN。
- 其余 4 条 curve 为 4 元、均在范围内，原样保留；未引入任何 Spine runtime。
- 自测 `--self-test` 仍为 **SPINEIMPORT_SMOKE_PASS 153**；Selftest fixtures 的 `skeleton.x/y` 均为 0，不受 AABB 修正影响。

## 5. 许可与来源

- 上游仓库：[GenielabsOpenSource/spine-animation-ai](https://github.com/GenielabsOpenSource/spine-animation-ai)
- commit：`702b71689cac826efee942ee4564fef9560d6ef8`（main，2026-08-26）
- 使用文件：`examples/sombrero/sombrero.json`（完整角色+idle）、`sombrero.atlas`、`sombrero.png`；许可文件来自仓库根 `LICENSE`。
- **许可：PolyForm Noncommercial License 1.0.0**，Copyright (c) 2025 Spine Animation AI Contributors。
  - 原文：`assets_src/LICENSE`（4005 B）
  - 说明：https://polyformproject.org/licenses/noncommercial/1.0.0/
  - **仅限非商业用途**；不得直接或间接用于商业收入。商业使用请替换资产或联系原作者授权。Software provided “as is”, see LICENSE.
- 本工程不包含/不依赖 Spine Runtimes 或 Spine 编辑器；Spine 是 Esoteric Software LLC 的产品/商标，与本工程无关。
- 文件字节数/SHA256 见 [assets_src/SOURCE.md](assets_src/SOURCE.md)。

## 6. 限制

- 资产为 **PolyForm NC（非商业）**，非 CC0/CC-BY。
- 上游完整 Sombrero 只有 **1 个 `idle` 动画**（2 秒循环，16 骨/10 region 附件）；不包含 walk/run 等（那些属于简化 `skeleton.json` 的 6 个示意动画）。
- 4 条 overshoot 曲线 x 被钳制为 1.0（时间近似、y 超调保留）；其余曲线原样。
- 未测试按键交互的自动化输入（仅编译/运行/发现/截图；可人工 F5 测试 P/R/1/2/3）。
- 3 个实例均播放同一 `idle`（错峰 0/0.6/1.2s）；不是多个不同动画。
- 本工程是示例工程（`templates` 约定：不是新建项目入口/模板来源），不得当新项目模板复制。

## 7. 附：同层 Sprite + Skeleton 的 RT 自我采样告警修复（2026-12-20）

- 用户场景：在当前 `MainScene` 的 `Default (50)` 层新增了一个矩形 `Sprite`（`矩形`、`EngineContent/Shapes/rectangle`）；`Sombrero_Center` 的锚点保留用户设置的 `Center`。
- 现象：`Default` 层有 `SkeletalMeshRenderer` + `SpriteRenderer` 两个批次后，每帧出现 `[RenderManager] 检测到 RT 自我采样...`。
- 根因：`RenderGroup` 在第 2 个批次起于层内 `GetNextOutputTarget()` ping-pong 到另一个 RT；`RenderLayerChain` 仍用进入本层时捕获的 `outputTarget` 比较 `wroteOwnTarget`，误判“未写本层 RT”，触发告警并多切一次双缓冲（画面自动纠正，仍可正常显示）。
- 修复：`RenderManager.RenderLayerChain` 的 `wroteOwnTarget` 改为对 **RenderGroup 返回后的当前 target** 比较。
- 验证（保留用户场景/矩形）：`--smoke=120` **exit 0 / PLAYER_SMOKE_PASS**；RT 告警 **0**（修复前 90 帧 24 次）。证据：`evidence/rt-self-sample-before.player.log`、`evidence/rt-self-sample-after.player.log`、`evidence/screenshot-current-with-rectangle.png`（3 个 Sombrero + 矩形同屏）。

## 8. 骨骼状态机与只读详情预览（2026-12-20）

- **骨骼状态机**：`Data/Content/AnimationStateMachines/sombrero_fsm.asm` 是本工程用「资产 → 新建 → 骨骼状态机…」/ 只读预览面板「据此新建骨骼状态机…」从 `sombrero.skel` 自动生成的示例（Sombrero 只有 1 个动画 `idle`，所以是单状态；多动画骨骼会每个动画生成一个状态）。生成后可在既有 `.asm` 图编辑器中改状态/过渡；`clip` 下拉已包含工程内 `.anim` 与骨骼动画名。
- 运行时把 `AnimationStateMachineComponent` 挂到带 `SkeletonRenderer` 的同一节点，并选择 `.asm`（如 `AnimationStateMachines/sombrero_fsm`）即可。
- 打开只读详情预览：资产 → 骨骼预览…，或 `Editor.exe --project=... --skeleton-viewer=<sombrero.skel> --smoke=120 --shot=...`。新三栏：左动画/皮肤/插槽；中时间轴+贴图/线框预览（「贴图」复选框，默认开；无纹理自动回退线框；滚轮缩放、中键/右键拖动平移、双击重置；播放会实时推进；骨骼叠加=父→子层级连线+局部+X短轴箭头+关节）；右页签「骨骼（树+局部/世界变换）/ 动画（轨道明细）/ 约束 / 概览」。详见 [28 文档](../../docs/CodeWiki/28-skeletal-state-machine-and-viewer.md)。
- 截图证据：`evidence/skeletal-state-machine-graph.png`（生成后的图编辑器，含 `动画剪辑（.anim / 骨骼）` 字段）、`evidence/skeletal-detail-viewer.png`（只读详情三栏，线框）、`evidence/skeletal-detail-viewer-textured.png`（贴图预览 + 播放推进 0.883s + 内容包围盒修复）。
