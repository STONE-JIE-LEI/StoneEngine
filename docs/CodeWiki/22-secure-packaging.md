# 22. 受保护三包发布架构（游戏资产包 / 脚本包 / 引擎包）

> 状态：**已实现（2026-12-17 安全三包改造）**。第 1–3 节为设计与安全边界，第 4 节起保留调研记录与原始分阶段方案；实际落地与草稿的差异见下方「实施结果」。核心代码：`StoneEngine.Packaging/SecurePackages.cs`、`StoneEngine.Editor/Play/PlayBuildService.Secure.cs`、`StoneEngine.Launcher/Program.cs`、`StoneEngine.Player/Program.cs`。
>
> **实施结果与草稿差异（以此为准）**：
> - 输出：`<SafeName>.exe`（单文件 Launcher 存根 + SEP2 引擎载荷 + SEFX footer）、`<SafeName>.gpkg`（SEP2 资产包）、`<SafeName>.spak`（脚本包）；最终目录恰 3 个文件，无 `Content/Scenes/Scripts` 明文。
> - 密钥：引擎载荷直接用平台密钥 **K0**（不另设 K_engine）；每次构建随机 **K_game**，用 K0 包装在 `.gpkg` header，同一 K_game 也用于 `.spak`；Launcher 经环境变量 `STONE_SCRIPT_PACKAGE_KEY_RUNTIME` 传给 Player（不再编译 `STONE_SCRIPT_PACKAGE_KEY`）。
> - 运行期：Launcher 解密到受控缓存（`%LOCALAPPDATA%\StoneEngine\Packages`），Player 按现有文件读取；存档与日志在 `%LOCALAPPDATA%\StoneEngine\Games\<Name>\{Saves,Logs}`（`--save-root/--log-dir`）；脚本仍只在内存解密。VFS 未实现（Phase 4 选项）。
> - 缓存：`EnginePayloads/.sep2`、`GamePackages/.gpkg`、`ScriptPackages/.spak`，输出目录使用三包缓存复用；旧明文输出与旧 `.sepkg/.segpkg` 仅只读兼容。
> - UI：`运行设置` 不再提供明文脚本/普通文件夹/旧包分发选项，固定安全三包；`SelfContained`/`SingleFile`/`PruneUnusedAssets`/`PackageAsZip` 保留。旧 `BuildProfile` 的 `ScriptMode/Distribution` 字段仍可读但被忽略。
> - 未实施（后续）：CI 注入更强 K0、包签名、VFS 运行期零明文、旧明文输出自动迁移（除 Saves 外）等；详见第 7 节后的原始阶段计划与测试清单。
>
> 范围：`StoneEngine.Packaging`、`StoneEngine.Launcher`、`StoneEngine.Script/Packaging`、`StoneEngine.Player`、`StoneEngine.Editor/Play`、`StoneEngine.Runtime`、`StoneEngine.Resources` 及所有运行期读盘入口。
>
> 结论先行：**推荐“引擎包即自解压启动器 exe（`<Game>.exe`）+ 游戏资产包 `<Game>.gpkg` + 脚本包 `<Game>.spak`”三个文件；由启动器持有平台密钥，解包引擎与游戏资产到受控缓存，脚本包保持内存解密；Player 从缓存根读取游戏数据，密钥经启动器传给 Player。** 若一期不想做自解压 exe，可先产出“单文件 Launcher + `engine.epkg` + `.gpkg` + `.spak`”过渡（文件数 > 3，但游戏中无明文资产/脚本）。

---

## 1. 目标、非目标与威胁模型

### 1.1 用户目标

1. **全部游戏资产与引擎资产**（`Content/**`、`Scenes/**`、引擎运行时文件）获得与现有脚本包 `*.spak` 同级的包加密保护；构建发布不再在输出目录创建 `Content/`、`Scenes/`、`Scripts/` 明文目录。
2. 构建发布只输出三类受保护产物：**一个游戏资产包、一个脚本包、一个引擎包**；不再允许“明文脚本 + 暴露资产”的构建/发布配置。
3. 游戏必须仍可直接启动；F5/调试、自包含、单文件、模块裁剪、增量缓存、存档、校验器、脚本编译 scope 等既有能力要明确适配或给出边界。

### 1.2 推荐目标的“三个文件”

目标输出目录（最终产物目录）只含三个文件：

```
Builds/<Config>/<SafeName>/
├─ <SafeName>.exe      # 引擎包 + 启动入口（自解压：单文件 Launcher 存根 + 加密的引擎载荷）
├─ <SafeName>.gpkg     # 游戏资产包（加密；Content/** + Scenes/** + game.json + build-info + game.ico）
└─ <SafeName>.spak     # 脚本包（加密；仅脚本源，沿用现有 .spak 容器）
```

- 不再有 `Content/`、`Scenes/`、`Scripts/`、`game.json`、`build-info.json`、`game.ico`、`StoneEngine.Player.exe`、`StoneEngine.Player.deps.json`、`*.log`、`Saves/`。
- `<SafeName>.exe` 是唯一入口：双击可运行；它同时承担“引擎包”的角色（其后附加加密引擎载荷）。
- **如果必须严格字面“只有三个包文件且文件名都是 .pkg 类”**：可把 `<SafeName>.exe` 改名为 `engine` 类包并接受“无法双击、需要单独 Launcher”的矛盾；Windows 上必须有可执行入口，因此推荐将引擎包做成 exe（见 §4.5）。这是客户端加密/自解压不可避免的产品形态选择。
- 过渡期（Phase 1）可退回为：`StoneEngine.Launcher.exe`（或 LauncherHost 目录）+ `engine.epkg` + `<SafeName>.gpkg` + `<SafeName>.spak`。此时“三包”是 payload 包，Launcher 是引导壳；若验收严格按目录文件数，则必须做自解压引擎包。

### 1.3 非目标 / 安全边界（必须如实写明）

- **客户端密钥最终可在运行进程中还原**：与现有 `ScriptPackageCrypto` 相同，只能防“发布物被随手解压/用记事本或 IDE 阅读源码/直接拷贝资产”，不能防内存 dump、调试器、反编译、改机。静态嵌入的 Launcher 平台密钥尤其如此；文档/UI 不得宣称“不可破解”。
- **引擎必须落盘才能执行**：Windows 无法可靠地从内存直接运行完整的 .NET/MonoGame/WinForms/原生依赖组成的 Player；引擎包解密后必然在受控缓存目录落地明文引擎文件。
- 游戏资产若采用“解密到缓存”方案，缓存中会有明文（不是发布目录）；若要求运行期也绝不落盘明文，需要 VFS 方案（§5.1 选项 A），成本显著更高，作为后续阶段。
- 编辑器工程目录（`Data/Content`、`Data/Scenes`、`CSharpProject-NET8.0/Scripts`）是作者工作区，必须保持明文；F6 视口内预览不受影响。目标是**构建发布输出**与“分发给玩家的产物”。

---

## 2. 现状盘点

### 2.1 当前构建/分发链路

| 环节 | 现状 | 关键位置 |
|---|---|---|
| 通用包 | `PackageArchive` 是**明文 ZIP**（`package.json` + 文件），`PackageKind.Engine/Game`，`Verify` 校验扩展名/种类，`Extract` 做 zip-slip 防护 | `src/Engine/StoneEngine.Packaging/PackageArchive.cs`（Create 64-108、Verify 126-139、Extract 145-182） |
| 脚本包 | `.spak` 自定义二进制容器：Magic `SPK1`、Version 1、KdfId=0、每条 `PlainLen/Nonce/Cipher/Tag`；**每条 AES-256-GCM**，路径与源码一并加密；密钥为构建期随机 32 字节，通过生成的 `ScriptPackageKey.g.cs` 经 `STONE_SCRIPT_PACKAGE_KEY` 编入 Player（`ScriptPackageKeyLocator` 反射读取） | `ScriptPackageFormat.cs:16-29`、`ScriptPackageCrypto.cs:17-94`、`ScriptPackageBuilder.cs:72-128`、`ScriptPackageReader.cs:20-95`、`ScriptPackageKeyLocator.cs:27-65`、`PlayBuildService.cs:744-808`、`RunSelfContainedPublish` 的 `-p:STONE_SCRIPT_PACKAGE_KEY`（约 865-930） |
| 脚本加密前提 | `BuildProfile.ScriptMode=EncryptedPackage` 当前**必须同时 `SelfContained=true`**（否则 ValidateRequest 报错，`PlayBuildService.cs:376-377`） | `BuildProfile.cs:6-13`、`PlayBuildService.cs:376` |
| 常规 F5 | 把全量 `PlayerHost` 复制到 staging；复制 `Content/`、`Scenes/`、`Scripts/` 明文；写 `game.json`/`build-info`；模块裁剪在 staging；校验后原子替换 | `PlayBuildService.cs:40-358`（宿主 149-174、内容 176-220、清单 236-248、校验 251-258、替换 270-285） |
| SelfContained | `dotnet publish Player.csproj` 全量宿主 → `PlayerPublish` 缓存 → 硬链接 staging；脚本密钥源参与编译；再模块裁剪 | `PlayBuildService.cs:810-930` |
| 明文脚本包分发 | 加密模式下 `Scripts/scripts.spak` 被写入 staging，`CreateDistributionPackages` 把它随 `Content/Scenes` 一起塞进游戏 `.segpkg`；资产仍明文 | `PlayBuildService.cs:176-220`、`932-1019` |
| 旧 EngineGamePackages | 在 `finalDir-packages/` 产出 LauncherHost + `engine.sepkg` + `<Game>.segpkg`（明文 ZIP）；engine 包源已改为过滤后的 finalDir（task-9）；game 包不含 DLL、不含 Saves | `PlayBuildService.cs:932-1019`、`IsGameDataRelativePath` 1038-1047 |
| Launcher | 读取 `--engine`/`--game`，`PackageArchive.Verify`，按包 SHA256 隔离解压 engine 到缓存、按游戏名解压 game 到缓存并保留旧 `Content/Saves`；用 `--manifest <game>/game.json` 启动 Player；`--validate/--smoke/--input-probe` 透传；不读取/传递脚本密钥 | `StoneEngine.Launcher/Program.cs:38-131`、`EnsureExtracted` 134-187 |
| Player | `Program` 默认从 `AppContext.BaseDirectory/game.json` 读清单；`outputRoot=manifest 所在目录` 作为 `RunningDirectory`；`--validate` 走 `GameProjectValidator.Validate(outputRoot, manifestPath, AppContext.BaseDirectory)`；`SceneProjectGame` 从 `RunningDirectory/Content` 读 assets.json、shader 搜索根、后处理、关卡槽；脚本路径 = `RunningDirectory/Scripts` 或 `RunningDirectory/<ScriptPackageFile>`；`ScriptManager` 支持 `.spak` 内存解密 | `Player/Program.cs:107-195`、`SceneProjectGame.cs:79-101,388-500,512-542,597-637`、`ScriptManager.cs:200-325` |
| 校验器 | 文件级：宿主文件/模块 DLL、`game.json`、Content、Scenes、assets.json、`.fx/.mgfxo`、Scripts；无包级校验；`hostDirectory` 可选参数已加 | `GameProjectValidator.cs:41-128,187-250` |
| F5 启动 | Editor 直接启动 `PlayBuildResult.ExecutablePath`（当前是输出根 `StoneEngine.Player.exe`），工作目录=输出根；不识别 Launcher | `EditorApp.PlayOps.cs:868-924` |
| 无头/验证 | `HeadlessBuild` 调用同一 `PlayBuildService` 并打印输出目录；`verify-all.ps1` 在 `Builds/<Config>` 下递归找 `StoneEngine.Player.exe`，以该目录的 `player.log` 为证据 | `HeadlessBuild.cs:112-146`、`tools/verify-all.ps1:152-221` |
| 现有测试耦合 | `ConsoleVerify` 的 `PLAYBUILD`/`EM`/`MB` 大量断言 `outputDir/Content/assets.json`、`Scenes/...`、`Scripts/...` 明文存在；自检大多直接用工程目录（作者区） | `tools/StoneEngine.ConsoleVerify/Program.cs:7875-8215`、EM/MB 区；`EditorApp.*SelfCheck.cs` |

**结论**：现有体系只有“脚本可以加密（且必须自包含、密钥编入 Player）”；资产、场景、引擎都是明文；`.spak` 在分发路径里也仍是“脚本包 + 明文游戏数据”混装。需要新增资产包/引擎包加密与统一启动入口。

### 2.2 运行期读盘入口盘点（决定 VFS 成本）

按当前 11 个可选模块（目录版本 4，含骨骼动画）+ 基础设施 + Player 的实际直接读盘位置归类：

1. **清单与配置**
   - `ResourceManager.TryLoadDefaultManifest` 读 `<RunningDirectory>/Content/assets.json`（`ResourceManager.cs:83-99`）；`BuildContext` 的 `BaseDirectory = RunningDirectory/Content`（429-440）。
   - `SceneProjectGame.ConfigureResourceManifest` 再读一遍 `Content/assets.json`（`SceneProjectGame.cs:512-542`）。
   - `GameProjectManifest.Load`（`GameProjectManifest.cs:151-160`）读 `game.json`；`ResolveEntryScenePath` 用 `root + EntryScene` 拼绝对路径并做根目录越界校验（122-...）。
   - `EngineSettings`/`PostProcessing`/`Rendering` 数据都在 `game.json`；后处理 `.ppef` 由 `PostProcessingSettingsApplier.Apply(..., contentRoot)` 读（`SceneProjectGame.cs:403-414`）。
2. **场景图 / 模板 / 关卡槽**
   - `SceneDocumentGraphLoader.LoadFromFile`/`TryLoad` 直接 `File.ReadAllText` 入口/子场景路径（`SceneDocumentGraphLoader.cs:45-67,203-223`）；子场景路径由 `ResolveReferencePath` 基于父场景绝对路径解析（190-201）。
   - `SceneAssetSerializer.LoadFromFile/SaveToFile` 文件读写（`SceneAssetSerializer.cs:116-...`）。
   - `FileNodeTemplateSource`（编辑器）与 `ResourceNodeTemplateSource`（Player，走 `IResourceManager.Load<string>`）两套模板源（`INodeTemplateSource.cs:33-150`）；`NodeTemplateAsset` 另有文件读（`NodeTemplateAsset.cs:87`）。
   - 关卡槽：`LevelCatalogAsset.LoadFromFile`（`LevelCatalog.cs:75`）、`SceneDirector` `File.Exists/ReadAllText`（`SceneDirector.cs:167,218,271`）；Player 的 `MountLevelSlotIfConfigured` **错误地使用 `AppContext.BaseDirectory/Content`**（`SceneProjectGame.cs:597-637`），与 `RunningDirectory` 可能分离——改造时必须统一到数据根。
3. **统一资源加载器与原始字节**
   - `ResourceHelper.LoadBytes`：`File.ReadAllBytes` 或 `res:` 嵌入资源（`StoneEngine/ResourceHelper.cs:23-57`）；`ResourceContext` 携带 `Uri/BaseDirectory/ResAssembly`（`Core/ResourceContext.cs`）。
   - 内置加载器：`Texture2DLoader`（ResourceHelper）、`EffectLoader`、`FxEffectLoader`（`.fx` → `.mgfxo`，直接 `File.Exists/ReadAllBytes/GetLastWriteTimeUtc`，Debug 下还调用 mgfxc 写盘，`FxEffectLoader.cs:43-67,90-148`）、`ByteArrayLoader`、`StringLoader`、`JsonLoader`、`AtlasLoader`。
4. **着色器 / 后处理 / 字体 / 文本**
   - `PlayShaderCompiler.CompileAll` 在构建期把 staging `Content/**/*.fx` 编译成 `.mgfxo`（`PlayShaderCompiler.cs:21-97`）；`ShaderLibrary.SetSearchRoots(RunningDirectory/Content)`、`Shader` 直接读 `.mgfxo`（`Shader.cs:120-122`、`ShaderLibrary.cs:110-125`）。
   - `PpefAsset.LoadFromFile`（`Rendering/PostProcessing/PpefAsset.cs:109-116`）。
   - `FontLoader` 读 TTF（`Rendering/Text/FontLoader.cs:106-109`）；`MsdfFont` 读 JSON+纹理（`MsdfFont.cs:118-149`）。
   - `PooledNode2D` 直接 `File.Exists/OpenRead` 纹理回退（`Rendering/Nodes/PooledNode2D.cs:258-269`）。
5. **音频**
   - `AudioEngineModule.ConfigureAudioClipResolver` 读 `Content/assets.json`，把 name 映射到**绝对文件路径**，`AudioSource.ClipUriResolver` 返回路径（`EngineModule.Audio.cs:53-90`）；`AudioFormatLoader`/`WavLoader`/`Mp3Loader` 用 `File.OpenRead(path)`（`WavLoader.cs:26`、`Mp3Loader.cs:37`）；OGG 走 NVorbis。
6. **各可选模块直接读文件**
   - 动画：`AnimationClipJson.cs:24`、`AnimClipDefinition.cs:345`、`SepaAtlas.cs:125`、`StateMachineAssetIO.cs:206-211`。
   - AI：`NavGridAssetIO.cs:354-359`、`AIStateMachineAssetIO.cs:605-610`。
   - GUI：`GuiTreeAsset.cs:468-473`、`UITheme.cs:219-222`、`PictureBox.cs:230`。
   - 粒子：`ParticlePreset.cs:188-193`。
   - 瓦片地图：`Setmx`/bundle 读取；`ChunkManager` 的**存档覆盖块**读写 `File.Exists/ReadAllBytes/GetFiles`（`ChunkManager.cs:334,525-527,877`）。
   - 存档：`SaveSystem` 默认 `_saveRoot = <RunningDirectory>/Content/Saves`（`SaveSystem.cs:97,104-110,168-173`）；`SaveSlotManager` 读写槽位元数据/缩略图/目录（`SaveSlotManager.cs:34-126`）；`SaveFileReader` 用 FileStream（`SaveFileReader.cs:122-135`）。
7. **引擎/模块装配（与游戏资产根分离）**
   - `EngineModuleHost.Load` 从 `AppContext.BaseDirectory` 加载可选模块 DLL（`Player/EngineModuleHost.cs:110`）；`SceneComponentRegistry.ScanEngineAssemblies`/`SceneBuilder.EnsureEngineAssembliesLoaded` 扫描 `AppContext.BaseDirectory/StoneEngine*.dll`；`ScriptReferencePolicy.DiscoverEngineAssemblies` 同样从 `AppContext.BaseDirectory` 发现引擎 DLL（`ScriptReferencePolicy.cs:141-147`）。
   - 这些路径指向**引擎缓存目录**（Player.exe 所在），不是游戏数据根；资产缓存与引擎缓存分离是自然的，不能混为一谈。
8. **脚本**
   - `ScriptManager`：包模式 `TryLoadPackage` → `ScriptPackageLocator.TryGetPackage` → `ScriptPackageKeyLocator.TryGetKey` → `ScriptPackageReader.TryRead`，全程内存（`ScriptManager.cs:250-270`）；`ScriptOptions.PackageKeyOverride` 优先于反射内置 key（`ScriptPackageKeyLocator.cs:29-35`）；明文模式读 `ScriptDirectory/**/*.cs`（`ScriptManager.cs:501-509`）。
   - `SceneProjectGame` 设置 `ScriptOptions.ScriptDirectory=RunningDirectory/Scripts`，`EncryptedPackage` 时 `ScriptPackagePath=RunningDirectory/<manifest.ScriptPackageFile>`（`SceneProjectGame.cs:82-101`）。
   - `ScriptReferencePolicy` 在 `AppContext.BaseDirectory` 找引擎程序集/额外 Aether（`ScriptReferencePolicy.cs`）；与资产根无关。
9. **Player 输入/图标/日志**
   - `Program`：`--input-script` 读外部 JSON（开发测试工具，见 `Program.cs:109-128`）；`PlayerLog.Initialize(outputRoot)` 写 `<manifest 目录>/player.log`（107-108；`PlayerLog.cs` 的 `STONE_PLAYER_LOG` 环境变量可覆盖路径，但 Program 当前无条件 `Initialize(outputRoot)` 覆盖）；`--validate` 写 `validation.log` 到 outputRoot（139-147）。
   - `ApplyWindowIcon`：`LoadImage(... LR_LOADFROMFILE)` 需要 `game.ico` 的**真实文件路径**（`SceneProjectGame.cs:544-559`）。

**成本结论**：要做“绝不落盘明文”的 VFS，需要改上述约 20+ 个模块的读文件方式，还必须处理 `File.OpenRead` 的音频解码器、`LoadImage` 图标、`SoundEffect.FromStream`/Content.Load、外部 mgfxc、`SceneDirector` 路径等；风险高。**v1 推荐“Launcher 解密到受控缓存，现有文件读取逻辑基本保持”**。

### 2.3 测试与工具对当前输出的耦合

- `ConsoleVerify` 的 `PLAYBUILD` 夹具仍把假宿主的 `Content/assets.json`、`Scenes/Main.scene.json`、`Scripts/Player.cs` 当作输出断言（`tools/StoneEngine.ConsoleVerify/Program.cs:7966-8000`、`8155-8165`）；`MB` 系列也断言输出明文文件存在。
- `verify-all.ps1` 在 `Builds/<Config>` 递归找 `StoneEngine.Player.exe`、读取同目录 `player.log`，并直接以 `--smoke=40 --shot=...` 等参数调用 Player（`tools/verify-all.ps1:152-221`）。
- Editor F5：`PlayOps` 直接启动 `result.ExecutablePath`，并传入输出目录作为工作目录，不经过 Launcher（`EditorApp.PlayOps.cs:868-924`）。
- Editor 自检大多直接操作项目 `Data/Content`、`Data/Scenes`、`CSharpProject-NET8.0/Scripts`，并大量使用 `PlayBuildRequest` 做预检（不产出包）；这些是作者区/预检，不应被加密改造破坏。
- 结论：切换到安全包输出必须同步更新 `PlayOps`、`HeadlessBuild` 输出语义、`verify-all.ps1` 与 `ConsoleVerify` 的构建断言；**不能只改 PlayBuildService 而不管这些消费方**。过渡期建议保留一个隐藏的 legacy 明文测试模式，避免一次性迁移所有夹具。

---

## 3. 推荐目标架构（TL;DR）

```
┌──────────────────────── 输出目录（只有 3 个文件）────────────────────────┐
│  <SafeName>.exe      引擎包 + Launcher（单文件存根 + 追加的加密引擎载荷） │
│  <SafeName>.gpkg     游戏资产包（加密；Content/Scenes/game.json/build-info）│
│  <SafeName>.spak     脚本包（加密；沿用现有 .spak，单独文件）              │
└────────────────────────────────────────────────────────────────────────────┘
          │ 双击/启动
          ▼
   <SafeName>.exe（Launcher 存根）
     1) 读自身末尾 footer → 用平台密钥 K0 解包 K_engine → 解密引擎载荷
        → 原子解到 %LOCALAPPDATA%\StoneEngine\Packages\engine\<name>-<ver>-<hash16>\
     2) 读 .gpkg 头 → K0 解包 K_assets / K_scripts
        → 解密资产包到 %LOCALAPPDATA%\StoneEngine\Packages\games\<name>\assets-<hash16>\
        → 把 .spak 原样复制到资产缓存（仍是密文）或后续改传参
     3) 迁移/定位存档根 %LOCALAPPDATA%\StoneEngine\Games\<name>\Saves\（用户数据）
     4) 启动引擎缓存里的 StoneEngine.Player.exe：
        --manifest <assets>/game.json
        --log-dir  <userData>/Logs
        --save-root <userData>/Saves
        环境变量：STONE_SCRIPT_PACKAGE_KEY_RUNTIME=<K_scripts>
        （同时透传 --validate/--smoke/--shot/--probe/--gui-resize-test 等）
          ▼
   Player（从引擎缓存运行；AppContext.BaseDirectory=引擎缓存）
      - RunningDirectory = 资产缓存（含 Content/、Scenes/、game.json、game.ico、assets.json）
      - 脚本：manifest.ScriptMode=EncryptedPackage；走现有 .spak 内存解密；
        ScriptOptions.PackageKeyOverride 由环境变量设置（ScriptPackageKeyLocator 首选 override）
      - 所有游戏资产读取走现有文件路径（都在资产缓存内）；引擎程序集仍在 AppContext.BaseDirectory
      - 存档/日志在 userData 根，不在资产缓存/输出目录
```

- **引擎包 = 启动器 exe + 加密引擎载荷**：在物理上满足“只输出三个包”；`<SafeName>.exe` 就是引擎包，也是唯一启动入口。
- **Launcher 统一负责三包的密钥解包与缓存**（引擎 + 游戏资产；脚本复制 + 密钥传递），Player 不需要平台密钥；Player 改动集中在“运行时路径/密钥注入/存档日志覆盖/关卡槽路径修正”。
- **游戏资产解密到受控缓存**（非输出目录）；脚本保持内存解密；引擎必然落盘到缓存。
- **发布输出无明文** `Content/Scenes/Scripts`；缓存明文只在用户本机运行期存在（风险与缓解见 §5）。
- 过渡期可先做外置 `engine.epkg` + 单文件 Launcher（多于 3 文件）；Phase 2/3 再做自解压引擎包，达到严格 3 文件。

---

## 4. 三包格式与密钥

### 4.1 推荐扩展名与格式族

| 产物 | 推荐文件名 | 格式 | 说明 |
|---|---|---|---|
| 引擎包 + 启动器 | `<SafeName>.exe` | 单文件 Launcher（PE）+ 追加的 `SEP2` 加密载荷 + 尾部 footer | 目标严格三文件形态；也承担引擎包角色 |
| 引擎包（过渡） | `engine.epkg` | 新安全容器（`SEP2`，kind=Engine） | Phase 1 与独立 Launcher 配合；非严格 3 文件 |
| 游戏资产包 | `<SafeName>.gpkg` | 新安全容器（`SEP2`，kind=GameAssets） | 取代旧明文 `.segpkg`（`PackageKind.Game` ZIP） |
| 脚本包 | `<SafeName>.spak` | **沿用现有 SPK1 容器**（AES-GCM，逐条） | 不把脚本混入游戏包；密钥改由 Launcher 运行时注入（§4.4） |

- **不推荐继续用 `.sepkg/.segpkg` 承载新加密格式**：旧文件是明文 ZIP，扩展名相同会让“旧 Launcher/解压工具”误读且难区分版本；新格式用新扩展名；旧 `.sepkg/.segpkg` 保留**只读兼容**（新 Launcher 仍能识别旧 ZIP 包，走 legacy 流程）。
- 若团队坚持沿用旧扩展名，则必须在文件头用 magic 区分“旧 ZIP（`PK`）vs 新加密容器（`SEP2`）”，并拒绝旧 Launcher 打开新包（版本升级提示）；迁移成本更高。
- 脚本包继续保持 `.spak` 与现有 `ScriptPackageReader/Builder`，不改脚本格式即可先落地；后续可做 `.spak` v2 把 wrapped key 放进脚本包头（自包含），非 Phase 1 必需。

### 4.2 包的包含内容（清单）

**`<SafeName>.gpkg`（游戏资产包）**

| 条目（逻辑路径） | 说明 |
|---|---|
| `game.json` | 有效 `GameProjectManifest`：`EntryScene`、`Window`、`EngineSettings`、`Rendering`、`PostProcessing`、`EnabledModules`、`ScriptMode="EncryptedPackage"`、`ScriptPackageFile`（见下）、`IconFile="game.ico"`；**不再含源工程绝对路径**（`SourceProject` 在发布包中清空/仅记工程名；诊断用 `build-info`） |
| `build-info.json` | 版本/产品名/模块清单/构建时间/包格式版本；不含本机路径 |
| `game.ico` | 应用图标（若配置；否则无） |
| `Content/**` | 全部引用的资产（或按 `PruneUnusedAssets` 裁剪后的闭包）：`assets.json`、纹理、字体、音频、动画、状态机、瓦片地图、GUI、模板 `.sntpl`、关卡目录 `.lvlset`、着色器 `.fx`+预编译 `.mgfxo`、`.ppef`、MSDF、`EngineContent/**` 等 |
| `Scenes/**` | 入口/子场景/关卡候选场景 `.scene.json`（以及关卡槽引用的场景） |
| **不含** `Scripts/**` | 脚本只进 `.spak` |
| **不含** `Content/Saves/**`、`Saves/**` | 存档是用户数据，运行时写到 userData；绝不进包 |
| **不含** `.fx` 源？ | 见 §6.4：MVP 可保留 `.fx`（加密）与 `.mgfxo` 一起；Release 可选只留 `.mgfxo` 并让加载器 fallback；不在资产包里留可读源码不是硬要求（整个包已加密） |

`game.json.ScriptPackageFile` 建议固定为 `scripts.spak`（或 `<SafeName>.spak`）：Launcher 把外部 `.spak` **原样（仍密文）复制到资产缓存根**，与 manifest 对齐；这样现有 Player 的 `Path.Combine(RunningDirectory, manifest.ScriptPackageFile)` 与校验器的脚本包检查不必大改。后续也可改成 Player `--script-package` 外部路径参数（更干净，但多一点改动）。

**`<SafeName>.spak`（脚本包）**

- 沿用现有 `.spak`（SPK1 v1）：只含脚本源（虚拟路径+文本，逐条 AES-GCM）；**不含资产/引擎**；空脚本目录也必须产出合法空包（当前 `ScriptPackageBuilder.TryBuild` 空目录返回 `package=null`，PlayBuildService 会写 0 字节文件，Reader 会报魔数错——安全模式下必须修正为“有效头部 + EntryCount=0”的包，或明确“无脚本时不产出包”并由 manifest 标记，二者择一，推荐合法空包）。
- 不打包 `Scripts/scripts.spak` 到 `Assets` 包；脚本独立成第三包。

**`<SafeName>.exe` / `engine.epkg`（引擎包）**

- 内容来自 task-9 已裁剪的 `finalDir` **引擎文件集**（`CopyEngineFilesOnly` 排除游戏数据）：`StoneEngine.Player.exe/.dll/.deps.json/.runtimeconfig.json`、基础设施/启用模块的 `StoneEngine.*.dll`、第三方运行库（MonoGame/SharpDX/FontStashSharp/Roslyn/NVorbis/Aether 等）、native `runtimes/**`、以及 self-contained 时的 .NET 运行时文件。
- **不包含** `game.json`、`build-info.json`、`game.ico`、`Content/**`、`Scenes/**`、`Scripts/**`、`Saves/**`、`player.log`。
- 构建工具 `StoneEngineBuildTools/mgfxc`：**Release 不放入引擎包**（Shader 全部在构建期预编译；运行时不需要 mgfxc）。F5/Debug 若仍允许运行时 `.fx` 回退编译，可将 BuildTools 作为 Debug 专用条目或要求全部预编译（推荐后者；见 §6.4）。
- 模块裁剪（task-9）继续在明文 staging 上完成后再加密；`manifest.EnabledModules` 与引擎包内 DLL 集一致性由构建校验保证。
- 引擎包的密钥不放进游戏资产包；由 Launcher 从自身 footer/engine 包头解包（§4.4）。

### 4.3 安全容器格式（`SEP2` 建议）

新 `StoneEngine.Packaging` 中的 `SecurePackageFormat`/`SecurePackageArchive`（名字可调）建议：

```
Header（明文，定长 + 可扩展）:
  Magic[4] = "SEP2"
  FormatVersion(1) = 1
  Kind(1)        : Engine=1, GameAssets=2
  Flags(1)       : 位0=Deflate压缩、位1=带KeyEnvelope…
  KdfId(1)       : 1=PlatformKeyWrappedDEK
  PackageId[16]  : 构建期随机 GUID
  PackageVersion(4/8) / CreatedUtc(8)
  KeyEnvelope(s) : 每个 key 一个 AES-GCM 加密封装（nonce12+cipher32+tag16），
                   AAD = "SEP2|kind|PackageId"；GameAssets 携带 K_assets，另携带 K_scripts（供 Launcher 传给 Player）；
                   Engine 载荷携带 K_engine（由 SFX footer/头部定位）
  IndexOffset(8), IndexLength(8), IndexNonce(12), IndexTag(16)（索引加密参数）
Body: 顺序密文条目（偏移由索引给出）
Tail: 加密索引（AES-GCM）：条目列表
      { path, offset, storedLength, plainLength, compression, nonce(12), tag(16), sha256? }
```

- **AES-256-GCM**（与脚本一致），每 entry 随机 12B nonce；条目密文 = 压缩后的明文加密；GCM tag 16B；AAD 绑定 `PackageId + Kind + 路径`，防止跨包/换名重放。索引本身也加密并认证，故**路径/文件清单/源码/资产名在包内均不可读**；明文只留最小 header（魔法/版本/种类/包名/版本/包 ID，用于 Launcher 路由和诊断）。
- 每个 entry 独立可随机解密：Launcher 只按索引解出需要的文件（也可全量解到缓存），无需整包进内存；大引擎包 ~200MB+ 时避免一次性解密/解压全部内存。若首版简化，允许把整包条目按顺序流式解密到缓存；索引可放尾部。
- 压缩：`Deflate`（可关闭）；DLL/已压缩资源可 `compression=none`。是否压缩由构建器按扩展/压缩后大小选择。
- 完整性：每 entry GCM tag + 索引 GCM tag；索引中可存每个 entry 明文的 SHA-256（防解密后缓存被替换；缓存校验也能用）与包级“所有 entry 根哈希”，存入 manifest/包 header 以便快速校验与缓存键。
- 代码入口建议：
  - `SecurePackageWriter.CreateFromDirectory(string sourceDir, string outputPath, SecurePackageKind kind, SecurePackageOptions options)`：扫描目录、生成索引、随机 nonce/DEK、写 header/entries/index、返回 `SecurePackageInfo { PackageId, PayloadHash, KeyEnvelopes, EntryCount,... }`。
  - `SecurePackageReader.Open(string path)` → header/index（需 K_assets 或 K_engine 解开对应索引）→ `ExtractTo(destination, predicate?, progress?)`；`ReadEntry(path)`。
  - `PlatformKey.TryUnwrapKey(envelope, aad, out key)` / `WrapDataKey(kind, packageId, dataKey)`。
  - 旧 `PackageArchive` 保持现签名，供 legacy `.sepkg/.segpkg` 读取与旧测试。
- 脚本 `.spak` 保持现有逐条格式（每条自带 nonce/cipher/tag，路径在密文内），无需为了统一而改；共享同一套 AES-GCM/KDF 实现即可。

### 4.4 密钥体系（推荐：平台密钥 + 每次构建随机数据密钥的封装）

现有脚本：每次构建随机 `K_script`，生成 `ScriptPackageKey.g.cs`，靠 `STONE_SCRIPT_PACKAGE_KEY` 编入 Player；因此强制 SelfContained（`PlayBuildService.cs:376`），且更换一次构建就需重编 Player。对资产/引擎包若沿用“每次重编宿主”会拖慢 F5、并让 F5 无 SDK 时不可用。推荐改为：

1. **平台密钥 `K0`**（32B，混淆后嵌入 Launcher 存根；例如放在 `StoneEngine.Packaging/Security/PlatformKeys.cs` 的 XOR/掩码混淆常量；Editor 与 Launcher 引用同一 `StoneEngine.Packaging` 构建，保证 wrap/unwrap 一致）。
   - 可在引擎构建时生成并编入 `StoneEngine.Packaging`（Editor、Launcher、测试共用）；F5 使用预编译 LauncherHost/PlayerHost 时仍能解包。
   - 公开仓库内放固定常量意味着“知道源码的人都能解包”；这本质上与现有脚本 key 在客户端可提取同级别。若需更强，可在正式发布 CI 用构建期生成 `PlatformKey.g.cs` 重新编 Launcher/引擎包（见 §9 Phase 4），或按项目/构建注入不同 K0；UI/文档保持“防随手提取，不防逆向”的统一威胁模型。
2. **每次构建生成随机数据密钥（DEK，32B）**：`K_engine`、`K_assets`、`K_scripts`（CSPRNG；`PlayBuildService` 生成）。
   - 三个密钥彼此独立，降低一个包密钥泄漏的影响面。
   - 用 `K0` 做 **AES-GCM Key Wrap**：`KeyEnvelope = nonce(12) + cipher(32) + tag(16)`；AAD 绑定 `kind + PackageId + keyPurpose`。
   - `K_engine` 放引擎包 header/footer；`K_assets`、`K_scripts` 放 `.gpkg` header（Launcher 一次读取）。`.spak` 内不再放 key。
   - 包内**没有明文 key**；`K0` 不在任何包内，只在启动器二进制的混淆常量里。
3. **运行时传递**：
   - Launcher（引擎包 exe）启动时用 `K0` 解包 `K_engine`、`K_assets`、`K_scripts`。
   - `K_engine` / `K_assets` 只在 Launcher 内用于解密到缓存；Player 不需要它们（游戏资产读取已解密的资产缓存）。
   - `K_scripts`：Launcher 通过环境变量（如 `STONE_SCRIPT_PACKAGE_KEY_RUNTIME=<base64>`；或后续 `--script-key-stdin`/命名管道）传给 Player；Player 在构造 `SceneProjectGame` 前设置 `ScriptOptions.Instance.PackageKeyOverride = key`。`ScriptPackageKeyLocator.TryGetKey` 已优先使用 `PackageKeyOverride`（`ScriptPackageKeyLocator.cs:29-35`），所以脚本模块几乎不改。
   - 环境变量/命令行对同用户进程可读，属于客户端加密固有边界；后续可改为“Launcher 通过匿名管道/继承句柄传 key”降低随手可见性（非强安全增益）。
4. **兼容现有脚本路径**：
   - 旧 `.spak` + `STONE_SCRIPT_PACKAGE_KEY` 编译路径继续工作（legacy 输出/旧测试）。
   - 新安全模式不再要求 SelfContained 才能加密脚本（`PlayBuildService.ValidateRequest` 的 376 行限制只对 legacy 保留）；`PublishSelfContainedPlayer` 不再为安全模式编入 script key，发布缓存也不因脚本密钥变化而失效（仅影响脚本包内容/密钥）。
   - 脚本包缓存（`ScriptPackages`）需保存 `.spak` + 对应 `K_scripts`（放在构建缓存；不随输出）；`BuildScriptPackage` 返回 key；缓存键包含 schema/模块签名/脚本内容哈希/key 封装版本；命中时重新用当前 `K0` wrap，或连同包一起复用已有 wrapped key。
5. **为什么不直接用固定 key 加密内容**：每次随机 DEK + wrap 可以轮换、按包隔离、避免“一个静态 key 直接解所有内容”；同时保持预编译宿主可用（F5/无 SDK）。密钥包装失败/篡改由 GCM tag 检出。

### 4.5 引擎包 = 自解压 exe（如何满足“只输出三个包”）

- **目标形态**：`<SafeName>.exe` = 单文件启动器存根（建议 `StoneEngine.Launcher` 以 `PublishSingleFile=true` 发布；自包含场景同时将存根 `--self-contained true`）后追加加密引擎载荷 + 小 footer：
  ```
  [Launcher 存根 PE/单文件 exe][SEP2 Engine payload][Footer: Magic "SEBX" + version + payloadOffset(8) + payloadLength(8) + payloadHash(32) + wrappedK_engine]
  ```
  Launcher 通过 `Environment.ProcessPath` 打开自身文件读 footer；找不到 footer 时按旧 `--engine` 参数/旧行为运行。输出目录只留这一个 exe + `.gpkg` + `.spak`。
- 双击时：Launcher 自动在当前目录寻找同名 `.gpkg`/`.spak`（或唯一一对）；参数 `--game`, `--script`, `--cache`, `--validate`, `--smoke`, `--shot`, `--probe`, `--gui-resize-test`, `--log-dir`, `--save-root` 等；未知 Player 参数透传（`--` 或白名单）以便 verify-all 使用。
- **过渡形态**：`StoneEngine.Launcher.exe`（单文件或 LauncherHost 目录）+ `engine.epkg` + `.gpkg` + `.spak`。若只做发布验收而不严格数文件，可先这样；若要严格“只输出三个文件”，必须做上述自解压引擎包。
- **存根自包含**：当前 Launcher 是 framework-dependent；若保持多文件 LauncherHost，输出目录不可能只有 3 个文件。因此三文件目标要求 Launcher 存根为单文件（至少框架依赖单文件；正式自包含游戏建议存根 self-contained single-file，否则用户仍需 .NET 8）。构建期需要 dotnet SDK 发布存根；F5 可在 Editor 构建时把预编译的单文件 LauncherHost 放到输出，供 PlayBuildService 追加 payload。
- 若之后把引擎包单独分发（不使用自解压）：`engine.epkg` 用同一 `SEP2` 容器，footer 改为普通文件头，LauncherHost 单文件可解；两种形态共享解包/密钥代码。

---

## 5. 运行时加载方案选择与推荐

### 5.1 备选对比

| 方案 | 做法 | 优点 | 代价/风险 | 结论 |
|---|---|---|---|---|
| **A. 虚拟文件系统（VFS）** | Player 直接从资产包按需解密 entry；所有运行期读取改走 `IGameFileSystem`（绝对路径→虚拟路径），音频/字体/图标等改成 Stream/Memory | 发布与运行期都不落明文资产；保护最强 | 需改 20+ 处读盘；MonoGame/音频解码/`LoadImage`/`SoundEffect`/mgfxc 等要求真实路径或 Stream；`SceneDocumentGraphLoader`/`SceneDirector`/模板/关卡大量绝对路径逻辑；MGCB/Content 路径；回归面大、周期长；大资产随机解密与缓存管理 | Phase 3+ 可选；不建议首版 |
| **B. 受控解密缓存（推荐 v1）** | Launcher 用 `K_engine`/`K_assets` 把引擎、资产解密到 `%LOCALAPPDATA%\StoneEngine\...` 分版本/哈希目录；Player 的 `RunningDirectory` 指向资产缓存；现有文件读取全保留；脚本仍内存 | 改动最小、复用现有所有 loader/场景/音频逻辑、可与模块裁剪/存档/验证快速对接；输出目录无明文 | 运行时缓存有明文资产/引擎；依赖本机 ACL；缓存清理/版本管理；攻击者可直接读缓存（与“脚本保护度”有差距，需明示） | **推荐 Phase 1/2** |
| C. 混合：元数据内存 + 二进制缓存 | `game.json`/`assets.json`/场景/模板解密到内存，仅纹理/音频等落缓存；或按 entry 内存读取 + 少量文件 API 特判 | 减少明文文件面 | 需要部分 VFS + 局部缓存，两套机制；复杂度介于 A/B；收益有限 | 不优先 |
| D. 引擎也只内存加载 | Launcher 解密 Player/引擎 DLL 注入内存/自定义 ALC | 引擎不落盘 | .NET 原生依赖/WinForms/MonoGame/SharpDX/mgfx 需磁盘路径；Windows PE 启动器不可行 | 不可行 |

**推荐 B**：v1 以“输出目录无明文 + 包均加密 + 引擎包/资产包受控缓存 + 脚本内存解密”为验收；在文档和 UI 中明确“缓存明文”的边界。若后续用户要求“运行期也绝不落盘明文资产”，再单独立项 VFS（Phase 4），先从最敏感的 JSON/场景/模板等内存化试点。

### 5.2 推荐运行流程（B 方案落地细节）

#### Launcher / 引擎包 exe

1. 解析参数；若是自解压 exe 且无 `--engine`：读自身 footer 得到 engine payload；校验 `SEBX` magic/version/payload hash；用 `K0` 解 `K_engine`。
2. 解压/解密引擎到缓存：
   - 沿用 `%LOCALAPPDATA%\StoneEngine\Packages\engine\<name>-<version>-<engineHash16>`（或 `--cache` 根）；临时目录 → 原子移入；`.ready` 写内容 hash；已存在/匹配直接复用（F5 快速）。
   - 校验解出的 `StoneEngine.Player.exe` 存在；不再需要旧 `EnsureExtracted` 的 ZIP 分支（legacy 回退保留）。
3. 打开 `.gpkg`（`--game` 或同名查找）：读 header，验证 magic/version/kind/hash；用 `K0` 解 `K_assets`、`K_scripts`；把资产解到：
   `%LOCALAPPDATA%\StoneEngine\Packages\games\<SafeName>\assets-<assetHash16>\`（内容：`Content/`、`Scenes/`、`game.json`、`build-info.json`、`game.ico`）。
   - 保留同名 `.spak` 为外部文件，也可复制为 `<assetCache>/scripts.spak`（manifest `ScriptPackageFile` 指向它）；复制后仍是密文。
   - 资产缓存按 hash 隔离，旧版本可清理（保留当前/上次，启动时清理过期）；不把 Saves 放进去。
4. 用户数据根：`%LOCALAPPDATA%\StoneEngine\Games\<SafeName>\`（或 `Documents`，由产品决定）：`Saves/`、`Logs/`、可选设置；与包/缓存分离，升级不丢。
   - 旧 `Saves` 迁移：首次运行/启动时，若旧位置（旧 Launcher game 缓存 `Content/Saves`、旧输出目录 `Content/Saves` 或 `Saves`）存在且新 `Saves` 为空，复制迁移；不删旧数据（或保留备份）。
5. 启动引擎缓存里的 `StoneEngine.Player.exe`：
   - `--manifest <assetCache>/game.json`；
   - `--log-dir <userData>/Logs`（或环境 `STONE_PLAYER_LOG`，但 Program 现在会覆盖，需改）；
   - `--save-root <userData>/Saves`；
   - 环境变量 `STONE_SCRIPT_PACKAGE_KEY_RUNTIME=<base64 K_scripts>`；
   - 透传 `--validate`/`--smoke`/`--shot`/`--probe`/`--gui-resize-test`/`--input-probe`/`--no-ui` 等（verify-all/自检用）；未知参数可按 `--` 透传；
   - `WorkingDirectory = engineDir`（AppContext.BaseDirectory 即引擎目录），Player 的 `RunningDirectory` 由 manifest 所在资产缓存决定。
6. 旧模式：`--engine old.sepkg --game old.segpk`（ZIP）仍走 `PackageArchive` 旧流程；新参数优先；版本迁移提示。

#### Player 改动

- `Program`：
  - 新参数 `--log-dir <dir>` / `--save-root <dir>`（或环境变量）；`PlayerLog.Initialize` 使用 logDir；不再把日志写进输出/资产目录。
  - `--validate` 仍可用（Launcher 解出缓存后调用）；`outputRoot` = manifest 所在资产缓存，`hostDirectory` = `AppContext.BaseDirectory`（引擎缓存）——现有 `Validate(root, manifest, hostDirectory)` 即可工作；`validation.log` 写 logDir。
  - 读取环境变量 `STONE_SCRIPT_PACKAGE_KEY_RUNTIME` → base64 → `ScriptOptions.Instance.PackageKeyOverride`（在 `SceneProjectGame` 创建/脚本初始化之前）。若 legacy 模式无环境变量，保持原反射 key 路径。
  - 仍然支持旧 `--manifest` 明文目录（legacy）；新增 `--game-package`/直接解包非必需（若后续要做 Player 独立解包再增加）。
- `SceneProjectGame`：
  - `RunningDirectory` 仍由 `dataRoot`（manifest 所在资产缓存）设置；`ScriptDirectory` 仍可设为 `RunningDirectory/Scripts`（包模式下不读目录）；`ScriptPackagePath = Path.Combine(RunningDirectory, manifest.ScriptPackageFile)` 在 Launcher 把 `.spak` 放进资产缓存后**无需改动**；若改为外部路径则加构造参数。
  - `MountLevelSlotIfConfigured`（597-637）：把 `Path.Combine(AppContext.BaseDirectory, "Content")` 改为 `Path.Combine(RunningDirectory, "Content")`；否则引擎/资产分包后关卡槽永远找不到 `.lvlset`。（这是当前 EngineGamePackages 分离模式下已潜伏的 bug，安全包必须修。）
  - `ConfigureResourceManifest`、`ShaderLibrary.SetSearchRoots`、`PostProcessingSettingsApplier`、Audio module 的 `RunningDirectory` 用法都自动指向资产缓存；无需逐个改造（这正是选 B 的理由）。
  - `ApplyWindowIcon`：资产缓存根有 `game.ico`，现有 `Path.Combine(RunningDirectory, manifest.IconFile)` 可用。
  - `SaveSystem` 存档根：`SceneProjectGame` 在初始化前/后把 `--save-root` 写入 `ISaveSystem.SaveRoot`（或给 `SaveSystem.ResolveDataRoot` 增加 `SaveDirectory` 优先于 `RunningDirectory`）。注意 `SaveSystemInitializer` 在 `Initialize` 阶段构造 `SaveSystem`，游戏代码可能在 `OnInitialize` 前使用；最稳是让 `SceneProjectGame` 构造时把 `SaveRootDirectory` 传给 `EngineGame`/`SaveSystemInitializer`，或 `SaveSystem` 构造时读取 `EngineGame.SaveDirectory` 静态覆盖。
  - `PlayerLog`/`validation.log` 改到 logDir；不要再写输出/资产缓存。
- `Player/EngineModuleHost` / `ScriptReferencePolicy` / `SceneComponentRegistry` 继续从 `AppContext.BaseDirectory`（引擎缓存）找引擎 DLL；与 `RunningDirectory`（资产缓存）无关，保持现状即可。
- `SceneAssetSerializer.TemplateSource` / `ResourceNodeTemplateSource`：从资产缓存 `assets.json` 注册的 `string` 加载；自动工作。
- `SceneDocumentGraphLoader`/`SceneDirector`/`LevelCatalog`：绝对路径基于资产缓存；自动工作，只要 Launcher 解出 `Content/`+`Scenes/` 的完整布局且 `game.json.EntryScene` 相对根正确。
- `ScriptManager`：已有 `.spak` 内存路径；`ScriptOptions.PackageKeyOverride` 优先；无脚本包时不再用明文 `.cs`（安全模式 manifest 必须 `EncryptedPackage` + `.spak`）。`ScriptOptions.Mode=EncryptedPackage` 由 `SceneProjectGame` 设置；`ScriptOptions.CreateDirectoryIfMissing` 不会创建，因为包模式不走明文分支。
- `--validate` 脚本检查：`.spak` 在资产缓存根；现有 `GameProjectValidator` 的 `ScriptMode=EncryptedPackage` + `ScriptPackageFile` 相对 root 的检查可直接复用（manifest 里写 `scripts.spak`）；如不复制而用外部路径，则必须扩展 validator（见 §6.6）。

### 5.3 仍需逐一确认/修改的读盘点

选 B 后大多数代码“自动可用”，但下列必须显式审计（不能被假设）：

1. `MountLevelSlotIfConfigured` 的 `AppContext.BaseDirectory`（`SceneProjectGame.cs:601`）→ `RunningDirectory`。
2. `SaveSystem.ResolveDataRoot`/`SaveRoot`（`SaveSystem.cs:97,104-110,168-173`）→ 新 userData SaveRoot 覆盖；`Player` 的 `--save-root` 接线。确认 `SaveSystemInitializer` 创建顺序（`Initialize` 阶段早于 `OnInitialize`）。
3. `PlayerLog.Initialize(outputRoot)` 与 `validation.log`（`Program.cs:107-108,136-152`）→ logDir；同步 `verify-all.ps1` 查找路径。
4. `FxEffectLoader`：缓存解出后 `.fx` 与 `.mgfxo` 的 mtime/检查；建议在安全模式构建期强制预编译，并让 loader 在 `.mgfxo` 存在时直接使用/或保留 mtime；`PlayShaderCompiler` 的 warning-only 策略在 Release 改为 error（见 §6.4）。
5. `RuntimeShaderCompiler` / mgfxc：运行期不应调用（Release 不携带 BuildTools）；若 Debug F5 保留 `.fx` 回退，明确 BuildTools 是否在 Debug 引擎包。
6. `ScriptPackageKeyLocator` 的环境变量 override；`ScriptManager` 初始化顺序（override 必须在 `Reload` 前）；`ScriptReferencePolicy` 清除/缓存 scope。
7. `SceneDirector`/`LevelCatalog`/`NodeTemplateSource`：依赖缓存根路径一致性；验证 `.lvlset` 相对路径解析。
8. `ResourceManager.AllowAbsoluteUris` 在编辑器为 true；Player 必须 false；缓存根路径由 Launcher 控制，不来自用户输入。
9. `PooledNode2D`/`GUI`/Animation/AI 等直接 `File.*` 路径：只要文件在资产缓存、路径来自 `RunningDirectory`，自动工作；需要确认没有使用 `AppContext.BaseDirectory` 读游戏资产的地方（全局 grep，`MountLevelSlot` 是已发现的一处）。
10. `ScriptReferencePolicy`/模块加载的 `AppContext.BaseDirectory` 指向引擎缓存：继续正确（引擎 DLL 在引擎目录）；不要改成 `RunningDirectory`。
11. 音频：`ClipUriResolver` 返回缓存绝对路径；`WavLoader`/`Mp3Loader` 可读；OGG 流式播放需缓存文件存在；Launcher 解完整包即可。
12. `.fx`/`.mgfxo` 与 `assets.json` 的关系；`Image`/`.ttf`/`.ppef`/`.lvlset`/`.sntpl` 等全体资产在包内存在性由包索引/构建校验保证。
13. `game.json.SourceProject` 本机绝对路径：安全发布建议清空（避免泄露开发机路径）；`build-info.sourceProject` 同样。

### 5.4 存档、日志、图标与校验

- **存档**：不进包；`SaveSystem` 默认根仍是 `<RunningDirectory>/Content/Saves`（兼容旧运行），安全模式由 Player `--save-root` 覆盖到 userData；Launcher 不把 Saves 放进资产哈希缓存；旧缓存/旧输出 Saves 首次迁移复制（不破坏旧数据）。
- **日志**：`player.log`/`validation.log` 写 userData/Logs（或 `--log-dir`）；`launcher.log` 保持缓存根；输出目录只留 3 文件。`verify-all.ps1` 与 Editor 的日志定位同步更新（如通过 `--log-dir` 指定固定路径或读 userData）。
- **图标**：`game.ico` 在 `.gpkg` 内；Launcher 解到资产缓存；Player 现有 `LoadImage` 路径逻辑工作；若把 `game.ico` 放回包根但不在缓存，则 `ApplyWindowIcon` 返回 warning（无图标），可接受但不是首选。
- **校验器**：
  - 构建期：先在明文 staging 上跑现有 `GameProjectValidator.Validate(staging, manifestPath)`（模块 DLL 双向检查、assets/scene、`.mgfxo` 等）；再校验生成的包（magic/version/hash、key envelope 可解、`game.json` 与索引包含 entry/DLL 集合、脚本包可读）；再原子替换。
  - Player `--validate`（经 Launcher）：Launcher 解出引擎/资产/脚本缓存后调用 Player `--validate --manifest <assetCache>/game.json`；现有校验器用 `hostDirectory=AppContext.BaseDirectory` 即引擎缓存，root=资产缓存，模块 DLL/Content/Scenes/脚本包检查可复用；新增包级校验（若 Launcher 先校验包头/哈希更佳）。
  - 新 API 建议：`GameProjectValidator.ValidatePackages(PackageValidationRequest req)`（或独立 `SecurePackageValidator`）负责：包格式/KEY/AEAD/索引完整性、entry 白名单/必需项、`game.json` 字段（ScriptMode、EnabledModules、ScriptPackageFile）、资产/场景/脚本引用；`Validate(root, manifest, host)` 保留为解包后的文件级校验。避免把包逻辑塞进现有文件校验器造成旧测试分叉。
  - `ReadBuildFlags` 的 singleFile 从资产缓存 `build-info.json` 读；单文件模式无模块 DLL 的检查沿用现有跳过逻辑。

---

## 6. 构建管线改造

### 6.1 PlayBuildService 新流程（建议）

当前 `Build` 的步骤（`PlayBuildService.cs:40-358`）：预检 → 创建 staging → 构建脚本包（条件）→ 宿主（F5 复制 / publish）→ 模块裁剪 → 复制 Content/Scenes/Scripts/icon → 着色器编译 → 写清单/build-info → 校验 → 保留 Saves → 原子替换 → ZIP/分发包。

安全模式新流程（概念）：

1. **预检**（复用 `BuildPreflight`，作者区明文；模块使用/脚本 scope 校验照旧；输出不写明文）。
2. **staging（私有、清理保证）**：在 `.staging/<safeName>-<guid>`（或 `%TEMP%`）准备明文材料：
   - a) 宿主：F5 复制全量 PlayerHost / SelfContained publish；模块裁剪 `ApplyModuleSelectionToStaging`（保留 task-9）；**不把 staging 放最终输出**。
   - b) 资产 staging：复制/裁剪 `Content`→`staging/assets/Content`、`Scenes`→`staging/assets/Scenes`；复制 `game.ico`；`PlayShaderCompiler.CompileAll(staging/assets/Content, PlayerHostDirectory)` 预编译 shader（失败在 Release 应阻断，见 §6.4）；`game.json`/`build-info` 写 `staging/assets/`（字段调整：ScriptMode=EncryptedPackage、ScriptPackageFile=`scripts.spak`、SourceProject 清空）。
   - c) 脚本包：**无论是否有脚本都生成** `.spak`（空脚本=合法空包，修复 `TryBuild` 空目录返回 null 的问题）；生成随机 `K_scripts`；使用现有 `ScriptReferenceScope`；把 `.spak` 写入包 staging；缓存管理（§6.5）。
   - d) 引擎 staging：从 `staging` 的引擎文件集（`CopyEngineFilesOnly` 逻辑，排除 game.json/build-info/game.ico/Content/Scenes/Scripts/日志）生成 `staging/engine/`；**不**把 `game.json`/`Content`/`Scenes`/`Scripts` 放进去；Release 去掉 BuildTools（如果 runtime shader compile 不需要）。生成随机 `K_engine`。
   - e) 生成随机 `K_assets`；用 `K0` wrap 三个 key；引擎包 builder 写 `engine payload`；资产包 builder 写 `.gpkg`（`K_assets`；header 还携带 wrapped `K_scripts`）；脚本包已有；生成引擎包 exe（追加 payload 到单文件 Launcher 存根）→ `<SafeName>.exe`。
   - f) 组装最终 staging 输出目录（只有 3 个文件）：`<SafeName>.exe`、`<SafeName>.gpkg`、`<SafeName>.spak`。
3. **校验**：
   - 明文 staging 文件级 `GameProjectValidator`（现有逻辑）通过；
   - 包级校验：可读取/解包到临时目录（用 K0 解 key，核对 entry 数、必需文件、game.json、缓存/哈希）；
   - 引擎包解出的引擎文件集与模块启用集一致（`Validate` 可复用）。
4. **保留 Saves/迁移**：安全输出不包含 `Content/Saves`；把旧输出中的 Saves 迁移到 userData（或保留旧输出备份/写到 userData 后再替换）；失败不得破坏旧输出/旧存档。若旧输出是旧格式，迁移逻辑应明确。
5. **原子替换**：删除旧 `finalDir`、移动 staging；失败时旧输出保留（现有 270-285 逻辑保留；staging 清理在 finally）。
6. **可选 ZIP/分发**：`PackageAsZip`/`Distribution` 语义调整——安全输出本身就是三包；若保留 ZIP，只允许对三包再打外层 ZIP（不引入明文），或移除；旧 `CreateDistributionPackages` 的 LauncherHost + engine.sepkg + game.segpk 路径只在 legacy/internal 测试保留。
7. **`PlayBuildResult`**：`ExecutablePath` 指向 `<SafeName>.exe`；`OutputDirectory` 指向三包目录；新增 `GameAssetPackagePath`/`ScriptPackagePath`/`EngineBundlePath`（或 `EnginePackagePath` 语义调整）；`DistributionDirectory`/`EnginePackagePath`/`GamePackagePath` 旧字段兼容或明确废弃；`PlayOps`/`HeadlessBuild`/`ProjectSettingsPanel` 更新显示。

### 6.2 脚本包/密钥/缓存适配

- 新安全模式：脚本包**总是生成**，`manifest.ScriptMode="EncryptedPackage"`，`ScriptPackageFile=scripts.spak`；不再需要 `SelfContained` 作为加密前提（删除仅针对 legacy 的 376 行限制或将其条件化）；`SelfContained` 只决定引擎包是否自带 .NET 运行时。
- `BuildScriptPackage`（`PlayBuildService.cs:744-808`）：
  - 输入增加 key 策略/输出 key；生成 `K_scripts`（或复用缓存 key）；写 `.spak`；返回 `K_scripts` 供 wrap 到 `.gpkg` header；旧 `GenerateScriptKeySource`/`STONE_SCRIPT_PACKAGE_KEY` 仅 legacy/SelfContained 保留；
  - 缓存键：`schema + moduleSignature + scriptsContentHash + ScriptPackagingVersion`（+ scope）；缓存 `.spak` + 对应 key（构建缓存内）；key 轮换/封装版本纳入。
  - 空脚本目录：生成 `SPK1` header + EntryCount=0 的合法包（Reader 应返回空列表），不能写 0 字节 `.spak`。
- `ScriptManager`/`ScriptOptions`：Player 从环境变量 `STONE_SCRIPT_PACKAGE_KEY_RUNTIME` 设置 `PackageKeyOverride`；现有 `.spak` 读取/内存编译不变；`ScriptReferencePolicy` scope 仍由 manifest.EnabledModules；`ScriptDirectory` 在包模式下不存在但不影响；`--validate` 脚本包检查走 manifest/缓存路径。
- 脚本 csproj 生成/作者区不变（`ScriptProjectTemplateBuilder` 只用于工程脚本开发）。

### 6.3 引擎包、模块裁剪与单文件

- 引擎 staging 必须在加密前完成 task-9 的模块裁剪（删未启用模块 DLL/PDB/XML/独占第三方、deps.json 清理）；引擎包内不得出现未启用模块（否则加密也违背模块契约）。
- `GameProjectValidator` 模块双向检查继续在明文 staging/引擎缓存上执行；`.gpkg`/引擎包校验可额外核对 manifest.EnabledModules 与引擎索引中的 `StoneEngine.*.dll` 集合。
- SelfContained：引擎 payload 包含 .NET 运行时；Launcher 存根仍需自身运行环境——三文件目标建议存根也 self-contained single-file；至少文档明确 .NET 8 依赖。`PublishSelfContainedPlayer` 缓存键去掉/弱化 script key 依赖（新安全模式下脚本 key 不再编译进 Player）；仍按宿主指纹、模块签名、配置、SingleFile 缓存。
- SingleFile：Player 合并为单 exe 时没有可供 Roslyn 引用的 DLL；现有 `PlayBuildService` 在 `preflight.ScriptCount > 0` 时拒绝（`PlayBuildService.cs:117-122` 附近）。安全模式下：**SingleFile 仅允许无脚本工程**；脚本是必要模块，但 Scripts 目录可为空；需明确报错文案。`SingleFile` + 有脚本 → 拒绝；`SingleFile` + 空脚本包 → 可接受（或直接禁止 SingleFile，简化）。
- `GameProjectManifest.ScriptMode` 在安全输出固定 `EncryptedPackage`；`PlainFiles` 只用于 legacy 输出/旧工程读取。

### 6.4 资产打包、Prune、Shader 预编译

- 资产来源：作者区 `request.ContentDirectory`/`ScenesDirectory`（应用 `PruneUnusedAssets` 后的闭包），不是最终输出；`AssetDependencyGraph` 行为不变。
- `assets.json`：写入资产 staging 的 `Content/assets.json`（含裁剪后的资产；新包中仍走 `assets.json`）；`game.ico` 根；`game.json`/`build-info` 根。
- **Shader**：`PlayShaderCompiler.CompileAll` 当前只 warning 失败；安全发布应把“存在 `.fx` 但缺少/未更新 `.mgfxo`/编译失败”升级为**构建错误**（或至少 Release 阻断），因为运行时不应依赖 mgfxc。方案：
  - 构建期编译所有 `.fx` → `.mgfxo`；
  - 包内同时包含 `.fx`（加密）和 `.mgfxo`，或只含 `.mgfxo` 并把 asset uri/manifest 指向 `.mgfxo`。若保留 `.fx`，需确保 `FxEffectLoader` 在缓存中正确选中 `.mgfxo`（当前 `File.GetLastWriteTimeUtc(mgfxo) >= fx`；解包时间相同/顺序不确定，建议修 loader：安全模式/Release 下只要 `.mgfxo` 存在即优先，或解包后设置 mtime 为包内记录值）；
  - `mgfxc`/BuildTools 不属于 Release 引擎包；F5 Debug 若保留运行期编译作为兜底，需明确 Debug 引擎包包含 BuildTools（风险/体积），并在 UI 标注；推荐全部预编译。
- `PruneUnusedAssets` 的脚本动态引用 warning 保持；安全打包不改变裁剪语义。
- `.sntpl`/`.lvlset`/`.ppef`/`msdf`/音频等一律作为资产条目打包；不要遗漏 `EngineContent/**`、`Content/Saves` 排除规则。

### 6.5 缓存、增量与硬链接

现有缓存：
- `ScriptPackages`（`PlayBuildService.cs:744-788`）：`schema + ShortHash(moduleSignature) + script content hash`；`.spak` + `.key.g.cs`。
- `PlayerPublish`（`PlayBuildService.cs:810-930`）：宿主指纹 + 脚本密钥哈希 + config + singlefile + PlayerProjectPath。
- `EnginePackages`（`PlayBuildService.cs:950-1018`）：最终输出引擎指纹 + 模块签名 + version + singleFile；engine 包 ZIP。
- staging 增量硬链接（`CopyDirectoryIncremental`/`CopyFileIncremental`）用于 F5/内容复制。

安全包下的调整：
- 最终输出不再逐文件硬链接；本轮“增量”主要靠**加密包缓存**与 Launcher/运行时缓存：
  - `EnginePackage`：按引擎明文文件指纹 + 模块签名 + 引擎包格式/存根版本 + 平台 key 封装版本缓存加密引擎包/载荷；复用缓存文件；输出原子复制/链接该包。
  - `GameAssetPackage`：按资产树内容哈希（文件路径+长度+内容或元数据）+ schemas + 模块签名 + `PruneUnusedAssets` 结果 + 构建信息 + 加密格式版本缓存；可复用同一 `.gpkg`（含其随机 key/wrapped key）。
  - `ScriptPackage`：按脚本内容哈希 + 模块签名/scope + 脚本包格式/密钥策略缓存；
  - cache key 必须包含 `PackageFormatVersion`、key wrapping version、模块签名、相关构建配置；`BuildCacheSchema` 递增（当前 "2"→ 新版本），避免旧明文缓存混用。
- 缓存复用与随机 key 的关系：缓存条目必须连同“包 + wrapped key 信息”一起复用（或从缓存 key 重建 DEK 并重新加密，代价高）。Launcher/Player 每次从包 header 取 wrapped key，因此复用缓存包没问题。
- 构建失败/取消：现有 staging finally 清理；确保明文 staging 不留在最终输出；`ResolveFinalDirectory` 目前依赖 finalDir 中 `game.json` 判断同名不同源（`PlayBuildService.cs:443-463`），安全输出没有 game.json，需要改为从 `<SafeName>.gpkg` header/build-info 读取 source 或始终加短哈希；否则可能覆盖不同源同名工程。
- 旧输出升级：删除旧 finalDir 前迁移 Saves；旧明文文件不保留在新输出；失败时旧输出全部保留。
- `ZIP`/旧分发：若保留 `PackageAsZip`，只压缩三包；旧 `CreateDistributionPackages` 的 `finalDir-packages`（LauncherHost + 明文包）不得再作为安全发布路径。

### 6.6 配置/UI/兼容

- `BuildProfile`（`BuildProfile.cs:6-22,31-97`）：`ScriptPackagingMode.PlainFiles`、`DistributionMode.Folder/EngineGamePackages` 不再作为用户可选发布策略；建议新增 `PackagingMode`（内部默认 `SecurePackages`；旧值映射/忽略）或直接移除 UI 选项并固定安全模式；`SelfContained`/`SingleFile`/`PruneUnusedAssets`/图标/版本仍有效；`PackageAsZip` 重新定义/废弃。
- `ProjectSettingsPanel.cs:166-235`：删除“明文脚本”“普通文件夹”“引擎包+游戏包”组合；显示“受保护三包（资产/脚本/引擎）”说明与限制（缓存/威胁模型）；提示旧工程将自动按安全模式构建。`BuildProfile.Clone/Normalize` 同步。
- `PlayBuildPlanner.CreateManifest`：安全模式覆盖 `ScriptMode=EncryptedPackage`、`ScriptPackageFile=scripts.spak`、`IconFile=game.ico`、`SourceProject` 清空（或仅保留诊断名）；`PlayBuildService.Build` 写最终 game.json 到资产 staging 后打包。
- `PlayOps`：F5 启动目标改为 `<SafeName>.exe`（引擎包/Launcher）；`GameOutputDirectory` 输出目录（三包）；`LaunchGame` 工作目录=输出目录；无额外参数（引擎包自动发现同名兄弟包）或传 `--game/--script`；日志路径转发/提示；`OpenGameOutputDirectory` 仍打开三包目录；`StopGame` 结束 Launcher/Player。
- `HeadlessBuild`：输出目录打印/结果字段更新；仍走 PlayBuildService；`--build` 产物为三包；CI 可检查目录恰好 3 文件。
- `verify-all.ps1`：查找 `<SafeName>.exe`/引擎包而非 `StoneEngine.Player.exe`；用引擎包带 `--smoke/--shot/--gui-resize-test/--probe` 或调用缓存中 Player（需传参数）；`player.log` 读 logDir；输出目录不是明文；适配 `-SkipBuild` 与旧工程。
- `ConsoleVerify`：`PLAYBUILD` 等测试改为对包/缓存断言（解包 helper / 读取包 manifest）；保留 legacy 明文 fixture 作为兼容回归；新增安全包测试（包魔数、无明文目录、解包/校验、脚本包/引擎包、密钥/tamper、F5 运行）；迁移前保留隐藏 legacy flag 以维持旧测试迁移节奏。
- Editor 自检：作者区/预检/模板/向导自检不受影响；涉及 `PlayBuildService` 的只做 preflight（无输出）；如有 Build 输出路径断言需改。
- 旧工程/旧包：
  - `.smgproj` 旧 BuildProfiles（PlainFiles/Folder/EngineGamePackages）可读取；新构建按安全模式（或显式迁移警告）；`EditorProject.FormatVersion` 目前 2；如需新增字段按现有 v2 规则兼容。
  - 旧 `.sepkg/.segpkg` ZIP 包：新 Launcher 仍可读取（legacy 分支）；旧 Launcher 无法读取新三包 → 明确不支持回退旧版本；旧 `.spak` + 编译 key 的旧 Player 仍可读旧输出；新 Player 兼容旧 `--manifest` 明文目录/旧 `.spak`（key 反射或 env override）。
  - 旧存档：`Content/Saves`/旧缓存 `Saves` 首次迁移到 userData；不删除旧数据；旧输出被替换前先迁移。
- `game.json` schema：新增的包相关字段（如 `GamePackageId`、`EnginePayloadHash`、`SaveDirectoryHint`？）建议保持 schema=1 或升至 2 并让 Player 同时支持 1/2；新安全输出用 2 并在文档注明。旧 Player 读新包无意义（它读不到 `.gpkg`），所以可升；但旧明文输出需继续被新 Player 兼容；建议先 additive 字段、必要时升 2。
- `PackageArchive.Manifest`/`PackageManifest`：旧字段保持；新 `SecurePackageManifest` 独立（或 `FormatVersion=2` + `Kind`）避免破坏旧读取器；旧 `PackageKind.Game/Engine` 与新 `GameAssets/Engine` 映射清楚。

---

## 7. 建议接口 / 文件改动清单

### 7.1 新增/扩展接口（建议名，可按仓库风格调整）

```csharp
// src/Engine/StoneEngine.Packaging/Secure/
public enum SecurePackageKind { Engine = 1, GameAssets = 2 }

public sealed record SecurePackageInfo(
    string Path, string PackageId, SecurePackageKind Kind, string Name, string Version,
    string PackageHash, string PayloadHash, int EntryCount, long TotalBytes,
    IReadOnlyList<string> EntryPaths /* 仅调试/构建校验用；默认不暴露给 Player */);

public sealed class SecurePackageCreateOptions
{
    public string Name, Version;
    public byte[] DataKey;                 // 32B DEK（构建期随机）
    public IReadOnlyList<string> ExcludePatterns;
    public bool Compress;
    // 需要写入的 wrapped key envelopes（由 PlayBuildService 用 PlatformKey 生成）
    public WrappedKeyEnvelope? AssetKeyEnvelope;  // kind=Engine 时无
    public WrappedKeyEnvelope? ScriptKeyEnvelope; // 仅 .gpkg 携带，供 Launcher 传 Player
}

public static class SecurePackageWriter {
    public static SecurePackageInfo CreateFromDirectory(string sourceDir, string outputPath,
        SecurePackageKind kind, SecurePackageCreateOptions options, CancellationToken ct = default);
}
public static class SecurePackageReader {
    public static SecurePackageHeader ReadHeader(string path);
    public static SecurePackageInfo Verify(string path, SecurePackageKind expected, byte[]? dataKey = null);
    public static void ExtractTo(string packagePath, string destination, SecurePackageExtractionPlan plan,
        byte[] dataKey, CancellationToken ct = default);
}

// 平台 key 封装（K0 混淆常量由 Editor/Launcher 共用；运行时 Player 不需要）
public static class PlatformPackageKey {
    public static WrappedKeyEnvelope Wrap(SecurePackageKind kind, string packageId, ReadOnlySpan<byte> dataKey, string purpose);
    public static byte[] Unwrap(SecurePackageKind kind, string packageId, WrappedKeyEnvelope envelope, string purpose);
}
public sealed class WrappedKeyEnvelope { /* nonce12 + cipher32 + tag16 + keyId */ }
```

`PlayBuildService` 需要能取得各包 key 并写入：
- `BuildScriptPackage(...)` 返回 `(packageBytes, key)` 或 `PackagedScript { path, key, ... }`；
- `build engine payload` → `SecurePackageWriter`（kind=Engine，选项含 `K_engine` wrap 到 footer）；
- `build .gpkg` → `SecurePackageWriter`（kind=GameAssets，选项含 `K_assets` wrap + `K_scripts` wrap）；header 里携带。
- 旧的 `PackageArchive.Create` 保留给 legacy；新输出不再调用（除 ZIp 外）。

### 7.2 文件清单（按优先级）

**包装/密钥/容器（新增为主）**
- `src/Engine/StoneEngine.Packaging/PackageArchive.cs`：保留旧 ZIP API；新增 magic/扩展名常量；或拆出 `SecurePackageFormat.cs`、`SecurePackageWriter.cs`、`SecurePackageReader.cs`、`PlatformPackageKey.cs`、`WrappedKeyEnvelope.cs`。
- `src/Engine/StoneEngine.Packaging/StoneEngine.Packaging.csproj`：可能仅新增文件；保持对 Launcher/Editor 的引用；Player 若让 Launcher 解包则无需引用。

**Launcher / 引擎入口**
- `src/Engine/StoneEngine.Launcher/Program.cs`：
  - 自解压 footer 读取/定位（`Environment.ProcessPath`）；
  - 新参数 `--script`、`--cache`、`--log-dir`、`--save-root`、透传参数；旧 `--engine/--game` 兼容；
  - `EnsureExtracted` 区分 legacy ZIP / `SEP2`；engine/asset 缓存路径；`.ready` 校验；
  - 解包 `K_engine/K_assets/K_scripts`；启动 Player 时设置 env 与参数；保留/迁移 Saves；
  - `--validate` 透传；日志。
- `src/Engine/StoneEngine.Launcher/StoneEngine.Launcher.csproj` + Editor `CopyLauncherHostToOutput`：支持单文件/自包含 Launcher 存根（三文件目标需要）。
- `src/Editor/StoneEngine.Editor/StoneEngine.Editor.csproj`：若改单文件 LauncherHost 输出路径/名称，更新 target（及 `PlayBuildPaths`/`PlayBuildService.ResolveLauncherHost`）。

**Player 运行时**
- `src/Engine/StoneEngine.Player/Program.cs`：新参数 `--log-dir`/`--save-root`；读取环境变量脚本 key → `ScriptOptions.PackageKeyOverride`；日志/验证路径；可选 `--script-package`；兼容旧 `--manifest`。
- `src/Engine/StoneEngine.Player/SceneProjectGame.cs`：
  - 将 `MountLevelSlotIfConfigured` 的 `AppContext.BaseDirectory` 改为 `RunningDirectory`（约 601 行）；
  - 保存根覆盖/日志目录传入（构造参数或选项）；
  - `ScriptOptions.ScriptDirectory`/`ScriptPackagePath` 按缓存/文件对齐；
  - 检查 `ConfigureResourceManifest`/shaders/audio/icon 路径；
  - `EngineModuleHost`/`ScriptReferencePolicy` 引擎根保持 `AppContext.BaseDirectory`。
- `src/Engine/StoneEngine.Player/PlayerLog.cs`、`Program.cs`：日志路径改 logDir；`STONE_PLAYER_LOG` 兼容。
- `src/Engine/StoneEngine.Save/SaveSystem.cs`、`SaveSystemInitializer.cs`、`SaveSlotManager.cs`、`TilemapSaveBridge.cs`、`ChunkManager`：`SaveRoot` 可覆盖为 userData；确认所有存档写入（含 tilemap chunk override、缩略图）跟随 SaveRoot；`SaveSystem.ResolveDataRoot` 不误用资产缓存。
- `src/Engine/StoneEngine.Runtime/GameProjectManifest.cs`：若新增包字段/`SourceProject` 清空、`ScriptMode`/`ScriptPackageFile` 约定、schema 版本；`GameProjectValidator.cs`：包校验 API/缓存路径/脚本包检查；`BuildProfile.cs`：安全模式/废弃旧选项。
- `src/Engine/StoneEngine/EngineGame.cs`：如新增 `SaveDirectory`/`UserDataDirectory`；`Player` 相关。
- `src/Engine/StoneEngine.Rendering`/`Audio`/`Animation`/`AI`/`GUI`/`Particles`/`Tilemap`/`SceneAssets`：**缓存方案下多数无需改**；需审计并修 `AppContext.BaseDirectory` 误用、mtime、路径假设（`MountLevelSlot`、`FxEffectLoader`、`PooledNode2D` 等）；若 Phase 4 做 VFS，则需按 §2.2 全面改读盘。
- `src/Engine/StoneEngine.Resources/ResourceManager.cs`/`ResourceHelper.cs`/loaders：缓存方案下不改（`BaseDirectory`/`RunningDirectory` 自动）；VFS 方案需引入 `IGameDataSource` 适配。

**Editor 构建 / 工具**
- `src/Editor/StoneEngine.Editor/Play/PlayBuildService.cs`：上述安全构建新流程；脚本/资产/引擎包、keys、缓存、原子替换；legacy 分支保留；`ValidateRequest` 调整；`BuildScriptPackage`/`PublishSelfContainedPlayer`/`CreateDistributionPackages` 重构；`ResolveFinalDirectory`。
- `PlayBuildPaths.cs`：新输出命名/缓存路径辅助（如 `ResolveSecureOutputDirectory`、cache helpers）；`PlayBuildResult.cs`：新路径字段；`PlayBuildPlanner.cs`：manifest 字段调整；`HeadlessBuild.cs`：输出/日志/兼容。
- `EditorApp.PlayOps.cs`：F5 启动 Launcher/引擎包、日志路径、结果字段；`ProjectSettingsPanel.cs`：构建选项 UI；`EditorUi.cs`/menu 中“打开输出目录”可保留（目录仍存在）；`EditorApp.ProjectOps.cs` 中输出目录/清理/构建配置读写检查。
- `tools/verify-all.ps1`：定位引擎入口、日志路径、参数透传/结果判定；`tools/StoneEngine.ConsoleVerify/Program.cs`：PLAYBUILD/EM/MB 安全包测试/断言迁移；`Editor.App.SelfCheck` 如触及输出路径。
- `StoneEngine.Editor.SelfCheck.csproj`/docs/README：如输出布局变更的说明与构建帮助。

**脚本模块**
- 若采用“Launcher 解包 + env key override”：`StoneEngine.Script` 仅需确认 `ScriptOptions.PackageKeyOverride` 生效路径；**不改 `.spak` 格式**。
- 若后续把 wrapped key 放进 `.spak`：`ScriptPackageFormat.cs` v2、`ScriptPackageReader.cs`、`ScriptPackageKeyLocator.cs`、`ScriptPackageBuilder.cs`、`ScriptManager.cs`。
- `ScriptProjectTemplateBuilder`/脚本 csproj 与作者区不变。

**文档**
- `docs/CodeWiki/17-play-and-layout.md`（§3.2/4.2/4.3/5/6）：输出/分发表述全面改；`11-script.md`（加密包/密钥/明文模式）；`12-tools.md`（verify-all/Scaffold）；`14-resources.md`（assets.json/运行期路径）；`15-editor.md`（Build UI/F5 输出）；`21-engine-module-config.md`（引擎包模块裁剪）；`README.md`/`20-startup-and-dragdrop.md` 等；新增本文。
- UI 文案与安全边界说明（缓存明文、客户端密钥限制）。

---

## 8. 兼容性矩阵与行为约定

| 场景 | 目标行为 |
|---|---|
| 正式 Release 构建 | 只产出三包（或过渡 Launcher+包），无明文 Content/Scenes/Scripts；脚本始终 `.spak` 加密；资产/引擎均加密。 |
| Editor F5 | 同样产出安全三包；Editor 启动引擎包（或 Launcher）而不是裸 Player；无明文输出；游戏数据/脚本与 Release 同格式；日志/存档在 userData（可由 Editor 传 `--log-dir` 到 Builds 外定向）。 |
| Editor F6（视口内预览） | 直接读工程作者区明文；不产出包、不改变；`ApplyScriptModuleScope` 等照旧。 |
| Headless `--build` | 与 F5 同产物；输出目录为三包；CI 可断言目录仅 3 文件、无明文目录。 |
| SelfContained | 引擎载荷含 .NET 运行时；Launcher 存根 single-file/自包含策略决定是否需要 .NET 8；脚本加密不再以自包含为前提（新 key 方案）。 |
| SingleFile | 仅允许无脚本工程；有脚本必须非单文件（Roslyn 需 DLL）；单文件引擎包仍是自解压 exe 内载荷。 |
| 模块裁剪 | 在明文 staging 完成后打包；引擎包只含启用模块；manifest/validator/Player 模块动态宿主不变；校验器继续双向检查。 |
| PruneUnusedAssets | 构建期照旧在 Content 上裁剪；包只含闭包；重写 assets.json；动态脚本风险 warning 不变。 |
| 缓存/增量 | 加密包缓存 + 原子替换；`BuildCacheSchema`/格式版本/模块签名进缓存键；不解包后硬链接旧输出；失败保留旧三包。 |
| 存档 | 不进包；userData 根；首次迁移旧 `Content/Saves`/旧缓存 Saves；升级保留；输出目录不再出现 Saves。 |
| 日志/验证 | player.log/validation.log 在 userData/logDir；verify-all/Editor 读取新路径；validation 仍校验解包后缓存+模块/包完整性。 |
| 旧工程 | `.smgproj` 可读；旧 `PlainFiles`/`Folder`/`EngineGamePackages` 构建配置迁移/提示；新构建安全模式；旧 `.spak` 编译 key 兼容。 |
| 旧输出/旧包 | 新 Player/Launcher 兼容旧明文输出与旧 `.sepkg/.segpkg` ZIP、旧 `.spak` + 编译 key；旧程序不能读新三包（版本升级提示）。 |
| 第三方反病毒/SmartScreen | 自解压 PE 追加载荷可能触发启发式；建议代码签名/WHQL 评估；加密引擎也会降低静态扫描可见性；需实测。 |

---

## 9. 分阶段实施计划与测试

### Phase 0 — 容器与密钥原型（不切构建）
- 实现 `SecurePackageFormat/Writer/Reader`、`PlatformPackageKey/WrappedKeyEnvelope`（新文件在 Packaging）；单元测试：加解密往返、tamper/索引篡改/错误 key/AAD 换包/路径越界/空目录/压缩/大文件随机访问、key wrap/unwrap。
- 为 `Launcher` 增加新格式识别（可先用独立测试程序调用，不改输出）。
- 验收：所有旧测试仍绿；新格式测试通过。

### Phase 1 — 运行时消费路径（旧构建仍可）
- Launcher：支持自解压 footer / `SEP2` 解包、解 `K_engine/K_assets/K_scripts`、缓存布局、传参/env、Saves 迁移/日志路径；保留旧 ZIP 分支。
- Player：env key override、`--log-dir`/`--save-root`、`MountLevelSlot` 修正、level/audio/icon 缓存路径核查；`--validate` 在缓存上工作。
- 用测试夹具生成最小加密引擎/资产/脚本包（可先用测试 harness，不必切正式 build），验证从三包启动、`--smoke/--shot/--validate`、模块裁剪、Saves/legacy。
- 验收：旧明文输出与旧包仍可启动；新包可启动；无回归。

### Phase 2 — 构建输出切换（PlayBuildService）
- 实现安全 `PlayBuildService` 流程与包缓存；资产 staging/预编译 shader；空 `.spak` 合法；`PlayBuildResult` 新字段；`PlayBuildPaths`/`ResolveFinalDirectory`；`BuildProfile`/`ProjectSettingsPanel` 移除明文发布选项；F5/PlayOps/Headless 适配；`verify-all`/`ConsoleVerify` 迁移；Saves 迁移；`ResolveFinalDirectory`。
- 先以隐藏 `PackagingMode=Secure` 与新测试并行，再默认切换；legacy 明文路径仅在测试/兼容模式保留（不暴露给用户）。
- 验收：Release/Headless/F5 输出无 `Content/Scenes/Scripts`；三包内容完整；实际启动/验证通过；模块裁剪后引擎包无禁用 DLL；旧工程构建迁移；文档更新。

### Phase 3 — 严格三文件 + F5 落地
- 单文件 Launcher 存根（框架依赖，后续可自包含）+ 自解压引擎包 footer 追加 → `<SafeName>.exe`；输出目录恰好三文件；F5 由引擎包启动；`PlayOps`/`verify-all` 适配；Auto-discovery/参数透传；清理旧 LauncherHost 目录依赖。
- 验收：`dir` 断言恰好 3 文件；双击/命令行启动；`--smoke/--shot/--validate/--gui-resize-test/--probe` 可经引擎包运行；无明文目录；F5 可用。

### Phase 4 — 加固/可选
- 每构建/CI 生成并编译 `K0` 到 Launcher/Player（替代固定混淆常量）；或按项目/安装实例化密钥；存根 self-contained 单文件；引擎缓存 ACL/清理策略；可选 VFS/内存化敏感 JSON 与按需资产；包签名/代码签名；移除 legacy 明文模式（仅保留旧输出只读兼容）。
- 性能：引擎解密/解压缓存耗时基线（~200MB 引擎包）、资产包解密/首次启动、F5 重复构建缓存命中；与旧流程对比。

### 测试清单（建议）
1. **单元**：包格式 roundtrip；错误 key/tamper/截断/索引篡改/AAD 跨包；路径穿越；空包/空脚本包；key wrap/unwrap；`ScriptPackageReader` 空包/旧包兼容。
2. **构建**：显式模块（含 task-9 MB 场景）→ 三包内容/引擎包无禁用模块；资产包不含 Saves/Scripts；`game.json`/build-info/EnabledModules/ScriptMode；deps 清理仍生效（引擎 staging）。
3. **输出约束**：输出目录仅三文件且无 `Content`/`Scenes`/`Scripts`/`game.json` 明文；构建失败/取消不破坏旧输出；旧 Saves 迁移；二次构建缓存命中与哈希变化。
4. **运行时**：从三包启动 Player/Launcher：`--smoke`、`--shot`、`--probe`、`--gui-resize-test`、`--validate`；场景/模板/关卡槽/着色器/音频/字体/GUI/动画/AI/粒子/瓦片地图/存档读写（至少要覆盖资产包内各类型代表资产）；模块禁用 DLL 不存在时 Player 模块宿主行为。
5. **安全**：无 key/错 key/篡改包/换 `.gpkg`/换 `.spak` 失败且报明确错误；校验器包级校验；缓存 `.ready` 校验；tamper 后不静默启动。
6. **兼容**：旧明文输出/旧 `.sepkg/.segpkg`/旧 `.spak` + embedded key；旧工程 `.smgproj` 构建；旧 Saves/旧日志；降级提示。
7. **工具**：`ConsoleVerify` 全绿；`verify-all.ps1` 通过（含 F5 build/Player smoke/gui-resize/probe）；`HeadlessBuild` CI 断言三包；`Editor --selfcheck` 不受影响；F5 实际启动（编辑器进程）。
8. **性能/体验**：首次启动缓存解包耗时、二次启动缓存命中、磁盘占用/清理；F5 迭代耗时；自包含/单文件体积；SmartScreen/杀软表现。

---

## 10. 风险、未决问题与决策建议

1. **“只输出三个包”的语义**：是否接受 `<SafeName>.exe` 作为引擎包+启动器？若不允许任何额外入口文件，三文件只能采用自解压引擎 exe；若可接受 Launcher/引擎包分开，则过渡期是 4+ 文件（或 LauncherHost 目录）。**建议目标：自解压引擎包 `<SafeName>.exe`；如工期不允许，先交付“Launcher + engine.epkg + .gpkg + .spak”，并明确文件数不满足严格验收。**
2. **运行期缓存明文**：B 方案会在 `%LOCALAPPDATA%` 留资产/引擎明文。是否接受？若要求“运行期也绝不出现可读资产”，需要 Phase 4 VFS，工程量大（§2.2）；建议先在需求中明确“输出目录无明文、运行缓存受控”的边界。工程缓存明文对脚本保护度的差距需向用户说明。
3. **平台密钥 `K0` 固定/构建期生成**：固定常量在公开仓库等于公开；若正式产品需更强，应在 CI 构建 Launcher 存根时注入构建/项目专属 `K0`，并接受 F5/预编译宿主与发布构建的密钥策略差异。无论如何，客户端加密边界必须写入文档/UI。
4. **脚本密钥传递**：env/命令行可见性；是否改为管道/继承句柄；脚本 key 放 `.gpkg` header 还是 `.spak` v2 自包含；Launcher 把 `.spak` 复制到资产缓存（简单）还是 Player 支持外部 `--script-package`（干净）。建议先走“复制 `.spak` + env override”，Phase 2/3 再考虑自包含 `.spak`。
5. **自解压引擎包的技术风险**：PE 追加数据/杀软误报；单文件 Launcher 需要 SDK/self-contained 存根；双击行为/自更新；`Environment.ProcessPath` 在单文件下定位自身文件；需要真实 Windows 上测试。若风险超预期，保留外置 engine 包 + Launcher（Launcher 本身仍可能是多文件，需单文件化以接近三文件）。
6. **单文件 / 自包含 / 脚本**：SingleFile 无法带 Roslyn DLL；安全模式三包中引擎包若 SingleFile 且工程有脚本 → 必须拒绝；需改 UI/Validate 文案。自包含引擎包的 Launcher 存根运行时依赖需决策（自包含存根成本）。
7. **旧测试迁移量**：`ConsoleVerify` PLAYBUILD/MB、`verify-all.ps1`、Editor PlayOps 都断言明文输出；需要同步改测试/工具，且保留 legacy 明文测试模式会长期增加双路径维护。建议明确“旧明文仅内部测试/旧输出兼容，不再作为发布配置”，并设删除时间点。
8. **Saves 路径与迁移**：userData 放哪里（LocalAppData vs Documents）、旧 Saves 迁移策略、Editor 自检中 `SaveRoot` 预期（`EditorApp.SelfCheck` 直接操作 `SaveSystem.SaveRoot` 与工程 SavesDir）需兼容；不要破坏编辑器作者区存档测试。
9. **材质/资产格式**：`.fx` 预编译与 mtime、`.mgfxo`/`.fx` 是否都在包、`FxEffectLoader`/`PlayShaderCompiler` 的 fail-open 改 fail-closed、`Image` 图标、MSDF 外部工具；需要在 Phase 1/2 逐项实测。
10. **未发现/需进一步审计的读盘点**：`Content.Load<SoundEffect>/Song`（`AudioClip.cs:77`、`MusicClip.cs:75` 可能走 MonoGame Content 目录，不在当前 `audio/assets` 列表）；`Tilemap` 的 `Setmx` 加载路径、Editor 专属读盘、`SceneDirector` 模板等；实施前用全仓 grep + 运行时验证补齐（本报告 §2.2 已列主要入口，不代表零遗漏）。
11. **现有 EngineGamePackages 的已知缺口**：`MountLevelSlotIfConfigured` 用 `AppContext.BaseDirectory`（旧分离包模式下就会找不到 Content），安全包改造应顺手修正；`PlayOps` 只支持裸 Player；`verify-all` 依赖 Player.exe；这些都计入 Phase 1/2 工作量。
12. **决策建议**：
   - 采纳 B（受控缓存）+ 平台密钥封装 + Launcher 统一解包；先做 Phase 0/1 原型验证密钥/解包/缓存/启动，再切 PlayBuildService（Phase 2）。
   - 与用户确认“三文件”是否允许自解压 exe 作为引擎包；若同意，按 Phase 3 目标实施；否则明确过渡形态。
   - 在 UI/文档中写明客户端加密边界与缓存明文事实；不要把“加密”宣传为不可逆 DRM。

---

### 附：一句话验收口径（建议）

> 正式构建/F5 输出目录中只有 `<SafeName>.exe`、`<SafeName>.gpkg`、`<SafeName>.spak` 三个文件（或明确批准的过渡形态），不存在 `Content/`、`Scenes/`、`Scripts/`、`game.json`、`game.ico` 等明文文件；包内无明文 key，资产/脚本/引擎均需对应包密钥才能读取；双击引擎包能启动游戏，存档/日志位于用户数据目录；旧明文输出与旧 `.sepkg/.segpkg/.spak` 仍可由新运行时只读兼容。
