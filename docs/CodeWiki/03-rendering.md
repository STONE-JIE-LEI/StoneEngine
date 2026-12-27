# 03. 渲染管线

模块：`StoneEngine.Rendering`（Sprite/Text/Canvas/灯光/后处理/DebugDraw/图集/自定义材质与相机栈）。

## 概念：虚拟分辨率 = 实际窗口 + 渲染分辨率（task-20）

- **Player/独立运行**：`EngineGame.AutoVirtualResolution=true`（默认）⇒ `VirtualResolution` 始终同步为**实际窗口/后备缓冲**
  （`SyncVirtualResolutionToBackBuffer`；窗口 resize / 全屏 / 程序化改 BackBuffer 后跟随）。窗口变大 = 看到更多世界
  （1 世界单位=1 像素 @zoom1），UI 设计画布同样跟随窗口；"虚拟分辨率/缓冲区大小/适配模式"不再是配置项。
- **Editor**：构造后 `AutoVirtualResolution=false`，设计分辨率保持为工程初始窗口
  （`PlayWindow.WindowWidth/Height`；`VirtualWidth/Height` 为只读派生）。编辑态自由视口用 `CameraBoundsOverride=视口 RT`。
  F6 期间临时设为 `Stretch` 把工程设计分辨率铺满视口 RT，并清掉相机边界覆盖，使相机取景与 F5 同构；停止预览后恢复工程设置。
  详见 [23-render-resolution.md](23-render-resolution.md) 与 [36-editor-stability-batch-six.md](36-editor-stability-batch-six.md)。
- **渲染分辨率**（新增）：世界层离屏 RT 的内部分辨率，`RenderingSettings.RenderResolutionMode` =
  `Native`（默认，=表面）/ `Scale`（表面×0.25–4.0）/ `FixedHeight`（≥180，宽按表面宽高比自动推导）；
  规则见 `RenderResolutionMath.Compute`。`EngineGame.GetRenderResolutionFor(surface)` / `RenderResolution` 暴露。
  **UI 仍在世界 blit 之后后置叠加、不进入世界 RT、不受渲染分辨率影响**（Player 的 GUI 按 GUI 资产设计尺寸排版、由 Desktop 呈现变换缩放到窗口；见 `23-render-resolution.md`）。
- 渲染器 / 相机均以 `VirtualResolution` 为基准计算；`GameStartConfig.VirtualResolution` 仅作初值，
  `AutoVirtualResolution=true` 时被实际窗口覆盖。

## 主流程（RenderManager）

```
收集当前场景可渲染对象 → 按 RenderLayer 排序分桶 → 双缓冲 RenderTarget ping-pong
→ 后处理链 → blit 到窗口（presentRect）→ 触发 Rendered 事件
```

- `RingBuffer`/双缓冲 RT 链式传递避免闪烁。
- **同层多批次（2026-12-20 修复）**：`RenderGroup` 在同一层的第 2 个批次起会在层内 `GetNextOutputTarget()` ping-pong；`RenderLayerChain` 必须用 **RenderGroup 返回后的当前 target** 与 `finalInfo.OutputTarget` 比较判断“本层是否写了 RT”，不能用进层时捕获的 `outputTarget`。否则 `Default` 层同时有 `SkeletonRenderer` + `SpriteRenderer`（两个批次）时会被误判“未写本层 RT”，每帧误报 `RT 自我采样` 并多切一次缓冲（画面仍会被自动纠正，但日志刷屏）。修复在 `RenderManager.RenderLayerChain`（`wroteOwnTarget` 比较对象）。
- `RenderManager.Rendered`：**在 blit 之后触发**，批视口已是整块后备缓冲（窗口像素空间）
  —— 在此绘制"屏幕空间叠层"时坐标=后备缓冲像素；画"世界空间叠层"要用
  `Camera2D.GetViewToScreenMatrix()`（折叠视口变换），否则窗口≠虚拟分辨率（信箱黑边）
  时几何错位。

## 渲染对象模型

- 大多数可渲染东西是 `Node` + 渲染组件：`Sprite` / `Text` / 灯光组件
  （`PointLight/SpotLight/DirectionalLight/TextureLight`）。
- **例外：画布走"节点即渲染项"**。`CanvasNode : Node, IRenderable<IRenderer>` 自己参与渲染收集，
  画布内容由它绑定的 `Canvas`（绘制表面，**不是组件**）承载；`RenderManager.CollectOrdered`
  先收节点自身、再收其组件，`EffectiveNodeOrder` 同样把节点自身计入叠放次序。
- `RenderableComponent<T>` 泛型在存档序列化时不变 → Save 用非泛型接口
  `IRenderableState` / `IPositionalLight2D`。
- 排序：`RenderLayer`（Background/Environment/UI 等）→ `Order` → `Layer/Depth`；
  `RenderLayer` 是 class 非 enum；`Visible` / `Enabled` 控制是否上屏。

## 引擎相机：Camera2D

- 直接设置 `Position/Zoom/Rotation/Origin`；`PixelSnap` 像素对齐（点采样防抖动）。
- `Bounds` = **VirtualResolution**（Player=实际窗口；Editor=工程初始窗口设计分辨率；编辑器自由视口由 `CameraBoundsOverride` 覆盖为视口 RT）。
- `GetViewMatrix()`：世界 → 设计坐标；`GetViewToScreenMatrix()`：世界 → 窗口像素
  （含信箱偏移），DebugDraw.World 与 `FillPolygon` CPU 预变换复用。
- **矩阵顺序铁律（行向量约定）**：`Vector2.Transform(v, M) == v * M`（行向量，
  左→右依次作用）。世界→窗口正确链 = `viewMatrix * Scale * Translation`
  （先视图 → 再缩放 → 最后平移）。反序会画出对角斜线不贴实体。

## Sprite / Text

- `Sprite.CreateSolid/CreateCircle/FromTexture`；`SpriteSizeMode`（Absolute 等）、
  `PivotPreset`、`SourceRectangle`、`SpriteEffects`；`Anchor` 锚定。
- `Text`：`FontLoader.LoadBuiltinFont(px)`（内置思源黑体 16px，FontResolutionFactor=2）、
  `TextHorizontal/VerAlignment`、`TextEffects`（描边/阴影/发光/渐变）。TextEffects 是
  class 非 enum。

## 2D 灯光与阴影

- `LightRegistry` / `ShadowCasterRegistry`：注册光源与阴影投射者。
- 灯光类型：`PointLight`（点光，半径衰减）、`SpotLight`（聚光）、`DirectionalLight`、
  `TextureLight`（贴图光）；`LightAttenuationType`、`ShadowQuality`、
  `OccluderShadowMode`、`AmbientOcclusionSettings`（环境光遮蔽）。
- `AmbientVirtualLight`（环境光）不参与存档（派生）。
- 法线/自发光烘焙：`NormalBakeRegistry` / `EmissiveBakeRegistry`（`INormalBakeable` /
  `IEmissiveBakeable`）；`Tex2DMaterial` 材质。

## 后处理

- `PostProcessingEffect`（实现 `IPostProcessingEffect`）挂到 `PostProcessingEffectCollection`；
  `PostProcessingQuality` 品质档。Shader 参数走 `ShaderParameterDefaults`。

## 精灵图集 / 资源

- `Atlas` / `AtlasRegion`：图集与区域；`TextureResolver` 运行时替换纹理
  （程序化图集演示：Tilemap 压力场景用运行时 PNG 落盘 + resolver 双保险）。

## DebugDraw（替换手写 Begin/End 样板）

```csharp
using var g = DebugDraw.World(sb, camera);   // 自动 sb.Begin(transformMatrix: 世界→屏幕)
g.DrawLine(posA, posB, Color.Yellow, 1.5f);  // 坐标即世界空间
// 或 DebugDraw.Screen(sb) 做屏幕空间准星/角落文本
```

- 支持线/折线/矩形/圆/弧/椭圆/多边形/曲线与文本（`DrawString(IFont,...)`）。
- `World` 必须用 `GetViewToScreenMatrix()`（见上文"坐标对齐"），`FillPolygon` 内部
  CPU 预变换顶点（上游 BasicEffect 三角形路径不读批级矩阵）。

## 帧调试

- `FrustumCulling2D` + `FrustumCullingOptions/Stats`：2D 视锥剔除。
- HUD 常见：`Sprite.CreateSolid` + `Text` 挂 `RenderLayer.UI` + `Order 900+`。

渲染相关回归见 `tools/StoneEngine.ConsoleVerify` 的无头断言、编辑器视口自检与 `Scaffold verify-shaders`；
当前检出不含历史 `templates/` 示例工程，创建项目统一走编辑器「新建项目」向导。
## 叠放次序（节点树顺序 = 渲染的次序，★ 2026-10-11）

**问题**：`RenderableComponent<T>.Order` 默认全是 0，渲染排序在 (Layer.Order, Order, 渲染器类型) 全相等时
用**对象引用哈希**兜底（`RuntimeHelpers.GetHashCode`）——排序确实确定了，但"谁盖谁"对人毫无意义，
编辑器里也无法用层级面板调整。

**现在**：
- **数值越大越靠前**（覆盖在上面），与 `RenderableComponent<T>.Order` 同向；
- 引擎收集可渲染对象时按**节点树前序**遍历：父先于子；同一节点的组件按组件顺序；**兄弟按 (可渲染次序, 原下标) 升序递归**
  ⇒ 收集序号即叠放次序，排序比较器的第 4 键改用它（不再是对象哈希）。
  于是"同层同类型 Order 相等"的常见情形，谁盖谁完全由**节点树顺序**决定，可复现、可预期；
- **子树待在父节点的槽位内**：靠后的兄弟（及其整棵子树）画在前面，子节点不会盖过父节点更靠前的兄弟；
  `<c>NodeOrdering.ComparePaths</c>` 保留这套层级路径语义（渲染/层级面板/拖放规整仍使用）；
  **编辑器视口选择自 2026-12-27 起按「图层 → 对象 Order」排序，与层级面板顺序无关**（见
  [40-editor-selection-order-penetration.md](40-editor-selection-order-penetration.md)），不再调用 `ComparePaths`；
- 编辑器：**新节点自动拿"同级最大 + 1"**（越晚添加越靠前）；层级面板右键可「前移/后移/置于最前/置于最后」，
  移动后同层「排序」规整成 `0..n-1`（列表越靠下越靠前，面板顺序就是次序值的唯一事实来源）。
