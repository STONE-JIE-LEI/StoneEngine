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
| `SceneViewport/EditorViewportController.cs` | `PickRequested` 从 `Action<Vector2>` 扩为 `Action<Vector2, Vector2>`（视口局部拾取坐标 + 窗口屏幕坐标，用于弹窗锚点）。 |
| `EditorApp.SelectionPick.cs`（新） | 原匿名拾取 lambda 的具名 `HandleViewportPick`；选择穿透状态机：`SelectionPickerOpen/Hits/Anchor/ContextScene/SelectionAtOpen`、`ChooseSelectionPickerHit`、`CloseSelectionPicker`、`ShowSelectionPickerForProbe`；`SelectNode` 开头先收起列表。 |
| `UI/SelectionPickerPanel.cs`（新） | 鼠标旁候选列表面板：主题化窗体、标题/命中数/排序方向徽标/无边框关闭、行悬停与选中高亮、名称截断、图层+Order 元信息、点行选中、Esc/×/点外/切换场景/外部改选时收起。 |
| `UI/EditorUi.cs` | `UiFlags.SelectionPenetrate`（默认关）、`UiFlags.SelectionOrder`（默认 `Descending`）；「视图」菜单加「选择穿透」「选择顺序」；`Draw()` 末尾置顶绘制候选面板。 |
| `Data/EditorProject.cs` + `EditorApp.ProjectOps.cs` | 新字段 `SelectionPenetrate` / `SelectionOrderDirection`，随 `SyncEditorStateToProject` / `ApplyProjectEditorState` 往返；旧工程缺省 = false/0。 |
| `EditorApp.SelfCheck.cs` + `EditorApp.SelectionPickSelfCheck.cs`（新） | 4.6AN 真实节点 + 真实相机回归；4.6AL 旧断言同步为新排序语义。 |
| `tools/StoneEngine.ConsoleVerify/EditorPropertyFieldTests.cs` | `PF-PICK-01..03` 纯键比较测试。 |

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

- 未用真实鼠标点选候选行 / Esc / 点外（本会话 Editor 的 CUA 不稳定）；行点击状态机由 SelfCheck
  `ChooseSelectionPickerHit` 覆盖，弹窗布局/排序由 `--panel=selection-picker --shot` 真实启动截帧覆盖；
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
  （`assets/editor-selection/selection-picker-{desc,asc}.png`）。
