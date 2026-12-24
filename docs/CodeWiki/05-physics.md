# 05. 物理系统

模块：`StoneEngine.Physics`。核心是 **Aether Physics2D 的引擎封装**：
`PhysicsController`（世界）+ `RigidBody2D`（1 Body + 1 Fixture 的镜像封装）+ 形状载体
（`BoxCollider2D` / `CircleCollider2D` / `PolygonCollider2D`，均为 `struct`）+ 射线（`RaycastHit2D`）。

## 接线

```csharp
Services.AddService(typeof(IPhysicsControllerInitializer), new PhysicsControllerInitializer());
```

不注册则 `PhysicsController.Instance` 仍可访问，但 RigidBody2D 组件**不做模拟**
（等价纯运动学，静态物体仍可被查询）。

## 引擎设置

编辑器「引擎设置 → 物理」可编辑：
`Enabled`、`Gravity`（像素/秒²）、`UpdateOrder`、`PixelsPerMeterValue`。
重力 setter 会同步更新当前所有场景的 Aether World；像素/米只在下一次预览/运行重建刚体时生效。

## 碰撞忽略与调试

- `Collision2DEventArgs.IgnoreCollision` 在 `CollisionEnter` / `CollisionStay` 均有效：
  设置后本帧不产生碰撞响应；需要持续穿透时在每次 Stay 中继续设置。
  长期不参与碰撞仍建议用 `Fixture.IsSensor` / CollisionFilter。
- 编辑器「视图 → 物理调试绘制」可叠加显示场景内全部 `RigidBody2D` 的
  Box/Circle/Polygon/Loop 镜像（选中节点橙色、其余青色，默认关闭）。

## 使用模式

```csharp
var rb = node.AddComponent<RigidBody2D>();
rb.WithCircle(14f)                     // 或 WithBox / WithPolygon
  .AsDynamic()                         // AsStatic / AsKinematic
  .ModifyFixedRotation(true)
  .SetCollisionLayers(CollisionCategory.Player, CollisionCategory.All);
rb.LinearDamping = 18f;
```

- **一个 `RigidBody2D` 固定只有 1 个形状 / 1 个 Fixture**（内部 1 Body + 1 Fixture，单一形状）；
  已有夹具时重复 `AddCollider(...)` 会抛 `InvalidOperationException`。
- `BoxCollider2D` / `CircleCollider2D` / `PolygonCollider2D` 是**只读数据载体 `struct`**
  （**不是 `Component`**，也不是 RigidBody2D 的从属组件）：它们只是 `AddCollider(...)` 的入参，
  作用是把形状参数回填到 `RigidBody2D` 的**镜像属性**上。Aether 没有公开的夹具销毁 API
  （只有 `World.Add/Remove(Body)`），所以"换形状"= **重建整个 Body**。
- 编辑期摆形状走**镜像属性**（`[SceneProperty]`）：`ColliderShape` + `BoxSize/BoxOffset` /
  `CircleRadius/CircleOffset` / `PolygonVertices/PolygonOffset`；写完后由
  `RigidBody2D.SyncColliderFromMirror()` 落到唯一 Fixture（属性 setter **只存值**，物理动作只在两处收口：
  ① `InitializePhysics()` 末尾，覆盖场景装载 / Play 重建 / 对象池预热；② `EditorApp.SetProperties`
  批量写完收口一次 —— 批量期间只登记，避免一次语义动作重建 N 次夹具并避免中途态告警）。
- 碰撞层常量：`CollisionCategory.Player / Default / All` 等（`[Flags]` 位掩码，可能存在同值别名）。
- 触发器语义：碰撞体 `IsSensor = true` + `OneWay` / `OneWayMinUpwardSpeed` 等。

## 编辑器：生成碰撞体（`[SceneAction]`）

`RigidBody2D.GenerateCollider()` 标了 `[SceneAction(Kind = OpenDialog)]`：检查器「操作」区块出现
「生成碰撞体」按钮（依赖同节点的 **Sprite 或 Text**；缺失时给灰字说明 + 一键补齐），点开
`src/Editor/StoneEngine.Editor/UI/ColliderGenerateDialog.cs` 的名义 modal 对话框。

- **来源**：`绘制尺寸`（最廉价，无需像素）/ `紧致矩形`（`SepaAtlasUtils.TrimOpaque` 裁到不透明包围盒）/
  `真实轮廓`（alpha 阈值 → **凸包** → RDP 抽稀 → 归一化；凸化是物理侧要求，凹形状需拆多个刚体）。
- **形状**：自动 / 矩形 / 圆形 / 多边形（`Auto` 判据：轮廓 ⇒ 多边形，尺寸类 ⇒ 矩形）。
- **参数**：边缘留白、alpha 阈值、抽稀容差、顶点上限（3~64）；预览与写回**共用同一份结果**。
- ★ **对话框可拖拽缩放**（刻意不加 `AlwaysAutoResize`，否则窗口尺寸恒等于内容、边缘拖不动）：
  参数区可折叠、**查看器填满剩余空间**，另有「适应窗口」「1:1」按钮 + 滚轮缩放 / 中键平移 / 双击适应 ⇒
  大图与视力不便的用户可以把窗口拉到任意大小看清楚。
- ★ **适配实际尺寸（勾选，默认关）**：勾选后碰撞体 = 源区域尺寸 × **节点世界缩放 × 精灵 `Scale`**，
  与屏幕上看到的精灵一致。为什么需要它：碰撞体是**世界单位**几何，而 Aether 的 Fixture 不会跟随节点缩放。
  对话框会显示「源区域 / 本地尺寸 / 世界尺寸 / 缩放系数」读数；节点或精灵有缩放且未勾选时给出 `！有缩放 ×a/×b，未适配` 提醒。
- 纯算法在 `src/Engine/StoneEngine.Core/Geometry/ColliderOutline.cs`（无 GPU/窗口依赖，可无头断言）；
  确定时以**一次** `SetProperties` 写回镜像属性（= 一个撤销单元）→ 引擎侧 `SyncColliderFromMirror` 落夹具。
- ★ **有效源区域与绘制尺寸的解析口径必须与 `Sprite.GetRenderBounds` 逐条一致**（`ColliderSourceReader.ResolveSpriteSource`）：
  区域优先级 `Sprite.SourceRectangle` → **Animator 剪辑首帧** → 整张纹理；尺寸按 `SizeMode` 分派——
  `None` ⇒ **源区域**尺寸（位置式绘制）、`Absolute` ⇒ 绝对像素、`RelativeToOriginal` ⇒ **整张纹理**×倍数（图集语义）、
  `RelativeToSource` ⇒ 源区域×倍数。
  ⚠️ **不能直接用 `Sprite.Width/Height`**：`None` 模式下它们返回**整张纹理**尺寸，`RelativeToSource` 在区域为 null 时
  也回退整张纹理 ⇒ 图集 + Animator 会把碰撞体算成"整个图集大小"（已修，见下）。
- ★ **Animator 驱动**：取剪辑的**首帧**（确定性，不随播放时间变化）作为区域；剪辑来源依次为
  `CurrentClip` → `ClipName`（.anim 资产名 = 装载注册键）→ 唯一已注册剪辑。对话框顶部会提示
  「按剪辑「X」第 N 帧区域生成（各帧尺寸不一致时，运行时切帧后不再贴合）」。取不到剪辑才退回整张纹理并提示。
- 数据源限制：**Text 没有像素源**（`IFont` 无字形度量）⇒ 只能按排版盒近似。
- 编辑器可视化：`ColliderGizmo` 对三种形状都绘形（多边形为**只读可视化 + 整体偏移拖拽**，顶点拖拽不做）。

## 已知反直觉（实测）

- **Body 未加入 World 时**，写入 `AngularVelocity / FixedRotation / LinearDamping /
  AngularDamping / Mass / BodyType` 会被**静默忽略**（`Awake` 正常）。引擎用
  `SafeExecute` / `_pendingOps` / `_pendingBodyType` 延迟到 `InitializePhysics()` 应用
  （Body 首次加入世界时统一生效）。
- 因此断言物理字段要等**加入世界之后**，且只校验能直接观测的字段。

## 与存档的关系

- 持久化 BodyType/Offset/速度/阻尼/Awake 等**配置与状态**，**不存 Body/Fixture**——
  加载时由 `PhysicsController` 懒创建路径自动建 Body（`OnLoad` 顺序：
  Position → Rotation → 速度 → BodyType；Transform 的 SaveOrder=0 早于 RigidBody2D=150；
  首帧 Step 前 `SyncNodeToBody`）。见 [13-save-system.md](13-save-system.md)。
- 单节点上 Transform 复用不重建（`[UniqueComponent]`）。

## 扩展

- `AetherPhysics2DExpansion`：常见便捷操作。
- `RaycastHit2D`：世界射线查询。
- 物理自检：`Scaffold verify-component-timing` 阶段断言组件物理时序（挂场景前
  AddComponent 不崩、挂入后按序初始化）。

验证入口：`tools/StoneEngine.ConsoleVerify` 的物理/场景断言与 `Scaffold verify-save` 的组件往返。
历史 `templates/EngineFunctionTestProject` 中的压力场景在当前检出中未包含，仅作历史参考。
（玩家 RigidBody2D + WASD 物理移动）、`2DSideScrollingDemoScene.cs`。
示例工程仅供演示/回归，不是项目创建入口（创建统一走 StoneEngine Editor 新建项目向导）。
