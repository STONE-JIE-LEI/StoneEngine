using System;
using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Rendering.Sprites;

namespace StoneEngine.Editor.SceneViewport
{
    /// <summary>屏幕/世界坐标系下的轴对齐包围盒（AABB）。</summary>
    public readonly struct WorldAabb
    {
        public WorldAabb(Vector2 min, Vector2 max)
        {
            Min = min;
            Max = max;
        }

        public Vector2 Min { get; }
        public Vector2 Max { get; }
        public Vector2 Center => (Min + Max) * 0.5f;
        public Vector2 Half => (Max - Min) * 0.5f;
        public Vector2 Size => Max - Min;

        public bool Contains(Vector2 point)
            => point.X >= Min.X && point.X <= Max.X && point.Y >= Min.Y && point.Y <= Max.Y;
    }

    /// <summary>
    /// 编辑器节点世界 AABB 的统一算法（选中框 / 视口拾取 / 内容作用域轮廓共用）。
    /// <para>
    /// ★ 旋转纳入变换：本地矩形（Sprite 的逻辑绘制矩形 / <see cref="IWorldBoundsProvider"/> 的本地内容包围盒 /
    /// 无包围盒节点的 48×48 标记）先按节点世界变换（含 <c>Transform</c> 旋转、缩放、父级链；Sprite 另含
    /// <c>Sprite.Rotation</c>、<c>Sprite.Scale</c>、<c>Sprite.Position</c>、<c>Pivot</c>）变换四角，再取世界轴对齐
    /// 包围盒。节点旋转时 AABB 会随真实四角变化（如 100×40 旋转 90° → 40×100；旋转 45° → 约 99×99）。
    /// </para>
    /// <para>
    /// 注意：返回的是 <b>AABB</b>（不旋转的轴对齐框），不是 OBB；TileMap 的选中轮廓仍走
    /// <c>EditorOverlay.DrawTileMapOutline</c> 的已旋转阶梯轮廓，但其拾取 AABB 与内容作用域框使用本类结果。
    /// Skeleton 的 <c>TryGetWorldPickBounds</c> 本来就把四角过世界矩阵（含旋转），沿用即可。
    /// </para>
    /// </summary>
    public static class NodeWorldBounds
    {
        /// <summary>选中框的最小半宽/半高（与旧行为一致：极小精灵或默认标记仍可看见/抓取）。</summary>
        public const float SelectionMinHalf = 8f;

        /// <summary>没有 Sprite / IWorldBoundsProvider / Skeleton 的节点，选中框用的本地半边长（48×48 标记）。</summary>
        public const float FallbackMarkerHalf = 24f;

        /// <summary>
        /// 纯数学：本地轴对齐矩形 <c>(x,y,width,height)</c> 经 <paramref name="world"/> 变换四角后的世界 AABB。
        /// 用于 <see cref="IWorldBoundsProvider"/> 的本地包围盒、TileMap/Canvas 内容、Screen 画布屏幕空间与回退标记。
        /// </summary>
        public static WorldAabb TransformLocalRect(Matrix world, float x, float y, float width, float height)
        {
            Vector2 p0 = Vector2.Transform(new Vector2(x, y), world);
            Vector2 p1 = Vector2.Transform(new Vector2(x + width, y), world);
            Vector2 p2 = Vector2.Transform(new Vector2(x + width, y + height), world);
            Vector2 p3 = Vector2.Transform(new Vector2(x, y + height), world);
            float minX = MathF.Min(MathF.Min(p0.X, p1.X), MathF.Min(p2.X, p3.X));
            float minY = MathF.Min(MathF.Min(p0.Y, p1.Y), MathF.Min(p2.Y, p3.Y));
            float maxX = MathF.Max(MathF.Max(p0.X, p1.X), MathF.Max(p2.X, p3.X));
            float maxY = MathF.Max(MathF.Max(p0.Y, p1.Y), MathF.Max(p2.Y, p3.Y));
            return new WorldAabb(new Vector2(minX, minY), new Vector2(maxX, maxY));
        }

        /// <summary>节点本地矩形经节点世界矩阵（含旋转/缩放/父级）后的世界 AABB。</summary>
        public static WorldAabb TransformLocalBounds(Transform transform, StoneEngine.Core.RectangleF localBounds)
            => TransformLocalRect(transform.GetWorldMatrix(),
                localBounds.X, localBounds.Y, localBounds.Width, localBounds.Height);

        /// <summary>
        /// Sprite 的真实世界 AABB：与 <c>SpriteRenderer</c> 的绘制参数同源 —— 位置 = <c>Sprite.WorldPosition</c>
        /// （节点世界位置 + Sprite.Position）、尺寸 = <c>LocalDrawSize × WorldScale</c>、轴心 = <c>Pivot</c>、
        /// 旋转 = <c>WorldRotation</c>（节点世界旋转 + Sprite.Rotation）。四角先转再取 AABB。
        /// </summary>
        public static bool TryGetSpriteAabb(Node node, Sprite sprite, out WorldAabb aabb)
        {
            Size2 size = sprite.LocalDrawSize;
            if (size.Width <= 0f || size.Height <= 0f)
            {
                aabb = default;
                return false;
            }
            aabb = ComputeRotatedRectAabb(sprite.WorldPosition, size.Width, size.Height,
                sprite.Pivot, sprite.WorldRotation, sprite.WorldScale);
            return true;
        }

        /// <summary>
        /// 纯数学：以 <paramref name="anchorWorld"/> 为轴心落点、本地 <paramref name="width"/>×<paramref name="height"/>
        /// 的矩形，按 <paramref name="pivot"/>（0..1）、<paramref name="scale"/>、<paramref name="rotationRad"/> 绘制后的世界 AABB。
        /// 语义与 MonoGame <c>SpriteBatch.Draw(position, source, rotation, origin = pivot*size, scale)</c> 一致。
        /// </summary>
        public static WorldAabb ComputeRotatedRectAabb(Vector2 anchorWorld, float width, float height,
            Vector2 pivot, float rotationRad, Vector2 scale)
        {
            float w = width * scale.X;
            float h = height * scale.Y;
            // 轴心（绘制原点）在矩形中的位置：左上 = (-pivot*w, -pivot*h)，右下 = ((1-pivot)*w, (1-pivot)*h)。
            float left = -pivot.X * w;
            float top = -pivot.Y * h;
            float right = left + w;
            float bottom = top + h;
            float cos = MathF.Cos(rotationRad);
            float sin = MathF.Sin(rotationRad);

            Vector2 Rotate(float x, float y)
                => new Vector2(anchorWorld.X + cos * x - sin * y, anchorWorld.Y + sin * x + cos * y);

            Vector2 p0 = Rotate(left, top);
            Vector2 p1 = Rotate(right, top);
            Vector2 p2 = Rotate(right, bottom);
            Vector2 p3 = Rotate(left, bottom);
            return new WorldAabb(
                new Vector2(MathF.Min(MathF.Min(p0.X, p1.X), MathF.Min(p2.X, p3.X)),
                            MathF.Min(MathF.Min(p0.Y, p1.Y), MathF.Min(p2.Y, p3.Y))),
                new Vector2(MathF.Max(MathF.Max(p0.X, p1.X), MathF.Max(p2.X, p3.X)),
                            MathF.Max(MathF.Max(p0.Y, p1.Y), MathF.Max(p2.Y, p3.Y))));
        }

        /// <summary>无 Sprite / 本地包围盒提供者的节点：原点周围 ±<see cref="FallbackMarkerHalf"/> 的本地标记方框，
        /// 同样经节点世界矩阵旋转/缩放后取 AABB（旋转 45° 时从 48×48 膨胀到约 68×68）。</summary>
        public static WorldAabb FallbackMarker(Node node, float localHalf = FallbackMarkerHalf)
        {
            Transform? transform = node.Transform;
            if (transform == null)
            {
                Vector2 p = Vector2.Zero;
                return new WorldAabb(p - new Vector2(localHalf), p + new Vector2(localHalf));
            }
            return TransformLocalRect(transform.GetWorldMatrix(), -localHalf, -localHalf, localHalf * 2f, localHalf * 2f);
        }
    }
}
