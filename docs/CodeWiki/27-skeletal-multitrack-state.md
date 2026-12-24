# 27. 多轨骨骼动画状态机与混合语义（P2-C2，v1 契约冻结）

> 状态：**P2-C2 契约冻结（task-29，editor-save）**。实现：`src/Engine/StoneEngine.Skeletal/Animating/SkeletalAnimationState.cs`、`SkeletonTrackEntry.cs`、`Data/SkeletonTimeline.cs`、`Data/ExtendedTimelines.cs`。
> 本契约覆盖 task-29 的全部要求；实现/测试/审计以本文为准。凡与 Spine 4.x 原生语义不同处均在 §10 明示；不声称逐比特兼容 Spine。

## 1. 公开 API（最终签名）

```csharp
public enum MixBlend { Setup = 0, First = 1, Replace = 2, Add = 3 }   // Multiply 留 P3（未实现，传非法枚举值不抛，按 Replace? 见 §10：实际按 Replace 处理会文档说明）
public sealed class SkeletalAnimationState
{
    public const int MaxTracks = 16;                // 合法 trackIndex = 0..15
    public SkeletonTrackEntry? Current { get; }      // = GetCurrent(0)
    public SkeletonTrackEntry? Next { get; }         // = GetNext(0)
    public string? CurrentAnimationName { get; }     // = Current?.AnimationName
    public float TimeScale { get; set; } = 1f;       // state 级速率；对全部轨生效
    public SkeletonEventQueue Events { get; }

    // 旧 P1 0 号轨 API（源码兼容；新增末尾可选 mixDuration=0）
    public SkeletonTrackEntry SetAnimation(string name, bool loop = true, float mixDuration = 0f);
    public SkeletonTrackEntry Play(string name, bool loop = true, float mixDuration = 0f);
    public SkeletonTrackEntry AddAnimation(string name, float delay = 0f, bool loop = true, float mixDuration = 0f);
    public SkeletonTrackEntry AddEmptyAnimation(float delay = 0f);                       // 0 号轨，mix=0，P1 兼容
    public void ClearTrack(); public void Seek(double time);                             // = track 0 别名

    // 多轨 API
    public SkeletonTrackEntry SetAnimation(int trackIndex, string name, bool loop = true, float mixDuration = 0f);
    public SkeletonTrackEntry Play(int trackIndex, string name, bool loop = true, float mixDuration = 0f);   // = SetAnimation(int,..)
    public SkeletonTrackEntry AddAnimation(int trackIndex, string name, float delay = 0f, bool loop = true, float mixDuration = 0f);
    public SkeletonTrackEntry SetEmptyAnimation(int trackIndex, float mixDuration = 0f);   // 立即把该轨置为空条目（可淡出）
    public SkeletonTrackEntry AddEmptyAnimation(int trackIndex, float delay = 0f, float mixDuration = 0f);
    public SkeletonTrackEntry? GetCurrent(int trackIndex);                               // 非法 index → null
    public SkeletonTrackEntry? GetNext(int trackIndex);                                  // 非法 index → null
    public void ClearTrack(int trackIndex);
    public void ClearTracks();                                                           // 全部轨 + Events
    public void Seek(int trackIndex, double time);
    public void Update(double dt);                                                       // 推进全部轨并收集事件
    public void Apply(Skeleton skeleton);                                                // 只写姿态，不发事件
}
```

- `SetAnimation`/`Play`/`SetEmptyAnimation` 会：清空该轨 `Next` 队列、**清空全局 `Events` 队列**（P1 行为，`_eventsClear`）；其他轨的 current/queue 不动。`AddAnimation`/`AddEmptyAnimation` 不清 `Events`。
- `SetAnimation` 返回新 current 条目（新 entry 的 `MixingFrom` 指向旧 current，见 §4/§5）。`AddAnimation` 返回新条目（可能立即成 current，也可能入队）。
- 没有 `SetEmptyAnimation(float)` / `AddEmptyAnimation(int, ...)` 之外的隐式重载；track0 用 `SetEmptyAnimation(0, mix)` / `AddEmptyAnimation(0, delay, mix)`。旧 `AddEmptyAnimation(float delay=0f)` 保留。

### 1.1 `SkeletonTrackEntry` 字段

| 成员 | 类型/默认 | 语义 |
|---|---|---|
| `Animation` / `AnimationName` / `TrackIndex` / `Loop` / `Delay` | P1 原样 | P1 保留 |
| `DelayRemaining`(internal) / `TrackTime` / `TimeScale` (默认1) / `IsComplete` / `IsEmpty` / `LastEventTime` / `Duration` / `LocalTime` | P1 原样 | `LocalTime`：loop 取模 [0,d)；once 夹到 [0,d]；空=0 |
| `Alpha` | float，默认 1 | 目标 alpha；使用时 clamp 到 [0,1]（非有限值按 0）。实际贡献见 `EffectiveAlpha` |
| `MixDuration` | float，默认 0 | 入场/退场混合时长（秒）；≤0/NaN/∞ 归一化为 0 |
| `MixTime` | float，默认 0 | 自本次混合开始已推进的时长；`Update` 推进并封顶 `MixDuration`；公开可写（测试可设） |
| `MixBlend Blend` | 默认 `Replace` | 本轨当前条目的混合模式；**整轨以 current 的 Blend 为准**（mixingFrom 自己的 Blend 不参与，§10） |
| `MixingFrom` | `SkeletonTrackEntry?`，默认 null，`internal set` | 混合来源（旧 current）。仅 state 维护。链：current → MixingFrom → … → null（深度上限 32，防御） |
| `EventThreshold` / `AttachmentThreshold` / `DrawOrderThreshold` / `AlphaAttachmentThreshold` | float，默认 0 | 见 §7 |
| `EffectiveAlpha` | float，默认 1，`internal set` | `Update` 末/`Apply` 时由 state 刷新：`clamp(Alpha) * w`（§3）；阈值比较一律用它 |

## 2. 轨道、非法参数与边界

- 合法 `trackIndex` ∈ **[0, 16)**（`MaxTracks=16`，固定 16 个槽；不自动扩轨）。槽按需惰性分配；**稀疏合法**（用 track 5、1–4 空着没问题，空轨 = current/queue 均 null）。
- `GetCurrent/GetNext`：非法 index（<0 或 ≥16）→ **返回 null**（不抛）。
- 其他带 `int trackIndex` 的 API（`SetAnimation(int,..)`/`Play(int,..)`/`AddAnimation(int,..)`/`SetEmptyAnimation`/`AddEmptyAnimation(int,..)`/`Seek(int,..)`/`ClearTrack(int)`）：**`trackIndex < 0 || >= MaxTracks` → `ArgumentOutOfRangeException("trackIndex")`**。
- 未知动画名 → `KeyNotFoundException`（P1）；`name == null` → `ArgumentNullException`（P1）。
- `delay` / `mixDuration`：<0、NaN、∞ → **归一化为 0**。
- `TimeScale`（state 或 entry）：≤0、NaN、∞ → 该层**时间冻结**（不推进、不产生事件）；`Update(dt)` 中 dt≤0/NaN/∞ → 直接 no-op。
- `time`（Seek）：NaN/∞ → no-op；<0 → 夹到 0。
- `Alpha`：使用前 clamp 到 [0,1]（NaN/∞ → 0）。阈值按原值比较（NaN 阈值 → 比较恒 false → 抑制）。
- `Apply(null)` → `ArgumentNullException`（P1）。
- `Update/Apply` 可重复调用；`Apply` 不在任何 track 上推进时间。

## 3. 混合权重与有效 alpha（冻结公式）

对某轨的 current 沿 `MixingFrom` 取链：`e0`（最旧）→ … → `en`（= current）。

```text
m(E) = 1                                            若 E.MixingFrom == null 或 E.MixDuration <= 0
     = clamp(E.MixTime / E.MixDuration, 0, 1)       否则
// 从最新向最旧：
prod = 1
for i = n .. 0:  w[i] = m(e[i]) * prod;  prod *= (1 - m(e[i]));
// 等价：w(en)=m(en)；w(ei)=m(ei) * Π_{j=i+1..n}(1 - m(ej))
Σ w[i] = 1（因最旧 e0 的 MixingFrom==null ⇒ m(e0)=1）
EffectiveAlpha(E) = clamp(E.Alpha, 0, 1) * w(E)   ∈ [0,1]
```

- 无 `MixingFrom` 的单条目：`w=1`，`EffectiveAlpha = clamp(Alpha)`。
- 入场中新条目：`EffectiveAlpha = clamp(Alpha) * MixTime/MixDuration`（t=0 → 0，t≥MixDuration → clamp(Alpha)）。
- 出场旧条目：`EffectiveAlpha = clamp(Alpha) * (1 − 新条目 mix)`（两段链）。
- `state` 在**每次 Update 完成所有时间推进后**、以及**每次 Apply 开头**重算链上所有条目的 `EffectiveAlpha`；事件阈值比较使用 Update 推进后的帧末值（§5.3）。
- `MixingFrom` 链上的旧条目**自己的 Blend 不参与**；整轨按 current `Blend` 组合（§6）。

## 4. 交叉淡化与队列（Update 时间语义）

- `SetAnimation(track, name, loop, mixDuration>0)` 且该轨已有 `old = current`：新 entry `current`，`current.MixingFrom = old`，`current.MixTime = 0`，`current.MixDuration = mixDuration`。`old` 保留原 `TrackTime`/`Loop`/`TimeScale`/`IsComplete`，不移除。
- `mixDuration <= 0` 或轨道原无 current → 不建立 `MixingFrom`。
- 交叉淡化期间：新 current 按自己的 `TrackTime` 推进；旧条目（链上）**继续按自己的 `TrackTime`/`TimeScale`/`Loop` 推进**；两者的 `MixTime` 各自随有效推进推进（旧条目若自己也有 MixingFrom）。
- 结束：当前条目的 `MixTime >= MixDuration`（即 m=1）→ `current.MixingFrom = null`（整条旧链丢弃）。**自该帧起**旧条目不再推进、不再收事件、不再影响姿态。
- 线性性：两段链且 Alpha=1 时，`t=0` 姿态 = 旧目标，`t=MixDuration` 姿态 = 新目标；两者都覆盖的通道在中间为 `(1−m)·旧目标 + m·新目标`（旋转走最短弧，见 §6.1）；仅旧覆盖的通道为 `(1−m)·旧目标 + m·P0`；仅新覆盖为 `(1−m)·P0 + m·新目标`；空目标（退场）等价于 `P0`（track0 的 P0=setup）。
- 队列 `AddAnimation(track, name, delay, loop, mixDuration)`：
  - 该轨无 current，或（`current.IsComplete && Next==null && current.Animation != null`）→ 立即成为 current（若旧 current 存在且 mixDuration>0，旧 current 成为 `MixingFrom`；否则无）。
  - 否则入队。前一条完成时（同帧）：前一条先**结束自己的入场混合**（`MixTime=MixDuration; MixingFrom=null`），然后出队条目成为 current；若其 `MixDuration>0` 且前一条非空 → `next.MixingFrom = 前一条`，`next.MixTime=0`；重置 `TrackTime=0, LastEventTime=-1, IsComplete=false`；`DelayRemaining` 保持（从创建起未消耗，先等 delay；**delay 期间不推进 MixTime/混合**，旧条目也暂停）；剩余时间继续按 P1 规则消耗 delay/推进。
  - 队列里的条目 `Blend/Alpha/阈值` 在成为 current 前可修改，出队后沿用同一对象。
  - `AddEmptyAnimation(track, delay, mixDuration)` 同理；空条目的 `MixDuration` 决定退场淡出时长。
- **空动画**：`SetEmptyAnimation(track, mixDuration)` → 清该轨队列，current = 空条目；若旧 current 存在且 mixDuration>0 → `空.MixingFrom = old`，`空.MixTime=0`，`空.MixDuration=mixDuration`。空条目 `Animation==null`、`Loop=false`、`Alpha=1`、`Blend=Replace`。
  - 空条目推进：先等 `DelayRemaining`（如有）；若 `MixingFrom != null && MixDuration>0 && MixTime<MixDuration` → 用同 once 的方式推进 `MixTime`（受 entry.TimeScale；`remaining` 按比例扣减，到 MixDuration 后剩余时间继续），期间不产生事件；`MixTime>=MixDuration` 或没有 MixingFrom → `IsComplete=true; MixingFrom=null`，然后（同 P1）若有 Next 则出队继续，否则停在该空条目。**到点判定带 1e-7 秒容差**（`remaining + 1e-7 >= needState` 即视为到点；吸收 float `MixTime/MixDuration` 的残差，例如 `.4f−.2f≈.200000003` 在第二次 `Update(.2)` 当帧完成）。
  - 空条目退场：旧条目按权重 1−m 淡出到 `P0`（track0 的 P0=setup）；`SetEmptyAnimation(0,mix)` 结束或 `Apply` 时结果 = setup。`Apply` 遇 current 为空且无 MixingFrom → 无 timelines（比 P1 多了 P0 已被 setup 重置一次，结果同 P1）。
- **完成（once 到 duration）**：`IsComplete=true`；先强制结束自己的入场混合（`MixTime=MixDuration; MixingFrom=null`），所以完成帧的姿态是纯新目标末帧；若同帧存在队列 → 出队并继续用剩余时间（P1 行为）；无队列 → 保留已完成条目（渲染停末帧，P1）。
- **多轨独立**：每条轨的 `TrackTime/MixTime/队列/完成/循环` 独立；`state.TimeScale` 统一乘到每条轨的 dt；各 entry 再乘自己的 `TimeScale`。`Update` 按 trackIndex **升序**处理（影响事件入队顺序）。

### 4.1 事件

- 事件时间轴只在 `Update` 中按 P1 区间语义收集：`(lastAbsolute, newAbsolute]`；首帧 `LastEventTime=-1` 使 t=0 也触发；t=duration 触发；loop 跨圈逐圈补发；Seek 重置上界不补历史；`TimeScale=0` 不推进不发。**完全沿用 P1 实现**。
- 多轨：所有轨（含 mixingFrom 链上仍存活的旧条目）都照常收集 → 入同一个 `Events`。顺序：**track 升序；同轨内按本帧推进顺序**（先旧链条目（从最旧到最新）后 current/后继条目；同一条目按时间）。
- 阈值：对每个被收集事件的条目 E，**若 `E.EffectiveAlpha >= E.EventThreshold` 则入队，否则丢弃**（有效 alpha<阈值不发；相等发；默认 0 全部发）。比较用**本帧推进结束后的** `EffectiveAlpha`（帧末值）。
- 本帧混合完成（m=1 → 旧链已丢弃）时，旧条目该帧区间**不入队**（它已不在链上）。
- **P1 兼容例外（queue mix=0）**：队列接替且后继 `MixDuration<=0` 时，被接替的上一 current 不在 `MixingFrom` 链上，但其**本帧完成区间**（含 `t=duration` 事件）仍按 P1 入队；其 `EffectiveAlpha` 取 `clamp(Alpha)`（无混合权重）。自下一帧起它不再推进、不再发事件。`AddEmptyAnimation(track, delay, mixDuration<=0)` 同此路径。若后继 `MixDuration>0`，上一 current 作为 `MixingFrom` 留在链上，照常按权重/阈值过滤（m=1 当帧丢弃）。
- 事件 `Time` 字段仍为事件在动画内的本地关键帧时间（P1）。

## 5. Apply 语义（姿态合成）

- `Apply(skeleton)`：先 `skeleton.SetToSetupPose()` **一次**（track0 的 P0 即 setup）；再按 **trackIndex 升序** 逐轨应用：track0 → track1 → … → track15。高轨叠加/覆盖在低轨结果之上（每轨的 P0 = 应用该轨前骨架的当前值）。
- 每轨：按 current 的 `Blend` 组合整轨（旧 mixingFrom 条目的 Blend 被忽略）。链只有 1 个条目（无 MixingFrom，含空条目）时逐 timeline 调 `ApplyBlended(skeleton, LocalTime, EffectiveAlpha, Blend)`；链更长时按 §5.2 的覆盖权重公式（同一数学，见 §5.1 的单条目特例）。
- 事件不因 Apply 触发；Apply 不推进时间；Apply 会刷新 EffectiveAlpha。
- `MixBlend` 逐通道：

### 5.1 单条目（无 MixingFrom）——逐 timeline

令 `a = EffectiveAlpha = clamp(Alpha)`，`T` = 该 timeline 在 `LocalTime` 处的目标值，`P0` = 应用前当前值，`S` = setup 值。

| Blend | 结果（数值通道） | 说明 |
|---|---|---|
| `Replace` | `P0 + a·(T − P0)`（等价 `lerp(P0,T,a)`） | 旋转走最短弧：`T + (1−a)·ShortestDelta(T→P0)` |
| `Setup` | `S + a·(T − S)` | 忽略 P0，从 setup 出发；a=1 → T，a=0 → S |
| `Add` | `P0 + a·Δ`，Δ 见 §5.3 | 叠加；a=1 → P0+Δ |
| `First` | `T`（**忽略 a**） | 直接写目标；用于完全接管 |

### 5.2 混合链（≥2 条目，current 的 Blend 决定整轨）

对某通道，设链上**覆盖**该通道的条目集合为 C（按最旧→最新），`a_i = EffectiveAlpha_i`，`anchor` = C 中最新条目的目标 `T_anchor`，`Σa = Σ_{i∈C} a_i`（≤1）。

| Blend | 结果 |
|---|---|
| `Replace` | `anchor + Σ_{i∈C, i≠anchor} a_i·Δ(anchor→T_i) + (1−Σa)·Δ(anchor→P0)` |
| `Setup` | 同上，把 `P0` 换成 `S`：`anchor + Σ_{i∈C,i≠anchor} a_i·Δ(anchor→T_i) + (1−Σa)·Δ(anchor→S)` |
| `Add` | `P0 + Σ_{i∈C} a_i·Δ_setup_i`（Δ_setup 见 §5.3；与 anchor 无关） |
| `First` | `T_anchor`（最新覆盖条目的目标；忽略 a/P0） |

`Δ`：除旋转外 = `to − from`；旋转 = `ShortestDelta(from→to) = wrap(to − from)` 到 `(−π, π]`。
- 当两段链、Alpha=1、`a_old=1−m`、`a_new=m`、两都覆盖：`anchor=T_new`，`= T_new + (1−m)·ShortestDelta(T_new→T_old)` = 从旧到新的最短弧线性混合；t=0 → T_old，t=1 → T_new，半程 = 平均角。
- 仅旧覆盖：`anchor=T_old`，`= T_old + (1−(1−m))·Δ(T_old→P0)` = `(1−m)T_old + m·P0`；仅新：`(1−m)P0 + m·T_new`。
- 无任何覆盖 → 该通道保持 P0。

### 5.3 各通道的目标与 Add 的 setup 相对增量

| 通道组 | 目标 T | setup S | Add 用 Δ_setup |
|---|---|---|---|
| Bone rotate / shearX / shearY | `S + raw` | `BoneData.*` | `raw` |
| Bone translateX / translateY | `S + raw` | `BoneData.X/Y` | `raw` |
| Bone scaleX / scaleY | `S * raw` | `BoneData.ScaleX/Y` | `S * (raw − 1)` |
| SlotColor rgba | 4 分量 0..1（绝对色） | `SlotData.Color/255` | `T−S` |
| SlotColor rgb | R,G,B 3 分量；A 不覆盖 | 同上的 RGB | `T−S`（仅 RGB） |
| SlotColor alpha | A 1 分量；RGB 不覆盖 | 同上的 A | `T−S` |
| Deform（slot,attachmentKey） | `EvaluateOffsets(time)`（2V；t<首帧=全 0） | 全 0 | `T`（相对零） |
| DrawOrder / Inherit / Attachment | 离散，不参与数值混合 | — | — |

- **颜色**：在 0..1 float 空间按 §5.1/§5.2 计算（Replace/Setup/Add 均逐分量），每分量 **clamp [0,1]**，最后统一转字节 `floor(v·255+0.5)`。未覆盖分量保持 P0（rgb 保留 alpha；alpha 保留 RGB）。Add：`P0 + Σ a_i·(T_i−S)` 再 clamp。
- **Deform**：对 `(SlotIndex, AttachmentKey)` 的整个 2V 数组逐分量做 §5.1/§5.2（Replace 的 P0 = 当前 `skeleton.GetDeformOffsets(...)`，无则全 0；Setup 的 S = 全 0；Add = P0+Σa·T）。结果全 0 → `RemoveDeformOffsets`，否则 `SetDeformOffsets` 覆盖该 key 的整个数组。
- **Bone 覆盖粒度**：每个 (BoneIndex, BoneChannel) 一个通道（X/Y、ScaleX/Y、ShearX/Y 各独立）。**SlotColor 覆盖粒度**：按分量（rgba=R,G,B,A；rgb=R,G,B；alpha=A）。**Deform**：按 (slot,attachmentKey)。

### 5.4 离散通道（Attachment / Inherit / DrawOrder）

- 离散通道不插值、不受 Blend 影响；按链 **最旧→最新** 逐个检查阈值门，通过者执行其离散切换；**最后通过写者生效**；无人通过 → 保持 P0（低轨结果）。
- `AttachmentTimeline`：门 = `EffectiveAlpha > max(AttachmentThreshold, AlphaAttachmentThreshold)`；通过 → `slot.SetAttachment(EvaluateName(time, slot.Data.AttachmentName))`（t<首帧 → setup 附件名；否则最新 key 的 name；null=清空）。
- `InheritTimeline`：门 = `EffectiveAlpha > 0`（不消费四阈值）；通过 → `bone.Inherit = Evaluate(time, bone.Data.Inherit)`。
- `DrawOrderTimeline`：门 = `EffectiveAlpha > DrawOrderThreshold`；通过 → `skeleton.ApplyDrawOrderOffsets(offsets)`（P1 的偏移应用；offsets null/空=setup 序）。无人通过 → 保持 P0 的 drawOrder。
- 覆盖判定：仅当该条目拥有对应 slot/bone/（全局 drawOrder）的 timeline 时才参与该离散通道的选择。

## 6. 阈值表（四阈值）

| 阈值（每 entry） | 作用的 timeline | 规则（与 `EffectiveAlpha` 比较） | 默认 0 含义 |
|---|---|---|---|
| `EventThreshold` | 该 entry 的 EventTimeline 事件 | **发出 iff `EffectiveAlpha >= threshold`**（< 抑制；相等发） | 全发 |
| `AttachmentThreshold` | 该 entry 的 AttachmentTimeline | **应用 iff `EffectiveAlpha > max(AttachmentThreshold, AlphaAttachmentThreshold)`** | `eff>0` 时应用 |
| `AlphaAttachmentThreshold` | 同上（v1 无独立 alpha 附件类型；与 AttachmentThreshold 联合取大） | 同上 | `eff>0` 时应用 |
| `DrawOrderThreshold` | 该 entry 的 DrawOrderTimeline | **应用 iff `EffectiveAlpha > threshold`**（相等抑制） | `eff>0` 时应用 |

- 阈值**对所有 entry 各自生效**（current 与 mixingFrom 都用各自阈值 × 各自 EffectiveAlpha）；**不采用** Spine 的「from / 入场分角色」模型（§10 偏离）。
- 离散门先于 Blend；Blend 不改变离散选择。
- 典型用法：交叉淡化 A→B 时令 `B.AlphaAttachmentThreshold=0.5`（或 B.AttachmentThreshold=0.5）→ B 的附件切换在 B.EffectiveAlpha>0.5 后发生；`B.DrawOrderThreshold=0.5` 同理；`B.EventThreshold=0.5` → B 的事件在 m≥0.5 起才发；A 的对应阈值控制淡出期间 A 的离散/事件何时停止。
- 默认 0：标准播放（eff=1）全部生效；淡入起点（eff=0）离散不应用（保持旧/低轨结果）、事件仍按 `>=0` 发出。

## 7. Seek / ClearTrack / 事件队列

- `Seek(int trackIndex, double time)`：
  - 非法 track → `ArgumentOutOfRangeException`；current null 或 time NaN/∞ → **no-op**（不清 Events）；
  - current 为空条目 → `TrackTime=0; LastEventTime=0; DelayRemaining=0;` 返回（不强制清 Events，P1 一致）；
  - 非空：time<0→0；once 夹到 duration；loop 保留任意 ≥0；`TrackTime=time; LastEventTime=time; DelayRemaining=0; IsComplete = !Loop && time>=duration`；
  - **强制结束该 current 正在进行的入场混合**：`MixTime=MixDuration; MixingFrom=null`（旧链丢弃；Seek 后姿态为纯目标采样）；
  - `Events.Clear()`（P1：Seek 清空事件队列，不补历史事件）；不清 `Next` 队列。
- `Seek(double time)` = `Seek(0, time)`。
- `ClearTrack(int trackIndex)`：非法 track → `ArgumentOutOfRangeException`；清该轨 `Current`、`Next` 队列、并释放其 `MixingFrom` 链（置空）；**清空全局 `Events` 队列**（`Events.Clear()`，P1 兼容；即使清的是 track1，也清全局 Events——避免已清状态的事件继续派发；见 §10 偏离）。其他轨不动。之后 Apply：该轨无贡献；若全空则回到 setup（P1）。
- `ClearTrack()` = `ClearTrack(0)`；`ClearTracks()` = 清 0..15 全部轨（Current/Next/MixingFrom）+ `Events.Clear()`。
- `ClearTrack` 不触碰其他轨的 current/pending；`ClearTracks` 后 `Current/Next = null`。

## 8. 与 P1 的兼容性 / 回归约束

- 旧 API 签名与默认行为保持：`SetAnimation(name, loop)`、`Play(name, loop)`、`AddAnimation(name, delay, loop)`、`AddEmptyAnimation(delay)`、`ClearTrack()`、`ClearTracks()`、`Seek(time)`、`Current/Next/CurrentAnimationName`（track0）、`TimeScale`。
- 无跨轨、无 mix、Alpha=1、默认阈值时：单轨 `Update/Apply` 的数值/事件/Seek/循环边界与 P1 完全一致（旧 SKEL 断言必须原样 PASS）。
- `ClearTrack(nonzero)` 的旧占位行为（清全部）被本契约替换为「仅清该轨 + Events」；无 P1 测试依赖旧行为。
- `Events` 仍是同一 `SkeletonEventQueue`；`SkeletonRenderer` 无需改动即可多轨（可选：把 `CrossFade(name,duration)` 改为 `SetAnimation(animationName, loop:true, mixDuration:duration)` / `AnimationState.SetAnimation(animationName, true, duration)`）。

### 8.1 给 `SkeletonRenderer.CrossFade` 的接线

`SkeletonRenderer.CrossFade(string animationName, float duration = 0f)` 只需改为：

```csharp
public SkeletonTrackEntry? CrossFade(string animationName, float duration = 0f)
{
    if (AnimationState == null) return null;
    if (string.IsNullOrWhiteSpace(animationName) || Data == null || !Data.TryGetAnimation(animationName, out _))
    { DebugLog.Warn($"[Skeletal] CrossFade 失败：动画《{animationName}》不存在。"); return null; }
    SkeletonTrackEntry entry = AnimationState.SetAnimation(animationName, loop: true, mixDuration: duration);
    ApplyPose();   // 立刻按 MixTime=0 采样（姿态=旧）
    return entry;
}
```

（`Play`/`SetAnimation` 也可传 `mixDuration`：`AnimationState.SetAnimation(name, loop, mixDuration)`。多轨可经 `SkeletonRenderer.AnimationState.SetAnimation(trackIndex, name, loop, mixDuration)` 直接使用。）

## 9. 最小算例（A→B）

- 两骨 root/arm；A：arm.rotate 0→90° over 1s（linear）；B：arm.rotate 90→180° over 1s（linear），同轨 track0；`SetAnimation(0,"B",true,0.2f)` 于 A 的 TrackTime=0.5s（A 目标 45°）时调用。
  - 交叉淡化期间：B.TrackTime 0→0.2；A.TrackTime 0.5→0.7（A 目标 45→63°）；m=B.MixTime/0.2。
  - 结束时姿态：`T_B + (1−m)·Δ(T_B→T_A)`；m=0 → T_A(45°)、m=0.5 → 平均（约 54° 等最短弧线性）、m=1 → T_B(72°→ etc)、之后纯 B；旧 A 不再推进/发事件。
- overlay：track0 播 A（Replace, Alpha=1）；track1 取 C（`entry.Blend = MixBlend.Add`，C 动画 arm.rotate 常量 +10°、arm.translateX +5、arm.scaleX 1.1）。
  - Apply 后：track0 给出 P0；track1 Add：rotate = P0.rot + 10°·a；translateX = P0.x + 5·a；scaleX = P0.scaleX + S.scaleX·(1.1−1)·a（S=setup=1 → +0.1·a）。
- 阈值 ±ε：B.Alpha=.5、B.EventThreshold=.6，B 事件被抑制；改 .4 → 发出。B.AlphaAttachmentThreshold=.5、B.Alpha=.5 → 离散被抑制（相等不应用）；.51 → 应用。

## 10. 与 Spine 4.x 的差异 / 未实现（明确记录）

- `MixBlend.Multiply` 未实现（留 P3）；非法/未定义枚举值按 `Replace` 处理（switch 默认分支）。
- 阈值不采用 Spine 的 from/current 分角色模型（`eventThreshold`/`mixAttachmentThreshold`/`mixDrawOrderThreshold` 仅作用 mixingFrom、`alphaAttachmentThreshold` 只作用入场）：本引擎全部按「各自 entry 的 EffectiveAlpha」统一判定（§6）。
- 混合链的 **Blend 取 current 的 Blend**（mixingFrom 的 Blend 不参与）；不实现 Spine 的 `alphaHold`/`interruptAlpha`/逐 timeline 的 First/Subsequent/Hold 分类。
- 旋转混合：两段链等于最短弧线性；多段链/缺省覆盖用 anchor 最短弧加权式（§5.2）。
- 无 `AlphaAttachmentThreshold` 对应的独立 alpha 附件类型（v1 无）；它在本引擎与 `AttachmentThreshold` 联合门控 AttachmentTimeline。
- 无 listeners / 动画完成回调 / `SkeletalStateData` 默认混合时长（留 P3）；`MixingFrom` 链深上限 32（超过时停止跟随更深层）。
- 无逐 Timeline 游标优化（当前采样为二分/线性扫描，P4 性能项）；`Apply` 不分配大数组？本契约不承诺 0 B/frame（性能目标归 P4 bench）。
- Seek 强制结束混合（不保留 MixingFrom）；ClearTrack(track) 清全局 Events；离散阈值用严格 `>`（与事件 `>=` 不同，已冻结）。
- `MixDuration` 大于当前动画剩余/总时长时：once 动画到达 duration 即强制结束自己的入场混合（不等待 MixTime 满）。

## 11. 评审对照点（task-30 / task-32 可引用的断言清单）

- 单轨 P1 回归：SKEL06–09、SKEL12 全部原样。
- overlay Replace/Add（track1）：上 §9；`GetCurrent(1)`/`Next`、独立轨道时间。
- 交叉淡化 A→B：t=0/半程/结束（旋转最短弧、translate、scale）；旧条目推进与停止；队列 AddAnimation 的 mixDuration；SetEmptyAnimation / AddEmptyAnimation 退场→setup。
- 阈值：Event（eff≥thr 发）、Attachment/AlphaAttachment（eff>max 应）、DrawOrder（eff>thr 应用）在 thr±ε 的抑制/生效；mixingFrom 侧同规则各自 EffectiveAlpha。
- 事件跨循环 + 多轨顺序（track 升序）；`Events` 清空语义；Seek 不补历史、清 MixingFrom、清 Events；ClearTrack(track) 保留其他轨但清全局 Events；非法 track/NaN 行为见 §2。

