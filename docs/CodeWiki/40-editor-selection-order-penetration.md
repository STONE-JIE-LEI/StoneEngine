# 40 · 编辑器节点选择顺序（图层 → Order）与「选择穿透」

> 日期：2026-12-27（Asia/Shanghai）
> 分支：`feat/editor-property-fields`
> 关联：[03-rendering.md](03-rendering.md) 叠放次序、[39-editor-ui-redesign.md](39-editor-ui-redesign.md) 编辑器 UI

## 40.1 需求与结论

用户要求：

1. 编辑器选择节点的顺序按**图层 → 对象的 Order 值**排序，**与左侧层级面板的节点顺序无关**；正序 / 倒序做成选项给用户选择。
2. 增加「选择穿透」：鼠标点击区域命中多个节点时，开启后**在鼠标旁边显示该区域全部节点列表面板**。

实现结论：

- 视口左键选择不再使用层级父子路径（旧 `NodeOrdering.ComparePaths`），改为统一排序键：
  **节点最上层可渲染项的图层绘制顺序（`RenderLayer.Order`）→ 该渲染项的 `Order` → 节点名 → Guid**。
  后两键只是「完全相等时的确定性兜底」，不读取父/子/兄弟/场景顺序。
- 默认 **倒序**：图层绘制顺序高 → 低；同层 Order 高 → 低（= 画面最上层优先，与旧行为直觉一致）。
  **正序**：图层低 → 高；同层 Order 低 → 高（= 画面最底层优先）。
- 方向选择同时作用于**普通点选**（取排序后第一项）与**选择穿透候选列表**（按该方向排列）。
- 「选择穿透」默认关；开启后：
  - 命中 1 个节点 → 仍直接选中；
  - 命中多个节点 → **不立即改选**，在鼠标点击位置旁弹出「选择穿透」列表；点行才选中对应节点并收起；
  - `Esc` / 右上角 `×` / 点击面板外 / 其它选择动作（切换标签、Undo/Redo、层级选择等）都会收起；
  - 列表行显示「节点名」+「图层名 + 对象 Order」；当前选中节点高亮；标题行有命中数与「倒序/正序」标签；
  - 面板靠右/靠下时自动翻到点击点左/上方，并夹在工作区内；命中超过 8 项时列表内滚动。
- 两个选项都随工程保存（`.smgproj` 新增 `SelectionPenetrate`、`SelectionOrderDirection`，旧工程缺省 = 关 / 倒序）。

## 40.2 入口

`视图 → 选择穿透`（勾选，默认关）
`视图 → 选择顺序 → 倒序 / 正序`（单选，默认倒序）

菜单项的说明只放悬停提示（`TopTip` / `SetTooltip`），不在菜单正文加括号说明。

## 40.3 排序键细节

- 「节点最上层可渲染项」= 节点自身（若实现 `IRenderable<IRenderer>`，如 `CanvasNode`）与启用的可渲染组件中，
  先按 `Visible` 优先、再按 `(Layer.Order, Order)` 取最大者；这样多渲染组件节点不会被错误地按低层/低 Order 排序。
- 若节点没有可见可渲染项但仍有可渲染项（隐藏的 Sprite 等）：取全部可渲染项中 `(Layer.Order, Order)` 最大者；
  这样被隐藏但仍能被拾取到的节点也有稳定键。
- 完全没有可渲染项的节点（纯 Transform / Root 标记等）：回退 `(RenderLayer.Default, 0)`。
- 完全相同键：`节点名`（Ordinal）→ `Guid`，因此与场景树/快照/层级面板顺序无关，重复点击结果稳定。
- 命中判定沿用旧 `ScenePicker` 规则（Sprite 包围盒、TileMap 精确格、Skeleton 世界 AABB、Canvas 屏幕/世界包围盒、
  10px Transform 兜底），只替换「排序」；`node.Enabled=false` 与编辑器自由相机仍排除。
- 跨场景：所有编辑场景的命中一起汇总后按同一套键排序（不再因场景列表先后提前返回）。

## 40.4 实现位置

| 文件 | 变化 |
|---|---|
| `SceneViewport/ScenePicker.cs` | 新增 `SelectionOrderDirection`、`ScenePickerHit`、`PickAll`（单场景/跨场景）与纯比较器 `CompareSelectionKeys`；`Pick` 改为取 `PickAll` 首项；旧重载保留（新增可选 `direction` 参数）。移除 `OrderPathOf` / `NodeOrdering.ComparePaths` 的拾取路径。 |
| `SceneViewport/EditorViewportController.cs` | `PickRequested` 从 `Action<Vector2>` 扩为 `Action<Vector2, Vector2>`（视口局部拾取坐标 + 窗口屏幕坐标，用于弹窗锚点）；`SelectionPickerOpen` 期间跳过视口左键拾取，避免点候选行时底层视口再抢一次拾取。 |
| `EditorApp.SelectionPick.cs`（新） | 原匿名拾取 lambda 的具名 `HandleViewportPick`；选择穿透状态机：`SelectionPickerOpen/Hits/Anchor/ContextScene/SelectionAtOpen`、`ChooseSelectionPickerHit`、`CloseSelectionPicker`、`ShowSelectionPickerForProbe`；`SelectNode` 开头先收起列表。 |
| `UI/SelectionPickerPanel.cs`（新） | 鼠标旁候选列表面板（**最终版见 §40.8**）：自绘标题行（列表图标 + 选择穿透 + 命中数药丸 + 排序方向药丸 + 自绘关闭）、两行式候选卡片（单选圆点 + 节点名 + 图层彩色徽标 / 缩进 Order 小字）、行悬停/按下/选中三层状态、名称截断、点行选中、Esc/×/点外/切换场景/外部改选时收起；打开帧 `SetNextWindowFocus` 置前；点外用**面板外矩形**判定（不再依赖 `IsWindowHovered`，见 §40.7）。 |
| `UI/EditorUi.cs` | `UiFlags.SelectionPenetrate`（默认关）、`UiFlags.SelectionOrder`（默认 `Descending`）；「视图」菜单加「选择穿透」「选择顺序」；`Draw()` 末尾置顶绘制候选面板。 |
| `Data/EditorProject.cs` + `EditorApp.ProjectOps.cs` | 新字段 `SelectionPenetrate` / `SelectionOrderDirection`，随 `SyncEditorStateToProject` / `ApplyProjectEditorState` 往返；旧工程缺省 = false/0。 |
| `EditorApp.SelfCheck.cs` + `EditorApp.SelectionPickSelfCheck.cs`（新） | 4.6AN 真实节点 + 真实相机回归；4.6AL 旧断言同步为新排序语义；`STONE_PICK_AUTOCLICK` 真实 ImGui 点击链路取证（见 §40.7）。 |
| `tools/StoneEngine.ConsoleVerify/EditorPropertyFieldTests.cs` | `PF-PICK-01..03` 纯键比较测试。 |
| `Engine/StoneEngine.ImGui/ImGuiSystem.cs` | 仅新增 `[自检/取证] SelfCheckMouseOverride` 静态覆盖（null = 真实 `Mouse.GetState()`）；用于无真实鼠标环境下走通 ImGui 悬停/按下/松开。 |

## 40.5 验证

### 构建

Engine / Editor / SelfCheck / ConsoleVerify / Scaffold 全部 exit 0、**0 errors**（最终日志见
`.temp/property-fields/pick-final-*.log`）。

### 无头回归

- **ConsoleVerify**：`2553 PASS / 7 FAIL`；失败集合与基线完全一致（`SD01, SD02, SD05, SD09, SD10, SD11, P4V17h`）；
  `PF_*` **90 PASS / 0 FAIL**（原 87 + `PF-PICK-01..03`）；`EDITOR_PROPERTY_FIELDS_ALL_PASS`。
  - `PF-PICK-01`：Background(0)/Order500 仍排在 Default(50)/Order2 之后（倒序），正序反向；
  - `PF-PICK-02`：同层 Order 7 vs 3 → 倒序 7 优先、正序 3 优先；
  - `PF-PICK-03`：同层同 Order → 名字/Guid 兜底，交换入参结果严格相反，不依赖层级。
- **Editor SelfCheck `--selfcheck --smoke=90`**：exit 0，**88 行 / 67 PASS / 0 FAIL / 0 未处理异常**（原 86/65，新增 2 行 PASS）。
  （`--smoke=400` 同样 exit 0：**89 行 / 68 PASS / 0 FAIL**；多出的 1 行来自更长冒烟的后处理面板收尾。）
  `4.6AN`（真实节点 + 真实相机 + `ScenePicker.PickAll` + 拾取状态机）：
  - 探针 A = Background 层 / Order 500；B = Default 层 / Order 2；**C 是 A 的子节点** = Default 层 / Order 9999；
  - 倒序索引必须 `C < B < A`；正序必须 `A < B < C`；
  - 再把 C 改 Order 7、A 改 Order 1 → 倒序仍为 C（子节点不被父节点低 Order 压住）；
    再把 C 改 Order 3、A 改 Order 9 → 倒序为 B（父节点高 Order 不抬升子节点），直接证明与层级无关；
  - 选择穿透关：`HandleViewportPick` 直接选中列表首项、不弹列表；
  - 选择穿透开：多命中弹出列表、命中数/顺序与 `PickAll` 一致、不立即改选；`ChooseSelectionPickerHit(B)` 后选中 B、列表关闭；
  - 探针、选中、开关在 `finally` 全部还原，不写工程。
- **4.6AL** 旧断言已同步为「图层 → 对象 Order」语义（不再断言子节点不越级/父槽位整体前移）。

### 实帧截图

取证命令（`--panel=selection-picker` 会在视口内扫描命中数最多的点并打开真实候选列表；
`STONE_SELECTION_PROBE_ORDER=asc` 取正序）：

```powershell
$exe = 'src\Editor\StoneEngine.Editor.SelfCheck\bin\Debug\net8.0-windows\StoneEngine.Editor.exe'
$proj = 'D:\StoneEngine\.temp\property-fields\baseline\project\2d-TestProject\2d-TestProject.smgproj'
& $exe "--project=$proj" --select=dir_light --panel=selection-picker --smoke=150 '--shot=D:\...\selection-picker-desc.png'
$env:STONE_SELECTION_PROBE_ORDER='asc'
& $exe "--project=$proj" --select=tabletop --panel=selection-picker --smoke=150 '--shot=D:\...\selection-picker-asc.png'
```

**倒序（默认）**：`dir_light`（Lighting 层 / Order 2）排第一并高亮；随后 Default 层的 `Root`、`MainCameraNode`（同层同 Order
按名字倒序兜底）；`tabletop`（Background 层 / Order 1）最后：

![选择穿透列表 · 倒序](assets/editor-selection/selection-picker-desc.png)

**正序**：`tabletop`（Background 层）排第一并高亮；Log 输出
`selection-picker: hits=4 ... order=asc first=tabletop[Background:1]`，与倒序
`first=dir_light[Lighting:2]` 形成对照。两行以上时排序键直接写在行右侧（图层名 + 对象 Order）；
行悬停只做高亮，不再弹 tooltip 覆盖紧接着的下一行：

![选择穿透列表 · 正序](assets/editor-selection/selection-picker-asc.png)

### 未做

- 未用物理鼠标点选候选行（系统级输入授权超时）；改为用 `ImGuiSystem.SelfCheckMouseOverride` 覆盖鼠标状态，
  走完整 `ImGui.Selectable` 悬停/按下/松开 → `ChooseSelectionPickerHit` 真实 UI 点击链路（见 §40.7），
  悬停/按下/松开分别跨至少 2 次真实 ImGui 出帧；
- 未做节点多选 / 框选——本轮只改变「单次左键的选择顺序」和「重叠区域候选列表」；
- 命中集合仍沿用旧拾取判据（因此原点 10px 兜底的 Root / MainCameraNode 等也会进入候选，如果它们在该区域）；
  是否需要只保留「可见可渲染节点」可在后续按产品反馈再收窄。

## 40.6 首版 UI 反馈修正

首版把「图层顺序 / 对象 Order / 场景」放在行悬停 tooltip 里：鼠标移到某行时 tooltip 会盖住紧邻的下一行
（用户截图里第二行 `tabletop` 被完全遮住），看起来像列表错位/文字重叠。已修正：

- **移除行悬停 tooltip**：行内已直接显示「节点名 + 图层名 + 对象 Order」，无需重复说明；悬停只保留行高亮；
- **标题行重排**：`选择穿透` + 命中数居左；`正序/倒序` 改成低对比圆角状态徽标（不是按钮）；关闭 `×`
  去掉方形描边，只在悬停时出现淡底；标题行底部加细分隔线；
- 选中行（蓝色底 + 左侧 2px 强调条）与悬停行高亮保持；截图已替换为修正后的无遮挡版本
  （`assets/editor-selection/selection-picker-{desc,asc}.png`，现为 §40.8 的卡片式最终版）。

## 40.7 第二次反馈：点候选项选不到节点（真实点击链路根因与修复）

用户反馈「点列表里的选项选不到具体节点」。为定位，给 `ImGuiSystem` 加了仅取证用的
`SelfCheckMouseOverride`，并加了 `STONE_PICK_AUTOCLICK=1` + `STONE_PICK_AUTOCLICK_ROW`：
在真实候选面板上依次喂鼠标（悬停行 → 按下 → 松开，均按真实出帧推进，兼容失焦 10fps 的 `InactiveRepaint`）。

### 根因

旧「点外面关闭」逻辑：

```csharp
if (!chooseRequested && !justOpened && !awaitingRelease
    && ImGui.IsMouseClicked(Left)
    && !ImGui.IsWindowHovered(ImGuiHoveredFlags.ChildWindows))   // ← 错
    closeRequested = true;
```

自动点击的按下帧日志：

```text
[picker-dbg] row=1 hover=True clicked=False itemClicked=True mouse=<890, 508> down=True
[picker-dbg] outside ... mouseClicked=True mouseDown=True winHovered=False choose=False
```

即：行的 `IsItemHovered/IsItemClicked` 都是 true，但**按下帧 `IsWindowHovered(ChildWindows)` 为 false**
（ImGui 在鼠标按下时不会把该窗口当作普通 hover 窗口）。于是旧逻辑在**按下帧**就设置了 `closeRequested`，
把面板关掉了；而 `ImGui.Selectable` 的点击是在**松开帧**才返回 true，`ChooseSelectionPickerHit` 永远没机会执行。
表现就是：点选项 → 面板关了/闪烁 → 选中还是旧节点，甚至被底层视口又拾取一次成别的节点。

### 修复

1. **点外判定改为面板外矩形**（`UI/SelectionPickerPanel.cs`）：
   `mouseInsidePanel = io.MousePos ∈ [winPos, winPos + (width, height))`；
   鼠标在面板内（标题、徽标、候选行、关闭按钮）时绝不当作「点外面」；只有面板矩形外的左键才关闭。
2. **选择穿透打开期间禁止视口左键拾取**（`SceneViewport/EditorViewportController.cs`）：
   `pickerOpen = app.SelectionPickerOpen`，拾取条件追加 `&& !pickerOpen`；避免点候选行时底层视口
   因上一帧 hover 状态滞后而再发一次 `PickRequested`，重写候选/改选别的节点。点面板外第一下只负责收起列表。
3. **打开帧置前**：`SelectionPickerJustOpened` 时 `ImGui.SetNextWindowFocus()` 并去掉 `NoFocusOnAppearing`，
   真实点击路径下候选窗口明确位于最前并接收输入。
4. 保留 `SelectionPickerAwaitingRelease`：打开列表的那次左键未松开前不判定点外。

### 自动点击验证（修复后）

```powershell
$env:STONE_PICK_AUTOCLICK='1'          # 走真实 ImGui 悬停/按下/松开；默认点第 2 行（Root）
$env:STONE_PICK_AUTOCLICK_ROW='3'      # 点第 4 行（用户截图里的 tabletop）
& $exe "--project=$proj" --select=dir_light --panel=selection-picker --smoke=150
```

结果（`.temp/property-fields/picker-autoclick-fixed-row1.log` / `-row3.log`）：

```text
# 行 1：Root（Default / 0）
[取证] picker-autoclick: hover row1 center=(890,509) expected=Root[Default/0]
[取证] picker-autoclick: mouse down
[取证] picker-autoclick: mouse up
[取证] picker-autoclick PASS: open=False selected=ca31ff9b-... expected=ca31ff9b-...
# 行 3：tabletop（Background / 1）——用户截图里的目标行
[取证] picker-autoclick: hover row3 center=(890,567) expected=tabletop[Background/1]
[取证] picker-autoclick: mouse down
[取证] picker-autoclick: mouse up
[取证] picker-autoclick PASS: open=False selected=1f28506c-... expected=1f28506c-...
```

修复前同一流程为 `FAIL: open=True/False selected=旧节点`；修复后 `open=False` 且
`selected == expected`。带 `--shot` 的自动点击后截图（picker 已收起，层级/检查器显示 `tabletop` 已选中）：

![自动点击 tabletop 后：选中与检查器同步](assets/editor-selection/selection-picker-after-click.png)

### 备注

- 自动点击覆盖的是真实 ImGui 输入队列、真实 `Selectable` 命中/ActiveId、真实 `ChooseSelectionPickerHit → SelectNode`；
  唯一替代的是物理鼠标（取证环境系统输入授权不可用）；
- 点面板外第一下只收起列表、不穿透选场景节点（`pickerOpen` 期间视口拾取抑制）；这是有意的防穿透行为。

> 后续（2026-12-27）：节点包围盒改为随节点旋转变化（选中框/拾取 AABB）；见
> [41-editor-rotated-node-aabb.md](41-editor-rotated-node-aabb.md)。

## 40.8 面板 UI 重构：两行式候选卡片（第三版）

用户反馈旧面板仍然乱（单行平铺、右侧裸文本 `Default 4`、`倒序` 深色小方块、带框的 `×`、整体扁平）。
本轮在保留全部行为（排序、点击选中、点外 / Esc / 切换场景收起）前提下重构视觉：
> **后续（2026-12-27，第四版 §40.9）**：本节版式保留，但修正了真实像素偏移根因（行起点用了
> `SetCursorPos` 的窗口原点而不是内容原点）、全部几何取整到像素、文字按墨迹中心对齐；下方截图已更新为
> 像素对齐后的版本。v2 的原始截图不再保留，差异见 §40.9 的修复前/后对照。

### 标题行
- 自绘 24px 强调色淡底「列表图标」（三条横线）+ `选择穿透` + 命中数药丸（强调色淡底 + 蓝字）；
- 右侧 `倒序/正序` 低对比药丸（状态展示；悬停看排序键），最右自绘**无边框 X**（悬停淡底圆角，不再画 ImGui 按钮方框）；
- 标题下细分隔线。

### 候选行（`InvisibleButton` + `ImDrawList` 完全自绘的两行卡片）
- 第一行：**单选圆点**（选中 = 强调色实心 + 深色圆心；未选 = 细描边圆环）+ 节点名 + 右侧**图层彩色药丸徽标**
  （圆点 + 图层名；Background 灰蓝 / Default 蓝 / Foreground 绿 / Lighting 琥珀 / PostProcessing 紫 / UI 青）；
- 第二行：缩进的 `Order N` 小字（0.8× 字号，弱化但直接可读排序键）；
- 选中：强调色淡底（悬停 0.24 / 按下 0.30）+ 左侧 3px 强调条 + 实心单选；悬停/按下：白色轻叠层；
  行内缩进 2px 留 4px 卡片间距；
- 两行卡片 50px 高，最多显示 6 行，超出在列表内滚动；面板宽 340px；靠边翻转/工作区夹取/锚点偏移不变；
- 行内已含排序键，仍然**没有行悬停 tooltip**；排序药丸与关闭按钮的 tooltip 只在标题行小区域，不遮候选行。

### 不变的行为
- `InvisibleButton` 仍走真实 ImGui 按下/松开 → `Clicked → ChooseSelectionPickerHit`；
- 点外**面板外矩形**判定、`SelectionPickerAwaitingRelease`、`pickerOpen` 期间视口拾取抑制、打开帧 `SetNextWindowFocus` 全部保留；
- `SelfCheckMouseOverride` 自动点击回归：新卡片行 1（Root）与行 3（tabletop）均 PASS
  （`row1 center=(864,426)` / `row3 center=(864,526)`，真实 `InvisibleButton` 点击路径）。

### 最终截图

fresh layout 下 `--panel=selection-picker --select=... --shot=...`；取证时把 ImGui 指针停在点击锚点（面板外），
避免自动化环境里真实光标压在别面板上、底层 tooltip 盖到面板（真实用户点击时指针本就在锚点处）。
`--panel=selection-picker` 的取证等待从第 8 帧改为第 20 帧且要求视口矩形稳定（新工程无 imgui.ini 时第 8 帧仍是旧布局）。

**倒序**（`dir_light` Lighting / Order 2 选中；随后 Root、MainCameraNode 为 Default，tabletop 为 Background）：

![选择穿透 · 倒序（局部）](assets/editor-selection/selection-picker-v3-desc-crop.png)

![选择穿透 · 倒序（整窗）](assets/editor-selection/selection-picker-desc.png)

**正序**（`tabletop` Background / Order 1 选中）：

![选择穿透 · 正序（局部）](assets/editor-selection/selection-picker-v3-asc-crop.png)

![选择穿透 · 正序（整窗）](assets/editor-selection/selection-picker-asc.png)

### 验证
- Engine / Editor / SelfCheck / ConsoleVerify / Scaffold 全部 0 errors；
- ConsoleVerify `2557 PASS / 7 FAIL`（失败集与基线一致）、`PF_*` 94/0；
- SelfCheck `--selfcheck --smoke=90` → 89 行 / 68 PASS / 0 FAIL（含 4.6AN 选择顺序+穿透状态机、4.6AO 旋转 AABB）；
- 自动点击 `STONE_PICK_AUTOCLICK=1`（默认行 2 Root）与 `STONE_PICK_AUTOCLICK_ROW=3`（tabletop）均
  `PASS: open=False selected==expected`。

## 40.9 像素对齐修正（第四版）：行起点原点 + 整数像素栅格 + 墨迹中心

用户反馈「元素绘制还是存在位置偏移，能不能按像素标准对齐？」——确实不是审美问题，而是**真实坐标错误**。
本轮按实测像素重新校准，修复前/后对照如下（1.75× UI 缩放；修复前为用户原图裁切）：

![修复前：行整体左移/上移，卡片贴左边缘并压住图标底部；标题墨迹比图标/药丸低约 2px](assets/editor-selection/selection-picker-before-pixel-fix.png)

![修复后：行与标题共用 content 原点，左右留白对称、图标/药丸/文字中心对齐（1.75×；4 命中时 3 行 + 滚动条）](assets/editor-selection/selection-picker-v3-175-crop.png)

### 根因 1（主要偏移）：`SetCursorPos` 是「窗口左上角」原点，不是内容原点

`SelectionPickerPanel` 用 `WindowPadding = (padX, padY)` 后，标题/图标从 `contentOrigin = winPos + (padX, padY)` 起绘制；
但候选列表之前写的是：

```csharp
ImGui.SetCursorPos(new Vector2(0f, headerH));   // ❌ 行起点 = winPos + (0, headerH)
ImGui.BeginChild("##selection_hits", new Vector2(innerW, listH), ...);
```

ImGui 的 `SetCursorPos` 相对窗口 `Pos`（不含 padding），不是相对 `WindowPos + WindowPadding`。临时日志实测（1.75×）：

```text
win=(714,356)  content=(735,372)  headerH=60
row0: rowMinF=(714,416)   ← 期望 (contentX, contentY+headerH) = (735,432)
```

即所有候选卡片/单选点/节点名/Order/徽标整体 **左移 padX=21px、上移 padY=16px**：
卡片左边贴到面板左边缘（左边距 3px、右边距 ≈ 2*padX+...），并向上压进标题行（1.75× 下卡片顶 y=416，
而 42px 图标底为 y=423，图标下半被卡片覆盖）；`name` 比 `title` 左 21px。用户截图中「标题 x≈115 vs 节点名 x≈98、
hover 卡片贴左、radio 比 header 内容靠左」正是这个偏移。

**修复**：候选列表改为 `SetCursorScreenPos(new Vector2(contentX, contentY + headerH))`（行/标题/图标共用同一像素内容原点）。
修复后日志：`row0: rowMinF=(735,432) = (contentX, contentY+headerH)`。

### 根因 2：标题/计数/排序文字按「行盒中心」摆放，字形墨迹比行盒中心低 ~2px

ImGui 以行盒顶为文本锚点；CJK/拉丁可见墨迹中心通常在行盒中心下方（1.75× 实测标题墨迹 y 110..129 中心 119.5，
而图标/计数药丸/X 中心 117.5 → 低 2px）。本轮统一 `InkOffset(fontSize) = round(0.035 * fontSize)`：
所有控件（图标、药丸、X、单选点、卡片）先求得整数像素中心，再由 `TextTopForInkCenter` 反推文本顶 Y，
使**墨迹中心 = 控件中心**。

### 根因 3：125% / 175% 缩放下的小数坐标与奇偶中心

旧版所有坐标 = `逻辑值 × s`（如 `34 * 1.722 = 58.5`、`7 * 1.722 = 12.05`），矩形边界落在半像素上、
奇数宽高的中心落在 `.5`，导致边缘发虚与 1px 漂移。本轮：

- 所有逻辑尺寸先乘缩放再 **四舍五入到整数像素**（`Px()` 远离零取整）；窗口位置/尺寸也取整；
- 宽、高、header 高、row 高、图标/关闭按钮/pill 高取**偶数** → 中心恒为整数像素；卡片高 = rowH − 2*inset 也为偶数；
- 全部圆角矩形、圆点、分隔线、X 线段坐标只用整数；字号用 ImGui 当前实际 `GetFontSize()`（`--ui-scale=1.75` 启动时
  字体 31.5px，实际 layout 取 `fs=31`、`lineH=31`，`s=31/18=1.722`，所以 50px 行高 → 86px，而不是 88）；
- 单行/两行布局以整数 `cardCenterY` 为中心：`nameInkCenter = cardCenterY − lineH/2`、
  `orderInkCenter = cardCenterY + lineH/2`、`radioY = cardCenterY`、`badgeTop` 使徽标中心 = nameInkCenter。

### 1.75× 实测对齐结果（修复后）

| 元素 | 坐标/中心 | 对齐结论 |
|---|---|---|
| 面板内容原点 | `contentX = 735, contentY = 372` | 标题、列表共用 |
| 列表首行 | `(735, 432)` | = contentX, contentY + headerH(60) |
| 图标底 | x735..776, y381..422，中心 y=401.5 | 42×42（偶数） |
| 标题墨迹 / 排序墨迹 | 中心 y=401.5 / 401.5 | 与图标、药丸、X 同高 |
| X 墨迹 | 中心 y=402.0（整数圆心） | ≤0.5px |
| 选中卡片 | x738..1257, y435..514，中心 y=474.5 | 左右 3px 内缩；无滚动条时对称 |
| 单选圆点 | 中心 (761.5, 474.5) | 与卡片中心同高 |
| 节点名墨迹 | 中心 y=460.5；x794 起（标题 x792 起） | 与徽标同高、与标题左对齐 |
| Order 墨迹 | 中心 y=491.0；x794 起 | 与节点名同左边缘 |
| 图层徽标 | 中心 y≈461 | 与节点名墨迹中心对齐 |

1× 实测：`icon center=(729.5,342.5)`、`title ink=(785.5,343.0)`、`close ink=(1022,343)`、`radio=(748,387)`；
自动点击记录的候选行中心从旧版 `(864,426)`/`(864,526)` 变为 `(876,435)`/`(876,535)`——正好是 **+padX=12、+padY=9**
（旧版行整体偏移的直接证据）。新中心下真实 `InvisibleButton` 点击：行 1 Root、行 3 tabletop 均 PASS。

### 同时修正：高缩放下不再超出底部状态栏（按可用高度决定行数/上下翻转）

1.75× 下 4 命中时整表高度 = 4×86 + 2×16 + 60 = 440px；旧版位置 356 + 440 = 796 越过底部状态栏（794），导致
4 行全部显示但最后一行被状态栏/窗口裁掉。现在：

- 可用底 = `WorkPos.Y + WorkSize.Y − 8 − 24`（预留固定 24px 状态栏），可用顶 = `WorkPos.Y + 8`；
- 按锚点上下可容纳的行数（`(space − 2*padY − headerH) / rowH`）取较大侧，最多 6 行；若下方放不下且上方更宽裕则翻到上方；
- 1.75×、4 命中、锚点 (686,328)：下方可容纳 3 行 → 显示 3 行 + 滚动条，面板 y=356..706，完整落在状态栏上方；
  用户截图那种 2 命中 → 2 行全部显示（面板高度 16+60+172+16=264px），无滚动条；
- 1× 时 4 命中全部显示（面板 252px），行高 50、卡片 46px。

### 验证

- Engine / Editor / SelfCheck / ConsoleVerify / Scaffold：0 errors；
- ConsoleVerify：`2557 PASS / 7 FAIL`（失败集合同基线）、`PF_*` 94/0；
- SelfCheck `--selfcheck --smoke=90`：exit 0，`89 行 / 68 PASS / 0 FAIL`（含 4.6AN 选择穿透状态机、4.6AO 旋转 AABB）；
- 自动点击回归（改后坐标）：`STONE_PICK_AUTOCLICK=1` 行 1 Root、`STONE_PICK_AUTOCLICK_ROW=3` 行 3 tabletop 均
  `PASS: open=False selected==expected`；
- 1× 截图：`selection-picker-{desc,asc}.png` 与 `selection-picker-v3-{desc,asc}-crop.png`；
  1.75×：`selection-picker-v3-175.png` / `selection-picker-v3-175-crop.png`。

