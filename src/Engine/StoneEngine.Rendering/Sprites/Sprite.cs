using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Rendering.Lighting.Shadows;
using System;

namespace StoneEngine.Rendering.Sprites
{
    public enum SpriteSizeMode
    {
        /// <summary>
        /// 忽略 Size 属性，使用原有绘制逻辑（由 Scale 和纹理原始尺寸决定）。
        /// </summary>
        None,
        /// <summary>
        /// Size 为绝对像素宽高。
        /// </summary>
        Absolute,
        /// <summary>
        /// Size 为相对于纹理原始尺寸的倍数。例如 Size=(2,1) 表示宽度2倍、高度1倍。
        /// </summary>
        RelativeToOriginal,
        /// <summary>
        /// Size 为相对于 SourceRectangle 尺寸的倍数（若 SourceRectangle 为 null 则等同于 RelativeToOriginal）。
        /// </summary>
        RelativeToSource
    }

    public enum PivotPreset
    {
        Custom,
        TopLeft,
        TopCenter,
        TopRight,
        MiddleLeft,
        Center,
        MiddleRight,
        BottomLeft,
        BottomCenter,
        BottomRight
    }

    /// <summary>
    /// Sprite 纹理过滤模式。
    /// <para><see cref="Inherit"/> = 跟随 <see cref="SpriteRenderConfiguration.DefaultSamplerState"/>（默认 PointClamp，保持像素风）；
    /// <see cref="Linear"/> 使用双线性过滤，适合几何图形等需要平滑放大的素材。</para>
    /// </summary>
    public enum SpriteTextureFilter
    {
        /// <summary>跟随引擎默认采样器（默认最近邻，像素风）。</summary>
        Inherit,
        /// <summary>强制最近邻采样（像素风）。</summary>
        Point,
        /// <summary>双线性平滑采样（几何/矢量感素材放大时更平滑）。</summary>
        Linear
    }

    [UniqueComponent]
    public class Sprite : RenderableComponent<SpriteRenderer>, IInitializable, IUsableContent, ISpriteRenderable, INormalBakeable, IEmissiveBakeable, IShadowCaster
    {
        // ==================== 静态预设纹理 & 工厂（仿 RenderLayer 风格）====================
        //
        // 设计原则：
        //   1) Texture2D 是可以安全共享的资源，通过静态字段惰性创建（只创建一次）；
        //   2) Sprite 是 [UniqueComponent]，每个 Node 必须挂载独立实例，所以静态"快捷属性"
        //      每次返回一个新 Sprite 实例（模式同 DateTime.Now），纹理复用预设；
        //   3) 所有形状只提供"白色遮罩"纹理，颜色通过 Sprite.Color 着色（SubmitRenderCall
        //      已乘以 Color），这样一张白纹理可以表达任意颜色，无需为每种颜色生成纹理；
        //   4) 矩形/正方形：1×1 纯白像素 + Absolute SizeMode 拉伸即可；
        //      圆/椭圆：256×256 抗锯齿白圆，缩放即可得到不同尺寸的圆/椭圆；
        //      线条/圆角矩形等扩展可在后续继续添加到 PresetTextures 区域。

        private const int CircleTextureSize = 256; // 预设圆纹理分辨率（越大缩放越平滑）

        private static GraphicsDevice _sharedGraphicsDevice;
        private static Texture2D _pixel;
        private static Texture2D _circle;

        /// <summary>
        /// 绘制诊断开关（默认关，<b>关闭时零开销</b>）：设环境变量 <c>STONE_SPRITE_DEBUG=1</c> 打开。
        /// 打开后每次"唯一绘制状态"会在 <c>DebugLog.Debug</c> 打一行真实绘制参数
        /// （纹理/尺寸模式/世界缩放/轴心/origin/源矩形/世界位置/着色器 + 当前渲染目标/视口），
        /// 排障"缩放不生效 / 位置偏移 / 被裁"用。
        /// </summary>
        /// <remarks>默认关；需要时设环境变量 <c>STONE_SPRITE_DEBUG=1</c>（或运行时置 true）打开。</remarks>
        public static bool DebugDrawDiagnostics =
            Environment.GetEnvironmentVariable("STONE_SPRITE_DEBUG") == "1";

        /// <summary>诊断去重键（按绘制状态去重，避免每帧刷屏）。</summary>
        private static readonly HashSet<string> _dbgLogged = new(StringComparer.Ordinal);

        /// <summary>
        /// 静态构造函数：在第一次访问 Sprite 类的任何静态成员时执行一次。
        /// 实际的 GPU 纹理资源（Texture2D）需要 GraphicsDevice，因此会延迟到第一次
        /// 通过 EnsurePresetTextures() 访问时才创建。
        /// </summary>
        static Sprite()
        {
            // 仅做静态字段的零初始化说明；纹理本身在 EnsurePresetTextures 中懒创建。
        }

        /// <summary>
        /// 在第一个 Sprite 实例初始化时捕获共享 GraphicsDevice，并按需创建预设纹理。
        /// 多次调用是安全的（只会真正创建一次）。
        /// </summary>
        private static void EnsurePresetTextures(GraphicsDevice gd)
        {
            if (gd == null) return;

            // 捕获 GraphicsDevice（后续静态工厂方法无 Scene 上下文时也能用）
            if (_sharedGraphicsDevice == null) _sharedGraphicsDevice = gd;

            // ---- 1×1 纯白像素 ----
            if (_pixel == null || _pixel.IsDisposed)
            {
                _pixel = new Texture2D(gd, 1, 1);
                _pixel.SetData(new[] { Color.White });
                _pixel.Name = "Sprite.Preset.WhitePixel";
            }

            // ---- 128×128 抗锯齿白圆 ----
            if (_circle == null || _circle.IsDisposed)
            {
                int size = CircleTextureSize;
                float radius = size * 0.5f;
                float edgeSoftness = 3f; // 边缘软过渡像素数（抗锯齿，源纹素单位）
                var data = new Color[size * size];
                for (int y = 0; y < size; y++)
                {
                    for (int x = 0; x < size; x++)
                    {
                        float dx = (x + 0.5f) - radius;
                        float dy = (y + 0.5f) - radius;
                        float dist = MathF.Sqrt(dx * dx + dy * dy);
                        // 距离圆心 distance；从 radius-edgeSoftness 到 radius 之间做线性渐变实现抗锯齿
                        float alpha = MathHelper.Clamp((radius - dist) / edgeSoftness, 0f, 1f);
                        byte a = (byte)(alpha * 255f);
                        data[y * size + x] = new Color((byte)255, (byte)255, (byte)255, a);
                    }
                }
                _circle = new Texture2D(gd, size, size);
                _circle.SetData(data);
                _circle.Name = "Sprite.Preset.WhiteCircle";
            }
        }

        /// <summary>1×1 纯白色像素纹理（共享）。用于绘制纯色矩形、线条、点。</summary>
        public static Texture2D GetPixel()
        {
            EnsurePresetTextures(_sharedGraphicsDevice);
            return _pixel;
        }

        /// <summary>128×128 带抗锯齿边缘的白色圆形纹理（共享）。缩放后可表现任意半径的圆/椭圆。</summary>
        private static Texture2D CircleTexture
        {
            get
            {
                EnsurePresetTextures(_sharedGraphicsDevice);
                return _circle;
            }
        }

        // ---- 静态工厂方法：带尺寸/颜色参数，返回配置好的新 Sprite 实例 ----

        /// <summary>创建一个纯色矩形 Sprite（白像素 + Absolute SizeMode）。</summary>
        /// <param name="width">宽度（像素）</param>
        /// <param name="height">高度（像素）</param>
        /// <param name="color">填充颜色</param>
        public static Sprite CreateSolid(int width, int height, Color color)
        {
            var sprite = new Sprite
            {
                Color = color,
                SizeMode = SpriteSizeMode.Absolute,
                Size = new Size2(width, height),
                Pivot = new Vector2(0.5f, 0.5f),
                _presetKind = PresetTextureKind.Pixel,
            };
            return sprite;
        }

        /// <summary>创建一个纯色正方形 Sprite。</summary>
        public static Sprite CreateSquare(int size, Color color)
            => CreateSolid(size, size, color);

        /// <summary>
        /// 创建一个圆形 Sprite（白圆纹理 + Absolute SizeMode 缩放到指定直径）。
        /// </summary>
        /// <param name="radius">半径（像素）</param>
        /// <param name="color">填充颜色</param>
        public static Sprite CreateCircle(float radius, Color color)
        {
            int diameter = (int)MathF.Ceiling(radius * 2f);
            var sprite = new Sprite
            {
                Color = color,
                SizeMode = SpriteSizeMode.Absolute,
                Size = new Size2(diameter, diameter),
                Pivot = new Vector2(0.5f, 0.5f),
                _presetKind = PresetTextureKind.Circle,
            };
            return sprite;
        }

        /// <summary>
        /// 创建一个椭圆 Sprite（白圆纹理 + 非均匀 Absolute Size 拉伸）。
        /// </summary>
        /// <param name="radiusX">X 方向半轴（像素）</param>
        /// <param name="radiusY">Y 方向半轴（像素）</param>
        /// <param name="color">填充颜色</param>
        public static Sprite CreateEllipse(float radiusX, float radiusY, Color color)
        {
            int w = (int)MathF.Ceiling(radiusX * 2f);
            int h = (int)MathF.Ceiling(radiusY * 2f);
            var sprite = new Sprite
            {
                Color = color,
                SizeMode = SpriteSizeMode.Absolute,
                Size = new Size2(w, h),
                Pivot = new Vector2(0.5f, 0.5f),
                _presetKind = PresetTextureKind.Circle,
            };
            return sprite;
        }

        /// <summary>
        /// 创建一条线段 Sprite（白像素 + Absolute SizeMode）。厚度为 thickness 像素，长度为 length 像素。
        /// 锚点默认在左端中心，方便按起点摆放。
        /// </summary>
        public static Sprite CreateLine(float length, float thickness, Color color)
        {
            var sprite = new Sprite
            {
                Color = color,
                SizeMode = SpriteSizeMode.Absolute,
                Size = new Size2((int)length, (int)thickness),
                Pivot = new Vector2(0f, 0.5f),
                _presetKind = PresetTextureKind.Pixel,
            };
            return sprite;
        }

        /// <summary>
        /// 创建一个棋盘格 Sprite。
        /// - 纹理尺寸与 Sprite 尺寸一致，在 Initialize（挂载到 Node 且 GraphicsDevice 就绪）时程序化生成专属 Texture2D；
        /// - 锚点默认 Center，方便对齐中心；
        /// - 不共享预设纹理：每个 CreateCheckerboard 返回的 Sprite 都拥有自己的 Texture2D，
        ///   保证不同 tile/color 组合互不干扰。
        /// </summary>
        /// <param name="width">总宽度（像素）</param>
        /// <param name="height">总高度（像素）</param>
        /// <param name="tileSize">每个方块的边长（像素）。默认 64px</param>
        /// <param name="lightColor">浅色格（偶数 i+j）</param>
        /// <param name="darkColor">深色格（奇数 i+j）</param>
        public static Sprite CreateCheckerboard(int width, int height,
            int tileSize = 64, Color? lightColor = null, Color? darkColor = null)
        {
            if (width <= 0) width = 1;
            if (height <= 0) height = 1;
            if (tileSize <= 0) tileSize = 1;
            var light = lightColor ?? new Color(230, 230, 230);
            var dark = darkColor ?? new Color(180, 180, 190);

            var sprite = new Sprite
            {
                Color = Color.White,
                SizeMode = SpriteSizeMode.Absolute,
                Size = new Size2(width, height),
                Pivot = new Vector2(0.5f, 0.5f),
                _presetKind = PresetTextureKind.Checkerboard,
                _pendingCheckerboard = new CheckerboardDescriptor(tileSize, light, dark),
            };
            return sprite;
        }

        /// <summary>
        /// 内部方法：在 Sprite 第一次被 Initialize（即挂载到 Node 且引擎已启动）时，
        /// 向静态预设纹理系统提供 GraphicsDevice。若预设纹理尚未创建，此时创建。
        /// </summary>
        private void BootstrapPresetTexturesFromScene()
        {
            var gd = MountNode?.OwnerScene?.Game?.GraphicsDevice;
            if (gd == null) return;
            EnsurePresetTextures(gd);
        }

        // ==================== 实例成员 ====================

        private enum PresetTextureKind { None, Pixel, Circle, Checkerboard }

        private Texture2D _texture;
        private Tex2DMaterial _material;
        // 尺寸槽（按 SizeMode 独立记录，None 不参与）：Absolute=显式像素，Relative*=相对倍数
        private SpriteSizeMode _sizeMode;
        private Size2? _sizeAbsolute;
        private Size2? _sizeOriginal;
        private Size2? _sizeSource;
        private float _opacity;
        private PivotPreset _anchor = PivotPreset.Center;
        private PresetTextureKind _presetKind = PresetTextureKind.None;

        // 仅用于 CreateCheckerboard：在 Initialize 时懒生成专属纹理
        private CheckerboardDescriptor _pendingCheckerboard;

        private readonly struct CheckerboardDescriptor
        {
            public readonly int TileSize;
            public readonly Color LightColor;
            public readonly Color DarkColor;
            public CheckerboardDescriptor(int tileSize, Color light, Color dark)
            {
                TileSize = tileSize; LightColor = light; DarkColor = dark;
            }
        }

        protected Rectangle? DestinationRectangle = null;

        /// <summary>
        /// 实例构造函数：设置所有字段的默认值。
        /// 与 Initialize() 分离是关键：构造函数只在 new 时执行一次，这样通过静态工厂方法
        /// （CreateSolid / CreateCircle / CreateEllipse 等）预设的属性不会被 Initialize() 覆盖。
        /// </summary>
        public Sprite()
        {
            Layer = RenderLayer.Default;
            Order = 0;
            Depth = 0.0f;
            Color = Color.White;
            SourceRectangle = null;
            SpriteEffects = SpriteEffects.None;
            Scale = Vector2.One;
            Opacity = 1f;
            SizeMode = SpriteSizeMode.None;
            RenderConfiguration = new SpriteRenderConfiguration()
            {
                SortMode = SpriteSortMode.Immediate,
                BlendState = BlendState.AlphaBlend,
                // 留空 = 跟随 SpriteRenderConfiguration.DefaultSamplerState；
                // TextureFilter=Linear/Point 由属性 setter 显式覆盖，Inherit 继续响应全局默认采样器变化。
                SamplerState = null
            };
            Anchor = PivotPreset.Center;
            Visible = true;
            EnsureSizeDefaults(); // 构造即填默认：像素=纹理尺寸（若有）、相对=1
        }

        /// <summary>
        /// 显式赋值自定义纹理。覆盖预设纹理（preset）标记；调用方负责纹理生命周期
        /// （推荐经由 IResourceManager 注册/加载，配合引用计数释放）。
        /// </summary>
        public Texture2D Texture
        {
            get { return _texture; }
            set
            {
                _texture = value;
                _presetKind = PresetTextureKind.None;   // 用户显式纹理不再走预设逻辑
                EnsureSizeDefaults();  // 纹理（重新）就绪：Absolute 槽跟随纹理尺寸（仅未手设时），相对槽保持 1
            }
        }

        /// <summary>
        /// 纹理资源名（编辑器场景资产序列化用）。编辑器把工程 <c>Content/</c> 中的资产注册到
        /// <see cref="StoneEngine.Core.IResourceManager"/> 后，按名解析 <see cref="Texture"/>；
        /// 运行时加载（SceneAssetScene）也会按此名解析（缺失则只告警、不抛异常）。
        /// </summary>
        [SceneProperty(Category = "Rendering", Label = "纹理", AssetType = ScenePropertyAssetType.Texture)]
        public string? TextureName { get; set; }

        // ===== 九宫格（Sliced / 9-patch）=====
        // 四边宽用"源纹理像素"度量：四角按原像素绘制、四边单轴拉伸、中央按 NineSliceCenter 填充。
        // 四项全 0 = 关闭（走普通 Draw，零开销）。渲染实现与 GUI 背景共用 NineSliceDrawer。

        /// <summary>九宫格左边宽（<b>源纹理像素</b>）。四项全 0 = 关闭。</summary>
        [SceneProperty(Category = "九宫格", Label = "左边（像素）", Min = 0, Max = 1024, Step = 1, Order = 20,
            HoverTip = "四角原像素、四边单轴拉伸；四项全 0 = 关闭。需要「尺寸模式」有明确目标尺寸才会生效。")]
        public int NineSliceLeft { get; set; }

        /// <summary>九宫格上边宽（源纹理像素）。</summary>
        [SceneProperty(Category = "九宫格", Label = "上边（像素）", Min = 0, Max = 1024, Step = 1, Order = 21)]
        public int NineSliceTop { get; set; }

        /// <summary>九宫格右边宽（源纹理像素）。</summary>
        [SceneProperty(Category = "九宫格", Label = "右边（像素）", Min = 0, Max = 1024, Step = 1, Order = 22)]
        public int NineSliceRight { get; set; }

        /// <summary>九宫格下边宽（源纹理像素）。</summary>
        [SceneProperty(Category = "九宫格", Label = "下边（像素）", Min = 0, Max = 1024, Step = 1, Order = 23)]
        public int NineSliceBottom { get; set; }

        /// <summary>九宫格中央填充方式（拉伸 / 平铺 / 中空）。</summary>
        [SceneProperty(Category = "九宫格", Label = "中央填充", Order = 24,
            HoverTip = "拉伸 = 中央随尺寸缩放；平铺 = 按原像素重复（上限 64 块，超了自动改拉伸）；中空 = 只画四角四边。")]
        public NineSliceCenterMode NineSliceCenter { get; set; } = NineSliceCenterMode.Stretch;

        /// <summary>四个边宽合成的边界（渲染器与测试共用，避免各处各拼一次）。</summary>
        public NineSliceBorder GetNineSliceBorder()
            => new(NineSliceLeft, NineSliceTop, NineSliceRight, NineSliceBottom);

        /// <summary>
        /// 把"轴心点在 (rect.X, rect.Y)"的矩形换算成"左上角"矩形（九宫格/手工分批绘制用）。
        /// <para>
        /// 与 <c>SpriteBatch.Draw(texture, Rectangle, ...)</c> 的锚点语义一致：目标矩形按 <paramref name="pivot"/>
        /// 向左上偏移，因此换九宫格绘制不会让图片跳位。抽成纯函数是为了能脱离 GPU 断言（见 ConsoleVerify）。
        /// </para>
        /// </summary>
        /// <param name="rect">轴心点定位的矩形（X/Y = 轴心点）。</param>
        /// <param name="pivot">轴心（0..1，通常等于 <c>Pivot</c>）。</param>
        /// <returns>左上角定位的矩形（尺寸不变）。</returns>
        public static Rectangle ToTopLeftDestination(Rectangle rect, Vector2 pivot)
            => new(rect.X - (int)MathF.Round(rect.Width * pivot.X),
                   rect.Y - (int)MathF.Round(rect.Height * pivot.Y),
                   rect.Width, rect.Height);

        [SceneProperty(Category = "Rendering", Label = "颜色")]
        public Color Color { get; set; }

        [SceneProperty(Category = "Rendering", Label = "不透明度", Min = 0, Max = 1, Step = 0.05)]
        public float Opacity
        {
            get { return _opacity; }
            set
            {
                if(value < 0f)
                {
                    throw new ArgumentException($"Invalid argument value '{value}': The opacity value must be within the range of (0, 1).");
                }
                _opacity = value;
            }
        }

        private SpriteTextureFilter _textureFilter = SpriteTextureFilter.Inherit;

        /// <summary>
        /// 纹理过滤：<see cref="SpriteTextureFilter.Inherit"/> 跟随引擎默认采样器，
        /// <see cref="SpriteTextureFilter.Point"/> 强制最近邻，<see cref="SpriteTextureFilter.Linear"/> 双线性平滑。
        /// <para>几何节点预设使用 Linear；普通 Sprite 默认 Inherit，不影响像素风素材。</para>
        /// </summary>
        [SceneProperty(Category = "Rendering", Label = "纹理过滤", Order = 26,
            HoverTip = "Inherit = 引擎默认采样器（默认最近邻，像素风）；Point = 强制最近邻；Linear = 双线性平滑（几何图形放大推荐）。")]
        public SpriteTextureFilter TextureFilter
        {
            get => _textureFilter;
            set
            {
                _textureFilter = value;
                SpriteRenderConfiguration cfg = RenderConfiguration;
                cfg.SamplerState = value switch
                {
                    SpriteTextureFilter.Point => SamplerState.PointClamp,
                    SpriteTextureFilter.Linear => SamplerState.LinearClamp,
                    _ => null
                };
                RenderConfiguration = cfg;
            }
        }

        [SceneProperty(Category = "Rendering", Label = "源矩形")]
        public Rectangle? SourceRectangle { get; set; }

        [SceneProperty(Category = "Rendering", Label = "翻转")]
        public SpriteEffects SpriteEffects { get; set; }

        /// <summary>
        /// 当前尺寸模式对应的尺寸（视图，不参与序列化）。None 返回纹理原始尺寸；
        /// 其余按当前模式读写对应的独立槽。编辑用下三个 [SceneProperty] 槽属性。
        /// </summary>
        public Size2? Size
        {
            get
            {
                if (SizeMode == SpriteSizeMode.None)
                {
                    return _texture != null ? new Size2(_texture.Width, _texture.Height) : null;
                }
                return CurrentSizeSlot;
            }
            set
            {
                switch (SizeMode)
                {
                    case SpriteSizeMode.Absolute: _sizeAbsolute = value; break;
                    case SpriteSizeMode.RelativeToOriginal: _sizeOriginal = value; break;
                    case SpriteSizeMode.RelativeToSource: _sizeSource = value; break;
                }
            }
        }

        /// <summary>当前 SizeMode 对应的尺寸槽（Relative* 未设时返回默认 1）。</summary>
        private Size2? CurrentSizeSlot => SizeMode switch
        {
            SpriteSizeMode.Absolute => _sizeAbsolute,
            SpriteSizeMode.RelativeToOriginal => _sizeOriginal ?? new Size2(1, 1),
            SpriteSizeMode.RelativeToSource => _sizeSource ?? new Size2(1, 1),
            _ => null,
        };

        /// <summary>
        /// 初始化默认值：像素槽（Absolute）在纹理就绪且未手设时 = 纹理原始尺寸；
        /// 相对槽（RelativeToOriginal/RelativeToSource）默认 1。幂等：已设值不覆盖。
        /// 构造 / 纹理赋值 / OnEnable 三处调用，保证"初始化即有默认值"，不依赖模式切换。
        /// </summary>
        private void EnsureSizeDefaults()
        {
            if (_texture != null && _sizeAbsolute == null)
                _sizeAbsolute = new Size2(_texture.Width, _texture.Height);
            _sizeOriginal ??= new Size2(1, 1);
            _sizeSource ??= new Size2(1, 1);
        }

        [SceneProperty(Category = "Rendering", Label = "尺寸(像素)", EnabledWhen = "SizeMode == Absolute")]
        public Size2? SizeAbsolute
        {
            get => _sizeAbsolute;
            set => _sizeAbsolute = value;
        }

        [SceneProperty(Category = "Rendering", Label = "尺寸(相对原图)", EnabledWhen = "SizeMode == RelativeToOriginal")]
        public Size2? SizeRelativeOriginal
        {
            get => _sizeOriginal;
            set => _sizeOriginal = value;
        }

        [SceneProperty(Category = "Rendering", Label = "尺寸(相对源)", EnabledWhen = "SizeMode == RelativeToSource")]
        public Size2? SizeRelativeSource
        {
            get => _sizeSource;
            set => _sizeSource = value;
        }

        public int Width 
        { 
            get 
            {
                return SizeMode switch
                {
                    SpriteSizeMode.Absolute => Size?.Width ?? 0,
                    SpriteSizeMode.RelativeToOriginal => Texture?.Width * Size?.Width ?? 0,
                    SpriteSizeMode.RelativeToSource => SourceRectangle?.Width * Size?.Width ?? Texture?.Width * Size?.Width ?? 0,
                    _ or SpriteSizeMode.None => Texture?.Width ?? 0
                };
            }
        }

        public int Height 
        { 
            get 
            { 
                return SizeMode switch
                {
                    SpriteSizeMode.Absolute => Size?.Height ?? 0,
                    SpriteSizeMode.RelativeToOriginal => Texture?.Height * Size?.Height ?? 0,
                    SpriteSizeMode.RelativeToSource => SourceRectangle?.Height * Size?.Height ?? Texture?.Width * Size?.Height ?? 0,
                    _ or SpriteSizeMode.None => Texture?.Height ?? 0
                };
            }
        }

        public Size2 SourceSize
        {
            get
            {
                if (_texture == null) return Size2.Zero;
                if (SourceRectangle.HasValue)
                {
                    return new Size2(SourceRectangle.Value.Width, SourceRectangle.Value.Height);
                }
                return new Size2(_texture.Width, _texture.Height);
            }
        }

        /// <summary>
        /// 当前<b>逻辑绘制尺寸</b>（像素；未乘节点/组件缩放）。
        /// <para>
        /// 与 <see cref="SourceSize"/> 的区别：Absolute / Relative 模式按最终绘制尺寸（Width/Height）算，
        /// 不受高分辨率贴图原始尺寸影响；None 模式仍按源矩形/纹理尺寸。
        /// 编辑器的选中框与拾取必须用这个（旧实现用 SourceSize，高分辨率几何贴图会把框放大 8 倍）。
        /// </para>
        /// </summary>
        public Size2 LocalDrawSize => SizeMode == SpriteSizeMode.None
            ? SourceSize
            : new Size2(Width, Height);

        /// <summary>
        /// 尺寸模式。
        /// <para>★ 切换模式会顺带给对应尺寸槽填默认值（相对模式默认 1）——
        /// 所以声明同步三个槽，否则切完模式检查器里槽位还显示旧值（文档滞后）。</para>
        /// </summary>
        [SceneProperty(Category = "Rendering", Label = "尺寸模式",
            SyncProperties = new[] { nameof(SizeAbsolute), nameof(SizeRelativeOriginal), nameof(SizeRelativeSource) })]
        public SpriteSizeMode SizeMode
        {
            get => _sizeMode;
            set
            {
                if (_sizeMode == value) return;
                _sizeMode = value;
                // 首次切到相对模式时给对应槽提供默认 1（相对倍数语义），后续切走再切回保留各自值
                if (value == SpriteSizeMode.RelativeToOriginal && _sizeOriginal == null)
                    _sizeOriginal = new Size2(1, 1);
                else if (value == SpriteSizeMode.RelativeToSource && _sizeSource == null)
                    _sizeSource = new Size2(1, 1);
            }
        }

        [SceneProperty(Category = "Rendering", Label = "偏移")]
        public Vector2 Position { get; set; }

        public Vector2 WorldPosition { get { return MountNode.Transform.GetWorldPosition2D() + Position; } }

        [SceneProperty(Category = "Rendering", Label = "旋转")]
        public float Rotation { get; set; }

        public float WorldRotation { get { return MountNode.Transform.GetWorldRotation2D() + Rotation; } }

        [SceneProperty(Category = "Rendering", Label = "缩放")]
        public Vector2 Scale { get; set; }

        public Vector2 WorldScale { get { return MountNode.Transform.GetWorldScale2D() * Scale; } }

        public Vector2 Origin
        {
            get
            {     
                var size = SourceSize;
                return new Vector2(Pivot.X * size.Width, Pivot.Y * size.Height);
            }
        }

        [SceneProperty(Category = "Rendering", Label = "轴心", EnabledWhen = "Anchor == Custom",
            SyncProperties = new[] { nameof(Anchor) })]
        public Vector2 Pivot { get; set; }

        [SceneProperty(Category = "Rendering", Label = "锚点", SyncProperties = new[] { nameof(Pivot) })]
        public PivotPreset Anchor
        {
            get
            {
                // 反推锚点预设：与 GetPivotFromPreset 必须严格互逆（同一套"内容方向"语义）。
                // 检查当前的 Pivot 向量是否与某个预设值匹配（考虑浮点数精度容差）
                float x = Pivot.X;
                float y = Pivot.Y;

                if (Math.Abs(x - 1.0f) < 0.001f && Math.Abs(y - 1.0f) < 0.001f) return PivotPreset.TopLeft;
                if (Math.Abs(x - 0.5f) < 0.001f && Math.Abs(y - 1.0f) < 0.001f) return PivotPreset.TopCenter;
                if (Math.Abs(x - 0.0f) < 0.001f && Math.Abs(y - 1.0f) < 0.001f) return PivotPreset.TopRight;

                if (Math.Abs(x - 1.0f) < 0.001f && Math.Abs(y - 0.5f) < 0.001f) return PivotPreset.MiddleLeft;
                if (Math.Abs(x - 0.5f) < 0.001f && Math.Abs(y - 0.5f) < 0.001f) return PivotPreset.Center;
                if (Math.Abs(x - 0.0f) < 0.001f && Math.Abs(y - 0.5f) < 0.001f) return PivotPreset.MiddleRight;

                if (Math.Abs(x - 1.0f) < 0.001f && Math.Abs(y - 0.0f) < 0.001f) return PivotPreset.BottomLeft;
                if (Math.Abs(x - 0.5f) < 0.001f && Math.Abs(y - 0.0f) < 0.001f) return PivotPreset.BottomCenter;
                if (Math.Abs(x - 0.0f) < 0.001f && Math.Abs(y - 0.0f) < 0.001f) return PivotPreset.BottomRight;

                // 不匹配任何预设 → Custom
                return PivotPreset.Custom;
            }
            set
            {
                _anchor = value;
                if (value != PivotPreset.Custom)
                {
                    // 当设置为预设值时，自动更新底层的 Pivot 向量
                    Pivot = GetPivotFromPreset(value);
                }
                // 如果设置为 Custom，则保留当前的 Pivot 值不变
            }
        }

        public SpriteRenderConfiguration RenderConfiguration { get; set; }

        /// <summary>
        /// 材质（可选）。若设置，优先使用 Material.MainTexture（当不为 null 时）
        /// 作为绘制纹理，并将 Material.NormalMap 自动提交到 <see cref="NormalBakeRegistry"/>
        /// 参与屏幕空间法线 RT 烘焙。
        /// </summary>
        public Tex2DMaterial Material
        {
            get => _material;
            set
            {
                // 法线贴图变更：无需刷新注册表（注册表只拿 Sprite 实例，NormalMap 在绘制时再读）
                _material = value;
            }
        }

        // ==================== 材质纹理槽（内联在 Sprite 上，按资源名引用）====================
        //
        // 设计：Tex2DMaterial 的纹理槽本身是 Texture2D（GPU 资源），不能直接进检查器 ——
        // 所以这里内联一组「资源名」属性，走与 TextureName 完全相同的通道（编辑器下拉 + 场景构建后按名绑定）。
        // 未来要提升为「材质资产」时，把这几个名字换成资产引用即可，Sprite 侧 API 不变。

        /// <summary>
        /// 「是否已添加材质」：检查器据此决定是否显示可展开的「材质」子面板（未添加时只给一个「＋ 添加材质」）。
        /// <para>与 <see cref="HasMaterial"/> 的区别：本字段是<b>显式意图</b>，可在什么都没设时先打开面板。</para>
        /// </summary>
        [SceneProperty(Category = "Rendering", Label = "材质")]
        public bool MaterialEnabled { get; set; }

        /// <summary>
        /// 该 Sprite 当前是否"有材质"：显式打开过（<see cref="MaterialEnabled"/>），
        /// 或任一材质引用非空 —— 后者兼容<b>没有该字段的旧场景</b>（旧档里材质字段有值、开关缺省为 false）。
        /// </summary>
        public bool HasMaterial => MaterialEnabled
            || !string.IsNullOrEmpty(MaterialMainTextureName)
            || !string.IsNullOrEmpty(MaterialNormalMapName)
            || !string.IsNullOrEmpty(MaterialEmissiveMapName)
            || !string.IsNullOrEmpty(MaterialShaderName)
            || (_materialParams != null && _materialParams.Count > 0);

        /// <summary>材质主贴图资源名（可选）。空 = 用 <see cref="TextureName"/> 那张。</summary>
        [SceneProperty(Category = "Rendering", Label = "主贴图", AssetType = ScenePropertyAssetType.Texture)]
        public string? MaterialMainTextureName { get; set; }

        /// <summary>材质法线贴图资源名（可选）。绑上即参与屏幕空间法线烘焙。</summary>
        [SceneProperty(Category = "Rendering", Label = "法线贴图", AssetType = ScenePropertyAssetType.Texture)]
        public string? MaterialNormalMapName { get; set; }

        /// <summary>材质自发光贴图资源名（可选）。绑上即参与自发光烘焙。</summary>
        [SceneProperty(Category = "Rendering", Label = "自发光贴图", AssetType = ScenePropertyAssetType.Texture)]
        public string? MaterialEmissiveMapName { get; set; }

        /// <summary>
        /// 材质着色器资源名（工程 <c>Content/Shaders/**/*.fx</c> 的相对路径；空 = 不用自定义着色器）。
        /// <para>检查器列出工程里的 shader <b>源码</b>；运行时由 ShaderLibrary 按名解析同目录编译产物
        /// <c>.mgfxo</c>（产物缺失会显式告警，不静默失效）。</para>
        /// </summary>
        [SceneProperty(Category = "Rendering", Label = "着色器", AssetType = ScenePropertyAssetType.Shader)]
        public string? MaterialShaderName { get; set; }

        /// <summary>材质纹理槽的寻址（供绑定器用；字符串槽位易写错，收敛成枚举）。</summary>
        public enum MaterialTextureSlot
        {
            /// <summary>主贴图（不设时回退 Sprite.Texture）。</summary>
            Main,
            /// <summary>切线空间法线贴图。</summary>
            Normal,
            /// <summary>自发光贴图。</summary>
            Emissive,
        }

        /// <summary>
        /// 按槽位绑定材质纹理（由 <c>SceneTextureBinder</c> 在场景构建后按资源名解析调用）。
        /// <para>传 null 表示该槽置空；不传则不动其它槽。首次写入时惰性创建材质实例。</para>
        /// </summary>
        public void SetMaterialTexture(MaterialTextureSlot slot, Texture2D? texture)
        {
            var material = _material ??= new Tex2DMaterial();
            switch (slot)
            {
                case MaterialTextureSlot.Main: material.MainTexture = texture; break;
                case MaterialTextureSlot.Normal: material.NormalMap = texture; break;
                case MaterialTextureSlot.Emissive: material.EmissiveMap = texture; break;
            }
        }

        /// <summary>
        /// 绑定材质着色器（由 binder 在场景构建后按 <see cref="MaterialShaderName"/> 解析调用）。
        /// 传 null 表示不改变（无自定义着色器时保持 null）。
        /// </summary>
        public void SetMaterialShader(Shader.Shader? shader)
        {
            // ★ 传 null 必须能<b>清空</b>：否则在检查器里把「材质·着色器」改回「（无）」之后，
            //   Material.Effect 仍指着旧 shader，画面继续被它接管（用户实测的"无法返回"）。
            if (_material == null)
            {
                if (shader == null) return;   // 没有材质、也没有要设的 → 无事可做
                _material = new Tex2DMaterial();
            }
            _material.Shader = shader;        // 传 null 会同时清掉 Material.Effect
            if (shader == null) _appliedMaterialParams.Clear();
            ApplyMaterialParams();            // shader 就位后立刻按它的参数表解析参数
        }

        /// <summary>本 Sprite 经 <see cref="MaterialParams"/> 写入过 Effect 的参数名（用于"清除即还原默认"）。</summary>
        private readonly HashSet<string> _appliedMaterialParams = new(StringComparer.Ordinal);

        /// <summary>
        /// 上一轮已应用、本轮不再提供的参数名（= 需要"还原默认"的那些）。<b>纯函数</b>，可自检。
        /// </summary>
        public static IReadOnlyList<string> ClearedParamNames(
            IEnumerable<string>? previouslyApplied, IEnumerable<string>? currentNames)
        {
            var now = new HashSet<string>(StringComparer.Ordinal);
            if (currentNames != null) foreach (var n in currentNames) now.Add(n);
            var gone = new List<string>();
            if (previouslyApplied != null)
                foreach (var n in previouslyApplied)
                    if (!now.Contains(n)) gone.Add(n);
            return gone;
        }

        /// <summary>
        /// 材质着色器参数（<c>name=value</c> 文本，一行一个）。
        /// <para>
        /// ★ 刻意<b>不存类型</b>：类型由 shader 自己决定（<c>EffectParameter</c> 的 ParameterType + 分量数）。
        /// 存类型只会在"改了 shader 之后类型标记过期"时产生失配。
        /// </para>
        /// <para>
        /// 值格式：标量 <c>Brightness=0.5</c>；向量 <c>Tint=1,0.5,0,1</c>。
        /// 未知参数名 / 不支持的类型会<b>跳过并告警</b>，不影响其它参数与渲染。
        /// </para>
        /// </summary>
        [SceneProperty(Category = "Rendering", Label = "参数")]
        public List<string> MaterialParams
        {
            get => _materialParams;
            set
            {
                _materialParams = value ?? new List<string>();
                // 编辑期改参数也立即生效（若 shader 已绑定）；装载期由 SetMaterialShader 后再调一次
                ApplyMaterialParams();
            }
        }
        private List<string> _materialParams = new();

        /// <summary>
        /// 拆分 <c>name=value</c>（按<b>第一个</b> '=' —— 值本身可能含 '='，如字符串参数）。两侧去空白。
        /// </summary>
        public static bool TryParseParamEntry(string? entry, out string name, out string value)
            => TryParseParamEntry(entry, out name, out _, out value);

        /// <summary>
        /// 拆分 <c>name=value</c> 或 <c>name(Type)=value</c>。
        /// <paramref name="declaredType"/> = 可选类型声明（形如 <c>Color</c> / <c>Vector2</c>，无声明为 null）。
        /// <para>"解析"与"写值"完全不变 —— 声明只是给检查器选控件用的细化提示（见 <c>ShaderParamTypeDecl</c>）。</para>
        /// </summary>
        public static bool TryParseParamEntry(string? entry, out string name, out string? declaredType, out string value)
        {
            name = string.Empty;
            declaredType = null;
            value = string.Empty;
            if (string.IsNullOrWhiteSpace(entry)) return false;
            int eq = entry!.IndexOf('=');
            if (eq <= 0) return false;                 // 无 '=' 或名字为空 → 无效
            string left = entry[..eq].Trim();
            value = entry[(eq + 1)..].Trim();

            // 可选类型声明：name(Type)
            int lp = left.IndexOf('(');
            if (lp > 0 && left.EndsWith(")"))
            {
                declaredType = left[(lp + 1)..^1].Trim();
                left = left[..lp].Trim();
            }
            name = left;
            return name.Length > 0;
        }

        /// <summary>组装一条参数条目（<paramref name="declaredType"/> 为空则不带声明括号）。</summary>
        public static string FormatParamEntry(string name, string? declaredType, string value)
            => string.IsNullOrEmpty(declaredType) ? $"{name}={value}" : $"{name}({declaredType})={value}";

        /// <summary>
        /// 文本 → 参数值（<b>纯函数</b>，可自检）。类型完全由 shader 的参数表决定：
        /// <c>Single</c>×1/2/3/4 = float/Vector2/Vector3/Vector4，<c>Int32</c>=int，
        /// <c>Boolean</c>=bool，<c>String</c>=string。不支持的类型返回 null（调用方告警并跳过）。
        /// </summary>
        public static object? ParseParamValue(string? text, EffectParameterType kind, int elementCount)
        {
            if (text == null) return null;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            string[] parts = text.Split(',', StringSplitOptions.TrimEntries);
            try
            {
                switch (kind)
                {
                    case EffectParameterType.Single:
                        return elementCount switch
                        {
                            1 => float.Parse(parts[0], inv),
                            2 => new Vector2(float.Parse(parts[0], inv), float.Parse(parts[1], inv)),
                            3 => new Vector3(float.Parse(parts[0], inv), float.Parse(parts[1], inv),
                                             float.Parse(parts[2], inv)),
                            4 => new Vector4(float.Parse(parts[0], inv), float.Parse(parts[1], inv),
                                             float.Parse(parts[2], inv), float.Parse(parts[3], inv)),
                            _ => null,
                        };
                    case EffectParameterType.Int32: return int.Parse(parts[0], inv);
                    case EffectParameterType.Bool: return bool.Parse(parts[0]);
                    case EffectParameterType.String: return text;
                    default: return null;   // Texture2D 等：暂不支持（应走材质纹理槽）
                }
            }
            catch { return null; }       // 数值非法 / 分量数不足：交给调用方告警，不抛
        }

        /// <summary>
        /// 参数值 → 文本（<c>name=value</c> 里的 value 部分；与 <see cref="ParseParamValue"/> <b>互逆</b>）。
        /// <para>检查器「材质·参数」用它把控件里的新值写回 <see cref="MaterialParams"/>。</para>
        /// <para>用 InvariantCulture + "G9"，保证往返不丢精度、且不受系统区域影响（逗号才是分隔符）。</para>
        /// </summary>
        public static string FormatParamValue(object? value)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            static string F(float v) => v.ToString("G9", System.Globalization.CultureInfo.InvariantCulture);
            return value switch
            {
                null => string.Empty,
                float f => F(f),
                int i => i.ToString(inv),
                bool b => b ? "true" : "false",
                Vector2 v => $"{F(v.X)},{F(v.Y)}",
                Vector3 v => $"{F(v.X)},{F(v.Y)},{F(v.Z)}",
                Vector4 v => $"{F(v.X)},{F(v.Y)},{F(v.Z)},{F(v.W)}",
                string s => s,
                _ => value.ToString() ?? string.Empty,
            };
        }

        /// <summary>
        /// 按 shader 的<b>实际参数表</b>解析并写入材质参数字典
        /// （由 <see cref="MaterialParams"/> 的 setter 与 <see cref="SetMaterialShader"/> 调用）。
        /// </summary>
        public void ApplyMaterialParams()
        {
            if (_material?.Shader == null) return;
            var shader = _material.Shader;
            string effectName = shader.DisplayName;

            // 本轮提供的参数名（用于判定"哪些被清除了"）
            var provided = new List<string>();
            foreach (string e in _materialParams)
                if (TryParseParamEntry(e, out string pn, out _, out _)) provided.Add(pn);

            // ① ★ 被清除的参数必须"还原默认值"，而不是不管 ——
            //    只把它从字典删掉的话，Effect 的 cbuffer 仍保留上次写入的值，
            //    表现为"点了清除，画面纹丝不动"（用户实测）。
            int reverted = 0;
            foreach (string gone in ClearedParamNames(_appliedMaterialParams, provided))
            {
                if (shader.TryGetParameterDefault(gone, out object? def) && def != null)
                    _material.Parameters[gone] = def;      // 写回 shader 声明的初值
                else
                    _material.Parameters.Remove(gone);     // 读不到默认值：至少别留旧值
                _appliedMaterialParams.Remove(gone);
                reverted++;
            }

            // ② 写入 / 更新当前项
            int applied = 0;
            foreach (string entry in _materialParams)
            {
                if (!TryParseParamEntry(entry, out string name, out _, out string text))
                {
                    DebugLog.Warn($"[Sprite] 材质参数项「{entry}」格式非法（应为 name=value），已跳过");
                    continue;
                }

                var param = shader.Effect.Parameters[name];
                if (param == null)
                {
                    DebugLog.Warn($"[Sprite] 材质参数「{name}」不存在于着色器 " +
                                  $"{effectName}（检查 HLSL 参数名，已跳过）");
                    continue;
                }
                // ★ 分量数 = RowCount × ColumnCount（float4 → 1×4），不是 param.Elements.Count ——
                //   后者是「数组元素个数」（非数组参数恒为 0），拿它当分量数会让所有向量参数退化成
                //   「只读第一个分量」，且 4 分量的 Tint 会被误判成分量不足。
                int components = param.RowCount * param.ColumnCount;
                object? value = ParseParamValue(text, param.ParameterType, components);
                if (value == null)
                {
                    DebugLog.Warn($"[Sprite] 材质参数「{name}」解析失败（类型 {param.ParameterType}，" +
                                  $"{components} 分量，值「{text}」，已跳过）");
                    continue;
                }
                _material.Parameters[name] = value;   // 统一由 Material.ApplyParameters() 写进 Effect
                _appliedMaterialParams.Add(name);
                applied++;
            }

            // 正向反馈：应用/还原了几项（用户排障时"没有任何输出"说明这条路径没走到）
            if (applied > 0 || reverted > 0)
                DebugLog.Info($"[Sprite] 材质参数：应用 {applied} 项" +
                              (reverted > 0 ? $"，还原默认 {reverted} 项" : "") +
                              $" → 着色器「{effectName}」");
        }

        /// <summary>INormalBakeable：切线空间法线贴图（来自 Material.NormalMap）。</summary>
        Texture2D INormalBakeable.NormalMap => _material?.NormalMap;

        /// <summary>IEmissiveBakeable：切线空间自发光贴图（来自 Material.EmissiveMap）。</summary>
        Texture2D IEmissiveBakeable.EmissiveMap => _material?.EmissiveMap;

        NormalBakeDrawParams IEmissiveBakeable.GetDrawParams() => GetDrawParams();

        public event SpriteRenderableEventHandler BeforeSubmitRenderCalled;

        public event EventHandler<EventArgs> Initialized;

        protected override void InitializeCore()
        {
            base.InitializeCore(); // 必须调用：Component.Initialize() 会设置 Enabled=true 并触发 OnEnable
            // 默认值已在构造函数中设置，此处不再重复设置，避免覆盖静态工厂方法预设的属性。
            // 1) 捕获 GraphicsDevice 用于静态预设纹理的懒创建（只在第一次有效）。
            BootstrapPresetTexturesFromScene();
            // 2) 如果是通过静态工厂方法（CreateSolid/CreateCircle/...）创建的，此时解析预设纹理。
            //    此时 _sharedGraphicsDevice 已经由 Bootstrap 填充（或之前已填充），可以安全访问静态纹理。
            ResolvePresetTextureIfNeeded();
            OnInitialized(this, EventArgs.Empty);
        }

        /// <summary>若 _presetKind != None 且 _texture 尚未设置，则从静态预设纹理中解析。</summary>
        private void ResolvePresetTextureIfNeeded()
        {
            if (_texture != null) return;
            switch (_presetKind)
            {
                case PresetTextureKind.Pixel:
                    // WhitePixelTexture getter 里会再做一次 EnsurePresetTextures（以防 GD 刚被 Bootstrap 捕获）
                    _texture = GetPixel();
                    break;
                case PresetTextureKind.Circle:
                    _texture = CircleTexture;
                    break;
                case PresetTextureKind.Checkerboard:
                    _texture = BuildCheckerboardTexture(_sharedGraphicsDevice, in _pendingCheckerboard, Size);
                    break;
            }
            // 解析完成后重置标记，避免 SetTexture 等外部操作后被反复覆盖
            _presetKind = PresetTextureKind.None;
            _pendingCheckerboard = default;
        }

        /// <summary>按描述符生成一块专属棋盘纹理。若 GraphicsDevice 不可用或尺寸非法，回退为白像素。</summary>
        private static Texture2D BuildCheckerboardTexture(GraphicsDevice gd, in CheckerboardDescriptor desc, Size2? spriteSize)
        {
            if (gd == null) return null;
            int w = spriteSize?.Width ?? 0;
            int h = spriteSize?.Height ?? 0;
            if (w <= 0 || h <= 0) return null;
            int tile = desc.TileSize;
            if (tile <= 0) tile = 1;

            Color light = desc.LightColor;
            Color dark = desc.DarkColor;

            var data = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                int row = y / tile;
                int rowBase = row & 1; // 0 or 1
                for (int x = 0; x < w; x++)
                {
                    int col = x / tile;
                    bool isLight = ((col & 1) ^ rowBase) == 0;
                    data[y * w + x] = isLight ? light : dark;
                }
            }

            var tex = new Texture2D(gd, w, h, false, SurfaceFormat.Color);
            tex.SetData(data);
            tex.Name = $"Sprite.Checkerboard_{w}x{h}_t{tile}";
            return tex;
        }

        protected override void LoadContentCore() { }

        protected override void UnloadContentCore() { }

        public void ResetSize()
        {
            Size = null;
            SizeMode = SpriteSizeMode.None;
        }

        public void SetTexture(Texture2D texture)
        {
            _texture = texture;
        }

        public Rectangle? GetDestinationRectangle()
        {
            if (DestinationRectangle.HasValue)
            {
                return new Rectangle(DestinationRectangle.Value.X, DestinationRectangle.Value.Y, DestinationRectangle.Value.Width, DestinationRectangle.Value.Height);
            }
            return null;
        }

        public void SetDestinationRectangle(Rectangle? destinationRectangle)
        {
            DestinationRectangle = destinationRectangle;
        }

        public virtual void BeforeSubmitRenderCall(SpriteRenderConfiguration configuration)
        {
            // ====== 应用 Tex2DMaterial（统一老 Effect 路径 / 新 Shader 模块路径）======
            // 注意：RenderConfiguration.Effect 字段已被移除，自定义着色器效果
            // 统一通过 Sprite.Material 暴露；由 SpriteRenderer.Render 从 Material 上
            // 读取 Effect 并调用 Pass.Apply()。
            if (_material != null)
            {
                // 材质<b>参数</b>在这里 Apply（老路径）。
                // ★ 纹理绑定<b>不在这里</b>：原先硬编码 BindTexture2D("MainTex")，只在模板恰好叫 MainTex 时才对；
                //   换成官方名 SpriteTexture 就绑不上（还会刷一条"MainTex 不存在"的告警）。
                //   纹理改在 SubmitRenderCall 里绑 —— 那里有"按实际参数名回退"的逻辑，
                //   而且能保证绑定发生在 Pass.Apply 之前（见该处的注释）。
                _material.ApplyParameters();
            }
            OnBeforeSubmitRenderCalled(this, new SpriteRenderableEventArgs(configuration));
        }

        /// <summary>
        /// 返回绘制参数（dest 矩形 或 pos+scale），与 <see cref="SubmitRenderCall"/>
        /// 使用的 dest/source/origin/rot/effects/depth 完全一致。法线烘焙通过此方法
        /// 保证 NormalRT 像素与 Albedo 像素严格对齐，不会错位。
        /// </summary>
        public NormalBakeDrawParams GetDrawParams()
        {
            var tex = _material?.MainTexture ?? _texture;
            var p = new NormalBakeDrawParams
            {
                SourceRect = SourceRectangle,
                Origin = Origin,
                Rotation = WorldRotation,
                Effects = SpriteEffects,
                Depth = Depth
            };
            if (DestinationRectangle.HasValue)
            {
                p.DestRect = new Rectangle(
                    DestinationRectangle.Value.X,
                    DestinationRectangle.Value.Y,
                    DestinationRectangle.Value.Width,
                    DestinationRectangle.Value.Height);
                return p;
            }
            Rectangle? bounds = GetRenderBounds(tex);
            if (bounds.HasValue)
            {
                p.DestRect = bounds.Value;
                return p;
            }
            p.Pos = WorldPosition;
            p.Scale = WorldScale;
            return p;
        }

        NormalBakeDrawParams INormalBakeable.GetDrawParams() => GetDrawParams();

        public void SubmitRenderCall(SpriteRenderContext context, GameTime gameTime)
        {
            // 优先使用 Material.MainTexture（若设置），否则回退到自身 Texture
            var tex = _material?.MainTexture ?? _texture;
            if (tex == null) return;

            // ── 绘制诊断（默认关，零开销）：设环境变量 STONE_SPRITE_DEBUG=1 打开 ──
            //    排障"精灵画得不对"（缩放不生效 / 位置偏移 / 被裁）时，控制台勾「调试」即可看到每次
            //    唯一状态的真实绘制参数（按状态去重，不刷屏）。
            if (DebugDrawDiagnostics)
            {
                string key = $"{tex.Name}|{SizeMode}|{WorldScale}|{SourceRectangle}|{Pivot}|{Depth}";
                if (_dbgLogged.Count < 200 && _dbgLogged.Add(key))
                {
                    var gd = MountNode?.OwnerScene?.Game?.GraphicsDevice;
                    string rtInfo = "n/a";
                    if (gd != null)
                    {
                        var rts = gd.GetRenderTargets();
                        var rt = rts.Length > 0 ? rts[0].RenderTarget as Texture2D : null;
                        rtInfo = (rt == null ? "backbuffer" : $"{rt.Width}x{rt.Height}")
                                 + $" vp={gd.Viewport.Width}x{gd.Viewport.Height}";
                    }
                    DebugLog.Debug(
                        $"[Sprite] 绘制 tex={tex.Width}x{tex.Height} sizeMode={SizeMode} " +
                        $"worldScale=({WorldScale.X:0.##},{WorldScale.Y:0.##}) pivot=({Pivot.X:0.##},{Pivot.Y:0.##}) " +
                        $"origin=({Origin.X:0.#},{Origin.Y:0.#}) src={(SourceRectangle.HasValue ? SourceRectangle.Value.ToString() : "null")} " +
                        $"pos=({WorldPosition.X:0.#},{WorldPosition.Y:0.#}) depth={Depth:0.##} " +
                        $"shader={_material?.Shader?.DisplayName ?? "-"} | rt={rtInfo}");
                }
            }

            // ── 九宫格模式：四角不缩放、四边单轴拉伸、中央按模式填充（细节见 NineSliceDrawer）──
            if (TrySubmitNineSlice(context, tex)) return;

            // 自定义 Effect 模式下：MonoGame SpriteBatch 不会自动把当前绘制纹理绑定到
            // 自定义命名的 Effect Texture 参数（只会绑定 SpriteBatch 内建 BasicEffect 的
            // Texture 属性）。因此这里必须显式把当前绘制的 Texture2D 赋值到 Effect 的
            // MainTex 参数上，保证 HLSL 中 MainTex.Sample 采样到正确的精灵纹理。
            // 注意：参数名找不到时（例如不同 Effect 命名约定不同），需要静默跳过。
            if (_material != null && _material.HasCustomEffect)
            {
                Effect effect = _material.Effect;
                EffectParameter mp = effect.Parameters["MainTex"];
                if (mp == null) mp = effect.Parameters["Texture"];       // 兼容 BasicEffect 风格
                if (mp == null) mp = effect.Parameters["SpriteTexture"]; // MonoGame 官方模板用的名字
                mp?.SetValue(tex);

                // ★★ 绑定纹理后必须重新 Apply ★★
                // SpriteRenderer 的 Pass.Apply() 发生在本方法<b>之前</b>（BeforeSubmitRenderCall 之后、
                // SubmitRenderCall 之前）—— 不补这一下，刚刚 SetValue 的纹理不会进 GPU，
                // 采样空纹理 ⇒ 整屏黑。这是"无论模板怎么写都黑"的真正原因。
                _material.Shader?.ApplyPass(Shader.ShaderParameterDefaults.DefaultPassIndex);
            }

            if (DestinationRectangle.HasValue)
            {
                context.Draw(tex, DestinationRectangle.Value, SourceRectangle, Color * _opacity, WorldRotation, Origin, SpriteEffects, Depth);
            }
            else
            {
                Rectangle? bounds = GetRenderBounds(tex);
                if (bounds.HasValue)
                {
                    context.Draw(tex, bounds.Value, SourceRectangle, Color * _opacity, WorldRotation, Origin, SpriteEffects, Depth);
                }
                else
                {
                    // 4. 回退到原始逻辑（无目标矩形，使用 Scale 参数）
                    context.Draw(tex, WorldPosition, SourceRectangle, Color * _opacity, WorldRotation, Origin, WorldScale, SpriteEffects, Depth);
                }
            }
        }
        /// <summary>
        /// 九宫格绘制分支：命中则画完返回 true（调用方不再走普通 <c>Draw</c>）。
        /// <para>
        /// <b>位置语义与普通绘制完全一致</b>（同一锚点：<c>Origin = Pivot × 源尺寸</c>，Rectangle 重载按目标缩放偏移），
        /// 只是把"一次拉伸"换成"9 块拼合"，因此换模式不会让图片跳位。
        /// </para>
        /// <para>
        /// <b>不支持的组合一律安静降级</b>（返回 false 交给普通绘制）：旋转、翻转、自定义 Effect。
        /// 旋转要逐块转，翻转会把四角映射错位 —— 这两件事"看起来对但边角会错"，宁可不做。
        /// </para>
        /// </summary>
        /// <param name="context">渲染上下文（提供 SpriteBatch）。</param>
        /// <param name="tex">纹理。</param>
        /// <returns>是否已按九宫格绘制。</returns>
        private bool TrySubmitNineSlice(SpriteRenderContext context, Texture2D tex)
        {
            NineSliceBorder border = GetNineSliceBorder();
            if (border.IsZero) return false;
            if (_material != null && _material.HasCustomEffect) return false;
            if (SpriteEffects != SpriteEffects.None) return false;
            if (Math.Abs(MathHelper.WrapAngle(WorldRotation)) > 0.0001f) return false;

            Rectangle dest;
            if (DestinationRectangle.HasValue) dest = DestinationRectangle.Value;
            else if (GetRenderBounds(tex) is { } bounds) dest = bounds;
            else return false;
            if (dest.Width <= 0 || dest.Height <= 0) return false;

            // 与 SpriteBatch 的 Rectangle 重载同锚点：X/Y 是轴心点，向左上偏移 Pivot×目标尺寸
            dest = ToTopLeftDestination(dest, Pivot);

            // Draw 内部已含降级（目标过小/边框吃满源图/Tile 超限 ⇒ 整图拉伸），这里一律视为"已处理"
            NineSliceDrawer.Draw(context.Batch, tex, dest, border, Color * _opacity,
                NineSliceCenter, SourceRectangle, Depth);
            return true;
        }

        protected internal virtual void OnBeforeSubmitRenderCalled(object sender, SpriteRenderableEventArgs e)
        {
            BeforeSubmitRenderCalled?.Invoke(sender, e);
        }

        protected internal virtual void OnInitialized(object sender, EventArgs e)
        {
            Initialized?.Invoke(sender, e);
        }

        private Rectangle? GetRenderBounds(Texture2D activeTexture)
        {
            if (DestinationRectangle.HasValue)
            {
                return new Rectangle(DestinationRectangle.Value.X, DestinationRectangle.Value.Y, DestinationRectangle.Value.Width, DestinationRectangle.Value.Height);
            }

            if (SizeMode == SpriteSizeMode.None || !Size.HasValue || activeTexture == null)
            {
                return null; // 走 position-based Draw：Pivot 正确对应 WorldPosition，WorldScale 正确生效
            }

            // 获取源区域尺寸
            Size2 sourceSize;
            if (SourceRectangle.HasValue)
            {
                sourceSize = new Size2(SourceRectangle.Value.Width, SourceRectangle.Value.Height);
            }
            else
            {
                sourceSize = new Size2(activeTexture.Width, activeTexture.Height);
            }

            // 根据 SizeMode 计算期望的绘制尺寸（局部坐标，未乘节点缩放）
            Size2 desiredSize;
            switch (SizeMode)
            {
                case SpriteSizeMode.Absolute:
                    desiredSize = Size.Value;
                    break;
                case SpriteSizeMode.RelativeToOriginal:
                    desiredSize = new Size2(
                        (int)(activeTexture.Width * Size.Value.Width),
                        (int)(activeTexture.Height * Size.Value.Height));
                    break;
                case SpriteSizeMode.RelativeToSource:
                    desiredSize = new Size2(
                        (int)(sourceSize.Width * Size.Value.Width),
                        (int)(sourceSize.Height * Size.Value.Height));
                    break;
                default:
                    desiredSize = sourceSize;
                    break;
            }

            // 应用节点的世界缩放（Transform scale × 组件 Scale）
            Vector2 finalScale = WorldScale;
            int finalWidth = (int)(desiredSize.Width * finalScale.X);
            int finalHeight = (int)(desiredSize.Height * finalScale.Y);

            // destRect.X/Y 是 Pivot 点对应的目标位置（SpriteBatch.Draw 的 Rectangle 重载内部会用 Origin 参数自动偏移），
            // 我们不需要手动减去 pivot 偏移 —— Origin 参数会在绘制时正确处理锚点。
            int destX = (int)Math.Round(WorldPosition.X);
            int destY = (int)Math.Round(WorldPosition.Y);

            return new Rectangle(destX, destY, finalWidth, finalHeight);
        }

        /// <summary>
        /// 锚点预设 → 轴心向量。
        /// <para>
        /// ★ 语义与 <see cref="StoneEngine.Rendering.Text.Text.VerticalAlignment"/> <b>对齐</b>：
        /// 描述的是「<b>精灵相对锚点贴在哪个方向</b>」，而不是「锚点位于精灵的哪个角」。
        /// 例：<c>TopLeft</c> = 精灵在锚点的<b>左上方</b> → 锚点对应精灵的<b>右下角</b> → pivot = (1,1)。
        /// </para>
        /// <para>
        /// ⚠ 早先的实现用的是相反约定（TopLeft → (0,0)，即"锚点在精灵左上角"），
        /// 结果选 TopLeft 时精灵朝右下延伸 —— 与 Text 的行为刚好相反，用户报的"坐标轴相反"就是它。
        /// 现统一为"内容方向"语义后，Sprite 与 Text 的锚点含义一致。
        /// </para>
        /// </summary>
        private Vector2 GetPivotFromPreset(PivotPreset preset)
        {
            return preset switch
            {
                PivotPreset.TopLeft => new Vector2(1f, 1f),
                PivotPreset.TopCenter => new Vector2(0.5f, 1f),
                PivotPreset.TopRight => new Vector2(0f, 1f),
                PivotPreset.MiddleLeft => new Vector2(1f, 0.5f),
                PivotPreset.Center => new Vector2(0.5f, 0.5f),
                PivotPreset.MiddleRight => new Vector2(0f, 0.5f),
                PivotPreset.BottomLeft => new Vector2(1f, 0f),
                PivotPreset.BottomCenter => new Vector2(0.5f, 0f),
                PivotPreset.BottomRight => new Vector2(0f, 0f),
                _ => Pivot // Custom：保持当前 Pivot
            };
        }

        // ==================== 阴影投射（动态阴影） ====================

        private bool _castsShadow = false;

        /// <summary>
        /// 是否作为阴影投射体参与 2D 动态阴影（默认 false，选择性加入）。
        /// 为 true 且组件启用时，剪影（由纹理 A 通道决定形状）会被烘焙进屏幕空间遮挡遮罩，
        /// 所有 <see cref="Lighting.ILight2D.CastsShadow"/> 的光源都会被该剪影遮挡。
        /// 运行时切换会立即同步 <see cref="ShadowCasterRegistry"/> 注册状态。
        /// </summary>
        /// <summary>
        /// 是否投射动态阴影（检查器可编辑）。
        /// <para>切换时 setter 会立即同步 <c>ShadowCasterRegistry</c> 的注册状态 ——
        /// 这是运行时副作用、不改其它属性，所以<b>不需要</b> <c>SyncProperties</c>。</para>
        /// </summary>
        [SceneProperty(Category = "Rendering", Label = "投射阴影")]
        public bool CastsShadow
        {
            get { return _castsShadow; }
            set
            {
                if (_castsShadow == value) return;
                _castsShadow = value;
                SyncShadowRegistration();
            }
        }

        /// <summary>用作遮挡剪影的纹理（与 Albedo 绘制同一张；A 通道决定遮挡形状）。</summary>
        public Texture2D OccluderTexture => _material?.MainTexture ?? _texture;

        /// <summary>
        /// 按当前状态（CastsShadow + Enabled + 是否已挂载）同步阴影投射体注册表：
        /// 满足条件注册，否则注销。挂载/启用时机由生命周期钩子调用。
        /// </summary>
        private void SyncShadowRegistration()
        {
            if (_castsShadow && Enabled && MountNode != null)
            {
                ShadowCasterRegistry.Register(this);
            }
            else
            {
                ShadowCasterRegistry.Unregister(this);
            }
        }

        // ==================== 法线/自发光烘焙注册生命周期 ====================
        // 注册时机：OnEnable 或 Mount（取两者后到者），确保 MountNode 已赋值且 Enabled=true。
        // 注销时机：OnDisable 或 Disposing，避免注册表保留僵尸引用。

        public override void Mount(Node node)
        {
            base.Mount(node);
            if (Enabled)
            {
                NormalBakeRegistry.Register(this);
                EmissiveBakeRegistry.Register(this);
                SyncShadowRegistration();
            }
        }

        protected internal override void OnEnable()
        {
            base.OnEnable();
            EnsureSizeDefaults(); // 兜底：预设纹理（Create* 工厂）在此才生成完毕，Absolute 补默认尺寸
            if (MountNode != null)
            {
                NormalBakeRegistry.Register(this);
                EmissiveBakeRegistry.Register(this);
                SyncShadowRegistration();
            }
        }

        protected internal override void OnDisable()
        {
            base.OnDisable();
            NormalBakeRegistry.Unregister(this);
            EmissiveBakeRegistry.Unregister(this);
            ShadowCasterRegistry.Unregister(this);
        }

        protected override void Disposing(bool isDisposing)
        {
            NormalBakeRegistry.Unregister(this);
            EmissiveBakeRegistry.Unregister(this);
            ShadowCasterRegistry.Unregister(this);
            base.Disposing(isDisposing);
        }
    }
}
