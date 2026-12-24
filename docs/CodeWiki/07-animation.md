# 07. 动画系统

模块：`StoneEngine.Animation`。四套子能力：**剪辑播放（Animator）**、**状态机
（AnimationStateMachine）**、**Tween 属性动画**、**轨道播放（TrackPlayer）**。

## Animator（剪辑播放）

- 播放命名动画剪辑：`CurrentClipName`、播放进度、`Loop`。
- **不序列化 Clips**（动画资产不入档，加载后按名字重新解析），存档只存剪辑名 + 进度 + 循环。
- `AnimationPlayer` + `AnimationClip`：底层播放器/剪辑数据。

## 状态机（AnimationStateMachineComponent → 实例）

- 状态：`AnimationState`（`Name` / `ClipName` / `Speed` / `RestartOnEnter`）；
  参数表：`AnimationParameter`（`AnimationParameterType` = **Float / Int / Bool / Trigger / String /
  Vector2 / Vector3 / Vector4**（后四种是 .asm v4 新增）；默认值：数值走 `DefaultFloat/DefaultInt`，
  布尔 `DefaultBool`，字符串 `DefaultString`，向量 `DefaultVector`（4 分量，按类型取前 N 个）；
  `AnimationParameterTypes.ComponentCount/HasDefault` 提供分量数与"是否有默认值"（**触发器没有默认值**）。
  ★ 新增类型一律**追加在枚举末尾**（不改既有序号）。
- 参数运行时值在**实例黑板** `AnimationBlackboard`（Float / Int / Bool / Trigger / **String / Vector2~4**）；
  `ApplyDefaults` 覆盖全部类型（触发器清空）⇒ 资产与实例分离，同一份 `.asm` 被多个节点共享而互不干扰。
- 条件：`AnimationCondition`，**按 `Kind`（`AnimationConditionKind`）分两类语义**——
  - **类型化比较**（`Kind = Parameter`，默认）：`Mode` ∈ `> < >= <= == !=`（`Greater` / `GreaterOrEqual` / `Less` /
    `LessOrEqual` / `Equals` / `NotEquals`），按 `ValueType`（`AnimationValueType` = Float / Int / Bool / String /
    Vector2~4）解释比较值。数值用 `Threshold`，其余用 `ValueText`（文本：`run` / `true` / `1,2`）。
  - **旧式布尔/触发器**（`Kind = Parameter`）：`If` / `IfNot` —— `If` 对置位的触发器判真、对布尔参数取真值；
    ★ **触发器只在过渡"真正命中"时才被消费**（`AnimationTransition.ConsumeTriggers`，由实例在选中该过渡时调用），
    `IfNot` 不消费。**判定本身无副作用**（`EvaluateConditions` 是纯读）⇒ 守卫条件不满足不会白吞输入、
    与条件书写顺序无关、前一条过渡守卫不满足也不会挡住后一条用同一触发器的过渡。
    ⚠ 历史行为是"评估即消费"，已修正：那时 `[Jump 触发器, Speed > 0.1]` 这样的 AND 组合在 `Speed` 不满足时
    会把触发器吃掉 ⇒ 玩家输入凭空消失（且只在触发器写在守卫前面时出现，极难排查）。
  - **★ 「条件满足 AND 触发器触发」怎么写**：同一个过渡里放两条条件 —— 守卫（如 `Speed > 0.5`）+
    触发器（`Jump`，编辑器里显示为 `Bool == true`，参数表声明为 `trigger` 时即 `If` 语义），
    `Logic` 用默认的 `All`（全部满足）⇒ 两者都成立才切。触发器是"事件"，守卫是"闸门"；
    守卫不满足时输入**保留**，稍后满足仍会切换（等价输入缓冲）。
  - **★ 触发器条件**（`Kind = AnimationEvent` 之外的第三种：`AnimationConditionKind.Trigger`）：
    引用一个声明为 `AnimationParameterType.Trigger` 的变量，语义是"**一次性事件**"——
    与布尔**值**长得像（都是真/假）但完全不同（一次性事件 vs 电平）。★ 两条硬规则：
    ① **触发器变量只能用于触发器条件**；把它写成普通比较（如 `Jump == true`）运行期**永远不会命中**
    （触发器值不在布尔的存储里）——装载期会明确告警，这就是最容易踩的坑；
    ② 反过来，触发器条件引用非 trigger 变量同样永远不命中，也告警。
    消费时机与旧式 `If` 一致：**只在过渡真正命中时**消费（见下「条件满足 AND 触发器触发」）。
  - **★ 动画事件条件**（`Kind = AnimationEvent`）：**不读参数**，订阅剪辑生命周期事件——
    `EventScope`（`AnimationEventScope`）决定"哪一段动画"，`Event`（`AnimationBuiltinEvent`）决定事件：
    ① `SourceState` = **前置动画**（过渡源状态的 `ClipName`，即本轮正在播的那段）；
    ② `Current` = **当前动画**（**实际正在播放**的剪辑，即 `Animator.CurrentClipName`；脚本改过剪辑、或交叉
    淡化交叠时才会与①不同）。事件有 4 种：`ClipStarted`（剪辑开始）/ `ClipFinished`（剪辑播完，Once 与
    ClampForever 到末尾）/ `ClipLooped`（**循环一轮结束**：Loop 每轮、PingPong 回到起点）/ `NamedClipEvent`
    （`.anim` 里定义的事件名，如 `AttackEnd`，配 `EventName`）。
    典型用法：`Jump --(前置动画 剪辑结束)--> Idle`（播完自动接下一段，取代"归一化进度 ≥ 1"的轮询写法，
    并可表达循环动画）；
  - **事件锁存语义**：事件发生后条件保持为真，直到**被消费**（某条过渡因此命中 ⇒ 该实例清空锁存）或
    **离开该状态**（`SetState`/`Reset`/过渡提交进入新状态时清空）。因此 AND 组合里别的条件当帧不满足时
    **事件不会丢**（下一帧仍可命中）；同一剪辑重新起播会作废它上一轮的"结束/循环/命名"标记。
    实现见 `AnimationEventLatch`（按**剪辑名分桶**，所以"前置/当前"指向不同剪辑时互不串味）+
    `AnimationEventContext`；写入方是 `AnimationStateMachineComponent`（只订阅 `Animator.Player`，
    **不订阅淡出播放器**，否则会把出场剪辑的事件误判成当前的）。
- 组合逻辑：`AnimationTransition.Logic`（`AnimationLogicMode.All` = AND 默认 / `Any` = OR 短路）；
  **条件为空 = 无条件**（恒成立）。事件条件与参数条件可混排（AND/OR 同一套）。
- 过渡：`AnimationTransition`（时长 / 退出时间 / 允许自身过渡 / 优先级 = 列表顺序）。
- **AutoEvaluate**（`AnimationStateMachineComponent`，默认 true）：关掉后不再每帧检索过渡条件，
  切换完全交给脚本（条件仍作为数据保留）——即"状态机只负责数据，切换时机由脚本决定"；
  此时事件锁存仍在累积（订阅独立于求值），只是没有过渡去消费它。
- 资产：`.asm`（`StateMachineAssetIO`，**v4**）：
  - v4：参数类型新增 `String` / `Vector2~4`（默认值走 `defaultString` / `defaultVector` 数组）；
    条件新增 `kind: "Trigger"`（触发器条件，只带 `param`）。
  - v3：条件新增 `kind: "AnimationEvent"` + `scope` / `event`（+ 命名事件的 `eventName`）——事件条件**不写 `param`**。
  - v2：`logic` + 条件 `valueType`/`value`；v1：缺字段自动回退。
  - ⇒ **v1/v2/v3 零迁移**（缺 `kind` = 参数条件；参数表文本格式也向后兼容）。
  - ★ 装载期诊断（都是"运行期永远不会命中"级别的静默陷阱，故显式告警）：条件引用未声明参数 /
    触发器条件引用非 trigger 变量 / trigger 变量被写成普通比较 / 命名事件条件缺 `eventName`。
  - 编辑器布局坐标走 `layout` 外挂段，**不污染运行时类型**。
- **参数表文本格式**（编辑器 transport，`.asm` 之外的第二套写法）：每行 `名字: 类型 = 默认值`，
  类型 `float / int / bool / trigger / string / vector2 / vector3 / vector4`，
  向量默认值写 `1,2` / `1,2,3` / `1,2,3,4`，触发器不写默认值 ⇒ `FormatParameters`/`ParseParameters` 互逆。
- 存档：当前状态名 + 参数黑板 + 过渡进度（**不存状态图，也不存过渡/条件**）。

```csharp
// 节点上挂状态机组件；宿主优先用同节点 Animator（.anim），否则用实现 IAnimationClipHost 的组件（如 SkeletonRenderer）
stateMachine.SetFloat("speed", 3.2f);
stateMachine.SetBool("grounded", true);
stateMachine.SetString("mood", "run");
stateMachine.SetVector2("dir", 1f, 0f);

// 事件条件（也可直接在编辑器里选，见 docs/15-editor.md）
var tr = new AnimationTransition("Jump", "Idle", 0.2f);
tr.Conditions.Add(AnimationCondition.ForEvent(
    AnimationEventScope.SourceState, AnimationBuiltinEvent.ClipFinished));      // 前置动画播完
tr.Conditions.Add(AnimationCondition.ForNamedEvent(
    AnimationEventScope.SourceState, "AttackEnd"));                             // 剪辑里的命名事件

// 脚本侧：门面只暴露基元/string（脚本程序集白名单约束）
Animator?.SetFloat("speed", 3.2f);
Animator?.SetState("Run", 0.15f);   // 直接切（带交叉淡化），不走条件
```

## 属性轨道（`tracks`）与剪辑切换的语义

`.anim` 的 `tracks`（`sprite.position` / `transform.scale` / `sprite.tint` …）由 **`Animator` 统一掌控时间**：
它在节点上取唯一的 `TrackPlayer`，把当前剪辑的轨道绑上去，然后每帧 `Seek(_player.CurrentTime)`
（**只 Seek 绝不 Play** —— 否则会形成第二时间轴 + 双重 TimeScale 缩放）。

- ★ **换剪辑必须解绑旧轨**：`Play` / `Play(name,time)` / `CrossFade`（含淡化分支）/ `Restart` 都会
  `ClearTracks()`，随后由下一次 `Update` 的 `EnsureTracksBound()` 重新绑定（新剪辑无轨道 ⇒ 清空）。
  否则 `Update` 会拿**新剪辑的时间**继续 Seek 旧绑定：新剪辑若是 `Loop`，时间每轮回 0，
  旧轨道就被反复扫一遍 —— 实测现象是"落地轨道在切到 Idle 后还在上下插值"（`Land` 轨道在 Idle 里复活）。
  `Update` 的重绑条件只看 `!_tracksBound`（**不能**再附带 `CurrentClip.Tracks.Count > 0`，
  否则切到无轨道剪辑时既不重绑也不解绑 ⇒ 旧绑定残留）。
- ★ **轨道不参与交叉淡化**（引擎只混帧，不混轨道）⇒ 过渡一开始旧轨就停用。
  因此**写轨道的规矩是"末尾回到静止值"**（如落地轨道 `0 → 15 → 0`）；否则切剪辑时属性会停在中间值。
  需要"轨道跑完再切"就用 `ExitTime = 1`（等待退出时间）或 `ClipFinished` / `NamedClipEvent` 条件。
- 轨道回绕按各自的 `wrapMode`（`Clamp` 定格 / `Loop` 循环 / `PingPong` 往复）；
  `TrackPlayer.Seek` 会把时间原样交给轨道，归一到 `[0, duration]` 由轨道内部完成。

## 配方：动画事件驱动游戏逻辑（"起跳动画播完才施力"这类需求）

需求形态：**按键只是切动画，真正的物理/游戏效果要等到动画的某一刻**（起跳施力、攻击判定、脚步音效、
特效挂点…）。引擎给的答案是**两条通路配合**，别用轮询物理量去凑：

1. **施力时机** → `.anim` 的**动画事件**（帧精确、动画师可拖标记微调，不用改代码）：
   - 编辑器：打开剪辑 → 「事件」标签页 → 「添加事件」→ 方法下拉选目标方法（**脚本类的 `[EventCallback]` 方法
     会自动出现在下拉里**，见 `ScriptEventMethodReflection.GetEventMethods`：脚本程序集 + 组件注册表两路来源）。
   - 方法要 `[EventCallback]` + `public` 实例 + 0/1 参（`int/float/string/Node/AnimationEvent`）。
   - 运行期派发链：`AnimationPlayer.EventTriggered` → `AnimationEventDispatcher`（场景装配时自动挂到 Animator）
     → 在**同一节点**上先找组件、再找 `ScriptComponent` 上的脚本实例（热重载安全）→ 反射调用。
   - ⚠ **事件时间必须 < 剪辑时长**：正向触发区间是 `[from, to)`，`time` 恰好等于时长的**永远不会触发**
     （编辑器「添加事件」落在"所选帧的起点"，所以天然安全）。
2. **状态切换时机** → 过渡条件用**动画事件条件**（`ClipFinished` / `NamedClipEvent`），
   **不要**用 `IsGround` / `VelocityY` 之类"施力之后才会变"的物理量：施力前它们恒不成立，
   状态机会卡在源状态（`ClampForever` 剪辑就定在最后一帧）；施力后接触点还要 1~2 帧才解算，切换会滞后。
   - `NamedClipEvent`（同一个事件名）能让"施力"和"切状态"落在同一帧，语义最确定；
   - 事件**锁存到被消费**，所以即使过渡上还挂着「等待退出时间」把切换推迟到剪辑末尾，事件也不会丢。

```csharp
// 脚本侧：只切动画，不施力
if (_jumpPressed && _isGround && !_jumpPending) { _jumpPending = true; _stateMachine?.SetTrigger("Jump"); }

// 剪辑事件 @0.44s（时长 0.45s）触发它
[EventCallback(Label = "起跳施力")]
public void ApplyJumpImpulse() { _body!.LinearVelocity = new Vector2(_body.LinearVelocity.X, -JumpSpeed); }
```

## Tween（属性动画）


```csharp
var t = Tween.To(() => 0f, v => { /* 目标属性 */ }, target: 1f, duration: 1f, EaseType.SineInOut);
t.Update(dt);
```

- `TweenComponent`：驱动组件；`Easing.Evaluate(ease, t)` 缓动函数；`TweenLoopMode`。
- **活动 Tween 不存档**（由代码重建）——存档只持久化 `TweenComponent.Enabled`。
- **瞬态边界**：每次 `Play/Restart` 都重新读取 getter 作为起点（复用一个 Tween 时不会沿用
  第一次的旧起点）；`Duration=0` 首帧直达终点并 `Completed`；`Delay` 期间不写值，
  溢出时间计入首帧；`RepeatCount=-1` 无限循环、`0` 等同 None、`N>0` 共播 N+1 次。

## TrackPlayer（轨道播放）

- 轨道：`Track<T>` / `EventTrack` / `TrackEvent`、`TrackWrapMode`；
  `TrackExtensions` 方便 API；`Keyframe<T>`、`Track<T>` 生成插值（`ILerp<T>` /
  `Lerpers`）。
- 存档：轨道名 + 当前时间 + 播放状态。

## 计时器事件回调（`[TimerEventCallback]`）：第二条事件通道

动画事件那条通道的形参白名单是 **0/1 个参数**，装不下 .NET 事件处理器形状；
`Timer.Tick` 又要给回调 `TickEventArgs`（动画事件提供不了）。因此计时器走**独立通道**：

| | 动画事件 | 计时器 Tick |
|---|---|---|
| 特性 | `[EventCallback]` | `[TimerEventCallback]` |
| 签名 | `public` 实例 + 0/1 参（int/float/string/Node/AnimationEvent） | **固定** `void(object? sender, TickEventArgs e)` |
| 访问修饰符 | 必须 `public` | **不限**（`public`/`private`/`protected`/`internal` 均可，标注即意图） |
| 绑定处 | `.anim` 剪辑的事件表 | Timer 组件的 `TickCallback`（检查器下拉，存方法名） |
| 派发器 | `AnimationEventDispatcher` | `TimerEventDispatcher`（`SceneTimerBinder` 装配时挂载） |
| 触发时机 | 播放到事件时间点 | 到达 `Interval`（帧 / 毫秒） |

- **用法**：脚本类或组件方法上标 `[TimerEventCallback(Label=…, Description=…)]`，
  再在节点上 Timer（FrameTimer / SecondTimer）的检查器里把「Tick 回调方法」选成它。
  **空 = 不派发**（opt-in，旧场景零行为变化）。
  ⚠ **方法必须写在 `ScriptBehaviour` 派生类里**（清单只收这类），并挂在与 Timer **相同的节点**上。
- **sender = 触发事件的计时器实例**（可强转回 `SecondTimer` / `FrameTimer` 读 `Progress`、`Interval`）；
  `e` 带 `TickCount`（第几次）/ `Overshoot`（溢出量）/ `Delta`（实际间隔）。
- **派发链**：`Timer.Tick` → `TimerEventDispatcher`（`ConditionalWeakTable` 幂等订阅，告警按方法名去重）
  → 在**同一节点**上先找组件、再找脚本实例（**每次触发重新解析**，热重载安全）。
  编辑态（`EditorScene`）不绑 —— 与「编辑模式不做物理求解」同一约定，只有 Play / 运行时场景挂派发器。
- **规则单一来源**：签名判定在 `Components.TimerEventCallbackReflection`（与 `TickEventArgs` 同程序集）；
  清单收集 / 节点查找 / 参数物化在 `SceneAssets.ScriptEventMethodReflection`（Timer 用 `ScriptEventArgumentKind.TimerTick`）。
  两条通道**天然隔离**：动画清单只认 `[EventCallback]`，Timer 清单只认 `[TimerEventCallback]`。
- ⚠ 找不到方法时**只首次告警**并静默（高频计时器不刷屏）；检查器会把不在清单里的值**标红**显示原值，不改写文档。

```csharp
using StoneEngine.Components;

public class MobSpawner : ScriptBehaviour
{
    [TimerEventCallback(Label = "刷怪", Description = "每次 Tick 生成一只，满 10 次自停")]
    public void OnSpawnTick(object? sender, TickEventArgs e)
    {
        SpawnOne();
        if (e.TickCount >= 10 && sender is SecondTimer timer) timer.Stop();
    }
}
```

验证：`tools/StoneEngine.ConsoleVerify` 的 **TIMERCALLBACK** 段（31 条断言，含签名正反例、
双向通道隔离、端到端派发与 sender/e 注入、编辑器预览文本三态）。

## 与存档字段速查

| 组件 | 存 | 不存 |
|---|---|---|
| Animator | CurrentClipName / 进度 / Loop | Clips |
| StateMachine | 当前状态名 / 黑板 / 过渡进度 | 状态图 |
| TweenComponent | Enabled | 活动 Tween |
| TrackPlayer | 轨道名 / 当前时间 / 播放状态 | 轨道数据 |

验证入口：`tools/StoneEngine.ConsoleVerify` 的动画/状态机断言、编辑器自检，以及 `Scaffold verify-save` 的状态机/组件往返。历史模板中的 `StateMachineDemoScene` 当前检出未包含。
