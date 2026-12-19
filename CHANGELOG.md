# 更新日志

本项目遵循 [Keep a Changelog](https://keepachangelog.com/) 风格，版本号采用
[语义化版本](https://semver.org/lang/zh-CN/)。

## [Unreleased]

### 新增

- **引擎功能模块接入系统**：必要模块固定为渲染、脚本、资源管理；Audio/Physics/Animation/
  Particles/Triggers/Tilemap/GUI/AI/Save 为按需可选模块，带自动依赖闭包与额外第三方引用（Physics→Aether）。
- **新建项目三步向导**：项目名称/路径 → 引擎功能模块配置 → 确认创建；每一步校验通过才能下一步；
  支持已有工程「项目 → 引擎功能模块…」设置窗口。
- 脚本工程 `.Scripts.csproj` 按启用模块生成 ProjectReference，并禁传递引用以防可选模块命名空间泄漏；
  运行期 Roslyn scope 与脚本工程/构建预检/Player 使用同一模块解析结果。
- 构建输出按模块配置裁剪未启用模块 DLL/PDB/XML、模块独占第三方与 deps；GameProjectValidator 双向校验模块 DLL。
- Player 改为动态模块宿主：可选模块以 `[ModuleInitializer]` 自注册 `IEngineModule`，
  按 `game.json.EnabledModules` 加载并驱动服务注册、场景绑定、Tick；SceneAssets/Script 已去可选模块硬依赖。
- **受保护三包构建/发布**：所有构建（F5 / Headless `--build` / Release）输出目录只含
  `<项目名>.exe`（单文件 Launcher + 加密 SEP2 引擎载荷 + footer，可直接双击）、
  `<项目名>.gpkg`（AES-256-GCM 加密资产包）、`<项目名>.spak`（加密脚本包）；
  不再生成 `Content/`、`Scenes/`、`Scripts/`、`game.json`、`Player.exe` 等明文文件。
- Launcher 自解压引擎包并解密资产到受控缓存，K_game 经环境变量传给 Player（`--save-root/--log-dir` 存用户数据）；
  `--smoke/--shot/--probe/--gui-resize-test/--validate` 等参数全量透传；旧明文 `--manifest` 与旧 ZIP 包保留只读兼容。
- **真正的渲染分辨率**：「引擎设置 → 渲染 → 渲染分辨率」支持 Native / Scale（0.25–4.0）/ FixedHeight
  （≥180，360p/540p/720p/1080p 快捷）；配置随 `.smgproj` 与 `game.json` 持久化，仅影响世界层离屏 RT，UI 原生 1:1。
- **新建工程默认停靠布局**：无 `imgui.ini` 的工程首次进入编辑器时用原生 DockBuilder 建立
  左「层级」、中「视口」、右「检查器」、底「场景/内容/控制台/欢迎」tabs 的游戏编辑布局；已有 `imgui.ini` 不覆盖。
- 编辑器创建管线补齐 `Directory.Build.props`；新工程首次打开即有可用的默认布局。
- **图标化文件/内容资源管理器**：重写「内容」与「项目文件」面板为 Unity 风格两栏（左栏只显示文件夹
  层级展开/折叠；右栏只以“大图标 + 图标下方名称”的网格显示当前文件夹下的文件，不显示子文件夹），
  支持懒加载、选中、双击打开、右键、拖拽；详情/纹理预览栏已删除；默认底部 tabs 高度调为 34%。
- 编辑器图标系统：`src/Editor/Resources` 的文件夹/文本/图像/引擎 Logo 映射，未知格式与引擎特殊格式
  回退 `stone_engine_logo.png`；`stone_engine_logo_icon.ico` 嵌入 Editor/SelfCheck/Launcher/Player exe，
  并在编辑器启动时通过 `WM_SETICON` 设置窗口/任务栏图标（快捷方式继承 exe 图标）。
- 文件/文件夹右键快捷操作：新建文件夹/文件、重命名、删除；新建/重命名带模态输入框与重名/非法字符/越界校验；
  删除必须二次确认，并经 `Microsoft.VisualBasic.FileIO.FileSystem` 移入系统回收站（不是永久删除），
  `Content`/工程根目录禁止重命名与删除。
- 图标精简：删除 `csharp_script_file_icon.png` / `json_file_icon.png` / `xml_file_icon.png` / `fx_file_icon.png`
  四张低分辨率位图；C#/JSON/XML/FX 统一使用 `text_file_icon.png`，改由 ImGui 原生文本徽标
  （`C#`/`JSON`/`XML`/`FX`）绘制在图标右下角；引擎特殊格式仍回退 `stone_engine_logo.png`。
- 接入新资源 `image_file_icon.png`：常见图像格式（`.png/.jpg/.jpeg/.jpe/.jfif/.gif/.bmp/.tif/.tiff/.webp/.tga/.dds/.ico/.svg/.avif/.heic/.heif`）
  使用图像图标，并用 ImGui 原生文本在右下角标注格式大写扩展名（PNG/JPG/JPEG/GIF/BMP/TIFF/WEBP...）；
  图像扩展名从引擎特殊格式列表中移出，不再回退为引擎 Logo。
- 回归：ConsoleVerify `FILEICONS_ALL_PASS`（FI01–FI14）。
- **2D 几何节点预设**：新建节点菜单新增 `2D → 圆形 / 椭圆 / 三角形 / 矩形 / 正方形 / 圆角矩形 / 菱形 / 线段` 共 8 种。
  不新增引擎节点/组件类型：每个预设是普通 Node + 现有 Sprite，白色透明形状 PNG 由编辑器按需生成到
  `Content/EngineContent/Shapes/`（默认浅蓝着色，可在 Sprite 中改色/缩放/旋转/排序）；保存、重开与构建沿用 Sprite 资产管线。
- **节点剪贴板与默认视口右键菜单**：无选中时右键提供「添加节点（2D 预设 / 普通节点 / 更多节点类型…）」、
  「粘贴到根节点」、「视口放大 10% / 缩小 10% / 重置 100%」；选中节点时提供「添加子节点」「复制」「原地复制」
  「粘贴」「剪切」「聚焦到节点」「删除节点」。复制/剪切使用进程内子树快照，粘贴/原地复制重新分配 Guid 并重映射子树内部引用；
  结构操作走 `DocSnapshotCommand` 可一步撤销/重做。层级面板根按钮改为「+ 新建节点」，节点右键为「新建节点」子菜单。
- 回归：ConsoleVerify `GEOMETRYNODES_ALL_PASS`（GN01–GN04，8 种预设顺序/命名/资源键及 Node+Transform+Sprite 数据构造）。
- 接入新资源 `audio_file_icon.png` / `viedo_file_icon.png`：常见音频格式（`wav/wave/mp3/ogg/oga/opus/flac/aac/m4a/m4b/wma/aiff/aif/ape/mid/midi/amr/ac3/mka/caf/au`）
  使用 Audio 图标，常见视频格式（`mp4/m4v/avi/mov/mkv/wmv/flv/f4v/webm/mpg/mpeg/mpe/ts/mts/m2ts/3gp/3g2/ogv/vob/rmvb/rm/asf`）
  使用 Video 图标；右下角均用 ImGui 原生文本标注大写扩展名（`WAV/MP3/FLAC...`、`MP4/MKV/WEBM...`）。
  原引擎特殊格式中的 `.wav/.ogg/.mp3/.flac` 已移出，不再回退引擎 Logo；Text/Image 映射不变。
- 回归：ConsoleVerify `FILEICONS_ALL_PASS`（FI01–FI17；新增 FI15–FI17 音频/视频格式与原生徽标、资源完整性）。

### 修复

- 移除 `TextSupersample` 热路径里的无条件 `Console.WriteLine`：`[TSS] scale=... alpha=...` 诊断日志
  之前每帧多次刷控制台，现仅在 `STONE_TSS_TRACE=1` 时输出；文本超采样本身不变。
- 运行设置恢复「适配模式」（`AdapterMode`）下拉框：`LetterBox（保持比例）` / `Stretch（拉伸铺满）`。
  它不影响“世界层始终铺满窗口”的 task-20 行为，但继续控制 Player 的 GUI 设计画布呈现（Fit/Stretch）
  与编辑器/F6 的设计分辨率适配；修改后立即调用 `ApplyProjectWindowSettings` 同步编辑器。
- 自包含发布说明：明确 `自包含` 只是把 .NET 运行时写入 `<项目名>.exe` 的加密引擎负载；安全输出始终固定为
  `.exe + .gpkg + .spak` 三件套，不会输出散落 DLL。
- 修复相机取景框重叠：不再在“仅选中相机节点”时绘制一套额外的 `DrawCameraFrustumOverlay`；
  现在以选中 `Camera2D` 组件时 `CameraGizmo` 的带四角手柄取景框为唯一最终样式。
  “所有相机视锥”调试开关仍保留，并跳过由 CameraGizmo 绘制的那台，避免再次叠框。
- 修复 2D 几何节点放大后的大块锯齿：根因是几何图形为 1× 低分辨率 PNG，而 Sprite 默认 `PointClamp` 最近邻
  放大。现在形状 PNG 按逻辑尺寸 8× 生成（保持世界尺寸），预设 Sprite 使用 `TextureFilter=Linear`；
  新增 `Sprite.TextureFilter`（Inherit/Point/Linear）并让 SpriteRenderer 默认批次按连续采样器分段绘制，
  普通像素风 Sprite 的默认 PointClamp 不变。已在场景中的旧几何节点会在 `ReloadScene` 装配前自动迁移：
  补 `TextureFilter=Linear`、`SizeMode=Absolute`+原逻辑尺寸，并把旧 1× PNG 升级为 8×（显式其他尺寸模式不覆盖）。
  ConsoleVerify 增加 GN05–GN07（8× 尺寸、资源键反查、采样器切换）。
- 修复高分辨率几何节点选中框/拾取范围放大 8 倍：`EditorOverlay` 与 `ScenePicker` 改用
  `Sprite.LocalDrawSize`（按 SizeMode/SizeAbsolute/SizeRelative 的逻辑尺寸，None 按源尺寸）乘
  `Sprite.WorldScale`（含 Transform 与 Sprite.Scale），不再用贴图原始 `SourceSize`；
  ConsoleVerify 增加 GN08（LocalDrawSize 逻辑尺寸检查）。

### 变更

- **引擎功能模块窗口排版重做**：从“每行模块名 + 长说明逐项铺满”改为紧凑卡片网格（3 列）：
  必要模块为带「必需」徽标的锁定卡，可选模块只显示名称与类别/依赖数；说明与依赖改为悬停时在底部
  信息条显示（单条提示，不再整屏文字）；预设按钮有选中态，已启用计数右对齐；窗口尺寸 880×670。
- `.smgproj` 格式版本升为 2，新增 `EnabledModules`；旧 v1 工程兼容为全量模块。
- `ScriptBehaviour.StateMachine` 属性移除；启用 Animation 模块时用 `Get<AnimationStateMachineComponent>()`。
- `build-info.json` 新增 `enabledModules`/`excludedModules`/`moduleCatalogVersion`；构建缓存版本升为 3。
- **虚拟分辨率/后备缓冲不再单独配置**：`EngineGame.AutoVirtualResolution` 让 Player 的 `VirtualResolution`
  始终等于实际窗口/BackBuffer（随 resize/全屏同步）；`GameWindowSettings.VirtualWidth/Height` 改为只读派生且不写 JSON；
  `WindowWidth/Height` 仅作初始窗口大小。运行设置移除虚拟分辨率/适配模式入口。
- `StoneEngine.Scaffold` 移除 `new/create/init/all` 手动创建项目入口（exit 2 并提示使用编辑器）；
  `templates/` 仅作示例/回归，不再作为项目创建模板。
- 编辑器 `OutputType=WinExe` 下 `tools/verify-all.ps1` 改用异步启动并捕获 stdout/stderr，兼容三包模式验证。
- `verify-all.ps1` 禁用 MSBuild 节点复用与 Roslyn 共享编译服务器（`MSBUILDDISABLENODEREUSE=1`、`UseSharedCompilation=false`），
  避免验证脚本跑完后在任务管理器残留一批 `.NET Host` 后台进程。

### 已知限制

- 单文件发布（SingleFile）不支持显式模块子集裁剪（会明确报错）；旧工程/未配置清单保持全量兼容。
- 单文件发布不支持运行时脚本（含加密三包）；有脚本请关闭单文件。
- 编辑器自身仍为全功能宿主；模块配置约束脚本可见性、Player 加载与游戏构建输出，不卸载编辑器面板。
- Tilemap→Physics/Triggers、AI→Tilemap、Save→六个可选模块是本轮保留的真实依赖闭包。
- 三包为客户端加密：平台密钥 K0 / 运行时密钥最终可在客户端提取，防随手解压与静态阅读，不抵御内存 dump/逆向；
  引擎与资产在运行期解密到本机受控缓存（`%LOCALAPPDATA%`），脚本仍只在内存解密；VFS 运行期零明文未实现。
- 旧 `.segpkg/.sepkg` 明文 ZIP、旧 `--manifest` 明文输出在运行期只读兼容，但不再由编辑器构建产出。
- 同一 `SafeName` 的工程共用用户存档/日志与资产缓存目录（按工程名隔离，不按工程路径隔离）。

## [1.0.0] - 2026-12-17

首个正式发布版本。

### 新增

- **引擎**：2D/3D 渲染、物理、音频、动画、粒子、触发器、Tilemap、
  GUI、ImGui、运行时脚本、场景资产、存档、AI 等模块。
- **编辑器**：基于 ImGui 的 `StoneEngine.Editor`，提供场景/节点/组件编辑、
  属性检查器、资源导入、撤销/重做、F5 独立运行构建与 F6 视口预览。
- **启动主页**：启动时可从最近项目列表打开工程，支持新建、打开、移除最近项目。
- **拖拽工作流**：纹理可从内容列表、预览大图、项目文件面板或 Windows 资源管理器
  拖入视口，在落点创建绑定该纹理的 Sprite 节点。
- **工程格式**：`.smgproj` 增加 `FormatVersion`（当前为 1）；旧格式继续读取。
- **工具**：`tools/StoneEngine.Scaffold`、`StoneEngine.ConsoleVerify`、
  `StoneEngine.SelfCheck`、`StoneEngine.TilemapEditor`、脚本打包器与 API 文档生成器。
- **模板**：`EmptyProject`、`EngineFunctionTestProject`、`AIDemo`、`2d-TestProject`。

### 修复

- 修复编辑器 IME 中文输入在多个输入消费者之间的冲突。
- 修复新建名为 `MyGame` 的脚手架工程时入口类名冲突。
- 修复编辑器纹理拖拽到视口后无法创建节点的问题。
- 修复使用 `--project` 正常启动时工程未加载的问题。

### 发布工程

- 仓库根 `Directory.Build.props` 自动定位引擎源码，不再要求手动配置环境变量。
- 根目录临时日志、截图、旧交接文档和构建产物已清理或移出源码树。
- 工具项目统一归入 `tools/`。
- 增加 MIT `LICENSE`、第三方许可说明、贡献指南、CI 工作流和版本记录。

### 已知限制

- 正式版发布目标为 Windows + .NET 8。
- 编辑器与 Player 的图形运行需要 Windows 桌面会话；CI 中的自检步骤需使用 Windows Runner。
