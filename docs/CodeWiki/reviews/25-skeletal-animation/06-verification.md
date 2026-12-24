# 25. 2D 骨骼动画系统 — 验证与验收方案（verification）

> 评审角色：**verification**（task-6）｜日期：2026-12-19 夜（Asia/Shanghai）｜工作目录：D:\StoneEngine
> 基线：HEAD `be7683a`（main），工作树带 **128 项未提交改动**（其中 53 个是删除路径）——**未提交改动即基线本身**；本报告未回滚、未改 src/docs。
> 写入范围：仅本报告；实测日志/截图为临时产物，位于 `%TEMP%\skeletal-verify\` 与 `%TEMP%\StoneEngineSelfCheck\20261219-214926\`，未写入仓库其它路径。
> 证据标记：**【已确认】**＝本机实测或直接读源码；**【推断】**＝由证据推得但未实测；**【未验证】**；**【待决策】**。
> 引用格式：`path:line` 为仓库相对路径；命令行输出为实测原文（中文输出若乱码会注明编码）。

---

## 0. 执行摘要与最高优先级发现

**执行摘要（5 行）**

1. 本机基线**能构建**：`dotnet build src/Engine/StoneEngine.sln -c Debug` exit 0 / 31.9s，`src/Editor/StoneEngine.Editor.sln -c Debug` exit 0 / 34.0s，`-c Release` 的 Engine.sln exit 0 / 22.8s（SDK 8.0.422、win-x64；0 error）。
2. 但**既有回归门禁当前不是绿色**：ConsoleVerify exit 0 / 12.4s / 1902 PASS / 97 个 `*_ALL_PASS`，却含 **5 条 FAIL → `SCRIPTDOC_FAILED=5`**（SD01/SD02/SD05/SD09/SD10，根因是工作树删掉了 `templates/EmptyProject` 与 `templates/EngineFunctionTestProject`）；编辑器 `--selfcheck` exit **-532462766**（54 PASS 后在 `EditorApp.SelfCheck.cs:8123` 抛未处理异常）；`StoneEngine.SelfCheck --engine --editor` exit 1（3 项失败）。
3. 唯一全绿的是 `Scaffold verify-save`（exit 0 / 21.6s / 12 阶段 PASS）与 Player 管道实测（VideoDemo 三包 `--probe` exit 0 / 9.6s / `PLAYER_PROBE_PASS`；`--shot` 产出 1024×768 PNG，346,380 B）。
4. **§12/§13 点名的度量设施目前一个都不存在**：`--bench` 0 处、ConsoleVerify 不解析任何命令行参数也不设退出码、tools 里没有 `GC.GetAllocatedBytesForCurrentThread` 断言（仅 `FrameProfiler.cs:223` 有采样）、没有像素对拍工具/代码、没有 draw call 统计、`--probe` 没有骨骼字段、没有 `templates/SkeletalDemo`、没有 `StoneEngine.Skeletal`/`SpineImport`/任何 `.skel` 资产。
5. 因此：**P0 的“既有回归零退化/全 PASS”必须先处理基线红灯（或批准基线豁免清单）；P1 的像素对拍与 0 分配、P4 的 `--bench` 与压力场景全部属于“需新增交付+新增断言”，不能写成“沿用现有命令即可验收”。**

### 最高优先级发现（按阻断程度排序）

| # | 级别 | 发现 | 证据（file:line / 命令输出） | 影响 / 建议动作 |
|---|---|---|---|---|
| H1 | **P0 阻断 · 已确认** | ConsoleVerify 基线含 5 条 FAIL，但退出码仍为 0；`verify-all.ps1` 与 `SelfCheck` 都会把它判失败 | 日志 `consoleverify-baseline.log` 行 506/507/510/511/512：SD01/SD02/SD09/SD10/SD05；`tools/StoneEngine.ConsoleVerify/Program.cs:3774-3819`（读 `templates/EmptyProject/...`、`templates/EngineFunctionTestProject/...`），`:3883` 打印 `SCRIPTDOC_FAILED=5`；`Program.cs` 中 `Environment.Exit/ExitCode` 命中 0 处；`tools/verify-all.ps1:155-159`（`^FAIL ` 计数）；`tools/StoneEngine.SelfCheck/Program.cs:95-97`；`git status --short templates` 显示两目录为 `D`（工作树合计 53 个 D 路径）；`docs/CodeWiki/12-tools.md:114-118,138-139` 仍引用它们 | 先修复模板删除或显式基线豁免（保留 FAIL 清单，只允许“无新增 FAIL”），否则 P0/P4 “既有回归 PASS”无法验收。**不要**把改 5 条断言当成 skeletal 工作的一部分悄悄修 |
| H2 | **P0 阻断 · 已确认** | 编辑器 `--selfcheck` 基线崩：exit **-532462766**（0xE0434352 unhandled），54 个 PASS 后抛 `InvalidOperationException` | `src/Editor/StoneEngine.Editor/EditorApp.SelfCheck.cs:8121-8125`：播放前 **1463x818**、现在 **1024x768**；stderr 调用栈 `SelfCheck.cs:8123 → EditorApp.cs:1275 → Program.cs:487`；本机屏幕 1463×914、工作区 1463×866；该断言是工作树 `git diff` 新增；`SelfCheck` 输出 `editor exit=-532462766`、`FAILED (3)`（`selfcheck-orchestrator.log`；`%TEMP%\StoneEngineSelfCheck\20261219-214926\`）；`tools/verify-all.ps1:171` 还要求 `PASS >= 120`（当前 54） | 与 skeletal 无关，但 P0 的“Editor 自检 PASS”和 P4 的“编辑器自检 PASS”会被它挡住。需该未提交改动的负责人修（或说明专用分辨率/环境）后再做门禁 |
| H3 | **P0/P1/P4 缺口 · 已确认** | §12 的基准与 P1 像素对拍在代码里**没有落点**：`--bench`、参数解析、退出码、分配断言、像素 diff、draw call 统计、probe 骨骼统计全缺 | `--bench` 在 src/tools 0 命中；`Program.cs` 中 `args`/`GetCommandLineArgs` 0 命中；`GC.GetAllocatedBytesForCurrentThread` 仅 `src/Engine/StoneEngine/Diagnostics/FrameProfiler.cs:23,223`；`PixelDiff/DiffPixels/GetData<Color>` 0 命中；`DrawCall` 仅 4 处注释（`RenderLayer.cs:101`、`SpriteRenderer.cs:14,199,205`）；`--probe` 实测只输出 `nodes/sprites/textures/renderers`（`SceneProjectGame.cs:278-313`）；`Skeletal/SpineImport/.skel` 在 src/tools 0 命中；`templates/SkeletalDemo`、`tools/StoneEngine.SpineImport`、`src/Engine/StoneEngine.Skeletal` 均 `Test-Path=False`，`.skel/.skatlas/.skelb` 文件 0 个 | 把这些列为 **P0/P1/P4 明示交付**（见 §3、§4、§6）；`--bench` 需定义输出标记、退出码（ConsoleVerify 现在没有 `Environment.ExitCode`）与失败语义；`Player --probe` 需改 `SceneProjectGame.DumpRenderProbe`，而 §9 接线点清单没列 |
| H4 | **口径冲突 · 已确认（算术）· 待决策** | §12 的 300 角色 4ms 与单骨架 20µs / 网格 30µs 相互冲突；16KB/实例按 §7.6 的 SoA 至少 18,880 B | §12:455-457：300 角色 ≤4ms 即 13.3µs/角色，但单骨架更新预算 20µs（300×20µs=6ms）、网格重建 30µs（300×30µs=9ms）；§7.6:313-315：1024×(deformXY+worldXY)×4B=16,384B + 48×13×4B=2,496B = **18,880B**，还没算 Slot/drawOrder/约束/状态 | 见 §7 待决策 D2/D3：先定“300 角色是否带网格”和“每实例内存是否含 deform/world”，再写死断言 |
| H5 | **文档偏差 · 已确认** | §9 说 `CatalogVersion` 2→3，但仓库当前已是 **3**；EM02 当前断言可选模块 **10**、加入后 11；MB12 排除数 **9** 需改 **10** | `src/Engine/StoneEngine.Core/EngineModuleCatalog.cs:57` `CatalogVersion = 3`；`Program.cs:15928-15933`（`OptionalIds.Count == 10` + `Contains("video")`）；`Program.cs:16367`（`biExcluded.Count == 9`）；共同步点见模块目录队友报告 | 文档应改 **3→4**；P0 的测试同步清单见 §4.1（EM02、MB08、MB12、MB16、MB36、MbCreateHost 的 stub libs、ConsoleVerify.csproj ProjectReference） |
| H6 | **验收不可执行 · 已确认** | P2/P3 验收写“导入的**真实** Spine 角色”，但 §6.4:224 只承诺“**自制迷你**导出夹具、不打入真实商业素材”，仓库也没有任何素材/导入器 | §6.4:224；`templates/SkeletalDemo` 不存在；无 `.skel` 资产；Spine 导出需有许可的 Editor | 见 D8：要么提供有许可的测试素材，要么把验收改为“自制 4.0–4.3 迷你夹具 + 结构覆盖”，并在文档写明 |
| H7 | **正向基线 · 已确认** | 构建、verify-save、Player probe/shot 管道可用，可作为后续验收夹具 | 见 §1.2 表 #1/#2/#6/#7/#8/#9；VideoDemo 三包 exe 240,673,594 B，21:16 构建；`--probe` 日志 `PLAYER_PROBE_PASS`；`--shot` 生成 `shot.png` 346,380 B、1024×768 RGBA，`[Shot] 已保存 BackBuffer 1024x768` | 复用其调用形态；但 VideoDemo 包是旧基线（无 skeletal），新包需 Editor `--build` 生成（本次未跑） |

---

## 1. 基线实测（2026-12-19 21:45–21:56）

### 1.1 环境

| 项 | 实测值 |
|---|---|
| `dotnet --info` | .NET SDK **8.0.422**（`global.json:3` 钉死）；已装 SDK 6.0.428 / 8.0.422 / 10.0.401；Host 10.0.12；OS Windows 10.0.26300；RID `win-x64` |
| 运行时 | Microsoft.NETCore.App 8.0.11 / 8.0.28 等；WindowsDesktop 8.0.11 / 8.0.28 等 |
| 显示 | `\\.\DISPLAY1` bounds **1463×914**，work **1463×866**（决定了 H2 里的窗口客户区 1463×818） |
| Git | branch `main`，HEAD `be7683a feat: add audio and video file icons with format badges`；`git status --short` 共 **128** 行；`git status --porcelain` 中 `^ D` 开头的路径共 **53** 行（模板目录整体删除） |
| 构建环境变量 | 实测命令遵循 `tools/verify-all.ps1` 的约定：`MSBUILDDISABLENODEREUSE=1`、`DOTNET_CLI_USE_MSBUILD_SERVER=0`、`-nodeReuse:false` |
| 仓库现成资产 | `templates/VideoDemo/Builds/Debug/VideoDemo/` 三包 exe（240,673,594B）存在；`VideoDemo.gpkg`、`VideoDemo.spak`；`tools/StoneEngine.ConsoleVerify/TestAssets/Video/` 9 个视频夹具（未动） |
| 不存在 | `src/Engine/StoneEngine.Skeletal`、`tools/StoneEngine.SpineImport`、`templates/SkeletalDemo`、`templates/EmptyProject`、`templates/EngineFunctionTestProject`；`.skel/.skelb/.skatlas` 0 个；`*.csproj` 无 xunit/NUnit/MSTest 引用 |

### 1.2 实测命令与结果（全部在本机实际执行）

> 日志目录：`$env:TEMP\skeletal-verify\`（下文简写 `T\`）。时间为 Stopwatch 墙钟，包含进程启动/退出；**未**使用 Release 运行基准。

| # | 命令（工作目录 D:\StoneEngine） | 退出码 | 耗时 | 关键输出 / 判读 | 日志 |
|---|---|---|---|---|---|
| 1 | `dotnet build src/Engine/StoneEngine.sln -c Debug --nologo -v q -nodeReuse:false` | **0** | **31.9s**（MSBuild 自报 00:00:31.38） | **0 error / 938 warning**（输出末：`938 个警告`、`0 个错误`） | 终端（未落盘） |
| 2 | `dotnet build src/Editor/StoneEngine.Editor.sln -c Debug --nologo -v q -nodeReuse:false` | **0** | **34.0s**（00:00:33.61） | 0 error / 1082 warning；包含 Editor.SelfCheck 工程（sln 两个 Project：Editor 与 Editor.SelfCheck） | 终端 |
| 3 | `dotnet build src/Engine/StoneEngine.sln -c Release --nologo -v q -nodeReuse:false` | **0** | **22.8s**（00:00:22.37） | 0 error / 938 warning；Release 输出目录此前不存在，本次新建 | 终端 |
| 4 | `dotnet run --project tools/StoneEngine.ConsoleVerify/StoneEngine.ConsoleVerify.csproj -c Debug --no-build` | **0**（即使有 FAIL 也是 0） | **12.4s** | 2,188 行；`^PASS ` 行 **1902**；`_ALL_PASS$` 行 **97**；`^FAIL ` 行 **5**；末段 `VIDEO_ALL_PASS`；汇总 `SCRIPTDOC_FAILED=5` | `T\consoleverify-baseline.log` |
| 5 | `dotnet run --project tools/StoneEngine.Scaffold/StoneEngine.Scaffold.csproj -c Debug -- verify-save` | **0** | **21.6s** | 443 行；含 `PASS` 字样 12 行、`FAIL` 0 行；末行 `存档往返自检：PASS — 接线 / 结构 / Guid / Transform / 模块组件 / 跨对象引用 / Tilemap集成 / Tilemap自包含 / 跨进程骨架 / 异步流水线 / 多槽位元数据 / 缩略图 / 版本迁移 全部一致。` | `T\scaffold-verify-save.log` |
| 6 | `src/Editor/StoneEngine.Editor.SelfCheck/bin/Debug/net8.0-windows/StoneEngine.Editor.exe --selfcheck`（Start-Process -Wait，重定向） | **-532462766**（0xE0434352） | **17.2s** | stdout 69 行、54 个 `PASS` 字样、无 `[SelfCheck]...FAIL`；stderr：`Unhandled exception. System.InvalidOperationException: [SelfCheck] 运行时退出：虚拟分辨率未恢复为设计分辨率：播放前 1463x818，现在 1024x768`（`SelfCheck.cs:8123`）；stdout 为 CP936 编码，UTF-8 读会乱码，用 `[Text.Encoding]::GetEncoding(936)` 可读 | `T\editor-selfcheck.out.txt` / `.err.txt` |
| 7 | `dotnet run --project tools/StoneEngine.SelfCheck/StoneEngine.SelfCheck.csproj -c Debug -- --engine --editor` | **1** | **34.4s** | 引擎段 `exit=0 lines=2183` 但判 FAIL；编辑器段 `exit=-532462766`；汇总 `[SelfCheck] FAILED (3)`：`引擎 ConsoleVerify 出现 FAIL` / `编辑器 selfcheck 退出码 -532462766` / `编辑器 selfcheck 出现 FAIL/未处理异常`；日志目录 `%TEMP%\StoneEngineSelfCheck\20261219-214926\` | `T\selfcheck-orchestrator.log` |
| 8 | `templates\VideoDemo\Builds\Debug\VideoDemo\VideoDemo.exe --cache T\player-probe\cache --log-dir T\player-probe\logs --save-root T\player-probe\saves --probe` | **0** | **9.6s**（含首次自解压） | `PLAYER_PROBE_PASS`；`[Probe/probe] scene=MainScene clear=... camera=Camera2D tag=MainCamera pos={X:0 Y:0} zoom=1 virtual={Width:1024 Height:768} groups=Default:1(o50) PostProcessing:1(o250)`；`nodes=4 sprites=1 visible=1 textures=1`；`renderers=SpriteRenderer Light2DRenderer TextRenderer PostProcessingRenderer CanvasRenderer`（**无骨骼字段**） | `T\player-probe\logs\player.log` |
| 9 | 同上，参数改为 `--shot T\player-shot\shot.png --shot-frame 30`（**空格分隔**形式） | **0** | ≈3.5s（首次解压后） | `[Probe/shot]` 同上；`[Shot] 已保存 BackBuffer 1024x768 → ...\shot.png`；文件 **346,380 B**，Pillow 读出 `(1024, 768) RGBA` | `T\player-shot\shot.png`、`T\player-shot\logs\player.log`、stdout/stderr |
| 10 | 首次尝试 `--shot=T\player-shot\shot.png --shot-frame=30`（等号形式 + 已清空缓存） | **3** | 0.2s | 未产出 PNG、无日志；用例 9 改空格形式并重新完整解压后成功。**根因未查**（launcher 解析/路径/首次解压状态未定）——建议验收统一用 `--shot <path>` 空格形式（`Launcher/Program.cs:838-839` 两种都声明支持；`verify-all.ps1` 实际用 `--shot=$verifyShot` 等号形式，存在不一致风险，见 D12） | — |
| 11 | 附带：`dotnet run --project tools/StoneEngine.ConsoleVerify...` 的 `--bench` 等参数 | — | — | **未运行**：源码不解析参数（`args` 0 命中），如今传 `--bench` 只会跑全量测试且不打印任何 bench 标记；无退出码变化 | — |

**没有运行 / 未验证**（避免越权写盘或超时扩大）：

- 未运行完整 `tools/verify-all.ps1`（它会写 `tools/verify-last.log`，超出本任务写范围；按脚本逻辑必然 FAIL 于 H1/H2）。
- 未运行 `--build`（Editor 构建三包）、`--validate`、`--repaint-test`、`--smoke=N`、`--gui-resize-test`、`--input-probe`、`--selfcheck-*` 其它变体。
- 未运行 Release 版 ConsoleVerify（只做了 Release 构建）；未跑 `dotnet test`（仓库没有测试框架，见 §2）。
- 未测其它机器/其它分辨率下 H2 是否复现；未测 Editor `--build` 生成新包（VideoDemo 包是 21:16 已有产物）。

### 1.3 两个基线红灯的根因（与 skeletal 无关，但挡门禁）

#### H1：`SCRIPTDOC_FAILED=5` — 因为模板目录被工作树删除

- 断言读取：`templates/EmptyProject/EmptyProject.Scripts/EmptyProject.Scripts.csproj`、`templates/EngineFunctionTestProject/GameDemo.Scripts/GameDemo.Scripts.csproj`、两个 `Directory.Build.targets`（`Program.cs:3776-3819`）；目录不存在 → `ReadTextOr` 返回空串 → SD01/SD02/SD05/SD09/SD10 全 FAIL；SD03/SD04 因为是对空串做 Contains 反而 PASS（这是空转式 PASS，说明失败被集中到 5 条）。
- 日志行号：`T\consoleverify-baseline.log` 第 506、507、510、511、512 行；随后 `:3883` 打印 `SCRIPTDOC_FAILED=5`；其后的 section 仍然在 fail 非零下继续跑完，**最终退出码为 0**（`Program.cs` 无 `Environment.ExitCode`；整个文件 grep `Environment.Exit/ExitCode/return fail` = 0）。
- `git status --short templates`：`D templates/EmptyProject/...`、`D templates/EngineFunctionTestProject/...`，共 53 个 D；`docs/CodeWiki/12-tools.md:114-118` 与 `:138-139` 仍把这两个模板列为示例/CI 构建对象（文档与工作树已不一致）。
- 门禁逻辑：
  - `tools/verify-all.ps1:155-159`：`$fail = [regex]::Matches($out, '(?m)^FAIL ').Count` → `Ok = ($code -eq 0 -and $fail -eq 0 -and $pass -gt 1000)` ⇒ 5 FAIL → 整个 verify-all 记 FAIL。
  - `tools/StoneEngine.SelfCheck/Program.cs:95-97`：`Regex.IsMatch(result.Output, @"(?m)^FAIL\b|\[FAIL\]")` ⇒ `引擎 ConsoleVerify 出现 FAIL`。
  - ConsoleVerify 退出码不可靠（恒 0，除非未捕获异常）——**任何门禁都必须解析日志标记，不能只看 exit code**。
- **建议（待 lead 决策 D1）**：在 skeletal 分支开工前由模板删除的负责人修回，或显式记录“基线已知 5 FAIL 清单 + 要求 skeletal 改动前后 FAIL 集合不扩大”；不建议把 5 条断言删掉当作验收。

#### H2：编辑器 `--selfcheck` unhandled exception（工作树新增断言 × 本机分辨率）

- 失败断言：`EditorApp.SelfCheck.cs:8121-8125` → 若播放前后 `VirtualResolution` 与 `editVirtualBeforePlay` 不同则抛异常（文本：“运行时退出：虚拟分辨率未恢复为设计分辨率：播放前 1463x818，现在 1024x768”）。
- 实测：播放前 `editVirtualBeforePlay` = **1463x818**（= 本机屏幕 1463×914 的客户区宽度），恢复后 `VirtualResolution` = **1024x768**（设计分辨率）。异常文本与 stderr 完全对应；调用栈：`SelfCheck.cs:8123 → EditorApp.cs:1275 → EngineGame.cs:607 → Program.cs:487`。
- `git diff` 显示该断言（`editVirtualBeforePlay`、`未恢复为设计分辨率`）是未提交改动新增；`EditorApp.SelfCheck.cs` 工作树 +53 行、`EditorApp.cs` +21 行。即**是当前未提交基线引入**，不是 skeletal，也不是本次运行造成的。
- 影响：`StoneEngine.SelfCheck --engine --editor` 34.4s exit 1；`verify-all.ps1:163-171` 的编辑器步骤要求 `pass -ge 120`，崩溃前只有 54 个 PASS，永远达不到；就算它不崩，54 < 120 也是 FAIL。
- **建议（D1）**：该断言的负责人在“非 1024×768 视口/不同屏幕”下修断言或修恢复逻辑；在此之前所有“全量回归 PASS”结论必须写明“除基线 H1/H2”，且不得把编辑器自检算作绿。

---

## 2. 现有验证设施“是否真的存在”核对表

> 方法：grep 全仓 src/tools + 读源码 + 实跑；不是只读文档。

| 文档/阶段提到的设施 | 当前真实状态 | 证据 | 结论 |
|---|---|---|---|
| `dotnet build src/Engine/StoneEngine.sln -c Debug` | **存在且通过** | 实测 exit 0 / 31.9s / 0 error | 可沿用 |
| `dotnet build src/Editor/StoneEngine.Editor.sln -c Debug`（含 SelfCheck 工程） | **存在且通过** | 实测 exit 0 / 34.0s；sln 含 Editor、Editor.SelfCheck 两个项目 | 可沿用 |
| ConsoleVerify 无头回归 + `*_ALL_PASS` 标记 | **存在**（97 个 suite 标记；PASS 1902 行）；**当前 5 FAIL**；打印到 stdout | `Program.cs:46-50` 的 `Check` 打印 `PASS/FAIL  label  detail`；`Program.cs:17026` 打 `VIDEO_ALL_PASS`；实测日志 | 可沿用；**必须解析 `^FAIL ` 与 `_ALL_PASS`，exit code 不可靠** |
| `ConsoleVerify --bench` | **不存在**：ConsoleVerify 不解析任何命令行参数；`--bench` 在 src/tools 0 命中；无 `Environment.ExitCode`；无基准计时断言（`Stopwatch` 在 ConsoleVerify 仅 1 处，`Program.cs:10496`，是 M3 粒子测试，不是基准） | `Program.cs` grep `args`/`GetCommandLineArgs` = 0；`--bench` = 0；`Environment.ExitCode` = 0；`Program.cs:10496` | **P1/P4 必须新增**（D5） |
| ConsoleVerify 退出码反映失败 | **不反映**：有 5 FAIL 仍 exit 0 | 实测 `EXIT=0` + log `SCRIPTDOC_FAILED=5`；源码 0 处 ExitCode | 新 `--bench` 必须显式 `Environment.ExitCode=1` 并打明确失败标记；门禁仍解析标记 |
| `dotnet test` / xUnit/NUnit/MSTest | **不存在**：所有测试是 ConsoleVerify 的顶层语句 + Check；csproj 无测试包引用 | `*.csproj` grep 无 | 不引入新测试框架的话，全部断言进 ConsoleVerify；若加框架须另立项 |
| `StoneEngine.Scaffold verify-save` | **存在且通过**（12 阶段，exit 0 / 21.6s）；参与者清单**手抄**在 `Scaffold/Program.cs:171-178`（Rendering/Physics/Animation/Audio/Triggers/Particles 六个，无数量断言） | 实测日志；`tools/StoneEngine.Scaffold/Program.cs:171-178`；`docs/CodeWiki/12-tools.md:52,63-71` | P3 加 `SkeletalSaveRegistration` 时必须同步 `SaveSystemInitializer` 与这份清单（editor-save 已核对，见其报告）；否则 verify-save 不覆盖新参与者且不会自动失败 |
| Editor `--selfcheck` | **存在但当前崩溃**（见 H2）；`SelfCheck` 以 `--selfcheck --smoke=90` 调它（`Program.cs:125`） | 实测 exit -532462766；`SelfCheck.cs:8121-8125` | 先修 H2；P4 的新面板/路由断言应加入这套或 ConsoleVerify 可无头部分 |
| Player `--probe` | **存在且可用**（VideoDemo 包实测 exit 0 / `PLAYER_PROBE_PASS`）；但**只统计** scene/clear/camera/virtual/groups + `nodes/sprites/visible/textures` + `renderers= 类型名`；**无骨骼统计** | 实测 `player.log`；`SceneProjectGame.cs:278-313`；`:145-160` | P4 必须改 `DumpRenderProbe` 加 skeletal 字段（§9 漏列此接线点）；现无法用 probe 验“1 段/2 draw call” |
| Player `--shot` | **存在且可用**（空格形式 `--shot <abs> --shot-frame 30` 实测成功，1024×768 PNG；写入后 `Environment.Exit(0)`）；**无像素比对能力**（只存 PNG） | `SceneProjectGame.cs:120-143`；`Program.cs:110-119`；`Launcher/Program.cs:330-338`；实测 346,380 B | 像素对拍工具与基准图管理**必须新增**（D10） |
| Editor `--shot / --viewport-shot / --capture / --viewport-size=` | 存在（证据截图用）；`--viewport-size=` 注释写明“让编辑器视口与 Player 同尺寸做逐像素对比” | `Editor/Program.cs:118-135,313-320,325-327` | 只有同尺寸取证能力，**没有比较器**；P1 像素对拍仍需新工具 |
| 像素对拍 helper / `GetData<Color>` | **0 命中**（src/tools 均无 `PixelDiff/DiffPixels/CompareImage/GetData<Color>`） | grep 结果 0 | 需新增（建议 `tools/StoneEngine.ImageDiff` 或 `tools/skeletal-image-diff.ps1`；见 §6 M2） |
| `GC.GetAllocatedBytesForCurrentThread` 断言 | **tools 0 命中**；仅 `FrameProfiler.cs:23,223,238` 做运行时指标；无任何断言 | grep；`src/Engine/StoneEngine/Diagnostics/FrameProfiler.cs:223` | 0 B/frame 断言必须新增（`SKELB05`，见 §3） |
| draw call / 合批统计 | **无计数器**；`DrawCall` 仅 4 处注释；`LastFrameSkeletons/Vertices/Triangles/Segments/DrawCalls/RebuiltMeshes` 无实现；`DebugGroupSummary` 只有层/Order 摘要 | grep；`RenderManager.cs:1431` | 新增 `SkeletalMeshRenderer` 统计字段 + 无头分段断言 + Player probe 输出（D4） |
| `templates/SkeletalDemo` / `templates/VideoDemo` | **SkeletalDemo 不存在**；VideoDemo 存在且有三包（Builds/Debug/VideoDemo，240,673,594B） | `Test-Path`；实测 probe/shot | 压力场景 Demo 从零新增；可参考 VideoDemo 工程形态 |
| `tools/StoneEngine.SpineImport` / `.skel` 测试夹具 | **不存在**（目录 False；`.skel/.skelb/.skatlas` 文件 0 个） | `Test-Path` / 文件计数 | P2 起新增（4.0–4.3 迷你夹具） |
| `StoneEngine.Skeletal` / `SKEL` 断言 / `SkeletonRenderer` | **0 命中**（grep src/tools） | `Skeletal/SpineImport/.skel` = 0 | 全部为新交付 |
| 视觉/GPU 验收 | **无自动像素断言**；docs/24:447-448 明说无窗口验证不启动 GraphicsDevice，GPU 上传/着色器采样依赖人工 Editor/F5/F6 | `docs/CodeWiki/24-video-playback.md:447-448` | P1/P2/P3 的像素类必须列人工 + 半自动截图比对 |

---

## 3. §12 性能目标：验收矩阵与测量协议（全部为“需新增”）

> §12:448-462。当前 9 项指标**已具备 0 项**（没有任何 `--bench`、夹具或断言）。下面给出可直接照做的协议 + 新增断言建议。编号 `SKELB01–SKELB09` 为本报告建议，需 lead 确认（D9）。

### 3.1 通用协议（建议补进 §12 开头）

1. **配置**：`-c Release`、RID `win-x64`（`dotnet build src/Engine/StoneEngine.sln -c Release --nologo -v q` 实测 exit 0 / 22.8s）；ConsoleVerify 用 Release 输出运行，禁用 Debug 日志/附加调试器；基准输出列出 Runtime 版本、CPU 名、配置、时间戳。
2. **入口**：`dotnet run --project tools/StoneEngine.ConsoleVerify/StoneEngine.ConsoleVerify.csproj -c Release --no-build -- --bench`（**当前无效**：参数会被忽略并跑全量 12.4s 测试；新增后才成立）。建议 `--bench` 只跑基准段（避免与 1902 条断言混跑），或 `--bench --suite=SKELB`；无参数时行为不变（向后兼容）。
3. **计时**：`Stopwatch.GetTimestamp()` + `Stopwatch.Frequency`，进程内单线程；每指标独立、先预热（热路径 ≥ 2,000 次调用或 ≥ 100 帧；数据加载 ≥ 20 次）再正式采样 **N=31** 次，取**中位数**判定（同时打印 min/median/mean/p95 便于复核）；判定 `median <= 预算` 为 PASS，否则 FAIL。输出示例：`BENCH SKELB02 update_64b_ik median_us=... budget_us=20.0 PASS`。
4. **断言/退出码**：沿用 `Check` 风格逐条打印 `PASS/FAIL`；最后打 `SKELBENCH_ALL_PASS` 或 `SKELBENCH_FAILED=n`；**显式** `Environment.ExitCode = fail == 0 ? 0 : 1`（当前 ConsoleVerify 不设 exit code 的坑不要再复制）；在跑 `--bench` 前禁止把“退出码 0”当唯一判据。
5. **夹具与防空转**：每个基准先断言 fixture 规模（骨数/顶点数/约束数/影响数/文件字节数），并打印 `counts=...`，防止加载失败后“空跑很快”假 PASS。fixture 放 `tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/`（仿 `ConsoleVerify.csproj:41` 的 `TestAssets\Video\**\*` CopyToOutputDirectory）。
6. **预算校准治理**：§12 的“实现首版后可按实测校准一次”应要求：书面记录“旧值→新值、实测中位、原因、批准人”，写入 `.temp/skeletal-review` 或 `CHANGELOG`；不允许实现期自行放宽数量级。
7. **0 分配口径**：只测 **Skeleton 内核**（`Update/Apply → 约束 → 世界矩阵 → 顶点装配`）；不经 `NodeTree`、不派发事件、不开日志、不 new。理由（队友 runtime-core 已核对）：`Node.cs:811` 每次 `Node.Update` new `IComponent[n]`，`ScriptEventMethodReflection.cs:120-122,245-259,297` 事件反射 new `object?[1]` + LINQ —— 走节点/事件必破 0 B。若要宣称“组件整帧 0 分配”，需先修这些再单独测。

### 3.2 逐项矩阵

| # / 建议断言 | §12 指标与预算 | 现有命令/夹具 | 需新增的自动化断言与夹具（含失败判据） | 必须人工 | 备注 / 冲突 |
|---|---|---|---|---|---|
| **SKELB01** | 数据加载：200KB `.skel` JSON 解析 + 构建 **< 15 ms**（§12:454，“预热后中位数”） | 无解析器、无夹具、无计时 → **不具备** | fixture `TestAssets/Skeletal/bench_200k.skel`（≥200×1024 B，含 64 骨 + 1024 顶点网格 + 动画；可由确定性生成器写入，或签入静态文件）；断言 `fixture.Length >= 204800`。计时：读 bytes 到内存后 `SkeletonJsonReader.Read(bytes)` + 构建 `SkeletonData`（含曲线预计算/绑定）；warmup≥20、采样 31、中位；**fail > 15.0ms**；断言骨/顶点计数防空转 | 无 | 需定义“含文件 I/O 吗”→建议不含 I/O、计时解析+构建；否则磁盘噪声大 |
| **SKELB02** | 单骨架 Update：64 骨 + 2 IK + 1 Transform + 1 Path，无网格 **≤ 20 μs**（§12:455） | 无 → 不具备 | fixture `bench_64b_ik.skel`；断言 loaded bones=64、ik=2、transform=1、path=1；每样本循环 10,000 次 `state.Update(dt) + state.Apply(skeleton)`（含约束+世界矩阵，按 §7.7 API；**不要**按 §5.2 的 `Apply(dt)`，与文档内部不一致，diagram 已指出）；预热 2,000；采样 31 中位；**fail > 20.0μs** | 无 | §5.2:115 与 §7.7:321 API 名不一致，写测试前以 §7.7 为准并回改 §5.2（diagram 发现） |
| **SKELB03** | 加权网格重建（1024 顶点 × ≤4 影响）**≤ 30 μs / 骨架**（§12:456） | 无 → 不具备 | fixture mesh 1024 verts、每顶点 ≤4 影响；断言 `vertexCount==1024 && maxInfluences<=4`；计时段只做网格重建（顶点/形变→世界顶点，含 LBS 累加与 SoA 扁平数组）；按 10k 循环/样本、31 采样中位；**fail > 30.0μs**；另配一份 CPU 朴素参考做正确性断言（分属 P2 的 SKEL14，不要混进计时段）；预热后 0 分配 | 无 | 与 SKELB02 共用 fixture 时需拆“无网格”和“带网格”两个 fixture，否则 SKELB02 数字被污染 |
| **SKELB04** | 300 个 48 骨角色同屏（单图集）CPU 合计 **≤ 4 ms/帧**（§12:457）；“只算 Update+顶点装配” | 无 → 不具备 | fixture：300 个 `Skeleton` 共享 1 份 48 骨 `SkeletonData`；每帧对 300 个做 `Update+Apply` 与顶点装配；采样 31 个“整帧”取中位；**fail > 4.0ms**；断言实例数=300、Data 引用相同、顶点数按所选口径 | 无（可配 F3 目视） | **冲突 H4/D2**：300×20μs=6ms、300×30μs=9ms 均 >4ms。需先定“300 角色带不带 1024 顶点网格/每角色顶点数”。建议选：(a) 300×48 骨**无网格**，目标 ≤4ms（13.3μs/角色）；另立 `SKELB04b` 测“300×48 骨 + 1024 顶点网格”并重新给预算（如 ≤12ms，需批准）；或 (b) 放宽 4ms。禁止既按 30μs 网格又按 4ms 验收 |
| **SKELB05** | 稳态分配：**0 B / frame**（600 帧 `GC.GetAllocatedBytesForCurrentThread()` 差为 0）（§12:458） | tools 无先例（仅 `FrameProfiler.cs:223`）；无夹具 → 不具备 | 预热 ≥100 帧（排除 JIT/缓存建立）；`GC.Collect(2, GCCollectionMode.Forced, blocking:true); GC.WaitForPendingFinalizers(); GC.Collect(2)`；记录 `before`；循环 **600 帧** `state.Apply/Update → 约束 → 世界矩阵 → 顶点装配`（不含 NodeTree/事件/字符串/日志；事件帧单列或不含）；`after-before == 0` 才 PASS（任一字节>0 打印来源与字节数）。同时断言与 SKELB02/03 同 fixture（防测空实现） | 无 | **口径必须写进 §12**：整帧/NodeTree 含分配（Node.cs:811；ScriptEventMethodReflection.cs:120-122,245-259,297），测了必破。P1 验收先要“单骨架稳态 0 分配”，可在 P1 就用同一断言的轻量版（不必等 P4 bench） |
| **SKELB06** | GPU 提交：同图集、同混合模式连续骨架合并为 1 段；整屏示例 **≤ 2 draw call**（§12:459） | 无统计、无 probe 字段、无 fixture → 不具备；`--probe` 实测只有 `renderers=...` | 新增：(a) `SkeletalMeshRenderer` 统计 `LastFrameSkeletons/Vertices/Triangles/Segments/DrawCalls/RebuiltMeshes`（§8.2:364）；(b) 无头分段断言（不需 GPU）：N 个同页同 blend 骨架 → `Segments==1`；中间夹不同页/blend 的段**不跨段合并**；绘制顺序/相邻合并语义锁定；(c) Player `DumpRenderProbe` 增 `[Probe/probe] skeletal=... segments=... drawCalls=...`（需同时把此接线点补进 §9）；(d) 定义“整屏示例”：建议 300 骨架（单页/同 blend/无 clip）→1 draw call + 1 个 Sprite 背景 →1，合计 ≤2；需写进 §12 与 fixture | **必须**：Player 运行 + 目视背景 Sprite 与骨架前后遮挡/不花屏；F3/Profiler | “≤2 draw call”现在**无 fixture 定义**；统计字段不能由实现自证，需无头分段测试 + Player probe 双证 |
| **SKELB07** | 实例内存：`SkeletonData` 跨 100 实例共享 1 份；每实例运行数据 **≤ 16 KB**（48 骨 + 1024 顶点网格缓冲）（§12:460） | 无 → 不具备 | fixture 48 骨 + 1024 顶点网格；对 100 个实例断言 `ReferenceEquals(instances[0].Data, instances[1].Data)`（全部相同）；内存测量二选一/并用：(a) 构建 Data 后 `GC.Collect → GC.GetTotalMemory(true)` 基线，再创建 100 实例（同一 Data），再次 `Collect/GetTotalMemory`，`delta/100 <= 预算`（注意测量时保留实例引用；多轮取中位、控制噪声）；或 (b) 对实例持有的数组做确定性字节核算断言。**先定预算**：48 骨×13 float×4B=2,496B + 1024×(deformXY+worldXY)×4B=16,384B = **18,880B 已超 16KB**（未含 Slot/drawOrder/约束/状态）。建议把预算改为 ≥20KB（或去掉 worldXY/deformXY 的重复缓冲）后再断言 | 无（可配内存快照复核） | **算术冲突 H4/D3**；另建议断言 Data 只有 1 份（`ReferenceEquals`）比 `GC.GetTotalMemory` 更稳 |
| **SKELB08** | 物理约束子步：每帧 ≤ 4 × (1/120s)；30/60/144Hz 帧率下终态误差 **≤ 1e-2**（§12:461） | 无 → 不具备 | fixture：1 个 PhysicsConstraint（绑定骨，含 x/y/rotate 通道 + inertia/gravity/wind/damping/mass/mix/limit）；**口径建议**：固定逻辑总时长 T=1.0s（30/60/144 帧数分别 30/60/144，均为 1/120 的整数倍：4/2/1 子步/帧，累计 120 子步）；分别以 dt=1/30、1/60、1/144 推进，比较各通道 `u`（及 `ω`？需定义）与“参考解”（完整 120 个 h=1/120 子步，或 30Hz 结果）的最大绝对差 **≤1e-2**；同时断言每帧 `steps<=4`（用计数器）；用 `dt=0.5s` 单帧构造溢出（期望 4 步执行、丢弃计数增加，例如 60 需求−4）；断言 `timeScale=0` 不推进累积器、`SetToSetupPose` 重置状态；可选渲染插值不改变逻辑状态。所有断言以“比较子步对齐后的终态”为原则 | 无 | “终态”/参照基准/是否含 ω/是否含 limit 尚未定义（D7）；浮点累加误差与 drop 计数期望需在测试里写死 |
| **SKELB09** | 压力场景：`templates/SkeletalDemo` 300 骨架 **60 FPS**，托管内存 **< 250 MB**（§12:462） | Demo 不存在；Player 无 FPS/托管内存日志 → 不具备 | 新增 `templates/SkeletalDemo`（300 骨架、单图集、脚本/场景/assets.json/manifest、含压力场景）；新增运行期采集：建议 Player 增 `--bench-runtime=N`（或扩展 `--probe`）在退出时打印 `avgFps / p95FrameMs / peakManagedBytes=GC.GetTotalMemory(false) / Gen0`；断言 `avgFps>=60`（或文档约定的下限）、`peakManagedBytes < 250*1024*1024`。同时静态断言 Demo 的 `game.json` EnabledModules 含 skeletal、资产含 .skel/.skatlas、场景引用 300 个 SkeletonRenderer | **必须**：真实桌面跑 60fps（F3/Profiler 截图；窗口 1024×768 或约定分辨率；记录机器 CPU/GPU） | FPS 受机器/窗口/VSync 影响大：需固定分辨率、记录硬件、定义容差；自动采集埋点属于新 Player 代码（§9 无此接线） |

### 3.3 建议新增的 bench 输出/门禁

- 行格式：`BENCH <id> <name> value=<数值><单位> budget=<数值><单位> PASS 或 FAIL`（如 `BENCH SKELB02 update_64b_ik median_us=8.4 budget_us=20.0 PASS`）。
- 汇总：`SKELBENCH_ALL_PASS` / `SKELBENCH_FAILED=n`；退出码 0/1；并把完整输出落盘（`--bench-report <path>` 可选）。
- 建议 P1 就加最小集：`SKELB05`（0 分配）即使还没有完整 `--bench`，也要在 ConsoleVerify 的 `SKEL` 段跑 600 帧断言；P4 再把 9 项收进 `--bench`。
- 本次实测的 Release 构建说明 `-c Release` 可用；但 Release 运行未跑，基线无性能数字可比。

### 3.4 实施状态（2026-12-20，task-49/55 落地后）

- `ConsoleVerify --bench` 已实现（`SkeletalBench.cs`；`Program.cs` 顶部入口；`--bench-report <path>` 落盘；`BENCH SKELBxx ...` 行 + `SKELBENCH_ALL_PASS`/`SKELBENCH_FAILED=n` + 显式退出码 0/1；普通模式无参数行为不变）。夹具 `bench_48b/64b_ik/mesh1024/200k`（200k 为 253323B / 64 骨 / 1024v / 1 动画）。
- Release 终测（bench-release-4/5.log）：`pass=9 fail=0 blocked=1` → `SKELBENCH_ALL_PASS`、exit 0；SKELB01 14.775/12.809ms、02 17.515/17.710µs、03 8.082/9.085µs、04 0.586/0.818ms、05 0 B/600f、06 1 段、07 15156 B、08 max_delta 0。
- **SKELB09 为证据校验（非 bench 现场跑 Player）**：读 `templates/SkeletalDemo/evidence/run7.metrics.log` 最新 `SKELETAL_DEMO_FINAL`（avgFps=61.94≥59、peak 24.1MB<250、active 300、distinctData=1、sharedData=true、result=PASS）+ `validate-r9.log`（PLAYER_VALIDATE_PASS）→ PASS；F3/Profiler 留图仍人工。**SKELB06G**（GPU draw call / 整屏 +1 Sprite）仍 BLOCKED（无 GPU batch）。
- H4 口径实测：300×48b 无网格 0.54–0.82ms（≤4ms PASS）；300×(48b+1024v mesh+deform) 04B 信息项 6.99–7.70ms（无预算，待裁决/维持无网格口径）。
- Debug 未优化构建下 SKELB02/03 超预算 → `SKELBENCH_FAILED=2`、exit 1（FAIL 路径已验证，bench-debug-failpath.log）；Release 为基准配置。

---

## 4. §13 阶段验收矩阵（验收项 → 现有/新增/人工）

> 约定：**现有**＝现在就能跑且已实测；**改现有**＝要在已有断点上改造；**新自动**＝必须新增断言/工具；**人工**＝按 §6 流程。编号 `SKEL01–60`、`SKELB01–09`、`MBS1–5` 均为**本报告建议**（文档未规定 P3/P4 编号，D9）。

### 4.0 每阶段统一收尾门禁（§13:468）与当前实测

| 门禁 | 命令 | 实测/现状 | 缺口 |
|---|---|---|---|
| Engine 构建 0 error | `dotnet build src/Engine/StoneEngine.sln -c Debug --nologo -v q -nodeReuse:false` | **exit 0 / 31.9s**（0 error / 938 warning） | 保持；验收判 `: error ` 行数=0 且 exit 0 |
| Editor 构建 0 error（含 SelfCheck） | `dotnet build src/Editor/StoneEngine.Editor.sln -c Debug --nologo -v q -nodeReuse:false` | **exit 0 / 34.0s**（0 error / 1082 warning） | 保持 |
| `Scaffold verify-save` PASS | `dotnet run --project tools/StoneEngine.Scaffold/StoneEngine.Scaffold.csproj -c Debug -- verify-save` | **exit 0 / 21.6s / 12 PASS / 0 FAIL** | 保持；P3 加 `SkeletalSaveRegistration` 需同步 `Scaffold/Program.cs:171-178` 与 `SaveSystemInitializer`（见 §2） |
| 对应 ConsoleVerify 段 `*_ALL_PASS` | `dotnet run --project tools/StoneEngine.ConsoleVerify/StoneEngine.ConsoleVerify.csproj -c Debug --no-build`（当前无参数；全量） | **exit 0 / 12.4s**；1902 PASS、**5 FAIL**、97 `*_ALL_PASS`；`VIDEO_ALL_PASS` 有；**无 SKEL** | **H1 阻断**；需新增 `SKEL00..` 与 `SKEL_ALL_PASS`；门禁要“FAIL 集合不扩大 + 新增 SKEL 段全 PASS”而非“exit 0” |
| 编辑器 `--selfcheck` PASS | `src/Editor/StoneEngine.Editor.SelfCheck/bin/Debug/net8.0-windows/StoneEngine.Editor.exe --selfcheck --smoke=90` 或 `dotnet run --project tools/StoneEngine.SelfCheck -- --engine --editor` | **exit -532462766；54 PASS；SelfCheck 汇总 FAILED(3)** | **H2 阻断**；先修再谈 Editor 自检 PASS |
| 文档/CHANGELOG/记忆归档 | 人工 diff/审阅 | 未验证 | 需人工；建议加静态小断言（如 index 含 25-skeletal-animation、README 目录） |

### 4.1 P0 模块地基

| §13 P0 验收项（:472-473） | 验证方式（真实命令/断言） | 当前状态（实测/源码） | 需新增/修改的自动化断言 | 类型 |
|---|---|---|---|---|
| 两套解决方案构建 0 error | §4.0 两条 build | 已实测 exit 0（未含 skeletal） | 保持；加 `StoneEngine.Skeletal` 后仍需 0 error | 现有 |
| `verify-save` PASS | §4.0 | 已实测 12 段 PASS | 保持；P3 加参与者名单 | 现有 |
| `EM02` / 模块闭包测试 PASS | ConsoleVerify EM 段 | **EM02 当前断言 `OptionalIds.Count == 10` 且 `Contains("video")`（`Program.cs:15928-15933`）** → 加 skeletal 后必须 10→11 并加 `Contains("skeletal")`（文档这一处正确） | 改 EM02：`Count==11 && Contains("skeletal") && Contains("video")`；新增闭包断言：`ResolveEnabled(["skeletal"])` 应含 `skeletal, animation, rendering, script, resources`（依赖 animation；不得拉入无关）；若 `Save.Dependencies` 加 skeletal：`EM06`（`:15945-15949`）应加 `Contains("skeletal")`；新增 `GetScriptExtraAssemblies(["...", "skeletal"])` 含 `StoneEngine.Skeletal` 的断言（仿 EM12） | **改现有 + 新自动** |
| 未启用 `skeletal` 的既有工程/测试**零变化** | 全量 ConsoleVerify + MB 模块构建段 + `Scaffold` | ConsoleVerify 基线已 5 FAIL（H1，属于“已存在”不是 skeletal 回归）；MB 相关现有断言全部按 10 个可选模块写死 | **必须同步（否则加模块即 FAIL）**：① MB08 排除列表（`:16323-16329`）加 `StoneEngine.Skeletal`（否则它不会检查 skeletal 是否被裁掉）；② MB12 `biExcluded.Count == 9 → 10`（`:16367`）并含 skeletal；③ MB16 deps 排除断言（`:16387-16389`）加 `!deps.Contains("StoneEngine.Skeletal")`；④ MB36 legacy 保留（`:16619-16620`）加 skeletal；⑤ `MbCreateHost` 的 stub `libs`（`:16154-16160`）加 `StoneEngine.Skeletal`（否则新模块构建/裁剪测试无真实对象可裁）；⑥ `tools/StoneEngine.ConsoleVerify/StoneEngine.ConsoleVerify.csproj` 加 `StoneEngine.Skeletal` ProjectReference（Video 在 `:24`）；⑦ `MbCreateHost` 的 pdb/xml 列表（`:16169-16175`）按同类加 skeletal（若断言覆盖）。**门禁**：新增 `SKEL` 段之前先记录 H1 的 5 FAIL，之后 FAIL 仍仅这 5 条 | **改现有（必须）** |
| `skeletal` 启用时脚本工程引用与模块裁剪断言（同 Video） | 新 `MBS1–MBS5`（仿 `MBV1–MBV5`，`Program.cs:16423-16462`） | 现有只有 MBV（video）；无 MBS；`MbCreateHost` 无 Skeletal stub | 新增 MBS1–MBS5：MBS1 显式模块安全三包构建成功；MBS2 引擎包含 `StoneEngine.Skeletal.dll` + `StoneEngine.Animation.dll`，排除 Physics/Aether（及未启用其它模块）；MBS3 解包 `hostDirectory` 校验通过；MBS4 `deps.json` 含 `StoneEngine.Skeletal`、`StoneEngine.Animation` 且无 Aether/Physics；MBS5 `game.json EnabledModules` 等于闭包（模块目录队友建议顺序 `[rendering,script,resources,animation,skeletal]`——须以 `ResolveEnabled` 实际顺序断言）；另加 `build-info excludedModules` 含 `skeletal`（关闭时）。**不要只断言 contains 旧集合** | **新自动** |
| `SKEL00` 模块注册/闭包断言 | 新文件 `tools/StoneEngine.ConsoleVerify/SkeletalTests.cs`（参考 `VideoTests.cs`；挂点仿 `Program.cs:17016-17026`） | **不存在**（`SKEL` 0 命中） | SKEL00：`EngineModuleIds.Skeletal=="skeletal"`；目录 `Find("skeletal")` 的 AssemblyName、可选、Dependencies==[animation]；`OptionalIds.Count==11` 且含 skeletal；`CatalogVersion == 4`；`GetScriptAssemblies(含 skeletal)` 含 `StoneEngine.Skeletal`；`SKEL_ALL_PASS` 汇总；确保「未启用 skeletal」的脚本程序集列表不含 Skeletal | **新自动** |
| 文档修正（§9:392/:472） | 人工 | 当前 `CatalogVersion=3`，不是 2 → 文档“2→3”错 | 文档改为 **3→4**；同时补 §9 的 Player probe / SceneProjectGame 接线；补 §6/§7 阶段不一致（diagram 已列） | 人工/Doc |
| 编辑器接线（引导/扫描/分组/资产种类） | 现有 ConsoleVerify 有 AssetKindRegistry 类的测试可仿；Editor 自检 P4 | Editor 当前自检基线崩（H2） | 新增无头断言：`AssetKind.Skeleton/SkeletonAtlas` 扩展名分类（.skel/.skelb→Skeleton、.skatlas→SkeletonAtlas）；`AssetEditorRegistry` 能力路由；`EngineModuleCatalog` 模块分组名；组件扫描含 `SkeletonRenderer`；编辑器 UI 菜单/面板走人工 M8 | 新自动 + 人工 |
| 文档/CHANGELOG | 人工 | — | 更新 `docs/CodeWiki/README.md`、根 README、CHANGELOG、25 文档 | 人工 |

### 4.2 P1 运行时内核 + Region 渲染闭环（MVP）

| §13 P1 验收项（:477-478） | 验证方式 | 当前状态 | 需新增断言/夹具 | 类型 |
|---|---|---|---|---|
| 手写 2 骨 2 Region 夹具在**编辑器视口**与 **Player** 中按关键帧动起来 | 人工流程 **M1** + 自动底层断言 | 无 skeletal 代码/夹具/工程 → 不具备；Editor 自检 H2 阻断 | 夹具 `TestAssets/Skeletal/min_2bone_2region.skel` + `.skatlas` + 小 PNG；自动：SKEL03/05/06/07（解析/曲线/状态机/顶点）；手动 M1 | 人工 + 自动 |
| `--shot/--probe` 像素对拍（与同位置 Sprite 对齐，位移/旋转/缩放/翻转/alpha，误差 ≤1px/1 色阶） | 人工流程 **M2** + 新图像 diff 工具 | **不具备**：`--probe` 无骨骼；无 diff 工具；无 fixture；Player shot 可用但无比较 | 新增 `tools/StoneEngine.ImageDiff`（或 PS/Python 脚本；本机 bundled Python 3.12.14 + Pillow 12.3.0 已验证可读 shot.png）；基准图/生成器；diff 判据（见 M2 与 D10）；Player probe 加 skeletal 字段；用例矩阵 5 种变换。**注意（render-assets）**：对拍只能用 Default 内置 Batch 层且无自定义 shader 的 Sprite——`SpriteRenderer.Render` 单对象走 AlphaBlend（预乘，`:120`），Batch 默认桶走 NonPremultiplied（`:332`），混用语义不同；避免 YSort 层（未实现 ITransform2DRenderable 的骨架不参与 Y 键） | **新自动（截图+diff）+ 人工复核** |
| 单骨架稳态 **0 分配** | `SKELB05` 轻量版（600 帧 `GC.GetAllocatedBytesForCurrentThread` 差=0） | 无断言；`FrameProfiler` 只有采样 | 在 SKEL 段新增 600 帧断言（与 §3 SKELB05 同协议）；预热、单线程、仅内核、无事件 | **新自动** |
| 既有测试全 PASS | 全量 ConsoleVerify + builds + verify-save + SelfCheck | **不满足**（H1/H2） | 修 H1/H2 或批准“基线豁免+无新增 FAIL”；不得写“全 PASS” | 门禁 |
| `SKEL01–SKEL12` | 新 `SkeletalTests.cs`；调用现有 `Check`；结束时 `SKEL_ALL_PASS` | 0 实现 | **建议编号（非文档规定，待确认）**：01 Affine2D 本地合成顺序/ToWorld/ToLocal/分解往返（容差 1e-4）；02 五种 Inherit × shear × 负缩放 × 骨架缩放；03 `.skel`/`.skatlas` 解析（含 format/version 拒绝、rotate/xy/size/orig/offset/index）；04 曲线 linear/stepped/Bezier（Newton/边界/旋转最短路径）；05 单轨状态机 play/loop/once/timeScale/double 累计；06 事件区间 `(lastTime, time]` 的 t=0/t=duration/跨循环/timeScale=0 边界（注：现有 AnimationPlayer 用 `[from,to)`，口径相反，见 runtime-core，需写死期望）；07 Region 顶点/UV/变换/AABB；08 `ManifestParser` 别名 + loader 注册 + 资源引用计数释放；09 `SceneSkeletonBinder` 幂等/解绑；10 `SkeletonRenderer` 组件扫描/Unique/`SceneProperty`/API 面；11 `SkeletalRendererInstaller` 幂等 + `RenderManager.Renderers` 只注册一次 + `GetMatchRendererType`；12 `SKEL_ALL_PASS` + 既有 Animation 段无新 FAIL | **新自动** |

### 4.3 P2 网格蒙皮、约束、皮肤与多轨混合

| §13 P2 验收项（:482-483） | 验证方式 | 当前状态 | 需新增断言/夹具 | 类型 |
|---|---|---|---|---|
| 导入的**真实 Spine 角色**（idle/run/attack + IK 脚 + 加权网格）正确播放 | 人工 M3：需有许可的 Spine Editor 导出 + 转换报告 | **不可执行**：无素材/无 SpineImport；§6.4:224 只承诺迷你夹具（H6） | 需 lead 定 D8：提供合法测试素材或改写验收为“自制 4.0–4.3 夹具覆盖 mesh/IK/多动画”；导入器 CLI 与报告断言见下 | 人工（被阻断） |
| `SKEL13–SKEL30` PASS（IK 容差 1e-3、Path 参考点、混合权重/队列/事件边界、加权网格 CPU 参考一致、0 分配） | 新 `SkeletalTests.cs` 扩展 + fixture | 0 实现 | **建议编号**：13 非加权网格 vs CPU 参考；14 加权 ≤4 影响 LBS vs CPU；15 deform add/replace + 绑定局部；16 IK 1 骨；17 IK 2 骨 可达/过近/过远 stretch/compress/uniform/softness/bendPositive/mix 0/0.5/1（等边 `target=(1,0)` 正反 bend 等）；18 TransformConstraint 六偏移/mix/local-world/relative；19 PathSolver 距离→位置/切线 vs 参考点，spacingMode/rotateMode；20 IkChainSolver FABRIK/CCD 收敛（≤8 迭代/≤1e-3）；21 约束 updateOrder 稳定排序 + 受影响子树重算；22 Skin 查表/mix-and-match/SetAttachment/skin 标记生效；23 DrawOrder 时间轴偏移语义（不重建对象）；24 Point/BoundingBox 附件 ToWorld/命中；25 多轨 Set/Add/AddEmptyAnimation/ClearTrack/delay/queue；26 交叉淡化 alpha/mixingFrom 链/自混合保护/mixDuration 覆盖；27 Setup/First/Replace/Add/Multiply（如实现）语义；28 事件/附件/绘制顺序阈值（含 eventThreshold 共 4 个）比较方向；29 SpineImport 4.0–4.3 迷你夹具黄金快照 + 报告计数；30 SpineImport 不支持/有损显式列出 + 退出码；**另加** 0 分配（SKELB05 同款）与 PathAttachment 阶段矛盾（§7.3:259 写 P3、§13:482 写 P2）需在文档统一 | **新自动** |
| 像素对拍扩展（加权变形/裁剪前的绘制顺序/换肤） | 人工 M4 + 图像 diff（M2 工具复用） | 不具备 | fixture 场景（加权网格位移、drawOrder 叠放、换肤后图集区域变化）→ 截图对比；判据同 M2 + 语义目视 | 半自动 + 人工 |
| 既有 Animation 模块测试全 PASS | ConsoleVerify 全量 | 当前基线 5 FAIL（H1），Animation 相关本身未失败 | 保持零新增 FAIL；桥接在 P3，P2 不应改 | 门禁 |
| 最小版 `StoneEngine.SpineImport` + 4.x 黄金夹具 | CLI + 4 份黄金 JSON/atlas（4.0–4.3） | 不存在 | 断言 CLI 参数/输出/报告；黄金文件签入；解析器覆盖 region/mesh/约束/基础时间轴；生成器可复现。render-assets 提示：4.0/4.1 与 4.2/4.3 字段结构不同（见 §4.6） | 新自动 |

### 4.4 P3 物理约束、裁剪、混合模式、状态机桥接、存档与完整导入

| §13 P3 验收项（:487-488） | 验证方式 | 当前状态 | 需新增断言/夹具 | 类型 |
|---|---|---|---|---|
| Animation 既有状态机/事件/存档测试逐条 PASS（桥接零回归） | 全量 ConsoleVerify + verify-save | 基线 H1/H2；P3 改动后逐条对照 | 新自动：`Animator` 适配器逐行为回归（现有 Animation 段）；**补验收缺口**（risk-decisions #3）：仅挂 `SkeletonRenderer` 的节点被 `.asm` 状态机正向驱动（ClipStarted/ClipFinished/ExitTime 条件、Play/CrossFade 映射 0 号轨）——该条 §13 P3 验收没写，交付却有 | 新自动 |
| 物理约束 30/60/144Hz 确定性断言 PASS | `SKELB08`（§3） | 不具备 | 见 §3 SKELB08；加固定子步/溢出丢弃/重置/停止推进测试；30/60/144 用 1.0s 对齐 | 新自动 |
| 混合模式像素取样与参考色一致 | 人工 M6（截图取样）+ 参考色断言 | 无 shader/fixture；StencilEnabled 默认 false（`RenderingSettings.cs:135`，risk-decisions 核对） | 需先定义参考色（例如白 1×1 纹理 × Tint × 混合背景；Normal/Additive/Multiply/Screen 各一；双色染色参考公式）；Pixel 取样由 M6 的 diff 工具读取指定坐标断言容差；**当前无自动能力** | 半自动 + 人工 |
| 存读档后轨道时间/皮肤/附件一致 | 自动断言 + 人工 M7 | 参与者未登记；无夹具 | 新自动：在 `ConsoleVerify` 造 `SkeletonRenderer` 场景 → Save → 改状态 → Load → 断言 asset 名/皮肤/附件覆盖/插槽色/轨道时间/循环/倍速；**不存** Data/atlas/texture；物理偏移默认重置（可选项另测）；`SaveSystemInitializer` 与 `Scaffold/Program.cs:171-178` 同步 `SkeletalSaveRegistration`（否则 verify-save 不覆盖） | 新自动 + 人工 |
| 启用 `skeletal` 三包构建/模块裁剪测试 PASS | MBS1–MBS5（§4.1） | 不具备 | 同 P0 MBS；P3 再跑一次 | 新自动 |
| `verify-save` PASS | §4.0 | 已实测 PASS（未含 skeletal） | 保持；+ 新参与者 | 现有 |
| 交付中但验收未提：Clipping 降级告警、`SkeletonEventDispatcher`+[EventCallback] 端到端、完整导入、导入菜单、物理时间轴、双色 | 见 §7 缺口 | 无 | 新增：无头断言（Clipping 在 RT `DepthFormat.None` 时一次告警+跳过；模板可用时走 StencilScope——GPU 部分人工 M6）；EventDispatcher 用 `ScriptEventMethodReflection` 0/1 参/白名单/去重告警/热重载（仿现有 4.22 测试）；导入报告/完整附件；Editor 菜单路由无头断言 + 人工 M8 | 新自动 + 人工 |
| 建议编号 `SKEL31–SKEL50`（文档未规定） | — | — | 31–35 物理（弹簧公式/子步上限与丢弃/timeScale=0/重置/插值不改逻辑/每实例隔离）；36 Clipping 降级逻辑；37 3 混合模式+双色 CPU 参考；38 `IAnimationClipHost` + .asm 桥接；39 EventDispatcher；40 存档往返；41 完整导入报告；42 导入菜单/AssetKind 路由；43–45 MBS/模块；46 事件阈值；47–50 预留/`SKEL_ALL_PASS` | 新自动 |

### 4.5 P4 编辑器工作流、二进制与性能收尾

| §13 P4 验收项（:492-493） | 验证方式 | 当前状态 | 需新增断言/夹具 | 类型 |
|---|---|---|---|---|
| 编辑器自检 PASS（面板打开/切换/拖动/路由） | `--selfcheck --smoke=90`（`SelfCheck` 或直接 exe） | **H2 崩溃**；54 PASS；阈值 120 | 先修 H2；新增 SkeletonViewerPanel 自检（打开/切换/拖动/路由/播放控制/皮肤下拉/事件标记）；人工 M8 | 改现有 + 新自动 |
| `.skelb` 往返一致 | 新自动 SKEL | 不存在 | 读/写往返字节或对象等价；魔数 `STSK` + 版本；loader 按魔数/文件名选择；坏版本拒绝；JSON 永久保留；建议 `SKEL51` | 新自动 |
| §12 全部预算达标并打印实测 | `dotnet build ... -c Release` + `ConsoleVerify --bench` | **--bench 不存在**；0/9 具备 | 见 §3（SKELB01–09）；Release；输出行 + `SKELBENCH_ALL_PASS` + exit 0/1；CI 门禁解析标记 | 新自动 |
| 压力场景 60 FPS / 托管内存 < 250 MB | `templates/SkeletalDemo` + Player 运行时采集（新埋点）+ 人工 F3/Profiler | Demo/埋点均不存在 | 见 SKELB09；人工 M9 | 新自动 + 人工 |
| 全量回归（两套解决方案构建 + verify-save + 所有 ConsoleVerify 段 + Editor SelfCheck）PASS | §4.0 | 现状基线 H1/H2 不绿 | 先解决 H1/H2；最终以“无新增 FAIL + SKEL 段全 PASS + 修复后基线全 PASS”记录 | 门禁 |
| 调试叠加（骨骼层级/IK 目标/网格线框）与检查器分组 | 人工 M8；可加无头几何断言（叠加点/线数据） | 不存在 | 新自动：DebugDraw 几何数据（骨骼轴/关节/连线/包围盒/网格线框/IK 目标/Path 采样）可无头断言；渲染效果人工；建议 `SKEL52` | 新自动 + 人工 |
| `SkeletonViewerPanel`、`SkeletalDemo`、`DynamicVertexBuffer` 复用、文档 | 人工 + 自动 | 不存在 | 面板自检；Demo 存在性/可加载断言（`SKEL56`）；动态缓冲复用后仍 0 分配/统计不变（`SKEL55`）；docs/README/CHANGELOG 静态检查 | 混合 |
| 建议编号 `SKEL51–SKEL60` | — | — | 51 .skelb 往返；52 DebugDraw 数据；53 Viewer 面板路由（无头）；54 `--bench` 入口/退出码/标记；55 动态缓冲后 0 分配；56 Demo 资产/模块清单；57 文档索引；58 全量回归脚本；59–60 预留 | 新自动 |

### 4.6 render-assets 补充验收点（队友报告转述，未独立复核；详见其 report §5）

| 组 | 要点（file:line 为队友给出） | 应落到哪条验收 |
|---|---|---|
| 契约 | `typeof(IRenderable<IRenderer>).IsAssignableFrom(typeof(SkeletonRenderer))`；`GetMatchRendererType()==typeof(SkeletalMeshRenderer)`；new 后 `Layer!=null && Visible==true`（仿 `ConsoleVerify/Program.cs:7605-7618` N3.11） | P1 SKEL10/11 |
| 收集/排序 | Default 层 2 骨架同 Order → 同一次 `BatchRender`；不同 Order 被 Sprite 切开；自定义层默认 `Single` 不进 Batch（`RenderLayer.cs:41,358-363`；`RenderManager.cs:1067-1109,1110-1184`）；YSort 层中未实现 `ITransform2DRenderable` 的骨架不参与 Y 键（`RenderManager.cs:125-131,1281-1290`） | P1 无头排序断言 + M2 |
| 图层链/相机 | 全过滤为空仍须 blit `InputTexture`（`ParticleRenderer.cs:59-75`；`RenderManager.cs:637-641,1134-1137`）；骨架之后同层再有批次时 Camera/ViewMatrix/ProjectionMatrix/FrameIndex 不得丢（用 7 参 `RenderInfo`：`CanvasRenderer.cs:285-295` / `Renderer3D.cs:254-264`；`SpriteRenderer` 的 4 参 `:165,360` 会丢，别当样板）；`StrictCameraPropagation` 只检 Camera（`RenderManager.cs:1029-1054`），矩阵/帧号需额外断言 | P1 图层链/相机断言 + M2 |
| Stencil/RT | 默认 `StencilEnabled=false`（`RenderingSettings.cs:135`）→ 只告警一次、按未裁剪画；true 时 Write/Test 生效（仿 `EditorApp.SelfCheck.cs:1328-1378`）；RT 默认 Depth24，降级链 Depth24Stencil8→Depth24（`RenderTargetDesc.cs:82-84`；`GraphicsDeviceCapabilities.cs:109-120`）；batch 返回后 `SpriteRenderConfiguration.StencilDepth==0` | P3 SKEL36 + M6 |
| Shader 编译 | `StoneEngineShaderCompileFatal` 默认 **false**（`Shaders.props:22`）→ **build 0 error 不代表 skeletal.fx 编过**；需 `LoadEffectFromFile` 不抛 + `Pass` 数>0 的断言，或把 Skeletal 工程设 `CompileFatal=true`（并加一条故意坏 fx 的负向检查） | P1 新增断言（D14） |
| 导入器 golden 差异 | 4.0/4.1（骨骼 transform + 根级 ik/transform/path）、4.2（inherit、physics、fps、*Global、逐分量 curve）、4.3（constraints[]+type、slider 不支持报项、clipping inverse 不支持报项）；`.skatlas` 支持 bounds/offsets/pma/rotate 90/180/270 与旧 xy/size/orig/offset；资产名唯一性（skel/skatlas/png 三重重名会 `Load<T>` 抛：`ResourceManager.cs:188-193`；`AssetCatalog.cs:153-159`） | P2 SKEL29/30 + M3 |

---

## 5. 测试夹具与测试数据清单（全部需新增）

| 夹具/资产 | 用途（对应断言） | 关键规模/内容 | 建议位置 | 备注 |
|---|---|---|---|---|
| `min_2bone_2region.skel/.skatlas` + 小 PNG | SKEL03/05/06/07 + M1/M2 | 2 骨 2 Region，linear/stepped/Bezier、事件、rotate/translate/scale | `tools/StoneEngine.ConsoleVerify/TestAssets/Skeletal/` | 手写；黄金对照 |
| `affine_matrix.skel`（或内存构造） | SKEL01/02 | 5 种 inherit × shear × 负缩放 × 骨架缩放 | 同上（或纯内存） | 数值断言 1e-4 |
| `bench_64b_ik.skel` | SKELB02 / SKELB05 | 64 骨、2 IK、1 Transform、1 Path、无网格 | 同上 | 断言 counts |
| `bench_mesh1024.skel` | SKELB03 / SKEL14 | 1024 顶点、≤4 影响、带 deform | 同上 | 需要非加权版作对照 |
| `bench_200k.skel`（生成器/静态） | SKELB01 | ≥200KB（204800B）JSON，含 64 骨+1024 顶点+动画 | 同上 | 文件大小断言；避免空白填充作弊（断骨/顶点数） |
| `bench_300x48` 组合 | SKELB04 / SKELB06 / SKELB07 | 300 实例共享 1 Data（48 骨）；内存 100 实例 | 同上或运行时构造 | 引擎/图集 1 页 |
| `physics_spring.skel` | SKELB08 + 物理 SKEL | 1 PhysicsConstraint，各通道/limit/gravity/inertia/wind | 同上 | 30/60/144 对齐 |
| 混合/裁剪/双色夹具 + 参考图 | §4.4 / M6 | Normal/Additive/Multiply/Screen、双色、带 Clipping 的骨架；参考色清单 | 同上 + 人工基准图 | 参考色需先写进文档 |
| 300 骨架 `SkeletalDemo` | SKELB09 / M9 | 场景 + assets + manifest + `.smgproj`；60FPS 压测 | `templates/SkeletalDemo/` | 模板/playbook 与 VideoDemo 类似 |
| Spine 4.0–4.3 迷你夹具（4 份） | 导入器 SKEL29/30 | region/mesh/约束/时间轴/曲线/附件结构样本 + 期望 .skel/.skatlas | `TestAssets/Skeletal/SpineImport/` 或导入器测试夹具 | 自己制作（避免商业素材），需注明来源 |
| “真实 Spine 角色” | P2 人工验收 M3 | 需许可素材（idle/run/attack+IK+mesh） | 不入库（或经批准） | **D8 待决策** |
| 像素基准图（golden PNG） | M2/M4/M6 | 与 fixture 同版本生成，可复现；记录生成命令/机器/分辨率 | `TestAssets/Skeletal/Golden/` 或临时 | 需定义更新流程；1024×768 虚拟分辨率 |
| 旧动画回归样本 | 桥接零回归 | 现有 Animation/`.asm` 夹具复用 | 现有 | 新增“仅 SkeletonRenderer”的对照 |

---

## 6. 必须人工测试的完整流程（步骤 / 输入 / 预期 / 失败判据）

> 自动化无法覆盖：GPU 真实渲染、像素观感、编辑器交互、FPS/内存、导入后美术正确性。每条都给出可复现输入与判据。下列“当前状态”为本次基线：均因无 skeletal 实现而**未执行**。

### M1（P1）编辑器 + Player 的 2 骨 2 Region 最小闭环

- **前置/输入**：P1 交付；一个启用了 `skeletal` 的测试工程（或 `templates/SkeletalDemo` 的早期版本），`Content/Characters/hero.skel` + `hero.skatlas` + 页 PNG；场景节点挂 `SkeletonRenderer`，`SkeletonAsset=Characters/hero`、`InitialAnimation=run`、`Loop=true`、`AutoPlay=true`、`TimeScale=1`。配置：`EnabledModules` 含 `rendering,script,resources,animation,skeletal`。
- **步骤**：
  1. Editor 打开工程；新建/打开场景；添加节点并“添加组件 → 骨骼动画/SkeletonRenderer”；确认组件出现在模块分组中。
  2. 在 Inspector 设置上述字段；保存场景；关闭重开，核对字段持久化（含 `SkinName`、`Tint`、`Loop`）。
  3. 在视口观察 2 个 Region 按 rotate/translate 关键帧运动；切换 `InitialAnimation`、暂停/播放、`TimeScale=2`、`Loop=false` 到末尾行为。
  4. F5/F6 构建并运行 Player；等待 60 帧后关闭；确认 Builds/Debug/<Safe>/ 三包（`.exe/.gpkg/.spak`）生成，退出码 0。
  5. 运行三包 `--cache <tmp> --log-dir <tmp> --save-root <tmp> --probe`；再 `--smoke=60`；再 `--shot <abs.png> --shot-frame 30`。
  6. 退出后查看 Player 日志与截图。
- **预期**：组件添加/保存/重载正常；视口与 Player 都动画；`--probe` 输出 `PLAYER_PROBE_PASS` 且出现骨骼统计（新增后）；`--smoke=60` 输出 `PLAYER_SMOKE_PASS frames=60`；shot 为 1024×768 非空 PNG（>100KB，verify-all 判据）；日志无 `[ERROR]`/`Unhandled`；场景关闭/切换后资源引用计数归零（若日志/断言提供）。
- **失败判据（任一即 FAIL）**：视口不显示或静止；旋转方向/坐标与设计（Y 向下、角度制）相反；花屏/全黑/纹理错位；Inspector 字段丢失；build 或运行退出码非 0；日志出现异常/错误；`--probe` 无 skeletal 字段；shot 缺失或全黑；切换场景后资源泄漏。

### M2（P1/P2）像素对拍：Skeleton vs 同位置 Sprite（≤1 px / ≤1 色阶）

- **前置/输入**：同一 1024×768 虚拟分辨率、同一相机、**Default 内置 Batch 层**、无自定义 shader、后处理关闭的测试场景；A = `Sprite`（同页纹理，同世界位置/旋转/缩放/flip/颜色），B = `SkeletonRenderer`（单 Region、单骨、相同变换与 Tint）；二者同 `Layer`/`Order`，一次只显示其一。用例矩阵至少 5 组：① 平移（含非整数 37.5, 21.25）；② 旋转 30° / −45° / 90°；③ 缩放 (2,2) / (0.5,0.5)；④ 翻转 `FlipX=true` 与 `ScaleX=-1`；⑤ `Tint alpha=0.5`（以及纯色 Tint）。每个用例抓 `a.png` 与 `b.png`。
- **步骤**：用 Player `--shot <a.png> --shot-frame 30`（同场景切换可见性后重建）；或 Editor `--viewport-size=1024x768` + 截图；然后用**新增的** `ImageDiff` 工具比对（当前无工具；临时可用 bundled Python/Pillow：本机已验证 Python 3.12.14 + Pillow 12.3.0 可读 1024×768 RGBA shot）。diff 输出：两个 bbox（`alpha>0`）、bbox 四边差、最大通道差、超差像素数、差异图。
- **判据（建议，D10 待批准）**：`alpha>0` 的包围盒四边各差 **≤1 px**；两图都 `alpha==255` 的像素 `max(|ΔR|,|ΔG|,|ΔB|,|ΔA|) ≤ 1`；两侧都 `alpha==0` 的区域 α 差 ≤1；边缘抗锯齿像素若有差，需“内缩 1px 后比较”或允许给定容差并记录，不得整体放宽。另：在同一场景 B 前后各放一个 Sprite，确认骨架绘制后没有破坏后续 Sprite 状态（无花屏、无错位、无丢层）。
- **预期**：5 组用例全部满足阈值；前后 Sprite 正常；透明背景一致。
- **失败判据**：整体平移 >1px（矩阵/投影/行向量约定错）；旋转/翻转方向反；颜色差 >1 或 alpha 预乘错；bbox 尺寸错（UV/原点/缩放错）；骨架后 Sprite 花屏/丢层（SpriteBatch 未还原）；截图快照过期或尺寸非 1024×768。
- **当前状态**：不具备（无 skeletal、无 diff 工具、无 fixture）。

### M3（P2）真实 Spine 角色导入 + 播放（验收：idle/run/attack + IK 脚 + 加权网格）

- **前置/输入**：**有 Spine Editor 许可**的人导出的 4.0–4.3 JSON + atlas + PNG（含加权网格、2 骨 IK 脚、事件、idle/run/attack；或按 D8 改为批准的替代夹具）；`tools/StoneEngine.SpineImport` 已构建。
- **步骤**：
  1. CLI：`StoneEngine.SpineImport --spine hero.json --atlas hero.atlas --out Content/Characters/hero.skel --out-atlas Content/Characters/hero.skatlas [--copy-textures --texture-dir Content/Characters] [--report hero.import.txt]`；记录退出码。
  2. 阅读 `hero.import.txt`：成功项/有损项/不支持项及数量；“不支持”不得静默吞掉。
  3. Editor 打开工程，确认资源面板出现 `.skel/.skatlas`（带格式徽标）；打开骨骼预览/给节点挂 `SkeletonRenderer` 并播放。
  4. 依次播放 idle/run/attack；打开调试叠加：骨骼轴/关节、相连线、包围盒、网格线框、IK 目标/连线、路径采样；切换皮肤；观察加权网格形变与脚 IK 是否贴目标；对照 Spine Editor 参考截图。
  5. Player 打包运行 `--probe/--smoke=60/--shot`（三个动画各截一帧）；检查日志（事件、警告、异常、资源警告）。
- **预期**：退出码 0；报告无未解释的 unsupported/lossy；角色外观、附件位置、绘制顺序与参考一致；IK 脚落点正确不抖；加权网格变形平滑无撕裂；换肤正确；事件按时间触发；无 error/Unhandled。
- **失败判据**：任何缺件/错位/镜像/错层；网格撕裂/错权重；IK 不贴目标或抖动/翻转；应支持但报告列为不支持；静默丢弃；异常/崩溃；退出码非 0；事件漏/重。
- **当前状态**：**不可执行**（H6/D8）。

### M4（P2）多轨混合 / 换肤 / 绘制顺序 / 事件 / 约束的目视与日志

- **输入**：含两条动画（如 idle + attack）的夹具/导入角色；带 `events`（footstep）与 slot attachment 切换、drawOrder 关键帧；带 IK/Transform/Path 约束的样例。
- **步骤**：Editor/Player 中 `Play("idle")` 后 `CrossFade("attack",0.12)` / `AddAnimation("idle",0,true)`；在混合窗口内多次截图（确认姿态连续、无跳变）；切换皮肤后保留已装备附件（mix-and-match）+ `SetAttachment("weapon","sword")`；播放带 drawOrder 的动画确认绘制层次变化；监听事件日志（时间、名称、int/float/string）；调 `SkeletalAnimationState` 阈值参数观察 attachment/drawOrder/event 抑制；开启/关闭约束观察 updateOrder 影响。
- **预期**：交叉淡化平滑（无闪回/姿态跳变）；队列按 delay 接续；循环回绕无事件漏重；换肤后指定附件保留；drawOrder 正确；事件在预期时间触发（`(lastTime,time]` 边界，循环时逐圈补发）；约束顺序与数值一致；0 分配在无事件帧仍成立。
- **失败判据**：混合跳变/衰减错误；队列提前/延后；事件在 t=0 或 duration 时漏/重；跨多圈只发一圈（除超大跳变告警情形外）；附件/绘制顺序阈值方向反；换肤丢附件；约束反向/抖动；日志错误。
- **当前状态**：不具备。

### M5（P3）物理约束：观感 + 30/60/144Hz 稳定性

- **输入**：带 PhysicsConstraint 的头发/披风/挂件夹具（gravity/inertia/wind/damping/limit）；固定模拟 1.0s 的自动断言 `SKELB08`。
- **步骤**：在 Player 中观察头发/披风随移动、急停、转向的滞后与回复（不爆炸、不穿模、不永久抖动）；分别把游戏循环压到 30/60/144 FPS（或临时 dt 注入）观察终态一致；切动画/`SetToSetupPose` 后确认状态复位；`timeScale=0` 时冻结；开/关可选渲染插值确认仅观感不同、逻辑不变；读日志确认每帧子步数 ≤4、丢弃计数正确。
- **预期**：运动自然、有阻尼回稳；三种帧率终态误差 ≤1e-2（自动断言）；无 NaN/爆炸；复位/冻结正确；丢步计数只在超大步长出现。
- **失败判据**：发散/穿模/抖动不收敛；帧率不同导致终态差异 >1e-2；timeScale=0 仍推进；每帧子步 >4；丢弃未计数；NaN。

### M6（P3）混合模式 / 双色染色 / 裁剪（含无模板降级）

- **输入**：4 个混合模式夹具（Normal/Additive/Multiply/Screen）+ 双色（dark/light）夹具 + 带 ClippingAttachment 的夹具；参考色表；RT 分别处于 `DepthStencilFormat=None`（默认，`RenderingSettings.StencilEnabled` 默认 false）与启用模板缓冲两种配置。
- **步骤**：
  1. 默认设置下播放 Clipping 夹具：核对日志出现**一次**“裁剪不可用/跳过”类告警（且不每帧刷屏），画面按未裁剪绘制（与无 clipping 参考一致），调试叠加（若有）标红；不崩溃。
  2. 启用模板缓冲（项目/渲染设置）重跑：Clipping 区域正确裁掉外部，边界无泄漏；前后 Sprite/骨架层次正确；查看 RT 格式日志；batch 返回后 `SpriteRenderConfiguration.StencilDepth==0`（render-assets）。
  3. 用纯色 1×1 图 + 已知底色、Tint、alpha 分别截 Normal/Additive/Multiply/Screen 与双色；按参考公式取样指定像素，核对颜色（自动 diff 可做，但参考色先写进文档）。
- **预期**：默认路径 = 一次告警 + 按未裁剪画（不静默画错）；启用后 = 正确裁剪；4 种混合与双色像素值符合参考（容差需定义，建议 ≤1 色阶）；无状态污染。
- **失败判据**：无告警或每帧告警；模板不可用时抛异常/花屏；启用模板后仍不裁/裁错；混合模式色偏；双色染色错误；后续对象状态被污染。
- **当前状态**：不具备；注意默认 `StencilEnabled=false`（`RenderingSettings.cs:135`，risk-decisions 核对），即“开箱不裁剪”，验收必须测降级路径。

### M7（P3）状态机桥接 + `[EventCallback]` 端到端 + 存档读档

- **输入**：一个仅有 `SkeletonRenderer`（无 `Animator`）的节点 + 现有 `.asm` 状态机（含参数/过渡/ClipStarted/ClipFinished/ExitTime）；带 `[EventCallback]` 的脚本（0 参 + `AnimationEvent/int/float/string/Node` 单参）；存档测试场景。
- **步骤**：
  1. Editor 播放：触发参数/过渡，确认 `.asm` 状态机驱动骨骼动画切换，无 Animator 也工作；再放一个旧的仅 Animator 场景，确认行为不变（回归）。
  2. 触发动画事件，核对脚本回调次数/参数/时间；确认 `EventTriggered` 组件事件与 `[EventCallback]` 两条通路各自可达；确认未知/重复名字告警去重、热重载后仍可回调。
  3. 运行中改皮肤/附件/插槽色/轨道时间 → 保存（存档）→ 退出 → 重新读档：核对轨道时间（含播放中/混合中）恢复、皮肤/附件/插槽色一致、无重复绑定/资源引用计数正常；检查存档不含 Data/图集/纹理原始数据；物理偏移默认重置。
- **预期**：桥接/回调/存档全部符合 §7.7/§11；旧 Animator 行为零变化；无异常。
- **失败判据**：无 Animator 时不驱动；旧场景回归；回调漏/重/参数错；热重载后失效或告警刷屏；读档后时间/皮肤/附件不一致、重复加载/泄漏；存档写入不应存的数据。
- **当前状态**：不具备。

### M8（P4）编辑器工作流：导入菜单、SkeletonViewerPanel、检查器、调试叠加

- **前置**：P4 交付；H2 已修；准备 4.x 合法 JSON + atlas + PNG 与已有 .skel 夹具。
- **步骤**：
  1. 菜单「导入 Spine JSON」→ 选输入/输出/选项 → 生成 `.skel/.skatlas` 与报告；错误输入（不存在/版本过高/坏 JSON）应报错且不产出半成品。
  2. 资源面板确认 `.skel/.skelb/.skatlas` 分类与徽标；双击打开 `SkeletonViewerPanel`：检查动画列表（时长/循环）、皮肤下拉、插槽/附件列表、事件列表。
  3. 面板内播放/暂停/倍速/循环/时间轴拖动：画面与骨骼树（局部变换只读）同步；事件标记位置与事件表一致；逐项开关调试叠加（骨骼轴/关节/连线/包围盒/网格线框/IK 目标/Path 采样点）；切换皮肤、插槽、附件。
  4. 场景节点：添加 `SkeletonRenderer` → 检查器分组（Skeleton）字段完整：SkeletonAsset/SkinName/InitialAnimation/Loop/AutoPlay/TimeScale/Tint/Opacity/FlipX/FlipY/Filter/MaterialShader/UpdateOrder；改值即时生效（或重载后生效，按设计）；撤销/重做与保存重开。
  5. 选中节点时世界空间 DebugDraw 显示骨骼层级与 IK/path 目标；Profiler/F3 显示 SkeletalMeshRenderer 统计（骨架/顶点/三角形/段/draw call/重建数）。
  6. `--selfcheck` 复跑：新增面板/路由自检项全 PASS；无异常；退出码 0。
- **预期**：全部交互正确、无异常、无崩溃；面板/路由/自检项被真实执行（非空转）；Profiler 数值与场景规模一致。
- **失败判据**：菜单缺失/导入失败/半成品；资源被分错类；面板打不开/切换崩/拖动不同步/事件标记错位/皮肤切换无效；调试叠加漏项或错位；检查器字段缺失/不持久化；自检 FAIL；Profiler 无统计或数值明显不符；异常。
- **当前状态**：不具备；且 H2 先修。

### M9（P4）压力场景 `templates/SkeletalDemo`：300 骨架 60 FPS、托管 <250 MB

- **输入**：`templates/SkeletalDemo`（300 个 `SkeletonRenderer`，单图集；场景/test 工程/清单）；Player 三包；1440p 等更高负载可选。
- **步骤**：
  1. Editor 打开 Demo，F5 构建；记录输出三包与工程 EnabledModules（含 skeletal）。
  2. 运行 Player（固定 1024×768 虚拟分辨率；记录机器 CPU/GPU/驱动/电源模式）；按 F3/Profiler 观察平均 FPS（≥60）、帧时间、托管内存峰值（<250MB）、GC 次数；持续运行至少 0.5–1 分钟（含循环动画/事件），必要时 300 个角色同屏。
  3. 若实现了 `--bench-runtime=N`（建议），运行 600+ 帧并记录日志中 `avgFps/p95FrameMs/peakManagedBytes`；与 F3 截图互相印证。
  4. 切换窗口/暂停/失焦再回来，确认不爆炸、不泄漏、不 GC 抖动。
- **预期**：avg FPS ≥ 60（容差待 D7 定义）；托管内存峰值 < 250 MB；无持续 GC 抖动/无 OOM/无异常；Profiler 统计与 300 骨架一致（draw call ≤2 若同页同混合+1 Sprite 背景）。
- **失败判据**：avg <60 或明显卡顿；托管 >250MB；内存持续增长（泄漏）；异常/崩溃；F3 打不开或统计缺失。
- **当前状态**：Demo 与埋点均不存在（H3/H6）。

### M10（每阶段收尾 / 最终）全量回归

- **步骤**：依次执行 §4.0 六项；保存每次 ConsoleVerify 全量日志与 selfcheck 输出；对比基线（H1 的 5 条 + H2）确认“无新增 FAIL/异常”；确认 `SKEL_ALL_PASS`、`SKELBENCH_ALL_PASS`（P4）、`verify-save` 12 阶段 PASS、两套 build 0 error；检查 `CHANGELOG.md`、`docs/CodeWiki/README.md`、根 README、25 文档的阶段/编号/预算/接线清单更新（含 CatalogVersion 3→4、Player probe 接线、§5.2/§7.7 API 名、PathAttachment/LinkedMesh 阶段矛盾）。
- **预期**：除已登记并获批的基线问题外全绿；文档与实现一致。
- **失败判据**：任何新增 FAIL/异常；任一标记缺失；退出码/标记解析误判；文档未更新。

---

## 7. 待决策事项（需 lead / 人工裁决）与未验证项

### 7.1 待决策（D1–D14）

| ID | 事项 | 选项/建议 | 关联 |
|---|---|---|---|
| D1 | **基线红灯怎么处理**：H1 的 5 FAIL（模板被删）、H2 的 Editor SelfCheck 崩溃 | 修回模板 / 修 selfcheck 断言后再开工；或显式批准“基线豁免清单 + 仅要求无新增 FAIL”。**不得把现有 verify-all/SelfCheck 的 FAIL 说成 PASS** | §1.3、§4.0 |
| D2 | **300 角色 4ms 的口径**：是否带 1024 顶点网格 | 300×20µs=6ms、300×30µs=9ms 已超 4ms。建议：300×48 骨无网格测 4ms；带网格另立预算（如 ≤12ms 需批准）或放宽 4ms | §3 SKELB04、§12:455-457 |
| D3 | **16KB/实例**：按 §7.6 SoA 至少 18,880B（+slot/约束/状态） | 放宽预算至 ≥20KB（建议 32KB）或改缓冲设计；验收需明确“是否含 deformXY/worldXY” | §3 SKELB07、§12:460 |
| D4 | **GPU 统计与 probe**：计数放哪、整屏示例是什么 | 加 `SkeletalMeshRenderer` 统计 + 无头分段断言 + `Player` probe 字段；建议“整屏示例=300 骨架（单页/normal/无 clip）+1 Sprite 背景=2 draw call”；把 `SceneProjectGame` 加入 §9 接线清单 | §3 SKELB06、§12:459 |
| D5 | **`--bench` 语义/标记/退出码**：仅 bench 还是全量+bench；采样 N/预热；是否落盘报告 | 建议 `--bench` 仅 bench；N=31 中位；`BENCH ... PASS 或 FAIL` + `SKELBENCH_ALL_PASS`；**显式 exit code**；Release；当前 ConsoleVerify 无参数/无 ExitCode，需改 `Program.cs` 顶层 | §3.1、§3.3 |
| D6 | **0 B/frame 的边界**：内核 vs 组件/整帧；事件帧是否算 | 只测 Skeleton 内核（Apply/Update+约束+顶点装配），无 NodeTree/无事件；若要整帧 0 分配需先修 `Node.cs:811` 与事件反射分配（runtime-core 已证） | §3.1 第 7 条、§12:458 |
| D7 | **物理“终态 ≤1e-2”与 60FPS 压力判据**：参照解、是否含 ω、总时长；FPS 容差/硬件/分辨率 | 建议 T=1.0s，30/60/144 对齐到 120 个 h=1/120 子步；定义 `u`（及各通道）最大绝对差；压力场景记录机器/分辨率、avg≥60 与 p95 容差 | §3 SKELB08/09、§12:461-462 |
| D8 | **“真实 Spine 角色”验收**：无许可素材/无导入器；§6.4 只承诺迷你夹具 | 提供合法测试素材（有 Spine Editor 许可的人制作，不入库）或把验收改为“自制 4.0–4.3 夹具（含 mesh/IK/多动画）”；报告须明示 | H6、§4.3、§13 P2 |
| D9 | **测试编号**：P3/P4 未定义；本报告建议 SKEL31–60、SKELB01–09 | 需 lead 确认后写回 §13；否则实现者各自编号会冲突 | §4 |
| D10 | **像素对拍工具与容差**：工具放哪（C# 控制台 / PS / Python+Pillow）；“≤1px/1色阶”的精确定义（bbox/通道/抗锯齿/内缩规则）；基准图更新流程 | 建议新增 `tools/StoneEngine.ImageDiff`（C#，无 Python 依赖）或脚本；采用 M2 的 bbox+通道判据并明确边缘规则；截图必须固定 1024×768、同场景开关可见性 | M2、§4.2 |
| D11 | **文档不一致**：CatalogVersion 2→3（实际 3→4）；§5.2 `Apply(dt)` vs §7.7 `Update/Apply`；PathAttachment P3 vs P2 PathSolver；LinkedMesh P3 vs P2；§9 漏 Player probe 接线；Clipping/双色等 P3 验收缺口 | 由文档负责人在实现前统一（与 diagram/module-catalog/risk-decisions 报告合并） | H5、diagram、risk-decisions |
| D12 | **Player `--shot=` 等号形式首次 exit 3**：是否 Launcher 参数/缓存状态问题；verify-all 用等号形式 | 建议统一空格形式 `--shot <path>` 并复测；或修 Launcher；本次未查根因，不阻塞。 | §1.2 #10 |
| D13 | **Scaffold verify-save 参与者清单手抄**（`Scaffold/Program.cs:171-178`）：无数量断言，未来漏登记不会失败 | P3 同步登记 `SkeletalSaveRegistration`；建议加“注册 key 覆盖模块参与者”断言（否则只靠纪律） | §2、§4.4 |
| D14 | **Shader 编译开关**：`StoneEngineShaderCompileFatal` 默认 false → build 0 error 不能证明 `skeletal.fx` 编过 | 在 P1 加 `LoadEffectFromFile`/Pass 数断言，或 Skeletal 工程设 `CompileFatal=true` + 负向用例（render-assets 建议） | §4.6、§8.3 |

### 7.2 本次未验证 / 局限

- **未跑**：Editor `--build`（新三包）、`--validate`、`--smoke=N`、`--gui-resize-test`、`--repaint-test`、其它 `--selfcheck-*` 变体、完整 `tools/verify-all.ps1`（避免写 `tools/verify-last.log`）、Release 版 ConsoleVerify/基准（只跑 Release build）、`dotnet test`（仓库无测试框架）。
- **环境相关**：H2 在本机 1463×914 屏幕必现；其它分辨率/机器是否复现**未验证**。VideoDemo 三包是 21:16 的已有产物（非本次构建），其 probe/shot 验证代表“管道可用”，不代表新 skeletal 包。
- **文档/队友转述（未独立复测）**：`Node.cs:811` 分配、事件反射分配行号来自 runtime-core；`RenderingSettings.cs:135`、`DrawCalls` 注释、Save 参与者镜像来自 risk-decisions/editor-save/module-catalog；§4.6 各条来自 render-assets。本报告只在能直接 grep/实跑处标【已确认】。
- **无 skeletal 实现**：所有 `SKEL`/`SKELB` 断言与人工流程均为**方案**，本次无法执行、无性能数字；`--bench` 若现在传入会被忽略并跑全量测试。
- **性能预算**：全部为文档目标，无实测基线（Release 仅确认能构建 22.8s）；跨机器方差、CPU/GPU 基线未记录。
- **H1/H2 归因**：由 `git status` / `git diff` 证明是当前工作树改动/删除；未追溯到具体提交/作者（仅知 H2 断言在 `git diff` 中新增）。

---

## 8. 建议的可复制命令与门禁解析（含已实测 / 未实现）

### 8.1 已实测命令（可原样复跑；日志在 %TEMP%\skeletal-verify\）

`@powershell
$env:MSBUILDDISABLENODEREUSE = '1'
$env:DOTNET_CLI_USE_MSBUILD_SERVER = '0'
$logDir = Join-Path $env:TEMP 'skeletal-verify'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null

# 构建（已实测：Debug Engine 31.9s / Editor 34.0s；Release Engine 22.8s；均 exit 0）
dotnet build src/Engine/StoneEngine.sln -c Debug --nologo -v q -nodeReuse:false
dotnet build src/Editor/StoneEngine.Editor.sln -c Debug --nologo -v q -nodeReuse:false
dotnet build src/Engine/StoneEngine.sln -c Release --nologo -v q -nodeReuse:false

# 无头回归（已实测：exit 0 但 5 FAIL；全量约 12.4s）
dotnet run --project tools/StoneEngine.ConsoleVerify/StoneEngine.ConsoleVerify.csproj -c Debug --no-build 2>&1 |
  Tee-Object -FilePath (Join-Path $logDir 'consoleverify-baseline.log')

# 存档自检（已实测：exit 0 / 12 阶段 PASS / 21.6s）
dotnet run --project tools/StoneEngine.Scaffold/StoneEngine.Scaffold.csproj -c Debug -- verify-save 2>&1 |
  Tee-Object -FilePath (Join-Path $logDir 'scaffold-verify-save.log')

# 编辑器自检（已实测：exit -532462766；stdout 为 CP936）
$exe = (Resolve-Path 'src/Editor/StoneEngine.Editor.SelfCheck/bin/Debug/net8.0-windows/StoneEngine.Editor.exe').Path
Start-Process -FilePath $exe -ArgumentList '--selfcheck' -Wait -PassThru -WindowStyle Hidden |
  ForEach-Object { 'selfcheck exit=' + $_.ExitCode }

# 一键编排（已实测：exit 1 / FAILED(3) / 34.4s；日志 %TEMP%\StoneEngineSelfCheck\<时间戳>\）
dotnet run --project tools/StoneEngine.SelfCheck/StoneEngine.SelfCheck.csproj -c Debug -- --engine --editor

# Player：可复用 VideoDemo 现成三包（已实测）
$base = Join-Path $env:TEMP 'skeletal-verify\player-probe'
$exe = (Resolve-Path 'templates/VideoDemo/Builds/Debug/VideoDemo/VideoDemo.exe').Path
& $exe --cache (Join-Path $base 'cache') --log-dir (Join-Path $base 'logs') --save-root (Join-Path $base 'saves') --probe
& $exe --cache (Join-Path $base 'cache') --log-dir (Join-Path $base 'logs') --save-root (Join-Path $base 'saves') `
  --shot (Join-Path $base 'shot.png') --shot-frame 30     # 空格形式，已实测成功
`@

> 注：上面 `--shot` 那行末尾的 PowerShell 续行符在 Markdown 渲染里是反引号（本报告用 ` 占位写入）。

### 8.2 门禁解析（建议；当前 ConsoleVerify 无 exit code 语义）

`@powershell
$lines = Get-Content (Join-Path $logDir 'consoleverify-baseline.log') -Encoding UTF8
$pass   = @($lines | Select-String -Pattern '^PASS ').Count
$failLines = @($lines | Select-String -Pattern '^FAIL ')
$suites = @($lines | Select-String -Pattern '_ALL_PASS$').Count
"PASS=$pass FAIL=$($failLines.Count) suites=$suites"
$failLines | ForEach-Object { $_.Line }   # 当前：5 条 = SD01/SD02/SD05/SD09/SD10（H1）
# 建议最终门禁（等 H1/H2 修好或获批后）：
#   PASS > 1000、FAIL 为空或仅基线批准清单、包含 SKEL_ALL_PASS、包含 SKELBENCH_ALL_PASS（P4）
#   SelfCheck 要求 exit=0 + 无 ^FAIL / [SelfCheck].*FAIL / Unhandled exception（见 SelfCheck/Program.cs:95-97,125-131）
`@

### 8.3 待实现后应存在的命令（现在**不可**当作可用）

`@powershell
# P4 基准（当前 --bench 被忽略，会跑全量；实现后才有 BENCH/SKELBENCH 标记与退出码）
dotnet run --project tools/StoneEngine.ConsoleVerify/StoneEngine.ConsoleVerify.csproj -c Release --no-build -- --bench

# P1/P2 之后的 skeletal 段（实现后）
dotnet run --project tools/StoneEngine.ConsoleVerify/StoneEngine.ConsoleVerify.csproj -c Debug --no-build |
  Select-String -Pattern 'SKEL|SKEL_ALL_PASS'
`@

### 8.4 建议的验收 PASS 判据（汇总，供 lead 写回 §13）

1. **构建**：Engine.sln、Editor.sln 均 exit 0 且 `: error ` 行 0。
2. **既有回归**：ConsoleVerify 的 `^FAIL ` 集合 ⊆ 批准基线（H1 修好后为空）；`_ALL_PASS` 数量不减少；SelfCheck/verify-all exit 0 且无 `FAIL`/`Unhandled`。
3. **新增功能**：`SKEL_ALL_PASS`（新 segment）出现；`SKEL01..` 全 PASS；P0 的 EM/MB/MBS 全 PASS。
4. **基准**：Release 下 `BENCH` 行全部 PASS、`SKELBENCH_ALL_PASS` 出现且退出码 0。
5. **存档**：verify-save 12 阶段 PASS 且新增参与者被注册/覆盖。
6. **人工**：M1–M9 按各节“预期/失败判据”留档（截图 + 日志 + 机器信息）；任何失败判据触发即 FAIL，不允许用“看起来正常”替代。

---

## 附录 A：本次实测产物清单（均在 TEMP，非仓库）

| 路径 | 内容 |
|---|---|
| `%TEMP%\skeletal-verify\consoleverify-baseline.log` | ConsoleVerify 全量 2,188 行（1902 PASS / 5 FAIL / 97 ALL_PASS；`SCRIPTDOC_FAILED=5`） |
| `%TEMP%\skeletal-verify\scaffold-verify-save.log` | verify-save 443 行（12 阶段 PASS） |
| `%TEMP%\skeletal-verify\editor-selfcheck.out.txt` / `.err.txt` | 编辑器自检 CP936 stdout 69 行（54 PASS）；stderr unhandled `SelfCheck.cs:8123` |
| `%TEMP%\skeletal-verify\selfcheck-orchestrator.log` | `SelfCheck --engine --editor` 输出（FAILED(3)，exit 1，34.4s） |
| `%TEMP%\StoneEngineSelfCheck\20261219-214926\` | SelfCheck 保存的 consoleverify / editor-selfcheck 日志 |
| `%TEMP%\skeletal-verify\player-probe\logs\player.log` | VideoDemo `--probe` 日志（`PLAYER_PROBE_PASS`，无骨骼字段） |
| `%TEMP%\skeletal-verify\player-shot\shot.png` + `logs\player.log` + `stdout.txt` | VideoDemo `--shot` 截图（1024×768 RGBA，346,380B）与日志 |
| 本报告 | `.temp/skeletal-review/verification.md` |

## 附录 B：与队友报告的交叉引用（未重复展开）

- **module-catalog**：EM02 10→11、MB12 `biExcluded.Count==9→10`、MB08/MB16/MB36、MbCreateHost libs、ConsoleVerify.csproj 缺 ProjectReference、MBS1–MBS5 建议、verify-save 名单、AssetDependencyGraph `:56/:73` 裁剪闭包（editor-save 复核）。本报告已能独立确认 EM02（`:15928-15933`）、MB12（`:16367`）、MbCreateHost（`:16150-16160`）、MB08（`:16323-16329`）、MB16（`:16387-16389`）、MB36（`:16619-16620`）、ProjectReference（`ConsoleVerify.csproj:20-36`）。
- **runtime-core**：0 B/frame 经 NodeTree/事件必破（`Node.cs:811`；`ScriptEventMethodReflection.cs:120-122,245-259,297`）；300×30µs>4ms；16KB 不足；事件区间 `(lastTime,time]` 与现有 `[from,to)` 相反；必锁夹具（inherit×shear×负缩放、Bezier、等边 IK、30/60/144 子步对齐、4 阈值）。已纳入 §3/§4/§6。
- **risk-decisions**：§12 设施缺失；预算可核性；P3 验收缺口（Clipping 降级、IAnimationClipHost 正向、EventDispatcher、面板/叠加无验收）；编号缺口；真实 Spine 素材。已纳入 §3/§4/§7。
- **diagram**：阶段归属矛盾（PathAttachment/LinkedMesh、§5.2 Apply(dt) vs §7.7、事件队列 P1 vs 派发 P3、.skelb 阶段）。已纳入 §4/§7 D11。
- **editor-save**：CatalogVersion 3→4、AssetDependencyGraph 裁剪闭包、Scaffold 参与者手抄、Player probe 无骨骼统计。已纳入 D11/D4/D13。
- **render-assets**：契约/收集排序/图层链相机/Stencil/Shader 编译开关/导入器 golden 差异/资产名唯一性（原报告 §5 共 10 组）。已摘要进 §4.6（未独立复核）。
- **lead**：已在 21:4x 与收尾时回传基线最高优先级发现；本报告即最终交付。




