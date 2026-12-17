using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine;
using StoneEngine.Rendering.Targets;

namespace StoneEngine.GUI
{
    /// <summary>
    /// 统一圆角渲染：把控件（含标题、背景图、子控件、局部装饰）先画进同尺寸 RT，
    /// 再用同一张工作区 alpha 遮罩裁剪，最后一次性合成回父表面。
    /// <para>
    /// 这是“对最终工作区域统一圆角化”的唯一实现：
    /// 不区分控件类型，不单独为标题/关闭按钮/列表行/Tab 页签写圆角分支。
    /// </para>
    /// </summary>
    internal static class RoundedControlRenderer
    {
        private static readonly BlendState MaskBlend = new()
        {
            ColorSourceBlend = Blend.Zero,
            ColorDestinationBlend = Blend.SourceAlpha,
            AlphaSourceBlend = Blend.Zero,
            AlphaDestinationBlend = Blend.SourceAlpha,
            ColorBlendFunction = BlendFunction.Add,
            AlphaBlendFunction = BlendFunction.Add,
            ColorWriteChannels = ColorWriteChannels.All,
        };

        private static readonly Dictionary<(int Width, int Height), Stack<RenderTarget2D>> Pool = new();
        private static GraphicsDevice? _device;

        public static void Render(Control control, GameTime gameTime, UIDrawContext ctx,
            Rectangle bounds, int radius)
        {
            int width = Math.Max(1, bounds.Width);
            int height = Math.Max(1, bounds.Height);
            if (bounds.Width <= 0 || bounds.Height <= 0) return;

            GraphicsDevice device = ctx.SpriteBatch.GraphicsDevice;

            // ★ 优先级判断：目标是**后缓冲**时不做 RT 隔离（独立运行 Player 的直画路径）。
            //   D3D 的后备缓冲在 SetRenderTarget 来回切换后内容不被保证保留——实测整屏被清成黑色
            //   （用户报障："F5 构建出来的游戏除了窗口控件以外全黑"）。此时退化为直接绘制：
            //   控件自身的背景/边框仍按圆角画（Button/GameForm 内部走 RoundedRectangleMask），
            //   只是不做"整棵子树一次性裁到圆角"的隔离合成。编辑器视口渲染到 RT，仍走完整路径。
            if (device.GetRenderTargets().Length == 0)
            {
                // 目标即后缓冲：不能切 RT 做隔离（内容不保留 ⇒ 整屏黑）。退化为直接绘制，
                // 但批次交接必须与隔离路径一致：调用方（Panel 等容器）可能已开批次，
                // 而 Draw 自身会再开一个 ⇒ 先关父批次，画完再恢复。
                bool parentOpen = ctx.BatchOpen;
                bool parentClipped = ctx.BatchClipped;
                Matrix parentMatrix = ctx.BatchTransform;
                if (parentOpen) ctx.EndBatch();
                try
                {
                    // 用独立上下文画，批次约定与隔离路径完全一致：
                    // self-managed 控件（Button/窗口等）自管 Begin/End，其余由这里包一层。
                    var flatCtx = new UIDrawContext(ctx.SpriteBatch, parentMatrix, ctx.Clip);
                    if (!control.IsSelfManaged) flatCtx.BeginBatch();
                    try
                    {
                        using (flatCtx.PushAppearance(bounds, radius))
                            control.Draw(gameTime, flatCtx);
                    }
                    finally
                    {
                        if (flatCtx.IsBatchOpen) flatCtx.EndBatch();
                    }
                }
                finally
                {
                    if (parentOpen) ctx.ResumeBatch(parentClipped, parentMatrix);
                }
                return;
            }

            EnsureDevice(device);
            RenderTarget2D target = Rent(device, width, height);

            RenderTargetBinding[] previousTargets = device.GetRenderTargets();
            RenderTarget2D? previousTarget = previousTargets.Length > 0
                ? previousTargets[0].RenderTarget as RenderTarget2D
                : null;
            Viewport previousViewport = device.Viewport;
            bool parentBatchOpen = ctx.BatchOpen;
            bool parentBatchClipped = ctx.BatchClipped;
            Matrix parentTransform = ctx.BatchTransform;
            bool completed = false;

            if (parentBatchOpen) ctx.EndBatch();
            try
            {
                device.SetRenderTarget(target);
                device.Viewport = new Viewport(0, 0, width, height);
                device.Clear(Color.Transparent);

                // RT 是设计像素尺寸；先只做“去原点”，缩放/平移留给父表面合成阶段。
                Matrix localTransform = Matrix.CreateTranslation(
                    new Vector3(-bounds.X, -bounds.Y, 0f));
                var localCtx = new UIDrawContext(ctx.SpriteBatch, localTransform,
                    new Rectangle(0, 0, width, height));
                using (localCtx.PushAppearance(bounds, radius))
                {
                    if (!control.IsSelfManaged)
                        localCtx.BeginBatch();
                    try
                    {
                        control.Draw(gameTime, localCtx);
                    }
                    finally
                    {
                        if (localCtx.IsBatchOpen) localCtx.EndBatch();
                    }
                }

                // 整张 RT 乘工作区 alpha：遮罩外（含所有未单独处理的子内容）一次性清掉。
                Texture2D mask = RoundedRectangleMask.GetMaskTexture(device, width, height, radius);
                SpriteBatch batch = ctx.SpriteBatch;
                batch.Begin(SpriteSortMode.Deferred, MaskBlend, SamplerState.PointClamp,
                    StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
                batch.Draw(mask, new Rectangle(0, 0, width, height), Color.White);
                batch.End();
                completed = true;
            }
            finally
            {
                device.SetRenderTarget(previousTarget);
                device.Viewport = previousViewport;
            }

            if (completed)
            {
                // 合成到父表面：使用父批次的变换与当前裁剪栈；RT 已在 alpha 阶段裁好。
                var composite = new UIDrawContext(ctx.SpriteBatch, parentTransform, ctx.Clip);
                composite.BeginBatch();
                composite.SpriteBatch.Draw(target, bounds.Location.ToVector2(), Color.White);
                composite.EndBatch();
            }

            Return(target);
            if (parentBatchOpen)
                ctx.ResumeBatch(parentBatchClipped, parentTransform);
        }

        private static void EnsureDevice(GraphicsDevice device)
        {
            if (ReferenceEquals(_device, device)) return;
            foreach (Stack<RenderTarget2D> stack in Pool.Values)
            {
                while (stack.Count > 0) stack.Pop().Dispose();
            }
            Pool.Clear();
            _device = device;
        }

        private static RenderTarget2D Rent(GraphicsDevice device, int width, int height)
        {
            if (Pool.TryGetValue((width, height), out Stack<RenderTarget2D>? stack) && stack.Count > 0)
            {
                RenderTarget2D pooled = stack.Pop();
                if (!pooled.IsDisposed) return pooled;
            }

            return RenderTargetFactory.Create(device, width, height,
                SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
        }

        private static void Return(RenderTarget2D target)
        {
            if (target.IsDisposed) return;
            if (!Pool.TryGetValue((target.Width, target.Height), out Stack<RenderTarget2D>? stack))
            {
                stack = new Stack<RenderTarget2D>();
                Pool[(target.Width, target.Height)] = stack;
            }
            stack.Push(target);
        }
    }
}
