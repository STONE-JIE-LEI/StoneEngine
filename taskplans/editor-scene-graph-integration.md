# StoneEngine.Editor × 多场景/子场景 集成方案

> 目标：把引擎已有的 `Scene.AddSubScene` 子场景能力接入基于 ImGUI.NET 的编辑器，
> 让编辑器能**编排、预览、运行**「一个根场景 + N 层子场景」的组合场景。
> 约束：向后兼容（无子场景的旧 `.scene.json` 行为不变）、变更收敛可回滚、每阶段独立可构建可验证。

---

## 0. 实施进展

| 阶段 | 状态 | 交付物 | 验证 |
| --- | --- | --- | --- |
| **P0 格式与场景图装载** | ✅ 已完成 | `SceneDocument.SubScenes` + `SceneSubSceneRef`；`SceneDocumentGraph` / `SceneGraphNode`；`SceneDocumentGraphLoader`；`CurrentFormatVersion 1→2` | `verify-sceneassets`（含子场景往返 / v1 兼容 / 版本门控 / 旧 Nodes 迁移）**PASS** |
| **P1 运行时装配** | ✅ 已完成 | `SceneGraphAssembler`（原 `SceneAssetSceneBuilder` 泛化，带场景工厂）+ `SceneGraphBuildResult`；`SceneBuilder(registry, declaresMainCamera)`；`SceneAssetScene(..., isRootScene)` | `verify-scene-graph` 49 条断言 **PASS**（新增命令） |
| **P2 工作区模型（数据层）** | ✅ 已完成 | `SceneWorkspace`（活动场景 / 脏标记 / SaveAll / 另存为改写父引用）；`SceneGraphNode.SetDocument` | `verify-scene-workspace` 29 条断言 **PASS**（新增命令） |
| **P2b 编辑器接线** | ✅ 已完成 | `Workspace` 取代单 `Document`（`Document => ActiveNode.Document` 保 63 处调用点）；`SelectNode` 自动切活动场景；命令绑定场景节点；4 个脏标记 choke point；`SaveAllScenes` | 编辑器 `--selfcheck` 组合场景断言 **PASS** |
| **P3 编辑期建树与视口** | ✅ 已完成 | `EditorScene(createFreeCamera)`；`ReloadScene` 用同一装配器递归建树；`ScenePicker` 跨场景；Overlay/Gizmo 相机取根场景；`EditorScene.GraphNode` 跨场景反查 | `--selfcheck` 断言「仅根持自由相机 / 跨场景选择 / 子场景属性落子场景文档」**PASS**；负向验证确认护栏承重 |
| **P5 Play 模式** | ✅ 已完成（随 P2b/P3 一并做） | `StartPlay` 深克隆整张图（连 `SceneSubSceneRef`）→ 同一装配器 → `Change` | 同上（Play 与编辑走同一装配路径） |
| **P4 场景树 UI（管理动作）** | ✅ 已完成 | 层级面板场景列表（切活动场景 + 状态标注）；新增 `UI/ScenePanel.cs`（新建/添加子场景、移除引用、↑↓ 排序、启用禁用、清屏色覆盖）；`Workspace.AddSubSceneRef/RemoveSubSceneRef/MoveSubScene/SetSubSceneEnabled/SetSceneClearColor/RebuildFromMemory` | 编辑器 `--selfcheck` **场景管理 PASS**（增删/排序/启停 + 图与实况树同步重建）；`verify-scene-workspace` 22 条结构断言 |
| **P6 文档** | ✅ 已完成 | `docs/CodeWiki/16-scene-graph.md`（新增）；`15-editor.md`（场景面板 + 组合场景约定）；`README.md` 索引 | — |

### P4 实施期发现并修掉的两个真 bug

1. **`RebuildFromMemory` 丢脏标记**：图重建后节点实例是新的，而脏集合挂在工作区上 ——
   「改了但没保存」会被静默忘掉（下次「保存全部」漏场景）。已改为按**文档实例引用相等**迁移。
   由编辑器自检「添加引用后根场景未标脏」抓出。
2. **`SceneSubSceneRef.Enabled` 文档与实现不符**：`Enabled = false` 的文档承诺是「连同整棵子树
   不参与装配」，但只有图的 `EnumerateEnabled` 剪枝了，`SceneGraphAssembler.CollectAssembled`
   直接遍历 `Children` 根本不看 `Enabled` —— **禁用只在列表里生效、在实际场景树里不生效**。
   已在装配器补上剪枝 + 至少一处可见告警，并给 `verify-scene-graph` 补了 5 条断言防止回归。
   由编辑器自检「禁用后编辑场景树未收缩」抓出。

### 当前用户可见的中间态

**组合场景全链路已打通**：编辑器能装载、显示、编辑、保存、播放组合场景，
子场景节点会一起渲染、跨场景可拾取可选中，层级面板顶部或场景面板可切换当前编辑的场景，
场景面板可做增删/排序/启停/清屏色。

唯一仍未做的：**编辑期"临时隐藏"某个子场景**（纯 UI 瞬态、不落盘）。当前 `Enabled` 是语义开关
（禁用后运行期也不加载），不适合当"临时收起"用 —— 需要的话应另做一个不落盘的瞬态可见性状态。

### 实施期发现并修掉的两个真问题

1. **`tools/StoneEngine.Scaffold` 长期编译不过**（8 个 `CS1061`）。
   `VerifySceneAssetsRoundTrip` 是 Root 重构后遗留的僵尸代码，仍在用已被删除的 `doc.Nodes` API。
   该工具不在 `src/StoneEngine.sln` 内（有独立 `.slnx`），所以主解决方案构建**照常 0 错误**，
   回归通道烂掉却没人发现 —— 文档里承诺的 `verify-sceneassets` 实际根本跑不起来。
   已修：`doc.Nodes` → `doc.Root.Children`。**这是 P0/P1 能被验证的前提。**
2. **主相机选举歧义（D8）比我预估的更深**，见下方 D8 —— 最终必须落在引擎层修。

### 与初版方案的偏差

| 偏差 | 原因 |
| --- | --- |
| `SceneSubSceneRef.Visible` → `Enabled`，并新增禁用的**整棵子树剪枝**语义 | 「作者临时收起」与「语义上禁用」是两个概念，混在一起会产生「隐藏了但仍在初始化」的歧义（见 D9） |
| 最初只打算在 `SceneBuilder` 里中性化子场景主相机 | 负向验证证明治标不治本（见 D8），改为引擎级 `Scene.DeclaresMainCamera` |
| `SceneWorkspace` 从 Editor 移到 `StoneEngine.SceneAssets` | 这些语义（活动场景/脏标记/落盘）与 UI 无关；放引擎侧才能**不依赖图形设备**回归验证（编辑器工程脚手架引用不到） |
| 装载器改为缓存**文件文本**而非文档实例 | 否则同一文件被两处引用会共享同一个 `SceneDocument`，两个场景的编辑互相串改（见 D10） |
| **未**引入 `SceneNodeRef(SceneId, Guid)` 类型，改为「`SelectedNodeGuid` + 选中即切活动场景」 | 引入新选择类型要动 63 处调用点；而「选中节点 ∈ 活动场景」这条不变量成立后，检查器/命令栈/属性读写仍只需认活动文档。改动面小一个数量级，且语义更接近 Unity |
| `SceneAssetSceneBuilder` 泛化为 `SceneGraphAssembler`（带场景工厂） | 编辑器的编辑场景树也需要同一套递归建树；否则「运行时一套、编辑器手写一套」会有两处真相（P3 直接复用，Play 也复用） |
| `DocSnapshotCommand` **不**改为 `(SceneId, before, after)`，改为在构造时绑定场景节点 | 命令栈记录的是文档快照，而节点实例才是「换哪份文档」的落点；绑定节点的改动面远小于给每个命令加 SceneId 字段 |

---

## 1. 勘察结论

### 1.1 引擎侧：能力已完备，**不需要新增能力**

| 能力 | 位置 | 状态 |
| --- | --- | --- |
| 父子场景增删/查找/切换 | `Scene.AddSubScene` / `RemoveSubScene` / `SwitchSubScene` / `GetSubScene<T\|name>` | 已完成 |
| 父/子引用与显示语义 | `ParentScene` / `SubScenes` / `ActiveSubScene` / `VisibleSubScene` / `IsParticipatingInDisplay` | 已完成 |
| 生命周期级联 | `DoInitialize`→子、`DoLoadContent`→子、`DoUnloadContent`→子、`Freeze/Unfreeze/SetWait/Reset/Dispose/Exit` 全递归 | 已完成 |
| 跨场景遍历 | `Scene.EnumerateAllNodesRecursive` | 已完成 |
| 跨场景渲染收集 | `RenderManager.CollectRenderablesFromScene`（主场景 + 全部后代子场景合并 → 按 Layer 统一排序分桶） | 已完成 |
| 跨场景相机选举 | `SceneManager.FindHighestPriorityMainCamera`（`EnumerateAllNodesRecursive` + `MaxBy(Priority)`） | 已完成 |
| 清屏色链式解析 | `Scene.EffectiveScreenClearColor`（沿 `VisibleSubScene` 链**最深优先**） | 已完成 |
| 渲染数据失效联动 | `AddSubScene`/`RemoveSubScene` 末尾 `NotifyMarkableInvalidates()`；`RenderManager` 即 `IMarkableInvalidate` | 已完成 |

### 1.2 编辑器侧：**零子场景概念**，全部工作量在此

| 现状 | 位置 | 问题 |
| --- | --- | --- |
| 单 `Document` + 单 `SceneFile` | `EditorApp.Document` / `SceneFile` | 无法同时持有根场景与子场景文档 |
| `ReloadScene()` = `Scenes.Change(new EditorScene(...))` | `EditorApp.ReloadScene` | 替换式，每次结构变更整棵场景重建，无场景树概念 |
| 每实例必建 `EditorCamera`（Tag=MainCamera，Priority=100000） | `EditorScene.Initialize` L59-63 | 多实例会互抢渲染相机（`MaxBy` 并列时无确定语义） |
| `Project.Scenes` 仅扁平文件名清单 | `EditorProject.Scenes` | 无父子关系；只在打开工程时打开第 0 个（L1076-1081） |
| `SceneDocument` 无子场景引用字段 | `SceneDocument` | 格式层无法表达组合场景 |
| 拾取/叠层/Gizmo 以「那一个 EditorScene」为相机来源 | `ScenePicker` / `EditorOverlay` / `GizmoController` | 需拆开「相机宿主」与「节点所属场景」两个概念 |
| `Document` 被 20+ 处直接引用 | `EditorApp` 全文 | 需引入 `ActiveDocument` 别名保持调用点稳定 |

**结论**：无引擎改动需求（最多补 1–2 个只读便捷 API）；改动集中在
`src/StoneEngine.SceneAssets`（格式 + 装配）与 `StoneEngine.Editor`（工作区 + UI + 视口）。

---

## 2. 设计决策

### D1 子场景的持久化载体 —— **推荐 A：内嵌 `.scene.json`**

| 方案 | 做法 | 优点 | 缺点 |
| --- | --- | --- | --- |
| **A（推荐）** | `SceneDocument` 新增 `SubScenes: List<SceneSubSceneRef>`，每项存**相对路径** | 一个场景文件自洽；运行时加载根文件即得完整组合场景；编辑器/运行时共用一份格式；贴合引擎 Scene 实例树语义 | 需要递归加载与环检测 |
| B | 只在 `.smgproj` 维护场景图，`SceneDocument` 不变 | 对现有文件零风险 | 场景文件不自洽；运行时也得读编辑器工程文件 |

选 A：Terraria-like 游戏运行期必须有「关卡子场景 + UI 子场景」的组合，运行时入口必须是一个场景文件。

### D2 引用语义 = **路径 + 实例化**

文件存相对路径，装载时**每个引用实例化一份独立 Scene**。理由：`Scene.AddSubScene` 强制
`subScene._parentScene == null`（一场景只能有一个父），同一文件被两处引用必须是两个实例。

### D3 编辑期相机 —— **只根场景有自由相机**

`EditorScene` 新增 `bool createFreeCamera = true`（默认 true → 旧行为不变）；构建子树时传 `false`。
理由：全局只有一个视口；`SceneManager` 用 `MaxBy(Priority)` 选举，并列时语义不确定，必须靠「唯一」消除歧义。
视口、拾取、叠层、Gizmo 的相机一律取自**根编辑场景**。

### D4 选择模型 —— `Guid?` → `SceneNodeRef`

引入 `readonly record struct SceneNodeRef(Guid SceneId, Guid NodeGuid)`。
`EditorApp.Document` 保留为 `ActiveDocument` 的别名属性 → 现有面板/命令代码调用点基本不动。

### D5 子场景顺序语义（需在实现时实测确认）

`SubScenes` 的 `Order` 决定 `AddSubScene` 的调用顺序。**注意**：渲染是跨场景合并后按
`Layer.Order` 统一分桶的，因此**子场景顺序不影响不同 Layer 之间的先后**；同 Layer 内的
先后由 `SharedComparer` 决定。实现时用两层 UI 实测确认，不要凭直觉在文档里断言。

### D6 不需要新文件类型

根 `.scene.json` 即入口；`Project.Scenes` 继续作为「工程已知场景清单」；
新增可选 `Project.StartupScene` 指向默认打开的根场景。

### D7 格式版本 —— `CurrentFormatVersion: 1 → 2`

新字段可空，读取 v1 **无需迁移**；现有版本门控（`doc.FormatVersion > CurrentFormatVersion` 抛异常）
会让旧运行时**响亮拒绝** v2 文件，而不是静默丢掉子场景 —— 这正是想要的行为。

### D8 主相机选举规则 —— **只根场景参与**（★ 必须做在引擎层）

现状：`Scene.Initialize` 在宿主注册了 `ICameraFactory` 时会**为每个场景**自动创建
`MainCameraNode`（`Tag="MainCamera"`、`Priority=999`）。模板游戏
（`templates/EmptyProject`、`EngineFunctionTestProject`）**都注册了** `Camera2DFactory`，
因此组合场景下会有 N 个同级优先级的相机并存，`SceneManager.FindHighestPriorityMainCamera`
的 `MaxBy(Priority)` 结果取决于节点遍历顺序 —— 没有确定语义。

> **实现期修正**：最初只打算在 `SceneBuilder` 里中性化「文档中写的 `MainCameraNode`」，
> 但负向验证（故意绕开护栏）显示子场景仍有 **5 个** `Tag=MainCamera` 相机 —— 因为那些节点是
> 引擎在 `Scene.Initialize` 里建的，不走 `SceneBuilder`。**只治标**。
> 最终改为引擎级开关：`Scene.DeclaresMainCamera`（`virtual`，默认 `true` 保持向后兼容）。

**已落地的规则**：

| 位置 | 行为 |
| --- | --- |
| `Scene.DeclaresMainCamera` | 新增 `virtual bool`，默认 `true`；`Scene.Initialize` 为 `false` 时**不建** `MainCameraNode`、不注册相机 |
| `SceneAssetScene.DeclaresMainCamera` | `override` → 由构造参数决定 |
| `SceneBuilder(registry, declaresMainCamera)` | 为 `false` 时把文档内 `MainCameraNode` 的相机标为 `"SubSceneCamera"`、`Priority=0` |
| `SceneSubSceneRef.DeclaresMainCamera` | 子场景若要自带主相机，在引用上显式开启 |

**为什么 Tag 用 `"SubSceneCamera"` 而不是 `null`**：`SceneManager.RegisterCamera` 与
`Scene.GetMainCamera()` 都是直接 `cam.Tag.Equals(...)`，Tag 为 `null` 会 NRE。

### D9 子场景开关字段名 —— `Enabled` 而非 `Visible`

`SceneSubSceneRef.Enabled`（默认 `true`）：`false` 表示该子场景**不参与装配** ——
编辑期不显示/不拾取，运行期也不加载，且**其整棵子树一并跳过**
（禁用一个场景意味着它不进场景树，其子场景无处可挂）。

之所以不叫 `Visible`：编辑期还有一个**纯 UI 层的临时隐藏**需求（聚焦编辑某个子场景），
那个是瞬态、不写盘。把「语义开关」与「作者临时收起」分成两个概念，避免出现
「隐藏了但仍在初始化」的歧义。

### D10 同一文件被多处引用 ⇒ 必须独立实例

`SceneDocumentGraphLoader` 缓存**文件文本**而不是文档实例，每个引用重新反序列化 ——
保证同一 `.scene.json` 被两处引用时是两份互不干扰的文档。
（引擎限制一个场景只能有一个父场景，共享文档实例会让两处的编辑互相串改。
自检已覆盖：`ReferenceEquals(decorViaLevel.Document, decorViaUi.Document) == false`。）

---

## 3. 分阶段实施计划

每阶段独立可构建、可验证；阶段间不交叉，可随时停下回滚。

### P0 — 格式与场景图装载（引擎侧 `StoneEngine.SceneAssets`）

**交付**

- `SceneSubSceneRef { string Path; string Name; int Order; bool Visible; bool DeclaresMainCamera; }`
- `SceneDocument.SubScenes : List<SceneSubSceneRef>`（默认空 = 原行为）
- `SceneDocumentGraph`：内存模型（根文档 + 子 `SceneDocument` 实例树 + 每节点来源文件路径）
- `SceneDocumentGraphLoader.Load(rootPath, registry)`：
  - 相对路径**相对引用方文件所在目录**解析
  - 环检测（装载访问栈；命中 → 告警并跳过该条引用，不抛）
  - 缺失文件 → 告警不抛（与 `SceneBuilder` 的告警哲学一致）
  - 同路径只读盘一次（缓存），但按引用实例化
- `CurrentFormatVersion = 2`

**验证**：`StoneEngine.Scaffold verify-sceneassets` 增补 —— 子场景引用往返、环检测、
缺失文件告警、v1 文件兼容读取。

---

### P1 — 运行时场景装配（引擎侧 `StoneEngine.SceneAssets`）

**交付**：`SceneAssetSceneBuilder.Build(game, graph, registry) → Scene`

- 先递归构造全部 `SceneAssetScene` 实例（**不连父子**）
- 再自底向上 `parent.AddSubScene(child)`（按 `Order` 升序）
- 返回根 `Scene`，**不**加入 `SceneManager`

**调用契约（必须写进 XML 注释）**

```csharp
var root = new SceneAssetSceneBuilder(registry).Build(game, graph);
game.Scenes.Change(root);   // 顺序不可颠倒：Add 会拒绝 ParentScene != null 的场景
```

`AddSubScene` 在父未初始化时只记录父子关系；父 `DoInitialize` 时自动级联子场景 init/load。

**验证**：新增 `StoneEngine.Scaffold verify-scene-graph`（无需图形设备）——
子场景数量与层级、`EnumerateAllNodesRecursive` 节点总数 = 各文档节点数之和、
`EffectiveScreenClearColor` 沿链解析、`Freeze`/`SetWait` 级联传播、相机选举只认根场景。

---

### P2 — 编辑器工作区模型（数据层已落地于 `StoneEngine.SceneAssets`，编辑器接线待做）

**已落地（P2 数据层）**

- `SceneWorkspace`：持有 `SceneDocumentGraph` + 活动场景 + 脏标记 + 落盘
  - `ActiveNode` / `ActiveDocument` / `ActiveFilePath`（`ActiveNode = null` 归一化为根节点）
  - `MarkDirty` / `MarkClean` / `IsDirty` / `HasUnsavedChanges` / `EnumerateDirty`
  - `SaveNode`（无路径或缺失占位则**拒绝**，不假装已保存）/ `SaveAll` / `SaveNodeAs`
  - `SaveNodeAs` 会**同步改写父场景引用里的相对路径**并标脏父场景，否则父 JSON 仍指向旧文件
  - `Reload()` 按「磁盘路径 → 面包屑标签」优先恢复活动场景

**待做（P2b 编辑器接线）**

- `EditorApp`：`Workspace` 字段；`Document` 退化为 `ActiveDocument` 的别名属性（63 处调用点不动）
- 选择模型 `Guid?` → `SceneNodeRef { SceneId, Guid }`
- `NewEmptyScene` / `OpenScene` / `ReloadScene` 改为操作 Workspace；`OpenScene` 支持
  「作为根场景打开」与「作为子场景挂到某场景下」
- `DocSnapshotCommand` 由单文档快照泛化为 `(SceneId, before, after)`，`Apply` 按 SceneId 定位文档

**验证**：编辑器 `--selfcheck` 增补 —— 工作区装载（根 + 1 子场景）、
结构命令往返后两个文档都正确、保存全部后重新加载图结构一致。
（数据层已由 `verify-scene-workspace` 覆盖，无需图形设备。）

---

### P3 — 编辑期场景树构建与视口

**交付**

- `EditorScene` 加 `bool createFreeCamera`（默认 true）
- `EditorApp.ReloadScene`：递归 `new EditorScene(..., createFreeCamera: isRoot)`（按 `Visible` 跳过隐藏场景）
  → 按 `Order` 依次 `AddSubScene` → `Scenes.Change(rootEditScene)`；保留现有相机状态回写逻辑
- `EditScene`（根，= `Scenes.Current as EditorScene`）保留；新增 `EnumerateEditorScenes(含子)`
- `ScenePicker.Pick(workspace, pos)` → 跨场景拾取：子场景 Order 高者优先，同场景内后序优先，
  跳过 `Visible == false` 的子场景
- `EditorOverlay` / `GizmoController`：相机取根场景；`FindSelectedLiveNode()` 改为
  在**选中节点所属场景**中查找
- 场景可见性切换：整树重建（沿用现有行为，零风险）；若实测性能不足，P6 再改为脏场景级增量重建

**验证**：`--selfcheck` 增补 —— 根 + 子场景构建后总节点数正确、子场景节点可被拾取并选中、
选中节点所属场景解析正确、只有根场景存在自由相机（子场景 `EditorCamera == null`）。

---

### P4 — UI：场景树 + 场景面板

**交付**

- `HierarchyPanel`：顶层由「`Document.Root`」改为「Workspace 根 → 每个场景一个分组节点」
  （显示场景名 / 相对路径 / 可见性 / 顺序），组内为节点树；点击设置 `ActiveNode` +
  更新选择；右键菜单分为「场景操作」与「节点操作」两组
- 新增场景面板：场景列表 + 添加子场景（从工程 `.scene.json` 选择或新建）+ 删除 +
  上移/下移（Order）+ 可见性勾选 + 清屏色覆盖 + 双击设为活动场景
- `InspectorPanel` / `ContentPanel` / 状态栏：统一改读 `ActiveDocument`；
  状态栏显示面包屑「场景：Main › Level › UI」
- `EditorUi` 菜单：文件 →「新建子场景」「保存全部场景」；视图 →「场景」面板
  （注意 `Ctrl+Shift+S` 已被「场景另存为」占用，保存全部另选快捷键）
- 快捷键：切换活动场景

**验证**：`--smoke=240` 冒烟不崩；手动走一遍「新建子场景 → 在其中加节点 → 保存全部 → 重开工程」闭环。

---

### P5 — Play 模式

**交付**：`StartPlay` 用 P1 的 `SceneAssetSceneBuilder` 构建整棵树 → `Scenes.Change(root)`；
`StopPlay` 还原编辑树。数据源用**编辑器内存快照**（支持未保存直接播放，与现状一致）。

**验证**：Play 中 `Scenes.Current.SubScenes` 层级正确、子场景节点参与更新与渲染、
停止后编辑树完整还原。

---

### P6 — 验证、文档、收尾

- Scaffold：`verify-sceneassets` 增补 + `verify-scene-graph`
- 编辑器 `--selfcheck` 全量增补（跨场景拾取 / 保存全部 / Play 装配）
- `docs/CodeWiki/15-editor.md` 更新 + 新增场景图章节
- 记忆归档

---

## 4. 风险清单

| # | 风险 | 影响 | 缓解 |
| --- | --- | --- | --- |
| R1 | 撤销栈由单文档泛化为多文档 | 容易漏改导致 Undo 跨场景错位 | P2b 集中改造 + 自检覆盖「结构命令往返后两文档都正确」 |
| R2 | 每次结构变更整树重建，N 层子场景成本 × N（含纹理/字体重复绑定） | 编辑大场景卡顿 | P3 先沿用，实测后再决定是否做脏场景级增量重建 |
| R3 | `SceneTextureBinder` / `SceneFontBinder` 对每个子场景重复 `Bind` | 资源重复注册 / 性能 | 在 P3 实测；必要时按 `IResourceManager` 已有句柄去重 |
| ~~R4~~ | ~~Play 时多场景 `MainCameraNode`（999）并存~~ | — | ✅ **已解决**：引擎级 `Scene.DeclaresMainCamera`；`verify-scene-graph` 断言「整棵树恰有 1 个 Tag=MainCamera 相机」并把 `ICameraFactory` 注册进测试宿主，负向验证确认绕开护栏即出现 5 个相机 |
| ~~R5~~ | ~~`AddSubScene` 与 `SceneManager.Add` 的调用顺序~~ | — | ✅ **已解决**：`SceneAssetSceneBuilder` 写死 `Build → Change` 契约，并把「Add 拒绝带父场景者」做成断言 |
| R6 | `SceneManager.SwitchTo` 只在切换时重选举相机 | 运行时动态挂子场景后相机不刷新 | P5 保证「先建树再 Change」；编辑器动态改树走整树重建 |
| R7 | 子场景顺序对同 Layer 绘制顺序的影响未实测 | 视觉叠加顺序不符预期 | 现在可测了：P4 的场景面板能改 Order，用两层 UI 子场景做 A/B（改顺序看叠加是否变化）后把结论写进 D5 |
| R8 | 缺失文件的子场景占位节点若被保存，会把「坏引用」洗成「空场景」 | 静默数据损坏 | ✅ 已防：`SaveNode` 对 `FilePath == null` 与 `IsMissing` 均拒绝写入；`verify-scene-workspace` 有断言 |

---

## 5. 不在本次范围

- 场景流式/异步加载子场景（engine 已有 `UnloadPolicy`，但不是编辑需求）
- 场景实例化参数化（prefab 式 override）
- 场景级依赖资源打包（.spak 方向另议）
- 场景热重载（编辑中外部改文件自动同步）
