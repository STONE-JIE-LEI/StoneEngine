using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;

namespace StoneEngine.Particles
{
    /// <summary>
    /// 一个可在编辑器「粒子预设」下拉里直接添加的预设：
    /// <see cref="Key"/> 是稳定标识（不写进场景，仅 UI 用），<see cref="Label"/> 是中文名，
    /// <see cref="Create"/> 每次返回一个全新发射器（调用方可 <c>Data.Clone()</c> 落盘）。
    /// </summary>
    public sealed record ParticlePresetInfo(string Key, string Label, Func<ParticleEmitter> Create);

    /// <summary>
    /// 粒子模块的共享预设资源与常用发射器工厂：
    /// <list type="bullet">
    /// <item>程序化生成的「软圆 / 纯色像素」共享纹理（按 GraphicsDevice 惰性创建一次，premultiplied），供未显式设纹理的 emitter 使用。</item>
    /// <item>常见效果的 <see cref="ParticleEmitter"/> 预设（爆炸 / 火焰 / 烟雾 / 火花 / 拖尾 /
    /// 血液 / 尘土 / 水花 / 气泡 / 落叶 / 魔法 / 治疗 / 传送门 / 毒气 / 烟花 …），即取即用。</item>
    /// </list>
    /// 对齐 <c>Sprite.EnsurePresetTextures</c> 的「共享纹理静态缓存」范式，避免每实例重复创建 GPU 资源。
    /// </summary>
    public static class ParticlePresets
    {
        private const int SoftCircleSize = 64;
        private const float SoftEdgePx = 3f;

        private static GraphicsDevice? _gd;
        private static Texture2D? _softCircle;
        private static Texture2D? _pixel;

        /// <summary>预乘 Alpha 白色的抗锯齿软圆纹理（1 像素边缘渐变）。用于发光 / 烟雾等软粒子。</summary>
        /// <param name="gd">图形设备。</param>
        public static Texture2D? GetSoftCircle(GraphicsDevice? gd)
        {
            if (gd == null) return null;
            _gd ??= gd;
            if (_softCircle == null || _softCircle.IsDisposed)
            {
                int size = SoftCircleSize;
                float radius = size * 0.5f;
                var data = new Color[size * size];
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float dx = (x + 0.5f) - radius;
                        float dy = (y + 0.5f) - radius;
                        float dist = MathF.Sqrt(dx * dx + dy * dy);
                        float alpha = Math.Clamp((radius - dist) / SoftEdgePx, 0f, 1f);
                        byte a = (byte)(alpha * 255f);
                        // 预乘白色：r=g=b=a
                        data[y * size + x] = new Color(a, a, a, a);
                    }
                }
                _softCircle = new Texture2D(gd, size, size);
                _softCircle.SetData(data);
                _softCircle.Name = "ParticlePresets.SoftCircle";
            }
            return _softCircle;
        }

        /// <summary>预乘白色 1×1 像素纹理（用于粒子调试 / 硬颗粒）。</summary>
        /// <param name="gd">图形设备。</param>
        public static Texture2D? GetPixel(GraphicsDevice? gd)
        {
            if (gd == null) return null;
            _gd ??= gd;
            if (_pixel == null || _pixel.IsDisposed)
            {
                _pixel = new Texture2D(gd, 1, 1);
                _pixel.SetData(new[] { Color.White });
                _pixel.Name = "ParticlePresets.WhitePixel";
            }
            return _pixel;
        }

        /// <summary>爆炸：全向高速四散、加色发光、寿命短、带一点下落。默认仅 Burst 触发。</summary>
        public static ParticleEmitter CreateExplosion()
        {
            return new ParticleEmitter()
                .SetShape(EmissionShape.Point)
                .SetLifetime(0.6f, 1.1f)
                .SetSize(26f, 0f)
                .SetSpeed(60f, 220f)
                .SetVelocity(Vector2.UnitY, 360f)
                .SetColor(
                    new Color(255, 240, 210), new Color(255, 255, 255),
                    new Color(255, 90, 20, 0), new Color(160, 20, 0, 0))
                .SetGravity(40f)
                .SetCapacity(300)
                .SetBlend(true)
                .SetBurstCount(60);
        }

        /// <summary>火焰：狭窄圆锥持续上喷、黄→红渐变、加色发光、轻微上飘。持续 EmissionRate 触发。</summary>
        public static ParticleEmitter CreateFire()
        {
            return new ParticleEmitter()
                .SetShape(EmissionShape.Cone)
                .SetLifetime(0.5f, 0.9f)
                .SetSize(20f, 0f)
                .SetSpeed(40f, 90f)
                .SetVelocity(new Vector2(0f, -1f), 18f)
                .SetColor(
                    new Color(255, 250, 200), new Color(255, 220, 120),
                    new Color(255, 60, 0, 0), new Color(180, 20, 0, 0))
                .SetGravity(-60f)
                .SetEmissionRate(40f)
                .SetCapacity(120)
                .SetBlend(true);
        }

        /// <summary>烟雾：椭圆形分散、慢速高阻尼、灰→透明、预乘 Alpha 正常混合、缓慢上浮。间歇 Burst / 持续皆可。</summary>
        public static ParticleEmitter CreateSmoke()
        {
            return new ParticleEmitter()
                .SetShape(EmissionShape.Ellipse, 6f)
                .SetLifetime(2f, 3f)
                .SetSize(50f, 90f)
                .SetSpeed(10f, 32f)
                .SetVelocity(Vector2.UnitY, 360f)
                .SetColor(
                    new Color(80, 80, 85, 200), new Color(120, 120, 125, 220),
                    new Color(0, 0, 0, 0), new Color(0, 0, 0, 0))
                .SetGravity(-35f)
                .SetCapacity(160)
                .SetDamping(0.85f)
                .SetBlend(false);
        }

        /// <summary>火花：狭窄圆锥高速斜上飞、加色、小颗粒、强重力下拉、寿命极短。</summary>
        public static ParticleEmitter CreateSpark()
        {
            return new ParticleEmitter()
                .SetShape(EmissionShape.Cone)
                .SetLifetime(0.3f, 0.6f)
                .SetSize(5f, 0f)
                .SetSpeed(200f, 420f)
                .SetVelocity(new Vector2(0f, -1f), 25f)
                .SetColor(
                    Color.White, new Color(255, 240, 180),
                    new Color(255, 180, 60, 0), new Color(120, 40, 0, 0))
                .SetGravity(300f)
                .SetEmissionRate(120f)
                .SetCapacity(220)
                .SetBlend(true);
        }

        /// <summary>拖尾：点状持续发射、小颗粒随系统移动留下光尾、加色、寿命短。随系统 <see cref="ParticleSystem.Position"/> 跟随。</summary>
        /// <param name="baseColor">拖尾颜色（终点淡出为透明）。</param>
        public static ParticleEmitter CreateTrail(Color baseColor)
        {
            Color transparent = new Color(0, 0, 0, 0);
            return new ParticleEmitter()
                .SetShape(EmissionShape.Point)
                .SetLifetime(0.25f, 0.45f)
                .SetSize(6f, 0f)
                .SetSpeed(0f, 30f)
                .SetVelocity(Vector2.UnitY, 360f)
                .SetColor(baseColor, baseColor, transparent, transparent)
                .SetEmissionRate(60f)
                .SetCapacity(120)
                .SetBlend(true);
        }

        /// <summary>光标拖尾：点状持续发射、颗粒稍大且更亮、加色彗星效果。随 <see cref="ParticleSystem.Position"/> 指向光标世界坐标。</summary>
        /// <param name="baseColor">拖尾主色。</param>
        public static ParticleEmitter CreateCursorTrail(Color baseColor)
        {
            return new ParticleEmitter()
                .SetShape(EmissionShape.Point)
                .SetLifetime(0.18f, 0.35f)
                .SetSize(9f, 0f)
                .SetSpeed(0f, 20f)
                .SetVelocity(Vector2.UnitY, 360f)
                .SetColor(
                    baseColor, new Color(
                        System.Math.Min(255, baseColor.R + 70),
                        System.Math.Min(255, baseColor.G + 70),
                        System.Math.Min(255, baseColor.B + 70), 255),
                    new Color(0, 0, 0, 0), new Color(0, 0, 0, 0))
                .SetEmissionRate(160f)
                .SetCapacity(200)
                .SetBlend(true);
        }

        /// <summary>
        /// 炫彩光标拖尾：定向发射，贴光标尾部留下炫彩拖痕。
        /// <para>运行时每帧由调用方（如 ParticleDemoScene）动态设置：
        /// - <c>Direction</c>：反向于光标移动方向（粒子留在光标走过的路径后方）
        /// - <c>StartColorMin/StartColorMax</c>：按色相循环取相邻彩色（红→橙→黄→绿→青→蓝→紫）
        /// - <c>EmissionRate</c>：0 = 静止时不发射、>0 = 移动时发射
        /// </para>
        /// </summary>
        public static ParticleEmitter CreateRainbowCursorTrail()
        {
            return new ParticleEmitter()
                // Cone：出生点固定在原点，速度沿 Direction 主轴 ±SpreadDeg 发散
                .SetShape(EmissionShape.Cone)
                // 方向初始为 Zero（运行时由 Update 每帧覆盖：反向于光标移动方向）
                .SetVelocity(Vector2.Zero, 22f)
                // 短寿命：粒子迅速消失，只留下紧贴的短拖尾
                .SetLifetime(0.22f, 0.42f)
                // 尺寸随生命缩小：头部大、尾部细
                .SetSize(11f, 2.5f)
                // 速度较小：沿反方向发散一点点，形成"紧贴尾巴"的轨迹
                .SetSpeed(40f, 160f)
                // 颜色：运行时覆盖 StartColor（按色相循环），End 始终淡出
                .SetColor(Color.White, Color.White, new Color(0, 0, 0, 0), new Color(0, 0, 0, 0))
                // 默认 0（静止时不发射拖尾）；Update 里按光标移动速度再开
                .SetEmissionRate(0f)
                .SetCapacity(480)
                .SetBlend(true);
        }

        /// <summary>枪口闪光：狭窄定向高速瞬发、亮白→黄、加色。默认 Burst 触发。</summary>
        public static ParticleEmitter CreateMuzzleFlash()
        {
            return new ParticleEmitter()
                .SetShape(EmissionShape.Cone)
                .SetLifetime(0.08f, 0.2f)
                .SetSize(12f, 0f)
                .SetSpeed(280f, 560f)
                .SetVelocity(new Vector2(0f, -1f), 24f)
                .SetColor(
                    Color.White, new Color(255, 255, 220),
                    new Color(255, 200, 60, 0), new Color(255, 120, 0, 0))
                .SetGravity(80f)
                .SetCapacity(160)
                .SetBlend(true)
                .SetBurstCount(24);
        }

        /// <summary>雨：宽矩形顶部持续下落高速雨滴、预乘 Alpha、细颗粒。可整体下移到宽矩形发光。</summary>
        public static ParticleEmitter CreateRain()
        {
            return new ParticleEmitter()
                .SetShape(EmissionShape.Rect)
                .SetLifetime(1.0f, 1.6f)
                .SetSize(2.5f, 2.5f)
                .SetSpeed(340f, 600f)
                .SetVelocity(new Vector2(0f, 1f), 10f) // 屏幕/世界坐标正 Y 向下
                .SetColor(
                    new Color(130, 180, 235, 120), new Color(160, 205, 255, 150),
                    new Color(60, 90, 140, 0), new Color(90, 130, 190, 0))
                .SetGravity(300f)
                .SetEmissionRate(140f)
                .SetCapacity(400)
                .SetBlend(false);
        }

        /// <summary>雪：大椭圆区域缓慢飘落、柔和小颗粒、预乘 Alpha、左右漂移。持续发射。</summary>
        public static ParticleEmitter CreateSnow()
        {
            return new ParticleEmitter()
                .SetShape(EmissionShape.Ellipse, 6f)
                .SetLifetime(2.5f, 4.0f)
                .SetSize(3.5f, 5f)
                .SetSpeed(18f, 70f)
                .SetVelocity(new Vector2(0f, 1f), 360f)
                .SetGravity(14f)
                .SetColor(
                    Color.White, new Color(235, 242, 250, 235),
                    new Color(255, 255, 255, 0), new Color(235, 242, 250, 0))
                .SetEmissionRate(70f)
                .SetCapacity(300)
                .SetBlend(false);
        }

        /// <summary>雾气：大块低透明度软圆缓慢飘散上浮，预乘 Alpha，营造氛围。持续 / Burst 皆可。</summary>
        public static ParticleEmitter CreateMist()
        {
            return new ParticleEmitter()
                .SetShape(EmissionShape.Ellipse, 8f)
                .SetLifetime(3.0f, 5.0f)
                .SetSize(90f, 180f)
                .SetSpeed(8f, 26f)
                .SetVelocity(Vector2.UnitY, 360f)
                .SetColor(
                    new Color(200, 205, 215, 55), new Color(225, 230, 238, 70),
                    new Color(90, 95, 105, 0), new Color(120, 128, 140, 0))
                .SetGravity(-24f)
                .SetEmissionRate(8f)
                .SetCapacity(80)
                .SetBlend(false)
                .SetDamping(0.5f);
        }

        /// <summary>星光爆裂：全向小颗粒带旋转与角速度、加色闪烁，用于拾取/充能反馈。默认 Burst 触发。</summary>
        /// <param name="baseColor">星光主色。</param>
        public static ParticleEmitter CreateStarburst(Color baseColor)
        {
            Color bright = new Color(
                System.Math.Min(255, baseColor.R + 60),
                System.Math.Min(255, baseColor.G + 60),
                System.Math.Min(255, baseColor.B + 60), 255);
            return new ParticleEmitter()
                .SetShape(EmissionShape.Point)
                .SetLifetime(0.45f, 0.85f)
                .SetSize(5f, 0f)
                .SetSpeed(70f, 210f)
                .SetVelocity(Vector2.UnitY, 360f)
                .SetColor(baseColor, bright, new Color(0, 0, 0, 0), new Color(0, 0, 0, 0))
                .SetGravity(30f)
                .SetRotation(MathF.PI * 2f, -9f, 9f)
                .SetCapacity(240)
                .SetBlend(true)
                .SetBurstCount(36);
        }

        /// <summary>彩带：彩色矩形向上喷洒后重力下落、自带旋转与多彩随机色、预乘 Alpha。默认 Burst 触发。</summary>
        /// <param name="color">主色；传 null 则从预案随机取色。</param>
        public static ParticleEmitter CreateConfetti(Color? color = null)
        {
            Color c = color ?? PickConfettiColor();
            return new ParticleEmitter()
                .SetShape(EmissionShape.Rect)
                .SetLifetime(1.0f, 1.8f)
                .SetSize(5f, 5f)
                .SetSpeed(120f, 320f)
                .SetVelocity(new Vector2(0f, -1f), 55f)
                .SetColor(c, c, new Color(0, 0, 0, 0), new Color(0, 0, 0, 0))
                .SetGravity(220f)
                .SetRotation(MathF.PI * 2f, -8f, 8f)
                .SetCapacity(200)
                .SetBlend(false)
                .SetBurstCount(40);
        }

        /// <summary>
        /// 余烬：持续上飘的慢速火星。用于演示生命周期曲线调制——
        /// 尺寸曲线先胀后缩、速度曲线全程衰减、颜色渐变为「亮黄 → 橙 → 暗红透明」。
        /// 配置可从 <see cref="ParticleEmitter.Data"/> 取出，整体克隆或落盘复用。
        /// </summary>
        public static ParticleEmitter CreateEmber()
        {
            var lifecycle = new ParticleLifecycle
            {
                // 尺寸倍率：出生 0.6 → 约三成寿命处 1.15 → 消亡 0.2（平滑插值）
                SizeMultiplier = new ParticleCurve { Interpolation = ParticleCurveInterpolation.Smooth }
                    .AddKey(0f, 0.6f).AddKey(0.35f, 1.15f).AddKey(1f, 0.2f),
                // 速度倍率：出生 1.0 → 消亡 0.25（逐渐失速）
                SpeedMultiplier = ParticleCurve.Linear(1f, 0.25f),
                // 颜色渐变（≥2 关键帧即启用，覆盖起止颜色线性插值）
                ColorOverLife = new ParticleGradient()
                    .AddKey(0f, new Color(255, 245, 200))
                    .AddKey(0.4f, new Color(255, 150, 40))
                    .AddKey(1f, new Color(90, 20, 10, 0)),
            };

            return new ParticleEmitter()
                .SetShape(EmissionShape.Ellipse, 10f)
                .SetLifetime(1.2f, 2.4f)
                .SetSize(6f, 2f)
                .SetSpeed(8f, 26f)
                .SetVelocity(new Vector2(0f, -1f), 30f)
                .SetColor(
                    new Color(255, 245, 200), new Color(255, 245, 200),
                    new Color(255, 100, 20, 0), new Color(255, 100, 20, 0))
                .SetGravity(-18f)
                .SetDamping(0.35f)
                .SetEmissionRate(18f)
                .SetCapacity(140)
                .SetBlend(true)
                .SetLifecycle(lifecycle);
        }

        // ==================== 新增常用战斗 / 环境预设 ====================

        /// <summary>血液飞溅：暗红颗粒全向喷出后受重力下落，预乘 Alpha。默认 Burst。</summary>
        public static ParticleEmitter CreateBlood()
        {
            return new ParticleEmitter()
                .SetShape(EmissionShape.Point)
                .SetLifetime(0.35f, 0.8f)
                .SetSize(6f, 2f)
                .SetSpeed(80f, 260f)
                .SetVelocity(Vector2.UnitY, 360f)
                .SetColor(
                    new Color(150, 15, 15), new Color(220, 45, 35),
                    new Color(90, 0, 0, 0), new Color(140, 10, 10, 0))
                .SetGravity(360f)
                .SetCapacity(200)
                .SetBlend(false)
                .SetBurstCount(34);
        }

        /// <summary>尘土：低透明度灰褐色软颗粒缓慢扩散，带轻微下落与阻尼。默认 Burst。</summary>
        public static ParticleEmitter CreateDust()
        {
            return new ParticleEmitter()
                .SetShape(EmissionShape.Ellipse, 10f)
                .SetLifetime(0.6f, 1.2f)
                .SetSize(14f, 34f)
                .SetSpeed(18f, 65f)
                .SetVelocity(Vector2.UnitY, 360f)
                .SetColor(
                    new Color(150, 135, 110, 180), new Color(190, 175, 150, 210),
                    new Color(120, 105, 90, 0), new Color(150, 135, 110, 0))
                .SetGravity(18f)
                .SetDamping(0.45f)
                .SetCapacity(180)
                .SetBlend(false)
                .SetBurstCount(30);
        }

        /// <summary>水花：向上锥形喷溅、强重力回落、青白色细颗粒。默认 Burst。</summary>
        public static ParticleEmitter CreateWaterSplash()
        {
            return new ParticleEmitter()
                .SetShape(EmissionShape.Cone)
                .SetLifetime(0.35f, 0.75f)
                .SetSize(4f, 1f)
                .SetSpeed(120f, 280f)
                .SetVelocity(new Vector2(0f, -1f), 70f)
                .SetColor(
                    new Color(160, 210, 255, 220), new Color(230, 245, 255, 240),
                    new Color(80, 140, 200, 0), new Color(120, 180, 230, 0))
                .SetGravity(520f)
                .SetCapacity(220)
                .SetBlend(false)
                .SetBurstCount(40);
        }

        /// <summary>气泡：缓慢上浮、逐渐变大、淡蓝色软圆。持续发射。</summary>
        public static ParticleEmitter CreateBubble()
        {
            return new ParticleEmitter()
                .SetShape(EmissionShape.Ellipse, 12f)
                .SetLifetime(1.2f, 2.4f)
                .SetSize(6f, 12f)
                .SetSpeed(12f, 32f)
                .SetVelocity(new Vector2(0f, -1f), 25f)
                .SetColor(
                    new Color(160, 220, 255, 150), new Color(210, 240, 255, 190),
                    new Color(100, 180, 230, 0), new Color(150, 210, 245, 0))
                .SetGravity(-28f)
                .SetDamping(0.15f)
                .SetEmissionRate(24f)
                .SetCapacity(140)
                .SetBlend(false);
        }

        /// <summary>落叶：宽矩形区域飘落、随机旋转、绿黄棕随机色、预乘 Alpha。持续发射。</summary>
        public static ParticleEmitter CreateLeaves()
        {
            return new ParticleEmitter()
                .SetShape(EmissionShape.Rect)
                .SetOffset(new Vector2(140f, 24f))
                .SetLifetime(2.5f, 4.5f)
                .SetSize(7f, 10f)
                .SetSpeed(15f, 50f)
                .SetVelocity(Vector2.UnitY, 40f)
                .SetColor(
                    new Color(90, 140, 50), new Color(220, 170, 60),
                    new Color(60, 90, 30, 0), new Color(150, 110, 30, 0))
                .SetGravity(40f)
                .SetDamping(0.25f)
                .SetRotation(MathHelper.TwoPi, -4f, 4f)
                .SetEmissionRate(12f)
                .SetCapacity(180)
                .SetBlend(false);
        }

        /// <summary>魔法能量：环形出生、紫青加色、缓慢上浮并旋转。持续发射。</summary>
        public static ParticleEmitter CreateMagic()
        {
            return new ParticleEmitter()
                .SetShape(EmissionShape.Ring, 20f)
                .SetRingInnerRatio(0.55f)
                .SetLifetime(0.8f, 1.6f)
                .SetSize(7f, 0f)
                .SetSpeed(12f, 45f)
                .SetVelocity(new Vector2(0f, -1f), 35f)
                .SetColor(
                    new Color(170, 80, 255, 220), new Color(90, 220, 255, 240),
                    new Color(80, 0, 160, 0), new Color(0, 120, 220, 0))
                .SetGravity(-35f)
                .SetRotation(MathHelper.TwoPi, -2f, 2f)
                .SetEmissionRate(32f)
                .SetCapacity(220)
                .SetBlend(true);
        }

        /// <summary>治疗：绿色/金色小光点上浮、加色发光。持续发射。</summary>
        public static ParticleEmitter CreateHeal()
        {
            return new ParticleEmitter()
                .SetShape(EmissionShape.Ellipse, 12f)
                .SetLifetime(0.8f, 1.5f)
                .SetSize(5f, 0f)
                .SetSpeed(20f, 60f)
                .SetVelocity(new Vector2(0f, -1f), 30f)
                .SetColor(
                    new Color(120, 255, 150), new Color(255, 250, 180),
                    new Color(60, 180, 90, 0), new Color(200, 180, 60, 0))
                .SetGravity(-45f)
                .SetEmissionRate(22f)
                .SetCapacity(140)
                .SetBlend(true);
        }

        /// <summary>传送门：环形出生、紫蓝加色、向内/向上收束并旋转。持续发射。</summary>
        public static ParticleEmitter CreatePortal()
        {
            return new ParticleEmitter()
                .SetShape(EmissionShape.Ring, 24f)
                .SetRingInnerRatio(0.7f)
                .SetLifetime(0.7f, 1.3f)
                .SetSize(8f, 1f)
                .SetSpeed(5f, 28f)
                .SetVelocity(new Vector2(0f, -1f), 20f)
                .SetColor(
                    new Color(150, 60, 255, 210), new Color(80, 200, 255, 230),
                    new Color(100, 0, 180, 0), new Color(0, 100, 200, 0))
                .SetGravity(-20f)
                .SetRotation(MathHelper.TwoPi, -1.5f, 1.5f)
                .SetEmissionRate(40f)
                .SetCapacity(240)
                .SetBlend(true);
        }

        /// <summary>毒气：绿色低透明度大软圆缓慢上浮扩散，预乘 Alpha。持续发射。</summary>
        public static ParticleEmitter CreatePoison()
        {
            return new ParticleEmitter()
                .SetShape(EmissionShape.Ellipse, 10f)
                .SetLifetime(2f, 3.5f)
                .SetSize(35f, 75f)
                .SetSpeed(6f, 22f)
                .SetVelocity(new Vector2(0f, -1f), 360f)
                .SetColor(
                    new Color(80, 160, 60, 150), new Color(130, 200, 80, 180),
                    new Color(40, 100, 30, 0), new Color(70, 140, 40, 0))
                .SetGravity(-18f)
                .SetDamping(0.6f)
                .SetEmissionRate(14f)
                .SetCapacity(180)
                .SetBlend(false);
        }

        /// <summary>烟花：全向高速彩色爆散、带重力与旋转，加色发光。默认 Burst。</summary>
        public static ParticleEmitter CreateFirework()
        {
            return new ParticleEmitter()
                .SetShape(EmissionShape.Point)
                .SetLifetime(0.8f, 1.6f)
                .SetSize(9f, 0f)
                .SetSpeed(120f, 340f)
                .SetVelocity(Vector2.UnitY, 360f)
                .SetColor(
                    new Color(255, 80, 120), new Color(80, 200, 255),
                    new Color(120, 0, 60, 0), new Color(0, 80, 160, 0))
                .SetGravity(90f)
                .SetRotation(MathHelper.TwoPi, -6f, 6f)
                .SetCapacity(360)
                .SetBlend(true)
                .SetBurstCount(90);
        }

        /// <summary>碎石：灰褐色硬颗粒爆散、强重力、随机旋转。默认 Burst。</summary>
        public static ParticleEmitter CreateDebris()
        {
            return new ParticleEmitter()
                .SetShape(EmissionShape.Point)
                .SetLifetime(0.5f, 1.2f)
                .SetSize(4f, 7f)
                .SetSpeed(90f, 270f)
                .SetVelocity(Vector2.UnitY, 360f)
                .SetColor(
                    new Color(110, 105, 100), new Color(180, 170, 150),
                    new Color(60, 55, 50, 0), new Color(120, 110, 90, 0))
                .SetGravity(480f)
                .SetRotation(MathHelper.TwoPi, -10f, 10f)
                .SetCapacity(180)
                .SetBlend(false)
                .SetBurstCount(30);
        }

        private static readonly Color[] _confettiPalette =
        {
            new Color(255, 80, 80), new Color(255, 170, 60), new Color(120, 220, 120),
            new Color(90, 170, 255), new Color(200, 120, 255), new Color(255, 120, 200),
        };

        private static Color PickConfettiColor()
        {
            return _confettiPalette[Random.Shared.Next(_confettiPalette.Length)];
        }

        // ==================== 编辑器预设目录 ====================

        /// <summary>
        /// 编辑器「粒子预设」下拉的数据源（稳定顺序；每次取 <see cref="ParticlePresetInfo.Create"/>
        /// 都会新建发射器，互不共享可变状态）。
        /// </summary>
        public static IReadOnlyList<ParticlePresetInfo> Presets { get; } = new[]
        {
            new ParticlePresetInfo("fire", "火焰", CreateFire),
            new ParticlePresetInfo("smoke", "烟雾", CreateSmoke),
            new ParticlePresetInfo("explosion", "爆炸", CreateExplosion),
            new ParticlePresetInfo("spark", "火花", CreateSpark),
            new ParticlePresetInfo("ember", "余烬（曲线示例）", CreateEmber),
            new ParticlePresetInfo("blood", "血液飞溅", CreateBlood),
            new ParticlePresetInfo("debris", "碎石", CreateDebris),
            new ParticlePresetInfo("dust", "尘土", CreateDust),
            new ParticlePresetInfo("splash", "水花", CreateWaterSplash),
            new ParticlePresetInfo("bubble", "气泡", CreateBubble),
            new ParticlePresetInfo("leaves", "落叶", CreateLeaves),
            new ParticlePresetInfo("magic", "魔法能量", CreateMagic),
            new ParticlePresetInfo("heal", "治疗", CreateHeal),
            new ParticlePresetInfo("portal", "传送门", CreatePortal),
            new ParticlePresetInfo("poison", "毒气", CreatePoison),
            new ParticlePresetInfo("firework", "烟花", CreateFirework),
            new ParticlePresetInfo("starburst", "星光爆裂", () => CreateStarburst(new Color(255, 220, 120))),
            new ParticlePresetInfo("confetti", "彩带", () => CreateConfetti()),
            new ParticlePresetInfo("muzzle", "枪口闪光", CreateMuzzleFlash),
            new ParticlePresetInfo("trail", "拖尾", () => CreateTrail(new Color(80, 220, 255))),
            new ParticlePresetInfo("rain", "雨", CreateRain),
            new ParticlePresetInfo("snow", "雪", CreateSnow),
            new ParticlePresetInfo("mist", "雾气", CreateMist),
        };

        /// <summary>按 <see cref="ParticlePresetInfo.Key"/> 新建一份预设配置数据（深拷贝，可直接落盘）。</summary>
        /// <param name="key">预设键；未命中时返回默认配置。</param>
        /// <returns>配置数据。</returns>
        public static ParticleEmitterData CreateData(string key)
        {
            ParticlePresetInfo? preset = Presets.FirstOrDefault(p =>
                string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));
            return (preset?.Create() ?? new ParticleEmitter()).Data.Clone();
        }
    }
}