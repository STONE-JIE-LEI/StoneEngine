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
    /// 双击复位自适应 + <b>去除背景</b>（把指定纯色底色剔除为透明，默认关闭）。
    /// 打开时首帧按内容区自适应缩放并居中。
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

        // ==================== 去除背景（指定纯色底色） ====================
        // 设计口径：不改磁盘文件、不改资产，只在查看器内把「匹配底色的像素」临时改写为全透明，
        // 透明处露出既有棋盘背景 ⇒ 一眼看清图形的真实轮廓。默认关闭（_bgRemoval=false ⇒ 旧行为不变）。
        private bool _bgRemoval;                                  // 去背开关
        private System.Numerics.Vector3 _bgColor = new(1f, 1f, 1f); // 目标底色（RGB 0..1）
        private int _bgTolerance = 12;                            // 容差：各通道最大差（0..255）
        private bool _bgStrict;                                   // 严格匹配：RGBA 全等才剔除（容差失效）
        private bool _bgColorInited;      // 底色是否已初始化（首次启用用左上角像素兜底）
        private bool _bgApplied;          // _tex 当前内容 = 去背结果（关背时需还原原始像素）
        private bool _bgDirty;            // 底色/容差改变 ⇒ 下一帧重算
        private int _bgRemoved;           // 上次剔除的像素数（工具栏显示剔除率）
        private string? _bgError;         // 去背失败原因（读写像素失败时显示）
        private string? _saveInfo;        // 上次保存结果（"已保存：xxx.png" / 失败原因）
        private bool _saveInfoOk;         // 保存结果是否为成功（决定提示颜色）
        private Color[]? _srcPixels;      // 原始像素缓存（懒加载；还原 + 吸管取色共用）
        private Texture2D? _procTex;      // 去背输出纹理（独立于原纹理：不依赖原纹理可写、切换零还原成本）
        private nint _procTexId;          // 去背纹理的 ImGui 句柄
        private bool _pickingColor;       // 吸管模式：下一次左键点击图像取色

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

                DrawToolbar();              // 先读控件（可能在当帧置 _bgDirty）
                SyncBackgroundRemoval();    // 同帧生效，避免拖动色块时图像滞后一帧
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
                _bgApplied = false;   // 新纹理 = 原始像素；去背状态在下一帧 SyncBackgroundRemoval 重建
                _bgDirty = false;
                _bgRemoved = 0;
                _bgError = null;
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

            // —— 图像（缩放 + 平移；透明处露出棋盘）。去背开启时画处理后的纹理 ——
            var imgMin = origin + _pan;
            var imgSize = new Vector2(_texW * _zoom, _texH * _zoom);
            nint drawTexId = (_bgApplied && _procTexId != 0) ? _procTexId : _texId;
            dl.AddImage((IntPtr)drawTexId, imgMin, imgMin + imgSize);

            // —— 交互层：全区域透明按钮（拖拽/双击捕获）——
            ImGui.SetCursorScreenPos(origin);
            ImGui.InvisibleButton("##tex_view_hit", childSize);
            bool hovered = ImGui.IsItemHovered();
            bool active = ImGui.IsItemActive();

            // ★ 吸管模式优先：此时不拖拽（否则"点一下取色"会变成拖图）。取到色后自动退出吸管。
            if (_pickingColor)
            {
                if (hovered) ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
                if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                {
                    var local = ImGui.GetMousePos() - origin - _pan;
                    int px = (int)MathF.Floor(local.X / _zoom);
                    int py = (int)MathF.Floor(local.Y / _zoom);
                    if (px >= 0 && py >= 0 && px < _texW && py < _texH
                        && EnsureSourcePixels() && _srcPixels != null)
                    {
                        Color c = _srcPixels[py * _texW + px];
                        _bgColor = new System.Numerics.Vector3(c.R / 255f, c.G / 255f, c.B / 255f);
                        _bgColorInited = true;
                        _bgDirty = true;       // 启用去背时立即重算
                        _pickingColor = false;
                    }
                }
                if (hovered) ImGui.SetTooltip("点击图像取底色（Esc 取消）");
                if (ImGui.IsKeyPressed(ImGuiKey.Escape, false)) _pickingColor = false;
            }
            else if (active)   // 左键拖拽平移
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
                // 吸管模式下已由上面的取色提示占位，别覆盖
                if (!_pickingColor)
                    ImGui.SetTooltip($"滚轮缩放 · 左键拖拽 · 双击复位 ｜ {_texW}×{_texH} · {_zoom * 100f:0.#}%");
            }

            ImGui.EndChild();

            // 图像边界描边（在棋盘上区分图像范围）
            var sdl = ImGui.GetWindowDrawList();
            sdl.AddRect(imgMin, imgMin + imgSize, 0xFF404040);
        }

        // ==================== 去除背景（纯色底色剔除） ====================

        /// <summary>
        /// 判定单个像素是否应作为底色剔除（<b>纯函数</b>，供自检）。
        /// <para>
        /// 两种口径：
        /// <list type="bullet">
        /// <item><b>严格</b>（<paramref name="strict"/>）：RGB <b>与 A</b> 全部等于底色才剔除 —— 容差完全不参与。</item>
        /// <item><b>容差</b>：RGB 各通道绝对差的最大值 ≤ 容差（Chebyshev 距离 —— 对"纯色底 + 压缩噪声"
        ///   直观可控，不像欧氏距离那样在通道组合上产生非线性边界）。</item>
        /// </list>
        /// 两种口径下已透明像素（A==0）都不参与判定，避免把本来透明的区域误当成底色。
        /// </para>
        /// </summary>
        public static bool IsBackgroundPixel(Color pixel, Color bg, int tolerance, bool strict = false)
        {
            if (pixel.A == 0) return false;
            if (strict)
                return pixel.R == bg.R && pixel.G == bg.G && pixel.B == bg.B && pixel.A == bg.A;
            int d = Math.Max(Math.Abs(pixel.R - bg.R),
                    Math.Max(Math.Abs(pixel.G - bg.G), Math.Abs(pixel.B - bg.B)));
            return d <= Math.Max(0, tolerance);
        }

        /// <summary>
        /// 按底色剔除像素，返回<b>新数组</b>（不修改入参；纯函数，供自检）。
        /// <paramref name="removed"/> = 被剔除的像素数（调用方显示剔除率）。
        /// </summary>
        public static Color[] RemoveBackground(Color[] src, Color bg, int tolerance, bool strict, out int removed)
        {
            var dst = new Color[src.Length];
            removed = 0;
            for (int i = 0; i < src.Length; i++)
            {
                Color p = src[i];
                if (IsBackgroundPixel(p, bg, tolerance, strict))
                {
                    dst[i] = new Color((byte)0, (byte)0, (byte)0, (byte)0);
                    removed++;
                }
                else
                {
                    dst[i] = p;
                }
            }
            return dst;
        }

        /// <summary>工具栏：去背开关 / 底色 / 吸管 / 保存，第二行：严格匹配 / 容差 / 剔除率。</summary>
        private void DrawToolbar()
        {
            ImGui.Checkbox("去除背景", ref _bgRemoval);
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("把指定纯色底色当作透明（透明处露出棋盘格）。\n用于查看实底烘焙图 / 纯色底贴图的真实透明轮廓。");

            ImGui.SameLine();
            ImGui.TextDisabled("底色");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(56f);
            if (ImGui.ColorEdit3("##bg_color", ref _bgColor, ImGuiColorEditFlags.NoInputs))
            {
                _bgColorInited = true;   // 用户手选底色 ⇒ 不再用「左上角像素」兜底
                _bgDirty = true;
            }
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("要剔除的纯色底色（点色块开取色器）。");

            ImGui.SameLine();
            if (ImGui.Button(_pickingColor ? "取色中" : "吸管"))
                _pickingColor = !_pickingColor;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("从图像上点取底色（再点一次图像完成，Esc 取消）。");

            ImGui.SameLine();
            // 没有去背结果时保存无意义（会存出原图，容易被误认为"去背没生效"）
            ImGui.BeginDisabled(!_bgApplied);
            if (ImGui.Button("保存 PNG…"))
                SaveProcessedPngViaDialog();
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("把去背后的结果另存为 PNG（原始分辨率、透明底，不改原文件）。");

            // —— 第二行：参数（第一行已占满，硬塞会挤出窗口）——
            if (ImGui.Checkbox("严格匹配", ref _bgStrict))
                _bgDirty = true;
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("只剔除与底色 RGBA 完全一致的像素（容差失效）。\n纯色底素材建议开启：避免接近底色的浅色块被误删。");

            ImGui.SameLine();
            ImGui.BeginDisabled(_bgStrict);   // 严格模式下容差无意义
            ImGui.SetNextItemWidth(120f);
            if (ImGui.SliderInt("容差", ref _bgTolerance, 0, 128))
                _bgDirty = true;
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGui.SetTooltip("RGB 各通道允许的最大偏差（0 = 只剔除 RGB 相同）。\nJPG 压缩底 / 渐变底建议 8~24；纯色底请改用「严格匹配」。");

            if (_bgRemoval)
            {
                ImGui.SameLine();
                ImGui.TextDisabled($"剔除 {RemovedPercent():P0}");
            }

            if (!string.IsNullOrEmpty(_saveInfo))
            {
                ImGui.SameLine();
                ImGui.TextColored(_saveInfoOk
                        ? new Vector4(0.45f, 0.90f, 0.50f, 1f)
                        : new Vector4(1f, 0.45f, 0.45f, 1f),
                    _saveInfo);
            }

            if (!string.IsNullOrEmpty(_bgError))
            {
                ImGui.SameLine();
                ImGui.TextColored(new Vector4(1f, 0.45f, 0.45f, 1f), _bgError);
            }

            ImGui.Separator();
        }

        /// <summary>
        /// 把当前去背结果写成 PNG（<b>原始分辨率、直通 alpha</b>；不修改原文件）。
        /// 返回 <c>null</c> = 成功，否则为失败原因。UI 与脚本共用这一个出口。
        /// </summary>
        public string? SaveBackgroundRemovedPng(string path)
        {
            if (!_bgApplied || _procTex == null)
            {
                SetSaveInfo("当前没有去背结果（请先勾选「去除背景」）", ok: false);
                return "当前没有去背结果（请先勾选「去除背景」）";
            }
            if (string.IsNullOrWhiteSpace(path))
            {
                SetSaveInfo("保存失败：路径为空", ok: false);
                return "路径为空";
            }
            try
            {
                using var fs = File.Create(path);
                // ★ 写的是 _procTex（去背输出），不是原纹理：原纹理始终 == 磁盘文件。
                //   Texture2D 已是 SurfaceFormat.Color + 直通 alpha ⇒ PNG 的透明像素保持 (0,0,0,0)。
                _procTex.SaveAsPng(fs, _texW, _texH);
                SetSaveInfo("已保存：" + Path.GetFileName(path), ok: true);
                return null;
            }
            catch (Exception ex)
            {
                SetSaveInfo("保存失败：" + ex.Message, ok: false);
                return ex.Message;
            }
        }

        /// <summary>设置工具栏保存提示（任何调用方都给反馈，含脚本/自检路径）。</summary>
        private void SetSaveInfo(string text, bool ok)
        {
            _saveInfo = text;
            _saveInfoOk = ok;
        }

        /// <summary>「保存 PNG…」按钮：选路径 → 写盘 → 在工具栏回报结果。</summary>
        private void SaveProcessedPngViaDialog()
        {
            string? dir = Path.GetDirectoryName(_uri);
            string baseName = Path.GetFileNameWithoutExtension(_uri);
            if (string.IsNullOrEmpty(baseName)) baseName = "texture";

            using var dlg = new SaveFileDialog
            {
                Title = "保存去背景 PNG",
                Filter = "PNG 图片 (*.png)|*.png",
                DefaultExt = "png",
                AddExtension = true,
                FileName = baseName + "_nobg.png",
                InitialDirectory = string.IsNullOrEmpty(dir) ? "" : dir,
                OverwritePrompt = true,
            };
            if (dlg.ShowDialog() != DialogResult.OK) return;

            string? err = SaveBackgroundRemovedPng(dlg.FileName);   // 内部已写好工具栏提示
            if (err == null)
                StoneEngine.Core.DebugLog.Info($"[纹理查看器] 去背景 PNG 已保存：{dlg.FileName}（{_texW}×{_texH}，剔除 {RemovedPercent():P0}）");
            else
                StoneEngine.Core.DebugLog.Warn("[纹理查看器] 保存去背景 PNG 失败：" + err);
        }

        /// <summary>底色（ImGui 0..1 RGB）转 XNA 不透明色。</summary>
        private Color BgColorXna() => new(
            (byte)Math.Clamp((int)MathF.Round(_bgColor.X * 255f), 0, 255),
            (byte)Math.Clamp((int)MathF.Round(_bgColor.Y * 255f), 0, 255),
            (byte)Math.Clamp((int)MathF.Round(_bgColor.Z * 255f), 0, 255),
            (byte)255);

        /// <summary>懒读原始像素（首次启用去背 / 首次吸管取色时；失败则不启用并显示原因）。</summary>
        private bool EnsureSourcePixels()
        {
            if (_srcPixels != null) return true;
            if (_tex == null || _texId == 0) return false;
            if (_tex.Format != SurfaceFormat.Color)
            {
                _bgError = $"该纹理格式不支持去背（{_tex.Format}）";
                return false;
            }
            try
            {
                var buf = new Color[_texW * _texH];
                _tex.GetData(buf);
                _srcPixels = buf;
                _bgError = null;
                return true;
            }
            catch (Exception ex)
            {
                _bgError = "读取像素失败：" + ex.Message;
                return false;
            }
        }

        /// <summary>首次启用：用左上角像素作为底色兜底（多数纯色底贴图开箱即用）；已是透明底则保持白。</summary>
        private void InitDefaultBackgroundColor()
        {
            _bgColorInited = true;
            if (!EnsureSourcePixels() || _srcPixels == null || _srcPixels.Length == 0) return;
            Color c = _srcPixels[0];
            if (c.A == 0) return;
            _bgColor = new System.Numerics.Vector3(c.R / 255f, c.G / 255f, c.B / 255f);
        }

        /// <summary>把当前底色/容差写进去背输出纹理（<b>只影响查看器显示，不动磁盘与资产</b>）。</summary>
        private void ApplyBackgroundRemoval()
        {
            if (!EnsureSourcePixels() || _srcPixels == null) { _bgDirty = false; return; }
            _saveInfo = null;   // 参数变了 ⇒ 上一次"已保存"的文件不再代表当前画面
            Color[] dst = RemoveBackground(_srcPixels, BgColorXna(), _bgTolerance, _bgStrict, out int removed);
            try
            {
                EnsureProcessedTexture();
                if (_procTex == null || _procTexId == 0)
                {
                    _bgError = "创建去背纹理失败";
                    _bgDirty = false;
                    return;
                }
                // ★ 写进独立的 Color 纹理而不是原纹理：不依赖原纹理是否可写、关闭去背时零还原成本，
                //   也绝不破坏原纹理内容（原纹理始终代表磁盘文件）。
                _procTex.SetData(dst);
                _bgApplied = true;
                _bgDirty = false;
                _bgRemoved = removed;
                _bgError = null;
            }
            catch (Exception ex)
            {
                _bgDirty = false;
                _bgError = "写入像素失败：" + ex.Message;
            }
        }

        /// <summary>确保去背输出纹理存在且尺寸匹配（尺寸变化则重建）。</summary>
        private void EnsureProcessedTexture()
        {
            if (_procTex != null && _procTex.Width == _texW && _procTex.Height == _texH) return;
            ReleaseProcessedTexture();
            _procTex = new Texture2D(_app.GraphicsDevice, _texW, _texH, false, SurfaceFormat.Color);
            _procTexId = _app.ImGui?.RegisterTexture(_procTex) ?? 0;
        }

        /// <summary>释放去背输出纹理与句柄（幂等）。</summary>
        private void ReleaseProcessedTexture()
        {
            if (_procTexId != 0)
            {
                _app.ImGui?.UnregisterTexture(_procTexId);
                _procTexId = 0;
            }
            _procTex?.Dispose();
            _procTex = null;
        }

        /// <summary>关闭去背：切回原纹理（输出纹理保留，再次启用无需重建）。</summary>
        private void RestoreSourcePixels()
        {
            _bgApplied = false;
            _bgRemoved = 0;
            _bgError = null;
            _saveInfo = null;   // 已关闭去背 ⇒ 上次"已保存"的提示不再代表当前画面
        }

        /// <summary>
        /// 把开关/参数同步到纹理（每帧调用，但只有状态或参数变化时才真正写像素）。
        /// <para>顺序铁律：开关关闭且已改写 → 先还原；开关打开且未应用/参数脏 → 重建。</para>
        /// </summary>
        private void SyncBackgroundRemoval()
        {
            if (_tex == null || _texId == 0) return;
            if (_bgRemoval)
            {
                if (!_bgColorInited) InitDefaultBackgroundColor();
                if (!_bgApplied || _bgDirty) ApplyBackgroundRemoval();
            }
            else if (_bgApplied)
            {
                RestoreSourcePixels();
            }
        }

        /// <summary>上次剔除的像素占比（状态栏显示；未启用去背时为 0）。</summary>
        private float RemovedPercent()
            => (_srcPixels != null && _srcPixels.Length > 0) ? (float)_bgRemoved / _srcPixels.Length : 0f;

        /// <summary>外部设置去背参数（脚本/自检驱动面板状态用，等价于在工具栏里手选）。</summary>
        public void SetBackgroundRemoval(Color bg, int tolerance, bool enabled, bool strict)
        {
            _bgColor = new System.Numerics.Vector3(bg.R / 255f, bg.G / 255f, bg.B / 255f);
            _bgTolerance = Math.Clamp(tolerance, 0, 128);
            _bgStrict = strict;
            _bgColorInited = true;
            _bgRemoval = enabled;
            _bgDirty = true;
        }

        private void DrawStatusBar()
        {
            ImGui.Separator();
            // 剔除率放状态栏（工具栏已有 6 个控件，再加会挤成两行）
            string bgText = _bgRemoval ? $" ｜ 去背{(_bgStrict ? "·严格" : "")} 剔除 {RemovedPercent():P0}" : "";
            ImGui.TextDisabled($"{_texW} × {_texH} px ｜ 缩放 {_zoom * 100f:0.#}% ｜ 滚轮缩放 · 左键拖拽平移 · 双击复位{bgText}");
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
            ReleaseProcessedTexture();
            _srcPixels = null;     // 像素缓存随纹理一起失效（换文件/重载后必须重新读）
            _bgApplied = false;
            _bgDirty = false;
            _bgRemoved = 0;
            _bgError = null;
            _saveInfo = null;
            _pickingColor = false;
        }
    }
}
