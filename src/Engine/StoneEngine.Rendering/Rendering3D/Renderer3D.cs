using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Components;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Targets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.Rendering.Rendering3D
{
    /// <summary>
    /// <b>通用三维渲染器</b>（原 <c>Camera3DRenderer</c> 泛化更名）：把实现 <see cref="ICamera3D"/>
    /// 的渲染对象插进 <see cref="RenderManager"/> 的图层链（与 <see cref="Sprites.SpriteRenderer"/>/
    /// <see cref="Canvas.CanvasRenderer"/> 同构），实现「独立 3D 场景渲染 + 合成到最终输出画面」，
    /// 且不破坏既有 2D 渲染逻辑。
    /// <para>
    /// ★ 泛化契约：本类<b>不依赖任何具体相机实现</b>——只消费 <see cref="ICamera3D"/>
    /// （视图矩阵 / 投影矩阵 / 合成模式 / 绘制项收集）与通用网格数据 <see cref="Mesh3D"/>、
    /// <see cref="MeshInstance3D"/>；任何自定义相机实现 <see cref="ICamera3D"/> 即可接入。
    /// </para>
    /// <para>
    /// 每个相机的绘制流程（<see cref="RenderOne"/>）：
    /// ① 切到独立 3D RT（Depth24）以<b>场景全局清屏色</b>清色 + 清深度；
    /// ② 3D 状态（<see cref="DepthStencilState.Default"/> + CullCounterClockwise）下用
    ///    <see cref="BasicEffect"/>（透视投影）逐网格实例 <see cref="GraphicsDevice.DrawUserIndexedPrimitives"/>；
    /// ③ 切回链 RT，按 <see cref="ICamera3D.Composite"/> 用 SpriteBatch 把 3D RT 合成进来。
    /// </para>
    /// <para>
    /// ★ 清屏色统一：3D RT 的清除色<b>不再由相机自行设置</b>，而是读取宿主场景的
    /// <c>Scene.EffectiveScreenClearColor</c>（与 <c>EngineGame.Draw</c> / <see cref="RenderManager"/>
    /// 的清屏同源，含子场景链解析）⇒ 3D 背景与场景配置一致，不会出现"相机色覆盖场景色"；
    /// 场景取不到时回退 <c>Color.Black</c>（同引擎既有回退）。
    /// <b>例外</b>：相机 <see cref="ICamera3D.TransparentBackground"/> = true 时改清成
    /// <see cref="Color.Transparent"/>（排到前图层不遮挡下层；合成模式经 <see cref="ResolveComposite"/> 解析）。
    /// </para>
    /// <para>
    /// ★ 铁律遵守：<c>BatchRender</c> 入口先把 <see cref="IRenderInfo.InputTexture"/>（上游图层累积画面）
    /// blit 到当前输出目标——漏掉它会让本图层抹掉之前所有图层的结果（引擎已钉过的坑）。
    /// </para>
    /// <para>
    /// ★ 2D 兼容保障：3D 深度测试只发生在独立 RT 内，2D 侧 <c>DepthStencilState.None</c> 语义不受影响；
    /// 3D 绘制前后 <see cref="GraphicsDevice.DepthStencilState"/> / <see cref="GraphicsDevice.RasterizerState"/>
    /// 严格 try/finally 恢复；合成阶段显式 <c>DepthStencilState.None</c> ⇒ 精灵/文字/UI 均不被 3D 状态污染。
    /// </para>
    /// <para>
    /// 注册：由 <see cref="Rendering3DInstaller"/> 幂等完成（组件 Initialize / OnEnteredSceneOwner 双时机自动触发），
    /// 也可手动 <c>RenderManager.Renderers.Add(...)</c>。
    /// </para>
    /// </summary>
    public sealed class Renderer3D : IRenderer, IDisposable
    {
        private readonly SpriteBatch _spriteBatch;
        private readonly GraphicsDevice _graphicsDevice;

        /// <summary>独立 3D RT（尺寸跟随链 RT / 视口；Depth24 供 3D 深度测试）。</summary>
        private RenderTarget2D? _sceneTarget;
        private int _sceneWidth;
        private int _sceneHeight;

        private BasicEffect? _effect;
        private bool _disposed;

        /// <summary>绘制项缓存（跨帧复用，避免逐帧分配；收集语义为追加 ⇒ 每次收集前 Clear）。</summary>
        private readonly List<MeshInstance3D> _drawCache = new();

        /// <summary>构造渲染器（由 <see cref="Rendering3DInstaller"/> 或宿主手动创建；注入引擎共享 SpriteBatch）。</summary>
        /// <param name="spriteBatch">引擎共享 SpriteBatch。</param>
        public Renderer3D(SpriteBatch spriteBatch)
        {
            _spriteBatch = spriteBatch ?? throw new ArgumentNullException(nameof(spriteBatch));
            _graphicsDevice = spriteBatch.GraphicsDevice;
        }

        /// <inheritdoc/>
        public bool CanRender(IRenderable<IRenderer> renderable)
            => renderable.GetMatchRendererType() == GetType();

        /// <inheritdoc/>
        public IRenderInfo? Render(IRenderable<IRenderer> renderable, GameTime gameTime, IRenderInfo? input = null)
            => BatchRender(new[] { renderable }, gameTime, input);

        /// <summary>
        /// 本次绘制的渲染上下文（阶段 3）：从 input 读取并透传，不再粘滞缓存上一相机。
        /// </summary>
        private StoneEngine.Core.ICamera2D? _currentCamera;
        private Matrix _currentViewMatrix = Matrix.Identity;
        private Matrix _currentProjectionMatrix = Matrix.Identity;
        private int _currentFrameIndex;

        /// <summary>上游输入纹理（透传）。</summary>
        private Texture2D? _upstreamTexture;

        public IRenderInfo? BatchRender(IEnumerable<IRenderable<IRenderer>> renderables, GameTime gameTime, IRenderInfo? input)
        {
            _currentCamera = input?.Camera;
            _currentViewMatrix = input?.ViewMatrix ?? Matrix.Identity;
            _currentProjectionMatrix = input?.ProjectionMatrix ?? Matrix.Identity;
            _currentFrameIndex = input?.FrameIndex ?? 0;
            _upstreamTexture = input?.InputTexture;
            // 快照实现 ICamera3D 的渲染对象（保留 renderable 引用：场景清屏色需从组件解析宿主场景；
            // 快照同时防惰性枚举被多趟使用 —— C# 铁律）
            var list = renderables.Where(r => r is ICamera3D).ToList();
            if (list.Count == 0) return input;

            // 当前链输出目标（null = 直接画屏幕；链 RT 尺寸即 3D RT 目标尺寸）
            var chainTarget = input?.OutputTarget as RenderTarget2D;
            int width = chainTarget?.Width ?? _graphicsDevice.Viewport.Width;
            int height = chainTarget?.Height ?? _graphicsDevice.Viewport.Height;

            // ★ 铁律：先保留上游累积画面（漏此步 = 本图层抹掉之前所有图层）
            if (input?.InputTexture != null)
            {
                _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque,
                    SpriteRenderConfiguration.DefaultSamplerState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
                _spriteBatch.Draw(input.InputTexture, _graphicsDevice.Viewport.Bounds, Color.White);
                _spriteBatch.End();
            }

            EnsureSceneTarget(width, height);

            foreach (var renderable in list)
            {
                var cam = (ICamera3D)renderable;
                if (!cam.Enabled || !cam.Visible) continue;
                RenderOne(renderable, cam, chainTarget, width, height);
            }

            return BuildOutputInfo();
        }

        /// <summary>渲染单个相机的 3D 场景并合成回链 RT。</summary>
        private void RenderOne(IRenderable<IRenderer> renderable, ICamera3D cam,
            RenderTarget2D? chainTarget, int width, int height)
        {
            // ====== ① 独立 3D RT：清色 + 清深度（3D 深度测试只发生在这里） ======
            // 清除色：默认 = 场景全局清屏色；相机启用透明背景时 = 完全透明（前图层不遮挡下层）
            _graphicsDevice.SetRenderTarget(_sceneTarget);
            _graphicsDevice.Clear(ClearOptions.Target | ClearOptions.DepthBuffer,
                ResolveClearColor(renderable, cam), 1f, 0);

            var oldDepth = _graphicsDevice.DepthStencilState;
            var oldRaster = _graphicsDevice.RasterizerState;

            try
            {
                // ★ 3D 状态必须"覆盖整个绘制区间"：写进 try、绘制完再由 finally 还原 ——
                //   早前版本在绘制前就把状态还原了（finally 紧跟设置之后），等于设了个寂寞。
                _graphicsDevice.DepthStencilState = DepthStencilState.Default;
                // CullCounterClockwise = MonoGame/WindowsDX 默认（剔除屏幕逆时针面）⇒ 网格须按
                // "外侧顺时针（CW from outside）"制作（见 Mesh3D 约定；CubeMesh 已遵守）
                _graphicsDevice.RasterizerState = RasterizerState.CullCounterClockwise;

                _effect ??= new BasicEffect(_graphicsDevice);
                _effect.VertexColorEnabled = true;
                _effect.LightingEnabled = false;      // 无灯光 ⇒ 必须关照明，否则顶点色被照成全黑
                _effect.TextureEnabled = false;
                _effect.View = cam.ViewMatrix;
                _effect.Projection = cam.GetProjectionMatrix((float)width / Math.Max(1, height));

                // ② 逐网格实例：世界矩阵 + 实例着色 → 每个 technique pass 都 Apply 后绘制（深度测试在此 RT 内生效）
                _drawCache.Clear();
                cam.CollectDrawItems(_drawCache);
                foreach (var item in _drawCache)
                {
                    var mesh = item.Mesh;
                    if (mesh == null || mesh.VertexCount == 0 || mesh.TriangleCount == 0) continue;
                    _effect.World = item.World;
                    _effect.DiffuseColor = item.Tint.ToVector3();   // 实例着色（与顶点色相乘；White = 原色）
                    foreach (var pass in _effect.CurrentTechnique.Passes)
                    {
                        pass.Apply();
                        _graphicsDevice.DrawUserIndexedPrimitives(
                            PrimitiveType.TriangleList,
                            mesh.Vertices, 0, mesh.VertexCount,
                            mesh.Indices, 0, mesh.TriangleCount);
                    }
                }
            }
            finally
            {
                // 恢复 3D 绘制前的 GPU 状态（2D 管线语义零污染）
                _graphicsDevice.DepthStencilState = oldDepth;
                _graphicsDevice.RasterizerState = oldRaster;
            }

            // ====== ③ 切回链 RT，按解析后的合成模式把 3D RT 混合进来（覆盖式 2D 合成路径） ======
            _graphicsDevice.SetRenderTarget(chainTarget);


            _spriteBatch.Begin(SpriteSortMode.Immediate, BlendFor(ResolveComposite(cam.Composite, cam.TransparentBackground)),
                SpriteRenderConfiguration.DefaultSamplerState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
            _spriteBatch.Draw(_sceneTarget, _graphicsDevice.Viewport.Bounds, Color.White);
            _spriteBatch.End();
        }

        /// <summary>
        /// 解析渲染对象的宿主场景全局清屏色（子场景链解析由 <c>Scene.EffectiveScreenClearColor</c> 完成）。
        /// 取不到场景（未挂载 / 非组件对象）时回退 <see cref="Color.Black"/> —— 与
        /// <c>EngineGame.Draw</c> / <see cref="RenderManager"/> 的清屏回退保持一致。
        /// </summary>
        private static Color ResolveSceneClearColor(IRenderable<IRenderer> renderable)
        {
            if (renderable is Component component)
            {
                var scene = component.MountNode?.OwnerScene;
                if (scene != null) return scene.EffectiveScreenClearColor;
            }
            return Color.Black;
        }

        /// <summary>合成模式 → BlendState（单一映射真源）。</summary>
        private static BlendState BlendFor(Camera3DCompositeMode mode) => mode switch
        {
            Camera3DCompositeMode.AlphaBlend => BlendState.AlphaBlend,
            Camera3DCompositeMode.Additive => BlendState.Additive,
            _ => BlendState.Opaque,
        };

        /// <summary>
        /// 解析本相机的 3D RT 清除色：<see cref="ICamera3D.TransparentBackground"/> = true 时清成
        /// <see cref="Color.Transparent"/>（只画 3D、不画背景 ⇒ 前图层不遮挡下层）；
        /// 否则用场景全局清屏色（<see cref="ResolveSceneClearColor"/>）。
        /// </summary>
        private static Color ResolveClearColor(IRenderable<IRenderer> renderable, ICamera3D cam)
            => cam.TransparentBackground ? Color.Transparent : ResolveSceneClearColor(renderable);

        /// <summary>
        /// <b>合成模式解析（纯函数，单一真源）</b>：透明背景与
        /// <see cref="Camera3DCompositeMode.Opaque"/>（整体覆盖）语义矛盾，该组合自动降级为
        /// <see cref="Camera3DCompositeMode.AlphaBlend"/>（3D RT 的透明区域透出下层）；
        /// 其余情况原样返回 —— <c>AlphaBlend</c> 本就透出下层；<c>Additive</c> 中透明黑贡献为 0
        /// （只把 3D 内容叠加到下层之上），与透明背景兼容。
        /// </summary>
        /// <param name="requested">相机请求的合成模式（<see cref="ICamera3D.Composite"/>）。</param>
        /// <param name="transparentBackground">相机是否启用透明背景（<see cref="ICamera3D.TransparentBackground"/>）。</param>
        /// <returns>实际用于合成的模式（驱动 <see cref="BlendFor"/> 的 BlendState 映射）。</returns>
        public static Camera3DCompositeMode ResolveComposite(Camera3DCompositeMode requested, bool transparentBackground)
            => transparentBackground && requested == Camera3DCompositeMode.Opaque
                ? Camera3DCompositeMode.AlphaBlend
                : requested;

        /// <summary>确保独立 3D RT 尺寸匹配当前链 RT / 视口。</summary>
        private void EnsureSceneTarget(int width, int height)
        {
            if (_sceneTarget != null && _sceneWidth == width && _sceneHeight == height) return;
            _sceneTarget?.Dispose();
            _sceneTarget = RenderTargetFactory.Create(_graphicsDevice, width, height,
                SurfaceFormat.Color, DepthFormat.Depth24, 0, RenderTargetUsage.PreserveContents);
            _sceneWidth = width;
            _sceneHeight = height;
        }

        /// <summary>构造本阶段渲染信息（照抄 <see cref="Canvas.CanvasRenderer"/> 的 RT 探测方式，供图层间链式传递）。</summary>
        private IRenderInfo BuildOutputInfo()
        {
            RenderTarget2D? currentRT = null;
            var rtArray = _graphicsDevice.GetRenderTargets();
            if (rtArray != null && rtArray.Length > 0)
                currentRT = rtArray[0].RenderTarget as RenderTarget2D;
            // 输出必须带走相机与帧序号（同图层后续批次据此决定是否吃相机）
            return new RenderInfo(_graphicsDevice, _upstreamTexture, currentRT, _currentCamera,
                _currentViewMatrix, _currentProjectionMatrix, _currentFrameIndex);
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _sceneTarget?.Dispose();
            _effect?.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
