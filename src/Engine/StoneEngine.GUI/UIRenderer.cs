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
    /// （Order=300、编辑器视口化时合成进 PresentTarget、ApplyCameraTransform=false）工作。
    /// </summary>
    /// <remarks>
    /// 渲染路径说明：
    /// - <b>编辑器视口</b>（RenderManager 已把图层写进视口 RT）：本层直接画在当前 RT 上，
    ///   进入前先把已合成的场景 blit 进来，避免 UI 批次把场景覆盖掉；
    /// - <b>独立运行 Player</b>（目标是后备缓冲）：UI <b>先合成到自己的一张全尺寸 RT</b>，
    ///   最后一次性 Opaque 交回后缓冲。这与编辑器"UI 永远在 RT 上合成"的语义一致，
    ///   也是圆角控件（<see cref="RoundedControlRenderer"/> 会切 RenderTarget 做隔离+遮罩）
    ///   能正常工作的前提——D3D 后备缓冲在 SetRenderTarget 来回切换后内容不保证保留，
    ///   直接在它上面画圆角控件会把整屏清黑（用户报障的"F5 运行只有窗口控件、其余全黑"）；
    /// - 批次管理（Begin/End、AlphaBlend、Scissor 裁剪、设计分辨率矩阵）保留在 Desktop 与
    ///   各容器控件内部，本渲染器不额外开启 SpriteBatch，避免嵌套批次；
    /// - 防御性把 Viewport 校正为全屏 BackBuffer：RenderManager 内部 SetRenderTarget 会重置
    ///   Viewport，个别情况下 EngineGame 设置的 LetterBox 视口可能残留，而 UI 的
    ///   ScissorRectangle/设计分辨率矩阵均以全屏 BackBuffer 为基准。
    /// </remarks>
    public class UIRenderer : IRenderer, IDisposable
    {
        private readonly SpriteBatch _spriteBatch;

        /// <summary>Player 直画路径用的 UI 合成目标（与后缓冲同尺寸；尺寸变化时重建）。</summary>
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

        /// <summary>渲染 UI 桌面：校正全屏视口后调用 <see cref="Desktop.Draw"/>。</summary>
        public IRenderInfo Render(IUIRenderable renderable, GameTime gameTime, IRenderInfo input)
        {
            var desktop = renderable?.Desktop;
            if (desktop == null) return input;

            var graphicsDevice = _spriteBatch.GraphicsDevice;
            PresentationParameters pp = graphicsDevice.PresentationParameters;

            // 保存调用方的设备状态：编辑器视口化时 PresentTarget 是视口 RT，
            // UI 层结束后 RenderManager.Rendered 还要在同一 RT 上画网格/Gizmo。
            // 如果这里只把 Viewport 改成全屏而不恢复，后续叠加层就会画到错误区域
            // （表现为“只要场景里有 UIDesktop，所有 Gizmo 都不见了”）。
            var originalViewport = graphicsDevice.Viewport;
            var originalScissor = graphicsDevice.ScissorRectangle;
            try
            {
                // 目标是后缓冲 ⇒ 走"先合成到 RT、再整体交回"的路径（与编辑器语义一致）。
                bool renderingToTarget = graphicsDevice.GetRenderTargets().Length > 0;
                if (!renderingToTarget)
                {
                    RenderThroughComposeTarget(graphicsDevice, pp, desktop, input, gameTime);
                    return input;
                }

                // 视口化时 UI 图层会被 RenderManager 写入离屏 RT；UIRenderer 不像其它
                // 图层渲染器那样消费 InputTexture，因此先把已合成的场景 blit 到输出 RT，
                // 再叠加 Desktop，避免 UI 层清屏后把场景整个覆盖掉。
                if (input?.InputTexture != null && input.OutputTarget != null)
                {
                    Blit(input.InputTexture,
                        new Rectangle(0, 0, input.OutputTarget.Width, input.OutputTarget.Height));
                }

                desktop.Draw(gameTime);
            }
            finally
            {
                graphicsDevice.Viewport = originalViewport;
                graphicsDevice.ScissorRectangle = originalScissor;
            }
            return input;
        }

        /// <summary>
        /// Player 直画路径：把"已合成的场景 + 整棵 UI"画进一张与后缓冲同尺寸的 RT，
        /// 最后一次性 Opaque 交回后缓冲。这样 UI 内部的圆角 RT 隔离不会碰到后缓冲。
        /// </summary>
        private void RenderThroughComposeTarget(GraphicsDevice device, PresentationParameters pp,
            Desktop desktop, IRenderInfo input, GameTime gameTime)
        {
            int width = Math.Max(1, pp.BackBufferWidth);
            int height = Math.Max(1, pp.BackBufferHeight);
            RenderTarget2D target = RentComposeTarget(device, width, height);

            device.SetRenderTarget(target);
            device.Viewport = new Viewport(0, 0, width, height);
            device.Clear(Color.Black);

            // 前层画面按 RenderManager 算出的信箱/适配矩形落位（与直画后缓冲时的位置一致）。
            if (input?.InputTexture != null)
            {
                Blit(input.InputTexture, ResolvePresentRect(device, width, height));
            }

            desktop.Draw(gameTime);

            device.SetRenderTarget(null);
            device.Viewport = new Viewport(0, 0, width, height);
            Blit(target, new Rectangle(0, 0, width, height));
        }

        /// <summary>前层画面在后缓冲里的落位矩形：优先取 RenderManager 记录，缺失/非法时铺满。</summary>
        private static Rectangle ResolvePresentRect(GraphicsDevice device, int width, int height)
        {
            if (EngineGame.Instance?.RenderManager is RenderManager rm)
            {
                Rectangle rect = rm.PresentRectInTarget;
                if (rect.Width > 0 && rect.Height > 0) return rect;
            }
            return new Rectangle(0, 0, width, height);
        }

        /// <summary>Opaque 整块拷贝（不做混合，避免半透明 RT 与后缓冲叠加出脏边）。</summary>
        private void Blit(Texture2D texture, Rectangle destination)
        {
            if (texture == null || destination.Width <= 0 || destination.Height <= 0) return;
            _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque,
                SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
            _spriteBatch.Draw(texture, destination, Color.White);
            _spriteBatch.End();
        }

        /// <summary>懒重建 UI 合成目标：设备变化 / 尺寸变化才 Dispose 重建（防泄漏）。</summary>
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

        /// <summary>释放合成目标。</summary>
        public void Dispose()
        {
            _composeTarget?.Dispose();
            _composeTarget = null;
            _composeDevice = null;
            GC.SuppressFinalize(this);
        }
    }
}
