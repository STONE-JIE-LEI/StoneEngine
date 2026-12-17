using System;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;

namespace StoneEngine.Runtime
{
    /// <summary>
    /// 独立运行游戏的窗口/虚拟分辨率设置。
    /// <para>
    /// 保存在编辑器 <c>.smgproj</c> 的 <c>PlayWindow</c> 字段中，构建独立运行时写入
    /// <c>game.json</c> 的 <c>window</c> 节点。字段与 <see cref="GameStartConfig"/> 一一对应，
    /// 但用简单可序列化的 int/string 表达，便于手编与跨版本兼容。
    /// </para>
    /// </summary>
    public sealed class GameWindowSettings
    {
        /// <summary>窗口标题；空表示回退到工程名。</summary>
        public string Title { get; set; } = string.Empty;

        /// <summary>虚拟（设计）分辨率宽。默认 1280。</summary>
        public int VirtualWidth { get; set; } = 1280;

        /// <summary>虚拟（设计）分辨率高。默认 720。</summary>
        public int VirtualHeight { get; set; } = 720;

        /// <summary>启动窗口/后备缓冲宽。默认 1024。</summary>
        public int WindowWidth { get; set; } = 1024;

        /// <summary>启动窗口/后备缓冲高。默认 768。</summary>
        public int WindowHeight { get; set; } = 768;

        /// <summary>视口适配模式：<c>LetterBox</c>（默认）或 <c>Stretch</c>。</summary>
        public string AdapterMode { get; set; } = nameof(ViewportAdapterMode.LetterBox);

        /// <summary>是否允许用户拖拽缩放窗口。默认 true。</summary>
        public bool AllowResizing { get; set; } = true;

        /// <summary>是否垂直同步。默认 false。</summary>
        public bool Vsync { get; set; }

        /// <summary>目标帧率；&lt;=0 表示不限帧。默认 60。</summary>
        public int TargetFrameRate { get; set; } = 60;

        /// <summary>是否以全屏启动。默认 false。</summary>
        public bool FullScreen { get; set; }

        /// <summary>全屏时是否使用硬件显示模式切换。默认 false。</summary>
        public bool HardwareModeSwitch { get; set; }

        /// <summary>图形配置：<c>HiDef</c>（默认）或 <c>Reach</c>。仅独立运行启动时生效。</summary>
        public string GraphicsProfile { get; set; } = nameof(global::Microsoft.Xna.Framework.Graphics.GraphicsProfile.HiDef);

        /// <summary>把非法/越界值收敛到可启动范围（构建前调用，避免运行期崩在 GraphicsDevice）。</summary>
        public void Normalize()
        {
            WindowWidth = ClampDimension(WindowWidth, 1280);
            WindowHeight = ClampDimension(WindowHeight, 720);
            // ★ 2026-12-13：虚拟分辨率不再有独立来源 —— 它就是窗口尺寸（设计画布 = Play 窗口）。
            //   手改 .smgproj / 旧工程里 1280×720 vs 1600×900 这种不一致，在 Normalize 时统一收敛，
            //   避免"编辑器设计画布与 Player 窗口两个口径"的经典错位。
            VirtualWidth = WindowWidth;
            VirtualHeight = WindowHeight;
            if (TargetFrameRate < 0) TargetFrameRate = 0;
            if (string.IsNullOrWhiteSpace(AdapterMode)) AdapterMode = nameof(ViewportAdapterMode.LetterBox);
            if (!Enum.TryParse<ViewportAdapterMode>(AdapterMode.Trim(), ignoreCase: true, out var mode))
                mode = ViewportAdapterMode.LetterBox;
            AdapterMode = mode.ToString();

            if (!Enum.TryParse<global::Microsoft.Xna.Framework.Graphics.GraphicsProfile>(
                    GraphicsProfile?.Trim(), ignoreCase: true, out var profile))
            {
                profile = global::Microsoft.Xna.Framework.Graphics.GraphicsProfile.HiDef;
            }
            GraphicsProfile = profile.ToString();
        }

        private static int ClampDimension(int value, int fallback)
            => value < 64 ? fallback : Math.Min(value, 16384);

        /// <summary>解析适配模式；非法值回退 <see cref="ViewportAdapterMode.LetterBox"/>。</summary>
        public ViewportAdapterMode ResolveAdapterMode()
            => Enum.TryParse<ViewportAdapterMode>(AdapterMode, ignoreCase: true, out var mode)
                ? mode
                : ViewportAdapterMode.LetterBox;

        /// <summary>解析图形配置；非法值回退 HiDef。</summary>
        public global::Microsoft.Xna.Framework.Graphics.GraphicsProfile ResolveGraphicsProfile()
            => Enum.TryParse<global::Microsoft.Xna.Framework.Graphics.GraphicsProfile>(
                    GraphicsProfile, ignoreCase: true, out var profile)
                ? profile
                : global::Microsoft.Xna.Framework.Graphics.GraphicsProfile.HiDef;

        /// <summary>转成引擎启动配置；<paramref name="fallbackTitle"/> 用于标题为空时。</summary>
        public GameStartConfig ToStartConfig(string? fallbackTitle = null)
        {
            Normalize();
            return new GameStartConfig
            {
                WindowTitle = string.IsNullOrWhiteSpace(Title) ? fallbackTitle : Title,
                BackBufferWidth = WindowWidth,
                BackBufferHeight = WindowHeight,
                VirtualResolution = new Size2(VirtualWidth, VirtualHeight),
                AdapterMode = ResolveAdapterMode(),
                IsFullScreen = FullScreen,
                HardwareModeSwitch = HardwareModeSwitch,
                GraphicsProfile = ResolveGraphicsProfile(),
                SynchronizeWithVerticalRetrace = Vsync,
                AllowUserResizing = AllowResizing,
                TargetFrameRate = TargetFrameRate,
            };
        }

        /// <summary>深拷贝（编辑器不会把运行时对象直接交给后台构建线程）。</summary>
        public GameWindowSettings Clone() => new()
        {
            Title = Title,
            VirtualWidth = VirtualWidth,
            VirtualHeight = VirtualHeight,
            WindowWidth = WindowWidth,
            WindowHeight = WindowHeight,
            AdapterMode = AdapterMode,
            AllowResizing = AllowResizing,
            Vsync = Vsync,
            TargetFrameRate = TargetFrameRate,
            FullScreen = FullScreen,
            HardwareModeSwitch = HardwareModeSwitch,
            GraphicsProfile = GraphicsProfile,
        };
    }
}
