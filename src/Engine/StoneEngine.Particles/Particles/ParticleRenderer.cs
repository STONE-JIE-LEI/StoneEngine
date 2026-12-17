using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Sprites;
using System;
using System.Collections.Generic;

namespace StoneEngine.Particles
{
    /// <summary>
    /// 粒子合批渲染器：实现 <see cref="IRenderer"/>，把全场景所有 <see cref="ParticleSystem"/> 的存活粒子
    /// 按「加色 / 预乘 Alpha」两种混合分别合批绘制。纹理由 <c>SpriteSortMode.Deferred</c> 在 SpriteBatch 内部自动按纹理合批；
    /// 每粒子只提交一个 Draw 调用，无中间堆分配。由 <see cref="ParticleRendererInstaller"/> 幂等注册进渲染管理器。
    /// </summary>
    public sealed class ParticleRenderer : IRenderer
    {
        private readonly SpriteBatch _spriteBatch;
        private readonly GraphicsDevice _graphicsDevice;

        // 可复用的桶列表：跨帧复用容量，避免每帧分配。
        private readonly List<(ParticleSystem System, ParticleEmitter Emitter)> _additive = new();
        private readonly List<(ParticleSystem System, ParticleEmitter Emitter)> _alpha = new();

        /// <param name="spriteBatch">引擎共享 SpriteBatch。</param>
        public ParticleRenderer(SpriteBatch spriteBatch)
        {
            _spriteBatch = spriteBatch ?? throw new ArgumentNullException(nameof(spriteBatch));
            _graphicsDevice = spriteBatch.GraphicsDevice;
        }

        /// <inheritdoc />
        public bool CanRender(IRenderable<IRenderer> renderable)
            => renderable is ParticleSystem || renderable.GetMatchRendererType() == typeof(ParticleRenderer);

        /// <inheritdoc />
        public IRenderInfo? Render(IRenderable<IRenderer> renderable, GameTime gameTime, IRenderInfo? input)
            => BatchRender(new[] { renderable }, gameTime, input);

        /// <inheritdoc />
        public IRenderInfo? BatchRender(IEnumerable<IRenderable<IRenderer>> renderables, GameTime gameTime, IRenderInfo? input)
        {
            _additive.Clear();
            _alpha.Clear();
            RenderLayer? layer = null;

            // 第一阶段（纯内存）：按 emitter 混合类型分桶
            foreach (var r in renderables)
            {
                if (r is not ParticleSystem sys) continue;
                layer ??= sys.Layer;
                foreach (var em in sys.Emitters)
                {
                    if (em.AliveCount <= 0) continue;
                    var bucket = em.Additive ? _additive : _alpha;
                    bucket.Add((sys, em));
                }
            }

            // ★ 无存活粒子时**不能提前返回**：
            //   RenderGroup 调用 BatchRender 并不读取返回值，链式接力用的是调用方的 renderInfo ——
            //   其 OutputTarget 是本层「刚被 Clear 成清屏色」的离屏纹理。
            //   若在这里 return，本层输出就停留在空纹理上，前面图层（Sprite 等）的内容会被整体抹掉
            //   ⇒ 用户报障的「添加 ParticleSystem 后渲染全黑」正是这条路：
            //   挂上组件 → 场景多了 Foreground 图层组 → 本层无粒子 → 提前返回 → 链式输出为黑。
            //   正确做法：把上一层的输入 blit 到本层输出（保住链），再返回。
            if (_additive.Count == 0 && _alpha.Count == 0)
            {
                if (input?.InputTexture != null)
                {
                    _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SpriteRenderConfiguration.DefaultSamplerState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
                    _spriteBatch.Draw(input.InputTexture, _graphicsDevice.Viewport.Bounds, Color.White);
                    _spriteBatch.End();
                }
                return input;
            }

            // 若上一阶段存在输入纹理，先 blit 为背景（保留链式叠加）
            if (input?.InputTexture != null)
            {
                _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SpriteRenderConfiguration.DefaultSamplerState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
                _spriteBatch.Draw(input.InputTexture, _graphicsDevice.Viewport.Bounds, Color.White);
                _spriteBatch.End();
            }

            // 相机矩阵（图层声明需要相机变换时）
            Matrix? transform = null;
            if (input?.Camera != null && (layer?.ApplyCameraTransform ?? true))
            {
                // ★ 阶段 5-2：读主链下发的 ViewMatrix（视差层已含视差平移）
                transform = input.ViewMatrix;
            }

            FlushBucket(_additive, BlendState.Additive, premultiply: false, transform);
            FlushBucket(_alpha, BlendState.AlphaBlend, premultiply: true, transform);

            var rt = GetCurrentRT();
            return new RenderInfo(_graphicsDevice, rt, rt);
        }

        private void FlushBucket(List<(ParticleSystem System, ParticleEmitter Emitter)> bucket, BlendState blend, bool premultiply, Matrix? transform)
        {
            if (bucket.Count == 0) return;
            _spriteBatch.Begin(SpriteSortMode.Deferred, blend, SpriteRenderConfiguration.DefaultSamplerState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState, effect: null, transformMatrix: transform);
            for (int b = 0; b < bucket.Count; b++)
            {
                DrawEmitter(bucket[b].System, bucket[b].Emitter, premultiply, bucket[b].System.Depth);
            }
            _spriteBatch.End();
        }

        private void DrawEmitter(ParticleSystem system, ParticleEmitter em, bool premultiply, float depth)
        {
            var buf = em.Buffer;
            if (buf == null) return;

            var texture = em.Texture ?? ParticlePresets.GetSoftCircle(_graphicsDevice);
            if (texture == null) return;
            // 发射器默认区域（整张纹理或单区域）；每粒子若带图集随机帧（p.SourceRect）则覆盖它。
            Rectangle emitterSource = em.SourceRect ?? new Rectangle(0, 0, texture.Width, texture.Height);

            // 节点世界缩放/旋转只作用于粒子的尺寸与朝向；位置保持世界模拟坐标
            // （拖动节点/改 Position 不会把已有粒子整体拖走，鼠标拖尾才能留在原地）。
            Vector2 nodeScale = system.NodeWorldScale;
            float nodeRotation = system.NodeWorldRotation;

            int n = em.AliveCount;
            for (int i = 0; i < n; i++)
            {
                Particle p = buf[i];
                Rectangle src = p.SourceRect.Width > 0 && p.SourceRect.Height > 0
                    ? p.SourceRect
                    : emitterSource;
                if (src.Width <= 0 || src.Height <= 0) continue;

                var (drawPos, drawRot, drawSize) = ParticleTransformMath.Apply(
                    p.Position, p.Size, p.Rotation, nodeScale, nodeRotation);

                Vector2 origin = new Vector2(src.Width * 0.5f, src.Height * 0.5f);
                float scale = drawSize / src.Width; // 绝对像素宽 → 相对源宽等比缩放
                Color c = p.Color;
                Color final = premultiply
                    ? new Color(
                        (int)(c.R * c.A / 255f),
                        (int)(c.G * c.A / 255f),
                        (int)(c.B * c.A / 255f),
                        c.A)
                    : c;
                _spriteBatch.Draw(texture, drawPos, src, final, drawRot, origin, scale, SpriteEffects.None, depth);
            }
        }

        private RenderTarget2D? GetCurrentRT()
        {
            var targets = _graphicsDevice.GetRenderTargets();
            return targets != null && targets.Length > 0 ? targets[0].RenderTarget as RenderTarget2D : null;
        }
    }
}