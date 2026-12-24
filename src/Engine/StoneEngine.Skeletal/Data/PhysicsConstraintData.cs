using System;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// Physics 约束数据（P3a-2，自研，不宣称与 Spine 4.2 逐比特一致）。
    /// 单骨通道：x/y/rotate/scaleX/shearX 各自独立偏移弹簧；外部目标 = local(gravity + wind) 投影 + 父骨惯性项。
    /// 固定子步 h=1/120s；积分/钳制/重置见 PhysicsSolver 与 25A §17。
    /// </summary>
    public sealed class PhysicsConstraintData : ConstraintData
    {
        public int BoneIndex { get; }
        public string BoneName { get; }
        public bool X { get; }
        public bool Y { get; }
        public bool Rotate { get; }
        public bool ScaleX { get; }
        public bool ShearX { get; }
        /// <summary>弹簧刚度 k（越大越快追目标）。</summary>
        public float Strength { get; }
        /// <summary>阻尼 c。</summary>
        public float Damping { get; }
        /// <summary>父骨世界加速度 → 局部反向目标偏移的倍率（除以 Mass）。</summary>
        public float Inertia { get; }
        /// <summary>惯性除数（≥1e-4）。</summary>
        public float Mass { get; }
        /// <summary>最终偏移并入骨局部的比例 [0,1]。</summary>
        public float Mix { get; }
        /// <summary>每个通道偏移绝对值上限（通道单位：px / 弧度 / scale 增量）。</summary>
        public float Limit { get; }
        /// <summary>世界 space 外部目标偏移（与 wind 相加后投到父局部）。</summary>
        public float GravityX { get; }
        public float GravityY { get; }
        public float WindX { get; }
        public float WindY { get; }

        internal PhysicsConstraintData(string name, int order, int dataIndex, int boneIndex, string boneName,
            bool x, bool y, bool rotate, bool scaleX, bool shearX,
            float strength, float damping, float inertia, float mass, float mix, float limit,
            float gravityX, float gravityY, float windX, float windY)
            : base(name, ConstraintType.Physics, order, dataIndex)
        {
            BoneIndex = boneIndex; BoneName = boneName;
            X = x; Y = y; Rotate = rotate; ScaleX = scaleX; ShearX = shearX;
            Strength = strength; Damping = damping; Inertia = inertia; Mass = mass; Mix = mix; Limit = limit;
            GravityX = gravityX; GravityY = gravityY; WindX = windX; WindY = windY;
        }
    }
}
