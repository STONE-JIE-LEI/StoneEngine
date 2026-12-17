using System;
using System.Text.Json.Serialization;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Core;

namespace StoneEngine.Runtime
{
    /// <summary>
    /// 独立运行游戏的窗口设置（初始窗口大小 + 窗口行为）。
    /// <para>
    /// 保存在编辑器 <c>.smgproj</c> 的 <c>PlayWindow</c> 字段中，构建独立运行时写入
    /// <c>game.json</c> 的 <c>window</c> 节点。字段与 <see cref="GameStartConfig"/> 一一对应，
    /// 但用简单可序列化的 int/string 表达，便于手编与跨版本兼容。
    /// </para>
    /// <para>
    /// ★ task-20 口径：<b>虚拟分辨率 = 后备缓冲 = 实际窗口大小</b>（Player 运行期随窗口 resize 自动跟随），
    /// 不再有独立配置；`VirtualWidth/Height` 仅为兼容旧代码保留的**只读派生属性**（= WindowWidth/Height），
    /// 不参与 JSON 序列化，旧工程里的旧值读取时忽略。`WindowWidth/Height` 仍作为**初始窗口大小**配置
    /// （启动时窗口大小；运行中可拖拽缩放/全屏）。画面清晰度/性能改由
    /// <see cref="RenderingSettings.RenderResolutionMode"/>（渲染分辨率）控制。
    /// </para>
    /// </summary>
    public sealed class GameWindowSettings
    {
        /// <summary>窗口标题；空表示回退到工程名。</summary>
        public string Title { get; set; } = string.Empty;

        /// <summary>
        /// 兼容只读派生：虚拟（设计）分辨率宽恒等于 <see cref="WindowWidth"/>。
        /// <para>★ 真实运行期的虚拟分辨率 = 实际窗口客户区（由 <see cref="EngineGame.AutoVirtualResolution"/> 同步，
        /// 可被拖拽/全屏改变）；本属性仅供尚未迁移的旧调用点/编辑器设计口径读取，不再写入 JSON（旧值忽略）。</para>
        /// </summary>
        [JsonIgnore]
        public int VirtualWidth => WindowWidth;

        /// <summary>兼容只读派生：虚拟（设计）分辨率高恒等于 <see cref="WindowHeight"/>；不写入 JSON。</summary>
        [JsonIgnore]
        public int VirtualHeight => WindowHeight;

        /// <summary>初始窗口宽（启动时客户区/后备缓冲大小；运行中随实际窗口 resize 变化）。默认 1024。</summary>
        public int WindowWidth { get; set; } = 1024;

        /// <summary>初始窗口高（启动时客户区/后备缓冲大小；运行中随实际窗口 resize 变化）。默认 768。</summary>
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
            // ★ task-20：VirtualWidth/Height 为只读派生（= WindowWidth/Height），不再需要（也不能）单独赋值。
            //   Player 运行期 VirtualResolution 会由 EngineGame.AutoVirtualResolution 同步为实际 BackBuffer。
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
