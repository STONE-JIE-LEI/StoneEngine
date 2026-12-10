using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using StoneEngine.Nodes;
using StoneEngine.Rendering.Targets;
using System;
using System.Collections.Generic;

namespace StoneEngine.Rendering.PostProcessing
{
    /// <summary>
    /// 后处理渲染器（全局单例）：挂在 <see cref="RenderLayer.PostProcessing"/>
    /// （order=250，位于 Lighting 与 UI 之间），读取上一图层（Lighting）累积出的
    /// "已打光场景 RT"，把它交给 <see cref="Effects"/> 集合里的后处理效果依次加工，
    /// 结果写到下游 RT，最终在 UI 层之前 blit 到屏幕（UI 不受后处理影响）。
    ///
    /// <para>
    /// <b>职责边界</b>：本类是纯调度器——它不认识 Bloom / Color Grading 等任何具体效果，
    /// 只做三件事：
    /// <list type="number">
    /// <item>按 <see cref="IPostProcessingEffect.Order"/> 升序取出启用的效果；</item>
    /// <item>用双缓冲 ping-pong 为每个效果准备 Source / Destination（中间效果写离屏 RT，
    ///       最后一个效果直接写本层 OutputTarget）；</item>
    /// <item>没有启用效果时透传早退（跳过拷贝，把输入直接交给下游）。</item>
    /// </list>
    /// 内置效果（Bloom / Color Grading）通过 <see cref="PostProcessingEffectCollection"/>
    /// 自动注册，与用户自定义效果走完全相同的执行路径。
    /// </para>
    ///
    /// 通过幻影可渲染体 <see cref="PostProcessingPass"/> 强制后处理桶非空
    /// （否则 RenderManager 会跳过空层）。
    /// </summary>
    public partial class PostProcessingRenderer : IRenderer, IDisposable
    {
        private readonly SpriteBatch _spriteBatch;
        private readonly GraphicsDevice _graphicsDevice;
        private readonly EngineGame _game;

        private Node _hostNode;
        private PostProcessingPass _phantom;
        private Scene _lastScene;

        // 链间 ping-pong 中间 RT：链上第 i 个（非最后一个）效果写 A/B 交替，
        // 最后一个效果直接写本层 OutputTarget。两个中间 RT 足以支撑任意长度的效果链。
        private RenderTarget2D _tempA;
        private RenderTarget2D _tempB;

        /// <summary>
        /// <summary>
        /// 后处理效果集合（内置 Bloom / Color Grading 已自动注册）。
        /// 自定义效果通过 <c>AddEffect(myEffect)</c> 注册；内置效果参数通过
        /// <c>PostProcessingEffectCollection.Bloom.Threshold</c> 等静态快捷属性读写。
        /// <para>★ 2026-12-02（P1）起为 <c>internal</c>：外部读用 <c>GetEffects()</c> /
        /// <c>GetEffect&lt;T&gt;()</c>，增删走 <c>AddEffect</c> / <c>RemoveEffect</c>
        /// —— 它们会维护排序缓存失效并触发 <c>Added/Removed/Cleared</c> 事件。</para>
        /// </summary>
        internal PostProcessingEffectCollection Effects { get; } = new PostProcessingEffectCollection();

        internal PostProcessingRenderer(SpriteBatch spriteBatch, EngineGame game)
        {
            _spriteBatch = spriteBatch;
            _graphicsDevice = spriteBatch.GraphicsDevice;
            _game = game;

            // 订阅场景切换事件，确保后处理桶在新场景里重新挂上幻影体。
            _game.SceneStackChanged += OnSceneChanged;
            // 构造时场景可能已加载（RenderManager 构造发生在 EngineGame.Initialize 期间），立即同步一次。
            ReevaluatePhantom();
        }

        // ---------- IRenderer ----------

        /// <summary>能否渲染指定对象（按精确渲染器类型匹配）。</summary>
        public bool CanRender(IRenderable<IRenderer> renderable)
            => renderable.GetMatchRendererType() == typeof(PostProcessingRenderer);

        /// <summary>渲染单个对象（委托给 BatchRender）。</summary>
        public IRenderInfo? Render(IRenderable<IRenderer> renderable, GameTime gameTime, IRenderInfo? input = null)
            => BatchRender(new[] { renderable }, gameTime, input);

        /// <summary>
        /// 批量后处理：从 input.InputTexture（已打光场景 RT）出发，
        /// 让 <see cref="Effects"/> 中启用的效果按 Order 依次加工，末尾写入 input.OutputTarget。
        /// 没有启用效果时透传早退（不写 output，把输入 RT 直接交给下游）。
        /// </summary>
        /// <param name="renderables">幻影体（不参与逐效果逻辑）。</param>
        /// <param name="gameTime">帧时间。</param>
        /// <param name="input">上游渲染信息。</param>
        /// <returns>下游渲染信息。</returns>
        public IRenderInfo? BatchRender(IEnumerable<IRenderable<IRenderer>> renderables, GameTime gameTime, IRenderInfo? input)
        {
            if (input?.InputTexture == null) return input;
            var gd = _graphicsDevice;
            var output = input.OutputTarget;

            // 后处理层 OutputToTexture=true 且非末层 → output 必为非空离屏 RT。
            // 极端兜底：若被当作末层（output=null），原样返回输入避免黑屏。
            if (output == null) return input;

            // 收集本帧要执行的效果（按 Order 升序、过滤 Enabled）
            var active = new List<IPostProcessingEffect>();
            foreach (var effect in Effects.Ordered)
            {
                if (effect.CanApply) active.Add(effect);
            }

            // 没有任何启用效果（AO 由 light.fx 处理，无需本层拷贝）→ 透传早退：
            // 不写 output，直接把"已打光场景 RT"作为本层结果交给下游 UI 层（跳过一次全屏 blit）。
            // ⚠️ 不能 return input——input.OutputTarget 是已 Clear 的空 RT，会导致下游黑屏。
            if (active.Count == 0)
            {
                if (input.InputTexture is RenderTarget2D srcRT)
                {
                    // ★ 必须带上 Camera：RenderManager 链式传递时会读 renderInfo.Camera，
                    //   漏掉它 ⇒ 下游全屏 blit 拿到 null 相机 ⇒ **整屏黑**（关掉所有效果必现）。
                    return new RenderInfo(gd, srcRT, srcRT, input.Camera);
                }
                return input;
            }

            EnsureTempTargets(input.InputTexture.Width, input.InputTexture.Height);

            // 依次执行效果：第 i 个效果的 Source 是上一个效果的输出；
            // 非最后效果写 A/B 交替的中间 RT，最后一个效果直接写本层 OutputTarget。
            Texture2D source = input.InputTexture;
            for (int i = 0; i < active.Count; i++)
            {
                bool isLast = i == active.Count - 1;
                var destination = isLast ? output : (i % 2 == 0 ? _tempA : _tempB);

                var context = new PostProcessingContext(_game, gd, _spriteBatch, gameTime, source, destination);
                active[i].OnLoad(context);   // 幂等：首次调用时执行一次 OnLoadCore
                active[i].Render(context);

                source = destination;
            }

            return new RenderInfo(gd, output, output, input.Camera);
        }

        /// <summary>
        /// 懒重建链间中间 RT：仅当尺寸变化才 Dispose 重建（防泄漏）。
        /// 尺寸与场景 RT（虚拟分辨率）一致，全链所有中间 Pass 共用。
        /// </summary>
        /// <param name="width">场景宽。</param>
        /// <param name="height">场景高。</param>
        private void EnsureTempTargets(int width, int height)
        {
            if (_tempA != null && _tempA.Width == width && _tempA.Height == height)
                return;

            _tempA?.Dispose();
            _tempB?.Dispose();
            _tempA = RenderTargetFactory.Create(_graphicsDevice, width, height, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
            _tempB = RenderTargetFactory.Create(_graphicsDevice, width, height, SurfaceFormat.Color, DepthFormat.None, 0, RenderTargetUsage.PreserveContents);
        }

        // ---------- 幻影可渲染体生命周期（仿 Light2DRenderer.AmbientVirtualLight）----------

        private void OnSceneChanged(object? sender, EventArgs e) => ReevaluatePhantom();

        /// <summary>
        /// 只要当前活动 Scene 非空就挂上幻影体（后处理不依赖任何业务对象/灯光），
        /// 保证后处理桶恒非空、效果恒可执行。幂等。
        /// </summary>
        private void ReevaluatePhantom()
        {
            Scene? current = _game.Scenes.Current;
            if (current == null)
            {
                DetachPhantom();
                return;
            }
            if (_lastScene == current && _hostNode != null) return; // 已挂好，无需重复

            DetachPhantom();
            _hostNode = current.CreateNode("__PostProcessingRenderer.PhantomHost__");
            _phantom = new PostProcessingPass();
            _hostNode.Components.Add(_phantom);
            _lastScene = current;
        }

        private void DetachPhantom()
        {
            if (_hostNode != null && _lastScene != null)
            {
                try { _lastScene.RemoveNode(_hostNode); } catch { }
                try { ((StoneEngine.Core.IEngineDisposable)_hostNode).Dispose(); } catch { }
            }
            _hostNode = null;
            _phantom = null;
            _lastScene = null;
        }

        // ---------- 释放 ----------

        /// <summary>释放：取消场景订阅、摘除幻影节点、释放中间 RT 与自定义效果（内置效果为静态单例不释放）。</summary>
        public void Dispose()
        {
            _game.SceneStackChanged -= OnSceneChanged;
            DetachPhantom();
            Effects.DisposeCustom();
            _tempA?.Dispose();
            _tempB?.Dispose();
            GC.SuppressFinalize(this);
        }
    }
}
