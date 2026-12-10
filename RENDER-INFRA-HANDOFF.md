# StoneEngine 渲染基础设施 — 交接文档

> 接手者请先读完本文件再动代码。所有结论都来自实测，标注了证据来源；未验证项明确标为"待验证"。
> 详细踩坑记录见 `.workbuddy/memory/2026-12-09.md`（按时间倒序追加，最后一节是最新的）。

---

## 0. 一句话现状

**渲染演进计划（5 阶段）已完成阶段 1、2A、2B 主体**；期间修掉 4 个真 bug。
**阶段 3（相机栈）尚未开始**。最近一次全量验证：6 目标 0 error + `--selfcheck` 115 PASS / EXIT=0。

---

## 1. 项目与验证口径（不理解这三条会白干）

- 仓库 `D:\StoneEngine`，C# .NET 8 + MonoGame 3.8.6.1（WindowsDX）+ 自研 ImGui 编辑器。
- **构建必须在 sln 目录执行**：`source tools/stone-build-env.sh`，dotnet 在 `C:\Program Files\dotnet\dotnet.exe`（不在 PATH）。根目录构建会 fallback 到 SDK 10 而失败。
- **6 个目标**必须全绿，不接受只过主 sln：

```
src/Engine/StoneEngine.sln           (21 工程)
src/Editor/StoneEngine.Editor.sln
tools/StoneEngine.Scaffold
StoneEngine.TilemapEditor
templates/EmptyProject
templates/EngineFunctionTestProject
```

- 一键验收（推荐）：

```bash
cd tools/StoneEngine.SelfCheck && dotnet run --project . -c Debug -- --engine --editor
# 通过标志：[SelfCheck] ALL_PASS
```

- 编辑器自检单跑：`src/Editor/StoneEngine.Editor/bin/Debug/net8.0-windows/StoneEngine.Editor.exe --selfcheck` → 期望 **115 PASS / EXIT=0**。
- **日志编码是 GBK**，grep 中文前先 `iconv -f GBK -t UTF-8`。
- **`DebugLog.Info/Warn` 不写 stdout**，只进编辑器控制台环形缓冲。想在命令行看到必须用 `Console.WriteLine`。

---

## 2. 已完成改动（按模块）

### 2.1 阶段 1：RT 格式策略（新增 `src/Engine/StoneEngine.Rendering/Targets/`）

| 文件 | 作用 |
|---|---|
| `RenderTargetDesc.cs` | 值类型描述符 + 档位 `Ldr / LdrChain / LdrPresent / HdrScene` |
| `GraphicsDeviceCapabilities.cs` | 按设备缓存不可用组合 + 正向解析缓存；降级链：原样 → 关 MSAA → 模板降 Depth24 → 去深度 → 降 Color |
| `RenderTargetFactory.cs` | 全引擎唯一 RT 创建入口，降级只 warn 不抛 |
| `ColorSpaceProbe.cs` | 能力探针：sRGB 采样是否真解码 + HDR/Stencil 组合可创建性 |

引擎侧 11 处裸 `new RenderTarget2D` 已全部收敛（RenderManager / PostProcessing / Bloom / Light2D×3 / Canvas×3 / CanvasRenderer / Text / Renderer3D / UIRenderer / RoundedControl）。

**已实测**（本机 DX11）：
```
srgbTex=True srgbTarget=True sampleR=55 decoded=True hdrSceneMsaa=True hdrSceneStencilMsaa=True
```
即：`ColorSRgb` 纹理**真的被硬件解码**（128 → 55），`HalfVector4 + Depth24Stencil8 + 4xMSAA` 可创建。

### 2.2 阶段 2：线性 + HDR（默认关闭）

- `Core/RenderingSettings.cs`：`ColorSpaceMode(SrgbLegacy/Linear)`、`TonemapMode(Off/Reinhard/Aces)`、`HdrEnabled`、`Exposure`、`StencilEnabled`、`CameraStackEnabled`、`DirectionalShadowDistance`。
- `Core/RenderingSettingsSnapshot.cs`：可序列化快照（枚举存**字符串**），`From/ApplyTo/Clone`。
- `Rendering/Presentation/OutputTransformRenderer.cs` + `OutputTransformPass.cs`：HDR → tonemap → sRGB → LDR，自带幻影体保证图层非空。
- `shaders_sources/tonemap.fx`（已在 csproj 手动加 `EmbeddedResource`）。
- `RenderLayer.OutputTransform`（Order=260，位于 PostProcessing 250 与 UI 300 之间）。
- `Texture2DLoader.Construct`：Linear 时把纹理转成 `SurfaceFormat.ColorSRgb`（Legacy 直通）。
- `RenderManager`：`IsHdrScene` 时 A/B RT 用 `HalfVector4`，并条件注册 OutputTransform 层/渲染器 + 加载 tonemap.mgfxo。
- `Light2DRenderer.ToWorkingColor()`：灯色/环境光 sRGB→线性（Legacy 直通）；`LightGlobalParams.w` 改传累积光上限（Legacy=1 / HDR=64）。
- `light.fx`：`min(accumLight, max(w,1))`；`colorgrade.fx`：去掉 `saturate`。
- `BloomEffect`：阈值按工作流换算（Linear 时 sRGB→线性），保证同一份工程参数两种模式观感一致。
- `Editor/Program.cs`：`--linear` / `--exposure=X` / `--tonemap=reinhard|aces|off`（**启动期**，RT 格式一旦建好不能热切）。

### 2.3 渲染设置跨进程贯通（编辑器 → game.json → Player）

| 端 | 改动 |
|---|---|
| 工程 | `EditorProject.Rendering`（`.smgproj`） |
| 清单 | `GameProjectManifest.Rendering`（`game.json`） |
| 构建 | `PlayBuildPlanner.CreateManifest` 用 `From(RenderingSettings.Current)`——**所见即所得** |
| Player | `SceneProjectGame` **构造函数**里 `ApplyTo`（必须早于 Initialize，因为决定 RT 格式） |
| 编辑器 | `ApplyProjectRenderingSettings()`：打开工程应用 Exposure/Tonemap；色彩空间不一致时 Warn+toast |

### 2.4 配置面（`项目 → 运行设置… → 渲染 / 色彩管线`）

- 只读展示：色彩空间、HDR（附"复制 --linear"按钮）。
- 热生效可调：Tonemap、Exposure、环境光开关+颜色、伪法线强度、阴影质量、平行光阴影距离。
- 按钮：`保存到工程 (Ctrl+Alt+S)` / `从工程重新读取`。
- 设计分辨率对照 + 差异警告。

### 2.5 调试热键（`EditorApp.PollRenderingHotkeys`）

| 组合 | 作用 |
|---|---|
| `Ctrl+Alt+[` / `]` | Exposure ∓0.1 |
| `Ctrl+Alt+T` | 循环 Reinhard → ACES → Off |
| `Ctrl+Alt+0` | 重置 Exposure=1 / Reinhard |
| `Ctrl+Alt+S` | 当前渲染设置写入 `.smgproj` |
| `Ctrl+Alt+O` | 导出遮挡遮罩 PNG 到 `%TEMP%\stone_occlusion_*.png`（诊断阴影用） |

### 2.6 已修 bug（都带根因，别再回退）

1. **场景重命名出现"影子场景"**：`RenameScene` 只更新了 `Project.Scenes`，没迁移 `EntryScene`、没重绑标签路径、没重建索引。修法 `EditorApp.RetargetAfterSceneRename()`（标签 `RebindPath` + `EntryScene` 跟随 + 清单兜底清理 + `RefreshProjectScenes`）。
2. **F5 预检误报"脚本目录越界"**：`BuildPreflight.ScanScripts` 的 root 从 Content 只退一级得到 `Data`。修法 `ResolveProjectRoot(request)`：优先 `SourceProjectPath`，回退"Content 退两级"。
3. ★ **一个遮挡体投出两条对称影子**：`light.fx` 的 `OcclusionSampler(t4)` 从未设置，MonoGame 默认 `LinearWrap`；阴影步进越界后环绕采样到对侧，产生镜像影子。修法：光照 pass 的 `SpriteBatch.Begin` 前 `_graphicsDevice.SamplerStates[4] = SamplerState.LinearClamp;`。
4. **编辑器相机抢占主相机**：`EditorScene` 自由相机带 `Tag="MainCamera"`+`Priority=100000`，视口渲染与 Player 用不同相机。修法：自由相机不设 Tag、Priority=0；`SceneManager.ActiveCamera` 增加"无主相机时回退到任意启用相机"；`EditorScene.EditorCamera` 改成**活跃相机别名**。

---

## 3. 待验证（上一位用户还没确认）

1. **两条影子是否真的只剩一条**（Wrap 修复后的实际画面）。若仍有第二条，用 `Ctrl+Alt+O` 导出遮挡图，检查是否还有别的采样器（s1/s2/s3）也默认 Wrap。
2. **视口取景现在跟随 `MainCameraNode`**（相机改动的直接结果），用户尚未回复是否接受。
3. **视口导航的语义变更**：滚轮/中键现在改的是**场景主相机**的 `Position/Zoom`，但**没有自动标脏**——用户调整取景后若忘记保存，改动会丢。`MarkDirty` 需要 `SceneGraphNode`，控制器手里只有 `Node`，需要加一次反查。

---

## 4. 未完成任务

### 4.1 阶段 3：相机栈 + 层遮罩 + 相机→RT（下一步，未开始）

设计已定（见计划文件），要点：

- `ICamera2D` 加 `ulong CullingMask` / `bool ParticipatesInStack`（默认 **false**）/ `CameraStackBlendMode StackBlend`；`Priority` 复用为栈序。实现者只有 `Camera2D` 与 `TrackEditorPanel.PreviewCamera`。
- `RenderLayer` 加 `int MaskBit` / `bool PerCamera`（场景层 true，PostProcessing/OutputTransform/UI false）。
- `RenderManager.DrawCore` 拆两段：**段 A 每相机**（过滤 PerCamera + mask）+ **段 B 一次**（全屏层），末次 blit。
- 必须一并修的多遍缺陷：
  - 删粘滞相机缓存：`Light2DRenderer.cs:446/453`、`CanvasRenderer.cs:282`、`Renderer3D.cs:91`（改为一律读 `input.Camera`）
  - `Light2DRenderer._shadowFrameIndex` 改为从 `input.FrameIndex` 取，不再每次 BatchRender +1
- `RenderInfo/IRenderInfo` 加 `Matrix ViewMatrix` / `ProjectionMatrix` / `int FrameIndex`（旧构造函数重载保留）。

### 4.2 阶段 4：Stencil + 场景侧 Scissor

- 全仓 0 处 Stencil；图层 RT 是 `Depth24`（无模板位），需换 `Depth24Stencil8`（本机已验证可创建）。
- 新增 `Compositing/StencilMode.cs`、`StencilScope.cs`、`RenderScissorScope.cs`。
- `RenderManager` 图层 `Clear` 要加 `ClearOptions.Stencil`；每次 `SetRenderTarget` 后需重设 `ScissorRectangle`（MonoGame 会重置）。
- 默认项不进新桶，只有显式 `Stencil != Disabled` 才分段。

### 4.3 阶段 5：Y-Sort + 视差（依赖阶段 3 的 `RenderInfo.ViewMatrix`）

- `RenderLayer` 加 `YSortEnabled` / `ParallaxFactor`（默认 false / (1,1)）。
- 比较器在 `Layer.Order` 之后插 `WorldY` 键（仅开启层生效）；收集期用 `_worldY` 字典记录 `ITransform2DRenderable.WorldPosition.Y`。
- 视差：`ViewMatrix = T(-camera.Position * (factor-1)) * camera.GetViewMatrix()`，渲染器统一用 `input.ViewMatrix`。

### 4.4 配置面收尾

面板上这几个**可调但不持久化**（改了不进 `.smgproj`/`game.json`，Player 会退回默认）：

- `AmbientLightEnabled` / `AmbientLightColor`
- `PseudoNormalStrength`
- `ShadowQuality`

处理方式：在 `RenderingSettings` 加同名字段，`Light2DRenderer` 对应属性改为**转发**（`DirectionalShadowDistance` 已是这个模式，照抄）。

### 4.5 已知设计债

- **编辑器 `VirtualResolution` 跟随视口面板尺寸**（实测 1423×754），工程配置是 1280×720。相机改动消除了"相机不同"的差异，但**设计分辨率仍不同**——按像素计的参数（AO 半径等）与画面占比仍有差异。彻底解决要让编辑器按工程设计分辨率渲染 + letterbox，会牵动叠加层/Gizmo 坐标映射，风险高，需要单独立项。
- `RenderManager.GetRenderer<T>()` 签名返回 `T?`，但 `RendererCollection.Get<T>()` 用字典索引器，**未注册时抛 `KeyNotFoundException`**。自检/面板里查可选渲染器时必须包 try 或先判断。
- `StoneEngine.Rendering.csproj` 的 `EmbeddedResource` 是**显式枚举** mgfxo，新增 shader 必须手动加一行，否则 `LoadEffectFromFile` 找不到。

---

## 5. 改代码前必须知道的架构事实

| 事实 | 位置 |
|---|---|
| 图层链：Background(0) → Default(50) → Foreground(100) → Lighting(200) → PostProcessing(250) → **OutputTransform(260)** → UI(300) | `RenderLayer.cs` |
| UI 层 `OutputToTexture=false`，在 OutputTransform 之后直接叠屏，因此不受 tonemap 影响 | `RenderLayer._ui` |
| 图层间双缓冲 ping-pong 只在"本层真的写了 outputTarget"时翻转（否则会自我采样黑屏） | `RenderManager.cs` 段 `wroteOwnTarget` |
| 光照坐标系是**设计分辨率像素**，`pixelCoord == input.Position.xy`，遮挡图同尺寸 | `light.fx` / `Light2DRenderer.BakeOcclusionRenderTarget` |
| 遮挡体只来自 `ShadowCasterRegistry`（显式 `IShadowCaster`），地板默认不参与；`OccluderShadowMode` 默认 `CastOnly` | `Shadows/ShadowCasterRegistry.cs` |
| 灯色/环境光在 Linear 下必须经 `ToWorkingColor()` 解码 | `Light2DRenderer` |
| `EditorCamera` 现在是**活跃相机别名**，不是独立相机；改它就是改场景主相机 | `Scenes/EditorScene.cs` |

---

## 6. 工作方式约定（用户明确要求过）

1. **一次只做一件事**，每步给可量化验收（构建 error 数、PASS 数、EXIT 码）。
2. **不要穷举排除法**。排障要给根因和证据链；连续"再测一个选项"会让用户明确不满。
3. **不要猜场景内容**，直接读 `.scene.json`。
4. **中文注释**，关键决策写清"为什么"（尤其是反直觉的取舍，如"为什么不乘 camZoom"）。
5. 破坏性/语义变更要**显式标注**（例：视口导航现在改主相机）。
6. 报告用四段：改动项 / 验证输出 / 设计决策 / 未确定项。

---

## 7. 下一个动作建议

按依赖顺序：

1. **等用户确认 Wrap 修复后的画面**（若已确认，跳过）。
2. **补"视口导航标脏"**（小而明确，避免取景调整静默丢失）。
3. **配置面收尾**（4.4，三个字段转发，约半小时）。
4. **进入阶段 3 相机栈**——这是唯一的大改，建议先给"改动点 + 风险清单"再动手。

计划原文：`C:\Users\STONE\.workbuddy\plans\radiant-nebula-turing-UXePR6su.md`
