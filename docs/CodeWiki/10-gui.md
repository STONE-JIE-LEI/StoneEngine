# 10. GUI 框架

模块：`StoneEngine.GUI`（即时/保留混合风格 2D GUI）。模块 README 见
[src/Engine/StoneEngine.GUI/README.md](../../src/Engine/StoneEngine.GUI/README.md)。

## 子系统地图

| 文件 | 职责 |
|---|---|
| `Control.cs` | 控件基类：布局/锚定、焦点、生命周期钩子、主题解析链、输入事件 |
| `Desktop.cs` | 桌面：控件树根、集中式鼠标派发、焦点/模态管理、每帧绘制入口 |
| `UIDrawContext.cs` | 安全绘制门面（批次 + 裁剪栈 + 基元）|
| `UITheme.cs` / `UIThemeData.cs` / `ThemeColor.cs` | 主题门面 / 可序列化主题数据 / XML 颜色包装 |
| `IControl.cs` 等 | 控件契约接口 |
| `GuiBindings.cs` / `TwoWayDataBindingEngine.cs` 系列 | 资产级单向数据绑定 / 双向数据源绑定 |
| `UIRenderer.cs` / `UIDesktop.cs` / `UIInputLayer.cs` | 引擎侧桥接（RenderLayer.UI 渲染器、节点组件、输入层）|
| `GuiTreeAsset.cs` / `GuiPropertySchema.cs` / `GuiControlEvents.cs` | `.gui` 资产模型/序列化、类型属性 schema、控件事件 |
| `GuiComposite.cs` / `GuiCompositeInstance.cs` | 数据驱动组合模板解析器 / 组合实例容器 |

## 事件体系（可取消、带数据）

- 输入类事件全部 `EventHandler<T>`：`MouseHover/Leave/Down/Up/Move`、
  `KeyDown/Up`、`KeyPress`、`Click`。
- **`e.Handled = true`** 后不向父容器冒泡（输入控件靠此消费方向键/字符）。
- 冒泡顺序：子控件 → 逐级父容器 → 桌面。

## 输入派发（命中驱动，Desktop 集中）

- **按下**：命中最深控件收 `OnMouseDown` 并被捕获；按焦点规则转移焦点。
- **松开**：捕获控件收 `OnMouseUp`（滑出不丢——捕获语义）；松开仍在该控件上才 `Click`。
- **拖拽**：按住期间 `MouseMove` 持续派发给捕获控件。
- 鼠标事件**不依赖焦点**；派生控件重写 `OnMouseDown/OnMouseUp/OnClicked/OnMouseMove`
  即可接入。

## 绘制管线（UIDrawContext）

- `Desktop.Draw` 每帧创建 `UIDrawContext`（共享 SpriteBatch + 设计→屏幕变换 + 全屏初始裁剪），
  沿控件树传递；`Control.Draw(GameTime, UIDrawContext)` 是抽象签名。
- 两种控件写法：普通控件由桌面开批次调基元；self-managed 控件（容器/窗口/裁剪）
  自己 `ctx.BeginBatch()/EndBatch()`。
- 关键 API：`ctx.PushClip(Bounds)`（裁剪栈自动与祖先取交集）、
  `FillRectangle/DrawRectangle/DrawLine/DrawString/Draw`、`ctx.Transform`。
- 公约：内容批次 `clipped:true`；控件外边框 `clipped:false`；ComboBox 下拉刻意不裁剪。

## 主题（运行时换肤不重建）

- **颜色绘制时解析，不在构造时快照**。解析链：
  `Control.Theme = ThemeOverride → Parent.Theme → Desktop.Theme → UITheme.Current`。
- 三层入口：全局 `UITheme.Apply(theme)`（XML Load/Save + Light/Dark/MidnightBlue/
  WarmDark 预设）；桌面 `Desktop.Theme`；控件子树 `ThemeOverride`。
- 属性槽位：颜色/BorderThickness 属性为 `Color?`/`int?` 槽位——未赋值=跟随主题回退；
  显式赋值=本地覆盖。

## 内置控件清单

Button、Label、CheckBox、PictureBox（5 种 SizeMode + BackgroundImage）、Panel（自动滚动）、
GroupBox、GameForm（标题栏/关闭/模态）、TabControl+TabPage、ComboBox+ComboBoxItem、
ListBox、TextBox（多行）、TextArea（对齐/折行）、InputBox（单行）、RichTextBox
（BBCode：粗斜体/颜色/字号/下划线/未闭合标签反色提示）、ScrollBar、TrackBar、
HorizontalProgressBar、**NumericUpDown（数值微调输入框：可编辑 + 按钮步进 + 方向键微调，
仅数字输入、Min/Max 钳制、回车提交/ESC 还原/失焦提交）**、ToolTip（静态/动态冒泡）、
**CompositeControl（组合控件基座：构造期 BuildLayout 一步构建、Enabled/Visible 级联单元语义、FitToContent）**。

## 组合控件（CompositeControl）

**用途**：把多个现有控件（Button/Label/CheckBox 等）声明式组合成一个可复用的新控件（WinForms
`UserControl` 等价物），消除 UI 场景里逐控件过程式摆放的重复代码。基于 `Panel` 继承容器控件的
全部能力（子控件裁剪、自动滚动、锚定、递归 Update/Draw、命中递归），新增组合语义。

**三步用法**：

1. 继承 `CompositeControl`；
2. `override BuildLayout()`——一次性创建子控件并摆放（`AddControl` 或
   `AddControl(control, LayoutsFlags.NextLine/NextOne, interval)` 自动排布），订阅子控件事件转发到
   本控件的逻辑事件；若布局固定，构造后调用 `FitToContent()` 让尺寸贴合内容；
3. 对外只暴露逻辑 API（属性/事件），外部代码不触碰内部子控件。

```csharp
public class MyCard : CompositeControl          // ← 组合控件
{
    private Label _title;
    public string Title { get => _title?.Text; set { if (_title != null) _title.Text = value; } }

    protected override void BuildLayout()       // 一次性建齐子控件并接线
    {
        // 推荐固定几何 + Anchor 摆放：子控件尺寸后续变化（文本变宽等）布局仍正确
        // （引擎内置 NumericUpDown 即采用该方案：输入框拉伸、按钮贴边）。
        _title = new Label(Font) { Location = new Point(12, 10), Anchor = AnchorStyles.TopLeft };
        AddControl(_title);
        // ...其余子控件与事件接线...
        FitToContent();                         // 尺寸贴合内容
    }
}
```

**单元语义（整体开关）**：`Enabled` / `Visible` 变更级联到全部子控件，并释放内部焦点——
`composite.Enabled = false` 后整棵树不可交互（命中测试不再下钻），与 WinForms 禁用父容器一致。
子控件若自身是 `CompositeControl` 会继续递归级联。

**注意事项**：

- 子控件在 `BuildLayout()` 中创建；不要在子类构造函数体内构建（构造函数体在 `BuildLayout()` 之后
  执行，会覆盖）；子类字段初始化器先于 `BuildLayout()` 执行，可安全访问。
- `AddControl(child, LayoutsFlags.NextOne/NextLine, ..)` 自动排布是**一次性**的（按添加时刻的
  兄弟尺寸计算位置），之后兄弟控件尺寸变化不会联动——子控件会变尺寸的组合（如文本随值变化）
  请用固定几何 + `Anchor`（参照 `NumericUpDown`）。
- 级联直接改写子控件状态（引擎 `GameForm` 模态禁用先例同款语义）：外部显式置过的子控件
  `Enabled/Visible` 会被整体切换覆写后恢复为 true。
- 子控件字体沿用引擎回退链：构造时传 `Font`（组合控件自身字体）即可，或留空由挂载时
  父链回退解析。
- 组合控件布局固定时记得 `FitToContent()`（或显式设 `Size`），否则默认为 Panel 的 480×270。
- 需要更复杂的垂直/水平弹性排布时，可组合 `Anchor` 让内部子控件随组合控件等比缩放。

参考实现：引擎内置 `NumericUpDown`（可编辑数值 + 步进按钮 + 锚定布局 + 数值过滤）。历史提交中的
`CompositeControlDemoScene` 曾演示多实例复用与启用/隐藏级联；当前检出不含该模板场景。

## 数据驱动组合控件（`.gui` 模板 + `Composite` 实例）

与上面的代码式 `CompositeControl` 不同：内容来自 **`.gui` 模板资产**，由编辑器/Player 在构建期展开。

- 模板：普通 `.gui` + 可选 `"composite": true`（`GuiTreeAsset.IsComposite`）；设计尺寸 = 实例默认尺寸。
- 实例：`GuiNodeData.Type = "Composite"` + `Properties["template"] = "ui/Card"`。
- 构建：`GuiTreeBuilder` 解析模板（`GuiTemplateResolver`）→ **每实例 `Root.Clone()`** →
  按实例/模板比例烘焙子控件坐标/尺寸/显式字号 → 名字加 `实例名/` 前缀 → 递归走原 `BuildNode`；
  环检测 canonical 名栈 + `MaxDepth=16`；缺失/环/超深只警告 + 空容器。
- 运行时控件 `GuiCompositeInstance : CompositeControl`：内容根透明/输入穿透，实例默认透明/穿透；
  子控件 authored Enabled/Visible 在实例级联后恢复。
- resize：含 Composite 时 `UIDesktop.RefitToTargetSize` 用 `ApplyTree(layoutOnly:true)`，只重放布局，
  不覆盖实例级可见/启用；编辑器活预览只遍历会话树，克隆节点不重放属性。
- 事件：克隆节点进入 map，`GuiControlEvents.AttachAll` 正常绑定；owner 仍是 GUIDesktop，
  模板内事件所有实例共享（MVP 不做实例级覆盖）。

当前 `.gui` 格式版本为 `GuiTreeAsset.CurrentVersion = 6`：v5 加入模板组合字段，当前版本保留旧资产读取/迁移并容纳数据绑定扩展；保存时写当前版本。独立的 `twoWayBindings` 列表不替代旧的 `GuiBinding` 绑定表。

## 数据绑定

GUI 有两条**相互独立**的绑定链路，资产模型与运行时不要混用：

### 1. 资产级 `GuiBinding`（旧绑定，仍支持）

- 存在 `GuiNodeData` 的绑定表中，由 `GuiBindings` 轮询源并写入目标属性；路径可指向组件 `[SceneProperty]`，也可使用 `@global:<脚本类型全名>/<字段名>`、`@script:/<节点路径>/<脚本类型全名>/<字段名>` 指向脚本 `[ScriptField]`。
- 节点脚本优先读取运行中的行为实例；编辑态无实例时回退读 `ScriptComponent.ScriptFieldValues`。
- 目标如 `TrackBar` 的 `value` 在检查器中显示为“当前值”；整型目标收到浮点源时按 `AwayFromZero` 取整，bool 映射为 0/1。

### 2. 独立双向数据源绑定（`TwoWayDataBinding`）

位于 `GuiNodeData.TwoWayBindings`（JSON 键 `twoWayBindings`），由 `TwoWayDataBindingEngine` 驱动，独立于旧 `GuiBinding`：

| 类型 | 位置 | 作用 |
|---|---|---|
| `TwoWayDataBinding` | `StoneEngine.GUI` | `Target`、`SourceKind`、`SourceKey`、`Member`、`NodePath`、`Mode`、`Trigger`、`Scale`、`Offset`、`Format` |
| `TwoWayBindingMode` | 同上 | `OneWay`（源→控件，默认）、`TwoWay`、`OneWayToSource` |
| `TwoWaySourceKind` | 同上 | `GlobalScriptField`、`NodeScriptField`、`ComponentProperty`、`NamedObject` |
| `TwoWayUpdateTrigger` | 同上 | `Default`（文本失焦/回车，数值/勾选/选择立即）、`PropertyChanged`、`LostFocus` |
| `TwoWayTargets` | 同上 | 可绑定目标目录及控件读写适配；常用目标有 `text`、`value`、`checked`、`selectedIndex` |
| `TwoWayDataSources` | 同上 | 解析脚本 `[ScriptField]`、组件 `[SceneProperty]` 或 `Register(name, instance)` 注册的命名对象；支持嵌套成员路径、强类型转换与写回 |
| `TwoWayValueConverter` | 同上 | 数值/文本/枚举转换，`Scale`/`Offset` 线性映射，集合转换辅助 |
| `TwoWayBindingSession` / `TwoWayDataBindingEngine` | 同上 | 单条绑定会话；由 `Desktop.Update/Draw` 与 `UIDesktop`/`GuiLivePreview` 自动挂载和 Tick |

- **编辑态保护**：`EditorScene` 中，组件与节点脚本源禁止回写（保护场景/脚本配置）；全局脚本与命名对象源可回写。
- **防回环**：源写控件期间进入代码写入作用域，抑制控件事件反向写源；用户成功回写源的当帧优先，并以源规范值更新去抖缓存。
- **热重载安全**：不跨帧缓存脚本实例或 `FieldInfo`；绑定按路径解析当前活实例/配置值。
- **布局与目标**：缩放/偏移只作用于数值映射（反向为 `(控件值 - Offset) / Scale`，提交前须做有效性与强类型校验）；`Format` 只用于源→文本目标，反向回写忽略。
- **资产生命周期**：绑定只存源定位与规则，不存运行值。`GuiNodeData.Clone`/清洗与 `.comc` 克隆会处理 `TwoWayBindings`；保存需标记工程脏。

编辑器提供独立的“双向数据源绑定”折叠栏与源选择器，含脚本/组件/命名对象源与 `Scale`/`Offset` 编辑；这是与旧绑定并列的能力，不替换旧 `GuiBinding`。

## 扩展指引

1. 继承 `Control`，实现 `Draw(GameTime, UIDrawContext)`；需要自管批次/裁剪时声明
   `ControlType` 标志。
2. 颜色属性做成 `Color?` 槽位 + 主题回退（参照 `Button.ForegroundColor`）；不要
   构造时快照 `UITheme.*`。
3. 交互走 `OnClicked/OnMouseDown/...` 重写，不要轮询鼠标状态。
4. 事件用 `EventHandler<TXxxArgs>` 且支持 `Handled`；绑定外观属性补
   `RaiseBindablePropertyChanged`。
5. 需要「多控件组合复用」时优先继承 `CompositeControl` 而不是逐控件过程式摆放
   （见上文「组合控件」一节）。

参考实现：`GUITemplateDemoScene`（控件图库 + [T]/[G]/[O] 三层主题热切换）、`UIScene`
（TabControl/滚动/锚定/绑定）。
