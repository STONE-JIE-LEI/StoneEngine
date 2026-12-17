using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Rendering.Text;
using System;
using System.Collections.Generic;

namespace StoneEngine.GUI
{
    /// <summary>
    /// GUI 安全绘制门面：每帧由 <see cref="Desktop.Draw"/> 创建一份，沿控件树共享传递。
    /// 收口三类此前散落在各控件中的危险操作：
    /// <list type="number">
    /// <item><description>批次生命周期：<see cref="BeginBatch"/>/<see cref="EndBatch"/> 统一渲染状态
    /// （AlphaBlend + LinearClamp + 桌面变换矩阵），配对校验杜绝"嵌套 Begin 异常"与"漏 End"；</description></item>
    /// <item><description>裁剪：<see cref="PushClip"/>/<see cref="PopClip"/>（支持 using 语句）把设计坐标矩形
    /// 转屏幕坐标后与祖先裁剪区取交集，离栈自动恢复——替代各控件手工保存/恢复
    /// <see cref="GraphicsDevice.ScissorRectangle"/> 与 <c>ClipToAncestors</c> 手工交集；</description></item>
    /// <item><description>绘制基元：Fill/DrawRectangle、DrawLine、DrawString、纹理绘制均要求批次已开启，
    /// 未开启时抛出带明确指引的异常（而非 MonoGame 的含糊报错）。</description></item>
    /// </list>
    /// 非 self-managed 控件（由桌面/容器批次包裹）直接调用绘制基元；
    /// self-managed 控件（容器/窗口/自渲染）用 <see cref="BeginBatch"/>/<see cref="EndBatch"/> 自管批次。
    /// </summary>
    public sealed class UIDrawContext
    {
        private static readonly RasterizerState ClippedRasterizer = new RasterizerState { ScissorTestEnable = true };
        private static readonly RasterizerState UnclippedRasterizer = new RasterizerState { ScissorTestEnable = false, CullMode = CullMode.None };

        private readonly SpriteBatch _spriteBatch;
        private readonly GraphicsDevice _device;
        private readonly Matrix _transform;
        private readonly Stack<Rectangle> _clipStack;
        private readonly Stack<(Rectangle Bounds, int Radius)> _appearanceStack =
            new Stack<(Rectangle Bounds, int Radius)>();
        private bool _batchOpen;
        private bool _batchClipped = true;
        private Matrix? _batchTransform;
        private readonly float _textSupersampleScale;

        /// <summary>由 Desktop 每帧创建（internal：外部代码不应自行构造）。</summary>
        /// <param name="spriteBatch">GUI 专用 SpriteBatch（EngineGame.SpriteBatch）。</param>
        /// <param name="transform">桌面设计坐标 → 屏幕坐标的全局变换。</param>
        /// <param name="initialClip">帧起点裁剪区（屏幕空间，通常为整个后备缓冲）。</param>
        internal UIDrawContext(SpriteBatch spriteBatch, Matrix transform, Rectangle initialClip, float textSupersampleScale = 0f)
        {
            _spriteBatch = spriteBatch;
            _device = spriteBatch.GraphicsDevice;
            _transform = transform;
            _textSupersampleScale = MathF.Max(0f, textSupersampleScale);
            _clipStack = new Stack<Rectangle>();
            _clipStack.Push(initialClip);
        }

        /// <summary>底层 SpriteBatch（逃生舱：供 TextRenderer 等尚未迁移的渲染组件使用）。</summary>
        public SpriteBatch SpriteBatch => _spriteBatch;

        /// <summary>桌面设计坐标 → 屏幕坐标的全局变换矩阵（控件无需再调 Desktop.GetTransform()）。</summary>
        public Matrix Transform => _transform;

        /// <summary>当前生效裁剪区（屏幕空间）。容器绘制子控件前 PushClip 即预设了祖先裁剪链。</summary>
        public Rectangle Clip => _clipStack.Peek();

        /// <summary>批次是否处于开启状态。</summary>
        public bool IsBatchOpen => _batchOpen;

        // ---------- 裁剪栈 ----------

        /// <summary>
        /// 压入一层裁剪区：把设计坐标矩形变换到屏幕坐标，与当前裁剪区取交集后设为设备 ScissorRectangle。
        /// 与 <see cref="PopClip"/> 配对（推荐 using 语句：离开作用域自动恢复上层裁剪）。
        /// 与旧 ClipToAncestors 不同，本方法总是与"栈内祖先裁剪"取交集，
        /// 不依赖实时读取设备状态，容器中途改写裁剪也不再互相踩踏。
        /// </summary>
        /// <param name="designRect">设计坐标矩形（绝对设计坐标，如控件 Bounds）。</param>
        public ClipScope PushClip(Rectangle designRect)
        {
            Rectangle screenRect = DesignToScreen(designRect);
            Rectangle intersected = Rectangle.Intersect(screenRect, _clipStack.Peek());
            _clipStack.Push(intersected);
            _device.ScissorRectangle = intersected;
            return new ClipScope(this);
        }

        /// <summary>弹出最近一层裁剪区并恢复设备 ScissorRectangle 到上层裁剪。</summary>
        public void PopClip()
        {
            if (_clipStack.Count <= 1)
            {
                throw new InvalidOperationException("UIDrawContext.PopClip: 裁剪栈已空，PopClip 与 PushClip 不配对。");
            }
            _clipStack.Pop();
            _device.ScissorRectangle = _clipStack.Peek();
        }

        /// <summary>设计坐标矩形 → 屏幕坐标矩形（与 Desktop.DesignRectToScreen 同源公式）。</summary>
        private Rectangle DesignToScreen(Rectangle designRect)
        {
            Vector2 topLeft = Vector2.Transform(new Vector2(designRect.Left, designRect.Top), _transform);
            Vector2 botRight = Vector2.Transform(new Vector2(designRect.Right, designRect.Bottom), _transform);
            return new Rectangle((int)topLeft.X, (int)topLeft.Y, (int)(botRight.X - topLeft.X), (int)(botRight.Y - topLeft.Y));
        }

        // ---------- 批次生命周期 ----------

        /// <summary>
        /// 开启一个标准 GUI 渲染批次（AlphaBlend + LinearClamp + 桌面变换矩阵）。
        /// <paramref name="clipped"/> = true 时启用 ScissorTest（绘制受当前裁剪区约束，常规内容用）；
        /// false 时禁用 ScissorTest（边框等需要完整绘制、不受裁剪约束的内容用）。
        /// 批次不可嵌套：已开启时再次调用将抛出异常。
        /// </summary>
        /// <param name="clipped">是否受当前裁剪区约束。</param>
        /// <param name="transformMatrix">覆盖变换矩阵（默认桌面变换；RichTextBox 斜体剪切等特效用）。</param>
        public void BeginBatch(bool clipped = true, Matrix? transformMatrix = null)
        {
            if (_batchOpen)
            {
                throw new InvalidOperationException(
                    "UIDrawContext.BeginBatch: 已有开启的批次（批次不可嵌套）。" +
                    "请先 EndBatch 结束当前批次，或确认该控件不应声明为 SelfRenderControl。");
            }
            _spriteBatch.Begin(
                blendState: BlendState.NonPremultiplied,
                samplerState: SamplerState.LinearClamp,
                rasterizerState: clipped ? ClippedRasterizer : UnclippedRasterizer,
                transformMatrix: transformMatrix ?? _transform);
            _batchOpen = true;
            _batchClipped = clipped;
            _batchTransform = transformMatrix;
        }

        /// <summary>当前批次是否开启（供嵌套圆角 RenderTarget 暂存/恢复）。</summary>
        internal bool BatchOpen => _batchOpen;

        /// <summary>当前批次的裁剪开关。</summary>
        internal bool BatchClipped => _batchClipped;

        /// <summary>当前批次使用的变换矩阵（默认桌面变换）。</summary>
        internal Matrix BatchTransform => _batchTransform ?? _transform;

        /// <summary>暂存并结束当前批次；返回是否原本有批次。</summary>
        internal bool SuspendBatch()
        {
            if (!_batchOpen) return false;
            EndBatch();
            return true;
        }

        /// <summary>恢复 <see cref="SuspendBatch"/> 的批次。</summary>
        internal void ResumeBatch(bool clipped, Matrix transform)
        {
            if (_batchOpen) return;
            BeginBatch(clipped, transform);
        }

        /// <summary>结束当前批次。与 <see cref="BeginBatch"/> 严格配对。</summary>
        public void EndBatch()
        {
            if (!_batchOpen)
            {
                throw new InvalidOperationException("UIDrawContext.EndBatch: 没有开启的批次（与 BeginBatch 不配对）。");
            }
            _spriteBatch.End();
            _batchOpen = false;
        }

        /// <summary>绘制基元公共守卫：批次未开启时给出明确指引（而非 MonoGame 的含糊异常）。</summary>
        private void EnsureBatchOpen(string operation)
        {
            if (!_batchOpen)
            {
                throw new InvalidOperationException(
                    $"UIDrawContext.{operation}: 批次未开启。" +
                    "self-managed 控件请先 BeginBatch()；普通控件应由桌面/容器批次包裹" +
                    "（若本控件自行管理批次，请确认 ControlType 标志声明正确）。");
            }
        }

        // ---------- 控件外观作用域（圆角等） ----------

        /// <summary>
        /// 压入当前控件的圆角边界。由 <see cref="Control.Render"/> 自动调用；
        /// 只有与这个外边界匹配的 Fill/DrawRectangle 才会走圆角路径，内部子矩形保持矩形。
        /// </summary>
        public AppearanceScope PushAppearance(Rectangle bounds, int radius)
        {
            _appearanceStack.Push((bounds, Math.Max(0, radius)));
            return new AppearanceScope(this);
        }

        /// <summary>弹出最近一层外观作用域。</summary>
        public void PopAppearance()
        {
            if (_appearanceStack.Count > 0) _appearanceStack.Pop();
        }

        /// <summary>矩形是否等于当前控件外边界（允许边框内缩 1~3px）。</summary>
        private bool TryGetRoundedRadius(Rectangle rectangle, out int radius)
        {
            radius = 0;
            if (_appearanceStack.Count == 0) return false;
            var (bounds, activeRadius) = _appearanceStack.Peek();
            if (activeRadius <= 0) return false;
            // 允许 Button 等控件把背景/边框内缩到 BorderThickness（最大 16）内；
            // 只匹配四条边都接近外层边界的矩形，内部子矩形不会被误圆角。
            const int tolerance = 16;
            if (Math.Abs(rectangle.Left - bounds.Left) > tolerance) return false;
            if (Math.Abs(rectangle.Top - bounds.Top) > tolerance) return false;
            if (Math.Abs(rectangle.Right - bounds.Right) > tolerance) return false;
            if (Math.Abs(rectangle.Bottom - bounds.Bottom) > tolerance) return false;
            int inset = Math.Max(
                Math.Max(Math.Abs(rectangle.Left - bounds.Left), Math.Abs(rectangle.Top - bounds.Top)),
                Math.Max(Math.Abs(rectangle.Right - bounds.Right), Math.Abs(rectangle.Bottom - bounds.Bottom)));
            radius = Math.Max(0, activeRadius - inset);
            return radius > 0;
        }

        // ---------- 绘制基元 ----------

        /// <summary>填充矩形（整数分量重载）。</summary>
        public void FillRectangle(Rectangle rectangle, Color color, int layerDepth = 0)
        {
            EnsureBatchOpen(nameof(FillRectangle));
            if (TryGetRoundedRadius(rectangle, out int radius))
                RoundedRectangleMask.Fill(_spriteBatch, rectangle, radius, color, layerDepth);
            else
                _spriteBatch.FillRectangle(rectangle, color, layerDepth);
        }

        /// <summary>填充矩形（浮点分量重载）。</summary>
        public void FillRectangle(RectangleF rectangle, Color color, float layerDepth = 0)
        {
            EnsureBatchOpen(nameof(FillRectangle));
            Rectangle intRect = new Rectangle(
                (int)MathF.Round(rectangle.X), (int)MathF.Round(rectangle.Y),
                (int)MathF.Round(rectangle.Width), (int)MathF.Round(rectangle.Height));
            if (TryGetRoundedRadius(intRect, out int radius))
                RoundedRectangleMask.Fill(_spriteBatch, rectangle, radius, color, layerDepth);
            else
                _spriteBatch.FillRectangle(rectangle, color, layerDepth);
        }

        /// <summary>显式填充圆角矩形（不走“外边界自动匹配”，供复选框等内部装饰使用）。</summary>
        public void FillRoundedRectangle(Rectangle rectangle, int radius, Color color, int layerDepth = 0)
        {
            EnsureBatchOpen(nameof(FillRoundedRectangle));
            RoundedRectangleMask.Fill(_spriteBatch, rectangle, radius, color, layerDepth);
        }

        /// <summary>显式绘制圆角矩形边框（供复选框等内部装饰使用）。</summary>
        public void DrawRoundedRectangle(Rectangle rectangle, int radius, Color color,
            int thickness = 1, float layerDepth = 0)
        {
            EnsureBatchOpen(nameof(DrawRoundedRectangle));
            RoundedRectangleMask.DrawBorder(_spriteBatch, rectangle, radius, color, thickness, layerDepth);
        }

        /// <summary>绘制空心矩形边框（整数分量重载）。</summary>
        public void DrawRectangle(Rectangle rectangle, Color color, int thickness = 1, float layerDepth = 0)
        {
            EnsureBatchOpen(nameof(DrawRectangle));
            if (TryGetRoundedRadius(rectangle, out int radius))
                RoundedRectangleMask.DrawBorder(_spriteBatch, rectangle, radius, color, thickness, layerDepth);
            else
                _spriteBatch.DrawRectangle(rectangle, color, thickness, layerDepth);
        }

        /// <summary>绘制空心矩形边框（浮点厚度重载）。</summary>
        public void DrawRectangle(RectangleF rectangle, Color color, float thickness = 1.0f, float layerDepth = 0)
        {
            EnsureBatchOpen(nameof(DrawRectangle));
            Rectangle intRect = new Rectangle(
                (int)MathF.Round(rectangle.X), (int)MathF.Round(rectangle.Y),
                (int)MathF.Round(rectangle.Width), (int)MathF.Round(rectangle.Height));
            if (TryGetRoundedRadius(intRect, out int radius))
                RoundedRectangleMask.DrawBorder(_spriteBatch, rectangle, radius, color, thickness, layerDepth);
            else
                _spriteBatch.DrawRectangle(rectangle, color, thickness, layerDepth);
        }

        /// <summary>绘制线段（float 分量）。</summary>
        public void DrawLine(float x1, float y1, float x2, float y2, Color color, float thickness = 1.0f, float layerDepth = 0)
        {
            EnsureBatchOpen(nameof(DrawLine));
            _spriteBatch.DrawLine(x1, y1, x2, y2, color, thickness, layerDepth);
        }

        /// <summary>绘制线段（Vector2 分量）。</summary>
        public void DrawLine(Vector2 start, Vector2 end, Color color, float thickness = 1.0f, float layerDepth = 0)
        {
            EnsureBatchOpen(nameof(DrawLine));
            _spriteBatch.DrawLine(start, end, color, thickness, layerDepth);
        }

        /// <summary>绘制文本（IFont 统一入口，经 SpriteBatchUIExtensions 扩展转发）。</summary>
        public void DrawString(IFont font, string text, Vector2 position, Color color)
        {
            EnsureBatchOpen(nameof(DrawString));
            // ★ 动态采样补偿（2026-12-13）：派生字体（字号 × k'）+ 1/k' 缩放 ⇒ 位置不变、栅格密度恒定。
            if (_textSupersampleScale > 0f && !string.IsNullOrEmpty(text)
                && TextSupersample.TryGetCompensated(font, _textSupersampleScale, out float ds, out _) is { } big)
            {
                big.DrawString(_spriteBatch, text, position, color, 0f, Vector2.Zero,
                    new Vector2(ds, ds), SpriteEffects.None, 0f);
                return;
            }
            _spriteBatch.DrawString(font, text, position, color);
        }

        /// <summary>绘制纹理（缩放重载：PictureBox Normal/Center/Zoom/AutoSize 模式）。</summary>
        public void Draw(Texture2D texture, Vector2 position, Rectangle? sourceRectangle, Color color,
            float rotation, Vector2 origin, float scale, SpriteEffects effects, float layerDepth)
        {
            EnsureBatchOpen(nameof(Draw));
            _spriteBatch.Draw(texture, position, sourceRectangle, color, rotation, origin, scale, effects, layerDepth);
        }

        /// <summary>绘制纹理（目标矩形重载：PictureBox StretchImage 模式）。</summary>
        public void Draw(Texture2D texture, Rectangle destinationRectangle, Rectangle? sourceRectangle, Color color,
            float rotation, Vector2 origin, SpriteEffects effects, float layerDepth)
        {
            EnsureBatchOpen(nameof(Draw));
            _spriteBatch.Draw(texture, destinationRectangle, sourceRectangle, color, rotation, origin, effects, layerDepth);
        }
    }

    /// <summary>
    /// <see cref="UIDrawContext.PushAppearance"/> 返回的作用域句柄：离开 using 自动弹出，
    /// 保证嵌套控件/异常路径都不会把圆角状态泄漏给兄弟控件。
    /// </summary>
    public readonly struct AppearanceScope : IDisposable
    {
        private readonly UIDrawContext _owner;

        internal AppearanceScope(UIDrawContext owner)
        {
            _owner = owner;
        }

        public void Dispose() => _owner?.PopAppearance();
    }

    /// <summary>
    /// <see cref="UIDrawContext.PushClip"/> 返回的作用域句柄：
    /// using 语句离开作用域时自动 <see cref="UIDrawContext.PopClip"/>，杜绝裁剪泄漏。
    /// </summary>
    public readonly struct ClipScope : IDisposable
    {
        private readonly UIDrawContext _owner;

        internal ClipScope(UIDrawContext owner)
        {
            _owner = owner;
        }

        public void Dispose() => _owner?.PopClip();
    }
}
