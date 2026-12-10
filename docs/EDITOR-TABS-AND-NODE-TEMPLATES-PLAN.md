# 编辑器体验优化方案：入口场景常驻标签 · 多标签编辑 · Node 模板（预制体）

> 状态：**设计稿（待确认后按阶段实现）**  
> 依据：2026-12-06 源码实测（文件:行号均来自当前工作树）  
> 关联：`docs/CANVASNODE-CONVENTIONS.md`（节点即渲染参与者）、`docs/GUI-COMPOSITE-PLAN.md`（资产即模板的先例）

---

## 0. 决策卡（TL;DR）

| 需求        | 核心决策                                                                  | 主要代价                                           | 验收口径                                   |
| --------- | --------------------------------------------------------------------- | ---------------------------------------------- | -------------------------------------- |
| ① 入口场景常驻  | 入口场景 = **不可关闭的固定标签**（`IsPinned`），全工程唯一；所有"打开场景"入口一律**不得替换**它，只能聚焦     | 需要把"工程打开时主动 OpenScene"改成"建固定标签"                | 关闭入口标签被拒；连开 5 个场景后入口标签仍在 index 0 且文档未变 |
| ② 拖拽多标签   | 标签对象 = **文档 + 视图状态快照**；全局**只有一个活场景**（`Scenes` 仍单例），切标签 = 快照 → 重建 → 恢复 | 切标签有一次整场景重建（目标 <120ms@1k 节点）；需按标签隔离撤销栈/选择/编辑会话 | 同文件重复拖拽不新增标签；A 相机/选择在切回后 Δ<0.001       |
| ③ Node 模板 | 磁盘 `.sntpl` 为**唯一事实源**；场景只在磁盘存"实例根 + 覆盖表"，**装载期展开**；覆盖表与模板属性**物理分离**  | 引擎需加模板装载器 + 打包依赖闭包；增加"内存展开 / 磁盘折叠"跨界规则         | 模板改属性 → 所有实例（含未打开场景）取值更新；被覆盖属性保持原值     |

三条不能被破坏的不变量（后面所有设计都服从它们）：

- **I-1** 同一场景文件在编辑器内**最多一个文档实例**（按规范化绝对路径去重）。
- **I-2** 场景文档**内存恒为展开态、磁盘恒为折叠态**；跨界只发生在 `SaveToFile` / `LoadFromFile`。
- **I-3** 属性写回**只有 `ApplyPropertySilent` 一个入口**（`EditorApp.cs:4582`），覆盖表也只在这里写。

---

## 1. 现状测绘（为什么现在做不了）

| 位置                                          | 现状                                                                                             | 阻塞点                                        |
| ------------------------------------------- | ---------------------------------------------------------------------------------------------- | ------------------------------------------ |
| `EditorApp.cs:325`                          | `public SceneWorkspace? Workspace { get; private set; }`                                       | 单例。一次只可能有一份场景文档，切换即整树替换                    |
| `EditorApp.cs:353`                          | `CommandStack Commands` 单实例                                                                    | 多标签后撤销会跨文档污染（撤销到别的场景的 Guid）                |
| `EditorApp.cs:6345`                         | `OpenScene(path)`：`Workspace = SceneWorkspace.Load(path)` → `Commands.Clear()` → `ReloadScene` | **破坏性替换**，无标签概念，必然顶掉入口场景                   |
| `EditorApp.cs:4936`                         | `EnsureProjectDefaultScene()` 打开 `EntryScene`                                                  | 打开工程只认一个场景；无"常驻"语义                         |
| `EditorApp.cs:2607`                         | `ReloadScene(preserveCamera)` 从 `Workspace` 重建                                                 | 相机状态只在重建瞬间从旧 `EditorScene` 抓取，没有"按标签保存"的载体 |
| `EditorApp.cs:5050`                         | `ConfirmDiscardUnsavedChanges` 只看 `Workspace.HasUnsavedChanges`                                | 多标签后必须按标签聚合，否则关标签会静默丢改动                    |
| `UI/ViewportPanel.cs:22`                    | 视口 = 单张 RT 图像，无标签栏                                                                             | 需求②的落点不存在，需新增 `SceneTabBar`                |
| `Engine/StoneEngine/SceneManager.cs:223`    | `Change(scene, policy)` 会 `Exit` 并销毁历史场景                                                       | **只能有一个活场景**；"每标签独立场景实例"不可行（结论：不并行多视口）     |
| `SceneDocument.cs:89`                       | `SceneNodeData` 只有 Name/NodeType/Guid/Properties/Components/Children                           | 无模板/覆盖字段，需求③无表达力                           |
| `Engine/.../SceneAssets/SceneBuilder.cs:90` | 文档 → Node 树，属性回填全走 `[SceneProperty]`                                                           | 好消息：模板可以直接复用这套（模板 = 迷你场景）                  |
| `Play/PlayBuildService.cs:107`              | 打包按引用闭包 **裁剪** Content                                                                         | 模板若不在依赖闭包里会被裁掉 → 运行时实例全变占位（最易漏的坑）          |

---

## 2. 目标模型

```
EditorProject (.smgproj, 磁盘)
   └─ 场景标签集合（持久化：LastOpenSceneTabs / EntryScene）
        ├─ SceneTab[0]  入口场景（IsPinned=true，不可关闭，默认激活）
        │     ├─ SceneWorkspace（该文件 + 其子场景图）  ← 文档
        │     ├─ CommandStack（本标签撤销栈）          ← 历史
        │     └─ TabViewState（相机/选择/编辑会话）     ← 视图
        ├─ SceneTab[1]  MainMenu.scene（拖拽新建）
        └─ SceneTab[2]  模板标签（.sntpl，kind=Template）
                          ↓ 只有 ActiveTab 参与装配
                    SceneManager.Scenes（唯一活场景）→ 唯一视口 RT
```

新增三类对象，职责单一：

- `SceneTab`：标签身份 + 文档 + 视图状态 + 撤销栈。
- `SceneTabManager`：打开/聚焦/关闭/去重/持久化，**唯一**的标签集合拥有者。
- `NodeTemplateService`：模板资产 I/O、实例化、覆盖读写、同步失效。

**兼容性技巧**：把 `EditorApp.Workspace / Commands / SelectedNodeGuid / Document / ActiveSceneNode / HasUnsavedChanges` 全部改为**转发到 `ActiveTab`**。这样 200+ 处调用点（检查器、层级、Gizmo、瓦片、画布、GUI 会话、自检）一行不改，行为自动按标签隔离。这是本方案能"低风险落地"的关键。

---

## 3. 需求①：入口场景常驻标签

### 3.1 数据

`EditorProject` 新增：

```csharp
/// <summary>上次会话打开的标签（相对 ScenesDir 或 Content 资产名；入口标签不写入，它恒由 EntryScene 推导）。</summary>
public List<string> LastOpenSceneTabs { get; set; } = new();

/// <summary>入口标签激活时是否强制回到入口场景的根（默认 true）。</summary>
public bool EntryTabResetsToRoot { get; set; } = true;
```

`SceneTab` 关键字段：

```csharp
public sealed class SceneTab
{
    public string Id { get; }                  // 稳定 id：entry | scene:<canonical> | tmpl:<asset>
    public TabKind Kind { get; }               // Scene | Template
    public bool IsPinned { get; internal set; }// 入口标签
    public string Title { get; set; }
    public string? CanonicalPath { get; }      // 场景文件绝对路径（模板标签为 .sntpl 路径）
    public SceneWorkspace? Workspace { get; set; }
    public CommandStack Commands { get; } = new();
    public TabViewState View { get; } = new();
    public Guid? SelectedNodeGuid { get; set; }
    public string? ActiveScenePathLabel { get; set; }  // 子场景面包屑（恢复活动子场景）
    public TabLoadState LoadState { get; set; }        // Ok | Missing | Error
    public string? LoadError { get; set; }
    public long TemplateStamp { get; set; }            // 模板标签：文件戳
}
```

### 3.2 生命周期规则

| 事件                                         | 动作                                                                                                                    |
| ------------------------------------------ | --------------------------------------------------------------------------------------------------------------------- |
| 打开工程                                       | ① 先建**入口标签**（`IsPinned=true`，`Kind=Scene`），`LoadState` 依文件存在性；② 再按 `LastOpenSceneTabs` 恢复普通标签（**后台打开，不抢焦点**）；③ 激活入口标签 |
| 入口场景文件缺失                                   | 标签仍在（红色标题 + "缺失"），视口显示引导页（"创建此场景" / "选择文件"），不阻塞其它标签                                                                   |
| 改入口场景（`SetEntryScene`，`EditorApp.cs:7467`） | 旧入口标签**解除固定**（变成可关闭普通标签）；新入口若已打开 → 置固定；未打开 → 新建固定标签并置顶                                                                |
| 关闭标签                                       | 固定标签：菜单项置灰 + 提示"入口场景常驻，请先更改入口场景"；中键关闭同样无效                                                                             |
| 关闭全部                                       | 跳过固定标签                                                                                                                |
| 打开场景（任意入口：菜单/文件面板/场景面板/拖拽）                 | **永远不替换固定标签**；同文件 → 聚焦；作为子场景被别的标签引用 → 聚焦该标签并定位子场景（I-1）                                                                |
| 只关闭普通标签到底                                  | 视口回落入口标签，**永不为空**                                                                                                     |

### 3.3 交互

- 标签标题：`● 入口 · Main.scene`（`●` 用 `*` 也行，注意字体只有中英 ASCII —— 见铁律表，`●` 不可用 ⇒ 用 `[入口]`）。**采用 `[入口] Main.scene`**。
- 置顶：固定标签恒在 index 0，`ImGuiTabBarFlags.Reorderable` 下用 `ImGuiTabItemFlags` 阻止拖动（固定标签不接受拖放排序：拖完由 `SceneTabManager` 复位）。
- 快捷键：`Alt+1` 回入口标签；`Ctrl+W` 关当前标签（固定则提示）。
- 状态栏：显示"标签 3 · 未保存 1 · 入口 Main.scene"。

### 3.4 边界

- 固定标签**不允许"另存为"入口文件名到别处后自动改入口**——另存为只影响该标签的 `CanonicalPath`；入口变更必须显式操作（避免误改启动配置）。
- 固定标签**允许**编辑、保存、改子场景引用；"常驻"只约束"关闭"与"被替换"。

---

## 4. 需求②：拖拽开标签 + 每标签独立上下文

### 4.1 打开/去重算法

```csharp
// SceneTabManager.OpenSceneTab(string path, bool focus = true)
1  key = Path.GetFullPath(path)                        // 规范化（大小写不敏感比较）
2  if (FindTabByPath(key) is { } t) { FocusTab(t); return t; }          // ① 同文件已开
3  foreach (tab in Tabs) if (tab.Workspace?.Graph.FindByFilePath(key) is { } node)
4      { FocusTab(tab); app.SetActiveScene(node); return tab; }         // ② 是别人的子场景
5  var tab = new SceneTab(key); LoadInto(tab);       // 失败 → LoadState=Error，标签仍存在
6  InsertAfterLastSceneTab(tab)                      // 固定标签之前不插；模板标签之后
7  if (focus) FocusTab(tab)
```

去重键是**规范化绝对路径**（`StringComparer.OrdinalIgnoreCase`），不是标题：`Data/Scenes/Main.scene.json` 与 `Scenes/Main.scene.json`（旧布局）解析后同键。

### 4.2 每标签视图状态（`TabViewState`）快照内容

| 字段                                     | 来源                                      | 用途             |
| -------------------------------------- | --------------------------------------- | -------------- |
| `CameraPosition` / `CameraZoom`        | `EditScene.EditorCamera`                | 切回时复位取景        |
| `SelectedNodeGuid`                     | `SelectedNodeGuid`                      | 切回重选（节点不存在则清空） |
| `ActiveScenePathLabel`                 | `Workspace.ActiveNode.PathLabel`        | 恢复编辑的是哪一层子场景   |
| `TileEdit`（`NodeGuid` + `ActiveLayer`） | `_tileEdit`                             | 瓦片模式不跨标签串味     |
| `GuiEdit`（`NodeGuid` + 设计缩放/平移）        | `_guiEditNodeGuid` + `GuiViewTransform` | GUI 编辑模式隔离     |
| `CanvasZoom`                           | `CanvasViewTransform`                   | 画布视图比例         |
| `CommandStack`                         | 见上（独立对象）                                | 撤销按标签隔离        |

> **不**快照：`ShowGrid/叠加层开关/吸附设置` 等属于工程偏好（已在 `EditorProject`），保持全局，不随标签漂移（否则用户会在切换标签时看到网格"莫名开关"）。

### 4.3 切换时序（必须照这个顺序）

```
1  FlushPendingEdits()            // 结束进行中的拖拽/输入框提交（否则半截写到新文档）
2  tabOld.View.Capture(app)       // 抓相机/选择/会话
3  tabOld.SelectedNodeGuid = ...
4  ExitSpecialModes()             // 退出瓦片编辑/GUI 编辑（会话已进 tabOld.View）
5  ActiveTab = tabNew
6  RestoreSubScene(tabNew)        // ActiveNode = 按 PathLabel 找回；找不到 → Root
7  ReloadScene(preserveCamera:false, restoreView: tabNew.View)   // 整树重建 + 相机复位
8  SelectedNodeGuid = tabNew.SelectedNodeGuid（节点不存在则 null）
9  ReplayCanvasSessionsOnly(tabNew)  // 只重放属于本标签文档的未保存画布快照（I-2 的局部版）
10 命令栈指针指向 tabNew.Commands（属性转发，无需动作）
11 记录 TabSwitchMs 诊断（目标 <120ms@1k 节点）
```

### 4.4 交互规则表（拖拽 = 唯一新增手势）

| 拖拽源                  | 落点              | 行为                                      |
| -------------------- | --------------- | --------------------------------------- |
| 项目文件面板 `.scene.json` | 视口标签栏（任意位置/空白区） | 打开标签；同文件已开 → 聚焦                         |
| 项目文件面板 `.scene.json` | 某个已存在标签         | 同文件聚焦；不同文件在末尾新开并聚焦                      |
| 场景面板行 / 层级面板场景树行     | 视口标签栏           | 同上（直接按 `FilePath`）                      |
| 内容面板 `.sntpl`        | 视口**图像**区       | 在世界坐标落点实例化模板                            |
| 内容面板 `.sntpl`        | 层级面板节点行/空白      | 作为该节点子节点（空白=根）实例化                       |
| 层级面板节点               | 视口标签栏           | **不支持**（不做"把节点变成场景"），显示"禁止"光标 + tooltip |

补充入口（同一 API）：

- 场景面板 / 层级场景树右键：`在标签页打开`。
- 项目文件面板双击 `.scene.json` → 打开标签（现在只有"在资源管理器打开"）。
- 文件菜单 `最近场景`（最多 10 条，来自 `LastOpenSceneTabs`）。

### 4.5 ImGui 实现要点（含本项目血泪铁律）

1. 标签栏放在**视口窗口内部顶部**（不新建窗口）⇒ `imgui.ini` 布局零迁移，用户现有停靠不变。
2. 标签 ID 用 `"Main.scene###tab:entry"`（`###` 后是稳定 id，显示只取前半）；否则两个同名标题会撞 ID 导致关错标签。
3. 脏标记用 `ImGuiTabItemFlags.UnsavedDocument`（原生小圆点，满足"UI 不用几何符号"铁律）。
4. **`BeginTabItem` 返回 false 时绝不能调 `EndTabItem()`**（与 `BeginCombo` 同一类错误；`EndTabItem` 只有 true 分支才配对）。参照 `AnimEditorPanel.cs:270` 的既有正确写法。
5. 关闭按钮：传 `ref open`，返回 false 后再做关闭（带脏确认）；不要在弹窗里关。
6. RT 尺寸计算必须移到**标签栏之后**（`GetContentRegionAvail()` 在 tabbar 之后才扣掉标签高度）；否则 `ViewportPanel` 里那条"设计分辨率 ≠ RT 尺寸"硬断言（`:93`）会在首次建 tabbar 时炸。
7. 拖放：`BeginDragDropTarget()` 挂在每个标签 item 与其后的 `InvisibleButton("##tab_tail", {剩余宽, 行高})` 上；`SetDragDropPayload("DSH_SCENE_TAB", ptr, 4)` + 静态字段传路径（照 `HierarchyPanel.cs:207` 的零拷贝做法）。空白区高亮用 `GetWindowDrawList().AddRectFilled`。
8. 中键关闭：`ImGuiTabItemFlags.NoCloseWithMiddleMouseButton` 用在固定标签上，普通标签保留默认中键关闭。

### 4.6 边界（明确不做）

- **不做并排多视口 / 每标签独立 RT**：`SceneManager.Change` 会销毁历史场景（`SceneManager.cs:223`），相机/物理/渲染器均是全局单例；并行多活的收益远小于风险。保留扩展点：`SceneTab.LiveSceneKey`（当前恒 null），未来若引擎支持多根场景再启用。
- **不做"同一文件多副本"**：违反 I-1，会造成保存覆盖。需要对比两处内容时用"另存为副本"。
- **不做标签拖出成独立窗口**（ImGui viewport 多窗口会与 RT 输入分流冲突）。

### 4.7 已知代价与缓解

| 代价                         | 缓解                                                                                                    |
| -------------------------- | ----------------------------------------------------------------------------------------------------- |
| 切标签 = 整场景重建                | 记录 `TabSwitchMs`；>250ms 时显示加载遮罩；纯查看需求走"只读标签"（Phase 4 可选：保留已装配 `EditScene` 于 `Scenes` 历史栈，用 `Goto` 复用） |
| `_canvasSessions` 全局池随标签增长 | 关闭标签时按文档 Guid 前缀清理（`RestoreUnsavedToLiveNode` 只对属于当前文档的会话生效）                                          |
| 撤销栈内存                      | 每栈上限（如 200 步）——现有 `CommandStack` 无限增长，本就该加                                                            |

---

## 5. 需求③：Node 模板（预制体）

### 5.1 资产格式 `.sntpl`（v1）

位置：`Data/Content/Templates/*.sntpl`（默认目录，允许任意 Content 子目录）。**纯 JSON，可 diff，可手编。**

```json
{
  "formatVersion": 1,
  "guid": "8f5c...",                         // 模板资产身份（跨会话稳定）
  "name": "Player",
  "description": "",
  "revision": 3,                             // 每次保存 +1（用于陈旧检测与日志）
  "savedUtc": "2026-12-06T12:00:00Z",
  "source": { "scene": "Scenes/Main.scene.json", "node": "Root/Player" },   // 溯源，仅供人看
  "root": {
    "Name": "Player",
    "Guid": "3f2c...",                        // ★ 模板内节点 Id（不是场景身份）
    "NodeType": "StoneEngine.Nodes.Node",
    "Properties": { },
    "Components": [ { "Type": "StoneEngine.Components.Transform", "Properties": { "Position": {"X":0,"Y":0,"Z":0} } } ],
    "Children": [ /* … 递归，同 SceneNodeData 结构 */ ]
  }
}
```

**关键复用**：`root` 与 `SceneNodeData` 完全同构 ⇒ 序列化/属性回填/必备组件补齐/旧档迁移全部走 `SceneBuilder` 已有逻辑（`SceneBuilder.cs:208`），模板不需要第二套节点解析器。

### 5.2 实例在场景中的表示


内存（展开态）里，实例就是**普通子树**，只是每个节点带标记：

```json
{
  "Name": "Player",
  "Guid": "a1b2...",                             // 实例根本体身份（随机，跨会话稳定）
  "TemplateAsset": "Templates/Player",           // 资产名（与纹理/动画同源，无扩展）
  "TemplateNodeId": "3f2c...",                   // 回指模板内节点 Id
  "IsTemplateRoot": true,
  "TemplateRevision": 3,                         // 装载时的模板版本（陈旧提示用）
  "TemplateOverrides": [
    { "NodeId": "9a11...", "Kind": "property",
      "Host": "StoneEngine.Components.Transform", "Name": "Position",
      "Value": { "X": 120, "Y": 0, "Z": 0 } },
    { "NodeId": "3f2c...", "Kind": "field", "Host": "$node", "Name": "Name", "Value": "Player1" }
  ],
  "Children": [ /* 只有"用户附件"在这里；模板自带子节点不落盘 */ ]
}
```

磁盘（折叠态）：实例根**只保留标记 + 覆盖表 + 用户附件**，模板派生节点整棵剥掉。

> 为什么把派生节点从磁盘剥掉：这是"模板更新能自动传播到**未打开**场景"的唯一干净办法。若把展开子树写进 `.scene.json`，模板一改就得批量重写磁盘上的所有场景（且不打开就永远是旧值）。

### 5.3 覆盖模型

| 项 | 规则 |
|---|---|
| 寻址 | `(实例根 Guid) + TemplateNodeId + Kind + Host + Name`。**不用路径下标**——模板增删节点后下标会错位 |
| 存放 | 只在**实例根**的 `TemplateOverrides`（单一表，去重键 = 上述四元组） |
| 写入点 | 唯一：`ApplyPropertySilent`（`EditorApp.cs:4582`）先问 `TryWriteOverride`；命中则**不写文档属性**，只写覆盖表 + 写 live + `MarkDirty` |
| 值语义 | `Value` 为 JSON 原值；显式清空（组件属性回退默认）存为 `Value: null`（有覆盖记录 ⇒ 语义是"移除该键"，无歧义） |
| 字段覆盖 | `Kind="field"`、`Host="$node"`：`Name / Enabled / TimeScale / TimeScaleMode`（场景里最常见的是给实例改名） |
| 读取 | 检查器读 live 组件（已是"模板值 + 覆盖"）。额外查询：`IsOverridden(...)` → 属性行显示 `[覆盖]` 小字 + 右键"还原为模板值"；tooltip 显示模板基准值 |
| 还原 | 单项：删覆盖记录 → `ReloadScene(preserveCamera)`（值回落）；全部：`RevertAllOverrides` 命令 |
| 撤销 | 覆盖写/还原都进**本标签**撤销栈（`ChangePropertyCommand` 的回调再走同一入口，天然对称） |
| 结构覆盖 | **v1 不支持**：模板派生节点不可删、不可重父化、不可增删组件（菜单置灰 + tooltip 说明"请用拆离实例"）。允许在实例根下加**附件子节点**（`TemplateAsset=null`） |

### 5.4 折叠 / 展开（跨界规则，必须严格执行）

```csharp
// 写盘唯一出口（SceneWorkspace.SaveNode → SceneAssetSerializer.SaveToFile）
public static void SaveToFile(SceneDocument doc, string path)
    => Write(path, NodeTemplateCodec.Deflate(doc));     // 只剥实例派生节点，不改 doc 本体

// 读盘唯一出口
public static SceneDocument LoadFromFile(string path, INodeTemplateSource? src = null, List<string>? warn = null)
    => NodeTemplateCodec.Inflate(RawLoad(path), src ?? DefaultSource, warn);
```

**铁律：撤销快照 / 深克隆绝不过这套编解码。**

```csharp
// DocSnapshotCommand.Clone 现状就是裸 JSON 往返（EditorCommands.cs:126）——
// 必须保持"裸往返"语义（展开态进、展开态出），否则每撤销一步就读一遍模板文件。
public static SceneDocument Clone(SceneDocument doc)   // 新：SceneDocumentCodec.Clone
    => JsonSerializer.Deserialize<SceneDocument>(JsonSerializer.Serialize(doc, opts), opts)!;
```

如果误把 `Clone` 接到 `SaveToFile/LoadFromFile` 上，症状是：**撤销一步 → 场景里所有模板实例被重新展开 → 覆盖表被保留但附件顺序错乱 → 且有可观测的 IO 抖动**（自检必须断言 `Clone` 期间模板源调用次数 = 0）。

`INodeTemplateSource` 两个实现：

| 环境 | 实现 | 说明 |
|---|---|---|
| 编辑器 | `FileTemplateSource(project.ContentDir)` | 直接读 `.sntpl`；带 mtime+size 缓存戳 |
| Player | `ResourceTemplateSource(IResourceManager)` | `Load<string>(assetName)`（`AssetCatalog.RegisterAll` 已把文本类按 `string` 建档） |

未配置源时：**响亮告警**（`[模板] 装载源未配置，实例《X》保留为占位`），而不是静默消失——这是"新子系统忘接线被静默禁用"的老坑（见 MEMORY 铁律）。

### 5.5 实例节点 Id 派生（确定性）

```csharp
public static Guid DeriveNodeId(Guid instanceRootGuid, Guid templateNodeId)
    => new(MD5(instanceRootGuid.ToByteArray() ‖ templateNodeId.ToByteArray())[..16]);
```

理由：

- 存档 / 脚本若按 Guid 引用实例子节点，跨会话必须稳定 ⇒ 不能用 `Guid.NewGuid()`。
- 复制实例 = 新实例根 Guid ⇒ 全部派生 Id 自动变化 ⇒ 无碰撞。
- 同一模板拖两次 ⇒ 两个实例根不同 ⇒ 子 Id 不同（自检断言）。

实例根 Guid 由 `Guid.NewGuid()` 生成一次并落盘。

### 5.6 同步策略（"模板更新 → 所有实例"）

| 事件 | 动作 |
|---|---|
| 编辑器内保存 `.sntpl` | ① 写盘（`revision+1`）；② 对所有包含该模板实例的标签置 `NeedsReload`；③ **活动标签立即**重建（保留相机），其它标签在激活时重建；④ Toast："模板《Player》已同步 N 个实例（3 个场景）" |
| 载入场景 | 自然取最新模板（折叠格式 ⇒ 无陈旧副本），零额外成本 |
| 外部改动模板（非本编辑器保存） | 装载/激活时比对 `FileStamp(mtime,size)`；不一致 ⇒ 失效缓存 + 重建 + Toast。**不在用户正输入时打断**：延迟到"下一次标签激活 / 显式刷新 / 保存场景前" |
| 模板删除 | 实例 → 占位节点（红色 `[模板缺失]`），保留实例根与覆盖表；检查器"模板"区块提供"重新指定模板…"（选另一个 `.sntpl`，按 TemplateNodeId 尽力匹配） |
| 模板改名/移动 | 按资产名解析失败 → 同上占位；提供"重链接"；Content 面板改名时**主动扫描并批量改写** `TemplateAsset`（照 `EditorApp.cs:764` 的"缺失模板批量替换"既有做法） |

冲突处理矩阵（同步时逐节点判定）：

| 模板侧变化 | 实例侧既有 | 处理 |
|---|---|---|
| 属性值变了 | 无覆盖 | 取新值 |
| 属性值变了 | 有覆盖 | **覆盖保持**（需求原文："覆盖项在同步时保持生效"） |
| 属性被删/改名 | 有覆盖 | 覆盖**停放**（保留在表里但不再应用），`DanglingOverrides` + 检查器红色条目 + "清理"动作 |
| 节点被删 | 有覆盖 / 有附件 | 覆盖停放；附件**上提到最近的存活祖先**（无则实例根），日志记录 |
| 节点新增 | — | 所有实例都出现（无覆盖） |
| 组件类型键失效（组件被删/改名） | 有覆盖 | 覆盖失效 + 告警（`UnknownTemplateHost`），不崩 |
| 节点 NodeType 变化 | 有覆盖 | 重新按新类型构建；覆盖按 Host 键重试，失败则停放 |

### 5.7 模板编辑 UX（**关键简化**：模板标签就是普通场景标签）

`NodeTemplateAsset.Root` 与 `SceneDocument.Root` 同构 ⇒ 模板编辑器不需要新面板：

1. 内容面板双击 `.sntpl`（或拖到标签栏）→ 打开 `Kind=Template` 的标签；内部把 `.sntpl` 转成 `SceneDocument`（Name=模板名，Root=模板 root）。
2. 层级/检查器/Gizmo/撤销/画布/GUI 全部照旧工作（这是最大收益）。
3. 该标签保存 → 写 `.sntpl`（revision+1）后触发 5.6 同步；标题显示 `[模板] Player`。
4. 模板标签里**禁止**再实例化模板（v1 禁嵌套，见 5.10），拖入时给明确拒绝提示。
5. 模板标签关闭 → 脏确认（与普通标签一致）。

创建模板：层级面板节点右键 → `另存为模板…`

- 对话框：名称（默认节点名）、目录（默认 `Templates/`）、描述、`[x] 保存后用模板实例替换原节点`（默认勾选）。
- 勾选时是**一条结构命令**（可撤销）：原节点位置/父级不变，用新实例顶替；位置等"环境相关"值以覆盖形式保底（`Transform.Position` 写覆盖），避免"拖到模板创建后跳回原点"。
- 检测：该节点子树若已含模板实例 → 拒绝并提示"v1 不支持嵌套模板"。

### 5.8 检查器分区（实例）

```
[模板] Player
  资产：Templates/Player        [打开模板]
  版本：rev 3（最新） / rev 2（模板已更新，下次激活时同步）
  覆盖：2 项  [还原全部]  [拆离实例]
  遗漏：1 项（属性 "Color" 在模板中已不存在）  [清理]
```

层级面板标记：实例根标题后 `[模板]`；有覆盖的节点标题后 `*`（或加粗）；模板缺失红色。**不用几何符号**（字体只有中文+ASCII）。

### 5.9 拆离（Unpack）与重链接

- 拆离：结构命令。把实例子树转成普通节点（清所有 `Template*` 标记，把覆盖值**烧进**属性字典），此后与模板无关。可撤销（撤销恢复标记 + 覆盖表）。
- 重链接：换 `TemplateAsset`，按 `TemplateNodeId` 匹配；匹配不到的节点保留为附件；覆盖表中匹配不到的记录停放。

### 5.10 功能边界

| 不做 | 理由 |
|---|---|
| 嵌套模板（模板含实例） | 循环/深度/覆盖穿透语义未定；v1 在保存时检测并**拒绝**（`visiting` 集合 + 深度上限 1）。装载时若仍遇到 → 占位 + 报错，不递归崩 |
| 实例级结构覆盖（删/移模板节点、增删组件） | 会让"同步"变成三方合并；用拆离解决 |
| 模板变体 / 继承链 | 无需求，复杂度爆炸 |
| 跨工程模板引用 | 模板必须在本工程 `Content` 内（打包/依赖闭包都以工程为界） |
| 模板内脚本自定义类型的特殊序列化 | 沿用现有组件注册表；未注册组件按现有告警策略，不特殊处理 |
| 自动重写磁盘上未打开的场景 | **不需要**：折叠格式下装载即最新 |

### 5.11 构建与打包（最易漏的一环）

| 环节 | 必须做的事 |
|---|---|
| `AssetCatalog` | `AssetKind.NodeTemplate`（`.sntpl`），`RegisterAll` → `typeof(string)`，`MapType` → `"string"`，`WriteManifest` 自动带上 |
| `BuildPreflight` | 新增一个 pass：遍历 `SceneNodeData`，`TemplateAsset != null` ⇒ `AddAssetReference(...)`；缺失 → **error 阻断**（不是 warning）。同时因为 preflight 用 `SceneDocumentGraphLoader`（装载即展开），模板内属性引用会被现有资产扫描**自动**收集 |
| `AssetDependencyGraph` | ① 文本扫描扩展名列表加 `".sntpl"`；② 对 `.sntpl` **不做"同目录整目录纳入"**（避免把 Templates 全拖进包），改走文本扫描递归 |
| `PlayBuildService.CopyPrunedContent`（`:116`） | 不改代码，但**必须自检**：构建产物 `Content/**/*.sntpl` 存在，且 Player 加载后实例节点数与编辑器一致 |

> 漏了这一环的症状：编辑器里一切正常，F5 后实例全部变"模板缺失"占位——而且只在"场景引用了模板、且模板没被场景直接以资源名引用"时出现，极难复盘。

---

## 6. 状态同步总表（事件 × 对象）

| 事件 | 文档 | 活场景 | 视图状态 | 磁盘 |
|---|---|---|---|---|
| 切标签 | 不动 | 整树重建（目标标签） | 旧标签快照 / 新标签恢复 | 不动 |
| 改属性（实例节点） | 覆盖表 + dirty | live 组件 | — | 不动 |
| 保存标签 | dirty 清 | 不动 | 不动 | 写折叠文档 |
| 保存模板 | 所有含实例的标签 `NeedsReload` | 活动标签重建 | 保留 | 写 `.sntpl` |
| 模板外部改动 | 同上（延迟到激活） | 同上 | 保留 | — |
| 结构变更（增删节点/子场景） | 新文档 + 命令栈 | 整树重建 | 选择清空 | 不动 |
| 运行（F6）/ 打包（F5） | 只读（`WritesBlocked`） | 独立实例 | — | 预览不写盘（既有闸门） |
| 关闭标签 | 丢弃（脏则确认） | 若为活动 → 切到相邻标签 | 丢弃 | — |
| 关闭工程 | 全部聚合确认 | 释放 | — | 记 `LastOpenSceneTabs` |

---

## 7. 异常处理矩阵

| # | 场景 | 检测点 | 处理 | 用户可见 |
|---|---|---|---|---|
| E1 | 入口场景文件不存在 | 打开工程建标签时 | 固定标签进入 `Missing`，其它标签正常 | 红标题 + 视口引导页（创建/选择） |
| E2 | 打开的场景文件损坏 | `SceneWorkspace.Load` 抛异常 | 标签仍建，`Error` + 错误摘要 | 标签红色 + 视口错误卡片 + "重试/关闭" |
| E3 | 拖入非场景文件（.png/.sntpl 到标签栏） | payload 类型校验 | 拒绝 + 提示"该文件不是场景，可拖模板到视口实例化" | Toast |
| E4 | 同文件重复拖拽 | 去重表 | 聚焦已有标签 | 标签高亮闪一下 |
| E5 | 场景被别的标签当子场景引用 | `FindByFilePath` | 聚焦那个标签 + 切活动子场景（不新开） | 面包屑显示路径 |
| E6 | 关闭脏标签 | 按标签 `HasUnsavedChanges` | Yes/No/Cancel，只保存**本标签** | 弹窗列出本标签的脏场景 |
| E7 | 关闭工程时多标签有脏 | 聚合所有标签 | 列出总数 + 每标签 1 行（≤8 行，超出折叠） | 弹窗 |
| E8 | 模板文件缺失 | `Inflate` 时 `TryLoad` 失败 | 占位节点（`[模板缺失] Name`）+ 保留覆盖表 | 层级红字 + 检查器"重链接" |
| E9 | 模板循环引用 | `Inflate` 递归 `visiting` 集合 / 深度 >1 拒绝 | 断链 + 占位 | 警告日志 + Toast |
| E10 | 模板 JSON 损坏 | 反序列化异常 | 同上 + 记录行号 | 同上 |
| E11 | 覆盖孤儿（属性/节点消失） | `Inflate` 应用覆盖时 | 停放（不应用），记 `DanglingOverrides` | 检查器"遗漏 1 项 [清理]" |
| E12 | 模板比实例旧（往返保存） | `revision` 比较 | 保存场景前自动按最新模板重展开 | 无（静默正确） |
| E13 | 打包漏模板 | `BuildPreflight` | **error 阻断 F5**，列出缺失资产名与引用节点 | 构建面板红条 |
| E14 | 模板标签里拖模板 | `Kind==Template` 判定 | 拒绝（v1 禁嵌套） | Toast"模板内暂不支持嵌套模板" |
| E15 | 编辑中模板被外部改 | 激活/保存前 stamp 比对 | 延迟重建 + Toast（不抢焦点、不丢相机） | Toast"模板已更新，已刷新" |
| E16 | 撤销跨标签 | 命令栈按标签 | 结构上不可能（栈对象分离） | — |
| E17 | 画布未保存快照跨标签 | `RestoreUnsavedToLiveNode` 只对属于当前文档的 Guid 生效 | 其余保持未应用 | 无 |
| E18 | 标签数过多（>24） | 每次打开 | 不限制，但标签栏滚动（`FittingPolicyScroll`）+ "关闭其它" | 滚动条 |

---

## 8. 代码落点清单

### 8.1 新增（Engine，可与编辑器并行开发）

| 文件 | 内容 |
|---|---|
| `Engine/StoneEngine.SceneAssets/NodeTemplateAsset.cs` | `.sntpl` 模型（`Guid/Name/Description/Revision/Root/Source`）、`LoadFromJson/SaveToJson` |
| `Engine/StoneEngine.SceneAssets/NodeTemplateCodec.cs` | `Deflate` / `Inflate` / `DeriveNodeId` / `CollectInstances` / `ValidateNoNesting` |
| `Engine/StoneEngine.SceneAssets/INodeTemplateSource.cs` | `TryLoad(name, out json, out error)`、`TryGetStamp(name, out stamp)` |
| `Engine/StoneEngine.SceneAssets/SceneDocumentCodec.cs` | `Clone(doc)`（裸往返，**不含**折叠/展开） |

### 8.2 新增（Editor）

| 文件 | 内容 |
|---|---|
| `Scenes/SceneTab.cs` | 标签对象 + `TabLoadState` |
| `Scenes/SceneTabManager.cs` | `OpenSceneTab / FocusTab / CloseTab / CloseOthers / Persist / Restore / FindByPath` |
| `Scenes/TabViewState.cs` | `Capture(app)` / `Restore(app)` |
| `Scenes/NodeTemplateService.cs` | 模板 I/O、实例化、覆盖读写、同步、重链接、拆离 |
| `UI/SceneTabBar.cs` | 标签栏绘制 + 拖放落点 + 右键菜单 + 中键关闭 |
| `UI/NodeTemplateDialog.cs` | "另存为模板"对话框（名称/目录/描述/替换勾选） |

### 8.3 修改（关键签名）

```csharp
// EditorApp.cs
public SceneTab? ActiveTab { get; private set; }
public SceneWorkspace? Workspace => ActiveTab?.Workspace;        // 原 325：改为转发
public CommandStack Commands => ActiveTab?.Commands ?? _orphan;   // 原 353
public Guid? SelectedNodeGuid { get => ActiveTab?.SelectedNodeGuid; private set { ... } }  // 原 337
public bool HasUnsavedChanges => Tabs.Any(t => t.Workspace?.HasUnsavedChanges == true);   // 原 333

public void OpenScene(string path, bool guardUnsaved = false)     // 原 6345：改为 = OpenSceneTab（不再替换）
public SceneTab? OpenSceneTab(string path, bool focus = true)
public void CloseTab(SceneTab tab, bool guard = true)
public void ActivateTab(SceneTab tab, TabRestoreMode mode = TabRestoreMode.Reload)
public void SwitchToEntryTab()
public void SetEntryScene(SceneGraphNode? node)                   // 原 7467：额外做固定标签迁移

// EditorApp.cs:4582 覆盖写回钩子（唯一写点）
public void ApplyPropertySilent(Guid nodeGuid, string typeKey, string propName, object? value)
{
    if (!IsPlaying && TemplateService.TryWriteOverride(nodeGuid, typeKey, propName, value))
    { /* 已写覆盖表 + live + dirty */ return; }
    /* …原逻辑… */
}

// UI/ViewportPanel.cs:22 顶部插入
private void DrawTabBar();      // SceneTabManager.Tabs → BeginTabBar/BeginTabItem
// 其后 GetContentRegionAvail() 才用于 EnsureViewportTarget（尺寸断言不出错的关键）

// UI/HierarchyPanel.cs:249 节点右键菜单追加
"另存为模板…" / "打开模板" / "还原全部覆盖" / "拆离实例"
// 层级面板节点行增加 DropTarget：AcceptDragDropPayload("DSH_NODE_TEMPLATE") → 实例化为子节点

// UI/ContentPanel.cs / UI/ProjectExplorerPanel.cs 增加拖拽源
SetDragDropPayload("DSH_SCENE_TAB" | "DSH_NODE_TEMPLATE", ptr, 4)

// Data/AssetCatalog.cs:23 / 124 / 173 / 197
AssetKind.NodeTemplate；ClassifyExtension(".sntpl")；AssetsOf；MapType("string")

// Play/BuildPreflight.cs 新增模板引用 pass；Play/AssetDependencyGraph.cs:66 文本扫描加 ".sntpl"
```


`SceneDocument.cs` 的 `SceneNodeData` 追加 6 个**可空/默认值**字段（旧档不写 = null ⇒ 行为与今天完全一致，向后兼容 + opt-in）：

```csharp
public string? TemplateAsset { get; set; }
public Guid? TemplateNodeId { get; set; }
public bool IsTemplateRoot { get; set; }
public int TemplateRevision { get; set; }
public Guid? TemplateAttachTo { get; set; }          // 附件挂载点（null = 实例根）
public List<TemplatePropertyOverride>? TemplateOverrides { get; set; }
```

### 8.4 需要同步更新的"隐形约定"

| 位置 | 原因 |
|---|---|
| `EditorProject.Save/Load` | 新字段 `LastOpenSceneTabs` 需归一化（`??= new()`），否则旧工程打开后首存可能 NRE |
| `SceneWorkspace.SaveNode`（`:164`）/`SaveNodeAs`（`:206`） | 落盘经 `SaveToFile` 自动折叠——**不要**在这两处再手动剥节点（会双重剥） |
| `EditorUi` 菜单 | "打开场景 / 最近场景 / 关闭标签 / 关闭其它 / 下一标签"统一走 `SceneTabManager` |
| `AssetEditorRegistry` | 注册 `NodeTemplate → 打开模板标签`（检查器"打开模板"按钮复用同一路由） |
| 自检 | 每个阶段新增独立段落 + sentinel（`TABS_ALL_PASS` / `SNTPL_ALL_PASS`），不混入旧段落 |

---

## 9. 阶段拆分与验收

> 遵守项目节奏：一次只推进一个阶段，全 6 目标构建 + 自检通过后再进下一阶段。
> 每阶段都可独立回滚（新增文件 + 转发式改动，无破坏性数据迁移）。

### P0 — 标签基础设施（不含模板）

范围：`SceneTab / SceneTabManager / TabViewState / SceneTabBar` + `EditorApp` 转发改造 + 入口固定 + 拖拽开标签 + 每标签撤销栈。

自检断言（ConsoleVerify `TABS_ALL_PASS`）：

1. 打开 A、B：`tabs=2 active=B`；A 文档在内存（Guid 不变）。
2. 回切 A：相机 `(x,y,zoom)` 与离开前 `Δ<0.001`；`SelectedNodeGuid` 恢复。
3. 撤销隔离：A 里改属性 1 次 → `A.undo=1 B.undo=0`；在 B 按 Ctrl+Z 在 A 上不生效。
4. 去重：重复打开 A → `tabs=2`，`active=A`，`A.documentGuid` 未变。
5. 子场景去重：打开 A 的子场景文件 → `tabs` 不变，`A.ActiveNode.PathLabel` 指向该子场景。
6. 入口固定：尝试关闭入口标签 → 被拒，`tabs` 不变，`entry.IsPinned==true`；连开 C/D/E 后入口仍在 index 0 且文档 Guid 未变。
7. 改入口：把 B 设为入口 → `B.IsPinned=true A.IsPinned=false`；关闭 A 成功。
8. 脏确认：A 改脏后关标签 → 取消分支使 `tabs` 不变；确认分支写盘后 `dirty=0`。
9. 切标签耗时：1k 节点场景 `TabSwitchMs` 打印（不设硬门槛，作基线记录）。

退出条件：编辑器 `--selfcheck` 全绿 + Scaffold/Player 不受影响（引擎零改动）+ 全 6 目标构建 0 error。

### P1 — 模板数据层（纯引擎，先于 UI）

范围：`.sntpl` 模型 + `Deflate/Inflate` + `DeriveNodeId` + `SceneAssetSerializer` 接线 + `AssetCatalog` 新 kind + preflight/依赖图。

自检断言（`SNTPL_ALL_PASS`，走 ConsoleVerify **无图形设备**路径）：

1. 往返：含 3 个实例的文档 → Deflate → 字符数下降；Inflate → 节点数/属性/覆盖表全等。
2. 确定性 Id：同 (root, nodeId) 两次派生相等；不同 root 不等；`Guid.NewGuid()` 碰撞断言（10k 次不重复）。
3. 覆盖生效：模板 Position=100，实例覆盖=250 → Inflate 后 Transform 值 250。
4. 模板已改而覆盖存的是旧值：改模板 Position=300 → Inflate → 仍 250；未覆盖的 Scale 取新值。
5. 覆盖孤儿：模板删掉被覆盖属性 → Inflate 产出 `DanglingOverrides=1` + 值回退模板值，不抛异常。
6. 模板缺失：源返回 null → 占位节点 + `warnings` 含资产名，节点数比原来少但**不死**。
7. 循环：A 含 B、B 含 A → 深度/visiting 拦截，返回占位 + 明确告警。
8. **Clone 不触模板源**：`SceneDocumentCodec.Clone(doc)` 期间 `source.LoadCount==0`（防"撤销读盘"回归）。
9. 打包：`PlayBuildService` 构建后 `Content/**/*.sntpl` 存在（引用闭包含模板）。

退出条件：P1 断言全 PASS；引擎 6 目标全绿；**不加任何 UI**。

### P2 — 模板创作与实例化 UI

范围：`NodeTemplateService` + "另存为模板"对话框 + 模板标签（打开/保存/同步钩子）+ 拖拽实例化 + 层级标记 + 拆离。

自检断言（`SNTPL_UI_ALL_PASS`）：

1. 另存为：节点 → `.sntpl` 存在、`revision==1`、`root.Guid` 稳定；原节点变成实例（`IsTemplateRoot`），**节点数不变**，`Transform.Position` 以覆盖保底（视觉不跳）。
2. 实例化两次：两个实例根 Guid 不同、子节点 Id 不同、`TemplateNodeId` 集合相同。
3. 模板标签：打开 → 编辑 `Name` → 保存 → `revision==2`；两个实例标题都变（重建后）。
4. 拆离：命令执行后节点不再带 `Template*`，属性为烧录值；撤销 → 标记与覆盖表恢复。
5. 嵌套拒绝：把实例拖进模板标签 → 拒绝且 `TemplateService.NestingRejected==1`。
6. UI 铁律：`BeginTabItem` false 路径不调 `EndTabItem`（自检故意打开两个标签并只选一个，观察 `Missing EndTabItem` 断言不触发）。

退出条件：上述 PASS + 编辑器截帧（标签栏/模板标记）目视 + 6 目标构建。

### P3 — 覆盖与同步收口

范围：`ApplyPropertySilent` 覆盖路由 + 检查器覆盖标记/还原/清理 + 同步刷新 + 冲突矩阵 + 打包预检 + 补充改进。

自检断言（`SNTPL_SYNC_ALL_PASS`）：

1. 写属性 = 只进覆盖表：改实例子节点 `Color` → `node.Properties` 无该键、覆盖表 +1。
2. 模板改同属性 → 值不变（覆盖保持）；删覆盖 → 值取模板值。
3. 外部改模板（直接写文件时间戳）→ 激活标签后 `TemplateRevision` 更新且值刷新。
4. 节点被模板删除 → 覆盖停放 + 附件上提 + `Dangling=1`。
5. 打包预检：删掉被引用 `.sntpl` → `BuildPreflight.HasErrors==true` 且消息含资产名。
6. 端到端：F5 构建 → Player 加载 → 实例节点数 == 编辑器展开节点数；截图/节点计数双核对。

退出条件：全 PASS + 6 目标构建 0 error + F5 Player smoke + 文档归档（本文件 + MEMORY 条目）。

---

## 10. 补充改进（合理增量，独立开关）

| # | 改进 | 价值 | 归属 |
|---|---|---|---|
| S1 | `Ctrl+P` 快速打开（场景/模板/资产，模糊匹配 + 最近） | 大型工程切场景不再翻树 | P3 |
| S2 | 标签面包屑：`Main.scene › Level › UI`，点击回父层 | 子场景迷失问题（现有 `PathLabel` 已有数据） | P0 |
| S3 | 标签右键：关闭其它/关闭右侧/复制路径/在资源管理器打开/固定为入口 | 日常高频 | P0 |
| S4 | 视口空态引导页（新建场景 / 打开最近 / 打开工程） | 首启不空 | P0 |
| S5 | 模板缩略图（复用 `Gui/CompositeThumbnailCache` 的离屏 RT 渲染思路） | 内容面板一眼可辨 | P2 |
| S6 | 模板使用统计（实例数 × 场景数，检查器/Content 提示"删除前确认"） | 防误删被引用模板 | P3 |
| S7 | 状态栏：`标签 3 · 未保存 1 · 入口 Main.scene · 视口 62%` | 全局态势 | P0 |
| S8 | 切标签耗时诊断（`TabSwitchMs` / `TabRebuildCount`） | 性能回归可测 | P0 |
| S9 | 视图状态"钉住相机"（切回不恢复相机，Alt 临时） | 对照编辑多场景 | P3 |
| S10 | 模板命名冲突检测（canonical 名唯一性，像 `.comc` 一样按名解析） | 避免"同模板名不同目录"静默取错 | P1 |

---

## 11. 风险与取舍

| 风险 | 概率/影响 | 缓解 |
|---|---|---|
| 转发改造漏改某处 `Workspace` 直读 | 中/高（会表现为"操作错文档"） | 编译期无法防 ⇒ 自检断言"活动标签切换后 `Workspace.Document.Guid` == 目标标签"；`Workspace` 只保留 get 转发，写入口收敛到 `SceneTabManager` |
| 切换标签重建卡顿 | 高/中 | 记录基线；>250ms 遮罩；P4 可选"保留装配" |
| 折叠/展开接错位置（如接到 Clone） | 中/高（数据丢失） | P1 断言 #8（Clone 期间模板源调用=0）+ 断言 #1（往返全等） |
| 打包裁剪漏模板 | 中/高（上线后才炸） | P1 断言 #9 + P3 #5 硬阻断 + 构建日志打印包含的 `.sntpl` 清单 |
| 覆盖表与文档属性双写 | 中/中 | I-3：只允许 `ApplyPropertySilent` 写；断言 #1（doc 无该键） |
| ImGui 标签关闭/ID 冲突 | 中/低 | `###` 稳定 id + 自检"同名两标签各自关闭只影响自己" |
| 模板同步时丢失相机/选择 | 中/低 | 同步走 `ReloadScene(preserveCamera:true)` + 保留 `SelectedNodeGuid`（存在则重选） |
| 实例子节点 Guid 派生与存档冲突 | 低/高 | P1 #2 确定性断言 + 与 `Save` 模块的稳定身份约定对齐（先确认存档是否按 Guid 记节点） |

---

## 12. 需要你拍板的 3 个岔路（已给默认值）

1. **模板是否需要运行时展开？**
   默认：**需要**（磁盘折叠 + 装载展开），这样"模板更新自动传播到未打开场景"。代价：引擎加模板装载源 + 打包依赖。
   备选：编辑器保存时把实例烘平成普通节点（引擎零改动，但模板更新不再传播，且场景文件膨胀）。
2. **"."实例级结构覆盖**（删模板节点/加删组件）**要不要开？**
   默认：**v1 不开**，用拆离解决。开了要引入三方合并语义，风险陡增。
3. **入口标签是否允许"关闭后自动重建"？**
   默认：**禁止关闭**（菜单置灰 + 提示改入口场景）。备选：允许关闭但下次激活时自动重建（会出现"我关了它又回来了"的困惑）。

---

## 附：本方案为何不选"每标签一份独立 Scene 实例"

`SceneManager.Change`（`SceneManager.cs:223`）会 `Exit` 并销毁历史场景、清空历史栈；主相机是 `Scenes.ActiveCamera` 全局选举（`EditorScene.cs:104` 用 `Priority=100000` 抢占）；渲染器/RenderTarget/物理世界都是单例。要做并行多活，需要改引擎的核心调度语义（多根场景 + 多相机视口 + 输入分流按视口），属于另一个量级的工程，且与"Terraria-like 单视口编辑"的实际需求不匹配。标签方案用"快照 + 重建"换来了 90% 的体验收益和 10% 的风险。

---

## 13. P0 落地记录（2026-12-06，已实现）

### 13.1 新增/改动文件

| 文件 | 作用 |
|---|---|
| `src/Editor/StoneEngine.Editor/Scenes/SceneTab.cs`（新） | `SceneTab` / `TabViewState` / `TabKind` / `TabLoadState` / `SceneTabDragDrop` |
| `src/Editor/StoneEngine.Editor/EditorApp.Tabs.cs`（新） | 标签集合、打开/聚焦/去重/关闭、入口迁移、视图快照、会话持久化 |
| `src/Editor/StoneEngine.Editor/UI/SceneTabBar.cs`（新） | 视口内顶部标签栏：绘制/拖放/右键菜单/中键关闭/空态 |
| `src/Editor/StoneEngine.Editor/EditorApp.TabsSelfCheck.cs`（新） | `--selfcheck-tabs` 13 项断言 + `--tabs-shot` 取景 |
| `EditorApp.cs` | `Workspace`/`SelectedNodeGuid`/`Commands` 改为转发活动标签；`ReloadScene` 增加 `TabViewState` 恢复；`OpenScene` 改为开标签；`EnsureProjectDefaultScene` 建入口固定标签；跨标签 `SaveAllScenes`/未保存确认聚合 |
| `UI/ViewportPanel.cs` | 顶部接入标签栏（在 `GetContentRegionAvail` 之前，保证 RT 尺寸断言成立） |
| `UI/ProjectExplorerPanel.cs` | `.scene.json` 双击打开 + 拖拽源 + 右键「在标签页打开」 |
| `UI/ScenePanel.cs` / `UI/HierarchyPanel.cs` | 场景行拖拽源 |
| `UI/SceneContextMenu.cs` | 统一菜单新增「在标签页打开」 |
| `UI/EditorUi.cs` | 文件菜单（关闭当前/其它/下一个/回入口）+ 快捷键 Ctrl+W / Ctrl+Tab / Alt+Home |
| `Data/EditorProject.cs` | `LastOpenSceneTabs` + 读写归一化 |
| `Program.cs` | `--selfcheck-tabs` / `--tabs-shot` |

### 13.2 实测证据

| 项 | 结果 |
|---|---|
| 编辑器构建 | **0 error**（仅既有 warning） |
| 标签自检 `--selfcheck-tabs` | **13/13 PASS**，`TABS_ALL_PASS`，退出码 0；切标签 10 次，最近一次 **0.6ms**（1 节点场景） |
| 既有全量自检 `--selfcheck` | **114 PASS，0 FAIL**，退出码 0 |
| 6 目标构建 | Engine sln / Editor sln / Scaffold / TilemapEditor / EmptyProject / EFTP(+Scripts) 均 **0 error** |
| Scaffold 场景向验证 | verify-save / verify-sceneassets / verify-scene-graph / verify-scene-workspace 全 **PASS** |
| UI 取证 | `_tabs_shot.png`：`[入口] C.scene ｜ B.scene ｜ NoSuch.scene`，标签栏与视口无重叠，状态栏/层级跟随活动标签 |

### 13.3 与设计的偏差（含原因）

| 偏差 | 原因 |
|---|---|
| 固定标签也显示关闭按钮（点击被拒绝并 Toast 提示） | 本版本 ImGui.NET 只有 `BeginTabItem(label, ref p_open, flags)` 一个重载，没有"不传 p_open"的版本；不传就没有 ×，传了就有。语义仍由 `CloseTab` 强制（返回 false + 提示） |
| 标签栏空白区暂不做落点 | `BeginTabBar` 内不允许非标签 item，`EndTabBar` 后已换行；留到 P2 用 `BeginDragDropTargetCustom` + 栏矩形实现 |
| 「新建场景」不再做未保存确认 | 标签模型下打开/新建都不会丢改动（原有确认反而变成噪声） |
| 旧自检段「未保存护栏」改写 | 原断言验证的是"整树替换时代"的语义；新断言改为：打开已装载子场景 ⇒ 就地定位（工作区/脏标记/标签数不变） |
| 不再"跟随 ImGui 选中态"激活标签 | ImGui 的 `SetSelected` 与可见性同帧可能不同步，跟随逻辑会把活动标签切回旧页（截图实测）；激活只来自显式交互 |

### 13.4 顺带修复（非 P0 范围，但阻断 6 目标绿灯）

模板脚本对新脚本 API 已陈旧：`public override` → `protected override`、`SE.Log` → `ScriptEnvironment.Log`、`Node` → `BoundNode`。
涉及 `templates/EmptyProject/EmptyProject.Scripts/Scripts/Example.cs` 与 `templates/EngineFunctionTestProject/2d-windows-dx11/Scripts/ExampleScript.cs`。

### 13.5 已知限制 / 后续

- 切标签是整树重建（实测 1 节点 0.6ms；大场景需量 `TabSwitchMs`，>250ms 再做遮罩/保留装配）。
- GUI 控件编辑模式在切标签时退出（不同步恢复）；瓦片编辑状态已记录但 P0 不自动恢复。
- 标签栏 × 与固定策略的视觉一致性（见 13.3），P2 一并处理。
- P1（模板数据层）尚未开始。

---

## 14. P1 落地记录（2026-12-06，已实现）

### 14.1 新增/改动（全在引擎侧，零 UI）

| 文件 | 作用 |
|---|---|
| `StoneEngine.SceneAssets/NodeTemplateAsset.cs`（新） | `.sntpl` v1 模型：Guid/Name/Revision/Source/Root；`Parse/LoadFromFile/SaveToFile`；`ContainsInstances`（v1 禁嵌套）；`ToSceneDocument/ApplyFromSceneDocument`（模板标签桥） |
| `StoneEngine.SceneAssets/INodeTemplateSource.cs`（新） | `INodeTemplateSource`（`TryLoad/GetStamp/LoadCount`）+ `FileNodeTemplateSource`（编辑器）+ `ResourceNodeTemplateSource`（Player）+ `NodeTemplateSources.Default` |
| `StoneEngine.SceneAssets/NodeTemplateCodec.cs`（新） | `Deflate/Inflate/DeriveNodeId/FindByTemplateId/EnumerateInstances` + `SceneDocumentCodec.Clone`（内存态裸克隆，**不读模板**） |
| `SceneDocument.cs` | `SceneNodeData` 新增 `TemplateAsset/TemplateNodeId/IsTemplateRoot/TemplateRevision/TemplateAttachTo/TemplateOverrides` + `[JsonIgnore] TemplateExpanded`；新增 `TemplatePropertyOverride` 与常量类 |
| `SceneAssetSerializer.cs` | `SaveToFile` = 折叠后写盘；`LoadFromFile` = 读盘后展开（可带报告）；`Serialize` 明确为**内存态**（撤销快照依赖它） |
| `SceneDocumentGraphLoader.cs` | `TryLoadDocument` 装载即展开并把模板告警并入 `SceneGraph` 告警（**这是装载真源**，漏了就等于模板不生效） |
| `StoneEngine.Player/SceneProjectGame.cs` | 启动时设 `TemplateSource = new ResourceNodeTemplateSource(rm)` |
| `Editor/Data/AssetCatalog.cs` | `AssetKind.NodeTemplate`、`.sntpl` 分类、`NodeTemplates`、`string` 建档/清单 |
| `Editor/Play/BuildPreflight.cs` | 新增模板引用 pass：登记引用；缺失 → **error 阻断** |
| `Editor/Play/AssetDependencyGraph.cs` | `.sntpl` 加入文本扫描扩展名（模板内的贴图/动画引用也会进闭包） |
| `EditorApp.RefreshCatalog` | 设置文件版模板源（与 Player 只靠资产名对齐） |
| `ConsoleVerify` | 新增 P1.1–P1.15 段 + `SNTPL_ALL_PASS`；顺带修复自脚本 API 收敛后**已无法编译**的旧引用 |

### 14.2 实测证据

| 项 | 结果 |
|---|---|
| `ConsoleVerify` | **1423 PASS**；P1 段 **15/15 PASS**，`SNTPL_ALL_PASS`，EXIT=0 |
| 编辑器 `--selfcheck` | **114 PASS，0 FAIL**，EXIT=0 |
| `--selfcheck-tabs` | **14 PASS**，`TABS_ALL_PASS`，EXIT=0 |
| 6 目标构建 | Engine sln / Editor sln / Scaffold / TilemapEditor / EmptyProject / EFTP+Scripts **全部 0 error** |
| Scaffold 验证 | verify-save / sceneassets / scene-graph / scene-workspace 全 **PASS** |

关键断言（数值已核对）：
- 磁盘折叠：模板派生节点名（`Hand`）不出现在 `.scene.json`；`Glow` 与 `TemplateOverrides` 保留。
- 覆盖：实例根=100（模板值）、Hand=250（覆盖）、Sword.Name=`Blade`（字段覆盖）。
- 模板改到 400/rev4 后重载：根=400、Hand 仍=250（覆盖保持）。
- 派生 Id：同输入相等、不同实例根不等；2000 次无碰撞、无空 Guid。
- 深克隆不读模板：`LoadCount` 前后均为 2。
- 缺失模板 / 孤儿覆盖 / 嵌套模板：分别得到占位、`DanglingOverrides=1`、占位+「嵌套不支持」告警。
- 预检：模板进引用列表且不在未引用集；场景引用不存在模板 → `Errors=1` 且含"模板缺失"。

### 14.3 偏差与新增决策

| 项 | 说明 |
|---|---|
| 嵌套模板的**装载侧**也拒绝 | 设计只说"保存时拒绝"。实现中发现 `AssignInstanceIds` 会把模板内层实例标记静默改写成普通节点（"悄悄失效"比报错更坏）⇒ 装载时整份模板判无效 + 占位 + 告警（P1.15 锁定） |
| `SceneDocumentGraphLoader` 内展开 | 它是编辑器/Player 的共同装载真源；只改 `SceneAssetSerializer.LoadFromFile` 会漏掉它（编辑器/Player 都走 loader） |
| Deflate 对已折叠文档幂等 | 首版无条件重算附件的 `TemplateAttachTo`，导致"读回来再保存"把深层挂载点抹成根挂载（P1.4 抓到）⇒ 根级附件保留既有挂载点 |
| `Serialize` 与 `SaveToFile` 职责分离 | `Serialize` 保持内存态（撤销/克隆/图装载器缓存都靠它），磁盘转换只在 `SaveToFile/LoadFromFile` |

### 14.4 顺带发现：ConsoleVerify 曾长期无法编译

脚本 API 收敛（`ScriptGlobals`→`ScriptEnvironment`、`SE` 删除）后，`ConsoleVerify` 仍引用旧类型 ⇒ **工具本身编译失败**，即项目中"ConsoleVerify 段末 `*_ALL_PASS`"这条验证通道此前是断的。
本次修复了 8 处旧引用（并把 SG05 改成"断言 SE 已不存在"），工具恢复可跑。修好后暴露 **5 项既有红灯**（与 P1 无关，归属其它模块）：

| 断言 | 症状 | 归属 |
|---|---|---|
| M2.1 ScriptBehaviour.StateMachine | 属性不存在（返回 null） | 脚本模块（便捷 API 收敛后未补回） |
| M2.1 ScriptBehaviour 16 项 API | 缺 `Get/Add/Has/Find/StateMachine` | 脚本模块 |
| SG23 端到端脚本新 API | `CS0103/CS0234`（生成脚本引用了已删成员） | 脚本模块 |
| CANVASSHAPE2 v1 旧档默认背景 | 实际 `{32,32,36}` 与断言期望不符 | 画布模块 |
| GUISCHEMA ComboBox 颜色 Reset | `itemHoverBackground`/`dropButtonHover` 缺 Reset 通路 | GUI schema |

> 这 5 项属于既有技术债，未在 P1 中改动（超出"模板数据层"范围）。P1 自身门禁全绿。

### 14.5 下一步（P2）

模板创作 UI：节点右键「另存为模板」、模板标签（打开/保存/同步钩子）、拖拽实例化、层级面板实例标记、拆离（Unpack）。仍不进覆盖写回路由（那是 P3）。

---

## 15. P2 落地记录（2026-12-06，已实现）

### 15.1 新增/改动

| 文件 | 作用 |
|---|---|
| `EditorApp.Templates.cs`（新） | 另存为模板（含原地替换+位置覆盖）、实例化（层级/视口落点）、拆离、模板标签打开/保存、实例同步、缺失降级 |
| `EditorApp.TemplatesSelfCheck.cs`（新） | `--selfcheck-tpl` 16 项断言 + `--tpl-shot` 取证（跳过破坏性步骤保留现场） |
| `UI/NodeTemplateDialog.cs`（新） | 「另存为模板」对话框（资产名/描述/替换勾选/内联错误） |
| `Scenes/NodeTemplateDragDrop.cs`（新） | 模板资产拖拽通道（payload + 静态资产名） |
| `UI/HierarchyPanel.cs` | 实例根 `[模板]` 后缀、模板身份 tooltip、右键「另存为模板…/打开模板/拆离实例」、节点行与空白区接受模板拖放 |
| `UI/ContentPanel.cs` | `.sntpl` 双击开模板标签、拖拽源、右键「编辑模板」、tooltip |
| `UI/ViewportPanel.cs` | 拖模板到视口 → 世界落点实例化（高亮边框） |
| `EditorApp.cs` / `EditorApp.Tabs.cs` | `SaveScene`/`SaveAllScenes`/`SaveTab` 路由到模板保存；`ActivateTab` 处理待刷新；结构命令统一标脏 |
| `Program.cs` | `--selfcheck-tpl` / `--tpl-shot` |

### 15.2 实测证据

| 项 | 结果 |
|---|---|
| 模板自检 `--selfcheck-tpl` | **16/16 PASS**，`TPL_ALL_PASS`，EXIT=0 |
| ConsoleVerify | **1429 PASS，0 FAIL**（含 P1.16 新增断言），`SNTPL_ALL_PASS` |
| 编辑器 `--selfcheck` | **114 PASS，0 FAIL** |
| `--selfcheck-tabs` | **14 PASS**，`TABS_ALL_PASS` |
| 6 目标构建 | Engine / Editor / Scaffold / TilemapEditor / EmptyProject / EFTP+Scripts 全 **0 error** |
| Scaffold 验证 | 四项 verify 全 **PASS** |
| UI 取证 | `_tpl_shot.png`：标签栏 `[入口] Main.scene ｜ [模板] Hero`；节点树三个 `Hero  [模板]`；无告警、Gizmo 落在实例上 |

断言要点：替换保留位置（`x=10, overrides=1`）；两次实例化 3 个实例根且落点覆盖只作用于其一（10/200）；
同模板不同实例子节点 Guid 不同而 TemplateNodeId 相同；模板保存 rev 1→2；
模板更新后未覆盖项取新值（999）、覆盖项保持（200）；拆离后实例数 3→2、撤销恢复 3；
删除模板文件后刷新 → `[模板缺失] Hero` 占位不炸场景。

### 15.3 P2 过程中发现并修复的两个既有缺陷

| 缺陷 | 症状 | 修复 |
|---|---|---|
| **展开时实例根 Guid 被模板根覆盖** | P1 数据层：`CloneNode(template.Root)` 带的是模板内 Guid，`AssignInstanceIds` 只给子节点派生、根没回写 ⇒ **每次存取实例根身份都变**；P2 表现为"替换后立刻找不到节点"，存档/脚本按 Guid 的引用会全失联 | 根节点显式 `Guid = instanceRootGuid`；新增 CV 断言 **P1.16**（跨两次存取 Guid 不变） |
| **结构命令不标脏** | `DocSnapshotCommand` 的 mutate 在构造期跑完，`Do`（唯一标脏点）只在重做时调用；直接 `Commands.Push` ⇒ 文档变了但工作区仍"干净" ⇒ `SaveAllScenes`（只存脏场景）静默漏写。既有 8 处结构命令（加/删/移动节点、增删组件）全中 | 统一入口 `PushStructuralCommand`：入栈后 `Workspace.MarkActiveDirty()`；10 个调用点全部改走它 |

> 第二条是 P2 首轮自检直接抓到的："实例化 3 次后按保存，文件里却没有模板" —— 正是"看起来保存了、其实没写"。

### 15.4 边界（仍成立）

- 模板内**不允许**再放实例（v1）：保存时拒绝；装载时整份模板判无效（P1.15）。
- 实例级结构覆盖仍未开放（删/移模板节点、增删组件 → 用「拆离实例」）。
- 模板保存后的自动同步只刷新**无未保存改动**的标签；有改动的标签标记待刷新，保存/重开时生效（并给出提示，不抢焦点、不丢相机）。
- 覆盖写回路由（检查器改属性 → 落覆盖表）仍是 **P3**；P2 只在"实例化落点/替换保位置"两处写覆盖。

---

## 16. 既有红灯清理（2026-12-06，ConsoleVerify 恢复全绿）

| 断言 | 根因 | 处理 |
|---|---|---|
| M2.1 `ScriptBehaviour.StateMachine` | 脚本 API 收敛后便捷属性没补回 | 新增 `StateMachine`（返回 `AnimationStateMachineComponent`） |
| M2.1 16 项实用 API | 缺 `Get/Add/Has/Find` | 新增四个便捷方法（`Get<T>/Add<T>/Has<T>/Find(path)`；命名遵守 Bound* 前缀决策） |
| SG23 端到端脚本新 API | 测试仍用 `Node/Transform` 与已删除的 `TriggerFiredEvent` | 改为 `BoundNode/BoundTransform` + 探针事件 `ProbeEvent`（实现 `Script.API.IEvent`） |
| CANVASSHAPE2 v1 默认背景 | v2→v3 居中迁移会产生一条**设计内**告警，旧断言要求零告警 | 改为"除迁移告警外零告警"（仍校验图元数/背景默认值） |
| GUISCHEMA ComboBox 颜色 Reset | `itemHoverBackground`/`dropButtonHover` 没有清空还原动作 | 补 `ClearItemHoverBackgroundColor/ClearDropButtonHoverColor` + `ColorResets` 两条映射（颜色含重置 60→62） |

结果：**1429 PASS / 0 FAIL**，全部段末哨兵（CONSOLEVERIFY 各段 + `SNTPL_ALL_PASS`）齐出。

---

## 17. P3 落地记录（2026-12-07，已实现）

### 17.1 新增/改动

| 文件 | 作用 |
|---|---|
| `EditorApp.Templates.cs` | 覆盖 API：`IsTemplateOverride` / `HasTemplateOverrideForHost` / `TryWriteTemplateOverride` / `RevertTemplateOverride` / `RevertAllTemplateOverrides` / 模板基准读取；外部改动戳 `RefreshTemplateStamps`；实例根指针 `InstanceRootOf` |
| `EditorApp.cs` | `ApplyPropertySilent` 在写文档的同时落覆盖（模板派生节点；节点自身属性走 `$node`） |
| `UI/InspectorPanel.cs` | 属性标题后缀 `[覆盖]` + 同行「还原」按钮；有覆盖的组件头**默认展开**（否则标记藏在折叠里发现不了） |
| `UI/HierarchyPanel.cs` | 实例根右键「还原全部覆盖（N 项）」 |
| `Scenes/SceneTab.cs` | `TemplateStamps`（每标签各模板文件戳） |
| `EditorApp.Tabs.cs` | 装载/激活/刷新时维护戳；「已激活标签待刷新」改为**从磁盘重载**（原来只做内存重建，模板改了看不到） |
| `NodeTemplateCodec`（引擎） | `TemplateInstanceRoot` 运行时指针 + `RebuildInstanceLinks`；`SceneGraphNode.SetDocument` 替换文档后自动重建（撤销/重做/命令回放必经） |
| `Play/PlayBuildService.cs` | 构建前设 `TemplateSource = FileNodeTemplateSource(Content)` |
| `Play/BuildPreflight.cs` | 模板引用只按**实例根**登记（原来每个派生节点都记一次） |
| `Data/AssetImporter.cs` | 资产白名单补 `.sntpl` |
| `Player/SceneProjectGame.cs` | 运行期诊断：`模板实例：N 个 / 展开节点 M 个` |

### 17.2 实测证据

| 项 | 结果 |
|---|---|
| `--selfcheck-tpl` | **25 条 PASS**（新增 P3-1…P3-5c 共 9 条），`TPL_ALL_PASS`，EXIT=0 |
| ConsoleVerify | **1429 PASS / 0 FAIL**，`SNTPL_ALL_PASS` |
| 编辑器 `--selfcheck` | **114 PASS / 0 FAIL** |
| `--selfcheck-tabs` | `TABS_ALL_PASS` |
| 6 目标构建 | 全部 **0 error**；Scaffold 四项 verify 全 PASS |
| **F5 端到端（无头构建）** | `BUILD_PASS scenes=1 assets=2 refs=1`；`PLAYER_VALIDATE_PASS errors=0`；产物含 `Content/Templates/Hero.sntpl` |
| **Player 运行期** | `模板实例：3 个 / 展开节点 6 个`；`PLAYER_SMOKE_PASS frames=60`；无任何模板告警 |
| UI 取证 | `_tpl_override.png`：检查器显示 `位置 [覆盖] 还原` + `X=33.00`；层级三个 `Hero [模板]` |

P3 断言值：改 Gun.Position → 覆盖表 `1` 条、检查器可识别、`x=7`；落盘 JSON 有 `TemplateOverrides` 且**无** `"Gun"`；
还原后 `x=1`、覆盖移除；撤销还原 `x=7` 且覆盖回来；重做再回 `1`；
还原全部 `reverted=1 / left=0 / x=1`；
外部改模板 → 戳变化 → 刷新取 `42`；脏标签拒绝刷新（`needsReload=True`）；保存后激活补刷新取 `55`。

### 17.3 P3 过程中发现并修复的四个缺陷（都是"只在某条路径上炸"）

| 缺陷 | 症状 | 修复 |
|---|---|---|
| **资产白名单缺 `.sntpl`** | 编辑器里一切正常（模板源直接读文件），但 `assets.json` 没有模板条目 ⇒ 打包预检报"模板缺失"并**阻断 F5** | `AssetImporter.SupportedExtensions` 补 `.sntpl` |
| **构建流程没设模板源** | 无头/CI 构建走 `BuildPreflight` 时 `TemplateSource` 为空 ⇒ 实例被装成 `[模板缺失]` 占位 ⇒ 预检误报、构建失败 | `PlayBuildService.Build` 开头按本次工程 Content 设置文件版模板源 |
| **文档快照替换丢运行时指针** | 撤销/重做后 `TemplateInstanceRoot` 为空 ⇒ 覆盖判断失效（撤销还原后 `[覆盖]` 消失、还原全部返回 0） | 指针不落盘；`SceneGraphNode.SetDocument` / 图装载时统一 `RebuildInstanceLinks` |
| **待刷新走内存重建** | 已激活标签 `NeedsReload` 时只 `ReloadScene`（旧文档再画一遍）⇒ 外面改了模板看不到新值 | 改为 `TryRefreshTabFromDisk`（脏标签拒绝并保留标记） |

### 17.4 边界（P3 之后仍成立）

- v1 禁嵌套模板；实例级结构覆盖仍用「拆离」。
- 外部改动检测粒度 = **标签激活时**（不在后台轮询）；脏标签不会自动刷新，只标记 + 提示。
- 覆盖写回只覆盖 `[SceneProperty]` 属性；节点自有字段（Name/Enabled/TimeScale）仍写文档字段（可后续并入 `Kind=field`）。

---

## 18. 场景打开/新建/导入三处体验修复（2026-12-07，用户反馈）

### 18.1 根因（都不是"少写一个 if"，而是模型缺一层）

| 反馈 | 根因 |
|---|---|
| ① 场景拖到视口 / 右键场景无法开标签 | 两处叠加：(a) 视口**不是**场景拖放落点（只接受了模板 payload）；(b) 场景面板只列"当前标签的组合图"——**每一行都已在当前标签内**，`OpenSceneTab` 去重后只会聚焦自己，所以"开标签"看起来永远是没反应 |
| ② 新建场景直接跳层级、像换了个项目 | `NewScene` 走 `OpenSceneTab(focus:true)` ⇒ 新场景抢走活动标签；且它只作为独立标签存在，工程层面没有"所有场景"的视图 |
| ③ 导入场景全挂到当前场景下 | `AddExistingSubScene` 是"挂成当前活动场景的子场景"，而工程里没有"只入库、按自身引用关系摆放"的入口 |

### 18.2 改动

| 文件 | 作用 |
|---|---|
| `Data/ProjectSceneIndex.cs`（新） | **工程场景树**：工程清单 + 各 `.scene.json` 的 `SubScenes` 引用 + 标签状态 → 按父子排序的只读树（mtime 缓存、环保护、被引用但未入库显示"未入库"、缺失文件保留占位） |
| `EditorApp.ProjectScenes.cs`（新） | `RefreshProjectScenes` / `OpenProjectScene` / `NewProjectScene`（后台标签）/ `ImportProjectScene`（只入库）/ `RemoveProjectSceneFromList` / `SetEntrySceneByPath` / `CreateSubSceneUnder` / `AddExistingSubSceneUnder` |
| `UI/ScenePanel.cs` | 顶部新增「工程场景（N 个，按父子关系排列）」表：缩进层级、状态（`[入口]`/当前标签/已打开/未入库/文件缺失）、`打开|定位` 按钮、行拖拽源、右键（开标签/设入口/在此场景下新建子场景/添加已有子场景/从工程移除） |
| `UI/ViewportPanel.cs` | 视口**统一拖放目标**：场景 payload → 以标签页打开；模板 payload → 落点实例化（同一 `BeginDragDropTarget` 内分派） |
| `EditorApp.cs` | `NewScene` 统一委托 `NewProjectScene`（后台标签 + 入库 + 刷新场景树）；`RefreshCatalog`/`SetEntryScene` 刷新场景树 |
| `EditorApp.Tabs.cs` | 打开/关闭/激活标签后刷新场景树（"当前标签/已打开"状态随之更新） |
| `UI/*` | 把字体图集不含的 `★` 改为 `[入口]` / `!`（场景面板、场景右键菜单、标签栏、状态机面板） |

### 18.3 实测证据

| 项 | 结果 |
|---|---|
| `--selfcheck-tabs` | **17 条 PASS**（新增 14a/14b/14c），`TABS_ALL_PASS` |
| `--selfcheck-tpl` | **25 PASS**，`TPL_ALL_PASS` |
| 编辑器 `--selfcheck` | **114 PASS / 0 FAIL** |
| ConsoleVerify | **1429 PASS / 0 FAIL** |
| 6 目标构建 + Scaffold 四项 verify | 全绿 |
| UI 取证 | `_scenes_panel.png`：工程场景表 7 项，`D.scene` 缩进显示为 `B.scene` 的子级，`C.scene` 标 `[入口] 启动场景`，操作列 `打开/定位` 正常 |

新增断言值：
- **14a** 工程场景树 `E→F→G` 深度 `0/1/2`，`F.Parent=E`、`G.Parent=F`（父子来自文件里的 `SubScenes`，不是"当前活动场景"）。
- **14b** 后台打开 E 时活动标签仍是原标签（新建场景不再抢视图）。
- **14c** 从工程移除 G 后：清单里没有、文件仍在、因仍被 F 引用而在树里显示为"未入库"。

### 18.4 边界

- 标签栏**空白区**仍不是落点（逐标签 + 视口都可落；空白区留待用 `BeginDragDropTargetCustom` 补）。
- 工程场景树是**只读视图**：装配编辑（顺序/启用/清屏色/移除引用）仍在下方「当前标签组合」表里做。
- 新场景/导入默认**后台打开**；要切过去请点该行「打开」或双击。

---

## 19. 标签单击切换 + 子场景独立打开（2026-12-07，用户反馈）

### 19.1 单击标签不切换的根因与修复

- 根因：标签激活只靠 `IsItemClicked(Left)`；点到标签内部绘制区/关闭按钮附近时该判定可能不成立，
   而 ImGui 自身的选中态已经变了 ⇒ 表现为"点一下没反应，得再点一次（像双击）"。
- 修复：标签栏在看完全部标签后，**跟随 ImGui 自己的选中态**（`selectedByImGui != ActiveTab ⇒ ActivateTab`）；
  唯一例外是"本帧刚消费了程序化聚焦请求"（`focusRequest != null`）——跳过这一帧即可避免
  之前"程序化切标签后被跟随逻辑切回去"的回归。
- 工程场景表行也改为**单击即打开/定位**（原来是双击），三级行为：
  已独立打开 → 聚焦；在当前标签内 → 定位到该层；在别的标签内当子场景 → 独立开标签。

### 19.2 子场景独立打开

- `OpenSceneTab(path, focus, standalone)` 新增 `standalone`；`OpenSceneTabStandalone(...)` 为便捷入口。
  默认仍"一文件一文档"（定位到父标签），显式独立打开则跳过父标签去重。
- 入口：
  - 工程场景表右键「独立打开为标签页」「定位到所属标签」；
  - 当前标签组合表行右键「独立打开为标签页」；
  - 工程场景表单击（当该场景属于**别的**标签时按独立打开处理）。
- 一致性：独立打开会提示"两份内存文档"；`MarkTabsContainingPathStale` 在**保存后**把其它持有同一文件的
  标签标为待刷新（切回时按 `TryRefreshTabFromDisk` 从磁盘重载，脏标签拒绝刷新并保留改动）。

### 19.3 实测

| 项 | 结果 |
|---|---|
| `--selfcheck-tabs` | **19 条 PASS**（新增 15a/15b），`TABS_ALL_PASS` |
| `--selfcheck-tpl` | 25 PASS，`TPL_ALL_PASS` |
| 编辑器 `--selfcheck` | 114 PASS / 0 FAIL |
| ConsoleVerify | 1429 PASS / 0 FAIL |
| 6 目标构建 | 全绿 |
| 新增断言值 | 15a：`tabs 4→5`，`owner=B.scene`、`standalone=D.scene` 并存；15b：保存独立标签后父标签 `NeedsReload=True` |

### 19.4 边界

- 同一文件的两份内存文档**同时编辑**仍可能互相覆盖：保存后另一边只会"待刷新"，脏了就拒绝刷新（有提示）。
  需要强一致时应先关掉一边，或使用「定位到所属标签」在父标签里编辑。
- 工程场景表的单击会**切换视图**（打开/定位）；只选中不切换可用右键菜单或先按住拖动。

---

## 20. 子场景标签 = 同一文档的共享视图（2026-12-07，用户纠正）

### 20.1 上一版的问题

上一版"独立打开子场景"走的是 `LoadTabFromDisk`：新建一份 `SceneWorkspace` ⇒
**第二份文档实例**，并且 `EnsureMainCameraNode` 会给它**再加一个编辑器主相机**。
用户明确要求：不要独立数据载体——子场景标签与父场景**共享同一份实例**，任何一边改动都是改同一份数据。

### 20.2 新模型

| 项 | 行为 |
|---|---|
| 打开 | `standalone` 不再装载文件：找到"包含该场景的父标签"，新标签 **`Workspace` 直接指向父标签的同一实例**，标记 `IsSharedSubSceneTab`；没有父标签时才按根场景装载（此时加相机是正确的） |
| 切标签 | 同一工作区的两个标签走**快速路径**：不重建场景、不重选相机，只按标签自己的 `ActiveScenePathLabel` 切活动子场景 + 应用相机/选择 |
| 相机 | 共享视图不创建任何相机；活场景始终是父组合那一棵（自检 15e：子场景文档里不会多出 `MainCameraNode`） |
| 编辑 | 同一份数据：共享标签里标脏，父标签立刻是脏的（自检 15b） |
| 保存 | `SaveAllScenes` 按工作区**去重**，不会保存两遍；保存后同一工作区的标签**不会**被标"待刷新"（自检 15c） |
| 关闭 | 关闭共享视图只摘标签（活动时先切回拥有者，不重建）；关闭拥有者会**连带关闭**它的共享视图；「关闭其它/右侧」保护同一工作区 |
| 会话 | 共享视图是派生态，**不写入** `LastOpenSceneTabs`（父标签恢复组合即可） |
| 刷新 | 共享视图不自行 `TryRefreshTabFromDisk`（由拥有者刷新，同一实例自然更新） |
| 未保存确认 | 按**工作区**聚合，不会把同一份数据算两次 |

UI 文案同步：菜单项改为「在独立标签中查看」，tooltip 明确"与父标签共享同一份数据，不是复制体"。

### 20.3 实测

| 项 | 结果 |
|---|---|
| `--selfcheck-tabs` | **21 条 PASS**（15a–15e 全部），`TABS_ALL_PASS` |
| `--selfcheck-tpl` | 25 PASS，`TPL_ALL_PASS` |
| 编辑器 `--selfcheck` | 114 PASS / 0 FAIL |
| ConsoleVerify | 1429 PASS / 0 FAIL |
| 6 目标构建 | 全绿 |
| 关键值 | 15a `tabs 4→5` 且 `sharedWorkspace=True`；15b `ownerDirty=True sharedDirty=True`；15c `parentNeedsReload=False`；15d 关闭视图后 `active=B.scene`；15e `shared=True hasCamera=False` |

### 20.4 边界

- 共享视图只对"已在某个标签里装载的场景"成立；工程里**尚未打开**的场景仍按根场景开标签（会补主相机节点，这是根场景的正确行为）。
- 共享视图不持久化：重开工程只恢复父组合标签；需要再看子场景点一下即可。

---

## 21. 跨场景节点引用（子场景 → 直接父场景）2026-12-08

### 21.1 用户定调的语义

1. 引用是**指针**（目标：直接父场景的节点 Guid），不是拷贝出来的第二份数据源。
2. 装载时把目标**整棵子树**克隆进**本子场景**；只有本子场景的 `Scene` 会跑它的初始化/更新/渲染/脚本。
3. 子场景里对引用节点的一切操作（改属性、删/增子节点、销毁）**只作用于本场景内的这份克隆**；
   父场景与其它子场景零影响。
4. 子场景可几乎完全掌控该节点，唯一受限的是**重要生命周期操作**不会越过场景边界（删除 = 只删本场景内的引用/克隆）。
5. v1 **只允许引用直接父场景**（不允许跨到祖先/兄弟场景）。
6. 父场景删除目标节点 ⇒ 引用**自动移除**；删除前必须展示"哪些子场景引用了它"并二次确认。

### 21.2 数据与编解码

| 项 | 内容 |
|---|---|
| 标记 | `SceneNodeData.ReferenceNodeGuid`（引用根 = 目标 Guid）、`ReferenceSourceGuid`（克隆体来源，仅内存）、`ReferenceAttachTo`（临时子节点挂载点） |
| 覆盖 | 复用现有实例覆盖表 `TemplateOverrides`（模板/引用共用同一结构与同一套 `[覆盖]`/还原 UI） |
| 临时子节点 | `ReferenceChildCollection : EngineCollection<SceneNodeData>`（只存用户在子场景里追加的子节点；**磁盘态**存在这里，展开时并入 `Children`） |
| 折叠 | `SceneNodeReferenceCodec.FoldInPlace`：只留标记 + 覆盖表 + 临时子节点；克隆体整棵剥掉；幂等 |
| 展开 | `ExpandGraph`（父在前）：克隆目标子树 → 根沿用持久化 Guid、子节点 `MD5(引用根, 来源节点)` 派生 → 套覆盖 → 临时子节点归位 → 挂 `ReferenceInstanceRoot` 指针 |
| 自动移除 | 目标不存在 / 根场景里的引用 / 目标子树内已含引用（v1 禁嵌套）/ 环 / 层级超限 ⇒ 移除并告警 |
| 链路 | 写盘：`SaveToFile` 一次克隆 → 引用折叠 → 模板折叠；装载：`SceneDocumentGraphLoader.Load` 图就绪后统一展开（`LoadFromFile` 不做，缺父文档会把引用误删） |

### 21.3 编辑器

- 层级右键「引用父场景节点…」→ 对话框列出**直接父场景**的候选（排除根/含引用/模板实例根）；
  创建即展开，层级显示 `[引用]`，tooltip 写明"只在本子场景生效"。
- 覆盖写回复用 `ApplyPropertySilent` 路由（`InstanceRootOf` 现在同时识别模板实例根与引用实例根），
  检查器照旧显示 `[覆盖]` + 还原；还原基准按实例类型取 `.sntpl` 或**直接父场景文档**。
- 右键引用根：「定位到父场景节点」「移除本引用（父场景节点不受影响）」。
- **删除父节点**：`ConfirmDeleteWithReferences` 列出引用清单（按子场景分组计数）→ 确认后先压入各子场景的
  "移除引用"快照命令，再压父节点删除命令 ⇒ 撤销先恢复父节点、再恢复引用。
- Player 诊断新增：`父场景引用：N 个 / 克隆节点 M 个（只在本场景内运行）`。

### 21.4 实测

| 项 | 结果 |
|---|---|
| ConsoleVerify | **1438 PASS / 0 FAIL**；新段 **NODEREF 9/9**，`NODEREF_ALL_PASS` |
| `--selfcheck-noderef` | **8/8 PASS**，`NODEREF_UI_ALL_PASS` |
| `--selfcheck` | 115 PASS / 0 FAIL |
| `--selfcheck-tabs` | `TABS_ALL_PASS` |
| `--selfcheck-tpl` | `TPL_ALL_PASS` |
| 6 目标构建 + Scaffold 4 项 verify | 全绿 |
| 数据层关键值 | NR.1 磁盘 `hat=False aura=True`；NR.3 引用侧 `PlayerLocal x=99`；NR.4 父场景 `Player x=10`；NR.5 覆盖 99 / 未覆盖跟随父改 7、派生 Guid 稳定；NR.7/NR.8 `warn=1`；NR.9 派生 Id 确定性 |
| 编辑器关键值 | Ref.4 `refX=55 parentX=10`；Ref.5 落盘往返 `refX=55`；Ref.7 取消后保留 + 清单含 `P / C（1 处引用）`；Ref.8 确认后 `parentGone=True refsGone=True` |

### 21.5 顺带修复

`PathLabel` 面包屑分隔符 `›`（U+203A）与工程树的 `‹工程根›` 字体图集无字形（渲染成 `?`）⇒ 改为 ` / ` 与 `[工程根]`；
Scaffold `verify-scene-graph` 的期望字符串同步更新。

### 21.6 边界

- v1 禁止嵌套引用；引用目标的子树内不得含引用/模板实例根（候选列表已过滤；装载侧再判一次）。
- 引用只在**同一组合图**内有效；子场景需要单独编辑请用「在独立标签中查看」（共享父工作区，见 §20）。
- 引用根的子节点增删在磁盘上只记录在 `ReferenceChildren`；删除目标自带子节点暂不开放（v1 与模板一致）。

---

## 22. 共享子场景标签 = 以该子场景为根的独立编辑视口（2026-12-08）

### 22.1 问题

上一版共享标签只换了"活动子场景"，**视图仍按整张组合图装配**：
层级里父场景（MainScene）仍是根、"场景"列表是整组合、视口里还渲染父场景的节点/相机。
用户要求：聚焦子场景标签时，父场景不应进入这个视口；层级根场景 = 当前编辑场景；它只是"共享同一份文档的全新编辑视口"。

### 22.2 修复

| 层 | 改动 |
|---|---|
| 装配 | 新增 `SceneGraphNode ViewRoot`：共享标签 = 该子场景节点，其它 = 工作区根；`ReloadScene` 对前者用 `SceneDocumentGraph.FromSubtree(viewRoot)` **只装配子树**，并让该根持有编辑相机（`createFreeCamera: node.IsRoot || node==viewRoot`）——相机是视口的，不写进文档 |
| 切标签 | "同工作区快速路径"增加条件：**视图根相同**才跳过重建；父组合 ↔ 子场景视图互相切换一定重建（仍不重读磁盘，文档同一实例） |
| 层级 | 场景列表与节点树都用 `ViewNodes()`（视图子树）；标题区分「组合场景 / 当前子场景」；缩进以视图根为 0 基准 |
| 显示名 | `ViewDisplayLabel`：视图内去掉父场景面包屑（`MainScene / SubScene` → `SubScene`），节点标题与状态栏同步 |
| 场景面板 | 「当前标签组合」表与统计也按视图子树（共享标签显示"共 1 个场景"） |

### 22.3 实测

| 项 | 结果 |
|---|---|
| `--selfcheck-tabs` | **25 条 PASS**（新增 15f/15g/15h），`TABS_ALL_PASS` |
| `--selfcheck-tpl` / `--selfcheck-noderef` | 全 PASS |
| `--selfcheck` | 114 PASS / 0 FAIL |
| ConsoleVerify | 1438 PASS / 0 FAIL |
| 6 目标构建 + Scaffold 4 verify | 全绿 |
| 关键值 | 15f `root=D nodes=1 isRootScene=True`；15g `ViewDisplayLabel=D`；15h 切回父标签 `nodes=2 graph=2` |

UI 取证 `_shared_view.png`：激活 `D.scene` 标签时，层级显示「场景（当前子场景，共 1 个）→ D」、「节点 · D」，
视口只有子场景内容，父场景（界面/棋盘）完全不出现；场景面板工程树仍显示 A→B→D 的父子关系。

### 22.4 边界

- 焦点视图只收窄**装配与面板范围**，文档仍是同一实例：在共享标签里改的内容，父标签里立刻可见（同一份数据）。
- 子场景自身的子场景会一起进入视口（子树），父场景的兄弟节点不会。
- 引用节点（父场景节点克隆）仍按 §21 出现在子场景视口里，标记 `[引用]`。

---

## 23. 禁用子场景 + 共享标签编辑 的三处真因（2026-12-08，用户报告）

### 23.1 现象

主场景 + 子场景共享标签同时打开；禁用该子场景后：
① 共享标签没有任何"已禁用"提示；② 在共享标签里编辑，重新启用并切回主场景时**改动不生效**，
只有再在启用状态下改一次才生效。

### 23.2 真因（三个叠加，全部代码级）

| # | 真因 | 后果 |
|---|---|---|
| 1 | `CaptureActiveTabView` 用**工作区全局 `ActiveNode`** 覆盖了共享标签自己的"活动子场景"记录 | 切回共享标签时恢复到**父场景 P**，`Document` 变成父文档 ⇒ 后续编辑写进 **P**（子场景文档没变），看起来"改了没保存" |
| 2 | 结构重建（启用/禁用）换 `SceneWorkspace` 实例时，**共享标签仍指向旧工作区** | 共享标签的编辑把脏标记标在旧工作区；`SaveAllScenes` 按新工作区去重 ⇒ 漏写；随后主标签又被标"待刷新"从磁盘重载 ⇒ 改动被吃掉 |
| 3 | 聚焦视图的"忽略根禁用"判定用了**沿 Parent 找到的链根** | 共享视图根（子场景）在文档图里仍有父 → 判定失败 → 装配出 0 个场景（被上层 catch 吞掉）⇒ 视口仍是旧的/空的 |

### 23.3 修复

1. `CaptureActiveTabView`：共享标签**不再**用全局 `ActiveNode` 覆盖；`SetActiveScene` 在共享标签里切换子场景时写回该标签自己的 `View.ActiveScenePathLabel`；无记录时 `ApplyTabActiveScene` 落到视图根。
2. `Workspace` setter：工作区实例被替换时，把所有 `IsSharedSubSceneTab` 且指向旧实例的标签**一起换绑**并清 `NeedsReload`。
3. `SceneGraphAssembler.Build(..., bool ignoreRootDisabled)`：按**本次装配的图根**判断（不是沿 Parent 的链根）；`ReloadScene` 在聚焦视图下传 `true`。
4. 提示：标签标题后缀 `[已禁用]`；层级标题「场景（当前子场景 · 已禁用装配）」+ 橙色说明"此处编辑仍会保存"。
5. 回归：新增 `--selfcheck-disabled`（9 条断言）+ `--disabled-shot` 取证。

### 23.4 实测

| 项 | 结果 |
|---|---|
| `--selfcheck-disabled` | **9/9 PASS**，`DISABLED_ALL_PASS`：编辑落文档→写盘→启用后主场景可见（`nodes=2`）→磁盘往返仍在 |
| 其余 | tabs / tpl / noderef / selfcheck 全 PASS；CV 1438/0；6 目标 + Scaffold 4 verify 全绿 |
| 截图 | `_disabled_tab.png`：`C.scene [已禁用]` + 层级橙色提示 + 仅显示 C 自己的节点 |

---

## 24. P0 修复（一致性审查 §13 前两项，2026-12-08）

| 项 | 修复 | 断言 |
|---|---|---|
| 模板夹带引用 | `RequestSaveNodeAsTemplate` / `SaveNodeAsTemplate` 增加 `SceneNodeReferenceCodec.ContainsReference` 拒收（提示先移除引用/拆离） | noderef **5d**：返回 null + 消息含"引用" |
| 父文档改动后引用克隆不刷新 | 新增 `RefreshReferenceClonesForScene(parentScene)`（按**父场景图节点**定位，避免文档快照替换后引用相等失效）；挂三处：`ApplyDocumentToScene`（撤销/命令应用）、`ApplyPropertySilent`（属性级）、`PushStructuralCommand`（结构突变） | noderef **5b**：父改 Position 33 ⇒ 克隆 33；**5c**：父删子节点 ⇒ 克隆子树同步移除（`children=0`） |

> 实现要点：刷新 = `FoldInPlace`（折叠回标记+覆盖+临时子节点）→ `ExpandDocument`（按父文档重新克隆）；覆盖与临时子节点保留、派生 Guid 稳定。

---

## 25. P1 一致性改进（2026-12-08）

1. **场景外部戳 + 原子写 + 冲突保护**：`SceneFileStamps` 覆盖工作区全部场景；外部改动在激活时比对——
   干净标签自动重载；有未保存改动则置 `ExternalChangeDetected`，「保存全部」跳过该标签、单独保存弹确认（可替换的 override 供自检）。
   写盘改 `WriteAtomically`（临时文件 + `File.Replace`），杜绝半截 JSON。
2. **打开场景不再注入相机**：移除 `LoadTabFromDisk` 的 `EnsureMainCameraNode`；编辑器取景用 `EditorScene` 视图相机。
   （新建场景仍显式生成相机节点，那是创作默认值，不是"打开即改写"。）
3. **资产注册表单点化**：`AssetKindRegistry`（扩展名 → 种类 → 运行时类型 / 清单类型 / 扫描集合），
   Catalog / Importer 全部委托；新增类型只改一张表。
4. **F6 与 F5 同源**：新增 `TryBuildPreviewGraph`，全部场景落盘才允许预览，失败中止并给出原因（删除内存克隆回退）；
   首次预览提示"会先保存"。

回归：新增 `--selfcheck-stamp` **7/7**；`--selfcheck` 114；tabs/disabled/tpl/noderef 全 PASS；
CV **1442/0**（含 `ASSETREG_ALL_PASS`）；6 目标 + Scaffold 4 verify 全绿。

---

## 26. 关卡槽 P2（2026-12-08）

- **数据**：`LevelCatalogAsset`（`.lvlset`：关卡 Id / 相对场景路径 / 显示名 / 默认）；场景文档新增 `LevelSlotCatalog` + `LevelSlotDefault`，**不把关卡写进 `SubScenes`**（避免全量装配）。
- **运行期**：引擎 `SceneDirector`（Replace 语义：卸旧 → 载文档 → 单文档装配 → 挂到外壳场景）；关卡不声明主相机；事件与失败回滚齐全。
- **编辑器**：场景面板「关卡槽」区（目录/预览下拉/设为默认/打开关卡标签）；`ReloadScene` 只挂预览关；层级显示只读预览行。
- **打包**：`.lvlset` 注册为资产（string）；预检校验目录与每个关卡文件并登记引用。
- **验证**：`--selfcheck-levelslot` 6/6；CV 1445/0（LEVELCAT 3/3、ASSETREG 4/4）；6 目标 + Scaffold 全绿；截图 `_levelslot.png`。

### 26.1 顺带修复：自检临时目录不再写工程盘

自检临时工程原先建在 `bin/Debug/net8.0-windows/selfcheck-*`（工程盘），其中的 F5 夹具会带一份 PlayerHost 副本（数百 MB）；
删除时被系统放进回收站，越跑越占空间。改为 `%TEMP%/StoneEngineSelfCheck/<name>/<时间>`（系统盘临时目录），自检结束即删。

---

## 26. 关卡槽 P2（2026-12-08）

- **数据**：`LevelCatalogAsset`（`.lvlset`：关卡 Id / 相对场景路径 / 显示名 / 默认）；场景文档新增 `LevelSlotCatalog` + `LevelSlotDefault`，**不把关卡写进 `SubScenes`**（避免全量装配）。
- **运行期**：引擎 `SceneDirector`（Replace 语义：卸旧 → 载文档 → 单文档装配 → 挂到外壳场景）；关卡不声明主相机；事件与失败回滚齐全。
- **编辑器**：场景面板「关卡槽」区（目录/预览下拉/设为默认/打开关卡标签）；`ReloadScene` 只挂预览关；层级显示只读预览行。
- **打包**：`.lvlset` 注册为资产（string）；预检校验目录与每个关卡文件并登记引用。
- **验证**：`--selfcheck-levelslot` 6/6；CV 1445/0（LEVELCAT 3/3、ASSETREG 4/4）；6 目标 + Scaffold 全绿；截图 `_levelslot.png`。

### 26.1 顺带修复：自检临时目录不再写工程盘

自检临时工程原先建在 `bin/Debug/net8.0-windows/selfcheck-*`（工程盘），其中的 F5 夹具会带一份 PlayerHost 副本（数百 MB）；
删除时被系统放进回收站，越跑越占空间。改为 `%TEMP%/StoneEngineSelfCheck/<name>/<时间>`（系统盘临时目录），自检结束即删。

---

## 27. P3 第一片 + 清理命令（2026-12-08）

- **Player**：`Scenes.Change` 后按入口场景 `LevelSlotCatalog` 挂默认关；`SceneDirectors.Ambient` 供脚本切关。
- **关卡引用外壳**：`LoadFromFile(path, externalParent)` + `SceneDirector(referenceParent)`；编辑器预览同样传外壳文档。
- **`--clean-artifacts`**：默认 dry-run；`--clean-apply` 删除；`--older-than=N` 按最后写入时间筛选；
  白名单仅 `%TEMP%/StoneEngineSelfCheck` 与 bin 下旧 `selfcheck-*`。
- **验证**：夹具无头构建 `BUILD_PASS`；Player `关卡槽：已挂载《d》（候选 2 关，其余未装配）` + smoke 30 帧；
  CV 1447/0（含 LEVELCAT 外部父文档、CLEAN 清理器）；7 套编辑器自检全 PASS；6 目标 + Scaffold 全绿。

---

## 28. P3 第二片（2026-12-08）

- **切关事务化**：先装配新关卡（未挂树），成功才卸旧挂新；失败保留当前关卡。
- **预览关卡引用跟随**：外壳改动 → `_previewLevelRefreshPending` → 每帧最多重建一次预览；关卡里的外壳引用克隆同步。
- 自检：levels **9/9**（2b 引用展开 / 2c 外壳改动同步 / 4b 失败保留旧关）；CV 1447/0；6 目标 + Scaffold 全绿。

---

## 29. P3 第三片：异步/分帧切关（2026-12-09）

- `RequestLevelAsync` + 每帧 `Pump`：后台读盘/反序列化 → 主线程装载（模板/引用展开）→ 主线程装配挂载；
  句柄暴露 `State/Progress`，`CancelPending` 取消并保留当前关。
- 失败/取消都保留当前关；Player 通过 `Ticking` 每帧泵。
- 自检 levels **11/11**（新增 7 完成、8 取消）；Player e2e `关卡槽：已挂载《d》（候选 3 关）`；
  CV 1447/0；6 目标 + Scaffold 全绿。

---

## 30. Additive + 跨文档撤销 + 发布路径白名单（2026-12-09）

- **Additive 关卡**：`LevelDefinition.Additive`；`SceneDirector` 改为关卡栈（`MountedLevels/UnmountLevel/Unload`），
  Replace 清全部、Additive 只叠加且幂等；编辑器「叠加预览 / 清空叠加」。
- **跨文档一步撤销**：删除父节点与各子场景引用移除合成 `CompositeCommand`（8b 验证一次撤销全恢复）。
- **发布期白名单**：目录名/关卡路径不得逃出工程根；负向构建验证 `关卡路径越界`。
- 验证：levels 15/15、noderef 12/12、其余自检全 PASS、CV 1447/0、6 目标 + Scaffold 全绿。

---

## 31. 脚本/资产路径白名单（2026-12-09）

- Preflight：`assets.json` 的 uri、关卡目录/关卡路径、脚本目录/脚本文件都必须在白名单内；负向构建已验证拦截。
- ResourceManager：URI 白名单（拒绝对路径/`..`/盘符）；编辑器本地目录用显式 `AllowAbsoluteUris`（仅编辑器打开）。
- 回归：selfcheck 114；CV **1448/0**（SECURITY）；7 套自检 + 6 目标 + Scaffold 全绿。
