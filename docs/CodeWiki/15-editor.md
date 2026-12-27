# 15. 编辑器（StoneEngine.Editor）

模块：`StoneEngine.Editor`（独立 WinExe，ImGui 技术栈）+ 两个引擎级前置模块
`StoneEngine.ImGui`（ImGui.NET 桥）与 `StoneEngine.SceneAssets`（JSON 场景资产）。

## 技术栈决策

- **UI**：ImGui.NET 1.91（自持渲染后端，见下）——Docking/Table/树/文本编辑齐全，工具 UI 迭代最快；
- **视口**：RT 视口 —— 游戏整帧（场景 + overlay）渲染进 `RenderTarget2D`，ImGui 经 `ImGui.Image` 显示（详见「视口化架构」）；
- **场景格式**：声明式 `.scene.json`（详见 `14-scene-assets` 版式规范），与存档二进制解耦。

## 架构

```
src/Editor/StoneEngine.Editor/
├── Program.cs / EditorApp.cs      EngineGame 子类：注册子服务/工作区与文档管理/F5 独立运行/F6 视口预览/命令栈/视口接线
├── Play/                          PlayBuildService / 路径规划 / 清单/校验/着色器编译 / 进程生命周期
├── Data/                         EditorProject（.smgproj）/ AssetImporter（资源导入）
├── Scenes/EditorScene.cs         编辑场景：SceneBuilder 建树 + （仅根场景的）编辑器自由相机
├── SceneViewport/                漫游控制器（中键平移/滚轮缩放/左键点选）、ScenePicker（跨场景）、EditorOverlay
├── UI/                           EditorUi（菜单栏+状态栏+快捷键）/ Hierarchy（组合场景树+节点树）/ Inspector / Content
└── Commands/                     命令栈：DocSnapshotCommand（结构）/ ChangePropertyCommand（属性）
```

组件属性可编辑性由引擎侧 `[SceneProperty]` 标注驱动（Inspector 与 SceneAssets 共用
`ScenePropertyReflection`）。首波标注：`Transform`（Position/Scale）、`Sprite`、`Text`、`Camera2D`。

### 通用属性字段组件（`UI/PropertyEditors/`，2026-12-26 起）

Inspector 与引擎设置面板的通用属性行已从各自的面板大文件中抽出，按三层组织（完整方案与边界见
[38-editor-property-editors-handoff.md](38-editor-property-editors-handoff.md)）：

| 层 | 位置 | 职责 |
|---|---|---|
| 面板编排 | `InspectorPanel` / `EngineSettingsPanel` | 选字段、排序、组件/分类外壳；只调用 `PropertyFieldHost`，不再为已迁移类型手写裸 ImGui 控件 |
| 协调层 | `PropertyFieldHost` / `PropertyRowChrome` / `PropertyEditCoordinator` / `PropertyDrawerRegistry` / `FieldStateStore` | 行标签、`(?)`、EnabledWhen 禁用、模板 `[覆盖]/还原`、Nullable 清除、只读文本、PushID、逐字段异常隔离、三种提交策略与瞬态草稿分桶 |
| 纯控件与适配 | `Fields/*`、`Bindings/*`、`EditorPropertyEditorServices` | Drawer 只画 ImGui 并返回 `PropertyFieldResult(Value, ValueChanged, Phase, GestureEnded)`；Binding 把读写/快照/撤销接回 `EditorApp.GetProperty/SetProperty/ApplyPropertySilent` 或 `EngineSettingsApplier` |

落地状态（2026-12-26，分支 `feat/editor-property-fields`）：

- **已迁移**：Inspector 的全部 `[SceneProperty]` 行、EngineSettings 的通用属性行、后处理/PPEF 参数值列、Canvas 的属性行（标量/向量/矩形/名称/文本/颜色/旋转/可见/填充/翻转）、Particle 的基础与成对参数行（`FloatRow/IntRow/Vector2Row/ColorRow/EnumRow/FloatPairRow`）、Theme 的 18 个颜色行（`ColorField SwatchPopupRow` + DraftOnly）与边框粗细滑杆，以及 GUI 节点基础属性 helper 行与 schema 全部 GuiPropertyKind（Bool/Int/Float/Enum/MultiLine/Template/Asset/Color/Text）（`GuiNodePropertyBinding<T>`，连续字段 PreviewThenPush、Bool ExecuteImmediate/DraftOnly）。覆盖 `float`/`double`/`int`/`long`/`bool`/`string`、普通枚举与 `[Flags]`、`Color`、`Vector2/3`、`Size2/Size2F`、`Rectangle`、只读文本、Nullable 清除、`EnabledWhen`、模板覆盖 `[覆盖]/还原`；Inspector 资产引用（纹理/音频/视频/TileMap/Json/Font/Script/回调等）走 `AssetReferenceField`；`RenderLayer` 走 `RenderLayerField`（过滤 + 错配警告 + 修复）；`Quaternion` 走 `QuaternionField`；容器/嵌套走 `SequenceField`/`NestedObjectField` + `SceneChildBinding`/`SceneCompositeOps`（增删/子字段修改各一条顶层撤销，嵌套 struct 写回值类型祖先）；`[ScriptField]` 旧 6 类走 `ScriptFieldBinding`，其余类型保持旧「暂不支持」提示；PPEF 全部参数类型走 `PpefParameterBinding` + `TableRowValueOnly`，Bloom/Color Grading 的 float/color 行使用 `DelegatePropertyBinding`；Canvas `DrawFloat/DrawVector/DrawRect`、名称/文本、颜色（`ColorField SwatchPopupRow`）、旋转（`NumericField Slider`）走 `CanvasPropertyBinding<T>`（`PreviewThenPush` + `IGestureBracketBinding`，一次手势一份资产快照）与 `LabeledAboveComponents`/`RectangleF` 向量布局；纹理选择走 `ChoiceField`（DisplayName → Entry.Name、`（无纹理）`）+ `DelegatePropertyBinding` ExecuteImmediate → `SwitchTexture`；可见/填充/翻转走 `BoolField`（`InlineCheckboxLabel`）+ `CanvasCommitBinding<bool>`（ExecuteImmediate → `CommitProperty` 单条快照）；Particle 基础/成对参数行走 `DelegatePropertyBinding`（DraftOnly，调用方仍每帧 Normalize + SetProperty）；Particle 曲线/渐变抽成 `ParticleCurveField`/`ParticleGradientField` 自定义 Drawer，纹理/图集走 ChoiceField，源区域启用/XYWH 与 Additive 走 BoolField/NumericField；GUI schema Bool/Int/Float/Enum/MultiLine 走 `DrawSchemaBool/Int/Float/Enum/MultiLine`（Enum 的 ChoiceField 光标中文标签/默认占位，MultiLine 的 4096/68px/items 提示；Template 动态 Choice + SetCompositeTemplate，Asset 纹理 Choice + SetValueAndApply + 缩略图，Color 的 SchemaDefaultFallback 复刻默认/覆盖/透明，Text 256 上限）；Theme 颜色行 `HexFormatter` 保留 `#RRGGBB`/`#AARRGGBB`、`SwatchTooltip` 保留 Affects 提示；GUI Overrides 的通用值行、schema 值行、Anchor/Font/事件三态行走 `GuiOverrideBinding<T>`/`GuiOverrideCommitBinding<T>`/共享字段。
- **Track / Anim / Graph 部分迁移**：TrackEditorPanel 的轨道名称/目标节点/属性/回绕/启用与关键帧时间/值/颜色/缓动，AnimEditorPanel 的速度/关键帧时间/值/缓动/事件参数/帧时长改走共享 NumericField/VectorField/ColorField/EnumField/ChoiceField/TextField（Track 保持逐次 CommitTrackField/CommitKeyframeField，Anim 保持 DraftOnly+MarkDirty）；GraphEditorPanel 的 `DrawParamForm` Bool/Int/Float/Enum/Text 改走共享字段 + `GraphPayloadBinding<T>`（Payload 快照手势命令），条件值/变量默认值/Asset 行与各自画布仍专用。
- **有意保留的专用 UI（非通用属性行）**：GUI Overrides 的目标选择器/树/摘要/覆盖开关头、Particle 的预览/状态/操作按钮、Canvas 九宫格预览遮罩/拖线/重置与自适应切分按钮/图元列表、Graph 节点图画布/工具栏/条件结构行、Track/Anim 时间轴与曲线画布/事件方法下拉、AI/TileMap 等；Canvas 的九宫格切分/吸附/面板级行与 `DrawFloatRaw`、后处理内置下拉（`DrawComboProperty`）、Inspector 的节点头部/材质/轨道/补间专用区块与 `InlineEditable` Tween 表单仍为专用 UI。`InspectorPanel.DrawPropertyLegacy`、`DrawContainerProperty`、`EditValueInPlace` 等旧属性分支已删除。
- **共同约束**：纯控件不得引用 `EditorApp`/`Commands`/`SceneNodeData`；场景写入一律经 Binding；`BeginDisabled`/`BeginCombo`/`BeginChild` 等全部 `try/finally` 配对；撤销快照必须深拷贝；字段草稿按 `scope + 稳定目标 + 字段` 分桶。
- **扩展方式**：新值类型实现 `IPropertyFieldDrawer` 并注册进 `PropertyDrawerRegistry`（或按 `ValueType` / `Descriptor.CustomDrawerKey`）；新存储实现 `IPropertyBinding`（可继承 `PropertyBindingBase` 或使用 `DelegatePropertyBinding<T>`）；容器实现 `ISequencePropertyBinding`/`INestedPropertyBinding`。面板差异放 `PropertyFieldOptions`，不要写进控件。
- **已知行为差异**：资产引用行的 `BeginCombo` 使用隐藏 label（`##v`），资产名只显示在框内，`编辑/预览` 按钮不会被挤出；旧版本曾因把 preview 当作可见 label 而在右侧重复显示资产名（已修复）。缺失资产引用现在显示为 `原值 [!] 未找到` 的只读占位（不再伪装成「（无）」）；`EnabledWhen` 禁用态下模板「还原」按钮保持可点，且 `BeginDisabled` 一定配对；`long` 输入用跨帧文本草稿，允许输入中间态；`ToIntBound` 修复了 `double.MaxValue` 转 `int` 溢出；容器子字段/增删仍使用 `ExecuteImmediate`（每条变化一条顶层撤销），未接入 `PreviewThenPush`；嵌套成员暂不内部求值 `EnabledWhen`、不加 Nullable 清除，并继承元数据的范围/步进/AssetType；序列元素为保旧观感使用旧步进/半宽。其余视觉/提交时机由截图与自检对照。
- **场景手势合并（opt-in）**：启动参数 `--coalesce-property-edits` 开启后，场景连续字段（拖拽/文本输入）以 `PreviewThenPush` 预览，一次手势结束只补一条 `ChangePropertyCommand`；默认关闭以保持旧行为。离散字段仍一次变化一条命令，容器子字段固定逐次提交，播放态仍只改 live 不入栈。

## 组件接入的完整链路（★ 改这里之前先读）

「一个组件在编辑器里能用」需要同时穿过五层，**断一层用户就看不到它，而且往往没有任何提示**：

| 层 | 位置 | 说明 |
|---|---|---|
| ① 模块引用 | `StoneEngine.Editor.csproj` 的 `ProjectReference` | 没引用 → 类型根本不可见 |
| ② 注册表扫描 | `EditorApp.OnInitialize` 的 `Registry.ScanAssembly(...)` | **当前覆盖 10 个程序集**；漏扫一个，该模块的组件在「添加组件」里整块消失 |
| ③ 可实例化 | `SceneComponentRegistry.Register` | 要求 **public 无参构造 + 非抽象**（引擎约定：组件应有无参构造以适配 `AddComponent<T>`） |
| ④ 属性可读 | `[SceneProperty]` 标注 | **未标注的属性完全不进检查器** |
| ⑤ 值可编辑 | `UI/PropertyEditors` + Inspector 旧专用分支 | 标量/enum/Flags/Vector2,3/Color/Size/Rectangle/string/资产引用已走共享字段；RenderLayer、Quaternion 与容器/嵌套（P2b 递归）暂由旧分支处理 |

③ 的失败方式是**静默跳过**，所以 `ScanAssembly(assembly, out List<Type> skipped)` 会把这类类型收集出来，
编辑器启动时逐个记 `DebugLog.Warn`。自检里有一条断言专门盯这个（见下）。

### 可空属性清除与视口叠加

- 检查器对 `Nullable<T>` 属性（如 `Sprite.SourceRectangle`、`Sprite.SizeAbsolute`、
  `ParticleSystem.Position`）在标题行显示与输入框同高的「清除」：写回 `null`，
  而不是 `Rectangle.Empty`/零向量。
- **Inspector 面板增强（2026-12-27）**：向量/尺寸/矩形属性默认紧凑并排（`X[ ] Y[ ] Z[ ]`、`X[ ] Y[ ] W[ ] H[ ]`，共享 `VectorField InlineComponents`，标签实测均分、单分量铺满）；共享 `PropertyGroupRegistry` 支持注册语义属性列表面板（内置「阴影参数」收集 DirectionalLight / Light2D 的 `CastsShadow`、`ShadowStrength`、`ShadowDensity`、`ShadowSoftness`，默认折叠）；资产引用统一走可检索的共享 `AssetReferenceField`（显示名/存储名/提示子串过滤、打开自动聚焦），未标注 `AssetType` 的可写字符串由 `AssetReferenceInference` 按强命名后缀或目录反查识别为资产下拉；资源属性的「编辑/预览」按钮与输入框同高。
- 「视图 → 视口叠加」统一控制六类编辑期叠加（`UiFlags`，默认全关）：
  碰撞体（Box/Circle/Polygon/Loop）、触发器范围、点光/聚光范围、粒子发射器边界、
  非编辑相机视锥、音频监听器位置/朝向。
- 碰撞体叠加以节点 Transform 为位置真相源：轮廓位置 = 节点世界位置 + `Offset`，
  形状参数是 Body 局部像素，**不乘节点 Transform.Scale**（物理不应用节点缩放）；
  拖动节点时轮廓即时跟随，不依赖物理 Step。选中节点橙色、其余青色。
- 光照叠加画点光圆/聚光锥（内/外角），粒子叠加画发射形状（Rect/Ellipse/Ring/Cone），
  监听器画位置与 Forward 箭头。
- **相机取景框只有一套**：仅当选中节点的 `Camera2D` 组件时，由 `CameraGizmo` 绘制
  视口四边形 + 四角手柄 + 中心点 + 构图中线（最终样式）；只选中相机节点时不再额外叠加
  另一套 `DrawCameraFrustumOverlay`，否则两者会重叠。菜单「所有相机视锥」调试开关仍可强制
  显示其它相机的视锥，并跳过当前 CameraGizmo 正在绘制的那台。
- `Canvas` **不再是组件**：它由 `CanvasNode` 在构造期创建并绑定（`node.Canvas`），不进组件注册表、
  不出现在「添加组件」列表、不写进场景文档的组件表。画布配置是 `CanvasNode` 的 `[SceneProperty]`
  （画布空间 / 烘焙宽度 / 烘焙高度 / 图层 / 排序 / 深度 / 可见），在检查器「节点属性」区编辑，
  随 `node.properties` 落盘。节点区块下方提供「画布烘焙预览」：离屏 `BakeToTexture2D` → 临时 PNG → 纹理查看器。
- 旧档迁移（`SceneBuilder.MigrateLegacyCanvasComponent`，幂等）：普通 Node 上的旧 `Canvas` 组件 →
  节点类型升级为 `CanvasNode`、组件属性搬进节点属性、组件条目删除；其它功能节点上的残留直接丢弃并告警。

### 引擎设置面板（EngineGame 级组件检查器）

「运行 → 引擎设置...」打开 `UI/EngineSettingsPanel.cs`：

- 自动枚举 `EngineGame.Components` 中带 `[SceneProperty]` 的组件：场景管理器、物理、音频、
  粒子总系统、输入、脚本、渲染（只读统计）。
- 音频页额外提供「分类音量预听」：选工程音频剪辑，按 SFX/Music/Voice/UI 分类各播一次，
  听到的实际音量 = 剪辑音量 × 分类音量 × 主音量。
- `AudioSource` 组件「方法」面板：试听/停止/暂停/继续。试听会按 `ClipName` 从 Content
  现场注册剪辑（编辑态 Catalog 默认只登记 byte[]），3D 声源把监听器临时移到声源位置；
  `AudioSource.ClipUriResolver` 同时覆盖 F6 的 `PlayOnStart`；音频系统未初始化或剪辑缺失时
  方法面板显示错误，不再静默无声。
- 音频格式：WAV/OGG 走原生/NVorbis；**MP3 SFX 用 SharpDX Media Foundation `AudioDecoder`
  解成 PCM**（MonoGame `SoundEffect.FromStream` 只接受 WAV PCM，直接喂 MP3 会报
  “valid PCM or IEEE Float wave data”）。
- 左侧组件列表、右侧按 `Category` 分组的属性控件；配置写入 `.smgproj` 的
  `EngineSettings`，F5 时写入 `game.json`。
- **编辑态只改草稿，不修改 live 组件**；F6 预览开始时快照编辑态并应用配置，停止后恢复。
- 预览运行中修改会立即应用到当前预览；停止仍恢复编辑态。
- 支持“保存到工程 / 应用工程保存值 / 恢复引擎默认”。
- **渲染管线 → 渲染分辨率（世界层，task-20）**：选择 `原生（跟随窗口，100%）` / `比例缩放（Scale，25%–400%，快捷 50/75/100/150/200%）` /
  `固定高度（FixedHeight，≥180，快捷 360p/540p/720p/1080p）`；实时显示「窗口表面 W×H → 世界渲染 W2×H2（百分比）」。
  只影响世界层离屏 RT（含后处理）；**UI 始终后置叠加、不进入世界 RT、不受渲染分辨率影响**（Player 的 GUI 布局画布=GUI 资产设计尺寸、按 Desktop 呈现缩放到窗口，见 `23-render-resolution.md`）。改动写 `RenderingSettings.Current` 即时生效，
  保存/F5 经 `RenderingSettingsSnapshot.From` 自动写入 `.smgproj.Rendering` / `game.json.rendering`。详见 `23-render-resolution.md`。
- **运行设置面板**（`UI/ProjectSettingsPanel.cs`）：「窗口（初始窗口大小）」只保留窗口标题、`初始窗口宽/高`、允许缩放、垂直同步、全屏、
  全屏硬件切换、图形配置、目标帧率、**适配模式（AdapterMode）**。运行期世界层虚拟分辨率/后备缓冲始终=实际窗口（Player 随拖拽/全屏自动跟随）；
  适配模式下拉框（`LetterBox 保持比例` / `Stretch 拉伸铺满`）用于 **Player 的 GUI 设计画布呈现**（Fit/Stretch）以及 **编辑器/F6 的设计分辨率呈现**，
  世界层在虚拟=窗口下始终铺满。自包含发布/单文件发布下方新增单行说明：输出固定为 `.exe + .gpkg + .spak`，自包含仅把 .NET 运行时写入 `<项目名>.exe`。
  画面清晰度/性能请到「引擎设置 → 渲染管线 → 渲染分辨率」调整。

详见 `18-engine-settings.md`。

### 粒子编辑器面板（M3）

「项目 → 粒子编辑器…」打开 `UI/ParticleEditorPanel.cs`，编辑**当前选中节点**上的 `ParticleSystem`；
「项目 → 新建 → 粒子发射器…」走 `OpenNewEmitter`：确保节点有 `ParticleSystem` 并追加一个空白发射器
（也可以从面板内「+ 空白/添加预设」继续）：

- 发射器列表：空白添加、12 个预设（火焰/烟雾/雨/雪/爆炸/火花/余烬/雾气/星光/彩带/枪口/拖尾）、
  复制、删除、上移/下移；
- 参数：发射率/爆发数/粒子上限、形状与尺寸、方向/散布/速度/重力/阻尼、寿命/尺寸、
  四角颜色、加色混合、旋转、纹理（`assets.json` 资产名下拉）、源区域；
- **图集随机纹理**：「粒子图集（.sepa，随机帧）」下拉 → 自动导入 `.sepa` 的 texture 与全部区域；
  支持重新导入 / 编辑图集；运行时每个新粒子随机取一个区域。手动换纹理会自动退出图集模式。
- 预设：23 个常用效果（火焰/烟雾/爆炸/血液/尘土/水花/气泡/落叶/魔法/治疗/传送门/毒气/烟花…），
  以及选中/全部发射器导出 `.sepps`（默认 `Content/Presets/*.sepps`）、导入替换或追加；
- 组件「方法」面板：`爆发粒子` / `清除粒子` 按钮，直接调用 `ParticleSystem.Burst/Clear`。
- 生命周期曲线：尺寸/速度/旋转三条曲线画布（拖动关键帧、空白双击加帧、逐帧表格、线性/平滑）；
  颜色渐变条（色条下方三角锚点可拖，锚点与色条同属一个命中区，不会被子控件遮挡；
  逐帧颜色与时间仍可在表格精确编辑）；
- **面板内独立预览**：选中发射器克隆进专属 `ParticleSystem`，在 180px 高的 RenderTarget 里
  实时模拟并绘制（`ParticleSystem.UpdatePreview/BurstPreview`，不受场景相机/全局粒子上限影响）；
- 预览控制：暂停/继续（`ParticleSystem.PreviewPaused`，仅编辑态）、单次爆发、清除、重置预览；
  全局 `ParticleWorld` 只读状态 + 跳转引擎设置；
- 缺失纹理就地提示（判据 = `assets.json` 名字，与构建预检同源）。
- **检查器快捷入口**：`ParticleSystem.EmitterData` 的每个元素行除「移除」外有「编辑」按钮，
  直接打开粒子编辑器并选中对应发射器；只读属性（存活粒子/发射器数量/是否有碰撞体）
  在检查器中以**文本**呈现，不再画不可编辑的输入框。

**数据通路**：所有修改写回 `ParticleSystem.EmitterData`（`EditorApp.SetProperty`），
与检查器/撤销栈/场景落盘共用一条通路；运行时发射器由属性 setter 同步，
数量不变时保留粒子缓冲（调参不会清空正在飞的粒子）。

**自检**：`RunParticleSelfCheck`（落盘→装配→纹理/曲线→Burst/Clear）+
第 70 帧粒子面板 8 帧真帧绘制冒烟（选中带 3 帧渐变/曲线的 smoke，断言预览 RT 已建且真的画出了粒子）。
自检里不要在第 50~58 帧增删节点：`ReloadScene` 会冲掉 4.6AN 碰撞探针的运行时组件。

### 「添加组件」菜单：按模块分组 + 搜索

组件总数已达数十个，平铺不可用。菜单按**模块**分组（分组名由 `EditorApp.ModuleGroupNameOf`
从命名空间前缀推导，菜单与自检共用同一份映射），并带搜索框：

```
核心(2) · 渲染(8) · 物理(1) · 音频(2) · 动画(4) · 粒子(1) · 瓦片地图(3) · 触发器(1) · 脚本(1) · GUI(1)
```

> 分组名写错一个字，菜单里就少一整块组件 —— 自检有一条断言检查「九个模块分组都不为空」。

### 自检断言（改接入层必看）

```
[SelfCheck] 组件注册表覆盖 PASS：共 26 个组件类型，9 个模块的必备组件齐全；
            抽象基类未注册；缺无参构造被显式记录 1 个（DerivedNodeTag）
[SelfCheck] 添加组件菜单分组 PASS：渲染8 · 动画4 · 瓦片地图3 · 核心2 · 音频2 · 触发器1 · 粒子1 · 脚本1 · GUI1
```

- 第一条维护一份「必须可添加」的组件清单，并断言**抽象基类未被注册**（`Timer`、`TileMapComponent`
  这类抽象类型若漏进菜单，点一下就会抛异常）；
- `Trigger` 已有 public 无参构造，自检断言它**不再**出现在“缺无参构造”列表；
  M2 后它同时暴露可序列化形状/层/掩码/回调字段。
- **写自检的意义**：这两条断言在落地当天就抓到我两次笔误（把抽象的 `Timer` 当必备组件、
  漏掉具体的 `SecondTimer`/`FrameTimer`）。没有它们，这两个错误会安静地留在代码里。

## 属性值编辑控件（含 `[Flags]` 枚举多选）

检查器三类入口 —— 组件属性、脚本字段、容器元素/嵌套成员 —— 目前仍共用旧分支的
`InspectorPanel.DrawEnumEditor` 做枚举分派；组件属性中已迁移的标量、枚举/Flags、向量、颜色、尺寸、矩形与资产引用
则走上一节所述的 `PropertyFieldHost` / `DrawerRegistry`。下表描述整体支持矩阵（新旧路径覆盖的类型相同）：

| 属性类型 | 控件 |
|---|---|
| `float`/`double`/`int`/`bool`/`string` | Drag / Input / Checkbox |
| `string` + `AssetType != None` | 工程资产下拉（纹理/音频/setmx/Json/Font/Script） |
| 普通枚举 | 单选 Combo |
| **`[Flags]` 枚举** | **弹出多选位列表（逐位 Checkbox）+ 全选/清空** |
| `Vector2/3`·`Color`·`Rectangle`·`Quaternion`·`Size2(F)` | 分量控件（`Quaternion` 仍是 Inspector 专用角度编辑） |
| 容器 / 嵌套 | 递归展开（P2b，旧分支；共享 Drawer 迁移待续） |

### 为什么 `[Flags]` 必须单独一套控件

`Enum.GetName` 对**组合值**返回 `null`。旧实现（单选 Combo）在组合值上回退到下标 0，
于是 `CollisionCategory.Ground | Pickup` 在面板上显示成 `None` —— **显示值与实际值不符**，
用户点开列表选任何一项，其它位就被抹掉。位掩码枚举根本无法用单选表达。

### 元数据层：`StoneEngine.Core.ScenePropertyFlags`

无副作用纯函数，**无图形设备即可自检**（`verify-scene-property-flags`）：

| API | 语义 |
|---|---|
| `IsFlagsEnum(Type)` | 是否 `[Flags]` 标注 |
| `EnumerateFlags(Type)` | 可切换位选项：按值升序、**去重**、**跳过 0 值** |
| `ToBits` / `FromBits` | 枚举 ⇄ `ulong` 位掩码（按底层类型安全截断，不抛异常） |
| `HasFlag` | 当前值是否**完整包含**该选项的位 |
| `ToggleFlag` | **勾选 / 取消**（不是 XOR，见下） |
| `AllFlags` / `ZeroFlags` | 全选（各定义位并集）/ 清空 |
| `DescribeFlags` | 摘要文本（Combo 收起时显示） |

### 两条踩出来的硬规则

**① 切换必须是「勾选/取消」，不能是 XOR。**
单 bit 选项下 XOR 恰好等价于勾选/取消，但**复合选项**（如 `All = 0xFFFF`）不是：
值 `3` 点 All 用 XOR 得 `0xFFFC`（把已勾的低位翻掉了），界面上表现为"全选反而少了两层"。
正确规则：已**完整**包含该选项的全部位 → 清位；否则 → 置位。
（自检抓出来的：`⊕ All → 0xFFFF` 实际得到 `65532`。）

**② 状态判定与显示一律基于位掩码，名字只做展示。**
`CollisionCategory` / `TriggerLayer` 这类枚举有**同值别名**（`Default = Category1`、
`Ground = Category2`…），而 .NET 对同值多别名挑哪个名字由**内部排序**决定 ——
`Enum.GetName(cc, 1)` 给 `Default`，但 `Enum.ToString()` 拆值 1 是 `Category1`、拆值 2 又是 `Ground`。
两条路径名字不同，纯属实现细节。因此：

- 勾选态判定用 `(cur & bits) == bits`，**绝不用名字比较**（自检里也按 `Bits` 查找选项）；
- 选项名统一取 `DescribeFlags`（即 `Enum.ToString()`），保证
  **「选项列表名 == Combo 预览名 == json 落盘字符串」**三者同源 ——
  否则会出现「列表里写 A、存档里存 B」的自相矛盾；
- 实际效果反而更好：16 个碰撞层显示成
  `Category1, Ground, Player, Enemy, Pickup, Trigger, Category7…16, All`，
  语义别名自动优先，比清一色 `Category1..16` 好读。

### 序列化往返（★「能编辑但存不下来」是最糟的结果）

`JsonOptions` 配了 `JsonStringEnumConverter`，枚举以**字符串**落盘；组合值写成
`"Category1, Ground"`，读回走 `ValueToClr` 的 `Enum.Parse` 分支 —— 它支持逗号分隔，
因此**组合值天然往返**。自检对 `All` / `None` / 组合值 / `Category16`（ushort 高位）
逐个断言往返一致，并额外断言「落盘文本 == UI 预览文本」。

### 资源引用下拉 + 「编辑」按钮（可编辑资源的单一判据）

`[SceneProperty(AssetType = …)]` 的 string 属性渲染成资源下拉；**当该资源种类在编辑器内有"可打开且能保存"的
编辑视图时，下拉右侧额外显示「编辑」按钮**，点击直接打开对应编辑面板。

**能力表与路由（`UI/Data/AssetEditorRegistry.cs`，判据单一来源）**：

| 层 | 内容 | 谁来填 |
|---|---|---|
| 能力表 `IsEditable(kind)` | 该种类是否有可编辑并保存的视图（当前：`.anim` / `.asm` / `.setmx` / `.sepa`） | 注册表内静态数据 |
| 路由 `Register(kind, open)` / `TryOpen(kind, uri, out reason)` | 打开动作（面板实例都在 `EditorUi` 上） | `EditorUi` 构造时注入 |
| 按钮显示条件 | `ShouldShowEditButton(kind)` = 有能力 ∧ 已注册 | 两处判据分开是为了"没注册"可诊断而非静默 |

- 纹理 / 音频 / 字体 / Json / Shader **不显示按钮**：只有查看器，或需外部工具编译
  （`.fx` 走 `tools/recompile-shaders.sh`）。新增可编辑资源 = 能力表加一行 + 注册一个动作，**下拉代码不用改**。
  `.sepa` 已接入「图集分割面板」（粒子图集/瓦片集/动画共用）。
- 节点图的资产类参数（`GraphParamKind.Asset`，如状态机节点的「动画剪辑」）走**同一判据**：
  `GraphParamDef.AssetKind` 声明种类 → 面板据此显示按钮。
- `ToAssetKind(ScenePropertyAssetType)` 做属性声明类型 → 目录种类的映射（`Script`/`None` → `Other`，非磁盘资产）。

**编辑保存后如何同步回引用处（无需手动重选）**：所有编辑面板保存后统一调
`EditorApp.NotifyAssetChanged(assetName)` —— ① `IResourceManager.Invalidate`（否则 `Load<byte[]>` 命中旧字节，
这正是"必须重启"的根因）② `RefreshCatalog()` ③ 遍历场景节点**重装所有引用该资产的组件**：
`.anim` ⇒ 重装 `Animator` 的剪辑并保留播放进度/播放态；`.asm` ⇒ 重新 `LoadAsset` 到
`AnimationStateMachineComponent`（黑板按新参数表重置、回到初始状态）。
外部工具改文件也生效：`PollAssetChanges` 轮询 `.anim`/`.asm` 的 mtime，前进即走同一入口。

> ★ 排版：按钮与下拉是**顺序布局**（`Combo` → `SameLine()` → `SmallButton`），且**有按钮时 Combo 必须留出宽度**
> （`SetNextItemWidth(avail - 48)`）——全宽 Combo + `SameLine` 的按钮会被挤出面板。

### 自定义枚举预设（工程级扩展）

枚举自带成员常常不够用：引擎给的是 `Category1..16`，而项目里想说的是「草地 = Category1 | Ground」
这种**业务语义**组合。**项目菜单 → 自定义枚举**面板解决这件事。

**数据流**（与「图层管理」完全对称）：

```
EnumOptionsPanel                         .smgproj
   │ 增 / 删 / 改（同名即重写）              │
   ▼                                      ▼
ScenePropertyFlags 预设注册表  ←──────── CustomEnumOptions
   （Core 静态表，游戏代码也可运行时注册）    （打开工程时 ApplyProjectCustomEnumOptions 重放）
   ▲
   └─ 检查器多选 Combo 里以「预设」分组列出，点击 = 设为该组合
```

**存储**（存**成员名**而非位掩码 —— 可读、可手编、枚举值重定义后仍能按名解析）：

```json
"CustomEnumOptions": {
  "StoneEngine.Physics.CollisionCategory": [
    { "Name": "Grassland", "Members": ["Category1", "Ground"] }
  ]
}
```

**关键约定**：

| 约定 | 理由 |
|---|---|
| 点击预设 = **覆盖**（设为该组合），不是逐位切换 | 「预设」的直觉是一键切过去；若做成切换，结果取决于当前值，用户猜不到。UI 上与「位」分组并列 —— 语义不同，不混排 |
| 同名 = **重写**（保持原位置） | 面板的「编辑」与「输入同名后保存」是同一语义，不需要两套 |
| 作用域 = **工程级** | 与自定义图层一致：随工程走、可提交版本库、可团队共享 |
| 打开工程**先清空再重放** | 注册表是**静态**的，不清会让上一个工程的预设残留（表现为「打开 B 工程却看到 A 的预设」）。预设没有"内置部分"可叠加，清空是安全的 |
| 只暴露 `[Flags]` 枚举 | 只有位掩码才谈得上"组合模式"。Core 层不设限（非 Flags 也能注册），这是编辑器 UI 的选择 |
| 成员名解析失败 ⇒ 跳过该成员，不作废整条 | 枚举改版后旧工程仍能加载，只丢一条并告警 |

**面板数据源**只列「编辑得到的」枚举类型（注册表里组件属性实际用到的 `[Flags]` 枚举 + 已有预设提到的类型），
不遍历全程序集 —— 后者有几百个无关类型。选中类型默认落到**已有预设**的那个，打开面板即可见自己定义的内容。

成员列表**限高滚动**并显示位掩码（`Ground 0x0002`）：16 层这类长列表会把面板撑满屏，
而位掩码能消除「值 2 为什么显示成 Ground 而不是 Category2」的困惑（同值别名的既有现象，见上一节）。

预设行**整行可点**：点击即把该预设的名称 + 位勾选**一键载入下方表单**进入编辑态，
正在编辑的那条会高亮（明确"表单里现在是哪一条"）；载入后改名再保存 = **重命名**
（保存时先移除旧名那条）。删除按钮放在行尾，不与"点击载入"的热区重叠。

### 自检与截帧

- `verify-scene-property-flags`（**76 条断言**，无需图形设备）：判定 → 选项枚举（去重/别名/跳 0）
  → 位转换（ushort 无符号高位）→ 位切换 → 全选/清空 → 摘要 → 序列化往返 →
  端到端（探针组件 `[SceneProperty]` 属性落盘读回）→ **自定义预设注册/重写/按名读盘/隔离/清空**。
- 编辑器自检侧有集成断言：`RigidBody2D` 的 flags 属性被识别为位掩码枚举且可写，
  组合值预览必须含两个位名且不得退化成 `None`；自定义预设的「注册 → 同步工程 → 清除 → 重放还原」往返。
- 截帧拍 Combo 的**预览文本**即有效证据 —— 已验证显示 `Ground, Pickup`（而非退化成 `None`）。
- ⚠️ **程序化 `OpenPopup` 打开 `BeginCombo` 的内部弹窗**（id = `PushID(label)` 下的
  `##ComboPopup`）在本环境**无法**绘出列表：Combo 箭头呈"已打开"高亮、预览文本正确，
  但列表窗口不出现在截帧里。试过 `NoOpenOverExistingPopup`、让出 popup 层、`SetScrollHereY`，均无效
  —— 相关钩子（`ForceFlagsComboOpen`）已移除，**不要为它再写钩子**。
  列表内容的正确性交给纯函数断言（`EnumerateFlags` 的项数/位掩码/勾选态逻辑）。

### 截帧取证清单（★ 拍面板内 UI 前逐条过一遍）

自检**没有真实鼠标**、**没有用户点击**，很多常规假设在这里不成立。踩过的四条：

1. **面板要先可见**。4.6W 为「视口独占」把面板全部隐藏且不恢复 —— 挂在面板上的 UI 那帧根本不绘制。
   取证时显式 `Flags.ShowXxx = true` 恢复它（面板停靠右侧，与画面中部的视口中心区不重叠，阶段 D 断言不受影响）。
2. **被停靠成标签页的窗口拍不到内容**。`ViewportPanel` 在自检里**每帧** `SetNextWindowFocus()`
   （为「截帧能拍到视口」而设），且同一个 dock 节点只能选一个标签 —— 若目标面板被自动停靠到视口节点，
   截帧只会拍到视口那一页，且抢不回来。解法：目标面板在 `IsSelfCheck` 分支里
   `SetNextWindowDockID(0, ImGuiCond.Always)` + `SetNextWindowPos(...)` 强制浮动到固定位置。
3. **两个"点击才出现"的浮层截不下同一帧**。`ForceAddComponentPopupOnce` 在自检环境（鼠标未移动）
   会把「添加组件」弹窗定位到**左上角**，正好压住浮动在那里的面板。取证时要让位（本轮置 false），
   一次只验一个。
4. **`Selectable` 用显式正宽度，别用负宽度**。`size.x = -N`（"剩余宽度减 N"）的语义依赖 ImGui 的边界处理，
   实测在自检布局下会算出异常宽度、把整行**连同后面 `SameLine` 的按钮一起画废**（截帧里整行消失）。
   改用 `GetContentRegionAvail().X - 按钮宽` 并加下限，稳定可预期。

另外：把 `ImGui.GetIO().MousePos` 挪出屏幕（自检分支内），避免指针"停"在某一行上触发 hover/active 的渲染分支。

## UI 排版与字形约定（★ 新面板必读）

### 字形：字体图集覆盖范围有限，越界字符会变成 `?`

字体图集由 `ImGuiSystem` 用 ImGui 的 `GetGlyphRangesChineseFull()` 构建，只覆盖这几段：

```
0x0020-0x00FF  拉丁 + Latin-1 补充        0x3000-0x30FF  CJK 标点 + 假名
0x2000-0x206F  通用标点                   0x31F0-0x31FF  假名扩展
0xFF00-0xFFEF  全角字符                   0x4E00-0x9FAF  CJK 汉字
```

⇒ 下列字符**会渲染成豆腐块 `?`**，禁止写进 UI 字符串：

| 区块 | 例子 | 曾经踩过的位置 |
|---|---|---|
| 几何图形 `U+25A0-25FF` | `▣ ▸ ◀ ▶ ● ◆ ▲ ■` | 场景/层级面板的场景树标记、状态栏」播放中」、未保存标记 |
| 箭头 `U+2190-21FF` | `← ↑ → ↓` | 排序按钮 `↑`/`↓` |
| 杂项符号 `U+2600-27BF` | `⚠ ★ ✓ ✔` | 告警前缀 `⚠` |
| emoji | 😀 等 | — |

**安全替代**：`•`(U+2022) `·`(U+00B7) `×`(U+00D7) `« »`(U+00AB/BB) `‹ ›`(U+2039/3A) `—`(U+2014)
`！`(U+FF01)；或直接用中文 / ASCII。
安全符号集中在 `UI/EditorGlyphs.cs`（含上述范围的完整说明）。

> 顺带一提：**控制台面板里的日志文本用的是同一个字体图集** —— 往 `Console.WriteLine` 写 `→`
> 之类字符也会在控制台面板显示成 `?`。引擎里既有日志有不少这种写法，属于既有问题。

### 排版：用 `BeginTable` 的列，不要用 `SameLine`/`Indent` 手工对位

场景面板第一版用 `SameLine()` + `Indent(260f)` 手工把「名称 / 顺序 / 清屏色 / 路径 / 当前编辑」
排到一行，结果是多列互相叠、行高错乱。**多列内容一律用表格列**：

```csharp
if (ImGui.BeginTable("##scenetable", 5, ImGuiTableFlags.RowBg | ImGuiTableFlags.Borders))
{
    ImGui.TableSetupColumn("场景", ImGuiTableColumnFlags.WidthStretch, 1.8f);
    ImGui.TableSetupColumn("启用", ImGuiTableColumnFlags.WidthFixed, 48f);
    // …
    ImGui.TableHeadersRow();
    foreach (var node in …) { ImGui.TableNextRow(); ImGui.TableSetColumnIndex(0); … }
    ImGui.EndTable();   // 必须放 finally
}
```

- 行内需要「一个控件 + 说明文字」时才用 `SameLine()`（如清屏色的色块 + 「继承」勾选）。
- 需要禁用的按钮：`BeginDisabled()` **包住按钮本身**（不是按钮之后），`EndDisabled()` 与之成对。
- 路径等长文本放 **tooltip**，不要塞进行里 —— 否则列宽被撑爆。
- `BeginTable` / `EndTable` 与 `Begin` / `End` 同样是配对关系，异常也要 `finally` 收尾
  （否则 cimgui `Missing EndTable()` 断言崩溃）。

### ★★★ `BeginChild` 必须无条件配对 `EndChild`（2026-10-10 真机崩溃修复）

imgui.h 明载：**"Always call a matching EndChild() for each BeginChild() call, regardless of its return value"**
——返回值只用来决定"要不要提交内容"，**绝不能**用来决定"要不要 EndChild"。

```csharp
// ✗ 错：子区域被完全裁切（BeginChild 返回 false）时漏掉 EndChild
if (ImGui.BeginChild("##pane", size)) { …内容…; ImGui.EndChild(); }

// ✓ 对：配对无条件，内容按可见性跳过
bool visible = ImGui.BeginChild("##pane", size);
if (visible) { …内容… }
ImGui.EndChild();
```

漏配对的后果：父窗口 `End()` 立即撞 `cimgui.cpp: (g.WithinEndChild) && "Must call EndChild() and not End()!"`，
弹出 VC++ 运行时断言框**阻塞渲染线程**（用户感知=崩溃）。触发前提是**子区域被完全裁切**，很常见：
窗口失焦/最小化、面板被压矮使内容落到折叠线以下、长列表滚出可视区。

其他两种等价安全写法：`ContentPanel.BeginChildPane`（`try { body(); } finally { EndChild(); }`）、
`InspectorPanel`（`if (!BeginChild(...)) { EndChild(); return; } try { … } finally { EndChild(); }`）。

**守卫判据**：`grep -rn "if (.*BeginChild" src/Editor/StoneEngine.Editor/` 必须为 **0**。

四条踩过坑的具体规则：

| 症状 | 正确做法 |
|---|---|
| 选中行的高亮被列边界**硬切断**，看着像渲染坏了 | 选中态不要用 `Selectable(label, selected:true)`（它只在自己那一列内填充）；改为 `TableNextRow()` 后调 `TableSetBgColor(ImGuiTableBgTarget.RowBg0, ImGui.GetColorU32(ImGuiCol.HeaderActive, 0.45f))` 给**整行**上色，`Selectable` 传 `false` 只保留 hover/点击反馈 |
| 斑马纹下**行高高低不齐**（纯文本行矮、带按钮行高） | 行内按钮用 `SmallButton`，并给所有行设统一下限：`TableNextRow(ImGuiTableRowFlags.None, 28f)` |
| 工具栏的统计文字紧贴按钮，被误读成第 4 个按钮 | 统计/说明文字**另起一行**，不要 `SameLine()` 跟在按钮后 |
| 根节点没有该列控件时连排三个 `—`，像渲染故障 | 不适用的单元格**留空**（直接 return，不画任何东西），让信息集中在真正有内容的列 |

另外，状态后缀（「当前编辑」「文件缺失」「已禁用」）应作为**独立的暗色文本**跟在 `Selectable` 之后
（`SameLine()` + `TextDisabled`/`TextColored`），不要拼进 `Selectable` 的 label —— 否则点击区被撑得很长、
高亮也覆盖到状态文字上。

### 验证排版必须靠截帧看图

`--selfcheck --smoke=90` 会在第 30 帧把整屏截到 `%TEMP%\stone_editor_capture.png`。
自检收尾刻意保留「根 + 2 子场景」的多场景工作区（并收起欢迎浮窗以免遮挡），
使截图能同时覆盖场景面板各列控件、层级面板场景列表、检查器与状态栏 —— **只覆盖一行的面板看不出布局问题**。
截图是 1600×900 原始分辨率，需要细看某个面板时按区域裁切放大即可。

## 多场景 / 子场景（组合场景）

编辑器持有 **`SceneWorkspace`**（引擎侧 `StoneEngine.SceneAssets`）而不是单一文档 ——
打开一个 `.scene.json` 会按其 `SubScenes` 引用递归装载成整棵组合场景树。
详见 [16-scene-graph.md](16-scene-graph.md)，编辑器的关键约定是：

| 约定 | 说明 |
|---|---|
| `Document` 是**活动场景**的别名 | `EditorApp.Document => Workspace.ActiveNode.Document`；检查器/命令栈只认活动文档 |
| 选中节点会自动切换活动场景 | `SelectNode` 反查节点所属场景并设为活动 —— 保持「选中节点 ∈ 活动场景」不变量 |
| 只有**根**编辑场景持有自由相机 | `new EditorScene(..., createFreeCamera: node.IsRoot)`；子场景 `EditorScene == null` 且 `DeclaresMainCamera == false`，否则多个 100000 优先级相机会争抢渲染 |
| 视口/叠层/Gizmo 的相机取自根编辑场景 | `EditScene.EditorCamera`；跨场景拾取用 `ScenePicker.PickAll(编辑场景列表, 相机, 屏幕坐标, 方向)`（`Pick` 取排序后首项；场景传入顺序不再决定优先级，见 [40](40-editor-selection-order-penetration.md)） |
| 装配与运行时同源 | `ReloadScene` 用 `SceneGraphAssembler`（不过传入的是 `EditorScene` 工厂），Play 也用同一个类 |
| Play 前深克隆整张图 | `CloneGraph` 连 `SceneSubSceneRef` 一起克隆，运行期改动不回写编辑文档 |

层级面板上半部是场景列表（点切换活动场景，标注 未落盘/文件缺失/已禁用/脏 `*`），
下半部是活动场景的节点树。

**场景面板**（`UI/ScenePanel.cs`，视图 → 场景（组合场景管理））是场景关系的管理入口：

| 操作 | 说明 |
|---|---|
| 新建子场景… | 新建空场景文件并挂为当前活动场景的子场景（**不**自动挂 `MainCameraNode` —— 子场景不参与主相机选举） |
| 添加已有场景… | 把已存在的 `.scene.json` 挂为子场景（同一文件可被多处引用，各处为独立实例） |
| 上移 / 下移 | 兄弟间调整装配顺序，并把 Order 重写为 0/10/20…（首/末位按钮自动禁用） |
| 移除引用 | 只移除父场景里的引用，**不删磁盘文件**；根场景不可移除 |
| 启用勾选框 | 连同整棵子树不参与装配（编辑与运行都不加载），节点仍在图里可恢复 |
| 清屏色 | 见下方「清屏色三态」；列头有 tooltip 说明解析规则 |

布局用 5 列表格（场景 / 启用 / 顺序 / 清屏色 / 操作），路径与 Order 数值放 tooltip：

- **当前编辑**用整行背景高亮表达（不是 Selectable 的选中态 —— 那会被列边界切断）；
- 根场景的 启用/顺序/操作 三列**留空**（它没有这些控件）；
- 首/末位的「上移 / 下移」自动置灰。

### 场景右键菜单（场景面板 + 层级面板共用同一份）

`SceneContextMenu` 是**唯一**的菜单定义，**两个面板都调它** —— 各写一半正是"改了 A 面板忘了 B"的成因：

| 分组 | 菜单项 |
|---|---|
| 焦点 | 设为当前编辑（已是当前编辑时显示禁用项） |
| 装配 | 在此场景下新建子场景… / 在此场景下添加已有场景… |
| 标识 | 重命名… / 冻结·解冻 / 属性… |
| 装配状态 | 启用·禁用 / 上移装配顺序 / 下移装配顺序（子场景专属，根场景禁用） |
| 磁盘 | 保存 / 另存为… |
| 引用 | 移除引用（不删文件） |

弹窗（重命名 / 属性）由 `EditorUi` 在 Draw **末尾**、于**面板级 ID 栈**统一 `OpenPopup` ——
菜单项只往 `EditorApp.PendingRenameScene` 之类的字段写"目标 + 打开请求"。两个原因：

- 行内 `OpenPopup` 的 id 落在**行**的 ID 栈里，与面板级 `BeginPopup` 对不上 ⇒ 弹窗根本出不来；
- 若每帧 `OpenPopup`，"点外部关闭"会失效（下一帧又被打开）⇒ 用**一次性请求标志**。

**属性弹窗**涵盖：只读信息（层级 / 文件 / 文档名 / 格式版本 / 子场景引用数 / Order / 启用）
+ 装载后冻结 + 启用物理（仅根场景）+ 清屏色（带继承语义，复用面板列的 `NextClearColorForInheritToggle`）。

三个实现要点：

1. **`BeginPopupContextItem` 挂在名字列的 `Selectable` 上**，不是整行 —— 它用"上一个 item"的矩形，
   且**不产生 item**，所以后面的 `SameLine` 状态文本（「当前编辑」「文件缺失」）仍接在 Selectable 之后，不会错位。
2. **弹窗延迟一帧、在面板级 ID 栈打开**：行内直接 `OpenPopup` 的话 popup 的 id 落在"行"的 ID 栈里，
   而面板级 `BeginPopup` 用的是面板 ID 栈 —— 两者对不上，弹窗根本打不开；在行内画 popup 又会在行滚出视野时消失。
3. **`SaveSceneAs(target)` 加了可选参数**：原来只存"当前活动场景"，从右键菜单调用得先切活动场景（副作用）
   —— 改为显式传目标行。

**重命名**（`EditorApp.RenameScene`）做四件事：

| 步骤 | 说明 |
|---|---|
| 显示名 | ★ **两个来源都要写**：子场景读父文档的**引用别名**（`SceneSubSceneRef.Name`），根场景读文档 `Name` —— 只写一个，面板上的名字不变 |
| 文件 | 同目录改名为 `<新名>.scene.json` |
| 引用 | 复用 `SaveNodeAs` 的相对路径改写 |
| 旧文件 | **仅在没有其它场景引用它时才删** —— 同一 `.scene.json` 可被多处引用，而 `SaveNodeAs` 只改写"被改名节点自己那条父引用"，其余引用者仍指向旧文件 |

**场景冻结 = 引擎既有能力，直接作用于运行实例**（不是文档标记）

冻结/解冻有大量既有用途（暂停菜单、背景场景…），所以菜单项**直接找到运行中的 `Scene` 实例
调 `Freeze()` / `Unfreeze()`**，**立即生效**：不参与 Update，但仍参与显示，递归到子场景。

关键在"怎么找到运行实例"。Play 装载是
`CloneGraph(Workspace.Graph)` → `SceneGraphAssembler.Build(...)` → `Scenes.Change(build.Root)`，
**深克隆后另建实例树**，所以编辑器里的 `SceneGraphNode` 与运行时场景不是同一批对象：

```
编辑器 SceneGraphNode ──(文档 Guid 对齐)──▶ 克隆图节点 ──FindScene()──▶ 运行时 Scene
```

`SceneGraphBuildResult.FindScene(node)` 本来就提供"图节点 → 场景实例"的映射，只是 `StartPlay` 过去
把 `build` 当局部变量丢掉了。现在 `EditorApp` 保存 `_playBuild` + `_playGraph`（`StopPlay` 清空），
`FindLiveScene(node)` 按 `Document.Guid` 完成两套节点的对齐。

非播放模式没有运行实例 ⇒ 菜单项置灰并标注「仅播放中」，**不引入任何"文档标记 / 重载后才生效"的中间状态**。

> ⚠️ **这里踩过一次大坑**：最初把它做成 `SceneDocument.Frozen`（写盘 + 装载时施加），
> 于是"冻结"变成"要重启/重载才生效"，而且为了绕过 `DoInitialize` 与 `SceneManager.SwitchTo`
> 的两次 `SetState(Active)` 覆盖，还加了一堆 `StartFrozen` / `ApplyStartFrozen` / `_unfrozenByUser`
> 补丁 —— **把引擎既有能力包装成了一个新机制**。全部拆掉，改为直接调用运行实例。

自检 `verify-scene-frozen`：直接 `Freeze()` 探针场景 → 立即不再 Active、仍参与显示、递归子场景、可解冻
（用 `ForceSceneInitialize` 反射绕开依赖窗口的 `Scenes.Change`）。

### 「添加节点」对话框（节点类型 + 名称）

层级面板的「+ 新建节点」按钮与节点右键「新建节点」、默认视口右键的「添加节点 / 添加子节点」先弹出菜单：
`2D` 几何预设、`普通节点`、`更多节点类型…`；只有「更多节点类型…」才打开 `NodeCreateDialog`
（普通 ImGui 窗口，**不阻塞引擎 Update/Draw**）：

- **节点类型**：引擎当前可创建的 `Node` 派生类（`Node`（普通节点）、`TileMap`…），数据源
  `SceneBuilder.EnumerateNodeTypes()`；重名/全名靠 tooltip 区分。
- **名称**：留空则用类型短名（普通节点为 `Node`）。

### 2D 几何节点预设

- 入口：层级面板「+ 新建节点」/ 节点右键「新建节点 → 2D」；默认视口空白右键「添加节点 → 2D」、选中节点右键「添加子节点 → 2D」。
- 预设（8 种）：圆形（128×128）、椭圆（160×96）、三角形（144×128）、矩形（160×96）、正方形（112×112）、
  圆角矩形（160×96）、菱形（120×120）、线段（192×16）。
- **不新增引擎节点/组件类型**：每个预设落成普通 `Node` + `Transform` + 现有 `Sprite`。
  形状是编辑器首次使用时生成的白色透明 PNG，存于 `Content/EngineContent/Shapes/<key>.png`
  （资源键 `EngineContent/Shapes/<key>`）；贴图按逻辑尺寸的 **8×** 生成（圆 1024×1024、菱形 960×960、
  线段 1536×128 等），`Sprite.SizeMode=Absolute` 锁住原逻辑尺寸（圆 128×128、菱形 120×120…），
  `Sprite.TextureFilter=Linear` 用双线性过滤放大。`Sprite.TextureName` 指向该资源，默认着色浅蓝 (138,198,255)。
  用户可在 Sprite 检查器继续改颜色、缩放、旋转、排序与「纹理过滤」；同名节点自动追加序号。
- 选中框与拾取统一用 `Sprite.LocalDrawSize`（Absolute/Relative 取逻辑尺寸，None 取源尺寸）再乘
  `Sprite.WorldScale`（含 Transform 与 Sprite.Scale），不再用 `SourceSize`（贴图原始尺寸）——
  否则 8× 贴图会把选中框/拾取范围放大 8 倍，与画面不匹配。
  **2026-12-27 起**：`LocalDrawSize × WorldScale` 的矩形再按 `Pivot`/`Sprite.Position`/`Sprite.Rotation` 与
  节点世界旋转/缩放变换四角，取世界 **AABB**（`NodeWorldBounds`）；节点旋转时选中框/拾取范围随之变化，详见
  [41-editor-rotated-node-aabb.md](41-editor-rotated-node-aabb.md)。
- **旧几何节点迁移**：早期 1× 贴图 + `SizeMode=None` + 默认 PointClamp 放大到数倍会出现大块阶梯。
  `ReloadScene` 装配前会识别 `TextureName=EngineContent/Shapes/<preset>` 的 Sprite：缺失时补
  `TextureFilter=Linear`；`SizeMode=None` 时改为 `Absolute` + 原逻辑尺寸（显式其他模式不覆盖），
  并把旧 1× PNG 重生成成 8×（只命中旧尺寸，不覆盖自定义尺寸贴图）；迁移会标脏场景，保存/F5 后持久化。
- 保存/重开/构建都沿用现有 Sprite 资产管线（形状资源随工程 Content 走资产清单/构建引用扫描），
  不依赖仅存在于内存的 Sprite 预设纹理。源文件：`Scenes/GeometryNodePresets.cs`、
  `EditorApp.GeometryNodes.cs`、`UI/NodeAddMenu.cs`；ConsoleVerify 回归 `GEOMETRYNODES_ALL_PASS`（GN01–GN08）。

### 节点剪贴板与默认视口右键菜单

- 「更多节点类型…」仍打开原 `NodeCreateDialog`；默认视口右键菜单只在 `Scene` 作用域打开
  （GUI 控件编辑、画布内容编辑、瓦片编辑、运行/构建中不打开；这些作用域有自己的右键菜单或不应编辑）。
- **无选中节点**（或选中 Guid 已失效）：`添加节点 → 2D / 普通节点 / 更多节点类型…`、`粘贴到根节点`、
  `视口放大 10%`（×1.1）、`视口缩小 10%`（×0.9）、`重置视口缩放（100%）`。
  缩放与滚轮同一套口径：保持相机中心、夹到 0.05–32、调用 `MarkCameraDirty` 标脏相机所属场景，不入撤销栈。
- **选中节点**：`添加子节点 → 2D / 普通节点 / 更多节点类型…`、`复制`、`原地复制`、`粘贴`、`剪切`、
  `聚焦到节点 F`、`删除节点 Del`。`添加子节点` 的几何落点取右键世界坐标换算到父节点本地坐标。
- 节点剪贴板是进程内子树深拷贝快照：`复制` 只入剪贴板；`原地复制` 与原件同级紧跟、保持相同本地变换、
  整棵子树重新分配 Guid；`粘贴` 在有选中时作为其最后一个子节点，无选中时到根，并相对快照偏移 (24,24)；
  `剪切` = 复制 + 删除（沿用原有引用确认/清理）。数据结构变更均走 `DocSnapshotCommand`：一步撤销/重做。
  新 Guid 同时重映射子树内部的 `ReferenceNodeGuid` / `ReferenceAttachTo`；名字冲突自动追加序号。
- 源文件：`EditorApp.NodeClipboard.cs`、`EditorApp.ViewportOps.cs`、`UI/SceneViewportContextMenu.cs`、
  `UI/ViewportPanel.cs`、`UI/HierarchyPanel.cs`。取证：`--panel=viewport-menu`（空选中）或
  `--panel=viewport-node-menu --select=<节点名>`，配合 `--capture=window:<png>`。

**类型如何落进文档并还原**：

```
对话框选类型 ──▶ SceneNodeData.NodeType（全名，null = 普通 Node）
                        │
                        ▼
        SceneBuilder.CreateNodeFor：Activator.CreateInstance(type, guid)
        （回退无参构造；未知类型 / 创建失败 ⇒ 回退普通 Node + 告警，不让整棵场景装载失败）
```

这条与 `TileMap` 自己的注释是同一套约定 —— 它提供 `(Guid)` 构造就是为了"按类型 + 稳定身份重建实体"，
只是场景资产装载器以前没用上（`BuildNode` 硬编码 `new Node(...)`，所以 TileMap 节点根本无法表达）。

★ **候选列表与装载器判定同源**（都走 `ResolveNodeType` / `IsCreatableNodeType`：Node 派生 + 非抽象 +
有 `(Guid)` 或无参构造），避免"对话框能选、装载却回退成普通 Node"。

> ⚠️ **枚举前必须先把程序集加载齐**（`EnsureEngineAssembliesLoaded`）。
> `AppDomain.GetAssemblies()` **只返回已加载**的程序集 —— 模块哪怕被编译期引用，只要还没有代码触及它的类型，
> 就不会出现在列表里。实测：Scaffold / 编辑器都引用了 `StoneEngine.Tilemap`，但候选列表里**没有 `TileMap`**
> （"列不出引擎节点类"的直接原因）。修法是按 `BaseDirectory` 的 `StoneEngine*.dll` 逐个 `Assembly.Load`
> （按标识去重、失败跳过）。

自检 `verify-node-types`（10 条）：候选含 Node/TileMap、解析（含拒绝 `System.String`）、
按 `(Guid)` 实例化且 Guid 一致、`NodeType` 文档往返 + 旧文件兼容。

★ **节点类型的"必备组件"要一并写进文档**（判据 = `[RequiredComponent(TargetNodeType = 节点类型)]`）：

```
对话框选类型 ──▶ AddNode
                   ├─ Transform（"所有节点必需"，节点构造期单独处理）
                   └─ Registry.RequiredComponentKeysForNodeType(类型)   ← 特性扫描，不硬编码类型名
                        └─ 如 TileMap ⇒ TileMapRenderer 一并写进 .scene.json
```

为什么必须写进文档：这些组件平时只在运行时由节点的 `Initialize()` 挂上，而**检查器遍历的是文档的组件列表**
（`node.Components`）⇒ 不写就表现为"组件明明在跑，检查器里却看不到、也改不了"。
反过来，写进文档后节点的 `Initialize()` 必须**幂等**（已存在则复用），否则会撞
`[UniqueComponent]` 的唯一约束异常 —— `TileMap.Initialize()` 已按此修正。
对话框把这份清单显示成"该节点会自动附带组件：…"（与 `AddNode` 消费同一判据，不会"提示里有、实际没加"）。
自检 **4.6AJ**：候选同源 + 必备组件落文档 + 属性可写 + 不可删除 + 实况 `Renderer` 非空。

★★ **节点自身也能有可检查属性**（检查器「节点属性」区块）：

```
SceneNodeData.Properties ──▶ 节点类型上的 [SceneProperty]
        │                          │
        │  （与组件属性同构的 JSON 袋） │  检查器「节点属性」区按同一套渲染器画行控件
        ▼                          ▼
SceneBuilder.ApplyProperties(node, …)   EditorApp.ResolvePropertyHostType / FindLivePropertyHost
```

- **类型键 = 节点类型全名**（普通节点用 `Node` 的全名）。不另造哨兵键的原因：`Node` 派生类型
  **不可能**同时是 `IComponent`，所以与组件注册键**天然不冲突**；而且
  `[SceneAction]`/`[SceneMethod]` 的分派键（`SceneActionRegistry`）也正好是同一个类型全名。
- 读写通路只有一处分流：`FindComponentData` 在"键 = 节点类型全名"时返回一个
  **合成宿主**（`Properties` 直接指向 `node.Properties`），于是 `GetProperty` / `SetProperties` /
  `ApplyPropertySilent` / 撤销 / 落盘**全部复用**，`ApplyPropertySilent` 的"按 propName 精确重绑"
  分支同样对节点属性生效（如 TileMap 改「地图数据」即时 `SetData`）。
- ★ **设计原则**：**节点自己的属性长在节点上**。把"地图数据"这类节点固有属性塞进某个组件，
  会让节点语义下沉到组件 —— 这是明确要避免的。绝大多数节点没有可编辑属性，是因为基类
  `Node` 本身没有（而非"节点不能有属性"）；`TileMap` 这类**特殊节点**（对标 Godot 的专用节点）
  会比普通节点复杂得多，它还要打通通用网格编辑 / 在线编辑瓦片。
- 落盘：`SceneNodeData.Properties`（与 `SceneComponentData.Properties` 同构，JSON 直通）。
  旧档没有该字段 ⇒ 读入空表，**零迁移**。自检 4.6AJ 覆盖"写→读→落盘往返→实况生效"。

### 瓦片地图在线编辑（TileMap 特殊节点，2026-10-11）

TileMap 的"特殊"不只是属性：它还要**在场景视口里就地编辑瓦片**。编辑器侧的骨架：

```
节点/资源两条入口 ──▶ EditorApp.EnterTileEditMode(nodeGuid)
                        ├─ TilemapEditSession（工具语义：画笔/橡皮/矩形/直线/油漆桶/吸管）
                        ├─ TilemapPaintController（输入，Ticking 里最后消费左/右键）
                        ├─ TilemapOverlay（视口网格 + 悬停/笔刷投射，World 空间）
                        └─ TilemapPanel（浮动面板：工具/图层/瓦片集调色板/动作）
                               └─ TilemapAssetWriter（前置检查 + 原子写回 .setmx）
```

- **撤销**：一次笔画 = **一条** `TileEditCommand`（只写实况 `TileMap`，**不重建场景**）⇒ `Ctrl+Z` 精确回退，
  与既有 `DocSnapshotCommand`（整档快照 + 重建）并存互不干扰。
- **未保存改动**：`TileEditJournal` 按节点 Guid 记脏格；**每帧只做"实况实例引用比较"**，
  实例一变（ReloadScene / 进 Play / 冻结解冻）就重放 ⇒ 编辑不因场景重建丢失。保存成功后清空。
- **输入优先级**：`Ticking` 顺序 `ApplyInputRouting → 视口 → Gizmo → 瓦片控制器`；
  瓦片模式下**视口跳过左键拾取**、**Gizmo 整块跳过 Update**（手柄仍画但不可拖），中键平移/滚轮缩放保留。
  判据单一来源 = `EditorApp.TileEditMode`。
- ★ **自检取证的教训**：ImGui 的**UI 帧与 Ticking 帧并不同步**（UI 帧明显滞后），
  所以"按 Ticking 帧计时"的冒烟会在截图前就收尾（实测面板只被绘制 3 次）。
  凡"要在截帧里看到"的面板，一律**按 UI 帧计数**收尾（`EditorUi` 里的 `_smokeXxxFramesLeft` 模式），
  并在自检期 `SetNextWindowPos/Size(..., Always) + SetNextWindowFocus()`（否则被同区域浮窗盖住）。
- ★ 探针节点若被移到别处，**别让它保持选中**：视口中心区的 Gizmo 像素会随之消失，
  「视口中心区非黑」会从 1117 掉到 954（阈值 1000）而假失败。

自检 **4.6AK**：造真实 `.setmx` → 建节点并绑定（节点属性通路）→ 进模式 → 绘制 → 撤销/重做 →
**保存写回并读回字节验证** → `ReloadScene` 后未保存改动仍在（日志回放）→ 放弃改动回到资产原样 →
**整张地图可点选**（拾取包围盒，见下）。

### 视口拾取：没有 Sprite 的节点（TileMap）怎么选

`ScenePicker` 原来只有两条判据：① 有 `Sprite` ⇒ 用 Sprite 世界矩形；② 否则 ⇒ "到 Transform 世界坐标 ≤ 10 屏幕像素"。
于是 `TileMap` 这种**没有 Sprite 但视觉上占一大片**的节点，必须精确点中原点附近才能选中（用户实测反馈"选中困难"）。

修法：引擎侧新增 **`StoneEngine.Core.IWorldBoundsProvider`**（`TileMap` 实现），返回**节点本地空间**包围盒
（含 `TileMapRenderer.Position`、图层偏移、居中参考；**不含**节点世界位置/缩放 —— 调用方按 Transform 换算，
与 Sprite 的既有判据同一套语义）。`ScenePicker` 与 `EditorOverlay.DrawSelection` 共用它 ⇒ 拾取范围与选中框一致。

⚠ 曾经的写法错误：早期版本返回的是"世界包围盒"，而调用方又叠了一次节点世界位置 ⇒ **位置被算了两遍**，
地图内的点全部不命中（自检 4.6AK 的拾取断言当场抓住）。

### 面板排版、网格与取证（用户反馈后修正）

- **排版铁律**（窄面板/停靠到侧栏也不重叠）：**标签在上、控件在下**（`TextDisabled(标签)` + `SetNextItemWidth(-1)`），
  不用 ImGui 默认的"标签在右"；按钮**成组等宽**（按可用宽度算）；列表放进**定高子窗口**；
  整块内容包在**可滚动子窗口**里。面板**允许停靠**（不再 `NoDocking`）。
- **网格分两层，互不干扰**：
  - **背景参考网格**（`EditorOverlay.DrawGrid`，128px 自适应）：视图菜单「显示背景网格」+「网格颜色」（预设/自定义）；
    **瓦片编辑模式下自动隐藏**（否则两种网格叠在一起视觉全乱）；
  - **瓦片编辑网格**（`TilemapOverlay`）：贴合瓦片格子，由面板/视图菜单的「显示瓦片编辑网格」**独立**控制。
- ★ **自检取证的坑**：瓦片模式会隐藏背景网格 ⇒「视口中心区非黑」从 1117 掉到约 200。
  默认回归因此在 4.6AK 结束时**立刻退出瓦片模式**，面板/叠加层的真帧绘制冒烟**由 `onCaptured` 标志驱动**
  （等截帧统计完成后再开）—— 不要"猜帧号"：UI/渲染帧与 Ticking 帧并不同步，实测猜帧号必然踩中。
  需要把面板拍进截帧时用 **`--selfcheck --smoke=90 --tile-shot`**（该模式按模式给更低但明确记录的下限）。

### 清屏色三态（★ 把「这个复选框在干嘛」写进行里）

`SceneDocument.ClearColor` 是**可空**的：`null` = 本场景不指定、让上层决定。
运行时沿子场景链取**最深**的显式值（都没有则黑）。

| 行内呈现 | 含义 |
|---|---|
| 色块可编辑 + `不指定`（未勾） + `#rrggbb` | （**根场景**）本场景显式指定；根没有上层，所以开关叫「不指定」而不是「继承上层」 |
| 色块可编辑 + `继承上层`（未勾） + `#rrggbb` | 子场景显式指定自己的清屏色 |
| 色块**只读预览** + `继承上层`（勾） + `来自上层 #rrggbb` | 子场景不指定，沿用上层 |
| 色块只读预览 + `继承上层`（勾） + `终为黑` / `默认黑` | 全链都没有显式值 |

三个设计要点：

1. **继承时色块显示「会继承到的那个颜色」而不是空黑色块**，并把继承来的十六进制写进行里 ——
   只读色块会被 `DisabledAlpha` 压暗，光写「来自上层」容易被误读成"会变黑"；
2. **取消「继承上层」时把该颜色固化成显式值**，画面不跳变、色块随即转为可编辑
   （逻辑抽成 `ScenePanel.NextClearColorForInheritToggle`，可被自检断言）；
3. 继承解析（沿父链取最近的显式值）实现在 `SceneWorkspace.ResolveInheritedClearColorHex`，
   **脱离 UI 即可回归**。

> ⚠️ 曾有一个会让整列失效的 bug：切换开关时**无论勾选与否都写 `null`**，
> 于是复选框取消不掉（下一帧自动弹回），加上继承时色块被禁用 ——
> 继承中的场景再也无法设置显式清屏色。现已修复并有断言兜底。
>
> ⚠️ 还要注意运行时语义：清屏色沿**可见子场景链**解析，不在最后一个分支上的值可能不参与最终画面。

> 增删/排序/启用都会触发 `Workspace.RebuildFromMemory()` 重建图 —— **节点实例会换**，
> 编辑器会一并清空选择与撤销栈（否则命令会改到已不在图上的游离文档）。
> 清屏色拖动过程只改本地草稿，**松手后才**写回，避免每帧重建整棵编辑场景树。

## 视口化架构（RT 视口 + 视口 rect 输入分流）

编辑器视口是**真正的视口**：游戏整帧渲染进一张 RT，ImGui 把它当图片显示；
输入按视口矩形分流，ImGui 层优先级最高。阶段 A–D 已全部落地，实现说明见下文。

### 渲染侧（阶段 A）

| 部件 | 职责 |
|---|---|
| `EditorApp._viewportTarget` | `RenderTarget2D`，尺寸 = 视口面板内容区像素；变化超过 2px 才重建 + 最小尺寸钳制，避免拖拽布局时每帧重建 |
| `RenderManager.PresentTarget` | 指向该 RT（null = 后备缓冲）—— 引擎渲染器不感知编辑器，只是"换了个呈现目标" |
| `ViewportPanel` | `RegisterTexture(_viewportTarget)` + `ImGui.Image(...)`；自检截帧前 `SetNextWindowFocus` 保证其在最前 |
| overlay（网格/Gizmo/拾取框） | 画进 RT，与场景同坐标系，保证像素对齐 |

> task-20 口径：Editor 构造后 `AutoVirtualResolution=false`（保持既有编辑/F6 设计分辨率口径：`PlayWindow.WindowWidth/Height`）；
> 编辑态世界相机空间仍取 `CameraBoundsOverride=视口 RT`，渲染分辨率按视口 RT 套用（Native=RT 尺寸 / Scale / FixedHeight）；F6 仍按设计分辨率信箱进视口。
> Player 才是 `AutoVirtualResolution=true`（虚拟=实际窗口）。详见 `23-render-resolution.md`。

### 输入分流（阶段 B/C，★ 新架构的正确性节点）

不能再用 `WantCaptureMouse` 判断——视口本身也是 ImGui 窗口，鼠标悬停即 `WantCaptureMouse=true`，
游戏永远收不到鼠标。规则改为**按视口 rect**，并在视口内**再判一次遮挡**：

```
鼠标在视口 rect 内 + 视口窗口是鼠标下最顶层 → 放行（ImGui 不消费），坐标换算为视口局部坐标
鼠标在视口 rect 内 + 被浮动面板/弹窗/停靠标签盖住 → 消费（那一击是给 UI 的）
鼠标在视口 rect 外 → 消费（面板区域，游戏不得响应）
键盘              → 仅 WantTextInput / 模态时消费，否则放行给游戏
无视口（兜底）     → 回退旧 WantCaptureMouse 规则
```

- 判定入口：`ImGuiInputLayer.ShouldConsumeMouseAt(pos, viewportRect, wantCapture, viewportHovered)`（纯函数，自检真值表断言）；
- `EditorApp.ApplyInputRouting` 每帧把 `ViewportScreenRect` + `ViewportHoveredByMouse` 喂给 ImGui 输入层，
  并按同一判据门控 `GamePlayerInputLayer`；
- 拾取/Gizmo/相机平移缩放全部用视口局部坐标（`ScreenToViewportLocal` 窗口→视口局部；
  相机 `ScreenToVirtual` 含信箱 `presentScale` 反算），往返闭环在任意 present 变换下恒成立；
- ★ **拖拽进行中必须用 `ScreenToViewportLocalUnclamped`**（rect 外仍按「screen − rect 原点」外插，
  可为负/超界）：严格版在 rect 外返回 null，若回退窗口原始坐标会被相机误当视口局部解释 ——
  从左/上边拖出时节点/轴线/旋转环被"弹回"视图内，与实际位置脱节。两套语义收敛在
  `GizmoController.ConvertMouseForDrag(dragging, app, rawMouse)`（纯函数，自检断言
  「拖拽出视口连续性」：节点拖出视口后 `WorldToScreen(新位置) == 外插局部坐标`）。

#### ★ 遮挡维度：只按 rect 分流会**输入穿透**（2026-09 修复）

单纯 `return !inside` 有一个固有缺口：**浮动面板 / 弹窗 / 下拉 / 停靠标签只要盖在视口上**，
鼠标坐标就仍在视口 rect 内 —— 于是一击两用：既点了面板按钮，又驱动了游戏。
编辑器这几天新增的浮动面板（如「自定义枚举」）立刻把这个缺口暴露出来。

判定收在同一个纯函数里（`viewportHovered` 默认 `true` ⇒ 未接入的宿主行为与旧版完全一致，向后兼容）：

```csharp
if (!inside) return true;        // 视口外 = 编辑器 UI → 消费
return !viewportHovered;         // 视口内：被 UI 遮挡时也必须消费（否则穿透）
```

**取值来源**：`ViewportPanel` 在 `Begin("视口")` 之后调用
`ImGui.IsWindowHovered()`——默认 flags 要求"当前窗口被 hover **且未被其它窗口/popup 遮挡**"，
正是"鼠标下最顶层就是视口本身"这一判断。它天然覆盖 Combo 下拉、右键菜单、浮动面板、停靠标签切换。

两个容易漏的点：

- **时序**：hover 值在 **Draw 阶段**算出，输入分发在**下一帧 Update** 读取（差一帧，与鼠标采样延迟同量级，无感知）。
- **视口不可见时要撤销 rect**：`Begin("视口")` 返回 false（停靠标签未选中 / 折叠）时，
  同时清空 `ViewportScreenRect` 与 hover —— 否则输入层会拿着一份"看不见的视口"区域分流：
  切到别的标签后，鼠标划进那块旧区域仍被判成"在视口内"而放行给游戏。

自检的证据链（`EditorApp` 内）：纯函数真值表（含"同一坐标仅遮挡状态不同 ⇒ 结果相反"）
+ 端到端 `ApplyInputRouting`（视口内 + 遮挡 ⇒ `GamePlayerInputLayer.Enabled == false`）。

#### ★ 视口交互必须走同一判据（只修管线 = 还是穿透）

第一版「遮挡维度」只改了 `ImGuiInputLayer` —— **不够**。编辑器自己的视口交互
（`EditorViewportController` 的滚轮缩放 / 中键平移 / 左键点选、`GizmoController` 的手柄命中）
**根本不走输入管线**：它们直接 `Mouse.GetState()`，然后**各自手写一遍 rect 包含判断**
（`mousePos.X >= vpRect.Left && …`）。于是修完管线，在「图层管理」这类浮在视口上的面板里
滚轮 / 中键 / 左键**照样穿透** —— 这正是"改了却没效果"的原因。

根治办法是**判据只留一份**：

| 位置 | 用途 |
|---|---|
| `ImGuiInputLayer.IsMouseOverViewportAt(mouse, rect, hovered)` | 纯函数，**唯一权威定义**（rect 内含 **且** 未被遮挡） |
| `ImGuiInputLayer.ShouldConsumeMouseAt(...)` | = `!IsMouseOverViewportAt(...)`（有视口时），输入管线用 |
| `EditorApp.IsMouseOverViewport` | 每帧由 `ApplyInputRouting` 刷新；`GizmoController` 等消费 |
| `EditorApp.ViewportInputBlockedByUi` | `wantMouse` 语义（含无视口回退），视口漫游控制器直接消费 |

自检有一条**互补性断言**：(视口内 / 视口外) × (遮挡 / 未遮挡) 全组合下，
`IsMouseOverViewportAt` 与 `ShouldConsumeMouseAt` 必须**处处相反** —— 防止将来只改一边。

**Gizmo 的门控只加在"开始拖拽"处**（`leftPressed && IsMouseOverViewport`）：
拖拽**进行中**刻意不检查，保持"抓住手柄后鼠标移出视口仍跟随"的既有语义。

**自查手段**：状态栏尾部的「输入：…」实时显示归属 ——
`视口` / `UI` / `UI（盖在视口上）`。把鼠标移到浮在视口上的面板上，
显示 `UI（盖在视口上）` 即修复生效；若仍显示 `视口`，说明还在穿透。

### RT 重建内容搬运（★ 曾致视口闪黑）

`EnsureViewportTarget` 重建 RT 时，把**旧 RT 缩放绘制进新 RT**（`PreserveContents` +
LinearClamp/Opaque 一趟 blit），再注销旧纹理 —— 重建当帧视口不再是空纹理。
没有这一步的现象：**布局落位瞬间视口闪黑一帧**。

黑屏根因链（自检截图全黑的完整解释，三层因素叠加）：

1. MonoGame 固定时间步长启动追赶：自检 `OnInitialize` 耗时 ~0.5s，首个真实 Draw 前累积 ~29 次
   Update tick —— **Ticking 计数 ≠ 真实绘制帧**，"第 30 帧"截到的实为第 2 个真实绘制帧；
2. ImGui 首帧停靠落位：视口面板 avail 首测 1584×836、次测 1584×812（tab bar 出现，Δ24px），
   超过 2px 抖动阈值 → 触发 RT 重建；
3. 旧实现重建即得空纹理 → 截图恰好命中重建帧，视口全黑。

> ⚠️ `_viewportTarget.GetData` 在本后端**不可靠**（读回恒 0%，代码注释亦有注明），
> 不能当作"视口没内容"的证据；渲染真实性以**截图分区像素统计**为最终事实。

### 自检断言口径（阶段 D）

自检截帧前**有意隐藏全部面板**让视口独占画面（看到"面板全部消失"先想起这条，不是回归）；
「整屏非黑」随之失义，改为**分区断言**：

```
主菜单栏非黑                       —— 证明 ImGui chrome 落屏
视口中心区(240×160)非黑 ≥ 1000 像素 —— 证明 RT 被真实写入并落屏（当前基线 15646/38400 ≈ 41%）
```

当前基线：视口中心区非黑 15646/38400、整屏 130570、48 PASS / 0 FAIL
（`%TEMP%\stone_editor_capture.png` 肉眼可见网格/Gizmo/场景内容）。

## 使用

```bash
cd src/Editor
dotnet build StoneEngine.Editor.sln -c Debug   # 或打开 StoneEngine.Editor.sln
dotnet run --project StoneEngine.Editor
```

- 新建工程 → 新建场景 → 层级面板增删节点 → 检查器改属性（自动入撤销栈）→ Ctrl+S 保存；
- 打开含子场景引用的场景文件即得到完整组合场景；层级面板顶部切换当前编辑的场景；
- 组合场景编排：**场景面板**里新建/添加子场景、调顺序、启停、设清屏色；
- 保存：`Ctrl+S` 当前场景 · `Ctrl+Shift+S` 另存为 · `Ctrl+Alt+S` **保存全部场景**；
- 视口：中键拖拽平移、滚轮缩放、左键点选（跨场景）、F 聚焦选中；
- **F5 运行游戏**：严格落盘快照 → `PlayBuildService` 构建到
  `<项目根>/Builds/<Debug|Release>/<项目名>/` → 启动独立 `StoneEngine.Player.exe`；
  编辑器与游戏互不共享对象/输入。
- **F6 视口预览**：进程内快速调试（优先从落盘快照装载，未全部落盘时回退内存深克隆）；
  运行实例的冻结/时间缩放/存档测试只作用于这份预览。默认由场景主相机渲染；开启「运行 → 视口预览使用编辑器相机作主相机」
  后改用编辑器自由相机作为主相机，运行中可滚轮缩放/中键平移观察，角标显示「运行时预览 · 编辑器相机」。
  `TriggerSystem` 已接入编辑器：编辑态禁用，F6 开始/停止时启用/禁用；否则 Trigger 能装配
  但 Enter/Stay/Exit 永不派发（表现为检查器里回调配置正确、控制台无输出）。
- Trigger Gizmo 只在 Trigger 为焦点组件时绘制；Transform 手柄拾取优先，避免选中 Trigger 后
  节点无法移动。Trigger 默认 `ShapeFollowsNodeScale=false`（尺寸即世界像素），
  避免 Node Scale=5 时 80×80 判定框膨胀为 400×400；需要体积缩放时手动勾选。
- 子节点 Transform 拖拽：Gizmo 轴线是世界轴，`Transform.Position` 是父局部坐标；
  移动时按父级世界矩阵**逆变换**换算（父级 scale=2 / 旋转 90° 时鼠标与世界位移仍一致），
  父级零缩放时回退世界坐标避免 NaN。纯函数 `TransformGizmo.WorldToLocalPosition` 有 ConsoleVerify 断言。
- Trigger 三种接触方式在检查器里各自勾选：
  - 「检测普通碰撞体」（方式 1，默认关）：本节点 Trigger + RigidBody2D vs 目标 RigidBody2D；
  - 「检测触发器刚体」（方式 2，默认关）：双方 Trigger + RigidBody2D，用碰撞体相交；
  - 「检测触发器形状」（方式 3，默认开）：双方 Trigger，只按 Trigger 形状相交；
    目标还要勾 `TriggerTarget` 的「形状相交判定（方式3）」。
  旧的点判定已移除：目标只有 TriggerTarget（无 Trigger、无 RigidBody）不会触发。

### 工程目录（2026-10-20 重排）

```text
<工程根>/
├─ MyGame.smgproj
├─ Data/
│  ├─ Scenes/
│  └─ Content/            # 资源、引擎格式资产、Content/Saves 存档
├─ CSharpProject-NET8.0/
│  ├─ bin/ obj/
│  ├─ Scripts/
│  ├─ MyGame.Scripts.csproj
│  └─ MyGame.Scripts.slnx
└─ Builds/
   ├─ Debug/{.staging,MyGame,MyGame-packages}
   └─ Release/{.staging,MyGame}
```

旧布局（Root/Content、Root/Scenes、Root/Scripts、Root/Saves）在打开工程时自动迁移。

### 新建场景：在工程里建文件，不是"打开一个游离场景"

`Ctrl+N` / 文件 → 新建场景… 的语义是：**在当前工程的 `Data/Scenes/` 下创建一个真实的
`.scene.json`**（默认名 `Scene` / `Scene2` / …，自动避开已占用名），落盘 → 登记进工程场景清单 → 打开它。

> ⚠️ 早先的实现只有一行 `NewScene() => NewEmptyScene()`：造一个纯内存工作区，
> **既不落盘也不登记进工程，而且直接把当前工作区替换掉** —— 之前编辑的内容（含未保存改动）
> 会被静默丢弃。现已修正。

没有打开工程时会明确拒绝并提示先建/开工程，而不是造一个游离场景。

### ★「未保存改动」护栏

所有**会替换或丢弃当前工作区**的入口，都必须先过 `ConfirmDiscardUnsavedChanges(action)`
（三选一：保存并继续 / 不保存 / 取消）：

| 入口 | 状态 |
|---|---|
| 文件 → 新建场景… (`Ctrl+N`) | ✅ 已接 |
| 文件 → 新建工程… (`Ctrl+Shift+N`) | ✅ 已接 |
| 文件 → 打开工程… | ✅ 已接（护栏跑在换 `Project` **之前**，否则 `SaveAllScenes` 会用新工程的 `ScenesDir` 算相对路径） |
| 文件 → 打开场景… | ✅ 已接 |
| 文件 → 退出 | ✅ 已接 |
| 点窗口右上角 × | ❌ **已知缺口**：MonoGame 的 `Exiting` 事件无法取消，暂时拦不住 |

### 存档测试面板（运行 → 存档测试面板）

把 `ISaveSystem` 的能力直接摆到界面上，做游戏时不用写一行代码就能验证存档链路：

| 区块 | 内容 |
|---|---|
| 存档根目录 | 显示当前根目录 + 「打开目录」/「刷新」。**默认跟随工程**（`<工程根>/Saves`），不是 bin 目录 —— 否则换构建配置就像"丢档"了 |
| 槽位浏览 | 表格：槽位 / 场景 / 保存时间 / 存档版本（与当前格式不一致会标黄提示走迁移）/ 体积 / 操作（读取/删除） |
| 存档 / 读取 | 目标槽位号可填（**-1 是引擎约定的快速存档槽**）；**保存 = 异步发起**（`ISaveSystem.Save` 立即返回），读取同步 |
| 详情 | 场景 / 玩家 / 游戏版本 / 世界种子 / 游戏时长 / 自定义字段 / **已存实体数 / Tilemap 覆盖块数** |
| 状态 | `QueryStatus()` 的状态与进度 + `LastError`；**忙时按钮锁定 + 实时进度条**（状态机：Snapshotting → Writing → Finalizing） |

### ★ 保存的两条路径（面板如何用异步）

| 路径 | API | 用途 |
|---|---|---|
| **异步（面板默认）** | `EditorApp.StartSaveToSlot(slot)` → `ISaveSystem.Save()` 立即返回 | 界面不卡；进度由面板按帧轮询 `QueryStatus()` 显示 |
| **阻塞（自检/确定性验证）** | `EditorApp.SaveToSlot(slot)` → `SaveBlocking()` 循环 Pump 到终态 | 需要同步拿到成败的场合 |

两条路径共用 `BuildSaveMetadata()`，保证槽位元数据一致。

**异步的结果回传靠事件**：`HookSaveSystemEvents()`（`OnInitialize` 接线，幂等）订阅
`SaveCompleted` / `SaveFailed` → 写入控制台面板。不订阅事件的话，UI 只能逐帧轮询状态。
结果样例：`[存档] 槽位 9 保存完成 · 场景《MainScene》`。

**忙时锁定**：`IsBusy`（快照/写出/收尾任一阶段）期间保存、读取、删除槽位全部禁用 ——
流水线进行中再次保存/加载是未定义行为。

**★ 存档/读档只在 F6 视口预览可用（编辑模式下按钮禁用并写明原因）。**
原因：编辑场景含 `EditorCamera` 这类用**随机 Guid** 的非游戏节点，读档时按 Guid 匹配不上会
**再新建一个**，编辑器场景里的相机节点会越读越多。存档是运行期玩法状态，
引擎也按预览场景（骨架 Guid 稳定）设计。

**三个容易踩的集成坑**（面板都已处理，实现见 `UI/SavePanel.cs`）：

1. **`Save()` 是异步三阶段流水线**（快照分帧 → 后台写出 → 收尾），立即返回；
   面板必须用 `SaveBlocking` 或轮询 `IsBusy`，否则用户点完看到的是"进行中"。
   终态判定用 `QueryStatus().State == "Completed"`，失败是 `"Faulted"` + `LastError`。
2. **读档是同步且内部吞异常的**：必须检查 `ISaveSystem.LastError` 判断成败，否则失败被误判为成功。
3. **缩略图会让收尾阶段停住**等「Draw 之后」的 `OnFrameRendered` 事件 ——
   在没有帧循环的宿主里（自检在 `OnInitialize` 阶段、或无头宿主）`SaveBlocking` 会一直等到超时。
   无头场景要么设 `ThumbnailsEnabled = false`，要么自己调 `OnFrameRendered()`。
   （无图形设备时引擎会自动跳过，不会卡。）

选择「保存并继续」时若仍有**没有磁盘路径**的场景（自动保存不了），会明确提示并**中止**操作，
而不是带着脏数据继续 —— 否则照样丢。

写自检时用 `UnsavedConfirmOverride`（返回 false 模拟取消）来测护栏，不必真的弹窗：
`OpenScene` / `NewScene` 等内部已有 `guardUnsaved: false` 参数供"已确认过"的调用方跳过二次询问。

### OnlyAcceptComponent 节点组件白名单（2026-10-22）

- 功能节点可用 `[OnlyAcceptComponent(typeof(A), typeof(B))]` 限制可挂载组件；Transform 始终允许。
- `GUIDesktop` 仅接受 `UIDesktop`；普通节点不再出现 UIDesktop。
- `Transform` 与 `ScriptComponent` 实现 `IUniversalComponent`，任意节点（含功能节点）都可挂载脚本组件。
- 三层执行：检查器「添加组件」候选过滤、`EditorApp.AddComponent` 门禁、运行时
  `ComponentCollection` 插入校验（违规抛 `InvalidOperationException`）。

### GUI 功能节点与视口编辑模式（2026-10-21）

- 新增功能节点 `GUIDesktop`：持有 Transform + 必备 `UIDesktop`；普通节点不再出现 UIDesktop。
- `IEditorNodePolicy` 通用接口：功能节点可声明视口模式、Transform 锁定、组件属性锁定。
- 视口化渲染注意：`PresentTarget != null` 时所有渲染层（含 UI 层）必须输出到视口 RT，
  不能允许 `OutputToTexture=false` 的末层直写 BackBuffer；`UIRenderer` 还要保存/恢复
  `GraphicsDevice.Viewport` 与 `ScissorRectangle`，并在 UI 前 blit 输入纹理。
  否则会出现“UIDesktop 一存在，所有 Gizmo 消失”。
- 选中 GUIDesktop：Transform 只读、Gizmo 禁用；**不会自动进入** GUI 编辑模式，节点检查器保持可用
  （加组件/脚本、UIDesktop 属性）。点检查器「界面资产」下拉右侧的「**编辑**」按钮才进入 GUI 模式、
  打开对应 `.gui` 控件树；界面资产面板底部「退出界面编辑」或选中其它场景节点退出。
  TileMap 的瓦片编辑仍必须由用户手动点「编辑」进入，选中节点本身不会自动切换。
- `TargetNodeType` 专属组件（TileMapCollision2D/EventZone/ObjectSpawner 等）只出现在对应
  功能节点的添加组件菜单，普通节点不列出。
- 旧「普通 Node + UIDesktop」场景在装载时自动迁移为 GUIDesktop。

### GUI 控件树面板（M5 最小编辑器）

- 资产：Content 下 `.gui`（独立扩展名，内容 JSON；旧 `.gui.json` 兼容），内容面板双击或「项目 → 新建 → GUI 控件树…」打开。
- 支持控件白名单（14 种）：Panel/GroupBox/Button/Label/CheckBox/TextBox/InputBox/TextArea/
  NumericUpDown/ComboBox/ListBox/PictureBox/TabControl/RichTextBox（TabPage 只能由 TabControl 派生）；
  树面板可增删/上移下移/选择，右侧编辑名称、XYWH、可见、启用、字号、文本并保存。
- `UIDesktop.GuiAsset`（AssetType=Gui）在 F6/F5 初始化时经 IResourceManager 读取并构建；
  `ReloadGuiAsset` 可重新构建（会先 Invalidate 资源缓存）；检查器资源下拉只列 `.gui` 并带「编辑」按钮。
- 根 Panel 默认 `inputTransparent=true` + 透明背景：空白区域不抢焦点/不消耗鼠标，子控件照常命中；
  属性面板可改成不透明或关闭穿透。
- `UIInputLayer` 只有 `ITextInputControl` 聚焦才吞键盘/动作轴；Button/Label 聚焦不屏蔽玩家输入。
- F5 前自动保存所有脏 GUI 面板；控件树窗口有最小尺寸约束、自适应栏宽与子面板滚动条。

### GUI 可视化编辑（2026-10-22，Phase A–E）

**一句话**：点检查器「界面资产」旁的「编辑」（或 `BeginGuiEditMode`）后，视口里点选/拖动/缩放/框选控件，
编辑结果实时同步到运行时 `Desktop`（所见即所得），可撤销/重做并写回 `.gui` v4。

#### 共享会话（不要各存一份模型）

```text
GuiEditSession: Asset / Uri / Root / Selection（多选，末位主选中）
                Dirty / CommandStack / Clipboard
                Changed(GuiChangeKind: Selection|Properties|Structure|Reload)
                StructureDirty（活预览：true=重建，false=就地写回）
```

- `EditorApp.GetOrCreateGuiSession(uri)` 按资产路径池化；面板与视口用同一个实例。
- 结构性命令**对象保留**（插入/移除/重排同一节点对象），撤销/重做后选中引用、活预览映射表不失效。
- 一次拖拽 = 一条 `GuiLayoutCommand`；属性编辑用「激活帧快照 + 失焦帧入栈」
  （与图编辑器 `TrackEdit` 同款，避免一帧一条撤销）。
- GUI 模式下 `Ctrl+Z/Y/Delete/C/V/A/S` 走会话，不再改场景文档；菜单「编辑」同步切换。

#### 视口交互

- 屏幕 → 设计坐标：**视口 RT 像素 1:1**（UI 层铺满 RT、不做缩放），所以命中矩形与叠加层绘制天然一致。
- 左键：单选时先命中 8 手柄 → 缩放；命中控件 → 选中（Ctrl 追加/切换）并拖动；
  空白 → 框选（Ctrl 追加）。松手才入撤销栈，拖拽中只刷活预览。
- 吸附：网格（`Flags.GuiSnapEnabled/GuiSnapStep`，默认 8px）+ 对齐（兄弟/父容器 左中右/上中下）
  并画参考线；**缩放只吸附被拖动边**（对边固定，避免整框跳）。
- 输入分工：`GuiEditMode` 为真时 `EditorViewportController.PickRequested` 直接返回、
  `GizmoController.Update` 整块早退；相机中键平移/滚轮缩放仍可用。
- 叠加层 `EditorOverlay`：设计框 + 控件框（隐藏控件暗显）+ 悬停/选中高亮 + 手柄 + 参考线 + 框选。
  ★ 选中框以**会话资产设计矩形**为准（Label 的运行时会按文本自适应尺寸，不能拿它的 Bounds 当设计框）；
  ★ 子控件画框必须用 `AbsoluteLocation`（`Location` 是相对父容器的，旧代码因此嵌套错位）。

#### 编辑期活预览

`Editor/Gui/GuiLivePreview.cs`：

- 结构变化（增删/重排/重载）→ 重建运行时控件树；属性/布局变化 → `ApplyToControl` 就地写回。
- `GuiTreeBuilder.Build` 的 `map`（数据节点 → 控件）是根基；`Rebind(asset)` 处理会话 Reload 换对象。
- PictureBox 图片经 `GuiTextureResolver`（`UIDesktop` = `IResourceManager.Load<Texture2D>`，编辑器同源）。

#### `.gui` v5/v6 与类型专属属性

- `GuiNodeData.Properties`（`Dictionary<string,string>`，空键不写）；旧版本资产读取时升级，当前 `GuiTreeAsset.CurrentVersion = 6`（v5 引入模板组合；后续字段扩展以 `GuiTreeAsset` 与 [10-gui.md](10-gui.md) 为准）。
- `GuiPropertySchema`：一张表描述类型专属属性（Bool/Int/Float/Text/Color/Enum/Asset/MultiLine），
  **保存/加载/面板 UI 共用**；`GuiTreeBuilder.ApplyToControl` 是唯一的写属性入口。
- 新控件：ComboBox / ListBox / PictureBox；类型属性由 `GuiPropertySchema` 与控件专属属性表维护，公开扩展说明见 [10-gui.md](10-gui.md) 和 [GUI README](../../src/Engine/StoneEngine.GUI/README.md)。
- 运行时坑：`ListBox`/`ComboBox` 在未挂载桌面时填选项会因 `Font` 未解析 NRE（资产下拉项会静默丢光）——
  未挂载时跳过折行/用默认行高，`OnGotDesktop` 再重新折行；`CheckBox.Checked` 已提供公开可写入口。

#### 设计分辨率适配与锚点（v3；Stretch 唯一化于第六轮）

- `GuiDesignTransform`（纯值类型）：`Compute(designW, designH, targetW, targetH, mode)`：
  `None`（1:1）/ `Fit`（等比 + 居中偏移）/ `Stretch`（两轴拉伸）。
  **构建/重适配/编辑器变换一律 Stretch**（资产加载/保存强制迁移；None/Fit 仅保留为纯函数/自检）。
- `GuiTreeBuilder.ApplyToControl` 按变换写 `Location/Size`（根加偏移、子控件相对缩放），
  显式 `fontSize` 乘 `min(scaleX,scaleY)`。
- 资产级 `scaleMode` 固定 `Stretch`、控件级 `anchor`（`AnchorStyles` 文本）；锚点在布局写完后应用，
  以缩放后的实际矩形捕获边距。
- 编辑器与运行时共用同一契约：编辑器 `EditorApp.GuiViewTransform` 的目标尺寸取**视口 RT**
  （叠加层/命中/活预览都用它），Player 取 BackBuffer。
- **编辑器宿主表面/指针对齐（第六轮）**：`Desktop.SurfaceSizeOverride`（编辑器 = 视口 RT；Player = null）
  让未选中 GUIDesktop 时的运行时 UI 也按 RT 布局；`Desktop.PointerOffset`（视口面板原点）修正
  `ScreenLocationToDesign` 等，F6/编辑态命中与显示一致。`EditorApp.SyncGuiHost` 每帧只在变化时同步。
- **窗口 resize 自动重适配**：`Desktop.UpdateTransform` 触发 `Desktop.LayoutChanged` →
  `UIDesktop.RefitToTargetSize` → `GuiTreeBuilder.ApplyTree(..., recaptureAnchors:true)` **就地**重写布局。
- 局限：DPI/多显示器变化未专门处理。

#### 根面板固定语义（第六轮）

- 加载/保存归一：位置 `(0,0)`、大小 = `designWidth×designHeight`、`anchor=null`、输入穿透、透明背景、
  始终可见/启用（`GuiTreeSerializer.NormalizeRoot`）。
- 构建强制：`InputTransparent=true`、`BackgroundColor=Transparent`、`BorderStyle=None`、
  `Anchor=TopLeft`、铺满目标表面（`ApplyToControl(isRoot:true)`）。
- 编辑器：根可选中但不可拖动/缩放/删除；选中只画边框（不铺选中色）；属性面板 X/Y/W/H 只读。
- 非编辑隐藏：`UiFlags.GuiHideWhenNotSelected`（默认开）→ `SyncGuiHost` 在未播放且未选中 GUIDesktop 时
  隐藏/停用 `Desktop`，选中/ F6 恢复（只恢复编辑器藏起来的桌面）。入口：视图 → GUI 编辑。

#### TabControl / TabPage / RichTextBox

- TabControl 的 `children` 只能是 `TabPage`；页的 `children` 是页内容（坐标相对页面内容区）；
  页标签 = `TabPage.text`；非 TabPage 子节点被忽略并告警。
- 构建器特判：每页 `new TabPage(tab, label)` + `AddTabPage`；页就位后重放 TabControl 专属属性
  （`selectedIndex` 需要页存在）。
- 编辑器 `GuiPageLayout` 用**运行时页面矩形**（含页条高度）注入 `RectOverride`，未选中页用
  `VisibleOverride` 隐藏；TabPage 不可拖动/无手柄；「添加页」/至少保留一页/选中 TabControl 时
  新控件落到最后页。
- RichTextBox 的 `text` 就是 BBCode 源（`[b] [i] [color=#RRGGBB] [size=N] [align=]`）；面板用多行编辑框；
  它只实现 `ITextInputControl`，构建器单独分支写 Text。
- 未挂载时 `TabPage` 的文本尺寸/竖排折行用兜底值（构建期 `AddTabPage` 会读 Font），挂载后按真实字体重排。

#### 主题 / 字体资产（v4）

- `GuiThemes`：资产级 `theme`（Dark/Light/MidnightBlue/WarmDark；空=跟随全局）。
- `GuiFonts`：资产级 `font` + `fontSize`、控件级 `font`。字节由宿主注入
  `GuiFonts.FontBytesProvider`（运行/编辑器都走 `IResourceManager.Load<byte[]>` + `FontLoader.LoadTtfBytes`）；
  基字体按 (资产, 字号) 缓存，控件级字体按控件克隆（改字号不串味）；缺失/异常回退**指定字号**的内置字体。
- `GuiTreeBuilder.ApplyAssetAppearance` 在建控件**之前**设 `Desktop.Theme` / `Desktop.DefaultFont`，
  控件挂载时各自克隆继承；改外观走 `Notify(Reload)` 重建活预览（Reload 也会置 `StructureDirty`）。
- 面板：主题/字体/默认字号 + 控件字体下拉。

#### 控件事件绑定（v4）

- `GuiNodeData.Events`：事件键 → `[EventCallback]` 方法名。键：`click`（全部）、`checkedChanged`、
  `textChanged`（TextBox/InputBox/RichTextBox）、`valueChanged`、`selectedChanged`
  （ComboBox/ListBox/TabControl，TabControl 为此新增 `SelectedIndexChanged`）。
- `GuiControlEvents.AttachAll` 在构建/重建后挂接（弱表只挂一次）；处理器**实时读取** `Events`
  ⇒ 面板改方法名无需重建。
- `IGuiEventDispatcher`：`UIDesktop.EventDispatcher` / `DefaultEventDispatcher`；
  `SceneAssets.GuiEventBridge`（模块初始化器安装）用 `ScriptEventMethodReflection` 解析无参/Node 方法。
  `SceneAssets` 因此引用 `GUI`（GUI 不反向依赖，无环）。
- 编辑器：`GuiLivePreview.EventOwner/EventDispatcher`；面板每个事件「输入框 + 选…（方法下拉）」。

#### 多选整体缩放 / 对齐 / 等间距

- `GuiTreeLayout.ScaleRect`：按外接框把每个选中控件按比例映射（多选手柄拖动）。
- `GuiTreeLayout.AlignRects` / `DistributeRects`：六向对齐、横/纵等间距（首尾不动、间隙均分）。
- 会话 `AlignSelection` / `DistributeSelection` 各产生**一条** `GuiLayoutCommand`；
  面板工具栏「对齐」菜单是入口。

#### 加载健壮性 / 保存一致性

- `StringLoader` / `JsonLoader` 会剥离 UTF-8 BOM（带 BOM 的 `.gui`/JSON 以前会
  `'0xEF' is an invalid start of a value`，整份界面构建失败）。
- **GUI 保存后失效资源缓存**：`GuiEditSession.Save()` 触发 `Saved` → `EditorApp` 按资产名
  `IResourceManager.Invalidate`；`TryFlushForPreview`（F6 前）先保存 GUI 会话，`RefreshCatalog`
  再失效全部 `.gui` 文本缓存。否则活预览（内存）能看到新控件、F6/Player（磁盘）看不到。

#### 无头构建（`--build`）

```powershell
StoneEngine.Editor.exe --build <工程目录或 .smgproj> [--config Debug|Release] [--profile 名称]
```

- `Editor/Play/HeadlessBuild.cs`：解析工程/入口/构建配置 → 组件注册表（与编辑器同源扫描）→
  `PlayBuildService.Build`；不建窗口；退出码 0/1/2；最后一行 `HEADLESS_BUILD_PASS` / `HEADLESS_BUILD_FAIL`。
- 输出 `<工程>/Builds/<Config>/<项目名>/` 的三个受保护包（`.exe`/`.gpkg`/`.spak`）；
  可直接执行 `<项目名>.exe --validate` / `--smoke=N`（Launcher 透传并解包到受控缓存）。

#### 主题 XML 资产 / 富文本工具栏 / 页条拖拽 / DPI / 脚本化输入（第七轮）

- **主题资产**：`Content/*.uith` → `AssetKind.Theme`；`GuiThemes.ThemeTextProvider` 由宿主注入
  `IResourceManager.Load<string>`，内置主题优先、资产缓存；面板主题下拉列出资产，「导出主题…」写
  `Content/themes/<名字>.uith` 并 `RefreshCatalog()`（自动注册）。
- **富文本工具栏**：RichTextBox 文本区用 `InputTextMultiline + CallbackAlways` 捕获选区
  （编辑器开启 `AllowUnsafeBlocks`）；B/I/U、颜色、字号、对齐、清除格式按选区包裹/去包裹，
  各一条撤销；下方去标签预览。
- **页条拖拽排序**：`GuiPageLayout.TryGetPageTabRects`（运行时页标签 → 设计坐标）；
  控制器 `DragMode.PageTab` 实时重排 `TabControl.Children`，松手一条 `GuiReorderNodeCommand`；
  叠加层高亮落点。
- **DPI/多显示器**：`DpiUtil`（GetDpiForWindow + 0.5–4 钳制）；`ImGuiSystem.UiScale` → `FontGlobalScale`；
  `EditorApp.PollDpi()` 每 30 帧轮询。边界：style padding/字体图集不随 DPI 重建。
- **Player 脚本化输入**：`--input-script` + `ScriptedInputScript`（帧时间线）+
  `InputPipeline.SnapshotTransformer`（当前/上一帧都脚本化）；验证
  `[UITEST] OnStart fired` + `[GUI] 控件事件 OnStart 已执行`。
  配套：`ScriptBehaviourBridge` 实现 `IUniversalComponent`；`GuiEventBridge` 回退场景内其它节点。
- **GUI 网格选项**：`UiFlags.GuiHideGridOnGui`（默认开，随工程保存）——GUI 编辑时隐藏背景网格。

#### GUI 编辑界面（VS WinForms 风格，第九轮）

- **检查器**：GUI 模式切换为「界面资产（保存/重载/撤销/吸附/设计尺寸/主题/全局字体字号）+ 选中控件
  三大栏（基础属性 / 类型专属属性 / 事件）」，由 `GuiEditorPanel.DrawInspector` 绘制；`InspectorPanel.Draw` 委托。
  **属性字段一律竖排**（标签在上、`SetNextItemWidth(-1)` 编辑框在下）；事件栏统一列出当前类与基类事件。
- **控件树**：窗口只保留搜索/树；最小尺寸 240×200；控件操作全部走 `DrawNodeContextMenu`（添加子/同级控件、添加页、
  复制/粘贴/删除、顺序、对齐/等间距、设为当前页）。
- **控件列表（Toolbox）**：`GuiToolboxPanel`（视图 → GUI 编辑 → 控件列表）；拖到视口添加，落点由
  `ViewportPanel` 换算成设计坐标并调用 `EditorApp.AddGuiControlAt`（容器内→局部坐标、TabControl→当前页、
  空白→根面板）；双击添加到视口中心。
- **精简与颜色/事件**：控件树只留搜索+树；检查器去掉说明性 Label；颜色属性用「使用默认」+ 取色块
  （`ColorEdit4` 取色板，不手写十六进制）；事件订阅用下拉框（`[EventCallback]` 方法 + 「（无）」）。
- **保存工程**（文件 → 保存工程 / Ctrl+Alt+P）：`SaveProject()` 保存脏场景、脏瓦片、脏 GUI 资产、
  编辑器窗口状态（含 `ShowGuiToolbox`）、`.smgproj` 与 **imgui.ini**（停靠/位置/打开状态）。
- **GUI 编辑模式显式进入**：选中 GUIDesktop 只显示节点检查器；点「界面资产」下拉右侧「编辑」
  （`AssetEditorRegistry` GUI 路由 → `EditorApp.BeginGuiEditMode`）才绑定会话、打开控件树、
  检查器切换到 GUI 面板；「退出界面编辑」或选中其它节点退出。
  未进入 GUI 编辑时，视口拾取不被 `IsTransformLocked` 拦截（可正常选中其它节点）。
- **自动尺寸控件**：`GuiControlFactory.IsAutoSized`（Label/CheckBox）；检查器隐藏宽高，
  `GuiPageLayout.TryGetAutoSizeRect` 提供运行时矩形覆盖（叠加层/命中/对齐），单选无缩放手柄、
  多选缩放只移动不改宽高。
- **视口右键菜单**：GUI 模式右键控件 → 复制/剪切/粘贴/删除/上移/下移/置顶/置底；资产功能按钮竖排整行。
- **构建运行期注册**：Player 启动时显式注册 `Content/assets.json`（`SceneProjectGame.ConfigureResourceManifest`）；
  `AudioSource`/`AudioSystem` 按名懒加载音频（`ClipUriResolver` + `ResolveClip`）；
  `ResourceManager.Attach` 补载清单；裁剪依赖扫描加入 `.gui/.comc/.uith`（GUI 字体/贴图不会被裁掉）。
- **全量控件接入**：`GuiControlFactory.SupportedTypes` 覆盖 18 类（17 可添加 + `Composite` 组合实例；
  含 TrackBar/HorizontalProgressBar/ToolTip）；
  `GuiPropertySchema` 每类都有专属属性；事件新增 TrackBar valueChanged/scroll、进度条 valueChanged；
  公共 `GuiNodeData.ToolTip`（悬停提示）写入 `Control.ToolTipText`，树中 ToolTip 控件负责展示。
- **预览/编辑输入隔离**：F6 运行时禁用视口右键菜单、Toolbox 拖放与 GUI 叠加层；
  GUI 编辑时 `Desktop.InputEnabled=false`（只渲染，不采集输入）且 `GuiControlEvents.SuppressDispatch=true`
  （属性变更也不触发脚本回调），退出编辑/F6 自动恢复。
- **颜色/资源/ToolTip**：颜色属性「使用默认」通过 `GuiPropertyDef.ReadColor` 显示运行时主题色，
  取消默认时以该色为起点；`Asset` 属性改为纹理下拉；ToolTip 标记 `IsNonVisual`、强制根层并在构建时
  提升到 Desktop 顶层（否则覆盖层不 Update/Draw），编辑器不画框、树中与根面板同级标注 `[提示层]`；
  ToolTip 仅在 `_shown` 时绘制，构建器不覆盖其 `Visible`。

#### 自定义组合控件（第二十轮改版，`.comc` + 独立编辑器）

- **资产**：`GuiAssetKind { Screen, CompositeControl }`；`.comc` 由扩展名推断，根必须是 Panel，
  **保留**根背景/输入穿透/字号（空背景 = 主题默认），不再有 `"composite"` 标记字段。
  实例仍是 `type: "Composite"` + `properties.template`（canonical 去 `.comc`，兼容旧 `.gui` 引用）；
  实例 `children` 忽略，实例容器默认透明 + 输入穿透，内容根保留自己的外观。
- **创建**：Toolbox「创建组合控件…」+ `项目 → 新建 → 组合控件…` → 名称模态 →
  `Content/Composites/<名>.comc` → `RefreshCatalog` → 自动打开独立编辑器。
- **独立预览 + 共享面板**：`CompositeControlEditorPanel` 只含工具栏 + 可滚动画布，自带 Desktop/RT
  （不借用场景 Desktop）；控件树复用**唯一共享面板** `EditorUi._guiTree`（一个 `GuiEditorPanel`，
  `SwitchSession` 在 `.gui/.comc` 切换，不另开窗口），
  检查器复用全局 `InspectorPanel`（`ActiveCompositeSession` → `DrawInspector`），不再在预览窗内重复三栏；
  视口/层级/场景获得焦点（或本帧左键点击）时 `ShowCompositeInspector=false`，检查器当帧回节点检查。
  组合控件上下文是粘性的：只由预览/树焦点或打开 `.comc` 置 true，点检查器自身不改变它，
  避免场景 GUI 资产检查器点「保存」时焦点落到检查器却误切到组合控件。
- **画布/交互**：设计尺寸 1:1（>2048 才缩小），根面板固定左上角，`GuiDesignTransform(...,0,0)`；
  超出可视区由 Child 滚动条查看（`SetNextWindowContentSize`）；根拖右/下/右下手柄改设计尺寸，
  拖动/缩放走 `SnapRect/SnapResize`（`GuiSnapEnabled/GuiSnapStep`）；叠加层只在选中/悬停/
  超出父容器裁剪区时画边框；Toolbox 拖入/双击已知控件，可嵌套 `.comc`；保存刷新 Toolbox。
- **运行时**：`GuiTemplateResolver` 以 CompositeControl kind 解析 `.comc`；每实例 `Root.Clone()`
  → 坐标/尺寸/显式字号烘焙 → `实例名/` 前缀 → 构建；canonical 环检测 + `MaxDepth=16`；
  缺失/环/超深只警告 + 空容器。`GuiCompositeInstance` 追踪 cloned 子控件 authored Enabled/Visible。
- **resize/预览**：含 Composite 的 `UIDesktop.RefitToTargetSize` 用 `ApplyTree(..., layoutOnly:true)`；
  `GuiLivePreview.Apply` 只遍历会话树；独立预览根保持 (0,0)，画布变化时重建 RT/变换。
- **保存/裁剪/目录**：`Saved` 置脏 → 下一 Tick 刷新 `CompositeControls` + 预览；
  `AssetDependencyGraph` 扫描 `.gui/.comc` 文本；`EditorProject.EnsureEngineContentFolders()`
  创建 `Content/EngineContent/{Saves,Presets,AnimationStateMachines,Animations,Setmxs,Atlas}`
  （仅默认目录，扫描仍递归整个 Content）。
- **验证**：ConsoleVerify **1180/0**（`GUICOMPOSITE` 14 项）；selfcheck 独立编辑器 PASS，
  含根面板 (0,0)、8px 网格吸附、唯一共享控件树/Inspector 路由、关闭控件树后检查器仍可切回、
  `ShowCompositeInspector` 焦点让位、场景 GUI 上下文粘性（检查器自身焦点不误切）、
  画布溢出滚动范围断言；
  临时工程 `--build` 输出 `Card.comc` + assets=2；Player 点击组合内按钮 →
  `[EventCallback]` + `PLAYER_SMOKE_PASS`。

#### 未做（下一步）

- 每实例覆盖/参数/缩放策略/独立预览缩放平移/组合缩略图；富文本可视化预览 / DPI 完整化 /
  按控件主题覆盖；现有组合控件、数据绑定与扩展约定见 [10-gui.md](10-gui.md)。旧交接文档不在当前检出中。
## 引擎级前置能力（P1–P5 已落地）

1. `StoneEngine.ImGui`：自持渲染后端（顶点/索引进 BasicEffect），输入桥（原始键鼠 → ImGui IO，
   字符走 `GameWindow.TextInput` 含 IME 上屏）、字体图集、`IImGuiInitializer` 接线
   （`EngineGame.InitializeComponents` 追加消费，`verify-save` 接线核对一并覆盖）。
   已知边界：OS 剪贴板回调（Platform IO 函数指针）暂未桥接，MVP 用 ImGui 应用内剪贴板；
2. `StoneEngine.SceneAssets`：`.scene.json` 读写（Vector2/3、Color、Rectangle 自定义转换器，
   XNA 数学类型为公共字段、STJ 默认会丢成零向量——转换器必须保留）、组件工厂注册表、
   SceneBuilder（Guid 注入 / [UniqueComponent] 复用 / 未知类型告警跳过）、SceneAssetScene；
   组合场景部分见 16；
3. 输入隔离：编辑模式禁用 `GamePlayerInputLayer.Enabled`，F6 视口预览时启用；F5 由独立进程窗口自行处理输入；
4. 资源导入：`AssetImporter` 拷入工程 `Content/`（png/jpg/json/wav/ttf）+ 内容面板枚举。

## 节点图编辑器与动画状态机编辑器

`src/Editor/StoneEngine.Editor/UI/Graph/`：M1 通用节点图 + M2/M3 动画状态机域宿主。

- **通用层**（不含域语义）：`GraphCanvas`（缩放/平移，`ZoomAt` 锚点）、`GraphDocument`（手写
  JSON，`DomainPayload` 供域方存文本如参数表）、`GraphInteraction`（命中优先级
  **端口 > 节点 > 连线 > 框选**；`HoverEdge` 供右键菜单用）、`GraphRenderer`（连线贝塞尔 +
  箭头随缩放 + `GetEdgeSummary` 摘要标签）、`GraphEditorPanel`（工具条 / 画布 / 侧栏 / 右键菜单）。
  所有结构性变更走 `CommandStack`（`Add/Remove/Rename` 节点、`Add/Remove` 连线、载荷快照命令）。
- **参数 schema 驱动**：`GraphParamDef.Kind` = `Bool / Int / Float / String / Enum / Asset /
  ConditionList`。取值候选用 `EnumOptions` / `ValueTypes` / `Operators` / `ConditionKinds` /
  `EventScopes` / `BuiltinEvents`；`Asset` 类渲染成"嗅探下拉"，当前值不在候选里也保留一项（不静默丢引用）。
- **载荷** = `GraphParamStore`（扁平 JSON，值一律字符串，键名排序稳定；缺键回退 schema 默认）。
- ★ **参数编辑的撤销会话**（`TrackEdit`）：控件**激活帧**快照载荷、**失焦帧**入栈命令。
  不能用"当帧有变化就入栈"——输入/拖拽控件在失焦那一帧返回值是 false（值在前几帧已写入载荷），
  那样命令**永远不会入栈**（表现为"参数改了但撤销不到"）。一次性控件（Checkbox/Combo/按钮）
  仍可用"当帧比较 + 立即入栈"。
- **★ 变量（参数表）面板**：图编辑器侧栏**顶部常驻可折叠**区块（`变量（参数表） 共 N 个`），
  「新建变量」+ 每行 = 名字 / 类型下拉 / **默认值**（按类型给控件）/「删除该变量」。
  ★ 默认值编辑器：Bool = **true/false 下拉**；Float/Int = 数值框；String = 文本框；
  Vector2/3/4 = **N 个带 X/Y/Z/W 标签的浮点输入框**（两个一行，`step=0` 不画 +/- 才排得下）；
  Trigger = 不显示默认值（"一次性事件，无默认值"）。改动写回 `DomainPayload` 并进撤销栈
  （`SetDomainPayloadCommand`）。★ 收起时若仍有坏引用，标题行会挂红字计数（收起 ≠ 看不见问题）。
  ★ 引用检查：条件引用了未声明变量 ⇒ 红字列出（含建议类型）+「一键补建这些变量」
  （`StateMachineGraphHost.CollectUndeclaredVariables` / `AddUndeclaredVariables`，纯函数、可无窗口断言）。
  早先**根本没有这个面板**：`DomainPayload` 只由 `SyncFromMachine` 从 `.asm` 灌入，
  于是条件里手打的变量名永远是"未定义参数"（运行期静默不命中，只在控制台留一行告警）——这是个真实缺陷。
- **条件列表（ConditionList）**：模板行 = 按类型给字段；列表展示 = [变量名][运算符][值] /
  「触发器 名字」/「前置动画 剪辑结束」。载荷 = JSON 数组（键名与 `.asm` 条件对象一致，
  `mode` 存**符号文本** `>=`）。
  ★ 空 `param` 的行**必须保留**——新建的空行要跨帧存在，否则"新建条件"看起来失灵。
  ★ **只保留「新建条件」「删除选中」两个按钮**；「新建条件」弹出**类型选择对话框**
  （参数比较 / 触发器 / 动画事件，各自的说明一行），选完即按类型建行并选中。
  ★ 每类条件有**各自的编辑面板**（用户明确要求，也根治了"触发器与布尔看起来一样"的误导）：
  - **参数比较**：变量**下拉**（只列已声明且可比较的变量；未声明的引用会以「（未声明）」项显示并红字提示）
    → 运算符（按变量类型过滤：数值 6 个，Bool/String/Vector 只有 `== !=`）→ 值（按类型给上面那套控件）。
    选中变量时**值类型跟随变量声明**（口径与运行期一致）。
  - **触发器**：变量**下拉**（只列 trigger 变量）+ 专属说明；引用了非 trigger 变量 ⇒ 红字。
  - **动画事件**：作用对象 / 事件 / （命名事件时）事件名。

- **★ 事件条件行（v3）**：模板行多一个「条件类型」下拉（`Parameter` / `Event`）；选 `Event` 后**行内字段整套换掉**
  ——「作用对象」（前置动画 `SourceState` / 当前动画 `Current`）+「事件」（剪辑开始 / 剪辑结束 / 循环一轮结束 /
  命名剪辑事件）+（命名事件时）「事件名」，参数三栏不再绘制。载荷键 `kind`/`scope`/`event`/`eventName`
  （`kind` 在**载荷里**是 `Event`，落盘到 `.asm` 时才写成引擎枚举名 `AnimationEvent`——与 `mode` 的符号文本同理，
  由宿主 `StateMachineGraphHost` 两侧翻译）。工具栏另有「新建事件条件」一步建出"前置动画 剪辑结束"。
  摘要文本：事件行 = 「前置动画 剪辑结束」/「前置动画 事件(AttackEnd)」，参数行照旧。
  命名事件没填事件名 ⇒ 翻译期**告警并跳过**（不产出"永远不命中"的空条件）。
- **状态机宿主**（`StateMachineGraphHost`）：节点 = 状态（含「任意状态」节点）、连线 = 过渡；
  `SyncFromMachine` / `SyncToMachine` 是**纯函数**（可无窗口断言），后者会一并写入
  `DomainPayload`（参数表——条件翻译依赖参数类型，漏写会让"机→图→机"丢失触发器语义）。
  条件翻译四则：① 动画事件行 ⇄ `AnimationConditionKind.AnimationEvent`；② **触发器行 ⇄ `kind=Trigger`**，
  且**旧档里"触发器被写成 Bool == true"的形态在加载时会自动显示为触发器条件**（参数表声明的类型说了算）；
  ③ 声明为 `Trigger` 的参数 ⇄ `If`/`IfNot`（保留"命中即消费"，模板里显示为 `Bool == true`）；
  ④ 非数值类型的 `>` `<` 被归一为 `==` 并**告警**（不静默降级）；与参数表类型不一致也告警。
  另有类型工具（面板与断言共用）：`ParameterValueType` / `AllowedOperators` / `CanCompare` /
  `ParameterTypeLabel` / `CollectUndeclaredVariables` / `AddUndeclaredVariables`。
- **创建对话框**（`StateMachineCreateDialog`，"名义 modal"）：名称 + Content 相对目录（默认
  `statemachines`）+ 实时路径预览与冲突校验（重名/非法名/目录逃出 Content 全拒绝）。
  ★ **首次保存才落盘**：确定后只打开内存文档（`OpenStateMachineDocument(isNew: true)` 刻意不
  `MarkSaved`，工具条显示"有未保存改动"），保存时才 `CreateDirectory` + 写 `.asm`。
- 自检钩子：`IsSelfCheck` 时图面板强制**浮动**到 (1130,40) 460×840（被停靠成标签页时截帧拍不到，
  位置刻意避开"视口中心区非黑"断言）。冒烟文档**分三段**画同一个文档：① **选中连线 + 首行是动画事件条件**
  （过渡检查器 + 事件条件字段）② 仍选连线但把选中行切到**参数条件行**（变量类型/名称/运算符/值四栏，
  否则事件条件在前面 `return` 掉参数三栏的分支没人画）③ 切到**节点侧**（「动画剪辑」资源下拉 + 编辑按钮）。
  ★ 翻转计数按**UI 绘制次数**走、与"面板存活帧数"解耦：UI 帧 ≠ Ticking 帧，拿帧号推算会拍到旧段；
  面板存活帧数太短又会在截帧前关掉（两种都实测踩过）。三段各在真实帧里画过（后两段有日志为证），
  绘制期崩溃即失败。
- ★ 陷阱：项目内存在 `StoneEngine.ImGui` 命名空间 ⇒ 编辑器代码里 `ImGui.` 会被解析到它，
  必须写全 `ImGuiNET.ImGui.`（`NodeCreateDialog` 等既有文件即此写法）。

## 验证

```bash
# 无需图形设备（CI / 回归）
dotnet run --project tools/StoneEngine.Scaffold -c Debug -- verify-sceneassets
dotnet run --project tools/StoneEngine.Scaffold -c Debug -- verify-scene-graph
dotnet run --project tools/StoneEngine.Scaffold -c Debug -- verify-scene-workspace

# 需要窗口（含组合场景断言 + 渲染真实性截帧）
StoneEngine.Editor.exe --selfcheck --smoke=90
StoneEngine.Editor.exe --smoke=240          # 纯冒烟：240 帧后自动退出
```

> `tools/StoneEngine.Scaffold` **不在** `src/Engine/StoneEngine.sln` 内（有独立 `.slnx`），
> 同理 `StoneEngine.Editor` / `StoneEngine.TilemapEditor` —— 主解决方案 0 错误**不代表**它们能编译。

## 文件/内容资源管理器与图标（2026-12-17）

「内容」与「项目文件」两个面板现在都是 **Unity 风格两栏文件资源管理器**：左侧只管文件夹层级，
右侧用大图标网格显示当前文件夹中的文件；详情栏、纹理预览栏与右栏子文件夹均已移除：

- 共用 `UI/FileTreeView.cs`：懒加载目录（不递归全工程）、文件夹展开/折叠、图标 + 名称、整行选择高亮、
  双击文件夹切换展开、双击文件打开（场景→场景标签页；Content 资产→对应编辑器；其它→系统默认程序）、
  右键菜单、纹理/模板/场景拖拽源、悬停完整路径/类型提示、目录不存在或枚举失败的安全降级。
- **左栏（文件夹树）**：`ShowFiles=false`，只展示文件夹层级与展开/折叠（Unity Project 左栏）；选中文件夹即切换右栏内容根。
- **右栏（文件网格）**：新增 `UI/FileIconGridView.cs`；只枚举左栏选中文件夹的**直接文件**（不递归、不显示任何子文件夹），
  每格为“大图标 + 图标下方名称”，自动换行；单击选中、双击打开、右键菜单、拖拽纹理/模板/场景、悬停显示完整名称与路径。
  文件名过长时单行省略，完整名称在悬停提示中显示；空文件夹显示“（此文件夹没有文件）”。
- **详情/预览已删除**：不再有最右详情栏、纹理预览与详情图标区域；选中文件只高亮网格格子，工具栏删除/定位以当前选中文件为准。
- `ContentPanel`：左栏根为工程 `Content/`；右栏初始为 `Content` 根下的文件网格；显示全部实际文件（不只资源清单里的资产）。
  工具栏：导入资源 / 刷新 / 在资源管理器中打开 / 删除选中（仅文件）/ 折叠全部。
- `ProjectExplorerPanel`：左栏根为工程根目录，右栏初始为工程根下的文件网格；默认隐藏 `.git`/`.vs` 等隐藏项与 `bin`/`obj`/`Builds` 等生成目录，
  工具栏「显示隐藏/生成目录」可切换；场景可双击/右键在标签页打开。
- **右键文件操作**：左栏文件夹、右栏文件以及网格空白处均有「新建文件夹 / 新建文件 / 重命名 / 删除」快捷项；
  新建/重命名用 `UI/FileOperationDialog.cs` 的 ImGui 模态框（自动聚焦名称输入、Enter 确认、Esc 取消、重名/非法字符/
  越界路径校验）；删除必须经过确认对话框，**通过 `Microsoft.VisualBasic.FileIO.FileSystem` 移入系统回收站**，
  不提供永久删除回退；`Content`/工程根目录禁止重命名与删除。文件操作完成后自动刷新左树、文件网格、选中项与资源目录。
- 默认布局下「内容」「项目文件」首次显示会自动并入底部 tabs；默认底部高度从 24% 调为 **34%**，
  给文件夹树/图标网格足够空间（已有 `imgui.ini` 的用户布局不受影响）。

### 图标映射（`Data/EditorFileIconCatalog.cs`）

| 类别 | 资源文件 | 规则 |
|---|---|---|
| 文件夹 | `folder_icon.png` | 任意目录 |
| 文本 / 代码 | `text_file_icon.png` | `.txt/.md/.log/.ini/.cfg/.csv/.yaml…`，以及通用 `.cs/.json/.xml/.fx` |
| 图像 | `image_file_icon.png` | `.png/.jpg/.jpeg/.jpe/.jfif/.gif/.bmp/.tif/.tiff/.webp/.tga/.dds/.ico/.svg/.avif/.heic/.heif` |
| 音频 | `audio_file_icon.png` | `.wav/.wave/.mp3/.ogg/.oga/.opus/.flac/.aac/.m4a/.m4b/.wma/.aiff/.aif/.ape/.mid/.midi/.amr/.ac3/.mka/.caf/.au` |
| 视频 | `viedo_file_icon.png` | `.mp4/.m4v/.avi/.mov/.mkv/.wmv/.flv/.f4v/.webm/.mpg/.mpeg/.mpe/.ts/.mts/.m2ts/.3gp/.3g2/.ogv/.vob/.rmvb/.rm/.asf` |
| 回退 | `stone_engine_logo.png` | 其余未知格式 + 全部引擎特殊格式 |

**只保留 7 个图片资源**：`folder_icon.png`、`text_file_icon.png`、`image_file_icon.png`、`audio_file_icon.png`、
`viedo_file_icon.png`（文件名保留用户提供的拼写）、`stone_engine_logo.png`、`stone_engine_logo_icon.ico`。
原 `csharp_script_file_icon.png` / `json_file_icon.png` / `xml_file_icon.png` / `fx_file_icon.png` 已删除
（缩放预览时位图里的文字看不清）。通用 C#/JSON/XML/FX 使用同一个文本图标；需要区分时由
`EditorFileIconCatalog.BadgeFor()` 返回 `C#` / `JSON` / `XML` / `FX`，`UI/EditorIconBadge.cs` 用
**ImGui 原生文本**绘制在图标右下角（深色圆角底 + 白字，随缩放保持清晰）。常见图像使用
`image_file_icon.png`，徽标为格式大写扩展名（`PNG` / `JPG` / `JPEG` / `GIF` / `BMP` / `TIFF` / `WEBP` / `TGA` / `ICO` / `SVG` 等）。
常见音频/视频分别使用 `audio_file_icon.png` / `viedo_file_icon.png`，徽标同样为格式大写扩展名
（`WAV` / `MP3` / `OGG` / `FLAC` / `M4A` / `AIFF` / `MID`、`MP4` / `MKV` / `MOV` / `WEBM` / `MPEG` / `TS` / `M2TS` / `RMVB` 等）。
普通文本、引擎特殊格式与文件夹不显示徽标。

**匹配顺序**：引擎特殊格式先于通用扩展名。`Main.scene.json`、`X.gui.json`、`.uith`（主题 XML）、
`.smgproj`、`.csproj/.sln/.slnx/.props/.targets`、`.anim/.asm/.aifsm/.ainav/.sepa/.setmx/.uith/.comc/.cvsh/
.ppef/.sntpl/.lvlset/.gui`、`.mgfxo/.fxb`、`.spak/.gpkg/.sepkg/.segpkg`、字体/二进制格式
等一律返回**引擎 Logo**（即使后缀是 `.json`/`.xml`/`.fx` 也不显示文本徽标）；图像扩展名已移出引擎特殊格式列表，
音频扩展名也已移出引擎特殊格式列表；图像/音频/视频优先归入对应的 Image / Audio / Video。

### 应用/窗口图标

- `src/Editor/Resources/stone_engine_logo_icon.ico` 通过 `ApplicationIcon` 嵌入 **Editor、Editor SelfCheck、
  Launcher（及自解压游戏 exe）、Player** 的 exe → 资源管理器、桌面/任务栏快捷方式、Alt+Tab 默认继承该图标。
- 编辑器启动时 `EditorWindowIcon.Apply(Window.Handle)` 用 Win32 `LoadImage`（32/16）+ `WM_SETICON`
  给运行中的窗口设置同一 Logo 图标（优先输出 `Resources/stone_engine_logo_icon.ico`，缺失回退 exe 内嵌图标）。
- `src/Editor/Resources/*.png` 与 `.ico` 由 Editor/SelfCheck csproj 复制到输出 `Resources/`；
  `EditorIconRegistry` 懒加载 Folder/Text/Image/Audio/Video/EngineLogo 六类 PNG 并注册到 ImGui，纹理随 `EditorApp.Dispose` 释放。
- 回归：ConsoleVerify `FILEICONS_ALL_PASS`（FI01–FI17 覆盖文本/图像/音频/视频映射、原生徽标、引擎特殊格式优先级、
  旧位图已删除、资源完整性）；实际窗口截帧已验证文件夹树、文件网格、C#/JSON/XML/FX、PNG/JPG 等图像原生徽标、
  右键菜单、新建/重命名/删除确认、回收站删除与空文件夹提示；真实启动输出 `[图标] 已应用编辑器窗口图标`。

### 文本超采样（TSS）日志

运行游戏时控制台出现的 `[TSS] scale=0.71 alpha=2 raster=2 k=0.71 req=34.3 factory=True` 是
`StoneEngine.Rendering.Text.TextSupersample` 的**诊断输出**，不是错误：它表示当前文本按
`k=0.71` 倍生成更高栅格密度的派生字体，以保持缩放画面下的字形锐度；`factory=True` 表示派生字体工厂可用。
该输出原先是无条件 `Console.WriteLine`，每帧多次调用会把控制台刷满。现已改为仅在显式设置
`STONE_TSS_TRACE=1` 时输出，默认完全静默，不影响超采样功能本身。

### 编辑器 UI 主题与文案规范（2026-12-27）

- **统一主题**：`UI/EditorUiTheme.cs` 在每帧 `EditorUi.Draw()` 开头应用 Unity / Godot 风格的中性深色工作台：
  `#1B1E23` 窗口底、`#22262D` 表面、`#4C8FFF` 单一强调色、4px 圆角、紧凑内边距、1px 输入边框、
  扁平标签栏 + 2px 蓝色活动下划线、暗色斑马表格、蓝色勾选（替代旧亮绿）。尺寸按 `字体px / 18` 缩放，
  `--ui-scale` 切换保持同一比例。
- **统一原语**：`EditorUiKit` 提供 `TopTip`（当前 item 悬停提示）、`HoverTip`（控件旁 `(?)`）、
  `SearchBox`、`ToolbarButton`；`PrimaryButton` / `DangerButton` / `StatusLine` / `SectionHeader` 全部改用主题 token。
- **外壳**：菜单栏加入 `STONE ENGINE` 品牌；状态栏只保留状态色点 + `工程 / 场景` + 右对齐 `撤销 重做 输入路由`，
  说明走 `TopTip`；检查器组件头默认展开；默认停靠布局与用户 `imgui.ini` 保持兼容。
- **属性标签规范**：可见标签只写名称；说明统一进 `HoverTip` / `TopTip`。`PropertyEditors/ScenePropertyLabel`
  在描述符构建时去掉 `（…）` / `——…` 并把被剥离内容合并进 `HoverTip`（覆盖 `[SceneProperty]` 根属性、
  嵌套成员与 `SceneChildBinding`）。例如 `质量（千克）` 显示为 `质量`，悬停提示保留 `千克`；
  `速度——越高越快` 显示为 `速度`，悬停提示保留 `越高越快`。
- **面板**：层级新增搜索/过滤与顶部 `+`；检查器头部重排（全宽名称、启用/只读同行、时间缩放标签置顶）；
  控制台新增日志搜索；内容/项目浏览使用相对目录 + TopTip 完整路径；首页、场景、图层、设置、粒子、轨道、
  动画、Graph、Canvas、AI、Tilemap 与对话框的可见说明文案压成短标签/状态，说明迁移到悬停提示。
- **验证**：Engine / Editor / ConsoleVerify / SelfCheck / Scaffold 全部 0 errors；ConsoleVerify `2550 PASS / 7 FAIL`
  （失败集合与基线一致），`PF_*` 87/0，新增 `PF-INSP-10/11`；SelfCheck `--selfcheck --smoke=90` → 86 行 / 65 PASS / 0 FAIL；
  主工作台、检查器、首页、图层、引擎设置实帧截图见 [39-editor-ui-redesign.md](39-editor-ui-redesign.md)。

### 节点选择顺序与「选择穿透」（2026-12-27）

- **选择顺序与层级面板解耦**：`ScenePicker` 新增 `PickAll`（单场景/跨场景）和 `ScenePickerHit`；排序键 =
  节点最上层可渲染项的 `RenderLayer.Order` → 该渲染项 `Order` → 节点名 → Guid（后两键只作确定性兜底，
  不读取父/子/兄弟/场景顺序）。`Pick` 取 `PickAll` 首项；旧的 `OrderPathOf` / `NodeOrdering.ComparePaths` 拾取路径移除
  （`ComparePaths` 仍供渲染/层级面板/拖放规整使用）。
- **正序 / 倒序选项**：`视图 → 选择顺序 → 倒序 / 正序`；默认倒序 = 高层 / 高 Order 优先（画面最上层优先），
  正序 = 低层 / 低 Order 优先。方向同时决定普通点选选哪个（首项）与选择穿透列表的顺序。
- **选择穿透**：`视图 → 选择穿透`（默认关）。开启且点击处命中多个节点时，不立即改选，在鼠标旁弹出
  `SelectionPickerPanel`（标题 + 命中数 + 排序方向 + 关闭；行 = 节点名 + 图层名 + 对象 Order；当前节点高亮；
  行悬停高亮；命中 >8 滚动；靠边翻转）。点行才选中并收起；`Esc`、`×`、点击面板外、
  切换标签/场景、Undo/Redo 等外部改选均收起；单命中仍直接选中。`EditorUi.Draw` 末尾置顶绘制。
- **真实点击修正（2026-12-27）**：点外判定不再用按下帧不可靠的 `IsWindowHovered(ChildWindows)`，改为「鼠标是否在面板外矩形」；
  `SelectionPickerOpen` 期间跳过视口左键拾取（避免点候选行时底层视口再抢一次）；打开帧 `SetNextWindowFocus` 置前。
  新增 `ImGuiSystem.SelfCheckMouseOverride` + `STONE_PICK_AUTOCLICK=1/ROW` 自动点击取证：真实 `Selectable` 悬停/按下/松开
  路径下，点 `Root` 行与 `tabletop` 行均 `PASS: open=False selected==expected`（修复前会关掉列表但选中不变）。
- **面板 UI 重构（v2 卡片式，2026-12-27）**：`SelectionPickerPanel` 改为自绘标题行（列表图标 + 选择穿透 + 命中数药丸 +
  排序方向药丸 + 无边框自绘 `×`；`倒序/正序` 只作状态展示并悬停提示）与两行式候选卡片（`InvisibleButton` + `ImDrawList`）：
  单选圆点 + 节点名 + 图层彩色药丸徽标（Background/Default/Foreground/Lighting/PostProcessing/UI 识别色）/
  缩进 `Order N` 小字；选中 = 强调色淡底 + 左侧强调条 + 实心单选，悬停/按下另有轻叠层；50px 行高、最多 6 行后滚动；
  行内无 tooltip。点外矩形判定 / `pickerOpen` 视口抑制 / 自动点击回归全部保留，行 1 `Root` 与行 3 `tabletop` 仍 PASS；
  截图见 [40-editor-selection-order-penetration.md §40.8](40-editor-selection-order-penetration.md)。
- **像素对齐修正（v4，2026-12-27）**：修复用户指出的元素偏移 —— 根因是候选列表用了 `SetCursorPos(0, headerH)`
  （相对窗口左上角，不含 `WindowPadding`），行整体左移 `padX`、上移 `padY`（1.75× 下 21px/16px），卡片贴左并压住图标底部；
  改为 `SetCursorScreenPos(contentX, contentY + headerH)`。同时所有几何按整数像素取整、关键尺寸取偶数保证中心为整数、
  标题/药丸/徽标/单选点与文字**墨迹中心**统一（`InkOffset = round(0.035*字号)`）、按视口上下可用高度（预留 24px 状态栏）
  决定显示行数与上下翻转（1.75× 4 命中 → 3 行 + 滚动；2 命中 → 2 行全显）。自动点击行中心由 `(864,426)/(864,526)`
  变为 `(876,435)/(876,535)`（+12/+9 = 1× 的 padX/padY），仍 PASS；1.75×/1× 实测像素见
  [40-editor-selection-order-penetration.md §40.9](40-editor-selection-order-penetration.md)。
- **持久化**：`.smgproj` 新增 `SelectionPenetrate`、`SelectionOrderDirection`（旧工程缺省 = 关 / 倒序），
  经 `SyncEditorStateToProject` / `ApplyProjectEditorState` 往返。
- **事件与坐标**：`EditorViewportController.PickRequested` 现为 `Action<Vector2, Vector2>`（视口局部拾取坐标 +
  窗口屏幕坐标）；`EditorApp.SelectionPick.cs` 承载原匿名拾取 lambda（`HandleViewportPick`）与状态机。
- **验证**：ConsoleVerify `2553 PASS / 7 FAIL`（失败集合同基线）、`PF_*` 90/0（新增 `PF-PICK-01..03` 纯排序键断言）；
  SelfCheck `--selfcheck --smoke=90` → 88 行 / 67 PASS / 0 FAIL（新增 `4.6AN`：真实节点 + 相机验证
  A(Background/500)、B(Default/2)、C=子节点(Default/9999) 的倒序 `C<B<A` / 正序 `A<B<C`、父子层级无关，
  以及选择穿透关/开/点行选中状态机）；`--panel=selection-picker` + `STONE_SELECTION_PROBE_ORDER=asc`
  实帧截图见 [40-editor-selection-order-penetration.md](40-editor-selection-order-penetration.md)。

### 节点包围盒纳入旋转（AABB，2026-12-27）

- **统一算法**：新增 `SceneViewport/NodeWorldBounds.cs`（`WorldAabb` / `TransformLocalRect` / `TransformLocalBounds` /
  `TryGetSpriteAabb` / `ComputeRotatedRectAabb` / `FallbackMarker`）。本地矩形按节点世界矩阵（位置+旋转+缩放+父级）或
  Sprite 的 `Pivot`/`WorldPosition`/`WorldRotation`/`WorldScale` 变换四角后取世界 AABB。
- **选中框**：`EditorOverlay.DrawSelection` 的 Sprite、`IWorldBoundsProvider`、无包围盒 48×48 回退标记全部走 AABB
  （TileMap 保留已旋转的非空瓦片阶梯轮廓；其拾取 AABB 已更新；Skeleton 原本已按世界矩阵取 AABB）。
- **拾取**：`ScenePicker` 的 Sprite 命中改用旋转后 AABB；`IWorldBoundsProvider` 用旋转后世界 AABB + `World2DToLocal2D`
  精筛；Screen 画布用节点世界矩阵变换内容四角；旋转后 AABB 外的点不会命中，旋转后 AABB 内的点即使旧未旋转矩形不含它也命中。
- **内容作用域轮廓**：`GizmoController.DrawContentScopeOutline` 的本地包围盒 → 世界 AABB。
- **典型数值**：100×40 Sprite @0°=100×40、@90°=40×100、@45°≈98.995×98.995（面积 4000→9800）；非中心 Pivot 随旋转。
- **验证**：SelfCheck 新增 `4.6AO`（真实 100×40 Sprite 的 AABB 与旋转后拾取；`--smoke=90` → 89 行 / 68 PASS / 0 FAIL）；
  ConsoleVerify `PF-AABB-01..04`（`PF_*` 94/0）；`ball`（Transform 旋转 45°）修复前后实帧截图见
  [41-editor-rotated-node-aabb.md](41-editor-rotated-node-aabb.md)。

### 新建项目向导被 Esc 重复事件误取消（2026-12-27）

- **现象**：无工程启动后点击「新建项目」，填好信息点「下一步」或「创建项目」，向导立刻消失并回到主页，工程没有创建。
- **根因**：`NewProjectWizardDialog` 用 `ImGui.IsKeyPressed(ImGuiKey.Escape)`（默认 `repeat=true`）做 Esc 取消。
  当 Esc 被长按或系统残留为按下（本机 `GetAsyncKeyState(0x1B)` 为 True）时，key-repeat 会周期性返回 pressed；
  如果重复帧落在点击主按钮的 mouse-down 帧，`cancelRequested=true → Close()`，而 `Project==null / _showHome=true`
  仍成立，于是回到启动主页。不是 `CreateProjectFromWizard` 失败。
- **修复**：向导 Esc 改为 `IsKeyPressed(Escape, false)`（只认首次按下，单按 Esc 取消仍有效）；编辑器其它 Esc 判定
  （`EditorUi` GUI/Canvas 取消选中与脚本弹窗、`ProjectModulesDialog`、`SelectionPickerPanel`、`FileOperationDialog`、
  `GuiEditorPanel`、`TextureViewerPanel`）统一 `repeat=false`，避免同类随机重复触发。
- **回归**：新增 `STONE_HOME_WIZARD_AUTOCLICK=1`（无工程启动：真实 ImGui 点击 Home「新建项目」→ Info 下一步 → Modules 下一步 →
  Confirm 创建项目）与 `STONE_HOME_WIZARD_HOLD_ESCAPE=1`（打开向导前注入 Esc 长按）；两者 `PASS`（创建后 `ShowHome=False`、
  向导关闭、进入编辑器；随后清理临时工程/最近项目）。修复前同一流程在 Info「下一步」mouse-down 帧即
  `cancel=True → wizardOpen=False home=True`。详见 [42-editor-new-project-wizard-escape-repeat-fix.md](42-editor-new-project-wizard-escape-repeat-fix.md)。

### Esc 残留导致输入框聚焦即失焦（ImGui InputText，2026-12-27）

- **现象**：「添加节点」等对话框里点一下名称输入框立刻失焦，完全无法输入文本。
- **根因**：42 只修了编辑器自写的 `IsKeyPressed(Escape)`；ImGui 内置 `InputText` 自己仍按默认 repeat 响应持续按下的 Esc，
  聚焦后下一次 Esc repeat 就 `ClearActiveID()`。本机系统层 `GetAsyncKeyState(0x1B)` 仍持续为 True。
- **修复**：`ImGuiSystem` 键盘喂入层把 Esc 变为**单帧边沿事件**：首次按下照常 down；下一帧若物理仍按住主动补发 up，
  ImGui 不再进入 key-repeat；物理松开后再按重新 down。只影响 ImGui 层（游戏输入仍读真实键盘）；42 中自写 Esc 判定保持
  `repeat=false`；新增 `ImGuiSystem.SelfCheckHoldEscape` 测试钩子。
- **回归**：新增 `STONE_ADDNODE_INPUT_PROBE=1`（`--project`）：打开「添加节点」→ 真实鼠标点击名称输入框 → 等 20 个绘制帧 →
  检查 `IsItemActive()` → 注入字符 `Z` → 缓冲区 `TileMapZ`。修复后 `active=True` 跨 repeat 窗口并成功输入；旧喂入 A/B
  20 帧后 `active=False`、缓冲区仍 `TileMap`。`STONE_HOME_WIZARD_HOLD_ESCAPE=1` 改走 `SelfCheckHoldEscape`，向导回归仍 PASS。
  详见 [43-editor-stuck-escape-input-focus-fix.md](43-editor-stuck-escape-input-focus-fix.md)。
