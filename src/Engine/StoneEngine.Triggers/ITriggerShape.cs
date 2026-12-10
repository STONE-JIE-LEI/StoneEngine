using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;

namespace StoneEngine.Triggers
{
    /// <summary>
    /// 触发器判定框的公共契约（形状抽象）。
    /// 描述一个可挂载到 <see cref="StoneEngine.Nodes.Node"/> 上的 2D 几何区域（矩形 / 圆 / 多边形），
    /// 用于定义触发器的检测范围。本接口完全独立于物理引擎（不依赖 <c>StoneEngine.Physics</c> /
    /// Aether），仅复用 <see cref="StoneEngine.Core.RectangleF"/>、<see cref="StoneEngine.Core.PolygonF"/>
    /// 等几何类型。
    /// </summary>
    /// <remarks>
    /// 设计要点：
    /// - 形状持有「相对所属节点的本地中心偏移」，世界坐标经节点
    ///   <see cref="Transform.Local2DToWorld2D"/> 合成，自动继承父节点位移 / 旋转 / 缩放；
    /// - 粗筛（AABB）使用 <see cref="ITriggerShape.GetWorldBounds(Node)"/>；精筛（精确相交 / 包含）统一把形状转成
    ///   <see cref="PolygonF"/> 后调用 Core 的多边形相交 / 包含算法，一套代码覆盖所有形状组合；
    /// - 典型实现见 <see cref="RectangleTriggerShape"/>、<see cref="CircleTriggerShape"/>、
    ///   <see cref="PolygonTriggerShape"/>。
    /// </remarks>
    /// <example>
    /// 以下示例创建一个 100×60 的矩形判定框并测试某世界点是否落入：
    /// <code>
    /// var shape = new RectangleTriggerShape(centerOffset: Vector2.Zero, width: 100, height: 60);
    /// var trigger = new Trigger(shape) { TargetMask = TriggerLayer.Player };
    /// node.Components.Add(trigger);
    /// </code>
    /// </example>
    public interface ITriggerShape
    {
        /// <summary>
        /// 获取或设置形状的中心相对于所属节点原点的本地偏移（节点局部坐标系，单位像素）。
        /// </summary>
        /// <value>
        /// 本地偏移向量。默认值为 <see cref="Vector2.Zero"/>，即形状中心与节点锚点重合。
        /// 修改此值会使形状的本地中心平移，但不会改变形状自身的尺寸或旋转。
        /// </value>
        /// <remarks>
        /// 世界坐标由 <see cref="Transform.Local2DToWorld2D"/> 将「本地偏移 + 形状顶点」合成得到，
        /// 因此偏移会随节点一起被位移 / 旋转 / 缩放。
        /// </remarks>
        Vector2 LocalOffset { get; set; }

        /// <summary>
        /// 获取该形状在世界坐标系下的轴对齐包围盒（AABB），主要用于快速粗筛。
        /// </summary>
        /// <param name="owner">拥有该形状的节点，提供世界变换（位移 / 旋转 / 缩放）。不可为 <see langword="null"/>。</param>
        /// <returns>包含该形状全部顶点的世界坐标 <see cref="RectangleF"/> 包围盒。</returns>
        /// <remarks>
        /// 返回的矩形已经是「旋转 / 缩放后」的真实包围盒，可直接用于两个形状之间的 AABB 重叠判断，
        /// 见 <see cref="TriggerShapeHelper.Intersects"/>。
        /// </remarks>
        RectangleF GetWorldBounds(Node owner);

        /// <summary>
        /// 把形状转换为世界坐标系下的多边形。
        /// </summary>
        /// <param name="owner">拥有该形状的节点，提供世界变换（位移 / 旋转 / 缩放）。不可为 <see langword="null"/>。</param>
        /// <returns>
        /// 世界坐标 <see cref="PolygonF"/>：矩形转为 4 个顶点，圆转为正 <see cref="CircleTriggerShape.Segments"/> 边形近似，
        /// 多边形则为顶点原样变换。供精确相交 / 包含检测统一处理。
        /// </returns>
        /// <remarks>
        /// 所有形状最终都收敛为 <see cref="PolygonF"/>，从而能用 Core 的统一多边形算法完成
        /// <see cref="PolygonF.Intersects(PolygonF)"/> 与 <see cref="PolygonF.Contains(Vector2)"/> 检测。
        /// </remarks>
        PolygonF GetWorldPolygon(Node owner);

        /// <summary>
        /// 判断某世界坐标点是否精确落在形状内部（含边界）。
        /// </summary>
        /// <param name="owner">拥有该形状的节点，提供世界变换（位移 / 旋转 / 缩放）。不可为 <see langword="null"/>。</param>
        /// <param name="worldPoint">待测试的世界坐标点（单位像素）。</param>
        /// <returns>若点位于形状内（含边界）则返回 <see langword="true"/>，否则返回 <see langword="false"/>。</returns>
        /// <remarks>
        /// 纯几何查询（供自定义逻辑/工具使用）。<b>TriggerSystem 不再用「目标原点进入区域」判定</b>：
        /// 三种接触方式分别是双方 RigidBody 碰撞体相交、双方 Trigger 形状相交。
        /// </remarks>
        bool ContainsWorldPoint(Node owner, Vector2 worldPoint);
    }

    /// <summary>
    /// <see cref="ITriggerShape"/> 的静态辅助方法集合，提供形状无关的世界查询与相交计算。
    /// </summary>
    /// <remarks>
    /// 所有方法均通过先 <see cref="ITriggerShape.GetWorldBounds(Node)"/> 粗筛、再
    /// <see cref="ITriggerShape.GetWorldPolygon(Node)"/> 精筛的两阶段策略，在性能与精度之间取得平衡。
    /// </remarks>
    public static class TriggerShapeHelper
    {
        /// <summary>
        /// 判断两个形状（分属各自所属节点）是否在世界坐标下精确相交。
        /// </summary>
        /// <param name="a">第一个形状。</param>
        /// <param name="ownerA">第一个形状所属节点（提供世界变换）。</param>
        /// <param name="b">第二个形状。</param>
        /// <param name="ownerB">第二个形状所属节点（提供世界变换）。</param>
        /// <returns>若两形状在世界坐标下相交则返回 <see langword="true"/>，否则返回 <see langword="false"/>。</returns>
        /// <remarks>
        /// 检测分两步：先用各自 <see cref="ITriggerShape.GetWorldBounds(Node)"/> 做 AABB 重叠粗筛（不相交则可提前返回）；
        /// 再用 <see cref="ITriggerShape.GetWorldPolygon(Node)"/> 转多边形调用 <see cref="PolygonF.Intersects(PolygonF)"/> 做精确精筛。
        /// </remarks>
        public static bool Intersects(ITriggerShape a, Node ownerA, ITriggerShape b, Node ownerB)
        {
            if (a == null || b == null) return false;
            // 1) AABB 粗筛：包围盒不相交则一定不相交，提前返回。
            var ba = a.GetWorldBounds(ownerA);
            var bb = b.GetWorldBounds(ownerB);
            if (!ba.Intersects(bb)) return false;
            // 2) 多边形精筛：包围盒相交时再转多边形做精确相交判定。
            var pa = a.GetWorldPolygon(ownerA);
            var pb = b.GetWorldPolygon(ownerB);
            return pa.Intersects(pb);
        }

        /// <summary>
        /// 计算两个形状相交区域的近似中心（世界坐标），常用于触发事件中的接触点展示。
        /// </summary>
        /// <param name="a">第一个形状。</param>
        /// <param name="ownerA">第一个形状所属节点（提供世界变换）。</param>
        /// <param name="b">第二个形状。</param>
        /// <param name="ownerB">第二个形状所属节点（提供世界变换）。</param>
        /// <returns>两个形状世界多边形中心的中点（世界坐标，单位像素）。</returns>
        /// <remarks>
        /// 取两形状世界多边形的几何中心的中点，计算成本低廉，足以用于触发事件展示接触点。
        /// </remarks>
        public static Vector2 ContactCenter(ITriggerShape a, Node ownerA, ITriggerShape b, Node ownerB)
        {
            var ca = a.GetWorldPolygon(ownerA).Center;
            var cb = b.GetWorldPolygon(ownerB).Center;
            return (ca + cb) * 0.5f;
        }
    }
}
