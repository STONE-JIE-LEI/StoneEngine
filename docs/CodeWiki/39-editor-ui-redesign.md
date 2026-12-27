# 39 · 编辑器 UI 重构：Unity / Godot 风格统一工作台

> 日期：2026-12-27（Asia/Shanghai）
> 分支：`feat/editor-property-fields`
> 实现提交：`bb473f5 refactor(editor): redesign editor chrome with unified dark theme and concise labels`
> 前置：`38-editor-property-editors-handoff.md`（属性字段组件化完成后，本轮重构外壳与全部面板的视觉/排版/文案）

## 39.1 目标与设计原则

参考 Unity 6 / Godot 4 的编辑器工作台，把此前「默认 ImGui 蓝灰 + 绿色勾选 + 大段说明文字」的样式，
统一为**中性深色工作台 + 单一强调色 + 紧凑信息层级**。本轮不改变停靠布局数据、不删除编辑能力，
只重构视觉外壳、面板顶栏/工具行、控件密度与可见文案。

三条原则：

1. **统一设计系统**：颜色、圆角、间距、标签栏高亮、按钮/输入框/复选框/表格行全部由 `EditorUiTheme` 统一定义；
   面板不再各自硬编码主色。
2. **标签只写名字**：属性标签、按钮、状态只保留短文本；单位、类型、只读原因、操作说明不写进可见标签，
   统一放进 `HoverTip`（属性行 `(?)`）或 `TopTip`（控件悬停提示）。
3. **层级靠字号/字重/色阶，不靠解释段落**：面板标题、分区、空态、状态徽标各司其职；空态只给一句短状态。

## 39.2 共享设计系统

### 39.2.1 `UI/EditorUiTheme.cs`（新）

每帧 `EditorUi.Draw()` 开头调用 `EditorUiTheme.Apply()`，按 `ImGui.GetFontSize() / 18f` 还原 1× 度量，
所以 `--ui-scale=0.8/1.25` 切换后仍是同一套比例。

- **色板**（唯一来源；`EditorUiKit`、`PropertyRowChrome`、`HomePanel` 等直接引用）：
  - 背景：`#1B1E23` WindowBg、`#171A1E` ChildBg、`#22262D` Surface、`#292E37` SurfaceRaised；
  - 描边：`#363D49` Border / `#292E38` BorderSoft；
  - 文本：`#DBE3EB` Text、`#8F99A8` TextMuted、`#6E7887` TextDim；
  - 强调：`#4C8FFF` Accent（勾选、滑块、活动标签下划线、主按钮、品牌竖条）；
  - 状态：`#59C27D` Success、`#E0B25C` Warning、`#E06B75` Danger、`#6BA1F2` Info。
- **度量**：`FrameRounding 4`、`TabRounding 4`、`PopupRounding 5`、`WindowRounding 0`（停靠面板贴边）、
  `FramePadding (8, 3.5)`、`ItemSpacing (8, 5)`、`WindowPadding (10, 8)`、`ScrollbarSize 10`；
  `DockingSeparatorSize 2`、`TabBarBorderSize 1`、`TabBarOverlineSize 2`。
- **标签栏**：扁平 `Tab/TabSelected/TabHovered`，活动标签底部 2px 蓝色 `TabSelectedOverline`；
  不再使用默认蓝渐变标题条。
- **控件配色**：勾选从旧亮绿改为 Accent 蓝（与 Unity/Godot 一致）；输入框深色底 + 1px 边框；
  按钮中性灰、Primary 蓝；表格暗色斑马行 + 细分隔线；Modal 遮罩加深到 58%。

### 39.2.2 `UI/EditorUiKit.cs`（增强）

- 新增 `TopTip(text)`：当前 item 的悬停提示统一入口，全部新提示都走它；
- 新增 `HoverTip(text)`：控件旁 `(?)` 图标 + 提示（与属性行 `HoverTip` 同一套模式）；
- 新增 `SearchBox(id, ref query, hint, width)`：层级、控制台等统一搜索框；
- 新增 `ToolbarButton(label, selected, tooltip)`；
- `PrimaryButton` / `DangerButton` / `ButtonGroup` / `StatusLine` / `SectionHeader` 全部改用主题 token；
- `SectionHeader(label, count)` 的计数从 `标题（N）` 改成 `标题  N`，避免括号说明样式；
- 注释明确字体图集约束（中文 + ASCII，不用 emoji / 几何符号作 UI 图标）。

### 39.2.3 `UI/PropertyEditors/ScenePropertyLabel.cs`（新）

在共享属性描述符构建阶段把属性显示名清洗成「短标签」：

- `Clean(label)`：去掉全角括号说明（`质量（千克）` → `质量`、`发射率（个/秒）` → `发射率`；
  `粒子图集（.sepa，用粒子面板导入）` → `粒子图集`）；`——` 之后的说明也剥离；
- `Tooltip(label, existingHoverTip)`：把被剥离的括号内容/`——` 内容合并进 `HoverTip`（与原有 HoverTip 去重）；
- 接入点：`ScenePropertyBinding.BuildDescriptor`（根属性）、`SceneCompositeOps.BuildMembers`（嵌套属性）、
  `SceneChildBinding`（嵌套 HoverTip）；
- 锁定属性不再显示 `（锁定）`，改成轻量后缀 `  锁定`，悬停原因仍可读；
- `InspectorPanel` 顶部改成：全宽名称输入（占位符「名称」）、启用/只读同一行、时间缩放标签置顶并排
  模式+数值两个控件（不再在右侧出现一列说明标签）。

## 39.3 外壳与主工作台

### 菜单栏

- `STONE ENGINE` 品牌区：3px 强调色竖条 + 字标；后接 `|` 与「文件 / 编辑 / 资产 / 视图 / 项目 / 运行 / 帮助」；
- 菜单栏底色 `Surface`，与工作区之间只留极细边界；保留原有全部菜单项和快捷键；
- 清理菜单/对话框说明：`图集（分割纹理）…` → `分割图集…`、`控件列表（Toolbox）` → `控件列表`、
  `关卡（只留网格）` → `关卡`、`光照（光照范围 + 阴影）` → `光照`、`MSDF 文本（实验）` → `MSDF 文本` 等。

### 底部状态栏

旧版：

```text
编辑 | 工程：2d-TestProject | 场景：RenderLab | 撤销/重做：可用/— | 输入：UI
```

新版：左侧状态色点 + `编辑`，后接 `工程 / 场景` 面包屑；右侧 `撤销 重做` 与输入路由，全部右对齐。
说明统一走悬停：`当前工程`、`当前场景`、`有未保存改动`、`撤销 Ctrl+Z`、`重做 Ctrl+Y`、`输入路由`；
不再出现「工程：」「场景：」「撤销/重做：」「输入：」等标签前缀。状态色：编辑=蓝、运行中=绿、预览=信息蓝、
构建中=警告黄。

### 默认停靠布局

- 保持既有 `DockBuilder` 结构：左侧层级全高 18%、右侧检查器全高 26%、中间视口、底部 tabs 34%；
- 保留用户 `imgui.ini` 布局；本轮不动停靠比例与默认节点拓扑（避免破坏用户已保存布局）。

### 检查器组件默认展开

- 组件头 `ImGuiTreeNodeFlags.DefaultOpen`（Unity/Godot 默认展开组件的习惯），选中节点后属性立即可见；
- 组件仍可手动折叠；属性分组（阴影参数、材质等）保持原默认折叠语义。

![主工作台](assets/editor-ui-redesign/main-workspace.png)

## 39.4 面板改造清单

| 面板/区域 | 本轮变化 |
|---|---|
| 层级 `HierarchyPanel` | 顶部新增搜索框 + `+` 新建按钮（替代树内大按钮）；节点搜索按名称过滤并保留命中后代路径，无结果给 `无匹配节点`；场景区从「场景（当前子场景 · 已禁用装配，共 N 个）」压成 `场景  N` + 可选 `已禁用`/`N 未保存` 状态徽标，悬停看解释；移除「节点 · RenderLab」行；场景警告改成 `警告 N` + 多行 TopTip；右键菜单去掉括注：`移除引用`、`还原全部覆盖`、`拆离实例`、`前移一层`、`后移一层`，说明移悬停。 |
| 检查器 `InspectorPanel` | 空态 `未选择节点`；组件默认展开；头部重排（名称/启用/只读/时间缩放）；`+ 添加组件` 与弹层空态去括号；脚本文段/材质参数状态改短句；自定义 Track 字段标签 `时间（秒）`→`时间`、`值（float）`→`值`；`关键帧（N）`→`关键帧  N`。 |
| 控制台 `ConsolePanel` | 工具行整理：`清除 / 复制全部 / 复制选中 / 自动滚动 / 调试 / 信息 / 警告 / 错误` + 搜索框；`复制选中（未选中）` 改成禁用态 `复制选中`；搜索按消息内容不区分大小写过滤；等级过滤与自动滚动保持。 |
| 内容 `ContentPanel` | 工具按钮缩为 `导入 / 刷新 / 打开目录 / 删除 / 折叠` + 悬停补全旧全称；路径从完整绝对路径改为当前相对目录（`Content` 或子目录），完整路径放 TopTip；空态去括号。 |
| 项目浏览 `ProjectExplorerPanel` | 工具行 `打开目录 / 显示隐藏 / 折叠`；隐藏目录说明走 TopTip；路径显示相对工程根，TopTip 给完整根路径；删除菜单去括注。 |
| 场景 `ScenePanel` | 工程场景计数 `工程场景  N`；关卡槽目录/预览状态压成数据式短行（`名称  N/M`），说明走 TopTip；工具栏按钮后的长统计行改为右侧 `已装配/总数`；清屏色继承显示只留色值 + TopTip；底部未保存/缺失/警告改成紧凑徽标 + 多行 TopTip。 |
| 首页 `HomePanel` | 去掉「2D 游戏引擎编辑器」副标题与「新建项目：三步设置…」「根目录：…」「打开项目：…」「快捷键…」说明段；只保留品牌头、`工程` 操作面板（新建/打开 + 快捷键 TopTip）与最近项目；空态 `暂无最近项目`；最近项目行日期只显示数据 + `上次打开` TopTip，缺失路径不再加「文件不存在：」前缀；调色板切到主题 token。 |
| 图层面板 `LayerManagerPanel` | 去掉「（内置层误改后可逐层还原…）」「（暂无自定义图层——…）」等整句说明；`类型过滤 —— X`/`视差 —— X` 改 `类型过滤  X`/`视差  X`；类型过滤弹窗的三行解释移除；`清空（不过滤）`→`清空`、`恢复该内置层的出厂设置（…）`→`恢复默认`、`（已隐藏）`→`已隐藏`。 |
| 引擎设置 / 项目设置 / 后期 / 模块 / GUI | 空态与标题去括号/破折号说明；`启用模板位（Stencil）`→`模板位`；`应用图标（.ico）`→`应用图标`；`裁剪未引用资源（实验性）`→`裁剪未引用资源`；`自包含发布（win-x64）`→`自包含发布`；`该控件不绘制此属性（只读）`→`只读`；`（无根控件）`→`无根控件`；`设计尺寸（编辑画布，只读）`→`设计尺寸`；字体选项 `（内置字体）`→`内置字体`、`（继承资产默认）`→`继承资产默认`。 |
| 属性/内容编辑面板 | 粒子 `实况节点不存在/发射器 N 存活 M/预览/加色混合/生命周期曲线/粒子图集/启用源区域` 等去括号说明；轨道 `无关键帧/已占用/时间/值`；动画 `重新加载/无可用帧/运行时注入/未选中帧`；Graph `选择条件类型/一次性事件/变量 N/无默认值/无需值/共 N 条过渡/过渡/无可配置参数/无条件/作用对象/事件名/仅支持相等比较/当前 X/新建 X`；Canvas `退出内容编辑/空图层/无撤销记录/未选择图元/途经点 N/控制点 N/无样式项/无纹理/四边宽度`；AI 工作台 `暂无状态机/暂无导航网格/A*: 未计算/无参数`；Tilemap 过滤状态 `未绑定瓦片集/瓦片集缺失 X`。 |
| 对话框 | 新建向导、碰撞体生成、组合引用、状态机创建、枚举选项等引导句压成短状态/短标签（如 `请先修正项目信息`、`保存后生成文件`、`模板中找不到该控件名`）。 |

## 39.5 截图

**检查器：组件默认展开、并排向量、主题化分组**（`--select=tabletop`，2026-12-27）：

![检查器](assets/editor-ui-redesign/inspector-components.png)

**首页：品牌头 + 工程操作 + 最近项目**：

![首页](assets/editor-ui-redesign/home.png)

**图层面板：主题化表格 / 蓝色勾选 / 紧凑按钮**：

![图层面板](assets/editor-ui-redesign/layer-manager.png)

**引擎设置：统一主题下的分组表单**：

![引擎设置](assets/editor-ui-redesign/engine-settings.png)

截图来源命令（工作目录 `D:\StoneEngine`）：

```powershell
$exe = 'src\Editor\StoneEngine.Editor.SelfCheck\bin\Debug\net8.0-windows\StoneEngine.Editor.exe'
$proj = 'D:\StoneEngine\.temp\property-fields\baseline\project\2d-TestProject\2d-TestProject.smgproj'
& $exe "--project=$proj" --smoke=150 '--shot=D:\...\ui-final-main.png'
& $exe "--project=$proj" --select=tabletop --smoke=150 '--shot=D:\...\ui-tabletop-2.png'
& $exe --smoke=120 '--shot=D:\...\ui-final-home.png'
& $exe "--project=$proj" --panel=layers --smoke=150 '--shot=D:\...\ui-layers.png'
& $exe "--project=$proj" --panel=engine --smoke=150 '--shot=D:\...\ui-engine.png'
```

## 39.6 验证

### 构建（全部 0 errors / exit 0）

| 目标 | 结果 |
|---|---|
| `src/Engine/StoneEngine.sln` | Build succeeded，276 warnings，**0 errors** |
| `src/Editor/StoneEngine.Editor.sln` | Build succeeded，1093 warnings，**0 errors** |
| `StoneEngine.Editor.SelfCheck.csproj` | Build succeeded，768 warnings，**0 errors** |
| `tools/StoneEngine.ConsoleVerify` | Build succeeded，**0 errors** |
| `tools/StoneEngine.Scaffold` | Build succeeded，**0 errors** |

日志：`.temp/property-fields/ui-refactor-final-{engine,editor,consoleverify,scaffold}.log`、
`ui-refactor-build6.log`、`ui-refactor-final-*.log`。

### 测试

- **ConsoleVerify**：`2550 PASS / 7 FAIL`；失败集合与基线完全一致
  （`SD01, SD02, SD05, SD09, SD10, SD11, P4V17h`，`FAIL_SET_DIFF=0`）；
  `PF_*` **87 PASS / 0 FAIL**；`EDITOR_PROPERTY_FIELDS_ALL_PASS`；
  新增 `PF-INSP-10`（括号说明 → 标签剥离 + tooltip 保留）与 `PF-INSP-11`（`——` 说明 → tooltip）。
  因占位符 `（选择方法）` 改为 `选择方法`，同步更新 `T12` 断言。
- **Editor SelfCheck**：`--selfcheck --smoke=90` → exit 0，**86 行 / 65 PASS / 0 FAIL / 0 未处理异常**。
- **真实启动截帧**：主工作台、检查器（tabletop / dir_light）、首页、图层面板、引擎设置均 exit 0、无
  `MESSAGE FROM IMGUI` / 未处理异常；截图见 `docs/CodeWiki/assets/editor-ui-redesign/`。
- **未做**：真实鼠标点击搜索/折叠/拖拽交互（本会话 CUA 对 Editor 不稳定，此前已记录）；截帧均为
  `--shot` 真实启动渲染结果，未用占位图。

## 39.7 边界与后续

- 本轮定位为**工作台视觉/文案重构**：没有新增/删除编辑功能，没有改 `.scene.json` / 布局持久化格式；
- 少量低频对话框（如新建向导的模块说明、碰撞体生成提示）仍保留最短引导句，后续可继续收敛为行内 TopTip；
- 属性面板里的英文属性名（`Color` / `ColorTemperature` / `Illumination` 等）来自引擎元数据缺 `Label`，
  不在本轮文案清洗范围；补 `Label` 后可自动受益于同名清洗规则；
- 主题是每帧从 `EditorUiTheme.Apply()` 应用；未来若希望 Player/调试工具复用，可把色板/度量抽到
  `StoneEngine.ImGui` 的共享主题入口；
- 真正拖拽/多选/输入法交互的手感仍需人工点选确认。

> 后续（2026-12-27）：节点选择顺序改为「图层绘制顺序 → 对象 Order」并新增「选择穿透」候选列表；
> 见 [40-editor-selection-order-penetration.md](40-editor-selection-order-penetration.md)。「视图」菜单同时增加
> 「选择穿透」开关与「选择顺序」正/倒序选项。
