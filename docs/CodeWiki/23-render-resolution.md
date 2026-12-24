# 23. 渲染分辨率与窗口等值虚拟分辨率（task-20 已实现）

> 入口：`引擎设置 → 渲染管线 → 渲染分辨率`（Editor）；`game.json.rendering` / `.smgproj.Rendering` 持久化。
> 关联：`03-rendering.md`（渲染管线）、`15-editor.md`（视口/引擎设置）、`17-play-and-layout.md`（F5/game.json）、`18-engine-settings.md`（引擎设置面板）。

## 1. 口径（三层）

1. **实际窗口表面（唯一真源，不配置）**
   - Player：窗口客户区 / 后备缓冲（`GraphicsDevice.PresentationParameters.BackBuffer*`），可拖拽缩放/全屏。
   - Editor：**保持编辑设计口径**（`AutoVirtualResolution=false`）：设计分辨率 = 工程初始窗口（`PlayWindow.WindowWidth/Height`）；编辑态自由视口的相机空间取 `CameraBoundsOverride=视口 RT`。F6 预览期间临时以 `Stretch` 把设计分辨率铺满视口 RT、清掉相机边界覆盖，使取景与 F5 同构（2026-12-22 最终修正，见 [36](36-editor-stability-batch-six.md)）。
2. **虚拟（设计）分辨率 = 实际窗口**
   - `EngineGame.AutoVirtualResolution` 默认 `true`：Player/独立运行在 `LoadContent`、窗口 resize（`SyncBackBufferToWindow`）、`Update`/`Draw` 开头把 `VirtualResolution` 同步为**实际 BackBuffer 尺寸**（`SyncVirtualResolutionToBackBuffer`，public 可显式调用）。
  - "虚拟/缓冲=实际窗口"：Player 拖大窗口 = 看到更多世界（1 世界单位=1 像素 @zoom1）；世界虚拟分辨率/后备缓冲随实际窗口，不再有独立"虚拟分辨率/缓冲区大小"配置。GUI 布局画布见下。
   - Editor 构造后设 `AutoVirtualResolution=false`（`EditorApp` 构造函数），保持既有编辑视口/F6 的固定设计分辨率口径（最小回归）。
3. **渲染分辨率（新增，唯一可调画面参数）**
  - 语义：**世界层离屏 RT 的内部分辨率**（A/B/CameraComposite + 相机栈合成 + 后处理链）。**不是整帧**；UI 仍在世界 blit 之后后置叠加到窗口表面、不进入世界 RT，**不受渲染分辨率影响**。
   - **UI 布局画布（task-19 适配）**：Player 的 GUI 布局保持 **GUI 资产设计尺寸**（`.gui` 的 `DesignWidth/DesignHeight`，`UIDesktop.DesignWidth/Height`），按 `Desktop` 呈现变换缩放到实际 BackBuffer（Fit/Stretch 按 `AdapterMode`）；即窗口 resize 时世界虚拟分辨率跟随窗口，而 GUI 仍按 .gui 设计坐标排版/缩放（`Presentation = surface/design`，不再假设 1:1）。Editor 的 `SyncGuiHost` 也按 `UIDesktop.DesignWidth/Height` 配置设计画布（未配置时回退 `VirtualResolution`），编辑态与 F6 均用 Stretch 铺满视口。
   - 默认 `Native`（= 窗口/表面尺寸，100%），因此旧工程/旧清单行为不变。

## 2. 配置字段与持久化

`StoneEngine.Core.RenderingSettings`（运行时单例）与 `RenderingSettingsSnapshot`（`.smgproj.Rendering` / `game.json.rendering` 共用）新增三字段：

| 字段 | 默认 | 语义 |
|---|---|---|
| `RenderResolutionMode` | `"Native"` | `Native` / `Scale` / `FixedHeight`（大小写不敏感；未知 → Native） |
| `RenderResolutionScale` | `1.0f` | `Scale`：表面 × 比例（0.25–4.0；≤0/NaN/Inf → 1；<0.25 夹 0.25；>4 夹 4） |
| `RenderResolutionHeight` | `720` | `FixedHeight`：固定高度（≥180；<180 → 回退 Native；上限 8192）；宽 = 高 × 表面宽高比 |

- 纯函数：`StoneEngine.Core.RenderResolutionMath.Compute(surface, mode, scale, fixedHeight)`：
  - Native → surface；
  - Scale → `round(surface × clampScale)`；
  - FixedHeight → 高=固定值、宽=`round(h × surface.Width / surface.Height)`（宽高比始终与表面一致 → 不产生信箱/拉伸）；
  - 结果单边 clamp `[1, 8192]`；非法 mode/高度安全回退 Native。
  - 另有 `NormalizeMode/NormalizeScale/NormalizeFixedHeight` 共用归一化。
- `RenderingSettings.NormalizeRenderResolution()` / `RenderingSettingsSnapshot.NormalizeRenderResolution()`：Mode 非法→Native；FixedHeight 高度<180→Native + 高度复位 720。
- `RenderingSettingsSnapshot.From(settings)` / `ApplyTo(settings)`：往返携带新字段并归一化；**旧 JSON 缺字段 = Native/1.0/720**。
- 持久化链（自动，无需 bump schema）：
  - `.smgproj`：`EditorProject.Rendering`（`RenderingSettingsSnapshot`）；
  - `EditorApp.ApplyProjectRenderingSettings`：工程加载时把三字段写回 `RenderingSettings.Current`（并 `NormalizeRenderResolution`）；
  - `SaveRenderingSettingsToProject`（Ctrl+Alt+S/保存按钮）与 `PlayBuildPlanner.CreateManifest`（F5 前）都走 `RenderingSettingsSnapshot.From(RenderingSettings.Current)` ⇒ 自动带入；
  - `game.json.rendering`：`renderResolutionMode / renderResolutionScale / renderResolutionHeight`；
  - Player：`SceneProjectGame` 构造函数仍 `manifest.Rendering?.ApplyTo(RenderingSettings.Current)`，早于 `RenderManager` 构造 ⇒ 启动即生效。

## 3. Engine / RenderManager

- `EngineGame`：
  - `AutoVirtualResolution`（默认 true）；`SyncVirtualResolutionToBackBuffer()` 公开；
  - `GetRenderResolutionFor(Size2 surface)` → `RenderResolutionMath.Compute(RenderingSettings.Current…)`；
  - `RenderResolution => GetRenderResolutionFor(VirtualResolution)`；
  - **`RenderScale` 兼容入口**：setter 切到 `RenderResolutionMode="Scale"` 并写 `RenderResolutionScale`（≤0/NaN→1、clamp 0.25–4）；getter：Scale 模式返回配置比例，其它模式返回实际比例（`RenderResolution.Height / VirtualResolution.Height`）。旧语义（1.0 原生 / 0.5 降采样 / >1 超采样）保持。
  - `GameStartConfig.VirtualResolution`：保留字段；`AutoVirtualResolution=true` 时仅作构造初值、随后被实际 BackBuffer 覆盖；Editor 设 false 后可继续用（当前编辑设计分辨率由工程初始窗口 `ApplyProjectWindowSettings` 决定）。
- `RenderManager`：
  - `var renderRes = _engineGame.RenderResolution;`（一般路径：Player 的 Virtual=实际窗口；F6 的设计分辨率）；
  - 编辑器自由比例视口（`PresentTarget != null && CameraBoundsOverride`）：`renderRes = _engineGame.GetRenderResolutionFor(new Size2(PresentTarget.Width, PresentTarget.Height))`（Native=视口 RT 尺寸；Scale/FixedHeight 按视口表面套规则）；
  - 世界 RT `EnsureRenderTarget` 按尺寸自动重建（现有逻辑）；后处理/相机栈跟随世界 RT；
  - 新增只读诊断 `RenderManager.LastWorldRenderResolution`（最近一次 Draw 的世界层 RT 尺寸；自检/诊断用）。
  - 渲染分辨率只改世界层 RT：`PresentRectInTarget`/`UIRenderer`/`Desktop` 呈现逻辑不随渲染分辨率变化；UI 表面仍是 BackBuffer/视口 RT，UI 设计画布按 §1（Player 与 Editor 均优先使用 `UIDesktop.DesignWidth/Height`，缺省回退 `VirtualResolution`）。

## 4. 窗口配置与兼容

- `GameWindowSettings`（`.smgproj PlayWindow` / `game.json window`）：
  - `WindowWidth/WindowHeight`：**初始窗口大小**（仍是工程配置/UI 可调；启动后实际窗口可拖拽/全屏）。
  - `VirtualWidth/VirtualHeight`：**只读派生** `=> WindowWidth / WindowHeight`，`[JsonIgnore]`（不写入 JSON；旧工程里的 VirtualWidth/VirtualHeight 读取时忽略）。旧代码读取仍可用（`GuiEditorPanel`/`ApplyProjectWindowSettings`/SelfCheck 等）。
  - `AdapterMode`：运行时设置面板提供下拉框（`LetterBox 保持比例` / `Stretch 拉伸铺满`）；Player 世界层在虚拟=实际窗口下宽高比恒等，`CalculateViewport`/`FitVirtualResolutionInto` 自然铺满（无黑边）；但 Player 的 GUI `Desktop` 呈现按 `AdapterMode`（Fit/Stretch）把 GUI 设计画布适配进窗口（`--gui-resize-test` 两种模式均 PASS，默认 LetterBox=Fit）。Editor（Auto=false）仍按工程初始设计分辨率使用 LetterBox/Stretch（既有行为）。
  - `Normalize()` 不再赋值 Virtual（派生）；只 clamp Window 尺寸。
  - `Clone()/ToStartConfig()` 同步调整（`VirtualResolution = WindowWidth/Height`）。
- 旧工程/旧清单：
  - 旧 `.smgproj` 多出的 `PlayWindow.VirtualWidth/Height` 反序列化忽略（`[JsonIgnore]`）；`WindowWidth/Height` 继续作为初始窗口。
  - 旧 `game.json` 的 window 旧字段忽略；`rendering` 缺新字段 → Native。
  - 模板 `.smgproj` 的旧 Virtual 字段无需迁移。
- 自定义宿主（`GameStartConfig`）：`AutoVirtualResolution` 默认 true ⇒ 旧 `VirtualResolution` 设置不再生效（虚拟=实际窗口）；需要固定设计坐标系的宿主可设 `AutoVirtualResolution=false`（Editor 即此模式）。

## 5. Editor 行为（最小回归优先；与 task-15 设计草案的差异）

- 保持：
  - 编辑态：自由视口的世界相机空间 = 视口 RT（`CameraBoundsOverride`）；UI 设计画布取 `UIDesktop.DesignWidth/Height`（缺省回退 `VirtualResolution`），按 Stretch 铺满视口 RT。
   - F6：`IsPlaying` 清 `CameraBoundsOverride`，世界/UI 保持工程初始窗口设计分辨率与 Play 同构的相机取景，并把 `AdapterMode` 临时设为 `Stretch` 铺满视口 RT（不再按视口 RT 直接改 `VirtualResolution`）；停止预览后恢复工程适配模式。
  - `--gui-resize-test`、Editor 自检的视口/呈现断言保持基础口径。
- 变化：
  - `ProjectSettingsPanel`：标题改「窗口（初始窗口大小）」；保留「初始窗口宽/高」DragInt（写 `WindowWidth/Height`）与**适配模式 Combo**（Player GUI 呈现/Editor/F6 设计画布适配；改动调用 `ApplyProjectWindowSettings`）；移除虚拟分辨率只读行。
  - `EngineSettingsPanel` 渲染区新增「渲染分辨率（世界层）」：
    - Combo：原生（跟随窗口，100%）/ 比例缩放（Scale）/ 固定高度（FixedHeight）；
    - Scale：Slider 25%–400% + 快捷 50/75/100/150/200%；
    - FixedHeight：DragInt 180–4320 + 快捷 360p/540p/720p/1080p；
  - 实时只读：`窗口表面 W×H → 世界渲染 W2×H2（百分比）`；若编辑视口 RT 与窗口表面不同，另显示 `编辑视口 RT → 世界渲染`；并说明「UI 后置叠加、不受渲染分辨率影响」「虚拟/缓冲=实际窗口」。
    - 改 `RenderingSettings.Current` 即时生效（`EngineGame.GetRenderResolutionFor` 每帧读取；世界 RT 下一帧重建）；保存/ F5 自动入快照。
  - `ViewportPanel` 视口诊断/HUD 增加「渲染分辨率」显示（编辑态按视口 RT 计算）；核心断言不变。
  - `GuiEditorPanel` 的默认设计尺寸来自工程初始窗口；实际 `UIDesktop.DesignWidth/Height` 是 GUI 资产的布局画布，`SyncGuiHost` 按该画布同步呈现。
  - `EditorApp.SelfCheck`：`SelfCheckWindowAndPointerConsistency` 更新（不再给只读 Virtual 赋值）；新增 `SelfCheckRenderResolutionAndAutoWindow`（纯规则/Snapshot/`GetRenderResolutionFor`/`RenderScale` facade/真实 `LastWorldRenderResolution`/UI 不受影响/Auto 同步）。
  - `EditorApp` 构造设 `AutoVirtualResolution=false`。

## 6. Player / 运行时

- `SceneProjectGame : base(manifest.Window.ToStartConfig(...))`：初始 BackBuffer = 初始窗口；`AutoVirtualResolution=true`。
- `manifest.Rendering.ApplyTo` 设渲染分辨率（在 RenderManager 构造前）。
- `LoadContent` / `SyncBackBufferToWindow` / 每帧 `Update`/`Draw` 开头同步 VirtualResolution=实际 BackBuffer。
- 运行期缩放窗口/全屏：VirtualResolution 跟随实际窗口；RenderManager 世界 RT 按新配置重建（Native=新窗口；Scale=新窗口×比例；FixedHeight=固定高/宽度按新宽高比）。
  - UI（task-19 适配后的实际行为）：Player `EngineModule.Gui.SyncGuiPresentation` 用 `surface=实际 BackBuffer`、`design=UIDesktop.DesignWidth/Height`（GUI 资产设计尺寸；缺省回退 VirtualResolution）、Fit/Stretch 按 `AdapterMode`；窗口 resize 后桌面布局保持 .gui 设计画布、`Presentation=surface/design` 随窗口缩放（`--gui-resize-test` 实测 `LAYOUT_PASS + LIVE_PASS`，Auto true/false 均通过）。**世界 VirtualResolution 仍随实际窗口（task-20）**；UI 不进入世界 RT、不受渲染分辨率影响。

## 7. 测试/验收

- **ConsoleVerify**（`tools/StoneEngine.ConsoleVerify/Program.cs`）：
  - `RENDERRES_*`（task-20 新增，纯逻辑）：`RenderResolutionMath` Native/Scale 50/75/150%/FixedHeight 360/540/720/1080 + 非16:9 宽度推导 + 非法模式/高度<180/Scale≤0/超上限；`GameWindowSettings.Virtual*` 派生/JsonIgnore/旧 JSON 忽略/Normalize clamp；Snapshot 默认/旧 JSON/From↔ApplyTo/非法回退；`PlayBuildPlanner.CreateManifest` 自动带渲染分辨率字段且 window 虚拟派生=窗口。
  - 旧 `PLAYBUILD` 断言更新：不再给只读 Virtual 赋值；`ToStartConfig` 的 VirtualResolution=窗口（派生）仍成立。
- **Editor selfcheck**（`tools/StoneEngine.SelfCheck` 或 `StoneEngine.Editor.exe --selfcheck --smoke=90`）：
  - 新增 `SelfCheckRenderResolutionAndAutoWindow`：规则/Snapshot/EngineGame helper/RenderScale facade；真实 `RenderManager.LastWorldRenderResolution` 与 `GetRenderResolutionFor(视口 RT)` 一致（Scale 50% / FixedHeight 360 / Native）；UIDesktop 设计画布/Presentation 不受渲染分辨率影响；`AutoVirtualResolution` true 时同步实际 BackBuffer、false 时保持。
  - **Player**：`--validate` / `--smoke=N` / `--probe`；`--gui-resize-test`（GUI_RESIZE_*：窗口 resize 后世界 virtual=实际窗口；GUI 按资产设计画布缩放呈现）；窗口拖拽/全屏手测。
   - **构建与基线**：本节列的是该功能实现时的验证范围。当前检出不含历史 `templates/`，`ConsoleVerify` / `SelfCheck` 可能因夹具缺失失败；提交时以 [CONTRIBUTING](../../CONTRIBUTING.md#验证) 的最新基线与实际日志为准。

## 8. 已知边界 / 未做（与 task-15 草案的差异）

- **未做**"Editor 视口=实际窗口代理 / UI 随窗口重排（1:1）"的大改：Editor 仍固定工程初始窗口作为设计分辨率；F6 以 Stretch 铺满视口 RT，相机取景与初始窗口的 Player 同构，但 Player 运行期 resize 后世界 `VirtualResolution` 仍会随实际窗口变化。Player 的 GUI 由 task-19 适配为「GUI 资产设计画布 + Desktop 呈现缩放到实际窗口」（见 §6），世界与 UI 分别跟随窗口/缩放。
- 未做固定 W×H（任意宽高比）渲染分辨率 + 信箱；当前仅 Native/Scale/FixedHeight（宽高比恒随表面）。
- 未新增缩放过滤（Point/Linear）设置：`BlitToScreen` 仍用 `SpriteRenderConfiguration.DefaultSamplerState`（默认 PointClamp）。亚原生比例时可按需后续加。
- 未做整帧低分辨率（UI 也进 RT）；UI 始终后置叠加、不受渲染分辨率影响。Player 窗口 resize 时 GUI 以 .gui 设计画布为基准按 Desktop 呈现变换缩放（task-19 适配；非"UI 随窗口重排/1:1"）。
- `AdapterMode` 由运行设置下拉框调整；Player 世界层通常无效果（Virtual=实际窗口，宽高比恒等），但 GUI Desktop 呈现仍按它 Fit/Stretch；Editor 编辑态与 F6 预览会使用或临时覆盖该模式。
- `GameWindowSettings.VirtualWidth/Height` 保留为只读派生（兼容旧代码/Editor），不再落盘；旧 JSON 值忽略。
- `GameStartConfig.VirtualResolution` 保留字段（Auto=true 时被实际窗口覆盖；Editor/Auto=false 宿主可用）。

## 9. 文件清单（task-20 改动）

- Core：`RenderingSettings.cs`、`RenderingSettingsSnapshot.cs`、新增 `RenderResolutionMath.cs`
- Engine：`EngineGame.cs`、`GameStartConfig.cs`
- Rendering：`RenderManager.cs`
- Runtime：`GameWindowSettings.cs`
- Editor：`EditorApp.cs`、`EditorApp.ProjectOps.cs`、`EditorApp.SelfCheck.cs`、`UI/ProjectSettingsPanel.cs`、`UI/EngineSettingsPanel.cs`、`UI/GuiEditorPanel.cs`、`UI/ViewportPanel.cs`
- Tools：`tools/StoneEngine.ConsoleVerify/Program.cs`
- Docs：`03-rendering.md`、`15-editor.md`、`17-play-and-layout.md`、`18-engine-settings.md`、`20-startup-and-dragdrop.md`、`23-render-resolution.md`（本文件；原 task-15 草案 `21-render-resolution.md` 改名归并，避免与 `21-engine-module-config.md` 重号）、`README.md`
- 未改（task-20）：`PlayBuildService`/`Packaging`/`Launcher`（task-18）、Player 模块宿主/`EngineModule.Gui`/`UIDesktop`（task-19 的 GUI 设计画布适配，见 §6）、模块裁剪逻辑。
