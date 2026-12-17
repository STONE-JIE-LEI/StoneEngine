using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Rendering.Targets;
using System;

namespace StoneEngine.Rendering.Canvas
{
    /// <summary>画布坐标模式。</summary>
    public enum CanvasSpaceMode
    {
        /// <summary>世界空间：画布内容随相机变换（受所属图层 ApplyCameraTransform 与活动相机影响）。</summary>
        World,
        /// <summary>屏幕空间：画布内容绘制在虚拟分辨率设计空间，不随相机移动；节点 Transform 仍作为设计空间原点偏移生效。</summary>
        Screen
    }

    /// <summary>
    /// 画布绘制表面：可编程 2D 绘制的<b>内容宿主</b>。<b>它不是组件</b> —— 不可挂载、不进组件注册表、
    /// 不出现在编辑器「添加组件」列表，也不单独持久化；唯一创建入口是 <see cref="CanvasNode"/>。
    /// <para>
    /// <b>绑定关系</b>：一个 <see cref="Canvas"/> 必须且只能绑定一个 <see cref="CanvasNode"/>（构造时注入
    /// <see cref="Owner"/>，此后不可改挂）。节点的 Transform / 图层 / 可见性 / 坐标模式由节点持有，
    /// 画布只负责「画什么」。
    /// </para>
    /// <para>
    /// <b>职责边界</b>（与 <see cref="CanvasNode"/> 的分工）：
    /// <list type="bullet">
    /// <item>本类：绘制命令集合（<see cref="Commands"/>）、回调式绘制（<see cref="Drawing"/>）、
    /// 离屏烘焙（<see cref="Bake"/> / <see cref="BakeToTexture2D"/>）。纯绘制原语，不含生命周期与场景知识。</item>
    /// <item><see cref="CanvasNode"/>：场景身份、生命周期（Initialize/UnloadContent/Dispose）、
    /// 渲染管线参与（<see cref="IRenderable{T}"/>）、可持久化属性（<c>[SceneProperty]</c>）、命令式绘制入口
    /// <see cref="CanvasNode.OnDraw"/>。</item>
    /// </list>
    /// </para>
    /// <para>
    /// 变更传播：改 <see cref="Mode"/> / <see cref="BakeWidth"/> / <see cref="BakeHeight"/> 只影响下一帧的绘制，
    /// 不需要重收集；图层/排序/可见性属于节点侧，由 <see cref="CanvasNode"/> 负责让渲染收集失效。
    /// </para>
    /// </summary>
    /// <summary>
    /// 画布画质档位（<b>向量图元</b>的抗锯齿与细分策略）。
    /// <para>
    /// 锯齿来自三层叠加：采样（全局默认 <c>PointClamp</c>，像素艺术取向）、
    /// 光栅（RT 无 MSAA）、几何（圆/弧固定细分 + 线段是旋转的 1×1 像素）。
    /// 本档位只处理"采样 + 细分"两层（低风险、不动全局管线）；MSAA 属于更高档位，暂不启用。
    /// </para>
    /// </summary>
    public enum CanvasQualityPreset
    {
        /// <summary>低（旧行为）：点采样 + 固定细分。像素风资产用这个。</summary>
        Low = 0,

        /// <summary>
        /// 中（默认）：画布批次改线性采样 + 圆/弧按半径自适应细分。
        /// <para>边缘变平滑；代价是纹理图元会被双线性插值（像素风纹理请切回 Low）。</para>
        /// </summary>
        Medium = 1,

        /// <summary>
        /// 高：在 Medium 基础上**再加 2× 超采样（SSAA）** + 更细的细分上限。
        /// <para>
        /// 为什么 High 需要 SSAA 而不是继续加 MSAA：MSAA 只作用于 GPU 光栅化边缘，
        /// 对"旋转的 1×1 像素线段"和纹理采样无能为力；SSAA 是先在 2 倍分辨率画、再缩回，
        /// 所有来源的锯齿（几何/采样/纹理）一起被平均掉。
        /// </para>
        /// <para>代价：画布覆盖区域的像素填充 ×4、显存 ×4（仅画布局部，不是全屏）。</para>
        /// </summary>
        High = 2,
    }

    public class Canvas : IDisposable
    {
        private CanvasSpaceMode _mode = CanvasSpaceMode.World;
        private CanvasCommandCollection? _commands;
        private int _bakeWidth = 256;
        private int _bakeHeight = 256;
        private RenderTarget2D? _bakeTarget;

        /// <summary>
        /// 构造画布表面并绑定宿主节点。仅由 <see cref="CanvasNode"/> 在构造期调用 ——
        /// 绑定关系一经建立不可更改（画布的坐标语义依赖唯一宿主）。
        /// </summary>
        /// <param name="owner">宿主节点（不可为 null）。</param>
        internal Canvas(CanvasNode owner)
        {
            Owner = owner ?? throw new ArgumentNullException(nameof(owner));
        }

        /// <summary>绑定的宿主节点（唯一，构造后不变）。</summary>
        public CanvasNode Owner { get; }

        /// <summary>
        /// 坐标模式（World/Screen）。真值存放于本类，节点侧 <see cref="CanvasNode.Mode"/> 是同一值的
        /// <c>[SceneProperty]</c> 持久化入口；每帧被渲染器读取，切换无需触发重收集。
        /// </summary>
        public CanvasSpaceMode Mode
        {
            get { return _mode; }
            set { if (_mode == value) return; _mode = value; }   // 等值早退：属性同步写法不产生无谓写入
        }

        /// <summary>烘焙尺寸硬上限（超过即钳制；同时受设备 MaxTextureSize 约束）。</summary>
        public const int MaxBakeSize = 8192;

        /// <summary>没有资产时的兜底背景色（与资产默认色一致）。</summary>
        public static readonly Color DefaultBackgroundColor = new(32, 32, 36, 255);

        /// <summary>画质档位（默认 <see cref="CanvasQualityPreset.Medium"/>）。</summary>
        public CanvasQualityPreset Quality { get; set; } = CanvasQualityPreset.Medium;

        /// <summary>
        /// 本画布批次应使用的采样状态。
        /// <para>
        /// Medium 用 <c>LinearClamp</c>：线段是"旋转的 1×1 像素 quad"，点采样下斜边每个像素非黑即白；
        /// 线性采样会让边缘采样到相邻像素 ⇒ 产生半透明过渡带（即最朴素的 AA）。
        /// Low 保持引擎默认（像素风）。
        /// </para>
        /// </summary>
        public SamplerState EffectiveSampler
            => Quality >= CanvasQualityPreset.Medium
                ? SamplerState.LinearClamp
                : SpriteRenderConfiguration.DefaultSamplerState;

        /// <summary>超采样倍率（High = 2，其余 = 1）。烘焙与视口渲染都按它放大物理分辨率。</summary>
        public int SupersampleScale => Quality == CanvasQualityPreset.High ? 2 : 1;

        /// <summary>
        /// 圆的细分段数：<paramref name="explicitSegments"/> &gt; 0 时尊重用户设置，否则按半径自适应。
        /// <para>半径越大段数越多（<c>r×1.2</c>），钳在 32..192；Low 档固定 32（旧行为）。</para>
        /// </summary>
        public int EffectiveSegments(int explicitSegments, float radius)
            => ComputeSegments(Quality, radius, explicitSegments);

        /// <summary>
        /// 细分段数的<b>唯一真源</b>：圆、椭圆（三角扇）、圆弧、扇形切片全部走这里。
        /// <para>
        /// 为什么必须收敛：之前圆/弧/椭圆各写了一套系数（1.2 配 24..256 / 32..192 / 32..256），
        /// 结果三处曲线在同一个半径下密度不同，而且**Medium 与 High 完全一样**（档位形同虚设）。
        /// </para>
        /// <list type="table">
        /// <item><term>Low</term><description>固定 32（旧行为，像素风）</description></item>
        /// <item><term>Medium</term><description>radius × 1.2，钳 32..192</description></item>
        /// <item><term>High</term><description>radius × 1.6，钳 48..384（配合 2× SSAA，大半径也看不出多边形感）</description></item>
        /// </list>
        /// <para>显式指定（&gt; 0）时一律优先，三档相同 —— 用户手动写的段数不该被档位改写。</para>
        /// </summary>
        public static int ComputeSegments(CanvasQualityPreset quality, float radius, int explicitSegments = 0)
        {
            if (explicitSegments > 0) return Math.Clamp(explicitSegments, 8, 512);

            return quality switch
            {
                CanvasQualityPreset.Low => 32,
                CanvasQualityPreset.High => (int)Math.Clamp(radius * 1.6f, 48f, 384f),
                _ => (int)Math.Clamp(radius * 1.2f, 32f, 192f),
            };
        }

        /// <summary>
        /// <b>空内容时</b>的兜底烘焙宽度（像素）——用户意图值，不会被内容自动改写。
        /// <para>
        /// 有内容时导出的尺寸完全由内容包围盒决定（见 <see cref="ActualBakeSize"/>）：
        /// 默认值只决定"画布还什么都没有"时烤多大，避免新画布导出 0×0。
        /// </para>
        /// <para>
        /// ★ 改 setter 语义：此前 `value &lt;= 0` 直接抛 <see cref="ArgumentOutOfRangeException"/>，
        /// 而检查器写属性时异常被 `ScenePropertyReflection.SetValue` 的 `catch { return false; }` 吞掉，
        /// 脏值已经落进文档、UI 却毫无反馈。现在改为 <see cref="Math.Clamp"/>（1..MaxBakeSize），永不抛。
        /// </para>
        /// </summary>
        public int BakeWidth
        {
            get { return _bakeWidth; }
            set
            {
                int clamped = Math.Clamp(value, 1, MaxBakeSize);
                if (_bakeWidth == clamped) return;
                _bakeWidth = clamped;
            }
        }

        /// <summary>空内容时的兜底烘焙高度（像素）。语义同 <see cref="BakeWidth"/>。</summary>
        public int BakeHeight
        {
            get { return _bakeHeight; }
            set
            {
                int clamped = Math.Clamp(value, 1, MaxBakeSize);
                if (_bakeHeight == clamped) return;
                _bakeHeight = clamped;
            }
        }

        /// <summary>内容外扩内边距（像素，默认 0；让图元贴边时不至于被裁）。</summary>
        public int BakePadding { get; set; }

        /// <summary>烘焙背景色（真值在资产上；无资产时用 <see cref="DefaultBackgroundColor"/>）。</summary>
        public Color BakeBackgroundColor => ShapeAsset?.BackgroundColor ?? DefaultBackgroundColor;

        /// <summary>
        /// 烘焙原点：把内容整体平移 <c>-BakeOrigin</c> 后正好落到贴图左上角。
        /// <para>
        /// <b>紧贴内容</b>（<c>floor(内容左/上) - 内边距</c>），不再"以节点原点为中心做对称扩展"。
        /// 对称扩展会让内容偏离原点的那一侧白留一倍（509×37 的内容导成 511×89），
        /// 用户看到的就是"导出区域永远比内容大一圈"（实测反馈）。
        /// </para>
        /// <para>没有内容时退回"以节点原点为中心"，让代码绘制（`OnDraw`/`Commands`）仍在画面中间。</para>
        /// </summary>
        public Point BakeOrigin
        {
            get
            {
                if (!TryGetContentRect(out RectangleF bounds, out int pad))
                {
                    var size = ActualBakeSize;
                    return new Point(-(size.X / 2), -(size.Y / 2));
                }
                return new Point((int)MathF.Floor(bounds.Left) - pad, (int)MathF.Floor(bounds.Top) - pad);
            }
        }

        /// <summary>
        /// 实际烘焙尺寸 = 内容包围盒（按整数像素外扩）+ 内边距×2，再钳到 <see cref="MaxBakeSize"/>。
        /// <para>
        /// <b>有内容时严格贴合内容</b>：<see cref="BakeWidth"/>/<see cref="BakeHeight"/>
        /// 只在没有内容时兜底（否则小内容会被默认值撑出大片空白）。
        /// </para>
        /// <para>只读派生值：<b>不写回默认值</b> —— 否则内容删掉后默认尺寸再也回不去。</para>
        /// </summary>
        public Point ActualBakeSize
        {
            get
            {
                if (!TryGetContentRect(out RectangleF bounds, out int pad))
                    return new Point(Math.Clamp(_bakeWidth, 1, MaxBakeSize), Math.Clamp(_bakeHeight, 1, MaxBakeSize));

                // 按整数像素外扩：左/上向下取整、右/下向上取整 ⇒ 不会把小数量的小数部分裁掉
                int needW = (int)MathF.Ceiling(bounds.Right) - (int)MathF.Floor(bounds.Left) + pad * 2;
                int needH = (int)MathF.Ceiling(bounds.Bottom) - (int)MathF.Floor(bounds.Top) + pad * 2;
                return new Point(
                    Math.Clamp(needW, 1, MaxBakeSize),
                    Math.Clamp(needH, 1, MaxBakeSize));
            }
        }

        /// <summary>取"有内容"的内容包围盒与有效内边距（空内容返回 false；唯一真源：Origin 与 Size 都走这里）。</summary>
        private bool TryGetContentRect(out RectangleF bounds, out int padding)
        {
            bounds = ShapeAsset?.GetLocalBounds() ?? RectangleF.Empty;
            padding = Math.Max(0, BakePadding);
            return !bounds.IsEmpty;
        }

        /// <summary>保留式绘制命令集合（Retained 模式）：命令坐标一律存画布局部空间。</summary>
        public CanvasCommandCollection Commands
        {
            get { _commands ??= new CanvasCommandCollection(); return _commands; }
        }

        /// <summary>回调式绘制入口：与节点侧 <see cref="CanvasNode.OnDraw"/> 并存（先虚方法后事件，取并集）。</summary>
        public event Action<Canvas, CanvasDrawContext, GameTime>? Drawing;

        /// <summary>
        /// 绑定的矢量内容资产（由 <c>SceneCanvasBinder</c> 注入；null = 只有代码绘制）。
        /// <para>资产实例由节点持有，编辑器会话就地修改它 —— 所以"编辑即可见"，不需要烘焙。</para>
        /// </summary>
        public CanvasShapeAsset? ShapeAsset { get; internal set; }

        /// <summary>
        /// 提交资产图元（绘制顺序的第①段，位于代码绘制之下）。
        /// 单个图元抛异常只跳过该图元，不影响整幅画布（坏数据不应毁掉整屏）。
        /// </summary>
        /// <param name="ctx">画布绘制上下文。</param>
        internal void SubmitShapes(CanvasDrawContext ctx)
        {
            var asset = ShapeAsset;
            if (asset == null) return;
            foreach (var shape in asset.EnumerateDrawable())
            {
                // 图元级旋转：只换批矩阵（End→Begin 带本地旋转），13 种绘制原语与命中判定都不必改
                bool rotated = shape.HasRotation;
                if (rotated) ctx.SetLocalTransform(shape.GetRotationMatrix());
                try { shape.Submit(ctx); }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine(
                        $"[Canvas] 图元 {shape.GetType().Name}({shape.Id}) 绘制失败：{ex.Message}");
                }
                finally
                {
                    if (rotated) ctx.SetLocalTransform(null);   // 无论成败都要恢复批级矩阵
                }
            }
        }

        /// <summary>渲染器提交入口：按序执行 <see cref="Drawing"/> → <see cref="Commands"/>（内部调用）。</summary>
        /// <param name="ctx">画布绘制上下文。</param>
        /// <param name="gameTime">当前帧游戏时间。</param>
        internal void SubmitDraw(CanvasDrawContext ctx, GameTime gameTime)
        {
            Drawing?.Invoke(this, ctx, gameTime);
            if (_commands != null)
            {
                var snapshot = _commands.Snapshot();
                for (int i = 0; i < snapshot.Count; i++)
                    snapshot[i].Submit(ctx);
            }
        }

        #region 烘焙（渲染结果 → RenderTarget2D / Texture2D）

        /// <summary>
        /// 最近一次 <see cref="Bake"/> 产出的烘焙纹理（未烘焙过为 null）。
        /// 该 RT 由画布持有并缓存，尺寸变化后重新烘焙会自动重建；不要外部 Dispose 它。
        /// </summary>
        public RenderTarget2D? BakedTexture { get { return _bakeTarget; } }

        /// <summary>
        /// 把画布内容烘焙（离屏渲染）到缓存 <see cref="RenderTarget2D"/> 并返回。
        /// 内容以恒等变换绘制——即画布局部坐标 (0,0)~(BakeWidth,BakeHeight) 直接映射到纹理，
        /// 不套节点 Transform 与相机；背景透明（Clear 为 Transparent）。
        /// <see cref="RenderTarget2D"/> 继承自 <see cref="Texture2D"/>，返回值可直接作为纹理使用；
        /// 如需与画布生命周期解绑的独立纹理，用 <see cref="BakeToTexture2D"/>。
        /// 注意：烘焙会切换渲染目标并开启自己的批次，只能在活动批次外调用（如 Update/初始化阶段），
        /// 勿在渲染回调（OnDraw/Drawing）内调用。
        /// </summary>
        /// <param name="graphicsDevice">目标 GraphicsDevice；缺省用引擎共享 SpriteBatch 的设备。</param>
        /// <param name="gameTime">传给绘制回调的时间（缺省为空 GameTime）。</param>
        /// <param name="clearColor">
        /// 底色覆盖：<c>null</c> = 用资产背景色（编辑器预览，棋盘格可读性差所以要实底）；
        /// 传 <see cref="Color.Transparent"/> = 导出成可叠加的贴图（<b>导出纹理必须走这条</b>，
        /// 否则贴到 Sprite 上是一块不透明黑板）。
        /// </param>
        /// <returns>烘焙结果 RT（画布持有，重复调用复用/按尺寸重建）。</returns>
        public RenderTarget2D Bake(GraphicsDevice? graphicsDevice = null, GameTime? gameTime = null, Color? clearColor = null)
        {
            SpriteBatch batch = EngineGame.SpriteBatch
                ?? throw new InvalidOperationException("引擎共享 SpriteBatch 尚未创建（须在 LoadContent 之后再调用 Bake）。");
            var gd = graphicsDevice ?? batch.GraphicsDevice;

            var size = ActualBakeSize;
            int supersample = SupersampleScale;   // High = 2（先按 2 倍画，最后缩回）
            EnsureBakeTarget(gd, new Point(size.X * supersample, size.Y * supersample));

            // 保存当前渲染目标栈，烘焙完恢复（防在嵌套 RT 场景下破坏链路）
            var prevTargets = gd.GetRenderTargets();
            try
            {
                gd.SetRenderTarget(_bakeTarget);
                // 单色底（不是透明）：透明底在纹理查看器里会退化成棋盘格，且"图元边界"与"背景"混在一起
                gd.Clear(clearColor ?? BakeBackgroundColor);

                // ★ 平移矩阵必须传给 SpriteBatch.Begin：
                //   只设 ctx.Transform 时，只有走 CPU 预变换的 FillPolygon 会平移，
                //   矩形/圆/线等走 SpriteBatch 的图元**完全不平移** ⇒ 烘焙结果整体错位
                //   （实测：区域中心采样到背景色，左侧内容被裁掉一半）。
                var origin = BakeOrigin;
                // 逻辑坐标 → 物理像素：先平移到区域原点，再放大 supersample 倍
                var transform = Matrix.CreateTranslation(-origin.X, -origin.Y, 0f)
                              * Matrix.CreateScale(supersample, supersample, 1f);

                batch.Begin(SpriteSortMode.Immediate, BlendState.NonPremultiplied,
                    EffectiveSampler, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState,
                    effect: null, transformMatrix: transform);

                Owner.SubmitDraw(new CanvasDrawContext(batch)
                {
                    Transform = transform,
                    Quality = Quality,
                }, gameTime ?? new GameTime());
                batch.End();
            }
            finally
            {
                gd.SetRenderTargets(prevTargets);
            }
            return _bakeTarget!;
        }

        /// <summary>
        /// 烘焙画布内容并拷贝为独立 <see cref="Texture2D"/>（与画布缓存 RT 解绑，可安全长期持有/跨设备保存）。
        /// 调用语义与 <see cref="Bake"/> 相同：须在活动批次外调用。
        /// </summary>
        /// <param name="graphicsDevice">目标 GraphicsDevice；缺省用引擎共享 SpriteBatch 的设备。</param>
        /// <param name="gameTime">传给绘制回调的时间。</param>
        /// <param name="clearColor">底色覆盖（见 <see cref="Bake"/>；导出纹理传 <see cref="Color.Transparent"/>）。</param>
        /// <returns>新分配的独立 Texture2D（调用方负责 Dispose）。</returns>
        public Texture2D BakeToTexture2D(GraphicsDevice? graphicsDevice = null, GameTime? gameTime = null, Color? clearColor = null)
        {
            var rt = Bake(graphicsDevice, gameTime, clearColor);
            var gd = graphicsDevice ?? EngineGame.SpriteBatch!.GraphicsDevice;

            // 需要降采样的情况：
            //   ① MSAA（High/Medium 的 4× 多重采样）—— MSAA 目标不支持 GetData，采样时 GPU 自动 resolve
            //   ② SSAA（High 的 2× 超采样）—— 物理分辨率是逻辑的 2 倍，必须缩回逻辑尺寸
            int logicalW = ActualBakeSize.X;
            int logicalH = ActualBakeSize.Y;
            if (rt.MultiSampleCount > 1 || rt.Width != logicalW || rt.Height != logicalH)
            {
                EnsureResolveTarget(gd, logicalW, logicalH);
                var previousTargets = gd.GetRenderTargets();
                gd.SetRenderTarget(_resolveTarget);
                gd.Clear(Color.Transparent);

                SpriteBatch batch = EngineGame.SpriteBatch!;
                batch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.LinearClamp,
                    StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState);
                // 目标是逻辑尺寸：SSAA 时这里就是"2× 缩回 1×"的超采样平均，MSAA 时是 resolve
                batch.Draw(rt, new Rectangle(0, 0, logicalW, logicalH), Color.White);
                batch.End();

                if (previousTargets.Length > 0) gd.SetRenderTargets(previousTargets);
                else gd.SetRenderTarget(null);

                rt = _resolveTarget!;
            }

            var copy = new Texture2D(gd, rt.Width, rt.Height);
            var pixels = new Color[rt.Width * rt.Height];
            rt.GetData(pixels);
            copy.SetData(pixels);
            return copy;
        }

        private RenderTarget2D? _resolveTarget;

        /// <summary>MSAA 烘焙目标不能直接 <c>GetData</c>，先画到这张普通 RT 再读。</summary>
        private void EnsureResolveTarget(GraphicsDevice gd, int width, int height)
        {
            if (_resolveTarget != null && _resolveTarget.Width == width && _resolveTarget.Height == height) return;
            _resolveTarget?.Dispose();
            _resolveTarget = RenderTargetFactory.Create(gd, width, height,
                SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.DiscardContents);
        }

        /// <summary>释放缓存的烘焙 RT（下次 <see cref="Bake"/> 会重新创建）。</summary>
        public void DisposeBake()
        {
            _bakeTarget?.Dispose();
            _bakeTarget = null;
        }

        /// <summary>确保烘焙 RT 存在且尺寸正确（尺寸变化才重建，沿用引擎 PreserveContents 惯例）。</summary>
        private void EnsureBakeTarget(GraphicsDevice gd, Point size)
        {
            if (_bakeTarget == null || _bakeTarget.IsDisposed
                || _bakeTarget.Width != size.X || _bakeTarget.Height != size.Y
                || !ReferenceEquals(_bakeTarget.GraphicsDevice, gd))
            {
                _bakeTarget?.Dispose();
                // Medium 用 MSAA；High 用 SSAA（2× 分辨率），再叠 MSAA 收益小、带宽翻倍，故关掉。
                // 降级（msaa 不可用 → 0 → 去深度 → 降 Color）由工厂统一处理，这里不再重复 try/catch。
                int msaa = Quality == CanvasQualityPreset.Medium ? 4 : 0;
                _bakeTarget = RenderTargetFactory.Create(gd, size.X, size.Y,
                    SurfaceFormat.Color, DepthFormat.None, msaa, RenderTargetUsage.PreserveContents);
            }
        }

        #endregion

        /// <summary>
        /// 清理运行时资源（保留式命令 + 烘焙 RT）。节点离开场景 / 被释放时调用；
        /// 与<b>绑定关系</b>无关——画布仍归属原节点，可再次使用。
        /// </summary>
        internal void ResetRuntimeResources()
        {
            _commands?.Clear();
            DisposeBake();
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            ResetRuntimeResources();
            GC.SuppressFinalize(this);
        }
    }
}
