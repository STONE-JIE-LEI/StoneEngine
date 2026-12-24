# 25 骨骼动画评审｜§6 资产格式/导入器 & §8 渲染接入（render-assets / task-3）

评审：render-assets｜日期：2026-12-19｜对象：[docs/CodeWiki/25-skeletal-animation.md](D:/StoneEngine/docs/CodeWiki/25-skeletal-animation.md)（526 行，L3 状态「策划/待评审」）

基线：git HEAD `be7683a`，工作区 128 项未提交改动（视频模块等；未回滚、未触碰）；`Test-Path src/Engine/StoneEngine.Skeletal` → False，`Test-Path tools/StoneEngine.SpineImport` → False（本次命令输出）；`dotnet --version` → 8.0.422。MonoGame.Framework.WindowsDX 解析版本 3.8.6.1（`src/Engine/StoneEngine/obj/project.assets.json`）。本次只读源码并对照 Spine 官方 4.x 运行时源码/格式文档，**未构建、未改 src/docs、未做 GPU 实测**；「已确认」= 源码或官方规范可直接复核，「推断」= 由源码推演但未实测，「未验证」= 必须实现后实测。

## 0. 执行摘要（5 行）与最高优先级发现

1. 路线本身可行：`IRenderer`/`RenderManager`/`DrawUserIndexedPrimitives`/`EngineBuiltin` shader 嵌入都有现成挂点（§8.3 的调用签名在 MonoGame 3.8.6.1 存在）。
2. 但 §8.1–§8.4 有 4 个与现状不符的前提：照抄 SpriteRenderer 的 `RenderInfo` 收尾会丢 View/Projection/FrameIndex；无相机时 `input.ProjectionMatrix` 是 Identity 而非视口正交；「同层全部骨架进同一批」只对内置 Batch 层且 Order 相同成立；「裁剪只需复用 StencilScope」默认 RT 无模板位且单级 Reference=1。
3. 三处不补就「编译不过/静默不上屏」：(a) `SkeletonRenderer` 必须显式实现 `IRenderable<IRenderer>`（泛型不变；有现成自检守卫）；(b) 构造器必须给 `Layer` 非 null 默认值；(c) `StoneEngine.Skeletal` 必须进入 3 份 `InternalsVisibleTo`（Core/Rendering/StoneEngine），§9 清单未列。
4. 资产命名有硬冲突（已与 editor-save 互证）：`hero.skel`、`hero.skatlas`、`hero.png` 经 AssetCatalog 去扩展名后同名，`ResourceManager` 单键覆盖、`Load<T>` 类型不符即抛；`pageName` 也要同键，三重重名无解，必须在 §6 明确命名规则并让导入器强制。
5. Spine 4.x 兼容面比文档表格大：4.0/4.1 骨骼继承字段叫 `transform`；4.2 约束是根级 `ik/transform/path/physics` 分开数组、4.3 才合并 `constraints[]+type`；4.2 physics 的 strength/damping 是全局标量（不是每通道）；4.1+ atlas 用 `bounds/offsets/pma`；Y 翻转只写在 bones 一行、漏了附件/顶点/时间轴/shear。

| 级别 | 编号 | 已确认发现 | 证据 |
|---|---|---|---|
| P0 | R1 | 文档的 `SkeletonRenderer : RenderableComponent<SkeletalMeshRenderer>` **不会**被 RenderManager 收集：`IRenderable<T>` 不变，`RenderableComponent<T>` 只给 `IRenderable<T>`，收集按 `IRenderable<IRenderer>` 过滤；必须像 Camera3D/ParticleSystem 那样显式加 `IRenderable<IRenderer>`（或自定义子接口继承它）。已有自检专门守这个「静默不上屏」坑 | doc:332；RenderableComponent.cs:12；IRenderable.cs:10；RenderManager.cs:1351-1357；ConsoleVerify/Program.cs:7605-7618；ParticleSystem.cs:16；Camera3D.cs:85 |
| P0 | R2 | `RenderableComponent.Layer` 默认 null；`SortAndBucketRenderables` 直接丢弃 layer==null 的项；现有组件均在构造器自设 Layer。SkeletonRenderer 必须设 `Layer = RenderLayer.Default`（或 Foreground） | RenderableComponent.cs:14,30-41；RenderManager.cs:1235-1237；Sprite.cs:328；Text.cs:364；ParticleSystem.cs:163；Camera3D.cs:214 |
| P0 | R3 | `IUpdatableDriver` 是 internal 且 IVT 白名单不含 Skeletal；`RenderManager.Renderers` 是 internal；`Node.Components/Children` 是 internal（SceneSkeletonBinder 抄 SceneVideoBinder 会用到）。须在 3 处补 `InternalsVisibleTo("StoneEngine.Skeletal")`，§9 未列 | UpdateContracts.cs:9-26,126-131；RenderManager.cs:196；Rendering/AssemblyInfo.cs:11-20；StoneEngine/AssemblyInfo.cs:21-48；Node.cs:148-156；Video 同款在 UpdateContracts.cs:23 与 StoneEngine/AssemblyInfo.cs:37；SceneVideoBinder.cs:36 |
| P1 | R4 | 「沿用 SpriteRenderer 收尾」错误：SpriteRenderer 用 4 参 `RenderInfo`（丢 View/Projection/FrameIndex，FrameIndex 归 0）；GridRenderer 用 3 参连 Camera 都丢；正确样板是 7 参 + `_upstreamTexture`；无相机时 `RenderInfo.ProjectionMatrix=Identity`；`ApplyCameraTransform=false` 时主链仍下发含 Zoom 的 View/Projection | SpriteRenderer.cs:165,360；GridRenderer.cs:114；CanvasRenderer.cs:285-295；Renderer3D.cs:254-264；RenderManager.cs:603,628-629,755-761,1035-1054；Camera2D.cs:388 |
| P1 | R5 | 批处理/排序前提需收窄：真实排序键含 YSort（layer.YSortEnabled 且实现 ITransform2DRenderable 才生效）；仅排序后连续且 currentRenderer 引用相同才合批；自定义层 `RegisterCustom` 默认 Single、不走 BatchRender；StencilMode 变更强制切批；**全部过滤为空时仍须 blit InputTexture 救回图层链**（ParticleRenderer 有血泪注释） | RenderManager.cs:113-146,1110-1184,1067-1109；RenderLayer.cs:41,358-363,92-95；ParticleRenderer.cs:59-75；RenderInfo.cs:15-19 |
| P1 | R6 | 裁剪前提错/低估：世界层 RT 默认是 Depth24（不是 None），`StencilEnabled` 开关已存在且默认 false（做 stencil RT 档位不是新阶段）；`StencilStates` 固定 Reference=1 的 Write/Test/Erase，仅单级；4.3 clipping 有 `inverse`、现 enum 不支持；Spine 允许的多个 clipping 的裁剪区间不得重叠（即并非任意嵌套） | RenderTargetDesc.cs:82-84,99-109；RenderingSettings.cs:82-83,135；RenderManager.cs:820-821,963-969；StencilMode.cs:28-76；StencilScope.cs:15-53；RenderManager.cs:1062-1065,1153-1164；官方 clipping 文档（见 §7 引用） |
| P1 | R7 | Spine 4.x 映射多处错/漏：4.0/4.1 `transform` vs 4.2+ `inherit`；4.2 根级约束分数组 vs 4.3 `constraints[]`（另有 4.3 新 `slider`）；physics 字段含义错（strength/damping/inertia/fps 全是全局标量，无「每通道」）；示例 IK target `hand_target` 根本不在 bones；atlas 4.1+ 的 `bounds/offsets/pma`、rotate 0–360° 全未覆盖 | doc:143-147,159-160,195-197,214-222,290-299；Spine 4.2/4.3 `SkeletonJson.ts` 与官方 atlas 文档（§7 引用） |
| P1 | R8 | 资产同名三重叠：`hero.skel`→`Characters/hero`、`hero.skatlas`→`Characters/hero`、`hero.png`（页名）→同名；`ResourceManager` 单键覆盖、`Load<T>` 类型不符抛；`Find` 取首条 | AssetCatalog.cs:116,153-159,164-180；ResourceManager.cs:124-153,188-193；editor-save 互证消息 |
| P2 | R9 | shader 嵌入可行但默认「编译失败仅警告」：`StoneEngineShaderCompileFatal` 默认 false；Rendering 的 EngineBuiltin 目标无 Inputs/Outputs 的「伪增量」；仓库 6 个内置 .fx 全是 SpriteBatch 提供 VS 的 PS 变体，无自写完整 VS 先例，矩阵转置/颜色通道须对拍 | Shaders.props:15,22；Shaders.targets:88-102；Rendering.csproj:3-40；shader 文件清单（仅 text/bloom/tonemap/light/colorgrade/msdf.fx） |
| P2 | R10 | 直通 alpha 与 PMA 冲突：SpriteRenderer 普通批默认 `NonPremultiplied`（Batch 路径），但 `Sprite.Render` 单对象/Single 层用 `BlendState.AlphaBlend`（预乘语义），Sprite 默认配置也是 AlphaBlend；Spine atlas 可 `pma:true`；`skeletal.fx` 直通输出+NonPremultiplied 遇 pma 页会出黑边/亮边 | SpriteRenderer.cs:120,332；Sprite.cs:337-344；text.fx:28-29；atlas 官方 pma 字段；ParticleRenderer.cs:93,141-148 |

> 说明：P0 = 不修则功能必然不可用或编译失败；P1 = 照文档字面实现会错、须改设计或补清单；P2 = 风险/需测试锁定。

---

## 1. 核查范围与方法（命令/证据）

- 读全文：`docs/CodeWiki/25-skeletal-animation.md` 1–526 行（本次读取 526/526）。
- 仓库事实命令输出：`git status --short | Measure-Object` → 128；`git log -1 --format='%h %ad %s' --date=short` → `be7683a 2026-12-19 feat: add audio and video file icons with format badges`；`Test-Path src/Engine/StoneEngine.Skeletal` → False；`Test-Path tools/StoneEngine.SpineImport` → False；`dotnet --version` → 8.0.422；`grep 骨骼/Skeletal 实现` → 仅文档 25 命中，无实现。
- MonoGame：`src/Engine/StoneEngine/obj/project.assets.json` 的 libraries 含 `MonoGame.Framework.WindowsDX/3.8.6.1`；从其 NuGet 包 `lib/net8.0-windows7.0/MonoGame.Framework.xml` 读到 `DrawUserIndexedPrimitives<T>(PrimitiveType, T[], Int32, Int32, Int16[], Int32, Int32)` 重载，并注明「indices 相对 vertexOffset」——文档的 7 参调用签名存在；16 位索引按段重基即可。
- Spine 依据（外部、仅作数据不执行）：官方 JSON 格式页 <https://en.esotericsoftware.com/spine-json-format.md>、Atlas 格式页 <https://en.esotericsoftware.com/spine-atlas-format.md>，以及官方 spine-runtimes 4.0/4.1/4.2/4.3 分支的 `spine-ts/spine-core/src/SkeletonJson.ts`、`TextureAtlas.ts`、`Bone.ts`（逐版本比对，见 §3.4/§3.5 与 §8 的引用）；clipping 约束见官方论坛 <https://it.esotericsoftware.com/forum/d/30842-two-shortcomings-of-the-clipping-system/2> 与 pub.dev spine_flutter 4.3.6 的 `ClippingAttachment/inverse` 文档。
- **未验证**：没有可运行的 StoneEngine.Skeletal，故不运行构建/像素对拍/性能基准；「会编译不过」「会丢矩阵」是静态阅读可判定的结论，但 shader 编译/矩阵转置/混合像素等必须实现后用 `ConsoleVerify`/Node 自检验证（§5 清单）。

---

## 2. §8.1 与 RenderManager 的衔接：逐条对账

### 2.1 IRenderer / 批次 / 安装路径（已确认）

- `IRenderer` 签名与文档一致：`CanRender(IRenderable<IRenderer>)`、`Render(renderable, gameTime, input)`、`BatchRender(IEnumerable<IRenderable<IRenderer>>, gameTime, input)`（IRenderer.cs:17-37）。`Render` 的单对象直接转 `BatchRender` 可行（GridRenderer.cs:44-45、ParticleRenderer.cs:36-37 先例）。
- `CanRender` 写 `GetMatchRendererType() == typeof(SkeletalMeshRenderer)` 与 Sprite/Grid/3D 一致（SpriteRenderer.cs:363-370；GridRenderer.cs:36-37；Renderer3D.cs:76-77）。`RendererCollection.Get` 按匹配类型缓存（RendererCollection.cs:41-58），同一匹配类型只应有一个渲染器实例（ValidateInsert 92-95）。
- 安装：`RenderManager.Renderers` 是 internal（RenderManager.cs:196，注释 193-195），公共 CollectionAPI 只有只读快照 `GetRenderers()/GetRenderer<T>()/GetRendererFor`，**没有公共注册入口**（RenderManager.CollectionAPI.cs:22-38）。因此 `SkeletalRendererInstaller.EnsureInstalled(game)` 走 `rm.Renderers.Add(...)` 必须先给 `StoneEngine.Rendering/AssemblyInfo.cs` 的 IVT 列表加 `StoneEngine.Skeletal`（现行 11-20 行只有 Tilemap/GUI/Particles/Player/SceneAssets/Save/Editor/ConsoleVerify/Scaffold 等）。现成模板：ParticleRegistration.cs:21-57、ParticleSystem.cs:186、GridRendererInstaller.cs:22-58。
- 注意 `RendererCollection.Get` 的 `_renderTypes` 缓存**不会**因 `Renderers` 增删而失效（RendererCollection.cs:45-56, 99-116）；安装必须早于首次 `Renderers.Get(renderable)` 调用，不能等到第一帧 BatchRender。`SkeletonRenderer.Initialize/OnEnteredSceneOwner` 调用安装器的时机合理（同 ParticleSystem.cs:186、TileMapRenderer.cs:552）。
- `RenderManager.Renderers` 的注册只能一次/同类型唯一：SkeletalRendererInstaller 用 `_instance` + 双检锁 + catch InvalidOperationException；`[RequiredRenderer]` 不是必须（ParticleRenderer 未标、GridRenderer 标了），若标 Required 则禁止移除（RendererCollection.cs:105-116）。

### 2.2 排序与合批（文档 §8.1 第 2 段 / §8.2 第 3 条）

**已确认**：`CompareRenderablesForSort` 的真实键序为 `Layer.Order → Order → [YSortEnabled 时 WorldY] → GetMatchRendererType().GetHashCode() → 收集前序(collectOrder)`（RenderManager.cs:113-146）。因此 §8.1「`Order` 优先于渲染器类型」**正确**；「`Order` 相等时由渲染器类型哈希与节点树前序决定」遗漏了 YSort 键。RenderManager.cs:20 的类注释「按 (图层 Order → 渲染器 → 对象 Order)」是过期注释，勿引用。

- YSort 生效条件：`layer.YSortEnabled && 两侧都在 _worldY 里`（RenderManager.cs:125-131）；`_worldY` 只为 `ITransform2DRenderable` 填充（1281-1290、1346-1359）；Sprite/Text 都实现它（ISpriteRenderable.cs:20、ITextRenderable.cs:17）。**文档未让 SkeletonRenderer 实现 ITransform2DRenderable**：若放到开启 YSort 的层，骨架不参与 Y 排序（同 Order 时整体落到渲染器哈希位置）。要么明确不支持 YSort 层、要么实现 `ITransform2DRenderable`（并让 `WorldPosition.Y` 取骨架/节点的脚底或根 Y，需要产品决定）。
- 合批：`RendererProcessMode.Batch`（内置 Background/Default/Foreground/Lighting/PostProcessing/UI 都是 Batch，RenderLayer.cs:90-130）下，排序后按 `currentRenderer == renderer` 连续合并；`StencilMode` 变化会 `SubmitBatch()` 并置 `currentRenderer=null`（RenderManager.cs:1110-1184，尤其 1146-1181、1153-1164）。全同 Order 的 SkeletonRenderer 在排序上连续（同哈希+同前序区间），可进一次 `BatchRender`；**但不同 Order 会按 Order 被其他 Order 的 Sprite/Text 切开**，每次切换 = 一次 BatchRender + RT ping-pong（1123-1131）。§8.1「同一图层内全部 SkeletonRenderer 实例会进入同一批」应改为「同层、同 Order 的 SkeletonRenderer 才会在同一次 BatchRender；跨 Order 请预期多次 batch」。
- **自定义层默认 Single**：`RegisterCustom(name, order, processMode = RendererProcessMode.Single)`（RenderLayer.cs:41；两参构造器 358-363 也设 Single）。Single 路径逐对象 `renderer.Render(...)`（RenderManager.cs:1067-1109），**永远不会调 BatchRender**（尽管文档说 Render 单对象转 BatchRender，则每对象各转一次 BatchRender，= 无跨骨架合批 + 每对象一次 RT ping-pong）。若骨架要合批，用户必须把自定义层建为 `RendererProcessMode.Batch`（或只用内置层）。§8.1 应写明。
- 「每段 SetTarget + ping-pong」：BatchRender 内不能自己随意 SetRenderTarget；图层链的 ping-pong 由 RenderManager 在 batch 间做（1123-1131）；渲染器只能对 `input.OutputTarget`/当前 RT 作画。`BatchRender` 结束时的 `currentRT` 应当等于 `input.OutputTarget`（当前 RT）。

### 2.3 RenderableComponent 的三个隐形前提（P0）

**(a) IRenderable<IRenderer> 不变泛型（R1，已确认）**
`RenderableComponent<T> : Component, IRenderable<T>, IRenderableState`（RenderableComponent.cs:12），`IRenderable<T>` 无协变 out（IRenderable.cs:10）。`RenderManager.CollectOrdered` 按 `comp is not IRenderable<IRenderer>` 过滤（RenderManager.cs:1351-1357）。所以 §7.8:332 写的 `SkeletonRenderer : RenderableComponent<SkeletalMeshRenderer>` 还不够。全部现有可渲染组件都显式实现：`ParticleSystem : ... IRenderable<IRenderer>`（ParticleSystem.cs:16）、`TileMapRenderer : ... IRenderable<IRenderer>`（TileMapRenderer.cs:35）、`Camera3D : ... IRenderable<IRenderer>`（Camera3D.cs:85）、`PostProcessingPass/OutputTransformPass`（PostProcessingPass.cs:13、OutputTransformPass.cs:10）；Sprite/Text 走 `ISpriteRenderable/ITextRenderable`（各自继承 IRenderable<IRenderer>，ISpriteRenderable.cs:20、ITextRenderable.cs:17）；Light 走 `ILight2D : IRenderable<IRenderer>`（ILight2D.cs:32）；UIDesktop 走 `IUIRenderable : IRenderable<IRenderer>`（UIDesktop.cs:15）。
现成反向自检：`ConsoleVerify/Program.cs:7605-7618`（N3.11）明确写了该坑：「漏声明 IRenderable<IRenderer> 时…逐帧收集根本收不到它：画面什么都没有，且零报错零异常」。**最小修法**：类声明加 `, IRenderable<IRenderer>`（或定义 `ISkeletalRenderable : IRenderable<IRenderer>, ITransform2DRenderable` 供需要 YSort 时用）。

**(b) Layer 默认 null（R2，已确认）**
`RenderableComponent._layer` 未初始化（RenderableComponent.cs:14,30-41），未 set 时为 null；`SortAndBucketRenderables` 中 `var layer = r.Layer; if (layer == null) continue;`（RenderManager.cs:1235-1237）→ 任何 `layer==null` 的组件（即使 Visible=true）都不会上屏。现有组件全部在构造器写死默认：Sprite.cs:328 `Layer = RenderLayer.Default`、Text.cs:364、ParticleSystem.cs:163 `if (Layer == null) Layer = RenderLayer.Foreground`、Camera3D.cs:214、TileMapRenderer.cs:174、Light2DComponent.cs:165、UIDesktop.cs:108、PostProcessingPass.cs:17、OutputTransformPass.cs:14。编辑器没有统一兜底（`grep .Layer = RenderLayer` 在 src/Editor 无命中）。**§7.8/§8 必须补一句：SkeletonRenderer 构造器设 Layer = RenderLayer.Default（或 Foreground），否则「一个组件即可看见」不成立。**

**(c) Layer/Order/Visible/Enabled 变更通知**
`RenderableComponent` 只有 Layer/Order/Depth/Visible + EnabledChanged → `RenderManager.Invalidate()`（RenderableComponent.cs:23-26,102-127），**没有 RenderConfiguration 属性**（通读 114 行；它是 Sprite/Text 各自成员，Sprite.cs:337）。文档 §7.8「RenderConfiguration/可见性变化通知 RenderManager.Invalidate（沿用 RenderableComponent 既有事件）」不成立：Filter/Tint/Shader 等骨架自有字段变更不触发 Invalidate；这些只在 BatchRender 读了，一般无需重收集，但若影响排序/收集（如 Visible、Layer、Order）必须走既有属性。另 `RenderLayer` 的 `AllowedTypes` 是白名单：内置 Lighting 白名单只允许 `ILight2D`（RenderLayer.cs:306-308, 459-484），把骨架放进 Lighting 会被 `CanAccept` 丢弃；Default/Background/Foreground 无白名单可用。

### 2.4 InputTexture blit、RT 返回与相机（R4，已确认 + 推断）

**文档 §8.1 第 3 段核对**
- 「InputTexture != null 时先用 SpriteBatch 把上游图层内容 blit 到当前 RT」方向正确：SpriteRenderer.cs:181-186、GridRenderer.cs:61-67、ParticleRenderer.cs:78-83、Renderer3D.cs:111-118 都是 `Begin(Immediate, BlendState.Opaque, DefaultSamplerState, EffectiveDepthStencilState, EffectiveRasterizerState); Draw(input.InputTexture, _graphicsDevice.Viewport.Bounds, Color.White); End();`。
- **但「与 SpriteRenderer/GridRenderer 完全同款，注意在 finally 中 End()」后半句不符现状**：SpriteRenderer.cs:103-108、181-186 与 GridRenderer.cs:61-67 的 blit 都**没有** try/finally；GridRenderer 的 Begin/End（99-108）有 finally。这是文档新增要求，不算冲突；建议骨架实现始终 try/finally（含 blit、每段 pass、每个 StencilScope），并在 `finally` 里恢复 GraphicsDevice 的 Blend/Depth/Raster/Sampler 原值。
- **重要：blit 必须无条件执行，哪怕本批所有骨架都被过滤**（不可见/未绑定/无页纹理）。本层输出 RT 在进入本层前被清屏（RenderManager.cs:637-639/818-824）；若 BatchRender 空返回，`RenderGroup` 只在 `afterBatch?.OutputTarget != null` 时采纳返回值，否则保留已清空的 renderInfo（1134-1137）→ 前层画面被抹掉。ParticleRenderer.cs:59-75 有完整血泪说明（「无存活粒子时不能提前返回…本层输出停留在空纹理…用户报障渲染全黑」）。骨架版写：先 blit（若 input.InputTexture != null），再处理段；全空也要 blit 并返回有效 RenderInfo（可返回 input 或 7 参新建且 OutputTarget=当前 RT）。
- **RT 返回**：文档要求「沿用上游 Camera/ViewMatrix/ProjectionMatrix/FrameIndex…与 SpriteRenderer 收尾一致」——**「与 SpriteRenderer 一致」是错的**：SpriteRenderer 两次都 `return new RenderInfo(_graphicsDevice, input?.InputTexture, currentRT, input?.Camera);`（SpriteRenderer.cs:165,360）走的是 4 参构造（RenderInfo.cs:40-45），会丢 View/Projection 并 `FrameIndex=0`（只从 camera 现算 View/Proj）。GridRenderer 更糟：`return new RenderInfo(_graphicsDevice, currentRT!, currentRT!);`（GridRenderer.cs:110-114）连 Camera 都 null、InputTexture 也自引用 currentRT。ParticleRenderer 同为 3 参（ParticleRenderer.cs:96-97）。**正确样板**：CanvasRenderer.cs:285-295 与 Renderer3D.cs:254-264 → `new RenderInfo(gd, _upstreamTexture, currentRT, _currentCamera, _currentViewMatrix, _currentProjectionMatrix, _currentFrameIndex)`，并保留上游 `input.InputTexture`（不能填 currentRT，见 CanvasRenderer.cs:280-283）。骨架实现应缓存 input 的 Camera/View/Projection/FrameIndex 并原样回传。
- **相机丢失自检**：`EnsureCameraPropagated` 只在 result.Camera==null 时补回 Camera/View/Projection/FrameIndex（RenderManager.cs:1035-1054）；`StrictCameraPropagation=true` 时直接抛（1029,1039-1044）。**没有**对 ViewMatrix/Projection/FrameIndex 的校验，丢它们不会报错，只会让同层后续批次（或视差层）错位。故必须有自检：同层 SkeletonRenderer（Order<）后接 Sprite/骨架，验证第二段仍吃到正确 View/Projection/FrameIndex。

**相机/投影的真实约定（已确认，文档 §8.1 的表述需改）**
- `RenderManager.RenderLayerChain`：`projection = camera?.GetProjectionMatrix() ?? Matrix.Identity`（RenderManager.cs:603）；每层 `view = ComputeLayerViewMatrix(camera, layer.ParallaxFactor)`（627, 755-761）；`new RenderInfo(g, inputTexture, outputTarget, camera, view, projection, frameIndex)`（628-629）。**相机为 null 时是 Identity，不是视口正交投影**；**即使 `layer.ApplyCameraTransform == false`，下发的 View/Projection 仍是相机矩阵（投影含 Zoom）**——SpriteRenderer/GridRenderer 自己判断 `layer.ApplyCameraTransform` 才决定是否用 `input.ViewMatrix`（SpriteRenderer.cs:111-117,189-192；GridRenderer.cs:70-78）。
- 所以文档「读取 input.ViewMatrix（layer.ApplyCameraTransform == true 时）与 input.ProjectionMatrix；无相机或图层不应用相机时 View = Identity + 视口正交投影」必须明确为实现细节：**当相机存在但 layer.ApplyCameraTransform==false 时，不能直接用 input.ProjectionMatrix（它带着相机的 Zoom/Ortho），要自己构造 `Matrix.CreateOrthographicOffCenter(0, W, H, 0, 0, -1)`（W/H 取当前 RT 的 viewport 或 input.OutputTarget 尺寸）；相机为 null 也自建同上正交。** 该正交与 Camera2D 的投影一致（Camera2D.cs:388）；行向量链为 `pos * View * Projection`（Camera2D.GetViewProjectionMatrix= view*projection，604-608；Transform.cs:393-398 亦为 S*R*T 行向量约定）。
- 世界→屏幕还要经过 present 缩放/信箱（`presentRect` 仅影响最终 blit，不影响世界 RT 内绘制；不要在骨架里读 PresentRect）。`Camera2D.Bounds` 是设计分辨率（渲染 RT 的宽高）。
- 在 `PresentTarget` 模式下（编辑器视口）世界 RT 是 `GetRenderResolutionFor(PresentTarget)` 计算的，不是 PresentTarget 尺寸（RenderManager.cs:494-505）；视口正交应取 `GraphicsDevice.Viewport` 或 `input.OutputTarget`，别取窗口尺寸。

### 2.5 GPU 状态、混合与采样（§8.2 第 5 条 / §8.3）

- 状态还原：`RenderManager` 在层间不会替渲染器恢复 GraphicsDevice 的 BlendState/SamplerStates/RasterizerState/DepthStencilState。SpriteBatch.Begin 每批自己设置；直接 DrawUserIndexedPrimitives 的渲染器（Renderer3D.cs:142-185、ImGuiRenderer）自行保存/恢复。文档 §8.2.5 的 try/finally 还原是对的；还需要恢复 `GraphicsDevice.Textures[0]`/`SamplerStates[0]`（`.fx` cbuffer 的 texture/sampler 绑定）——虽然不是必须（SpriteBatch 每次 Begin 会重设），但同层后续使用 DrawUserIndexedPrimitives 的自定义渲染器会读取残留；建议归零或恢复原值。
- **不得把 SpriteBatch.Begin/End 留着**：仓库已有明确实证：CanvasDrawContext.cs:503-515 记录「DrawUserPrimitives 与 SpriteBatch.Begin/End 混用会破坏…其后的图元全部画错位置」；Canvas 因此写 `RunOutsideBatch`（521-533）End→Draw→Begin。文档要求正确。
- 采样器：`SpriteRenderConfiguration.DefaultSamplerState` 默认 `PointClamp`（SpriteRenderConfiguration.cs:16）；SpriteRenderer 的普通桶按「连续同采样器」分段（SpriteRenderer.cs:316-345），`Sprite.TextureFilter` 有 Inherit/Point/Linear（Sprite.cs:50,444-454）。文档 §6.2/§8.3 的「图集 filter 优先、未指定跟默认、按连续同采样器分段」与现状一致。注意：直接用 `GraphicsDevice.SamplerStates[0]` 设采样器时，`.fx` 里若声明了 `SamplerState` 参数并被 `Pass.Apply` 设置，会覆盖设备槽；`skeletal.fx` 应明确走哪种（推荐 texture+sampler as Effect parameters，按段 set+Apply；不要混用）。
- 混合：MonoGame `BlendState.NonPremultiplied` 是 SourceAlpha/InvSourceAlpha（直通 alpha），`BlendState.Additive` 是 SourceAlpha/One，`BlendState.AlphaBlend` 是 One/InvSourceAlpha（预乘）。
  - **现状并非全引擎统一直通**：SpriteRenderer 普通批（无自定义 Shader/Effect）固定 `BlendState.NonPremultiplied`（:332），但 `Sprite.Render` 单对象路径用 `configuration.BlendState ?? BlendState.AlphaBlend`（:120），而 Sprite 构造默认 `BlendState.AlphaBlend`（Sprite.cs:337-344）→ **Single 层/自定义材质桶是预乘语义**；Text 也输出预乘（text.fx:28-29）。文档「与引擎 SpriteRenderer 默认 BlendState.NonPremultiplied 一致」只在 Batch+默认桶成立。**像素对拍要放到 Default 内置层、无自定义 shader 的 Sprite 上做**；跨层/自定义层对拍会因 BlendState 不同出现边缘差异（推断）。
  - Additive：文档选「PS 输出预乘 rgb*a + 自定义 One/One」。可行，但与引擎既有 Additive 先例不同：ParticleRenderer 的 additive 桶是「直通输出 + BlendState.Additive(SourceAlpha/One)」（ParticleRenderer.cs:93,141-148）。两种都自洽，**不能**出现「预乘输出 + BlendState.Additive（双重乘 alpha）」。Normal 用 NonPremultiplied、Additive 用 One/One、Multiply/Screen 自定义状态（仓库目前无 Multiply/Screen 的 BlendState，`grep DestinationColor/InverseSourceColor` 仅 RoundedControlRenderer 有 Zero 特例）→ P3 需新增并像素取样。
  - **PMA**：Spine 4.x atlas 页可带 `pma: true`（官方 atlas 文档；4.2 TextureAtlas.ts 的 `pageFields["pma"]` 解析）。此时 PNG 的 RGB 已乘 A，`skeletal.fx` 直通输出 + NonPremultiplied 会把 alpha 再乘一遍 → 边缘变暗/发黑。文档 `.skatlas` 示例无 `pma` 字段，导入器表格也没写 pma 处理；必须三选一并在报告里落项：拒绝 pma:true（报错）、导入器/运行时预乘转直通（贵）、或 pma 页走 premultiplied 管线（PS 不乘 A + AlphaBlend）。**这是 §6.2/§8.3 之间漏掉的一致性约束。**
- `SkeletalVertex`：仓库没有自定义 `IVertexType` 先例（全仓 `IVertexType` 无命中；Renderer3D 用 `VertexPositionColor[]`，Mesh3D 在 ICamera3D.cs:72-100；ImGui 用动态 buffer+自定义 declaration）。MonoGame 的 `DrawUserIndexedPrimitives<T>` 通过 `IVertexType.VertexDeclaration` 缓存声明（NuGet XML 注释）。可直接用 `VertexPositionColorTexture` 的 `VertexDeclaration` 最稳；若手写，务必与 `.fx` 的语义/顺序对齐（POSITION→COLOR→TEXCOORD0）。
- `DrawUserIndexedPrimitives` 的 7 参用 16 位索引：官方 XML 注明 index 值相对 `vertexOffset`（本地偏移），所以每段索引数组要按段内 0 基重基；`vertexCount` 是该段使用的顶点数（不是总 VB 长度）；`primitiveCount`=索引数/3。顶点数 >65535 的骨架必须拆段/拆批或走 int[] 重载。文档 §8.2 未提「>65k 顶点拆段」边界（推断，需测试）。

### 2.6 Shader 编译与嵌入（§8.3 / §9）

**可行（已确认）**：`StoneEngine.Rendering.csproj` 的现有流程 = Import `tools/StoneEngine.Shaders/StoneEngine.Shaders.props`（:4）+ `<StoneEngineShaderMode>EngineBuiltin</StoneEngineShaderMode>`（:14）+ 显式 `<EmbeddedResource Include="shaders_sources\*.mgfxo">`（:17-26）+ Import `.targets`（:40）。`CompileEngineBuiltinShaders` 以 `shaders_sources\*.fx` 为输入、在 `$(MSBuildProjectDirectory)\shaders_sources` 下 `dotnet mgfxc.dll x.fx x.mgfxo /Profile:DirectX_11`，BeforeTargets=CoreCompile（Shaders.targets:88-102）。所以 StoneEngine.Skeletal 可以照抄：Import props/targets + 设 EngineBuiltin + 放 `shaders_sources/skeletal.fx` + 显式 EmbeddedResource `shaders_sources/skeletal.mgfxo`。运行时 `StageEngine`/`EngineGame.LoadEffectFromFile("res://StoneEngine.Skeletal/StoneEngine.Skeletal.shaders_sources.skeletal.mgfxo", gd)`（EngineGame.Design.cs:156-161 + ResourceHelper.cs:29-74；res 资源名 = 默认 RootNamespace + 路径点分；现有实例见 RenderManager.cs:280,285）。

**必须注意的风险（已确认/推断）**：
1. `StoneEngineShaderCompileFatal` 默认 **false**（Shaders.props:22）；Compile target `ContinueOnError=$(StoneEngineShadersWarnOnly)`、失败只走 `StoneEngineShadersWarn`（Shaders.targets:97-101,124-128）。→ 「两套解决方案 build 0 error」并不能证明 skeletal.fx 编过。建议 Skeletal csproj 显式 `<StoneEngineShaderCompileFatal>true</StoneEngineShaderCompileFatal>`，并加运行时自检 `LoadEffectFromFile` 不抛 + Effect 非 null（**这是文档 §13 没有的验收项**）。
2. 「增量门控」注释与实现不符：`<Exec>` 无 `Inputs/Outputs`（Shaders.targets:95-100），每次 build 都会重编译全部 *.fx（耗时非正确性问题）。.mgfxo 是 git 跟踪的（`git ls-files '*mgfxo'` 列出 6 个）→ 新 `skeletal.mgfxo` 也会成为需提交的产物；不改 src 的本次评审不动它。
3. 内置 6 个 .fx 全部是 SpriteBatch 提供 VS、只写 PS 的变体（grep `VS(`/`tex2D` 在 shaders_sources 无命中；文件清单 text/bloom/tonemap/light/colorgrade/msdf），仓库**没有自写完整 VS + IVertexType + DrawUserIndexedPrimitives 的先例**（Renderer3D 用 BasicEffect）。因此矩阵上传/转置（HLSL 列主序 vs MonoGame 行向量 `mul(pos, View*Projection)`）、`Color` 顶点输入通道序（RGBA/BGRA）、`tex2D`（建议用官方 .Sample(TextureSampler, uv) 风格，与 text.fx:32-33 一致）都是**未验证**，必须按文档要求做同位置 Sprite 的像素对拍（误差 ≤1px/1 色阶）。
4. `Shader` 包装（Shader.cs:199-282）的 `SetParam/ApplyAllParameters/ApplyPass` 只覆盖 float/int/bool/vec/color/matrix/texture；它不处理数组、也不自动设 View/Projection。直接 `effect.Parameters[...].SetValue` + `CurrentTechnique.Passes[0].Apply()` 即可（Renderer3D.cs:154-177 用 BasicEffect 的写法；SpriteRenderer.cs:134-149 手写 Pass.Apply）。文档的「`Effects[].CurrentTechnique.Passes[0].Apply()`」应写明从 `skeletal.fx` 加载的 **单个 Effect** 调 `CurrentTechnique.Passes[0].Apply()`（不是 `GraphicsDevice.Effects`）。
5. `Shader` 的 `ApplySingleParameter` 对 Color 会转 `ToVector4()`（Shader.cs:307）；若用 HLSL float4 tint 注意 MonoGame Color 是 0-255 还是 0-1（ToVector4 归一到 0..1）。语义上「PS 直通 tint」文档公式 `tex.rgb * Tint.rgb, a = tex.a * Tint.a` 建议在 CPU 把 Color 归一再传，避免 0-255 直接乘。

### 2.7 裁剪（§8.4）——前提修正

- **默认世界 RT 不是 `DepthFormat.None`**：`RenderTargetDesc.LdrChain` = Color+Depth24+MSAA4+Preserve（RenderTargetDesc.cs:82-84），HDR = HalfVector4+Depth24（94-96）；`RenderManager.EnsureRenderTarget` 按 `RenderingSettings.Current.StencilEnabled` 在 LdrChainStencil（Depth24Stencil8，102-103）与 LdrChain 间选择（RenderManager.cs:963-969, 983-995）。**stencil RT 的开关已存在**：`RenderingSettings.StencilEnabled`（RenderingSettings.cs:82-83，默认 false :135）、设置面板（EngineSettingsPanel.cs:195，editor 侧）、自检（EditorApp.SelfCheck.cs:1177-1245）、设备降级 Depth24Stencil8→Depth24→None（GraphicsDeviceCapabilities.cs:109-120）。所以 §8.4「按需提供项目/渲染设置开关…作为独立小阶段」是重复造轮子；真实缺口是：默认关闭时 clipping 只能降级告警，以及 P3 没有 clipping 的像素验收/降级自检。
- 降级检测可用 `RenderTarget2D.DepthStencilFormat`（RenderManager.cs:820 已这么判）或 `GraphicsDevice.GetRenderTargets()[0].RenderTarget as RenderTarget2D`；`outputTarget==null`（直写后备缓冲的层；仅 `OutputToTexture=false` 或相机栈? 默认内置层 OutputToTexture=true，RenderManager.cs:617-624 决定直画）时要读 `GraphicsDevice.PresentationParameters.DepthStencilFormat`（未验证具体值）。**注意**：如果层直写后备缓冲，`ClearTarget` 不清 stencil（仅 target is RT），裁剪必须额外处理。
- `StencilMode`：Write=Always+Replace(1)；Test=Equal(1)+Keep；Erase=Always+Zero；ReferenceStencil 固定 1、Mask=0xFF（StencilMode.cs:28-67）。`StencilScope` 只是把 `StencilStates.For(mode)` 压静态栈并设 `device.DepthStencilState`，同时改 `SpriteRenderConfiguration.CurrentStencilState/StencilDepth`（StencilScope.cs:24-52）；退出恢复 `_oldState`。自检验证了 Write→Test 单级遮罩（EditorApp.SelfCheck.cs:1328-1378）。**没有引用计数/多参考值/嵌套语义**（连续两个 Write 都写 1），也没有 `NotEqual/Greater` 之类 inverse。
- **建议：SkeletonRenderer 不要实现 `IStencilRenderable`**。若实现并返回非 Disabled：RenderManager 会在整个 batch 外套一个 StencilScope（RenderManager.cs:1153-1164），随后 BatchRender 的 InputTexture blit 用 `EffectiveDepthStencilState`（此时 StencilDepth>0 → 进入 Write/Test），blit 本身被遮罩/写模板；且一个 renderable 只有一种 mode，表达不了骨架内部按 draw order 的 clip 切换。让 RenderManager 视角恒为 Disabled、在 SkeletalMeshRenderer.BatchRender 内按段用 `using(new StencilScope(...))` 写/测/擦；因为 scope 是静态栈+保存 _oldState，内部嵌套/顺序由骨架自己管，不与 RenderManager 的外层 scope 冲突（前提：不实现 IStencilRenderable，且 blit/任何 SpriteBatch 都发生在 clip scope 之外；`EffectiveDepthStencilState` 只在 scope 活着的区间非 None，别跨 batch 泄漏——所有 scope 必须 dispose）。**结论：可行但必须写死「不实现 IStencilRenderable」+ try/finally 保证 scope 退出，并加自检断言 batch 返回后 `SpriteRenderConfiguration.StencilDepth == 0`。**（已回复 risk-decisions / diagram）
- 语义范围：按官方论坛/文档，多个 ClippingAttachment 要求被裁剪 slot 区间在 draw order 中**不重叠**，Spine 并不支持任意嵌套；所以现有单 Reference=1 的 Write→Test→Erase 对「顺序、不重叠的多个 clipper」理论上够用（**推断**，未实测；首版可限制一个骨架仅 1 个 active clip 并告警）。若要做 4.3 的 `inverse` clipping（`ClippingAttachment.inverse`，4.3 新增，官方 pub.dev 4.3.6 文档），现 enum 不支持（需额外 stencil 状态），文档 §6.4/§7.3 未提 inverse → 首期应列入不支持并报告。
- clipping 数据本身不在 §6.1 的 `.skel` 示例/字段表里（只列了「附件包含 Clipping」，timeline 没列「clipping」字段）；Spine 的 clipping 是**附件**（带顶点、end slot），不是时间轴，文档 P3 的「Clipping」需明确 `.skel` schema 与导入器映射（4.x `clipping` attachment: `end`（slot 名）、`vertexCount`、`vertices`、`color`、4.3 另有 `inverse`）。

### 2.8 其他 §8 细节

- `RenderInfo.OutputTarget` 可能是 null（直画屏幕，RenderManager.cs:624）；文档只说「从 GetRenderTargets() 取当前 RT」在直画时拿到 null，此时不能假设 `InputTexture` 存在等；`GetRenderTargets()` 返回长度为 0 时 currentRT=null 是合法（RenderInfo.cs:19 注释「可为 null 表示直接输出到后备缓冲」；IRenderInfo.cs:19-20）。
- `RenderManager` 的 `Draw` 只在 `Visible` 时运行；`RenderManager` 每帧 `RefreshRenderDataIfDirty` 在 Update/FixedUpdate 执行（298-311,1189-1210），Draw 只消费 `_groups`。文档 §5.2 的「动画求值 → 约束 → 世界 → 顶点 → 提交」中，前四者若都在 Node Update 中做，则正确；但渲染收集发生在 Update（早于 Draw），`CollectOrdered` 只读 `Visible/Enabled/Layer` 不读姿态 → 不会「收集被更新污染」的结论仍需证实（推断：只要 SkeletonRenderer 的 Update 在 RenderManager.Update 之前运行；RenderManager 是 DrawableGameComponent、其 Update 顺序取决于 Game.Components 排序，需自检确认 NodeTree 更新先于 RenderManager.Update，否则收集的 order 用旧值但只是引用——问题不大）。
- Skip：`RenderManager.RenderGroup` 对 Single 层的 StencilScope 也按 renderable 包（1067-1109），每个 object 一次 `Render`；骨架的 `Render` 转 `BatchRender` 时也需同样处理 blit/裁剪。
- `RenderableComponent.Visible` 默认 false（`_visible` 未初始化，RenderableComponent.cs:17,71-80）。Sprite 在构造器设 `Visible=true`（Sprite.cs:346）、Text?（需类似）；**SkeletonRenderer 也必须构造器设 `Visible = true`**，否则即使 Layer 设默认也收集不到（`CollectOrdered` 1355 要求 `!renderable.Visible` 跳过）。这是与 Layer 并列的第二个「默认字段」坑（已确认：RenderableComponent.cs:17 无初始值）。
- `Enabled`：Component.Enabled 默认? 需构造/生命周期设置（Component.Initialize 会设置 Enabled=true，Sprite.cs:999 注释）；Ensure SkeletonRenderer follows Sprite 的 InitializeCore 路径或默认 true（未验证 Component 字段初值，建议验证）。

---

## 3. §6 资产格式、命名与导入器

### 3.1 `.skel`（自研 JSON v1）

- 自研 schema 本身没有和现有引擎冲突；`format`/`version` 版本闸门、度数/秒/颜色 rrggbbaa、`atlas` 资源名都可实现。但**示例自相矛盾**：`constraints[0]`（doc:158-160）的 `"target": "hand_target"`，而 `bones`（doc:143-147）只有 root/torso/arm_upper/arm_lower，没有 `hand_target` 骨；Spine/自研 IK 的 target 都是骨名（Spine 官方 JSON 文档 IK 段的 `target` 是目标骨名）。→ 照抄示例的加载器会抛「找不到 target 骨」或静默失效。修正示例或明确额外目标对象。
- **曲线**：文档说「逐值曲线在导入器里归一化为本引擎格式」；但 §6.1 的 keyframe 只有「可选 curve: [cx1,cy1,cx2,cy2]」一个 4 元组，而 Spine 4.2 的 `readCurve` 是 `let i = value << 2; cx1=curve[i]; ...`（按 value 分量取，多分量时间轴如 rgba 可带 4×4=16 个数）。`.skel` schema **无法无损表达逐分量曲线**；导入器要么把向量时间轴拆成分量时间轴（translate→translateX/Y、scale→scaleX/Y、rgba→rgb+alpha、shear→shearX/Y），要么明确「只取第 0 条曲线（有损，写报告）」。文档需写清选择与测试。
- **sequence**：Spine 4.1+ 是独立 `sequence` 时间轴，帧为 `{time, mode, index, delay}`，附件本身有 `sequence{count,start,digits,setup}`（4.2 SkeletonJson.ts `readSequence`）。「首期展开为 attachment 切换帧」必须选 mode（hold/once/loop/pingpong…）、用 skeleton.fps 决定帧时长，是有损转换（要进转换报告）；且 `.skel` schema 无 sequence 字段/时间轴，导入器需自己模拟。不要写成「无成本」。
- **deform/drawOrder/events**：Shape 与 Spine 一致（deform: skin.slot.attachment 的 `{time, value}` 数组；drawOrder: `{time, offsets:[{slot, offset}]}`；events: `{time,name,int,float,string}`）；`events` 的默认值在顶层（doc:162）。可复用。`slots` 时间轴 `rgba/rgb/alpha/rgb2/rgba2`、attachment 名切换与文档一致；Spine 4.2 的 `rgb2/rgba2`（dark color）在 4.2/4.3 仍存在（`dark` 字段，4.2 SkeletonJson `data.darkColor`）→ 可映射。
- **BOM**：仓库对此有历史坑：`JsonDocument.Parse` 不认 UTF-8 BOM（StateMachineAssetIO.cs:193,234 注释），`JsonLoader` 自剥 BOM（JsonLoader.cs:18-28）。骨架 `SkeletonJsonReader` 也应先剥 BOM 并测；`.skelb` 魔数检测要在 BOM 之后；`format` 校验别用 string.Replace 草率匹配。

### 3.2 `.skatlas`（文档称「Spine 兼容图集文本」）与 4.1+ 实际格式

- 官方 atlas 目录格式（<https://en.esotericsoftware.com/spine-atlas-format.md>）：页属性含 `size`、`format`、`filter`、`repeat`、`pma`；区域属性自 4.1+ 推荐 `bounds: x,y,w,h`、`offsets: left,bottom,origW,origH`、`rotate`（`true`=90°反时针，或 **0–360 数字**）、`index`、`split`、`pad`。Spine 4.2 的 `TextureAtlas.ts` 仍兼容旧 `xy/size/orig/offset`（注释 Deprecated, use bounds/offsets），并解析 `pma`（pageFields["pma"]）。
- 文档 §6.2 示例只给旧 `xy/size/orig/offset`、`rotate:false`、无 `pma`/`format`，且「`rotate` 支持 90°」。→ 若把示例当 **Spine `.atlas` 的等价 schema**，4.1+ 导出的 `bounds/offsets` 会解析失败；`rotate: 180/270` 或数字度数也不支持；`pma:true` 未处理。**必须明确 `.skatlas` 自己的 schema 只保留旧键（导入器负责转换）还是完整兼容；至少导入器要读 bounds/offsets/pma/rotate° 并在输出写文档 schema 的对应字段。** 建议 `.skatlas` 扩展为 `bounds/offsets/pma/rotateDegrees` 或明确「旧键为导入器内部格式，不承诺与 Spine 4.1+ 文本兼容」。
- `orig/offset` 语义：`offset` 是白边裁掉后相对原图的偏移（左下）；`orig` 原图尺寸；渲染 region 四边形的 UV 必须用 `offset/orig` 做 `region` 的 local 偏移（Spine runtime formula）。文档区域字段只列名不说明语义，导入器/渲染器需按 Spine 公式实现并测；`.skatlas` 解析后 UV/V 方向（Y 向下）也要翻转 V（atlas 像素坐标 y 向下；引擎 Texture 坐标同向，需测试）。
- 多页：Spine atlas 页间以**空行**分隔，第一行是页图像文件名（不是资源名）。文档说「第一行=页纹理资源名（Content 相对去扩展名）」「多页时 size/filter 行重复分隔」，方向可行，但要写清每页首行也要重复；页名→资源名的改写由导入器统一做并校验与 Content/资源清单一致。
- `filter`：Spine 值 `Nearest/Linear/MipMap/MipMapNearestNearest/MipMapLinearNearest/MipMapNearestLinear/MipMapLinearLinear`（官方文档）；文档示例 `Linear,Linear`；引擎 `SamplerState` 无 MipMap 对应（独立未验证；首版可映射 Linear/Nearest，其余降级并报告）。

### 3.3 资产命名三重冲突（P1；editor-save 互证，已复核）

- `AssetCatalog.Load` 的 `name = rel[..^ext.Length].Replace('\\','/')`（AssetCatalog.cs:153-159）→ `Characters/hero.skel`、`Characters/hero.skatlas`、`Characters/hero.png` 全部得到 `Characters/hero`；`AssetCatalog.Find` 只返回首条（:116）；`RegisterAll` 逐条 `rm.Register(asset.Name, ...)`（:164-179）。`ResourceManager.Register` 以 `_nameRegistry[name] = ...` **覆盖**（ResourceManager.cs:142-153），同名后注册者赢；`Load<T>` 若 `reg.AssetType != typeof(T)` 直接抛 `InvalidOperationException`（:188-193）。→ 按文档 §6.4 示例 `--out Content/Characters/hero.skel --out-atlas Content/Characters/hero.skatlas`，SkeletonData 与 SkeletonAtlas 都叫 `Characters/hero`：注册互相覆盖，`Load<SkeletonData>` 或 `Load<SkeletonAtlas>` 至少一个必抛。并且 `.skel` 的 `skeleton.atlas`（doc:142 示例 `Characters/hero`）与 §6.2「页名直接是引擎资源名」也指向同一名字。
- **建议命名规则（须写进 §6 并让导入器/文档示例一致）**：骨骼 `Characters/hero.skel` → 资产名 `Characters/hero`；图集 `Characters/hero_atlas.skatlas`（或 `hero.atlas.skatlas`→名 `Characters/hero.atlas`）→ 不同名；页纹理放子目录如 `Characters/hero/hero.png`（名 `Characters/hero/hero`）→ 页名 = `Characters/hero/hero`；`.skel.atlas` 字段指向图集资源名（如 `Characters/hero_atlas`）。三者在 `_nameRegistry` 的 key 必须互不相同，且页面名的每个 page 都要在清单里注册为 `Texture2D`（`ResourceManager.Load<Texture2D>` 类型检查 :190-193；Texture2DLoader 已注册 :58）。导入器应在写出时校验 3 个名字 + 页名互不冲突并把命名规则写进 `--report`。
- 另一层：`AssetCatalog` 的所有资产（含纹理）都会 register；如果同一纹理页被多个 atlas 引用/同名，也按单键冲突。建议导入器 --out 后让用户/编辑器扫描而非覆盖；至少在 §6.4 声明「导入器输出必须满足 ResourceManager 单键唯一」。
- 清单别名：`ManifestParser.RegisterAlias("SkeletonData", typeof(SkeletonData))` 与 `"SkeletonAtlas"` 与 Video 的 `ManifestParser.RegisterAlias("VideoClip", typeof(VideoClip))` 模式一致（EngineModule.Video.cs:30,48）；`resources.RegisterLoader<SkeletonData>` 与 `RegisterLoader<VideoClip>` 一致（:31）。这部分 OK。

### 3.4 Spine 4.x → `.skel` 导入的版本差异（已确认，官方源码）

下表是对官方 spine-runtimes `spine-ts/spine-core/src/SkeletonJson.ts` 4.0/4.1/4.2/4.3 分支逐版本 grep 的结果（本次 web_fetch 原文；仅作事实依据）：

| 项目 | 4.0 | 4.1 | 4.2 | 4.3 | 文档覆盖 |
|---|---|---|---|---|---|
| 骨骼继承字段 | `transform` | `transform` | `inherit` | `inherit` | §6.4 只写 `inherit`；4.0/4.1 的 `transform` 会丢 |
| 约束根结构 | `root.ik/transform/path` | 同 4.0 | + `root.physics` | `root.constraints[]` + `type`（另有新 `slider`） | §6.4 只写 `constraints（ik/transform/path/physics）`，没写按版本分叉；4.3 的 `slider` 未列（可列不支持） |
| `inherit` 时间轴 | 无 | 无 | 有 | 有 | §7.5 列 Inherit（P2）可；要按版本 |
| `sequence` | 无 | 有（附件+时间轴） | 有 | 有 | §6.4 说「首期展开为 attachment 切换帧」，未说字段/有损 |
| physics | — | — | 有 | 有（改默认 inertia=0.5,damping=0.85，加 scaleY/scaleYMode） | §7.4 的「每通道 strength/damping」错 |
| `constraints` 里 IK 的 `compress/stretch` | 有 | 有 | 有 | 有（`scaleYMode` 新增等） | 可用 |
| 皮肤 | `skins[]` + attachments(slot→name→att) | 同 | 同（+physics 名单） | 同 + placeholder/新附件字段 | 可映射但 4.3 细节需 golden |

**physics 字段实证（4.2 SkeletonJson.ts）**：`data.x/y/rotate/scaleX/shearX = getValue(constraintMap, 字面量, 0)` 是**单通道标量**；`limit`(5000*scale)、`fps`（`data.step = 1/getValue(...,"fps",60)`）、`inertia`(1)、`strength`(100)、`damping`(1)、`mass`(1→massInverse)、`wind`(0)、`gravity`(0)、`mix`(1) 都是**全局单个标量**，另有 `inertiaGlobal/strengthGlobal/dampingGlobal/massGlobal/windGlobal/gravityGlobal/mixGlobal` 布尔（4.2 全文已核）。**没有每通道 strength/damping**。4.3 同样有 `x/y/rotate/scaleX/scaleY/shearX`、`limit/fps/inertia/strength/damping/mass/wind/gravity/mix` 全局 + `*Global`；另外 `scaleYMode`。→ 文档 §7.4「通道 x/y/rotate/scaleX/shearX（每通道 strength、damping）」需改成「每通道值 x/y/rotate/scaleX/shearX + 全局参数 strength/damping/... + 可选 *Global」；`fps` 未进文档数据模型（文档固定 h=1/120、最多 4 步，与 Spine 默认 fps=60 不同，应声明为「自定固定步长、不追求与 Spine 数值一致」并报告 `fps` 的有损）。

### 3.5 Y 翻转不完整 + shear 语义（已确认；对照 Bone.ts）

- 文档 §6.4 只在 bones 一行写「Y 取反、旋转取反」。但需要翻转的至少还包括：region/mesh 附件的 `x,y,rotation,scale…` 与顶点/权重局部坐标、deform 顶点、boundingbox/path/clipping 顶点、动画 `translate/translateX/translateY` 值、全部 rotation 时间轴（rotate/shear 等）、IK/Transform/Path/Physics 的偏移参数。只翻 bones 会让附件与动画错位/反向。
- **建议**（二选一，写进 §6.4）：(A) 数据级全量镜像：写一个 `FlipY` 工具统一处理所有 y、rotation、shear 值与顶点，golden 快照逐项断言；(B) 保留 Spine 坐标系，在根世界变换左乘 `Scale(1,-1)`（或 `FlipY`），只在根/渲染阶段翻转一次；附件/动画/layout 数据保持原值。B 更少错，但需处理 winding（已有 CullNone，无碍）与 s[UV 不变]、`FlipY` 与节点世界矩阵的组合；A 更贴合文档「Y 向下」。**文档现在没写选了哪种、也没写覆盖范围，是导入器最大的正确性风险之一。**
- **shear**：Spine 4.2 `Bone.ts updateWorldTransformWith`：`rx=(rotation+shearX)°, ry=(rotation+90+shearY)°; a=cos(rx)*scaleX; b=cos(ry)*scaleY; c=sin(rx)*scaleX; d=sin(ry)*scaleY`（局部列向量矩阵 [[a,b],[c,d]]，`worldX=a*x+b*y+wx`）。即 shearX 加到 X 轴角、shearY 加到 Y 轴（相对 90°）。文档 §7.2 固定 `L = Scale · Shear · Rotate · Translate`（行向量），**与 Spine 的公式不是同一套**；要兼容 Spine 数据必须：镜像后 shearX/shearY 也取反、并证明/重写 `Shear` 矩阵定义使 `L` 复现上述 a,b,c,d（或改 §7.2 约定）。此外 Inherit 的 `NoRotationOrReflection`/`NoScale` 公式依赖 `skeleton.scaleX/scaleY` 与反射符号（Bone.ts 中 `skeleton.scaleX` 参与除法/判定），文档表里的文字简化（「保留平移与尺度绝对值，必要时翻转符号」）不足以直接编码，需参考实现并数值快照。→ 这部分建议直接转给 runtime-core/verification。

### 3.6 `.skelb` 与 `.skel` 命名

- `.skel` 这个名字在 Spine 生态中通常指**Spine 二进制导出**（官方 binary format 也叫 .skel）。文档把自研 JSON 叫 `.skel`、自研二进制叫 `.skelb`，用户很容易把真实 Spine 二进制 .skel 拖进来。v1 明确「Spine 二进制 .skel 直读不做」；建议加载器/导入器检测 Spine 二进制头（官方二进制 magic 以 `spine` 开头，具体字节未核——未验证）并给出「请从 Spine 导出 JSON」的明确错误，而不是 JSON parse 异常。至少加自检：把非 JSON/ Spine binary 放进 `.skel` 时错误信息可读。
- `.skelb` 设计（STSK+version+string table+flat arrays，小端）是自定义格式，没现有先例可对照；P4 再做可接受。注意 AssetKindRegistry 需把 `.skel` 与 `.skelb` 都映射 Skeleton、`.skatlas`→SkeletonAtlas（§9 计划如此），加载器先读魔数：JSON 以 `{`（或 BOM+`{`）开头，`.skelb` 以 `STSK` 开头。`.skelb` 无 schema/无 golden 在文档中，属 P4 欠定义（可接受，但 P4 验收「往返一致」需要给定 schema 和版本策略）。

### 3.7 导入器项目形态（已确认）

- 仓库全部 6 个 tools 工程都是 `net8.0-windows`（命令输出：ScriptApiDocGen/ConsoleVerify/Scaffold/ScriptPackager/SelfCheck/TilemapEditor），且都引用了引擎项目；`tools/StoneEngine.SpineImport` 若写 `net8.0` 并引用 `StoneEngine.Skeletal`（net8.0-windows）会不兼容。**建议直接 net8.0-windows**，或保持 `net8.0` 且不引用引擎（仅 System.Text.Json，自己定义 DTO）；文档「net8 控制台，零第三方依赖」需注明取舍。
- 没有工具自动进 `StoneEngine.sln`（`grep StoneEngine.Scaffold|TilemapEditor` sln 无命中；只有自己的 sln），所以「把 SpineImport 加进解决方案」若要 CI 构建/测试还需额外接线；§13 的完成标准（两套 sln build）不会自动覆盖导入器 → 需把导入器 fixtures 测试挂进 ConsoleVerify 或单独命令。
- `--spine hero.json --atlas hero.atlas --out ... --out-atlas ... [--copy-textures --texture-dir ...] [--report ...]` 的 CLI 形态可行；`--copy-textures` 要把 PNG 复制到与页名一致的 Content 路径并保证 `AssetCatalog` 可发现；报告要写成功/有损/不支持项（与 §6.4 一致）。

---

## 4. 对文档的最小修订建议（可直接改的条目）

1. §7.8/§8.1：`SkeletonRenderer` 声明补 `, IRenderable<IRenderer>`（若需 YSort 再加 `ITransform2DRenderable`）；构造器明确 `Layer = RenderLayer.Default; Visible = true;`；`GetMatchRendererType()` 返回 `typeof(SkeletalMeshRenderer)`。
2. §9：新增 `src/Engine/StoneEngine.Core/UpdateContracts.cs`、`src/Engine/StoneEngine/AssemblyInfo.cs`、`src/Engine/StoneEngine.Rendering/AssemblyInfo.cs` 三个 IVT 清单（各加 `[assembly: InternalsVisibleTo("StoneEngine.Skeletal")]`）；并确认 StoneEngine.Skeletal 对 Core/Rendering/StoneEngine 的引用齐全。
3. §8.1：把「沿用 SpriteRenderer 收尾」换成「7 参 RenderInfo 显式透传 `input.Camera/ViewMatrix/ProjectionMatrix/FrameIndex` + 上游 `InputTexture`（样板 CanvasRenderer.cs:285-295 / Renderer3D.cs:254-264）；不要用 SpriteRenderer/GridRenderer 的 4/3 参收尾」；把「无相机或图层不应用相机时 View=Identity+视口正交投影」改成「Renderer 自建视口正交；相机存在但 ApplyCameraTransform=false 时忽略 input.ViewMatrix 和 input.ProjectionMatrix（后者含 Zoom）」；补充「全空也 blit + 返回」。
4. §8.1/§8.2：将「同层全部 SkeletonRenderer 进同一批」改为「同层、同 Order、连续且 StencilMode 相同才进同一批；不同 Order 被其他渲染器切开；自定义层默认 Single 需显式 `RegisterCustom(..., RendererProcessMode.Batch)`」；排序键注明 YSort 仅在 `ITransform2DRenderable` 时生效。
5. §8.2.1：在过滤为空的分支也执行 InputTexture blit + 返回有效 RenderInfo（引 ParticleRenderer.cs:59-75）；补「>65535 顶点拆段」「索引相对 vertexOffset 重基」。
6. §8.2.5/§8.4：注明「不实现 IStencilRenderable；由 SkeletalMeshRenderer 在 BatchRender 内按段 using StencilScope；blit 在 scope 之外；scope try/finally 必退」；把「按需提供 stencil 开关的独立小阶段」改为「复用现有 `RenderingSettings.StencilEnabled`（默认 false；RT 已是 Depth24/降级链）；缺的是默认关闭时的告警+像素验收+P3 inverse 不支持声明」；注明 4.3 `inverse` 不支持 & Spine clipping 区间不重叠。
7. §6.1：修正 IK 示例 target 骨（在 bones 加 hand_target 或改 target=root 等）；明确 keyframe 曲线是否支持逐分量（建议拆分量时间轴）或声明有损；明确 sequence 展开规则（mode+用 fps 的帧时长+报告）。
8. §6.2/§6.4：`.skatlas` 支持 4.1+ `bounds/offsets/pma/rotate(0–360)`（或明确不兼容 4.1+ 并让导入器转换）；写明 pma 策略（拒绝/转换/premultiplied 管线）；写明命名规则（3 个资源名+页名唯一）与页面清单类型校验；补 Y 翻转覆盖范围（或选根翻转）与 shear 符号。
9. §6.4：按版本列差异表（4.0/4.1 `transform`、4.2 约束分数组/4.3 `constraints[]`+`slider`，4.2 `physics` 字段清单+`fps`+`*Global`，4.1+ `sequence`）；P4 的 `.skelb` 给 schema/版本字段/魔数大小端说明。
10. §8.3：注明「shader 编译失败默认只警告 → Skeletal 工程设 `StoneEngineShaderCompileFatal=true` 并加运行时 LoadEffect 自检」；注明「无自写 VS 先例，矩阵/通道/混合须像素对拍」。

---

## 5. 建议加入验收的用例（给 verification）

1. 契约自检（无窗口即可）：`typeof(IRenderable<IRenderer>).IsAssignableFrom(typeof(SkeletonRenderer))`、`GetMatchRendererType()==typeof(SkeletalMeshRenderer)`、new SkeletonRenderer 后 `Layer != null` 且 `Visible` 为 true、`IsUnique` 行为（照 ConsoleVerify/Program.cs:7605-7618 N3.11）。
2. 收集/排序：Default 层（Batch）放 2 个 SkeletonRenderer 同 Order + 1 个 Sprite 不同 Order；断言同 Order 骨架进同一次 BatchRender（可在测试渲染器或计数器上验证）、Sprite 前后关系正确；自定义 Single 层验证走 Render 而非 BatchRender；YSortEnabled 层验证骨架不参与（若未实现 ITransform2DRenderable）。
3. 图层链：Default→Foreground 各放骨架；Foreground 有 InputTexture 时断言像素包含 Default；全过滤为空时同场景必须有输入图层画面（回归 ParticleRenderer 的「变黑」）；断言 SkeletonRenderer Order 不同/与 Sprite 交替时，后续批次仍拿到同一相机与（如有视差）`ViewMatrix` 未被重置，`FrameIndex` 保留。
4. 相机：开相机（含 Zoom/Position/视差）与无相机各一组，同位置 Sprite 像素对拍（默认内置层 Batch）；`ApplyCameraTransform=false` 层验证不走相机；`StrictCameraPropagation=true` 下逐段无异常；自建视口正交与 SpriteBatch 无矩阵路径对拍。
5. 状态：一批内多个骨架多页多混合（Normal/Additive/Multiply/Screen）+ 采样器 Point/Linear 切换，之后同层再画 Sprite/Text 验证状态未污染（尤其 Sampler 槽/Blend/Raster/DepthStencil 与 `SpriteBatch` 未悬空）；异常路径 try/finally（可注入/或者代码审查）。
6. 裁剪：`StencilEnabled=false` 时 clipping 只告警一次且按未裁剪绘制（不断言错误像素）；`=true` 时 Write/Test 生效（复用 EditorApp.SelfCheck.cs:1328-1378 方法，改成对骨架 batch 做）；RT 降级到 Depth24 时同样走降级；两骨架相邻 clipping 不互相残留；inverse（4.3）不支持要有报告/告警；直写后备缓冲层（若有）clipping 的行为定义。
7. Shader：`skeletal.fx` 编译成功后 `LoadEffectFromFile` 不抛、`Effect.CurrentTechnique.Passes.Count>0`；故意破坏 fx（或用 `StoneEngineShaderCompileFatal=false` 对照）验证不会「构建绿但运行空」；矩阵/顶点色/UV/直通 alpha 的同位置 Sprite 对拍（含 1px 边缘/半透明/旋转/负缩放/FlipY）。
8. 导入器 golden：4.0/4.1 一份（`transform` + 根级约束）、4.2 一份（`inherit`、physics、`fps`、`*Global`、逐分量曲线）、4.3 一份（`constraints[]`+`type`、`slider` 不支持报项、`inverse` clipping 不支持报项）；对每份快照断言 structures、报告分类计数、`.skatlas`（bounds/offsets/pma/rotate:90|180|270）与命名唯一性；素材从官方开源示例的 JSON 结构派生（不要闭门造车；真实商业素材不入库）。
9. `.skel` 载入器：BOM、未知 `format`/`version` 报错不静默降级、Spine 二进制 `.skel` 的错误提示、`hand_target` 缺失报错可读。
10. 性能：P4 `--bench` 实测；注意 §12 的 0 B/frame（调用 `GC.GetAllocatedBytesForCurrentThread`）、300 骨架 4ms、16KB/实例 与 §8.2 的「禁止每帧 new」配合（当前 `SpriteRenderer.BatchRender` 自身 `.ToList()`/LINQ 每帧分配——**骨架的 BatchRender 不能照抄该风格**，见 SpriteRenderer.cs:175-179,223-224；这是现有代码不满足 0 分配的先例，需在骨架侧避免）。

---

## 6. 未验证项 / 局限

- 未运行任何构建/运行/像素测试；「编译不过」基于 C# 可见性/接口事实，仍需实际 P0 落地后验证。
- 未核实 MonoGame 的 `EffectParameter.SetValue(Matrix)` 转置细节、顶点 `Color` 的 BGRA/RGBA 通道序、`tex2D` 在 mgfxc DirectX_11 是否可用；需实现后对拍。
- 未核实 `GraphicsDevice.PresentationParameters.DepthStencilFormat` 默认值及直画后备缓冲时的 stencil 可用性；未核实 `GraphicsDevice.SetRenderTarget` 后 Viewport 的精确行为（依赖现有代码惯例）。
- 未验证 Spine 4.3 二进制/JSON 全部字段（只核了与文档相关的：继承字段、约束根结构、physics、sequence、skins、attachment 类型、clipping inverse）；4.3 新增 slider/其他字段列为不支持即可，本报告不声称穷尽。
- 未读其他队友报告（只有消息摘要）；跨域结论以本人复核的 file:line 为准，并在 §7 列出来源。

## 7. 跨域协作记录（已发送/待告）

- → lead（已发，2 次）：阶段 5 条发现 + 收尾；本报告路径。
- ← editor-save：资产名冲突、渲染器 IVT（已复核并入 §3.3、§2.1/§0 R3/R8）。→ editor-save：确认三重冲突（+页名=PNG 资产名），建议命名规则见 §3.3；另 `RenderInfo` 丢矩阵的样板问题供其检查反射/序列化无关。
- ← runtime-core：Affine2D→MonoGame Matrix 平移 M31/M32→M41/M42；Shear 语义/继承公式建议（§3.5）；IUpdatableDriver/IVT。→ runtime-core：确认 Affine2D 与 Shader 矩阵转换需 `M31/M32→M41/M42`（Transform.cs:397,454 为 S·R·T、world=local*parent；Camera2D.cs:388 正交；矩阵经 HLSL 上传有转置未验证）；`ITimeScaleAware` 用于节点 TimeScale（Node.cs:831-833、VideoPlayer.cs:686-693）。
- ← diagram：排序键/收集在 Update/仅连续合批/缺 Shader/Sampler 段键/installer 归属；已复核全部一致。→ diagram：无额外异议；补「收集在 Update，见 RenderManager.cs:298-311,1189-1210；BatchRender 在 Draw 1110-1184」。
- ← module-catalog：打包闭包 `.skel/.skatlas` 未列、preflight 漏、IVT。→ module-catalog：确认 + 补「Rendering/AssemblyInfo.cs 也需 IVT；SceneVideoBinder 用 internal node.Components（Node.cs:156）故 StoneEngine/AssemblyInfo.cs 也要」。
- ← risk-decisions：stencil 前提/接线问题；已回：世界 RT 默认 Depth24 已复核；建议 SkeletonRenderer 不实现 IStencilRenderable，clip 全在 BatchRender 内用 StencilScope（前提 blit 在 scope 外、scope try/finally 全退）；`StencilEnabled` 已有（RenderingSettings.cs:83,135）非新阶段；4.3 inverse 不支持；Spine 多 clipper 区间不重叠故单级 Reference 可能够（推断）。
- → verification：§5 的 10 组验收用例（尤其 N3.11 式契约自检、全空 blit、RT 透传、stencil 降级、shader 编译失败、命名唯一性）。

## 8. 关键证据索引（file:line）

**渲染**：RenderableComponent.cs:12,14,17,23-26,30-41,71-80,96-99,102-127；IRenderable.cs:10；IRenderer.cs:17-37；RenderManager.cs:20,104-147,196,298-311,603,617-629,637-641,755-761,820-821,963-969,983-995,1029-1054,1056-1187,1189-1210,1216-1272,1281-1290,1326-1380,1405-1406；RenderInfo.cs:15-19,40-60；IRenderInfo.cs:19-20,29-38；RenderLayer.cs:41,90-130,157-192,230,260,306-308,358-370,459-484；RendererCollection.cs:41-58,68-116；RenderManager.CollectionAPI.cs:21-41；Rendering/AssemblyInfo.cs:11-20；SpriteRenderer.cs:103-108,111-124,165,175-186,189-192,223-224,316-360；GridRenderer.cs:36-37,61-67,70-78,99-114；ParticleRenderer.cs:36-37,59-75,78-98,93,141-148；CanvasRenderer.cs:250-295；Renderer3D.cs:76-77,111-130,142-185,254-264；Light2DRenderer.cs:789-791；Camera2D.cs:370-390,536-540,598-608；ITransform2DRenderable.cs:14-33；Transform.cs:393-398,450-458；StencilScope.cs:15-53；StencilMode.cs:9-22,28-76；IStencilRenderable.cs:7-11；RenderingSettings.cs:82-83,135；RenderTargetDesc.cs:82-84,99-109；GraphicsDeviceCapabilities.cs:109-120；EditorApp.SelfCheck.cs:1177-1245,1328-1378；ParticleSystem.cs:16,163,186；Camera3D.cs:85,214；TileMapRenderer.cs:35,174,552；Text.cs:364；Sprite.cs:50,328,337-344,444-454；PostProcessingPass.cs:13,17；OutputTransformPass.cs:10,14；ILight2D.cs:32；UIDesktop.cs:15,108；ISpriteRenderable.cs:20；ITextRenderable.cs:17；ConsoleVerify/Program.cs:7605-7618；Node.cs:148-156,831-833；VideoPlayer.cs:70,676-680,686-693；SceneVideoBinder.cs:26-71。

**Shader/资源/资产**：Rendering.csproj:3-40；Shaders.props:12,15,22；Shaders.targets:88-102,124-128；ResourceHelper.cs:29-74；EngineGame.Design.cs:156-161；Shader.cs:46-56,199-282,307；text.fx:28-33；EngineModule.Video.cs:30-31,48；ResourceManager.cs:124-153,188-218,269-284；Texture2DLoader.cs:21-52；AssetCatalog.cs:116,153-159,164-180；Video csproj:1-38；UpdateContracts.cs:9-26,50-57,126-131；StoneEngine/AssemblyInfo.cs:21-48；Node.cs:156；JsonLoader.cs:18-28；StateMachineAssetIO.cs:193,234。

**文档**：25-skeletal-animation.md:3,12-17,32-38,54-61,135-177,195-202,214-224,238-251,259,269-299,304-308,315-318,328-342,350-384,392-406,450-462,470-493。

**外部（仅数据，不执行）**：<https://en.esotericsoftware.com/spine-json-format.md>；<https://en.esotericsoftware.com/spine-atlas-format.md>；spine-runtimes 4.0/4.1/4.2/4.3 `spine-ts/spine-core/src/SkeletonJson.ts`（`raw.githubusercontent.com/EsotericSoftware/spine-runtimes/<ver>/...`）；4.2 `TextureAtlas.ts`；4.2 `Bone.ts`；4.3 `ClippingAttachment.inverse`（pub.dev spine_flutter 4.3.6 文档）。
