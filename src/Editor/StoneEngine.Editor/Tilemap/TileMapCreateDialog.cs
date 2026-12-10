using System;
using System.IO;
using System.Text;
using StoneEngine.Tilemap;
using ImGuiNET;

namespace StoneEngine.Editor.Tilemap
{
    /// <summary>
    /// <b>「新建瓦片地图」对话框</b>（名义 modal：独立窗口，不锁 ImGui 输入，主循环照常跑）。
    /// <para>
    /// 解决的工作流断点：TileMap 节点刚创建时 <c>Data == null</c>，检查器只显示"未绑定地图数据"，
    /// 用户只能从「地图数据」下拉里选一个<b>已经存在</b>的 <c>.setmx</c>（外部导入），
    /// 编辑器内没有任何"从零开一张图"的入口 ⇒ 本对话框补上这一步。
    /// </para>
    /// <para>
    /// 两种模式：
    /// <list type="bullet">
    /// <item><b>新建</b>：可编辑资产名/尺寸/单元格尺寸/首层名，目标文件已存在时必须显式勾选覆盖；</item>
    /// <item><b>重置</b>（<see cref="RequestReplace"/>）：资产名锁定为当前 <c>MapAssetName</c>，
    ///   必须勾选"我确认覆盖"才可提交 —— 危险操作隔离，避免误清空一张画了很久的图。</item>
    /// </list>
    /// 创建成功后如果勾了「创建后进入瓦片编辑」，直接进入绘制模式（与检查器「编辑」按钮同一入口）。
    /// </para>
    /// </summary>
    internal static class TileMapCreateDialog
    {
        private const string WindowTitle = "新建瓦片地图";
        private const float InputWidth = 300f;
        private static readonly System.Numerics.Vector4 ErrorColor = new(1f, 0.55f, 0.45f, 1f);
        private static readonly System.Numerics.Vector4 WarnColor = new(0.95f, 0.75f, 0.4f, 1f);

        /// <summary>自检：本次打开是否已做过布局断言（避免每帧刷日志）。</summary>
        private static bool _layoutChecked;

        /// <summary>打开"新建空白地图"（不覆盖已有资产；同名文件已存在时要求勾选覆盖）。</summary>
        /// <param name="app">编辑器应用。</param>
        /// <param name="nodeGuid">目标 TileMap 节点。</param>
        public static void RequestNew(EditorApp app, Guid nodeGuid)
        {
            var map = app.FindLiveNode(nodeGuid) as TileMap;
            app.TileMapCreateNodeGuid = nodeGuid;
            app.TileMapCreateReplaceMode = false;
            app.TileMapCreateAssetName = SuggestAssetName(app, map);
            app.TileMapCreateWidth = 64;
            app.TileMapCreateHeight = 64;
            app.TileMapCreateTileWidth = map?.Data?.TileWidth is > 0 ? map.Data.TileWidth : 16;
            app.TileMapCreateTileHeight = map?.Data?.TileHeight is > 0 ? map.Data.TileHeight : 16;
            app.TileMapCreateLayerName = "图层1";
            app.TileMapCreateEnterEdit = true;
            app.TileMapCreateOverwriteConfirm = false;
            app.TileMapCreateError = string.Empty;
            _layoutChecked = false;
            app.ShowTileMapCreateDialog = true;
        }

        /// <summary>打开"重置为空白地图"（覆盖当前节点绑定的资产；必须二次确认）。</summary>
        /// <param name="app">编辑器应用。</param>
        /// <param name="nodeGuid">目标 TileMap 节点。</param>
        public static void RequestReplace(EditorApp app, Guid nodeGuid)
        {
            var map = app.FindLiveNode(nodeGuid) as TileMap;
            if (map?.Data == null || string.IsNullOrWhiteSpace(map.MapAssetName))
            {
                RequestNew(app, nodeGuid);
                return;
            }
            app.TileMapCreateNodeGuid = nodeGuid;
            app.TileMapCreateReplaceMode = true;
            app.TileMapCreateAssetName = map.MapAssetName!;
            app.TileMapCreateWidth = map.Data.Width;
            app.TileMapCreateHeight = map.Data.Height;
            app.TileMapCreateTileWidth = map.Data.TileWidth;
            app.TileMapCreateTileHeight = map.Data.TileHeight;
            app.TileMapCreateLayerName = map.Layers.Count > 0 && !string.IsNullOrWhiteSpace(map.Layers[0].Data.Name)
                ? map.Layers[0].Data.Name
                : "图层1";
            app.TileMapCreateEnterEdit = true;
            app.TileMapCreateOverwriteConfirm = false;
            app.TileMapCreateError = string.Empty;
            _layoutChecked = false;
            app.ShowTileMapCreateDialog = true;
        }

        /// <summary>浏览器关闭请求（自检冒烟用）。</summary>
        public static void Close(EditorApp app) => app.ShowTileMapCreateDialog = false;

        /// <summary>绘制对话框（由 <c>EditorUi.Draw</c> 每帧调用一次）。</summary>
        /// <param name="app">编辑器应用。</param>
        public static void Draw(EditorApp app)
        {
            if (!app.ShowTileMapCreateDialog) return;

            if (app.FindLiveNode(app.TileMapCreateNodeGuid) is not TileMap map)
            {
                // 节点被删/场景重载后消失 ⇒ 自动关闭（不留悬空对话框）
                app.ShowTileMapCreateDialog = false;
                return;
            }

            bool replace = app.TileMapCreateReplaceMode;
            var flags = ImGuiWindowFlags.NoDocking | ImGuiWindowFlags.NoCollapse;
            if (app.IsSelfCheck)
            {
                // 固定位置 + 尺寸 + 置顶：位置可能来自 imgui.ini 历史值，且会被同区域面板盖住
                ImGuiNET.ImGui.SetNextWindowDockID(0, ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowPos(new System.Numerics.Vector2(780f, 100f), ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowSize(new System.Numerics.Vector2(440f, 460f), ImGuiCond.Always);
                ImGuiNET.ImGui.SetNextWindowFocus();
            }
            else
            {
                ImGuiNET.ImGui.SetNextWindowSize(new System.Numerics.Vector2(440f, 460f), ImGuiCond.FirstUseEver);
            }

            bool open = true;
            if (!ImGuiNET.ImGui.Begin(WindowTitle, ref open, flags))
            {
                ImGuiNET.ImGui.End();                    // 折叠时 Begin 返回 false，仍需配对 End
                if (!open) app.ShowTileMapCreateDialog = false;
                return;
            }
            try
            {
                ImGuiNET.ImGui.TextDisabled($"目标节点：{map.Name}");
                ImGuiNET.ImGui.TextDisabled(map.Data == null
                    ? "当前：尚未绑定地图数据"
                    : $"当前：{map.Data.Width}x{map.Data.Height} 格 / {map.Data.TileWidth}x{map.Data.TileHeight}px / {map.MapAssetName}");
                ImGuiNET.ImGui.Separator();

                string? nameError = TilemapAssetWriter.ValidateAssetName(
                    app.TileMapCreateAssetName, app.Project?.ContentDir, out string name, out string fullPath);
                bool exists = nameError == null && File.Exists(fullPath);

                if (replace)
                {
                    ImGuiNET.ImGui.TextColored(ErrorColor, $"将覆盖现有资产：{name}.setmx");
                    ImGuiNET.ImGui.TextDisabled("原地图的所有瓦片会被清空（写盘后不可恢复）。");
                    bool confirm = app.TileMapCreateOverwriteConfirm;
                    if (ImGuiNET.ImGui.Checkbox("我确认覆盖（清空现有地图内容）", ref confirm))
                        app.TileMapCreateOverwriteConfirm = confirm;
                }
                else
                {
                    ImGuiNET.ImGui.TextUnformatted("资产名（Content 相对路径，不含扩展名）");
                    ImGuiNET.ImGui.SetNextItemWidth(InputWidth);
                    ImGuiNET.ImGui.InputText("##tilemap_new_name", ref app.TileMapCreateAssetName, 200);

                    if (nameError != null)
                    {
                        ImGuiNET.ImGui.TextColored(ErrorColor, nameError);
                    }
                    else
                    {
                        ImGuiNET.ImGui.TextDisabled($"写入：{name}.setmx");
                        if (exists)
                        {
                            ImGuiNET.ImGui.TextColored(WarnColor, "该资产已存在；创建会覆盖现有文件。");
                            bool confirm = app.TileMapCreateOverwriteConfirm;
                            if (ImGuiNET.ImGui.Checkbox("允许覆盖已存在的资产", ref confirm))
                                app.TileMapCreateOverwriteConfirm = confirm;
                        }
                    }
                }

                ImGuiNET.ImGui.Separator();
                ImGuiNET.ImGui.TextUnformatted("地图尺寸（格）");
                ImGuiNET.ImGui.SetNextItemWidth(110f);
                int w = app.TileMapCreateWidth;
                if (ImGuiNET.ImGui.InputInt("##tilemap_new_w", ref w)) app.TileMapCreateWidth = w;
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled("x");
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.SetNextItemWidth(110f);
                int h = app.TileMapCreateHeight;
                if (ImGuiNET.ImGui.InputInt("##tilemap_new_h", ref h)) app.TileMapCreateHeight = h;

                ImGuiNET.ImGui.TextUnformatted("单元格尺寸（像素）");
                ImGuiNET.ImGui.SetNextItemWidth(110f);
                int tw = app.TileMapCreateTileWidth;
                if (ImGuiNET.ImGui.InputInt("##tilemap_new_tw", ref tw)) app.TileMapCreateTileWidth = tw;
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.TextDisabled("x");
                ImGuiNET.ImGui.SameLine();
                ImGuiNET.ImGui.SetNextItemWidth(110f);
                int th = app.TileMapCreateTileHeight;
                if (ImGuiNET.ImGui.InputInt("##tilemap_new_th", ref th)) app.TileMapCreateTileHeight = th;

                ImGuiNET.ImGui.TextUnformatted("首层名");
                ImGuiNET.ImGui.SetNextItemWidth(InputWidth);
                ImGuiNET.ImGui.InputText("##tilemap_new_layer", ref app.TileMapCreateLayerName, 64);

                ImGuiNET.ImGui.Spacing();
                bool enterEdit = app.TileMapCreateEnterEdit;
                if (ImGuiNET.ImGui.Checkbox("创建后进入瓦片编辑模式", ref enterEdit))
                    app.TileMapCreateEnterEdit = enterEdit;

                ImGuiNET.ImGui.Spacing();
                if (!string.IsNullOrEmpty(app.TileMapCreateError))
                    ImGuiNET.ImGui.TextColored(ErrorColor, app.TileMapCreateError);

                bool blocked = nameError != null
                    || app.TileMapCreateWidth <= 0 || app.TileMapCreateHeight <= 0
                    || app.TileMapCreateTileWidth <= 0 || app.TileMapCreateTileHeight <= 0
                    || (exists && !app.TileMapCreateOverwriteConfirm)
                    || (replace && !app.TileMapCreateOverwriteConfirm);

                ImGuiNET.ImGui.BeginDisabled(blocked);
                bool submit = ImGuiNET.ImGui.Button("创建", new System.Numerics.Vector2(120f, 0f));
                ImGuiNET.ImGui.EndDisabled();
                if (blocked && ImGuiNET.ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                {
                    ImGuiNET.ImGui.SetTooltip(nameError
                        ?? (exists || replace ? "目标资产已存在：先勾选覆盖确认" : "尺寸必须大于 0"));
                }
                ImGuiNET.ImGui.SameLine();
                if (ImGuiNET.ImGui.Button("取消", new System.Numerics.Vector2(120f, 0f)))
                {
                    app.ShowTileMapCreateDialog = false;
                    return;
                }

                if (submit && nameError == null)
                {
                    TryCreate(app, map, name, exists);
                }

                // 真实帧里的排版核对：内容不能溢出到需要滚动条；按钮必须在窗口内。
                // 自检模式失败即抛（回归护栏）；--tilemap-create-shot 只打印数值供人工核对。
                if ((app.IsSelfCheck || app.IsTileMapCreateShot) && !_layoutChecked)
                {
                    _layoutChecked = true;
                    bool overflow = ImGuiNET.ImGui.GetScrollMaxY() > 0.5f;
                    var winPos = ImGuiNET.ImGui.GetWindowPos();
                    var winSize = ImGuiNET.ImGui.GetWindowSize();
                    // ★ GetItemRectMin 是屏幕绝对坐标 ⇒ 必须减窗口位置才能和窗口尺寸比较
                    var lastButton = ImGuiNET.ImGui.GetItemRectMin();
                    var rel = new System.Numerics.Vector2(lastButton.X - winPos.X, lastButton.Y - winPos.Y);
                    Console.WriteLine($"[4.6AP] 新建地图对话框排版：窗口 {winSize.X:0}x{winSize.Y:0}，滚动条={overflow}，末按钮相对窗口 ({rel.X:0},{rel.Y:0})");
                    if (app.IsSelfCheck && overflow)
                    {
                        throw new InvalidOperationException(
                            $"[SelfCheck] 4.6AP 新建地图对话框内容溢出（出现纵向滚动条；窗口 {winSize.X:0}x{winSize.Y:0}）");
                    }
                }
            }
            finally
            {
                ImGuiNET.ImGui.End();
                if (!open) app.ShowTileMapCreateDialog = false;
            }
        }

        private static void TryCreate(EditorApp app, TileMap map, string name, bool exists)
        {
            string? error = app.CreateTileMapAsset(
                app.TileMapCreateNodeGuid,
                name,
                app.TileMapCreateWidth,
                app.TileMapCreateHeight,
                app.TileMapCreateTileWidth,
                app.TileMapCreateTileHeight,
                app.TileMapCreateLayerName,
                overwrite: exists && app.TileMapCreateOverwriteConfirm);
            if (error != null)
            {
                app.TileMapCreateError = error;
                return;
            }

            app.ShowTileMapCreateDialog = false;
            app.TileMapCreateError = string.Empty;
            if (!app.TileMapCreateEnterEdit) return;
            if (!app.EnterTileEditMode(app.TileMapCreateNodeGuid, out string why))
                app.TileEditMessage = why;
        }

        /// <summary>
        /// 默认资产名：优先沿用节点已绑定的名字；否则 <c>maps/&lt;节点名&gt;</c>，撞名时加 <c>_2/_3</c>。
        /// </summary>
        private static string SuggestAssetName(EditorApp app, TileMap? map)
        {
            if (!string.IsNullOrWhiteSpace(map?.MapAssetName)) return map!.MapAssetName!;

            string baseName = string.IsNullOrWhiteSpace(map?.Name) ? "map" : map!.Name!;
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder("maps/");
            foreach (char c in baseName)
                sb.Append(Array.IndexOf(invalid, c) >= 0 || c == '/' || c == '\\' ? '_' : c);
            string stem = sb.ToString();
            string candidate = stem;
            for (int i = 2; i < 100 && app.Catalog.Find(candidate) != null; i++)
                candidate = stem + "_" + i;
            return candidate;
        }
    }
}
