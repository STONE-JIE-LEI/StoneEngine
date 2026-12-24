# 31. 动画状态机：循环 ExitTime 与 Bool 参数条件（2026-12-22）

## 1) 触发器不生效 / 按 J 不进入 ATTACK1

- 根因：`ASTAND → ATTACK1` 过渡勾选了「等待退出时间」，`ExitTime` 默认 `1.0`；而 ASTAND 是 **Loop** 剪辑，`SkeletonRenderer.NormalizedTime = LocalTime / Duration` 每轮末尾回绕到 0，**永远不会达到 1.0**。`MatchesExitTime` 只用 `normalized >= ExitTime`，所以 Trigger 虽然置位，过渡永不命中（触发器也不会被消费）。

- 修复（`StoneEngine.Animation/StateMachine/AnimationStateMachine.cs::AnimationStateMachineInstance.Evaluate`）：
  - 记住上一帧 `clipNormalizedTime`；检测到明显回退（`current < last - 0.25`）即视为 **Loop 回绕 = 到达 1.0**，用 `exitNormalized = 1f` 参与 `FindTransition` 的 ExitTime 判定。
  - 过渡命中 / `SetState` / `Reset` / 过渡完成时重置记录，避免误判。
  - Trigger 仍只在真正命中时消费（循环未结束时不吞输入）。
- 使用提示：**若要按下 J 立即攻击**，在过渡属性里取消勾选「等待退出时间」（或把退出时间比例设为 0）；保留勾选则会在当前 ASTAND 这一轮循环结束时进入 ATTACK1（修复后不再永不触发）。
- 测试：`P3B03b`（Loop ExitTime=1.0 → 归一化 0.99→0.02 回绕命中 Idle→Run，Trigger 保留至命中后消费）。

## 2) Bool 变量只能按数值比较

- 根因（`GraphEditorPanel.CreateConditionRow` 的 FSM 专用分支）：新建「参数比较」条件固定写 `ValueType = Float / 值 0 / Param = FirstParameterOfType(Float)`（通常为空）→ 生成 `(未命名) == 0`。
- 变量下拉框在 `row.Param` 为空时又默认把第一个变量（如 `IsAttack1Bool`）显示为选中，但用户不改变选项时 Combo 不触发 → `row.Param` 仍为空，值编辑器按 Float 画数值框；视觉上“选了 bool 但只能比数值”。
- 修复：
  - 新增 `StateMachineGraphHost.CreateDefaultParameterCondition(...)`：新建参数比较行时跳过 Trigger、按首个非 Trigger 变量初始化 `Param/ValueType/Mode/Value`（Bool → `==` / `true`）；无变量时保留 `(未命名)==0` 占位。
  - FSM 专用条件编辑器：变量下拉在空引用时显示占位「（请选择变量）」，不再假装选中第一个变量；选中变量后同步 ValueType（Bool 自动显示 `== / !=` + true/false 下拉，并重置默认值）。
  - 历史错误行（Param 已声明但 ValueType 仍为 Float）打开时自动归一化到声明类型，修正运算符/默认值。
- 测试：`M6b`（首个可比较 Bool 变量 → `IsAttack1Bool == true`）；已有 `M6` 覆盖 Bool 只允许 `==/!=`、Bool 文本解析、Bool 条件图往返。

## 回归

- ConsoleVerify：**PASS 2451 / FAIL 5**（新增 P3B03b、M6b；仅既有 SD 基线 FAIL）、P4V 51/51、self-test 159、Editor 0 error。
