# 11. 运行时脚本

模块：`StoneEngine.Script`。运行时 C# 脚本：**Roslyn 编译 + 热重载 + 底层边界门禁 +
脚本包加密分发**。让无源码权限的玩家/关卡设计师写逻辑（沿用引擎 Node/Scene 体系）。

> ## ⚠ 迁移说明（2026-10-10 脚本架构重构）
>
> ### 0. ★ 歧义包装层已删除：`ScriptNode` / `ScriptTransform` / `ScriptAnimator`
>
> 这三个「包装引擎对象的门面」已移除（备份在 `src/Engine/StoneEngine.Script/_obsolete_2026-10-10/`）。
> **你的脚本源码几乎不用改** —— `ScriptBehaviour` 的 `Node` / `Transform` 现在直接返回引擎真实类型：
>
> | 旧写法 | 现状 | 说明 |
> |---|---|---|
> | `this.Node.Transform.X` | **不变** | `Node` 返回真实 `StoneEngine.Nodes.Node` |
> | `this.Transform.AddPosition(...)` | **不变** | `Transform` 返回真实 `StoneEngine.Components.Transform` |
> | `this.Animator?.SetFloat("s", v)` | 改用 `Get<AnimationStateMachineComponent>()` | `StateMachine` 属性已随 Animation 模块可选化移除；Animation 模块启用时用通用 `Get<T>()` 取得真实组件 |
> | `SE.Scene.Find("a/b")` | 返回真实 `Node` | 不再是包装 |
> | `SE.Triggers.AddRectangleTrigger(ScriptNode, …)` | 传真实 `Node` | 同上 |
>
> **需要改的只有两类**：
> ① 显式声明了包装类型变量：`ScriptNode n = ...` → `Node n = ...`；
> ② 事件回调签名写 `ScriptNode` → 改 `StoneEngine.Nodes.Node`（映射统一了，功能不变）。
>
> 删除理由：包装类每次取回都是**新实例**，所以 `a == b` 恒为 false（引用比较必然失败）、
> `GetHashCode` 也不一致；且与真实类型同名造成语义歧义。脚本可直接使用已接入模块的真实类型，包装层只剩代价。
>
> ### 0b. ScriptBehaviour 新增的实用 API
>
> | 分类 | 成员 |
> |---|---|
> | 便捷访问 | `Get<T>()` / `Has<T>()` / `Add<T>()` / `Find(path)` / `GetBehaviour<T>()` / `AddBehaviour<T>()` / `RemoveBehaviour<T>()` |
> | 生命周期与调度 | `Defer(action)`（本帧末执行）/ `After(seconds, action)`（一次性计时器，受节点生命周期约束） |
> | 事件 | `Subscribe<T>(handler)` / `Fire(e)` / 静态 `Unsubscribe(sub)` |
> | 引擎交互 | `Node` / `Transform` / `Scene`；可选模块组件通过 `Get<T>()` 取得，例如 `Get<AnimationStateMachineComponent>()` |
>
> ### 1. 阶段 1：组件驱动面拆分
>
> ### 1. 破坏性变更：组件的逐帧/固定步长逻辑改覆写 `UpdateCore` / `FixedUpdateCore`
>
> 驱动面（`Update` / `FixedUpdate`）已改为**显式接口实现** —— 脚本拿到组件实例也调用不到。
> 你的组件类需要把：
>
> ```csharp
> public override void Update(GameTime gameTime) { base.Update(gameTime); /* ... */ }
> public override void FixedUpdate(GameTime gameTime) { base.FixedUpdate(gameTime); /* ... */ }
> ```
>
> 改为：
>
> ```csharp
> protected override void UpdateCore(GameTime gameTime) { /* ... */ }
> protected override void FixedUpdateCore(GameTime gameTime) { /* ... */ }
> ```
>
> `base.Update/ FixedUpdate(...)` 调用**直接删除**（基类实现为空）。
> 同时 `Enabled` / `UpdateOrder` 属性与 `UpdateOrderChanged` 事件用法**不变**。
>
> ### 2. 更新契约的三层结构（2026-12-01）
>
> | 接口 | 可见性 | 谁用 | 说明 |
> |---|---|---|---|
> | `IUpdatableSettings` / `IFixedUpdateableSettings` | public | 脚本读写 | 只控制 `Enabled` / `UpdateOrder` |
> | `IUpdatable` / `IFixedUpdatable` | public | 脚本/游戏自定义组件 | **外部兼容面**，行为与内部驱动完全一致 |
> | `IUpdatableDriver` / `IFixedUpdateDriver` | **internal** | 引擎组件 | 内部驱动面，脚本编译期 **CS0122** 不可访问 |
>
> 核心循环两段式：先跑完内部驱动面，再跑外部兼容面（同一组件只驱动一次）。
> 隔离靠 `InternalsVisibleTo("StoneEngine")` —— 脚本程序集刻意不在名单里。
>
> ### 3. 旧接口仍可用（兼容期双轨）
> `IFixedUpdateable` / MonoGame `IUpdateable` 保留未删，既有实现无需立即迁移。
>
> ### 4. 运行时越界观测
> 脚本若在回调里主动调用底层入口（如 `node.Update(gt)`、`EngineGame.Graphics`），守卫会记录
> 并输出 `[Script] [SE-BOUNDARY] 底层越界`（**观测层，不阻断运行**）。
> **2026-12-01 起编译期也不再拦截** —— 唯一的硬约束是 internal 可见性。

## 接线

```csharp
Services.AddService(typeof(IScriptSystemInitializer), new ScriptManagerInitializer());
```

不注册则脚本系统不加载，游戏仍可运行。

## 核心对象（脚本侧 API）

脚本**没有沙箱、没有代码检查**：直接 `using` 引擎真实类型（`Node` / `Scene` / `Component` /
`Transform` / `RigidBody2D` …），IO / 反射 / 线程 / `unsafe` 全部可用。
门面层（`ScriptNode` / `ScriptScene` / `ScriptInput` …）已于 2026-10-10「包装层删除」中移除，
**不要再按旧文档写这些类型**。

| 类型 | 说明 |
|---|---|
| `Script` | 全局脚本基类（`OnCreate/OnUpdate/OnFixedUpdate/OnDestroy`）|
| `ScriptBehaviour` | 节点绑定脚本（`Node`/`Transform`/`Scene`/`Get<T>`/`Add<T>`/`Subscribe`/`Defer`）|
| `SE` | 兼容层门面（旧脚本继续可用）|
| `ScriptLog` / `ScriptEventDispatcher` | 日志 / 事件注册 |
| `Node.CollectionAPI`（partial 分类）| **节点树 / 组件表公开入口**：`GetChildren/ChildCount/GetChildAt`、`GetComponents<T>/HasComponent<T>/ComponentCount`；静态 `Find/Create/All/ForEach` |
| `Scene.CollectionAPI`（partial 分类）| `GetNodes/NodeCount/FindNode/ContainsNode/ClearNodes/SetRoot/ForEachNode` |
| `TileMap.CollectionAPI`（partial 分类）| `GetLayers/LayerCount/GetTilesets/TilesetCount/GetTilesetAt` |

> `Scene.Nodes` / `Node.Children` / `Node.Components` 均为 `internal`（2026-12-01）：
> 外部拿不到集合本体，只能走上面两个静态 API 或节点自身的
> `AddComponent/GetComponent/RemoveComponent/AddChild/RemoveChild`。

## 编译与热重载

- `ScriptCompiler`（Roslyn）+ `ScriptCompilation` 编译产物管理；`ScriptOptions` 编译选项。
- `Scripts`（入口）+ `ScriptSourceMode`（源文件/打包）：`Scripts/<name>.cs` 目录，
  **文件保存自动触发热重载**（无需重启进程）。
- 诊断：`ScriptDiagnosticsCollector` 收集编译错误（**只有真正的 C# 编译错误**）。
- 引用集：`ScriptReferencePolicy` 决定脚本能解析哪些**程序集**。范围为引擎底座 + 当前工程
  `EnabledModules` 的已启用模块闭包（如启用 Physics 还会放行其额外程序集 `Aether.Physics2D`）
  + BCL + MonoGame；这是"能不能看到某个类"的前提，**不是**代码内容检查。
  生成脚本 `.csproj` 也按同一份清单只列 ProjectReference（见
  [21-engine-module-config.md](21-engine-module-config.md)）。
- 沙箱：**已不存在**（2026-12-01）。`DangerousApiScanner` / 类型与命名空间黑名单 /
  `[EngineBottom]` 编译期拦截全部删除；限制改由 C# 可见性承担。
- **首次编译时序**：默认后台编译（不阻塞启动）。若宿主在 `OnInitialize` 里**立即构建场景**
  （独立运行 `StoneEngine.Player`、模板游戏），必须设置
  `ScriptOptions.Instance.InitialCompileSynchronous = true`；否则 `SceneScriptBinder`
  绑定时脚本程序集尚未应用，所有 `ScriptComponent` 会被静默跳过（表现为脚本
  `OnCreate` 不执行、输入逻辑不存在）。后续热重载仍是后台编译。
- 独立运行 Player 会把引擎 `DebugLog` 汇入 `player.log`，脚本里的
  `DebugLog.Warn("脚本成功创建并挂载！")` 可直接在输出目录查看。
- 编辑器「引擎设置 → 脚本」的 `ScriptsEnabled` 转发 `ScriptManager.SetScriptsEnabled`：
  关闭只停止脚本 Update，不阻止编译与场景绑定。

## 事件与生命周期

- `ScriptEventDispatcher`：事件派发；`IEvent` 接口；`IFixedUpdateable` 固定步进回调。
- `ScriptNode` 等被编辑后可热替换（reload）。

## 新建脚本模板与自定义模板（2026-12-15）

- **生命周期方法访问修饰符**：`Script` / `ScriptBehaviour` 的 `OnCreate`、`OnUpdate`、`OnSceneActivated`、
  `OnDestroy` 等回调在基类中声明为 `protected internal virtual`，继承脚本里必须写
  **`protected override`**；写 `public override` 会触发 CS0507（无法更改访问修饰符）。编辑器内置模板已统一为
  `protected override`（2026-12-15 修正；旧模板会导致新建脚本一创建就编译报错）。
- **模板服务**：`StoneEngine.Editor.ScriptTemplateService`（`Data/ScriptTemplateService.cs`）：
  - 占位符：`{{ClassName}}`（必填，替换为新建脚本类名）、`{{Namespace}}`（默认 `<工程名>.Scripts`）、
    `{{ProjectName}}`（原始工程名）；允许 `{{ ClassName }}` 带空格写法。
  - `Validate`：非空、必须含 `{{ClassName}}`、不得含未知占位符；`Render` 替换占位符；
    `ResolveTemplate`/`BuildScriptSource` 解析实际使用模板；`SetCustomTemplate`/`SetCustomEnabled`/`GetCustomTemplate`/`IsCustomReady` 维护工程设置。
  - 运行时遇到非法自定义模板（手改 `.smgproj`）→ `DebugLog.Warn` 并回退内置模板，不阻断创建。
- **工程级自定义模板**（随 `.smgproj` 保存；旧工程缺省 `false`/空 = 内置）：
  `UseCustomScriptTemplateBehaviour`、`CustomScriptTemplateBehaviour`、`UseCustomScriptTemplateGlobal`、`CustomScriptTemplateGlobal`。
  行为脚本与全局脚本各维护一份，互不影响。
- **编辑器入口**：
  - `资产 → 新建 → 脚本…`：新建脚本弹窗新增「新建脚本模板」——`使用自定义模板（随工程保存）` 勾选 + `编辑脚本模板…`；
    未设置可用自定义模板时只能用内置模板；从弹窗进入模板编辑后会先关新建弹窗，模板弹窗关闭后自动回到新建脚本（保留类名/类型）。
  - `资产 → 新建 → 脚本模板…`：直接打开模板弹窗；分「行为脚本 / 全局脚本」两页签，多行代码编辑、
    实时代码校验（未知占位符/缺 `{{ClassName}}` 禁止保存）、`保存并启用`、`恢复内置默认`、`关闭`。
  - 模板仅影响之后新建的脚本；不会改已有脚本、脚本工程 `.Scripts.csproj` 或 `ExampleScript.cs` 等既有示例。
- **自检/取证钩子**：`EditorUi.OpenNewScriptDialog(kind)` / `OpenScriptTemplateDialog(kind)`、
  `ScriptTemplateDialogOpen` / `NewScriptDialogOpen` / `ScriptTemplateDialogKindIndex`、
  `CloseNewScriptDialogForSelfCheck()` / `CloseScriptTemplateDialogForSelfCheck(reopenNewScript)`；
  CLI `--panel=new-script`、`--panel=script-template`（`STONE_SCRIPT_TEMPLATE_KIND=0|1` 控制初始页签）；
  `EditorApp.OpenNewScriptDialog` / `OpenScriptTemplateDialog` 同步转发。

## 打包与加密

- `ScriptPackageBuilder`：把脚本编排成包；`ScriptPackageFormat` 格式；
  `ScriptPackageCrypto` 加密；`ScriptPackageKeyLocator` / `ScriptPackageLocator` /
  `ScriptPackageReader` 定位与读取；`ScriptPackageKey`（生成键）。
- 配套工具 `tools/StoneEngine.ScriptPackager`（命令行打包器）。

## 示例

- 新建工程的脚本位于 `<工程根>/CSharpProject-NET8.0/Scripts/`；编辑器提供新建脚本/脚本模板对话框。当前检出不包含历史 `templates/` 示例工程。
- 可运行的行为示例可参考 `tools/StoneEngine.ConsoleVerify` 内嵌的脚本编译/事件/绑定回归用例，以及 [CoreAPI：核心契约](../CoreAPI/02-contracts.md) 的脚本系统边界。
- `tools/ScriptApiDocGen`：为脚本可见成员与宿主侧接口生成 [脚本 API 参考](11-script-api.md)。

> 与存档：Script 模块当前无 Component 子类 → 存档参与者 N/A（脚本状态不含持久化责任，
> 业务数据由游戏自己处理）。
