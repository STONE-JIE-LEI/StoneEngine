using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.GUI;
using StoneEngine.Rendering;
using StoneEngine.Rendering.Text;
using XnaColor = Microsoft.Xna.Framework.Color;
using XnaPoint = Microsoft.Xna.Framework.Point;

namespace StoneEngine.Editor.Gui
{
    /// <summary>
    /// 组合控件缩略图缓存：把 <c>.comc</c> 离屏渲染成 160×100 的小图，供 Toolbox / 检查器预览。
    /// <para>
    /// ★ 惰性 + LRU：只有真正显示时才渲染，最多缓存 <see cref="MaxEntries"/> 张；
    /// 超出按最久未用淘汰并**立刻释放 RT + 注销纹理**（ImGui 纹理不释放会泄漏 GPU 资源）。
    /// </para>
    /// <para>
    /// ★ 失效按 <c>.comc</c> 的 mtime：模板一保存（编辑器自己保存或外部改文件），下次取图自动重渲。
    /// </para>
    /// </summary>
    internal sealed class CompositeThumbnailCache : IDisposable
    {
        /// <summary>
        /// 缩略图宽（像素）。
        /// <para>★ 按「悬停放大到 1:1」的尺寸出图（320×200）：列表里只显示 48×30，
        /// 悬停时直接按原尺寸贴出来，不再二次放大糊成一片。</para>
        /// </summary>
        public const int Width = 320;

        /// <summary>缩略图高（像素）。</summary>
        public const int Height = 200;

        /// <summary>最多缓存多少张（LRU）。</summary>
        public const int MaxEntries = 16;

        /// <summary>缩略图画布底色（与独立预览面板一致，深色下也能看清边界）。</summary>
        private static readonly XnaColor CanvasColor = new(26, 28, 34, 255);

        private sealed class Entry
        {
            public RenderTarget2D Target = null!;
            public nint TextureId;
            public DateTime Stamp;
            public long LastUse;
        }

        private readonly EditorApp _app;
        private readonly Dictionary<string, Entry> _entries = new(StringComparer.OrdinalIgnoreCase);
        private long _tick;
        /// <summary>
        /// 所有缩略图共用同一个 Desktop：<see cref="Desktop"/> 构造时会订阅窗口 TextInput 而
        /// <c>Dispose</c> 不解绑（既有行为）⇒ 每张图各建一个会随保存次数累积处理器。
        /// </summary>
        private Desktop? _desktop;

        /// <summary>创建缓存（由 <see cref="EditorApp"/> 持有并负责 Dispose）。</summary>
        public CompositeThumbnailCache(EditorApp app) => _app = app ?? throw new ArgumentNullException(nameof(app));

        /// <summary>当前缓存的缩略图数量（自检泄漏护栏用）。</summary>
        public int Count => _entries.Count;

        /// <summary>
        /// 取某组合控件的缩略图纹理（0 = 不可用：模板缺失/设备未就绪/渲染失败）。
        /// </summary>
        public nint GetTexture(string? controlName)
        {
            string canonical = GuiComposite.NormalizeTemplateName(controlName);
            if (canonical.Length == 0) return 0;
            CompositeControlInfo? info = _app.FindCompositeControl(canonical);
            if (info == null || !File.Exists(info.Uri))
            {
                Remove(canonical);
                return 0;
            }
            DateTime stamp;
            try
            {
                stamp = File.GetLastWriteTimeUtc(info.Uri);
            }
            catch (Exception)
            {
                stamp = DateTime.MinValue;
            }
            if (_entries.TryGetValue(canonical, out Entry? cached))
            {
                cached.LastUse = ++_tick;
                if (cached.Stamp == stamp) return cached.TextureId;
                // 文件变了（保存/外部修改）⇒ 丢掉重渲。
                Remove(canonical);
            }
            return Render(canonical, stamp);
        }

        /// <summary>丢弃某组合控件的缩略图。</summary>
        public void Invalidate(string? controlName) => Remove(GuiComposite.NormalizeTemplateName(controlName));

        /// <summary>丢弃全部缩略图（保存工程/刷新目录时用）。</summary>
        public void InvalidateAll()
        {
            foreach (string key in new List<string>(_entries.Keys)) Remove(key);
        }

        private nint Render(string canonical, DateTime stamp)
        {
            GraphicsDevice? device = _app.GraphicsDevice;
            if (device == null || _app.ImGui == null) return 0;
            string? text = _app.ResolveCompositeControlText(canonical);
            if (string.IsNullOrWhiteSpace(text)) return 0;
            GuiTreeAsset? asset = GuiTreeSerializer.FromJson(text!, null, GuiAssetKind.CompositeControl);
            if (asset?.Root == null) return 0;

            var target = new RenderTarget2D(device, Width, Height, false, SurfaceFormat.Color,
                DepthFormat.None, 0, RenderTargetUsage.DiscardContents);
            try
            {
                Desktop desktop = EnsureDesktop();
                // 清掉上一次的控件再构建（共享 Desktop，不重复创建）。
                foreach (StoneEngine.GUI.Control existing in
                    new List<StoneEngine.GUI.Control>(desktop.Controls))
                    desktop.RemoveControl(existing);
                desktop.SurfaceSizeOverride = new XnaPoint(Width, Height);

                // 等比装进画布并居中；不放大（小模板保持 1:1，避免糊）。
                int designW = Math.Max(1, asset.DesignWidth);
                int designH = Math.Max(1, asset.DesignHeight);
                float scale = MathF.Min(1f, MathF.Min(Width / (float)designW, Height / (float)designH));
                var transform = new GuiDesignTransform(scale, scale,
                    (Width - designW * scale) * 0.5f, (Height - designH * scale) * 0.5f);
                // 嵌套 .comc 用宿主同一份解析器（环检测由构建器负责）。
                var templates = new GuiTemplateResolver(_app.ResolveCompositeControlText);
                GuiTreeBuilder.BuildComposite(desktop, asset, new List<string>(), _app.ResolveGuiTexture,
                    null, transform, templates);

                RenderTargetBinding[] previous = device.GetRenderTargets();
                try
                {
                    device.SetRenderTarget(target);
                    device.Clear(CanvasColor);
                    desktop.Draw(new GameTime());
                }
                finally
                {
                    if (previous.Length == 0) device.SetRenderTarget(null);
                    else device.SetRenderTargets(previous);
                }

                nint textureId = _app.ImGui.RegisterTexture(target);
                _entries[canonical] = new Entry
                {
                    Target = target,
                    TextureId = textureId,
                    Stamp = stamp,
                    LastUse = ++_tick,
                };
                Trim();
                return textureId;
            }
            catch (Exception ex)
            {
                StoneEngine.Core.DebugLog.Warn($"[COMC] 缩略图渲染失败《{canonical}》：{ex.GetType().Name}: {ex.Message}");
                target.Dispose();
                return 0;
            }
            finally
            {
                // 共享 Desktop 不在这里 Dispose（见 _desktop 注释）；编辑器收尾时统一释放。
            }
        }

        private Desktop EnsureDesktop()
        {
            if (_desktop != null) return _desktop;
            _desktop = new Desktop(_app) { Name = "组合控件缩略图", ImeHookEnabled = false };
            _desktop.InputEnabled = false;
            _desktop.AttachTextRenderer(_app.GetRenderManager<RenderManager>()?.Renderers
                .OfType<StoneEngine.Rendering.Text.TextRenderer>().FirstOrDefault());
            return _desktop;
        }

        /// <summary>
        /// 自检：回读缩略图像素，返回**非底色像素数**（证明真的画出了内容，而不是一张纯色 RT）。
        /// <para>★ 有纹理 ≠ 有内容：着色器/构建失败都可能得到一张全底色图，只有量像素能逮住。</para>
        /// </summary>
        public int SelfCheckContentPixels(string? controlName, out string detail)
        {
            detail = string.Empty;
            GetTexture(controlName);
            string canonical = GuiComposite.NormalizeTemplateName(controlName);
            if (!_entries.TryGetValue(canonical, out Entry? entry))
            {
                detail = "缩略图未生成";
                return 0;
            }
            try
            {
                var pixels = new XnaColor[Width * Height];
                entry.Target.GetData(pixels);
                int nonBackground = 0;
                foreach (XnaColor pixel in pixels)
                {
                    if (Math.Abs(pixel.R - CanvasColor.R) <= 6
                        && Math.Abs(pixel.G - CanvasColor.G) <= 6
                        && Math.Abs(pixel.B - CanvasColor.B) <= 6)
                        continue;
                    nonBackground++;
                }
                detail = $"nonBg={nonBackground}/{pixels.Length}";
                return nonBackground;
            }
            catch (Exception ex)
            {
                detail = ex.GetType().Name + ": " + ex.Message;
                return 0;
            }
        }

        /// <summary>
        /// 悬停预览：把缩略图按 1:1 贴进 tooltip（列表里不放小图 —— 64×40 那种尺寸人眼读不出内容）。
        /// <para>调用方在 <c>IsItemHovered()</c> 分支里调用；纹理为 0 时什么都不画。</para>
        /// </summary>
        public static void DrawHoverPreview(nint texture, string caption)
        {
            if (texture == 0) return;
            ImGuiNET.ImGui.BeginTooltip();
            ImGuiNET.ImGui.Image(texture, new System.Numerics.Vector2(Width, Height));
            ImGuiNET.ImGui.TextDisabled(caption);
            ImGuiNET.ImGui.EndTooltip();
        }

        private void Trim()
        {
            while (_entries.Count > MaxEntries)
            {
                string? oldest = null;
                long oldestUse = long.MaxValue;
                foreach (KeyValuePair<string, Entry> pair in _entries)
                {
                    if (pair.Value.LastUse >= oldestUse) continue;
                    oldestUse = pair.Value.LastUse;
                    oldest = pair.Key;
                }
                if (oldest == null) return;
                Remove(oldest);
            }
        }

        private void Remove(string canonical)
        {
            if (canonical.Length == 0 || !_entries.TryGetValue(canonical, out Entry? entry)) return;
            _entries.Remove(canonical);
            _app.ImGui?.UnregisterTexture(entry.TextureId);
            entry.Target.Dispose();
        }

        /// <inheritdoc/>
        public void Dispose()
        {
            InvalidateAll();
            _desktop?.Dispose();
            _desktop = null;
        }
    }
}
