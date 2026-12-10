# 集合清单与推进计划（Collection Inventory）

> 2026-12-02 全量盘点：引擎内所有集合型属性（`{ get` 与 `=>` 两种形式，共 140+ 处）。
> 判定口径见 `docs/COLLECTION-ACCESS.md`：**满足「事件 / 流控 / 封装」任意一条**即应使用专用集合类型。
> 本文按「已合规 / 待推进 / 例外」三组列出，并给出推进顺序。

## 一、已合规（10 项）

| # | 宿主 | 属性 → 集合类型 | 事件 | 流控 | 封装 |
|---|---|---|---|---|---|
| C1 | `Scene` | `Nodes` → `NodeTree` | — | 遍历期延迟队列 | `internal` + `Scene.CollectionAPI` |
| C2 | `Node` | `Children` → `NodeCollection` | Added/Removed | 遍历期延迟队列 | `internal` + `Node.CollectionAPI` |
| C3 | `Node` | `Components` → `ComponentCollection` | Added/Removed | `[Unique]`/`[Required]` 校验 | `internal` + `Node.CollectionAPI` |
| C4 | `SceneManager` | `ICollection<Scene>` | 3 个事件 | 历史栈 / 当前索引 / 相机选举 | 显式接口实现 + `AddScene/RemoveScene/ClearScenes` |
| C5 | `TileMap` | `Layers` → `TileLayerCollection` | 5 | GID/碰撞/分块同步 | `internal` + `TileMap.CollectionAPI` |
| C6 | `TileMap` | `Tilesets` → `TilesetCollection` | 4 | 同上 | `internal` + `TileMap.CollectionAPI` |
| C7 | `RenderManager` | `Renderers` → `RendererCollection` | 4（基类） | 同类型去重 / `[RequiredRenderer]` | `internal` + `RenderManager.CollectionAPI` |
| C8 | `RenderManager` | `RenderLayers` → `RenderLayerCollection` | 4（基类） | 全局图层注册同步 | `internal` + `RenderManager.CollectionAPI` |
| C9 | `Control` | `Controls` → `ControlCollection` | 4（基类） | Parent / ZOrder / Desktop 级联 + 防环 | **public（缝合入口）** |
| C10 | `InputSystem` | `Devices` → `InputDeviceContainer` | 4（基类） | 空设备/无名设备校验 | **public（查询入口）** |
| C11 | `ParticleSystem` | `Emitters` → `ParticleEmitterCollection` | 4（基类） | 空发射器校验 | `internal` + `ParticleSystem.CollectionAPI` |
| C12 | `PostProcessingRenderer` | `Effects` → `PostProcessingEffectCollection` | 3（Added/Removed/Cleared） | 去重 / 排序缓存失效 / 内置保留 | `internal` + `PostProcessingRenderer.CollectionAPI` |
| C13 | `ParticleCurve` / `ParticleGradient` | `Keys` → `IReadOnlyList<T>` | — | `AddKey/RemoveKeyAt/Clear` | 只读视图 + `internal RawKeys`（同程序集采样） |
| C14 | 四个静态注册表（Light / Shadow / Emissive / Normal） | `Entries` → `IReadOnlyCollection<T>` | Changed（Light） | Register/Unregister | 只读视图缓存（变更时失效，读零分配） |
| C15 | `Desktop` | `Controls` → `IReadOnlyList<Control>` | — | `AddControl/RemoveControl`（含 Desktop 递归传播） | 只读视图缓存 |

## 二、待推进（按优先级）

| 优先级 | 宿主 | 属性 → 现状类型 | 缺什么 | 处置方案 | 影响面 |
|---|---|---|---|---|---|
| ~~P0~~ ✅ | `ParticleSystem` | `Emitters` → `ParticleEmitterCollection` | 已完成：事件 + 校验 + internal + 分类 API | `ParticleSystem.CollectionAPI.cs` 已落地 | EFTP 2 处已迁移 |
| ~~P1-①~~ ✅ | `PostProcessingRenderer` | `Effects` → `PostProcessingEffectCollection` | 已完成：补 Added/Removed/Cleared + 属性 internal + 分类 API | `PostProcessingRenderer.CollectionAPI.cs` 已落地 | 编辑器/Player 走 IVT |
| ~~P1-②~~ ✅ | `ParticleCurve` / `ParticleGradient` | `Keys` → `IReadOnlyList<T>` | 已完成：只读视图 + `RemoveKeyAt` + `internal RawKeys` | 编辑器曲线面板改用 `RawKeys`（IVT） | 采样路径零分配 |
| ~~P2-①~~ ✅ | `LightRegistry` / `ShadowCasterRegistry` / `EmissiveBakeRegistry` / `NormalBakeRegistry` | `Entries` → `IReadOnlyCollection<T>` | 只读视图缓存（变更时失效），强转 `IList.Add` 抛 `NotSupportedException` | 读路径零分配 |
| ~~P2-②~~ ✅ | `Desktop` | `Controls` → `IReadOnlyList<Control>` | 只读视图缓存；增删走 `AddControl/RemoveControl` | GUI 模块 |
| 例外（不改） | `TilemapObjectSpawner` | `GidToFactory` → `Dictionary<int, Func<Node>>` | 事件 | 判定为**配置映射**：可归例外，或补只读视图 | 瓦片对象生成 |
| 例外（不改） | `SceneBuilder` | `CreatedRoots` → `List<Node>` | — | 判定为**构建产物报告**：归例外 | 场景装配 |
| 例外（不改） | `ScriptComponent` | `ScriptFieldValues` → `IDictionary` | — | 判定为**序列化回填**：归例外（可补只读视图） | 脚本绑定 |

## 三、例外清单（明确不套用集合规范）

| 类别 | 代表 | 理由 |
|---|---|---|
| **资产 / DTO** | `AnimationStateMachine.Parameters/States/Transitions`、`AnimClipDefinition.Frames/Events/Tracks`、`TileMapData.Layers/Tilesets`、`GuiTreeAsset.Children`、`CanvasShapeAsset.Shapes/Layers`、`PpefAsset.Parameters`、`PostProcessingSettings.Effects`、`ParticlePreset.Emitters`、`AssetManifest.assets`、`EngineSettings.Components` | 纯数据，随序列化读写 |
| **数据通道** | `EffectArrayParameterCollection`（每帧 `Clear`+`Add`）、`Tex2DMaterial.Parameters` | 高频重建，事件是纯开销 |
| **几何输入** | `RigidBody2D.PolygonVertices/LoopVertices`、`PolygonCollider2D.Vertices`、`LoopCollider2D.Vertices`、`TileCollisionProfile.Vertices`、`Shapes.LocalVertices` | 形状顶点是"输入参数"，物理构建时读取 |
| **框架契约** | `EngineGame.Components`（MonoGame `GameComponentCollection`） | 改可见性会破坏 MonoGame 集成 |
| **只读视图（已安全）** | `Scene.SubScenes`、`AnimationClip.Frames/Events/Tracks`、`TweenComponent.Tweens`、`RigidBody2D.CurrentContacts`、`RenderManager.CollectedRenderables`、`MeshBatch.Instances`、`PostProcessingEffectCollection.Ordered`、`TileCollectionEventArgs.Items`、`EventTrack.Events`、`Track.Keyframes`、`GuiBinding.Nodes`、`GuiPropertySchema.Options` | `IReadOnlyList<T>`，拿不到可变本体 |
| **属性元数据** | `ScenePropertyAttribute.SyncProperties`、`OnlyAcceptComponentAttribute.Types`、`SceneActionAttribute.RequiresAnyOf` | 特性参数，编译期常量 |

## 四、推进顺序建议

1. **P0 `ParticleSystem.Emitters`** —— 与 B1/B2 同构（新建专用集合 + 分类 API + IVT），预计一轮完成。
2. **P1 后处理集合补事件** —— 它已有流控，只缺事件；补完再收口属性。
3. **P1 粒子曲线/渐变的 Keys** —— 改成只读快照 + 语义增删，注意 `ParticleLifecycle` 采样路径要零分配。
4. **P2 注册表 / Desktop 的只读包装** —— 纯防御，改动小但收益有限，可批量处理。

## 五、给扩展 / 插件开发者的规则

未来写引擎扩展、编辑器插件、自定义组件时，按以下顺序判断新集合：

1. **是不是运行时结构？**（元素生命周期由引擎掌管、按帧/按事件维护）→ 否则按资产 DTO 处理，直接公开。
2. **改动它会不会让引擎进入不一致状态？** → 会 → 必须专用集合类型。
3. **需要事件 / 校验 / 外部安全封装吗？** 任一为是 → 继承 `StoneEngine.Core.EngineCollection<T>`，覆写
   `ValidateInsert/ValidateRemove/ValidateReplace`，并把集合属性设 `internal`，对外暴露只读快照与语义方法。
4. **API 放哪？** 不新建 `XxxAPI` 静态类——用 `partial` 分类挂到类型自身（`Xxx.CollectionAPI.cs`）。
5. **类型可见性？** 集合类型始终 `public`；**构造**看是否依赖宿主（无宿主 public，有宿主带 owner 或 internal）。
6. **不适用事件规范的两类**：资产/DTO（序列化数据）与数据通道（高频重建容器）。
