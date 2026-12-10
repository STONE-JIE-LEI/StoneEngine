using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Tilemap;
using ImGuiNET;
using NumVec2 = System.Numerics.Vector2;
// ★ 编辑器工程开了 UseWindowsForms ⇒ System.Drawing 也在隐式 using 里，Color 会歧义（仓库既有惯例：显式钉别名）
using Color = Microsoft.Xna.Framework.Color;
using Rectangle = Microsoft.Xna.Framework.Rectangle;

namespace StoneEngine.Editor.Tilemap
{
    /// <summary>
    /// <b>瓦片集调色板</b>：把当前瓦片集画成可点选的一整块图，点击即设笔刷 GID。
    /// <para>两种模式，命中判据都与 <see cref="Tileset.GetSourceRect"/> / 渲染同源：</para>
    /// <list type="number">
    /// <item><b>图集模式</b>（<c>ImageUri</c>）：直接用 <see cref="Tileset.Texture"/>（渲染器已加载，零额外 IO），
    ///   <c>gid = FirstGid + row * EffectiveColumns + col</c>，格步进含 <c>spacing</c>、起点含 <c>margin</c>；</item>
    /// <item><b>Per-Tile 模式</b>（每瓦片独立 PNG，WinForms 版导出的就是这种）：把各瓦片 CPU 拼成一张缩略图图集，
    ///   格列表 = <see cref="Tileset.AvailableGids"/>（<b>真实存在的 GID</b>，允许稀疏！）——
    ///   ★ 早期版本按 <c>FirstGid + index</c> 枚举 0..TileCount-1，遇到稀疏数据（用户的图是 1/2/4，没有 3）
    ///   就会多出一个"GID 3"，而且 <c>Tileset.GetTileTexture</c> 当时还会回退到第一张纹理 ⇒ 面板显示"3 = 泥土"。
    ///   现在每个格子都**标注真实 GID**，不存在的 GID 不会出现在面板里。</item>
    /// </list>
    /// </summary>
    public sealed class TilemapPalette
    {
        /// <summary>Per-Tile 缩略图图集里每格的像素边长（源纹理按最近邻缩放进去）。</summary>
        public const int ThumbCellSize = 32;

        /// <summary>Per-Tile 模式最多拼接的瓦片数（超出只显示前 N 个并提示）。</summary>
        public const int MaxThumbTiles = 4096;

        /// <summary>
        /// <b>该图层应该看到哪些瓦片集</b>（调色板的过滤判据，纯函数便于回归断言）。
        /// <para>
        /// 规则：图层绑定了瓦片集（<see cref="TileLayerData.TilesetName"/> 非空且能按名字找到）
        /// ⇒ <b>只列那一个</b>；否则（未绑定 / 名字找不到）⇒ 列出全部（老行为，另有 UI 提示）。
        /// </para>
        /// <para>
        /// ★ 为什么必须过滤：多层各自一个瓦片集时（WinForms 导出：Ground_Tileset / Surface_Tileset，
        /// 两层 FirstGid 都是 1），把全部瓦片集摊在面板里 ⇒ 用户看到"两层的瓦片混在一起"（污染），
        /// 而且笔刷 GID 落在哪个瓦片集上是靠全局查找猜的 ⇒ 画上去的和选中的不是同一张。
        /// </para>
        /// </summary>
        /// <param name="all">地图里全部瓦片集（实况 <c>TileMap.Tilesets</c>）。</param>
        /// <param name="layerTilesetName">当前图层的绑定名（空 = 未绑定）。</param>
        /// <returns>调色板要展示的瓦片集列表（保序）。</returns>
        public static IReadOnlyList<Tileset> VisibleTilesetsForLayer(
            IReadOnlyList<Tileset>? all, string? layerTilesetName)
        {
            if (all == null || all.Count == 0) return Array.Empty<Tileset>();
            if (!string.IsNullOrEmpty(layerTilesetName))
            {
                for (int i = 0; i < all.Count; i++)
                {
                    if (all[i] != null && string.Equals(all[i].Data.Name, layerTilesetName, StringComparison.Ordinal))
                        return new[] { all[i] };
                }
            }
            return all;
        }

        private nint _texId;
        private Texture2D? _texSource;
        private Texture2D? _thumbAtlas;
        private object? _thumbKey;
        private int _thumbColumns;
        private int[] _thumbGids = Array.Empty<int>();
        private int _thumbMissing;

        /// <summary>自定义调色盘是否展开（面板实例持有；切换地图时保持用户上次的开合状态）。</summary>
        private bool _customPickerOpen;

        /// <summary>调色盘当前取色（ImGui 0..1 RGBA；占位色只用 RGB）。</summary>
        private System.Numerics.Vector4 _pickerColor = new(0.62f, 0.35f, 0.82f, 1f);

        /// <summary>取证模式下是否已自动展开过调色盘（只做一次）。</summary>
        private bool _fallbackShotProbeDone;

        /// <summary>释放 ImGui 纹理注册与自建的缩略图纹理。</summary>
        public void Dispose(EditorApp app)
        {
            if (_texId != 0) { app.ImGui?.UnregisterTexture(_texId); _texId = 0; }
            _texSource = null;
            _thumbKey = null;
            _thumbGids = Array.Empty<int>();
            // 缩略图图集是我们自己 new 的 ⇒ 需要 Dispose（与"注册方不释放"的约定相反）
            try { _thumbAtlas?.Dispose(); } catch { /* 设备已重置等 */ }
            _thumbAtlas = null;
        }

        /// <summary>绘制调色板并处理点选。</summary>
        public void Draw(EditorApp app, TileMap map, Tileset? tileset, TilemapEditSession session,
            float maxWidth, float maxHeight)
        {
            if (tileset == null)
            {
                DrawFallback(app, map, session, maxWidth, maxHeight);
                return;
            }

            // ★ .sepa 图集：按区域原始矩形选瓦片（区域可以是任意排布，网格/间隔不参与）
            if (tileset.UsesAtlasRegions) { DrawAtlasRegions(app, tileset, session, maxWidth, maxHeight); return; }
            if (!tileset.IsPerTileMode) { DrawAtlas(app, tileset, session, maxWidth, maxHeight); return; }
            DrawPerTile(app, tileset, session, maxWidth, maxHeight);
        }

        // ==================== 无图集兜底色板 ====================

        /// <summary>
        /// <b>无瓦片集时的占位色调色板</b>：固定 8 色 + 用户调色盘新建的任意颜色，点色块即设笔刷 GID。
        /// <para>
        /// 自定义色从 GID 9 起按创建顺序固定分配，存进工程配置；渲染器与这里都走
        /// <see cref="TileFallbackPalette.ForGid"/> 同一张色表，所以"面板选的颜色 = 视口里的颜色"。
        /// 只追加/重写、不删除：删中间项会让后续 GID 整体前移，已画在地图上的格子会变色。
        /// </para>
        /// </summary>
        /// <param name="app">编辑器应用（自定义色板的持久化与渲染器注入）。</param>
        /// <param name="map">当前编辑的地图。</param>
        /// <param name="session">当前编辑会话（只改 <see cref="TilemapEditSession.BrushGid"/>）。</param>
        /// <param name="maxWidth">可用宽度。</param>
        /// <param name="maxHeight">可用高度（保留参数与图集调色板一致）。</param>
        private void DrawFallback(EditorApp app, TileMap map, TilemapEditSession session,
            float maxWidth, float maxHeight)
        {
            _ = maxHeight;
            var custom = app.CustomTilePaletteFor(map);
            int customCount = custom?.Count ?? 0;
            int total = TileFallbackPalette.ColorCount + customCount;

            // 取证：--tilemap-fallback-shot 下自动展开调色盘，让 ColorPicker4 走一遍真实帧
            // （进程不崩 + ImGui 无断言即证明调色盘可绘制；平时默认折叠，不占版面）。
            if (app.IsTileMapFallbackShot && !_fallbackShotProbeDone)
            {
                _fallbackShotProbeDone = true;
                _customPickerOpen = true;
                Console.WriteLine($"[4.6AS] 占位调色板真实帧：固定 {TileFallbackPalette.ColorCount} 色 + 自定义 {customCount} 色，调色盘已展开");
            }

            ImGuiNET.ImGui.TextDisabled($"无瓦片集：占位色块（固定 {TileFallbackPalette.ColorCount} 色"
                + (customCount > 0 ? $" + 自定义 {customCount} 色" : "") + "）");
            ImGuiNET.ImGui.TextWrapped(
                "绑定瓦片集后，同一 GID 会显示真实瓦片；占位色只保证没有图集时也能看见和编辑。");

            const float cell = 34f;
            const float gap = 6f;
            int perRow = Math.Max(1, (int)((Math.Max(cell, maxWidth) + gap) / (cell + gap)));
            for (int i = 0; i < total; i++)
            {
                if (i % perRow != 0) ImGuiNET.ImGui.SameLine(0f, gap);
                int gid = i + 1;
                var c = TileFallbackPalette.ForGid(gid, custom);
                var color = new System.Numerics.Vector4(c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f);
                ImGuiNET.ImGui.PushID("tile_fallback_" + i);
                bool selected = session.BrushGid == gid;
                if (ImGuiNET.ImGui.ColorButton("##swatch", color, ImGuiNET.ImGuiColorEditFlags.NoTooltip,
                        new NumVec2(cell, cell)))
                {
                    session.BrushGid = gid;
                }
                if (ImGuiNET.ImGui.IsItemHovered())
                    ImGuiNET.ImGui.SetTooltip(gid > TileFallbackPalette.ColorCount
                        ? $"GID {gid}（自定义色）"
                        : $"GID {gid}（占位色）");
                if (selected)
                {
                    var p0 = ImGuiNET.ImGui.GetItemRectMin();
                    var p1 = ImGuiNET.ImGui.GetItemRectMax();
                    ImGuiNET.ImGui.GetWindowDrawList().AddRect(
                        new NumVec2(p0.X + 1.5f, p0.Y + 1.5f), new NumVec2(p1.X - 1.5f, p1.Y - 1.5f),
                        0xFF40C0FFu, 0f, ImGuiNET.ImDrawFlags.None, 2f);
                }
                ImGuiNET.ImGui.PopID();
            }

            // ★ 色块末尾的调色盘入口：点开后可新建任意颜色的色块（GID 9 起）
            if (total % perRow != 0) ImGuiNET.ImGui.SameLine(0f, gap);
            ImGuiNET.ImGui.PushID("tile_custom_picker_toggle");
            if (ImGuiNET.ImGui.Button(_customPickerOpen ? "-" : "+", new NumVec2(cell, cell)))
                _customPickerOpen = !_customPickerOpen;
            ImGuiNET.ImGui.PopID();
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("调色盘：新建任意颜色的占位色块");

            ImGuiNET.ImGui.TextDisabled($"当前笔刷 GID：{session.BrushGid}");
            if (session.BrushGid > total)
            {
                int same = (session.BrushGid - 1) % TileFallbackPalette.ColorCount + 1;
                ImGuiNET.ImGui.TextColored(new System.Numerics.Vector4(0.95f, 0.75f, 0.4f, 1f),
                    $"GID {session.BrushGid} 超出当前色板，与 GID {same} 同色（绑定瓦片集后才会区分）");
            }

            if (!_customPickerOpen) return;
            ImGuiNET.ImGui.Separator();
            ImGuiNET.ImGui.TextDisabled("调色盘（新建任意颜色）");
            ImGuiNET.ImGui.PushItemWidth(160f);
            ImGuiNET.ImGui.ColorPicker4("##tile_custom_picker", ref _pickerColor,
                ImGuiNET.ImGuiColorEditFlags.NoSidePreview | ImGuiNET.ImGuiColorEditFlags.NoAlpha |
                ImGuiNET.ImGuiColorEditFlags.NoLabel | ImGuiNET.ImGuiColorEditFlags.NoInputs);
            ImGuiNET.ImGui.PopItemWidth();
            ImGuiNET.ImGui.SameLine();
            ImGuiNET.ImGui.ColorButton("##tile_custom_preview", _pickerColor,
                ImGuiNET.ImGuiColorEditFlags.NoTooltip, new NumVec2(46f, 46f));
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            ImGuiNET.ImGui.ColorEdit4("##tile_custom_rgb", ref _pickerColor,
                ImGuiNET.ImGuiColorEditFlags.NoLabel | ImGuiNET.ImGuiColorEditFlags.NoAlpha);
            if (ImGuiNET.ImGui.Button("创建色块", new NumVec2(-1f, 0f)))
            {
                int gid = app.AddCustomTileColor(map, PickerToColor(_pickerColor));
                session.BrushGid = gid;
            }
            if (session.BrushGid > TileFallbackPalette.ColorCount && session.BrushGid <= total
                && ImGuiNET.ImGui.Button($"更新当前色块（GID {session.BrushGid}）", new NumVec2(-1f, 0f)))
            {
                app.UpdateCustomTileColor(map, session.BrushGid, PickerToColor(_pickerColor));
            }
            ImGuiNET.ImGui.TextDisabled("自定义色从 GID 9 起；只追加/改色不删除，避免已画 GID 变色。");
        }

        /// <summary>ImGui 的 Vector4（0..1）转引擎 Color（不透明）。</summary>
        private static Color PickerToColor(System.Numerics.Vector4 v) => new Color(
            (byte)Math.Clamp((int)MathF.Round(v.X * 255f), 0, 255),
            (byte)Math.Clamp((int)MathF.Round(v.Y * 255f), 0, 255),
            (byte)Math.Clamp((int)MathF.Round(v.Z * 255f), 0, 255),
            (byte)255);

        // ==================== .sepa 区域模式 ====================

        /// <summary>
        /// <b>.sepa 图集调色板</b>：整图 + 按<b>区域原始矩形</b>命中（区域可任意排布，不需要网格/间隔）。
        /// 悬停/选中只画两个矩形（O(区域数) 仅用于命中扫描，不逐格绘制）。
        /// </summary>
        private void DrawAtlasRegions(EditorApp app, Tileset tileset, TilemapEditSession session,
            float maxWidth, float maxHeight)
        {
            var tex = tileset.Texture;
            var regions = tileset.AtlasRegions;
            if (tex == null || regions == null || regions.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("图集未加载或没有区域");
                return;
            }
            EnsureRegistered(app, tex);

            float scale = ComputeScale(tex.Width, tex.Height, maxWidth, maxHeight, maxUp: 2.5f);
            ImGuiNET.ImGui.Image(_texId, new NumVec2(tex.Width * scale, tex.Height * scale));
            var min = ImGuiNET.ImGui.GetItemRectMin();
            bool hovered = ImGuiNET.ImGui.IsItemHovered();

            int hoverIndex = -1;
            if (hovered)
            {
                var mouse = ImGuiNET.ImGui.GetIO().MousePos;
                float sx = (mouse.X - min.X) / scale, sy = (mouse.Y - min.Y) / scale;
                for (int i = 0; i < regions.Count; i++)
                {
                    var r = regions[i];
                    if (sx >= r.X && sx < r.Right && sy >= r.Y && sy < r.Bottom) { hoverIndex = i; break; }
                }
                if (hoverIndex >= 0 && ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                    session.BrushGid = tileset.FirstGid + hoverIndex;
            }

            var dl = ImGuiNET.ImGui.GetWindowDrawList();
            if (hoverIndex >= 0) DrawRegionFrame(dl, min, scale, regions[hoverIndex], 0xFF40E0FFu);
            int selIndex = session.BrushGid - tileset.FirstGid;
            if (selIndex >= 0 && selIndex < regions.Count)
            {
                DrawRegionFrame(dl, min, scale, regions[selIndex], 0xFF40FF40u);
                ImGuiNET.ImGui.TextDisabled($"当前笔刷：GID {session.BrushGid}　区域 {selIndex}"
                    + (hoverIndex >= 0 ? $"　悬停：GID {tileset.FirstGid + hoverIndex}" : string.Empty));
            }
            ImGuiNET.ImGui.TextDisabled($".sepa 图集 {tex.Width}×{tex.Height}　{regions.Count} 个区域");
        }

        /// <summary>区域高亮框（源像素矩形 → 屏幕，内收 1.5px）。</summary>
        private static void DrawRegionFrame(ImDrawListPtr dl, NumVec2 min, float scale,
            Rectangle region, uint color)
        {
            var r = CellFrameRect(min.X, min.Y, scale, region.X, region.Y, region.Width, region.Height);
            var p0 = new NumVec2(r.X0, r.Y0);
            var p1 = new NumVec2(r.X1, r.Y1);
            dl.AddRectFilled(p0, p1, (color & 0x00FFFFFFu) | 0x30000000u);
            dl.AddRect(p0, p1, color, 0f, ImDrawFlags.None, 3f);
        }
        // ==================== 图集模式 ====================

        private void DrawAtlas(EditorApp app, Tileset tileset, TilemapEditSession session,
            float maxWidth, float maxHeight)
        {
            var tex = tileset.Texture;
            if (tex == null)
            {
                ImGuiNET.ImGui.TextDisabled("图集未加载");
                return;
            }
            EnsureRegistered(app, tex);

            int tw = Math.Max(1, tileset.Data.TileWidth);
            int th = Math.Max(1, tileset.Data.TileHeight);
            // ★ 列数必须用 EffectiveColumns（= GetSourceRect 的实际切片列数）：老 XML 导出的瓦片集
            //   Columns 恒为 1（图集被当单列竖排切），用它会"面板显示的和画上去的不是同一张"。
            int columns = tileset.EffectiveColumns;
            int count = Math.Max(0, tileset.Data.TileCount);
            int margin = Math.Max(0, tileset.Data.Margin);
            int spacing = Math.Max(0, tileset.Data.Spacing);
            int stepX = Math.Max(1, tw + spacing), stepY = Math.Max(1, th + spacing);

            float scale = ComputeScale(tex.Width, tex.Height, maxWidth, maxHeight, maxUp: 2.5f);
            ImGuiNET.ImGui.Image(_texId, new NumVec2(tex.Width * scale, tex.Height * scale));
            var min = ImGuiNET.ImGui.GetItemRectMin();
            bool hovered = ImGuiNET.ImGui.IsItemHovered();

            int hoverCol = -1, hoverRow = -1, hoverGid = 0;
            if (hovered)
            {
                var mouse = ImGuiNET.ImGui.GetIO().MousePos;
                float lx = (mouse.X - min.X) / scale - margin;
                float ly = (mouse.Y - min.Y) / scale - margin;
                int col = (int)MathF.Floor(lx / stepX);
                int row = (int)MathF.Floor(ly / stepY);
                if (col >= 0 && row >= 0 && col < columns)
                {
                    int localId = row * columns + col;
                    if (localId >= 0 && localId < count)
                    {
                        hoverCol = col; hoverRow = row;
                        hoverGid = tileset.FirstGid + localId;
                        if (ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                            session.BrushGid = hoverGid;
                    }
                }
            }

            var dl = ImGuiNET.ImGui.GetWindowDrawList();
            if (hoverCol >= 0)
                DrawCellFrame(dl, min, scale, margin + hoverCol * stepX, margin + hoverRow * stepY, tw, th,
                    0xFF40E0FFu);
            int selLocal = session.BrushGid - tileset.FirstGid;
            if (selLocal >= 0 && selLocal < count)
            {
                int selCol = selLocal % columns, selRow = selLocal / columns;
                DrawCellFrame(dl, min, scale, margin + selCol * stepX, margin + selRow * stepY, tw, th, 0xFF40FF40u);
                ImGuiNET.ImGui.TextDisabled($"当前笔刷：GID {session.BrushGid}"
                    + (hoverGid > 0 ? $"　悬停：GID {hoverGid}" : string.Empty));
            }
            ImGuiNET.ImGui.TextDisabled($"图集 {tex.Width}×{tex.Height}　单瓦片 {tw}×{th}　"
                + $"{columns} 列 × {count} 个（GID {tileset.FirstGid}~{tileset.LastGid}）");
        }

        // ==================== Per-Tile 模式 ====================

        private void DrawPerTile(EditorApp app, Tileset tileset, TilemapEditSession session,
            float maxWidth, float maxHeight)
        {
            var atlas = ResolveThumbAtlas(app, tileset);
            if (atlas == null || _thumbGids.Length == 0)
            {
                ImGuiNET.ImGui.TextDisabled("无可用瓦片");
                return;
            }
            EnsureRegistered(app, atlas);

            int columns = Math.Max(1, _thumbColumns);
            int cell = ThumbCellSize;
            float scale = ComputeScale(atlas.Width, atlas.Height, maxWidth, maxHeight, maxUp: 1.75f);

            ImGuiNET.ImGui.Image(_texId, new NumVec2(atlas.Width * scale, atlas.Height * scale));
            var min = ImGuiNET.ImGui.GetItemRectMin();
            bool hovered = ImGuiNET.ImGui.IsItemHovered();

            int hoverIndex = -1;
            if (hovered)
            {
                var mouse = ImGuiNET.ImGui.GetIO().MousePos;
                int col = (int)MathF.Floor((mouse.X - min.X) / (cell * scale));
                int row = (int)MathF.Floor((mouse.Y - min.Y) / (cell * scale));
                int index = row * columns + col;
                if (col >= 0 && row >= 0 && col < columns && index >= 0 && index < _thumbGids.Length)
                {
                    hoverIndex = index;
                    if (ImGuiNET.ImGui.IsMouseClicked(ImGuiMouseButton.Left))
                        session.BrushGid = _thumbGids[index];
                }
            }

            var dl = ImGuiNET.ImGui.GetWindowDrawList();
            // 每格标注**真实 GID**（稀疏数据下用户一眼就能看出"没有 3"）
            bool labelVisible = cell * scale >= 20f;
            for (int i = 0; i < _thumbGids.Length; i++)
            {
                int col = i % columns, row = i / columns;
                float x = min.X + col * cell * scale, y = min.Y + row * cell * scale;
                if (labelVisible)
                {
                    string label = _thumbGids[i].ToString();
                    var tp = new NumVec2(x + 2f, y + 1f);
                    dl.AddText(new NumVec2(tp.X + 1f, tp.Y + 1f), 0xC0000000u, label);   // 阴影
                    dl.AddText(tp, 0xFFFFFFFFu, label);
                }
            }
            if (hoverIndex >= 0)
            {
                int col = hoverIndex % columns, row = hoverIndex / columns;
                DrawCellFrame(dl, min, scale, col * cell, row * cell, cell, cell, 0xFF40E0FFu);
            }
            int selIndex = Array.IndexOf(_thumbGids, session.BrushGid);
            if (selIndex >= 0)
            {
                int col = selIndex % columns, row = selIndex / columns;
                DrawCellFrame(dl, min, scale, col * cell, row * cell, cell, cell, 0xFF40FF40u);
                ImGuiNET.ImGui.TextDisabled($"当前笔刷：GID {session.BrushGid}"
                    + (hoverIndex >= 0 ? $"　悬停：GID {_thumbGids[hoverIndex]}" : string.Empty));
            }
            ImGuiNET.ImGui.TextDisabled($"Per-Tile：{_thumbGids.Length} 个瓦片　GID "
                + string.Join(",", _thumbGids.Length <= 16 ? _thumbGids : _thumbGids[..16])
                + (_thumbGids.Length > 16 ? "…" : string.Empty)
                + (_thumbMissing > 0 ? $"　（{_thumbMissing} 个贴图缺失，已留空）" : string.Empty));
        }

        // ==================== 公共小工具 ====================

        private static float ComputeScale(int width, int height, float maxWidth, float maxHeight, float maxUp)
        {
            if (width <= 0 || height <= 0) return 1f;
            float fit = Math.Min(maxWidth / width, maxHeight / height);
            return Math.Clamp(Math.Min(fit, maxUp), 0.25f, maxUp);
        }


        /// <summary>格选框每边内收的像素（贴边画会被裁一半）。</summary>
        public const float FrameInset = 1.5f;

        /// <summary>
        /// <b>格选框的屏幕矩形</b>（纯函数，供回归断言）。
        /// <para>
        /// 契约：<paramref name="originX"/>/<paramref name="originY"/> 与 <paramref name="w"/>/<paramref name="h"/> 都是
        /// <b>源像素</b>；<paramref name="scale"/> 是<b>每源像素对应的屏幕像素</b>。
        /// ★ 曾经把"格显示尺寸（cell*scale）"当 scale 传进来，导致框被放大到 cell 倍、几乎整张图 ⇒ 选中边框
        /// 看不到、淡染底色更是糊满整个调色板（两次用户反馈的根因）。
        /// </para>
        /// </summary>
        /// <returns>屏幕空间的左上/右下（已内收 <see cref="FrameInset"/>）。</returns>
        public static (float X0, float Y0, float X1, float Y1) CellFrameRect(
            float minX, float minY, float scale, float originX, float originY, int w, int h)
        {
            float x0 = minX + originX * scale + FrameInset;
            float y0 = minY + originY * scale + FrameInset;
            return (x0, y0, x0 + w * scale - FrameInset * 2f, y0 + h * scale - FrameInset * 2f);
        }
        /// <summary>在缩略图/图集上画一格选框：<paramref name="originX/Y"/> 与 <paramref name="w/h"/> 都用**源像素**。</summary>
        /// <param name="dl">ImGui 绘制列表。</param>
        /// <param name="min">图像左上角（屏幕坐标）。</param>
        /// <param name="scale">**每源像素对应的屏幕像素**（图集模式=图像缩放；Per-Tile 缩略图就是 scale，别再乘 cell）。</param>
        /// <param name="originX">格左上角 X（源像素）。</param>
        /// <param name="originY">格左上角 Y（源像素）。</param>
        /// <param name="w">格宽（源像素）。</param>
        /// <param name="h">格高（源像素）。</param>
        /// <param name="color">边框颜色。</param>
        private static void DrawCellFrame(ImDrawListPtr dl, NumVec2 min, float scale,
            float originX, float originY, int w, int h, uint color)
        {
            // ★ 边框向内收 1.5px：贴边画会被图像/子窗口裁掉一半（用户反馈"预留 1.5px 来绘制边框"），
            //   同时视觉上"框住这一格"而不是"压在格与格的缝上"。
            var r = CellFrameRect(min.X, min.Y, scale, originX, originY, w, h);
            var p0 = new NumVec2(r.X0, r.Y0);
            var p1 = new NumVec2(r.X1, r.Y1);
            // 选中/悬停：先淡染底色再描边（3px），保证在任何贴图上都看得见
            dl.AddRectFilled(p0, p1, (color & 0x00FFFFFFu) | 0x30000000u);
            dl.AddRect(p0, p1, color, 0f, ImDrawFlags.None, 3f);
        }

        private void EnsureRegistered(EditorApp app, Texture2D tex)
        {
            if (_texId != 0 && ReferenceEquals(_texSource, tex)) return;
            if (_texId != 0) app.ImGui?.UnregisterTexture(_texId);
            _texId = app.ImGui?.RegisterTexture(tex) ?? 0;
            _texSource = tex;
        }

        /// <summary>
        /// 解析 Per-Tile 缩略图图集：按 <see cref="Tileset.AvailableGids"/>（真实存在的 GID，可稀疏）
        /// 逐个取纹理、拼成一张图并缓存。缺贴图的格子留空（不再拿别的瓦片顶替）。
        /// </summary>
        private Texture2D? ResolveThumbAtlas(EditorApp app, Tileset tileset)
        {
            var gids = tileset.AvailableGids;
            int count = Math.Min(gids.Count, MaxThumbTiles);
            object key = (tileset, count, count > 0 ? gids[0] : 0, count > 0 ? gids[count - 1] : 0);
            if (_thumbAtlas != null && Equals(_thumbKey, key)) return _thumbAtlas;

            var gd = app.GraphicsDevice;
            if (gd == null || count <= 0) return null;

            int cols = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(count)));
            int rows = Math.Max(1, (count + cols - 1) / cols);
            var atlas = new Texture2D(gd, cols * ThumbCellSize, rows * ThumbCellSize);
            var pixels = new Color[atlas.Width * atlas.Height];
            int missing = 0;

            for (int i = 0; i < count; i++)
            {
                var src = tileset.GetTileTexture(gids[i]);   // 严格查找：不存在 ⇒ null（不回退）
                if (src == null) { missing++; continue; }
                Color[] srcPixels;
                try
                {
                    srcPixels = new Color[src.Width * src.Height];
                    src.GetData(srcPixels);
                }
                catch { missing++; continue; }

                int col = i % cols, row = i / cols;
                float fx = src.Width / (float)ThumbCellSize, fy = src.Height / (float)ThumbCellSize;
                for (int dy = 0; dy < ThumbCellSize; dy++)
                {
                    int sy = Math.Clamp((int)(dy * fy), 0, src.Height - 1);
                    for (int dx = 0; dx < ThumbCellSize; dx++)
                    {
                        int sx = Math.Clamp((int)(dx * fx), 0, src.Width - 1);
                        pixels[(row * ThumbCellSize + dy) * atlas.Width + col * ThumbCellSize + dx]
                            = srcPixels[sy * src.Width + sx];
                    }
                }
            }
            atlas.SetData(pixels);
            try { _thumbAtlas?.Dispose(); } catch { /* 忽略 */ }
            _thumbAtlas = atlas;
            _thumbKey = key;
            _thumbColumns = cols;
            _thumbGids = new int[count];
            Array.Copy(gids is int[] arr ? arr : System.Linq.Enumerable.ToArray(gids), _thumbGids, count);
            _thumbMissing = missing;
            return atlas;
        }
    }
}
