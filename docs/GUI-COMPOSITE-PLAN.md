# StoneEngine 自定义组合控件（`.comc`）方案（第二十轮，2026-10-24）

> **状态：已实施并验收。**  
> 组合控件不再是「标记过的 `.gui` 模板」，而是 **Content 内的独立 `.comc` 资产**：  
> 一组已知控件的组合形式控件，可在独立的组合控件编辑器里像 WinForms UserControl 一样设计。
>
> 基线：ConsoleVerify **1180 PASS / 0 FAIL**（`GUICOMPOSITE` 14 项）；editor  
> `--selfcheck --smoke=90` **exit 0**（含独立组合控件编辑器 PASS）；引擎/编辑器 Debug+Release **0 错误**；  
> 临时工程 `--build` + Player `--validate` / `--smoke=450 --input-script` PASS。
>
> 相关：`docs/GUI-HANDOFF.md` §2.29、`交接文档.md` §0.4.6。

---

## 1. 用户需求（最终定稿）

1. 组合控件是**已知控件的组合**，不是把某个 `.gui` 资产直接当组合模板使用。
2. 控件列表（Toolbox）里有单独的 **「创建组合控件」按钮**；点击弹模态输入组合控件名称。
3. 创建后自动打开**独立的组合控件编辑面板**：
   - 仍以 `Panel` 为根面板；
   - 根面板背景色用户可改，默认与主题一致；
   - 编辑视口里像 WinForms 一样自由拖动/缩放；
   - 可自由添加已知控件（普通控件/其它组合控件）；
   - 保存为 **Content 内的 `.COMC` 文件**。
4. 创建后组合控件出现在控件列表里，可拖入场景/其它组合控件。
5. `Content/EngineContent/{Saves,Presets,AnimationStateMachines,Animations,Setmxs,Atlas}` 是引擎默认  
   存放目录；编辑器**不要求这些目录存在，也不把资产引用固定到这些路径**；引擎扫描整个 Content。

---

## 2. 资产与数据模型

### 2.1 `GuiAssetKind`

`src/Engine/StoneEngine.GUI/GuiTreeAsset.cs`：

```csharp
public enum GuiAssetKind { Screen, CompositeControl }
```

- `.gui` / legacy `.gui.json` / `.gui.json` → `Screen`（原有界面资产，根强制透明/输入穿透）。
- `.comc` → `CompositeControl`（组合控件，根保留外观）。
- `GuiTreeSerializer.CompositeFileExtension = ".comc"`；  
  `ToJson(asset, kind = Screen)` / `FromJson(json, warnings, kind = Screen)`；  
  `LoadFromFile` / `SaveToFile` 按扩展名 `InferKind()`（大小写不敏感）。
- schema 仍 **v5**（v1–v4 可读）。`.comc` 不再写 `"composite"` 字段；  
  旧 `GuiTreeAsset.IsComposite` 已删除，旧 `.gui` 中的 `composite` 被 JSON 忽略，不再影响 Toolbox。

### 2.2 `.comc` 根语义

- 根必须是 `Panel`（`NormalizeRoot` 强制/校正）。
- 根位置固定 `(0,0)`，宽高 = `DesignWidth/DesignHeight`。
- **保留** `BackgroundColor`、`InputTransparent`、`FontSize`、`Font`；不强制透明/输入穿透/`AutoScroll=false`。
- 背景空 = 主题默认（Panel 默认 `Theme.SurfaceElevated`）；实例内容根保留该外观。
- `.comc` 资产级 `theme/font` 在实例内不生效（实例继承宿主主题/字体）；独立编辑器隐藏这两个字段。
- 根节点名统一 `Root`（`.comc` 创建时）。

### 2.3 实例节点

```json
{
  "type": "Composite",
  "name": "CardA",
  "x": 300, "y": 300, "width": 400, "height": 200,
  "properties": { "template": "ui/Card" }
}
```

- `properties.template` = Content 资产名，canonical 去 `.comc`；  
  `GuiComposite.NormalizeTemplateName` 同时兼容旧 `.gui` / `.gui.json` 引用（迁移）。
- 实例 `children` 被忽略；组合内部控件只在 `.comc` 编辑器里编辑。
- 实例容器默认透明 + 输入穿透（`GuiCompositeInstance`），内容根保留自己的背景/输入穿透。
- `GuiPropertySchema.For("Composite")` 的 `template` Kind = `GuiPropertyKind.Template`。
- `GuiControlFactory.SupportedTypes` 含 `Composite`（18 类）；`AddableTypes` 17 类，不允许裸添加。

---

## 3. 创建流程

### 3.1 入口

- **Toolbox 顶部**：`创建组合控件…`（`GuiToolboxPanel`）→ `EditorApp.RequestCreateCompositeControl()`。
- **项目菜单**：`项目 → 新建 → 组合控件…`（与脚本/动画状态机/动画/图集/GUI 控件树/粒子发射器并列）。
- Content 面板双击/右键 `.comc` 也可打开（`ContentPanel` → `EditorUi.OpenCompositeControlEditorFromUri`）。

### 3.2 名称模态

`EditorUi.DrawCreateCompositeControlModal`：

- 输入名称；去掉多余 `.comc` 后缀；拒绝空/非法文件名字符/已存在同名。
- 保存到 `Content/Composites/<名称>.comc`（用户要求 Content 内；具体子目录可改）。
- `GuiTreeSerializer.SaveToFile` 按 `.comc` 写入 CompositeControl kind。
- 成功后 `RefreshCatalog()` → `OpenCompositeControlEditor(name)`，自动打开独立面板。

---

## 4. 独立组合控件编辑器

### 4.1 窗口/布局（共享树/检查器）

`src/Editor/StoneEngine.Editor/UI/CompositeControlEditorPanel.cs`：

- 每 `.comc` 一个**预览面板**；`EditorUi` 维护面板池，按会话复用；关闭时 `Dispose`。
- 预览面板只包含：工具栏 + 可滚动画布；**不再内嵌控件树/检查器**。
- 控件树：**唯一共享面板** `EditorUi._guiTree`（一个 `GuiEditorPanel`，窗口 ID 固定  
  `###shared_gui_tree`）；`.gui` 与 `.comc` 通过 `SwitchSession(session, preview, compositeMode)`  
  切换会话，不另开窗口。标题只随当前会话显示 `控件树 - …`，关闭后对象仍保留，检查器仍可解析。  
  场景 GUI 成功聚焦视口/层级时自动切回当前 `.gui`；点组合预览/树时切到 `.comc`。
- 检查器：复用全局 `InspectorPanel`；`EditorApp.ActiveCompositeSession` 让 `InspectorPanel`  
  在组合控件打开时绘制 `GuiEditorPanel.DrawInspector()`（根面板背景/输入穿透/字号、  
  资产吸附/设计尺寸、控件属性/事件）。
- **焦点让位/粘性上下文**：`EditorUi` 每帧先清  
  `GameViewportFocused/HierarchyFocused/ScenePanelFocused/CompositePreviewFocused/CompositeTreeFocused`；  
  视口/层级/场景、组合控件预览/树按各自 `IsWindowFocused`（或本帧左键点击）置位。  
  `CompositeInspectorActive` 只在**明确点中组合控件预览/树**或打开 `.comc` 时置 true，  
  点游戏视口/层级/场景时当帧置 false，**点检查器自身不改变上下文**。  
  `ShowCompositeInspector = ActiveCompositeSession && CompositeInspectorActive && !GameInspectorFocus`。  
  这样点节点/游戏视口时检查器当帧回节点；在场景 GUI 资产检查器里点「保存」也不会因焦点落到  
  检查器而误切到组合控件；点回组合预览/树再恢复组合属性。
- 工具栏：保存、撤销/重做、重新打开控件树、设计尺寸/画布缩放、未保存标记。

### 4.2 预览变换/滚动

- 画布 = 设计尺寸 **1:1**；仅当设计尺寸超过 `2048` 时等比缩小（`_canvasScale`）。
- `GuiDesignTransform(scale, scale, 0, 0)`：**根面板固定左上角**，不居中。
- `GuiTreeBuilder.BuildComposite` 内容根 `Location = (0,0)`；`GuiLivePreview.Apply` 也保持 (0,0)。
- 画布大于面板可视区时，外层 Child 使用 `HorizontalScrollbar + AlwaysVerticalScrollbar`，  
  根/子控件通过滚动条查看；`SetNextWindowContentSize` 显式撑开滚动范围。
- 根面板拖右/下/右下边角只改 `root.Width/Height` + `asset.DesignWidth/DesignHeight`；  
  拖拽中先保持旧 RT，松手后再重建画布/变换，避免每帧重建纹理。
- 画布重建：设计尺寸变化时重建 RenderTarget（旧纹理注销/释放），并重建预览控件。

### 4.3 交互/叠加层

- 鼠标在设计图内：
  - 命中已选控件手柄 → 八向缩放（根只允许右/下/右下）；
  - 命中控件 → 选中；子控件可整体拖动；根面板不允许整体拖动；
  - 空白 → 清空选择。
- 拖动/缩放经过 `GuiTreeLayout.ApplyMove/ApplyResize`，并调用  
  `GuiTreeLayout.SnapRect/SnapResize`（读取 `Flags.GuiSnapEnabled/GuiSnapStep`）：  
  **网格吸附 + 同级/父容器对齐吸附**与场景 GUI 编辑一致；父子边界钳制；  
  松手时一条 `GuiLayoutCommand`（子控件）或 `GuiCompositeDesignSizeCommand`（根设计尺寸）入栈。
- 叠加层**不再常驻绘制所有边框**：只在  
  ① 选中；② 悬停；③ 控件矩形超出父容器裁剪区（橙色提示）时画边框/手柄。
- Toolbox 拖入/双击：
  - 普通控件 → `AddControlAt` / `TryAddControlAtCenter`；
  - `.comc` → `AddCompositeAt` / `TryAddCompositeAtCenter`（可嵌套）。
- 场景视口/共享控件树与组合预览的 Toolbox 落点按悬停目标路由；画布未接住时由 `EditorUi` 统一清空拖拽载荷。

### 4.4 复用 `GuiEditorPanel`

`GuiEditorPanel` 增加：

```csharp
public GuiEditorPanel(EditorApp app, GuiEditSession session,
    GuiLivePreview? previewOverride = null, bool compositeMode = false);
public void SwitchSession(GuiEditSession session, GuiLivePreview? previewOverride,
    bool compositeMode); // 唯一窗口在 .gui/.comc 间切换
public void DrawTreePane(float height = 0f);
public void DrawInspector(); // 原有
```

- 窗口 ID 固定 `###shared_gui_tree`；标题随会话变化，但不会新建第二个控件树窗口。
- `LiveGuiControl` 用 `previewOverride ?? app.GuiPreview`，独立预览的属性读取正确。
- `compositeMode` 时：
  - 根面板基础属性显示 `输入穿透 / 背景色 / 字号`；
  - 资产区隐藏主题/字体（实例继承宿主），保留设计尺寸/吸附/保存/撤销；
  - 场景 GUI 的 `.gui` 行为不变。
- 树标签 `[组合控件 ui/X]`；右键「编辑组合控件…」；`Composite` 实例不显示事件栏。

---

## 5. 运行时/构建

### 5.1 解析与深拷贝

`GuiComposite.cs`：

- `GuiComposite.NodeType = "Composite"`、`TemplateProperty = "template"`、`MaxDepth = 16`。
- `NormalizeTemplateName`：去 `.comc`；兼容旧 `.gui` / `.gui.json`；去尾部 `/`。
- `NameCandidates`：canonical、canonical + `.comc`。
- `GuiTemplateResolver`：文本提供者 → `GuiTreeSerializer.FromJson(..., GuiAssetKind.CompositeControl)`；  
  同一次构建内缓存；缺失/解析失败写 warning 并返回 null。

`GuiTreeBuilder`：

- 每实例 `Root.Clone()`（深拷贝，不共享 `GuiNodeData`）；
- `BakeCompositeClone`：坐标/尺寸/显式字号按实例/模板比例烘焙；  
  保留根 `BackgroundColor`/`InputTransparent`/`AutoScroll`；  
  `实例名/` 名字前缀；根 `isRoot:false` 构建；
- 环检测 canonical 名栈 + 深度 16；缺失/环/超深只警告 + 空容器，不拖垮整棵树；
- `GuiCompositeInstance : CompositeControl` 持续追踪克隆子控件 authored Enabled/Visible，  
  实例禁用/隐藏时级联，恢复时还原。

### 5.2 resize / 活预览

- `UIDesktop.RefitToTargetSize` 对含 Composite 的界面走 `ApplyTree(layoutOnly:true)`：  
  只重放 Location/Size/字号/锚点，不覆盖可见/启用/文本/属性。
- `GuiLivePreview.Apply` 只遍历会话树，克隆节点不参与属性重放；  
  `NeedsCompositeRebuild` 检测实例尺寸/模板名变化后重建。

### 5.3 缓存/保存/裁剪

- 编辑器 `GuiLivePreview.TemplateTextProvider = EditorApp.ResolveCompositeControlText`，  
  读 `.comc` 文件文本（打开会话优先内存资产）。
- `GuiEditSession.Saved` → `EditorApp` 置 `_compositeCatalogDirty` / `_guiPreviewDirty`；  
  下一 Tick 刷新 `CompositeControls` + 场景预览。
- 独立编辑器保存后 `RefreshCatalog()`，新 `.comc` 立即进 Toolbox。
- `AssetCatalog`：`AssetKind.CompositeControl`、`.comc` 分类/递归扫描、manifest type `"string"`；  
  `AssetEditorRegistry`：`.comc` 可打开编辑器；`ContentPanel` 双击/右键。
- `AssetDependencyGraph`：`.gui`/`.comc` 文本递归扫描；`TextReferencesAsset` 同时认 `.gui`/`.comc` 后缀。
- `EditorProject.EnsureEngineContentFolders()`：新工程/旧布局迁移创建  
  `Content/EngineContent/{Saves,Presets,AnimationStateMachines,Animations,Setmxs,Atlas}`。  
  **只创建默认目录**；扫描仍递归整个 Content，不检查存在/不固定引用。

---

## 6. 测试与验收

### 6.1 ConsoleVerify（`GUICOMPOSITE` 14 项）

- `SupportedTypes` 含 Composite、`AddableTypes` 不含、factory 返回 `GuiCompositeInstance`；
- `.comc` v5 往返：根背景色/输入穿透保留，不写 `composite`，Clone 深拷贝；
- 实例 `type/template` 往返，`.comc` 后缀归一；
- 解析器：`.comc` 候选命中、同构建缓存、根外观保留、缺失警告；
- 构建：实例深拷贝 + 坐标/尺寸烘焙 + 名字前缀 + map 完整；
- 两实例独立、环检测、深度上限、缺失模板空容器；
- `ApplyTree(layoutOnly)` 不覆盖实例 Enabled/Visible；
- 编辑会话 AddComposite/SetCompositeTemplate/FitCompositeToControl/撤销重做；
- 裁剪：`.gui` 文本递归带出 `.comc` + 嵌套贴图；
- EngineContent 默认目录创建 + Content 任意子目录递归扫描。

结果：**1180 PASS / 0 FAIL**。

### 6.2 编辑器 selfcheck

`StoneEngine.Editor.exe --selfcheck --smoke=90`：

- 第 74 帧创建 `Content/Composites/selfcheck_composite.comc`（根背景 `#445566FF` +  
  Label/Button/TabControl，设计尺寸 1200×800 用于滚动条断言）；
- 打开独立预览面板 + 共享控件树面板，`SelfCheckRenderNow()` 同步渲染 Desktop/RT 一帧；
- 校验：根面板固定在 (0,0)、根背景保留、8px 网格吸附（根右拖 13px 后宽度为 8 的倍数再撤销）、  
  唯一共享控件树会话、关闭控件树后检查器仍可通过面板对象切回组合控件、  
  `ShowCompositeInspector` 在层级/视口焦点时立即为 false、场景 GUI 上下文（检查器自身焦点、  
  无游戏焦点）下保持 false（防止点「保存」误切组合控件）、画布超出可视区有滚动范围、  
  加 Button、保存 `.comc` 后文件含新控件；
- 真帧绘制若干帧后自动关闭；
- 日志：`组合控件编辑器 PASS（独立 Desktop/RT 预览 + 根左上角 + 网格吸附 + 共享树/检查器 + 加控件 + 保存 .comc）` +  
  `组合控件编辑器冒烟 PASS`。

### 6.3 无头构建 + Player（`.comc`）

临时工程：

- `Data/Content/ui/Main.gui` 含 `Composite` 实例 `template: "ui/Card"`；
- `Data/Content/ui/Card.comc` 根背景 `#445566FF` + Button（`click: OnCardClick`）；
- `assets.json` 注册 `ui/Card` type `string`。

结果：

```text
[构建] BUILD_PASS ... assets=2 ...
HEADLESS_BUILD_PASS
PLAYER_VALIDATE_PASS errors=0 warnings=0
[COMPOSITE_TEST] OnCardClick fired
PLAYER_SMOKE_PASS frames=450
```

产物含 `Content/ui/Main.gui` + `Content/ui/Card.comc`。

### 6.4 命令

```powershell
$env:STONE_ENGINE_ROOT = 'D:\StoneEngine'
dotnet build 'src\Engine\StoneEngine.sln' -c Debug --no-restore -m:1 -nodeReuse:false
dotnet build 'src\Editor\StoneEngine.Editor\StoneEngine.Editor.csproj' -c Debug --no-restore -m:1 -nodeReuse:false
& 'tools\StoneEngine.ConsoleVerify\bin\Debug\net8.0-windows\StoneEngine.ConsoleVerify.exe'   # 1180/0
& 'src\Editor\StoneEngine.Editor\bin\Debug\net8.0-windows\StoneEngine.Editor.exe' --selfcheck --smoke=90
dotnet build 'src\Engine\StoneEngine.sln' -c Release --no-restore -m:1 -nodeReuse:false
dotnet build 'src\Editor\StoneEngine.Editor\StoneEngine.Editor.csproj' -c Release --no-restore -m:1 -nodeReuse:false
```

---

## 7. 文件地图


| 文件                                                                        | 职责                                                                              |
| ------------------------------------------------------------------------- | ------------------------------------------------------------------------------- |
| `src/Engine/StoneEngine.GUI/GuiTreeAsset.cs`                              | `GuiAssetKind`、`.gui/.comc` v5、kind 推断、根归一、`BuildComposite`、`GuiControlFactory` |
| `src/Engine/StoneEngine.GUI/GuiComposite.cs`                              | `Composite`/`template`/`MaxDepth`、canonical、`GuiTemplateResolver`（`.comc`）      |
| `src/Engine/StoneEngine.GUI/GuiCompositeInstance.cs`                      | 组合实例容器、内容根、authored Enabled/Visible 级联                                          |
| `src/Engine/StoneEngine.GUI/GuiPropertySchema.cs`                         | Composite `template` 属性（`GuiPropertyKind.Template`）                             |
| `src/Engine/StoneEngine.GUI/Desktop.cs`                                   | `AttachTextRenderer`（独立预览注入）                                                    |
| `src/Editor/StoneEngine.Editor/Gui/CompositeControlInfo.cs`               | `.comc` 目录条目                                                                    |
| `src/Editor/StoneEngine.Editor/Gui/GuiLivePreview.cs`                     | Screen/CompositeControl 两 kind、组合控件根 (0,0) 保持、模板解析                              |
| `src/Editor/StoneEngine.Editor/Gui/GuiEditSession.cs`                     | AddComposite/SetCompositeTemplate/FitCompositeToControl                         |
| `src/Editor/StoneEngine.Editor/Gui/GuiCommands.cs`                        | `GuiCompositeDesignSizeCommand`（根设计尺寸撤销）                                        |
| `src/Editor/StoneEngine.Editor/UI/CompositeControlEditorPanel.cs`         | 独立预览：Desktop/RT、1:1 可滚动画布、根左上角、拖拽/缩放/吸附/落点/保存                                   |
| `src/Editor/StoneEngine.Editor/UI/GuiEditorPanel.cs`                      | `SwitchSession`（.gui/.comc 共用唯一窗口）、`compositeMode`、根外观、组合控件附加区                  |
| `src/Editor/StoneEngine.Editor/UI/InspectorPanel.cs`                      | `ActiveCompositeSession` 路由到共享 `DrawInspector()`                                |
| `src/Editor/StoneEngine.Editor/UI/GuiToolboxPanel.cs`                     | 「创建组合控件…」+ `.comc` 列表 + 拖拽/双击                                                   |
| `src/Editor/StoneEngine.Editor/UI/EditorUi.cs`                            | 预览面板池 + **唯一共享控件树**（`.gui/.comc` 切会话）、创建模态、`.comc` 路由                           |
| `src/Editor/StoneEngine.Editor/EditorApp.cs`                              | `CompositeControls` 目录、`OpenCompositeControlEditor`、`AddGuiCompositeAt`、缓存失效    |
| `src/Editor/StoneEngine.Editor/Data/AssetCatalog.cs` / `AssetImporter.cs` | `.comc` 分类/递归扫描/清单                                                              |
| `src/Editor/StoneEngine.Editor/Data/EditorProject.cs`                     | EngineContent 默认目录                                                              |
| `src/Editor/StoneEngine.Editor/Play/AssetDependencyGraph.cs`              | `.comc` 文本扫描/裁剪                                                                 |
| `src/Editor/StoneEngine.Editor/UI/ContentPanel.cs`                        | `.comc` 双击/右键打开                                                                 |
| `tools/StoneEngine.ConsoleVerify/Program.cs`                              | `GUICOMPOSITE` 14 项 + EngineContent 扫描                                          |



---

## 8. 限制/后续

> **后续方案见 `docs/GUI-COMPOSITE-PHASE2-PLAN.md`（S1–S6 分阶段 + 明确不做项）。**
> 已完成：**S1 实例缩放策略**（`properties.scalePolicy` = Stretch/Fit/None，像素属性与继承字号随比例缩放）、
> **S2 实例覆盖**（`overrides[]` 数据/运行时 + 检查器「实例覆盖」编辑器）、**S3 引用修复**（扫描 + 一键重链）——
> schema 升 **v6**，ConsoleVerify **1192/0**，selfcheck 含真实桌面 Fit/字号/覆盖/引用修复断言。

- ~~无 per-instance 覆盖~~（**S2 已完成**）：可在检查器「实例覆盖」里删组合内控件/改子属性/换事件/解绑；
  未覆盖项仍跟随模板（事件也默认共享）。
- 实例尺寸按 `properties.scalePolicy` 缩放：`Stretch`（默认，两轴）/ `Fit`（等比居中）/ `None`（1:1 贴左上）；
  像素属性（padding/border/基准字号）随等比比例缩放；**未显式设 `fontSize` 的文本在挂载时按实例比例重放**
  （S1 已修；显式字号仍在烘焙期乘一次，不会二次缩放）。
- ~~独立预览画布 1:1、没有缩放/平移工具条~~（**S4 已完成**）：`-`/`+`/`100%`/`适应` + `Ctrl+滚轮` 缩放
  + 中键平移；100% 且无平移时仍走「RT=设计尺寸 + 滚动条」旧路径。根面板固定左上角的限制用
  「设计尺寸预设 + 按内容适配」补上（不再只能拖右/下/右下）。
- ~~`.comc` 资产级 theme/font 在实例内不生效~~（**S5 已完成**）：实例可选 `properties.appearance=Own`
  自持资产主题/字体（默认 `Inherit` 跟随宿主）；`.comc` 编辑器不再隐藏这两个字段。
- ~~模板改名/删除不会自动重写实例引用~~（**S3 已完成**）：「项目 → 修复组合控件引用」扫描
  模板缺失/未设置/覆盖目标失效，缺失模板可一键重链（不做文件改名钩子）。
- 组合控件内控件名 = `实例名/模板内名`；`FindControl` 仍按全局名查找。
- 后续可选：~~per-instance 覆盖~~（S2 完成）、~~缩放策略~~（S1 完成）、~~独立预览缩放/平移~~（S4 完成）、
  ~~组合控件缩略图~~（S6 完成）；参数/槽位（S7）**不做**（与覆盖语义重叠）。
