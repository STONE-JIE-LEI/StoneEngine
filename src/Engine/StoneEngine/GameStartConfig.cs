using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;
using Color = Microsoft.Xna.Framework.Color;

namespace StoneEngine
{
    /// <summary>
    /// 游戏启动配置：在 <see cref="EngineGame"/> 构造阶段（即“启动游戏前”）集中描述窗口与渲染参数，
    /// 取代引擎构造函数中写死的默认值。未显式传入时，<see cref="Default"/> 与 <see cref="EngineGame"/>
    /// 原构造函数的写死值完全一致，保证向后兼容。
    /// </summary>
    public sealed class GameStartConfig
    {
        /// <summary>游戏窗口标题（null 表示不覆盖引擎默认标题）。</summary>
        public string WindowTitle { get; set; }

        /// <summary>启动时窗口/后备缓冲宽度（像素，工作区尺寸）。默认 1280。</summary>
        public int BackBufferWidth { get; set; } = 1280;

        /// <summary>启动时窗口/后备缓冲高度（像素，工作区尺寸）。默认 720。</summary>
        public int BackBufferHeight { get; set; } = 720;

        /// <summary>
        /// 虚拟分辨率（设计分辨率）。默认 1920×1080。
        /// <para>
        /// ★ task-20 口径：<see cref="EngineGame.AutoVirtualResolution"/>=true（默认）时本值仅作构造初值，
        /// LoadContent/首帧起会被同步为实际 BackBuffer 尺寸（"虚拟/缓冲=实际窗口"），自定义宿主设置的值不再生效；
        /// 仅当宿主显式设 <c>AutoVirtualResolution=false</c>（如 Editor 保持设计分辨率口径）时才沿用本值。
        /// </para>
        /// </summary>
        public Size2 VirtualResolution { get; set; } = new Size2(1920, 1080);

        /// <summary>视口适配模式（信箱/拉伸）。默认 <see cref="ViewportAdapterMode.LetterBox"/>。</summary>
        public ViewportAdapterMode AdapterMode { get; set; } = ViewportAdapterMode.LetterBox;

        /// <summary>是否全屏。默认 false。</summary>
        public bool IsFullScreen { get; set; }

        /// <summary>是否使用硬件显示模式切换（全屏时相关）。默认 false。</summary>
        public bool HardwareModeSwitch { get; set; }

        /// <summary>是否同步垂直刷新（开启减少撕裂，但可能限制帧率）。默认 false。</summary>
        public bool SynchronizeWithVerticalRetrace { get; set; }

        /// <summary>图形配置文件（影响可创建的最大纹理/渲染目标尺寸等）。默认 <see cref="GraphicsProfile.HiDef"/>。</summary>
        public GraphicsProfile GraphicsProfile { get; set; } = GraphicsProfile.HiDef;

        /// <summary>是否允许用户拖拽缩放窗口。默认 true（关闭则由引擎在窗口尺寸变化时适配画面）。</summary>
        public bool AllowUserResizing { get; set; } = true;

        /// <summary>目标最大帧率（≤0 表示不限帧）。默认 60。</summary>
        public int TargetFrameRate { get; set; } = 60;

        /// <summary>
        /// 与 <see cref="EngineGame"/> 构造函数原写死值完全一致的默认配置。
        /// 未传入配置时（<c>new EngineGame()</c> 或 <c>base()</c> 无参）内部即使用此默认。
        /// </summary>
        public static GameStartConfig Default => new GameStartConfig();
    }
}
