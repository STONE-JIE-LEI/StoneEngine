using Microsoft.Xna.Framework;
using StoneEngine.Core;
using System;
using System.Collections.Generic;

namespace StoneEngine.Particles
{
    /// <summary>
    /// 发射器的纯配置数据（不含任何运行时状态与引擎对象引用）。
    /// 与 <c>ParticleEmitter</c> 的运行时缓冲分离，便于克隆、预设复用与二进制序列化落盘；
    /// 纹理以 <see cref="TextureUri"/> 资源名表示，运行时再解析为 <c>Texture2D</c>。
    /// <para>
    /// <b>场景资产契约</b>：本类型的每个公共属性都带 <see cref="ScenePropertyAttribute"/>，
    /// 因而既能被 <c>ParticleSystem.EmitterData</c> 的容器/嵌套检查器逐项编辑，
    /// 也能被构建预检的「嵌套资产引用扫描」发现纹理引用（见 <c>BuildPreflight.ScanNestedAssets</c>）。
    /// 生命周期曲线 <see cref="Lifecycle"/> 不在此逐项标注 —— 曲线/渐变由粒子编辑面板专门绘制。
    /// </para>
    /// </summary>
    public sealed class ParticleEmitterData
    {
        /// <summary>预分配粒子数上限（数组容量固定，防 GC 与内存囤积；爆发超过上限时丢弃多余粒子）。</summary>
        [SceneProperty(Category = "粒子·发射", Label = "粒子上限", Order = 0, Min = 1, Max = 100000)]
        public int MaxParticles { get; set; } = 256;

        /// <summary>单次 Burst 触发时发射的粒子数。</summary>
        [SceneProperty(Category = "粒子·发射", Label = "爆发数量", Order = 1, Min = 0, Max = 100000)]
        public int BurstCount { get; set; } = 24;

        /// <summary>
        /// 每粒子纹理的<b>资源名</b>（<c>assets.json</c> 中的名称，与 <c>Sprite.TextureName</c> 同源；
        /// null 或空 = 使用模块级共享软圆预设纹理）。运行时经 <see cref="ParticleTextureResolver"/>
        /// 走 <c>IResourceManager.Load&lt;Texture2D&gt;</c> 解析。
        /// </summary>
        [SceneProperty(Category = "粒子·外观", Label = "粒子纹理", Order = 0,
            AssetType = ScenePropertyAssetType.Texture)]
        public string? TextureUri { get; set; }

        /// <summary>源区域（图集/精灵帧；null = 整张纹理）。</summary>
        [SceneProperty(Category = "粒子·外观", Label = "源区域", Order = 1)]
        public Rectangle? SourceRect { get; set; }

        /// <summary>
        /// 粒子图集资源（<c>.sepa</c>）的资产名。仅编辑器用来「导入 / 重新导入区域」，
        /// 运行期<b>不读取 .sepa</b>（区域已烘焙进 <see cref="SourceRects"/>，Player 无需 Animation 依赖）。
        /// </summary>
        [SceneProperty(Category = "粒子·外观", Label = "粒子图集（.sepa，用粒子面板导入）", Order = 10,
            AssetType = ScenePropertyAssetType.Sepa)]
        public string? AtlasAsset { get; set; }

        /// <summary>
        /// 图集区域列表：每个新粒子<b>随机取一个</b>作为自己的源矩形，从而实现随机纹理。
        /// <para>由编辑器从 <see cref="AtlasAsset"/> 导入；非空时优先于 <see cref="SourceRect"/>。
        /// 空列表 = 退回单区域/整张纹理。</para>
        /// </summary>
        [SceneProperty(Category = "粒子·外观", Label = "图集区域（每粒子随机）", Order = 11)]
        public List<Rectangle> SourceRects
        {
            get => _sourceRects;
            set => _sourceRects = value ?? new List<Rectangle>();
        }

        private List<Rectangle> _sourceRects = new();

        /// <summary>每秒连续发射数（0 = 仅手动 Burst）。</summary>
        [SceneProperty(Category = "粒子·发射", Label = "发射率（个/秒）", Order = 2, Min = 0, Max = 100000, Step = 0.1)]
        public float EmissionRate { get; set; } = 0f;

        /// <summary>发射形状。</summary>
        [SceneProperty(Category = "粒子·形状", Label = "发射形状", Order = 0)]
        public EmissionShape Shape { get; set; } = EmissionShape.Point;

        /// <summary>相对系统世界原点的偏移。对 Rect 形状兼作矩形半尺寸（宽高 = Offset*2）。</summary>
        [SceneProperty(Category = "粒子·形状", Label = "偏移（Rect=半尺寸）", Order = 1,
            EnabledWhen = "Shape == Rect")]
        public Vector2 Offset { get; set; } = Vector2.Zero;

        /// <summary>Ellipse/Ring 的外半径（像素）。</summary>
        // 注：Ellipse 与 Ring 都用 Radius，而 EnabledWhen 只支持单条件（无 OR），故不加条件门控。
        [SceneProperty(Category = "粒子·形状", Label = "外半径（Ellipse/Ring）", Order = 2, Min = 0, Max = 100000)]
        public float Radius { get; set; } = 0f;

        /// <summary>Ring 的内/外半径比（0=实心椭圆，越接近 1 越像纯环形）。</summary>
        [SceneProperty(Category = "粒子·形状", Label = "环形内径比", Order = 3, Min = 0, Max = 1, Step = 0.01,
            EnabledWhen = "Shape == Ring")]
        public float RingInnerRatio { get; set; } = 0f;

        /// <summary>定向轴（屏幕坐标：正 Y 向下）。默认向上。</summary>
        [SceneProperty(Category = "粒子·速度", Label = "方向", Order = 0)]
        public Vector2 Direction { get; set; } = new Vector2(0f, -1f);

        /// <summary>速度方向散布角（度；360 = 全向爆炸）。</summary>
        [SceneProperty(Category = "粒子·速度", Label = "散布角（度）", Order = 1, Min = 0, Max = 360, Step = 1)]
        public float SpreadDeg { get; set; } = 360f;

        /// <summary>初速度下限（像素/秒）。</summary>
        [SceneProperty(Category = "粒子·速度", Label = "初速度下限", Order = 2, Min = 0, Max = 100000, Step = 1)]
        public float SpeedMin { get; set; } = 0f;

        /// <summary>初速度上限（像素/秒）。</summary>
        [SceneProperty(Category = "粒子·速度", Label = "初速度上限", Order = 3, Min = 0, Max = 100000, Step = 1)]
        public float SpeedMax { get; set; } = 0f;

        /// <summary>重力加速度（像素/秒²，正 Y 向下）。</summary>
        [SceneProperty(Category = "粒子·速度", Label = "重力", Order = 4, Min = -10000, Max = 10000, Step = 1)]
        public float GravityScale { get; set; } = 0f;

        /// <summary>阻尼率（0=无；1=完全阻尼）。实际按 <c>1 - Damping*dt</c> 对速度衰减。</summary>
        [SceneProperty(Category = "粒子·速度", Label = "阻尼", Order = 5, Min = 0, Max = 1, Step = 0.01)]
        public float Damping { get; set; } = 0f;

        /// <summary>初始尺寸下限（像素宽）。</summary>
        [SceneProperty(Category = "粒子·寿命与尺寸", Label = "初始尺寸下限", Order = 0, Min = 0, Max = 100000, Step = 0.5)]
        public float StartSizeMin { get; set; } = 8f;

        /// <summary>初始尺寸上限（像素宽）。</summary>
        [SceneProperty(Category = "粒子·寿命与尺寸", Label = "初始尺寸上限", Order = 1, Min = 0, Max = 100000, Step = 0.5)]
        public float StartSizeMax { get; set; } = 8f;

        /// <summary>寿命末尺寸下限（像素宽）。</summary>
        [SceneProperty(Category = "粒子·寿命与尺寸", Label = "末尺寸下限", Order = 2, Min = 0, Max = 100000, Step = 0.5)]
        public float EndSizeMin { get; set; } = 0f;

        /// <summary>寿命末尺寸上限（像素宽）。</summary>
        [SceneProperty(Category = "粒子·寿命与尺寸", Label = "末尺寸上限", Order = 3, Min = 0, Max = 100000, Step = 0.5)]
        public float EndSizeMax { get; set; } = 0f;

        /// <summary>寿命下限（秒）。</summary>
        [SceneProperty(Category = "粒子·寿命与尺寸", Label = "寿命下限", Order = 4, Min = 0, Max = 10000, Step = 0.05)]
        public float LifeMin { get; set; } = 1f;

        /// <summary>寿命上限（秒）。</summary>
        [SceneProperty(Category = "粒子·寿命与尺寸", Label = "寿命上限", Order = 5, Min = 0, Max = 10000, Step = 0.05)]
        public float LifeMax { get; set; } = 1f;

        /// <summary>初始颜色下限（RGBA 各自在 min..max 随机）。</summary>
        [SceneProperty(Category = "粒子·颜色", Label = "初始色下限", Order = 0)]
        public Color StartColorMin { get; set; } = Color.White;

        /// <summary>初始颜色上限。</summary>
        [SceneProperty(Category = "粒子·颜色", Label = "初始色上限", Order = 1)]
        public Color StartColorMax { get; set; } = Color.White;

        /// <summary>终点颜色下限。</summary>
        [SceneProperty(Category = "粒子·颜色", Label = "终点色下限", Order = 2)]
        public Color EndColorMin { get; set; } = Color.White;

        /// <summary>终点颜色上限。</summary>
        [SceneProperty(Category = "粒子·颜色", Label = "终点色上限", Order = 3)]
        public Color EndColorMax { get; set; } = Color.White;

        /// <summary>true = 加色混合（发光）；false = 预乘 Alpha 混合。默认 true。</summary>
        [SceneProperty(Category = "粒子·外观", Label = "加色混合", Order = 2)]
        public bool Additive { get; set; } = true;

        /// <summary>随机初始旋转（弧度；&gt;0 时每个粒子在 0..2π 内随机取初始旋转角）。</summary>
        [SceneProperty(Category = "粒子·外观", Label = "随机初始旋转", Order = 3, Min = 0, Max = 6.2832, Step = 0.01)]
        public float RandomRotation { get; set; } = 0f;

        /// <summary>角速度下限（弧度/秒，可为负 = 反向旋转）。</summary>
        [SceneProperty(Category = "粒子·外观", Label = "角速度下限", Order = 4, Min = -100, Max = 100, Step = 0.05)]
        public float AngularVelocityMin { get; set; } = 0f;

        /// <summary>角速度上限（弧度/秒）。</summary>
        [SceneProperty(Category = "粒子·外观", Label = "角速度上限", Order = 5, Min = -100, Max = 100, Step = 0.05)]
        public float AngularVelocityMax { get; set; } = 0f;

        /// <summary>
        /// 生命周期曲线调制组（尺寸/速度/旋转/颜色）。默认全空，即不改变既有表现。
        /// <para>不标 <see cref="ScenePropertyAttribute"/>：曲线/渐变关键帧由粒子编辑面板专门绘制，
        /// 通用容器检查器只展开「标量为标量」的成员；序列化仍完整写入（见 ParticlesSceneSerialization）。</para>
        /// <para>setter 对 null 回退为新实例：旧档/手写 JSON 里 <c>"Lifecycle": null</c> 不得让
        /// 发射器每帧采样时抛 NRE。</para>
        /// </summary>
        public ParticleLifecycle Lifecycle
        {
            get => _lifecycle;
            set => _lifecycle = value ?? new ParticleLifecycle();
        }

        private ParticleLifecycle _lifecycle = new ParticleLifecycle();

        /// <summary>深拷贝（含生命周期曲线，修改副本不影响原对象）。</summary>
        /// <returns>副本。</returns>
        public ParticleEmitterData Clone()
        {
            return new ParticleEmitterData
            {
                MaxParticles = MaxParticles,
                BurstCount = BurstCount,
                TextureUri = TextureUri,
                SourceRect = SourceRect,
                AtlasAsset = AtlasAsset,
                SourceRects = new List<Rectangle>(SourceRects ?? new List<Rectangle>()),
                EmissionRate = EmissionRate,
                Shape = Shape,
                Offset = Offset,
                Radius = Radius,
                RingInnerRatio = RingInnerRatio,
                Direction = Direction,
                SpreadDeg = SpreadDeg,
                SpeedMin = SpeedMin,
                SpeedMax = SpeedMax,
                GravityScale = GravityScale,
                Damping = Damping,
                StartSizeMin = StartSizeMin,
                StartSizeMax = StartSizeMax,
                EndSizeMin = EndSizeMin,
                EndSizeMax = EndSizeMax,
                LifeMin = LifeMin,
                LifeMax = LifeMax,
                StartColorMin = StartColorMin,
                StartColorMax = StartColorMax,
                EndColorMin = EndColorMin,
                EndColorMax = EndColorMax,
                Additive = Additive,
                RandomRotation = RandomRotation,
                AngularVelocityMin = AngularVelocityMin,
                AngularVelocityMax = AngularVelocityMax,
                Lifecycle = Lifecycle.Clone(),
            };
        }

        /// <summary>把另一份配置数据整体拷入本对象（不替换 <see cref="Lifecycle"/> 实例本身，只覆盖其内容）。</summary>
        /// <param name="other">来源配置；null 时不做任何事。</param>
        /// <returns>本对象（链式）。</returns>
        public ParticleEmitterData CopyFrom(ParticleEmitterData? other)
        {
            if (other == null) return this;

            MaxParticles = other.MaxParticles;
            BurstCount = other.BurstCount;
            TextureUri = other.TextureUri;
            SourceRect = other.SourceRect;
            AtlasAsset = other.AtlasAsset;
            SourceRects = new List<Rectangle>(other.SourceRects ?? new List<Rectangle>());
            EmissionRate = other.EmissionRate;
            Shape = other.Shape;
            Offset = other.Offset;
            Radius = other.Radius;
            RingInnerRatio = other.RingInnerRatio;
            Direction = other.Direction;
            SpreadDeg = other.SpreadDeg;
            SpeedMin = other.SpeedMin;
            SpeedMax = other.SpeedMax;
            GravityScale = other.GravityScale;
            Damping = other.Damping;
            StartSizeMin = other.StartSizeMin;
            StartSizeMax = other.StartSizeMax;
            EndSizeMin = other.EndSizeMin;
            EndSizeMax = other.EndSizeMax;
            LifeMin = other.LifeMin;
            LifeMax = other.LifeMax;
            StartColorMin = other.StartColorMin;
            StartColorMax = other.StartColorMax;
            EndColorMin = other.EndColorMin;
            EndColorMax = other.EndColorMax;
            Additive = other.Additive;
            RandomRotation = other.RandomRotation;
            AngularVelocityMin = other.AngularVelocityMin;
            AngularVelocityMax = other.AngularVelocityMax;
            Lifecycle = other.Lifecycle.Clone();
            return this;
        }

        /// <summary>
        /// 把数值范围收敛到合法形状（min ≤ max、非负寿命/尺寸/粒子上限）。
        /// 仅由编辑器在提交前调用；<b>读取/装配路径不调用</b>，避免静默改写用户已落盘的数据。
        /// </summary>
        public void Normalize()
        {
            if (MaxParticles < 1) MaxParticles = 1;
            if (BurstCount < 0) BurstCount = 0;
            if (EmissionRate < 0f) EmissionRate = 0f;
            // 图集区域：丢掉零/负尺寸项（手写 JSON 或旧图集可能留下坏矩形）。
            SourceRects ??= new List<Rectangle>();
            SourceRects.RemoveAll(r => r.Width <= 0 || r.Height <= 0);
            if (SpeedMax < SpeedMin) SpeedMax = SpeedMin;
            if (LifeMin < 0f) LifeMin = 0f;
            if (LifeMax < LifeMin) LifeMax = LifeMin;
            if (StartSizeMax < StartSizeMin) StartSizeMax = StartSizeMin;
            if (EndSizeMax < EndSizeMin) EndSizeMax = EndSizeMin;
            if (StartSizeMin < 0f) StartSizeMin = 0f;
            if (EndSizeMin < 0f) EndSizeMin = 0f;
            if (Radius < 0f) Radius = 0f;
            if (SpreadDeg < 0f) SpreadDeg = 0f;
            else if (SpreadDeg > 360f) SpreadDeg = 360f;
            if (RingInnerRatio < 0f) RingInnerRatio = 0f;
            else if (RingInnerRatio > 1f) RingInnerRatio = 1f;
            if (Damping < 0f) Damping = 0f;
            else if (Damping > 1f) Damping = 1f;
        }
    }
}
