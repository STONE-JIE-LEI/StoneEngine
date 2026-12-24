# 25-skeletal-animation 评审报告：模块接入与构建接线

- 评审人：module-catalog（task-1）；报告路径：`.temp/skeletal-review/module-catalog.md`
- 评审对象：`docs/CodeWiki/25-skeletal-animation.md`（状态：策划/待评审，无 `StoneEngine.Skeletal` 实现）
- 基线：当前工作树（2026-12-19；video 等改动未提交，见下）。方法：只读源码/git diff 核对 + 计数命令；**未修改 src/docs，未运行构建、ConsoleVerify、Editor SelfCheck 或 verify-save**。
- 证据标签：**[已确认]** = 源码行或命令输出直接证明；**[推断]** = 由源码静态推导、未编译/运行；**[未验证]** = 需构建或运行才能验证。所有结论均给 `file:line` 或命令输出。

## 0. 执行摘要（5 行内）

1. 方向可行，但 §9 不能照抄：P0 按现文施工会在 **EM02、MB12** 两处测试断言直接失败；若补 `IUpdatableDriver`/`node.Components`/`RenderManager.Renderers` 相关代码但没有 `InternalsVisibleTo`，还会 **CS0122 编译失败**。
2. **版本重算**：当前 `EngineModuleCatalog.CatalogVersion = 3`（video 已占用），加 skeletal 应为 **3 → 4**，不是文档写的 2 → 3；总数 13 → 14、可选 10 → 11、`EM02` 改 11 **正确**。
3. **必须补三处 `InternalsVisibleTo`**：`Core/UpdateContracts.cs`、`StoneEngine/AssemblyInfo.cs`、`Rendering/AssemblyInfo.cs`；文档 §9 完全没列（视频模块分别占了这三个名单）。
4. **必改测试与夹具**：文档只记了 EM02，漏了 `Program.cs:16367` 的 `biExcluded.Count == 9` 会变 10；假宿主 libs（`Program.cs:16156`）及 MB08/MB16/MB36 名单都无 `StoneEngine.Skeletal`，现有裁剪回归盖不到新模块。
5. **P0 未列的接点**：`InspectorPanel.cs:2119-2136` 资产下拉硬编码 switch、`EditorApp.cs:109-113` 定长 `ModuleGroupOrder`、`HeadlessBuild.cs:217-240` 注册表；`Editor.sln` 实际只有 Editor+SelfCheck 两个工程（`Editor.sln:5-8`），文档要求把新工程加进 Editor.sln 并非 video 先例、也非必须。另有开启 `PruneUnusedAssets` 会裁掉 `.skel → .skatlas → png` 的缺口（`AssetDependencyGraph.cs:54-95`）。

## 1. 最高优先级发现（按严重度）

| # | 级别 | 发现 | 证据 | 状态/影响 |
|---|---|---|---|---|
| F1 | P0 文档错误 | 文档 `CatalogVersion` 2→3 已过时，应为 **3→4**；模块数 13→14、可选 10→11 正确 | `docs/CodeWiki/25-skeletal-animation.md:392,472`；`src/Engine/StoneEngine.Core/EngineModuleCatalog.cs:57,59-96`；`CHANGELOG.md:168`；`docs/CodeWiki/24-video-playback.md:357`；`git diff -- src/Engine/StoneEngine.Core/EngineModuleCatalog.cs`（HEAD 为 1 → 工作树 3） | 已确认；版本写错会误导迁移/缓存签名评审 |
| F2 | P0 必改测试 | `EM02`（10→11）之外，**`MB12` 的 `biExcluded.Count == 9` 必变 10**，文档未列 | `tools/StoneEngine.ConsoleVerify/Program.cs:15928-15933`、`:16361-16371`（`:16367`）；排除集算法 `src/Editor/StoneEngine.Editor/Play/PlayBuildService.cs:755-759`；`EngineModuleCatalog.AllIds`=14 后 physics 工程排除 10 个可选模块 | 已确认；不改必 FAIL |
| F3 | P0 编译阻断 | `SkeletonRenderer` 要实现的 `IUpdatableDriver` 是 internal；Binder 要用的 `Node.Components`、Installer 要用的 `RenderManager.Renderers` 也是 internal。三处 `InternalsVisibleTo` 均无 `StoneEngine.Skeletal` | `src/Engine/StoneEngine.Core/UpdateContracts.cs:9-26,126`；`src/Engine/StoneEngine/Nodes/Node.cs:148,156`；`src/Engine/StoneEngine/AssemblyInfo.cs:21-40`；`src/Engine/StoneEngine.Rendering/RenderManager.cs:191-196`；`src/Engine/StoneEngine.Rendering/AssemblyInfo.cs:11-20`；Video 对照 `UpdateContracts.cs:23`、`AssemblyInfo.cs:37`；用法 `ParticleRegistration.cs:40`、`SceneVideoBinder.cs:36`、`docs/25:127,341` | 已确认；按现方案实现即编译失败（CS0122/CS0246），除非改走 public 接口（会失去内部驱动时序，见 runtime-core 消息） |
| F4 | P0 接线遗漏 | `InspectorPanel` 下拉 switch、`EditorApp.ModuleGroupOrder`、`HeadlessBuild.CreateRegistry` 三处未列；`Editor.sln` 说法与现状不符 | `src/Editor/StoneEngine.Editor/UI/InspectorPanel.cs:2119-2136`；`src/Editor/StoneEngine.Editor/EditorApp.cs:109-113`；`src/Editor/StoneEngine.Editor/Play/HeadlessBuild.cs:220-236`；`src/Editor/StoneEngine.Editor.sln:5-8` ↔ `src/Engine/StoneEngine.sln:50` | 已确认；不补则下拉过滤失效/组件分组落到其它/无头预检扫不到组件（不报错但功能缺失） |
| F5 | P0/P1 打包风险 | `PruneUnusedAssets=true` 时只沿 `.anim/.asm/.sepa/.setmx` 做同目录闭包与文本间接引用扫描；`.skel/.skatlas` 不在名单，会被裁掉 `.skatlas` 与页 png | `src/Editor/StoneEngine.Editor/Play/AssetDependencyGraph.cs:54-70,72-95`；`src/Engine/StoneEngine.Runtime/BuildProfile.cs:43-49`；`src/Editor/StoneEngine.Editor/Play/PlayBuildService.cs:181-192`；`PlayBuildService.Secure.cs:157-169` | 已确认（默认 false，可勾选开启）；不补则启用裁剪的骨骼工程运行期缺图集/纹理 |
| F6 | P1 决策项 | Save 若要汇总 `SkeletalSaveRegistration`，按现有模式必须 Save→Skeletal 直引 + 目录 `Save.Dependencies` 加 skeletal；文档的「只引用程序集、不加目录依赖」不是免费备选 | `src/Engine/StoneEngine.Save/SaveSystemInitializer.cs:46-52`；`src/Engine/StoneEngine.Save/StoneEngine.Save.csproj:17-23`；`EngineModuleCatalog.cs:89-95`；`EngineModuleHost.cs:96-98,159-167` | 静态推导；推荐纳入闭包。详见 §6 D1 |
| F7 | P0 验收口径 | 「未启用 skeletal 的既有工程/测试零变化」不严谨：legacy `EnabledModules=null` 的旧工程按定义=全量模块，会自动获得 skeletal（输出 DLL、脚本 csproj 引用）；显式列表工程的 build 签名也因 CatalogVersion 3→4 失效重建 | `EngineModuleCatalog.cs:129-132,243-248`；`EditorProject.cs:72-91`；`PlayBuildPlanner.cs:105-107`；`PlayBuildService.cs:107`；`Program.cs:16000-16001`（EM15） | 已确认；需改写验收措辞并检查 legacy 测试预期 |
| F8 | P0 测试覆盖 | 假宿主 libs 无 Skeletal；MB08 的 excluded 列表、MB16 的 deps 断言、MB36 legacy 保留断言均未含 Skeletal，现有测试无从验证「启用保留 / 未启用删除」 | `Program.cs:16154-16160`、`:16322-16329`、`:16386-16390`、`:16618-16621`；对照 MBV1–MBV5 `Program.cs:16423-16462` | 已确认；不改则新模块裁剪测试是空跑，且不能照抄 MBV 断言期望 |

---

## 2. 模块目录：当前值、加 skeletal 后的精确值、自动生效面

### 2.1 当前工作树（已确认）

计数命令输出（PowerShell 只读解析 `EngineModuleCatalog.cs`）：

```text
entries=13
ids=Rendering,Script,Resources,Audio,Video,Physics,Animation,Particles,Triggers,Tilemap,Gui,Ai,Save
catalogVersion=3
```

- `CatalogVersion = 3`：`src/Engine/StoneEngine.Core/EngineModuleCatalog.cs:57`。
- `All` 13 条：`:59-96`；`Required` 恰为 rendering/script/resources（`:61-69`；`Program.cs:15926` 的 EM01 已断言）；可选 10 个 = audio、video、physics、animation、particles、triggers、tilemap、gui、ai、save（`:70-95`）。
- video 落地证据：`CHANGELOG.md:168`（可选 9→10、总数 13、目录版本升 3）、`docs/CodeWiki/24-video-playback.md:357`（CatalogVersion 3）、`EngineModuleCatalog.cs:72-73,14`。
- 关键时点证据：`git diff -- src/Engine/StoneEngine.Core/EngineModuleCatalog.cs` 显示 HEAD 为 `CatalogVersion = 1`，工作树 video 的未提交改动把它直接改成 3（并新增 `EngineModuleIds.Video` 与条目）。**所以当前基线的下一个版本是 4，不是 3；文档的 2→3 既不匹配 HEAD 也不匹配工作树。**

### 2.2 加 `skeletal` 后应有的值（重算结果，已确认）

| 项 | 当前 | 加 skeletal 后 | 证据/备注 |
|---|---|---|---|
| `EngineModuleIds.Skeletal` | 无 | 新增 `"skeletal"` | `EngineModuleCatalog.cs:8-23` 是稳定 ID 常量区 |
| `CatalogVersion` | 3 | **4** | 文档 2→3 错；`GetSignature` 随之为 `v4:...`（`:243-248`） |
| 模块总数 `All.Count` | 13 | **14** | 文档 13→14 正确 |
| 必要模块 `RequiredIds.Count` | 3 | 3（不变） | `:61-69,101-102` |
| 可选模块 `OptionalIds.Count` | 10 | **11** | 文档 10→11 正确；`EM02` 的 10→11 正确（`Program.cs:15928-15933`） |
| `skeletal` 条目 | — | 显示名「骨骼动画」、程序集 `StoneEngine.Skeletal`、`Required=false`、`Dependencies=[animation]` | 文档 §9:392；建议同时设 `Order`（见 2.4） |
| 可选顺序（建议插在 Animation 之后、Save 之前） | audio,video,physics,animation,particles,triggers,tilemap,gui,ai,save | audio,video,physics,animation,**skeletal**,particles,triggers,tilemap,gui,ai,save | 插在 animation 后满足 `EngineModuleHost.cs:96-98`；若 Save 依赖 skeletal 还必须位于 Save 之前（Save 在末位）；不要简单追加到 All 末尾 |

闭包/脚本集（按上述位置，静态推导 [推断]，算法见 `EngineModuleCatalog.cs:129-154,207-218`）：

- `ResolveEnabled(["skeletal"])` → `rendering,script,resources,animation,skeletal`（5 个；不含 video/audio/physics）。
- `Validate(["rendering","script","resources","skeletal"])` 报「依赖未启用的『动画』(animation)」；补上 animation 后为 0 错误。
- `GetScriptAssemblies(["skeletal"])` → 基础 3（StoneEngine/Core/Utils）+ rendering、script、resources + animation + skeletal = **8** 个程序集；`GetScriptExtraAssemblies` 无新增（skeletal 无独占第三方）。
- `ResolveEnabled(["save"])` 现为 10 个：rendering,script,resources,audio,physics,animation,particles,triggers,tilemap,save（可选 7）。若 `Save.Dependencies` 加 skeletal → **11 个**（可选 8，仅新增 skeletal；animation 已在）；见 §6 D1。
- `GetDirectDependents("animation")` 现返回 `[save]`，加 skeletal 后返回 `[skeletal,save]`（按 All 顺序）；向导级联关闭自动生效（`NewProjectWizardModel.cs:469-507`）。
- 所有 `ResolveEnabled` 用 `All.Where(...)` 的稳定顺序返回（`EngineModuleCatalog.cs:153`），所以 `SKEL00`/MBS 的 `SequenceEqual` 必须按 `All` 顺序写死，不能按字母序。

### 2.3 加条目后自动生效、不需要改的接线（已确认，可执行）

- **Player 动态加载/校验/白名单**：`EngineModuleHost.Load` 遍历 Catalog.All 按 Id 加载 DLL、按闭包校验、检查启用但未注册、检查未启用却被注册、并设置场景程序集白名单（`src/Engine/StoneEngine.Player/EngineModuleHost.cs:96-138,140-157,159-167,169-177,184-193`）。条目正确 + 自注册正确即自动工作。
- **模块自注册**：`EngineModuleRegistry.Register` 同 ID 幂等（`src/Engine/StoneEngine/Modules/EngineModuleRegistry.cs:52-57`），`OnSceneInitialized`/`OnResourceManagerInitializing` 等钩子按 `Order`/Id 排序轮询（`:66-72,92-104`）。
- **向导/模块设置界面**：`ProjectModulesDialog` 与向导均从 Catalog 动态取（`src/Editor/StoneEngine.Editor/Data/NewProjectWizardModel.cs:424-507`、`UI/ProjectModulesDialog.cs:67,78-79,105,129`、`EditorApp.Round2SelfCheck.cs:1523-1553` 用动态 `ResolveEnabled` 和 Contains）。
- **脚本工程/Roslyn 范围**：`ScriptProjectTemplateBuilder.Build` 从 `GetScriptAssemblies` 与模块闭包动态生成 ProjectReference（`src/Editor/StoneEngine.Editor/Data/ScriptProjectTemplateBuilder.cs:40-75`）；`ScriptReferenceScope.FromEnabledModules` 同源（`src/Engine/StoneEngine.Script/Sandbox/ScriptReferenceScope.cs:73-77`）。注意：csproj 路径是按约定拼的 `src\Engine\<AssemblyName>\<AssemblyName>.csproj`（`:72`），`EngineModuleDefinition.ProjectRelativePath`（`EngineModuleCatalog.cs:38`）实际没被调用；文档 §11:444 说通过 `ProjectRelativePath` 自动获得引用不准确，但结果等价——只要目录/程序集名是 `StoneEngine.Skeletal`。
- **构建裁剪/deps/build-info/校验器**：`PlayBuildService` 按 Catalog 的 `AssemblyName` 删除 `.dll/.pdb/.xml` 与独占第三方并重写 deps（`src/Editor/StoneEngine.Editor/Play/PlayBuildService.cs:571-584,598-667`；Skeletal 无独占第三方，无需给 `ModuleExclusiveRuntimeAssemblies` 加项）；`WriteBuildInfo` 用 `AllIds` 算 excluded（`:748-780`）；`GameProjectValidator` 按 Catalog 做 DLL 双向检查（`src/Engine/StoneEngine.Runtime/GameProjectValidator.cs:104-128`）。
- **预检**：`BuildPreflight` 的模块归属用 `FindByAssemblyName`（`src/Editor/StoneEngine.Editor/Play/BuildPreflight.cs:398`），资产引用判据只排除 None/Script/TimerCallback/EventCallback（`:472-476`），新增 `ScenePropertyAssetType.Skeleton` 自动纳入；前提是 Registry 扫到了 Skeletal 程序集（见 §5）。
- **资产扫描/清单**：`AssetImporter` 白名单直接取 `AssetKindRegistry.SupportedExtensions`（`src/Editor/StoneEngine.Editor/Data/AssetImporter.cs:15,21,44`）；`AssetCatalog.Load/RegisterAll/WriteManifest` 走 `AssetKindRegistry.RuntimeType/ManifestType`（`AssetCatalog.cs:144-162,164-197`）。登记好 Kind/Registry 后自动一致。
- **运行时/编辑器场景绑定入口**：Player 通过 `EngineModuleRegistry.OnSceneInitialized`（`SceneAssetScene.cs:136-140`，注册见 `EngineModuleRegistry.cs:92-95`）；Editor 显式调用 `SceneVideoBinder.Bind` 旁（`EditorScene.cs:160-163`）。模块的 `[ModuleInitializer]` 自注册 + `OnResourceManagerInitializing` 注册别名/加载器是该模式的关键（对照 `src/Engine/StoneEngine.Video/EngineModule.Video.cs:18-63`）。

### 2.4 需要补的目录层面细节（已确认）

- **插入位置**：建议紧接 `animation`（`EngineModuleCatalog.cs:77-78`）之后、`save`（`:89-95`）之前。`EngineModuleHost.cs:96-98` 明说按 `All` 顺序加载、依赖先于依赖方；`Save/EngineModule.Save.cs:11-12` 也依赖该顺序。
- **`IEngineModule.Order`**：动画 Order=30、粒子=40、Save=90（`StoneEngine.Animation/EngineModule.Animation.cs:23`、`Particles/EngineModule.Particles.cs:28`、`Save/EngineModule.Save.cs:21`）。skeletal 依赖 animation，建议 `Order` 取 >30 且 <90（如 35），避免同序时退回按 Id 排序的意外；文档没有定义。
- **命名一致**：文档混用 `SkeletonEngineModule`（§2.1:27、§9:394）与 `SkeletonModuleBootstrap`（§5.1:93、§9:397），而 Video 先例是 `VideoEngineModule` + `VideoModuleBootstrap`（`EngineModule.Video.cs:18,56`）。建议统一为 `SkeletalEngineModule` + `SkeletalModuleBootstrap`（或全套 `Skeleton*`），至少在实现前拍板，避免 SKEL 断言写错类型名。
- **`OnResourceManagerInitializing` 的两个别名 + 两个加载器**：`ManifestParser.RegisterAlias("SkeletonData", typeof(SkeletonData))` / `("SkeletonAtlas", typeof(SkeletonAtlas))` + `resources.RegisterLoader<SkeletonData>` / `<SkeletonAtlas>`（文档 §9:394；钩子时机 `EngineModuleRegistry.cs:31-35,97-100`；Video 对照 `EngineModule.Video.cs:27-32,44-49`）。P0 只有空实现，也要先有可编译的 `SkeletonData`/`SkeletonAtlas` 占位类型，否则 `AssetKindRegistry.RuntimeType` 的 `typeof(...)` 与别名注册编译不过。
- **csproj 引用**：文档列 `StoneEngine、Rendering、Resources、SceneAssets、Animation`。对照 Video 的显式引用还包含 `StoneEngine.Core`（`StoneEngine.Video.csproj:23-27`），Skeletal 也要用 Core 的 `EngineModuleIds`、`EngineModuleRegistry`、`IUpdatableDriver`、`SceneProperty`；SDK 风格工程默认传递引用通常能编译，但建议像 Video 一样显式加 Core。`SceneAssets` 是否必需取决于 binder 是否用其程序集类型（`Scene`/`EngineGame` 在 StoneEngine，`IResourceManager` 在 Core）——**未验证**，可不加但无碍。
- **Shader 编译**：`EngineBuiltin` 模式 + `shaders_sources/*.fx → *.mgfxo` + `<EmbeddedResource Include="shaders_sources\skeletal.mgfxo">` 是现有可复用机制（`tools/StoneEngine.Shaders/StoneEngine.Shaders.props:10-15`、`.targets:87-102`、`StoneEngine.Rendering.csproj:3-40`）。注意需同时 Import props 与 targets，并设 `<StoneEngineShaderMode>EngineBuiltin</StoneEngineShaderMode>`；不是只加一行 EmbeddedResource。

---

## 3. 文档 §9 表格逐行核对

判定图例：✅ 正确；⚠️ 部分正确/需补充；❌ 错误；➕ 漏项（见 §5）。

| 文档行 | 文档内容摘要 | 判定 | 核对结论与证据 |
|---|---|---|---|
| `25:392` | `EngineModuleCatalog.cs`：ID、条目、依赖、**CatalogVersion 2→3（13→14，可选 10→11）** | ⚠️→❌ | ID/显示名/程序集/可选/依赖 `[animation]` 方向正确；**版本 2→3 错，应为 3→4**（`EngineModuleCatalog.cs:57`；CHANGELOG:168；24:357；git diff HEAD=1→working=3）。13→14、可选 10→11 正确（命令输出 entries=13）。还需：`All` 插在 animation 后、save 前（`EngineModuleHost.cs:96-98`）；`Order` 未定义；若 Save 加依赖则同步改 `Save.Dependencies`（`:89-95`）。 |
| `25:393` | `ScenePropertyInfo.cs`：`ScenePropertyAssetType` 末尾追加 `Skeleton` | ✅ | 当前最后一项为 `AIStateMachine`（`ScenePropertyInfo.cs:15-72`），追加在末尾正确；没有枚举数量/序号测试（grep 无 `Enum.GetValues` 用于该枚举）。**但必须同时改 `InspectorPanel.cs:2123-2135` 的 switch**（§9 未点名），否则下拉走 `_ => _app.Catalog.Assets` 列出全部资产。 |
| `25:394` | 新工程 csproj、嵌入 shader、`SkeletonEngineModule` 自注册、`SkeletonModuleBootstrap.EnsureRegistered`、别名/加载器/`OnSceneInitialized` binder | ⚠️ | 各钩子与 Video 先例可行（`EngineModule.Video.cs:18-63`）；细节见 §2.4：csproj 应显式含 Core；命名要统一（文档混用 SkeletonEngineModule/SkeletonModuleBootstrap vs Video 的 Video*）；`[ModuleInitializer]` 也应在全量宿主首次解析清单前注册别名（Video 在 `EngineModule.Video.cs:44-49` 的 initializer 内也 `RegisterAlias`，而不仅 ResourceManager 钩子）；shader 需 Import props+targets 并设 EngineBuiltin；`OnResourceManagerInitializing` 同时注册 **两个**别名与 **两个**加载器。 |
| `25:395` | `src/Engine/StoneEngine.sln` / `src/Editor/StoneEngine.Editor.sln` 加入新工程 | ⚠️ | Engine.sln 要加（现 19 个 Project entry，含 `StoneEngine.Video` 于 `:50`，需配 GUID/配置项）；**Editor.sln 实际只有 Editor + SelfCheck 两个工程（`src/Editor/StoneEngine.Editor.sln:5-8`），Video 并不在其中**（grep 仅 `Engine.sln:50` 命中）。Editor 与 SelfCheck 通过 `ProjectReference` 直接/间接编 Skeletal（`Editor.csproj:56`、`SelfCheck.csproj:49`），无需把新工程加入 Editor.sln；如强行加入需新增 Project 段与 12 条配置映射，属额外维护，且不是 Video 先例。 |
| `25:396` | Player / Editor / SelfCheck 工程按 Video 相同位置追加 `ProjectReference` | ✅ | Video 先例：`StoneEngine.Player.csproj:31`、`StoneEngine.Editor.csproj:56`、`StoneEngine.Editor.SelfCheck.csproj:49`；三处补 `StoneEngine.Skeletal.csproj` 即可（PlayerHost 输出/裁剪随 Player 引用自动带入）。附带：`StoneEngine.ConsoleVerify.csproj:24-39` 没有直接 Skeletal 引用（Video 在 `:27` 有）；它仍可经 Editor 传递编译（Particles 等已有先例），但为对齐 Video 与明确意图建议补；`tools/StoneEngine.Scaffold.csproj:22` 已有 Video，P3 若 Save→Skeletal 则 Scaffold 会传递得到。 |
| `25:397` | `EditorApp.cs`：`ModuleGroupNameOf` 加 `StoneEngine.Skeletal`→「骨骼动画」；构造 `SkeletonModuleBootstrap.EnsureRegistered()`；`OnInitialize` `Scan(typeof(SkeletonRenderer).Assembly)` | ⚠️ | 三处均正确：`EditorApp.cs:583-635`（Video 分支 `:598-601`）、构造 `:772-778`（Video 先例 `:776-778`）、Scan `:840-852`（Video `:843`）。**遗漏** `ModuleGroupOrder`（`:109-113`，长度 13 定长数组，只加 `ModuleGroupNameOf` 时 `ModuleGroupSortKey` 落 `int.MaxValue`，与「其它」同序）；建议同时把 `"骨骼动画"` 插入「动画」之后并扩数组为 14。可选：`EditorApp.SelfCheck.cs:4986` 的 `mustHave`（string[18]）加 `("骨骼动画","StoneEngine.Skeletal.SkeletonRenderer")`，否则自检不保证 SkeletonRenderer 被扫描注册；`expectedGroups`（`:5084`）无需改（只查非空）。 |
| `25:398` | `EditorScene.cs`：在 `SceneVideoBinder.Bind(...)` 旁调用 `SceneSkeletonBinder.Bind(Game, this, bindWarnings)` | ✅ | 准确位置 `src/Editor/StoneEngine.Editor/Scenes/EditorScene.cs:160-163`（`bindWarnings` 在 `:155`，`Warnings.AddRange` 在 `:173`）；`SceneVideoBinder.Bind` 签名/幂等写法可照抄 `SceneVideoBinder.cs:26-71`。运行时侧由模块 `OnSceneInitialized` 触发（`EngineModuleRegistry.cs:92-95`；`SceneAssetScene.cs:136-140`），文档 §2.1:27 正确。 |
| `25:399` | `AssetCatalog.cs`：`AssetKind` 末尾追加 `Skeleton`、`SkeletonAtlas`；集合 `Skeletons`、`SkeletonAtlases`；分类 switch | ⚠️ | 当前 enum 最后是 `Other`（`AssetCatalog.cs:23`）；建议插在 `Other` **之前**，保持 Other 末位（文档「末尾」字面会排在 Other 后；无按 int 持久化证据，风险低）。需加：两个集合属性（对照 `Videos` `:59`）、`AssetsOf` 两分支（`:119-141`）、以及所有新 kind 的消费方（`InspectorPanel` 下拉、`AssetEditorRegistry`、可选 `ContentPanel`）。`RegisterAll/WriteManifest` 走 Registry，自动。 |
| `25:400` | `AssetKindRegistry.cs`：`RuntimeType`/`ManifestType` 映射 SkeletonData/SkeletonAtlas；`.skel/.skelb`→Skeleton，`.skatlas`→SkeletonAtlas；`_extensionOrder` 补齐 | ✅（+P0 风险） | 结构正确：`RuntimeType` `:19-28`、`ManifestType` `:31-42`、扩展字典 `:57-100`、顺序 `:103-115`、自检 `:118-126`（由 `EditorApp.AISelfCheck.cs:134` 调用）。`AssetKindRegistry.RuntimeType` 在编辑器里 `typeof(StoneEngine.Skeletal.SkeletonData)`，故 P0 必须有可编译占位类型。`.skelb` 在 P0 先入目录而读写是 P4（文档 `:199-202,472,492`）——P0 起 `AssetImporter/AssetCatalog` 会把它当 `Skeleton` 资产扫描并写入清单，若 P1 loader 不能读二进制，需要明确报错/暂缓登记（见 §6 D3）。 |
| `25:401` | `AssetEditorRegistry.cs`：能力表新增 `AssetKind.Skeleton`（「骨骼预览面板」）；`ToAssetKind` 映射 `ScenePropertyAssetType.Skeleton` | ⚠️ 语义冲突 | `ToAssetKind` 映射**必须**加（`AssetEditorRegistry.cs:123-140`，当前无 Skeleton 会落 `Other`）。但能力表 `Capabilities` 的契约是「有可打开且能保存的编辑视图」（`:13-21,40-61`），`ShouldShowEditButton = IsEditable ∧ IsRegistered`（`:72-84`）；P4 明确只读预览不保存关键帧（文档 `:421`），加进能力表会让 tooltip 写「编辑/保存」且 `IsEditable=true` 却没有路由的中间态（P0–P3）。建议：P0 只做 `ToAssetKind`；到 P4 要么为此类只读预览单独做路由/能力语义，要么在实现保存后再加 Capabilities。详见 §6 D2。 |
| `25:402` | `UI/EditorUi.cs` 注册 `SkeletonViewerPanel` 打开动作；新增面板文件；检查器分组/下拉；导入 Spine JSON 菜单 | ⚠️（P4，非 P0） | P0 没有面板（文档 §13:472 未列）；P4 才交付（`:492`）。编辑端真实接入点：`UI/EditorUi.cs:1173-1174` 是 `AssetEditorRegistry.Register` 先例；检查器下拉硬编码在 **`UI/InspectorPanel.cs:2119-2136`**（§9 未点名）；若希望资源面板双击也能开预览，还需 `UI/ContentPanel.cs:285-293,339-342,376-427`（Video 有 `Videos` 列表但未接双击编辑）。图标/徽标（`Data/EditorFileIconCatalog.cs:129-196`）可选。 |
| `25:403` | `Play/HeadlessBuild.cs` 等：对照 Video 全部接线点（模块类型清单、资产预检引用校验、模块分组/脚本可见性）逐项接入 | ⚠️ 过于笼统，漏关键文件 | 具体落点：**`HeadlessBuild.CreateRegistry()` `:217-241`（`:228` 为 VideoPlayer）必须加 `typeof(SkeletonRenderer).Assembly`**，否则无头构建预检不扫 Skeletal 组件、`[SceneProperty]` 引用校验失效；`BuildPreflight` 本身已通用（`:398,432-511`）；`PlayBuildService` 模块裁剪/deps 通用（`:571-667`）；`ModuleExclusiveRuntimeAssemblies` 不需要新项；`GameProjectValidator` 通用。未列但必需：`AssetDependencyGraph.cs:54-95`（裁剪）、`InspectorPanel.cs`、`EditorApp.ModuleGroupOrder`、三处 InternalsVisibleTo。 |
| `25:404` | ConsoleVerify：新增 `SKEL` 段；修 `EM02` 从 10→11 并加 skeletal；扩展模块构建回归（同 MBV1–MBV5） | ⚠️ | `EM02` 10→11 正确（`Program.cs:15928-15933`）。**漏 `MB12`：`:16367` 的 `biExcluded.Count == 9` 会因 skeletal 加入变为 10，不改必 FAIL**；`MbCreateHost` 的 `libs`（`:16154-16160`）无 `StoneEngine.Skeletal`（deps 假清单 `:16189-16207` 同源）；`MB08` excluded 列表 `:16322-16329`、`MB16` deps 断言 `:16386-16390`、`MB36` legacy 保留 `:16618-16621` 均无 Skeletal。`MB19` 的 `expectedClosure`（`:16470`）和 `MBV5`（`:16459`）不受影响（skeletal 不在其闭包）。新 `MBS` 断言建议：启用 skeletal 时 `EnabledModules=[rendering,script,resources,animation,skeletal]`，保留 `StoneEngine.Skeletal.dll` 与 `StoneEngine.Animation.dll`（依赖），排除 Physics/Aether 等；`SKEL00` 断言条目/闭包/自注册/脚本程序集（模板见 `VideoTests.cs:318-329`）；`SkeletalTests.Run` 挂点在 `Program.cs:17016-17026` 的模式。`Program.cs` 的 EM02 文案「10 个」也要改 11。 |
| `25:405` | 新 `tools/StoneEngine.SpineImport/` 转换器 + 黄金夹具 | 未核对 | 非模块接线范围，本报告不评；只确认它不在任何现有 sln 中（`Engine.sln` 不含 tools），不影响 P0 构建。 |
| `25:406` | `StoneEngine.Save`（P3）：`SaveSystemInitializer.cs` 汇总 `SkeletalSaveRegistration.CreateParticipants()`；`Save.csproj` 引用 Skeletal；目录 `Save.Dependencies` 是否加入见 §11 | ⚠️ 缺项 | 位置正确（`SaveSystemInitializer.cs:46-52`；`Save.csproj:17-23`；`EngineModuleCatalog.cs:89-95`）。**遗漏**：`tools/StoneEngine.Scaffold/Program.cs:171-178` 的同款参与者登记（verify-save 的「与 SaveSystemInitializer 一致」）与 `StoneEngine.Scaffold.csproj`（可传递，但显式更稳）；`Save` 的 `All` 顺序/`EngineModule.Save.cs:11-12` 依赖先于 Save 的约束；闭包取舍见 §6 D1；文档 §9:407 未提 `docs/21`、`docs/22` 的计数。 |
| `25:407` | 文档：本文件、`docs/CodeWiki/README.md` 索引、根 README 特性/目录/索引、CHANGELOG | ⚠️ 不全 | 现状：`docs/CodeWiki/README.md:33,48` **已包含** 25 条；`README.md:266` 文档表**已有** 25；实现后需补根 README 特性表（`:22` 附近）与目录树（`:47` 附近）、`CHANGELOG.md`（现无 skeletal，grep 0 命中）。**必须新增**：`docs/CodeWiki/21-engine-module-config.md:27`（可选模块 10 个）、`:40,44`（Save 依赖/6 个）、`:99,101`（10 个可选、N/13）；`docs/CodeWiki/22-secure-packaging.md:76`（10 个可选模块）；`README.md:209`（「其余 10 个可选模块」）。 |

---

## 4. P0 验收与交付逐条核对（文档 §13:470-473）

| P0 交付/验收 | 核对结果 | 证据 |
|---|---|---|
| `StoneEngine.Skeletal` 工程骨架 + Catalog 条目/版本 3 | 需把版本改成 **4**；条目/新工程本身可执行 | `docs/25:472`；`EngineModuleCatalog.cs:57`；§2.2 |
| 别名/加载器空实现 + `SkeletonRenderer` 空组件 | 可行，但 `SkeletonRenderer` 若声明实现 `IUpdatableDriver` 必须先补 Core IVT；`SkeletonData/SkeletonAtlas` 占位类型要在 P0 存在（编辑器 `AssetKindRegistry.RuntimeType` 编译依赖） | `UpdateContracts.cs:126`；`AssetKindRegistry.cs:26` 的 Video 先例；§5 |
| `EditorApp` 引导/扫描/分组 | 需补 `ModuleGroupOrder`；构造 bootstrap 与 Scan 已有 Video 先例；`SkeletonModuleBootstrap` 命名要和实现一致 | `EditorApp.cs:109-113,772-778,840-852` |
| 资产种类（`.skel/.skelb/.skatlas`）分类 | 可执行；建议 `AssetKind.Skeleton/SkeletonAtlas` 放 Other 前；`.skelb` 的 P0 登记/P4 读写需定策略 | `AssetCatalog.cs:23`；`AssetKindRegistry.cs:57-115`；`25:199-202,472,492` |
| 解决方案/项目引用/Player/Editor/SelfCheck 接线 | 可执行：Engine.sln 加工程；Player/Editor/SelfCheck 三 csproj 加引用；Editor.sln **不需要**加（非 Video 先例） | `Engine.sln:50`；`Player.csproj:31`；`Editor.csproj:56`；`SelfCheck.csproj:49`；`Editor.sln:5-8` |
| `ConsoleVerify` 新 `SKEL` 段（`SKEL00` 注册/闭包）、`EM02` 改 11 | 可执行；`EM02` 改 11 正确；**还须改 `MB12` 的 excluded 计数、加假宿主 Skeletal DLL 及 MB08/MB16/MB36 名单**；`SKEL00` 的断言需覆盖条目字段、`OptionalIds` 含 skeletal、`ResolveEnabled([skeletal])`、`Validate` 缺 animation 报错、`GetScriptAssemblies` 含 `StoneEngine.Skeletal`、`EngineModuleRegistry.Find("skeletal")` 自注册；若 Save 闭包加 skeletal，再加 `ResolveEnabled([save])` 含 skeletal。 | `Program.cs:15926-15933,16154-16160,16322-16371,16386-16390,16618-16621`；`VideoTests.cs:318-329` |
| `verify-save` PASS | P0 不改 Save，应可原样通过；无数量断言（`Program.cs:179` 只打印）。P3 加入 Skeletal 参与者时需在 `Scaffold/Program.cs:171-178` 登记并补场景/夹具，否则只是没有覆盖，不会自动失败 | `tools/StoneEngine.Scaffold/Program.cs:159-179,304-336`；`SaveSystemInitializer.cs:46-52` |
| 两套解决方案构建 0 error | 可达成；风险点是三处 InternalsVisibleTo 不补会 CS0122/CS0246；Editor.sln 的构建会经 ProjectReference 编到 Skeletal，但仍需给 Editor/SelfCheck csproj 加引用 | 同上 |
| `skeletal` 启用时脚本工程引用与模块裁剪断言 PASS | **脚本引用**：加 Catalog 条目后自动（`ScriptProjectTemplateBuilder.cs:40-75`）。**裁剪**：`PlayBuildService` 通用（`:598-667`）；但现有测试假宿主无 Skeletal.dll、无 MBS 段，需补；Skeletal 无独占第三方，不需要 `ModuleExclusiveRuntimeAssemblies` 条目；期望 `EnabledModules` 顺序为 `rendering,script,resources,animation,skeletal`（需与 All 插入位置一致）。 | `PlayBuildService.cs:571-584,598-667,748-780`；`Program.cs:16154-16160` |
| 未启用 `skeletal` 的既有工程/测试零变化 | **仅对显式 `EnabledModules` 列表成立的『行为不变』**；legacy `null` 工程会变为全量（含 skeletal），输出/脚本引用/构建缓存均变化。已有测试（EM15、MB35–38）预期不会因此 FAIL（legacy 的 `GameProjectValidator` 不检查 DLL），但「零变化」措辞不准确；`GetSignature` 由 `v3:*` 变 `v4:*`，显式工程构建缓存失效（有意）。 | `EngineModuleCatalog.cs:129-132,243-248`；`EditorProject.cs:72-91`；`PlayBuildPlanner.cs:105-107`；`GameProjectValidator.cs:104`；`PlayBuildService.cs:107`；`Program.cs:16000-16001,16603-16628` |

---

## 5. 遗漏接线点清单（按文件，均已确认，除标注外）

1. **`src/Engine/StoneEngine.Core/UpdateContracts.cs:9-26`**：加 `[assembly: InternalsVisibleTo("StoneEngine.Skeletal")]`。`IUpdatableDriver`/`IFixedUpdateDriver` 是 internal（`:126-143`）；`SkeletonRenderer` 按文档 `:127,341` 要显式实现它。Video 同因在 `:23`。不补 → CS0246/CS0122。
2. **`src/Engine/StoneEngine/AssemblyInfo.cs:21-40`**：加 Skeletal。`Node.Children/Components` 是 internal（`Nodes/Node.cs:148,156`）；`SceneSkeletonBinder.Bind` 遍历 `node.Components` 的做法直接照 `SceneVideoBinder.cs:33-37`，需要该 IVT。
3. **`src/Engine/StoneEngine.Rendering/AssemblyInfo.cs:11-20`**：加 Skeletal。`RenderManager.Renderers` 是 internal（`RenderManager.cs:191-196`）；`SkeletalRendererInstaller` 照 `GridRendererInstaller.cs:41` / `ParticleRegistration.cs:40` 调 `rm.Renderers.Add` 需要 IVT。
4. **`src/Engine/StoneEngine.Core/EngineModuleCatalog.cs:57,59-96`**：`CatalogVersion=4`；`EngineModuleIds.Skeletal="skeletal"`；条目插在 Animation 后、Save 前；考虑 `Order`。并确认是否把 `skeletal` 加进 Save.Dependencies（`:91-95`）。
5. **`src/Editor/StoneEngine.Editor/UI/InspectorPanel.cs:2119-2136`**：`ScenePropertyAssetType.Skeleton => _app.Catalog.Skeletons`；否则落到 `_ => _app.Catalog.Assets`（`ScenePropertyAssetType` 其他值已逐个列出）。
6. **`src/Editor/StoneEngine.Editor/EditorApp.cs:109-113`**：`ModuleGroupOrder` 加「骨骼动画」（并扩长到 14，放在「动画」后）；仅改 `ModuleGroupNameOf` 会排序到 `int.MaxValue`。
7. **`src/Editor/StoneEngine.Editor/Play/HeadlessBuild.cs:217-241`**：`CreateRegistry()` 的 `new[] { ... }` 加 `typeof(SkeletonRenderer).Assembly`（Video 在 `:228`）。不加则 `--build` 的预检不识别 `[SceneProperty(AssetType=Skeleton)]`，且 S15/Runtime 的组件扫描不全。
8. **`src/Editor/StoneEngine.Editor/Play/AssetDependencyGraph.cs:54-70,72-95`**：把 `.skel`（及 `.skatlas`）纳入保守闭包，或按 `SkeletonData.AtlasName → SkeletonAtlas 页名 → Texture` 解析；并在 `TextReferencesAsset` 的扩展名单加上 `.skel/.skatlas`。只改 PlayBuildService 无用：两条构建路径都调用此图（`PlayBuildService.cs:184-185`、`Secure.cs:160-161`）。
9. **`tools/StoneEngine.ConsoleVerify/Program.cs`**：`EM02` 改 11 并加 skeletal（`:15928-15933`）；`MB12` `biExcluded.Count == 9` → 10（`:16367`）；`MbCreateHost` libs 加 `"StoneEngine.Skeletal"`（`:16154-16160`，同时会进假 deps）；`MB08` 的 excluded 列表加 `"StoneEngine.Skeletal"`（`:16322-16329`）；`MB16` 加 `!deps.Contains("StoneEngine.Skeletal")`（`:16386-16390`）；`MB36` 可加 `engine.EntryPaths.Contains("StoneEngine.Skeletal.dll")`（`:16618-16621`）；新增 MBS1–MBS5 并挂到 `Program.cs` 尾部（模板 `VideoTests`/`Program.cs:17016-17026`）。
10. **`tools/StoneEngine.ConsoleVerify/StoneEngine.ConsoleVerify.csproj:24-39`**：建议加 Skeletal `ProjectReference`（Video 在 `:27`）。不加大概率仍可经 Editor 传递编译（Particles 先例），但显式引用可避免日后清理传递引用时断。
11. **`src/Editor/StoneEngine.Editor/EditorApp.SelfCheck.cs:4986-5016`**：`mustHave` 加 SkeletonRenderer（数组 18→19），用于保证 Editor 扫描注册；不影响既有断言通过。`expectedGroups`（`:5084`）无需改。可在自检增加 group 断言「骨骼动画」。
12. **`src/Engine/StoneEngine.Save/SaveSystemInitializer.cs:46-52`** 与 **`StoneEngine.Save.csproj:17-23`**：P3 加 `SkeletalSaveRegistration.CreateParticipants()` 与 Skeletal 项目引用；并改 `EngineModuleCatalog.cs:91-95` Save.Dependencies（若选 D1-A）。
13. **`tools/StoneEngine.Scaffold/Program.cs:171-178`**：P3 的 verify-save 参与者名单同步加 `SkeletalSaveRegistration.CreateParticipants()`；并加测试场景/组件（P3 验收要求存读档后轨道/皮肤/附件一致）。`StoneEngine.Scaffold.csproj` 当前引 Video（`:22`），未引 Skeletal；经 Save 传递可得，若要直接写类型建议显式补。
14. **`src/Editor/StoneEngine.Editor/Data/AssetKindRegistry.cs:57-115`** + **`AssetCatalog.cs:23,59,119-141`** + **`AssetEditorRegistry.cs:123-140`**：新 Kind/扩展名/`ToAssetKind`；`.skelb` 的 P0 策略见 D3。
15. **`docs/CodeWiki/21-engine-module-config.md:27,40,44,99,101`**、**`22-secure-packaging.md:76`**、**`README.md:209`**：模块数量/Save 闭包的派生文档需同步（文档 §9:407 未列）；`docs/CodeWiki/README.md:33,48` 与 `README.md:266` 已含 25 条（确认不要重复添加）。
16. **P4 才需要**：`src/Editor/StoneEngine.Editor/UI/EditorUi.cs:1173-1174` 的模式注册面板路由；`UI/ContentPanel.cs:285-293,339-342,376-427` 若要双击/右键打开预览；`Data/EditorFileIconCatalog.cs:129-196` 图标/徽标可选。

---

## 6. 需 lead/人工决策或确认的事项

### D1（P3，建议现在定）Save 是否把 `skeletal` 纳入模块闭包

- **选项 A（推荐，与现有模式一致）**：`Save.Dependencies`（`EngineModuleCatalog.cs:91-95`）加 `skeletal`；`Save.csproj:17-23` 加 Skeletal ProjectReference；`SaveSystemInitializer.cs:46-52` 加 `SkeletalSaveRegistration.CreateParticipants()`。
  - 影响：启用 `save` 的工程从 10 个有效模块（7 可选+3 必要）变 **11 个（8 可选+3 必要）**；唯一新增可选模块是 skeletal（animation 已在 Save 闭包）。输出/脚本 csproj 自动含 Skeletal（`GetScriptAssemblies` 随闭包），`EngineModuleHost` 按 Catalog 顺序加载；需把 skeletal 条目放在 animation 后、save 前（`EngineModuleHost.cs:96-98`、`Save/EngineModule.Save.cs:11-12`）。
  - 现有自动断言影响：`EM06`（`Program.cs:15945-15949`）只做 Contains/排除 gui/ai，不会 FAIL；`R2-65` 的 `saveClosure`（`EditorApp.Round2SelfCheck.cs:1540-1543`）只查六个模块的 Contains，不会 FAIL；但可补 `modules.IsEnabled("skeletal")` 断言。
  - 文档需同步：`docs/CodeWiki/21:40,44` 的 6 个→7 个、`docs/22:76` 的 10→11、README 209。
- **选项 B（文档 §11:443 的『备选』：Save 只引用程序集、不做目录依赖）并非免费**，风险（基于源码的静态推断，**[推断]**，未运行）：
  - `skeletal` 不在 Save 闭包 → 显式 `EnabledModules` 的 save-only 工程构建裁剪会删除 `StoneEngine.Skeletal.dll`（`PlayBuildService.cs:598-622` 按 `excludedModuleIds` 删 `AssemblyName.*`）；Player 启动执行 `SaveSystemInitializer.Initialize` 首次 JIT 到 `SkeletalSaveRegistration.CreateParticipants` 时缺 DLL → `FileNotFoundException`/`TypeLoadException`（`SaveSystemInitializer.cs:46-52`）。
  - 若 DLL 仍存在（legacy 或未裁剪输出）：CLR 加载 Skeletal 会执行其 `[ModuleInitializer]` 自注册 `SkeletonEngineModule`，而 `EngineModuleHost` 的隔离检查在 Save 初始化之前已经跑过（`EngineModuleHost.cs:159-167`），之后 `EngineModuleRegistry.OnTick` 等仍会遍历它（`EngineModuleRegistry.cs:66-72,102-105`），出现「未启用却被注册/驱动」。
  - 结论：选 B 必须改为反射/懒加载 + 显式启用判断（`EngineModuleRegistry.Has` 之类）并加门禁测试；成本不低于 A，文档应把这一点写明。建议选 A，并在 §11 把取舍结论固定。

### D2 `AssetEditorRegistry` 只读预览的语义

- 现状契约：`Capabilities` 只列「可编辑并保存」的视图（`AssetEditorRegistry.cs:13-21,37-61`），按钮显示条件是 `IsEditable && IsRegistered`（`:72-84`）。P4 的骨骼预览面板明确「只读预览、不保存关键帧」（`25:421`）。
- 建议：P0 只加 `ToAssetKind`；不在 P0–P3 往 Capabilities 加 `Skeleton`；P4 要么单独提供「只读预览路由」（不满足 `IsEditable` 也能从资源面板打开），要么等真正能保存后再进能力表。若坚持照 §9:401 加，请把 tooltip 改成「预览」并在 §11/§13 说明为何违背契约。

### D3 `.skelb` 的 P0/P4 时间差

- P0 交付含资产种类 `.skel/.skelb/.skatlas`（`25:472`），扩展名映射应把 `.skelb`→`Skeleton`；但 `.skelb` 读写是 P4（`25:199-202,492`），导入器只产出 `.skel/.skatlas`（`:209-222`）。
- 风险：P0 起编辑器 `AssetImporter` 会扫描 `.skelb`、`AssetCatalog` 以 `SkeletonData` 清单类型注册它（`AssetKindRegistry.cs:57-115`、`AssetCatalog.cs:145-197`），P1–P3 的 `SkeletonDataLoader` 只读 JSON。若工程里放了 `.skelb`，会在运行期失败且预检只查名称存在（`BuildPreflight.cs:485-511`）。建议：P0 要么先不登记 `.skelb`，要么在 loader 中明确报「.skelb 需 P4」；在 §13 P0 注记。

### D4 命名与 Order（低风险但会引发返工）

- 统一 `Skeletal*` vs `Skeleton*`（文档内混用，Video 先例全称 Video）；`IEngineModule.Order` 取值（建议在 animation 30 与 particles 40 之间，如 35）。

### D5 「既有工程零变化」的说法

- 改为「显式 `EnabledModules` 未列 skeletal 的工程：DLL/资源/脚本引用集合不变（仅缓存签名随 CatalogVersion 重建一次）；legacy `null` 工程按既有『缺省=全量』语义自动包含 skeletal」。否则与 `EngineModuleCatalog.cs:129-132`、`EditorProject.cs:72-91` 的实现矛盾。

---

## 7. 验证状态、命令与未验证项

### 7.1 已执行的只读命令/证据

- `git status --short`（截图/输出）：工作树有大量未提交改动（video 等）；本报告没有写入或回滚任何 src/docs 文件。
- `git diff -- src/Engine/StoneEngine.Core/EngineModuleCatalog.cs`：HEAD `CatalogVersion = 1` → 工作树 `3`，并新增 `EngineModuleIds.Video` 与 Video 条目（`docs/CodeWiki/25` 写 2→3 与两者都不符）。
- PowerShell 只读解析输出：`entries=13`、`ids=Rendering,Script,Resources,Audio,Video,Physics,Animation,Particles,Triggers,Tilemap,Gui,Ai,Save`、`catalogVersion=3`。
- grep 命令确认：`OptionalIds.Count == 10` 仅在 `Program.cs:15928`；`biExcluded.Count == 9` 仅在 `Program.cs:16367`；硬编码模块数组出现在 `Program.cs:16156`、`:16323`；`StoneEngine.Video.csproj` 的引用点只有 `Player.csproj:31`、`Editor.csproj:56`、`SelfCheck.csproj:49`、`ConsoleVerify.csproj:27`、`Scaffold.csproj:22`、`VideoDemo` 脚本工程；`Editor.sln` 只有两个工程。
- 全量搜索 `InternalsVisibleTo`：`Core/UpdateContracts.cs:9-26`、`StoneEngine/AssemblyInfo.cs:21-40`、`Rendering/AssemblyInfo.cs:11-20` 均无 `StoneEngine.Skeletal`；`EngineModuleCatalog.cs` 无其他版本常量引用（除 `PlayBuildService.cs:780`、`Program.cs:16368` 读取常量）。

### 7.2 未验证（需实现/构建/运行才能定论）

- 未运行 `dotnet build`（两套 sln）、`StoneEngine.ConsoleVerify`、`EditorApp --selfcheck`、`verify-save`、`--build`，故不提供 PASS/FAIL 实测；所有「会 FAIL/CS0122」为基于源码行号的静态确定结论，建议实现 P0 后按 §4 复跑。
- 未验证 Player 动态宿主在实际 `game.json`/裁剪包中的加载路径（`EngineModuleHost.Load` 逻辑已核对但未运行）；未验证 `SceneSkeletonBinder`/渲染器实际编译依赖是否还需要其他程序集 IVT（除已列的 Core/StoneEngine/Rendering 三处外）。
- 未核对 `tools/StoneEngine.SpineImport`、渲染像素对拍、运行时骨骼数学/性能等内容（非 module-catalog 任务范围；见其他队友报告）。

### 7.3 跨域通告记录（已发）

- 已向 lead 回传阶段性结论（两次）；已向 verification 发 EM02/MB12/假宿主/verify-save 清单；向 editor-save 发 InspectorPanel/ModuleGroupOrder/Editor.sln/AssetEditorRegistry/Save 约束；向 risk-decisions 发 Save 闭包、只读预览语义、AssetKind 追加位置；向 render-assets 发 AssetDependencyGraph 裁剪缺口与 IVT；向 diagram 发 CatalogVersion/Editor.sln 事实错误。
- 收到并纳入：editor-save（Rendering IVT、Catalog 插入在 Save 前）、runtime-core（Core IVT；Animation 不能反向引用 Skeletal，状态机桥接只能经 `IAnimationClipHost`，`AnimationStateMachineComponent.cs:23` 的 `[DependsOn(typeof(Animator))]` 需处理——属 P3，由 runtime-core 继续）、diagram（SkeletonAtlas 归属冲突/图修正）、risk-decisions（采纳 D1-A/D2/D3 方向）。

---

## 8. 补记（收尾后收到 render-assets 交叉确认，已核对源码）

- **R1（渲染契约，P1 必踩坑；文档 §7.8 未写）**：`IRenderable<T>` 是**不变**泛型（`src/Engine/StoneEngine.Rendering/IRenderable.cs:10`，无 `out`），而 `RenderableComponent<SkeletalMeshRenderer>` 只实现 `IRenderable<SkeletalMeshRenderer>`（`RenderableComponent.cs:12`）；`RenderManager` 收集时判据是 `comp is not IRenderable<IRenderer>`（`RenderManager.cs:1355`）→ 直接子类化 `RenderableComponent<T>` 不会被收集（编译/注册都过但静默不上屏）。ParticleSystem 的写法是 `class ParticleSystem : RenderableComponent<ParticleRenderer>, ..., IRenderable<IRenderer>`（`Particles/ParticleSystem.cs:16`），Sprite 经 `ISpriteRenderable : IRenderable<IRenderer>`（`Rendering/Sprites/ISpriteRenderable.cs:20`）。`SkeletonRenderer` 必须同样显式实现 `IRenderable<IRenderer>`（或引入同款派生接口）。
- **R2（默认 Layer/Visible；文档 §7.8 未写）**：`RenderableComponent<T>` 构造只订阅 `EnabledChanged`，**不设** `_layer`/`_visible`（`RenderableComponent.cs:14,17,23-26`；字段默认 null/false）。`RenderManager` 收集要求 `renderable.Visible`（`:1355`），分层要求 `r.Layer != null`（`:1235-1236`）。所以 `SkeletonRenderer` 构造器必须自设 `Layer = RenderLayer.Default; Visible = true;`（对照 `Sprites/Sprite.cs:326-346`），否则不绘制。
- **R3（打包闭包补充）**：`AssetDependencyGraph` 仅按文本扩展名扫 `atlas 资产名` 不够；正确链是 `SkeletonAsset`（.skel 的 `skeleton.atlas`）→ `.skatlas` 资产名 → `SkeletonAtlas` 的页名（Content 相对去扩展名）→ `.png` Texture 资产。页 PNG 是 `.png`，既不在同目录保守闭包名单（`:56`）也不在文本扫描名单（`:73`），必须显式沿三层解析或把 `.skel/.skatlas` 及其所在目录整体纳入。
- **R4（Rendering IVT 佐证）**：`RenderManager.Renderers` 为 internal（`RenderManager.cs:196`），公共 `RenderManager.CollectionAPI.cs` 只有只读快照、无公共 AddRenderer（见 `.temp/skeletal-review/render-assets.md` §0）；`SkeletalRendererInstaller` 走 `rm.Renderers.Add` 必须 `[assembly: InternalsVisibleTo("StoneEngine.Skeletal")]`（`Rendering/AssemblyInfo.cs:11-20` 现无）。与本报告 §5-3 一致。

