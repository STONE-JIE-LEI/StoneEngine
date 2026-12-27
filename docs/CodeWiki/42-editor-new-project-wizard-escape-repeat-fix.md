# 42 · 新建项目「一点击就弹回主界面」：Esc key-repeat 误取消向导

> 日期：2026-12-27
> 分支：`feat/editor-property-fields`
> 关联：[21-engine-module-config.md](21-engine-module-config.md) §3.1 新建项目向导、[15-editor.md](15-editor.md)
> 后续（同源残留）：[43-editor-stuck-escape-input-focus-fix.md](43-editor-stuck-escape-input-focus-fix.md) —— ImGui 内置 InputText 仍会响应持续 Esc 的 repeat，导致聚焦输入框立刻失焦；已在输入桥把 Esc 改成单帧边沿事件。

## 42.1 现象与复现

用户反馈：**一点击「创建项目」就弹回主界面**，项目没有创建出来。

本机无工程启动后，用真实 ImGui 按钮点击链路复现（Home「新建项目」→ 填好名称/路径 → 点「下一步」）：

```text
[HomeWizardAuto] hover Home 新建项目 center=(236,195)
[HomeWizardAuto] after Home click: step=0 canNext=False canCreate=False err=''
[WizardButton] step=Info canPrimary=True rect=(967,659)-(1099,684) center=(1033,672) hovered=True pressed=False mouse=(1033,672) down=True
[WizardTrace] drawn=4 step=Info open=True cancel=True ... next=False
[HomeWizardAuto] after Info next: wizardOpen=False home=True project=-
[HomeWizardAuto] FAIL: Info 下一步后未进入 Modules 步
```

注意：鼠标确实悬停在「下一步」主按钮上（`hovered=True`），但主按钮没有返回点击（`pressed=False`），
反而是 `cancel=True` —— 同一帧向导被 **Esc 取消**，执行 `Close()`；此时 `Project == null`、`_showHome` 仍为 true，
所以下一帧立即回到启动主页。Confirm 步的「创建项目」是同一个主按钮/同一套取消逻辑，因此表现就是“一点创建项目就弹回主界面”。

## 42.2 根因：`IsKeyPressed(Escape)` 默认 `repeat=true`，Esc 被长按/残留时在点击帧重复触发

`NewProjectWizardDialog.Draw` 原代码：

```csharp
if (!Draft.IsCreating
    && !ImGui.GetIO().WantTextInput
    && ImGui.IsKeyPressed(ImGuiKey.Escape))    // ❌ 默认 repeat = true
{
    cancelRequested = true;
}
```

ImGui 的 `IsKeyPressed(key)` 默认 `repeat = true`：按键持续按下超过 repeat delay 后，会按 repeat rate **反复上报 pressed**。
本机会话中系统层 `GetAsyncKeyState(0x1B)`（Esc）高电平为 `True`（Esc 处于按下/残留状态，可能是之前按 Esc 关闭窗口时 key-up 丢失）；
向导自打开起每一帧 `IsKeyDown(Escape)` 都是 `true`，前几帧 `IsKeyPressed` 为 false，约几百毫秒后开始重复为 true：

```text
[WizardEsc] pressed=False down=True ...   (drawn=1..3)
[HomeWizardAuto] Info 下一步 mouse down
[WizardEsc] pressed=True  down=True ...   ← Esc key-repeat 恰好落在鼠标按下帧
[WizardTrace] drawn=4 ... cancel=True next=False create=False → Close()
```

因此：**不是项目创建失败**（直接走同一条 `CreateProjectFromWizard` 时，工程 6 个文件正常创建并进入编辑器）；
是向导在点击帧被 Esc 重复事件取消。任何主按钮点击（下一步/创建项目）只要落在 Esc repeat 帧上都会“弹回主页”。

## 42.3 修复

### 1) Esc 只认「首次按下」，不重复

`NewProjectWizardDialog` 改为：

```csharp
&& ImGui.IsKeyPressed(ImGuiKey.Escape, false)   // ✅ repeat=false
```

- 正常按一下 Esc：首次按下仍立即取消向导（行为不变）；
- Esc 被长按 / 系统残留为按下：不会在 repeat 时反复触发取消；点击下一步/创建项目不再被它取消。

同一类 `IsKeyPressed(ImGuiKey.Escape)`（默认 repeat=true）在编辑器其它位置也一并改成 `repeat=false`，避免同样的
“残留 Esc 在随机帧重复触发”问题：

`EditorUi.cs`（GUI/Canvas 编辑取消选中、新建脚本对话框、脚本模板对话框）、`ProjectModulesDialog.cs`、
`SelectionPickerPanel.cs`、`FileOperationDialog.cs`、`GuiEditorPanel.cs`、`TextureViewerPanel.cs`。

### 2) 新增真实点击回归取证（Home → 向导三步 → 创建项目）

- `HomePanel.TryGetSelfCheckNewProjectButtonCenter`、`NewProjectWizardDialog.TryGetSelfCheckPrimaryButtonCenter`：
  每帧记录主按钮中心（屏幕像素）。
- `EditorApp.HomeWizardSelfCheck.cs`：`STONE_HOME_WIZARD_AUTOCLICK=1`（无工程启动）时，用
  `ImGuiSystem.SelfCheckMouseOverride` 依次喂「悬停 → 按下 → 松开」：
  Home「新建项目」→ 向导 Info「下一步」→ Modules「下一步」→ Confirm「创建项目」→ 检查 Project/ShowHome/向导关闭/文件数 →
  删除临时工程并还原最近项目列表，最后再检查数帧是否稳定停留在编辑器。
- `STONE_HOME_WIZARD_HOLD_ESCAPE=1`：在打开向导**之前**向 ImGui 注入 `AddKeyEvent(Escape, true)` 并保持按住，
  确定性模拟“Esc 长按/残留”场景（不依赖物理键盘状态）；流程结束后注入 key-up。

回归命令（在仓库根目录）：

```powershell
$editor = (Resolve-Path 'src\Editor\StoneEngine.Editor\SelfCheck\bin\Debug\net8.0-windows\StoneEngine.Editor.exe').Path
$env:STONE_HOME_WIZARD_AUTOCLICK='1'
$env:STONE_HOME_WIZARD_HOLD_ESCAPE='1'
Start-Process -FilePath $editor -ArgumentList '--smoke=800' -Wait
```

## 42.4 修复后验证

**确定性 Esc 长按（`STONE_HOME_WIZARD_HOLD_ESCAPE=1`）**：

```text
[HomeWizardAuto] deterministic Escape hold injected before opening wizard
[HomeWizardAuto] after Info next: step=1 canNext=True canCreate=False err=''
[HomeWizardAuto] after Modules next: step=2 canNext=False canCreate=True err=''
[HomeWizardAuto] after 创建项目: wizardOpen=False home=False project=HomeWizardAutoGame
[HomeWizardAuto] PASS: created Project=HomeWizardAutoGame ... ShowHome=False wizardOpen=False files=6
[HomeWizardAuto] stable after cleanup: PASS home=False project=HomeWizardAutoGame wizardOpen=False
```

**不注入 Esc（本机物理 Esc 仍为 down）**：同样 PASS。

**修复前同流程（Esc 处于 down）**：在 Info 步点击「下一步」的 mouse-down 帧
`IsKeyPressed(Escape)=True → cancelRequested=True → Close() → wizardOpen=False home=True`（上面的 42.1 日志）。

**其它回归**：

| 项目 | 结果 |
|---|---|
| Engine / Editor / SelfCheck / ConsoleVerify / Scaffold 构建 | 全部 exit 0、0 errors |
| ConsoleVerify | 2557 PASS / 7 FAIL（失败集合同基线），`PF_*` 94 / 0 |
| Editor SelfCheck `--smoke=90` | exit 0，89 行 / 68 PASS / 0 FAIL |
| 选择穿透自动点击（行 3 tabletop） | PASS（`open=False selected==expected`） |
| 临时工程/最近项目 | 自动回归结束后已清理（`recent-projects.json` 恢复为空）；临时目录无残留 |

修复后真实点击创建的工程进入编辑器（`HomeWizardAutoGame / MainScene`，测试结束已清理）：

![Home 新建项目→向导→创建项目 后进入编辑器](assets/editor-wizard/home-wizard-created-editor.png)

## 42.5 你现在该怎么做

1. 旧编辑器进程仍在运行旧代码：**关闭当前编辑器**，重新运行 Debug 构建（本轮已重新构建
   `src/Editor/StoneEngine.Editor/bin/Debug/net8.0-windows/StoneEngine.Editor.exe`）。
2. 如果系统里 Esc 仍处于物理卡住/残留状态，顺手按一下再松开 Esc 即可清除（修复后即使不清理也不会再误取消）；
3. 正常按一下 Esc 取消向导仍有效；只有**按住不放不再重复取消**。
