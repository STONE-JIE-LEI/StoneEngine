using Microsoft.Xna.Framework;
using StoneEngine.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace StoneEngine.Physics
{
    /// <summary>
    /// 矩形碰撞体描述（以像素为单位）。
    /// 纯数据描述类型，配合 <see cref="RigidBody2D"/> 使用：设置后调用
    /// <c>AddCollider</c> 系列方法即创建对应的 Aether 矩形 Fixture。
    /// 支持链式写法：<c>new BoxCollider2D(w, h).SetOffset(...).SetDensity(...)</c>。
    /// </summary>
    public struct BoxCollider2D
    {
        /// <summary>矩形尺寸（宽高，像素）。</summary>
        public Vector2 Size { get; }

        /// <summary>矩形中心相对刚体质心的偏移（像素），默认 (0,0)。</summary>
        public Vector2 Offset = Vector2.Zero;

        /// <summary>材质密度，参与质量计算，默认 1。</summary>
        public float Density = 1f;

        /// <summary>创建矩形碰撞体。</summary>
        /// <param name="size">宽高（像素），须为正数。</param>
        public BoxCollider2D(Vector2 size)
        {
            Size = size;
        }

        /// <summary>创建矩形碰撞体。</summary>
        /// <param name="width">宽度（像素）。</param>
        /// <param name="height">高度（像素）。</param>
        public BoxCollider2D(float width, float height)
        {
            Size = new Vector2(width, height);
        }

        /// <summary>设置中心偏移（像素）并返回自身，支持链式调用。</summary>
        /// <param name="offset">相对刚体质心的偏移。</param>
        /// <returns>当前碰撞体。</returns>
        public BoxCollider2D SetOffset(Vector2 offset)
        {
            Offset = offset; return this;
        }

        /// <summary>设置材质密度并返回自身，支持链式调用。</summary>
        /// <param name="density">密度值（≥0；0 表示静态质量）。</param>
        /// <returns>当前碰撞体。</returns>
        public BoxCollider2D SetDensity(float density)
        {
            Density = density; return this;
        }
    }
}
