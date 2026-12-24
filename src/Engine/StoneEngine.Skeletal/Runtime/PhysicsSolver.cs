using System;
using Microsoft.Xna.Framework;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// Physics 约束求解（P3a-2，纯自研）：
    /// 1) AdvancePhysics(dt) 用固定子步 h=1/120（每调用最多 8 步，溢出丢弃并计数）；
    /// 2) 每子步对每个启用通道独立解阻尼弹簧：a=(target−u)·strength − ω·damping；ω+=a·h；u+=ω·h；clamp ±limit（越界速度清零）；
    /// 3) target = local(gravity+wind 的世界向量经父骨世界线性逆投影) + 父骨惯性项（父骨世界加速度 → 局部，取负 × inertia/mass）；
    ///    X/Y 取局部 x/y；rotate/scaleX/shearX 取局部 x（自研约定；scaleX 为无量纲增量、rotate/shearX 为弧度）。
    /// 4) SolvePose 在 UpdateWorldTransform 约束排序中执行：捕获 base（本姿态首次）后写 base + u×mix；
    ///    所以 SetToSetupPose 后重捕获，重复 UpdateWorldTransform 幂等；AdvancePhysics 只改进度不应用。
    /// 与 Spine 4.2 物理不逐比特一致；见 25A §17。
    /// </summary>
    public static class PhysicsSolver
    {
        public const int SubstepsPerSecond = 120;
        public const int MaxStepsPerAdvance = 8;
        public static readonly double FixedStep = 1.0 / SubstepsPerSecond;
        /// <summary>局部 x 向驱动 → rotate 目标偏移比例（弧度 / 驱动单位）；自研约定。</summary>
        public const float RotateDriveScale = 0.01f;
        /// <summary>局部 x 向驱动 → shearX 目标偏移比例（弧度 / 驱动单位）。</summary>
        public const float ShearDriveScale = 0.01f;
        /// <summary>局部 x 向驱动 → scaleX 目标比例（scale 增量 / 驱动单位）。</summary>
        public const float ScaleDriveScale = 0.0001f;

        /// <summary>在 AdvancePhysics 刷新世界后、子步循环前更新父骨惯性目标（每调用至多一次）。</summary>
        public static void PrepareInertia(Skeleton skeleton, PhysicsConstraintInstance inst, double deltaSeconds)
        {
            PhysicsConstraintData d = inst.Data;
            inst.InertiaTargetX = 0f; inst.InertiaTargetY = 0f;
            Bone? parent = inst.Bone.Parent;
            if (parent == null || inst.EffectiveInertia <= 0f || !(deltaSeconds > 0d) || double.IsNaN(deltaSeconds) || double.IsInfinity(deltaSeconds)) return;
            Vector2 pos = parent.World.Translation;
            if (!inst.HasParentSample)
            {
                inst.HasParentSample = true;
                inst.PrevParentPos = pos;
                inst.PrevParentVel = default;
                return;
            }
            float dt = (float)deltaSeconds;
            Vector2 vel = (pos - inst.PrevParentPos) / dt;
            Vector2 acc = (vel - inst.PrevParentVel) / dt;
            inst.PrevParentPos = pos;
            inst.PrevParentVel = vel;
            Vector2 localAcc = parent.World.TryInvert(out Affine2D inv) ? inv.TransformVector(acc) : acc;
            float factor = inst.EffectiveInertia / MathF.Max(inst.EffectiveMass, 1e-4f);
            float tx = -localAcc.X * factor, ty = -localAcc.Y * factor;
            if (!float.IsFinite(tx)) tx = 0f;
            if (!float.IsFinite(ty)) ty = 0f;
            if (tx > 1e6f) tx = 1e6f; else if (tx < -1e6f) tx = -1e6f;
            if (ty > 1e6f) ty = 1e6f; else if (ty < -1e6f) ty = -1e6f;
            inst.InertiaTargetX = tx; inst.InertiaTargetY = ty;
        }

        /// <summary>一个固定子步（h 秒）的积分；只更新实例状态，不写骨骼、不刷新 World。</summary>
        public static void Step(Skeleton skeleton, PhysicsConstraintInstance inst, double h)
        {
            PhysicsConstraintData d = inst.Data;
            Bone bone = inst.Bone;
            // 世界 gravity+wind → 父骨局部（根骨即 skeleton/world 轴）。
            Vector2 worldForce = new Vector2(inst.EffectiveGravityX + inst.EffectiveWindX, d.GravityY + d.WindY);
            Vector2 localForce = worldForce;
            Bone? parent = bone.Parent;
            if (parent != null && parent.World.TryInvert(out Affine2D inv)) localForce = inv.TransformVector(worldForce);
            float driveX = localForce.X + inst.InertiaTargetX;
            float driveY = localForce.Y + inst.InertiaTargetY;
            if (!float.IsFinite(driveX)) driveX = 0f;
            if (!float.IsFinite(driveY)) driveY = 0f;
            float strength = inst.EffectiveStrength, damping = inst.EffectiveDamping, limit = d.Limit;
            double hh = h;
            for (int c = 0; c < 5; c++)
            {
                if (!IsEnabled(d, c)) continue;
                float target;
                switch (c)
                {
                    case (int)PhysicsChannel.Y: target = driveY; break;
                    case (int)PhysicsChannel.Rotate: target = driveX * RotateDriveScale; break;
                    case (int)PhysicsChannel.ScaleX: target = driveX * ScaleDriveScale; break;
                    case (int)PhysicsChannel.ShearX: target = driveX * ShearDriveScale; break;
                    default: target = driveX; break;
                }
                double u = inst.Offsets[c];
                double w = inst.Velocities[c];
                double accel = ((double)target - u) * strength - w * damping;
                w += accel * hh;
                u += w * hh;
                if (!double.IsFinite(u) || !double.IsFinite(w)) { u = 0d; w = 0d; }
                if (u > limit) { u = limit; if (w > 0d) w = 0d; }
                else if (u < -limit) { u = -limit; if (w < 0d) w = 0d; }
                inst.Offsets[c] = (float)u; inst.Velocities[c] = (float)w;
            }
        }

        /// <summary>约束排序求解时把 base+u×mix 写回 Bone 局部字段（每个姿态代次首次捕获 base）。
        /// P4 渲染插值：Skeleton.PhysicsInterpolationEnabled 时 u = lerp(PreviousOffsets, Offsets, alpha)（默认关闭→alpha=1→与 P3a-2 完全一致）。</summary>
        public static void SolvePose(PhysicsConstraintInstance inst, Skeleton skeleton)
        {
            PhysicsConstraintData d = inst.Data;
            Bone bone = inst.Bone;
            float alpha = 1f;
            if (skeleton.PhysicsInterpolationEnabled)
            {
                alpha = skeleton.PhysicsInterpolationAlpha;
                if (float.IsNaN(alpha) || alpha < 0f) alpha = 0f; else if (alpha > 1f) alpha = 1f;
            }
            if (!inst.Captured)
            {
                inst.BaseX = bone.X; inst.BaseY = bone.Y; inst.BaseRotation = bone.Rotation;
                inst.BaseScaleX = bone.ScaleX; inst.BaseScaleY = bone.ScaleY;
                inst.BaseShearX = bone.ShearX; inst.BaseShearY = bone.ShearY;
                inst.Captured = true;
            }
            float mix = inst.GetEffectiveMix(ConstraintMixChannel.Mix); if (float.IsNaN(mix) || mix < 0f) mix = 0f; else if (mix > 1f) mix = 1f;
            float U(int c) => inst.PreviousOffsets[c] + (inst.Offsets[c] - inst.PreviousOffsets[c]) * alpha;
            if (d.X) bone.X = inst.BaseX + U((int)PhysicsChannel.X) * mix;
            if (d.Y) bone.Y = inst.BaseY + U((int)PhysicsChannel.Y) * mix;
            if (d.Rotate) bone.Rotation = inst.BaseRotation + U((int)PhysicsChannel.Rotate) * mix;
            if (d.ScaleX) bone.ScaleX = inst.BaseScaleX + U((int)PhysicsChannel.ScaleX) * mix;
            if (d.ShearX) bone.ShearX = inst.BaseShearX + U((int)PhysicsChannel.ShearX) * mix;
        }

        internal static void ResetCapture(PhysicsConstraintInstance inst) => inst.Captured = false;

        private static bool IsEnabled(PhysicsConstraintData d, int channel) => channel switch
        {
            0 => d.X, 1 => d.Y, 2 => d.Rotate, 3 => d.ScaleX, 4 => d.ShearX, _ => false,
        };
    }
}
