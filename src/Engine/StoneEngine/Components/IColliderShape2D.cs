using Microsoft.Xna.Framework;
using StoneEngine.Core;

namespace StoneEngine.Components
{
    /// <summary>
    /// 「可提供 2D 碰撞体世界几何」的组件契约（由 <c>RigidBody2D</c> 实现）。
    /// <para>
    /// 触发器系统（<c>StoneEngine.Triggers</c>）<b>禁止依赖</b> <c>StoneEngine.Physics</c>，
    /// 但又需要按碰撞体形状做触发判定，故把「取世界多边形」抽到引擎主程序集的接口上：
    /// 物理模块实现它，触发器模块只面向接口编程，依赖方向保持单向。
    /// </para>
    /// <para>
    /// 几何约定与物理/调试轮廓一致：Body 世界中心 = 节点世界位置 + <c>RigidBody2D.Offset</c>；
    /// 形状偏移/顶点是 Body 局部像素，随节点世界旋转；<b>物理不应用节点缩放</b>。
    /// </para>
    /// </summary>
    public interface IColliderShape2D : IComponent
    {
        /// <summary>是否配置了有效的碰撞体形状（None / 零尺寸 / 顶点不足时为 false）。</summary>
        bool HasColliderShape { get; }

        /// <summary>
        /// 取碰撞体在世界坐标下的多边形（Box=4 顶点、Circle=多边形近似、Polygon/Loop=顶点变换）。
        /// 形状无效、未挂载节点或几何退化时返回 false。
        /// </summary>
        /// <param name="polygon">世界多边形（false 时为空）。</param>
        /// <returns>是否取到有效多边形。</returns>
        bool TryGetWorldPolygon(out PolygonF polygon);

        /// <summary>碰撞体世界中心（Body 中心；用于事件接触点展示）。</summary>
        Vector2 GetWorldCenter();
    }
}
