# 09. Tilemap 瓦片地图

模块：`StoneEngine.Tilemap`。核心：`TileMap`（Node）+ `ChunkManager`（分块流式）+
`Setmx v6`（加载/写入）+ Tiled 兼容加载 + Functional 组件（碰撞/事件区/对象生成）。
支持**千万级瓦片**大世界（压力场景 8400×2400×4 ≈ 8060 万格）。

## 数据模型

- `TileMapData` → `TileLayerData`（含 `TileLayerMask`：Render/Collision/Shadow/Event）+
  `TilesetData`。
- 加载器：`SetmxMapLoader`（`SetmxWriter`/`SetmxChunkWriter` 写 v6，块级 RLE）、
  `TiledMapLoader`（`.tmx`）、`TileMapXml`/`TilesetXml` 等 XML 序列化类型。
- 瓦片碰撞剖面：`TileCollisionProfile`（`TileCollisionShape`：Platform / Slope45UpR /
  HalfSlab / Custom+Vertices；`OneWay`、`Friction` 材质覆盖）。

## 分块流式（ChunkManager）

- 配置：`TileChunkingOptions`：`Enabled`、`ChunkSize`（默认 64）、
  `Mode`（`ChunkingMode.Streaming` / Resident）、`LoadRadiusChunks`（如 2）、
  `UnloadRadiusChunks`（如 3）、`MaxOperationsPerFrame`（装/卸操作预算，如 16）。
- 调度：`tileMap.NotifyFrame(camera, viewW, viewH)` 每帧按相机半径装载/卸载
  （ForceSubmit 双保险，队列去重 + 已装载检查无副作用）。
- 事件：`ChunkLoaded` / `ChunkUnloaded`（随块增量构建/销毁功能组件）。
- 计数/诊断：`LoadedChunkCount`、`DirtyChunkCount`、`LastFrameLoads/Unloads`、
  `EnumerateDirtyChunks()`、`CaptureOverrides()`。

> 流式语义：任意时刻仅相机附近 ~25 块/层常驻内存；未装载块 `GetTile` 读 0（源未装载）。

## Functional 组件（随块构建/销毁）

- `TileMapCollision2D`：把非空瓦片生成静态碰撞体，三种 `CollisionBodyMode`（**默认 `Union`**，见下节）；增量构建/销毁。
- `TileMapEventZone`：随块生成事件区（Trigger 集成）。
- `TileMapObjectSpawner`：按块生成实体（对象生成）。
- **产物节点打 `DerivedNodeTag` 标记**：存档时过滤不入档，加载后由 Tilemap 按块重建。
- **产物两存储**：`Artifacts`（稠密图层） / `_chunkArtifacts`（分块归档，随块卸载销毁）；
  消费者一律用 `AllArtifacts` / `AllArtifactCount`（分块是默认形态，旧口径恒空）。

## 瓦片碰撞三模式与「生成碰撞体」对话框（★ 2026-10-16，任务 #10）

`CollisionBodyMode`（属性 `TileMapCollision2D.BodyMode`）：

| 模式 | 语义 | 产物 |
| --- | --- | --- |
| `Simple` | 每个非空瓦片一个静态刚体 | N 格 ⇒ N 个（最精确、最重） |
| `Merged` | 同一行内连续 **Box 剖面**瓦片合并成长条（等距为格基平行四边形） | 行游程数 |
| `Union`（默认） | **同一 4 邻连通区域合并成一个大闭环多边形**（n 个隔空区域 ⇒ n 个多边形，可为凹形） | 连通区域数 |

- **`Union` 算法**：纯函数 `TileRegionOutline.Build`（`src/Engine/StoneEngine.Tilemap/Functional/`）——
  逐格有向格边 + 内边抵消 → 「入射方向最右转」确定性配对追踪闭环 → 同格点自接触拆成简单环 →
  可选 180° 共线简化（`MergeCollinearPoints`，默认开）。语义裁决 = **逐格净绕数不变量**
  （实心恒 1 / 空恒 0），而非"环数公式"（角点相接时洞会被并入相邻环，物理上仍封闭）。
- **物理表示**：每环一个**静态闭环链**刚体（`RigidBody2D.AsStatic().WithLoop(顶点)` → Aether `CreateLoopShape`）。
  链为**两侧碰撞、任意绕向**（Aether 类文档原文）⇒ 绕向只是几何自洽约定，不是阻挡前提。
- **前提**：格必须**平面铺砌** ⇒ 只对正交 / 等距精确；**错位（Staggered）自动回退为 `Merged`** 并打一次提示
  （相邻行纵向搭接 half 格，格轮廓 ≠ 瓦片矩形并集）。
- **分块语义**：分块图层按块调用 ⇒ 环在**块边界截断**，相邻块各自的环沿同一条边界精确相接
  （静态-静态不产生接触/反应 ⇒ 物理无缝）；编辑器橙色轮廓会显示块边界处的"对接缝"（正常现象）。
- **★ 形状镜像互斥**：装非盒形状时 `RigidBody2D.EnsureShapeMirrorsExclusive` 清空其它形状参数
  （`BoxSize` 默认 16×16 若残留，按数据分支的消费者会画出"幻影盒"）。
- **编辑器入口**：`TileMapCollision2D.GenerateCollider`（`[SceneAction] Kind=OpenDialog`）
  → `src/Editor/StoneEngine.Editor/UI/TilemapColliderDialog.cs`（名义 modal）
  → 确定时**一次**写回（属性包 + 图层掩码计划 = **一个**撤销单元）→ `EditorApp.ApplyPropertySilent` 的属性联动收口
  调用 `Rebuild()` 重建全部产物（★ 引擎侧**没有**别的自动重建路径：属性写入不会自己生效）。
- **对话框字段语义（2026-10-17 重做）**：

  | 控件 | 绑定 | 说明 |
  | --- | --- | --- |
  | 合并模式 / 共线简化 | `BodyMode` / `MergeCollinearPoints` | 同前 |
  | **碰撞层**（多选下拉） | **瓦片地图已有的层**（`map.Layers`） | 勾选 ⇒ 该层 `Mask |= Collision`；未勾选 ⇒ `Mask &= ~Collision`（其它位不动）；**只碰 Collision 位** |
  | 碰撞对象（多选下拉） | `CollidesWith`（物理分类 `CollisionCategory`） | 显示内置别名 `Ground/Player/Enemy/Pickup/Trigger`，其余 `Category7..16` |
  | 摩擦 / 弹性 | `Friction` / `Restitution` | 0..1 |

  - ★ 「碰撞层」**不再**是 `CollisionCategories`（碰撞体自身的物理分类）：后者仍在检查器里改，
    对话框只原值回写（保证撤销记录完整）。
  - ★ `LayerSelectionExplicit = false`（打开后没动过勾选）⇒ **完全不碰任何层掩码**（只看不改不该改地图数据）。
  - ★ 一旦显式勾选 ⇒ 同时把 `FallbackToRenderLayers` 置 **false**（只有勾选的层产生碰撞，语义可预测）。
  - ★ 掩码必须**两处同写**：`layer.SetMask(m)`（运行期判定真相）+ `layer.Data.Mask = m`（`.setmx` 落盘真相）。
  - ★ 写回走 `EditorApp.SetPropertiesAndLayerMasks` → `CompositeCommand`（`BatchPropertyCommand` + `LayerMaskBatchCommand`），
    Do/Undo 两侧各走一次批量收口 ⇒ 整组只 `Rebuild()` 一次、只 `SaveTileMapAsset` 一次。
  - ★ **属性无变化但只改了层**时必须仍然执行（`SetProperties` 的 `items.Count == 0` 早退在这里是错的）。
- **布局约定**：一个固定标签列（`LabelColumnWidth = 100`，`SameLine` 固定左偏移）+ `SetNextItemWidth(-1f)` 控件列
  ⇒ 所有控件左右边界各是同一像素；说明行用 `SetCursorPosX(LabelColumnWidth)` + `TextWrapped` 与控件同起止；
  分组只用 `SeparatorText`。★ **不要用 2 列 `BeginTable` 做这个表单**：自检浮窗里 stretch 列会被压成 ~10px（文字竖排）。
- **验证锚点**：CV `TILEREGION`（算法不变量）/ `TILEUNION`（几何 + 四面物理实测 + 镜像互斥）/
  `COLLIDER ⑥b`（对话框纯函数，属性包 7 项）/ `⑥c`（层掩码计划 12 条：加位清位、初始勾选三态、别名表、截断、布局预算、复合命令）；
  编辑器自检 4.6AK ⑨（入口注册 + 一次写回 ⇒ Union 1 / Simple 3 / 共线关 8 顶点 / 开 4 顶点 + 层掩码未被改动反向断言）、
  4.6AN（视口 RT 橙/蓝双色轮廓像素取证）、**4.6AO**（层掩码写回 → 一步撤销回基线 → 重做 → 属性无变化只改层仍生效）。

## 使用模式

```csharp
var map = new TileMap();               // 或 new TileMap(guid)
map.Chunking = new TileChunkingOptions { Enabled = true, ChunkSize = 64,
    Mode = ChunkingMode.Streaming, LoadRadiusChunks = 2, UnloadRadiusChunks = 3 };
map.SetData(data);                     // Setmx v6 或 Tiled 加载的 TileMapData
map.TextureResolver = _ => runtimeAtlas;
map.Components.Add(new TileMapCollision2D { BodyMode = CollisionBodyMode.Merged });
map.Components.Add(new TileMapEventZone());
map.ChunkLoaded += (_, e) => { /* 增量构建 */ };
scene.AddNode(map);
```

## 节点与编辑器集成（★ 必备组件 + 地图资产）

- **`TileMap` 是节点，不是组件**；它的**必备组件是 `TileMapRenderer`**
  （`[UniqueComponent(TargetNodeType = typeof(TileMap))]` + `[RequiredComponent(TargetNodeType = typeof(TileMap))]`
  ⇒ 在 TileMap 节点上唯一且不可移除）。`TileMap.Initialize()` 会在缺失时自动挂上它，**已存在则复用**
  （幂等：文档里已声明渲染器时再 `AddComponent` 会撞唯一约束异常）。
- ⚠️ **`Grid` 不是组件**：它是**纯数据结构**（`Cell[]` 行优先，实现 `ITileGrid`），由 `TileLayer` 直接持有，
  与 `ChunkedTileGrid`（分块紧凑实现）可互换。所以"Grid 与 TileMapRenderer 组件"里的 Grid 并无对应组件 ——
  网格数据来自 `TileMapData`（`.setmx`）。
- **「添加节点」对话框**：候选与装载器**同源**（`SceneBuilder.EnumerateNodeTypes` / `ResolveNodeType`）；
  选中会创建必备组件的类型时，对话框会提示"该节点会自动附带组件：…"。
- ★ **节点自身的属性**（`TileMap` 是"特殊节点"，对标 Godot 的专用节点）：
  `MapAssetName` = **地图数据**（`.setmx` 资产名，`AssetType = ScenePropertyAssetType.TileMap`
  ⇒ 检查器「节点属性」区渲染成 `.setmx` 资源下拉）。
  <br>设计原则：**节点自己的属性长在节点上** —— 地图数据是 TileMap 的固有属性，
  塞进 `TileMapRenderer` 会让节点语义下沉到组件。落盘走 `SceneNodeData.Properties`
  （与 `SceneComponentData.Properties` 同构），检查器里以「节点属性」区块**原样暴露**，
  与组件属性共用同一套读写/撤销/资源下拉通路。
  <br>绝大多数节点"看起来没有属性"是因为基类 `Node` 本身就没有可编辑属性，**不是节点不能有属性**。
- **必备组件落文档**：编辑器 `AddNode` 按 `SceneComponentRegistry.RequiredComponentKeysForNodeType(节点类型)`
  把 `TileMapRenderer`（`[RequiredComponent(TargetNodeType=typeof(TileMap))]`，节点上唯一且不可移除）
  **一并写进 `.scene.json`**。不写的话它只由运行时 `Initialize()` 挂上，
  而**检查器遍历的是文档组件列表** ⇒ 表现为"组件明明在跑，检查器里却看不到、也改不了"。
  反过来 `TileMap.Initialize()` 必须**幂等**（已存在则复用），否则撞 `[UniqueComponent]` 唯一约束。
- **渲染器的可编辑属性**（`[SceneProperty]`，分组「瓦片地图」）：
  `Position`（局部像素偏移，叠加在节点世界坐标之上）、`CastsShadow`（瓦片参与动态阴影遮挡）、
  `SpritePixelSnap`（逐瓦片像素对齐）。`RenderConfiguration`（结构体）仍由代码配置，未上检查器。
- **地图资产绑定**：`SceneTileMapBinder`（`SceneAssets`，与 `SceneTextureBinder`/`SceneFontBinder`/`SceneAnimationBinder` 并列）
  遍历 TileMap 节点，读**节点的** `MapAssetName` → 经 `IResourceManager` 取 `byte[]` → `SetmxMapLoader.Construct`
  → `TileMap.SetData(...)`；随后渲染器经 `DataChanged` 自动装载瓦片集纹理（它自带
  `ResourceHelper.LoadBytes` 回退，`TextureResolver` 只是可选覆盖）。
  `SceneAssetScene`（运行）与 `EditorScene`（编辑）构建后都调用；
  编辑器里改「地图数据」由 `ApplyPropertySilent` 的资源重绑分支**即时生效**，无需重建场景。

## 编辑器内在线编辑瓦片（★ 主编辑器，2026-10-11）

**动机**：日常改一张地图不必再切到 WinForms 版 `StoneEngine.TilemapEditor`（该工具<b>保留不动</b>，负责瓦片动画/碰撞剖面/矩形选区等低频或专业编辑）。

**入口（两条，都落到同一个编辑会话）**
1. 选中 TileMap 节点 → 检查器「操作」区按钮「瓦片编辑模式」（`TileMap.EnterTileEditMode` 标
   `[SceneAction(Kind=OpenDialog)]`，处理器 `TilemapEditActionHandler` 在 `EditorUi` 构造时注册；再点一次=退出）。
2. `.setmx` 资源下拉右侧「编辑」（`AssetEditorRegistry` 能力表 + 路由）：只给资产路径 ⇒
   `TilemapAssetWriter.FindTileMapNodeForAsset` 反查"哪个 TileMap 节点引用了它"（优先当前选中节点）。

**构成（`src/Editor/StoneEngine.Editor/Tilemap/`）**

| 文件 | 职责 |
|---|---|
| `TilemapPaintMath` | 纯几何：笔刷遮罩（方形/`dx²+dy²≤r²` 圆形）、矩形/Bresenham 取格、边界裁剪、**世界↔格换算**、策略判定 |
| `TilemapEditSession` | 工具语义状态机：画笔/橡皮（沿路径插值不漏格）、矩形/直线（预览+抬起提交）、油漆桶（自算 4 向连通区）、吸管 |
| `TileEditCommand` | **一次笔画 = 一个撤销单元**（只写实况 `TileMap`、不重建场景；`Ctrl+Z` 直接可逆） |
| `TileEditJournal` | 未保存改动（按节点 Guid 的脏格）＋**实况实例变化即回放**（场景重建/进退 Play/冻结解冻都不丢） |
| `TilemapAssetWriter` | 前置检查（无数据/流式分块/块边长不一致一律拒绝并给原因）、**原子写回**、新建地图、添加瓦片集（序列化→补丁→回灌）、资产→节点定位 |
| `TilemapOverlay` | 视口叠加层：正交网格（缩放 <6px 不画、只画可见范围）、地图边框、悬停格 + 笔刷投射、矩形/直线预览 |
| `TilemapPaintController` | 输入：左键=当前工具、右键=连续擦除、`Alt+左键`=临时吸管、`Esc`=退出、`1..6`=切工具、`[`/`]`/`Alt+滚轮`=笔刷尺寸 |
| `TilemapPanel` | 浮动面板：工具 / 图层（可见·掩码·不透明度·偏移·增删改名排序）/ 瓦片集调色板（图集 + Per-Tile 缩略图图集）/ 地图信息 / 保存·另存为·新建地图·放弃改动·重载为常驻 / 定位 |

**关键约束（都踩过）**
- **写回只能用 `SetmxChunkWriter.Write(liveTileMap, path)`**（v6/v7 分块）：旧的 `SetmxWriter.Write(TileMapData…)`
  在"源数据已释放"（分块默认行为）时**直接抛异常**。写出器持久化 头/瓦片集/图层 `Name/Opacity/Visible/Offset/FirstGid/Mask/UserTag/OffsetUnit` ✓。
  原子写法：临时文件 + `File.Replace`。
- **流式分块（Streaming）禁止编辑/保存**：写出器对未装载块按"空块"写出 ⇒ 静默丢数据。面板给「重载为常驻」一键修复
  （改 `Chunking.Mode` → `Invalidate` → 重读字节 → `SetData` → 回放日志）。
- **世界↔格必须补偿渲染器偏移**：渲染器层原点 = 节点世界坐标 + `TileMapRenderer.Position` + 层 `Offset` − 居中参考，
  而 `TileMap.GetLayerWorldOrigin/WorldToTile` **不含** `Position` ⇒ 统一走 `TilemapPaintMath.LayerOrigin/CellWorldOrig/WorldToCell`。
- **错位（Staggered）反解修正**：引擎 `TileMap.WorldToTile` 用 `floor(ly/(th/2))` 忽略了奇数行的半格错位，
  在错位地图上会选错相邻行；编辑器用精确反解（候选行逐个验证点是否真的落在格内），ConsoleVerify 已钉死。
- **输入优先级**：`Ticking` 里 `ApplyInputRouting → 视口 → Gizmo → 瓦片控制器`（最后）；瓦片模式下视口跳过左键拾取、
  `GizmoController.Update()` 整块跳过（手柄仍绘制但不可拖），中键平移/滚轮缩放保留。
- **未保存改动跨重建存活**：`TileEditJournal.SyncToLive` 每帧只做"实况实例引用比较"，
  实例一变就把脏格重放上去 —— 不依赖任何场景构建时序。

**验证**：ConsoleVerify 段 `TILEPAINT_ALL_PASS`（笔刷/取格/映射往返 3 朝向×2 偏移/命令撤销重做/保存往返**读回字节**/
日志回放/前置策略/资产定位/新建地图与图集几何）；编辑器自检 **4.6AK**（真实 `.setmx` 端到端）；
截帧取证：面板（工具·图层·活动层属性）与视口网格叠加层。

## 瓦片集切片列数：`Tileset.EffectiveColumns`（★ 2026-10-11 修正）

`Tileset.GetSourceRect` 按 `col = localId % columns; row = localId / columns` 切片，**columns 不能直接用
`TilesetData.Columns`**：编辑器 XML 适配层（`XmlMapLoader`）历史上对图集瓦片集**写死 `Columns = 1`**，
于是一张 2×2 图集被当成"单列竖排"切 —— 渲染出来的瓦片和调色板里同一格**不是同一张**
（实测：视口里是石头，面板里同一 GID 显示成泥土）。

规则（`Tileset.ResolveColumns(data, textureWidth)`，纯函数、可无头断言）：
- 作者写了 `Columns > 1` ⇒ 原样使用（Tiled / 新版导出都是正确值）；
- `Columns ≤ 1` ⇒ 按图集尺寸推算 `(宽 − 2·边距 + 间隔) / (瓦片宽 + 间隔)`（真·单列竖排推算结果同样是 1，无副作用）；
- Per-Tile 模式恒为 1。

编辑器调色板的**命中判据必须与切片同源**：格步进 = `瓦片尺寸 + 间隔`、起点 = `边距`、列数用 `EffectiveColumns`
（早期版本漏了边距/间隔、又用了 `Data.Columns` ⇒ 点选与画上去的不是同一格）。

## 稀疏 GID（Per-Tile）与"可见格区间"（★ 2026-10-11 三轮修正）

**Per-Tile 的 GID 允许有洞**：编辑器 XML 的 `<Tile id>` 可以跳号（实测用户的地图只有 1/2/4，
没有 3），而 `XmlMapLoader` 给 `TileCount = maxId - minId + 1`（**跨度**，不代表每个 id 都存在）。
- `Tileset.AvailableGids` = **真实存在的 GID**（Per-Tile 取 `Data.PerTileImageUris` ∪ 已装载贴图的键，升序；
  图集模式才是 `FirstGid..FirstGid+TileCount-1`）；`Tileset.HasTile(gid)` 判存在。
- `Tileset.GetTileTexture(gid)` **严格**：Per-Tile 找不到 ⇒ `null`（渲染器判空即跳过）。
  ★ 旧实现在 localId 缺失时回退到 `PerTileTextures.Values.First()` ⇒ 不存在的 GID 被画成第一张瓦片，
  调色板于是显示出一个"GID 3 = 泥土"的幽灵瓦片。**永远不要用"随便找一张"来兜未知 id**。
- 调色板 Per-Tile 模式按 `AvailableGids` 排格，**每格标注真实 GID**，命中用"格序号 → GID 列表"；
  面板的瓦片集下拉标签同样用真实列表（`GID 1,2,4`）而不是 `FirstGid~LastGid` 跨度。

**瓦片网格的可见格区间**：世界可见区间 `[camPos ± view/2]` 换到层本地坐标必须**整体减去**层原点
（`TilemapPaintMath.VisibleCellRange`，纯函数、有回归）。
★ 早期把右/下边界写成 `+ origin`：当 `|origin|` 大于半个视口（放大到一定程度）时区间**反向**，
`x0 > x1` ⇒ **竖线全部消失、只剩横线**（用户原话"缩放越大网格丢得越明显，直到只剩横线"）。
zoom=8 实测：修后 `x 9..23`（≈ 200/16 格），修前 `9..-9`。

## 坐标

- `TileToWorld(x, y, layer)` / `WorldToTile(world, layer)` / `ScreenToTile(screen, camera, layer)`。

## ★ 朝向与投影数学（唯一真源 `TileProjection`，2026-10-12）

三种朝向都跑在**同一个正交投影相机矩阵**下（`view = 缩放 + 平移`，无透视/旋转）；
朝向只是"格 → 层本地坐标"的一个**仿射映射**，不做任何风格化（无高度偏移、无描边、无假阴影）。
所有格几何（落点、反解、四角、包围盒、可见区间）都由 `StoneEngine.Tilemap.TileProjection` 提供，
**别在别处再写第二份公式**（改之前仓内有 6 份正解副本 + 3 份反解副本，长期分叉）。

| 朝向 | 格形状 | 锚点（`CellAnchor`） | 格基 `(E1, E2)` | 反解 |
|---|---|---|---|---|
| `Orthogonal` | `tw × th` 矩形 | 左上角 | `(tw,0)`、`(0,th)` | `floor(lx/tw), floor(ly/th)` |
| `Isometric` | 菱形（`tw × th` 外接矩形的内接形，横向间距 `tw/2`、纵向 `th/2`） | 菱形**上顶点** | `(tw/2, th/2)`、`(-tw/2, th/2)` | 解 2×2 线性方程组后 `floor`（菱形**恰好铺满平面**，故是精确逆、无需容差） |
| `Staggered` | `tw × th` 矩形，**行步进 `th/2`、奇数行右移 `tw/2`** | 矩形左上角 | `(tw,0)`、`(0,th)` | 先按 `floor(ly/(th/2))` 定行，再按该行奇偶位移求列 |

- **格基**：格形状 = `锚点 + u·E1 + v·E2`，`(u,v) ∈ [0,1]²`。碰撞剖面顶点表（盒/斜坡/半砖）就定义在
  `[0,1]²` 里，经格基映射 ⇒ 等距下"实心盒"自然变成菱形、斜坡沿菱形边斜排（数学精确，不是贴图近似）。
- **贴图绘制矩形**（`CellDrawPosition`）：正交/错位 = 锚点处 `tw × th`；**等距 = 锚点左移 `tw/2`**
  （菱形是图片的内接形，上顶点在图片水平中点）。早期把图片左上角直接放在锚点上 ⇒ 画面比数学格**右偏半个瓦片宽**，
  渲染与拾取差半格。
- **错位搭接与归属**（★ 容易误解）：行步进 `th/2` 而格高 `th` ⇒ **相邻两行垂直搭接半格**，一个点可能落在两行的格里。
  归属 = **"最后绘制者获胜"**（行号大的后画、盖在上面）= 所见即所选；`TileProjection.CellCandidates` 返回按此排序的
  候选（错位最多 2 个，正交/等距恒 1 个）。
  - **编辑/悬停**用 `TileMap.TryGetCellAtLocal(..., preferNonEmpty: true)`：先找"真的画了瓦片"的候选格
    （点在已画砖块正中 ⇒ 选中那块砖，而不是被它盖住的下一行）；都没有瓦片时退回带划分的默认格。
  - **纯数据查询**（`WorldToTile`/`ScreenToTile`/流式调度中心）用带划分的默认格（与瓦片数据无关，确定性）。
  - 奇数行左侧半格（`lx < tw/2`）属于**列 -1（地图外）**；"图内归属"会落到上一行的格。
- **整图范围** `GridBounds`：正交 = `(0,0,W·tw,H·th)`；等距 = 菱形点阵跨度的外接矩形（**左上角为负 X**，
  宽高 ≈ `(W+H)` 级）；错位 = 宽 `(W-1)·tw + tw(+tw/2)`、高 `(H-1)·th/2 + th`。
  它是**居中参考 / 拾取包围盒 / 地图边框**的唯一来源（`RecomputeCenters` 用它的中心；`GetLocalPickBounds` 用它）。
- **精确拾取** `ContainsLocalPoint`：按格形状判定（等距 = 菱形、错位 = 逐候选），
  ~~旧实现非正交一律退化成整图 AABB~~ ⇒ 置空区域也吃点击。
- **内容轮廓** `GetLocalContentOutline`：按格形状取边并把公共边抵消 —— 正交 = 方格阶梯；等距 = **菱形**阶梯；
  错位 = 错位矩形（行内公共竖边抵消；因行间搭接半格，那里会留下一道行缝，是该排布的数学后果）。
  - **按掩码排除** `GetLocalContentOutlineExcluding(mask)`：跳过"生效掩码命中 `mask` 任一位"的层。
    ★ 必须**按掩码生成**、不能"事后过滤线段"—— 返回值是抵消后的裸线段，**不含层归属**。
    编辑器"非碰撞层蓝色轮廓"即用它：排除掩码传 `TileMapCollision2D.EffectiveMask`
    （**不要**传 `HandledMask`：回退模式下后者不含 Render ⇒ 排除不掉任何层；`EffectiveMask` 此时
    并入 Render ⇒ 排除后为空，语义正是"看得见的瓦片都参与碰撞 ⇒ 没有'非碰撞层'"）。
    `TileMapComponent.EffectiveMask` 为此**对外公开**（编辑器必须与组件同一口径，不能在外侧重算）。
- **可见格区间** `TileProjection.CellRangeForLocalRect`（渲染器 `ComputeVisibleTileRange` 与编辑器叠加层共用）：
  四角连续反解取 min/max（正交/等距仿射 ⇒ 精确；错位按行分段 ⇒ 留 1 格余量）；
  **空区间约定 `X1 < X0`**（调用方的循环自然不执行）。
- **编辑入口**：检查器「瓦片集」上方的**朝向**下拉 → `TileMap.SetOrientation(...)`
  （重算居中 + 失效内容缓存 + 广播 `DataChanged`，碰撞产物随之重建）。直接改 `Data.Orientation` 会漏掉这三步。
- **持久化**：`.setmx` 头写 `(int)Orientation`（v5 起就有，无需升版本）；编辑器 XML 的**可选**
  `orientation` 属性（枚举名，缺省正交 ⇒ 老文件零迁移）。
- **已知边界**：Tiled 的 `staggeraxis` / `staggerindex` / `hexsidelength` **未建模** ——
  引擎固定为 `axis=Y、index=Odd、hexSideLength=0`（= 上面那套行步进）；WinForms 瓦片地图编辑器没有朝向 UI
  （其 XML DTO 也不写 `orientation`），故 `.xml → .setmx` 往返仍会回到正交。

## 节点变换（缩放 / 旋转）：渲染必须与碰撞同源

瓦片地图的格几何定义在**节点本地空间**（未缩放、未旋转），世界位置统一由
`TileProjection.NodeLocalToWorld / WorldToNodeLocal` 给出：

```
世界 = nodeWorld + R(θ) · ((本地 − nodeWorld) ⊙ scale)
```

- **为什么必须只有一份**：`RigidBody2D` 会把**节点的世界旋转**同步给物理体
  （`Body.Rotation = _mountNode.Transform.GetWorldRotation2D()`），而瓦片碰撞体是 TileMap 的**子节点**
  ⇒ 父级旋转同时作用于"子节点位置"和"每个盒子自身"。**渲染若漏掉旋转**，就会出现
  "画面是平的、碰撞是斜的"：角色沿看不见的斜面移动、卡住、站在空中不掉、每次落地高度都不同
  （实测事故：TileMap 节点被转了 −15.1°）。
- 走同一变换的五处（任何一处漏掉都会错位）：
  1. `TileMapRenderer.DrawTile` —— 位置绕节点原点旋转 + 精灵按同角度旋转（`origin` = 左上角）；
  2. `TileMapRenderer.ComputeVisibleTileRange` —— 世界→节点本地的**逆变换**做剔除（否则漏画/多画）；
  3. `TileMapRenderer.FillShadowTile` —— 旋转后矩形不再是矩形 ⇒ 一律走四顶点多边形；
  4. 编辑器：`TilemapPaintMath.ScaleWorld/UnscaleWorld`（格四边形与拾取）、`TilemapOverlay`
     的网格线/地图边框、`EditorOverlay` 的选中轮廓 ⇒ 否则"画面转了、网格/选框/点选没转"；
     （选中挂 `TileMapCollision2D` 的地图时，**橙色碰撞体轮廓**与**蓝色非碰撞层轮廓**同帧并存
     —— 历史缺陷：两段曾是 `if / else-if` 互斥，一旦产出碰撞体蓝轮廓就永不绘制；画了真实轮廓
     即 `return`，不再画兜底小方框）
  5. 世界口径的运行时 API：`TileMap.GetCellCenterWorld` / `GetCellQuadWorld`
     （对象生成、事件区多边形触发器）—— 漏转会让生成物/触发区留在未旋转的位置。
- **逐瓦片像素对齐在节点旋转时自动禁用**（该路径假定纯缩放+平移）；节点缩放时可见区间仍走
  "整图/补边"的保守路径（缩放+旋转组合不精细剔除，正确性优先）。
- 验证：ConsoleVerify **M8 段**（正解/逆解往返 6 角度 × 3 缩放、+90° 语义、旋转下可见区间覆盖
  视口中心对应的格、编辑器"格四边形中心 → 拾取"往返、以及"旋转确实改变几何"防止两处同时漏转）；
  真帧证据：`--tile-shot` 里把探针地图灌成真实地图并旋转 15° 截帧，网格线/边框/瓦片一起倾斜。

## 与存档集成（要点）

- **时序铁律**：进入场景时（不是保存时）就
  `map.SetSaveDirectory(system.GetSlotChunksDirectory(slot))`，否则游玩期间的脏块
  卸载不落盘。
- `SetData()` 末尾自动 `LoadOverrides()`（覆盖块 eager 装载；Streaming 模式已改为惰性，
  `LoadChunkInternal` 覆盖块优先）。
- 覆盖块（修改增量）数据进 `world.sav`（自包含），读档写回槽位目录 + 应用网格。
  详见 [13-save-system.md](13-save-system.md) 第 9 节与诊断
  `ReadSavedChunkManifest(slot)`。

参考实现：`TileMapDemoScene`（加载/渲染/画笔）、`TilemapChunkStressTestScene`
（分块流式压力 + F7 分块往返自检 + F8 整档往返自检 + 形状测试区）。