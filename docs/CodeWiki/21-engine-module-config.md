# 21. 引擎功能模块接入配置与项目创建向导

本文说明「必要模块 / 可选模块」配置系统：模块清单、工程保存、脚本工程引用、
Player 动态加载、按模块裁剪构建输出，以及新建项目向导。

## 1. 模块分类

唯一清单在 `src/Engine/StoneEngine.Core/EngineModuleCatalog.cs`（`EngineModuleIds` 为稳定 ID）。

### 1.1 基础设施（不作为用户可选模块，始终存在）

`StoneEngine.Core`、`StoneEngine.Utils`、`StoneEngine`（宿主核心）、
`StoneEngine.SceneAssets`、`StoneEngine.Runtime`。编辑器另使用 `StoneEngine.ImGui`、`StoneEngine.Editor`。
这些程序集属于底座/宿主，不是功能包。

### 1.2 必要模块（3 个，锁定不可关闭）

| ID | 显示名 | 程序集 | 为什么必要 |
|---|---|---|---|
| `rendering` | 渲染 | `StoneEngine.Rendering` | 场景显示、相机、精灵/文本/画布、灯光后处理、视口预览都依赖渲染管线 |
| `script` | 脚本 | `StoneEngine.Script` | 运行时 C# 脚本编译/热重载/脚本组件 API，是玩法逻辑入口 |
| `resources` | 资源管理 | `StoneEngine.Resources` | 资源清单、按名加载、缓存和纹理/字体/音频/场景资产加载的基础 |

渲染、脚本、资源管理**始终写入工程配置、脚本引用和游戏输出**；向导与模块设置窗口用
灰置勾选 + 「必需」+ 原因展示，模型层也会强制补齐/校验，不能只靠 UI 灰置。

### 1.3 可选模块（11 个；目录版本 `CatalogVersion = 4`）

| ID | 显示名 | 程序集 | 直接依赖（自动启用） | 脚本额外程序集 |
|---|---|---|---|---|
| `audio` | 音频 | `StoneEngine.Audio` | — | — |
| `video` | 视频 | `StoneEngine.Video` | `audio` | — |
| `physics` | 物理 | `StoneEngine.Physics` | — | `Aether.Physics2D` |
| `animation` | 动画 | `StoneEngine.Animation` | — | — |
| `skeletal` | 骨骼动画 | `StoneEngine.Skeletal` | `animation` | — |
| `particles` | 粒子 | `StoneEngine.Particles` | — | — |
| `triggers` | 触发器 | `StoneEngine.Triggers` | — | — |
| `tilemap` | 瓦片地图 | `StoneEngine.Tilemap` | `physics`、`triggers` | — |
| `gui` | 界面（GUI） | `StoneEngine.GUI` | — | — |
| `ai` | 人工智能 | `StoneEngine.AI` | `tilemap`（闭包含 `physics`、`triggers`） | — |
| `save` | 存档 | `StoneEngine.Save` | `audio`、`animation`、`skeletal`、`particles`、`physics`、`tilemap`、`triggers` | — |

依赖来自模块当前真实的编译依赖（例如 Tilemap 的 `TileMapCollision2D` / `TileMapEventZone`、
Save 的各模块存档参与者）。勾选依赖方的模块会自动启用依赖；取消被依赖项会级联禁用依赖方。
`save` 的闭包较重（会带 7 个其它可选模块；其中 `skeletal` 再自带 `animation`），这是实现上的真实依赖，不是 UI 误选。

`video` 依赖 `audio`：`MediaPlayer` 通过 `AudioSystem.PlayDynamic` 把视频内音频接入现有音频声道池，
并公开与 AudioSource 同口径的 Category/Volume/Pitch/Pan/Spatialized3D 属性。其托管代码不暴露 FFmpeg 类型，
因此无需 `ScriptExtraAssemblies` 条目；原生 FFmpeg 8.1 LGPL 动态库由 NuGet `Joshooaj.FFmpeg.LGPL.win-x64`
（仅 win-x64）提供，并随启用该模块的引擎包分发（详见 [24-video-playback.md](24-video-playback.md)）。

公开 API 暴露第三方类型的模块需要在清单里声明 `ScriptExtraAssemblies`：目前 Physics 的
`RigidBody2D.BodyType` / `AetherPhysics2DExpansion` 等暴露 `Aether.Physics2D`，所以启用 Physics
时脚本 Roslyn 引用集必须同时包含 `Aether.Physics2D`，否则会出现 CS0012。脚本工程的
ProjectReference 会通过 Physics 的传递 NuGet 包得到 Aether，清单的额外程序集只用于运行时
Roslyn scope 与缺失检查。

## 2. 配置存在哪里

### 2.1 `.smgproj`

`EditorProject.EnabledModules`（`List<string>?`）保存工程级模块接入清单。
工程格式版本从 v1 升为 v2：

- 旧 v1 文件没有该字段 → `EnabledModules = null` → 兼容语义：**启用全部模块**；
- 新工程向导写入显式列表（必要 + 用户选择 + 自动依赖闭包）；
- 显式列表是唯一事实来源；保存时 `NormalizeEnabledModules()` 补齐必要模块/依赖闭包；
- 旧 v1 编辑器无法打开 v2 工程（`FormatVersion` 校验拒绝，避免静默丢模块字段）。

不要手工改脚本 csproj 来永久增删模块：它由 `.smgproj` 重新生成并会覆盖手改内容。

### 2.2 `game.json` 与 build-info

`GameProjectManifest.EnabledModules` 是构建快照：

- 显式列表 = 本次构建有效闭包（必要 + 已启用可选 + 依赖）；
- `null` = 旧产物/旧工程兼容（Player 按输出目录内已有模块全量加载）；
- Player 读取清单后动态加载启用模块 DLL，并设置 `SceneBuilder.EngineAssemblyAllowlist`，
  不让全量宿主中残留/未启用的模块被场景类型扫描偷偷加载；
- `build-info.json` 额外记录 `enabledModules`、`excludedModules`、`moduleCatalogVersion`。

## 3. 编辑器操作

### 3.1 新建项目向导

入口：启动主页「新建项目」、`Ctrl+Shift+N`、文件 → 新建 → 工程…
（`EditorApp.NewProject()` 只是请求向导，不再直接弹文件夹立即建工程）。

> **这是创建游戏项目的唯一入口**：`tools/StoneEngine.Scaffold` 已移除 `new`/`create`/`init`/`all`
> 手动创建命令（调用会给出「请通过 StoneEngine Editor 新建项目」提示并返回非 0）；
> 历史 `templates/` 下的工程仅作演示/回归（当前检出未包含），不是创建入口。原 Scaffold `new` 的
> `Directory.Build.props` 后台能力已并入创建管线（见 3.1 第 3 步；`dotnet restore` 不阻塞创建，交由 IDE/独立构建时自动还原）。

三步只允许按顺序推进；每一步校验通过才能 `下一步`：

1. **项目信息**：项目名称（合法 C# 标识符，允许中文等 Unicode 字母，不能是关键字/纯下划线/
   Windows 设备名，1..64 字符）；工程根目录（必须绝对路径；已有目录必须为空；不存在时要求最近
   存在的祖先目录存在；校验只读、不建目录）；后缀 `.smgproj` 不得已存在。可以手动输入或「浏览…」
   （WinForms `FolderBrowserDialog`，只回填路径）。
2. **引擎功能模块**：紧凑卡片网格——必要模块三张锁定卡（带「必需」徽标），11 个可选模块按 3 列展示，
   只显示名称与类别（有依赖时显示“依赖 N”）；长说明、必需原因与具体依赖只在下方信息条悬停显示。
   顶部提供「仅必要（默认）」「全部模块」预设与右对齐的“已启用 N / 14”计数；依赖自动补齐/级联关闭
   用一行绿色提示反馈。默认只启用必要模块。
3. **确认创建**：显示名称、完整路径、工程文件路径、启用模块摘要。点击「创建项目」时再次校验
   磁盘状态，通过后走原 `EditorProject.Create` → 写 `Directory.Build.props`（`ProjectBuildProps.Ensure`）→
   保存 `.smgproj` → 生成脚本工程/默认场景 → 打开工程。

取消/关闭向导不会建目录、不写工程、不关旧标签、不改最近项目。创建时会先 `ConfirmDiscardUnsavedChanges`；
取消则留在确认步。整个向导是 `EditorUi.Draw` 最前的排他独立窗口（暗底 + 居中），不是 ImGui popup。

> **2026-12-27 修复**：向导及编辑器其它 Esc 判定统一改为 `ImGui.IsKeyPressed(ImGuiKey.Escape, false)`（`repeat=false`）。
> 旧版默认 `repeat=true`：Esc 被长按/系统残留时会在重复帧再次上报 pressed，若恰好与点击「下一步 / 创建项目」同一帧，
> 会设置 `cancelRequested` 把向导关掉并弹回主页（表现为“一点创建项目就回主界面”）。正常单按 Esc 取消仍有效；
> 真实点击链路回归见 [42-editor-new-project-wizard-escape-repeat-fix.md](42-editor-new-project-wizard-escape-repeat-fix.md)。

### 3.2 已有工程的模块配置

项目 → **引擎功能模块…** 打开 `ProjectModulesDialog`。保存时：

1. 模型校验并把显式选择写回 `Project.EnabledModules`（规范化闭包）；
2. `Project.Save()`；
3. `EnsureScriptProjectFile()` 重新生成脚本工程引用；
4. `ApplyScriptModuleScope()` 更新运行时 Roslyn 引用并触发热重载。

提示：修改模块配置后需要重新构建（F5）；已生成的输出不会自动更新。旧工程 `EnabledModules=null`
在设置窗口按「全部模块」展示，保存后会写入显式全量列表。

编辑器自身始终是**全功能宿主**：它保留全部模块的编辑器面板和类型，不会因某个工程禁用
某模块而卸载编辑器程序集。模块配置用于限制脚本可访问的引擎程序集、Player 的实际加载模块
和最终游戏输出。场景里残留被禁用模块的组件/节点由构建预检报错阻止（避免 Player 静默跳过）。

## 4. 脚本项目与运行时引用

### 4.1 生成的 `CSharpProject-NET8.0/<Name>.Scripts.csproj`

`EditorApp.EnsureScriptProjectFile()` 调用 `ScriptProjectTemplateBuilder.Build(project, safeName)`，
不再硬编码 15 条引用。生成内容：

- `<DisableTransitiveProjectReferences>true</DisableTransitiveProjectReferences>`：
  SDK 默认会把引用项目的 ProjectReference 传递进来，导致禁用的可选模块仍能从脚本命名空间解析；
  开启后脚本项目只能看到显式列出的 ProjectReference（第三方 NuGet 传递包仍可传递）；
- `<StoneEngineEnabledModules>rendering;script;resources;…</StoneEngineEnabledModules>`：诊断/可读字段；
- ProjectReference = 基础六项 `StoneEngine` / `StoneEngine.Core` / `StoneEngine.Utils` /
  `StoneEngine.Rendering` / `StoneEngine.Script` / `StoneEngine.Resources` + 启用模块及其闭包
  （按 `EngineModuleCatalog.GetScriptAssemblies` 顺序）；
- 不引用 `StoneEngine.SceneAssets` / `Runtime` / `ImGui` / `Editor` / `Player` / `Packaging`。

示例：只启用必要模块时脚本项目只有基础六个引用；启用 `physics` 时新增 `StoneEngine.Physics`
（Aether.Physics2D 通过 Physics 项目的 NuGet 传递）。不启用 `animation` 时脚本里
`using StoneEngine.Animation` 或引用 `AnimationStateMachineComponent` 会在 IDE/`dotnet build` 中
CS0234/CS0246。

> `ScriptBehaviour.StateMachine` 属性已移除（它曾把 Animation 硬绑定到必要的 Script 模块）。
> 启用 Animation 时改用通用 `Get<StoneEngine.Animation.AnimationStateMachineComponent>()`。
> `ScriptEventArgumentKind` / `AnimationEvent` / `IScriptEventPayload` 已下沉到 Core，
> 仍保留 `StoneEngine.Animation` 命名空间以保持调用点兼容。

### 4.2 运行期 Roslyn scope

`ScriptReferenceScope` 由 `ScriptReferenceScope.FromEnabledModules(project.GetEnabledModules())`
（编辑器）/`manifest.EnabledModules`（Player）生成，写入 `ScriptOptions.Instance.ReferenceScope`。
`ScriptReferencePolicy.GetReferences(scope)` 与 `IsAllowed(name, scope)` 共用同一 scope：

- `StoneEngine*` 以 scope ∩ 实际发现程序集为硬上限；不能通过 `AllowedAssemblyNames` 绕过；
- scope 的额外第三方（如 `Aether.Physics2D`）放行并可解析；缺失由 `FindMissingScriptAssemblies` 报出；
- 缓存键包含 scope.Key；`BumpVersion()` 清发现缓存/引用缓存，切换工程或模块后立即生效；
- 生成 csproj、编辑器 Roslyn、构建预检、脚本包校验、Player 运行期用同一份模块解析结果。

## 5. 游戏输出如何真正不带未启用模块

### 5.1 全量宿主 + staging 裁剪

Player.csproj **仍保留全部模块的 ProjectReference**（包括 Source 解耦后的空引用），因此：
Editor 构建的 `PlayerHost/` 和 SelfContained `dotnet publish` 的原始输出包含全部模块 DLL，
可供任意模块组合选取；每次工程构建（`PlayBuildService.Build`）在 staging 中按
`manifest.EnabledModules` 过滤，只把启用的模块复制到该工程的输出：

- 删除未启用模块的 `<AssemblyName>.dll/.pdb/.xml`；
- 删除模块独占第三方：Audio → `NVorbis`；Physics → `Aether.Physics2D`（含 pdb/xml）。
  `SharpDX.*` 由 MonoGame 共享，不按模块删；
- 重写 `StoneEngine.Player.deps.json`：从 targets/libraries 中移除被排除库（先写临时文件、
  删除 staging 旧 deps 再 move，避免硬链接修改到上一次可运行输出）；
- 只在临时明文工作目录操作，失败不影响上次三包输出；旧输出 `Content/Saves` 在替换前迁移到用户存档目录；
- 过滤后的引擎文件集加密为 SEP2 引擎载荷，缓存为 `BuildCache/EnginePayloads/*.sep2`（键含模块签名），
  再追加到单文件 Launcher 存根形成 `<项目名>.exe`；不再产出 `engine.sepkg` 旧 ZIP 包。
- 资产包同样只含模块相关资源数据，`game.json.EnabledModules` 记录闭包；脚本包 scope 与模块一致。
  完整三包流程见 [22-secure-packaging.md](22-secure-packaging.md)。

### 5.2 限制与兼容

- `SingleFile=true` + 显式模块子集：无法从单文件可执行体中移除已合并的程序集，构建直接报错；
  请关闭单文件或启用全部模块。legacy `EnabledModules=null` 保持全模块旧行为。
- `GameProjectValidator` 在显式清单下检查 DLL 双向一致：启用模块的 DLL 必须存在、
  未启用模块的 DLL 必须不存在；构建时在临时工作目录校验，Player `--validate` 在 Launcher
  解包后的资产缓存上运行、以 `AppContext.BaseDirectory`（引擎缓存）为宿主根。
- BuildPreflight 对场景/组件类型所属程序集做模块映射：使用被禁用模块的组件/节点 → Error；
  脚本预检用同一 scope 编译，访问未启用模块 → CS0234/CS0246 阻挡构建。
- 构建缓存（BuildPreflight / ScriptPackages / GamePackages / EnginePayloads）包含模块签名；
  `BuildCacheSchema` 升至 3。单文件发布仍不支持显式模块子集（会报错）。
- 旧工程 `EnabledModules=null` 兼容全量：旧输出、旧自检假宿主保持原行为；新建/重新保存的工程
  写显式列表。

### 5.3 Player 动态宿主（模块生命周期）

运行时在 `StoneEngine/Modules/EngineModuleRegistry.cs` 定义 `IEngineModule`
（Id、Order、RegisterServices、OnEngineStarting、OnSceneInitialized、OnTick）。
每个可选模块在自身程序集里用 `[ModuleInitializer]` 自注册一个实现：

- Audio/Physics/Triggers/Particles/AI/Save：注册各自 `I*Initializer` 服务；Audio 安装音频按名解析器；
- Video：在 `IEngineModule.OnResourceManagerInitializing` 中登记 `VideoClipLoader` 与清单别名 `VideoClip`（须在内置清单解析前），
 并在 `OnSceneInitialized` 中按 `MediaPlayer.ClipName` 绑定视频；播放器自身随节点更新链推进，不占 `OnTick`；
- 资源管理器新增钩子 `IEngineModule.OnResourceManagerInitializing(IResourceManager)`：在登记内置加载器之后、应用默认
  `assets.json` 之前触发，供后续可选模块登记自己的加载器/清单别名；
- Animation/AI/Tilemap/Triggers：`OnSceneInitialized` 调用已迁回各自模块的 Scene binder；
- Particles：程序集加载时注册粒子场景序列化转换器；
- GUI：Presentation Sync、`--no-ui`、`--gui-resize-test`、probe 的 GUI 段与 `GuiEventBridge`。

Player 启动时 `EngineModuleHost.Load(manifest)` 依据 `game.json.EnabledModules` 从
`AppContext.BaseDirectory` 动态加载启用模块 DLL，随后 `RegisterServices` → `OnEngineStarting` →
`OnSceneInitialized` → 每帧 `OnTick`。未知/空/重复 ID、启用模块 DLL 缺失、未注册/加载失败 = 致命错误；
未启用但已加载/注册的模块会被检测为隔离失败。legacy null 加载全部已有模块以兼容旧输出。
SceneBuilder 用 `EngineAssemblyAllowlist` 防止全量宿主目录中未启用 DLL 被类型扫描加载。

场景资产里的可选绑定已去耦合：SceneAssets 仅引用基础 + Rendering + Script；Animation/AI/Tilemap/
Triggers binders 迁到各自模块（保留原 `StoneEngine.SceneAssets` namespace 以兼容调用点）。
物理开关改走 `IPhysicsControllerInitializer.SetScenePhysicsEnabled(bool)` 默认接口方法。
GUI 事件桥迁到 GUI 模块并保留公共 API。

## 6. 维护者检查清单（新增/调整模块）

1. 在 `EngineModuleCatalog` 增加/修改 `EngineModuleDefinition`（ID、程序集、显示名、说明、分类、
   必要/可选、依赖、脚本额外第三方）；必要时递增 `CatalogVersion`。
2. 模块程序集内新增 `IEngineModule` 实现并用 `[ModuleInitializer]` 注册；把该模块的
   Scene 绑定/服务注册/每帧钩子放进对应生命周期方法。
   需要资源加载器/清单别名的模块实现 `OnResourceManagerInitializing` 并在那里登记。
3. 确认可选模块不被基础/必要程序集静态引用：不要给 SceneAssets/Runtime/Script 加可选模块 ProjectReference
   （必要模块只能依赖基础设施与必要的其它模块；依赖可选模块的用例应迁到模块侧 hook/反射）。
4. 如果模块公开暴露第三方类型，把程序集名加入 `ScriptExtraAssemblies`，并验证脚本工程 IDE 与
   Roslyn scope 同源（Aether 就是靠这一条）。
5. 更新 `ScriptProjectTemplateBuilder` 的测试期望、`ConsoleVerify` 的 EM 测试与模块矩阵测试。
6. 更新本文档、README 与 CHANGELOG。
