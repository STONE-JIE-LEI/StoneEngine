using Microsoft.Xna.Framework;

namespace StoneEngine.Particles
{
    /// <summary>
    /// 单个粒子（结构体）。写入 <see cref="ParticleEmitter"/> 的预分配数组缓冲，
    /// 不含引用类型字段（纹理/尺寸等装配在 emitter 层），避免逐粒子 GC 与内存膨胀。
    /// <c>Alive=false</c> 的粒子在 emitter 更新时被 swap-pop 回收。
    /// </summary>
    public struct Particle
    {
        /// <summary>世界像素坐标。</summary>
        public Vector2 Position;

        /// <summary>速度（像素/秒）。受阻尼、重力与速度生命周期曲线共同影响。</summary>
        public Vector2 Velocity;

        /// <summary>出生速度（像素/秒）。速度生命周期曲线以它为基准做倍率调制，不被重力/阻尼改写。</summary>
        public Vector2 BaseVelocity;

        /// <summary>旋转角（弧度）。</summary>
        public float Rotation;

        /// <summary>出生旋转角（弧度）。旋转生命周期曲线以它为基准叠加偏移。</summary>
        public float BaseRotation;

        /// <summary>角速度（弧度/秒）。</summary>
        public float AngularVelocity;

        /// <summary>当前尺寸（像素宽，等比缩放）。</summary>
        public float Size;

        /// <summary>
        /// 本粒子的源矩形（图集随机帧）。Width/Height ≤ 0 表示沿用发射器的
        /// <see cref="ParticleEmitterData.SourceRect"/> / 整张纹理。
        /// </summary>
        public Rectangle SourceRect;

        /// <summary>初始尺寸（像素宽）。</summary>
        public float StartSize;

        /// <summary>寿命末尺寸（像素宽）。</summary>
        public float EndSize;

        /// <summary>初始颜色（生命周期插值起点）。</summary>
        public Color StartColor;

        /// <summary>终点颜色（生命周期插值终点）。</summary>
        public Color EndColor;

        /// <summary>当前颜色（每帧在 <c>ParticleEmitter.Update</c> 中按生命比例插值后写回）。</summary>
        public Color Color;

        /// <summary>剩余寿命（秒）。</summary>
        public float Life;

        /// <summary>总寿命（秒）。</summary>
        public float MaxLife;

        /// <summary>是否存活；false 表示已被回收（不再绘制）。</summary>
        public bool Alive;
    }
}