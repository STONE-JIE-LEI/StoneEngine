using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using StoneEngine.Rendering.Shader;
using StoneEngine.Rendering.Targets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.Rendering.Text
{
    /// <summary>
    /// 文本渲染器：负责把 <see cref="ITextRenderable"/> 提交到 SpriteBatch。
    /// </summary>
    /// <remarks>
    /// 设计上与 <see cref="Sprites.SpriteRenderer"/> 平行：
    /// <list type="bullet">
    /// <item>支持 RenderManager 的 Single / Batch 两种 <see cref="RendererProcessMode"/>。</item>
    /// <item>Single 模式：每次 Begin/End 单独绘制一个 Text，使用其 RenderConfiguration 中的状态。</item>
    /// <item>Batch 模式：普通文本共享一次 Begin/End 批量绘制，带效果的文本自动分流。</item>
    /// <item>每帧 Begin 之前调用 <see cref="ITextRenderable.BeforeSubmitRenderCall"/> 让组件刷新状态，
    ///   End 之前由组件自行调用 <see cref="TextRenderContext.DrawString"/> 提交绘制。</item>
    /// </list>
    ///
    /// ====== 渲染管线：内置基础着色器 + 用户自定义着色器（1 + N 叠加）======
    /// 文本渲染结果 = 引擎内置文本基础着色器（保证基础渲染，不可移除/不可覆盖）
    ///             ⊕ 用户自定义着色器（可选，决定文本的基础外观）。
    /// 三条路径：
    /// <list type="number">
    /// <item><b>默认路径（无任何效果）</b>：Effect = null 的普通 SpriteBatch 管线，
    ///   保持批量合批性能。逻辑上内置着色器等价于"恒等"参与，物理上跳过（优化）。</item>
    /// <item><b>内置效果路径（1 + 0）</b>：启用描边/阴影/发光任一项时，绑定内置文本
    ///   基础着色器（text.mgfxo），直接采样字体图集计算效果。</item>
    /// <item><b>叠加路径（1 + 1）</b>：Text.Material 配置了自定义 Shader/Effect 时，
    ///   第一遍用自定义着色器把文本渲染到中间 RenderTarget；第二遍用内置基础着色器
    ///   以该 RT 为输入合成（描边/阴影/发光基于 RT 的 alpha 计算）。用户着色器决定
    ///   文本长什么样，但无法关掉内置基础效果。</item>
    /// </list>
    /// 注意：绑定任何 Effect 时 SpriteBatch 强制 Immediate 模式（自定义 Effect 的
    /// Pass.Apply 时机要求），因此无效果的普通文本仍走合批路径以保证性能。
    /// </remarks>
    [RequiredRenderer]
    public class TextRenderer : IRenderer, IDisposable
    {
        private readonly SpriteBatch _spriteBatch;
        private readonly GraphicsDevice _graphicsDevice;

        // —— 内置文本基础着色器（懒加载，进程内由本渲染器实例持有）——
        private Effect _builtinTextEffect;
        private RenderTarget2D _stackRT;   // 1+1 叠加路径的中间 RenderTarget（视口尺寸，懒创建）

        // 老路径 Pass.Apply 失败的日志去重（与 SpriteRenderer 一致）
        private readonly HashSet<string> _passApplyWarned = new HashSet<string>(StringComparer.Ordinal);

        internal TextRenderer(SpriteBatch spriteBatch)
        {
            _spriteBatch = spriteBatch;
            _graphicsDevice = spriteBatch.GraphicsDevice;
        }

        // ==================== 内置基础着色器管理 ====================

        /// <summary>内置文本基础着色器资源 URI（嵌入式 .mgfxo，编译自 shaders_sources/text.fx）。</summary>
        internal const string BuiltinTextEffectUri =
            "res:StoneEngine.Rendering.shaders_sources.text.mgfxo";

        private Effect BuiltinTextEffect
        {
            get
            {
                if (_builtinTextEffect == null)
                {
                    byte[] bytes = ResourceHelper.LoadBytes(BuiltinTextEffectUri);
                    _builtinTextEffect = new Effect(_graphicsDevice, bytes);
                }
                return _builtinTextEffect;
            }
        }

        /// <summary>把 <see cref="TextEffects"/> 写入内置着色器的 cbuffer。</summary>
        /// <param name="effects">效果配置。</param>
        /// <param name="renderable">文本渲染对象（用于计算渐变包围盒）。</param>
        /// <param name="transformMatrix">相机变换矩阵（用于将世界坐标映射到屏幕空间）。</param>
        private void ApplyBuiltinEffectParams(TextEffects effects, ITextRenderable renderable, Matrix? transformMatrix)
        {
            var fx = BuiltinTextEffect;
            fx.Parameters["EffectSwitch"]?.SetValue(new Vector4(
                effects.OutlineEnabled ? 1f : 0f,
                effects.ShadowEnabled ? 1f : 0f,
                effects.GlowEnabled ? 1f : 0f,
                effects.GradientEnabled ? 1f : 0f));
            fx.Parameters["OutlineColor4"]?.SetValue(effects.OutlineColor.ToVector4());
            fx.Parameters["ShadowColor4"]?.SetValue(effects.ShadowColor.ToVector4());
            fx.Parameters["GlowColor4"]?.SetValue(effects.GlowColor.ToVector4());
            fx.Parameters["EffectParams"]?.SetValue(new Vector4(
                effects.OutlineThickness,
                effects.ShadowOffset.X,
                effects.ShadowOffset.Y,
                effects.GlowSpread));
            fx.Parameters["EffectParams2"]?.SetValue(new Vector4(
                effects.GlowIntensity, 0f, 0f, 0f));

            // —— 渐变参数 ——
            fx.Parameters["GradientColorStart"]?.SetValue(effects.GradientColorStart.ToVector4());
            fx.Parameters["GradientColorEnd"]?.SetValue(effects.GradientColorEnd.ToVector4());

            // 计算文本块在屏幕空间的包围盒（4 角世界变换 → 相机变换 → min/max）
            Vector4 box = ComputeScreenSpaceBox(renderable, transformMatrix);
            float angleRad = effects.GradientAngle * (MathF.PI / 180f);
            // GradientParams:  x=角度(rad), y=boxMinX, z=boxMinY, w=boxMaxX
            // GradientParams2: x=boxMaxY, yzw=保留
            fx.Parameters["GradientParams"]?.SetValue(new Vector4(angleRad, box.X, box.Y, box.Z));
            fx.Parameters["GradientParams2"]?.SetValue(new Vector4(box.W, 0f, 0f, 0f));
        }

        /// <summary>
        /// 计算文本块在屏幕空间的包围盒。
        /// 取文本 4 角（局部空间 → 世界变换 → 相机变换），求 min/max。
        /// </summary>
        private static Vector4 ComputeScreenSpaceBox(ITextRenderable renderable, Matrix? transformMatrix)
        {
            Vector2 size = renderable.GetMeasuredSize();
            if (size == Vector2.Zero)
                return new Vector4(0, 0, 0, 0);

            // origin = Pivot × 测量尺寸（与 Text.GetOrigin 一致）
            Vector2 pivot = renderable.Pivot;
            Vector2 origin = new Vector2(pivot.X * size.X, pivot.Y * size.Y);

            // 4 角局部坐标（相对于 WorldPosition，已减 origin）
            float lx0 = -origin.X, ly0 = -origin.Y;
            float lx1 = size.X - origin.X, ly1 = size.Y - origin.Y;

            Vector2 worldPos = renderable.WorldPosition;
            float rot = renderable.WorldRotation;
            Vector2 scale = renderable.WorldScale;
            float cos = MathF.Cos(rot), sin = MathF.Sin(rot);

            Matrix matrix = transformMatrix ?? Matrix.Identity;

            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;

            Span<Vector2> localCorners = stackalloc Vector2[4]
            {
                new Vector2(lx0, ly0),
                new Vector2(lx1, ly0),
                new Vector2(lx1, ly1),
                new Vector2(lx0, ly1),
            };

            for (int i = 0; i < 4; i++)
            {
                Vector2 local = localCorners[i];
                // 世界变换：旋转 + 缩放（与 Text.SubmitRenderCall 多行公式一致）
                Vector2 world = new Vector2(
                    worldPos.X + local.X * cos * scale.X - local.Y * sin * scale.Y,
                    worldPos.Y + local.X * sin * scale.X + local.Y * cos * scale.Y);
                // 相机变换 → 屏幕空间
                Vector2 screen = Vector2.Transform(world, matrix);

                if (screen.X < minX) minX = screen.X;
                if (screen.Y < minY) minY = screen.Y;
                if (screen.X > maxX) maxX = screen.X;
                if (screen.Y > maxY) maxY = screen.Y;
            }

            return new Vector4(minX, minY, maxX, maxY);
        }

        /// <summary>对内置着色器执行第 0 个 Pass 的 Apply（必须在 Begin 之后、Draw 之前）。</summary>
        private void ApplyBuiltinEffectPass()
        {
            var tech = _builtinTextEffect.CurrentTechnique;
            if (tech != null && tech.Passes.Count > 0)
            {
                try { tech.Passes[0].Apply(); }
                catch (Exception ex)
                {
                    WarnOnce("TextRenderer.BuiltinPass." + ex.GetType().Name,
                        $"[TextRenderer] WARNING: 内置文本着色器 Pass.Apply 失败 -> {ex.GetType().Name}: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// 获取叠加路径的中间 RenderTarget（视口尺寸；尺寸变化时自动重建）。
        /// 注意：必须在 SpriteBatch 未处于 Begin/End 活动状态时调用。
        /// </summary>
        private RenderTarget2D AcquireStackRT()
        {
            var vp = _graphicsDevice.Viewport;
            if (_stackRT == null || _stackRT.Width != vp.Width || _stackRT.Height != vp.Height)
            {
                _stackRT?.Dispose();
                _stackRT = RenderTargetFactory.Create(_graphicsDevice, vp.Width, vp.Height,
                    SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.DiscardContents);
            }
            return _stackRT;
        }

        // ==================== 视锥剔除辅助 ====================

        /// <summary>
        /// 对单个文本 renderable 做视锥可见性测试（基于 GetMeasuredSize + WorldTransform
        /// + Pivot + ApplyCameraTransform），同时按结果更新 <see cref="FrustumCulling2D.Stats"/>。
        /// </summary>
        private bool TestTextVisible(ITextRenderable renderable, ICamera2D? cam, int vpW, int vpH, bool? layerApplyCamera = null)
        {
            RenderLayer? layer = (renderable as IRenderable<IRenderer>)?.Layer;
            bool applyCam = layerApplyCamera ?? layer?.ApplyCameraTransform ?? true;
            Vector2 size = renderable.GetMeasuredSize();
            if (size.X <= 0f || size.Y <= 0f) return true; // 空文本：保守显示
            bool visible = FrustumCulling2D.IsVisibleForSpriteLike(
                worldPos: renderable.WorldPosition,
                drawW: size.X, drawH: size.Y,
                pivot: renderable.Pivot,
                worldRotationRad: renderable.WorldRotation,
                worldScale: renderable.WorldScale,
                applyCameraTransform: applyCam,
                cam: cam,
                vpW: vpW, vpH: vpH);
            if (visible) FrustumCulling2D.Stats.AddVisible();
            else FrustumCulling2D.Stats.AddCulled();
            return visible;
        }

        // ==================== Single 模式 ====================

        public IRenderInfo? Render(ITextRenderable renderable, GameTime gameTime, IRenderInfo? input)
        {
            var configuration = renderable.RenderConfiguration;
            var context = new TextRenderContext(_spriteBatch);

            // ====== 视锥剔除：cull 掉整个后续流程 ======
            ICamera2D? cam = input?.Camera;
            int vpW = _graphicsDevice.Viewport.Width;
            int vpH = _graphicsDevice.Viewport.Height;
            if (!TestTextVisible(renderable, cam, vpW, vpH))
            {
                // 注意：即使被剔除，仍然按"返回 RenderInfo"，不影响 RenderManager 链条。
                return BuildRenderInfo(input);
            }

            // 1) Before hook：组件可在此刷新依赖状态（缓存 MeasureString 等）
            renderable.BeforeSubmitRenderCall(configuration);

            // 2) 输入纹理作为背景（保留之前累积的画面，与 SpriteRenderer 一致）
            if (input?.InputTexture != null)
            {
                _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque,
                    SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
                _spriteBatch.Draw(input.InputTexture, _graphicsDevice.Viewport.Bounds, Color.White);
                _spriteBatch.End();
            }

            // 3) 相机变换矩阵（图层声明 ApplyCameraTransform 时才取）
            Matrix? transformMatrix = null;
            if (input?.Camera != null && renderable.Layer.ApplyCameraTransform)
            {
                transformMatrix = input.Camera.GetViewMatrix();
            }
            // 回退：无相机矩阵时（如 UI 渲染），使用 RenderConfiguration.TransformMatrix
            if (transformMatrix == null && configuration.TransformMatrix.HasValue)
            {
                transformMatrix = configuration.TransformMatrix;
            }

            bool hasCustom = renderable.Material != null && renderable.Material.HasCustomEffect;
            bool hasEffects = renderable.Effects != null && renderable.Effects.AnyEnabled;

            if (hasCustom)
            {
                return RenderStacked(renderable, context, gameTime, configuration, transformMatrix, input);
            }
            else if (hasEffects)
            {
                RenderWithBuiltinEffects(renderable, context, gameTime, configuration, transformMatrix);
            }
            else
            {
                // 4) 默认路径：Effect = null 的普通管线（无效果时保持批量友好的 Deferred）
                var blend = configuration.BlendState ?? BlendState.AlphaBlend;
                var sampler = configuration.SamplerState ?? SamplerState.LinearClamp;
                var depth = configuration.DepthStencilState ?? DepthStencilState.None;
                var raster = configuration.RasterizerState ?? RasterizerState.CullNone;
                _spriteBatch.Begin(
                    configuration.SortMode, blend, sampler, depth, raster,
                    effect: null, transformMatrix: transformMatrix);

                renderable.SubmitRenderCall(context, gameTime);
                _spriteBatch.End();
            }

            return BuildRenderInfo(input);
        }

        /// <summary>内置效果路径（1 + 0）：内置着色器直接采样字体图集计算描边/阴影/发光。</summary>
        private void RenderWithBuiltinEffects(ITextRenderable renderable, TextRenderContext context,
            GameTime gameTime, TextRenderConfiguration configuration, Matrix? transformMatrix)
        {
            var blend = configuration.BlendState ?? BlendState.AlphaBlend;
            var sampler = configuration.SamplerState ?? SamplerState.LinearClamp;
            var depth = configuration.DepthStencilState ?? DepthStencilState.None;
            var raster = configuration.RasterizerState ?? RasterizerState.CullNone;

            // 参数写入必须在 Pass.Apply 之前；绑定 Effect 时强制 Immediate 模式
            ApplyBuiltinEffectParams(renderable.Effects, renderable, transformMatrix);
            _spriteBatch.Begin(SpriteSortMode.Immediate, blend, sampler, depth, raster,
                BuiltinTextEffect, transformMatrix: transformMatrix);
            ApplyBuiltinEffectPass();

            renderable.SubmitRenderCall(context, gameTime);
            _spriteBatch.End();
        }

        /// <summary>
        /// 叠加路径（1 + 1）：
        /// 第一遍用用户自定义着色器把文本渲染到中间 RT（世界空间 + 相机矩阵）；
        /// 第二遍用内置基础着色器以 RT 为输入做屏幕空间合成（描边/阴影/发光 + 输出）。
        /// </summary>
        private IRenderInfo RenderStacked(ITextRenderable renderable, TextRenderContext context,
            GameTime gameTime, TextRenderConfiguration configuration, Matrix? transformMatrix, IRenderInfo? input)
        {
            var material = renderable.Material;
            var blend = BlendState.AlphaBlend;   // 两遍均为预乘 alpha 合成，强制 AlphaBlend
            var sampler = configuration.SamplerState ?? SamplerState.LinearClamp;
            var raster = configuration.RasterizerState ?? RasterizerState.CullNone;

            // —— 保存当前渲染目标与视口（必须显式恢复，否则后续渲染器会画错目标）——
            var prevBindings = _graphicsDevice.GetRenderTargets();
            RenderTarget2D prevTarget = null;
            if (prevBindings != null && prevBindings.Length > 0)
            {
                if (prevBindings.Length > 1)
                {
                    WarnOnce("TextRenderer.Stacked.MRT",
                        "[TextRenderer] WARNING: 叠加路径暂不支持多渲染目标（MRT），仅恢复第一个目标。");
                }
                prevTarget = prevBindings[0].RenderTarget as RenderTarget2D;
            }
            var prevViewport = _graphicsDevice.Viewport;

            // —— 第一遍：自定义着色器 → 中间 RT ——
            RenderTarget2D rt = AcquireStackRT();
            _graphicsDevice.SetRenderTarget(rt);
            _graphicsDevice.Clear(Color.Transparent);
            _graphicsDevice.Viewport = new Viewport(0, 0, rt.Width, rt.Height);

            Effect customEffect = material.Effect;
            _spriteBatch.Begin(SpriteSortMode.Immediate, blend, sampler, DepthStencilState.None, raster,
                customEffect, transformMatrix: transformMatrix);
            ApplyCustomEffectPass(material);
            renderable.SubmitRenderCall(context, gameTime);
            _spriteBatch.End();

            // —— 恢复到之前的渲染目标与视口 ——
            _graphicsDevice.SetRenderTarget(prevTarget);
            _graphicsDevice.Viewport = prevViewport;

            // —— 第二遍：内置基础着色器 ← RT（屏幕空间，无相机矩阵）——
            // 注意：渐变包围盒仍用第一遍的 transformMatrix（相机矩阵）计算，
            // 因为文本在 RT 中的位置由相机矩阵决定。
            ApplyBuiltinEffectParams(renderable.Effects, renderable, transformMatrix);
            _spriteBatch.Begin(SpriteSortMode.Immediate, blend, sampler, DepthStencilState.None, raster,
                BuiltinTextEffect, transformMatrix: null);
            ApplyBuiltinEffectPass();
            // 注意此处 EffectParams 的像素偏移由着色器 ddx/ddy 自动按屏幕像素换算，
            // 无需关心 RT 与视口的尺寸关系。
            _spriteBatch.Draw(rt, _graphicsDevice.Viewport.Bounds, Color.White);
            _spriteBatch.End();

            return BuildRenderInfo(input);
        }

        /// <summary>应用用户自定义着色器的参数与 Pass（与 SpriteRenderer 相同的新/老双路径）。</summary>
        private void ApplyCustomEffectPass(Sprites.Tex2DMaterial material)
        {
            if (material.Shader != null)
            {
                // 新路径：Shader 封装（内部含参数应用与异常诊断）
                material.Shader.ApplyAllParameters();
                material.Shader.ApplyPass(ShaderParameterDefaults.DefaultPassIndex);
            }
            else if (material.Effect != null)
            {
                // 老路径：裸 Effect + Parameters 字典
                material.ApplyParameters();
                EffectTechnique tech = material.Effect.CurrentTechnique;
                if (tech != null && tech.Passes.Count > 0)
                {
                    try { tech.Passes[ShaderParameterDefaults.DefaultPassIndex].Apply(); }
                    catch (Exception ex)
                    {
                        WarnOnce("TextRenderer.CustomPass." + ex.GetType().Name,
                            $"[TextRenderer] WARNING: 自定义着色器 Pass.Apply 失败 -> {ex.GetType().Name}: {ex.Message}");
                    }
                }
            }
        }

        // ==================== Batch 模式 ====================

        public IRenderInfo? BatchRender(IEnumerable<ITextRenderable> renderables, GameTime gameTime, IRenderInfo? input)
        {
            var renderablesList = renderables.ToList();
            var layer = renderablesList.FirstOrDefault()?.Layer;
            var context = new TextRenderContext(_spriteBatch);

            // 1) 输入纹理背景
            if (input?.InputTexture != null)
            {
                _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque,
                    SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone);
                _spriteBatch.Draw(input.InputTexture, _graphicsDevice.Viewport.Bounds, Color.White);
                _spriteBatch.End();
            }

            // 2) 相机变换矩阵
            Matrix? transformMatrix = null;
            if (input?.Camera != null && layer != null && layer.ApplyCameraTransform)
            {
                transformMatrix = input.Camera.GetViewMatrix();
            }
            // 回退：无相机矩阵时（如 UI 渲染），使用首个 renderable 的 TransformMatrix
            if (transformMatrix == null && renderablesList.Count > 0)
            {
                var firstConfig = renderablesList[0].RenderConfiguration;
                if (firstConfig.TransformMatrix.HasValue)
                {
                    transformMatrix = firstConfig.TransformMatrix;
                }
            }

            ICamera2D? cam = input?.Camera;
            int vpW = _graphicsDevice.Viewport.Width;
            int vpH = _graphicsDevice.Viewport.Height;
            bool layerApplyCamera = layer?.ApplyCameraTransform ?? true;

            // 3) 分流批量绘制（与 SpriteRenderer 的合批策略对齐）：
            //    普通文本 → 共享批量 Begin/End；
            //    内置效果文本（1+0）→ 单独 Begin + 内置着色器；
            //    自定义着色器文本（1+1）→ 中间 RT 两遍叠加。
            bool batchOpen = false;
            foreach (var textRenderable in renderablesList)
            {
                // ====== 视锥剔除：cull 则跳过整条绘制流水线 ======
                if (!TestTextVisible(textRenderable, cam, vpW, vpH, layerApplyCamera))
                    continue;

                bool hasCustom = textRenderable.Material != null && textRenderable.Material.HasCustomEffect;
                bool hasEffects = textRenderable.Effects != null && textRenderable.Effects.AnyEnabled;

                if (!hasCustom && !hasEffects)
                {
                    // 普通批量路径：所有文本共享 AlphaBlend 状态一次性绘制
                    // （SpriteFont / FontStashSharp 均为预乘 alpha 输出）
                    if (!batchOpen)
                    {
                        _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend,
                            SamplerState.LinearClamp, DepthStencilState.None, RasterizerState.CullNone,
                            effect: null, transformMatrix: transformMatrix);
                        batchOpen = true;
                    }
                    textRenderable.BeforeSubmitRenderCall(textRenderable.RenderConfiguration);
                    textRenderable.SubmitRenderCall(context, gameTime);
                    continue;
                }

                // 带 Effect 的文本不能留在共享批量里：先 End 掉已累积的普通文本
                if (batchOpen)
                {
                    _spriteBatch.End();
                    batchOpen = false;
                }

                if (hasCustom)
                {
                    _ = RenderStacked(textRenderable, context, gameTime,
                        textRenderable.RenderConfiguration, transformMatrix, input);
                }
                else
                {
                    RenderWithBuiltinEffects(textRenderable, context, gameTime,
                        textRenderable.RenderConfiguration, transformMatrix);
                }
            }
            if (batchOpen)
            {
                _spriteBatch.End();
            }

            return BuildRenderInfo(input);
        }

        // ==================== IRenderer 显式实现（接口适配） ====================

        public bool CanRender(IRenderable<IRenderer> renderable)
        {
            // 与 SpriteRenderer 一致：通过 RenderableComponent<T>.GetMatchRendererType()
            // 派发——只有 Text 组件会返回 typeof(TextRenderer)。
            return renderable.GetMatchRendererType() == GetType();
        }

        IRenderInfo? IRenderer.Render(IRenderable<IRenderer> renderable, GameTime gameTime, IRenderInfo? input)
            => Render((ITextRenderable)renderable, gameTime, input);

        IRenderInfo? IRenderer.BatchRender(IEnumerable<IRenderable<IRenderer>> renderables, GameTime gameTime, IRenderInfo? input)
            => BatchRender(renderables.Cast<ITextRenderable>(), gameTime, input);

        // ==================== 辅助 ====================

        private void WarnOnce(string key, string message)
        {
            if (_passApplyWarned.Add(key))
            {
                Console.WriteLine(message);
            }
        }

        private IRenderInfo BuildRenderInfo(IRenderInfo? input)
        {
            RenderTarget2D currentRT = null;
            var rtArray = _graphicsDevice.GetRenderTargets();
            if (rtArray != null && rtArray.Length > 0)
            {
                currentRT = rtArray[0].RenderTarget as RenderTarget2D;
            }
            // 与 SpriteRenderer 保持一致：inputTexture 保持链式传递，outputTarget 才是本渲染器写入的目标。
            // 如果错误地把 currentRT 作为 inputTexture 返回，后续渲染器会把本渲染器的输出同时当成背景输入，
            // 在 ping-pong 链式叠加中可能导致前面图层的内容被覆盖或丢失。
            return new RenderInfo(_graphicsDevice, input?.InputTexture, currentRT);
        }

        public void Dispose()
        {
            GC.SuppressFinalize(this);
            _builtinTextEffect?.Dispose();
            _builtinTextEffect = null;
            _stackRT?.Dispose();
            _stackRT = null;
        }
    }
}
