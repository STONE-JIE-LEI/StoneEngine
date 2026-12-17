using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Sprites;
using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.Tilemap
{
    /// <summary>
    /// 通用网格渲染器（对标 SpriteRenderer）。
    /// 实现 <see cref="IRenderer"/>，把全场景所有 <see cref="TileMapRenderer"/> 的可见瓦片
    /// 在一次 <see cref="SpriteBatch"/> Begin/End 内合批绘制。
    /// 纹理由 <see cref="SpriteSortMode.Deferred"/> 在 SpriteBatch 内部按纹理合批，
    /// 所以一次 Begin/End 内即使混合多 tileset 也只产生「每 distinct tileset 纹理一次」的 GPU 提交。
    /// 由 <see cref="GridRendererInstaller"/> 幂等注册进渲染管理器。
    /// </summary>
    [RequiredRenderer]
    public sealed class GridRenderer : IRenderer
    {
        private readonly SpriteBatch _spriteBatch;
        private readonly GraphicsDevice _graphicsDevice;

        /// <summary>构造渲染器。</summary>
        /// <param name="spriteBatch">引擎共享 SpriteBatch。</param>
        public GridRenderer(SpriteBatch spriteBatch)
        {
            _spriteBatch = spriteBatch ?? throw new ArgumentNullException(nameof(spriteBatch));
            _graphicsDevice = spriteBatch.GraphicsDevice;
        }

        /// <summary>能否渲染指定对象（按匹配渲染器类型）。</summary>
        /// <param name="renderable">候选可渲染对象。</param>
        /// <returns>类型匹配返回 true。</returns>
        public bool CanRender(IRenderable<IRenderer> renderable)
            => renderable.GetMatchRendererType() == GetType();

        /// <summary>渲染单个网格（单对象走批量路径）。</summary>
        /// <param name="renderable">可渲染对象。</param>
        /// <param name="gameTime">当前帧游戏时间。</param>
        /// <param name="input">上一阶段渲染信息。</param>
        /// <returns>本阶段渲染信息。</returns>
        public IRenderInfo? Render(IRenderable<IRenderer> renderable, GameTime gameTime, IRenderInfo? input)
            => BatchRender(new[] { renderable }, gameTime, input);

        /// <summary>
        /// 批量渲染：输入纹理先 blit → 取相机 viewMatrix → 一次 Begin(Deferred) →
        /// 逐个 TileMapRenderer.SubmitRenderCall → End → 返回当前 RT。
        /// </summary>
        /// <param name="renderables">可渲染对象集合。</param>
        /// <param name="gameTime">当前帧游戏时间。</param>
        /// <param name="input">上一阶段渲染信息。</param>
        /// <returns>本阶段渲染信息。</returns>
        public IRenderInfo? BatchRender(IEnumerable<IRenderable<IRenderer>> renderables, GameTime gameTime, IRenderInfo? input)
        {
            var list = renderables.ToList();
            if (list.Count == 0) return input;

            // 1) 输入纹理先 blit（对标 SpriteRenderer：保留前一图层累积画面）
            if (input?.InputTexture != null)
            {
                _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque,
                    SpriteRenderConfiguration.DefaultSamplerState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
                _spriteBatch.Draw(input.InputTexture, _graphicsDevice.Viewport.Bounds, Color.White);
                _spriteBatch.End();
            }

            // 2) 相机 viewMatrix（图层 ApplyCameraTransform 控制是否应用）
            RenderLayer? layer = null;
            Matrix? transformMatrix = null;
            for (int i = 0; i < list.Count; i++)
            {
                var l = list[i].Layer;
                if (l != null) { layer = l; break; }
            }
            if (input?.Camera != null && (layer?.ApplyCameraTransform ?? true))
                transformMatrix = input.ViewMatrix;   // ★ 阶段 5-2：视差层已含视差平移（别直接问相机要）

            int vpW = _graphicsDevice.Viewport.Width;
            int vpH = _graphicsDevice.Viewport.Height;
            var ctx = new GridRenderContext(_spriteBatch, input?.Camera, vpW, vpH);

            // 3) 使用第一个 TileMapRenderer 的配置 → 一次 Begin
            var first = list.OfType<TileMapRenderer>().FirstOrDefault();
            var cfg = first?.RenderConfiguration ?? new TileMapRenderConfiguration();
            var blend = cfg.BlendState ?? BlendState.AlphaBlend;
            var sampler = cfg.SamplerState ?? SpriteRenderConfiguration.DefaultSamplerState;
            // 同 RasterizerState：配置默认就是 DepthStencilState.None（静态单例），
            // 直接 ?? 会绕过模板统一入口；只有显式自定义状态才保留。
            var depth = cfg.DepthStencilState == DepthStencilState.None || cfg.DepthStencilState == null
                ? SpriteRenderConfiguration.EffectiveDepthStencilState
                : cfg.DepthStencilState;
            // TileMapRenderConfiguration 默认就把 RasterizerState 设成 CullNone（静态单例），
            // 直接 ?? 会绕过 Scissor 的统一入口；只有显式自定义状态才保留原值。
            var raster = cfg.RasterizerState == RasterizerState.CullNone || cfg.RasterizerState == null
                ? SpriteRenderConfiguration.EffectiveRasterizerState
                : cfg.RasterizerState;
            _spriteBatch.Begin(cfg.SortMode, blend, sampler, depth, raster, null, transformMatrix);
            try
            {
                for (int i = 0; i < list.Count; i++)
                {
                    if (list[i] is TileMapRenderer gr)
                        gr.SubmitRenderCall(ctx, gameTime);
                }
            }
            finally { _spriteBatch.End(); }

            // 4) 返回当前 RT（对标 SpriteRenderer：currentRT 可能为 null，RenderInfo 内部容忍）
            RenderTarget2D? currentRT = null;
            var rtArray = _graphicsDevice.GetRenderTargets();
            if (rtArray != null && rtArray.Length > 0) currentRT = rtArray[0].RenderTarget as RenderTarget2D;
            return new RenderInfo(_graphicsDevice, currentRT!, currentRT!);
        }
    }
}
