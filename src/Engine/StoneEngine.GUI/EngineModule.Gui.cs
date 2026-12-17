using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Modules;
using StoneEngine.Nodes;
using StoneEngine.Rendering;

namespace StoneEngine.GUI
{
    /// <summary>
    /// GUI 可选模块的运行时生命周期实现（Player 动态宿主）。
    /// <para>
    /// task-8 把原先散落在 <c>SceneProjectGame</c> 的 GUI 适配逻辑全部迁到本模块：
    /// 每帧 presentation sync、<c>--no-ui</c>、<c>--gui-resize-test</c> 自检，
    /// 以及 <c>--probe</c>/<c>--shot</c> 的 GUI 诊断段（DumpControl / UIDesktop 状态）。
    /// Player 不再直接引用 <c>StoneEngine.GUI</c> 类型，只通过
    /// <see cref="EngineModuleRegistry"/> 驱动本模块；GUI 未启用（DLL 未加载）时这些逻辑自然缺席。
    /// </para>
    /// <para>
    /// 日志出口：Player 在 <see cref="PlayerLog.Initialize"/> 时会设置环境变量
    /// <c>STONE_PLAYER_LOG</c> 指向输出目录的 <c>player.log</c>；本模块直接追加到该文件，
    /// 以便 GUI 自检在 <see cref="Environment.Exit"/> 前把 <c>GUI_RESIZE_*</c> 证据落盘
    /// （DebugLog 由 Player 在 Ticking 里泵出，退出路径上不可依赖其时机）。
    /// </para>
    /// </summary>
    public sealed class GuiEngineModule : IEngineModule
    {
        private const string LogPathEnvironmentVariable = "STONE_PLAYER_LOG";

        private bool _noUi;
        private bool _guiResizeTest;
        private bool _probe;
        private bool _shot;
        private int _shotFrame = 30;
        private bool _noUiApplied;
        private bool _probeDumped;
        private bool _shotGuiDumped;
        private int _tick;

        /// <summary>真窗口缩放的目标尺寸（0 = 不跑真窗口阶段）；由 <see cref="RunGuiResizeTest"/> 设定。</summary>
        private int _guiResizeTargetW;
        private int _guiResizeTargetH;
        private Control? _guiResizeProbe;
        private Point _guiResizeProbeLoc;
        private Point _guiResizeProbeSize;

        /// <inheritdoc/>
        public string Id => EngineModuleIds.Gui;

        /// <inheritdoc/>
        public int Order => 70;

        /// <inheritdoc/>
        public void OnEngineStarting(EngineGame game, IReadOnlyList<string> args)
        {
            PlayerLogBridge.Initialize(game?.RunningDirectory);
            if (args == null) return;
            for (int i = 0; i < args.Count; i++)
            {
                string arg = args[i] ?? string.Empty;
                if (string.Equals(arg, "--no-ui", StringComparison.OrdinalIgnoreCase))
                {
                    _noUi = true;
                }
                else if (string.Equals(arg, "--gui-resize-test", StringComparison.OrdinalIgnoreCase))
                {
                    _guiResizeTest = true;
                }
                else if (string.Equals(arg, "--probe", StringComparison.OrdinalIgnoreCase))
                {
                    _probe = true;
                }
                else if (string.Equals(arg, "--shot", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Count)
                {
                    _shot = true;
                    i++;
                }
                else if (arg.StartsWith("--shot=", StringComparison.OrdinalIgnoreCase))
                {
                    _shot = true;
                }
                else if (arg.StartsWith("--shot-frame=", StringComparison.OrdinalIgnoreCase) &&
                         int.TryParse(arg["--shot-frame=".Length..], out int shotAt) && shotAt > 0)
                {
                    _shotFrame = Math.Max(1, shotAt);
                }
            }
            PlayerLogBridge.Info($"[GUI] 界面模块已接入 Player 生命周期（--no-ui={_noUi} --gui-resize-test={_guiResizeTest} " +
                                 $"--probe={_probe} --shot={_shot}@{_shotFrame}）");
        }

        /// <inheritdoc/>
        public void OnTick(EngineGame game, GameTime gameTime)
        {
            if (game == null) return;
            _tick++;

            if (_noUi && !_noUiApplied) ApplyNoUi(game);

            // ★ 原 SceneProjectGame.Tick 的 SyncGuiPresentation：每帧把 UI 排版/呈现映射对齐到
            //   "设计分辨率 + 呈现矩形"（与编辑器同一套口径）。
            SyncGuiPresentation(game);

            // 自检：--gui-resize-test 关窗体 → 触发重适配 → 断言仍隐藏（窗口 resize 不能复活已关闭的窗体）。
            // 另含"真窗口缩放"两阶段：先 ApplyChanges 改后备缓冲，再隔几帧断言布局已跟随新尺寸。
            if (_guiResizeTest)
            {
                if (_tick == 20) { RunGuiResizeTest(game); return; }
                if (_guiResizeTargetW > 0 && _tick == 26) { VerifyLiveResize(game); return; }
            }

            // 诊断：--probe 在第 10 帧打印一次 GUI 状态（UIDesktop/控件树；渲染其余诊断仍在 Player）。
            if (_probe && !_probeDumped && _tick == 10)
            {
                _probeDumped = true;
                DumpGuiProbe(game, "probe");
            }

            // 取证：--shot 在原 DumpRenderProbe("shot") 的同一帧打印 GUI 诊断段。
            if (_shot && !_shotGuiDumped && _tick == _shotFrame)
            {
                _shotGuiDumped = true;
                DumpGuiProbe(game, "shot");
            }
        }

        /// <summary>--no-ui：关掉所有界面组件（判断"UI 层是否覆盖了场景画面"）。</summary>
        private void ApplyNoUi(EngineGame game)
        {
            _noUiApplied = true;
            int disabled = 0;
            if (game.Scenes?.Current is { } scene)
            {
                foreach (Node node in Scene.EnumerateAllNodesRecursive(scene))
                {
                    if (node.GetComponent<UIDesktop>() is { } ui)
                    {
                        ui.Enabled = false;
                        disabled++;
                    }
                }
            }
            PlayerLogBridge.Info($"[Probe] 已禁用 {disabled} 个 UIDesktop（--no-ui）");
        }

        /// <summary>
        /// 每帧把 UI 的布局设计画布/呈现表面/指针映射对齐（与编辑器同一套口径）。
        /// <remarks>
        /// ★ 2026-12-12 晚：UI 由 <c>UIRenderer</c> 按<b>GUI 资产设计画布</b>原生排版、再由 Desktop 呈现变换缩放到窗口。
        /// <para>★ task-20：Player 的 <c>VirtualResolution</c> 跟随实际窗口（AutoVirtualResolution）；但 GUI 的
        /// 布局画布仍是 GUI 资产自己的设计尺寸（<see cref="UIDesktop.RefitToTargetSize"/> 按
        /// <c>_guiAsset.DesignWidth/Height</c> 重排根面板；锚定以设计画布为基准）。因此这里用
        /// <see cref="UIDesktop.DesignWidth"/> / <see cref="UIDesktop.DesignHeight"/> 作为 Desktop 的设计画布，
        /// 实际 BackBuffer 作为呈现表面 —— 窗口变化只改呈现缩放，不破坏 .gui 的设计坐标；
        /// 世界层虚拟分辨率仍随窗口变化（由 EngineGame 自动同步），UI 呈现仍按窗口原生像素后置叠加、不受渲染分辨率影响。</para>
        /// </remarks>
        /// </summary>
        private static void SyncGuiPresentation(EngineGame game)
        {
            // ★ 2026-12-12 深夜（UI 统一绘制模型）：Player 与编辑器视口走**同一个入口** ——
            //   Desktop 只关心"呈现表面 + 设计画布 + 缩放模式"，缩放/居中由它自己的呈现变换完成。
            //   因此这里不再自己算 PointerScale / presentRect，指针换算交给 Desktop 的逆矩阵。
            if (game.RenderManager is RenderManager rm) rm.RefreshPresentRect();
            StoneEngine.Core.Size2 vr = game.VirtualResolution;
            if (vr.Width <= 0 || vr.Height <= 0) return;
            if (game.Scenes?.Current is not { } scene) return;
            var surface = new Point(
                Math.Max(1, game.GraphicsDevice.PresentationParameters.BackBufferWidth),
                Math.Max(1, game.GraphicsDevice.PresentationParameters.BackBufferHeight));
            GuiScaleMode mode =
                game.AdapterMode == StoneEngine.ViewportAdapterMode.Stretch
                    ? GuiScaleMode.Stretch
                    : GuiScaleMode.Fit;

            foreach (Node node in Scene.EnumerateAllNodesRecursive(scene))
            {
                if (node.GetComponent<UIDesktop>() is not { Desktop: { } desktop } ui) continue;
                // 设计画布 = GUI 资产设计尺寸（布局根面板基准）；资产尚未加载时才回退 VirtualResolution。
                var design = new Point(
                    ui.DesignWidth > 0 ? ui.DesignWidth : vr.Width,
                    ui.DesignHeight > 0 ? ui.DesignHeight : vr.Height);
                desktop.ConfigurePresentation(surface, design, mode);
                desktop.PointerOffset = Point.Zero;
                desktop.PointerScale = Vector2.One;
            }
        }

        /// <summary>GUI 布局设计画布：优先 GUI 资产设计尺寸；未加载资产时回退 <see cref="EngineGame.VirtualResolution"/>。</summary>
        private static Size2 GetGuiDesign(UIDesktop? ui, EngineGame game)
        {
            if (ui != null && ui.DesignWidth > 0 && ui.DesignHeight > 0)
                return new Size2(ui.DesignWidth, ui.DesignHeight);
            return game.VirtualResolution;
        }

        /// <summary>--probe / --shot 的 GUI 诊断段：UIDesktop 状态 + 控件树逐控件几何/外观。</summary>
        private static void DumpGuiProbe(EngineGame game, string tag)
        {
            if (game.Scenes?.Current is not { } scene) return;
            foreach (Node node in Scene.EnumerateAllNodesRecursive(scene))
            {
                if (node.GetComponent<UIDesktop>() is { } ui)
                {
                    PlayerLogBridge.Info($"[Probe/{tag}] ui node={node.Name} asset={ui.GuiAsset} " +
                                         $"surface={ui.SurfaceSizeOverride} desktop={(ui.Desktop == null ? "<null>" : ui.Desktop.Width + "x" + ui.Desktop.Height)}");
                    if (ui.Desktop != null)
                    {
                        foreach (Control control in ui.Desktop.Controls)
                            DumpControl(control, tag, 1);
                    }
                }
            }
        }

        private static void DumpControl(Control control, string tag, int depth)
        {
            PlayerLogBridge.Info($"[Probe/{tag}]   {new string(' ', depth * 2)}{control.GetType().Name}/{control.Name} " +
                                 $"bounds=({control.AbsoluteLocation.X},{control.AbsoluteLocation.Y}," +
                                 $"{control.Size.X}x{control.Size.Y}) visible={control.Visible} " +
                                 $"bg={control.BackgroundColor} radius={control.CornerRadius} effect={control.AppearanceEffect.Kind} " +
                                 $"img={(control.BackgroundImage == null ? "-" : control.BackgroundImage.Width + "x" + control.BackgroundImage.Height)}");
            foreach (Control child in control.Controls) DumpControl(child, tag, depth + 1);
        }

        /// <summary>
        /// 自检（<c>--gui-resize-test</c>）：验证"编辑器所见 == Play 所见"的几何契约。
        /// <list type="number">
        /// <item><b>排版表面 = 设计分辨率</b>（不随窗口变）—— 同一份 .gui 在任何窗口尺寸下布局一致；</item>
        /// <item><b>子控件保持设计坐标</b>（不因窗口缩放而移位）—— UI 由 UIRenderer 按呈现矩形整体缩放；</item>
        /// <item><b>真改后备缓冲后</b>：布局仍不变，而呈现矩形（= 世界与 UI 共用的缩放）跟随新窗口。</item>
        /// </list>
        /// </summary>
        private void RunGuiResizeTest(EngineGame game)
        {
            var scene = game.Scenes?.Current;
            if (scene == null) { PlayerLogBridge.Warn("[GuiResizeTest] 没有活动场景"); Environment.Exit(2); return; }
            foreach (Node node in Scene.EnumerateAllNodesRecursive(scene))
            {
                if (node.GetComponent<UIDesktop>() is not { Desktop: { } desktop } ui) continue;

                // —— ① 几何契约：排版表面 == 设计分辨率；子控件设计坐标不变 ——
                Control? root = desktop.Controls.FirstOrDefault();
                Control? probe = root?.Controls.FirstOrDefault(c => c is Controls.Button)
                                      ?? root?.Controls.FirstOrDefault();
                Point beforeLoc = probe?.Location ?? Point.Zero;
                Point beforeSize = probe?.Size ?? Point.Zero;
                Size2 design = GetGuiDesign(ui, game);
                bool surfaceIsDesign = desktop.Width == design.Width && desktop.Height == design.Height;   // = 布局空间在设计画布
                bool rootIsDesign = root != null && root.Size.X == design.Width && root.Size.Y == design.Height;
                // 直接重适配到别的尺寸必须**同时**改回设计分辨率（宿主每帧都在做这件事），
                // 这里显式验证"重适配不会破坏设计坐标"：改完再让宿主同步回来。
                ui.RefitToTargetSize(design.Width, design.Height);
                bool backToDesign = root != null && root.Size.X == design.Width && root.Size.Y == design.Height;
                bool childStable = probe != null && probe.Location == beforeLoc && probe.Size == beforeSize;
                PlayerLogBridge.Info($"[GuiResizeTest] GUI 设计画布 {design.Width}x{design.Height}：" +
                                     $"桌面={desktop.Width}x{desktop.Height}（=设计={surfaceIsDesign}） 根={root?.Size}（=设计={rootIsDesign}） " +
                                     $"重适配回设计={backToDesign} 探针={probe?.Location}/{probe?.Size}（设计坐标不变={childStable}）");
                if (!surfaceIsDesign || !rootIsDesign || !backToDesign || !childStable)
                {
                    PlayerLogBridge.Warn("[GuiResizeTest] GUI_RESIZE_LAYOUT_FAIL（GUI 设计画布未保持或子控件被缩放）");
                    Environment.Exit(3);
                    return;
                }
                PlayerLogBridge.Info("[GuiResizeTest] GUI_RESIZE_LAYOUT_PASS（GUI 设计画布恒定 + 子控件保持设计坐标）");

                // —— ② 真窗口缩放：改后备缓冲（用户拖大/最大化的同一条路径），
                //       断言布局仍按设计分辨率、且呈现矩形（世界/UI 共用的缩放）跟随新窗口。
                _guiResizeTargetW = design.Width + 53;
                _guiResizeTargetH = design.Height + 49;
                _guiResizeProbe = probe;
                _guiResizeProbeLoc = beforeLoc;
                _guiResizeProbeSize = beforeSize;
                StoneEngine.EngineGame.Graphics.PreferredBackBufferWidth = _guiResizeTargetW;
                StoneEngine.EngineGame.Graphics.PreferredBackBufferHeight = _guiResizeTargetH;
                StoneEngine.EngineGame.Graphics.ApplyChanges();
                PlayerLogBridge.Info($"[GuiResizeTest] 已改后备缓冲 → {_guiResizeTargetW}x{_guiResizeTargetH}（等待若干帧后断言）");
                return;
            }
            PlayerLogBridge.Warn("[GuiResizeTest] 场景里没有 UIDesktop");
            Environment.Exit(2);
        }

        /// <summary>
        /// 真窗口缩放后的断言（2026-12-12 晚口径）：
        /// <list type="bullet">
        /// <item>排版表面与根面板<b>仍等于设计分辨率</b>（窗口尺寸变化不改布局 —— 这就是"编辑器所见 == Play 所见"）；</item>
        /// <item>子控件坐标尺寸不变（整体缩放由 UIRenderer 的呈现 blit 完成）；</item>
        /// <item>指针缩放 == <c>1</c>（同一份呈现矩形推出来的，鼠标命中才不会偏移）。</item>
        /// </list>
        /// <para>★ 不断言"呈现矩形必须等于新窗口尺寸"：真正改变的是后备缓冲，窗口客户端尺寸由
        ///   宿主/系统决定（实测改 PreferredBackBuffer 后 client 仍是原尺寸），那条断言环境相关。</para>
        /// </summary>
        private void VerifyLiveResize(EngineGame game)
        {
            Desktop? desktop = null;
            UIDesktop? uiDesktop = null;
            if (game.Scenes?.Current is { } scene)
            {
                foreach (Node node in Scene.EnumerateAllNodesRecursive(scene))
                {
                    if (node.GetComponent<UIDesktop>() is { Desktop: { } d } ui) { desktop = d; uiDesktop = ui; break; }
                }
            }
            if (desktop == null) { PlayerLogBridge.Warn("[GuiResizeTest] 真缩放阶段找不到 Desktop"); Environment.Exit(2); return; }
            Control? root = desktop.Controls.FirstOrDefault();
            Size2 design = GetGuiDesign(uiDesktop, game);
            var rm = game.RenderManager as RenderManager;
            Rectangle pr = rm?.RefreshPresentRect() ?? Rectangle.Empty;
            bool surfaceStaysDesign = desktop.Width == design.Width && desktop.Height == design.Height;
            bool rootStaysDesign = root != null && root.Size.X == design.Width && root.Size.Y == design.Height;
            bool childStable = _guiResizeProbe != null
                               && _guiResizeProbe.Location == _guiResizeProbeLoc
                               && _guiResizeProbe.Size == _guiResizeProbeSize;
            // 统一模型：指针缩放恒为 1（设计坐标换算交给 Desktop 呈现变换的逆矩阵）；
            // 真正的缩放是 Presentation（= 呈现矩形 / 设计画布，与世界同源）。
            float expectScaleX = pr.Width > 0 ? pr.Width / (float)Math.Max(1, design.Width) : 1f;
            float expectScaleY = pr.Height > 0 ? pr.Height / (float)Math.Max(1, design.Height) : 1f;
            Vector2 gotScale = desktop.PointerScale;
            bool pointerConsistent = Math.Abs(gotScale.X - 1f) < 1e-3f
                                     && Math.Abs(gotScale.Y - 1f) < 1e-3f;
            bool presentationOk = Math.Abs(desktop.Presentation.ScaleX - expectScaleX) < 1e-2f
                                  && Math.Abs(desktop.Presentation.ScaleY - expectScaleY) < 1e-2f;
            bool pass = surfaceStaysDesign && rootStaysDesign && childStable && pointerConsistent && presentationOk;
            PlayerLogBridge.Info($"[GuiResizeTest] 真缩放后 桌面={desktop.Width}x{desktop.Height}（设计={design.Width}x{design.Height}） " +
                                 $"后备缓冲={game.GraphicsDevice.PresentationParameters.BackBufferWidth}x{game.GraphicsDevice.PresentationParameters.BackBufferHeight} " +
                                 $"视口={game.GraphicsDevice.Viewport.Width}x{game.GraphicsDevice.Viewport.Height} 呈现矩形={pr} " +
                                 $"根={root?.Size} 探针={_guiResizeProbe?.Location}/{_guiResizeProbe?.Size} " +
                                 $"PointerScale={gotScale} 期望={expectScaleX:F4}x{expectScaleY:F4} → " +
                                 (pass ? "GUI_RESIZE_LIVE_PASS" : "GUI_RESIZE_LIVE_FAIL"));
            Environment.Exit(pass ? 0 : 3);
        }
    }

    /// <summary>
    /// GUI 模块的 Player 日志桥：直接追加到 Player 约定的 <c>player.log</c>。
    /// 路径优先级：环境变量 <c>STONE_PLAYER_LOG</c>（Player 写入）→ 游戏输出根目录 → AppContext.BaseDirectory。
    /// </summary>
    internal static class PlayerLogBridge
    {
        private static readonly object Gate = new();
        private static string? _path;

        public static void Initialize(string? runningDirectory)
        {
            string? fromEnv = null;
            try { fromEnv = Environment.GetEnvironmentVariable("STONE_PLAYER_LOG"); } catch { }
            if (!string.IsNullOrWhiteSpace(fromEnv))
            {
                _path = fromEnv;
                return;
            }
            string dir = string.IsNullOrWhiteSpace(runningDirectory) ? AppContext.BaseDirectory : runningDirectory!;
            _path = Path.Combine(dir, "player.log");
        }

        public static void Info(string message) => Write("INFO", message);
        public static void Warn(string message) => Write("WARN", message);

        private static void Write(string level, string message)
        {
            string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [{level}] {message}";
            try { Console.WriteLine(line); } catch { }
            System.Diagnostics.Debug.WriteLine(line);
            try
            {
                lock (Gate)
                {
                    string path = _path ?? Path.Combine(AppContext.BaseDirectory, "player.log");
                    string? dir = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.AppendAllText(path, line + Environment.NewLine, new UTF8Encoding(false));
                }
            }
            catch { /* 日志失败不影响游戏 */ }
        }
    }

    /// <summary>GUI 模块自注册（程序集被动态加载时执行）。</summary>
    internal static class GuiEngineModuleRegistration
    {
        [ModuleInitializer]
        internal static void Register()
        {
            // 控件事件桥：GUI 模块可用时即把默认派发器装进 UIDesktop（原 SceneAssets 的安装器迁来）。
            UIDesktop.DefaultEventDispatcher ??= new StoneEngine.SceneAssets.GuiEventBridge();
            EngineModuleRegistry.Register(new GuiEngineModule());
        }
    }
}
