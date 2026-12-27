# 更新日志

本文件记录 StoneEngine 的用户可见变更，遵循 [Keep a Changelog](https://keepachangelog.com/zh-CN/1.1.0/) 风格，版本号遵循 [语义化版本](https://semver.org/lang/zh-CN/)。

## [Unreleased]

截至 2026-12-24 的 `main` 开发检查点。范围：`v1.0.0` 之后的编辑器、模块系统、受保护构建、视频与骨骼动画等开发成果。

### 新增

- **编辑器节点选择顺序与「选择穿透」（2026-12-27）**：视口点选与选择穿透列表统一按「图层绘制顺序 → 对象 Order」排序，与左侧层级面板的父子/兄弟顺序无关；新增「视图 → 选择顺序 → 倒序 / 正序」选项（默认倒序 = 高层/高 Order 优先，即画面最上层优先；正序 = 低层/低 Order 优先），同时作用于普通点选取首项和候选列表排序。新增「视图 → 选择穿透」开关（默认关）：开启后点击处命中多个节点时，在鼠标旁弹出全部候选节点列表面板（节点名 + 图层名 + 对象 Order，当前节点高亮；标题行含命中数、排序方向徽标、无边框关闭；行悬停高亮，不弹遮挡列表的 tooltip；靠边自动翻转，超过 8 项滚动），点行才选中并收起，Esc / × / 点外 / 切换场景 / 外部改选均收起；单命中和关闭穿透时仍直接选中。`SelectionPenetrate`、`SelectionOrderDirection` 随 `.smgproj` 保存。`ScenePicker` 新增 `PickAll`、`ScenePickerHit`、`CompareSelectionKeys`；`PickRequested` 事件附带窗口屏幕坐标作为弹窗锚点。首版 UI 反馈后修正：移除盖住下一行的行悬停 tooltip、重排标题行（排序方向改状态徽标、关闭去边框、加细分隔线）。第二次「点候选项选不到节点」修正：点外判定改用面板外矩形（旧按下帧 `IsWindowHovered(ChildWindows)` 为 false 会提前关列表）；选择穿透打开期间跳过视口左键拾取；打开帧置前；新增 `SelfCheckMouseOverride` + `STONE_PICK_AUTOCLICK` 自动点击回归（行 Root / tabletop 均 PASS）。详见 [40-editor-selection-order-penetration.md](docs/CodeWiki/40-editor-selection-order-penetration.md)。
- **引擎功能模块接入与新建项目向导**
  - 模块目录支持必要模块（渲染、脚本、资源管理）、可选模块、传递依赖闭包与第三方脚本引用；目录版本为 `4`，共 14 个模块（11 个可选），新增 `skeletal` 模块并纳入 `save` 的依赖闭包。
  - 编辑器新建项目改为“名称/位置 → 模块选择 → 确认创建”向导；已有工程可通过“项目 → 引擎功能模块…”修改配置。
  - 生成的脚本工程、运行时 Roslyn 引用范围、Player 装载与游戏构建输出按同一模块配置裁剪；`.smgproj` 升级为 `FormatVersion = 2` 并记录 `EnabledModules`，旧工程缺省按全量模块兼容。
  - `StoneEngine.Scaffold` 移除 `new`/`create`/`init`/`all` 项目创建入口；项目创建统一归编辑器。

- **受保护三包构建与发布**
  - 所有游戏构建（F5、编辑器 `--build`、Release）统一输出 `<项目名>.exe`（单文件启动器 + 加密引擎载荷）、`<项目名>.gpkg`（AES-256-GCM 资产包）、`<项目名>.spak`（加密脚本包），不再生成明文场景/脚本/引擎目录。
  - Launcher 自解压引擎、解密资产到用户缓存，存档与日志写入独立用户数据目录；命令行诊断参数向 Player 透传。
  - Player 使用动态模块宿主，按清单加载模块程序集；无视频时裁剪 FFmpeg 原生库及许可文件，并校验模块 DLL/依赖一致性。
  - 单文件启动器发布、自定义版本/产品信息、可选资源裁剪与构建预检接入编辑器；构建报告记录启用/排除模块与目录版本。

- **独立世界层渲染分辨率**
  - 新增 `Native`、`Scale`、`FixedHeight` 三种渲染分辨率模式，设置随 `.smgproj`/`game.json` 保存。
  - 世界层渲染到可缩放离屏目标，UI 保持原生分辨率；虚拟分辨率与后备缓冲跟随实际窗口大小，移除独立虚拟分辨率配置入口。

- **可选视频模块（`StoneEngine.Video`）**
  - 统一入口 `MediaPlayer` 继承抽象 `VideoPlayer`，视频帧实时上传为 `Texture2D`，可复用 Sprite 变换、排序、材质和 Shader。
  - FFmpeg 8.1 解码主流容器/编码；自动拆分视频与音频轨，音频转为 48 kHz 立体声 PCM 并接入 `AudioSystem` 分类音量、空间化、暂停/恢复与声道池。
  - 支持播放/暂停/停止/精确 Seek、循环、事件回调与资源引用计数；响应场景/子场景/节点时间缩放（PCM 重采样），节点禁用暂停、启用续播。
  - 资源清单注册 `VideoClip` 加载器/类型，编辑器提供视频资产分类、属性下拉与播放控制；`video` 模块依赖 `audio`。

- **2D 骨骼动画模块（`StoneEngine.Skeletal`）**
  - 纯自研运行时与数据：`.skel` JSON、`.skatlas` 文本图集、`.skelb` 封装容器；支持多皮肤、region/mesh/point/bbox/path/clipping/linkedmesh 附件、蒙皮顶点。
  - 约束与动画：IK、Transform（含多 mix）、Path、Physics、Slider；骨骼/槽颜色/inherit/deform/drawOrder/事件/约束属性时间轴；多轨混合、队列、交叉淡化与事件派发。
  - 渲染：自研批量网格渲染与着色器、动态顶点/索引缓冲复用、双色染色、四混合模式、PMA/裁剪区图集处理、裁剪与调试绘制、渲染统计。
  - 集成：`SkeletonRenderer`、Scene binder、存档参与者、资源加载器、通用 `.asm` 状态机桥接（`IAnimationClipHost`）、编辑器只读骨骼详情/贴图预览/调试叠加层与从动画生成状态机脚手架。
  - 工具：自研 `StoneEngine.SpineImport` 支持 Spine 4.x JSON（best-effort/strict）及二进制 `4.0/4.1/4.2/4.3`（4.3 随版本逐步补齐约束、时间轴等子集）；不解析 `.spine` 工程文件。
  - 示例工程与回归：历史提交包含 `SkeletalDemo`、`SpineSombreroDemo` 等演示/压力工程及导入器夹具；当前检出未包含 `templates/`。

- **编辑器体验与文件资源管理**
  - 图标化资源管理器：左侧文件夹树、右侧大图标文件网格；懒加载、选中/双击打开、拖放与右键操作。
  - C#/JSON/XML/FX 使用文本图标 + 原生类型徽标；常见图像、音频、视频格式使用对应图标及大写扩展名徽标；新增引擎 Logo 与窗口/exe 图标。
  - 文件操作：新建文件夹/文件、重命名、删除进系统回收站并二次确认；带输入模态框、重名校验、非法字符/越界保护，`Content` 与工程根目录受保护。
  - 2D 几何节点预设：圆形、椭圆、三角形、矩形、正方形、圆角矩形、菱形、线段；按逻辑尺寸生成高分辨率纹理，Sprite 支持 `Inherit/Point/Linear` 过滤并在绘制中按采样器分段。
  - 视口右键快捷菜单、节点级/根级添加、复制/剪切/粘贴/原地复制/删除/聚焦、视口缩放；子树快照重映射 Guid，结构操作可撤销重做。
  - 编辑器默认停靠布局；模块选择器紧凑卡片重排；相机 Gizmo 与选中框显示优化；引擎设置可正确保存/恢复渲染与适配模式。

- **GUI 与脚本数据绑定**
  - GUI 新增独立于旧单向绑定的**双向数据源绑定**：支持脚本字段、组件 `[SceneProperty]`、命名 C# 对象源；强类型转换、Scale/Offset、防回环、编辑态组件/节点脚本写保护与热重载安全。
  - 旧数据绑定补充全局脚本/节点 `[ScriptField]` 源、TrackBar 目标值名称与浮点转整型规则；改造后绑定变更会正确标脏落盘。
  - 编辑器增加对应独立绑定面板与源选择器；`.gui` 文件版本保持兼容。

- **诊断与稳定性**
  - 新增 `GlobalExceptionGuard`：规范化并记录主循环/UI 异常、保留最近 64 条、转发 `ExceptionCaptured`，编辑器以弹窗展示并可安全结束 F6 预览；安装 AppDomain/TaskScheduler 兜底监听。
  - 新增 GUI 双向绑定、输入层别名、模块构建/裁剪、骨骼导入/运行/查看器与视频解码等无头/编辑器回归段。

### 变更

- **修复 Esc 残留导致输入框聚焦即失焦、无法输入文本（2026-12-27）**：42 只改了编辑器自写的 `IsKeyPressed(Escape)`；ImGui 内置 `InputText` 自身仍响应持续 Esc 的 key-repeat（系统层 `GetAsyncKeyState(0x1B)` 持续为 True），聚焦后下一次 repeat 就 `ClearActiveID()`。修复：`ImGuiSystem` 键盘喂入层把 Esc 做成**单帧边沿事件** —— 首次按下照常 down，下一帧若物理仍按住主动补发 up，ImGui 不再进入 repeat；物理松开后再按重新 down；只影响 ImGui 层（游戏输入不受影响）；42 中自写 Esc 判定保持 `repeat=false`；新增 `ImGuiSystem.SelfCheckHoldEscape` 测试钩子。新增 `STONE_ADDNODE_INPUT_PROBE=1` 真实点击回归：打开「添加节点」→ 点名称输入框 → 等 20 帧跨 Esc repeat 窗口 → `active=True` → 注入 `Z` → `buffer='TileMapZ'` PASS；旧喂入 A/B 20 帧后 `active=False`、`buffer='TileMap'` FAIL。`STONE_HOME_WIZARD_HOLD_ESCAPE=1` 改走 `SelfCheckHoldEscape`，向导长按 Esc 回归仍 PASS。详见 [43-editor-stuck-escape-input-focus-fix.md](docs/CodeWiki/43-editor-stuck-escape-input-focus-fix.md)。

- **修复新建项目向导被 Esc 重复事件误取消（一点击「下一步/创建项目」就弹回主页，2026-12-27）**：根因是 `NewProjectWizardDialog` 用 `ImGui.IsKeyPressed(ImGuiKey.Escape)` 默认 `repeat=true` 做取消；当 Esc 被长按或系统残留为按下（本机 `GetAsyncKeyState(0x1B)` 持续为 True）时，key-repeat 周期性上报 pressed，若落在点击主按钮的 mouse-down 帧就设置 `cancelRequested` 并 `Close()`，此时 `Project==null`、`_showHome=true`，于是回到启动主页（并非创建管线失败）。修复：向导 Esc 改用 `IsKeyPressed(Escape, false)`（只认首次按下；单按取消仍有效，长按不重复）；编辑器其它 Esc 判定（EditorUi GUI/Canvas 取消选中与脚本弹窗、ProjectModulesDialog、SelectionPickerPanel、FileOperationDialog、GuiEditorPanel、TextureViewerPanel）也统一改为 `repeat=false`。新增真实 ImGui 点击回归 `STONE_HOME_WIZARD_AUTOCLICK=1`（Home 新建项目 → 下一步 → 下一步 → 创建项目）与确定性长按 `STONE_HOME_WIZARD_HOLD_ESCAPE=1`：修复前 Info 下一步 mouse-down 帧 `cancel=True → wizardOpen=False home=True`，修复后两种模式均 `PASS`（创建 6 个文件、进入编辑器、清理临时工程/最近项目）。详见 [42-editor-new-project-wizard-escape-repeat-fix.md](docs/CodeWiki/42-editor-new-project-wizard-escape-repeat-fix.md)。

- **选择穿透面板像素对齐修正（v4，2026-12-27）**：修复用户截图指出的元素偏移 —— 根因是候选列表用 `SetCursorPos(0, headerH)`（ImGui 以窗口左上角为原点、不含 `WindowPadding`），候选卡片/单选点/名称/Order/徽标整体左移 `padX`、上移 `padY`（1.75× 下实测 21px/16px；日志 row0=(714,416) vs 内容原点 (735,372)，卡片贴左并压住 42px 图标底部）。改为 `SetCursorScreenPos(contentX, contentY + headerH)` 后 row0=(735,432)。同时全部几何按整数像素取整（窗口/位置/宽高/圆角/线宽/圆心），宽高/图标/关闭/药丸/行高取偶数保证中心为整数；标题、计数、排序方向、节点名、Order、徽标与单选点/图标统一按**墨迹中心**对齐（`InkOffset=round(0.035*字号)`；1.75× 实测 icon/title/sort 中心 y=401.5、card/radio 中心 y=474.5、name/badge 中心 y≈460.5）；按可用高度（预留底部 24px 状态栏、8px 安全边）决定显示行数并在必要时翻到锚点上方（1.75× 4 命中显示 3 行 + 滚动条，2 命中全显；旧版 4 命中会越过状态栏）。自动点击行中心从 (864,426)/(864,526) 变为 (876,435)/(876,535)（+12/+9 = 1× padding），行 1 Root、行 3 tabletop 仍 PASS。新增 1.75× 与 1× 像素对齐截图及修复前对照；详见 [40-editor-selection-order-penetration.md §40.9](docs/CodeWiki/40-editor-selection-order-penetration.md)。

- **选择穿透面板 UI 重构（v2 卡片式，2026-12-27）**：`SelectionPickerPanel` 放弃单行平铺 + 带框关闭，改为自绘标题行（列表图标 + `选择穿透` + 命中数药丸 + `倒序/正序` 状态药丸 + 悬停淡底的无边框 `×`；排序药丸/关闭按钮 tooltip 不遮候选行）与两行式候选卡片（`InvisibleButton` + `ImDrawList`）：单选圆点 + 节点名 + 图层彩色药丸徽标（Background/Default/Foreground/Lighting/PostProcessing/UI 识别色），第二行缩进 `Order N` 小字；选中为强调色淡底 + 左侧 3px 强调条 + 实心单选，悬停/按下有独立叠层；50px 行高、6 行后列表内滚动，340px 宽，靠边翻转不变。点外矩形判定、`pickerOpen` 视口拾取抑制、打开帧置前、`SelectionPickerAwaitingRelease` 与自动点击回归全部保留（`STONE_PICK_AUTOCLICK` 行 1 Root / 行 3 tabletop 均 PASS）；`--panel=selection-picker` 取证等待布局稳定并把 ImGui 指针停在锚点，新增 fresh layout 倒序/正序实帧截图。详见 [40-editor-selection-order-penetration.md §40.8](docs/CodeWiki/40-editor-selection-order-penetration.md)。

- **节点包围盒纳入旋转（AABB，2026-12-27）**：新增 `SceneViewport/NodeWorldBounds.cs`，节点选中框与视口拾取统一按世界 AABB 计算：Sprite 用 `Pivot` / `Sprite.Position` / `Sprite.Rotation` / `Sprite.Scale` / `WorldRotation` / `WorldScale` 变换四角；`IWorldBoundsProvider`（TileMap/Canvas）用 `Transform.GetWorldMatrix()`（位置+旋转+缩放+父级）变换本地包围盒四角；无包围盒的回退 48×48 标记同样随节点旋转/缩放变 AABB；TileMap 保留已旋转的非空瓦片阶梯轮廓、拾取 AABB 已更新；`GizmoController` 内容作用域轮廓改用同一 AABB。示例：100×40 Sprite @0°=100×40、@90°=40×100、@45°≈99×99；旋转后 AABB 内、旧未旋转包围盒外的点现在可拾取，AABB 外的点不命中。修复 `ball`（Transform 45°）选中框小于旋转后菱形的问题。回归：SelfCheck `4.6AO`（真实 Sprite+ScenePicker，`--smoke=90` → 89 行 / 68 PASS / 0 FAIL）、ConsoleVerify `PF-AABB-01..04`；详见 [41-editor-rotated-node-aabb.md](docs/CodeWiki/41-editor-rotated-node-aabb.md)。

- **编辑器 UI 重构（Unity / Godot 风格统一工作台，2026-12-27）**：新增 `UI/EditorUiTheme.cs`，每帧统一应用中性深色工作台、蓝色强调色、扁平标签栏 + 2px 活动下划线、4px 圆角、紧凑内边距/行距、1px 输入框边框与暗色表格；勾选由旧亮绿改为主题蓝。菜单栏加入 `STONE ENGINE` 品牌区；底部状态栏改为状态色点 + 工程/场景面包屑 + 右对齐撤销/重做/输入路由，说明全部走 `TopTip`。`EditorUiKit` 增加 `TopTip`、`HoverTip`、`SearchBox`、`ToolbarButton` 并统一颜色 token。层级面板新增搜索过滤与顶部 `+` 新建按钮，压缩场景计数/未保存/警告为状态徽标；检查器组件默认展开、头部重排（全宽名称、启用/只读同行、时间缩放标签置顶并排）；控制台新增日志搜索；内容/项目浏览工具行收紧并显示相对目录；首页、场景、图层、引擎/项目设置、后期、GUI、粒子、轨道、动画、Graph、Canvas、AI、Tilemap 与对话框移除可见的括号/破折号/引号说明。新增 `ScenePropertyLabel` 共享清洗，属性显示名去括号说明并把单位/类型/只读等说明合并进 `HoverTip`（接入根属性、嵌套属性与 `SceneChildBinding`）；锁定后缀由 `（锁定）` 改为 `锁定`。详见 [39-editor-ui-redesign.md](docs/CodeWiki/39-editor-ui-redesign.md)。
- **编辑器通用属性编辑组件化（Inspector/EngineSettings/PPEF/Canvas 属性与 bool/Particle 字段与 GUI 基础行/schema 基础类型/Enum/MultiLine 完成）**：新增 `UI/PropertyEditors/`（字段描述符/值转换、行外壳、提交协调器、Drawer 注册表、瞬态草稿分桶与 Scene/EngineSettings/ScriptField/PPEF/Canvas/GUI Binding）；Inspector 的标量/Bool/文本/枚举/Flags/颜色/向量/尺寸/矩形/资产引用/脚本字段（旧 6 类）/RenderLayer/Quaternion/容器/嵌套、引擎设置通用属性行、后处理/PPEF 参数值列、Canvas 属性行（标量/向量/矩形/名称/文本/颜色/旋转/可见/填充/翻转/纹理）、Particle 基础/成对/曲线/渐变/纹理/图集/源区域/Additive 行、GUI 节点基础属性行、schema 全部 GuiPropertyKind、GUI Overrides 通用值行/schema 值行/Anchor/Font/事件行、Canvas 吸附/网格/阈值/九宫格边宽、Track/Anim 通用字段与 Graph 参数行全部改走共享组件，旧 Inspector 属性分支与 PPEF 类型 switch 已删除；容器增删/元素/Nested 成员仍各生成一条顶层撤销，Canvas 连续拖拽/取色弹窗/文本输入一次手势一份资产快照。纯控件不接触 `EditorApp`/命令栈，写入仍经 `GetProperty`/`SetProperty`/`ApplyPropertySilent`、`EngineSettingsApplier`、`PpefEffect.SetParameter`、`CanvasEditSession` 或调用方 Normalize+SetProperty。有意保留的专用 UI：GUI Overrides 选择器/树/摘要/开关头、Particle 状态/操作按钮、Canvas 九宫格预览遮罩/拖线/重置按钮/图元列表、Graph 节点图画布/工具栏/条件结构行、Track/Anim 时间轴与曲线画布/事件方法下拉/AI/TileMap 面板暂保留旧分支。

- **修复资产引用行重复显示资产名**：`AssetReferenceField` 的 `BeginCombo` 改用隐藏 label（`##v`），资产名不再出现在选择框右侧，右侧「编辑/预览」按钮保持可见、可点击；已用展开 UIDesktop 的实帧截图验证。

- **Inspector 面板增强（2026-12-27）**：向量/尺寸/矩形属性在 Inspector 中改为一排紧凑排列（`X[ ] Y[ ] Z[ ]`、`X[ ] Y[ ] W[ ] H[ ]`，共享 `VectorField InlineComponents`；单分量铺满）；新增 `PropertyGroupRegistry`/`PropertyGroupDefinition` 注册式属性列表面板，内置「阴影参数」收集所有灯光阴影属性（DirectionalLight / Light2D，`CastsShadow` 一并入组）；`AssetReferenceField` 改为带搜索框的资产下拉（按显示名/存储名/提示过滤、自动聚焦），并新增 `AssetReferenceInference` 将未显式标注 `AssetType` 的可写资产字符串识别为资产选择器（`SkeletonRenderer.MaterialShader` 显式标 Shader）。详见交接文档 §15。

- **场景属性手势合并（opt-in）**：新增启动参数 `--coalesce-property-edits`；开启后场景连续属性的一次拖拽/输入手势只产生一条撤销，离散属性、容器子字段和播放态行为保持原状；默认关闭。

- **主题编辑器颜色行**：18 个主题颜色字段改走共享 `ColorField`（`SwatchPopupRow`）与 `DelegatePropertyBinding`（DraftOnly）；`ColorField` 新增可定制 Hex 显示与色块提示，保留 `#RRGGBB`/`#AARRGGBB` 和 Affects 悬停说明；共用行带入透明预设，复位到基线，不进入撤销栈。新增 `--panel=theme` 截图取证入口（`theme-after.png`）；边框粗细也改用共享 NumericField Slider；Theme 属性行全部共享。
- 脚本采用 C# 可见性与真实引擎类型直连通路；旧 `SE` 包装门面与 `ScriptBehaviour.StateMachine` 属性移除，状态机通过 `Get<AnimationStateMachineComponent>()` 访问。
- `VideoPlayer` 改为抽象基类且不再注册为可添加组件；场景统一使用 `[UniqueComponent]` 的 `MediaPlayer`。
- `build-info.json` 记录 `enabledModules`、`excludedModules`、`moduleCatalogVersion`；模块清单版本升到 `4`，构建缓存签名随之更新。
- 虚拟分辨率不再单独配置：`AutoVirtualResolution` 使其与窗口同步，`GameWindowSettings.VirtualWidth/Height` 改为只读派生兼容值。
- 存档采集跳过 `DerivedNodeTag` 运行时派生节点；Tilemap 覆盖块与多模块参与者继续走同一条三阶段回写管线。
- 着色器构建期自动从 `.fx` 编译目标产物，常规开发无需手工运行全量重编译脚本。

### 修复

- **编辑器与渲染**
  - 属性行外壳用 `try/finally` 配对 `BeginDisabled`：`EnabledWhen` 禁用态点模板「还原」不再残留禁用状态；资产引用缺失时显示 `原值 [!] 未找到` 占位且不自动改写存储值；共享 `ToIntBound` 修复 `double.MaxValue` 转 `int` 溢出。
  - 修复仅选中相机节点时重复绘制相机视锥框；保留 `CameraGizmo` 单一取景框。
  - 修复高分辨率几何节点放大锯齿、8× 拾取/选中框偏移，以及 Sprite 选中范围未按逻辑绘制尺寸计算的问题。
  - 修复灯光节点禁用后仍被强制启用、全灯禁用时图层消失/未透传上游纹理的问题；组件初始化不再覆盖显式 `Enabled=false`。
  - 修复 F6/编辑态视口铺满与 GUI 设计画布缩放不准、渲染设置假保存、引擎设置中适配模式丢失等问题。
  - 修复节点重命名失焦不提交、回收站删除卡顿（改 STA 后台线程并在模态内收口）、资源刷新后文件树不更新、删除骨骼源文件后预览未关闭等问题。

- **脚本、动画与状态机**
  - 修复全局脚本 `EventCallback` 的 `CurrentScene` 为空导致 `TimeScale` 空引用；`GuiEventBridge` 区分“执行失败”与“未找到”，记录真实内部异常。
  - 修复状态机循环动画的退出时间在回绕时不能触发，以及 Bool 条件编辑器的类型/默认值问题。
  - 修复 `InputPipeline` 类型名与短名别名映射缺失导致游戏层查询返回 `null`；支持自定义别名注册/移除。
  - 修复子场景未应用自身 `TimeScale`；节点链现在向动画/视频/音频等本地时间轴传递累计有效系数。
  - 修复禁用节点上 `PlayOnStart` 偷跑、禁用/启用重复创建音频输出；切换场景重建时释放旧媒体资源。

- **骨骼动画与 Spine 导入**
  - 修复 Spine Bezier 控点未按时间段/数值范围归一化导致远端姿态漂移；修复 4.2 二进制 drawOrder 只输出变更槽、相对 setup 索引应用错误。
  - 修复 `NoScale`/`NoScaleOrReflection` 继承重复旋转、IK `bendPositive` 符号错误、Transform 负 mix 被截断、Trimming 区域 UV 缩放错误、atlas `rotate:90`/PMA 处理问题。
  - 修复预览默认构造不含 atlas 导致 trim 几何被忽略、手臂被放大；修复骨骼叠加层翻转、无动画推进、缩放平移和边界框计算。
  - 修复渲染同层多批次误报“RT 自我采样”；动态缓冲、着色器/统计/回退路径补充验证。

- **视频与资源**
  - 修复可选模块初始化时资源加载器注册/清单应用顺序、媒体音频声道回收/复用后的安全解耦、时间缩放导致声画不同速以及长视频 Seek 后音频错位。
  - 修复导入素材同名导致资源表类型冲突（默认 atlas/纹理使用 `_atlas`/`_tex` 后缀）与图集页纹理查找。

- **构建与测试**
  - 修复模块裁剪后脚本工程引用泄漏、`game.json` 双阶段校验、资源裁剪误丢图集/贴图；补充模块启用/禁用组合验证。
  - 修复验证脚本残留 MSBuild/Roslyn 后台进程；`--validate` 改为先加载模块再校验。

### 安全

- 游戏发布资产/脚本使用认证加密包与完整性校验；引擎载荷写入单文件启动器并绑定资源清单。该机制是客户端防护，不是 DRM，详见 [受保护三包发布架构](docs/CodeWiki/22-secure-packaging.md)。
- 脚本系统被明确定义为受信代码；移除运行时安全扫描的虚假保证，通过程序集引用范围与 C# 可见性限制可选模块及内部驱动面。

### 已知限制

- Windows + .NET 8 目标；图形与输入真机验证依赖桌面会话。
- 视频模块 FFmpeg 原生库仅 `win-x64`，启用会增大发布体积；音频整轨预解码，不支持字幕、多音轨选择、硬件解码或 HDR 色调映射。
- 单文件发布与运行时脚本/加密三包有已知互斥；启用脚本的发布请遵守构建器提示。
- Spine 导入仅覆盖文档列明的 JSON/二进制子集；4.3 仍有跳过/不支持特性，`.spine` 工程不解析；不提供骨骼动画编辑功能。
- 当前仓库检出不含 `templates/` 示例素材；依赖它们的历史自动检查会报告夹具缺失，不等同于引擎功能回归。

## [1.0.0] - 2026-12-17

首个正式发布版本。

### 新增

- 基于 .NET 8 + MonoGame WindowsDX 的 2D 引擎：节点/组件模型、渲染、输入、物理、音频、动画、粒子、触发器、Tilemap、GUI、ImGui、运行时 C# 脚本、场景资产、存档与 AI 模块。
- `StoneEngine.Editor`：基于 ImGui 的工程/场景/属性编辑、视口预览、资源导入、撤销重做、F5 独立运行与 F6 进程内预览。
- 启动主页与最近项目列表；从内容列表、预览、项目文件面板或 Windows 资源管理器拖入纹理创建 Sprite 节点。
- `.smgproj` 工程格式（`FormatVersion = 1`）及独立运行清单 `game.json`。
- 配套工具：`StoneEngine.Scaffold`、`ConsoleVerify`、`SelfCheck`、`TilemapEditor`、脚本打包器与脚本 API 文档生成器。

### 修复

- 修复编辑器 IME 中文输入在多个消费者间的冲突。
- 修复新建 `MyGame` 工程时入口类名冲突。
- 修复纹理拖拽到视口不能创建节点、`--project` 正常启动时工程未加载。

### 发布工程

- 仓库根 `Directory.Build.props` 自动定位引擎源码，无需手工设置 `STONE_ENGINE_ROOT`。
- 增加 MIT `LICENSE`、第三方许可说明、贡献指南、版本记录与 Windows CI 工作流。

### 已知限制

- 目标平台为 Windows + .NET 8；编辑器与 Player 的图形运行验证需要桌面会话。

[Unreleased]: https://github.com/STONE-JIE-LEI/StoneEngine/compare/v1.0.0...main
[1.0.0]: https://github.com/STONE-JIE-LEI/StoneEngine/releases/tag/v1.0.0
