# 37. 全局脚本按钮事件失败根因：Script.CurrentScene 恒为 null + 回调失败被误报“未找到”（2026-12-23）

## 现象

- `GoL : Script` 是全局脚本，`TimePassing / TimeStop` 标注了 `[EventCallback]`；点击 GUI 按钮日志出现：
  - `[GUI] 控件事件回调执行失败：TimePassing（SpineSombreroDemo.Scripts.GoL） — TargetInvocationException...`
  - 紧接着又出现 `[GUI] 控件事件回调未找到：TimePassing（...全局脚本实例均已检索...）`
- GoL 两个方法都只是 `this.CurrentScene.TimeScale = 0f/1f`。

## 根因 1：全局脚本的 `CurrentScene` 永远为 null

- `ScriptHost.InstantiateGlobal()` → `instance.Activate(MakeContext(null), state)`；`MakeContext(node)` 旧实现：`Scene = node?.OwnerScene`。全局脚本 node 为 null ⇒ `Scene = null`。
- `Script.CurrentScene => _context?.Scene` ⇒ 全局脚本始终 null。
- 场景切换时 `ScriptHost.NotifySceneChanged()` 只调用 `script.OnSceneActivated()`，没有更新全局脚本的 context.Scene（它也没有节点可以推导）。
- 所以 GoL 的 `[EventCallback]` 里访问 `CurrentScene.TimeScale` 直接抛 `NullReferenceException`，反射包装成 `TargetInvocationException`。
- 这是全局脚本基础设施问题，不是 GoL 写法问题；所有全局脚本的 CurrentScene 都不可用。

## 根因 2：GUI 事件桥把“执行失败”当成“未找到”，打印误导日志

- `GuiEventBridge.Dispatch` 用 `TryInvoke` 的 bool 同时表示「没匹配到方法」和「匹配到但反射调用抛异常」。
- 全局脚本命中并抛异常返回 false → Dispatch 继续回退查找 → 最终又打一条“全局脚本实例均已检索仍未找到”。用户看到互相矛盾的日志，无法定位真实异常。
- 日志只打印 `TargetInvocationException.Message`（"Exception has been thrown by the target of an invocation."），没有 inner exception 的真实类型/消息。

## 修复

1. `ScriptHost.MakeContext(node)`：节点脚本仍用 `node.OwnerScene`；全局脚本（node==null）用 `_manager.Engine.Scenes?.Current` 作为激活期场景快照。
2. `ScriptHost.NotifySceneChanged()`：通知全局脚本 `OnSceneActivated` 前，先把 `script._context.Scene` 刷新为当前活跃场景。
3. `Script.CurrentScene`：全局脚本（Node==null）**始终返回当前活跃场景**（`_context.Game.Scenes.Current`）；行为脚本仍优先返回激活期快照（脱树后仍可取），无快照时回退活跃场景。
4. `GuiEventBridge`：`TryInvoke` / 全局脚本派发改为三态（NotFound / Success / Failed）；一旦命中并抛异常（Failed）立即停止回退，不再打印“未找到”；异常经 `TargetInvocationException.InnerException` 解包后记录真实类型与消息。
   - 公共 `TryInvokeOnGlobalScriptInstances(...)` 签名保持不变（CV GU04/GU05 兼容）；新增 internal overload `out bool failed` 给 Dispatch 使用。

## 验证

- Editor 构建：0 error；ConsoleVerify：**PASS 2455 / FAIL 5**（仅既有 SD 基线）。
- 本轮未在桌面点击真实按钮做 E2E（桌面授权未通过）；修复点由代码路径与编译/回归确认：`GoL.TimePassing/TimeStop` 的 `CurrentScene` 现在指向当前活跃场景；若脚本内仍有异常，日志会直接显示真实 inner exception，而不会再误报“未找到”。
- 如再次点击仍失败，请把新的真实异常行发我即可直接定位。
