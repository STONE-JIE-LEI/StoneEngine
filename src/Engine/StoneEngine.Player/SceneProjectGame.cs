using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.Xna.Framework;
using StoneEngine.Core;
using StoneEngine.Modules;
using StoneEngine.Rendering;
using StoneEngine.Rendering.PostProcessing;
using StoneEngine.Rendering.Shader;
using StoneEngine.Rendering.Sprites;
using StoneEngine.Resources;
using StoneEngine.Runtime;
using StoneEngine.SceneAssets;
using StoneEngine.Script;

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
        /// <summary>--save-root：安全三包模式的用户数据存档根（null = 旧行为：RunningDirectory/Content/Saves）。</summary>
        private readonly string? _saveRoot;
        private int _shotTick;
        /// <summary>--shot：等到 Draw 末尾（Present 之前）再回读后缓冲。</summary>
        private bool _shotRequested;
        private int _probeTick;
        private bool _renderProbeDumped;

        public SceneProjectGame(GameProjectManifest manifest, int smokeFrames = 0, bool inputProbe = false,
            string? dataRoot = null, ScriptedInputScript? inputScript = null,
            string? shotPath = null, int shotFrame = 30, bool renderProbe = false, string? saveRoot = null)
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
            _saveRoot = string.IsNullOrWhiteSpace(saveRoot) ? null : Path.GetFullPath(saveRoot);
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

            // ★ 可选模块裁剪后的脚本引用范围：必须与 manifest.EnabledModules 一致，并在首次编译/ALC 加载之前
            //   设置 + 失效缓存（legacy null → 全量，兼容旧工程）。脚本编译、热重载与运行期白名单共用同一 scope。
            StoneEngine.Script.ScriptOptions.Instance.ReferenceScope =
                StoneEngine.Script.Sandbox.ScriptReferenceScope.FromEnabledModules(_manifest.EnabledModules);
            StoneEngine.Script.Sandbox.ScriptReferencePolicy.BumpVersion();

            // 必选/基础设施服务在这里注册；9 个可选模块的 initializer 由 EngineModuleRegistry 按已加载模块追加。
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

            // 诊断：--probe 在第 10 帧打印一次渲染状态（场景/主相机/清屏色/精灵计数）。
            if (_renderProbe)
            {
                Ticking += (_, _) =>
                {
                    if (++_probeTick < 10 || _renderProbeDumped) return;
                    _renderProbeDumped = true;
                    DumpRenderProbe("probe");
                    if (_shotPath == null)
                    {
                        // --probe 是一次性诊断：打印完（GUI 模块的 GUI 段由 OnTick 同帧先行输出）即安全退出，
                        // 避免验证脚本/CI 在无人关闭窗口时悬挂；与 --shot 同给时以 --shot 的取证帧退出为准。
                        PumpDebugLog();
                        PlayerLog.Info("PLAYER_PROBE_PASS");
                        Environment.Exit(0);
                    }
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
                // 首帧也泵一次：可选模块在 OnEngineStarting / 首个 OnTick 的引擎级诊断（音频解析器、
                // 粒子/物理配置）能立刻出现在 player.log；之后仍每 10 帧泵一次。
                if (++_debugPumpTick != 1 && _debugPumpTick % 10 != 0) return;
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
            // 必选模块（渲染/脚本/资源管理）+ 基础设施服务：Player 直接引用，始终启用。
            Services.AddService(typeof(IRenderManagerInitializer), new RenderManagerInitializer());
            Services.AddService(typeof(ICameraFactory), new Camera2DFactory());
            Services.AddService(typeof(IInputPipelineInitializer), new InputPipelineInitializer());
            Services.AddService(typeof(IResourceManagerInitializer), new ResourceManagerInitializer());
            Services.AddService(typeof(IScriptSystemInitializer), new ScriptManagerInitializer());

            // 可选模块（audio/physics/animation/particles/triggers/tilemap/gui/ai/save）：
            // 仅已加载并自注册到 EngineModuleRegistry 的模块会注册自己的 Initializer（音频/物理/触发器/粒子/AI/存档）。
            // 未启用的模块 DLL 未被加载 ⇒ 对应服务不存在 ⇒ 引擎按既有约定静默禁用对应子系统。
            EngineModuleRegistry.RegisterServices(this);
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

        /// <summary>
        /// 只扫描当前已加载的引擎程序集（并排除未启用模块程序集），替代会加载目录内全部
        /// <c>StoneEngine*.dll</c> 的 <see cref="SceneComponentRegistry.ScanEngineAssemblies"/>。
        /// <para>
        /// 全量宿主目录里同时存在已启用与未启用（或被构建 staging 裁剪掉）的模块 DLL；若按目录扫，
        /// 会把禁用模块也 <see cref="Assembly.LoadFrom(string)"/> 进来并触发其 <c>[ModuleInitializer]</c>，
        /// 导致“未启用模块仍生效”。这里只信任 <see cref="EngineModuleHost"/> 按 manifest 加载的可选模块 +
        /// Player 静态引用链已加载的基础设施/必选模块。
        /// </para>
        /// </summary>
        private static int ScanEnabledEngineAssemblies(SceneComponentRegistry registry, GameProjectManifest manifest,
            out List<Type> skipped)
        {
            skipped = new List<Type>();
            var enabledAssemblies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string id in EngineModuleCatalog.ResolveEnabled(manifest.EnabledModules))
            {
                if (EngineModuleCatalog.Find(id) is { } def) enabledAssemblies.Add(def.AssemblyName);
            }

            int count = 0;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                string? name = assembly.GetName().Name;
                if (string.IsNullOrEmpty(name) || !name!.StartsWith("StoneEngine", StringComparison.Ordinal)) continue;
                if (string.Equals(name, "StoneEngine.Editor", StringComparison.OrdinalIgnoreCase)) continue;
                EngineModuleDefinition? moduleDef = EngineModuleCatalog.FindByAssemblyName(name);
                if (moduleDef != null && !enabledAssemblies.Contains(name)) continue; // 禁用模块即使被加载也不注册组件
                if (!seen.Add(name)) continue;
                count += registry.ScanAssembly(assembly, out List<Type> moduleSkipped);
                skipped.AddRange(moduleSkipped);
            }
            return count;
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

        protected internal override void Tick(GameTime gameTime)
        {
            base.Tick(gameTime);
            // 可选模块每帧钩子（GUI 模块：presentation sync、--gui-resize-test 自检、--probe GUI 段等）。
            // 未启用/未加载的模块不在 EngineModuleRegistry 中，不会收到 OnTick。
            EngineModuleRegistry.OnTick(this, gameTime);
        }

        protected internal override void OnInitialize()
        {
            base.OnInitialize();

            // ★ --save-root（安全三包模式）：SaveSystem 在 InitializeComponents 阶段构造，彼时
            //   EngineGame.Instance 尚未赋值（BeginRun 才赋值），SaveSystem.ResolveDataRoot() 会回退
            //   AppContext.BaseDirectory（= 引擎缓存目录），而不是 RunningDirectory（= 资产缓存）。
            //   因此在场景/脚本初始化之前立即用 Core 的 ISaveSystem.SaveRoot 覆盖到 userData\Saves；
            //   这里只引用 Core 接口，不依赖可选 Save 模块（未启用 Save 时 GetService 返回 null）。
            if (_saveRoot != null)
            {
                if (GetService<ISaveSystem>() is { } saveSystem)
                {
                    saveSystem.SaveRoot = _saveRoot;
                    PlayerLog.Info($"[Save] 存档根（--save-root）：{_saveRoot}");
                }
                else
                {
                    PlayerLog.Warn("[Save] 未安装存档系统（未启用 save 模块），--save-root 未生效。");
                }
            }

            IsMouseVisible = true;
            ApplyWindowIcon();

            // 构建输出没有编辑器 AssetCatalog：先按 Content/assets.json 注册全部具名资产
            // （字体/GUI 字体、纹理等运行时按名加载都依赖它）。音频按名解析器由 Audio 模块在
            // OnEngineStarting 中安装（未启用 audio 模块时不存在，AudioSource 按原逻辑静默跳过）。
            ConfigureResourceManifest();

            // 工程级引擎配置：必须在场景装配前应用（物理重力/像素米、粒子全局参数等）。
            PlayerLog.Info($"引擎配置：{_manifest.EngineSettings?.Components?.Count ?? 0} 个组件节");
            foreach (string warning in EngineSettingsApplier.Apply(this, _manifest.EngineSettings))
                PlayerLog.Warn(warning);
            // 物理/粒子模块的配置诊断由各自 EngineModule 输出（模块可能未启用）。
            PlayerLog.Info($"引擎配置应用：GamePlayerInput={InputPipeline.GetLayer<GamePlayerInputLayer>()?.Enabled}");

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
            // ★ 不能用 SceneComponentRegistry.ScanEngineAssemblies：它会枚举并 Assembly.Load 目录内全部
            //   StoneEngine*.dll，把未启用/已裁剪的模块 DLL 也加载进来（触发其 [ModuleInitializer] 自注册）。
            //   改为只扫描当前已加载的引擎程序集，并过滤掉未启用模块程序集（正常情况下它们根本未被加载）。
            int registered = ScanEnabledEngineAssemblies(registry, _manifest, out var skipped);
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
            // 诊断/隔离性证据：场景装配后真正仍在注册表里的可选模块（应严格等于启用模块；禁用模块即使 DLL 残留在
            // 全量宿主目录里，也不应在此出现）。
            PlayerLog.Info("[Modules] 场景装配后已注册模块：" +
                           (EngineModuleRegistry.Modules.Count == 0
                               ? "（无）"
                               : string.Join(", ", EngineModuleRegistry.Modules.Select(m => m.Id))));
            // 隔离性兜底：显式清单下若场景装配阶段仍有未启用模块被加载并注册（例如目录全量扫描/第三方代码触发），
            // 说明其服务与钩子可能已生效 —— 明确报错退出，而不是带着“禁用模块仍在运行”继续。
            if (_manifest.EnabledModules != null)
            {
                var enabledIds = new HashSet<string>(
                    EngineModuleCatalog.ResolveEnabled(_manifest.EnabledModules), StringComparer.OrdinalIgnoreCase);
                var leaked = EngineModuleRegistry.Modules.Where(m => !enabledIds.Contains(m.Id)).Select(m => m.Id).ToList();
                if (leaked.Count > 0)
                {
                    PlayerLog.Error("[Modules] 场景装配期间检测到未启用模块被加载并注册：" + string.Join(", ", leaked) +
                                    "（禁用模块不应参与运行；请检查构建输出是否已按模块配置裁剪，以及程序集白名单是否生效）。");
                    Environment.Exit(2);
                }
            }
            // ★ 关卡槽：必须在 Scenes.Current 就绪后挂载（外壳场景已初始化/加载）
            MountLevelSlotIfConfigured(graph);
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
        // ★ 关卡目录属于游戏资产，必须相对 RunningDirectory（资产根）；安全三包/旧 Launcher 分离模式下
        //   AppContext.BaseDirectory 是引擎缓存目录，不含 Content，原先会找不到 .lvlset（旧分离包潜伏 bug）。
        string contentDir = System.IO.Path.Combine(RunningDirectory, "Content");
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
