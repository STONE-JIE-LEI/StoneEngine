# 35. 第五批反馈：预览热同步 / 锚点 / RigidBody2D 可选生成与 100 默认 / 逐边缩放 / 单组件 Gizmo（2026-12-22）

## 1. 骨骼预览：资源修改自动重载，删除自动关闭

- `SkeletonViewerPanel` 每帧对 **源 .skel + 解析出的 .skatlas + 所有页贴图** 计算指纹（长度 + LastWriteTimeUtc）。
- 指纹变化：`Console`/`DebugLog` 记录「[骨骼预览] 自动重载（资源文件已修改）」→ `_app.RefreshCatalog()` → `Load(preserveSession:true)`；保留当前动画、时间、播放/暂停、速度、循环、选中骨/槽以及缩放/平移。
- 源文件被删除/移走：显示 toast「骨骼资源已移除，已关闭预览」，立即 `_open=false`；下一帧 EditorUi 回收面板，不再残留失效预览（不再点一下就报错）。
- 手动「重载」也保留当前会话（`_preserveSessionOnNextLoad`）。
- `EditorApp.RefreshCatalog()` 新增 `CatalogRefreshed` 事件；`ContentPanel` 订阅后调用 `RefreshViews()`（有 `_folders != null` 保护）→ 任何来源的目录刷新（删除、导入、预览自动重载）都会刷新文件网格与下拉选项，「底部/工具栏」不再停留旧选项。
- E2E：打开 `UNIT_C_JOO` 预览后 touch 源文件 → stdout 出现「自动重载（资源文件已修改）」；打开 `.temp/viewer-del-test.skel` 后删除文件 → 出现「源文件已移除，关闭预览」，最终截图无预览窗口（`evidence/SkeletonViewer-autosync-close.png`）。

## 2. SkeletonRenderer 默认锚点 Center（显示=实际）

- 旧实现 `_pivot=null`：检查器先读 `Pivot`（尚未捕获 bounds）得到 (0.5,0.5)→显示 Center；之后 `AnchorPoint` 触发 `CaptureSetupLocalBounds()`，getter 又根据内容原点位置算出 BottomCenter/Bottom → 显示 Center、实际底部。
- 修复：`private Vector2? _pivot = new Vector2(0.5f, 0.5f);` → 默认一致为 Center；`AnchorPoint` 仍按 setup 内容包围盒中心计算。
- 回归 `SKEL12A2`：`Anchor==Center` 且 `AnchorPoint==setup AABB 中心 (16,16)`，并恢复姿态。

## 3. RigidBody2D 不再依赖 Sprite；生成碰撞体为可选入口；首次形状基础值 100

- `SceneActionAttribute` 新增 `Optional`（`SceneActionInfo.Optional`）；`EvaluateDependencies` 在 Optional 且依赖缺失时返回 `Satisfied=false, Hint="", CanFix=false` → Inspector 只隐藏入口，**不显示缺少依赖、不提供添加 Sprite**。
- `RigidBody2D.GenerateCollider`：`Optional=true`，`RequiresAnyOf = Sprite|Text` 只作「拥有 Sprite/Text 时检查器才显示/可用」的显隐门；无 Sprite/Text 时刚体照常可用（手填属性/代码 AddCollider）。
- 默认尺寸：`BoxSize` 100×100、`CircleRadius` 100（原 16×16/8）；`SyncColliderFromMirror` 在归一后调用 `ApplyDefaultShapeSizeIfEmpty()`：Box/Circle 为 0 时补 100；Polygon/Loop 顶点不足 3 时补 100×100 方框；不会被 `EnsureShapeMirrorsExclusive(None)` 清零后永久为 0。
- 回归：① `GenerateCollider` Optional & 缺依赖仅隐藏；② 普通 `RequiresAnyOf` 仍保留补齐提示（用 `NeedsSprite` 探针）；⑤ 首次 Box/Circle 默认 100。

## 4. 矩形碰撞体：四边各自独立调整

- `ColliderGizmo` 去掉「四角对称缩放」；Box 改为 **左/右边中点 + 上/下边中点** 四个小方块手柄，也可直接抓边（屏幕距离 ≤10px）。
- 拖动某条边只改该边坐标：对边固定，重新计算 `BoxSize` 与 `BoxOffset`（中心随大小移动）；最小边长 2px。
- 提交用一次 `SetProperties(BoxSize, BoxOffset)`（一个撤销单元）；Circle 仍用半径手柄。
- 仍保留形状内部拖动 Offset（移动碰撞体中心）；节点原点另有独立中心小矩形（见 §5）。

## 5. Gizmo：不再叠加 Transform 三轴，只画选中组件 Gizmo + 独立中心小矩形

- `GizmoController.EnumerateEditable` 重写：
  - 焦点=Transform（或无效/当前节点没有该组件）→ 仍显示完整 Transform Gizmo（历史行为）；
  - 焦点=有 Provider 的组件（RigidBody2D/Camera/Trigger…）→ **只**返回该组件 Provider + `_centerMoveGizmo`，不再追加 TransformGizmo；
  - 焦点=无 Provider 的组件（Sprite 等）→ 仅 `_centerMoveGizmo`；
  - 新增 `_centerMoveGizmo = new TransformGizmo(app); SetCenterOnly(true)`：独立实例，只画节点原点处 14px 小矩形，只拾取该矩形 → 拖动移动节点（MoveXY + 同样撤销/存档路径），不绘制三轴/旋转环/缩放块。
- 拾取顺序：中心小矩形优先 → 焦点组件 Provider（避免大形状内部吞掉中心点）；`IsOverHandle` 同源。
- 旧的 Camera 自检条目仍为 `[CameraGizmo, TransformGizmo(center-only)]`，条数/实例类型兼容既有自检。

## 验证

- Editor 构建 0 error。
- ConsoleVerify：**PASS 2455 / FAIL 5**（仅既有 SD01/02/05/09/10 基线）；新增 SKEL12A2、Optional/默认 100 检查（PASS）。
- E2E 自动重载 / 删除关闭：见 §1 日志与截图。
