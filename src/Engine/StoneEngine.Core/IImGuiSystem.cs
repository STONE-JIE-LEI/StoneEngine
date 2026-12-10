using System;

namespace StoneEngine.Core
{
    /// <summary>ImGui 帧回调：在 ImGui 每帧 Begin/End 之间调用，绘制 UI。</summary>
    public delegate void ImGuiFrameCallback();

    /// <summary>
    /// ImGui 系统服务契约。由 <c>StoneEngine.ImGui.ImGuiSystem</c> 实现，经
    /// <c>IImGuiInitializer</c> 接入并通过原生 <c>Services.AddService(typeof(IImGuiSystem), ...)</c>
    /// 注册。编辑器/调试工具用它驱动 ImGui 渲染、输入桥与纹理注册。
    /// </summary>
    public interface IImGuiSystem : IDisposable
    {
        /// <summary>是否已初始化（上下文/字体/输入桥就绪）。</summary>
        bool IsInited { get; }

        /// <summary>ImGui 本帧是否希望占用键盘输入（UI 聚焦时返回 true，应屏蔽游戏输入）。</summary>
        bool WantCaptureKeyboard { get; }

        /// <summary>ImGui 本帧是否希望占用鼠标输入（UI 悬停时返回 true，应屏蔽游戏输入）。</summary>
        bool WantCaptureMouse { get; }

        /// <summary>
        /// 每帧 ImGui 布局回调：系统在 <c>NewFrame</c> 后、<c>Render</c> 前先后引发该事件，
        /// 订阅者在此绘制 ImGui 控件。
        /// </summary>
        event ImGuiFrameCallback? OnFrame;

        /// <summary>
        /// 注册纹理供 <c>ImGui.Image/DrawImage</c> 使用，返回稳定的纹理 ID（作为
        /// <c>ImTextureID</c> 传给 ImGui，实为 <c>nint</c>）。传入 null 返回 0。纹理失效时调用
        /// <see cref="UnregisterTexture"/>。
        /// </summary>
        nint RegisterTexture(Microsoft.Xna.Framework.Graphics.Texture2D? texture);

        /// <summary>反注册纹理 ID，释放对纹理的引用（幂等）。★ 只反注册句柄，不释放 GPU 资源 —— Texture2D 由注册方自行 Dispose。</summary>
        void UnregisterTexture(nint id);

        /// <summary>
        /// ImGui 图像纹理采样状态（默认 <c>LinearClamp</c> 平滑）。
        /// <para>像素风纹理查看器可临时切 <c>PointClamp</c> 换取放大锐利；渲染批次单采样，
        /// 故该状态对当帧全部 ImGui 图像生效（UI/字体按设计分辨率 1:1 渲染，不受影响）。</para>
        /// </summary>
        Microsoft.Xna.Framework.Graphics.SamplerState ImageSampler { get; set; }
    }
}