using System;
using System.Collections.Generic;
using System.Linq;
using StoneEngine.Tilemap;
using StoneEngine.Tilemap.Chunking;
using ImGuiNET;
using NumVec2 = System.Numerics.Vector2;

namespace StoneEngine.Editor.Tilemap
{
    /// <summary>
    /// <b>「瓦片地图」面板</b>：<b>只做"改瓦片网格数据 + 保存编辑产物"</b>。
    /// <para>
    /// ★ 职责分界（用户明确要求：面板曾经"什么东西都往里塞"）：
    /// <list type="bullet">
    /// <item><b>本面板</b>＝ 绘制工具（画笔/擦除/矩形/直线/油漆桶/吸管）与笔刷设置、<b>当前编辑层选择</b>、
    ///   瓦片集调色板（点选要画的 GID）、未保存状态、以及<b>保存到资产 / 另存为 / 放弃改动 / 定位 / 退出模式</b>；</item>
    /// <item><b>TileMap 节点的检查器区块</b>（<see cref="TileMapInspectorSection"/>）＝ 地图信息、图层增删与属性
    ///   （不透明度/掩码/偏移/改名）、瓦片集列表与「添加瓦片集」、流式分块「重载为常驻」、「新建地图」替换数据。</item>
    /// </list>
    /// 两边共用同一份实况数据与同一个"当前层"解析入口
    /// （<see cref="TileMapInspectorSection.ResolveActiveLayerIndex"/> →
    /// <see cref="EditorApp.GetActiveTileLayer"/>：按节点记忆、编辑中则以会话为准）。
    /// </para>
    /// </summary>
    public sealed class TilemapPanel
    {
        private const string WindowTitle = "瓦片地图";

        private readonly TilemapPalette _palette = new();
        private int _tilesetIndex;
        private string _actionMessage = string.Empty;

        /// <summary>关闭面板时的清理（ImGui 纹理注册 + 自建纹理）。</summary>
        /// <param name="app">编辑器应用。</param>
        public void Close(EditorApp app) => _palette.Dispose(app);

        /// <summary>绘制面板（由 <c>EditorUi.Draw</c> 每帧调用；非瓦片模式直接返回）。</summary>
        /// <param name="app">编辑器应用。</param>
        public void Draw(EditorApp app)
        {
            var session = app.TileEdit;
            if (session == null) return;

            var (map, _) = app.ResolveEditableMap(session.NodeGuid);
            if (map == null)
            {
                // 节点被删/场景重载后消失 ⇒ 自动退出模式（不留悬空会话）
                app.ExitTileEditMode();
                return;
            }

            // 允许停靠；自检期强制位置/尺寸并置顶（否则被同区域浮窗盖住，截帧拍不到）
            var flags = ImGuiWindowFlags.None;
            if (app.IsSelfCheck)
            {
                ImGuiNET.ImGui.SetNextWindowDockID(0, ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowPos(new NumVec2(8f, 40f), ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowSize(new NumVec2(336f, 460f), ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowFocus();
            }
            else
            {
                ImGuiNET.ImGui.SetNextWindowSize(new NumVec2(380f, 520f), ImGuiCond.FirstUseEver);
                ImGuiNET.ImGui.SetNextWindowSizeConstraints(new NumVec2(240f, 200f),
                    new NumVec2(float.MaxValue, float.MaxValue));
            }

            bool open = true;
            if (!ImGuiNET.ImGui.Begin(WindowTitle, ref open, flags))
            {
                ImGuiNET.ImGui.End();
                if (!open) app.ExitTileEditMode();
                return;
            }
            try
            {
                if (ImGuiNET.ImGui.BeginChild("##tilemap_body", NumVec2.Zero, ImGuiChildFlags.None))
                {
                    var live = app.FindLiveNode(session.NodeGuid);
                    bool canPaint = TilemapAssetWriter.CanPaint(map, out string paintBlocked);
                    bool streaming = map.Chunking.Enabled && map.Chunking.Mode == ChunkingMode.Streaming;

                    ImGuiNET.ImGui.TextDisabled($"{live?.Name ?? "(节点已丢失)"}　"
                        + (map.Data == null
                            ? "尚未绑定地图数据"
                            : $"{map.Data.Width}×{map.Data.Height} 格 / {map.Data.TileWidth}×{map.Data.TileHeight}px")
                        + $"　未保存 {session.DirtyCellCount} 格");
                    if (!string.IsNullOrEmpty(app.TileEditMessage))
                        ImGuiNET.ImGui.TextColored(WarnColor, app.TileEditMessage);
                    if (streaming) ImGuiNET.ImGui.TextColored(ErrorColor, "！流式分块：不可编辑");
                    if (!string.IsNullOrEmpty(session.LastError))
                        ImGuiNET.ImGui.TextUnformatted("！" + session.LastError);
                    if (!string.IsNullOrEmpty(_actionMessage))
                        ImGuiNET.ImGui.TextWrapped(_actionMessage);

                    if (map.Data == null)
                    {
                        // ★ 空节点不能只剩一排禁用控件：给出唯一主操作（从零开图）
                        ImGuiNET.ImGui.SeparatorText("从零开始");
                        if (ImGuiNET.ImGui.Button("新建空白地图…", new NumVec2(-1f, 0f)))
                            TileMapCreateDialog.RequestNew(app, session.NodeGuid);
                        ImGuiNET.ImGui.TextWrapped(
                            "创建后可直接在这里选瓦片集、绘制并保存；也可以从检查器「地图数据」绑定已有 .setmx。");
                    }
                    else
                    {
                        // ★ 注意：这里**不能** return —— 会跳过 BeginChild/EndChild 的配对（ImGui 铁律）
                        DrawTools(app, session, canPaint);
                        DrawLayerPicker(app, map, session, canPaint);
                        DrawPalette(app, map, session, canPaint);
                        DrawActions(app, map, session, canPaint);
                    }
                }
                ImGuiNET.ImGui.EndChild();
            }
            finally
            {
                ImGuiNET.ImGui.End();
                if (!open) app.ExitTileEditMode();
            }
        }

        // ==================== 排版小工具 ====================

        private static readonly System.Numerics.Vector4 WarnColor = new(0.95f, 0.75f, 0.4f, 1f);
        private static readonly System.Numerics.Vector4 ErrorColor = new(1f, 0.55f, 0.45f, 1f);

        private static void Label(string text) => ImGuiNET.ImGui.TextDisabled(text);

        private static void EqualButtons(IReadOnlyList<string> labels, Action<int> onClick, int perRow = 3,
            float minWidth = 56f)
        {
            if (labels.Count == 0) return;
            float avail = ImGuiNET.ImGui.GetContentRegionAvail().X;
            float width = Math.Max(minWidth, (avail - (perRow - 1) * 6f) / perRow);
            for (int i = 0; i < labels.Count; i++)
            {
                if (i % perRow != 0) ImGuiNET.ImGui.SameLine(0f, 6f);
                if (ImGuiNET.ImGui.Button(labels[i], new NumVec2(width, 0f))) onClick(i);
            }
        }

        private static void EqualToggleButtons(IReadOnlyList<(string Label, bool Active, string Tip)> items,
            Action<int> onClick, int perRow = 3)
        {
            float avail = ImGuiNET.ImGui.GetContentRegionAvail().X;
            float width = Math.Max(56f, (avail - (perRow - 1) * 6f) / perRow);
            for (int i = 0; i < items.Count; i++)
            {
                if (i % perRow != 0) ImGuiNET.ImGui.SameLine(0f, 6f);
                if (items[i].Active)
                    ImGuiNET.ImGui.PushStyleColor(ImGuiCol.Button, new System.Numerics.Vector4(0.27f, 0.5f, 0.82f, 0.9f));
                if (ImGuiNET.ImGui.Button(items[i].Label, new NumVec2(width, 0f))) onClick(i);
                if (items[i].Active) ImGuiNET.ImGui.PopStyleColor();
                if (ImGuiNET.ImGui.IsItemHovered()) ImGuiNET.ImGui.SetTooltip(items[i].Tip);
            }
        }

        // ==================== 工具（改瓦片数据）====================

        private void DrawTools(EditorApp app, TilemapEditSession session, bool canPaint)
        {
            ImGuiNET.ImGui.SeparatorText("工具");
            ImGuiNET.ImGui.BeginDisabled(!canPaint);

            // 工具是"多选一" ⇒ 用下拉（用户反馈：一排按钮太多太乱）；括号里是快捷键
            var toolOrder = new[]
            {
                TilePaintTool.Brush, TilePaintTool.Eraser, TilePaintTool.Rectangle,
                TilePaintTool.Line, TilePaintTool.Fill, TilePaintTool.Eyedropper,
            };
            var toolNames = new[] { "画笔 (1)", "擦除 (2)", "矩形 (3)", "直线 (4)", "油漆桶 (5)", "吸管 (6)" };
            Label("工具");
            int toolIndex = Math.Max(0, Array.IndexOf(toolOrder, session.Tool));
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.Combo("##paint_tool", ref toolIndex, toolNames, toolNames.Length))
                session.Tool = toolOrder[toolIndex];
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("左键=当前工具；右键=连续擦除；Alt+左键=临时吸管；Esc=退出模式");

            Label("笔刷半径");
            int radius = session.BrushRadius;
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.SliderInt("##brush_radius", ref radius, 0, TilemapPaintMath.MaxBrushRadius))
                session.BrushRadius = radius;

            Label("笔刷形状");
            int shape = session.BrushShape == TileBrushShape.Circle ? 0 : 1;
            var shapes = new[] { "圆形", "方形" };
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.Combo("##brush_shape", ref shape, shapes, shapes.Length))
                session.BrushShape = shape == 0 ? TileBrushShape.Circle : TileBrushShape.Square;

            Label("笔刷 GID");
            int gid = session.BrushGid;
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.InputInt("##brush_gid", ref gid)) session.BrushGid = Math.Max(0, gid);

            bool showTileGrid = app.Flags.ShowTileGrid;
            if (ImGuiNET.ImGui.Checkbox("显示瓦片网格", ref showTileGrid))
                app.Flags.ShowTileGrid = showTileGrid;
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("瓦片格参考线");
            ImGuiNET.ImGui.EndDisabled();
        }

        // ==================== 当前编辑层（只选，不改属性）====================

        private void DrawLayerPicker(EditorApp app, TileMap map, TilemapEditSession session, bool canPaint)
        {
            if (map.Data == null) return;
            ImGuiNET.ImGui.SeparatorText("图层");
            ImGuiNET.ImGui.BeginDisabled(!canPaint);
            // ★ 统一走"按地图节点解析"（GetActiveTileLayer）：面板这里虽是编辑中的地图（两口径等价），
            //   但同一概念只留一个入口，免得日后又出现"哪边读了会话、哪边读了记忆"的漂移。
            int active = StoneEngine.Editor.Tilemap.TileMapInspectorSection.ResolveActiveLayerIndex(app, map);
            var labels = map.Layers.Select(l => $"{l.Data.Name}{MaskTag(l.Mask)}{TilesetTag(l.Data.TilesetName)}").ToArray();
            Label("当前编辑层");
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (labels.Length > 0 && ImGuiNET.ImGui.Combo("##active_layer", ref active, labels, labels.Length))
                app.SetActiveTileLayer(map, active);
            if (map.Layers.Count > 0 && !TilemapPaintMath.LayerIsVisibleByMask(map.Layers[active].Mask))
                ImGuiNET.ImGui.TextColored(WarnColor, "！该层无 Render 掩码");
            ImGuiNET.ImGui.EndDisabled();
        }

        private static string MaskTag(TileLayerMask mask)
        {
            string tag = string.Empty;
            if ((mask & TileLayerMask.Render) != 0) tag += " R";
            if ((mask & TileLayerMask.Collision) != 0) tag += " C";
            if ((mask & TileLayerMask.Shadow) != 0) tag += " S";
            if ((mask & TileLayerMask.Event) != 0) tag += " E";
            return string.IsNullOrEmpty(tag) ? "（无掩码）" : tag;
        }

        /// <summary>图层用哪个瓦片集（绑定名；未绑定显示"（未绑定）"）—— 让"这层画的是哪套瓦片"一眼可见。</summary>
        private static string TilesetTag(string? tilesetName)
            => "　" + (string.IsNullOrEmpty(tilesetName) ? "（未绑定）" : tilesetName!);

        // ==================== 瓦片集调色板（选要画的瓦片）====================

        private void DrawPalette(EditorApp app, TileMap map, TilemapEditSession session, bool canPaint)
        {
            if (map.Data == null) return;
            ImGuiNET.ImGui.SeparatorText("调色板");
            ImGuiNET.ImGui.BeginDisabled(!canPaint);
            int activeLayer = StoneEngine.Editor.Tilemap.TileMapInspectorSection.ResolveActiveLayerIndex(app, map);
            string boundName = map.Layers.Count > 0 ? (map.Layers[activeLayer].Data.TilesetName ?? string.Empty) : string.Empty;
            // ★ 只列当前图层绑定的瓦片集（多层各自一个瓦片集时，全摊出来会让两层的瓦片互相"污染"）
            var tilesets = TilemapPalette.VisibleTilesetsForLayer(map.Tilesets, boundName);
            if (map.Tilesets.Count == 0)
            {
                // 无图集兜底：不显示"无瓦片集"就完事，给一排占位色块（GID 1..8）——
                // 画笔仍能写 GID，渲染器用同一张色表画单色块（否则画了完全没反馈）。
                if (ImGuiNET.ImGui.BeginChild("##palette_fallback", new NumVec2(0f, 220f), ImGuiChildFlags.Borders))
                {
                    _palette.Draw(app, map, null, session,
                        Math.Max(160f, ImGuiNET.ImGui.GetContentRegionAvail().X), 220f);
                }
                ImGuiNET.ImGui.EndChild();
            }
            else
            {
                if (string.IsNullOrEmpty(boundName))
                    ImGuiNET.ImGui.TextDisabled("当前层未绑定瓦片集，列出全部（检查器「瓦片集」可绑定）");
                else if (tilesets.Count == 0)
                    ImGuiNET.ImGui.TextColored(WarnColor, $"！绑定的瓦片集「{boundName}」不存在（列出全部）");
                if (tilesets.Count == 0) tilesets = map.Tilesets;   // 绑定名失效 ⇒ 退回全部，别让调色板空着
                _tilesetIndex = Math.Clamp(_tilesetIndex, 0, tilesets.Count - 1);
                if (tilesets.Count > 1)
                {
                    // 多瓦片集：一行 chips，**选中的那个画高亮边框**（边框向内收 1.5px，贴边不会被裁）
                    for (int i = 0; i < tilesets.Count; i++)
                    {
                        if (i > 0) ImGuiNET.ImGui.SameLine(0f, 4f);
                        ImGuiNET.ImGui.PushID($"ts_chip_{i}");
                        bool active = i == _tilesetIndex;
                        if (ImGuiNET.ImGui.Button(tilesets[i].Data.Name, new NumVec2(0f, 0f))) _tilesetIndex = i;
                        if (active)
                        {
                            var p0 = ImGuiNET.ImGui.GetItemRectMin();
                            var p1 = ImGuiNET.ImGui.GetItemRectMax();
                            ImGuiNET.ImGui.GetWindowDrawList().AddRect(
                                new NumVec2(p0.X + 1.5f, p0.Y + 1.5f), new NumVec2(p1.X - 1.5f, p1.Y - 1.5f),
                                0xFF40C0FFu, 0f, ImGuiNET.ImDrawFlags.None, 2f);
                        }
                        ImGuiNET.ImGui.PopID();
                    }
                }
                if (ImGuiNET.ImGui.BeginChild("##palette", new NumVec2(0f, 190f), ImGuiChildFlags.Borders))
                {
                    _palette.Draw(app, map, tilesets[_tilesetIndex], session,
                        Math.Max(160f, ImGuiNET.ImGui.GetContentRegionAvail().X), 180f);
                }
                ImGuiNET.ImGui.EndChild();
            }
            ImGuiNET.ImGui.EndDisabled();
        }

        // ==================== 动作（保存编辑产物）====================

        private void DrawActions(EditorApp app, TileMap map, TilemapEditSession session, bool canPaint)
        {
            ImGuiNET.ImGui.SeparatorText("保存");

            bool canSave = TilemapAssetWriter.CanSaveToAsset(map, map.MapAssetName, out string saveBlocked);
            ImGuiNET.ImGui.BeginDisabled(!canSave);
            if (ImGuiNET.ImGui.Button("保存", new NumVec2(-1f, 0f)))
                _actionMessage = app.SaveTileEditsToAsset() ?? "已保存";
            ImGuiNET.ImGui.EndDisabled();
            if (!canSave && ImGuiNET.ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGuiNET.ImGui.SetTooltip(saveBlocked);

            ImGuiNET.ImGui.BeginDisabled(!canPaint);
            // 另存为：系统对话框选路径；**不**绑定到本节点（意图是备份 / 给另一个节点用）
            if (ImGuiNET.ImGui.Button("另存为…", new NumVec2(-1f, 0f)))
                _actionMessage = DoSaveAs(app, map) ?? "已另存为";
            ImGuiNET.ImGui.EndDisabled();

            // 取消 = 放弃改动（从资产重载）+ 退出编辑模式（与面板右上角 × 同义）
            if (ImGuiNET.ImGui.Button("取消", new NumVec2(-1f, 0f)))
            {
                app.DiscardTileEdits();
                app.ExitTileEditMode();
                return;
            }


        }

        /// <summary>另存为：系统对话框选路径写出当前地图（不绑定到节点）。</summary>
        private string? DoSaveAs(EditorApp app, TileMap map)
        {
            string? dir = app.Project?.ContentDir;
            using var dlg = new System.Windows.Forms.SaveFileDialog
            {
                Title = "另存为瓦片地图",
                Filter = "瓦片地图 (*.setmx)|*.setmx",
                DefaultExt = "setmx",
                FileName = System.IO.Path.GetFileName((map.MapAssetName ?? "map") + ".setmx"),
                InitialDirectory = string.IsNullOrEmpty(dir) || !System.IO.Directory.Exists(dir)
                    ? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) : dir,
            };
            if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return null;
            string? err = TilemapAssetWriter.SaveToAsset(map, dlg.FileName);
            if (err != null) return err;
            app.RefreshCatalog();   // 新文件进资产目录（可被别的 TileMap 节点选到）
            return null;
        }
    }
}
