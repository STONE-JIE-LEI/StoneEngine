# 04. 输入系统

模块：`StoneEngine`（InputPipeline / InputSystem / InputLayer）+ `StoneEngine.Rendering`
（Camera2DExtensions）。引擎内置双套输入体系：**输入动作（InputAction 轴）** 与
**输入层（InputLayer 消费 + 事件）**。

## 双套体系

| 体系 | 入口 | 用途 |
|---|---|---|
| InputAction 轴 | `Input.GetAction("Horizontal")` | 移动轴（WASD/方向键/鼠标增量绑定），轮询式 |
| InputLayer 层栈 | `InputPipeline` | 分工消费（DebugConsole → UI → GamePlayer），支持事件订阅 |

两者由 `EngineGame.InitializeInput()` 初始化：内置键盘/鼠标设备、`GamePlay` 上下文、
`Horizontal/Vertical/MouseX/MouseY` 四个轴动作。

## 输入层模型（InputLayer）

`InputLayer.ProcessInput` 为**模板方法**：

```
ProcessInput
  ├─ OnProcessInput （子类实现：判断消费）
  └─ RaiseFrameEvents（派发鼠标/键盘事件）
```

- 层按 `Priority` 升序分发（InputPipeline.Update 逐层调用）；高优层消费后，
  低优层收不到（**消费模型**）。
- 内置层：`DebugConsoleInputLayer`（调试台）、`UIInputLayer`（GUI）、
  `GamePlayerInputLayer`（玩法）。
- 轮询 API：`GetMouseButtonDown/Up/Position`、`GetKeyDown/Up` 等（消费语义与事件一致）。

## 事件订阅（推荐）

事件均为 `EventHandler<T>`，sender=this，在**本层消费之后**派发：

| 事件 | 参数类型 | 说明 |
|---|---|---|
| `MouseDown` / `MouseUp` | `InputLayerMouseButtonEventArgs(Button, Position)` | 按下/松开（带按钮+坐标）|
| `MouseMove` | `InputLayerMouseMoveEventArgs(Position, Delta)` | 移动（Delta=屏幕位移）|
| `MouseWheel` | `InputLayerMouseWheelEventArgs(Position, Delta)` | **Delta=滚轮增量**（非屏幕位移）|
| `KeyDown` / `KeyUp` | `InputLayerKeyEventArgs(Key)` | 按键 |

> 参数类型均为 sealed、字段非 null。⚠️ 早期曾把滚轮增量与鼠标位移共用字段，已拆独立
> EventArgs —— 新代码请勿复用"鼠标位移当滚轮"的旧习惯。

## 屏幕 → 世界坐标

```csharp
var world = camera.GetMouseWorldPosition(inputLayer);   // 一行完成
```

等价于 `camera.ScreenToWorld(inputLayer.MousePosition.ToVector2())`，扩展方法在
`StoneEngine.Rendering.Camera2DExtensions`（单向引用，无环）。

## 焦点门控与 ImGui 键映射（2026-10 修复）

- `EngineGame.IsInputFocused` **只取决于窗口是否激活（`IsActive`）**。键盘输入不应要求
  “鼠标悬停在窗口内”；旧实现用 `IsFocalWindow`（前台 + 鼠标悬停）会让独立运行/双屏/
  纯键盘操作时键盘被整体置零，表现为“桌面运行输入完全不可用”。
- `StoneEngine.ImGui.ImGuiKeyMapper` 的字母/数字必须用 ImGui 命名成员
  （`ImGuiKey.A…Z` = 546…571，`ImGuiKey._0…_9` = 536…545），**不能**用
  `NamedKey_BEGIN + ASCII`：`512+'A'=577` 恰好是 `ImGuiKey.F6`，按 A 会误触发
  “视口预览”开关。ConsoleVerify 的 `IMGUIKEY_ALL_PASS` 守护这组映射。

## 引擎设置中的输入开关

编辑器「运行 → 引擎设置...」的“输入”节可开关 DebugConsole / UI / GamePlayer 三层；
属性由 `InputPipeline.DebugConsoleInputEnabled / UiInputEnabled / GamePlayerInputEnabled` 提供。
配置只在 F6/F5 运行期应用，编辑态不会被冻结。

## 输入层别名（2026-12-22）

- `InputPipeline` 维护 `LayerAliases`（alias → 规范层名）：
  - **类型名自动别名**：`RegisterLayer` 时自动把 `layer.GetType().Name` 登记为别名（如 `GamePlayerInputLayer` → `GamePlayer`；与规范名冲突时跳过）。
  - **自定义别名**：`RegisterLayerAlias("PlayerInput", "GamePlayer")`（返回 true=新增，false=已指向同层）；`UnregisterLayerAlias("PlayerInput")`；注销层时自动清理其别名。
- 别名在索引器 `pipeline["GamePlayerInputLayer"]`、`GetLayer("...")`、所有带 `layerName` 的输入查询（`GetKeyDown(key, "GamePlayerInputLayer")` 等）中与规范名等价。
- 推荐仍优先用泛型 `GameHost.InputPipeline.GetLayer<GamePlayerInputLayer>()`；别名用于兼容“类名当层名”的写法与自定义字符串查找。
- 回归：ConsoleVerify `INPUT-ALIAS`（自动类型别名 / 自定义别名 / 幂等 / 注销）。

## 使用建议与坑

- 订阅引擎事件（`RenderManager.Rendered` / `InputLayer.MouseDown`）**必须在
  `Disposing`/`OnExited` 退订**，避免组件销毁后泄漏。
- 层消费判定：做 UI 悬停/点击层时，若上层 UI 已消费鼠标，GamePlayer 层的
  `MouseDown` 不触发 —— 这正是消费模型的意义，勿在 OnProcessInput 里自行做"是否被上层吃掉"。
- DebugConsole 在最上层：输入内容不会漏到游戏。