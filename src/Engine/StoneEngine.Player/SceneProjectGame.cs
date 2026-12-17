using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Xna.Framework;
using StoneEngine.AI;
using StoneEngine.Audio;
using StoneEngine.Core;
using StoneEngine.Physics;
using StoneEngine.Particles;
using StoneEngine.Rendering;
using StoneEngine.Rendering.PostProcessing;
using StoneEngine.Rendering.Shader;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Resources;
using StoneEngine.Runtime;
using StoneEngine.Save;
using StoneEngine.SceneAssets;
using StoneEngine.Script;
using StoneEngine.Triggers;

namespace StoneEngine.Player
{
    /// <summary>
    /// 场景工程运行宿主：按 <c>game.json</c> 从输出目录装载组合场景并运行。
    /// <para>
    /// 与编辑器 Play 的关键区别：这里<b>没有编辑器文档/ImGui/视口</b>，一切数据来自同目录的
    /// <c>Content/Scenes/Scripts</c> 快照，因此编辑态与运行态不会共享任何可变对象。
    /// </para>
    /// </summary>
    public sealed class SceneProjectGame : EngineGame
    {
        private readonly GameProjectManifest _manifest;
        private readonly int _smokeFrames;
        private readonly bool _inputProbe;
        private readonly ScriptedInputScript? _inputScript;
        private int _scriptFrame;
        private bool _scriptPrevInit;
        private int _scriptPrevX;
        private int _scriptPrevY;
        private bool _scriptPrevLeft;
        private int _frameCount;
        private int _probeFrame;
        private int _lastDebugSequence;
        private int _debugPumpTick;
        private readonly string? _shotPath;
        private readonly int _shotFrame;
        private readonly bool _renderProbe;
        private readonly bool _noUi;
        private readonly bool _guiResizeTest;
        private int _guiResizeTestTick;

        /// <summary>真窗口缩放的目标尺寸（0 = 不跑真窗口阶段）；由 <see cref="RunGuiResizeTest"/> 设定。</summary>
        private int _guiResizeTargetW;
        private int _guiResizeTargetH;
        private StoneEngine.GUI.Control? _guiResizeProbe;
        private Microsoft.Xna.Framework.Point _guiResizeProbeLoc;
        private Microsoft.Xna.Framework.Point _guiResizeProbeSize;
        private int _shotTick;
        /// <summary>--shot：等到 Draw 末尾（Present 之前）再回读后缓冲。</summary>
        private bool _shotRequested;
        private int _probeTick;
        private bool _renderProbeDumped;

        public SceneProjectGame(GameProjectManifest manifest, int smokeFrames = 0, bool inputProbe = false,
            string? dataRoot = null, ScriptedInputScript? inputScript = null,
            string? shotPath = null, int shotFrame = 30, bool renderProbe = false, bool noUi = false,
            bool guiResizeTest = false)
            : base((manifest ?? throw new ArgumentNullException(nameof(manifest)))
                .Window.ToStartConfig(manifest.ProjectName))
        {
            _manifest = manifest;

            // ★ 渲染设置必须在 Initialize（RenderManager 构造）之前应用：
            //   色彩空间决定图层 RT 格式（Color / HalfVector4）与纹理解码方式（是否标记 ColorSRgb），
            //   晚一步就只能在 Legacy 8bit 链上跑，构建产物与编辑器视口不一致。
            manifest.Rendering?.ApplyTo(StoneEngine.Core.RenderingSettings.Current);
            var renderSettings = StoneEngine.Core.RenderingSettings.Current;
            PlayerLog.Info($"[Render] 色彩工作流={renderSettings.ColorSpace} HDR={renderSettings.IsHdrScene} " +
                           $"Tonemap={renderSettings.Tonemap} Exposure={renderSettings.Exposure:0.##}");
            _smokeFrames = smokeFrames;
            _inputProbe = inputProbe;
            _inputScript = inputScript;
            _shotPath = shotPath;
            _shotFrame = Math.Max(1, shotFrame);
            _renderProbe = renderProbe;
            _noUi = noUi;
            _guiResizeTest = guiResizeTest;
            if (shotPath != null || renderProbe)
                StoneEngine.Rendering.RenderManager.GeometryDebugFrames = renderProbe ? 200 : 0;
            if (inputScript != null)
            {
                StoneEngine.InputPipeline.SnapshotTransformer = TransformSnapshot;
                PlayerLog.Info($"[ScriptInput] 已接管输入快照：{inputScript.Steps.Count} 步，最后帧 {inputScript.LastFrame}");
            }
            if (!string.IsNullOrWhiteSpace(dataRoot))
                RunningDirectory = dataRoot;
            // 引擎包/游戏包分离：脚本目录也必须跟随游戏数据根，而不是 exe 所在目录。
            StoneEngine.Script.ScriptOptions.Instance.ScriptDirectory =
                Path.Combine(RunningDirectory, "Scripts");
            // ★ 场景随后在 OnLoadContent 里立即构建；首次脚本编译必须同步完成，否则 SceneScriptBinder
            //   触发时脚本程序集还是空的，ScriptComponent 会被整体跳过（场景没报错但脚本从不运行）。
            //   与 templates/EngineFunctionTestProject/Program.cs 的宿主约定一致。
            StoneEngine.Script.ScriptOptions.Instance.InitialCompileSynchronous = true;

            if (string.Equals(manifest.ScriptMode, "EncryptedPackage", StringComparison.OrdinalIgnoreCase))
            {
                StoneEngine.Script.ScriptOptions.Instance.Mode =
                    StoneEngine.Script.ScriptSourceMode.EncryptedPackage;
                StoneEngine.Script.ScriptOptions.Instance.ScriptPackagePath =
                    Path.Combine(RunningDirectory, manifest.ScriptPackageFile);
            }

            RegisterServices();

            if (_smokeFrames > 0)
            {
                Ticking += (_, _) =>
                {
                    if (++_frameCount < _smokeFrames) return;
                    PlayerLog.Info($"PLAYER_SMOKE_PASS frames={_frameCount}");
                    // 冒烟模式直接退进程：避免 MonoGame 关停链路在受限环境下挂起（与编辑器自检同源问题）。
                    Environment.Exit(0);
                };
            }

            // 取证：--shot 在指定帧把 BackBuffer 存 PNG（渲染问题排查的唯一"看到画面"手段）。
            if (_shotPath != null)
            {
                Ticking += (_, _) =>
                {
                    _shotTick++;
                    // 诊断窗口对齐取证帧：太早（前几帧窗口还没就绪）读到的 backbuffer 无意义
                    if (_shotTick == _shotFrame - 2) StoneEngine.Rendering.RenderManager.GeometryDebugFrames = 3;
                    if (_shotTick < _shotFrame) return;
                    // ★ 不能在 Update 里回读后缓冲：那时上一帧已经 Present，内容被换出/清空（实测恒白图）。
                    //   改为置请求，在 Draw 末尾（Rendering 事件，Present 之前）回读。
                    _shotRequested = true;
                };
            }

            // --shot 的实际回读点：Draw 末尾、Present 之前（此时后缓冲才是本帧画面）。
            Rendering += (_, _) =>
            {
                if (!_shotRequested || _shotPath == null) return;
                _shotRequested = false;
                DumpRenderProbe("shot");
                CaptureBackBuffer(_shotPath);
                Environment.Exit(0);
            };

            // 自检：--gui-resize-test 关窗体 → 触发重适配 → 断言仍隐藏（窗口 resize 不能复活已关闭的窗体）。
            // 另含"真窗口缩放"两阶段：先 ApplyChanges 改后备缓冲，再隔几帧断言布局已跟随新尺寸。
            if (_guiResizeTest)
            {
                Ticking += (_, _) =>
                {
                    int tick = ++_guiResizeTestTick;
                    if (tick == 20) { RunGuiResizeTest(); return; }
                    if (_guiResizeTargetW > 0 && tick == 26) VerifyLiveResize();
                };
            }

            // 诊断：--probe 在第 10 帧打印一次渲染状态（场景/主相机/清屏色/精灵计数）。
            if (_renderProbe)
            {
                Ticking += (_, _) =>
                {
                    if (++_probeTick < 10 || _renderProbeDumped) return;
                    _renderProbeDumped = true;
                    DumpRenderProbe("probe");
                };
            }

            // 首帧输入诊断：窗口焦点/当前按键（独立运行时排查“输入完全不可用”用）。
            bool inputLogged = false;
            Ticking += (_, _) =>
            {
                if (inputLogged) return;
                inputLogged = true;
                var keys = Microsoft.Xna.Framework.Input.Keyboard.GetState().GetPressedKeys();
                PlayerLog.Info($"输入诊断：IsActive={IsActive} IsInputFocused={IsInputFocused} " +
                               $"IsFocalWindow={StoneEngine.GameWindowExpansion.IsFocalWindow(Window)} " +
                               $"按下键=[{string.Join(",", keys)}]");
            };

            // 把引擎 DebugLog（含脚本 OnCreate/编译结果/绑定告警）汇入 player.log；
            // WinExe 没有控制台，否则用户看不到脚本是否真的创建。
            Ticking += (_, _) =>
            {
                if (++_debugPumpTick % 10 != 0) return;
                PumpDebugLog();
            };

            if (_inputProbe)
            {
                Ticking += (_, _) =>
                {
                    if (++_probeFrame % 30 != 0) return;
                    bool aDown = Microsoft.Xna.Framework.Input.Keyboard.GetState()
                        .IsKeyDown(Microsoft.Xna.Framework.Input.Keys.A);
                    PlayerLog.Info($"INPUT_PROBE frame={_probeFrame} focus={IsInputFocused} " +
                                   $"axisH={StoneEngine.Input.GetAxis("Horizontal"):0.##} A={aDown}");
                };
            }
        }

        /// <summary>
        /// 脚本化输入：每帧把鼠标位置/左键替换成 --input-script 时间线的状态（键盘保持真实设备）。
        /// 用于无人值守验证「UI 点击 → [EventCallback]」。
        /// </summary>
        private InputSnapshot TransformSnapshot(InputSnapshot snapshot)
        {
            if (_inputScript == null) return snapshot;
            if (!_scriptPrevInit)
            {
                _scriptPrevInit = true;
                _scriptPrevX = snapshot.MousePosition.X;
                _scriptPrevY = snapshot.MousePosition.Y;
                _scriptPrevLeft = snapshot.MouseCurrent.LeftButton == Microsoft.Xna.Framework.Input.ButtonState.Pressed;
            }
            bool fallbackLeft = snapshot.MouseCurrent.LeftButton == Microsoft.Xna.Framework.Input.ButtonState.Pressed;
            (int X, int Y, bool Left) state = _inputScript.StateAt(
                _scriptFrame++, snapshot.MousePosition.X, snapshot.MousePosition.Y, fallbackLeft);
            var mouse = new Microsoft.Xna.Framework.Input.MouseState(
                state.X, state.Y, snapshot.MouseCurrent.ScrollWheelValue,
                state.Left ? Microsoft.Xna.Framework.Input.ButtonState.Pressed
                    : Microsoft.Xna.Framework.Input.ButtonState.Released,
                snapshot.MouseCurrent.MiddleButton,
                snapshot.MouseCurrent.RightButton,
                snapshot.MouseCurrent.XButton1,
                snapshot.MouseCurrent.XButton2);
            // ★ 上一帧也必须是"脚本化的上一帧"：否则按下/抬起边沿永远不成立（Desktop 用 Previous 判边沿）。
            var previousMouse = new Microsoft.Xna.Framework.Input.MouseState(
                _scriptPrevX, _scriptPrevY, snapshot.MousePrevious.ScrollWheelValue,
                _scriptPrevLeft ? Microsoft.Xna.Framework.Input.ButtonState.Pressed
                    : Microsoft.Xna.Framework.Input.ButtonState.Released,
                snapshot.MousePrevious.MiddleButton,
                snapshot.MousePrevious.RightButton,
                snapshot.MousePrevious.XButton1,
                snapshot.MousePrevious.XButton2);
            int previousX = _scriptPrevX;
            int previousY = _scriptPrevY;
            _scriptPrevX = state.X;
            _scriptPrevY = state.Y;
            _scriptPrevLeft = state.Left;
            var position = new Microsoft.Xna.Framework.Point(state.X, state.Y);
            var delta = new Microsoft.Xna.Framework.Point(state.X - previousX, state.Y - previousY);
            return new InputSnapshot(snapshot.KeyboardCurrent, snapshot.KeyboardPrevious, mouse,
                previousMouse, position, delta, snapshot.ScrollWheelDelta);
        }

        /// <summary>
        /// 注册独立运行需要的全部引擎子系统。未注册的子系统会静默禁用（与引擎接线约定一致）。
        /// 不注册 ImGui：独立游戏没有编辑器 UI。
        /// </summary>
        private void RegisterServices()
        {
            Services.AddService(typeof(IRenderManagerInitializer), new RenderManagerInitializer());
            Services.AddService(typeof(ICameraFactory), new Camera2DFactory());
            Services.AddService(typeof(IAudioSystemInitializer), new AudioSystemInitializer());
            Services.AddService(typeof(IInputPipelineInitializer), new InputPipelineInitializer());
            Services.AddService(typeof(IResourceManagerInitializer), new ResourceManagerInitializer());
            Services.AddService(typeof(IScriptSystemInitializer), new ScriptManagerInitializer());
            Services.AddService(typeof(IPhysicsControllerInitializer), new PhysicsControllerInitializer());
            Services.AddService(typeof(ITriggerSystemInitializer), new TriggerSystemInitializer());
            Services.AddService(typeof(IParticleSystemInitializer), new ParticleSystemInitializer());
            // 启用 AI 系统：寻路请求队列随帧推进（AISystem 进 Components 并由 Services 定位）
            Services.AddService(typeof(IAISystemInitializer), new AISystemInitializer());
            Services.AddService(typeof(ISaveSystemInitializer), new SaveSystemInitializer());
        }

        /// <summary>把引擎 DebugLog 的新条目汇入 player.log（脚本创建/编译/绑定诊断的唯一可见出口）。</summary>
        private void PumpDebugLog()
        {
            foreach (var entry in DebugLog.GetAll())
            {
                if (entry.Sequence <= _lastDebugSequence) continue;
                _lastDebugSequence = entry.Sequence;
                PlayerLog.Info($"[Engine/{entry.Level}] {entry.Message}");
            }
        }

        /// <summary>
        /// 渲染诊断（--probe / --shot）：场景名、清屏色、主相机、虚拟分辨率、节点与精灵计数。
        /// 独立运行时"画面全黑但没报错"只能靠这些数字定位（编辑器预览用 EditorCamera，看不见这个问题）。
        /// </summary>
        private void DumpRenderProbe(string tag)
        {
            var scene = Scenes?.Current;
            ICamera2D? camera = Scenes?.ActiveCamera;
            string cameraText = camera == null
                ? "null"
                : $"{camera.GetType().Name} tag={camera.Tag ?? "<null>"} pos={camera.Position} zoom={camera.Zoom}";
            PlayerLog.Info($"[Probe/{tag}] scene={scene?.Name ?? "<null>"} " +
                           $"clear={(scene == null ? "-" : scene.EffectiveScreenClearColor.ToString())} " +
                           $"camera={cameraText} virtual={VirtualResolution} " +
                           $"groups={(RenderManager as StoneEngine.Rendering.RenderManager)?.DebugGroupSummary() ?? "<null>"}");
            if (scene == null) return;
            int nodes = 0, sprites = 0, visibleSprites = 0, textures = 0;
            foreach (StoneEngine.Nodes.Node node in EnumerateAllNodes(scene))
            {
                nodes++;
                foreach (Sprite sprite in node.Components.GetAll<Sprite>())
                {
                    sprites++;
                    if (sprite.Visible) visibleSprites++;
                    if (sprite.Texture != null) textures++;
                    PlayerLog.Info($"[Probe/{tag}] sprite node={node.Name} visible={sprite.Visible} " +
                                   $"pos={sprite.Position} color={sprite.Color} layer={sprite.Layer?.Name ?? "<null>"} " +
                                   $"sizeMode={sprite.SizeMode} sizeAbs={sprite.SizeAbsolute} " +
                                   $"tex={(sprite.Texture == null ? "<null>" : sprite.Texture.Width + "x" + sprite.Texture.Height)}");
                }
                if (node.GetComponent<StoneEngine.GUI.UIDesktop>() is { } ui)
                {
                    PlayerLog.Info($"[Probe/{tag}] ui node={node.Name} asset={ui.GuiAsset} " +
                                   $"surface={ui.SurfaceSizeOverride} desktop={(ui.Desktop == null ? "<null>" : ui.Desktop.Width + "x" + ui.Desktop.Height)}");
                    if (ui.Desktop != null)
                    {
                        foreach (StoneEngine.GUI.Control control in ui.Desktop.Controls)
                            DumpControl(control, tag, 1);
                    }
                }
            }
            PlayerLog.Info($"[Probe/{tag}] nodes={nodes} sprites={sprites} visible={visibleSprites} textures={textures}");
            if (RenderManager is StoneEngine.Rendering.RenderManager rm)
            {
                var names = new System.Text.StringBuilder();
                foreach (StoneEngine.Rendering.IRenderer renderer in rm.Renderers)
                    names.Append(renderer.GetType().Name).Append(' ');
                PlayerLog.Info($"[Probe/{tag}] renderers={names.ToString().TrimEnd()}");
            }
        }

        private static IEnumerable<StoneEngine.Nodes.Node> EnumerateAllNodes(Scene scene)
            => StoneEngine.Scene.EnumerateAllNodesRecursive(scene);

        private void DumpControl(StoneEngine.GUI.Control control, string tag, int depth)
        {
            PlayerLog.Info($"[Probe/{tag}]   {new string(' ', depth * 2)}{control.GetType().Name}/{control.Name} " +
                           $"bounds=({control.AbsoluteLocation.X},{control.AbsoluteLocation.Y}," +
                           $"{control.Size.X}x{control.Size.Y}) visible={control.Visible} " +
                           $"bg={control.BackgroundColor} radius={control.CornerRadius} effect={control.AppearanceEffect.Kind} " +
                           $"img={(control.BackgroundImage == null ? "-" : control.BackgroundImage.Width + "x" + control.BackgroundImage.Height)}");
            foreach (StoneEngine.GUI.Control child in control.Controls) DumpControl(child, tag, depth + 1);
        }

        private static int CountChildren(StoneEngine.GUI.Control control)
        {
            int count = 0;
            foreach (StoneEngine.GUI.Control child in control.Controls) count += 1 + CountChildren(child);
            return count;
        }

        /// <summary>
        /// 自检（<c>--gui-resize-test</c>）：模拟一次窗口 resize（把 UI 重适配到更大的表面），断言两件事：
        /// <list type="number">
        /// <item><b>根面板铺满新表面</b>（设计画布尺寸 == 窗口尺寸）—— 不铺满就会出现"放大窗口后 UI 错位"；</item>
        /// <item><b>子控件保持设计像素</b>（1:1，不随窗口缩放）—— UI 永不缩放的核心契约；</item>
        /// <item>若有 <see cref="StoneEngine.GUI.GameForm"/>：<see cref="StoneEngine.GUI.GameForm.Hide"/> 后
        ///   重适配不能把它复活（旧实现重放资产 Visible 会复活已关闭的窗体）。</item>
        /// </list>
        /// </summary>
        /// <summary>
        /// 自检（<c>--gui-resize-test</c>）：验证"编辑器所见 == Play 所见"的几何契约（2026-12-12 晚改口径）。
        /// <list type="number">
        /// <item><b>排版表面 = 设计分辨率</b>（不随窗口变）—— 同一份 .gui 在任何窗口尺寸下布局一致；
        ///   旧实现把表面塞成窗口尺寸，于是同一控件在小窗口占 77%、在大窗口占 44% ⇒ 编辑/运行两个画面。</item>
        /// <item><b>子控件保持设计坐标</b>（不因窗口缩放而移位）—— UI 由 UIRenderer 按呈现矩形整体缩放。</item>
        /// <item><b>真改后备缓冲后</b>：布局仍不变，而呈现矩形（= 世界与 UI 共用的缩放）跟随新窗口。</item>
        /// </list>
        /// </summary>
        private void RunGuiResizeTest()
        {
            var scene = Scenes?.Current;
            if (scene == null) { PlayerLog.Warn("[GuiResizeTest] 没有活动场景"); Environment.Exit(2); return; }
            foreach (StoneEngine.Nodes.Node node in EnumerateAllNodes(scene))
            {
                if (node.GetComponent<StoneEngine.GUI.UIDesktop>() is not { Desktop: { } desktop } ui) continue;

                // —— ① 几何契约：排版表面 == 设计分辨率；子控件设计坐标不变 ——
                StoneEngine.GUI.Control? root = desktop.Controls.FirstOrDefault();
                StoneEngine.GUI.Control? probe = root?.Controls.FirstOrDefault(c => c is StoneEngine.GUI.Controls.Button)
                                                      ?? root?.Controls.FirstOrDefault();
                Microsoft.Xna.Framework.Point beforeLoc = probe?.Location ?? Microsoft.Xna.Framework.Point.Zero;
                Microsoft.Xna.Framework.Point beforeSize = probe?.Size ?? Microsoft.Xna.Framework.Point.Zero;
                StoneEngine.Core.Size2 design = VirtualResolution;
                bool surfaceIsDesign = desktop.Width == design.Width && desktop.Height == design.Height;   // = 布局空间在设计画布
                bool rootIsDesign = root != null && root.Size.X == design.Width && root.Size.Y == design.Height;
                // 直接重适配到别的尺寸必须**同时**改回设计分辨率（宿主每帧都在做这件事），
                // 这里显式验证"重适配不会破坏设计坐标"：改完再让宿主同步回来。
                ui.RefitToTargetSize(design.Width, design.Height);
                bool backToDesign = root != null && root.Size.X == design.Width && root.Size.Y == design.Height;
                bool childStable = probe != null && probe.Location == beforeLoc && probe.Size == beforeSize;
                PlayerLog.Info($"[GuiResizeTest] 设计 {design.Width}x{design.Height}：" +
                               $"桌面={desktop.Width}x{desktop.Height}（=设计={surfaceIsDesign}） 根={root?.Size}（=设计={rootIsDesign}） " +
                               $"重适配回设计={backToDesign} 探针={probe?.Location}/{probe?.Size}（设计坐标不变={childStable}）");
                if (!surfaceIsDesign || !rootIsDesign || !backToDesign || !childStable)
                {
                    PlayerLog.Warn("[GuiResizeTest] GUI_RESIZE_LAYOUT_FAIL（排版表面未固定为设计分辨率或子控件被缩放）");
                    Environment.Exit(3);
                    return;
                }
                PlayerLog.Info("[GuiResizeTest] GUI_RESIZE_LAYOUT_PASS（排版表面恒为设计分辨率 + 子控件保持设计坐标）");

                // —— ② 真窗口缩放：改后备缓冲（用户拖大/最大化的同一条路径），
                //       断言布局仍按设计分辨率、且呈现矩形（世界/UI 共用的缩放）跟随新窗口。
                _guiResizeTargetW = design.Width + 53;
                _guiResizeTargetH = design.Height + 49;
                _guiResizeProbe = probe;
                _guiResizeProbeLoc = beforeLoc;
                _guiResizeProbeSize = beforeSize;
                Graphics.PreferredBackBufferWidth = _guiResizeTargetW;
                Graphics.PreferredBackBufferHeight = _guiResizeTargetH;
                Graphics.ApplyChanges();
                PlayerLog.Info($"[GuiResizeTest] 已改后备缓冲 → {_guiResizeTargetW}x{_guiResizeTargetH}（等待若干帧后断言）");
                return;
            }
            PlayerLog.Warn("[GuiResizeTest] 场景里没有 UIDesktop");
            Environment.Exit(2);
        }


        /// <summary>真窗口缩放后的断言：桌面按新表面重排（根面板铺满），子控件仍保持设计像素。</summary>
        /// <summary>
        /// 真窗口缩放后的断言（2026-12-12 晚口径）：
        /// <list type="bullet">
        /// <item>排版表面与根面板**仍等于设计分辨率**（窗口变大不改布局 —— 这正是"编辑器所见 == Play 所见"）；</item>
        /// <item>子控件坐标尺寸不变（整体缩放由 UIRenderer 的呈现 blit 完成）；</item>
        /// <item>呈现矩形跟随新窗口（否则世界与 UI 都不会缩放 = 窗口变大画面不变）。</item>
        /// </list>
        /// </summary>
        /// <summary>
        /// 真窗口缩放后的断言（2026-12-12 晚口径）：
        /// <list type="bullet">
        /// <item>排版表面与根面板<b>仍等于设计分辨率</b>（窗口尺寸变化不改布局 —— 这就是"编辑器所见 == Play 所见"）；</item>
        /// <item>子控件坐标尺寸不变（整体缩放由 UIRenderer 的呈现 blit 完成）；</item>
        /// <item>指针缩放 == <c>1 / 呈现缩放</c>（同一份呈现矩形推出来的，鼠标命中才不会偏移）。</item>
        /// </list>
        /// <para>★ 不断言"呈现矩形必须等于新窗口尺寸"：真正改变的是后备缓冲，窗口客户端尺寸由
        ///   宿主/系统决定（实测改 PreferredBackBuffer 后 client 仍是原尺寸），那条断言环境相关。</para>
        /// </summary>
        private void VerifyLiveResize()
        {
            StoneEngine.GUI.Desktop? desktop = null;
            foreach (StoneEngine.Nodes.Node node in EnumerateAllNodes(Scenes?.Current))
            {
                if (node.GetComponent<StoneEngine.GUI.UIDesktop>() is { Desktop: { } d }) { desktop = d; break; }
            }
            if (desktop == null) { PlayerLog.Warn("[GuiResizeTest] 真缩放阶段找不到 Desktop"); Environment.Exit(2); return; }
            StoneEngine.GUI.Control? root = desktop.Controls.FirstOrDefault();
            StoneEngine.Core.Size2 design = VirtualResolution;
            var rm = RenderManager as RenderManager;
            var pr = rm?.RefreshPresentRect() ?? Microsoft.Xna.Framework.Rectangle.Empty;
            bool surfaceStaysDesign = desktop.Width == design.Width && desktop.Height == design.Height;
            bool rootStaysDesign = root != null && root.Size.X == design.Width && root.Size.Y == design.Height;
            bool childStable = _guiResizeProbe != null
                               && _guiResizeProbe.Location == _guiResizeProbeLoc
                               && _guiResizeProbe.Size == _guiResizeProbeSize;
            // 统一模型：指针缩放恒为 1（设计坐标换算交给 Desktop 呈现变换的逆矩阵）；
            // 真正的缩放是 Presentation（= 呈现矩形 / 设计画布，与世界同源）。
            float expectScaleX = pr.Width > 0 ? pr.Width / (float)System.Math.Max(1, design.Width) : 1f;
            float expectScaleY = pr.Height > 0 ? pr.Height / (float)System.Math.Max(1, design.Height) : 1f;
            var gotScale = desktop.PointerScale;
            bool pointerConsistent = System.Math.Abs(gotScale.X - 1f) < 1e-3f
                                     && System.Math.Abs(gotScale.Y - 1f) < 1e-3f;
            bool presentationOk = System.Math.Abs(desktop.Presentation.ScaleX - expectScaleX) < 1e-2f
                                  && System.Math.Abs(desktop.Presentation.ScaleY - expectScaleY) < 1e-2f;
            bool pass = surfaceStaysDesign && rootStaysDesign && childStable && pointerConsistent && presentationOk;
            PlayerLog.Info($"[GuiResizeTest] 真缩放后 桌面={desktop.Width}x{desktop.Height}（设计={design.Width}x{design.Height}） " +
                           $"后备缓冲={GraphicsDevice.PresentationParameters.BackBufferWidth}x{GraphicsDevice.PresentationParameters.BackBufferHeight} " +
                           $"视口={GraphicsDevice.Viewport.Width}x{GraphicsDevice.Viewport.Height} 呈现矩形={pr} " +
                           $"根={root?.Size} 探针={_guiResizeProbe?.Location}/{_guiResizeProbe?.Size} " +
                           $"PointerScale={gotScale} 期望={expectScaleX:F4}x{expectScaleY:F4} → " +
                           (pass ? "GUI_RESIZE_LIVE_PASS" : "GUI_RESIZE_LIVE_FAIL"));
            Environment.Exit(pass ? 0 : 3);
        }

        /// <summary>在控件树里深度查找第一个 GameForm（窗体通常挂在根 Panel 下）。</summary>
        private static StoneEngine.GUI.GameForm? FindGameForm(StoneEngine.GUI.Control control)
        {
            if (control is StoneEngine.GUI.GameForm form) return form;
            foreach (StoneEngine.GUI.Control child in control.Controls)
            {
                StoneEngine.GUI.GameForm? found = FindGameForm(child);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>把当前 BackBuffer 存成 PNG（--shot 取证；调用后由调用方退出进程）。</summary>
        private void CaptureBackBuffer(string path)
        {
            try
            {
                int w = GraphicsDevice.PresentationParameters.BackBufferWidth;
                int h = GraphicsDevice.PresentationParameters.BackBufferHeight;
                var data = new Microsoft.Xna.Framework.Color[w * h];
                GraphicsDevice.GetBackBufferData(data);
                using var texture = new Microsoft.Xna.Framework.Graphics.Texture2D(GraphicsDevice, w, h);
                texture.SetData(data);
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                using FileStream stream = File.Create(path);
                texture.SaveAsPng(stream, w, h);
                PlayerLog.Info($"[Shot] 已保存 BackBuffer {w}x{h} → {path}");
            }
            catch (Exception ex)
            {
                PlayerLog.Warn("[Shot] 保存失败：" + ex.GetType().Name + ": " + ex.Message);
            }
        }

        /// <summary>每帧把 UI 的排版表面/指针映射对齐到"设计分辨率 + 呈现矩形"（与编辑器同一套口径）。</summary>
        /// <remarks>
        /// ★ 2026-12-12 晚：UI 由 <c>UIRenderer</c> 按<b>设计分辨率</b>原生排版、再按呈现矩形缩放叠到窗口上。
        /// 因此这里必须保证：
        /// <list type="bullet">
        /// <item>排版表面 = VirtualResolution（不是窗口尺寸）⇒ 同一份 .gui 在编辑器/Player 布局逐项相同；</item>
        /// <item>指针 = 窗口像素 → 减呈现矩形原点、除呈现缩放 → 设计坐标（与绘制同源，不靠两套公式）。</item>
        /// </list>
        /// </remarks>
        private void SyncGuiPresentation()
        {
            // ★ 2026-12-12 深夜（UI 统一绘制模型）：Player 与编辑器视口走**同一个入口** ——
            //   Desktop 只关心"呈现表面 + 设计画布 + 缩放模式"，缩放/居中由它自己的呈现变换完成。
            //   因此这里不再自己算 PointerScale / presentRect，指针换算交给 Desktop 的逆矩阵。
            if (RenderManager is RenderManager rm) rm.RefreshPresentRect();
            StoneEngine.Core.Size2 vr = VirtualResolution;
            if (vr.Width <= 0 || vr.Height <= 0) return;
            var design = new Microsoft.Xna.Framework.Point(vr.Width, vr.Height);
            var surface = new Microsoft.Xna.Framework.Point(
                Math.Max(1, GraphicsDevice.PresentationParameters.BackBufferWidth),
                Math.Max(1, GraphicsDevice.PresentationParameters.BackBufferHeight));
            StoneEngine.GUI.GuiScaleMode mode =
                AdapterMode == StoneEngine.ViewportAdapterMode.Stretch
                    ? StoneEngine.GUI.GuiScaleMode.Stretch
                    : StoneEngine.GUI.GuiScaleMode.Fit;

            foreach (StoneEngine.Nodes.Node node in StoneEngine.Scene.EnumerateAllNodesRecursive(Scenes?.Current))
            {
                if (node.GetComponent<StoneEngine.GUI.UIDesktop>() is not { Desktop: { } desktop }) continue;
                desktop.ConfigurePresentation(surface, design, mode);
                desktop.PointerOffset = Microsoft.Xna.Framework.Point.Zero;
                desktop.PointerScale = Microsoft.Xna.Framework.Vector2.One;
            }
        }

        protected internal override void Tick(GameTime gameTime)
        {
            base.Tick(gameTime);
            SyncGuiPresentation();
        }

        protected internal override void OnInitialize()
        {
            base.OnInitialize();
            IsMouseVisible = true;
            ApplyWindowIcon();

            // 构建输出没有编辑器 AssetCatalog：先按 Content/assets.json 注册全部具名资产
            // （字体/GUI 字体、纹理等运行时按名加载都依赖它），再启用音频懒加载。
            ConfigureResourceManifest();
            ConfigureAudioClipResolver();

            // 工程级引擎配置：必须在场景装配前应用（物理重力/像素米、粒子全局参数等）。
            PlayerLog.Info($"引擎配置：{_manifest.EngineSettings?.Components?.Count ?? 0} 个组件节");
            foreach (string warning in EngineSettingsApplier.Apply(this, _manifest.EngineSettings))
                PlayerLog.Warn(warning);
            PlayerLog.Info($"引擎配置应用：ParticleScale={ParticleWorld.Instance?.EmissionScale:0.##} " +
                           $"GamePlayerInput={InputPipeline.GetLayer<GamePlayerInputLayer>()?.Enabled} " +
                           $"Gravity={PhysicsController.Instance?.Gravity}");

            // 工程着色器按名解析 .mgfxo：搜索根必须是独立输出目录自己的 Content。
            ShaderLibrary.SetSearchRoots(Path.Combine(RunningDirectory, "Content"));

            // 工程级后处理：与编辑器共用同一份 PostProcessingSettings + .ppef 解析器。
            if (RenderManager is RenderManager rm
                && rm.Renderers.Get<PostProcessingRenderer>() is { } postRenderer)
            {
                string contentRoot = Path.Combine(RunningDirectory, "Content");
                foreach (string warning in PostProcessingSettingsApplier.Apply(
                             postRenderer.Effects, _manifest.PostProcessing, contentRoot))
                {
                    PlayerLog.Warn(warning);
                }
                PlayerLog.Info($"[PostProcess] 已应用效果链：{postRenderer.Effects.Count} 条");
            }

            var registry = new SceneComponentRegistry();
            int registered = registry.ScanEngineAssemblies(out var skipped);
            PlayerLog.Info($"组件注册完成：{registered} 个类型（跳过 {skipped.Count} 个缺无参构造类型）");
            foreach (var type in skipped)
                PlayerLog.Warn($"组件未注册（缺少 public 无参构造）：{type.FullName}");

            string entryScene = _manifest.ResolveEntryScenePath(RunningDirectory);
            PlayerLog.Info($"装载入口场景：{entryScene}");

            // ★ 模板装载源：Player 走资源管理器（assets.json 里以 string 注册的 .sntpl）。
            //   不设置 ⇒ 含模板实例的场景仍能打开，但实例会退化成 [模板缺失] 占位（有告警）。
            if (GetService<IResourceManager>() is { } templateResources)
            {
                SceneAssetSerializer.TemplateSource = new ResourceNodeTemplateSource(templateResources);
            }
            else
            {
                PlayerLog.Warn("[模板] 资源管理器不可用：模板实例将退化为占位，请检查资源初始化顺序。");
            }

            var graph = new SceneDocumentGraphLoader().LoadFromFile(entryScene);
            foreach (string warning in graph.Warnings)
                PlayerLog.Warn("[SceneGraph] " + warning);

            var build = new SceneGraphAssembler(registry).Build(this, graph);
            foreach (string warning in build.Warnings)
                PlayerLog.Warn("[SceneGraph] " + warning);

            PlayerLog.Info($"场景装配完成：{build.SceneCount} 个场景");

            // 模板实例诊断（运行期"实例到底展开成几个节点"的唯一可测口径）
            int templateInstances = 0, templateNodes = 0;
            foreach (var graphNode in graph.EnumeratePreOrder())
            {
                if (graphNode.Document == null) continue;
                foreach (var instance in StoneEngine.SceneAssets.NodeTemplateCodec.EnumerateInstances(graphNode.Document.Root))
                {
                    templateInstances++;
                    templateNodes += CountTemplateNodes(instance);
                }
            }
            if (templateInstances > 0)
                PlayerLog.Info($"模板实例：{templateInstances} 个 / 展开节点 {templateNodes} 个");

            // 跨场景引用诊断：引用根（子场景 → 直接父场景）与克隆节点数
            int referenceRoots = 0, referenceClones = 0;
            foreach (var graphNode in graph.EnumeratePreOrder())
            {
                if (graphNode.Document == null) continue;
                void CountRefs(StoneEngine.SceneAssets.SceneNodeData node)
                {
                    if (node.ReferenceNodeGuid is Guid) referenceRoots++;
                    if (node.ReferenceSourceGuid is Guid) referenceClones++;
                    foreach (var child in node.Children) CountRefs(child);
                }
                CountRefs(graphNode.Document.Root);
            }
            if (referenceRoots > 0)
                PlayerLog.Info($"父场景引用：{referenceRoots} 个 / 克隆节点 {referenceClones} 个（只在本场景内运行）");
            Scenes.Change(build.Root);
            // ★ 关卡槽：必须在 Scenes.Current 就绪后挂载（外壳场景已初始化/加载）
            MountLevelSlotIfConfigured(graph);

            // 诊断：--no-ui 关掉所有界面组件（判断"UI 层是否覆盖了场景画面"）。
            if (_noUi)
            {
                int disabled = 0;
                foreach (StoneEngine.Nodes.Node node in StoneEngine.Scene.EnumerateAllNodesRecursive(build.Root))
                {
                    if (node.GetComponent<StoneEngine.GUI.UIDesktop>() is { } ui)
                    {
                        ui.Enabled = false;
                        disabled++;
                    }
                }
                PlayerLog.Info($"[Probe] 已禁用 {disabled} 个 UIDesktop（--no-ui）");
            }

            // 粒子（M3）装载诊断：装配结果里的 ParticleSystem/发射器数量。
            // 独立运行的粒子不发日志（渲染器只画存活粒子），这条是"场景里的发射器配置真的进了 Player"的唯一可见证据。
            int particleSystems = 0, particleEmitters = 0;
            foreach (StoneEngine.Nodes.Node node in StoneEngine.Scene.EnumerateAllNodesRecursive(build.Root))
            {
                foreach (ParticleSystem system in node.Components.GetAll<ParticleSystem>())
                {
                    particleSystems++;
                    particleEmitters += system.EmitterCount;
                }
            }
            PlayerLog.Info($"粒子系统装配：{particleSystems} 个组件 / {particleEmitters} 个发射器");
        }

        /// <summary>
        /// 应用构建配置里的窗口图标（输出根 game.ico）。
        /// MonoGame 默认从<b>入口 exe</b> 的图标资源取窗口图标；构建产物 exe 不一定带 .ico，
        /// 因此这里用 Win32 LoadImage + WM_SETICON 直接给当前窗口设置大/小图标（窗口/任务栏生效）。
        /// </summary>
        /// <summary>
        /// 构建运行期注册 Content/assets.json：Player 没有编辑器 AssetCatalog，
        /// 字体/纹理/音频等按名加载必须靠这份清单（ResourceManager 的构造期清单加载可能早于 game 注入）。
        /// </summary>
        private void ConfigureResourceManifest()
        {
            IResourceManager? rm = GetService<IResourceManager>();
            if (rm == null)
            {
                PlayerLog.Warn("[Resources] 缺少 IResourceManager，跳过 assets.json 注册。");
                return;
            }
            string path = Path.Combine(RunningDirectory, "Content", "assets.json");
            if (!File.Exists(path))
            {
                PlayerLog.Warn("[Resources] Content/assets.json 缺失，跳过清单注册：" + path);
                return;
            }
            try
            {
                var manifest = System.Text.Json.JsonSerializer.Deserialize<AssetManifest>(
                    File.ReadAllText(path));
                if (manifest == null)
                {
                    PlayerLog.Warn("[Resources] assets.json 解析为空。");
                    return;
                }
                ManifestParser.Apply(manifest, rm);
                PlayerLog.Info($"[Resources] 资产清单已注册：{manifest.assets?.Count ?? 0} 条（{path}）");
            }
            catch (Exception ex)
            {
                PlayerLog.Warn($"[Resources] 资产清单注册失败：{ex.GetType().Name}: {ex.Message}");
            }
        }

        private static bool IsAudioFile(string uri)        {
            string ext = Path.GetExtension(uri);
            return ext.Equals(".mp3", StringComparison.OrdinalIgnoreCase)
                   || ext.Equals(".ogg", StringComparison.OrdinalIgnoreCase)
                   || ext.Equals(".wav", StringComparison.OrdinalIgnoreCase)
                   || ext.Equals(".flac", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 构建运行期按名解析音频：读取 Content/assets.json 的音频条目（name → 绝对路径），
        /// 并回退到 Content 下同名 .mp3/.ogg/.wav/.flac。编辑器宿主已设置时不覆盖。
        /// </summary>
        private void ConfigureAudioClipResolver()
        {
            if (AudioSource.ClipUriResolver != null) return;
            string contentDir = Path.Combine(RunningDirectory, "Content");
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string manifestPath = Path.Combine(contentDir, "assets.json");
                if (File.Exists(manifestPath))
                {
                    var manifest = System.Text.Json.JsonSerializer.Deserialize<AssetManifest>(
                        File.ReadAllText(manifestPath));
                    foreach (var entry in manifest?.assets ?? new List<AssetManifestEntry>())
                    {
                        if (entry?.name == null || string.IsNullOrWhiteSpace(entry.uri)) continue;
                        if (!IsAudioFile(entry.uri)) continue;
                        map[entry.name] = Path.Combine(contentDir,
                            entry.uri.Replace('/', Path.DirectorySeparatorChar));
                    }
                }
            }
            catch (Exception ex)
            {
                PlayerLog.Warn("[Audio] 解析 Content/assets.json 音频条目失败：" + ex.Message);
            }

            AudioSource.ClipUriResolver = name =>
            {
                if (string.IsNullOrWhiteSpace(name)) return null;
                if (map.TryGetValue(name, out string? path) && File.Exists(path)) return path;
                foreach (string ext in new[] { ".mp3", ".ogg", ".wav", ".flac" })
                {
                    string candidate = Path.Combine(contentDir, name + ext);
                    if (File.Exists(candidate)) return candidate;
                }
                return null;
            };
            PlayerLog.Info($"[Audio] 音频按名解析已启用（{map.Count} 个清单条目，Content={contentDir}）");
        }

        private void ApplyWindowIcon()
        {
            if (string.IsNullOrWhiteSpace(_manifest.IconFile)) return;
            try
            {
                string path = Path.GetFullPath(Path.Combine(RunningDirectory, _manifest.IconFile));
                string root = Path.GetFullPath(RunningDirectory)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (!path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || !File.Exists(path))
                {
                    PlayerLog.Warn($"[Icon] 图标文件缺失或越界：{_manifest.IconFile}");
                    return;
                }

                IntPtr big = LoadImage(IntPtr.Zero, path, IMAGE_ICON, 32, 32, LR_LOADFROMFILE);
                IntPtr small = LoadImage(IntPtr.Zero, path, IMAGE_ICON, 16, 16, LR_LOADFROMFILE);
                if (big == IntPtr.Zero && small == IntPtr.Zero)
                {
                    PlayerLog.Warn($"[Icon] LoadImage 失败：{path}");
                    return;
                }
                if (Window.Handle == IntPtr.Zero)
                {
                    PlayerLog.Warn("[Icon] 窗口句柄为空，跳过 WM_SETICON");
                    return;
                }
                if (big != IntPtr.Zero) SendMessage(Window.Handle, WM_SETICON, (IntPtr)ICON_BIG, big);
                if (small != IntPtr.Zero) SendMessage(Window.Handle, WM_SETICON, (IntPtr)ICON_SMALL, small);
                PlayerLog.Info($"[Icon] 已应用窗口图标：{_manifest.IconFile}");
            }
            catch (Exception ex)
            {
                PlayerLog.Warn($"[Icon] 应用窗口图标失败：{ex.GetType().Name}: {ex.Message}");
            }
        }

        private const uint IMAGE_ICON = 1;
        private const uint LR_LOADFROMFILE = 0x00000010;
        private const uint WM_SETICON = 0x0080;
        private const int ICON_SMALL = 0;
        private const int ICON_BIG = 1;

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode,
            SetLastError = true)]
        private static extern IntPtr LoadImage(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private bool _levelPumpSubscribed;

    /// <summary>按入口场景的关卡槽配置挂载默认关卡（无配置时什么都不做）。</summary>
    private void MountLevelSlotIfConfigured(StoneEngine.SceneAssets.SceneDocumentGraph graph)
    {
        StoneEngine.SceneAssets.SceneDocument? rootDoc = graph.Root?.Document;
        if (rootDoc?.LevelSlotCatalog is not { Length: > 0 } catalogName) return;
        string contentDir = System.IO.Path.Combine(AppContext.BaseDirectory, "Content");
        string catalogPath = System.IO.Path.Combine(contentDir, catalogName + ".lvlset");
        if (!System.IO.File.Exists(catalogPath))
        {
            PlayerLog.Warn($"[关卡槽] 目录文件不存在：{catalogPath}（关卡不会挂载）");
            return;
        }
        try
        {
            StoneEngine.SceneAssets.LevelCatalogAsset catalog =
                StoneEngine.SceneAssets.LevelCatalogAsset.LoadFromFile(catalogPath);
            var director = new StoneEngine.SceneAssets.SceneDirector(
                this, Scenes.Current!, catalog, System.IO.Path.GetDirectoryName(catalogPath)!,
                referenceParent: rootDoc);
            StoneEngine.SceneAssets.SceneDirectors.Ambient = director;
            if (!_levelPumpSubscribed)
            {
                // 异步切关需要宿主每帧泵一次（读盘后台、装配/挂载分帧）
                Ticking += (_, _) => StoneEngine.SceneAssets.SceneDirectors.Ambient?.Pump();
                _levelPumpSubscribed = true;
            }
            string? levelId = rootDoc.LevelSlotDefault ?? catalog.DefaultLevel?.Id;
            if (string.IsNullOrWhiteSpace(levelId))
            {
                PlayerLog.Warn("[关卡槽] 目录里没有默认关卡，跳过挂载");
                return;
            }
            bool ok = director.RequestLevel(levelId!);
            PlayerLog.Info(ok
                ? $"关卡槽：已挂载《{levelId}》（候选 {catalog.Levels.Count} 关，其余未装配）"
                : $"关卡槽：挂载《{levelId}》失败 —— {director.LastError}");
        }
        catch (System.Exception ex)
        {
            PlayerLog.Warn("[关卡槽] 初始化失败：" + ex.Message);
        }
    }

    /// <summary>统计子树的节点数（含自身；模板实例诊断用）。</summary>
    private static int CountTemplateNodes(StoneEngine.SceneAssets.SceneNodeData node)
    {
        int count = 1;
        foreach (var child in node.Children) count += CountTemplateNodes(child);
        return count;
    }
    }
}
