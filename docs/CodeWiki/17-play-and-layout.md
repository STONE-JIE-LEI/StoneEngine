# 17. 独立 Play 运行与工程目录布局

> 关联：`15-editor.md`（编辑器）、`16-scene-graph.md`（组合场景）、`14-resources.md`（资产/发布）。

## 1. 目录与解决方案

```text
src/
├─ Engine/
│  ├─ StoneEngine.sln          # 引擎本体解决方案（23 个项目，含 Player、Packaging、Launcher）
│  ├─ StoneEngine.Utils/
│  ├─ StoneEngine.Core/
│  ├─ StoneEngine/             # L1 宿主 + 运行时
│  ├─ StoneEngine.Rendering/ … StoneEngine.Video/、StoneEngine.Skeletal/、StoneEngine.Save/
│  └─ StoneEngine.Player/      # 独立运行宿主（编辑器 F5 的产物）
└─ Editor/
   ├─ StoneEngine.Editor.sln   # 只含产品编辑器与 Editor.SelfCheck
   └─ StoneEngine.Editor/
```

- 引擎解决方案**不含编辑器**；编辑器解决方案**不含引擎项目节点**，引擎项目通过
  `ProjectReference` 传递构建。
- 工具项目（`tools/StoneEngine.TilemapEditor`、`ConsoleVerify`、`Scaffold`、`SpineImport`、`SelfCheck` 等）位于 `tools/`，不进入两个解决方案；瓦片地图编辑器有独立解决方案。
- 仓库根 `Directory.Build.props` 会自动把 `STONE_ENGINE_ROOT` 推导为仓库根；
  `src/Engine`、`src/Editor` 与工具目录按需使用 `global.json`（8.0.422）。

## 2. Play 语义

| 快捷键 | 模式 | 行为 |
|---|---|---|
| **F5** | 独立运行（权威） | 严格落盘工程快照 → 后台构建 → 启动独立 `StoneEngine.Player.exe` |
| **Shift+F5** | 停止独立运行 | 杀掉子进程（整棵进程树） |
| **F6** | 视口预览（调试） | 进程内预览；优先从落盘快照装载，未全部落盘时回退内存深克隆 |
| **Shift+F6** | 停止视口预览 | 停止预览并还原编辑场景 |

- **F5 前强制落盘**：场景（含子场景）、脏 `.setmx`、`Content/assets.json`、`.smgproj`。
  任一场景没有磁盘路径、子场景缺失/越出 `Scenes/`、瓦片地图无法保存时，**阻止构建**并给出原因。
- **运行进程只读输出目录**，不接触编辑器内存；编辑器可继续编辑，下一次 F5 才应用新改动。
- **F6 的冻结/时间缩放/存档测试**只作用于进程内预览；UI 文案统一写「视口预览」。
- **视口预览相机**：F6 默认使用场景主相机（与 F5/Player 行为一致）。「运行 → 视口预览使用编辑器相机作主相机」开启后，
  会话栈通过 `SceneManager.CameraOverride` 把编辑器自由相机作为 `ActiveCamera`（渲染、脚本与输入读取同一台）；
  预览运行中仍可用滚轮缩放、中键平移观察结果，视口角标显示「运行时预览 · 编辑器相机」。该选项随工程保存，
  运行期间可随时切换；退出预览恢复编辑取景，F5 独立运行与发布产物不受影响。
- **引擎设置只在 F6/F5 运行期应用**：F6 开始时快照编辑态并应用工程配置，停止后恢复；
  编辑器编辑态不会被 `SceneManager.ScenesEnabled=false` 等运行配置冻结。
- 独立运行与编辑器是两个窗口，输入焦点天然隔离，不再有“点面板同时驱动游戏”的穿透问题。

## 3. 输出目录
### 3.1 工程输入布局

```text
<工程根>/
├─ MyGame.smgproj
├─ Data/{Scenes,Content}
├─ CSharpProject-NET8.0/{Scripts,bin,obj,*.Scripts.csproj,*.Scripts.slnx}
└─ Builds/{Debug,Release}
```

构建读取 `Data/Scenes`、`Data/Content`、`CSharpProject-NET8.0/Scripts`；
玩家存档位于 `%LOCALAPPDATA%\StoneEngine\Games\<项目名>\Saves`（不进三包）。

### 3.2 Play 输出

```text
<工程根>/Builds/<Debug|Release>/<项目名>/
├─ <项目名>.exe                       # 引擎包：单文件 Launcher 存根 + 加密 SEP2 引擎载荷 + footer；双击即启动
├─ <项目名>.gpkg                      # 游戏资产包：game.json/build-info/game.ico/Content/Scenes（SEP2 加密）
└─ <项目名>.spak                      # 脚本包：仅脚本源（加密，K_game 与资产包一致）
```

构建产物不再写进编辑器自己的 `bin/`；`Builds/` 位于**工程文件夹**下，
Debug/Release 分目录（`Builds/Debug`、`Builds/Release`），临时目录为
`Builds/<Config>/.staging/`。

- 整个目录只有这三个文件，可直接拷走/双击 `<项目名>.exe` 独立运行（Launcher 为框架依赖，需 .NET 8）。
  不再生成 `Content/`、`Scenes/`、`Scripts/`、`game.json`、`Player.exe` 等明文文件；明文仅存在于构建期临时工作目录，构建结束即清理。
- 构建采用「预检 → 暂存目录 → 校验 → 原子替换」：预检失败或构建失败时旧三包保持不变；
  旧明文输出的 `Content/Saves` 在替换前迁移到用户存档目录（不覆盖已有新存档）。
- 输出目录被占用（游戏仍在运行/资源管理器锁）时返回明确错误，并把新构建留在 `.staging/`。

### 4.1 构建配置与预检（M1a）

- `.smgproj` 的 `BuildProfiles` / `ActiveBuildProfileName` 选择构建配置；当前字段：
  `Name`、`Version`、`ProductName`、`PruneUnusedAssets`、`SelfContained`、`SingleFile`、
  `ScriptMode`、`IconPath`、`PackageAsZip`。其中 `ScriptMode`/`Distribution` 为旧工程兼容字段，
  新构建一律按加密三包执行，UI 不再提供明文脚本/普通文件夹输出。
- 编辑「运行设置」可编辑当前 profile 的版本/产品名/图标/裁剪/自包含/ZIP，并显示最近一次
  `BUILD_PASS/FAIL` 摘要；「运行 → 引擎设置 → 渲染 → 渲染分辨率」控制世界层渲染分辨率。
- 构建前预检：
  - 入口/子场景图完整；
  - `Content/assets.json` 可解析；
  - 场景节点/组件按 `[SceneProperty(AssetType)]` 扫描资产引用；缺失纹理/音频/字体/
    TileMap/动画/状态机为 Error，缺失 Shader 为 Warning；
  - 脚本用 Roslyn 预编译，失败直接阻止构建；
  - 统计未引用资产（M1a 只报告，不裁剪）。
- 构建报告包含场景数、资产数、引用数、未引用数、脚本数、输出文件数/体积/耗时；
  同时写入控制台与设置面板摘要，`build-info.json` 含 profile/version/product/icon。

### 4.2 资源裁剪与自包含发布（M1b）

- **裁剪未引用资源（实验性）**：默认关闭。开启后按场景资产引用做保守依赖闭包：
  直接引用、`assets.json`、动画/状态机/Tilemap/Sepa 同目录、文本中出现的已知资产名；
  输出时重写 `assets.json` 并只复制闭包文件。脚本动态拼接的资源名无法静态扫描，需实测。
- **自包含发布（win-x64）**：默认关闭。开启后调用
  `dotnet publish -r win-x64 --self-contained true`，从 `StoneEngine.Player.csproj` 生成宿主；
  自动补 `StoneEngineBuildTools/mgfxc` 供工程着色器编译。需要本机 .NET SDK 与 Player 源码，
  输出体积明显增大；自包含文件进入加密引擎包。
- **单文件发布**：与自包含同时启用；产物会被包进加密引擎包。**单文件暂不支持运行时脚本**（没有可供
  Roslyn 引用的 DLL），构建期会直接拒绝“单文件 + 脚本”的组合。
- **脚本加密包**：每次构建都会生成 `.spak`（空脚本也产出合法空包），与资产包共用随机 K_game；
  K_game 用平台密钥 K0 包装在 `.gpkg` header，由 Launcher 运行时经环境变量传给 Player（不编译进 Player）。
  Player 读取 `game.json` 的 `ScriptMode=EncryptedPackage/ScriptPackageFile=scripts.spak`，脚本源码仅在内存解密。
- 当前预检结果按 scenes/scripts/assets.json 的路径+大小+mtime 做进程内缓存；
  明文工作目录内仍使用非自包含 PlayerHost 的增量复制/硬链接，随后加密打包；最终目录是三包，
  每次构建按 EnginePayloads/GamePackages/ScriptPackages 缓存复用，输出仍原子替换。
- **ZIP/图标**：`PackageAsZip` 产出 `<项目名>.zip`（只压缩三包，位于三包目录旁）；`IconPath` 进入
  资产包成为 `game.ico` 并写入 `game.json`，Player 用 `LoadImage + WM_SETICON` 应用窗口图标。

### 4.3 受保护三包（所有构建与 F5）

- 每次 `PlayBuildService.Build`（F5、Headless `--build`、Release、verify-all）都产出三个文件，
  不再输出普通文件夹形态、`.segpkg`/`.sepkg` 旧 ZIP 包或 `<输出>-packages/`：
  - `<项目名>.exe`：单文件 Launcher 存根 + 追加的 SEP2 加密引擎载荷 + SEFX footer，可直接双击；
  - `<项目名>.gpkg`：SEP2 加密游戏资产包，含 `game.json`、`build-info.json`、`game.ico`、
    `Content/**`（无 `Saves`）、`Scenes/**`，**不含**脚本/引擎文件；
  - `<项目名>.spak`：脚本包，只含脚本源（与资产包共用 K_game）。
- 加密：SEP2 为 AES-256-GCM 认证加密容器（分块流式）；每次构建随机 K_game 并用平台密钥 K0
  包装在 `.gpkg` header；引擎载荷用 K0；`.spak` 用 K_game。K0/密钥在客户端终可被提取，边界是
  防止发布物被随手解压/阅读，不抵御内存 dump 或逆向，详见 [22-secure-packaging.md](22-secure-packaging.md)。
- 运行时：Launcher 读自身 footer → 解密引擎到 `%LOCALAPPDATA%\StoneEngine\Packages\engine\...`；
  用 K0 解包 K_game → 解密资产到 `...\games\<Name>\assets-<hash16>`（更新包时保留 Saves 缓存）；
  把 `.spak` 放到资产缓存 `scripts.spak`，启动缓存里的 `StoneEngine.Player.exe --manifest <cache>/game.json`，
  透传 `--validate/--smoke/--shot/--probe/--gui-resize-test/--no-ui/--input-probe/...`。
- 存档与日志：`%LOCALAPPDATA%\StoneEngine\Games\<项目名>\Saves` 与 `...\Logs`（Launcher 传 `--save-root/--log-dir`）；
  不进三包、不写构建输出。旧明文输出的 `Content/Saves` 在首次安全构建替换前迁移。
- 模块裁剪在明文临时工作目录完成后再加密：引擎包按 `EnabledModules` 过滤（含 BuildTools），
  未启用模块的 DLL/PDB/XML 与独占第三方不会进入引擎包。模块裁剪与依赖闭包见
  [21-engine-module-config.md](21-engine-module-config.md)。`--validate` 在解包后的资产缓存上运行，
  同时校验宿主缓存模块 DLL 与 `EnabledModules` 双向一致。
- 旧兼容：启动器保留 `--engine old.sepkg --game old.segpk` 旧明文 ZIP 包的只读启动分支；旧 `--manifest`
  明文 Player 模式仍可用于开发/自检；旧 Launcher 不能读取新三包。`SingleFile` + 有脚本仍拒绝。

## 4. `game.json` 契约

```json
{
  "schemaVersion": 1,
  "projectName": "MyGame",
  "entryScene": "Scenes/MainScene.scene.json",
  "window": {
    "title": "MyGame",
    "windowWidth": 1024,
    "windowHeight": 768,
    "adapterMode": "LetterBox",
    "allowResizing": true,
    "vsync": false,
    "targetFrameRate": 60,
    "fullScreen": false,
    "hardwareModeSwitch": false,
    "graphicsProfile": "HiDef"
  },
  "scriptMode": "EncryptedPackage",
  "scriptPackageFile": "scripts.spak",
  "enabledModules": ["rendering", "script", "resources"],
  "rendering": {
    "renderResolutionMode": "Native",
    "renderResolutionScale": 1.0,
    "renderResolutionHeight": 720
  },
  "engineSettings": {
    "version": 1,
    "components": {
      "StoneEngine.Physics.PhysicsController": {
        "Gravity": { "X": 0, "Y": 313.6 },
        "Enabled": true
      },
      "StoneEngine.Particles.ParticleWorld": {
        "ParticlesEnabled": true,
        "EmissionScale": 1.0
      }
    }
  },
  "sourceProject": "D:/.../MyGame.smgproj",
  "builtAtUtc": "2026-10-17T..."
}
```

- `entryScene` 必须是输出根下的相对路径；禁止绝对路径与 `..`。
- 编辑器侧字段：`.smgproj` 的 `EntryScene`（相对 `Scenes/`）、`PlayWindow`（初始窗口设置：`WindowWidth/Height` + 窗口行为；
  `VirtualWidth/Height` 已为只读派生 `= WindowWidth/Height`、不写盘，旧值忽略）、`Rendering`（渲染设置，含 task-20 的渲染分辨率）
  与 `EngineSettings`（引擎级运行配置）。老工程缺字段时走默认值，不需要迁移。
- **虚拟/缓冲=实际窗口（task-20）**：Player 启动后 `VirtualResolution` 随实际窗口/后备缓冲同步（`AutoVirtualResolution=true`；
  resize/全屏/程序化改 BackBuffer 均跟随）；`VirtualResolution`/`AdapterMode`/缓冲区大小不再有独立配置入口。
- **渲染分辨率**：`game.json.rendering.renderResolutionMode`（`Native`/`Scale`/`FixedHeight`）、`renderResolutionScale`（0.25–4.0）、
  `renderResolutionHeight`（≥180）。只影响世界层离屏 RT；UI 后置叠加、不进入世界 RT、不受渲染分辨率影响
  （Player GUI 以 `.gui` 的 `DesignWidth/Height` 为布局画布，经 Desktop 呈现变换缩放到实际窗口）；Player 构造时经 `RenderingSettingsSnapshot.ApplyTo`
  在 `RenderManager` 构造前应用。详见 `23-render-resolution.md`。
- `EngineSettings` 由编辑器「运行 → 引擎设置...」面板维护；只存可写 `[SceneProperty]`，
  只读状态与编辑器专用状态不落盘。Player 在装载场景前应用。
- `EnabledModules` 是工程模块接入清单（`null` = 旧输出全量兼容）；构建写入有效闭包，
  Player 仅加载清单中启用的可选模块。
- `graphicsProfile` 支持 `HiDef`/`Reach`，仅 F5/Player 启动时生效；编辑器预览不重建图形设备。

### 4.4 构建缓存与耗时（2026-10-21）

- `PlayerPublish`：自包含 Player 按 PlayerHost 指纹与发布参数缓存，命中时直接从缓存复用（三包不再依赖编译进 Player 的脚本密钥）；
- `ScriptPackages`：加密脚本包按脚本内容哈希 + 模块 scope + K_game 复用 `.spak`；
- `GamePackages`：加密资产包按稳定 manifest + 资产内容指纹 + 模块签名复用 `.gpkg`（连同 K_game 包装）；
- `EnginePayloads`：加密引擎载荷按最终引擎文件指纹 + 模块签名复用 `.sep2`，再追加到单文件 Launcher 存根；
- 上述缓存键都包含模块签名（`EngineModuleCatalog.GetSignature`）；单文件发布不支持显式模块子集裁剪。
- 构建日志输出 `[耗时]` 分段；
- 缓存目录 `%LOCALAPPDATA%\StoneEngine\BuildCache`；删除可强制冷构建；
- 引擎/资产/脚本包复用命中时仅重新拼接 exe + 原子替换；无命中时重新加密对应包。
- 无组件注册表时跳过裁剪，避免 `Gui` 等自定义资产被误裁。

## 5. 校验与排障

- 安全三包入口：`<项目名>.exe --validate` / `--smoke=N` / `--shot=<png>` / `--probe` / `--gui-resize-test` 等
  参数由 Launcher 透传给解包缓存中的 Player；`--cache`、`--log-dir`、`--save-root` 可隔离验证数据。
- 旧明文/开发模式仍可 `StoneEngine.Player.exe --validate`：校验宿主文件、入口场景、组合场景图、
  `Content/assets.json`、脚本目录、着色器产物；结果写 `validation.log`，成功 exit 0。
- `--smoke=N`：运行 N 帧后退出，写 `player.log`（package 模式位于 `--log-dir`，默认用户数据 Logs）。
- `--input-probe`：每 30 帧记录窗口焦点、`Horizontal` 轴与 A 键状态，
  用于排查“桌面运行输入不可用”（配合 `--smoke` 使用）。
- 编辑器控制台会输出构建日志、校验错误/警告与子进程退出码。
- 常见阻塞：场景无磁盘路径、子场景缺失、`.setmx` 流式无法保存、Launcher 存根缺失（重新构建编辑器）、
  输出目录被占用；包模式下还可传 `--cache <dir>` 定位解包缓存与 `launcher.log`。

## 6. 验证入口

- `tools/StoneEngine.ConsoleVerify`：`PLAYBUILD_ALL_PASS` 覆盖三包输出恰 3 文件且无明文、SEP2/SPAK 解密与篡改、
  K_game 包装、模块裁剪、Saves 迁移、三包缓存复用、失败不破坏旧三包、资产别名、窗口映射。
- 编辑器 `--selfcheck --smoke=90`：既有回归保持 0 FAIL。
- 人工：F5 构建并启动、Shift+F5 停止、F6 预览、双击输出 `<项目名>.exe`；`verify-all.ps1` 使用 `--log-dir/--save-root`
  隔离验证数据并读取缓存中的 `player.log`。
