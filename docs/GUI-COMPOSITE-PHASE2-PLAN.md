# 组合控件第二阶段方案（§8 限制/后续 → 分阶段实施）

> 基线：`docs/GUI-COMPOSITE-PLAN.md` 第二十轮（`.comc` 独立资产 + 独立编辑器，**已实施并验收**）。
> 本文只处理其 **§8 限制/后续**。ConsoleVerify 1180 PASS / selfcheck exit 0 为当前基线。
> 状态：**S1–S6 全部实施并验收（2026-10-25）**；S7（参数/槽位）按 §3 明确不做。

## 进度

| 阶段 | 状态 | 验收证据 |
|---|---|---|
| S1 缩放策略 | **已完成** | ConsoleVerify **1186 PASS / 0 FAIL**（GUICOMPOSITE 14 → 20 项）；selfcheck exit 0，`组合实例缩放 PASS：content={X:0 Y:200}/{X:2400 Y:1600} font=32 expect=32 policy=Fit`；6 目标 Debug/Release 0 错误 |
| S2a 覆盖数据/运行时 | **已完成** | ConsoleVerify **1194 PASS / 0 FAIL**；模板未被改写、覆盖随实例比例缩放、指纹判重建；6 目标 Debug/Release 0 错误；selfcheck exit 0 |
| S2b 覆盖编辑器 | **已完成** | selfcheck 真机断言（文本/删除/换事件/解绑 + 对照组）；ConsoleVerify **1191 / 0**；6 目标 0 错误 |
| S3 引用修复 | **已完成** | CV `COMCREF` 扫描断言 + selfcheck 真机「造坏引用→重链→再扫干净」；6 目标 0 错误 |
| S5 外观自持 | **已完成** | CV 2 条（Inherit/Own A/B + v6 往返）+ selfcheck 真机 A/B；6 目标 0 错误 |
| S4 预览缩放 | **已完成** | selfcheck 视口模式断言（RT=640×420≠设计、比例、坐标往返、复位）+ 旧断言回归；6 目标 0 错误 |
| S6 缩略图 | **已完成** | selfcheck（texture≠0 + 20 次不增长 + 像素 nonBg=15000/16000）；6 目标 0 错误 |


---

## 0. 结论先行

§8 的 7 条限制拆成 **6 个阶段 + 1 个明确不做**：

| 阶段 | 目标 | 对应 §8 条目 | 风险 | 规模 |
|---|---|---|---|---|
| **S1** | 实例缩放策略（Stretch/Fit/None）+ 像素属性/字号随缩放 | 实例只做两轴 Stretch；padding/border 不缩放；未显式 fontSize 不缩放 | 低（纯函数 + 烘焙） | 中 |
| **S2** | **per-instance 覆盖**（删控件/改子属性/换事件） | 无 per-instance 覆盖；事件全实例共享 | 中高（新数据模型 + 编辑器 UI） | 大（拆 a/b） |
| **S3** | 模板引用完整性：失效扫描 + 批量重链 | 改名/删除不重写引用；缺失只警告 | 低 | 中 |
| **S5** | 实例外观自持（`.comc` 的 theme/font 生效，opt-in） | `.comc` 资产级 theme/font 在实例内不生效 | 低（`ThemeOverride` 已有） | 小 |
| **S4** | 独立预览缩放/平移 + 设计尺寸工具 | 预览 1:1 无缩放/平移；根只能拖右/下/右下 | 中（动自检断言） | 中 |
| **S6** | 组合控件缩略图（Toolbox/检查器） | 后续可选：缩略图 | 低 | 小 |
| ~~S7~~ | ~~参数/槽位~~ | 后续可选：参数/槽位 | — | **不做（见 §3）** |

**推荐执行顺序：S1 → S5 → S3 → S2a → S2b → S4 → S6。**
理由：先把「低风险 + 纯函数可断言」的三件小事落掉（S1/S5/S3 各自 1 个阶段闭环，能立刻改善观感且不碰编辑器主体），
再啃唯一的硬骨头 S2（数据模型一旦定错，后面全返工），最后做编辑器人体工学（S4/S6）。
若更看重「立刻能改实例内容」，把 S2 提到 S1 之后即可 —— 两者数据面不冲突（S1 只加 `properties.scalePolicy`，S2 加 `overrides`）。

**schema 版本：S1 起升 v6。** 新增字段是「加法」，但按 §10 铁律「旧构建会静默丢字段」不可接受，
v6 = 可读 v1–v5、保存写 v6、旧版本明确拒绝。S2/S5 的新字段沿用 v6，不逐阶段升版。

---

## 1. 架构决策（先行）

### D1 覆盖模型：**扁平补丁表**，不是「实例自带子树」

三个候选：

| 方案 | 做法 | 问题 |
|---|---|---|
| A. 实例 `children` 即覆盖树 | 复用现有 `children` 字段 | `GuiNodeData` 全是非空 int/bool，**无法区分「未写」与「写成默认值」**；`Normalize()` 还会把空串键清掉 ⇒ 「把文本清空」表达不出来 |
| B. 覆盖 = 完整克隆 | 覆盖时把模板节点整棵复制进实例 | 模板更新后覆盖永久冻结；资产体积翻倍；改模板不反映 |
| **C. 扁平补丁表（选）** | 新增 `overrides[]`：`target` 路径 + **可空字段** | 需新类型 `GuiNodeOverride` |

选 C。理由：
- **可空字段天然表达「只说这一项」**，不需要为每个字段再造 sentinel；
- 扁平 + 路径（`Header/Title`）而不是嵌套树 ⇒ 模板结构变化只影响单条路径，不会整棵补丁树失效；
- 覆盖只存差异，`.comc` 仍是唯一真源，模板更新对未覆盖项自动生效；
- 运行时只是「克隆 → 打补丁 → 烘焙」三步，**不改 `GuiTreeBuilder` 的骨架**。

```json
{
  "type": "Composite", "name": "CardA",
  "x": 300, "y": 300, "width": 400, "height": 200,
  "properties": { "template": "ui/Card", "scalePolicy": "Fit" },
  "overrides": [
    { "target": "Ok", "text": "确定", "events": { "click": "OnCardOk" } },
    { "target": "Header/Title", "properties": { "foreground": "#FF3B30" }, "width": 180 },
    { "target": "Sub", "removed": true }
  ]
}
```

**路径语义**：相对「模板根的子级」起算，`/` 分隔，匹配 `GuiNodeData.Name`（编辑器已强制全树唯一）。
**匹配时机**：在 `BakeCompositeClone` **之前**、名字还没加 `实例名/` 前缀时匹配 —— 这点写进代码注释，最容易踩。
**边界**：路径**不跨嵌套实例**（遇到 `Composite` 实例节点即停止）；要覆盖嵌套内控件，用嵌套实例自己的 `overrides`。
**失效**：`target` 命中不到 ⇒ 写 warning 并保留该条（模板改名后仍可人工修），不阻断构建。

### D2 覆盖只作用在**构建期克隆**上，绝不写回 `.comc`

与现有「每实例深拷贝」铁律一致：覆盖 = 克隆树上的一次性写入，`asset.Root`/会话数据不动。
因此覆盖**不需要**参与 `ApplyTree(layoutOnly)` 的运行时重放（重置尺寸时克隆保留烘焙结果）。

### D3 覆盖数值按**模板设计坐标**表达，随实例缩放

顺序固定为 `clone → ApplyOverrides → Bake(scale) → Build`。
好处：覆盖写「宽 180」在 Fit/Stretch 2× 下自然是 360，和模板内其它控件比例一致；
坏处：想要像素精确就得选 `scalePolicy=None`。这条要写进编辑器 tooltip。

### D4 缩放策略放进 `properties`（而不是新顶层字段）

`properties.scalePolicy` 直接获得三件事：检查器 UI（`EnumDef` 自动渲染下拉）、撤销命令（`GuiValueCommand`）、
资产往返断言，**零新增 UI 代码**。同理 `properties.appearance`（S5）。

### D5 字号随缩放走**挂载时重放**，不在烘焙时写死

烘焙时写死只能猜一个基数（模板字号或 16），会让「宿主 18px 桌面里嵌 16px 模板」错位。
做法：`GuiCompositeInstance.ContentFontScale`（构建期写入），在 `OnAddedToDesktop()` 里
`ContentRoot.FontSize = Font.FontSize * ContentFontScale`。
`Control.Desktop` 的 setter 已保证「父容器先于子控件解析字体」（`Control.cs` 注释明确），
内容根先设字号，未显式设字号的子控件挂载时自然继承到缩放后的值。
**前置实验**（S1 第一步）：写一个 CV 断言验证该时序；若不成立则退化为烘焙基数（模板 `FontSize` > 0 ? 用它 : 16）。

### D6 外观自持 = 给内容根设 `ThemeOverride` + `Font`

`Control.Theme` 解析链是 `ThemeOverride → Parent.Theme → Desktop.Theme → UITheme.Current`，
且 `ThemeOverride` 是公开属性、逐帧解析 ⇒ **per-实例主题本来就成立**，只是构建期没去设。
字体同理（`Font` 在挂载时向父容器继承）。所以 S5 只是「构建期把模板的 theme/font 落到内容根」+ 一个 opt-in 开关。

---

## 2. 阶段详解

### S1 实例缩放策略 + 像素属性/字号随缩放（**已完成**）

**目标**：`properties.scalePolicy` = `Stretch`（默认，现状）/ `Fit`（等比居中，保宽高比）/ `None`（1:1 贴左上）；
像素型专属属性与继承字号随实例比例缩放。

**取值复用 `GuiScaleMode`**：`Stretch`/`Fit`/`None` 与设计分辨率适配同一套词表（不再另造 `Uniform`），
数学直接复用 `GuiDesignTransform` 的语义。

**已落地（引擎）**

- `GuiComposite.cs`
  - `ScalePolicyProperty="scalePolicy"`、`DefaultScalePolicy="Stretch"`、`ScalePolicies`；
  - `GetScalePolicy`：缺键/空 → Stretch；**非法值也回退 Stretch**（不能用 `ParseMode`，它对非法值返 None，
    会把坏数据静默变成"1:1 不缩放"）；
  - `SetScalePolicy`：空/Stretch → 删键（默认值不落盘）；
  - `ComputeInstanceTransform(instance, tw, th)` **纯函数** → `GuiDesignTransform`（Stretch 两轴 / Fit min+居中 / None 恒等）。
- `GuiTreeAsset.cs`
  - `CurrentVersion = 6`（v1–v5 可读，保存写 v6）；
  - `BakeCompositeClone` 改走策略变换：根 `X/Y = 四舍五入(Offset)`；Stretch 仍恒等于实例矩形（保持第二十轮数值），
    Fit/None 用 `模板 × 比例`；子孙沿用 `sx/sy` 与 `min(sx,sy)` 字号比例；
  - 新增 `ScaleSchemaProperties`：按 `ScalesWithDesign` 乘 `uniform` 比例（Int 取整、Float 保留 3 位）。
- `GuiPropertySchema.cs`
  - `GuiPropertyDef.ScalesWithDesign` / `OmitWhenDefault`（默认值不写盘）；
  - 标注：Button `borderThickness`、PictureBox `padding`/`borderThickness`、
    HorizontalProgressBar `spacing`/`borderThickness`、RichTextBox `padding`/`baseFontSize`；
  - `Composite` 表新增 `scalePolicy` 枚举（选回 `Stretch` 自动删键）。
- `GuiCompositeInstance.cs`
  - `ScalePolicy`（诊断）、`ContentFontScale`（构建期写入）；
  - `OnAddedToDesktop()`：内容根 `FontSize = 本控件字号 × ContentFontScale`（**挂载时重放**，不猜基数）。

**已落地（编辑器）**

- `GuiLivePreview.NeedsCompositeRebuild` 快照加 `ScalePolicy`（改策略必须重建，否则活预览不刷新）。
- `GuiEditorPanel.DrawCompositeProperties` 显示策略与有效比例（`1x（不缩放，超出部分裁剪）` / `Nx（等比，居中留白）` / `axb（两轴拉伸）`）。

**验证（实测）**

- ConsoleVerify **1186 PASS / 0 FAIL**（GUICOMPOSITE 新增 6 条）：
  策略数学（400×300 对 200×100 ⇒ Stretch(2,3) / Fit(2,2,offsetY=50) / None 恒等）、
  Stretch 不落盘 + 非法值回退、Fit 烘焙（内容根 `(0,50)/400×200`，子控件等比）、
  像素属性 2→4 / 6→12 且模板不被改写、模板显式字号 20×2=40 已烘焙且 `ContentFontScale=1`、
  v6 往返 + v5 旧档默认 Stretch。
- 编辑器自检 exit 0，新增**真实桌面**断言（纯逻辑验不了挂载时序）：
  `组合实例缩放 PASS：content={X:0 Y:200}/{X:2400 Y:1600} font=32 expect=32 policy=Fit warn=0`。
- 6 目标 Debug/Release 全部 0 错误。
- 未跑 Player 端到端：本阶段改动全在 `GuiTreeBuilder` 构建路径（Player 用的同一条），
  CV 已覆盖；运行期只剩挂载/绘制，已由编辑器真桌面断言覆盖。S2 若引入运行时新分支再补 Player。


---

### S2 per-instance 覆盖（拆 a/b）

#### S2a 数据模型 + 运行时（不动 UI）—— **已完成**

**新增 `src/Engine/StoneEngine.GUI/GuiNodeOverride.cs`**

```csharp
public sealed class GuiNodeOverride
{
    public string Target { get; set; } = "";      // 模板内相对路径；"." = 模板根
    public bool? Removed { get; set; }            // [WhenWritingDefault]
    public int? X { get; set; } public int? Y { get; set; }
    public int? Width { get; set; } public int? Height { get; set; }
    public bool? Visible { get; set; } public bool? Enabled { get; set; } public bool? InputTransparent { get; set; }
    public float? FontSize { get; set; }
    public string? Text { get; set; } public string? ToolTip { get; set; }
    public string? BackgroundColor { get; set; } public string? Anchor { get; set; } public string? Font { get; set; }
    public Dictionary<string, string>? Properties { get; set; }  // 类型专属；空串值 = 删键（回退模板默认）
    public Dictionary<string, string>? Events { get; set; }      // 空串值 = 解绑
    public bool IsEmpty { get; }                 // [JsonIgnore] 全 null/空表
}
```

**已落地**

- `GuiNodeData.Overrides`：`List<GuiNodeOverride>?`（null 不落盘）；`Clone()` 深拷贝补丁（含字典）。
- `GuiComposite.ApplyOverrides(root, overrides, instanceName, templateName, warnings)`：
  一次建「路径 → 节点 + 父」索引（**先序第一处**命中；同名只认第一处），逐条应用；
  `Target="."` = 模板根（可改外观，删除会被警告拒绝）；不存在的目标只 warning 不抛。
- `GuiComposite.NormalizeOverridePath`：去空白、`\`→`/`、折叠 `//`、去首尾 `/`（`"."` 原样保留）。
- `GuiTreeBuilder.BuildCompositeContent`：`Clone → ApplyOverrides → BakeCompositeClone → 递归构建`。
  ★ 顺序是硬约束：覆盖必须在烘焙前，此时名字还没加 `实例名/` 前缀，补丁按模板设计坐标随实例比例缩放。
- `Normalize`：目标归一、`Removed=false` 归为 null（`bool?` 的 default 是 null，`WhenWritingDefault` 抑制不了 false）、
  丢弃空壳补丁；**同一 target 允许多条，按顺序叠加**（后写覆盖同字段，未写字段保留）。
- `GuiComposite.OverridesSignature(node)`：内容指纹（target + 全部字段 + 字典内容），
  `GuiLivePreview.NeedsCompositeRebuild` 用它而不是条数 —— 否则「改文本但条数不变」不重建。
- 版本：仍 **v6**（S1 已升），只加字段不升版；v5 旧档无 `overrides` 正常读取。

**验证（实测，CV 1189 → 1190）**

- `覆盖(S2a)`：文本 `Hi` / 宽 60→**120**（×2 实例比例）/ 子控件 `Visible=false` /
  属性补丁 `foreground=#FF0000` + `borderThickness` 删键 / 事件 `click` 由 `OnTemplate` 覆盖为 `OnInstance` /
  `"."` 改根背景 `#123456` / 缺失目标与删根只警告（warn=2）/ **模板节点仍是 `Hello` 与 `borderThickness=2`**（未被改写）。
- `同一 target 多条叠加`：`First/70` + `Second` ⇒ 文本 `Second` 且宽仍 70。
- `v6 往返`：`overrides` 落盘、空目标/空壳丢弃（4 条 → 2 条）、路径归一、`Clone` 深拷贝不串改。
- `覆盖指纹`：同条数改文本 ⇒ 指纹变化；无覆盖 ⇒ 0。

#### S2b 覆盖编辑器（树/检查器/撤销）—— **已完成**

**新增 `src/Editor/StoneEngine.Editor/UI/GuiEditorPanel.Overrides.cs`**（`GuiEditorPanel` 改 `partial`）

- **目标选择**：检查器「实例覆盖 → 选择覆盖目标…」打开**独立窗口**（不用 `BeginPopupModal`）：
  列出模板控件树（按 `Name` 路径，带搜索、`[已覆盖]` 标记）+「（根面板）.」。
- **字段编辑**：每行「勾选 = 是否覆盖」；勾上先取模板值（可再改），取消则删字段；
  未覆盖时灰字显示「跟随模板：…」。覆盖项：删除该控件 / 文本 / 可见 / 启用 / X / Y / 宽 / 高 /
  背景色 / 字号 + `GuiPropertySchema` 的类型专属属性 + 事件三态。
- **事件三态**：跟随模板（补丁里没有该键）/ 解绑（值为空串）/ 换方法（值为方法名）。
  ★ 覆盖打在**模板克隆**上，删键即「模板绑定消失」——S2a 文档里「空串 = 解绑」由此成立，
  **不需要额外的 unbind 字段**（本轮先加了 `UnbindEvents`，被 CV 断言当场证伪后撤掉）。
- **撤销**：整表快照命令 `GuiOverrideCommand`（`Change = Structure` 强制重建）；
  字段级编辑 = 激活帧快照 + 失焦帧入栈（文本/拖拽不会一帧一条记录）。
  会话入口 `GuiEditSession.EditOverrides`（副本 → 改 → 写回 → 入栈）与
  `CommitOverrides`（补实时写入的那一条）。
- **树**：实例节点下显示覆盖伪子节点（`[覆盖] Ok`，删除项橙色、tooltip 摘要）+「+ 添加覆盖…」；
  实例标签加 `[覆盖 N]`。★ 有覆盖时不能再标 `Leaf`，否则展开不了。
- **模板读取**：按 `.comc` 文件 mtime 缓存（`GetTemplateAsset`），模板保存后下次展开即新结构。
- **视口**：本轮不做点选（克隆矩形反查路径成本高），角标改由树标签承担。

**验证（实测）**

- 编辑器自检 `--selfcheck --smoke=90` exit 0，新增真机断言：
  `组合实例覆盖 PASS：文本覆盖/撤销回退 · 删除控件/恢复 · 换事件 OnInstanceCheck · 解绑后不回派 OnTemplateCheck · 覆盖表清空`
  （含**对照组**：不覆盖时 `OnTemplateCheck` 必须照常派发，证明测试链路本身活着，
  否则「解绑后不派发」是空断言）。
- ConsoleVerify **1191 PASS / 0 FAIL**（GUICOMPOSITE 段 26 条，新增 5 条：覆盖主链路 / 同 target 叠加 /
  覆盖指纹 / v6 往返 / 事件跟随与解绑）。
- 6 目标 Debug/Release 0 错误。

### S3 模板引用完整性（失效扫描 + 批量重链）—— **已完成**

**问题**：`.comc` 改名/删除后，`properties.template` 与 `overrides[].target` 只会静默失效
（构建期 warning + 空容器 / 死补丁），用户看不到、也改不回来。

**已落地**

- `src/Editor/StoneEngine.Editor/Gui/CompositeReferenceScanner.cs`（**纯函数**，CV 直接断言）：
  `Scan(asset, assetName, assetUri, resolveTemplate)` 走整棵树，产出
  `CompositeReferenceIssue(Kind, AssetName, AssetUri, NodePath, InstanceName, Template, OverrideTarget, Detail)`：
  - `MissingTemplate`：模板解析不到，或实例压根没设 `properties.template`（`Template` 为空串）；
  - `StaleOverrideTarget`：`overrides[].target` 在模板里找不到（模板内控件改名后的死补丁）；
  - `Group(issues)`：按「类型 + 模板」聚合，一条替换动作修一组。
- **路径语义单一来源**：`GuiComposite.FindTemplateNode(root, path)`（`"."`=根、逐段按名匹配、先序第一处），
  构建 `ApplyOverrides`、编辑器目标选择器、失效扫描**共用**这一份（此前编辑器自己写了一份）。
- `EditorApp`：
  - `ScanCompositeReferences()`：扫 `Catalog.GuiFiles` + `Catalog.CompositeControls`；
    **打开中的会话优先**（未保存的改动也参与判断），模板按 canonical 名缓存一次；
  - `RefreshCompositeReferenceIssues()` + `CompositeReferenceIssueCount`：菜单角标/保存提示读缓存，
    在 `RefreshCatalog()` / 修复后刷新（避免每帧扫描）；
  - `ApplyCompositeReferenceRepair(missing, replacement, out message)`：遍历全部资产，
    命中的实例逐个 `SetCompositeTemplate` + `Save()`（每资产一条撤销，与手工编辑同源）；
    空串 `missing` = 处理「未设置模板」的实例；
  - `SaveProject()` 保存后若有问题：`DebugLog.Warn` 提示一次（同数量不重复刷）。
- `src/Editor/StoneEngine.Editor/UI/CompositeReferenceDialog.cs`（普通窗口，**不用 `BeginPopupModal`**）：
  缺失模板组 → 控件下拉 + 「全部改为该目标」；失效覆盖组 → 只列位置 + 「打开该资产」
  （★ 不自动改写：目标路径没有可靠映射，硬猜会改错）。
- 入口：`项目 → 修复组合控件引用（N）…`（N = 缓存的问题数）。

**范围界定**：**不做**「文件重命名时自动改写」—— `ContentPanel` 没有 rename，外部改名无法拦截；
「改名后一键重链」语义等价且不引入文件监视。（若将来 Content 面板加重命名，复用同一扫描器即可。）

**验证（实测）**

- ConsoleVerify **1194 PASS / 0 FAIL**，新增 `COMCREF`：
  `issues=3 stale=Gone@Root/Stale missing=ui/Gone unset=Unset nested=1 noResolver=4 groups=3`
  （模板缺失/未设置/覆盖失效/嵌套互引；正常引用不计入；解析器为 null 时全部计入）。
- 编辑器自检 exit 0：`组合控件引用修复 PASS：扫描命中缺失模板 → 重链 1 处 → 再扫干净`；
  对话框用**假数据**在后续真帧里把两组行各画一遍（ImGui ID 栈/Begin-End 只有真画才暴露）。
- 6 目标 Debug/Release 0 错误。

### S5 实例外观自持（theme/font opt-in）—— **已完成**

**已落地**

- **`properties.appearance`**（`GuiComposite.AppearanceProperty`）：`Inherit`（默认，缺键即此项）/
  `Own`（自持 `.comc` 资产级 `theme`/`font`）。`SetAppearance(Inherit)` 删键，非法值读侧回退 Inherit。
- **构建**（`GuiTreeBuilder.BuildCompositeContent` → `ApplyInstanceAppearance`，在克隆构建完成、
  `AddControl` 之后调用）：
  - 主题 → `content.ThemeOverride = GuiThemes.Resolve(asset.Theme)`（逐帧解析，per-子树换肤，无需重建）；
  - 字体 → `content.Font = GuiFonts.ResolveFor(content, asset.Font, asset.FontSize>0?:16)`（每控件克隆实例，
    挂载时向子控件继承；子控件自己设了字体则以子控件为准）；
  - 解析不到只写 warning（按宿主主题/继承字体渲染），不阻断构建。
- **默认 `Inherit` 直接返回**：实例完全跟随宿主，第二十轮行为一字不变。
- **编辑器**：`.comc` 编辑器的资产区**不再隐藏**主题/字体，并注明「仅当实例选择『外观自持』时生效」。
  （独立预览本来就按本资产外观渲染，此前隐藏属于过度限制。）
- **与 S1 的配合**：`ContentFontScale` 仍在挂载时重放字号 ⇒ Own 字体是**设计字号**，
  实例比例在挂载期乘一次，不会双重缩放。
- **活预览重建判据**：`GuiLivePreview.NeedsCompositeRebuild` 快照加入 `appearance`
  —— 外观只在**构建期**落 `ThemeOverride/Font`，检查器里切 Inherit/Own 走的是 `NotifyProperties`，
  快照不纳入就「改了没反应」（自审时发现，已修）。

**验证（实测）**

- ConsoleVerify **1194 PASS / 0 FAIL**，新增 2 条：
  - `light=UIThemeData inherit=（空） own=Light bad=（空） warn=2`：同一 `.comc`（主题 Light + 不可解析字体）
    下，Inherit 实例 `ThemeOverride == null`、Own 实例拿到 Light、主题不存在时只告警；
  - `json=True own=Own default=Inherit`：`appearance` 只写 `Own`，`Inherit` 不写键且读回仍为 Inherit。
- 编辑器自检 exit 0：`组合实例覆盖 PASS … · 外观自持（Inherit 不吃资产主题 / Own 落主题）`。
  断言走**检查器真实路径**（`NotifyProperties` 而非 `Notify(Structure)`）三步：
  Inherit 两个实例都无 `ThemeOverride` → 切 Own 后拿到主题 → 切回 Inherit 后再次清空
  （只测 Structure 会把上面的「改了没反应」漏掉）。
- 6 目标 Debug/Release 0 错误。

### S4 独立预览缩放/平移 + 设计尺寸工具 —— **已完成**

**双模式（向后兼容的关键）**

- `zoom == 100% && pan == 0` ⇒ **旧路径一字不改**：RT = 设计尺寸（>2048 才缩）、Child 滚动条、
  根贴左上。`SelfCheckRootAtTopLeft` / `SelfCheckCanvasNeededScroll` / `SelfCheckCanvasScrollable`
  三条既有断言原样保留。
- 其它 ⇒ **视口模式**：RT = 可视区尺寸（`NoScrollbar | NoScrollWithMouse`），
  缩放/平移全部折进 `GuiDesignTransform`（`scale = canvasScale × zoom`，`offset = -pan × scale`），
  命中/叠加层/落点仍走同一个 `_transform`（零改动）。
- 工具栏：`-` / `+` / `100%` / `适应`，旁边显示 `缩放 N%`（旧路径显示 `画布 x`）。
- 交互：`Ctrl+滚轮` 以光标为中心缩放（`focus` 反解 pan，保持光标下的设计点不动）；
  中键拖动平移（按 `1/scale` 折算成设计像素，`ClampViewPan` 保证至少留 32px 可见）。
- 缩放回 100% 且 pan 归零会自动回旧路径；`100%` 按钮 = 强制复位两者。

**设计尺寸工具**（补「根只能拖右/下/右下」）

- 资产区（组合模式）新增：预设 `320×200` / `640×480` / `1280×720` + 「按内容适配（+8px 留边）」。
- 适配 = 取子树（不含根、不含非视觉层）最大 `Right/Bottom` + 8px → 一条
  `GuiCompositeDesignSizeCommand`（可撤销）。

**验证（实测）**

- 编辑器自检 exit 0，新增：
  `组合控件预览缩放 PASS：zoom=2 scale=2 canvas=1 rt=640x420 mode=True origin=(0,0) back=(37,23) restored=True rtAfter=1200x800`
  —— ① 变换比例 = canvasScale×zoom；② **RT = 可视区 640×420（≠ 设计 1200×800）**，
  证明真的进了视口模式（此前拿「可视区=设计尺寸」测，等于没测）；③ 设计坐标往返误差 < 1.5px；
  ④ 根仍在 (0,0)；⑤ 复位后回到旧路径（`rtAfter=1200x800`、`mode=False`）。
- 旧断言回归：根贴左上 / 画布可滚动 全部仍在。
- 6 目标 Debug/Release 0 错误；ConsoleVerify **1194 / 0**（本阶段纯 UI，无新增 CV 断言）。

**已知代价**：视口模式下每次缩放/平移都会 `Rebuild()` 一次预览（克隆树重建）。
预览规模小（几十个控件）时可接受；若将来出现超大 `.comc`，可改成
「hold 住克隆、只重算 transform + `Apply()`」——但那要先让 `Apply` 也遍历克隆节点。

### S6 组合控件缩略图 —— **已完成**

**已落地**（`Gui/CompositeThumbnailCache.cs`，由 `EditorApp` 持有）

- **惰性渲染**：`GetCompositeThumbnail(name)` 首次调用时把 `.comc` 构建进
  **320×200** 离屏 RT（等比装入 + 居中、不放大），`GetData` 可回读取证。
  ★ 按「悬停放大到 1:1」的尺寸出图：列表只显示 64×40，悬停时按原尺寸贴出来，不做二次放大（会糊）。
- **LRU 16**：超出按最久未用淘汰，淘汰即刻 `UnregisterTexture` + `RenderTarget2D.Dispose`
  （ImGui 纹理不注销会泄漏 GPU 资源）。
- **失效**：按 `.comc` 的 mtime 判断；`.comc` 保存（`OnGuiSessionSaved`）时整体丢弃，
  下次显示自动重渲。模板删除/找不到 → 返回 0 并清掉缓存项。
- **共享 Desktop**：`Desktop` 构造时会订阅窗口 `TextInput`、`Dispose` 不解绑（既有行为），
  所以缩略图**共用一个 Desktop**（每次清空控件重建），避免随保存次数累积事件处理器。
- **显示（只做悬停，不放内联小图）**：Toolbox `.comc` 列表行悬停 → 320×200 大图 + 名称；
  实例检查器的「设计尺寸/缩放」信息行悬停 → 同样弹 1:1 大图。
  ★ 列表里那种 48~64 像素的小图**人眼读不出内容**，一律不做；缩略图也只在悬停时才惰性渲染。
- **释放**：`EditorApp.Dispose` 里先于设备释放缩略图缓存。

**验证（实测）**

- 编辑器自检 exit 0：
  `组合控件缩略图 PASS：texture=9 缓存=1（20 次取图不增长，像素 nonBg=60000/64000）`
  —— ① 纹理 id 非 0；② 20 次取图缓存条数不变（泄漏护栏）；③ **回读 64000 像素，60000 个不是底色**（300×200 内容正好铺满），
  证明真的画出了内容而不只是拿到一张空白 RT。
- 6 目标 Debug/Release 0 错误；ConsoleVerify **1194 / 0**（纯编辑器 UI，无新增 CV 断言）。

## 3. 明确不做 / 已改判

| 项 | 决定 | 理由 |
|---|---|---|
| **参数/槽位（S7）** | **不做** | 与 override 语义重叠（文本/图片/事件都能覆盖）；参数体系要新增 `.comc` 声明块 + 校验 + 编辑器 + 运行时注入四处，收益低于成本。等 override 稳定跑一轮再评估。 |
| **模板改名自动改写引用** | 改为「扫描 + 一键重链」 | `ContentPanel` 无 rename，外部改名无法拦截（见 S3）。 |
| **per-实例主题**（§8 说「不生效」） | **升级为支持**（S5，opt-in） | `Control.ThemeOverride` 本就存在，原判断过于保守。 |
| **实例内控件点选覆盖**（S2b 视口） | 本轮不做 | 需克隆矩形→路径反查；检查器列表 + 模板树选择已够用，先验证真实使用频率。 |
| **实例旋转/非轴对齐** | 不做 | GUI 控件轴对齐是引擎前提（同 §7.1）。 |

---

## 4. 验收基线（每阶段末都要跑）

```powershell
$env:STONE_ENGINE_ROOT = 'D:\StoneEngine'
# 6 目标
dotnet build 'src\Engine\StoneEngine.sln' -c Debug   --no-restore -m:1 -nodeReuse:false
dotnet build 'src\Engine\StoneEngine.sln' -c Release --no-restore -m:1 -nodeReuse:false
dotnet build 'src\Editor\StoneEngine.Editor\StoneEngine.Editor.csproj' -c Debug   --no-restore -m:1 -nodeReuse:false
dotnet build 'src\Editor\StoneEngine.Editor\StoneEngine.Editor.csproj' -c Release --no-restore -m:1 -nodeReuse:false
# Scaffold / TilemapEditor / EmptyProject / EngineFunctionTestProject：各自 csproj 单独 restore + build
# ConsoleVerify（新逻辑必须带断言、段末 *_ALL_PASS）
& 'tools\StoneEngine.ConsoleVerify\bin\Debug\net8.0-windows\StoneEngine.ConsoleVerify.exe'
# 编辑器自检（每阶段只跑一次，判据 = exit 0 + [SelfCheck]…PASS + 无 Exception）
& 'src\Editor\StoneEngine.Editor\bin\Debug\net8.0-windows\StoneEngine.Editor.exe' --selfcheck --smoke=90
```

- 涉及运行时行为的阶段（S5 等）额外跑「临时工程 `--build` + Player `--validate` / `--smoke=450 --input-script`」，
  避免只在编辑器活预览里成立。
  **S1/S2a/S2b 未跑 Player**：改动全在 `GuiTreeBuilder` 构建路径（Player 用的同一条），CV 已覆盖；
  事件覆盖的**真实派发**已由编辑器自检（真 Desktop + 事件宿主 + 对照组）覆盖。
- 交付即写文档：`docs/GUI-COMPOSITE-PLAN.md` §8 逐条改为「已完成/改判」，`docs/GUI-HANDOFF.md` §2.31+ 追加段落，
  并同步 `.workbuddy/memory/` 当日日志。

---

## 5. 执行约定

1. **一次一阶段**，阶段末必须构建 + CV/selfcheck 全绿再进下一阶段；不并行改两处数据模型。
2. **向后兼容**：新字段全部 opt-in（默认 = 现状）；v5 资产读入后行为不变。
3. **schema 一次升到 v6**，后续阶段只加字段不升版；升版必须同时补「旧档默认值 + 往返断言」。
4. 每阶段收尾输出四段式报告：改动项 / 验证输出（含实测数字）/ 设计决策 / 未确定项。

---

## 6. 风险清单

| 风险 | 触发点 | 缓解 |
|---|---|---|
| 覆盖路径因模板重命名失效 | S2 | 构建 warning + 对话框列出失效覆盖（复用 S3 扫描器，S3 在 S2b 之前落地即可） |
| 字号重放时序不成立 | S1 | 先写 CV 挂载断言（D5 前置实验），不成立则退化方案已定 |
| 活预览不重建（改策略/覆盖无反应） | S1/S2 | `NeedsCompositeRebuild` 快照必须含策略与覆盖签名 —— 纳入 CV/selfcheck 断言 |
| 缩放模式回归到「根不贴左上」 | S4 | 100% 走旧路径，旧自检断言保留为回归门 |
| 缩略图泄漏 GPU 资源 | S6 | LRU + Dispose 护栏 + selfcheck 连续打开计数 |
| 覆盖让「模板改了实例不改」难排查 | S2 | 树/检查器显式标「N 处覆盖」，并在实例属性区给「清除全部覆盖」 |
