using Microsoft.Xna.Framework;
using StoneEngine;
using StoneEngine.Components;
using StoneEngine.Core;
using StoneEngine.Rendering;
using System;
using System.Linq;

namespace StoneEngine.GUI
{
    /// <summary>
    /// UI 可渲染对象接口（仿 ISpriteRenderable 模式：
    /// RenderManager 以 IRenderable&lt;IRenderer&gt; 收集组件，中间接口用于解决接口不变性）。
    /// </summary>
    public interface IUIRenderable : IRenderable<IRenderer>
    {
        /// <summary>该组件持有的 UI 桌面（控件树根）。</summary>
        Desktop Desktop { get; }
    }

    /// <summary>
    /// UI 桌面桥接组件：把 WinForms 风格的 <see cref="Desktop"/> 控件库接入引擎新渲染管线与输入管线。
    /// </summary>
    /// <remarks>
    /// - 挂载方式：任意节点 AddComponent&lt;UIDesktop&gt;()（或节点树上挂一个专用 "UI" 节点）。
    /// - 渲染：以 RenderableComponent 形式被 RenderManager 收集到 RenderLayer.UI
    ///   （Order=300、直绘屏幕、不应用相机），由 <see cref="UIRenderer"/> 驱动 Desktop.Draw。
    /// - 更新：由 <see cref="UIInputLayer"/>（注册在 <see cref="IInputPipeline"/> 中）每帧驱动
    ///   Desktop.Update（输入采集/焦点/hover/事件派发），不再实现 IUpdateable。
    /// - 输入消费：UILayer 在 Desktop.Update 后根据焦点/hover/模态状态自动标记消费，
    ///   下层 GamePlayerLayer 通过过滤版查询方法获取未被消费的输入。
    /// - 生命周期：随所在节点/场景卸载而销毁；Dispose 时释放 Desktop 并从 UILayer 注销。
    /// </remarks>
    [UniqueComponent]
    [RequiredComponent(TargetNodeType = typeof(GUIDesktop))]
    public class UIDesktop : RenderableComponent<UIRenderer>, IUIRenderable
    {
        /// <summary>该组件驱动的 UI 桌面（控件树根）。在 Initialize 阶段创建。</summary>
        public Desktop Desktop { get; private set; }

        /// <summary>
        /// 控件树资产名（Content 下 <c>.gui.json</c>，JSON 资产）。空 = 空桌面，由代码构建。
        /// 资产在 Initialize 时经 IResourceManager 读取并构建。
        /// </summary>
        [SceneProperty(Category = "UI", Label = "界面资产", AssetType = ScenePropertyAssetType.Gui)]
        public string GuiAsset { get; set; } = string.Empty;

        /// <summary>
        /// 当前已加载 GUI 资产的设计画布宽（根面板/锚定的布局基准；0 = 资产未加载/空桌面）。
        /// <para>task-20 后 Player 的 <c>VirtualResolution</c> 跟随实际窗口；GUI 布局仍以资产设计画布
        /// 为基准、由 Desktop 呈现变换缩放到窗口（与编辑器预览同一口径），宿主据此设置 presentation。</para>
        /// </summary>
        public int DesignWidth => _guiAsset?.DesignWidth ?? 0;

        /// <summary>当前已加载 GUI 资产的设计画布高（0 = 资产未加载/空桌面）。</summary>
        public int DesignHeight => _guiAsset?.DesignHeight ?? 0;

        /// <summary>缓存所属场景引用，用于在 Dispose 时取消 StateChanged 订阅。</summary>
        private Scene _ownerScene;

        /// <summary>控件事件分发器（空 = 使用 <see cref="DefaultEventDispatcher"/>）。</summary>
        public IGuiEventDispatcher? EventDispatcher { get; set; }

        /// <summary>
        /// 进程级默认控件事件分发器：由 SceneAssets 的 <c>GuiEventBridge</c> 在模块初始化时设置
        /// （GUI 模块本身不依赖脚本/SceneAssets，避免循环引用）。
        /// </summary>
        public static IGuiEventDispatcher? DefaultEventDispatcher { get; set; }

        /// <summary>当前构建用的资产（窗口 resize 重新适配时按它重算设计变换）。</summary>
        private GuiTreeAsset? _guiAsset;

        /// <summary>数据节点 → 运行时控件映射（就地重新适配用，不重建树）。</summary>
        private readonly System.Collections.Generic.Dictionary<GuiNodeData, Control> _controlMap = new();

        /// <summary>当前资产使用的纹理解析器（PictureBox）。</summary>
        private GuiTextureResolver? _textureResolver;

        /// <summary>
        /// 编辑器视口表面尺寸（RT 像素；null = BackBuffer）。
        /// <para>★ 编辑器里 UI 绘制进视口 RT，必须按 RT 布局/命中；设置后触发 <see cref="Desktop.UpdateTransform"/>
        /// → 重新适配（不重建控件树）。Player 不设置。</para>
        /// </summary>
        public Point? SurfaceSizeOverride
        {
            get => Desktop?.SurfaceSizeOverride;
            set
            {
                if (Desktop != null) Desktop.SurfaceSizeOverride = value;
            }
        }

        /// <summary>
        /// 编辑器视口指针缩放（RT 像素 → 设计空间；null 语义等价于 1:1）。Player 不设置。
        /// <para>★ 表面 = 设计空间而指针来自面板像素时，必须靠它换算，否则命中整体偏移/缩放。</para>
        /// </summary>
        public Vector2 PointerScale
        {
            get => Desktop?.PointerScale ?? Vector2.One;
            set
            {
                if (Desktop != null) Desktop.PointerScale = value;
            }
        }

        public UIDesktop()
        {
            Layer = RenderLayer.UI;
            Order = 0;
            Depth = 0f;
            Visible = true;
        }

        protected override void InitializeCore()
        {
            base.InitializeCore();

            var game = MountNode?.OwnerScene?.Game;
            if (game == null)
            {
                throw new InvalidOperationException(
                    $"[UIDesktop] 初始化失败：节点尚未挂载到有效场景（MountNode.OwnerScene.Game 为 null）。" +
                    "请先通过 Scene.AddNode 将节点加入场景后再访问组件。");
            }

            Desktop = new Desktop(game);
            BuildAssetTree(game);
            // 窗口 resize / 设备重置 → 按新的 BackBuffer 尺寸重新适配设计分辨率（Fit/Stretch）。
            Desktop.LayoutChanged += OnDesktopLayoutChanged;
        Desktop.TextRasterFactorChanged += OnTextRasterFactorChanged;
        StoneEngine.Rendering.Text.FontLoader.UiRasterScale = MathF.Max(2f, Desktop.TextRasterFactor);

            // 懒注册 UIRenderer：RendererCollection 对同类型重复注册会抛异常，注册前去重。
            if (game.RenderManager is RenderManager renderManager)
            {
                if (!renderManager.Renderers.OfType<UIRenderer>().Any())
                {
                    renderManager.Renderers.Add(new UIRenderer(EngineGame.SpriteBatch));
                }
                // 获取已注册的 TextRenderer 实例，传给 Desktop 供文本控件使用
                Desktop.TextRenderer = renderManager.Renderers.OfType<StoneEngine.Rendering.Text.TextRenderer>().FirstOrDefault();
            }

            // 注册到 InputPipeline 的 UILayer：由 UILayer 每帧驱动 Desktop.Update + 输入消费。
            // StoneEngine 不引用 GUI 模块，所以 UI 层不会在 InputPipeline 构造时默认注册；
            // 这里保持原来的"懒注册"逻辑：首次需要时从 Game.InputPipeline 获取（找不到就 new + Register）。
            // 注：EngineGame / InputPipeline 不提供 UI 层属性式访问，这里通过接口通用 GetLayer<T>/RegisterLayer 工作。
            var pipeline = game.InputPipeline;
            UIInputLayer uiLayer = null;
            if (pipeline != null)
            {
                uiLayer = pipeline.GetLayer<UIInputLayer>();
                if (uiLayer == null)
                {
                    uiLayer = new UIInputLayer();
                    pipeline.RegisterLayer(uiLayer);
                }
                uiLayer.SetDesktop(Desktop);
            }
            else
            {
                System.Diagnostics.Debug.WriteLine(
                    "[UIDesktop] 引擎未注册 IInputPipelineInitializer，UI 输入将无法工作。" +
                    "请在游戏构造函数中注册：Services.AddService(typeof(IInputPipelineInitializer), new InputPipelineInitializer());");
            }

            // 订阅所属场景的状态变化：场景冻结/退出时从 UILayer 注销本 Desktop，
            // 恢复 Active 时重新注册。修复栈式场景切换（Scenes.Push）后，
            // 旧场景被 Freeze 但其 GUI 仍被全局 UIInputLayer 驱动更新的 Bug。
            _ownerScene = MountNode?.OwnerScene;
            if (_ownerScene != null)
            {
                _ownerScene.StateChanged += OnOwnerSceneStateChanged;
            }
        }

        /// <summary>按 <see cref="GuiAsset"/> 从资源管理器读取 .gui.json 并构建控件树。</summary>
        private EngineGame? _lastGame;

        private void BuildAssetTree(EngineGame game)
        {
            _lastGame = game;
            if (string.IsNullOrWhiteSpace(GuiAsset)) return;
            try
            {
                IResourceManager? rm = game.GetService<IResourceManager>();
                if (rm == null)
                {
                    DebugLog.Warn("[GUI] UIDesktop 界面资产无法加载：IResourceManager 未注册");
                    return;
                }
                string json = rm.Load<string>(GuiAsset);
                var warnings = new System.Collections.Generic.List<string>();
                _textureResolver = assetName => ResolveTexture(game, assetName);
                // 主题资产缓存与工程相关：资产热重载后重新解析。
                GuiThemes.ResetCache();
                // 字体资产解析：GUI 模块只认字节，宿主提供读取（.ttf/.otf 资产）。
                GuiFonts.FontBytesProvider = assetName =>
                {
                    try
                    {
                        return game.GetService<IResourceManager>()?.Load<byte[]>(assetName);
                    }
                    catch (Exception ex)
                    {
                        DebugLog.Warn($"[GUI] 字体资产《{assetName}》读取失败：{ex.GetType().Name}: {ex.Message}");
                        return null;
                    }
                };
                // 主题资产解析（.uith XML 文本；内置主题不需要走这里）。
                GuiThemes.ThemeTextProvider = themeName =>
                {
                    try
                    {
                        return game.GetService<IResourceManager>()?.Load<string>(themeName);
                    }
                    catch (Exception ex)
                    {
                        DebugLog.Warn($"[GUI] 主题资产《{themeName}》读取失败：{ex.GetType().Name}: {ex.Message}");
                        return null;
                    }
                };
                // 组合控件：按 canonical 名查 assets.json（候选 canonical / canonical.comc）。
                var templates = new GuiTemplateResolver(templateName =>
                {
                    foreach (string candidate in GuiComposite.NameCandidates(templateName))
                    {
                        try
                        {
                            string? text = rm.Load<string>(candidate);
                            if (!string.IsNullOrWhiteSpace(text)) return text;
                        }
                        catch
                        {
                            // 换下一个候选；最终由 GuiTemplateResolver 统一记“缺失”警告。
                        }
                    }
                    return null;
                });
                GuiTreeAsset? asset = GuiTreeSerializer.FromJson(json, warnings);
                _controlMap.Clear();
                Control? root = asset == null
                    ? null
                    : GuiTreeBuilder.Build(Desktop!, asset, warnings, _textureResolver, _controlMap,
                        GuiTreeBuilder.DefaultTransform(Desktop, asset), templates);
                _guiAsset = root == null ? null : asset;
                foreach (string warning in warnings) DebugLog.Warn(warning);
                if (root == null)
                    DebugLog.Warn($"[GUI] 界面资产《{GuiAsset}》未构建出控件树");
                else
                {
                    int compositeCount = _controlMap.Values.OfType<GuiCompositeInstance>().Count();
                    DebugLog.Info($"[GUI] 控件树《{GuiAsset}》构建成功：{Desktop!.Controls.Count()} 个根控件 / " +
                                  $"{CountControls(root)} 个控件" +
                                  (compositeCount > 0 ? $"（组合实例 {compositeCount}）" : string.Empty));
                }
                // 事件绑定：把资产 events 表挂到控件事件上（dispatcher 由 SceneAssets 提供）。
                GuiControlEvents.AttachAll(_controlMap, () => MountNode, EventDispatcher ?? DefaultEventDispatcher);
                // 数据绑定：源 = 组件 [SceneProperty]，每帧由 Desktop.Update/Draw 驱动。
                GuiBindings.AttachAll(Desktop, _controlMap, () => MountNode, _textureResolver);
                TwoWayDataBindingEngine.AttachAll(Desktop, _controlMap, () => MountNode);
            }
            catch (Exception ex)
            {
                DebugLog.Warn($"[GUI] 界面资产《{GuiAsset}》加载失败：{ex.GetType().Name}: {ex.Message}");
            }
        }

        private static int CountControls(Control control)
        {
            int count = 1;
            foreach (Control child in control.Controls) count += CountControls(child);
            return count;
        }

        /// <summary>
        /// 资源名 → 纹理（PictureBox 图片资产）。资源管理器未注册/资源缺失返回 null（控件按无图绘制），
        /// 不让一张图挂掉整棵控件树。
        /// </summary>
        private static Microsoft.Xna.Framework.Graphics.Texture2D? ResolveTexture(EngineGame game, string assetName)
        {
            if (string.IsNullOrWhiteSpace(assetName)) return null;
            try
            {
                return game.GetService<IResourceManager>()?.Load<Microsoft.Xna.Framework.Graphics.Texture2D>(assetName);
            }
            catch (Exception ex)
            {
                DebugLog.Warn($"[GUI] 图片资产《{assetName}》加载失败：{ex.GetType().Name}: {ex.Message}");
                return null;
            }
        }

        /// <summary>按 <see cref="GuiAsset"/> 重新构建桌面（编辑器改资产名/运行时热重载用）。</summary>
        public void ReloadGuiAsset()
        {
            if (Desktop == null) return;
            foreach (Control root in Desktop.Controls.ToList())
                Desktop.RemoveControl(root);
            _controlMap.Clear();
            _guiAsset = null;
            var game = MountNode?.OwnerScene?.Game;
            if (game == null) return;
            // ★ 必须先让资源管理器丢掉缓存：否则 Load<string> 拿到的还是旧 JSON（热重载/重新适配看着没生效）。
            try
            {
                game.GetService<IResourceManager>()?.Invalidate(GuiAsset);
            }
            catch (Exception ex)
            {
                DebugLog.Warn($"[GUI] 界面资产《{GuiAsset}》缓存失效失败：{ex.GetType().Name}: {ex.Message}");
            }
            BuildAssetTree(game);
        }

        /// <summary>
        /// 桌面尺寸变化（窗口 resize / 设备重置）：按新的 BackBuffer 尺寸重新适配设计分辨率。
        /// <para>就地重写布局（不重建控件树），保留文本输入/焦点/滚动等控件状态。</para>
        /// </summary>
        private void OnDesktopLayoutChanged(object? sender, EventArgs e)
        {
            if (Desktop != null) RefitToTargetSize(Desktop.Width, Desktop.Height);
        }
        /// <summary>
        /// 文本光栅倍率变化（呈现缩放跨过 2×/3×/4×）：调高字体基准光栅倍率并重建界面树。
        /// 只在整数档变化时触发，重建代价一次性（字形重新光栅化）。
        /// </summary>
        private void OnTextRasterFactorChanged(object? sender, EventArgs e)
        {
            float factor = MathF.Max(2f, Desktop.TextRasterFactor);
            if (MathF.Abs(StoneEngine.Rendering.Text.FontLoader.UiRasterScale - factor) < 0.01f) return;
            StoneEngine.Rendering.Text.FontLoader.UiRasterScale = factor;
            // 关键：GuiFonts 按字号缓存字体实例；不清缓存的话重建树仍拿旧倍率的字形（实测毫无变化）。
            GuiFonts.ResetCache();
            // 重建控件树：所有控件按新倍率重新解析字体（布局仍是设计坐标，不改变）。
            if (_guiAsset != null && _lastGame != null)
                BuildAssetTree(_lastGame);
        }

        /// <summary>
        /// 按指定目标尺寸重算并应用设计适配（Stretch）。
        /// <para>窗口 resize 内部使用；自检可传入目标尺寸验证换算，不影响真实窗口。</para>
        /// <para>
        /// ★ 只重写<b>几何</b>（位置/尺寸/字号/锚点），不重放资产里的 Visible / Enabled / Text / 颜色：
        /// 这些是<b>运行时状态</b>（例如玩家关掉的窗口、脚本改的文本），窗口尺寸一变就被资产默认值
        /// 冲回去 ⇒ "已关闭的窗口在窗口移动/改尺寸后又冒出来"。资产内容变更走
        /// <see cref="ReloadGuiAsset"/>（重建树），不靠 resize 这条路径。
        /// </para>
        /// </summary>
        public void RefitToTargetSize(int targetWidth, int targetHeight)
        {
            if (_guiAsset?.Root == null || Desktop == null || _controlMap.Count == 0) return;
            // ★ 唯一模式（<see cref="GuiDesignTransform.RuntimeMode"/>）= None（1:1）：
            //   UI 已改为「呈现后叠加」，绘制坐标空间就是呈现表面像素，所以这里<b>不做任何缩放</b>——
            //   控件位置/尺寸/字号全是真实像素，编辑器视口与 Player 逐像素一致。
            //   历史上这里写过 Fit（等比居中）与 Stretch（两轴铺满），两次都是"按表面排版、
            //   按别的空间绘制"的补偿，反而造成编辑器与 Player 的尺寸对不上（实测 0.869x vs 0.664x）。
            //   窗口尺寸变化只改表面尺寸，随动交给锚定（Anchor），UI 本身永不缩放。
            // ★ 2026-12-12 深夜（UI 统一绘制模型）：布局**永远在设计画布里**。
            //   根面板 = 设计画布尺寸；"放大到表面"由 Desktop 的呈现变换（_globalTransform）完成，
            //   与编辑器视口/GUI 编辑预览同一套坐标 ⇒ 三处画面只差窗口大小。
            GuiDesignTransform transform = new GuiDesignTransform(1f, 1f, 0f, 0f,
                _guiAsset.DesignWidth, _guiAsset.DesignHeight);
            // 诊断（控制台面板可见，不刷 stdout）：编辑器视口与 Player 的"设计→表面"系数必须可比，
            // 否则同一份资产在两边会得到不同的字号/固定像素尺寸（"看着几乎一样但对不上"的根因）。
            StoneEngine.Core.DebugLog.Info(
                $"[GUI适配] 设计画布 {_guiAsset.DesignWidth}x{_guiAsset.DesignHeight}（布局空间恒定），呈现表面 {targetWidth}x{targetHeight} " +
                $"scale={transform.ScaleX:F3}x{transform.ScaleY:F3}（uniform={transform.UniformScale:F3}）");
            GuiTreeBuilder.ApplyTree(_controlMap, _guiAsset, transform, _textureResolver,
                recaptureAnchors: true, layoutOnly: true);
        }

        /// <summary>
        /// 所属场景状态变化时同步 UIInputLayer 的 Desktop 引用：
        /// <list type="bullet">
        /// <item><see cref="SceneState.Active"/> / <see cref="SceneState.Frozen"/>：注册本 Desktop
        ///   （Frozen 为主动冻结，场景仍是当前场景，GUI 需保持激活以处理输入）。</item>
        /// <item><see cref="SceneState.Wait"/> / 其它状态：注销本 Desktop
        ///   （Wait 为 Push 被动冻结，场景非当前场景，GUI 不应穿透更新）。</item>
        /// </list>
        /// </summary>
        private void OnOwnerSceneStateChanged(object sender, SceneEventArgs e)
        {
            var game = _ownerScene?.Game;
            var uiLayer = game?.InputPipeline?.GetLayer<UIInputLayer>();
            if (uiLayer == null || Desktop == null) return;

            if (e.State == SceneState.Active || e.State == SceneState.Frozen)
            {
                uiLayer.SetDesktop(Desktop);
            }
            else
            {
                uiLayer.ClearDesktop(Desktop);
            }
        }

        protected override void Disposing(bool isDisposing)
        {
            // 取消场景状态订阅
            if (_ownerScene != null)
            {
                _ownerScene.StateChanged -= OnOwnerSceneStateChanged;
                _ownerScene = null;
            }

            if (Desktop != null)
            {
                Desktop.LayoutChanged -= OnDesktopLayoutChanged;
        Desktop.TextRasterFactorChanged -= OnTextRasterFactorChanged;
            }
            _controlMap.Clear();
            _guiAsset = null;

            // 从 UILayer 注销 Desktop 引用（仅当 UILayer 持有的是本 Desktop 时）
            var game = MountNode?.OwnerScene?.Game;
            game?.InputPipeline?.GetLayer<UIInputLayer>()?.ClearDesktop(Desktop);

            Desktop?.Dispose();
            Desktop = null;
            base.Disposing(isDisposing);
        }

        /// <summary>
        /// 补上基类被注释掉的失效通知：Visible 切换后必须让 RenderManager 重新收集。
        /// </summary>
        protected internal override void OnVisableChanged(object sender, EventArgs e)
        {
            base.OnVisableChanged(sender, e);
            InvalidateRenderManager();
        }

        protected internal override void OnRenderLayerChanged(object sender, EventArgs e)
        {
            base.OnRenderLayerChanged(sender, e);
            InvalidateRenderManager();
        }

        protected internal override void OnRenderOrderChanged(object sender, EventArgs e)
        {
            base.OnRenderOrderChanged(sender, e);
            InvalidateRenderManager();
        }

        private void InvalidateRenderManager()
        {
            if (MountNode?.OwnerScene?.Game?.RenderManager is RenderManager renderManager)
            {
                renderManager.Invalidate();
            }
        }
    }
}
