using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Targets;
using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.Rendering.Canvas
{
    /// <summary>
    /// 画布渲染器：把 <see cref="CanvasNode"/> 绑定的画布内容绘制到当前图层渲染目标。
    /// 职责：
    /// ① 为每个画布节点计算批级变换矩阵（Screen/World 模式切换的核心——见 <see cref="ComputeTransform"/>）；
    /// ② 以 <see cref="SpriteSortMode.Immediate"/> 开启批次（保证多边形填充的 DrawUserPrimitives 混批顺序可靠），
    ///    调用节点的 <see cref="CanvasNode.SubmitDraw(CanvasDrawContext, GameTime)"/> 提交内容；
    /// ③ 与其他渲染器一致地处理输入纹理 blit 与 <see cref="RenderInfo"/> 链式传递。
    /// 已知限制：逐画布一次 Begin/End（画布数量级小可接受）；大量画布时后续可按"有效矩阵相等"分桶合批
    /// （仿 <see cref="SpriteRenderer"/> 材质分桶策略）。
    /// </summary>
    [RequiredRenderer]
    public class CanvasRenderer : IRenderer, IDisposable
    {
        private readonly SpriteBatch _spriteBatch;
        private readonly GraphicsDevice _graphicsDevice;

        /// <summary>构造画布渲染器（由 <see cref="RenderManager"/> 注入共享 SpriteBatch）。</summary>
        internal CanvasRenderer(SpriteBatch spriteBatch)
        {
            _spriteBatch = spriteBatch;
            _graphicsDevice = spriteBatch.GraphicsDevice;
        }

        /// <inheritdoc/>
        public bool CanRender(IRenderable<IRenderer> renderable)
        {
            return renderable.GetMatchRendererType() == GetType();
        }

        /// <inheritdoc/>
        public IRenderInfo? Render(IRenderable<IRenderer> renderable, GameTime gameTime, IRenderInfo? input = null)
        {
            if (renderable is not CanvasNode node) return input;
            RenderOne(node, gameTime, input);
            return BuildOutputInfo();
        }

        /// <summary>诊断：最近一次 <see cref="BatchRender"/> 的耗时（毫秒）与本次处理的画布节点数。</summary>
        public static double LastBatchMs;
        /// <summary>诊断：最近一次 <see cref="BatchRender"/> 处理的画布节点数。</summary>
        public static int LastBatchCanvasCount;

        /// <inheritdoc/>
        public IRenderInfo? BatchRender(IEnumerable<IRenderable<IRenderer>> renderables, GameTime gameTime, IRenderInfo? input)
        {
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            var items = renderables.OfType<CanvasNode>().ToList();
            LastBatchCanvasCount = items.Count;

            // 与 SpriteRenderer.BatchRender 一致：若有输入纹理，先整幅 blit 保留上游画面
            if (input?.InputTexture != null)
            {
                _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque,
                    SpriteRenderConfiguration.DefaultSamplerState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
                _spriteBatch.Draw(input.InputTexture, _graphicsDevice.Viewport.Bounds, Color.White);
                _spriteBatch.End();
            }

            for (int i = 0; i < items.Count; i++)
            {
                RenderOne(items[i], gameTime, input);
            }

            LastBatchMs = (System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0
                          / System.Diagnostics.Stopwatch.Frequency;
            return BuildOutputInfo();
        }

        /// <summary>绘制单个画布节点：计算矩阵 → Begin → 提交内容 → End。</summary>
        private void RenderOne(CanvasNode node, GameTime gameTime, IRenderInfo? input)
        {
            _currentCamera = input?.Camera;
            _currentViewMatrix = input?.ViewMatrix ?? Matrix.Identity;
            _currentProjectionMatrix = input?.ProjectionMatrix ?? Matrix.Identity;
            _currentFrameIndex = input?.FrameIndex ?? 0;
            _upstreamTexture = input?.InputTexture;
            Matrix transform = ComputeTransform(node, input?.Camera, input?.ViewMatrix);

            // High 档：先按 2× 分辨率画到画布专属 RT，再缩回目标空间。
            // 只覆盖"画布内容的包围盒"，不是全屏 —— 代价与画布大小成正比。
            if (node.Canvas.Quality == CanvasQualityPreset.High
                && TryGetSupersampleRect(node, transform, out Rectangle ssaaRect))
            {
                RenderSupersampled(node, gameTime, transform, ssaaRect);
                return;
            }

            var ctx = new CanvasDrawContext(_spriteBatch)
            {
                Transform = transform,
                Quality = node.Canvas.Quality,   // 画质档位随画布（决定采样器与细分）
            };

            // 图元级旋转：重开批次并叠加本地旋转矩阵（local = null 时恢复批级矩阵）
            ctx.BatchTransformOverride = local =>
            {
                _spriteBatch.End();
                _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.NonPremultiplied,
                    node.Canvas.EffectiveSampler, DepthStencilState.None,
                    SpriteRenderConfiguration.EffectiveRasterizerState, null,
                    local.HasValue ? local.Value * transform : transform);
            };

            _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.NonPremultiplied,
                node.Canvas.EffectiveSampler, DepthStencilState.None,
                SpriteRenderConfiguration.EffectiveRasterizerState, null, transform);
            node.SubmitDraw(ctx, gameTime);
            _spriteBatch.End();
        }

        /// <summary>
        /// 画布内容在目标空间覆盖的矩形（含 1px 余量），用于确定 SSAA 离屏 RT 的尺寸。
        /// 超过 <see cref="MaxSupersampleSide"/> 时放弃 SSAA（回退普通路径），避免爆显存。
        /// </summary>
        private static bool TryGetSupersampleRect(CanvasNode node, Matrix transform, out Rectangle rect)
        {
            rect = default;
            if (!node.TryGetContentBounds(out StoneEngine.Core.RectangleF local) || local.IsEmpty) return false;

            Vector2 p0 = Vector2.Transform(new Vector2(local.Left, local.Top), transform);
            Vector2 p1 = Vector2.Transform(new Vector2(local.Right, local.Top), transform);
            Vector2 p2 = Vector2.Transform(new Vector2(local.Right, local.Bottom), transform);
            Vector2 p3 = Vector2.Transform(new Vector2(local.Left, local.Bottom), transform);

            float minX = MathF.Min(MathF.Min(p0.X, p1.X), MathF.Min(p2.X, p3.X));
            float minY = MathF.Min(MathF.Min(p0.Y, p1.Y), MathF.Min(p2.Y, p3.Y));
            float maxX = MathF.Max(MathF.Max(p0.X, p1.X), MathF.Max(p2.X, p3.X));
            float maxY = MathF.Max(MathF.Max(p0.Y, p1.Y), MathF.Max(p2.Y, p3.Y));

            int x = (int)MathF.Floor(minX) - 1;
            int y = (int)MathF.Floor(minY) - 1;
            int width = (int)MathF.Ceiling(maxX - minX) + 2;
            int height = (int)MathF.Ceiling(maxY - minY) + 2;

            if (width <= 0 || height <= 0) return false;
            if (width > MaxSupersampleSide || height > MaxSupersampleSide) return false;

            rect = new Rectangle(x, y, width, height);
            return true;
        }

        private const int SupersampleScale = 2;
        private const int MaxSupersampleSide = 4096;   // 2× 后的物理边长上限（2048 逻辑像素）

        private RenderTarget2D? _supersampleTarget;

        private void EnsureSupersampleTarget(GraphicsDevice gd, int width, int height)
        {
            if (_supersampleTarget != null && !_supersampleTarget.IsDisposed
                && _supersampleTarget.Width == width && _supersampleTarget.Height == height
                && ReferenceEquals(_supersampleTarget.GraphicsDevice, gd)) return;

            _supersampleTarget?.Dispose();
            _supersampleTarget = RenderTargetFactory.Create(gd, width, height,
                SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.DiscardContents);
        }

        /// <summary>
        /// SSAA 渲染：内容画进 2× RT → 切回原目标 → 用线性采样缩回 <paramref name="dest"/>。
        /// <para>
        /// 为什么要切 RT：画布在 RenderManager 的图层批次内，直接改目标会打断链式传递；
        /// 这里保存 <c>GetRenderTargets()</c> 并在画完后原样恢复，恢复前不假设任何目标状态。
        /// </para>
        /// </summary>
        private void RenderSupersampled(CanvasNode node, GameTime gameTime, Matrix transform, Rectangle dest)
        {
            GraphicsDevice gd = _spriteBatch.GraphicsDevice;
            EnsureSupersampleTarget(gd, dest.Width * SupersampleScale, dest.Height * SupersampleScale);

            var previousTargets = gd.GetRenderTargets();
            try
            {
                gd.SetRenderTarget(_supersampleTarget);
                gd.Clear(Color.Transparent);

                // 目标空间 → SSAA 空间：平移到区域原点，再放大 2×
                Matrix ssaaTransform = transform
                    * Matrix.CreateTranslation(-dest.X, -dest.Y, 0f)
                    * Matrix.CreateScale(SupersampleScale, SupersampleScale, 1f);

                var ctx = new CanvasDrawContext(_spriteBatch)
                {
                    Transform = ssaaTransform,
                    Quality = node.Canvas.Quality,
                };
                ctx.BatchTransformOverride = local =>
                {
                    _spriteBatch.End();
                    _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.NonPremultiplied,
                        node.Canvas.EffectiveSampler, DepthStencilState.None,
                        SpriteRenderConfiguration.EffectiveRasterizerState, null,
                        local.HasValue ? local.Value * ssaaTransform : ssaaTransform);
                };

                _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.NonPremultiplied,
                    node.Canvas.EffectiveSampler, DepthStencilState.None,
                    SpriteRenderConfiguration.EffectiveRasterizerState, null, ssaaTransform);
                node.SubmitDraw(ctx, gameTime);
                _spriteBatch.End();
            }
            finally
            {
                if (previousTargets.Length > 0) gd.SetRenderTargets(previousTargets);
                else gd.SetRenderTarget(null);
            }

            // 缩回：线性采样把 2×2 个样本平均成 1 像素（这一步就是抗锯齿本身）
            _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.NonPremultiplied,
                SamplerState.LinearClamp, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
            _spriteBatch.Draw(_supersampleTarget, dest, Color.White);
            _spriteBatch.End();
        }

        /// <summary>
        /// 计算画布批级变换矩阵（Screen/World 模式切换核心）：
        /// <list type="bullet">
        /// <item>节点 Transform：先按 2D 分量组装节点世界矩阵（缩放 → 旋转 → 平移），画布整体平移/旋转/缩放（线宽随缩放）生效；</item>
        /// <item><see cref="CanvasSpaceMode.Screen"/>：只乘节点矩阵——内容钉在虚拟分辨率设计空间，不随相机移动；</item>
        /// <item><see cref="CanvasSpaceMode.World"/>：再乘相机视图矩阵（仅当所属图层声明 ApplyCameraTransform 且相机存在）。</item>
        /// </list>
        /// 相机变换发生在渲染器层而非图层级强制，因此画布可挂任意图层而 Layer 语义不受模式影响。
        /// </summary>
        /// <remarks>
        /// <b>公开以便无人值守断言</b>：这是"World 随相机 / Screen 不随相机"的唯一真源，
        /// 出错会让内容跟着视口相机乱跑，但肉眼看截图很难区分"节点位置变了"与"相机被乘了"。
        /// </remarks>
        public static Matrix ComputeTransform(CanvasNode node, ICamera2D? camera)
            => ComputeTransform(node, camera, null);

        /// <summary>
        /// 同上，但可显式指定<b>本图层的视图矩阵</b>（阶段 5-2 视差）。
        /// <para>
        /// ★ 为什么要传图层视图而不是直接问相机：视差层的视图矩阵带一层世界平移
        /// （<see cref="RenderManager.ComputeLayerViewMatrix"/>），直接问相机拿不到 ⇒ 画布内容不随视差滚动。
        /// </para>
        /// </summary>
        /// <param name="layerView">主链下发的 <c>IRenderInfo.ViewMatrix</c>；null = 退回相机视图（历史行为）。</param>
        public static Matrix ComputeTransform(CanvasNode node, ICamera2D? camera, Matrix? layerView)
        {
            var t = node.Transform;
            Vector2 pos = t?.GetWorldPosition2D() ?? Vector2.Zero;
            float rot = t?.GetWorldRotation2D() ?? 0f;
            Vector2 scale = t?.GetWorldScale2D() ?? Vector2.One;

            Matrix nodeWorld = Matrix.CreateScale(scale.X, scale.Y, 1f)
                             * Matrix.CreateRotationZ(rot)
                             * Matrix.CreateTranslation(pos.X, pos.Y, 0f);

            if (node.Mode == CanvasSpaceMode.Screen)
                return nodeWorld;

            bool applyCamera = node.Layer?.ApplyCameraTransform ?? true;
            if (!applyCamera || camera == null)
                return nodeWorld;

            return nodeWorld * (layerView ?? camera.GetViewMatrix());
        }

        /// <summary>构造本阶段渲染信息（照抄 SpriteRenderer.BatchRender 的 RT 探测方式，供图层间链式传递）。</summary>
        /// <summary>
        /// 输出信息：<b>必须原样带走本次绘制用的相机</b>。
        /// <para>
        /// ★ 曾经这里写成 <c>new RenderInfo(gd, currentRT, currentRT)</c>（第四个参数 Camera 省略 = null）。
        /// 于是同一图层里只要还有别的渲染器排在本画布之后，那一批拿到的 <c>input.Camera</c> 就是 null
        /// ⇒ <c>ComputeTransform(node, null)</c> 只返回节点矩阵、不吃相机 ⇒
        /// <b>画布内容被画在屏幕坐标里，移动相机纹丝不动</b>（实测：仅"同图层还有 Sprite"时复现）。
        /// </para>
        /// <para>
        /// <c>InputTexture</c> 也不能填 <c>currentRT</c>（自引用会让下一层触发"RT 自我采样"检测），
        /// 这里透传上游纹理。
        /// </para>
        /// </summary>
        private IRenderInfo BuildOutputInfo()
        {
            RenderTarget2D? currentRT = null;
            var rtArray = _graphicsDevice.GetRenderTargets();
            if (rtArray != null && rtArray.Length > 0)
            {
                currentRT = rtArray[0].RenderTarget as RenderTarget2D;
            }
            return new RenderInfo(_graphicsDevice, _upstreamTexture, currentRT, _currentCamera,
                _currentViewMatrix, _currentProjectionMatrix, _currentFrameIndex);
        }

        /// <summary>
        /// 本次绘制的渲染上下文（阶段 3）：从 input 读取并透传，不再粘滞缓存上一相机。
        /// </summary>
        private StoneEngine.Core.ICamera2D? _currentCamera;
        private Matrix _currentViewMatrix = Matrix.Identity;
        private Matrix _currentProjectionMatrix = Matrix.Identity;
        private int _currentFrameIndex;

        /// <summary>上游输入纹理（透传；不填本层 RT，避免自引用告警）。</summary>
        private Texture2D? _upstreamTexture;

        /// <inheritdoc/>
        public void Dispose()
        {
            _supersampleTarget?.Dispose();
            _supersampleTarget = null;
            DisposeCore();
        }

        private void DisposeCore()
        {
            GC.SuppressFinalize(this);
        }
    }
}
