using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Windows.Forms;
using ImGuiNET;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Animation;
using StoneEngine.Editor.Data;
using Color = Microsoft.Xna.Framework.Color;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace StoneEngine.Editor.UI
{
    // ★ 别名必须放 namespace 声明内（外层 StoneEngine.ImGui 命名空间会遮蔽 ImGuiNET.ImGui 类型）
    using ImGui = ImGuiNET.ImGui;

    /// <summary>
    /// 纹理分割为图集的面板：左侧图像查看（棋盘/缩放/平移），右侧分割属性侧边栏。
    /// <para>
    /// 交互：<b>左键拖拽</b>=框选矩形（松开自动加入图集序列尾部 = n+1）；<b>中键拖拽</b>=平移；
    /// 滚轮=档位缩放；双击=复位自适应。矩形作为对象（<see cref="SepaAtlasRegion"/>）支持
    /// 重命名（侧边栏 InputText）/ 数值调整 / 裁剪至内容 / 导出单张图像 / 插入到指定索引 / 删除。
    /// 「保存」输出 <c>.sepa</c>（JSON 元数据：原始纹理资产路径 + 区域列表，数组序=帧序）。
    /// </para>
    /// </summary>
    public sealed class AtlasSplitPanel
    {
        private readonly EditorApp _app;

        public AtlasSplitPanel(EditorApp app) { _app = app; }

        private bool _open;
        private string? _uri;            // 正在分割的纹理文件（绝对路径）
        private string? _loadedUri;
        private nint _texId;
        private Texture2D? _tex;         // GPU 纹理（自持引用，负责 Dispose）
        private Color[]? _pixels;        // CPU 像素缓存（trim 用）
        private int _texW = 1, _texH = 1;
        private float _zoom = 1f;
        private Vector2 _pan = new(8f, 8f);
        private bool _fitPending;
        private string? _loadError;

        private SepaAtlas _atlas = new();          // 内存模型（保存时写 .sepa）
        private int _selectedRegion = -1;          // 侧边栏/高亮的 region 索引
        private bool _marquee;                     // 正在框选
        private Vector2 _dragStartImg, _dragCurImg;// 框选起止（图像坐标，浮点）
        private int _insertIdx;                    // 「插入到索引」输入缓冲
        private string _nameBuffer = "";           // 重命名输入缓冲
        // region 拖动 / 边角调整（命中 region 优先于框选）
        private HandleKind _dragMode = HandleKind.None;
        private int _dragRegionIdx = -1;
        private Rectangle _dragStartRect;
        private Vector2 _dragStartMouseImg;
        /// <summary>自动切帧待确认结果（确认弹窗渲染块读取；null=无待确认）。</summary>
        private List<Rectangle>? _autoSplitResult;
        // 操作反馈条（侧边栏顶部，2.5s 淡出）——按钮执行结果必须可见，Console 输出用户看不到
        private string? _statusMsg;
        private bool _statusOk;
        private double _statusUntil;               // ImGui.GetTime() 秒
        private string? _savedPath;                // 最近一次保存的 .sepa 路径

        private const float SidebarWidth = 280f;

        /// <summary>选区像素格高亮的格数上限（超限退化为覆盖层 + 网格线，保帧率）。</summary>
        private const int MaxHighlightCells = 2000;

        /// <summary>打开（或切换到）指定纹理文件。同名 .sepa 存在时载入既有分割继续微调。</summary>
        public void Open(string uri)
        {
            _uri = uri;
            _open = true;
            _fitPending = true;
            _loadError = null;
            _selectedRegion = -1;
        }

        /// <summary>窗口是否打开（EditorUi 据此回收实例）。</summary>
        public bool IsOpen => _open;

        /// <summary>当前分割的文件（EditorUi 据此复用同文件实例）。</summary>
        public string? Uri => _uri;

        /// <summary>是否已成功加载纹理（采样切换判定用）。</summary>
        public bool HasTexture => _texId != 0;

        /// <summary>重复打开同一文件时调用：置顶激活。</summary>
        public void Activate() => _open = true;

        public void Draw()
        {
            if (!_open) { Close(); return; }
            if (_app.ImGui == null) return;
            if (string.IsNullOrEmpty(_uri)) return;

            string fileName = Path.GetFileName(_uri);
            ImGui.SetNextWindowSize(new Vector2(1100, 640), ImGuiCond.FirstUseEver);
            bool open = true;
            // ★ NoScrollbar：滚轮只用于缩放（查看区与侧边栏各自 child，均无滚动需求）
            if (!ImGui.Begin($"图集分割 - {fileName}###atlas_split_{_uri}", ref open,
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
                    return;
                }
                if (_texId == 0)
                {
                    ImGui.TextDisabled("（加载中…）");
                    return;
                }

                var avail = ImGui.GetContentRegionAvail();
                float viewW = Math.Max(1f, avail.X - SidebarWidth - ImGui.GetStyle().ItemSpacing.X);

                // —— 左：图像查看 + 框选 ——
                ImGui.BeginChild("##sepa_view", new Vector2(viewW, avail.Y), ImGuiChildFlags.None,
                    ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoMove);
                DrawViewArea();
                ImGui.EndChild();

                // —— 右：分割属性侧边栏 ——
                ImGui.SameLine(0f, ImGui.GetStyle().ItemSpacing.X);
                ImGui.BeginChild("##sepa_sidebar", new Vector2(SidebarWidth, avail.Y), ImGuiChildFlags.None);
                DrawSidebar();
                ImGui.EndChild();
            }
            finally
            {
                ImGui.End();
                if (!open) { _open = false; Close(); }
            }
        }

        /// <summary>
        /// 从入口文件加载：<b>支持两种入口</b>——
        /// ① 纹理文件（png/jpg…）：加载纹理 + 同名 .sepa 自动回载（继续微调）；
        /// ② <b>.sepa 文件</b>：解析分割数据 → 按其 <c>texture</c> 资产名反查纹理文件 → 加载
        /// （<b>直接打开已剪辑好的分割进行编辑</b>，无需再找原始纹理）。
        /// </summary>
        private void LoadTexture(string uri)
        {
            Close();
            try
            {
                var project = _app.Project;
                var sepaWarnings = new List<string>();
                SepaAtlas? preset = null;

                // ② .sepa 入口：先解析分割数据，再由 texture 资产名定位纹理文件
                if (string.Equals(Path.GetExtension(uri), ".sepa", StringComparison.OrdinalIgnoreCase))
                {
                    preset = SepaAtlas.LoadFromFile(uri, sepaWarnings);
                    if (preset == null)
                        throw new InvalidOperationException($"无法解析 .sepa：{string.Join("；", sepaWarnings)}");
                    if (string.IsNullOrEmpty(preset.TextureAsset))
                        throw new InvalidOperationException(".sepa 未声明 texture 资产路径，无法定位原始纹理");

                    // 纹理路径：Catalog 反查（资产名 = 相对路径去扩展名，与 .sepa 存储约定同源）→ 回退文件探测
                    string? texPath = _app.Catalog.Find(preset.TextureAsset)?.Uri;
                    if (texPath == null && project != null)
                        texPath = FindTextureFileForAsset(project.ContentDir, preset.TextureAsset);
                    if (texPath == null || !File.Exists(texPath))
                        throw new InvalidOperationException($"找不到纹理资产「{preset.TextureAsset}」（Content 下无匹配文件）");
                    uri = texPath;   // 局部替换为纹理路径（_uri 仍保留入口，供标题/去重/保存语义）
                }

                var gd = _app.GraphicsDevice;
                byte[] bytes = File.ReadAllBytes(uri);
                using var ms = new MemoryStream(bytes);
                _tex = Texture2D.FromStream(gd, ms);
                _texW = Math.Max(1, _tex.Width);
                _texH = Math.Max(1, _tex.Height);
                _texId = _app.ImGui!.RegisterTexture(_tex);
                _loadedUri = _uri;   // ★ 与传入入口一致（若设为解析后的纹理路径，.sepa 入口会每帧重载）

                // CPU 像素缓存（「裁剪至内容」的非透明判定）
                _pixels = new Color[_texW * _texH];
                _tex.GetData(_pixels);

                if (preset != null)
                {
                    // .sepa 入口：直接用已解析的分割数据（编辑既有剪辑）
                    _atlas = preset;
                    Console.WriteLine($"[AtlasSplit] 以 .sepa 为入口打开：{_uri}（{preset.Regions.Count} 区域，纹理 {preset.TextureAsset}）");
                }
                else if (project != null)
                {
                    // 纹理入口：同名 .sepa 已存在 → 载入既有分割（继续微调）
                    string sepaPath = Path.ChangeExtension(uri, ".sepa");
                    if (File.Exists(sepaPath))
                    {
                        var loaded = SepaAtlas.LoadFromFile(sepaPath, sepaWarnings);
                        if (loaded != null)
                        {
                            _atlas = loaded;
                            Console.WriteLine($"[AtlasSplit] 载入既有分割数据：{sepaPath}（{loaded.Regions.Count} 区域）");
                        }
                    }
                    else
                    {
                        _atlas = new SepaAtlas();
                    }
                }
            }
            catch (Exception ex)
            {
                Close();
                _loadError = $"无法加载纹理：{ex.Message}";
            }
        }

        /// <summary>左查看区：棋盘 + 纹理 + region 轮廓/标签 + 框选交互。</summary>
        private void DrawViewArea()
        {
            var avail = ImGui.GetContentRegionAvail();
            var childSize = new Vector2(Math.Max(1f, avail.X), Math.Max(1f, avail.Y));
            ImGui.BeginChild("##sepa_view_area", childSize, ImGuiChildFlags.None,
                ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoMove);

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

            // —— 灰白棋盘（固定于视口）——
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

            // —— 纹理 ——
            var imgMin = origin + _pan;
            var imgSize = new Vector2(_texW * _zoom, _texH * _zoom);
            dl.AddImage((IntPtr)_texId, imgMin, imgMin + imgSize);

            // —— 交互层 ——
            ImGui.SetCursorScreenPos(origin);
            ImGui.InvisibleButton("##sepa_hit", childSize);
            bool hovered = ImGui.IsItemHovered();
            bool active = ImGui.IsItemActive();   // 左键按下/拖拽

            // 屏幕坐标 → 图像坐标（鼠标当前位置）
            var mouseImg = ScreenToTex(ImGui.GetMousePos(), origin, _pan, _zoom);

            // 中键拖拽 = 平移（左键已让给框选）
            if (hovered && ImGui.IsMouseDown(ImGuiMouseButton.Middle))
            {
                var drag = ImGui.GetMouseDragDelta(ImGuiMouseButton.Middle);
                if (drag.X != 0f || drag.Y != 0f)
                {
                    _pan += drag;
                    ImGui.ResetMouseDragDelta(ImGuiMouseButton.Middle);
                }
            }

            // 滚轮 = 档位缩放（鼠标锚点；复用 TextureViewerPanel 档位表）
            if (hovered)
            {
                float wheel = ImGui.GetIO().MouseWheel;
                if (wheel != 0f)
                {
                    float oldZoom = _zoom;
                    int idx = Math.Clamp(TextureViewerPanel.NearestZoomIndex(oldZoom)
                        + (int)Math.Clamp(wheel, -3f, 3f), 0, TextureViewerPanel.ZoomLevels.Length - 1);
                    _zoom = TextureViewerPanel.ZoomLevels[idx];
                    // 锚定鼠标下图像点：pan' = (mouse - origin) - mouseImg * zoom'
                    _pan = (ImGui.GetMousePos() - origin) - mouseImg * _zoom;
                }
                if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                    _fitPending = true;
            }

            // —— 左键：命中 region（含手柄）优先 → 拖动/调整；空白处才框选 ——
            if (_dragMode != HandleKind.None && ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                // 拖动优先：Move / 边角 resize（delta 自按下点起算；实时 Clamp，不进入框选）
                var dragRegion = _atlas.Regions[_dragRegionIdx];
                var delta = ClampToTexture(mouseImg) - _dragStartMouseImg;
                dragRegion.Source = ApplyResize(_dragStartRect, _dragMode, delta, _texW, _texH);
            }
            else if (active && ImGui.IsMouseDown(ImGuiMouseButton.Left))
            {
                // 起手判定（仅在未起手时做一次）：命中 region ⇒ 拖动/调整；空白 ⇒ 框选——命中 region 一律不新建矩形
                if (_dragMode == HandleKind.None && !_marquee)
                {
                    int hitIdx = FindRegionAt(mouseImg);
                    if (hitIdx >= 0)
                    {
                        var kind = HitTestRegionHandles(RegionScreenRect(hitIdx, origin), ImGui.GetMousePos());
                        _dragMode = kind;
                        _dragRegionIdx = hitIdx;
                        _dragStartRect = _atlas.Regions[hitIdx].Source;
                        _dragStartMouseImg = ClampToTexture(mouseImg);
                        _selectedRegion = hitIdx;
                        SyncNameBuffer();
                    }
                    else
                    {
                        _marquee = true;
                        _dragStartImg = ClampToTexture(mouseImg);
                    }
                }
                if (_marquee) _dragCurImg = ClampToTexture(mouseImg);
            }
            else
            {
                // 松开：提交框选（尾部 = n+1）并结束拖动
                if (_marquee)
                {
                    _marquee = false;
                    var rect = NormalizeRect(_dragStartImg, _dragCurImg);
                    if (rect.Width >= 2 && rect.Height >= 2)
                    {
                        _atlas.Regions.Add(new SepaAtlasRegion
                        {
                            Name = $"region_{_atlas.Regions.Count}",
                            Source = rect,
                        });
                        _selectedRegion = _atlas.Regions.Count - 1;
                        SyncNameBuffer();
                    }
                }
                _dragMode = HandleKind.None;
                _dragRegionIdx = -1;
            }

            // 悬停光标提示（未拖动/未框选时）：手柄方向光标 / 移动光标
            if (hovered && !_marquee && _dragMode == HandleKind.None && !ImGui.IsMouseDown(ImGuiMouseButton.Middle))
            {
                int hoverIdx = FindRegionAt(mouseImg);
                if (hoverIdx >= 0)
                {
                    var hk = HitTestRegionHandles(RegionScreenRect(hoverIdx, origin), ImGui.GetMousePos());
                    if (hk != HandleKind.None) ImGui.SetMouseCursor(CursorFor(hk));
                }
            }

            // —— 像素模式（≥4x）：像素网格线 + 悬停格高亮 ——
            if (_zoom >= 4f)
            {
                // 可视区裁剪：只画视口内的网格（循环数与视口尺寸挂钩，与纹理尺寸解耦——严禁全图循环）
                var vMin = ScreenToTex(origin, origin, _pan, _zoom);
                var vMax = ScreenToTex(origin + childSize, origin, _pan, _zoom);
                int gx0 = Math.Max(0, (int)MathF.Floor(vMin.X));
                int gx1 = Math.Min(_texW, (int)MathF.Ceiling(vMax.X));
                int gy0 = Math.Max(0, (int)MathF.Floor(vMin.Y));
                int gy1 = Math.Min(_texH, (int)MathF.Ceiling(vMax.Y));
                const uint gridCol = 0x30FFFFFF;
                float topY = imgMin.Y + gy0 * _zoom, botY = imgMin.Y + gy1 * _zoom;
                for (int gx = gx0; gx <= gx1; gx++)
                {
                    float sx = imgMin.X + gx * _zoom;
                    dl.AddLine(new Vector2(sx, topY), new Vector2(sx, botY), gridCol);
                }
                float leftX = imgMin.X + gx0 * _zoom, rightX = imgMin.X + gx1 * _zoom;
                for (int gy = gy0; gy <= gy1; gy++)
                {
                    float sy = imgMin.Y + gy * _zoom;
                    dl.AddLine(new Vector2(leftX, sy), new Vector2(rightX, sy), gridCol);
                }

                // 悬停格高亮（鼠标落在纹理范围内）
                if (hovered)
                {
                    int hx = (int)MathF.Floor(mouseImg.X), hy = (int)MathF.Floor(mouseImg.Y);
                    if (hx >= 0 && hx < _texW && hy >= 0 && hy < _texH)
                    {
                        var hMin = imgMin + new Vector2(hx * _zoom, hy * _zoom);
                        dl.AddRectFilled(hMin, hMin + new Vector2(_zoom, _zoom), 0x60FFFFFF);
                    }
                }
            }

            // —— 已确认 region：半透明填充 + 轮廓 + 名称标签 ——
            for (int i = 0; i < _atlas.Regions.Count; i++)
            {
                var r = _atlas.Regions[i];
                var min = origin + _pan + new Vector2(r.Source.X * _zoom, r.Source.Y * _zoom);
                var max = min + new Vector2(r.Source.Width * _zoom, r.Source.Height * _zoom);
                bool sel = i == _selectedRegion;
                dl.AddRectFilled(min, max, sel ? 0x9040E0FFu : 0x3040E0FFu);
                dl.AddRect(min, max, sel ? 0xFFFF8040u : 0xFF40E0FFu);
                dl.AddText(new Vector2(min.X + 2f, min.Y + 1f), sel ? 0xFFFFD040u : 0xFF40E0FFu,
                    $"{r.Name} {r.Source.Width}×{r.Source.Height}");
            }

            // —— 框选实时预览 ——
            if (_marquee)
            {
                var rect = NormalizeRect(_dragStartImg, _dragCurImg);
                var min = origin + _pan + new Vector2(rect.X * _zoom, rect.Y * _zoom);
                var max = min + new Vector2(rect.Width * _zoom, rect.Height * _zoom);
                dl.AddRectFilled(min, max, 0x30FFFFFF);
                dl.AddRect(min, max, 0xFFFFFFFF);
                dl.AddText(new Vector2(min.X + 2f, min.Y + 1f), 0xFFFFFFFF,
                    $"{rect.Width}×{rect.Height}");

                // 选区像素格实时高亮（≥4x；格数上限保帧率——超限退化为上方的覆盖层 + 网格线）
                if (_zoom >= 4f && rect.Width * rect.Height <= MaxHighlightCells)
                {
                    for (int py = rect.Y; py < rect.Y + rect.Height; py++)
                    {
                        for (int px = rect.X; px < rect.X + rect.Width; px++)
                        {
                            var cMin = origin + _pan + new Vector2(px * _zoom, py * _zoom);
                            dl.AddRectFilled(cMin, cMin + new Vector2(_zoom, _zoom), 0x50FFFFFF);
                        }
                    }
                }
            }

            // —— 右键：命中 region → 弹出操作菜单 ——
            if (hovered && ImGui.IsMouseReleased(ImGuiMouseButton.Right))
            {
                var hit = FindRegionAt(mouseImg);
                if (hit >= 0)
                {
                    _selectedRegion = hit;
                    SyncNameBuffer();
                    ImGui.SetNextWindowPos(ImGui.GetMousePos());
                    ImGui.OpenPopup("sepa_region_ctx");
                }
            }
            if (ImGui.BeginPopup("sepa_region_ctx"))
            {
                var sel = SelectedOrNull();
                ImGui.TextDisabled(sel?.Name ?? "（无选中）");
                ImGui.Separator();
                if (sel != null)
                {
                if (ImGui.MenuItem("导出为新图像")) ExportRegion(sel);
                if (ImGui.MenuItem("裁剪至内容")) TrimSelected();
                if (ImGui.MenuItem("删除")) { _atlas.Regions.RemoveAt(_selectedRegion); _selectedRegion = -1; }
                }
                ImGui.EndPopup();
            }
            // 插入索引对话框（普通弹窗，非 modal）
            if (ImGui.BeginPopup("sepa_insert_idx"))
            {
                ImGui.Text("移动到索引：");
                ImGui.InputInt("##sepa_insert", ref _insertIdx);
                _insertIdx = Math.Clamp(_insertIdx, 0, Math.Max(0, _atlas.Regions.Count - 1));
                if (ImGui.Button("移动") && _selectedRegion >= 0)
                {
                    var r = _atlas.Regions[_selectedRegion];
                    _atlas.Regions.RemoveAt(_selectedRegion);
                    _atlas.Regions.Insert(Math.Min(_insertIdx, _atlas.Regions.Count), r);
                    _selectedRegion = _insertIdx;
                    ImGui.CloseCurrentPopup();
                }
                ImGui.EndPopup();
            }

            // 图像边界描边
            var sdl = ImGui.GetWindowDrawList();
            sdl.AddRect(imgMin, imgMin + imgSize, 0xFF404040);

            ImGui.EndChild();
        }

        /// <summary>右侧边栏：文件信息 / 操作反馈 / 保存 / region 列表 / 选中编辑。</summary>
        private void DrawSidebar()
        {
            // 操作反馈条（最近一次按钮执行结果，2.5s 后消失）
            if (_statusMsg != null)
            {
                double now = ImGui.GetTime();
                if (now >= _statusUntil) { _statusMsg = null; }
                else
                {
                    float alpha = (float)Math.Clamp((_statusUntil - now) / 0.6, 0.0, 1.0);
                    ImGui.TextColored(_statusOk
                        ? new Vector4(0.3f, 1f, 0.4f, alpha)
                        : new Vector4(1f, 0.4f, 0.4f, alpha), _statusMsg);
                }
            }

            ImGui.TextDisabled("图集分割");
            ImGui.TextWrapped($"纹理：{Path.GetFileName(_uri)}");
            ImGui.TextDisabled($"{_texW} × {_texH} px ｜ 区域 {_atlas.Regions.Count}");
            ImGui.TextWrapped("左键拖拽框选 · 中键平移 · 滚轮缩放 · 双击复位");

            ImGui.Separator();
            if (ImGui.Button("保存 .sepa", new Vector2(-1, 0)))
                SaveSepa();
            if (ImGui.Button("自动切分所有帧…", new Vector2(-1, 0)))
            {
                if (_pixels == null)
                {
                    FlashStatus("像素缓存未就绪", ok: false);
                }
                else
                {
                    _autoSplitResult = SepaAtlasUtils.DetectFrames(_pixels, _texW, _texH);
                    ImGui.OpenPopup("sepa_autosplit_confirm");
                }
            }
            ImGui.TextDisabled("（数组顺序 = 图集序列帧序）");

            ImGui.Separator();
            ImGui.Text("区域列表（点击选中）");
            for (int i = 0; i < _atlas.Regions.Count; i++)
            {
                var r = _atlas.Regions[i];
                ImGui.PushID($"sepa_r{i}");
                bool sel = i == _selectedRegion;
                if (ImGui.Selectable($"{i}: {r.Name}  ({r.Source.X},{r.Source.Y} {r.Source.Width}×{r.Source.Height})", sel))
                {
                    _selectedRegion = i;
                    SyncNameBuffer();
                }
                ImGui.PopID();
            }
            if (_atlas.Regions.Count == 0)
                ImGui.TextDisabled("（拖拽框选以添加区域）");

            // ★ 弹窗渲染块必须在任何 early return 之前：OpenPopup 与 BeginPopup 须同帧同 ID 作用域配对，
            //   被 return 跳过 ⇒ 点在「无选中区域」状态下的按钮（如自动切分）毫无反应
            DrawSidebarPopups();

            var selRegion = SelectedOrNull();
            if (selRegion == null || _selectedRegion < 0) return;
            var region = selRegion!;

            ImGui.Separator();
            ImGui.Text($"编辑：{_selectedRegion}");

            // 重命名（选中即编辑：InputText 即时写回 region.Name）
            ImGui.SetNextItemWidth(-1);
            if (ImGui.InputText("##sepa_name", ref _nameBuffer, 64) && !string.IsNullOrWhiteSpace(_nameBuffer))
                region.Name = _nameBuffer;

            // 数值调整（重新调整大小）：X/Y/W/H 四个拖拽框
            int x = region.Source.X, y = region.Source.Y;
            int w = region.Source.Width, h = region.Source.Height;
            ImGui.SetNextItemWidth(-34f);
            bool cx = ImGui.DragInt("##sepa_x", ref x, 0.5f, 0, _texW); ImGui.SameLine(); ImGui.TextDisabled("X");
            ImGui.SetNextItemWidth(-34f);
            bool cy = ImGui.DragInt("##sepa_y", ref y, 0.5f, 0, _texH); ImGui.SameLine(); ImGui.TextDisabled("Y");
            ImGui.SetNextItemWidth(-34f);
            bool cw = ImGui.DragInt("##sepa_w", ref w, 0.5f, 1, _texW); ImGui.SameLine(); ImGui.TextDisabled("W");
            ImGui.SetNextItemWidth(-34f);
            bool ch = ImGui.DragInt("##sepa_h", ref h, 0.5f, 1, _texH); ImGui.SameLine(); ImGui.TextDisabled("H");
            if (cx || cy || cw || ch)
            {
                region.Source = new Rectangle(
                    Math.Clamp(x, 0, _texW - 1), Math.Clamp(y, 0, _texH - 1),
                    Math.Clamp(w, 1, _texW), Math.Clamp(h, 1, _texH));
            }


            // 操作按钮
            if (ImGui.Button("裁剪至内容", new Vector2(-1, 0)))
                TrimSelected();
            if (ImGui.Button("导出为新图像", new Vector2(-1, 0)))
                ExportRegion(region);
            if (ImGui.Button("插入到索引…", new Vector2(-1, 0)))
            {
                _insertIdx = Math.Max(0, _atlas.Regions.Count - 1);
                ImGui.OpenPopup("sepa_insert_idx");
            }
            if (ImGui.Button("上移", new Vector2(88, 0)))
            {
                if (_selectedRegion > 0)
                {
                    (_atlas.Regions[_selectedRegion - 1], _atlas.Regions[_selectedRegion]) =
                        (_atlas.Regions[_selectedRegion], _atlas.Regions[_selectedRegion - 1]);
                    _selectedRegion--;
                }
            }
            ImGui.SameLine();
            if (ImGui.Button("下移", new Vector2(88, 0)))
            {
                if (_selectedRegion < _atlas.Regions.Count - 1)
                {
                    (_atlas.Regions[_selectedRegion + 1], _atlas.Regions[_selectedRegion]) =
                        (_atlas.Regions[_selectedRegion], _atlas.Regions[_selectedRegion + 1]);
                    _selectedRegion++;
                }
            }
            ImGui.SameLine();
            if (ImGui.Button("删除", new Vector2(88, 0)))
            {
                _atlas.Regions.RemoveAt(_selectedRegion);
                _selectedRegion = -1;
                FlashStatus("已删除区域", ok: true);
            }

        }


        /// <summary>
        /// 侧边栏的两个弹窗渲染块（插入索引 / 自动切分确认）。
        /// <b>必须在 DrawSidebar 的任何 early return 之前调用</b>——OpenPopup 与 BeginPopup
        /// 必须同帧同 ID 作用域配对，被 return 跳过 ⇒ 按钮点击毫无反应（曾踩：无选中区域时自动切分无响应）。
        /// </summary>
        private void DrawSidebarPopups()
        {
            // 「插入到索引」弹窗渲染块（OpenPopup 与 BeginPopup 必须同 ID 作用域配对，
            // 缺少渲染块 = 点按钮无任何感应）
            if (ImGui.BeginPopup("sepa_insert_idx"))
            {
                ImGui.Text("移动到索引：");
                ImGui.SetNextItemWidth(120);
                ImGui.InputInt("##sepa_insert", ref _insertIdx);
                _insertIdx = Math.Clamp(_insertIdx, 0, Math.Max(0, _atlas.Regions.Count - 1));
                if (ImGui.Button("移动") && _selectedRegion >= 0)
                {
                    var r = _atlas.Regions[_selectedRegion];
                    _atlas.Regions.RemoveAt(_selectedRegion);
                    _atlas.Regions.Insert(Math.Min(_insertIdx, _atlas.Regions.Count), r);
                    _selectedRegion = _insertIdx;
                    SyncNameBuffer();
                    ImGui.CloseCurrentPopup();
                    FlashStatus($"已移动到索引 {_insertIdx}", ok: true);
                }
                ImGui.EndPopup();
            }

            // 「自动切分」确认弹窗渲染块（OpenPopup 与 BeginPopup 必须同 ID 作用域配对；
            // 普通弹窗非 modal——不锁输入；替换不可撤销故必须确认）
            if (ImGui.BeginPopup("sepa_autosplit_confirm"))
            {
                int detected = _autoSplitResult?.Count ?? 0;
                ImGui.Text($"检测到 {detected} 个区域");
                if (detected == 0)
                    ImGui.TextColored(new Vector4(1f, 0.6f, 0.2f, 1f), "（未检测到内容——纹理可能全透明）");
                ImGui.TextDisabled($"将替换当前 {_atlas.Regions.Count} 个区域（不可撤销）");
                if (detected > 0 && ImGui.Button("替换"))
                {
                    _atlas.Regions.Clear();
                    foreach (var rect in _autoSplitResult!)
                    {
                        _atlas.Regions.Add(new SepaAtlasRegion
                        {
                            Name = $"region_{_atlas.Regions.Count}",
                            Source = rect,
                        });
                    }
                    _selectedRegion = _atlas.Regions.Count > 0 ? 0 : -1;
                    SyncNameBuffer();
                    ImGui.CloseCurrentPopup();
                    FlashStatus($"已自动切分：{detected} 个区域（请手动微调）", ok: true);
                }
                ImGui.SameLine();
                if (ImGui.Button("取消"))
                    ImGui.CloseCurrentPopup();
                ImGui.EndPopup();
            }
        }

        /// <summary>设置操作反馈条（侧边栏顶部显示 2.5s）。</summary>
        private void FlashStatus(string msg, bool ok)
        {
            _statusMsg = msg;
            _statusOk = ok;
            _statusUntil = ImGui.GetTime() + 2.5;
        }

        // ==================== 工具与操作 ====================

        /// <summary>屏幕坐标 → 图像纹理坐标（<b>纯函数</b>，自检 4.10）。</summary>
        public static Vector2 ScreenToTex(Vector2 screen, Vector2 origin, Vector2 pan, float zoom)
            => (screen - origin - pan) / zoom;

        /// <summary>
        /// 由资产名（Content 相对路径、<b>无扩展名</b>——与 .sepa 的 texture 字段 / Catalog 登记名同源）
        /// 在 Content 目录探测纹理文件（扩展名优先级 png → jpg → jpeg → bmp）。
        /// 用于「以 .sepa 为入口」时定位原始纹理：Catalog 反查失败的回退路径（<b>纯 IO 函数</b>，自检 4.17）。
        /// </summary>
        public static string? FindTextureFileForAsset(string contentDir, string assetName)
        {
            if (string.IsNullOrEmpty(contentDir) || string.IsNullOrEmpty(assetName)) return null;
            string rel = assetName.Replace('/', Path.DirectorySeparatorChar);
            foreach (string ext in new[] { ".png", ".jpg", ".jpeg", ".bmp" })
            {
                string candidate = Path.Combine(contentDir, rel + ext);
                if (File.Exists(candidate)) return candidate;
            }
            return null;
        }

        /// <summary>region 拖动/调整的命中类型（<b>角 &gt; 边 &gt; 内部移动</b>）。</summary>
        public enum HandleKind { None, Move, N, S, W, E, NW, NE, SW, SE }

        /// <summary>
        /// 命中检测（<b>纯函数</b>，自检 4.14）：给定 region 的<b>屏幕矩形</b>与鼠标屏幕坐标，
        /// 判定落在哪个手柄。手柄宽 <paramref name="handlePx"/> 为屏幕像素（不随缩放变化）。
        /// 优先级：4 角 &gt; 4 边 &gt; 内部（<see cref="HandleKind.Move"/>）&gt; 外部（None）。
        /// </summary>
        public static HandleKind HitTestRegionHandles(Rectangle rectScreen, Vector2 mouse, float handlePx = 6f)
        {
            float left = rectScreen.Left, top = rectScreen.Top;
            float right = rectScreen.Right, bottom = rectScreen.Bottom;

            bool nearL = mouse.X >= left - handlePx && mouse.X <= left + handlePx;
            bool nearR = mouse.X >= right - handlePx && mouse.X <= right + handlePx;
            bool nearT = mouse.Y >= top - handlePx && mouse.Y <= top + handlePx;
            bool nearB = mouse.Y >= bottom - handlePx && mouse.Y <= bottom + handlePx;
            bool inX = mouse.X >= left - handlePx && mouse.X <= right + handlePx;
            bool inY = mouse.Y >= top - handlePx && mouse.Y <= bottom + handlePx;
            if (!inX || !inY) return HandleKind.None;

            if (nearL && nearT) return HandleKind.NW;
            if (nearR && nearT) return HandleKind.NE;
            if (nearL && nearB) return HandleKind.SW;
            if (nearR && nearB) return HandleKind.SE;
            if (nearT) return HandleKind.N;
            if (nearB) return HandleKind.S;
            if (nearL) return HandleKind.W;
            if (nearR) return HandleKind.E;
            return HandleKind.Move;
        }

        /// <summary>
        /// 应用拖动/调整（<b>纯函数</b>，自检 4.14）：<paramref name="start"/> 为按下时的原始矩形，
        /// <paramref name="deltaImg"/> 为图像坐标增量。按 <paramref name="kind"/> 只改对应边（Move 整体平移）。
        /// <para>
        /// 语义（图片编辑器标准）：<b>Move 保持尺寸</b>贴边钳制；<b>边/角 resize 钳制到最小 1px</b>
        /// —— 拖过头不翻转（不交换两侧），停在极限尺寸，拖动中"抓住的边"始终跟随鼠标。
        /// </para>
        /// </summary>
        public static Rectangle ApplyResize(Rectangle start, HandleKind kind, Vector2 deltaImg, int texW, int texH)
        {
            int dx = (int)MathF.Round(deltaImg.X);
            int dy = (int)MathF.Round(deltaImg.Y);

            if (kind == HandleKind.Move)
            {
                // 整体平移：保持尺寸贴在画布内
                int nx = Math.Clamp(start.X + dx, 0, Math.Max(0, texW - start.Width));
                int ny = Math.Clamp(start.Y + dy, 0, Math.Max(0, texH - start.Height));
                return new Rectangle(nx, ny, start.Width, start.Height);
            }

            const int minSize = 1;
            int x0 = start.X, y0 = start.Y;
            int x1 = start.X + start.Width, y1 = start.Y + start.Height;

            bool west = kind is HandleKind.W or HandleKind.NW or HandleKind.SW;
            bool east = kind is HandleKind.E or HandleKind.NE or HandleKind.SE;
            bool north = kind is HandleKind.N or HandleKind.NW or HandleKind.NE;
            bool south = kind is HandleKind.S or HandleKind.SW or HandleKind.SE;

            if (west) x0 = Math.Clamp(x0 + dx, 0, x1 - minSize);
            if (east) x1 = Math.Clamp(x1 + dx, x0 + minSize, texW);
            if (north) y0 = Math.Clamp(y0 + dy, 0, y1 - minSize);
            if (south) y1 = Math.Clamp(y1 + dy, y0 + minSize, texH);

            return new Rectangle(x0, y0, x1 - x0, y1 - y0);
        }

        /// <summary>手柄 → 鼠标光标（拖动/悬停提示）。</summary>
        public static ImGuiMouseCursor CursorFor(HandleKind kind) => kind switch
        {
            HandleKind.NW or HandleKind.SE => ImGuiMouseCursor.ResizeNWSE,
            HandleKind.NE or HandleKind.SW => ImGuiMouseCursor.ResizeNESW,
            HandleKind.N or HandleKind.S => ImGuiMouseCursor.ResizeNS,
            HandleKind.E or HandleKind.W => ImGuiMouseCursor.ResizeEW,
            HandleKind.Move => ImGuiMouseCursor.ResizeAll,
            _ => ImGuiMouseCursor.Arrow,
        };

        /// <summary>region 的屏幕矩形（绘制/hit test 同源公式：origin + pan + Source × zoom）。</summary>
        private Rectangle RegionScreenRect(int index, Vector2 origin)
        {
            var src = _atlas.Regions[index].Source;
            var min = origin + _pan + new Vector2(src.X * _zoom, src.Y * _zoom);
            return new Rectangle((int)min.X, (int)min.Y,
                Math.Max(1, (int)MathF.Round(src.Width * _zoom)),
                Math.Max(1, (int)MathF.Round(src.Height * _zoom)));
        }

        /// <summary>两点归一化为正矩形（图像坐标，取整 + 夹取到纹理范围）。</summary>
        private Rectangle NormalizeRect(Vector2 a, Vector2 b)
        {
            int x0 = (int)MathF.Round(MathF.Min(a.X, b.X));
            int y0 = (int)MathF.Round(MathF.Min(a.Y, b.Y));
            int x1 = (int)MathF.Round(MathF.Max(a.X, b.X));
            int y1 = (int)MathF.Round(MathF.Max(a.Y, b.Y));
            x0 = Math.Clamp(x0, 0, _texW); x1 = Math.Clamp(x1, 0, _texW);
            y0 = Math.Clamp(y0, 0, _texH); y1 = Math.Clamp(y1, 0, _texH);
            return new Rectangle(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
        }

        private Vector2 ClampToTexture(Vector2 img)
            => new(Math.Clamp(img.X, 0, _texW), Math.Clamp(img.Y, 0, _texH));

        /// <summary>命中检测：最上层（数组序靠后）包含该图像坐标的 region；无则 -1。</summary>
        private int FindRegionAt(Vector2 imgPos)
        {
            for (int i = _atlas.Regions.Count - 1; i >= 0; i--)
                if (_atlas.Regions[i].Source.Contains((int)imgPos.X, (int)imgPos.Y))
                    return i;
            return -1;
        }

        private SepaAtlasRegion? SelectedOrNull()
            => _selectedRegion >= 0 && _selectedRegion < _atlas.Regions.Count
                ? _atlas.Regions[_selectedRegion] : null;

        private void SyncNameBuffer()
        {
            var sel = SelectedOrNull();
            _nameBuffer = sel?.Name ?? "";
        }

        /// <summary>裁剪选中区域到非透明像素包围盒。</summary>
        private void TrimSelected()
        {
            var sel = SelectedOrNull();
            if (sel == null || _pixels == null) return;
            var trimmed = SepaAtlasUtils.TrimOpaque(_pixels, _texW, sel.Source);
            if (trimmed != Rectangle.Empty)
            {
                sel.Source = trimmed;
                FlashStatus($"已裁剪至内容 ({trimmed.X},{trimmed.Y} {trimmed.Width}×{trimmed.Height})", ok: true);
            }
            else
            {
                FlashStatus("区域内全透明，未裁剪", ok: false);
            }
        }

        /// <summary>
        /// 导出选中区域为独立图像：<b>SaveFileDialog 让用户指定名称/格式/路径</b>
        /// （默认 Content 目录 + 区域名.png）。支持 PNG / JPEG（按所选扩展名分派保存编码器）。
        /// 落在工程 Content 内时自动刷新资产目录。
        /// </summary>
        private void ExportRegion(SepaAtlasRegion region)
        {
            if (_tex == null) return;
            var project = _app.Project;
            string defaultDir = project?.ContentDir ?? Path.GetDirectoryName(_uri!) ?? ".";
            using var dlg = new SaveFileDialog
            {
                Title = $"导出区域「{region.Name}」为新图像",
                Filter = "PNG 图像 (*.png)|*.png|JPEG 图像 (*.jpg;*.jpeg)|*.jpg;*.jpeg",
                InitialDirectory = defaultDir,
                FileName = $"{region.Name}.png",
                OverwritePrompt = true,
                AddExtension = true,
            };
            if (dlg.ShowDialog() != DialogResult.OK) return;
            string path = dlg.FileName;

            try
            {
                var px = new Color[region.Source.Width * region.Source.Height];
                _tex.GetData(0, region.Source, px, 0, px.Length);
                var outTex = new Texture2D(_app.GraphicsDevice, region.Source.Width, region.Source.Height);
                outTex.SetData(px);
                using (var ms = new MemoryStream())
                {
                    string ext = Path.GetExtension(path).ToLowerInvariant();
                    if (ext == ".jpg" || ext == ".jpeg")
                        outTex.SaveAsJpeg(ms, region.Source.Width, region.Source.Height);
                    else
                        outTex.SaveAsPng(ms, region.Source.Width, region.Source.Height);
                    File.WriteAllBytes(path, ms.ToArray());
                }
                outTex.Dispose();

                // 落在工程 Content 内 → 刷新资产目录（外部路径不进 Catalog）
                bool inContent = project != null
                    && path.StartsWith(project.ContentDir, StringComparison.OrdinalIgnoreCase);
                if (inContent) _app.RefreshCatalog();
                FlashStatus($"已导出：{path}", ok: true);
            }
            catch (Exception ex)
            {
                FlashStatus($"导出失败：{ex.Message}", ok: false);
            }
        }

        /// <summary>保存 .sepa（SaveFileDialog 默认 Content + 纹理同名；texture 字段写相对资产名）。</summary>
        private void SaveSepa()
        {
            var project = _app.Project;
            if (project == null)
            {
                ImGui.TextColored(new Vector4(1f, 0.6f, 0.2f, 1f), "（无打开的工程，无法保存）");
                return;
            }
            string defaultName = Path.GetFileNameWithoutExtension(_uri!) + ".sepa";
            using var dlg = new SaveFileDialog
            {
                Title = "保存图集分割数据",
                Filter = "Stone 图集 (*.sepa)|*.sepa",
                InitialDirectory = project.ContentDir,
                FileName = defaultName,
                OverwritePrompt = true,
            };
            if (dlg.ShowDialog() != DialogResult.OK) return;

            // 纹理资产名 = 纹理文件相对 ContentDir、去扩展名、正斜杠（对齐 .anim 资源名约定）
            string rel = Path.GetRelativePath(project.ContentDir, _uri!);
            _atlas.TextureAsset = Path.ChangeExtension(rel, null).Replace('\\', '/');

            if (_app.IsPlaying)
            {
                _app.ShowToast("运行时预览：图集拆分不写盘（F6 结束后重试）", 3f);
                return;
            }
            File.WriteAllText(dlg.FileName, _atlas.ToJson());
            _app.RefreshCatalog();
            _savedPath = dlg.FileName;
            FlashStatus($"已保存：{dlg.FileName}（{_atlas.Regions.Count} 区域）", ok: true);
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
            _pixels = null;
            _loadedUri = null;
        }
    }
}
