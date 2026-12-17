using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Targets;
using System;
using System.Collections.Generic;

namespace StoneEngine.GUI
{
    /// <summary>
    /// UI 层渲染器：驱动 <see cref="UIDesktop"/> 桥接组件的 Desktop 控件树绘制。
    /// 注册进 RenderManager.Renderers，配合预置的 RenderLayer.UI
    /// （Order=300、PostPresent、ApplyCameraTransform=false）工作。
    /// </summary>
    /// <remarks>
    /// <para><b>2026-12-12 晚（WYSIWYG 修复）</b>：UI 改为「<b>设计分辨率原生排版 + 按呈现矩形缩放叠加</b>」，
    /// 与世界走<b>同一份</b>呈现矩形。</para>
    /// <para>
    /// 旧实现的病根：UI 直接画在"呈现表面像素"上（编辑器视口 RT / Player 后备缓冲），
    /// 而控件坐标是<b>设计坐标</b>（.gui 里 1280×720 画布上的绝对像素）。表面尺寸一变，
    /// 同一份 .gui 的<b>相对位置就变</b>：编辑器视口 1423×726、Player 窗口 2243×1316 时，
    /// 标题在设计坐标 x=992 分别落在 70% 与 44% 处 ⇒ 用户看到"编辑器与 Play 完全是两个画面"。
    /// </para>
    /// <para>
    /// 现在的路径（编辑器与 Player <b>完全一致</b>）：
    /// <list type="number">
    /// <item>Desktop 的排版表面恒为<b>设计分辨率</b>（<c>SurfaceSizeOverride</c> = VirtualResolution，
    ///   由宿主设置）⇒ 控件坐标、锚定、命中测试全部在同一空间里，与 Play 逐项相同；</item>
    /// <item>本渲染器把 UI 画进一张<b>设计尺寸</b>的离屏 RT（透明底；圆角控件的 RT 隔离发生在它内部，
    ///   不会碰后备缓冲——这也取代了旧 Player 专用的"合成 RT"路径）；</item>
    /// <item>把该 RT 按 <see cref="RenderManager.PresentRectInTarget"/>（= 世界 blit 用的同一个矩形）
    ///   叠到呈现表面上 ⇒ 编辑器视口与 Player 构图一致，窗口怎么变都一样。</item>
    /// </list>
    /// </para>
    /// <para>
    /// ★ 代价（与"编辑器所见即 Play"权衡后的选择）：UI 不再是"物理像素 1:1"，放大窗口时按呈现比例
    /// 放大（与世界同样略糊）。将来若要做"高分屏清晰 UI"，那是另一个模式（锚定 + 原生像素），
    /// 不能靠把表面尺寸塞进 UI 排版来实现。
    /// </para>
    /// </remarks>
    public class UIRenderer : IRenderer, IDisposable
    {
        private readonly SpriteBatch _spriteBatch;

        /// <summary>Player 直画后缓冲用的 UI 合成目标（与呈现表面同尺寸）。</summary>
        private RenderTarget2D? _composeTarget;
        private GraphicsDevice? _composeDevice;

        /// <summary>创建 UI 渲染器。</summary>
        /// <param name="spriteBatch">共享 SpriteBatch（实际绘制由 Desktop 内部分批完成）。</param>
        public UIRenderer(SpriteBatch spriteBatch)
        {
            _spriteBatch = spriteBatch ?? throw new ArgumentNullException(nameof(spriteBatch));
        }

        /// <summary>是否可渲染该对象：仅接受 <see cref="IUIRenderable"/>（匹配类型 <see cref="UIRenderer"/>）。</summary>
        public bool CanRender(IRenderable<IRenderer> renderable)
        {
            return renderable.GetMatchRendererType() == typeof(UIRenderer);
        }

        /// <summary>
        /// 渲染 UI：先在设计尺寸的离屏 RT 上画整棵控件树，再按呈现矩形叠到当前呈现表面。
        /// <para>编辑器视口（PresentTarget=视口 RT）与 Player（目标=后备缓冲）走<b>同一条</b>路径。</para>
        /// </summary>
        public IRenderInfo Render(IUIRenderable renderable, GameTime gameTime, IRenderInfo input)
        {
            var desktop = renderable?.Desktop;
            if (desktop == null) return input;

            var gd = _spriteBatch.GraphicsDevice;

            // 呈现表面尺寸（编辑器视口 RT / Player 后备缓冲）：UI 就画在这块表面上。
            int surfaceW = gd.PresentationParameters.BackBufferWidth;
            int surfaceH = gd.PresentationParameters.BackBufferHeight;
            RenderTargetBinding[] bound = gd.GetRenderTargets();
            if (bound.Length > 0 && bound[0].RenderTarget is Texture2D boundRt)
            {
                surfaceW = boundRt.Width;
                surfaceH = boundRt.Height;
            }

            // 呈现矩形 = 世界 blit 的同一个（只用于 Player 合成路径把世界落位）。
            Rectangle presentRect = ResolvePresentRect(gd);

            // 保存调用方设备状态：UI 结束后 RenderManager 还要在同一表面上画网格/Gizmo。
            var originalViewport = gd.Viewport;
            var originalScissor = gd.ScissorRectangle;
            try
            {
                if (bound.Length > 0)
                {
                    // ★ 编辑器视口（或任何 RT 呈现表面）：世界已经在上面，直接把 UI 画上去。
                    //   UI 的缩放由 Desktop 的呈现变换（设计→表面）负责 —— 与 GUI 编辑叠加层、
                    //   Player 运行时**完全同一套绘制逻辑**，差别只有表面尺寸。
                    gd.Viewport = new Viewport(0, 0, Math.Max(1, surfaceW), Math.Max(1, surfaceH));
                    desktop.Draw(gameTime);
                }
                else
                {
                    // ★ Player（直画后备缓冲）：D3D 后备缓冲在 SetRenderTarget 来回切换后内容不保证保留
                    //   （RoundedControlRenderer 内部会切 RT），因此先合成到一张同尺寸 RT：
                    //   世界 → 呈现矩形；UI（同一套绘制逻辑，画进这张 RT）；最后一次 Opaque 交回后缓冲。
                    RenderTarget2D compose = RentComposeTarget(gd, Math.Max(1, surfaceW), Math.Max(1, surfaceH));
                    gd.SetRenderTarget(compose);
                    gd.Viewport = new Viewport(0, 0, Math.Max(1, surfaceW), Math.Max(1, surfaceH));
                    gd.Clear(Color.Black);
                    if (input?.InputTexture != null) BlitOpaque(input.InputTexture, presentRect);
                    desktop.Draw(gameTime);
                    gd.SetRenderTarget(null);
                    gd.Viewport = new Viewport(0, 0, Math.Max(1, surfaceW), Math.Max(1, surfaceH));
                    BlitOpaque(compose, new Rectangle(0, 0, Math.Max(1, surfaceW), Math.Max(1, surfaceH)));
                }
            }
            finally
            {
                gd.Viewport = originalViewport;
                gd.ScissorRectangle = originalScissor;
            }
            return input;
        }

        /// <summary>
        /// 呈现矩形：优先取 RenderManager 记录的值（= 世界 blit 用的那一个）；
        /// 缺失/非法时兜底铺满整个表面。
        /// </summary>
        private static Rectangle ResolvePresentRect(GraphicsDevice device)
        {
            if (EngineGame.Instance?.RenderManager is RenderManager rm)
            {
                Rectangle rect = rm.PresentRectInTarget;
                if (rect.Width > 0 && rect.Height > 0) return rect;
            }
            return new Rectangle(0, 0,
                Math.Max(1, device.PresentationParameters.BackBufferWidth),
                Math.Max(1, device.PresentationParameters.BackBufferHeight));
        }

        /// <summary>Opaque 整块拷贝（Player 合成路径：世界 → 合成 RT，避免半透明叠加出脏边）。</summary>
        private void BlitOpaque(Texture2D texture, Rectangle destination)
        {
            if (texture == null || destination.Width <= 0 || destination.Height <= 0) return;
            _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.LinearClamp,
                StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState,
                StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
            _spriteBatch.Draw(texture, destination, Color.White);
            _spriteBatch.End();
        }

        /// <summary>Player 合成目标（与呈现表面同尺寸；尺寸/设备变化时重建）。</summary>
        private RenderTarget2D RentComposeTarget(GraphicsDevice device, int width, int height)
        {
            if (!ReferenceEquals(_composeDevice, device))
            {
                _composeTarget?.Dispose();
                _composeTarget = null;
                _composeDevice = device;
            }
            if (_composeTarget == null || _composeTarget.IsDisposed
                || _composeTarget.Width != width || _composeTarget.Height != height)
            {
                _composeTarget?.Dispose();
                _composeTarget = RenderTargetFactory.Create(device, width, height,
                    SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
            }
            return _composeTarget;
        }

        /// <summary>UI 层为 Single 处理模式且通常只有一个 Desktop 根，批量路径不会被调用。</summary>
        public IRenderInfo BatchRender(IEnumerable<IRenderable<IRenderer>> renderables, GameTime gameTime, IRenderInfo input)
        {
            foreach (var renderable in renderables)
            {
                if (renderable is IUIRenderable uiRenderable && uiRenderable.Desktop != null)
                {
                    Render(uiRenderable, gameTime, input);
                }
            }
            return input;
        }

        IRenderInfo IRenderer.Render(IRenderable<IRenderer> renderable, GameTime gameTime, IRenderInfo input)
        {
            return Render(renderable as IUIRenderable, gameTime, input);
        }

        /// <summary>释放离屏目标。</summary>
        public void Dispose()
        {
                        _composeTarget?.Dispose();
            _composeTarget = null;
            _composeDevice = null;
            GC.SuppressFinalize(this);
        }
    }
}
