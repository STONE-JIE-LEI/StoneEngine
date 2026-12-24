using System;
using System.Collections.Generic;
using XnaKeys = Microsoft.Xna.Framework.Input.Keys;
using XnaPoint = Microsoft.Xna.Framework.Point;
using XnaKeyboardState = Microsoft.Xna.Framework.Input.KeyboardState;
using XnaMouseState = Microsoft.Xna.Framework.Input.MouseState;
using XnaGameTime = Microsoft.Xna.Framework.GameTime;
using XnaIGameComponent = Microsoft.Xna.Framework.IGameComponent;
using XnaIUpdateable = Microsoft.Xna.Framework.IUpdateable;

namespace StoneEngine.Core
{
    /// <summary>
    /// 鼠标按键枚举（用于输入消费追踪）。
    /// </summary>
    public enum MouseButton
    {
        Left,
        Right,
        Middle,
        X1,
        X2
    }

    /// <summary>
    /// 单帧输入快照：包含当前帧与上一帧的设备原始状态。
    /// 由 InputPipeline 在每帧 Update 阶段从 InputSystem 设备采样后创建，
    /// 传递给所有 InputLayer 的 ProcessInput。
    /// </summary>
    public readonly struct InputSnapshot
    {
        /// <summary>当前帧键盘状态。</summary>
        public readonly XnaKeyboardState KeyboardCurrent;

        /// <summary>上一帧键盘状态。</summary>
        public readonly XnaKeyboardState KeyboardPrevious;

        /// <summary>当前帧鼠标状态。</summary>
        public readonly XnaMouseState MouseCurrent;

        /// <summary>上一帧鼠标状态。</summary>
        public readonly XnaMouseState MousePrevious;

        /// <summary>当前鼠标位置（屏幕像素）。</summary>
        public readonly XnaPoint MousePosition;

        /// <summary>鼠标位移增量（本帧 - 上一帧）。</summary>
        public readonly XnaPoint MouseDelta;

        /// <summary>滚轮增量（本帧 - 上一帧）。</summary>
        public readonly int ScrollWheelDelta;

        public InputSnapshot(
            XnaKeyboardState keyboardCurrent,
            XnaKeyboardState keyboardPrevious,
            XnaMouseState mouseCurrent,
            XnaMouseState mousePrevious,
            XnaPoint mousePosition,
            XnaPoint mouseDelta,
            int scrollWheelDelta)
        {
            KeyboardCurrent = keyboardCurrent;
            KeyboardPrevious = keyboardPrevious;
            MouseCurrent = mouseCurrent;
            MousePrevious = mousePrevious;
            MousePosition = mousePosition;
            MouseDelta = mouseDelta;
            ScrollWheelDelta = scrollWheelDelta;
        }
    }

    /// <summary>
    /// 每帧输入消费追踪器。记录哪些键、鼠标按钮、动作被高优先级层消费，
    /// 下层通过 IsXxxConsumed 查询跳过已消费的输入。
    /// </summary>
    public interface IConsumedInput
    {
        bool IsKeyConsumed(XnaKeys key);
        bool IsMouseButtonConsumed(MouseButton button);
        bool IsActionConsumed(string actionName);
        bool IsAllKeyboardConsumed { get; }
        bool IsAllMouseConsumed { get; }

        void Consume(XnaKeys key);
        void Consume(MouseButton button);
        void Consume(string actionName);
        void ConsumeAllKeyboard();
        void ConsumeAllMouse();
    }

    /// <summary>
    /// 输入轮询层接口。每帧由 InputPipeline 按优先级（低数字 = 高优先级 = 先处理）调用。
    /// 层在 ProcessInput 中自行决定消费哪些输入（标记到 consumed），下层自动跳过。
    /// </summary>
    public interface IInputLayer
    {
        string Name { get; }
        int Priority { get; set; }
        bool Enabled { get; set; }
        void ProcessInput(in InputSnapshot snapshot, IConsumedInput consumed);
    }

    /// <summary>
    /// 输入管线接口：系统级 GameComponent，管理输入层的注册与每帧分发。
    /// </summary>
    public interface IInputPipeline : XnaIGameComponent, XnaIUpdateable
    {
        IInputLayer this[string name] { get; }
        void RegisterLayer(IInputLayer layer);
        bool UnregisterLayer(string name);
        T GetLayer<T>() where T : class, IInputLayer;
        /// <summary>按规范层名或别名取层；未注册返回 null。</summary>
        IInputLayer GetLayer(string layerName);
        /// <summary>已注册的层别名（alias → 规范层名；含按类型名自动登记的别名）。</summary>
        IReadOnlyDictionary<string, string> LayerAliases { get; }
        /// <summary>为已注册层登记自定义别名；已指向同层时幂等返回 false。</summary>
        bool RegisterLayerAlias(string alias, string layerName);
        /// <summary>移除层别名；不存在返回 false。</summary>
        bool UnregisterLayerAlias(string alias);
        IConsumedInput CurrentConsumed { get; }
        InputSnapshot CurrentSnapshot { get; }
    }

    /// <summary>
    /// 输入管线桥接初始化器接口（与 IRenderManagerInitializer / IAudioSystemInitializer 同模式）。
    /// 实现放在 StoneEngine 项目中，由用户游戏注册到 Services。
    /// </summary>
    public interface IInputPipelineInitializer
    {
        void Initialize(object game);
    }
}
