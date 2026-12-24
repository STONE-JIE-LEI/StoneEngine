# 18. 引擎级配置与组件检查器

关联：[15-editor.md](15-editor.md)（编辑器面板）、[17-play-and-layout.md](17-play-and-layout.md)（F5/F6 与 `game.json`）；`EngineSettings`/`GameWindowSettings` 等公开类型见 [CoreAPI：数据与诊断](../CoreAPI/03-metadata-and-diagnostics.md)。

## 1. 定位

编辑器「运行 → 引擎设置...」自动枚举 `EngineGame.Components` 中带 `[SceneProperty]`
的**引擎级组件**，按组件/分类显示属性：

| 组件 | 配置内容 |
|---|---|
| `SceneManager` | 场景更新开关、更新顺序、活动场景/场景数（只读） |
| `PhysicsController` | 启用物理、重力、像素/米、更新顺序 |
| `AudioSystem` | 主/音效/音乐/语音/UI 音量与静音 |
| `ParticleWorld` | 全局粒子开关、发射倍率、粒子上限、切场景清空、存活粒子（只读） |
| `InputPipeline` | DebugConsole / UI / GamePlayer 三层输入开关 |
| `ScriptManager` | 脚本更新开关 |
| `RenderManager` | 渲染层数/渲染器数（只读状态） |

没有注册对应初始化器的宿主不会创建该组件，面板中也不显示对应 section。

## 2. 数据模型

- `StoneEngine.Runtime.EngineSettings`
  - `Components`：`组件键 → 属性名 → JsonElement`。
  - 组件键 = 类型全名；同类型多实例追加 `#1`、`#2`。
- `StoneEngine.Runtime.EngineSettingsApplier`
  - `Describe(game)`：枚举当前可配置组件（含只读属性，供检查器展示）。
  - `Capture(game)`：捕获完整可写属性快照。
  - `Apply(game, settings)`：逐项写回，失败只告警。
  - `FillMissingDefaults`：旧工程/新增属性补默认值，不覆盖已有值。
  - `TryGet/Set`：面板读写配置草稿，不直接碰 live 组件。
- 只读属性（活动场景、存活粒子、渲染统计等）只展示，不序列化。

## 3. 生效时机

### 编辑态

打开/新建工程只整理 `EditorProject.EngineSettings` 草稿（缺字段补默认值），
**不修改编辑器自身组件**。因此可以在编辑态安全保存
`SceneManager.ScenesEnabled=false`、`PhysicsController.Enabled=false` 等运行配置。

### F6 视口预览

`EditorApp.StartPlay`：

1. 捕获当前编辑态组件快照（`_previewEngineSnapshot`）。
2. 应用 `Project.EngineSettings`。
3. 构建预览场景。

`StopPlay` 恢复快照，再重载编辑场景。预览运行中在面板修改属性会立即应用到当前预览，
但停止后仍恢复编辑态。预览启动失败时也会恢复快照。

### F5 / 独立 Player

- F5 前 `PrepareForRunSnapshot` 把完整 `EngineSettings` 写入 manifest。
- `GameProjectManifest.EngineSettings` 写入 `game.json`。
- `SceneProjectGame.OnInitialize` 在场景装配前：
  ```csharp
  EngineSettingsApplier.Apply(this, _manifest.EngineSettings);
  ```
  物理重力/像素米、粒子全局参数、输入层开关等因此先于场景生效。

### 渲染分辨率（渲染管线页，task-20）

「引擎设置 → 渲染管线 → 渲染分辨率（世界层）」不写 `EngineSettings.Components`，而是直接改
`RenderingSettings.Current`（与 Tonemap/曝光/光照同理）：

- `RenderResolutionMode`：`Native`（默认，=窗口/表面尺寸）/ `Scale`（表面 × 0.25–4.0）/ `FixedHeight`（≥180，宽按表面宽高比）；
  UI 提供原生/比例 50–200%/固定高度 360p/540p/720p/1080p 快捷与实时「窗口表面 → 世界渲染（百分比）」显示。
- 仅影响世界层离屏 RT（含后处理）；**UI 后置叠加、不进入世界 RT、不受渲染分辨率影响**（Player GUI 以 GUI 资产设计尺寸排版、按 Desktop 呈现缩放到窗口）。
- 改动即时生效（`EngineGame.GetRenderResolutionFor` 每帧读取；`RenderManager` 下一帧按新尺寸重建世界 RT）。
- 持久化：保存按钮/Ctrl+Alt+S 经 `SaveRenderingSettingsToProject`、F5 经 `PlayBuildPlanner.CreateManifest`，都走
  `RenderingSettingsSnapshot.From(RenderingSettings.Current)` → `.smgproj.Rendering` / `game.json.rendering`；
  打开工程由 `ApplyProjectRenderingSettings` 写回；Player 在 `SceneProjectGame` 构造时 `manifest.Rendering.ApplyTo`（早于 RenderManager 构造）。
- 旧工程/旧清单缺字段 = `Native`；非法值由 `RenderResolutionMath.Normalize*` / `NormalizeRenderResolution` 安全回退（详见 `23-render-resolution.md`）。

## 4. 粒子总系统

`StoneEngine.Particles.ParticleWorld` 是新增的全局 GameComponent：

- 由 `IParticleSystemInitializer` / `ParticleSystemInitializer` 创建；
- `ParticlesEnabled`：关闭后所有 `ParticleSystem` 冻结；
- `EmissionScale`：连续发射与 Burst 数量倍率（0–4）；
- `MaxTotalParticles`：0 = 不限，否则按已注册系统存活粒子总额截断新发射；
- `ClearOnSceneChange`：切场景时清空已注册系统的粒子；
- `ActiveParticleCount`、`RegisteredSystemCount`：只读状态。

未注册粒子初始化器的宿主保持旧行为（`ParticleWorld.Instance == null`）。

## 5. 边界

- 旧 `.smgproj`/`game.json` 没有 `EngineSettings`：使用引擎默认值。
- 未知组件键/属性/类型变化：忽略并告警，不中断其他属性。
- `PixelsPerMeterValue` 运行中修改不会重建既有刚体；提示“重新进入预览/运行”。
- 只读状态与编辑器专用状态不会写入工程配置。
- `GraphicsProfile` 只影响 F5/Player；编辑器预览使用自身图形设备。

## 6. 验证

- `StoneEngine.ConsoleVerify`：`ENGINESETTINGS_ALL_PASS`（捕获/应用/补默认/JSON/清单/元数据）。
- 编辑器 `--selfcheck`：断言 `Describe` 包含场景/物理/音频/粒子/输入/脚本组件，默认快照非空；
  第 50 帧打开引擎设置面板冒烟绘制 8 帧。
- task-20：`RENDERRES_ALL_PASS`（ConsoleVerify：Native/Scale/FixedHeight 计算、Snapshot/旧 JSON、manifest 自动带字段、Virtual 派生/JsonIgnore）；
  编辑器 `SelfCheckRenderResolutionAndAutoWindow`（`--selfcheck`）：规则/Snapshot/实际世界 RT/UI 不受影响/AutoVirtualResolution。
- 手工：F6 修改重力/音量/粒子参数观察生效；停止后编辑态恢复；F5 输出 `game.json` 含配置。
