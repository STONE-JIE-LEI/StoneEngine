using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using InputCode = StoneEngine.Core.InputCode;

namespace StoneEngine
{
    public partial class EngineGame : Game
    {
        private SceneManager _scenes;
        private SceneManager? _sceneStackOverride;
        private InputSystem _input;

        /// <summary>
        /// <b>当前活跃场景栈</b>：默认是编辑器/游戏自身的 <c>_scenes</c>；
        /// 运行会话（编辑器 F6 视口预览）可经 <see cref="BindSceneStack"/> 切到独立栈。
        /// <para>所有"读当前场景"的模块（渲染/物理/触发/粒子/光照/脚本）都必须经此属性取栈，
        /// 不要缓存 <see cref="SceneManager"/> 实例——否则会话切换后会继续驱动旧栈。</para>
        /// </summary>
        public SceneManager Scenes => _sceneStackOverride ?? _scenes;

        /// <summary>
        /// 活跃场景栈变化（<b>跨栈</b>）。默认栈与会话栈的 <c>SceneChanged</c> 都会冒泡到这里。
        /// <para>订阅场景切换请用本事件，不要订阅 <c>Scenes.SceneChanged</c>：
        /// 后者只覆盖"订阅时那一个栈"，会话切换后收不到任何通知（实测会静默失效）。</para>
        /// </summary>
        public event EventHandler<EventArgs>? SceneStackChanged;

        /// <summary>
        /// 切换活跃场景栈（null = 回到默认栈）。由会话宿主调用，成对使用。
        /// <para>只切"谁被读/被驱动"，不创建也不销毁场景；旧栈的组件需调用方自行 <c>Enabled=false</c>。</para>
        /// </summary>
        internal void BindSceneStack(SceneManager? stack)
        {
            if (ReferenceEquals(_sceneStackOverride, stack))
            {
                return;
            }
            if (_sceneStackOverride != null)
            {
                _sceneStackOverride.SceneChanged -= OnActiveStackSceneChanged;
            }
            _sceneStackOverride = stack;
            if (stack != null)
            {
                stack.SceneChanged += OnActiveStackSceneChanged;
            }
            SceneStackChanged?.Invoke(this, EventArgs.Empty);
        }

        private void OnActiveStackSceneChanged(object? sender, EventArgs e)
            => SceneStackChanged?.Invoke(this, e);

        /// <summary>
        /// 初始化引擎子系统（启动期由 <see cref="EngineGame.Initialize"/> 调用）：
        /// 创建场景管理器，并按渲染 → 音频 → 输入管线 → 资源管理器 → 脚本 → 物理 → 触发器 → 粒子 → AI → 存档
        /// 的顺序接线各子系统 Initializer（未注册的初始化为 null，走 <c>?.</c> 静默跳过）。
        /// 注意：此阶段 <see cref="EngineGame.Instance"/> 仍为 null，Initializer 内请使用传入的 game 引用。
        /// </summary>
        /// <remarks>
        /// <b>新增子系统时务必在此处追加消费</b>，否则该子系统会静默禁用；
        /// <c>StoneEngine.Scaffold verify-save</c> 的「宿主接线自检」会枚举 Core 中全部
        /// <c>I*Initializer</c> 并逐一核对本方法是否接线，遗漏会直接报 FAIL。
        /// </remarks>
        void InitializeComponents()
        {
            _scenes = new SceneManager(this);
            Components.Add(_scenes);
            // 默认栈也要把 SceneChanged 冒泡到宿主级事件，否则订阅方拿不到"非会话期"的切换。
            _scenes.SceneChanged += OnActiveStackSceneChanged;

            var initializer = Services.GetService(typeof(Core.IRenderManagerInitializer)) as Core.IRenderManagerInitializer;
            initializer?.Initialize(this, _spriteBatch);

            var audioInitializer = Services.GetService(typeof(Core.IAudioSystemInitializer)) as Core.IAudioSystemInitializer;
            audioInitializer?.Initialize(this);

            var inputPipelineInitializer = Services.GetService(typeof(Core.IInputPipelineInitializer)) as Core.IInputPipelineInitializer;
            inputPipelineInitializer?.Initialize(this);

            var resourceInitializer = Services.GetService(typeof(Core.IResourceManagerInitializer)) as Core.IResourceManagerInitializer;
            resourceInitializer?.Initialize(this);

            var scriptInitializer = Services.GetService(typeof(Core.IScriptSystemInitializer)) as Core.IScriptSystemInitializer;
            scriptInitializer?.Initialize(this);

            var physicsInitializer = Services.GetService(typeof(Core.IPhysicsControllerInitializer)) as Core.IPhysicsControllerInitializer;
            physicsInitializer?.Initialize(this);

            var triggerInitializer = Services.GetService(typeof(Core.ITriggerSystemInitializer)) as Core.ITriggerSystemInitializer;
            triggerInitializer?.Initialize(this);

            var particleInitializer = Services.GetService(typeof(Core.IParticleSystemInitializer)) as Core.IParticleSystemInitializer;
            particleInitializer?.Initialize(this);

            var aiInitializer = Services.GetService(typeof(Core.IAISystemInitializer)) as Core.IAISystemInitializer;
            aiInitializer?.Initialize(this);

            // 存档系统放在最后：其注册表要收拢各模块参与者，需在其它子系统接线之后，
            // 保证 engine.GetService<ISaveSystem>() 可用（未注册则静默禁用）。
            var saveInitializer = Services.GetService(typeof(Core.ISaveSystemInitializer)) as Core.ISaveSystemInitializer;
            saveInitializer?.Initialize(this);

            // ImGui 工具 UI（编辑器/调试面板）：依赖 GraphicsDevice 即可，绘制次序在 RenderManager 之后
            // （ImGuiSystem.DrawOrder=1000）。未注册则静默禁用。
            var imguiInitializer = Services.GetService(typeof(Core.IImGuiInitializer)) as Core.IImGuiInitializer;
            imguiInitializer?.Initialize(this);
        }

        /// <summary>扫描主程序集，把实现 <see cref="Core.IGameService"/> 的类型注册到 <see cref="GameServiceLocator"/>。</summary>
        void ScanGameService()
        {
            GameServiceLocator.TargetGame = this;
            GameServiceLocator.ScanAssembly(typeof(EngineGame).Assembly);
        }

        /// <summary>
        /// 创建输入系统并注册默认设备/上下文/动作：
        /// 键盘鼠标设备、<c>GamePlay</c> 上下文，以及 Horizontal/Vertical/MouseX/MouseY 四个内置轴动作。
        /// </summary>
        void InitializeInput()
        {
            _input = new InputSystem();
            // ★ 输入焦点门控：设备层据此在窗口失焦/被遮挡时清空按键类量（消除输入穿透、防粘键）
            _input.InputFocusProvider = () => IsInputFocused;
            Input.SetInput(_input);
            var keyboard = _input.Devices["Keyboard"];
            var mouse = _input.Devices["Mouse"];
            var gamePlayContext = new InputContext("GamePlay");
            _input.PushContext(gamePlayContext);
            var horizontalAxisAction = new InputAction("Horizontal");
            horizontalAxisAction.AddBinding(InputCode.KeyD, keyboard, 1f);
            horizontalAxisAction.AddBinding(InputCode.KeyA, keyboard, -1f);
            horizontalAxisAction.AddBinding(InputCode.KeyRight, keyboard, 1f);
            horizontalAxisAction.AddBinding(InputCode.KeyLeft, keyboard, -1f);
            var verticalAxisAction = new InputAction("Vertical");
            verticalAxisAction.AddBinding(InputCode.KeyW, keyboard, 1f);
            verticalAxisAction.AddBinding(InputCode.KeyS, keyboard, -1f);
            verticalAxisAction.AddBinding(InputCode.KeyUp, keyboard, 1f);
            verticalAxisAction.AddBinding(InputCode.KeyDown, keyboard, -1f);
            var mouseXAction = new InputAction("MouseX");
            mouseXAction.AddBinding(InputCode.MouseDeltaX, mouse, 0.2f);
            var mouseYAction = new InputAction("MouseY");
            mouseYAction.AddBinding(InputCode.MouseDeltaY, mouse, -0.2f);
            gamePlayContext.Register(horizontalAxisAction);
            gamePlayContext.Register(verticalAxisAction);
            gamePlayContext.Register(mouseXAction);
            gamePlayContext.Register(mouseYAction);  
        }

        /// <summary>
        /// 从 .xnb 编译效果文件加载 Effect。
        /// </summary>
        /// <param name="filePath">.xnb 文件绝对路径。</param>
        /// <param name="graphicsDevice">图形设备。</param>
        /// <returns>创建的 Effect。</returns>
        public Effect LoadEffectFromFile(string filePath, GraphicsDevice graphicsDevice)
        {
            byte[] shaderBytes = ResourceHelper.LoadBytes(filePath);
            Effect effect = new Effect(graphicsDevice, shaderBytes);
            return effect;
        }

        /// <summary>
        /// 通过 MonoGame Content Pipeline 加载编译后的 .xnb SpriteFont。
        /// </summary>
        /// <param name="name">资源名（相对 <c>Content.RootDirectory</c>，不含扩展名）。
        /// 例如 <c>"fonts/source_han_sans_16px_regular"</c> 对应
        /// <c>Content/fonts/source_han_sans_16px_regular.xnb</c>。</param>
        /// <returns>加载好的 <see cref="SpriteFont"/>。</returns>
        /// <remarks>
        /// 调用前需先用 MGCB（MonoGame Content Builder）把 .spritefont 编译为 .xnb，
        /// 输出到运行目录的 <c>Content/&lt;相对路径&gt;.xnb</c>。
        /// 内置思源黑体 16px 的 .spritefont 已在
        /// <c>StoneEngine.Rendering/font_sources/source_han_sans_16px_regular.spritefont</c>，
        /// 用户需自行执行 MGCB 编译，或参考 FontStashSharp 方案做运行时 TTF 加载。
        /// </remarks>
        public SpriteFont LoadSpriteFont(string name)
        {
            return Content.Load<SpriteFont>(name);
        }
    }
}
