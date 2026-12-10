using System;
using System.IO;
using System.Numerics;
using ImGuiNET;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Editor.Data;
using Color = Microsoft.Xna.Framework.Color;

namespace StoneEngine.Editor.UI
{
    // ★ 显式别名必须放在 namespace 声明内：外层 StoneEngine.ImGui 命名空间会遮蔽
    //   ImGuiNET.ImGui 类型（编译单元级 using 别名输给外层命名空间成员，逐层解析规则）
    using ImGui = ImGuiNET.ImGui;

    /// <summary>
    /// 纹理大图查看器：内容面板双击 / 右键「查看大图」打开。
    /// <para>
    /// 特性：灰白棋盘背景（透明像素可视化）+ 滚轮缩放（鼠标锚点）+ 左键拖拽平移 +
    /// 双击复位自适应。打开时首帧按内容区自适应缩放并居中。
    /// </para>
    /// <para>
    /// 资源生命周期：面板自持 <see cref="Texture2D"/> 引用，切换文件 / 关闭窗口时
    /// <see cref="Texture2D.Dispose"/> + <see cref="IImGuiSystem.UnregisterTexture"/>（ImGui 句柄
    /// 反注册不释放 GPU 资源，须自行配对）。
    /// </para>
    /// </summary>
    public sealed class TextureViewerPanel
    {
        private readonly EditorApp _app;

        public TextureViewerPanel(EditorApp app) { _app = app; }

        private bool _open;
        private string? _uri;            // 当前查看的文件（绝对路径）
        private string? _loadedUri;      // 已成功加载的 uri（避免重复加载）
        private nint _texId;             // ImGui 纹理句柄（0 = 未加载）
        private Texture2D? _tex;         // GPU 纹理（自持引用，负责 Dispose）
        private int _texW = 1, _texH = 1;
        private float _zoom = 1f;        // 1 = 原始像素
        private Vector2 _pan = new(8f, 8f);   // 图像左上角相对内容区原点的偏移
        private bool _fitPending;        // 下一帧自适应
        private string? _loadError;

        /// <summary>打开（或切换到）指定纹理文件。</summary>
        public void Open(string uri)
        {
            _uri = uri;
            _open = true;
            _fitPending = true;
            _loadError = null;
        }

        /// <summary>窗口是否打开（EditorUi 据此回收实例）。</summary>
        public bool IsOpen => _open;

        /// <summary>当前查看的文件（绝对路径；EditorUi 据此复用同文件实例）。</summary>
        public string? Uri => _uri;

        /// <summary>是否已成功加载纹理（采样切换判定用）。</summary>
        public bool HasTexture => _texId != 0;

        /// <summary>重复打开同一文件时调用：置顶激活并重新自适应。</summary>
        public void Activate() => _open = true;

        /// <summary>
        /// 重新读盘（同一路径、内容已变时用：画布烘焙预览就是"文件名不变、像素变了"）。
        /// 只清缓存标记，真正的重载发生在下一帧 <see cref="Draw"/> 里（不能在这里碰 GPU 纹理）。
        /// </summary>
        public void Reload()
        {
            _loadedUri = null;
            _fitPending = true;
            _loadError = null;
        }

        public void Draw()
        {
            if (!_open) { Close(); return; }
            if (_app.ImGui == null) return;
            if (string.IsNullOrEmpty(_uri)) return;

            string fileName = Path.GetFileName(_uri);
            ImGui.SetNextWindowSize(new Vector2(760, 540), ImGuiCond.FirstUseEver);
            bool open = true;
            // ★ NoScrollbar：滚轮只用于缩放。内容高度经下方「状态栏预算扣除」恰好不超界，
            //   滑块条永不出现（此前状态栏画在占满的 child 之外 ⇒ 窗口内容超界 ⇒ 滑块抢走滚轮）。
            if (!ImGui.Begin($"纹理查看器 - {fileName}###tex_viewer_{_uri}", ref open,
                    ImGuiWindowFlags.NoScrollbar))
            {
                ImGui.End();
                if (!open) { _open = false; Close(); }
                return;
            }

            try
            {
                if (_loadedUri != _uri) LoadTexture(_uri);

                if (_loadError != null)
                {
                    ImGui.TextColored(new Vector4(1f, 0.4f, 0.4f, 1f), _loadError);
                    ImGui.End();
                    return;
                }
                if (_texId == 0)
                {
                    ImGui.TextDisabled("（加载中…）");
                    ImGui.End();
                    return;
                }

                DrawViewerContent();
                DrawStatusBar();
            }
            finally
            {
                ImGui.End();
                if (!open) { _open = false; Close(); }
            }
        }

        /// <summary>从文件加载纹理并注册进 ImGui（重复 uri 跳过）。</summary>
        private void LoadTexture(string uri)
        {
            Close();
            try
            {
                var gd = _app.GraphicsDevice;
                byte[] bytes = File.ReadAllBytes(uri);
                using var ms = new MemoryStream(bytes);
                _tex = Texture2D.FromStream(gd, ms);
                _texW = Math.Max(1, _tex.Width);
                _texH = Math.Max(1, _tex.Height);
                _texId = _app.ImGui!.RegisterTexture(_tex);
                _loadedUri = uri;
            }
            catch (Exception ex)
            {
                Close();
                _loadError = $"无法加载纹理：{ex.Message}";
            }
        }

        /// <summary>缩放档位（像素查看器惯例）：≥1 全为整数倍（Point 采样下像素均匀），<1 为 1/4、1/2（适配大图缩小）。</summary>
        public static readonly float[] ZoomLevels =
            { 0.25f, 0.5f, 1f, 2f, 3f, 4f, 6f, 8f, 12f, 16f, 24f, 32f, 48f, 64f };

        /// <summary>最接近 <paramref name="zoom"/> 的档位索引（<b>纯函数</b>，供自检）。</summary>
        public static int NearestZoomIndex(float zoom)
        {
            int best = 0;
            float bestDist = float.MaxValue;
            for (int i = 0; i < ZoomLevels.Length; i++)
            {
                float d = MathF.Abs(ZoomLevels[i] - zoom);
                if (d < bestDist) { bestDist = d; best = i; }
            }
            return best;
        }

        /// <summary>图像显示区：棋盘背景 + 缩放平移 + 交互（滚轮缩放 / 左键拖拽 / 双击复位）。</summary>
        private void DrawViewerContent()
        {
            // 子区域：占满窗口剩余空间中「扣除状态栏预算」的部分 —— 窗口内容恰好不超界，
            // 配合 NoScrollbar 保证滑块条永不出现（滚轮只服务缩放）
            var avail = ImGui.GetContentRegionAvail();
            float statusH = ImGui.GetTextLineHeightWithSpacing() * 1.6f;   // Separator + 状态文本 的预算
            var childSize = new Vector2(Math.Max(1f, avail.X), Math.Max(1f, avail.Y - statusH));
            ImGui.BeginChild("##tex_view_area", childSize, ImGuiChildFlags.None,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoMove);

            // 自适应：首帧/双击复位 —— 缩放=铺满内容区，居中
            if (_fitPending)
            {
                _fitPending = false;
                _zoom = Math.Min(childSize.X / _texW, childSize.Y / _texH);
                _pan = new Vector2(
                    (childSize.X - _texW * _zoom) * 0.5f,
                    (childSize.Y - _texH * _zoom) * 0.5f);
            }

            var origin = ImGui.GetCursorScreenPos();
            var dl = ImGui.GetWindowDrawList();

            // —— 灰白棋盘背景（固定于视口，不随平移/缩放 —— 图片查看器惯例）——
            const float cell = 8f;
            const uint c1 = 0xFFC8C8C8, c2 = 0xFFF2F2F2;
            for (float y = 0f; y < childSize.Y; y += cell)
            {
                float h = Math.Min(cell, childSize.Y - y);
                for (float x = 0f; x < childSize.X; x += cell)
                {
                    float w = Math.Min(cell, childSize.X - x);
                    bool alt = (((int)(x / cell) + (int)(y / cell)) & 1) == 0;
                    dl.AddRectFilled(
                        new Vector2(origin.X + x, origin.Y + y),
                        new Vector2(origin.X + x + w, origin.Y + y + h),
                        alt ? c2 : c1);
                }
            }

            // —— 图像（缩放 + 平移；透明处露出棋盘）——
            var imgMin = origin + _pan;
            var imgSize = new Vector2(_texW * _zoom, _texH * _zoom);
            dl.AddImage((IntPtr)_texId, imgMin, imgMin + imgSize);

            // —— 交互层：全区域透明按钮（拖拽/双击捕获）——
            ImGui.SetCursorScreenPos(origin);
            ImGui.InvisibleButton("##tex_view_hit", childSize);
            bool hovered = ImGui.IsItemHovered();
            bool active = ImGui.IsItemActive();

            if (active)   // 左键拖拽平移
            {
                var drag = ImGui.GetMouseDragDelta(ImGuiMouseButton.Left);
                if (drag.X != 0f || drag.Y != 0f)
                {
                    _pan += drag;
                    ImGui.ResetMouseDragDelta(ImGuiMouseButton.Left);
                }
            }
            if (hovered)  // 滚轮缩放：固定档位制（每格必动一档 —— 连续值+整数吸附会让前几格无效、然后突然跳倍）
            {
                float wheel = ImGui.GetIO().MouseWheel;
                if (wheel != 0f)
                {
                    float oldZoom = _zoom;
                    int idx = Math.Clamp(NearestZoomIndex(oldZoom) + (int)Math.Clamp(wheel, -3f, 3f),
                        0, ZoomLevels.Length - 1);
                    _zoom = ZoomLevels[idx];
                    // 固定鼠标下的图像坐标：screen = origin + pan + img*zoom
                    var mouse = ImGui.GetMousePos() - origin;
                    _pan = mouse - (mouse - _pan) * (_zoom / oldZoom);
                }
                if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                    _fitPending = true;   // 双击复位自适应（fit 为连续值，缩小场景不受 Point 不均影响）
                ImGui.SetTooltip($"滚轮缩放 · 左键拖拽 · 双击复位 ｜ {_texW}×{_texH} · {_zoom * 100f:0.#}%");
            }

            ImGui.EndChild();

            // 图像边界描边（在棋盘上区分图像范围）
            var sdl = ImGui.GetWindowDrawList();
            sdl.AddRect(imgMin, imgMin + imgSize, 0xFF404040);
        }

        private void DrawStatusBar()
        {
            ImGui.Separator();
            ImGui.TextDisabled($"{_texW} × {_texH} px ｜ 缩放 {_zoom * 100f:0.#}% ｜ 滚轮缩放 · 左键拖拽平移 · 双击复位");
        }

        /// <summary>释放 GPU 纹理与 ImGui 句柄（切换文件 / 关闭窗口时）。</summary>
        private void Close()
        {
            if (_texId != 0)
            {
                _app.ImGui?.UnregisterTexture(_texId);
                _texId = 0;
            }
            _tex?.Dispose();
            _tex = null;
            _loadedUri = null;
        }
    }
}
