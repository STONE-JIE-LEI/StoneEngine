# 集合访问边界与集合类型规范（Collection Boundary & Design Rules）

> 2026-12-01 起，引擎内**所有承载运行时结构的集合**统一按本文规范实现。
> 改集合可见性、新增集合属性、新增集合类型之前先读这里。

## 一、什么时候必须用专用集合类型

引擎自实现的集合有三类需求：

1. **变更要能被订阅** —— `Added` / `Removed` / `Replaced` / `Cleared` 事件；
2. **底层要能控制操作流程** —— 覆写 `InsertItem` / `RemoveItem` / `SetItem` / `ClearItems`，
   在钩子里做校验、去重、级联同步；
3. **用户不能直接操作元素** —— 属性 `internal`，对外只给只读快照与语义方法。

**只要满足其中任意一条**，就应当使用专用集合类型（`XxxCollection`），
**不允许**用裸 `List<T>` / `Dictionary<TKey,TValue>` 直接作为公开属性。

> 实践中：**继承 `StoneEngine.Core.EngineCollection<T>` 即默认满足第 1 条**
> （基类内置四个事件 + `ValidateInsert/ValidateRemove/ValidateReplace` 三个校验钩子）。
> 现有集合（`NodeCollection` / `ComponentCollection` / `TileLayerCollection` …）
> 已有自己的事件与订阅方，不强制迁移；**新建集合优先用基类**。

补充约定：

- **结构变更走语义方法**，不把 `Clear()` / `RemoveAt()` 这类裸集合操作给外部。
- **`internal` 边界 = 引擎仓库 + 官方工具**。`InternalsVisibleTo` 只放行引擎模块与
  Editor / TilemapEditor / ConsoleVerify / Scaffold；**脚本程序集 `StoneEngineScripts`
  与模板游戏（`EmptyProject` / `GameDemo`）永不加**。
- **资产 / DTO 例外**：纯数据容器（`AnimClipDefinition.Frames`、`GuiTreeAsset.Children`、
  `TileMapData.Layers`、`PostProcessingSettings.Effects`…）随序列化读写，不套用本规范。

### 补充：集合类型与构造可见性（2026-12-02）

**集合类型一律 public；构造可见性看是否依赖宿主**：

| 依赖 | 构造 | 例子 |
|---|---|---|
| 无宿主（纯容器） | `public` —— new 出来就是合法独立实例 | `InputDeviceContainer`、`EffectArrayParameterCollection`、`TileLayerCollection` |
| 有宿主（需要 owner 维护级联） | 带 owner 参数或 `internal` | `ComponentCollection(Node)`、`ControlCollection(Control)` |

理由：**类型可见性 ≠ 实例可达性**。类型 public 让外部能引用它（写扩展、反射、当参数类型），
"拿到引擎里那个实例"由属性可见性控制。反之，有宿主的集合若允许裸 `new`，
会产出没有父/没有 owner 的孤儿集合——行为退化且难排查。

**数据通道容器例外**：高频重建的传输容器（`EffectArrayParameterCollection` 每帧
`Clear()` + 批量 `Add`）**不套事件规范**——事件只会产生大量无用通知。
但类型仍保持 public：它出现在公开签名 `ILight2D.WriteToEffect(...)` 的参数里，
自定义灯光必须能看到并写入。

## 二、API 归属规范（不建 `XxxAPI` 静态类）

**集合 API 挂在元素/宿主类型自身**，用 `partial` 分类文件组织，不再建 `NodeAPI` /
`ComponentAPI` / `TilemapAPI` 这类独立静态类。

| 文件 | 内容 |
|---|---|
| `Nodes/Node.CollectionAPI.cs` | `partial class Node`：实例 `GetChildren/ChildCount/GetChildAt/GetComponents<T>/HasComponent<T>/ComponentCount/AddComponent(IComponent)/ClearComponents`；静态 `Find/FindByName/FindById/FindByGuid/All/Count/Create/Attach/ForEach` |
| `Scene.CollectionAPI.cs` | `partial (abstract) class Scene`：`GetNodes/NodeCount/FindNode/FindNodeByName/FindNodeById/FindNodeByGuid/ContainsNode/ClearNodes/SetRoot/ForEachNode` |
| `TileMap.CollectionAPI.cs` | `partial (sealed) class TileMap`：`GetLayers/LayerCount/GetTilesets/TilesetCount/GetTilesetAt` |

命名规则：

- **实例方法**用于"操作自己"（`node.GetChildren()`、`map.GetLayers()`）；
- **静态方法**用于"操作某个场景/其它实例"（`Node.Find(scene, path)`、`Node.Create(scene, name)`），
  且**不与既有实例成员同名**（C# 不允许静态与实例同名，即使签名不同 → CS0102）。
  例：`Node.Children` 是 internal 属性，所以静态版叫 `Node.GetChildren(node)` 会冲突，
  改为实例方法 `node.GetChildren()`。
- 静态工厂保留显式 `Scene` 参数，**不提供隐式"当前场景"查找**（多场景下行为不明确）。

## 三、驱动面：核心类实现的是**内部**接口

2026-12-02 修正：核心类此前虽然拆出了 `IUpdatableDriver`（internal），但自己仍实现
MonoGame `IUpdateable` / 旧 `IFixedUpdateable`，`Update(GameTime)` 是 public ——
外部依然能直接调 `node.Update(gt)` 伪造帧驱动。现在改为：

| 类型 | 旧形态 | 现在 |
|---|---|---|
| `Node` | `IUpdateable`(MonoGame) + `IFixedUpdateable` + `public Update/FixedUpdate` | `IUpdatableSettings` + **显式实现** `IUpdatableDriver` / `IFixedUpdateDriver` |
| `NodeTree` | 同上 | `IUpdatableSettings` + **显式实现** 两个内部驱动接口 |
| `SceneManager` | `IFixedUpdateable` + `public FixedUpdate` | **显式实现** `IFixedUpdateDriver`（`Update` 仍是 MonoGame `GameComponent` 契约，无法收口） |
| `Scene` | `public virtual Update/FixedUpdate` | `protected internal virtual` —— 外部子类可重写，外部**不可直接调用** |
| **组件级**（`Animator` / `AnimationStateMachineComponent` / `TrackPlayer` / `TweenComponent` / `AudioSource` / `AudioListener` / `Camera2D` / `Camera3D` / `ParticleSystem`） | `Component, IUpdateable` + `public Update` | `IUpdatableSettings` + **显式实现** `IUpdatableDriver` |
| **系统级**（`PhysicsController` / `TriggerSystem` / `ScriptManager` / `RenderManager`） | `IFixedUpdateable` + `public FixedUpdate` | `IFixedUpdateableSettings` + **显式实现** `IFixedUpdateDriver` |
| `TileMapRenderer` | `public Update`（被 `TileMap` 直接调用） | `internal Update`（同程序集） |
| `Timer` / `UpdateableComponent` | 已显式实现 | 不变 |

### 初始化面（2026-12-02 收口）

`IInitializable` 之外新增内部驱动面 `IInitializableDriver`（internal），采用同一套「显式接口实现 + 子类覆写 Core」范式：

| 类型 | 旧 | 现在 |
|---|---|---|
| `Component` | `public virtual void Initialize()` | 显式实现 `IInitializable` + `IInitializableDriver`，子类覆写 **`protected virtual InitializeCore()`** |
| `Node` / `Scene` | `public virtual void Initialize()` | 同上（`Scene.InitializeCore` 仍是子类构建场景结构的入口） |
| 组件子类（`Animator` / `ParticleSystem` / `Camera3D` / `Sprite` / `Text` / `CanvasNode` / `PooledNode2D` / `UIDesktop` / `TileMap` / `TileMapRenderer` / `SceneAssetScene` / `ScriptBehaviourBridge` / `RigidBody2D`） | `public override void Initialize()` | `protected override void InitializeCore()` |
| 外部游戏/编辑器（`EditorScene` / `GameScene` / 各 Demo 场景 / `SkeletonScene` / `TimingProbeComponent` 等 22 个文件） | `public override void Initialize()` | `protected override void InitializeCore()` |

驱动链改为**两段式**（与 Update 同构）：先 `IInitializableDriver`（引擎组件），再 `IInitializable`（自定义组件），同一实例只驱动一次。

### 内容加载面（2026-12-03 收口）

同一范式：`IUsableContent`（public）之外新增 `IUsableContentDriver`（internal），两者都含 `LoadContent` + `UnloadContent`。

| 类型 | 旧 | 现在 |
|---|---|---|
| `Component` | `public virtual LoadContent/UnloadContent` | 显式实现两接口 + **`protected virtual LoadContentCore()` / `UnloadContentCore()`** |
| `Node` / `Scene` | 同上 | 同上 |
| 子类（`CanvasNode` / `Sprite` / `TileMapRenderer`） | `public override LoadContent()` | `protected override LoadContentCore()` |
| 外部（Scaffold 的 `TimingProbeComponent` 等） | `public override LoadContent()` | `protected override LoadContentCore()` |

`Node.InitializeComponentFully` 里同样是两段式；夜间修复的 `Component.LazyEnsureInitialized` 懒执行路径改调 `LoadContentCore()`（避免绕开标记）。

> 破坏性变更：外部直接调 `component.LoadContent()` / `node.UnloadContent()` / `scene.LoadContent()` 现在编译失败（CS1061）。

### GUI 控件驱动面（2026-12-03 收口）

控件虽然签名不同（`Update(GameTime, ref InputState)`），但驱动入口同样不能外露：

| 类型 | 旧 | 现在 |
|---|---|---|
| `Control.Update` | `public virtual` | **`internal`** + `protected virtual UpdateCore(...)` |
| `Control.Draw` | `public abstract` | **`internal`** + `protected abstract DrawCore(...)` |
| `Control.Render` | `public` | **`internal`**（绘制链入口） |
| `Desktop.Update` / `Desktop.Draw` | `public` | **`internal`** |
| `IControl` | 含 `Update` / `Draw` | **已移除**（驱动入口不进公开接口） |
| 23 个控件子类 | `public override Draw/Update` | `protected override DrawCore/UpdateCore` |

新增 `StoneEngine.GUI/AssemblyInfo.cs`：IVT 给 Editor / ConsoleVerify / Scaffold（编辑器宿主需要驱动桌面），
**不给**脚本与模板游戏。

**为什么**：把 `Update`/`Draw` 放公开接口或 public 方法上，等于允许任意代码手动推一帧 UI ——
伪造输入、重复绘制、绕过圆角作用域与裁剪栈、破坏焦点状态机。子类要写逻辑请覆写 `*Core`。

### 释放面（2026-12-03 收口）

`Component` / `Node` / `Scene` / `NodeTree` **不再实现 public `IDisposable`**，改用内部接口 `IEngineDisposable`：

| 类型 | 旧 | 现在 |
|---|---|---|
| `Component` | `public void Dispose()` | `void IEngineDisposable.Dispose()`（转发 `protected virtual Disposing(bool)`） |
| `Node` | `public void Dispose()` | `void IEngineDisposable.Dispose()`（转发 `protected virtual Dispose(bool)`） |
| `Scene` | `public void Dispose()` | 同上 |
| `NodeTree` | `public void Dispose()` | 同上 |

引擎内所有调用点改 `((IEngineDisposable)x).Dispose()`；`RenderableComponent<T>` / `UIDesktop` 上冗余的 `IDisposable` 声明一并移除。

**为什么必须收口**：`node.Dispose()` 会跳过「从父节点摘除 → 递归卸载子节点 → 退订事件」的收尾，
留下悬空引用；`component.Dispose()` 同理。这类操作只能由移除链触发。

**用户侧正确入口**：

| 意图 | 用这个 | 不要用 |
|---|---|---|
| 加入/移除场景 | `SceneManager.AddScene / RemoveScene` | `scene.Dispose()` |
| 加入/移除节点 | `Scene.Nodes.Add / Remove`、`node.RemoveChild()` | `node.Dispose()` |
| 加入/移除组件 | `node.AddComponent<T>()` / `node.RemoveComponent(comp)` | `component.Dispose()` |
| 临时停用 | `component.Enabled = false`、`node.Enabled = false` | `OnDisable()` |
| 卸载资源 | 引擎自动（场景切换 / 节点移除） | `LoadContent()` / `UnloadContent()` |

### 窗口尺寸收敛（2026-12-03）

`EngineGame` 构造末尾新增 `ClampWindowToDisplay()`：请求的后备缓冲若超出屏幕可用区（预留边框 24px / 标题栏+任务栏 96px），自动收敛。

修的是"编辑器看起来像全屏、看不到标题栏"：实测请求 1600×900，而屏幕只有 1463×914 ——
窗口外框超出屏幕后系统贴边摆放，标题栏被顶到屏幕外。收敛后为 1439×818。

判断规则：

- **驱动入口**（引擎按帧调用的入口）→ 显式接口实现 + `internal` 接口，双重不可见。
- **需要用户子类重写的生命周期**（`Scene.Update`）→ `protected internal virtual`：
  protected 让子类能重写，internal 让外部无法从实例上直接调。
- **MonoGame 框架契约**（`GameComponent.Update`）→ 无法收口，属于框架生命周期。

> 破坏性变更：外部 `Scene` 子类重写 `Update/FixedUpdate` 时必须写 `protected override`
> （原来写 `public override`）；`Node.Update` 在外部彻底不可见。

## 四、三层访问模型

| 层 | 外部能做什么 | 入口 |
|---|---|---|
| **内部结构**（`internal`） | 什么都不行（编译期不可见） | 引擎程序集内部靠 `InternalsVisibleTo` |
| **类型自身的 API** | 读 + 查 + 语义化结构变更 | `node.GetChildren()`、`scene.FindNode(path)`、`map.GetLayers()` |
| **只读快照**（`IReadOnlyList<T>`） | 只能读；拿不到内部集合本体 | 上述方法的返回值（内部已 `ToArray()`） |

## 四、已收口清单

| 位置 | 原形态 | 现状 | 外部替代 |
|---|---|---|---|
| `Scene.Nodes` | `public NodeTree` | `internal` | `scene.GetNodes()/FindNode(...)`、`Node.Find/All/ForEach` |
| `Node.Children` | `public NodeCollection` | `internal` | `node.GetChildren()/ChildCount/GetChildAt`；结构变更用 `AddChild/RemoveChild` |
| `Node.Components` | `public ComponentCollection` | `internal` | `node.GetComponents()/GetComponents<T>()/HasComponent<T>()/ComponentCount/AddComponent(IComponent)/ClearComponents` |
| `SceneManager.Add/Remove/Clear` | `public`（`ICollection<Scene>` 隐式实现） | **显式接口实现** | `AddScene` / `RemoveScene` / `ClearScenes`；激活用 `Push/Change/Goto` |
| `TileMap.Layers` | `public TileLayerCollection` | `internal` | `map.GetLayers()/LayerCount/GetLayer(i)/GetLayer(name)/GetLayersByMask/GetCollisionLayer` |
| `TileMap.Tilesets` | `public TilesetCollection` | `internal` | `map.GetTilesets()/TilesetCount/GetTilesetAt/FindTileset/FindTilesetForGid/FindBoundTileset` |
| `RenderManager.Renderers` | `public RendererCollection` | `internal` | `GetRenderers()/GetRenderer<T>()/GetRendererFor(renderable)` |
| `RenderManager.RenderLayers` | `public RenderLayerCollection` | `internal` | `GetRenderLayers()`；注册自定义图层用 `RenderLayer.RegisterCustom` |

## 五、尚未收口（按批次推进）

| 批次 | 目标 | 现状 | 前置工作 |
|---|---|---|---|
| **B1 ✅** | `TileMap.Layers/Tilesets` | 已有 5/4 个事件 + 完整流控钩子 | `TileMap.CollectionAPI.cs` 已落地 |
| **B2 ✅** | `RenderManager.RenderLayers` / `Renderers` | 两个集合已继承 `EngineCollection<T>`（获得四事件），属性已 `internal` | `RenderManager.CollectionAPI.cs` 已落地；`RendererCollection` 的同类型去重改为 `ValidateInsert` 钩子 |
| **B3 ✅** | `Control.Controls`（GUI） | `ControlCollection` 已继承 `EngineCollection<T>`；级联（Parent / ZOrder / Desktop）下沉到集合钩子 | **属性保持公开**（见下）——GUI 建树 API 是对标 WinForms 的公开契约 |
| **B4 ✅** | `InputDeviceContainer` / `EffectArrayParameterCollection` | 前者已继承 `EngineCollection<T>`（事件 + 空设备校验）；后者归「数据通道例外」，只加 key 校验 | 两者类型与属性**均保持 public**（输入查询入口 / 公开签名参数） |
| **不做** | 资产/DTO 的 `List<>` | 纯数据容器 | 见第一节「例外」 |
| **不做** | `EngineGame.Components` | MonoGame `Game` 框架契约 | 改可见性会破坏 MonoGame 集成 |

## 六、为什么不收口 GUI 控件集合（B3 的取舍）

`Control.Controls` **保持 public**，但 `ControlCollection` 已按规范升级（继承 `EngineCollection<T>` + 三个校验 + 级联下沉）。

理由：

- `Controls.Add(child)` 是 GUI 的**建树 API**，对标 WinForms 的公开契约，所有 UI 代码都这么写；收口只是让它换个写法，不增加任何安全性。
- 真正的风险不是"外部能拿到集合"，而是**两条入口行为不一致**：旧实现里 `AddControl` 会设 Parent / 分配 ZOrder / 传播 Desktop，
  而 `Controls.Add` 什么都不做 —— 拿到集合就能绕过全部级联。

因此采用「**缝合入口**」而不是收口：

| 旧行为 | 现在 |
|---|---|
| `AddControl(x)` 设 Parent + ZOrder + Desktop | `AddControl(x)` ≡ `Controls.Add(x)`（逻辑在集合钩子里） |
| `Controls.Add(x)` 什么都不做（父子关系错乱） | 同上，行为一致 |
| `RemoveControl(x)` 清 Desktop 但**不清 Parent** | `Controls.Remove(x)` ≡ `RemoveControl(x)`，**Parent 也置空**（修掉悬空父引用） |

集合钩子里的校验：空引用、自引用、跨桌面、已有其他父容器、祖先环 —— 全部拒绝。

代价：`Control` 增了一个 `protected Control()` 构造（把自身绑定为集合宿主）；`SetDesktopRecursive` 从 private 提升为 internal static。

## 七、判断新集合属性的三步

1. **它是不是运行时结构？**（元素生命周期由引擎掌管、按帧维护）→ 否 = 资产/DTO，保留公开。
2. **是否满足三条中任意一条？**（事件 / 流控 / 需安全封装）→ 是 = 专用集合类型 + 本规范。
3. **集合属性该不该公开？** 只要外部能拿到 `Collection<T>` 就能绕过维护 → 一律 `internal`，
   对外给快照方法 + 语义变更方法。

## 七、写法示例

```csharp
// ✅ 节点树
var node = Node.Create(scene, "Player");      // 静态工厂挂在 Node 上
parent.AddChild(node);                        // 实例方法（已有）
foreach (var child in parent.GetChildren()) { /* 快照，安全 */ }
int count = parent.ChildCount;
var found = Node.Find(scene, "Player/Weapon");

// ✅ 组件表
node.AddComponent(new Sprite());
var sprite = node.GetComponent<Sprite>();      // 单个（已有）
foreach (var c in node.GetComponents<Sprite>()) { }
if (node.HasComponent<Animator>()) { }
int n = node.ComponentCount;

// ✅ 场景栈
game.Scenes.AddScene(level);
game.Scenes.Push(pauseMenu);
game.Scenes.RemoveScene(level);

// ✅ 瓦片地图
int layerCount = map.LayerCount;
var layer = map.GetLayer(0);
foreach (var l in map.GetLayers()) { }
var tileset = map.FindTilesetForGid(3);
map.AddLayer(layerData);                      // 增删仍走语义方法
map.RemoveLayer(2);

// ❌ 编译期就过不了（internal / 显式接口实现）
node.Components.Clear();
node.Children.Add(other);
scene.Nodes.CreateNode("x");
map.Layers.Clear();
map.Tilesets[0] = null;
game.Scenes.Add(level);
```
