using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Physics
{
    /// <summary>
    /// 圆形碰撞体描述（以像素为单位）。
    /// 纯数据描述类型，配合 <see cref="RigidBody2D"/> 使用：设置后调用
    /// <c>AddCollider</c> 系列方法即创建对应的 Aether 圆形 Fixture。
    /// 支持链式写法：<c>new CircleCollider2D(radius).SetOffset(...).SetDensity(...)</c>。
    /// </summary>
    public struct CircleCollider2D
    {
        /// <summary>圆半径（像素）。</summary>
        public float Radius { get; }

        /// <summary>圆心相对刚体质心的偏移（像素），默认 (0,0)。</summary>
        public Vector2 Offset = Vector2.Zero;

        /// <summary>材质密度，参与质量计算，默认 1。</summary>
        public float Density = 1f;

        /// <summary>创建圆形碰撞体。</summary>
        /// <param name="radius">圆半径（像素），须为正数。</param>
        public CircleCollider2D(float radius)
        {
            Radius = radius;
        }

        /// <summary>设置圆心偏移（像素）并返回自身，支持链式调用。</summary>
        /// <param name="offset">相对刚体质心的偏移。</param>
        /// <returns>当前碰撞体。</returns>
        public CircleCollider2D SetOffset(Vector2 offset)
        {
            Offset = offset;
            return this;
        }

        /// <summary>设置材质密度并返回自身，支持链式调用。</summary>
        /// <param name="density">密度值（≥0；0 表示静态质量）。</param>
        /// <returns>当前碰撞体。</returns>
        public CircleCollider2D SetDensity(float density)
        {
            Density = density;
            return this;
        }
    }
}
