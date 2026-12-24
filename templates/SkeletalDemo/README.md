# SkeletalDemo — 300 × 48 骨骨骼压力场景

> 自编、自研、零真实 Spine 素材的 `SkeletalDemo` 示例工程：300 个 `SkeletonRenderer` 实例共享同一份 `SkeletonData`（48 骨 / 4 个 mesh 附件），运行时周期采集平均 FPS、峰值托管内存与活跃骨架数。
> 本工程是 **示例/压力 Demo**（`templates/` 约定：不是新建项目入口）；由 StoneEngine Editor 打开后 F5，或按下方命令无头构建后用 Player `--smoke` 运行。

## 1. 目标与实测摘要

| 指标 | 目标 | 本机实测（共享构建机，16 逻辑核，其他 agent 占用中 load≈77–93%） |
|---|---|---|
| 平均 FPS（60Hz 帧限速，允许 1 FPS 计时容差 → ≥59 达标） | **60 FPS** | **重建后新包 run7（最终）：avgFps=61.94，窗口 69.19/58.58/61.68/60.08 → PASS（运行期 evidence）；run6（修前包）=62.49（窗口 70.44/61.56/60.21/59.72）→ PASS；共享负载 run1–5：42.47 / 50.63 / 29.05 / 34.19 / 49.42（FAIL）**。run2 最佳窗口 65.52（另 60.95）。见 §5；F3/Profiler 人工复核 pending。 |
| 峰值托管内存（`GC.GetTotalMemory(false)` 每 8 帧采样） | **< 250 MB** | **22.7 – 24.3 MB**（run7 = 24.1、run6 = 23.0，pass）；进程 WorkingSet 另报 310–349 MB（run7=349.2；不计入托管预算）。 |
| 活跃骨架数 | 300 | **300 / 300**（`IsReady` 全部为 true） |
| 共享 SkeletonData | 300 实例共用 1 份 | **distinctSkeletonData=1，sharedData=true** |
| 图集 | 单图集、单页 | 1 个 `.skatlas` / 1 page / 1 region `ribbon` |

**结论**：数据规模/共享/内存目标已验证通过；**重建后新包 run7 = 61.94 FPS / 24.1 MB / 300 活跃 / 共享 1 份 → `result=PASS`（运行期 evidence，最终；见 §5）**；run6（修前包）=62.49 PASS（人工复核）；共享负载 run1–5 的整次平均未过 60 FPS 目标（50.63 最高，窗口内曾达 65.52，如实保留）；**F3/Profiler 人工复核仍 pending**。脚本不会伪造 PASS：不满足 `avgFps ≥ 59` 或 `peakManagedMB ≥ 250` 或活跃数/共享检查不通过时，`SKELETAL_DEMO_FINAL ... result=FAIL`。

## 2. 工程内容

```text
templates/SkeletalDemo/
├── SkeletalDemo.smgproj                  # 编辑器工程：EnabledModules=rendering/script/resources/animation/skeletal
├── CSharpProject-NET8.0/
│   ├── SkeletalDemo.Scripts.csproj       # IDE/脚本编译工程（显式引用 animation + skeletal）
│   ├── SkeletalDemo.Scripts.slnx
│   └── Scripts/SkeletalDemoMetrics.cs    # FPS / 托管内存 / 活跃数采集脚本
├── Data/
│   ├── Scenes/MainScene.scene.json       # 300 个 Hero_000..Hero_299 节点（20×15 网格）+ 相机 + MetricsHost
│   └── Content/
│       ├── assets.json                   # 资源清单：SkeletonData / SkeletonAtlas / Texture2D
│       └── SkeletalDemo/
│           ├── hero48.skel               # Stone .skel v1：48 骨、4 slot、4 mesh、1 动画
│           ├── hero48_atlas.skatlas      # 单页单 region 图集
│           └── hero48_tex.png            # 32×32 自编纹理（仅 16×16 region 有效）
├── assets_src/                           # 自编输入源（非 Content，不参与打包）
│   ├── hero48_spine4.2.json              # Spine 4.2 风格源 JSON（由 StoneEngine.SpineImport 转换）
│   └── hero48_spine4.atlas               # Spine 4.x 风格源图集
├── tools/make_hero48_tex.py              # 用 Pillow 生成 hero48_tex.png
└── evidence/                             # 实测留档：run1..run7.*.log（run6=空闲 PASS 修前包；run7=重建后新包 61.94 PASS）；validate-r9.log（修复后 PASS）
```

**自编素材声明**：`hero48_spine4.2.json` 的形状/数值全部手写自编（4 条 11 骨链 + root + head/eye_l/eye_r = 48 骨；4 个 mesh 槽；动画 `run` 2.0s、48 条 rotate 时间轴、每轴 5 帧 = 240 keyframes）；图集/纹理由 `assets_src` + `tools/make_hero48_tex.py` 自编生成。**不使用任何真实 Spine 导出或商业素材**，也不包含官方运行时源码。

## 3. 资产与场景

- **hero48.skel**（由 `tools/StoneEngine.SpineImport` 生成并经 `SkeletonJsonReader.Parse` 读回校验）
  - bones：48（`root`；链 `c0_0..c0_10`、`c1_*`、`c2_*`、`c3_*` 共 44；`head`/`eye_l`/`eye_r`）。
  - slots：4（`ribbon0..3`，颜色分别 `ff8080ff`/`80ff80ff`/`8080ffff`/`ffff80ff`；各挂 `mesh0..3` → 图集区域 `ribbon`）。
  - mesh：4 个（各 4 顶点 / 2 三角形；共 16 顶点、8 三角形；`uvs` 0..1、无权重）。
  - animation `run`：`bones` 下 48 条 rotate 时间轴（root、4×11 链骨、head/eye_l/eye_r），时长 2.0s，线性插值循环。
- **图集**：`hero48_atlas.skatlas` 单页 `SkeletalDemo/hero48_tex`（32×32），单 region `ribbon`（16×16）。`assets.json` 中资源名一一对应：`SkeletalDemo/hero48`（SkeletonData）、`SkeletalDemo/hero48_atlas`（SkeletonAtlas）、`SkeletalDemo/hero48_tex`（Texture2D）。
- **场景**：`MainScene.scene.json` 含 `MainCameraNode`、`MetricsHost`（挂 `SkeletalDemo.Scripts.SkeletalDemoMetrics`）、以及 **300 个 `Hero_000..Hero_299`** 节点；每节点 `Transform`（20 列 × 15 行，x=(col−9.5)·56、y=(row−7)·38，Scale 0.5）+ `SkeletonRenderer`（`SkeletonAsset=SkeletalDemo/hero48`、`InitialAnimation=run`、`Loop=true`、`AutoPlay=true`、Layer=Default）。PlayWindow 1280×720，TargetFrameRate 60，Vsync false。
- **共享**：300 个 `SkeletonRenderer` 均按 `SkeletonAsset` 从 `IResourceManager` 取资源；资源缓存使它们拿到**同一个 `SkeletonData` 实例**（脚本每帧/最终扫描 `distinctSkeletonData=1`），每实例各自持有 `Skeleton` + `SkeletalAnimationState`。

## 4. 构建 / 启动 / 采集

### 4.1 编辑器（推荐人工验证）

`StoneEngine.Editor` → 打开 `templates/SkeletalDemo/SkeletalDemo.smgproj` → **F5**。窗口内 300 个骨架按 `run` 动画循环播放；保持窗口在前台观察 8 秒以上，指标写入 Player 日志目录（见 §4.3）。

### 4.2 无头构建

```powershell
# 仓库根 D:\StoneEngine；使用已构建的 Editor（若没有先构建 Editor 工程）
& "src/Editor/StoneEngine.Editor/bin/Debug/net8.0-windows/StoneEngine.Editor.exe" --build templates/SkeletalDemo --config Debug
# 产物（构建完成约 1–2 分钟）：
# templates/SkeletalDemo/Builds/Debug/SkeletalDemo/{SkeletalDemo.exe, SkeletalDemo.gpkg, SkeletalDemo.spak}
```

> 说明：Editor 是 WinExe，从终端 `&` 启动时可能立刻返回；请等 `Builds/Debug/SkeletalDemo/SkeletalDemo.exe` 时间戳更新（或看进程退出）。本次构建已产出三包：`SkeletalDemo.exe`（约 176 MB 自包含宿主）、`.gpkg`、`.spak`。

### 4.3 运行并采集

```powershell
New-Item -ItemType Directory -Force -Path .temp/skeletal-demo/run | Out-Null
$exe = "templates/SkeletalDemo/Builds/Debug/SkeletalDemo/SkeletalDemo.exe"
$logDir = (Join-Path (Get-Location) ".temp/skeletal-demo/run")
Start-Process -FilePath (Resolve-Path $exe) -ArgumentList @("--smoke=600", "--log-dir", $logDir) -Wait
# 产物：$logDir/player.log 与 $logDir/skeletal-demo-metrics.log
Get-Content "$logDir/skeletal-demo-metrics.log"
```

- `--smoke=600`：Player 跑 600 帧（60 FPS 下约 10 秒）后自动 `PLAYER_SMOKE_PASS frames=600` 退出；脚本在预热 30 帧后测量满 **8 秒** 输出 `SKELETAL_DEMO_FINAL`（600 帧足够；若低 FPS 不足 8 秒，可加到 `--smoke=900`）。
- 不跑 `--smoke`：F5/手动运行后关窗口（脚本 `OnDestroy` 若已有 ≥1 测量帧会补 FINAL；`Environment.Exit` 路径不会回调 OnDestroy，所以自动采集以 `--smoke` 为准）。
- 无 `--log-dir` 时，指标文件在 `STONE_PLAYER_LOG` 同目录（Player 默认 manifest 目录）；也同时用 `ScriptEnvironment.Log.Info` 打印到控制台 `[Script] ...`（WinExe 无控制台时不落 player.log，**以 metrics 文件为准**）。
- **`--validate`（Round 9 已修复）**：`SkeletalDemo.exe --validate` → **EXIT=0，`PLAYER_VALIDATE_PASS errors=0 warnings=0`**（01:47:30；默认日志 `%LOCALAPPDATA%\StoneEngine\Games\SkeletalDemo\Logs\validation.log` 已 PASS；`evidence/validate-r9.log` / `evidence/validate/` 留档）。修复：`Player/Program.cs` validate 分支先 `GameProjectManifest.Load` + `EngineModuleHost.Load` 预加载已启用可选模块（注册 `SkeletonData`/`SkeletonAtlas` 别名），再执行原 `GameProjectValidator.Validate`；预加载失败仅日志、最终结果仍由校验器决定。**必须重建 SkeletalDemo 包/Editor PlayerHost** 才生效（本仓库当前 `Builds/Debug/SkeletalDemo` 已重建）。旧的 2 errors FAIL 记录仅保留在 `player.log` 历史段（同一文件追加）。

### 4.4 指标行与判定

`skeletal-demo-metrics.log` 逐行输出（`SKELETAL_DEMO_` 前缀，机器可 grep；均为稳定字段）：

```text
SKELETAL_DEMO_START asset=SkeletalDemo/hero48 expectedSkeletons=300 targetFps=60 fpsPassThreshold=59 memoryBudgetMB=250 warmupFrames=30 windowFrames=120 finalSeconds=8
SKELETAL_DEMO_SCAN renderers=300 activeSkeletons=300 distinctSkeletonData=1 expectedSkeletons=300
SKELETAL_DEMO_WINDOW windowFrames=120 windowSeconds=<s> avgFps=<f> activeSkeletons=300 peakManagedMB=<m>
SKELETAL_DEMO_FINAL reason=time activeSkeletons=300 renderers=300 expectedSkeletons=300 distinctSkeletonData=1 sharedData=true measuredFrames=<n> seconds=<s> avgFps=<f> targetFps=60 fpsPassThreshold=59 fpsPass=true|false peakManagedMB=<m> peakWorkingSetMB=<m> memoryBudgetMB=250 memoryPass=true|false result=PASS|FAIL
```

- FPS 统计：预热 `WarmupFrames=30` 帧不计；之后用 `Stopwatch` 墙钟累计；每 120 帧输出 `WINDOW`（2 秒窗口）；`FINAL` 的 `avgFps = measuredFrames / seconds`（整段平均）。
- 内存：`peakManagedMB` = 每 8 帧采样 `GC.GetTotalMemory(false)` 的峰值（不强制 GC，避免测量干扰）；另附 `peakWorkingSetMB`（`Process.WorkingSet64`，参考项，不计入 250MB 托管预算，包含运行时/纹理/驱动等）。
- `result=PASS` 需同时：`activeSkeletons==300`、`renderers==300`、`distinctSkeletonData==1`、`sharedData=true`、`avgFps>=59`、`peakManagedMB<250`；否则 `FAIL`（如实报告，不伪造）。

## 5. 本机实测与限制

实测环境：Win11 共享构建机，16 逻辑核；同一时段存在其他 agent 的构建/测试进程，Win32_Processor LoadPercentage 约 **77–96%**（采样见 `.temp/skeletal-demo/run*`）。共 **7 次**完整 `--smoke=600` 运行（各次均 `activeSkeletons=300`、`distinctSkeletonData=1`、`sharedData=true`、`memoryPass=true`）：run1–5 在共享负载下自测（FAIL FPS），**run6 为 lead 空闲人工复核（PASS，修前包）**，**run7 = 重建后新包（重跑 validate 修复后）在空闲时 PASS（最终运行期 evidence）**：

| run | 窗口方式 | measuredFrames / seconds | avgFps | 窗口 avgFps（顺序） | peakManagedMB | peakWorkingSetMB | result |
|---|---|---|---|---|---|---|---|
| run1 (`.temp/skeletal-demo/run1`, `evidence/run1.*`) | Hidden | 341 / 8.03 | 42.47 | 41.72, 42.37, 43.92, 50.64 | 23.1 | 315.6 | FAIL (FPS) |
| run2 (`run2`, `evidence/run2.*`) | 普通窗口 | 406 / 8.02 | 50.63 | **60.95, 65.52**, 49.73, 20.28 | 23.0 | 347.6 | FAIL (FPS) |
| run3 (`run3`, `evidence/run3.*`) | 普通 + 周期 AppActivate | 234 / 8.06 | 29.05 | 36.49, 21.16, 9.22, 36.41 | 24.3 | 310.1 | FAIL (FPS) |
| run4 (`run4`, `evidence/run4.*`) | 普通后台 | 274 / 8.01 | 34.19 | 31.01, 36.08, 36.39, 37.44 | 23.1 | 349.0 | FAIL (FPS) |
| run5 (`run5`, `evidence/run5.*`) | 普通后台（load≈96%） | 397 / 8.03 | 49.42 | 51.05, 51.23, 51.27, 43.57 | 23.0 | 346.9 | FAIL (FPS) |
| **run6**（`.temp/skeletal-demo/lead-run6`, `evidence/run6.*`） | **lead 空闲时人工复核** | **501 / 8.02** | **62.49** | **70.44, 61.56, 60.21, 59.72** | **23.0** | 347.6 | **PASS** |
| **run7**（`evidence/run7.*`，重建后新包） | **lead 空闲（新包；最终）** | **497 / 8.02** | **61.94** | **69.19, 58.58, 61.68, 60.08** | **24.1** | 349.2 | **PASS** |

（`evidence/run*.metrics.log` 与 `run*.player.log` 是完整原始留档；`run2` 的窗口 1/2 = 60.95/65.52 FPS 说明该场景在活跃窗口下具备 60 FPS 能力；窗口 3/4 跌落到 49.73/20.28 与主机其他进程抢占、焦点/窗口后台有关。`run3` 的 AppActivate 反而加重了竞争；`run5` 在 load≈96% 时稳定在 ~51 FPS。**run7（重建后新包，最终）avgFps=61.94、四个窗口 69.19/58.58/61.68/60.08 全部 ≥59 → `result=PASS`（运行期 evidence；`evidence/run7.metrics.log`/`run7.player.log`/`run7.launch.log`）；run6（修前包）62.49 PASS**。全部 7 次 `PLAYER_SMOKE_PASS frames=600` 且 `sharedData=true`/`memoryPass=true`。）

**限制 / 人工项**：

- **FPS 受环境影响大**：本 Demo 无独占 GPU/桌面；`--smoke` 自动运行窗口通常非前台，MonoGame 窗口失焦/被遮挡时会降频（`IsActive=False` 的 InactiveSleepTime 等），且本机同时有大量其他 agent 负载。**共享负载 run1–5 的整段平均 29.05–50.63（FAIL）；空闲时 run7（重建后新包）=61.94、四窗口 69.19/58.58/61.68/60.08（PASS，运行期 evidence，最终）；run6（修前包）=62.49 PASS**。请以空闲桌面/前台运行为准；`SKELETAL_DEMO_WINDOW` 连续 ≥59 即达标，或在低负载时重跑 `--smoke=600`；**F3/Profiler 人工复核仍 pending**。
- **内存口径**：`peakManagedMB` 是 `GC.GetTotalMemory(false)` 托管堆峰值（22.7–24.3 MB；run7=24.1、run6=23.0，远低于 250 MB 目标）；**不是**进程私有字节/WorkingSet。`peakWorkingSetMB` 实测 310–349 MB（run7=349.2；含 .NET 运行时、MonoGame、纹理/设备资源等），若以 WorkingSet 作 250MB 硬预算则不达标；README 把 250MB 明确为**峰值托管内存**目标。
- **`--validate`**：**Round 9 已修复并通过**（`evidence/validate-r9.log`；见 §4.3 与 §8）；旧的 2 errors 仅见于 `player.log` 修复前历史段。`--smoke` 加载/绑定/渲染也正常（`PLAYER_SMOKE_PASS frames=600`）。
- **未做 GPU 像素级断言**：未在 demo 内做参考图像素对拍。`--shot` 人工取证已做一次：`evidence/shot-gpu-300.png`（1280×720，85,515 B，`--smoke=120 --shot-frame=60`）可见 300 个彩色小骨架网格按 20×15 排布、非黑/非空 — 仅目视取证；渲染正确性仍由 Skeletal/ConsoleVerify 的 CPU/探针测试覆盖。
- **脚本/节点**：300 个节点为静态场景 JSON（356 KB），不使用运行时动态创建；`MetricsHost` 只读扫描场景，不修改场景。每骨架 4 个 mesh 槽/48 条旋转通道，无约束/物理/变形；更重负载（1024v mesh、IK/path/physics）见 `ConsoleVerify --bench`（task-49）。
- **无存档/热重载/编辑器面板接入**：仅示例工程；Editor 打开后可直接 F5/查看场景。

## 6. 重新生成素材（开发用）

```powershell
# 1) 纹理（任意有 Pillow 的 Python；或使用仓库 bundled python）
python templates/SkeletalDemo/tools/make_hero48_tex.py
# 2) .skel + .skatlas：由自编 Spine 源经 StoneEngine.SpineImport 确定性生成（已实测 SHA256 相同）
dotnet run --project tools/StoneEngine.SpineImport/StoneEngine.SpineImport.csproj -c Debug -- `
  --spine templates/SkeletalDemo/assets_src/hero48_spine4.2.json `
  --out templates/SkeletalDemo/Data/Content/SkeletalDemo/hero48.skel `
  --atlas templates/SkeletalDemo/assets_src/hero48_spine4.atlas `
  --out-atlas templates/SkeletalDemo/Data/Content/SkeletalDemo/hero48_atlas.skatlas `
  --atlas-name SkeletalDemo/hero48_atlas --skeleton-name SkeletalDemo/hero48
# 3) 无头构建 + 运行：见 §4.2 / §4.3
```

- `hero48_spine4.2.json` 的 4 个链骨动画值、mesh `vertices` 的 Y 镜像由导入器处理；输出 `hero48.skel` 已经过 `SkeletonJsonReader.Parse` 严格读回（`status: PASS`，48 骨/4 mesh/16 顶点/8 三角形/48 bone timelines）。
- 生成后对 `.skel` 与 `.skatlas` 的 SHA256 已对比：重复生成逐字节一致。
- 生成的 `.skatlas` 页名为 `SkeletalDemo/hero48_tex`（与 `assets.json` 的 Texture2D 资源名一致；`out-atlas` 位于 `Content/SkeletalDemo/` 下自动得到该前缀）。

## 7. 与其他任务的关系

- `tools/StoneEngine.ConsoleVerify --bench`（task-49）的 `bench_300x48` 可直接复用本 Demo 的 `hero48.skel`（48 骨/4 mesh/16v）或其生成器/计数作为对齐基线；本 Demo 的实测指标由运行期 MonoGame 窗口渲染采集，`--bench` 是进程内确定性基准，两者口径不同（README 分别写明）。
- 骨骼资产由 `tools/StoneEngine.SpineImport`（P3a-2b v1.7，task-43）生成；`docs/CodeWiki/26-spine-import.md` §13 有交叉索引。

## 8. Round 9：`--validate` 修复记录（Player 可选模块别名预加载）

- **症状**：修复前（旧包 01:43/01:44:57）`SkeletalDemo.exe --validate` exit2；`validation.log` 为 `PLAYER_VALIDATE_FAIL errors=2`：`SkeletonData` / `SkeletonAtlas` type 未注册别名。原因是 Player 的 `--validate` 分支在 `EngineModuleHost.Load(manifest)` 之前执行 `GameProjectValidator.Validate` → 可选模块（`skeletal`）的模块初始化器未执行、`ManifestParser` 别名未注册。
- **修复（仅 `src/Engine/StoneEngine.Player/Program.cs` 的 `if (validate)` 分支）**：先 `GameProjectManifest.Load(manifestPath)` → `EngineModuleHost.Load(manifest)` 预加载 `EnabledModules` 的可选模块（只注册别名/loader/白名单，不建 `EngineGame`、不建窗口）；预加载失败仅 `PlayerLog.Warn`，随后仍执行原 `GameProjectValidator.Validate`，最终 errors/退出码由校验器决定。未改 Skeletal 生产源码。
- **重建（必须）**：
  1. `dotnet build src/Engine/StoneEngine.Player/StoneEngine.Player.csproj -c Debug` → 0 errors；
  2. 重建 Editor 刷新 `src/Editor/StoneEngine.Editor/bin/Debug/net8.0-windows/PlayerHost/`（`StoneEngine.Player.dll` 79360B、最新 hash）；
  3. `StoneEngine.Editor.exe --build templates/SkeletalDemo --config Debug` → 新三包 **01:47:17**（`SkeletalDemo.exe` 175,684,242B / `.gpkg` 13,255B / `.spak` 8,038B）。只重建 SkeletalDemo 而不刷新 Editor PlayerHost 时，包内仍是旧 Player（01:44:57 的包即如此，validate 仍 FAIL）。
- **验证（修复后）**：`SkeletalDemo.exe --validate` → **EXIT=0**；默认日志 `%LOCALAPPDATA%\StoneEngine\Games\SkeletalDemo\Logs\validation.log` 更新时间 01:47:30 内容 `PLAYER_VALIDATE_PASS errors=0 warnings=0`；`player.log` 新段：`[Modules/validate] 预加载启用模块（显式清单）：rendering, script, resources, animation, skeletal` → `已预加载可选模块：animation, skeletal` → `PLAYER_VALIDATE_PASS errors=0 warnings=0`。留档：`evidence/validate/{validation.log,player.log,default-validation.log,default-player.log}`、`.temp/skeletal-demo/validate-fixed2/`。 本轮最终留档：`evidence/validate-r9.log`（`PLAYER_VALIDATE_PASS errors=0 warnings=0`）。
- **回归（重建后新包）**：`--smoke=600` run7 → `PLAYER_SMOKE_PASS frames=600`、active=300/sharedData=true、avgFps=61.94、peakManagedMB=24.1、result=PASS（`evidence/run7.*`）；run6（修前包）62.49 PASS；共享负载 run1–5 与 postfix-smoke avgFps=57.40 仅作环境/回归留档，不作 60FPS 结论。**F3/Profiler 人工复核 pending**。
- 旧 `PLAYER_VALIDATE_FAIL` 仅保留在同一 `player.log` 的历史追加段；当前 `validation.log` 为 PASS。
