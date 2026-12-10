using Microsoft.Xna;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Rendering.Sprites
{
    /// <summary>
    /// 精灵渲染上下文：继承 <see cref="BasicRenderContext"/>，并向渲染器暴露
    /// <see cref="SpriteBatchExpansion"/> 的全部 2D 图元绘制方法（矩形/线/圆/弧/椭圆/多边形 × 描边与填充）。
    /// 全部方法为转发实现，签名与语义同 <see cref="SpriteBatchExpansion"/>，供 <see cref="SpriteRenderer"/> 在批次内绘制调试图元。
    /// </summary>
    public class SpriteRenderContext : BasicRenderContext
    {
        internal SpriteRenderContext(SpriteBatch spriteBatch) : base(spriteBatch) { }

        /// <summary>当前批次（供通用绘制器直接使用，如 <see cref="NineSliceDrawer"/>）。</summary>
        internal SpriteBatch Batch => SpriteBatch;

        public void DrawRectangle(RectangleF rectangle, Color color, float thickness = 1.0f, float layerDepth = 0)
        {
            SpriteBatch.DrawRectangle(rectangle, color, thickness, layerDepth);
        }

        public void DrawRectangle(float x, float y, float width, float height, Color color, float thickness = 1.0f, float layerDepth = 0)
        {
            SpriteBatch.DrawRectangle(x, y, width, height, color, thickness, layerDepth);
        }

        public void DrawRectangle(Vector2 location, Vector2 size, Color color, float thickness = 1.0f, float layerDepth = 0)
        {
            SpriteBatch.DrawRectangle(location, size, color, thickness, layerDepth);
        }

        public void DrawRectangle(Rectangle rectangle, Color color, int thickness = 1, int layerDepth = 0)
        {
            SpriteBatch.DrawRectangle(rectangle, color, thickness, layerDepth);
        }

        public void DrawRectangle(int x, int y, int width, int height, Color color, int thickness = 1, float layerDepth = 0)
        {
            SpriteBatch.DrawRectangle(x, y, width, height, color, thickness, layerDepth);
        }

        public void DrawRectangle(Point location, Point size, Color color, int thickness = 1, float layerDepth = 0)
        {
            SpriteBatch.DrawRectangle(location, size, color, thickness, layerDepth);
        }

        public void FillRectangle(RectangleF rectangle, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillRectangle(rectangle, color, layerDepth);
        }

        public void FillRectangle(float x, float y, float width, float height, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillRectangle(x, y, width, height, color, layerDepth);
        }

        public void FillRectangle(Vector2 location, Vector2 size, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillRectangle(location, size, color, layerDepth);
        }

        public void FillRectangle(Rectangle rectangle, Color color, int layerDepth = 0)
        {
            SpriteBatch.FillRectangle(rectangle, color, layerDepth);
        }

        public void FillRectangle(int x, int y, int width, int height, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillRectangle(x, y, width, height, color, layerDepth);
        }

        public void FillRectangle(Point location, Point size, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillRectangle(location, size, color, layerDepth);
        }

        public void DrawLine(float x1, float y1, float x2, float y2, Color color, float thickness = 1f, float layerDepth = 0)
        {
            SpriteBatch.DrawLine(x1, y1, x2, y2, color, thickness, layerDepth);
        }

        public void DrawLine(Vector2 start, Vector2 end, Color color, float thickness = 1f, float layerDepth = 0)
        {
            SpriteBatch.DrawLine(start, end, color, thickness, layerDepth);
        }

        public void DrawLine(int x1, int y1, int x2, int y2, Color color, int thickness = 1, float layerDepth = 0)
        {
            SpriteBatch.DrawLine(x1, y1, x2, y2, color, thickness, layerDepth);
        }

        public void DrawLine(Point start, Point end, Color color, int thickness = 1, int layerDepth = 0)
        {
            SpriteBatch.DrawLine(start, end, color, thickness, layerDepth);
        }

        public void DrawLines(Vector2[] points, Color color, float thickness = 1f, float layerDepth = 0)
        {
            SpriteBatch.DrawLines(points, color, thickness, layerDepth);
        }

        public void DrawLines(Point[] points, Color color, float thickness = 1f, float layerDepth = 0)
        {
            SpriteBatch.DrawLines(points, color, thickness, layerDepth);
        }

        public void DrawCircle(CircleF circle, Color color, float thickness = 1f, int segments = 32, float layerDepth = 0)
        {
            SpriteBatch.DrawCircle(circle, color, thickness, segments, layerDepth);
        }

        public void DrawCircle(float x, float y, float radius, Color color, float thickness = 1f, int segments = 32, float layerDepth = 0)
        {
            SpriteBatch.DrawCircle(x, y, radius, color, thickness, segments, layerDepth);
        }

        public void DrawCircle(Vector2 center, float radius, Color color, float thickness = 1f, int segments = 32, float layerDepth = 0)
        {
            SpriteBatch.DrawCircle(center, radius, color, thickness, segments, layerDepth);
        }

        public void DrawCircle(Circle circle, Color color, int thickness = 1, int segments = 32, float layerDepth = 0)
        {
            SpriteBatch.DrawCircle(circle, color, thickness, segments, layerDepth);
        }

        public void DrawCircle(int x, int y, int radius, Color color, int thickness = 1, int segments = 32, float layerDepth = 0)
        {
            SpriteBatch.DrawCircle(x, y, radius, color, thickness, segments, layerDepth);
        }

        public void DrawCircle(Point center, int radius, Color color, int thickness = 1, int segments = 32, float layerDepth = 0)
        {
            SpriteBatch.DrawCircle(center, radius, color, thickness, segments, layerDepth);
        }

        public void FillCircle(CircleF circle, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillCircle(circle, color, layerDepth);
        }

        public void FillCircle(float x, float y, float radius, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillCircle(x, y, radius, color, layerDepth);
        }

        public void FillCircle(Vector2 center, float radius, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillCircle(center, radius, color, layerDepth);
        }

        public void FillCircle(Circle circle, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillCircle(circle, color, layerDepth);
        }

        public void FillCircle(int x, int y, int radius, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillCircle(x, y, radius, color, layerDepth);
        }

        public void FillCircle(Point center, int radius, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillCircle(center, radius, color, layerDepth);
        }

        public void DrawArc(float x, float y, float width, float height, float startAngle, float sweepAngle, Color color, float thickness = 1f, float layerDepth = 0)
        {
            SpriteBatch.DrawArc(x, y, width, height, startAngle, sweepAngle, color, thickness, layerDepth);
        }

        public void DrawArc(Vector2 center, Vector2 size, float startAngle, float sweepAngle, Color color, float thickness = 1f, float layerDepth = 0)
        {
            SpriteBatch.DrawArc(center, size, startAngle, sweepAngle, color, thickness, layerDepth);
        }

        public void DrawArc(int x, int y, int width, int height, int startAngle, int sweepAngle, Color color, int thickness = 1, float layerDepth = 0)
        {
            SpriteBatch.DrawArc(x, y, width, height, startAngle, sweepAngle, color, thickness, layerDepth);
        }

        public void DrawArc(Point center, Point size, int startAngle, int sweepAngle, Color color, int thickness = 1, float layerDepth = 0)
        {
            SpriteBatch.DrawArc(center, size, startAngle, sweepAngle, color, thickness, layerDepth);
        }

        public void DrawArc(RectangleF exteriorRectangle, float startAngle, float sweepAngle, Color color, float thickness = 1f, float layerDepth = 0)
        {
            SpriteBatch.DrawArc(exteriorRectangle, startAngle, sweepAngle, color, thickness, layerDepth);
        }

        public void DrawArc(Rectangle exteriorRectangle, int startAngle, int sweepAngle, Color color, int thickness = 1, float layerDepth = 0)
        {
            SpriteBatch.DrawArc(exteriorRectangle, startAngle, sweepAngle, color, thickness, layerDepth);
        }

        public void DrawEllipse(EllipseF ellipse, Color color, float thickness = 1f, float layerDepth = 0)
        {
            SpriteBatch.DrawEllipse(ellipse, color, thickness, layerDepth);
        }

        public void DrawEllipse(float x, float y, float radiusX, float radiusY, Color color, float thickness = 1f, float layerDepth = 0)
        {
            SpriteBatch.DrawEllipse(x, y, radiusX, radiusY, color, thickness, layerDepth);
        }

        public void DrawEllipse(Ellipse ellipse, Color color, int thickness = 1, float layerDepth = 0)
        {
            SpriteBatch.DrawEllipse(ellipse, color, thickness, layerDepth);
        }

        public void DrawEllipse(int x, int y, int radiusX, int radiusY, Color color, int thickness = 1, float layerDepth = 0)
        {
            SpriteBatch.DrawEllipse(x, y, radiusX, radiusY, color, thickness, layerDepth);   
        }

        public void FillEllipse(EllipseF ellipse, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillEllipse(ellipse, color, layerDepth);
        }

        public void FillEllipse(float x, float y, float a, float b, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillEllipse(x, y, a, b, color, layerDepth);
        }

        public void FillEllipse(Ellipse ellipse, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillEllipse(ellipse, color, layerDepth);
        }

        public void FillEllipse(int x, int y, int a, int b, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillEllipse(x, y, a, b, color, layerDepth);
        }

        public void DrawPolygon(PolygonF polygon, Color color, float thickness = 1.0f, float layerDepth = 0)
        {
            SpriteBatch.DrawPolygon(polygon, color, thickness, layerDepth);
        }

        public void DrawPolygon(IEnumerable<Vector2> vertices, Color color, float thickness = 1.0f, float layerDepth = 0)
        {
            SpriteBatch.DrawPolygon(vertices, color, thickness, layerDepth);
        }

        public void DrawPolygon(Vector2[] vertices, Color color, float thickness = 1.0f, float layerDepth = 0)
        {
            SpriteBatch.DrawPolygon(vertices, color, thickness, layerDepth);
        }

        public void DrawPolygon(Polygon polygon, Color color, int thickness = 1, float layerDepth = 0)
        {
            SpriteBatch.DrawPolygon(polygon, color, thickness, layerDepth);
        }

        public void DrawPolygon(IEnumerable<Point> vertices, Color color, int thickness = 1, float layerDepth = 0)
        {
            SpriteBatch.DrawPolygon(vertices, color, thickness, layerDepth);
        }

        public void DrawPolygon(Point[] vertices, Color color, int thickness = 1, float layerDepth = 0)
        {
            SpriteBatch.DrawPolygon(vertices, color, thickness, layerDepth);
        }

        public void FillPolygon(PolygonF polygon, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillPolygon(polygon, color, layerDepth);
        }

        public void FillPolygon(Vector2[] vertices, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillPolygon(vertices, color, layerDepth);
        }

        public void FillPolygon(IEnumerable<Vector2> vertices, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillPolygon(vertices, color, layerDepth);
        }

        public void FillPolygon(Polygon polygon, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillPolygon(polygon, color, layerDepth);
        }

        public void FillPolygon(Point[] vertices, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillPolygon(vertices, color, layerDepth);
        }

        public void FillPolygon(IEnumerable<Point> vertices, Color color, float layerDepth = 0)
        {
            SpriteBatch.FillPolygon(vertices, color, layerDepth);
        } 
    }       
}

