# 30. 全局异常捕获（GlobalExceptionGuard）

> 2026-12-22 新增。目标：视口预览（F6）等运行期异常不再打穿 MonoGame 主循环导致整个编辑器进程被错误终止。

## 组成

- `StoneEngine.Core.GlobalExceptionGuard`（`src/Engine/StoneEngine.Core/GlobalExceptionGuard.cs`）
  - `Capture(Exception, source, context)`：规范化异常（TargetInvocationException / 单内层 AggregateException 解包）→ `DebugLog.Error` + `Console.Error`（完整堆栈）+ `%TEMP%/StoneEngine/last-exception.log` → 写入 `RecentExceptions`（最多 64 条）→ 依次调用 `ExceptionCaptured` 订阅者；订阅者抛出异常会被隔离，不会递归/阻断其它订阅者。
  - `InstallGlobalHandlers()`：安装 `AppDomain.UnhandledException`（最后日志留证，仍无法阻止进程终止）与 `TaskScheduler.UnobservedTaskException`（SetObserved，不终止进程）。
  - `GameExceptionInfo`：Exception / Source / Context / Time / Sequence / ThreadId / Summary / Details。
- `EngineGame`（`src/Engine/StoneEngine/EngineGame.cs`）
  - `CatchLoopExceptions`（默认 true）：`UpdateCore`、`RenderFrameCore` 外层 try/catch → `GlobalExceptionGuard.Capture("EngineGame.Update"/"EngineGame.Draw")`，异常不再穿出主循环。
  - `InactiveRepaint` 的 UI 回调异常同样走全局守卫。
  - 独立运行/Player 默认也会被捕获（控制台 + DebugLog 记录，不终止进程）；自检模式由 Editor 设置 `CatchLoopExceptions=false` 保持异常冒泡。
- `ImGuiSystem.RenderFrame`：`OnFrame` 改为逐个订阅者 try/catch（旧实现一个面板异常会跳过后续所有面板并把异常打到 cimgui）→ `GlobalExceptionGuard.Capture("ImGui.OnFrame", "handler[i]")`；后续面板与异常弹窗照常绘制。
- `EditorApp.ExceptionGuard.cs`（partial）：
  - 构造期订阅 `GlobalExceptionGuard.ExceptionCaptured`；非主线程异常排队到 UI 帧处理；`WinForms.Application.ThreadException` 额外兜底。
  - 主线程处理：写控制台、记录弹窗状态；若异常发生在视口预览运行期（`IsPlaying` 且非 ImGui.OnFrame）则调用 `StopPlay()` **安全结束本次预览回编辑态**；编辑态异常仅弹窗、不终止编辑器。
  - 弹窗 `DrawExceptionDialog` 注册为 `ImGui.OnFrame` **最后一个订阅者**（普通窗口，非 BeginPopupModal）：错误/警告色、异常摘要、完整堆栈（可滚动）、复制错误信息、显示控制台、关闭；同一异常重复出现合并计数防刷屏。
  - 异常时仍打印：`Console.Error` 完整堆栈 + `DebugLog.Error`（控制台面板）+ `%TEMP%/StoneEngine/last-exception.log`。

## 端到端验证

- 隐藏验证开关：`--exception-guard-test`（仅取证）：配合 `--play-shot`，在视口预览运行帧注入 `InvalidOperationException`；断言弹窗已打开、预览已安全结束、编辑器跑完 smoke 正常退出（exit 0）。
- 实测：`StoneEngine.Editor.exe --project=templates\SpineSombreroDemo\SpineSombreroDemo.smgproj --play-shot --exception-guard-test --smoke=150 --shot=.temp\excguard-e2e-final.png` → **EXIT=0**；日志 `[异常守卫测试] PASS dialogOpen=True isPlaying=False captured=1 source=EngineGame.Update`；截图显示异常弹窗 + 控制台保留。证据：`templates/SpineSombreroDemo/evidence/exception-guard-e2e.png`。
- ConsoleVerify：新增 `EXC-GUARD`（捕获/记录/解包/Recent/订阅者抛出隔离）；**PASS 2449 / FAIL 5**、P4V 51/51、self-test 159、Editor 0 error。
