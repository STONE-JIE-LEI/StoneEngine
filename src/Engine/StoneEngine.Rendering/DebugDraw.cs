using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine;
using StoneEngine.Core;
using StoneEngine.Rendering.Text;
using System;
using System.Collections.Generic;
using System.Text;

namespace StoneEngine.Rendering
{
    /// <summary>
    /// 调试绘制辅助：把「sb.Begin(transformMatrix: camera.GetViewMatrix()) … sb.End()」样板收进一个
    /// <see cref="IDisposable"/> 作用域，绘制调用直接以<b>世界坐标</b>书写，无需手动做屏幕↔世界换算。
    /// <para>
    /// 典型用法（挂在 RenderManager.Rendered 上，绘制世界空间叠层）：
    /// <code>
    /// _renderManager.Rendered += (s, e) =>
    /// {
    ///     using var g = DebugDraw.World(e.SpriteBatch, _camera);
    ///     g.DrawLine(playerPos, targetPos, Color.Yellow, 1.5f);
    /// };
    /// </code>
    /// 退出 using 作用域时自动 <c>sb.End()</c>，杜绝「忘了 Begin / 忘了 End / 忘了传 transformMatrix」三类错误。
    /// </para>
        /// 所有图元委托 <see cref="SpriteBatchExpansion"/>；World 模式下传入的坐标即世界坐标。
    /// 注意：<see cref="SpriteBatchExpansion.FillPolygon"/> 走 BasicEffect 直接绘制、不读取批级矩阵，
    /// 因此本类对其顶点做 CPU 预变换（乘 <see cref="ICamera2D.GetViewToScreenMatrix"/> 返回的"世界→窗口"矩阵），
    /// 保证填充多边形与世界空间语义一致（同 CanvasDrawContext）。
    /// <para>
    /// <b>★ 坐标对齐关键</b>：<see cref="RenderManager"/> 在 <c>Rendered</c> 事件触发时，场景已渲染进
    /// 设计分辨率 RT 并经信箱缩放 blit 到窗口的 <c>presentRect</c>，批的视口已是整块后备缓冲（窗口像素空间）。
    /// 若 World 模式只应用"世界→设计"的视图矩阵，世界几何会被画到后备缓冲左上角、与 blit 进 presentRect
    /// 的画面错位（窗口 ≠ 虚拟分辨率时必然错位）。故 <see cref="World"/> 实际应用的是
    /// <see cref="ICamera2D.GetViewToScreenMatrix"/>（世界→设计→窗口，含信箱缩放与偏移），
    /// 使世界坐标正好落到窗口画面之上。该矩阵同样被 <see cref="FillPolygon"/> 的 CPU 预变换复用。
    /// </para>
    /// 若只需屏幕像素空间叠层（固定准星、角落文本），用 <see cref="Screen"/> 工厂（单位矩阵，坐标即后备缓冲像素）。
    /// </summary>
    public sealed class DebugDraw : IDisposable
    {
        private readonly SpriteBatch _spriteBatch;
        private readonly Matrix _worldMatrix;   // FillPolygon 的 CPU 预变换矩阵
        private bool _disposed;

        private DebugDraw(SpriteBatch spriteBatch, Matrix worldMatrix)
        {
            _spriteBatch = spriteBatch;
            _worldMatrix = worldMatrix;
        }

        /// <summary>开启一个世界空间调试绘制作用域（坐标按"世界→窗口"矩阵变换，含相机视图 + 信箱呈现变换）。相机为 null 时退化为屏幕空间。</summary>
        /// <param name="spriteBatch">SpriteBatch（通常来自 RenderManager.Rendered 的 e.SpriteBatch）。</param>
        /// <param name="camera">相机；为 null 则以屏幕空间绘制。</param>
        /// <param name="blendState">混合状态，默认 AlphaBlend（可传 BlendState.Additive 做发光）。</param>
        /// <param name="sortMode">排序模式，默认 Deferred。</param>
        /// <remarks>
        /// 应用于 <c>Rendered</c> 之后、批已结束于后备缓冲（窗口像素空间）的场景时，仅用视图矩阵会让世界几何错位；
        /// 故此处使用 <see cref="ICamera2D.GetViewToScreenMatrix"/>，使世界坐标直接落到 blit 进窗口的画面之上，
        /// 窗口尺寸 ≠ 虚拟分辨率（信箱/拉伸）时仍对齐。
        /// </remarks>
        public static DebugDraw World(SpriteBatch spriteBatch, ICamera2D? camera,
            BlendState? blendState = null, SpriteSortMode sortMode = SpriteSortMode.Deferred)
            => Create(spriteBatch, camera != null ? camera.GetViewToScreenMatrix() : Matrix.Identity, blendState, sortMode);

        /// <summary>开启一个屏幕空间调试绘制作用域（单位矩阵，坐标即像素）。</summary>
        public static DebugDraw Screen(SpriteBatch spriteBatch,
            BlendState? blendState = null, SpriteSortMode sortMode = SpriteSortMode.Deferred)
            => Create(spriteBatch, Matrix.Identity, blendState, sortMode);

        private static DebugDraw Create(SpriteBatch spriteBatch, Matrix transform, BlendState? blendState, SpriteSortMode sortMode)
        {
            spriteBatch.Begin(
                sortMode,
                blendState ?? BlendState.AlphaBlend,
                SamplerState.LinearClamp,
                DepthStencilState.None,
                RasterizerState.CullCounterClockwise,
                null,
                transform);
            return new DebugDraw(spriteBatch, transform);
        }

        // ====== 线 / 折线 ======

        /// <summary>绘制线段（世界坐标）。</summary>
        public void DrawLine(Vector2 start, Vector2 end, Color color, float thickness = 1f, float layerDepth = 0)
            => _spriteBatch.DrawLine(start, end, color, thickness, layerDepth);

        /// <summary>绘制线段（分量版，世界坐标）。</summary>
        public void DrawLine(float x1, float y1, float x2, float y2, Color color, float thickness = 1f, float layerDepth = 0)
            => _spriteBatch.DrawLine(x1, y1, x2, y2, color, thickness, layerDepth);

        /// <summary>绘制折线（依次连接点列，不闭合）。</summary>
        public void DrawLines(Vector2[] points, Color color, float thickness = 1f, float layerDepth = 0)
            => _spriteBatch.DrawLines(points, color, thickness, layerDepth);

        // ====== 矩形 ======

        /// <summary>绘制空心矩形边框（世界坐标）。</summary>
        public void DrawRectangle(RectangleF rectangle, Color color, float thickness = 1f, float layerDepth = 0)
            => _spriteBatch.DrawRectangle(rectangle, color, thickness, layerDepth);

        /// <summary>绘制空心矩形边框（位置+尺寸，世界坐标）。</summary>
        public void DrawRectangle(Vector2 location, Vector2 size, Color color, float thickness = 1f, float layerDepth = 0)
            => _spriteBatch.DrawRectangle(location, size, color, thickness, layerDepth);

        /// <summary>填充实心矩形（世界坐标）。</summary>
        public void FillRectangle(RectangleF rectangle, Color color, float layerDepth = 0)
            => _spriteBatch.FillRectangle(rectangle, color, layerDepth);

        /// <summary>填充实心矩形（位置+尺寸，世界坐标）。</summary>
        public void FillRectangle(Vector2 location, Vector2 size, Color color, float layerDepth = 0)
            => _spriteBatch.FillRectangle(location, size, color, layerDepth);

        // ====== 圆 ======

        /// <summary>绘制空心圆（世界坐标）。</summary>
        public void DrawCircle(Vector2 center, float radius, Color color, float thickness = 1f, int segments = 32, float layerDepth = 0)
            => _spriteBatch.DrawCircle(center, radius, color, thickness, segments, layerDepth);

        /// <summary>填充实心圆（世界坐标）。</summary>
        public void FillCircle(Vector2 center, float radius, Color color, float layerDepth = 0)
            => _spriteBatch.FillCircle(center, radius, color, layerDepth);

        // ====== 圆弧 / 椭圆 ======

        /// <summary>绘制圆弧（角度制，世界坐标）。</summary>
        public void DrawArc(Vector2 center, Vector2 size, float startAngle, float sweepAngle, Color color, float thickness = 1f, float layerDepth = 0)
            => _spriteBatch.DrawArc(center, size, startAngle, sweepAngle, color, thickness, layerDepth);

        /// <summary>绘制空心椭圆（世界坐标）。</summary>
        public void DrawEllipse(Vector2 center, float radiusX, float radiusY, Color color, float thickness = 1f, float layerDepth = 0)
            => _spriteBatch.DrawEllipse(center.X, center.Y, radiusX, radiusY, color, thickness, layerDepth);

        /// <summary>填充实心椭圆（世界坐标）。</summary>
        public void FillEllipse(Vector2 center, float radiusX, float radiusY, Color color, float layerDepth = 0)
            => _spriteBatch.FillEllipse(center.X, center.Y, radiusX, radiusY, color, layerDepth);

        // ====== 多边形 ======

        /// <summary>填充实心三角形（世界坐标，含相机预变换）。</summary>
        public void FillTriangle(Vector2 a, Vector2 b, Vector2 c, Color color, float layerDepth = 0)
            => FillPolygon(new[] { a, b, c }, color, layerDepth);

        /// <summary>绘制三角形边框（世界坐标）。</summary>
        public void DrawTriangle(Vector2 a, Vector2 b, Vector2 c, Color color, float thickness = 1f, float layerDepth = 0)
        {
            _spriteBatch.DrawLine(a, b, color, thickness, layerDepth);
            _spriteBatch.DrawLine(b, c, color, thickness, layerDepth);
            _spriteBatch.DrawLine(c, a, color, thickness, layerDepth);
        }

        /// <summary>绘制多边形边框（按顶点顺序闭合连线，世界坐标）。</summary>
        public void DrawPolygon(Vector2[] vertices, Color color, float thickness = 1f, float layerDepth = 0)
            => _spriteBatch.DrawPolygon(vertices, color, thickness, layerDepth);

        /// <summary>绘制多边形边框（点列版，世界坐标）。</summary>
        public void DrawPolygon(IEnumerable<Vector2> vertices, Color color, float thickness = 1f, float layerDepth = 0)
            => _spriteBatch.DrawPolygon(vertices, color, thickness, layerDepth);

        /// <summary>
        /// 填充实心多边形（世界空间）。因上游 <see cref="SpriteBatchExpansion.FillPolygon"/> 的三角形走
        /// BasicEffect 直接绘制、不读取批级矩阵，此处先对顶点做 CPU 预变换（乘相机视图矩阵）再提交，
        /// 保证与世界空间语义一致。
        /// </summary>
        public void FillPolygon(IEnumerable<Vector2> vertices, Color color, float layerDepth = 0)
        {
            if (vertices == null) return;
            var transformed = new List<Vector2>();
            foreach (var v in vertices)
                transformed.Add(Vector2.Transform(v, _worldMatrix));
            _spriteBatch.FillPolygon(transformed, color, layerDepth);
        }

        /// <summary>填充实心多边形（数组版，世界空间，含 CPU 预变换）。</summary>
        public void FillPolygon(Vector2[] vertices, Color color, float layerDepth = 0)
            => FillPolygon((IEnumerable<Vector2>)vertices, color, layerDepth);

        // ====== 曲线 ======

        /// <summary>绘制平滑曲线（Catmull-Rom 基样条，世界坐标）。</summary>
        public void DrawCurve(Vector2[] points, Color color, float tension = 0.5f, float thickness = 1f, float layerDepth = 0)
            => _spriteBatch.DrawCurve(points, color, tension, thickness, layerDepth);

        /// <summary>绘制二次贝塞尔曲线（世界坐标）。</summary>
        public void DrawBezier(Vector2 start, Vector2 control, Vector2 end, Color color, float thickness = 1f, float layerDepth = 0)
            => _spriteBatch.DrawBezier(start, control, end, color, thickness, layerDepth);

        /// <summary>绘制三次贝塞尔曲线（世界坐标）。</summary>
        public void DrawBezier(Vector2 start, Vector2 control1, Vector2 control2, Vector2 end, Color color, float thickness = 1f, float layerDepth = 0)
            => _spriteBatch.DrawBezier(start, control1, control2, end, color, thickness, layerDepth);

        /// <summary>绘制连续多段三次贝塞尔曲线（世界坐标）。</summary>
        public void DrawBeziers(Vector2[] points, Color color, float thickness = 1f, float layerDepth = 0)
            => _spriteBatch.DrawBeziers(points, color, thickness, layerDepth);

        // ====== 文本（对齐 CanvasDrawContext 的文本能力，经 IFont 抽象） ======

        /// <summary>绘制文本（经 <see cref="IFont"/> 抽象，转发至当前 SpriteBatch）。
        /// 坐标空间与 <see cref="World"/> / <see cref="Screen"/> 模式一致：World 模式下为<b>世界坐标</b>，Screen 模式下为<b>后备缓冲像素坐标</b>。</summary>
        /// <param name="font">字体实例。</param>
        /// <param name="text">文本内容（显式 '\n' 换行）。</param>
        /// <param name="position">绘制位置（当前 DebugDraw 模式对应的坐标空间）。</param>
        /// <param name="color">颜色。</param>
        /// <param name="layerDepth">图层深度。</param>
        public void DrawString(IFont font, string text, Vector2 position, Color color, float layerDepth = 0)
        {
            // 字体/文本缺失时静默跳过：调试绘制不该因为调用方没备好字体而崩掉整帧。
            if (font == null || string.IsNullOrEmpty(text)) return;
            font.DrawString(_spriteBatch, text, position, color, 0f, Vector2.Zero, Vector2.One, SpriteEffects.None, layerDepth);
        }

        /// <summary>绘制文本（完整参数版）。</summary>
        public void DrawString(IFont font, string text, Vector2 position, Color color,
            float rotation, Vector2 origin, Vector2 scale, SpriteEffects effects, float layerDepth)
        {
            if (font == null || string.IsNullOrEmpty(text)) return;
            font.DrawString(_spriteBatch, text, position, color, rotation, origin, scale, effects, layerDepth);
        }

        /// <summary>绘制文本（<see cref="StringBuilder"/> 版）。</summary>
        public void DrawString(IFont font, StringBuilder text, Vector2 position, Color color, float layerDepth = 0)
        {
            if (font == null || text == null || text.Length == 0) return;
            font.DrawString(_spriteBatch, text, position, color, 0f, Vector2.Zero, Vector2.One, SpriteEffects.None, layerDepth);
        }

        /// <summary>底层 SpriteBatch（逃生舱：需要本类未直接封装的绘制时可用；请仍在 using 作用域内调用）。</summary>
        public SpriteBatch Batch => _spriteBatch;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _spriteBatch.End();
        }
    }
}
