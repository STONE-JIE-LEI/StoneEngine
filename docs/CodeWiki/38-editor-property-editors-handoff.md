# 38. Editor ImGui 通用属性编辑组件化：交接方案与实施计划

> **状态**：**已实施完成（2026-12-26，分支 `feat/editor-property-fields`；2026-12-27 追加 Inspector 面板增强，见 §15）**——Inspector 全部 `[SceneProperty]` 行、EngineSettings、后处理/PPEF、Canvas 全部属性行、Particle 全部属性行（含曲线/渐变自定义 Drawer）、Theme 全部属性行、GUI 基础属性行/schema 全部类型/Overrides 值行与锚点/字体/事件行、Track/Anim 通用属性行、Graph 参数/条件值/变量默认值/Asset 行均已迁入共享字段体系或共享自定义 Drawer；提交 8 的 opt-in 场景手势合并已落地。仍保留的仅为**有意专用**的画布/时间轴/节点图、列表/选择器、覆盖开关头与操作按钮等交互 UI（清单见 14.3/14.6）。实施提交、偏差与验证见文末「14. 实施记录」。
> **后续**：2026-12-27 的编辑器外壳 / 全局面板 UI 重构（主题、停靠标签、层级/检查器/内容/控制台/首页、文案收敛）见 [39-editor-ui-redesign.md](39-editor-ui-redesign.md)（提交 `bb473f5`）。
> **日期**：2026-12-26
> **代码基线**：分支 `main`，提交 `f3f49a2`（`chore: remove unused template projects`），交接时工作区干净。本次实施起点为 `018cbdb`（计划文档提交）；实际提交见第 14 节。
> **适用读者**：接手实施本重构的工程师或 Agent。本文自包含，不需要当前对话上下文。
> **阅读前提**：先读根目录 [CONTRIBUTING.md](../../CONTRIBUTING.md)（环境、构建顺序、已知回归基线）和 [15-editor.md](15-editor.md)。

---

## 1. 已确认的决策与硬约束

用户已确认按推荐方案执行，三项架构决策不再重议：

1. **代码只放 `StoneEngine.Editor` 程序集内部**（`UI/PropertyEditors/`，命名空间 `StoneEngine.Editor.UI.PropertyEditors`）。不进 `StoneEngine.Core`，不进 `StoneEngine.ImGui`，不新建 csproj/程序集。
2. **前 7 个重构阶段严格保持现有视觉样式、实时预览时机和撤销粒度**。把“拖拽一次只产生一条 Undo”的手势合并放进第 8 步，作为独立的 **opt-in 行为改进提交**。
3. **迁移期不顺手统一底层存储与撤销栈**：
   - 不把 `GuiPropertyDef`、`GraphParamDef`、PPEF 参数强转成 `[SceneProperty]`，也不改它们的持久化格式；
   - 不把 Graph/Canvas 的命令合并到场景 `CommandStack`；
   - 不改场景 JSON（`.scene.json`）结构、字段名、默认值省略规则。

### 1.1 协作与 Git 纪律（用户明确要求）

- **每个重要更改独立 Git 提交**：阶段边界即提交边界；纯重构提交绝不夹带行为变更修复，小修复若必须前置则单独提一个 `fix(editor): ...` 提交并写清原因。
- 禁止 `git commit --no-verify`，禁止为了“顺手干净”格式化未触碰代码块。
- 每次提交前后执行 `git status --short`；暂存时**按明确文件路径 `git add <path>`**，不要用 `git add -A` 把日志、截图、`.temp/`、`imgui.ini` 带进去（`bin/`、`obj/`、日志、截图均不入库）。
- 建议分支：`feat/editor-property-fields`（从 `main` 切出）；若用户现场指示直接提交在 `main`，沿用本文相同的提交拆分。
- 实证优先：每个阶段收尾必须跑构建 + 自检，并保留真实命令输出；说“通过”必须有退出码或 PASS 计数证据。每阶段至少做一次“故意破坏映射 → 测试报错 → 恢复”的保护栏有效性验证（可在开发过程中做，不要提交破坏版本）。

---

## 2. 源码事实基线（实证锚点）

> 下文行号均以基线提交 `f3f49a2` 为准。开始改某个文件后行号会漂移，后续以**类型名/方法名**为锚点，不要照旧行号盲改。

### 2.1 已存在、可直接复用的底座

| 能力 | 位置 | 关键契约 / 现状 |
|---|---|---|
| 场景属性标注 | `src/Engine/StoneEngine.Core/ScenePropertyAttribute.cs:11` | `Label`、`HoverTip`、`Category`、`Order`、`Min`、`Max`、`Step`、`AssetType`、`EnabledWhen`、`SyncProperties`、`GetterMethod`、`SetterMethod` |
| 场景属性元数据快照 | `src/Engine/StoneEngine.Core/ScenePropertyInfo.cs:80` | `ScenePropertyInfo`（record）；`CanWriteEffective`、`CanReadEffective`、`CustomGetter/Setter`；`Hint` 默认 `""`；`HoverTip` 对应 `(?)` 悬停 |
| 条件启用比较器 | `src/Engine/StoneEngine.Core/ScenePropertyInfo.cs:135` | `ScenePropertyEnabledWhen.Compare(current, declaredType, negate, valueStr)`；`EnabledWhen` 面板解析逻辑在 `InspectorPanel.EvaluateEnabledWhen` |
| 形态判定与反射读写 | `src/Engine/StoneEngine.Core/ScenePropertyInfo.cs:205` 起 | `ScenePropertyReflection`：`GetProperties(Type)`、`ClassifyPropertyType`（Scalar/Sequence/Nested）、`GetValue/SetValue`（走 CustomGetter/Setter）、`ScenePropertyKind` |
| Flags 枚举纯逻辑 | `src/Engine/StoneEngine.Core/ScenePropertyFlags.cs:19` | `ScenePropertyFlags`：`ToggleFlag(object? value, Type enumType, FlagOption option)` 等；UI 弹窗目前私有在 `InspectorPanel` |
| 动态数值范围 | `IScenePropertyRangeProvider`（Core） | 由 `InspectorPanel.ResolveNumericRange` 调用；新组件通过回调/服务接口接入，不要让纯控件引用场景节点 |
| 场景 JSON 值转换 | `StoneEngine.SceneAssets.SceneAssetSerializer` | `ValueToClr(JsonElement, Type)`、`ValueToJson(object?, Type)`；场景属性值快照深拷贝优先用它往返，不用 `object.MemberwiseClone` |
| 场景属性读写入口 | `src/Editor/StoneEngine.Editor/EditorApp.NodeOps.cs:437-845` | `GetProperty(nodeGuid, typeKey, propName)`、`SetProperty(...)`（非播放态 `Commands.Execute(new ChangePropertyCommand(...))`）、`SetProperties(...)`、`public void ApplyPropertySilent(nodeGuid, typeKey, propName, value)`（`:785`，直接落文档+模板覆盖+live setter+SyncProperties，**不压撤销栈**；`IsPlaying` 时只改 live 不写文档） |
| 命令栈与值命令 | `src/Editor/StoneEngine.Editor/Commands/EditorCommands.cs:10-190` | `IEditorCommand`（`Name/Do/Undo`）；`CommandStack.Execute`（调 `Do` 入栈）、`Push`（变更已先行应用时入栈，不重放 `Do`）；`ChangePropertyCommand`、`BatchPropertyCommand`。**无事务/合并 API**。 |
| GUI 属性 schema | `src/Engine/StoneEngine.GUI/GuiPropertySchema.cs:13-135` | `GuiPropertyKind`：`Bool/Int/Float/Text/Color/Enum/Asset/Template/MultiLine`；`GuiPropertyDef`（字符串存储，`DefaultValue` 不落资产、`OmitWhenDefault`、`Reset`、`NotWritable`、`Group`、`VisibleWhenKey/Value`、`Apply/ReadColor`） |
| GUI 值写入 | `src/Engine/StoneEngine.GUI/GuiPropertySchema.cs:915` | `GuiPropertySchema.SetValueAndApply(GuiNodeData node, GuiPropertyDef def, string? value, Control? live, GuiTextureResolver? textures = null)`；空串时按 `Reset`/`DefaultValue`/清空控件逻辑处理 |
| GUI 撤销与 TrackEdit | `src/Editor/StoneEngine.Editor/Gui/GuiCommands.cs:147`、`UI/GuiEditorPanel.cs:1253-1360` | `GuiValueCommand<T>(string name, T before, T after, Action<T> apply, GuiChangeKind change = GuiChangeKind.Properties)`；`GuiEditSession.Commands`（`Execute`/`Push`）+ `_session.NotifyProperties()`；`TrackEdit` 在 `IsItemActivated` 记值、`IsItemDeactivatedAfterEdit` 时 `Push` |
| 图参数 schema | `src/Editor/StoneEngine.Editor/UI/Graph/GraphParamSchema.cs:9-76` | `GraphParamDef`（`Name/Label/Kind/Default(string)/Min(float)/Max(float)/EnumOptions/ValueTypes/Operators/EventScopes/BuiltinEvents/ValueOptionalModes/AssetKind/Tooltip`）；`GraphEnumOption(Value, Label)` |
| 九宫格控件 | `src/Editor/StoneEngine.Editor/UI/NineSliceEditor.cs:15-112` | **已是纯 UI 好样本**：`NineSliceEditor.Draw(id, textureHandle, texW, texH, ref border, ref dragEdge)` 返回 `bool changed`，不碰模型/撤销；`dragEdge` 由调用方跨帧持有 |
| 色块行 | `src/Editor/StoneEngine.Editor/UI/EditorUiKit.cs` | `EditorUiKit.ColorRow(...)`（色块+弹窗+Hex+透明/复位）与 `ToHex`；外部调用仅 1 处，`ThemeEditorPanel.cs:412` 另有一份私有实现。注意 `ToHex` 当前字节顺序有 `#AARRGGBB` 类口径问题，迁移时默认保留原样，修正另提 |
| 资产目录 | `src/Editor/StoneEngine.Editor/Data/AssetCatalog.cs:15-127` | `AssetCatalog.AssetEntry(RelativePath, Name, Uri, Extension, Kind)`；`Name` 是去扩展名的相对路径（**持久化写它**），`DisplayName => Path.GetFileName(RelativePath)`（**显示用它**）；`Assets`、`AssetsOf(kind)` |
| 资产专用编辑器 | `Data/AssetEditorRegistry.cs` | 按 `AssetKind` 查询是否有专用编辑视图；Graph Asset 与 Inspector 的资源「编辑」按钮用它决定是否显示 |
| 节点级区块扩展 | `NodeInspectorSections` / `INodeInspectorSection` | 扩展的是整个节点区块（如 `TileMapInspectorSection`、`CanvasNodeInspectorSection`），**保留不动**，不等于字段 Drawer |
| 后处理参数模型 | PPEF `PpefEffect` / `PpefParameter` | `parameter.Name / Type / DefaultValue`，`effect.Values` 字典、`effect.SetParameter(name, value)` |

### 2.2 重复实现的实证位置

| 位置 | 重复内容 | 规模/特殊点 |
|---|---|---|
| `UI/InspectorPanel.cs`（2879 行） | `DrawProperty`（`:1107-1369`）、`EditValueInPlace`（`:1685-1747`）、`DrawEnumEditor/DrawFlagsEnumEditor`（`:1759-1842`）、`DrawAssetCombo`（`:2019-2214`）、`RowLabel`（`:2515`） | `DrawProperty` 支持 Float/Double/Long/Int/Bool/AssetString/String/RenderLayer/Enum/Flags/Color/Vector2/3/4/Size2/Size2F/Rectangle 等；`EditValueInPlace` 少 `Rectangle`（导致 `List<Rectangle>` 元素只能增删不能改数值）、不读 Min/Max/Step/AssetType |
| `UI/EngineSettingsPanel.cs` | 平行 `DrawProperty`（`:536-690`） | 不支持 Flags/AssetType/HoverTip/EnabledWhen；`:560` 重新引入 `(int)info.Min` 在 `double.MaxValue` 下溢出为 `int.MinValue` 的旧 Bug；直接写 `settings.Components[key][name]` JSON，草稿应用才生效 |
| `UI/GuiEditorPanel.cs` + `.Overrides.cs` | `TextField/MultilineTextField/IntField/FloatField/BoolField`（`:1278-1360`）与 `Overrides` 内另一套 `TextRow/FloatRow/ColorRow`（`:216-365`） | 两套平行实现；`TrackEdit` 末尾调用只看最后一个 ImGui item |
| `UI/ParticleEditorPanel.cs` | `FloatProp/FloatRow/Vector3Prop/ColorRow/EnumRow`（`:1497-1615`）+ 曲线/渐变 ImDrawList 编辑器（`:1130-1490`） | 模型是 `ParticleEmitterData`（无参数字段 `[SceneProperty]`，写 `emitter[field]` 后必须 `emitter.Normalize()`）；曲线数据用自定义 `JsonConverter`，**不改模型落盘格式**；`CurveKeyRows` 删除分支在 `:1321` 提前 `return` 漏 `ImGui.PopID()` |
| `UI/PostProcessingPanel.cs` | `DrawPpefProperty`（`:459-539`）+ `DrawPostFloat/DrawPostInt/DrawPostBool`（`:766-797`） | `TableRow` 双列布局，固定 `_propertyValueWidth`；改值后 `Dirty = true` |
| `Canvas/CanvasNodeInspectorSection.cs` | `DrawFloat`（25 处调用）、`DrawVector`、`DrawRect`（`:845-918`） | 值在 `CanvasCommand` 可变字段上，`session.MarkDirty()` 改图，撤销依赖 `TrackGesture(session)`（`:1186`：`IsItemActivated → session.BeginGesture()`、`IsItemDeactivatedAfterEdit → session.EndGesture()`）。已有九宫格组合行在 `DrawRect` 末尾调 `TrackGesture` 追踪到最后一个按钮的坑 |
| `UI/Graph/GraphEditorPanel.cs` | `DrawParamRow/DrawParamField`（`:2114-2235`）+ `DrawConditionValue`（`:1991-2066`） | 值写进字符串字典 payload；`TrackEdit`（`:2306`）与 `TrackDomainEdit`（`:2323`）各自处理快照与 dirty；Graph 参数 Bool 画成 true/false 下拉，条件 Bool 画成 Checkbox；枚举值是存储名 `EnumOptions.Value`、显示 `Display` |
| 其它 | `UI/ThemeEditorPanel.cs`、`UI/TrackEditorPanel.cs`、`UI/AnimEditorPanel.cs`、`AI/AIWorkbenchPanel.*`、`Tilemap/TileMapInspectorSection.cs`、各 `*Dialog.cs` | Anim 关键帧值修改**故意不入撤销栈只 MarkDirty**；TileMap 图层属性直接写 `.setmx` 立即持久化；AI Chase 有局部 `DrawFloatRow`；TileMap 掩码 Flags 中文下拉在 `TileMapInspectorSection.cs:414-435` |

### 2.3 场景 `SetProperty` 链路的副作用（绝不能绕开）

`EditorApp.ApplyPropertySilent`（`EditorApp.NodeOps.cs:785` 起）一次调用会完成：

1. 非播放态写模板覆盖表（`TryWriteTemplateOverride`）+ 写 `SceneComponentData.Properties` JSON（或移除 null 键）+ `Workspace?.MarkDirty(ActiveSceneNode)`；
2. `RefreshReferenceClonesForScene(ActiveSceneNode, reload: true)`（父场景改值同步子场景引用克隆）；
3. 写 live 组件（`ScenePropertyReflection.SetValue`，走 `CustomSetter`——点光/聚光/方向光/贴图光的颜色、位置等都依赖它，且开关有保护时序）；
4. `SyncDerivedProperties(comp, liveComp, type, info)`（处理 `SyncProperties`，方向 live → 文档，播放态跳过）以及 `liveComp is Sprite` 等特判同步。

**结论**：纯控件层绝不能直接调 `PropertyInfo.SetValue`、也不能只改 `comp.Properties` JSON。所有场景属性写入必须经 `ScenePropertyBinding` 回到上述入口。

---

## 3. 已知缺陷处理边界（防止重构夹带行为变更）

| 缺陷 | 迁移期处理原则 | 归属 |
|---|---|---|
| `InspectorPanel.cs:1131` 禁用态点「还原」直接 `return` 漏 `EndDisabled()` | 新 `PropertyRowChrome` 用 `try/finally` 保证配对，**天然修好**，并补自检断言 | 随阶段 2/3 重构提交说明（仅 Stack 配平，正常视觉不变） |
| `EngineSettingsPanel.cs:560` `(int)info.Max` 溢出 | 所有 int 控件统一走共享 `ToIntBound`，天然修好，补纯逻辑测试 | 随阶段 1/3 提交说明 |
| `ParticleEditorPanel.CurveKeyRows` 漏 `PopID()` | 抽到纯控件时改用 `try/finally { PopID(); }` | 随阶段 6 提交说明 |
| `long` 用 `InputText` 每次输入都拿原 long 格式化回填，导致输不进多位数/负数中间态 | `NumericField` 对 `long`（以及 `Text`）提供按 `FieldTransientState` 持有的文本草稿；但 Inspector 的 `long` 草稿改动会影响交互手感，**首期先抽 `FieldState` 支持，默认行为按现有测试核对**，若改为“缓冲合法才提交”放独立 `fix(editor)` 提交 | 可选独立修复 |
| `ScriptField` 反射放行 `Color/Vector2/Vector3/List` 但面板只画 6 类 | 首期 `ScriptFieldBinding` **只映射现有 6 类**，其余继续显示原“不支持”文本；补齐另提需求 | 不随重构改 |
| `EditorUiKit.ToHex` 字节顺序非 `#RRGGBBAA` | `ColorField` 加 `HexFormat` 选项，各面板迁移时传原行为；全仓统一 `#RRGGBBAA` 另提 | 不随重构改 |
| 嵌套/容器标签画两层（RowLabel + CollapsingHeader） | `SequenceField/NestedField` 保留 `ShowCollapsingHeader` 样式选项，迁移时传 `true` 维持原外观；统一去重外观另提 | 不随重构改 |
| GUI schema `Bool` 直接 `Execute` 入撤销而部分 `BoolField` 不走 `TrackEdit`、Graph 条件 Bool 无 `TrackEdit` | `GuiSchemaBinding` 的 `CommitPolicy` 严格照抄原分支行为；统一 GUI Bool 撤销策略另提小修复 | 不随重构改 |
| Graph / Canvas 图元属性撤销混入场景 `Commands` 栈 | 不在本重构处理；`CanvasPropertyBinding` 继续使用 `CanvasEditSession` 自身手势快照，与现状一致 | 另立提案 |
| `ClassifyPropertyType` 白名单细节（如 `ulong`/`Vector4` 判定、嵌套集合边界） | 不改 Core 元数据判定 | 另立元数据提案 |
| `ConsoleVerify` 有 `FAIL` 仍可能退出码 0 | 不改工具退出码逻辑；所有阶段验证脚本/人工必须同时检查日志 `FAIL` 行 | 验证流程约束 |

---

## 4. 目标架构与分层职责

```
面板编排层（各 Panel / InspectorSection）
  只决定：画哪些字段、分组顺序、面板外壳（表格/折叠头/卡片）、选择哪个 Binding 与样式档
        │ IPropertyBinding（元数据 + Get/Preview/Commit + 快照比较）
行容器与协调层（PropertyFieldHost + PropertyEditCoordinator + DrawerRegistry）
  RowChrome（标签/(?)/EnabledWhen 禁用/模板覆盖还原/Nullable 开关/异常隔离/PushID）
  CommitPolicy 状态机；统一 try/finally 配对；按描述符分发 Drawer
        │ PropertyFieldContext -> PropertyFieldResult
纯控件层（IPropertyFieldDrawer 实现们，不依赖 EditorApp）
  Bool / Numeric / Text / Enum / Flags / Choice / Vector / Color / Asset / Collection / ...
  只调 ImGui + 纯函数 + 窄服务接口；输入值与配置，输出 Value + 聚合交互 Phase
        │ 值与字符串/Hex/Vector 互转（PropertyValueConverter）
适配层（Bindings/ + Services/）
  ScenePropertyBinding / EngineSettingsBinding / GuiSchemaBinding /
  ScriptFieldBinding / DelegatePropertyBinding<T> / GraphParamBinding
  把预览/提交/撤销/dirty/快照深拷贝/资产候选桥接到现有模型与会话
```

### 4.1 分层红线

| 层 | 允许做 | 禁止做 |
|---|---|---|
| 纯控件（`Fields/`） | 画 ImGui 控件、算范围/格式、管理控件内部跨帧 UI 草稿、读 `IPropertyEditorServices` 候选列表 | 引用 `EditorApp`、`SceneNodeData`、`CommandStack`；写 `comp.Properties`；直接 `Commands.Execute/Push`；标 dirty；弹业务确认框写资产 |
| 协调层（Host / Coordinator） | 画行标签与外壳、算 `IsEnabled`、管理会话基准值与 `FieldTransientState`、决定何时调 `ApplyPreview/ExecuteCommitted/PushAppliedCommit`、隔离单字段异常 | 写死某业务类型（如 `ParticleEmitterData` 的 FullName 字符串判断）；吞掉 `PopID/EndTable/EndChild` |
| Binding 适配（`Bindings/`） | 读写具体 Store、快照深拷贝、值相等比较、调用 `SetProperty/ApplyPropertySilent/SetValueAndApply`、压对应撤销栈、触发 `NotifyProperties/MarkDirty` | 直接调 ImGui 画控件（特殊行按钮动作除外） |
| 面板 | 选字段集、分组排序、提供外层表格/折叠头、接 `CustomDrawer` 和语义动作（重置、移除材质等批量操作） | 继续为通用标量/bool/text/enum/vector/color 手写裸 `ImGui.DragFloat/InputText/Checkbox/Combo/ColorEdit4` |

---

## 5. 核心接口与数据结构契约

以下是**契约级设计稿**。实现时可以微调命名或补充构造函数/record 位置参数，但语义和边界不得偏离；完整面板实现不在本文范围。

### 5.1 枚举与基础模型（`PropertyFieldModels.cs`）

```csharp
using System;
using System.Collections.Generic;
using System.Numerics; // 仅用于 ImGui 向量参数；业务 XNA 类型转换放 Converter
using ImGuiNET;

namespace StoneEngine.Editor.UI.PropertyEditors
{
    public enum PropertyFieldKind
    {
        Bool, Int, Long, Float, Double,
        String, MultilineText,
        Enum, Flags, Choice,
        Asset, Color,
        Vector2, Vector3, Vector4, Size2, Size2F, Rectangle,
        Sequence, Nested, ReadOnlyText, Custom
    }

    public enum FieldEditPhase
    {
        None,     // 本帧值未变化
        Preview,  // 连续编辑中（Drag 拖动、InputText 击键、ColorPicker 拖动）
        Commit,   // 离散提交（Checkbox、下拉选中、清除按钮）或连续手势结束
        Cancel    // 取消（弹窗关闭放弃等，首期可保留枚举值）
    }

    public enum FieldCommitPolicy
    {
        ExecuteImmediate, // 每次值变化立即走 ExecuteCommitted（场景 SetProperty 现状）
        PreviewThenPush,  // 预览期间 ApplyPreview，手势结束时 PushAppliedCommit（GUI TrackEdit / Canvas 手势）
        DraftOnly         // 只 ApplyPreview + NotifyDirty，不产生撤销（Theme / Anim / EngineSettings）
    }

    public enum NumericFieldMode { Drag, Input, Slider }

    public enum VectorRowLayout { StackedComponents, HalfRowPairs, NativeDragN }

    public enum ColorRowLayout { DirectColorEdit, SwatchPopupRow }

    public sealed record PropertyChoice(
        string Value,
        string Label,
        string? Group = null,
        string? Tooltip = null);

    public sealed record AssetCandidateItem(
        string StoredValue,      // 写进属性的值（如 AssetEntry.Name）
        string DisplayLabel,     // 下拉显示（如 DisplayName 或 方法名）
        string? Tooltip = null,
        bool IsCurrentMissing = false,
        nint ThumbnailHandle = 0);
}
```

### 5.2 描述符与样式选项

`PropertyFieldDescriptor` 只放**与模型语义相关**的元数据；`PropertyFieldOptions` 放**视觉与交互排布**选项，避免把面板排版硬编码进模型元数据。

```csharp
public sealed record PropertyFieldDescriptor
{
    public required string Key { get; init; }           // 稳定属性键（如 "Speed"、"fontSize"），不含 ##Id 或计数
    public required string Label { get; init; }         // 显示标签
    public required Type ValueType { get; init; }       // 已解包 Nullable 的类型；Choice 时通常为 typeof(string)
    public required PropertyFieldKind Kind { get; init; }
    public Type? NullableUnderlyingType { get; init; }  // 原 Nullable<T> 的底层类型，非可空为 null

    public double Min { get; init; } = double.MinValue;
    public double Max { get; init; } = double.MaxValue;
    public double Step { get; init; }
    public string? Format { get; init; }                // 如 "%.3f"；null 由样式/类型默认决定
    public int MaxLength { get; init; } = 512;
    public string? Hint { get; init; }                  // InputTextWithHint 提示
    public string? HoverTip { get; init; }
    public string? Category { get; init; }
    public int Order { get; init; }

    public bool IsReadOnly { get; init; }
    public bool IsEnabled { get; init; } = true;        // EnabledWhen 求值结果由 Binding 提供
    public bool IsNullable { get; init; }

    public ScenePropertyAssetType AssetType { get; init; } = ScenePropertyAssetType.None;
    public string? AssetKindFilter { get; init; }       // 非 SceneProperty 体系的资源类型键（GUI Asset/Template、Graph Asset）
    public string? CallbackCandidateKind { get; init; } // "EventCallback" / "TimerCallback" 等脚本方法候选来源
    public string? HostComponentTypeKey { get; init; }  // RenderLayer 过滤/场景候选过滤用宿主类型 key

    public IReadOnlyList<PropertyChoice>? Choices { get; init; } // string 候选（GUI Options、Graph EnumOptions 等）
    public Type? EnumType { get; init; }                // CLR enum 类型（Enum/Flags）
    public string? CustomDrawerKey { get; init; }       // 显式指定特殊 Drawer（优先于类型/Kind）
}
```

`PropertyFieldOptions` 建议字段（**默认值服务于 InspectorStacked 样式**）：

- 布局档：
  - `FieldRowStyle RowStyle`：`InspectorStacked`（近白标签在上、`(?)` 图标、全宽控件）/ `MutedStacked`（`TextDisabled` 标签在上、`SetNextItemWidth(-1f)`）/ `TableRowValueOnly`（不画标签，只画值单元格，供 `BeginTable` 右列用）/ `InlineFixedLabel`（固定标签列宽，供对话框用）。
  - `VectorRowLayout VectorLayout`：默认 `StackedComponents`（Inspector 现状：每行 `X` + DragFloat `##X`）；`HalfRowPairs` 供半宽两列场景；`NativeDragN` 供材质参数 `DragFloat2/3/4` 单行模式。
  - `NumericFieldMode NumericMode`：默认 `Drag`（注意：Inspector 的 `double` 当前用 `InputDouble`，因此 `ScenePropertyBinding` 或 Inspector 适配层要为 `double` 指定 `NumericMode = Input`）。
  - `ColorRowLayout ColorLayout`：默认 `DirectColorEdit`；`SwatchPopupRow` 对应 `EditorUiKit.ColorRow` 外观（GUI/Overrides/Theme 用）。
  - `bool ShowBoolYesNoSuffix`：GUI `BoolField` 复选框后带 `是/否` 灰字，默认 false，GUI 传 true。
  - `bool ShowClearButton`（Nullable 可空时）：Inspector 在标题行画 `清除` 按钮，默认 true。
  - `bool ShowRevertOverrideButton`（模板覆盖时）：默认 true，外观沿用 Inspector 的 `还原`。
- ImGui 原样参数透传（**迁移时必须从原代码行 1:1 抄录 flags/格式字符串，不要凭记忆另写一套**）：
  - `ImGuiColorEditFlags ColorFlags`（Inspector 与 PPEF 的 `ColorEdit4` flags 不同，迁移时逐个核对）；
  - `ImGuiInputTextFlags InputTextFlags`；
  - `float? ExplicitControlWidth`（如 PPEF `_propertyValueWidth`；null 时用 `-1f` 或样式默认）；
  - `bool AllowEmptyAsset`（资产下拉是否有「（无）」，默认按现有 `DrawAssetCombo` 对应 `AssetType` 的规则映射，不统一放开）。
- 其它：`string? FormatOverride`、`bool SuppressRowSpacing`（紧凑表格行 true）、`string? HexFormatHint`。

### 5.3 控件上下文、结果与瞬态状态

> 用普通 `readonly struct`（不要用 `ref struct`），方便在 lambda/局部函数里捕获。

```csharp
public readonly struct PropertyFieldContext
{
    public required string Id { get; init; }                     // 稳定唯一 ID（外层已 PushID 时可用 "##v"）
    public required PropertyFieldDescriptor Descriptor { get; init; }
    public object? Value { get; init; }                          // 当前值（CLR 值；Choice/Enum 转换见第 5.6 节）
    public PropertyFieldOptions Options { get; init; }
    public IPropertyEditorServices Services { get; init; }
    public IFieldTransientState State { get; init; }             // 已由 Host 按 Scope+Target+FieldKey 隔离好的槽位
}

public readonly record struct PropertyFieldResult(
    object? Value,
    bool ValueChanged,
    FieldEditPhase Phase,
    bool GestureEnded)
{
    public static readonly PropertyFieldResult Unchanged =
        new(null, false, FieldEditPhase.None, false);
}

public interface IPropertyFieldDrawer
{
    string Key { get; }                                          // 如 "builtin.float"、"builtin.asset"
    bool CanDraw(PropertyFieldDescriptor descriptor);
    PropertyFieldResult Draw(in PropertyFieldContext context);  // 内部聚合所有子控件状态，返回聚合结果
}
```

`IFieldTransientState` 是**极简键值槽**（`TryGet<T>(string slot, out T value)`、`Set<T>(string slot, T value)`、`Clear()`），由 Host 持有并按 `ownerScopeKey + targetStableId + fieldKey` 分桶：

- `ownerScopeKey`：宿主面板实例标识（如 `"Inspector"`、`"EngineSettings"`、`"GuiEditor"`）。
- `targetStableId`：`node.Guid.ToString("N")`、资产 URI、`GuiNodeData` 稳定 ID、Graph 节点稳定 ID；**禁止用 `object.GetHashCode()` 或列表下标**。
- 当 Host 发现本帧 `ScopeKey` 与缓存不同（切换选中节点/资产）时，直接切换到新桶或清理旧桶；外部 Undo/Redo 或文档重载后可通过 `binding.GetRevision()`（可选 `long` 版本戳）丢弃旧文本草稿。

**控件内部聚合 `ValueChanged / Phase / GestureEnded` 的规则（这是消灭 TrackEdit 错绑的关键）**：

- `Checkbox`：ImGui 返回 true → `ValueChanged = true, Phase = Commit`。
- 下拉/枚举/Flags/资产选择：选定一项或「清除」→ `ValueChanged = true, Phase = Commit`（Flags 弹窗内勾选一项立即生效，同现有 Inspector 行为）。Flags 的「全选/清空/预设」按钮 → `ValueChanged = true, Phase = Commit`。
- `DragFloat/DragInt/Slider`：本帧控件返回 true → `ValueChanged = true, Phase = Preview`；同时由控件内部记录上一帧 `wasActiveLastFrame`，当 `wasActiveLastFrame && !anyItemActiveThisFrame` 时输出 `GestureEnded = true`（**必须独立成字段，不能只用 `Phase == Commit`**，因为 ImGui `DragFloat` 松手那一帧返回 `false`，否则外层永远收不到结束事件）。
- 多分量控件（Vector2/3/4、Rectangle、Color+Alpha）各自跟踪 `anyItemActiveThisFrame` 与 `anyItemWasActiveLastFrame`，统一汇总成一个 `GestureEnded`，外部 Host 不需要也不允许再调 `IsItemDeactivatedAfterEdit()`。
- `InputText/InputTextMultiline`：ImGui 返回 true → `ValueChanged = true, Phase = Preview`；焦点离开（`wasActiveLastFrame && !IsItemActive()`）→ `GestureEnded = true`。是否把文本变更实时预览由 Binding 决定（原 `InputText` 是实时预览，保持）。
- 按钮类（清除、还原、重置）：点击当帧 → `ValueChanged = true, Phase = Commit, GestureEnded = false`（未改变值的纯动作如「还原」由外层按钮直接调 `ITemplateRevertibleBinding.RevertOverride()`，不占 `Value` 通道）。

### 5.4 存储适配接口（Binding）

```csharp
public interface IPropertyBinding
{
    PropertyFieldDescriptor Descriptor { get; }
    object? GetValue();
    object? SnapshotValue(object? value);        // 深拷贝隔离引用（默认实现：不可变标量直接返回；可变对象 JSON 往返）
    bool ValuesEqual(object? a, object? b);      // 值/内容相等（不能用 List 的引用 Equals）
    void ApplyPreview(object? value);            // 实时生效（或改草稿），不新增撤销记录
    void ExecuteCommitted(object? before, object? after, string label); // 立即执行并入撤销（或未压栈目标的原行为）
    void PushAppliedCommit(object? before, object? after, string label); // 预览已生效，把(before,after)补进撤销栈
    void NotifyDirty();                          // DraftOnly 模式标脏/通知预览
    long GetRevision() => 0;                     // 可选：外部 Undo/重载导致模型版本变化时递增，用于丢弃旧草稿
}

// 可选：模板覆盖还原（由 Host 检查并渲染「[覆盖]」+「还原」）
public interface ITemplateRevertibleBinding
{
    bool IsOverridden { get; }
    string? OverrideTooltip { get; }
    void RevertOverride();
}

// 可选：多属性原子提交（九宫格四边、换纹理联动边距、批量语义动作）
public interface IAtomicMultiFieldBinding
{
    void ExecuteBatch(IReadOnlyList<(string FieldKey, object? OldValue, object? NewValue)> changes, string label);
}

// 可选：宿主已有手势括号 API（如 CanvasEditSession.BeginGesture/EndGesture）
// 实现本接口时，Coordinator 在 PreviewThenPush 下优先调手势括号，不再自行 Push 命令，避免双份撤销记录。
public interface IGestureBracketBinding
{
    void BeginGesture();
    void EndGesture(bool commit);
}
```

建议提供一个抽象基类 `PropertyBindingBase` 实现默认 `SnapshotValue`（值类型/字符串直接返回，其它经 JSON 序列化往返）和默认 `ValuesEqual`（`object.Equals` 外对 `IList` 做元素递归比较），各具体 Binding 继承它覆盖读写方法。

`IPropertyEditorServices`（纯控件可见的窄服务接口，由 Editor 宿主实现）：

- `IReadOnlyList<AssetCandidateItem> GetAssetCandidates(PropertyFieldDescriptor descriptor)`：封装 `Catalog` 按 `AssetType` 或 `AssetKindFilter` 过滤、脚本回调方法候选枚举；当前存储值不在列表时由控件/服务合并返回 `IsCurrentMissing = true` 的占位项（**不自动改写属性值**）。
- `void OpenOrPreviewAsset(string storedAssetValue)`：走 `AssetEditorRegistry` / 面板现有打开逻辑。
- `bool TryGetAssetThumbnail(string storedAssetValue, out nint handle)`：供 GUI 缩略图选项使用（可空实现返回 false）。
- `IReadOnlyList<FlagPresetItem> GetFlagPresets(PropertyFieldDescriptor descriptor)`：Flags 预设（如碰撞层常用组合），来自现有 Inspector Flags 预设表。
- `string FormatReadOnly(object? value, Type type)`：复用现有 `FormatReadOnlyValue` 格式化逻辑。

### 5.5 `PropertyEditCoordinator` 状态机（伪代码规范）

协调器按单个字段会话键 `sessionKey = ScopeKey + "|" + TargetStableId + "|" + Descriptor.Key` 维护 `{ BaselineBefore, HasActiveSession, LastKnownValue }`。每帧流程：

1. `beforeFrame = binding.GetValue()`（在任何 `ApplyPreview` 之前读取！）。
2. 绘制 `PropertyRowChrome`（含 `PushID`、`BeginDisabled` 配对 `try/finally`、覆盖标签/还原、Nullable 清除、只读分支、逐字段 `try/catch`）。
3. 拿到控件返回 `result = (Value, ValueChanged, Phase, GestureEnded)`：
   - **`ExecuteImmediate`**（场景 `SetProperty` 默认）：
     - `if (ValueChanged && !binding.ValuesEqual(beforeFrame, result.Value))` → 调 `binding.ExecuteCommitted(beforeFrame, result.Value, label)`。
     - 不缓存跨帧 `_before` 作为 oldValue（这样即使中途外部刷新也不会把撤销 old 写错）。`GestureEnded` 在此策略下忽略。
   - **`PreviewThenPush`**：
     - 会话未激活且出现 `ValueChanged || Phase == Preview`：
       - 若 Binding 实现了 `IGestureBracketBinding` → 调 `BeginGesture()`，记 `HasActiveSession = true`；
       - 否则记 `BaselineBefore = binding.SnapshotValue(beforeFrame)`、`HasActiveSession = true`。
     - `if (ValueChanged)` → `binding.ApplyPreview(result.Value)`（若 `IGestureBracketBinding` 自行在 setter 里 `MarkDirty`，确保这里也触发对应 MarkDirty/Notify）。
     - 结束条件 = `GestureEnded || result.Phase == FieldEditPhase.Commit（无 Preview 直接 Commit 的离散项）`：
       - 若 `HasActiveSession`：
         - `IGestureBracketBinding` → `EndGesture(commit: true)`；（但若本帧只有离散 Commit 且控件已直接改了模型，必须保证 Binding 实现不要重复改值——约定：PreviewThenPush 下控件只返回新值，不自己改模型）。
         - 普通 Binding：`after = result.ValueChanged ? result.Value : binding.GetValue()`；若 `!ValuesEqual(BaselineBefore, after)` → 调 `PushAppliedCommit(BaselineBefore, SnapshotValue(after), label)`。若离散控件没走 Preview 只返回一次 `Commit`，则 `before = BaselineBefore`（进入时捕获的 `beforeFrame`），先 `ApplyPreview(after)` 再 `PushAppliedCommit(before, after)`，逻辑闭环。
         - 清理 `HasActiveSession = false`。
   - **`DraftOnly`**：
     - `if (ValueChanged)` → `binding.ApplyPreview(result.Value)` + `binding.NotifyDirty()`。
4. 若 `!binding.IsEnabled` 或只读：由 RowChrome 处理（`BeginDisabled` / 只读文本），且若发现该字段有残留 `HasActiveSession` 而目标已切换，直接丢弃旧会话（不跨目标 `Push` 命令）。

**多字段批量原子动作**（例如九宫格四个数值同时改、材质移除清 5 字段）：不要逐字段调 `ExecuteCommitted`，由面板语义动作收集 `(Name, Old, New)` 后调 `binding` 批量入口（场景走 `_app.SetProperties` 或 `BatchPropertyCommand`），纯重构阶段保持这些专用按钮原有实现即可。

### 5.6 值转换职责（`PropertyValueConverter`）

所有转换集中放纯静态类，配合 `SceneAssetSerializer`（场景类型）和 `InvariantCulture`：

| 来源类型 | 控件使用的中间值 | 转换规则 |
|---|---|---|
| `float` / `double` / `int` / `long` | 原生数值类型 | `int` 范围上下界必须经过 `ToIntBound(double value, int fallback)`（处理 `double.MaxValue`、超出 `int` 范围、NaN），禁止裸 `(int)` 强转 |
| `string`（普通文本） | `string` | null → `""`；写回用 `string`，长度上限取 `MaxLength`（Inspector 默认 512，long 为 24） |
| `string`（GUI/Graph schema 存储值） | 控件侧强类型值（bool/int/float/enum 名/Color 等）由 `GuiSchemaBinding`/`GraphParamBinding` 用 `PropertyValueConverter.ParseFromString/FormatToString` 转换后再传给纯控件 | **纯控件不处理“字符串存 bool”**，避免控件里出现 `if (fromSchema)` 分支。即：Binding 负责把 schema 字符串转成 `ValueType = typeof(float)` 等真类型描述符，`GetValue` 返回 boxed float，`ApplyPreview(object?)` 内部再格式化为不变文化字符串写回。 |
| CLR 枚举 `Enum` / `Flags` | boxed enum 实例（`EnumType` 指定） | Flags 位运算直接用 `ScenePropertyFlags`（纯逻辑已在 Core） |
| `Choice`（GUI `Options`、Graph `EnumOptions`） | `string`（存的就是 `Choices[i].Value`） | 显示用 `Label`（Graph 用 `GraphEnumOption.Display`）；找不到当前值时保底显示当前字符串或 `(未知)`，不自动改值 |
| XNA `Color` / `Vector4` / GUI Hex 字符串 | 统一 `System.Numerics.Vector4`（RGBA 0..1）进 `ColorField` | 由 `PropertyFieldOptions.ColorFlags` 控制 HDR/无 Alpha 等；Hex 读写口径按面板原逻辑在 Converter 方法中显式命名（如 `ColorToHexLegacy` vs `ColorToHexRgba`），禁用含义模糊的单一 `ToHex` |
| XNA `Vector2/3/4`、`Size2/2F`、`Rectangle` | 对应 XNA 结构体（控件内部拆 `System.Numerics.Vector2/3/4` 调 ImGui 再装回） | `Size2` 是 `int` 宽高（`DragInt2` 或对应步进），`Size2F` 是 float，`Rectangle` 是 `X,Y,Width,Height`（标签明确用 Width/Height 而不是 Z/W，保持 Inspector 原标签习惯） |

---

## 6. Drawer 分发与组件清单

### 6.1 `PropertyDrawerRegistry` 规则

- **实例持有**，不依赖不可清的全局静态字典：由 `EditorUi`（或 `InspectorPanel` 持有、其它面板经 `PropertyEditorContext` 共享）创建一个实例。提供 `Register(IPropertyFieldDrawer drawer)`、`Unregister(string key)`、用于测试/重置的 `ResetToBuiltIns()`。
- **分发优先级**（严格按序，命中即停）：
  1. `Descriptor.CustomDrawerKey` 非空 → 查精确 Key（找不到记一次警告并走后续兜底）；
  2. 精确 `ValueType` 注册的类型 Drawer（如 `ParticleCurve`、`ParticleGradient`、`RenderLayer`）；
  3. `Descriptor.Kind` 映射的内建 Key；
  4. 兜底 `ReadOnlyFallbackDrawer`：画 `TextUnformatted(FormatReadOnly(...))` 或 `（不支持编辑的类型：Xxx）`（文案保持 Inspector 现状）。
- **异常隔离**：Host 对每个字段调用包 `try/catch`，异常输出 `DebugLog.Warn` 并在该行画红字（沿用 Inspector 容错风格），绝不让一个字段异常打断后续字段的 `EndTable/EndGroup/PopID`（异常捕获放在 RowChrome 的 `try/finally` 内部或外层，保证 `finally` 必执行）。

### 6.2 样式档（`FieldRowStyle`）与原外观映射

| 样式档 | 标签与控件外观 | 使用面板（首期默认） |
|---|---|---|
| `InspectorStacked` | `RowLabel` 外观：近白 `Text` 标签 + 可选 `(?)`（悬停显示 `HoverTip`）在上；控件全宽、`##` 隐藏 ID；Vector 每行 X/Y/... 标签在左/前缀，Color 用原 `ColorEdit4` | `InspectorPanel`（注意：保持现在**不显示 Category 折叠分组**的排序输出方式——按 Category/Order/Name 排序但平铺，或按 Inspector 原分组逻辑原样保留） |
| `EngineSettingsRow` | 沿用 `EngineSettingsPanel` 原标签风格与宽度 | `EngineSettingsPanel`（迁移时从 `:536-690` 逐行抄标签/宽度格式，保证截图一致） |
| `MutedStacked` | `FieldLabel`：`TextDisabled(label)` + 悬停 tooltip；下一行 `SetNextItemWidth(-1f)`；Checkbox 带「是/否」后缀 | `GuiEditorPanel`、`ParticleEditorPanel`、`CanvasNodeInspectorSection`（按各面板原细节微调 Width） |
| `TableRowValueOnly` | 不画标签，只画值控件；外层表格列由面板推进 `TableNextRow/TableNextColumn` | `PostProcessingPanel`（PPEF/后处理参数）、`TrackEditorPanel` 值列 |
| `DialogInline` | 固定标签列（如 `Columns` 或固定标签宽度），右列控件 | 各类对话框、AI 工作台局部行 |

> **重要兼容提醒**：不要为了“统一好看”把所有面板强行改成同一种标签颜色/宽度。本次验收标准之一是**视觉截图与原面板一致**。样式差异全部由 `PropertyFieldOptions` 配置吸收。

### 6.3 组件清单（三批交付）

#### 第一批：外壳 + 基础通用字段

| 组件 / Drawer Key | 覆盖 Kind / 类型 | 实现要点与兼容约束 | 替代的旧代码 |
|---|---|---|---|
| `PropertyRowChrome`（Host 内建，非 Drawer） | 所有 | `PushID(TargetStableId + "/" + Descriptor.Key)`；`IsEnabled` false 时 `BeginDisabled` 并在 `finally` 调 `EndDisabled`；`(?)` 图标/文字 tooltip；模板覆盖标签后缀与「还原」；Nullable 标题行「清除」；只读画 `TextUnformatted(FormatReadOnly)`；外层 `try/catch` 保证不跳配对 | `InspectorPanel.RowLabel` + `DrawProperty` 头部逻辑（`:1110-1150`） |
| `BoolField` (`builtin.bool`) | Bool | `Checkbox(id, ref v)`；可选右侧 `SameLine + TextDisabled(v ? "是" : "否")` | Inspector bool、GUI 两套 Bool、Graph Bool（注意 Graph 下拉样式另用选项或 Graph 适配沿用原样） |
| `NumericField` (`builtin.int` / `.long` / `.float` / `.double`) | Int, Long, Float, Double | 支持 Drag/Input/Slider；默认格式与步进完全按目标面板原分支映射（Inspector float：`step = info.Step > 0 ? step : 0.1f`、默认 `"%.3f"`；Inspector int：`step` 合法区间 `(0,1024)` 否则 `1`、范围 `ToIntBound`；Inspector double：`InputDouble` `%.6f`、step `0.01`）；动态范围由 `IPropertyEditorServices` 或 Binding 预先求值后写入 `Descriptor.Min/Max`（简单场景无需服务查询） | Inspector 4 个数字分支、EngineSettings、Particle `FloatProp/Row`、Canvas `DrawFloat`、PPEF 数字、GUI Int/Float、AI Chase、Graph 数值输入 |
| `TextField` (`builtin.text` / `builtin.multiline`) | String, MultilineText | `InputText` / `InputTextMultiline`（多行高度参数化，GUI 现状 96f、buffer 16384）/ `InputTextWithHint`；`long` 等特殊解析失败时不写回非法值 | Inspector string、GUI Text/MultiLine、Overrides TextRow、PPEF Texture 路径文本 |
| `EnumField` (`builtin.enum`) | Enum（非 Flags） | 从 `Enum.GetValues(EnumType)` 构造选项（预览显示当前 `ToString()`，支持 `[Description]`/自定义显示转换若有——先查现有 `DrawEnumEditor` 如何格式化 label 并照搬）；下拉单选返回 `Commit` | Inspector `DrawEnumEditor`、Particle `EnumRow` |
| `FlagsEnumField` (`builtin.flags`) | Flags（`Type.IsDefined(typeof(FlagsAttribute))` 或 Kind=Flags） | 提升 `InspectorPanel.DrawFlagsEnumEditor` 的已验证实现：组合值预览、弹窗内 Checkbox 不自动关、逐项位切换用 `ScenePropertyFlags.ToggleFlag`、全选/清空与预设分组；最后外层 `PopID/EndPopup` 配对 | Inspector `DrawFlagsEnumEditor`（原样搬迁） |
| `ChoiceField` (`builtin.choice`) | Choice | `BeginCombo` 只在 true 时 `EndCombo`（`try/finally`）；选项文本 `choice.Label`，写入 `choice.Value`；当前值不在候选时保底显示原值 | GUI `Options` 下拉、Graph `EnumOptions` / `ValueTypes` / `Operators` 下拉、TileMap 掩码下拉可扩展 `FlagsChoiceField` 后续接入 |
| `VectorField` (`builtin.vector2` / `.vector3` / `.vector4` / `.size2` / `.size2f` / `.rectangle`) | Vector2/3/4, Size2, Size2F, Rectangle | 支持三种 `VectorRowLayout`；返回聚合成一个 XNA 结构体后的结果与聚合手势状态；Transform Position/Scale 的 Z 锁定/掩码由 `Descriptor` 附加禁用掩码或外层面板条件跳过，不在控件里写 `if (componentName == "Transform")` | Inspector Vector/Size/Rect、Canvas `DrawVector/DrawRect`、材质参数多分量、PPEF `Vector2/3/4`（`NativeDragN`） |
| `ColorField` (`builtin.color`) | Color（XNA Color、Vector4、Hex string 由 Binding 转换） | 两种 `ColorRowLayout`：`DirectColorEdit`（直接 `ColorEdit4`，flags 透传）与 `SwatchPopupRow`（包装/内化 `EditorUiKit.ColorRow` 逻辑，含色块点击弹窗、Alpha/透明开关、Hex 输入、复位按钮；复合行内部自行跟踪弹窗/取色激活与手势结束，不依赖外部 `IsItemDeactivatedAfterEdit`）；接受 `Vector4` 后由 Binding 转回 XNA Color 或 Vector4 | Inspector 3 处 ColorEdit4、`EditorUiKit.ColorRow`、`ThemeEditorPanel.DrawColorRow`、GUI/Overrides/Particle/PPEF Color |

#### 第二批：资产、图层与容器

| 组件 / Drawer Key | 职责与边界 | 兼容约束 |
|---|---|---|
| `AssetReferenceField` (`builtin.asset`) | 通过 `context.Services.GetAssetCandidates(descriptor)` 取候选（`AssetType` 纹理/音频/TileMap/Json/Font 等；`CallbackCandidateKind` 处理 `Script`/`EventCallback`/`TimerCallback` 方法候选）；下拉显示 `DisplayLabel`，输出 `StoredValue`；支持「（无）」（`AllowEmptyAsset`）、「当前值不在目录」占位与保留原值、缺失脚本方法红字提示（沿用 Inspector 原逻辑）；右侧「编辑/预览」按钮走 `IPropertyEditorServices.OpenOrPreviewAsset`（内部用 `AssetEditorRegistry` 判断是否有编辑器视图）；GUI 缩略图行作为可配选项 | 抽自 `InspectorPanel.DrawAssetCombo`（`:2019-2214`）时，把纹理/音频/TileMap/Json/Font/Script/回调的具体分支映射进默认 `AssetCandidateProvider`，不在控件里再写一份 switch；存储仍写 `AssetEntry.Name`；当前值缺失**绝不自动清空落盘** |
| `RenderLayerField` (`custom.renderlayer`) | 注册精确类型 Drawer：图层列表过滤 + 当前层保底显示 + 错配橙色提示 + 修复按钮 | 过滤函数委托由 `ScenePropertyBinding`/`RenderLayer` 适配提供（桥接 `SelectableLayersFor` 与 `ResolvePropertyHostType`），纯控件不反查 `EditorApp` |
| `SequenceField` (`builtin.sequence`) | `List<T>` / `T[]` 增删、元素折叠编辑；**子元素直接递归调用 `PropertyFieldHost`/`DrawerRegistry`**（传嵌套 depth），不再写第二份 `EditValueInPlace` 类型 switch；写入时按声明类型重建 `List<T>` 或 `T[]` 并克隆元素防引用别名 | 保留 `MaxContainerDepth`（现有值从 `InspectorPanel` 抄，约 3）、`IScenePropertyInlineEditable` 默认收起策略；默认保持原 `ShowCollapsingHeader` 外观 |
| `NestedObjectField` (`builtin.nested`) | 公共可读写成员逐行（只列 `[SceneProperty]` 或沿用 `ScenePropertyReflection` 对嵌套类型的枚举规则——迁移时以 `DrawContainerProperty` 实际调用为准）；同走统一 Registry | 子对象字段的范围/AssetType/EnabledWhen 尽量继承其 `ScenePropertyInfo`；嵌套元素新增类型支持以现有可往返序列化为限，不破坏 `ScenePropertyReflection` 往返契约 |
| `NullableFieldWrapper`（RowChrome 内建或包装 Drawer） | 两种外观选项：`ClearButton`（Inspector 现状：有值时标题行「清除」，null 时显示默认值+「设置」或现有行为——迁移时以 `DrawProperty` 实际 null 分支为准）与 `OverrideToggle`（GUI Overrides `ToggleRowHeader`：勾选启用显式覆盖，未勾选灰显模板值摘要） | GUI 覆盖只通过显式启用/覆盖 API 改资产，不把“勾选”本身写进 `node.Properties`；参考 `EditorApp.GuiSelfCheck.cs:1439-1830` 现有覆盖断言 |

#### 第三批：专用复杂编辑器抽取

| 组件 | 抽取范围与边界 |
|---|---|
| `CurveEditorField` (`custom.particle.curve`) | 抽取 `ParticleEditorPanel` 曲线绘制/交互（约 `:1130-1300`）与关键帧行（`:1310-1360`）：输入 `ParticleCurve` + 取值范围/颜色配置 + `IFieldTransientState`（选中 key 索引/拖拽状态），返回新曲线与变更阶段；外层 Binding 负责 `emitter.Normalize()` 与提交流程。保留双击空白添加关键点、单击选中、拖拽移动/出界删除、同命中三角锚点（左/右柄）选择等行为（先读原代码核实手势细节，逐条写进自检或手工核对表）；关键帧行删除分支用 `try/finally` 修 `PopID` |
| `GradientEditorField` (`custom.particle.gradient`) | 抽取色标条 + Alpha/颜色关键帧编辑（约 `:1360-1490`）：模型 `ParticleGradient`，保留添加/删除/移动色标与颜色编辑交互 |
| `NineSliceField` (`custom.nineslice`) | 薄包装 `NineSliceEditor.Draw`，`dragEdge` 存进 `FieldTransientState`；四边改动聚合成一个逻辑值对象（如 `(Left, Top, Right, Bottom)` 元组/自定义 record），由 Binding 原子写回（GUI 可一次或 `GuiValueCommand` 批量、场景可一次多属性提交）——但首期若原调用方是一键四命令就保持原提交次数，原子合并放可选改进 |
| 明确**不合并** | `AnimEditorPanel` 时间轴曲线画布、`TrackEditorPanel` 多轨道画布、`GraphEditorPanel` 节点图连线画布、材质 Shader 特殊类型声明逻辑：**只复用它们的标量/向量/颜色/枚举内层字段**，画布和领域轨道逻辑留在原文件 |

---

## 7. 现有 7 种提交流 → 新 Binding 映射表

实现 Binding 时严格按下表对接，**禁止在纯控件里写这些分支**。

| 现有来源 | 新 Binding 类型 | `CommitPolicy` | `ApplyPreview` 实现 | `ExecuteCommitted` / `PushAppliedCommit` 实现 |
|---|---|---|---|---|
| `[SceneProperty]` 标量/枚举/向量/颜色/资产（非播放与播放通用入口） | `ScenePropertyBinding` | 首期 `ExecuteImmediate`；第 8 步 opt-in 切 `PreviewThenPush` | `ExecuteImmediate` 下不被调用；切第 8 步时调 `_app.ApplyPropertySilent(nodeGuid, typeKey, name, value)` | `ExecuteCommitted` → `_app.SetProperty(nodeGuid, typeKey, name, after)`；`PushAppliedCommit`（第 8 步用）→ `_app.Commands.Push(new ChangePropertyCommand($"{typeKey}.{name}", Snapshot(before), Snapshot(after), v => _app.ApplyPropertySilent(nodeGuid, typeKey, name, v)))`。说明：lambda 内必须调 `ApplyPropertySilent` 而不是 `SetProperty`（否则 Redo 走 `cmd.Do()` 会二次入栈）；`CommandStack.Undo/Redo` 直接调 `cmd.Undo/Do` 不经 `Execute`，因此用 `Push` 入栈后回放不会递归压栈 |
| 场景嵌套成员 / 容器元素 | `ScenePropertyBinding` 的容器元素子 Binding（键如 `Items[2].Width`） | 与原 `EditValueInPlace` 行为核对：原容器编辑走批量/整属性回写 | 克隆整个顶层属性值 → 改子路径 → 调 `_app.SetProperty`（或原 `EditValueInPlace` 使用的提交入口） | 与顶层 `SetProperty` 一致；嵌套输入框击键撤销策略与原 `EditValueInPlace` 逐一对齐（原 `EditValueInPlace` 在每次 `InputText/Drag` true 时直接写回，则 `ExecuteImmediate`） |
| `[ScriptField]` 脚本字段 | `ScriptFieldBinding` | 与原 Inspector 脚本分支（`:548-600`）一致 | 复用原脚本字段写值逻辑 | 首期只映射原已支持 6 类；写值走原脚本属性 JSON/实例同步路径 |
| 引擎设置 `EngineSettingsPanel` | `EngineSettingsBinding` | `DraftOnly` | `EngineSettingsApplier.Set(settingsDraft, targetKey, info, value)` 或写 `settingsDraft.Components[targetKey][name]`（以原 `:536-690` 实际写法为准，保留原字典存储形式） | `NotifyDirty` 调用面板原有的“已修改”标记/即时应用回调（若原逻辑在 `Apply` 按钮才调 `EngineSettingsApplier.Apply`，保持原时机，不提前 Apply 到引擎） |
| GUI `GuiPropertyDef`（非覆盖字段） | `GuiSchemaBinding` | 按 `GuiPropertyDef.Kind` 分别映射：`Bool` 用原分支策略（`ExecuteImmediate` 或原 TrackEdit 语义——逐行核对原代码）；`Int/Float/Text/Color` 原走 `TrackEdit` 的用 `PreviewThenPush`；`Enum/Choice/Asset` 按原逻辑 | 字符串序列化值 `s` → `GuiPropertySchema.SetValueAndApply(node, def, s, liveControl, textureResolver)`（注意 `value == null` 才走删除键/回默认；空串语义见 `GuiPropertySchema.cs:922-940`），随后 `_session.NotifyProperties()` | `ExecuteCommitted` → `_session.Commands.Execute(new GuiValueCommand<string>("修改 " + label, beforeStr, afterStr, ApplyStr))`；`PushAppliedCommit` → `_session.Commands.Push(new GuiValueCommand<string>(...))` + `_session.NotifyProperties()`。`NotWritable`、`Reset`、`OmitWhenDefault`、`ReadColor` 全部由 `GuiPropertySchema` 与适配器处理，控件无感知 |
| GUI 组合实例覆盖（`.Overrides`） | `GuiOverrideBinding`（可用装饰器包 `GuiSchemaBinding`） | 与原 Overrides 分支一致（覆盖命令内部是整表深拷贝快照） | 写覆盖字典缓冲 + 通知烘焙刷新（复用原 Overrides 面板私有 apply 方法） | 复用原 `CompositeOverride` 快照命令（`GuiCommands.cs:182` 起）或 `GuiValueCommand`，并保留 `ToggleRowHeader` 勾选/取消覆盖与删除空键行为；`Reset` 语义按原 `Overrides` 调用，不混用普通 `GuiSchemaBinding` 默认重置 |
| Canvas 画布图元字段 | `CanvasPropertyBinding<T>` / `DelegatePropertyBinding<T>` | `PreviewThenPush` + 实现 `IGestureBracketBinding`（桥接 `session.BeginGesture()` / `session.EndGesture(commit)`） | 改命令对象属性后调 `session.MarkDirty()`（原 Draw 分支有额外标记的也照调） | 由 `IGestureBracketBinding` 完成一次快照入栈，**不再额外 Push `ChangePropertyCommand`**，避免一次手势两条撤销。控件聚合 `GestureEnded` 后结束 `EndGesture`，解决原 `TrackGesture` 写在末尾绑到复位按钮的问题（这条只是修提交归属配对，不改变单次手势一条快照的既有设计） |
| Particle 专用字段 | `DelegatePropertyBinding<T>`（或 `ParticleEmitterBinding`） | 与原分支一致（原每次 true 就写 `emitter[field]` + `Normalize()`，不压撤销则选 `DraftOnly`） | 写 `emitter[field]`（或属性 setter）+ `emitter.Normalize()` + 原有预览缓冲刷新（注意**不能每帧重载粒子导致飞行中粒子清空**，沿用原面板 `Update` 路径） | 与原面板 Commit 一致 |
| PPEF / PostProcessing | `DelegatePropertyBinding<T>` | `DraftOnly`（不入撤销） | `effect.SetParameter(parameter.Name, convertedValue)` | `NotifyDirty` → `Dirty = true` |
| Theme / Track / Anim 关键帧值 | `DelegatePropertyBinding<T>` | `DraftOnly`（或 Track 原命令策略，按面板原代码） | 改模型字段 + 面板刷新；Anim **继续只 `MarkDirty()`，不新增命令栈** | 按原面板 `NotifyDirty` |

---

## 8. 面板适配与灰度开关

### 8.1 三种 Host 调用入口（`PropertyFieldHost`）

1. `void Draw(IPropertyBinding binding, PropertyFieldOptions? options = null)`
   - 画完整“RowChrome + 字段 + CommitPolicy 协调”。
   - 适用：Inspector 普通属性、EngineSettings、GUI schema 属性。
2. `PropertyFieldResult DrawValueOnly(IPropertyBinding binding, PropertyFieldOptions? options = null)`
   - 只画值控件并执行协调，不画标签、不碰外层 Table；若 `TableRowValueOnly` 模式也可直接 `Draw`。
   - 适用：PPEF、后处理双列表格、Track 行。
3. `void DrawList(IReadOnlyList<IPropertyBinding> bindings, string scopeKey, Action<string?>? groupHeader = null)`
   - 排序（按 `(Category, Order, Name)` 或各面板原排序规则参数化）、分组表头可选、逐字段异常隔离。
   - 适用：批量属性列表（引擎设置 Category 分组可传 `groupHeader`，Inspector 默认不传以维持平铺外观）。

### 8.2 兼容门面与分类型切流

- 保留 `InspectorPanel.DrawProperty(...)`、`EngineSettingsPanel.DrawProperty(...)` 私有方法签名作为**薄转发门面**，内部先委托 `PropertyFieldHost`：
  - 阶段 3 先在 `InspectorPanel` 加私有 `PropertyFieldHost _propertyFields` 与开关（默认开启新路径，保留极短的回退条件 `if (!_useUnifiedFields || !CanMap(info)) { 原代码 }`），迁移过程中未覆盖的复杂类型（材质轨道、Tween 等）继续走旧分支；
  - 同一阶段内覆盖一类、测试一类、删一类；**阶段收尾不允许长期保留双份实现**，最终只留薄转发或调用点直接调 Host。
- 删除旧私有 helper 前 Grep 全仓（含 `src/Editor/StoneEngine.Editor/*SelfCheck.cs` 与 `tools/`）确认无引用。
  - `EditorApp` 的 `partial` 自检文件可以直接调 `EditorApp` 私有方法；它们访问不到 `InspectorPanel` 的私有方法（不同类），但仍要检查反射调用字符串。
- `EditorApp` 公共方法 `GetProperty`、`SetProperty`、`SetProperties`、`ApplyPropertySilent`、`Commands`、`IsTemplateOverride`、`RevertTemplateOverride` 全部已存在且足够用，**原则上不需要改 `EditorApp.NodeOps.cs` 或 `EditorCommands.cs`**。
  - 例外：如果第 8 步 `PreviewThenPush` 在 Undo 后需要合并“一次手势只刷新一次引用克隆/碰撞体”，届时再加小范围批处理 API，并单独提交。

---

## 9. 扩展点设计（面向未来模块）

1. **新增字段控件 / 专用值类型编辑**：实现 `IPropertyFieldDrawer`，在 `PropertyDrawerRegistry` 注册 `Key`，通过 `Descriptor.CustomDrawerKey` 或精确 `Type` 匹配。
   - 示例：把 `InspectorPanel.cs:1481` 按 FullName 判断 `ParticleEmitterData` 画「编辑发射器」的做法，改为注册一个 Key 为 `"particle.emitter.element"` 的自定义 Drawer（或由 `ParticleEmitter` 区块传入 `CustomDrawerKey`），通用容器里不再写业务 FullName 字符串。
2. **新增存储目标**：继承 `PropertyBindingBase` 或 `DelegatePropertyBinding<T>` 实现 `IPropertyBinding`。
3. **新增资产类型下拉来源**：实现/扩展默认 `IAssetCandidateProvider` 注册映射（输入 `ScenePropertyAssetType` 或 `AssetKindFilter` 字符串 → 返回 `IReadOnlyList<AssetCandidateItem>`），不必改 `AssetReferenceField` 本体。
4. **样式扩展**：新增 `FieldRowStyle` 预设或在 `PropertyFieldOptions` 加宽度/间距参数，不改各字段内部分支。
5. **节点级区块与对话框动作**：继续走原有 `INodeInspectorSection`、`SceneActionRegistry`（`ISceneActionHandler`），不要下沉成字段 Drawer。

---

## 10. 工程接线、编译与自检避坑（非常重要）

### 10.1 csproj 与文件命名规则

- **产品工程** `src/Editor/StoneEngine.Editor/StoneEngine.Editor.csproj`：
  - 使用 SDK 默认通配符包含 `.cs`，因此 `UI/PropertyEditors/*.cs` 自动编入产品；
  - 第 35–46 行用**显式文件名** `<Compile Remove="EditorApp.XxxSelfCheck.cs" />` 排除了现有 10 个自检分部文件。
  - **规则**：放在 `UI/PropertyEditors/` 的产品代码**绝不使用 `*SelfCheck.cs` 后缀**；若新增编辑器 GUI 自检分部（如 `EditorApp.PropertyFieldsSelfCheck.cs`），**必须同步在 `StoneEngine.Editor.csproj` 第 35–46 行的 ItemGroup 中补一行 `<Compile Remove="EditorApp.PropertyFieldsSelfCheck.cs" />`**，否则会编进产品 exe。
- **自检工程** `src/Editor/StoneEngine.Editor.SelfCheck/StoneEngine.Editor.SelfCheck.csproj`：
  - `EnableDefaultCompileItems = false`，用 `<Compile Include="..\StoneEngine.Editor\**\*.cs" Exclude="...bin\**;...obj\**;...EditorApp.SelfCheckStubs.cs" />` 编译整套 Editor 源码；
  - 定义了常量 `STONE_EDITOR_SELFCHECK`（`:23`），输出程序集名也是 `StoneEngine.Editor.exe`，输出目录独立于产品 `bin`。
- **挂接自检方法的最省事方式**（避免碰 `EditorApp.cs` 和薄桩 `EditorApp.SelfCheckStubs.cs`）：
  - 新建 `src/Editor/StoneEngine.Editor/EditorApp.PropertyFieldsSelfCheck.cs`（`public partial class EditorApp`，内含 `private void SelfCheckPropertyFields()`）；
  - 在产品 csproj 加 `<Compile Remove="EditorApp.PropertyFieldsSelfCheck.cs" />`；
  - **只在 `EditorApp.SelfCheck.cs` 的 `RunSelfCheck()` 方法体内**（例如开头 `SelfCheckQualityTiers();` 附近，`:2486-2493`）调用 `SelfCheckPropertyFields();`。
  - 因为调用点在 `EditorApp.SelfCheck.cs`（产品已排除它），产品工程编译时根本看不到该方法引用，**无需修改 `EditorApp.cs`、无需在 `EditorApp.SelfCheckStubs.cs` 加桩**。
- **纯逻辑测试首选放 `tools/StoneEngine.ConsoleVerify`**：
  - 已核实 `tools/StoneEngine.ConsoleVerify/StoneEngine.ConsoleVerify.csproj:40` **已包含 `<ProjectReference Include="...StoneEngine.Editor.csproj" />`**（注释明确写着“用于验证编辑器内纯逻辑”），无需新建项目或改引用；
  - 在 `ConsoleVerify` 的合适测试段（或新文件，如 `EditorPropertyFieldTests.cs` 并在主程序入口调用，参考现有测试段结构）输出 `PASS <id>` / `FAIL <id>` 以及聚合标记 `EDITOR_PROPERTY_FIELDS_ALL_PASS`；
  - 可测对象：`PropertyValueConverter`（int 边界防溢出、Color/Hex、字符串不变文化往返）、`PropertyEditCoordinator` 状态机（注入假 Binding 计数 Preview/Execute/Push 调用次数，不依赖 ImGui）、Binding 的值转换与快照隔离（`SnapshotValue` 后改新值不影响 old）、`PropertyDrawerRegistry` 优先级与兜底（用不实际调用 ImGui 的假 Drawer 测试分发逻辑）。
  - **需要真实 ImGui 帧上下文的手势测试**（`IsItemActivated`、拖拽松手、多分量聚合 `GestureEnded`、`BeginDisabled` 配对）放 `EditorApp.PropertyFieldsSelfCheck.cs`，用真实 ImGui 帧驱动或断言协调器外部输入序列。

### 10.2 构建顺序与 Editor 构建后目标陷阱

已核实 `StoneEngine.Editor.csproj:82-117`：

- `CopyPlayerHostToOutput`（`AfterTargets="Build"`）：若 `src/Engine/StoneEngine.Player/bin/<Config>/net8.0-windows/StoneEngine.Player.exe` 不存在会**直接报 MSB 错误**；
- `PublishLauncherHostToOutput`：每次非设计时构建都会执行 `dotnet publish` 单文件 Launcher（耗时较长）。

因此严格遵守 CONTRIBUTING 的构建顺序，不要一上来单独 `dotnet build StoneEngine.Editor.csproj`：

```bash
# Git Bash 下每次新 shell 先 source（补齐 APPDATA/TEMP 等 Windows 变量）
source tools/stone-build-env.sh
# 若提示 coreutils 命令缺失，检查 PATH 是否包含 PortableGit 的 usr/bin

dotnet restore src/Engine/StoneEngine.sln
dotnet build src/Engine/StoneEngine.sln -c Debug --no-restore

dotnet restore src/Editor/StoneEngine.Editor.sln
dotnet build src/Editor/StoneEngine.Editor.sln -c Debug --no-restore

dotnet restore tools/StoneEngine.ConsoleVerify/StoneEngine.ConsoleVerify.csproj
dotnet build tools/StoneEngine.ConsoleVerify/StoneEngine.ConsoleVerify.csproj -c Debug --no-restore
```

日常快速迭代（跳过 Editor 产品的 Launcher publish）可直接编译自检工程：

```bash
dotnet build src/Editor/StoneEngine.Editor.SelfCheck/StoneEngine.Editor.SelfCheck.csproj -c Debug --no-restore
```

`StoneEngine.Editor.SelfCheck.csproj` 没有 PlayerHost 复制和 Launcher publish 目标（见该 csproj 注释 `:10`）。但**阶段正式提交前**仍建议完整构建一次 `src/Editor/StoneEngine.Editor.sln` 与 `StoneEngine.Editor.csproj` 产品工程，证明产品编译与 PlayerHost 打包无误。

### 10.3 验证命令与已知假绿/基线坑

1. **ConsoleVerify（无窗口，首选快速回归）**
   ```bash
   ./tools/StoneEngine.ConsoleVerify/bin/Debug/net8.0-windows/StoneEngine.ConsoleVerify.exe > /tmp/cv.log 2>&1
   grep -E '^FAIL |FAILED=[1-9]|Unhandled exception' /tmp/cv.log || echo "NO_FAIL_LINES"
   ```
   - **陷阱**：`ConsoleVerify` 当前出现 `FAIL` 也可能退出码 0（`CONTRIBUTING.md:44` 明确记载）。必须查日志！
   - **已知基线失败**：当前工作树不含历史 `templates/` 夹具，`SD01`、`SD02`、`SD05`、`SD09`、`SD10` 及部分 Spine 夹具检查会报 `FAIL`（`CONTRIBUTING.md:88-95`）。**阶段 0 先跑一次把失败项清单存到本地（不入 Git），之后每阶段对比“失败项集合不扩大、总数不增加”**；绝不可通过删断言或伪造 `templates/` 变绿。

2. **Scaffold 无头往返（退出码可信）**
   ```bash
   dotnet run --project tools/StoneEngine.Scaffold --no-build -- verify-save
   dotnet run --project tools/StoneEngine.Scaffold --no-build -- verify-sceneassets
   dotnet run --project tools/StoneEngine.Scaffold --no-build -- verify-scene-property-kinds
   dotnet run --project tools/StoneEngine.Scaffold --no-build -- verify-scene-property-flags
   ```
   （若 `--no-build` 提示未构建，先 `dotnet build tools/StoneEngine.Scaffold -c Debug`；其中 `verify-save`、`verify-sceneassets`、`verify-scene-property-kinds`、`verify-scene-property-flags` 均已核实存在于 `tools/StoneEngine.Scaffold/Program.cs:51-60` 并以退出码 0/1 返回。）

3. **Editor 独立自检（需要真实 Windows 桌面会话，不要锁屏/最小化 RDP）**
   - **必须**运行自检工程的 exe，**不要**跑产品 `src/Editor/StoneEngine.Editor/bin/.../StoneEngine.Editor.exe --selfcheck`（产品编入的是 `EditorApp.SelfCheckStubs.cs`，会打印未包含自检并 `exit=2`）。
   ```bash
   ./src/Editor/StoneEngine.Editor.SelfCheck/bin/Debug/net8.0-windows/StoneEngine.Editor.exe --selfcheck --smoke=90 > /tmp/esc.log 2>&1
   echo "exit=$?"
   grep -E 'FAIL|ALL_PASS|SelfCheck' /tmp/esc.log | tail -n 40
   ```
   - 也可以跑一键工具（先还原）：`dotnet run --project tools/StoneEngine.SelfCheck -- --engine --editor --configuration Debug`，日志在 `%TEMP%\StoneEngineSelfCheck\<时间戳>\`，它会把任何 `FAIL` 判失败。
   - 自检运行环境若偶发宿主终止/超时，先确认桌面可见性并重跑一次记录对比，不要在日志里伪造 PASS。

4. **UI 截图取证（保持显示效果的直接证据）**
   已核实的真实 CLI 参数（`src/Editor/StoneEngine.Editor/Program.cs` 与 `EditorApp.cs`）：
   - `--shot=<png>` 或 `--capture=window:<png>`（抓屏发生在 `SmokeFrames - 3`，建议配 `--smoke=150`，代码在参数过小时会自动抬到 120，`Program.cs:335-341`）；
   - `--panel=<id>` 支持的真实 id：`engine`、`project`、`layers`、`profiler`、`new-script`、`script-template`、`ai`（`EditorApp.cs:1005-1041`）。**没有 `--panel=inspector`**，不要编造；
   - `--project=<path.smgproj>`：启动直接打开工程（不传则停在主页）；`--select=<节点名>`：第 4 帧后按名选中节点（`EditorApp.cs:1053-1068`）；
   - `--ui-scale=<float>`：缩放覆盖；`--ui-text-ss=1`：关闭文本超采样便于跨次像素对比；`--hide-grid`：隐藏网格。

   建议的基线与对比命令（用产品或自检 exe 均可做纯截图冒烟，自检 exe 更稳）：
   ```bash
   EXE=./src/Editor/StoneEngine.Editor.SelfCheck/bin/Debug/net8.0-windows/StoneEngine.Editor.exe

   # 1) 引擎设置面板
   "$EXE" --project=<测试工程.smgproj> --panel=engine --smoke=150 --ui-text-ss=1 --shot=/tmp/engine_after.png

   # 2) Inspector（选中带典型组件的节点：Sprite + 灯光 + 粒子/物理/自定义嵌套容器）
   "$EXE" --project=<测试工程.smgproj> --select=<节点名> --smoke=150 --ui-text-ss=1 --shot=/tmp/inspector_after.png
   ```
   - **注意窗口宽度/布局**：默认布局下 Inspector 停靠宽度与 EngineSettings 浮窗宽度要固定（同一台机器、同一 DPI、`imgui.ini` 状态一致或显式传 `--ui-scale=1`）；做“窄栏 320px”对比时用拖动 dock 固定宽度后的 `imgui.ini` 或临时自检面板宽度，不要只看默认宽窗。
   - 截图输出路径放在仓库外（如 `$TEMP` 或 `/tmp`），**不要**把基线/对比 PNG 提交进 Git（除非用户明确要求入库证据）。

---

## 11. 分阶段实施计划与 Git 提交清单

### 阶段 0：基线记录与分支准备（不提交产品代码）

1. `git status --short` 确认为空；记录 `git rev-parse HEAD`。
2. 按 `CONTRIBUTING` 顺序完整构建引擎解决方案、Editor 解决方案、`ConsoleVerify`、`Scaffold`、自检工程。
3. 跑第 10.3 节全部命令，记录基线：
   - 构建 0 error（记录 warning 数作参考）；
   - ConsoleVerify 的已知 `templates/` 缺失失败项清单；
   - Scaffold 4 项退出码；
   - Editor SelfCheck PASS/FAIL 摘要与退出码；
   - 引擎设置、典型节点 Inspector（含标量/bool/enum/flags/颜色/Vector/资产/容器/脚本字段）、GUI 编辑器属性区、粒子曲线/渐变页、PPEF 参数表、Canvas 检查器的基线截图（存仓库外）。

### 提交 1：`feat(editor): add property field descriptors and value converters`

- **新增**：
  - `UI/PropertyEditors/PropertyFieldModels.cs`（枚举、`PropertyChoice`、`PropertyFieldDescriptor`、`PropertyFieldOptions`）
  - `UI/PropertyEditors/PropertyFieldResults.cs`（`PropertyFieldResult(ValueChanged, Phase, GestureEnded, Value)`、`PropertyFieldContext`、`IFieldTransientState`）
  - `UI/PropertyEditors/PropertyValueConverter.cs`（`ToIntBound`、不变文化 string↔数值/bool/枚举、XNA Color↔Vector4/Hex 显式命名转换、XNA Vector/Size/Rectangle 与 `System.Numerics` 互转）
- **测试**：`tools/StoneEngine.ConsoleVerify` 新增测试文件并挂入主流程，断言：
  - `ToIntBound(double.MaxValue)` 不溢出成 `int.MinValue`；超界 clamp、NaN fallback；
  - Color RGBA/Hex 双向一致；字符串小数点不受当前系统区域影响；
  - Vector/Rectangle 分量顺序正确（Rectangle 第四分量是 Height）。
- **自检文件接线**：本阶段不需要。
- **门禁**：第 10.2 节完整构建通过 + ConsoleVerify 新断言 PASS（且故意把 `ToIntBound` 的 clamp 注释掉验证测试确实报 FAIL，再恢复）+ Scaffold 4 项通过。
- **Git**：只 `git add` 上述新增/修改文件后提交；`docs` 可随后统一或本阶段附带 CHANGELOG（按仓库习惯，文档在提交 9 集中更新也可）。

### 提交 2：`feat(editor): add basic property field components and drawer registry`

- **新增**：
  - `IPropertyBinding.cs`（接口 + `PropertyBindingBase` + `IAtomicMultiFieldBinding` + `IGestureBracketBinding` + `DelegatePropertyBinding<T>`）
  - `PropertyEditCoordinator.cs`（3 种 `FieldCommitPolicy` 状态机、`FieldStateStore` 分桶）
  - `PropertyDrawerRegistry.cs`、`IPropertyEditorServices.cs`
  - `Fields/BoolField.cs`、`Fields/NumericField.cs`、`Fields/TextField.cs`、`Fields/EnumAndFlagsFields.cs`、`Fields/ChoiceField.cs`、`Fields/VectorField.cs`、`Fields/ColorField.cs`
  - `PropertyRowChrome.cs`、`PropertyFieldHost.cs`
- **要点**：
  - Flags UI 直接从 `InspectorPanel.DrawFlagsEnumEditor` 原样提升（保留全选/清空/预设与位语义）；暂时可让 `InspectorPanel` 私有方法留待提交 3 删除；
  - 所有控件聚合 `ValueChanged/GestureEnded` 内部完成；所有 `Begin/End`、`Push/Pop` 用 `try/finally`；`BeginChild` 无条件 `EndChild`；
  - Color 的两种模式 flags 从 `InspectorPanel` 与 `EditorUiKit.ColorRow` 原样抄。
- **测试**：ConsoleVerify 测 Coordinator 状态机（用 FakeBinding 验证 `ExecuteImmediate` 每次变化 1 次 Execute、`PreviewThenPush` 连续 10 次 Preview + GestureEnded 只产生 1 次 `PushAppliedCommit` 且 `before` 是手势开始前的值、`DraftOnly` 从不调 Execute/Push 只调 Dirty）；自检分部加一个最小 ImGui 帧冒烟绘制全部基础字段验证无 ImGui 断言（`IM_ASSERT` / 崩溃）。
- **门禁**：完整构建 + ConsoleVerify + SelfCheck。此时**尚未接任何现有面板**，行为 0 变化。

### 提交 3：`refactor(editor): route inspector and engine settings through property fields`

- **新增**：`Bindings/ScenePropertyBinding.cs`、`Bindings/EngineSettingsBinding.cs`。
- **修改**：
  - `UI/InspectorPanel.cs`：`DrawProperty` 的标量（float/double/long/int）、bool、string、enum/flags、color、vector2/3/4、size/rectangle、nullable 清除、只读文本、`EnabledWhen` 禁用改走 `ScenePropertyBinding` + `PropertyFieldHost`；保留 `DrawProperty` 薄签名。删除已替代的私有重复实现（确认无引用后）。保留 Material/Track/Tween 等专用子面板的壳（内部标量可顺手换 `host.DrawValue`）。
  - `UI/EngineSettingsPanel.cs`：删除 `:536-690` 平行 `DrawProperty`，改 `EngineSettingsBinding` + Host，保持 Category 折叠与“点应用才生效”草稿逻辑。
- **重点回归**：
  - 点光/聚光/方向光颜色与开关（`SetterMethod` 生效）；`SyncProperties`（如粒子 Duration/Lifetime 联动）仍在编辑后同步；
  - `IsPlaying`（F6）下调参数不写设计文档、不进撤销栈、停止后底稿不变；
  - 模板实例属性编辑产生覆盖表项、出现 `[覆盖]` 与「还原」，**在 `EnabledWhen` 禁用时点「还原」后整个面板其它控件不残留禁用**（补自检断言）；
  - int 范围 `double.MaxValue` 属性（查全仓 `[SceneProperty]` 中未指定 Max 的 int 属性）拖动不出负溢出；
  - 默认下 Inspector 不出现新的 Category 折叠头（保持原视觉）。
- **门禁**：完整构建 + ConsoleVerify + Scaffold + SelfCheck 全量对比基线 + Inspector/EngineSettings 截图对比。
- **单独提交边界**：本提交只做“等价切流”；若发现必须调整某个非等价小交互才能通过，先拆一个小 `fix` 提交再提交本 refactor。

### 提交 4：`refactor(editor): unify asset layer and collection property drawers`

- **新增**：`Fields/AssetReferenceField.cs`、`Fields/RenderLayerField.cs`、`Fields/CollectionFields.cs`（Sequence/Nested）、`Bindings/ScriptFieldBinding.cs`、默认 `AssetCandidateProvider`。
- **修改** `UI/InspectorPanel.cs`：
  - `DrawAssetCombo`、`RenderLayer` 分支、`DrawContainerProperty` 与 `EditValueInPlace` 切到新组件；
  - 嵌套/容器元素直接递归走 `PropertyFieldHost`/`DrawerRegistry`，使 `List<Rectangle>` 元素可编辑数值、子元素继承范围/格式/资产下拉；
  - 原 `ParticleEmitterData` FullName 字符串特判迁移为注册的 `CustomDrawerKey`（由粒子检查器扩展处提供）；注意若保留在 `InspectorPanel` 顶部静态注册，要提供幂等注册避免重复 Add。
- **脚本字段**：`ScriptField` 首期只切现有已支持的 6 类到新组件，其余类型仍显示原“不支持”提示。
- **重点回归**：资产下拉过滤（纹理/音频/TileMap/Json/Font）、存 `Name` 显 `DisplayName`、目录外旧资产值不被清掉、Script 候选方法与缺失脚本方法红字、`List<Rectangle>` 改值落盘后 `verify-sceneassets` 往返一致、深层容器不超 `MaxDepth`。
- **门禁**：完整构建 + 全自检 + `verify-sceneassets`、`verify-scene-property-kinds`。

### 提交 5：`refactor(editor): migrate GUI schema and override rows to property fields`

- **新增**：`Bindings/GuiSchemaBinding.cs`、`GuiOverrideBinding`（或等价类）。
- **修改**：`UI/GuiEditorPanel.cs`、`UI/GuiEditorPanel.Overrides.cs`：
  - 基础 `TextField/MultilineTextField/IntField/FloatField/BoolField` 转发到 Host（或删调用直走 Host）；
  - `DrawSchemaProperty` / `DrawOverrideSchemaRow` 标量/文本/颜色/资产/模板下拉分支改用组件；
  - 覆盖行保留 `ToggleRowHeader` 开关外观、未覆盖时显示模板/默认值摘要；`OmitWhenDefault` 不落盘、`Reset` 清主题色、`VisibleWhenKey/Value` 隐藏、组合实例重建（`GuiChangeKind`）全部沿用。
- **重点回归**：跑 `EditorApp.GuiSelfCheck.cs` 中已有 `RunGuiSchemaSelfCheck`（`:1439`）、覆盖相关断言（`:1817` 起）；手工核对“拖拽一个 Float 滑块松手，Ctrl+Z 一次回到拖动前”（`PreviewThenPush`），Bool 点击的撤销次数与原行为一致。
- **门禁**：完整构建 + SelfCheck（含 GUI 自检部分）+ GUI 面板截图对比。

### 提交 6：`refactor(editor): extract curve editors and migrate particle canvas and ppef fields`

- **新增**：`Fields/CurveEditorField.cs`、`Fields/GradientEditorField.cs`、`Fields/NineSliceField.cs`、`CanvasPropertyBinding`。
- **修改**：
  - `UI/ParticleEditorPanel.cs`：删本地 `FloatProp/FloatRow/Vector3Prop/ColorRow/EnumRow` 重复实现，换共享字段（`MutedStacked` 档）+ `CurveEditorField/GradientEditorField`；
  - `UI/PostProcessingPanel.cs`：PPEF 与 `DrawPostFloat/Int/Bool` 换 `TableRowValueOnly` 样式组件，保持 `_propertyValueWidth` 与 `Dirty = true`；
  - `Canvas/CanvasNodeInspectorSection.cs`：`DrawFloat/DrawVector/DrawRect` 改用 `CanvasPropertyBinding`（实现 `IGestureBracketBinding` 接 `session.BeginGesture/EndGesture`），九宫格组合行只包一个手势。
- **重点回归**：
  - 粒子编辑参数后预览更新且符合原有 `Normalize` 行为；
  - 曲线/渐变双击加点、拖拽关键帧、颜色编辑、删除关键帧连续执行无 ID 栈错位（删除行后立即折叠/切换发射器再画 10 帧不崩溃，作为自检用例）；
  - Canvas 向量/九宫格拖拽一次只产生一次手势快照；不改 `.gui`/场景字段存储。
- **门禁**：完整构建 + SelfCheck（含粒子与 Canvas 自检）+ 三个面板截图对比。

### 提交 7：`refactor(editor): reuse property fields in graph theme track and anim panels`

- **新增**：`Bindings/GraphParamBinding.cs`（或适配器函数）+ `DelegatePropertyBinding<T>` 包装调用。
- **修改**：
  - `UI/Graph/GraphEditorPanel.cs`：参数表单/条件值/变量默认值中可对应的标量/字符串/Choice/Asset 行换共享组件，但 Graph Bool 是 Checkbox 还是下拉按**原控件分支现状**配置，不统一视觉；命令仍走 Graph 原 `TrackEdit`/`TrackDomainEdit` 等价的 payload 快照命令，不混场景栈；
  - `UI/ThemeEditorPanel.cs`：颜色列表换共享 `ColorField`（`SwatchPopupRow`），先保留原 Hex 格式选项保证视觉不变；
  - `UI/TrackEditorPanel.cs`、`UI/AnimEditorPanel.cs`：仅把关键帧值/属性行里的通用数值/向量/颜色换成共享组件，`Anim` 保持只 `MarkDirty` 不入撤销的原语义，画布不动。
- **可选 P3 收尾（可并入本提交或再拆一个小提交，需明确写入 commit body）**：AI `DrawFloatRow`、TileMap 掩码中文 Flags 下拉、对话框 `SetNextItemWidth` 数值输入换共享组件。**不要**碰 TileMap `.setmx` 直写盘逻辑与 300ms 延迟落盘计时器。
- **门禁**：完整构建 + ConsoleVerify（图命中/防环/序列化等既有检查）+ SelfCheck + 相关面板冒烟截图。

### 提交 8（独立 opt-in 行为改进）：`feat(editor): enable gesture-coalesced commits for scene property fields`

- **这是行为变更，必须单独提交，并在 PR/提交说明里显著标注用户可感知变化：拖拽滑块/颜色从“每帧一条撤销”变为“一次手势一条撤销”。**
- **改动**：场景 `ScenePropertyBinding` 对连续型字段（float/double/int/long 拖拽、文本输入、颜色编辑、向量拖拽）改为 `PreviewThenPush`：
  - 预览用 `_app.ApplyPropertySilent`（非播放态），松手 `Commands.Push(new ChangePropertyCommand(label, snapshotBefore, snapshotAfter, v => _app.ApplyPropertySilent(...)))`；
  - `SnapshotValue` 用 `SceneAssetSerializer.ValueToClr(ValueToJson(value, type), type)` 深拷贝，杜绝可变引用被后续预览就地修改；
  - 复用 `CommandStack` 前确认同值不生成空命令（`ValuesEqual` 过滤）；
  - `IsPlaying` 时仍只 `ApplyPropertySilent` 不压栈。
- **性能专项实测**（因为是新的每帧路径）：
  - `ApplyPropertySilent` 每帧都会 `RefreshReferenceClonesForScene(reload: true)`、写模板覆盖表、`SyncDerivedProperties`——对一个含复杂子场景引用或大量 `SyncProperties` 的场景连续拖 60 帧测帧耗时（可用 Debug 计时或 `DebugLog` 临时采样，验证完移除临时代码）。
  - 若单次预览耗时 >2ms 导致拖动掉帧，**不要默默降回逐帧 SetProperty**，在本提交内加“预览期重操作延迟到手势结束做一次，Undo/Redo 时完整执行”的 Binding 内批量深度参数，并写清测试证据。
- **自检新增断言**：模拟一次完整 Preview 序列后 Commit → `Commands.UndoLabels.Count` 只增加 1；`Commands.Undo()` 后 `GetProperty` 与 live 组件值都回到拖动前，模板覆盖表同步回退；播放态预览后停止，文档无残留。
- **若用户不希望立即上行为变更**：本提交可在前 7 步完成验收后暂缓执行（分支上跳过它不影响前 7 步完整可用）。

### 提交 9：`docs(editor): document property field architecture and update editor docs`

- 更新 `docs/CodeWiki/15-editor.md`：
  - 在检查器/ImGui 相关章节加入 `UI/PropertyEditors/` 架构、三层职责、复用规则、如何注册新 Drawer/Binding、如何写样式档；
  - 修正“暂不支持集合与嵌套属性”之类已过时的描述（以源码现状为准）。
- 更新本文件状态为“已实施（记录实际提交哈希与验收摘要）”，或标注实际执行与原方案的偏差；同步 `CHANGELOG.md`（如果仓库当期在维护 Unreleased 段，先看 `CHANGELOG.md` 顶部格式）。
- 更新 `docs/CodeWiki/README.md`（若本交接文档条目状态变化）。
- **最终门禁**：完整全解决方案构建（引擎 + Editor 产品 + SelfCheck）+ ConsoleVerify（对比基线无新增失败）+ Scaffold 4 项 + Editor SelfCheck `--selfcheck --smoke=90` 通过 + 三档宽度截图复核 + Grep 复用审计。

---

## 12. 复用审计与验收指标（量化标准）

每个阶段收尾用以下命令做机械审计（结果写进交接/阶段汇报）：

1. **裸 ImGui 通用控件收缩**：在已迁移完成的文件中统计：
   ```bash
   grep -nE 'ImGui\.(DragFloat|DragInt|InputFloat|InputInt|InputDouble|InputText|Checkbox)\(' src/Editor/StoneEngine.Editor/UI/InspectorPanel.cs src/Editor/StoneEngine.Editor/UI/EngineSettingsPanel.cs
   ```
   目标：迁移覆盖的通用属性分支中不再直接出现上述调用（剩余的仅限明确列入非迁移范围的专用壳，并注明原因）。
2. **Coordinator 集中管理提交**：`PropertyFieldHost`/`Coordinator` 之外，纯控件文件（`UI/PropertyEditors/Fields/`）中 Grep `EditorApp`、`Commands`、`SetProperty`、`CommandStack` 应为 **0 命中**。
3. **静态可变状态清零**：`UI/PropertyEditors/` 下除只读静态样式表外不应有跨面板共享的 `static` 草稿缓存（`FieldStateStore` 由 Host 实例持有）。
4. **异常安全结构**：所有 `BeginDisabled`、`BeginTable`、`BeginPopup` 在 `Fields/` 与 `PropertyFieldHost.cs` 中都有对应 `finally` 配对；不允许出现 `if (ImGui.BeginChild(...)) { ... ImGui.EndChild(); }` 这种漏 `EndChild` 写法。
5. **测试与行为**：
   - 新增纯逻辑断言全部 `PASS`，聚合标记输出；保护栏“故意改坏必报错”验证做过并恢复；
   - Editor SelfCheck 不新增失败项（对比阶段 0 基线）；既有自检中 Inspector/SceneProperty/ScriptField/Flags/GUI/容器相关断言全保留；
   - 前 7 阶段视觉对比：标签文本、`(?)` 图标、排列顺序、行间距、控件宽度、下拉候选显示、颜色透明度、只读文本格式与原面板一致（不凭“差不多”结论，看同参数截图）；
   - 撤销次数对比：前 7 阶段每个已迁移字段与原实现一致（第 8 阶段若执行，则验证场景连续字段恰好 1 次手势 = 1 条撤销）。

---

## 13. 接手后最容易踩的 10 个坑（速记清单）

1. 在控件里直接调 `_app.SetProperty`，以为只是把 helper 搬个位置 → 必须走 Binding。
2. 用 `result.Phase == Commit` 判断拖拽结束，忽略 ImGui 松手帧 `DragFloat` 返回 `false` → 必须追踪 `wasActiveLastFrame && !isActiveNow` 输出独立 `GestureEnded` 布尔。
3. 多分量控件在外层 Host 末尾调 `IsItemDeactivatedAfterEdit` → 追踪到的是行尾复位按钮；必须由控件内部汇总各分量激活状态。
4. `PreviewThenPush` 每帧都把 `BaselineBefore` 覆盖成当前帧初值 → 撤销只回退一步，而不是整次手势。
5. `ChangePropertyCommand` 直接存 `List<T>`/class 引用不 `SnapshotValue` → 预览就地改对象导致 old 引用一起变，Undo 无效。
6. 场景预览在播放态写 `comp.Properties` → 停止运行后污染底稿；统一走 `ApplyPropertySilent` 利用其 `IsPlaying` 保护。
7. 资产下拉把 `DisplayName`（文件名含扩展名）写进属性 → 破坏资源解析；存 `AssetEntry.Name`。
8. 切目标后 `FieldTransientState` 只按 `fieldKey` 存字符串缓冲 → A 节点的名称草稿串到 B 节点；Key 必须含 `node.Guid` 等稳定目标 ID。
9. 新建自检文件忘了在 `StoneEngine.Editor.csproj` 加 `<Compile Remove>`，或去单独 build 产品 Editor csproj 因没先 build `StoneEngine.Player.exe` 报 MSB Error → 见第 10 节规则。
10. 只看 `ConsoleVerify` 退出码为 0 就汇报“测试通过”，或对 `templates/` 缺失旧失败盲目重跑半小时想修绿 → 用 `grep '^FAIL '` + 阶段 0 基线失败集对比。

---

## 14. 实施记录（2026-12-26）

> 本节记录**实际落地内容与偏差**，不覆盖上面的原计划。未完成批次继续按原章节实施即可。

### 14.1 实际提交

分支：`feat/editor-property-fields`；起点：`018cbdb`。

| 提交 | 对应计划 | 内容 |
|---|---|---|
| `4088060` `feat(editor): add property field descriptors and value converters` | 提交 1 | 字段枚举/描述符/样式选项、结果与瞬态状态、`IPropertyEditorServices` 契约、`PropertyValueConverter`；ConsoleVerify PF-CONV-01..19 |
| `d2b9e53` `feat(editor): add basic property field components and drawer registry` | 提交 2 | Binding 接口/基类/委托 Binding、三种提交策略协调器、行外壳、Drawer 注册表、瞬态草稿分桶、字段草稿辅助；Bool/Numeric/Text/Enum/Flags/Choice/Vector/Color/Fallback Drawer；PF-COORD-01..13、PF-REG-01..10、PF-STATE-01..05 |
| `7512077` `refactor(editor): route inspector and engine settings through property fields` | 提交 3 | `ScenePropertyBinding` / `EngineSettingsBinding` / `EditorPropertyEditorServices`；Inspector 标量、bool、文本、枚举/Flags、颜色、向量、尺寸、矩形、只读/Nullable/EnabledWhen/模板覆盖行切流；EngineSettings 全部通用行切流；删除 EngineSettings 旧 `DrawProperty` |
| `10b1ba4` `refactor(editor): migrate asset reference rows to shared asset drawer` | 提交 4（仅资产部分） | `AssetReferenceField`；Inspector 资产/回调/脚本下拉改走服务与共享 Drawer；删除旧 `DrawAssetCombo` 与旧资产分支；PF-BIND-01..11 |
| `bc7d6ba` `refactor(editor): migrate Inspector script fields to shared property binding` | 提交 4（脚本字段部分） | `ScriptFieldBinding`；`DrawScriptFields` 的 float/int/bool/string/enum+Flags/Vector2 改走 Host/Binding；其余脚本字段类型保留旧「暂不支持」提示；PF-SCRIPT-01..04 |
| `4b8083b` `refactor(editor): migrate layer, quaternion and container properties to shared fields` | 提交 4（剩余部分，第二阶段） | `RenderLayerField` / `QuaternionField`；`SequenceField` / `NestedObjectField` + `SceneChildBinding` + `SceneCompositeOps`；删除全部 `DrawPropertyLegacy`/`DrawContainerProperty`/`EditValueInPlace` 等旧 Inspector 属性分支；新增独立自检 `EditorApp.PropertyFieldsSelfCheck.cs` |
| `6f34476` `refactor(editor): route post-processing and PPEF parameters through shared fields` | 提交 6（PPEF/后处理部分） | `PpefParameterBinding`（float/int/bool/Vector2/3/4/Color/Texture，`TableRowValueOnly` + `DraftOnly`）；Bloom/Color Grading 的 float/color 行改用 `DelegatePropertyBinding`；PF-PPEF-01..07 |
| `a554dcd` `refactor(editor): migrate Canvas scalar vector and rectangle rows to shared fields` | 提交 6（Canvas 标量/向量/矩形部分） | `CanvasPropertyBinding<T>`（`PreviewThenPush` + `IGestureBracketBinding`）；`DrawFloat/DrawVector/DrawRect` 切到 Host；VectorField 增加 `LabeledAboveComponents`、`RectangleF`、逐分量标签/范围；SelfCheck 新增 Canvas 手势快照断言 |
| `f08d547` `refactor(editor): route GUI node property helpers through shared fields` | 提交 5（GUI 基础 helper 部分） | `GuiNodePropertyBinding<T>`；`TextField/MultilineTextField/IntField/FloatField/BoolField` 切到 Host；文本/数值保留 `TrackEdit` 等价 PreviewThenPush，Bool 保持 ExecuteImmediate；PF-GUI-01..07 |
| `99f5456` `refactor(editor): route Particle emitter scalar vector color and enum rows through shared fields` | 提交 6（Particle 基础参数行部分） | `ParticleEditorPanel` 接 `PropertyFieldHost`；`FloatRow/IntRow/Vector2Row/ColorRow/EnumRow` 及其 Prop 包装改走共享 Drawer + `DelegatePropertyBinding`（DraftOnly）；保留白色标签、满宽/半宽、范围/步进/格式；`FloatPairRow`、曲线、渐变仍专用 |
| `aa7f2b5` `refactor(editor): migrate Canvas name text color and rotation rows to shared fields` | 提交 6（Canvas 剩余属性行部分） | `CanvasPropertyBinding<T>` 接管图元名称、文本内容、颜色行（`ColorField SwatchPopupRow`）与旋转滑块（`NumericField Slider`）；颜色弹窗开合映射为一次手势快照；可见/填充/翻转/纹理/九宫格仍专用 |
| `4abc25f` `refactor(editor): route GUI schema Bool Int Float rows through shared fields` | 提交 5（GUI schema 基础类型部分） | `DrawSchemaBool/DrawSchemaInt/DrawSchemaFloat` 改用 `GuiNodePropertyBinding<T>`；Bool 保持 `SetValueAndApply` + 默认键省略且不新增撤销；Int/Float 保持 PreviewThenPush、范围/格式；Enum/Color/Asset/Template/MultiLine 仍专用 |
| `0b91174` `refactor(editor): route GUI schema Enum and MultiLine rows through shared fields` | 提交 5（GUI schema 枚举/多行部分） | `DrawSchemaEnum` 用 `ChoiceField`（光标中文标签、`EmptyChoiceLabel=def.DefaultValue`、ExecuteImmediate + `ApplyOrientationSizeSwap`）；`DrawSchemaMultiLine` 用 4096/68px + items InlineHint；新增 `EmptyChoiceLabel`/`InlineHint`/`commitStatus` |
| `2ea6d71` `refactor(editor): route Particle min/max pair rows through shared Vector2 field` | 提交 6（Particle 成对行部分） | `FloatPairRow` 改用 `DelegatePropertyBinding<Vector2>` + `VectorField HalfRowPairs`；白色标签/半宽/范围/步进/`%.3f` 保留 |
| `2aa5e25` `refactor(editor): route Canvas visibility fill and flip toggles through shared bool rows` | 提交 6（Canvas 离散 bool 行部分） | `PropertyFieldOptions.InlineCheckboxLabel` + `BoolField` 行内复选；`CanvasCommitBinding<T>`（ExecuteImmediate → `CommitProperty` 旧命令名）；可见/填充/水平翻转/垂直翻转迁入 Host；SelfCheck 新增 Canvas 填充切换断言 |
| `b49b589` `refactor(editor): route Theme color rows through shared ColorField` | 提交 7（Theme 颜色行部分） | 18 个主题颜色行改走 `ColorField SwatchPopupRow` + `DelegatePropertyBinding<XnaColor>`（DraftOnly，写 `_working` + `_pendingApply`，无撤销）；`ColorField`/`EditorUiKit.ColorRow` 新增 `HexFormatter`/`SwatchTooltip` 保留 `#RRGGBB`/`#AARRGGBB` 与 Affects 提示；新增 `--panel=theme` 取证钩子 |
| `d9fce1a` `feat(editor): add opt-in coalesced scene property gestures` | 提交 8（opt-in） | `--coalesce-property-edits` → `EditorOptions` → `ScenePropertyBinding.EnableGestureCoalescing`；连续字段 PreviewThenPush，一次手势一条 ChangePropertyCommand；默认关闭；SelfCheck 新增 PolygonOffset 手势断言 |
| `e032dbb` `refactor(editor): route GUI schema Template row through shared ChoiceField` | 提交 5（GUI schema 模板部分） | `DrawSchemaTemplate` 用动态 `ChoiceField`（CompositeControls + 宽高、排除当前编辑控件、`（无）`）+ `DelegatePropertyBinding<string>` ExecuteImmediate → `GuiEditSession.SetCompositeTemplate`（结构/模板命令仍由会话负责） |
| `e4b5a8a` `refactor(editor): route GUI schema Asset row through shared ChoiceField` | 提交 5（GUI schema 资产部分） | `DrawSchemaAsset` 用纹理 Choice 列表（image 附宽×高）+ `GuiNodePropertyBinding<string>` ExecuteImmediate（`SetValueAndApply` + `ResolveGuiTexture`，保留缩略图）；清空仍复位活控件 |
| `1a23a2c` `refactor(editor): finish GUI schema Color and Text rows through shared fields` | 提交 5（GUI schema 收尾） | `ColorField SchemaDefaultFallback` 复刻「使用默认 Checkbox + 默认色块/覆盖 ColorEdit4 + 透明预设」，PreviewThenPush（切换/透明 Commit，释放 EndGesture）+ `HexFormatter=GuiColors.Format`；`DrawSchemaText` 256 字符；所有 GuiPropertyKind 均走 Host；仅 Overrides 仍专用 |
| `416955b` `refactor(editor): route Canvas texture picker through shared ChoiceField` | 提交 6（Canvas 纹理行） | `DrawTexturePicker` 改 `ChoiceField`（纹理 DisplayName → Entry.Name、`（无纹理）`）+ `DelegatePropertyBinding<string>` ExecuteImmediate → `SwitchTexture`（保留「设置纹理」+ 九宫格规则命令与 ReloadCanvasTextures）；保留未装载纹理红字 |
| `c4d0d1d` `refactor(editor): route Theme border thickness row through shared NumericField` | 提交 7（Theme 收尾） | `PropertyFieldOptions.ControlTooltip`；`DrawLayoutRow` 改 DraftOnly `NumericField Slider`（InlineFixedLabel/LabelWidth、0..8、原提示）；Theme 属性行全部共享 |
| `32bdc16` `refactor(editor): move Particle curve gradient atlas and texture rows to shared drawers` | 提交 6（Particle 收尾） | 新 `ParticleCurveField`/`ParticleGradientField` 自定义 Drawer（CustomDrawerKey 注册，拖拽状态入 Drawer）；纹理/图集 ChoiceField、源区域 BoolField/NumericField；Additive 与状态/操作按钮仍专用 |
| `fe8c713` `refactor(editor): route GUI Overrides value and schema rows through shared fields` | 提交 5（Overrides 值行与 schema 行） | `GuiOverrideBinding<T>`（IGestureBracketBinding：Begin 快照整表、ApplyPreview=set+WriteDraftLive+Notify、End=CommitOverrides 一条；Cancel 回滚 baseline）与 `GuiOverrideCommitBinding<T>`（ExecuteImmediate→PushDraft）；Bool/Int/Float/Text/Color 与全部 schema 值行迁入 Host；Anchor/Font/事件三态/选择器/树/摘要/开关头仍专用 |
| `39f26b3` `refactor(editor): route Particle additive checkbox through shared BoolField` | 提交 6（Particle 收尾） | `Additive` 改 `BoolField`（InlineCheckboxLabel）+ DraftOnly `DelegatePropertyBinding<bool>`；`changed` 仍汇入调用方 Normalize + SetProperty；Particle 仅剩预览/状态/操作按钮与纹理警告 |
| `2653b4f` `refactor(editor): route Canvas snap fields and nine-slice border rows through shared fields` | 提交 6（Canvas 收尾部分） | 吸附开关/网格/阈值改 BoolField/NumericField（DraftOnly，写 `app.Flags`、`DrawFloatRaw` 实例化）；九宫格四条边宽改 `NumericField + CanvasPropertyBinding<int>`（0..512、0.5 步进、重建 `NineSliceBorder`、RememberNineSliceRule、各自手势快照） |
| `d62ec95` `refactor(editor): route Track and Anim generic controls through shared fields` | 提交 7（Track/Anim 通用行） | Track：名称/目标节点/属性/回绕/启用 + 关键帧时间/值/颜色/缓动（ExecuteImmediate，保留 CommitTrackField/CommitKeyframeField 逐次撤销）；Anim：速度/关键帧时间/值/缓动/事件时间/Int/Float/String/帧时长（DraftOnly，保留 MarkDirty 无撤销）；画布/方法下拉/按钮仍专用 |
| `5ff2b82` `refactor(editor): route Graph parameter rows through shared fields and payload binding` | 提交 7（Graph 参数行） | 新 `GraphPayloadBinding<T>`（IGestureBracketBinding：Begin 快照 Payload、ApplyPreview 写 GraphParamStore+dirty、End 推一条 SetNodePayloadCommand；离散 ExecuteImmediate）；`DrawParamForm` Bool/Int/Float/Enum/Text 迁入共享；条件值/变量默认/Asset 行/画布仍专用 |
| `ddc6fc1` `refactor(editor): finish GUI Overrides anchor font and event rows` | 提交 5（Overrides 收尾行） | AnchorRow → FlagsEnumField（AnchorStyles）+ GuiOverrideCommitBinding；FontRow → ChoiceField + GuiOverrideCommitBinding<string>；事件三态 → ChoiceField + 哨兵 follow/unbind/method（保留 PushDraft 命令名）；目标选择器/树/摘要/开关头仍专用 |
| `47e5617` `refactor(editor): route Canvas nine-slice cut rows center mode and anchor toggles through shared fields` | 提交 6（Canvas 收尾） | `NineSliceCenterField`（保留三段 ButtonGroup，`CanvasCommitBinding<int>` → 「切换中央填充」）、`NineSliceCutField`（DragInt 外观/0.5 步进/动态边界，`CanvasPropertyBinding<int>` 手势快照）；锚点弹窗六开关改 BoolField（InlineCheckboxLabel、DraftOnly 写 ActiveAnchors） |
| `127ffed` `refactor(editor): route Graph condition values variable defaults and asset params through shared fields` | 提交 7（Graph 收尾） | `GraphEdgePayloadBinding<T>`（Begin 快照 Edge.Payload，End 推 SetEdgePayloadCommand；离散 ExecuteImmediate）、`GraphDomainBinding<T>`（DomainPayload + SetDomainPayloadCommand）；条件值 Bool/Int/Float/String + GraphVectorField 向量、变量默认值、AnimationParameter 默认值、Asset 参数行迁入共享；Graph 画布/工具栏/事件运算符等仍专用 |
| `ea473ec` `refactor(editor): route PostProcessing built-in combos and Anim loop wrap rows through shared fields` | 提交 6/7（PostProcessing 与 Anim 收尾） | `PostProcessingPanel.DrawComboProperty` 改 ChoiceField + DraftOnly（保 Off/Low/Medium/High、列宽/表格列、Dirty）；Anim Loop 与轨道 Wrap 改 ChoiceField（120/90px、MarkDirty）；事件方法下拉/添加轨道选择器仍专用 |
| `2ed5b8e` `docs(editor): keep pure field comment free of host references` | 审计清理 | RenderLayerField 注释去掉 EditorApp 字样，Fields 机械审计恢复 0 命中 |
| `2af151d` `fix(editor): use hidden combo label for asset reference rows` | 修复（验收反馈） | `AssetReferenceField.BeginCombo` label 从 `{preview}##v` 改为隐藏 `##v`：ImGui 会把 label 的可见部分画到组合框右侧，旧写法重复显示资产名并把「编辑/预览」按钮挤出面板；修复后资产名只在框内，按钮可见 |
| 文档提交（本提交） | 提交 9（部分） | 本记录、`15-editor.md`、`README.md`、`CHANGELOG.md` |

### 14.2 已落地

- **通用框架完整可用**：字段模型、值转换、Binding 策略、协调器、注册表、行外壳、瞬态状态、异常隔离；后续面板迁移可以直接复用。
- **Inspector 已迁移（全部 `[SceneProperty]` 行）**：`float`/`double`/`int`/`long`/`bool`/`string`、普通枚举、`[Flags]`、`Color`、`Vector2/3`、`Size2/Size2F`、`Rectangle`、只读文本、Nullable 清除、`EnabledWhen`、模板 `[覆盖]`/「还原」、全部 `AssetType` 资产引用（纹理/音频/视频/TileMap/Json/Font/Script/事件回调/计时器回调等）、`RenderLayer`、`Quaternion`、容器（`List<T>`/`T[]` 增删与元素递归）和嵌套对象（成员递归、null 创建实例、深度上限）。
  - `RenderLayerField` 复刻图层过滤 + 当前层保底 + 橙色错配警告 + 一键「修复」（宿主类型由 `ScenePropertyBinding` 解析后放 `Descriptor.HostComponentType`）；`QuaternionField` 复刻 2D 绕 Z 角度编辑。
  - 容器/嵌套：`SequenceField`/`NestedObjectField` 只画外壳与增删按钮；`SceneChildBinding` + `SceneCompositeOps` 以路径读取、克隆根值、写回父级后一次提交顶层属性。`AddElement`/`RemoveElement`/子元素改值/嵌套成员改值各生成一条顶层 `SetProperty` 撤销；嵌套 struct（如 `Text.RenderConfiguration`）写回值类型祖先；深度受 `ScenePropertyReflection.MaxContainerDepth` 限制；`ParticleEmitterData` 顶层序列的「编辑」仍可打开粒子编辑器。
  - 脚本字段 `[ScriptField]` 的旧 6 类（float/int/bool/string/enum 含 Flags/Vector2）已改走 `ScriptFieldBinding`；Color/Vector3/Quaternion/Size 等旧面板本来就不支持的类型继续显示原「暂不支持」提示。
  - 动态数值范围仍走 `IScenePropertyRangeProvider`；double 仍为 InputDouble；Transform 的 Position.Z=0 / Scale.Z=1 仍以禁用分量呈现；组件标题、分类顺序、节点头部和专用材质/轨道/补间区块未改。
  - 提交时机仍为 `ExecuteImmediate`（每次变化一条 `SetProperty` 撤销），写入仍完整经过 `EditorApp.SetProperty` / `ApplyPropertySilent`。
- **已删除** `InspectorPanel.DrawPropertyLegacy`、`DrawContainerProperty`、`DrawInlineElement`、`EditValueInPlace`、`DrawEnumEditor`、`DrawFlagsEnumEditor`、`DrawAssetCombo` 及旧范围/格式 helper；`InspectorPanel.cs` 从约 2879 行降到约 1820 行。`DrawProperty` 现在是无条件转发 `PropertyFieldHost` 的薄门面；旧 `InlineEditable`/Tween 专用区块仍由既有专用 UI 负责。
- **EngineSettings 已迁移**：全部原 `DrawProperty` 分支（bool/int/float/double/string/enum/Vector2/3/Color/Rectangle 及未知类型回退）改走 `EngineSettingsBinding` + `PropertyFieldHost`。
  - 实际源码是「编辑即写 `project.EngineSettings` 草稿；仅 `IsPlaying` 时 `ApplyEngineSettingLive`」，并非旧文档所说的“点应用才改草稿”；因此使用 `DraftOnly`，不产生撤销。`应用工程保存值`/`恢复引擎默认`/`刷新` 行为和分组外壳保持。
  - 修复 `(int)info.Max` 溢出：int 控件统一经 `PropertyValueConverter.ToIntBound`，用 `double.MaxValue`/`MinValue` 的上下界断言钉住。
- **后处理 / PPEF 已迁移**：`PpefParameterBinding` 覆盖 Float/Int/Bool/Vector2/3/4/Color/Texture 全部 PPEF 参数类型，使用 `TableRowValueOnly` 只画值列，逐类保留旧宽度（`_propertyValueWidth` / `ComplexValueWidth()`）、步进 0.01、格式 `%.3f`、String 上限 256；`DraftOnly` 仅调用 `effect.SetParameter` + `Dirty = true`，不进入撤销栈。`DrawPpefProperty` 旧类型 switch 已删除。Bloom/Color Grading 的 `DrawFloatProperty`/`DrawColorProperty` 也改走 `DelegatePropertyBinding`（`DrawComboProperty` 随后也改为共享 `ChoiceField` + DraftOnly `DelegatePropertyBinding<string>`，保留 Off/Low/Medium/High、原值列宽、两列表格与 `apply + Dirty` 语义）。
- **Canvas 标量/向量/矩形及剩余属性行已迁移**：`CanvasPropertyBinding<T>` 接 `CanvasEditSession.BeginGesture/EndGesture`（`PreviewThenPush` + `IGestureBracketBinding`），预览期只改图元 + `MarkDirty`，松手时整份资产快照 +1；`DrawFloat` 用 `MutedStacked` 标签/整宽并带 `[-max,max]` 值域，`DrawVector`/`DrawRect` 用 `LabeledAboveComponents`（Canvas 旧「起点  X」「X/宽」标签在上）；`RectangleF` 四分量浮点、宽高夹取 `[0,100000]`。第二轮把图元名称/文本内容（MutedStacked 满宽，64/256 上限）、颜色行（`ColorField SwatchPopupRow`，保留 `EditorUiKit.ColorRow` 的外观/透明预设/Hex/复位到白；取色弹窗开合 = 一次手势快照）、旋转滑块（共享 `NumericField Slider`，宽 72%、写回时 `NormalizeAngle`）也接入 Host。第三轮把可见性、填充、水平/垂直翻转改为 `BoolField`（`InlineCheckboxLabel` 行内复选框）+ `CanvasCommitBinding<bool>`（ExecuteImmediate → `CommitProperty`，保留「切换可见/切换填充/水平翻转/垂直翻转」命令名与单条快照）。纹理选择改为 `ChoiceField`（纹理 DisplayName → Entry.Name、`（无纹理）`）+ `DelegatePropertyBinding<string>` ExecuteImmediate → `SwitchTexture`，保留「设置纹理」+ 九宫格规则命令、ReloadCanvasTextures 与未装载提示；第四轮：吸附开关（启用吸附/显示锚点）改 `BoolField`（InlineCheckboxLabel、DraftOnly 直写 `app.Flags`、不入撤销），网格步长/吸附阈值改 `NumericField`（MutedStacked 满宽），`DrawFloatRaw` 改为 Host 驱动的实例方法；九宫格四条边宽改 `NumericField` + `CanvasPropertyBinding<int>`（满宽无标签、0..512、0.5 步进、按其余三边重建 `NineSliceBorder`、RememberNineSliceRule、每条边各自手势快照），移除旧的单次 TrackGesture。第五轮：九宫格中央填充模式改 `NineSliceCenterField`（保留三段 ButtonGroup + `CanvasCommitBinding<int>` → CommitProperty「切换中央填充」）；切分面板四边输入改 `NineSliceCutField`（DragInt 外观/0.5 步进/动态边界 + `CanvasPropertyBinding<int>`，每条边手势一条「拖拽图元」快照）；锚点弹窗六个开关改 `BoolField`（InlineCheckboxLabel、DraftOnly 直写 `CanvasSnapEngine.ActiveAnchors`）。有意保留：九宫格预览遮罩与拖线（`_nineSliceDragEdge`）、关闭/重置「重置为默认 1/3」/「自定义切分…」按钮、规则摘要、`锚点行为` 按钮与说明、图层可见/锁定双 Checkbox（同一行两个，迁移会改布局）、图元列表/编组/增删/排序/历史等选择与动作 UI。
- **Particle 基础参数行已迁移**：`ParticleEditorPanel` 接入 `PropertyFieldHost`；`FloatRow`/`IntRow`/`Vector2Row`/`ColorRow`/`EnumRow` 及 `FloatProp`/`IntProp`/`Vector2Prop`/`ColorProp` 改走共享 Drawer + `DelegatePropertyBinding`（`DraftOnly`，只改本地 emitter 副本；保留调用方每帧收尾的 `Normalize()` + 顶层 `SetProperty` 提交）。保留原白色 `TextUnformatted` 标签（`InspectorStacked`）、满宽/半宽布局、范围/步进/`%.3f`、Color 的 `AlphaBar|AlphaPreviewHalf`、Enum 的 Combo 语义。成对 min/max 行 `FloatPairRow` 也改用 `DelegatePropertyBinding<Vector2>` + `VectorField HalfRowPairs`（白色标签、半宽/范围/步进/`%.3f` 保留）。曲线/渐变编辑器抽成共享自定义 Drawer：`ParticleCurveField`/`ParticleGradientField`（`IPropertyFieldDrawer`，经面板注册 `CustomDrawerKey` + `PropertyFieldHost.DrawValueOnly` 路由；旧 `DrawCurveCanvas/CurveKeyRows/DrawGradientBar/GradientKeyRows` 及拖拽状态全部移入 Drawer，仍以 DraftOnly 报告 changed，由 `DrawEmitterDetail` 统一 Normalize+Commit）。纹理行改 `ChoiceField`（`（默认软圆）` + `DisplayName→Entry.Name`、缺失回退/红字），图集行改 `ChoiceField`（`（无）` 清空 AtlasAsset+SourceRects，选中仍 `ImportAtlas`）；源区域启用改 `BoolField`（InlineCheckboxLabel）、X/Y/W/H 改 `NumericField`（70px、范围/步进/缩进保留）。`Additive` 复选框也改用 `BoolField`（`InlineCheckboxLabel`）+ DraftOnly `DelegatePropertyBinding<bool>`，`changed` 仍汇入调用方 Normalize + SetProperty；Particle 仅剩预览/状态/操作按钮与纹理警告，未做真实帧验证。
- **GUI 节点基础属性行与 schema 基础类型已迁移**：`GuiNodePropertyBinding<T>` 适配 `GuiEditSession`：文本/多行/整数/浮点用 `PreviewThenPush`（每帧 set + `NotifyProperties`，手势结束 `Commands.Push(GuiValueCommand<T>)`，等价旧 `TrackEdit`）；Bool 用 `ExecuteImmediate`（`Commands.Execute(GuiValueCommand<bool>)`，等价旧 BoolField）。`TextField`/`MultilineTextField`/`IntField`/`FloatField`/`BoolField` 保持原签名/标签（MutedStacked，Bool 带是/否后缀）/最大值与范围，调用点未改。`DrawSchemaProperty` 的 Bool/Int/Float/Enum/MultiLine 分支改走 `DrawSchemaBool/Int/Float/Enum/MultiLine`：Bool 保留「默认值省略键 + `SetValueAndApply`，不新增撤销」、Int 保留 `def.Min/Max` 与 `FormatInt`、Float 保留 `0.1` 步进与 `FormatFloat` 写入；Enum 用 `ChoiceField` + `EmptyChoiceLabel=def.DefaultValue`、光标中文标签、`ApplyOrientationSizeSwap` 同命令写回（ExecuteImmediate）；MultiLine 保留 4096 上限、68 高度与 `items` 提示（新 `InlineHint`）。Template 用动态 `ChoiceField` + `DelegatePropertyBinding<string>`（ExecuteImmediate → `GuiEditSession.SetCompositeTemplate`，结构/模板命令仍归会话）；Asset 用纹理 `ChoiceField` + `GuiNodePropertyBinding<string>`（image 附宽×高，`SetValueAndApply` + `ResolveGuiTexture` 保留清空复位与缩略图）。最终 `DrawSchemaColor` 用 `ColorRowLayout.SchemaDefaultFallback` 复刻「使用默认 Checkbox + 默认态只读色块 / 覆盖态 ColorEdit4 + 透明预设」：空串=默认、`HexFormatter=GuiColors.Format` 写 `#RRGGBB`/`#RRGGBBAA`、`ResetValue`=生效主题色；`PreviewThenPush`（切换/透明预设走 Commit，ColorEdit4 释放走 EndGesture）保持旧 `TrackEdit` 的入栈时机与默认键语义。`DrawSchemaText` 走共享 Text 行（256 上限、PreviewThenPush SetValue）。Switch 的 default 只做未知类型防御；GUI schema 的全部 `GuiPropertyKind` 均已走 Host。Overrides 的通用值行（Bool/Int/Float/Text/Color）与全部 schema 值行（Bool/Int/Float/Color/Enum/Text/MultiLine）已迁入 Host：连续行用 `GuiOverrideBinding<T>`（`IGestureBracketBinding`：Begin 快照整张 `node.Overrides`，ApplyPreview 执行原 `set + WriteDraftLive + Notify("覆盖 X")`，End 调 `CommitOverrides(before, "覆盖 X")` 一条命令，Cancel 回滚整表），离散行用 `GuiOverrideCommitBinding<T>`（ExecuteImmediate → 原 `SetSchemaValue/set + PushDraft`）；后续又迁移了 AnchorRow（共享 FlagsEnumField，选项以枚举名显示，舍弃旧双语标签，带全选/清空入口）、FontRow（ChoiceField：`（继承资产）` 为空值，缺失当前值原样显示）与 DrawOverrideEventRow（ChoiceField，内部哨兵值区分跟随模板/解绑/方法名，保留 `覆盖事件 X` / `解绑事件 X` 的 PushDraft 命令与三态显示）。有意保留：覆盖目标选择器、覆盖树行/摘要行、覆盖开关头本身（`##on` Checkbox + 跟随模板文字）与覆盖事件行内的方法提示；`TrackDraftEdit`/`_ovBefore` 已无调用者但保留。
- **Theme 颜色行已迁移**：`ThemeEditorPanel` 接入 `PropertyFieldHost`；18 个颜色行改走 `ColorField`（`SwatchPopupRow`）+ `DelegatePropertyBinding<XnaColor>`（DraftOnly：写 `_working` 并置 `_pendingApply`，不进入撤销栈，保持旧主题编辑语义）。`ColorField`/`EditorUiKit.ColorRow` 增加 `HexFormatter` 与 `SwatchTooltip` 可选参数：Theme 保留 `#RRGGBB`（不透明）/`#AARRGGBB`（含透明）显示与 `Affects + "点击取色"` 悬停提示；复位到基线，保留原 Hex/复位布局。共用行带入通用透明预设（44px 色块，原 48px），标签/Hex 变为行内弹性布局（原固定标签列），窄宽度换行逻辑由 `EditorUiKit.ColorRow` 决定；这些视觉差异已用 `--panel=theme --smoke=150` 实帧截图确认。第二轮把 `DrawLayoutRow` 的边框粗细也迁到 `NumericField Slider`（InlineFixedLabel/LabelWidth、0..8、`ControlTooltip` 保留原提示，DraftOnly 写 `_working.BorderThickness` + `_pendingApply`）；Theme 编辑器的属性行现已全部共享，截图不可见该行（需滚动），仅做编译/帧运行无异常验证。
- **Track / Anim 通用字段已迁移**：TrackEditorPanel 接入 Host；轨道名称（TextField 64）、目标节点（ChoiceField：`（自身）`/路径/缺失项，Guid+Path 写回）、目标属性（ChoiceField，保留剪辑占用过滤、占用提示与 Retarget + `_selectedComponent=0`）、回绕（ChoiceField 120px）、启用（BoolField 行内复选，保留与回绕同一行）；关键帧时间（NumericField 0..600/步进 0.02/110px/`%.3f`）、值（Float NumericField 150px；Vector2/3/4 VectorField NativeDragN 220/280/-1；Color DirectColorEdit；均无界或原范围）、缓动（EnumField 130px），全部 ExecuteImmediate → 原 CommitTrackField/CommitKeyframeField，保留逐次 SetProperty/撤销与命令名。AnimEditorPanel 接入 Host：速度（NumericField 0.05..8、步进 0.01、`-96px`、`速度 %.2f×`）、关键帧时间（0..TotalDuration、步进 0.005、100px、`%.3f s`，保留排序与选中键重定位）、关键帧值（Float 90px / Vector2 NativeDragN 150px、步进 0.5 / Color DirectColorEdit 200px，0..1）、缓动（EnumField 110px）、事件时间/Int/Float/String（86/80/80/140px，128 上限；保留 ClampEventTimeToFrame）、选中帧时长（`-140px`、0..10、步进 0.005）与默认帧时长（`-160px`、0.001..10、步进 0.005），全部 DraftOnly，保持原 MarkDirty/no-undo 与 `_dirty`。后续又迁移了 Anim Loop 下拉与轨道 Wrap 下拉（ChoiceField + DraftOnly 写 LoopMode/WrapMode + MarkDirty，保留 120/90px 宽度；状态键按轨道 index 隔离）。有意保留：时间轴/曲线画布、Anim 事件方法下拉（逐项方法/来源提示 + 底部说明 + 空态，共享 ChoiceField 无法完整呈现）、添加轨道操作选择器、Node/AnimationEvent 只读提示、所有增删/预览/保存按钮。
- **Graph 参数表单已迁移（部分）**：新增 `GraphPayloadBinding<T>`（`PreviewThenPush` + `IGestureBracketBinding`：Begin 快照 `GraphNode.Payload`，ApplyPreview 走 `GraphParamStore.SetNumber/Set` 并置 `_dirty`，End 在 Payload 变化时推一条 `SetNodePayloadCommand` 并 `MarkDirty()`，Cancel 恢复基线 Payload；离散 Bool/Enum 走 ExecuteImmediate 的 `CommitPayload` 等价路径）。`DrawParamForm` 的 Bool（BoolField 行内 + TableRowValueOnly）、Int（NumericField、满宽、步进 1、无界）、Float（步进 0.01、`%.3f`、无界）、Enum（ChoiceField，Value/Label 映射）与 Text（256 上限）已迁入 Host；标签/Tooltip/宽度保留。后续又迁移：`DrawConditionValueEditor` Bool/Int/Float/String 改 `GraphEdgePayloadBinding<T>`（Bool 保持 false/true 下拉 ExecuteImmediate，连续行 PreviewThenPush + End 推 `SetEdgePayloadCommand`），Vector2/3/4 用 `GraphVectorField` 自定义 Drawer（保留 `值（N 维向量）`/X/Z 标签、80px InputFloat、两列、`%.4g`）；变量默认值 Bool/Int/Float/String 用 `GraphDomainBinding<T>`（End 推 `SetDomainPayloadCommand`，命令名可为「改变量默认值」）；AnimationParameter 默认值改用共享/域绑定；Asset 参数行改 `ChoiceField` + `GraphPayloadBinding<string>`（保留 `（无）`、缺失 `（当前）…`、DisplayName、右侧「编辑」按钮与 48px 留位）。已知视觉差异：共享 NumericField Input 不再显示旧 `+/-` 步进按钮；String 条件不再显示 `如 run` 占位；AnimationParameter 向量分量标签由灰色改为 InlineFixedLabel 普通色；旧 AnimationParameter Bool 默认值不显式推命令，现会推「改变量默认值」（行为修正）。有意保留：节点图画布/端口/连线、工具栏与节点重命名、变量名/类型行、事件/运算符/触发器下拉、通用 AI 条件行（变量/运算符/值旧路径）、条件事件值行。
- **资产引用**：显示 `DisplayName`、存储 `AssetEntry.Name`；TileMap 无「（无）」；缺失值只显示占位、不自动改写；右侧「编辑/预览」按钮继续通过 `AssetEditorRegistry` 判定；回调缺失保留旧红字文案（Event：`未找到`，Timer：`未找到匹配方法`）。**验收修复（2af151d）**：`BeginCombo` 的 label 改为隐藏 `##v`（原先把 `preview` 作为 label 可见部分，被 ImGui 画在组合框右侧，造成资产名重复显示并把编辑/预览按钮挤出面板）；修复后资产名只出现在框内，`编辑/预览` 按钮完整可见。以 GUIDesktop 探针（展开 UIDesktop、`--ui-scale=0.8`）截图 `shots-asset/asset-row6.png` 对照确认。
- **测试**：`EditorPropertyFieldTests` 共 76 条 PF 断言（转换 19、协调器 13、注册表 10、状态分桶 5、Binding 契约 11、脚本字段 4、PPEF 7、GUI 7），聚合标记 `EDITOR_PROPERTY_FIELDS_ALL_PASS`；新增 `EditorApp.PropertyFieldsSelfCheck.cs`（仅独立 SelfCheck 编译、产品 csproj 已 Compile Remove）在真实 `EditorApp` 上验证嵌套类 `Text.Effects`、嵌套 struct `Text.RenderConfiguration`、序列 `RigidBody2D.PolygonVertices`、Canvas 手势的改值/增删/Undo/Redo，并打印 7 条 `[SelfCheck] 属性字段… PASS`（嵌套×2、序列×2、手势合并×1、Canvas 手势/离散×2）。Particle 曲线/渐变/图集与 Overrides 的值行迁移只做编译 + 代码走查，尚无真实帧断言。
- **异常安全**：行外壳 `BeginDisabled` 全部 `try/finally`；Drawer 的 `BeginCombo`/`BeginDisabled`/`BeginPopup` 与 `PushStyleColor` 均配对；`Fields/` 中 `EditorApp|Commands|SetProperty|CommandStack|SceneNodeData` 命中数为 **0**。

### 14.3 与原计划的偏差 / 未完成项

**最终范围**：提交 1–4 的全部内容、提交 5 的 GUI 基础行/schema 全部类型/Overrides 值行与锚点/字体/事件行、提交 6 的 PPEF/后处理/Canvas/Particle 全部属性行（含曲线/渐变/九宫格/图集自定义 Drawer）、提交 7 的 Theme/Track/Anim/Graph 全部通用属性行、提交 8 的场景手势合并，均已实现并验证。剩余未迁移清单均为**有意保留的专用交互/画布/列表 UI**（见 14.3/14.6），不再承担“通用属性字段”职责。

- **未迁移（仍走旧实现，功能不回归）**：
  - Inspector 已无 `DrawPropertyLegacy`/`DrawContainerProperty`/`EditValueInPlace` 旧属性分支。保留的旧专用 UI 仅限：节点头部、材质/轨道/补间专用区块、`InlineEditable` Tween 表单（不进通用容器）；`ScriptField` 未支持的 Color/Vector3/Quaternion/Size 等仍显示原「暂不支持」文案。
  - 提交 5：GUI 节点基础属性行与 schema 全部 GuiPropertyKind 已迁移；Overrides 的通用值行、全部 schema 值行、AnchorRow、FontRow、事件三态行也已迁移；有意保留：Overrides 的目标选择器、覆盖树/摘要行与覆盖开关头本身。
  - 提交 6：PPEF、后处理内置 float/color/combo 行、Canvas 属性行（标量/向量/矩形/名称/文本/颜色/旋转/可见/填充/翻转/纹理）、Canvas 吸附/网格/阈值、九宫格四条边宽/切分四边输入/中央模式、锚点弹窗开关、Particle 基础/成对/曲线/渐变/纹理/图集/源区域/Additive 行已完成；有意保留：Canvas 九宫格预览遮罩与拖线、关闭/重置/自定义切分按钮、规则摘要、锚点行为按钮、图层可见锁定双 Checkbox、图元列表/编组/增删/排序、Particle 预览/状态/操作按钮与纹理警告（共享字段只读文本）。
  - 提交 7：Theme 颜色行与边框粗细、Track/Anim 通用字段（含 Loop/Wrap）、Graph 参数/条件值/变量默认值/Asset 行均已迁移；有意保留：Track/Anim 时间轴/曲线画布、Anim 事件方法下拉与添加轨道选择器、Graph 节点图画布/端口/连线/工具栏/重命名/事件运算符下拉/通用 AI 条件行、AI/TileMap 掩码与 AI 工作台（本轮范围外）。
- 提交 8（已实施，opt-in）：新增 `--coalesce-property-edits`，经 `EditorOptions.CoalescePropertyEdits` 写入 `ScenePropertyBinding.EnableGestureCoalescing`。开启后场景连续字段走 `PreviewThenPush`，一次拖拽/输入手势结束补一条 `ChangePropertyCommand`；默认仍为 `ExecuteImmediate`。离散字段仍是一次变化一条命令，容器子字段固定 `ExecuteImmediate`，播放态仍只改 live 不入栈。由 SelfCheck 的 PolygonOffset 手势断言覆盖（两次 Preview 0 条、EndGesture +1、Undo/Redo 正确）。
- **容器/嵌套的边界**（实现取舍）：
  - 子字段（元素/嵌套成员）统一使用 `ExecuteImmediate`：每改一次值/增删一次各生成一条顶层 `SetProperty` 撤销；**未支持** `PreviewThenPush` 的整手势合并（父级 Binding 单独切策略时，容器子字段仍是逐次撤销）。
  - 嵌套成员继承 `ScenePropertyInfo` 的 `Min/Max/Step/AssetType/EnumType` 与 `RowLabel`/`(?)`；但**未**在嵌套对象内部求值 `EnabledWhen`，也**未**给嵌套成员加 Nullable 清除按钮（旧容器也没有）。嵌套 float 的步进会随元数据（默认 1.0）而不是旧 `EditValueInPlace` 的 0.05；序列元素为保旧观感仍用 0.05。
  - 容器元素无 `[SceneProperty]` 元数据：字符串上限 256、无范围、Vector2 半宽 70、新增类型（Vector3/Size/Rectangle/资产等）走通用默认；数组与 `List<T>` 增删后按声明类型重建，嵌套 struct 递归写回值类型祖先。
  - `ForceOpen` 仅在 `_app.IsSelfCheck` 时传给容器；产品模式仍默认收起折叠头，保持旧行为。`ForceOpen` 也会让自检模式展开组件头，便于覆盖绘制路径。
- **接口增量**（不影响原契约语义）：`IPropertyBinding` 新增 `CommitPolicy`、`StateTargetKey`、`GetRevision`；新增复合能力接口 `ISequencePropertyBinding`/`INestedPropertyBinding`；`PropertyFieldContext` 增加 `Binding`/`Host` 供容器递归；`PropertyFieldDescriptor` 增加 `HostComponentType`；`PropertyFieldOptions` 增加 `FallbackStep`/`NumericStepOverride`/`VectorStepOverride`/`VectorFormatOverride`/`LockedVectorComponents`/`HalfRowFillWidth`/`MultilineHeight`/`MaxLengthOverride`/`ReadOnlyFormatter`/`ResetValue`/`LabelWidth`/`ForceOpen` 等保真参数；`IPropertyEditorServices` 增加带描述符的 `OpenOrPreviewAsset` 与 `GetAssetActionLabel`；`VectorRowLayout` 增加 `BareStackedComponents`（EngineSettings Rectangle 旧样式）。
- **优先保证视觉一致的选择**：
  - Inspector 普通标量行**不**强制 `SetNextItemWidth(-1)`，沿用旧 ImGui 默认宽度；EngineSettings 仍 `-1`；向量分量仍由 `FieldLabel` 样式的 `-1` 满宽。
  - 矩形标签沿用旧源码 `X/Y/W/H`（不是 handoff 草稿写的 Width/Height）；EngineSettings 的 Rectangle 用无标签逐行样式。
  - `Color` 从 Vector4 回写改用统一四舍五入/钳制（旧 Inspector 是截断、旧 EngineSettings 走 XNA ctor）；默认宽度 0 像素级对比无差异。
  - `double` 仍为 `InputDouble`；ImGui.NET 无 `SliderDouble`，`NumericMode=Slider` 时 double 仍走 Input。
- **有意的小行为变化**（已写入提交说明/CHANGELOG）：
  - 缺失资产引用从旧「预览成（无）」改为 `原值 [!] 未找到` 只读占位；存储值不变，需用户主动选择才改写。
  - 旧 `EnabledWhen` 禁用时「还原」按钮也在 `BeginDisabled` 内，实际上不可点；新行外壳让「还原」保持可点，并在 `finally` 配对 `EndDisabled`，解决 Stack 配平问题。
  - `long` 使用跨帧草稿，允许输入 `-`、多位数中间态；只在解析成功时提交，失焦无效则回模型值。撤销仍是每次合法变化一条（未改提交粒度）。
- **文档纠正**：
  - `EngineSettingsPanel` 没有独立 `_draft` + 延迟 Apply；真实状态见 14.2。基线不存在 `ResolveValue` 之外的第二份数据源。
  - `ScenePropertyReflection` 实际不支持 `long`/`Vector4`（`long` 分支为历史遗留；`Vector4` 不在检查器主链路）；`Quaternion` 是真实存在的受支持类型，现由 `QuaternionField` 接管。
  - 基线 `verify-scene-property-kinds` 已失败 3 项（探针属性数 9≠8、Order 标签“启用描边”≠“描边·启用”、Text.Effects 非末位）；不是本次改动引入，本次未修复也不掩盖。
- **验证局限**：
  - 自检新增了真实 `EditorApp` 上的 Binding/Undo/Redo 断言和真实帧绘制（`--selfcheck --shot` 可见 RigidBody2D 序列容器元素行），但没有用真实鼠标执行拖拽/点击手势；`IGestureBracketBinding` 现由真实 `CanvasEditSession` 自检覆盖（两次 Preview + EndGesture → 快照仅 +1、Undo/Redo 正确），但 Canvas 检查器各图元的真实帧展开未逐类截图。
  - 资源下拉/脚本回调/Flags 弹窗/嵌套成员的**交互点击**未做人机自动化（CUA 对本应用访问超时）；嵌套对象只在无 UI 帧的绑定自检里改值（Text 在 TrackEditor 预览组合下触发既有 RenderManager Camera 断言，故在截图前移除；未强行修复该无关问题）。
  - 自检运行环境与基线一致：`--selfcheck --smoke=90` 退出 0、无 FAIL，但框架不打印全局汇总且后续 R2 阶段未在本机 90 帧内跑完；不能把它宣称为“全套自检完成”。

### 14.4 验收证据（最终工作树，临时日志均在 `.temp/property-fields/`，不入库）

- **构建**（全部 `-c Debug --no-restore`）：
  - `src/Engine/StoneEngine.sln`：exit 0，0 errors。
  - `src/Editor/StoneEngine.Editor.sln`：exit 0，0 errors（含产品 Editor 与独立 SelfCheck）。
  - `tools/StoneEngine.ConsoleVerify`：exit 0，0 errors。
  - `tools/StoneEngine.Scaffold`：exit 0，0 errors。
- **ConsoleVerify**（手势合并提交后最终复跑）：exit 0（工具即使有 FAIL 也可能返回 0）；`PASS` 总计 2539（基线 2463 + 新增 76），`FAIL` 总计 7，失败集合与基线**完全一致**：`SD01, SD02, SD05, SD09, SD10, SD11, P4V17h`（均为仓库缺 `templates/`/外部工程夹具）；`PF_*` 0 FAIL，`EDITOR_PROPERTY_FIELDS_ALL_PASS`。容器/嵌套、Canvas 手势与场景手势合并正确性主要由 SelfCheck 的真实 `EditorApp`/`CanvasEditSession` 断言覆盖而非纯逻辑 ConsoleVerify；GUI helper 由真实 `GuiEditSession` 的 PF-GUI 断言覆盖。
- **保护栏有效性**：临时删除 `ToIntBound` 的上下界钳制并重建 ConsoleVerify，出现 `FAIL PF-CONV-01` 与 `FAIL PF-CONV-03`、`EDITOR_PROPERTY_FIELDS_FAILED=2`；恢复后重建并复跑（脚本字段提交前为 58 PASS / 0 FAIL，最终为 62 PASS / 0 FAIL）。破坏版本未提交。
- **Scaffold**：`verify-save` exit 0 / PASS；`verify-sceneassets` exit 0 / PASS；`verify-scene-property-flags` exit 0 / PASS；`verify-scene-property-kinds` exit 1，3 条 `[FAIL]` 与基线逐条一致（见 14.3）。
- **Editor SelfCheck**：`StoneEngine.Editor.SelfCheck/.../StoneEngine.Editor.exe --selfcheck --smoke=90`：exit 0，86 行，65 条含 PASS 行（+7 条属性字段断言），0 FAIL / 0 Unhandled exception；末尾仍走到 TrackEditor 预览，与基线阶段一致。断言：`属性字段嵌套绑定 PASS`（Text.Effects.OutlineThickness 2→3.5，1 次 Undo/Redo）、`属性字段嵌套结构体 PASS`（Text.RenderConfiguration.Sampler LinearClamp→PointClamp 写回外层，Undo/Redo）、`属性字段序列元素 PASS`（PolygonVertices[0] 改值落盘，根仍为 List<Vector2>，1 次 Undo/Redo）、`属性字段序列增删 PASS`（Add/Remove 各 1 条顶层撤销）、`属性字段手势合并 PASS`（PolygonOffset 两次 Preview 0 条、EndGesture +1、Undo/Redo 正确）、`属性字段 Canvas 手势 PASS`（两次 Preview 期间 0 快照，EndGesture 后 +1，Undo 2.0 / Redo 6.0）、`属性字段 Canvas 离散提交 PASS`（切换填充立即 +1 条快照，Undo/Redo 正确）。
- **截图对比**（1439×818，`--ui-text-ss=1`，同一 `.smgproj` 副本）：
  - EngineSettings：`--panel=engine --smoke=150` 后与基线逐像素比较，**除控制台时间戳区域（y≥590）外差异像素 = 0**；第二阶段重新取证仍为 0（`shots-after/engine-settings-stage2.png`；基线在同目录 `baseline/shots/`）。
  - Theme：`--panel=theme --smoke=150 --shot=...` 渲染 18 个颜色行，取色块/透明预设/标签/Hex（`#RRGGBB`）/复位均正常，无异常；截图 `.temp/property-fields/shots-theme/theme-after.png`。原「固定标签列」变为共享行的行内弹性布局，并新增通用透明预设。
  - Inspector：`--selfcheck --smoke=150 --shot=...` 保留展开的 Transform 行；对照标签色、位置/旋转/缩放分量、Z 锁定、行距与基线旧实现一致，无崩溃。第二阶段自检强制展开组件后，把 Inspector 临时滚到底部取到 `shots-after/stage2-selfcheck-bottom.png`：可见「闭环链顶点（0）」空序列（含「+ 添加」）与「多边形碰撞体顶点（2）」展开的 `10.00 11.00 / 32.00 32.00` 两行 Vector2 元素及各自「移除」按钮，与绑定测试后的真实文档一致；滚动取景 hook 已在取证后移除，未入库。
  - 嵌套对象 UI（Text.Effects/RenderConfiguration）未做整窗截屏：Text 加入 TrackEditor 探针后在既有渲染管线触发 `TextRenderer ... Camera` 断言，故绑定断言后即移除；该既有问题未在本次修改。
- **机械审计**：`Fields/` 对 `EditorApp|Commands|SetProperty|CommandStack|SceneNodeData` 为 0 命中；`UI/PropertyEditors/` 无跨面板可变静态草稿缓存（仅只读样式/单例/纯静态函数）；`EngineSettingsPanel` 通用属性分支裸 `DragFloat/DragInt/InputText/Checkbox` 命中为 0（剩余为手写渲染设置页等专用外壳）；`InspectorPanel` 剩余裸调用仅在节点头部、材质/轨道/补间等专用 UI；旧属性分支（`DrawPropertyLegacy` 等）Grep 为 0。

### 14.5 后续接手顺序（建议）

1. 通用属性字段迁移已收口；后续只建议补真实脚本节点的交互回归、嵌套对象与各专属面板的鼠标/键盘手势验收（CUA 对编辑器访问超时，本轮未做真实鼠标操作）。
2. 有意保留的专用 UI（见 14.3/14.6）如需继续，应按“自定义 Drawer / 面板级交互”单独立项，不要重新引入旧的逐类型属性 switch。
3. 若后续要把容器也接入 `PreviewThenPush`，需让 `SceneChildBinding` 维护整棵父级基准并补 `PushAppliedCommit`；当前明确只支持 `ExecuteImmediate`。
4. `PreviewThenPush` 场景手势合并已作为 `--coalesce-property-edits` opt-in 落地；后续可补复杂场景 `ApplyPropertySilent` 每帧开销实测与交互验收。

### 14.6 最终交付状态（2026-12-26）

- **代码**：Inspector/EngineSettings/PPEF/PostProcessing/Canvas/Particle/Theme/GUI（基础行+schema+Overrides 值行/Anchor/Font/事件）/Track/Anim/Graph 的通用属性值行均通过 `PropertyFieldHost` 与共享 Drawer 或共享自定义 Drawer（`ParticleCurveField`/`ParticleGradientField`/`NineSliceCenterField`/`NineSliceCutField`/`GraphVectorField`）绘制；`Fields/` 对 `EditorApp|Commands|SetProperty|CommandStack|SceneNodeData` 的机械审计为 **0 命中**；旧 Inspector 属性分支与 PPEF 类型 switch 已删除。
- **提交 8**：`--coalesce-property-edits` opt-in 场景手势合并已落地并由 SelfCheck 的 PolygonOffset 断言覆盖（默认关闭）。
- **验收反馈修复**：资产引用行 `BeginCombo` 隐藏 label 修复（`2af151d`），探针截图 `shots-asset/asset-row6.png` 确认资产名不再显示在选择框右侧，「编辑」按钮完整可见（修复前 `asset-row4.png` 可见右侧重复名称且按钮被挤出）。
- **最终验证（本轮收尾）**：Engine / Editor / ConsoleVerify / Scaffold 构建 **0 errors / exit 0**；ConsoleVerify **2539 PASS / 7 FAIL**（失败集合与基线一致：`SD01, SD02, SD05, SD09, SD10, SD11, P4V17h`，均缺外部夹具），`PF_*` **76 PASS / 0 FAIL**，`EDITOR_PROPERTY_FIELDS_ALL_PASS`；SelfCheck `--smoke=90` **86 行 / 65 PASS / 0 FAIL / 0 未处理异常**，`--smoke=400` **87 行 / 66 PASS / 0 FAIL**（含「后处理面板冒烟 PASS」）；TrackEditor 预览 PASS；Theme `--panel=theme --smoke=150` 正常落盘截图。
- **未做/已知边界**：CUA 对编辑器访问超时，未做真实鼠标手势；Particle/Graph/Overrides/nine-slice 自定义 Drawer 以编译 + 代码走查 + 通用绑定断言验证，未逐项做真实帧交互截图；这些后续验收不等同于属性迁移未完成。

## 15. Inspector 面板增强（2026-12-27）

本轮按验收反馈继续增强检查器；三项能力都落在共享组件层，Inspector 只做编排，不在某个组件/面板里写专属分支。

- 实现提交：`9010036` `feat(editor): add inline vector rows, registerable property group panels and searchable asset pickers`（本记录与 Wiki/CHANGELOG 另有文档提交）。

### 15.1 紧凑并排的向量 / 尺寸 / 矩形行

- `VectorField` 新增 `VectorRowLayout.InlineComponents`：
  - 先在当前可用宽度内实测各分量标签宽度，再给每个分量分配等宽预算：
    `componentWidth = max(32, (avail - ΣlabelWidth - count*labelGap - (count-1)*groupSpacing) / count)`；
    组间间距为 `0.75 * ItemSpacing.X`，标签与控件间距 2px。
  - 逐分量 `SameLine` 形成 `X[ ] Y[ ] Z[ ]`、`X[ ] Y[ ] W[ ] H[ ]`（Size2F 为 `W/H`）；锁定分量（如 Transform 的 Position.Z / Scale.Z）仍显示禁用控件并保留标签。
  - `count == 1` 时走 `SetNextItemWidth(-1f)` 铺满整行；`count == 0` 不发生。
  - `VectorField` 仍按 `Descriptor.Kind/ValueType` 读值，手势聚合/预览/提交不变。
- Inspector 的 `ScenePropertyBinding.BuildOptions` 默认 `VectorLayout = InlineComponents`；其它面板（材质参数、引擎设置、Overrides、Particle、Canvas 等）可继续显式使用 `StackedComponents`/`HalfRowPairs`/`NativeDragN` 等旧布局，互不影响。
- 实证截图：`.temp/property-fields/shots-asset/inspector-vector.png`（`tabletop`，`--ui-scale=0.8`，组件头为取证临时展开）：Transform 的 Position/Scale 显示为单行 `X/Y/Z`，Sprite 的 Pivot/Offset 显示为单行 `X/Y`。临时展开未入库。

### 15.2 可注册的属性列表面板（内置「阴影参数」）

- 新增 `UI/PropertyEditors/PropertyGrouping.cs`：
  - `PropertyGroupDefinition`（Key/Title/Matcher/DefaultOpen/MinCount；`ByCategory(...)` 同时支持纳入未标注 Category 的同类属性名）；
  - `PropertyGroupSection`、`PropertyGroupPlanItem`；
  - `PropertyGroupRegistry`：`CreateDefault()` 注册内置 `shadow` 组 —— 标题「阴影参数」，匹配 `Category == "阴影"` 或属性名 `CastsShadow`，`MinCount = 2`，默认折叠（与「材质」一致）；
  - `BuildPlan(properties, componentType, componentTypeKey)`：只处理传入的已过滤列表，命中且达到 MinCount 的属性收进面板，面板出现在该组第一个属性原本的位置；组内保持原顺序，并从扁平列表移除；单属性组回退成普通行。
- Inspector 接入：
  - 抽出 `DrawInspectorPropertyRow`（读数/锁定判定/异常隔离）供普通行和分组复用；
  - 新增 `DrawPropertyGroup`：`CollapsingHeader("阴影参数")` + 展开后缩进 14px 绘制组内全部属性；自检强制展开便于截帧；
  - 既有材质、轨道、补间、NineSlice 等专用区块继续走各自逻辑，不参与注册表分组（不会重复）。
- 元数据补齐：`Light2DComponent.CastsShadow` 增加 `Category = "阴影", Label = "投射阴影", Order = 9`（DirectionalLight 原本已有）；于是 DirectionalLight 与 PointLight/SpotLight 等 Light2D 组件的 4 个阴影属性全部进入「阴影参数」面板，中文标签一致。
- 扩展方式：在初始化处 `PropertyGroupRegistry.Register(new PropertyGroupDefinition(...))` 即可新增其它语义面板，不需要修改 Inspector 主循环。
- 实证截图：`.temp/property-fields/shots-asset/inspector-shadow.png`（`dir_light`，临时强制组件与分组展开取证，截图可见「阴影参数」及「投射阴影」；产品默认分组折叠，临时开关未入库）。分组完整性由 PF-INSP-01..05 钉住。

### 15.3 可检索资产选择器与可识别资产自动识别

- `AssetReferenceField`（所有 `PropertyFieldKind.Asset` 行的共享 Drawer）：
  - `BeginCombo` 增加 `HeightLarge`；弹窗顶部固定一个 `InputTextWithHint("##asset_search", "搜索资产…")` 检索框；
  - 首次打开自动 `SetKeyboardFocusHere()`，可直接键入；关闭时清空检索词（`IFieldTransientState` 存 `asset.filter`/`asset.wasOpen`，按 Host 的字段槽隔离，不跨行串词）；
  - 过滤不区分大小写，匹配 `DisplayName` / `StoredValue` / `Tooltip`（`AssetReferenceField.MatchesSearchFilter` 可单测）；`（无）`、当前缺失占位、回调无方法提示、`编辑/预览` 按钮与旧有写回语义均保留；
  - 上一轮修过的隐藏 label（`##v`）保持不变，右侧不再重复资产名。
- 新增 `UI/PropertyEditors/AssetReferenceInference.cs` + `ScenePropertyBinding.BuildDescriptor` 接入：
  - 已显式标注 `AssetType` 的属性优先（不改变既有 27 个显式资产字段）；
  - 仅处理**可写**且类型为 `string` 的 `[SceneProperty]`：未设置值时按强命名后缀识别（`*Shader`/`*ShaderName`、`*TextureName`/`*TextureUri`、`*FontName`、`*GuiAsset`）；有当前字符串值时按资产目录 `Find` 命中的真实资产种类推导（Texture/Audio/Video/TileMap/Json/Gui/Font/Animation/Sepa/StateMachine/Shader/CanvasShape/NavGrid/AIStateMachine/Skeleton），映射不到的保持普通文本；
  - 只读属性（例如 `SceneManager.ActiveSceneName`）与非 string 属性不参与，避免误改普通文本；`SkeletonRenderer.SkinName`/`InitialAnimation` 这类骨架内部名称不会被强行当成文件资产；
  - `SkeletonRenderer.MaterialShader` 显式补 `AssetType = ScenePropertyAssetType.Shader`（原先只能手输着色器名）。
- 资产 dropdown 的搜索弹窗未能在自动化截图里稳定保持打开（无 CUA 鼠标；临时 `OpenPopup` 取证未生效，已移除）；检索过滤逻辑由 PF-INSP-09 覆盖，弹窗渲染通过编译与既有行截图验证；建议人工点击一次确认候选过滤/选择手感。

### 15.4 验证（本轮）

- 构建：Engine / Editor / ConsoleVerify / Scaffold 均 **0 errors / exit 0**（见 `.temp/property-fields/inspector-enh-*` 与最终构建日志）。
- ConsoleVerify：**2548 PASS / 7 FAIL**；失败集合与基线完全一致（`SD01, SD02, SD05, SD09, SD10, SD11, P4V17h`）；`PF_*` **85 PASS / 0 FAIL**（原 76 + 新增 `PF-INSP-01..09`），`EDITOR_PROPERTY_FIELDS_ALL_PASS`。
- Editor SelfCheck：`--selfcheck --smoke=90` → **86 行 / 65 PASS / 0 FAIL / 0 未处理异常**（分组/向量改动未引入回归）。
- 新增断言覆盖：
  - PF-INSP-01/02：DirectionalLight 只生成一个「阴影参数」面板，4 个阴影属性全在组内且不再出现在扁平行；
  - PF-INSP-03：PointLight 的 `CastsShadow` 进入同组且标签为「投射阴影」；
  - PF-INSP-04/05：无关组件无阴影面板；组内属性不足 MinCount 时退回普通行；
  - PF-INSP-06/07/08：SkeletonRenderer.MaterialShader 显式 Shader；未标注的 `*Shader` 仍能推断为资产下拉；普通文本 SkinName 不被误判；
  - PF-INSP-09：资产搜索过滤匹配 DisplayName/StoredValue/Tooltip，空/不匹配行为正确。
- 证据截图：`shots-asset/inspector-vector.png`（并排向量/尺寸）、`shots-asset/inspector-shadow.png`（阴影参数面板）、`shots-asset/asset-row6.png`（修复资产名重复后的下拉+编辑按钮）；截图取证时的临时展开/强制打开开关均已回退，未入库。
- 未做：真实鼠标打开搜索弹窗并键入；真实输入框/拖拽交互；其它组件上的额外分组注册（当前仅内置阴影组）。
