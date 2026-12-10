# StoneEngine GUI 专项交接

> 更新时间：2026-10-27（第三十七轮：**GUI 数据绑定（单向）**；基线 ConsoleVerify **1211 PASS / 0 FAIL**）  
> 适用阶段：M5「GUI 最小编辑器」+「GUI 可视化编辑」+「布局适配/多选布局工具」+「控件扩展」+
> 「主题/字体/事件/无头构建」+「宿主一致性」+「主题资产/富文本/页条/DPI/脚本化输入」+
> 「编辑界面重构」+「全量控件/ToolTip/输入隔离」+「`.comc` 组合控件」+「组合实例缩放策略」+「组合实例覆盖」+「引用完整性」+「实例外观自持」+「预览缩放/设计尺寸工具」+「缩略图」已完成。  
> **下一任务**：组合控件第二阶段（§8 后续项）——按 `docs/GUI-COMPOSITE-PHASE2-PLAN.md` 推进，
> **阶段完成**：S1–S6 全部落地（S7 参数/槽位按方案 §3 不做）。后续按实际使用反馈再开新一轮。  
> 建议下一轮对话先读本文件 §0、§2，再读 `交接文档.md` §0.4、`计划.md`、`docs/CodeWiki/15-editor.md` 的 GUI 章节。

---

## 0. 归档摘要（2026-10-25，给组合控件开发）

- **基线**：ConsoleVerify **1211 PASS / 0 FAIL**（含 `GUICOMPOSITE` 28 项 + `COMCREF` 1 项）；selfcheck exit 0
  （含独立组合控件编辑器 PASS）；Debug/Release 0 错误；
  无头构建 + Player `--validate`/`--input-script`/smoke PASS（`.comc` 裁剪 + 组合内按钮回调）。
- **当前 GUI 编辑能力**：
  - 显式进入（检查器 UIDesktop「编辑」按钮 → `BeginGuiEditMode`，选中 GUIDesktop 不自动进）；
  - 右侧检查器 = 界面资产 + 基础/类型专属/事件三栏；字段竖排；颜色默认读主题色；资源用下拉；
  - 控件树只保留搜索+右键菜单；Tooltip 与根面板同级显示 `[提示层]`；
  - 17 类控件可直接添加/编辑 + 组合控件实例；Label/CheckBox 自动尺寸；ToolTip 非视觉、构建提升 Desktop 顶层；
  - 视口拖动/缩放/多选/页条/对齐；F6 预览禁用编辑菜单/拖放/叠加层；GUI 编辑只渲染不触发事件；
  - 文件→保存工程（Ctrl+Alt+P）保存场景/界面/布局。
- **不可破坏的约定与坑**：见本文 §2.23–2.29 与 `交接文档.md` §0.4.4（尤其 `Push` 不执行、
  `.gui` 空值=默认、`GuiEditSession` 唯一模型、自动尺寸/非视觉 ToolTip、编辑输入门控、
  组合控件每实例深拷贝/环检测/layoutOnly）。
- **组合控件已交付（改版）**：`.comc` 资产（`GuiAssetKind.CompositeControl`）+ 实例
  `Composite` + `properties.template`；Toolbox「创建组合控件…」+ 名称模态 + 独立编辑器
  （自带 Desktop/RT、根面板可改色/拖尺寸、自由加已知控件/嵌套、保存回 Content）；
  运行时 `GuiTemplateResolver`/deep clone/坐标烘焙/环检测/深度 16；检查器组合控件下拉/「按组合控件尺寸」、
  树 `[组合控件 …]`。schema 仍 **v5**（v1–v4 可读）。见 §2.29 与 `docs/GUI-COMPOSITE-PLAN.md`。

---

## 1. 一句话状态

GUI 设计器采用类似 Visual Studio WinForms 的编辑布局：**右侧检查器 = 界面资产（可展开）+ 选中控件
全部属性/事件**；**控件列表（Toolbox）** 常驻菜单、可拖到视口添加控件；**控件树只保留右键菜单操作**。
数据格式/撤销/运行时行为不变；schema **v6**（v1–v5 可读）新增 `.comc` 组合控件 + 实例缩放策略。基线：
ConsoleVerify **1211 PASS / 0 FAIL**、selfcheck exit 0（含工具箱落点/独立组合控件编辑器/实例缩放/实例覆盖/引用修复/预览缩放断言）、
无头构建 + Player validate/smoke PASS（`.comc`）。

---

## 2. 已完成内容

### 2.1 资产格式与运行时

- 文件扩展名：`.gui`（内容为 JSON；旧 `.gui.json` 兼容读取）。
- 资产位于工程 `Data/Content/`，作为普通 Content 资产参与构建、`assets.json` 清单和打包。
- **schema v5**：
  - 公共字段不变（type/name/x/y/width/height/text/visible/enabled/fontSize/inputTransparent/backgroundColor/children）；
  - `properties`（v2）：类型专属属性表；
  - `scaleMode`（v3，资产级）：`None`（默认，1:1）/ `Fit`（等比缩放居中）/ `Stretch`（拉伸铺满）；
  - `anchor`（v3，控件级）：`AnchorStyles` 文本（`Right`/`All`/`Center`/`Left,Right`…）；
  - `theme` / `font` / `fontSize`（v4，资产级）：内置主题名、字体资产名、默认字号；
  - `font`（v4，控件级）：覆盖默认字体；
  - `events`（v4，控件级）：事件键 → `[EventCallback]` 方法名；
  - `tooltip`（v4 可选，控件级）：悬停提示文本，空值不写盘 → `Control.ToolTipText`；
  - **`.comc`（v5）**：`GuiAssetKind.CompositeControl`，由扩展名推断；根 Panel 背景/输入穿透/字号
    原样保留（不再有 `composite` 字段）；`Content` 下任意子目录均可放，Toolbox 递归发现。
  - `Composite` 节点（v5）：`type=Composite` + `properties.template`（canonical 去 `.comc`）；
    实例 `children` 被忽略；旧 `.gui` 模板名在 canonical 化时兼容去后缀。
  - v1–v4 旧档读取兼容（缺字段 = 默认），保存时自动升到 v5；旧构建会拒绝 v5（避免静默丢实例）。
- 模型：`GuiTreeAsset` / `GuiNodeData` / `GuiPropertySchema` / `GuiDesignTransform` / `GuiAnchors` /
  `GuiThemes` / `GuiFonts` / `GuiControlEvents` / `GuiTreeSerializer` / `GuiTreeBuilder` /
  `GuiControlFactory` / `GuiTreeLayout` / **`GuiComposite`** / **`GuiTemplateResolver`** /
  **`GuiCompositeInstance`**。
- `UIDesktop.GuiAsset`（`ScenePropertyAssetType.Gui`）在 Initialize 时经 `IResourceManager.Load<string>`
  读取并构建控件树；`ReloadGuiAsset()` 可热重载；F6/F5 共用同一运行时路径。
- PictureBox 图片资产经 `GuiTextureResolver`（`UIDesktop` 传 `IResourceManager.Load<Texture2D>`；编辑器活预览同源解析）。
- `.gui` 根 Panel 默认：`InputTransparent = true`、透明背景、空白区域不挡游戏输入。
- `.comc` 根 Panel：用户控件表面，背景空 = 主题默认，`InputTransparent` 默认 false；实例内容根保留该外观。
- 输入层 `UIInputLayer` 只有 `ITextInputControl` 聚焦时才吞键盘/动作轴。

### 2.2 支持控件（17 种）

```text
Panel, GroupBox, Button, Label, CheckBox,
TextBox, InputBox, TextArea, NumericUpDown, TrackBar,
ComboBox, ListBox, PictureBox, HorizontalProgressBar,
TabControl, RichTextBox, ToolTip
```

另有 **TabPage**（只能作为 `TabControl` 的子节点存在，不在「添加控件」列表里）。

公共可编辑属性（面板 + 视口）：

```text
类型（只读）、名称、X/Y/宽/高（自动尺寸控件除外）、文本、悬停提示(tooltip)、
可见、启用、字号、输入穿透、背景色(#RRGGBB/#RRGGBBAA，默认跟随主题)
```

容器：`Panel` / `GroupBox` 可递归子控件；其它控件的子项会告警忽略。
`ToolTip` 是非视觉覆盖层：添加时强制根层，构建时提升 Desktop 顶层，树中与根面板同级。

类型专属属性（schema 驱动，存 `.gui` 的 `properties`）：

| 控件 | 属性 |
|---|---|
| Panel | 自动滚动 |
| GroupBox | 标题颜色 |
| Button | 前景色、悬停背景色、边框粗细、文本对齐 |
| CheckBox | 初始勾选、前景色、勾选标记色 |
| Label | 前景色 |
| TextBox | 前景色、只读、最大字符数 |
| InputBox | 前景色、只读、最大字符数、高亮横线、文本对齐 |
| TextArea | 前景色、文本对齐 |
| NumericUpDown | 最小值/最大值/步进/小数位/初始值 |
| TrackBar | 最大/最小/刻度/初始值/方向/轨道色/滑块色 |
| ComboBox | 列表项（每行一项）、选中索引、前景色 |
| ListBox | 列表项、选中索引、选择模式、前景色 |
| PictureBox | 图片资产（下拉）、缩放模式、着色、翻转、内边距、边框粗细 |
| HorizontalProgressBar | 最大值/当前值/填充色/内边距/边框粗细 |
| TabControl | 选中页索引、页边框、页条方向、页最大宽度 |
| TabPage | 标签前景色、选中标签前景/背景色、选中标记色 |
| RichTextBox | 基准字号、内边距、只读、文本对齐、前景色、行距 |
| ToolTip | 显示层级/首次延迟/切换延迟/显示时长/最大宽度/冒泡/跟随/光标偏移/文本色 |

事件（`GuiEventKeys.For`）：click 全控件；CheckBox checkedChanged；TextBox/InputBox/RichTextBox
textChanged；NumericUpDown/TrackBar/HorizontalProgressBar valueChanged；TrackBar 另有 scroll；
ComboBox/ListBox/TabControl selectedChanged。

### 2.3 编辑会话（Phase A）

`src/Editor/StoneEngine.Editor/Gui/GuiEditSession.cs`：

```text
Asset / Uri / Root / Selection（多选，最后一个是主选中）
Dirty / Status / CommandStack / Clipboard
Changed(GuiChangeKind) —— Selection | Properties | Structure | Reload
StructureDirty（活预览据此决定重建还是就地写回）
```

- 面板（`GuiEditorPanel`）与视口（`GuiViewportController` / `EditorOverlay`）**共用同一个会话**；
  会话由 `EditorApp.GetOrCreateGuiSession(uri)` 按资产路径池化，重开面板不丢撤销栈/未保存改动。
- 结构性命令用**对象保留**的插入/移除/重排（不做整树快照替换）⇒ 撤销/重做后选中引用、
  映射表、面板指针都不会失效。
- 撤销命令：`GuiLayoutCommand`（一次拖拽 = 一条，多选也一条）、`GuiValueCommand<T>`（面板字段）、
  `GuiInsertNodeCommand` / `GuiRemoveNodeCommand` / `GuiReorderNodeCommand` / `GuiCompositeCommand`。
- 属性编辑用「**激活帧快照 + 失焦帧入栈**」（与图编辑器 `TrackEdit` 同款），拖拽/输入过程不会
  一帧一条撤销记录。
- `CommandStack` 新增 `NextUndo` / `NextRedo`，会话按命令类别刷新活预览。

### 2.4 视口直接操作（Phase B）

`src/Editor/StoneEngine.Editor/SceneViewport/GuiViewportController.cs`：

- 屏幕 → 设计坐标：视口 RT 像素 1:1（UI 层铺满 RT，不做缩放），与叠加层绘制天然一致。
- 左键：
  - 单选时先命中 8 个手柄（角/边中）→ 缩放；
  - 命中控件 → 选中（Ctrl 追加/切换）并拖动；
  - 空白 → 框选（Ctrl 追加）。
- 拖动/缩放全部入撤销栈；松手才入栈，拖拽中只刷活预览。
- 与场景拾取分工：`EditorApp.GuiEditMode` 为真时 `EditorViewportController.PickRequested` 直接返回，
  `GizmoController.Update` 整块早退；相机中键平移/滚轮缩放仍可用。
- `EditorOverlay`：设计框 + 控件框（隐藏控件暗显）+ 悬停高亮 + 选中高亮 + 手柄 + 对齐参考线 + 框选矩形。
  - 选中框以**会话资产的设计矩形**为准（Label 这类运行时会按文本自适应尺寸的控件不会让框乱跑）。
  - 修复旧叠加层的嵌套错位：子控件用 `AbsoluteLocation`（`Location` 是相对父容器的）。

### 2.5 布局增强（Phase C）

- 网格吸附（`UiFlags.GuiSnapEnabled` / `GuiSnapStep`，默认开、8px）。
- 对齐吸附：左/中/右、上/中/下 对齐到兄弟控件与父容器边/中线，并画参考线；
  缩放只对齐被拖动的边（对边固定），不会整框跳。
- 多选 + 框选 + 整体拖动；`Ctrl+A` 全选、`Esc` 清空选中。
- 复制/粘贴（`Ctrl+C` / `Ctrl+V`）：粘贴到主选中容器内（否则同级），+8 偏移、重名自动改名、
  一次撤销整体回退。
- 同级重排：上移/下移/置底/置顶；树面板搜索过滤；根控件可选、不可删。
- 设计尺寸（designWidth/Height）可编辑 + 「根铺满设计尺寸」；叠加层画设计框。
- 关闭面板时若有未保存改动 → 「保存并关闭 / 放弃 / 取消」确认（程序化关闭不弹）。

### 2.6 属性 schema（Phase D）

`src/Engine/StoneEngine.GUI/GuiPropertySchema.cs`：

- `GuiPropertyDef`：Key / Label / Kind（Bool/Int/Float/Text/Color/Enum/Asset/MultiLine）/ 默认值 /
  枚举候选 / 数值范围 / **Apply(Control, string, GuiTextureResolver?)**。
- ★ **保存、加载、面板 UI 三处共用同一张表**，不要再在面板里堆 `if (type == "Button")`。
- 取值统一存 `GuiNodeData.Properties`；空/缺键 = 未设置（用控件/主题默认，**不把默认值写进资产**）。
- 构建器与活预览共用 `GuiTreeBuilder.ApplyToControl`：属性只在**一处**生效，不会"编辑器能存、运行时不认"。
- 运行时健壮性修复：`ListBox` / `ComboBox` 在**未挂载桌面**时填选项会因 `Font` 未解析 NRE，
  曾导致资产里的下拉项全部丢失 —— 现在未挂载时跳过折行/用默认行高，挂载时（`OnGotDesktop`）重新折行。
- `CheckBox.Checked` 增加公开可写入口（资产初始化与点击路径一致地触发事件）。

### 2.7 设计分辨率适配与锚点（v3，Stretch 唯一化于第六轮）

- `GuiDesignTransform`（纯值类型 + 纯函数）：`ScaleX/ScaleY/OffsetX/OffsetY`，
  `Compute(designW, designH, targetW, targetH, mode)`：
  - `None`：恒等（1:1，旧行为）；
  - `Fit`：等比 `min(tw/dw, th/dh)`，再在目标内**居中**（只给根加偏移，子控件保持相对父坐标）；
  - `Stretch`：两轴各自缩放。
- `GuiTreeBuilder.ApplyToControl` 按变换写 `Location/Size`：根 = 偏移 + `X*scale`，子控件 = `X*scale`；
  `FontSize`（显式设置的非 0 值）随 `min(scaleX, scaleY)` 缩放。
- **Stretch 是唯一模式（第六轮）**：资产加载/保存强制 `scaleMode = "Stretch"`（None/Fit 迁移并写告警），
  构建/重适配也固定用 Stretch；面板只显示「Stretch（唯一模式）」。旧 Fit/None 的数学仍保留在
  `GuiDesignTransform.Compute` 里（纯函数/自检用），但不再是可编辑模式。
- **锚点**：`GuiNodeData.Anchor`（文本）→ `Control.Anchor`；在布局写完之后应用，让 `Anchor` setter
  以缩放后的实际矩形为基准捕获边距。容器/窗口尺寸变化时按 Left/Right/Top/Bottom/Center 规则调整。
- 编辑器的「目标尺寸」取**视口 RT**（UI 实际绘制的地方）→ WYSIWYG；Player 取 BackBuffer（窗口）。
  两者都按 Stretch 铺满各自目标表面，所以同一资产在编辑器和运行时"看起来一样"。
- **窗口 resize 自动重适配**：`Desktop.UpdateTransform`（ClientSizeChanged / DeviceResetting）在
  `PerformLayout` 后触发 `Desktop.LayoutChanged`；`UIDesktop` 订阅它，按新的表面尺寸重算变换，
  用 `GuiTreeBuilder.ApplyTree(..., recaptureAnchors: true)` **就地**重写布局（不重建控件树，
  文本输入/焦点/滚动状态都保留），并重新捕获锚定边距（下次 resize 不会按旧比例跳）。
- 单测基线：`GUIADAPT`（变换/往返/构建缩放/Fit 偏移/字号/锚点/旧档迁移/多选布局/BOM）+ `GUIHOST`。

### 2.8 TabControl / TabPage / RichTextBox（资产化）

- 树模型：`TabControl` 的 `children` 只能是 `TabPage`；页的 `children` 是页内容（坐标**相对页面内容区**）。
  `TabPage.text` = 页标签；非 TabPage 子节点会被忽略并写告警。
- 构建：`GuiTreeBuilder` 对 TabControl 特判——每页 `new TabPage(tab, label)` + `AddTabPage`，
  页内子控件挂到页上；页就位后再重放一次 TabControl 专属属性（`selectedIndex` 需要页已存在）。
- 编辑器：
  - 「添加页」按钮（选中 TabControl 或其页时出现）；TabControl 至少保留一页（删最后一页会被拒绝）；
  - 新 TabControl 默认自带 Page1；选中 TabControl 时「添加控件」落到最后一个页；
  - **页面区域用运行时矩形**：`GuiPageLayout` 把 TabPage 的实际 `AbsoluteLocation/Size`（含页条高度）
    换算回设计坐标，注入 `GuiEditSession.RectOverride`；未选中页由 `VisibleOverride` 隐藏
    （叠加层不画、命中不拾取）。TabPage 自身不可拖动/无手柄（位置由 TabControl 决定）。
- RichTextBox：`text` 就是 BBCode 源（`[b]`/`[i]`/`[color=#RRGGBB]`/`[size=N]`/`[align=]`），
  面板对 `RichTextBox`/`TextArea` 用多行编辑框；专属属性走 schema。
- 运行时健壮性：未挂载时 `TabPage.TextSize/PageSize` 用估算尺寸（资产构建阶段 `AddTabPage` 会读字体），
  挂载后 `OnGotDesktop/OnFontChanged` 按真实字体重排页条；竖排页的标签折行在未挂载时跳过。
- `UIDesktop.ReloadGuiAsset()` 现在会 **Invalidate 资源缓存**——以前 `IResourceManager.Load<string>`
  命中旧缓存，热重载/重新适配看着"没生效"。

### 2.9 多选整体缩放 + 对齐/等间距

- 视口：选中 ≥2 个控件时显示**外接框手柄**，拖手柄按比例整体缩放（`GuiTreeLayout.ScaleRect`），
  一次拖拽 = 一条 `GuiLayoutCommand`（名称「缩放 N 个控件」）。
- 面板「对齐」菜单（≥2 个）：左/水平居中/右、上/垂直居中/下；
  「水平/垂直等间距」（≥3 个）：首尾不动、中间间隙均分（`GuiTreeLayout.AlignRects/DistributeRects`）；
  都是纯函数 + 一条撤销命令。
- 多选时属性面板只编辑主选中，但视口拖动/缩放会作用于全部选中。

### 2.10 渲染隔离（关键修复，不要回退）

`UIDesktop` 渲染曾导致编辑器所有 Gizmo 消失，根因在渲染管线：

1. `RenderManager` 把 `OutputToTexture=false` 的 UI 层作为最后一层直写 BackBuffer，绕过了编辑器视口 RT；
2. `UIRenderer` 强制把 Viewport 改为全屏 BackBuffer 且未恢复；
3. UI 层写离屏 RT 时没有先 blit 输入纹理。

已修（本轮未改动）：

- `PresentTarget != null`（编辑器视口化）时所有层都输出到 RT，禁止末层直写 BackBuffer；
- `UIRenderer` 保存/恢复 `Viewport` + `ScissorRectangle`；
- UI 层先 blit `InputTexture` 到输出 RT，再绘制 Desktop；
- selfcheck：`UIDesktop 渲染后视口 RT 保持 PASS`。
  ★ 注意：该断言挂在 `RenderManager.Rendered` 上；本机 selfcheck 的**绘制帧率很低**
  （约每 20–30 个 Ticking 帧才 Draw 一次），所以这条日志不是每次运行都出现（跑几次会看到），
  这是环境绘制节奏问题，不是回归。

### 2.11 主题 / 字体资产（v4）

- **主题**：`GuiThemes` 内置 `Dark`/`Light`/`MidnightBlue`/`WarmDark`（空 = 跟随全局）。
  构建时 `GuiTreeBuilder.ApplyAssetAppearance(desktop, asset)` 先设 `Desktop.Theme`，再建控件。
- **字体**：
  - 资产级 `font` + `fontSize`：`GuiFonts.ResolveBase` 按 (资产, 字号) 缓存并 `FontLoader.LoadTtfBytes`；
    `ApplyAssetAppearance` 在构建前设 `Desktop.DefaultFont` → 控件挂载时各自克隆实例（改一处字号不串味）。
  - 字节来源由宿主注入 `GuiFonts.FontBytesProvider`（运行时 `UIDesktop`、编辑器 `EditorApp` 都用
    `IResourceManager.Load<byte[]>`）；缺失/异常 → 回退**指定字号**的内置字体并写告警。
  - 控件级 `font`：`ApplyToControl` 用 `GuiFonts.ResolveFor`（按控件缓存克隆）；缺失 → 保持继承。
- 面板：工具栏「主题 / 字体 / 默认字号」+ 属性区「控件字体」；改动走
  `Notify(GuiChangeKind.Reload)` → 活预览**重建**（`StructureDirty` 对 Reload 也置位）。
- 单测：`GUILOOK`（主题解析 / 字体缺失安全回退 / v4 往返 / v3 兼容）。

### 2.12 控件事件绑定（v4）

- 模型：`GuiNodeData.Events`（键 = `GuiEventKeys`，值 = 方法名）。
  支持的事件：`click`（所有控件）、`checkedChanged`（CheckBox）、`textChanged`（TextBox/InputBox/RichTextBox）、
  `valueChanged`（NumericUpDown）、`selectedChanged`（ComboBox/ListBox/TabControl）。
- 运行时：`GuiControlEvents.AttachAll(map, owner, dispatcher)` 在构建/重建后给每个控件**只挂一次**
  （弱表）；处理器在事件触发时**实时读取** `data.Events`，所以编辑器改方法名不需要重建。
- 分发：`IGuiEventDispatcher`；`UIDesktop.EventDispatcher`（实例）或
  `UIDesktop.DefaultEventDispatcher`（`SceneAssets.GuiEventBridge` 由模块初始化器装入）。
  `GuiEventBridge` 用 `ScriptEventMethodReflection` 先试 `(Node)` 再试无参，`Node` 参数注入 GUIDesktop 节点。
  ★ 为此 `StoneEngine.SceneAssets` 增加了对 `StoneEngine.GUI` 的项目引用（GUI 不反向依赖，无环）。
- 编辑器：`GuiLivePreview.EventOwner/EventDispatcher`；面板每个事件一行「输入框 + 选…（方法下拉）」，
  选项来自 `InspectorPanel.EventCallbackOptions`。方法名只存字符串（脚本热重载友好）。
- 单测：`GUILOOK`（事件键 / 勾选/选中项/选中页分发 / 方法名活改 / 无 dispatcher 安全空转）。

### 2.13 无头构建入口（`--build`）

```powershell
StoneEngine.Editor.exe --build <工程目录或 .smgproj> [--config Debug|Release] [--profile 配置名]
```

- 与 F5 共用 `PlayBuildService`；不创建窗口/游戏循环。`HeadlessBuild`：
  解析工程（目录/文件、多个工程要求显式指定）→ `PlayBuildPlanner` 入口/清单 →
  `HeadlessBuild.CreateRegistry()`（与编辑器同源扫描，避免裁剪误删）→ `PlayBuildService.Build`。
- 退出码：0 = 成功、1 = 构建失败、2 = 参数/异常；最后一行 `HEADLESS_BUILD_PASS` / `HEADLESS_BUILD_FAIL`。
- 输出：`<工程>/Builds/<Config>/<项目名>/`，可直接接 Player `--validate` / `--smoke=N`。
- 本轮验证：最小临时工程 + v4 `.gui`（Light + 字体资产 + 事件）→ `HEADLESS_BUILD_PASS`，
  Player `[GUI] 控件树《Look》构建成功：1 个根控件 / 4 个控件` + `PLAYER_SMOKE_PASS frames=45`。

### 2.14 编辑器宿主一致性 + 根面板固定 + 非编辑隐藏（第六轮）

**问题 1/3（加载即正确、工作区域与显示一致）**：编辑器把 UI 绘制进视口 RT，但 `Desktop` 以前按 BackBuffer
布局/命中 → 未选中 GUIDesktop 时布局按 BackBuffer 算，F6/编辑态命中按窗口坐标算，二者都偏。

- `Desktop.SurfaceSizeOverride`：表面尺寸覆盖（编辑器 = 视口 RT，Player/独立运行 = null → BackBuffer）。
  变化触发 `UpdateTransform` → `LayoutChanged` → `UIDesktop.RefitToTargetSize`（就地重适配）。
- `Desktop.PointerOffset`：鼠标屏幕坐标 → 表面坐标的平移（视口面板原点；Player = 0），
  `ScreenLocationToDesign` / `DesignLocationToScreen` / `ScreenRectToDesign` 全部计入。
- `EditorApp.SyncGuiHost()`（每帧）：遍历 `Scenes.Current` 里的 `UIDesktop`，设置表面/指针
  （`ViewportTarget` 尺寸、`ViewportScreenRect` 原点）→ 加载场景、F6、编辑态三处同口径。

**问题 2（根面板固定语义）**

- 资产归一（加载/保存）：根 `x/y = 0`、`w/h = designWidth/Height`、`anchor = null`、
  `inputTransparent = true`、背景空（透明）、`visible/enabled = true`。
- 构建强制：根控件输入穿透、`BackgroundColor = Transparent`、`BorderStyle = None`、
  `Anchor = TopLeft`、位置 = 变换偏移（Stretch = 0,0）、大小 = 设计画布 × 缩放（= 铺满目标表面）。
- 编辑器：根可选中，但**不可拖动/缩放**（无手柄、`BeginMove` 跳过、框选跳过 depth 0）；
  选中根只画边框（不铺选中色，否则整屏高亮）；属性面板显示固定语义，X/Y/W/H 只读、删除禁用。
- 根唯一（`GuiEditSession.IsRoot`）；所有控件仍添加在根内。

**问题 4（Stretch 唯一）**：见 §2.7。

**非编辑隐藏（默认开）**：`UiFlags.GuiHideWhenNotSelected`（默认 true）。
`SyncGuiHost` 在「未播放 && 未进入 GUI 模式 && 开关开」时把 `Desktop.IsVisible/IsEnable = false`，
点「编辑」进入 GUI 模式或 F6 运行时恢复；只恢复"被编辑器藏起来"的桌面，不覆盖脚本对可见性的控制。
入口：视图菜单 → GUI 编辑 → 「未选中 GUIDesktop 时隐藏界面」。

**验证**：`GUIHOST` 单测（Stretch 迁移/根归一/根构建/Stretch 尺寸/隐藏默认）；
selfcheck 新增「Stretch 唯一化 / 根面板固定 / 表面+指针映射 / 未编辑隐藏」。

### 2.15 主题 XML 资产（.uith，第七轮）

- 资产：`Content` 下 `.uith`（`UIThemeData` 的 XmlSerializer 格式）→ `AssetCatalog.AssetKind.Theme`、
  `AssetImporter.SupportedExtensions` 白名单、`Catalog.Themes`。
- 解析：`GuiThemes.ThemeTextProvider`（运行时 `UIDesktop` / 编辑器 `EditorApp` 都注入
  `IResourceManager.Load<string>`）+ 按资产名缓存；内置主题仍优先；未知/解析失败回退跟随全局并告警。
- 面板：主题下拉 = 内置四套 + `Catalog.Themes`；「导出主题…」把当前生效主题写成
  `Content/themes/<名字>.uith` 并 `RefreshCatalog()`（自动注册进 assets.json，可立即选择）。
- 测试：`GUIEXTRA`（.uith 分类/白名单、提供者解析/缺失回退/内置优先级）。

### 2.16 富文本工具栏（第七轮）

- 面板 RichTextBox 文本区改为 `InputTextMultiline + CallbackAlways`：回调里捕获 `SelectionStart/End`
  与 `CursorPos`；工具栏按钮把 BBCode 包到选区（无选区则插入到光标处），再次点击可去包裹。
- 工具：**B / I / U**、颜色（10 个预设 + 自定义取色）、字号（6–200）、左/中/右（写 schema
  `textAlign`）、清除格式；下方实时「预览：去标签文本」。
- 撤销：文本包裹/清除各一条 `GuiValueCommand<string>`；对齐一条值命令。
- 实现要点：编辑器项目开启 `AllowUnsafeBlocks`（ImGui 回调是指针委托）。

### 2.17 页条拖拽排序（第七轮）

- `GuiPageLayout.TryGetPageTabRects(app, tabNode)`：把运行时 `TabPage.PageBounds` 换算回设计坐标。
- `GuiViewportController` 新增 `DragMode.PageTab`：在页标签上按下 → 选中该页（同时写
  `selectedIndex`，可撤销）→ 拖动跨过页标签即**实时重排** `TabControl.Children`（保持预览停在被拖页）。
- 松手入一条 `GuiReorderNodeCommand`（"调整页顺序"），撤销/重做恢复页序；
  叠加层在拖拽时高亮所有页标签并突出落点。
- selfcheck：第 2 页拖到第 1 页 → 数据重排 → 撤销/重做断言。

### 2.18 DPI / 多显示器（第七轮，最小闭环）

- `DpiUtil`（编辑器）：Win32 `GetDpiForWindow` + `ScaleFromDpi`（0.5–4 钳制）/`Describe`/`IsHighDpi`，
  无窗口回退 96。
- `ImGuiSystem.UiScale`：写入 `io.FontGlobalScale`；`EditorApp.PollDpi()` 每 30 帧轮询窗口 DPI，
  变化时更新并写 `[DPI] …` 日志。视口 RT/面板尺寸随 `ClientBounds` 自动变化，GUI 表面/指针同步
  仍由 `SyncGuiHost` 负责。
- 已知边界：控件 style padding 不随 DPI 放大、字体图集不重建（文字放大而非重新栅格化）；
  Player 不做 ImGui 缩放。

### 2.19 Player 脚本化输入（第七轮）

- 新 CLI：`StoneEngine.Player.exe --input-script <file.json>`（可配 `--smoke=N`）。
- `ScriptedInputScript`（Runtime，纯解析）：`{ "steps": [ {"frame":10,"x":88,"y":28},
  {"frame":15,"left":true}, {"frame":20,"left":false} ] }`；`StateAt` 按帧叠加、缺省字段回退设备状态。
- `InputPipeline.SnapshotTransformer`（静态，仅宿主显式设置）：设备采样后、层分发前替换快照；
  `SceneProjectGame` 用脚本状态构造 **当前 + 上一帧** 的 `MouseState`（上一帧也必须是脚本化的，
  否则按下/抬起边沿永远不成立）。
- 已验证端到端（临时工程，真实 `MainMenu.gui` + `MenuEvents.OnStart` 脚本）：
  Player 日志 `[UITEST] OnStart fired` + `[GUI] 控件事件 OnStart 已执行（节点 GUIDesktop）`
  + `PLAYER_SMOKE_PASS frames=450`。
- 配套修复：`ScriptBehaviourBridge` 实现 `IUniversalComponent`（GUIDesktop 的
  `OnlyAcceptComponent` 以前会拒绝行为桥 → GUI 脚本无法挂载）；`GuiEventBridge` 找不到时回退到
  场景内其它节点（UI 控制器脚本）。

### 2.20 GUI 网格自动关闭（第七轮）

- `UiFlags.GuiHideGridOnGui`（默认开）：进入 GUI 编辑模式时隐藏视口背景网格；
  视图 → GUI 编辑 →「选中 GUIDesktop 时关闭背景网格」开关；随工程保存。
- 与瓦片编辑模式的自动隐藏互不干扰（两者任一成立即隐藏）。

### 2.21 F6 预览丢失 GUI 编辑（资源缓存失效，第八轮）

**现象**：编辑态（活预览）里 TabPage 内的 Button 正常可见，按 F6（视口调试）后按钮消失。

**根因**：活预览用**内存会话资产**，而 F6 的播放场景通过 `IResourceManager.Load<string>` 读**磁盘** `.gui`：

1. `GuiEditSession.Save()` 只写文件，不失效资源管理器缓存 → 播放场景拿到旧字符串；
2. `TryFlushForPreview()`（F6 前）只保存场景/瓦片，**不保存 GUI 会话** → 未保存的编辑根本不在磁盘上。

**修复**：

- `GuiEditSession.Save()` 成功后触发 `Saved` 事件；`EditorApp` 订阅并把对应资产名
  `IResourceManager.Invalidate(name)`（同时清主题资产缓存）。
- `TryFlushForPreview()` 先 `SaveGuiEditorsForPlay`（与 F5 一致）→ 再 `RefreshCatalog()`；
  `RefreshCatalog` 额外失效全部 `.gui` 资产文本缓存。
- selfcheck 新增「GUI 保存缓存失效 PASS」：新增标记控件 → 保存 → `Load<string>` 读到的磁盘内容
  必须包含该控件；再删除探针并保存。

**验证**：用真实 `MainMenu.gui`（TabPage 内 Button2）无头构建 + Player：
`[GUI] 控件树《MainMenu》构建成功：1 个根控件 / 8 个控件`（含页内按钮）。

### 2.22 GUI 编辑界面重构（VS WinForms 风格，第九轮）

**目标**：编辑 GUI 时不再用一个"工具栏 + 树 + 属性"混在一起的浮动窗口，而是：

1. **检查器（右侧）专属面板**（`GuiEditorPanel.DrawInspector`）：
   - **「界面资产 - X.gui」可展开**：保存 / 重新加载 / 撤销 / 重做、网格吸附与步长、设计宽高、
     根面板固定说明、Stretch 唯一模式、主题（内置 + `.uith` 资产）/ 导出主题、全局字体 / 全局字号、状态。
   - **「控件 - 类型（名称）」可展开**，内部再分三栏（互不混排）：
     - **基础属性**：Control 基类/接口属性（名称、X/Y/宽/高、可见/启用/输入穿透、背景、锚定、字号、控件字体、文本）；
     - **类型专属属性**：`GuiPropertySchema` 的该类型属性（如 Button 的前景/边框/悬停色）；
     - **事件**：当前类 + 基类的全部可绑定事件，统一列出（不区分来源），每行「方法名输入 + 选…」下拉。
   - **所有属性字段竖排**：属性名在上（`FieldLabel`），编辑控件在下一行且占满检查器宽度（`SetNextItemWidth(-1)`）；
     布尔字段为「标签行 + 复选框 + 是/否」。检查器在 GUI 模式**整体替换**普通节点检查器。
2. **控件树窗口只保留树**：搜索 + 树 + 状态（状态/提示自动换行）；**最小尺寸降到 240×200**；
   **所有控件操作走右键菜单**：
   添加子控件/同级控件、添加页、复制/粘贴、删除、上移/下移/置顶/置底、对齐/等间距、设为当前页。
3. **控件列表（Toolbox）**：新窗口（视图 → GUI 编辑 → 控件列表，默认开），列出 14 种控件：
   - **拖到视口**：按落点添加（命中容器 → 容器内局部坐标；命中 TabControl → 当前页；空白 → 根面板），
     中心对齐落点；
   - **双击**：添加到视口中心；
   - 视口内松开由 `ViewportPanel` 消费，视口外松开取消；`EditorApp.GuiToolboxDragType` 传递拖拽类型。
4. **实现落点**：
   - `EditorApp.AddGuiControlAt(type, design)`：命中测试选父容器、换算局部坐标、`AddControl` 入撤销栈；
   - `GuiToolboxPanel`（新）：列表/拖拽/双击；
   - `InspectorPanel.Draw` 在 GUI 模式委托 `app.GuiEditorPanelResolver(session).DrawInspector()`；
   - `GuiEditorPanel`：`DrawAssetSection`（资产属性）、`DrawNodeContextMenu`（右键）。
5. **selfcheck**：新增「工具箱落点添加 PASS」（设计坐标 (900,600) 添加 CheckBox → 中心对齐 →
   一条撤销移除）。

### 2.23 编辑界面精简 + 颜色/事件控件 + 保存工程（第十二轮）

- **控件树**：只保留搜索 + 树（删掉操作说明与底部状态行）；控件操作仍走右键菜单；最小尺寸 240×200。
- **检查器**：去掉说明性 Label（多选提示、容器/父/顺序、根面板长描述、"已设 N/M"、事件提示等），
  只保留「界面资产 / 基础属性 / 类型专属属性 / 事件」四个可展开栏 + 字段标签；字段继续竖排。
- **颜色属性**：不再手写十六进制。改为「使用默认（跟随主题）」复选框 + **取色块**（`ColorEdit4`
  `NoInputs`，点击弹出取色板/色表）；基础属性背景色与 schema Color 共用同一实现。
- **事件订阅**：方法名输入框 + 选… 按钮 → **下拉选择框**（`BeginCombo`，选项 = `[EventCallback]` 方法，
  含「（无）」）；选择即一条可撤销命令。
- **保存工程**（文件菜单「保存工程（场景 + 界面 + 布局）」，快捷键 `Ctrl+Alt+P`）：
  `SaveProject()` 现在一次保存 **全部内容**：
  1. 所有脏场景（`SaveAllScenes`）；
  2. 脏瓦片地图（`FlushDirtyTileMaps`）；
  3. 所有脏 GUI 资产（`SaveGuiEditorsForPlay`，含会话池）；
  4. 编辑器窗口状态（`SyncEditorStateToProject`，含 `ShowGuiToolbox` 等开关）；
  5. 工程 `.smgproj`；
  6. **imgui 布局**（`ImGuiSystem.SaveIniFile` → 工程根 `imgui.ini`：停靠、位置、尺寸、打开状态）。
  - 另外修正了 Ctrl+S / Ctrl+Shift+S / Ctrl+Alt+S 的组合键互相误触（现在严格区分 Alt/Shift）。
- **验证**：selfcheck 既有「保存工程 PASS / 布局随工程 PASS」，本轮再补「保存工程写入 GUI 资产」断言；
  ConsoleVerify 1166/0、Debug/Release 0 错误。

### 2.24 自动尺寸控件 + 竖排资产按钮 + 视口右键菜单（第十三轮）

- **自动尺寸控件**（`GuiControlFactory.IsAutoSized`：Label / CheckBox）：
  - 运行时 `Size` 由文本/字体度量决定（Label 恒等 TextSize，CheckBox = 方框+间距+文本），资产宽高只作参考；
  - 检查器：只显示 X/Y 与「宽/高：自动（按文本与字体度量）」，不提供宽高编辑；
  - 叠加层/命中/对齐用**运行时矩形覆盖**（`GuiPageLayout.TryGetAutoSizeRect` → `RectOverride`）；
  - 单选不给缩放手柄；多选整体缩放时自动尺寸控件只跟随移动、宽高保持不变。
- **界面资产功能按钮竖排**：保存 / 重新加载 / 撤销 / 重做 / 导出当前主题 全部改成整行宽度按钮，
  不再挤在一行的小按钮。
- **视口右键菜单**：GUI 模式下在控件上点右键 → 复制 / 剪切 / 粘贴 / 删除 / 上移 / 下移 / 置顶 / 置底；
  右键会先选中该控件。`GuiEditSession.CutSelection` = 复制 + 删除（复制不入栈，删除一条撤销）。
- **验证**：`GUIEXTRA` 新增自动尺寸判定（1166 PASS）；selfcheck 新增「自动尺寸 PASS / 剪切 PASS」。

### 2.25 GUI 编辑模式改为显式进入（第十四轮）

- **选中 GUIDesktop 不再自动进入 GUI 控件编辑**：节点检查器保持可用（可添加组件/脚本、编辑 UIDesktop 属性），
  视口仍是普通场景视图。
- **进入**：检查器里 UIDesktop 组件「界面资产」下拉右侧的「**编辑**」按钮
  （`AssetEditorRegistry` 的 GUI 路由 → `EditorApp.BeginGuiEditMode()`）：
  绑定编辑会话 + 打开控件树 + 检查器切换为界面资产/控件属性面板。
  （本轮同时把 `AssetKind.Gui` 加入 `AssetEditorRegistry` 能力表，按钮才会显示。）
- **退出**：界面资产面板底部的「**退出界面编辑**」按钮，或选中其它场景节点；
  退出后检查器恢复普通节点属性、控件树关闭。再次编辑需重新点「编辑」。
- 非编辑隐藏（默认开）：未进入 GUI 模式时 UI 仍隐藏，不会挡住场景编辑。
- **视口拾取修复**：选中 GUIDesktop 但未进入 GUI 编辑时，视口左键拾取不再被
  `IsTransformLocked` 拦截（此前会一直选中 GUIDesktop，无法切到其它节点）；只有 GUI 编辑模式才把
  左键归控件编辑。
- selfcheck 相应改为显式 `BeginGuiEditMode()`，并新增「选中 GUIDesktop 不自动进入」断言。

### 2.26 全量控件接入编辑器（第十六轮）

引擎 GUI 模块的 **17 个可序列化控件**全部进入工具箱 / 控件树右键「添加控件」，并各自带专属属性与事件：

| 控件 | 专属属性（schema） | 事件 |
|---|---|---|
| Panel | 自动滚动 | click |
| GroupBox | 标题颜色（文本走公共「文本」） | click |
| Button | 前景/悬停背景/边框粗细/文本对齐 | click |
| Label | 前景色 | click |
| CheckBox | 初始勾选/前景/勾选标记色 | click、checkedChanged |
| TextBox | 前景/只读/最大字符数 | click、textChanged |
| InputBox | 前景/只读/最大字符数/高亮线/文本对齐 | click、textChanged |
| TextArea | 前景/文本对齐 | click、textChanged |
| NumericUpDown | 最小/最大/小数位/步进/初始值 | click、valueChanged |
| TrackBar | 最大/最小/刻度/初始值/方向/轨道色/滑块色 | click、valueChanged、scroll |
| ComboBox | 列表项/选中索引/前景 | click、selectedChanged |
| ListBox | 列表项/选中索引/选择模式/前景 | click、selectedChanged |
| PictureBox | 图片/缩放/着色/翻转/内边距/边框 | click |
| HorizontalProgressBar | 最大/当前值/填充色/内边距/边框 | click、valueChanged |
| TabControl | 选中页/页边框/页条方向/页最大宽度 | click、selectedChanged |
| RichTextBox | 基准字号/内边距/只读/对齐/前景/行距 | click、textChanged |
| ToolTip | 显示层级/首次延迟/切换延迟/显示时长/最大宽度/冒泡/跟随光标/偏移/文本色 | click |

- **公共「悬停提示」**：所有非根控件新增 `tooltip` 字段，检查器基础属性可直接编辑；
  树里放一个 **ToolTip** 控件后即可显示（`Control.ToolTipText`）。
- **验证**：`GUIEXTRA` 新增「全量控件接入」断言（工厂可创建 + 每类有 schema + TrackBar/ProgressBar/ToolTip 属性应用），
  ConsoleVerify **1166 PASS / 0 FAIL**；selfcheck 在活预览中实际构建 TrackBar/ProgressBar/ToolTip（「全量控件 PASS」）。

### 2.27 预览不编辑 + 编辑只渲染（第十七轮）

- **F6 视口预览运行中**：
  - 视口右键**不再弹出** GUI 控件菜单（复制/剪切/粘贴/删除/顺序）；
  - 工具箱拖放不添加控件；GUI 选择框/手柄叠加层不绘制（`EditorOverlay` 检查 `!IsPlaying`）；
  - 左键/右键归游戏输入，GUI 桌面正常交互。
- **GUI 编辑模式（未运行）只渲染**：
  - `Desktop.InputEnabled = false`：`Desktop.Update` 清掉焦点/悬停/按下捕获后直接返回，
    控件不派发任何指针/键盘/IME 事件，但仍按属性变更正常绘制；
  - `GuiControlEvents.SuppressDispatch = true`：即使在检查器里改 `NumericUpDown.Value`、
    `CheckBox.Checked`、`TabControl.SelectedIndex` 等会触发事件的属性，也不会调用脚本 `[EventCallback]`；
  - 退出 GUI 编辑 / F6 运行时自动恢复输入与事件派发。
- selfcheck 新增「编辑只渲染 PASS」（编辑态桌面 InputEnabled=false；事件接线测试单独放开抑制）。

### 2.28 颜色默认跟随主题 + ToolTip 顶层 + 锚定修复（第十八轮）

- **颜色默认 = 主题色**：`GuiPropertyDef.ReadColor` 记录“如何从运行时控件读当前颜色”；
  检查器「使用默认」时显示该控件**当前主题解析后的颜色**色块；取消默认时以该颜色为起点；
  不写显式值时资产保持空，主题切换会实时反映（不再固定成 Surface 色）。
- **资源属性改下拉框**：`GuiPropertyKind.Asset`（如 PictureBox 纹理）从「文本框 + 选…」改为
  **单选下拉**（`（无）` + Content 纹理列表），带撤销。
- **ToolTip 特殊处理**：
  - `GuiControlFactory.IsNonVisual("ToolTip")`；`GuiEditSession.AddControl` 强制把它挂到**根层**；
  - `GuiTreeBuilder.Build` 把 ToolTip **提升到 Desktop 顶层**（覆盖层必须在 `_controls` 里才会
    Update/Draw）；此前作为 Panel 子控件导致运行时永远不显示；
  - 编辑器叠加层/命中/右键菜单跳过非视觉控件（不画选框、点不中）；树中与根面板同级显示并标注
    `[提示层]`，检查器用说明替代 X/Y/W/H；
  - **ToolTip 自身只在 `_shown` 时 Draw**（未悬停绝不占一块背景）；构建器不覆盖它的 `Visible`
    （由弹出逻辑管理）；选中 ToolTip 也不画缩放手柄；
  - 公共「悬停提示」写入 `Control.ToolTipText`，配合根层 ToolTip 在 F6/构建中正常弹出。
- **锚定修复**：下拉选择原先只 `Commands.Push(...)` 未执行 `Do()`，节点值从未写入；
  改为 `Commands.Execute(...)`（应用 + 入栈），锚定选择即时生效且可撤销。
- **验证**：selfcheck 新增「锚定/悬停提示 PASS」+ ToolTip 顶层断言；ConsoleVerify **1166/0**。

### 2.29 自定义组合控件（第二十轮改版，`.comc` 独立资产）

> **2026-10-24 设计变更**：组合控件不再是「标记过的 `.gui` 模板」，而是独立的 `.comc` 资产。
> 旧的 `"composite": true` / `GuiTreeAsset.IsComposite` / `EnterGuiTemplateEdit` 已删除；
> 旧 `.gui` 里若还带 `composite` 字段会被 JSON 忽略，不再出现在 Toolbox。

- **资产**：`GuiAssetKind { Screen, CompositeControl }`；`.comc` 由
  `GuiTreeSerializer` 按扩展名推断 kind。`.comc` 根必须是 `Panel`，但**不再强制透明/输入穿透**：
  `BackgroundColor` / `InputTransparent` / `FontSize` 原样保存；空背景 = 主题默认。
  根位置固定 (0,0)，根宽高 = 资产设计尺寸（视口拖根面板边/角时两者同步）。
- **创建**：Toolbox 顶部单独按钮「创建组合控件…」+ `项目 → 新建 → 组合控件…`；弹模态输入名称，
  保存到 `Content/Composites/<名称>.comc`，成功后自动打开独立编辑面板。
  也可在 Content 双击/右键打开 `.comc`（`ContentPanel` 已接 `.comc`）。
- **独立预览 + 共享面板**：`CompositeControlEditorPanel` 只负责工具栏 + 可滚动画布，
  自带 `Desktop`/`RenderTarget2D`，**不借用场景 GUIDesktop 的 Desktop**；
  控件树复用**唯一共享面板** `EditorUi._guiTree`（一个 `GuiEditorPanel`，固定窗口 ID；
  `SwitchSession` 在 `.gui` / `.comc` 会话之间切换，不再为组合控件另开控件树窗口；
  关闭树窗口只隐藏窗口，面板对象/会话仍保留，检查器仍可通过它解析），
  属性复用全局 `InspectorPanel`（`EditorApp.ActiveCompositeSession` → `DrawInspector`）。
  不再在预览窗里重复左树/右检查器，避免占用主编辑界面。
  **焦点让位/粘性上下文**：`EditorUi` 每帧清
  `GameViewportFocused/HierarchyFocused/ScenePanelFocused/CompositePreviewFocused/CompositeTreeFocused`；
  视口/层级/场景、组合预览/树按 `IsWindowFocused` 或本帧左键点击置位。
  `CompositeInspectorActive` 只在明确点中组合预览/树或打开 `.comc` 时 true，点游戏侧当帧 false，
  **点检查器自身不改变上下文**。`ShowCompositeInspector` 同时要求活动会话+组合上下文+非游戏焦点；
  因此点节点/视口立即回节点检查，且在场景 GUI 资产检查器点「保存」不会误切组合控件。
- **画布/根位置**：画布 = 设计尺寸 1:1（仅 >2048 等比缩小），`GuiDesignTransform(scale,scale,0,0)`，
  根面板固定左上角、不居中；画布超出可视区由 Child 的横/纵滚动条查看
  （`SetNextWindowContentSize` 撑开范围）。根拖右/下/右下边角改设计尺寸；
  拖拽中保持旧 RT，松手后重建，避免每帧重建纹理。
- **叠加层/吸附**：不再常驻画所有控件边框，只在选中/悬停/超出父容器裁剪区（橙色）时绘制；
  拖动/缩放走 `GuiTreeLayout.SnapRect/SnapResize`，读取 `Flags.GuiSnapEnabled/GuiSnapStep`，
  网格吸附与同级/父容器对齐吸附与场景 GUI 一致。
- **实例**：数据节点仍是 `type: "Composite"` + `properties.template`（Content 资产名，canonical 去
  `.comc`；旧 `.gui`/`.gui.json` 引用也会归一化以便迁移）。实例 `children` 被忽略；
  实例默认透明 + 输入穿透（`GuiCompositeInstance` 容器），内容根保留自己的背景/输入穿透。
- **运行时**：`GuiTemplateResolver` 按 canonical 候选 `.comc` 读取（编辑器走 Catalog 缓存，Player 走
  `IResourceManager.Load<string>`）；`GuiTreeBuilder` 对每实例 `Root.Clone()` →
  坐标/尺寸/显式字号按实例/模板比例烘焙 → `实例名/` 前缀 → 递归构建。
  环检测 canonical 名栈 + `MaxDepth=16`；缺失/环/超深只警告 + 空容器。
- **控件**：`GuiCompositeInstance : CompositeControl` 追踪模板子控件 authored Enabled/Visible，
  实例禁用/隐藏时级联，恢复时还原；**不再强制**内容根 `AutoScroll=false`/透明。
- **resize**：`UIDesktop.RefitToTargetSize` 对含 Composite 的界面走 `ApplyTree(layoutOnly:true)`；
  `GuiLivePreview.Apply` 只遍历会话树，克隆节点不参与属性重放。
- **检查器/树**：`GuiPropertyKind.Template` 下拉列出 `EditorApp.CompositeControls`（`.comc`），
  附加区显示设计尺寸/缩放比/「按组合控件尺寸」/「编辑组合控件…」；树显示
  `[组合控件 ui/X]`，右键「编辑组合控件…」；`Composite` 实例不显示事件栏。
- **保存/缓存**：`Saved` 只置脏，下一 Tick 刷新 `_compositeControlList` + `RefreshGuiPreview(forceRebuild)`；
  `GuiTemplateResolver` 每次 Rebuild 新建，不做静态模板缓存。
- **裁剪**：`AssetDependencyGraph` 递归扫描 `.gui`/`.comc` 文本；
  `TextReferencesAsset` 同时认 `.gui` / `.comc` 后缀，避免旧引用漏裁。
- **EngineContent**：`EditorProject.EnsureEngineContentFolders()` 在新工程/旧布局迁移时创建
  `Content/EngineContent/{Saves,Presets,AnimationStateMachines,Animations,Setmxs,Atlas}`；
  **只是默认存放目录**，资产扫描仍递归遍历整个 Content，不检查目录存在、不固定引用路径。
- **验证（2026-10-24 改版后）**：ConsoleVerify **1180 PASS / 0 FAIL**（`GUICOMPOSITE` 新增
  `.comc` 根背景/解析/EngineContent/递归扫描断言）；editor `--selfcheck --smoke=90` exit 0，
  含「组合控件编辑器 PASS（独立 Desktop/RT 预览 + 根左上角 + 网格吸附 + 共享树/检查器 + 加控件 +
  保存 .comc）」以及唯一共享控件树、关闭树后检查器仍可切回、`ShowCompositeInspector`
  焦点让位、场景 GUI 上下文粘性（点检查器自身不误切）、画布超出可视区滚动范围断言；
  Debug/Release 0 错误；临时工程 `--build` 输出 `Card.comc` + `assets=2`；
  Player `--validate`/`--smoke=450 --input-script` → `[COMPOSITE_TEST] OnCardClick fired` +
  `PLAYER_SMOKE_PASS`。

### 2.30 项目菜单「新建」合并（2026-10-24）

- `项目` 菜单里的分散新建项收进 **`项目 → 新建`** 子菜单，顺序：
  `脚本… / 动画状态机… / 动画… / 图集… / GUI 控件树… / 组合控件… / 粒子发射器…`。
  （「组合控件…」是第二十轮 `.comc` 改版新增入口；Toolbox 顶部也有「创建组合控件…」按钮。）
- 面板/工具类条目（图层管理、自定义枚举、粒子编辑器、重新加载脚本、图集合并、打开方式）仍留在
  `项目` 菜单；其中「粒子编辑器…」只打开现有发射器编辑，不新增数据。
- 没有工程时子菜单仍对「粒子发射器」开放（作用于选中节点）；其它资产项需要工程。
- `新建 → 粒子发射器…` 走 `ParticleEditorPanel.OpenNewEmitter()`：确保选中节点有 `ParticleSystem`，
  追加一个空白发射器并打开面板；`SetProperty` 一次可撤销。

### 2.31 组合实例缩放策略（第二十一轮，S1；schema v6）

> 背景：`docs/GUI-COMPOSITE-PHASE2-PLAN.md` 的 S1。组合实例此前只会两轴拉伸，
> 改个宽高就把内容拉变形，且边框/内边距/文本字号不跟比例走。

- **`properties.scalePolicy`**（`GuiComposite.ScalePolicyProperty`）：`Stretch`（默认，缺键即此项）/
  `Fit`（等比、居中留白）/ `None`（1:1 贴实例左上，超出由容器裁剪）。
  ★ 复用 `GuiScaleMode` 词表，不另造 `Uniform`。
- **纯函数** `GuiComposite.ComputeInstanceTransform(instance, templateW, templateH)` → `GuiDesignTransform`：
  Stretch 两轴各自缩放；Fit `min(sx,sy)` + 居中偏移；None 恒等。ConsoleVerify 直接断言。
- **默认值不落盘**：`SetScalePolicy(Stretch)` 删键；`GuiPropertyDef.OmitWhenDefault` 让检查器选回默认也删键。
- **非法值回退 Stretch**（不是 `ParseMode` 的 None）：坏数据不能静默变成"1:1"。
- **烘焙**（`BakeCompositeClone`）：根 `X/Y = Offset`；Stretch 根尺寸仍恒等于实例矩形（保持第二十轮数值），
  Fit/None 用 `模板 × 比例`；子孙坐标/尺寸照旧按 `sx/sy`，字号按 `min(sx,sy)`。
- **像素属性随缩放**：`GuiPropertyDef.ScalesWithDesign` 标注 Button/PictureBox/ProgressBar 的
  `borderThickness`/`padding`/`spacing` 与 RichTextBox 的 `padding`/`baseFontSize`，在克隆烘焙里乘等比比例。
- **继承字号随缩放**：`GuiCompositeInstance.ContentFontScale`（构建期写入，仅当模板根未显式设字号），
  `OnAddedToDesktop()` 里 `内容根.FontSize = 本控件字号 × 比例`。
  ★ 依赖时序：`Desktop.AddControl` → 实例 `Desktop` setter 先解析自身字体 → `OnAddedToDesktop` → 再
  `PropagateDesktop` 传播给子控件；内容根此时未挂载，字号被缓存为"期望值"，挂载时覆盖继承值，其子树继续继承。
  模板根显式字号已在烘焙乘过 ⇒ `ContentFontScale=1`，不会二次缩放。
- **活预览**：`GuiLivePreview.NeedsCompositeRebuild` 快照加 `ScalePolicy`，否则改策略不重建（改完"看着没反应"）。
- **检查器**：`DrawCompositeProperties` 显示策略与有效比例（`Nx（等比，居中留白）` 等）。
- **schema 升 v6**：v1–v5 可读、保存写 v6。ConsoleVerify 里原先硬写 `"version": 5` 的 5 处断言
  已改为 `GuiTreeAsset.CurrentVersion` 插值（以后再升版不再连坐）。
- **验证**：ConsoleVerify **1186 PASS / 0 FAIL**（GUICOMPOSITE 14 → 20 项）；editor `--selfcheck --smoke=90`
  exit 0，新增真实桌面断言
  `组合实例缩放 PASS：content={X:0 Y:200}/{X:2400 Y:1600} font=32 expect=32 policy=Fit warn=0`；
  6 目标 Debug/Release 0 错误。

### 2.32 组合实例覆盖（第二十二轮，S2a：数据模型 + 运行时，无 UI）

> 背景：`docs/GUI-COMPOSITE-PHASE2-PLAN.md` 的 S2a。解决 §8 的「不能删组合内控件/改子属性/换事件」。

- **`GuiNodeOverride`**（新文件，全可空）：`Target` + `Removed/X/Y/Width/Height/Visible/Enabled/
  InputTransparent/FontSize/Text/ToolTip/BackgroundColor/Anchor/Font` + `Properties` + `Events`。
  ★ 不能用 `GuiNodeData` 承载补丁：非空 `int/bool` 区分不了「没写」与「写成默认值」，
  且 `Normalize` 会清空串键 ⇒ 「把文本清空」表达不出来。
- **`GuiNodeData.Overrides`**：`List<GuiNodeOverride>?`；`Clone()` 深拷贝（含字典），null 不落盘。
- **路径**：相对模板根的子级、`/` 分隔、按 `Name` 精确匹配（先序第一处）；`"."` = 模板根。
  匹配发生在**烘焙之前**（名字还没加 `实例名/` 前缀），补丁值是模板设计坐标，随实例比例缩放。
- **`GuiComposite.ApplyOverrides`**：一次建「路径 → 节点 + 父」索引；`Removed` 从父 `Children` 摘除，
  删模板根只警告；目标不存在只警告（保留补丁，便于模板改名后人工修）。
- **补丁字典语义**：非空值写入、**空串 = 删键/解绑**（与全局「空串不写盘」相反，这里是明确意图）。
- **归一化**：目标归一（`Header//Sub` → `Header/Sub`）、空目标/空壳补丁丢弃、
  `Removed=false` 归为 null（`bool?` 的 default 是 null，`WhenWritingDefault` 抑制不了 false）。
  同一 target 允许多条，**按顺序叠加**（后写覆盖同字段）。
- **活预览**：`GuiComposite.OverridesSignature(node)` 内容指纹（所有字段 + 字典）进
  `NeedsCompositeRebuild` 快照；只比条数会漏「改文本但条数不变」。
- **本阶段不做 UI**：S2b 才做检查器/树的覆盖编辑；现在覆盖只能手写 `.gui` 的 `overrides[]`
  （数据层已完整，构建即生效）。
- **验证**：ConsoleVerify **1190 PASS / 0 FAIL**（GUICOMPOSITE 新增覆盖主链路/叠加/指纹/v6 往返，含「模板未被改写」反向断言）；
  6 目标 Debug/Release 0 错误；selfcheck exit 0 无回归。
  ★ 事件覆盖目前只验到**克隆数据层**（`Events["click"]=OnInstance`），真实派发留给 S2b selfcheck。

---

### 2.33 组合实例覆盖编辑器（第二十三轮，S2b）

> 背景：`docs/GUI-COMPOSITE-PHASE2-PLAN.md` 的 S2b。数据/运行时见 §2.32，本轮补 UI。

- **入口**：检查器（选中组合实例）→「实例覆盖」折叠区：条目列表（可点选/移除）、
  「选择覆盖目标…」、字段编辑区。树里实例节点下也有伪子节点 `[覆盖] 目标` +「+ 添加覆盖…」。
- **目标选择器**：独立窗口 `###gui_override_picker`（**不用 `BeginPopupModal`**），
  列模板控件树（路径 + 类型 + `[已覆盖]`）+「（根面板）.」，带搜索。
- **字段行**：`[✓] 标签   跟随模板：xxx`；勾上先写模板值再改，取消即删该字段；
  支持 删除控件 / 文本 / 可见 / 启用 / 位置 / 尺寸 / 背景色 / 字号 + schema 类型专属 + 事件三态。
  ★ 模板未设置值的文本类属性不允许覆盖（空串在补丁里 = 删键，会吞掉勾选）。
- **事件三态**：跟随模板（补丁无该键）/ 解绑（值 `""`）/ 换方法。★ 补丁打在**模板克隆**上，
  删键即解绑，不需要额外字段（曾加 `UnbindEvents`，CV 当场证伪后撤掉）。
- **撤销**：`GuiOverrideCommand`（整表深拷贝快照，`Change=Structure` 强制重建）；
  文本/拖拽 = 激活帧快照 + 失焦帧入栈（`GuiEditSession.EditOverrides` / `CommitOverrides`）。
- **活预览**：`OverridesSignature` 内容指纹（S2a）保证改任何字段都会重建。
- **模板缓存**：按 `.comc` mtime（`GetTemplateAsset`），保存模板后 next 展开即新结构。
- **验证**：selfcheck exit 0，`组合实例覆盖 PASS：文本覆盖/撤销回退 · 删除控件/恢复 ·
  换事件 OnInstanceCheck · 解绑后不回派 OnTemplateCheck · 覆盖表清空`（含「不覆盖时照常派发」对照组）；
  ConsoleVerify **1191 / 0**（GUICOMPOSITE 段 26 条）；6 目标 Debug/Release 0 错误。
- **不做**：视口里直接点选覆盖目标（克隆矩形反查路径成本高）。

---

### 2.34 组合控件引用修复（第二十四轮，S3）

> 背景：`docs/GUI-COMPOSITE-PHASE2-PLAN.md` 的 S3。解决「`.comc` 改名/删除后引用静默失效」。

- **扫描器**（`Gui/CompositeReferenceScanner.cs`，纯函数）：`Scan(asset, name, uri, resolveTemplate)` →
  `CompositeReferenceIssue{Kind=MissingTemplate|StaleOverrideTarget, AssetName, AssetUri, NodePath,
  InstanceName, Template, OverrideTarget, Detail}`；`Group()` 按「类型+模板」聚合。
  ★ 用 `GuiComposite.FindTemplateNode`（与构建/编辑同一份路径语义），别再各写一遍。
- **EditorApp**：`ScanCompositeReferences()`（`Catalog.GuiFiles` + `CompositeControls`，**打开中的会话优先**）、
  `RefreshCompositeReferenceIssues()`（缓存问题数给菜单角标/保存提示）、
  `ApplyCompositeReferenceRepair(missing, replacement, out msg)`（逐资产 `SetCompositeTemplate` + `Save`，
  与手工编辑同源、可撤销；`missing=""` = 处理未设置模板的实例）、`OpenGuiAssetForEdit(uri)`。
- **对话框**（`UI/CompositeReferenceDialog.cs`，普通窗口）：缺失模板组可「全部改为该目标」；
  失效覆盖组只列位置 + 打开资产（★ 不自动改：目标路径没有可靠映射）。
- **入口**：`项目 → 修复组合控件引用（N）…`；`SaveProject()` 后若有问题打一条 Warn（同数量不重复）。
- **不做**：文件改名自动改写（`ContentPanel` 无 rename，外部改名拦不住）。
- **验证**：CV **1192 / 0**（`COMCREF issues=3 stale=Gone@Root/Stale missing=ui/Gone unset=Unset
  nested=1 noResolver=4 groups=3`）；selfcheck `组合控件引用修复 PASS：扫描命中缺失模板 → 重链 1 处 → 再扫干净`；
  对话框以假数据在真帧里画过两组行；6 目标 Debug/Release 0 错误。

---

### 2.35 组合实例外观自持（第二十五轮，S5）

- **`properties.appearance`**：`Inherit`（默认，缺键）/ `Own`（`.comc` 资产级 theme/font 在实例内生效）。
  `SetAppearance(Inherit)` 删键；非法值读侧回退 Inherit（与 `scalePolicy` 同一套防御）。
- **构建**：`ApplyInstanceAppearance`（`BuildCompositeContent` 内、`AddControl` 之后）——
  主题落 `content.ThemeOverride`（逐帧解析/子树换肤）、字体落 `content.Font`（`GuiFonts.ResolveFor` 克隆）；
  解析失败只 warning。★ 默认 Inherit 直接返回，行为与第二十轮完全一致。
- **编辑器**：`.comc` 资产区不再隐藏主题/字体，注明「仅当实例选择『外观自持』时生效」。
- **与 S1 配合**：`ContentFontScale` 挂载时重放字号 ⇒ Own 字体是设计字号，比例只乘一次。
- ★ **活预览**：`NeedsCompositeRebuild` 快照必须含 `appearance` —— 外观只在构建期生效，
  检查器切 Inherit/Own 走 `NotifyProperties`，不纳入就「改了没反应」。
- **验证**：CV **1194 / 0**（`light=UIThemeData inherit= own=Light bad= warn=2`；
  `json=True own=Own default=Inherit`）；selfcheck `组合实例覆盖 PASS … · 外观自持（Inherit 不吃资产主题 / Own 落主题）`；
  6 目标 Debug/Release 0 错误。

---

### 2.36 独立预览缩放/平移 + 设计尺寸工具（第二十六轮，S4）

- **双模式**：`zoom=100% && pan=0` 走旧路径（RT=设计尺寸 + 滚动条 + 根贴左上，三条旧断言原样）；
  否则视口模式（RT=可视区、无滚动条、缩放/平移折进 `_transform`）。
- **工具栏**：`-` / `+` / `100%` / `适应`；`Ctrl+滚轮` 以光标为中心缩放；中键拖动平移。
- **设计尺寸工具**（资产区，组合模式）：预设 320×200 / 640×480 / 1280×720 + 「按内容适配（+8px）」，
  一条 `GuiCompositeDesignSizeCommand`。
- **自检**：`zoom=2 scale=2 canvas=1 rt=640x420 mode=True origin=(0,0) back=(37,23)
  restored=True rtAfter=1200x800` —— 视口模式的 RT 必须 **≠ 设计尺寸**，否则等于没测。
- **代价**：视口模式下每次缩放/平移 `Rebuild()` 一次预览；超大 `.comc` 才需要优化成只 `Apply()`。

---

### 2.37 修复：组合控件预览「连续撤销两次」触发 ImGui 断言（2026-10-25）

- **现象**：调整组合控件预览面板大小后连点两次「撤销」，
  弹 `Assertion failed: (0) && "Calling EndDisabled() too many times"`（imgui.cpp 6862）。
- **根因**：`CompositeControlEditorPanel.DrawToolbar` 的禁用块写成
  `if (!_session.CanUndo) BeginDisabled(); Button("撤销")→Undo(); if (!_session.CanUndo) EndDisabled();`
  —— 按钮在本帧内把栈撤空 ⇒ 第二次求值 `CanUndo` 为 false ⇒ **开头没 Begin、结尾却 End**。
  （`GuiEditorPanel` 那份用局部快照，一直是对的；预览面板这份漏了。）
- **修法（结构性）**：改成 `BeginDisabled(cond)` + **无条件** `EndDisabled()`，按钮结果延后执行：
  ```csharp
  bool canUndo = _session.CanUndo;
  ImGui.BeginDisabled(!canUndo);
  bool undoRequested = ImGui.Button("撤销");
  ImGui.EndDisabled();
  if (undoRequested) _session.Undo();
  ```
  这样无论按钮里改了什么状态，Begin/End 都必然配对。顺带补了撤销/重做的 tooltip。
- **铁律**：ImGui 的 `BeginDisabled/EndDisabled` **不要用「前后各判一次谓词」的写法**；
  要么带参 `BeginDisabled(cond)` + 无条件 `End`，要么谓词先落到局部变量。
  `BeginChild/EndChild`、`BeginCombo/EndCombo`、`TreeNodeEx/TreePop` 同理。
- **顺带加固**：`SavePanel` 存档行「读取」按钮也是「前后各读 `_app.CanWriteSaves`」，改成局部快照 + 无条件 `End`。
  （全仓其余 18 处 `if (cond) BeginDisabled()` 的谓词都是**局部变量**，不存在同类风险。）
- **验证**：编辑器自检 exit 0（无断言/异常）、Editor Debug/Release 0 错误、ConsoleVerify **1194 / 0**。
  ★ 这类崩溃需要真实点击才复现，自检无法覆盖；按原步骤（改面板大小 → 连续撤销两次）手工回归。

---

### 2.38 组合控件缩略图（第二十七轮，S6）

- `Gui/CompositeThumbnailCache.cs`：**320×200** 离屏渲染（悬停按 1:1 显示，不二次放大）+ LRU 16 + 按 `.comc` mtime 失效；
  淘汰/释放时 `UnregisterTexture` + `RT.Dispose`。
- ★ **共享一个 Desktop**：`Desktop` 构造订阅窗口 `TextInput`、`Dispose` 不解绑（既有行为），
  每图各建一个会随保存次数累积处理器。
- 显示：**只做悬停**——Toolbox 列表行悬停弹 320×200 大图 + 名称；检查器「设计尺寸/缩放」信息行悬停同样弹大图。
  列表里的内联小图已移除（几十像素人眼读不出内容）。
- 自检：`texture=8 缓存=1（20 次取图不增长，像素 nonBg=60000/64000）` —— 有纹理 ≠ 有内容，必须回读像素。
- **验证**：6 目标 Debug/Release 0 错误；ConsoleVerify **1194 / 0**。

---

### 2.39 控件列表按类型分组 + 名称搜索（2026-10-25）

- **分类真源**：`GuiControlFactory.GetDeclaredControlType(type)` —— 实例化一次控件读它自己的
  `ControlType` 属性并缓存。★ 编辑器**不维护第二份「类型 → 分类」映射表**，新增控件只要写对属性，
  Toolbox 分组自动跟随。
- **归组规则**（`UI/GuiToolboxGroups.cs`）：按显示顺序
  `普通(None) → 容器 → 文本 → 窗口 → 选择 → 裁剪 → 自渲染` 取**第一个命中的位**；
  如 `Label/CheckBox` = `Text|SelfRender` ⇒ 文本控件，`Button` = `SelfRender` ⇒ 自渲染控件。
- **UI**：`控件列表` 顶部加「按控件名搜索…」（大小写不敏感子串），下方按组用 `CollapsingHeader`
  显示 `组名 (N)`；搜索命中时强制展开所有组；空组不显示；无命中给提示。
- **实测分组**（17 个可添加类型）：
  `普通=2 · 容器=4 · 文本=3 · 裁剪=5 · 自渲染=3`。
- **两个组当前为空**（不是 bug，是枚举没人用）：
  - `WindowControl`：没有可添加的窗口控件（GameForm 不在 AddableTypes）；
  - `SelectionControl`：**全仓没有任何控件声明它、也没有任何消费方**（ComboBox/ListBox 声明的是
    `ClippingControl`）。要让它有意义，需要给 ComboBox/ListBox 补 `| SelectionControl`（一行/个），
    届时它们会按「选择在裁剪之前」落到选择控件组。
- **自检**：`控件列表分组 PASS：普通控件=2 · 容器控件=4 · 文本控件=3 · 裁剪控件=5 · 自渲染控件=3 · 搜索(box→8 项)`
  —— 断言「覆盖全部可添加类型 + 每个只出现一次 + 6 个分类探针 + 搜索过滤/无命中」。
- **验证**：6 目标 Debug/Release 0 错误；ConsoleVerify **1194 / 0**。

---

### 2.40 六项实测问题修复（2026-10-25）

1. **设计尺寸预设/按内容适配 移出检查器** → 放到「组合控件预览」工具栏（画布/视图操作归视图）。
   检查器只留属性。
2. **控件不再被钳制在父容器内**：`GuiEditSession.InsertNode` 的默认落点、预览面板的拖动/缩放、
   落点添加都去掉了 `[0, 父宽-控件宽]` 的夹取。★ 否则永远造不出溢出，`Panel.AutoScroll` 无法验收。
3. **属性框显示假默认值**（Button 显示 Left、实际构造是 Center）：
   - 根因不是懒加载，是 `GuiPropertySchema` 表里**手写的 DefaultValue 与控件构造初值漂移**；
   - 引擎加 `LiveReaders`：(类型,键) → 从**活控件**读当前值；`GetValue(node, def, live)` 缺键时优先读控件；
     属性框改为传活控件；颜色本来就走 `ReadColor`。
   - 新增 CV 审计 `GUISCHEMA`：50 项非颜色属性「表默认值 == 新建控件真实值」，一次抓出 **16 处漂移**并全部订正
     （Button.textAlign=Center、Button/PictureBox/ProgressBar 的 borderThickness=1、TextBox.maxLength=32767、
     InputBox.maxLength=16、NumericUpDown.maximum=100/increment=1、ComboBox/ListBox/TabControl.selectedIndex=-1、
     ProgressBar.spacing=5、TabControl.maximumPageWidth=280、RichTextBox.baseFontSize=16/padding=6/lineSpacing=1.1）。
4. **组合控件「可见」失效**：加了三条真机断言（构建期级联 / 检查器 Properties 路径 / `.comc` 编辑器路径），
   全部 PASS —— 引擎与两条编辑器路径都正常。若仍复现需具体资产+节点复现步骤。
5. **锚定改为多选下拉**：`AnchorStyles` 是 `[Flags]`，改成 7 个勾选行（`[x]/[ ]` ASCII，字体没有 ✓），
   组合结果写回文本；Left+Top 收起为默认空串，全不选 = `None`。
6. **组合控件画布不再按设计矩形裁剪**：画布 = 设计矩形 ∪ 内容包围盒（含负向溢出时整体平移），
   尺寸随内容增长；超出可视区时由 Child 滚动条自行裁剪/滚动。

**验证**：ConsoleVerify **1211 PASS / 0 FAIL**（新增 `GUISCHEMA` 审计 + 可见性级联断言）；
编辑器自检 exit 0（新增 `.comc` 编辑器可见性断言）；6 目标 Debug/Release 0 错误。

---

### 2.41 GameForm 集成（组合控件可选窗口根容器，2026-10-26）

- **进入资产体系**：`GuiControlFactory.SupportedTypes` + `AddableTypes` 增加 `GameForm`（`WindowControl`），
  `Create("GameForm") => new GameForm()`，`DefaultSize = 360×240`；Toolbox「窗口控件」组不再是空组。
- **根容器单一判定**：`GuiControlFactory.CanBeCompositeRoot(type)` = Panel/GroupBox/TabControl/GameForm/Composite，
  **读档校验与构建展开共用**。★ 原来 `FromJson` 有一条「`.comc` 根必须是 Panel，否则强制改 Panel」的旧规则 ——
  正是它把 GameForm 吃成 Panel（CV 断言当场抓出 `root=Panel`）。现在改成白名单 + 明确告警。
- **尺寸语义**：`GameForm.SizeIncludesTitleBar`（默认 false = 程序化旧语义：Size=内容区、Bounds 多一个标题栏）。
  资产里构建时置 **true** ⇒ `Size` = 整窗、标题栏画在设计矩形内、子控件坐标不再被 `AddControl` 下移一个标题栏
  ⇒ 编辑器叠加层/命中/渲染三者一致（WYSIWYG）。
- **NRE 修复**：`GameForm.TitleBounds` 原先直接读 `Font.LineSpacing`，而构建期控件尚未挂载（`Font == null`）
  ⇒ 一碰就 NRE；现在回退 24px。
- **创建流程**：`控件列表 → 创建组合控件…` 对话框新增「根容器」下拉（Panel / GameForm），
  GameForm 默认 360×240 且标题自动取名称；`SelfCheckCreateCompositeControl(name, open, rootType)` 支持指定。
- **检查器**：`GameForm` 类型专属属性 `draggable`（可拖动标题栏）、`escapeClose`（ESC 关闭），
  都带活控件读回器（`GUISCHEMA` 审计项 50 → 52，仍全绿）。
- **验证**：
  - ConsoleVerify **1211 PASS / 0 FAIL**：新增 `GameForm 根容器 … root=GameForm title=Settings visible=True body=True warn=0`；
  - 编辑器自检 exit 0：`GameForm 根容器 PASS：Composites/selfcheck_form 根=GameForm 标题=selfcheck_form（独立预览已渲染）`
    —— 走**真实创建流程**生成 `.comc`（断言文件里 `"type": "GameForm"`）再打开独立编辑器渲染；
  - 6 目标 Debug/Release 0 错误；Toolbox 分组实测 `窗口控件=1`。

---

### 2.42 修复：布尔属性「取消勾选」不生效（默认 true 的属性弹回，2026-10-26）

- **现象**：Panel 的「自动滚动」取消勾选后又变回勾选（截图复现）。
- **根因（两层，缺一不可）**：
  1. 属性框取消勾选时写的是**空串**，而空串在资产里表示「未设置」⇒ 键被删掉；
  2. 活预览的 `ApplyAll` **只遍历存在的键** ⇒ 控件保留旧值；下一帧属性框又从**活控件**读回 `true`。
  对 `Panel.AutoScroll`（构造默认 **true**）这种「默认非 falsy」的布尔，等于**永远关不掉**；
  `CheckBox.checked`（默认 false）反向也一样（取消勾选后控件仍是已勾选）。
- **修法**：
  - 新增 `GuiPropertySchema.SetValueAndApply(node, def, value, live)`：写资产后**立即**把生效值写回控件
    （清空时写回 `def.DefaultValue`），不再依赖 `ApplyAll` 是否遍历到该键；
  - Bool 分支显式写 `"true"/"false"`，只有**等于默认值**时才省键（保持资产干净）；
  - 同类修复覆盖 `GameForm.draggable` / `escapeClose`（同样是默认 true）。
- **回归锁**：CV 新增 `GUISCHEMA 布尔属性写回`：
  `panelDefault=True off=True/True on=True omit=True check=True/True`
  —— 默认 true 的 `autoScroll` 关得掉、勾回去省键；默认 false 的 `checked` 勾上再取消能回到 false。
- **验证**：ConsoleVerify **1211 PASS / 0 FAIL**；编辑器自检 exit 0；6 目标 Debug/Release 0 错误。

---

### 2.43 控件事件全量集成（基类 + 控件专属，2026-10-26）

- **问题**：基类 `Control` 有 14 个公开事件，之前只接了 `click`；控件专属只接了 7 类。
  编辑器「事件」区列的就是 `GuiEventKeys.For(type)`，所以列少了 = 绑不了。
- **修法：单一事件目录**。`GuiEventKeys.Bindings` 一张表（键 + 中文标签 + 适用类型 + 挂接动作），
  `For(type)`（编辑器列表）与 `GuiControlEvents.Attach`（运行时挂接）**都只读它**，物理上不可能漂移。
  当前共 **26 个键**：
  - 通用：`click`；
  - 控件专属：`checkedChanged` / `textChanged` / `inputEnter` / `inputExit` / `valueChanged` /
    `scroll` / `selectedChanged`；
  - 窗体（GameForm）：`formShowing` / `formHiding` / `dialogShowing` / `dialogHiding` /
    `formClosed` / `formEscapeClosing` / `formEscapeClosed`；
  - 基类：`mouseDown` / `mouseUp` / `mouseMove` / `mouseHover` / `mouseLeave` /
    `keyDown` / `keyUp` / `keyPress` / `focusEnter` / `focusLeave` / `resize`。
- **明确不接**（避免误用）：
  - `ParentChanged` / `GotDesktop` / `BindablePropertyChanged` —— 结构性/基础设施事件，
    构建期就会触发，给脚本挂会把「装配过程」当业务事件；
  - `ToolTip.ToolTipTextNeeded` —— 需要**返回**文本，`void [EventCallback]` 表达不了（要支持得另设 getter 协议）。
- **编辑器**：事件区标题显示数量 `事件（N）`（Button 12 / TextBox 15 / GameForm 19），
  顶部一行提示「基类事件与控件专属事件都可绑定；空 = 不绑定」。组合实例仍是 0 项（事件在模板内控件上，所有实例共享）。
- **顺带修 NRE**：`GameForm.Hide()` 无条件 `Mouse.SetCursor(...)`，无窗口（自检/构建期）会 NRE；
  改为 `Desktop != null` 才复位光标。
- **验证**：
  - ConsoleVerify **1211 PASS / 0 FAIL**；
  - 新增 `GUIEVENTS`：`Button 12 / TextBox 15 / GameForm 19 / Composite 0`，
    且真机派发 `记录=OnResize,OnCheck,OnFormShow,OnFormHide`（基类 resize + 勾选 + 窗体显示/隐藏）；
  - 重写 `GUILOOK 事件键`：每个类型「该有的有、不该有的没有」+ 键不重复；
  - 编辑器自检 exit 0（原 CheckBox 事件派发断言仍 PASS）；6 目标 Debug/Release 0 错误。

---

### 2.44 控件属性集成补全 + 属性写回全量审计（2026-10-26）

**背景**：审计 20 个控件类型的全部属性/事件/行为入口，发现「GameForm 标题无入口」「所有控件的边框改不了」
「autoScroll 只有 Panel 能改」「13 个交互态颜色缺失」「组合覆盖少 4 个字段」，且验证只覆盖 2 个布尔的写回。

**schema 分层（新结构）**

- `GuiPropertySchema` 现在三层并在静态构造里合并成 `Merged`，`For(type)` 是唯一出口
  （`ApplyAll` / 缩放烘焙 / 检查器 / 覆盖面板全部走它）：
  1. **Common**（所有类型）：`borderStyle`（Enum None/Normal，**默认值按类型**，`omitWhenDefault`）、
     `borderColor`（Color，`ReadColor` 读活控件，`Reset` → `Control.ClearBorderColor()`）；
  2. **Shared**（Panel 派生 5 型：Panel/GroupBox/TabPage/GameForm/Composite）：`autoScroll`，
     默认值按类型（GroupBox/Composite = false，其余 true）；
  3. **类型专属**：原 `Table`。
- `GuiPropertyDef` 尾部新增三个可选参数：`reset`（清空=还原）、`notWritable`（该类型不绘制此属性）、
  `group`（分组标题）。现有 80+ 构造调用零改动。
- **NotWritable 五类**（写值既不落资产也不改控件，编辑器显示只读说明）：
  `CheckBox`（`BorderStyle` 只读 override 恒 None）、`Label`（纯文本不画边框）、`ToolTip`（边框无条件绘制）、
  `InputBox`（高亮线自绘）、`NumericUpDown`（无自绘边框）。
- **屏幕根面板**隐藏 `borderStyle` 行并提示「构建期强制 None」。

**新增 13 个交互态颜色键**

Button `hoverForeground`；TextBox `enterColor`/`selectLineBackground`/`selectLineBorder`；
InputBox `enterColor`/`highlightLineColor`/`enterHighlightLineColor`；
ListBox `selectedForeground`/`selectedItemBackground`/`hoverBackground`/`selectedMark`；
ComboBox `selectedItemBackground`；CheckBox `checkBoundsColor`。

**文本写入加固（`ApplyToControl`）**

- `GameForm` 显式分支：**空串也写回**（原来 `!IsNullOrEmpty(data.Text)` 会吞掉「清空标题」）。
- `TabControl` 显式短路：它的 `Text` setter 会改写**当前选中页标签**，资产里的 `text` 绝不能写上去
  （此前只靠 `data.Text` 恒空侥幸安全）。检查器也保持不给 TabControl 文本行，提示改为「页标签请在页节点上改」。

**清空语义修复（`SetValueAndApply`）**

- `NotWritable` 直接返回（不写资产）；
- 清空时若有 `Reset` 先调用（颜色槽位需要把 `null` 写回控件）；
- **默认值为空串**的 `Text/MultiLine/Asset/Template` 清空时也要 `Apply("")` —— 否则「清空列表项/文本/移除图片」
  只删了资产键、控件保留旧内容（`items` 复现）。

**组合实例覆盖补 4 行**

`InputTransparent`（布尔）、`ToolTip`（文本）、`Anchor`（Flags 多选，`GuiAnchors.Format` 统一 TopLeft→空串）、
`Font`（字体资产下拉，空 = 继承）；`SummarizeOverride` 补 4 项摘要；覆盖 schema 行跳过 `NotWritable`。
无需新增重建逻辑：`OverridesSignature` 已含这 4 字段（`Anchor` 必须重建，因其按当前布局捕获边距）。

**验证（实测）**

- ConsoleVerify **1211 PASS / 0 FAIL**，其中：
  - `GUISCHEMA 属性写回全量审计`：**71 非颜色 + 20 颜色含重置 + 34 颜色仅删键**，14 项按理由跳过
    （NotWritable×5、items、image、template/scalePolicy/appearance）；每键**独立探针** + 前置设置
    （索引/value 类）+ 颜色比「写前快照」；
  - 分层：全部类型都有 borderStyle/borderColor，只有 Panel 派生有 autoScroll，`Panel=[borderStyle,borderColor,autoScroll]`；
  - 只读：CheckBox 写 `borderStyle` 不落资产不改控件；
  - 文本：GameForm 标题设/清都生效，TabControl 空文本不改页标签；
  - 根面板：资产里的 `borderStyle=Normal` 被强制 None；
  - 列表项：`items` 多行→逐行加项（首项选中），清空后 -1。
- 编辑器自检 exit 0，新增两条：
  `属性 schema PASS：GameForm 标题可设可清 · 边框默认 Normal 可关可还原 · GroupBox 自动滚动默认 false 可开关 · 文本行白名单`；
  `组合实例覆盖 PASS … · 覆盖四行（穿透/提示/锚定/字体）`。
- 6 目标 Debug/Release 0 错误。

**已知限制（本轮不做）**

- 除 `borderColor` 外，其余颜色槽位没有公开 Reset：属性框「使用默认」只删资产键，活控件要等下次重建才回主题。
- `ComboBox/ListBox/TabControl.selectedIndex` 清空只删键，控件保留当前选择（运行时状态，不是样式）。
- 基类其余属性（BackgroundImage/Layout、DefaultCursor、ThemeOverride、ZOrder）、`PictureBox.sourceRectangle`、
  `RichTextBox` 光标/选区色、`GameForm` 标题栏三色、`.comc` 编辑器页条拖拽/框选 —— 按方案留到下一轮。

---

### 2.45 基类外观三项：背景图 / 背景布局 / 鼠标光标（2026-10-26）

**新增 Common 层属性（所有 20 个类型都能改）**

| 键 | 标签 | 类型 | 默认 | 说明 |
|---|---|---|---|---|
| `backgroundImage` | 背景图片 | Asset | 空 | 纹理资产名；空 = 移除。解析器为空（headless）时安全降级为 null |
| `backgroundLayout` | 背景布局 | Enum | `Stretch` | Stretch/Tile/Center/Zoom/None（`BackgroundImageLayout`） |
| `defaultCursor` | 鼠标光标 | Enum | **按类型** | 见下；下拉显示中文标签，资产里存名字 |

- **`GuiCursors`（新增引擎工具类）**：名字 ↔ `MouseCursor` 映射（Arrow/Hand/IBeam/Crosshair/Wait/No），
  未知名字回退 `Arrow`。★ 资产里**不能存光标对象**（平台资源），只能存名字、构建期解析。
- ★ **`defaultCursor` 默认值按类型**：Button=Hand、TextBox/InputBox/RichTextBox=IBeam、其余 Arrow
  —— 与 `borderStyle` 同一类问题（构造期真实值不同），**由全量写回审计当场逮到 4 处漂移**。
- `backgroundImage` 清空走 `Reset`（置 null）；`backgroundLayout`/`defaultCursor` 用 `omitWhenDefault`，
  清空时把默认值写回控件。

**验证（实测）**

- ConsoleVerify **1211 PASS / 0 FAIL**；全量写回审计从 71 → **111 非颜色项**（新增 3 键 × 20 类型），
  颜色仍为 20 含重置 + 34 仅删键；跳过项 34（主要是 `backgroundImage` 无活控件读回器 + NotWritable）。
- 新增 `GUISCHEMA 基类外观`：`layout(True/True) cursor(True/True) map=True imageSafe=True`
  —— 背景布局/光标写回并清空回默认、光标名↔实例映射（含未知回退 Arrow）、无解析器时背景图不抛不改。
- 编辑器自检 exit 0：`属性 schema PASS：GameForm 标题可设可清 · 边框默认 Normal 可关可还原 ·
  背景布局/鼠标光标可写可还原 · GroupBox 自动滚动默认 false 可开关 · 文本行白名单`。
- 6 目标 Debug/Release 0 错误。

**已知限制**

- `backgroundImage` 没有「活控件读回器」（`Control.BackgroundImage` 是 `Texture2D`，不记资产名）⇒
  属性框缺键时显示空、审计不做写回校验；清空/写入的正确性由 `backgroundLayout` + 自检覆盖兜底。
- 光标目前只是数据（`Control.DefaultCursor`），真正 `Mouse.SetCursor` 在悬停路径；headless 下不触发。

---

### 2.46 颜色还原通用化 · .comc 编辑器框选/页序 · 精灵子区域（2026-10-26）

**① 颜色「清空 = 还原」通用化**

- 15 个控件类改 `partial`，新增 `Controls/ControlColorReset.cs`：每个颜色槽位一个 `ClearXxxColor()`
  （`Control.ClearColorSlot(ref Color?, nameof(X))` 置 null + 通知）。
- `GuiPropertySchema.ColorResets`（(类型,键) → 还原动作）+ `BuildMerged` 自动给颜色 def 挂 `Reset`，
  **不用逐个改 34 个 ColorDef**；`GuiPropertyDef` 增一个「复制并替换 Reset」的构造。
- 审计收紧：**颜色缺 Reset 且不在豁免清单 ⇒ 直接失败**（防以后新增颜色忘配）。唯一豁免：
  `CheckBox.foreground`（直接写 `TextRenderable`，没有 `Color?` 空槽位）。
- 实测：审计 **53 颜色含重置 + 1 颜色仅删键（豁免）**。

**② `.comc` 编辑器：框选多选 + 页条拖拽排序**

- 框选：空处按下开始拉框（画在设计空间、叠加层不裁剪），松手按 `GuiTreeLayout.Intersects` 选中；
  Ctrl = 追加。与场景视口同一套 `Normalize/Intersects`。
- 页条拖拽：命中运行时 `TabPage.PageBounds`（经 `_transform.ToDesign` 回设计坐标）→ 按下即切页并开始拖，
  拖动中实时重排 `Children` + 同步 `selectedIndex`，松手一条 `GuiReorderNodeCommand`。
- 自检：`.comc 编辑器交互 PASS：框选多选 5 个 · 页条拖拽排序 + 撤销还原`。

**③ PictureBox 精灵子区域 + 图片尺寸提示**

- 新增 4 个 int 键 `sourceX/sourceY/sourceW/sourceH`（宽/高 0 = 整张图），
  `ApplySourceRect` 把分量合并成 `Rectangle?`；★ 只在**写入正数**时用图片原始尺寸补齐另一边
  （否则先设宽时高还是 0，会被判成整张而清空）；清 0 真正回到整张图。
- 图片资产下拉显示像素尺寸（`W×H`），选图时不必打开图片查看器。
- 自检/CV：`精灵子区域：set=True shift=True cleared=True`。

**验证**：ConsoleVerify **1211 PASS / 0 FAIL**（审计 115 非颜色 + 53 颜色含重置 + 1 豁免）；
编辑器自检 exit 0（新增两条 PASS）；6 目标 Debug/Release 0 错误。

**仍留到后续**

- 图片选择器缩略图预览（当前只显示像素尺寸，无缩略图）。
- `RichTextBox` 光标/选区/未闭合标签色、`GameForm` 标题栏三色（需要新增键，未在本轮）。
- `backgroundImage` 无活控件读回器（`Texture2D` 不记资产名）。

---

### 2.47 长尾颜色补全 + 图片资产缩略图（2026-10-26）

**① RichTextBox 5 个颜色键 + GameForm 3 个键**

| 类型 | 新增键 |
|---|---|
| RichTextBox | `focusedBorder` / `caretColor` / `selectionBackground` / `tagLiteralBackground` / `tagLiteralText` |
| GameForm | `titleForeground`（`ForegroundColor`）/ `titleBackground`（`TitleBackgroundColor`）/ `textAlign`（标题对齐 Enum） |

- 颜色全部接入 `ColorResets`（`ControlColorReset.cs` 里 RichTextBox 的 5 个 `ClearXxxColor()` 早已写好，
  本轮补 GameForm 两个 + 把 `GameForm` 改 `partial`）。
- ★ **命名空间坑**：`GameForm` 在 `StoneEngine.GUI`，而 `ControlColorReset.cs` 在
  `StoneEngine.GUI.Controls` —— partial 必须同命名空间，否则编译器会当成另一个新类（字段全部找不到）。
  已在该文件末尾单开 `namespace StoneEngine.GUI { public partial class GameForm … }`。
- 审计自动纳入：**116 非颜色 + 60 颜色含重置 + 1 颜色仅删键（CheckBox.foreground 豁免）**。

**② 图片资产缩略图预览**

- `EditorApp.GetTextureHandle(assetName)`：资产名 → ImGui 纹理句柄，**按名缓存、只注册一次**，
  编辑器 `Dispose` 时统一 `UnregisterTexture`（否则每帧注册会泄漏 ImGui 纹理表）。
- 属性框的 `image` / `backgroundImage` 行：下拉下方显示缩略图（等比缩到 ≤120×90），
  悬停 tooltip 显示资产名与真实像素尺寸；下拉标题也带 `W×H`。
- 自检：`GetTextureHandle(null/"") == 0`、不存在的资产返回 0 且可重复调用（缓存路径不抛）。

**验证**：ConsoleVerify **1211 PASS / 0 FAIL**；编辑器自检 exit 0（`属性 schema PASS` 内含 `texHandle=True`）；
6 目标 Debug/Release 0 错误。

**仍留到后续**

- `backgroundImage` 无活控件读回器（`Texture2D` 不记资产名），审计按「无读回器」跳过。

---

### 2.48 GUI 数据绑定（单向：组件属性 → 控件，2026-10-27）

**范围**：源 = 场景节点的组件 `<c>[SceneProperty]</c>` 属性；目标 = `text` + schema 键；**只做单向**；
编辑器 GUI 视口也执行（只读源、不回写、不触发脚本）。

**数据模型**

- `GuiNodeData.Bindings : List<GuiBinding>?`（`target` / `path` / `format`），**值从不落盘**。
- 路径语法 `[ "/" ] [节点段...] 组件键 / 属性名`：`/` 开头从最顶层节点起算，否则相对挂载节点；
  组件键先 `FullName` 精确、再 `Type.Name`（短名多命中 ⇒ 失效要求全名）。
- **资产版本仍是 6**（旧档缺 `bindings` = null；新档给旧引擎 = 未知字段静默忽略）。升 7 会让旧编辑器/Player 直接拒绝加载。
- `Normalize`：target trim、path 归一（**解析失败保留原串**，运行时报失效）、同 target 去重、空表归 null；
  `Clone` 逐项深拷贝。
- **`.comc` 模板内不支持绑定**：`BakeCompositeClone` / `ScaleCompositeChildren` 把克隆节点 `bindings` 清空
  （否则 N 个实例按同一绝对路径互相写串）。

**运行时**

- `GuiBindings`（`ConditionalWeakTable<Desktop,…>` + `ConditionalWeakTable<Control,…>`）：
  `AttachAll/DetachAll/Tick/IsTargetBound`。
- **每帧 tick 双挂**：`Desktop.Update`（`!IsEnable` 之后、`!InputEnabled` **之前**）+ `Desktop.Draw`（`!IsVisible` 之后）。
  ★ 编辑模式 `InputEnabled=false`，只挂 Update 的尾部会让编辑器视口永不刷新；Draw 是兜底，`LastWritten` 保证幂等。
- **两道闸门**：`LastWritten` 比较（值没变零写入 → 不重置 TextBox 光标）+ `text` 目标焦点跳过（失焦补写）。
- 值格式化走既有字符串协议（`FormatFloat` / `GuiColors.Format` / 枚举名 / `x,y` / `x,y,w,h`），
  全程 `InvariantCulture`；`null` = 不写不算错；类型不支持 ⇒ 失效。
- 源解析失败：保留旧值 + **错误文本变化才 Warn**（每绑定最多 3 条）+ 编辑器现场解析红字。
- 写入整体包在 `GuiControlEvents.BeginSuppress/EndSuppress` 抑制区内 ⇒ **绑定写入不触发脚本 `textChanged`**。
- `AttachAll` **可合并**（保留已有条目的编译缓存与 LastWritten），并在 `GuiLivePreview.Apply` 末尾也调用
  —— 编辑器里「刚加的绑定」不会重建控件树，只挂 Rebuild 会漏。
- 逃生开关 `GuiBindings.Enabled`。

**写入守卫（唯一拦截点）**

- `GuiTreeAsset.ApplyToControl`：`text` 分派整块 + `TabPage.Text` 各自 `IsTargetBound(data,"text")` 守卫。
- `GuiPropertySchema.ApplyAll`：循环内 `IsTargetBound(data, def.Key)` 跳过 —— 覆盖 Build / ApplyTree / 活预览三条路径。
- 布局 / Visible / Enabled / 背景 / 锚点 / 字体**不守卫**（不在可绑定范围）。
- 优先级：**绑定（每帧最后写）> 实例覆盖 > 模板 > 控件默认**。

**目标目录**

- `GuiBindableTargets.For(type)` = `text`（若 `GuiTextTargets.Supports`）+ `GuiPropertySchema.For(type)` 可写项；
  `TabControl.text` **三重拒绝**（目录拒绝 + `GuiTextTargets.Apply` 短路 + `ApplyToControl` 原有短路）。
- `GuiTextTargets` 同时成为编辑器「文本」行判据的单一来源（`TypeHasText` 已委托）。

**编辑器**

- 检查器第四个折叠区「数据绑定（N）」：目标下拉（已占用目标置灰）/「选择源…」/删除/现场解析状态（绿=当前值，红=失效原因）。
- 源选择器是**独立窗口**（禁 `BeginPopupModal`）：节点树 → 组件 → 属性（中文 Label + CLR 名），带搜索。
- 无场景上下文（独立 `.comc` 编辑器）：不能加/改，但已有绑定只读展示且可删。
- 撤销：`GuiBindingCommand`（深拷贝 before/after，`Change=Properties`）+ `GuiEditSession.EditBindings/CommitBindings`。

**验证（实测）**

- ConsoleVerify **1211 PASS / 0 FAIL**，新增 `GUIBIND` 5 条：路径（相对/绝对/往返/非法/归一）、
  格式化（**de-DE 下仍是点号小数**、类型表、`null` 静默、`Format` 串取原始数值）、
  模型（v6 往返 / 旧档无 bindings / 去重 / Clone 深拷贝）、目标目录（TabControl 无 text / NotWritable 排除 /
  `IsTargetBound` 大小写归一）、真实解析（节点→组件→`UserTag`，改值后重新解析拿到新值）。
- 编辑器自检 exit 0：`数据绑定 PASS：组件 UserTag → Label.text（真实 Update 钩子）· 跟随源变化 ·
  Apply 守卫 · 焦点保护 · 撤销重做 · 落盘 v6 · 失效降级 · 逃生开关 · 不触发脚本事件`。
- **负向对照（证明断言不空转）**：临时把 `ApplyToControl` 的 `textBound` 强制为 `false` 再跑自检 ⇒
  `applyGuard=False` 连带 `focus/invalid/switch` 全红；还原后重新全绿。
- 6 目标 Debug/Release 0 错误。

**明确不做 / 已知限制**

- 双向绑定、脚本字段源、全局变量源、控件↔控件绑定；集合绑定；表达式/转换器链（只有 `Format` 复合格式）。
- `visible/enabled/background/tooltip` 等基础属性行不可绑（非 schema 键）。
- 撤销绑定后下一帧会被源值写回（单向绑定的固有语义）。
- 节点名含 `/` 无法表达路径（选择器会标红）。

---

## 3. 关键代码地图

| 文件 | 职责 |
|---|---|
| `src/Engine/StoneEngine.GUI/GuiTreeAsset.cs` | `.gui`/`.comc` 模型 v5（`GuiAssetKind`）、JSON/kind 推断/根归一、控件工厂、构建/就地写回（含 Composite 展开 + 组合控件根 (0,0)）、`ApplyTree(layoutOnly)`、节点复制 JSON |
| `src/Engine/StoneEngine.GUI/GuiComposite.cs` | 组合控件常量/canonical 名（去 `.comc`，兼容旧 `.gui` 引用）、`GuiTemplateResolver`（`.comc` 文本注入、候选、缓存、按 CompositeControl 解析） |
| `src/Engine/StoneEngine.GUI/GuiCompositeInstance.cs` | 数据驱动组合实例容器（`.comc` 内容根 + authored Enabled/Visible 级联） |
| `src/Engine/StoneEngine.GUI/GuiDesignTransform.cs` | 设计分辨率适配变换（None/Fit/Stretch）+ 锚点文本读写 |
| `src/Engine/StoneEngine.GUI/GuiThemes.cs` | 资产级主题名解析（内置主题） |
| `src/Engine/StoneEngine.GUI/GuiFonts.cs` | 字体资产解析（字节提供者注入 + 基字体/控件克隆缓存） |
| `src/Engine/StoneEngine.GUI/GuiControlEvents.cs` | 控件事件键 + 事件挂接 + `IGuiEventDispatcher` |
| `src/Engine/StoneEngine.GUI/GuiPropertySchema.cs` | 类型专属属性描述表 + 颜色读写（`GuiColors`） |
| `src/Engine/StoneEngine.GUI/GuiTreeLayout.cs` | 布局纯函数：绝对矩形/命中/手柄/缩放/吸附/参考线/框选/对齐/等间距/整体缩放 |
| `src/Engine/StoneEngine.GUI/UIDesktop.cs` | 运行时组件、GuiAsset 加载、`.comc` 解析器注入、组合实例日志、布局重适配（layoutOnly）、Reload、图片资产解析、视口表面覆盖 |
| `src/Engine/StoneEngine.GUI/GUIDesktop.cs` | GUI 功能节点 + `IEditorNodePolicy` |
| `src/Engine/StoneEngine.GUI/UIRenderer.cs` | UI 层绘制、RT 合成、Viewport/Scissor 恢复 |
| `src/Engine/StoneEngine.GUI/Controls/ComboBox.cs` / `ListBox.cs` | 未挂载填项健壮性 + `ClearItems` |
| `src/Engine/StoneEngine.GUI/Controls/TabControl.cs` | 未挂载页尺寸兜底 + 挂载/字体变化重排页条（资产化改动） |
| `src/Engine/StoneEngine.GUI/Desktop.cs` | `LayoutChanged`、表面尺寸覆盖 / 指针平移（编辑器视口 RT 对齐） |
| `src/Engine/StoneEngine.Resources/StringLoader.cs` / `JsonLoader.cs` | 文本/JSON 加载剥离 UTF-8 BOM |
| `src/Engine/StoneEngine.SceneAssets/GuiEventBridge.cs` | 控件事件 → `[EventCallback]` 桥 + 模块初始化安装 |
| `src/Editor/StoneEngine.Editor/Play/HeadlessBuild.cs` | 无头构建 CLI（`--build`） |
| `src/Engine/StoneEngine.ImGui/ImGuiSystem.cs` | ImGui 组帧；`UiScale`（DPI → FontGlobalScale） |
| `src/Editor/StoneEngine.Editor/UI/DpiUtil.cs` | 窗口 DPI 检测/换算（多显示器） |
| `src/Engine/StoneEngine.Runtime/ScriptedInputScript.cs` | Player `--input-script` 时间线解析/帧状态 |
| `src/Editor/StoneEngine.Editor/Gui/GuiPageLayout.cs` | TabPage 页面区域 + 页标签矩形（设计坐标） |
| `src/Editor/StoneEngine.Editor/Gui/GuiEditSession.cs` | 共享编辑会话（选中/脏/撤销栈/结构命令/剪贴板/对齐分布） |
| `src/Editor/StoneEngine.Editor/Gui/GuiCommands.cs` | GUI 撤销命令（布局/值/插入/移除/重排/组合） |
| `src/Editor/StoneEngine.Editor/Gui/GuiLivePreview.cs` | 编辑期活预览（Screen/CompositeControl 两种 kind；重建/就地同步/设计变换/`.comc` 解析/Composite 尺寸检测；组合控件根保持 (0,0)） |
| `src/Editor/StoneEngine.Editor/Gui/CompositeControlInfo.cs` | `.comc` 目录条目（canonical 名/Catalog 名/Uri/设计尺寸） |
| `src/Editor/StoneEngine.Editor/SceneViewport/GuiViewportController.cs` | 视口命中/拖动/缩放（单选+多选）/框选/吸附 |
| `src/Editor/StoneEngine.Editor/SceneViewport/EditorOverlay.cs` | GUI 模式叠加层（按设计变换绘制） |
| `src/Editor/StoneEngine.Editor/UI/GuiEditorPanel.cs` | 唯一共享控件树/检查器面板：`SwitchSession` 在 `.gui/.comc` 间切换，窗口 ID 固定；右键菜单/资产/控件属性、富文本、事件；`compositeMode` 暴露根背景/输入穿透并隐藏资产主题/字体 |
| `src/Editor/StoneEngine.Editor/UI/CompositeControlEditorPanel.cs` | **独立 `.comc` 预览**：自带 Desktop/RT、1:1 可滚动画布、根左上角、网格吸附、根/子控件拖拽缩放、按需边框、Toolbox 落点、保存/刷新 |
| `src/Editor/StoneEngine.Editor/UI/GuiToolboxPanel.cs` | 控件列表（Toolbox）：17 类可添加控件 + 「创建组合控件…」+ `.comc` 列表；拖到视口/双击添加 |
| `src/Editor/StoneEngine.Editor/UI/EditorUi.cs` | 打开/会话池、GUI 模式快捷键、F5 保存、关闭面板、Toolbox/检查器接线；独立组合控件面板池 + 创建模态 |
| `src/Editor/StoneEngine.Editor/EditorApp.cs` | ActiveGuiSession/活预览/设计变换/`AddGuiControlAt`/`AddGuiCompositeAt`/`CompositeControls` 目录/`OpenCompositeControlEditor`/`SyncGuiHost`/缓存失效/自检 |
| `src/Editor/StoneEngine.Editor/SceneViewport/GizmoController.cs` | Transform Gizmo（GUI 模式整块早退） |
| `src/Editor/StoneEngine.Editor/Commands/EditorCommands.cs` | `CommandStack.NextUndo/NextRedo` |
| `docs/CodeWiki/15-editor.md` | 编辑器使用/实现文档，含 GUI 专节 |
| `tools/StoneEngine.ConsoleVerify/Program.cs` | `GUIEDIT` / `GUIADAPT` 段：schema/布局数学/会话/适配/多选布局 |

---

## 4. 当前资产示例（v6；`.comc` 组合控件见 §2.29、实例覆盖见 §2.32）

```json
{
  "version": 4,
  "name": "MainMenu",
  "designWidth": 1280,
  "designHeight": 720,
  "scaleMode": "Stretch",
  "theme": "Light",
  "font": "fonts/main",
  "fontSize": 18,
  "root": {
    "type": "Panel",
    "name": "Root",
    "x": 0,
    "y": 0,
    "width": 1280,
    "height": 720,
    "visible": true,
    "enabled": true,
    "inputTransparent": true,
    "backgroundColor": "#00000000",
    "children": [
      {
        "type": "Button",
        "name": "StartButton",
        "x": 40,
        "y": 80,
        "width": 180,
        "height": 44,
        "text": "Start",
        "visible": true,
        "enabled": true,
        "anchor": "Right",
        "font": "fonts/title",
        "events": {
          "click": "OnStart"
        },
        "properties": {
          "foreground": "#FFFFFF",
          "borderThickness": "2",
          "textAlign": "Center"
        },
        "children": []
      }
    ]
  }
}
```

字段说明：

- `properties` 省略 = 全部用控件/主题默认；单个键省略 = 该属性默认；
- `scaleMode` 固定 `Stretch`（唯一模式）：设计画布按两轴铺满目标表面；旧 None/Fit 加载即迁移；
  `designWidth/Height` 是缩放的设计基准（也是编辑器设计框/根铺满按钮的尺寸）；
- `theme` 省略 = 跟随全局；内置 `Dark`/`Light`/`MidnightBlue`/`WarmDark`；
- `font` 省略 = 引擎内置字体；填 Content 下 `.ttf/.otf` 的资产名；`fontSize` 省略 = 16；
- 控件级 `font` 覆盖资产默认字体；`events` 的键见 §2.12（`click`/`checkedChanged`/`textChanged`/
  `valueChanged`/`selectedChanged`），值 = `[EventCallback]` 方法名；
- `anchor` 省略 = 左上（位置固定）；`Right`/`Bottom`/`All`/`Center` 等在容器尺寸变化时生效；
  锚定边距以**构建时的实际矩形**为基准（设计边距 × 缩放比例）；
- `.gui`（Screen）根 Panel：`inputTransparent = null` 默认穿透；`backgroundColor` 为空默认透明。
- `.comc`（CompositeControl）根 Panel：**不强制**穿透/透明；`backgroundColor` 空 = 主题默认，
  `inputTransparent` 按值保存（null = false）；根宽高 = 设计尺寸，实例构建时保留这些外观。
- 窗口尺寸变化会经 `Desktop.LayoutChanged` 自动重新适配（见 §2.7 / §2.11 说明）。

---

## 5. 当前组件策略

```csharp
[OnlyAcceptComponent(typeof(UIDesktop))]
public sealed class GUIDesktop : Node, IEditorNodePolicy
```

- `Transform`、`ScriptComponent` 实现 `IUniversalComponent`，任意节点可挂载；
- `UIDesktop` 是 GUIDesktop 的 `RequiredComponent`，自动补齐；
- 普通节点不再出现 `UIDesktop`、`TileMapCollision2D`、`TileMapEventZone`、`TileMapObjectSpawner` 等组件；
- 三层拦截：编辑器候选、`EditorApp.AddComponent`、运行时 `ComponentCollection`。

---

## 6. 测试与基线

当前基线（2026-10-24 第二十轮 `.comc` 改版后）：

```text
ConsoleVerify: 1186 PASS / 0 FAIL（GUIEDIT 25 + GUIADAPT 14 + GUIWIDGET 6 + GUILOOK 7 +
                HEADLESS 3 + GUIHOST 5 + GUIEXTRA 8 + GUICOMPOSITE 26）
Editor --selfcheck --smoke=90: exit 0（含页条拖拽排序 + 独立组合控件编辑器 PASS）
Engine Debug/Release: 0 错误
Editor Debug/Release: 0 错误
无头构建 + Player（--validate + --input-script 点击 .comc 内 Button → 脚本 [EventCallback]）：
  [GUI] 控件树《ui/Main》构建成功：1 个根控件 / 4 个控件（组合实例 1）
  + [COMPOSITE_TEST] OnCardClick fired + [GUI] 控件事件 OnCardClick 已执行
  + PLAYER_SMOKE_PASS frames=450
裁剪：PruneUnusedAssets=true 输出保留 ui/Main.gui + ui/Card.comc + assets.json
```

★ 现在验证 Player 不再需要手工拷产物：`--build` 直接产出可运行输出（见 §9）。

关键回归项：

- M5 GUI 控件树 JSON 往返/嵌套构建/文件保存读取、`.gui` 资产分类、GUIDesktop 候选与组件过滤；
- **GUIEDIT（25 项）**：
  - schema 往返（`properties` 保留 / 缺键回退默认）；v1 旧档兼容 + 保存升级当前版本；
  - 类型专属属性真的落到控件（Button/CheckBox/NumericUpDown/ComboBox/ListBox/PictureBox）；
  - 构建映射表（数据节点 → 控件）+ `ApplyToControl` 就地同步；
  - 布局纯函数：嵌套绝对矩形、最深命中、父容器裁剪、隐藏跳过、8 手柄、八向缩放/对边固定/最小尺寸、
    网格吸附（含负数）、对齐吸附 + 参考线、父容器钳制、缩放只吸附拖动边、框选归一化/相交、设计框、绝对→本地；
  - 会话：添加唯一命名、撤销/重做（对象保留）、布局命令、同级重排、复制/粘贴（+8 偏移/改名/一次撤销）、
    删除可撤销、根不可删、容器内添加、保存/重载一致、脏标记、颜色解析。
- **GUIADAPT（14 项，v3）**：
  - 设计变换 None/Fit/Stretch + 点/矩形/长度往返（含居中偏移）；
  - 构建缩放：根/子控件位置尺寸、嵌套相对坐标、字号随 `min(scale)`、Fit 偏移只加根；
  - 锚点文本（标志组合/空串/非法值/格式化）+ 构建时写入 `Control.Anchor`；
  - v2→v3 兼容（缺字段默认）+ v3 往返（scaleMode/anchor/fontSize）；
  - 多选布局：外接框/六向对齐/横纵等间距/整体缩放映射 + 会话命令（各一条撤销）；
  - BOM 容错：`StringLoader`/`JsonLoader`/`.gui` 文本跳过 UTF-8 BOM。
- **GUIWIDGET（6 项，第四轮）**：
  - 白名单：TabControl/RichTextBox 可资产化，TabPage 只能由 TabControl 派生；
  - TabControl 构建：两页/页标签/页内控件/选中页/页专属样式；非 TabPage 子节点被忽略并告警；
  - RichTextBox：BBCode 源文本 + 基准字号/只读属性落到控件；
  - TabPage 页面区域覆盖：页内容按运行时页面原点换算 + 未选中页隐藏 + 命中页内控件；
  - `ApplyTree` 重新适配：就地按新变换重写（TabPage 内控件同样缩放）。
- **GUILOOK（7 项，第五轮）**：
  - 主题解析（内置名/未知回退/显示名）；
  - 字体资产缺失/未接线/空/异常都安全回退（不抛、不换字体）；
  - 事件键按控件类型（click/checkedChanged/textChanged/valueChanged/selectedChanged）；
  - 事件分发：勾选/选中项/选中页 + 方法名**活改**（无需重建）+ 无 dispatcher 空转；
  - v4 往返（theme/font/fontSize/控件字体/事件表）+ v3 兼容升级 v4。
- **HEADLESS（3 项，第五轮）**：
  - 工程路径解析（目录唯一 `.smgproj` / 空目录 / 多工程要求显式指定）；
  - 构建配置选择（激活/按名大小写不敏感/未知名报错）；
  - 组件注册表与编辑器同源扫描。
- **GUIHOST（5 项，第六轮）**：
  - Stretch 唯一化（旧 Fit 加载迁移 + 保存写 Stretch）；
  - 根面板归一（位置/大小/穿透/透明/可见/启用/无锚定）；
  - 根面板构建（铺满目标表面 + 固定属性 + 子控件不受影响）；
  - Stretch 变换（1280×720 → 1600×900，scale=1.25，无偏移）；
  - 非编辑隐藏选项默认开。
- **GUIEXTRA（5 项，第七轮）**：
  - .uith 分类为 Theme + 导入白名单；
  - 主题 XML 提供者解析/缺失回退/内置优先级；
  - `ScriptedInputScript` steps 解析/帧叠加/缺 frame 报错；
  - DPI 换算/钳制/描述/无窗口回退；
  - GUI 网格/隐藏选项默认开。
- 编辑器 selfcheck：
  - GUIDesktop 创建、Transform 锁定、UIDesktop 自动挂载、离开恢复默认 Gizmo；
  - **GUI 视口可视化编辑**：进入 GUI 模式 → 会话 3 控件映射 → 抓住 Button 拖动 7 帧（叠加层真帧绘制）
    → 松手入撤销栈 → 撤销/重做 → 保存/重载一致 → 右下手柄缩放 → 撤销还原；
  - **多选整体缩放**（外接框手柄，一条撤销）+ **Fit 适配**（活预览位置/尺寸 == 设计变换换算结果）；
  - **TabControl/RichTextBox**：页映射（2 页）、页面区域覆盖 ≠ 资产占位、未选中页隐藏、
    页内控件命中、BBCode 文本/基准字号生效；
  - **UIDesktop resize 重新适配**：ReloadGuiAsset 后按 Fit 构建，`RefitToTargetSize(1280,720)` 回到 1:1；
  - **主题/字体/事件**：Light 主题落到 `Desktop.Theme`、字体资产缺失回退到指定字号、CheckBox 事件分发；
  - **Stretch 唯一化 / 根面板固定 / 表面+指针映射 / 未编辑隐藏**（第六轮）：根铺满视口 RT、固定属性、
    根不可拖动、`Desktop.SurfaceSizeOverride == RT`、`PointerOffset == 视口原点`、隐藏/恢复/关开关常显；
  - **页条拖拽排序**（第七轮）：第 2 页标签拖到第 1 页 → 数据重排 → 一条撤销 → 撤销/重做还原；
  - **GUI 保存缓存失效**（第八轮）：新增标记控件 → 保存 → `IResourceManager.Load<string>` 读到新内容；
  - **工具箱落点添加**（第九轮）：视口设计坐标添加 CheckBox → 中心对齐 → 撤销移除；
  - UIDesktop 渲染后视口 RT 保持（真帧时出现，见 §2.10 说明）。

### 复现命令

```powershell
$env:STONE_ENGINE_ROOT='D:\StoneEngine'
dotnet build 'D:\StoneEngine\src\Engine\StoneEngine.sln' -c Debug
dotnet build 'D:\StoneEngine\src\Editor\StoneEngine.Editor.sln' -c Debug
& 'D:\StoneEngine\tools\StoneEngine.ConsoleVerify\bin\Debug\net8.0-windows\StoneEngine.ConsoleVerify.exe'
& 'D:\StoneEngine\src\Editor\StoneEngine.Editor\bin\Debug\net8.0-windows\StoneEngine.Editor.exe' --selfcheck --smoke=90

# 无头构建 + Player 冒烟（不再手工拷产物）
& 'D:\StoneEngine\src\Editor\StoneEngine.Editor\bin\Debug\net8.0-windows\StoneEngine.Editor.exe' --build 'D:\STEG_PROJ\STEG_PROJ.smgproj' --config Debug
& 'D:\STEG_PROJ\Builds\Debug\STEG_PROJ\StoneEngine.Player.exe' --manifest 'D:\STEG_PROJ\Builds\Debug\STEG_PROJ\game.json' --validate
& 'D:\STEG_PROJ\Builds\Debug\STEG_PROJ\StoneEngine.Player.exe' --manifest 'D:\STEG_PROJ\Builds\Debug\STEG_PROJ\game.json' --smoke=45
```

构建缓存（UI/场景修改通常热构建约 10–12s；宿主/脚本变化会冷构建）：

```text
%LOCALAPPDATA%\StoneEngine\BuildCache\{PlayerPublish,EnginePackages,ScriptPackages}
```

---

## 7. 当前明确缺口

### 7.1 视口编辑

- 多选整体缩放已支持（外接框手柄），但**不支持旋转**、不支持拖拽改变父子关系（改父容器请用树面板/属性）；
- 多选整体缩放只吸附网格（没有兄弟对齐参考线：整体框的对齐语义不唯一）；
- 没有吸附到控件中心以外的"等间距/分布"辅助参考线（布局工具已能等间距分布）；
- 控件旋转/缩放（Transform 式）不支持（GUI 控件本来就是轴对齐的）。

### 7.2 面板

- 没有图层顺序可视化（只有上移/下移/置顶/置底 + 同级顺序文本）；
- 关闭确认只拦窗口 X；程序化关闭（离开 GUIDesktop）不弹提示（会话保留，改动不丢）；
- 没有撤销历史列表（只有 Ctrl+Z/Y + 名称提示）。

### 7.3 属性/控件

- 图集区域选择（Sprite 子区域）；`Label` 的宽高在运行时被 `Size = 文本尺寸` 覆盖（资产值会存，但运行时不生效）；
- 字体：只有**显式设置**的 `fontSize` 会随设计缩放；未设置字号时用资产/桌面默认字体（不随缩放）。
- **组合控件 MVP**：实例 `children` 忽略；无 per-instance 覆盖（删子控件/改属性/换事件）、无模板参数/
  继承；模板内事件所有实例共享；实例只做两轴 Stretch（无 Fit/None/保宽高比）；像素属性
  （padding/border）不随实例比例缩放；模板改名/删除不自动重写实例引用；缺失模板只警告 + 空容器。
- `TabControl` 页条高度按字体行高算：未显式设字号时页条**不随 Fit 缩放**，页内容区会略高；
  需要比例一致就给 TabControl 设一个 `fontSize`。
- 页内控件不能拖出页面（要换页请剪切/粘贴或改树结构）；页顺序用上移/下移。
- `RichTextBox` 工具栏覆盖选区包裹/颜色/字号/对齐/清除格式；**没有**可视化富文本渲染预览
  （预览是"去标签文本"），也没有撤销粒度更细的编辑历史。
- 事件回调参数只有「无参 / Node（GUIDesktop 节点）」两种（与脚本 `[EventCallback]` 白名单一致），
  没有 sender 控件 / 事件参数对象；找不到时回退到场景内其它节点（UI 控制器脚本）。
- 主题资产（`.uith`）与内置主题都按**资产级**统一；不支持按控件覆盖主题。
- 字体下拉列出 `Catalog.Fonts`；若字体资产未注册（例如刚拷进 Content 还没刷新目录）要重新扫描资产。
- DPI：只放大 ImGui 字体（`FontGlobalScale`），控件 style padding 不缩放；字体图集不重建。

### 7.4 运行时/编辑器一致性

- 编辑器 UI 已合成进视口 RT，活预览让「编辑的 == 运行时构建的」；
- **Stretch 唯一模式**：设计画布按两轴铺满目标表面（编辑器 = 视口 RT，Player = BackBuffer）；
- **窗口 resize 会重新适配**：`Desktop.LayoutChanged` → `UIDesktop.RefitToTargetSize`，
  就地重写布局并重捕获锚点；
- **编辑器宿主表面/指针对齐**：`SurfaceSizeOverride` / `PointerOffset`（F6 与编辑态同口径）；
- 主题/字体在**构建前**应用到 Desktop；改外观走会话 Reload 重建；
- 未做：DPI 下的控件 padding 缩放、字体图集按 DPI 重建。

---

## 8. 下一模块建议

按优先级：

1. DPI 完整化（style padding/字号图集按 DPI 重建，而不是 FontGlobalScale 放大）；
2. 富文本可视化预览（BBCode 渲染预览/取色器拖拽选色）；
3. 主题按控件覆盖（Control.ThemeOverride 写进 .gui）；
4. 页条拖拽时自动滚动（页很多时）、节点树内拖拽排序；
5. Player 脚本化输入的键盘/滚轮步骤 + 断言回调次数。

---

## 9. 本轮的 Player 验证方式（重要，下一轮复核）

**第五轮起不再手工拷产物**：用无头 `--build` 直接产出可运行输出。

```powershell
$editor = 'D:\StoneEngine\src\Editor\StoneEngine.Editor\bin\Debug\net8.0-windows\StoneEngine.Editor.exe'
& $editor --build 'D:\STEG_PROJ\STEG_PROJ.smgproj' --config Debug
# 输出：D:\STEG_PROJ\Builds\Debug\STEG_PROJ\
& 'D:\STEG_PROJ\Builds\Debug\STEG_PROJ\StoneEngine.Player.exe' --manifest 'D:\STEG_PROJ\Builds\Debug\STEG_PROJ\game.json' --validate
& 'D:\STEG_PROJ\Builds\Debug\STEG_PROJ\StoneEngine.Player.exe' --manifest 'D:\STEG_PROJ\Builds\Debug\STEG_PROJ\game.json' --smoke=45
```

本轮实际验证（临时工程，导入用户真实 `MainMenu.gui`，不污染用户工程）：

1. `%TEMP%\stone_headless_proj`：最小 1 场景 + GUIDesktop（GuiAsset=MainMenu）+ 用户的 `MainMenu.gui`
   （WarmDark、Stretch、7 控件）+ 字体资产；
2. `--build` → `HEADLESS_BUILD_PASS`、`BUILD_PASS scenes=1 assets=2 refs=1`（2.8s）；
3. Player `--validate` → `PLAYER_VALIDATE_PASS`；`--smoke=45` → `[GUI] 控件树《MainMenu》构建成功：1 个根控件 / 7 个控件`
   + `PLAYER_SMOKE_PASS frames=45`，0 ERROR。

★ 表面尺寸/指针平移是**编辑器宿主**行为（Player 用 BackBuffer）；F6 与编辑态共用 `SyncGuiHost` 的同一套设置，
selfcheck 断言了 `SurfaceSizeOverride == 视口 RT` 与 `PointerOffset == 视口原点`。窗口 resize 的运行时重适配
仍无法在 Player 里脚本化，由 selfcheck 的 `RefitToTargetSize` 覆盖。

### 9.1 Player 脚本化输入端到端（第七轮）

```powershell
# 1) 临时工程：MainMenu.gui 的 Button 写 events.click=OnStart；GUIDesktop 挂 ScriptComponent(MenuEvents)
#    Scripts/MenuEvents.cs：[EventCallback] OnStart() => DebugLog.Info("[UITEST] OnStart fired")
# 2) 无头构建
& $editor --build <工程>.smgproj --config Debug
# 3) 脚本化输入：第 300 帧移到按钮中心，305 按下，308 抬起，320 移开
& '<输出>\StoneEngine.Player.exe' --manifest '<输出>\game.json' --smoke=450 --input-script '<工程>\input.json'
```

期望 player.log：

```text
[ScriptInput] 已加载 4 步，最后帧=320
[ScriptInput] 已接管输入快照：4 步，最后帧 320
[UITEST] OnStart fired
[GUI] 控件事件 OnStart 已执行（节点 GUIDesktop）
PLAYER_SMOKE_PASS frames=450
```

★ 关键点：脚本化快照的**上一帧**也必须是脚本状态（否则 Desktop 的按下/抬起边沿不成立）；
`ScriptBehaviourBridge` 必须实现 `IUniversalComponent`（否则 GUIDesktop 的组件白名单拒绝行为桥）。

---

## 10. 风险/护栏

- **禁止**删除 `UIRenderer` 的 Viewport/Scissor 保存恢复；
- **禁止**在 `PresentTarget != null` 时让 UI 末层直写 BackBuffer；
- GUI 节点 Transform 锁定是有意设计，不要为了"能拖"重新打开（拖动的是**控件**，不是节点）；
- 脚本组件是 `IUniversalComponent`，不要重新被 `OnlyAcceptComponent` 拦截；
- 旧 `.gui.json` 必须继续兼容，不能只认 `.gui`；v1–v4 资产必须继续能读（保存会升 v5）；
- 修改 `.gui` schema 必须升 `Version` 并提供旧档默认值；
- **组合控件必须每实例深拷贝**：不要把 `asset.Root` 直接挂进实例，也不要让两个实例共享克隆节点；
  克隆节点只属于本次构建，不写回会话/资产；
- **组合环/深度**：canonical `.comc` 名栈 + `GuiComposite.MaxDepth=16`；缺失/环/超深只警告 + 空容器，
  不要让一个坏组合控件拖垮整棵控件树；
- **Composite 实例 `children` 忽略**（组合控件内部在 `.comc` 编辑器里编辑）；`GuiControlFactory.IsContainer("Composite")`
  为 false，运行时 `GuiCompositeInstance` 才是容器，两个概念不要混；
- **含 Composite 的 resize 必须 `ApplyTree(layoutOnly:true)`**：否则会把克隆节点的可见/启用
  重放回实例级联结果；活预览 `Apply` 只遍历会话树，不要遍历克隆 map；
- **`.comc` 保存后必须重建预览**：`GuiTemplateResolver` 每次 Rebuild 新建，不做静态缓存；
  `Saved` 只置脏，下一 Tick 刷新 `CompositeControls`/`RefreshGuiPreview(forceRebuild)`/其它 GUIDesktop；
- **独立组合控件编辑器自带 Desktop/RT**：`CompositeControlEditorPanel` 不借用场景 Desktop；
  关面板必须 `Dispose`（注销纹理/释放 Desktop/RT、解事件），否则会泄漏 IME 钩子与 GPU 资源；
  根面板拖拽改设计尺寸时保持预览变换不重算（WinForms 语义：不缩放子控件），
  `BuildComposite`/`GuiLivePreview.Apply` 都保持组合控件根 (0,0)；
- **主题/字体必须在建控件之前应用**（`GuiTreeBuilder.ApplyAssetAppearance`）：控件挂载时按
  `Desktop.DefaultFont` 继承；建完再设只会影响之后新建的控件；
- 字体字节统一走 `GuiFonts.FontBytesProvider`（运行时/编辑器都注入 `IResourceManager.Load<byte[]>`），
  不要在 GUI 模块里直接引用 Resources；
- 事件处理器**实时读取** `GuiNodeData.Events`，不要改成挂接时快照（面板改方法名会失效）；
- **编辑器里 UI 的表面尺寸/指针空间只有一个来源**：`SyncGuiHost` → `Desktop.SurfaceSizeOverride`（视口 RT）
  与 `Desktop.PointerOffset`（视口面板原点）。不要在编辑器里另外乘缩放/加偏移（否则命中与显示再次错位）；
  该同步只在差异时设置，避免每帧重适配；
- **Stretch 是唯一模式**：不要重新开放 None/Fit 下拉；`GuiDesignTransform.Compute` 保留 Fit/None 只为纯函数
  与自检，构建/重适配/编辑器变换一律 Stretch；
- **根面板归一有两处**：`GuiTreeSerializer.NormalizeRoot`（加载/保存）与 `ApplyToControl(isRoot)`（运行时强制），
  修改根语义时两处必须同步；Screen 根强制透明/穿透，**CompositeControl 根保留背景/输入穿透**；
  根位置/大小来自设计画布（`.comc` 可在独立编辑器拖根边/角同步设计尺寸），不要从普通子控件字段改；
- **非编辑隐藏只恢复编辑器藏起来的桌面**（`_hiddenGui` 集合），不要无条件覆盖运行期脚本设置的可见性；
- **主题资产解析只有一个入口**：`GuiThemes.Resolve`（内置优先 → `ThemeTextProvider` 资产）。
  新增主题格式要同时改 `AssetCatalog`（Kind/MapType/白名单）与 `GuiThemes`；
- **富文本工具栏依赖 ImGui 文本回调**（`AllowUnsafeBlocks` + `CallbackAlways`）：不要改成"整段包裹"退回旧体验；
- **页条拖拽的状态在控制器里**（`DragMode.PageTab`）：重排只改 `TabControl.Children` 顺序并重建预览，
  撤销由松手时的一条 `GuiReorderNodeCommand` 负责，不要在拖动中每帧入栈；
- **Player 脚本化输入只在 `--input-script` 下接管**（`InputPipeline.SnapshotTransformer`），
  正常 Player 必须保持 null，避免覆盖真实设备输入；
- **`ScriptBehaviourBridge` 是通用组件**（`IUniversalComponent`）：否则 GUIDesktop 等
  `OnlyAcceptComponent` 节点无法挂 UI 脚本；
- **GUI 会话保存后必须失效资源缓存**（`GuiEditSession.Saved` → `IResourceManager.Invalidate`）：
  活预览用内存资产、F6/Player 用 `Load<string>` 读磁盘，漏了就会「编辑可见、预览消失」；
- **F6 前必须保存 GUI 会话**（`TryFlushForPreview` 已并入 `SaveGuiEditorsForPlay`），不要只在 F5 保存；
- **编辑界面只有一个属性入口**：检查器的 `DrawInspector`（资产 + 控件）。不要在控件树窗口重新加属性栏/工具栏；
  控件操作走 `DrawNodeContextMenu`；
- **工具箱添加只有一个落点入口**：`EditorApp.AddGuiControlAt`（普通控件）/
  `AddGuiCompositeAt`（`.comc` 组合控件，尺寸取设计尺寸）；场景视口只负责换算设计坐标并调用它；
  独立组合控件编辑器有自己的落点入口（`CompositeControlEditorPanel.AddControlAt/AddCompositeAt`）；
- **组合控件发现**：`AssetCatalog.CompositeControls`（Content 下任意 `.comc`）是唯一权威列表；
  `EditorApp.RefreshCompositeControls` 解析 `CompositeControlInfo`，实例按 `properties.template`
  canonical 名解析；不要再引入 `.gui` 标记或固定目录；
- `SceneAssets` 引用 `GUI` 是为了 `GuiEventBridge`（GUI 不反向依赖，无环）；不要把 GUI 的代码反向搬进 SceneAssets；
- **无头构建与 F5 共用 `PlayBuildService`**：新增请求字段时两处都要补（`EditorApp.PrepareForRunSnapshot` /
  `HeadlessBuild.Run`）；
- 锚点边距以「构建时的实际矩形」为基准捕获；**重新适配（resize）后必须 `RecaptureAnchors()`**，
  否则下一次 resize 会按旧比例跳动（`ApplyTree(..., recaptureAnchors: true)` 已处理）；
- 窗口 resize 的触发顺序是 `PerformLayout()` → `LayoutChanged` → 重新适配；不要改成在 `UpdateTransform`
  之前触发（锚点会以旧尺寸为准）；
- `UIDesktop.ReloadGuiAsset()` **必须 Invalidate 资源缓存**（否则 `Load<string>` 拿到旧 JSON，热重载假成功）；
- TabControl 的子节点只能是 TabPage；页区域/可见性由编辑器注入 `RectOverride/VisibleOverride`，
  不要在叠加层/命中里另写一套页面坐标；
- TabPage 不可拖动/无手柄（位置由 TabControl 决定）；页内控件坐标相对页面内容区；
- 未挂载控件不要读 `Font`（TabPage 文本尺寸/竖排折行都要有兜底），否则资产构建阶段会 NRE；
- 文本/JSON 资产加载必须容忍 BOM（`StringLoader`/`JsonLoader` 已处理，不要删掉）；
- ConsoleVerify 的 `GUIEDIT` / `GUIADAPT` / `GUIWIDGET` 段是纯逻辑基线，改布局数学/会话命令/schema
  必须同步更新。

---

## 11. 已知示例工程

- `D:\STEG_PROJ`：真实工程；`Data/Content/MainMenu.gui`（4 控件：1 根 + 3 子；用户已切到 `scaleMode=Stretch`，
  当前 v3，保存后升 v4）。
- 旧 `UI` 普通节点在打开场景时迁移为 `GUIDesktop`。
- 如果旧 `.gui.gui.json` 仍存在，可继续打开；新建设施默认写 `.gui`。

---

## 12. 完成度判断

| 能力 | 状态 |
|---|---|
| `.gui` 格式/兼容（v1/v2/v3/v4） | 完成 |
| 运行时按资产重建 Desktop | 完成 |
| 根 Panel 透明/输入穿透 | 完成 |
| 最小控件树面板 | 完成 |
| GUIDesktop 功能节点/Transform 锁定 | 完成 |
| 组件白名单/脚本通用 | 完成 |
| UI 层编辑器 RT 隔离 | 完成 |
| **共享编辑会话/撤销重做** | **完成** |
| **视口内点击选中控件** | **完成** |
| **视口内拖拽/缩放/框选/多选** | **完成** |
| **多选整体缩放 + 对齐/等间距** | **完成** |
| **网格/对齐吸附 + 参考线** | **完成** |
| **编辑期活预览（编辑即所见）** | **完成** |
| **类型专属属性 schema（14 控件 + TabPage）** | **完成** |
| **设计分辨率适配（None/Fit/Stretch）** | **完成** |
| **窗口 resize 自动重新适配** | **完成** |
| **锚点（anchor）** | **完成** |
| **TabControl / TabPage 资产化（页内控件 + 页面区域命中）** | **完成** |
| **RichTextBox 资产化（BBCode + 专属属性）** | **完成** |
| **主题（内置四套）资产级选择** | **完成** |
| **字体资产下拉（资产级 + 控件级覆盖）** | **完成** |
| **控件事件绑定（5 类事件 → [EventCallback]）** | **完成** |
| **无头 `--build` 构建入口（+ Player 冒烟闭环）** | **完成** |
| **Stretch 唯一模式（旧档迁移）** | **完成** |
| **根面板固定语义（铺满/穿透/透明/无边框/不可编辑）** | **完成** |
| **编辑器视口表面/指针映射一致（加载/F6/编辑）** | **完成** |
| **未编辑 GUIDesktop 时隐藏界面（默认开，可关）** | **完成** |
| **主题 XML 资产（.uith 下拉/导出/运行时解析）** | **完成** |
| **富文本工具栏（选区包裹/颜色/字号/对齐/清除）** | **完成** |
| **页条拖拽排序（视口 + 撤销）** | **完成** |
| **DPI 缩放（ImGui 字号 + 多显示器轮询）** | **完成（最小闭环）** |
| **Player 脚本化输入（--input-script 点击端到端）** | **完成** |
| **选中 GUIDesktop 自动关闭网格（默认开）** | **完成** |
| **GUI 编辑模式显式进入（检查器「编辑」按钮 + 退出按钮）** | **完成（第十四轮）** |
| **F6 预览与磁盘一致（保存后失效缓存）** | **完成（第八轮修复）** |
| **检查器专属面板（界面资产 + 控件属性/事件）** | **完成（第九轮）** |
| **控件列表 Toolbox（拖到视口添加）** | **完成（第九轮）** |
| **控件树右键菜单操作** | **完成（第九轮）** |
| **保存工程（场景 + 界面 + imgui 布局）** | **完成（第十二轮）** |
| **颜色取色器 / 事件下拉** | **完成（第十二轮）** |
| **自动尺寸控件（Label/CheckBox）** | **完成（第十三轮）** |
| **视口右键菜单（复制/剪切/粘贴/删除/顺序）** | **完成（第十三轮）** |
| **BOM 容错 / 热重载缓存失效** | **完成** |
| **自定义组合控件（`.comc` 独立资产 + Composite 实例 + 深拷贝/缩放/环检测）** | **完成（第二十轮改版，v5）** |
| **Toolbox 创建组合控件 + 名称模态 + 独立编辑器（自带 Desktop/RT、根改色/拖尺寸、自由加控件）** | **完成（第二十轮）** |
| **`.comc` 保存回 Content / 检查器组合控件下拉 / 裁剪 + Player 事件回调** | **完成（第二十轮，临时工程验证）** |
| 复制/粘贴/置顶置底/搜索 | 完成 |
| 关闭未保存提示 | 完成（窗口 X） |
| 每实例覆盖 / 模板参数 / 独立模板预览窗口 | 未做（下一轮可选） |
