using StoneEngine.Core;
using Microsoft.Xna.Framework;
using nkast.Aether.Physics2D.Dynamics;

namespace StoneEngine.Physics.Save
{
    /// <summary>
    /// <see cref="RigidBody2D"/> 存档参与者（无状态单例）。
    /// <para>
    /// <b>持久化策略</b>：物理体是"可重建的派生对象"——形状（Box/Circle/Polygon）与夹具参数
    /// 由场景代码在骨架阶段重建，存档只承载<b>运行期状态</b>：位置、旋转、速度、质量、
    /// 阻尼、碰撞过滤与开关。加载语义为「覆盖」，不重建夹具。
    /// </para>
    /// <para>
    /// <b>不</b>持久化：内部 Aether <c>Body</c>/<c>Fixture</c> 引用、事件订阅、<see cref="RigidBody2D.Tag"/>
    /// （object，不可序列化）、接触列表（瞬态）。
    /// </para>
    /// <para>顺序 150：在 <c>Transform</c>(0) 与渲染(100) 之后、光照(200) 之前，
    /// 保证读档时 Transform 已就位（动态体的 Body 位置以 Transform 为真相源同步）。</para>
    /// </summary>
    public sealed class RigidBody2DSaveParticipant : SaveParticipantBase
    {
        /// <summary>类型键。</summary>
        public const string Key = "Physics.RigidBody2D";

        private const byte LocalVersion = 1;

        /// <inheritdoc />
        public override string SaveTypeKey => Key;

        /// <inheritdoc />
        public override int SaveOrder => 150;

        /// <inheritdoc />
        public override System.Type TargetType => typeof(RigidBody2D);

        /// <inheritdoc />
        public override void OnSave(object target, ISaveWriter writer, SaveContext context)
        {
            var b = (RigidBody2D)target;
            writer.Write(LocalVersion);

            // 运动学状态
            writer.WriteVector2(b.Position);
            writer.Write(b.Rotation);
            writer.WriteVector2(b.LinearVelocity);
            writer.Write(b.AngularVelocity);

            // 质量与阻尼
            writer.Write(b.Mass);
            writer.Write(b.LinearDamping);
            writer.Write(b.AngularDamping);

            // 材质
            writer.Write(b.Restitution);
            writer.Write(b.Friction);

            // 行为开关
            writer.Write((int)b.BodyType);
            writer.Write(b.Enabled);
            writer.Write(b.FixedRotation);
            writer.Write(b.IgnoreGravity);
            writer.Write(b.IsSensor);
            writer.Write(b.IsAwake);

            // 单向平台
            writer.Write(b.OneWay);
            writer.Write(b.OneWayMinUpwardSpeed);

            // 碰撞过滤 + 形状偏移
            writer.Write((int)b.CollisionCategories);
            writer.Write((int)b.CollidesWith);
            writer.WriteVector2(b.Offset);
        }

        /// <inheritdoc />
        public override void OnLoad(object target, ISaveReader reader, SaveContext context)
        {
            var b = (RigidBody2D)target;
            reader.ReadByte();   // LocalVersion

            Vector2 position = reader.ReadVector2();
            float rotation = reader.ReadFloat();
            Vector2 linearVelocity = reader.ReadVector2();
            float angularVelocity = reader.ReadFloat();

            float mass = reader.ReadFloat();
            float linearDamping = reader.ReadFloat();
            float angularDamping = reader.ReadFloat();

            float restitution = reader.ReadFloat();
            float friction = reader.ReadFloat();

            var bodyType = (BodyType)reader.ReadInt32();
            bool enabled = reader.ReadBool();
            bool fixedRotation = reader.ReadBool();
            bool ignoreGravity = reader.ReadBool();
            bool isSensor = reader.ReadBool();
            bool isAwake = reader.ReadBool();

            bool oneWay = reader.ReadBool();
            float oneWayMinUpwardSpeed = reader.ReadFloat();

            var categories = (CollisionCategory)reader.ReadInt32();
            var collidesWith = (CollisionCategory)reader.ReadInt32();
            Vector2 offset = reader.ReadVector2();

            // 写入顺序在读取期被打散是刻意的：先设置"配置类"属性（会被 Fixture/Body 缓存机制吸收），
            // 再设置"瞬态类"属性（位置/速度/唤醒），避免被后续赋值覆盖。
            b.Offset = offset;
            b.BodyType = bodyType;
            b.FixedRotation = fixedRotation;
            b.IgnoreGravity = ignoreGravity;
            b.LinearDamping = linearDamping;
            b.AngularDamping = angularDamping;
            b.Mass = mass;
            b.Restitution = restitution;
            b.Friction = friction;
            b.IsSensor = isSensor;
            b.OneWay = oneWay;
            b.OneWayMinUpwardSpeed = oneWayMinUpwardSpeed;
            b.SetCollisionLayers(categories, collidesWith);

            // 瞬态状态最后写：位置/旋转/速度/唤醒
            b.Position = position;
            b.Rotation = rotation;
            b.LinearVelocity = linearVelocity;
            b.AngularVelocity = angularVelocity;
            b.IsAwake = isAwake;

            // Enabled 显式写回（可能触发 OnEnable/OnDisable 重新入 World）
            b.Enabled = enabled;
        }
    }
}
