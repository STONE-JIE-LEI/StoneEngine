using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using System.Collections.Generic;
using System;
using System.Linq;
using System.Runtime.CompilerServices;

namespace StoneEngine.Rendering.Sprites
{
    [RequiredRenderer]
    public class SpriteRenderer : IRenderer, IDisposable
    {
        // —— DrawCall 合批：自定义 Shader/Effect 材质指纹（引用相等 + 状态相等）——
        // 把"同材质引用 + 同渲染状态"的自定义着色器 Sprite 分到同一个桶，
        // 共享 1 次 SpriteBatch.Begin / Effect.Pass.Apply / End。
        private readonly struct MaterialBatchKey : IEquatable<MaterialBatchKey>
        {
            public readonly Effect? Effect;
            public readonly Shader.Shader? Shader;
            public readonly BlendState? Blend;
            public readonly SamplerState? Sampler;
            public readonly DepthStencilState? Depth;
            public readonly RasterizerState? Raster;
            public readonly SpriteSortMode SortMode;

            public MaterialBatchKey(Effect? fx, Shader.Shader? sh,
                BlendState? blend, SamplerState? samp, DepthStencilState? depth,
                RasterizerState? raster, SpriteSortMode sm)
            {
                Effect = fx; Shader = sh;
                Blend = blend; Sampler = samp; Depth = depth; Raster = raster; SortMode = sm;
            }

            public bool Equals(MaterialBatchKey other)
                => ReferenceEquals(Effect, other.Effect)
                && ReferenceEquals(Shader, other.Shader)
                && ReferenceEquals(Blend, other.Blend)
                && ReferenceEquals(Sampler, other.Sampler)
                && ReferenceEquals(Depth, other.Depth)
                && ReferenceEquals(Raster, other.Raster)
                && SortMode == other.SortMode;

            public override bool Equals(object? obj) => obj is MaterialBatchKey k && Equals(k);
            public override int GetHashCode()
            {
                static int Mix(int h, object? o) =>
                    (h << 5) - h + (o == null ? 0 : RuntimeHelpers.GetHashCode(o));
                int h = 23;
                h = Mix(h, Effect);
                h = Mix(h, Shader);
                h = Mix(h, Blend);
                h = Mix(h, Sampler);
                h = Mix(h, Depth);
                h = Mix(h, Raster);
                h = (h << 5) - h + SortMode.GetHashCode();
                return h;
            }
        }

        SpriteBatch _spriteBatch;
        GraphicsDevice _graphicsDevice;

        internal SpriteRenderer(SpriteBatch spriteBatch)
        {
            _spriteBatch = spriteBatch;
            _graphicsDevice = spriteBatch.GraphicsDevice;
        }

        public IRenderInfo? Render(ISpriteRenderable renderable, GameTime gameTime, IRenderInfo? input)
        {
            var configuration = renderable.RenderConfiguration;
            var context = new SpriteRenderContext(_spriteBatch);

            // ====== 视锥剔除（摄像机视口外的 Sprite 直接跳过 SubmitRenderCall） ======
            // 先判：这样 cull 路径也不会触发 BeforeSubmitRenderCall 里的 Shader.ApplyAllParameters
            // 等副作用，CPU 省得更干净。
            ICamera2D? cam = input?.Camera;
            int vpW = _graphicsDevice.Viewport.Width;
            int vpH = _graphicsDevice.Viewport.Height;
            bool submitThis = true;
            if (renderable is Sprite sp)
            {
                submitThis = TestSpriteVisible(sp, cam, vpW, vpH);
                if (submitThis) FrustumCulling2D.Stats.AddVisible();
                else FrustumCulling2D.Stats.AddCulled();
            }

            Effect customEffect = null;
            Shader.Shader customShader = null;
            if (renderable is Sprite sprite && sprite.Material != null)
            {
                if (sprite.Material.Shader != null) customShader = sprite.Material.Shader;
                if (sprite.Material.HasCustomEffect) customEffect = sprite.Material.Effect;
            }

            if (submitThis)
            {
                renderable.BeforeSubmitRenderCall(configuration);
            }

            // 如果有输入纹理，先将其绘制为背景（保留之前累积的画面）
            if (input?.InputTexture != null)
            {
                _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SpriteRenderConfiguration.DefaultSamplerState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
                _spriteBatch.Draw(input.InputTexture, _graphicsDevice.Viewport.Bounds, Color.White);
                _spriteBatch.End();
            }

            // 如果图层声明需要相机变换，且相机存在，则获取矩阵
            Matrix? transformMatrix = null;
            if (input?.Camera != null && renderable.Layer.ApplyCameraTransform)
            {
                // ★ 阶段 5-2：一律读主链下发的 ViewMatrix（视差层已含视差平移；相机栈下是**本相机**的视图）。
                //   直接问相机要 GetViewMatrix() 会绕过视差 ⇒ 远景层不滚动。
                transformMatrix = input.ViewMatrix;
            }

            //开启新的 SpriteBatch，应用矩阵，绘制当前图层的精灵
            var blend = configuration.BlendState ?? BlendState.AlphaBlend;
            var sampler = configuration.SamplerState ?? SpriteRenderConfiguration.DefaultSamplerState;
            var depth = configuration.DepthStencilState ?? SpriteRenderConfiguration.EffectiveDepthStencilState;
            var raster = configuration.RasterizerState ?? SpriteRenderConfiguration.EffectiveRasterizerState;
            _spriteBatch.Begin(configuration.SortMode, blend, sampler, depth, raster, customEffect, transformMatrix: transformMatrix);

            // ====== 关键：自定义 Effect / Shader 必须显式 Pass.Apply() ======
            // MonoGame 只对内建 BasicEffect 自动刷新常数 cbuffer；自定义 Effect 若
            // 漏了这一步，会导致 CPU 侧 SetValue 的 uniform 根本没写入 GPU → shader
            // 看起来"完全没生效"。新路径优先用 Shader.ApplyPass（内部有异常诊断）。
            if (submitThis && customShader != null)
            {
                customShader.ApplyPass(Shader.ShaderParameterDefaults.DefaultPassIndex);
            }
            else if (submitThis && customEffect != null)
            {
                EffectTechnique tech = customEffect.CurrentTechnique;
                if (tech != null && tech.Passes.Count > 0)
                {
                    try { tech.Passes[Shader.ShaderParameterDefaults.DefaultPassIndex].Apply(); }
                    catch (Exception ex)
                    {
                        string msgKey = "SpriteRenderer.Render.PassApply." + ex.GetType().Name;
                        if (!_passApplyWarned.Contains(msgKey))
                        {
                            _passApplyWarned.Add(msgKey);
                            Console.WriteLine($"[SpriteRenderer] WARNING: Pass.Apply 失败 -> {ex.GetType().Name}: {ex.Message}");
                        }
                    }
                }
            }

            if (submitThis)
            {
                renderable.SubmitRenderCall(context, gameTime);
            }
            _spriteBatch.End();

            // 获取当前渲染目标（可能为 null 表示屏幕）
            RenderTarget2D currentRT = null;
            var rtArray = _graphicsDevice.GetRenderTargets();
            if (rtArray != null && rtArray.Length > 0)
            {
                currentRT = rtArray[0].RenderTarget as RenderTarget2D;
            }
            return new RenderInfo(_graphicsDevice, input?.InputTexture, currentRT, input?.Camera);
        }

        /// <summary>老路径 Pass.Apply 失败的日志去重。</summary>
        private readonly HashSet<string> _passApplyWarned = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>普通批次的采样器：显式配置（如 Sprite.TextureFilter=Linear）优先，否则跟随全局默认。</summary>
        private static SamplerState ResolveDefaultSampler(ISpriteRenderable item)
            => item.RenderConfiguration.SamplerState ?? SpriteRenderConfiguration.DefaultSamplerState;

        public IRenderInfo? BatchRender(IEnumerable<ISpriteRenderable> renderables, GameTime gameTime, IRenderInfo? input)
        {
            var renderablesList = renderables.ToList();
            var layer = renderablesList.FirstOrDefault()?.Layer;
            var context = new SpriteRenderContext(_spriteBatch);

            if (input?.InputTexture != null)
            {
                _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SpriteRenderConfiguration.DefaultSamplerState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
                _spriteBatch.Draw(input.InputTexture, _graphicsDevice.Viewport.Bounds, Color.White);
                _spriteBatch.End();
            }

            Matrix? transformMatrix = null;
            if (input?.Camera != null && layer != null && layer.ApplyCameraTransform)
            {
                transformMatrix = input.ViewMatrix;   // ★ 阶段 5-2：视差层已含视差平移
            }

            ICamera2D? cam = input?.Camera;
            int vpW = _graphicsDevice.Viewport.Width;
            int vpH = _graphicsDevice.Viewport.Height;
            bool layerApplyCamera = layer?.ApplyCameraTransform ?? true;

            // —— DrawCall 优化：SpriteBatch 合批策略（升级为"按材质指纹分桶合批"）——
            // 原先：
            //   • 普通 Sprite：共享 1 次 Begin/End（MonoGame SpriteBatch Deferred 自动按 Texture 合批）
            //   • 任意带自定义 Shader/Effect 的 Sprite → 单独 Begin/End/Pass.Apply 一套
            // 问题：100 Dummy × 1 个身体 custom Shader（闪红、描边、切受击帧）→ 100 次
            //       Begin/End → 100 次 Pass.Apply → CPU 提交暴涨，MonoGame 每个 End
            //       至少 1 次 DrawIndexedPrimitive。DrawCall 数量接近 O(N)。
            // 新策略：
            //   把带自定义着色器的 Sprite 再按"自定义材质指纹（Effect/Shader 引用 + 渲染状态
            //   八元组）"分桶。指纹相同的项意味着：
            //     ① SpriteBatch.Begin 的 5 个状态完全一致；
            //     ② 绑定到管线的 Effect/Shader 对象完全相同（引用相等，无需判断参数）。
            //   对同桶项目可以共享 1 次 Begin / 1 次 Pass.Apply，然后 N 个
            //   SubmitRenderCall 在 SpriteBatch 内部合并，End 只产生 1 次 GPU 提交。
            //
            //   ⚠️ 为什么"引用相等"就安全？
            //   Shader/Effect 在 MonoGame 里是按对象实例维护 cbuffer 的；BeforeSubmitRenderCall
            //   如果写了 per-sprite 参数会导致桶内下一个 Sprite 读到上一个的参数。但目前
            //   Dummy/Tex2DMaterial 的 per-sprite 参数（闪红 Color、受击帧 SourceRect）都是
            //   走 SpriteBatch.Draw 最后一个 VertexColor + 源矩形顶点属性，由 SpriteBatch
            //   写入 VB，不走 Effect cbuffer，因此"同 Effect 引用 + Pass.Apply 一次"是合法的。
            //   若将来业务使用 per-sprite 的 cbuffer 参数，需要显示拆分桶（提供
            //   ISpriteRenderable.MaterialFingerprint 扩展钩子）。

            Dictionary<MaterialBatchKey, List<(ISpriteRenderable Item, Sprite? Inst)>>? customBuckets = null;
            List<(ISpriteRenderable Item, Sprite? Inst)> defaultBucket = new();

            // —— 第一阶段：视锥剔除 + 分桶（不走任何 Begin/End，纯 CPU 内存操作）——
            int rn = renderablesList.Count;
            for (int i = 0; i < rn; i++)
            {
                var spriteRenderable = renderablesList[i];
                Sprite? spriteInst = spriteRenderable as Sprite;
                bool submitThis;
                if (spriteInst != null)
                {
                    submitThis = TestSpriteVisible(spriteInst, cam, vpW, vpH, layerApplyCamera);
                    if (submitThis) FrustumCulling2D.Stats.AddVisible();
                    else FrustumCulling2D.Stats.AddCulled();
                }
                else submitThis = true;
                if (!submitThis) continue;

                Effect? customEffect = null;
                Shader.Shader? customShader = null;
                if (spriteInst != null && spriteInst.Material != null)
                {
                    if (spriteInst.Material.Shader != null) customShader = spriteInst.Material.Shader;
                    if (spriteInst.Material.HasCustomEffect) customEffect = spriteInst.Material.Effect;
                }

                if (customShader != null || customEffect != null)
                {
                    var cfg = spriteRenderable.RenderConfiguration;
                    var blend = cfg.BlendState ?? BlendState.AlphaBlend;
                    var sampler = cfg.SamplerState ?? SpriteRenderConfiguration.DefaultSamplerState;
                    var depth = cfg.DepthStencilState ?? SpriteRenderConfiguration.EffectiveDepthStencilState;
                    var raster = cfg.RasterizerState ?? SpriteRenderConfiguration.EffectiveRasterizerState;
                    var mode = cfg.SortMode == SpriteSortMode.Deferred ? SpriteSortMode.Immediate : cfg.SortMode;
                    var key = new MaterialBatchKey(customEffect, customShader, blend, sampler, depth, raster, mode);
                    customBuckets ??= new Dictionary<MaterialBatchKey, List<(ISpriteRenderable, Sprite?)>>(capacity: 16);
                    if (!customBuckets.TryGetValue(key, out var lst))
                    {
                        lst = new List<(ISpriteRenderable, Sprite?)>(capacity: 64);
                        customBuckets.Add(key, lst);
                    }
                    lst.Add((spriteRenderable, spriteInst));
                }
                else
                {
                    defaultBucket.Add((spriteRenderable, spriteInst));
                }
            }

            // —— 第二阶段：真正 GPU 提交，严格按 "先默认普通批量，再逐个自定义材质桶"
            //    （普通批量默认 BlendState.NonPremultiplied 与自定义使用 AlphaBlend 的区别不再影响
            //      彼此：自定义桶单独 Begin/End 结束后再回到普通批量不会导致新 RT 切换，
            //      因为这里我们只关心 SpriteBatch 内部状态切换而非 layer 间的 ping-pong）。
            void FlushCustomBucket(MaterialBatchKey k, List<(ISpriteRenderable Item, Sprite? Inst)> items)
            {
                if (items.Count == 0) return;
                // 只取第 0 个 Item 做 BeforeSubmitRenderCall 一次，避免 N 次重复工作。
                // 注意：BeforeSubmitRenderCall 通常做 SourceRect / AnimationFrame 更新，是 per-sprite 的；
                // 因此这里必须**逐个**调用（不要只做一次），否则帧动画在第 1 帧之后永远停在帧 0。
                _spriteBatch.Begin(k.SortMode, k.Blend, k.Sampler, k.Depth, k.Raster, k.Effect, transformMatrix: transformMatrix);
                try
                {
                    // Pass.Apply 1 次 per-bucket（per-sprite cbuffer 不更新才合法；见顶部注释）
                    if (k.Shader != null) k.Shader.ApplyPass(Shader.ShaderParameterDefaults.DefaultPassIndex);
                    else if (k.Effect != null)
                    {
                        EffectTechnique? tech = k.Effect.CurrentTechnique;
                        if (tech != null && tech.Passes.Count > 0)
                        {
                            try { tech.Passes[Shader.ShaderParameterDefaults.DefaultPassIndex].Apply(); }
                            catch (Exception ex)
                            {
                                string msgKey = "SpriteRenderer.BatchRender.CustomBucket.PassApply." + ex.GetType().Name;
                                if (_passApplyWarned.Add(msgKey))
                                    Console.WriteLine($"[SpriteRenderer] WARNING: BatchRender CustomBucket Pass.Apply 失败 -> {ex.GetType().Name}: {ex.Message}");
                            }
                        }
                    }

                    for (int i = 0; i < items.Count; i++)
                    {
                        var (item, _) = items[i];
                        item.BeforeSubmitRenderCall(item.RenderConfiguration);
                        item.SubmitRenderCall(context, gameTime);
                    }
                }
                finally
                {
                    _spriteBatch.End();
                }
            }

            // 普通 Sprite：共享默认 NonPremultiplied AlphaBlend + 无 Effect，SpriteBatch Deferred 模式
            // 将内部按 Texture 再合批一次。采样器按"连续同采样器段"分批：默认段仍用 DefaultSamplerState，
            // 几何节点等显式 Linear 的 Sprite 单独成段；保持原绘制顺序，不改变像素风素材的默认最近邻。
            if (defaultBucket.Count > 0)
            {
                int runStart = 0;
                while (runStart < defaultBucket.Count)
                {
                    SamplerState runSampler = ResolveDefaultSampler(defaultBucket[runStart].Item);
                    int runEnd = runStart + 1;
                    while (runEnd < defaultBucket.Count
                           && ReferenceEquals(ResolveDefaultSampler(defaultBucket[runEnd].Item), runSampler))
                    {
                        runEnd++;
                    }

                    _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.NonPremultiplied, runSampler,
                        StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState,
                        StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState,
                        null, transformMatrix: transformMatrix);
                    for (int i = runStart; i < runEnd; i++)
                    {
                        var (item, _) = defaultBucket[i];
                        item.BeforeSubmitRenderCall(item.RenderConfiguration);
                        item.SubmitRenderCall(context, gameTime);
                    }
                    _spriteBatch.End();
                    runStart = runEnd;
                }
            }

            // 自定义着色器 Sprite：每桶 1 次 Begin/End/Pass.Apply（N 个 Sprite 共用）
            if (customBuckets != null)
            {
                foreach (var kv in customBuckets)
                    FlushCustomBucket(kv.Key, kv.Value);
            }

            RenderTarget2D currentRT = null;
            var rtArray = _graphicsDevice.GetRenderTargets();
            if (rtArray != null && rtArray.Length > 0)
            {
                currentRT = rtArray[0].RenderTarget as RenderTarget2D;
            }
            return new RenderInfo(_graphicsDevice, input?.InputTexture, currentRT, input?.Camera);
        }

        public bool CanRender(IRenderable<IRenderer> renderable)
        {
            if (renderable.GetMatchRendererType() != GetType())
            {
                return false;
            }
            return true;
        }

        IRenderInfo? IRenderer.Render(IRenderable<IRenderer> renderable, GameTime gameTime, IRenderInfo? input)
        {
            return Render((ISpriteRenderable)renderable, gameTime, input);
        }

        IRenderInfo? IRenderer.BatchRender(IEnumerable<IRenderable<IRenderer>> renderables, GameTime gameTime, IRenderInfo? input)
        {
            return BatchRender(renderables.Cast<ISpriteRenderable>(), gameTime, input);
        }

        /// <summary>
        /// 对单个 Sprite 做视锥可见性测试。
        /// </summary>
        private bool TestSpriteVisible(Sprite sprite, ICamera2D? cam, int vpW, int vpH, bool? layerApplyCamera = null)
        {
            RenderLayer? layer = (sprite as IRenderable<IRenderer>)?.Layer;
            bool applyCam = layerApplyCamera ?? layer?.ApplyCameraTransform ?? true;
            float w = sprite.Width;
            float h = sprite.Height;
            if (w <= 0f || h <= 0f) return true; // 无尺寸：保守显示
            return FrustumCulling2D.IsVisibleForSpriteLike(
                worldPos: sprite.WorldPosition,
                drawW: w, drawH: h,
                pivot: sprite.Pivot,
                worldRotationRad: sprite.WorldRotation,
                worldScale: Vector2.One,
                applyCameraTransform: applyCam,
                cam: cam,
                vpW: vpW, vpH: vpH,
                // ★ 阶段 5-2：视差层换到等价世界坐标再判定，否则远景层会被错误剔除
                parallaxFactor: layer?.ParallaxFactor);
        }

        public void Dispose()
        {
            GC.SuppressFinalize(this);
        }
    }
}
