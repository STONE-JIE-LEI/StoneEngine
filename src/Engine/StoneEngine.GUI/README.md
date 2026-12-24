# StoneEngine.GUI

模块化即时模式偏保留模式的 2D GUI 框架（MonoGame 衍生引擎内置 UI 层）。本 README 描述重构后的四大子系统：**可取消事件、命中驱动输入、UIDrawContext 绘制管线、主题样式系统**，以及控件清单与扩展指引。

## 模块地图

| 文件 | 职责 |
|---|---|
| `Control.cs` | 控件基类：布局/锚定、焦点、生命周期钩子、主题解析链、输入事件、共享查找帮助器 |
| `Desktop.cs` | 桌面：控件树根、集中式鼠标派发、焦点/模态管理、每帧绘制入口 |
| `UIDrawContext.cs` | 安全绘制门面（批次 + 裁剪栈 + 基元） |
| `UITheme.cs` / `UIThemeData.cs` / `ThemeColor.cs` | 主题门面 / 可序列化主题数据 / XML 颜色包装 |
| `IControl.cs` / `ITextControl.cs` / `IFormControls.cs` | 控件契约接口 |
| `Button/Label/CheckBox/...` | 内置控件（见下清单） |
| `CompositeControl.cs` | 组合控件基座（WinForms UserControl 等价物）：构造期 `BuildLayout` 一步构建子控件、`Enabled/Visible` 级联单元语义、`FitToContent` |
| `GuiBindings.cs` / `ScriptBindingSource.cs` | 资产级单向数据绑定（组件 `[SceneProperty]` / 脚本 `[ScriptField]` 源） |
| `TwoWayDataBinding*.cs` / `TwoWayTargetAdapters.cs` / `TwoWayValueConverter.cs` | 独立双向数据源绑定（强类型转换、防回环、命名对象源、编辑态写保护） |
| `UIRenderer.cs` / `UIDesktop.cs` / `UIInputLayer.cs` | 引擎侧桥接（RenderLayer.UI 渲染器、节点组件、输入层） |

## 1. 事件体系（可取消、带数据）

- 输入类事件全部为 `EventHandler<T>`：`MouseHover/Leave/Down/Up/Move`（`MouseEventArgs`）、`KeyDown/Up`（`KeyEventArgs`）、`KeyPress`（`GuiTextInputEventArgs`）、`Click`（`ClickEventArgs`）。
- **`e.Handled = true`** 后按键不再向父容器冒泡——输入控件靠此消费方向键/字符。
- 冒泡顺序：子控件 → 逐级父容器 → 桌面。

## 2. 输入派发（命中驱动，Desktop 集中）

`Control` 不再自行轮询鼠标；`Desktop.UpdateMouseState` 统一派发：

- **按下**：命中最深控件收 `OnMouseDown` 并被捕获（`_mouseDownControl`）；同时按焦点规则转移焦点（模态对话框覆盖区域外点击不夺焦点）。
- **松开**：捕获控件收 `OnMouseUp`（指针滑出仍收到——捕获语义）；松开位置仍在该控件上才派发 `Click`。
- **拖拽**：按住期间 `MouseMove` 持续派发给捕获控件（滑块/选区/窗口拖动）；未按下时派发给悬停控件。
- 鼠标事件**不依赖焦点**；派生控件重写 `OnMouseDown/OnMouseUp/OnClicked/OnMouseMove` 即可接入。

## 3. 生命周期

- 属性通知：`Enabled/Visible/BackgroundColor/BorderColor` 等带通知钩子（`OnEnabledChanged/OnVisibleChanged/OnPropertyChanged`）。
- 挂载：`Desktop` setter 方向感知——字体回退解析（父容器 → 桌面默认，经 FontFactory 克隆）、锚定基准捕获、`OnGotDesktop`；卸载触发 `OnLostDesktop`。
- 子树传播：`AddControl/RemoveControl` 递归同步整棵子树的 Desktop 引用（`SetDesktopRecursive`）。
- `Parent` 变更触发 `ParentChanged` 并即时应用锚定布局。

## 4. 绘制管线（UIDrawContext）

`Desktop.Draw` 每帧创建一个 `UIDrawContext`（包装共享 SpriteBatch + 设计→屏幕变换 + 全屏初始裁剪），沿控件树共享传递。`Control.Draw(GameTime, UIDrawContext)` 为抽象签名。

**两种控件，两种写法**（由 `ControlType` 标志决定，桌面自动区分）：

| | 普通控件 | self-managed 控件（容器/窗口/裁剪/自渲染） |
|---|---|---|
| 批次 | 由桌面/容器开启，直接调用基元 | 自己 `ctx.BeginBatch()` / `ctx.EndBatch()` |
| 典型成员 | HorizontalProgressBar、ScrollBar、TrackBar、InputBox | Panel、GameForm、TabControl、Button、Label、TextBox… |

关键 API：

```csharp
ctx.BeginBatch(clipped: true, transformMatrix: null);  // 标准状态批次；clipped=false 用于边框等不受裁剪内容
ctx.EndBatch();                                        // 严格配对，嵌套 Begin 抛清晰异常
using (ctx.PushClip(Bounds)) { ... }                   // 裁剪栈：自动与祖先裁剪取交集，离栈自动恢复
ctx.FillRectangle / DrawRectangle / DrawLine / DrawString / Draw
ctx.Transform      // 设计→屏幕矩阵（取代 Desktop.GetTransform()）
ctx.SpriteBatch    // 逃生舱：TextRenderer.Render 等未迁移组件
```

- 裁剪栈**总与栈内祖先裁剪取交集**，不读实时设备状态——嵌套容器/滚动出界裁剪天然正确。
- 约定：内容批次 `clipped: true`；控件外边框 `clipped: false`；ComboBox 下拉列表刻意不裁剪到控件自身（展开需溢出）。

## 5. 主题样式系统（运行时换肤不重建）

**核心：颜色在绘制时解析，不在构造时快照。**

- 解析链：`Control.Theme` = `ThemeOverride → Parent.Theme → Desktop.Theme → UITheme.Current`，每次访问即时解析——任何一层切换主题，下一帧自动生效，无缓存失效。
- 三层入口：全局 `UITheme.Apply(theme)`（含 XML Load/Save、Light/Dark/MidnightBlue/WarmDark 预设）；桌面 `Desktop.Theme`；控件子树 `Control.ThemeOverride`。显式优先于隐式。
- 属性槽位：颜色/BorderThickness 属性内部为 `Color?`/`int?` 槽位——**未赋值 = 跟随主题回退值；显式赋值 = 本地覆盖**（换肤不影响，WinForms 语义）。子类经 `DefaultBackgroundColor/DefaultBorderColor` 重写回退槽位（如 GameForm→SurfaceWindow、输入类→SurfaceInput）。
- 自定义主题：XML 覆盖任意子集 → `UITheme.LoadAndApply(path)`；导出 `UITheme.ExportCurrent(path)`。

## 6. 内置控件清单

Button、Label、CheckBox、PictureBox（5 种 SizeMode + BackgroundImage 通用背景）、Panel（自动滚动基座）、GroupBox、GameForm（标题栏/关闭/模态）、TabControl + TabPage、ComboBox + ComboBoxItem、ListBox、TextBox（多行）、TextArea（对齐/折行）、InputBox（单行）、RichTextBox（BBCode：粗斜体/颜色/字号/下划线/未闭合标签反色提示）、ScrollBar、TrackBar、HorizontalProgressBar、**NumericUpDown（数值微调输入框：[-] 输入框 [+]，可编辑 + 步进、仅数字输入、Min/Max 钳制、回车提交/ESC 还原/失焦提交）**、ToolTip（静态/动态 ToolTipTextNeeded、冒泡、显示层级）、**CompositeControl（组合控件基座：`BuildLayout` 构建 + 级联单元语义 + `FitToContent`）**。

## 6.5 组合控件（CompositeControl）

WinForms `UserControl` 等价物：把多个现有控件声明式组合成一个可复用新控件。基于 `Panel`
继承容器全部能力（子控件裁剪/自动滚动/锚定/递归 Update/Draw/命中递归），三步使用：
`override BuildLayout()` 一次建齐子控件并接线事件 → `FitToContent()`（或显式设 Size）→
对外只暴露逻辑属性/事件。`Enabled`/`Visible` 变更级联全部子控件并释放内部焦点（整体单元开关）。
内部布局推荐固定几何 + `Anchor`（`LayoutsFlags` 自动排布是一次性的，不跟踪兄弟尺寸变化）。
引擎内置组合控件示例：`NumericUpDown`（- 输入框 +：键入过滤/回车提交/ESC 还原/方向键与按钮步进/Min-Max 钳制）。
详见 `docs/CodeWiki/10-gui.md`「组合控件」一节。

## 7. 扩展指引

新控件清单：

1. 继承 `Control`，实现 `Draw(GameTime, UIDrawContext)`；需要自管批次/裁剪时声明对应 `ControlType` 标志。
2. 颜色属性一律做成 `Color?` 槽位 + 主题回退（参照 `Button.ForegroundColor`）；不要在构造函数快照 `UITheme.*`。
3. 交互走 `OnClicked/OnMouseDown/...` 重写（命中驱动派发），不要轮询鼠标状态。
4. 事件用 `EventHandler<TXxxArgs>` 且支持 `Handled`；需要绑定外观的属性补 `RaiseBindablePropertyChanged`。
5. 需要「多控件组合复用」时优先继承 `CompositeControl`（见 6.5 节），而不是逐控件过程式摆放。

控件/主题/数据绑定的无头回归见 `tools/StoneEngine.ConsoleVerify` 的 GUI 测试段；引擎内置 `NumericUpDown` 是组合控件示例。旧 WPF 风格 `Binding.cs`/`BindingExtensions.cs`/`IValueConverter.cs` 已移除。更完整的说明见 `docs/CodeWiki/10-gui.md`；历史模板场景不在当前检出中。
