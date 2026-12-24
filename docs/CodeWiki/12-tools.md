# 12. 工具与验证

仓库的工程配套工具集中在 `tools/`，覆盖无头回归、编辑器自检编排、存档/场景维护验证、Spine 导入、脚本打包、API 文档生成、着色器构建与独立瓦片地图编辑器。

## 环境与构建

- 仓库根 [Directory.Build.props](../../Directory.Build.props) 自动推导引擎根；只有引擎源码在检出目录外时才需覆盖 `STONE_ENGINE_ROOT`。
- `tools/stone-build-env.sh` 是构建环境辅助脚本（处理 Windows 路径/引擎根）；它会调整当前 shell 的 `PATH`，交互使用时注意后续 coreutils 命令是否仍可用。
- 着色器已接入构建期自动编译：`tools/StoneEngine.Shaders` 的共享 props/targets 将 `.fx` 编译为 `.mgfxo`。`tools/recompile-shaders.sh` 仅用于手工全量重编/诊断。
- 工具不自动属于两个主解决方案，首次使用前单独还原并构建其 csproj；瓦片地图编辑器使用自己的 `.sln`，并应重新 `dotnet restore`，避免沿用旧 MonoGame 依赖图。

## StoneEngine.ConsoleVerify（无头引擎回归）

`tools/StoneEngine.ConsoleVerify` 是首要的无窗口验证入口：覆盖数据往返、插值/缓动、输入、颜色、场景/组件生命周期、资源、存档、AI、Tilemap、GUI、模块裁剪、视频、骨骼与 Spine 转换链路。断言以 `PASS` / `FAIL` 输出，各子系统打印 `*_ALL_PASS` 聚合标记。

```powershell
dotnet restore tools\StoneEngine.ConsoleVerify\StoneEngine.ConsoleVerify.csproj
dotnet build tools\StoneEngine.ConsoleVerify\StoneEngine.ConsoleVerify.csproj -c Debug --no-restore
.\tools\StoneEngine.ConsoleVerify\bin\Debug\net8.0-windows\StoneEngine.ConsoleVerify.exe
```

- 普通模式执行全量断言；`--bench` 只跑骨骼动画基准（`SKELBENCH_*`），输出逐项中位数/预算/阻塞项，并以明确的 0/1 退出。
- 普通模式当前**即使日志中有 `FAIL` 也可能以退出码 0 结束**，脚本门禁必须解析 `^FAIL`、`FAILED=` 和未处理异常，不能只检查退出码。
- 当前工作树缺少历史 `templates/` 夹具，脚本文档引用检查（`SD*`）及依赖示例素材的 `P4V*` 项会报夹具缺失；此外综合检查应区分这些基线失败与新增回归。详见 [CONTRIBUTING](../../CONTRIBUTING.md#已知回归基线)。
- 测试文件按模块拆分（如 `AITests.cs`、`VideoTests.cs`、`SkeletalTests.cs`、`SkeletalBinaryTests.cs`、`SkeletonViewerTests.cs`、`SkeletalBench.cs`）；编辑器纯逻辑测试也在主验证程序中链接编辑器工程。

## StoneEngine.SelfCheck（一键自检）

`tools/StoneEngine.SelfCheck` 编排 ConsoleVerify、编辑器 `--selfcheck`、Player `--validate/--smoke`，统一超时、日志目录与退出码。

```powershell
# 先还原 Engine.sln / Editor.sln / ConsoleVerify，再执行；--build 使用 --no-restore
dotnet run --project tools\StoneEngine.SelfCheck -- --build

# 仅指定阶段与配置
dotnet run --project tools\StoneEngine.SelfCheck -- --engine --editor --configuration Release

# 单独检查最近一次 Play 输出（查找编辑器输出下的 Play 目录）
dotnet run --project tools\StoneEngine.SelfCheck -- --player
```

- `--all`（默认无参数或 `--m1` 兼容别名）启用 engine + editor + player；`--build` 先构建 Engine 解决方案、Editor 解决方案与 ConsoleVerify。
- 日志写入 `%TEMP%\StoneEngineSelfCheck\<时间戳>\`；进程退出码、日志中的 `FAIL`/`[SelfCheck] ... FAIL`/未处理异常或超时均判失败，退出码：全通过 0，否则 1。
- 编辑器阶段使用独立 `StoneEngine.Editor.SelfCheck` 工程并运行 `--selfcheck --smoke=90`，要求桌面会话。
- Player 阶段查找编辑器输出 `bin\<Config>\Play` 下最近一次 `StoneEngine.Player.exe`，运行 `--validate` 与 `--smoke=60`；找不到时跳过。当前主流发布是项目目录 `Builds\<Config>\<项目名>\` 的三件套，需用 `verify-all.ps1` 或直接启动游戏验证。
- 由于 ConsoleVerify 的夹具基线问题，当前检出直接运行一键自检可能返回失败；提交前应查看分项日志并说明原因。

## StoneEngine.Scaffold（维护与专项验证）

`StoneEngine.Scaffold` 只承担**无图形设备回归/维护**。游戏工程创建已统一到编辑器向导，`new`/`create`/`init`/`all` 已移除；误调用会提示使用编辑器并以非零退出，不会写盘。

```powershell
dotnet run --project tools\StoneEngine.Scaffold -- help
dotnet run --project tools\StoneEngine.Scaffold -- verify-save
dotnet run --project tools\StoneEngine.Scaffold -- verify-scene
dotnet run --project tools\StoneEngine.Scaffold -- verify-component-timing
```

| 命令 | 功能 |
|---|---|
| `help` | 列出支持的命令 |
| `setup` | 设置/打印当前进程的引擎根路径（诊断用） |
| `verify-save` | 存档端到端往返：宿主接线、结构/Guid/Transform、模块组件与派生节点、Skeletal 存档、跨对象引用回填、Tilemap 与自包含覆盖块、异步流水线、元数据、迁移等 |
| `verify-scene` / `verify-scene-destroy` | 清屏色继承/冻结显示语义；退出策略与销毁语义 |
| `verify-script-destroy` | 脚本销毁期上下文回退 |
| `verify-scene-property-kinds` / `verify-scene-property-flags` | `[SceneProperty]` 的标量/容器/嵌套与 `[Flags]` 枚举往返 |
| `verify-scene-frozen`、`verify-node-types`、`verify-sprite-pivot` | 冻结、节点类型与锚点规则 |
| `verify-sceneassets` / `verify-scene-graph` / `verify-scene-workspace` | `.scene.json`、组合场景图、工作区与引用改写 |
| `verify-component-timing` | 组件延迟初始化时序 |
| `verify-shaders` | 构建期着色器产物存在/非空/MGFX 魔数检查 |

`verify-save` 的装配断言会真实调用 `InitializeComponents()` 并核对 Core 的 `I*Initializer` 是否被宿主消费；不要用只手工 `new` 的 Registry/SaveSystem 代替它。验证纯逻辑时，不调用 `Run()` 就不会创建图形设备。

## StoneEngine.SpineImport（Spine 导入器与自测）

```powershell
dotnet run --project tools\StoneEngine.SpineImport -- --self-test

dotnet run --project tools\StoneEngine.SpineImport -- `
  --spine <input.skel|input.json> --out <output.skel> `
  [--spine-version 4.0|4.1|4.2|4.3] `
  [--atlas <input.atlas> --out-atlas <output.skatlas>] `
  [--skeleton-name <name>] [--report <report.txt>]
```

- 自动识别 JSON/二进制输入；`--spine-version` 校验/选择版本，二进制 4.0–4.3 支持范围不同（4.3 仍是基础子集，部分约束/时间轴能力按最新实现支持）。
- 输出为自研 Stone `.skel` JSON 与可选 `.skatlas`；工具输出转换报告（成功/跳过/警告/错误计数）并校验结果能被 `SkeletonJsonReader` 读回。
- 不依赖 Spine 官方/第三方运行时，不解析 `.spine` 工程；导入器只做格式转换，不是骨骼绑定/权重编辑器。严格/最佳努力、映射与支持粒度见 [26](26-spine-import.md) / [29](29-spine-binary-import.md)。
- 自测夹具在 `tools/StoneEngine.SpineImport/Fixtures/`，不依赖当前缺失的 `templates/`；退出码：0 成功，1 用法/自测失败，2 输入/转换/校验错误。

## 脚本与文档工具

- **`tools/StoneEngine.ScriptPackager`**：把运行时脚本目录打包为可加密分发的 `.spak`（配合 [11-script.md](11-script.md) 的 ScriptPackage 系列）。
- **`tools/ScriptApiDocGen`**：反射 `StoneEngine.Script`/`StoneEngine.Core` 的公开成员并刷新 [11-script-api.md](11-script-api.md) 中标记段；**不要手改 `generated` 段**。
  ```powershell
  dotnet run --project tools\ScriptApiDocGen -- --out docs\CodeWiki\11-script-api.md
  ```
  `--init` 仅在目标文档不存在时生成骨架；已有文档直接刷新标记段。
- **`tools/asmver.py`**：仅用标准库读取 .NET 程序集元数据，`python tools\asmver.py <dll>` 打印程序集名/版本，排查“请求版本”和输出目录实际 DLL 不一致。
- **字体/矢量辅助**：`otf2ttf.py`（内置字体转换）、`msdf-scan-charset.py`、`msdf-fix-pages.py`、`gen-msdf-subset.ps1`、`gen-msdf-font.ps1`（MSDF 字形子集与页修复）；只在改字体/字符集时使用。
- **`tools/verify-all.ps1`**：带一个可运行工程时执行联合验证，详见根 [CONTRIBUTING](../../CONTRIBUTING.md#验证)。

## StoneEngine.TilemapEditor（独立 WinForms 编辑器）

`tools/StoneEngine.TilemapEditor` 编辑 `.xml` 地图源并导出运行时 `.setmx`。`SetmxExporter` 复用引擎的 `XmlMapLoader.Construct` 与 `SetmxWriter.Write`，firstgid、层与路径处理与引擎一致。

- **依赖还原注意**：该工程不在 `StoneEngine.sln` 内，需单独 restore/rebuild。引擎依赖 `MonoGame.Framework.WindowsDX 3.8.*` 为浮动版本；如果旧依赖仍留在输出目录，首次导出 `.setmx` 调用引擎代码时可能抛 `FileNotFoundException`（打开/编辑画布不经过渲染代码，所以看起来正常）。处置：对本工程重新 `dotnet restore` 再构建。
- **无 GUI 导出**：`StoneEngine.TilemapEditor.exe --export <map.xml> <out.setmx>`，退出码 0/1，结果（失败时含异常）写到 `<out.setmx>.log`。它调用与菜单导出同一个 `SetmxExporter.Export` 链路。
- 编辑器侧的 `DependencyDiagnostics` 会把版本错配异常翻成中文处置提示。

## 示例工程与当前检出

当前工作树**不包含** `templates/` 目录；该目录在历史提交中曾提供示例/回归工程（如 AI、Tilemap、骨骼/视频演示），但在当前检出不参与构建，也不是项目创建入口。新项目由 [编辑器向导](21-engine-module-config.md) 创建。

- `.smgproj` 工程由编辑器“打开项目”后通过 F5 构建/运行；独立宿主示例才直接走自己的 csproj。
- 缺夹具时不要贸然删除验证断言；先按 [CONTRIBUTING](../../CONTRIBUTING.md#已知回归基线) 记录/分类，夹具迁移单独处理。
- 当前 CI 配置 [.github/workflows/ci.yml](../../.github/workflows/ci.yml) 仍列出部分历史示例工程的 restore/build 路径；这些路径在当前检出不存在。维护 CI 或恢复示例目录时应同步该配置并重新验证。
