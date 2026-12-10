using Microsoft.Xna.Framework;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using System;

namespace StoneEngine.Triggers
{
    /// <summary>一次触发器命中的几何来源。</summary>
    public enum TriggerHitKind
    {
        /// <summary>未命中。</summary>
        None = 0,
        /// <summary>方式 1/2：双方 RigidBody2D 碰撞体相交。</summary>
        Collider = 1,
        /// <summary>方式 3：双方 Trigger 判定形状相交。</summary>
        TriggerShape = 2,
    }

    /// <summary>
    /// 触发器接触判定（M2 语义定稿）：把「本 Trigger 是否命中某目标节点」收敛为一个纯函数，
    /// 由 <see cref="TriggerSystem"/> 每固定步调用，也便于无图形设备的 ConsoleVerify 直接断言。
    /// <para>
    /// 三种方式<b>可独立勾选</b>（<see cref="Trigger.DetectColliders"/> /
    /// <see cref="Trigger.DetectTriggerBodies"/> / <see cref="Trigger.DetectTriggerShapes"/>）：
    /// </para>
    /// <list type="number">
    /// <item><b>触发器 + 刚体 vs 普通碰撞体</b>：目标有 <see cref="IColliderShape2D"/>（RigidBody2D 实现）
    ///   且没有 <see cref="Trigger"/>；用双方碰撞体形状相交。</item>
    /// <item><b>触发器 + 刚体 vs 触发器 + 刚体</b>：目标同时有 Trigger 与碰撞体；仍用双方碰撞体相交。</item>
    /// <item><b>触发器 vs 触发器</b>：双方都有 Trigger；<b>只按 Trigger 设置的形状</b>相交，
    ///   且目标 <see cref="TriggerTarget.UseTriggerShape"/> 必须为 true。</item>
    /// </list>
    /// <para>
    /// 几何来源刻意分开：方式 1/2 看 RigidBody 碰撞体（Box/Circle/Polygon/Loop），方式 3 看 Trigger 形状。
    /// 旧的「目标原点进入 Trigger 框」点判定已移除 —— 目标必须属于上述三类之一。
    /// </para>
    /// </summary>
    public static class TriggerContactResolver
    {
        /// <summary>
        /// 判定 <paramref name="trigger"/> 当前是否命中 <paramref name="target"/>。
        /// </summary>
        /// <param name="trigger">检测方触发器。</param>
        /// <param name="target">候选目标节点。</param>
        /// <param name="kind">命中来源（未命中为 <see cref="TriggerHitKind.None"/>）。</param>
        /// <param name="contact">接触点（世界坐标；未命中时为目标节点世界位置）。</param>
        /// <returns>命中返回 true。</returns>
        public static bool TryResolve(Trigger trigger, Node target, out TriggerHitKind kind, out Vector2 contact)
        {
            kind = TriggerHitKind.None;
            contact = target?.Transform?.GetWorldPosition2D() ?? Vector2.Zero;
            if (trigger == null || target == null) return false;

            Node owner = trigger.MountNode;
            if (owner == null || ReferenceEquals(owner, target)) return false;
            if (!trigger.MatchesFilter(target)) return false;

            var targetTrigger = target.GetComponent<Trigger>();

            // —— 方式 1 / 2：双方 RigidBody 碰撞体相交 ——
            // 只有开启对应模式才做碰撞体查询（默认只开方式 3 时零额外开销）。
            if (trigger.DetectColliders || trigger.DetectTriggerBodies)
            {
                bool targetHasCollider = TryGetCollider(target, out IColliderShape2D? targetCollider);
                if (targetHasCollider && TryGetCollider(owner, out IColliderShape2D? ownerCollider))
                {
                    // 目标也挂 Trigger ⇒ 这是「触发器刚体」目标（方式 2）；否则是「普通碰撞体」（方式 1）。
                    bool targetIsTriggerBody = targetTrigger != null;
                    bool modeEnabled = targetIsTriggerBody
                        ? trigger.DetectTriggerBodies
                        : trigger.DetectColliders;
                    if (modeEnabled
                        && ColliderIntersects(ownerCollider!, targetCollider!, out Vector2 colliderContact))
                    {
                        kind = TriggerHitKind.Collider;
                        contact = colliderContact;
                        return true;
                    }
                }
            }

            // —— 方式 3：只按 Trigger 形状（目标必须显式勾选 UseTriggerShape）——
            var targetComp = target.GetComponent<TriggerTarget>();
            if (targetTrigger != null && trigger.DetectTriggerShapes && targetComp?.UseTriggerShape == true)
            {
                if (TriggerShapeHelper.Intersects(trigger.Shape, owner, targetTrigger.Shape, target))
                {
                    kind = TriggerHitKind.TriggerShape;
                    contact = TriggerShapeHelper.ContactCenter(trigger.Shape, owner, targetTrigger.Shape, target);
                    return true;
                }
            }

            return false;
        }

        /// <summary>取节点上的碰撞体几何提供者（RigidBody2D）；没有或形状无效时 false。</summary>
        private static bool TryGetCollider(Node node, out IColliderShape2D? collider)
        {
            collider = node.GetComponent<IColliderShape2D>();
            return collider != null && collider.HasColliderShape;
        }

        /// <summary>两个碰撞体世界多边形是否相交，并给出接触点（两中心中点）。</summary>
        private static bool ColliderIntersects(IColliderShape2D a, IColliderShape2D b, out Vector2 contact)
        {
            contact = Vector2.Zero;
            if (!a.TryGetWorldPolygon(out PolygonF pa) || !b.TryGetWorldPolygon(out PolygonF pb))
                return false;
            // 先 AABB 粗筛，再精确多边形相交（与 TriggerShapeHelper 同一套 Core 算法）。
            if (!pa.GetBounds().Intersects(pb.GetBounds())) return false;
            if (!pa.Intersects(pb)) return false;
            contact = (a.GetWorldCenter() + b.GetWorldCenter()) * 0.5f;
            return true;
        }
    }
}
