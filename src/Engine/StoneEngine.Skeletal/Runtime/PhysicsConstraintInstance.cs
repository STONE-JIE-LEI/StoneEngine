using System;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>Physics 通道索引（与 PhysicsConstraintData 的 5 个 bool 对应）。</summary>
    public enum PhysicsChannel
    {
        X = 0,
        Y = 1,
        Rotate = 2,
        ScaleX = 3,
        ShearX = 4,
    }

    /// <summary>
    /// Physics 约束运行时实例（P3a-2）：每骨架一份状态（u=通道偏移，ω=速度，父骨惯性采样，base 捕获）。
    /// 不共享；不参与 Save（瞬态）。
    /// </summary>
    public sealed class PhysicsConstraintInstance : ConstraintInstance
    {
        public new PhysicsConstraintData Data { get; }
        public Bone Bone { get; }

        internal readonly float[] Offsets = new float[5];
        internal readonly float[] Velocities = new float[5];
        /// <summary>P4 渲染插值：上一次固定子步之前的偏移（与 Offsets 同一通道单位；ResetState 清 0）。</summary>
        internal readonly float[] PreviousOffsets = new float[5];
        internal bool Captured;
        internal float BaseX, BaseY, BaseRotation, BaseScaleX, BaseScaleY, BaseShearX, BaseShearY;
        internal bool HasParentSample;
        internal Vector2 PrevParentPos;
        internal Vector2 PrevParentVel;
        internal float InertiaTargetX, InertiaTargetY;

        internal PhysicsConstraintInstance(PhysicsConstraintData data, Skeleton skeleton) : base(data)
        {
            Data = data;
            Bone = skeleton.Bones[data.BoneIndex];
        }

        public override void Solve(Skeleton skeleton) => PhysicsSolver.SolvePose(this, skeleton);

        // 2026-12-21：4.3 Physics 属性时间轴有效值（覆盖优先，否则 Data）。wind/gravity 时间轴标量仅控制 X 分量（与 JSON 标量→[v,0] 一致）。
        public float EffectiveInertia => GetEffectiveProperty(ConstraintPropertyChannel.PhysicsInertia);
        public float EffectiveStrength => GetEffectiveProperty(ConstraintPropertyChannel.PhysicsStrength);
        public float EffectiveDamping => GetEffectiveProperty(ConstraintPropertyChannel.PhysicsDamping);
        public float EffectiveMass => GetEffectiveProperty(ConstraintPropertyChannel.PhysicsMass);
        public float EffectiveWindX => GetEffectiveProperty(ConstraintPropertyChannel.PhysicsWind);
        public float EffectiveGravityX => GetEffectiveProperty(ConstraintPropertyChannel.PhysicsGravity);

        /// <summary>当前通道偏移 u（通道单位；未启用通道恒 0）。</summary>
        public float GetOffset(PhysicsChannel channel) => Offsets[(int)channel];
        /// <summary>渲染插值用的前一固定步偏移（u_prev）；未推进/刚 reset 时=0。</summary>
        public float GetPreviousOffset(PhysicsChannel channel) => PreviousOffsets[(int)channel];
        /// <summary>当前通道速度 ω（通道单位/秒）。</summary>
        public float GetVelocity(PhysicsChannel channel) => Velocities[(int)channel];

        /// <summary>清空 u/ω/惯性采样（pulse/reset 用；不清 base 捕获）。</summary>
        public void ResetState()
        {
            Array.Clear(Offsets, 0, Offsets.Length);
            Array.Clear(Velocities, 0, Velocities.Length);
            Array.Clear(PreviousOffsets, 0, PreviousOffsets.Length);
            HasParentSample = false;
            PrevParentPos = default; PrevParentVel = default;
            InertiaTargetX = 0f; InertiaTargetY = 0f;
        }

        public override string ToString() => Name + " → " + Bone.Data.Name;
    }
}
