using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;

namespace StoneEngine.Particles
{
    /// <summary>发射形状（粒子出生位置分布）。</summary>
    public enum EmissionShape
    {
        /// <summary>点：全部出生在原点。</summary>
        Point,
        /// <summary>矩形：在 <see cref="ParticleEmitterData.Offset"/> 为半宽的矩形内均匀分布。</summary>
        Rect,
        /// <summary>椭圆/圆：在半径为 <see cref="ParticleEmitterData.Radius"/> 的圆（或椭圆）内均匀分布。</summary>
        Ellipse,
        /// <summary>环形：分布在外半径与内半径（<see cref="ParticleEmitterData.RingInnerRatio"/>）之间。</summary>
        Ring,
        /// <summary>圆锥/定向扇形：出生点沿 <see cref="ParticleEmitterData.Direction"/> 主轴、散布 <see cref="ParticleEmitterData.SpreadDeg"/>。</summary>
        Cone,
    }

    /// <summary>
    /// 单个发射器：一段粒子流的「配置 + 运行时」。
    /// 配置全部集中在 <see cref="Data"/>（<see cref="ParticleEmitterData"/>，纯数据、可序列化），
    /// 运行时状态（预分配 <see cref="Particle"/> 数组缓冲、发射累积器、已解析纹理）留在本类。
    /// 本类上的配置属性均为转发到 <see cref="Data"/> 的快捷方式，与直接改 <c>Data</c> 等价。
    /// 一个 <see cref="ParticleSystem"/> 可挂多个 emitter，各自拥有独立的粒子流与纹理。
    /// </summary>
    public sealed class ParticleEmitter
    {
        private Texture2D? _explicitTexture;
        private Texture2D? _resolvedTexture;
        private string? _resolvedUri;
        private float _accumulator;

        /// <summary>用默认配置创建发射器。</summary>
        public ParticleEmitter() : this(null) { }

        /// <summary>用指定配置创建发射器。</summary>
        /// <param name="data">配置数据；null 时使用默认配置。</param>
        public ParticleEmitter(ParticleEmitterData? data)
        {
            Data = data ?? new ParticleEmitterData();
        }

        /// <summary>
        /// 本发射器的配置数据（单一事实来源）。可直接替换或整体拷入另一份配置；
        /// 替换后纹理缓存会失效，下一次取 <see cref="Texture"/> 时按新的 <see cref="ParticleEmitterData.TextureUri"/> 重新解析。
        /// </summary>
        public ParticleEmitterData Data { get; private set; }

        /// <summary>用另一份配置整体覆盖本发射器的配置（保留运行时缓冲与已解析纹理之外的状态）。</summary>
        /// <param name="data">来源配置；null 时不做任何事。</param>
        /// <returns>本发射器（链式）。</returns>
        public ParticleEmitter SetData(ParticleEmitterData? data)
        {
            if (data == null) return this;
            Data.CopyFrom(data);
            _resolvedTexture = null;
            _resolvedUri = null;
            // 容量变了就立即收敛缓冲（尤其改小上限：不能让 AliveCount 停在旧容量上）。
            // 缓冲尚未懒分配时不提前分配（大 MaxParticles 不应在装载/改参时就占内存）。
            if (Buffer != null) EnsureBuffer();
            return this;
        }

        // ==================== 配置（转发到 Data） ====================

        /// <summary>预分配粒子数上限（转发到 <see cref="ParticleEmitterData.MaxParticles"/>）。</summary>
        public int MaxParticles { get => Data.MaxParticles; set => Data.MaxParticles = value; }

        /// <summary>单次 Burst 触发时发射的粒子数（转发到 <see cref="ParticleEmitterData.BurstCount"/>）。</summary>
        public int BurstCount { get => Data.BurstCount; set => Data.BurstCount = value; }

        /// <summary>源区域（转发到 <see cref="ParticleEmitterData.SourceRect"/>）。</summary>
        public Rectangle? SourceRect { get => Data.SourceRect; set => Data.SourceRect = value; }

        /// <summary>每秒连续发射数（转发到 <see cref="ParticleEmitterData.EmissionRate"/>）。</summary>
        public float EmissionRate { get => Data.EmissionRate; set => Data.EmissionRate = value; }

        /// <summary>发射形状（转发到 <see cref="ParticleEmitterData.Shape"/>）。</summary>
        public EmissionShape Shape { get => Data.Shape; set => Data.Shape = value; }

        /// <summary>相对系统世界原点的偏移（转发到 <see cref="ParticleEmitterData.Offset"/>）。</summary>
        public Vector2 Offset { get => Data.Offset; set => Data.Offset = value; }

        /// <summary>Ellipse/Ring 的外半径（转发到 <see cref="ParticleEmitterData.Radius"/>）。</summary>
        public float Radius { get => Data.Radius; set => Data.Radius = value; }

        /// <summary>Ring 的内/外半径比（转发到 <see cref="ParticleEmitterData.RingInnerRatio"/>）。</summary>
        public float RingInnerRatio { get => Data.RingInnerRatio; set => Data.RingInnerRatio = value; }

        /// <summary>定向轴（转发到 <see cref="ParticleEmitterData.Direction"/>）。</summary>
        public Vector2 Direction { get => Data.Direction; set => Data.Direction = value; }

        /// <summary>速度方向散布角（转发到 <see cref="ParticleEmitterData.SpreadDeg"/>）。</summary>
        public float SpreadDeg { get => Data.SpreadDeg; set => Data.SpreadDeg = value; }

        /// <summary>初速度下限（转发到 <see cref="ParticleEmitterData.SpeedMin"/>）。</summary>
        public float SpeedMin { get => Data.SpeedMin; set => Data.SpeedMin = value; }

        /// <summary>初速度上限（转发到 <see cref="ParticleEmitterData.SpeedMax"/>）。</summary>
        public float SpeedMax { get => Data.SpeedMax; set => Data.SpeedMax = value; }

        /// <summary>重力加速度（转发到 <see cref="ParticleEmitterData.GravityScale"/>）。</summary>
        public float GravityScale { get => Data.GravityScale; set => Data.GravityScale = value; }

        /// <summary>阻尼率（转发到 <see cref="ParticleEmitterData.Damping"/>）。</summary>
        public float Damping { get => Data.Damping; set => Data.Damping = value; }

        /// <summary>初始尺寸下限（转发到 <see cref="ParticleEmitterData.StartSizeMin"/>）。</summary>
        public float StartSizeMin { get => Data.StartSizeMin; set => Data.StartSizeMin = value; }

        /// <summary>初始尺寸上限（转发到 <see cref="ParticleEmitterData.StartSizeMax"/>）。</summary>
        public float StartSizeMax { get => Data.StartSizeMax; set => Data.StartSizeMax = value; }

        /// <summary>寿命末尺寸下限（转发到 <see cref="ParticleEmitterData.EndSizeMin"/>）。</summary>
        public float EndSizeMin { get => Data.EndSizeMin; set => Data.EndSizeMin = value; }

        /// <summary>寿命末尺寸上限（转发到 <see cref="ParticleEmitterData.EndSizeMax"/>）。</summary>
        public float EndSizeMax { get => Data.EndSizeMax; set => Data.EndSizeMax = value; }

        /// <summary>寿命下限（转发到 <see cref="ParticleEmitterData.LifeMin"/>）。</summary>
        public float LifeMin { get => Data.LifeMin; set => Data.LifeMin = value; }

        /// <summary>寿命上限（转发到 <see cref="ParticleEmitterData.LifeMax"/>）。</summary>
        public float LifeMax { get => Data.LifeMax; set => Data.LifeMax = value; }

        /// <summary>初始颜色下限（转发到 <see cref="ParticleEmitterData.StartColorMin"/>）。</summary>
        public Color StartColorMin { get => Data.StartColorMin; set => Data.StartColorMin = value; }

        /// <summary>初始颜色上限（转发到 <see cref="ParticleEmitterData.StartColorMax"/>）。</summary>
        public Color StartColorMax { get => Data.StartColorMax; set => Data.StartColorMax = value; }

        /// <summary>终点颜色下限（转发到 <see cref="ParticleEmitterData.EndColorMin"/>）。</summary>
        public Color EndColorMin { get => Data.EndColorMin; set => Data.EndColorMin = value; }

        /// <summary>终点颜色上限（转发到 <see cref="ParticleEmitterData.EndColorMax"/>）。</summary>
        public Color EndColorMax { get => Data.EndColorMax; set => Data.EndColorMax = value; }

        /// <summary>是否加色混合（转发到 <see cref="ParticleEmitterData.Additive"/>）。</summary>
        public bool Additive { get => Data.Additive; set => Data.Additive = value; }

        /// <summary>随机初始旋转（转发到 <see cref="ParticleEmitterData.RandomRotation"/>）。</summary>
        public float RandomRotation { get => Data.RandomRotation; set => Data.RandomRotation = value; }

        /// <summary>角速度下限（转发到 <see cref="ParticleEmitterData.AngularVelocityMin"/>）。</summary>
        public float AngularVelocityMin { get => Data.AngularVelocityMin; set => Data.AngularVelocityMin = value; }

        /// <summary>角速度上限（转发到 <see cref="ParticleEmitterData.AngularVelocityMax"/>）。</summary>
        public float AngularVelocityMax { get => Data.AngularVelocityMax; set => Data.AngularVelocityMax = value; }

        /// <summary>生命周期曲线调制组（转发到 <see cref="ParticleEmitterData.Lifecycle"/>）。</summary>
        public ParticleLifecycle Lifecycle { get => Data.Lifecycle; set => Data.Lifecycle = value; }

        // ==================== 运行时 ====================

        /// <summary>
        /// 每粒子纹理（运行时值，不参与序列化）。
        /// 优先返回显式设置的纹理；否则按 <see cref="ParticleEmitterData.TextureUri"/> 经 <see cref="ParticleTextureResolver"/> 解析并缓存。
        /// 两者都取不到时返回 null，渲染器回退到模块级共享软圆预设纹理。
        /// </summary>
        public Texture2D? Texture
        {
            get
            {
                if (_explicitTexture != null) return _explicitTexture;
                string? uri = Data.TextureUri;
                if (string.IsNullOrEmpty(uri)) return null;
                if (_resolvedUri == uri) return _resolvedTexture;
                _resolvedTexture = ParticleTextureResolver.Resolve(uri);
                _resolvedUri = uri;
                return _resolvedTexture;
            }
            set
            {
                _explicitTexture = value;
                _resolvedTexture = null;
                _resolvedUri = null;
            }
        }

        /// <summary>预分配粒子数组（首次 Emit 前懒分配到 <see cref="MaxParticles"/> 容量）。</summary>
        internal Particle[]? Buffer;

        /// <summary>存活粒子数（索引 [0, AliveCount) 为存活；死亡粒子用 swap-pop 回收）。</summary>
        internal int AliveCount;

        // ==================== 链式配置 ====================

        /// <summary>设置发射形状。</summary>
        public ParticleEmitter SetShape(EmissionShape shape, float radius = 0f)
        {
            Data.Shape = shape;
            if (radius > 0f) Data.Radius = radius;
            return this;
        }

        /// <summary>设置发射形状偏移（Rect 时为半尺寸，其余为出生点偏移）。</summary>
        /// <param name="offset">局部偏移（像素）。</param>
        /// <returns>本发射器（链式）。</returns>
        public ParticleEmitter SetOffset(Vector2 offset)
        {
            Data.Offset = offset;
            return this;
        }

        /// <summary>设置 Ring 形状的内/外半径比（0=实心椭圆，1=纯环）。</summary>
        /// <param name="ratio">内径比（会被裁剪到 0~1）。</param>
        /// <returns>本发射器（链式）。</returns>
        public ParticleEmitter SetRingInnerRatio(float ratio)
        {
            Data.RingInnerRatio = Math.Clamp(ratio, 0f, 1f);
            return this;
        }

        /// <summary>设置寿命范围（秒）。</summary>
        public ParticleEmitter SetLifetime(float min, float max)
        {
            Data.LifeMin = min; Data.LifeMax = max;
            return this;
        }

        /// <summary>设置初始/末尺寸（像素宽）。</summary>
        public ParticleEmitter SetSize(float start, float end)
        {
            Data.StartSizeMin = Data.StartSizeMax = start;
            Data.EndSizeMin = Data.EndSizeMax = end;
            return this;
        }

        /// <summary>设置初速度范围（像素/秒）。</summary>
        public ParticleEmitter SetSpeed(float min, float max)
        {
            Data.SpeedMin = min; Data.SpeedMax = max;
            return this;
        }

        /// <summary>设置发射方向与散布角（度）。</summary>
        public ParticleEmitter SetVelocity(Vector2 direction, float spreadDeg)
        {
            Data.Direction = direction;
            Data.SpreadDeg = spreadDeg;
            return this;
        }

        /// <summary>设置起止颜色范围。</summary>
        public ParticleEmitter SetColor(Color startMin, Color startMax, Color endMin, Color endMax)
        {
            Data.StartColorMin = startMin; Data.StartColorMax = startMax;
            Data.EndColorMin = endMin; Data.EndColorMax = endMax;
            return this;
        }

        /// <summary>设置重力加速度（像素/秒²，正 Y 向下）。</summary>
        public ParticleEmitter SetGravity(float scale)
        {
            Data.GravityScale = scale;
            return this;
        }

        /// <summary>设置持续发射速率（个/秒）。</summary>
        public ParticleEmitter SetEmissionRate(float perSecond)
        {
            Data.EmissionRate = perSecond;
            return this;
        }

        /// <summary>设置粒子纹理与可选源区域（显式纹理优先于 <see cref="ParticleEmitterData.TextureUri"/>）。</summary>
        public ParticleEmitter SetTexture(Texture2D texture, Rectangle? source = null)
        {
            Texture = texture;
            Data.SourceRect = source;
            return this;
        }

        /// <summary>按资源路径设置粒子纹理（运行时经 <see cref="ParticleTextureResolver"/> 解析）。</summary>
        public ParticleEmitter SetTextureUri(string uri, Rectangle? source = null)
        {
            Data.TextureUri = uri;
            Data.SourceRect = source;
            _explicitTexture = null;
            _resolvedTexture = null;
            _resolvedUri = null;
            return this;
        }

        /// <summary>设置预分配粒子数上限。</summary>
        public ParticleEmitter SetCapacity(int maxParticles)
        {
            Data.MaxParticles = maxParticles;
            return this;
        }

        /// <summary>设置混合方式：true = 加色混合，false = 预乘 Alpha 混合。</summary>
        public ParticleEmitter SetBlend(bool additive)
        {
            Data.Additive = additive;
            return this;
        }

        /// <summary>设置阻尼率（0=无，1=完全阻尼）。</summary>
        public ParticleEmitter SetDamping(float damping)
        {
            Data.Damping = damping;
            return this;
        }

        /// <summary>设置单次 Burst 触发时的粒子数。</summary>
        public ParticleEmitter SetBurstCount(int count)
        {
            Data.BurstCount = count;
            return this;
        }

        /// <summary>设置随机初始旋转角与角速度范围（弧度/秒）。</summary>
        /// <param name="randomRadians">随机初始旋转（0..<paramref name="randomRadians"/>，传 0 = 不随机）。</param>
        /// <param name="angularVelMin">角速度下限（可为负）。</param>
        /// <param name="angularVelMax">角速度上限。</param>
        public ParticleEmitter SetRotation(float randomRadians, float angularVelMin = 0f, float angularVelMax = 0f)
        {
            Data.RandomRotation = randomRadians;
            Data.AngularVelocityMin = angularVelMin;
            Data.AngularVelocityMax = angularVelMax;
            return this;
        }

        /// <summary>设置生命周期曲线调制组。</summary>
        /// <param name="lifecycle">曲线组；null 时重置为「不调制」。</param>
        public ParticleEmitter SetLifecycle(ParticleLifecycle? lifecycle)
        {
            Data.Lifecycle = lifecycle ?? new ParticleLifecycle();
            return this;
        }

        // ==================== 运行时 ====================

        private void EnsureBuffer()
        {
            int capacity = Math.Max(1, Data.MaxParticles);
            if (Buffer == null)
            {
                Buffer = new Particle[capacity];
                return;
            }
            if (Buffer.Length == capacity) return;

            // ★ 运行中改「粒子上限」：必须保留/收敛存活计数。
            //   旧实现直接换数组，AliveCount 仍是旧上限内的大值；随后 Update 的
            //   swap-pop `buf[AliveCount - 1]` 在新数组上越界（用户实测崩溃：
            //   System.IndexOutOfRangeException @ ParticleEmitter.Update 第 462 行）。
            var resized = new Particle[capacity];
            int keep = Math.Min(AliveCount, capacity);
            if (keep > 0) Array.Copy(Buffer, resized, keep);
            Buffer = resized;
            AliveCount = keep;   // 缩小上限时丢弃超出的粒子（这是用户改小上限的必然结果）
        }

        /// <summary>产出 <paramref name="count"/> 个粒子到以 <paramref name="worldPos"/> 为原点、按形状采样的位置。</summary>
        internal void Emit(int count, Vector2 worldPos, Random rng)
        {
            if (count <= 0) return;
            EnsureBuffer();
            var buf = Buffer!;
            for (int k = 0; k < count; k++)
            {
                if (AliveCount >= buf.Length) break; // 达到 MaxParticles：丢弃多余
                Particle p = CreateParticle(SampleSpawnPosition(worldPos, rng), rng);
                buf[AliveCount] = p;
                AliveCount++;
            }
        }

        private Vector2 SampleSpawnPosition(Vector2 worldPos, Random rng)
        {
            ParticleEmitterData d = Data;
            switch (d.Shape)
            {
                case EmissionShape.Rect:
                    return worldPos + new Vector2(
                        (float)((rng.NextDouble() * 2.0 - 1.0) * d.Offset.X),
                        (float)((rng.NextDouble() * 2.0 - 1.0) * d.Offset.Y));

                case EmissionShape.Ellipse:
                {
                    float angle = (float)(rng.NextDouble() * MathFor.TwoPi);
                    float rr = (float)Math.Sqrt(rng.NextDouble()); // 平方根保证面积均匀
                    float r = d.Radius * rr;
                    return worldPos + new Vector2((float)Math.Cos(angle) * r, (float)Math.Sin(angle) * r);
                }

                case EmissionShape.Ring:
                {
                    float angle = (float)(rng.NextDouble() * MathFor.TwoPi);
                    float inner = d.Radius * d.RingInnerRatio;
                    float range = d.Radius - inner;
                    float r = inner + range * (float)Math.Sqrt(rng.NextDouble());
                    return worldPos + new Vector2((float)Math.Cos(angle) * r, (float)Math.Sin(angle) * r);
                }

                case EmissionShape.Cone:
                    return worldPos; // Cone 只约束速度方向，出生点固定在原点

                case EmissionShape.Point:
                default:
                    return worldPos;
            }
        }

        private Particle CreateParticle(Vector2 pos, Random rng)
        {
            ParticleEmitterData d = Data;

            // 初速度方向：Direction 绕 Z 旋转 ±SpreadDeg/2
            float halfSpread = d.SpreadDeg * 0.5f;
            float dirAngle = (float)Math.Atan2(d.Direction.Y, d.Direction.X); // 弧度
            float pick = (float)((rng.NextDouble() * 2.0 - 1.0) * halfSpread) * MathFor.Deg2Rad;
            float angle = dirAngle + pick;
            float speed = d.SpeedMin + (float)(rng.NextDouble() * (d.SpeedMax - d.SpeedMin));

            float life = d.LifeMin + (float)(rng.NextDouble() * (d.LifeMax - d.LifeMin));
            float startSize = d.StartSizeMin + (float)(rng.NextDouble() * (d.StartSizeMax - d.StartSizeMin));
            float endSize = d.EndSizeMin + (float)(rng.NextDouble() * (d.EndSizeMax - d.EndSizeMin));

            Color start = LerpColor(d.StartColorMin, d.StartColorMax, (float)rng.NextDouble());
            Color end = LerpColor(d.EndColorMin, d.EndColorMax, (float)rng.NextDouble());

            float baseRotation = d.RandomRotation > 0f
                ? (float)(rng.NextDouble() * MathFor.TwoPi)
                : 0f;
            float angularVel = d.AngularVelocityMin +
                (float)(rng.NextDouble() * (d.AngularVelocityMax - d.AngularVelocityMin));

            var velocity = new Vector2((float)Math.Cos(angle) * speed, (float)Math.Sin(angle) * speed);

            // 图集随机帧：每个粒子独立抽一个区域（随机纹理的核心）。
            // 非空 SourceRects 优先于单区域 SourceRect；坏矩形/空列表回退单区域或整张纹理。
            Rectangle sourceRect = default;
            if (d.SourceRects is { Count: > 0 })
            {
                Rectangle candidate = d.SourceRects[rng.Next(d.SourceRects.Count)];
                if (candidate.Width > 0 && candidate.Height > 0) sourceRect = candidate;
            }
            if (sourceRect.Width <= 0 && d.SourceRect is Rectangle single
                && single.Width > 0 && single.Height > 0)
            {
                sourceRect = single;
            }

            return new Particle
            {
                Position = pos,
                Velocity = velocity,
                BaseVelocity = velocity,
                Rotation = baseRotation,
                BaseRotation = baseRotation,
                AngularVelocity = angularVel,
                Size = startSize,
                SourceRect = sourceRect,
                StartSize = startSize,
                EndSize = endSize,
                StartColor = start,
                EndColor = end,
                Color = start,
                Life = life,
                MaxLife = life,
                Alive = true,
            };
        }

        /// <summary>按连续发射速率累积并补充刚好整数个粒子；可被全局倍率/预算截断。</summary>
        internal void EmitContinuously(float dt, Vector2 worldPos, Random rng,
                                       float emissionScale, ref int remainingBudget)
        {
            float rate = Data.EmissionRate * Math.Max(0f, emissionScale);
            if (rate <= 0f || dt <= 0f || remainingBudget <= 0) return;

            _accumulator += rate * dt;
            int toEmit = (int)_accumulator;
            if (toEmit <= 0) return;

            if (toEmit > remainingBudget) toEmit = remainingBudget;
            if (toEmit <= 0) return;

            _accumulator -= toEmit;
            remainingBudget -= toEmit;
            Emit(toEmit, worldPos, rng);
        }

        /// <summary>积分 + 生命周期曲线 + swap-pop 回收。dt 为引擎已时间缩放的帧间隔（秒）。</summary>
        internal void Update(float dt)
        {
            if (dt <= 0f || AliveCount == 0 || Buffer == null) return;
            var buf = Buffer;
            // 防御：任何路径把 AliveCount 留在超出缓冲容量的位置都不允许进入 swap-pop。
            if (AliveCount > buf.Length) AliveCount = buf.Length;
            if (AliveCount == 0) return;
            ParticleEmitterData d = Data;
            ParticleLifecycle lc = d.Lifecycle;

            float dampFactor = Math.Max(0f, 1f - d.Damping * dt);
            float gravity = d.GravityScale * dt;
            bool useSizeCurve = !lc.SizeMultiplier.IsEmpty;
            bool useSpeedCurve = !lc.SpeedMultiplier.IsEmpty;
            bool useRotCurve = !lc.RotationOffset.IsEmpty;
            bool useColorCurve = lc.ColorOverLife.Enabled;

            int i = 0;
            while (i < AliveCount)
            {
                Particle p = buf[i];
                if (p.Life <= 0f)
                {
                    buf[i] = buf[AliveCount - 1]; // swap-pop
                    AliveCount--;
                    continue;
                }

                // 物理积分作用在 BaseVelocity 上，最终速度再由速度曲线倍率调制，
                // 避免曲线每帧覆盖掉重力与阻尼的累积效果。
                p.BaseVelocity.Y += gravity;
                p.BaseVelocity.X *= dampFactor;
                p.BaseVelocity.Y *= dampFactor;

                float t = p.MaxLife > 0f ? 1f - (p.Life / p.MaxLife) : 1f; // 0→1
                if (t < 0f) t = 0f; else if (t > 1f) t = 1f;

                float speedMul = useSpeedCurve ? lc.SpeedMultiplier.Evaluate(t) : 1f;
                p.Velocity = new Vector2(p.BaseVelocity.X * speedMul, p.BaseVelocity.Y * speedMul);
                p.Position += p.Velocity * dt;

                float elapsed = p.MaxLife - p.Life;
                p.Rotation = p.BaseRotation + p.AngularVelocity * elapsed
                    + (useRotCurve ? lc.RotationOffset.Evaluate(t) : 0f);

                float size = p.StartSize + (p.EndSize - p.StartSize) * t;
                p.Size = useSizeCurve ? size * lc.SizeMultiplier.Evaluate(t) : size;

                p.Color = useColorCurve
                    ? lc.ColorOverLife.Evaluate(t)
                    : LerpColor(p.StartColor, p.EndColor, t);

                p.Life -= dt;
                buf[i] = p;
                i++;
            }
        }

        /// <summary>清空本发射器所有存活粒子。</summary>
        internal void Clear()
        {
            AliveCount = 0;
            _accumulator = 0f;
        }

        /// <summary>当前存活粒子数。</summary>
        public int ActiveCount => AliveCount;

        /// <summary>
        /// 当前存活粒子的只读视图（索引 [0, <see cref="ActiveCount"/>)；供编辑器预览渲染等
        /// 外部消费者<b>只读</b>遍历，不暴露可写缓冲）。
        /// </summary>
        public ReadOnlySpan<Particle> AliveParticles
            => Buffer == null ? ReadOnlySpan<Particle>.Empty
                              : new ReadOnlySpan<Particle>(Buffer, 0, AliveCount);

        /// <summary>是否还有存活粒子。</summary>
        public bool HasActiveParticles => AliveCount > 0;

        private static Color LerpColor(Color a, Color b, float t)
        {
            if (t <= 0f) return a;
            if (t >= 1f) return b;
            // ★ 不要用 new Color(float,float,float,float)：那是 0~1 归一化构造，
            //   传 0..255 的通道会被钳成 1 ⇒ 粒子变成纯白（无颜色关键帧时起止色"失效"的根因）。
            return Color.Lerp(a, b, t);
        }

        private static class MathFor
        {
            public const float TwoPi = (float)(Math.PI * 2.0);
            public const float Deg2Rad = (float)(Math.PI / 180.0);
        }
    }
}
