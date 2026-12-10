using System;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework.Graphics;
using StoneEngine.Animation;   // SepaAtlas / SepaAtlasRegion（.sepa 图集元数据）
using StoneEngine.Editor.UI;
using StoneEngine.Nodes;
using StoneEngine.Tilemap;
using StoneEngine.Tilemap.Chunking;
using ImGuiNET;
using NumVec2 = System.Numerics.Vector2;

namespace StoneEngine.Editor.Tilemap
{
    /// <summary>
    /// <b>TileMap 节点的专属检查器区块</b>：地图信息 / 图层列表与属性 / 瓦片集 / 替换地图数据。
    /// <para>
    /// ★ 与「瓦片地图」编辑面板的**职责分界**（用户明确要求）：
    /// <list type="bullet">
    /// <item><b>本区块（检查器）</b>＝ 属性与数据定义的编辑：图层增删/改名/掩码/不透明度/偏移、
    ///   瓦片集列表与「添加瓦片集」、地图信息（尺寸/朝向/居中/分块）、「新建地图」替换数据、「重载为常驻」；</item>
    /// <item><b>瓦片地图面板</b>＝ 只做"改瓦片网格数据 + 保存产物"：工具/笔刷、图层<b>选择</b>、瓦片集调色板（点选 GID）、
    ///   保存到资产 / 另存为 / 放弃改动 / 退出模式。</item>
    /// </list>
    /// 早期版本把这些全塞进面板 ⇒ 又乱又长，故拆开。
    /// </para>
    /// </summary>
    public sealed class TileMapInspectorSection : INodeInspectorSection
    {
        /// <inheritdoc/>
        public string Title => "瓦片地图";

        private string _renameBuffer = string.Empty;
        private int _renameLayerIndex = -1;
        private string _actionMessage = string.Empty;
        /// <summary>本次会话里「添加瓦片集」刚加进来的瓦片集名（新增图层的默认绑定用它）。</summary>
        private string _lastAddedTilesetName = string.Empty;
        private static readonly System.Numerics.Vector4 LabelWhite = new(0.92f, 0.92f, 0.92f, 1f);   // 属性名=白（只读值用 TextDisabled = 灰）
        private int _sizeW, _sizeH, _sizeTw, _sizeTh;   // 地图尺寸编辑缓冲（首次展开时同步当前值）

        /// <inheritdoc/>
        public bool Supports(Node node) => node is TileMap;

        /// <inheritdoc/>
        public void Draw(EditorApp app, Node node)
        {
            if (node is not TileMap map) return;
            var data = map.Data;
            if (data == null)
            {
                // ★ 空节点的唯一主操作：从零开一张图。旧版这里只有一行"未绑定地图数据" ⇒ 用户只能去
                //   「地图数据」下拉里挑一个已存在的 .setmx（外部导入），编辑器内没有新建入口。
                ImGuiNET.ImGui.TextDisabled("该节点还没有地图数据。");
                if (ImGuiNET.ImGui.Button("新建空白地图…", new NumVec2(-1f, 0f)))
                    TileMapCreateDialog.RequestNew(app, map.Guid);
                ImGuiNET.ImGui.TextWrapped("也可以从「节点属性」的「地图数据」下拉绑定已有的 .setmx（外部导入）。");
            }
            else
            {
                DrawMapInfo(app, map);
            }

            DrawLayers(app, map);
            DrawTilesets(app, map);
            DrawResizeMap(map);
            DrawReplaceMap(app, map);

            if (!string.IsNullOrEmpty(_actionMessage))
                ImGuiNET.ImGui.TextWrapped(_actionMessage);
        }

        // ==================== 地图信息 ====================

        private void DrawMapInfo(EditorApp app, TileMap map)
        {
            var d = map.Data!;
            Label("朝向");
            if (DrawOrientationCombo("##insp_orientation", map))
            {
                // ★ 朝向改变 = 排布数学变了（格数据的 GID 不动）：必须重算居中/缓存并广播 DataChanged，
                //   否则渲染器与碰撞产物还按旧朝向摆。落盘同掩码/绑定一样立即写回。
                PersistLayerData(app, map);
                _actionMessage = d.Orientation == TileMapOrientation.Orthogonal
                    ? null
                    : $"已切到 {d.Orientation}：格坐标含义不变，落点按 {(d.Orientation == TileMapOrientation.Isometric ? "菱形（tw×th 内接，锚点=上顶点）" : "错位砖格（行步进 th/2、奇数行右移 tw/2）")} 重排";
            }
            if (TilemapPaintMath.PaintingShiftsMap(d.CenterReference, d.CenterScope))
                ImGuiNET.ImGui.TextColored(WarnColor, "！整图居中：绘制会移动整张地图");
            if (map.Chunking.Enabled && map.Chunking.Mode == ChunkingMode.Streaming)
            {
                ImGuiNET.ImGui.TextColored(ErrorColor, "！流式分块：不可编辑");
                if (ImGuiNET.ImGui.Button("重载为常驻（可编辑）", new NumVec2(-1f, 0f)))
                    _actionMessage = app.ReloadTileMapAsResident(map) ?? "已重载为常驻分块";
            }
        }

        /// <summary>
        /// <b>朝向下拉</b>（正交 / 等距 / 错位）。走 <see cref="TileMap.SetOrientation"/>（重算居中 + 广播变更）。
        /// </summary>
        private static bool DrawOrientationCombo(string id, TileMap map)
        {
            var options = new[]
            {
                TileMapOrientation.Orthogonal,
                TileMapOrientation.Isometric,
                TileMapOrientation.Staggered,
            };
            var labels = new[] { "正交", "等距", "错位" };
            int current = Math.Max(0, Array.IndexOf(options, map.Data!.Orientation));
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (!ImGuiNET.ImGui.Combo(id, ref current, labels, labels.Length)) return false;
            return map.SetOrientation(options[current]);
        }

        // ==================== 图层 ====================

        /// <summary>
        /// <b>该地图节点的"当前层"下标</b>（检查器本区块的唯一解析入口；已夹取到合法范围）。
        /// <para>
        /// ★ 必须走 <see cref="EditorApp.GetActiveTileLayer(TileMap)"/>（按节点记忆 + 会话优先），
        /// <b>不能</b>用 <see cref="EditorApp.ActiveTileLayerIndex"/>：后者只表示"正在编辑的会话的层"，
        /// 没有编辑会话时恒 0 ⇒ 检查器下拉写完下一帧读回 0（"点了没反应/弹回第 0 层"，
        /// 2026-10-16 用户报障；同时令 不透明度/掩码/瓦片集/层名 永远只作用于第 0 层）。
        /// </para>
        /// </summary>
        /// <param name="app">编辑器应用。</param>
        /// <param name="map">实况地图。</param>
        public static int ResolveActiveLayerIndex(EditorApp app, TileMap map)
            => Math.Clamp(app.GetActiveTileLayer(map), 0, Math.Max(0, (map.Layers.Count) - 1));

        private void DrawLayers(EditorApp app, TileMap map)
        {
            if (map.Data == null) return;

            // 当前编辑层：下拉 + 「编辑」（进入该节点的瓦片编辑模式）—— 不再每行放一个按钮占版面
            int editing = ResolveActiveLayerIndex(app, map);
            var layerNames = map.Layers.Select(l => l.Data.Name ?? "层").ToArray();
            if (layerNames.Length > 0)
            {
                float editBtnW = 56f;
                ImGuiNET.ImGui.SetNextItemWidth(Math.Max(80f, ImGuiNET.ImGui.GetContentRegionAvail().X - editBtnW - 6f));
                if (ImGuiNET.ImGui.Combo("##insp_edit_layer", ref editing, layerNames, layerNames.Length))
                    app.SetActiveTileLayer(map, editing);
                ImGuiNET.ImGui.SameLine(0f, 6f);
                bool inMode = app.TileEditNodeGuid == map.Guid;
                if (ImGuiNET.ImGui.Button(inMode ? "结束" : "编辑", new NumVec2(editBtnW, 0f)))
                {
                    if (inMode) app.ExitTileEditMode();
                    else app.EnterTileEditMode(map.Guid, out _);
                }
            }

            for (int i = 0; i < map.Layers.Count; i++)
            {
                var layer = map.Layers[i];
                ImGuiNET.ImGui.PushID($"insp_layer_{i}");
                bool visible = layer.Data.Visible;
                if (ImGuiNET.ImGui.Checkbox("##vis", ref visible)) { layer.Data.Visible = visible; PersistLayerData(app, map); }
                if (ImGuiNET.ImGui.IsItemHovered()) ImGuiNET.ImGui.SetTooltip("图层可见性（仅影响渲染）");
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextUnformatted($"{layer.Data.Name}　{LayerMaskTag(layer.Mask)}　"
                    + (string.IsNullOrEmpty(layer.Data.TilesetName) ? UnboundTilesetLabel : layer.Data.TilesetName));
                ImGuiNET.ImGui.PopID();
            }

            var activeMask = map.Layers.Count > 0
                ? map.Layers[ResolveActiveLayerIndex(app, map)]
                : null;
            // 图层属性统一改"当前编辑层"（与编辑面板选中的层一致，避免"改的这层不是画的那层"）
            if (activeMask == null) return;
            ImGuiNET.ImGui.TextDisabled(activeMask.Data.Name);

            Label("不透明度");
            float opacity = activeMask.Data.Opacity;
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.SliderFloat("##insp_opacity", ref opacity, 0f, 1f, "%.2f"))
            {
                activeMask.Data.Opacity = opacity;
                PersistLayerData(app, map);
            }

            Label("掩码");
            if (DrawMaskFlagsCombo("##insp_mask", activeMask)) PersistLayerData(app, map);

            Label("瓦片集");
            if (DrawTilesetCombo("##insp_layer_tileset", map, activeMask))
            {
                // ★ 绑定是"存在资产里、Play 从磁盘重建"的字段 ⇒ 改完必须立即落盘
                PersistLayerData(app, map);
            }
            if (ImGuiNET.ImGui.IsItemHovered())
                ImGuiNET.ImGui.SetTooltip("本图层用哪个瓦片集来解释 GID。（未绑定）= 按 GID 全局查找（多层 GID 相同会错配）");

            Label("层偏移（世界像素）");
            float half = Math.Max(60f, (ImGuiNET.ImGui.GetContentRegionAvail().X - 6f) * 0.5f);
            float ox = activeMask.Data.OffsetX, oy = activeMask.Data.OffsetY;
            ImGuiNET.ImGui.SetNextItemWidth(half);
            if (ImGuiNET.ImGui.DragFloat("##insp_ox", ref ox, 1f, 0f, 0f, "X %.0f")) { activeMask.Data.OffsetX = ox; PersistLayerData(app, map); }
            ImGuiNET.ImGui.SameLine(0f, 6f);
            ImGuiNET.ImGui.SetNextItemWidth(half);
            if (ImGuiNET.ImGui.DragFloat("##insp_oy", ref oy, 1f, 0f, 0f, "Y %.0f")) { activeMask.Data.OffsetY = oy; PersistLayerData(app, map); }

            int activeIdx = ResolveActiveLayerIndex(app, map);
            if (_renameLayerIndex != activeIdx)
            {
                _renameLayerIndex = activeIdx;
                _renameBuffer = activeMask.Data.Name ?? string.Empty;
            }
            Label("层名");
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.InputText("##insp_layer_name", ref _renameBuffer, 64))
            {
                activeMask.Data.Name = _renameBuffer;
                PersistLayerData(app, map);
            }

            EqualButtons(new[] { "新增层", "删除层", "上移", "下移" }, i =>
            {
                switch (i)
                {
                    case 0:
                        try
                        {
                            map.AddLayer(new TileLayerData
                            {
                                Name = $"图层{map.Layers.Count + 1}",
                                Width = map.Data!.Width,
                                Height = map.Data.Height,
                                Data = new int[map.Data.Width * map.Data.Height],
                                Mask = TileLayerMask.Render,
                                // 新层默认沿用"刚添加的瓦片集"（没有则沿用当前编辑层的绑定）——
                                // 否则新层永远未绑定，多层 GID 相同就又错配回去了
                                TilesetName = TilemapAssetWriter.NextLayerTilesetName(
                                    _lastAddedTilesetName, activeMask.Data.TilesetName),
                            });
                            app.SetActiveTileLayer(map, map.Layers.Count - 1);
                            PersistLayerData(app, map);
                        }
                        catch (Exception ex) { _actionMessage = $"新增层失败：{ex.Message}"; }
                        break;
                    case 1:
                        if (map.Layers.Count <= 1) { _actionMessage = "至少要保留一个图层"; break; }
                        if (map.RemoveLayer(activeIdx)) { app.SetActiveTileLayer(map, Math.Max(0, activeIdx - 1)); PersistLayerData(app, map); }
                        break;
                    case 2:
                        if (activeIdx > 0 && map.MoveLayer(activeIdx, activeIdx - 1))
                            app.SetActiveTileLayer(map, activeIdx - 1);
                            PersistLayerData(app, map);
                        break;
                    case 3:
                        if (activeIdx < map.Layers.Count - 1 && map.MoveLayer(activeIdx, activeIdx + 1))
                            app.SetActiveTileLayer(map, activeIdx + 1);
                            PersistLayerData(app, map);
                        break;
                }
            }, perRow: 4);
        }

        /// <summary>
        /// <b>图层 → 瓦片集绑定下拉</b>：选项 = 地图内全部瓦片集 +「（未绑定）」。
        /// <para>
        /// 为什么需要它：多层各自一个瓦片集时（WinForms 导出：每层一套，FirstGid 都是 1），
        /// "GID → 瓦片集"是<b>多义</b>的，“同上”的全局查找必然错配（Ground 的 1/2 被画成 Surface 的树/叶）。
        /// 绑定写的是<b>瓦片集名</b>（稳定可读），不是索引。
        /// </para>
        /// </summary>
        /// <param name="id">ImGui 控件 id。</param>
        /// <param name="map">实况地图。</param>
        /// <param name="layer">要改的图层。</param>
        /// <returns>绑定发生变化返回 true（调用方负责落盘）。</returns>
        private static bool DrawTilesetCombo(string id, TileMap map, TileLayer layer)
        {
            var tilesets = map.Tilesets;
            var names = new string[tilesets.Count + 1];
            names[0] = UnboundTilesetLabel;
            for (int i = 0; i < tilesets.Count; i++) names[i + 1] = tilesets[i].Data.Name ?? string.Empty;

            string current = layer.Data.TilesetName ?? string.Empty;
            int selected = 0;
            for (int i = 1; i < names.Length; i++)
            {
                if (string.Equals(names[i], current, StringComparison.Ordinal)) { selected = i; break; }
            }
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (!ImGuiNET.ImGui.BeginCombo(id, names[selected])) return false;
            bool changed = false;
            for (int i = 0; i < names.Length; i++)
            {
                if (!ImGuiNET.ImGui.Selectable(names[i], i == selected)) continue;
                layer.Data.TilesetName = i == 0 ? string.Empty : names[i];
                changed = true;
            }
            ImGuiNET.ImGui.EndCombo();
            return changed;
        }

        /// <summary>未绑定选项的显示文本（存储值为空串 = 走全局 GID 查找回退）。</summary>
        private const string UnboundTilesetLabel = "（未绑定）";

        private static string LayerMaskTag(TileLayerMask mask)
        {
            string tag = string.Empty;
            if ((mask & TileLayerMask.Render) != 0) tag += " R";
            if ((mask & TileLayerMask.Collision) != 0) tag += " C";
            if ((mask & TileLayerMask.Shadow) != 0) tag += " S";
            if ((mask & TileLayerMask.Event) != 0) tag += " E";
            return string.IsNullOrEmpty(tag) ? "（无掩码）" : tag;
        }

        // ==================== 瓦片集 ====================

        private void DrawTilesets(EditorApp app, TileMap map)
        {
            if (map.Data == null) return;
            // 碰撞体产物是运行期节点（不进层级面板）⇒ 这里给出数量，配合视口橙色轮廓调试。
            // ★ 必须用"全集口径"（AllArtifactCount，含分块产物）：分块是默认形态，
            //   旧的 Artifacts（仅稠密）在分块地图上恒为 0。
            if (map.GetComponent<StoneEngine.Tilemap.Functional.TileMapCollision2D>() is { } colliderComp)
                ImGuiNET.ImGui.TextDisabled($"碰撞体：{colliderComp.AllArtifactCount} 个");

            ImGuiNET.ImGui.SeparatorText($"瓦片集（{map.Tilesets.Count}）");
            if (map.Tilesets.Count == 0)
                ImGuiNET.ImGui.TextWrapped("无瓦片集（可先用占位色绘制；绑定 .sepa 后同一 GID 显示真实瓦片）");
            for (int i = 0; i < map.Tilesets.Count; i++)
            {
                var ts = map.Tilesets[i];
                var gids = ts.AvailableGids;
                string gidText = gids.Count == 0 ? "无瓦片"
                    : gids.Count <= 8 ? string.Join(",", gids)
                    : $"{gids[0]}~{gids[^1]}（{gids.Count} 个）";
                ImGuiNET.ImGui.TextDisabled($"· {ts.Data.Name}　GID {gidText}"
                    + $"　{(ts.IsPerTileMode ? "Per-Tile" : "图集")}");
                // 一键转换：瓦片集指向 .png 时提示并转成引擎推荐的 .sepa（元数据 + 纹理资产引用）
                string? imageUri = ts.Data.ImageUri;
                if (!string.IsNullOrEmpty(imageUri) && imageUri!.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                {
                    ImGuiNET.ImGui.SameLine();
                    ImGuiNET.ImGui.PushID($"sepa_conv_{i}");
                    if (ImGuiNET.ImGui.SmallButton("转为 .sepa"))
                        _actionMessage = ConvertTilesetToSepa(app, map, ts);
                    if (ImGuiNET.ImGui.IsItemHovered())
                        ImGuiNET.ImGui.SetTooltip("写出同名 .sepa（图集元数据）并把瓦片集的图集引用切到它；引擎推荐 .sepa");
                    ImGuiNET.ImGui.PopID();
                }
            }
            if (ImGuiNET.ImGui.CollapsingHeader("添加瓦片集…"))
                DrawAddTileset(app, map);
        }

        private string _atlasImageName = string.Empty;

        /// <summary>
        /// <b>添加瓦片集</b>：图集来源<b>只列 .sepa</b>（引擎推荐且唯一受支持）。
        /// <para>
        /// 为什么不让选 .png：用户无法从一堆纹理里分辨"哪张是图集"，极易误选；.sepa 明确声明了
        /// 纹理资产 + 区域表，语义唯一。瓦片切片<b>直接按 .sepa 的区域原始矩形</b>，
        /// 不读网格/间隔 ⇒ 这里也不需要再填瓦片尺寸/间隔/边距。
        /// </para>
        /// </summary>
        private void DrawAddTileset(EditorApp app, TileMap map)
        {
            var sepas = app.Catalog.Sepas;
            if (sepas.Count == 0)
            {
                ImGuiNET.ImGui.TextDisabled("工程里没有 .sepa 图集（用「图集合并」面板生成）");
                return;
            }
            int idx = Math.Max(0, sepas.ToList().FindIndex(t => t.Name == _atlasImageName));
            var names = sepas.Select(t => t.DisplayName).ToArray();
            Label("图集（.sepa）");
            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (ImGuiNET.ImGui.Combo("##insp_atlas_sepa", ref idx, names, names.Length))
                _atlasImageName = sepas[idx].Name;

            var entry = string.IsNullOrEmpty(_atlasImageName) ? null : app.Catalog.Find(_atlasImageName);
            int regionCount = 0, firstW = 0, firstH = 0, texW = 0, texH = 0;
            string? probeError = null;
            if (entry != null) ProbeSepa(app, entry, out regionCount, out firstW, out firstH, out texW, out texH, out probeError);
            if (probeError != null) ImGuiNET.ImGui.TextColored(ErrColor, probeError);
            else if (entry != null)
                ImGuiNET.ImGui.TextDisabled($"{regionCount} 个区域　首区域 {firstW}×{firstH}　纹理 {texW}×{texH}");

            ImGuiNET.ImGui.BeginDisabled(entry == null || regionCount <= 0);
            if (ImGuiNET.ImGui.Button("添加瓦片集", new NumVec2(-1f, 0f)))
            {
                string addedName = Path.GetFileNameWithoutExtension(entry!.DisplayName);
                string? addErr = DoAddTilesetFromSepa(app, map, entry, regionCount, firstW, firstH, texW, texH);
                // 记住"刚添加的瓦片集" ⇒ 之后「新增层」默认绑到它（否则新层永远未绑定）
                if (addErr == null) _lastAddedTilesetName = addedName;
                _actionMessage = addErr ?? $"已添加瓦片集（{regionCount} 个区域）";
            }
            ImGuiNET.ImGui.EndDisabled();
        }

        /// <summary>读 .sepa：区域数 / 首区域尺寸 / 它声明的纹理尺寸（用于信息展示与瓦片集字段）。</summary>
        private static void ProbeSepa(EditorApp app, Data.AssetCatalog.AssetEntry entry, out int regionCount,
            out int firstW, out int firstH, out int texW, out int texH, out string? error)
        {
            regionCount = 0; firstW = 0; firstH = 0; texW = 0; texH = 0; error = null;
            try
            {
                var rm = app.GetService<StoneEngine.Core.IResourceManager>();
                byte[]? raw = rm?.Load<byte[]>(entry.Name);
                if (raw == null) { error = "读取失败"; return; }
                var warnings = new List<string>();
                var sepa = SepaAtlas.LoadFromJson(System.Text.Encoding.UTF8.GetString(raw), warnings);
                if (sepa == null) { error = warnings.Count > 0 ? warnings[0] : "无法解析 .sepa"; return; }
                regionCount = sepa.Regions.Count;
                if (regionCount > 0) { firstW = sepa.Regions[0].Source.Width; firstH = sepa.Regions[0].Source.Height; }
                if (sepa.TextureSize is { } size) { texW = size.X; texH = size.Y; }
                else
                {
                    var tex = rm?.Load<Microsoft.Xna.Framework.Graphics.Texture2D>(sepa.TextureAsset);
                    if (tex != null) { texW = tex.Width; texH = tex.Height; }
                }
            }
            catch (Exception ex) { error = $"{ex.GetType().Name}：{ex.Message}"; }
        }

        /// <summary>按 .sepa 建瓦片集：<c>ImageUri</c> 指向 .sepa，瓦片数 = 区域数，切片走区域矩形。</summary>
        private static string? DoAddTilesetFromSepa(EditorApp app, TileMap map, Data.AssetCatalog.AssetEntry entry,
            int regionCount, int firstW, int firstH, int texW, int texH)
        {
            var data = new TilesetData
            {
                Name = System.IO.Path.GetFileNameWithoutExtension(entry.DisplayName),
                FirstGid = TilemapAssetWriter.NextFirstGid(map),
                TileWidth = firstW > 0 ? firstW : 16,
                TileHeight = firstH > 0 ? firstH : 16,
                Columns = 1,                     // 区域表模式下无意义（GetSourceRect 走区域矩形）
                TileCount = regionCount,
                ImageWidth = texW,
                ImageHeight = texH,
                ImageUri = TilemapAssetWriter.MakeRelativeImageUri(entry.Uri, map.Data?.BaseDirectory),
            };
            return TilemapAssetWriter.AddTileset(map, data, out string? err) ? null : err;
        }
        // ==================== 替换地图数据 ====================

        /// <summary>
        /// <b>改地图尺寸 / 单元格尺寸</b>（取代旧 UI 的"新建地图并替换"）：
        /// 就地改大小（保留范围内已画内容）⇒ 再在瓦片面板里「保存」覆盖当前文件即可。
        /// </summary>
        private void DrawResizeMap(TileMap map)
        {
            if (map.Data == null) return;
            if (!ImGuiNET.ImGui.CollapsingHeader("地图尺寸 / 单元格尺寸")) return;

            if (_sizeW <= 0)   // 首次展开时用当前值初始化
            {
                _sizeW = map.Data.Width; _sizeH = map.Data.Height;
                _sizeTw = map.Data.TileWidth; _sizeTh = map.Data.TileHeight;
            }
            Label("地图尺寸（格）");
            float half = Math.Max(50f, (ImGuiNET.ImGui.GetContentRegionAvail().X - 6f) * 0.5f);
            ImGuiNET.ImGui.SetNextItemWidth(half);
            ImGuiNET.ImGui.InputInt("##insp_size_w", ref _sizeW);
            ImGuiNET.ImGui.SameLine(0f, 6f);
            ImGuiNET.ImGui.SetNextItemWidth(half);
            ImGuiNET.ImGui.InputInt("##insp_size_h", ref _sizeH);
            Label("单元格尺寸（像素）");
            ImGuiNET.ImGui.SetNextItemWidth(half);
            ImGuiNET.ImGui.InputInt("##insp_size_tw", ref _sizeTw);
            ImGuiNET.ImGui.SameLine(0f, 6f);
            ImGuiNET.ImGui.SetNextItemWidth(half);
            ImGuiNET.ImGui.InputInt("##insp_size_th", ref _sizeTh);

            bool shrink = _sizeW < map.Data.Width || _sizeH < map.Data.Height;
            if (shrink)
                ImGuiNET.ImGui.TextColored(WarnColor, "！缩小时超出范围的瓦片会被裁掉（保存后不可恢复）");
            if (ImGuiNET.ImGui.Button("应用尺寸", new NumVec2(-1f, 0f)))
                _actionMessage = TilemapAssetWriter.ResizeMap(map, _sizeW, _sizeH, _sizeTw, _sizeTh);
            if (ImGuiNET.ImGui.Button("重新读取", new NumVec2(-1f, 0f)))
            {
                _sizeW = map.Data.Width; _sizeH = map.Data.Height;
                _sizeTw = map.Data.TileWidth; _sizeTh = map.Data.TileHeight;
            }
        }

        /// <summary>
        /// <b>重置为空白地图</b>（危险操作隔离区）：覆盖写回当前绑定的 <c>.setmx</c>。
        /// <para>
        /// 与「应用尺寸」的区别：尺寸只裁剪/扩展、内容保留；重置是<b>清空全部瓦片</b>。
        /// 因此单独折叠、按钮文案明确，并在对话框里要求勾选确认（文件级写盘，不走 Ctrl+Z）。
        /// </para>
        /// </summary>
        private static void DrawReplaceMap(EditorApp app, TileMap map)
        {
            if (map.Data == null || string.IsNullOrWhiteSpace(map.MapAssetName)) return;
            if (!ImGuiNET.ImGui.CollapsingHeader("重置为空白地图")) return;
            ImGuiNET.ImGui.TextWrapped(
                "用一张空白地图替换当前数据，并覆盖写回同一个 .setmx（原有瓦片不可恢复）。");
            if (ImGuiNET.ImGui.Button("重置为空白地图…", new NumVec2(-1f, 0f)))
                TileMapCreateDialog.RequestReplace(app, map.Guid);
        }

        /// <summary>
        /// <b>掩码（[Flags] 枚举）下拉复选框</b>：与检查器里其它 <c>[Flags]</c> 枚举属性同款 ——
        /// 按钮显示当前组合，点开是一列可勾选项（不再用一排复选框，用户反馈"非常难看"）。
        /// </summary>
        private static bool DrawMaskFlagsCombo(string id, TileLayer layer)
        {
            var flags = new (TileLayerMask Mask, string Label)[]
            {
                (TileLayerMask.Render, "渲染"), (TileLayerMask.Collision, "碰撞"),
                (TileLayerMask.Shadow, "阴影"), (TileLayerMask.Event, "事件"),
            };
            string preview = string.Join(" | ",
                flags.Where(f => (layer.Mask & f.Mask) != 0).Select(f => f.Label));
            if (string.IsNullOrEmpty(preview)) preview = "（无）";

            ImGuiNET.ImGui.SetNextItemWidth(-1f);
            if (!ImGuiNET.ImGui.BeginCombo(id, preview)) return false;
            bool changed = false;
            for (int i = 0; i < flags.Length; i++)
            {
                bool on = (layer.Mask & flags[i].Mask) != 0;
                if (!ImGuiNET.ImGui.Selectable(flags[i].Label, on)) continue;
                if (on) layer.DisableMask(flags[i].Mask);
                else layer.EnableMask(flags[i].Mask);
                layer.Data.Mask = layer.Mask;
                changed = true;
            }
            ImGuiNET.ImGui.EndCombo();
            return changed;
        }
        /// <summary>
        /// <b>把瓦片集的 .png 图集引用转成 .sepa</b>（一键转换）：在 .png 旁写出同名 <c>.sepa</c>
        /// （只含 <c>texture</c> 与整图区域 —— 纯图集引用即可），再把瓦片集的 <c>ImageUri</c> 指向它。
        /// </summary>
        /// <returns>错误信息；成功返回 null。</returns>
        private string? ConvertTilesetToSepa(EditorApp app, TileMap map, Tileset ts)
        {
            string? uri = ts.Data.ImageUri;
            if (string.IsNullOrEmpty(uri)) return "该瓦片集没有图集引用";
            var entry = app.Catalog.Find(System.IO.Path.ChangeExtension(uri, null)!.Replace('\\', '/'));
            string? pngPath = entry?.Uri;
            if (pngPath == null || !System.IO.File.Exists(pngPath)) return $"找不到图集文件：{uri}";

            try
            {
                string sepaPath = System.IO.Path.ChangeExtension(pngPath, ".sepa");
                string? content = app.Project?.ContentDir;
                var atlas = new SepaAtlas();
                if (!string.IsNullOrEmpty(content))
                    atlas.TextureAsset = System.IO.Path.ChangeExtension(
                        System.IO.Path.GetRelativePath(content!, pngPath), null).Replace('\\', '/');
                int w = ts.Data.ImageWidth, h = ts.Data.ImageHeight;
                atlas.Regions.Add(new SepaAtlasRegion
                {
                    Name = System.IO.Path.GetFileNameWithoutExtension(pngPath),
                    Source = new Microsoft.Xna.Framework.Rectangle(0, 0, Math.Max(1, w), Math.Max(1, h)),
                });
                if (w > 0 && h > 0) atlas.TextureSize = new Microsoft.Xna.Framework.Point(w, h);
                System.IO.File.WriteAllText(sepaPath, atlas.ToJson());

                ts.Data.ImageUri = TilemapAssetWriter.MakeRelativeImageUri(sepaPath, map.Data?.BaseDirectory);
                app.RefreshCatalog();
                return $"已生成 {System.IO.Path.GetFileName(sepaPath)} 并切换引用";
            }
            catch (Exception ex) { return $"转换失败：{ex.GetType().Name}：{ex.Message}"; }
        }

        private static readonly System.Numerics.Vector4 ErrColor = new(1f, 0.55f, 0.45f, 1f);
        private static readonly System.Numerics.Vector4 WarnColor2 = new(0.95f, 0.75f, 0.4f, 1f);
        /// <summary>
        /// <b>把地图数据落盘</b>（图层属性/掩码/瓦片集/尺寸等改动后立即写回 <c>.setmx</c>）。
        /// <para>
        /// 必须落盘的原因：这些字段存在资产里，Play 从磁盘重建 ⇒ 只改内存会导致
        /// "编辑器里勾了「碰撞」，进 Play 又变回「渲染」"（用户实测）。写失败只提示不打断编辑。
        /// </para>
        /// </summary>
        private int _lastPersistSignature;
        private long _lastPersistTicks;

        /// <summary>
        /// <b>把地图数据落盘</b>（图层属性/掩码/瓦片集/尺寸等改动后写回 <c>.setmx</c>）。
        /// <para>
        /// 必须落盘的原因：这些字段存在资产里，Play 从磁盘重建 ⇒ 只改内存会出现
        /// "编辑器里勾了「碰撞」，进 Play 又变回「渲染」"（用户实测）。
        /// </para>
        /// <para>
        /// 两个防抖：**内容签名没变就不写**（调用点可以放心地在每帧路径上调用，不会每秒写盘几十次）；
        /// 内容变了也**至少间隔 300ms** 才写（拖动滑块时不至于每个像素写一次）。
        /// </para>
        /// </summary>
        private void PersistLayerData(EditorApp app, TileMap map)
        {
            if (map?.Data == null) return;
            // ★ 运行期不自动落盘：视口预览/独立运行里改瓦片只影响本次会话，
            //   否则每帧路径会持续打"已忽略写盘"的告警噪音。
            if (app.IsPlaying) return;
            int signature = LayerDataSignature(map);
            if (signature == _lastPersistSignature) return;
            if (Environment.TickCount64 - _lastPersistTicks < 300) return;   // 变更抖动合并
            string? err = app.SaveTileMapAsset(map);
            if (err == null)
            {
                _lastPersistSignature = signature;
                _lastPersistTicks = Environment.TickCount64;
            }
            else
            {
                _actionMessage = $"未写回资产：{err}";
            }
        }

        /// <summary>
        /// 地图数据的"可落盘字段"签名（<b>朝向</b>/地图尺寸/单瓦片尺寸/瓦片集数 + 图层掩码/可见/不透明度/偏移/层名/绑定）。
        /// </summary>
        private static int LayerDataSignature(TileMap map)
        {
            int h = map.Data == null ? 0 : (map.Data.Width * 397 ^ map.Data.Height * 31
                ^ map.Data.TileWidth ^ (map.Data.TileHeight << 8) ^ map.Tilesets.Count
                ^ ((int)map.Data.Orientation * 131));
            foreach (var layer in map.Layers)
            {
                var d = layer.Data;
                h = h * 31 + (int)layer.Mask;
                h = h * 31 + (d.Visible ? 1 : 0);
                h = h * 31 + (int)MathF.Round(d.Opacity * 1000f);
                h = h * 31 + (int)MathF.Round(d.OffsetX * 10f);
                h = h * 31 + (int)MathF.Round(d.OffsetY * 10f);
                h = h * 31 + (d.Name ?? string.Empty).GetHashCode();
                // ★ 图层 ↔ 瓦片集绑定必须计入签名，否则"改了绑定不写盘"（防抖短路 ⇒ 看着改了、进 Play 又变回去）
                h = h * 31 + (d.TilesetName ?? string.Empty).GetHashCode();
            }
            return h;
        }
        // ==================== 排版小工具 ====================

        private static readonly System.Numerics.Vector4 WarnColor = new(0.95f, 0.75f, 0.4f, 1f);
        private static readonly System.Numerics.Vector4 ErrorColor = new(1f, 0.55f, 0.45f, 1f);

        private static void Label(string text) => ImGuiNET.ImGui.TextColored(LabelWhite, text);   // 属性名=白`n`n        private static readonly System.Numerics.Vector4 LabelWhite = new(0.92f, 0.92f, 0.92f, 1f);

        private static void EqualButtons(System.Collections.Generic.IReadOnlyList<string> labels,
            Action<int> onClick, int perRow)
        {
            float avail = ImGuiNET.ImGui.GetContentRegionAvail().X;
            float width = Math.Max(52f, (avail - (perRow - 1) * 6f) / perRow);
            for (int i = 0; i < labels.Count; i++)
            {
                if (i % perRow != 0) ImGuiNET.ImGui.SameLine(0f, 6f);
                if (ImGuiNET.ImGui.Button(labels[i], new NumVec2(width, 0f))) onClick(i);
            }
        }
    }
}
