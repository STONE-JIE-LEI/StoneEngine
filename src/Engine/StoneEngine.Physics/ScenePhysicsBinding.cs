using nkast.Aether.Physics2D.Dynamics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using XnaVector2 = Microsoft.Xna.Framework.Vector2;

namespace StoneEngine.Physics
{
    /// <summary>
    /// 每场景的物理世界绑定单元：持有该场景专属的 Aether <see cref="World"/> 及追踪的
    /// <see cref="RigidBody2D"/> 集合。由 <see cref="PhysicsController"/> 在场景切换时
    /// 自动创建/释放，游戏代码通常不需要直接接触。
    /// </summary>
    public sealed class ScenePhysicsBinding : IDisposable
    {
        /// <summary>所属的物理控制器（全局单例）。</summary>
        public readonly PhysicsController Physics;

        /// <summary>绑定的场景。</summary>
        public readonly Scene Scene;

        /// <summary>该场景的 Aether 物理世界（重力单位为米/秒²）。</summary>
        public readonly World World;

        /// <summary>场景内当前被追踪的刚体集合（用于切换时统一解绑）。</summary>
        public readonly HashSet<RigidBody2D> TrackedBodies = new();

        /// <summary>创建场景物理绑定：以指定重力构建新的 Aether World。</summary>
        /// <param name="physics">物理控制器。</param>
        /// <param name="scene">所属场景。</param>
        /// <param name="gravity">重力向量（像素单位，将被换算为米）。</param>
        public ScenePhysicsBinding(PhysicsController physics, Scene scene, XnaVector2 gravity)
        {
            Physics = physics;
            Scene = scene;
            var g = gravity.ToPhysics();
            World = new World(g);
        }

        /// <summary>把新的像素单位重力写入 Aether World（运行期修改重力时使用）。</summary>
        public void SetGravity(XnaVector2 gravity) => World.Gravity = gravity.ToPhysics();

        /// <summary>
        /// 释放绑定：先解绑所有追踪刚体（避免后续访问已清空的 World），再清空并释放 World。
        /// </summary>
        public void Dispose()
        {
            // 先把所有追踪的 Body 解绑（但不 Dispose 组件），避免后续访问空 World
            foreach (var body in TrackedBodies)
            {
                try { body.UnbindFromScenePhysics(); } catch { /* ignore */ }
            }
            TrackedBodies.Clear();
            World?.Clear();
            (World as IDisposable)?.Dispose();
        }
    }
}
