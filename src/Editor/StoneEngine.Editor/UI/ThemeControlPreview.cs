using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.GUI;
using XnaColor = Microsoft.Xna.Framework.Color;

namespace StoneEngine.Editor.UI
{
    /// <summary>
    /// 主题编辑器的单控件实时预览：把选中控件克隆成独立资产，离屏渲染到 RT，再交给 ImGui 显示。
    ///
    /// <para>为什么这样做：主题是全局的（<see cref="UITheme.Current"/>），面板编辑时已经把工作副本 Apply 上去了，
    /// 所以这里只需要在**主题变化或控件/尺寸变化**时重画一次，就能得到"这个控件在当前配色下的真实样子"，
    /// 而不是拿色块示意糊弄。</para>
    ///
    /// <para>重建判据：控件 Guid + 画布尺寸 + <see cref="UITheme.Current"/> 的引用（Apply 每次传新克隆 ⇒ 引用必变）。</para>
    /// </summary>
    public sealed class ThemeControlPreview : IDisposable
    {
        private readonly EditorApp _app;
        private Desktop? _desktop;
        private RenderTarget2D? _target;
        private nint _textureId;
        private string _stamp = string.Empty;

        public ThemeControlPreview(EditorApp app) => _app = app;

        /// <summary>当前预览图尺寸（未渲染时为 1x1）。</summary>
        public int Width { get; private set; } = 1;

        /// <summary>当前预览图尺寸（未渲染时为 1x1）。</summary>
        public int Height { get; private set; } = 1;

        /// <summary>最近一次渲染的失败原因（成功为 null）。</summary>
        public string? LastError { get; private set; }

        /// <summary>
        /// 确保预览纹理可用；返回 ImGui 纹理句柄（0 = 不可用）。
        /// </summary>
        public nint Ensure(GuiNodeData? node, int width, int height, XnaColor background)
        {
            LastError = null;
            if (node == null) { LastError = "未选择控件"; return 0; }
            if (IsUnsupported(node.Type)) { LastError = $"「{node.Type}」不支持单独预览"; return 0; }
            GraphicsDevice? device = _app.GraphicsDevice;
            if (device == null || _app.ImGui == null) { LastError = "图形设备未就绪"; return 0; }

            int w = Math.Clamp(width, 48, 2048);
            int h = Math.Clamp(height, 48, 2048);
            string stamp = $"{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(node)}|{node.Type}|{node.Width}x{node.Height}"
                + $"|{w}x{h}|{System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(UITheme.Current)}";
            if (stamp == _stamp && _textureId != 0) return _textureId;

            try
            {
                // ★ 纹理只在尺寸变化时重建（反复 Register/Unregister 会让 ImGui 后端句柄表抖动，
                //   连续渲染多种控件时曾直接段错误）；内容变化只重画到现有 RT。
                if (_target == null || _target.Width != w || _target.Height != h)
                {
                    ReleaseTarget();
                    _target = new RenderTarget2D(device, w, h, false, SurfaceFormat.Color,
                        DepthFormat.None, 0, RenderTargetUsage.DiscardContents);
                    _textureId = _app.ImGui.RegisterTexture(_target);
                    Width = w;
                    Height = h;
                }

                Desktop desktop = EnsureDesktop();
                foreach (StoneEngine.GUI.Control existing in new List<StoneEngine.GUI.Control>(desktop.Controls))
                    desktop.RemoveControl(existing);
                desktop.SurfaceSizeOverride = new Microsoft.Xna.Framework.Point(w, h);

                // 克隆一份，外面包一层透明容器再作为资产根：
                //   - CheckBox / Label 这类"自动尺寸 + 文本画在 Bounds 外"的控件需要有父容器，
                //     否则 TextScissor 按自身矩形裁剪，文字会被裁掉（截图里 CheckBox 只有方框没有文字）。
                //   - 容器不设背景（透明），底衬由 RT Clear 决定。
                // 不放宿主 Panel：Panel 会带来两块副作用——
                //   1) 它有主题 Surface 底色，把 RGB 差 8 级的 TrackBar 值条（AccentMuted）吃掉，看起来像"轨道被砍了一半"；
                //   2) 它引入默认内边距/裁剪，GameForm 的关闭按钮边框被挤出去。
                // 单控件直接作为资产根（isRoot:false）即可，底衬由 RT Clear 决定。
                GuiNodeData root = node.Clone();
                int designW = Math.Max(1, node.Width);
                int designH = Math.Max(1, node.Height);
                root.X = 0;
                root.Y = 0;
                var asset = new GuiTreeAsset
                {
                    Name = "theme_preview",
                    DesignWidth = designW,
                    DesignHeight = designH,
                    Root = root,
                };
                float scale = MathF.Min(1f, MathF.Min(w / (float)designW, h / (float)designH));
                var transform = new GuiDesignTransform(scale, scale,
                    (w - designW * scale) * 0.5f, (h - designH * scale) * 0.5f);

                var warnings = new List<string>();
                // ★ 必须用 BuildComposite（内部 isRoot:false）：Build 会把根节点当"屏幕根 Panel"处理，
                //   强制透明 + 输入穿透 ⇒ Button/Panel 的背景根本不会被画出来（预览一片纯色）。
                GuiTreeBuilder.BuildComposite(desktop, asset, warnings, _app.ResolveGuiTexture, null, transform);

                // CheckBox / Label 把 Font 存在自己的 _textRenderable 里，挂载继承不一定落到那里；
                // 这里统一把缺失的字体补成桌面默认字体，否则文字永远不画（只有方框/空白）。
                if (desktop.DefaultFont != null)
                {
                    foreach (StoneEngine.GUI.Control top in desktop.Controls)
                        FillMissingFont(top, desktop.DefaultFont);
                }

                RenderTargetBinding[] previous = device.GetRenderTargets();
                try
                {
                    device.SetRenderTarget(_target);
                    device.Clear(background);
                    desktop.Draw(new GameTime());
                }
                finally
                {
                    if (previous.Length == 0) device.SetRenderTarget(null);
                    else device.SetRenderTargets(previous);
                }

                // ★ 画完就清空：这个 Desktop 只用于离屏渲染，绝不能留着控件被主循环再画一次
                //   （用户反馈"主题编辑器开着时退出 UI 编辑模式，视口里 UI 还残留"就是它）。
                foreach (StoneEngine.GUI.Control existing in new List<StoneEngine.GUI.Control>(desktop.Controls))
                    desktop.RemoveControl(existing);

                _stamp = stamp;
                if (desktop.DefaultFont == null) LastError = "[无默认字体]";
                else if (warnings.Count > 0) LastError = string.Join("；", warnings);
                return _textureId;
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException
                                       or ArgumentException or IndexOutOfRangeException)
            {
                LastError = ex.Message;
                _stamp = string.Empty;
                return 0;
            }
        }

        /// <summary>
        /// 自检：统计预览纹理里"非背景"像素占比，用来证明控件真的被画出来了
        /// （只拿到纹理句柄不代表画面正确）。
        /// </summary>
        public float MeasureNonBackgroundRatio(XnaColor background, out int total)
        {
            total = 0;
            if (_target == null) return 0f;
            int w = _target.Width;
            int h = _target.Height;
            total = w * h;
            var pixels = new XnaColor[total];
            try
            {
                _target.GetData(pixels);
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException)
            {
                return 0f;
            }
            int nonBackground = 0;
            for (int i = 0; i < pixels.Length; i++)
            {
                if (pixels[i] != background) nonBackground++;
            }
            return total == 0 ? 0f : nonBackground / (float)total;
        }

        /// <summary>自检：把当前预览纹理存成 PNG（定位"画面上什么都没有"用）。</summary>
        public bool SavePreviewPng(string path)
        {
            if (_target == null) return false;
            try
            {
                using System.IO.FileStream stream = System.IO.File.Create(path);
                _target.SaveAsPng(stream, _target.Width, _target.Height);
                return true;
            }
            catch (Exception ex) when (ex is System.IO.IOException or InvalidOperationException)
            {
                return false;
            }
        }

        private static void FillMissingFont(StoneEngine.GUI.Control control, StoneEngine.Rendering.Text.IFont font)
        {
            if (control.Font == null) control.Font = font;
            foreach (StoneEngine.GUI.Control child in control.Controls)
                FillMissingFont(child, font);
        }

        /// <summary>非法预览目标：页签依附 TabControl、提示层无视觉、组合控件依赖模板。</summary>
        private static bool IsUnsupported(string? type)
            => type is "TabPage" or "ToolTip" or "Composite";

        private Desktop EnsureDesktop()
        {
            if (_desktop == null)
            {
                _desktop = new Desktop(_app) { ImeHookEnabled = false };
                // ★ 离屏桌面必须自己绑文本渲染器，否则 Label/Button/CheckBox/NumericUpDown 的文字
                //   与 +/- 标签全都不画（Desktop.TextRenderer 为 internal set，只能用 AttachTextRenderer）。
                _desktop.AttachTextRenderer(
                    _app.GetRenderManager<StoneEngine.Rendering.RenderManager>()?.Renderers
                        .OfType<StoneEngine.Rendering.Text.TextRenderer>().FirstOrDefault());
            }
            return _desktop;
        }

        private void ReleaseTarget()
        {
            if (_textureId != 0)
            {
                _app.ImGui?.UnregisterTexture(_textureId);
                _textureId = 0;
            }
            _target?.Dispose();
            _target = null;
            _stamp = string.Empty;
        }

        public void Dispose()
        {
            ReleaseTarget();
            _desktop?.Dispose();
            _desktop = null;
        }
    }
}
