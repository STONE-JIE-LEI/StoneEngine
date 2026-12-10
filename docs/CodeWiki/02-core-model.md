# 02. 核心模型：Node / Component / Scene

引擎实体模型是 **Node 树 + Component 组合**（非 ECS）：树组织空间与生命周期，
组件承载行为与渲染/物理/音频等能力。

## Node

- `Guid`：**不可变身份**。构造时生成；可用 `new Node(Guid)` 注入（供存档以旧 Guid
  重建节点，保证跨进程同身份）。`Node.Id` 为用户自定义 long（可理解/调试用）。
- 树操作：`AddChild/RemoveSelf/GetParent/GetChildren`；`GetPath()` 输出层级路径。
- 骨架身份：`Scene.SkeletonGuid(key)` 生成**稳定** Guid（内容由其父场景路径+key 派生），
  用于"代码建骨架、加载时按 Guid 匹配覆盖"的存档语义。

## Component

`Component` 组合到 Node；`Transform` 是 `[UniqueComponent, RequiredComponent]`（每个节点
必有且唯一，不继承 `Component`、只实现 `IComponent` —— 遍历组件时请用 `IComponent`
强转，勿假设是 `Component` 子类）。

**初始化时序自由（延迟队列）** —— 这是引擎对挂载顺序的核心保证：

```
AddComponent 时机               行为
────────────────────────────────────────────────────────
场景内 AddComponent（正向）     立即 LoadContent + Initialize + OnEnteredSceneOwner
挂场景前 AddComponent（反向）   入队 _pendingComponentInits；节点获得 OwnerScene 时统一补齐
```

- 排空点：①子树挂入场景树（`NotifySubtreeSceneOwnerAvailable` 递归）；
  ②`Node(Scene)` / `Node(Scene,Guid)` 构造器绑定场景后。
- `Component.LazyEnsureInitialized`：挂场景前读取 `Enabled` 等**不会**触发初始化
  （有 `OwnerScene == null` 护栏）；场景内读则正常补初始化。
- `SceneOwnerNotificationSent` 去重：防止子树挂入时 OnEnteredSceneOwner 重复触发
  （避免物理世界重复注册等）。

## Scene 生命周期

```
Initialize → LoadContent → Update/Draw（每帧）→ Exit
           ↖ 子场景级联：父场景先 DoInitialize/DoLoadContent，再子场景
```

- `SetState` 管理 `Entering → Active → Entered` 与鼠标可见性同步。
- 清屏色：`ScreenClearColor` 是 `Color?`（null=继承）；**显示用
  `Scene.EffectiveScreenClearColor`**（沿 VisibleSubScene 最深优先取色，全无则 Black）。
- **活动 ≠ 可见**：`ActiveSubScene` 是更新语义（谁在跑 Update）；**显示语义用
  `VisibleSubScene`/`IsParticipatingInDisplay`**（状态 ∈ Active/Frozen/Wait 都算参与
  显示）——凡驱动视觉的属性（清屏色、后处理强度等）都必须用显示语义，否则
  ESC 暂停递归冻结后，子场景会掉回父场景的黑色背景。
- 场景身份：`Scene.SaveIdentity`（默认类型全名，同类多实例须重写）。

## 对象池（Pooling）

- `IPoolable`：池化组件/节点复用。`Rent` 时走 Reset 路径（含清理
  `SceneOwnerNotificationSent`，重挂场景时重发 OnEnteredSceneOwner 重新注册外部系统）。
- **需存档的节点禁用池化**：池复用会重蹈 Guid 重复，破坏存档身份（见
  [13-save-system.md](13-save-system.md) 边界节）。

## 组件诊断

- `ReferenceEquals` 判定复用（加载后骨架组件实例不变）。
- 调试常用 `node.GetPath()`、`node.Transform.GetWorldPosition2D()`。

## 与存档的关系

加载 = 覆盖语义：场景代码建骨架（稳定 Guid）→ 存档按 Guid 匹配复用，缺失才新建。
详见 [13-save-system.md](13-save-system.md)。