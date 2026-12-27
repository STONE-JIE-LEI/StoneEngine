# 41 · 节点包围盒纳入旋转：选中框 / 拾取 AABB 随节点旋转变化

> 日期：2026-12-27（Asia/Shanghai）
> 分支：`feat/editor-property-fields`
> 关联：[40-editor-selection-order-penetration.md](40-editor-selection-order-penetration.md)、[15-editor.md](15-editor.md) 视口拾取/选中框

## 41.1 需求

> 将节点包围盒改为纳入节点旋转属性进入计算变换中；节点旋转时，它的 AABB 包围盒也随之变化。

此前编辑器对节点的选中框/拾取多数用**未旋转**的轴对齐半宽：

```csharp
center = transform.GetWorldPosition2D() + sprite.Position;
half = LocalDrawSize * |WorldScale| * 0.5f;       // 旋转没有参与
hit = world ∈ [center - half, center + half];
```

因此一个 45° 旋转的菱形 Sprite，选中框仍是未旋转的小正方框，甚至盖不住实际图形；旋转后的区域也点不中（点中的仍是旧矩形）。

本轮新增统一的 **`SceneViewport/NodeWorldBounds.cs`**：把节点本地包围矩形按节点世界变换（含 `Transform` 旋转/缩放/父级；
Sprite 另含 `Sprite.Rotation`/`Scale`/`Position`/`Pivot`）变换四角，再取世界 **AABB**。
选中框、视口拾取、内容作用域轮廓共用同一份结果。

### 修复前后（`ball`：Transform 旋转 45° 的正方形 Sprite）

**修复前**：选中框还是未旋转的 60×60 左右小方框，菱形的上/右/下角伸到框外：

![修复前：旋转后的 ball 选中框没有覆盖菱形](assets/editor-aabb/rotation-aabb-before.png)

**修复后**：选中框是旋转后四角的世界 AABB（约 1.41 倍大），完整包住菱形：

![修复后：选中框为旋转后的世界 AABB](assets/editor-aabb/rotation-aabb-after.png)

完整窗口截图：`assets/editor-aabb/ball-selected-{before,after}.png`（`--select=ball --smoke=150 --shot=...`）。

## 41.2 算法

### 41.2.1 Sprite（`TryGetSpriteAabb` / `ComputeRotatedRectAabb`）

与 `SpriteRenderer` 的绘制参数同源：

- 位置：`sprite.WorldPosition`（`Transform` 世界位置 + `Sprite.Position`，与渲染 `Draw` 的 position 一致）
- 尺寸：`sprite.LocalDrawSize × sprite.WorldScale`（`SizeMode` Absolute/Relative 取逻辑尺寸，None 取源尺寸；
  `WorldScale = Transform.GetWorldScale2D() × Sprite.Scale`）
- 轴心：`sprite.Pivot`（0..1；`Origin = Pivot × SourceSize` 的等比语义）
- 旋转：`sprite.WorldRotation`（`Transform.GetWorldRotation2D() + Sprite.Rotation`）

本地四角相对锚点（绘制原点）：

```text
left   = -Pivot.X * w        top    = -Pivot.Y * h
right  = left + w            bottom = top + h
corner = anchor + R(WorldRotation) * (x, y)      // w = LocalDrawSize.W × WorldScale.X, h 同理
AABB   = [min(corners), max(corners)]
```

纯数学入口 `NodeWorldBounds.ComputeRotatedRectAabb(anchorWorld, width, height, pivot, rotationRad, scale)` 可无头断言。

### 41.2.2 `IWorldBoundsProvider`（TileMap / Canvas）

- 本地内容包围盒 `GetLocalContentBounds()` → 用 `NodeWorldBounds.TransformLocalBounds(transform, bounds)`
  经 `Transform.GetWorldMatrix()`（位置 + 旋转 + 缩放 + 父级）变换四角 → 世界 AABB；
- 精确判据（TileMap 的 `ContainsLocalPoint`）改用 `transform.World2DToLocal2D(world)` 逆变换到本地点
  （旧实现 `(world - center) / |scale|` 忽略旋转/父级）；
- **Screen 模式 Canvas** 的拾取 AABB 同样经节点世界矩阵（Screen 模式不乘相机；节点旋转/缩放要生效），
  旧实现只加节点屏幕位置，旋转/缩放后的画布会漏点；
- **TileMap 选中轮廓**仍是 `DrawTileMapOutline` 的已旋转「非空瓦片阶梯轮廓」（贴合真实形状，不改成矩形）；
  它的**拾取 AABB** 与内容作用域框已纳入旋转。Canvas World 的选中框使用旋转后 AABB。

### 41.2.3 Skeleton 与回退标记

- `SkeletonRenderer.TryGetWorldPickBounds` 原本就把内容四角乘 `T(-Anchor) × Flip × NodeWorldMatrix`
  再取 AABB，已含旋转/缩放/父级；本轮沿用，不重复变换。
- 没有 Sprite / 本地包围盒 / Skeleton 的节点：选中框为原点周围 ±24 的本地标记方框
  （`NodeWorldBounds.FallbackMarker`），同样经节点世界矩阵（旋转 45° → 48×48 膨胀到约 68×68；带缩放也随缩放）。
- `GizmoController.DrawContentScopeOutline` 的 Canvas 内容作用域轮廓改用同一 AABB。

### 41.2.4 数值示例（SelfCheck / ConsoleVerify 钉住）

100×40、中心 Pivot、无缩放：

| 节点旋转 | 世界 AABB 尺寸 | 说明 |
|---|---|---|
| 0° | 100 × 40 | 原始矩形 |
| 90° | 40 × 100 | 宽高互换，中心不变 |
| 45° | 98.995 × 98.995 | 面积 4000 → 9800，变小宽度略小于 100 但高度/面积显著增大，完整包住旋转四角 |

非中心 Pivot（左上 `(0,0)`，锚点 `(10,20)`，100×40 旋转 90°）：AABB `min=(-30,20), max=(10,120)`
（旧实现只用 `center ± half` 会把轴心偏移丢掉）。

## 41.3 拾取变化（真实 `ScenePicker.PickAll`）

同一 100×40 Sprite 放在 `(400,300)`，旋转 90°：

- 点 `center + (19, 45)`：在旋转后 AABB 内（x±20, y±50），但在旧未旋转矩形外（x±50, y±20）→ **旧逻辑点不中，新逻辑命中**；
- 点 `center + (21, 45)`：在旋转后 AABB 外 → 不命中；
- 旋转回 0° 后，同一点 `center + (19,45)` → 不命中（旧矩形 y±20）。

> 命中判据使用 **AABB**（用户要求的就是 AABB）；所以旋转后 AABB 的四个角（真实旋转矩形之外）也会命中。
> 若未来要求 OBB 精确命中，可用同一世界矩阵把点逆变换到本地点再判 `|x|≤W/2 && |y|≤H/2`；本轮不做。

## 41.4 实现位置

| 文件 | 变化 |
|---|---|
| `SceneViewport/NodeWorldBounds.cs`（新） | `WorldAabb`、`TransformLocalRect`（矩阵四角 → AABB）、`TransformLocalBounds`、`TryGetSpriteAabb`、纯数学 `ComputeRotatedRectAabb`、`FallbackMarker`。 |
| `SceneViewport/EditorOverlay.cs` | `DrawSelection`：Sprite → `TryGetSpriteAabb`；`IWorldBoundsProvider` → `TransformLocalBounds`；回退 48×48 → `FallbackMarker`；统一 min half 8；TileMap 阶梯轮廓与 Skeleton 分支保持。 |
| `SceneViewport/ScenePicker.cs` | Sprite 命中改 `spriteAabb.Contains(world)`；`IWorldBoundsProvider` 命中改旋转后世界 AABB + `World2DToLocal2D` 精筛；Screen 画布改节点世界矩阵 → AABB；Skeleton 分支不变。 |
| `SceneViewport/GizmoController.cs` | 内容作用域轮廓：`IWorldBoundsProvider` 本地包围盒 → `TransformLocalBounds` AABB。 |
| `Engine/StoneEngine.Core/IWorldBoundsProvider.cs`、`Engine/StoneEngine.Rendering/Canvas/CanvasNode.cs` | 注释更新：调用方按完整世界矩阵（位置+旋转+缩放+父级）换算；Screen 画布由 `ScenePicker` 用 `TryGetContentBounds` + 世界矩阵单独处理。 |
| `EditorApp.SelectionPickSelfCheck.cs` / `EditorApp.SelfCheck.cs` | 新增 `4.6AO`：真实 Sprite 100×40 在 0°/90°/45° 的 AABB + 旋转后 AABB 内/外拾取。 |
| `tools/StoneEngine.ConsoleVerify/EditorPropertyFieldTests.cs` | `PF-AABB-01..04`：旋转 AABB 尺寸、非中心 Pivot、矩阵含平移/缩放/旋转、45° 面积膨胀。 |

## 41.5 验证

### 构建
Engine / Editor / SelfCheck / ConsoleVerify / Scaffold 全部 exit 0、0 errors（最终日志 `.temp/property-fields/aabb-final-*.log`）。

### 无头回归

- **ConsoleVerify**：`2557 PASS / 7 FAIL`（失败集合与基线一致，`FAIL_SET_DIFF=0`）；`PF_*` **94 PASS / 0 FAIL**
  （原 90 + `PF-AABB-01..04`）；`EDITOR_PROPERTY_FIELDS_ALL_PASS`。
- **Editor SelfCheck `--selfcheck --smoke=90`**：exit 0，**89 行 / 68 PASS / 0 FAIL / 0 未处理异常**
  （原 88/67 + `4.6AO`）；`--smoke=400` 同样 exit 0：**90 行 / 69 PASS / 0 FAIL**（`.temp/property-fields/aabb-final-selfcheck400.log`）。
  - `4.6AO` 日志：`100x40 @0→100x40, @90→40x100, @45→99x98.99; pick at (center+19,+45) hits only after rotating AABB (inside rotated AABB, outside old unrotated box)`。
  - 既有 `4.6AN`（选择顺序/选择穿透状态机）、`4.6AL`、其它 65+ 项全部保持 PASS。
  - 选择穿透自动点击回归（`STONE_PICK_AUTOCLICK=1 STONE_PICK_AUTOCLICK_ROW=3`）在 AABB 改动后重跑仍
    `PASS: open=False selected==expected`（`tabletop`）。

### 实帧截图

1. `--project=... --select=ball --smoke=150 --shot=...`（修复前截图用旧实现，修复后用当前实现）；
2. `ball` 的 Transform 旋转 45°；修复前选中框 60×60 左右，修复后为旋转后世界 AABB（约 97×97，完整覆盖菱形）；
3. 回退标记与 Canvas/TileMap 数值由 `4.6AO`/`PF-AABB-*` 覆盖；TileMap 阶梯轮廓仍按原旋转路径绘制。

### 未做 / 边界

- 命中用 AABB（非 OBB）——用户要求 AABB；AABB 角部的点击会命中旋转矩形之外的区域；
- 没改渲染视锥剔除的 `CullingMode.Aabb`（引擎全局性能选项仍按原语义忽略旋转、`OBB` 模式才逐角变换）；
  本轮只改**编辑器节点包围盒**（选中框/拾取/内容作用域）；
- 没有 Sprite 且没有本地包围盒的 Text 等节点仍用 48×48 回退标记（随旋转/缩放变 AABB），不按文本墨迹量身；
- Sprite 的 `DestinationRectangle`（受保护、仅内部设置）与九宫格退化路径未纳入新的四角公式；编辑器默认几何节点/普通 Sprite 走本公式；
- 未用物理鼠标旋转拖动截帧（CUA 系统输入不可用）；AABB 与拾取由真实节点 + `ScenePicker.PickAll` 的 `4.6AO` 和纯数学 `PF-AABB-*` 覆盖，
  选中框修复前后由 `--shot` 实帧对照。
