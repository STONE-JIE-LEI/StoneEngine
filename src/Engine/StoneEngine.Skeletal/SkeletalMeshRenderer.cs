using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Compositing;
using StoneEngine.Rendering.Sprites;

namespace StoneEngine.Skeletal
{
    /// <summary>
    /// 骨骼网格批量渲染器（纯自研；P1 实绘制）：CPU 顶点装配 + 单 pass 着色器 + DrawUserIndexedPrimitives。
    /// <para>
    /// 流程（25 号方案 §8，经评审修订）：
    /// ① 若 <c>input.InputTexture != null</c> 先用共享 SpriteBatch（Immediate, Opaque）把上游图层 blit 到当前 RT；
    ///    **即使本批无任何可绘制骨架也必须 blit + 返回有效 RenderInfo**（否则本层清屏会抹掉前层）。
    /// ② 逐 SkeletonRenderer 只读其 <c>Skeleton</c> 姿态：<see cref="SkeletalRenderDataBuilder"/> 生成绘制项 →
    ///    <see cref="SkeletalVertexAssembler"/> 装配顶点/索引/段（相邻同键合并；跨骨架续排）。
    /// ③ 按段绑定页纹理/采样器 + 混合模式（P3a-1：Normal→<c>BlendState.NonPremultiplied</c>；Additive/Multiply/Screen→自定义 BlendState，
    ///    同时写 shader <c>BlendParams.x</c> 控制是否预乘）、Rasterizer=CullNone、DepthStencil=EffectiveDepthStencilState，
    ///    <c>pass.Apply()</c> + <c>DrawUserIndexedPrimitives(TriangleList, ...)</c>；状态在 try/finally 中还原。
    /// ④ 返回 7 参 <see cref="RenderInfo"/>，保留上游 Camera/ViewMatrix/ProjectionMatrix/FrameIndex（及 OutputTarget）。
    /// </para>
    /// <para>
    /// 相机：当 <c>layer.ApplyCameraTransform</c> 为 true 且 <c>input.Camera != null</c> 时用 input 的 View/Projection；否则
    /// View=Identity 且**自行**构造视口正交（不使用 input.ProjectionMatrix——它可能带相机 Zoom）。
    /// 翻转（冻结）：<c>v_world = v_skeleton * Flip * NodeWorld</c>，<c>Flip = Scale(FlipX ? -1 : 1, FlipY ? -1 : 1, 1)</c>。
    /// 裁剪（Stencil）不在 P1：本渲染器**不实现** IStencilRenderable；也不在 BatchRender 内创建 StencilScope。
    /// 纯 CPU 顶点装配入口：<see cref="SkeletalRenderDataBuilder.BuildAssemblyInput"/> +
    /// <see cref="SkeletalVertexAssembler.Build"/>（可无头断言，不触碰 GraphicsDevice）。
    /// </para>
    /// </summary>
    public sealed class SkeletalMeshRenderer : IRenderer, IDisposable
    {
        private readonly SkeletalFrameBuffer _frame = new SkeletalFrameBuffer();
        private readonly SkeletalAssemblyInput _input = new SkeletalAssemblyInput();
        private readonly List<SkeletonRenderer> _renderers = new List<SkeletonRenderer>(16);
        private readonly HashSet<string> _warned = new HashSet<string>(StringComparer.Ordinal);
        private bool[] _pageAvailable = Array.Empty<bool>();

        // ==================== P3a-1 全混合模式（按段 BlendState + shader BlendParams.x）====================
        // 统一约定：先按双色公式得到直通 RGB `straight` 与 a；Normal 输出 (straight, a)；其余输出预乘 (straight*a, a)。
        // Additive：premultiplied + One/One（颜色与 alpha 都累加）；
        // Multiply：premultiplied + Color DestinationColor/InverseSourceAlpha → dst*(1−a+straight*a)；alpha One/InverseSourceAlpha；
        // Screen：premultiplied + Color One/InverseSourceColor → straight*a+dst*(1−straight*a)；alpha One/InverseSourceAlpha。
        private static readonly BlendState AdditiveBlendState = new BlendState
        {
            ColorSourceBlend = Blend.One, ColorDestinationBlend = Blend.One,
            AlphaSourceBlend = Blend.One, AlphaDestinationBlend = Blend.One,
            ColorBlendFunction = BlendFunction.Add, AlphaBlendFunction = BlendFunction.Add,
            ColorWriteChannels = ColorWriteChannels.All, BlendFactor = Color.White,
        };
        private static readonly BlendState MultiplyBlendState = new BlendState
        {
            ColorSourceBlend = Blend.DestinationColor, ColorDestinationBlend = Blend.InverseSourceAlpha,
            AlphaSourceBlend = Blend.One, AlphaDestinationBlend = Blend.InverseSourceAlpha,
            ColorBlendFunction = BlendFunction.Add, AlphaBlendFunction = BlendFunction.Add,
            ColorWriteChannels = ColorWriteChannels.All, BlendFactor = Color.White,
        };
        private static readonly BlendState ScreenBlendState = new BlendState
        {
            ColorSourceBlend = Blend.One, ColorDestinationBlend = Blend.InverseSourceColor,
            AlphaSourceBlend = Blend.One, AlphaDestinationBlend = Blend.InverseSourceAlpha,
            ColorBlendFunction = BlendFunction.Add, AlphaBlendFunction = BlendFunction.Add,
            ColorWriteChannels = ColorWriteChannels.All, BlendFactor = Color.White,
        };

        /// <summary>
        /// 段混合模式 → BlendState（无头可断言）。Normal 返回既有的 <see cref="BlendState.NonPremultiplied"/>（与 P1 同一对象/语义）；
        /// Additive/Multiply/Screen 返回自定义静态 BlendState（属性见类内注释：Additive One/One；Multiply DestColor/InvSrcAlpha；Screen One/InvSrcColor；
        /// alpha 通道 Additive One/One、其余 One/InvSrcAlpha）。未知枚举 → Normal。
        /// </summary>
        public static BlendState ResolveBlendState(SkeletalBlendMode mode) => mode switch
        {
            SkeletalBlendMode.Additive => AdditiveBlendState,
            SkeletalBlendMode.Multiply => MultiplyBlendState,
            SkeletalBlendMode.Screen => ScreenBlendState,
            _ => BlendState.NonPremultiplied,
        };

        /// <summary>段混合模式 → shader <c>BlendParams.x</c>：0 Normal、1 Additive、2 Multiply、3 Screen（&gt;0.5 时 PS 预乘 rgb×a）。</summary>
        public static int GetShaderBlendMode(SkeletalBlendMode mode) => mode switch
        {
            SkeletalBlendMode.Additive => 1,
            SkeletalBlendMode.Multiply => 2,
            SkeletalBlendMode.Screen => 3,
            _ => 0,
        };

        // P3a-2b：clip mask 绘制（同一 skeletal.fx；颜色写关闭，只写/清 stencil）。
        private static readonly BlendState MaskWriteBlendState = new BlendState
        {
            ColorSourceBlend = Blend.One, ColorDestinationBlend = Blend.Zero,
            AlphaSourceBlend = Blend.One, AlphaDestinationBlend = Blend.Zero,
            ColorBlendFunction = BlendFunction.Add, AlphaBlendFunction = BlendFunction.Add,
            ColorWriteChannels = ColorWriteChannels.None, BlendFactor = Color.White,
        };
        private SkeletalVertex[] _maskVertices = Array.Empty<SkeletalVertex>();
        private short[] _maskIndices = Array.Empty<short>();

        // ==================== P4：DynamicVertexBuffer / DynamicIndexBuffer 高水位复用 ====================
        // 主段顶点/索引每次整批 SetData(Discard) 到按 device 缓存的高水位动态缓冲（只上传有效前缀）；
        // 容量不足才增长（NextDynamicCapacity：minimum 起步按 2 倍直至 >= required）；设备变化/异常时释放并按需重建。
        private DynamicVertexBuffer? _dynamicVertexBuffer;
        private DynamicIndexBuffer? _dynamicIndexBuffer;
        private GraphicsDevice? _dynamicBufferDevice;
        private int _dynamicVertexCapacity;
        private int _dynamicIndexCapacity;
        private bool _lastFrameUsedDynamicBuffers;
        private int _lastFrameDynamicDrawCalls;
        private int _lastFrameDrawUserCalls;
        private long _lastFrameAllocatedBytes;
        private long _statFrames, _statSkeletons, _statVertices, _statTriangles, _statSegments, _statDrawCalls, _statRebuiltMeshes, _statClipMaskDraws, _statAllocatedBytes;
        private long _statDynamicDrawCalls, _statDrawUserDrawCalls;
        private int _vertexBufferAllocations, _indexBufferAllocations, _vertexBufferReallocations, _indexBufferReallocations;
        private long _bufferUploads, _uploadedVertexBytes, _uploadedIndexBytes;

        private Effect? _effect;
        private GraphicsDevice? _effectDevice;
        private GraphicsDevice? _shaderFailedDevice;
        private SpriteBatch? _ownedBlitBatch;
        private GraphicsDevice? _ownedBlitDevice;

        // ==================== 统计（供 Profiler / Player --probe / 无头断言）====================

        /// <summary>本帧可见且已绑定（Skeleton != null）的 SkeletonRenderer 数。</summary>
        public int LastFrameSkeletons { get; private set; }
        /// <summary>本帧写入的顶点总数（= 有效 Region 数 × 4）。</summary>
        public int Vertices { get; private set; }
        /// <summary>本帧三角形总数（= 有效 Region 数 × 2）。</summary>
        public int Triangles { get; private set; }
        /// <summary>本帧装配出的段数（Page × Blend × Sampler，仅相邻同键合并）。</summary>
        public int Segments { get; private set; }
        /// <summary>本帧实际提交的 draw call 数（段被跳过/无纹理时不计数）。</summary>
        public int DrawCalls { get; private set; }
        /// <summary>本帧实际执行 CPU 顶点装配的骨架数（逐帧重建；P1 不做跨帧缓存）。</summary>
        public int RebuiltMeshes { get; private set; }
        /// <summary>本帧被过滤掉的 draw item 数（无页纹理/页索引越界/骨索引越界/单 mesh 顶点超限）。</summary>
        public int SkippedDrawItems { get; private set; }
        /// <summary>本帧因「单 mesh 顶点 &gt; 65535」（P2-A 限制）被跳过的 mesh 项数（一次性告警）。</summary>
        public int OversizedMeshItems { get; private set; }
        /// <summary>P3a-2b：本帧 clip mask 数（含空 clip）。</summary>
        public int ClipMaskCount { get; private set; }
        /// <summary>P3a-2b：本帧属于某个 clip 的段数（ClipIndex ≥ 0）。</summary>
        public int ClippedSegments { get; private set; }
        /// <summary>P3a-2b：本帧实际绘制 mask 的 draw call 数（Write + Erase；无 stencil/回退时为 0）。</summary>
        public int ClipMaskDraws { get; private set; }
        /// <summary>P3a-2b：有 clipping 但 StencilEnabled=false 或当前 RT 无模板 → 按未裁剪绘制（诊断标红，不计错误）。</summary>
        public bool ClipFallback { get; private set; }
        /// <summary>P3a-2b：回退时未裁剪绘制的段数。</summary>
        public int ClipFallbackSegments { get; private set; }
        /// <summary>P3a-2b：被忽略的嵌套 clipping 数（仅单级裁剪；活动 clip 继续）。</summary>
        public int NestedClipsIgnored { get; private set; }
        /// <summary>P3a-2b：无效 clip 范围数（endSlot 在 clipping 前/同、退化多边形；不裁剪）。</summary>
        public int InvalidClipRanges { get; private set; }

        /// <summary>
        /// P4：最近一次 BatchRender 后的统计快照（LastFrame* + 累计 + 动态缓冲状态）。无头可直接读；
        /// bench SKELB05/06 可读 <c>LastFrameSegments/LastFrameDrawCalls/LastFrameVertices/LastFrameTriangles/LastFrameRebuiltMeshes/Frames</c>
        /// 以及动态缓冲分配/上传计数（稳态：BufferUploads 增长、*Allocations/Reallocations 不增）。
        /// </summary>
        public SkeletalRenderingStats Stats { get; private set; }

        /// <summary>清零累计统计（Frames/Skeletons/Vertices/.../AllocatedBytes、动态缓冲分配/上传计数）；不释放当前缓冲、不清 LastFrame*。</summary>
        public void ResetCumulativeStats()
        {
            _statFrames = _statSkeletons = _statVertices = _statTriangles = _statSegments = _statDrawCalls = 0;
            _statRebuiltMeshes = _statClipMaskDraws = _statAllocatedBytes = 0;
            _statDynamicDrawCalls = _statDrawUserDrawCalls = 0;
            _vertexBufferAllocations = _indexBufferAllocations = 0;
            _vertexBufferReallocations = _indexBufferReallocations = 0;
            _bufferUploads = _uploadedVertexBytes = _uploadedIndexBytes = 0;
            Stats = BuildStats();
        }

        /// <inheritdoc />
        public bool CanRender(IRenderable<IRenderer> renderable)
            => renderable is SkeletonRenderer || renderable.GetMatchRendererType() == typeof(SkeletalMeshRenderer);

        /// <inheritdoc />
        public IRenderInfo? Render(IRenderable<IRenderer> renderable, GameTime gameTime, IRenderInfo? input = null)
            => BatchRender(new[] { renderable }, gameTime, input);

        /// <inheritdoc />
        public IRenderInfo? BatchRender(IEnumerable<IRenderable<IRenderer>> renderables, GameTime gameTime, IRenderInfo? input)
        {
            ResetStats();
            if (input == null) return null;
            GraphicsDevice? gd = input.GraphicsDevice;
            if (gd == null) return input;
            // P4 诊断：BatchRender 范围内的托管分配差（含 MonoGame/引擎委托；非 0B 口径）。
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();

            // ---- 收集本批 SkeletonRenderer（只枚举一次，避免 LINQ/多次遍历）。 ----
            _renderers.Clear();
            if (renderables != null)
            {
                foreach (IRenderable<IRenderer> r in renderables)
                {
                    if (r is SkeletonRenderer sr && sr.Visible) _renderers.Add(sr);
                }
            }

            // ---- 相机/投影：ApplyCameraTransform 且相机存在时才用 input 矩阵；否则 Identity + 自建视口正交。 ----
            RenderLayer? layer = _renderers.Count > 0 ? _renderers[0].Layer : null;
            bool applyCamera = layer == null || layer.ApplyCameraTransform;
            int vw = gd.Viewport.Width;
            int vh = gd.Viewport.Height;
            if (vw <= 0 && input.OutputTarget != null) vw = input.OutputTarget.Width;
            if (vh <= 0 && input.OutputTarget != null) vh = input.OutputTarget.Height;
            ResolveViewProjection(input, applyCamera, vw, vh, out Matrix view, out Matrix projection);

            // ---- 1) 上游内容 blit（无条件；全空也必须保留图层链）。 ----
            if (input.InputTexture != null) BlitUpstream(gd, input.InputTexture);

            // ---- 2) 只读装配（逐骨架 → draw items → vertices/indices/segments）。 ----
            _frame.Clear();
            int skeletonCount = 0;
            int rebuilt = 0;
            for (int i = 0; i < _renderers.Count; i++)
            {
                SkeletonRenderer sr = _renderers[i];
                Skeleton? skeleton = sr.Skeleton;
                if (skeleton == null) continue; // 未绑定/未初始化：跳过（不告警；binder 已告警）
                skeletonCount++;

                IReadOnlyList<Texture2D?>? pageTextures = sr.PageTextures;
                int pageCount = pageTextures?.Count ?? 0;
                bool[] available;
                if (pageTextures == null || pageCount == 0)
                {
                    // 没有页纹理列表 / 空页列表 = 全部页不可用（全部 item 跳过）；仍保留骨架计数。
                    // 注意不能用 _pageAvailable 的旧值（可能是上一骨架/更大页数留下的 true）。
                    available = Array.Empty<bool>();
                }
                else
                {
                    if (_pageAvailable.Length < pageCount) _pageAvailable = new bool[Math.Max(pageCount, 8)];
                    for (int p = 0; p < pageCount; p++) _pageAvailable[p] = pageTextures[p] != null;
                    available = _pageAvailable;
                }

                Matrix nodeWorld = Matrix.Identity;
                var node = sr.MountNode;
                if (node != null)
                {
                    Transform? tf = node.Transform;
                    if (tf != null) nodeWorld = tf.GetWorldMatrix();
                }

                SkeletalRenderDataBuilder.BuildInto(_input, skeleton, sr.Atlas, nodeWorld,
                    sr.FlipX, sr.FlipY, sr.Tint, sr.Opacity, sr.Filter, pageTextures, available, sr.AnchorPoint);
                SkeletalVertexAssembler.AppendSkeleton(_frame, _input);
                rebuilt++;
            }

            LastFrameSkeletons = skeletonCount;
            RebuiltMeshes = rebuilt;
            Vertices = _frame.VertexCount;
            Triangles = _frame.TriangleCount;
            Segments = _frame.SegmentCount;
            SkippedDrawItems = _frame.SkippedItems;
            OversizedMeshItems = _frame.OversizedMeshItems;
            if (_frame.OversizedMeshItems > 0)
                WarnOnce("mesh-oversized", $"[Skeletal] 跳过 {_frame.OversizedMeshItems} 个顶点数 > 65535 的 Mesh 附件（P2-A 限制：单 mesh ≤ 65535 顶点；不做 32 位索引/拆块）。");

            // P3a-2b：clip 诊断/统计（fallback 标志由 SubmitSegments 设置）。
            ClipMaskCount = _frame.ClipCount;
            int clippedSegCount = 0;
            for (int si = 0; si < _frame.SegmentCount; si++)
            {
                int ci = _frame.SegmentArray[si].ClipIndex;
                if (ci >= 0 && ci < _frame.ClipCount) clippedSegCount++;
            }
            ClippedSegments = clippedSegCount;
            NestedClipsIgnored = _frame.NestedClipsIgnored;
            InvalidClipRanges = _frame.InvalidClipRanges;
            if (_frame.NestedClipsIgnored > 0)
                WarnOnce("clip-nested", $"[Skeletal] 忽略 {_frame.NestedClipsIgnored} 个嵌套 clipping（仅支持单级裁剪；活动 clip 继续，未开启新 clip）。");
            if (_frame.InvalidClipRanges > 0)
                WarnOnce("clip-range", $"[Skeletal] {_frame.InvalidClipRanges} 个 clipping 范围无效（endSlot 不在 clipping slot 之后/退化多边形），按未裁剪处理。");

            // ---- 3) GPU 提交（有段才绑定 shader/effect；状态 try/finally 还原）。 ----
            if (_frame.SegmentCount > 0) SubmitSegments(gd, view, projection);

            // ---- 4) 返回 7 参 RenderInfo：保留 input 的 Camera/View/Projection/FrameIndex；OutputTarget 取 input（空则实际 RT）。 ----
            RenderTarget2D? outputTarget = input.OutputTarget;
            if (outputTarget == null)
            {
                // 仅当上游没给 OutputTarget 时才查 RT（避免常规路径每帧 GetRenderTargets 的数组分配）。
                var rts = gd.GetRenderTargets();
                if (rts != null && rts.Length > 0) outputTarget = rts[0].RenderTarget as RenderTarget2D;
            }
            var resultInfo = new RenderInfo(gd, input.InputTexture, outputTarget, input.Camera,
                input.ViewMatrix, input.ProjectionMatrix, input.FrameIndex);

            // P4：累计统计 + Stats 快照（bench/Profiler 读取）。
            _lastFrameAllocatedBytes = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            AccumulateStats();
            return resultInfo;
        }

        /// <summary>
        /// 解析本批使用的 View/Projection（纯函数，可无头断言）：
        /// 当 <c>applyCameraTransform</c> 为 true 且 <c>input.Camera != null</c> 时 → 用 input 的 View/Projection；
        /// 否则 View = Identity，Projection = <see cref="BuildViewportProjection"/>（**不**使用 input.ProjectionMatrix，
        /// 因为相机存在但层不应用相机时它仍带相机 Zoom/Ortho）。
        /// </summary>
        public static void ResolveViewProjection(IRenderInfo? input, bool applyCameraTransform,
            int viewportWidth, int viewportHeight, out Matrix view, out Matrix projection)
        {
            if (applyCameraTransform && input?.Camera != null)
            {
                view = input.ViewMatrix;
                projection = input.ProjectionMatrix;
                return;
            }
            view = Matrix.Identity;
            projection = BuildViewportProjection(viewportWidth, viewportHeight);
        }

        /// <summary>视口正交投影：左上 (0,0)、右下 (w,h)、z∈[0,1]（与 Camera2D 的投影同式）。</summary>
        public static Matrix BuildViewportProjection(int width, int height)
            => Matrix.CreateOrthographicOffCenter(0, width > 0 ? width : 1, height > 0 ? height : 1, 0, 0, -1);

        /// <summary>把上游图层内容以 Opaque/Immediate 拷到当前 RT（Begin/End 用 try/finally 严格配对）。</summary>
        private void BlitUpstream(GraphicsDevice gd, Texture2D upstream)
        {
            SpriteBatch batch = GetBlitBatch(gd);
            bool begun = false;
            try
            {
                batch.Begin(SpriteSortMode.Immediate, BlendState.Opaque,
                    SpriteRenderConfiguration.DefaultSamplerState,
                    SpriteRenderConfiguration.EffectiveDepthStencilState,
                    SpriteRenderConfiguration.EffectiveRasterizerState);
                begun = true;
                batch.Draw(upstream, gd.Viewport.Bounds, Color.White);
            }
            finally
            {
                if (begun) batch.End();
            }
        }

        /// <summary>优先复用引擎共享 SpriteBatch；不可用/设备不一致时懒建自有批（Dispose 释放）。</summary>
        private SpriteBatch GetBlitBatch(GraphicsDevice gd)
        {
            SpriteBatch? shared = EngineGame.SpriteBatch;
            if (shared != null && ReferenceEquals(shared.GraphicsDevice, gd)) return shared;
            if (_ownedBlitBatch == null || !ReferenceEquals(_ownedBlitDevice, gd))
            {
                _ownedBlitBatch?.Dispose();
                _ownedBlitBatch = new SpriteBatch(gd);
                _ownedBlitDevice = gd;
            }
            return _ownedBlitBatch;
        }

        /// <summary>
        /// 按段提交（P3a-1 全混合 + P3a-2b 单级 stencil clipping）：
        /// - 无 clip 或 fallback（StencilEnabled=false / RT 非 Depth24Stencil8）：所有段按原顺序未裁剪绘制；fallback 时置 ClipFallback + WarnOnce（不计错误）。
        /// - 有 clip：每进入一个 clip → 画 mask(StencilMode.Write, 颜色写关闭) → 其段用 StencilMode.Test → 离开时同 mask(StencilMode.Erase)；状态由 StencilScope 恢复。
        /// - 每段按 seg.Blend 设 BlendState + shader BlendParams.x；纹理/采样器/pass.Apply 同旧。整批 try/finally 还原设备状态。
        /// </summary>
        private void SubmitSegments(GraphicsDevice gd, Matrix view, Matrix projection)
        {
            Effect? effect = EnsureEffect(gd);
            if (effect == null) return; // 已一次性告警；保留 blit 链路，不画骨架。

            EffectTechniqueCollection techs = effect.Techniques;
            EffectTechnique? technique = null;
            for (int i = 0; i < techs.Count; i++)
            {
                if (techs[i].Name == SkeletalShaderAssets.TechniqueName) { technique = techs[i]; break; }
            }
            if (technique == null && techs.Count > 0) technique = techs[0];
            if (technique == null || technique.Passes.Count == 0)
            {
                WarnOnce("shader-pass", "[Skeletal] skeletal.mgfxo 缺少可用 technique/pass；跳过骨架绘制（保留图层链）。");
                return;
            }

            EffectParameter? pView = effect.Parameters[SkeletalShaderAssets.ParamView];
            EffectParameter? pProjection = effect.Parameters[SkeletalShaderAssets.ParamProjection];
            EffectParameter? pMainTex = effect.Parameters[SkeletalShaderAssets.ParamMainTex];
            EffectParameter? pBlendParams = effect.Parameters[SkeletalShaderAssets.ParamBlendParams];
            if (pView == null || pProjection == null || pMainTex == null || pBlendParams == null)
            {
                WarnOnce("shader-params", "[Skeletal] skeletal.fx 缺少参数（View/Projection/MainTex/BlendParams）；跳过骨架绘制（保留图层链）。");
                return;
            }

            effect.CurrentTechnique = technique;
            EffectPass pass = technique.Passes[0];

            BlendState oldBlend = gd.BlendState;
            DepthStencilState oldDepth = gd.DepthStencilState;
            RasterizerState oldRaster = gd.RasterizerState;
            SamplerState oldSampler0 = gd.SamplerStates[0];
            Texture? oldTexture0 = gd.Textures[0];
            IndexBuffer? oldIndices = gd.Indices;

            SkeletalSegment[] segs = _frame.SegmentArray;
            int clippedSegmentCount = 0;
            for (int i = 0; i < _frame.SegmentCount; i++)
            {
                int ci = segs[i].ClipIndex;
                if (ci >= 0 && ci < _frame.ClipCount) clippedSegmentCount++;
            }

            bool useStencil = false;
            if (clippedSegmentCount > 0)
            {
                useStencil = ShouldUseClipStencil(RenderingSettings.Current.StencilEnabled, CurrentTargetDepthStencilFormat(gd));
                if (!useStencil)
                {
                    ClipFallback = true;
                    ClipFallbackSegments = clippedSegmentCount;
                    WarnOnce("clip-stencil-off", $"[Skeletal] clipping 需要 StencilEnabled=true 且当前 RT 为 Depth24Stencil8；现在按未裁剪绘制（{clippedSegmentCount} 段）。");
                }
            }

            // P4：主段走 DynamicVertexBuffer/DynamicIndexBuffer（按 device 高水位复用；每次只 SetData 有效前缀）。
            bool useDynamic = false;
            if (_frame.VertexCount > 0 && _frame.IndexCount > 0)
            {
                if (EnsureDynamicBuffers(gd, _frame.VertexCount, _frame.IndexCount))
                {
                    try { UploadDynamicBuffers(gd); useDynamic = true; }
                    catch (Exception ex)
                    {
                        DisposeDynamicBuffers();
                        WarnOnce("dynamic-buffer-lost", "[Skeletal] 动态顶点/索引缓冲上传失败：" + ex.GetType().Name + ": " + ex.Message + "（本帧回退 DrawUserIndexedPrimitives）。");
                        useDynamic = false;
                    }
                }
            }
            _lastFrameUsedDynamicBuffers = useDynamic;

            int drawCalls = 0;
            int maskDraws = 0;
            try
            {
                gd.BlendState = BlendState.NonPremultiplied; // 每段会按 seg.Blend 重设（Normal 即此对象）
                gd.RasterizerState = RasterizerState.CullNone;
                gd.DepthStencilState = SpriteRenderConfiguration.EffectiveDepthStencilState;
                pView.SetValue(view);
                pProjection.SetValue(projection);

                if (!useStencil)
                {
                    // 无 clipping / fallback：未裁剪顺序绘制（不画 mask、不设 Test/Erase）。
                    for (int i = 0; i < _frame.SegmentCount; i++)
                    {
                        ref readonly SkeletalSegment seg = ref segs[i];
                        if (seg.PageTexture == null) continue;
                        DrawOneSegment(gd, pass, pMainTex, pBlendParams, in seg, false, useDynamic);
                        drawCalls++;
                    }
                }
                else
                {
                    int activeClip = -1;
                    bool activeMaskWritten = false;
                    for (int i = 0; i < _frame.SegmentCount; i++)
                    {
                        ref readonly SkeletalSegment seg = ref segs[i];
                        int ci = seg.ClipIndex >= 0 && seg.ClipIndex < _frame.ClipCount ? seg.ClipIndex : -1;
                        if (ci != activeClip)
                        {
                            if (activeClip >= 0 && activeMaskWritten)
                            {
                                if (DrawClipMask(gd, pass, pMainTex, pBlendParams, activeClip, StencilMode.Erase)) maskDraws++;
                            }
                            activeClip = ci;
                            activeMaskWritten = false;
                            if (activeClip >= 0 && DrawClipMask(gd, pass, pMainTex, pBlendParams, activeClip, StencilMode.Write))
                            {
                                activeMaskWritten = true;
                                maskDraws++;
                            }
                        }
                        if (seg.PageTexture == null) continue;
                        if (activeClip >= 0 && activeMaskWritten)
                        {
                            using (new StencilScope(gd, StencilMode.Test))
                            {
                                DrawOneSegment(gd, pass, pMainTex, pBlendParams, in seg, true, useDynamic);
                            }
                        }
                        else
                        {
                            // mask 未能写入（退化 mask/缺页纹理）：该段按未裁剪绘制（不丢内容）。
                            DrawOneSegment(gd, pass, pMainTex, pBlendParams, in seg, false, useDynamic);
                        }
                        drawCalls++;
                    }
                    if (activeClip >= 0 && activeMaskWritten)
                    {
                        if (DrawClipMask(gd, pass, pMainTex, pBlendParams, activeClip, StencilMode.Erase)) maskDraws++;
                    }
                }
            }
            finally
            {
                gd.BlendState = oldBlend;
                gd.DepthStencilState = oldDepth;
                gd.RasterizerState = oldRaster;
                gd.SamplerStates[0] = oldSampler0;
                if (oldTexture0 != null) gd.Textures[0] = oldTexture0;
                // 恢复索引缓冲；动态顶点缓冲在批结束后解绑（ImGuiRenderer 先例：SetVertexBuffer(null)）。
                gd.Indices = oldIndices;
                if (useDynamic) gd.SetVertexBuffer(null);
            }

            DrawCalls = drawCalls;
            ClipMaskDraws = maskDraws;
            _lastFrameDynamicDrawCalls = useDynamic ? drawCalls : 0;
            _lastFrameDrawUserCalls = useDynamic ? 0 : drawCalls;
        }

        /// <summary>
        /// 提交单个段：按 seg.Blend 设 BlendState + BlendParams.x；按 seg.Sampler 设采样器；绑页纹理 → pass.Apply → Draw。
        /// <paramref name="clipTest"/> = true 时在 Draw 前把 DepthStencilState 设为 StencilStates.For(Test)（调用方已进入 Test 的 StencilScope）。
        /// <paramref name="useDynamic"/> = true：用缓存的 DynamicVertexBuffer/DynamicIndexBuffer + DrawIndexedPrimitives（baseVertex=seg.VertexStart，
        /// 段内索引 0 基）；false（缓冲创建失败/丢失）：回退旧 DrawUserIndexedPrimitives（像素结果相同）。
        /// </summary>
        private void DrawOneSegment(GraphicsDevice gd, EffectPass pass, EffectParameter pMainTex, EffectParameter pBlendParams,
            in SkeletalSegment seg, bool clipTest, bool useDynamic)
        {
            Texture2D? tex = seg.PageTexture;
            if (tex == null) return;
            BlendState blendState = ResolveBlendState(seg.Blend);
            Vector4 blendParams = new Vector4(GetShaderBlendMode(seg.Blend), 0f, 0f, 0f);
            SamplerState sampler = ResolveSamplerState(seg.Sampler);
            gd.SamplerStates[0] = sampler;
            gd.Textures[0] = tex;
            gd.BlendState = blendState;
            if (useDynamic)
            {
                gd.SetVertexBuffer(_dynamicVertexBuffer);
                gd.Indices = _dynamicIndexBuffer;
            }
            pMainTex.SetValue(tex);
            pBlendParams.SetValue(blendParams);
            pass.Apply();
            // Pass.Apply 可能按 Effect 内部状态重设纹理/采样器/混合/深度模板槽；Draw 前再显式绑定一次，保证按段生效。
            gd.Textures[0] = tex;
            gd.SamplerStates[0] = sampler;
            gd.BlendState = blendState;
            if (useDynamic)
            {
                gd.SetVertexBuffer(_dynamicVertexBuffer);
                gd.Indices = _dynamicIndexBuffer;
            }
            if (clipTest) gd.DepthStencilState = StencilStates.For(StencilMode.Test)!;
            if (useDynamic)
            {
                // 段内索引相对本段 VertexStart 从 0 起：baseVertex=VertexStart；minVertexIndex=0；numVertices=VertexCount。
                gd.DrawIndexedPrimitives(PrimitiveType.TriangleList, seg.VertexStart, 0, seg.VertexCount, seg.IndexStart, seg.TriangleCount);
            }
            else
            {
                gd.DrawUserIndexedPrimitives(
                    PrimitiveType.TriangleList,
                    _frame.VertexArray, seg.VertexStart, seg.VertexCount,
                    _frame.IndexArray, seg.IndexStart, seg.TriangleCount);
            }
        }

        /// <summary>
        /// 画一张 clip mask：复用同一 skeletal.fx + VP；顶点为世界空间（Color/DarkColor=白、UV=0），
        /// BlendState=MaskWriteBlendState（ColorWriteChannels=None → 不写颜色/alpha），StencilScope(mode) 决定 Write/Erase；
        /// 绑定该 clip 首个段的页纹理（采样结果被颜色写掩码丢弃）；BlendParams.x=0。
        /// 返回 true = 实际绘制（mask 有效且有页纹理）。
        /// </summary>
        private bool DrawClipMask(GraphicsDevice gd, EffectPass pass, EffectParameter pMainTex, EffectParameter pBlendParams,
            int clipIndex, StencilMode mode)
        {
            if (clipIndex < 0 || clipIndex >= _frame.ClipCount) return false;
            ref readonly SkeletalClipMask mask = ref _frame.ClipMaskArray[clipIndex];
            Vector2[]? wv = mask.WorldVertices;
            int[]? tris = mask.Triangles;
            int vc = mask.VertexCount;
            int tc = mask.TriangleCount;
            if (wv == null || tris == null || vc < 3 || tc <= 0) return false;
            Texture2D? tex = FindClipTexture(clipIndex);
            if (tex == null) return false;
            if (_maskVertices.Length < vc) _maskVertices = new SkeletalVertex[Math.Max(vc, 64)];
            for (int k = 0; k < vc; k++)
                _maskVertices[k] = new SkeletalVertex(new Vector3(wv[k], 0f), Vector2.Zero, Color.White, Color.White);
            int ic = tc * 3;
            if (_maskIndices.Length < ic) _maskIndices = new short[Math.Max(ic, 96)];
            for (int t = 0; t < ic; t++) _maskIndices[t] = (short)tris[t];

            using (new StencilScope(gd, mode))
            {
                gd.BlendState = MaskWriteBlendState;
                gd.RasterizerState = RasterizerState.CullNone;
                gd.Textures[0] = tex;
                gd.SamplerStates[0] = SamplerState.PointClamp;
                pMainTex.SetValue(tex);
                pBlendParams.SetValue(new Vector4(0f, 0f, 0f, 0f));
                pass.Apply();
                gd.BlendState = MaskWriteBlendState;
                gd.Textures[0] = tex;
                gd.DepthStencilState = StencilStates.For(mode)!;
                gd.DrawUserIndexedPrimitives(PrimitiveType.TriangleList, _maskVertices, 0, vc, _maskIndices, 0, tc);
            }
            return true;
        }

        /// <summary>该 clip 的 mask 绘制借用纹理：第一个属于该 clip 且页纹理非 null 的段的页纹理（无则 null → 不画 mask）。</summary>
        private Texture2D? FindClipTexture(int clipIndex)
        {
            SkeletalSegment[] segs = _frame.SegmentArray;
            for (int i = 0; i < _frame.SegmentCount; i++)
                if (segs[i].ClipIndex == clipIndex && segs[i].PageTexture != null) return segs[i].PageTexture;
            return null;
        }

        /// <summary>P3a-2b 纯函数：是否启用 stencil clipping = StencilEnabled && 当前 RT 深度模板格式为 Depth24Stencil8（无头可断言）。</summary>
        public static bool ShouldUseClipStencil(bool stencilSettingEnabled, DepthFormat currentTargetDepthFormat)
            => stencilSettingEnabled && currentTargetDepthFormat == DepthFormat.Depth24Stencil8;

        private static DepthFormat CurrentTargetDepthStencilFormat(GraphicsDevice gd)
        {
            RenderTargetBinding[] rts = gd.GetRenderTargets();
            if (rts == null || rts.Length == 0) return DepthFormat.None;
            return rts[0].RenderTarget is RenderTarget2D rt ? rt.DepthStencilFormat : DepthFormat.None;
        }

        // ==================== P4：动态缓冲管理 / 统计累计 ====================

        /// <summary>
        /// 高水位容量策略（纯函数，可无头断言）：current 容量已 ≥ required 则不变；否则从 max(current, minimum) 起按 2 倍增长到 ≥ required。
        /// 例：required=100,current=0,minimum=256 → 256；required=600,current=256,minimum=256 → 1024。
        /// </summary>
        public static int NextDynamicCapacity(int required, int current, int minimum = 256)
        {
            if (required <= 0) return Math.Max(current, 0);
            int cap = Math.Max(current, Math.Max(minimum, 0));
            if (cap >= required) return cap;
            if (cap <= 0) cap = 1;
            while (cap < required)
            {
                long next = (long)cap * 2;
                if (next > int.MaxValue) { cap = required; break; }
                cap = (int)next;
            }
            return cap;
        }

        /// <summary>确保动态缓冲存在且容量足够（按 device 缓存；设备变化或容量不足才重建；失败→一次告警+回退旧路径）。</summary>
        private bool EnsureDynamicBuffers(GraphicsDevice gd, int vertexCount, int indexCount)
        {
            if (_dynamicBufferDevice != null && !ReferenceEquals(_dynamicBufferDevice, gd)) DisposeDynamicBuffers();
            bool hasBuffers = _dynamicVertexBuffer != null && _dynamicIndexBuffer != null;
            int newVCap = NextDynamicCapacity(vertexCount, _dynamicVertexCapacity, 256);
            int newICap = NextDynamicCapacity(indexCount, _dynamicIndexCapacity, 384);
            if (hasBuffers && newVCap == _dynamicVertexCapacity && newICap == _dynamicIndexCapacity) return true;
            int oldVCap = _dynamicVertexCapacity, oldICap = _dynamicIndexCapacity;
            try
            {
                var newVB = new DynamicVertexBuffer(gd, SkeletalVertex.Layout, newVCap, BufferUsage.WriteOnly);
                var newIB = new DynamicIndexBuffer(gd, IndexElementSize.SixteenBits, newICap, BufferUsage.WriteOnly);
                DisposeDynamicBuffers();
                _dynamicVertexBuffer = newVB;
                _dynamicIndexBuffer = newIB;
                _dynamicBufferDevice = gd;
                _dynamicVertexCapacity = newVCap;
                _dynamicIndexCapacity = newICap;
                _vertexBufferAllocations++;
                _indexBufferAllocations++;
                if (hasBuffers)
                {
                    if (newVCap != oldVCap) _vertexBufferReallocations++;
                    if (newICap != oldICap) _indexBufferReallocations++;
                }
                return true;
            }
            catch (Exception ex)
            {
                DisposeDynamicBuffers();
                WarnOnce("dynamic-buffer", "[Skeletal] DynamicVertexBuffer/DynamicIndexBuffer 创建失败：" + ex.GetType().Name + ": " + ex.Message + "（本帧回退 DrawUserIndexedPrimitives）。");
                return false;
            }
        }

        /// <summary>每帧把有效前缀（VertexCount/IndexCount）整批 SetData 到动态缓冲（Discard；不 new 临时数组）。</summary>
        private void UploadDynamicBuffers(GraphicsDevice gd)
        {
            int vc = _frame.VertexCount;
            int ic = _frame.IndexCount;
            _dynamicVertexBuffer!.SetData(0, _frame.VertexArray, 0, vc, SkeletalVertex.SizeInBytes, SetDataOptions.Discard);
            _dynamicIndexBuffer!.SetData(0, _frame.IndexArray, 0, ic, SetDataOptions.Discard);
            _bufferUploads += 2;
            _uploadedVertexBytes += (long)vc * SkeletalVertex.SizeInBytes;
            _uploadedIndexBytes += (long)ic * 2;
        }

        /// <summary>释放动态缓冲并清空容量/设备绑定（设备切换/上传异常/Dispose 时）。</summary>
        private void DisposeDynamicBuffers()
        {
            try { _dynamicVertexBuffer?.Dispose(); } catch { /* 设备已释放 */ }
            try { _dynamicIndexBuffer?.Dispose(); } catch { /* 设备已释放 */ }
            _dynamicVertexBuffer = null;
            _dynamicIndexBuffer = null;
            _dynamicBufferDevice = null;
            _dynamicVertexCapacity = 0;
            _dynamicIndexCapacity = 0;
        }

        private void AccumulateStats()
        {
            _statFrames++;
            _statSkeletons += LastFrameSkeletons;
            _statVertices += Vertices;
            _statTriangles += Triangles;
            _statSegments += Segments;
            _statDrawCalls += DrawCalls;
            _statRebuiltMeshes += RebuiltMeshes;
            _statClipMaskDraws += ClipMaskDraws;
            _statAllocatedBytes += _lastFrameAllocatedBytes;
            _statDynamicDrawCalls += _lastFrameDynamicDrawCalls;
            _statDrawUserDrawCalls += _lastFrameDrawUserCalls;
            Stats = BuildStats();
        }

        private SkeletalRenderingStats BuildStats() => new SkeletalRenderingStats
        {
            LastFrameSkeletons = LastFrameSkeletons,
            LastFrameVertices = Vertices,
            LastFrameTriangles = Triangles,
            LastFrameSegments = Segments,
            LastFrameDrawCalls = DrawCalls,
            LastFrameRebuiltMeshes = RebuiltMeshes,
            LastFrameSkippedItems = SkippedDrawItems,
            LastFrameOversizedMeshItems = OversizedMeshItems,
            LastFrameClipMaskCount = ClipMaskCount,
            LastFrameClippedSegments = ClippedSegments,
            LastFrameClipMaskDraws = ClipMaskDraws,
            LastFrameClipFallback = ClipFallback,
            LastFrameClipFallbackSegments = ClipFallbackSegments,
            LastFrameNestedClipsIgnored = NestedClipsIgnored,
            LastFrameInvalidClipRanges = InvalidClipRanges,
            LastFrameUsedDynamicBuffers = _lastFrameUsedDynamicBuffers,
            LastFrameDynamicDrawCalls = _lastFrameDynamicDrawCalls,
            LastFrameDrawUserCalls = _lastFrameDrawUserCalls,
            LastFrameAllocatedBytes = _lastFrameAllocatedBytes,
            Frames = _statFrames,
            Skeletons = _statSkeletons,
            Vertices = _statVertices,
            Triangles = _statTriangles,
            Segments = _statSegments,
            DrawCalls = _statDrawCalls,
            RebuiltMeshes = _statRebuiltMeshes,
            ClipMaskDraws = _statClipMaskDraws,
            AllocatedBytes = _statAllocatedBytes,
            DynamicBuffersAvailable = _dynamicVertexBuffer != null && _dynamicIndexBuffer != null,
            VertexBufferCapacity = _dynamicVertexCapacity,
            IndexBufferCapacity = _dynamicIndexCapacity,
            VertexBufferBytes = _dynamicVertexCapacity * SkeletalVertex.SizeInBytes,
            IndexBufferBytes = _dynamicIndexCapacity * 2,
            VertexBufferAllocations = _vertexBufferAllocations,
            IndexBufferAllocations = _indexBufferAllocations,
            VertexBufferReallocations = _vertexBufferReallocations,
            IndexBufferReallocations = _indexBufferReallocations,
            BufferUploads = _bufferUploads,
            UploadedVertexBytes = _uploadedVertexBytes,
            UploadedIndexBytes = _uploadedIndexBytes,
            DynamicDrawCalls = _statDynamicDrawCalls,
            DrawUserDrawCalls = _statDrawUserDrawCalls,
        };

        private Effect? EnsureEffect(GraphicsDevice gd)
        {
            if (_effect != null && ReferenceEquals(_effectDevice, gd)) return _effect;
            if (ReferenceEquals(_shaderFailedDevice, gd)) return null;

            _effect?.Dispose();
            _effect = null;
            _effectDevice = null;

            Effect? created = SkeletalShaderAssets.TryCreateEffect(gd, out string? error);
            if (created == null)
            {
                _shaderFailedDevice = gd;
                WarnOnce("shader-load", $"[Skeletal] 内置骨骼着色器加载失败：{error}（保留图层链，跳过骨架绘制）。");
                return null;
            }

            _effect = created;
            _effectDevice = gd;
            _shaderFailedDevice = null;
            return _effect;
        }

        private static SamplerState ResolveSamplerState(SkeletalSamplerMode mode) => mode switch
        {
            SkeletalSamplerMode.PointClamp => SamplerState.PointClamp,
            SkeletalSamplerMode.LinearClamp => SamplerState.LinearClamp,
            _ => SpriteRenderConfiguration.DefaultSamplerState, // 引擎当前默认（默认 PointClamp）
        };

        private void ResetStats()
        {
            LastFrameSkeletons = 0;
            Vertices = 0;
            Triangles = 0;
            Segments = 0;
            DrawCalls = 0;
            RebuiltMeshes = 0;
            SkippedDrawItems = 0;
            OversizedMeshItems = 0;
            ClipMaskCount = 0;
            ClippedSegments = 0;
            ClipMaskDraws = 0;
            ClipFallback = false;
            ClipFallbackSegments = 0;
            NestedClipsIgnored = 0;
            InvalidClipRanges = 0;
            _lastFrameUsedDynamicBuffers = false;
            _lastFrameDynamicDrawCalls = 0;
            _lastFrameDrawUserCalls = 0;
            _lastFrameAllocatedBytes = 0;
        }

        private void WarnOnce(string key, string message)
        {
            if (_warned.Add(key)) DebugLog.Warn(message);
        }

        /// <summary>释放 Effect 与自有 SpriteBatch（若使用共享 SpriteBatch 不释放它）。</summary>
        public void Dispose()
        {
            try { _effect?.Dispose(); } catch { /* 设备已释放 */ }
            _effect = null;
            _effectDevice = null;
            try { _ownedBlitBatch?.Dispose(); } catch { /* 设备已释放 */ }
            _ownedBlitBatch = null;
            _ownedBlitDevice = null;
            DisposeDynamicBuffers();
            GC.SuppressFinalize(this);
        }
    }
}
