# 43 · 聚焦输入框立刻失焦、无法输入文本：Esc 残留 + ImGui InputText 的重复 Esc

> 日期：2026-12-27
> 分支：`feat/editor-property-fields`
> 关联：[42-editor-new-project-wizard-escape-repeat-fix.md](42-editor-new-project-wizard-escape-repeat-fix.md)（同源问题：Esc 残留）

## 43.1 现象

用户反馈：打开「添加节点」对话框后，**点一下名称输入框就立刻失焦，根本无法输入文本**。

![添加节点对话框：名称输入框聚焦即失焦](assets/editor-wizard/add-node-dialog-input-focus-bug.png)

这是上一个「新建项目弹回主页」问题的**同源残留**：`GetAsyncKeyState(0x1B)`（Esc）在系统层一直为 `True`，即 Esc 处于
按下/残留状态（长按，或之前按 Esc 时 key-up 丢失）。42 只把**编辑器自己写的** `ImGui.IsKeyPressed(ImGuiKey.Escape)`
改成 `repeat=false`；但 **ImGui 内置 `InputText` 自己也会响应 Esc**（取消编辑并 `ClearActiveID()`），它按 ImGui 内部
的 repeat 状态判断 —— 只要 ImGui 侧仍认为 Esc “按住并重复”，输入框就会在聚焦后很快被 Esc 取消焦点。

## 43.2 根因验证（A/B）

`ImGuiSystem` 的键盘喂入原先只按“按下/松开差异”发 `AddKeyEvent`。物理 Esc 一直按住时：

```text
frame 1: AddKeyEvent(Escape, true)     → ImGui: KeysDown[Escape] = true
frame 2: 没有变化（仍按住）→ 不再发事件 → ImGui 认为 Esc 持续按下；KeysDownDuration 递增
frame 3+: ImGui 内部 IsKeyPressed(Escape)（默认 repeat=true）周期性返回 true
```

输入框被点击后 `ActiveId = ##add_node_name`，下一轮 Esc repeat 立刻触发 `InputText` 的 Esc 分支 → 清焦点。

用 `STONE_ADDNODE_INPUT_PROBE=1`（真实 ImGui 点击名称输入框，等 20 帧 = 跨过 Esc repeat 区间，再注入字符 `Z`）实测：

| 键盘喂入 | 点击后 | 20 帧后 | 结果 |
|---|---|---|---|
| 旧行为（Esc 持续按住喂给 ImGui） | `active=True` | **`active=False`**，`buffer='TileMap'` | **FAIL**：失焦，字符未进入 |
| 新行为（Esc 在 ImGui 侧只按一帧） | `active=True` | `active=True`，注入后 `buffer='TileMapZ'` | **PASS**：保持焦点，文本成功输入 |

## 43.3 修复：ImGui 输入桥把 Esc 做成「单帧边沿」事件

`StoneEngine.ImGui/ImGuiSystem.cs` 键盘喂入处增加 Esc 特殊处理（只影响 ImGui 层；游戏输入仍读真实 `Keyboard`）：

```csharp
// Esc 只做单帧按下：首次按下照常发 down；下一帧若物理仍按住则补发 up（ImGui 不会进入 key-repeat）；
// 物理松开正常 up；再次按下重新 down。避免 key-up 丢失/卡键导致 InputText 被重复 Esc 取消焦点、
// 模态框被重复取消。
if (SelfCheckHoldEscape)
    io.AddKeyEvent(ImGuiKey.Escape, true);          // 自动化：强制模拟持续按住（验证 repeat 回归）
else if (curKeys.Contains(Keys.Escape) && prevKeys.Contains(Keys.Escape))
    io.AddKeyEvent(ImGuiKey.Escape, false);
```

- 正常按一下 Esc：ImGui 仍收到一次 down（`InputText` 取消编辑、对话框关闭等语义不变）；
- Esc 被长按 / 系统残留：ImGui 只看到一次 down，随后被补发 up，**不会 key-repeat**；
- 物理松开后再按：`_prevKeyboard` 驱动重新发 down，正常响应；
- 42 中所有编辑器自写的 Esc 判定保持 `repeat=false`（双重保险）；
- 新增测试钩子 `ImGuiSystem.SelfCheckHoldEscape`（仅自动化）；`STONE_HOME_WIZARD_HOLD_ESCAPE=1` 改用它强制 Esc 持续按下。

## 43.4 回归取证：`STONE_ADDNODE_INPUT_PROBE`

`EditorApp.InputFocusSelfCheck.cs` + `NodeCreateDialog` 记录输入框中心/激活状态：

```powershell
$editor = (Resolve-Path 'src\Editor\StoneEngine.Editor.SelfCheck\bin\Debug\net8.0-windows\StoneEngine.Editor.exe').Path
$env:STONE_ADDNODE_INPUT_PROBE='1'
Start-Process -FilePath $editor -ArgumentList '--project=D:\StoneEngine\.temp\property-fields\ui2-shot\2d-TestProject\2d-TestProject.smgproj','--smoke=350' -Wait
```

流程：等工程加载 → 打开「添加节点」对话框（TileMap 类型）→ 真实鼠标悬停/按下/松开名称输入框 → 等 20 个真实绘制帧 →
断言 `IsItemActive() == true` → `ImGui.GetIO().AddInputCharacter('Z')` → 断言缓冲区 `TileMapZ`。

修复后实测（本机 Esc 持续为 down）：

```text
[InputFocusProbe] hover name input center=(240,233)
[InputFocusProbe] name input mouse down / mouse up
[InputFocusProbe] focus after click: active=True buffer='TileMap'
[InputFocusProbe] focus after 20 draws: active=True buffer='TileMap'
[InputFocusProbe] after char injection: active=True buffer='TileMapZ' typed=True
[InputFocusProbe] PASS: name input stayed focused across Esc repeat window and accepted injected character
```

同环境临时切回旧喂入（仅 A/B 验证用，已移除开关）：`focus after 20 draws: active=False buffer='TileMap'` → FAIL。
证明焦点丢失就是 ImGui 侧持续 Esc 重复所致，而非对话框布局/鼠标点击/输入法问题。

## 43.5 其它验证

| 项目 | 结果 |
|---|---|
| Engine / Editor / SelfCheck / ConsoleVerify / Scaffold 构建 | 全部 exit 0、0 errors |
| ConsoleVerify | 2557 PASS / 7 FAIL（失败集合同基线），`PF_*` 94/0 |
| Editor SelfCheck `--smoke=90` | exit 0，89 行 / 68 PASS / 0 FAIL |
| `STONE_HOME_WIZARD_AUTOCLICK=1` + `STONE_HOME_WIZARD_HOLD_ESCAPE=1` | PASS（确定性 Esc 长按下仍能 下一步→下一步→创建项目→进入编辑器） |
| 选择穿透自动点击（行 3 tabletop） | PASS |
| 临时工程/最近列表 | 已清理本轮的 `ui2-shot/2d-TestProject` 自动测试条目；保留用户工程 `TestProject_001` |

## 43.6 你现在该怎么做

1. 关闭当前编辑器进程，重新启动已重建的 Debug 编辑器：
   [StoneEngine.Editor.exe](<../../src/Editor/StoneEngine.Editor/bin/Debug/net8.0-windows/StoneEngine.Editor.exe>)。
2. 若 Esc 仍处于物理卡住状态，按一下再松开即可清除；修复后即使不清理，输入框与对话框也不会再被 Esc repeat 干扰。
3. 正常按一下 Esc 仍会取消当前输入/关闭弹窗，这是预期行为；只有“按住/残留时反复触发”被消除。
