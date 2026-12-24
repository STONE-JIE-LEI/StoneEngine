# 贡献指南

感谢你参与 StoneEngine 的开发！无论是修复缺陷、增强模块、改进编辑器体验还是补充文档，请先阅读本指南，让改动可验证、可维护。

## 开发环境

- Windows 10/11 x64
- [.NET SDK 8.0.422](https://dotnet.microsoft.com/download/dotnet/8.0)；`global.json` 固定 SDK 版本
- 可用的 Windows 桌面会话（编辑器、Player、F6/F5 真机验证需要）
- Git；建议使用 PowerShell 7

仓库根 [Directory.Build.props](Directory.Build.props) 会自动设置 `STONE_ENGINE_ROOT`，不需要把本机绝对路径写入工程。若引擎源码位于仓库外并被外部工程引用，才显式覆盖该属性或环境变量。

> 当前工作树不包含历史提交中的 `templates/` 示例/回归素材。它们是部分自动检查的夹具，不是引擎构建依赖；缺少夹具导致的失败应与代码回归区分，见下文“已知回归基线”。

## 首次构建

所有命令均在仓库根执行。PowerShell 用反斜杠，Git Bash 可换成 `/`。

```powershell
# 引擎（含 Player、Packaging、Launcher）
dotnet restore src\Engine\StoneEngine.sln
dotnet build src\Engine\StoneEngine.sln -c Debug --no-restore

# 编辑器与独立自检工程（依赖前面的引擎项目）
dotnet restore src\Editor\StoneEngine.Editor.sln
dotnet build src\Editor\StoneEngine.Editor.sln -c Debug --no-restore

# 常用无头工具
dotnet restore tools\StoneEngine.ConsoleVerify\StoneEngine.ConsoleVerify.csproj
dotnet build tools\StoneEngine.ConsoleVerify\StoneEngine.ConsoleVerify.csproj -c Debug --no-restore
```

离线环境请把 NuGet 源指向本地包缓存，或先在有网络的环境还原。不要提交 `bin/`、`obj/`、`Builds/`、`.temp/`、日志、截图或编辑器的 `imgui.ini`。

## 验证

### 1. 无头引擎回归（首选、可快速迭代）

```powershell
.\tools\StoneEngine.ConsoleVerify\bin\Debug\net8.0-windows\StoneEngine.ConsoleVerify.exe
```

输出以 `PASS` / `FAIL` 列出断言，各子系统有 `*_ALL_PASS` 标记。**当前工具在主循环末尾可能仍以退出码 0 结束，即使日志中出现 `FAIL`**；因此必须检查日志：

```powershell
$log = 'tools\verify-last.log'
# 运行后若重定向到自定义日志，请替换路径
Select-String $log -Pattern '^FAIL ', 'FAILED=', 'Unhandled exception'
```

### 2. 编辑器自检（需要桌面会话）

产品编辑器不含自检分部；应运行独立自检工程：

```powershell
dotnet restore src\Editor\StoneEngine.Editor.SelfCheck\StoneEngine.Editor.SelfCheck.csproj
dotnet build src\Editor\StoneEngine.Editor.SelfCheck\StoneEngine.Editor.SelfCheck.csproj -c Debug --no-restore
.\src\Editor\StoneEngine.Editor.SelfCheck\bin\Debug\net8.0-windows\StoneEngine.Editor.exe --selfcheck --smoke=90
```

无显示/锁屏/受限桌面会话下，图形测试可能超时或被宿主环境终止；先确认桌面可用，并把完整日志附在 PR 中。测试失败时不要静默跳过。

### 3. 一键自检与专项验证

```powershell
# 引擎 ConsoleVerify + 编辑器自检；--build 会在已有还原的基础上构建
dotnet run --project tools\StoneEngine.SelfCheck -- --engine --editor --configuration Debug

# 无头存档端到端
dotnet run --project tools\StoneEngine.Scaffold -- verify-save

# 其他维护验证（以 help 为准）
dotnet run --project tools\StoneEngine.Scaffold -- verify-scene
dotnet run --project tools\StoneEngine.Scaffold -- verify-component-timing

# 有可运行工程时执行编辑器 + Player + 引擎联合验证
powershell -NoProfile -ExecutionPolicy Bypass -File tools\verify-all.ps1 -Project <工程目录或.smgproj>

# Spine 导入器自测
dotnet run --project tools\StoneEngine.SpineImport -- --self-test
```

- `StoneEngine.SelfCheck` 的日志写到 `%TEMP%\StoneEngineSelfCheck\<时间戳>\`，以 `ALL_PASS` / `FAILED` 汇总；它把任何 `FAIL`/未处理异常判为失败。
- `SelfCheck --build` 使用 `--no-restore`；先完成还原。`--player` 自动查找最近一次编辑器 Play 输出，找不到时跳过。
- `verify-all.ps1` 写入 `tools\verify-last.log`，Windows GUI 编辑器验证尽量在可见桌面中进行。该脚本不会因单步失败提前结束，最后输出 `VERIFY_ALL_PASS` 或 `VERIFY_ALL_FAIL`。

### 已知回归基线

当前检出不包含 `templates/`，而 `ConsoleVerify` 中仍有针对旧模板路径的脚本工程引用检查（如 `SD01`、`SD02`、`SD05`、`SD09`、`SD10`，以及部分 Spine 夹具检查）。这些检查会因文件缺失报 `FAIL`，`SelfCheck` / `verify-all` 也可能据此整体失败。处理原则：

1. 先记录改动前的失败日志，确认是否只有已知的夹具缺失；
2. 不要通过删除断言、静默跳过或伪造夹具“变绿”；
3. 如果改动确实影响夹具/路径，修复测试与相关文档；若只是恢复/移除示例目录，作为独立变更说明并更新 CI；
4. PR 中写明运行的命令、实际失败项及其原因，不要声称未执行或未通过的测试为通过。

## 修改代码时

### 架构与接线

- 依赖方向：`StoneEngine.Core` 不引用宿主或可选模块；可选模块不反向依赖编辑器。新增跨模块契约优先放 Core，但只在确实需要公共依赖时这么做。
- 新子系统初始化器必须同时在 `EngineGame.Design.cs` 中消费，并考虑 [Scaffold](tools/StoneEngine.Scaffold/Program.cs) 的接线/存档验证、Player 注册与模块裁剪。
- 外部可实现的更新/初始化接口是公开面；`IUpdatableDriver`、`IFixedUpdateDriver`、`IInitializableDriver`、`IEngineDisposable` 为 `internal`，不要为了测试方便把它们暴露或加进脚本 `InternalsVisibleTo`。
- 节点/组件的集合属性保持 `internal`，新增查询优先返回快照和语义方法；销毁走引擎移除链，不新增可被脚本直接调用的 `Dispose()`。
- 新模块或依赖变化以 [EngineModuleCatalog.cs](src/Engine/StoneEngine.Core/EngineModuleCatalog.cs) 为唯一来源：同步 `CatalogVersion`、模块 ID、脚本引用、`game.json`/`.smgproj` 迁移、构建裁剪与相关校验。当前目录版本是 `4`，不要从旧文档复制计数。
- 不要新增对 `GameServiceLocator` 静态门面的依赖；新服务用原生 `Services.AddService/GetService`，并确保未启用模块时安全降级。
- `EngineGame.Scenes` 可能指向运行会话的独立场景栈；不要长期缓存 `SceneManager`，跨栈切换订阅 `EngineGame.SceneStackChanged`。

### 数据与兼容性

- `Node.Guid` 是存档身份；需要稳定匹配的骨架节点使用 `SaveIdentity`/`SkeletonGuid`，不要依赖每次变化的临时 Guid。
- 已发布的 `SaveTypeKey`、模块 ID、场景属性名和资产清单类型名不要直接改名；增加版本/迁移并保留读取旧档路径。
- `[SceneProperty]` 的公开属性通常是资产数据格式的一部分。改公开 API 时检查 `SceneAssets` 往返、编辑器 Inspector 与脚本可见性。
- 使用 `Nullable` 语义；避免吞掉关键异常。需要全局兜底的 UI/循环路径用 `GlobalExceptionGuard.Capture` 并附上可定位的 source/context，但不要依赖它代替正确的错误处理。
- GPU 对象在主线程创建；资源加载 `LoadBytes` 可在后台，`Construct` 必须回主线程。脚本/视频/动画等涉及本地时间轴的组件应遵守 `ITimeScaleAware` 与节点启用生命周期。

### 编辑器与模块

- 模块配置同时影响脚本工程、脚本引用范围、Player 加载、编辑器预检和导出裁剪。新增可选模块要覆盖“启用”和“未启用”两类断言。
- 编辑器 UI 操作应能撤销/重做的走命令栈，需要落盘的在保存路径中处理；不要只在内存修改场景文档。
- 改 F5/F6 行为时同时验证编辑态、视口预览和独立 Player 的差异；涉及资源/媒体时注意旧场景销毁、音视频释放和重复启动。

## 测试与验证要求

- 纯逻辑、数据结构、算法、场景/存档往返优先加入 [StoneEngine.ConsoleVerify](tools/StoneEngine.ConsoleVerify/Program.cs) 的对应测试段，输出 `PASS`/`FAIL` 和模块聚合标记。
- 编辑器复杂交互和真实帧布局需要 `StoneEngine.Editor.SelfCheck` 的 `--selfcheck` 或明确标注的截图取证；仅无头测试通过不能证明 GPU 画面正确。
- 修改公共 API 后：
  1. 构建 Engine 与 Editor 两个解决方案（含独立自检工程）；
  2. 运行 `ConsoleVerify` 和相关 `Scaffold verify-*`；
  3. 更新 [docs/CoreAPI](docs/CoreAPI/README.md) 与对应 [docs/CodeWiki](docs/CodeWiki/README.md) 页面；脚本可见成员变化时刷新 [脚本 API 参考](docs/CodeWiki/11-script-api.md)；
  4. 有可运行工程时用 `verify-all.ps1` 验证 F5 三包与 Player。

脚本 API 的生成命令（保留 `<!-- generated:* -->` 段落，不手改其中内容）：

```powershell
dotnet run --project tools\ScriptApiDocGen -- --out docs\CodeWiki\11-script-api.md
```

## 文档规范

- **CodeWiki** 记录某个子系统“是什么、为什么、怎么用/怎么验证”，包括格式、限制与源码入口；**CoreAPI** 记录宿主核心的公开 C# 契约、对象关系和类型导航。
- 以源码/配置为准：API 名、默认值、模块数、`CatalogVersion`、命令参数与项目路径必须核对；不要把一次性调试数字或历史测试结果写成永久事实。
- 明确区分**当前实现**、**历史评审/验收记录**与**计划**。历史文档中的模板、证据路径若不在当前检出，不要当作现存资源链接。
- 新增/修改文档时尽量同时更新索引与相邻页面的交叉链接；路径使用相对链接，避免机器绝对路径。
- 修改后检查相对链接目标、Markdown 结构以及代码块语言标识。
- 中文文档使用清晰的短段落、表格和可执行命令；首次出现的英文术语保留原文。

## 代码风格

- 遵循 [.editorconfig](.editorconfig)：UTF-8、LF/平台一致换行、文件末尾换行；C# 4 空格，JSON/XML/YAML/项目文件 2 空格；C# 新行前置大括号。
- 命名沿用周边代码与类型系统约定；公共接口和 DTO 保持简单、可序列化、可空标注清晰。
- 避免无谓重构和跨模块大改混在功能 PR 中；保留已有行为与数据兼容性，必要的破坏性更改在 PR 和 `CHANGELOG` 中明确说明。
- 注释解释约束、原因和边界，不逐行复述代码；不要提交个人机器路径、用户名或凭据。

## 提交与 Pull Request

1. 从最新 `main` 创建主题分支，保持每次提交聚焦单一目的。
2. 在提交前检查 `git status` 和 `git diff`，确保没有构建产物、日志、截图、本地配置或无关删除。
3. 写清改动目的、关键设计取舍、验证命令与真实结果；UI/渲染变化附截图或明确说明无法截图的原因。
4. 修复 Bug 时说明根因与回归覆盖；新增功能时说明模块配置、兼容性和已知限制。
5. 参与即表示同意按项目 [MIT License](LICENSE) 分发你的贡献。第三方代码/素材必须是兼容许可，并同步 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) 与许可文本。

提交信息建议使用清晰的祈使句与范围前缀，例如 `fix(editor): ...`、`feat(skeletal): ...`、`docs: ...`。本项目不强制特定工具生成提交，但变更说明应让审阅者无需猜测即可理解。
