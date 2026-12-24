# 16. 组合场景（多场景 / 子场景）

模块：`StoneEngine.SceneAssets`（格式 + 装载 + 装配 + 工作区）。
引擎层 `Scene` / `SceneManager` / `RenderManager` 本身早已支持子场景，本页描述**组合场景的资产层**与两条硬约束。

## 主相机：三条等价声明（★ 2026-08-… → 2026-10-11 修正为"文档声明优先"）

引擎的主相机选举**只认 `ICamera2D.Tag == "MainCamera"`**（`SceneManager.RegisterCamera` /
`Scene.GetMainCamera` / `FindHighestPriorityMainCamera`；多个主相机按 `Priority` 抢占）。
把 Tag 打上去的途径有三条，**任一命中即可**：

1. 节点名 `MainCameraNode`（既有约定，引擎/模板自动建的默认相机就是它）；
2. **任意节点上的 `Camera2D` 勾选「主相机」**（`Camera2D.IsMainCamera`，`[SceneProperty]`，写的还是同一个 Tag）——
   "把相机挂到玩家节点上"这种最常见的做法从此在 Play 里也能选上；
3. 场景文档的 `SceneDocument.ActiveCamera`（活动相机节点名，按节点名匹配）。

★ **文档声明了主相机，宿主就不再自动创建默认主相机**
（`SceneAssetScene.DeclaresMainCamera = 构造参数 && !文档声明`）。为什么必须这样：宿主（模板游戏都注册
`ICameraFactory`）会让**每个声明主相机的场景**自动建一个 `Priority=999` 的 `MainCameraNode`，而文档里的相机
（`SceneBuilder` 打 Tag 时也会把 `Priority` 从 0 抬到 999）于是**同级并存两台**，
`MaxBy(Priority)` 的结果取决于节点遍历顺序 —— 表现为"编辑器里调好的相机，Play 里完全没生效 /
游戏不知道谁是主相机"。判据只看**文档**（构造时就持有），与"先 `base.Initialize` 还是先建树"的时序无关。

子场景（`declaresMainCamera: false`）里**任何**被标为主相机的相机（名字约定或组件属性）都会被中性化为
`SubSceneCamera` 且优先级归零 —— 子场景只提供内容，主相机由根场景提供。

回归：Scaffold `verify-scene-graph` 的「主相机」一组（组件属性声明 / 名字约定不重复自建 / 子场景中性化）。

## 能力概览

一个「组合场景」= 一个入口 `.scene.json`（根场景）+ 递归引用的一组 `.scene.json`（子场景）。
运行时/编辑器都只需从入口文件出发，即可得到完整的场景树。

```
Main.scene.json
├── Level.scene.json        （Order 0）
│   └── Decor.scene.json     （Order 0）
└── UI.scene.json           （Order 20，相对路径 ../Shared/UI.scene.json）
```

## 数据格式

`SceneDocument` 新增可选字段 `SubScenes`；格式版本 `CurrentFormatVersion = 2`。

```jsonc
{
  "FormatVersion": 2,
  "Name": "Main",
  "UsePhysics": true,
  "SubScenes": [
    {
      "Path": "Level.scene.json",   // 相对【引用方文档所在目录】，支持 ../
      "Name": "Level",              // 显示名（空则用被引用文档的 Name）
      "Order": 0,                   // 装配顺序（升序）
      "Enabled": true,              // false = 不参与装配（连同整棵子树）
      "DeclaresMainCamera": false   // 是否允许本子场景声明主相机
    }
  ],
  "Root": { }
}
```

- **v1 文件可直接读**（新字段可空，无需迁移）。
- 反向保护：v2 文件被 v1 运行时打开时会被版本门控**明确拒绝**，而不是静默丢掉整棵子场景树 —— 这正是把版本号抬到 2 的目的。

### `Enabled` 的语义（★ 两处必须同时尊重）

`Enabled = false` 表示该子场景**连同整棵子树都不参与装配** —— 编辑期不显示/不拾取，运行期也不加载，
但**节点仍留在图里**（可随时恢复）。

这条规则必须由图和应用层**同时**实现，任一处漏掉就会出现「界面上禁用了、场景树里还在」：

| 位置 | 负责 |
|---|---|
| `SceneGraphNode.EnumerateAssembled()` / `SceneGraph.build.EnumerateEnabled()` | 枚举剪枝（UI 列表、计数用） |
| `SceneGraphAssembler.CollectAssembled()` | **实际装配**时剪枝（这条最容易漏 —— 曾经只做了上面那条） |

**禁用是一个"作者级开关"，不是"临时收起"**：编辑期想临时聚焦某个子场景，不要写 `Enabled = false`
（那会连运行期也不加载）；临时可见性应做成不落盘的瞬态 UI 状态。

## 装载：`SceneDocumentGraphLoader`

```csharp
var graph = new SceneDocumentGraphLoader().LoadFromFile("Scenes/Main.scene.json");
// graph.Root          → SceneGraphNode（根）
// graph.Count         → 场景总数（含根）
// graph.Warnings      → 缺失文件 / 环形引用 / 超深 等告警（不抛）
// graph.EnumerateEnabled() → 实际参与装配的节点（禁用的子树一并跳过）
```

容错策略（与 `SceneBuilder` 一致：**部分损坏的工程仍能打开并修复**）：

| 情况 | 行为 |
|---|---|
| 引用的文件不存在 | 生成 `IsMissing` 占位节点（`FilePath = null`，保留 `ReferencedPath`）+ 告警 |
| 环形引用 | 命中装载路径栈 → 跳过该引用 + 告警（不无限递归） |
| 嵌套超过 32 层 | 截断 + 告警 |
| 空路径 | 跳过 + 告警 |

两条容易写错的地方：

- **同一文件被多处引用 = 各自独立的文档实例**。装载器缓存的是**文件文本**而非文档实例
  （引擎限制一个场景只能有一个父场景；若共享实例，两处的编辑会互相串改）。
- **`SceneGraphNode.Depth` 沿 `Parent` 链实时计算**，不是在挂树时赋值 ——
  装载是「先递归建子节点、再挂到父上」，赋值式会让孙节点按错误的父层深算出结果。

## 装配：`SceneGraphAssembler`

```csharp
var result = new SceneGraphAssembler(registry).Build(game, graph);
game.Scenes.Change(result.Root);      // ← 顺序不可颠倒
```

**★ 顺序铁律**：`SceneManager.AddScene` 会拒绝 `ParentScene != null` 的场景。因此必须
**先**用 `AddSubScene` 把子场景挂到父上（此时所有场景都未初始化，只是登记父子关系），
**再**把整棵树的**根**交给 `SceneManager`；根场景 `DoInitialize` 时会自动级联初始化/加载全部子场景。

场景工厂可替换：默认产出 `SceneAssetScene`（运行时）；编辑器传入自己的工厂即可复用同一套装配逻辑
（`new SceneGraphAssembler(registry, node => new EditorScene(...))`），避免「运行时一套、编辑器又手写一套」。

## ★ 主相机唯一性（组合场景最容易踩的坑）

注册了 `ICameraFactory` 的宿主（模板游戏都注册 `Camera2DFactory`）会让**每个场景**自动获得一个
`Tag = "MainCamera"`、`Priority = 999` 的相机。组合场景下多个同级优先级的相机并存时，
`SceneManager.FindHighestPriorityMainCamera` 的 `MaxBy(Priority)` 结果**取决于节点遍历顺序** ——
没有确定语义。

解法是引擎级开关，而不是事后修补：

| 位置 | 规则 |
|---|---|
| `Scene.DeclaresMainCamera`（`virtual`，默认 `true`） | 为 `false` 时 `Scene.Initialize` **不建** `MainCameraNode`、不注册相机 |
| `SceneAssetScene.DeclaresMainCamera` | `override`，由构造参数决定（装配器按 `node.DeclaresMainCamera` 传入） |
| `SceneBuilder(registry, declaresMainCamera)` | 为 `false` 时把**文档里写的** `MainCameraNode` 中性化为 `Tag = "SubSceneCamera"`、`Priority = 0` |
| `SceneSubSceneRef.DeclaresMainCamera` | 关卡子场景确实要自带相机时，在引用上显式开启 |

> Tag 用 `"SubSceneCamera"` 而**不是 `null`**：`SceneManager.RegisterCamera` 与
> `Scene.GetMainCamera()` 都是直接 `cam.Tag.Equals(...)`，Tag 为 `null` 会 NRE。

## 工作区：`SceneWorkspace`（编辑/工具用）

在图上补上「活动场景 + 脏标记 + 落盘」：

```csharp
var ws = SceneWorkspace.Load("Scenes/Main.scene.json");
ws.ActiveNode = ws.Root.Children[0];      // 切到 Level
ws.MarkActiveDirty();
ws.SaveAll();                              // 写回各自 FilePath
ws.SaveNodeAs(ws.ActiveNode, @"D:\x\Lv2.scene.json");  // 另存为（同步改写父引用相对路径）
```

- `SaveNode` 对「尚无磁盘路径」与「缺失占位节点」**拒绝写入** —— 否则会把
  「引用一个不存在的文件」静默洗成「引用一个空场景」。

### 结构操作 vs 重建图 —— `Reload()` ⚠️ / `RebuildFromMemory()` ✅

子场景引用（增删 / 排序 / 启用 / 清屏色）只是一段文档数据，**图的层级是从它递归推导出来的**，
所以改完必须重建图。工作区提供两条路径，**语义完全不同**：

| 方法 | 行为 | 何时用 |
|---|---|---|
| `RebuildFromMemory()` | 复用<b>内存中</b>的文档实例，只为新出现的引用去磁盘装载；**脏标记跟着迁移** | ✅ 场景结构变更（增删/排序/启用） |
| `Reload()` | 重新读盘 | ⚠️ **会丢掉所有未保存改动**（含刚加但未落盘的新引用）。只在确实想丢弃内存状态、或外部改了文件时用 |

结构操作 API：

```csharp
ws.AddSubSceneRef(parent, sceneFilePath, name, order);   // 追加引用（自动算相对路径 + Order）
ws.RemoveSubSceneRef(node);                              // 移除引用（不删磁盘文件；根不可移除）
ws.MoveSubScene(node, -1 /*or +1*/);                     // 兄弟间换位，并把 Order 重写为 0/10/20…
ws.SetSubSceneEnabled(node, false);                      // 连同子树不参与装配
ws.SetSceneClearColor(node, Color? /*null = 继承*/);
```

> 图重建后**节点实例会换** —— 调用方必须清掉选择状态与撤销栈里对旧节点的引用，
> 否则会改到已经不在图上的游离文档。
- `Reload()` 重建工作区并按「磁盘路径 → 面包屑标签」优先恢复活动场景。

## 验证（无需图形设备）

```bash
dotnet run --project tools/StoneEngine.Scaffold -c Debug -- verify-scene-graph
dotnet run --project tools/StoneEngine.Scaffold -c Debug -- verify-scene-workspace
```

`verify-scene-graph` 覆盖：递归装载 / 跨目录相对路径 / 环检测 / 缺失占位 / 同文件多引用=多实例 /
Order 升序装配 / 缺失子场景跳过 / 禁用子树剪枝 / 装配契约（Add 拒绝带父场景者）/
级联初始化与 `Freeze` / 清屏色沿子场景链最深优先 / **整棵树恰有 1 个 `Tag=MainCamera` 的相机**。

`verify-scene-workspace` 覆盖：活动场景切换与回退 / 脏标记 / `SaveAll` 落盘 /
重载保留活动场景 / 另存为改写父引用 / 拒绝写入无路径与缺失节点。

编辑器侧另有 `StoneEngine.Editor.exe --selfcheck --smoke=90` 的组合场景断言
（编辑场景树只让根持自由相机、跨场景查找与选择、子场景属性落到子场景文档并落盘）。
