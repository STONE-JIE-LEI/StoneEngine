# 25 骨骼动画策划评审 — 组件集成 / 编辑器工作流 / 脚本与存档 / 人工冒烟

- 任务：`task-4`（owner `editor-save`），重点 §7.8、§9、§10、§11；报告文件：`.temp/skeletal-review/editor-save.md`。
- 评审对象：`docs/CodeWiki/25-skeletal-animation.md`（526 行，状态「策划 / 待评审」）。
- 评审基线：`git HEAD be7683a` + **未提交工作树**（含 Video 模块等大量改动）。凡与 HEAD 不同，本报告以工作树为准。
- 证据标记：**[确认]** 读源码/命令输出直接证明；**[推断]** 由已确认事实推演；**[未验证]** 未执行或当前无法执行。
- 本次实际执行：源码阅读、`git status`、`git diff HEAD -- src/Engine/StoneEngine.Core/EngineModuleCatalog.cs`、`dotnet --version`（8.0.422）、路径/文件探测。**未执行全量构建**（当前无 `StoneEngine.Skeletal` 实现，且按 lead 要求不等待构建）；因此「构建通过」类结论均为未验证，验证命令见 §8。

## 0. 执行摘要（5 行内）

1. 主线（单个 `SkeletonRenderer : RenderableComponent<SkeletalMeshRenderer>` + `SceneSkeletonBinder` + `AssetKind` + `SaveParticipant`）与 Video/Save/Editor 现有模式方向一致，但 §9 清单**漏了至少 7 个真实改动点**；照单施工会编译失败或「选了资产不显示 / 打包丢图集」。
2. **两个 P0 阻断**：① 三个程序集的 `InternalsVisibleTo` 都没有 `StoneEngine.Skeletal`（Core 的 `IUpdatableDriver`、`Node.Components`、`RenderManager.Renderers` 均 internal，至少 3 处 CS0122/无法安装渲染器）；② 文档的 `.skel` + `.skatlas` 同 stem 命名（`hero.skel` / `hero.skatlas`）在 `ResourceManager` 的名字单键注册下必然冲突，`Load<T>` 会抛「注册类型不符」。
3. **一个 P1 打包陷阱**：`AssetDependencyGraph` 的裁剪闭包只认 `.anim/.asm/.sepa/.setmx` 与固定文本名单，不认 `.skel/.skatlas`；一旦构建开启 `PruneUnusedAssets`（默认 false）就会裁掉图集与贴图。
4. §9 还必须补：`InspectorPanel` 的 `ScenePropertyAssetType` 下拉 switch、`EditorApp.ModuleGroupOrder` 定长数组、`EditorFileIconCatalog` 徽标、`ContentPanel` 打开路由、`ApplyPropertySilent` 的实况重绑（或组件 setter 自绑）、`Scaffold` 的手抄存档参与者清单、`Player --probe` 的骨骼统计；`CatalogVersion` 已从 HEAD 的 1 升到工作树的 **3**，应为 `3→4` 而非 `2→3`。
5. 存档章节缺口：未给 `SkeletonRendererSaveParticipant.SaveOrder`（会与 Animator 160 / TrackPlayer 161 / 状态机 162 / Tween 163 抢时序）、`Seek` 未出现在公共 API、`混合状态` 与 Animator 先例相悖、未绑定态 `OnLoad` 未定义；预览面板仍停留在「离屏或复用视口」未决，`AssetEditorRegistry` 能力表语义是「可编辑并保存」，直接塞只读预览会显示失实的「编辑」按钮。

### 最高优先级发现（P0，必须在动工前拍板/修文档）

| # | 级别 | 一句话 | 关键证据 | 处置 |
|---|---|---|---|---|
| P0-1 | 阻断 | 新程序集缺 3 处 `InternalsVisibleTo`，`IUpdatableDriver` / `Node.Components` / `RenderManager.Renderers` 不可访问 | `StoneEngine.Core/UpdateContracts.cs:9-26,126`；`StoneEngine/AssemblyInfo.cs:21-40`；`StoneEngine.Rendering/AssemblyInfo.cs:11-20`；`RenderManager.cs:196`；`Node.cs:148,156` | 分别在 Core、StoneEngine、Rendering 的名单加 `StoneEngine.Skeletal`；§9 补 3 行 |
| P0-2 | 阻断 | `.skel` 与 `.skatlas` 同名 → `ResourceManager` 名字覆盖、`Load<T>` 类型不符抛异常、`Catalog.Find` 取错单 | `AssetCatalog.cs:154,116`；`ResourceManager.cs:147,188-193`；文档 §6.4:209-211、§6.1:142、§6.2:195 | 定死不重名约定（如 `hero.skel` + `hero.atlas.skatlas` + 不同页名），§6/§9/导入器/夹具同步改 |
| P0-3 | 阻断（策划级） | Save 闭包与预览面板路由是「待决策」事项，文档没有收口；不先定会让 P0 的 AssetKind/`AssetEditorRegistry` 加错语义 | §11:443；`AssetEditorRegistry.cs:8-22,40-61,81-103`；`PlayBuildService.cs:598-623` | 见 §4.6、§6.3，交 lead/用户拍板 |

> 其余 P1/P2 的完整清单在 §3、§4；逐条核对表在 §5、§6；可直接照做的人工冒烟流程在 §8。

---

## 1. 评审基线与边界

- 当前工作树**没有** `StoneEngine.Skeletal` 实现与 `.skel/.skatlas` 夹具：`glob **/StoneEngine.Skeletal*` → 0 条，`glob **/*.{skel,skatlas}` → 0 条；`dotnet --version` → `8.0.422`；`src/Engine/StoneEngine.sln`、`src/Editor/StoneEngine.Editor.sln`、`tools/verify-all.ps1` 均存在。**[确认]**
- 工作树**有大量未提交改动**（`git status --short` 列出 40+ 个修改，含 `EngineModuleCatalog.cs`、`AssetCatalog.cs`、`AssetKindRegistry.cs`、`AssetEditorRegistry.cs`、`EditorApp*.cs`、`EditorScene.cs`、`PlayBuildService.cs`、`HeadlessBuild.cs`、Video 模块等）。**禁止回滚；本报告只读源码，仅写本文件。**
- `git diff HEAD -- src/Engine/StoneEngine.Core/EngineModuleCatalog.cs` 显示 `CatalogVersion` 在 HEAD 为 `1`、工作树为 `3`；`git log -1 --oneline` = `be7683a feat: add audio and video file icons with format badges`。**[确认]**
- 以下每条结论后尽量附 `文件:行`；纯文档行号用「§…:行」。

## 2. P0 阻断项（必须先处理）

### 2.1 P0-1 三个 `InternalsVisibleTo` 名单缺 `StoneEngine.Skeletal`（§9 完全没写）**[确认]**

新增 `StoneEngine.Skeletal` 至少要用到三处 `internal` 的引擎内部面；现有名单里都没有它：

| 被访问的内部成员 | 定义 | 现有 IVT 名单 | 新模块会怎样 |
|---|---|---|---|
| `IUpdatableDriver`（internal 接口，§7.8 要求组件实现以被节点按 TimeScale 驱动） | `src/Engine/StoneEngine.Core/UpdateContracts.cs:126` | 同文件 `:9-26`（不含 Skeletal；Video 在 `:23`） | 编译期不可见/无法实现（`Node.cs:827` 靠 `comp is IUpdatableDriver` 驱动） |
| `Node.Components` / `Node.Children`（internal） | `src/Engine/StoneEngine/Nodes/Node.cs:156` / `:148` | `src/Engine/StoneEngine/AssemblyInfo.cs:21-40`（不含 Skeletal；Video 在 `:37`） | `SceneSkeletonBinder` 走 `node.Components.GetAll<SkeletonRenderer>()`（照 `SceneVideoBinder.cs:33-37`）会 CS0122 |
| `RenderManager.Renderers`（internal） | `src/Engine/StoneEngine.Rendering/RenderManager.cs:193-196` | `src/Engine/StoneEngine.Rendering/AssemblyInfo.cs:11-20`（只有 Tilemap/GUI/Particles/Player/SceneAssets/Save/Editor/ConsoleVerify/Scaffold/StoneEngine） | `SkeletalRendererInstaller` 的 `rm.Renderers.Add(renderer)` 无法编译；`ParticleRegistration.cs:40`、`GridRendererInstaller.cs:41` 能写就是靠各自程序集在该名单里 |

- 建议：在 `UpdateContracts.cs:9-26`、`StoneEngine/AssemblyInfo.cs:21-40`、`StoneEngine.Rendering/AssemblyInfo.cs:11-20` 各加 `[assembly: InternalsVisibleTo("StoneEngine.Skeletal")]`，并在 §9 的「`StoneEngine.Skeletal/`（新）」行列出（或新增「核心/渲染程序集 IVT」行）。
- **[未验证]** 未实际编译；静态判断依据是上述成员定义处的 `internal` 与现有同类模块的 IVT 依赖。

### 2.2 P0-2 `.skel` / `.skatlas` 同名冲突（§6/§9 的资源命名约定不成立）**[确认]**

事实链：

1. 编辑器给资产起的 `Name` = `Content` 相对路径**去扩展名**：`AssetCatalog.cs:151-159`（`:154` `rel[..^ext.Length]`）。
2. 文档命令 `--out Content/Characters/hero.skel --out-atlas Content/Characters/hero.skatlas`（§6.4:209-211）产出两个同名资产 `Characters/hero`；`AssetCatalog.Find(name)` 取第一条（`:116`），`assets.json` 也会写两条同名不同 `type`（`:183-197`）。
3. `ResourceManager` 以 name 为**唯一键**覆盖注册（`ResourceManager.cs:142-152`，`:147` `_nameRegistry[name] = ...`）；`Load<T>` 发现注册类型不等于 `T` 直接抛（`:188-193`）。于是 `Load<SkeletonData>("Characters/hero")` 与 `Load<SkeletonAtlas>("Characters/hero")` 至少一个抛「资产 ... 注册类型为 ...，与请求的 ... 不符」；具体哪个取决于 `_assets.Sort` 对等名的顺序（`AssetCatalog.cs:161`，`List<T>.Sort` 不稳定，此点为[推断]）。
4. 清单装载把所有异常吞掉（`ResourceManager.cs:90-105` 的 `catch { }`）：可能表现为「缓存里一个资产都没有」，更难排查。
5. 文档 §6.1 的 `"atlas": "Characters/hero"`（`:142`）与 §6.2 图集第一行页名 `Characters/hero`（`:195`）还可能与 `hero.png`（同名 `Characters/hero`）三方冲突。`SkeletonData.AtlasName` 的取值约定没有避开 `.skel` 自己。

- 建议（已同步 render-assets / module-catalog / risk-decisions）：定一个**全工程不重名**的约定并写进 §6.1/§6.2/§6.4/§9，例如：骨骼资产 `Characters/hero.skel`（Name `Characters/hero`）；图集 `Characters/hero.atlas.skatlas`（Name `Characters/hero.atlas`，`skeleton.atlas` 填这个名字）；页贴图 `Characters/hero_tex.png`（Name `Characters/hero_tex`，`.skatlas` 第一行填这个名字）。导入器、黄金夹具、冒烟夹具都按此约定。
- 若团队坚持「图集与骨骼必须同名」，则必须改 `ResourceManager` 的键模型（name+type）或改 `AssetCatalog` 的 Name 规则 —— 成本高且牵动旧资产，不建议。

## 3. P1 高优先级发现（按影响排序）

### 3.1 F-03 `AssetDependencyGraph` 裁剪闭包漏 `.skel/.skatlas`，开 `PruneUnusedAssets` 时会丢图集/贴图 **[确认+推断]**

- 裁剪调用点：`PlayBuildService.cs:181-193` 与 `PlayBuildService.Secure.cs:157-169`（`AssetDependencyGraph.Build(...)` 在 `PlayBuildService.cs:184` / `.Secure.cs:160`）。默认 `PruneUnusedAssets=false`（`src/Engine/StoneEngine.Runtime/BuildProfile.cs:43-49`），所以是**条件触发**；一旦工程设置里打开就会命中。
- 闭包逻辑：先纳入场景直接引用（`AssetDependencyGraph.cs:35-37`），之后仅对 `:56` 的 `.anim/.asm/.sepa/.setmx` 做同目录保守纳入，对 `:73` 的固定文本名单做「文本里出现已知资产名」扫描。**`.skel` 不在 `:73`，`.skatlas` 也不在 `:56`/`:73`。** 结果：场景引用的 `.skel` 被纳入，但它 `skeleton.atlas` 指向的 `.skatlas` 与 `.skatlas` 指向的页面 PNG 都被裁掉。
- 预检本身没问题：`BuildPreflight.IsAssetKind` 只排除 None/Script/TimerCallback/EventCallback（`BuildPreflight.cs:472-476`），`[SceneProperty(AssetType = ScenePropertyAssetType.Skeleton)]` 会被扫为引用（`:440-445,485-512`）——**但引用≠闭包**。
- 建议：把 `.skel`、`.skatlas` 加进 `AssetDependencyGraph.cs:73` 的文本扫描名单（`.skatlas` 里页面贴图名按 §6.2 是「Content 相对路径去扩展名」，正好能被 `TextReferencesAsset` 命中）；`.skel`/`.skatlas` 也可纳入 `:56` 的同目录保守纳入兜底。加一条 ConsoleVerify 断言（参考 `Program.cs:15225` 的 `sntplPrune` 用例写法）。

### 3.2 F-04 §9 漏列的编辑器/运行时接点（照清单做会「加得上但看不见/改不动」）**[确认]**

| 子项 | 漏什么 | 证据 | 后果 |
|---|---|---|---|
| a | `InspectorPanel` 的资产下拉 switch | `InspectorPanel.cs:2119-2136`（`:2135` `_ => _app.Catalog.Assets`）；`allowNone` `:2142`；未命中回退 `:2149-2150` | 不加 `Skeleton => _app.Catalog.Skeletons`，`SkeletonAsset` 下拉会列出**全部资产**（png/anim/…），不报错但过滤失效 |
| b | 实况改属性后的重绑 | `EditorApp.NodeOps.cs:831-835` 只 `SetValue(liveComp,...)`；现有特判在 `:842-905`（Sprite/Text）、`:871-879`（TileMap/CanvasNode）、`:906-927`（Animator.ClipName） | 编辑器里改 `SkeletonAsset` 只改字段，不重新装载/不显示；除非 setter 自绑（VideoPlayer 的做法：`VideoPlayer.cs:129-152`）或在 `ApplyPropertySilent` 加 `SkeletonRenderer` 分支。`SkinName` 同理（setter 要调用 `SetSkin`） |
| c | `ModuleGroupOrder` 定长数组 | `EditorApp.cs:109-113` `new string[13]`；`ModuleGroupNameOf` `:583-635` | 只加 `ModuleGroupNameOf` 不改数组，编译需扩容；漏加则 `ModuleGroupSortKey` 落 `int.MaxValue`（`:637-641`），分组排到最后 |
| d | Editor SelfCheck 的组件清单/分组断言 | `EditorApp.SelfCheck.cs:4986-5012`（`mustHave` 长度 18、`abstractBases`）；`:5081-5089`（`expectedGroups` 9 个） | P0 验收要跑 SelfCheck；建议在 `mustHave` 加 `("骨骼动画", "StoneEngine.Skeletal.SkeletonRenderer")`，并在分组断言里加「骨骼动画」；`RenderableComponent`1` 已在 `abstractBases`（`:5012`），不要误注册抽象基类 |
| e | `ContentPanel` 的打开路由 | `ContentPanel.cs:21-28`（一组 `_open*` 回调）、`:283-292`（双击）、`:362-421`（右键菜单）；`EditorUi.cs:1151-1153` 构造传入 | 只做 `AssetEditorRegistry.Register(Skeleton, ...)` 仍无法从内容面板双击/菜单打开；需要新增回调并接线 |
| f | 文件图标与格式徽标 | `EditorFileIconCatalog.cs:61-70`（特殊后缀表无 `.skel/.skelb/.skatlas` → 落 `EngineLogo`）；`:179-196`（徽标只给 Image/Audio/Video 与 C#/JSON/XML/FX） | §10.1「资源面板可见 .skel/.skatlas（**带格式徽标**）」不成立，须改图标目录（加特殊后缀 + 徽标分支），否则只显示引擎 Logo 且无徽标 |
| g | `HeadlessBuild.CreateRegistry` | `HeadlessBuild.cs:217-241`（Video 在 `:228`） | 不加 `typeof(SkeletonRenderer).Assembly`，无头构建预检看不到 `[SceneProperty(AssetType=Skeleton)]`，可能把 `.skel` 判为未引用/不检查缺失——§9:403 只泛泛写「对照 Video 全接点」，建议点名此文件 |
| h | 脚本 API 文档生成 | 见 §3.7 | `ScriptApiDocGen` 不会自动发现 Skeletal |

- 另外两项确认「文档所说位置正确」：`EditorApp.cs:778`（`VideoModuleBootstrap.EnsureRegistered()`）、`:843`（`Scan(typeof(VideoPlayer).Assembly)`）正是构造函数/`OnInitialize` 的插入点；各工程 Video 引用在 `Editor.csproj:56`、`Player.csproj:31`、`SelfCheck.csproj:49`。

### 3.3 F-05 模块目录基线过时、加载顺序约束与测试断言 **[确认]**

- `CatalogVersion` 工作树已是 **3**（`EngineModuleCatalog.cs:57`），HEAD 为 1（见 §1 的 git diff）。§9:392 写「`CatalogVersion` 2 → 3」是错的；加 `skeletal` 应为 **3 → 4**（`All` 由 13→14、`OptionalIds` 由 10→11 对工作树成立：`EngineModuleCatalog.cs:59-96,101-107`）。
- 断言：`tools/StoneEngine.ConsoleVerify/Program.cs:15928-15933` 的 `EM02` 是 `OptionalIds.Count == 10`，须改 11 并加 `skeletal`；`EM06`（`:15945-15949`）的 Save 闭包断言若采用「Save.Dependencies += skeletal」要加 `skeletal`，否则测试过但没覆盖新语义。
- **加载顺序硬约束**（文档未写）：`EngineModuleHost.cs:96-98` 注释明确「按 catalog 顺序加载，天然满足模块依赖先于依赖方（save 依赖的模块都在其前面）」。新 `skeletal` 条目应插在 `animation` 之后、`save` 之前，不要简单 append 到 `All` 末尾。同理它在 `All` 中位于 `save` 前也保证 `Save` 的程序集/模块可见性判断不踩 `EngineModuleHost.cs:159-167` 的隔离检查。
- `Editor.sln` 只有 Editor + SelfCheck 两个工程（`src/Editor/StoneEngine.Editor.sln:5-8`），Video 并不在 `Editor.sln`（只在 `StoneEngine.sln`）。§9:395「两套 sln 都加新工程」不是 Video 先例，也不是构建必需（Editor.csproj 已直接引用模块）。建议改为「Engine.sln 加 Skeletal；Editor.sln 可不加」。
- 建议新增 `SKEL` 模块断言时参考现成模板 `tools/StoneEngine.ConsoleVerify/VideoTests.cs:318-327`（catalog/闭包/脚本程序集）、`:360-371`（AssetKind/ManifestType/RuntimeType/ToAssetKind/ValidateConsistency）、`:373-384`（`[UniqueComponent]` + 重复添加被拒）。

### 3.4 F-06 存档接线遗漏与「只引用程序集不加目录依赖」备选方案的代价 **[确认+推断]**

- 必改清单：`SaveSystemInitializer.cs:46-52` 加 `Skeletal.Save.SkeletalSaveRegistration.CreateParticipants()`（与现六个 Registration 并列）；`Save.csproj:18-23` 加 Skeletal 的 `ProjectReference`；§9:406 已写这两项。
- **漏写**：`tools/StoneEngine.Scaffold/Program.cs:171-178` 有一份手抄的「与 SaveSystemInitializer 的登记保持一致」的参与者清单，verify-save 靠它跑模块组件往返；不加则 `verify-save` 永远测不到骨骼参与者，且两份登记漂移。
- **备选方案不是免费的**（§11:443 后半句）：若 Save 静态引用 Skeletal 但目录里不加 `skeletal` 依赖，则只启用 `save` 的工程在 staging 会被 `PlayBuildService.cs:598-623` 把 `StoneEngine.Skeletal.dll` 删掉（按 `EngineModuleCatalog` 的 AssemblyName 移除）；`SaveSystemInitializer` 里对 `SkeletalSaveRegistration.CreateParticipants()` 的静态调用在 JIT 时就会 `FileNotFoundException`，整个存档初始化失败。要这么做只能改成反射/条件登记且不能有静态引用——[推断]。此外 `EngineModuleHost.cs:159-167` 的隔离检查会拒绝「未启用但已加载」的模块。
- 结论倾向：按 §11 推荐走**闭包模式**（`Save.Dependencies` 加 `skeletal`）；同时更新 `EM06` 与文档里的模块计数/闭包描述（risk-decisions 已列为 D2 请用户拍板）。

### 3.5 F-07 `SkeletonRenderer` 生命周期与文档表述的 8 处偏差/空缺 **[确认]**

1. **没有可供覆写的 `Initialize`**：`Component` 的 `IInitializable.Initialize` 是显式接口实现（`Component.cs:192`），子类只能覆写 `protected virtual InitializeCore()`（`:209-213`）或 `protected virtual LoadContentCore()`（`:238-241`）。§7.8:339「`Initialize` 时…」应写明是 `InitializeCore`；且 `InitializeCore` 可能早于有 `OwnerScene`（节点未入场景时组件进延迟队列：`Node.cs:1176-1187`；进入时 `LoadContent → Initialize → OnEnteredSceneOwner`：`Node.cs:1194-1224`；排空 `:1230-1239`）。要拿 `MountNode.OwnerScene.Game` 做自绑，更可靠的是 `OnEnteredSceneOwner`（`Component.cs:307-309`，`Node.cs:1242-1267`）。
2. **「同 MediaPlayer 幂等自绑」不准确**：`MediaPlayer/VideoPlayer` 并不在 `InitializeCore` 里绑定。绑定来自 `SceneVideoBinder.Bind`（`SceneVideoBinder.cs:26-39`，由 `EditorScene.cs:163`、`SceneAssetScene.cs:140` 调）、`Play()` 里的懒绑定（`VideoPlayer.cs:588-597`）以及 `ClipName` setter 的即时重绑（`:129-152`）。§7.8 要明确：是「binder + Play 懒绑 + setter 重绑」还是「OnEnteredSceneOwner 自绑 + binder 兜底」，不要把两种都写了却不说谁触发。
3. **释放引用应放 `UnloadContentCore`**：`Node.RemoveComponent` 只 `Components.Remove`（`Node.cs:345-369`），移除/清空会触发 `Components_Removed`（`Node.cs:1293-1300`）→ `IUsableContent.UnloadContent()` → `Component.UnloadContentCore()`（`Component.cs:216-246`，`ComponentCollection.cs:143-175`）。`Node.Dispose` 里仅对 `component is IDisposable` 调 `Dispose`（`Node.cs:1073-1081`），而 `Component` 实现的是 internal `IEngineDisposable`（`Component.cs:32,253-261`；`IEngineDisposable.cs:16`），**不等同 `IDisposable`**；`VideoPlayer` 也专门注了「RemoveComponent/Components.Clear 不保证调用 Disposing」并自行订阅 `Components.Removed`（`VideoPlayer.cs:298-339`）。结论：换资源/移除/销毁时，必须按 `ResourceManager.Load` 的引用计数成对 `Release`（`ResourceManager.cs:188-218`；对照 `VideoPlayer.cs:1032-1041` 的 `ReleaseResourceBinding`），且清理入口放 `UnloadContentCore`（池化再加 `OnReturnedToPool`）。
4. **默认可见/图层**：`RenderableComponent` 的 `_visible` 默认 false、`_layer` 默认 null（`RenderableComponent.cs:14-17`）；子类要在构造或 `InitializeCore` 里显式设置（`Sprite.cs:328,346`：`Layer = RenderLayer.Default; Visible = true`；`ParticleSystem.cs:159-165`）。§7.8 的字段表没有写默认值；漏设会导致「添加组件后什么也看不到」。
5. **`UniqueComponentAttribute` 在 `StoneEngine.Components`**（`Component.cs:339`），照 Video `MediaPlayer`（`MediaPlayer.cs:26`）标注即可；重复添加由集合抛 `InvalidOperationException`（参考 `VideoTests.cs:378-384`）。
6. **`RenderableComponent<T>` 的失效事件只覆盖它自己的属性**（`EnabledChanged`、`Layer/Order/Depth/Visible`，`RenderableComponent.cs:23-26,102-128`）；绑定完成/换资产/`SkeletonAsset` 变更不会自动触发重收集，需要自己调 `(RenderManager as IMarkableInvalidate)?.Invalidate()`。
7. **`[SceneProperty]` 列表里的 `UpdateOrder` 不是基类属性**：`Component` 没有 `UpdateOrder`；要自行实现 `IUpdatableSettings.UpdateOrder`（`UpdateContracts.cs:50-57`）+ `[SceneProperty]`（参考 `Animator.cs:158-167`、`VideoPlayer.cs:206,221` 的 `UpdateOrderChanged` 事件），并实现 internal 的 `IUpdatableDriver.Update`（`:126-131`）。
8. **`ApplyPose()/Update(dt)`（手动步进）与 `IUpdatableDriver.Update` 的关系未定义**：若两者都推进，编辑态/预览会双倍速；建议明确 `ManualTick` 时 `IUpdatableDriver.Update` 不推进，`Update(dt)` 只做一次手动 tick；并在 §7.8 的成员表里补 `ManualTick`（现在只出现在描述里）。
9. **§7.8:341 的 `RenderConfiguration` 在 `RenderableComponent` 上不存在**：通读 `RenderableComponent.cs:1-129`，公开面只有 `Layer/Order/Depth/Visible` 与 4 个事件（`:83-92`）、`GetMatchRendererType`（`:96-99`）；没有 `RenderConfiguration` 属性（带 `SpriteRenderConfiguration` 的是 `Sprite` 专有）。`SkeletonRenderer` 若需要 Filter/混合/Shader 等渲染配置，需要自定义配置类型与分段逻辑；文档不应写「沿用 `RenderableComponent` 既有事件」一句带过。

### 3.6 F-08 存档参与者：时序、`Seek` API、混合态与未绑定 `OnLoad` **[确认+推断]**

- **SaveOrder 未定义**。现有顺序：Transform=0、renderable=100、Physics=150、Animator=160（`AnimatorSaveParticipant.cs:32`）、TrackPlayer=161（`TrackPlayerSaveParticipant.cs:29`）、AnimationStateMachine=162（`AnimationStateMachineSaveParticipant.cs:32`）、Tween=163（`TweenComponentSaveParticipant.cs:31`）、Trigger=170/171、Particles=180。§11:442 没有给骨骼参与者顺序。若骨架由 `.asm` 状态机桥接驱动（P3），`AnimationStateMachineSaveParticipant` 在 `OnLoad` 里 `SetState → ApplyState → host.Play`（`:114-120`）：骨骼参与者若排在 162 之后会覆盖状态机恢复的剪辑，排在之前又会被状态机覆盖。建议显式定 `SkeletonRendererSaveParticipant.SaveOrder`（例如 164，放在 Tween 之后）并写规则：**由状态机驱动时，状态机为准，骨骼参与者不恢复轨道播放状态（或检测到同节点 `AnimationStateMachineComponent` 即跳过）**。
- **`Seek` 不在公共 API**：§11:442 要求「读档后按名重新装载并 `Seek` 到保存时间」，但 §7.7:321 的 `SkeletalAnimationState` API 只有 `SetAnimation/AddAnimation/AddEmptyAnimation/ClearTrack/ClearTracks/TimeScale/Update/Apply`，§7.8:337 的运行时成员也没有 `Seek`/`TrackTime`。现有可行先例是 `Animator` 的 `Play(name, time)` + `Player.Time` 读写（`AnimatorSaveParticipant.cs:47-50,82`）。请补 `Seek(trackIndex, time)` / `TrackTime` 或 `Play(name, loop, startTime)` 并列入稳定 API。
- **「混合状态」不建议存**：`AnimatorSaveParticipant.cs:15-19` 明确「不持久化 CrossFade 的过渡中间态……读档直接落到目标剪辑」；§11 的「各轨道（…混合状态）」与先例冲突，且会把 `mixingFrom` 链/权重/阈值等瞬态塞进存档、恢复顺序极难可靠。建议存：每轨 `animationName / trackTime / loop / timeScale / alpha(可选)；纯展示字段（Tint/Opacity/Flip/Filter 等）如类 Renderable 保存；附件覆盖、插槽色覆写按名字存。**不要**存 `SkeletonData`/Atlas/纹理。
- **`SkeletonAsset` 资源名不必「读档后按名重新装载」**：骨架绑定在场景初始化已由 `SceneSkeletonBinder` 完成（`EditorScene.cs:155-173`；`SceneAssetScene.cs:140`）。若存档里的 `SkeletonAsset` 与当前绑定不同，应像 `Animator` 找不到剪辑一样**告警并跳过轨道恢复**（`AnimatorSaveParticipant.cs:74-80`），而不是在 `OnLoad` 里重复 `Load`（会与 binder 的引用计数/幂等逻辑打架）。
- **未绑定态的 `OnLoad`**（[推断]但路径已确认）：`SnapshotDeserializer` 在骨架节点/组件缺失时用 `Activator.CreateInstance(SkeletonRenderer)` 新建并 `node.Components.Add`（`SnapshotDeserializer.cs:244-260,281-310`），随后在**同一调用栈内**立刻按 SaveOrder 调 `OnLoad`（`:105-117`），而节点挂树在更后面（`:227-241`）。这意味着「组件属于存档新建、节点尚未进场景」时 `OnLoad` 可能发生在 `InitializeCore`/绑定之前（延迟初始化队列见 `Node.cs:1176-1187,1230-1239`）。参与者必须能把「恢复目标」暂存起来，绑定完成后再应用；或者依赖 `Play()` 的懒绑定并在 `OnLoad` 里直接 `Play/Seek`（若 `Play` 能处理无场景）。文档没写，P3 前要定。
- **建议复用 `RenderableSaveParticipantBase<SkeletonRenderer>`**：public，在 `StoneEngine.Rendering.Save`（`RenderableSaveParticipantBase.cs:31-68`），自动存 `Layer`(按名)/`Order`/`Depth`/`Visible`；注意自定义图层名会回退 `RenderLayer.Default`（`:78-88`）。目标类型须 `class, IRenderableState`，`SkeletonRenderer` 满足。或者不继承、自己写这四个字段，二选一并写明。
- `ISaveTargetProvider.TargetType` 用于 `SaveRegistry` 的参与者索引与反序列化组件匹配（`SaveRegistry.cs:72-73,91-106`）→ `TargetType => typeof(SkeletonRenderer)`。

### 3.7 F-09 预览面板：`AssetEditorRegistry` 语义冲突 + 渲染宿主未定 **[确认+推断]**

- 能力表合同写得很清楚：「哪些资源种类**在编辑器内可编辑并保存**」（`AssetEditorRegistry.cs:8-22`），现有表项全是编辑面板（`:40-61`）。`ShouldShowEditButton = IsEditable ∧ IsRegistered`（`:74-84`），检查器资源下拉据此显示「编辑」按钮（`InspectorPanel.cs:2153-2154,2173-2186`）。而 §10.3 明说 P4「**只做只读预览与拖动（不保存关键帧）**」。若照 §9:401 给 `AssetKind.Skeleton` 加 `Capabilities`，会出现「编辑」按钮+失实 tooltip（「在骨骼预览面板中编辑…」）。
- 建议：**不要**把只读预览塞进 `Capabilities`。两个选项：① 加一个独立的「只读查看」路由（例如新增 `ViewerCapabilities`/`TryOpenViewer`，或在 `ContentPanel` 双击/右键菜单直接开）；② P4 真正可编辑时再加 `Capabilities`。这是团队可决定项（risk-decisions / module-catalog 同意）。
- **预览渲染宿主未定**：「离屏预览或复用视口」（§10.3:419）二选一没拍板。可行先例是 `TrackEditorPanel`：自建 `RenderTarget2D` + `ImGui.RegisterTexture` + 在面板内收集可渲染对象并直接 `renderer.BatchRender(..., new RenderInfo(gd, null, _previewTarget, camera))`（`TrackEditorPanel.cs:412-487,613`）。若要「看任意 `.skel` 资产」（它不一定在场景里），需要给 `SkeletonRenderer` 一个脱离场景的预览入口（临时节点/临时 `RenderLayer` + `ManualTick` + 手动 `Bind`），这些 API 文档都没有定义；若「复用视口」，则只能预览场景里已有的骨架，无法覆盖「资源面板点开任意 .skel」。建议 P4 明确采用**离屏 RT 模式**并把它加入 §7.8 的公开面/§13 P4 交付，写明 RT 尺寸、销毁、资源释放归属。

### 3.8 F-10 脚本 API：可见性自动，但 API 文档生成不是自动；签名前后不一致 **[确认]**

- 「模块启用后脚本自动获得引用与 Roslyn 可见性」**成立**：`EngineModuleCatalog.GetScriptAssemblies`（`EngineModuleCatalog.cs:207-218`）由 `ScriptReferenceScope.FromEnabledModules`（`ScriptReferenceScope.cs:73-78`）与 `ScriptProjectTemplateBuilder`（`:41`）共用；只要 `skeletal` 进了 `All` 且有 AssemblyName 即可。
- **`ScriptApiDocGen` 不会自动纳入 Skeletal**：它的 csproj 只引用 Script + Core（`tools/ScriptApiDocGen/ScriptApiDocGen.csproj:21-22`）；`Program.cs:42-49` 只反射这两程序集，章节是**显式类型清单**（`Program.cs:92-100` 等），`FindXmlDocs` 只找 `StoneEngine.Script.xml`/`StoneEngine.Core.xml`（`:325-340`），注释还写了「手列类型清单天然会漏」（`:101-103`）。§11:444「`ScriptApiDocGen` 按 XML 文档生成」要加任务项：加 Skeletal ProjectReference、加章节/类型清单、把 `StoneEngine.Skeletal.xml` 纳入 `FindXmlDocs`。
- **签名不一致**：§7.7:321 的 `SkeletalAnimationState` 用 `SetAnimation(name, loop)`/`AddAnimation(name, delay, loop)` 且没有 `Play`/`CrossFade`/`Seek`；§7.8:337 的组件成员列了 `Play(name, loop)`、`CrossFade(name, duration)`、`SetAnimation`、`AddAnimation`、`ApplyPose()/Update(dt)`；§10:426-431 样例用 `sk.Play("run", loop: true)`、`sk.CrossFade("attack", 0.12f)`、`sk.AddAnimation("idle", 0f, loop: true)`。同一套名字同时挂在 state 与组件上、参数表也未写全。请把「稳定入口」的**准确签名**（含默认参数、返回类型、track 索引、重名/空动画行为）落进 §7.7/§7.8 再写代码；否则脚本 API 一发布就要破兼容。
- 事件复用可行：`[EventCallback]` 白名单 `int/float/string/Node/AnimationEvent`（`ScriptEventMethodReflection.cs:73-87`；`EventCallbackAttribute.cs:15`）；`AnimationEvent` 在 Core 并实现 `IScriptEventPayload`（`ScriptEventArgumentKind.cs:16-17,85,109`）。`AnimationEventDispatcher` 是 `Animator` 专用（`ConditionalWeakTable<Animator,...>`，`AnimationEventDispatcher.cs:25,30-39`），所以确实需要新的 `SkeletonEventDispatcher`；并且**要在绑定器里 Attach**（对照 `SceneAnimationBinder.cs:55` 的 `AnimationEventDispatcher.Attach(animator)`）——§9 没写这一步，请加进 `SceneSkeletonBinder` 职责。

### 3.9 F-11 `--probe` 没有骨骼统计；Profiler / DebugDraw 落差 **[确认]**

- `SceneProjectGame.DumpRenderProbe` 只遍历 `Sprite` 并打印渲染器类名（`SceneProjectGame.cs:278-313`）；`--probe` 第 10 帧打印后即退出（`:145-160`），`--shot=<png>` 也可用（`:120-143`）。§12:459/§9 的「`SkeletalMeshRenderer` 统计 + Player `--probe`」需要**改 Player 代码**（扫描 `SkeletonRenderer` 或让 `IRenderer` 提供统计接口），§9 只写了 Player.csproj 引用。
- `ProfilerPanel` 只展示 `FrameProfiler` 的 FPS/耗时/分配/内存等（`ProfilerPanel.cs:8-14,31-60`），没有按渲染器的分段统计 → 「Profiler 显示 SkeletalMeshRenderer 统计」是新 UI 工作，不是现成能力。
- `DebugDraw` 确实存在（`StoneEngine.Rendering/DebugDraw.cs:20,40`），编辑器的叠加层走 `renderManager.Rendered` 事件（`EditorApp.cs:883`）。但 Player 没有等价的「全部可渲染对象调试叠加」入口（只有 `GeometryDebugFrames` 几何调试）；§10.4「运行时调试：世界空间 DebugDraw 叠层显示所有 SkeletonRenderer」需说明是 **编辑器视口专用** 还是 Player 也要（若要 Player，需要新钩子/开关）。

### 3.10 F-12 资产徽标 / `.skelb` 阶段自洽 / 文档样例小错 **[确认]**

- 徽标：见 F-04(f)。**§10.1「带格式徽标」是当前代码不支持的新需求**。
- 阶段自洽：P0 就要登记 `.skel/.skelb/.skatlas` 扩展名（§13:472、§9:400），但 `.skelb` 读写是 P4（§13:492；§6.3:199-202），导入菜单是 P3（§13:487）。若 P0 就把 `.skelb` 映射为 Skeleton 并注册 `SkeletonData` 加载器，而加载器只认 JSON，那么早放一个 `.skelb` 会在装载时报格式错。建议 P0 仅登记扩展名与分类、明确 `.skelb` 加载器到 P4 才可读（或 P0 干脆不映射 `.skelb`，按 `Other` 处理）。图上也不要让 v1 资产看起来包含 `.skelb`（diagram 已在跟进）。
- §6.1:143-161 的示例 JSON 内部不一致：`constraints[0].target = "hand_target"`，但 `bones` 里只有 `root/torso/arm_upper/arm_lower`，没有 `hand_target`。按此样例做夹具若实现校验 target 存在会加载失败。请修样例或注明 target 可以是外部/后续添加。
- `ScenePropertyAssetType` 末尾追加 `Skeleton`（`ScenePropertyInfo.cs:15-72`）没有问题；`BuildPreflight.IsAssetKind` 会自动纳入（见 F-03）；`AssetKindRegistry.ValidateConsistency` 确被 ConsoleVerify/SelfCheck 调用（`Program.cs:15506`、`VideoTests.cs:369`、`EditorApp.AISelfCheck.cs:134`），所以新扩展名要同步 `_extensionOrder`（`AssetKindRegistry.cs:103-115`）。

## 4. 逐条核对表

### 4.1 §7.8 `SkeletonRenderer`（330–342）

| 文档断言 | 核对结果 | 证据/修正 |
|---|---|---|
| `SkeletonRenderer : RenderableComponent<SkeletalMeshRenderer>` + `[UniqueComponent]` | 可行[确认] | `RenderableComponent.cs:12`；`UniqueComponentAttribute` 在 `StoneEngine.Components`（`Component.cs:339`）；`GetMatchRendererType` 默认 `typeof(T)`（`RenderableComponent.cs:96-99`） |
| 检查器字段（SkeletonAsset/SkinName/InitialAnimation/Loop/AutoPlay/TimeScale/Tint/Opacity/FlipX/FlipY/Filter/MaterialShader/UpdateOrder）+ 继承 Layer/Order/Depth/Visible | 字段可行；有 4 个坑[确认] | 资产下拉 switch 要加（F-04a）；`Visible`/`Layer` 默认值要设（F-07.4）；`UpdateOrder` 要自己实现 `IUpdatableSettings`（F-07.7）；`SkinName`/`SkeletonAsset` 的 setter 必须在实况下生效（F-04b）；`MaterialShader` 是 P3，可先不加 |
| 运行时成员 `Data/Skeleton/AnimationState/Atlas/Play/CrossFade/SetAnimation/AddAnimation/SetSkin/SetAttachment/SetSlotColor/FindBone/BoneToWorld/EventTriggered/ApplyPose/Update(dt)` | 方向对，但缺 `ManualTick`、`Seek`，签名不全[确认] | ⚠ 属性名 `Skeleton`/`SkeletonAtlas` 与类型名同名：C# 允许但类内引用类型时需全限定；建议公开面用 `Data`/`RuntimeSkeleton` 之类避免脚本里 `Skeleton` 与类型混淆（推断风险） |
| 生命周期：Initialize 自绑 + binder 兜底 + 释放 + Installer | **多处与现有组件模型不符/缺失** | 见 F-07 的 1–3、6；把 `Initialize` 改成 `InitializeCore`/`OnEnteredSceneOwner`，并选定一条绑定触发路径 |
| 编辑态与运行期一致 | 可行[确认] | `EditorScene` 是 `Scenes.Current` 且 `SceneManager.Update` 会 `_current.Update`（`SceneManager.cs:214-221`）；AI 等自动模拟通过 `IsEditorScene` 自行跳过（如 `AIStateMachineComponent.cs:120`）。SkeletonRenderer 若不写 `IsEditorScene` 判断，就会在编辑态自动播放（这正是 §10.2 要的）；F6 期间编辑栈 `Enabled=false` 冻结（`PlayOps.cs:390-394`） |
| 首次初始化 `SkeletalRendererInstaller.EnsureInstalled(game)` | 可行，但需加 Rendering IVT[确认] | `ParticleRendererInstaller.EnsureInstalled`（`ParticleRegistration.cs:21-57`）在 `ParticleSystem.InitializeCore/OnEnteredSceneOwner` 里调（`ParticleSystem.cs:159-173`）。注意无 RenderManager 时会抛（`ParticleRegistration.cs:29-33`）——无头/自检场景要 try/catch 或像 `GridRendererInstaller.cs:22-25` 那样 nullable 返回 |

### 4.2 §9 集成点清单（388–409）

| §9 行 | 文档要求 | 核对 |
|---|---|---|
| 392 | Core/EngineModuleCatalog：`Skeletal`、`Dependencies=[animation]`、CatalogVersion 2→3、13→14、10→11 | 计数对（工作树 13/10），**版本基线错，应 3→4**；条目插在 animation 后 save 前（F-05） |
| 393 | `ScenePropertyAssetType.Skeleton` 末尾追加 | 正确[确认]（`ScenePropertyInfo.cs:15-72`；追加到 `AIStateMachine` 之后即可） |
| 394 | 新工程/模块自注册/两个 alias + 两个 loader + binder hook | 方向可行[确认]；**漏 3 处 IVT（P0-1）**；`ResourceManager` 钩子顺序确实在默认清单前（`ResourceManager.cs:65-71`）；`ManifestParser.RegisterAlias` 是 public（`AssetManifest.cs:65`）。另：`SceneSkeletonBinder` 要挂 `SkeletonEventDispatcher.Attach`（§3.8） |
| 395 | Engine.sln / Editor.sln 加新工程 | Engine.sln 要加；**Editor.sln 不含 Video，不是先例**（F-05） |
| 396 | Player/Editor/SelfCheck csproj 按 Video 位置加引用 | 位置对：`Editor.csproj:56`、`Player.csproj:31`、`SelfCheck.csproj:49`[确认] |
| 397 | EditorApp：ModuleGroupNameOf 加「骨骼动画」；构造 EnsureRegistered；OnInitialize Scan | 三处位置对[确认]；**漏 `ModuleGroupOrder` 定长数组**（F-04c）；SelfCheck 的 `mustHave` 建议补（F-04d） |
| 398 | EditorScene 加 `SceneSkeletonBinder.Bind(...)` | 位置对（`EditorScene.cs:155-173`，Video 在 `:163`）；binder 的 `Bind` 签名要接 `Game, this, bindWarnings`[确认] |
| 399 | AssetCatalog：AssetKind 末尾追加 Skeleton、SkeletonAtlas；集合 Skeletons、SkeletonAtlases；分类 switch | 可行；**注意枚举当前以 `Other` 结尾**（`AssetCatalog.cs:23`），追加在 `Other` 之后；`AssetsOf` 漏了会回落 `_assets`（`:119-141`）；`ClassifyExtension` 走 `AssetKindRegistry`（`:144`），`AssetImporter` 自动继承 `SupportedExtensions`（`AssetImporter.cs:15`） |
| 400 | AssetKindRegistry：RuntimeType/ManifestType、扩展名、`_extensionOrder` | 可行[确认]：`AssetKindRegistry.cs:19-42,57-100,103-126`；新增 3 个扩展名后 `ValidateConsistency` 会被 `Program.cs:15506`/`VideoTests.cs:369` 检查 |
| 401 | AssetEditorRegistry：能力表加 Skeleton；ToAssetKind 映射 | ToAssetKind 可行（`:123-140`）；**能力表语义冲突**（F-09）；**漏 InspectorPanel 下拉 switch**（F-04a）；**漏 ContentPanel 打开路由**（F-04e） |
| 402 | EditorUi 注册 SkeletonViewerPanel 打开动作；新增面板；「导入 Spine JSON」菜单 | 打开动作注册位置有先例（`EditorUi.cs:1158-1174`）；**面板本体、图标、菜单、ContentPanel 接线都未在 §9 列出**；导入菜单不是现有菜单的简单一行（需文件对话框+CLI 调用+刷新目录） |
| 403 | HeadlessBuild 等「对照 Video 全接点」 | 泛泛；**要点名** `HeadlessBuild.CreateRegistry`（`:217-241`）；`BuildPreflight.IsAssetKind` 自动生效是好消息（F-03）；`PlayBuildService` 无硬编码模块表（只有 `:574-583` 的第三方/原生映射，Skeletal 不涉及） |
| 404 | ConsoleVerify SKEL 段；修 EM02；MBV 回归 | EM02 对（`:15928-15933`）；**EM06 也要改**（F-05）；MBV 模板在 `Program.cs:16429-16460` |
| 406 | Save：SaveSystemInitializer 汇总；Save.csproj 引用；Save.Dependencies 待定 | 对；**漏 Scaffold 手抄清单**（F-06） |
| 407 | 文档索引/README/CHANGELOG | 未核对；按既有惯例执行 |

**§9 完全漏列（本报告新增）**：① 三个 `InternalsVisibleTo`（P0-1）；② `InspectorPanel.cs:2119-2136`；③ `EditorApp.cs:109-113` `ModuleGroupOrder`；④ `EditorApp.NodeOps.cs:785-835` 的实况重绑（或组件 setter 自绑）；⑤ `ContentPanel.cs:21-28,283-292,362-421` 打开路由；⑥ `EditorFileIconCatalog.cs:61-70,179-196` 徽标；⑦ `AssetDependencyGraph.cs:56,73` 裁剪闭包；⑧ `Scaffold/Program.cs:171-178`；⑨ `Player/SceneProjectGame.cs:278-313` `--probe`；⑩ `EditorApp.SelfCheck.cs:4986-5012` 清单；⑪ `ScriptApiDocGen` 三处；⑫ 绑定器里的 `AnimationEventDispatcher` 对应 `Attach`。

### 4.3 §10 编辑器与调试工作流（413–436）

| 条目 | 可行性 / 缺口 |
|---|---|
| 10.1 制作管线（导入 → `.skel/.skatlas` → 面板可见、带格式徽标） | 导入菜单/转换器是 P2/P3 新工作；**徽标当前不支持**（F-04f）；「导入菜单」无现成菜单项，需在菜单注册处新增 + 选择文件 + 调 `tools/StoneEngine.SpineImport`（并处理 CLI 路径/退出码/日志）[未验证：未看菜单代码] |
| 10.2 场景使用（添加组件→选资产→视口即时播放） | 编辑态 tick 可行（F-07 表）；**卡点**：Inspector 过滤、`SkeletonAsset` live 重绑、`Visible=true` 默认、binder 自绑时机 |
| 10.3 骨骼预览面板（左动画/皮肤/插槽/事件、中播放/拖动、右骨骼树/调试开关；P4 只读） | 面板为全新开发；离屏 RT 有先例（`TrackEditorPanel.cs:412-487,613`）；**宿主/数据源/API 未定**（F-09）；`AssetEditorRegistry` 语义冲突（F-09）；自检需新面板 smoke（可仿 `EditorUi.cs:1767-1787` 的 TrackEditor 自检） |
| 10.4 运行时调试（DebugDraw 全骨架、选中层级/IK/path、Profiler 统计） | `DebugDraw` 有（`DebugDraw.cs:20,40`）；编辑器 `Rendered` 叠层钩子在（`EditorApp.cs:883`）；**Player 无对应叠层入口**、**Profiler 无渲染器统计**（F-11）；选中节点层级/IK 目标需要从 `SkeletonRenderer` 暴露只读骨骼世界变换（API 未定义） |
| 10.5 脚本用法 | 依赖 F-10 的 API 签名收口；事件复用可行，`SkeletonEventDispatcher` 挂接点别漏 |

### 4.4 §11 存档与脚本 API（440–444）

- 存档载荷（`SkeletonAsset` 名、`SkinName`、各轨道、附件/插槽色）方向正确；**实施细节缺 6 项**见 F-08（SaveOrder、Seek、混合态、绑定前 OnLoad、资源名处理、Renderable 基类字段）。
- 依赖闭包：推荐闭包模式，但需同步 EM06、文档计数、裁包语义；「仅引用程序集」有运行期缺 DLL 风险（F-06）。
- 脚本 API：可见性自动；API 签名、`ScriptApiDocGen`、`SkeletonEventDispatcher` 挂接要补（F-10、F-12）。

## 5. 已确认「可复用/无需改」的正向结论

- `SceneVideoBinder` 的「放 `StoneEngine.Video` 程序集、用 `StoneEngine.SceneAssets` 命名空间、由模块 `OnSceneInitialized`/编辑器显式调用」模式可照搬（`SceneVideoBinder.cs:7-19`；`VideoEngineModule.cs:35-38,42-50`）。
- 运行时/F6 路径：`SceneAssetScene` 在装配时调 `EngineModuleRegistry.OnSceneInitialized`（`SceneAssetScene.cs:135-140`）；F6 的 `SceneGraphAssembler(Registry).Build(...)` 默认工厂就是 `SceneAssetScene`（`SceneGraphAssembler.cs:57-59,73-77`；`PlayOps.cs:382`）→ 模块 hook 能覆盖 F6/F5。编辑态 `EditorScene.InitializeCore` 里显式 binder（`EditorScene.cs:155-173`）。
- `[SceneProperty(AssetType=…)]` 的预检（`BuildPreflight.cs:472-476`）与场景序列化会自动识别新枚举值；`AssetKindRegistry` 的单一注册表+`ValidateConsistency` 机制可用。
- 编辑态组件会被 tick（`SceneManager.cs:214-221`），`SkeletonRenderer` 不需要写 `IsEditorScene` 跳过；F6 时编辑栈冻结，不会双跑（`PlayOps.cs:390-394`）。
- 事件反射白名单已支持 `AnimationEvent`（见 F-10）；`RenderManager.Renderers` 幂等安装模式见 `ParticleRegistration.cs:21-57` / `GridRendererInstaller.cs:22-58`（需 IVT）。
- `--shot`/`--probe`/`--smoke`/`--build`/`--selfcheck` 这些验收手段确实存在（`SceneProjectGame.cs:120-160`；`Editor/Program.cs:213-248`；`verify-all.ps1:280-297`）。

## 6. 待人工决策清单（转 lead / risk-decisions）

1. **D-A 资产命名**：`.skel` 与 `.skatlas` 是否必须不同名？（推荐：必须；图集名独立，如 `hero.atlas.skatlas`；页面贴图名也避开骨骼名）——阻塞 P0 的 AssetKind/文件名约定与 P1 夹具。
2. **D-B Save 闭包**：`Save.Dependencies` 是否加 `skeletal`（推荐：加，同步 EM06/文档/README 计数）；若不加，是否接受「Save 静态引用 Skeletal 但仅 Save 启用时运行期缺 DLL」的风险并改用反射（不推荐）。
3. **D-C 只读预览路由**：`AssetEditorRegistry` 保持「可编辑并保存」语义、另加只读查看/从 ContentPanel 双击打开（推荐）；还是 P4 先把预览称「编辑」？——影响 P0 是否要动 `AssetEditorRegistry`。
4. **D-D 预览渲染宿主**：P4 采用离屏 RT（照 TrackEditorPanel）+ 给 SkeletonRenderer 增加脱离场景的绑定/ManualTick 公开入口（推荐、可在 P1 预留 API）；还是仅复用视口（无法预览未入场景资产）？
5. **D-E `.asm` 与 SkeletonRenderer 的存档优先级**：由状态机驱动时以谁为准？SkeletonRenderer 参与者的 SaveOrder 定多少？（见 F-08；runtime-core 也同意此风险）
6. **D-F `RenderConfiguration` 的公开面**：`RenderableComponent` 无此属性（见 F-07.9）；`SkeletonRenderer` 的 Filter/采样/混合/自定义 Shader 用何种配置类型、是否进检查器，文档未定义。

## 7. 未验证 / 明确没做的事

- 未编译、未跑任何测试/自检/Player；所有「会编译失败 / 会抛异常」是基于 `internal` 修饰符、注册实现与调用点的静态推断，除引用处明确标 [确认] 的源码事实外，实际行为以实现后为准。
- 未核对 `SkeletalMeshRenderer` 的 `IRenderer` 契约、`Shader` 编译嵌入、模板裁剪等（属 render-assets 范围）。
- 未逐条核对 Spine 导入器/格式解析的字段（属 module-catalog / runtime-core 范围）；§6.1 样例的 `hand_target` 只做了静态阅读。
- 未核对 README/CHANGELOG/模块计数文档、`ScriptApiDocGen` 输出文档具体行号、Editor 菜单注册处代码；这些列为后续工作。
- 未验证 `ApplyPropertySilent` 中 `SkeletonRenderer` 的 setter 是否能在不新增分支的情况下自绑（需实现时确认；`VideoPlayer.ClipName` 已证明「setter 里用 `MountNode.OwnerScene` 自绑」可行：`VideoPlayer.cs:145-151`）。

## 8. 最小可执行人工冒烟测试流程（实现落地后）

> 前置：本流程假定 `StoneEngine.Skeletal` 已按本报告修完 P0/P1 并能编译。当前仓库**不能执行**（无实现、无夹具，命令仅作实现后清单）。所有命令在仓库根（含 `Directory.Build.props` 自动推 `STONE_ENGINE_ROOT`）执行；`dotnet --version` 已确认 8.0.422。

### 8.0 测试夹具（手写最小资产，避免依赖 Spine 导出）

放到测试工程 `Content/Characters/`（**采用 P0-2 推荐的不重名约定**；若最终命名决策不同，同步改文件名与 `atlas` 字段）：

- `skel_smoke_hero.png`：32×32 的 PNG（上半 32×16 红色，左下 16×16 绿色；任意画图工具）。资源名 = `Characters/skel_smoke_hero`。
- `skel_smoke_hero.atlas.skatlas`（资源名 `Characters/skel_smoke_hero.atlas`）：

```text
Characters/skel_smoke_hero
size: 32,32
filter: Linear,Linear
repeat: none
body
  rotate: false
  xy: 0, 0
  size: 32, 16
  orig: 32, 16
  offset: 0, 0
  index: -1
tip
  rotate: false
  xy: 0, 16
  size: 16, 16
  orig: 16, 16
  offset: 0, 0
  index: -1
```

- `skel_smoke_hero.skel`（资源名 `Characters/skel_smoke_hero`）：

```json
{
  "format": "stone-skeleton", "version": 1,
  "skeleton": { "atlas": "Characters/skel_smoke_hero.atlas", "width": 32, "height": 32, "fps": 30 },
  "bones": [ { "name": "root" }, { "name": "arm", "parent": "root", "x": 16, "y": 16, "length": 24 } ],
  "slots": [
    { "name": "body", "bone": "root", "attachment": "body" },
    { "name": "tip", "bone": "arm", "attachment": "tip" }
  ],
  "skins": [ { "name": "default", "attachments": {
      "body": { "body": { "type": "region", "path": "body", "width": 32, "height": 16 } },
      "tip": { "tip": { "type": "region", "path": "tip", "width": 16, "height": 16 } }
  } } ],
  "events": { "footstep": { "int": 0, "float": 0, "string": "" } },
  "animations": {
    "run": {
      "bones": { "arm": { "rotate": [
        { "time": 0, "value": -30 }, { "time": 0.2, "value": 30 }, { "time": 0.4, "value": -30 } ] } },
      "events": [ { "time": 0.1, "name": "footstep" } ]
    },
    "idle": { "bones": { "root": { "rotate": [
      { "time": 0, "value": 0 }, { "time": 0.5, "value": 4 }, { "time": 1.0, "value": 0 } ] } } }
  }
}
```

> 说明：刻意不含 IK/网格/约束（P2 范围）；只覆盖「2 骨 + 2 Region + 1 事件 + 2 动画」的最小 P1 闭环。若实现改变 schema（§6.1 说完整 schema 待落到 `SkeletonJsonReader`），按实现注释调整。

### 8.1 构建与无头回归

| 步 | 命令 | 期望 | 失败定位 |
|---|---|---|---|
| 1 | `dotnet build src/Engine/StoneEngine.sln -c Debug -v q --nologo` | 0 error；`src/Engine/StoneEngine.Skeletal/bin/Debug/net8.0-windows/StoneEngine.Skeletal.dll`、`.xml` 存在 | 若 CS0122（`IUpdatableDriver`/`Node.Components`/`Renderers`）→ P0-1 未修 |
| 2 | `dotnet build src/Editor/StoneEngine.Editor/StoneEngine.Editor.csproj -c Debug`；`dotnet build src/Editor/StoneEngine.Editor.SelfCheck/StoneEngine.Editor.SelfCheck.csproj -c Debug` | 0 error | 编辑器中 `Skeleton`/`SkeletonAtlas` 枚举/映射/扫描漏改 |
| 3 | `dotnet run --project tools/StoneEngine.ConsoleVerify/StoneEngine.ConsoleVerify.csproj -c Debug` | 输出含 `SKEL_ALL_PASS`；`PASS EM02` 可选模块 11 且含 skeletal；若 Save 闭包方案则 EM06 含 skeletal；既有段无新增 FAIL | 对照 §3.3；新增 SKEL 断言见 §3.3 模板 |
| 4 | `dotnet run --project tools/StoneEngine.Scaffold/StoneEngine.Scaffold.csproj -- verify-save` | `存档往返自检：PASS`；`已注册参与者：N 个`（P3 后应比原来 +1）；无 `[Save]` 意外告警 | 若参与者数没变 → `Scaffold/Program.cs:171-178` 没登记（F-06）；若 Load/Release 异常 → F-08 |
| 5 | 编辑器自检：`powershell -NoProfile -ExecutionPolicy Bypass -File tools/verify-all.ps1`（不带 -Project，含 build/ConsoleVerify/Editor --selfcheck） | 全部 PASS、退出码 0 | 或直接跑 `StoneEngine.Editor.exe --selfcheck --smoke=90`（见 `docs/CodeWiki/15-editor.md:1352`） |
| 6 | （可选，重）`dotnet run --project tools/StoneEngine.SelfCheck/StoneEngine.SelfCheck.csproj -- --engine --editor` | 退出码 0（日志在 `%TEMP%/StoneEngineSelfCheck/<时间戳>/`） | `docs/CodeWiki/12-tools.md:23-39` |

### 8.2 编辑器静态接线（P0 验收）

1. 启动编辑器打开测试工程：`StoneEngine.Editor.exe --project=<测试工程>.smgproj`。
2. 「工程 → 模块配置」：可选模块计数应显示 **11**、可选列表有「骨骼动画」；勾选后「动画」自动勾上；保存工程后 `.smgproj` 的 `EnabledModules` 含 `skeletal` 与 `animation`。期望来源：`ProjectModulesDialog.cs:63-67,129`（目录驱动）。
3. 把 §8.0 三个文件放入 `Content/Characters/`，刷新内容面板：应出现 `skel_smoke_hero.skel` 与 `skel_smoke_hero.atlas.skatlas`（DisplayName 带扩展名，`AssetCatalog.cs:31-42`）；`Content/assets.json` 里两条 `name` 不同、`type` 分别为 `SkeletonData` / `SkeletonAtlas`。**若出现同名/加载报类型不符 → P0-2 未解决**。
4. 在层级面板新建或选中节点 → 添加组件：应在「骨骼动画」分组下看到 `SkeletonRenderer`；再点一次添加应被 `[UniqueComponent]` 拒绝（对照 `VideoTests.cs:378-384`）。若菜单里没有 → `EditorApp.cs:843` 的 Scan 或 `ModuleGroupNameOf`/`ModuleGroupOrder` 漏了。
5. 选中节点，看检查器：应有「Skeleton」分组；`SkeletonAsset` 是下拉框，**选项只含 `.skel` 资产**（不含 png/anim/audio）。若出现全量资产 → F-04a 未改。
6. 选 `Characters/skel_smoke_hero`：视口应立刻出现 32×32 的图形（红/绿块）。若不显示但无报错：依次查 ① 组件 `Enabled`/`Visible` 是否为 true（F-07.4）；② 渲染器是否安装（Particle 式 installer，F-07.表）；③ binder 告警（DebugLog/Console）；④ `SkeletonAsset` setter 是否触发 live 重绑（F-04b）。
7. 设置 `InitialAnimation=run`、`Loop=true`、`AutoPlay=true`、`TimeScale=1` → 视口动画循环：tip 绕 arm 每 ≈0.4s 摆动（-30°↔+30°，`run` 的 keyframe）。改 `TimeScale=0` → 停；改 `AutoPlay=false` 重新启用组件/重选资产 → 不自动播（按文档契约）。
8. 改 `Enabled=false` 或 `Visible=false` → 图形消失、重新启用来回切换不产生重复渲染/重复安装；改 `Order` 与一个 Sprite 对照遮挡先后；改 `Layer` 到不同图层；改节点 Transform 位置/旋转/缩放、`FlipX` → 与 Sprite 同向、同位置（参照 §12 的像素对拍）。
9. 实时改 `SkinName`（若 fixture 只有 default 就观察无崩溃/DebugLog 有清楚告警）、`Tint`/`Opacity`/`Filter` → 立即生效；改 `SkeletonAsset` 指向第二个 `.skel` → 立即换绑且不叠加旧画面；保存场景再读回，字段保持。若改了资产/皮肤但视口不动 → F-04b。
10. 删除该组件 / 删除节点 / 撤销（Ctrl+Z）/ 重开工程：无异常；重新添加能正常播放；DebugLog 无 `ObjectDisposedException`、无 `[Skeletal] 资产装载失败`、无「未注册加载器 SkeletonData」。若旧资产未释放（内存增长/后写资产不显示）→ F-07.3。
11. 看内容面板图标：P2 后期望 `.skel`/`.skatlas` 带格式徽标（不是纯 EngineLogo）。若不生效 → F-04f。

### 8.3 编辑态 / F6 / F5 + Player（P1 验收）

1. 编辑态：按上节步骤 6–8，确认无 F6 也在播（`SkeletonRenderer` 不写 `IsEditorScene` 跳过；`SceneManager.cs:214-221` 会 tick 编辑场景）。
2. 按 **F6**（视口预览）：场景由磁盘快照以 `SceneAssetScene` 重建 → 模块 `OnSceneInitialized` → `SceneSkeletonBinder`。期望动画照常播放、无重复（不会编辑栈+播放栈各跑一遍：`PlayOps.cs:390-394` 冻结编辑栈）。退出 F6 后编辑视口恢复。
3. 按 **F5**（或命令行 `StoneEngine.Editor.exe --build <测试工程>.smgproj --config Debug`）：期望日志 `BUILD_PASS`；Player 启动动画播放；`player.log` 无 `[Skeletal]` 相关 warning/error。
4. Player `--probe`：包模式下 `<Builds/Debug/<工程名>/<SafeName>.exe> --probe`（`verify-all.ps1:231,295`）；旧明文直接 `StoneEngine.Player.exe --manifest=<...>/game.json --probe`。读 `player.log`：应有 `[Probe/probe] ... renderers=... SkeletalMeshRenderer ...` + 骨架数/顶点/三角形/段/draw call 统计（**若缺统计 → F-11 未做**）；应打印 `PLAYER_PROBE_PASS` 后退出（`SceneProjectGame.cs:145-160`）。
5. Player `--shot`：`<...>.exe --shot=<绝对路径>.png`（`--shot-frame=40` 可调）；看 PNG 中骨架可见、朝向/位置正确、不闪烁；与同位置 Sprite 的参照画面（§12 对拍）一致。**若黑图/缺图集**：先查是否开了裁剪（下一步）或资源装载告警。
6. **裁剪闭包验证**：工程设置勾选「裁剪未使用资产」（`PruneUnusedAssets`）→ 再 F5/构建 → 若 Player 报 `.skatlas`/页面贴图缺失或空白 → F-03 未修。建议同时给 `AssetDependencyGraph.Build` 加自动化断言：`references` 含 `Characters/skel_smoke_hero` 时，`plan.RelativePaths` 必须包含 `.skel`、`.skatlas`、`.png` 与 `assets.json`（参考 `ConsoleVerify/Program.cs:15225` 的 `sntplPrune`）。
7. 新工程/模块闭包验证：只启用 `save`（不显式选 skeletal）→ 若 D-B 选闭包模式，`EnabledModules` 自动含 `skeletal`，Player 菜单/日志正常，Save 初始化的参与者数包含骨骼；若选备选方案，确认只启用 save 时不会因缺 Skeletal DLL 崩（见 F-06，预期会崩 → 回到闭包模式）。

### 8.4 存档往返（P3）与 `.asm` 桥接（P3）

1. 在测试工程放一个测试脚本（或 F6 运行期用脚本）在 `run` 播放到非零时间（如 0.25s）、把 `SkinName` 设为非默认皮肤、`SetAttachment("tip", "tip")`、改 `Tint` 后调用 `game.GetSaveSystem().SaveBlocking(1, ...)`；记录当时动画名/轨道时间/皮肤/附件。
2. 继续运行改状态（换动画/换皮肤/推进时间/把 `Visible=false`），再 `Load(1)`。期望：轨道回到保存的动画与时间（±1 帧或容差）、皮肤/附件/显示状态恢复；**过渡混合态不要求恢复**（与 `AnimatorSaveParticipant.cs:15-19` 一致）；`LastLoadWarnings` 里没有未解释的 `[Save]` 告警。
3. 读档边界：手改存档/让存档里含一个当前场景没有的节点（或先把该节点的 SkeletonRenderer 从场景骨架里去掉）→ `Load` 后 `SnapshotDeserializer` 会 `Activator.CreateInstance(SkeletonRenderer)` 并 `AddComponent`（`SnapshotDeserializer.cs:281-310`）。期望：新组件自动绑定并恢复（若 `OnLoad` 早于绑定，要在文档/实现里定成 pending 后应用；若只看到 `[Save] 组件 ... 应用失败` 或 `Play` 报未绑定 → F-08 的未绑定态问题）。
4. 若同节点有 `.asm` 状态机 + `SkeletonRenderer`：先只给 `SkeletonRenderer` 不放 Animator，运行时应由 `IAnimationClipHost` 桥接（`AnimationStateMachineComponent` 不再硬找 `Animator`）；`.asm` 的 `state.ClipName` 要按**骨架动画名**解析，不能走 `SceneStateMachineBinder.cs:56-72` 的 `rm.Load<byte[]>(clip)` + `AnimatorClipAssets`（那是 `.anim` 路径）。若日志出现「节点挂有状态机但缺少 Animator（状态机不会播放）」（`SceneStateMachineBinder.cs:74-77`）→ 桥接未完成。存档时验证 F-08 的优先级：由状态机驱动时读档后状态以状态机为准。

### 8.5 预览面板 / 检查器 / 调试（P4）

1. 从内容面板双击 `.skel`（或菜单）：打开 `SkeletonViewerPanel`；左侧动画列表显示 `run (0.4s)`、`idle (1.0s)`，皮肤下拉 `default`、插槽/附件列表 `body/tip`、事件 `footstep`。
2. 中点 `run` → 面板中（离屏 RT 或视口）播放；暂停/播放/倍速/循环/拖动时间轴到 0.1s 应看到 tip 角度变化且事件标记出现；切 idle → 播放对应动画。
3. 调试叠加开关：骨骼轴/关节、连线、包围盒、网格线框、IK 目标（P2 后）、路径采样点（P3 后）；骨骼树只读（无保存关键帧按钮）。若面板要求「保存」才能看效果/写盘 → 与 P4 只读承诺矛盾（F-09）。
4. 检查器「编辑」按钮：若 Resource 下拉旁出现「编辑」，点击应能打开只读预览；若按钮不出现但可从内容面板打开，说明按 D-C 推荐方案实现（可接受）；若出现「编辑」且 tooltip 说「可编辑保存」但实际不能保存 → F-09 未收口。
5. Profiler：打开「性能」面板应能看到 `SkeletalMeshRenderer` 统计（骨架数/顶点/三角形/段/draw call/重建数，§12:459）；若面板只有 FPS/耗时 → F-11。
6. 编辑器里选中骨架后应显示骨骼层级/IK 目标/网格线框的 `DebugDraw` 叠加；未选中时可选开关显示全部（§10.4）；Player 是否也要——按 D 决策；若 Player 也要，确认 Player 有入口（当前没有，F-11）。

### 8.6 失败定位速查（症状 → 最可能原因 → 证据）

| 症状 | 先查 | 依据 |
|---|---|---|
| 构建 CS0122 或 `IUpdatableDriver` 找不到 | 三处 IVT | P0-1 |
| 下拉无 SkeletonAsset / 下拉列全部资产 / 加载报「注册类型不符」 | Inspector switch、资产重名 | F-04a、P0-2 |
| 添加组件看不到图形 | `Visible` 默认 false / `Layer` null / 渲染器未装 / 未绑定 | F-07.4、F-07.表；`ParticleRegistration.cs:29-33` |
| 编辑态改资产不刷新、改皮肤不生效 | 实况重绑未做 | F-04b；`EditorApp.NodeOps.cs:831-835` |
| 视口动画不动 / 双倍速 | `IUpdatableDriver` 未实现、或 ManualTick 与自动更新双跑 | F-07.7、F-07.8 |
| 打包后（开裁剪）图集/贴图丢失 | `AssetDependencyGraph` 名单 | F-03；`AssetDependencyGraph.cs:56,73` |
| `--probe` 没有骨骼统计 / 面板 Profiler 无骨骼段 | Player/Profiler 未改 | F-11 |
| 读档后动画/皮肤未恢复、或与状态机互相覆盖 | SaveOrder / Seek / pending / 状态机优先级 | F-08 |
| 删除组件后旧纹理未释放/重加不显示 | 释放入口不在 `UnloadContentCore` / 未成对 Release | F-07.3 |

---

## 9. 建议的整改顺序（给 lead 的合并建议）

1. **先拍板** D-A/D-B/D-C/D-D/D-E/D-F（§6），改文档 §6.1/§6.2/§6.4/§7.8/§9/§10.3/§11 相应段落。
2. P0 文档修正：CatalogVersion 3→4 + 条目位置；三处 IVT；资产不重名约定；`InitializeCore`/`OnEnteredSceneOwner`/selected bind path；`Visible`/`Layer` 默认；`SaveOrder`；`Seek` API；`AssetEditorRegistry` 语义；阶段（`.skelb`）说明；样例 `hand_target` 修正；Editor.sln 说法修正。
3. P0 代码：Core/Rendering/StoneEngine IVT；Catalog（3→4、All 插位、Dependencies）；AssetKind/Registry；EditorApp group/scan；Inspector 下拉；`AssetKindRegistry` 扩展名；`ApplyPropertySilent` 分支或 setter 自绑；`AssetDependencyGraph` 名单；`Scaffold` 参与者登记；`HeadlessBuild` registry；`ScriptApiDocGen` 引用/类型清单。
4. 把本报告 §8 的手工冒烟清单纳入 P1/P3/P4 验收脚本（至少 §8.1–8.3 的自动命令可 CI 化；§8.4–8.5 手工）。

## 10. 交叉同步记录（本 sessions 内已通过 send_message 发出）

- → lead：阶段回传 5 条 P0/P1 发现（IVT、资产重名、AssetDependencyGraph、§9 漏点、Save/verify/未绑定 OnLoad）。
- → module-catalog：CatalogVersion=3→4、加载顺序须在 save 前、IVT 名单缺 Skeletal。
- → render-assets：资产重名冲突细节 + Rendering IVT。
- → verification：CatalogVersion/EM02、EM06、AssetDependencyGraph 断言、Scaffold 参与者清单、Player `--probe`。
- → risk-decisions：Save 闭包、资产命名、只读预览语义。
- → runtime-core：`AnimationStateMachine` 存档顺序 162 与 SkeletonRenderer 参与者/Seek 的冲突（回复其跨域发现）。
- ← module-catalog / runtime-core / diagram / risk-decisions 的来件要点已并入本报告（D-B/资产命名/编辑器接点/`.asm` 桥接/阶段图）。

