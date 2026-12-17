using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Rendering.Targets;
using System;

namespace StoneEngine.Rendering.Presentation
{
    /// <summary>
    /// 输出变换渲染器：把 HDR 线性场景（HalfVector4）→ tonemap → sRGB 编码 → LDR 纹理。
    /// <para>
    /// 为什么是独立图层（Order=260）而不是后处理链尾：tonemap 在 HDR 模式下是<b>强制步骤</b>，
    /// 而后处理链是用户可增删的可选集合；混在一起会导致"关掉后处理顺带关掉 tonemap → 画面过曝"。
    /// </para>
    /// <para>
    /// 位置：PostProcessing(250) 之后、UI(300) 之前。UI 拿到的已经是 LDR，
    /// 因此 UI/文字不会被曝光与曲线影响（这是 HDR 改造的回归红线）。
    /// </para>
    /// <para>
    /// 仅在 <see cref="RenderingSettings.IsHdrScene"/> = true 时注册；Legacy 路径完全不经过本渲染器。
    /// </para>
    /// </summary>
    public sealed class OutputTransformRenderer : IRenderer, IDisposable
    {
        private readonly SpriteBatch _spriteBatch;
        private readonly GraphicsDevice _graphicsDevice;
        private readonly EngineGame _game;

        private Effect? _tonemapEffect;
        private RenderTarget2D? _ldrTarget;
        private bool _loggedFirstFrame;

        // 幻影体：保证 OutputTransform 图层非空（RenderManager 跳过空层），与 PostProcessingRenderer 同构。
        private Node? _hostNode;
        private OutputTransformPass? _phantom;
        private Scene? _lastScene;

        internal OutputTransformRenderer(SpriteBatch spriteBatch, EngineGame game)
        {
            _spriteBatch = spriteBatch;
            _graphicsDevice = spriteBatch.GraphicsDevice;
            _game = game;

            _game.SceneStackChanged += OnSceneChanged;
            ReevaluatePhantom();
        }

        /// <summary>注入 tonemap Effect（由 RenderManager 在构造期加载 <c>tonemap.mgfxo</c> 后调用）。</summary>
        public void SetTonemapEffect(Effect effect)
        {
            _tonemapEffect = effect;
            DebugLog.Info("[OutputTransform] tonemap effect 注入：" + (effect != null ? "OK" : "失败（将透传 HDR 纹理）"));
        }

        /// <summary>诊断：tonemap Effect 是否已注入（自检用）。</summary>
        public bool HasTonemapEffect => _tonemapEffect != null;

        /// <summary>诊断：本渲染器是否已至少执行过一帧（自检用）。</summary>
        public bool HasRendered { get; private set; }

        /// <summary>诊断：已执行帧数（多相机/多遍时可据此判断是否重复执行）。</summary>
        public int RenderedFrames { get; private set; }

        // ---------- IRenderer ----------

        /// <summary>能否渲染指定对象（按精确渲染器类型匹配）。</summary>
        public bool CanRender(IRenderable<IRenderer> renderable)
            => renderable.GetMatchRendererType() == typeof(OutputTransformRenderer);

        /// <summary>渲染单个对象（委托给 BatchRender）。</summary>
        public IRenderInfo? Render(IRenderable<IRenderer> renderable, GameTime gameTime, IRenderInfo? input = null)
            => BatchRender(new[] { renderable }, gameTime, input);

        /// <summary>
        /// 全屏变换：读上游 HDR 场景纹理，tonemap + 编码后写入自有 LDR RT，并把它作为本层输出交给 UI。
        /// </summary>
        public IRenderInfo? BatchRender(IEnumerable<IRenderable<IRenderer>> renderables, GameTime gameTime, IRenderInfo? input)
        {
            if (input?.InputTexture == null || _tonemapEffect == null) return input;

            int width = input.InputTexture.Width;
            int height = input.InputTexture.Height;
            EnsureTarget(width, height);

            var gd = _graphicsDevice;
            gd.SetRenderTarget(_ldrTarget);
            gd.Clear(Color.Black);

            RenderingSettings settings = RenderingSettings.Current;
            HasRendered = true;
            RenderedFrames++;
            if (!_loggedFirstFrame)
            {
                _loggedFirstFrame = true;
                DebugLog.Info($"[OutputTransform] 首帧执行：{width}x{height} → tonemap={settings.Tonemap} exposure={settings.Exposure}");
            }
            _tonemapEffect.Parameters["TonemapParams"]?.SetValue(new Vector4(
                Math.Max(settings.Exposure, 0f),
                (float)settings.Tonemap,
                1f,   // 做 Linear→sRGB 编码（目标 RT 是普通 Color）
                0f));

            _spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.Opaque, SamplerState.LinearClamp,
                StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveDepthStencilState, StoneEngine.Rendering.Sprites.SpriteRenderConfiguration.EffectiveRasterizerState, _tonemapEffect);
            _spriteBatch.Draw(input.InputTexture, new Rectangle(0, 0, width, height), Color.White);
            _spriteBatch.End();

            // 返回自有 LDR RT：下游 UI 层据此绘制，且 BlitToScreen 只需纯拷贝。
            return new RenderInfo(gd, _ldrTarget, _ldrTarget, input.Camera);
        }

        private void EnsureTarget(int width, int height)
        {
            if (_ldrTarget != null && !_ldrTarget.IsDisposed
                && _ldrTarget.Width == width && _ldrTarget.Height == height
                && ReferenceEquals(_ldrTarget.GraphicsDevice, _graphicsDevice))
            {
                return;
            }

            _ldrTarget?.Dispose();
            // 每帧全屏覆盖，无需保留内容 → DiscardContents 更省带宽。
            _ldrTarget = RenderTargetFactory.Create(_graphicsDevice, width, height,
                SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.DiscardContents);
        }

        // ---------- 幻影体生命周期 ----------

        private void OnSceneChanged(object? sender, EventArgs e) => ReevaluatePhantom();

        /// <summary>当前活动 Scene 非空就挂上幻影体，保证本层恒非空、输出变换恒可执行。幂等。</summary>
        private void ReevaluatePhantom()
        {
            Scene? current = _game.Scenes.Current;
            if (current == null)
            {
                DetachPhantom();
                return;
            }
            if (ReferenceEquals(_lastScene, current) && _hostNode != null) return;

            DetachPhantom();
            _hostNode = current.CreateNode("__OutputTransformRenderer.PhantomHost__");
            _phantom = new OutputTransformPass();
            _hostNode.Components.Add(_phantom);
            _lastScene = current;
        }

        private void DetachPhantom()
        {
            if (_hostNode != null && _lastScene != null)
            {
                try { _lastScene.RemoveNode(_hostNode); } catch { }
                try { ((IEngineDisposable)_hostNode).Dispose(); } catch { }
            }
            _hostNode = null;
            _phantom = null;
            _lastScene = null;
        }

        /// <summary>释放自有 LDR RT（Effect 由 RenderManager / Content 管理，不在此释放）。</summary>
        public void Dispose()
        {
            DetachPhantom();
            _ldrTarget?.Dispose();
            _ldrTarget = null;
        }
    }
}
