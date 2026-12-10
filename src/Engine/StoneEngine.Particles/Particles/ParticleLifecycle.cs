using System.Text.Json.Serialization;

namespace StoneEngine.Particles
{
    /// <summary>
    /// 粒子生命周期调制组：在发射器「起止值线性插值」的基础行为之上叠加曲线调制。
    /// 全部为纯数据（无委托、无引擎对象引用），可被二进制序列化直接落盘。
    /// 所有曲线默认为空（等价于不调制），因此接入本组不会改变既有粒子的表现。
    /// </summary>
    public sealed class ParticleLifecycle
    {
        /// <summary>尺寸倍率曲线：实际尺寸 = 起止尺寸线性插值 × 曲线值。空曲线 = 倍率 1。</summary>
        public ParticleCurve SizeMultiplier { get; set; } = ParticleCurve.Identity();

        /// <summary>速度倍率曲线：每帧速度 = 出生速度 × 曲线值。空曲线 = 倍率 1。</summary>
        public ParticleCurve SpeedMultiplier { get; set; } = ParticleCurve.Identity();

        /// <summary>旋转偏移曲线（弧度）：叠加在「初始旋转 + 角速度 × 已存活时长」之上。空曲线 = 偏移 0。</summary>
        public ParticleCurve RotationOffset { get; set; } = ParticleCurve.Identity();

        /// <summary>颜色渐变：启用时（≥2 关键帧）覆盖发射器的「起止颜色线性插值」。</summary>
        public ParticleGradient ColorOverLife { get; set; } = new ParticleGradient();

        /// <summary>是否配置了任意调制项。为 false 时发射器可完全跳过曲线采样开销。</summary>
        [JsonIgnore] // 派生值：不进场景 JSON（关键帧本身才是数据），否则文档会出现可读但不可回写的冗余字段
        public bool HasCurves
        {
            get
            {
                if (!SizeMultiplier.IsEmpty) return true;
                if (!SpeedMultiplier.IsEmpty) return true;
                if (!RotationOffset.IsEmpty) return true;
                if (ColorOverLife.Enabled) return true;
                return false;
            }
        }

        /// <summary>深拷贝（曲线与渐变各自独立，修改副本不影响原对象）。</summary>
        /// <returns>副本。</returns>
        public ParticleLifecycle Clone()
        {
            var copy = new ParticleLifecycle
            {
                SizeMultiplier = CopyCurve(SizeMultiplier),
                SpeedMultiplier = CopyCurve(SpeedMultiplier),
                RotationOffset = CopyCurve(RotationOffset),
                ColorOverLife = CopyGradient(ColorOverLife),
            };
            return copy;
        }

        /// <summary>重置为「不调制」状态。</summary>
        /// <returns>本对象（链式）。</returns>
        public ParticleLifecycle Reset()
        {
            SizeMultiplier = ParticleCurve.Identity();
            SpeedMultiplier = ParticleCurve.Identity();
            RotationOffset = ParticleCurve.Identity();
            ColorOverLife = new ParticleGradient();
            return this;
        }

        private static ParticleCurve CopyCurve(ParticleCurve source)
        {
            var copy = new ParticleCurve { Interpolation = source.Interpolation };
            for (int i = 0; i < source.RawKeys.Count; i++)
            {
                ParticleCurveKey k = source.RawKeys[i];
                copy.AddKey(k.Time, k.Value);
            }
            return copy;
        }

        private static ParticleGradient CopyGradient(ParticleGradient source)
        {
            var copy = new ParticleGradient();
            for (int i = 0; i < source.RawKeys.Count; i++)
            {
                ParticleGradientKey k = source.RawKeys[i];
                copy.AddKey(k.Time, k.Color);
            }
            return copy;
        }
    }
}
