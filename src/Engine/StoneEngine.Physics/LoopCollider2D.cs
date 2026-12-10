using Microsoft.Xna.Framework;
using System;

namespace StoneEngine.Physics
{
    /// <summary>
    /// 闭环链碰撞体描述（以像素为单位）。纯数据描述类型，配合 <see cref="RigidBody2D"/> 使用：
    /// 设置后调用 <c>RigidBody2D.AddCollider(LoopCollider2D)</c> / <c>WithLoop(...)</c> 即创建对应的
    /// Aether 链 Fixture（<c>Body.CreateLoopShape</c>）。
    /// 支持链式写法：<c>new LoopCollider2D(verts).SetOffset(...)</c>。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="PolygonCollider2D"/> 的差异：
    /// <list type="bullet">
    /// <item>顶点<b>允许凹</b>：链逐段精确表达，不做凸包化（<c>CreatePolygon</c> 会静默把凹顶点表凸化）。</item>
    /// <item>段数不限（实测 195 顶点不截断），适合"瓦片连通区域合并成大多边形"这类长边界。</item>
    /// <item><b>无面积/质量</b> ⇒ 请配合 <c>Static</c>/<c>Kinematic</c> 刚体使用（动态体用链形状会得到零质量）。</item>
    /// <item><b>两侧碰撞、任意绕向均可</b>（Aether.Physics2D 类文档原文：<i>"The chain has two-sided
    /// collision, so you can use inside and outside collision. Therefore, you may use any winding order."</i>，
    /// 并经 ConsoleVerify `TILEUNION` 段四面实测：内/外、正/反绕向行为一致）。
    /// 本引擎仍按统一绕向生成（材料恒在 <c>cross(行进方向, 指向材料) &gt; 0</c> 侧，
    /// 外环有向面积 &gt;0 / 洞环 &lt;0）—— 这是几何自洽约定，不是阻挡成立的前提。</item>
    /// </list>
    /// 约束：顶点表 ≥3 个、不自交；"与首点重合的尾点"会被自动去掉（物理侧视其为零长边）。
    /// </remarks>
    public struct LoopCollider2D
    {
        /// <summary>顶点数组（像素坐标，相对刚体中心，<see cref="Offset"/> 会整体平移；不重复首点）。</summary>
        public Vector2[] Vertices { get; }

        /// <summary>所有顶点整体相对刚体质心的偏移（像素），默认 (0,0)。</summary>
        public Vector2 Offset = Vector2.Zero;

        /// <summary>创建闭环链碰撞体。</summary>
        /// <param name="vertices">顶点数组，至少 3 个（像素坐标，按行进顺序排列）。</param>
        /// <exception cref="ArgumentException"><paramref name="vertices"/> 为 null 或少于 3 个顶点时抛出。</exception>
        public LoopCollider2D(Vector2[] vertices)
        {
            if (vertices == null || vertices.Length < 3)
                throw new ArgumentException("LoopCollider2D 至少需要 3 个顶点。", nameof(vertices));
            Vertices = (Vector2[])vertices.Clone();
        }

        /// <summary>设置整体偏移（像素）并返回自身，支持链式调用。</summary>
        /// <param name="offset">相对刚体质心的整体偏移。</param>
        /// <returns>当前碰撞体。</returns>
        public LoopCollider2D SetOffset(Vector2 offset)
        {
            Offset = offset;
            return this;
        }
    }
}
