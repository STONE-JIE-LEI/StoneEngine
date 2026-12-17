# 17. 独立 Play 运行与工程目录布局

> 关联：`15-editor.md`（编辑器）、`16-scene-graph.md`（组合场景）、`14-resources.md`（资产/发布）。

## 1. 目录与解决方案

```text
src/
├─ Engine/
│  ├─ StoneEngine.sln          # 引擎本体解决方案（19 个项目，含 Player）
│  ├─ StoneEngine.Utils/
│  ├─ StoneEngine.Core/
│  ├─ StoneEngine/             # L1 宿主 + 运行时
│  ├─ StoneEngine.Rendering/ … StoneEngine.Save/
│  └─ StoneEngine.Player/      # 独立运行宿主（编辑器 F5 的产物）
└─ Editor/
   ├─ StoneEngine.Editor.sln   # 只含编辑器项目
   └─ StoneEngine.Editor/
```

- 引擎解决方案**不含编辑器**；编辑器解决方案**不含引擎项目节点**，引擎项目通过
  `ProjectReference` 传递构建。
- 工具项目（`tools/StoneEngine.TilemapEditor` 以及 `tools/*`）
  保持独立解决方案，不进入 `src`。
- 仓库根 `Directory.Build.props` 会自动把 `STONE_ENGINE_ROOT` 推导为仓库根；
  `src/Engine`、`src/Editor` 各有 `global.json`（8.0.422）。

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
存档统一在 `Content/Saves`（构建保留、ZIP/游戏包排除）。

### 3.2 Play 输出

```text
<工程根>/Builds/<Debug|Release>/<项目名>/
├─ StoneEngine.Player.exe / .dll / .deps.json / .runtimeconfig.json
├─ StoneEngine.*.dll / MonoGame / SharpDX / runtimes/
├─ StoneEngineBuildTools/mgfxc/       # Play 构建期着色器编译包（Debug/Release 均投放）
├─ game.json
├─ build-info.json
├─ Content/                          # 工程 Content 全量副本（含 assets.json、.mgfxo、Saves/）
├─ Scenes/                           # 工程 Scenes 全量副本
└─ Scripts/                          # 工程 Scripts 全量副本（运行时 Roslyn 编译）
```

构建产物不再写进编辑器自己的 `bin/`；`Builds/` 位于**工程文件夹**下，
Debug/Release 分目录（`Builds/Debug`、`Builds/Release`），临时目录为
`Builds/<Config>/.staging/`。

- 整个目录可直接拷走/双击 `StoneEngine.Player.exe` 独立运行（框架依赖 .NET 8）。
- 构建采用「预检 → 暂存目录 → 校验 → 原子替换」：预检失败或构建失败时旧输出保持不变；
  二次构建保留 `Content/Saves/`。
- 输出目录被占用（游戏仍在运行/资源管理器锁）时返回明确错误，并把新构建留在 `.staging/`。

### 4.1 构建配置与预检（M1a）

- `.smgproj` 的 `BuildProfiles` / `ActiveBuildProfileName` 选择构建配置；当前字段：
  `Name`、`Version`、`ProductName`、`PruneUnusedAssets`、`SelfContained`、`SingleFile`、
  `ScriptMode`、`IconPath`、`PackageAsZip`。
- 编辑「运行设置」可编辑当前 profile 的版本/产品名/图标/裁剪/自包含/ZIP，并显示最近一次
  `BUILD_PASS/FAIL` 摘要。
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
  输出体积明显增大（实测 STEG_PROJ 约 236MB）。
- **单文件发布**：与自包含同时启用；产物主要是 `StoneEngine.Player.exe`，`build-info.singleFile`
  让校验器按单文件口径只要求 exe。**单文件暂不支持运行时脚本**（没有可供 Roslyn 引用的 DLL），
  构建期会直接拒绝“单文件 + Scripts/加密包”的组合。
- **脚本加密包**：`ScriptMode=EncryptedPackage` 时构建期生成 `.spak` 与临时密钥源，
  密钥源通过 `STONE_SCRIPT_PACKAGE_KEY` 编入 Player，不写入输出脚本目录；Player 读取
  `game.json` 的 `ScriptMode/ScriptPackageFile` 切到包模式。
- 当前预检结果按 scenes/scripts/assets.json 的路径+大小+mtime 做进程内缓存；
  **完整输出增量**：非自包含构建把上次输出中大小+mtime 未变的文件硬链接进 staging
  （日志“复制 N / 硬链接 M”），再原子替换。
- **ZIP/图标**：`PackageAsZip` 产出 `<项目名>.zip`（排除 Saves/）；`IconPath` 复制为
  `game.ico` 并写入 `game.json`，Player 用 `LoadImage + WM_SETICON` 应用窗口图标。

### 4.3 引擎包 / 游戏包分离（`Distribution=EngineGamePackages`）

- 构建正常输出之外再生成 `<输出>-packages/`：
  - `StoneEngine.Launcher.exe`（框架依赖启动壳）；
  - `engine.sepkg`：按工程模块配置裁剪后的引擎文件 + 依赖，入口 `StoneEngine.Player.exe`；
  - `<项目名>.segpkg`：`game.json` + `Content/Scenes/Scripts/build-info/game.ico`，入口 `game.json`。
- 包根 `package.json` 记录 kind/name/version/entry/fileCount/totalBytes；`StoneEngine.Packaging`
  负责创建、校验与 zip-slip 安全解压。
- Launcher 缓存：引擎按 SHA256 隔离；游戏按名字固定目录，更新包时保留 `Saves/`；
  启动 Player 时传 `--manifest <game>/game.json`，其余 `--validate/--smoke/--input-probe` 透传。
- Player 的 `EngineGame.RunningDirectory` 可指向游戏数据根，Content/Scenes/Scripts/存档
  都从游戏包目录读取（不依赖 exe 目录）；游戏包更新时 Launcher 保留旧 `Saves/`。
- 限制：Launcher 为框架依赖（需 .NET 8）；引擎包按工程 `EnabledModules` 过滤（含 BuildTools）；
  未启用模块的 DLL 不进入 `engine.sepkg`。模块裁剪与依赖闭包见
  [21-engine-module-config.md](21-engine-module-config.md)。

## 4. `game.json` 契约

```json
{
  "schemaVersion": 1,
  "projectName": "MyGame",
  "entryScene": "Scenes/MainScene.scene.json",
  "window": {
    "title": "MyGame",
    "virtualWidth": 1280,
    "virtualHeight": 720,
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
- 编辑器侧字段：`.smgproj` 的 `EntryScene`（相对 `Scenes/`）、`PlayWindow`（窗口设置）与
  `EngineSettings`（引擎级运行配置）。老工程缺字段时走默认值，不需要迁移。
- `EngineSettings` 由编辑器「运行 → 引擎设置...」面板维护；只存可写 `[SceneProperty]`，
  只读状态与编辑器专用状态不落盘。Player 在装载场景前应用。
- `EnabledModules` 是工程模块接入清单（`null` = 旧输出全量兼容）；构建写入有效闭包，
  Player 仅加载清单中启用的可选模块。
- `graphicsProfile` 支持 `HiDef`/`Reach`，仅 F5/Player 启动时生效；编辑器预览不重建图形设备。

### 4.4 构建缓存与耗时（2026-10-21）

- `PlayerPublish`：自包含 Player 按 PlayerHost 指纹 + 脚本密钥缓存，命中时直接从缓存硬链接；
- `ScriptPackages`：加密脚本包按脚本内容哈希复用 `.spak`/密钥源码；
- `EnginePackages`：引擎包按最终引擎文件指纹复用，避免每次 200MB ZIP；
- 上述缓存键都包含模块签名（`EngineModuleCatalog.GetSignature`）；单文件发布不支持显式模块子集裁剪。
- 构建日志输出 `[耗时]` 分段；
- 缓存目录 `%LOCALAPPDATA%\StoneEngine\BuildCache`；删除可强制冷构建；
- 同一工程实测：冷构建约 44s，热构建约 12s（含分发包）。
- 无组件注册表时跳过裁剪，避免 `Gui` 等自定义资产被误裁。

## 5. 校验与排障

- `StoneEngine.Player.exe --validate`：无图形设备校验宿主文件、入口场景、组合场景图、
  `Content/assets.json`、脚本目录、着色器产物；结果写 `validation.log`，成功 exit 0。
- `StoneEngine.Player.exe --smoke=N`：运行 N 帧后退出，写 `player.log`（用于宿主启动排障）。
- `StoneEngine.Player.exe --input-probe`：每 30 帧记录窗口焦点、`Horizontal` 轴与 A 键状态，
  用于排查“桌面运行输入不可用”（配合 `--smoke` 使用）。
- 编辑器控制台会输出构建日志、校验错误/警告与子进程退出码。
- 常见阻塞：场景无磁盘路径、子场景缺失、`.setmx` 流式无法保存、`PlayerHost` 缺失（重新构建编辑器）、
  输出目录被占用。

## 6. 验证入口

- `tools/StoneEngine.ConsoleVerify`：`PLAYBUILD_ALL_PASS` 覆盖入口解析、清单往返、输出目录、
  首次/二次构建、Saves 保留、失败不破坏旧输出、资产别名、窗口映射。
- 编辑器 `--selfcheck --smoke=90`：既有回归保持 0 FAIL。
- 人工：F5 构建并启动、Shift+F5 停止、F6 预览、双击输出目录 exe、Release 构建输出到 `bin/Release/Play`。
