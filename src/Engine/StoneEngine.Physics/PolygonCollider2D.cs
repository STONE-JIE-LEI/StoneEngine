using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Physics
{
    /// <summary>
    /// 多边形碰撞体描述（以像素为单位）。
    /// 纯数据描述类型，配合 <see cref="RigidBody2D"/> 使用：设置后调用
    /// <c>AddCollider</c> 系列方法即创建对应的 Aether 多边形 Fixture。
    /// 支持链式写法：<c>new PolygonCollider2D(verts).SetOffset(...).SetDensity(...)</c>。
    /// </summary>
    /// <remarks>
    /// 约束：
    /// 顶点顺序必须为顺时针或逆时针，不能自相交，且必须为凸多边形（Aether 会自动三角剖分）。
    /// 若需要凹多边形：将其拆为多个 <see cref="RigidBody2D"/>（每个子形状一个凸多边形），
    /// 挂在同一 <c>Node</c> 的多个子节点上。
    /// </remarks>
    public struct PolygonCollider2D
    {
        /// <summary>顶点数组（像素坐标，相对刚体中心，<see cref="Offset"/> 会整体平移）。</summary>
        public Vector2[] Vertices { get; }

        /// <summary>所有顶点整体相对刚体质心的偏移（像素），默认 (0,0)。</summary>
        public Vector2 Offset = Vector2.Zero;

        /// <summary>材质密度，参与质量计算，默认 1。</summary>
        public float Density = 1f;

        /// <summary>创建多边形碰撞体。</summary>
        /// <param name="vertices">顶点数组，至少 3 个且为凸多边形（像素坐标）。</param>
        /// <exception cref="ArgumentException"><paramref name="vertices"/> 为 null 或少于 3 个顶点时抛出。</exception>
        public PolygonCollider2D(Vector2[] vertices)
        {
            if (vertices == null || vertices.Length < 3)
                throw new ArgumentException("PolygonCollider2D 至少需要 3 个顶点。", nameof(vertices));
            Vertices = (Vector2[])vertices.Clone();
        }

        /// <summary>设置整体偏移（像素）并返回自身，支持链式调用。</summary>
        /// <param name="offset">相对刚体质心的整体偏移。</param>
        /// <returns>当前碰撞体。</returns>
        public PolygonCollider2D SetOffset(Vector2 offset)
        {
            Offset = offset;
            return this;
        }

        /// <summary>设置材质密度并返回自身，支持链式调用。</summary>
        /// <param name="density">密度值（≥0；0 表示静态质量）。</param>
        /// <returns>当前碰撞体。</returns>
        public PolygonCollider2D SetDensity(float density)
        {
            Density = density;
            return this;
        }
    }
}
